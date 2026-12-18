using MetaSpine.UI;
using TMPro;
using UnityEngine;
using UnityEngine.UI;

// Non-scoring demonstration for the two action drums. Uses the actual track sprites.
public sealed class DrumLesson : MonoBehaviour
{
    GameWorkoutScene owner;
    Canvas canvas;
    Sprite[] poses;
    Image pose, up, down, judge;
    TMP_Text prompt;
    Button replay;
    bool crunch;
    float clock;

    internal static void Open(GameWorkoutScene game)
    {
        var lesson = game.gameObject.AddComponent<DrumLesson>();
        game.Lesson = lesson;
        lesson.owner = game;
        lesson.Build();
    }

    void Build()
    {
        crunch = owner.taikoNightAction.actionKind == TaikoNight.TaikoNightActionKind.Crunch;
        var chart = owner.taikoNightAction.taikoRoot.GetComponentInChildren<TaikoNight.TaikoNightChart>(true);
        poses = Resources.Load<RingExercise.RingExerciseChart>(
            "ThreePhase/RingC_" + (crunch ? "Crunch" : "Cat")).poseFrames;
        canvas = TutorialUI.LessonCanvas(owner,"Drum practice");
        var sky = TutorialUI.Box(canvas.transform,"Sky",Vector2.zero,Vector2.zero,Color.white);
        sky.anchorMin = Vector2.zero;
        sky.anchorMax = Vector2.one;
        sky.GetComponent<Image>().sprite = Resources.Load<MetaSpineScreen>("MetaSpineGame/MS_Game_Start")
            .Get<Image>("Background").sprite;
        var back = TutorialUI.Button(canvas.transform,owner.font,"返回",new Vector2(-727,320),new Vector2(152,72),Close,28);
        GameScreens.StyleButton(back);
        TutorialUI.Text(canvas.transform,owner.font,GameScreens.Title(owner),new Vector2(0,321),new Vector2(840,72),38);
        pose = Picture(poses[0],new Vector2(0,108),new Vector2(478,270));
        TutorialUI.Box(canvas.transform,"Track",new Vector2(222,-100),new Vector2(980,10),MetaSpineTheme.Lavender);
        judge = Picture(chart.judge.GetComponent<SpriteRenderer>().sprite,new Vector2(-220,-100),Vector2.one*162);
        up = Picture(chart.strip.Find("Lift0").GetComponent<SpriteRenderer>().sprite,Vector2.zero,Vector2.one*132);
        down = Picture(chart.strip.Find("Lower0").GetComponent<SpriteRenderer>().sprite,Vector2.zero,Vector2.one*132);
        prompt = TutorialUI.Text(canvas.transform,owner.font,"",new Vector2(0,-265),new Vector2(1080,90),38);
        replay = TutorialUI.Button(canvas.transform,owner.font,"再看一次",new Vector2(0,-265),new Vector2(280,80),Play,32);
        GameScreens.StyleButton(replay);
        Play();
    }

    Image Picture(Sprite sprite,Vector2 at,Vector2 size)
    {
        var img=TutorialUI.Box(canvas.transform,"示范",at,size,Color.white).GetComponent<Image>();
        img.sprite=sprite;
        img.preserveAspect=true;
        img.raycastTarget=false;
        return img;
    }

    void Play()
    {
        clock=0;
        replay.gameObject.SetActive(false);
        prompt.enabled=true;
    }

    void Update()
    {
        if(Input.GetKeyDown(KeyCode.Escape)||(!owner.IsMenuVisible&&!owner.IsPaused)){Close();return;}
        if(clock>=11f)return;
        clock+=Time.unscaledDeltaTime;
        float lift=Mathf.Clamp01((clock-1f)/3f);
        float lower=Mathf.Clamp01((clock-6f)/3f);
        up.rectTransform.anchoredPosition=new Vector2(220-440*lift,-100);
        down.rectTransform.anchoredPosition=new Vector2(660-440*(lift+lower),-100);
        up.enabled=clock<4.6f;
        down.enabled=clock<9.6f;
        float height=Mathf.SmoothStep(0,1,lift)-Mathf.SmoothStep(0,1,lower);
        pose.sprite=poses[Mathf.RoundToInt(height*(poses.Length-1))];
        judge.rectTransform.localScale=Vector3.one*(1+.12f*Mathf.Sin(clock*7));
        prompt.text=clock<4 ? (crunch?"粉色箭头到鼓心时，卷起到位":"粉色箭头到鼓心时，拱背到位") :
            clock<6 ? "稳住，等蓝色箭头" : clock<9.6f ? (crunch?"跟着蓝色箭头慢慢放下":"跟着蓝色箭头慢慢还原") : "完成一轮";
        if(clock>=11f){prompt.enabled=false;replay.gameObject.SetActive(true);}
    }

    void OnDisable() => Close();
    void Close()
    {
        if (owner != null && owner.Lesson == this) owner.Lesson = null;
        if (canvas != null){canvas.gameObject.SetActive(false);Destroy(canvas.gameObject);}
        if (enabled) Destroy(this);
    }
}
