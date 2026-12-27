package com.metaspine.mobile;

import android.app.Activity;
import android.media.MediaPlayer;
import android.os.Build;
import android.os.Bundle;
import android.os.Handler;
import android.os.Looper;
import android.os.SystemClock;
import android.util.Log;
import android.view.View;
import android.view.WindowInsetsController;
import android.view.WindowManager;
import com.metaspine.mobile.CalibrationPage.Step;
import dev.slimevr.VRServer;
import dev.slimevr.android.SlimeVrForegroundService;
import dev.slimevr.android.SlimeVrRuntimeManager;
import dev.slimevr.tracking.trackers.Tracker;
import dev.slimevr.tracking.trackers.TrackerPosition;
import dev.slimevr.tracking.trackers.TrackerStatus;
import dev.slimevr.tracking.trackers.udp.UDPDevice;
import io.github.axisangles.ktmath.Quaternion;

abstract class GuidedCalibrationActivity extends Activity implements CalibrationTiming.Host {
    private static final String TAG = "GuidedCalibration";
    private static final TrackerPosition[] ROLES = {TrackerPosition.LEFT_HAND, TrackerPosition.RIGHT_HAND,
        TrackerPosition.LEFT_LOWER_LEG, TrackerPosition.RIGHT_LOWER_LEG, TrackerPosition.WAIST};

    private enum State { WAIT, GUIDE, PAUSED, SAMPLING, REST, RETURNING, RETRY, PREVIEW, CHECKING, ERROR }
    private final Handler timer = new Handler(Looper.getMainLooper());
    private final Handler monitor = new Handler(Looper.getMainLooper());
    private final CalibrationTiming timing = new CalibrationTiming(this);
    private final Tracker[] devices = new Tracker[ROLES.length];
    private final long[] epochs = new long[ROLES.length];
    private double[][] firstPose;
    private SupineReturnCheck returnCheck;
    private State state = State.WAIT;
    private volatile int generation;
    private long opened;
    private int index;
    private boolean active, confirmed, closed, autoReturn, watching;
    private CalibrationPage page;
    private MediaPlayer player;
    private Step[] steps;

    abstract String automaticAction();
    abstract String mode();
    abstract String completionVoice();
    abstract Step[] instructions();
    abstract void begin(VRServer server, int height);
    abstract void capture(VRServer server, int step);
    abstract boolean valid(VRServer server);
    abstract void report(boolean success);
    boolean requiresReturnCheck() { return false; }
    boolean ownsAttempt() { return true; }
    void abandon() {}

    @Override protected void onCreate(Bundle saved) {
        super.onCreate(saved);
        if (!ownsAttempt()) { finish(); return; }
        steps = instructions();
        getWindow().addFlags(WindowManager.LayoutParams.FLAG_KEEP_SCREEN_ON);
        page = new CalibrationPage(this, mode() + "校准", v -> finish(), v -> primaryAction(),
            v -> restart(), v -> replayGuide());
        NativePageMetrics.fitSystemBars(getWindow(), page);
        if (Build.VERSION.SDK_INT < 30) {
            getWindow().setStatusBarColor(0xfffafcff);
            getWindow().getDecorView().setSystemUiVisibility(View.SYSTEM_UI_FLAG_LIGHT_STATUS_BAR);
        }
        setContentView(page);
        if (Build.VERSION.SDK_INT >= 30) {
            int light = WindowInsetsController.APPEARANCE_LIGHT_STATUS_BARS
                | WindowInsetsController.APPEARANCE_LIGHT_NAVIGATION_BARS;
            getWindow().getInsetsController().setSystemBarsAppearance(light, light);
        }
        restart();
    }

    private void restart() {
        stopAll();
        abandon();
        watching = false;
        firstPose = null;
        returnCheck = null;
        autoReturn = getIntent().getBooleanExtra("autoReturn", true);
        index = 0;
        state = State.WAIT;
        opened = SystemClock.elapsedRealtime();
        page.showNotice(null);
        try {
            SlimeVrForegroundService.Companion.start(this);
            if (active) poll();
        } catch (RuntimeException e) { fail("追踪服务启动失败，请返回后重试。", e); }
    }

    @Override protected void onResume() {
        super.onResume();
        active = true;
        opened = SystemClock.elapsedRealtime();
        if (state == State.RETRY) { restart(); return; }
        if (state == State.RETURNING) startReturnCheck();
        poll();
        if (state == State.PREVIEW && autoReturn) timing.resumeReturn();
    }

    @Override protected void onPause() {
        active = false;
        stopAll();
        if (!closed) {
            if (state == State.GUIDE) pauseGuide();
            else if (state == State.PREVIEW || state == State.CHECKING) {
                state = State.PREVIEW;
                page.checking(false);
            } else if (state == State.SAMPLING || state == State.REST)
                fail("校准已中断，请重新校准。", null);
        }
        super.onPause();
    }

    @Override public void finish() {
        if (!closed && steps != null) {
            closed = true;
            stopAll();
            if (!confirmed) abandon();
            report(confirmed);
        }
        super.finish();
    }

    private void stopAll() {
        generation++;
        monitor.removeCallbacksAndMessages(null);
        stopTiming();
    }

    @Override protected void onDestroy() {
        stopAll();
        if (!closed && steps != null) abandon();
        super.onDestroy();
    }

    private void stopTiming() {
        timer.removeCallbacksAndMessages(null);
        if (player != null) { player.release(); player = null; }
    }

    @Override public void speak(String clip, Runnable done) {
        if (player != null) { player.release(); player = null; }
        try {
            int id = getResources().getIdentifier(clip, "raw", getPackageName());
            player = id == 0 ? null : MediaPlayer.create(this, id);
            if (player == null) throw new IllegalStateException(clip);
            player.setOnCompletionListener(p -> {
                if (p != player) return;
                player = null;
                p.release();
                if (done != null) done.run();
            });
            player.setOnErrorListener((p, what, extra) -> {
                if (p == player) onVoiceError(null);
                return true;
            });
            player.start();
        } catch (RuntimeException e) {
            onVoiceError(e);
        }
    }

    private void onVoiceError(RuntimeException error) {
        if (state == State.RETRY) { restart(); return; }
        // Both timed pages still show instructions and keep their timer if audio is unavailable.
        if (state == State.RETURNING || (state == State.PREVIEW && autoReturn)) {
            Log.w(TAG, "校准倒计时语音播放失败", error);
        } else if (state != State.ERROR) {
            fail("语音播放失败，请重新校准。", error);
        }
    }

    @Override public long nowMs() { return SystemClock.elapsedRealtime(); }

    @Override public void later(int ms, Runnable action) {
        if (active && !closed && state != State.ERROR) timer.postDelayed(action, ms);
    }

    @Override public void hint(String text) { page.hint(text); }
    @Override public void countdown(int seconds, int total) { page.countdown(seconds, total); }

    // Check the actual assignments on the tracking thread before each reset and on return.
    private int checkDevices(VRServer server, boolean initial) {
        if (server.getPauseTracking()) return 0;
        int count = 0;
        for (int i = 0; i < ROLES.length; i++) {
            Tracker found = null;
            for (Tracker t : server.getAllTrackers()) {
                if (t.isInternal() || !t.isImu() || t.getTrackerPosition() != ROLES[i]
                        || t.getStatus() != TrackerStatus.OK || !t.getHasRotation()
                        || !t.getAllowReset() || !t.getAllowMounting()) continue;
                if (found != null) throw new IllegalStateException("同一部位绑定了多个传感器，请重新匹配。");
                found = t;
            }
            if (found == null) continue;
            if (initial) {
                devices[i] = found;
                epochs[i] = found.getSupineBindingEpoch$slimevr_core();
            } else if (devices[i] != found || epochs[i] != found.getSupineBindingEpoch$slimevr_core())
                throw new IllegalStateException("传感器绑定已变化，请重新校准。");
            count++;
        }
        return count;
    }

    private void poll() {
        if (!active || closed || isFinishing() || state == State.ERROR) return;
        if (!SlimeVrRuntimeManager.INSTANCE.isServerReady()) {
            if (state != State.WAIT || SystemClock.elapsedRealtime() - opened > 20000)
                fail("追踪服务未就绪，请重试。", null);
            else monitor.postDelayed(this::poll, 250);
            return;
        }
        final boolean initial = state == State.WAIT;
        final SupineReturnCheck check = state == State.RETURNING ? returnCheck : null;
        final boolean preview = state == State.PREVIEW || check != null;
        final int height = getIntent().getIntExtra("height", 0);
        onServer(server -> {
            int count = checkDevices(server, initial);
            if (initial && count == ROLES.length) begin(server, height);
            if (preview && !valid(server)) throw new IllegalStateException("校准已失效，请重新校准。");
            String mismatch = check != null && count == ROLES.length ? sampleReturn(check, false) : null;
            return () -> {
                if (count != ROLES.length) {
                    if (!initial) { fail("传感器连接中断，请连接后重新校准。", null); return; }
                    hint("已就绪 " + count + " / 5，等待传感器连接");
                    if (!watching && SystemClock.elapsedRealtime() - opened > 1500) {
                        watching = true;
                        speak("calibration_wait", null);
                    }
                } else if (initial) showStep();
                else if (check != null && state == State.RETURNING)
                    hint(mismatch == null ? "姿势匹配，请保持不动" : mismatch);
                monitor.postDelayed(this::poll, state == State.RETURNING ? 32 : 250);
            };
        });
    }

    private interface ServerAction { Runnable run(VRServer server); }

    private void onServer(ServerAction action) {
        final int token = generation;
        try {
            VRServer server = VRServer.Companion.getInstance();
            server.queueTask(() -> {
                if (token != generation) return;
                try {
                    Runnable result = action.run(server);
                    monitor.post(() -> { if (token == generation) result.run(); });
                } catch (RuntimeException e) {
                    monitor.post(() -> {
                        if (token == generation)
                            fail(e instanceof IllegalStateException && e.getMessage() != null
                                ? e.getMessage() : "校准失败，请检查传感器后重试。", e);
                    });
                }
            });
        } catch (RuntimeException e) { fail("追踪服务连接失败，请重试。", e); }
    }

    private void showStep() {
        stopTiming();
        if (index == steps.length && requiresReturnCheck() && returnCheck == null) {
            startReturnCheck();
        } else if (index == steps.length) {
            state = State.PREVIEW;
            page.showPreview(mode(), automaticAction(), autoReturn);
            timing.preview(completionVoice(), autoReturn);
        } else {
            state = State.GUIDE;
            page.showGuide(steps[index], index, steps.length);
            timing.guide(steps[index].voice);
        }
    }

    private void startReturnCheck() {
        state = State.RETURNING;
        try {
            returnCheck = new SupineReturnCheck(firstPose);
        } catch (IllegalStateException e) {
            fail(e.getMessage(), e);
            return;
        }
        page.showReturnCheck();
        timing.preview("supine_return", true);
    }

    // Read each IMU independently on the VR thread. Stationary IMUs can send identical rotations.
    private String sampleReturn(SupineReturnCheck check, boolean finalCheck) {
        long now = nowMs();
        for (int i = 0; i < devices.length; i++) {
            Object device = devices[i].getDevice();
            long packet = device instanceof UDPDevice ? ((UDPDevice) device).lastPacket : now;
            check.add(i, now, packet, rawRotation(devices[i]));
        }
        return check.mismatch(now, finalCheck);
    }

    private static double[] rawRotation(Tracker tracker) {
        Quaternion q = tracker.getRawRotation();
        return new double[]{q.getW(), q.getX(), q.getY(), q.getZ()};
    }

    private double[][] rawPose() {
        double[][] pose = new double[devices.length][];
        for (int i = 0; i < devices.length; i++) pose[i] = rawRotation(devices[i]);
        return pose;
    }

    @Override public void sample() {
        if (state != State.GUIDE) return;
        state = State.SAMPLING;
        page.guideControls(false, false);
        hint("正在采集，请保持不动");
        final int step = index;
        onServer(server -> {
            requireConnected(server);
            capture(server, step);
            double[][] reference = step == 0 && requiresReturnCheck() ? rawPose() : null;
            return () -> {
                if (step == 0) firstPose = reference;
                state = State.REST;
                timing.captured((autoReturn || requiresReturnCheck()) && step == steps.length - 1,
                    () -> { index++; showStep(); });
            };
        });
    }

    private void requireConnected(VRServer server) {
        if (checkDevices(server, false) != ROLES.length)
            throw new IllegalStateException("传感器连接中断，请连接后重新校准。");
    }

    @Override public void confirm() {
        final SupineReturnCheck check = state == State.RETURNING ? returnCheck : null;
        if (check == null && state != State.PREVIEW) return;
        stopTiming();
        // Pausing a pending return check must restart its full window, never expose the preview.
        if (check == null) state = State.CHECKING;
        page.checking(true);
        onServer(server -> {
            requireConnected(server);
            if (!valid(server)) throw new IllegalStateException("校准已失效，请重新校准。");
            String mismatch = check == null ? null : sampleReturn(check, true);
            return () -> {
                if (mismatch != null) {
                    stopAll();
                    abandon();
                    state = State.RETRY;
                    page.showRetry(mismatch);
                    speak("supine_retry", this::restart);
                } else if (check != null && !autoReturn) {
                    showStep(); // Between actions, still require explicit confirmation.
                } else {
                    confirmed = true;
                    finish();
                }
            };
        });
    }

    private void pauseGuide() {
        stopTiming();
        state = State.PAUSED;
        hint("继续后将重播本步提示");
        page.guideControls(false, true);
    }

    private void primaryAction() {
        if (state == State.GUIDE) pauseGuide();
        else if (state == State.PAUSED) showStep();
        else if (state == State.PREVIEW) confirm();
    }

    private void replayGuide() {
        if (state == State.GUIDE || (state == State.PREVIEW && !autoReturn)) showStep();
    }

    private void fail(String text, Exception error) {
        stopAll();
        abandon();
        if (error != null) Log.w(TAG, text, error);
        state = State.ERROR;
        page.showNotice(text);
        if (active) speak("calibration_failed", null);
    }
}
