package com.metaspine.mobile;

/** UI-thread sequence. The host cancels its callbacks and voice together on pause or retry. */
final class CalibrationTiming {
    interface Host {
        void speak(String clip, Runnable done);
        void later(int milliseconds, Runnable action);
        void hint(String text);
        void sample();
        void confirm();
    }

    private final Host host;
    CalibrationTiming(Host host) { this.host = host; }

    void guide(String voice, int seconds) {
        host.hint("跟随语音摆好姿势，稍后会自动倒计时");
        host.speak(voice, () -> prepare(seconds));
    }

    private void prepare(int seconds) {
        if (seconds == 0) {
            host.hint("保持不动，即将采集");
            host.speak("calibration_hold", () -> countdown(3));
            return;
        }
        host.hint("调整姿势　还剩 " + seconds + " 秒");
        host.later(1000, () -> prepare(seconds - 1));
    }

    private void countdown(int digit) {
        if (digit == 0) {
            host.sample();
            return;
        }
        host.hint("保持不动　" + digit);
        host.speak("calibration_" + digit, null);
        host.later(1000, () -> countdown(digit - 1));
    }

    void captured(Runnable next) {
        host.hint("已采集，请等待下一条语音");
        host.later(2000, next);
    }

    void preview(String voice, boolean autoReturn) {
        host.hint("蓝色为左侧，橙色为右侧");
        host.speak(voice, () -> {
            if (autoReturn) host.speak("calibration_return", () -> returnIn(10));
            else host.hint("检查动作后，请确认完成");
        });
    }

    private void returnIn(int seconds) {
        if (seconds == 0) host.confirm();
        else {
            host.hint("检查动作　" + seconds + " 秒后自动返回");
            host.later(1000, () -> returnIn(seconds - 1));
        }
    }
}
