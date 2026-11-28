package com.metaspine.model;

import dev.slimevr.VRServer;
import dev.slimevr.config.VMCConfig;

/** Leave SolarXR and tracker bindings running while the five-IMU model owns pose output. */
public final class FiveImuSlimeVr {
    private FiveImuSlimeVr() {}

    public static void disableSkeletonOutput() {
        VRServer server = VRServer.Companion.getInstance();
        server.queueTask(() -> {
            VMCConfig vmc = server.configManager.getVrConfig().getVMC();
            if (!vmc.getEnabled()) return;
            vmc.setEnabled(false);
            server.getVMCHandler().refreshSettings(false);
            android.util.Log.i("FiveImuModel", "SlimeVR VMC output disabled; SolarXR remains active");
        });
    }
}
