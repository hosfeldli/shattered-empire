using System;
using System.Collections.Generic;
using SE.Core.World;
using SE.Runtime.Rendering;
using Unity.Mathematics;
using UnityEngine;
using UnityEngine.Rendering;
using Unity.Burst;
using Unity.Collections;
using Unity.Jobs;

namespace SE.Runtime.Horde
{
    /// <summary>
    /// Horde packs (docs/balance/BLIGHT_HORDE.md "Network and Unity rendering"): the server sends one unit per pack of 8-120
    /// swarm bodies (its body count rides the squad 'men' field), and every client turns it into the same crowd. Each body
    /// keeps a slot in a jittered disc around the pack centre, seeded by pack id and slot, with a radius that grows with
    /// sqrt(n); the disc stretches along the heading with speed and leans forward when the pack is fighting. Bodies trail
    /// the centre by a seeded lag and settle back at a seeded rate, plus a slow jostle, so a moving pack reads as a mob.
    /// When n drops, the bodies nearest the last hit (or the front) die: they topple in SE/HordeLit, lie for a while, sink,
    /// and leave an ichor splat for 20 s (both capped). Splits, merges and climbs move bodies between packs keeping their
    /// world positions, so nothing pops. A wall pile stacks bodies up a ramp against the wall to the pile height, and
    /// climbers haul themselves up and over to land on the far side.
    /// Everything lives in fixed arrays (no per-body objects, materials or allocations); bodies go into the same instanced
    /// HordeBatch draws as single creatures, plus a fourth, far level (a tiny body, HordeMeshes.Far) and a dark mass decal
    /// under each pack, so a far crowd stays a moving texture of bodies at a fraction of the cost.
    /// </summary>
    public sealed unsafe partial class HordeRenderer
    {
        /// <summary>Per-kind body radius of the server's footprint rule (docs/blight/HORDE_PACKS.md §1.2; crawler, husk, spitter, mauler, broodsac).</summary>
        static readonly float[] BodyRadius = { .10f, .12f, .13f, .22f, .20f };
        /// <summary>Pack footprint, the same on server and client: R = bodyRadius * (1 + 1.2 * (sqrt(n) - 1)) map units.</summary>
        public static float FootR(CreatureKind kind, int n) => BodyRadius[Mathf.Clamp((int)kind, 0, 4)] * (1f + 1.2f * (Mathf.Sqrt(Mathf.Max(1, n)) - 1f));
        public const int PackMax = 128;
        /// <summary>
        /// Body heights in 1080p pixels (the screen height is normalised to 1080, so a level is picked at the same zoom at any
        /// resolution): LOD0 above the first, LOD1, LOD2, then the far body; scaled by the adaptive bias. Tuned 2026-12-14 for a
        /// 40 degree camera: a Crawler (~.105 units) is full detail to camera distance ~6.5 (close-up), LOD1 to ~15 (battle zoom),
        /// LOD2 to ~35, the far body beyond.
        /// </summary>
        public static float PackLod0Pixels = 24f, PackLod1Pixels = 10f, PackLod2Pixels = 4f;
        const float ReferenceHeight = 1080f;
        /// <summary>Adaptive detail: raised when frames run over budget (fewer, cheaper bodies first), eased back when there is room.</summary>
        public static float LodBias = 1f;
        public static bool AdaptiveDetail = true;
        /// <summary>Seconds a corpse lies, sinks, and how long its splat stays.</summary>
        public const float CorpseLie = 7f, CorpseSink = 2.5f, SplatSeconds = 20f;

        public static bool IsSwarm(CreatureKind k) => k <= CreatureKind.Broodsac;
        static bool IsSpecial(CreatureKind k) => k == CreatureKind.Leaper || k == CreatureKind.Bloater || k == CreatureKind.Screamer || k == CreatureKind.Colossus;

        struct Body
        {
            public float Ox, Oz, Oy;      // offset from the pack centre (map units), height above ground (piles)
            public float Yaw, Phase, Speed, Pitch;
            public float Lag, Rate;       // seeded: how far it trails the centre's motion, how fast it settles (1/s)
            public float Born, Rise;      // when it joined (spawn), when it clawed out of the ground (husks)
            public int Seed;              // stable per body
        }

        sealed class Pack
        {
            public int Id, Target, N, Serial, Credit, Debt, Incoming, Elite;
            public CreatureKind Kind;
            public readonly Body[] B = new Body[PackMax];
            // the bodies stay pinned for the pack's (pooled) life, so the Burst body job reads and writes them in place
            public System.Runtime.InteropServices.GCHandle Pin;
            public readonly System.IntPtr Ptr;
            public Pack()
            {
                Pin = System.Runtime.InteropServices.GCHandle.Alloc(B, System.Runtime.InteropServices.GCHandleType.Pinned);
                Ptr = Pin.AddrOfPinnedObject();
            }
            public float X, Z, Vx, Vz, Speed01, Yaw, Hp, LastSeen, FirstSeen, CreditUntil, DebtUntil;
            public bool Engaged, Seen, Fresh, Killed, Wrapped;
            public float HitX, HitZ, HitAt, SpawnX, SpawnZ, SpawnAt = -1000f;
            public float FrenzyUntil;
            // wall pile: foot of the wall, unit normal away from the wall (toward the pack side), height in bodies
            public float PileH, PileShown, WallX, WallZ, Nx, Nz, PileW, PileAt;
            public float GroundY, Gx, Gz;
            public float GroundAtX = 1e9f, GroundAtZ = 1e9f, GroundR, Ground0;   // where (and at what footprint) the ground plane was last sampled
        }

        struct Corpse { public float X, Z, Y, Yaw, Scale, At; public int Kind, Seed; public quaternion Tilt; public float Elite; }
        struct Climber
        {
            public float Ax, Ay, Az, Wx, Wz, Nx, Nz, Top, Bx, Bz, At, Dur, Scale, Yaw;
            public int Kind, Seed, Dest; public bool Live;
        }

        readonly Dictionary<int, Pack> packs = new Dictionary<int, Pack>();
        readonly Stack<Pack> packPool = new Stack<Pack>();
        readonly List<Pack> packList = new List<Pack>();
        readonly List<int> packStale = new List<int>();
        // split and merge hand-overs announced by events (new pack id -> (source, bodies); absorbed id -> receiver)
        readonly Dictionary<int, (int from, int count)> splitFrom = new Dictionary<int, (int, int)>();
        readonly Dictionary<int, int> mergeInto = new Dictionary<int, int>();
        Corpse[] corpses = new Corpse[2048];
        int corpseHead, corpseCount;
        readonly Climber[] climbers = new Climber[768];
        int climberHigh;
        readonly HordeBatch[] farBatches = new HordeBatch[HordeMeshes.Kinds];
        InstanceBatch splats, masses, halos;
        Material splatMaterial, massMaterial, haloMaterial;
        Texture2D splatTexture, massTexture, haloTexture;

        /// <summary>Packs and bodies drawn last frame; bodies at each level (0-2 models, 3 far body); corpses and climbers.</summary>
        public int Packs { get; private set; }
        public int Bodies { get; private set; }
        public int BodiesDrawn { get; private set; }
        public readonly int[] BodyLods = new int[4];
        public int CorpsesDrawn { get; private set; }
        public int SplatsDrawn { get; private set; }
        public int ClimbersLive { get; private set; }
        public int Deaths { get; private set; }

        void InitPacks()
        {
            for (int k = 0; k < HordeMeshes.Kinds; k++)
                if (IsSwarm((CreatureKind)k) && materials[k] != null)
                {
                    farBatches[k] = new HordeBatch(HordeMeshes.Far[k], materials[k], 64, ShadowCastingMode.Off);
                    for (int l = 0; l < 4; l++)
                        packBatches[k * 4 + l] = new HordeBatch(l < 3 ? HordeMeshes.Models[k, l] : HordeMeshes.Far[k], materials[k], 16,
                            l == 0 ? ShadowCastingMode.On : ShadowCastingMode.Off);
                }
            var decal = Resources.Load<Shader>("Shaders/GroundDecal");
            if (decal == null) return;
            var quad = SE.Runtime.Effects.FadingMarks.Quad("SE blight pack quad");
            splatTexture = SplatTexture(); massTexture = MassTexture(); haloTexture = HaloTexture();
            splatMaterial = new Material(decal) { name = "SE blight splat", enableInstancing = true }; splatMaterial.SetTexture("_MainTex", splatTexture);
            massMaterial = new Material(decal) { name = "SE blight mass", enableInstancing = true }; massMaterial.SetTexture("_MainTex", massTexture);
            haloMaterial = new Material(decal) { name = "SE blight halo", enableInstancing = true }; haloMaterial.SetTexture("_MainTex", haloTexture);
            splats = new InstanceBatch(quad, splatMaterial, 1024) { Bounds = new Bounds(Vector3.zero, Vector3.one * 1e5f), Buffering = 3, Shadows = ShadowCastingMode.Off, ReceiveShadows = true };
            masses = new InstanceBatch(quad, massMaterial, 256) { Bounds = new Bounds(Vector3.zero, Vector3.one * 1e5f), Buffering = 3, Shadows = ShadowCastingMode.Off, ReceiveShadows = true };
            halos = new InstanceBatch(quad, haloMaterial, 32) { Bounds = new Bounds(Vector3.zero, Vector3.one * 1e5f), Buffering = 3, Shadows = ShadowCastingMode.Off, ReceiveShadows = false };
        }

        // ------------------------------------------------------------------ events (call before Update in the frame)

        /// <summary>Whether this id is a pack being drawn.</summary>
        public bool IsPack(int id) => packs.ContainsKey(id);

        /// <summary>A hit on a pack at (x, z): the next bodies to die are those nearest it.</summary>
        public void NoteHit(int id, float x, float z, float time)
        {
            if (!packs.TryGetValue(id, out var p)) return;
            p.HitX = x; p.HitZ = z; p.HitAt = time;
        }

        /// <summary>The pack's drawn centre (map), false when it is not drawn.</summary>
        public bool TryPackCentre(int id, out float x, out float z)
        {
            if (packs.TryGetValue(id, out var p)) { x = p.X; z = p.Z; return true; }
            x = z = 0; return false;
        }

        /// <summary>Bodies joining pack <paramref name="id"/> in the next second appear at (x, z) (a broodsac burst), not at the rear.</summary>
        public void NoteSpawnPoint(int id, float x, float z, float time)
        {
            if (!packs.TryGetValue(id, out var p)) return;
            p.SpawnX = x; p.SpawnZ = z; p.SpawnAt = time;
        }

        /// <summary>An area blast at (x, z): every pack it reaches takes its next deaths nearest the blast centre.</summary>
        public void NoteBlast(HexGrid grid, float x, float z, float radius, float time)
        {
            foreach (var p in packList)
            {
                float dx = grid != null ? grid.DxWrap(x, p.X) : p.X - x, dz = p.Z - z, r = radius + FootR(p.Kind, p.N);
                if (dx * dx + dz * dz <= r * r) { p.HitX = x; p.HitZ = z; p.HitAt = time; }
            }
        }

        /// <summary>A pack was destroyed (its kill event): every body left falls where it stands.</summary>
        public void NoteKilled(int id, float time)
        {
            if (!packs.TryGetValue(id, out var p) || p.Killed) return;
            p.Killed = true;
            for (int i = p.N - 1; i >= 0; i--) KillBody(p, i, time);
        }

        /// <summary>Split: <paramref name="count"/> bodies of pack <paramref name="from"/> become the new pack <paramref name="to"/>.</summary>
        public void NoteSplit(int from, int to, int count, float time)
        {
            if (from == to || count <= 0) return;
            splitFrom[to] = (from, count);
            // the new pack may already be drawn (event after the snapshot): hand the bodies over now
            if (packs.TryGetValue(to, out var dst) && packs.TryGetValue(from, out var src) && dst.Fresh) HandOver(src, dst, count, time, true);
        }

        /// <summary>Merge: pack <paramref name="from"/> joins pack <paramref name="to"/> (its bodies walk over, nobody dies).</summary>
        public void NoteMerge(int from, int to, int count, float time)
        {
            if (from == to) return;
            mergeInto[from] = to;
            if (packs.TryGetValue(from, out var src) && packs.TryGetValue(to, out var dst)) { HandOver(src, dst, src.N, time, false); src.Credit = 0; src.Killed = true; }
        }

        /// <summary>A wall pile: pack <paramref name="id"/> stacks <paramref name="height"/> bodies against the wall whose foot is (wx, wz); (fromX, fromZ) is on the pack's side.</summary>
        public void NotePile(int id, float wx, float wz, float fromX, float fromZ, float height, float halfWidth, float time)
        {
            if (!packs.TryGetValue(id, out var p)) return;
            float nx = fromX - wx, nz = fromZ - wz, l = Mathf.Sqrt(nx * nx + nz * nz);
            if (l < 1e-3f) { nx = -Mathf.Sin(p.Yaw); nz = -Mathf.Cos(p.Yaw); l = 1f; }
            p.WallX = wx; p.WallZ = wz; p.Nx = nx / l; p.Nz = nz / l;
            p.PileH = Mathf.Max(0, height); p.PileW = halfWidth > 0 ? halfWidth : 0; p.PileAt = time;
        }

        /// <summary>
        /// Climb: <paramref name="count"/> bodies of pack <paramref name="from"/> go up its pile and over the wall at (wx, wz),
        /// landing at (bx, bz) over about <paramref name="seconds"/> each, staggered, and join pack <paramref name="to"/> (0: the nearest pack there).
        /// </summary>
        public void NoteClimb(WorldModel world, int from, int to, int count, float wx, float wz, float bx, float bz, float seconds, float time)
        {
            if (!packs.TryGetValue(from, out var p) || count <= 0) return;
            if (p.PileH <= 0) NotePile(from, wx, wz, p.X, p.Z, 6, 0, time);
            float top = PileTop(p) + .05f;
            int moved = 0;
            for (; moved < count && p.N > 0; moved++)
            {
                int slot = FreeClimber();
                if (slot < 0) break;
                // the top of the pile goes first (pile slots are the lowest indices; the last pile slot is the top)
                int pile = Mathf.Min(p.N, Mathf.RoundToInt(p.PileShown));
                int i = pile > 0 ? pile - 1 : NearestTo(p, wx, wz);
                ref var b = ref p.B[i];
                ref var c = ref climbers[slot];
                c.Live = true; c.Kind = (int)p.Kind; c.Seed = b.Seed; c.Dest = to;
                c.Ax = p.X + b.Ox; c.Az = p.Z + b.Oz; c.Ay = b.Oy;
                c.Wx = wx; c.Wz = wz; c.Nx = p.Nx; c.Nz = p.Nz; c.Top = top; c.Bx = bx; c.Bz = bz;
                c.At = time + moved * .22f; c.Dur = Mathf.Max(.6f, seconds); c.Scale = BodyScale(p.Kind, p.Elite); c.Yaw = MapSpace.MapYaw(-p.Nx, -p.Nz);
                RemoveBody(p, i);
                if (to != 0 && packs.TryGetValue(to, out var dst)) dst.Incoming++;
            }
            if (moved > 0) { p.Credit += moved; p.CreditUntil = time + 1.5f; }
        }

        /// <summary>A shriek reached the packs within the radius: frenzied (redder, twitchier) until the given time.</summary>
        void FrenzyPacks(HexGrid grid, float x, float z, float radius, float until)
        {
            float r2 = radius * radius;
            foreach (var p in packList)
            {
                float dx = grid.DxWrap(x, p.X), dz = p.Z - z;
                if (dx * dx + dz * dz <= r2 && p.FrenzyUntil < until) p.FrenzyUntil = until;
            }
        }

        // ------------------------------------------------------------------ per frame

        /// <summary>Begin a frame of packs: every pack is marked unseen until <see cref="ObservePack"/> sees it.</summary>
        void BeginPacks()
        {
            foreach (var p in packList) { p.Seen = false; p.Fresh = false; }
            masses?.Clear(); splats?.Clear(); halos?.Clear();
            foreach (var b in farBatches) b?.Clear();
            foreach (var b in packBatches) b?.Clear();
            Packs = Bodies = BodiesDrawn = CorpsesDrawn = SplatsDrawn = 0;
            Array.Clear(BodyLods, 0, BodyLods.Length);
        }

        /// <summary>One pack in this frame's snapshot: centre (map), facing (map yaw), body count, front body health 0..1.</summary>
        public void ObservePack(WorldModel world, int id, CreatureKind kind, float x, float z, float yaw, int n, float hp, bool engaged, int elite, float time)
        {
            if (!packs.TryGetValue(id, out var p))
            {
                p = packPool.Count > 0 ? packPool.Pop() : new Pack();
                p.Id = id; p.Kind = kind; p.N = 0; p.Serial = 0; p.Credit = p.Debt = p.Incoming = 0;
                p.X = x; p.Z = z; p.Vx = p.Vz = 0; p.Speed01 = 0; p.Yaw = yaw; p.FirstSeen = time; p.HitAt = -1000f; p.FrenzyUntil = -1000f;
                p.PileH = p.PileShown = 0; p.Killed = false; p.Wrapped = false; p.SpawnAt = -1000f;
                p.GroundY = world.GroundHeight(x, z); p.Gx = p.Gz = 0; p.GroundAtX = 1e9f;
                packs[id] = p; packList.Add(p);
                p.Fresh = true;
            }
            p.Seen = true; p.LastSeen = time;
            p.Target = Mathf.Clamp(n, 0, PackMax); p.Hp = hp; p.Engaged = engaged; p.Elite = elite;
            p.Kind = kind;
            // the centre moves with the store's interpolated position; displacement drives the bodies' lag
            float dx = world.Grid.DxWrap(p.X, x), dz = z - p.Z;
            p.Wrapped = dx * dx + dz * dz > 4f;    // a jump (leap, re-sync): no trailing
            if (!p.Wrapped) { p.Vx = dx; p.Vz = dz; }
            else { p.Vx = p.Vz = 0; }
            p.X = x; p.Z = z;
            float turn = Mathf.DeltaAngle(p.Yaw * Mathf.Rad2Deg, yaw * Mathf.Rad2Deg) * Mathf.Deg2Rad;
            p.Yaw += turn * .12f;
        }

        /// <summary>Resolve this frame's packs (hand-overs, deaths, births), simulate the bodies and add them to the batches.</summary>
        void UpdatePacks(WorldModel world, Camera cam, Vector3 eye, float camX, float pixK, float orthoPx, float time, float dt)
        {
            // level-of-detail pixels in 1080p terms (see PackLod0Pixels)
            float toRef = cam != null && cam.pixelHeight > 0 ? ReferenceHeight / cam.pixelHeight : 1f;
            pixK *= toRef; orthoPx *= toRef;
            var grid = world.Grid;
            // packs that vanished: merged into a neighbour (event or same kind close by and growing), killed, or out of view
            packStale.Clear();
            foreach (var p in packList)
            {
                if (p.Seen) continue;
                if (p.N > 0 && !p.Killed)
                {
                    Pack dst = null;
                    if (mergeInto.TryGetValue(p.Id, out int into)) packs.TryGetValue(into, out dst);
                    dst ??= NearestGrowing(grid, p);
                    if (dst != null) HandOver(p, dst, p.N, time, false);
                }
                if (time - p.LastSeen > .05f) packStale.Add(p.Id);
            }
            foreach (var id in packStale) DropPack(id);
            // new packs: bodies handed over from the pack they split from (event, or the same kind next to it that shrank)
            foreach (var p in packList)
            {
                if (!p.Fresh) continue;
                Pack src = null; int count = p.Target;
                if (splitFrom.TryGetValue(p.Id, out var sf)) { packs.TryGetValue(sf.from, out src); count = sf.count; splitFrom.Remove(p.Id); }
                src ??= NearestShrinking(grid, p);
                if (src != null && src != p) HandOver(src, p, Mathf.Min(count, src.N), time, true);
            }
            if (mergeInto.Count > 64) mergeInto.Clear();
            if (splitFrom.Count > 64) splitFrom.Clear();

            float zoomBody = Mathf.Clamp(Mathf.Sqrt(Mathf.Max(1f, camDistNow / 34f)), 1f, 1.7f);
            float bias = Mathf.Max(.5f, LodBias);
            using (MkReconcile.Auto()) foreach (var p in packList) Reconcile(p, time);
            RunPacks(world, grid, eye, camX, pixK, orthoPx, zoomBody, bias, time, dt);
            using (MkEffects.Auto())
            {
                UpdateClimbers(world, grid, eye, camX, pixK, orthoPx, zoomBody, bias, time);
                EmitCorpses(world, grid, eye, camX, pixK, orthoPx, bias, time);
            }
            FinishPacks();
            foreach (var b in farBatches) b?.Upload();
            masses?.Upload(); splats?.Upload(); halos?.Upload();
        }

        float camDistNow = 34f;
        static readonly Unity.Profiling.ProfilerMarker MkReconcile = new("SE.Horde.Reconcile"), MkPrepare = new("SE.Horde.Prepare"),
            MkJobs = new("SE.Horde.Jobs"), MkEffects = new("SE.Horde.Effects");

        void Reconcile(Pack p, float time)
        {
            if (p.Killed) return;
            if (time > p.CreditUntil) p.Credit = 0;
            if (time > p.DebtUntil) p.Debt = 0;
            // credit: bodies that left early (split, climb) before the server's count dropped; spent as the count drops
            p.Credit = Mathf.Min(p.Credit, Mathf.Max(0, p.Target - p.N));
            p.Debt = Mathf.Min(p.Debt, Mathf.Max(0, p.N - p.Target));
            p.Incoming = Mathf.Max(0, p.Incoming);
            int target = p.Target;
            if (p.N > target + p.Debt)
            {
                int deaths = p.N - target - p.Debt;
                bool recent = time - p.HitAt < 1.5f;
                // the front takes the losses when no hit point is known
                float hx = recent ? p.HitX : p.X + Mathf.Sin(p.Yaw) * FootR(p.Kind, p.N);
                float hz = recent ? p.HitZ : p.Z + Mathf.Cos(p.Yaw) * FootR(p.Kind, p.N);
                for (int k = 0; k < deaths && p.N > 0; k++) KillBody(p, NearestTo(p, hx, hz), time);
            }
            else if (p.N < target - p.Credit - p.Incoming)
            {
                int births = target - p.Credit - p.Incoming - p.N;
                float r = FootR(p.Kind, target);
                bool rise = Rising.TryGetValue(p.Id, out float riseAt) && time - riseAt < 2f;
                for (int k = 0; k < births && p.N < PackMax; k++)
                {
                    // a pack seen for the first time stands in its disc; later arrivals come in from behind
                    bool first = time - p.FirstSeen < .1f;
                    int i = p.N;
                    Slot(p.Id, i, Mathf.Max(target, 1), r, out float u, out float v);
                    if (time - p.SpawnAt < 1f && currentWorld != null)
                    {
                        // a broodsac burst: the newcomers spill out of the burst point
                        float ja = Hash01(p.Id + p.Serial, 19) * 6.283f, jr = Hash01(p.Id + p.Serial, 20) * .12f;
                        AddBody(p, currentWorld.Grid.DxWrap(p.X, p.SpawnX) + Mathf.Cos(ja) * jr, p.SpawnZ - p.Z + Mathf.Sin(ja) * jr, 0f, time, -1000f);
                        continue;
                    }
                    float back = first || rise ? 0f : -r * 1.1f;
                    AddBody(p, Rotate(p.Yaw, u + back, v, out float oz), oz, 0f, time, rise ? riseAt + k * .06f : -1000f);
                }
            }
        }

        static float Rotate(float yaw, float u, float v, out float z)
        {
            float s = Mathf.Sin(yaw), c = Mathf.Cos(yaw);
            z = u * c - v * s;
            return u * s + v * c;
        }

        void AddBody(Pack p, float ox, float oz, float oy, float time, float rise)
        {
            if (p.N >= PackMax) return;
            ref var b = ref p.B[p.N++];
            int seed = p.Id * 131 + p.Serial++;
            b.Ox = ox; b.Oz = oz; b.Oy = oy; b.Seed = seed;
            b.Yaw = p.Yaw + (Hash01(seed, 3) - .5f) * .8f; b.Phase = Hash01(seed, 4) * 6.28f; b.Speed = 0; b.Pitch = 0;
            b.Lag = .08f + Hash01(seed, 5) * .32f; b.Rate = 1.6f + Hash01(seed, 6) * 3.4f;
            b.Born = time; b.Rise = rise;
        }

        void RemoveBody(Pack p, int i)
        {
            p.N--;
            if (i != p.N) p.B[i] = p.B[p.N];
        }

        void KillBody(Pack p, int i, float time)
        {
            if (i < 0 || i >= p.N) return;
            ref var b = ref p.B[i];
            float x = p.X + b.Ox, z = p.Z + b.Oz;
            AddCorpse(x, z, b.Yaw, (int)p.Kind, BodyScale(p.Kind, p.Elite), b.Seed, p.Elite, time);
            RemoveBody(p, i);
            Deaths++;
        }

        int NearestTo(Pack p, float x, float z)
        {
            int best = 0; float bd = float.MaxValue;
            for (int i = 0; i < p.N; i++)
            {
                float dx = p.X + p.B[i].Ox - x, dz = p.Z + p.B[i].Oz - z, d = dx * dx + dz * dz;
                if (d < bd) { bd = d; best = i; }
            }
            return best;
        }

        /// <summary>Move <paramref name="count"/> bodies from src to dst keeping their world positions (the ones nearest dst go).</summary>
        void HandOver(Pack src, Pack dst, int count, float time, bool split)
        {
            count = Mathf.Min(count, src.N, PackMax - dst.N);
            for (int k = 0; k < count; k++)
            {
                int i = NearestTo(src, dst.X, dst.Z);
                ref var b = ref src.B[i];
                if (dst.N < PackMax)
                {
                    float wx = src.X + b.Ox, wz = src.Z + b.Oz;
                    ref var d = ref dst.B[dst.N++];
                    d = b;
                    d.Ox = currentWorld != null ? currentWorld.Grid.DxWrap(dst.X, wx) : wx - dst.X; d.Oz = wz - dst.Z;
                }
                RemoveBody(src, i);
            }
            if (split) { src.Credit += count; src.CreditUntil = time + 1.5f; }
            else { dst.Debt += count; dst.DebtUntil = time + 1.5f; }
            dst.Fresh = false;
        }

        Pack NearestGrowing(HexGrid grid, Pack gone)
        {
            Pack best = null; float bd = 2.2f * 2.2f;
            foreach (var p in packList)
            {
                if (p == gone || !p.Seen || p.Kind != gone.Kind || p.Target <= p.N - p.Debt) continue;
                float dx = grid.DxWrap(gone.X, p.X), dz = p.Z - gone.Z, d = dx * dx + dz * dz;
                if (d < bd) { bd = d; best = p; }
            }
            return best;
        }

        Pack NearestShrinking(HexGrid grid, Pack fresh)
        {
            Pack best = null; float bd = 2.6f * 2.6f;
            foreach (var p in packList)
            {
                if (p == fresh || p.Fresh || !p.Seen || p.Kind != fresh.Kind || p.Target >= p.N) continue;
                float dx = grid.DxWrap(fresh.X, p.X), dz = p.Z - fresh.Z, d = dx * dx + dz * dz;
                if (d < bd) { bd = d; best = p; }
            }
            return best;
        }

        void DropPack(int id)
        {
            if (!packs.TryGetValue(id, out var p)) return;
            packs.Remove(id); packList.Remove(p); mergeInto.Remove(id);
            p.N = 0;
            packPool.Push(p);
        }

        /// <summary>Slot i of n in the pack's disc (map units, u along the heading, v to the side): a sunflower disc, jittered per pack and slot.</summary>
        static void Slot(int id, int i, int n, float r, out float u, out float v)
        {
            float t = (i + .5f) / n;
            float rr = r * math.sqrt(t) * (.8f + .4f * Hash01(id * 977 + i, 1));
            float a = i * 2.3999632f + (Hash01(id * 977 + i, 2) - .5f) * 1.2f + id * .71f;
            u = rr * math.cos(a); v = rr * math.sin(a);
        }

        static float Hash01(int a, int b)
        {
            uint h = unchecked((uint)a * 0x9E3779B1u ^ (uint)b * 0x85EBCA77u);
            h ^= h >> 15; h = unchecked(h * 0x2C1B3C6Du); h ^= h >> 12; h = unchecked(h * 0x297A2D39u); h ^= h >> 15;
            return (h & 0xFFFFFF) / 16777216f;
        }

        // swarm bodies are drawn a little smaller than the old single creatures (a pack is many weak bodies; a Mauler pack would
        // otherwise be a wall of giants), still close to the server footprint spacing so a pack reads as a filled mob
        static readonly float[] PackScale = { .95f, .92f, .85f, .62f, .7f };
        static float BodyScale(CreatureKind k, int elite) => Size[(int)k] * PackScale[Mathf.Clamp((int)k, 0, 4)] * (1f + .12f * Mathf.Min(5, elite));

        float PileTop(Pack p) => Layers(math.max(1, Mathf.RoundToInt(p.PileShown)), out _) * PileStep(p.Kind) + .02f;
        static float PileStep(CreatureKind k) => Size[(int)k] * .42f;

        /// <summary>Layers of a pile of <paramref name="count"/> bodies (a ramp: each layer one narrower than the one below) and the base width.</summary>
        static int Layers(int count, out int baseWidth)
        {
            baseWidth = math.max(2, (int)math.ceil((math.sqrt(8f * count + 1f) - 1f) * .5f));
            int layers = 0, left = count;
            for (int w = baseWidth; w > 0 && left > 0; w--) { left -= w; layers++; }
            return layers;
        }

        /// <summary>Pile slot j (0 = bottom, outermost) of a pile of <paramref name="count"/>: along-wall offset, distance from the wall, height.</summary>
        static void PileSlot(int j, int count, float step, float halfWidth, int seed, out float along, out float depth, out float height, out float layerK)
        {
            int layers = Layers(count, out int baseW);
            int layer = 0, w = baseW, start = 0;
            while (layer < layers - 1 && j >= start + w) { start += w; w--; layer++; }
            int idx = j - start;
            float spacing = halfWidth > 0 ? 2f * halfWidth / math.max(1, baseW) : step * 2.1f;
            along = (idx - (w - 1) * .5f) * spacing + (Hash01(seed, 11) - .5f) * spacing * .5f;
            depth = .02f + (layers - 1 - layer) * step * 1.25f + Hash01(seed, 12) * step * .5f;
            height = layer * step * .85f;
            layerK = layers > 1 ? layer / (float)(layers - 1) : 1f;
        }

        /// <summary>Per pack, what the body job needs (filled on the main thread after the pack's hand-overs, deaths and births).</summary>
        struct PackJob
        {
            public long Ptr;                      // the pack's pinned Body[] (Pack.Pin)
            public int N, Base, Id, Pile, Lod, Visible, Inside, Engaged, Wrapped, Elite, Bucket, Crawler;
            public float X, Z, Cx, Vx, Vz, Yaw, R, Scale, DrawScale, Speed01, GroundY, Gx, Gz;
            public float StrideLen;   // world distance per gait cycle over the body scale (HordeRenderer.GaitStride, 2026-12-14)
            public float PileW, WallDx, WallDz, Nx, Nz, Step, Frenzy, Reach;
        }

        /// <summary>
        /// The bodies of every pack, one pack per work item (Burst, all cores): settle each body toward its slot in the
        /// disc or the wall pile, trail and jostle, turn and step, then cull it against the frustum and write its SE/HordeLit
        /// record (code = the kind x level bucket, 255 = not drawn).
        /// </summary>
        [BurstCompile]
        unsafe struct BodyJob : IJobParallelFor
        {
            [ReadOnly] public NativeArray<PackJob> Packs;
            [NativeDisableParallelForRestriction] public NativeArray<HordeInstance> Out;
            [NativeDisableParallelForRestriction] public NativeArray<byte> Code;
            public float4 P0, P1, P2, P3, P4, P5;
            public float Time, Dt;

            bool Visible(float3 c, float r)
            {
                return math.dot(P0.xyz, c) + P0.w >= -r && math.dot(P1.xyz, c) + P1.w >= -r && math.dot(P2.xyz, c) + P2.w >= -r
                    && math.dot(P3.xyz, c) + P3.w >= -r && math.dot(P4.xyz, c) + P4.w >= -r && math.dot(P5.xyz, c) + P5.w >= -r;
            }

            public void Execute(int k)
            {
                var p = Packs[k];
                var B = (Body*)p.Ptr;
                int n = p.N, pile = p.Pile;
                float r = p.R, dt = Dt, time = Time, scale = p.Scale;
                float sp = p.Speed01;
                float stretchU = 1f + .45f * sp, stretchV = 1f - .12f * sp;
                math.sincos(p.Yaw, out float sinY, out float cosY);
                float wallYaw = math.atan2(-p.Nx, -p.Nz);
                float tx0 = p.Nz, tz0 = -p.Nx;
                bool engaged = p.Engaged != 0, piledAny = pile > 0;
                float mx = p.Vx, mz = p.Vz;
                float kPitch = 1f - math.exp(-dt * 5f), kOy = 1f - math.exp(-dt * 3f), kSpeed = 1f - math.exp(-dt * 3f);   // gait speed eased (was 8/s): jostle no longer jerks the step rate
                float kTurn = 1f - math.exp(-dt * (p.Crawler != 0 ? 10f : 5f));
                float lim = r * 2.2f + .3f;
                float frontR = -r * .2f;
                for (int i = 0; i < n; i++)
                {
                    ref var b = ref B[i];
                    float tx, tz, ty = 0f, tPitch = 0f;
                    bool piled = i < pile;
                    if (piled)
                    {
                        PileSlot(i, pile, p.Step, p.PileW, b.Seed, out float along, out float depth, out float h, out float lk);
                        tx = p.WallDx + p.Nx * depth + tx0 * along;
                        tz = p.WallDz + p.Nz * depth + tz0 * along;
                        ty = h; tPitch = .35f + .75f * lk;
                    }
                    else
                    {
                        Slot(p.Id, i - pile, math.max(1, n - pile), r, out float u, out float v);
                        if (engaged) u = u * .7f + r * .3f;
                        u *= stretchU; v *= stretchV;
                        float js = r * .14f + .015f;
                        u += math.sin(time * (.5f + Hash01(b.Seed, 7)) + b.Seed) * js;
                        v += math.sin(time * (.4f + Hash01(b.Seed, 8) * .8f) + b.Seed * 1.7f) * js;
                        tx = u * sinY + v * cosY; tz = u * cosY - v * sinY;
                    }
                    float ox = b.Ox, oz = b.Oz;
                    if (p.Wrapped == 0) { float lag = b.Lag * (piled ? .2f : 1f); b.Ox -= mx * lag; b.Oz -= mz * lag; }
                    float kk = 1f - math.exp(-dt * (piled ? b.Rate * 1.4f : b.Rate));
                    b.Ox += (tx - b.Ox) * kk; b.Oz += (tz - b.Oz) * kk;
                    if (piledAny || b.Oy != 0f) { b.Oy += (ty - b.Oy) * kOy; b.Pitch += (tPitch - b.Pitch) * kPitch; if (!piledAny && b.Oy < .001f) { b.Oy = 0f; b.Pitch = 0f; } }
                    float d2 = b.Ox * b.Ox + b.Oz * b.Oz;
                    if (d2 > lim * lim && !piled) { float s = lim * math.rsqrt(d2); b.Ox *= s; b.Oz *= s; }
                    float wx = mx + (b.Ox - ox), wz = mz + (b.Oz - oz);
                    float bs = dt > 0 ? math.sqrt(wx * wx + wz * wz) / dt : 0f;
                    b.Speed += (math.min(bs, 3f) - b.Speed) * kSpeed;
                    float want = piled ? wallYaw : b.Speed > scale * .5f ? math.atan2(wx, wz) : p.Yaw + (Hash01(b.Seed, 9) - .5f) * (engaged ? .5f : 1.1f);
                    float turn = want - b.Yaw;
                    turn -= math.round(turn / (2f * math.PI)) * 2f * math.PI;
                    b.Yaw += turn * kTurn;
                    float gait = piled ? .2f + .4f * math.abs(math.sin(time * 1.4f + b.Seed)) : b.Speed;
                    b.Phase = (b.Phase + gait * dt / (scale * p.StrideLen) * 6.2832f) % 6.2832f;

                    // ---- draw
                    int at = p.Base + i;
                    if (p.Visible == 0) { Code[at] = 255; continue; }
                    float x = p.Cx + b.Ox, z = p.Z + b.Oz;
                    float y = p.GroundY + p.Gx * b.Ox + p.Gz * b.Oz + b.Oy;
                    float ds = p.DrawScale;
                    if (p.Inside == 0 && !Visible(new float3(x, y + ds * .45f, -z), p.Reach)) { Code[at] = 255; continue; }
                    float bScale = ds * (.9f + .2f * Hash01(b.Seed, 10));
                    if (b.Rise < -100f) bScale *= .4f + .6f * math.saturate((time - b.Born) / .35f);
                    float moving = math.saturate(b.Speed / .3f);
                    if (b.Pitch > .02f) moving = 1f + b.Pitch;
                    float strike = -1000f;
                    if (engaged && (b.Ox * sinY + b.Oz * cosY) > frontR)
                    {
                        float period = 1.1f + Hash01(b.Seed, 13) * .9f;
                        strike = time - ((time + Hash01(b.Seed, 14) * period) % period);
                    }
                    Out[at] = new HordeInstance
                    {
                        PosYaw = new float4(x, y, -z, math.PI - b.Yaw),
                        Motion = new float4(bScale, b.Phase, moving, (b.Seed * .6180339f) % 1f * 10f),
                        Events = new float4(strike, b.Rise, p.Elite, 1f),
                        Extra = new float4(engaged ? 1 : 0, -1000f, 0f, p.Frenzy),
                    };
                    Code[at] = (byte)p.Bucket;
                }
            }
        }

        /// <summary>Gather the drawn bodies by kind and level (a counting sort into one array) with each bucket's bounds.</summary>
        [BurstCompile]
        struct GatherJob : IJob
        {
            [ReadOnly] public NativeArray<PackJob> Packs;
            [ReadOnly] public NativeArray<HordeInstance> Out;
            [ReadOnly] public NativeArray<byte> Code;
            public NativeArray<HordeInstance> Sorted;
            public NativeArray<int> Counts;      // [Buckets] counts, then [Buckets] starts
            public NativeArray<float3> Bounds;   // [Buckets] min, then [Buckets] max
            public int PackCount;

            public void Execute()
            {
                for (int b = 0; b < PackBuckets; b++) { Counts[b] = 0; Bounds[b] = new float3(1e9f); Bounds[PackBuckets + b] = new float3(-1e9f); }
                for (int k = 0; k < PackCount; k++)
                {
                    var p = Packs[k];
                    for (int i = 0; i < p.N; i++) { byte c = Code[p.Base + i]; if (c != 255) Counts[c]++; }
                }
                int start = 0;
                for (int b = 0; b < PackBuckets; b++) { Counts[PackBuckets + b] = start; start += Counts[b]; }
                for (int b = 0; b < PackBuckets; b++) Counts[b] = 0;
                for (int k = 0; k < PackCount; k++)
                {
                    var p = Packs[k];
                    for (int i = 0; i < p.N; i++)
                    {
                        byte c = Code[p.Base + i];
                        if (c == 255) continue;
                        var rec = Out[p.Base + i];
                        Sorted[Counts[PackBuckets + c] + Counts[c]] = rec;
                        Counts[c]++;
                        var centre = rec.PosYaw.xyz + new float3(0, rec.Motion.x * .45f, 0);
                        Bounds[c] = math.min(Bounds[c], centre - p.Reach);
                        Bounds[PackBuckets + c] = math.max(Bounds[PackBuckets + c], centre + p.Reach);
                    }
                }
            }
        }

        const int PackBuckets = 5 * 4;   // swarm kinds x (3 model levels + the far body)
        readonly HordeBatch[] packBatches = new HordeBatch[PackBuckets];
        NativeArray<PackJob> packJobs;
        NativeArray<HordeInstance> packOut, packSorted;
        NativeArray<byte> packCodes;
        NativeArray<int> packCounts;
        NativeArray<float3> packBounds;

        void EnsurePackArrays(int packsNeeded, int bodiesNeeded)
        {
            if (!packCounts.IsCreated) { packCounts = new NativeArray<int>(PackBuckets * 2, Allocator.Persistent); packBounds = new NativeArray<float3>(PackBuckets * 2, Allocator.Persistent); }
            if (!packJobs.IsCreated || packJobs.Length < packsNeeded)
            {
                if (packJobs.IsCreated) packJobs.Dispose();
                packJobs = new NativeArray<PackJob>(Mathf.Max(256, Mathf.NextPowerOfTwo(packsNeeded)), Allocator.Persistent, NativeArrayOptions.UninitializedMemory);
            }
            if (!packOut.IsCreated || packOut.Length < bodiesNeeded)
            {
                if (packOut.IsCreated) { packOut.Dispose(); packSorted.Dispose(); packCodes.Dispose(); }
                int n = Mathf.Max(4096, Mathf.NextPowerOfTwo(bodiesNeeded));
                packOut = new NativeArray<HordeInstance>(n, Allocator.Persistent, NativeArrayOptions.UninitializedMemory);
                packSorted = new NativeArray<HordeInstance>(n, Allocator.Persistent, NativeArrayOptions.UninitializedMemory);
                packCodes = new NativeArray<byte>(n, Allocator.Persistent, NativeArrayOptions.UninitializedMemory);
            }
        }

        void DisposePackArrays()
        {
            if (packJobs.IsCreated) packJobs.Dispose();
            if (packOut.IsCreated) { packOut.Dispose(); packSorted.Dispose(); packCodes.Dispose(); }
            if (packCounts.IsCreated) { packCounts.Dispose(); packBounds.Dispose(); }
        }

        /// <summary>The per-pack part of the frame on the main thread: ground plane, pile easing, culling, level, mass decal, the job record.</summary>
        void PreparePack(WorldModel world, HexGrid grid, Pack p, ref PackJob j, Vector3 eye, float camX, float pixK, float orthoPx, float zoomBody, float bias, float time, float dt)
        {
            int n = p.N;
            float r = FootR(p.Kind, Mathf.Max(n, p.Target));
            float speed = dt > 0 ? Mathf.Sqrt(p.Vx * p.Vx + p.Vz * p.Vz) / dt : 0f;
            float scale = BodyScale(p.Kind, p.Elite);
            p.Speed01 = Mathf.Lerp(p.Speed01, Mathf.Clamp01(speed / (scale * 2.4f)), 1f - Mathf.Exp(-dt * 4f));
            // the ground under the pack as a plane (centre and slope): three height samples per pack, not one per body
            // (resampled only once the pack has moved a little: three height lookups per pack per frame added up at 600+ packs)
            float gdx = p.X - p.GroundAtX, gdz = p.Z - p.GroundAtZ;
            if (gdx * gdx + gdz * gdz > .0016f || Mathf.Abs(r - p.GroundR) > .05f)
            {
                p.GroundAtX = p.X; p.GroundAtZ = p.Z; p.GroundR = r;
                float y0 = world.GroundHeight(p.X, p.Z);
                float e = Mathf.Max(.2f, r);
                p.Gx = (world.GroundHeight(p.X + e, p.Z) - y0) / e;
                p.Gz = (world.GroundHeight(p.X, p.Z + e) - y0) / e;
                p.Ground0 = y0; gdx = gdz = 0f;
            }
            p.GroundY = p.Ground0 + p.Gx * gdx + p.Gz * gdz;
            // the wall pile: ease the shown height toward the server's; forget it when the pack walks off
            if (p.PileH > 0)
            {
                float wdx = grid.DxWrap(p.WallX, p.X), wdz = p.Z - p.WallZ;
                if (wdx * wdx + wdz * wdz > (r + 1.6f) * (r + 1.6f) || time - p.PileAt > 30f) p.PileH = 0;
            }
            p.PileShown = Mathf.MoveTowards(p.PileShown, Mathf.Min(p.PileH, n), dt * 6f);
            float drawScale = scale * zoomBody;
            float cx = grid.NearX(p.X, camX);
            float top = p.PileShown > .5f ? PileTop(p) + drawScale : drawScale;
            var centre = new Vector3(cx, p.GroundY + top * .5f, -p.Z);
            float sphere = r * 2.2f + .3f + top;
            bool visible = SphereVisible(centre, sphere);
            int lod = 3;
            if (visible)
            {
                float dist = Mathf.Max(.01f, Vector3.Distance(centre, eye));
                float px = orthoPx > 0 ? drawScale * orthoPx : drawScale * pixK / dist;
                lod = px > PackLod0Pixels * bias ? 0 : px > PackLod1Pixels * bias ? 1 : px > PackLod2Pixels * bias ? 2 : 3;
                // the mass under the mob: trampled, dark ground that reads as the crowd from far out (and grounds it close in)
                if (masses != null && p.PileShown < .5f)
                {
                    float mr = (r * 2.4f + drawScale * 2f) * (lod == 3 ? 1.15f : 1f);
                    float alpha = Mathf.Clamp01(.25f + n / 60f) * (lod == 3 ? .9f : .55f);
                    var at = MapSpace.W(cx, p.GroundY + .01f, p.Z);
                    masses.Add(InstanceData.TRS(at, time * .05f + p.Id * 1.3f, new float3(mr, 1, mr * (1.1f + .25f * p.Speed01)), new float4(.85f, .9f, .8f, alpha)));
                }
            }
            j.Ptr = (long)p.Ptr; j.N = n; j.Id = p.Id; j.Elite = p.Elite;
            j.Pile = Mathf.Min(n, Mathf.RoundToInt(p.PileShown));
            j.Lod = lod; j.Visible = visible ? 1 : 0; j.Inside = visible && SphereInside(centre, sphere) ? 1 : 0;
            j.Engaged = p.Engaged ? 1 : 0; j.Wrapped = p.Wrapped ? 1 : 0; j.Crawler = p.Kind == CreatureKind.Crawler ? 1 : 0;
            j.Bucket = (int)p.Kind * 4 + lod;
            j.X = p.X; j.Z = p.Z; j.Cx = cx; j.Vx = p.Vx; j.Vz = p.Vz; j.Yaw = p.Yaw; j.R = r; j.Scale = scale; j.DrawScale = drawScale;
            j.StrideLen = GaitStride[(int)p.Kind];
            j.Speed01 = p.Speed01; j.GroundY = p.GroundY; j.Gx = p.Gx; j.Gz = p.Gz;
            j.PileW = p.PileW; j.WallDx = grid.DxWrap(p.X, p.WallX); j.WallDz = p.WallZ - p.Z; j.Nx = p.Nx; j.Nz = p.Nz; j.Step = PileStep(p.Kind);
            j.Frenzy = p.FrenzyUntil; j.Reach = drawScale * Reach[(int)p.Kind];
        }

        bool SphereVisible(Vector3 c, float r)
        {
            for (int i = 0; i < 6; i++) if (planes[i].GetDistanceToPoint(c) < -r) return false;
            return true;
        }

        bool SphereInside(Vector3 c, float r)
        {
            for (int i = 0; i < 6; i++) if (planes[i].GetDistanceToPoint(c) < r) return false;
            return true;
        }

        /// <summary>Run the body job over every live pack and hand the gathered buckets to their instanced draws.</summary>
        void RunPacks(WorldModel world, HexGrid grid, Vector3 eye, float camX, float pixK, float orthoPx, float zoomBody, float bias, float time, float dt)
        {
            int live = 0, bodies = 0;
            foreach (var p in packList) if (p.N > 0) { live++; bodies += p.N; }
            EnsurePackArrays(live, bodies);
            var mk = MkPrepare.Auto();
            int k = 0, b0 = 0;
            foreach (var p in packList)
            {
                if (p.N == 0) continue;
                var j = new PackJob { Base = b0 };
                PreparePack(world, grid, p, ref j, eye, camX, pixK, orthoPx, zoomBody, bias, time, dt);
                packJobs[k++] = j;
                b0 += p.N;
            }
            mk.Dispose();
            Packs = live; Bodies = bodies;
            if (live == 0) return;
            float4 Pl(int i) => new float4(planes[i].normal.x, planes[i].normal.y, planes[i].normal.z, planes[i].distance);
            var job = new BodyJob { Packs = packJobs, Out = packOut, Code = packCodes, Time = time, Dt = dt, P0 = Pl(0), P1 = Pl(1), P2 = Pl(2), P3 = Pl(3), P4 = Pl(4), P5 = Pl(5) };
            var h = job.Schedule(live, 4);
            var gather = new GatherJob { Packs = packJobs, Out = packOut, Code = packCodes, Sorted = packSorted, Counts = packCounts, Bounds = packBounds, PackCount = live };
            packHandle = gather.Schedule(h);
            packPending = true;
            JobHandle.ScheduleBatchedJobs();
        }

        JobHandle packHandle;
        bool packPending;

        /// <summary>Wait for the body job (scheduled by RunPacks; the climbers and corpses run meanwhile) and upload the buckets.</summary>
        void FinishPacks()
        {
            if (!packPending) return;
            packPending = false;
            using var mkJobs = MkJobs.Auto();
            packHandle.Complete();
            for (int b = 0; b < PackBuckets; b++)
            {
                int count = packCounts[b];
                var batch = packBatches[b];
                if (count == 0 || batch == null) continue;
                batch.UploadRange(packSorted, packCounts[PackBuckets + b], count, packBounds[b], packBounds[PackBuckets + b]);
                BodyLods[b % 4] += count;
                BodiesDrawn += count;
            }
        }

        // ------------------------------------------------------------------ climbers

        int FreeClimber()
        {
            for (int i = 0; i < climbers.Length; i++)
                if (!climbers[i].Live) { if (i >= climberHigh) climberHigh = i + 1; return i; }
            return -1;
        }

        void UpdateClimbers(WorldModel world, HexGrid grid, Vector3 eye, float camX, float pixK, float orthoPx, float zoomBody, float bias, float time)
        {
            ClimbersLive = 0;
            int high = 0;
            for (int i = 0; i < climberHigh; i++)
            {
                ref var c = ref climbers[i];
                if (!c.Live) continue;
                float t = (time - c.At) / c.Dur;
                float scale = c.Scale * zoomBody;
                float x, z, y, pitch, yaw = c.Yaw, moving;
                float gA = world.GroundHeight(c.Ax, c.Az);
                if (t >= 1f)
                {
                    // landed: join the pack on the far side (or the nearest of its kind there)
                    c.Live = false;
                    Pack dst = null;
                    if (c.Dest != 0) packs.TryGetValue(c.Dest, out dst);
                    dst ??= NearestPackOfKind(grid, (CreatureKind)c.Kind, c.Bx, c.Bz, 2.5f);
                    if (dst != null && dst.N < PackMax)
                    {
                        if (c.Dest != 0 && dst.Id == c.Dest) dst.Incoming--;
                        else { dst.Debt++; dst.DebtUntil = time + 1.5f; }
                        AddBody(dst, grid.DxWrap(dst.X, c.Bx), c.Bz - dst.Z, 0f, time - 1f, -1000f);
                        dst.B[dst.N - 1].Yaw = yaw;
                    }
                    continue;
                }
                high = i + 1;
                ClimbersLive++;
                if (t < 0f)
                {
                    // waiting its turn at the foot of the pile
                    x = c.Ax; z = c.Az; y = gA + c.Ay; pitch = .3f; moving = 1.3f;
                }
                else if (t < .45f)
                {
                    // haul up the pile to the wall top
                    float k = t / .45f, s = k * k * (3f - 2f * k);
                    x = Mathf.Lerp(c.Ax, c.Wx + c.Nx * .02f, s); z = Mathf.Lerp(c.Az, c.Wz + c.Nz * .02f, s);
                    y = Mathf.Lerp(gA + c.Ay, world.GroundHeight(c.Wx, c.Wz) + c.Top, s);
                    pitch = 1.1f; moving = 1f + pitch;
                }
                else if (t < .62f)
                {
                    // over the top
                    float k = (t - .45f) / .17f;
                    x = c.Wx + c.Nx * (.02f - .1f * k); z = c.Wz + c.Nz * (.02f - .1f * k);
                    y = world.GroundHeight(c.Wx, c.Wz) + c.Top + .03f * Mathf.Sin(k * Mathf.PI);
                    pitch = Mathf.Lerp(.6f, -.7f, k); moving = pitch > .02f ? 1f + pitch : 1f;
                }
                else
                {
                    // drop to the landing point
                    float k = (t - .62f) / .38f;
                    float sx = c.Wx - c.Nx * .08f, sz = c.Wz - c.Nz * .08f;
                    x = Mathf.Lerp(sx, c.Bx, k); z = Mathf.Lerp(sz, c.Bz, k);
                    float top = world.GroundHeight(c.Wx, c.Wz) + c.Top, ground = world.GroundHeight(x, z);
                    y = Mathf.Max(ground, Mathf.Lerp(top, ground, k * k));
                    pitch = 0f; moving = 1f;
                    yaw = MapSpace.MapYaw(c.Bx - sx, c.Bz - sz);
                }
                float cx = grid.NearX(x, camX);
                var centre = new Vector3(cx, y + scale * .45f, -z);
                float reach = scale * Reach[c.Kind];
                if (!SphereVisible(centre, reach)) continue;
                float dist = Mathf.Max(.01f, Vector3.Distance(centre, eye));
                float px = orthoPx > 0 ? scale * orthoPx : scale * pixK / dist;
                int lod = px > PackLod0Pixels * bias ? 0 : px > PackLod1Pixels * bias ? 1 : px > PackLod2Pixels * bias ? 2 : 3;
                var rec = new HordeInstance
                {
                    PosYaw = new float4(MapSpace.W(cx, y, z), MapSpace.Yaw(yaw)),
                    Motion = new float4(scale, (time * 9f + c.Seed) % 6.2832f, moving, (c.Seed * .6180339f) % 1f * 10f),
                    Events = new float4(-1000f, -1000f, 0, 1),
                    Extra = new float4(0, -1000f, 0, -1000f),
                };
                if (lod == 3) farBatches[c.Kind]?.Add(rec, centre, reach);
                else batches[c.Kind * HordeMeshes.Lods + lod].Add(rec, centre, reach);
                BodyLods[lod]++;
                BodiesDrawn++;
            }
            climberHigh = high;
        }

        Pack NearestPackOfKind(HexGrid grid, CreatureKind kind, float x, float z, float within)
        {
            Pack best = null; float bd = within * within;
            foreach (var p in packList)
            {
                if (p.Kind != kind || p.N >= PackMax) continue;
                float dx = grid.DxWrap(x, p.X), dz = p.Z - z, d = dx * dx + dz * dz;
                if (d < bd) { bd = d; best = p; }
            }
            return best;
        }

        // ------------------------------------------------------------------ corpses

        /// <summary>Corpse cap (bodies lying and splats), from the effects quality.</summary>
        static int CorpseCap => Mathf.Clamp(Mathf.RoundToInt(1600f * SE.Runtime.App.GameSettings.EffectsQuality), 300, 2048);
        /// <summary>Of those, how many of the newest still draw a body (the rest are splats only).</summary>
        static int CorpseBodyCap => Mathf.Clamp(Mathf.RoundToInt(700f * SE.Runtime.App.GameSettings.EffectsQuality), 150, 1200);

        void AddCorpse(float x, float z, float yaw, int kind, float scale, int seed, float elite, float time)
        {
            int cap = Mathf.Min(CorpseCap, corpses.Length);
            ref var c = ref corpses[corpseHead];
            corpseHead = (corpseHead + 1) % cap;
            corpseCount = Mathf.Min(corpseCount + 1, cap);
            c.X = x; c.Z = z; c.Yaw = yaw; c.Kind = kind; c.Scale = scale; c.Seed = seed; c.At = time; c.Elite = elite;
            c.Y = currentWorld != null ? currentWorld.GroundHeight(x, z) : 0f;
            c.Tilt = quaternion.identity;
            if (currentWorld != null)
            {
                float hx = currentWorld.GroundHeight(x + .25f, z) - currentWorld.GroundHeight(x - .25f, z), hz = currentWorld.GroundHeight(x, z + .25f) - currentWorld.GroundHeight(x, z - .25f);
                var n = MapSpace.W(math.normalize(new float3(-hx / .5f, 1f, -hz / .5f)));
                c.Tilt = Quaternion.FromToRotation(Vector3.up, new Vector3(n.x, n.y, n.z)) * Quaternion.Euler(0, Hash01(seed, 15) * 360f, 0);
            }
        }

        WorldModel currentWorld;

        void EmitCorpses(WorldModel world, HexGrid grid, Vector3 eye, float camX, float pixK, float orthoPx, float bias, float time)
        {
            int cap = Mathf.Min(CorpseCap, corpses.Length), bodyCap = CorpseBodyCap;
            if (corpseCount > cap) corpseCount = cap;
            if (corpseHead >= cap) corpseHead = 0;
            int bodies = 0;
            // newest first, so the body cap keeps the freshest dead
            for (int k = 0; k < corpseCount; k++)
            {
                int i = ((corpseHead - 1 - k) % cap + cap) % cap;
                ref var c = ref corpses[i];
                float age = time - c.At;
                if (age > SplatSeconds || age < 0f) continue;
                float cx = grid.NearX(c.X, camX);
                var centre = new Vector3(cx, c.Y, -c.Z);
                if (!SphereVisible(centre, c.Scale * 2.5f)) continue;
                // the ichor splat: spreads in the first second, fades over the last five
                if (splats != null)
                {
                    float spread = Mathf.Clamp01(age / .9f);
                    float a = Mathf.Clamp01((SplatSeconds - age) / 5f) * (.55f + .3f * Hash01(c.Seed, 16));
                    float s = c.Scale * (1.4f + 1.4f * Hash01(c.Seed, 17)) * (.45f + .55f * spread) * (c.Kind == (int)CreatureKind.Mauler ? 1.6f : 1f);
                    splats.Add(InstanceData.TRS(MapSpace.W(cx, c.Y + .008f, c.Z), c.Tilt, new float3(s, 1, s * (.7f + .5f * Hash01(c.Seed, 18))), new float4(1, 1, 1, a)));
                    SplatsDrawn++;
                }
                // the body: topples (SE/HordeLit death pose), lies, then sinks into the ground
                if (age > CorpseLie + CorpseSink || bodies >= bodyCap) continue;
                bodies++;
                float dist = Mathf.Max(.01f, Vector3.Distance(centre, eye));
                float px = orthoPx > 0 ? c.Scale * orthoPx : c.Scale * pixK / dist;
                int lod = px > PackLod0Pixels * bias ? 0 : px > PackLod1Pixels * bias ? 1 : px > PackLod2Pixels * bias ? 2 : 3;
                if (lod == 3 && age > 1f) continue;            // far off the dead are just splats
                var rec = new HordeInstance
                {
                    PosYaw = new float4(MapSpace.W(cx, c.Y, c.Z), MapSpace.Yaw(c.Yaw)),
                    Motion = new float4(c.Scale, 0, 0, (c.Seed * .6180339f) % 1f * 10f),
                    Events = new float4(-1000f, -1000f, c.Elite, .2f),
                    Extra = new float4(-(c.At + 1f), -1000f, 0, -1000f),
                };
                var bc = new float3(cx, c.Y + c.Scale * .3f, -c.Z);
                if (lod == 3) farBatches[c.Kind]?.Add(rec, bc, c.Scale * 1.2f);
                else batches[c.Kind * HordeMeshes.Lods + lod].Add(rec, bc, c.Scale * 1.2f);
                CorpsesDrawn++;
            }
        }

        // ------------------------------------------------------------------ specials

        /// <summary>A pulsing ground ring under a special so it reads out of the crowd (Leaper amber, Bloater acid, Screamer violet, Colossus red).</summary>
        /// <summary>One creature from outside the snapshot (HordeBench's staged specials; call from ExtraPacks): full detail, with its halo.</summary>
        public void ExtraCreature(WorldModel world, CreatureKind kind, float x, float z, float yaw, float speed, float time, int id)
        {
            int k = (int)kind;
            if (k < 0 || k >= Size.Length || kind == CreatureKind.None) return;
            float scale = Size[k] * Mathf.Clamp(Mathf.Sqrt(Mathf.Max(1f, camDistNow / 34f)), 1f, 1.7f);
            var feet = MapSpace.W(x, world.GroundHeight(x, z), z);
            float phase = (time * speed / (scale * .45f) * 6.2832f + id) % 6.2832f;
            var rec = new HordeInstance
            {
                PosYaw = new float4(feet, MapSpace.Yaw(yaw)),
                Motion = new float4(scale, phase, Mathf.Clamp01(speed / .3f), (id * .6180339f) % 1f * 10f),
                Events = new float4(-1000f, -1000f, 0f, 1f),
                Extra = new float4(0f, -1000f, 0f, -1000f),
            };
            batches[k * HordeMeshes.Lods].Add(rec, new Vector3(feet.x, feet.y + scale * .45f, feet.z), scale * Reach[k]);
            Drawn++;
            if (IsSpecial(kind)) Halo(kind, feet, scale, time, id);
        }

        void Halo(CreatureKind kind, float3 feet, float scale, float time, int id)
        {
            if (halos == null) return;
            var col = kind == CreatureKind.Leaper ? new float4(1f, .62f, .18f, 0) : kind == CreatureKind.Bloater ? new float4(.75f, 1f, .2f, 0)
                : kind == CreatureKind.Screamer ? new float4(.85f, .35f, 1f, 0) : new float4(1f, .22f, .16f, 0);
            float pulse = .5f + .5f * Mathf.Sin(time * 3.2f + id);
            col.w = .55f + .3f * pulse;
            float s = scale * (kind == CreatureKind.Colossus ? 2.6f : 3.4f) * (1f + .06f * pulse);
            halos.Add(InstanceData.TRS(feet + new float3(0, .015f, 0), time * .4f + id, new float3(s, 1, s), col));
        }

        void DrawPacks()
        {
            masses?.Draw();
            splats?.Draw();
            halos?.Draw();
            foreach (var b in farBatches) b?.Draw();
            foreach (var b in packBatches) b?.Draw();
        }

        void ClearPacks()
        {
            packHandle.Complete(); packPending = false;
            foreach (var p in packList) { p.N = 0; packPool.Push(p); }
            packs.Clear(); packList.Clear(); splitFrom.Clear(); mergeInto.Clear();
            corpseHead = corpseCount = 0; climberHigh = 0;
            for (int i = 0; i < climbers.Length; i++) climbers[i].Live = false;
            masses?.Clear(); splats?.Clear(); halos?.Clear();
        }

        void DisposePacks()
        {
            packHandle.Complete(); packPending = false;
            foreach (var b in farBatches) b?.Dispose();
            foreach (var b in packBatches) b?.Dispose();
            DisposePackArrays();
            foreach (var p in packList) if (p.Pin.IsAllocated) p.Pin.Free();
            foreach (var p in packPool) if (p.Pin.IsAllocated) p.Pin.Free();
            masses?.Dispose(); splats?.Dispose(); halos?.Dispose();
            foreach (var m in new[] { splatMaterial, massMaterial, haloMaterial }) if (m != null) UnityEngine.Object.Destroy(m);
            foreach (var t in new[] { splatTexture, massTexture, haloTexture }) if (t != null) UnityEngine.Object.Destroy(t);
        }

        /// <summary>Adaptive detail: frame time over budget raises the bias (cheaper levels sooner); room to spare lowers it.</summary>
        public static void AdaptDetail(float frameMs, float budgetMs, float dt)
        {
            if (!AdaptiveDetail) { LodBias = 1f; return; }
            if (frameMs > budgetMs * 1.08f) LodBias = Mathf.Min(3f, LodBias + dt * .8f);
            else if (frameMs < budgetMs * .85f) LodBias = Mathf.Max(1f, LodBias - dt * .3f);
        }

        // ------------------------------------------------------------------ textures (procedural, original)

        /// <summary>A dark ichor splat: a wet core, droplets flung outward, ragged edges.</summary>
        static Texture2D SplatTexture()
        {
            const int S = 128;
            var t = new Texture2D(S, S, TextureFormat.RGBA32, true) { name = "SE blight splat", wrapMode = TextureWrapMode.Clamp };
            var px = new Color32[S * S];
            var rnd = new System.Random(41);
            var drops = new Vector3[14];
            for (int i = 0; i < drops.Length; i++)
            {
                float a = (float)rnd.NextDouble() * 6.283f, d = .45f + (float)rnd.NextDouble() * .45f;
                drops[i] = new Vector3(Mathf.Cos(a) * d, Mathf.Sin(a) * d, .03f + (float)rnd.NextDouble() * .06f);
            }
            for (int y = 0; y < S; y++) for (int x = 0; x < S; x++)
            {
                float u = (x + .5f) / S * 2f - 1f, v = (y + .5f) / S * 2f - 1f, r = Mathf.Sqrt(u * u + v * v);
                float ang = Mathf.Atan2(v, u);
                float n = Mathf.PerlinNoise(x * .09f, y * .09f);
                float edge = .42f + .16f * Mathf.Sin(ang * 5f + 1.3f) * .5f + .12f * Mathf.Sin(ang * 11f) * .5f + (n - .5f) * .2f;
                float core = Mathf.Clamp01((edge - r) * 14f);
                float drop = 0f;
                foreach (var d in drops) { float dx = u - d.x, dy = v - d.y; drop = Mathf.Max(drop, Mathf.Clamp01((d.z - Mathf.Sqrt(dx * dx + dy * dy)) * 60f)); }
                float a = Mathf.Max(core, drop);
                var c = Color.Lerp(new Color(.07f, .08f, .03f), new Color(.24f, .3f, .06f), Mathf.Clamp01(n * 1.2f - r * .4f));
                c = Color.Lerp(c, new Color(.2f, .05f, .05f), Mathf.Clamp01(Mathf.PerlinNoise(x * .05f + 7, y * .05f + 3) - .55f) * 1.6f);
                c.a = a * (.75f + .25f * n);
                px[y * S + x] = c;
            }
            t.SetPixels32(px); t.Apply(true);
            return t;
        }

        /// <summary>The crowd's mass from far out: dark matted speckle (bodies, churned ground) fading out at the rim.</summary>
        static Texture2D MassTexture()
        {
            const int S = 128;
            var t = new Texture2D(S, S, TextureFormat.RGBA32, true) { name = "SE blight mass", wrapMode = TextureWrapMode.Clamp };
            var px = new Color32[S * S];
            for (int y = 0; y < S; y++) for (int x = 0; x < S; x++)
            {
                float u = (x + .5f) / S * 2f - 1f, v = (y + .5f) / S * 2f - 1f, r = Mathf.Sqrt(u * u + v * v);
                float speck = Mathf.PerlinNoise(x * .35f, y * .35f), blot = Mathf.PerlinNoise(x * .07f + 11, y * .07f + 5);
                float fall = Mathf.Clamp01((1f - r) * 2.2f) * (.55f + .45f * blot);
                var c = Color.Lerp(new Color(.05f, .05f, .04f), new Color(.2f, .2f, .12f), speck);
                c = Color.Lerp(c, new Color(.25f, .3f, .08f), Mathf.Clamp01(speck - .7f) * 2.5f);
                c.a = fall * (.6f + .4f * speck);
                px[y * S + x] = c;
            }
            t.SetPixels32(px); t.Apply(true);
            return t;
        }

        /// <summary>A soft ring (tinted per special by the instance colour).</summary>
        static Texture2D HaloTexture()
        {
            const int S = 128;
            var t = new Texture2D(S, S, TextureFormat.RGBA32, true) { name = "SE blight halo", wrapMode = TextureWrapMode.Clamp };
            var px = new Color32[S * S];
            for (int y = 0; y < S; y++) for (int x = 0; x < S; x++)
            {
                float u = (x + .5f) / S * 2f - 1f, v = (y + .5f) / S * 2f - 1f, r = Mathf.Sqrt(u * u + v * v);
                float ring = Mathf.Exp(-Mathf.Pow((r - .78f) / .09f, 2f));
                float inner = Mathf.Clamp01(1f - r) * .22f;
                float ticks = Mathf.Clamp01(Mathf.Cos(Mathf.Atan2(v, u) * 6f) * 4f - 3f) * Mathf.Exp(-Mathf.Pow((r - .9f) / .05f, 2f));
                px[y * S + x] = new Color(1, 1, 1, Mathf.Clamp01(ring + inner + ticks));
            }
            t.SetPixels32(px); t.Apply(true);
            return t;
        }
    }
}
