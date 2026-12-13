using EVMC4U;
using UnityEngine;
using UnityEngine.SceneManagement;

/// <summary>
/// Bridges EVMC4U's SlimeVR/VMC receiver into V2's SDK-neutral motion source.
/// Pose application stays in ExternalReceiver and scoring stays in the existing
/// coach controllers; this component forwards availability and packet freshness.
/// </summary>
[DisallowMultipleComponent]
[DefaultExecutionOrder(1000)]
public sealed class SlimeVrAvatarMotionAdapter : MonoBehaviour
{
    [SerializeField] private ExternalReceiver receiver;
    [SerializeField] private AvatarMotionSource motionSource;

    private GameObject configuredModel;

    [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.AfterSceneLoad)]
    private static void Install()
    {
        // AfterSceneLoad runs only at startup. The phone opens AppShell first.
        SceneManager.sceneLoaded -= OnSceneLoaded;
        SceneManager.sceneLoaded += OnSceneLoaded;
        foreach (var externalReceiver in FindObjectsOfType<ExternalReceiver>(true))
            EnsureAdapter(externalReceiver);
    }

    private static void OnSceneLoaded(Scene scene, LoadSceneMode mode)
    {
        if (!PracticeSessionController.IsCurrentCoachScene(scene.name)) return;
        foreach (var root in scene.GetRootGameObjects())
            foreach (var externalReceiver in root.GetComponentsInChildren<ExternalReceiver>(true))
                EnsureAdapter(externalReceiver);
    }

    private static void EnsureAdapter(ExternalReceiver externalReceiver)
    {
        // The game bridge owns its receiver's sequence counter.
        if (externalReceiver.GetComponent<VmcGameModeSourceBridge>() != null) return;
        var source = externalReceiver.GetComponent<AvatarMotionSource>();
        if (source == null) source = externalReceiver.gameObject.AddComponent<AvatarMotionSource>();
        var adapter = externalReceiver.GetComponent<SlimeVrAvatarMotionAdapter>();
        if (adapter == null) adapter = externalReceiver.gameObject.AddComponent<SlimeVrAvatarMotionAdapter>();

        // Avoid reinitializing a valid binding and undoing the session's root-scale policy.
        if (adapter.receiver != externalReceiver || adapter.motionSource != source)
            adapter.Configure(externalReceiver, source);
        if (!adapter.enabled) adapter.enabled = true;
    }

    private void Awake()
    {
        if (receiver == null)
        {
            receiver = GetComponent<ExternalReceiver>();
        }

        if (motionSource == null)
        {
            motionSource = GetComponent<AvatarMotionSource>();
        }

        InitializeMotionSource();
    }

    public void Configure(ExternalReceiver externalReceiver, AvatarMotionSource source)
    {
        receiver = externalReceiver;
        motionSource = source;
        InitializeMotionSource();
    }

    private void LateUpdate()
    {
        if (GetComponent<VmcGameModeSourceBridge>() != null) return;
        if (receiver == null || motionSource == null)
        {
            return;
        }

        if (configuredModel != receiver.Model)
        {
            ConfigureModel(receiver.Model);
        }

        receiver.Freeze = motionSource.Freeze;
        receiver.RootScaleOffsetSynchronize = motionSource.RootScaleOffsetSynchronize;
        receiver.SyncCalibrationModeWithScaleOffsetSynchronize =
            motionSource.SyncCalibrationModeWithScaleOffsetSynchronize;

        bool available = receiver.isActiveAndEnabled &&
            receiver.GetAvailable() > 0 && receiver.Model != null;
        motionSource.SetReceiverFrame(receiver.GetRemoteTime(),
            available ? receiver.LastPacketframeCounterInFrame : 0,
            available ? receiver.LastBonePacketCounterInFrame : 0, available);
    }

    private void OnDisable()
    {
        if (motionSource != null) motionSource.SetReceiverFrame(0f, 0, 0, false);
    }

    private void InitializeMotionSource()
    {
        if (receiver == null || motionSource == null)
        {
            return;
        }

        motionSource.Freeze = receiver.Freeze;
        motionSource.RootScaleOffsetSynchronize = receiver.RootScaleOffsetSynchronize;
        motionSource.SyncCalibrationModeWithScaleOffsetSynchronize =
            receiver.SyncCalibrationModeWithScaleOffsetSynchronize;
        ConfigureModel(receiver.Model);
        motionSource.SetAvailable(receiver.GetAvailable() > 0 && receiver.Model != null);
    }

    private void ConfigureModel(GameObject model)
    {
        configuredModel = model;
        Animator animator = model != null ? model.GetComponent<Animator>() : null;
        if (animator == null && model != null)
        {
            animator = model.GetComponentInChildren<Animator>();
        }

        motionSource.Configure(animator);
    }
}
