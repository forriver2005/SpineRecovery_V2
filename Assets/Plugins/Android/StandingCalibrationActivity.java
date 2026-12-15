package com.metaspine.mobile;

import android.app.Activity;
import android.content.Intent;
import com.metaspine.mobile.CalibrationPage.Step;
import com.metaspine.unity.trackerbindings.R.drawable;
import dev.slimevr.VRServer;
import dev.slimevr.tracking.trackers.Tracker;

public final class StandingCalibrationActivity extends GuidedCalibrationActivity {
    private static volatile boolean confirmed;

    public static void open(Activity caller, int heightCm) {
        confirmed = false;
        caller.startActivity(new Intent(caller, StandingCalibrationActivity.class).putExtra("height", heightCm));
    }

    public static boolean consumeConfirmed() {
        boolean result = confirmed;
        confirmed = false;
        return result;
    }

    @Override String automaticAction() { return "返回首页"; }
    @Override String mode() { return "站姿"; }
    @Override String completionVoice() { return CalibrationTiming.END_VOICE; }

    @Override Step[] instructions() {
        return new Step[] {
            new Step("自然站立", "standing_a", drawable.cal_standing_a,
                new String[]{"面向前方", "双臂下垂", "双脚平行"},
                "面向前方，自然站直。双脚平行，与肩同宽。双", "臂自然垂在身体两侧，掌心朝向身体。"),
            new Step("屈膝直臂前伸", "standing_b", drawable.cal_standing_b,
                new String[]{"双脚不动", "屈膝前倾", "直臂前伸"},
                "双脚不要动，慢慢屈膝下蹲，上身向前倾。双臂", "伸直，向正前方平举，保持这个姿势。")
        };
    }

    @Override void begin(VRServer server, int height) {
        prepareProfile(server, height);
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

    @Override void capture(VRServer server, int step) {
        if (step == 0) {
            server.humanPoseManager.resetTrackersFull("MetaSpine");
            return;
        }
        for (Tracker t : server.humanPoseManager.getSkeleton().getTrackersToReset())
            if (t != null && t.getNeedReset()) throw new IllegalStateException("站立校准未完成，请重试。");
        server.humanPoseManager.resetTrackersMounting("MetaSpine");
        if (!valid(server)) throw new IllegalStateException("屈膝直臂前伸校准未完成，请重试。");
    }

    @Override boolean valid(VRServer server) {
        return server.getTrackingChecklistManager().getResetMountingCompleted();
    }

    @Override void report(boolean success) {
        confirmed = success;
    }
}
