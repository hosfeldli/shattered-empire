using System;
using System.Collections.Generic;
using Unity.Mathematics;
using UnityEngine;
using UnityEngine.Rendering;

namespace SE.Runtime.Horde
{
    /// <summary>
    /// Forms of the mass (fb/tidemass, 2026-12-29; the user: "Enemies built like the worm was are preferred over the current
    /// singular models, they should be forms of the mass and not different entities"). The Tide's strains and its Spore
    /// Spires are no longer models walking beside the horde but shapes the horde itself heaps into, built the way the Worm is
    /// (MireWorms): a few fused lobes of the Mire's hide (SE/MireWorm: a knobbly carpet of crawling bodies streaming over it,
    /// form mode extra.w 3: its seams and eyes in the strain's accent colour, <see cref="MireStrains.Accent"/>) and live
    /// creatures clambering all over them (MireBodies clingers: the creatures' own model, clips and levels of detail),
    /// creatures streaming in over the ground to feed it, falling off as it is hurt, bursting apart when it dies. The GPU
    /// crowd heaps up against each form too (a form disc, MireCrowd.compute: bodies drawn in and stacked up its flanks).
    ///
    /// A shape is a list of <see cref="Lobe"/>s (an ellipsoid of hide: centre, axis, radius, length) a caller poses per frame
    /// (MireStrains: the Brute's mound, the Bulwark's shield wall, the Spitter's column, the Delver's ridge; MireSpires: the
    /// tower); this class draws them, puts the clingers on them, the streamers round their foot and the fallers they shed.
    /// One instanced draw per accent (HordeBatch); fixed arrays, no per-frame allocation.
    /// </summary>
    public sealed class MireForms : IDisposable
    {
        const float M = 1f / 25f;

        /// <summary>One lobe of hide (Unity world space): its centre, its axis (unit), radius and length (world units), melt 0..1.</summary>
        public struct Lobe
        {
            public Vector3 C, Axis;
            public float R, Len, Melt, Glow;
        }

        readonly HordeBatch[] lobes;
        readonly HordeBatch maw;
        readonly Material[] mats;
        readonly Material mawMat;
        readonly bool ok;
        public bool Ok => ok;
        static readonly int EmberId = Shader.PropertyToID("_Ember");
        public int Clung;

        /// <param name="accents">one material (seam and eye colour) per accent; the index is the caller's kind</param>
        public MireForms(Color[] accents, string name)
        {
            var shader = Resources.Load<Shader>("Shaders/MireWorm");
            if (shader == null || accents == null || accents.Length == 0) { Debug.LogError("Shattered Empires: missing shader Shaders/MireWorm; the Tide's forms will not draw"); return; }
            var mesh = LobeMesh();
            lobes = new HordeBatch[accents.Length];
            mats = new Material[accents.Length];
            for (int k = 0; k < accents.Length; k++)
            {
                mats[k] = new Material(shader) { name = name + " form " + k, enableInstancing = false };
                mats[k].SetColor(EmberId, accents[k]);
                lobes[k] = new HordeBatch(mesh, mats[k], 64, ShadowCastingMode.On);
            }
            mawMat = new Material(shader) { name = name + " maw", enableInstancing = false };
            maw = new HordeBatch(MireWorms.MawMeshShared(), mawMat, 16, ShadowCastingMode.On);
            ok = true;
        }

        public void Begin()
        {
            if (!ok) return;
            Clung = 0;
            for (int k = 0; k < lobes.Length; k++) lobes[k].Clear();
            maw.Clear();
        }

        public void Upload()
        {
            if (!ok) return;
            for (int k = 0; k < lobes.Length; k++) lobes[k].Upload();
            maw.Upload();
        }

        public void Draw()
        {
            if (!ok) return;
            for (int k = 0; k < lobes.Length; k++) if (lobes[k].Count > 0) lobes[k].Draw();
            if (maw.Count > 0) maw.Draw();
        }

        public void Dispose()
        {
            if (lobes != null) for (int k = 0; k < lobes.Length; k++) { lobes[k]?.Dispose(); if (mats[k] != null) Destroy(mats[k]); }
            maw?.Dispose();
            if (mawMat != null) Destroy(mawMat);
        }

        static void Destroy(UnityEngine.Object o) { if (Application.isPlaying) UnityEngine.Object.Destroy(o); else UnityEngine.Object.DestroyImmediate(o); }

        /// <summary>The form's lobes into the accent's batch (flow: metres a second the hide streams along each axis).</summary>
        public void AddLobes(int accent, Lobe[] l, int n, float seed, float flow)
        {
            if (!ok) return;
            var b = lobes[Mathf.Clamp(accent, 0, lobes.Length - 1)];
            for (int i = 0; i < n; i++)
            {
                ref var o = ref l[i];
                if (o.R < 1e-4f || o.Len < 1e-4f) continue;
                var p = o.C;
                b.Add(new HordeInstance
                {
                    PosYaw = new float4(p.x, p.y, p.z, o.R),
                    Motion = new float4(o.Axis.x, o.Axis.y, o.Axis.z, o.Len),
                    Events = new float4(o.Glow, seed * 1.37f + i * 3.1f, o.Melt, o.Len),
                    Extra = new float4(seed * 2.1f + i, i, flow, 3f),
                }, new float3(p.x, p.y, p.z), Mathf.Max(o.R, o.Len * .5f) * 1.3f);
            }
        }

        /// <summary>A maw (the Worm's ring of teeth round a molten throat) at a Unity point facing `fwd`, radius `r`.</summary>
        public void AddMaw(Vector3 p, Vector3 fwd, float r, float glow, float seed)
        {
            if (!ok) return;
            maw.Add(new HordeInstance
            {
                PosYaw = new float4(p.x, p.y, p.z, r),
                Motion = new float4(fwd.x, fwd.y, fwd.z, r * 1.2f),
                Events = new float4(glow, seed, 0f, r),
                Extra = new float4(0f, -1f, 3f, 1f),
            }, new float3(p.x, p.y, p.z), r * 2f);
        }

        /// <summary>
        /// Creatures all over the lobes: `count` of them spread by surface, crawling along each lobe's axis (toward +axis) in a
        /// slow cycle and sinking back in at its ends, facing mostly the way they go, swirling round it; `scale` their size
        /// (world units a metre of model: M is life size). Skipped when they would be too small to see (`px`: a creature's
        /// on-screen size here, pixels).
        /// </summary>
        public void Clingers(MireBodies bodies, Lobe[] l, int n, int count, float scale, float px, uint id, float time)
        {
            if (bodies == null || n <= 0 || count <= 0 || px * 1.4f < MireBodies.MinBodyPixels) return;
            float area = 0f;
            for (int i = 0; i < n; i++) area += l[i].R * Mathf.Max(l[i].R, l[i].Len);
            if (area <= 0f) return;
            for (int k = 0; k < count; k++)
            {
                uint h = Pcg(id * 7919u + (uint)k * 31u);
                // pick a lobe by its surface
                float pick = U(h, 0) * area;
                int li = 0;
                for (; li < n - 1; li++) { float a = l[li].R * Mathf.Max(l[li].R, l[li].Len); if (pick < a) break; pick -= a; }
                ref var o = ref l[li];
                if (o.R < 1e-4f) continue;
                float cycle = Mathf.Max(1.5f, o.Len / (1.2f * M));
                float u = -.47f + .94f * Frac(U(h, 1) + time / cycle * (.6f + .8f * U(h, 2)));
                float s = Mathf.Sqrt(Mathf.Max(0f, 1f - 4f * u * u));
                var F = o.Axis;
                var upRef = Mathf.Abs(F.y) > .97f ? Vector3.right : Vector3.up;
                var R = Vector3.Cross(upRef, F).normalized;
                var Uv = Vector3.Cross(F, R);
                // mostly on its upper side (what the camera sees; the underside is in the ground)
                float phi = (U(h, 3) - .5f) * (U(h, 4) < .75f ? 3.6f : 6.2832f) + time * (U(h, 5) - .5f) * .5f;
                var radial = R * Mathf.Sin(phi) + Uv * Mathf.Cos(phi);
                var around = R * Mathf.Cos(phi) - Uv * Mathf.Sin(phi);
                var pos = o.C + F * (u * o.Len) + radial * (o.R * s * (1.02f + .22f * U(h, 6)) + scale * .25f);
                var nrm = (radial * s * o.Len + F * (2f * u) * o.R).normalized;
                float size = scale * (1f + .5f * U(h, 7)) * Mathf.Clamp01(s * 2.2f) * Mathf.Clamp01(1f - o.Melt * .8f);
                if (size < .002f) continue;
                float beta = U(h, 8) < .7f ? (U(h, 9) - .5f) * 1.2f : U(h, 9) * 6.2832f;
                beta += Mathf.Sin(time * 4.5f + U(h, 10) * 20f) * .35f;
                var dir = F * Mathf.Cos(beta) + around * Mathf.Sin(beta);
                MireWorms.Pose(dir, nrm, out float yaw, out float pitch, out float roll);
                bodies.AddClinger(pos, yaw, pitch, roll, size, 2, 0f, 2.4f + 1.6f * U(h, 11), U(h, 12) * 10f, .9f);
                Clung++;
            }
        }

        /// <summary>
        /// Creatures streaming in over the ground from all round to the form's foot (Unity `foot`, its radius `r`) and climbing
        /// into it: `count` of them on spirals from `far` out. `ground(x, z)`: the height to walk on (map coordinates).
        /// </summary>
        public void Streamers(MireBodies bodies, Vector3 foot, float r, float far, int count, float scale, float px, uint id, float time, Func<float, float, float> ground)
        {
            if (bodies == null || count <= 0 || px * 1.4f < MireBodies.MinBodyPixels) return;
            for (int i = 0; i < count; i++)
            {
                uint h = Pcg(id * 104729u + (uint)i * 17u);
                float u = Frac(U(h, 0) + time * (.22f + .16f * U(h, 1)));
                float rad = Mathf.Lerp(far * (.6f + .4f * U(h, 2)), r * .9f, u);
                float spin = U(h, 4) < .5f ? 1f : -1f;
                float ang = U(h, 3) * 6.2832f + u * 1.6f * spin;
                float x = foot.x + Mathf.Cos(ang) * rad, z = foot.z + Mathf.Sin(ang) * rad;
                float y = ground(x, -z);
                if (u > .8f) y = Mathf.Lerp(y, foot.y + r * .9f, (u - .8f) / .2f);
                var inward = new Vector3(foot.x - x, 0f, foot.z - z).normalized;
                var tangent = Vector3.Cross(Vector3.up, inward) * spin;
                var d = inward + tangent * .45f;
                var fwd = new Vector3(d.x, u > .8f ? 1.1f : 0f, d.z);
                MireWorms.Pose(fwd, u > .8f ? (-inward + Vector3.up * .4f).normalized : Vector3.up, out float yaw, out float pitch, out float roll);
                float size = scale * (1f + .4f * U(h, 5)) * Mathf.Clamp01((1f - u) * 6f) * Mathf.Clamp01(u * 8f);
                if (size < .002f) continue;
                bodies.AddClinger(new float3(x, y, z), yaw, pitch, roll, size, u > .8f ? 2 : 0, 0f, 2.6f + 1.2f * U(h, 6), U(h, 7) * 10f, .85f);
                Clung++;
            }
        }

        /// <summary>`count` creatures let go of the lobes (hurt, dying, dissolving): flung out from the surface, tumbling down.</summary>
        public static void Shed(MireBodies bodies, Lobe[] l, int n, int count, float push, uint seed, float time)
        {
            if (bodies == null || n <= 0) return;
            for (int k = 0; k < count; k++)
            {
                uint h = Pcg(seed * 2246822519u + (uint)k * 97u);
                ref var o = ref l[(int)(U(h, 0) * n) % n];
                var F = o.Axis;
                var upRef = Mathf.Abs(F.y) > .97f ? Vector3.right : Vector3.up;
                var R = Vector3.Cross(upRef, F).normalized;
                var Uv = Vector3.Cross(F, R);
                float phi = (U(h, 1) - .5f) * 4f, u = (U(h, 2) - .5f) * .8f;
                var radial = R * Mathf.Sin(phi) + Uv * Mathf.Cos(phi);
                var p = o.C + F * (u * o.Len) + radial * o.R;
                var v = (radial + Vector3.up * .5f).normalized * push * (.6f + .8f * U(h, 3));
                bodies.AddFaller(p, v, time, U(h, 4) * 10f);
            }
        }

        // ------------------------------------------------------------------ helpers

        internal static uint Pcg(uint v)
        {
            uint state = v * 747796405u + 2891336453u;
            uint word = ((state >> (int)((state >> 28) + 4u)) ^ state) * 277803737u;
            return (word >> 22) ^ word;
        }

        internal static float U(uint h, int k) => Pcg(h + (uint)k * 2654435761u) * (1f / 4294967296f);
        static float Frac(float v) => v - Mathf.Floor(v);

        /// <summary>
        /// The lobe: a closed ellipsoid along +z (z -.5 .. .5, radius 1 at its middle), so a form's ends never open (the Worm's
        /// segments are open tubes that overlap). Vertex alpha .35 in two thin bands: the seams glowing in the accent.
        /// </summary>
        static Mesh LobeMesh()
        {
            const int around = 18, along = 14;
            var v = new List<Vector3>(); var nrm = new List<Vector3>(); var col = new List<Color>(); var idx = new List<int>();
            for (int j = 0; j <= along; j++)
            {
                float t = j / (float)along;
                float th = t * Mathf.PI;                 // 0 at the back pole .. pi at the front
                float z = -.5f * Mathf.Cos(th);
                float rad = Mathf.Sin(th);
                bool band = Mathf.Abs(t - .38f) < .035f || Mathf.Abs(t - .66f) < .03f;
                for (int i = 0; i <= around; i++)
                {
                    float a = i / (float)around * Mathf.PI * 2f;
                    float c = Mathf.Cos(a), s = Mathf.Sin(a);
                    v.Add(new Vector3(c * rad, s * rad, z));
                    nrm.Add(new Vector3(c * rad, s * rad, -Mathf.Cos(th)).normalized);
                    col.Add(new Color(1f, 1f, 1f, band ? .35f : 1f));
                }
            }
            for (int j = 0; j < along; j++)
                for (int i = 0; i < around; i++)
                {
                    int a = j * (around + 1) + i, b = a + 1, c = a + around + 1, d = c + 1;
                    idx.Add(a); idx.Add(c); idx.Add(b);
                    idx.Add(b); idx.Add(c); idx.Add(d);
                }
            var mesh = new Mesh { name = "Mire form lobe" };
            mesh.SetVertices(v); mesh.SetNormals(nrm); mesh.SetColors(col); mesh.SetTriangles(idx, 0);
            mesh.bounds = new Bounds(Vector3.zero, new Vector3(3f, 3f, 3f));
            mesh.UploadMeshData(true);
            return mesh;
        }
    }
}
