package dev.slimevr.tracking.trackers

import dev.slimevr.tracking.trackers.udp.UDPDevice
import org.junit.jupiter.api.Test
import java.net.InetAddress
import java.net.InetSocketAddress
import kotlin.test.*

class FixedImuPolicyTest {
    @Test fun bindingsRemainLockedAndRebindingRejectsOldDevices() {
        val old = "AA:BB:CC:DD:EE:01"
        val next = "AA:BB:CC:DD:EE:02"
        val device = UDPDevice(InetSocketAddress("127.0.0.1", 9000), InetAddress.getLoopbackAddress(), old)
        val tracker = Tracker(device, 1, "imu", trackerPosition = TrackerPosition.CHEST, isInternal = true)
        try {
            FixedImuPolicy.slots = mapOf(old to TrackerPosition.WAIST)
            assertTrue(FixedImuPolicy.accepts(old.lowercase()))
            assertFalse(FixedImuPolicy.accepts(next))
            assertEquals(TrackerPosition.WAIST, tracker.trackerPosition)
            tracker.trackerPosition = TrackerPosition.CHEST
            assertEquals(TrackerPosition.WAIST, tracker.trackerPosition)
            FixedImuPolicy.slots = mapOf(next to TrackerPosition.WAIST)
            assertFalse(FixedImuPolicy.accepts(old))
            assertNull(tracker.trackerPosition)
            FixedImuPolicy.slots = null
            assertTrue(FixedImuPolicy.accepts(old))
            assertTrue(FixedImuPolicy.accepts(next))
        } finally { FixedImuPolicy.slots = null }
    }
}
