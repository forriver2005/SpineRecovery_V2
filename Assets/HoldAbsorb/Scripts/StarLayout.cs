// Auto-generated from 圆环 C · 星轨光环 (12 s round, one note at a time, full-length trail, note vanishes at the quadrant edge, trail shortens into it). Design px: 844x390, origin top-left, y down.
using System.Collections.Generic;
using UnityEngine;

namespace HoldAbsorb
{
    public struct LayerInfo
    {
        public float x;
        public float y;
        public int order;
        public LayerInfo(float x, float y, int order) { this.x = x; this.y = y; this.order = order; }
    }

    public class DashDef
    {
        public Vector2 start, end;
        public float width, dashLength, dashPeriod, duration, delay;
        public DashDef(Vector2 start, Vector2 end, float width, float dashLength, float dashPeriod, float duration, float delay)
        {
            this.start = start; this.end = end; this.width = width; this.dashLength = dashLength;
            this.dashPeriod = dashPeriod; this.duration = duration; this.delay = delay;
        }
    }

    public class ParticleDef
    {
        public Vector2 center;
        public float scale;
        public string track;
        public ParticleDef(Vector2 center, float scale, string track) { this.center = center; this.scale = scale; this.track = track; }
    }

    public class LaneDef
    {
        public string key;
        public Vector2 head;
        public float angleDesign;     // CSS rotate() of the trail direction, degrees, y down
        public ParticleDef[] particles;
        public DashDef[] dashes;
        public LaneDef(string key, Vector2 head, float angleDesign, ParticleDef[] particles, DashDef[] dashes)
        {
            this.key = key; this.head = head; this.angleDesign = angleDesign; this.particles = particles; this.dashes = dashes;
        }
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
            { "rs_fill_A", new LayerInfo(363.2f, 156.2f, 12) },
            { "rs_fill_D", new LayerInfo(480.8f, 273.8f, 12) },
            { "rs_fill_B", new LayerInfo(480.8f, 156.2f, 12) },
            { "rs_fill_C", new LayerInfo(363.2f, 273.8f, 12) },
            { "rs_arc_A", new LayerInfo(360.5f, 153.4f, 16) },
            { "rs_arc_D", new LayerInfo(483.5f, 276.5f, 16) },
            { "rs_arc_B", new LayerInfo(483.5f, 153.4f, 16) },
            { "rs_arc_C", new LayerInfo(360.5f, 276.5f, 16) },
            { "rs_flash_A", new LayerInfo(360.5f, 153.4f, 20) },
            { "rs_flash_D", new LayerInfo(483.5f, 276.5f, 20) },
            { "rs_flash_B", new LayerInfo(483.5f, 153.4f, 20) },
            { "rs_flash_C", new LayerInfo(360.5f, 276.5f, 20) },
            { "rs_detail", new LayerInfo(421.9f, 214.9f, 24) },
            { "rs_core", new LayerInfo(422.0f, 215.0f, 25) },
            { "rs_shrink", new LayerInfo(422.0f, 212.0f, 26) },
            { "rs_burst_A", new LayerInfo(341.1f, 134.1f, 40) },
            { "rs_burst_B", new LayerInfo(502.9f, 134.1f, 40) },
            { "rs_burst_C", new LayerInfo(341.1f, 295.9f, 40) },
            { "rs_burst_D", new LayerInfo(502.9f, 295.9f, 40) },
            { "rs_burst_core", new LayerInfo(422.0f, 215.0f, 40) },
            { "rs_perfect_A", new LayerInfo(291.1f, 107.3f, 50) },
            { "rs_perfect_B", new LayerInfo(553.0f, 107.3f, 50) },
            { "rs_perfect_C", new LayerInfo(291.1f, 321.7f, 50) },
            { "rs_perfect_D", new LayerInfo(553.0f, 321.7f, 50) },
            { "rs_perfect_core", new LayerInfo(422.0f, 138.3f, 50) },
            { "rs_trailglow_A", new LayerInfo(273.1f, 66.2f, 30) },
            { "rs_trail_A", new LayerInfo(273.1f, 66.2f, 31) },
            { "rs_particle_A", new LayerInfo(341.1f, 134.1f, 34) },
            { "rs_glyph_A", new LayerInfo(345.6f, 124.6f, 35) },
            { "rs_trailglow_B", new LayerInfo(570.9f, 66.2f, 30) },
            { "rs_trail_B", new LayerInfo(570.9f, 66.2f, 31) },
            { "rs_particle_B", new LayerInfo(502.9f, 134.1f, 34) },
            { "rs_glyph_B", new LayerInfo(507.4f, 124.6f, 35) },
            { "rs_trailglow_C", new LayerInfo(273.1f, 363.9f, 30) },
            { "rs_trail_C", new LayerInfo(273.1f, 363.9f, 31) },
            { "rs_particle_C", new LayerInfo(341.1f, 295.9f, 34) },
            { "rs_glyph_C", new LayerInfo(345.6f, 286.4f, 35) },
            { "rs_trailglow_D", new LayerInfo(570.9f, 363.9f, 30) },
            { "rs_trail_D", new LayerInfo(570.9f, 363.9f, 31) },
            { "rs_particle_D", new LayerInfo(502.9f, 295.9f, 34) },
            { "rs_glyph_D", new LayerInfo(507.4f, 286.4f, 35) },
            { "rs_dash", new LayerInfo(0.0f, 0.0f, 33) },
            { "rs_hud_pause", new LayerInfo(40.0f, 30.0f, 60) },
        };

        /// <summary>The four note lanes (trail grows along its own direction around the note head).</summary>
        public static readonly LaneDef[] Lanes =
        {
            new LaneDef("A", new Vector2(341.1f, 134.1f), -135.0f,
                new ParticleDef[] { new ParticleDef(new Vector2(341.1f, 134.1f), 1.000f, "rs_laneA_p0"), new ParticleDef(new Vector2(343.9f, 131.3f), 0.723f, "rs_laneA_p1"), new ParticleDef(new Vector2(338.3f, 136.9f), 0.830f, "rs_laneA_p2"), new ParticleDef(new Vector2(342.5f, 132.7f), 0.617f, "rs_laneA_p3") },
                new DashDef[] { new DashDef(new Vector2(341.1f, 134.1f), new Vector2(191.4f, -15.6f), 3.60f, 12.0f, 50.0f, 0.45f, 0.0f), new DashDef(new Vector2(344.6f, 130.6f), new Vector2(191.4f, -15.6f), 2.25f, 10.0f, 50.0f, 0.6f, -0.2f), new DashDef(new Vector2(337.7f, 137.6f), new Vector2(191.4f, -15.6f), 2.25f, 10.0f, 50.0f, 0.52f, -0.35f) }),
            new LaneDef("B", new Vector2(502.9f, 134.1f), -45.0f,
                new ParticleDef[] { new ParticleDef(new Vector2(502.9f, 134.1f), 1.000f, "rs_laneB_p0"), new ParticleDef(new Vector2(505.7f, 136.9f), 0.723f, "rs_laneB_p1"), new ParticleDef(new Vector2(500.1f, 131.3f), 0.830f, "rs_laneB_p2"), new ParticleDef(new Vector2(504.3f, 135.5f), 0.617f, "rs_laneB_p3") },
                new DashDef[] { new DashDef(new Vector2(502.9f, 134.1f), new Vector2(652.6f, -15.6f), 3.60f, 12.0f, 50.0f, 0.45f, 0.0f), new DashDef(new Vector2(506.3f, 137.6f), new Vector2(652.6f, -15.6f), 2.25f, 10.0f, 50.0f, 0.6f, -0.2f), new DashDef(new Vector2(499.4f, 130.7f), new Vector2(652.6f, -15.6f), 2.25f, 10.0f, 50.0f, 0.52f, -0.35f) }),
            new LaneDef("C", new Vector2(341.1f, 295.9f), 135.0f,
                new ParticleDef[] { new ParticleDef(new Vector2(341.1f, 295.9f), 1.000f, "rs_laneC_p0"), new ParticleDef(new Vector2(338.3f, 293.1f), 0.723f, "rs_laneC_p1"), new ParticleDef(new Vector2(343.9f, 298.7f), 0.830f, "rs_laneC_p2"), new ParticleDef(new Vector2(339.7f, 294.5f), 0.617f, "rs_laneC_p3") },
                new DashDef[] { new DashDef(new Vector2(341.1f, 295.9f), new Vector2(191.4f, 445.6f), 3.60f, 12.0f, 50.0f, 0.45f, 0.0f), new DashDef(new Vector2(337.7f, 292.4f), new Vector2(191.4f, 445.6f), 2.25f, 10.0f, 50.0f, 0.6f, -0.2f), new DashDef(new Vector2(344.6f, 299.3f), new Vector2(191.4f, 445.6f), 2.25f, 10.0f, 50.0f, 0.52f, -0.35f) }),
            new LaneDef("D", new Vector2(502.9f, 295.9f), 45.0f,
                new ParticleDef[] { new ParticleDef(new Vector2(502.9f, 295.9f), 1.000f, "rs_laneD_p0"), new ParticleDef(new Vector2(500.1f, 298.7f), 0.723f, "rs_laneD_p1"), new ParticleDef(new Vector2(505.7f, 293.1f), 0.830f, "rs_laneD_p2"), new ParticleDef(new Vector2(501.5f, 297.3f), 0.617f, "rs_laneD_p3") },
                new DashDef[] { new DashDef(new Vector2(502.9f, 295.9f), new Vector2(652.6f, 445.6f), 3.60f, 12.0f, 50.0f, 0.45f, 0.0f), new DashDef(new Vector2(499.4f, 299.3f), new Vector2(652.6f, 445.6f), 2.25f, 10.0f, 50.0f, 0.6f, -0.2f), new DashDef(new Vector2(506.3f, 292.4f), new Vector2(652.6f, 445.6f), 2.25f, 10.0f, 50.0f, 0.52f, -0.35f) }),
        };
    }
}
