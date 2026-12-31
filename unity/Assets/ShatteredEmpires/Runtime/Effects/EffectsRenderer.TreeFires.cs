using Unity.Mathematics;
using UnityEngine;

namespace SE.Runtime.Effects
{
    /// <summary>
    /// fb/treepass (2026-12-30; user, on the forest fire: "sometimes it doesn't look like the trees are catching on fire, they just become dead").
    /// Every tree burns on its own clock: from the moment the front passes its foot (the arrival field), or, where the front had not
    /// reached it when its hex burnt out, from the second the terrain gave it (ChunkMeshJob.Burnt: spread over eight seconds). On that
    /// clock its leaves glow and blacken along a line that climbs the plant (SE/Foliage SE_PlantFire, SE_BurnLine), and here about two
    /// thirds of the tall trees torch: one crown-sized flame each, the tallest first, catching .8 to 5.3 s after the fire reaches
    /// them and burning 6 to 10 s, so along the front some catch while others die down (a broadleaf's flame is two, one above the other).
    /// Small trees and bushes get no flame of their own, narrow crowns (fir, poplar, birch) and small ones only from zoom 7 out.
    /// </summary>
    public sealed partial class EffectsRenderer
    {
        /// <summary>The trees of the hexes burnt out a moment ago (map x, z, reach): crowns as <see cref="TreesNear"/>, and the second each catches (Time.time).</summary>
        public System.Func<float, float, float, float4[], float[], int> LateTrees;
        readonly float4[] crownBuf = new float4[96];
        readonly float[] crownBorn = new float[96];

        int crownTick;

        /// <summary>The crown fires of a burning hex near the view (each hex every fourth tick, a third of a second: a flame lives on for
        /// longer than that between two calls); whether any of its trees is still to burn or burning.</summary>
        bool CrownFires(float3 p, int tile, float level)
        {
            if (((tile + crownTick) & 3) != 0) return true;
            int n = TreesNear != null ? TreesNear(p.x, p.z, 1.05f, crownBuf) : 0;
            bool any = false;
            for (int k = 0; k < n; k++)
            {
                var t = crownBuf[k];
                int own = fireGrid != null ? fireGrid.TileAt(t.x, t.y) : tile;
                // a tree belongs to its own hex; one just over the edge of a hex that is not alight burns with this one (one level, whichever hex asks)
                if (own != tile && (own < 0 || fireIndex.ContainsKey(own))) continue;
                any |= CrownFire(t, FieldAge(t.x, t.y), own == tile ? level : .6f);
            }
            return any;
        }

        /// <summary>The crown fires in hexes that have just burnt out (a few hexes a tick, in turn).</summary>
        void LateCrowns()
        {
            crownTick++;
            if (LateTrees == null || !FieldOn || PerfFlags.OffTreeFire || ViewDistance > FarFireDistance) return;
            int n = LateTrees(ViewFocus.x, ViewFocus.z, math.max(6f, ViewDistance * 1.25f), crownBuf, crownBorn);
            for (int k = 0; k < n; k++)
            {
                float age = FieldAge(crownBuf[k].x, crownBuf[k].y), late = Time.time - crownBorn[k];
                CrownFire(crownBuf[k], float.IsNaN(age) || late > age ? late : age, .6f);
            }
        }

        /// <summary>One tree (map x, z, height, crown radius), age seconds after the fire reached it (NaN or negative: not yet): keeps its crown's flame while it torches.</summary>
        bool CrownFire(in float4 t, float age, float level)
        {
            int key = CrownFireKey(t.x, t.y);
            uint u = unchecked((uint)key * 2654435761u);
            float pick = (u >> 20) / 4096f, h1 = ((u >> 10) & 1023) / 1024f, h2 = (u & 1023) / 1024f;
            if (t.w < .06f || pick > (PerfFlags.OffTreeFire ? .38f : TorchShare(t.z))) return false;
            if (float.IsNaN(age) || age < 0f) return true;
            float a0 = .8f + 4.5f * h1, stay = 6f + 4f * h2;
            if (age > a0 + stay + 4f) return false;
            float win = math.smoothstep(a0, a0 + 2f, age) * (1f - math.smoothstep(a0 + stay, a0 + stay + 4f, age));
            if (win < .04f) return true;
            float h = math.clamp(t.z, .15f, 1.6f), cr = math.clamp(t.w, .06f, .5f), gy = GroundAt != null ? GroundAt(t.x, t.y) : 0f, heat = math.saturate((.35f + .65f * level) * win);
            // a baked strip turned to the camera, seated inside the crown: its foot (the bake's own flat bottom edge) .42 of the way up on the
            // tree's axis, where the leaves in front hide it from any pitch (crowns begin at .2 to .4), and its flames no wider than the leaves
            // are there. (A foot at .32 and half as wide again hung below broadleaf crowns and beside the firs: a row of flames in the air.)
            // The card's height follows its width, so a slender crown (all but the oaks) gets a second, smaller one further up in it.
            // A narrow crown (fir, poplar, birch) or a small one (radius under .125) gets none where flames are drawn as strips: the bake is a row of eight tongues, and shrunk
            // to a fir it reads as rows of small candles between the boughs (on its axis) or across them (in front). It burns by the climbing
            // glow alone, and has its flame only further out, where flames are volumes (BeginStrips: strips are gone from 7.5)
            if (h > cr * 4.8f || cr < .125f)
            {
                float far = math.smoothstep(6.5f, 7.5f, ViewDistance);
                if (far > 0f) CrownStrip(key, t, gy + h * .42f, cr, h * .45f, heat * far);
                return true;
            }
            bool slender = h > cr * 2.7f;
            CrownStrip(key, t, gy + h * .42f, cr, h * (slender ? .45f : .55f + .2f * pick), heat);
            if (slender) CrownStrip(unchecked((int)0x58000000 + ((key * 31 + 7) & 0x07FFFFFF)), t, gy + h * .66f, cr * .62f, h * .32f, heat);
            return true;
        }

        /// <summary>One strip in a crown, its flames about 1.75 x r wide: they fill .78 of the card, which runs (r * 1.25 + .03) * 1.13 to each side of its middle (StripHalf).</summary>
        void CrownStrip(int key, in float4 t, float y, float r, float height, float heat) =>
            KeepFront(key, new float3(t.x, y, t.y), new float3(crownTan.x, 0, crownTan.y), math.max(.05f, r * .80f - .024f), height, heat, y, y);

        /// <summary>The share of trees of a height that torch: none under .3, all of the tallest.</summary>
        static float TorchShare(float h) => h < .3f ? 0f : math.saturate(.25f + (h - .3f) * 1.6f);

        /// <summary>A crown flame's key: its tree's place (1/64 unit, the map's wrap folded in), so it stays on its tree whatever burns round it.
        /// The range of fb/firelook's crown strips, clear of the front segments (0x50000000) and the markers (0x60000000).</summary>
        int CrownFireKey(float x, float z)
        {
            if (viewPeriod > 0f) x -= viewPeriod * math.floor(x / viewPeriod);
            int ix = (int)math.floor(x * 64f), iz = (int)math.floor(z * 64f);
            return unchecked((int)0x58000000 + ((ix * 73856093 ^ iz * 19349663) & 0x07FFFFFF));
        }

        // ---- captures and their count ----
        /// <summary>Captures: start the fire's clock as late in a match (before anything burns).</summary>
        public void StartClock(float seconds) { if (markClock < seconds) markClock = seconds; }
        public float FireClock => markClock;

        /// <summary>A plant's own fire as SE/Foliage SE_PlantFire works it out where the arrival field covers it (map x, z; its instance alpha):
        /// x how much it burns right now (0..1), y its char 0..1.</summary>
        public float2 PlantFire(float x, float z, float alpha)
        {
            float age = FieldAge(x, z);
            float w = float.IsNaN(age) ? 1f : 1f - math.smoothstep(150f, 220f, age);
            if (float.IsNaN(age) || age < 0f) age = -1f;
            float2 Fire(float a, float span) => new float2(math.smoothstep(.4f, 2.2f, a) * (1f - math.smoothstep(34f, 44f, a)), math.smoothstep(0f, span, a));
            var o = Fire(age, 35f) * w;
            if (math.abs(alpha) < 50f) return o;
            var l = Fire(Time.time - (math.floor(math.abs(alpha)) - 1100f), 34f);
            return l.y > o.y ? l : o;
        }

        /// <summary>The heat of the crown flame on the tree at map (x, z), 0 when it has none.</summary>
        public float CrownHeat(float x, float z) => bodyIndex.TryGetValue(CrownFireKey(x, z), out int i) ? bodies[i].Heat : 0f;
    }
}
