package com.metaspine.mobile.data

import android.content.Context
import org.json.JSONObject

/** Passwords are verified only by the hospital server; the phone keeps a revocable session. */
class MobileAccountClient(context: Context) {
    private val preferences = context.getSharedPreferences("mobile_server_accounts", Context.MODE_PRIVATE)
    fun token(account: String): String? = SecureLocalData.read(preferences, "token:$account")
    fun hasCache(account: String): Boolean = preferences.getBoolean("cache:$account", false)
    fun saveToken(account: String, token: String) {
        check(preferences.edit().putString("token:$account", SecureLocalData.seal("token:$account", token))
            .putBoolean("cache:$account", true).commit())
    }
    fun clear(account: String) { preferences.edit().remove("token:$account").commit() }
    suspend fun request(action: String, token: String? = null, body: JSONObject? = null): JSONObject {
        val response = PatientHttpTransport.shared.request("/api/patient/accounts/$action",
            if (action == "session") "GET" else "POST", token = token, body = body?.toString(),
            readErrorStatuses = setOf(400, 401, 403, 409, 429))
        val json = response.text.takeIf { it.isNotBlank() }?.let(::JSONObject) ?: JSONObject()
        response.requireSuccess(json.optString("message", "无法连接医院账号服务，请检查医院网络"))
        return json.optJSONObject("data") ?: JSONObject()
    }
}
