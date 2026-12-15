package com.metaspine.mobile

import android.content.Context
import androidx.test.platform.app.InstrumentationRegistry
import com.google.zxing.*
import com.google.zxing.common.HybridBinarizer
import com.google.zxing.qrcode.QRCodeWriter
import com.metaspine.mobile.data.*
import org.json.JSONObject
import org.junit.Assert.*
import org.junit.Test
import java.util.UUID

class WorkstationStorageTest {
    @Test fun realAndroidStoresKeepSameAccountNamesAndDatabaseFilesSeparate() {
        val base = InstrumentationRegistry.getInstrumentation().targetContext
        val first = WorkstationStorageContext(base, UUID.randomUUID().toString())
        val second = WorkstationStorageContext(base, UUID.randomUUID().toString())
        assertSame(first, first.applicationContext)
        val a = MobileAccountClient(first)
        val b = MobileAccountClient(second)
        a.saveToken("same-account", "first-hospital-token")
        assertNull(b.token("same-account"))
        b.saveToken("same-account", "second-hospital-token")
        assertEquals("first-hospital-token", a.token("same-account"))
        assertEquals("second-hospital-token", b.token("same-account"))
        first.openOrCreateDatabase("test.db", Context.MODE_PRIVATE, null).use {
            it.execSQL("CREATE TABLE account(value TEXT)")
            it.execSQL("INSERT INTO account VALUES ('first')")
        }
        second.openOrCreateDatabase("test.db", Context.MODE_PRIVATE, null).use {
            it.rawQuery("SELECT name FROM sqlite_master WHERE name='account'", null).use { rows -> assertFalse(rows.moveToFirst()) }
        }
        assertNotEquals(first.filesDir, second.filesDir)
        assertNotEquals(first.noBackupFilesDir, second.noBackupFilesDir)
        first.deleteDatabase("test.db"); second.deleteDatabase("test.db")
    }

    @Test fun cameraDecoderReadsPairingQrAndBindingSurvivesReload() {
        val base = InstrumentationRegistry.getInstrumentation().targetContext
        val raw = JSONObject().put("protocol", "metaspine-workstation-pair").put("version", 1)
            .put("workstationId", UUID.randomUUID().toString()).put("hospitalKey", "scan-test")
            .put("serviceId", "scan-test").put("hospitalName", "扫码验收医院").put("port", 3001)
            .put("certificateSha256", "a".repeat(64)).put("token", "b".repeat(32))
            .put("expiresAt", System.currentTimeMillis() + 300000).toString()
        val bitmap = QRCodeWriter().encode(raw, BarcodeFormat.QR_CODE, 600, 600, mapOf(EncodeHintType.CHARACTER_SET to "UTF-8"))
        val pixels = IntArray(360000) { index -> if (bitmap[index % 600, index / 600]) 0xff000000.toInt() else 0xffffffff.toInt() }
        val decoded = MultiFormatReader().decode(BinaryBitmap(HybridBinarizer(RGBLuminanceSource(600, 600, pixels)))).text
        val binding = PairingCode.parse(decoded).binding
        val phoneToken = "c".repeat(43)
        val store = WorkstationStorageContext(base, binding.workstationId)
        val installation = PatientCredentials.installationId(store)
        WorkstationBinding.save(base, AuthorizedWorkstation(binding, phoneToken, UUID.randomUUID().toString()))
        assertEquals(binding, WorkstationBinding.read(base))
        assertEquals(phoneToken, WorkstationBinding.token(base, binding))
        assertFalse(base.getSharedPreferences("workstation_binding", 0).all.values.contains(phoneToken))
        assertFalse(base.getSharedPreferences("workstation_binding", 0).getString("current", "")!!.contains("token"))
        WorkstationBinding.forgetToken(base, binding)
        assertNull(WorkstationBinding.token(base, binding))
        assertEquals(installation, PatientCredentials.installationId(WorkstationStorageContext(base, binding.workstationId)))
    }
}
