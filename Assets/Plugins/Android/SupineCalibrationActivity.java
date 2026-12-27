package com.metaspine.mobile;

import android.app.Activity;
import android.content.Intent;
import com.metaspine.mobile.CalibrationPage.Step;
import com.metaspine.unity.trackerbindings.R.drawable;
import dev.slimevr.VRServer;
import dev.slimevr.android.SlimeVrRuntimeManager;
import dev.slimevr.tracking.trackers.SupineCalibration;
import dev.slimevr.tracking.trackers.SupineCalibrationSession;
import java.util.Collections;
import java.util.UUID;

public final class SupineCalibrationActivity extends GuidedCalibrationActivity {
    private static String owner = "", outcome = "";
    private static volatile String confirmedId = "";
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
        String id = confirmedId;
        return !id.isEmpty() && SlimeVrRuntimeManager.INSTANCE.isServerReady()
            && SupineCalibration.isValid() && !SupineCalibration.status(id).isEmpty();
    }

    @Override boolean requiresReturnCheck() { return true; }
    @Override String automaticAction() { return "开始训练"; }
    @Override String mode() { return "卧姿"; }
    @Override String completionVoice() { return "supine_end"; }

    @Override Step[] instructions() {
        return new Step[] {
            new Step("自然仰卧", "supine_a", drawable.cal_supine_a,
                new String[]{"掌心朝向身体", "双臂伸直", "拇指朝天花板"},
                "仰卧，面朝天花板。双腿伸直平行，双臂放松沿",
                "身体两侧伸直。掌心朝向身体，拇指朝向天花", "板，前臂和手腕保持伸直。"),
            new Step("仰卧屈膝举臂", "supine_b", drawable.cal_supine_b,
                new String[]{"背部贴垫", "双掌相对", "双脚平行踩垫"},
                "继续仰卧，腰部不动，头和背靠在垫子上。双臂",
                "伸直指向天花板，双掌相对。屈膝，双脚平行踩", "在垫子上，保持不动。"),
            new Step("坐直校准腰部", "supine_c", drawable.cal_supine_c,
                new String[]{"上身直立", "双手放腿上", "只校准腰部"},
                "慢慢完全坐起，上身保持直立。双手自然放在腿", "上，双脚放松即可。")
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
        String id = coreId;
        coreId = "";
        if (id.isEmpty() || !SlimeVrRuntimeManager.INSTANCE.isServerReady()) return;
        VRServer server = VRServer.Companion.getInstance();
        server.queueTask(() -> {
            SupineCalibrationSession session = server.getSupineSession$slimevr_core();
            if (session.snapshot(id).isEmpty()) return;
            // C installs provisional references. cancel() alone leaves those references valid.
            if ("APPLIED".equals(session.getPhase())) session.beforeStandardReset(Collections.emptyList());
            session.cancel(id);
        });
    }

    @Override void report(boolean success) {
        String result = success ? "confirmed" : "cancelled";
        synchronized (SupineCalibrationActivity.class) {
            if (owner.equals(getIntent().getStringExtra("attempt")) && outcome.isEmpty()) {
                if (success) confirmedId = coreId;
                outcome = result;
            }
        }
    }
}
