package com.metaspine.mobile.data

import org.json.JSONObject
import java.util.ArrayDeque

/** A short live window only. No persistence and no replay of disconnected training. */
internal class LiveImuBuffer {
    private val frames = ArrayDeque<JSONObject>()
    var dropped: Long = 0; private set
    @Synchronized fun offer(raw: String) {
        if (frames.size == 100) { frames.removeFirst(); dropped++ }
        frames.addLast(JSONObject(raw))
    }
    @Synchronized fun drain(nowNs: Long): List<JSONObject> {
        val result = mutableListOf<JSONObject>()
        while (frames.isNotEmpty()) {
            val frame = frames.removeFirst()
            if (nowNs - frame.getString("capturedAtNs").toLong() in 0..150_000_000L) result.add(frame)
            else dropped++
        }
        return result
    }
}
