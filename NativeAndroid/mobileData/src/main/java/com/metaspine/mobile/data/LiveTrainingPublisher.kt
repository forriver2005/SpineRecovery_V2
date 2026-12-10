package com.metaspine.mobile.data

import android.content.Context
import android.os.Build
import kotlinx.coroutines.*
import org.json.JSONObject

/** At most one request and one latest snapshot. Monitoring never blocks or queues training results. */
internal class LiveTrainingPublisher(private val context: Context, private val scope: CoroutineScope) {
    private var job: Job? = null
    private var latest: String? = null
    private var account: String? = null

    fun publish(accountId: String, raw: String) {
        if (account != accountId) { stop(); account = accountId }
        val value = JSONObject(raw)
            .put("deviceId", PatientCredentials.installationId(context))
            .put("deviceName", "${Build.MANUFACTURER} ${Build.MODEL}".take(80))
        latest = value.toString()
        if (job?.isActive == true) return
        job = scope.launch {
            while (isActive) {
                val snapshot = latest ?: break
                val token = PatientCredentials.patientToken(context, accountId) ?: break
                try {
                    PatientHttpTransport.shared.request("/api/training/live-progress", "POST", token, snapshot,
                        connectTimeoutMs = 2000, readTimeoutMs = 2000).requireSuccess("实时进度发送失败")
                    if (latest == snapshot) { latest = null; break }
                } catch (cancelled: CancellationException) { throw cancelled }
                catch (_: Exception) {
                    // Unity supplies fresh state every second. Never replay an obsolete backlog.
                    if (latest == snapshot) { latest = null; break }
                }
                delay(250)
            }
        }
    }

    fun stop() { job?.cancel(); job = null; latest = null; account = null }
}
