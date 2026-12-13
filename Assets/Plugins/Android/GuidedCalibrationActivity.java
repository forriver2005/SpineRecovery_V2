package com.metaspine.mobile;

import android.app.Activity;
import android.content.Intent;
import android.content.res.ColorStateList;
import android.graphics.Typeface;
import android.graphics.drawable.GradientDrawable;
import android.graphics.drawable.RippleDrawable;
import android.media.MediaPlayer;
import android.os.Bundle;
import android.os.Handler;
import android.os.Looper;
import android.os.SystemClock;
import android.util.Log;
import android.view.Gravity;
import android.view.View;
import android.view.WindowManager;
import android.widget.Button;
import android.widget.LinearLayout;
import android.widget.ScrollView;
import android.widget.TextView;
import dev.slimevr.VRServer;
import dev.slimevr.android.SlimeVrForegroundService;
import dev.slimevr.android.SlimeVrRuntimeManager;
import dev.slimevr.tracking.trackers.Tracker;
import dev.slimevr.tracking.trackers.TrackerPosition;
import dev.slimevr.tracking.trackers.TrackerStatus;

abstract class GuidedCalibrationActivity extends Activity implements CalibrationTiming.Host {
    private static final String TAG = "GuidedCalibration";
    private static final int INK = 0xff1a1f2e, MUTED = 0xff6b758a, BLUE = 0xff2875cf;
    private static final TrackerPosition[] ROLES = {TrackerPosition.LEFT_HAND, TrackerPosition.RIGHT_HAND,
        TrackerPosition.LEFT_LOWER_LEG, TrackerPosition.RIGHT_LOWER_LEG, TrackerPosition.WAIST};

    static final class Step {
        final String title, guide, pose, voice;
        Step(String title, String guide, String pose, String voice) {
            this.title = title;
            this.guide = guide;
            this.pose = pose;
            this.voice = voice;
        }
    }

    private enum State { WAIT, GUIDE, PAUSED, SAMPLING, REST, PREVIEW, CHECKING, ERROR }
    private final Handler timer = new Handler(Looper.getMainLooper());
    private final Handler monitor = new Handler(Looper.getMainLooper());
    private final CalibrationTiming timing = new CalibrationTiming(this);
    private final Tracker[] devices = new Tracker[ROLES.length];
    private final long[] epochs = new long[ROLES.length];
    private State state = State.WAIT;
    private volatile int generation;
    private long opened;
    private int index;
    private boolean active, confirmed, closed, autoReturn, watching;
    private TextView heading, guide, message;
    private Button primary, retry, viewMode, replay;
    private SupinePoseView diagram;
    private MediaPlayer player;
    private Step[] steps;

    abstract String modeTitle();
    abstract Step[] instructions(); // Last entry is the live preview.
    abstract void begin(VRServer server, int height);
    abstract void capture(VRServer server, int step);
    abstract boolean valid(VRServer server);
    abstract void report(boolean success);
    boolean ownsAttempt() { return true; }
    void abandon() {}

    @Override protected void onCreate(Bundle saved) {
        super.onCreate(saved);
        if (!ownsAttempt()) { finish(); return; }
        steps = instructions();
        getWindow().addFlags(WindowManager.LayoutParams.FLAG_KEEP_SCREEN_ON);
        getWindow().setStatusBarColor(0xfff9fbff);
        getWindow().getDecorView().setSystemUiVisibility(View.SYSTEM_UI_FLAG_LIGHT_STATUS_BAR);
        buildPage();
        restart();
    }

    private void restart() {
        stopAll();
        abandon();
        watching = false;
        autoReturn = getIntent().getBooleanExtra("autoReturn", true);
        index = 0;
        state = State.WAIT;
        opened = SystemClock.elapsedRealtime();
        heading.setText("正在连接追踪器…");
        guide.setText("五个传感器全部在线后，将自动播放动作提示。");
        diagram.pose(steps[0].pose, false);
        hint("正在检查连接");
        controls();
        try {
            SlimeVrForegroundService.Companion.start(this);
            if (active) poll();
        } catch (RuntimeException e) { fail("追踪服务启动失败，请返回后重试。", e); }
    }

    @Override protected void onResume() {
        super.onResume();
        active = true;
        opened = SystemClock.elapsedRealtime();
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
                if (!autoReturn) hint("检查动作后，请确认完成");
                controls();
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
        // A missing completion prompt must not invalidate a successful capture or cancel its timer.
        if (state == State.PREVIEW && autoReturn) {
            Log.w(TAG, "校准结束语音播放失败", error);
        } else if (state != State.ERROR) {
            fail("语音播放失败，请重新校准。", error);
        }
    }

    @Override public long nowMs() { return SystemClock.elapsedRealtime(); }

    @Override public void later(int ms, Runnable action) {
        if (active && !closed && state != State.ERROR) timer.postDelayed(action, ms);
    }

    @Override public void hint(String text) {
        message.setTextColor(INK);
        message.setText(text);
    }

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
        final boolean preview = state == State.PREVIEW;
        final int height = getIntent().getIntExtra("height", 0);
        onServer(server -> {
            int count = checkDevices(server, initial);
            if (initial && count == ROLES.length) begin(server, height);
            if (preview && !valid(server)) throw new IllegalStateException("校准已失效，请重新校准。");
            return () -> {
                if (count != ROLES.length) {
                    if (!initial) { fail("传感器连接中断，请连接后重新校准。", null); return; }
                    hint("已就绪 " + count + " / 5，等待传感器连接");
                    if (!watching && SystemClock.elapsedRealtime() - opened > 1500) {
                        watching = true;
                        speak("calibration_wait", null);
                    }
                } else if (initial) showStep();
                else if (state == State.PREVIEW) diagram.readSkeleton();
                monitor.postDelayed(this::poll, state == State.PREVIEW ? 80 : 250);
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
        Step step = steps[index];
        boolean preview = index == steps.length - 1;
        state = preview ? State.PREVIEW : State.GUIDE;
        heading.setText(preview && autoReturn ? "校准完成" : step.title);
        guide.setText(preview && autoReturn ? "蓝色为左侧，橙色为右侧" : step.guide);
        diagram.pose(step.pose, preview);
        controls();
        if (preview) timing.preview(step.voice, autoReturn);
        else timing.guide(step.voice);
    }

    @Override public void sample() {
        if (state != State.GUIDE) return;
        state = State.SAMPLING;
        controls();
        hint("正在采集，请保持不动");
        final int step = index;
        onServer(server -> {
            requireConnected(server);
            capture(server, step);
            return () -> {
                state = State.REST;
                timing.captured(autoReturn && step == steps.length - 2, () -> { index++; showStep(); });
            };
        });
    }

    private void requireConnected(VRServer server) {
        if (checkDevices(server, false) != ROLES.length)
            throw new IllegalStateException("传感器连接中断，请连接后重新校准。");
    }

    @Override public void confirm() {
        if (state != State.PREVIEW) return;
        stopTiming();
        state = State.CHECKING;
        controls();
        onServer(server -> {
            requireConnected(server);
            if (!valid(server)) throw new IllegalStateException("校准已失效，请重新校准。");
            return () -> { confirmed = true; finish(); };
        });
    }

    private void pauseGuide() {
        stopTiming();
        state = State.PAUSED;
        hint("已暂停，继续后将重播本步提示");
        controls();
    }

    private void primaryAction() {
        if (state == State.GUIDE) pauseGuide();
        else if (state == State.PAUSED) showStep();
        else if (state == State.PREVIEW) confirm();
    }

    private void replayGuide() {
        if (state == State.GUIDE || (state == State.PREVIEW && !autoReturn)) showStep();
    }

    private void controls() {
        boolean preview = state == State.PREVIEW;
        boolean guiding = state == State.GUIDE;
        primary.setEnabled(preview || guiding || state == State.PAUSED);
        primary.setVisibility(state == State.ERROR ? View.GONE : View.VISIBLE);
        primary.setAlpha(primary.isEnabled() ? 1f : .55f);
        primary.setText(preview ? (autoReturn ? "立即返回首页" : "确认完成") : guiding ? "暂停校准" : state == State.PAUSED ? "继续校准"
            : state == State.WAIT ? "等待连接" : state == State.CHECKING ? "正在确认" : "自动采集中");
        retry.setVisibility(preview || state == State.ERROR ? View.VISIBLE : View.GONE);
        replay.setVisibility((preview && !autoReturn) || guiding ? View.VISIBLE : View.GONE);
        viewMode.setVisibility(preview ? View.VISIBLE : View.GONE);
        updateViewMode();
    }

    private void updateViewMode() {
        viewMode.setText(diagram.showsFullSkeleton() ? "查看五点方向" : "查看完整骨架");
    }

    private void fail(String text, Exception error) {
        stopAll();
        if (error != null) Log.w(TAG, text, error);
        state = State.ERROR;
        heading.setText("校准未完成");
        guide.setText(text);
        hint("请重新校准");
        message.setTextColor(0xffad2727);
        controls();
        if (active) speak("calibration_failed", null);
    }

    private void buildPage() {
        LinearLayout page = column();
        page.setBackgroundColor(0xfff5f8ff);
        setContentView(page);
        LinearLayout header = new LinearLayout(this);
        header.setGravity(Gravity.CENTER_VERTICAL);
        header.setBackgroundColor(0xfff9fbff);
        page.addView(header, -1, dp(56));
        Button back = button("返回", false, v -> finish());
        header.addView(back, dp(72), dp(46));
        TextView title = label(modeTitle(), 18, 0xff4a86d9, true);
        title.setGravity(Gravity.CENTER);
        header.addView(title, new LinearLayout.LayoutParams(0, -1, 1));
        header.addView(new View(this), dp(72), 1);
        ScrollView scroll = new ScrollView(this);
        page.addView(scroll, new LinearLayout.LayoutParams(-1, 0, 1));
        LinearLayout body = column();
        body.setPadding(dp(20), dp(14), dp(20), dp(12));
        scroll.addView(body);
        heading = label("正在连接追踪器…", 24, 0xff4a86d9, true);
        body.addView(heading);
        LinearLayout card = column();
        card.setPadding(dp(16),dp(18),dp(16),dp(18));
        card.setBackground(shape(0xffffffff, 18));
        LinearLayout.LayoutParams cardParams = new LinearLayout.LayoutParams(-1, -2);
        cardParams.topMargin = dp(18);
        body.addView(card, cardParams);
        guide = label("", 17, INK, false);
        card.addView(guide);
        diagram = new SupinePoseView(this);
        card.addView(diagram, -1, dp(202));
        message = label("正在检查传感器…", 18, INK, true);
        card.addView(message);
        LinearLayout options = new LinearLayout(this);
        LinearLayout.LayoutParams optionRow = new LinearLayout.LayoutParams(-1, dp(45));
        optionRow.topMargin = dp(8);
        body.addView(options, optionRow);
        replay = button("重听语音", false, v -> replayGuide());
        options.addView(replay, new LinearLayout.LayoutParams(0, -1, 1));
        viewMode = button("查看完整骨架", false, v -> { diagram.switchView(); updateViewMode(); });
        LinearLayout.LayoutParams viewButton = new LinearLayout.LayoutParams(0, -1, 1);
        viewButton.leftMargin = dp(8);
        options.addView(viewMode, viewButton);
        viewMode.setVisibility(View.GONE);
        LinearLayout footer = column();
        footer.setPadding(dp(20), dp(8), dp(20), dp(16));
        page.addView(footer);
        retry = button("重新校准", false, v -> restart());
        footer.addView(retry, -1, dp(48));
        retry.setVisibility(View.GONE);
        primary = button("等待连接", true, v -> primaryAction());
        primary.setEnabled(false);
        LinearLayout.LayoutParams bp = new LinearLayout.LayoutParams(-1, dp(52));
        bp.topMargin = dp(8);
        footer.addView(primary, bp);
    }

    private LinearLayout column() { LinearLayout v = new LinearLayout(this); v.setOrientation(LinearLayout.VERTICAL); return v; }
    private int dp(int n) { return Math.round(getResources().getDisplayMetrics().density * n); }
    private GradientDrawable shape(int color, int radius) {
        GradientDrawable g = new GradientDrawable(); g.setColor(color); g.setCornerRadius(dp(radius)); return g;
    }
    private TextView label(String text, int size, int color, boolean bold) {
        TextView t = new TextView(this);
        t.setText(text); t.setTextColor(color); t.setTextSize(size);
        if (bold) t.setTypeface(Typeface.DEFAULT, Typeface.BOLD);
        return t;
    }
    private Button button(String text, boolean main, View.OnClickListener action) {
        Button b = new Button(this);
        b.setText(text); b.setTextSize(16); b.setTextColor(main ? 0xffffffff : 0xff4a86d9);
        b.setBackground(new RippleDrawable(ColorStateList.valueOf(0x303688dd),
            shape(main ? BLUE : 0xffe7f0fc, 30), null));
        b.setElevation(0); b.setStateListAnimator(null);
        b.setMinHeight(0); b.setMinimumHeight(0); b.setPadding(0, 0, 0, 0);
        b.setOnClickListener(action);
        return b;
    }
}
