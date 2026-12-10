package com.metaspine.mobile;

import android.app.Activity;
import android.content.Intent;
import android.os.Bundle;
import android.util.Log;
import android.view.Gravity;
import android.view.WindowManager;
import android.widget.TextView;
import android.widget.Toast;
import dev.slimevr.VRServer;
import dev.slimevr.android.EmbeddedSlimeVrActivity;
import dev.slimevr.android.SlimeVrForegroundService;
import dev.slimevr.android.SlimeVrRuntimeManager;
import java.util.concurrent.TimeUnit;

/** Apply body proportions before calibration; the bundled preview must not reset them afterwards. */
public final class StandingCalibrationActivity extends Activity {
    private boolean launched;
    private volatile boolean closed;

    public static void open(Activity caller, int heightCm) {
        caller.startActivity(new Intent(caller, StandingCalibrationActivity.class).putExtra("height", heightCm));
    }

    @Override protected void onCreate(Bundle saved) {
        super.onCreate(saved);
        getWindow().addFlags(WindowManager.LayoutParams.FLAG_KEEP_SCREEN_ON);
        TextView progress = new TextView(this);
        progress.setText("正在打开站姿校准…");
        progress.setGravity(Gravity.CENTER);
        setContentView(progress);
        launched = saved != null && saved.getBoolean("launched");
        if (launched) return;
        try {
            SlimeVrForegroundService.Companion.start(this);
            new Thread(this::prepare, "Standing calibration preparation").start();
        } catch (RuntimeException error) { fail(error); }
    }

    private void prepare() {
        try {
            SlimeVrRuntimeManager runtime = SlimeVrRuntimeManager.INSTANCE;
            if (!runtime.awaitState(SlimeVrRuntimeManager.State.RUNNING, 20, TimeUnit.SECONDS)
                || !runtime.isServerReady() || !runtime.isRpcReady())
                throw new IllegalStateException("SlimeVR runtime is not ready");
            VRServer server = VRServer.Companion.getInstance();
            server.queueTask(() -> {
                if (closed) return;
                try {
                    prepareProfile(server, getIntent().getIntExtra("height", 0));
                    runOnUiThread(() -> {
                        if (closed || isFinishing() || isDestroyed()) return;
                        // No profileHeightCm query: the bundled preview sends SkeletonResetAllRequest for it.
                        Intent intent = new Intent(this, EmbeddedSlimeVrActivity.class)
                            .putExtra("dev.slimevr.android.extra.INITIAL_ROUTE", "/quick-calibration")
                            .putExtra("dev.slimevr.android.extra.ALLOW_DIRECT_ROUTE", true);
                        try {
                            startActivityForResult(intent, 1);
                            launched = true;
                        } catch (RuntimeException error) { fail(error); }
                    });
                } catch (RuntimeException error) { fail(error); }
            });
        } catch (RuntimeException error) { fail(error); }
    }

    static void prepareProfile(VRServer server, int heightCm) {
        if (heightCm < 120 || heightCm > 220) return;
        server.configManager.getVrConfig().getSkeleton().setHmdHeight(heightCm * .00936f);
        server.configManager.getVrConfig().getSkeleton().setFloorHeight(0f);
        server.humanPoseManager.resetOffsets();
        server.humanPoseManager.saveConfig();
        server.configManager.saveConfig();
        server.getTrackingChecklistManager().setResetMountingCompleted(false);
        server.getTrackingChecklistManager().setFeetResetMountingCompleted(false);
    }

    private void fail(Throwable error) {
        Log.e("StandingCalibration", "Unable to open standing calibration", error);
        runOnUiThread(() -> {
            if (closed || isFinishing()) return;
            Toast.makeText(this, "追踪服务未就绪，请返回后重试。", Toast.LENGTH_LONG).show();
            finish();
        });
    }

    @Override protected void onActivityResult(int request, int result, Intent data) {
        super.onActivityResult(request, result, data);
        if (request == 1) finish();
    }

    @Override protected void onSaveInstanceState(Bundle saved) {
        saved.putBoolean("launched", launched);
        super.onSaveInstanceState(saved);
    }

    @Override protected void onDestroy() { closed = true; super.onDestroy(); }
}
