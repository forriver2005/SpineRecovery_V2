package com.metaspine.mobile.data

/** Per-upload-stream negotiation. Never reuse a capability across discovery generations. */
internal class LiveImuEncoding {
    private var endpoint: Any? = null
    private var supported = false
    private var rejected = false

    fun useGzip(connectionKey: Any): Boolean {
        if (endpoint != connectionKey) {
            reset()
            endpoint = connectionKey
        }
        return supported && !rejected
    }

    fun observe(status: Int, encoding: String?) {
        if (status == 415) {
            supported = false
            rejected = true
        } else if (status in 200..299) {
            supported = encoding?.trim()?.equals("gzip", ignoreCase = true) == true
        }
    }

    fun reset() {
        endpoint = null
        supported = false
        rejected = false
    }

    companion object {
        const val PATH = "/api/training/live-imu"
        const val HEADER = "X-SpineFlow-Live-Imu-Encoding"
    }
}
