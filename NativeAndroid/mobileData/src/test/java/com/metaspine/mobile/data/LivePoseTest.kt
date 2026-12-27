package com.metaspine.mobile.data

import org.junit.Assert.*
import org.junit.Test
import java.nio.ByteBuffer
import java.nio.ByteOrder

class LivePoseTest {
    @Test fun backupRetainsEveryFrameAndStepWithoutNeedingASocket() {
        val folder = java.nio.file.Files.createTempDirectory("pose-backup").toFile()
        try {
            val backup = PoseBackup(folder)
            val pose = FloatArray(99)
            repeat(24) { pose[6 + 4 * it] = 1f }
            repeat(60) { i ->
                pose[0] = i.toFloat()
                backup.append(1, i / 30, i * 16000000L, 7, pose)
            }
            val data = folder.resolve("poses.gz")
            assertFalse(data.exists())
            backup.finish()
            val bytes = java.util.zip.GZIPInputStream(data.inputStream()).use { it.readBytes() }
            val frames = ByteBuffer.wrap(bytes).order(ByteOrder.LITTLE_ENDIAN)
            repeat(60) { i ->
                assertEquals(1, frames.int)
                assertEquals(i / 30, frames.int)
                pose[0] = i.toFloat()
                val packet = ByteArray(PoseWire.SIZE)
                frames.get(packet)
                assertArrayEquals(PoseWire.encode(i + 1, i * 16000000L, 7, pose), packet)
            }
            assertFalse(frames.hasRemaining())
        } finally { folder.deleteRecursively() }
    }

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
