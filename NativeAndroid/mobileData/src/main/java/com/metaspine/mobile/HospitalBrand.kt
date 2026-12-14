package com.metaspine.mobile

import android.content.Context
import android.graphics.BitmapFactory
import android.graphics.drawable.BitmapDrawable
import android.util.Base64
import com.metaspine.mobile.data.WorkstationBinding
import org.json.JSONObject

/** The packaged crest is purely presentational. Never change the signed workstation identity. */
internal class HospitalBrand(private val data: JSONObject) {
    constructor(context: Context) : this(kotlin.runCatching {
        context.assets.open("metaspine-hospital.json").bufferedReader().use { JSONObject(it.readText()) }
    }.getOrDefault(JSONObject()))

    fun matches(binding: WorkstationBinding?): Boolean {
        if (data.optString("logo").isBlank()) return false
        if (binding == null) return true
        if (binding.hospitalKey != data.optString("hospitalKey")) return false
        val name = binding.hospitalName.trim()
        val aliases = data.optJSONArray("aliases")
        return name == data.optString("displayName") ||
            (0 until (aliases?.length() ?: 0)).any { name == aliases?.optString(it) }
    }

    fun logo() = data.optString("logo")

    fun icon(context: Context, binding: WorkstationBinding): BitmapDrawable? {
        if (!matches(binding)) return null
        val bytes = Base64.decode(logo(), Base64.DEFAULT)
        val bitmap = BitmapFactory.decodeByteArray(bytes, 0, bytes.size) ?: return null
        return BitmapDrawable(context.resources, bitmap)
    }
}
