package com.metaspine.mobile.data

import org.junit.Assert.*
import org.junit.Test
import java.nio.ByteBuffer
import java.nio.ByteOrder

class LivePoseTest {
    @Test fun encodesLittleEndianUnitySampleWithoutHoldingTheInputArray() {
        val pose = FloatArray(99)
        pose[0] = -1.25f
        repeat(24) { pose[6 + 4 * it] = 1f }
        val bytes = PoseWire.encode(42, 999500000L, 7, pose)
        pose.fill(100f)
        val buffer = ByteBuffer.wrap(bytes).order(ByteOrder.LITTLE_ENDIAN)
        assertEquals(416, bytes.size)
        assertEquals(42, buffer.int)
        assertEquals(999.5, buffer.double, 0.0001)
        assertEquals("SFP1", String(bytes,12,4,Charsets.US_ASCII))
        assertEquals(7, buffer.getInt(16))
        assertEquals(-1.25f, buffer.getFloat(20), 0f)
        repeat(24) { assertEquals(1f,buffer.getFloat(44 + 16 * it),0f) }
    }

    @Test fun rejectsTruncatedOrNonFiniteData() {
        assertThrows(IllegalArgumentException::class.java) { PoseWire.encode(1,1,1,FloatArray(98)) }
        assertThrows(IllegalArgumentException::class.java) { PoseWire.encode(1,1,1,FloatArray(99){Float.NaN}) }
    }
}
