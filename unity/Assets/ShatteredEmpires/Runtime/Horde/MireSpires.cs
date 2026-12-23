using System;
using System.Collections.Generic;
using SE.Core.World;
using Unity.Mathematics;
using UnityEngine;
using UnityEngine.Rendering;

namespace SE.Runtime.Horde
{
    /// <summary>
    /// Spore Spires (2026-12-19, server mireSpires.js): the Mire's anti-air, tall stalks of tar it grows out of thick slick
    /// where aircraft work. The server sends each spire's place, health, growth and state in the horde block ('sp'); the
    /// spire is the Blender model (tools/blender/build_mire_spire.py: MireSpire, MireSpire_lod1) drawn with the Worm's
    /// shader (SE/MireWorm: glossy tar, molten bands) as two instanced batches, one per level of detail. It rises out of
    /// the slick as it grows, sways a little, its bands brighten as its next glob comes due and flare when it fires
    /// (NoteShot, from the 'glob' event), it slumps and melts as it burns or withers. A dozen at most: fixed arrays, no
    /// per-frame allocation, nothing at all while there are none.
    /// blightfx (2026-12-22): before each glob the spire swells and its tip glows hotter (<see cref="TipFx"/>: sparks and
    /// a glow at the mouth); shot down or withered (<see cref="NoteDeath"/>) it slumps, leans over and withers into the slick
    /// over <see cref="DeathTime"/> s instead of vanishing.
    /// </summary>
    public sealed class MireSpires : IDisposable
    {
        /// <summary>One spire as the server sent it (HordeState.Spires).</summary>
        public struct Info
        {
            public int Id, State;
            public float X, Z, Health, Grown;
        }

        public const int Max = 16;
        /// <summary>The spire's height at full growth (world units: ~22 m) and the glob's cadence (server SPIRE.cd).</summary>
        public const float Height = .9f, Cooldown = 3.6f;
        const float LodDistance = 45f;

        struct Track
        {
            public int Id, State;
            public float X, Z, Health, Grown, Seen, ShotAt, Seed, DiedAt, TipAt;
        }

        /// <summary>blightfx: seconds a spire that was shot down takes to slump and wither away.</summary>
        public const float DeathTime = 2.6f;
        /// <summary>blightfx (null: off): the swelling tip before a glob, (map point of the mouth, 0..1 how near the shot).</summary>
        public System.Action<float3, float> TipFx;
        /// <summary>blightfx: the death slump is drawn (off: a spire vanishes when the server stops sending it).</summary>
        public bool Fx = true;

        readonly Track[] tracks = new Track[Max];
        int count;
        readonly HordeBatch lod0, lod1;
        readonly Material material;
        bool ok;

        public MireSpires()
        {
            var shader = Resources.Load<Shader>("Shaders/MireWorm");
            Mesh m0 = SE.Runtime.Rendering.ModelLibrary.GetLod("MireSpire", 0), m1 = SE.Runtime.Rendering.ModelLibrary.GetLod("MireSpire", 1);
            if (shader == null || m0 == null) { Debug.LogWarning("Shattered Empires: Spore Spire model or shader missing (tools/blender/build_mire_spire.py); spires will not draw"); return; }
            material = new Material(shader) { name = "Mire spire", enableInstancing = false };
            lod0 = new HordeBatch(m0, material, Max, ShadowCastingMode.On);
            lod1 = new HordeBatch(m1 ?? m0, material, Max, ShadowCastingMode.On);
            ok = true;
        }

        public int Count => count;

        public void Clear() { count = 0; lod0?.Clear(); lod1?.Clear(); }

        /// <summary>The server's spires this snapshot (only when a horde block arrived): tracks kept by id.</summary>
        public void Sync(List<Info> spires, float time)
        {
            int keep = 0;
            for (int i = 0; i < count; i++)
            {
                bool still = false;
                if (tracks[i].DiedAt > 0f) still = Fx && time - tracks[i].DiedAt < DeathTime;   // dying: until it has withered
                else for (int k = 0; k < spires.Count; k++) if (spires[k].Id == tracks[i].Id) { still = true; break; }
                if (still) tracks[keep++] = tracks[i];
            }
            count = keep;
            for (int k = 0; k < spires.Count; k++)
            {
                var s = spires[k];
                int i = 0;
                while (i < count && tracks[i].Id != s.Id) i++;
                if (i < count && tracks[i].DiedAt > 0f) continue;   // dying: what is still sent no longer moves it
                if (i == count)
                {
                    if (count >= Max) continue;
                    tracks[count] = new Track { Id = s.Id, ShotAt = -100f, Seed = (s.Id * .6180339f) % 1f };
                    count++;
                }
                ref var t = ref tracks[i];
                t.X = s.X; t.Z = s.Z; t.Health = s.Health; t.Grown = s.Grown; t.State = s.State; t.Seen = time;
            }
        }

        /// <summary>A glob left spire <paramref name="id"/> (the 'glob' event): its bands flare, then charge again.</summary>
        public void NoteShot(int id, float time)
        {
            for (int i = 0; i < count; i++) if (tracks[i].Id == id) { tracks[i].ShotAt = time; return; }
        }

        /// <summary>blightfx: spire <paramref name="id"/> was shot down or withered: it slumps and withers from now (once).</summary>
        public bool NoteDeath(int id, float time)
        {
            for (int i = 0; i < count; i++)
            {
                if (tracks[i].Id != id) continue;
                if (tracks[i].DiedAt > 0f) return false;
                tracks[i].DiedAt = time; tracks[i].Seen = time;
                return true;
            }
            return false;
        }

        /// <summary>The mouth of spire <paramref name="id"/> (map coordinates: x, height, z), where its globs leave; false when unknown.</summary>
        public bool TryMouth(WorldModel world, int id, out float3 mouth)
        {
            for (int i = 0; i < count; i++)
            {
                if (tracks[i].Id != id) continue;
                ref var t = ref tracks[i];
                mouth = new float3(t.X, world.GroundHeight(t.X, t.Z) + Height * Mathf.Clamp01(t.Grown) * .97f, t.Z);
                return true;
            }
            mouth = default;
            return false;
        }

        /// <summary>Per frame (only while there are spires): one instance each, at the level of detail its distance asks.</summary>
        public void Update(WorldModel world, Vector3 eye, float camX, float time)
        {
            if (!ok) return;
            lod0.Clear(); lod1.Clear();
            if (count == 0 || world == null || !world.Ready) return;
            for (int i = 0; i < count; i++)
            {
                ref var t = ref tracks[i];
                float dk = t.DiedAt > 0f ? Mathf.Clamp01((time - t.DiedAt) / DeathTime) : 0f;
                if (t.DiedAt > 0f ? dk >= 1f : time - t.Seen > 3f) continue;   // withered; or no longer sent (a new map, the match ended)
                float grow = Mathf.SmoothStep(0f, 1f, Mathf.Clamp01(t.Grown));
                bool dying = t.State >= 2;
                // burning or withering: it slumps and melts back into the slick as it loses health
                float melt = dying ? Mathf.Clamp01(1.1f - t.Health) : 0f;
                // blightfx: shot down: it melts, shrinks and sags into the slick over DeathTime
                if (dk > 0f) melt = Mathf.Max(melt, Mathf.Clamp01(dk * 1.6f));
                float size = Height * (.15f + .85f * grow) * (1f - .35f * melt) * (1f - .75f * dk * dk);
                float x = world.Grid.NearX(t.X, camX);
                float g = world.GroundHeight(t.X, t.Z);
                var p = new Vector3(x, g - .02f * size - dk * dk * .25f * Height, -t.Z);
                // sway: a slow lean, a shudder when it fires
                float since = time - t.ShotAt;
                float kick = since < .5f ? Mathf.Sin(since * 25f) * (1f - since * 2f) * .05f : 0f;
                // blightfx: the swell before each glob (the last third of the cooldown) and the lean as it topples
                float swell = Fx && t.State == 1 && dk <= 0f ? Mathf.SmoothStep(0f, 1f, Mathf.Clamp01((since / Cooldown - .62f) / .38f)) : 0f;
                if (swell > 0f) size *= 1f + .11f * swell + .025f * swell * Mathf.Sin(time * 19f);
                float sx = .035f * Mathf.Sin(time * .7f + t.Seed * 6.3f) + kick + melt * .25f + dk * (t.Seed < .5f ? 1.1f : -1.1f), sz = .03f * Mathf.Sin(time * .53f + t.Seed * 11f) + dk * .5f;
                var f = new Vector3(sx, 1f, sz).normalized;
                // the glow: charging toward the next glob (brightening), a flare as it fires; dimmer as it is hurt
                float charge = Mathf.Clamp01(since / Cooldown);
                float glow = t.State == 0 ? .35f + .3f * grow : .45f + .45f * charge * charge + (since < .6f ? (1f - since / .6f) * 1.2f : 0f);
                glow *= .6f + .4f * Mathf.Clamp01(t.Health);
                if (t.State == 2) glow += .6f;   // burning: the tar boils
                glow += swell * 1.3f;
                if (dk > 0f) glow *= 1f - dk;
                if (TipFx != null && swell > .15f && time >= t.TipAt)
                {
                    t.TipAt = time + .08f;
                    TipFx(new float3(t.X, g + size * .97f, t.Z), swell);
                }
                var inst = new HordeInstance
                {
                    PosYaw = new float4(p.x, p.y, p.z, size),
                    Motion = new float4(f.x, f.y, -f.z, size),
                    Events = new float4(glow, t.Seed * 10f, melt, 1f),
                    Extra = new float4(t.Seed * 6.28f, 3f + t.Seed, 0f, 0f),
                };
                var c = new float3(p.x, p.y + size * .5f, p.z);
                float d = Vector3.Distance(new Vector3(c.x, c.y, c.z), eye);
                (d > LodDistance ? lod1 : lod0).Add(inst, c, size * .7f);
            }
            lod0.Upload(); lod1.Upload();
        }

        public void Draw()
        {
            if (!ok || count == 0) return;
            lod0.Draw(); lod1.Draw();
        }

        public void Dispose()
        {
            lod0?.Dispose(); lod1?.Dispose();
            if (material != null) UnityEngine.Object.Destroy(material);
            ok = false;
        }
    }
}
