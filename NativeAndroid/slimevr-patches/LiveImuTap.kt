package dev.slimevr.tracking.trackers.udp

import com.fasterxml.jackson.databind.ObjectMapper
import com.metaspine.training.SupinePose
import dev.slimevr.tracking.trackers.Tracker
import io.github.axisangles.ktmath.Quaternion
import io.github.axisangles.ktmath.Vector3
import java.util.function.Consumer

/** Called AFTER processPacket/dataTick: reference rotation is exactly the SolarXR output. */
object LiveImuTap {
    private val json = ObjectMapper()
    private var listener: Consumer<String>? = null
    private data class Reading(var rotation: Quaternion? = null, var acceleration: Vector3? = null,
                               var rotationNs: Long = 0, var accelerationNs: Long = 0)
    private val readings = mutableMapOf<Tracker, Reading>()

    @JvmStatic @Synchronized fun setListener(value: Consumer<String>?) {
        listener = value
        readings.clear()
    }

    @Synchronized fun record(packets: List<UDPPacket>, device: UDPDevice?) {
        val sink = listener ?: return
        if (device == null) return
        val now = System.nanoTime()
        val changed = linkedMapOf<Tracker, Int>()
        for (packet in packets) {
            if (packet !is SensorSpecificPacket) continue
            val tracker = device.getTracker(packet.sensorId) ?: continue
            if (!tracker.isImu() || tracker.trackerPosition == null) continue
            val rotation = rotation(packet)
            val acceleration = when (packet) {
                is UDPPacket4Acceleration -> packet.acceleration
                is UDPPacket23RotationAndAcceleration -> packet.acceleration
                else -> null
            }
            if (rotation == null && acceleration == null) continue
            val reading = readings.getOrPut(tracker) { Reading() }
            if (rotation != null) { reading.rotation = rotation; reading.rotationNs = now }
            if (acceleration != null) { reading.acceleration = acceleration; reading.accelerationNs = now }
            changed[tracker] = packet.sensorId
        }
        for ((tracker, sensorId) in changed) {
            val reading = readings.getValue(tracker)
            val raw = reading.rotation ?: continue
            val accel = reading.acceleration ?: continue
            // Missing or stale measurements stay missing; never synthesize zero IMUs.
            if (now - minOf(reading.rotationNs, reading.accelerationNs) > 150_000_000L) continue
            val adjusted = tracker.getRotation()
            sink.accept(json.writeValueAsString(mapOf(
                "hardwareId" to device.hardwareIdentifier, "sensorId" to sensorId,
                "bodyPosition" to tracker.trackerPosition!!.designation,
                "protocolVersion" to device.protocolVersion, "status" to tracker.status.name,
                "needsReset" to (tracker.needReset && !SupinePose.isCalibrated(tracker)),
                "capturedAtNs" to now.toString(), "rotationAtNs" to reading.rotationNs.toString(),
                "accelerationAtNs" to reading.accelerationNs.toString(),
                "quaternionWxyz" to listOf(raw.w, raw.x, raw.y, raw.z),
                "referenceQuaternionWxyz" to listOf(adjusted.w, adjusted.x, adjusted.y, adjusted.z),
                "accelerationXyz" to listOf(accel.x, accel.y, accel.z)
            )))
        }
    }

    internal fun rotation(packet: UDPPacket): Quaternion? = when (packet) {
        is RotationPacket -> packet.rotation
        is UDPPacket17RotationData -> if (packet.dataType == UDPPacket17RotationData.DATA_TYPE_NORMAL) packet.rotation else null
        else -> null
    }
}
