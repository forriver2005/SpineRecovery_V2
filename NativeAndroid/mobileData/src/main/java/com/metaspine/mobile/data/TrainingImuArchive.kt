package com.metaspine.mobile.data

import android.content.Context
import android.util.Base64
import android.util.Log
import kotlinx.coroutines.*
import kotlinx.coroutines.channels.Channel
import org.json.JSONObject
import java.io.File
import java.io.RandomAccessFile
import java.nio.ByteBuffer
import java.nio.ByteOrder
import java.util.zip.GZIPOutputStream
import java.security.MessageDigest
import java.util.UUID
import java.util.concurrent.Semaphore

/** The same displayed pose as the real-time channel, before network throttling. */
internal class PoseBackup(private val folder: File) {
    private val partial = File(folder, "poses.part")
    private val output = GZIPOutputStream(partial.outputStream().buffered())
    private var sequence = 0

    fun append(item: Int, step: Int, ns: Long, calibration: Int, values: FloatArray) {
        val packet = PoseWire.encode(sequence + 1, ns, calibration, values)
        output.write(ByteBuffer.allocate(8).order(ByteOrder.LITTLE_ENDIAN).putInt(item).putInt(step).array())
        output.write(packet)
        sequence++
    }

    fun finish() {
        output.close()
        check(partial.renameTo(File(folder, "poses.gz")))
    }
}

/** The model process owns samples.part. Only a closed, terminal session can be sent. */
internal class TrainingImuArchive(app: Context, private val context: Context,
                                 private val scope: CoroutineScope, private val account: () -> String?) {
    private val root = File(app.noBackupFilesDir, "imu-replay-v2")
    private val marker = File(root, "active.json")
    private val station = LocalServerDiscovery.binding?.workstationId
    private sealed interface Event
    private data class Progress(val owner: String, val raw: String) : Event
    private data class Pose(val id: String, val item: Int, val step: Int, val ns: Long,
                            val calibration: Int, val values: FloatArray) : Event
    private val events = Channel<Event>(Channel.UNLIMITED)
    private val pendingPoses = Semaphore(1024)
    private var poses: PoseBackup? = null
    private var session: String? = null
    private var folder: File? = null
    @Volatile private var recording = false
    private var upload: Job? = null

    init {
        scope.launch(Dispatchers.IO) {
            root.mkdirs()
            marker.delete()
            for (event in events) {
                try {
                    if (event is Pose) {
                        pendingPoses.release()
                        val dir = folder ?: continue
                        if (session != event.id) continue
                        val writer = poses ?: PoseBackup(dir).also { poses = it }
                        writer.append(event.item, event.step, event.ns, event.calibration, event.values)
                        continue
                    }
                    val (owner, raw) = event as Progress
                    if (raw.isEmpty()) {
                        closeSession()
                        continue
                    }
                    val value = JSONObject(raw)
                    val id = value.getString("sessionId")
                    if (value.getString("state") in setOf("stopped", "completed")) {
                        if (session == id) closeSession()
                        continue
                    }
                    if (account() != owner || station == null || station != LocalServerDiscovery.binding?.workstationId) continue
                    if (session != id) {
                        closeSession()
                        val patient = PatientCredentials.credential(context, owner)?.patientId ?: continue
                        val dir = File(root, UUID.randomUUID().toString())
                        check(dir.mkdirs())
                        val meta = JSONObject().put("owner", owner).put("station", station)
                            .put("patientId", patient)
                            .put("deviceId", PatientCredentials.installationId(context))
                            .put("sessionId", id).put("startedAt", System.currentTimeMillis())
                        File(dir, "meta.json").writeText(meta.toString())
                        session = id
                        folder = dir
                    }
                    recording = true
                    val state = JSONObject().put("uid", folder!!.name)
                    for (key in listOf("itemIndex", "stepIndex", "actionId", "actionName", "mode", "side", "state"))
                        state.put(key, value.get(key))
                    val tmp = File(root, "active.tmp")
                    tmp.writeText(state.toString())
                    check(tmp.renameTo(marker))
                } catch (e: Exception) {
                    Log.w("TrainingIMU", "保存训练归档状态失败", e)
                }
            }
        }
    }

    private fun closeSession() {
        folder?.let {
            check(!marker.exists() || marker.delete())
            try { poses?.finish() }
            catch (e: Exception) { Log.w("TrainingIMU", "姿态备份封包失败，保留临时文件", e) }
            poses = null
            File(it, "done").createNewFile()
        }
        folder = null
        session = null
        recording = false
    }

    fun pose(id: String, item: Int, step: Int, calibration: Int, values: FloatArray) {
        if (values.size != 99) return
        if (!pendingPoses.tryAcquire()) {
            Log.w("TrainingIMU", "姿态备份队列已满")
            return
        }
        if (events.trySend(Pose(id, item, step, System.nanoTime(), calibration, values.copyOf())).isFailure)
            pendingPoses.release()
    }

    fun update(owner: String, raw: String) { events.trySend(Progress(owner, raw)) }
    fun stop(retire: Boolean = false) {
        upload?.cancel()
        events.trySend(Progress("", ""))
        if (retire) events.close()
    }

    fun retry(owner: String) {
        if (station == null || recording || upload?.isActive == true) return
        upload = scope.launch(Dispatchers.IO) {
            for (dir in root.listFiles().orEmpty()) {
                if (recording || account() != owner) return@launch
                if (!File(dir, "done").isFile) continue
                val meta = try {
                    JSONObject(File(dir, "meta.json").readText())
                } catch (e: Exception) {
                    Log.w("TrainingIMU", "读取备份记录失败", e)
                    continue
                }
                if (meta.optString("owner") != owner || meta.optString("station") != station) continue
                if (PatientCredentials.credential(context, owner)?.patientId != meta.optString("patientId")) continue
                // The IMU process may still be sealing its file. Each channel is acknowledged separately.
                for ((kind, name) in listOf("pose" to "poses.gz", "imu" to "samples.gz")) {
                    val data = File(dir, name)
                    if (!data.isFile) continue
                    try {
                        send(owner, meta, data, kind)
                        File(dir, "$kind.ack").createNewFile()
                        data.delete()
                    } catch (e: CancellationException) { throw e }
                    catch (e: Exception) { Log.w("TrainingIMU", "待续传 $kind 备份", e) }
                }
                if (File(dir, "imu.ack").isFile && !File(dir, "poses.gz").exists() &&
                    !File(dir, "samples.gz").exists() && !File(dir, "poses.part").exists()) {
                    for (name in listOf("done", "meta.json", "imu.ack", "pose.ack")) File(dir, name).delete()
                    dir.delete()
                }
            }
        }
    }

    private suspend fun send(owner: String, meta: JSONObject, data: File, kind: String) {
        val hash = MessageDigest.getInstance("SHA-256")
        val buffer = ByteArray(96 * 1024)
        data.inputStream().use { stream ->
            while (true) {
                if (recording) throw CancellationException()
                val count = stream.read(buffer)
                if (count < 0) break
                hash.update(buffer, 0, count)
            }
        }
        val digest = hash.digest().joinToString("") { "%02x".format(it) }
        suspend fun post(path: String, body: JSONObject): JSONObject {
            currentCoroutineContext().ensureActive()
            if (recording || account() != owner || station != LocalServerDiscovery.binding?.workstationId)
                throw CancellationException()
            val credential = PatientCredentials.credential(context, owner) ?: throw CancellationException()
            if (credential.patientId != meta.getString("patientId")) throw CancellationException()
            body.put("deviceId", meta.getString("deviceId")).put("sessionId", meta.getString("sessionId"))
                .put("sha256", digest).put("kind", kind)
            val response = PatientHttpTransport.shared.request("/api/training/imu-v2/$path", "POST", credential.patientToken,
                body.toString(), connectTimeoutMs = 4000, readTimeoutMs = 20000)
            response.requireSuccess("训练备份上传失败")
            return JSONObject(response.text).getJSONObject("data")
        }
        val result = post("begin", JSONObject().put("bytes", data.length()).put("startedAt", meta.getLong("startedAt")))
        RandomAccessFile(data, "r").use { file ->
            file.seek(result.getLong("offset"))
            while (file.filePointer < file.length()) {
                val offset = file.filePointer
                val count = minOf(buffer.size.toLong(), file.length() - offset).toInt()
                file.readFully(buffer, 0, count)
                val chunk = Base64.encodeToString(buffer, 0, count, Base64.NO_WRAP)
                check(post("chunk", JSONObject().put("offset", offset).put("data", chunk))
                    .getLong("offset") == file.filePointer)
                delay(150)
            }
        }
        check(post("complete", JSONObject()).getString("sha256") == digest)
    }
}
