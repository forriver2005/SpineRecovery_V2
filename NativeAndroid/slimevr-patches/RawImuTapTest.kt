package dev.slimevr.tracking.trackers.udp

import io.github.axisangles.ktmath.Quaternion
import io.github.axisangles.ktmath.Vector3
import org.junit.jupiter.api.Test
import kotlin.test.*

class RawImuTapTest {
    @Test fun capturesOnlyReceivedFieldsWithoutMutatingRotationOrSynthesizingGyroscope() {
        val rotation=Quaternion(0.5f,0.5f,0.5f,0.5f)
        val acceleration=Vector3(1f,-2f,3f)
        val packet=UDPPacket23RotationAndAcceleration(rotation,acceleration)
        val fields=RawImuTap.values(packet)!!
        assertEquals(listOf(0.5f,0.5f,0.5f,0.5f),fields["quaternionWxyz"])
        assertEquals(listOf(1f,-2f,3f),fields["accelerationXyz"])
        assertEquals(rotation,packet.rotation)
        assertEquals(acceleration,packet.acceleration)
        assertEquals(setOf("quaternionWxyz","accelerationXyz"),fields.keys)
    }
    @Test fun preservesCorrectionTypeAndLeavesMissingAccelerationAbsent() {
        val fields=RawImuTap.values(UDPPacket17RotationData(Quaternion.IDENTITY,2,3))!!
        assertEquals(2,fields["rotationDataType"])
        assertEquals(3,fields["calibrationInfo"])
        assertFalse(fields.containsKey("accelerationXyz"))
        assertNull(RawImuTap.values(UDPPacket3Handshake()))
    }
}
