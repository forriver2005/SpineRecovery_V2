package com.metaspine.mobile;

/** Synthetic IMUs only. Run with javac and java, without a phone or sensor bindings. */
public final class SupineReturnCheckTest {
    private static double[][] pose(int changed, double degrees, double sign) {
        double[][] pose = new double[5][4];
        for (int i = 0; i < pose.length; i++) {
            double half = Math.toRadians(60 * i + (i == changed ? degrees : 0)) / 2;
            pose[i][0] = sign * Math.cos(half);
            pose[i][1 + i % 3] = sign * Math.sin(half);
        }
        return pose;
    }

    private static void expect(boolean passed, String label) {
        if (!passed) throw new AssertionError(label);
    }

    private static SupineReturnCheck check() { return new SupineReturnCheck(pose(-1, 0, 1)); }

    private static void add(SupineReturnCheck check, long now, double[][] pose) {
        for (int i = 0; i < pose.length; i++) check.add(i, now, now, pose[i]);
    }

    private static void fill(SupineReturnCheck check, int part, double degrees) {
        for (int i = 0; i <= 20; i++)
            add(check, i * 40, pose(part, degrees, i % 2 == 0 ? 2 : -1));
    }

    public static void main(String[] args) {
        for (int part = 0; part < 5; part++) {
            SupineReturnCheck ok = check();
            fill(ok, part, 12);
            expect(ok.mismatch(800, true) == null, "12 degrees is inclusive, sign and scale invariant");
            SupineReturnCheck bad = check();
            fill(bad, part, 12.1);
            expect(bad.mismatch(800, true) != null, "one inaccurate sensor must block return: " + part);
        }
        SupineReturnCheck moving = check();
        for (int i = 0; i <= 20; i++) add(moving, i * 40, pose(0, i % 2 == 0 ? 7 : -7, 1));
        expect(moving.mismatch(800, true).contains("稳定"), "oscillation must not average to a match");
        for (int i = 1; i <= 26; i++) add(moving, 800 + i * 40, pose(4, 1, 1));
        expect(moving.mismatch(1840, true) == null, "early movement outside final window is allowed");
        expect(moving.mismatch(2141, true) != null, "stale data");
        SupineReturnCheck sparse = check();
        for (int i = 0; i <= 10; i++) add(sparse, i * 80, pose(1, 0, 1));
        expect(sparse.mismatch(800, true) == null, "80 ms phone polling covers the hold time");
        SupineReturnCheck gap = check();
        for (int i = 0; i <= 20; i++) if (i < 6 || i > 13) add(gap, i * 40, pose(0, 0, 1));
        expect(gap.mismatch(800, true) != null, "interrupted samples");
        SupineReturnCheck staggered = check();
        int[] periods = {47, 87, 133, 175, 200};
        double[][] still = pose(-1, 0, 1);
        for (int t = 0; t <= 10000; t += 50) {
            for (int i = 0; i < 5; i++) {
                long packet = (t + 21 * i) / periods[i];
                staggered.add(i, t, packet, still[i]);
            }
            if (t == 100) expect(staggered.mismatch(t, false).contains("正在匹配"), "initial feedback");
            if (t < 600) expect(staggered.mismatch(t, true) != null, "minimum hold");
            if (t >= 1200) expect(staggered.mismatch(t, true) == null, "asynchronous IMUs at " + t);
        }
        // One frozen IMU with a plausible, unchanged pose. Other sensors keep updating.
        for (int t = 10040; t <= 10400; t += 40)
            for (int i = 0; i < 5; i++) staggered.add(i, t, i == 4 ? 50 : t, still[i]);
        expect(staggered.mismatch(10400, true).contains("腰部数据中断"), "name the stalled IMU");
        add(staggered, 10420, still);
        expect(staggered.mismatch(10420, true) != null, "a single fresh packet cannot restore a match");
        for (int t = 10620; t <= 11020; t += 200) add(staggered, t, still);
        expect(staggered.mismatch(11020, true) == null, "recovery after a fresh stable hold");
        SupineReturnCheck invalid = check();
        fill(invalid, 0, 0);
        add(invalid, 840, pose(3, Double.NaN, 1));
        expect(invalid.mismatch(840, true) != null, "invalid sample clears window");
        SupineReturnCheck end = check();
        for (int t = 0; t <= 10000; t += 40) add(end, t, pose(4, t <= 9000 ? 90 : 0, 1));
        expect(end.mismatch(10000, true) == null, "lying back in time passes");
        for (int t = 10040; t <= 10840; t += 40) add(end, t, pose(4, 90, 1));
        expect(end.mismatch(10840, true).contains("腰部"), "an earlier match cannot be reused while sitting");
        System.out.println("Supine return check PASS");
    }
}
