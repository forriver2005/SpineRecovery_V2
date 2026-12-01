package com.metaspine.training;

import android.app.Activity;
import android.media.MediaPlayer;
import android.content.res.AssetFileDescriptor;
import android.os.*;
import android.view.*;
import android.widget.*;
import android.graphics.drawable.GradientDrawable;
import dev.slimevr.VRServer;
import dev.slimevr.android.SlimeVrForegroundService;
import dev.slimevr.tracking.trackers.*;
import dev.slimevr.tracking.trackers.udp.UDPDevice;
import java.util.*;
import com.metaspine.training.SupinePose.Q;

public final class SupineCalibrationActivity extends Activity {
    private enum Stage { CHECK, FIRST, SECOND, DONE }
    private final Handler ui = new Handler(Looper.getMainLooper());
    private Stage stage = Stage.CHECK;
    private final Map<Tracker,String> roles = new HashMap<>();
    private final Map<Tracker,Q> anchors = new HashMap<>(), flat = new HashMap<>();
    private final Map<Tracker,double[]> sums = new HashMap<>();
    public static volatile boolean completed;
    private TextView title, prompt, count, phase;
    private LinearLayout dashboard, devices;
    private ProgressBar progress;
    private String rendered;
    private final Set<String> connectedBefore = new HashSet<>();
    private Button next;
    private MediaPlayer player;
    private boolean visible, pending, ready;
    private int generation, retries;
    private boolean countingDown, collecting;
    private long firstSample, lastSample, requested;
    private final Runnable tick = this::poll;
    public static boolean validCount(int n) { return n == 5; }

    @Override public void onCreate(Bundle state) {
        super.onCreate(state);
        getWindow().addFlags(WindowManager.LayoutParams.FLAG_KEEP_SCREEN_ON);
        setVolumeControlStream(android.media.AudioManager.STREAM_MUSIC);
        completed = false;
        getWindow().setStatusBarColor(0xff174d83);
        ScrollView scroll = new ScrollView(this);
        scroll.setFillViewport(true);
        scroll.setBackgroundColor(0xffeff5fb);
        LinearLayout page = new LinearLayout(this);
        page.setOrientation(LinearLayout.VERTICAL);
        page.setPadding(dp(18),dp(24),dp(18),dp(20));
        scroll.addView(page); setContentView(scroll);
        LinearLayout header = card(page);
        phase = label(header,14);
        title = label(header,26);
        title.setTypeface(null,android.graphics.Typeface.BOLD);
        prompt = label(header,17);
        dashboard = card(page);
        count = label(dashboard,22);
        progress = new ProgressBar(this,null,android.R.attr.progressBarStyleHorizontal);
        progress.setMax(5);
        dashboard.addView(progress,-1,dp(6));
        devices = new LinearLayout(this);
        devices.setOrientation(LinearLayout.VERTICAL);
        dashboard.addView(devices);
        next = new Button(this); next.setText("下一步"); next.setTextColor(-1);
        next.setBackground(shape(0xff2268aa,14));page.addView(next,-1,dp(52));
        next.setEnabled(false);next.setOnClickListener(v -> {
            if (!ready || stage!=Stage.CHECK) return;
            next.setVisibility(View.GONE); dashboard.setVisibility(View.GONE); phase.setText("动作 1 / 2");
            stage=Stage.FIRST; retries=0; flat.clear();
            title.setText("第一步 · 平躺伸直");
            prompt.setText("听完提示后有 5 秒就位，然后保持静止。");
            play("start",()->instruct(false));
        });
        SlimeVrForegroundService.Companion.start(this);
        check("请确认追踪器电量和连接，再点击下一步。");
    }
    int dp(int n){return Math.round(n*getResources().getDisplayMetrics().density);}
    TextView label(LinearLayout page,int size){TextView t=new TextView(this);t.setPadding(0,dp(8),0,dp(12));t.setTextSize(size);t.setTextColor(0xff193c59);page.addView(t);return t;}
    GradientDrawable shape(int color,int radius) {
        GradientDrawable bg = new GradientDrawable();
        bg.setColor(color); bg.setCornerRadius(dp(radius)); return bg;
    }
    LinearLayout card(LinearLayout parent) {
        LinearLayout box = new LinearLayout(this);
        box.setOrientation(LinearLayout.VERTICAL);
        box.setPadding(dp(16),dp(10),dp(16),dp(12));
        box.setBackground(shape(0xffffffff,18));
        LinearLayout.LayoutParams lp = new LinearLayout.LayoutParams(-1,-2);
        lp.bottomMargin=dp(14);parent.addView(box,lp);return box;
    }
    static String positionName(TrackerPosition position) {
        String name=position.name().toLowerCase(Locale.ROOT);
        String side=name.startsWith("left_")?"左":name.startsWith("right_")?"右":"";
        String part=side.isEmpty()?name:name.substring(name.indexOf('_')+1);
        switch(part) {
            case "head": return side+"头部";
            case "neck": return side+"颈部";
            case "upper_chest": return side+"上胸";
            case "chest": return side+"胸部";
            case "waist": return side+"腰部";
            case "hip": return side+"髋部";
            case "upper_arm": return side+"上臂";
            case "lower_arm": return side+"前臂";
            case "hand": return side+"手";
            case "upper_leg": return side+"大腿";
            case "lower_leg": return side+"小腿";
            case "foot": return side+"脚";
            case "shoulder": return side+"肩";
            default: return position.getDesignation();
        }
    }
    static final class Device {
        final TrackerPosition position;
        final int state, battery;
        Device(TrackerPosition position,int state,int battery) {
            this.position=position;this.state=state;this.battery=battery;
        }
    }
    void showDevices(Map<String,Device> rows,int online,String hint) {
        StringBuilder key=new StringBuilder(hint).append(online);
        for(Map.Entry<String,Device> e:rows.entrySet()){
            Device d=e.getValue();
            key.append(e.getKey()).append(d.position).append(d.state).append('/').append(d.battery);
        }
        if(key.toString().equals(rendered))return;
        rendered=key.toString(); devices.removeAllViews();
        count.setText("在线设备    "+online+" / 5");
        progress.setProgress(online);
        if(!hint.isEmpty())label(devices,14).setText(hint);
        for(Map.Entry<String,Device> e:rows.entrySet()){
            Device d=e.getValue();
            LinearLayout row=new LinearLayout(this);
            row.setGravity(Gravity.CENTER_VERTICAL);
            row.setPadding(dp(10),dp(8),dp(10),dp(8));
            row.setBackground(shape(0xfff2f7fc,10));
            LinearLayout.LayoutParams lp=new LinearLayout.LayoutParams(-1,-2);
            lp.topMargin=dp(6);devices.addView(row,lp);
            View dot=new View(this);
            dot.setBackground(shape(d.state==2?0xff218664:d.state==1?0xffb86819:0xff758397,8));
            row.addView(dot,dp(12),dp(12));
            TextView name=new TextView(this);
            name.setPadding(dp(10),0,dp(4),0);name.setTextColor(0xff193c59);name.setTextSize(16);
            name.setText(positionName(d.position)+"\n"+e.getKey());
            row.addView(name,new LinearLayout.LayoutParams(0,-2,1));
            TextView status=new TextView(this);status.setGravity(Gravity.RIGHT);
            status.setTextColor(0xff345777);status.setTextSize(14);
            status.setText(d.state==2?"在线\n"+(d.battery<0?"电量未知":d.battery+"%"):d.state==1?"离线":"未连接");
            row.addView(status);
        }
        next.setAlpha(ready?1f:0.5f);
    }
    void check(String text){
        stopAudio();stage=Stage.CHECK;ready=false;countingDown=false;collecting=false;roles.clear();flat.clear();anchors.clear();sums.clear();
        title.setText("快速校准 · 连接与电量");prompt.setText(text);dashboard.setVisibility(View.VISIBLE);phase.setText("准备 · 设备检查");rendered=null;showDevices(Collections.emptyMap(),0,"正在读取绑定清单…");next.setVisibility(View.VISIBLE);next.setEnabled(false);
    }
    @Override public void onResume(){super.onResume();visible=true;poll();}
    @Override public void onPause(){visible=false;generation++;pending=false;ui.removeCallbacks(tick);check("请确认设备状态，再开始校准。");super.onPause();}
    void stopAudio(){if(player!=null){player.release();player=null;}}
    void play(String id,Runnable finished){
        stopAudio();
        try(AssetFileDescriptor fd=getAssets().openFd("supine-voice/"+id+".wav")){
            MediaPlayer p=new MediaPlayer();player=p;p.setDataSource(fd.getFileDescriptor(),fd.getStartOffset(),fd.getLength());
            p.setOnCompletionListener(ignored->{if(visible&&player==p){stopAudio();finished.run();}});
            p.setOnErrorListener((ignored,a,b)->{check("语音播放失败，请重试。");return true;});p.prepare();p.start();
        }catch(Exception e){check("语音无法播放，请检查媒体音量并重试。");}
    }
    void instruct(boolean repeat){
        boolean second=stage==Stage.SECOND;
        phase.setText(second?"动作 2 / 2":"动作 1 / 2");
        title.setText(second?"第二步 · 屈膝举臂":"第一步 · 平躺伸直");
        String instruction=second?"仰卧屈膝，双脚踩垫，双臂伸直朝天，头和腰背贴垫。":"仰卧伸直，双腿平行，双臂自然贴在身体两侧。";
        prompt.setText(instruction);
        collecting=false;countingDown=false;anchors.clear();sums.clear();
        play(repeat?"retry":second?"bent":"flat",()->{
            countingDown=true;
            play("countdown",()->{countingDown=false;collecting=true;});
        });
    }
    void fail(String text,String clip){check(text);play(clip,()->{});}
    void retry(String reason,boolean invalid){
        collecting=false;countingDown=false;
        if(++retries>2){fail(reason+"。请检查佩戴位置并重新开始。","error");return;}
        if(invalid){prompt.setText(reason);play("invalid",()->instruct(false));}else instruct(true);
    }
    void poll(){
        if(!visible)return;
        ui.removeCallbacks(tick);ui.postDelayed(tick,150);
        if(stage==Stage.DONE)return;
        if(pending){
            if(SystemClock.elapsedRealtime()-requested>2500){generation++;pending=false;unavailable();}
            return;
        }
        int token=generation;
        try{
            VRServer server=VRServer.Companion.getInstance();
            pending=true;requested=SystemClock.elapsedRealtime();
            server.queueTask(()->{
                try{
                    Map<Tracker,Q> raw=new LinkedHashMap<>(), mount=new HashMap<>();
                    Map<Tracker,String> current=new HashMap<>();
                    Set<String> seen=new HashSet<>(), positions=new HashSet<>();
                    Map<String,Device> rows=new TreeMap<>();
                    Map<String,TrackerPosition> fixed=FixedImuPolicy.INSTANCE.getSlots();
                    if(fixed!=null)for(Map.Entry<String,TrackerPosition> e:fixed.entrySet())
                        rows.put(e.getKey(),new Device(e.getValue(),connectedBefore.contains(e.getKey())?1:0,-1));
                    boolean unique=true;
                    for(Tracker t:server.getAllTrackers()){
                        if(t.isInternal()||!t.isImu()||!(t.getDevice() instanceof UDPDevice))continue;
                        String mac=((UDPDevice)t.getDevice()).getHardwareIdentifier().toUpperCase(Locale.ROOT);
                        TrackerPosition pos=t.getTrackerPosition();
                        if(pos==null && fixed==null)continue;
                        if(fixed!=null && !fixed.containsKey(mac))continue;
                        TrackerPosition expected=fixed==null?pos:fixed.get(mac);
                        boolean online=expected==pos && t.getHasRotation() && t.getStatus().getSendData();
                        Float b=t.getBatteryLevel();
                        connectedBefore.add(mac);
                        if(!rows.containsKey(mac) || rows.get(mac).state!=2)
                            rows.put(mac,new Device(expected,online?2:1,b!=null&&b>=0&&b<=100?Math.round(b):-1));
                        if(!online)continue;
                        unique &= seen.add(mac) && positions.add(pos.name());
                        current.put(t,pos.name());raw.put(t,new Q(t.getRawRotation()));mount.put(t,new Q(t.getResetsHandler().getMountingOrientation()));
                    }
                    boolean bound=fixed!=null && validCount(fixed.size());
                    boolean complete=unique && validCount(raw.size()) && (fixed==null || (bound && seen.equals(fixed.keySet())));
                    String hint=fixed==null && !complete?"请连接五台设备并为每台分配不同部位。":fixed!=null && !bound?"请管理员先绑定五个不同部位。":complete?"":"五台设备全部在线后即可开始。";
                    runOnUiThread(()->{if(visible&&generation==token){pending=false;sample(raw,mount,current,complete,rows,hint);}});
                }catch(RuntimeException e){runOnUiThread(()->{if(visible&&generation==token){pending=false;unavailable();}});}
            });
        }catch(RuntimeException e){pending=false;unavailable();}
    }
    void unavailable(){if(stage!=Stage.CHECK)fail("追踪服务已中断，请检查设备。","lost");ready=false;next.setEnabled(false);showDevices(Collections.emptyMap(),0,"等待追踪服务…");}
    void sample(Map<Tracker,Q> raw, Map<Tracker,Q> mounts, Map<Tracker,String> current, boolean complete,Map<String,Device> rows,String hint){
        if(stage==Stage.DONE)return;
        if(stage==Stage.CHECK){
            roles.clear();roles.putAll(current);ready=complete;next.setEnabled(ready);
            showDevices(rows,raw.size(),hint);return;
        }
        if(!complete||!roles.equals(current)){fail("连接或佩戴部位已变化。","lost");return;}
        if(countingDown && player!=null){
            prompt.setText("请就位 · "+Math.max(1,5-player.getCurrentPosition()/1000)+" 秒");
            return;
        }
        if(!collecting)return;
        long now=SystemClock.elapsedRealtime();
        if(anchors.isEmpty()){anchors.putAll(raw);firstSample=now;play("hold",()->{});if(stage==Stage.CHECK)return;}
        else if(now-lastSample>650){retry("采样中断",false);return;}
        lastSample=now;prompt.setText("请保持不动");
        for(Tracker t:raw.keySet()){
            Q q=raw.get(t),a=anchors.get(t);
            if(q.mul(a.inv()).angle()>6){retry("采样期间姿势变动",false);return;}
            double sign=q.w*a.w+q.x*a.x+q.y*a.y+q.z*a.z<0?-1:1;
            double[] s=sums.computeIfAbsent(t,k->new double[4]);
            s[0]+=sign*q.w;s[1]+=sign*q.x;s[2]+=sign*q.y;s[3]+=sign*q.z;
        }
        if(now-firstSample<2000)return;
        Map<Tracker,SupinePose.Fit> fits=new HashMap<>();
        for(Tracker t:raw.keySet()){
            double[] s=sums.get(t);Q mean=new Q(s[0],s[1],s[2],s[3]);
            if(stage==Stage.FIRST)flat.put(t,mean);
            else try{fits.put(t,SupinePose.fit(current.get(t),flat.get(t),mean,mounts.get(t)));}catch(IllegalArgumentException ex){retry(ex.getMessage(),true);return;}
        }
        if(stage==Stage.FIRST){stage=Stage.SECOND;retries=0;instruct(false);return;}
        SupinePose.active=Collections.unmodifiableMap(fits);
        stage=Stage.DONE;phase.setText("动作 2 / 2 · 已完成");
        title.setText("卧姿校准完成");prompt.setText("可以放下双臂，放松双腿。");
        completed=true;
        play("done",()->{setResult(RESULT_OK);finish();});
    }
}
