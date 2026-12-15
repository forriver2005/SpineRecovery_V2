using UnityEngine;

namespace SpineRecovery.App
{
    /// <summary>
    /// Thin Unity-to-Android entry point for the embedded SlimeVR runtime.
    /// The native Activity and runtime are supplied by the SlimeVR Android plugin.
    /// </summary>
    public static class EmbeddedSlimeVrBridge
    {
        internal static readonly string[] ImuRoles = {
            "body:left_hand", "body:right_hand", "body:left_lower_leg", "body:right_lower_leg", "body:waist" };
        internal static readonly string[] ImuNames = { "左手腕", "右手腕", "左小腿", "右小腿", "腰部" };

        internal static SlimeVrHapticTrackerSnapshot ConnectedImu(SlimeVrHapticTrackerSnapshot[] trackers, int index)
        {
            if (trackers != null)
                foreach (var tracker in trackers)
                    if (tracker != null && tracker.connected && tracker.bodyPosition == ImuRoles[index]) return tracker;
            return null;
        }

        [System.Serializable]
        public sealed class RuntimeState
        {
            public string state;
            public bool serverReady;
            public bool rpcReady;
            public bool skeletonFresh;
            public bool vmcSkeletonOutputFresh;
            public SlimeVrHapticTrackerSnapshot[] trackers;
        }

        public static bool TryReadState(out RuntimeState state, bool imuOnly = false)
        {
            state = null;
#if UNITY_ANDROID && !UNITY_EDITOR
            try
            {
                using (var managerClass = new AndroidJavaClass("dev.slimevr.android.SlimeVrRuntimeManager"))
                using (var manager = managerClass.GetStatic<AndroidJavaObject>("INSTANCE"))
                using (var snapshot = manager.Call<AndroidJavaObject>("snapshot"))
                using (var nativeState = snapshot.Call<AndroidJavaObject>("getState"))
                using (var trackers = snapshot.Call<AndroidJavaObject>("getTrackerStates"))
                {
                    state = new RuntimeState
                    {
                        state = nativeState.Call<string>("name"),
                        serverReady = snapshot.Call<bool>("getServerReady"),
                        rpcReady = snapshot.Call<bool>("getRpcReady"),
                        skeletonFresh = snapshot.Call<bool>("getSkeletonFresh"),
                        vmcSkeletonOutputFresh = snapshot.Call<bool>("getVmcSkeletonOutputFresh"),
                        trackers = new SlimeVrHapticTrackerSnapshot[trackers.Call<int>("size")]
                    };
                    var selectedTrackers = new System.Collections.Generic.List<SlimeVrHapticTrackerSnapshot>();
                    for (int i = 0; i < state.trackers.Length; i++)
                    {
                        using (var tracker = trackers.Call<AndroidJavaObject>("get", i))
                        {
                            if (imuOnly && !tracker.Call<bool>("isImu")) continue;
                            selectedTrackers.Add(new SlimeVrHapticTrackerSnapshot
                            {
                                hardwareId = tracker.Call<string>("getHardwareId"),
                                trackerNum = tracker.Call<int>("getTrackerNum"),
                                name = tracker.Call<string>("getName"),
                                ip = tracker.Call<string>("getIp"),
                                bodyPosition = tracker.Call<string>("getBodyPosition"),
                                status = tracker.Call<string>("getStatus"),
                                batteryPercent = tracker.Call<int>("getBatteryPercent"),
                            connected = tracker.Call<bool>("getConnected")
                            });
                        }
                    }
                    state.trackers = selectedTrackers.ToArray();
                    return true;
                }
            }
            catch (System.Exception error) { Debug.LogWarning("SlimeVR snapshot unavailable: " + error.Message); }
#endif
            return false;
        }
        internal static void StartTrackerMonitoring()
        {
#if UNITY_ANDROID && !UNITY_EDITOR
            try
            {
                using (var player = new AndroidJavaClass("com.unity3d.player.UnityPlayer"))
                using (var activity = player.GetStatic<AndroidJavaObject>("currentActivity"))
                using (var service = new AndroidJavaClass("dev.slimevr.android.SlimeVrForegroundService"))
                using (var companion = service.GetStatic<AndroidJavaObject>("Companion"))
                    companion.Call("start", activity);
            }
            catch (System.Exception e) { Debug.LogWarning("追踪服务启动失败 " + e.Message); }
#endif
        }

        private const string ActivityClass = "dev.slimevr.android.EmbeddedSlimeVrActivity";
        internal static void ReloadFixedBindings()
        {
#if UNITY_ANDROID && !UNITY_EDITOR
            using (var player = new AndroidJavaClass("com.unity3d.player.UnityPlayer"))
            using (var activity = player.GetStatic<AndroidJavaObject>("currentActivity"))
            using (var cls = new AndroidJavaClass("dev.slimevr.android.SlimeVrRuntimeManager"))
            using (var manager = cls.GetStatic<AndroidJavaObject>("INSTANCE"))
                manager.Call("reloadBindings", activity);
#endif
        }

        private const string InitialRouteExtra = "dev.slimevr.android.extra.INITIAL_ROUTE";
        private const string AllowDirectRouteExtra = "dev.slimevr.android.extra.ALLOW_DIRECT_ROUTE";

        private const string SupineActivity = "com.metaspine.mobile.SupineCalibrationActivity";
#if UNITY_EDITOR
        // The editor fixture supplies only the Android activity boundary.
        internal static System.Action<string> EditorSupineLaunch;
        internal static System.Func<bool> EditorSupineValid;
        internal static System.Action<int> EditorStandingLaunch;
        internal static System.Func<bool> EditorStandingValid;
#endif

        public static bool TryOpenSupineCalibration(string attemptId, int heightCm, out string error, bool autoReturn = true)
        {
            error = null;
#if UNITY_ANDROID && !UNITY_EDITOR
            try
            {
                using (var unityPlayer = new AndroidJavaClass("com.unity3d.player.UnityPlayer"))
                using (var activity = unityPlayer.GetStatic<AndroidJavaObject>("currentActivity"))
                using (var calibration = new AndroidJavaClass(SupineActivity))
                    calibration.CallStatic("open", activity, attemptId, heightCm, autoReturn);
                return true;
            }
            catch (System.Exception exception)
            {
                error = "无法打开内嵌 SlimeVR 校准：" + exception.Message;
                Debug.LogError(error + "\n" + exception.StackTrace);
                return false;
            }
#else
#if UNITY_EDITOR
            if (EditorSupineLaunch != null)
            {
                EditorSupineLaunch(attemptId);
                return true;
            }
#endif
            error = "内嵌 SlimeVR 校准仅可在安装了 Android SlimeVR 插件的设备上使用。";
            return false;
#endif
        }

        public static string ConsumeSupineResult(string attemptId)
        {
#if UNITY_ANDROID && !UNITY_EDITOR
            try
            {
                using (var calibration = new AndroidJavaClass(SupineActivity))
                    return calibration.CallStatic<string>("consumeResult", attemptId);
            }
            catch (System.Exception error) { Debug.LogError("读取卧姿校准结果失败：" + error.Message); }
#endif
            return "cancelled";
        }

        public static bool HasValidSupineCalibration()
        {
#if UNITY_EDITOR
            if (EditorSupineValid != null) return EditorSupineValid();
#endif
#if UNITY_ANDROID && !UNITY_EDITOR
            try
            {
                using (var calibration = new AndroidJavaClass(SupineActivity))
                    return calibration.CallStatic<bool>("isValid");
            }
            catch (System.Exception error) { Debug.LogError("读取卧姿校准状态失败：" + error.Message); }
#endif
            return false;
        }

        /// <summary>
        /// Either native calibration mode can satisfy the preparation status.
        /// </summary>
        public static bool HasValidCalibration() => HasValidSupineCalibration() || HasValidStandingCalibration();

        public static bool HasValidStandingCalibration()
        {
#if UNITY_EDITOR
            return EditorStandingValid?.Invoke() == true;
#else
#if UNITY_ANDROID && !UNITY_EDITOR
            try
            {
                if (HasValidSupineCalibration()) return false;
                using (var cls = new AndroidJavaClass("dev.slimevr.android.SlimeVrRuntimeManager"))
                using (var manager = cls.GetStatic<AndroidJavaObject>("INSTANCE"))
                using (var snapshot = manager.Call<AndroidJavaObject>("snapshot"))
                using (var trackers = snapshot.Call<AndroidJavaObject>("getTrackerStates"))
                {
                    // Our five-IMU layout has wrists, lower legs and waist, but no foot trackers.
                    if (!snapshot.Call<bool>("getServerReady") ||
                        snapshot.Call<bool>("getMountingCalibrationRequired")) return false;
                    bool mounted = snapshot.Call<string>("getMountingMethod") == "AUTOMATIC" ||
                        snapshot.Call<bool>("getManualMountingConfigured") || snapshot.Call<bool>("getSavedMountingEnabled");
                    if (!mounted) return false;
                    var required = new System.Collections.Generic.HashSet<string>(ImuRoles);
                    for (int i = 0; i < trackers.Call<int>("size"); i++)
                        using (var tracker = trackers.Call<AndroidJavaObject>("get", i))
                        {
                            string role = tracker.Call<string>("getBodyPosition");
                            if (!required.Contains(role)) continue;
                            if (!tracker.Call<bool>("isImu") || !tracker.Call<bool>("getConnected") ||
                                tracker.Call<bool>("getNeedsReset")) return false;
                            required.Remove(role);
                        }
                    return required.Count == 0;
                }
            }
            catch (System.Exception exception) { Debug.LogWarning("读取 SlimeVR 站姿校准状态失败：" + exception.Message); }
#endif
            return false;
#endif
        }

        internal static bool ConsumeStandingConfirmation()
        {
#if UNITY_ANDROID && !UNITY_EDITOR
            try
            {
                using (var calibration = new AndroidJavaClass("com.metaspine.mobile.StandingCalibrationActivity"))
                    return calibration.CallStatic<bool>("consumeConfirmed");
            }
            catch (System.Exception e) { Debug.LogWarning("读取站姿校准结果失败 " + e.Message); return false; }
#else
            return true;
#endif
        }

        public static bool TryOpenStandingCalibration(int heightCm, out string error)
        {
            error = null;
#if UNITY_ANDROID && !UNITY_EDITOR
            try
            {
                using (var player = new AndroidJavaClass("com.unity3d.player.UnityPlayer"))
                using (var activity = player.GetStatic<AndroidJavaObject>("currentActivity"))
                using (var calibration = new AndroidJavaClass("com.metaspine.mobile.StandingCalibrationActivity"))
                    calibration.CallStatic("open", activity, heightCm);
                return true;
            }
            catch (System.Exception exception)
            {
                error = "无法打开 SlimeVR 站姿校准：" + exception.Message;
                Debug.LogError(error);
                return false;
            }
#else
#if UNITY_EDITOR
            if (EditorStandingLaunch != null)
            {
                EditorStandingLaunch(heightCm);
                return true;
            }
#endif
            error = "SlimeVR 界面仅可在安装了 Android SlimeVR 插件的设备上使用。";
            return false;
#endif
        }

        public static bool TryOpenFullInterface(out string error) => TryOpenInterface("/", out error);

        private static bool TryOpenInterface(string route, out string error)
        {
            error = null;
#if UNITY_ANDROID && !UNITY_EDITOR
            try
            {
                using (var unityPlayer = new AndroidJavaClass("com.unity3d.player.UnityPlayer"))
                using (var activity = unityPlayer.GetStatic<AndroidJavaObject>("currentActivity"))
                using (var classApi = new AndroidJavaClass("java.lang.Class"))
                using (var activityClass = classApi.CallStatic<AndroidJavaObject>("forName", ActivityClass))
                using (var intent = new AndroidJavaObject("android.content.Intent", activity, activityClass))
                {
                    intent.Call<AndroidJavaObject>("putExtra", InitialRouteExtra, route);
                    intent.Call<AndroidJavaObject>("putExtra", AllowDirectRouteExtra, true);
                    activity.Call("startActivity", intent);
                    Debug.Log("[SlimeVR] embedded interface started; route=" + route);
                    return true;
                }
            }
            catch (System.Exception exception)
            {
                error = "无法打开 SlimeVR 界面：" + exception.Message;
                Debug.LogError(error + "\n" + exception.StackTrace);
                return false;
            }
#else
            error = "SlimeVR 界面仅可在安装了 Android SlimeVR 插件的设备上使用。";
            return false;
#endif
        }

        /// <summary>
        /// Returns the embedded runtime snapshot so connection/startup failures
        /// are included in the exported Unity diagnostic log. The native
        /// manager owns the server, RPC and tracker state; Unity only samples
        /// its public snapshot and never touches the server directly.
        /// </summary>
        public static bool TryGetRuntimeDiagnostics(out string diagnostics)
        {
            diagnostics = null;
#if UNITY_ANDROID && !UNITY_EDITOR
            try
            {
                using (var managerClass = new AndroidJavaClass("dev.slimevr.android.SlimeVrRuntimeManager"))
                using (var manager = managerClass.GetStatic<AndroidJavaObject>("INSTANCE"))
                using (var snapshot = manager.Call<AndroidJavaObject>("snapshot"))
                {
                    diagnostics = snapshot.Call<string>("toString");
                    return !string.IsNullOrEmpty(diagnostics);
                }
            }
            catch (System.Exception exception)
            {
                diagnostics = "snapshot exception: " + exception.Message;
                return false;
            }
#else
            diagnostics = "embedded runtime diagnostics require Android";
            return false;
#endif
        }

        /// <summary>
        /// Probes the native WebSocket API connection list.  The runtime can be
        /// healthy while the embedded page is unable to open its local socket;
        /// this distinguishes those two cases in the exported log.
        /// </summary>
        public static bool TryGetWebSocketDiagnostics(out string diagnostics)
        {
            bool available = TryReadState(out RuntimeState snapshot);
            diagnostics = available ? "runtime=" + snapshot.state + ", rpcReady=" + snapshot.rpcReady : "runtime unavailable";
            return available;
        }
    }
}
