package com.metaspine.mobile.data

import org.json.JSONObject

/** Per-upload-stream negotiation. Never reuse a capability across discovery generations. */
internal class LiveImuEncoding {
    private var endpoint: Any? = null
    private var supported = false
    private var rejected = false
    private var compactSupported = false
    private val compact = LiveImuCompactEncoder()

    fun useGzip(connectionKey: Any): Boolean {
        if (endpoint != connectionKey) {
            reset()
            endpoint = connectionKey
        }
        return supported && !rejected
    }

    fun encode(payload: JSONObject): JSONObject = if (compactSupported) compact.encode(payload) else payload

    fun observe(status: Int, encoding: String?, protocol: String? = null,
                snapshot: String? = null, snapshotRequired: String? = null) {
        if (status == 415) {
            supported = false
            rejected = true
        } else if (status in 200..299) {
            supported = encoding?.trim()?.equals("gzip", ignoreCase = true) == true
        }
        if (status in 200..299 || status == 400 || status == 415) {
            compactSupported = protocol == "2"
            if (!compactSupported) compact.reset()
        }
        if (status == 409 && snapshotRequired == "1") compact.requireSnapshot()
        if (status in 200..299 && compactSupported) compact.acknowledge(snapshot)
    }

    fun reset() {
        endpoint = null
        supported = false
        rejected = false
        compactSupported = false
        compact.reset()
    }

    companion object {
        const val PATH = "/api/training/live-imu"
        const val HEADER = "X-SpineFlow-Live-Imu-Encoding"
        const val PROTOCOL_HEADER = "X-SpineFlow-Live-Imu-Protocol"
        const val SNAPSHOT_HEADER = "X-SpineFlow-Imu-Snapshot"
        const val SNAPSHOT_REQUIRED_HEADER = "X-SpineFlow-Imu-Snapshot-Required"
    }
}
