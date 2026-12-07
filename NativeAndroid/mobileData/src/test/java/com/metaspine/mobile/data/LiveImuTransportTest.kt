package com.metaspine.mobile.data

import kotlinx.coroutines.runBlocking
import org.junit.Assert.*
import org.junit.Test
import java.io.ByteArrayInputStream
import java.io.ByteArrayOutputStream
import java.net.HttpURLConnection
import java.net.URL
import java.io.IOException
import java.util.zip.GZIPInputStream
import org.json.JSONObject

class LiveImuTransportTest {
    private class Connection(
        private val status: Int = 200,
        private val capability: String? = "gzip",
        host: String = "127.0.0.1",
        private val fail: Boolean = false,
        private val protocol: String? = null,
        private val snapshot: String? = null,
        private val needsSnapshot: Boolean = false
    ) : HttpURLConnection(URL("http://$host/api/training/live-imu")) {
        val output = ByteArrayOutputStream()
        var encoding: String? = null
        var sentContentType: String? = null
        var established = false
        override fun connect() {
            encoding = getRequestProperty("Content-Encoding")
            sentContentType = getRequestProperty("Content-Type")
            established = true
            connected = true // Setting headers after this must fail, as on a real connection.
        }
        override fun disconnect() {}
        override fun usingProxy() = false
        override fun getOutputStream() = output
        override fun getInputStream() = ByteArrayInputStream("{\"code\":0}".toByteArray())
        override fun getHeaderField(name: String): String? = when (name) {
            LiveImuEncoding.HEADER -> capability
            LiveImuEncoding.PROTOCOL_HEADER -> protocol
            LiveImuEncoding.SNAPSHOT_HEADER -> snapshot
            LiveImuEncoding.SNAPSHOT_REQUIRED_HEADER -> if (needsSnapshot) "1" else null
            else -> null
        }
        override fun getResponseCode(): Int {
            if (fail) throw IOException("connection lost")
            return status
        }
    }

    private suspend fun send(connection: Connection, encoding: LiveImuEncoding, body: String): PatientHttpTransport.Response =
        PatientHttpTransport({ "http://127.0.0.1" }, { connection }).request(
            LiveImuEncoding.PATH, "POST", "pat_test", liveImuEncoding = encoding,
            liveBody = if (body.contains("\"version\":1")) null else { { assertTrue(connection.established); body } },
            liveImuBody = if (body.contains("\"version\":1")) { { assertTrue(connection.established); JSONObject(body) } } else null)

    private fun compactPayload(sequence: Int) = """{"version":1,"deviceId":"phone","sessionId":"session","streamId":"stream","itemIndex":0,"stepIndex":0,"actionId":"hip_thrust_curve_coach","side":"none","sequence":$sequence,"frames":[],"modelCalibration":{"runtimeId":"runtime","calibrationSessionId":1,"frame":$sequence,"status":{"remaining":$sequence},"matrix":[0.12345678901234566]}}"""
    private fun sentJson(connection: Connection): JSONObject {
        val bytes = if (connection.encoding == "gzip") GZIPInputStream(ByteArrayInputStream(connection.output.toByteArray())).use { it.readBytes() }
            else connection.output.toByteArray()
        return JSONObject(String(bytes, Charsets.UTF_8))
    }

    @Test fun protocolNegotiationAcknowledgementAndMissingCacheRecoveryUseFreshBatches() = runBlocking {
        val state = LiveImuEncoding()
        val first = Connection(protocol = "2")
        send(first, state, compactPayload(1))
        assertEquals(1, sentJson(first).getInt("version"))
        val full = Connection(protocol = "2", snapshot = "1")
        send(full, state, compactPayload(2))
        assertEquals("gzip", full.encoding)
        assertEquals(2, sentJson(full).getInt("version"))
        assertTrue(sentJson(full).getJSONObject("calibrationRef").has("value"))
        val missing = Connection(status = 409, protocol = "2", needsSnapshot = true)
        val response = send(missing, state, compactPayload(3))
        assertTrue(response.liveImuSnapshotRequired)
        assertFalse(sentJson(missing).getJSONObject("calibrationRef").has("value"))
        val recovery = Connection(protocol = "2", snapshot = "1")
        send(recovery, state, compactPayload(4))
        assertTrue(sentJson(recovery).getJSONObject("calibrationRef").has("value"))
        assertEquals(4, sentJson(recovery).getInt("sequence"))
    }

    @Test fun oldProtocolAndDowngradeKeepFullJsonAndReconnectRenegotiates() = runBlocking {
        val state = LiveImuEncoding()
        send(Connection(), state, compactPayload(1))
        val legacy = Connection(protocol = "2")
        send(legacy, state, compactPayload(2))
        assertEquals(1, sentJson(legacy).getInt("version"))
        val downgraded = Connection(status = 400)
        send(downgraded, state, compactPayload(3))
        assertEquals(2, sentJson(downgraded).getInt("version"))
        val next = Connection(protocol = "2")
        send(next, state, compactPayload(4))
        assertEquals(1, sentJson(next).getInt("version"))
        try { send(Connection(fail = true), state, compactPayload(5)); fail("expected IO failure") }
        catch (_: IOException) {}
        val reconnected = Connection(protocol = "2")
        send(reconnected, state, compactPayload(6))
        assertNull(reconnected.encoding)
        assertEquals(1, sentJson(reconnected).getInt("version"))
    }

    @Test fun negotiatedGzipPreservesEveryUtf8ByteAndHeaderOrdering() = runBlocking {
        val state = LiveImuEncoding()
        val payload = """{"sentAtNs":"9223372036854775806","quaternionWxyz":[0.12345678901234567,-0.0,1e-30,0.9999999999999999],"modelCalibration":{"name":"校准🦴","values":[${List(1000) { "0.12345678901234567" }.joinToString(",")}]}}"""
        val first = Connection()
        send(first, state, payload)
        assertNull(first.encoding)
        assertArrayEquals(payload.toByteArray(Charsets.UTF_8), first.output.toByteArray())
        val next = Connection()
        send(next, state, payload)
        assertEquals("gzip", next.encoding)
        assertEquals("application/json; charset=utf-8", next.sentContentType)
        val raw = GZIPInputStream(ByteArrayInputStream(next.output.toByteArray())).use { it.readBytes() }
        assertArrayEquals(payload.toByteArray(Charsets.UTF_8), raw)
        assertTrue(next.output.size() < raw.size)
    }

    @Test fun oldServerKeepsReceivingPlainJson() = runBlocking {
        val state = LiveImuEncoding()
        repeat(3) {
            val connection = Connection(capability = null)
            send(connection, state, "{\"sequence\":$it}")
            assertNull(connection.encoding)
        }
    }

    @Test fun unsupportedEncodingFallsBackOnNextFreshBatchWithoutRetrying() = runBlocking {
        val state = LiveImuEncoding()
        send(Connection(), state, "{\"sequence\":1}")
        val rejected = Connection(status = 415)
        assertEquals(415, send(rejected, state, "{\"sequence\":2}").status)
        assertEquals("gzip", rejected.encoding)
        for (sequence in 3..4) {
            val next = Connection()
            send(next, state, "{\"sequence\":$sequence}")
            assertNull(next.encoding)
            assertEquals("{\"sequence\":$sequence}", next.output.toString("UTF-8"))
        }
    }

    @Test fun ioFailureRequiresFreshCapabilityNegotiation() = runBlocking {
        val state = LiveImuEncoding()
        send(Connection(), state, "{}")
        try {
            send(Connection(fail = true), state, "{}")
            fail("expected IO failure")
        } catch (_: IOException) {}
        val next = Connection()
        send(next, state, "{\"sequence\":3}")
        assertNull(next.encoding)
    }

    @Test fun endpointChangeAndNewStreamDoNotInheritCapabilities() = runBlocking {
        val state = LiveImuEncoding()
        send(Connection(), state, "{}")
        val other = Connection(host = "127.0.0.2")
        send(other, state, "{}")
        assertNull(other.encoding)
        val newStream = Connection()
        send(newStream, LiveImuEncoding(), "{}")
        assertNull(newStream.encoding)
    }

    @Test fun discoveryEpochChangeRenegotiatesEvenAtTheSameAddress() {
        val state = LiveImuEncoding()
        val resolver = Any()
        assertFalse(state.useGzip(resolver to 1L))
        state.observe(200, "gzip")
        assertTrue(state.useGzip(resolver to 1L))
        assertFalse(state.useGzip(resolver to 2L))
        state.observe(200, "gzip")
        assertFalse(state.useGzip(Any() to 2L))
    }

    @Test fun unrelatedRequestsCannotOptIntoLiveCompression() = runBlocking {
        try {
            PatientHttpTransport({ "http://127.0.0.1" }, { error("must not connect") })
                .request("/api/training/upload", "POST", liveBody = { "{}" }, liveImuEncoding = LiveImuEncoding())
            fail("expected invalid compression scope")
        } catch (_: IllegalArgumentException) {}
    }

    @Test fun liveBatchIsCreatedAfterConnectionSetupInsteadOfBeforeDiscovery() = runBlocking {
        val output=ByteArrayOutputStream()
        var established=false
        val connection=object:HttpURLConnection(URL("http://127.0.0.1/api/training/live-imu")) {
            override fun connect() { established=true }
            override fun disconnect() {}
            override fun usingProxy()=false
            override fun getOutputStream()=output
            override fun getInputStream()=ByteArrayInputStream("{\"code\":0}".toByteArray())
            override fun getResponseCode()=200
        }
        val transport=PatientHttpTransport({"http://127.0.0.1"},{connection})
        transport.request("/api/training/live-imu","POST","pat_test",liveBody={
            assertTrue(established)
            "{\"fresh\":true}"
        }).requireSuccess("failed")
        assertEquals("{\"fresh\":true}",output.toString("UTF-8"))
    }
}
