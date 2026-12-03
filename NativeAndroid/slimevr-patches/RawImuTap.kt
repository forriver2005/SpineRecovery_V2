package dev.slimevr.tracking.trackers.udp

import com.fasterxml.jackson.databind.ObjectMapper
import java.net.DatagramPacket
import java.util.Base64
import java.util.function.Consumer

/** Read-only tap before server coordinate, mounting, filtering and skeleton transforms. */
object RawImuTap {
    @Volatile private var listener: Consumer<String>? = null
    private val json = ObjectMapper()

    @JvmStatic fun setListener(value: Consumer<String>?) { listener = value }

    fun record(datagram: DatagramPacket, packets: List<UDPPacket>, connection: UDPDevice?) {
        val sink = listener ?: return
        val device = connection ?: return
        val rows = packets.mapNotNull { packet ->
            val fields = values(packet) ?: return@mapNotNull null
            val sensor = (packet as SensorSpecificPacket).sensorId
            val tracker = device.getTracker(sensor) ?: return@mapNotNull null
            if (!tracker.isImu() || tracker.trackerPosition == null) return@mapNotNull null
            fields + mapOf("packetType" to packet.packetId, "sensorId" to sensor,
                "bodyPosition" to tracker.trackerPosition?.designation)
        }
        if (rows.isEmpty()) return
        // Preserve wire bytes too: compact quaternion decoding may normalize values.
        sink.accept(json.writeValueAsString(mapOf(
            "type" to "sensor", "receivedAtUnixMs" to System.currentTimeMillis(),
            "receivedAtMonotonicNs" to System.nanoTime().toString(),
            "hardwareId" to device.hardwareIdentifier, "protocolVersion" to device.protocolVersion,
            "packetNumber" to device.lastPacketNumber.toString(), "samples" to rows,
            "udpBase64" to Base64.getEncoder().encodeToString(datagram.data.copyOfRange(datagram.offset, datagram.offset + datagram.length))
        )))
    }

    internal fun values(packet: UDPPacket): Map<String, Any>? {
        val result = linkedMapOf<String, Any>()
        val rotation = when (packet) {
            is RotationPacket -> packet.rotation
            is UDPPacket17RotationData -> packet.rotation
            else -> null
        }
        if (rotation != null) result["quaternionWxyz"] = listOf(rotation.w, rotation.x, rotation.y, rotation.z)
        val acceleration = when (packet) {
            is UDPPacket4Acceleration -> packet.acceleration
            is UDPPacket23RotationAndAcceleration -> packet.acceleration
            else -> null
        }
        if (acceleration != null) result["accelerationXyz"] = listOf(acceleration.x, acceleration.y, acceleration.z)
        when (packet) {
            is UDPPacket17RotationData -> {
                result["rotationDataType"] = packet.dataType
                result["calibrationInfo"] = packet.calibrationInfo
            }
            is UDPPacket18MagnetometerAccuracy -> result["magnetometerAccuracy"] = packet.accuracyInfo
            is UDPPacket20Temperature -> result["temperature"] = packet.temperature
            else -> {}
        }
        return result.takeIf { it.isNotEmpty() }
    }
}
