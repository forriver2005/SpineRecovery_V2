package com.metaspine.mobile.data

import android.content.Context
import android.util.Log
import kotlinx.coroutines.*
import org.json.JSONArray
import org.json.JSONObject
import java.util.UUID
import java.util.function.Consumer

/** 50 ms HTTPS batches, using the existing pinned LAN discovery and patient authentication. */
internal class LiveImuPublisher(private val context: Context, private val scope: CoroutineScope,
                                private val activeAccount: () -> String?) {
    private var job: Job? = null
    private var key: String? = null
    private var progress: JSONObject? = null
    val calibration = ModelCalibrationState()
    private val tap by lazy { Class.forName("dev.slimevr.tracking.trackers.udp.LiveImuTap")
        .getMethod("setListener", Consumer::class.java) }

    fun updateCalibration(session: String, item: Int, raw: String) {
        calibration.update(session, item, raw)
        val state = progress ?: return
        val account = activeAccount() ?: return
        update(account, state.toString())
    }

    fun update(account: String, raw: String) {
        val value = JSONObject(raw)
        if (!LocalServerDiscovery.isEnabled || value.getString("state") in setOf("feedback", "completed", "stopped")) {
            stop(); return
        }
        val model = calibration.forProgress(value)
        val calibrationKey = model?.let { "${it.getString("runtimeId")}:${it.getInt("calibrationSessionId")}" } ?: "waiting"
        val next = "$account:${value.getString("sessionId")}:${value.getInt("itemIndex")}:${value.getInt("stepIndex")}:$calibrationKey"
        if (key != next) {
            stop()
            key = next
            val buffer = LiveImuBuffer()
            val streamId = UUID.randomUUID().toString()
            tap.invoke(null, Consumer<String> { buffer.offer(it) })
            job = scope.launch {
                var sequence = 0L
                val encoding = LiveImuEncoding()
                while (isActive && activeAccount() == account) {
                    delay(50)
                    val state = progress ?: continue
                    val token = PatientCredentials.patientToken(context, account) ?: break
                    fun body(): JSONObject {
                        val sentAt = System.nanoTime()
                        val frames = buffer.drain(sentAt)
                        return JSONObject().put("version", 1).put("streamId", streamId)
                        .put("deviceId", PatientCredentials.installationId(context))
                        .put("sessionId", state.getString("sessionId"))
                        .put("itemIndex", state.getInt("itemIndex")).put("stepIndex", state.getInt("stepIndex"))
                        .put("actionId", state.getString("actionId")).put("side", state.getString("side"))
                        .put("state", state.getString("state")).put("sequence", ++sequence)
                        .put("modelCalibration", calibration.forProgress(state) ?: JSONObject.NULL)
                        .put("sentAtNs", sentAt.toString()).put("droppedFrames", buffer.dropped)
                        .put("frames", JSONArray(frames))
                    }
                    try {
                        val response = PatientHttpTransport.shared.request("/api/training/live-imu", "POST", token,
                            connectTimeoutMs = 1000, readTimeoutMs = 1000,
                            liveImuEncoding = encoding, liveImuBody = ::body)
                        // Cache recovery uses the next fresh batch, without the socket-failure backoff.
                        if (!response.liveImuSnapshotRequired) response.requireSuccess("实时 IMU 发送失败")
                    } catch (cancelled: CancellationException) { throw cancelled }
                    catch (error: Exception) {
                        if (error is ApiHttpException && error.httpStatus in setOf(401, 403, 404, 410)) break
                        // No retry of this batch. Discovery/reconnect sends only fresh measurements.
                        delay(250)
                    }
                }
            }.also { sending -> sending.invokeOnCompletion {
                scope.launch { if (job === sending) stop() }
            } }
        }
        progress = value
    }

    fun stop() {
        job?.cancel(); job = null
        if (key != null) try { tap.invoke(null, null) }
        catch (error: Exception) { Log.e("LiveImu", "停止 IMU 采集失败", error) }
        key = null; progress = null
    }
}
