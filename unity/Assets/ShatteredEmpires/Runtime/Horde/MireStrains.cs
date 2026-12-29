using System;
using SE.Core.Units;
using SE.Core.World;
using SE.Runtime.Rendering;
using Unity.Mathematics;
using UnityEngine;
using UnityEngine.Rendering;

namespace SE.Runtime.Horde
{
    /// <summary>
    /// The Mire's strains (fb/mire, 2026-12-28; server mireStrains.js): the Brute (blight_brute, a hulking tar ape that
    /// rears and smashes walls) and the Spitter (blight_spitter, a lean long-legged thing with a glowing sac that lobs
    /// burning tar), drawn from the unit store. Each is a Blender model with its own vertex animation (tools/blender/
    /// build_mire_strains.py: MireBrute0/1, MireSpitter0/1 and their VATs), two levels of detail, one instanced draw per
    /// kind and level (SE/MireCreature, HordeBatch). The clips: 0 run, 1 wade (in the slick), 2 attack (timed to the
    /// server's windup), 3 rise (born), 4 slump (dead), 5 roar (idle). They stand on the heap where there is one.
    /// fb/mire2: three more kinds (build_mire_strains2.py): the Bulwark (blight_bulwark, a broad plated mound that wards
    /// the mass round it), the Delver (blight_delver, a segmented burrower that tunnels behind the wall and erupts) and
    /// the Swarm (blight_swarm, a knot of winged things flying low over walls; drawn at <see cref="SwarmAlt"/>).
    ///
    /// Readable from the command view: a strain never draws smaller than <see cref="MinPixels"/> on screen (up to
    /// <see cref="MaxGrow"/>x its size) and its ember glow and the Spitter's sac stay bright, so a few big shapes read
    /// among the swarm. At most <see cref="Max"/> strains; no per-frame allocation.
    /// </summary>
    public sealed class MireStrains : IDisposable
    {
        public const int Max = 220, Brute = 0, Spitter = 1, Bulwark = 2, Delver = 3, Swarm = 4, Kinds = 5;
        const float M = 1f / 25f;
        public static float BruteScale = 2.9f, SpitterScale = 1.7f, MinPixels = 32f, MaxGrow = 6f, SwarmAlt = .3f;
        /// <summary>fb/tidemass (2026-12-29; "special units are hard to distinguish"): each strain's own accent (its eyes, seams
        /// and outline rim, and its NEW STRAIN banner): Brute white-hot amber, Spitter acid green, Bulwark cold blue, Delver
        /// violet, Swarm cyan, against the mass's dull orange ember. a = strength.</summary>
        public static readonly Color[] Accent =
        {
            new Color(1f, .78f, .25f, 1f), new Color(.45f, 1f, .12f, 1f), new Color(.3f, .62f, 1f, 1f), new Color(.78f, .32f, 1f, 1f), new Color(.15f, 1f, .9f, 1f),
        };
        static readonly int StrainId = Shader.PropertyToID("_Strain");
        readonly HordeBatch[] rings = new HordeBatch[Kinds];
        readonly Material[] ringMats = new Material[Kinds];
        Mesh ringMesh;
        MireFlock flock;
        /// <summary>Whether the Swarm flies as a flock of birds (MireFlock) this frame.</summary>
        bool Flocking => flock != null && flock.Ok && !PerfFlags.OffTideFlock;

        void AddRing(int kind, float3 feet, float groundY, float radius, float strength, float seed)
        {
            if (rings[kind] == null || PerfFlags.OffStrainRing) return;
            var c = new float3(feet.x, groundY, feet.z);
            rings[kind].Add(new HordeInstance { PosYaw = new float4(c, 0f), Motion = new float4(radius, 0f, 0f, seed), Events = new float4(0f, strength, 0f, 0f) }, c, radius);
        }
        /// <summary>Model scale per kind (server STRAIN_KINDS order).</summary>
        static readonly float[] Scales = { 2.9f, 2.3f, 3.2f, 2.2f, 1.9f };   // fb/tidemass: the Spitter and the Swarm a size up, to read in the mass
        static readonly string[] TypeNames = { "blight_brute", "blight_spitter", "blight_bulwark", "blight_delver", "blight_swarm" };
        static readonly string[] ModelNames = { "MireBrute", "MireSpitter", "MireBulwark", "MireDelver", "MireSwarm" };
        /// <summary>The server's windups (mireStrains.js STRAINS): the attack clip lands on the strike.</summary>
        static readonly float[] Windup = { .9f, 1.1f, 1f, .8f, .5f };
        public int Drawn;

        struct Body
        {
            public int Id, Kind;
            public float X, Z, Yaw, Speed, Phase, Clip, Rate, AttackAt, BornAt, DeadAt, Seen, Seed, Hp;
        }
        readonly Body[] bodies = new Body[Max];
        int count;

        static readonly int VatId = Shader.PropertyToID("_MireVat"), VatInfoId = Shader.PropertyToID("_MireVatInfo"), ClipsId = Shader.PropertyToID("_MireClips");
        static readonly int ImpostorId = Shader.PropertyToID("_Impostor");
        readonly HordeBatch[] batches = new HordeBatch[Kinds * 2];        // kind * 2 + lod
        readonly Material[] materials = new Material[Kinds * 2];
        readonly Texture2D[] vats = new Texture2D[Kinds * 2];
        readonly float[] clipLen = new float[Kinds * 6];              // seconds per clip at rate 1, per kind
        readonly int[] typeOf = { -1, -1, -1, -1, -1 };
        readonly Plane[] planes = new Plane[6];
        bool ok;
        UnitTypes typesFor;

        public MireStrains()
        {
            var shader = Resources.Load<Shader>("Shaders/MireCreature");
            if (shader == null) { Debug.LogError("Shattered Empires: missing shader Shaders/MireCreature; the Mire's strains will not draw"); return; }
            string[] names = ModelNames;
            for (int k = 0; k < Kinds; k++)
            {
                Mesh m0 = ModelLibrary.Get(names[k] + "0"), m1 = ModelLibrary.Get(names[k] + "1");
                if (m0 == null && m1 == null) { Debug.LogWarning("Shattered Empires: " + names[k] + " models missing (tools/blender/build_mire_strains.py)"); continue; }
                if (m0 == null) m0 = m1;
                if (m1 == null) m1 = m0;
                for (int l = 0; l < 2; l++)
                {
                    var mat = new Material(shader) { name = names[k] + " lod" + l, enableInstancing = false };
                    mat.SetFloat(ImpostorId, 0f);
                    mat.SetColor(StrainId, Accent[k]);
                    var mesh = l == 0 ? m0 : m1;
                    vats[k * 2 + l] = LoadVat(names[k] + "Vat" + l, mesh.vertexCount, mat, l == 0 ? clipLen : null, k * 6);
                    materials[k * 2 + l] = mat;
                    batches[k * 2 + l] = new HordeBatch(mesh, mat, 32, k == Swarm && l == 1 ? ShadowCastingMode.Off : ShadowCastingMode.On);
                }
            }
            for (int k = 0; k < Kinds; k++) ok |= batches[k * 2] != null;
            // fb/tidemass: a ground ring of each strain's colour, and the Swarm as a flock of birds
            var ringShader = Resources.Load<Shader>("Shaders/MireStrainRing");
            if (ringShader != null && ringShader.isSupported)
            {
                ringMesh = new Mesh { name = "MireStrainRing" };
                ringMesh.SetVertices(new Vector3[] { new(-1, 0, -1), new(1, 0, -1), new(1, 0, 1), new(-1, 0, -1), new(1, 0, 1), new(-1, 0, 1) });
                ringMesh.SetIndices(new[] { 0, 1, 2, 3, 4, 5 }, MeshTopology.Triangles, 0);
                for (int k = 0; k < Kinds; k++)
                {
                    rings[k] = new HordeBatch(ringMesh, ringMats[k] = new Material(ringShader) { name = "MireStrainRing " + k }, 32, ShadowCastingMode.Off);
                    ringMats[k].SetColor(StrainId, Accent[k]);
                }
            }
            flock = new MireFlock();
        }

        /// <summary>Same layout as MireBodies' VATs ('MVT1'); the clip lengths (seconds at rate 1) go into `lens` from `at`.</summary>
        static Texture2D LoadVat(string name, int vertexCount, Material mat, float[] lens, int at)
        {
            var clips = new Vector4[6];
            mat.SetVector(VatInfoId, Vector4.zero);
            mat.SetVectorArray(ClipsId, clips);
            var asset = Resources.Load<TextAsset>("Models/" + name);
            if (asset == null) { Debug.LogWarning("Shattered Empires: " + name + " missing; the strain will not animate"); return null; }
            Texture2D tex = null;
            try
            {
                var b = asset.bytes;
                if (b.Length < 16 || b[0] != 'M' || b[1] != 'V' || b[2] != 'T' || b[3] != '1') throw new FormatException("not a VAT");
                int verts = BitConverter.ToInt32(b, 4), frames = BitConverter.ToInt32(b, 8), n = BitConverter.ToInt32(b, 12);
                int header = 16 + n * 16;
                if (verts != vertexCount) throw new FormatException("vertex count " + verts + " != mesh " + vertexCount);
                if (verts <= 0 || frames <= 0 || verts > 16384 || b.Length != header + verts * frames * 2 * 8) throw new FormatException("size mismatch");
                for (int c = 0; c < n && c < clips.Length; c++)
                {
                    int o = 16 + c * 16;
                    clips[c] = new Vector4(BitConverter.ToUInt32(b, o), BitConverter.ToUInt32(b, o + 4), BitConverter.ToSingle(b, o + 8), BitConverter.ToUInt32(b, o + 12));
                    if (lens != null) lens[at + c] = clips[c].z > 0 ? clips[c].y / clips[c].z : 1f;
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

        void Types(UnitTypes types)
        {
            if (ReferenceEquals(types, typesFor)) return;
            typesFor = types;
            for (int k = 0; k < Kinds; k++) typeOf[k] = types != null ? types.IndexOf(TypeNames[k]) : -1;
        }

        /// <summary>Whether a unit type index is a strain (HordeRenderer leaves them to this).</summary>
        public static bool Is(UnitTypes types, int index)
        {
            if (types == null || index < 0) return false;
            string n = types.Name(index);
            return Array.IndexOf(TypeNames, n) >= 0;
        }

        int Find(int id)
        {
            for (int i = 0; i < count; i++) if (bodies[i].Id == id) return i;
            return -1;
        }

        /// <summary>
        /// fb/tidemass (2026-12-29; the user: "I also haven't seen the new enemies"): when each kind was first seen this match
        /// (-1: not yet). For <see cref="IntroTime"/> seconds after, that kind draws brighter and larger on screen, and the
        /// bootstrap takes the sighting (<see cref="TakeSighting"/>) for a banner and a minimap ping.
        /// </summary>
        public readonly float[] FirstSeen = { -1f, -1f, -1f, -1f, -1f };
        public const float IntroTime = 20f;
        int sightings;   // bit per kind: seen, not yet taken
        readonly float[] sightX = new float[Kinds], sightZ = new float[Kinds];

        /// <summary>A kind seen for the first time this match (and where), once; false when none is waiting.</summary>
        public bool TakeSighting(out int kind, out float x, out float z)
        {
            kind = -1; x = z = 0f;
            for (int k = 0; k < Kinds; k++)
                if ((sightings & (1 << k)) != 0) { sightings &= ~(1 << k); kind = k; x = sightX[k]; z = sightZ[k]; return true; }
            return false;
        }

        /// <summary>fb/tidemass: the walking strains as discs the crowd of creatures parts round (MireCrowd; the Swarm flies over).</summary>
        public void AddDiscs(MireCrowdBase crowd)
        {
            for (int i = 0; i < count; i++)
            {
                var b = bodies[i];
                if (b.DeadAt >= 0f || b.Kind == Swarm) continue;
                crowd.AddDisc(b.X, b.Z, b.Kind == Bulwark ? .11f : b.Kind == Brute ? .09f : b.Kind == Delver ? .07f : .05f, 1f);
            }
        }

        int Make(int id, int kind, float x, float z, float yaw, float time)
        {
            if (count >= Max) return -1;
            if (FirstSeen[kind] < 0f) { FirstSeen[kind] = time; sightings |= 1 << kind; sightX[kind] = x; sightZ[kind] = z; }
            bodies[count] = new Body
            {
                Id = id, Kind = kind, X = x, Z = z, Yaw = yaw, AttackAt = -1000f, BornAt = -1000f, DeadAt = -1f, Seen = time,
                Seed = (id * .6180339f) % 1f * 10f, Clip = 0, Rate = 1f,
            };
            return count++;
        }

        /// <summary>A 'strain' born event: it rises out of the slick.</summary>
        public void NoteBorn(int id, int kind, float x, float z, float time)
        {
            int i = Find(id);
            if (i < 0) i = Make(id, Mathf.Clamp(kind, 0, Kinds - 1), x, z, 0f, time);
            if (i >= 0) bodies[i].BornAt = time;
        }

        /// <summary>A 'windup' of a strain: the attack clip, timed so the blow lands on the server's strike.</summary>
        public void NoteWindup(int id, float time)
        {
            int i = Find(id);
            if (i >= 0 && bodies[i].DeadAt < 0) bodies[i].AttackAt = time;
        }

        /// <summary>A 'strain' die event: it slumps into the tar where it fell (kept after the unit leaves the snapshot).</summary>
        public void NoteDeath(int id, int kind, float x, float z, float time)
        {
            int i = Find(id);
            if (i < 0) i = Make(id, Mathf.Clamp(kind, 0, Kinds - 1), x, z, 0f, time);
            if (i >= 0 && bodies[i].DeadAt < 0) bodies[i].DeadAt = time;
        }

        /// <summary>A living strain of a kind (the one that attacked last first), map x / z: the captures frame it.</summary>
        public bool TryFirst(int kind, out float x, out float z)
        {
            x = z = 0; int best = -1;
            for (int i = 0; i < count; i++)
                if (bodies[i].Kind == kind && bodies[i].DeadAt < 0 && (best < 0 || bodies[i].AttackAt > bodies[best].AttackAt)) best = i;
            if (best < 0) return false;
            x = bodies[best].X; z = bodies[best].Z;
            return true;
        }

        /// <summary>Whether this unit id is a strain being drawn.</summary>
        public bool Has(int id) => Find(id) >= 0;

        /// <summary>A strain's mouth (the Spitter's) or fists (the Brute's) for effects, in map space (EventPoint's); false when not drawn.</summary>
        public bool TryMouth(WorldModel world, int id, float time, MireBodies heap, out float3 p)
        {
            p = default;
            int i = Find(id);
            if (i < 0 || world == null || !world.Ready) return false;
            ref var b = ref bodies[i];
            float top = heap != null ? heap.HeapTop(b.X, b.Z, time) : 0f;
            float h = Scales[b.Kind] * M * (b.Kind == Brute ? 1.3f : b.Kind == Bulwark ? .6f : b.Kind == Delver ? .4f : 1.05f);
            float lift = b.Kind == Swarm ? SwarmAlt - h * .5f : top * Sink(b.Kind);
            p = new float3(b.X + Mathf.Sin(b.Yaw) * h * .3f, world.GroundHeight(b.X, b.Z) + lift + h, b.Z + Mathf.Cos(b.Yaw) * h * .3f);
            return true;
        }

        static float Sink(int kind) => kind == Brute || kind == Bulwark ? .55f : kind == Delver ? .4f : .8f;   // how far up the heap a strain stands (the Brute wades in it)

        public void Clear() { count = 0; sightings = 0; for (int k = 0; k < Kinds; k++) FirstSeen[k] = -1f; for (int l = 0; l < Kinds * 2; l++) batches[l]?.Clear(); for (int k = 0; k < Kinds; k++) rings[k]?.Clear(); flock?.Clear(); }

        public void Update(UnitStore store, WorldModel world, MireBodies heap, Camera cam, float camX, float time, float dt)
        {
            Drawn = 0;
            for (int l = 0; l < Kinds * 2; l++) batches[l]?.Clear();
            for (int k = 0; k < Kinds; k++) rings[k]?.Clear();
            if (!ok || store == null || world == null || !world.Ready || cam == null) return;
            Types(store.Types);
            // ---- the store: positions, speeds, headings of the living
            bool any = false;
            for (int k = 0; k < Kinds; k++) any |= typeOf[k] >= 0;
            if (any)
            {
                for (int s = 0; s < store.SlotCount; s++)
                {
                    ref var u = ref store.Records[s];
                    if (!u.InUse) continue;
                    int kind = -1;
                    for (int k = 0; k < Kinds; k++) if (u.TypeIndex == typeOf[k]) { kind = k; break; }
                    if (kind < 0) continue;
                    store.Position(s, out float sx, out float sz);
                    float yaw = store.Facing(s);
                    int i = Find(u.Id);
                    if (i < 0) { i = Make(u.Id, kind, sx, sz, yaw, time); if (i < 0) continue; }
                    ref var b = ref bodies[i];
                    if (b.DeadAt >= 0) continue;
                    float mdx = world.Grid.DxWrap(b.X, sx), mdz = sz - b.Z, moved = Mathf.Sqrt(mdx * mdx + mdz * mdz);
                    if (moved > 3f) moved = 0f;   // a jump (respawn, wrap): no gait spike
                    b.Speed = Mathf.Lerp(b.Speed, dt > 0 ? Mathf.Min(3f, moved / dt) : 0f, 1f - Mathf.Exp(-dt * 3f));
                    b.X = sx; b.Z = sz;
                    float turn = Mathf.DeltaAngle(b.Yaw * Mathf.Rad2Deg, yaw * Mathf.Rad2Deg) * Mathf.Deg2Rad;
                    b.Yaw += turn * (1f - Mathf.Exp(-dt * (kind == Brute || kind == Bulwark ? 3.5f : kind == Swarm ? 8f : 6f)));
                    b.Seen = time;
                    b.Hp = u.Hp;
                }
            }
            // ---- forget the unseen (out of sight a quarter second, never a death event) and the long dead
            int keep = 0;
            for (int i = 0; i < count; i++)
            {
                var b = bodies[i];
                if (b.DeadAt >= 0 ? time - b.DeadAt > 6f : time - b.Seen > .3f) continue;
                bodies[keep++] = b;
            }
            count = keep;
            if (count == 0) { if (Flocking) flock.Step(cam, time, dt); for (int k = 0; k < Kinds; k++) rings[k]?.Upload(); return; }

            GeometryUtility.CalculateFrustumPlanes(cam, planes);
            Vector3 eye = cam.transform.position;
            float pixK = cam.orthographic ? 0f : cam.pixelHeight / (2f * Mathf.Tan(cam.fieldOfView * .5f * Mathf.Deg2Rad));
            float orthoPx = cam.orthographic ? cam.pixelHeight / (2f * Mathf.Max(.01f, cam.orthographicSize)) : 0f;
            float pxScale = cam.pixelHeight / 1080f;
            for (int i = 0; i < count; i++)
            {
                ref var b = ref bodies[i];
                int kind = b.Kind;
                if (batches[kind * 2] == null) continue;
                float top = heap != null ? heap.HeapTop(b.X, b.Z, time) : 0f;
                float baseScale = Scales[kind] * M;
                float ground = world.GroundHeight(b.X, b.Z);
                // the Swarm flies (bobbing, and falls when it dies); the rest stand on the heap
                float lift = kind == Swarm ? (b.DeadAt >= 0 ? SwarmAlt * Mathf.Clamp01(1f - (time - b.DeadAt) * 1.4f) : SwarmAlt + .03f * Mathf.Sin(time * 3.1f + b.Seed)) : top * Sink(kind);
                var feet = MapSpace.W(world.Grid.NearX(b.X, camX), ground + lift, b.Z);
                float dist = Mathf.Max(.01f, Vector3.Distance(eye, feet));
                float perPx = (orthoPx > 0 ? 1f / orthoPx : dist / Mathf.Max(1f, pixK)) * pxScale;   // world units a 1080p pixel spans here
                float px = (orthoPx > 0 ? orthoPx : pixK / dist) * baseScale / Mathf.Max(.2f, pxScale);
                // fb/tidemass: a kind new to this match stands out for its first seconds (larger on screen, brighter)
                float intro = FirstSeen[kind] >= 0f ? Mathf.Clamp01(1f - (time - FirstSeen[kind]) / IntroTime) : 0f;
                float scale = baseScale * Mathf.Clamp(MinPixels * (1f + .5f * intro) / Mathf.Max(.01f, px), 1f, MaxGrow + intro);
                var center = (Vector3)feet + Vector3.up * scale * .7f;
                // fb/tidemass (the user: "For the flying tide unit I'm thinking more of a swarm of birds"): the Swarm is a flock
                // of birds round its server position (MireFlock), diving while it attacks, thinning as it is shot down
                if (kind == Swarm && Flocking)
                {
                    var vel = new Vector2(Mathf.Sin(b.Yaw), -Mathf.Cos(b.Yaw)) * b.Speed;
                    flock.Feed(b.Id, new Vector3(feet.x, ground + SwarmAlt + .08f, feet.z), vel, b.DeadAt < 0 && time - b.AttackAt < 2.5f, ground, b.DeadAt >= 0 ? 0f : b.Hp, b.Seed, time);
                    if (b.DeadAt < 0) AddRing(kind, feet, ground, Mathf.Max(.2f, 22f * perPx), .5f, b.Seed);
                    Drawn++;
                    continue;
                }
                if (!GeometryUtility.TestPlanesAABB(planes, new Bounds(center, Vector3.one * scale * 3f))) continue;
                int lod = px >= 26f ? 0 : 1;
                if (b.DeadAt < 0) AddRing(kind, feet, ground, Mathf.Max(scale * (kind == Bulwark ? .8f : kind == Spitter ? .9f : .7f), 18f * perPx), 1f, b.Seed);   // at least ~18 px across at any zoom

                // ---- the clip
                int clip; float start, rate, glow, agit = kind == Brute || kind == Bulwark ? .12f : kind == Swarm ? 0f : .2f, burn = 0f, sinkBy = 0f;
                float wadeK = top > .015f && kind != Swarm ? 1f : 0f;
                float windup = Windup[kind];
                float attackLen = clipLen[kind * 6 + 2];
                float aAge = time - b.AttackAt, bAge = time - b.BornAt;
                // the Spitter's sac and the Brute's seams: bright enough to pick out from the command view
                glow = kind == Spitter ? .9f + .25f * Mathf.Sin(time * 2.1f + b.Seed) : kind == Swarm ? .8f + .3f * Mathf.Sin(time * 5f + b.Seed) : kind == Bulwark ? .7f : .55f;
                glow *= 1f + 1.2f * intro;
                if (b.DeadAt >= 0)
                {
                    float dAge = time - b.DeadAt;
                    clip = 4; start = b.DeadAt; rate = 1f;
                    glow *= Mathf.Clamp01(1f - dAge / 1.5f);
                    burn = -Mathf.Clamp01(dAge / 2f) * .8f;           // tar-dark as it slumps
                    sinkBy = Mathf.Clamp01((dAge - 2.5f) / 3.5f) * scale * 1.2f;
                    agit = 0f;
                }
                else if (bAge >= 0 && bAge < clipLen[kind * 6 + 3])
                {
                    clip = 3; start = b.BornAt; rate = 1f; glow *= .6f + bAge;
                }
                else if (aAge >= 0 && aAge < windup + .45f)
                {
                    // the clip's strike frame sits about two thirds in: land it on the server's strike
                    clip = 2; start = b.AttackAt; rate = attackLen > 0 ? attackLen * .66f / windup : 1f;
                    float k = Mathf.Clamp01(aAge / windup);
                    glow = kind == Spitter ? 1f + 2.4f * k * k : .55f + 1.2f * k;   // the sac swells and burns before the spit
                    agit = .45f * k;
                }
                else
                {
                    bool moving = b.Speed > .06f;
                    clip = kind == Swarm ? 0 : moving ? (wadeK > 0 ? 1 : 0) : (kind == Spitter ? 0 : 5);
                    float want = kind == Swarm ? 1.2f : moving ? Mathf.Clamp(b.Speed / (kind == Brute || kind == Bulwark ? .55f : .65f), .5f, 1.7f) : kind == Spitter ? .25f : .55f;
                    if (clip != (int)b.Clip) { b.Phase = 0f; b.Clip = clip; }
                    b.Rate = Mathf.Lerp(b.Rate, want, 1f - Mathf.Exp(-dt * 4f));
                    rate = b.Rate;
                    // a continuous phase: start shifts so a changing rate never jumps the pose
                    float len = Mathf.Max(.05f, clipLen[kind * 6 + clip]);
                    b.Phase = (b.Phase + dt * rate) % len;
                    start = time - b.Phase / Mathf.Max(.01f, rate);
                }
                var inst = new HordeInstance
                {
                    PosYaw = new float4(feet.x, feet.y - sinkBy, feet.z, MapSpace.Yaw(b.Yaw)),
                    Motion = new float4(scale, clip, start, b.Seed),
                    Events = new float4(rate, glow, 0f, 0f),
                    Extra = new float4(0f, 0f, agit, burn),
                };
                batches[kind * 2 + lod].Add(inst, center, scale * 1.8f);
                Drawn++;
            }
            for (int l = 0; l < Kinds * 2; l++) batches[l]?.Upload();
            for (int k = 0; k < Kinds; k++) rings[k]?.Upload();
            if (Flocking) flock.Step(cam, time, dt);
        }

        public void Draw()
        {
            if (!ok) return;
            for (int l = 0; l < Kinds * 2; l++) batches[l]?.Draw();
            for (int k = 0; k < Kinds; k++) rings[k]?.Draw();
            if (Flocking) flock.Draw();
        }

        public void Dispose()
        {
            for (int l = 0; l < Kinds * 2; l++)
            {
                batches[l]?.Dispose(); batches[l] = null;
                if (materials[l] != null) UnityEngine.Object.Destroy(materials[l]);
                if (vats[l] != null) UnityEngine.Object.Destroy(vats[l]);
            }
            for (int k = 0; k < Kinds; k++) { rings[k]?.Dispose(); rings[k] = null; if (ringMats[k] != null) UnityEngine.Object.Destroy(ringMats[k]); }
            if (ringMesh != null) UnityEngine.Object.Destroy(ringMesh);
            flock?.Dispose(); flock = null;
            ok = false;
        }
    }
}
