package com.metaspine.mobile;

import android.content.Context;
import android.graphics.Canvas;
import android.graphics.Paint;
import android.graphics.drawable.Drawable;
import com.metaspine.unity.trackerbindings.R;
import android.graphics.PointF;
import android.view.View;
import dev.slimevr.VRServer;
import dev.slimevr.tracking.processor.Bone;
import dev.slimevr.tracking.processor.BoneType;
import dev.slimevr.tracking.trackers.Tracker;
import dev.slimevr.tracking.trackers.TrackerPosition;
import io.github.axisangles.ktmath.Quaternion;
import io.github.axisangles.ktmath.Vector3;

/** Live front projection of the calibrated skeleton and oblique five-sensor view. */
final class SupinePoseView extends View {
    private static final int BODY = 0xff55759b, LEFT = 0xff2e86de, RIGHT = 0xffe08a4f;
    private static final BoneType[] BONES = {
        BoneType.HEAD, BoneType.NECK, BoneType.UPPER_CHEST, BoneType.CHEST, BoneType.WAIST, BoneType.HIP,
        BoneType.LEFT_SHOULDER, BoneType.LEFT_UPPER_ARM, BoneType.LEFT_LOWER_ARM, BoneType.LEFT_HAND,
        BoneType.LEFT_HIP, BoneType.LEFT_UPPER_LEG, BoneType.LEFT_LOWER_LEG, BoneType.LEFT_FOOT,
        BoneType.RIGHT_SHOULDER, BoneType.RIGHT_UPPER_ARM, BoneType.RIGHT_LOWER_ARM, BoneType.RIGHT_HAND,
        BoneType.RIGHT_HIP, BoneType.RIGHT_UPPER_LEG, BoneType.RIGHT_LOWER_LEG, BoneType.RIGHT_FOOT
    };
    private final Paint pen = new Paint(Paint.ANTI_ALIAS_FLAG);
    private final Drawable reference;
    private boolean reading, fullSkeleton = true;
    private float[] projected;
    private static final TrackerPosition[] SENSORS = {TrackerPosition.WAIST, TrackerPosition.LEFT_HAND,
        TrackerPosition.RIGHT_HAND, TrackerPosition.LEFT_LOWER_LEG, TrackerPosition.RIGHT_LOWER_LEG};
    private Quaternion[] measured;

    SupinePoseView(Context c) {
        super(c);
        pen.setStrokeCap(Paint.Cap.ROUND);
        reference = c.getDrawable(R.drawable.cal_skeleton);
    }

    boolean showsFullSkeleton() { return fullSkeleton; }
    void switchView() { fullSkeleton = !fullSkeleton; invalidate(); }

    void readSkeleton() {
        if (reading) return;
        reading = true;
        VRServer server = VRServer.Companion.getInstance();
        server.queueTask(() -> {
            Quaternion[] rotations = new Quaternion[SENSORS.length];
            for (Tracker t : server.getAllTrackers()) {
                if (!t.isImu() || t.isInternal() || !t.getStatus().getSendData()) continue;
                for (int i = 0; i < SENSORS.length; i++)
                    if (SENSORS[i] == t.getTrackerPosition()) rotations[i] = t.getRotation();
            }
            float[] coordinates = new float[BONES.length * 4];
            for (int i = 0; i < BONES.length; i++) {
                Bone b = server.humanPoseManager.getBone(BONES[i]);
                project(b.getPosition(), coordinates, 4*i);
                project(b.getTailPosition(), coordinates, 4*i+2);
            }
            post(() -> { reading = false; measured = rotations; projected = coordinates; invalidate(); });
        });
    }

    private static void project(Vector3 v, float[] out, int at) {
        out[at] = -v.getX();
        out[at + 1] = -v.getY();
    }

    @Override protected void onDraw(Canvas c) {
        super.onDraw(c);
        if (!fullSkeleton) {
            drawSensors(c);
        } else if (projected != null) {
            drawSkeleton(c);
        } else {
            // Never present the design reference as a measured pose.
            int half = Math.round(getHeight() * 40 / 184f);
            reference.setBounds(getWidth()/2 - half, 0, getWidth()/2 + half, getHeight());
            reference.draw(c);
            pen.setColor(BODY);
            pen.setTextSize(getHeight() * .07f);
            c.drawText("示例 · 等待数据", 0, getHeight() * .95f, pen);
        }
    }

    // Orthographic projection is linear. Project the columns of the measured
    // rotation here, with the same physical axes as the native skeleton view.
    private PointF axis(float x, float y, float z) {
        return new PointF(-.9f*z + .436f*x, -.888f*y + .46f*(.9f*x + .436f*z));
    }
    private PointF up(Quaternion q) {
        float x=q.getX(), y=q.getY(), z=q.getZ(), w=q.getW();
        return axis(2*(x*y-z*w), 1-2*(x*x+z*z), 2*(y*z+x*w));
    }
    private PointF right(Quaternion q) {
        float x=q.getX(), y=q.getY(), z=q.getZ(), w=q.getW();
        return axis(1-2*(y*y+z*z), 2*(x*y+z*w), 2*(x*z-y*w));
    }
    private PointF line(Canvas c, PointF start, PointF direction, float length, int color, float width) {
        PointF end = new PointF(start.x + direction.x*length, start.y + direction.y*length);
        pen.setColor(color); pen.setStrokeWidth(width); c.drawLine(start.x,start.y,end.x,end.y,pen);
        return end;
    }
    private void drawSensors(Canvas c) {
        if (measured == null) return;
        for (Quaternion q : measured) if (q == null) return;
        float scale = Math.min(getWidth()/1.98f, getHeight()/2.05f);
        c.translate(getWidth()*.48f, getHeight()*.50f); c.scale(scale, scale);
        PointF pelvis = new PointF(), spine = up(measured[0]), across = right(measured[0]);
        int connector = 0xffb9c9dc;
        PointF chest = line(c, pelvis, spine, .47f, BODY, .052f);
        PointF head = line(c, chest, spine, .19f, connector, .035f);
        pen.setColor(BODY); c.drawCircle(head.x,head.y,.071f,pen);
        for (int i = 0; i < 2; i++) {
            float side = i == 0 ? -1 : 1;
            int color = i == 0 ? LEFT : RIGHT;
            PointF alongArm = up(measured[1+i]), alongShin = up(measured[3+i]);
            PointF shoulder = line(c, chest, across, side*.20f, connector, .026f);
            PointF elbow = line(c, shoulder, alongArm, -.28f, connector, .024f);
            PointF wrist = line(c, elbow, alongArm, -.25f, color, .042f);
            pen.setColor(color); c.drawCircle(wrist.x,wrist.y,.028f,pen);
            PointF hip = line(c, pelvis, across, side*.13f, connector, .026f);
            PointF knee = line(c, hip, spine, -.38f, connector, .030f);
            line(c, knee, alongShin, -.40f, color, .046f);
        }
    }

    private void drawSkeleton(Canvas c) {
        if (projected == null) return;
        float x0 = Float.MAX_VALUE, y0 = Float.MAX_VALUE, x1 = -Float.MAX_VALUE, y1 = -Float.MAX_VALUE;
        for (int i=0; i<projected.length; i+=2) {
            x0 = Math.min(x0,projected[i]); x1 = Math.max(x1,projected[i]);
            y0 = Math.min(y0,projected[i+1]); y1 = Math.max(y1,projected[i+1]);
        }
        float unit = getHeight()/184f;
        float scale = Math.min((getWidth()-12*unit)/Math.max(.4f,x1-x0), 168*unit/Math.max(.4f,y1-y0));
        pen.setColor(0xffdce6f3);
        c.drawOval(getWidth()/2f-40*unit, 174*unit, getWidth()/2f+40*unit, 184*unit, pen);
        c.translate((getWidth()-scale*(x0+x1))/2, 6*unit-scale*y0);
        c.scale(scale, scale);
        pen.setStrokeWidth(3*unit/scale);
        for (int i=0; i<BONES.length; i++) {
            pen.setColor(i<6 ? BODY : i<14 ? LEFT : RIGHT);
            c.drawLine(projected[4*i],projected[4*i+1],projected[4*i+2],projected[4*i+3],pen);
        }
        for (int i=0; i<BONES.length; i++) {
            // Mark the neck, trunk and limb joints, leaving head, hands and feet as line ends.
            if (i == 0 || i == 2 || i == 3 || i == 9 || i == 13 || i == 17 || i == 21) continue;
            pen.setColor(i<6 ? BODY : i<14 ? LEFT : RIGHT);
            c.drawCircle(projected[4*i+2], projected[4*i+3], 5.6f*unit/scale, pen);
            pen.setColor(0xffffffff);
            c.drawCircle(projected[4*i+2], projected[4*i+3], 3.2f*unit/scale, pen);
        }
    }
}
