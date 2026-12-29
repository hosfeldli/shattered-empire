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
    /// The Black Tide's strains (server mireStrains.js: blight_brute, blight_spitter, blight_bulwark, blight_delver,
    /// blight_swarm) drawn as forms the mass itself takes (fb/tidemass, 2026-12-29; the user: "Enemies built like the worm
    /// was are preferred over the current singular models, they should be forms of the mass and not different entities").
    /// The server still sends each strain as one unit (its place, heading, health, windups, births and deaths: roles and
    /// balance unchanged); here it is a heap of the mass built the way the Worm is (<see cref="MireForms"/>: fused lobes of
    /// the crawling-body hide, live creatures clambering over them, more streaming in over the ground to feed it):
    /// <list type="bullet">
    /// <item>Brute: a heaving mound of bodies rolling forward, two arms of the heap rearing up on its windup and slamming
    /// down on the strike (amber);</item>
    /// <item>Bulwark: a shield wall, a row of fused columns across its front with a buttress of bodies behind, bobbing in a
    /// wave and shoving forward on its windup (blue);</item>
    /// <item>Spitter: a column of the mass rearing out of the heap to a maw, bending back as its sac swells and whipping
    /// forward on the spit (green);</item>
    /// <item>Delver: a low ridge of bodies ploughing through the heap with a drill of tar at its head; digging, it sinks into
    /// the ground; erupting, a column of the mass bursts up and slumps into the ridge (violet);</item>
    /// <item>Swarm: a murmuration of birds (<see cref="MireFlock"/>) over the horde (cyan).</item>
    /// </list>
    /// Every form rises out of the mass when it is born (or first seen), sheds creatures as it is hurt (and shrinks toward
    /// half its size), bursts apart into creatures when it dies and melts back into the heap. The GPU crowd heaps up against
    /// each form (<see cref="AddDiscs"/>: a form disc). A coloured ring on the ground and the accent in its seams and eyes pick
    /// each strain out of the horde; from far it is drawn at least <see cref="MinPixels"/> across (up to <see cref="MaxGrow"/>x).
    /// At most <see cref="Max"/> strains; no per-frame allocation.
    /// </summary>
    public sealed class MireStrains : IDisposable
    {
        public const int Max = 220, Brute = 0, Spitter = 1, Bulwark = 2, Delver = 3, Swarm = 4, Kinds = 5;
        const float M = 1f / 25f;
        public static float MinPixels = 40f, MaxGrow = 5f, SwarmAlt = .3f;
        /// <summary>fb/tidemass (2026-12-29; "special units are hard to distinguish"): each strain's own accent (the seams and
        /// eyes of its form, its ground ring): Brute white-hot amber, Spitter acid green, Bulwark cold blue, Delver violet,
        /// Swarm cyan, against the mass's dull orange ember. a = strength.</summary>
        public static readonly Color[] Accent =
        {
            new Color(1f, .78f, .25f, 1f), new Color(.45f, 1f, .12f, 1f), new Color(.3f, .62f, 1f, 1f), new Color(.78f, .32f, 1f, 1f), new Color(.15f, 1f, .9f, 1f),
        };
        static readonly int StrainId = Shader.PropertyToID("_Strain");
        readonly HordeBatch[] rings = new HordeBatch[Kinds];
        readonly Material[] ringMats = new Material[Kinds];
        Mesh ringMesh;
        MireFlock flock;
        readonly MireForms forms;
        /// <summary>Whether the Swarm flies as a flock of birds (MireFlock) this frame.</summary>
        bool Flocking => flock != null && flock.Ok && !PerfFlags.OffTideFlock;

        void AddRing(int kind, Vector3 feet, float groundY, float radius, float strength, float seed)
        {
            if (rings[kind] == null || PerfFlags.OffStrainRing) return;
            var c = new float3(feet.x, groundY, feet.z);
            rings[kind].Add(new HordeInstance { PosYaw = new float4(c, 0f), Motion = new float4(radius, 0f, 0f, seed), Events = new float4(0f, strength, 0f, 0f) }, c, radius);
        }

        static readonly string[] TypeNames = { "blight_brute", "blight_spitter", "blight_bulwark", "blight_delver", "blight_swarm" };
        /// <summary>The server's windups (mireStrains.js STRAINS): the blow lands on the strike.</summary>
        static readonly float[] Windup = { .9f, 1.1f, 1f, .8f, .5f };
        /// <summary>Per kind (metres): the form's footprint radius and height (its ring, its crowd disc, its framing).</summary>
        static readonly float[] Foot = { 2.9f, 1.9f, 3.6f, 1.8f, 1f }, Tall = { 4.3f, 6.6f, 3.7f, 1.4f, 1f };
        /// <summary>Creatures clambering over each kind's form at full size.</summary>
        static readonly int[] Clingers = { 80, 60, 95, 46, 0 };
        const float Rise = 1.6f, Dissolve = 1.7f, SinkTime = 1.3f;
        public int Drawn;

        struct Body
        {
            public int Id, Kind;
            public float X, Z, Yaw, Speed, Phase, AttackAt, BornAt, DeadAt, Seen, Seed, Hp, MaxHp, ShedS;
            public bool Sunk, Erupt, Burst, EruptBurst;
            public float3 Mouth;   // map x, height, z (TryMouth)
            public bool HasMouth;
        }
        readonly Body[] bodies = new Body[Max];
        int count;
        readonly int[] typeOf = { -1, -1, -1, -1, -1 };
        readonly Plane[] planes = new Plane[6];
        readonly MireForms.Lobe[] lobe = new MireForms.Lobe[16];
        bool ok;
        UnitTypes typesFor;
        Func<float, float, float> groundAt;

        public MireStrains()
        {
            forms = new MireForms(Accent, "Mire strain");
            ok = forms.Ok;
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
            ok |= flock.Ok;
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
        /// When each kind was first seen this match (-1: not yet). For <see cref="IntroTime"/> seconds after, that kind's form
        /// glows brighter. A sighting is kept for <see cref="TakeSighting"/> (the bootstrap drops it: no Tide callouts).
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

        /// <summary>
        /// fb/tidemass: the walking forms as discs for the crowd of creatures (MireCrowd): a form disc (kind 2 + its height in
        /// metres / 100) draws the bodies round it in and heaps them up its flanks; the Swarm flies over.
        /// </summary>
        public void AddDiscs(MireCrowdBase crowd)
        {
            for (int i = 0; i < count; i++)
            {
                var b = bodies[i];
                if (b.DeadAt >= 0f || b.Kind == Swarm) continue;
                float hp = b.MaxHp > 0 ? Mathf.Clamp01(b.Hp / b.MaxHp) : 1f, size = .55f + .45f * hp;
                crowd.AddDisc(b.X, b.Z, Foot[b.Kind] * .8f * M * size, 2f + Mathf.Min(.99f, Tall[b.Kind] * .8f * size / 100f));
            }
        }

        int Make(int id, int kind, float x, float z, float yaw, float time)
        {
            if (count >= Max) return -1;
            if (FirstSeen[kind] < 0f) { FirstSeen[kind] = time; sightings |= 1 << kind; sightX[kind] = x; sightZ[kind] = z; }
            bodies[count] = new Body
            {
                Id = id, Kind = kind, X = x, Z = z, Yaw = yaw, AttackAt = -1000f, BornAt = time, DeadAt = -1f, Seen = time,
                Seed = (id * .6180339f) % 1f * 10f, ShedS = 1f,
            };
            return count++;
        }

        /// <summary>A 'strain' born event (or a Delver's erupt, a split Brute): the mass heaps up into the form there.</summary>
        public void NoteBorn(int id, int kind, float x, float z, float time)
        {
            int i = Find(id);
            bool fresh = i < 0;
            if (fresh) i = Make(id, Mathf.Clamp(kind, 0, Kinds - 1), x, z, 0f, time);
            if (i < 0) return;
            ref var b = ref bodies[i];
            bool fromUnder = b.Sunk;
            b.BornAt = time; b.DeadAt = -1f; b.Sunk = false; b.Burst = false; b.Seen = time;
            b.X = x; b.Z = z; b.Erupt = b.Kind == Delver && (fromUnder || !fresh); b.EruptBurst = false;
        }

        /// <summary>A 'windup' of a strain: its form rears for the blow, timed to land on the server's strike.</summary>
        public void NoteWindup(int id, float time)
        {
            int i = Find(id);
            if (i >= 0 && bodies[i].DeadAt < 0) bodies[i].AttackAt = time;
        }

        /// <summary>A 'strain' die event: the form bursts into creatures and melts into the heap (kept after it leaves the snapshot).</summary>
        public void NoteDeath(int id, int kind, float x, float z, float time)
        {
            int i = Find(id);
            if (i < 0) i = Make(id, Mathf.Clamp(kind, 0, Kinds - 1), x, z, 0f, time);
            if (i >= 0 && (bodies[i].DeadAt < 0 || bodies[i].Sunk)) { bodies[i].DeadAt = time; bodies[i].Sunk = false; bodies[i].Burst = false; }
        }

        /// <summary>A Delver's 'dig': its ridge sinks into the ground where it is (it comes back up on its 'erupt').</summary>
        public void NoteDig(int id, float x, float z, float time)
        {
            int i = Find(id);
            if (i < 0) i = Make(id, Delver, x, z, 0f, time);
            if (i >= 0 && bodies[i].DeadAt < 0) { bodies[i].DeadAt = time; bodies[i].Sunk = true; bodies[i].Burst = false; bodies[i].X = x; bodies[i].Z = z; }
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

        /// <summary>A strain's mouth (the Spitter's maw) or fists (the Brute's) for effects, in map space (EventPoint's); false when not drawn.</summary>
        public bool TryMouth(WorldModel world, int id, float time, MireBodies heap, out float3 p)
        {
            p = default;
            int i = Find(id);
            if (i < 0 || world == null || !world.Ready) return false;
            ref var b = ref bodies[i];
            if (b.HasMouth) { p = b.Mouth; return true; }
            float h = Tall[b.Kind] * M;
            p = new float3(b.X + Mathf.Sin(b.Yaw) * h * .3f, world.GroundHeight(b.X, b.Z) + (b.Kind == Swarm ? SwarmAlt : h), b.Z + Mathf.Cos(b.Yaw) * h * .3f);
            return true;
        }

        static float Sink(int kind) => kind == Brute || kind == Bulwark ? .55f : kind == Delver ? .4f : .8f;   // how far up the heap a form stands

        public void Clear()
        {
            count = 0; sightings = 0;
            for (int k = 0; k < Kinds; k++) FirstSeen[k] = -1f;
            forms?.Begin();
            for (int k = 0; k < Kinds; k++) rings[k]?.Clear();
            flock?.Clear();
        }

        /// <summary>
        /// Per frame, before MireBodies.Update (the creatures clinging to the forms go out with this frame's bodies): the
        /// store's strains, each one's form posed and drawn.
        /// </summary>
        public void Update(UnitStore store, WorldModel world, MireBodies heap, Camera cam, float camX, float time, float dt)
        {
            Drawn = 0;
            forms?.Begin();
            for (int k = 0; k < Kinds; k++) rings[k]?.Clear();
            if (!ok || store == null || world == null || !world.Ready || cam == null) return;
            Types(store.Types);
            // ---- the store: positions, speeds, headings and health of the living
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
                    b.Yaw += turn * (1f - Mathf.Exp(-dt * (kind == Brute || kind == Bulwark ? 2.5f : kind == Swarm ? 8f : 5f)));
                    b.Seen = time;
                    b.Hp = u.Hp;
                    if (u.Hp > b.MaxHp) b.MaxHp = u.Hp;
                }
            }
            // ---- forget the unseen (out of sight a quarter second, never a death event) and the long gone
            int keep = 0;
            for (int i = 0; i < count; i++)
            {
                var b = bodies[i];
                if (b.DeadAt >= 0 ? time - b.DeadAt > (b.Sunk ? 30f : 4f) : time - b.Seen > .3f) continue;   // (a sunk Delver waits for its erupt)
                bodies[keep++] = b;
            }
            count = keep;
            if (count == 0) { if (Flocking) flock.Step(cam, time, dt); for (int k = 0; k < Kinds; k++) rings[k]?.Upload(); forms?.Upload(); return; }

            GeometryUtility.CalculateFrustumPlanes(cam, planes);
            Vector3 eye = cam.transform.position;
            float pixK = cam.orthographic ? 0f : cam.pixelHeight / (2f * Mathf.Tan(cam.fieldOfView * .5f * Mathf.Deg2Rad));
            float orthoPx = cam.orthographic ? cam.pixelHeight / (2f * Mathf.Max(.01f, cam.orthographicSize)) : 0f;
            float pxScale = cam.pixelHeight / 1080f;
            groundAt ??= world.GroundHeight;
            for (int i = 0; i < count; i++)
            {
                ref var b = ref bodies[i];
                int kind = b.Kind;
                float top = heap != null ? heap.HeapTop(b.X, b.Z, time) : 0f;
                float ground = world.GroundHeight(b.X, b.Z);
                float lift = kind == Swarm ? (b.DeadAt >= 0 ? SwarmAlt * Mathf.Clamp01(1f - (time - b.DeadAt) * 1.4f) : SwarmAlt + .03f * Mathf.Sin(time * 3.1f + b.Seed)) : top * Sink(kind);
                Vector3 feet = (Vector3)MapSpace.W(world.Grid.NearX(b.X, camX), ground + lift, b.Z);
                float dist = Mathf.Max(.01f, Vector3.Distance(eye, feet));
                float perPx = (orthoPx > 0 ? 1f / orthoPx : dist / Mathf.Max(1f, pixK)) * pxScale;   // world units a 1080p pixel spans here
                float intro = FirstSeen[kind] >= 0f ? Mathf.Clamp01(1f - (time - FirstSeen[kind]) / IntroTime) : 0f;
                // fb/tidemass (the user: "For the flying tide unit I'm thinking more of a swarm of birds"): the Swarm is a flock
                // of birds round its server position (MireFlock), diving while it attacks, thinning as it is shot down
                if (kind == Swarm)
                {
                    if (!Flocking) continue;
                    var vel = new Vector2(Mathf.Sin(b.Yaw), -Mathf.Cos(b.Yaw)) * b.Speed;
                    flock.Feed(b.Id, new Vector3(feet.x, ground + SwarmAlt + .08f, feet.z), vel, b.DeadAt < 0 && time - b.AttackAt < 2.5f, ground, b.DeadAt >= 0 ? 0f : b.Hp, b.Seed, time);
                    if (b.DeadAt < 0) AddRing(kind, feet, ground, Mathf.Max(.2f, 22f * perPx), .5f, b.Seed);
                    Drawn++;
                    continue;
                }
                if (forms == null || !forms.Ok) continue;
                // ---- how built it is: rising out of the mass, dissolving back into it (or sinking, a digging Delver)
                float bAge = time - b.BornAt;
                float build = Mathf.SmoothStep(0f, 1f, Mathf.Clamp01(bAge / (b.Erupt ? .5f : Rise)));
                float dAge = b.DeadAt >= 0 ? time - b.DeadAt : -1f;
                float gone = dAge >= 0 ? Mathf.SmoothStep(0f, 1f, Mathf.Clamp01(dAge / (b.Sunk ? SinkTime : Dissolve))) : 0f;
                if (gone >= 1f) continue;
                float hpS = b.MaxHp > 0 ? Mathf.Clamp01(b.Hp / b.MaxHp) : 1f;
                float size = (.55f + .45f * hpS) * (1f - .35f * gone);
                // readable from the command view: at least MinPixels across (from the form's height), up to MaxGrow x
                float trueH = Mathf.Max(Tall[kind], Foot[kind] * 2f) * M;
                float px = (orthoPx > 0 ? orthoPx : pixK / dist) * trueH / Mathf.Max(.2f, pxScale);
                float grow = Mathf.Clamp(MinPixels / Mathf.Max(.01f, px), 1f, MaxGrow);
                float k = M * grow * size;   // world units a metre of form
                var centre = feet + Vector3.up * Tall[kind] * k * .5f;
                if (!GeometryUtility.TestPlanesAABB(planes, new Bounds(centre, Vector3.one * Mathf.Max(Tall[kind], Foot[kind] * 2f) * k * 1.6f))) { b.HasMouth = false; continue; }
                var f = new Vector3(Mathf.Sin(b.Yaw), 0f, -Mathf.Cos(b.Yaw));
                var r = Vector3.Cross(Vector3.up, f);
                float glow = (kind == Spitter ? .75f : kind == Bulwark ? .7f : kind == Delver ? .8f : .65f) * (1f + 1.1f * intro) * (.6f + .4f * hpS);
                b.Phase += dt * (1.1f + b.Speed * 4f);
                int n = Shape(ref b, kind, feet, f, r, k, glow, time, out Vector3 mouth);
                // rising and dissolving: the whole form comes up out of the heap / slumps down into it, melting
                float drop = (1f - build) * Tall[kind] * k * .9f + gone * Tall[kind] * k * (b.Sunk ? 1.1f : .55f);
                float melt = Mathf.Max(1f - build, gone);
                for (int j = 0; j < n; j++)
                {
                    ref var o = ref lobe[j];
                    o.C -= Vector3.up * drop;
                    o.Melt = Mathf.Max(o.Melt, melt * (b.Sunk ? .8f : 1f));
                    o.R *= .35f + .65f * build;
                    if (gone > 0f && !b.Sunk)
                    {
                        var flat = Vector3.ProjectOnPlane(o.Axis, Vector3.up);
                        if (flat.sqrMagnitude < 1e-4f) flat = f;
                        o.Axis = Vector3.Slerp(o.Axis, (flat.normalized + Vector3.up * .1f).normalized, gone * .6f).normalized;
                    }
                }
                forms.AddLobes(kind, lobe, n, b.Seed, kind == Brute ? 1.5f + b.Speed * 6f : 1.2f);
                mouth -= Vector3.up * drop;
                b.Mouth = new float3(b.X + (mouth.x - feet.x), mouth.y, b.Z - (mouth.z - feet.z));
                b.HasMouth = true;

                // ---- its creatures: clambering over it, streaming in to feed it, shed as it is hurt, flung out as it dies
                float cs = M * (1f + .35f * (grow - 1f));
                float creaturePx = (orthoPx > 0 ? orthoPx : pixK / dist) * cs;
                uint id = (uint)b.Id;
                int cling = Mathf.RoundToInt(Clingers[kind] * Mathf.Lerp(.5f, 1f, hpS) * build * (1f - gone) * Mathf.Clamp(grow, 1f, 1.8f));
                forms.Clingers(heap, lobe, n, cling, cs, creaturePx, id, time);
                int streams = dAge >= 0 ? 0 : Mathf.RoundToInt(8f + 34f * (1f - build));
                forms.Streamers(heap, feet, Foot[kind] * k * .9f, Foot[kind] * k * 3.2f, streams, cs, creaturePx, id, time, groundAt);
                if (heap != null)
                {
                    if (dAge < 0 && hpS < b.ShedS - .04f)
                    {
                        MireForms.Shed(heap, lobe, n, Mathf.Min(18, Mathf.RoundToInt((b.ShedS - hpS) * 80f)), .7f, id ^ (uint)(time * 60f), time);
                        b.ShedS = hpS;
                    }
                    else if (hpS > b.ShedS) b.ShedS = hpS;
                    if (dAge >= 0 && !b.Burst) { b.Burst = true; MireForms.Shed(heap, lobe, n, b.Sunk ? 6 : 34, b.Sunk ? .3f : 1.3f, id * 3u + 1u, time); }
                    if (b.Erupt && !b.EruptBurst) { b.EruptBurst = true; MireForms.Shed(heap, lobe, n, 26, 1.5f, id * 5u + 2u, time); }
                }
                if (dAge < 0) AddRing(kind, feet, ground, Mathf.Max(Foot[kind] * k * 1.05f, 18f * perPx), 1f, b.Seed);   // at least ~18 px across at any zoom
                Drawn++;
            }
            forms.Upload();
            for (int k = 0; k < Kinds; k++) rings[k]?.Upload();
            if (Flocking) flock.Step(cam, time, dt);
        }

        static Vector3 N(Vector3 v) => v.normalized;

        void Set(int j, Vector3 c, Vector3 axis, float r, float len, float melt, float glow)
        {
            lobe[j] = new MireForms.Lobe { C = c, Axis = axis.sqrMagnitude > 1e-8f ? axis.normalized : Vector3.up, R = r, Len = len, Melt = melt, Glow = glow };
        }

        /// <summary>The form's lobes this frame (metres times k, from its feet facing f, its right r); its mouth or fists.</summary>
        int Shape(ref Body b, int kind, Vector3 feet, Vector3 f, Vector3 r, float k, float glow, float time, out Vector3 mouth)
        {
            var up = Vector3.up;
            float ph = b.Phase, seed = b.Seed;
            float aAge = time - b.AttackAt, wind = Windup[kind];
            // the windup: rearing (0..1 to the strike), then the blow (1 at the strike, falling off over half a second)
            float rear = aAge >= 0 && aAge < wind ? Mathf.SmoothStep(0f, 1f, aAge / wind) : 0f;
            float blow = aAge >= wind && aAge < wind + .6f ? Mathf.Exp(-(aAge - wind) * 6f) : 0f;
            float since = aAge - wind;
            float recover = since >= 0f && since < .6f ? 1f - Mathf.SmoothStep(0f, 1f, since / .6f) : 0f;
            switch (kind)
            {
                case Brute:
                {
                    float heave = Mathf.Sin(ph * 2f) * .25f;
                    Set(0, feet + up * .35f * k, up, 2.8f * k, 1.1f * k, .75f, glow * .5f);
                    Set(1, feet + (up * (1.8f + heave) - f * .3f) * k, f * .85f + up * .5f, 2.05f * k, 3.9f * k, 0f, glow);
                    Set(2, feet + (up * (3.0f + heave * 1.2f + rear * .5f) + f * (.8f - rear * .5f + blow * .6f)) * k, f + up * (.35f + rear * .8f - blow * .4f), 1.4f * k, 2.6f * k, 0f, glow);
                    mouth = feet;
                    for (int s = 0; s < 2; s++)
                    {
                        float side = s == 0 ? 1f : -1f;
                        var sh = feet + (up * (2.7f + heave) + f * 1.0f + r * side * 1.5f) * k;
                        float swing = Mathf.Sin(ph + s * Mathf.PI) * .5f;
                        var idle = N(f * (.45f + swing * .4f) - up * .85f + r * side * .25f);
                        var raised = N(up * .95f - f * .2f + r * side * .3f);
                        var slam = N(f * .95f - up * .55f + r * side * .15f);
                        var d = N(Vector3.Lerp(Vector3.Lerp(idle, raised, rear), slam, Mathf.Max(blow, recover * .7f)));
                        Set(3 + s * 2, sh + d * 1.3f * k, d, .82f * k, 2.8f * k, 0f, glow);
                        var fist = sh + d * 2.75f * k;
                        Set(4 + s * 2, fist, d, .98f * k, 1.35f * k, 0f, glow * (1.3f + rear * 1.6f));
                        mouth += (fist - feet) * .5f;
                    }
                    return 7;
                }
                case Bulwark:
                {
                    for (int i = -2; i <= 2; i++)
                    {
                        float s = i / 2f;
                        float bob = Mathf.Sin(time * 1.6f + i * 1.1f + seed) * .2f;
                        float hgt = 3.7f - Mathf.Abs(s) * .8f;
                        var p = feet + (r * (s * 3.3f) - f * (s * s * 1.1f) + f * (rear * .2f + blow * .9f)) * k;
                        Set(i + 2, p + up * (hgt * .5f + bob) * k, up + f * (.12f + rear * .25f + blow * .5f), 1.1f * k, hgt * k, 0f, glow * (1f + rear * .8f));
                    }
                    Set(5, feet + (up * .4f - f * .2f) * k, r, 1.45f * k, 7.8f * k, .7f, glow * .5f);
                    Set(6, feet + (up * 1.1f - f * 1.5f) * k, r + up * .05f, 1.25f * k, 5.2f * k, .3f, glow * .7f);
                    mouth = feet + (up * 2.2f + f * 1.2f) * k;
                    return 7;
                }
                case Spitter:
                {
                    const float H = 6.6f;
                    float sway = .25f * Mathf.Sin(time * .9f + seed);
                    float bend = sway - rear * .95f + blow * 1.4f;
                    float sac = 1f + 2.4f * rear * rear;
                    Set(0, feet + up * .4f * k, up, 1.9f * k, 1.2f * k, .7f, glow * .5f);
                    const int S = 5;
                    for (int j = 0; j < S; j++)
                    {
                        float t0 = j / (float)S, t1 = (j + 1f) / S;
                        Vector3 p0 = SpitPt(feet, f, r, k, H, bend, time, seed, t0), p1 = SpitPt(feet, f, r, k, H, bend, time, seed, t1);
                        float t = (t0 + t1) * .5f;
                        Set(1 + j, (p0 + p1) * .5f, p1 - p0, Mathf.Lerp(1.4f, .8f, t) * (j == S - 1 ? 1f + .25f * rear : 1f) * k, (p1 - p0).magnitude * 1.55f, 0f, glow * (j == S - 1 ? sac : .7f + t * .6f));
                    }
                    var tip = SpitPt(feet, f, r, k, H, bend, time, seed, 1f);
                    var hd = N((tip - SpitPt(feet, f, r, k, H, bend, time, seed, .85f)).normalized + f * .9f);
                    forms.AddMaw(tip + hd * .35f * k, hd, .85f * k * (1f + .2f * rear), glow * sac, seed);
                    mouth = tip + hd * .6f * k;
                    return 1 + S;
                }
                default:   // Delver: a ridge of bodies ploughing through the heap behind a drill of tar
                {
                    for (int j = 0; j < 3; j++)
                    {
                        float w = Mathf.Sin(ph * 1.5f - j * 1.2f);
                        Set(j, feet + (f * ((j - 1) * 1.7f) + up * (.35f + .25f * w)) * k, f + up * (.12f * w), (j == 2 ? .95f : 1.15f) * k, 2.6f * k, 0f, glow);
                    }
                    var drill = feet + (f * 2.9f + up * (.2f + rear * .6f)) * k;
                    Set(3, drill, f - up * (.45f - rear * .9f), .75f * k, 1.9f * k, 0f, glow * (1.4f + rear));
                    Set(4, feet + up * .1f * k, f, 1.5f * k, 5.6f * k, .8f, glow * .4f);
                    int n = 5;
                    // erupting: a column of the mass bursts up out of the ground and slumps into the ridge
                    float eAge = time - b.BornAt;
                    if (b.Erupt && eAge >= 0 && eAge < 1.1f)
                    {
                        float hc = 4.8f * Mathf.Sin(Mathf.Clamp01(eAge / 1.1f) * Mathf.PI);
                        if (hc > .3f)
                            for (int j = 0; j < 3; j++) Set(n++, feet + up * (hc * (j + .5f) / 3f) * k, up + f * .1f * j, (1.4f - .3f * j) * k, hc / 3f * 1.7f * k, 0f, glow * 1.5f);
                    }
                    mouth = drill;
                    return n;
                }
            }
        }

        /// <summary>A point up the Spitter's column (t 0 its foot .. 1 its head), bent forward or back by `bend`.</summary>
        static Vector3 SpitPt(Vector3 feet, Vector3 f, Vector3 r, float k, float H, float bend, float time, float seed, float t)
            => feet + (Vector3.up * (t * H) + f * (bend * t * t * H * .4f) + r * (.35f * Mathf.Sin(time * 1.3f + seed + t * 3f) * t)) * k;

        public void Draw()
        {
            if (!ok) return;
            forms?.Draw();
            for (int k = 0; k < Kinds; k++) rings[k]?.Draw();
            if (Flocking) flock.Draw();
        }

        public void Dispose()
        {
            forms?.Dispose();
            for (int k = 0; k < Kinds; k++) { rings[k]?.Dispose(); rings[k] = null; if (ringMats[k] != null) UnityEngine.Object.Destroy(ringMats[k]); }
            if (ringMesh != null) UnityEngine.Object.Destroy(ringMesh);
            flock?.Dispose(); flock = null;
            ok = false;
        }
    }
}
