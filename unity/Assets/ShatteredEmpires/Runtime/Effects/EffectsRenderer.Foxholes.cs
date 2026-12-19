using System.Collections.Generic;
using SE.Runtime.Rendering;
using Unity.Mathematics;
using UnityEngine;

namespace SE.Runtime.Effects
{
    /// <summary>
    /// R51 (2026-12-19): the holes a squad digs when it holds still (server infantryBehaviour.DIG, unit flags bits 22-23):
    /// level 1 two-man foxholes in a loose line across the squad, level 2 a shallow scrape joining them. They stay after the
    /// squad has gone and fade with the battlefield's 8× recovery (R52, <see cref="RecoveryScale"/>), so a held line leaves
    /// its pits behind. Client-side and derived from the flags (GameBootstrap's near-camera infantry pass calls
    /// <see cref="Foxholes"/>), stamped once per squad per level and position. One instanced decal batch (SE/GroundDecal)
    /// with a procedural pit texture: a dark hole inside a lighter ring of spoil.
    /// </summary>
    public sealed partial class EffectsRenderer
    {
        const int MaxFoxholes = 2400;
        const float FoxholeHold = 120f * RecoveryScale, FoxholeFade = 120f * RecoveryScale;
        FadingMarks foxholes;
        Material foxholeMaterial;
        Texture2D foxholeTexture;
        bool foxholesTried;
        struct Dug { public int Level; public float2 At; }
        readonly Dictionary<int, Dug> dugSquads = new Dictionary<int, Dug>();

        void EnsureFoxholes()
        {
            if (foxholesTried) return;
            foxholesTried = true;
            var shader = Resources.Load<Shader>("Shaders/GroundDecal");
            if (shader == null || craterQuad == null) return;
            foxholeTexture = PitTexture();
            foxholeMaterial = new Material(shader) { name = "SE foxhole decals", enableInstancing = true };
            foxholeMaterial.SetTexture("_MainTex", foxholeTexture);
            foxholes = new FadingMarks(FadingMarks.NewBatch(craterQuad, foxholeMaterial, MaxFoxholes, false), MaxFoxholes, FoxholeHold, FoxholeFade, sink: false);
        }

        /// <summary>A rounded-rectangle pit: dark floor in the middle, a lighter spoil lip round it, soft outer edge.</summary>
        static Texture2D PitTexture()
        {
            const int S = 64;
            var t = new Texture2D(S, S, TextureFormat.RGBA32, true) { name = "SE foxhole", wrapMode = TextureWrapMode.Clamp, filterMode = FilterMode.Bilinear, anisoLevel = 4 };
            var px = new Color32[S * S];
            for (int y = 0; y < S; y++)
                for (int x = 0; x < S; x++)
                {
                    float u = (x + .5f) / S * 2f - 1f, v = (y + .5f) / S * 2f - 1f;
                    // a superellipse distance: squarish pits that stretch cleanly into a scrape
                    float r = math.pow(math.pow(math.abs(u), 4f) + math.pow(math.abs(v), 4f), .25f);
                    float hole = 1f - math.smoothstep(.42f, .58f, r);
                    float lip = math.smoothstep(.40f, .62f, r) * (1f - math.smoothstep(.78f, 1f, r));
                    float grain = .9f + .1f * math.frac(math.sin(x * 12.9898f + y * 78.233f) * 43758.5453f);
                    float g = math.lerp(.78f, .26f, hole) * grain;
                    float a = math.saturate(hole * .95f + lip * .75f);
                    px[y * S + x] = new Color32((byte)(255 * g), (byte)(255 * g), (byte)(255 * g), (byte)(255 * a));
                }
            t.SetPixels32(px);
            t.Apply(true, true);
            return t;
        }

        /// <summary>
        /// Squad <paramref name="id"/> is dug in to <paramref name="level"/> (1 foxholes, 2 a scrape line) at map point
        /// <paramref name="at"/>; stamps its pits once (again only when it digs deeper or has moved). wet: ground wetness 0..1.
        /// </summary>
        public void Foxholes(int id, float2 at, int level, float wet)
        {
            if (level <= 0) return;
            if (dugSquads.TryGetValue(id, out var had) && had.Level >= level && math.distancesq(had.At, at) < .15f * .15f) return;
            EnsureFoxholes();
            if (foxholes == null) return;
            if (dugSquads.Count > 4096) dugSquads.Clear();
            bool fresh = !dugSquads.ContainsKey(id) || math.distancesq(had.At, at) >= .15f * .15f;
            dugSquads[id] = new Dug { Level = level, At = at };
            // the line runs across a stable heading per squad (no facing on the wire); pits a little irregular
            uint h = (uint)id * 2654435761u;
            float yaw = (h & 1023) / 1023f * math.PI;
            math.sincos(yaw, out float sn, out float cs);
            var along = new float2(cs, -sn);
            float shade = math.lerp(1f, .78f, math.saturate(wet));
            var earth = new float4(.42f * shade, .35f * shade, .26f * shade, .9f);
            const int Pits = 4;
            const float Spread = .07f;
            if (fresh || had.Level < 1)
                for (int k = 0; k < Pits; k++)
                {
                    float j = ((h >> (k * 4 + 10)) & 15) / 15f - .5f;
                    var p = at + along * ((k - (Pits - 1) * .5f) * Spread + j * .012f) + new float2(sn, cs) * j * .02f;
                    Stamp(p, yaw + j * .5f, new float2(.034f, .022f), earth);
                }
            if (level >= 2)   // the scrape joining the holes: a shallow, narrower trough along the line
                Stamp(at, yaw, new float2(Spread * (Pits - 1) + .03f, .014f), earth * new float4(1.08f, 1.08f, 1.08f, .8f));
        }

        void Stamp(float2 p, float yaw, float2 size, float4 color)
        {
            float y = GroundAt != null ? GroundAt(p.x, p.y) : 0f;
            // the quad's length runs along v (map z before the turn): x = size across, z = size along the yaw + 90°
            var d = InstanceData.TRS(MapSpace.W(new float3(p.x, y, p.y)) + new float3(0, .004f, 0), MapSpace.Yaw(yaw + math.PI * .5f),
                new float3(size.y, 1, size.x), color);
            foxholes.Add(d, markClock);
        }

        void RefreshFoxholes(float now) { foxholes?.Refresh(now); }
        void DrawFoxholes(WrapImages images) { foxholes?.Draw(images); }
        void ClearFoxholes() { foxholes?.Clear(); dugSquads.Clear(); }
        void DisposeFoxholes()
        {
            foxholes?.Dispose();
            if (foxholeMaterial != null) Object.Destroy(foxholeMaterial);
            if (foxholeTexture != null) Object.Destroy(foxholeTexture);
        }
    }
}
