using UnityEngine;

namespace SpineRecovery.App
{
    /// <summary>
    /// Thin Unity-to-Android entry point for the embedded SlimeVR runtime.
    /// The native Activity and runtime are supplied by the SlimeVR Android plugin.
    /// </summary>
    public static class EmbeddedSlimeVrBridge
    {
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
#endif

        public static bool TryOpenSupineCalibration(string attemptId, int heightCm, out string error)
        {
            error = null;
#if UNITY_ANDROID && !UNITY_EDITOR
            try
            {
                using (var unityPlayer = new AndroidJavaClass("com.unity3d.player.UnityPlayer"))
                using (var activity = unityPlayer.GetStatic<AndroidJavaObject>("currentActivity"))
                using (var calibration = new AndroidJavaClass(SupineActivity))
                    calibration.CallStatic("open", activity, attemptId, heightCm);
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
        /// Opens discovery and body-position assignment, including replacement
        /// sensors whose hardware identifiers were not in the previous selection.
        /// </summary>
        public static bool TryOpenFullInterface(out string error)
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
                    intent.Call<AndroidJavaObject>("putExtra", InitialRouteExtra, "/");
                    intent.Call<AndroidJavaObject>("putExtra", AllowDirectRouteExtra, true);
                    activity.Call("startActivity", intent);
                    Debug.Log("[SlimeVR] full administrator interface started");
                    return true;
                }
            }
            catch (System.Exception exception)
            {
                error = "无法打开完整 SlimeVR 管理界面：" + exception.Message;
                Debug.LogError(error + "\n" + exception.StackTrace);
                return false;
            }
#else
            error = "完整 SlimeVR 管理界面仅可在安装了 Android SlimeVR 插件的设备上使用。";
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
