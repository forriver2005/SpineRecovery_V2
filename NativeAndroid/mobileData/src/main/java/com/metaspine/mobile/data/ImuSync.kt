package com.metaspine.mobile.data

import android.content.Context
import android.util.Log
import kotlinx.coroutines.*
import org.json.JSONObject
import java.io.File
import java.time.Instant
import java.util.Base64
import java.util.UUID
import java.util.concurrent.ArrayBlockingQueue
import java.util.concurrent.TimeUnit
import java.util.concurrent.atomic.AtomicLong
import java.util.function.Consumer

/** Uses the exact pinned LAN transport and PAT used by LiveTrainingPublisher. */
internal class ImuSync(private val context: Context, private val scope: CoroutineScope, private val activeAccount: () -> String?) {
    private val store = ImuPendingStore(File(context.noBackupFilesDir,"training-imu"))
    @Volatile private var current: Capture? = null
    private var lastClosedKey: String? = null
    private var sender: Job? = null
    private var tapInstalled = false
    private var recovering = true
    private var lastProgress: Pair<String,String>? = null

    init {
        scope.launch(Dispatchers.IO) {
            store.recover()
            withContext(Dispatchers.Main) {
                recovering = false
                lastProgress?.let { update(it.first,it.second) }
                wake()
            }
        }
    }
    fun update(account: String, raw: String) {
        lastProgress = account to raw
        if (recovering) return
        val progress = JSONObject(raw)
        val key = "$account:${progress.getString("sessionId")}:${progress.getInt("itemIndex")}"
        if (current?.key != key) {
            close(false)
            if (lastClosedKey != key && progress.optString("state") !in setOf("feedback","completed","stopped")) {
                val patientId = PatientCredentials.credential(context,account)?.patientId ?: return
                if (!tapInstalled) {
                    // Reflection keeps the mobile module independent of the embedded runtime's build graph.
                    Class.forName("dev.slimevr.tracking.trackers.udp.RawImuTap")
                        .getMethod("setListener",Consumer::class.java).invoke(null, Consumer<String> { line -> current?.offer(line,true) })
                    tapInstalled = true
                }
                val info = JSONObject().put("format","spineflow-raw-imu-v1").put("id",UUID.randomUUID().toString())
                    .put("accountId",account).put("patientId",patientId).put("origin",SpineFlowServerConfig.BASE_URL)
                    .put("deviceId",PatientCredentials.installationId(context)).put("sessionId",progress.getString("sessionId"))
                    .put("prescriptionItemId",progress.getLong("prescriptionItemId")).put("itemIndex",progress.getInt("itemIndex"))
                    .put("actionId",progress.getString("actionId")).put("actionName",progress.getString("actionName"))
                    .put("startedAt",Instant.now().toString())
                current = Capture(key,info)
            }
        }
        current?.phase(progress)
        if (progress.optBoolean("itemCompleted") || progress.optString("state") in setOf("feedback","completed","stopped"))
            close(progress.optBoolean("itemCompleted") || progress.optString("state") in setOf("feedback","completed"))
        wake()
    }
    fun stop() { lastProgress=null; close(false) }
    private fun close(completed: Boolean) {
        val capture=current ?: return
        current=null
        Class.forName("dev.slimevr.tracking.trackers.udp.RawImuTap")
            .getMethod("setListener",Consumer::class.java).invoke(null, null)
        tapInstalled=false
        lastClosedKey=capture.key
        capture.finish(completed)
    }
    private inner class Capture(val key:String,val info:JSONObject) {
        private val queue=ArrayBlockingQueue<Pair<String,Boolean>>(4096)
        val dropped=AtomicLong()
        @Volatile var closed=false
        @Volatile var completed=false
        private var phaseKey=""
        @Synchronized fun offer(line:String,sensor:Boolean) { if (!closed && !queue.offer(line to sensor)) dropped.incrementAndGet() }
        @Synchronized fun finish(value:Boolean) { completed=value; closed=true }
        fun phase(progress:JSONObject) {
            val next="${progress.optInt("stepIndex")}:${progress.optInt("setIndex")}:${progress.optString("state")}"
            if (next==phaseKey) return
            phaseKey=next
            offer(JSONObject(progress.toString()).put("type","phase").put("receivedAtUnixMs",System.currentTimeMillis()).toString(),false)
        }
        init {
            scope.launch(Dispatchers.IO) {
                try {
                    val directory=store.create(info)
                    var packets=0L
                    var bytes=0L
                    File(directory,"capture.jsonl").outputStream().buffered().use { output ->
                        val header=JSONObject(info.toString()).removePrivateFields().put("type","metadata").toString()+"\n"
                        output.write(header.toByteArray(Charsets.UTF_8)); bytes+=header.toByteArray(Charsets.UTF_8).size
                        while (!closed || queue.isNotEmpty()) {
                            val row=queue.poll(100,TimeUnit.MILLISECONDS)
                            if (row==null) { output.flush(); continue }
                            val line=(row.first+"\n").toByteArray(Charsets.UTF_8)
                            if (bytes+line.size > ImuPendingStore.CHUNK_BYTES.toLong()*ImuPendingStore.MAX_CHUNKS) {
                                dropped.incrementAndGet(); continue
                            }
                            output.write(line); bytes+=line.size
                            if (row.second) packets++
                        }
                    }
                    store.seal(directory,info,completed,packets,dropped.get())
                    withContext(Dispatchers.Main) { wake() }
                } catch(error:Exception) { Log.e("RawImu","原始数据未能完整保存",error) }
            }
        }
    }
    fun wake() {
        if (recovering || sender?.isActive==true) return
        sender=scope.launch(Dispatchers.IO) {
            var delayMs=2000L
            while (isActive) {
                val account=activeAccount() ?: break
                val pending=store.pending().filter { (_,meta) -> meta.optString("accountId")==account &&
                    meta.optString("patientId")==PatientCredentials.credential(context,account)?.patientId &&
                    meta.optString("origin")==SpineFlowServerConfig.BASE_URL }
                if (pending.isEmpty()) break
                var failed=false
                for ((directory,meta) in pending) {
                    if (activeAccount()!=account) break
                    try { upload(account,directory,meta) }
                    catch(cancelled:CancellationException) { throw cancelled }
                    catch(_:Exception) { failed=true; break }
                }
                if (failed) { delay(delayMs); delayMs=(delayMs*2).coerceAtMost(60_000) } else delayMs=2000
            }
        }
    }
    private suspend fun upload(account:String,directory:File,meta:JSONObject) {
        suspend fun post(path:String,body:JSONObject):JSONObject {
            check(activeAccount()==account && PatientCredentials.credential(context,account)?.patientId==meta.getString("patientId")) { "患者已切换" }
            val token=requireNotNull(PatientCredentials.patientToken(context,account))
            val response=PatientHttpTransport.shared.request(path,"POST",token,body.toString())
            response.requireSuccess("IMU 上传失败")
            val json=JSONObject(response.text)
            check(json.getInt("code")==0)
            return json.getJSONObject("data")
        }
        val remote=post("/api/training/imu/begin",JSONObject(meta.toString()).removePrivateFields())
        val received=remote.getJSONArray("receivedChunks")
        val indexes=(0 until received.length()).map { received.getInt(it) }.toSet()
        for (index in 0 until meta.getInt("chunkCount")) {
            if (index in indexes) continue
            val bytes=File(directory,"$index.gz").readBytes()
            val digest=ImuPendingStore.sha(bytes)
            val receipt=post("/api/training/imu/${meta.getString("id")}/chunk",JSONObject()
                .put("index",index).put("data",Base64.getEncoder().encodeToString(bytes)).put("sha256",digest))
            check(receipt.getString("sha256")==digest && receipt.getInt("index")==index) { "IMU 分块回执不匹配" }
            // Share the existing LAN request budget without crowding out live progress.
            delay(150)
        }
        val receipt=post("/api/training/imu/${meta.getString("id")}/complete",JSONObject())
        store.acknowledge(directory,meta,receipt)
    }
}
private fun JSONObject.removePrivateFields():JSONObject {
    remove("accountId"); remove("patientId"); remove("origin"); return this
}
