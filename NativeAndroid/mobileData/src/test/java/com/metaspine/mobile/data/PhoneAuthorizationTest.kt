package com.metaspine.mobile.data

import kotlinx.coroutines.runBlocking
import org.junit.Assert.*
import org.junit.Test
import java.net.HttpURLConnection

class PhoneAuthorizationTest {
    private fun denied(pairingRequired: Boolean) = PatientHttpTransport({ "https://localhost" }) { url ->
        object : HttpURLConnection(url) {
            override fun connect() {}
            override fun disconnect() {}
            override fun usingProxy() = false
            override fun getResponseCode() = 403
            override fun getHeaderField(name: String): String? =
                if (pairingRequired && name == "X-MetaSpine-Pairing") "required" else null
        }
    }

    @Test fun onlyDeviceRevocationAsksForANewScan() = runBlocking {
        val session = "/api/patient/accounts/session"
        assertEquals(403, denied(false).request(session).status)
        val client = denied(true)
        val error = runCatching { client.request(session) }.exceptionOrNull()
        assertTrue(error is ApiHttpException && error.httpStatus == 403)
        assertTrue(error?.message.orEmpty().contains("重新扫码"))
        assertEquals(403, client.request("/api/patient/accounts/logout").status)
    }
}
