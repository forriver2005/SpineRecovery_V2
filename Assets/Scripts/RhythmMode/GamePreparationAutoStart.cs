using UnityEngine;
using UnityEngine.UI;

// One timer on the visible start button, shared by ring, Taiko and curve games.
[DefaultExecutionOrder(1000)]
public sealed class GamePreparationAutoStart : MonoBehaviour
{
    public const float DelaySeconds = 10f;
    public float SecondsRemaining { get; private set; } = DelaySeconds;
    public bool IsCounting { get; private set; }
    Button button;
    GameWorkoutScene game;
    TaikoNight.TaikoNightSelection selection;
    double readySince = -1;
    bool fired, paused, focused = true;

    internal static void Attach(Button button, GameWorkoutScene game)
    {
        if (button == null || game == null || button.GetComponent<GamePreparationAutoStart>() != null) return;
        var timer = button.gameObject.AddComponent<GamePreparationAutoStart>();
        timer.button = button;
        timer.game = game;
        timer.selection = button.GetComponentInParent<TaikoNight.TaikoNightSelection>();
        button.onClick.AddListener(timer.OnStartClicked);
        game.PreparationAutoStart = timer;
    }

    void LateUpdate() => Tick(Time.realtimeSinceStartupAsDouble);

    internal void Tick(double now)
    {
        // A manual pause preserves the remaining time. On resume, recheck the pose
        // and admission before rebasing the clock on the first unpaused frame.
        if (game != null && (game.IsPaused || game.Lesson != null)) { readySince = -1; return; }
        // Calibration and the receiver update at different points in the frame.
        // Re-evaluate the visible legacy button after both have applied their state;
        // otherwise a transient missing frame can leave it disabled indefinitely.
        if (game != null && game.IsMenuVisible && button == game.menu.TrainingStartButton &&
            game.bridgeWave == null && game.taikoNightAction == null)
            game.menu.RefreshCalibrationGate();
        bool allowed = !paused && focused && game != null && game.CanAutoStartFromPreparation &&
            button != null && button.isActiveAndEnabled && button.IsInteractable() &&
            (selection == null || selection.IsPreparationVisible);
        if (!allowed) { ResetTimer(); return; }
        if (fired) return;
        if (game.TryOpenFirstSetLesson()) { ResetTimer(); return; }
        if (readySince < 0) readySince = now - (DelaySeconds - SecondsRemaining);
        IsCounting = true;
        SecondsRemaining = Mathf.Max(0f, DelaySeconds - (float)(now - readySince));
        if (SecondsRemaining > 0f) return;
        OnStartClicked();
        // Use exactly the same handlers and final admission checks as a click.
        button.onClick.Invoke();
    }

    void OnStartClicked() { fired = true; IsCounting = false; }
    void ResetTimer() { readySince = -1; SecondsRemaining = DelaySeconds; IsCounting = false; fired = false; }
    void OnEnable() => ResetTimer();
    void OnDisable() => ResetTimer();
    void OnApplicationPause(bool value) { paused = value; ResetTimer(); }
    void OnApplicationFocus(bool value) { focused = value; ResetTimer(); }
    void OnDestroy() { if (button != null) button.onClick.RemoveListener(OnStartClicked); }
}
