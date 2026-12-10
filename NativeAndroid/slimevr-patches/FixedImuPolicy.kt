package dev.slimevr.tracking.trackers

import dev.slimevr.tracking.trackers.udp.UDPDevice
import java.util.Locale

/** Preserves the fixed IMU binding policy shipped with the Unity runtime. */
object FixedImuPolicy {
    @Volatile var slots: Map<String, TrackerPosition>? = null

    fun accepts(hardwareId: String?): Boolean =
        slots?.containsKey(hardwareId?.uppercase(Locale.ROOT)) ?: true

    fun position(tracker: Tracker, requested: TrackerPosition?): TrackerPosition? {
        val device = tracker.device as? UDPDevice ?: return requested
        val active = slots ?: return requested
        return active[device.hardwareIdentifier.uppercase(Locale.ROOT)]
    }
}
