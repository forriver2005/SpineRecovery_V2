package com.metaspine.mobile.data
import org.junit.Assert.*
import org.junit.Test

class LiveImuBufferTest {
    @Test fun reconnectDropsOldDataAndKeepsOnlyBoundedFreshFrames() {
        val buffer=LiveImuBuffer()
        repeat(125) { buffer.offer("{\"capturedAtNs\":\"${it*1_000_000L}\"}") }
        assertEquals(25L,buffer.dropped)
        assertEquals(25,buffer.drain(250_000_000L).size)
        assertEquals(100L,buffer.dropped)
        assertTrue(buffer.drain(250_000_000L).isEmpty())
    }
}
