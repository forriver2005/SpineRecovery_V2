using MetaSpine.UI;
using UnityEngine;
using UnityEngine.UI;
using UnityEngine.SceneManagement;
using UnityEngine.EventSystems;

namespace CrunchBloom
{
    public sealed class BloomLesson : MonoBehaviour
    {
        public GameObject artwork;
        public TMPro.TMP_FontAsset font;
        public AudioClip music;
        GameWorkoutScene owner;
        Canvas canvas;
        Camera view;
        RenderTexture target;
        SvgTrack[] tracks;
        SvgFrames[] frames;
        float clock;
        bool closed;
        const float Duration = 42.25f;

        internal static void Open(GameWorkoutScene host, BloomLesson template)
        {
            var lesson = Instantiate(template);
            lesson.owner = host;
            host.Lesson = lesson;
        }

        void Start()
        {
            if (!EventSystem.current)
                new GameObject("Lesson input", typeof(EventSystem), typeof(StandaloneInputModule));
            canvas = owner ? TutorialUI.LessonCanvas(owner,"Bloom lesson") :
                TutorialUI.Canvas("Bloom lesson",15100,new Vector2(1688,780));
            if (!owner && music)
            {
                var audio = canvas.gameObject.AddComponent<AudioSource>();
                audio.clip = music;
                audio.loop = true;
                audio.Play();
            }
            var backdrop = TutorialUI.Box(canvas.transform,"Background",Vector2.zero,Vector2.zero,new Color32(12,14,46,255));
            backdrop.anchorMin = Vector2.zero;
            backdrop.anchorMax = Vector2.one;
            view = new GameObject("Bloom tutorial camera",typeof(Camera)).GetComponent<Camera>();
            view.transform.SetParent(transform,false);
            view.transform.localPosition = Vector3.back * 10;
            view.orthographic = true;
            view.orthographicSize = 1.95f;
            view.cullingMask = 1 << 29;
            view.clearFlags = CameraClearFlags.SolidColor;
            view.backgroundColor = new Color32(12,14,46,255);
            target = new RenderTexture(1688,780,24);
            view.targetTexture = target;
            view.aspect = 1688f / 780;
            var raw = new GameObject("Demonstration",typeof(RectTransform),typeof(RawImage)).GetComponent<RawImage>();
            raw.transform.SetParent(canvas.transform,false);
            raw.rectTransform.sizeDelta = new Vector2(1688,780);
            raw.texture = target;
            var back = TutorialUI.Button(canvas.transform,font,"返回",new Vector2(-738,327),new Vector2(150,72),Close,28);
            GameScreens.StyleButton(back);
            tracks = artwork.GetComponentsInChildren<SvgTrack>();
            frames = artwork.GetComponentsInChildren<SvgFrames>();
            foreach(var track in tracks) track.enabled = false;
            foreach(var frame in frames) frame.enabled = false;
            Sample(0);
        }

        void Sample(float time)
        {
            foreach (var track in tracks) track.Evaluate(time);
            foreach (var frame in frames) frame.Evaluate(time);
        }

        void Update()
        {
            if (Input.GetKeyDown(KeyCode.Escape) || (owner && !owner.IsMenuVisible && !owner.IsPaused))
            { Close(); return; }
            clock += Time.unscaledDeltaTime;
            if (clock >= Duration) { Close(); return; }
            Sample(clock);
        }

        void Close()
        {
            if (closed) return;
            closed = true;
            if (owner) Destroy(gameObject);
            else SceneManager.LoadScene("Crunch_Bloom");
        }

        void OnDestroy()
        {
            if (owner && owner.Lesson == this) owner.Lesson = null;
            if (canvas) Destroy(canvas.gameObject);
            if (view) view.targetTexture = null;
            if (target) { target.Release(); Destroy(target); }
        }
    }
}
