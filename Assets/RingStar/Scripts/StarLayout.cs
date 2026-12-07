// Auto-generated from 圆环 C · 星轨光环. Design px: 844x390, origin top-left, y down.
using System.Collections.Generic;

namespace RingStar
{
    public struct LayerInfo
    {
        public float x;
        public float y;
        public int order;
        public LayerInfo(float x, float y, int order) { this.x = x; this.y = y; this.order = order; }
    }

    public static class StarLayout
    {
        /// <summary>Sprite name -> design-space centre (also the CSS transform origin) and sorting order.</summary>
        public static readonly Dictionary<string, LayerInfo> Layers = new Dictionary<string, LayerInfo>
        {
            { "rs_bg", new LayerInfo(422.0f, 195.0f, 0) },
            { "rs_sparkle_0", new LayerInfo(96.0f, 100.0f, 1) },
            { "rs_sparkle_1", new LayerInfo(232.0f, 150.0f, 1) },
            { "rs_sparkle_2", new LayerInfo(612.0f, 40.0f, 1) },
            { "rs_sparkle_3", new LayerInfo(790.0f, 80.0f, 1) },
            { "rs_sparkle_4", new LayerInfo(812.0f, 250.0f, 1) },
            { "rs_star_glow", new LayerInfo(676.0f, 162.0f, 1) },
            { "rs_meteor", new LayerInfo(267.0f, 46.0f, 2) },
            { "rs_lanterns", new LayerInfo(449.5f, 231.5f, 3) },
            { "rs_outer", new LayerInfo(422.0f, 215.0f, 10) },
            { "rs_spin", new LayerInfo(422.0f, 215.0f, 11) },
            { "rs_fill_A", new LayerInfo(348.4f, 141.4f, 12) },
            { "rs_fill_D", new LayerInfo(495.6f, 288.6f, 12) },
            { "rs_fill_B", new LayerInfo(495.6f, 141.4f, 12) },
            { "rs_fill_C", new LayerInfo(348.4f, 288.6f, 12) },
            { "rs_arc_A", new LayerInfo(345.1f, 138.1f, 16) },
            { "rs_arc_D", new LayerInfo(498.9f, 291.9f, 16) },
            { "rs_arc_B", new LayerInfo(498.9f, 138.1f, 16) },
            { "rs_arc_C", new LayerInfo(345.1f, 291.9f, 16) },
            { "rs_flash_A", new LayerInfo(345.1f, 138.1f, 20) },
            { "rs_flash_D", new LayerInfo(498.9f, 291.9f, 20) },
            { "rs_flash_B", new LayerInfo(498.9f, 138.1f, 20) },
            { "rs_flash_C", new LayerInfo(345.1f, 291.9f, 20) },
            { "rs_detail", new LayerInfo(422.0f, 215.0f, 24) },
            { "rs_core", new LayerInfo(422.0f, 215.0f, 25) },
            { "rs_shrink", new LayerInfo(422.0f, 211.2f, 26) },
            { "rs_note_A", new LayerInfo(256.3f, 46.0f, 30) },
            { "rs_note_B", new LayerInfo(591.0f, 46.0f, 30) },
            { "rs_note_C", new LayerInfo(256.3f, 376.5f, 30) },
            { "rs_note_D", new LayerInfo(591.0f, 376.5f, 30) },
            { "rs_burst_A", new LayerInfo(320.9f, 113.9f, 40) },
            { "rs_burst_B", new LayerInfo(523.1f, 113.9f, 40) },
            { "rs_burst_C", new LayerInfo(320.9f, 316.1f, 40) },
            { "rs_burst_D", new LayerInfo(523.1f, 316.1f, 40) },
            { "rs_burst_core", new LayerInfo(422.0f, 215.0f, 40) },
            { "rs_perfect_A", new LayerInfo(258.3f, 80.0f, 50) },
            { "rs_perfect_B", new LayerInfo(585.7f, 80.0f, 50) },
            { "rs_perfect_C", new LayerInfo(258.3f, 348.0f, 50) },
            { "rs_perfect_D", new LayerInfo(585.7f, 348.0f, 50) },
            { "rs_perfect_core", new LayerInfo(422.1f, 119.0f, 50) },
            { "rs_hud_pause", new LayerInfo(40.0f, 30.0f, 60) },
        };
    }
}
