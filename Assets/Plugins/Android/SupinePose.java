package com.metaspine.training;

import dev.slimevr.tracking.trackers.Tracker;
import io.github.axisangles.ktmath.Quaternion;
import java.util.*;

public final class SupinePose {
 static final class Q {
  final double w,x,y,z;
  Q(double w,double x,double y,double z){
   double l=Math.sqrt(w*w+x*x+y*y+z*z);
   if(!(l>0.00001))throw new IllegalArgumentException("无有效旋转");
   this.w=w/l;this.x=x/l;this.y=y/l;this.z=z/l;
  }
  Q(Quaternion q){this(q.getW(),q.getX(),q.getY(),q.getZ());}
  Q inv(){return new Q(w,-x,-y,-z);}
  Q mul(Q b){return new Q(w*b.w-x*b.x-y*b.y-z*b.z,w*b.x+x*b.w+y*b.z-z*b.y,w*b.y-x*b.z+y*b.w+z*b.x,w*b.z+x*b.y-y*b.x+z*b.w);}
  double angle(){return Math.toDegrees(2*Math.acos(Math.min(1,Math.abs(w))));}
  static Q pitch(double a){return new Q(Math.cos(a/2),Math.sin(a/2),0,0);}
  static Q yaw(double a){return new Q(Math.cos(a/2),0,Math.sin(a/2),0);}
 }
 static final class Fit {
  final Q left,right;
  final String role;
  Fit(Q left,Q flat,String role){this.left=left;right=flat.inv().mul(left.inv()).mul(Q.pitch(Math.PI/2));this.role=role;}
  private Q previous = Q.pitch(Math.PI/2);
  synchronized Q rotation(Q raw){
   Q result=left.mul(raw).mul(right);
   // Keep each stream on the hemisphere reached continuously from the common flat pose.
   // SlimeVR's extended pelvis blends both thighs by adding their quaternion components.
   double dot=result.w*previous.w+result.x*previous.x+result.y*previous.y+result.z*previous.z;
   previous=dot<0 ? new Q(-result.w,-result.x,-result.y,-result.z) : result;
   return previous;
  }
 }
 static volatile Map<Tracker,Fit> active=Collections.emptyMap();
 static int sign(String p){
  if(p.endsWith("LOWER_LEG"))return -1;
  if(p.endsWith("UPPER_LEG")||p.endsWith("UPPER_ARM")||p.endsWith("LOWER_ARM")||p.endsWith("_HAND"))return 1;
  return 0;
 }
 static Fit fit(String role,Q a,Q b,Q mounting) {
  int sign=sign(role); Q delta=b.mul(a.inv()); double heading;
  if(sign!=0){
   if(delta.angle()<20 || delta.angle()>145)throw new IllegalArgumentException(role+" 两姿势间转动角度应在 20–145°");
   if(Math.abs(delta.y)>0.55*Math.sqrt(delta.x*delta.x+delta.y*delta.y+delta.z*delta.z))throw new IllegalArgumentException(role+" 请沿身体前后方向活动");
   double k=(delta.w<0?-1:1)*sign;
   heading=Math.atan2(delta.z*k,delta.x*k);
  }else{
   // Stationary segments: nominal mounting supplies the otherwise unobservable yaw.
   Q q=a.mul(mounting);
   double dx=-2*(q.x*q.y-q.w*q.z), dz=-2*(q.y*q.z+q.w*q.x);
   heading=Math.hypot(dx,dz)>.25?Math.atan2(dx,-dz):0;
  }
  return new Fit(Q.yaw(heading),a,role);
 }
 public static boolean isCalibrated(Tracker t){
  Fit f=active.get(t);
  return f!=null&&t.getTrackerPosition()!=null&&f.role.equals(t.getTrackerPosition().name());
 }
 public static Quaternion apply(Quaternion original,Tracker t){
  Fit f=active.get(t);
  if(f==null||t.getTrackerPosition()==null||!f.role.equals(t.getTrackerPosition().name()))return original;
  Q r=f.rotation(new Q(t.getRawRotation()));
  return Quaternion.ofLab((float)r.w,(float)r.x,(float)r.y,(float)r.z);
 }
}
