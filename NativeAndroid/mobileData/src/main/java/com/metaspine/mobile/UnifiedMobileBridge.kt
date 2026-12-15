package com.metaspine.mobile

import android.content.Context
import android.content.Intent
import android.hardware.display.DisplayManager
import android.view.Display
import android.os.Handler
import android.os.Looper
import com.metaspine.mobile.data.*
import kotlinx.coroutines.*
import org.json.JSONArray
import org.json.JSONObject
import java.time.OffsetDateTime
import java.util.UUID
import java.util.concurrent.atomic.AtomicInteger

/** The Unity shell uses the same databases, Keystore and patient protocol as the phone app. */
object UnifiedMobileBridge {
    private lateinit var application: Context
    private lateinit var context: Context
    private lateinit var users: DemoUserStore
    private lateinit var sync: ServerSyncCoordinator
    private lateinit var loginGuard: AccountLoginGuard
    private lateinit var routineStore: RoutineQuestionnaireStore
    private lateinit var routine: RoutineQuestionnaireCoordinator
    private lateinit var liveTraining: LiveTrainingPublisher
    private lateinit var liveImu: LiveImuPublisher
    private lateinit var accounts: MobileAccountClient
    private var accountPoll: Job? = null
    private var callbackTarget = ""
    private var uploadedSnapshot: String? = null
    private val scope = CoroutineScope(SupervisorJob() + Dispatchers.Main.immediate)
    private val identityGeneration = AtomicInteger()
    private val main = Handler(Looper.getMainLooper())

    @JvmStatic @Synchronized fun initialize(host: Context) {
        if (::context.isInitialized) return
        application = host.applicationContext
        LocalServerDiscovery.initialize(application)
        initializeStores()
    }

    private fun initializeStores() {
        context = WorkstationStorageContext(application, LocalServerDiscovery.binding?.workstationId ?: "unbound")
        users = DemoUserStore(context)
        accounts = MobileAccountClient(context)
        // Old local passwords do not grant a server session after this upgrade.
        users.saveActiveAccountId(null)
        SpineFlowServerConfig.baseUrlOverride = PatientCredentials.serverUrlOverride(context)
        sync = ServerSyncCoordinator(context, scope)
        loginGuard = AccountLoginGuard(context, users, sync::forgetAccount)
        loginGuard.recoverPendingDeletions()
        routineStore = RoutineQuestionnaireStore(context)
        routine = RoutineQuestionnaireCoordinator(routineStore)
        liveTraining = LiveTrainingPublisher(context, scope)
        liveImu = LiveImuPublisher(context, scope) { users.activeAccountId() }
        scope.launch(Dispatchers.IO) {
            // Retired raw archive queue; never resume uploads after this upgrade.
            val oldQueue = java.io.File(context.noBackupFilesDir, "training-imu")
            check(oldQueue.canonicalFile.parentFile == context.noBackupFilesDir.canonicalFile)
            if (oldQueue.exists() && !oldQueue.deleteRecursively())
                android.util.Log.e("LiveImu", "旧 IMU 缓存清理失败")
        }
        foreground()
    }

    private val brand by lazy { HospitalBrand(application) }
    @JvmStatic fun beihangLogo(): String =
        application.resources.openRawResource(com.metaspine.mobile.unified.R.drawable.beihang).use {
            android.util.Base64.encodeToString(it.readBytes(), android.util.Base64.NO_WRAP)
        }
    @JvmStatic fun hospitalLogo(): String = brand.logo()
    @JvmStatic fun showHospitalLogo(): Boolean = brand.matches(LocalServerDiscovery.binding)
    // Wired glasses and wireless casting both expose a presentation display.
    @JvmStatic fun hasTrainingDisplay(): Boolean {
        val manager = application.getSystemService(DisplayManager::class.java) ?: return false
        return manager.getDisplays(DisplayManager.DISPLAY_CATEGORY_PRESENTATION).any {
            it.displayId != Display.DEFAULT_DISPLAY && it.isValid && it.state == Display.STATE_ON
        }
    }

    @JvmStatic fun workstationName(): String = LocalServerDiscovery.binding?.let {
        if (brand.matches(it)) "已绑定" else it.hospitalName
    } ?: "未绑定医生端"
    @JvmStatic fun workstationBound(): Boolean = LocalServerDiscovery.binding != null
    @JvmStatic fun openWorkstationScanner(host: android.app.Activity, target: String) {
        check(users.activeAccountId() == null) { "请先退出患者账号再更换工作站" }
        callbackTarget = target
        host.runOnUiThread { host.startActivity(Intent(host, WorkstationPairingActivity::class.java)) }
    }
    suspend fun acceptWorkstation(access: AuthorizedWorkstation) = withContext(Dispatchers.Main) {
        check(users.activeAccountId() == null) { "请先退出登录" }
        identityGeneration.incrementAndGet()
        sync.close()
        liveTraining.stop()
        liveImu.stop()
        val jobs = scope.coroutineContext[Job]!!.children.toList()
        jobs.forEach { it.cancel() }
        jobs.joinAll()
        users.close()
        routineStore.close()
        WorkstationBinding.save(application, access)
        LocalServerDiscovery.initialize(application)
        initializeStores()
        unityMessage("OnWorkstationBound", if (brand.matches(access.binding)) "绑定成功，请注册或登录"
            else "已绑定：${access.binding.hospitalName}，请注册或登录")
    }

    @JvmStatic fun authenticate(account: String, password: String): Boolean = false

    @JvmStatic fun register(account: String, password: String): Int {
        return AccountRegistrationResult.InvalidInput.ordinal
    }

    @JvmStatic @Synchronized fun load(account: String): String = toUnity(users.loadUser(account)).toString()

    @JvmStatic @Synchronized fun save(raw: String) {
        val input = JSONObject(raw)
        val id = input.getString("accountId").trim().lowercase()
        if (users.activeAccountId() != id || accounts.token(id) == null) return
        val old = users.loadUser(id)
        val profile = input.optJSONObject("profile") ?: JSONObject()
        val points = strings(input.optJSONArray("painParts")).mapIndexed { index, part ->
            PainPoint(part, part, "front", input.optJSONArray("painLevels")?.optInt(index) ?: 0)
        }
        fun movement(type: AdmissionMovementType, prefix: String) = AdmissionMovementResult(
            type, input.optInt(prefix + "Completions"),
            AdmissionPainResponse.entries.firstOrNull { it.wireValue == input.optString(prefix + "Response") }
                ?: AdmissionPainResponse.Unchanged,
            AdmissionPainPhase.entries.firstOrNull { it.wireValue == input.optString(prefix + "PainPhase") },
            input.optInt(prefix + "PainLevel")
        )
        val records = objects(input.optJSONArray("trainingHistory")).map { row ->
            val feedback = row.optString("feedback").split(" / ", limit = 2)
            TrainingHistoryRecord(row.getString("sessionId"), row.optString("completedAt"),
                row.optString("resultJson"),
                feedback.takeIf { row.optString("feedback").isNotBlank() }?.let {
                    PostTrainingFeedback(it[0], it.getOrElse(1) { "" })
                }, row.optString("preTrainingEventId"), row.optString("planJson"),
                row.optBoolean("feedbackPending"), row.optString("endReason"), row.optString("replaySessionId"),
                row.optInt("feedbackActionIndex"), ActionTrainingFeedback.fromJson(row.optJSONArray("actionFeedbacks")),
                row.optBoolean("skipFeedbackPending"), row.optBoolean("deferActionFeedback"))
        }
        val painRecords = objects(input.optJSONArray("painHistory")).map { row ->
            PainHistoryRecord(row.getString("id"), row.getString("recordedAt"), row.optInt("painLevel"),
                PainRecordSource.entries.firstOrNull { it.name == row.optString("source") }
                    ?: PainRecordSource.DailyQuestionnaire,
                strings(row.optJSONArray("painParts")).map { part ->
                    points.find { it.bodyPart == part } ?: PainPoint(part, part, "front", row.optInt("painLevel"))
                })
        }
        val saved = old.copy(
            lifecycle = if (input.optInt("lifecycle") == 1) UserLifecycle.ReturningUser else UserLifecycle.AdmissionPending,
            profile = UserProfile(profile.optInt("heightCm"), profile.optInt("weightKg"),
                gender(profile.optString("gender")), profile.optInt("ageYears")),
            admissionSurvey = if (input.optBoolean("intakeCompleted"))
                AdmissionSurvey(input.optInt("latestPainLevel"), input.optBoolean("intakeReviewRequired")) else old.admissionSurvey,
            admissionIntake = if (input.optBoolean("intakeCompleted"))
                AdmissionIntake(input.optString("basicSituation"), strings(input.optJSONArray("symptoms")).firstOrNull().orEmpty(),
                    strings(input.optJSONArray("goals"))) else old.admissionIntake,
            latestPreTrainingCheck = input.optString("preTrainingRecordedAt").takeIf { it.isNotBlank() }?.let {
                old.latestPreTrainingCheck?.takeIf { check -> check.recordedAt == it }
                    ?: DailyCheck(input.optInt("latestPainLevel"), input.optString("symptomChange"), false,
                        input.optBoolean("preTrainingCheckPassed"), it)
            } ?: old.latestPreTrainingCheck,
            latestPainPoints = points,
            mobileAdmissionAssessment = if (input.optBoolean("admissionCompleted"))
                MobileAdmissionAssessment(movement(AdmissionMovementType.Flexion, "flexion"),
                    movement(AdmissionMovementType.Extension, "extension"), input.optString("admissionCompletedAt"))
                else old.mobileAdmissionAssessment,
            history = records, painHistory = painRecords
        )
        users.saveUser(saved)
        val finalizedSessionSaved = records.any { record ->
            record.endReason.isNotBlank() && old.history.none { it.sessionId == record.sessionId && it.endReason == record.endReason }
        }
        val feedbackSubmitted = records.any { record ->
            (!record.feedbackPending && record.feedback != null &&
                old.history.none { it.sessionId == record.sessionId && it.feedback == record.feedback && !it.feedbackPending }) ||
                record.actionFeedbacks.any { feedback -> old.history.none { it.sessionId == record.sessionId && feedback in it.actionFeedbacks } }
        }
        main.post { sync.onUserChanged(syncable(saved), immediate = finalizedSessionSaved || feedbackSubmitted) }
    }

    @JvmStatic fun foreground() {
        main.post {
            users.activeAccountId()?.let { sync.onUserChanged(syncable(users.loadUser(it)), immediate = true) }
            sync.onForeground()
        }
    }

    @JvmStatic fun logout() {
        identityGeneration.incrementAndGet()
        val account = users.activeAccountId()
        val token = account?.let(accounts::token)
        users.saveActiveAccountId(null)
        main.post {
            accountPoll?.cancel(); liveTraining.stop(); liveImu.stop(); liveImu.calibration.clear()
            account?.let { sync.forgetAccount(it); accounts.clear(it); PatientCredentials.clearAccount(context, it) }
            if (token != null) scope.launch { runCatching { accounts.request("logout", token) } }
        }
    }

    private fun watchAccount(account: String, token: String) {
        accountPoll?.cancel()
        uploadedSnapshot = null
        accountPoll = scope.launch {
            while (users.activeAccountId() == account && accounts.token(account) == token) {
                try {
                    accounts.request("session", token)
                    val snapshot = users.serverSnapshot(account).toString()
                    if (snapshot != uploadedSnapshot) {
                        accounts.request("snapshot", token, JSONObject(snapshot))
                        uploadedSnapshot = snapshot
                    }
                } catch (cancelled: CancellationException) { throw cancelled }
                catch (error: Exception) {
                    if (error is ApiHttpException && error.httpStatus in setOf(401, 403) &&
                        users.activeAccountId() == account && accounts.token(account) == token) {
                        logout()
                        unityMessage("OnSessionRevoked", error.message ?: "登录已失效，请重新登录")
                        return@launch
                    }
                }
                delay(5_000)
            }
        }
    }

    private fun unityMessage(method: String, value: String) {
        if (callbackTarget.isBlank()) return
        Class.forName("com.unity3d.player.UnityPlayer")
            .getMethod("UnitySendMessage", String::class.java, String::class.java, String::class.java)
            .invoke(null, callbackTarget, method, value)
    }

    @JvmStatic fun publishTrainingProgress(account: String, raw: String) {
        main.post {
            if (users.activeAccountId() == account) {
                liveTraining.publish(account, raw)
                try { liveImu.update(account,raw) }
                catch (error:Exception) { android.util.Log.e("LiveImu","实时传感器采集不可用",error) }
            }
        }
    }

    @JvmStatic fun publishModelCalibration(sessionId: String, itemIndex: Int, raw: String) {
        main.post { liveImu.updateCalibration(sessionId, itemIndex, raw) }
    }

    @JvmStatic fun clearModelCalibration() {
        main.post { liveImu.calibration.clear() }
    }

    @JvmStatic fun openLegacyImport(account: String) {
        require(users.activeAccountId() == account) { "请先登录要导入的账号" }
        context.startActivity(Intent(context, LegacyArchiveImportActivity::class.java)
            .putExtra("accountId", account).addFlags(Intent.FLAG_ACTIVITY_NEW_TASK))
    }

    @JvmStatic fun importedReplayIds(account: String): String {
        val key = "replays:$account"
        return SecureLocalData.read(context.getSharedPreferences("unified_legacy_import", Context.MODE_PRIVATE), key) ?: "[]"
    }

    @JvmStatic @Synchronized fun addImportedReplays(account: String, raw: String) {
        require(users.activeAccountId() == account) { "账号已切换，请重新导入" }
        val ids = (strings(JSONArray(importedReplayIds(account))) + strings(JSONArray(raw))).distinct()
        val key = "replays:$account"
        check(context.getSharedPreferences("unified_legacy_import", Context.MODE_PRIVATE).edit()
            .putString(key, SecureLocalData.seal(key, JSONArray(ids).toString())).commit())
    }

    @JvmStatic @Synchronized fun importLegacyUser(account: String, raw: String): Int {
        require(users.activeAccountId() == account) { "账号已切换，请重新导入" }
        val legacy = JSONObject(raw)
        require(legacy.getString("accountId").trim().lowercase() == account) { "备份账号与当前账号不一致" }
        val current = JSONObject(load(account))
        var added = 0
        for ((field, identity) in listOf("trainingHistory" to "sessionId", "painHistory" to "id")) {
            val rows = current.getJSONArray(field)
            val known = objects(rows).map { it.getString(identity) }.toMutableSet()
            for (row in objects(legacy.optJSONArray(field))) {
                val original = row.optString(identity)
                val timestamp = row.optString(if (field == "trainingHistory") "completedAt" else "recordedAt")
                require(original.isNotBlank() && timestamp.isNotBlank()) { "旧记录缺少身份或时间" }
                val hash = java.security.MessageDigest.getInstance("SHA-256")
                    .digest("$account|$original|$timestamp".toByteArray()).joinToString("") { "%02x".format(it) }
                val id = "imported:$hash"
                if (!known.add(id)) continue
                row.put(identity, id)
                if (field == "trainingHistory") row.put("endReason", "LEGACY_IMPORT").put("feedbackPending", false).put("planJson", "")
                rows.put(row)
                added++
            }
        }
        save(current.toString())
        return added
    }

    @JvmStatic fun dispatch(requestId: String, command: String, raw: String, callbackObject: String) {
        callbackTarget = callbackObject
        val generation = identityGeneration.get()
        scope.launch {
            val response = JSONObject().put("requestId", requestId)
            try {
                val body = JSONObject(raw)
                val data = if (command == "plan") {
                    withTimeoutOrNull(30_000L) { execute(command, body, generation) }
                        ?: throw java.io.IOException("获取处方超时，请检查医院网络并重新点击开始训练")
                } else execute(command, body, generation)
                response.put("ok", true).put("dataJson", data.toString())
            } catch (cancelled: CancellationException) { throw cancelled }
            catch (error: Exception) {
                val message = if (command == "plan" && error is java.io.IOException && LocalServerDiscovery.isEnabled)
                    "获取处方失败，请确认手机和医院服务器已连接同一局域网，再点开始训练重试。"
                else error.message ?: "操作未完成，请重试"
                response.put("ok", false).put("error", message)
            }
            Class.forName("com.unity3d.player.UnityPlayer")
                .getMethod("UnitySendMessage", String::class.java, String::class.java, String::class.java)
                .invoke(null, callbackObject, "OnNativeReply", response.toString())
        }
    }

    private suspend fun execute(command: String, body: JSONObject, generation: Int): JSONObject {
        val account = body.optString("accountId").trim().lowercase()
        when (command) {
            "login", "register" -> {
                val hasCache = accounts.hasCache(account)
                val result = accounts.request(command, body = JSONObject().put("accountId", account)
                    .put("password", body.getString("password")).put("installationId", PatientCredentials.installationId(context)))
                require(identityGeneration.get() == generation) { "登录请求已取消" }
                val token = result.getString("token")
                if (!result.optBoolean("resumeLocal") || !hasCache)
                    users.restoreServerUser(account, result.optJSONObject("snapshot"))
                PatientCredentials.clearAccount(context, account)
                accounts.saveToken(account, token)
                val patientId = result.opt("patientId") as? String
                if (!patientId.isNullOrBlank()) {
                    val identity = result.getJSONObject("identity")
                    check(PatientCredentials.saveActivatedCredential(context, account, PatientServerCredential(patientId, token), null,
                        BoundPatientIdentity(identity.getString("displayName"), identity.getString("idCardMasked"), identity.getString("doctorUsername"))))
                }
                users.saveActiveAccountId(account)
                if (!patientId.isNullOrBlank()) sync.resumeAfterCredentialsUpdate(syncable(users.loadUser(account)))
                watchAccount(account, token)
                foreground()
                return JSONObject(load(account))
            }
            "previewActivation" -> {
                val preview = PatientActivationClient.preview(body.getString("code"),
                    PatientCredentials.installationId(context)).getOrThrow()
                return JSONObject().put("message", "请确认：${preview.displayName}，${preview.idCardMasked}，医生 ${preview.doctorUsername}")
            }
            "activate" -> {
                val code = PatientActivationClient.normalizeInput(body.getString("code"))
                val token = requireNotNull(accounts.token(account)) { "请先登录医院账号" }
                require(PatientActivationClient.isComplete(code)) { "请输入有效的11位建档手机号" }
                val pending = PatientCredentials.activationPending(context, account)
                    ?: PendingActivationBinding(PatientActivationClient.newRequestId(), code,
                        token, PatientCredentials.installationId(context), account)
                require(pending.activationCode == code) { "有未确认的激活请求，请先使用原手机号重试" }
                check(PatientCredentials.saveActivationPending(context, pending)) { "激活请求未能安全保存" }
                val redeemed = PatientActivationClient.redeem(PatientActivationClient.buildRedeemBody(
                    pending.requestId, pending.activationCode, pending.proposedToken, pending.installationId, account
                ), token).getOrThrow()
                require(identityGeneration.get() == generation && users.activeAccountId() == account) { "绑定请求已取消，请重新登录" }
                check(PatientCredentials.saveActivatedCredential(context, account,
                    PatientServerCredential(redeemed.patientId, pending.proposedToken), redeemed.prescription, redeemed.identity))
                sync.resumeAfterCredentialsUpdate(syncable(users.loadUser(account)))
                return JSONObject(load(account))
            }
            "plan" -> {
                val user = users.loadUser(account)
                val preEvent = user.latestPreTrainingCheck?.recordedAt?.takeIf { it.isNotBlank() }?.let { "pre:$it" }
                require(preEvent != null && user.history.none { it.preTrainingEventId == preEvent }) {
                    "请重新完成本次训练前检查"
                }
                val credential = requireNotNull(PatientCredentials.credential(context, account)) { "请先激活医生档案" }
                val directive = PatientDirectiveClient.fetch(credential.patientToken).getOrThrow()
                if (directive.optInt("directiveVersion") == 2) {
                    return UnifiedPrescriptionV2.prepare(context, account, user, credential, directive, preEvent)
                }
                val refreshed = TrainingDirectiveCoordinator(TrainingDirectiveStore(context),
                    fetchDirective = { Result.success(directive) }).refresh(account, credential)
                require(refreshed is DirectiveRefreshResult.Ready) {
                    when (refreshed) {
                        is DirectiveRefreshResult.NotTrainable -> refreshed.message
                        is DirectiveRefreshResult.NotActivated -> refreshed.message
                        is DirectiveRefreshResult.Unavailable -> refreshed.message
                        is DirectiveRefreshResult.CredentialRejected -> refreshed.message
                        else -> "无法获取本次医生处方"
                    }
                }
                val order = requireNotNull(refreshed.snapshot.trainableOrder())
                val payload = TrainingStartPayload.forPrescription(user,
                    if (user.isReturningUser) DemoFlowType.ReturningUser else DemoFlowType.FirstAdmission,
                    credential.patientId, order)
                val source = JSONObject(payload.toJson())
                val action = requireNotNull(order.singleItem)
                val coachScene = when (action.actionId) {
                    "bird_dog" -> "BirdDogPractice"
                    else -> "DeadBugPractice"
                }
                val gameScene = if (action.actionId == "bird_dog") "BirdDogMinimal" else "SpineV2Minimal"
                val actions = source.getJSONObject("trainingPlan").getJSONArray("recommendedActions")
                objects(actions).forEach { it.put("sceneName", if (it.getString("arTaskType") == "coach_training") coachScene else gameScene) }
                return JSONObject().put("sessionId", UUID.randomUUID().toString()).put("accountId", account)
                    .put("patientId", credential.patientId).put("gender", user.profile?.gender?.wireValue)
                    .put("actionId", action.actionId).put("targetScene", coachScene).put("actions", actions)
                    .put("prescriptionOrderId", order.orderId).put("prescriptionJson", source.getJSONObject("trainingPlan").toString())
                    .put("preTrainingEventId", user.latestPreTrainingCheck?.recordedAt?.takeIf { it.isNotBlank() }?.let { "pre:$it" }.orEmpty())
            }
            "routineRefresh", "routineAnswer", "routineSubmit" -> {
                val credential = requireNotNull(PatientCredentials.credential(context, account)) { "请先激活医生档案" }
                val bound = RoutineScope.of(account, credential, SpineFlowServerConfig.BASE_URL)
                val current = { PatientCredentials.credential(context, account) == credential &&
                    users.activeAccountId() == account }
                var message = ""
                if (command == "routineRefresh") message = routine.refresh(bound, credential, current).message
                if (command == "routineAnswer") {
                    val taskId = body.getLong("taskId")
                    val row = routineStore.read(bound).find { it.task.taskId == taskId } ?: error("请先刷新问卷")
                    val answers = JSONObject(row.answers)
                    val key = body.getString("questionId")
                    val value: Any = when (body.getString("answerType")) {
                        "scale" -> body.getInt("numberValue")
                        "boolean" -> body.getBoolean("boolValue")
                        "multi_choice" -> body.getJSONArray("values")
                        else -> body.getString("textValue")
                    }
                    answers.put(key, value)
                    routine.saveDraft(bound, taskId, answers.toString(), current)
                }
                if (command == "routineSubmit") message = routine.submit(bound, credential, body.getLong("taskId"), current)
                return routineResponse(bound).put("message", message)
            }
            "sync" -> { sync.onForeground(); return JSONObject().put("message", "已请求同步，离线记录保留并自动重试") }
            "configUpdate" -> {
                val installed = ConfigUpdateCoordinator.checkOnce(context)
                return JSONObject().put("message", installed?.let { "动作包已更新：${it.displayName}" } ?: "已完成动作包检查")
            }
            else -> error("不支持的业务操作")
        }
    }

    private fun routineResponse(bound: RoutineScope): JSONObject = JSONObject().put("items", JSONArray().also { array ->
        routineStore.read(bound).forEach { row ->
            val schema = row.task.schema
            val questions = JSONArray().also { qs ->
                schema?.questions?.forEach { q ->
                    val answer = JSONObject(row.answers).opt(q.id)
                    qs.put(JSONObject().put("id", q.id).put("type", q.type).put("prompt", q.prompt)
                        .put("required", q.required).put("min", q.min).put("max", q.max).put("step", q.step)
                        .put("maxLength", q.maxLength).put("minSelections", q.minSelections).put("maxSelections", q.maxSelections)
                        .put("answerSet", answer != null).put("numberValue", (answer as? Number)?.toInt() ?: q.min)
                        .put("boolValue", answer as? Boolean ?: false).put("textValue", answer as? String ?: "")
                        .put("values", answer as? JSONArray ?: JSONArray())
                        .put("options", JSONArray().also { os -> q.options.forEach { os.put(JSONObject().put("value", it.value).put("label", it.label)) } }))
                }
            }
            array.put(JSONObject().put("taskId", row.task.taskId).put("name", schema?.title ?: row.task.name)
                .put("completedAt", row.completedAt.orEmpty()).put("availability", row.availability)
                .put("problem", row.problem.orEmpty()).put("questions", questions))
        }
    })

    private fun toUnity(user: DemoUserData): JSONObject {
        val credential = PatientCredentials.credential(context, user.accountId)
        val daily = user.latestPreTrainingCheck
        val assessment = user.mobileAdmissionAssessment
        return JSONObject().put("accountId", user.accountId).put("role", 0)
            .put("lifecycle", if (user.isReturningUser) 1 else 0)
            .put("profile", JSONObject().put("accountId", user.accountId).put("patientId", credential?.patientId.orEmpty())
                .put("activationBound", credential != null).put("gender", user.profile?.gender?.wireValue.orEmpty())
                .put("ageYears", user.profile?.ageYears ?: 0).put("heightCm", user.profile?.heightCm ?: 0)
                .put("weightKg", user.profile?.weightKg ?: 0))
            .put("userTags", JSONArray(user.userTags)).put("basicSituation", user.admissionIntake?.situation.orEmpty())
            .put("symptoms", JSONArray(listOfNotNull(user.admissionIntake?.symptom))).put("goals", JSONArray(user.admissionIntake?.goals.orEmpty()))
            .put("painParts", JSONArray(user.latestPainPoints.map { it.bodyPart })).put("painLevels", JSONArray(user.latestPainPoints.map { it.painLevel }))
            .put("painFree", user.latestPainPoints.none { it.painLevel > 0 }).put("latestPainLevel", daily?.prePainLevel ?: user.admissionSurvey?.painLevel ?: 0)
            .put("symptomChange", daily?.symptomChange.orEmpty()).put("intakeCompleted", user.admissionIntake != null)
            .put("intakeReviewRequired", user.admissionSurvey?.requiresClinicalReview ?: false)
            .put("admissionCompleted", assessment != null).put("admissionReviewRequired", assessment?.requiresClinicalReview() ?: false)
            .put("preTrainingCheckPassed", daily?.allowedToTrain == true && user.history.none { it.preTrainingEventId == "pre:${daily.recordedAt}" }).put("preTrainingRecordedAt", daily?.recordedAt.orEmpty())
            .put("preTrainingEventId", daily?.recordedAt?.takeIf { it.isNotBlank() }?.let { "pre:$it" }.orEmpty())
            .put("admissionCompletedAt", assessment?.completedAt.orEmpty())
            .put("flexionPainLevel", assessment?.flexion?.painLevel ?: 0).put("extensionPainLevel", assessment?.extension?.painLevel ?: 0)
            .put("flexionResponse", assessment?.flexion?.painResponse?.wireValue.orEmpty()).put("extensionResponse", assessment?.extension?.painResponse?.wireValue.orEmpty())
            .put("flexionPainPhase", assessment?.flexion?.firstPainPhase?.wireValue.orEmpty()).put("extensionPainPhase", assessment?.extension?.firstPainPhase?.wireValue.orEmpty())
            .put("flexionCompletions", assessment?.flexion?.completionCount ?: 0).put("extensionCompletions", assessment?.extension?.completionCount ?: 0)
            .put("painHistory", JSONArray().also { array -> user.painHistory.forEach { row ->
                array.put(JSONObject().put("id", row.id).put("recordedAt", row.recordedAt).put("painLevel", row.painLevel)
                    .put("source", row.source.name).put("painParts", JSONArray(row.painPoints.map { it.bodyPart })))
            } })
            .put("trainingHistory", JSONArray().also { array -> user.history.forEach { row ->
                val result = runCatching { JSONObject(row.resultJson) }.getOrNull()
                array.put(JSONObject().put("sessionId", row.sessionId).put("completedAt", row.completedAt).put("resultJson", row.resultJson)
                    .put("actionId", result?.optJSONArray("actionResults")?.optJSONObject(0)?.optString("actionId").orEmpty())
                    .put("preTrainingEventId", row.preTrainingEventId).put("feedback", row.feedback?.let { "${it.feeling} / ${it.difficulty}" }.orEmpty())
                    .put("completed", result?.optBoolean("completed") ?: false).put("planJson", row.planJson)
                    .put("feedbackPending", row.feedbackPending).put("endReason", row.endReason).put("replaySessionId", row.replaySessionId)
                    .put("feedbackActionIndex", row.feedbackActionIndex).put("actionFeedbacks", row.actionFeedbacks.toFeedbackJson())
                    .put("skipFeedbackPending", row.skipFeedbackPending).put("deferActionFeedback", row.deferActionFeedback))
            } })
    }

    private fun gender(value: String): UserGender = when (value) {
        "男", "male" -> UserGender.Male
        "女", "female" -> UserGender.Female
        else -> UserGender.Unspecified
    }
    private fun syncable(user: DemoUserData): DemoUserData {
        val patientId = PatientCredentials.credential(context, user.accountId)?.patientId
        return user.copy(
            history = user.history.filter { it.isReadyForUpload(patientId) },
            painHistory = user.painHistory.filterNot { it.id.startsWith("imported:") }
        )
    }
    private fun objects(array: JSONArray?): List<JSONObject> =
        if (array == null) emptyList() else (0 until array.length()).map { array.getJSONObject(it) }
    private fun strings(array: JSONArray?): List<String> =
        if (array == null) emptyList() else (0 until array.length()).map { array.getString(it) }
}
