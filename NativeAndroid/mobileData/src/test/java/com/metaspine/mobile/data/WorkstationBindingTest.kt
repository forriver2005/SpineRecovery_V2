package com.metaspine.mobile.data

import org.json.JSONObject
import org.junit.Assert.*
import org.junit.Test

class WorkstationBindingTest {
    private fun code(id: String = "12345678-1234-1234-1234-123456789abc") = JSONObject()
        .put("protocol", "metaspine-workstation-pair").put("version", 1).put("port", 3001)
        .put("workstationId", id).put("hospitalKey", "hospital-b").put("serviceId", "hospital-b")
        .put("hospitalName", "医院 B").put("certificateSha256", "a".repeat(64))
        .put("token", "b".repeat(32)).put("expiresAt", 5000)
    @Test fun scansWithoutAnyBuildTimeHospitalAndPersistsOnlyPublicIdentity() {
        val parsed = PairingCode.parse(code().toString(), 1000)
        assertEquals("hospital-b", parsed.binding.hospitalKey)
        assertFalse(parsed.binding.json().has("token"))
        assertEquals(parsed.binding, WorkstationBinding.parse(parsed.binding.json()))
        val another = PairingCode.parse(code("12345678-1234-1234-1234-123456789abd").toString(), 1000)
        assertNotEquals(parsed.binding.origin, another.binding.origin)
        assertFalse(parsed.binding.trust.acceptsCertificate("wrong server".toByteArray()))
    }
    @Test fun rejectsWrongProtocolExpiredCodesAndUntrustedDestinations() {
        for (value in listOf(code().put("protocol", "other"), code().put("port", 443),
            code().put("expiresAt", 1000), code().put("certificateSha256", "bad"),
            code().put("workstationId", "../../other"), code().put("token", "short"),
            code().put("serviceId", "another-hospital"))) {
            assertThrows(IllegalArgumentException::class.java) { PairingCode.parse(value.toString(), 1000) }
        }
    }
}
