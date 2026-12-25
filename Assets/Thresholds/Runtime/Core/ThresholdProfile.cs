using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using UnityEngine;
using Bone = UnityEngine.HumanBodyBones;

namespace SpineRecovery.Thresholds
{
    // Data only. The exporter owns the exact measurement geometry.
#pragma warning disable 0649
    [Serializable] internal sealed class Document
    {
        public int schemaVersion, actionVersion, startFrame, segmentIndex, sourceStart, bindingVersion;
        public string actionKey, actionId, motionSha256, actionClass, coachType, scaleRule;
        public string measurementType, calculation, normalization;
        public float bodyScale, tolerance;
        public Frame referenceFrame;
        public Point[] measurementPoints;
        public string[] parts;
        public Level[] levels;

        [Serializable] internal sealed class Frame { public Vector3 lateral, trunk; }
        [Serializable] internal sealed class Point
        {
            public string part, joint, endJoint, referenceJoint;
            public float fraction;
        }
        [Serializable] internal sealed class Level
        {
            public string name, levelId;
            public Target[] targets, mirrorTargets;
        }
        [Serializable] internal sealed class Target { public string part; public Vector3 displacement; }
    }
#pragma warning restore 0649

    internal readonly struct Measurement
    {
        internal readonly Bone Joint, End, Reference;
        internal readonly float Fraction;

        static Bone Parse(string name)
        {
            if (Enum.TryParse(name, out Bone bone) && bone >= 0 && bone < Bone.LastBone && bone.ToString()==name)
                return bone;
            throw new InvalidDataException("Unknown measurement joint " + name);
        }

        internal Measurement(Document.Point point)
        {
            Joint = Parse(point.joint);
            Reference = Parse(point.referenceJoint);
            End = string.IsNullOrEmpty(point.endJoint) ? Joint : Parse(point.endJoint);
            Fraction = point.fraction;
            if (!(Fraction >= 0 && Fraction <= 1) || (End == Joint && Fraction != 0) || Joint == Reference)
                throw new InvalidDataException("Invalid measurement geometry " + point.part);
        }
    }

    public sealed class ThresholdProfile
    {
        public const float Target = 1f;
        public string ActionKey => source.actionKey;
        public IReadOnlyList<string> LevelIds { get; }
        public IReadOnlyList<string> Parts { get; }
        public Quaternion SourceBasis { get; }
        readonly Document source;
        readonly Dictionary<string, Dictionary<string, Vector3>> levels = new(StringComparer.Ordinal);
        internal readonly Dictionary<string, Measurement> Points = new(StringComparer.Ordinal);

        internal static string Normalize(string id) => id switch
        {
            "简单" or "难度 1" => "simple",
            "标准" or "中等" or "难度 2" => "standard",
            "困难" or "难度 3" => "hard",
            _ => id
        };

        public bool Supports(string id) => id != null && levels.ContainsKey(Normalize(id));

        public bool Measure(string level, string part, Vector3 delta, out float progress)
        {
            progress = 0;
            if (level == null || part == null || !levels.TryGetValue(Normalize(level), out var row) ||
                !row.TryGetValue(part, out var d)) return false;
            float p = Vector3.Dot(delta, d) / d.sqrMagnitude;
            if (float.IsNaN(p) || float.IsInfinity(p)) return false;
            progress = Mathf.Abs(p - Target) < source.tolerance ? Target : p;
            return true;
        }

        public IThresholdSession CreateSession(bool reflectLateral = false) => new ThresholdSession(this, reflectLateral);

        static void Require(bool condition, string error)
        {
            if (!condition) throw new InvalidDataException(error);
        }

        static bool SameParts(string[] a, string[] b) =>
            a != null && b != null && a.Length == b.Length && new HashSet<string>(a).SetEquals(b);

        static string[] Mirrors(Document d)
        {
            if (d.actionClass == "ab") return Array.Empty<string>();
            return d.parts.Select(p => p.StartsWith("Left",StringComparison.Ordinal) ? "Right"+p.Substring(4) :
                p.StartsWith("Right",StringComparison.Ordinal) ? "Left"+p.Substring(5) :
                throw new InvalidDataException("Expected paired part " + p)).ToArray();
        }

        // A device override can change level vectors, never the calibrated coordinate system.
        internal ThresholdProfile(Document d, ThresholdProfile bundled = null)
        {
            Require(d != null && d.schemaVersion == 2 && d.actionVersion > 0 && d.startFrame >= 0 &&
                d.sourceStart >= 0 && d.segmentIndex == 0 && !string.IsNullOrWhiteSpace(d.actionId) &&
                d.motionSha256?.Length == 64 && d.motionSha256.All(Uri.IsHexDigit) &&
                (d.actionClass == "ab" || d.actionClass == "abb") && d.coachType == "smplx.stable.v1" &&
                d.scaleRule == "pelvis-neck + mean(hip-knee-ankle), start of clip, metres" &&
                d.bodyScale > .1f && d.bodyScale < 4 && d.parts?.Length > 0 &&
                !d.parts.Any(string.IsNullOrWhiteSpace) && d.levels?.Length > 0, "Invalid threshold recording");

            source = bundled?.source ?? d;
            if (bundled != null)
            {
                bool legacy = d.bindingVersion == 0 && string.IsNullOrEmpty(d.actionKey) &&
                    (d.measurementPoints?.Length ?? 0) == 0 && string.IsNullOrEmpty(d.measurementType) &&
                    string.IsNullOrEmpty(d.calculation) && string.IsNullOrEmpty(d.normalization);
                Require(d.actionId == source.actionId && d.motionSha256 == source.motionSha256 &&
                    d.startFrame == source.startFrame && d.sourceStart == source.sourceStart &&
                    d.actionClass == source.actionClass && Mathf.Abs(d.bodyScale-source.bodyScale)<.00001f &&
                    (legacy || d.actionKey == source.actionKey), "Incompatible recording");
                // Legacy AB/ABB exports can have a reversed primary side in v2.
                bool swapped = source.actionVersion == 1 && d.actionVersion == 2 && source.actionClass == "abb" &&
                    SameParts(d.parts, Mirrors(source));
                Require(swapped || (source.actionVersion == d.actionVersion && SameParts(d.parts, source.parts)),
                    "Incompatible version or layout");
                if (!legacy)
                {
                    var replacement = new ThresholdProfile(d);
                    Require(d.tolerance == source.tolerance &&
                        (d.referenceFrame.lateral-source.referenceFrame.lateral).sqrMagnitude < 1e-10f &&
                        (d.referenceFrame.trunk-source.referenceFrame.trunk).sqrMagnitude < 1e-10f &&
                        replacement.Points.All(p => bundled.Points.TryGetValue(p.Key,out var old) && old.Equals(p.Value)),
                        "Incompatible measurement definition");
                }
            }

            var frame = source.referenceFrame;
            Require(source.bindingVersion == 1 && !string.IsNullOrEmpty(source.actionKey) &&
                System.Text.RegularExpressions.Regex.IsMatch(source.actionKey, @"\A[a-z0-9][a-z0-9_]{0,95}\z") &&
                source.measurementType == "JointDisplacement" && source.calculation == "VectorProjection" &&
                source.normalization == "BodyScale" && source.tolerance >= 0 && source.tolerance <= .001f &&
                frame != null && Mathf.Abs(frame.lateral.sqrMagnitude-1)<.0001f &&
                Mathf.Abs(frame.trunk.sqrMagnitude-1)<.0001f && Vector3.Cross(frame.trunk,frame.lateral).sqrMagnitude>1e-8f &&
                source.measurementPoints?.Length > 0, "Invalid threshold binding");
            SourceBasis = Quaternion.Inverse(Quaternion.FromToRotation(Vector3.right,frame.lateral))
                * Quaternion.LookRotation(frame.trunk,frame.lateral);
            var mirrors = Mirrors(d);
            var parts = d.parts.Concat(mirrors).ToArray();
            Require(parts.Distinct().Count()==parts.Length && source.measurementPoints.Length==parts.Length,
                "Incomplete or duplicate measurement parts");
            foreach (var point in source.measurementPoints)
            {
                Require(point != null && parts.Contains(point.part) && !Points.ContainsKey(point.part), "Invalid part");
                Points.Add(point.part, new Measurement(point));
            }
            Parts = Array.AsReadOnly(parts);
            var ids = new List<string>();
            foreach (var level in d.levels)
            {
                string id = Normalize(string.IsNullOrEmpty(level?.levelId) ? level?.name : level.levelId);
                Require(!string.IsNullOrWhiteSpace(id) && !levels.ContainsKey(id), "Missing or duplicate level");
                var row = new Dictionary<string,Vector3>(StringComparer.Ordinal);
                Add(row, level.targets,d.parts);
                Add(row, level.mirrorTargets,mirrors);
                levels.Add(id,row);
                ids.Add(id);
            }
            foreach (string required in new[] { "simple","standard","hard" })
                Require(levels.ContainsKey(required), "Missing level " + required);
            LevelIds = ids.AsReadOnly();
        }

        static void Add(Dictionary<string,Vector3> row, Document.Target[] targets, string[] expected)
        {
            Require((targets?.Length ?? 0) == expected.Length, "Incomplete targets");
            if (targets == null) return;
            foreach (var t in targets)
            {
                Require(t != null && expected.Contains(t.part) && !row.ContainsKey(t.part) &&
                    t.displacement.sqrMagnitude > 1e-10f && t.displacement.sqrMagnitude < float.PositiveInfinity,
                    "Unknown, invalid or duplicate target");
                row.Add(t.part,t.displacement);
            }
        }
    }
}
