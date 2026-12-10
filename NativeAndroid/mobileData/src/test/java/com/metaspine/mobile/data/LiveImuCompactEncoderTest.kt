package com.metaspine.mobile.data

import org.json.JSONArray
import org.json.JSONObject
import org.junit.Assert.*
import org.junit.Test
import java.io.File

class LiveImuCompactEncoderTest {
    private fun matrix() = JSONArray("[[1,0,0],[0,1,0],[0,0,1]]")
    private fun sample(sequence: Int = 1): JSONObject {
        val stamp = (9007199254740993L + (sequence - 1) * 50_000_000L).toString()
        val parts = listOf("left_hand", "right_hand", "left_lower_leg", "right_lower_leg", "waist")
        val calibration = JSONObject().put("version", 1).put("runtimeId", "runtime")
            .put("calibrationSessionId", 1).put("action", "hipthrust").put("startPose", "supine")
            .put("frame", sequence).put("supportStart", JSONArray("[0,0,0]"))
            .put("status", JSONObject().put("active", false).put("preparing", false).put("outcome", "complete")
                .put("remaining", sequence.toDouble() / 10).put("instruction", "校准🦴"))
            .put("modelReferences", JSONObject().also { refs -> parts.forEach { refs.put(it.uppercase(), matrix()) } })
            .put("calibration", JSONObject().put("calibrationEnabled", true).put("anchorEnabled", true)
                .put("armPriorEnabled", true).put("bridgeWaist", JSONObject.NULL).put("bridgeTrunk", JSONObject.NULL)
                .put("headings", JSONArray(List(5) { matrix() })).put("corrections", JSONArray(List(5) { matrix() }))
                .put("startPoseConstraint", JSONObject().put("weights", JSONArray("[0.12345678901234566,0]"))
                    .put("armWeights", JSONArray("[0,0]"))))
        return JSONObject().put("version", 1).put("deviceId", "phone").put("sessionId", "session").put("streamId", "stream")
            .put("itemIndex", 0).put("stepIndex", 0).put("actionId", "hip_thrust_curve_coach").put("side", "none")
            .put("sequence", sequence).put("state", "training").put("sentAtNs", stamp).put("droppedFrames", 0)
            .put("modelCalibration", calibration).put("extension", JSONObject("{\"nullable\":null,\"text\":\"训练\"}"))
            .put("frames", JSONArray(parts.mapIndexed { index, part -> JSONObject()
                .put("hardwareId", "sensor-$index").put("sensorId", 0).put("bodyPosition", "body:$part").put("protocolVersion", 22)
                .put("status", "OK").put("needsReset", false).put("capturedAtNs", stamp).put("rotationAtNs", stamp).put("accelerationAtNs", stamp)
                .put("quaternionWxyz", JSONArray("[1,0,0,0]")).put("referenceQuaternionWxyz", JSONArray("[0.5,0.5,0.5,0.5]"))
                .put("accelerationXyz", JSONArray("[0.12345678901234566,-9.876543210987654,1e-30]").put(2, -0.0)) }))
    }

    private fun pack(encoder: LiveImuCompactEncoder, batch: JSONObject) = encoder.encode(batch)
    private fun ref(batch: JSONObject) = batch.getJSONObject("calibrationRef")

    @Test fun dictionaryIsSelfContainedAndKeepsMidBatchBindingAndStatusChanges() {
        val batch = sample()
        val frames = batch.getJSONArray("frames")
        frames.put(JSONObject(frames.getJSONObject(0).toString()).put("status", "BUSY").put("needsReset", true))
        frames.put(JSONObject(frames.getJSONObject(0).toString()).put("bodyPosition", "body:waist"))
        val original = batch.toString()
        val packed = pack(LiveImuCompactEncoder(), batch)
        assertEquals(original, batch.toString())
        assertEquals(6, packed.getJSONArray("devices").length())
        val readings = packed.getJSONArray("frames")
        assertEquals(0, readings.getJSONObject(5).getInt("device"))
        assertEquals("BUSY", readings.getJSONObject(5).getString("status"))
        assertTrue(readings.getJSONObject(5).getBoolean("needsReset"))
        assertEquals(5, readings.getJSONObject(6).getInt("device"))
        assertFalse(readings.getJSONObject(0).has("hardwareId"))
        assertEquals(batch.getString("sentAtNs"), packed.getString("sentAtNs"))
    }

    @Test fun onlyExactAcknowledgementPermitsReferencesAndDynamicFieldsStillTravel() {
        val encoder = LiveImuCompactEncoder()
        val first = pack(encoder, sample())
        val id = ref(first).getLong("id")
        assertTrue(ref(first).has("value"))
        encoder.acknowledge((id + 1).toString())
        assertTrue(ref(pack(encoder, sample(2))).has("value"))
        encoder.acknowledge(id.toString())
        val next = pack(encoder, sample(3))
        assertFalse(ref(next).has("value"))
        assertEquals(id, ref(next).getLong("id"))
        val expectedStatus = sample(3).getJSONObject("modelCalibration").getJSONObject("status")
        val actualStatus = next.getJSONObject("modelCalibration").getJSONObject("status")
        assertEquals(expectedStatus.length(), actualStatus.length())
        expectedStatus.keys().forEach { assertEquals(expectedStatus.get(it), actualStatus.get(it)) }
        assertEquals(3, next.getJSONObject("modelCalibration").getInt("frame"))
        encoder.requireSnapshot()
        assertTrue(ref(pack(encoder, sample(4))).has("value"))
    }

    @Test fun anySnapshotChangeIncludingTinyNumericChangeUnderSameCalibrationIdGetsNewRevision() {
        val encoder = LiveImuCompactEncoder()
        val id = ref(pack(encoder, sample())).getLong("id")
        encoder.acknowledge(id.toString())
        val changed = sample(2)
        changed.getJSONObject("modelCalibration").getJSONObject("calibration")
            .getJSONObject("startPoseConstraint").getJSONArray("weights").put(0, Math.nextUp(0.12345678901234566))
        val next = ref(pack(encoder, changed))
        assertTrue(next.has("value"))
        assertTrue(next.getLong("id") > id)
        assertEquals(1, next.getJSONObject("value").getInt("calibrationSessionId"))
    }

    @Test fun nullMissingResetAndScopeChangesCannotReuseSnapshot() {
        val encoder = LiveImuCompactEncoder()
        val id = ref(pack(encoder, sample())).getLong("id")
        encoder.acknowledge(id.toString())
        val waiting = pack(encoder, sample(2).put("modelCalibration", JSONObject.NULL))
        assertTrue(waiting.has("modelCalibration") && waiting.isNull("modelCalibration"))
        assertFalse(waiting.has("calibrationRef"))
        val missing = sample(3).also { it.remove("modelCalibration") }
        assertFalse(pack(encoder, missing).has("modelCalibration"))
        assertTrue(ref(pack(encoder, sample(4))).getLong("id") > id)
        encoder.reset()
        assertTrue(ref(pack(encoder, sample(5))).has("value"))
        encoder.acknowledge(ref(pack(encoder, sample(6))).getLong("id").toString())
        assertTrue(ref(pack(encoder, sample(7).put("deviceId", "another"))).has("value"))
    }

    @Test fun jsonObjectOrderDoesNotInvalidateAnIdenticalSnapshot() {
        val encoder = LiveImuCompactEncoder()
        val id = ref(pack(encoder, sample())).getLong("id")
        encoder.acknowledge(id.toString())
        val next = sample(2)
        val original = next.getJSONObject("modelCalibration")
        val reordered = JSONObject()
        original.keys().asSequence().toList().reversed().forEach { reordered.put(it, original.get(it)) }
        next.put("modelCalibration", reordered)
        assertFalse(ref(pack(encoder, next)).has("value"))
    }

    @Test fun negativeZeroAndExactDoubleBitsSurviveWithoutTextParsing() {
        val source = sample()
        source.getJSONObject("modelCalibration").getJSONArray("supportStart").put(0, -0.0)
        val encoded = pack(LiveImuCompactEncoder(), source)
        val actual = encoded.getJSONArray("frames").getJSONObject(0).getJSONArray("accelerationXyz")
        val expected = source.getJSONArray("frames").getJSONObject(0).getJSONArray("accelerationXyz")
        for (index in 0..2) assertEquals(java.lang.Double.doubleToRawLongBits(expected.getDouble(index)), java.lang.Double.doubleToRawLongBits(actual.getDouble(index)))
        assertEquals(java.lang.Double.doubleToRawLongBits(-0.0), java.lang.Double.doubleToRawLongBits(
            ref(encoded).getJSONObject("value").getJSONArray("supportStart").getDouble(0)))
        assertTrue(encoded.toString().contains("-0"))
    }

    @Test fun emitsJvmWireFixtureForNodeDecoderInteroperability() {
        val encoder = LiveImuCompactEncoder()
        val rows = JSONArray()
        for (sequence in 1..6) {
            val original = sample(sequence)
            if (sequence == 3) original.getJSONObject("modelCalibration").put("supportStart", JSONArray("[0.00000000000000001,0,0]"))
            if (sequence == 4) original.put("modelCalibration", JSONObject.NULL)
            if (sequence == 5) original.remove("modelCalibration")
            val packed = pack(encoder, original)
            rows.put(JSONObject().put("original", original).put("packed", packed))
            if (packed.has("calibrationRef")) encoder.acknowledge(ref(packed).getLong("id").toString())
        }
        val file = File("build/imu-compact-jvm-fixture.json")
        file.parentFile?.mkdirs()
        file.writeText(rows.toString(), Charsets.UTF_8)
        assertEquals(6, rows.length())
    }
}
