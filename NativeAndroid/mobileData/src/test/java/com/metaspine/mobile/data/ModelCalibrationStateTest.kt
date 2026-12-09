package com.metaspine.mobile.data

import org.json.JSONObject
import org.junit.Assert.*
import org.junit.Test

class ModelCalibrationStateTest {
    @Test fun calibrationIsScopedFreshAndAllowsRuntimeRestart() {
        var time = 0L
        val state = ModelCalibrationState { time }
        val progress = JSONObject().put("sessionId", "training").put("itemIndex", 0)
        fun sample(runtime: String, frame: Int) = JSONObject().put("version", 1)
            .put("runtimeId", runtime).put("frame", frame).toString()
        state.update("training", 0, sample("first", 20))
        state.update("training", 0, sample("first", 19))
        assertEquals(20, state.forProgress(progress)!!.getInt("frame"))
        assertNull(state.forProgress(JSONObject(progress.toString()).put("itemIndex", 1)))
        assertNull(state.forProgress(JSONObject(progress.toString()).put("sessionId", "other")))
        time = 1_000_000_001L
        assertNull(state.forProgress(progress))
        state.update("training", 0, sample("restarted", 1))
        assertEquals("restarted", state.forProgress(progress)!!.getString("runtimeId"))
        state.clear()
        assertNull(state.forProgress(progress))
    }
}
