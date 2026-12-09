package com.metaspine.mobile;

import android.content.Context;
import android.graphics.Canvas;
import android.graphics.Paint;
import android.graphics.PointF;
import android.view.View;
import dev.slimevr.VRServer;
import dev.slimevr.tracking.processor.Bone;
import dev.slimevr.tracking.processor.BoneType;
import dev.slimevr.tracking.trackers.Tracker;
import dev.slimevr.tracking.trackers.TrackerPosition;
import io.github.axisangles.ktmath.Quaternion;
import io.github.axisangles.ktmath.Vector3;

/** Side-view pose instructions and an oblique projection of the service's live skeleton. */
final class SupinePoseView extends View {
    private static final int BODY = 0xff557499, LEFT = 0xff278ae0, RIGHT = 0xffdf8952;
    private static final BoneType[] BONES = {
        BoneType.HEAD, BoneType.NECK, BoneType.UPPER_CHEST, BoneType.CHEST, BoneType.WAIST, BoneType.HIP,
        BoneType.LEFT_SHOULDER, BoneType.LEFT_UPPER_ARM, BoneType.LEFT_LOWER_ARM, BoneType.LEFT_HAND,
        BoneType.LEFT_HIP, BoneType.LEFT_UPPER_LEG, BoneType.LEFT_LOWER_LEG, BoneType.LEFT_FOOT,
        BoneType.RIGHT_SHOULDER, BoneType.RIGHT_UPPER_ARM, BoneType.RIGHT_LOWER_ARM, BoneType.RIGHT_HAND,
        BoneType.RIGHT_HIP, BoneType.RIGHT_UPPER_LEG, BoneType.RIGHT_LOWER_LEG, BoneType.RIGHT_FOOT
    };
    private final Paint pen = new Paint(Paint.ANTI_ALIAS_FLAG);
    private boolean poseB, live, reading, fullSkeleton;
    private float[] projected;
    private static final TrackerPosition[] SENSORS = {TrackerPosition.WAIST, TrackerPosition.LEFT_HAND,
        TrackerPosition.RIGHT_HAND, TrackerPosition.LEFT_LOWER_LEG, TrackerPosition.RIGHT_LOWER_LEG};
    private Quaternion[] measured;

    SupinePoseView(Context c) { super(c); pen.setStrokeCap(Paint.Cap.ROUND); }
    void pose(boolean b, boolean preview) {
        if (b == poseB && preview == live) return;
        poseB = b; live = preview;
        if (!live) { projected = null; measured = null; fullSkeleton = false; }
        invalidate();
    }

    boolean showsFullSkeleton() { return fullSkeleton; }
    void switchView() { fullSkeleton = !fullSkeleton; invalidate(); }

    void readSkeleton() {
        if (!live || reading) return;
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
            post(() -> { reading = false; if (live) { measured = rotations; projected = coordinates; invalidate(); } });
        });
    }

    private static void project(Vector3 v, float[] out, int at) {
        out[at] = -.9f * v.getZ() + .436f * v.getX();
        out[at+1] = -.888f * v.getY() + .46f * (.9f*v.getX() + .436f*v.getZ());
    }

    @Override protected void onDraw(Canvas c) {
        super.onDraw(c);
        if (live) { if (fullSkeleton) drawSkeleton(c); else drawSensors(c); return; }
        // Author the two standing templates in (forward, up). Every joint shares
        // one rigid 90-degree recline: screen x = -up, screen y = -forward.
        float scale = Math.min(getWidth()/156f, getHeight()/96f);
        c.translate(getWidth()/2f+62f*scale, getHeight()/2f+(poseB ? 25f : 0)*scale);
        c.scale(scale, scale);
        float hx = 0, hy = poseB ? 56 : 66, sx = poseB ? 16 : 0, sy = poseB ? 96 : 110;
        float kx = poseB ? 35 : 0, ky = poseB ? 41 : 35;
        float ax = poseB ? 14 : 0, ay = poseB ? 8 : 2;
        float wx = poseB ? sx+48 : 5, wy = poseB ? sy : sy-48;
        segment(c, hx,hy, sx,sy, 9, BODY);
        segment(c, hx,hy, kx,ky, 7, BODY);
        segment(c, kx,ky, ax,ay, 6, BODY);
        segment(c, ax,ay, ax+11,ay, 4, BODY);
        float nx = sx+2, ny = sy+12;
        segment(c, sx,sy, nx,ny, 5, BODY);
        pen.setColor(0xffc5d6eb);
        c.drawCircle(-ny, -nx, 8, pen);
        segment(c, nx+5,ny+3, nx+8,ny+2, 2, BODY);
        segment(c, sx+2,sy, wx,wy, 4, LEFT);
        dot(c, wx,wy); dot(c, kx*.35f+ax*.65f, ky*.35f+ay*.65f);
        dot(c, hx*.85f+sx*.15f, hy*.85f+sy*.15f);
    }
    private void dot(Canvas c, float f, float u) { pen.setColor(0xff149ac1); c.drawCircle(-u,-f,3.4f,pen); }
    private void segment(Canvas c, float f, float u, float f2, float u2, float width, int color) {
        pen.setColor(color); pen.setStrokeWidth(width); c.drawLine(-u,-f,-u2,-f2,pen);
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
        float scale = Math.min(getWidth()/1.98f, getHeight()/1.62f);
        c.translate(getWidth()*.48f, getHeight()*.57f); c.scale(scale, scale);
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
        float scale = .88f * Math.min(getWidth()/Math.max(.4f,x1-x0),getHeight()/Math.max(.4f,y1-y0));
        c.translate((getWidth()-scale*(x0+x1))/2, (getHeight()-scale*(y0+y1))/2);
        c.scale(scale, scale);
        pen.setStrokeWidth(.026f);
        for (int i=0; i<BONES.length; i++) {
            pen.setColor(i<6 ? BODY : i<14 ? LEFT : RIGHT);
            c.drawLine(projected[4*i],projected[4*i+1],projected[4*i+2],projected[4*i+3],pen);
        }
    }
}
