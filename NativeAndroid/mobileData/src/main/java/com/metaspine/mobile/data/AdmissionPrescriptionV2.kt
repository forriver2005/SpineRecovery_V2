package com.metaspine.mobile.data

import org.json.JSONArray
import org.json.JSONObject

/** Bundled routes. The model preview uses the app shell for both V2 result slots. */
internal enum class BuiltInExercise(val key: String, val legacyNumber: String, val coach: String, val game: String, vararg val names: String) {
    CURL_UP_FLAT("curl_up_flat", "curl_up_flat", "AppShell", "AppShell", "卷腹 · 手臂平放"),
    DEAD_BUG_LEGS_EASY("dead_bug_legs_easy", "dead_bug_legs_easy", "AppShell", "AppShell", "死虫 · 只动腿简单"),
    SIDE_BRIDGE_STRAIGHT("side_bridge_straight", "side_bridge_straight", "AppShell", "AppShell", "直腿侧桥（双侧）"),
    SIDE_LEG_LIFT("side_leg_lift", "side_leg_lift", "AppShell", "AppShell", "双腿侧抬（双侧）"),
    SIDE_BRIDGE_STRAIGHT_LEFT("side_bridge_straight_left", "side_bridge_straight_left", "AppShell", "AppShell", "左侧桥 · 直腿"),
    SIDE_BRIDGE_STRAIGHT_RIGHT("side_bridge_straight_right", "side_bridge_straight_right", "AppShell", "AppShell", "右侧桥 · 直腿"),
    SIDE_LEG_LIFT_LEFT("side_leg_lift_left", "side_leg_lift_left", "AppShell", "AppShell", "左侧卧 · 双腿侧抬"),
    SIDE_LEG_LIFT_RIGHT("side_leg_lift_right", "side_leg_lift_right", "AppShell", "AppShell", "右侧卧 · 双腿侧抬"),
    CURL_UP_OVERHEAD("curl_up_overhead", "curl_up_overhead", "AppShell", "AppShell", "卷腹 · 双臂过头"),
    SPINE_RELAX("spine_relax", "spine_relax", "AppShell", "AppShell", "放松脊柱"),
    DEAD_BUG("dead_bug", "7", "DeadBugPractice", "DeadBug_RingSkinC_Recorded", "死虫", "死虫式"),
    BIRD_DOG("bird_dog", "8", "BirdDogPractice", "BirdDog_RingSkinC_Recorded", "鸟狗", "鸟狗式"),
    HIP_THRUST("hip_thrust", "4", "HipThrustPractice", "BridgeWave_StandardFollow", "臀桥"),
    SIDE_BRIDGE("side_bridge", "5", "SideBridgePractice", "SideBridge_RingBridge_Dynamic", "左侧桥", "侧桥"),
    SIDE_BRIDGE_RIGHT("side_bridge_right", "side_bridge_right", "SideBridgeOppositePractice", "SideBridgeRight_RingBridge_Dynamic", "右侧桥"),
    CAT_CAMEL("cat_camel", "1", "CatCamelPractice", "LyingCatPractice_TaikoNight", "卧位猫", "卧位猫式"),
    CURL_UP("curl_up", "6", "CurlUpPractice", "CrunchPractice_TaikoNight", "卷腹"),
    CRUNCH_BLOOM("crunch_bloom", "crunch_bloom", "CurlUpPractice", "Crunch_Bloom", "卷腹 · 花开花合"),
    HIP_THRUST_TAIKO("hip_thrust_taiko", "hip_thrust_taiko", "HipThrustPractice", "BridgeWave_StandardFollow", "臀桥 · 星轨敲鼓"),
    HIP_THRUST_HOLD("hip_thrust_hold30", "hip_thrust_hold30", "HipThrustPractice", "HipThrust_RingBridge_Hold30", "臀桥 · 保持30秒"),
    SIDE_BRIDGE_HOLD("side_bridge_hold30", "side_bridge_hold30", "SideBridgePractice", "SideBridge_RingBridge_Hold30", "左侧桥 · 保持30秒"),
    SIDE_BRIDGE_RIGHT_HOLD("side_bridge_right_hold30", "side_bridge_right_hold30", "SideBridgeOppositePractice", "SideBridgeRight_RingBridge_Hold30", "右侧桥 · 保持30秒"),
    DEAD_BUG_STAR_HOLD("dead_bug_star_hold", "dead_bug_star_hold", "DeadBugPractice", "DeadBug_RingStar_Hold", "死虫 · 星轨保持"),
    BIRD_DOG_STAR_HOLD("bird_dog_star_hold", "bird_dog_star_hold", "BirdDogPractice", "BirdDog_RingStar_Hold", "鸟狗 · 星轨保持"),
    DEAD_BUG_HOLD("dead_bug_hold30", "dead_bug_hold30", "DeadBugPractice", "DeadBug_RingC_ThreePhaseHold", "死虫 · 保持"),
    BIRD_DOG_HOLD("bird_dog_hold30", "bird_dog_hold30", "BirdDogPractice", "BirdDog_RingC_ThreePhaseHold", "鸟狗 · 保持"),
    CURL_UP_HOLD("curl_up_hold30", "curl_up_hold30", "CurlUpPractice", "Crunch_RingBridge_Hold30", "卷腹 · 保持"),
    CAT_CAMEL_HOLD("cat_camel_hold30", "cat_camel_hold30", "CatCamelPractice", "LyingCat_RingBridge_Hold30", "卧位猫 · 保持"),
    HIP_THRUST_CURVE("hip_thrust_curve", "hip_thrust_curve", "HipThrustPractice", "BridgeWave_StandardFollow", "臀桥 · 曲线");

    companion object {
        fun isPreview(key: String) = forKey(key)?.coach == "AppShell"
        fun forKey(key: String) = entries.singleOrNull { it.key == key }
        // Older recordings reused numbers. Require the matching number and display name.
        fun forLegacy(id: String, name: String): BuiltInExercise? =
            forKey(id) ?: entries.singleOrNull { it.legacyNumber == id && name in it.names }
    }
}

/** Frozen release metadata for matching receipts and results; training uses only built-in scenes. */
data class AdmissionPrescriptionAsset(
    val actionVersionId: Long,
    val variantKey: String,
    val formatVersion: Int,
    val runtimeContractVersion: Int,
    val doseProfile: String,
    val supportedModes: List<String>,
    val fileSize: Long,
    val sha256: String
)

data class AdmissionPrescriptionItemV2(
    val itemId: Long,
    val position: Int,
    val action: String,
    val actionName: String,
    val sets: Int,
    val reps: Int,
    val holdSeconds: Int,
    val legacyId: String? = null,
    val asset: AdmissionPrescriptionAsset? = null,
    val level: String? = null,
    val gameVariant: String? = null,
    val restSeconds: Int? = null,
    val movementVariant: String? = null
)

data class AdmissionPrescriptionV2(
    val orderId: Long,
    val prescriptionContractVersion: Int,
    val resourceManifestSha256: String,
    val items: List<AdmissionPrescriptionItemV2>
) {
    fun toJson(): JSONObject = JSONObject()
        .put("orderId", orderId)
        .put("prescriptionContractVersion", prescriptionContractVersion)
        .put("resourceManifestSha256", resourceManifestSha256)
        .put("items", JSONArray(items.map { it.toJson() }))

    fun computeManifestSha256(): String {
        val rows = JSONArray(items.map { item ->
            val a = item.asset
            val row = if (a == null) JSONArray(listOf(item.itemId, item.position, item.action, item.sets, item.reps, item.holdSeconds)).apply { item.level?.let { put(it) } }
            else JSONArray(listOf(item.itemId, item.position, item.legacyId ?: item.action, a.actionVersionId, a.variantKey,
                a.formatVersion, a.runtimeContractVersion, a.doseProfile, JSONArray(a.supportedModes), a.fileSize,
                a.sha256, item.sets, item.reps, item.holdSeconds)).apply { item.level?.let { put(it) } }
            if (item.gameVariant != null || item.restSeconds != null)
                row.put(JSONArray(listOf(item.gameVariant, item.restSeconds)))
            item.movementVariant?.let { row.put(it) }
            row
        })
        val manifest = JSONArray(listOf(CONTRACT_VERSION, orderId, rows))
        return ResultDigest.sha256Hex(CanonicalJson.canonicalize(manifest))
    }

    companion object {
        const val CONTRACT_VERSION = 2
        const val MIN_ITEMS = 1
        const val MAX_ITEMS = 10

        fun fromJson(json: JSONObject, itemIdKey: String = "itemId"): AdmissionPrescriptionV2 {
            val version = json.getInt("prescriptionContractVersion")
            require(version == CONTRACT_VERSION) { "处方版本不受支持" }
            val items = json.getJSONArray("items")
            require(items.length() in MIN_ITEMS..MAX_ITEMS) { "处方动作数量异常" }
            val parsed = (0 until items.length()).map { parseItem(items.getJSONObject(it), itemIdKey) }
            require(parsed.map { it.position } == parsed.indices.toList() &&
                parsed.all { it.itemId > 0 && it.sets in 1..20 && it.reps in 1..100 && it.holdSeconds in 0..600 &&
                    (it.level == null || it.level in listOf("simple", "standard", "hard")) &&
                    (it.restSeconds == null || it.restSeconds in 0..600) &&
                    (it.movementVariant == null || it.action in listOf("dead_bug", "bird_dog") &&
                        it.movementVariant in listOf("arms_only", "legs_only", "combined")) &&
                    when (it.gameVariant) {
                        null -> true
                        "bloom" -> it.action == "curl_up" && it.holdSeconds == 0
                        "normal", "star" -> it.action in listOf("dead_bug", "bird_dog") && it.holdSeconds > 0
                        else -> false
                    } } &&
                parsed.distinctBy { it.itemId }.size == parsed.size &&
                parsed.none { BuiltInExercise.isPreview(it.action) && it.asset != null } &&
                parsed.filterNot { BuiltInExercise.isPreview(it.action) }.map { it.asset != null }.distinct().size <= 1) { "处方条目或剂量异常" }
            return AdmissionPrescriptionV2(json.getLong("orderId"), version, json.getString("resourceManifestSha256"), parsed)
        }

        fun fromActivationJson(json: JSONObject) = fromJson(json, "id")
        fun fromDirectiveJson(json: JSONObject) = fromJson(json)
    }
}

private fun parseItem(json: JSONObject, itemIdKey: String): AdmissionPrescriptionItemV2 {
    val legacy = !json.has("action")
    val id = if (legacy) json.getString("actionId") else null
    val name = json.optString("actionName")
    val key = if (id == null) json.getString("action") else BuiltInExercise.forLegacy(id, name)?.key ?: id
    val asset = if (legacy || json.has("asset")) {
        val a = json.getJSONObject("asset")
        val modes = a.getJSONArray("supportedModes")
        AdmissionPrescriptionAsset(a.getLong("actionVersionId"), a.getString("variantKey"), a.getInt("formatVersion"),
            a.getInt("runtimeContractVersion"), a.getString("doseProfile"), (0 until modes.length()).map { modes.getString(it) },
            a.getLong("fileSize"), a.getString("sha256"))
    } else null
    return AdmissionPrescriptionItemV2(json.getLong(itemIdKey), json.getInt("position"), key, name.ifBlank { key },
        json.getInt("sets"), json.getInt("reps"), json.getInt("holdSeconds"), id, asset,
        if (json.has("level")) json.getString("level").also { require(it in listOf("simple", "standard", "hard")) { "处方动作难度无效" } } else null,
        if (json.has("gameVariant")) json.getString("gameVariant") else null,
        if (json.has("restSeconds")) json.getInt("restSeconds") else null,
        if (json.has("movementVariant")) json.getString("movementVariant") else null)
}

private fun AdmissionPrescriptionItemV2.toJson(): JSONObject = JSONObject()
    .put("itemId", itemId).put("position", position).put("actionName", actionName)
    .put("sets", sets).put("reps", reps).put("holdSeconds", holdSeconds)
    .apply {
        level?.let { put("level", it) }
        gameVariant?.let { put("gameVariant", it) }
        movementVariant?.let { put("movementVariant", it) }
        restSeconds?.let { put("restSeconds", it) }
        if (legacyId == null) put("action", action) else put("actionId", legacyId)
        if (asset != null) {
            put("asset", JSONObject().put("actionVersionId", asset.actionVersionId).put("variantKey", asset.variantKey)
                .put("formatVersion", asset.formatVersion).put("runtimeContractVersion", asset.runtimeContractVersion)
                .put("doseProfile", asset.doseProfile).put("supportedModes", JSONArray(asset.supportedModes))
                .put("fileSize", asset.fileSize).put("sha256", asset.sha256))
        }
    }
