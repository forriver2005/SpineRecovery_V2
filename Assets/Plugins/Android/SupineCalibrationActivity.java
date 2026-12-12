package com.metaspine.mobile;

import android.app.Activity;
import android.content.Intent;
import dev.slimevr.VRServer;
import dev.slimevr.android.SlimeVrRuntimeManager;
import dev.slimevr.tracking.trackers.SupineCalibration;
import dev.slimevr.tracking.trackers.SupineCalibrationSession;
import java.util.UUID;

public final class SupineCalibrationActivity extends GuidedCalibrationActivity {
    private static final String A = "仰卧，面朝天花板。双腿伸直平行，双臂放松沿身体两侧伸直。双掌相对，掌心朝向身体，拇指朝向天花板。保持前臂和手腕伸直。";
    private static final String B = "继续仰卧腰部不动，头和背靠在垫子上。双臂伸直指向天花板，双掌相对。屈膝，双脚平行踩在垫子上。保持不动，采集四肢姿势。";
    private static final String C = "慢慢完全坐起，上身保持直立。双手自然放在腿上，双脚放松即可。";
    private static final String VERIFY = "请慢慢躺回姿势 A。试着抬起一侧手臂再放下，然后屈伸一侧小腿，看看画面里的动作是否一致。";
    private static String owner = "", outcome = "";
    private volatile String coreId = "";

    @Override boolean ownsAttempt() {
        return owner.equals(getIntent().getStringExtra("attempt"));
    }

    public static synchronized void open(Activity caller, String attemptId, int profileHeightCm, boolean autoReturn) {
        owner = attemptId;
        outcome = "";
        caller.startActivity(new Intent(caller, SupineCalibrationActivity.class)
            .putExtra("attempt", attemptId).putExtra("height", profileHeightCm).putExtra("autoReturn", autoReturn));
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

    @Override String modeTitle() { return "卧姿校准"; }

    @Override Step[] instructions() {
        return new Step[] {
            new Step("第一步　自然仰卧", A, "A", "supine_a", 3),
            new Step("第二步　仰卧屈膝举臂", B, "B", "supine_b", 6),
            new Step("第三步　坐直校准腰部", C, "C", "supine_c", 3),
            new Step("检查动作", VERIFY, "A", "supine_verify", 0)
        };
    }

    @Override void begin(VRServer server, int height) {
        coreId = UUID.randomUUID().toString();
        server.getSupineSession$slimevr_core().start(coreId);
    }

    @Override void capture(VRServer server, int step) {
        SupineCalibrationSession session = server.getSupineSession$slimevr_core();
        String id = coreId;
        // The spoken countdown has already elapsed. Use the same session on its owner thread.
        session.capture(id, new String[]{"A", "B", "C"}[step], 0L);
        String expected = new String[]{"WAIT_B", "WAIT_C", "APPLIED"}[step];
        if (!expected.equals(session.getPhase()) || session.snapshot(id).isEmpty()
                || (step == 2 && !session.getValid())) {
            String error = session.getError();
            throw new IllegalStateException(error == null || error.isEmpty() ? "姿势采集失败，请重试。" : error);
        }
        if (step == 2) {
            int cm = getIntent().getIntExtra("height", 0);
            if (cm < 120 || cm > 220) return;
            server.configManager.getVrConfig().getSkeleton().setHmdHeight(cm * .00936f);
            server.configManager.getVrConfig().getSkeleton().setFloorHeight(0f);
            server.humanPoseManager.resetOffsets();
            server.humanPoseManager.saveConfig();
            server.configManager.saveConfig();
        }
    }

    @Override boolean valid(VRServer server) {
        SupineCalibrationSession session = server.getSupineSession$slimevr_core();
        return session.getValid() && "APPLIED".equals(session.getPhase()) && !session.snapshot(coreId).isEmpty();
    }

    @Override void abandon() {
        if (!coreId.isEmpty()) SupineCalibration.cancel(coreId);
        coreId = "";
    }

    @Override void report(boolean success) {
        String result = success ? "confirmed" : "cancelled";
        synchronized (SupineCalibrationActivity.class) {
            if (owner.equals(getIntent().getStringExtra("attempt")) && outcome.isEmpty()) outcome = result;
        }
    }
}
