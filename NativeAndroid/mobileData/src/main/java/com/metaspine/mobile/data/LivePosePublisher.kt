package com.metaspine.mobile.data

import android.content.Context
import kotlinx.coroutines.*
import kotlinx.coroutines.channels.Channel
import org.java_websocket.client.WebSocketClient
import org.java_websocket.handshake.ServerHandshake
import org.json.JSONObject
import java.nio.ByteBuffer
import java.nio.ByteOrder
import java.util.concurrent.TimeUnit

internal object PoseWire {
    const val SIZE = 416
    fun encode(sequence: Int, timestampNs: Long, calibration: Int, values: FloatArray): ByteArray {
        require(values.size == 99 && values.all { it.isFinite() })
        return ByteBuffer.allocate(SIZE).order(ByteOrder.LITTLE_ENDIAN).apply {
            putInt(sequence)
            putDouble(timestampNs / 1_000_000.0)
            putInt(0x31504653) // SFP1
            putInt(calibration)
            asFloatBuffer().put(values)
        }.array()
    }
}

/** Never block the Unity render thread. Only a fresh pose for the current step may be sent. */
internal class LivePosePublisher(private val context: Context, private val scope: CoroutineScope,
                                 private val activeAccount: () -> String?) {
    private data class Sample(val ns: Long, val calibration: Int, val pose: FloatArray)
    private class Stream(val account: String, val session: String, val item: Int, val step: Int,
                         val action: String, val side: String) {
        val samples = Channel<Sample>(Channel.CONFLATED)
    }
    @Volatile private var stream: Stream? = null
    private var job: Job? = null

    fun offer(session: String, item: Int, step: Int, calibration: Int, values: FloatArray) {
        val current = stream ?: return
        if (current.session == session && current.item == item && current.step == step && values.size == 99)
            current.samples.trySend(Sample(System.nanoTime(), calibration, values))
    }

    fun update(account: String, raw: String) {
        val state = JSONObject(raw)
        if (state.getString("state") !in setOf("training", "preparing", "resting")) {
            stop()
            return
        }
        val session = state.getString("sessionId")
        val step = state.getInt("stepIndex")
        val item = state.getInt("itemIndex")
        val action = state.getString("actionId")
        val side = state.getString("side")
        stream?.let {
            if (it.account == account && it.session == session && it.item == item &&
                it.step == step && it.side == side && it.action == action && job?.isActive == true) return
        }
        stop()
        val current = Stream(account, session, item, step, action, side)
        stream = current
        job = scope.launch(Dispatchers.IO) {
            var backoff = 250L
            while (isActive && stream === current && activeAccount() == account) {
                try {
                    val first = current.samples.receive()
                    if (System.nanoTime() - first.ns > 200_000_000L) continue
                    val token = PatientCredentials.patientToken(context, account) ?: break
                    val request = JSONObject().put("deviceId", PatientCredentials.installationId(context))
                        .put("sessionId", session).put("itemIndex", item).put("stepIndex", step)
                        .put("actionId", action).put("side", side)
                    val reply = PatientHttpTransport.shared.request("/api/training/pose-ticket", "POST", token,
                        request.toString(), connectTimeoutMs = 2500, readTimeoutMs = 2500)
                    reply.requireSuccess("姿态连接未就绪")
                    val ticket = JSONObject(reply.text).getJSONObject("data").getString("ticket")
                    val connection = LocalServerDiscovery.connectPose()
                    connection.socket.use { socket ->
                        val client = object : WebSocketClient(connection.uri) {
                            override fun onOpen(handshake: ServerHandshake) {}
                            override fun onMessage(message: String) {}
                            override fun onClose(code: Int, reason: String, remote: Boolean) {}
                            override fun onError(ex: Exception) {}
                        }
                        // The socket has already completed TLS against the paired workstation certificate.
                        client.setSocket(socket)
                        client.addHeader("Authorization", "Pose $ticket")
                        try {
                            ensureActive()
                            check(connection.current() && client.connectBlocking(3, TimeUnit.SECONDS))
                            var sequence = 0
                            var checkedAt = 0L
                            var next = 0L
                            var sample: Sample? = first
                            while (isActive && stream === current && client.isOpen) {
                                val value = sample ?: withTimeoutOrNull(500) { current.samples.receive() }
                                sample = null
                                val now = System.nanoTime()
                                if (now - checkedAt >= 1_000_000_000L) {
                                    if (!connection.current() || activeAccount() != account) break
                                    checkedAt = now
                                }
                                if (value == null || now - value.ns > 150_000_000L || client.hasBufferedData()) continue
                                if (value.ns < next) continue
                                next = maxOf(next + 33_333_333L, value.ns + 16_000_000L)
                                client.send(PoseWire.encode(++sequence, value.ns, value.calibration, value.pose))
                                backoff = 250L
                            }
                        } finally {
                            client.close()
                        }
                    }
                } catch (cancelled: CancellationException) {
                    throw cancelled
                } catch (_: Exception) {
                    // Obtain a new single-use ticket after Wi-Fi, authorization or step changes.
                }
                delay(backoff)
                backoff = minOf(3000L, backoff * 2)
            }
        }
    }

    fun stop() {
        val old = stream
        stream = null
        job?.cancel()
        job = null
        old?.samples?.cancel()
    }
}
