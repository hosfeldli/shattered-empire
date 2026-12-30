using System;
using System.Collections.Generic;
using SE.Core.Units;
using SE.Core.World;
using SE.Runtime.Rendering;
using Unity.Mathematics;
using UnityEngine;
using UnityEngine.Rendering;

namespace SE.Runtime.Horde
{
    /// <summary>
    /// Draws The Blight (BLIGHT survival mode). Each creature is one 64-byte record (HordeInstance) in the batch of its
    /// kind and level of detail; SE/HordeLit poses it on the GPU from that record (twitching, jerking headings, scuttling
    /// bob, stepping legs, swinging and clubbing arms, lunges, pulsing sacs, trembling heads, swaying stalks, gnashing
    /// mouths, clawing up out of the ground; elites larger, darker and smouldering). The CPU only keeps the smoothed
    /// heading, the gait phase and the speed per creature, tests each against the camera's real frustum, picks the level
    /// of detail from its size on screen (the far level casts no shadow) and writes the record. Hives also get roots
    /// along the ground, and the corrupted ground spreads around each hive (ground decals, one per hex, tilted to the
    /// terrain). The unit renderer skips Blight types (HordeTypes.Is).
    /// </summary>
    public sealed partial class HordeRenderer : IDisposable
    {
        // creature sizes in world units (a soldier is ~0.07 tall; these read clearly beside him and grow with zoom)
        static readonly float[] Size = { .11f, .085f, .12f, .26f, .2f, .62f, 1.15f, .13f, .22f, .12f, 1.9f };
        // bounding sphere radius per kind, in model units (legs, arms and a lunge reach past the body)
        static readonly float[] Reach = { 1.05f, .75f, .85f, .95f, .85f, 1f, .95f, 1.1f, .85f, 1f, 1f };
        /// <summary>On-screen height (pixels) above which a creature draws at LOD0, and above which at LOD1; below, LOD2 without shadows.</summary>
        public static float Lod0Pixels = 56f, Lod1Pixels = 16f;

        readonly HordeBatch[] batches = new HordeBatch[HordeMeshes.Kinds * HordeMeshes.Lods];
        readonly Material[] materials = new Material[HordeMeshes.Kinds];
        readonly InstanceBatch tendrils, ground;
        Material groundMaterial;
        Texture2D groundTexture;
        static readonly int HordeTimeId = Shader.PropertyToID("_HordeTime");

        sealed class Anim
        {
            public float X, Z, Speed, Phase, Yaw, StrikeAt, Rise, LastSeen, GroundY;
            // telegraphs and leaps (event stream): wind-up start and length, frenzy end, a leap's arc (from, to, start, length)
            public float WindupAt, WindupDur, FrenzyUntil, LeapAt, LeapDur, LeapAX, LeapAZ, LeapBX, LeapBZ, LeapHeight;
            public CreatureKind Kind;
        }
        readonly Dictionary<int, Anim> anims = new Dictionary<int, Anim>();
        readonly Stack<Anim> pool = new Stack<Anim>();
        readonly List<int> stale = new List<int>();
        readonly Plane[] planes = new Plane[6];
        int groundRevision = -1;

        /// <summary>Creatures drawn / culled by the frustum last frame, per-LOD counts and the CPU cost of Update (ms).</summary>
        public int Drawn { get; private set; }
        public int Culled { get; private set; }
        public readonly int[] LodCounts = new int[HordeMeshes.Lods];
        public float BuildMs { get; private set; }
        /// <summary>Unit ids that rose from the dead recently (claw up out of the ground).</summary>
        public readonly Dictionary<int, float> Rising = new Dictionary<int, float>();

        public HordeRenderer()
        {
            HordeMeshes.Build();
            var shader = Resources.Load<Shader>("Shaders/HordeLit");
            if (shader == null) Debug.LogError("Shattered Empires: missing shader Shaders/HordeLit; the Blight will not draw");
            for (int k = 0; k < HordeMeshes.Kinds; k++)
            {
                if (shader != null) materials[k] = KindMaterial(shader, k);
                for (int l = 0; l < HordeMeshes.Lods; l++)
                    batches[k * HordeMeshes.Lods + l] = new HordeBatch(HordeMeshes.Models[k, l], materials[k], IsNest(k) ? 16 : k == (int)CreatureKind.Colossus || k == (int)CreatureKind.Screamer ? 16 : 128,
                        l < 2 ? ShadowCastingMode.On : ShadowCastingMode.Off);
            }
            tendrils = new InstanceBatch(HordeMeshes.Tendril, RenderResources.Instanced, 64) { Bounds = new Bounds(Vector3.zero, Vector3.one * 1e5f), Buffering = 3 };
            InitPacks();
            var decal = Resources.Load<Shader>("Shaders/GroundDecal");
            if (decal != null)
            {
                groundTexture = CorruptionTexture();
                groundMaterial = new Material(decal) { name = "SE blight ground", enableInstancing = true };
                groundMaterial.SetTexture("_MainTex", groundTexture);
                ground = new InstanceBatch(SE.Runtime.Effects.FadingMarks.Quad("SE blight quad"), groundMaterial, 512)
                { Bounds = new Bounds(Vector3.zero, Vector3.one * 1e5f), Buffering = 1, Shadows = ShadowCastingMode.Off, ReceiveShadows = true };
            }
        }

        /// <summary>
        /// Distance covered per gait cycle, over the body scale, by kind (2026-12-14, user: "walking super fast and jolty").
        /// Was .45 for every kind. Longer strides mean fewer, slower steps for the same ground speed; the big kinds lumber.
        /// Order: crawler, husk, spitter, mauler, broodsac, colossus, hive, leaper, bloater, screamer, heart.
        /// </summary>
        internal static readonly float[] GaitStride = { .62f, .85f, .8f, 1.2f, 1.0f, 1.6f, 1f, .7f, 1.15f, .85f, 1f };

        /// <summary>How each kind moves (SE/HordeLit amplitudes, in model units and radians).</summary>
        static Material KindMaterial(Shader shader, int kind)
        {
            var m = new Material(shader) { name = "SE blight " + HordeMeshes.Names[kind] };
            //                       stride lift  bob   twitch jerk  rate  sac   rate breathe rate tremor sway  jaw   still
            float[][] table =
            {
                new[] { .16f, .10f, .12f, .10f, 1.0f, .8f,  0f,   4f,  .025f, 2.6f, .02f,  .05f, .06f, 0f },   // crawler
                new[] { .14f, .05f, .07f, .06f, .45f, .35f,  .03f, 3f,  .02f,  2.2f, .035f, .04f, .03f, 0f },   // husk
                new[] { .12f, .06f, .05f, .06f, .45f, .35f,  .05f, 4f,  .025f, 2.6f, .015f, .03f, .05f, 0f },   // spitter
                new[] { .12f, .05f, .06f, .04f, .25f, .25f,  0f,   4f,  .025f, 2.2f, .02f,  .03f, .03f, 0f },   // mauler
                new[] { .10f, .07f, .08f, .04f, .35f, .35f,  .06f, 6f,  .05f,  2.6f, .02f,  .04f, .04f, 0f },   // broodsac
                new[] { .10f, .04f, .04f, .02f, .15f, .18f,  .03f, 3f,  .02f,  1.6f, .02f,  .035f, .04f, 0f },  // colossus
                new[] { 0f,   0f,   0f,   0f,   0f,   .5f,  .08f, 2.2f, .05f, 1.4f, 0f,    .04f, .05f, 1f },   // hive
                new[] { .2f,  .12f, .1f,  .14f, 1.6f, 1.2f, 0f,   4f,  .02f,  2.8f, .03f,  .05f, .07f, 0f },   // leaper
                new[] { .08f, .05f, .10f, .03f, .15f, .2f,   .08f, 2.5f, .06f, 1.8f, .015f, .03f, .03f, 0f },   // bloater
                new[] { .12f, .06f, .05f, .08f, .6f,  .5f,   .04f, 5f,  .02f,  2.4f, .05f,  .06f, .09f, 0f },   // screamer
                new[] { 0f,   0f,   0f,   0f,   0f,   .4f,  .12f, 1.6f, .06f, 1.1f, 0f,    .05f, .04f, 1f },   // heart
            };
            var t = table[kind];
            m.SetFloat("_LegStride", t[0]); m.SetFloat("_LegLift", t[1]); m.SetFloat("_Bob", t[2]);
            m.SetFloat("_Twitch", t[3]); m.SetFloat("_JerkAmp", t[4]); m.SetFloat("_JerkRate", t[5]);
            m.SetFloat("_SacAmp", t[6]); m.SetFloat("_SacRate", t[7]); m.SetFloat("_Breathe", t[8]); m.SetFloat("_BreatheRate", t[9]);
            m.SetFloat("_Tremor", t[10]); m.SetFloat("_Sway", t[11]); m.SetFloat("_Jaw", t[12]); m.SetFloat("_Still", t[13]);
            // shoulder pivots (|x|, y, z) of the arm region and the gait swing (tools/blender/build_horde.py)
            m.SetVector("_ArmPivot", kind == 1 ? new Vector4(.17f, .76f, .1f, .35f) : kind == 3 ? new Vector4(.42f, .7f, .02f, .5f) : kind == 5 ? new Vector4(.36f, .82f, 0f, .4f)
                : kind == 7 ? new Vector4(.12f, .4f, .22f, .45f) : kind == 9 ? new Vector4(.12f, .74f, 0f, .3f) : Vector4.zero);
            // the telegraph pose (SE/HordeLit _Windup*): how far the body coils down, swells and rears during a wind-up
            m.SetVector("_Windup", kind == 7 ? new Vector4(.35f, 0f, .3f, 0) : kind == 8 ? new Vector4(0f, .45f, 0f, 0) : kind == 9 ? new Vector4(0f, .08f, -.45f, 0)
                : kind == 5 ? new Vector4(.12f, .05f, .25f, 0) : kind == 0 ? new Vector4(.15f, 0f, -.35f, 0) : new Vector4(.1f, .05f, .1f, 0));
            m.SetFloat("_Gloss", kind == 6 || kind == 10 ? .35f : kind == 8 ? .6f : .45f);
            // specials keep a coloured rim so they read out of the crowd (with the ground halo, HordeRenderer.Packs Halo)
            m.SetVector("_Accent", kind == 7 ? new Vector4(1f, .55f, .12f, .9f) : kind == 8 ? new Vector4(.7f, 1f, .15f, .9f)
                : kind == 9 ? new Vector4(.8f, .3f, 1f, 1f) : kind == 5 ? new Vector4(1f, .2f, .12f, .7f) : Vector4.zero);
            return m;
        }

        /// <summary>A blotchy, veined decal: dark rot with dull, slightly lighter veins, soft and ragged at the edge.</summary>
        static Texture2D CorruptionTexture()
        {
            const int S = 128;
            var t = new Texture2D(S, S, TextureFormat.RGBA32, true) { name = "SE blight corruption", wrapMode = TextureWrapMode.Clamp };
            var px = new Color32[S * S];
            for (int y = 0; y < S; y++) for (int x = 0; x < S; x++)
            {
                float u = (x + .5f) / S - .5f, v = (y + .5f) / S - .5f, r = Mathf.Sqrt(u * u + v * v) * 2f;
                float n = Mathf.PerlinNoise(x * .06f, y * .06f) * .6f + Mathf.PerlinNoise(x * .17f + 9, y * .17f + 3) * .4f;
                float vein = Mathf.Abs(Mathf.PerlinNoise(x * .045f + 31, y * .045f + 17) - .5f);
                float veinMask = Mathf.Clamp01(1f - vein * 22f);
                float edge = Mathf.Clamp01((1.02f - r + (n - .5f) * .45f) * 4f);
                var rot = Color.Lerp(new Color(.16f, .17f, .1f), new Color(.3f, .24f, .26f), n);
                var c = Color.Lerp(rot, new Color(.24f, .25f, .15f), veinMask * .6f);   // tideclean: dark, dull veins (were bright bile)
                c.a = edge * (.72f + n * .25f);
                px[y * S + x] = c;
            }
            t.SetPixels32(px);
            t.Apply(true);
            return t;
        }

        static bool IsNest(int kind) => kind == (int)CreatureKind.Hive || kind == (int)CreatureKind.Heart;

        /// <summary>A telegraph from the event stream ('windup'): the creature holds its coil / swell / rear pose for the given seconds.</summary>
        public void NoteWindup(int id, float time, float seconds) { if (anims.TryGetValue(id, out var a)) { a.WindupAt = time; a.WindupDur = Mathf.Max(.1f, seconds); } }

        /// <summary>A leap ('pounce', or a climb ending): draw an arc from (ax, az) to (bx, bz) over the given seconds and height (world units).</summary>
        public void NoteLeap(int id, float ax, float az, float bx, float bz, float time, float seconds, float height)
        {
            if (!anims.TryGetValue(id, out var a)) return;
            a.LeapAt = time; a.LeapDur = seconds; a.LeapAX = ax; a.LeapAZ = az; a.LeapBX = bx; a.LeapBZ = bz; a.LeapHeight = height;
            a.WindupDur = 0f;
        }

        /// <summary>A shriek: every creature within the radius of (x, z) is frenzied until the given time (redder, twitchier).</summary>
        public void NoteFrenzy(HexGrid grid, float x, float z, float radius, float until)
        {
            float r2 = radius * radius;
            foreach (var a in anims.Values)
            {
                float dx = grid.DxWrap(x, a.X), dz = a.Z - z;
                if (dx * dx + dz * dz <= r2 && a.FrenzyUntil < until) a.FrenzyUntil = until;
            }
            FrenzyPacks(grid, x, z, radius, until);
        }

        /// <summary>Whether a creature is drawn now (its last known position, for effects): false when unknown.</summary>
        public bool TryPosition(int id, out float x, out float z)
        {
            if (anims.TryGetValue(id, out var a)) { x = a.X; z = a.Z; return true; }
            x = z = 0; return false;
        }

        /// <summary>Note a strike from the event stream: the creature rears back and lunges, or clubs down.</summary>
        public void NoteStrike(int id, float time) { if (anims.TryGetValue(id, out var a)) a.StrikeAt = time; }

        public void Update(UnitStore store, WorldModel world, HordeState state, Camera cam, float camX, float camDist, float time, float dt)
        {
            long t0 = System.Diagnostics.Stopwatch.GetTimestamp();
            foreach (var b in batches) b.Clear();
            tendrils.Clear();
            BeginPacks();
            Drawn = Culled = 0;
            Array.Clear(LodCounts, 0, LodCounts.Length);
            if (!world.Ready || cam == null) return;
            currentWorld = world; camDistNow = camDist;
            Shader.SetGlobalFloat(HordeTimeId, time);
            var grid = world.Grid;
            if (ground != null && groundRevision != state.HiveRevision) RebuildGround(world, state);
            GeometryUtility.CalculateFrustumPlanes(cam, planes);
            Vector3 eye = cam.transform.position;
            // pixels per world unit at distance 1 (screen-space size for the level of detail)
            float pixK = cam.orthographic ? 0f : cam.pixelHeight / (2f * Mathf.Tan(cam.fieldOfView * .5f * Mathf.Deg2Rad));
            float orthoPx = cam.orthographic ? cam.pixelHeight / (2f * Mathf.Max(.01f, cam.orthographicSize)) : 0f;
            // far zoom: creatures grow so the swarm still reads as a swarm (they would be specks)
            float zoom = Mathf.Clamp(camDist / 34f, 1f, 3.2f);
            for (int s = 0; s < store.SlotCount; s++)
            {
                ref var u = ref store.Records[s];
                if (!u.InUse || !HordeTypes.Is(store.Types, u.TypeIndex)) continue;
                if (KindOfIndex(store, u.TypeIndex) == CreatureKind.None) continue;   // the Mire's knots (blight_mire): MireBodies draws the field
                store.Position(s, out float sx, out float sz);
                // a pack of swarm bodies (its body count in the squad 'men' field): drawn as a crowd (HordeRenderer.Packs)
                // (docs/blight/HORDE_PACKS.md §1: every swarm creature with a men count is a pack, even of one body)
                if (u.Motion.Men >= 1 || packs.ContainsKey(u.Id))
                {
                    var pk = KindOfIndex(store, u.TypeIndex);
                    if (IsSwarm(pk))
                    {
                        // hp is the pack's, cosmetic: bodies are drawn whole (a pack loses bodies, not health)
                        ObservePack(world, u.Id, pk, sx, sz, store.Facing(s), Mathf.Max(0, u.Motion.Men), 1f, u.Target > 0 || (u.Flags & 1) != 0, state.EliteOf(u.Id), time);
                        continue;
                    }
                }
                if (!anims.TryGetValue(u.Id, out var a))
                {
                    a = pool.Count > 0 ? pool.Pop() : new Anim();
                    a.X = sx; a.Z = sz; a.Speed = 0; a.Kind = HordeTypes.KindOf(store.Types.Name(u.TypeIndex));
                    a.Phase = (u.Id * .618f) % 1f * 6.28f; a.Yaw = store.Facing(s); a.StrikeAt = -1000f;
                    a.WindupAt = a.FrenzyUntil = a.LeapAt = -1000f; a.WindupDur = a.LeapDur = 0f;
                    a.Rise = Rising.TryGetValue(u.Id, out float riseAt) && time - riseAt < 2f ? riseAt : -1000f;
                    a.GroundY = world.GroundHeight(sx, sz);
                    anims[u.Id] = a;
                }
                a.LastSeen = time;
                // a leap or a climb: the snapshot jumps the creature; draw it flying along an arc instead
                float lift = 0f;
                if (a.LeapDur > 0f && time - a.LeapAt < a.LeapDur)
                {
                    float k = Mathf.Clamp01((time - a.LeapAt) / a.LeapDur);
                    sx = a.LeapAX + grid.DxWrap(a.LeapAX, a.LeapBX) * k; sz = Mathf.Lerp(a.LeapAZ, a.LeapBZ, k);
                    lift = 4f * k * (1f - k) * a.LeapHeight;
                }
                float x = grid.NearX(sx, camX);
                float mdx = grid.DxWrap(a.X, sx), mdz = sz - a.Z, moved = Mathf.Sqrt(mdx * mdx + mdz * mdz);
                a.Speed = Mathf.Lerp(a.Speed, dt > 0 ? Mathf.Min(3f, moved / dt) : 0f, 1f - Mathf.Exp(-dt * 3f));   // eased (was 8/s): snapshot steps no longer jerk the gait
                a.X = sx; a.Z = sz;
                if (a.Kind == CreatureKind.None) continue;
                int kind = (int)a.Kind;
                int elite = state.EliteOf(u.Id);
                float scale = Size[kind] * (IsNest(kind) ? 1f : zoom) * (1f + .12f * Mathf.Min(5, elite));
                // heading: eases toward the server's facing (crawlers snap round fastest); the twitch is on the GPU
                float turn = Mathf.DeltaAngle(a.Yaw * Mathf.Rad2Deg, store.Facing(s) * Mathf.Rad2Deg) * Mathf.Deg2Rad;
                a.Yaw += turn * (1f - Mathf.Exp(-dt * (a.Kind == CreatureKind.Crawler ? 14f : 6f)));
                a.Phase = (a.Phase + a.Speed * dt / (scale * GaitStride[kind]) * 6.2832f) % 6.2832f;
                // frustum test on a sphere around the body (the ground height from the last visible frame)
                float radius = scale * Reach[kind];
                var center = new Vector3(x, a.GroundY + lift + scale * .45f, -sz);
                if (!Visible(center, radius)) { Culled++; continue; }
                a.GroundY = world.GroundHeight(x, sz);
                center.y = a.GroundY + lift + scale * .45f;
                float dist = Vector3.Distance(center, eye);
                float px = cam.orthographic ? scale * orthoPx : scale * pixK / Mathf.Max(.01f, dist);
                int lod = px > Lod0Pixels ? 0 : px > Lod1Pixels ? 1 : 2;
                var feet = MapSpace.W(x, a.GroundY + lift, sz);
                var rec = new HordeInstance
                {
                    PosYaw = new float4(feet, MapSpace.Yaw(a.Yaw)),
                    Motion = new float4(scale, a.Phase, Mathf.Clamp01(a.Speed / .3f), (u.Id * .6180339f) % 1f * 10f),
                    Events = new float4(a.StrikeAt, a.Rise, elite, u.Hp * .01f),
                    Extra = new float4(u.Target > 0 ? 1 : 0, a.WindupAt, a.WindupDur, a.FrenzyUntil),
                };
                batches[kind * HordeMeshes.Lods + lod].Add(rec, center, radius);
                LodCounts[lod]++;
                Drawn++;
                if (IsSpecial(a.Kind)) Halo(a.Kind, feet, scale, time, u.Id);
                if (IsNest(kind)) Roots(world, feet, x, sz, a.GroundY, scale * (a.Kind == CreatureKind.Heart ? .8f : 1f), u.Id * .37f);
            }
            // forget creatures not seen for a while
            if (anims.Count > 0 && Time.frameCount % 60 == 0)
            {
                stale.Clear();
                foreach (var kv in anims) if (time - kv.Value.LastSeen > 5f) stale.Add(kv.Key);
                foreach (var id in stale) { pool.Push(anims[id]); anims.Remove(id); Rising.Remove(id); }
                // risings whose creature never showed up (out of view, killed at once) are dropped after a while too
                stale.Clear();
                foreach (var kv in Rising) if (time - kv.Value > 10f) stale.Add(kv.Key);
                foreach (var id in stale) Rising.Remove(id);
            }
            ExtraPacks?.Invoke(this, world, time);
            UpdatePacks(world, cam, eye, camX, pixK, orthoPx, time, dt);
            foreach (var b in batches) b.Upload();
            tendrils.Upload();
            BuildMs = (System.Diagnostics.Stopwatch.GetTimestamp() - t0) * 1000f / System.Diagnostics.Stopwatch.Frequency;
        }

        /// <summary>Packs from outside the snapshot (HordeBench's synthetic crowd): called each frame between the store pass and the pack update.</summary>
        public Action<HordeRenderer, WorldModel, float> ExtraPacks;

        CreatureKind[] kindByType = new CreatureKind[64];
        UnitTypes kindTypes;

        /// <summary>The creature kind of a unit type index (cached; no string work per frame).</summary>
        CreatureKind KindOfIndex(UnitStore store, int index)
        {
            if (!ReferenceEquals(kindTypes, store.Types)) { kindTypes = store.Types; for (int i = 0; i < kindByType.Length; i++) kindByType[i] = (CreatureKind)255; }
            if (index < 0) return CreatureKind.None;
            if (index >= kindByType.Length)
            {
                int old = kindByType.Length;
                Array.Resize(ref kindByType, Math.Max(index + 1, old * 2));
                for (int i = old; i < kindByType.Length; i++) kindByType[i] = (CreatureKind)255;
            }
            // fb/mire (2026-12-28): the strains (blight_brute, blight_spitter: the old pack Spitter's name) are MireStrains'
            if ((int)kindByType[index] == 255) kindByType[index] = MireStrains.Is(store.Types, index) ? CreatureKind.None : HordeTypes.KindOf(store.Types.Name(index));
            return kindByType[index];
        }

        bool Visible(Vector3 c, float r)
        {
            for (int i = 0; i < 6; i++) if (planes[i].GetDistanceToPoint(c) < -r) return false;
            return true;
        }

        /// <summary>A hive's roots spread over the ground around it, each tilted to the slope it runs down.</summary>
        void Roots(WorldModel world, float3 basePos, float x, float z, float ground, float scale, float seed)
        {
            for (int k = 0; k < 9; k++)
            {
                float ang = k * .698f + seed, len = scale * (.9f + (k % 3) * .35f);
                var root = basePos + new float3(math.sin(ang), 0, math.cos(ang)) * scale * .35f;
                float g = world.GroundHeight(x + math.sin(ang) * len, z - math.cos(ang) * len);
                root.y = ground + .01f;
                var dir = quaternion.EulerYXZ(-math.atan2(g - ground, len), ang, 0);
                tendrils.Add(InstanceData.TRS(root, dir, new float3(scale * .7f, scale * .7f, len), new float4(.9f, .9f, .85f, 0)));
            }
        }

        /// <summary>
        /// ±1 hex of deterministic jitter per tile: the server's rule (horde.js rotJitter, docs/blight/DESIGN.md §5), so the
        /// rot drawn here is exactly the ground that heals and speeds the creatures.
        /// </summary>
        public static float RotJitter(int t) => (unchecked((uint)t * 0x9E3779B1u) / 4294967296f) * 2f - 1f;

        readonly HashSet<int> groundSeen = new HashSet<int>();

        /// <summary>
        /// Corrupted ground: a tilted decal on every hex of each nest's organic rot (radius + jitter). The advancing edge
        /// fades out (fb/tideclean: no glowing bile front or red Heart rot, only dark ground); a burned nest's rot (flag 2) dries grey and fades.
        /// </summary>
        void RebuildGround(WorldModel world, HordeState state)
        {
            groundRevision = state.HiveRevision;
            ground.Clear();
            var grid = world.Grid;
            var seen = groundSeen;
            seen.Clear();
            var r = new System.Random(7);
            // live nests first: a hex under live rot never draws as dried
            for (int pass = 0; pass < 2; pass++)
            foreach (var h in state.Hives)
            {
                if ((h.Flag == 2) != (pass == 1)) continue;
                int center = grid.TileAt(h.X, h.Z);
                if (center < 0) continue;
                int rad = h.Radius;
                if (rad < 0) continue;
                int cq = grid.Q(center), cr = grid.R(center);
                for (int dr = -rad - 1; dr <= rad + 1; dr++) for (int dq = -rad - 2; dq <= rad + 2; dq++)
                {
                    int q = cq + dq, row = cr + dr;
                    if (row < 0 || row >= grid.H) continue;
                    if (!grid.Wrap && (q < 0 || q >= grid.W)) continue;
                    int t = row * grid.W + ((q % grid.W) + grid.W) % grid.W;
                    int hd = HexMath.Dist(center, t, grid.W, grid.Wrap);
                    if (hd > rad + RotJitter(t) || !seen.Add(t)) continue;
                    float tx = grid.CenterX(t), tz = grid.CenterZ(t);
                    float gy = world.GroundHeight(tx, tz);
                    // tilt to the ground (finite differences)
                    float hx = world.GroundHeight(tx + .6f, tz) - world.GroundHeight(tx - .6f, tz), hz = world.GroundHeight(tx, tz + .6f) - world.GroundHeight(tx, tz - .6f);
                    var nMap = math.normalize(new float3(-hx / 1.2f, 1f, -hz / 1.2f));
                    var n = MapSpace.W(nMap);
                    var tilt = Quaternion.FromToRotation(Vector3.up, new Vector3(n.x, n.y, n.z));
                    var q2 = (quaternion)(tilt * Quaternion.Euler(0, (float)r.NextDouble() * 360f, 0));
                    float edge = Mathf.Clamp01(hd / Mathf.Max(1f, rad));
                    float size = 2.6f + (float)r.NextDouble() * .8f;
                    // tint (fb/tideclean): the front (outermost ring) fades out, the Heart's rot is a little darker; dried rot is grey and faint
                    float4 tint = h.Flag == 2 ? new float4(.62f, .6f, .56f, Mathf.Lerp(.5f, .25f, edge))
                        : hd >= rad ? new float4(.9f, .9f, .88f, .4f)
                        : h.Flag == 1 ? new float4(.85f, .84f, .84f, Mathf.Lerp(1f, .7f, edge))
                        : new float4(1f, 1f, 1f, Mathf.Lerp(.95f, .6f, edge));
                    ground.Add(InstanceData.TRS(MapSpace.W(new float3(tx, gy + .012f, tz)), q2, new float3(size, 1, size * (.8f + (float)r.NextDouble() * .4f)), tint));
                }
            }
            ground.Upload();
        }

        public void Draw()
        {
            ground?.Draw();
            DrawPacks();
            foreach (var b in batches) b.Draw();
            tendrils.Draw();
        }

        public void Clear()
        {
            foreach (var a in anims.Values) pool.Push(a);
            anims.Clear(); Rising.Clear();
            ground?.Clear(); groundRevision = -1;
            ClearPacks();
        }

        public void Dispose()
        {
            DisposePacks();
            foreach (var b in batches) b.Dispose();
            tendrils.Dispose(); ground?.Dispose();
            foreach (var m in materials) if (m != null) UnityEngine.Object.Destroy(m);
            if (groundMaterial != null) UnityEngine.Object.Destroy(groundMaterial);
            if (groundTexture != null) UnityEngine.Object.Destroy(groundTexture);
        }
    }
}
