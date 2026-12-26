using MetaSpine.UI;
using TMPro;
using UnityEngine;
using UnityEngine.UI;
using UnityEngine.Events;
using Object = UnityEngine.Object;

namespace RingTutorial
{
    internal sealed class LessonBoard
    {
        readonly Canvas canvas;
        readonly Transform art;
        readonly Camera camera;
        readonly RenderTexture buffer;
        readonly CssTrack[] tracks;
        readonly FlowDash[] streaks;
        readonly SpinForever spin;
        readonly SpriteRenderer note, mark, perfect, burst;
        readonly GameObject lane;
        readonly TMP_Text caption, detail, message, mode;
        readonly Image card, step;
        readonly TMP_Text number;
        readonly TMP_FontAsset font;
        readonly MetaSpineScreen theme;

        internal readonly LessonCountdown countdown;
        public LessonBoard(GameWorkoutScene game, string title, Texture coach, UnityAction close)
        {
            font = game.font;
            theme = Resources.Load<MetaSpineScreen>("MetaSpineGame/MS_Game_Ring");
            canvas = TutorialUI.LessonCanvas(game,"Limb practice");
            var bg = TutorialUI.Box(canvas.transform,"Backdrop",Vector2.zero,Vector2.zero,new Color32(13,15,49,255));
            bg.anchorMin = Vector2.zero; bg.anchorMax = Vector2.one;
            art = Object.Instantiate(Resources.Load<GameObject>("RingTutorial")).transform;
            art.position = new Vector3(-2200, -2200, 0);
            foreach (Transform child in art.GetComponentsInChildren<Transform>(true)) child.gameObject.layer = 29;
            var cameraGO = new GameObject("LessonCamera",typeof(Camera));
            camera = cameraGO.GetComponent<Camera>();
            camera.transform.SetParent(art,false);
            camera.transform.localPosition = Vector3.back * 10;
            camera.orthographic = true;
            camera.orthographicSize = 1.95f;
            camera.aspect = 844f/390;
            camera.cullingMask = 1 << 29;
            camera.clearFlags = CameraClearFlags.SolidColor;
            buffer = new RenderTexture(1688,780,16,RenderTextureFormat.ARGB32);
            camera.targetTexture = buffer;
            Raw("Lesson",buffer,0,0,1688,780);
            tracks = art.GetComponentsInChildren<CssTrack>();
            streaks = art.GetComponentsInChildren<FlowDash>();
            spin = art.GetComponentInChildren<SpinForever>();
            lane = art.Find("Notes_Hits/Lane_A").gameObject;
            note = lane.transform.Find("rs_glyph_A").GetComponent<SpriteRenderer>();
            mark = Sprite("Tutorial/rs_tut_ring2");
            perfect = Sprite("Notes_Hits/rs_perfect_A");
            perfect.sortingOrder = 59;
            Sprite("Notes_Hits/rs_burst_B").enabled = false;
            burst = Sprite("Notes_Hits/rs_burst_A");
            for (int i=1;i<=4;i++) Sprite("Tutorial/rs_tut_cap"+i).gameObject.SetActive(false);
            backdrop = art.Find("Background").GetComponentsInChildren<CssTrack>();
            ButtonAt("返回", -733, 324, 146, close);
            Label(title, 560, 327, 450, 45, 29);
            mode = Label("",0,330,340,54,30);
            mode.color = MetaSpineTheme.Mint;
            Panel("Coach",546,48,466,270,MetaSpineTheme.GlassStrong);
            Label("教练示范",546,143,390,48,27);
            Raw("Coach pose",coach,546,20,430,184);
            // Keep the four limb names readable even under the tutorial spotlight.
            Sprite("Ring/rs_detail").sortingOrder = 56;
            card = Panel("Cue",-516,-242,568,200,new Color32(29,30,72,253));
            step = Panel("Number",-748,-202,56,56,MetaSpineTheme.Pink);
            number = Label("",-748,-202,56,56,30);
            caption = Label("",-469,-202,455,58,33);
            detail = Label("",-469,-268,460,60,26);
            caption.alignment=detail.alignment=TextAlignmentOptions.Left;
            detail.color=MetaSpineTheme.TextSoft;
            message = Label("",-516,-242,540,88,32);
            countdown = new LessonCountdown(canvas,font);
        }

        SpriteRenderer Sprite(string path) => art.Find(path).GetComponent<SpriteRenderer>();
        TMP_Text Label(string text,float x,float y,float w,float h,float size)
        {
            var label = TutorialUI.Text(canvas.transform,font,text,new Vector2(x,y),new Vector2(w,h),size);
            label.enableWordWrapping = false;
            label.enableAutoSizing = true;
            label.fontSizeMax = size;
            label.fontSizeMin = size * .68f;
            return label;
        }

        Image Panel(string key,float x,float y,float w,float h,Color color)
        {
            var img = TutorialUI.Box(canvas.transform,key,new Vector2(x,y),new Vector2(w,h),color).GetComponent<Image>();
            img.sprite = theme.Find("CoachPanel").Find("Fill").GetComponent<Image>().sprite;
            img.type = Image.Type.Sliced;
            img.pixelsPerUnitMultiplier = 2;
            img.raycastTarget = false;
            return img;
        }

        Button ButtonAt(string value,float x,float y,float width,UnityAction action)
        {
            var button = TutorialUI.Button(canvas.transform,font,value,new Vector2(x,y),new Vector2(width,74),action,28);
            GameScreens.StyleButton(button);
            button.image.pixelsPerUnitMultiplier = 3.5f;
            return button;
        }

        void Raw(string key,Texture texture,float x,float y,float w,float h)
        {
            var img = new GameObject(key,typeof(RectTransform),typeof(RawImage)).GetComponent<RawImage>();
            img.transform.SetParent(canvas.transform,false);
            img.rectTransform.anchoredPosition = new Vector2(x,y);
            img.rectTransform.sizeDelta = new Vector2(w,h);
            img.raycastTarget = false;
            img.texture = texture;
        }

        public void ShowDemo()
        {
            exercise?.Hide();
            if (practiceHint != null) practiceHint.enabled = false;
            art.Find("Ring").gameObject.SetActive(true);
            art.Find("Notes_Hits").gameObject.SetActive(true);
            art.Find("Tutorial").gameObject.SetActive(true);
            card.enabled = true;
            mode.text = "先看示范";
        }

        public void ShowResult(string text)
        {
            card.enabled = true;
            practiceHint.enabled = false;
            mode.text = "";
            Message(text);
        }

        public void Message(string text)
        {
            caption.enabled = detail.enabled = number.enabled = step.enabled = false;
            message.enabled = true;
            message.text = text;
        }

        void Cue(int index, string title, string line)
        {
            caption.enabled = detail.enabled = number.enabled = step.enabled = true;
            message.enabled = false;
            number.text = index.ToString();
            caption.text = title;
            detail.text = line;
        }

        PracticeRing exercise;
        TMP_Text practiceHint;

        public void StartPractice(bool hold)
        {
            art.Find("Ring").gameObject.SetActive(false);
            art.Find("Notes_Hits").gameObject.SetActive(false);
            art.Find("Tutorial").gameObject.SetActive(false);
            if (exercise == null)
                exercise = new PracticeRing(art, mark, hold);
            exercise.Reset();
            caption.enabled = detail.enabled = number.enabled = step.enabled = message.enabled = card.enabled = false;
            if (practiceHint == null)
                practiceHint = Label("",546,-157,506,100,32);
            practiceHint.enabled = true;
        }

        public void PlayPair(int side, float clock, float flight, float elapsed, float duration,
            bool hand, bool foot, float handAge, float footAge, string help, int laneIndex = -1)
        {
            exercise.Draw(side,clock,flight,elapsed,duration,hand,foot,handAge,footAge,laneIndex);
              mode.text = side == 0 ? "跟练  1 / 2" : "换边  2 / 2";
            practiceHint.text = help;
            foreach (var track in backdrop) track.Sample(clock);
        }

        readonly CssTrack[] backdrop;
        public void DemoSingle(int index, string limb, string instruction, float clock, float flight,
            float elapsed, float duration, bool hold)
        {
            mode.text = "先看示范";
            practiceHint.enabled = false;
            card.enabled = true;
            bool hit = elapsed >= 0;
            exercise.Draw(0,clock,flight,elapsed,duration,hit,false,elapsed,-1,index);
            foreach (var track in backdrop) track.Sample(clock);
            if (elapsed >= duration) Message("跟着教练慢慢收回");
            else if (hold && elapsed >= .7f) Cue(3,"保持到拖尾走完",limb+"保持到位，再慢慢收回");
            else if (hit) Cue(2,"音符碰环时，动作要到位",limb+"到位，其他肢体保持不动");
            else Cue(1,"看音符所在的区域",instruction);
        }

        public void Demo(float clock, float flight, float sinceContact, float sinceHold,
            float sinceReturn, float impactAge, bool hold)
        {
            float t = sinceReturn >= 0 ? 11.3f + Mathf.Min(sinceReturn, 2f)
                : sinceContact < 0 ? clock
                : sinceHold < 0 || !hold ? 5.6f + sinceContact : 7.6f + sinceHold;
            float pulse = .5f + .5f * Mathf.Cos(clock * 8f);
            foreach (var track in tracks)
            {
                if (track.gameObject == perfect.gameObject || track.gameObject == burst.gameObject)
                    track.Sample(impactAge < 0 ? 0 : 5.6f + impactAge);
                else track.Sample(t);
            }
            foreach (var dash in streaks) dash.Sample(t);
            spin.Sample(t);
            lane.SetActive(sinceReturn < 0);
            if (sinceContact < 0)
            {
                SpriteAlpha.Set(mark, Mathf.Clamp01(clock / .2f) * (.6f + .35f * pulse));
                if (flight == 0) SpriteAlpha.Set(note,.52f + pulse*.48f);
            }
            else SpriteAlpha.Set(note,1f - Mathf.Clamp01((sinceContact-1.7f)/.14f));

            if (sinceReturn >= 0) Message("跟着教练收回");
            else if (hold && sinceHold >= 0) Cue(3,"拖尾还在，继续保持","等拖尾走完再收回");
            else if (sinceContact >= 0) Cue(2,"音符碰环时，动作要到位","左手和右腿同时伸展到位");
            else Cue(1,"音符出现，跟着教练伸展","这次练左手和右腿");
        }

        public void Dispose()
        {
            if (canvas != null)
            {
                canvas.gameObject.SetActive(false);
                Object.Destroy(canvas.gameObject);
            }
            if (camera != null) camera.targetTexture = null;
            if (art != null)
            {
                art.gameObject.SetActive(false);
                Object.Destroy(art.gameObject);
            }
            buffer.Release();
            Object.Destroy(buffer);
        }
    }
}
