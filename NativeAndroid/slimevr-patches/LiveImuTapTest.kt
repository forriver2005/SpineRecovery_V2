package dev.slimevr.tracking.trackers.udp

import com.fasterxml.jackson.databind.ObjectMapper
import dev.slimevr.tracking.trackers.Tracker
import dev.slimevr.tracking.trackers.TrackerPosition
import dev.slimevr.tracking.trackers.TrackerStatus
import io.github.axisangles.ktmath.Quaternion
import io.github.axisangles.ktmath.Vector3
import java.net.InetAddress
import java.net.InetSocketAddress
import java.util.function.Consumer
import org.junit.jupiter.api.AfterEach
import org.junit.jupiter.api.Test
import kotlin.test.*

class LiveImuTapTest {
    @AfterEach fun clear() { LiveImuTap.setListener(null) }
    @Test fun correctionPacketsAreNotUsedAsMeasuredOrientation() {
        assertNull(LiveImuTap.rotation(UDPPacket17RotationData(Quaternion.IDENTITY,2,3)))
        assertEquals(Quaternion.IDENTITY,LiveImuTap.rotation(UDPPacket17RotationData(Quaternion.IDENTITY,1,0)))
    }
    @Test fun sendsActualAdjustedRotationAndClearsMeasurementsOnStop() {
        val device=UDPDevice(InetSocketAddress("127.0.0.1",6969),InetAddress.getLoopbackAddress(),"test-device")
        device.protocolVersion=22
        val tracker=Tracker(null,0,"test",trackerPosition=TrackerPosition.WAIST,
            hasRotation=true,isInternal=true,trackRotDirection=false,imuType=IMUType.UNKNOWN)
        tracker.status=TrackerStatus.OK
        device.trackers[0]=tracker
        val adjusted=Quaternion(0.5f,0.5f,0.5f,0.5f)
        tracker.setRotation(adjusted)
        val received=mutableListOf<String>()
        LiveImuTap.setListener(Consumer { received.add(it) })
        LiveImuTap.record(listOf(UDPPacket17RotationData(Quaternion.IDENTITY,1,0)),device)
        assertTrue(received.isEmpty(),"Missing acceleration must not be filled with zeros")
        LiveImuTap.record(listOf(UDPPacket23RotationAndAcceleration(Quaternion.IDENTITY,Vector3(1f,2f,3f))),device)
        val frame=ObjectMapper().readTree(received.single())
        assertEquals(listOf(1.0,0.0,0.0,0.0),frame["quaternionWxyz"].map{it.asDouble()})
        assertEquals(listOf(0.5,0.5,0.5,0.5),frame["referenceQuaternionWxyz"].map{it.asDouble()})
        assertEquals(tracker.needReset, frame["needsReset"].asBoolean())
        assertEquals(adjusted,tracker.getRawRotation())
        LiveImuTap.setListener(null)
        LiveImuTap.setListener(Consumer { received.add(it) })
        LiveImuTap.record(listOf(UDPPacket17RotationData(Quaternion.IDENTITY,1,0)),device)
        assertEquals(1,received.size)
    }
}
