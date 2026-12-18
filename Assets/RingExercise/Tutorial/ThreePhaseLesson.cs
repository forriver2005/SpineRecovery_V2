using UnityEngine;
using UnityEngine.UI;
using TMPro;
using MetaSpine.UI;

namespace RingExercise
{
    [DefaultExecutionOrder(500)]
    public sealed class ThreePhaseLesson : MonoBehaviour
    {
        internal enum Round { Watch, Ready, Try, Result }
        internal Round Current { get; private set; }
        internal bool Completed { get; private set; }
        GameWorkoutScene owner;
        RingExerciseChart chart;
        RingExerciseTutorial guide;
        BridgeWave.CurveLessonCoach coach;
        GameObject art;
        Canvas canvas;
        LessonCountdown countdown;
        Camera cameraView;
        RenderTexture target;
        TMP_Text cue;
        Button replay, practice;
        string key;
        bool closed, suspended, beganLow, returned;
        float clock, held, gap;
        int side;
        bool[] success = new bool[2];
        bool Pair => key == "BirdDog" || key == "DeadBug";
        internal static string Key(string scene) => scene switch
        {
            "SideBridge_RingBridge_Hold30" or "SideBridgeRight_RingBridge_Hold30" => "SidePlank",
            "HipThrust_RingBridge_Hold30" => "HipThrust",
            "BirdDog_RingC_ThreePhaseHold" => "BirdDog",
            "DeadBug_RingC_ThreePhaseHold" => "DeadBug",
            "Crunch_RingBridge_Hold30" => "Crunch",
            "LyingCat_RingBridge_Hold30" => "Cat",
            _ => null
        };

        internal static void Open(GameWorkoutScene game)
        {
            var lesson = game.gameObject.AddComponent<ThreePhaseLesson>();
            game.Lesson = lesson;
            lesson.owner = game;
            lesson.key = Key(game.gameObject.scene.name);
            lesson.Build();
            lesson.Watch();
        }

        void Build()
        {
            chart = Instantiate(Resources.Load<RingExerciseChart>("ThreePhase/RingC_" + key));
            art = chart.gameObject;
            art.transform.position = new Vector3(-1400,-1400,0);
            guide = new GameObject("Guide").AddComponent<RingExerciseTutorial>();
            guide.transform.SetParent(chart.transform,false);
            guide.Build(key);
            foreach (Transform t in art.GetComponentsInChildren<Transform>(true)) t.gameObject.layer=29;
            cameraView = new GameObject("Hold lesson camera").AddComponent<Camera>();
            cameraView.transform.SetParent(chart.transform,false);
            cameraView.transform.localPosition = Vector3.back*10f;
            cameraView.orthographic = true;
            cameraView.orthographicSize = 1.95f;
            cameraView.aspect = 844f/390;
            cameraView.cullingMask = 1<<29;
            cameraView.clearFlags = CameraClearFlags.SolidColor;
            target = new RenderTexture(1688,780,16);
            cameraView.targetTexture = target;

            canvas = TutorialUI.LessonCanvas(owner,"Three phase practice");
            var bg = TutorialUI.Box(canvas.transform,"Backdrop",Vector2.zero,Vector2.zero,new Color32(13,15,49,255));
            bg.anchorMin=Vector2.zero; bg.anchorMax=Vector2.one;
            var raw = new GameObject("Board",typeof(RectTransform),typeof(RawImage)).GetComponent<RawImage>();
            raw.transform.SetParent(canvas.transform,false);
            raw.rectTransform.sizeDelta = new Vector2(1688,780);
            raw.texture=target;
            raw.raycastTarget=false;
            coach = new BridgeWave.CurveLessonCoach(owner,canvas.transform);
            ButtonAt("返回",-733,326,146,Close);
            Label(GameScreens.Title(owner),610,326,456,30);
            cue = Label("", -566,-94,482,32);
            replay=ButtonAt("再看一次",-684,-214,202,Watch);
            practice=ButtonAt("我来试试",-456,-214,210,Try);
            practice.image.color=MetaSpineTheme.Primary;
            countdown = new LessonCountdown(canvas,owner.font);
        }

        TMP_Text Label(string value,float x,float y,float width,float size)
        {
            var label=TutorialUI.Text(canvas.transform,owner.font,value,new Vector2(x,y),new Vector2(width,100),size);
            label.enableAutoSizing=true; label.fontSizeMax=size; label.fontSizeMin=21;
            label.enableWordWrapping=false;
            return label;
        }
        Button ButtonAt(string label,float x,float y,float width,UnityEngine.Events.UnityAction task)
        {
            var button=TutorialUI.Button(canvas.transform,owner.font,label,new Vector2(x,y),new Vector2(width,74),task,28);
            GameScreens.StyleButton(button);
            button.image.pixelsPerUnitMultiplier=3.5f;
            return button;
        }
        void Controls(bool value)
        {
            replay.gameObject.SetActive(value);
            practice.gameObject.SetActive(value);
            practice.GetComponentInChildren<TMP_Text>(true).text=Current==Round.Result?"再试一次":"我来试试";
        }
        void Watch()
        {
            countdown.Reset();
            clock=0;side=0;
            Completed=false;
            Current=Round.Watch;
            Controls(false);
            cue.text="先看示范";
            Draw(guide.Sample(0));
        }

        bool Fresh => owner.FiveImuReady && owner.scorer.HasCurrentUserInput;

        void Try()
        {
            success[0]=success[1]=false;
            Completed=false;
            BeginSide(0);
        }

        void BeginSide(int index)
        {
            side=index;
            clock=held=gap=0;
            beganLow=returned=false;
            Controls(false);
            Current=Round.Ready;
            guide.Highlight(-1,0);
            cue.text="请先完成传感器准备";
            reference=null;
            Draw(0);
        }

        void Update()
        {
            if(closed)return;
            if(Input.GetKeyDown(KeyCode.Escape)||(!owner.IsMenuVisible&&!owner.IsPaused)){Close();return;}
            if(!suspended)Advance(Time.unscaledDeltaTime);
        }

        void Advance(float dt)
        {
            if(Current==Round.Result)return;
            if(Current==Round.Watch)
            {
                clock=Mathf.Min(guide.Period,clock+dt);
                Draw(guide.Sample(clock));
                if(clock>=guide.Period)Try();
                return;
            }
            if(Current==Round.Ready)
            {
                if(!Fresh){
                    countdown.Reset();
                    cue.text="请先完成传感器准备";
                    Controls(true);
                    return;
                }
                Controls(false);
                cue.text="";
                if(side==0 && !countdown.Finished(dt))return;
                reference=new PracticePose(owner,coach,chart,side);
                Current=Round.Try;
                return;
            }
            clock+=dt;
            float t=clock-.85f;
            Draw(t);
            int phase=t<.5f||t>=6.5f?-1:t<2?0:t<5?1:2;
            guide.Highlight(phase,clock);
            bool fresh=Fresh;
            float progress=fresh?reference.Progress():-1;
            if(t<1.4f && progress>=0 && progress<.32f)beganLow=true;
            if(t>=2f && t<5f)
            {
                if(progress>=.7f){held+=dt;gap=0;}
                else {gap+=dt;if(gap>.18f)held=0;}
            }
            if(t>=5.7f && progress>=0 && progress<.32f)returned=true;
            cue.text=!fresh?"请检查传感器连接":
                t<.5f? (side==0?"准备好起始姿势":"换另一侧"):
                t<2f?LiftHint():
                t<5f? (progress>=.7f?"稳住，等光点走完":"跟着教练调整姿势"):
                "跟着教练"+chart.sections[2].name;
            if(t<7f)return;
            success[side]=beganLow&&returned&&held>=2.5f;
            if(Pair&&side==0){BeginSide(1);return;}
            Current=Round.Result;
            Completed=success[0]&&(!Pair||success[1]);
            cue.text=Completed?"练习完成！":!fresh?"请检查传感器连接":
                Pair&&success[0]!=success[1]?(success[0]?"再练右手和左腿":"再练左手和右腿"):
                !beganLow?"请从起始姿势开始":held<2.5f?"保持到金色光点走完":"记得回到起始姿势";
            Controls(true);
        }

        PracticePose reference;
        string LiftHint()
        {
            if (Pair) return side==0 ? "伸展左手和右腿" : "伸展右手和左腿";
            return "跟着光点"+chart.sections[0].name;
        }

        void Draw(float t)
        {
            var sample=new HipThrustPhaseTimeline.Sample{phase=-1,completedSeconds=Vector3.one*999};
            for(int j=0;j<3;j++)
            {
                var section=chart.sections[j];
                if(t>=section.end) sample.completedSeconds[j]=t-section.end;
                else if(t>=section.start)
                {
                    sample.phase=j;
                    sample.progress=Mathf.InverseLerp(section.start,section.end,t);
                    if(j==1)sample.holdSeconds=t-section.start;
                }
            }
            chart.Render(sample,t);
            chart.pose.flipX = key=="SidePlank" && owner.taiko.RuleScoring.sideBridge.RightSupport;
            coach.SampleHold(sample,chart.sections,t>=chart.sections[2].end,side);
        }

        void OnApplicationPause(bool value) => suspended=value;
        void OnDisable() => Close();
        internal void Close()
        {
            if(closed)return;
            closed=true;
            if(owner!=null&&owner.Lesson==this)owner.Lesson=null;
            coach?.Restore();
            if(canvas!=null){canvas.gameObject.SetActive(false);Destroy(canvas.gameObject);}
            if(cameraView!=null)cameraView.targetTexture=null;
            if(art!=null){art.SetActive(false);Destroy(art);}
            if(target!=null){target.Release();Destroy(target);}
            Destroy(this);
        }
    }
}
