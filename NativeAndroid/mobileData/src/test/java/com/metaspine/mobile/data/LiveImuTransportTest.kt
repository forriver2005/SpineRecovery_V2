package com.metaspine.mobile.data

import kotlinx.coroutines.runBlocking
import org.junit.Assert.*
import org.junit.Test
import java.io.ByteArrayInputStream
import java.io.ByteArrayOutputStream
import java.net.HttpURLConnection
import java.net.URL

class LiveImuTransportTest {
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
