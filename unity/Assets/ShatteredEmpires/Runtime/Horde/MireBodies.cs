using System;
using SE.Core.World;
using Unity.Burst;
using Unity.Collections;
using Unity.Jobs;
using Unity.Mathematics;
using UnityEngine;
using UnityEngine.Rendering;

namespace SE.Runtime.Horde
{
    /// <summary>
    /// The Mire's creatures (R7 R8 R21 R56): the bodies drawn out of the density field (MireField). The server simulates
    /// mass per hex; the client invents the bodies that make it up, each from a stable hash of (hex, slot), so a body
    /// stays the same body from frame to frame. In a thin hex they run free over the ground; in a thick one (fused into
    /// the slick, MireSurface) they wade half submerged, diving under and resurfacing as they stream along the flow;
    /// on a pile or a structure they climb; where the ground burns they scatter. When a hex gains mass new bodies rise
    /// out of the slick, when it loses mass the extra ones slump back into it, and shells throw bodies through the air.
    ///
    /// Three levels by on-screen size: the Blender model (Mire0, ~1,900 triangles), its low version (Mire1, ~300) and
    /// a camera-facing impostor quad, each one procedural instanced draw (SE/MireCreature, HordeBatch), every pose from
    /// the vertex animation textures (MireVat0/1). Budgets cap each level (the nearest hexes keep the detail); beyond the
    /// impostors' reach the slick alone shows the mass. The per-hex work is a Burst job over all cores; no per-frame
    /// allocation.
    ///
    /// Legibility (2026-12-19, verification vs the mockups): wading bodies sit higher in the slick
    /// (and above its depth bias, MireSlick SlickPull), and the cached ground is re-sampled when the terrain changes.
    ///
    /// Heaps (2026-12-20, mirevol lane; the user: "volumetric when dense ... more creatures clambering over each other, they
    /// look very relaxed"): a thick hex now shows up to 192 bodies (24 + one per 5 creatures), standing on the heap
    /// SE/MireSlick draws (MireHeap: the same height on the CPU), stacked in
    /// layers where it is dense: climbers facing up the slope, bodies spilling and tumbling down its sides, others
    /// writhing on their backs on top, all agitated (fast gaits, snapping headings, jerks; SE/MireCreature adds a shudder)
    /// the more so the denser the hex. The Worm's bodies (MireWorms) come in through <see cref="AddClinger"/> and share
    /// the levels of detail and budgets.
    ///
    /// Damage and fire (blightfx, 2026-12-22): bodies are shoved out of the craters and machine-gun lanes the wounds open
    /// (MireWounds: they pile on the rims and banks, some on their backs), flash when a hit lands on their knot, burn in
    /// burning hexes (thrashing, wrapped in flame, scattering, then curling up charred), press into a wall at a fire line
    /// with its front ranks alight, and leave husks (<see cref="AddHusk"/>: charred or tar-dark corpses, a pooled ring of
    /// <see cref="MaxHusks"/>, sinking into the tar and fading over about a minute).
    /// </summary>
    public sealed class MireBodies : IDisposable
    {
        public const int MaxThin = 48, MaxThick = 192;
        /// <summary>
        /// fb/mirescale (2026-12-24; the user: "the mire zoomed out are getting too large compared to their actual size"):
        /// bodies are always drawn at their true size (the 2026-12-19 legibility pass grew them up to 3.5x as the camera
        /// pulled back). A body shorter than this on screen (1080p-scale pixels) is not drawn: the slick shows the mass.
        /// </summary>
        public static float MinBodyPixels = 1.6f;
        const float M = 1f / 25f;   // world units a metre (WorldScale.MetresPerUnit)
        public int Budget0 = 2000, Budget1 = 20000, BudgetImpostor = 60000;
        public bool Shadows = true;
        public int Drawn0, Drawn1, DrawnImpostor, Thrown, Husks;
        /// <summary>blightfx: the effects of damage and fire on the bodies (PerfFlags.OffBlightFx: off, the bodies as before).</summary>
        public bool Fx = true;
        public const int MaxHusks = 2400;
        public const float HuskLife = 62f;

        static readonly int VatId = Shader.PropertyToID("_MireVat"), VatInfoId = Shader.PropertyToID("_MireVatInfo"), ClipsId = Shader.PropertyToID("_MireClips");
        static readonly int ImpostorId = Shader.PropertyToID("_Impostor"), HordeTimeId = Shader.PropertyToID("_HordeTime");
        readonly HordeBatch[] batches = new HordeBatch[3];
        readonly Texture2D[] vats = new Texture2D[2];
        readonly Material[] materials = new Material[3];
        NativeArray<HordeInstance>[] outs = new NativeArray<HordeInstance>[3];
        NativeArray<TileWork> work;
        int workCount;
        readonly Plane[] planes = new Plane[6];
        readonly Vector3[] los = new Vector3[3], his = new Vector3[3];
        readonly int[] counts = new int[3], budgets = new int[3];
        bool ok;

        // per hex: bodies shown (target, before the last change), when it changed; the cached ground plane
        short[] curN, prevN;
        float[] changeAt, groundY, groundGx, groundGz;
        int[] shown, mark;
        int shownCount, stamp, revision = -1, n, geoRev = int.MinValue;
        int[] lodOf;
        float[] pxOf;
        float[] hitAt;            // blightfx: when a hit last landed on each hex's knot (the bodies there flash)

        // blightfx: the dead (husks), a ring in age order: charred or tar-dark corpses sinking into the tar
        struct Husk { public float3 P; public float Ground, Top, Yaw, Roll, Born, Char, Seed, Scale; public int Clip; }
        readonly Husk[] husks = new Husk[MaxHusks];
        int huskHead, huskCount;

        // thrown bodies (a shell landed in the mass)
        struct Flyer { public float3 P, V; public float Start, Spin, Seed, Yaw; }
        readonly Flyer[] flyers = new Flyer[512];
        int flyerCount;

        /// <summary>The heap the bodies stand on (the CPU twin of the slick's height).</summary>
        public readonly MireHeap Heap = new MireHeap();
        /// <summary>2026-12-20 (mirepile): what the heap banks against and the bodies climb (set by the bootstrap; null: nothing).</summary>
        public MireObstacles Obstacles;

        // bodies other systems place this frame (the Worm's): drawn with the rest, then forgotten
        struct Clinger { public float3 P; public float Yaw, Pitch, Roll, Scale, Clip, Start, Rate, Seed, Agit; }
        readonly Clinger[] clingers = new Clinger[4096];
        int clingerCount;

        /// <summary>
        /// fb/tidemass (2026-12-29): the tide as a crowd of persistent creatures (MireCrowd) instead of the bodies invented per
        /// hex below; null or PerfFlags.OffTideCrowd: the per-hex bodies on the heap (the before). The thrown, the Worm's
        /// clingers and the husks are drawn on top either way.
        /// </summary>
        public MireCrowdBase Crowd;
        bool gpuDraw;
        Vector3 lastEye;
        Material[] gpuMats;
        bool gpuMeshes;
        /// <summary>fb/tidemass: the dirt a running creature kicks up (map position on the ground, map heading, on the corrupted film).</summary>
        public Action<float3, float3, bool> CrowdDust;
        public static bool CrowdOn => !SE.Runtime.PerfFlags.OffTideCrowd;

        public MireBodies()
        {
            var shader = Resources.Load<Shader>("Shaders/MireCreature");
            if (shader == null) { Debug.LogError("Shattered Empires: missing shader Shaders/MireCreature; the Mire's creatures will not draw"); return; }
            Mesh m0 = SE.Runtime.Rendering.ModelLibrary.Get("Mire0"), m1 = SE.Runtime.Rendering.ModelLibrary.Get("Mire1");
            if (m0 == null && m1 == null) { Debug.LogWarning("Shattered Empires: Mire models missing (tools/blender/build_mire.py); impostors only"); }
            if (m0 == null) m0 = m1;
            if (m1 == null) m1 = m0;
            for (int l = 0; l < 3; l++)
            {
                materials[l] = new Material(shader) { name = "Mire creature lod" + l, enableInstancing = false };
                materials[l].SetFloat(ImpostorId, l == 2 ? 1f : 0f);
            }
            if (m0 != null)
            {
                vats[0] = LoadVat("MireVat0", m0.vertexCount, materials[0]);
                vats[1] = LoadVat("MireVat1", m1.vertexCount, materials[1]);
            }
            var quad = ImpostorQuad();
            batches[0] = new HordeBatch(m0 ?? quad, m0 != null ? materials[0] : materials[2], 256, ShadowCastingMode.On);
            batches[1] = new HordeBatch(m1 ?? quad, m1 != null ? materials[1] : materials[2], 1024, ShadowCastingMode.On);
            batches[2] = new HordeBatch(quad, materials[2], 1024, ShadowCastingMode.Off);
            // blightfx: room for the husks on top of the living (they never take a living body's place)
            for (int l = 0; l < 3; l++) outs[l] = new NativeArray<HordeInstance>(l == 0 ? Budget0 + 64 + 256 : l == 1 ? Budget1 + 64 + MaxHusks : BudgetImpostor + 64 + MaxHusks, Allocator.Persistent, NativeArrayOptions.UninitializedMemory);
            ok = true;
        }

        /// <summary>
        /// 'MVT1' u32 vertices, u32 frames, u32 clips, clips x (u32 first, u32 frames, f32 fps, u32 loop), then the frames:
        /// a row of positions and a row of normals each (half4 per vertex). Missing or mismatched: the shader bobs the rest pose.
        /// </summary>
        static Texture2D LoadVat(string name, int vertexCount, Material mat)
        {
            var clips = new Vector4[6];
            mat.SetVector(VatInfoId, Vector4.zero);
            mat.SetVectorArray(ClipsId, clips);
            var asset = Resources.Load<TextAsset>("Models/" + name);
            if (asset == null) { Debug.LogWarning("Shattered Empires: " + name + " missing; the Mire's creatures will not animate"); return null; }
            Texture2D tex = null;
            try
            {
                var b = asset.bytes;
                if (b.Length < 16 || b[0] != 'M' || b[1] != 'V' || b[2] != 'T' || b[3] != '1') throw new FormatException("not a VAT");
                int verts = BitConverter.ToInt32(b, 4), frames = BitConverter.ToInt32(b, 8), count = BitConverter.ToInt32(b, 12);
                int header = 16 + count * 16;
                if (verts != vertexCount) throw new FormatException("vertex count " + verts + " != mesh " + vertexCount);
                if (verts <= 0 || frames <= 0 || verts > 16384 || b.Length != header + verts * frames * 2 * 8) throw new FormatException("size mismatch");
                for (int c = 0; c < count && c < clips.Length; c++)
                {
                    int o = 16 + c * 16;
                    clips[c] = new Vector4(BitConverter.ToUInt32(b, o), BitConverter.ToUInt32(b, o + 4), BitConverter.ToSingle(b, o + 8), BitConverter.ToUInt32(b, o + 12));
                }
                tex = new Texture2D(verts, frames * 2, TextureFormat.RGBAHalf, false, true)
                {
                    name = name, filterMode = FilterMode.Point, wrapMode = TextureWrapMode.Clamp, hideFlags = HideFlags.DontSave,
                };
                tex.SetPixelData(b, 0, header);
                tex.Apply(false, true);
                mat.SetTexture(VatId, tex);
                mat.SetVectorArray(ClipsId, clips);
                mat.SetVector(VatInfoId, new Vector4(verts, frames, 1f, 0f));
            }
            catch (Exception e) { Debug.LogWarning("Shattered Empires: " + name + " unreadable (" + e.Message + ")"); tex = null; }
            Resources.UnloadAsset(asset);
            return tex;
        }

        static Mesh ImpostorQuad()
        {
            var mesh = new Mesh { name = "Mire impostor" };
            mesh.SetVertices(new[] { new Vector3(-1, 0, 0), new Vector3(1, 0, 0), new Vector3(-1, 1, 0), new Vector3(1, 1, 0) });
            mesh.SetNormals(new[] { Vector3.back, Vector3.back, Vector3.back, Vector3.back });
            mesh.SetColors(new[] { Color.white, Color.white, Color.white, Color.white });
            mesh.SetTriangles(new[] { 0, 2, 1, 1, 2, 3 }, 0);
            mesh.bounds = new Bounds(new Vector3(0, .5f, 0), new Vector3(2, 1, 1));
            mesh.UploadMeshData(true);
            return mesh;
        }

        void Ensure(int tiles)
        {
            if (curN != null && n == tiles) return;
            n = tiles;
            curN = new short[n]; prevN = new short[n]; changeAt = new float[n];
            groundY = new float[n]; groundGx = new float[n]; groundGz = new float[n];
            for (int i = 0; i < n; i++) groundY[i] = float.NaN;
            shown = new int[n]; mark = new int[n]; lodOf = new int[n]; pxOf = new float[n];
            hitAt = new float[n];
            for (int i = 0; i < n; i++) hitAt[i] = -100f;
            shownCount = 0; revision = -1;
            if (work.IsCreated) work.Dispose();
            work = new NativeArray<TileWork>(Math.Min(n, 1 << 16), Allocator.Persistent, NativeArrayOptions.UninitializedMemory);
        }

        public void Clear()
        {
            if (curN != null) { Array.Clear(curN, 0, n); Array.Clear(prevN, 0, n); shownCount = 0; revision = -1; }
            flyerCount = 0; clingerCount = 0; huskHead = huskCount = 0;
            Crowd?.Clear();
            if (hitAt != null) for (int i = 0; i < hitAt.Length; i++) hitAt[i] = -100f;
            for (int l = 0; l < 3; l++) batches[l]?.Clear();
            Drawn0 = Drawn1 = DrawnImpostor = Thrown = Husks = 0;
        }

        /// <summary>The terrain changed under the field (a new map): forget the cached ground planes.</summary>
        public void ForgetGround() { if (groundY != null) for (int i = 0; i < n; i++) groundY[i] = float.NaN; }

        static int TargetN(MireField f, float mass)
        {
            if (mass < .5f) return 0;
            // 2026-12-20: a thick hex shows many more (was 20 + one per 30, at most 64): they make up the heap's surface
            return mass >= f.Fuse ? Math.Min(MaxThick, 24 + (int)(mass / 5f)) : Math.Min(MaxThin, Mathf.RoundToInt(mass));
        }

        /// <summary>The heap's top at a map point, in world units above the ground (0 off the heap).</summary>
        public float HeapTop(float x, float z, float time)
        {
            if (!Heap.Tiles.IsCreated) return 0f;
            if (!Heap.ObstCells.IsCreated) Heap.SetObstacles(Obstacles);
            return MireHeap.Surface(Heap.Tiles, Heap.W, Heap.H, Heap.Wrap, Heap.Fuse, Heap.Cap, Heap.ObstCells, Heap.Obst, Heap.Moves, Heap.Wounds, new float2(x, z), time, out _, MireHeap.Film) * M;
        }

        /// <summary>
        /// A body placed by another system this frame (the Worm's: MireWorms), at a Unity position, posed by yaw / pitch /
        /// roll (SE/MireCreature's convention), size in metres of model per world unit (1/25 = life size), a VAT clip with
        /// its start and rate, and its agitation (0..1: the shudder). Drawn with this frame's bodies, then forgotten.
        /// </summary>
        public void AddClinger(float3 p, float yaw, float pitch, float roll, float scale, int clip, float start, float rate, float seed, float agit)
        {
            if (!ok || clingerCount >= clingers.Length) return;
            clingers[clingerCount++] = new Clinger { P = p, Yaw = yaw, Pitch = pitch, Roll = roll, Scale = scale, Clip = clip, Start = start, Rate = rate, Seed = seed, Agit = agit };
        }

        /// <summary>A body falling off something (the Worm) at a Unity position with a Unity velocity: it tumbles down into the mass.</summary>
        public void AddFaller(float3 p, float3 v, float time, float seed)
        {
            if (!ok || flyerCount >= flyers.Length) return;
            flyers[flyerCount++] = new Flyer { P = p, V = v, Start = time, Spin = (math.frac(seed * 7.31f) - .5f) * 18f, Seed = seed, Yaw = math.frac(seed * 3.7f) * 6.2832f };
        }

        /// <summary>
        /// A 'throw' event (mire.js mireBlast): a shell landed at (x, z) in the mass; `count` bodies were thrown clear.
        /// A few of them (at most 24 a blast) are drawn flying out and tumbling down.
        /// </summary>
        public void NoteThrow(WorldModel world, float x, float z, float radius, int count, float time)
        {
            if (!ok || world == null || !world.Ready) return;
            if (Crowd != null && CrowdOn) Crowd.NoteBlast(x, z, radius, time);
            int k = Fx ? Math.Min(44, Math.Max(count > 0 ? 6 : 0, count / 3)) : Math.Min(24, Math.Max(count > 0 ? 3 : 0, count / 4));
            uint seed = (uint)(x * 1000f) * 73856093u ^ (uint)(z * 1000f) * 19349663u ^ (uint)(time * 60f);
            if (Crowd != null && CrowdOn) k = Math.Min(k, 10);   // fb/tidemass: the crowd's own bodies fly; a few gibs on top
            for (int i = 0; i < k && flyerCount < flyers.Length; i++)
            {
                float a = U(seed, i * 7) * 6.2832f, r = radius * .5f * U(seed, i * 7 + 1);
                float sx = x + Mathf.Cos(a) * r, sz = z + Mathf.Sin(a) * r;
                float speed = .35f + .9f * U(seed, i * 7 + 2), up = 1.1f + 1.3f * U(seed, i * 7 + 3);
                // blightfx: thrown outward, flat and fast, as the hole is blown clear (and a few high)
                if (Fx) { speed = (.6f + 1.1f * U(seed, i * 7 + 2)) * Mathf.Clamp(radius * 2f, .8f, 1.8f); up = i % 5 == 0 ? 1.6f + 1.2f * U(seed, i * 7 + 3) : .55f + .8f * U(seed, i * 7 + 3); }
                // map -> Unity: (x, y, -z)
                flyers[flyerCount++] = new Flyer
                {
                    P = new float3(sx, world.GroundHeight(sx, sz) + HeapTop(sx, sz, time) + .02f, -sz),
                    V = new float3(Mathf.Cos(a) * speed, up, -Mathf.Sin(a) * speed),
                    Start = time, Spin = (U(seed, i * 7 + 4) - .5f) * 22f, Seed = U(seed, i * 7 + 5) * 10f, Yaw = U(seed, i * 7 + 6) * 6.2832f,
                };
            }
        }

        static float U(uint seed, int i) => Pcg(seed + (uint)i * 2654435761u) * (1f / 4294967296f);

        /// <summary>
        /// blightfx: a dead creature left at map point (x, z): charred (fire) or tar-dark (shot, blown apart), lying curled or on
        /// its back where it fell (on the heap's top, sinking into it), gone after <see cref="HuskLife"/> s. A pooled ring:
        /// the oldest makes way when it is full.
        /// </summary>
        public void AddHusk(WorldModel world, float x, float z, bool charred, float time)
        {
            if (!ok || !Fx || world == null || !world.Ready) return;
            int slot;
            if (huskCount < MaxHusks) slot = (huskHead + huskCount++) % MaxHusks;
            else { slot = huskHead; huskHead = (huskHead + 1) % MaxHusks; }
            uint h = (uint)(x * 7919f) * 2654435761u ^ (uint)(z * 104729f) * 2246822519u ^ (uint)(time * 211f);
            float g = world.GroundHeight(x, z);
            float top = HeapTop(x, z, time);
            bool back = U(h, 1) < .5f;
            husks[slot] = new Husk
            {
                P = new float3(x, 0f, -z), Ground = g, Top = top, Yaw = U(h, 2) * 6.2832f,
                Roll = back ? (U(h, 3) < .5f ? 2.75f : -2.75f) + (U(h, 4) - .5f) * .5f : (U(h, 3) - .5f) * 1.1f,
                Born = time, Char = charred ? .85f + .15f * U(h, 5) : .3f + .25f * U(h, 5), Seed = U(h, 6) * 10f,
                Scale = .8f + .35f * U(h, 7), Clip = back ? 5 : 4,
            };
        }

        /// <summary>blightfx: a hit landed on the knot over map point (x, z): the bodies of that hex flash.</summary>
        public void NoteHit(WorldModel world, float x, float z, float time)
        {
            if (!Fx || hitAt == null || world == null || !world.Ready) return;
            int t = world.Grid.TileAt(x, z);
            if ((uint)t < (uint)hitAt.Length) hitAt[t] = time;
            Crowd?.NoteHit(t, time);
        }
        static uint Pcg(uint v)
        {
            uint state = v * 747796405u + 2891336453u;
            uint word = ((state >> (int)((state >> 28) + 4u)) ^ state) * 277803737u;
            return (word >> 22) ^ word;
        }

        /// <summary>Per frame: track the field's changes (rise and slump), pick each visible hex's level, build every body.</summary>
        public void Update(MireField f, WorldModel world, Camera cam, Vector3 eye, float camX, float time, float dt)
        {
            Drawn0 = Drawn1 = DrawnImpostor = 0;
            if (!ok || f == null || f.Q == null || world == null || !world.Ready || cam == null)
            {
                for (int l = 0; l < 3; l++) batches[l].Clear();
                clingerCount = 0;
                return;
            }
            Ensure(f.N);
            Heap.Update(f, time);
            Heap.SetObstacles(Obstacles);
            if (geoRev != world.GeometryRevision) { geoRev = world.GeometryRevision; ForgetGround(); }
            Shader.SetGlobalFloat(HordeTimeId, time);
            for (int l = 0; l < 2; l++) batches[l].Shadows = Shadows ? ShadowCastingMode.On : ShadowCastingMode.Off;
            if (revision != f.Revision) Track(f, time);
            gpuDraw = false;
            if (Crowd is MireCrowdGpu gpu && CrowdOn && gpu.Ok)
            {
                // fb/tidemass (60,000 creatures): the GPU crowd simulates and draws the living itself (indirect draws); the
                // thrown, clingers and husks go first in its buffers
                GeometryUtility.CalculateFrustumPlanes(cam, planes);
                float pk = cam.orthographic ? 0f : cam.pixelHeight / (2f * Mathf.Tan(cam.fieldOfView * .5f * Mathf.Deg2Rad));
                float op = cam.orthographic ? cam.pixelHeight / (2f * Mathf.Max(.01f, cam.orthographicSize)) : 0f;
                if (!gpuMeshes) { gpu.SetMeshes(batches[0].Mesh, batches[1].Mesh, batches[2].Mesh); gpuMats = new[] { batches[0].Material, batches[1].Material, batches[2].Material }; gpuMeshes = true; }
                int k0 = 0, k1 = 0, k2 = 0;
                Thrown = Fly(f, world, eye, pk, op, time, dt, ref k0, ref k1, ref k2, los, his);
                Cling(eye, pk, op, ref k0, ref k1, ref k2, los, his);
                Husks = DrawHusks(world, eye, pk, op, camX, time, ref k0, ref k1, ref k2, los, his);
                gpu.Budget0 = Budget0; gpu.Budget1 = Budget1; gpu.BudgetImpostor = BudgetImpostor;
                gpu.Step(f, Heap, world, Obstacles, cam, planes, eye, camX, time, dt, outs, k0, k1, k2, CrowdDust);
                for (int l = 0; l < 3; l++) batches[l].Clear();
                gpuDraw = true; lastEye = eye;
                Drawn0 = gpu.Drawn0; Drawn1 = gpu.Drawn1; DrawnImpostor = gpu.Drawn2;
                return;
            }
            if (Crowd is MireCrowd cpuCrowd && CrowdOn)
            {
                // fb/tidemass: the crowd (MireCrowd) writes the living from offset 0; the thrown, clingers and husks follow
                GeometryUtility.CalculateFrustumPlanes(cam, planes);
                float pk = cam.orthographic ? 0f : cam.pixelHeight / (2f * Mathf.Tan(cam.fieldOfView * .5f * Mathf.Deg2Rad));
                float op = cam.orthographic ? cam.pixelHeight / (2f * Mathf.Max(.01f, cam.orthographicSize)) : 0f;
                cpuCrowd.Budget0 = Budget0; cpuCrowd.Budget1 = Budget1; cpuCrowd.BudgetImpostor = BudgetImpostor;
                cpuCrowd.Step(f, Heap, world, cam, planes, eye, camX, time, dt, outs[0], outs[1], outs[2], out int k0, out int k1, out int k2, los, his, CrowdDust);
                Thrown = Fly(f, world, eye, pk, op, time, dt, ref k0, ref k1, ref k2, los, his);
                Cling(eye, pk, op, ref k0, ref k1, ref k2, los, his);
                Husks = DrawHusks(world, eye, pk, op, camX, time, ref k0, ref k1, ref k2, los, his);
                for (int l = 0; l < 3; l++) if (los[l].x > his[l].x) { los[l] = eye; his[l] = eye; }
                batches[0].UploadRange(outs[0], 0, k0, los[0], his[0]);
                batches[1].UploadRange(outs[1], 0, k1, los[1], his[1]);
                batches[2].UploadRange(outs[2], 0, k2, los[2], his[2]);
                Drawn0 = k0; Drawn1 = k1; DrawnImpostor = k2;
                return;
            }

            // ---- visible hexes and their level by on-screen size; budgets raise the thresholds until they fit
            GeometryUtility.CalculateFrustumPlanes(cam, planes);
            float pixK = cam.orthographic ? 0f : cam.pixelHeight / (2f * Mathf.Tan(cam.fieldOfView * .5f * Mathf.Deg2Rad));
            float orthoPx = cam.orthographic ? cam.pixelHeight / (2f * Mathf.Max(.01f, cam.orthographicSize)) : 0f;
            workCount = 0;
            int keep = 0;
            float blend = f.Blend(time);
            for (int i = 0; i < shownCount; i++)
            {
                int t = shown[i];
                bool slumping = time - changeAt[t] < Slump;
                int draw = slumping ? Math.Max(curN[t], prevN[t]) : curN[t];
                if (draw == 0 && !slumping) continue;    // gone: drop from the list
                shown[keep++] = t;
                if (draw == 0 || workCount >= work.Length) continue;
                float mx = HexMath.CenterX(t, f.W), mz = HexMath.CenterZ(t, f.W);
                if (float.IsNaN(groundY[t]))
                {
                    float g0 = world.GroundHeight(mx, mz);
                    groundGx[t] = (world.GroundHeight(mx + .5f, mz) - world.GroundHeight(mx - .5f, mz));
                    groundGz[t] = (world.GroundHeight(mx, mz + .5f) - world.GroundHeight(mx, mz - .5f));
                    groundY[t] = g0;
                }
                float x = f.Wrap ? world.Grid.NearX(mx, camX) : mx;
                float pile = f.PileMetres(t, blend), mass = f.Mass(t, blend);
                // the heap's tallest (towers reach ~1.9x the hex's heap), bodies stacked on top
                float top = (MireHeap.HexHeap(mass, pile, f.Fuse, f.Cap) * 1.9f + 3f) * M;
                var centre = new Vector3(x, groundY[t] + top * .5f, -mz);
                if (!GeometryUtility.TestPlanesAABB(planes, new Bounds(centre, new Vector3(1.9f, .2f + top, 1.9f)))) continue;
                float eyeDist = Vector3.Distance(eye, centre), dist = Mathf.Max(.01f, eyeDist - .6f);
                float px = orthoPx > 0 ? M * orthoPx : M * pixK / dist;
                // true size at every zoom (fb/mirescale, 2026-12-24: the 2026-12-19 legibility grow drew far bodies up to 3.5x,
                // so the zoomed-out Mire was a carpet of giants next to the units and buildings). A body under ~1.6 px long is
                // left to the slick, which carries the mass at range (MireSlick: its far shading).
                float len = px * 1.4f;
                if (len < MinBodyPixels) continue;
                int cur = curN[t], prev = slumping ? prevN[t] : curN[t];
                var w = new TileWork
                {
                    Tile = t, X = x, Z = mz, Gy = groundY[t], Gx = groundGx[t], Gz = groundGz[t],
                    Cur = cur, Prev = prev, Draw = draw, ChangeAt = changeAt[t],
                    Mass = mass, Pile = pile, Dir = f.Dir(t), Flags = (f.Burning(t) ? 1 : 0) | (f.Climbing(t) ? 2 : 0) | (f.Trench(t) ? 4 : 0) | (f.Scorched(t) ? 8 : 0),
                    Far = Mathf.Clamp(14f / Mathf.Max(.01f, len), 1f, 3.5f), Lift = Mathf.Min(.12f, .004f + eyeDist * .0009f),   // the slick's depth bias (MireSlick SlickPull)
                    Top = top,
                };
                if (Fx)
                {
                    float since = time - hitAt[t];
                    w.Flash = since >= 0f && since < .3f ? Mathf.Exp(-since * 14f) : 0f;
                    if ((w.Flags & 8) != 0) FireDir(f, t, out w.FireX, out w.FireZ);
                    w.Flags |= 16;   // the effects are on (the job's switch)
                    NearestPrey(x, mz, ref w);
                }
                else w.PreyD = 99f;
                pxOf[workCount] = px;
                work[workCount++] = w;
            }
            shownCount = keep;
            Assign(28f, 7f);

            // ---- the bodies (Burst, all cores), then the thrown ones on top
            var job = new BodyJob
            {
                Work = work, Out0 = outs[0], Out1 = outs[1], Out2 = outs[2], Time = time, Fuse = f.Fuse, Cap = f.Cap,
                Tiles = Heap.Tiles, W = Heap.W, H = Heap.H, Wrap = Heap.Wrap, Obst = Heap.ObstCells, OP = Heap.Obst, Moves = Heap.Moves, Wounds = Heap.Wounds, SlumpT = Slump,
            };
            job.Schedule(workCount, 4).Complete();
            int c0 = Drawn0, c1 = Drawn1, c2 = DrawnImpostor;
            var lo = new Vector3(float.MaxValue, float.MaxValue, float.MaxValue);
            for (int l = 0; l < 3; l++) { los[l] = lo; his[l] = -lo; }
            for (int i = 0; i < workCount; i++)
            {
                var w = work[i];
                if (w.Lod < 0) continue;
                var a = new Vector3(w.X - 1f, w.Gy - .2f, -w.Z - 1f);
                var b = new Vector3(w.X + 1f, w.Gy + .3f + w.Top + 1.2f * M + w.Lift, -w.Z + 1f);
                los[w.Lod] = Vector3.Min(los[w.Lod], a); his[w.Lod] = Vector3.Max(his[w.Lod], b);
            }
            Thrown = Fly(f, world, eye, pixK, orthoPx, time, dt, ref c0, ref c1, ref c2, los, his);
            Cling(eye, pixK, orthoPx, ref c0, ref c1, ref c2, los, his);
            Husks = DrawHusks(world, eye, pixK, orthoPx, camX, time, ref c0, ref c1, ref c2, los, his);
            batches[0].UploadRange(outs[0], 0, c0, los[0], his[0]);
            batches[1].UploadRange(outs[1], 0, c1, los[1], his[1]);
            batches[2].UploadRange(outs[2], 0, c2, los[2], his[2]);
            Drawn0 = c0; Drawn1 = c1; DrawnImpostor = c2;
        }

        /// <summary>
        /// blightfx: the enemies the bodies go for (the user: "every enemy doesn't feel like a real enemy"): the players' units
        /// near the view at their drawn points (map x already brought near the camera), set each frame by the caller.
        /// </summary>
        /// <summary>blightfx: seconds the bodies of a hex the mass left take to slump away (was 1.3: a tail of bodies trailed
        /// the moving mass by more than a unit, where nothing could be hit and nothing attacked).</summary>
        public const float SlumpTime = .75f;
        float Slump => SE.Runtime.PerfFlags.OffMireAlign ? 1.3f : SlumpTime;

        public readonly float2[] Prey = new float2[256];
        public int PreyCount;

        void NearestPrey(float x, float z, ref TileWork w)
        {
            float best = 2.4f * 2.4f; w.PreyD = 99f;
            for (int i = 0; i < PreyCount; i++)
            {
                float dx = Prey[i].x - x, dz = Prey[i].y - z, d = dx * dx + dz * dz;
                if (d < best) { best = d; w.PreyX = Prey[i].x; w.PreyZ = Prey[i].y; w.PreyD = Mathf.Sqrt(d); }
            }
        }

        /// <summary>A field message landed: each hex's body count; those that changed rise or slump from now.</summary>
        void Track(MireField f, float time)
        {
            revision = f.Revision;
            stamp++;
            int keep = shownCount;
            for (int i = 0; i < f.ActiveCount; i++)
            {
                int t = f.Active[i];
                mark[t] = stamp;
                int want = TargetN(f, f.CreaturesOf(f.Q[t]));
                if (want != curN[t])
                {
                    bool wasShown = curN[t] > 0 || time - changeAt[t] < Slump;
                    prevN[t] = curN[t]; curN[t] = (short)want; changeAt[t] = time;
                    if (!wasShown && keep < shown.Length) shown[keep++] = t;
                }
            }
            // hexes that emptied: their bodies slump away
            for (int i = 0; i < shownCount; i++)
            {
                int t = shown[i];
                if (mark[t] == stamp || curN[t] == 0) continue;
                prevN[t] = curN[t]; curN[t] = 0; changeAt[t] = time;
            }
            // de-duplicate (a hex re-added while still slumping)
            stamp++;
            int k = 0;
            for (int i = 0; i < keep; i++) { int t = shown[i]; if (mark[t] == stamp) continue; mark[t] = stamp; shown[k++] = t; }
            shownCount = k;
        }

        /// <summary>Each work item's level and its offset in that level's output; nearest hexes keep detail within the budgets.</summary>
        void Assign(float px0, float px1)
        {
            budgets[0] = Math.Min(Budget0, outs[0].Length); budgets[1] = Math.Min(Budget1, outs[1].Length); budgets[2] = Math.Min(BudgetImpostor, outs[2].Length);
            for (int iter = 0; iter < 6; iter++)
            {
                int s0 = 0, s1 = 0;
                for (int i = 0; i < workCount; i++)
                {
                    float px = pxOf[i];
                    int d = work[i].Draw;
                    if (px >= px0) s0 += d; else if (px >= px1) s1 += d;
                }
                bool over = false;
                if (s0 > Budget0) { px0 *= 1.35f; over = true; }
                if (s1 > Budget1) { px1 *= 1.35f; over = true; }
                if (!over) break;
            }
            counts[0] = counts[1] = counts[2] = 0;
            for (int i = 0; i < workCount; i++)
            {
                var w = work[i];
                float px = pxOf[i];
                int lod = px >= px0 ? 0 : px >= px1 ? 1 : 2;
                int d = w.Draw;
                if (counts[lod] + d > budgets[lod]) lod = 2;   // over its level's budget: an impostor
                if (counts[lod] + d > budgets[lod]) { w.Lod = -1; work[i] = w; continue; }
                w.Lod = lod; w.Offset = counts[lod]; counts[lod] += d;
                work[i] = w;
            }
            Drawn0 = counts[0]; Drawn1 = counts[1]; DrawnImpostor = counts[2];
        }

        int Fly(MireField f, WorldModel world, Vector3 eye, float pixK, float orthoPx, float time, float dt, ref int c0, ref int c1, ref int c2, Vector3[] los, Vector3[] his)
        {
            int keep = 0;
            const float g = 3.2f;
            for (int i = 0; i < flyerCount; i++)
            {
                var b = flyers[i];
                b.V.y -= g * dt;
                b.P += b.V * dt;
                // landed: back in the mass (on the heap's top where there is one)
                float ground = world.GroundHeight(b.P.x, -b.P.z) + HeapTop(b.P.x, -b.P.z, time);
                if (b.P.y < ground && b.V.y < 0)
                {
                    // blightfx: a share of the thrown land dead (a husk where it fell)
                    if (Fx && math.frac(b.Seed * 3.17f) < .4f) AddHusk(world, b.P.x, -b.P.z, false, time);
                    continue;
                }
                if (time - b.Start > 4f) continue;
                flyers[keep++] = b;
                float dist = Mathf.Max(.01f, Vector3.Distance(eye, b.P));
                float px = orthoPx > 0 ? M * orthoPx : M * pixK / dist;
                if (px * 1.4f < MinBodyPixels) continue;   // true size (fb/mirescale)
                int lod = px >= 28f && c0 < outs[0].Length ? 0 : px >= 7f && c1 < outs[1].Length ? 1 : 2;
                if (lod == 2 && c2 >= outs[2].Length) continue;
                var inst = new HordeInstance
                {
                    PosYaw = new float4(b.P - new float3(0, .6f * M, 0), b.Yaw),
                    Motion = new float4(M, 5, b.Start, b.Seed),
                    Events = new float4(1.6f, .6f, 0, 0),
                    Extra = new float4(b.Spin, b.Start, 1f, Fx ? -.8f : 0f),   // blightfx: tumbling, the pale belly darkened with tar
                };
                if (lod == 0) outs[0][c0++] = inst; else if (lod == 1) outs[1][c1++] = inst; else outs[2][c2++] = inst;
                var p = (Vector3)b.P;
                los[lod] = Vector3.Min(los[lod], p - Vector3.one * .1f); his[lod] = Vector3.Max(his[lod], p + Vector3.one * .1f);
            }
            flyerCount = keep;
            return keep;
        }

        /// <summary>The bodies other systems placed this frame (AddClinger): each at its level by on-screen size, at its true size like the rest.</summary>
        void Cling(Vector3 eye, float pixK, float orthoPx, ref int c0, ref int c1, ref int c2, Vector3[] los, Vector3[] his)
        {
            for (int i = 0; i < clingerCount; i++)
            {
                var b = clingers[i];
                float dist = Mathf.Max(.01f, Vector3.Distance(eye, b.P));
                float px = (orthoPx > 0 ? orthoPx : pixK / dist) * b.Scale;
                if (px * 1.4f < MinBodyPixels) continue;   // true size (fb/mirescale)
                int lod = px >= 28f && c0 < outs[0].Length ? 0 : px >= 7f && c1 < outs[1].Length ? 1 : 2;
                if (lod == 2 && c2 >= outs[2].Length) continue;
                float s = b.Scale;
                var inst = new HordeInstance
                {
                    PosYaw = new float4(b.P, b.Yaw),
                    Motion = new float4(s, b.Clip, b.Start, b.Seed),
                    Events = new float4(b.Rate, .4f, b.Pitch, b.Roll),
                    Extra = new float4(0, 0, b.Agit, 0),
                };
                if (lod == 0) outs[0][c0++] = inst; else if (lod == 1) outs[1][c1++] = inst; else outs[2][c2++] = inst;
                var p = (Vector3)b.P;
                float r = s * 1.6f;
                los[lod] = Vector3.Min(los[lod], p - Vector3.one * r); his[lod] = Vector3.Max(his[lod], p + Vector3.one * r);
            }
            clingerCount = 0;
        }

        /// <summary>Where the fire is from hex t (map axes, unit; zero when no neighbour burns): the sum of its burning neighbours' directions.</summary>
        static void FireDir(MireField f, int t, out float fx, out float fz)
        {
            fx = fz = 0f;
            int q = t % f.W, r = t / f.W;
            var dirs = (r & 1) == 0 ? HexMath.DirsEven : HexMath.DirsOdd;
            for (int d = 0; d < 6; d++)
            {
                int nq = q + dirs[d * 2], nr = r + dirs[d * 2 + 1];
                if (nr < 0 || nr >= f.H) continue;
                if (f.Wrap) nq = ((nq % f.W) + f.W) % f.W; else if (nq < 0 || nq >= f.W) continue;
                int nt = nr * f.W + nq;
                if (f.Burning(nt)) { fx += HexMath.DirX[d]; fz += HexMath.DirZ[d]; }
            }
            float l = Mathf.Sqrt(fx * fx + fz * fz);
            if (l > 1e-3f) { fx /= l; fz /= l; }
        }

        /// <summary>blightfx: the husks in view, each at its level by on-screen size, sinking into the tar, then into the ground as they fade.</summary>
        int DrawHusks(WorldModel world, Vector3 eye, float pixK, float orthoPx, float camX, float time, ref int c0, ref int c1, ref int c2, Vector3[] los, Vector3[] his)
        {
            // retire the oldest that are over
            while (huskCount > 0 && time - husks[huskHead].Born > HuskLife) { huskHead = (huskHead + 1) % MaxHusks; huskCount--; }
            if (!Fx || huskCount == 0) return 0;
            int drawn = 0;
            for (int i = 0; i < huskCount; i++)
            {
                ref var hk = ref husks[(huskHead + i) % MaxHusks];
                float age = time - hk.Born;
                if (age < 0f) continue;
                // on the heap's top it sinks into the tar over ~8 s; at the end it settles into the ground and shrinks
                float top = Mathf.Max(0f, hk.Top - age * hk.Top / 8f);
                float fade = Mathf.Clamp01((age - (HuskLife - 14f)) / 14f);
                float x = world.Grid.NearX(hk.P.x, camX);
                var p = new Vector3(x, hk.Ground + top - fade * .02f, hk.P.z);
                if (!GeometryUtility.TestPlanesAABB(planes, new Bounds(p, new Vector3(.12f, .12f, .12f)))) continue;
                float dist = Mathf.Max(.01f, Vector3.Distance(eye, p));
                float px = orthoPx > 0 ? M * orthoPx : M * pixK / dist;
                if (px * 1.4f < MinBodyPixels) continue;   // true size (fb/mirescale)
                int lod = px >= 28f && c0 < outs[0].Length ? 0 : px >= 7f && c1 < outs[1].Length ? 1 : 2;
                if (lod == 2 && c2 >= outs[2].Length) continue;
                float s = M * hk.Scale * (1f - .55f * fade);
                // frozen poses: the slump part-way (curled, melting) or the thrown clip still (on its back, legs splayed)
                bool slump = hk.Clip == 4;
                float smoulder = hk.Char > .7f ? Mathf.Clamp01(1f - age / 9f) * .5f : 0f;
                var inst = new HordeInstance
                {
                    PosYaw = new float4(p.x, p.y - (slump ? 0f : .25f * s), p.z, hk.Yaw),
                    Motion = new float4(s, hk.Clip, slump ? time - .62f : 0f, hk.Seed),
                    Events = new float4(slump ? 1f : 0f, smoulder, 0f, hk.Roll),
                    // (captures: belly-up, the model's pale underside read as cream paper cut-outs on the ground: tar-dark at least)
                    Extra = new float4(0f, 0f, 0f, -Mathf.Max(hk.Char, .6f)),
                };
                if (lod == 0) outs[0][c0++] = inst; else if (lod == 1) outs[1][c1++] = inst; else outs[2][c2++] = inst;
                los[lod] = Vector3.Min(los[lod], p - Vector3.one * s * 1.6f); his[lod] = Vector3.Max(his[lod], p + Vector3.one * s * 1.6f);
                drawn++;
            }
            return drawn;
        }

        public void Draw()
        {
            if (!ok) return;
            if (gpuDraw && Crowd is MireCrowdGpu gpu) { gpu.Draw(gpuMats, Shadows ? ShadowCastingMode.On : ShadowCastingMode.Off, lastEye); return; }
            for (int l = 0; l < 3; l++) batches[l].Draw();
        }

        public void Dispose()
        {
            for (int l = 0; l < 3; l++)
            {
                batches[l]?.Dispose(); batches[l] = null;
                if (outs[l].IsCreated) outs[l].Dispose();
                if (materials[l] != null) UnityEngine.Object.Destroy(materials[l]);
            }
            for (int l = 0; l < 2; l++) if (vats[l] != null) UnityEngine.Object.Destroy(vats[l]);
            if (work.IsCreated) work.Dispose();
            Heap.Dispose();
            Crowd?.Dispose(); Crowd = null;
            ok = false;
        }

        // ------------------------------------------------------------------ the per-hex job
        struct TileWork
        {
            public int Tile, Cur, Prev, Draw, Dir, Flags, Lod, Offset;   // Flags: 1 burning, 2 climbing, 4 trench, 8 at a fire line, 16 blightfx on
            public float X, Z, Gy, Gx, Gz, ChangeAt, Mass, Pile, Far, Lift, Top;   // Far: 1 near, up to 3.5 for a body a few pixels long (dims the glow only, never the size)
            public float Flash, FireX, FireZ;   // blightfx: a hit landing (0..1); the direction of the fire at a fire line (map, unit)
            public float PreyX, PreyZ, PreyD;   // blightfx: the nearest enemy to the hex (drawn point, camera-near map x), its distance (99: none)
        }

        [BurstCompile]
        struct BodyJob : IJobParallelFor
        {
            [ReadOnly] public NativeArray<TileWork> Work;
            [NativeDisableParallelForRestriction] public NativeArray<HordeInstance> Out0, Out1, Out2;
            [ReadOnly] public NativeArray<float4> Tiles;    // MireHeap.Tiles
            [ReadOnly] public NativeArray<float2> Obst;     // MireObstacles.Cells (OP.N = 0: none)
            public MireObstParams OP;
            public MireMoveSet Moves;                       // the Mire's moves lifting the heap (MireHeap.Moves)
            public float SlumpT;                            // blightfx: MireBodies.SlumpTime (1.3: the old trailing slump, -perf-off mirealign)
            public MireWoundSet Wounds;                     // blightfx: craters, lanes, collapses (MireHeap.Wounds)
            public int W, H;
            public bool Wrap;
            public float Time, Fuse, Cap;

            static uint Hash(uint v)
            {
                uint state = v * 747796405u + 2891336453u;
                uint word = ((state >> (int)((state >> 28) + 4u)) ^ state) * 277803737u;
                return (word >> 22) ^ word;
            }

            static float R(uint id, uint k) => Hash(id * 16u + k) * (1f / 4294967296f);

            static float2 DirVec(int d)
            {
                switch (d)
                {
                    case 0: return new float2(1f, 0f);
                    case 1: return new float2(.5f, -.8660254f);
                    case 2: return new float2(-.5f, -.8660254f);
                    case 3: return new float2(-1f, 0f);
                    case 4: return new float2(-.5f, .8660254f);
                    case 5: return new float2(.5f, .8660254f);
                    default: return float2.zero;
                }
            }

            /// <summary>The heap's top at a map point (world units above the ground).</summary>
            float Top(float2 m) => MireHeap.Surface(Tiles, W, H, Wrap, Fuse, Cap, Obst, OP, Moves, Wounds, m, Time, out _) * (1f / 25f);

            float Dist(float2 m) => MireObstacles.Sample(Obst, OP, m, out _).x;

            public void Execute(int i)
            {
                var w = Work[i];
                if (w.Lod < 0) return;
                bool thick = w.Mass >= Fuse, burning = (w.Flags & 1) != 0, scorched = (w.Flags & 8) != 0, climbing = (w.Flags & 2) != 0 || w.Pile > 1.5f;
                bool fx = (w.Flags & 16) != 0;
                float2 fireDir = new float2(w.FireX, w.FireZ);
                bool wall = fx && scorched && !burning && math.lengthsq(fireDir) > .1f;
                float2 dir = DirVec(w.Dir);
                bool flowing = w.Dir < 6;
                bool heap = (thick || climbing) && !burning;
                // agitation: frantic everywhere, more so the denser the hex (2026-12-20: "they look very relaxed")
                float dens = math.saturate(w.Mass / math.max(1f, Cap * 2f));
                float agit = heap ? math.saturate(.5f + dens * .9f) : .35f;
                // layers of bodies stacked on the heap: more where it is dense
                float layers = heap ? 1f + dens * 3f + math.min(2f, w.Pile * .25f) : 1f;
                for (int s = 0; s < w.Draw; s++)
                {
                    uint id = (uint)w.Tile * 256u + (uint)s;
                    float r1 = R(id, 1), r2 = R(id, 2), r3 = R(id, 3), r4 = R(id, 4), r5 = R(id, 5), r6 = R(id, 6), r7 = R(id, 7), r8 = R(id, 8), r9 = R(id, 9);
                    float ang = r1 * 6.2832f, rad = math.sqrt(r2) * (heap ? .95f : .82f);
                    float ox = math.cos(ang) * rad, oz = math.sin(ang) * rad;
                    float yaw, edge = 0f, rate;
                    int clip = 0;
                    float start = 0f, pitch = 0f, roll = 0f, scaleK = 1f;
                    float heat = 0f, husk = 0f;   // blightfx: on fire (0..1); a corpse curled up in the flames (char, extra.w < 0)
                    float r10 = R(id, 10), r11 = R(id, 11);
                    // jerks: the heading snaps a few times a second, the body shoves sideways
                    uint tick = (uint)(int)math.floor(Time * (5f + 6f * r9) + r4 * 7f);
                    float jerk = (Hash(id * 977u + tick) * (1f / 4294967296f) - .5f);
                    // fb/polishmove (2026-12-28, jank item 28: "Mire creature movement never improved"): on open ground the bodies
                    // glided along the flow at one steady speed with one steady gait, a conveyor. Now each surges: lunges and
                    // checks in its own rhythm (the speed swings between a fifth and nearly twice its mean, the distance
                    // covered the same), its gait quickening with the lunge, nose dipping and hopping as it springs; and a
                    // third of the thin-ground bodies crawl low and slower on the climbing gait instead of running.
                    float surge = 1f, lunge = 0f;
                    bool crawl = false;
                    if (flowing)
                    {
                        // stream along the flow, wrapping within the hex: at the ends a body dives under (heap) or fades
                        float v = (heap ? .07f : .34f) * (.75f + .5f * r3) * (burning ? 1.6f : 1f);
                        crawl = !heap && !burning && r10 < .3f;
                        if (crawl) v *= .55f;
                        float f = (heap ? .5f : .95f) * (.7f + .6f * r8), A = crawl ? .35f : burning ? .3f : .78f;
                        float th = 6.2832f * (Time * f + r4 * 3.3f);
                        surge = 1f - A * math.cos(th);
                        lunge = math.max(0f, surge - 1f);
                        float along = ox * dir.x + oz * dir.y;
                        float moved = (along + .85f + Time * v - A * v / (6.2832f * f) * math.sin(th) + r4 * 1.7f + 1.7f) % 1.7f - .85f;
                        ox += dir.x * (moved - along); oz += dir.y * (moved - along);
                        edge = math.saturate((math.abs(moved) - .6f) / .25f);
                        // Unity yaw of a map direction (dx, dz) is atan2(dx, -dz)
                        yaw = math.atan2(dir.x, -dir.y) + (r5 - .5f) * .8f;
                        rate = (1.5f + .6f * r6) * (.4f + .6f * surge);
                        if (crawl) { clip = 2; rate = (1.3f + .5f * r6) * (.55f + .45f * surge); }
                        else pitch -= .16f * lunge;
                    }
                    else
                    {
                        // holding: scrabbling about, turning sharply
                        float a = Time * (.6f + .8f * r5) + r6 * 6.2832f;
                        ox += math.cos(a) * .08f; oz += math.sin(a) * .08f;
                        yaw = r5 * 6.2832f + math.sin(Time * 1.3f + r7 * 6.2832f) * 1.6f;
                        rate = 1.3f + .6f * r6;
                    }
                    yaw += jerk * (.5f + 1.1f * agit);
                    ox += jerk * .03f * agit; oz -= jerk * .03f * agit;
                    if (burning && fx)
                    {
                        // blightfx: on fire: it thrashes and bolts in its own direction, wrapped in flame, and a share of
                        // them curl up charred before the cycle starts again (the persistent husks come from MireWounds' caller)
                        float u = math.frac(Time * (.2f + .16f * r6) + r4 * 3.1f);
                        float a2 = r9 * 6.2832f;
                        float run = math.smoothstep(0f, .65f, u) * (.18f + .3f * r3);
                        ox += math.cos(a2) * run; oz += math.sin(a2) * run;
                        yaw = math.atan2(math.cos(a2), -math.sin(a2)) + math.sin(Time * 9f + r7 * 9f) * .9f;
                        clip = 0; rate = 3f + 1.6f * r6;
                        roll = math.sin(Time * (12f + 7f * r5) + r4 * 9f) * .85f;
                        pitch = math.sin(Time * (10f + 5f * r8) + r7 * 7f) * .35f;
                        heat = .75f + .25f * math.sin(Time * 17f + r4 * 20f);
                        if (u > .7f && r10 < .45f)
                        {
                            float curl = math.smoothstep(.7f, .78f, u);
                            clip = 4; start = Time - .62f * curl; rate = 1f;
                            roll = (r7 < .5f ? 1f : -1f) * 2.3f * curl + roll * (1f - curl);
                            pitch *= 1f - curl;
                            heat *= 1f - curl * .7f;
                            husk = curl * (.7f + .3f * r11);
                        }
                    }
                    else if (burning) { yaw += math.sin(Time * 5f + r7 * 9f) * .9f; clip = 0; rate *= 1.5f; }
                    else if (scorched)
                    {
                        // 2026-12-19: at a fire line the front recoils: bodies flinch back from the flames (against the flow) in
                        // jerks, writhe and glow hot, then surge forward again
                        float flinch = math.saturate(math.sin(Time * 2.3f + r4 * 6.2832f) * 1.4f) * .3f;
                        ox -= dir.x * flinch; oz -= dir.y * flinch;
                        yaw += math.sin(Time * 2.6f + r7 * 9f) * .7f; rate *= 1.35f;
                    }
                    float ground = w.Gy + w.Gx * ox + w.Gz * oz;
                    float y = ground;
                    float scale = (1f / 25f) * (.85f + .3f * r7);
                    if (heap)
                    {
                        // on the heap (MireHeap: the surface the slick draws), its slope from two more samples
                        float2 m = new float2(w.X + ox, w.Z + oz);
                        const float e = .09f;
                        float h0 = Top(m), hx = Top(m + new float2(e, 0f)), hz = Top(m + new float2(0f, e));
                        float2 g = new float2(hx - h0, hz - h0) / e;               // rise per unit, map axes
                        float gl = math.length(g);
                        float2 up = gl > 1e-4f ? g / gl : new float2(math.cos(r5 * 6.2832f), math.sin(r5 * 6.2832f));
                        float role = r8;
                        float bodyH = .55f * scale;                                // a body's height, world units
                        float swim = 0f;                                           // fb/polishmove: a swimmer's depth (below, above the heap)
                        int layer = (int)math.floor(r3 * layers);
                        if (role < .5f)
                        {
                            // climbers: up the slope, hauling over each other, sinking back in as the heap churns
                            float u = math.frac(Time * (.22f + .25f * r6) * (.7f + agit) + r4);
                            float2 o = up * (u - .5f) * .3f;
                            ox += o.x; oz += o.y;
                            scaleK = math.saturate(math.min(u, 1f - u) * 7f);
                            yaw = math.atan2(up.x, -up.y) + (r5 - .5f) * .9f + jerk * .6f;
                            clip = 2; rate = 1.9f + 1.4f * agit + .5f * r6;
                        }
                        else if (role < .72f)
                        {
                            // spilling: tumbling down the side, legs flailing (the thrown clip, restarted each slide)
                            float per = 1.1f + .8f * r6;
                            float ph = Time / per + r4;
                            float u = math.frac(ph);
                            float2 o = -up * (u - .3f) * (.25f + gl * .6f);
                            ox += o.x; oz += o.y;
                            scaleK = math.saturate(math.min(u * 6f, (1f - u) * 5f));
                            yaw = math.atan2(-up.x, up.y) + (r5 - .5f) * 2.4f;
                            clip = 5; start = Time - u * per; rate = 1.4f + .6f * r6;
                            roll = (r7 - .5f) * 3.2f + math.sin(Time * 9f + r4 * 9f) * .6f;
                            layer = math.max(layer, 1);
                        }
                        else if (role < .86f)
                        {
                            // on their backs and sides, writhing, legs in the air (on top of the others)
                            roll = (r7 < .5f ? 1f : -1f) * (1.6f + 1.4f * r6) + math.sin(Time * (7f + 6f * r9) + r4 * 6.2832f) * .5f;
                            clip = 0; rate = 2.6f + 1.5f * agit;
                            yaw += Time * (r5 - .5f) * 2f;
                            layer = (int)math.floor(layers);
                        }
                        else
                        {
                            // shoving through: heading anywhere, fast
                            clip = 0; rate = 2.2f + 1.4f * agit + .5f * r6;
                            // fb/polishmove: over half of them swim it, on the wading gait: diving into the tar and breaking
                            // surface again in arcs (nose up coming out, nose down going in, under the slick between arcs)
                            if (r9 < .55f)
                            {
                                float per = .85f + .7f * r6, u = math.frac(Time / per + r4 * 2.1f);
                                float arc = math.sin(u * 3.1416f);
                                float2 fw = new float2(math.sin(yaw), -math.cos(yaw)) * ((u - .5f) * .24f);
                                ox += fw.x; oz += fw.y;
                                clip = 1; rate = 1.8f + 1.2f * agit + .4f * r6;
                                pitch += math.cos(u * 3.1416f) * .75f;
                                swim = (arc - .55f) * bodyH * 1.7f;
                                scaleK = math.saturate(arc * 4f);
                            }
                        }
                        // blightfx: at a fire line the front ranks press into a wall of bodies toward the flames, those nearest
                        // them alight and thrashing; behind them the rest climb over to get at it
                        float wallK = 0f;
                        if (wall)
                        {
                            float side = ox * fireDir.x + oz * fireDir.y;
                            wallK = math.saturate((side + .15f) / .75f);
                            if (wallK > 0f)
                            {
                                ox += fireDir.x * wallK * .12f; oz += fireDir.y * wallK * .12f;
                                yaw = math.atan2(fireDir.x, -fireDir.y) + (r5 - .5f) * 1.2f + jerk * .7f;
                                clip = 2; rate = 2.6f + 1.4f * r6; pitch = .6f * wallK + jerk * .3f;
                                layer += (int)math.round(wallK * 2f * (.6f + .8f * r3));
                                if (wallK > .55f && r10 < .7f)
                                {
                                    heat = math.saturate((wallK - .55f) / .4f) * (.65f + .35f * math.sin(Time * 15f + r4 * 17f));
                                    roll += math.sin(Time * (11f + 6f * r5) + r4 * 9f) * .9f * heat;
                                }
                            }
                        }
                        // blightfx: shoved out of a crater or a machine-gun lane onto its rim or bank, stacked over the others there
                        float pushed = 0f;
                        if (Wounds.N > 0)
                        {
                            float2 pv = Wounds.Push(new float2(w.X + ox, w.Z + oz), out pushed);
                            ox += pv.x; oz += pv.y;
                            if (pushed > .05f)
                            {
                                layer += 1 + (int)(pushed * 2f * r3);
                                if (r10 < .35f) { roll = (r7 < .5f ? 1f : -1f) * (1.8f + 1.2f * r6); clip = 5; start = Time - r4; rate = 1.6f; }
                            }
                        }
                        // the heap under it at its (moved) point
                        m = new float2(w.X + ox, w.Z + oz);
                        float top = Top(m);
                        // pitch / roll from the slope along / across its heading (map forward of a Unity yaw: (sin, -cos))
                        float2 fwd = new float2(math.sin(yaw), -math.cos(yaw)), right = new float2(math.cos(yaw), math.sin(yaw));
                        pitch += math.atan(math.dot(g, fwd)) + jerk * .35f * agit;
                        roll += math.atan(math.dot(g, right));
                        // stacked: each layer half a body over the one below (the heap's top is the mass's envelope)
                        y = ground + top - bodyH * .35f + layer * bodyH * .55f * (.8f + .4f * r9) + w.Lift + swim;
                        // a hop now and then (scrambling over a neighbour)
                        y += math.max(0f, math.sin(Time * (6f + 5f * r6) + r4 * 6.2832f) - .6f) * bodyH * .9f * agit;
                        // 2026-12-20 (mirepile): at a tree, wall or building the heap banks up (Top) and the bodies press against
                        // it without passing through; near one, a share (more where it is denser) climb it, nose up, clinging
                        // to its face, crawling up to near its top and dropping back into the drift
                        if (OP.N > 0)
                        {
                            float2 ob = MireObstacles.Sample(Obst, OP, m, out float ofade);
                            float clear = .45f + bodyH * 25f * .45f;              // metres from the face to the body's middle
                            if (ofade > 0f && ob.x < 4f)
                            {
                                const float oe = .04f;                            // a metre, in world units
                                float2 og = new float2(Dist(m + new float2(oe, 0f)) - Dist(m - new float2(oe, 0f)), Dist(m + new float2(0f, oe)) - Dist(m - new float2(0f, oe)));
                                float ogl = math.length(og);
                                if (ogl > 1e-4f)
                                {
                                    float2 outward = og / ogl;
                                    float share = (.25f + .45f * dens) * ofade;
                                    if (ob.y > .8f && ob.x < 2.6f && R(id, 10) < share)
                                    {
                                        float2 toWall = -outward;
                                        float push = (ob.x - clear) / 25f;
                                        ox += toWall.x * push; oz += toWall.y * push;
                                        float hMax = math.min(ob.y * .92f, 3f + 10f * dens);
                                        float u = math.frac(Time * (.07f + .09f * r6) * (.7f + agit) + r4 * 3.7f);
                                        float hc = math.lerp(top * 25f, math.max(top * 25f, hMax), u);
                                        y = ground + hc / 25f + w.Lift;
                                        yaw = math.atan2(toWall.x, -toWall.y) + (r5 - .5f) * .6f + jerk * .4f;
                                        pitch = 1.3f + (r7 - .5f) * .35f + jerk * .2f;
                                        roll = (r9 - .5f) * .6f;
                                        clip = 2; start = 0f; rate = 2.2f + 1.3f * agit + .4f * r6;
                                        scaleK = math.saturate(math.min(u * 10f, (1f - u) * 8f)) * math.max(scaleK, .6f);
                                    }
                                    else if (ob.x < clear)
                                    {
                                        float push = (clear - ob.x) / 25f;
                                        ox += outward.x * push; oz += outward.y * push;
                                    }
                                }
                            }
                        }
                        scale *= scaleK;
                    }
                    else
                    {
                        rate *= 1f + .3f * agit;
                        scale *= 1f - edge;
                        y += lunge * scale * (crawl ? .05f : .22f);   // fb/polishmove: the spring off the ground in a lunge
                        // blightfx: thin ground too: a blast or a lane clears the bodies out of it
                        if (fx && Wounds.N > 0)
                        {
                            float2 pv = Wounds.Push(new float2(w.X + ox, w.Z + oz), out float pushed);
                            ox += pv.x; oz += pv.y;
                            if (pushed > .05f) { ground = w.Gy + w.Gx * ox + w.Gz * oz; y = ground; }
                        }
                    }
                    // blightfx: a body near one of the players' units goes for it: it turns and presses in, rears and darts
                    // forward to bite, pulls back and strikes again (staggered body by body); the rest of the hex keeps flowing
                    if (fx && w.PreyD < 9f && !burning && r10 > .2f)
                    {
                        float2 tp = new float2(w.PreyX - (w.X + ox), w.PreyZ - (w.Z + oz));
                        float d = math.length(tp);
                        if (d < 1.5f && d > 1e-3f)
                        {
                            float2 to = tp / d;
                            float k = math.saturate((1.5f - d) / .9f);
                            float pull = math.min(math.max(0f, d - .07f), .3f * k);
                            ox += to.x * pull; oz += to.y * pull;
                            float per = .5f + .45f * r6, u = math.frac(Time / per + r4);
                            float dart = u < .16f ? math.smoothstep(0f, .16f, u) : 1f - math.smoothstep(.16f, .62f, u);
                            float reachK = math.min(.11f, math.max(0f, d - pull - .045f)) * k;
                            ox += to.x * dart * reachK; oz += to.y * dart * reachK;
                            yaw = math.lerp(yaw, math.atan2(to.x, -to.y) + jerk * .25f, k);
                            pitch = math.lerp(pitch, .55f * (1f - dart) - .45f * dart, k);
                            if (clip != 2) { clip = 0; rate = math.max(rate, 3.2f + 1.6f * r6); }
                            y += dart * k * scale * .35f;
                        }
                    }
                    // blightfx: hit: the bodies the round lands among jerk back, rear and twist
                    if (fx && w.Flash > .05f && r11 < .45f)
                    {
                        pitch += .75f * w.Flash; roll += (r7 - .5f) * 1.8f * w.Flash;
                        y += w.Flash * scale * .25f;
                    }
                    // rising out of the mass (a slot that was not there) or slumping into it (a slot no longer there)
                    // (blightfx: within SlumpTime, shrinking away as it goes: the mass has moved on, its bodies do not trail it)
                    if (s >= w.Cur) { clip = 4; start = w.ChangeAt + r4 * .15f; rate = 1.4f; if (SlumpT < 1f) scale *= 1f - math.smoothstep(SlumpT * .45f, SlumpT, Time - w.ChangeAt); }
                    else if (s >= w.Prev) { clip = 3; start = w.ChangeAt + r4 * .3f; rate = 1.4f; }
                    if (scale < .002f) scale = 0f;
                    // blightfx: a body on its back or side shows the model's pale belly, which reads as a cream cut-out on the
                    // slick (captures 2026-12-22, bodies flipped by craters and gun lanes); tar it dark as it turns over
                    float tar = fx && heat <= 0f ? .85f * math.smoothstep(1.1f, 1.9f, math.abs(roll)) : 0f;
                    var inst = new HordeInstance
                    {
                        PosYaw = new float4(w.X + ox, y, -(w.Z + oz), yaw),
                        Motion = new float4(scale, clip, start, r6 * 10f),
                        Events = new float4(rate, burning ? 1.3f : scorched ? .8f : (.28f + .14f * r2) * math.saturate(1.6f / w.Far - .1f), pitch, roll),   // far (small on screen) bodies glow less: no orange speckle at wide zoom
                        // z: the shudder (SE/MireCreature); y: a hit flash on some of the hex's bodies; w: on fire (> 0) or a curled husk (< 0)
                        Extra = new float4(0f, r11 < .22f ? w.Flash : 0f, agit, husk > 0f ? -husk : tar > .01f ? -tar : heat),
                    };
                    int o2 = w.Offset + s;
                    if (w.Lod == 0) Out0[o2] = inst; else if (w.Lod == 1) Out1[o2] = inst; else Out2[o2] = inst;
                }
            }
        }
    }
}
