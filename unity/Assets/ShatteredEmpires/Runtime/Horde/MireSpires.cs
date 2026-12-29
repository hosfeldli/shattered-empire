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
    /// spire is drawn with the Worm's shader (SE/MireWorm) as a form of the mass (below). It rises out of
    /// the slick as it grows, sways a little, its bands brighten as its next glob comes due and flare when it fires
    /// (NoteShot, from the 'glob' event), it slumps and melts as it burns or withers. A dozen at most: fixed arrays, no
    /// per-frame allocation, nothing at all while there are none.
    /// blightfx (2026-12-22): before each glob the spire swells and its tip glows hotter (<see cref="TipFx"/>: sparks and
    /// a glow at the mouth); shot down or withered (<see cref="NoteDeath"/>) it slumps, leans over and withers into the slick
    /// over <see cref="DeathTime"/> s instead of vanishing.
    /// fb/tidemass (2026-12-29; the user: enemies "should be forms of the mass and not different entities"): no longer a
    /// Blender stalk but the mass piled into a tower (<see cref="MireForms"/>): a tapering stack of fused lobes of the
    /// crawling-body hide, swaying, with a maw at its crown, live creatures climbing up it in spirals and more streaming in
    /// over the ground to its foot; it heaps up from the slick as it grows, sheds bodies as it is hurt, and slumps and
    /// topples apart into creatures as it dies.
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

        struct Track
        {
            public int Id, State;
            public float X, Z, Health, Grown, Seen, ShotAt, Seed, DiedAt, TipAt, ShedHp;
            public bool Burst;
        }

        /// <summary>blightfx: seconds a spire that was shot down takes to slump and wither away.</summary>
        public const float DeathTime = 2.6f;
        /// <summary>blightfx (null: off): the swelling tip before a glob, (map point of the mouth, 0..1 how near the shot).</summary>
        public System.Action<float3, float> TipFx;
        /// <summary>blightfx: the death slump is drawn (off: a spire vanishes when the server stops sending it).</summary>
        public bool Fx = true;

        readonly Track[] tracks = new Track[Max];
        int count;
        readonly MireForms forms;
        readonly MireForms.Lobe[] lobe = new MireForms.Lobe[Stack + 1];
        const int Stack = 9;
        bool ok;

        public MireSpires()
        {
            forms = new MireForms(new[] { new Color(1f, .34f, .06f, 1f) }, "Mire spire");
            ok = forms.Ok;
        }

        public int Count => count;

        /// <summary>fb/tidemass: each spire as a form disc for the crowd (MireCrowd): the bodies round it heap up its foot.</summary>
        public void AddDiscs(MireCrowdBase crowd)
        {
            for (int i = 0; i < count; i++)
                if (tracks[i].DiedAt <= 0f) crowd.AddDisc(tracks[i].X, tracks[i].Z, .1f * (.4f + .6f * Mathf.Clamp01(tracks[i].Grown)), 2f + .08f * Mathf.Clamp01(tracks[i].Grown));
        }

        public void Clear() { count = 0; forms?.Begin(); }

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
                    tracks[count] = new Track { Id = s.Id, ShotAt = -100f, Seed = (s.Id * .6180339f) % 1f, ShedHp = 1f };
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

        /// <summary>
        /// Per frame (only while there are spires; before MireBodies.Update, so the creatures climbing them go out with this
        /// frame's bodies): each spire's tower of lobes, its maw, its climbers and feeders.
        /// </summary>
        public void Update(WorldModel world, Vector3 eye, float camX, float time, MireBodies bodies = null, Camera cam = null)
        {
            if (!ok) return;
            forms.Begin();
            if (count == 0 || world == null || !world.Ready) { forms.Upload(); return; }
            float pixK = cam != null && !cam.orthographic ? cam.pixelHeight / (2f * Mathf.Tan(cam.fieldOfView * .5f * Mathf.Deg2Rad)) : 1000f;
            groundAt ??= world.GroundHeight;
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
                float sx = .035f * Mathf.Sin(time * .7f + t.Seed * 6.3f) + kick + melt * .25f + dk * (t.Seed < .5f ? 1.1f : -1.1f), sz = .03f * Mathf.Sin(time * .53f + t.Seed * 11f) + dk * .5f;
                // the glow: charging toward the next glob (brightening), a flare as it fires; dimmer as it is hurt
                float charge = Mathf.Clamp01(since / Cooldown);
                float glow = t.State == 0 ? .35f + .3f * grow : .45f + .45f * charge * charge + (since < .6f ? (1f - since / .6f) * 1.2f : 0f);
                glow *= .6f + .4f * Mathf.Clamp01(t.Health);
                if (t.State == 2) glow += .6f;   // burning: the tar boils
                glow += swell * 1.3f;
                if (dk > 0f) glow *= 1f - dk;
                // ---- the tower: a tapering stack of lobes along a bending spine (the lean grows toward the crown)
                Vector3 prev = p;
                float baseR = size * .16f, tipR = size * .045f;
                for (int j = 0; j < Stack; j++)
                {
                    float t1 = (j + 1f) / Stack, tm = (j + .5f) / Stack;
                    float tw = time * .6f + t.Seed * 7f + tm * 4f;
                    var q = p + new Vector3(sx * t1 * t1 * size * 1.4f + Mathf.Sin(tw) * .012f * size * tm, t1 * size, -(sz * t1 * t1 * size * 1.4f) + Mathf.Cos(tw) * .012f * size * tm);
                    float rr = Mathf.Lerp(baseR, tipR, tm) * (1f + (j == Stack - 1 ? .12f * swell : 0f)) * (1f + .08f * Mathf.Sin(time * 2.3f + j * 1.7f + t.Seed));
                    lobe[j] = new MireForms.Lobe { C = (prev + q) * .5f, Axis = (q - prev).normalized, R = rr, Len = (q - prev).magnitude * 1.6f, Melt = melt * (1f - tm * .5f), Glow = glow * (.5f + tm * .9f) };
                    prev = q;
                }
                lobe[Stack] = new MireForms.Lobe { C = p + Vector3.up * size * .03f, Axis = Vector3.up, R = baseR * 1.7f, Len = size * .12f, Melt = .75f, Glow = glow * .4f };
                forms.AddLobes(0, lobe, Stack + 1, t.Seed * 10f, 1.4f);
                var crown = (prev - lobe[Stack - 1].C).normalized;
                forms.AddMaw(prev + crown * tipR * .3f, crown, tipR * 1.9f * (1f + .25f * swell), glow * 1.4f, t.Seed);
                if (TipFx != null && swell > .15f && time >= t.TipAt)
                {
                    t.TipAt = time + .08f;
                    TipFx(new float3(t.X, prev.y, t.Z), swell);
                }
                // ---- its creatures: climbing up it in spirals, streaming in to its foot; flung off as it topples
                if (bodies != null)
                {
                    float dist = Mathf.Max(.01f, Vector3.Distance(eye, p + Vector3.up * size * .4f));
                    float cpx = pixK / dist * M;
                    uint id = (uint)(t.Id * 2654435761u + 77u);
                    forms.Clingers(bodies, lobe, Stack, Mathf.RoundToInt(150f * grow * (1f - dk)), M, cpx, id, time);
                    forms.Streamers(bodies, p, baseR * 1.4f, size * .6f, dk > 0f ? 0 : 24, M, cpx, id, time, groundAt);
                    if (t.Health < t.ShedHp - .05f) { MireForms.Shed(bodies, lobe, Stack, Mathf.Min(16, Mathf.RoundToInt((t.ShedHp - t.Health) * 90f)), .8f, id ^ (uint)(time * 60f), time); t.ShedHp = t.Health; }
                    else if (t.Health > t.ShedHp) t.ShedHp = t.Health;
                    if (dk > 0f && !t.Burst) { t.Burst = true; MireForms.Shed(bodies, lobe, Stack, 40, 1.2f, id + 5u, time); }
                }
            }
            forms.Upload();
        }

        const float M = 1f / 25f;
        System.Func<float, float, float> groundAt;

        public void Draw()
        {
            if (!ok || count == 0) return;
            forms.Draw();
        }

        public void Dispose()
        {
            forms?.Dispose();
            ok = false;
        }
    }
}
