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
import dev.slimevr.tracking.trackers.SupineCalibration;
import org.json.JSONException;
import org.json.JSONObject;

public final class SupineCalibrationActivity extends Activity {
    private static final String TAG = "SupineCalibrationUI";
    private static final int INK = 0xff1a1f2e, MUTED = 0xff6b758a, BLUE = 0xff38bdf8;
    private static final String A = "仰卧，面朝天花板。双腿伸直平行，双臂沿身体两侧伸直。双掌相对，掌心朝向身体，拇指朝向天花板。保持前臂和手腕伸直。";
    private static final String B = "继续仰卧，头和背靠在垫子上。双臂伸直指向天花板，双掌相对。屈膝，双脚平行踩在垫子上。保持不动，采集四肢姿势。";
    private static final String C = "慢慢完全坐起，上身保持直立。双手自然放在腿上，双脚踩垫。保持不动，这一步只采集腰部校准姿势。";
    private static final String VERIFY = "请慢慢躺回姿势 A。试着抬起一侧手臂再放下，然后屈伸一侧小腿，看看画面里的动作是否一致。";
    private static String owner = "", outcome = "";
    private final Handler ui = new Handler(Looper.getMainLooper());
    private String attempt, coreId = "", phase = "", lastVoice = "";
    private boolean confirmed, heightApplied;
    private long opened, captureAt;
    private long requestedAt;
    private TextView heading, guide, message;
    private Button primary, retry, viewMode;
    private SupinePoseView diagram;
    private MediaPlayer player;

    public static synchronized void open(Activity caller, String attemptId, int profileHeightCm) {
        owner = attemptId;
        outcome = "";
        caller.startActivity(new Intent(caller, SupineCalibrationActivity.class)
            .putExtra("attempt", attemptId).putExtra("height", profileHeightCm));
    }

    public static synchronized String consumeResult(String attemptId) {
        if (!owner.equals(attemptId)) return "cancelled";
        String value = outcome;
        if (!value.isEmpty()) { owner = ""; outcome = ""; }
        return value;
    }

    public static boolean isValid() {
        return SlimeVrRuntimeManager.INSTANCE.isServerReady() && SupineCalibration.isValid();
    }

    @Override protected void onCreate(Bundle saved) {
        super.onCreate(saved);
        attempt = getIntent().getStringExtra("attempt");
        if (attempt == null || !attempt.equals(owner)) { finish(); return; }
        if (saved != null) {
            coreId = saved.getString("core", "");
            heightApplied = saved.getBoolean("height");
        }
        getWindow().addFlags(WindowManager.LayoutParams.FLAG_KEEP_SCREEN_ON);
        getWindow().setStatusBarColor(0xfff9fbff);
        getWindow().getDecorView().setSystemUiVisibility(View.SYSTEM_UI_FLAG_LIGHT_STATUS_BAR);
        buildPage();
        try {
            SlimeVrForegroundService.Companion.start(this);
        } catch (RuntimeException e) {
            showFailure("追踪服务启动失败，请返回后重试。", e);
        }
        opened = SystemClock.elapsedRealtime();
    }

    @Override protected void onSaveInstanceState(Bundle out) {
        super.onSaveInstanceState(out);
        out.putString("core", coreId);
        out.putBoolean("height", heightApplied);
    }

    @Override protected void onResume() { super.onResume(); if (diagram != null) ui.post(poll); }
    @Override protected void onPause() {
        ui.removeCallbacks(poll);
        stopVoice();
        super.onPause();
    }
    @Override public void finish() {
        if (attempt != null) {
            synchronized (SupineCalibrationActivity.class) {
                if (owner.equals(attempt) && outcome.isEmpty())
                    outcome = confirmed ? "confirmed" : "cancelled";
            }
            if (!confirmed && !coreId.isEmpty()) SupineCalibration.cancel(coreId);
        }
        super.finish();
    }

    private final Runnable poll = new Runnable() {
        @Override public void run() {
            if (isFinishing()) return;
            try {
                if (SlimeVrRuntimeManager.INSTANCE.isServerReady()) {
                    if (coreId.isEmpty()) {
                        requestedAt = SystemClock.elapsedRealtime();
                        coreId = SupineCalibration.start();
                    }
                    String snapshot = SupineCalibration.status(coreId);
                    if (!snapshot.isEmpty()) render(new JSONObject(snapshot));
                    else if (SystemClock.elapsedRealtime() - requestedAt > 2500)
                        showFailure("本次校准已失效，请重新校准。", null);
                } else if (!coreId.isEmpty() || SystemClock.elapsedRealtime() - opened > 20000) {
                    showFailure("追踪服务未就绪，请返回后重试。", null);
                }
            } catch (RuntimeException | JSONException e) {
                showFailure("无法读取本次校准，请返回后重试。", e);
            }
            ui.postDelayed(this, 140);
        }
    };

    private void render(JSONObject state) {
        if (!coreId.equals(state.optString("id"))) return;
        String next = state.optString("phase");
        boolean atB = next.endsWith("_B"), atC = next.endsWith("_C"), preview = "APPLIED".equals(next);
        boolean sampling = next.startsWith("CAPTURE_");
        boolean selectable = next.startsWith("WAIT_");
        String error = state.optString("error", "");
        if ("null".equals(error)) error = "";
        if (preview && !state.optBoolean("valid")) {
            showFailure("设备状态已变更，请重新校准。", null);
            return;
        }
        if (!next.equals(phase)) {
            phase = next;
            Log.i(TAG, attempt + " " + coreId + " " + phase);
            if (sampling) {
                captureAt = SystemClock.elapsedRealtime() + state.optLong("remainingMs");
                stopVoice();
            }
        }
        if ("CANCELLED".equals(next) || "INVALID".equals(next)) {
            showFailure(error.isEmpty() ? "设备状态已变更，请重新校准。" : error, null);
            return;
        }
        if (!selectable && !sampling && !preview) return;
        heading.setText(preview ? "检查动作" : atC ? "第三步　坐直校准腰部" : atB ? "第二步　仰卧屈膝举臂" : "第一步　自然仰卧");
        guide.setText(preview ? VERIFY : atC ? C : atB ? B : A);
        diagram.pose(atC ? "C" : atB ? "B" : "A", preview);
        viewMode.setVisibility(preview ? View.VISIBLE : View.GONE);
        viewMode.setText(diagram.showsFullSkeleton() ? "查看五点方向" : "查看完整骨架");
        if (preview) {
            applyProfileHeight();
            diagram.readSkeleton();
        }
        String clip = preview ? "verify" : atC ? "c" : atB ? "b" : "a";
        if (!clip.equals(lastVoice)) { lastVoice = clip; playVoice(); }
        String hint = sampling ? "准备采集　" + Math.max(1, (captureAt - SystemClock.elapsedRealtime() + 999) / 1000)
            : preview ? diagram.showsFullSkeleton() ? "SlimeVR 骨架估计 · 蓝色为左侧，橙色为右侧。"
                : "腕部和小腿方向取自追踪器，蓝左橙右。中央深线为腰部方向，浅线连接未测关节。"
            : "摆好姿势后，点击下方的采集按钮。";
        if ("WAIT_A".equals(next) && error.contains("未连接")) error = "上次检测：" + error + "。连接后可重新采集。";
        message.setText(error.isEmpty() ? hint : error);
        message.setTextColor(error.isEmpty() ? MUTED : 0xffad2727);
        primary.setEnabled(selectable || preview);
        primary.setAlpha(primary.isEnabled() ? 1f : .55f);
        primary.setText(preview ? "确认完成" : sampling ? "准备采集" : atC ? "采集第三个姿势" : atB ? "采集第二个姿势" : "采集第一个姿势");
        retry.setVisibility(preview ? View.VISIBLE : View.GONE);
    }

    private void submit() {
        if ("APPLIED".equals(phase)) {
            try {
                JSONObject s = new JSONObject(SupineCalibration.status(coreId));
                if (!coreId.equals(s.optString("id")) || !"APPLIED".equals(s.optString("phase"))
                    || !s.optBoolean("valid") || !isValid()) return;
                confirmed = true;
                Log.i(TAG, attempt + " confirmed " + coreId);
                finish();
            } catch (JSONException e) { showFailure("校准结果读取失败，请重试。", e); }
        } else if (phase.startsWith("WAIT_")) {
            primary.setEnabled(false);
            SupineCalibration.capture(coreId, phase.substring("WAIT_".length()));
        }
    }

    private void restart() {
        if (!coreId.isEmpty()) SupineCalibration.cancel(coreId);
        coreId = "";
        phase = "";
        lastVoice = "";
        primary.setEnabled(false);
        retry.setVisibility(View.GONE);
        message.setText("正在连接追踪器…");
    }

    private void showFailure(String text, Exception error) {
        if (!"ERROR".equals(phase) && error != null) Log.w(TAG, text, error);
        phase = "ERROR";
        message.setText(text);
        message.setTextColor(0xffad2727);
        primary.setEnabled(false);
        retry.setVisibility(View.VISIBLE);
    }

    private void applyProfileHeight() {
        if (heightApplied) return;
        heightApplied = true;
        int cm = getIntent().getIntExtra("height", 0);
        if (cm < 120 || cm > 220) return;
        VRServer server = VRServer.Companion.getInstance();
        server.queueTask(() -> {
            server.configManager.getVrConfig().getSkeleton().setHmdHeight(cm * .00936f);
            server.configManager.getVrConfig().getSkeleton().setFloorHeight(0f);
            server.humanPoseManager.resetOffsets();
            server.humanPoseManager.saveConfig();
            server.configManager.saveConfig();
        });
    }

    private void playVoice() {
        stopVoice();
        int id = getResources().getIdentifier("supine_" + lastVoice, "raw", getPackageName());
        if (id != 0) {
            player = MediaPlayer.create(this, id);
            if (player != null) player.start();
        }
    }
    private void stopVoice() { if (player != null) { player.release(); player = null; } }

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
        TextView title = label("卧姿校准", 18, 0xff4a86d9, true);
        title.setGravity(Gravity.CENTER);
        header.addView(title, new LinearLayout.LayoutParams(0, -1, 1));
        header.addView(new View(this), dp(72), 1);
        ScrollView scroll = new ScrollView(this);
        page.addView(scroll, new LinearLayout.LayoutParams(-1, 0, 1));
        LinearLayout body = column();
        body.setPadding(dp(20), dp(22), dp(20), dp(12));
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
        card.addView(diagram, -1, dp(210));
        message = label("正在等待五台追踪器…", 15, MUTED, false);
        card.addView(message);
        LinearLayout options = new LinearLayout(this);
        LinearLayout.LayoutParams optionRow = new LinearLayout.LayoutParams(-1, dp(45));
        optionRow.topMargin = dp(8);
        body.addView(options, optionRow);
        options.addView(button("重听语音", false, v -> playVoice()), new LinearLayout.LayoutParams(0, -1, 1));
        viewMode = button("查看完整骨架", false, v -> diagram.switchView());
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
        primary = button("等待连接", true, v -> submit());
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
