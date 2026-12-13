package com.metaspine.mobile.data

import android.content.Context
import android.content.ContextWrapper
import android.database.DatabaseErrorHandler
import android.database.sqlite.SQLiteDatabase
import org.json.JSONObject
import java.io.File

class AuthorizedWorkstation(val binding: WorkstationBinding, val phoneToken: String, val phoneId: String)

data class WorkstationBinding(val workstationId: String, val hospitalKey: String,
    val hospitalName: String, val serviceId: String, val certificateSha256: String) {
    val origin: String get() = "https://ws-$workstationId.metaspine.local"
    internal val trust: LocalServerTrust get() = LocalServerTrust(certificateSha256, serviceId, hospitalKey)
    fun json(): JSONObject = JSONObject().put("workstationId", workstationId).put("hospitalKey", hospitalKey)
        .put("hospitalName", hospitalName).put("serviceId", serviceId).put("certificateSha256", certificateSha256)
    companion object {
        private const val PREFS = "workstation_binding"
        fun parse(value: JSONObject): WorkstationBinding {
            val result = WorkstationBinding(value.getString("workstationId"), value.getString("hospitalKey"),
                value.getString("hospitalName"), value.getString("serviceId"), value.getString("certificateSha256"))
            require(result.workstationId.matches(Regex("[a-f0-9-]{36}")) &&
                result.hospitalKey.matches(Regex("[a-z][a-z0-9-]{0,63}")) && result.serviceId == result.hospitalKey &&
                result.hospitalName.isNotBlank() && result.hospitalName.length <= 100 &&
                result.certificateSha256.matches(Regex("[a-f0-9]{64}"))) { "不是有效的医生端绑定二维码" }
            return result
        }
        fun read(context: Context): WorkstationBinding? = context.getSharedPreferences(PREFS, Context.MODE_PRIVATE)
            .getString("current", null)?.let { parse(JSONObject(it)) }
        fun token(context: Context, binding: WorkstationBinding): String? =
            SecureLocalData.read(context.getSharedPreferences(PREFS, Context.MODE_PRIVATE), "phone:${binding.workstationId}")
        fun save(context: Context, access: AuthorizedWorkstation) {
            val preferences = context.getSharedPreferences(PREFS, Context.MODE_PRIVATE)
            val key = "phone:${access.binding.workstationId}"
            val edit = preferences.edit()
            read(context)?.let { edit.remove("phone:${it.workstationId}") }
            check(edit.putString("current", access.binding.json().toString())
                .putString(key, SecureLocalData.seal(key, access.phoneToken)).commit()) { "绑定信息保存失败，请重试" }
        }
        fun forgetToken(context: Context, binding: WorkstationBinding) {
            context.getSharedPreferences(PREFS, Context.MODE_PRIVATE).edit()
                .remove("phone:${binding.workstationId}").apply()
        }
    }
}

data class PairingCode(val binding: WorkstationBinding, val token: String, val expiresAt: Long) {
    companion object {
        fun parse(raw: String, now: Long = System.currentTimeMillis()): PairingCode {
            require(raw.length <= 4096) { "二维码内容过长" }
            val value = JSONObject(raw)
            require(value.getString("protocol") == "metaspine-workstation-pair" && value.getInt("version") == 1 &&
                value.getInt("port") == 3001) { "请扫描医生管理员页面的绑定二维码" }
            val token = value.getString("token")
            require(token.matches(Regex("[A-Za-z0-9_-]{32}"))) { "二维码绑定凭据无效" }
            val expires = value.getLong("expiresAt")
            require(expires > now) { "二维码已过期，请在医生端刷新" }
            return PairingCode(WorkstationBinding.parse(value), token, expires)
        }
    }
}

/** One active workstation, separate on-disk account/cache namespaces. Old data is retained. */
class WorkstationStorageContext(base: Context, workstationId: String) : ContextWrapper(base) {
    private val scope = "workstation-$workstationId"
    override fun getApplicationContext(): Context = this
    override fun getSharedPreferences(name: String, mode: Int) = super.getSharedPreferences("$scope-$name", mode)
    override fun getFilesDir(): File = File(super.getFilesDir(), scope).apply { mkdirs() }
    override fun getNoBackupFilesDir(): File = File(super.getNoBackupFilesDir(), scope).apply { mkdirs() }
    override fun getCacheDir(): File = File(super.getCacheDir(), scope).apply { mkdirs() }
    override fun getExternalFilesDir(type: String?): File? = super.getExternalFilesDir(type)?.let { File(it, scope).apply { mkdirs() } }
    override fun getDatabasePath(name: String): File = super.getDatabasePath("$scope-$name")
    override fun openOrCreateDatabase(name: String, mode: Int, factory: SQLiteDatabase.CursorFactory?): SQLiteDatabase =
        super.openOrCreateDatabase("$scope-$name", mode, factory)
    override fun openOrCreateDatabase(name: String, mode: Int, factory: SQLiteDatabase.CursorFactory?, handler: DatabaseErrorHandler?): SQLiteDatabase =
        super.openOrCreateDatabase("$scope-$name", mode, factory, handler)
    override fun deleteDatabase(name: String): Boolean = super.deleteDatabase("$scope-$name")
}
