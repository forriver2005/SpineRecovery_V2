using TMPro;
using UnityEngine;
using UnityEngine.UI;

namespace SpineRecovery.App
{
    public sealed partial class TrainingPauseMenu
    {
#if UNITY_EDITOR
        internal static System.Func<EmbeddedSlimeVrBridge.RuntimeState> EditorImuState { get; set; }
#endif
        private float nextImuCheck;
        private bool imuInterrupted;
        private int onlineCount;
        private readonly SlimeVrHapticTrackerSnapshot[] imus =
            new SlimeVrHapticTrackerSnapshot[EmbeddedSlimeVrBridge.ImuRoles.Length];
        private TMP_Text imuSummary;
        private TMP_Text[] imuStates, imuBatteries;
        private Button reconnectButton;

        private bool IsTrainingActive => game != null ? game.UsesFiveImu && game.IsPlaying :
            coach != null && coach.IsTrainingActive;

        private bool CheckImus()
        {
            // Keep polling while timeScale is zero. Preparation and set breaks have their own controls.
            if (!imuInterrupted && !IsTrainingActive) return true;
            nextImuCheck = Time.unscaledTime + .5f;
#if UNITY_EDITOR
            if (EditorImuState == null) return true;
            var snapshot = EditorImuState();
#else
            if (Application.platform != RuntimePlatform.Android) return true;
            if (!EmbeddedSlimeVrBridge.TryReadState(out var snapshot, imuOnly: true)) snapshot = null;
#endif
            var trackers = snapshot?.serverReady == true ? snapshot.trackers : null;
            onlineCount = 0;
            for (int i = 0; i < imus.Length; i++)
            {
                imus[i] = EmbeddedSlimeVrBridge.ConnectedImu(trackers, i);
                if (imus[i] != null) onlineCount++;
            }

            bool connected = onlineCount == imus.Length;
            if (!connected && (!imuInterrupted || calibration != null))
            {
                imuInterrupted = calibrationRequired = true;
                CancelCalibration();
                if (game == null && !MobileCoachControls.IsPaused) coach.SetPaused(true);
                else if (game != null && !game.IsPaused && !ownsPause) ToggleGamePause();
                // SetPaused may already have opened the modal via ShowCoach.
                if (reconnectButton == null) ShowPause();
            }
            else if (reconnectButton != null) RefreshImuStatus();
            return connected;
        }

        private void ShowImuStatus()
        {
            imuSummary = Page("IMU 连接状态 · 训练已暂停", "");
            imuStates = new TMP_Text[imus.Length];
            imuBatteries = new TMP_Text[imus.Length];
            for (int i = 0; i < imus.Length; i++)
            {
                float y = 162 - 58 * i;
                TutorialUI.Text(card, font, EmbeddedSlimeVrBridge.ImuNames[i], new Vector2(-240, y), new Vector2(200, 54), 32);
                imuBatteries[i] = TutorialUI.Text(card, font, "", new Vector2(0, y), new Vector2(240, 54), 29);
                imuStates[i] = TutorialUI.Text(card, font, "", new Vector2(240, y), new Vector2(200, 54), 32);
            }
            reconnectButton = TutorialUI.Button(card, font, "重新校准", new Vector2(0, -180),
                new Vector2(660, 94), Recalibrate, 36);
            if (Training.IsV2Prescription)
            {
                TutorialUI.Button(card, font, "跳过动作", new Vector2(-170, -305), new Vector2(320, 86), ShowSkip, 32);
                TutorialUI.Button(card, font, "结束训练", new Vector2(170, -305), new Vector2(320, 86), ShowEnd, 32);
            }
            else Add("结束训练", -305, ShowEnd);
            RefreshImuStatus();
        }

        private void RefreshImuStatus()
        {
            reconnectButton.interactable = onlineCount == imus.Length;
            imuSummary.text = reconnectButton.interactable ? "全部已连接，请点击「重新校准」后继续训练" :
                $"已连接 {onlineCount} / {imus.Length}，请检查断开的传感器，等待重连";
            for (int i = 0; i < imus.Length; i++)
            {
                bool online = imus[i] != null;
                imuStates[i].text = online ? "已连接" : "未连接";
                imuStates[i].color = online ? new Color(.4f, .94f, .76f) : new Color(1f, .56f, .45f);
                int battery = imus[i]?.batteryPercent ?? -1;
                imuBatteries[i].text = battery >= 0 && battery <= 100 ? $"电量 {battery}%" : "";
            }
        }
    }
}
