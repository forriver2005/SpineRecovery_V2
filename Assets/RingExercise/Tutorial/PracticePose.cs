using UnityEngine;

namespace RingExercise
{
    // Compare the two recorded endpoints on the user's own avatar. No game
    // scorer is started and sampling restores every joint before returning.
    internal sealed class PracticePose
    {
        readonly Animator user;
        readonly SideBridgePoseGeometry.SupportSide? support;
        readonly Vector3 start, delta;
        readonly string key;
        readonly int side;

        public PracticePose(GameWorkoutScene owner, BridgeWave.CurveLessonCoach coach,
            RingExerciseChart chart, int side)
        {
            this.side = side;
            user = owner.scorer.UserAnimator;
            key = ThreePhaseLesson.Key(owner.gameObject.scene.name);
            if (key == "SidePlank") support = owner.taiko.RuleScoring.sideBridge.SupportSide;
            using var reference = new PatientPoseReference(coach.Rig,user);
            Vector3 Sample(int phase)
            {
                coach.SampleHold(new HipThrustPhaseTimeline.Sample {phase=phase},chart.sections,false,side);
                reference.Apply();
                Measure(out var value);
                return value;
            }
            start = Sample(-1);
            delta = Sample(1) - start;
            coach.SampleHold(new HipThrustPhaseTimeline.Sample {phase=-1},chart.sections,false,side);
        }

        bool Measure(out Vector3 value)
        {
            value = default;
            if (support.HasValue)
            {
                if (!SideBridgePoseGeometry.TryMeasure(user,support.Value,out var pose)) return false;
                value.x = pose.lift;
                return support.Value == SideBridgePoseGeometry.SupportSide.Right ? pose.IsRightSupport : pose.IsLeftSupport;
            }
            if (key == "HipThrust")
            {
                if (!BridgeWave.BridgeWaveHeightInput.TryHeight(user,out var h)) return false;
                value.x = h;
                return true;
            }
            if (key == "Crunch")
            {
                if (!CrunchPose.TryCapture(user,out var p)) return false;
                value.x = p.Lift;
                // The game-only CrunchPose stores the average, but both legs must be supported.
                bool Supported(HumanBodyBones thigh, HumanBodyBones knee, HumanBodyBones foot)
                {
                    var joint = Joint(knee);
                    float angle = Vector3.Angle(Joint(thigh)-joint, Joint(foot)-joint);
                    return angle >= 35f && angle <= 170f;
                }
                return Mathf.Abs(p.Lift) < .96f &&
                    Supported(HumanBodyBones.LeftUpperLeg, HumanBodyBones.LeftLowerLeg, HumanBodyBones.LeftFoot) &&
                    Supported(HumanBodyBones.RightUpperLeg, HumanBodyBones.RightLowerLeg, HumanBodyBones.RightFoot);
            }
            if (key == "Cat")
            {
                if (!LyingCatPose.TryCapture(user,out var p)) return false;
                value = new Vector3(p.SpineBend,p.ChestBend,0);
                return p.Supported;
            }
            Vector3 Joint(HumanBodyBones bone) => user.GetBoneTransform(bone).position;
            var hips = Joint(HumanBodyBones.Hips);
            var shoulder = Joint(side==0 ? HumanBodyBones.LeftUpperArm : HumanBodyBones.RightUpperArm);
            var hand = Joint(side==0 ? HumanBodyBones.LeftHand : HumanBodyBones.RightHand);
            var foot = Joint(side==0 ? HumanBodyBones.RightFoot : HumanBodyBones.LeftFoot);
            var axis = (shoulder-hips).normalized;
            value.x = Vector3.Dot(hand-shoulder,axis);
            value.y = Vector3.Dot(hips-foot,axis);
            return true;
        }

        public float Progress()
        {
            if (!Measure(out var value) || delta.sqrMagnitude < .000001f) return -1;
            if (key=="BirdDog" || key=="DeadBug")
            {
                if (Mathf.Abs(delta.x)<.001f || Mathf.Abs(delta.y)<.001f) return -1;
                return Mathf.Min(Mathf.InverseLerp(start.x,start.x+delta.x,value.x),
                    Mathf.InverseLerp(start.y,start.y+delta.y,value.y));
            }
            return Mathf.Clamp01(Vector3.Dot(value-start,delta)/delta.sqrMagnitude);
        }
    }
}
