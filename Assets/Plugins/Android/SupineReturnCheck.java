package com.metaspine.mobile;

import java.util.ArrayDeque;
import java.util.Arrays;

/** Raw WXYZ rotations in GuidedCalibrationActivity.ROLES order, before any tracker resets. */
final class SupineReturnCheck {
    // Keep the recorder's angular limits and hold time. Android polls asynchronous IMUs,
    // so measure coverage per sensor instead of requiring 12 complete poses in 800 ms.
    private static final int WINDOW_MS = 1000, MIN_SPAN_MS = 600, MAX_GAP_MS = 300;
    private static final int MIN_FRAMES = 4;
    private static final double STATIC_P95 = 4, MAX_RETURN = 12;
    private static final String[] PARTS = {"左手", "右手", "左小腿", "右小腿", "腰部"};
    private final double[][] reference;
    private final Sensor[] sensors = new Sensor[PARTS.length];

    private static final class Frame {
        final long time;
        final double[] q;
        Frame(long time, double[] q) { this.time = time; this.q = q; }
    }

    private static final class Sensor {
        final ArrayDeque<Frame> frames = new ArrayDeque<>();
        long lastPacket = Long.MIN_VALUE;

        void trim(long now) {
            while (!frames.isEmpty() && now - frames.getFirst().time > WINDOW_MS) frames.removeFirst();
        }
    }

    SupineReturnCheck(double[][] firstPose) {
        reference = normalize(firstPose);
        if (reference == null) throw new IllegalStateException("仰卧姿态数据无效，请重新校准。");
        for (int i = 0; i < sensors.length; i++) sensors[i] = new Sensor();
    }

    // Packet timestamps are change tokens only. Use elapsed realtime for all durations.
    void add(int part, long now, long packet, double[] rotation) {
        Sensor sensor = sensors[part];
        ArrayDeque<Frame> frames = sensor.frames;
        if (packet == sensor.lastPacket || (!frames.isEmpty() && now <= frames.getLast().time)) return;
        sensor.lastPacket = packet;
        double[] q = unit(rotation);
        if (q == null) {
            frames.clear();
            return;
        }
        if (!frames.isEmpty() && now - frames.getLast().time > MAX_GAP_MS) frames.clear();
        frames.addLast(new Frame(now, q));
        sensor.trim(now);
    }

    /** Null only when all five sensors are stable and back within tolerance. */
    String mismatch(long now, boolean finalCheck) {
        for (int part = 0; part < sensors.length; part++) {
            sensors[part].trim(now);
            ArrayDeque<Frame> frames = sensors[part].frames;
            if (frames.isEmpty() || now - frames.getLast().time > MAX_GAP_MS)
                return PARTS[part] + "数据中断，请检查连接";
            if (frames.size() < MIN_FRAMES || frames.getLast().time - frames.getFirst().time < MIN_SPAN_MS)
                return finalCheck ? PARTS[part] + "数据不连续，请检查连接" : "正在匹配躺姿，请保持不动";
        }
        double worst = MAX_RETURN;
        String reason = null;
        for (int part = 0; part < PARTS.length; part++) {
            ArrayDeque<Frame> frames = sensors[part].frames;
            double[] errors = new double[frames.size()];
            double[] center = mean(frames, null);
            if (center == null) return PARTS[part] + "尚未稳定，请保持不动";
            int i = 0;
            for (Frame frame : frames) errors[i++] = angle(center, frame.q);
            Arrays.sort(errors);
            double p = .95 * (errors.length - 1);
            int lower = (int) p;
            double p95 = errors[lower] + (p - lower) * (errors[lower + 1] - errors[lower]);
            if (p95 > STATIC_P95) return PARTS[part] + "尚未稳定，请保持不动";
            double deviation = angle(reference[part], mean(frames, center));
            if (deviation > worst + 1e-6) {
                worst = deviation;
                reason = PARTS[part] + "回位偏差 " + Math.round(deviation) + "°";
            }
        }
        return reason;
    }

    // q and -q are the same rotation. Align signs before averaging a short static window,
    // then exclude transient spikes from the final estimate.
    private static double[] mean(ArrayDeque<Frame> frames, double[] center) {
        double[] sum = new double[4];
        double[] anchor = center == null ? frames.getLast().q : center;
        for (Frame frame : frames) {
            double[] q = frame.q;
            if (center != null && angle(q, center) > STATIC_P95) continue;
            int sign = dot(q, anchor) < 0 ? -1 : 1;
            for (int i = 0; i < 4; i++) sum[i] += sign * q[i];
        }
        return unit(sum);
    }

    private static double[][] normalize(double[][] pose) {
        if (pose == null || pose.length != PARTS.length) return null;
        double[][] result = new double[PARTS.length][];
        for (int i = 0; i < pose.length; i++) {
            result[i] = unit(pose[i]);
            if (result[i] == null) return null;
        }
        return result;
    }

    private static double[] unit(double[] q) {
        if (q == null || q.length != 4) return null;
        double length = Math.sqrt(dot(q, q));
        if (!(length > 1e-8) || !Double.isFinite(length)) return null;
        return new double[]{q[0]/length, q[1]/length, q[2]/length, q[3]/length};
    }

    private static double dot(double[] a, double[] b) {
        return a[0]*b[0] + a[1]*b[1] + a[2]*b[2] + a[3]*b[3];
    }

    private static double angle(double[] a, double[] b) {
        return Math.toDegrees(2 * Math.acos(Math.min(1, Math.abs(dot(a, b)))));
    }
}
