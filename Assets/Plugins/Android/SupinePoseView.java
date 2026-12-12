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
    private String stage = "A";
    private boolean live, reading, fullSkeleton;
    private float[] projected;
    private static final TrackerPosition[] SENSORS = {TrackerPosition.WAIST, TrackerPosition.LEFT_HAND,
        TrackerPosition.RIGHT_HAND, TrackerPosition.LEFT_LOWER_LEG, TrackerPosition.RIGHT_LOWER_LEG};
    private Quaternion[] measured;

    SupinePoseView(Context c) { super(c); pen.setStrokeCap(Paint.Cap.ROUND); }
    void pose(String pose, boolean preview) {
        if (pose.equals(stage) && preview == live) return;
        stage = pose; live = preview;
        if (preview && "STAND".equals(pose)) fullSkeleton = true;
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
        if ("STAND".equals(stage) || "SKI".equals(stage)) { drawStanding(c, "SKI".equals(stage)); return; }
        if ("A".equals(stage)) drawSupineNeutral(c); else drawSplitPose(c, "C".equals(stage));
    }

    private void drawStanding(Canvas c, boolean ski) {
        float scale = Math.min(getWidth()/320f, getHeight()/210f);
        c.save();
        c.translate((getWidth()-320*scale)/2, (getHeight()-210*scale)/2);
        c.scale(scale, scale);
        pen.setStyle(Paint.Style.FILL);
        pen.setColor(0xffedf4fe);
        c.drawRoundRect(76, 168, 244, 179, 6, 6, pen);
        if (!ski) {
            pen.setColor(BODY);
            pen.setStrokeWidth(13);
            c.drawLine(160, 44, 160, 99, pen);
            c.drawLine(138, 49, 182, 49, pen);
            c.drawLine(149, 99, 171, 99, pen);
            for (int side : new int[]{-1,1}) {
                pen.setColor(side < 0 ? RIGHT : LEFT);
                pen.setStrokeWidth(8);
                c.drawLine(160+22*side, 49, 160+27*side, 110, pen);
                c.drawLine(160+11*side, 100, 160+20*side, 168, pen);
                c.drawLine(160+20*side, 168, 160+28*side, 168, pen);
            }
        } else {
            // Oblique side view separates the two straight, shoulder-height arms.
            pen.setColor(BODY);
            pen.setStrokeWidth(13);
            c.drawLine(118, 113, 160, 64, pen);
            c.drawLine(110, 109, 126, 117, pen);
            pen.setStrokeWidth(9);
            c.drawLine(160, 64, 168, 52, pen);
            for (int side : new int[]{-1,1}) {
                float hipX = 118 + 8*side, hipY = 113 + 4*side;
                float kneeX = 160 + 11*side, kneeY = 126 + 7*side;
                float ankleX = 140 + 10*side, ankleY = 168 + 3*side;
                pen.setColor(side < 0 ? RIGHT : LEFT);
                pen.setStrokeWidth(8);
                c.drawLine(hipX, hipY, kneeX, kneeY, pen);
                c.drawLine(kneeX, kneeY, ankleX, ankleY, pen);
                c.drawLine(ankleX, ankleY, ankleX+16, ankleY, pen);
                float shoulderX = 157 - side*5, shoulderY = 69 + side*6;
                c.drawLine(shoulderX, shoulderY, shoulderX+74, shoulderY, pen);
            }
        }
        pen.setColor(0xffc5d6eb);
        c.drawCircle(ski ? 173 : 160, ski ? 43 : 24, 14, pen);
        pen.setColor(BODY);
        pen.setTextAlign(Paint.Align.CENTER);
        pen.setTextSize(13);
        c.drawText(ski ? "双脚不动 · 屈膝前倾 · 直臂前伸" : "面向前方 · 双臂下垂 · 双脚平行", 160, 201, pen);
        c.restore();
    }

    /** B keeps the back on the mat; C isolates the upright waist reference. */
    private void drawSplitPose(Canvas c, boolean seated) {
        float scale = Math.min(getWidth()/340f, getHeight()/210f);
        c.save(); c.translate((getWidth()-340*scale)/2, (getHeight()-210*scale)/2); c.scale(scale,scale);
        pen.setStyle(Paint.Style.FILL); pen.setColor(0xffedf4fe);
        c.drawRoundRect(15,166,325,183,7,7,pen);
        pen.setColor(BODY); pen.setStrokeWidth(11);
        if (seated) {
            c.drawLine(122,158,122,79,pen);
            c.drawLine(122,158,212,132,pen); c.drawLine(212,132,259,166,pen);
            pen.setStrokeWidth(6); c.drawLine(254,167,281,167,pen);
            pen.setColor(0xffc5d6eb); c.drawCircle(122,57,17,pen);
            pen.setColor(BODY); pen.setStrokeWidth(7);
            c.drawLine(124,91,157,124,pen); c.drawLine(157,124,189,140,pen);
            pen.setColor(0xff149ac1); c.drawCircle(122,139,7,pen);
            pen.setStyle(Paint.Style.STROKE); pen.setStrokeWidth(2); c.drawCircle(122,139,13,pen); pen.setStyle(Paint.Style.FILL);
        } else {
            c.drawLine(82,150,183,156,pen);
            pen.setColor(0xffc5d6eb); c.drawCircle(57,146,18,pen);
            for (int side : new int[]{-1,1}) {
                float offset=side*5;
                pen.setColor(side<0?LEFT:RIGHT); pen.setStrokeWidth(7);
                c.drawLine(88+offset,149,88+offset,48,pen);
                c.drawRoundRect(85+offset,32,91+offset,48,3,3,pen);
                c.drawLine(182+offset,155,225+offset,104,pen);
                c.drawLine(225+offset,104,268+offset,166,pen);
                c.drawLine(268+offset,167,289+offset,167,pen);
                pen.setColor(0xff149ac1); c.drawCircle(88+offset,58,3,pen); c.drawCircle(252+offset,143,3,pen);
            }
        }
        pen.setTextAlign(Paint.Align.CENTER); pen.setTextSize(13); pen.setColor(BODY);
        c.drawText(seated ? "上身直立 · 双手放腿上 · 只校准腰部" : "背部贴垫 · 双掌相对 · 双脚平行踩垫",170,205,pen);
        c.restore();
    }

    /** Top view makes both inward-facing palms visible; dots show thumbs toward the viewer/ceiling. */
    private void drawSupineNeutral(Canvas c) {
        float scale = Math.min(getWidth()/320f, getHeight()/210f);
        c.save();
        c.translate((getWidth()-320*scale)/2, (getHeight()-210*scale)/2);
        c.scale(scale, scale);
        pen.setStyle(Paint.Style.FILL);
        pen.setColor(0xffedf4fe);
        c.drawRoundRect(99, 12, 221, 179, 15, 15, pen);
        pen.setColor(0xffdce7f4);
        c.drawRoundRect(139, 17, 181, 43, 8, 8, pen);
        pen.setColor(0xffc5d6eb);
        c.drawCircle(160, 31, 13, pen);
        pen.setColor(BODY);
        c.drawCircle(155, 29, 1.2f, pen);
        c.drawCircle(165, 29, 1.2f, pen);
        pen.setStrokeWidth(5);
        c.drawLine(160, 44, 160, 51, pen);
        c.drawRoundRect(139, 51, 181, 104, 12, 12, pen);
        c.drawRoundRect(143, 96, 177, 119, 8, 8, pen);
        pen.setStrokeWidth(10);
        c.drawLine(150, 115, 148, 164, pen);
        c.drawLine(170, 115, 172, 164, pen);
        pen.setStrokeWidth(6);
        c.drawLine(148, 164, 145, 172, pen);
        c.drawLine(172, 164, 175, 172, pen);

        for (int side : new int[]{-1, 1}) {
            float x = 160 + side*34;
            int color = side < 0 ? LEFT : RIGHT;
            pen.setColor(color);
            pen.setStrokeWidth(7);
            c.drawLine(160+side*19, 57, x, 60, pen);
            // Upper arm and forearm stay on the same straight line alongside the torso.
            c.drawLine(x, 60, x, 115, pen);
            c.drawRoundRect(x-3.5f, 115, x+3.5f, 135, 3.5f, 3.5f, pen);
            pen.setColor(0xffffffff);
            c.drawCircle(x, 119, 2.6f, pen);
            pen.setColor(color);
            c.drawCircle(x, 119, 1.1f, pen);
            // Inward arrows identify the palm-facing direction, rather than an arm movement.
            float from = x-side*7, to = x-side*17;
            pen.setStrokeWidth(2);
            c.drawLine(from, 127, to, 127, pen);
            c.drawLine(to, 127, to+side*4, 123, pen);
            c.drawLine(to, 127, to+side*4, 131, pen);
        }
        pen.setColor(0xff149ac1);
        for (float[] point : new float[][]{{126,110},{194,110},{148,151},{172,151},{160,100}})
            c.drawCircle(point[0], point[1], 3, pen);
        pen.setTextAlign(Paint.Align.CENTER);
        pen.setTextSize(11);
        pen.setColor(0xff667b91);
        c.drawText("仰卧俯视", 52, 32, pen);
        pen.setTextSize(14);
        pen.setColor(BODY);
        c.drawText("掌心相对、朝向身体", 160, 194, pen);
        pen.setTextSize(11);
        pen.setColor(0xff667b91);
        c.drawText("双臂伸直 · 拇指朝天花板", 160, 208, pen);
        c.restore();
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
