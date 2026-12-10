# NativeMobileBridge installs this optional core tap by reflection.
-keep class dev.slimevr.tracking.trackers.udp.LiveImuTap {
    public static void setListener(java.util.function.Consumer);
}
