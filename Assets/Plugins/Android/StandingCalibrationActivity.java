package com.metaspine.mobile;

import android.app.Activity;
import android.content.Intent;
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

    @Override String modeTitle() { return "站姿校准"; }

    @Override Step[] instructions() {
        return new Step[] {
            new Step("第一步　自然站立", "面向前方，自然站直。双脚平行，与肩同宽。双臂自然垂在身体两侧，掌心朝向身体。",
                "STAND", "standing_a", 3),
            new Step("第二步　屈膝直臂前伸", "请脚不要动，慢慢屈膝下蹲，上身向前倾。双臂伸直，向正前方平举。保持这个姿势。",
                "SKI", "standing_b", 6),
            new Step("检查动作", "请慢慢站直，试着抬手、屈膝，检查画面里的动作是否一致。",
                "STAND", "standing_verify", 0)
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
