package com.metaspine.mobile;

import java.io.File;
import java.util.ArrayList;
import java.util.List;
import javax.sound.sampled.AudioSystem;
import javax.sound.sampled.AudioInputStream;

/** Runs with javac/java outside Unity. Virtual clock uses the packaged WAV frame lengths. */
public final class CalibrationTimingTest implements CalibrationTiming.Host {
    private final CalibrationTiming timing = new CalibrationTiming(this);
    private final List<String> speech = new ArrayList<>();
    private int now, samples, returns, lastDigit;
    private Runnable pending;

    private static int duration(String name) {
        File raw = new File("Assets/Plugins/Android/TrackerBindings.androidlib/res/raw", name + ".wav");
        try (AudioInputStream audio = AudioSystem.getAudioInputStream(raw)) {
            return Math.round(1000 * audio.getFrameLength() / audio.getFormat().getFrameRate());
        } catch (Exception e) { throw new AssertionError(name, e); }
    }

    private static void check(boolean passed) {
        if (!passed) throw new AssertionError("Unexpected calibration timing");
    }

    public void speak(String clip, Runnable done) {
        speech.add(clip);
        int length = duration(clip);
        check(length > 100);
        if (done == null) {
            check(length < 1000);
            if (!clip.endsWith("3")) check(now - lastDigit == 1000);
            lastDigit = now;
        } else later(length, done);
    }

    public void later(int ms, Runnable next) {
        check(pending == null);
        pending = () -> { now += ms; next.run(); };
    }

    private int returnHints;
    public void hint(String text) {
        if (text.endsWith("秒后自动返回")) {
            check(text.equals("检查动作　" + (10 - returnHints) + " 秒后自动返回"));
            returnHints++;
        }
    }
    public void sample() { check(now - lastDigit == 1000); samples++; }
    public void confirm() { returns++; }

    private void tick() {
        Runnable task = pending;
        pending = null;
        task.run();
    }

    private void drain() { while (pending != null) tick(); }

    private void run(String mode, int steps) {
        for (int i = 0; i < steps; i++) {
            int start = now;
            speech.clear();
            String name = mode + "_" + (char)('a' + i);
            timing.guide(name);
            tick(); // Prompt playback completed.
            check(now == start + duration(name) && speech.equals(List.of(name)));
            int promptEnd = now;
            tick();
            check(now - promptEnd == 1000 && speech.equals(List.of(name, "calibration_3")));
            check(samples == i);
            drain();
            check(speech.equals(List.of(name, "calibration_3", "calibration_2", "calibration_1")));
            check(samples == i + 1);
            check(now - promptEnd == 4000);
            int captured = now;
            timing.captured(() -> check(now - captured == 2000));
            drain();
            System.out.println(name + " sampled at " + captured + " ms");
        }
        int start = now;
        String verify = mode + "_verify";
        timing.preview(verify, true);
        drain();
        check(returns == 1 && returnHints == 10);
        check(now - start == duration(verify) + duration("calibration_return") + 10000);
        System.out.println(mode + " PASS, automatic return at " + now + " ms");
        timing.preview(verify, false);
        drain();
        check(returns == 1 && returnHints == 10);
        for (int ticks : new int[]{1, 3}) { // Pause during silence or after the second digit.
            timing.guide(mode + "_a");
            for (int i = 0; i < ticks; i++) tick();
            pending = null; // Host removes the timer when paused.
            drain();
            check(samples == steps);
        }
    }

    public static void main(String[] args) {
        new CalibrationTimingTest().run("supine", 3);
        new CalibrationTimingTest().run("standing", 2);
        check(duration("calibration_wait") > 0 && duration("calibration_failed") > 0);
    }
}
