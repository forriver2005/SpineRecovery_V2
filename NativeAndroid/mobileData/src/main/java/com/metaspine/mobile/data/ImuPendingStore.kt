package com.metaspine.mobile.data

import org.json.JSONObject
import java.io.File
import java.security.MessageDigest
import java.time.Instant
import java.util.zip.GZIPOutputStream

/** Durable, account-bound action files; only a verified server receipt permits cleanup. */
internal class ImuPendingStore(val root: File) {
    init { root.mkdirs() }
    fun create(info: JSONObject): File {
        val directory = File(root, info.getString("id"))
        check(directory.mkdir()) { "IMU 记录目录创建失败" }
        atomicJson(File(directory, "open.json"), info)
        return directory
    }
    fun seal(directory: File, info: JSONObject, completed: Boolean, packetCount: Long, dropped: Long): JSONObject {
        val raw = File(directory, "capture.jsonl")
        val digest = MessageDigest.getInstance("SHA-256")
        var index = 0
        var size = 0L
        raw.inputStream().buffered().use { input ->
            while (true) {
                val buffer = ByteArray(CHUNK_BYTES)
                var length = 0
                while (length < buffer.size) {
                    val count = input.read(buffer,length,buffer.size-length)
                    if (count < 0) break
                    length += count
                }
                val bytes = buffer.copyOf(length)
                if (bytes.isEmpty()) break
                check(index < MAX_CHUNKS) { "IMU 单项数据超过容量限制" }
                digest.update(bytes)
                size += bytes.size
                File(directory, "$index.gz").outputStream().use { output -> GZIPOutputStream(output).use { it.write(bytes) } }
                index++
            }
        }
        val metadata = JSONObject(info.toString()).put("endedAt", Instant.now().toString())
            .put("completed", completed).put("packetCount", packetCount).put("droppedPackets", dropped)
            .put("chunkCount", index).put("rawBytes", size).put("sha256", hex(digest.digest()))
        atomicJson(File(directory,"pending.json"), metadata)
        File(directory,"open.json").delete()
        raw.delete()
        return metadata
    }
    fun pending(): List<Pair<File, JSONObject>> = root.listFiles().orEmpty().filter { it.isDirectory }
        .mapNotNull { directory -> File(directory,"pending.json").takeIf { it.isFile }?.let { directory to JSONObject(it.readText()) } }
    fun acknowledge(directory: File, metadata: JSONObject, receipt: JSONObject) {
        check(receipt.getString("id") == metadata.getString("id") && receipt.getString("state") == "ready" &&
            receipt.getString("sha256") == metadata.getString("sha256")) { "IMU 上传回执不匹配" }
        atomicJson(File(directory,"receipt.json"), receipt)
        File(directory,"pending.json").delete()
        directory.listFiles().orEmpty().filter { it.extension == "gz" }.forEach { it.delete() }
    }
    fun recover() {
        for (directory in root.listFiles().orEmpty().filter { it.isDirectory }) {
            val open = File(directory,"open.json")
            if (!open.isFile || File(directory,"pending.json").exists()) continue
            val raw = File(directory,"capture.jsonl")
            if (!raw.exists()) raw.writeText("")
            // A killed process may leave the final JSON line incomplete.
            java.io.RandomAccessFile(raw,"rw").use { file ->
                var end = file.length()
                while (end > 0) { file.seek(end - 1); if (file.read() == 10) break; end-- }
                file.setLength(end)
            }
            val packets = raw.useLines { lines -> lines.count { it.contains("\"type\":\"sensor\"") }.toLong() }
            val info = JSONObject(open.readText()).put("interrupted", true)
            seal(directory,info,false,packets,0)
        }
    }
    companion object {
        const val CHUNK_BYTES = 64 * 1024
        const val MAX_CHUNKS = 2048
        fun hex(bytes: ByteArray) = bytes.joinToString("") { "%02x".format(it.toInt() and 255) }
        fun sha(bytes: ByteArray) = hex(MessageDigest.getInstance("SHA-256").digest(bytes))
        fun atomicJson(file: File, json: JSONObject) {
            val next = File(file.parentFile,file.name + ".next")
            next.outputStream().use { stream -> stream.write(json.toString().toByteArray(Charsets.UTF_8)); stream.fd.sync() }
            check(next.renameTo(file)) { "IMU 状态保存失败" }
        }
    }
}
