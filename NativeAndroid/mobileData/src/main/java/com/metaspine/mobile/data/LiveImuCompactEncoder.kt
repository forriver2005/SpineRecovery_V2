package com.metaspine.mobile.data

import org.json.JSONArray
import org.json.JSONObject

/** Wire-only codec. Sampling, calibration and model inputs are never computed here. */
internal class LiveImuCompactEncoder {
    private var scope: String? = null
    private var revision = 0L
    private var snapshot: JSONObject? = null
    private var snapshotKey: String? = null
    private var acknowledged = false

    fun reset() {
        scope = null
        snapshot = null
        snapshotKey = null
        acknowledged = false
        // Keep revision monotonic when reconnecting to a server that still has this stream cached.
    }

    fun requireSnapshot() { acknowledged = false }

    fun acknowledge(value: String?) {
        if (snapshot != null && value == revision.toString()) acknowledged = true
    }

    fun encode(raw: JSONObject): JSONObject {
        // Copy containers without parsing JSON text: Android's parser can turn -0 into integer 0.
        val batch = JSONObject()
        raw.keys().forEach { batch.put(it, raw.get(it)) }
        require(batch.getInt("version") == 1 && !batch.has("devices") && !batch.has("calibrationRef"))
        val nextScope = JSONArray(listOf("deviceId", "sessionId", "streamId", "itemIndex", "stepIndex", "actionId", "side")
            .map { batch.get(it) }).toString()
        if (scope != nextScope) { reset(); scope = nextScope }
        val devices = JSONArray()
        val indices = mutableMapOf<String, Int>()
        val sourceFrames = raw.getJSONArray("frames")
        val frames = JSONArray()
        for (i in 0 until sourceFrames.length()) {
            val source = sourceFrames.getJSONObject(i)
            val frame = JSONObject()
            source.keys().forEach { frame.put(it, source.get(it)) }
            require(!frame.has("device"))
            val metadata = JSONObject()
            DEVICE_FIELDS.forEach { metadata.put(it, frame.get(it)) }
            val index = indices.getOrPut(canonical(metadata)) {
                devices.put(metadata)
                devices.length() - 1
            }
            DEVICE_FIELDS.forEach(frame::remove)
            frame.put("device", index)
            frames.put(frame)
        }
        batch.put("version", 2).put("devices", devices).put("frames", frames)
        val calibration = batch.opt("modelCalibration")
        if (calibration is JSONObject) {
            val stable = JSONObject()
            calibration.keys().forEach { key -> if (key != "frame" && key != "status") stable.put(key, calibration.get(key)) }
            val key = canonical(stable)
            if (key != snapshotKey) {
                revision++
                snapshot = copyJson(stable) as JSONObject
                snapshotKey = key
                acknowledged = false
            }
            val reference = JSONObject().put("id", revision)
            if (!acknowledged) reference.put("value", snapshot)
            batch.put("calibrationRef", reference)
            batch.put("modelCalibration", JSONObject().put("frame", calibration.get("frame")).put("status", calibration.get("status")))
        } else {
            // Missing and explicit null must stay distinct; neither can reuse a stale calibration.
            snapshot = null; snapshotKey = null; acknowledged = false
        }
        return batch
    }

    companion object {
        private val DEVICE_FIELDS = listOf("hardwareId", "sensorId", "bodyPosition", "protocolVersion")

        private fun copyJson(value: Any?): Any? = when (value) {
            is JSONObject -> JSONObject().also { copy -> value.keys().forEach { copy.put(it, copyJson(value.get(it))) } }
            is JSONArray -> JSONArray().also { copy -> (0 until value.length()).forEach { copy.put(copyJson(value.get(it))) } }
            else -> value
        }

        private fun canonical(value: Any?): String = when (value) {
            is JSONObject -> value.keys().asSequence().toList().sorted().joinToString(",", "{", "}") {
                JSONObject.quote(it) + ":" + canonical(value.get(it))
            }
            is JSONArray -> (0 until value.length()).joinToString(",", "[", "]") { canonical(value.get(it)) }
            is String -> JSONObject.quote(value)
            else -> value.toString()
        }
    }
}
