using System.Collections.Generic;
using UnityEngine;

namespace SpineRecovery.Thresholds
{
    internal sealed class ThresholdSession : IThresholdSession
    {
        readonly ThresholdProfile profile;
        readonly bool reflect;
        readonly Dictionary<string, Vector3> start = new();
        Quaternion toBody;
        float scale;
        public bool IsReady { get; private set; }

        internal ThresholdSession(ThresholdProfile profile, bool reflect)
        {
            this.profile = profile;
            this.reflect = reflect;
        }

        public void Reset()
        {
            IsReady = false;
            start.Clear();
        }

        public bool CaptureReference(PoseSnapshot pose)
        {
            Reset();
            if (pose == null || !pose.Reference(out toBody,out scale)) return false;
            foreach (var pair in profile.Points)
            {
                if (!pose.Read(pair.Value,out var initial)) return false;
                start.Add(pair.Key,initial);
            }
            return IsReady = true;
        }

        public ThresholdResult Evaluate(PoseSnapshot pose, string difficulty, string part)
        {
            ThresholdResult Fail(ThresholdError error) => new(profile.ActionKey,difficulty,part,error);
            if (!IsReady) return Fail(ThresholdError.MissingReference);
            if (!profile.Supports(difficulty)) return Fail(ThresholdError.UnknownLevel);
            if (part == null || !profile.Points.TryGetValue(part,out var point)) return Fail(ThresholdError.UnknownPart);
            if (pose == null || !pose.Read(point,out var current)) return Fail(ThresholdError.InvalidPose);
            var delta = toBody*((current-start[part])/scale);
            if (reflect) delta.y = -delta.y;
            if (!profile.Measure(difficulty,part,profile.SourceBasis*delta,out var progress))
                return Fail(ThresholdError.InvalidPose);
            return new ThresholdResult(profile.ActionKey,difficulty,part,ThresholdError.None,progress);
        }
    }
}
