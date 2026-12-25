using System.Collections.Generic;

namespace SpineRecovery.Thresholds
{
    public interface IThresholdService
    {
        IReadOnlyList<string> GetActions();
        bool HasAction(string key);
        IReadOnlyList<string> GetLevels(string key);
        IReadOnlyList<string> GetParts(string key);
        IThresholdSession CreateSession(string key, bool reflectLateral = false);
    }

    public interface IThresholdSession
    {
        bool IsReady { get; }
        bool CaptureReference(PoseSnapshot pose);
        ThresholdResult Evaluate(PoseSnapshot pose, string difficulty, string part);
        void Reset();
    }

    public enum ThresholdError { Uninitialized, None, MissingReference, UnknownLevel, UnknownPart, InvalidPose }

    public readonly struct ThresholdResult
    {
        public readonly string ActionKey, Difficulty, Part;
        public readonly float Progress;
        public readonly ThresholdError ErrorCode;
        public bool IsValid => ErrorCode == ThresholdError.None;
        public bool IsReached => IsValid && Progress >= ThresholdProfile.Target;

        internal ThresholdResult(string key, string level, string part, ThresholdError error, float progress = 0)
        {
            ActionKey = key;
            Difficulty = level;
            Part = part;
            ErrorCode = error;
            Progress = progress;
        }
    }
}
