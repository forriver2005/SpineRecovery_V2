package com.metaspine.mobile.data

import org.json.JSONArray
import org.json.JSONObject
import org.junit.Assert.*
import org.junit.Test

class ClinicalPrescriptionTest {
    private fun order(action: String = "side_bridge", hold: Int = 0): AdmissionPrescriptionV2 {
        val asset = AdmissionPrescriptionAsset(31, "single", 1, 1, "sequence-coach-game-v1",
            listOf("coach", "game"), 100, "a".repeat(64))
        val order = AdmissionPrescriptionV2(19, 2, "", listOf(
            AdmissionPrescriptionItemV2(7, 0, action, action, 2, 3, hold,
                legacyId = action, asset = asset, level = "hard")))
        return order.copy(resourceManifestSha256 = order.computeManifestSha256())
    }

    @Test fun bloomUsesStandardCrunchCoachAndPreservesDoseAndManifest() {
        val base = order("curl_up")
        val item = base.items.single().copy(legacyId = null, actionName = "卷腹", gameVariant = "bloom", restSeconds = 17)
        val saved = base.copy(items = listOf(item), resourceManifestSha256 = "06ae69568b3325ab4e6b0996d4189034729bb21f5c9365b3c70a67c5f033e26d")
        val decoded = AdmissionPrescriptionV2.fromDirectiveJson(saved.toJson())
        assertEquals(saved.resourceManifestSha256, decoded.computeManifestSha256())
        val steps = UnifiedPrescriptionV2.actionsFor(decoded)
        assertEquals(2, steps.length())
        val coach = steps.getJSONObject(0)
        val game = steps.getJSONObject(1)
        assertEquals("crunch_bloom_coach", coach.getString("actionId"))
        assertEquals("CurlUpPractice", coach.getString("sceneName"))
        assertEquals("crunch_bloom_game", game.getString("actionId"))
        assertEquals("Crunch_Bloom", game.getString("sceneName"))
        assertEquals(7L, game.getLong("prescriptionItemId"))
        assertEquals("hard", game.getString("level"))
        assertEquals(2, game.getInt("sets"))
        assertEquals(3, game.getInt("reps"))
        assertEquals(0, game.getInt("holdSeconds"))
        assertEquals(17, game.getInt("restSeconds"))
        for (invalid in listOf(item.copy(action = "bird_dog"), item.copy(holdSeconds = 10))) {
            assertThrows(IllegalArgumentException::class.java) {
                AdmissionPrescriptionV2.fromJson(saved.copy(items = listOf(invalid)).toJson())
            }
        }
    }

    @Test fun deadBugVariantsKeepExistingScenesAndMatchServerManifest() {
        for (variant in listOf("arms_only", "legs_only", "combined", null)) {
            val original = order("dead_bug")
            val item = original.items.single().copy(legacyId = null, movementVariant = variant)
            val saved = original.copy(items = listOf(item))
            val decoded = AdmissionPrescriptionV2.fromDirectiveJson(saved.toJson())
            assertEquals(saved, decoded)
            val steps = UnifiedPrescriptionV2.actionsFor(decoded)
            assertEquals("DeadBugPractice", steps.getJSONObject(0).getString("sceneName"))
            assertEquals("DeadBug_RingSkinC_Recorded", steps.getJSONObject(1).getString("sceneName"))
            for (i in 0..1) assertEquals(variant ?: "combined", steps.getJSONObject(i).getString("movementVariant"))
            if (variant == "arms_only") {
                val star = saved.copy(items = listOf(item.copy(gameVariant = "star", restSeconds = 17, holdSeconds = 47)))
                assertEquals("c14bfe9157ff1601c40670b43b05f642d1efe7342ffaf74878f67c9a4c98bf8b", star.computeManifestSha256())
                assertEquals("DeadBug_RingStar_Hold", UnifiedPrescriptionV2.actionsFor(star).getJSONObject(1).getString("sceneName"))
            }
        }
        for (action in listOf("dead_bug", "bird_dog")) {
            val json = order(action).toJson()
            json.getJSONArray("items").getJSONObject(0).put("movementVariant", "bad")
            assertThrows(IllegalArgumentException::class.java) { AdmissionPrescriptionV2.fromJson(json) }
        }
    }

    @Test fun mixedPreviewAndVariantsMatchWorkstationAndCanContinueWithoutScores() {
        val original = order("bird_dog")
        val bird = original.items.single().copy(legacyId = null, movementVariant = "arms_only")
        val preview = bird.copy(itemId = 8, position = 1, action = "spine_relax", actionName = "放松脊柱",
            asset = null, holdSeconds = 20, movementVariant = null)
        val items = listOf(bird, preview, bird.copy(itemId = 9, position = 2, movementVariant = "legs_only"),
            bird.copy(itemId = 10, position = 3, action = "dead_bug", movementVariant = "legs_only"))
        val mixed = original.copy(items = items,
            resourceManifestSha256 = "75ce32a10df0b79ee688970e9d9e446bdbf9d65b58532b7aa4d4d52cbc9cc314")
        val decoded = AdmissionPrescriptionV2.fromDirectiveJson(mixed.toJson())
        assertEquals(mixed.resourceManifestSha256, decoded.computeManifestSha256())
        assertEquals(decoded, AdmissionPrescriptionV2.fromActivationJson(JSONObject(mixed.toJson().toString().replace("itemId", "id"))))
        val actions = UnifiedPrescriptionV2.actionsFor(decoded)
        assertEquals(8, actions.length())
        for (i in items.indices) {
            val coach = actions.getJSONObject(i * 2)
            val game = actions.getJSONObject(i * 2 + 1)
            if (i == 1) {
                assertEquals("AppShell", coach.getString("sceneName"))
                assertEquals("AppShell", game.getString("sceneName"))
                assertFalse(coach.has("movementVariant"))
            } else {
                val base = UnifiedPrescriptionV2.actionsFor(order(items[i].action))
                for ((j, step) in listOf(coach, game).withIndex()) {
                    assertEquals(items[i].movementVariant, step.getString("movementVariant"))
                    assertEquals(base.getJSONObject(j).getString("sceneName"), step.getString("sceneName"))
                }
            }
        }
        val plan = JSONObject().put("prescriptionContractVersion", 2).put("prescriptionJson", decoded.toJson().toString())
            .put("actions", actions).put("startedAt", "2026-11-27T01:02:03.000Z")
        val measurements = JSONArray((0 until actions.length()).map { i -> JSONObject()
            .put("prescriptionItemId", items[i / 2].itemId).put("trainingMode", if (i % 2 == 0) "coach" else "game")
            .put("prescriptionModeSkipped", i / 2 == 1).put("prescriptionModeCompleted", i / 2 != 1)
            .put("completedRepetitions", if (i / 2 == 1) 0 else 4).put("scoreAvailable", false) })
        val record = TrainingHistoryRecord("mixed", "2026-11-27T01:02:04.000Z", "", null, planJson = plan.toString())
        val wire = UnifiedPrescriptionV2.result(record, JSONObject().put("userId", "patient1").put("actionResults", measurements))!!
        PrescriptionResultV2.parse(wire, "patient1")
        val rows = wire.getJSONArray("itemResults")
        assertEquals("SKIPPED", rows.getJSONObject(1).getString("status"))
        assertTrue(rows.getJSONObject(1).getJSONArray("modeResults").getJSONObject(1).isNull("score"))
        assertEquals("COMPLETED", rows.getJSONObject(3).getString("status"))
        for (bad in listOf(preview.copy(asset = bird.asset), preview.copy(movementVariant = "legs_only"))) {
            assertThrows(IllegalArgumentException::class.java) {
                AdmissionPrescriptionV2.fromJson(mixed.copy(items = listOf(bird, bad)).toJson())
            }
        }
    }

    @Test fun sideBridgeRunsEachCoachBeforeAllGamesOnThatSide() {
        for (sets in listOf(1, 2, 20)) {
            val order = order().let { it.copy(items = listOf(it.items.single().copy(sets = sets))) }
            val actions = UnifiedPrescriptionV2.actionsFor(order)
            assertEquals(2 + sets * 2, actions.length())
            for (index in 0 until actions.length()) {
                val step = actions.getJSONObject(index)
                val onLeft = index <= sets
                val coach = index == 0 || index == sets + 1
                assertEquals(7L, step.getLong("prescriptionItemId"))
                assertEquals("侧桥", step.getString("actionName"))
                assertEquals(1, step.getInt("sets"))
                assertEquals(if (coach) 2 else 3, step.getInt("reps"))
                assertEquals(if (coach) "coach_training" else "game_training", step.getString("arTaskType"))
                assertEquals(if (coach) (if (onLeft) "SideBridgePractice" else "SideBridgeOppositePractice")
                    else (if (onLeft) "SideBridge_RingBridge_Dynamic" else "SideBridgeRight_RingBridge_Dynamic"), step.getString("sceneName"))
            }
        }
        for (key in listOf("dead_bug", "bird_dog", "hip_thrust", "curl_up", "cat_camel")) {
            val steps = UnifiedPrescriptionV2.actionsFor(order(key))
            assertEquals(2, steps.length())
            assertEquals(4, steps.getJSONObject(0).getInt("reps"))
            assertEquals(2, steps.getJSONObject(1).getInt("sets"))
        }
    }

    @Test fun gameVariantsAndHoldDurationsSelectTheCorrectScenes() {
        assertEquals("BridgeWave_StandardFollow", UnifiedPrescriptionV2.actionsFor(order("hip_thrust_taiko")).getJSONObject(1).getString("sceneName"))
        for (seconds in listOf(1, 30, 45, 600)) {
            val bridge = UnifiedPrescriptionV2.actionsFor(order("hip_thrust_taiko", seconds))
            assertEquals("HipThrust_RingBridge_Hold30", bridge.getJSONObject(1).getString("sceneName"))
            assertEquals(seconds, bridge.getJSONObject(1).getInt("holdSeconds"))
            val side = UnifiedPrescriptionV2.actionsFor(order("side_bridge", seconds))
            assertEquals("SideBridge_RingBridge_Hold30", side.getJSONObject(1).getString("sceneName"))
            assertEquals("SideBridgeRight_RingBridge_Hold30", side.getJSONObject(4).getString("sceneName"))
            assertEquals(seconds, side.getJSONObject(4).getInt("holdSeconds"))
        }
    }

    @Test fun remainingGamesUseHoldsAndCurveWithIndependentRepeatedItems() {
        val scenes = mapOf("dead_bug" to "DeadBug_RingC_ThreePhaseHold", "bird_dog" to "BirdDog_RingC_ThreePhaseHold",
            "curl_up" to "Crunch_RingBridge_Hold30", "cat_camel" to "LyingCat_RingBridge_Hold30")
        for ((key, scene) in scenes) for (seconds in listOf(1, 30, 47, 600)) {
            val actions = UnifiedPrescriptionV2.actionsFor(order(key, seconds))
            assertEquals(scene, actions.getJSONObject(1).getString("sceneName"))
            assertEquals(seconds, actions.getJSONObject(1).getInt("holdSeconds"))
            assertEquals(0, actions.getJSONObject(0).getInt("holdSeconds"))
        }
        assertEquals("BridgeWave_StandardFollow", UnifiedPrescriptionV2.actionsFor(order("hip_thrust_curve")).getJSONObject(1).getString("sceneName"))
        assertEquals("HipThrust_RingBridge_Hold30", UnifiedPrescriptionV2.actionsFor(order("hip_thrust_curve", 47)).getJSONObject(1).getString("sceneName"))
        val repeated = order("hip_thrust_curve").let { first -> first.copy(items = listOf(
            first.items.single(), first.items.single().copy(itemId = 8, position = 1, sets = 1, reps = 2))) }
        val decoded = AdmissionPrescriptionV2.fromJson(repeated.toJson())
        val actions = UnifiedPrescriptionV2.actionsFor(decoded)
        assertEquals(4, actions.length())
        assertEquals(listOf(7L, 7L, 8L, 8L), (0 until 4).map { actions.getJSONObject(it).getLong("prescriptionItemId") })
        val plan = JSONObject().put("prescriptionContractVersion", 2).put("prescriptionJson", decoded.toJson().toString())
            .put("actions", actions).put("startedAt", "2026-11-27T01:02:03.000Z")
        val measurements = JSONArray((0 until 4).map { index -> JSONObject()
            .put("prescriptionItemId", if (index < 2) 7 else 8).put("trainingMode", if (index % 2 == 0) "coach" else "game")
            .put("prescriptionModeCompleted", true).put("completedRepetitions", if (index % 2 == 0) 4 else if (index == 1) 6 else 2)
            .put("durationSeconds", 5).put("scoreAvailable", false) })
        val result = requireNotNull(UnifiedPrescriptionV2.result(TrainingHistoryRecord("repeated", "2026-11-27T01:03:03.000Z", "", null,
            planJson = plan.toString()), JSONObject().put("userId", "patient").put("actionResults", measurements)))
        assertTrue(result.getBoolean("completed"))
        val items = result.getJSONArray("itemResults")
        assertEquals(2, items.length())
        assertEquals(6, items.getJSONObject(0).getJSONArray("modeResults").getJSONObject(1).getInt("completedReps"))
        assertEquals(2, items.getJSONObject(1).getJSONArray("modeResults").getJSONObject(1).getInt("completedReps"))
    }

    @Test fun starHoldsAndRestSurviveSerializationAndChangeTheFrozenManifest() {
        for (action in listOf("bird_dog", "dead_bug")) for (rest in listOf(0, 17, 600)) {
            val original = order(action, 47)
            val prescribed = original.copy(items = listOf(original.items.single().copy(gameVariant = "star", restSeconds = rest)))
            val decoded = AdmissionPrescriptionV2.fromJson(prescribed.toJson())
            assertEquals(prescribed, decoded)
            if (action == "bird_dog" && rest == 17) assertEquals("606d7083461453c177232b02fd287d831e35b588448b068407ebc6543ca3e1cf", decoded.computeManifestSha256())
            assertNotEquals(original.computeManifestSha256(), decoded.computeManifestSha256())
            val steps = UnifiedPrescriptionV2.actionsFor(decoded)
            assertEquals(if (action == "bird_dog") "BirdDog_RingStar_Hold" else "DeadBug_RingStar_Hold", steps.getJSONObject(1).getString("sceneName"))
            assertEquals(47, steps.getJSONObject(1).getInt("holdSeconds"))
            assertEquals(rest, steps.getJSONObject(1).getInt("restSeconds"))
            assertEquals(4, steps.getJSONObject(0).getInt("reps"))
        }
        assertEquals(30, UnifiedPrescriptionV2.actionsFor(order()).getJSONObject(1).getInt("restSeconds"))
        for (rest in listOf(-1, 601)) {
            val invalid = order().toJson()
            invalid.getJSONArray("items").getJSONObject(0).put("restSeconds", rest)
            assertThrows(IllegalArgumentException::class.java) { AdmissionPrescriptionV2.fromJson(invalid) }
        }
        val invalid = order("hip_thrust", 30).toJson()
        invalid.getJSONArray("items").getJSONObject(0).put("gameVariant", "star")
        assertThrows(IllegalArgumentException::class.java) { AdmissionPrescriptionV2.fromJson(invalid) }
    }

    private fun snapshot(count: Int, skip: Set<Int> = emptySet()): JSONObject {
        val order = order()
        val actions = UnifiedPrescriptionV2.actionsFor(order)
        val plan = JSONObject().put("prescriptionContractVersion", 2)
            .put("prescriptionJson", order.toJson().toString()).put("actions", actions)
            .put("startedAt", "2026-11-27T01:02:03.000Z")
        val measurements = JSONArray()
        for (index in 0 until count) {
            val step = actions.getJSONObject(index)
            measurements.put(JSONObject()
                .put("prescriptionItemId", 7).put("trainingMode", step.getString("arTaskType").removeSuffix("_training"))
                .put("prescriptionModeCompleted", index !in skip).put("prescriptionModeSkipped", index in skip)
                .put("completedRepetitions", if (index in skip) 0 else step.getInt("reps"))
                .put("durationSeconds", 5).put("scoreAvailable", false))
        }
        val record = TrainingHistoryRecord("bilateral", "2026-11-27T01:03:03.000Z", "", null, planJson = plan.toString())
        return requireNotNull(UnifiedPrescriptionV2.result(record, JSONObject()
            .put("userId", "patient").put("actionResults", measurements)))
    }

    @Test fun bilateralResultsSumBothSidesAndRequireBothGames() {
        val leftOnly = snapshot(3)
        assertFalse(leftOnly.getBoolean("completed"))
        val complete = snapshot(6)
        val modes = complete.getJSONArray("itemResults").getJSONObject(0).getJSONArray("modeResults")
        assertTrue(complete.getBoolean("completed"))
        assertEquals(4, modes.getJSONObject(0).getInt("completedReps"))
        assertEquals(12, modes.getJSONObject(1).getInt("completedReps"))
        assertTrue(modes.getJSONObject(1).isNull("score"))
    }

    @Test fun skippedCoachesRemainSkippedWhileCompletedGamesFinishPrescription() {
        val result = snapshot(6, setOf(0, 3))
        val modes = result.getJSONArray("itemResults").getJSONObject(0).getJSONArray("modeResults")
        assertTrue(result.getBoolean("completed"))
        assertEquals("SKIPPED", modes.getJSONObject(0).getString("status"))
        assertEquals(0, modes.getJSONObject(0).getInt("completedReps"))
        assertEquals("COMPLETED", modes.getJSONObject(1).getString("status"))
        // Reuse actual Kotlin output in the backend and renderer contract tests.
        System.getenv("SPINE_RX_FIXTURE_DIR")?.let { folder ->
            java.io.File(folder).mkdirs()
            java.io.File(folder, "bilateral-skipped.json").writeText(result.toString(2))
            java.io.File(folder, "bilateral-interrupted.json").writeText(snapshot(3).toString(2))
        }
    }

    @Test fun skippedGamesAreUploadedAsSkippedWithoutCompletingThePrescription() {
        for (skips in listOf((0..5).toSet(), setOf(2, 3, 4, 5), setOf(5))) {
            val result = snapshot(6, skips)
            val item = result.getJSONArray("itemResults").getJSONObject(0)
            assertFalse(result.getBoolean("completed"))
            assertEquals("INTERRUPTED", result.getString("status"))
            assertEquals("SKIPPED", item.getString("status"))
            assertEquals("SKIPPED", item.getJSONArray("modeResults").getJSONObject(1).getString("status"))
            assertEquals(result.toString(), PrescriptionResultV2.parse(result, "patient").toJson().toString())
        }
    }

    @Test fun completedActionAfterSkippedActionRemainsInTheUpload() {
        val result = snapshot(6, (0..5).toSet())
        val later = snapshot(6).getJSONArray("itemResults").getJSONObject(0)
            .put("itemId", 8).put("position", 1)
        result.getJSONArray("itemResults").put(later)
        result.put("durationSeconds", 60)
        val parsed = PrescriptionResultV2.parse(result, "patient")
        assertEquals(listOf(ResultSessionStatus.SKIPPED, ResultSessionStatus.COMPLETED), parsed.itemResults.map { it.status })
        assertFalse(parsed.completed)
        assertEquals(12, parsed.itemResults[1].modeResults[1].completedReps)
    }
}
