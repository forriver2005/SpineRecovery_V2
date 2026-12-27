using UnityEngine;
using UnityEngine.SceneManagement;
using TMPro;
using UnityEngine.UI;

// Present only in the migrated coach scenes. Never installed into game scenes.
public sealed class MobileCoachControls : MonoBehaviour
{
    [SerializeField] private PracticeSessionController session;
    [SerializeField] private AvatarMotionSource input;
    [SerializeField] private TMP_Text pauseLabel;
    private static MobileCoachControls pausedOwner;
    private static float pausedStartedAt = -1f;
    private static float accumulatedPauseSeconds;
    private float previousTimeScale;
    private bool previousAudioPause;
    private bool previousInputFreeze;
    private Button pauseButton;
    private Sprite pauseSprite;
    public static bool IsPaused => pausedOwner != null;
    internal static MobileCoachControls PausedOwner => pausedOwner;
    internal CoachCalibrationPanel Preparation => session != null ? session.GetComponent<CoachCalibrationPanel>() : null;
    internal bool IsTrainingActive => session != null && session.HasTrainingPlaybackStarted;

    private void Start()
    {
        if (pauseButton != null && PracticeSessionController.IsCurrentCoachScene(gameObject.scene.name))
        {
            CoachHud.ConfigureCanvas(GetComponent<CanvasScaler>());
            var rect = pauseButton.image.rectTransform;
            rect.anchorMin = rect.anchorMax = Vector2.one;
            rect.pivot = Vector2.one * .5f;
            rect.anchoredPosition = new Vector2(-84, -72);
            rect.sizeDelta = new Vector2(112, 112);
        }
        if (session != null && FiveImuVmcSession.UsesModel(gameObject.scene) &&
            SpineRecovery.App.AppBootstrap.Instance?.Training.CurrentPlan != null)
            SpineRecovery.App.TrainingPauseMenu.AttachCoach(this, pauseLabel?.font);
    }

    // Only the pose receiver may run during manual calibration. Keep the lesson clock paused.
    internal void SetCalibrationInput(bool enabled)
    {
        if (pausedOwner == this && input != null) input.Freeze = !enabled;
    }
    public static float TotalPausedSeconds =>
        accumulatedPauseSeconds +
        (pausedOwner != null && pausedStartedAt >= 0f
            ? Time.realtimeSinceStartup - pausedStartedAt
            : 0f);

    private void Awake()
    {
        if (pauseLabel == null) return;
        pauseButton = pauseLabel.GetComponentInParent<Button>(true);
        if (pauseButton == null || pauseButton.image == null) return;
        pauseSprite = Resources.Load<Sprite>(PracticeSessionController.IsCurrentCoachScene(gameObject.scene.name)
            ? "CoachFlow/Art/Pause" : "ActionLibrary/PauseButton");
        pauseButton.image.sprite = pauseSprite;
        pauseButton.image.color = Color.white;
        pauseLabel.enabled = pauseSprite == null;
    }

    public void TogglePause()
    {
        SetPaused(!IsPaused);
    }

    public void SetPaused(bool pause)
    {
        if (pause == (pausedOwner == this)) return;
        bool pauseMenuVisible = false;
        if (pause)
        {
            previousTimeScale = Time.timeScale;
            previousAudioPause = AudioListener.pause;
            previousInputFreeze = input != null && input.Freeze;
            pausedOwner = this;
            pausedStartedAt = Time.realtimeSinceStartup;
            Time.timeScale = 0f;
            AudioListener.pause = true;
            if (input != null) input.Freeze = true;
            pauseMenuVisible = FindObjectOfType<DeadBugStartMenuController>(true)?.ShowPracticePauseControls() == true;
        }
        else
        {
            if (pausedOwner == this && pausedStartedAt >= 0f)
            {
                accumulatedPauseSeconds +=
                    Mathf.Max(0f, Time.realtimeSinceStartup - pausedStartedAt);
            }
            pausedOwner = null;
            pausedStartedAt = -1f;
            Time.timeScale = previousTimeScale;
            AudioListener.pause = previousAudioPause;
            if (input != null) input.Freeze = previousInputFreeze;
            FindObjectOfType<DeadBugStartMenuController>(true)?.HidePracticePauseControls();
        }
        session?.SetPreparationPaused(pause);
        if (pauseLabel != null) pauseLabel.text = pause ? "继续" : "暂停";
        if (pauseButton != null)
        {
            if (pauseMenuVisible) pauseButton.gameObject.SetActive(false);
            if (pauseButton.image != null && pauseSprite != null)
            {
                pauseButton.image.sprite = pause
                    ? Resources.Load<Sprite>("ActionLibrary/ContinueButton") : pauseSprite;
            }
        }
    }

    public void BackToSelection()
    {
        Stop();
        SceneLoadingOverlay.Load("ActionLibrary");
    }

    public void BackToEntry()
    {
        Stop();
        SceneLoadingOverlay.Load("CoachModeEntry");
    }

    public void ReturnToPhone()
    {
        Stop();
        if (!SpineFlowTrainingSession.TryReturnToMobile())
            SceneLoadingOverlay.Load("CoachModeEntry");
    }

    public void RestartPractice()
    {
        Stop();
        SceneLoadingOverlay.Load(gameObject.scene.name);
    }

    private void Stop()
    {
        SetPaused(false);
        session?.StopPractice();
    }

    private void OnApplicationPause(bool pause)
    {
        if (pause && session != null) SetPaused(true);
    }

    private void OnDisable()
    {
        SetPaused(false);
    }
}
