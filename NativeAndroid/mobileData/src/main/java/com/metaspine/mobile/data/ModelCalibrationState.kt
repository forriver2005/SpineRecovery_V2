package com.metaspine.mobile.data

import org.json.JSONObject

/** Updated on main, read by the HTTP writer; scoped to a training session/item. */
internal class ModelCalibrationState(private val now: () -> Long = System::nanoTime) {
    private data class Snapshot(val session: String, val item: Int, val time: Long, val value: JSONObject)
    @Volatile private var snapshot: Snapshot? = null

    fun update(sessionId: String, itemIndex: Int, raw: String) {
        val next = JSONObject(raw)
        require(next.getInt("version") == 1)
        val current = snapshot
        if (current?.session == sessionId && current.item == itemIndex &&
            current.value.getString("runtimeId") == next.getString("runtimeId") &&
            next.getLong("frame") < current.value.getLong("frame")) return
        snapshot = Snapshot(sessionId, itemIndex, now(), next)
    }

    fun forProgress(progress: JSONObject): JSONObject? = snapshot?.takeIf {
        it.session == progress.getString("sessionId") && it.item == progress.getInt("itemIndex") &&
            now() - it.time <= 1_000_000_000L
    }?.value

    fun clear() { snapshot = null }
}
