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
        }

        readonly Track[] tracks = new Track[Max];
        int count;
        readonly HordeBatch body, maw;
        readonly Material material;
        readonly Vector3[] pos = new Vector3[Segs + 2];
        readonly bool[] under = new bool[Segs + 2];
        bool ok;

        public MireWorms()
        {
            var shader = Resources.Load<Shader>("Shaders/MireWorm");
            if (shader == null) { Debug.LogError("Shattered Empires: missing shader Shaders/MireWorm; the Worm will not draw"); return; }
            material = new Material(shader) { name = "Mire worm", enableInstancing = false };
            body = new HordeBatch(SegmentMesh(), material, Max * (Segs + 8), ShadowCastingMode.On);
            maw = new HordeBatch(MawMesh(), material, Max, ShadowCastingMode.On);
            ok = true;
        }

        public void Clear() { count = 0; body?.Clear(); maw?.Clear(); }

        /// <summary>The server's worms this snapshot (only when a horde block arrived): track ids and phases.</summary>
        public void Sync(List<Info> worms, float time)
        {
            // keep the tracks that are still sent, in place; add new ones
            int keep = 0;
            for (int i = 0; i < count; i++)
            {
                bool still = false;
                for (int k = 0; k < worms.Count; k++) if (worms[k].Id == tracks[i].Id) { still = true; break; }
                if (still) tracks[keep++] = tracks[i];
            }
            count = keep;
            for (int k = 0; k < worms.Count; k++)
            {
                var w = worms[k];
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
        public void Update(WorldModel world, float camX, float time, Action<float3, float> moundFx)
        {
            body.Clear(); maw.Clear();
            if (!ok || world == null || !world.Ready) return;
            for (int i = 0; i < count; i++)
            {
                ref var t = ref tracks[i];
                if (time - t.Seen > 3f) continue;   // the server stopped sending it (a new map, the match ended)
                float e = time - t.Start;
                float r = Radius * (.62f + .38f * Mathf.Clamp01(t.Mass));
                float glow = .55f + .45f * Mathf.Clamp01(t.Health);
                int n = 0;
                switch (t.Phase)
                {
                    case 0: n = Gather(world, ref t, e, r); break;
                    case 1: n = Arc(world, t.X0, t.Z0, t.X1, t.Z1, t.Apex, t.Duration, e / t.Duration); Snap(ref t, n, time); break;
                    case 2:
                        if (t.HasPrev && e < t.PDuration * .9f) n = Arc(world, t.PX0, t.PZ0, t.PX1, t.PZ1, t.PApex, t.PDuration, 1f + e / t.PDuration);
                        Mound(world, ref t, e, r, camX, time, moundFx);
                        break;
                }
                Emit(world, camX, n, r, glow, t.Id, time, t.Phase == 0 ? 1f : 0f);
            }
            body.Upload(); maw.Upload();
        }

        // ------------------------------------------------------------------ the shapes of each phase (map coords: x, height, z)

        /// <summary>Gathering: a column coiling up out of the slick, as tall as the mass it holds.</summary>
        int Gather(WorldModel world, ref Track t, float e, float r)
        {
            int n = Mathf.Clamp(Mathf.RoundToInt(Segs * Mathf.Clamp01(t.Mass)), 2, Segs);
            float g = world.GroundHeight(t.X0, t.Z0);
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
        void Mound(WorldModel world, ref Track t, float e, float r, float camX, float time, Action<float3, float> moundFx)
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
                float g = world.GroundHeight(x, z);
                float heave = 1f + .15f * Mathf.Sin(time * 5f + i * 1.7f);
                float s = r * (1.25f - i * .22f) * heave;
                var p = new Vector3(world.Grid.NearX(x, camX), g - s * .55f, -z);
                var inst = new HordeInstance
                {
                    PosYaw = new float4((float3)p, s * 1.2f),
                    Motion = new float4(fx, 0f, -fz, s * 2.6f),
                    Events = new float4(.35f, t.Id * 1.37f + i, 1f, 1f),
                    Extra = new float4(time * .7f + i, i, 0f, 0f),
                };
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
                if (f.sqrMagnitude < 1e-8f) f = new Vector3(1, 0, 0);
                f.Normalize();
                // taper: the tail third thins to 40 %
                float k = i / (float)(Segs - 1);
                float rs = r * (k < .6f ? 1f : 1f - (k - .6f) / .4f * .6f);
                var p = new Vector3(pos[i].x + shift, pos[i].y, -pos[i].z);
                float g = world.GroundHeight(pos[i].x, pos[i].z);
                // near the ground (coming out, going in, the gathering's base) the tar melts into the slick
                float m = Mathf.Max(melt * Mathf.Clamp01(1f - (pos[i].y - g) / (r * 4f)), Mathf.Clamp01(1f - (pos[i].y - g + r) / (r * 2.5f)));
                var inst = new HordeInstance
                {
                    PosYaw = new float4((float3)p, rs),
                    Motion = new float4(f.x, f.y, -f.z, SegLen * 1.05f),
                    Events = new float4(glow, id * 1.37f, m, 1f),
                    Extra = new float4(i * .35f, i, 0f, 0f),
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
                Events = new float4(glow, id * 1.37f, 0f, 1f),
                Extra = new float4(0f, -1f, 0f, 0f),
            };
            maw.Add(mi, new float3(hp.x, hp.y, hp.z), r * 2f);
        }

        public void Draw()
        {
            if (!ok) return;
            body.Draw(); maw.Draw();
        }

        public void Dispose()
        {
            body?.Dispose(); maw?.Dispose();
            if (material != null) UnityEngine.Object.Destroy(material);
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
                float rad = .9f + .1f * Mathf.Sin(zr * Mathf.PI);
                if (zr < .15f) rad = 1.08f + .04f * Mathf.Sin(zr / .15f * Mathf.PI);
                else if (zr < .27f) rad = .84f;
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
