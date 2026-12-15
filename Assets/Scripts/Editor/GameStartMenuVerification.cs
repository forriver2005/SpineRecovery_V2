using System;
using System.Linq;
using TMPro;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.SceneManagement;
using UnityEngine.UI;

// Play-mode check for both the authored canvas and menus instantiated at runtime.
[InitializeOnLoad]
public static class GameStartMenuVerification
{
    const string Flag = nameof(GameStartMenuVerification);
    static readonly string[] Scenes = GameTestMenu.Scenes.Concat(new[] {
        "SideBridgeOpposite_RingBridge_Dynamic", "SideBridgeOpposite_RingBridge_Hold30"
    }).ToArray();
    static int index, phase, firstFrame;
    static double deadline;

    static GameStartMenuVerification()
    {
        if (SessionState.GetBool(Flag, false)) Subscribe();
    }

    public static void Run()
    {
        EditorSceneManager.OpenScene("Assets/Scenes/" + Scenes[0] + ".unity");
        SessionState.SetBool(Flag, true);
        Subscribe();
        EditorApplication.isPlaying = true;
    }

    static void Subscribe()
    {
        index = phase = firstFrame = 0;
        deadline = EditorApplication.timeSinceStartup + 90;
        EditorApplication.update -= Tick;
        EditorApplication.update += Tick;
    }

    static void Tick()
    {
        try
        {
            if (EditorApplication.timeSinceStartup > deadline)
                throw new TimeoutException(Scenes[index] + " phase " + phase);
            if (!EditorApplication.isPlaying || EditorApplication.isCompiling) return;
            if (SceneManager.GetActiveScene().name != Scenes[index]) return;
            if (firstFrame == 0) firstFrame = Time.frameCount;
            if (Time.frameCount - firstFrame < 4) return;
            var game = UnityEngine.Object.FindObjectOfType<GameWorkoutScene>();
            if (game == null || game.menu == null) throw new Exception("Missing game menu");
            var buttons = UnityEngine.Object.FindObjectsOfType<Button>();
            foreach (var button in buttons)
            {
                var label = button.GetComponentInChildren<TMP_Text>()?.text;
                if (button.name == "Simple" || button.name == "Standard" || button.name == "Hard" ||
                    label == "简单" || label == "标准" || label == "进阶" || label == "困难")
                    throw new Exception("Visible difficulty button " + button.name);
            }
            if (!buttons.Any(b => b.name == "StartTraining" || b == game.menu.TrainingStartButton ||
                b == game.bridgeWave?.startButton)) throw new Exception("Missing start button");
            if (phase > 0)
            {
                string expected = phase == 1 ? "hard" : "simple";
                if (game.menu.SelectedDifficultyKey != expected ||
                    (game.taikoNightAction != null && game.taikoNightAction.DifficultyKey != expected))
                    throw new Exception("Configured difficulty was lost: " + expected);
            }
            firstFrame = Time.frameCount;
            if (phase < 2)
            {
                game.PrepareMenu(++phase == 1 ? "hard" : "simple");
                return;
            }
            Debug.Log("GAME_MENU_PASS " + Scenes[index]);
            if (index + 1 == Scenes.Length)
            {
                Debug.Log("GAME_MENU_ALL_PASS count=" + Scenes.Length);
                Finish(0);
                return;
            }
            phase = firstFrame = 0;
            deadline = EditorApplication.timeSinceStartup + 45;
            SceneManager.LoadScene(Scenes[++index]);
        }
        catch (Exception error)
        {
            Debug.LogError("GAME_MENU_FAIL " + Scenes[index] + " phase=" + phase + " " + error);
            Finish(1);
        }
    }

    static void Finish(int code)
    {
        EditorApplication.update -= Tick;
        SessionState.SetBool(Flag, false);
        if (Application.isBatchMode) EditorApplication.Exit(code);
        else EditorApplication.isPlaying = false;
    }
}
