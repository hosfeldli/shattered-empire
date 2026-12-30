using System;
using System.Collections.Generic;
using SE.Core.World;
using Unity.Mathematics;
using UnityEngine;
using UnityEngine.Rendering;

namespace SE.Runtime.Horde
{
    /// <summary>
    /// The Worm (2026-12-19, server mireWorm.js; mockups docs/feedback/2026-12-18/blight-mockups/worm/): on a boss wave part
    /// of the Mire fuses into one huge tar worm. The server sends each worm's phase and its two points ('wm'); the whole
    /// motion is drawn from them here:
    ///   gather  a ridged column coiling up out of the slick where the mass streams in (taller as its mass grows);
    ///   arc     a parabola from where it rose to where it lands; the tail still comes out of the ground at the start;
    ///   under   the rest of the body follows the head down into the splash (melting into the tar, which the server pours
    ///           into the field: MireSurface draws the pool), then a churning mound ploughs under the ground to the
    ///           eruption point (low tar humps, spores and dirt).
    /// The body is a chain of segments (one procedural ridged segment mesh with a molten band in its groove) and a maw
    /// (a ring of teeth round a molten throat), drawn as two instanced batches (HordeBatch: SE/MireWorm reads the same
    /// 64-byte records as the creatures). A few worms at most; fixed arrays, no per-frame allocation.
    ///
    /// A mass of bodies (2026-12-20, mirevol lane; the user: "the worm looks way too simple, they need to be a flowing worm
    /// mass"): the hide is knobbly and drawn as crawling bodies streaming from the tail to the maw (SE/MireWorm), and some
    /// 18 creatures a segment clamber all over it (MireBodies clingers: the creatures' own model, clips and levels of
    /// detail), carried along it toward the head in layers, sinking back in at the ends; bodies keep falling off (more in the
    /// air and where it melts into the ground) and tumble into the mass. Gathering, the swarm streams in over the ground in
    /// spirals and climbs the column; under the ground the mound's humps boil with bodies.
    ///
    /// Surfacing and the weak point (blightfx, 2026-12-22): in the last <see cref="SurfaceLead"/> s under the ground the
    /// earth over the eruption point cracks and lifts in a ring with dust (<see cref="SurfaceFx"/>, a heave in the slick:
    /// MireWounds) before it bursts out; while it stands reared up or leaps, a molten core pulses in its back a third of the
    /// way down (an extra glowing segment, SE/MireWorm extra.w 2; <see cref="CoreFx"/> its sparks): where to aim.
    /// </summary>
    public sealed class MireWorms : IDisposable
    {
        /// <summary>One worm as the server sent it (HordeState.Worms).</summary>
        public struct Info
        {
            public int Id, Phase;
            public float Elapsed, Duration, X0, Z0, X1, Z1, Apex, Mass, Health, At;
        }

        public const int Max = 4, Segs = 22;
        /// <summary>Creatures clinging to each segment, streaming in toward the gathering column, boiling on a mound hump.</summary>
        public const int PerSeg = 18, Streamers = 140, PerHump = 34, LipBodies = 40;
        const float Flow = 6f;              // metres a second the hide and its bodies stream toward the head
        const float M = 1f / 25f;            // world units a metre
        const float SegLen = 2.6f * M;       // a segment's spacing along the body
        const float Radius = 3.1f * M;       // full-size body radius (the mockups: ~6 m thick)

        struct Track
        {
            public int Id, Phase;
            public float Start, Duration, X0, Z0, X1, Z1, Apex, Mass, Health, Seen;
            // the arc before the current phase (the body still falling into the ground after the impact)
            public float PX0, PZ0, PX1, PZ1, PApex, PDuration;
            public bool HasPrev;
            public float NextFx;
            // a swat (2026-12-19, server mireWorm.js swat): the head snaps at an aircraft (map coords) for a moment
            public float SwatAt;
            public Vector3 SwatAim;
            // its death (wormdeath 2026-12-22, the server's 'worm' ty 'die'): the pose frozen at that moment (FrozenE into
            // the phase) collapses for DeathTime and is gone; Burst: the one spray of bodies still to throw
            public bool Dying, Burst;
            public float DieAt, FrozenE;
        }

        /// <summary>Seconds a dead worm's body takes to collapse into the tar before it is gone.</summary>
        public const float DeathTime = 1.8f;
        // the last worms that died (ids): a repeated 'die' for one of them plays nothing and never brings its track back
        readonly int[] deadIds = new int[8];
        int deadNext;
        bool IsDead(int id) { for (int i = 0; i < deadIds.Length; i++) if (deadIds[i] == id && id != 0) return true; return false; }

        readonly Track[] tracks = new Track[Max];
        int count;
        readonly HordeBatch body, maw;
        readonly Material material;
        readonly Vector3[] pos = new Vector3[Segs + 2];
        readonly bool[] under = new bool[Segs + 2];
        readonly float[] melts = new float[Segs + 2];
        readonly Vector3[] humps = new Vector3[4];
        readonly float[] humpR = new float[4];
        int humpCount;
        float fallAcc;
        bool ok;
        /// <summary>blightfx: seconds before an eruption that the ground starts to crack and lift.</summary>
        public const float SurfaceLead = 1.6f;
        /// <summary>blightfx (null: off): the ground cracking over an eruption to come, (map point on the ground, ring radius, 0..1 how near).</summary>
        public Action<float3, float, float> SurfaceFx;
        /// <summary>blightfx (null: off): the core's sparks, (map point, pulse 0..1).</summary>
        public Action<float3, float> CoreFx;
        /// <summary>blightfx (null: off): the slick heaves over an eruption to come.</summary>
        public MireWounds Wounds;
        float coreFxAt;

        public MireWorms()
        {
            var shader = Resources.Load<Shader>("Shaders/MireWorm");
            if (shader == null) { Debug.LogError("Shattered Empires: missing shader Shaders/MireWorm; the Worm will not draw"); return; }
            material = new Material(shader) { name = "Mire worm", enableInstancing = false };
            body = new HordeBatch(SegmentMesh(), material, Max * (Segs + 8), ShadowCastingMode.On);
            maw = new HordeBatch(MawMesh(), material, Max, ShadowCastingMode.On);
            ok = true;
        }

        public void Clear() { count = 0; body?.Clear(); maw?.Clear(); Array.Clear(deadIds, 0, deadIds.Length); deadNext = 0; }

        /// <summary>
        /// The server's 'worm' ty 'die' for worm <paramref name="id"/>: its body collapses from where it was (DeathTime) and
        /// is gone. True the first time only: the caller plays the death's effects once, whatever arrives after it.
        /// </summary>
        public bool NoteDeath(int id, float time)
        {
            if (IsDead(id)) return false;
            deadIds[deadNext] = id; deadNext = (deadNext + 1) % deadIds.Length;
            for (int i = 0; i < count; i++)
            {
                ref var t = ref tracks[i];
                if (t.Id != id) continue;
                t.Dying = true; t.Burst = true; t.DieAt = time; t.FrozenE = Mathf.Max(0f, time - t.Start);
                break;
            }
            return true;
        }

        /// <summary>Worms drawn now (alive or collapsing).</summary>
        public int Count => count;
        /// <summary>Whether worm <paramref name="id"/> is drawn now (alive, or its body still collapsing).</summary>
        public bool Has(int id) { for (int i = 0; i < count; i++) if (tracks[i].Id == id) return true; return false; }

        /// <summary>The server's worms this snapshot (only when a horde block arrived): track ids and phases.</summary>
        public void Sync(List<Info> worms, float time)
        {
            // keep the tracks that are still sent, in place; add new ones
            int keep = 0;
            for (int i = 0; i < count; i++)
            {
                bool still = false;
                if (tracks[i].Dying) still = time - tracks[i].DieAt < DeathTime;   // a dead one: until its body has collapsed
                else for (int k = 0; k < worms.Count; k++) if (worms[k].Id == tracks[i].Id) { still = true; break; }
                if (still) tracks[keep++] = tracks[i];
            }
            count = keep;
            for (int k = 0; k < worms.Count; k++)
            {
                var w = worms[k];
                if (IsDead(w.Id)) continue;   // dead: never brought back, whatever is still sent for it
                int i = 0;
                while (i < count && tracks[i].Id != w.Id) i++;
                if (i == count)
                {
                    if (count >= Max) continue;
                    tracks[count] = new Track { Id = w.Id, Phase = -1, SwatAt = -100f };
                    count++;
                }
                ref var t = ref tracks[i];
                float start = w.At - w.Elapsed;
                if (t.Phase != w.Phase)
                {
                    // a new phase: an arc that ends becomes the previous arc (the body follows the head into the ground)
                    t.HasPrev = t.Phase == 1 && w.Phase == 2;
                    if (t.HasPrev) { t.PX0 = t.X0; t.PZ0 = t.Z0; t.PX1 = t.X1; t.PZ1 = t.Z1; t.PApex = t.Apex; t.PDuration = t.Duration; }
                    t.Phase = w.Phase; t.Start = start;
                }
                else if (Mathf.Abs(start - t.Start) > .3f) t.Start = start;   // drifted: resynchronise
                t.Duration = Mathf.Max(.1f, w.Duration);
                t.X0 = w.X0; t.Z0 = w.Z0; t.X1 = w.X1; t.Z1 = w.Z1; t.Apex = w.Apex; t.Mass = w.Mass; t.Health = w.Health; t.Seen = time;
            }
        }

        /// <summary>Per frame: every worm's segments and maw; the mound's spores and dirt (fx) while it burrows.</summary>
        public void Update(WorldModel world, float camX, float time, Action<float3, float> moundFx, MireBodies bodies = null, float dt = 0f)
        {
            body.Clear(); maw.Clear();
            if (!ok || world == null || !world.Ready) return;
            for (int i = 0; i < count; i++)
            {
                ref var t = ref tracks[i];
                // dying (wormdeath): c 0..1 through the collapse; the pose stays where it died
                float c = t.Dying ? Mathf.Clamp01((time - t.DieAt) / DeathTime) : 0f;
                if (t.Dying ? c >= 1f : time - t.Seen > 3f) continue;   // collapsed; or the server stopped sending it (a new map, the match ended)
                float e = t.Dying ? t.FrozenE : time - t.Start;
                float r = Radius * (.62f + .38f * Mathf.Clamp01(t.Mass)) * (1f - .35f * c);
                float glow = (.55f + .45f * Mathf.Clamp01(t.Health)) * (1f - c);
                int n = 0;
                humpCount = 0;
                switch (t.Phase)
                {
                    case 0: n = Gather(world, ref t, e, r, bodies, time); break;
                    case 1: n = Arc(world, t.X0, t.Z0, t.X1, t.Z1, t.Apex, t.Duration, e / t.Duration); if (!t.Dying) Snap(ref t, n, time); break;
                    case 2:
                        if (t.HasPrev && e < t.PDuration * .9f) n = Arc(world, t.PX0, t.PZ0, t.PX1, t.PZ1, t.PApex, t.PDuration, 1f + e / t.PDuration);
                        Mound(world, ref t, e, r * (1f - c), camX, time, t.Dying ? null : moundFx, bodies);
                        break;
                }
                if (t.Dying) Collapse(world, n, r, c);
                // blightfx: the eruption to come: the ground cracks and lifts in a ring over it
                if (!t.Dying && t.Phase == 2 && (SurfaceFx != null || Wounds != null))
                {
                    float left = t.Duration - e;
                    if (left < SurfaceLead && left > -.15f)
                    {
                        float s = Mathf.Clamp01(1f - left / SurfaceLead);
                        float ringR = .55f + .25f * Mathf.Clamp01(t.Mass);
                        Wounds?.SetHeave(t.Id, t.X1, t.Z1, ringR, s, time);
                        SurfaceFx?.Invoke(new float3(t.X1, world.GroundHeight(t.X1, t.Z1), t.Z1), ringR, s);
                    }
                }
                if (t.Burst && bodies != null) { t.Burst = false; Spill(world, bodies, n, r, t.Id, camX, time); }
                Emit(world, camX, n, r, glow, t.Id, time, t.Phase == 0 ? 1f : c);
                if (!t.Dying && (t.Phase == 0 || t.Phase == 1) && (CoreFx != null || Wounds != null)) Core(world, camX, n, r, t.Id, time, t.Health);
                if (bodies != null)
                {
                    float shift = n > 0 ? world.Grid.NearX(pos[0].x, camX) - pos[0].x : 0f;
                    // a dying body sheds its creatures as it slumps (many more fall off than in the air)
                    Clingers(world, bodies, n, r, t.Id, time, dt, shift, t.Dying ? 60f : t.Phase == 1 ? 7f : 3f);
                    if (t.Phase == 0 && !t.Dying) Stream(world, bodies, ref t, e, r, camX, time);
                    if (!t.Dying) Lip(bodies, n, r, t.Id, time, shift);
                    Boil(bodies, t.Id, time);
                }
            }
            body.Upload(); maw.Upload();
        }

        // ------------------------------------------------------------------ the shapes of each phase (map coords: x, height, z)

        /// <summary>Gathering: a column coiling up out of the slick, as tall as the mass it holds.</summary>
        int Gather(WorldModel world, ref Track t, float e, float r, MireBodies bodies, float time)
        {
            int n = Mathf.Clamp(Mathf.RoundToInt(Segs * Mathf.Clamp01(t.Mass)), 2, Segs);
            // the column rises out of the heap's top, not the ground under it
            float g = world.GroundHeight(t.X0, t.Z0) + (bodies != null ? bodies.HeapTop(t.X0, t.Z0, time) : 0f);
            for (int i = 0; i < n; i++)
            {
                // head first: the top of the coil
                float k = (n - 1 - i) / (float)Segs;
                float a = k * 9f + e * .9f;
                float rr = r * 1.6f * (1f - k * .5f);
                pos[i] = new Vector3(t.X0 + Mathf.Cos(a) * rr, g + k * Segs * SegLen * .55f - r * .4f, t.Z0 + Mathf.Sin(a) * rr);
                under[i] = false;
            }
            return n;
        }

        /// <summary>
        /// A leap from (x0, z0) to (x1, z1) with the head at u (0..1 in the air; past 1 the head is in the ground); every
        /// segment trails it along the same parabola, and below 0 (the tail still coming out) or past 1 (gone in) it is under.
        /// </summary>
        int Arc(WorldModel world, float x0, float z0, float x1, float z1, float apex, float duration, float u)
        {
            float dx = x1 - x0, dz = z1 - z0, len = Mathf.Max(.3f, Mathf.Sqrt(dx * dx + dz * dz));
            // the path's length (horizontal plus the climb) in parameter units: segments keep their spacing in the air
            float du = SegLen / Mathf.Sqrt(len * len + 4f * apex * apex);
            float g0 = world.GroundHeight(x0, z0), g1 = world.GroundHeight(x1, z1);
            int n = 0;
            for (int i = 0; i < Segs; i++)
            {
                float s = u - i * du;
                Vector3 p;
                if (s < 0f) { p = new Vector3(x0, g0 + s * len * 2f, z0); under[n] = s * len * 2f < -Radius * 1.2f; }        // still coming out of the hole
                else if (s > 1f) { p = new Vector3(x1, g1 - (s - 1f) * len * 2f, z1); under[n] = (s - 1f) * len * 2f > Radius * 1.2f; }   // gone in
                else
                {
                    float x = x0 + dx * s, z = z0 + dz * s;
                    p = new Vector3(x, Mathf.Lerp(g0, g1, s) + 4f * apex * s * (1f - s), z);
                    under[n] = false;
                }
                pos[n++] = p;
            }
            return n;
        }

        /// <summary>
        /// Its death (wormdeath): the body in pos[0..n) slumps under its own weight into the tar over the collapse (c 0..1):
        /// every segment falls (gravity: c squared) toward the ground and sinks into it, the highest falling first and
        /// farthest, the head toppling a moment before the tail; what is under the ground is no longer drawn.
        /// </summary>
        void Collapse(WorldModel world, int n, float r, float c)
        {
            for (int i = 0; i < n; i++)
            {
                float s = Mathf.Clamp01(c * 1.35f - .35f * i / Mathf.Max(1, n - 1));
                s *= s;
                float g = world.GroundHeight(pos[i].x, pos[i].z);
                float floor = g - r * 2.2f * s;   // it sinks into the slick as it lands
                float y = Mathf.Lerp(pos[i].y, floor, s);
                pos[i] = new Vector3(pos[i].x, y, pos[i].z);
                if (y < g - r * 1.2f) under[i] = true;
            }
        }

        /// <summary>
        /// Its death, once: the mass that formed it bursts apart, creatures flung off every segment (and off the mound's humps
        /// when it died under the ground) to tumble down into the tar (MireBodies fallers).
        /// </summary>
        void Spill(WorldModel world, MireBodies bodies, int n, float r, int id, float camX, float time)
        {
            uint seed = (uint)id * 2246822519u ^ (uint)(time * 60f);
            int k = 0;
            float shift = n > 0 ? world.Grid.NearX(pos[0].x, camX) - pos[0].x : 0f;   // one image near the camera (the head decides, as in Emit)
            for (int i = 0; i < n; i++)
            {
                if (under[i]) continue;
                var c = new Vector3(pos[i].x + shift, pos[i].y, -pos[i].z);
                for (int j = 0; j < 5; j++, k++)
                {
                    uint h = Pcg(seed + (uint)k * 97u);
                    float a = U(h, 0) * 6.2832f, el = Mathf.Lerp(-.3f, 1.1f, U(h, 1));
                    var dir = new Vector3(Mathf.Cos(a) * Mathf.Cos(el), Mathf.Sin(el), Mathf.Sin(a) * Mathf.Cos(el));
                    bodies.AddFaller(c + dir * r * 1.05f, dir * (.5f + .7f * U(h, 2)) + Vector3.up * .45f, time, U(h, 3) * 10f);
                }
            }
            for (int j = 0; j < humpCount; j++)
                for (int q = 0; q < 14; q++, k++)
                {
                    uint h = Pcg(seed + (uint)k * 97u);
                    float a = U(h, 0) * 6.2832f, el = Mathf.Lerp(.35f, 1.3f, U(h, 1));
                    var dir = new Vector3(Mathf.Cos(a) * Mathf.Cos(el), Mathf.Sin(el), Mathf.Sin(a) * Mathf.Cos(el));
                    bodies.AddFaller(humps[j] + dir * humpR[j], dir * (.45f + .6f * U(h, 2)) + Vector3.up * .6f, time, U(h, 3) * 10f);
                }
        }

        /// <summary>A swat ('worm' event ty 'swat'): worm <paramref name="id"/>'s head snaps at the aircraft at (x, y, z) (map coordinates, y the height).</summary>
        public void NoteSwat(int id, float x, float y, float z, float time)
        {
            for (int i = 0; i < count; i++)
                if (tracks[i].Id == id) { tracks[i].SwatAt = time; tracks[i].SwatAim = new Vector3(x, y, z); return; }
        }

        /// <summary>The head and the neck behind it lunge at the swatted aircraft and recoil (.45 s), on top of the arc.</summary>
        void Snap(ref Track t, int n, float time)
        {
            float e = time - t.SwatAt;
            if (e < 0f || e > .45f || n < 2) return;
            float k = Mathf.Sin(e / .45f * Mathf.PI);
            for (int i = 0; i < Mathf.Min(7, n); i++)
                pos[i] = Vector3.Lerp(pos[i], t.SwatAim, k * .85f * (1f - i / 7f));
        }

        /// <summary>The mound: low tar humps ploughing under the ground toward the eruption point, kicking up spores and dirt.</summary>
        void Mound(WorldModel world, ref Track t, float e, float r, float camX, float time, Action<float3, float> moundFx, MireBodies bodies)
        {
            float k = Mathf.Clamp01(e / t.Duration);
            float dx = t.X1 - t.X0, dz = t.Z1 - t.Z0, len = Mathf.Max(.01f, Mathf.Sqrt(dx * dx + dz * dz));
            float fx = dx / len, fz = dz / len;
            float hx = t.X0 + dx * k, hz = t.Z0 + dz * k;
            // the humps: the head's the biggest, the rest smaller behind it, each heaving
            for (int i = 0; i < 4; i++)
            {
                float back = i * r * 2.4f;
                float x = hx - fx * back, z = hz - fz * back;
                if (Vector2.Dot(new Vector2(x - t.X0, z - t.Z0), new Vector2(fx, fz)) < 0f) break;
                // the humps heave up through the heap's top (under the ground they were hidden under the mass)
                float g = world.GroundHeight(x, z) + (bodies != null ? bodies.HeapTop(x, z, time) : 0f);
                float heave = 1f + .15f * Mathf.Sin(time * 5f + i * 1.7f);
                float s = r * (1.25f - i * .22f) * heave;
                var p = new Vector3(world.Grid.NearX(x, camX), g - s * .35f, -z);
                var inst = new HordeInstance
                {
                    PosYaw = new float4((float3)p, s * 1.2f),
                    Motion = new float4(fx, 0f, -fz, s * 2.6f),
                    Events = new float4(.35f, t.Id * 1.37f + i, 1f, SegLen),
                    Extra = new float4(0f, i, Flow * .5f, 1f),
                };
                if (humpCount < humps.Length) { humps[humpCount] = p + new Vector3(0f, s * .15f, 0f); humpR[humpCount++] = s * 1.15f; }
                body.Add(inst, new float3(p.x, p.y, p.z), s * 2f);
            }
            if (moundFx != null && time >= t.NextFx)
            {
                t.NextFx = time + .35f;
                moundFx(new float3(hx, world.GroundHeight(hx, hz), hz), .7f);
            }
        }

        /// <summary>The segments in pos[0..n) (head first) as instances; the maw on the head.</summary>
        void Emit(WorldModel world, float camX, int n, float r, float glow, int id, float time, float melt)
        {
            if (n < 2) return;
            // one image of the worm near the camera on a wrapping map (the head decides)
            float shift = world.Grid.NearX(pos[0].x, camX) - pos[0].x;
            for (int i = 0; i < n; i++)
            {
                if (under[i]) continue;
                var a = i > 0 ? pos[i - 1] : pos[i];
                var b = i < n - 1 ? pos[i + 1] : pos[i];
                var f = a - b;   // toward the head
                // each segment spans the gap to its neighbours (on a steep rise or a fall the points spread past SegLen: the
                // segments came apart into stacked discs)
                float span = Mathf.Max(SegLen * 1.05f, f.magnitude * (i > 0 && i < n - 1 ? .5f : 1f) * 1.25f);
                if (f.sqrMagnitude < 1e-8f) f = new Vector3(1, 0, 0);
                f.Normalize();
                // taper: the tail third thins to 40 %
                float k = i / (float)(Segs - 1);
                float rs = r * (k < .6f ? 1f : 1f - (k - .6f) / .4f * .6f);
                var p = new Vector3(pos[i].x + shift, pos[i].y, -pos[i].z);
                float g = world.GroundHeight(pos[i].x, pos[i].z);
                // near the ground (coming out, going in, the gathering's base) the tar melts into the slick
                float m = Mathf.Max(melt * Mathf.Clamp01(1f - (pos[i].y - g) / (r * 4f)), Mathf.Clamp01(1f - (pos[i].y - g + r) / (r * 2.5f)));
                melts[i] = m;
                var inst = new HordeInstance
                {
                    PosYaw = new float4((float3)p, rs),
                    Motion = new float4(f.x, f.y, -f.z, span),
                    Events = new float4(glow, id * 1.37f, m, SegLen),
                    Extra = new float4(0f, i, Flow, 1f),
                };
                body.Add(inst, new float3(p.x, p.y, p.z), Mathf.Max(rs, SegLen) * 1.4f);
            }
            if (under[0]) return;
            var hf = (pos[0] - pos[1]);
            if (hf.sqrMagnitude < 1e-8f) hf = Vector3.up;
            hf.Normalize();
            var hp = new Vector3(pos[0].x + shift, pos[0].y, -pos[0].z) + new Vector3(hf.x, hf.y, -hf.z) * SegLen * .55f;
            var mi = new HordeInstance
            {
                PosYaw = new float4((float3)hp, r * 1.08f),
                Motion = new float4(hf.x, hf.y, -hf.z, r * 1.2f),
                Events = new float4(glow, id * 1.37f, 0f, SegLen),
                Extra = new float4(0f, -1f, Flow, 1f),
            };
            maw.Add(mi, new float3(hp.x, hp.y, hp.z), r * 2f);
        }

        /// <summary>
        /// blightfx: the weak point: a molten core bulging out of the back a third of the way down the body, pulsing (faster
        /// as it is hurt), drawn as one more body instance that SE/MireWorm lights from within (extra.w 2).
        /// </summary>
        void Core(WorldModel world, float camX, int n, float r, int id, float time, float health)
        {
            if (n < 4) return;
            int ci = Mathf.Clamp(n / 3, 2, n - 2);
            if (under[ci]) return;
            float shift = world.Grid.NearX(pos[0].x, camX) - pos[0].x;
            var f = pos[ci - 1] - pos[ci + 1];
            if (f.sqrMagnitude < 1e-8f) f = Vector3.up;
            f.Normalize();
            var fu = new Vector3(f.x, f.y, -f.z);
            var upRef = Mathf.Abs(fu.y) > .97f ? Vector3.right : Vector3.up;
            var right = Vector3.Cross(upRef, fu).normalized;
            var up = Vector3.Cross(fu, right);
            if (up.y < 0f) up = -up;
            float rate = 4.5f + 4f * (1f - Mathf.Clamp01(health));
            float pulse = .5f + .5f * Mathf.Sin(time * rate + id);
            float rc = r * (.48f + .08f * pulse);
            var p = new Vector3(pos[ci].x + shift, pos[ci].y, -pos[ci].z) + up * r * .72f;
            var inst = new HordeInstance
            {
                PosYaw = new float4((float3)p, rc),
                Motion = new float4(fu.x, fu.y, fu.z, rc * 1.5f),
                Events = new float4(.6f + .4f * pulse, id * 1.37f, 0f, SegLen),
                Extra = new float4(0f, ci, 0f, 2f),
            };
            body.Add(inst, new float3(p.x, p.y, p.z), rc * 2f);
            if (CoreFx != null && time >= coreFxAt)
            {
                coreFxAt = time + .1f;
                CoreFx(new float3(p.x - shift, p.y, -p.z), pulse);
            }
        }

        // ------------------------------------------------------------------ the bodies (MireBodies clingers)

        static uint Pcg(uint v)
        {
            uint state = v * 747796405u + 2891336453u;
            uint word = ((state >> (int)((state >> 28) + 4u)) ^ state) * 277803737u;
            return (word >> 22) ^ word;
        }

        static float U(uint h, int k) => Pcg(h + (uint)k * 2654435761u) * (1f / 4294967296f);

        /// <summary>SE/MireCreature's yaw / pitch / roll (RotY(yaw) RotX(-pitch) RotZ(roll), model +z forward, +y up) for a body facing fwd with its back to up (Unity space).</summary>
        internal static void Pose(Vector3 fwd, Vector3 up, out float yaw, out float pitch, out float roll)
        {
            fwd -= Vector3.Dot(fwd, up) * up;
            if (fwd.sqrMagnitude < 1e-8f) fwd = Vector3.Cross(up, Mathf.Abs(up.y) > .9f ? Vector3.right : Vector3.up);
            fwd.Normalize();
            yaw = Mathf.Atan2(fwd.x, fwd.z);
            pitch = Mathf.Asin(Mathf.Clamp(fwd.y, -1f, 1f));
            // the up vector taken back through the yaw and the pitch: what is left is the roll
            float cy = Mathf.Cos(-yaw), sy = Mathf.Sin(-yaw);
            var u1 = new Vector3(up.x * cy + up.z * sy, up.y, -up.x * sy + up.z * cy);
            float cp = Mathf.Cos(pitch), sp = Mathf.Sin(pitch);
            var u2 = new Vector3(u1.x, u1.y * cp - u1.z * sp, u1.y * sp + u1.z * cp);
            roll = Mathf.Atan2(-u2.x, u2.y);
        }

        /// <summary>
        /// Creatures all over the body in pos[0..n) (head first, map coords), carried from the tail to the head in layers,
        /// facing mostly the way they go, swirling slowly round it; they sink back into it at the ends. A few fall off a
        /// second (fallRate; more where it melts into the ground).
        /// </summary>
        void Clingers(WorldModel world, MireBodies bodies, int n, float r, int id, float time, float dt, float shift, float fallRate)
        {
            if (n < 2) return;
            int count = n * PerSeg;
            float cycle = (n - 1) * SegLen / (Flow * M);             // seconds from the tail to the head
            fallAcc += fallRate * dt;
            int falls = (int)fallAcc;
            fallAcc -= falls;
            uint fallSeed = (uint)(time * 997f);
            for (int k = 0; k < count; k++)
            {
                uint h = Pcg((uint)id * 7919u + (uint)k * 31u);
                float idx = (n - 1) * (1f - Frac(U(h, 0) + time / cycle));
                int i0 = Mathf.Min((int)idx, n - 2), i1 = i0 + 1;
                if (under[i0] || under[i1]) continue;
                float fr = idx - i0;
                var P = Vector3.Lerp(pos[i0], pos[i1], fr);
                var T = pos[Mathf.Max(i0 - 1, 0)] - pos[Mathf.Min(i1 + 1, n - 1)];
                var Tu = new Vector3(T.x, T.y, -T.z);
                if (Tu.sqrMagnitude < 1e-10f) Tu = Vector3.up;
                Tu.Normalize();
                var upRef = Mathf.Abs(Tu.y) > .97f ? Vector3.right : Vector3.up;
                var R = Vector3.Cross(upRef, Tu).normalized;
                var Uv = Vector3.Cross(Tu, R);
                float phi = U(h, 1) * 6.2832f + time * (U(h, 2) - .5f) * .9f;
                var radial = R * Mathf.Sin(phi) + Uv * Mathf.Cos(phi);
                var around = R * Mathf.Cos(phi) - Uv * Mathf.Sin(phi);
                float kk = idx / (Segs - 1);
                float rs = r * (kk < .6f ? 1f : 1f - (kk - .6f) / .4f * .6f);
                int layer = (int)(U(h, 3) * 2.6f);
                float melt = Mathf.Lerp(melts[i0], melts[i1], fr);
                var pu = new Vector3(P.x + shift, P.y, -P.z) + radial * (rs * (1.02f + .3f * layer) * (1f + melt * .4f));
                float ends = Mathf.Clamp01(Mathf.Min(idx, n - 1 - idx) * 1.5f);
                float scale = M * (1.1f + .55f * U(h, 4)) * ends;
                if (scale < .002f) continue;
                // most crawl toward the head; some scramble across it
                float beta = U(h, 5) < .7f ? (U(h, 6) - .5f) * 1.3f : U(h, 6) * 6.2832f;
                beta += Mathf.Sin(time * 5f + U(h, 7) * 20f) * .35f;
                var dir = Tu * Mathf.Cos(beta) + around * Mathf.Sin(beta);
                Pose(dir, radial, out float yaw, out float pitch, out float roll);
                bodies.AddClinger(pu, yaw, pitch, roll, scale, 2, 0f, 2.6f + 1.4f * U(h, 8), U(h, 9) * 10f, .95f);
                // falling off: the chosen few are let go with the body's outward push
                if (falls > 0 && (Pcg(h ^ fallSeed) % (uint)count) < (uint)(falls * 2))
                {
                    falls--;
                    bodies.AddFaller(pu, radial * (.35f + .3f * U(h, 10)) + Vector3.up * .25f, time, U(h, 11) * 10f);
                }
            }
        }

        static float Frac(float v) => v - Mathf.Floor(v);

        /// <summary>The maw's lip: a ring of bodies seething round it, spilling in and climbing back out (a mouth of the swarm, not a tube).</summary>
        void Lip(MireBodies bodies, int n, float r, int id, float time, float shift)
        {
            if (n < 2 || under[0]) return;
            var hf = pos[0] - pos[1];
            if (hf.sqrMagnitude < 1e-8f) hf = Vector3.up;
            hf.Normalize();
            var Tu = new Vector3(hf.x, hf.y, -hf.z);
            var c = new Vector3(pos[0].x + shift, pos[0].y, -pos[0].z) + Tu * SegLen * .55f;
            var upRef = Mathf.Abs(Tu.y) > .97f ? Vector3.right : Vector3.up;
            var R = Vector3.Cross(upRef, Tu).normalized;
            var Uv = Vector3.Cross(Tu, R);
            for (int k = 0; k < LipBodies; k++)
            {
                uint h = Pcg((uint)id * 6007u + (uint)k * 41u);
                float phi = U(h, 0) * 6.2832f + time * (U(h, 1) - .5f) * 2.2f;
                var radial = R * Mathf.Sin(phi) + Uv * Mathf.Cos(phi);
                var around = R * Mathf.Cos(phi) - Uv * Mathf.Sin(phi);
                // in and out over the rim: a cycle from the outside of the lip over its edge into the throat
                float u = Frac(U(h, 2) + time * (.5f + .5f * U(h, 3)));
                float ang = Mathf.Lerp(-.6f, 2.2f, u);
                var nrm = radial * Mathf.Cos(ang) + Tu * Mathf.Sin(ang);
                var p = c + radial * r * 1.05f + nrm * r * .22f - Tu * r * .15f;
                var dir = Vector3.Cross(nrm, around) * (U(h, 4) < .5f ? 1f : -1f) + around * (Mathf.Sin(time * 6f + k) * .6f);
                Pose(dir, nrm, out float yaw, out float pitch, out float roll);
                float scale = M * (1.1f + .6f * U(h, 5)) * Mathf.Clamp01(Mathf.Min(u, 1f - u) * 8f);
                if (scale < .002f) continue;
                bodies.AddClinger(p, yaw, pitch, roll, scale, 2, 0f, 3.2f + 1.5f * U(h, 6), U(h, 7) * 10f, 1f);
            }
        }

        /// <summary>Gathering: the swarm streams in over the ground in spirals to the column's foot and is drawn into it.</summary>
        void Stream(WorldModel world, MireBodies bodies, ref Track t, float e, float r, float camX, float time)
        {
            float k = Mathf.Clamp01(e / Mathf.Max(1f, t.Duration));
            int count = (int)(Streamers * (1f - k * .6f));
            for (int i = 0; i < count; i++)
            {
                uint h = Pcg((uint)t.Id * 104729u + (uint)i * 17u);
                float u = Frac(U(h, 0) + time * (.16f + .12f * U(h, 1)));
                float far = r * (7f + 9f * U(h, 2));
                float rad = Mathf.Lerp(far, r * 1.3f, u);
                float spin = U(h, 4) < .5f ? 1f : -1f;
                float ang = U(h, 3) * 6.2832f + u * 2.4f * spin;
                float x = t.X0 + Mathf.Cos(ang) * rad, z = t.Z0 + Mathf.Sin(ang) * rad;
                float y = world.GroundHeight(x, z) + bodies.HeapTop(x, z, time);
                // the last stretch: up the column's foot
                if (u > .85f) y += (u - .85f) / .15f * r * 2.5f;
                // heading: inward along the spiral (map), to Unity (z flips)
                var inward = new Vector2(t.X0 - x, t.Z0 - z).normalized;
                var tangent = new Vector2(-inward.y, inward.x) * spin;
                var d = inward + tangent * .55f;
                var fwd = new Vector3(d.x, u > .85f ? 1.2f : 0f, -d.y);
                Pose(fwd, u > .85f ? new Vector3(-inward.x, .3f, inward.y).normalized : Vector3.up, out float yaw, out float pitch, out float roll);
                float scale = M * (1f + .4f * U(h, 5)) * Mathf.Clamp01((1f - u) * 7f) * Mathf.Clamp01(u * 10f);
                if (scale < .002f) continue;
                bodies.AddClinger(new Vector3(world.Grid.NearX(x, camX), y, -z), yaw, pitch, roll, scale, u > .85f ? 2 : 0, 0f, 2.8f + 1.2f * U(h, 6), U(h, 7) * 10f, .85f);
            }
        }

        /// <summary>Under the ground: the mound's humps boil with bodies heaving over each other.</summary>
        void Boil(MireBodies bodies, int id, float time)
        {
            for (int j = 0; j < humpCount; j++)
                for (int k = 0; k < PerHump; k++)
                {
                    uint h = Pcg((uint)id * 3571u + (uint)(j * PerHump + k) * 13u);
                    float th = U(h, 0) * 6.2832f + time * (U(h, 1) - .5f) * 1.6f;
                    float el = Mathf.Lerp(.15f, 1.35f, U(h, 2)) + Mathf.Sin(time * (3f + 3f * U(h, 3)) + k) * .18f;
                    var dir = new Vector3(Mathf.Cos(el) * Mathf.Cos(th), Mathf.Sin(el), Mathf.Cos(el) * Mathf.Sin(th));
                    int layer = (int)(U(h, 4) * 2.2f);
                    var p = humps[j] + dir * humpR[j] * (1f + .25f * layer);
                    float a = U(h, 5) * 6.2832f + time * (U(h, 6) - .5f) * 4f;
                    var t1 = Vector3.Cross(dir, Vector3.up);
                    if (t1.sqrMagnitude < 1e-6f) t1 = Vector3.right;
                    t1.Normalize();
                    var t2 = Vector3.Cross(dir, t1);
                    Pose(t1 * Mathf.Cos(a) + t2 * Mathf.Sin(a), dir, out float yaw, out float pitch, out float roll);
                    bodies.AddClinger(p, yaw, pitch, roll, M * (1f + .5f * U(h, 7)), 2, 0f, 3f + 1.5f * U(h, 8), U(h, 9) * 10f, 1f);
                }
        }

        public void Draw()
        {
            if (!ok) return;
            body.Draw(); maw.Draw();
        }

        public void Dispose()
        {
            body?.Dispose(); maw?.Dispose();
            if (material != null) { if (Application.isPlaying) UnityEngine.Object.Destroy(material); else UnityEngine.Object.DestroyImmediate(material); }   // edit mode too (MireWormsTests)
            ok = false;
        }

        // ------------------------------------------------------------------ meshes (local: +z toward the head, radius 1, length 1)

        /// <summary>
        /// One ridged segment: a lathe along +z (z -.5 .. .5) that bulges in its middle, a raised collar at its back with a
        /// molten band in the groove in front of it (vertex colour alpha 0 = glow), and a spine on its back.
        /// </summary>
        static Mesh SegmentMesh()
        {
            const int around = 18, along = 14;
            var v = new List<Vector3>(); var nrm = new List<Vector3>(); var col = new List<Color>(); var idx = new List<int>();
            for (int j = 0; j <= along; j++)
            {
                float z = -.5f + j / (float)along;
                float zr = (z + .5f);   // 0 at the back .. 1 at the front
                // profile: bulge, a collar at the back (zr .0-.15), a groove (zr .15-.27) where the band glows
                // 2026-12-20: a soft ring, not a hard collar (the hide's lumps of bodies, SE/MireWorm, give it its shape)
                float rad = .94f + .06f * Mathf.Sin(zr * Mathf.PI);
                if (zr < .15f) rad = 1f + .03f * Mathf.Sin(zr / .15f * Mathf.PI);
                else if (zr < .27f) rad = .9f;
                bool band = zr >= .15f && zr < .27f;
                for (int i = 0; i <= around; i++)
                {
                    float a = i / (float)around * Mathf.PI * 2f;
                    float c = Mathf.Cos(a), s = Mathf.Sin(a);
                    v.Add(new Vector3(c * rad, s * rad, z));
                    nrm.Add(new Vector3(c, s, 0f));
                    col.Add(new Color(1f, 1f, 1f, band ? 0f : 1f));
                }
            }
            for (int j = 0; j < along; j++)
                for (int i = 0; i < around; i++)
                {
                    int a = j * (around + 1) + i, b = a + 1, c = a + around + 1, d = c + 1;
                    idx.Add(a); idx.Add(c); idx.Add(b);
                    idx.Add(b); idx.Add(c); idx.Add(d);
                }
            // the spine: a cone on the back (+y), leaning back
            int baseI = v.Count;
            for (int i = 0; i < 6; i++)
            {
                float a = i / 6f * Mathf.PI * 2f;
                v.Add(new Vector3(Mathf.Cos(a) * .14f, .95f, Mathf.Sin(a) * .14f)); nrm.Add(new Vector3(Mathf.Cos(a), .3f, Mathf.Sin(a)).normalized); col.Add(Color.white);
            }
            v.Add(new Vector3(0f, 1.5f, -.25f)); nrm.Add(Vector3.up); col.Add(new Color(1f, 1f, 1f, .4f));
            for (int i = 0; i < 6; i++) { idx.Add(baseI + i); idx.Add(baseI + 6); idx.Add(baseI + (i + 1) % 6); }
            return Build("Mire worm segment", v, nrm, col, idx);
        }

        /// <summary>The maw: a thick lip ring at z 0, fourteen teeth hooking inward toward +z, a molten throat disc behind.</summary>
        static Mesh mawShared;
        /// <summary>The maw mesh, built once and shared (MireForms: the Spitter's and the spires' mouths).</summary>
        internal static Mesh MawMeshShared() => mawShared != null ? mawShared : (mawShared = MawMesh());

        static Mesh MawMesh()
        {
            var v = new List<Vector3>(); var nrm = new List<Vector3>(); var col = new List<Color>(); var idx = new List<int>();
            // lip: a torus (major 1, minor .25)
            const int ring = 20, tube = 8;
            for (int i = 0; i <= ring; i++)
            {
                float a = i / (float)ring * Mathf.PI * 2f;
                var c = new Vector3(Mathf.Cos(a), Mathf.Sin(a), 0f);
                for (int j = 0; j <= tube; j++)
                {
                    float b = j / (float)tube * Mathf.PI * 2f;
                    var nn = c * Mathf.Cos(b) + Vector3.forward * Mathf.Sin(b);
                    v.Add(c + nn * .25f); nrm.Add(nn); col.Add(Color.white);
                }
            }
            for (int i = 0; i < ring; i++)
                for (int j = 0; j < tube; j++)
                {
                    int a = i * (tube + 1) + j, b = a + 1, c = a + tube + 1, d = c + 1;
                    idx.Add(a); idx.Add(b); idx.Add(c);
                    idx.Add(b); idx.Add(d); idx.Add(c);
                }
            // teeth: thin cones from the lip toward the axis and forward
            for (int t = 0; t < 14; t++)
            {
                float a = t / 14f * Mathf.PI * 2f;
                var dir = new Vector3(Mathf.Cos(a), Mathf.Sin(a), 0f);
                var side = new Vector3(-dir.y, dir.x, 0f);
                var root = dir * .92f;
                var tip = dir * .4f + Vector3.forward * .55f;
                int b0 = v.Count;
                for (int k = 0; k < 3; k++)
                {
                    float ka = k / 3f * Mathf.PI * 2f;
                    var o = (side * Mathf.Cos(ka) + Vector3.forward * Mathf.Sin(ka)) * .09f;
                    v.Add(root + o); nrm.Add(o.normalized); col.Add(new Color(1f, 0f, 0f, 1f));   // g 0: a tooth (SE/MireWorm)
                }
                v.Add(tip); nrm.Add((tip - root).normalized); col.Add(new Color(1f, 0f, 0f, 1f));
                for (int k = 0; k < 3; k++) { idx.Add(b0 + k); idx.Add(b0 + 3); idx.Add(b0 + (k + 1) % 3); }
            }
            // the throat: a molten disc just inside the lip, facing forward
            int c0 = v.Count;
            v.Add(new Vector3(0f, 0f, -.2f)); nrm.Add(Vector3.forward); col.Add(new Color(1f, 1f, 1f, 0f));
            for (int i = 0; i <= ring; i++)
            {
                float a = i / (float)ring * Mathf.PI * 2f;
                v.Add(new Vector3(Mathf.Cos(a) * .85f, Mathf.Sin(a) * .85f, -.05f)); nrm.Add(Vector3.forward); col.Add(new Color(1f, 1f, 1f, 0f));
            }
            for (int i = 0; i < ring; i++) { idx.Add(c0); idx.Add(c0 + 1 + i); idx.Add(c0 + 2 + i); }
            return Build("Mire worm maw", v, nrm, col, idx);
        }

        static Mesh Build(string name, List<Vector3> v, List<Vector3> n, List<Color> c, List<int> idx)
        {
            var mesh = new Mesh { name = name };
            mesh.SetVertices(v);
            mesh.SetNormals(n);
            mesh.SetColors(c);
            mesh.SetTriangles(idx, 0);
            mesh.bounds = new Bounds(Vector3.zero, new Vector3(3f, 3f, 3f));
            mesh.UploadMeshData(true);
            return mesh;
        }
    }
}
