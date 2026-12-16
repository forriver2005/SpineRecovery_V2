using TMPro;
using UnityEngine;
using UnityEngine.UI;

namespace MetaSpine.UI
{
    /// <summary>Training phases that drive chip, tab and progress-bar colors.</summary>
    public enum TrainingPhase
    {
        Prepare,
        Extend,   // extend / lift
        Hold,
        Return,   // return / lower
        Correct
    }

    /// <summary>
    /// Night-sky glass palette shared by every MetaSpine training screen.
    /// Phase colors match the in-game ring zones.
    /// </summary>
    public static class MetaSpineTheme
    {
        public static readonly Color Text = Hex(0xF4F1FF);
        public static readonly Color TextSoft = Hex(0xDAD5F5);
        public static readonly Color TextMuted = Hex(0xB8B2E0);
        public static readonly Color Ink = Hex(0x2A1E5C);

        public static readonly Color Glass = new Color32(40, 34, 100, 184);
        public static readonly Color GlassStrong = new Color32(40, 34, 100, 224);
        public static readonly Color GlassSoft = new Color32(40, 34, 100, 140);
        public static readonly Color Stroke = new Color32(196, 186, 255, 82);
        public static readonly Color StrokeStrong = new Color32(196, 186, 255, 115);
        public static readonly Color Tint = new Color32(196, 186, 255, 20);
        public static readonly Color Glow = new Color32(124, 108, 255, 70);
        public static readonly Color Dim = new Color32(14, 10, 40, 158);
        public static readonly Color RenderBackground = new Color32(15, 13, 46, 255);

        public static readonly Color Primary = Hex(0x7B68F0);
        public static readonly Color PrimaryGlow = new Color32(123, 104, 240, 150);

        public static readonly Color Pink = Hex(0xFF8FB8);
        public static readonly Color Gold = Hex(0xFFD36E);
        public static readonly Color Lavender = Hex(0xB9A6FF);
        public static readonly Color Mint = Hex(0x7FE0D0);
        public static readonly Color Orange = Hex(0xFFA86B);

        public static Color PhaseColor(TrainingPhase phase)
        {
            switch (phase)
            {
                case TrainingPhase.Extend: return Pink;
                case TrainingPhase.Hold: return Gold;
                case TrainingPhase.Return: return Lavender;
                case TrainingPhase.Correct: return Mint;
                default: return TextMuted;
            }
        }

        /// <summary>Chinese label used on phase chips.</summary>
        public static string PhaseLabel(TrainingPhase phase, bool lifting = false)
        {
            switch (phase)
            {
                case TrainingPhase.Extend: return lifting ? "抬起" : "伸展";
                case TrainingPhase.Hold: return "保持";
                case TrainingPhase.Return: return lifting ? "放下" : "收回";
                case TrainingPhase.Correct: return "达标";
                default: return "准备";
            }
        }

        /// <summary>Paints a chip or tab: solid when active, a faint tint when idle.</summary>
        public static void ApplyPhase(Image fill, TMP_Text label, TrainingPhase phase, bool active)
        {
            Color c = PhaseColor(phase);
            if (fill != null) fill.color = active ? c : WithAlpha(c, 0.14f);
            if (label != null) label.color = active ? Ink : Color.Lerp(c, Color.white, 0.3f);
        }

        /// <summary>Paints a progress bar's track and fill in a phase color.</summary>
        public static void ApplyPhaseBar(Image track, Image fill, TrainingPhase phase)
        {
            Color c = PhaseColor(phase);
            if (track != null) track.color = WithAlpha(c, 0.18f);
            if (fill != null) fill.color = c;
        }

        public static Color WithAlpha(Color c, float a) => new Color(c.r, c.g, c.b, a);

        private static Color Hex(uint rgb) =>
            new Color32((byte)(rgb >> 16), (byte)(rgb >> 8), (byte)rgb, 255);
    }
}
