package com.metaspine.mobile;

/** UI-thread sequence. The host cancels its callbacks and voice together on pause or retry. */
final class CalibrationTiming {
    static final String END_VOICE = "calibration_end";
    private static final int AUTO_RETURN_MS = 10_000;

    interface Host {
        void countdown(int seconds, int total);
        long nowMs();
        void speak(String clip, Runnable done);
        void later(int milliseconds, Runnable action);
        void hint(String text);
        void sample();
        void confirm();
    }

    private final Host host;
    private long returnAtMs;
    CalibrationTiming(Host host) { this.host = host; }

    void guide(String voice) {
        host.hint("稍后会自动开始倒计时");
        host.speak(voice, () -> {
            host.hint("保持不动，即将采集");
            host.later(1000, () -> countdown(3));
        });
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

    void captured(boolean finalAutoCapture, Runnable next) {
        if (finalAutoCapture) {
            next.run();
            return;
        }
        host.hint("已采集，请等待下一条语音");
        host.later(2000, next);
    }

    void preview(String voice, boolean autoReturn) {
        if (autoReturn) {
            returnAtMs = host.nowMs() + AUTO_RETURN_MS;
            host.speak(voice, null);
            resumeReturn();
            return;
        }
        host.hint("蓝色为左侧，橙色为右侧");
        host.speak(voice, () -> host.hint("检查动作后，请确认完成"));
    }

    void resumeReturn() {
        long remaining = returnAtMs - host.nowMs();
        if (remaining <= 0) {
            host.confirm();
            return;
        }
        long seconds = (remaining + 999) / 1000;
        host.countdown((int) seconds, AUTO_RETURN_MS / 1000);
        host.later((int) (remaining - (seconds - 1) * 1000), this::resumeReturn);
    }
}
