using TaikoNight;
using UnityEngine;
using TMPro;
using UnityEngine.UI;

namespace CrunchBloom
{
    // A read-only presentation of the existing crunch session.
    [DefaultExecutionOrder(31100)]
    public sealed class BloomGame : MonoBehaviour
    {
        public TaikoNightActionRuntime game;
        public BloomLesson lesson;
        public GameObject artwork;
        public Sprite progressRing;
        CrunchHoldScorer scorer;
        SvgTrack[] tracks;
        TMP_Text counter, goal, cue;
        float starTime;
        SvgTrack[] stars, ambience;
        Canvas overlay;
        float elapsed, lastTime, visualTime, startFall, held, peak;
        bool falling, fast, wasTracked;
        int repetition = -1;
        Transform garden, earned;
        Image progress;
        SvgTrack[] spawn;
        float spawnTime;
        int flowers;
        bool resolved;

        void Start()
        {
            game.taikoRoot.SetActive(false);
            scorer = game.recorder.UserAnimator.GetComponent<CrunchHoldScorer>();
            // The design starts mid-set. Keep its spawn animation as a template only.
            garden = artwork.transform.Find("DesignOrigin (0,0)/花园");
            garden.Find("cb_020").gameObject.SetActive(false);
            garden.gameObject.SetActive(false);
            earned = new GameObject("Earned lotuses").transform;
            earned.SetParent(garden.parent, false);
            tracks = artwork.GetComponentsInChildren<SvgTrack>();
            foreach (var track in tracks) track.enabled = false;
            stars = System.Array.FindAll(tracks,t => t.name.StartsWith("bbStar"));
            ambience = System.Array.FindAll(tracks,t => t.period != 21f);
            tracks = System.Array.FindAll(tracks,t => !t.name.StartsWith("bbStar") && t.period == 21f);
            overlay = TutorialUI.Canvas("Bloom feedback",2199,new Vector2(1688,780));
            var ring = TutorialUI.Box(overlay.transform,"Counter",new Vector2(0,322),Vector2.one*94,Color.white);
            var image = ring.GetComponent<Image>();
            image.sprite = artwork.transform.Find("DesignOrigin (0,0)/次数").GetComponentInChildren<SpriteRenderer>(true).sprite;
            image.preserveAspect = true;
            image.raycastTarget = false;
            progress = TutorialUI.Box(ring, "Progress", Vector2.zero, Vector2.one * 74,
                new Color32(202, 196, 255, 255)).GetComponent<Image>();
            progress.sprite = progressRing;
            progress.type = Image.Type.Filled;
            progress.fillMethod = Image.FillMethod.Radial360;
            progress.fillOrigin = (int)Image.Origin360.Top;
            progress.fillAmount = 0;
            progress.raycastTarget = false;
            counter = TutorialUI.Text(ring,game.font,"",Vector2.zero,new Vector2(68,60),35);
            counter.enableAutoSizing = true;
            counter.fontSizeMin = 20;
            goal = TutorialUI.Text(ring,game.font,"",new Vector2(97,0),new Vector2(110,50),24);
            goal.alignment = TextAlignmentOptions.Left;
            cue = TutorialUI.Text(overlay.transform,game.font,"",new Vector2(0,245),new Vector2(580,56),31);
            Draw(0,0);
        }

        void LateUpdate()
        {
            bool active = game.IsRunning;
            overlay.gameObject.SetActive(active);
            if (!active)
            {
                if (repetition >= 0)
                {
                    foreach (Transform flower in earned) Destroy(flower.gameObject);
                    progress.fillAmount = 0;
                    spawn = null;
                    flowers = 0;
                    elapsed = 0;
                }
                repetition = -1;
                Draw(0,0);
                return;
            }
            if (TaikoNightPracticeClock.IsPaused) return;
            progress.fillAmount = Mathf.MoveTowards(progress.fillAmount, (float)flowers / game.RepetitionCount,
                2.5f * Time.deltaTime / game.RepetitionCount);
            if (game.CompletedRepetitions != repetition)
            {
                repetition = game.CompletedRepetitions;
                held = peak = visualTime = starTime = 0;
                lastTime = game.ActiveSeconds;
                falling = fast = wasTracked = resolved = false;
                counter.text = flowers.ToString();
                goal.text = "/ " + game.RepetitionCount;
            }

            float dt = game.ActiveSeconds - lastTime;
            lastTime = game.ActiveSeconds;
            if (spawn != null)
            {
                spawnTime += dt;
                foreach (var track in spawn) track.Evaluate(10f + Mathf.Min(spawnTime, 1.2f));
                if (spawnTime >= 1.2f) spawn = null;
            }
            if (!scorer.TrackingAvailable)
            {
                wasTracked = false;
                cue.text = "等待动作数据";
                return;
            }
            if (!wasTracked) startFall = elapsed;
            wasTracked = true;
            elapsed += dt;
            float curl = Mathf.Clamp01(scorer.CurrentProgress);
            float fraction = Mathf.Clamp01(scorer.ValidHoldSeconds / Mathf.Max(.01f,scorer.TargetHoldSeconds));
            Follow(scorer.Phase, curl, fraction, dt);
            if (!resolved && game.CurrentRoundHit)
            {
                resolved = true;
                if (!fast) GrowLotus();
            }
        }

        void GrowLotus()
        {
            var flower = Instantiate(garden, earned, false);
            flower.name = "Earned lotus";
            // Fill pairs from the centre out, leaving room for the coach on the right.
            int pair = flowers / 2;
            float side = flowers % 2 == 0 ? -1f : 1f;
            int columns = Mathf.Clamp((game.RepetitionCount + 3) / 4, 2, 10);
            float spacing = Mathf.Min(.57f, 1.07f / (columns - 1));
            float scale = Mathf.Min(pair == 0 ? 1f : .72f, spacing / .55f);
            float x = 4.22f + side * (1.04f + (pair % columns) * spacing);
            float y = -2.905f + (pair % 2) * .07f - (pair / columns) * .32f * scale;
            flower.localScale = Vector3.one * scale;
            flower.localPosition = new Vector3(x - 5.26f * scale, y + 2.905f * scale, 0);
            flower.gameObject.SetActive(true);
            spawn = flower.GetComponentsInChildren<SvgTrack>();
            spawnTime = 0;
            foreach (var track in spawn)
            {
                track.enabled = false;
                track.Evaluate(10f);
            }
            counter.text = (++flowers).ToString();
        }

        void Follow(HipThrustPhase phase, float curl, float fraction, float dt)
        {
            if (!falling && phase != HipThrustPhase.WaitingForRaise)
            {
                peak = Mathf.Max(peak,curl);
                if (peak >= scorer.HoldEntryProgress && curl < peak * .88f)
                {
                    falling = true;
                    startFall = elapsed;
                }
            }
            if (!falling && (phase == HipThrustPhase.Raising || phase == HipThrustPhase.Holding))
            {
                falling = fast = false;
                bool high = curl >= .85f;
                if (high && fraction > 0) starTime += dt;
                held = Mathf.Min(fraction,starTime / 2.8f);
                visualTime = high ? 2.35f : 1f + 1.3f * (curl / .85f);
                cue.text = high ? "保持" : "卷起";
            }
            else if (phase == HipThrustPhase.Lowering || falling)
            {
                if (!falling) { startFall = elapsed; falling = true; }
                float seconds = elapsed - startFall;
                // The board's fast example takes 1.8 s rather than 5 s. Scale
                // the visual threshold to the recorded return, never to a score.
                float open = phase == HipThrustPhase.WaitingForRaise ? 1f : 1f - curl / Mathf.Max(.01f,peak);
                if (open >= .8f && seconds < game.PhaseSeconds.z * .36f) fast = true;
                visualTime = fast ? 15.5f + 1.9f * open : 5f + 5.1f * open;
                cue.text = fast ? "放得太快" : open < .99f ? "慢慢放下" : "";
            }
            else { cue.text = ""; visualTime = 0; }
            Draw(visualTime, held);
        }

        void Draw(float time, float valid)
        {
            foreach (var t in tracks) t.Evaluate(time);
            foreach (var t in ambience) t.Evaluate(elapsed);
            foreach (var t in stars)
                t.Evaluate(falling && valid >= 1f ? time : 2.35f + 2.55f * valid);
        }

        void OnDestroy()
        {
            if (overlay) Destroy(overlay.gameObject);
        }
    }
}
