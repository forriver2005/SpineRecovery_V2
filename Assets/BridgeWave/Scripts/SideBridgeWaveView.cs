using UnityEngine;

namespace BridgeWave
{
    // Render the existing side-bridge clock and measurement. The hip-bridge
    // session, input calibration and closest-point judgement are not used here.
    internal sealed class SideBridgeWaveView : MonoBehaviour
    {
        BridgeWaveGame wave;
        HipThrustTaikoController transport;
        HipThrustHold30Timeline timeline;
        BridgeWaveTrack track;
        bool lastHit;
        bool trackingExpert;

        // The scorer must report landings immediately. Only the displayed ball
        // bridges abrupt changes at the low-position and repetition boundaries.
        internal static float FollowHeight(float previous, float target, float seconds)
            => seconds > 0f && seconds < .2f
                ? Mathf.MoveTowards(previous, target, 4f * seconds) : target;

        internal static SideBridgeWaveView Install(HipThrustRingBridgeView owner, Material material)
        {
            var parent = owner.artwork.transform;
            foreach (Transform part in parent) part.gameObject.SetActive(false);
            var wave = Instantiate(Resources.Load<BridgeWaveGame>("SideBridgeWave"), parent, false);
            wave.enabled = false; // Draw only after the side-bridge transport samples a frame.
            foreach (var node in wave.GetComponentsInChildren<Transform>(true))
                node.gameObject.layer = parent.gameObject.layer;
            foreach (var sprite in wave.GetComponentsInChildren<SpriteRenderer>(true))
                sprite.sharedMaterial = material;
            wave.viewOrigin = parent.position;
            var view = owner.gameObject.AddComponent<SideBridgeWaveView>();
            view.wave = wave;
            view.transport = owner.transport;
            view.track = ScriptableObject.CreateInstance<BridgeWaveTrack>();
            wave.standardTrack = view.track;
            wave.trackRight = 610f;
            wave.PrepareTrack(.08f);
            view.Background = wave.transform.Find("Background/bw_bg").GetComponent<SpriteRenderer>();
            view.Background.transform.parent.SetParent(parent, false);
            return view;
        }

        internal SpriteRenderer Background { get; private set; }

        void Bind(HipThrustHold30Timeline source)
        {
            timeline = source;
            var reps = source.Repetitions;
            track.cycles = new BridgeWaveTrack.Cycle[reps.Length];
            track.recordedStarts = new float[reps.Length];
            for (int i = 0; i < reps.Length; ++i)
            {
                var rep = reps[i];
                track.recordedStarts[i] = (float)rep.start;
                track.cycles[i] = new BridgeWaveTrack.Cycle
                {
                    liftSeconds = (float)(rep.top - rep.start),
                    holdSeconds = (float)(rep.lower - rep.top),
                    lowerSeconds = (float)(rep.end - rep.lower)
                };
            }
            wave.totalCount = reps.Length;
            wave.ResetFeedback();
            lastHit = false;
            trackingExpert = false;
        }

        internal void Render()
        {
            var source = transport.Hold30Timeline;
            if (!transport.IsRunning || source == null || source.Repetitions.Length == 0)
            {
                timeline = null;
                wave.gameObject.SetActive(false);
                return;
            }
            if (transport.IsPaused) { trackingExpert = false; return; }
            if (source != timeline) Bind(source);
            wave.gameObject.SetActive(true);
            wave.presentationTime = (float)transport.Elapsed;
            var scoring = transport.RuleScoring;
            wave.judging = scoring.InputFresh && scoring.HasMeasurement;
            float height = wave.judging ? Mathf.Clamp01(scoring.Progress) : 0;
            bool expert = wave.judging && scoring.sideBridge.PostureReady &&
                FiveImuVmcSession.ForScene(gameObject.scene)?.HasGrounding == true;
            wave.height = expert && trackingExpert
                ? FollowHeight(wave.height, height, Time.unscaledDeltaTime) : height;
            trackingExpert = expert;
            var holding = wave.PhaseAt(wave.presentationTime) == BridgeWaveGame.Phase.Hold;
            wave.inTrack = wave.judging && (holding
                ? scoring.sideBridge.Rule.HoldingCorrectly
                : scoring.MatchesSideBridgeCoach());
            if (!lastHit && wave.inTrack) wave.PulseHit();
            lastHit = wave.inTrack;
            wave.RenderTrack();
        }

        void OnDestroy()
        {
            if (track != null) Destroy(track);
        }
    }
}
