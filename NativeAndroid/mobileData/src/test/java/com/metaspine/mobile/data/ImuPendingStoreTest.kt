package com.metaspine.mobile.data

import org.json.JSONObject
import org.junit.Assert.*
import org.junit.Test
import java.io.File
import java.nio.file.Files
import java.util.UUID
import java.util.zip.GZIPInputStream

class ImuPendingStoreTest {
    private fun metadata()=JSONObject().put("id",UUID.randomUUID().toString()).put("accountId","a")
        .put("patientId","p1").put("format","spineflow-raw-imu-v1")
    @Test fun chunksSurviveRestartAndOnlyMatchingReceiptPermitsCleanup() {
        val root=Files.createTempDirectory("imu-spool").toFile()
        try {
            val store=ImuPendingStore(root)
            val info=metadata()
            val dir=store.create(info)
            val original=ByteArray(150_000) { (it%251).toByte() }
            File(dir,"capture.jsonl").writeBytes(original)
            val meta=store.seal(dir,info,true,100,2)
            val reloaded=ImuPendingStore(root).pending().single().second
            assertEquals(meta.toString(),reloaded.toString())
            assertEquals(3,meta.getInt("chunkCount"))
            val bytes=(0 until meta.getInt("chunkCount")).flatMap { GZIPInputStream(File(dir,"$it.gz").inputStream()).use { input -> input.readBytes().toList() } }.toByteArray()
            assertArrayEquals(original,bytes)
            val receipt=JSONObject().put("id",info.getString("id")).put("state","ready").put("sha256","bad")
            assertThrows(IllegalStateException::class.java) { store.acknowledge(dir,meta,receipt) }
            assertTrue(File(dir,"0.gz").exists())
            receipt.put("sha256",meta.getString("sha256"))
            store.acknowledge(dir,meta,receipt)
            assertTrue(store.pending().isEmpty())
            assertFalse(File(dir,"0.gz").exists())
        } finally { root.deleteRecursively() }
    }
    @Test fun crashRecoveryRetainsCompletePacketsAndMarksRecordingIncomplete() {
        val root=Files.createTempDirectory("imu-recovery").toFile()
        try {
            val store=ImuPendingStore(root)
            val dir=store.create(metadata())
            File(dir,"capture.jsonl").writeText("{\"type\":\"sensor\"}\n{unfinished")
            store.recover()
            val meta=store.pending().single().second
            assertFalse(meta.getBoolean("completed"))
            assertEquals(1,meta.getInt("packetCount"))
            assertEquals("{\"type\":\"sensor\"}\n",GZIPInputStream(File(dir,"0.gz").inputStream()).use { it.readBytes().toString(Charsets.UTF_8) })
            store.recover()
            assertEquals(1,store.pending().size)
        } finally { root.deleteRecursively() }
    }
}
