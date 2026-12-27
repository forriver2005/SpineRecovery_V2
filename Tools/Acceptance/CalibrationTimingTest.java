package com.metaspine.mobile;

import java.io.File;
import java.util.ArrayList;
import java.util.List;
import javax.sound.sampled.AudioSystem;
import javax.sound.sampled.AudioInputStream;

/** Runs with javac/java outside Unity. Virtual clock uses the packaged WAV frame lengths. */
public final class CalibrationTimingTest implements CalibrationTiming.Host {
    private static final int RETURN_SECONDS = 10;
    private static final int RETURN_MS = RETURN_SECONDS * 1000;
    private final CalibrationTiming timing = new CalibrationTiming(this);
    private final List<String> speech = new ArrayList<>();
    private int now, samples, returns, lastDigit;
    private Runnable pending;

    private static int duration(String name) {
        File raw = new File("Assets/Plugins/Android/TrackerBindings.androidlib/res/raw", name + ".wav");
        try (AudioInputStream audio = AudioSystem.getAudioInputStream(raw)) {
            if (name.startsWith("supine_")) {
                check(audio.getFormat().getSampleRate() == 24000 && audio.getFormat().getChannels() == 1
                    && audio.getFormat().getSampleSizeInBits() == 16);
            }
            return Math.round(1000 * audio.getFrameLength() / audio.getFormat().getFrameRate());
        } catch (Exception e) { throw new AssertionError(name, e); }
    }

    private static void check(boolean passed) {
        if (!passed) throw new AssertionError("Unexpected calibration timing");
    }

    public void countdown(int seconds, int total) {
        check(total == RETURN_SECONDS);
        hints.add(Integer.toString(seconds));
    }
    public long nowMs() { return now; }

    public void speak(String clip, Runnable done) {
        speech.add(clip);
        int length = duration(clip);
        check(length > 100);
        if (done != null) {
            later(length, done);
        } else if (clip.equals("calibration_end") || clip.equals("supine_end") || clip.equals("supine_return")) {
            check(length < RETURN_MS);
        } else {
            check(length < 1000);
            if (!clip.endsWith("3")) check(now - lastDigit == 1000);
            lastDigit = now;
        }
    }

    public void later(int ms, Runnable next) {
        check(pending == null);
        pending = () -> { now += ms; next.run(); };
    }

    private final List<String> hints = new ArrayList<>();
    public void hint(String text) {
        hints.add(text);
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
        String verify = mode.equals("supine") ? "supine_return" : CalibrationTiming.END_VOICE;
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
            if (i < steps - 1) {
                timing.captured(false, () -> check(now - captured == 2000));
                drain();
            } else {
                speech.clear();
                hints.clear();
                timing.captured(true, () -> timing.preview(verify, true));
                for (int seconds = RETURN_SECONDS; seconds > 0; seconds--) {
                    check(returns == 0 && now - captured == (RETURN_SECONDS - seconds) * 1000);
                    check(hints.get(RETURN_SECONDS - seconds).equals(Integer.toString(seconds)));
                    tick();
                }
                check(returns == 1 && now - captured == RETURN_MS && pending == null);
                check(speech.equals(List.of(verify)) && hints.size() == RETURN_SECONDS);
            }
            System.out.println(name + " sampled at " + captured + " ms");
        }
        System.out.println(mode + " PASS, automatic return " + RETURN_MS + " ms after final capture");
        // Supine needs a fresh measurement after interruption. Standing resumes its original deadline.
        speech.clear();
        int start = now;
        timing.preview(verify, true);
        pending = null;
        now += 2350;
        if (mode.equals("supine")) timing.preview(verify, true);
        else timing.resumeReturn();
        drain();
        check(returns == 2);
        if (mode.equals("supine")) {
            check(now - start == RETURN_MS + 2350 && speech.equals(List.of(verify, verify)));
        } else check(now - start == RETURN_MS && speech.equals(List.of(verify)));
        timing.preview(verify, true);
        pending = null;
        now += RETURN_MS + 1000;
        timing.resumeReturn();
        check(returns == 3 && pending == null);
        // Between prescription items the preview still requires explicit confirmation.
        speech.clear();
        String completion = mode.equals("supine") ? "supine_end" : verify;
        timing.preview(completion, false);
        drain();
        check(returns == 3 && speech.equals(List.of(completion)));
        check(hints.get(hints.size() - 1).equals("请点击“确认完成”"));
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
        check(duration("supine_retry") > 0 && duration("supine_return") <= RETURN_MS - 1000);
    }
}
