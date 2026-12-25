using Unity.Mathematics;
using UnityEngine;

namespace SE.Runtime.Effects
{
    /// <summary>
    /// Battle intensity and battlefield haze (world pass 2026-12-12). Every shot, blast and collapse adds heat to a
    /// small set of hot spots (merged within a few hexes, the coldest replaced when all 32 are taken), which cool
    /// over about half a minute. Over a hot spot the battle leaves a low, wide pall of dust and powder smoke that
    /// drifts downwind and thickens the longer the fight goes on, so a big engagement visibly hazes its ground and
    /// a quiet front clears. The haze uses the shared particle pool (a few big, slow, faint puffs a second per spot),
    /// is thinned close in so it never fogs the view, and is scaled by Effects quality.
    /// <see cref="BattleIntensityNear"/> gives the audio its distant-battle rumble level.
    /// Cost: a 32-entry scan per event and per frame; at most ~6 haze puffs a second per hot spot.
    /// </summary>
    public sealed partial class EffectsRenderer
    {
        const int MaxHotSpots = 32;
        const float HotMerge = 6f, HotCool = 28f;
        struct HotSpot { public float3 Pos; public float Heat, Next; }
        readonly HotSpot[] hotSpots = new HotSpot[MaxHotSpots];
        int hotCount;

        /// <summary>Add battle heat at a map point: about .01 a rifle shot, .04 a heavy gun, .2-.6 a blast.</summary>
        void AddHeat(float3 p, float heat)
        {
            int best = -1; float bestD = HotMerge * HotMerge;
            for (int i = 0; i < hotCount; i++)
            {
                float dx = hotSpots[i].Pos.x - p.x, dz = hotSpots[i].Pos.z - p.z;
                if (viewPeriod > 0f) dx -= viewPeriod * math.round(dx / viewPeriod);
                float d = dx * dx + dz * dz;
                if (d < bestD) { bestD = d; best = i; }
            }
            if (best >= 0)
            {
                ref var s = ref hotSpots[best];
                float w = heat / (s.Heat + heat);
                s.Pos = new float3(s.Pos.x + (p.x - s.Pos.x) * w * .5f, math.lerp(s.Pos.y, p.y, w), s.Pos.z + (p.z - s.Pos.z) * w * .5f);
                s.Heat = math.min(12f, s.Heat + heat);
                return;
            }
            int slot = hotCount;
            if (hotCount >= MaxHotSpots)
            {
                slot = 0;
                for (int i = 1; i < hotCount; i++) if (hotSpots[i].Heat < hotSpots[slot].Heat) slot = i;
                if (hotSpots[slot].Heat > heat) return;
            }
            else hotCount++;
            hotSpots[slot] = new HotSpot { Pos = p, Heat = heat, Next = R() };
        }

        /// <summary>
        /// How much fighting is going on around a map point (0..1 and beyond for a huge battle), weighted by distance:
        /// full within radius, fading to nothing at three times the radius. For the distant-battle rumble.
        /// </summary>
        public float BattleIntensityNear(float3 mapPoint, float radius)
        {
            float sum = 0f, r = math.max(1f, radius);
            for (int i = 0; i < hotCount; i++)
            {
                float dx = hotSpots[i].Pos.x - mapPoint.x, dz = hotSpots[i].Pos.z - mapPoint.z;
                if (viewPeriod > 0f) dx -= viewPeriod * math.round(dx / viewPeriod);
                float d = math.sqrt(dx * dx + dz * dz);
                float k = d <= r ? 1f : math.saturate(1f - (d - r) / (2f * r));
                sum += hotSpots[i].Heat * k;
            }
            return sum / 4f;
        }

        void UpdateBattle(float dt)
        {
            if (dt <= 0f) return;
            float cool = math.exp(-dt / HotCool);
            // battlefx (2026-12-25): the pall also hangs, thinner and lower, at tactical zoom (it was off below 6) so a long fight reads
            // as a smoky field there too; -perf-off haze2 keeps the old fade
            bool haze2 = !PerfFlags.OffHaze2;
            float closeThin = haze2 ? math.saturate((ViewDistance - 2.5f) / 14f) : math.saturate((ViewDistance - 6f) / 30f);
            float lowSize = haze2 ? math.lerp(.5f, 1f, math.saturate((ViewDistance - 4f) / 16f)) : 1f;
            for (int i = 0; i < hotCount; i++)
            {
                ref var s = ref hotSpots[i];
                s.Heat *= cool;
                if (s.Heat < .05f) { hotSpots[i--] = hotSpots[--hotCount]; continue; }
                s.Next -= dt;
                if (s.Next > 0f) continue;
                // a pall forms once a fight has gone on for a while: more and thicker puffs as the heat builds
                float k = math.saturate((s.Heat - .6f) / 5f);
                s.Next = math.lerp(1.4f, .18f, k) / math.max(.25f, Intensity);
                if (k <= 0f || closeThin <= 0f) continue;
                float spread = 1.2f + math.min(s.Heat, 8f) * .35f;
                float a = R() * 6.283f, d = math.sqrt(R()) * spread;
                var at = new float3(s.Pos.x + math.cos(a) * d, s.Pos.y + .15f + R() * .25f, s.Pos.z + math.sin(a) * d);
                if (GroundAt != null) at.y = GroundAt(at.x, at.z) + .12f + R() * .3f;
                float shade = .52f + R() * .1f;
                Emit(at, Wind * .12f + new float3((R() - .5f) * .05f, .015f, (R() - .5f) * .05f), (.9f + R() * .6f) * lowSize, .25f, 12f + R() * 8f,
                    new float3(shade, shade * .96f, shade * .9f), new float3(.68f, .66f, .62f), (.05f + .08f * k) * closeThin, false, 0, .15f, .002f);
            }
        }
    }
}
