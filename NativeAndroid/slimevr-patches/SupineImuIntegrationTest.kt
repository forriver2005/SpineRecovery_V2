package com.metaspine.training

import dev.slimevr.tracking.trackers.Tracker
import dev.slimevr.tracking.trackers.TrackerPosition
import io.github.axisangles.ktmath.Quaternion
import org.junit.jupiter.api.AfterEach
import org.junit.jupiter.api.Test
import kotlin.math.sqrt
import kotlin.test.*

class SupineImuIntegrationTest {
    @AfterEach fun clearCalibration() { SupinePose.active = emptyMap() }

    @Test fun calibrationAdjustsSkeletonOutputAndLeavesRawSensorRotationUnchanged() {
        val tracker = Tracker(null, 1, "imu", trackerPosition = TrackerPosition.WAIST,
            hasRotation = true, isInternal = true, trackRotDirection = false)
        val raw = tracker.getRawRotation()
        assertFalse(SupinePose.isCalibrated(tracker))
        val original = tracker.getRotationNoResetSmooth()
        assertEquals(raw, original)
        SupinePose.active = mapOf(tracker to SupinePose.Fit(
            SupinePose.Q(1.0, 0.0, 0.0, 0.0), SupinePose.Q(raw), "WAIST"))
        val calibrated = tracker.getRotationNoResetSmooth()
        assertTrue(SupinePose.isCalibrated(tracker))
        assertEquals(sqrt(0.5).toFloat(), calibrated.w, 0.00001f)
        assertEquals(sqrt(0.5).toFloat(), calibrated.x, 0.00001f)
        assertEquals(raw, tracker.getRawRotation())
        tracker.trackerPosition = TrackerPosition.CHEST
        assertFalse(SupinePose.isCalibrated(tracker))
        assertEquals(original, tracker.getRotationNoResetSmooth(), "Changed bindings must not reuse old calibration")
    }

    @Test fun javaFactoryRetainsQuaternionComponentsAndHemisphere() {
        val method = Quaternion::class.java.getMethod("ofLab", Float::class.javaPrimitiveType,
            Float::class.javaPrimitiveType, Float::class.javaPrimitiveType, Float::class.javaPrimitiveType)
        val q = method.invoke(null, -2f, 3f, -4f, 5f) as Quaternion
        assertEquals(Quaternion(-2f, 3f, -4f, 5f), q)
    }
}
