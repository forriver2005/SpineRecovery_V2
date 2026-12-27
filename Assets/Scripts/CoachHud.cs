using MetaSpine.UI;
using TMPro;
using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.UI;

// Screen-space artwork only. The two avatars stay on the practice camera.
public sealed class CoachHud : MonoBehaviour
{
    internal static readonly Vector2 Resolution = new Vector2(1920, 863);
    internal static readonly Color PauseShade = new Color32(14, 10, 40, 215);
    public Texture2D sky;
    public GameObject lesson, narration, chevrons, dim, countdown;
    public TMP_Text title, instructions, skipLabel, countdownText;
    public Button skip;
    public RectTransform introHeader, modeHeader, progress, phasePill, coachTag;
    public TMP_Text introName, introStage, subtitle, modeName, counter, phase, target, coachName;
    public GameObject userTag;

    private Camera sceneCamera;
    private CameraClearFlags clearFlags;
    private CommandBuffer backdrop;
    private float backdropAspect;

    private void Start()
    {
        // The mobile display bootstrap resets scene scalers before Start.
        ConfigureCanvas(GetComponent<CanvasScaler>());
        sceneCamera = Camera.main;
        if (sceneCamera == null) return;
        clearFlags = sceneCamera.clearFlags;
        sceneCamera.clearFlags = CameraClearFlags.SolidColor;
        backdrop = new CommandBuffer { name = "Coach sky" };
        FitSky();
        sceneCamera.AddCommandBuffer(CameraEvent.BeforeForwardOpaque, backdrop);
    }

    private void LateUpdate()
    {
        if (sceneCamera != null && !Mathf.Approximately(sceneCamera.aspect, backdropAspect)) FitSky();
    }

    private void FitSky()
    {
        backdropAspect = sceneCamera.aspect;
        float ratio = backdropAspect * sky.height / sky.width;
        var scale = new Vector2(Mathf.Min(1, ratio), Mathf.Min(1, 1 / ratio));
        // Crop around the moon on narrower displays without stretching it.
        var offset = new Vector2(.35f * (1 - scale.x), .5f * (1 - scale.y));
        backdrop.Clear();
        backdrop.Blit(sky, BuiltinRenderTextureType.CameraTarget, scale, offset);
    }

    private void OnDestroy()
    {
        if (backdrop == null) return;
        if (sceneCamera != null)
        {
            sceneCamera.RemoveCommandBuffer(CameraEvent.BeforeForwardOpaque, backdrop);
            sceneCamera.clearFlags = clearFlags;
        }
        backdrop.Release();
    }

    internal static void ConfigureCanvas(CanvasScaler scaler)
    {
        scaler.uiScaleMode = CanvasScaler.ScaleMode.ScaleWithScreenSize;
        scaler.referenceResolution = Resolution;
        scaler.screenMatchMode = CanvasScaler.ScreenMatchMode.Expand;
    }

    internal void SetAction(string action)
    {
        introName.text = modeName.text = action;
        float extra = Mathf.Clamp(action.Length - 3, 0, 8) * 34;
        introHeader.sizeDelta = new Vector2(314 + extra, 82);
        modeHeader.sizeDelta = new Vector2(288 + extra, 76);
        RefreshCoach();
    }

    internal void RefreshCoach()
    {
        string name = CoachAvatarPicker.SelectedName;
        coachName.text = "教练 · " + name;
        coachTag.sizeDelta = new Vector2(Mathf.Max(162, coachName.GetPreferredValues(coachName.text).x + 38), 50);
    }

    internal void ShowStage(string stage)
    {
        bool preparing = stage == "准备跟练";
        introHeader.gameObject.SetActive(true);
        modeHeader.gameObject.SetActive(false);
        progress.gameObject.SetActive(false);
        introStage.text = preparing ? stage : "动作讲解";
        subtitle.text = preparing || stage == "动作讲解" ? "" : stage;
        subtitle.transform.parent.gameObject.SetActive(subtitle.text.Length > 0);
        narration.SetActive(!preparing);
        chevrons.SetActive(!preparing);
        skipLabel.rectTransform.anchoredPosition = new Vector2(preparing ? 0 : -17, 0);
        userTag.SetActive(false);
        coachTag.gameObject.SetActive(true);
    }

    internal void ShowProgress(int set, int sets, int repetition, int repetitions,
        string cue, string limb, bool holding, bool correcting)
    {
        introHeader.gameObject.SetActive(false);
        modeHeader.gameObject.SetActive(true);
        progress.gameObject.SetActive(true);
        userTag.SetActive(true);
        coachTag.gameObject.SetActive(true);
        string group = sets > 1 ? $"<size=70%>第 {set}/{sets} 组  ·  </size>" : "";
        counter.text = $"{group}第 {repetition}<color=#B8B2E0><size=68%> / {repetitions} 次</size></color>";
        phase.text = cue;
        target.text = limb;
        float chipWidth = Mathf.Clamp(phase.preferredWidth + 44, 100, 430);
        float targetWidth = string.IsNullOrEmpty(limb) ? 0 : Mathf.Min(260, target.preferredWidth + 4);
        float gap = targetWidth > 0 ? 14 : 0;
        float rowWidth = chipWidth + gap + targetWidth;
        progress.sizeDelta = new Vector2(Mathf.Max(353, Mathf.Max(rowWidth + 84, counter.preferredWidth + 72)), 146);
        phasePill.sizeDelta = new Vector2(chipWidth, 52);
        phasePill.anchoredPosition = new Vector2((chipWidth - rowWidth) / 2, -26);
        target.rectTransform.sizeDelta = new Vector2(targetWidth, 56);
        target.rectTransform.anchoredPosition = new Vector2((rowWidth - targetWidth) / 2, -26);
        phasePill.GetComponent<Image>().color = correcting ? MetaSpineTheme.Mint :
            holding ? MetaSpineTheme.Gold : cue == "回位" ? MetaSpineTheme.Lavender : MetaSpineTheme.Pink;
    }
}
