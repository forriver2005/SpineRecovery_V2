# NativeMobileBridge installs this optional core tap by reflection.
-keep class dev.slimevr.tracking.trackers.udp.RawImuTap {
    public static void setListener(java.util.function.Consumer);
}
