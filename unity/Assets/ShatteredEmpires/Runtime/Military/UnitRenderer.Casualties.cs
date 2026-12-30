using System;
using SE.Core.Units;
using SE.Core.World;
using SE.Runtime.Rendering;
using Unity.Mathematics;
using UnityEngine;

namespace SE.Runtime.Military
{
    /// <summary>
    /// The fallen (fb/deaths 2026-12-24, user: "Improve the infantry dying animations and have more of their bodies stay lying
    /// around"). Every man a squad loses leaves a body where he stood, not only the squad's last: a drop in its man count
    /// (UnitRenderer.Readability.cs AliveMen) lays down the men who fell (the close view's fixed order, the far view's last
    /// figures), and its kill event the men still standing. Each falls on his own beat (a short, seeded delay and playback
    /// rate), so a squad cut down together does not drop in one frame. The fall comes from the cause and where it came from:
    /// a round from in front knocks him back or folds him at the knees, from behind pitches him forward, from the side spins
    /// or crumples him; a blast close by throws him away from it (backward, forward or tumbling sideways), one further off
    /// drops him stunned; fire is the burning stagger (DeathClip). The death clips drop the weapon beside the body
    /// (tools/blender/build_soldiers.py drop_weapons), each crossfades from the frame the man last showed, and the body lies
    /// along the slope and in the crater relief the terrain mesh draws, settled a little into the ground.
    /// Bodies are kept in a ring of <see cref="CasualtyCapacity"/>: <see cref="CasualtyBudget"/> of them are drawn, for
    /// <see cref="CasualtyLife"/> seconds; past the budget the oldest sink into the ground first. They are rigged instances
    /// in the soldier batches (GPU culled, LOD'd by eye distance, a settled body's pose cached); from the operational zoom
    /// out they lose their team gear and thin out by seed, and at the strategic zoom none are drawn.
    /// </summary>
    public sealed partial class UnitRenderer
    {
        struct Casualty
        {
            public int Epoch, Serial, Clip;
            public float3 Point;
            public float Facing, From, At, Rate, FromFrame, Seed, Scale;
            public Detail Torso;
            public float4 Color;
            public float3 Team;
            public int CachedAt; public quaternion Rot; public float Y;
            // a body at rest: its finished instance (refreshed now and then, and when the wrap image moves)
            public bool InstOk; public InstanceData Inst; public float3 InstPos; public float InstFrame, InstX;
            // fb/firelook: a burning death (UnitRenderer.BurnDeath.cs): which, seconds up before the buckle, the runner's line
            public byte Burn; public float BurnHold, BurnTurn, BurnSpeed;
        }
        public const int CasualtyCapacity = 4096;
        /// <summary>Bodies drawn at most (the newest); GameBootstrap lowers it for Mire matches.</summary>
        public int CasualtyBudget = 3000;
        /// <summary>Seconds a body lies before it sinks away (over the last <see cref="CasualtySink"/> of them).</summary>
        public float CasualtyLife = 360f;
        const float CasualtySink = 25f;
        readonly Casualty[] casualties = new Casualty[CasualtyCapacity];
        int casualtySerial;
        /// <summary>Bodies laid down so far (captures).</summary>
        public int CasualtyCount => casualtySerial;
        /// <summary>Bodies drawn this frame (stress logs).</summary>
        public int BodiesDrawn { get; private set; }

        // per slot: the man count last seen, for which unit and hp, its kit, and how its men were drawn (2: rigged, fixed places)
        int[] menSeen = new int[0], menSeenId = new int[0], menSeenHp = new int[0], menEquip = new int[0];
        byte[] menPath = new byte[0];

        // recent blasts (impact events), for the men a squad loses to them
        struct Blast { public float3 Point; public float Radius, At; }
        readonly Blast[] blasts = new Blast[64];
        int blastHead;

        /// <summary>A shell, rocket or grenade burst (the 'impact' event), so men lost to it are thrown away from it.</summary>
        public void NoteBlast(float3 point, float radius, float time)
            => blasts[blastHead++ & 63] = new Blast { Point = point, Radius = Mathf.Max(.08f, radius), At = time };

        static bool LeavesBody(string type) => type == "rifle_squad" || type == "engineer" || type == "militia" || type == "anti_armor"
            || type == "special_forces" || type == "mortar_team";   // exo_infantry is a vehicle (IFV) since 2026-11-18

        /// <summary>PassTwo: how this squad's men are drawn this frame (which of them a later loss removes).</summary>
        void NoteMenPath(int s, bool rigged) { if (s < menPath.Length) menPath[s] = (byte)(rigged ? 2 : 1); }

        /// <summary>
        /// The squad's kill event (variant: its dv, docs/art/ANIMATION.md §5: 0 shot, 1 blast, 2 burning, 3 crushed; source:
        /// the shooter's point): the men still standing fall. A squad never drawn leaves one body at the event point.
        /// </summary>
        public void NoteCasualty(int id, string type, int owner, float3 point, int epoch, float time, int variant = 0, float3? source = null)
        {
            if (!LeavesBody(type)) return;
            bool hasFrom = source.HasValue;
            float2 from = hasFrom ? source.Value.xz : default;
            if (variant == 1 && NearBlast(point.x, point.z, time, out var bp)) { from = bp; hasFrom = true; }
            for (int s = 0; s < ids.Length && !PerfFlags.OffDeaths; s++)
            {
                if (ids[s] != id) continue;
                if (s >= menSeen.Length || menSeenId[s] != id) break;
                int full = Math.Max(1, Math.Min(MaxFigures, (int)menMax[s]));
                int alive = Math.Max(1, Math.Min(full, menSeen[s]));
                menSeenId[s] = -1;   // no second fall from a late man count
                int n = 0;
                for (int f = 0; f < full; f++)
                {
                    bool standing = menPath[s] == 2 ? !Fallen(f, id, full, alive) : f < alive;
                    if (!standing) continue;
                    // the squad cut down together: each man on his own beat over half a second
                    float delay = n == 0 ? 0f : .05f + .45f * Trait(id * 31 + f * 7, 40);
                    SpawnBody(s, f, id, owner, variant, hasFrom, from, time + delay, epoch, point);
                    n++;
                }
                return;
            }
            AddBody(point, id * 2.39996f, -1f, 0, variant, hasFrom, from, time, epoch, Torso(type), owner, id, 0);
        }

        /// <summary>Stress scene (-stress-bodies N): a field of N bodies round a point, fallen over the last minutes, for the
        /// budget's cost at scale (GameBootstrap.Scale.cs).</summary>
        public void SeedField(float x, float z, float radius, int count, float time, int epoch, int civs)
        {
            Detail[] torsos = { Detail.Rifle, Detail.Rifle, Detail.Rifle, Detail.Militia, Detail.Special, Detail.Engineer, Detail.AntiArmor, Detail.MortarCrew };
            for (int i = 0; i < count; i++)
            {
                float a = Trait(i, 50) * Tau, r = radius * math.sqrt(Trait(i, 51));
                float2 from = new float2(x + math.sin(a + 2f) * 2f, z + math.cos(a + 2f) * 2f);
                AddBody(new float3(x + math.sin(a) * r, 0, z + math.cos(a) * r), Trait(i, 52) * Tau, -1f, 0, Trait(i, 53) < .25f ? 1 : 0, true, from,
                    time - 2f - Trait(i, 54) * 200f, epoch, torsos[i & 7], i % Math.Max(1, civs), i, 0);
            }
        }

        /// <summary>After pass 1, every squad: men lost since the last frame fall where they stood.</summary>
        void SquadLosses(UnitStore store, WorldModel world, float time)
        {
            if (PerfFlags.OffDeaths) return;   // A/B: bodies as before
            int n = store.SlotCount;
            if (menSeen.Length < n)
            {
                int old = menSeen.Length;
                Array.Resize(ref menSeen, n); Array.Resize(ref menSeenId, n); Array.Resize(ref menSeenHp, n);
                Array.Resize(ref menEquip, n); Array.Resize(ref menPath, n);
                for (int i = old; i < n; i++) menSeenId[i] = -1;
            }
            for (int s = 0; s < n && s < kindOf.Length; s++)
            {
                ref var u = ref store.Records[s];
                if (!u.InUse) continue;
                var kind = kindOf[s];
                if (kind != Kind.Infantry && kind != Kind.Mortar) continue;
                if (menSeenId[s] != u.Id)
                {
                    if (SE.Runtime.Horde.HordeTypes.Is(store.Types, u.TypeIndex)) continue;
                    menSeenId[s] = u.Id; menSeenHp[s] = u.Hp; menSeen[s] = AliveMen(s, u.Id, u.Hp); menPath[s] = 0;
                    menEquip[s] = u.Motion.Equipment;
                    continue;
                }
                menEquip[s] = u.Motion.Equipment;
                if (u.Hp == menSeenHp[s]) continue;
                menSeenHp[s] = u.Hp;
                int now = AliveMen(s, u.Id, u.Hp), before = menSeen[s];
                menSeen[s] = now;
                if (now >= before || (u.Flags & GarrisonedFlag) != 0) continue;   // healed, or inside a building
                // the cause: a blast that reached the squad, else whoever is shooting at it (fire from a flame weapon)
                int variant = 0; bool hasFrom = false; float2 from = default;
                if (NearBlast(sqX[s], sqZ[s], time, out var bp)) { variant = 1; hasFrom = true; from = bp; }
                else if (incoming.TryGetValue(u.Id, out var inc) && time - inc.time < 3f && inc.shooter > 0)
                {
                    if (store.SlotOf.TryGetValue(inc.shooter, out int ss) && ss < px.Length) { hasFrom = true; from = new float2(px[ss], pz[ss]); }
                    if (flameAt.TryGetValue(inc.shooter, out float fa) && time - fa < (BurnDeathOn ? 3.5f : 1.5f)) variant = 2;   // fb/firelook: a squad's man lost in the seconds after a flamer hit burns
                }
                int full = Math.Max(1, Math.Min(MaxFigures, (int)menMax[s]));
                before = Math.Min(before, full);
                int k = 0;
                for (int f = 0; f < full; f++)
                {
                    bool fell = menPath[s] == 2 ? Fallen(f, u.Id, full, now) && !Fallen(f, u.Id, full, before) : f >= now && f < before;
                    if (!fell) continue;
                    float delay = k == 0 ? 0f : .04f + .3f * Trait(u.Id * 31 + f * 7, 41);
                    SpawnBody(s, f, u.Id, u.Owner, variant, hasFrom, from, time + delay, world.Epoch, new float3(sqX[s], 0, sqZ[s]));
                    k++;
                }
            }
        }

        bool NearBlast(float x, float z, float time, out float2 point)
        {
            point = default; float best = float.MaxValue;
            for (int i = 0; i < blasts.Length; i++)
            {
                ref var b = ref blasts[i];
                if (b.At <= 0f || time - b.At > .9f || time < b.At - .1f) continue;
                float dx = b.Point.x - x, dz = b.Point.z - z, d2 = dx * dx + dz * dz, r = b.Radius * 1.4f + .1f;
                if (d2 < r * r && d2 < best) { best = d2; point = b.Point.xz; }
            }
            return best < float.MaxValue;
        }

        /// <summary>One man of slot s falls: where he was last drawn (else near the squad's point), from his last frame.</summary>
        void SpawnBody(int s, int f, int id, int owner, int variant, bool hasFrom, float2 from, float at, int epoch, float3 squad)
        {
            int i = s * MaxFigures + f, stance = 0;
            float x, z, head = s < yaw.Length ? yaw[s] : id * 2.39996f, fromFrame = -1f;
            bool known = i < figPx.Length && s < figFrame.Length && figFrame[s] >= frameNo - 2 && f < figKnown[s];
            if (known)
            {
                x = figPx[i]; z = figPz[i];
                if (!float.IsNaN(figHead[i])) head = figHead[i];
                if (menPath[s] == 2 && i < figLast.Length) { fromFrame = figClip[i] >= 0 ? figLast[i] : -1f; stance = math.max(0, figStance[i]); }
            }
            else
            {
                // not drawn lately: somewhere in the squad's knot
                float a = Trait(id * 13 + f, 42) * Tau, r = .03f + .08f * Trait(id * 13 + f, 43);
                x = squad.x + math.sin(a) * r; z = squad.z + math.cos(a) * r;
            }
            var torso = ManTorso(torsoOf[s], s < menEquip.Length ? menEquip[s] : 0, f, false, Math.Max(1, Math.Min(MaxFigures, (int)menMax[s])));   // fb/firelook: the spread flame men
            AddBody(new float3(x, 0, z), head, fromFrame, stance, variant, hasFrom, from, at, epoch, torso, owner, id, f);
        }

        void AddBody(float3 point, float head, float fromFrame, int stance, int variant, bool hasFrom, float2 from, float at, int epoch, Detail torso, int owner, int id, int f)
        {
            int seed = id * 31 + f * 7 + casualtySerial * 3;
            var clip = DeathClip(point, head, stance, variant, hasFrom, from, seed, out float facing);
            int serial = casualtySerial++;
            casualties[serial % CasualtyCapacity] = new Casualty
            {
                Epoch = epoch, Serial = serial, Clip = (int)clip, Point = point, Facing = facing, From = head, At = at,
                Rate = .88f + .24f * Trait(seed, 44), FromFrame = fromFrame, Seed = Trait(seed, 45), Torso = torso,
                // a seeded height-to-build ratio gives the body its own look (InstancedLit SE_ManSeed, art 2026-12-13)
                Scale = (math.floor((.95f + .11f * Trait(seed, 46)) * 2000f) + .5f) / 2000f,
                Color = new float4(Paint(owner, Kind.Infantry, new float3(.40f, .42f, .35f)), 0),
                Team = lastCivColor != null ? HelmetPaint(lastCivColor(owner).xyz) * .85f : new float3(.6f, .6f, .58f),
                CachedAt = int.MinValue, Y = point.y,
            };
            BurnSetup(ref casualties[serial % CasualtyCapacity], seed);   // fb/firelook: the burning deaths
        }

        /// <summary>
        /// The fall and the heading he goes down on (map yaw): by cause and where it came from (see the class summary). He turns
        /// at most ~70° from his own heading into the fall, over its first .3 s.
        /// </summary>
        static SoldierRig.Clip DeathClip(float3 p, float head, int stance, int variant, bool hasFrom, float2 from, int seed, out float facing)
        {
            facing = head;
            float pick = Trait(seed, 47);
            if (variant == 2) return SoldierRig.Clip.DieBurn;
            if (variant == 3) return pick < .6f ? SoldierRig.Clip.DieFwd : SoldierRig.Clip.DieCrumple;
            if (variant != 1 && stance == 2) return SoldierRig.Clip.DieProne;   // shot while prone: a jolt, then still
            if (variant != 1 && stance == 1) return pick < .7f ? SoldierRig.Clip.DieKneel : SoldierRig.Clip.DieKnees;   // kneeling: slumps
            float2 d = from - p.xz;
            if (!hasFrom || math.lengthsq(d) < 1e-6f)
            {
                if (variant == 1) return pick < .5f ? SoldierRig.Clip.DieBlast : SoldierRig.Clip.DieThrown;
                return pick < .2f ? SoldierRig.Clip.Die : pick < .4f ? SoldierRig.Clip.DieFwd : pick < .55f ? SoldierRig.Clip.DieSpin
                    : pick < .7f ? SoldierRig.Clip.DieBack : pick < .85f ? SoldierRig.Clip.DieKnees : SoldierRig.Clip.DieCrumple;
            }
            float toSource = math.atan2(d.x, d.y);   // map yaw toward the shooter or the blast
            float rel = Mathf.DeltaAngle(head * Mathf.Rad2Deg, toSource * Mathf.Rad2Deg);
            float away = toSource + math.PI;
            if (variant == 1)
            {
                float2 n = math.normalize(d);
                if (math.length(d) > .45f && pick < .5f) return pick < .25f ? SoldierRig.Clip.DieKnees : SoldierRig.Clip.DieCrumple;   // stunned at the edge
                if (Mathf.Abs(rel) < 55f) { facing = toSource; return SoldierRig.Clip.DieBlast; }   // facing it: thrown onto his back
                if (Mathf.Abs(rel) > 125f) { facing = away; return SoldierRig.Clip.DieThrown; }    // behind him: thrown onto his face
                // from the side: thrown sideways away from it (his right in map space is (-cos f, sin f))
                float2 right = new float2(-math.cos(head), math.sin(head));
                if (math.dot(n, right) > 0f) { facing = math.atan2(n.y, -n.x); return SoldierRig.Clip.DieTumbleL; }
                facing = math.atan2(-n.y, n.x); return SoldierRig.Clip.DieTumble;
            }
            if (Mathf.Abs(rel) < 70f)   // hit from in front: knocked back, or folding where he stands
            {
                if (pick < .3f) { facing = toSource; return SoldierRig.Clip.Die; }
                if (pick < .62f) { facing = toSource; return SoldierRig.Clip.DieBack; }
                return pick < .82f ? SoldierRig.Clip.DieKnees : SoldierRig.Clip.DieCrumple;
            }
            if (Mathf.Abs(rel) > 110f)   // from behind: pitched forward, away from the shooter
            {
                facing = away;
                return pick < .6f ? SoldierRig.Clip.DieFwd : SoldierRig.Clip.DieKnees;
            }
            return pick < .55f ? SoldierRig.Clip.DieSpin : pick < .8f ? SoldierRig.Clip.DieCrumple : SoldierRig.Clip.DieKnees;   // from the side
        }

        /// <summary>The drawn ground: the shared height plus the terrain mesh's crater relief (as WarzoneRenderer.Surface).</summary>
        static unsafe float Surface(in TerrainView view, int n, float x, float z)
        {
            float y = view.GroundHeight(x, z);
            if (view.ImpactCounts == null) return y;
            int tile = HexMath.TileAt(x, z, view.W, view.H, view.Wrap != 0);
            if (tile >= 0 && tile < n) y += SE.Runtime.Landscape.ChunkMeshJob.CraterRelief(view, tile, x, z, out _, out _);
            return y;
        }

        /// <summary>LieDead on the drawn surface (crater pits and lips included).</summary>
        static quaternion LieOnSurface(in TerrainView view, int n, float x, float z, float facing, float scale, float weight, out float y)
        {
            math.sincos(facing, out float fs, out float fc);
            float d = .45f * scale;
            float hc = Surface(view, n, x, z);
            float gx = (Surface(view, n, x + d, z) - Surface(view, n, x - d, z)) / (2f * d);
            float gz = (Surface(view, n, x, z + d) - Surface(view, n, x, z - d)) / (2f * d);
            float hHead = Surface(view, n, x + fs * DeadReach * scale, z + fc * DeadReach * scale);
            float hFeet = Surface(view, n, x - fs * DeadReach * scale, z - fc * DeadReach * scale);
            return LieCore(new float3(x, hc, z), fs, fc, facing, scale, weight, 0f, DeadReach, -DeadReach, hc, gx, gz, hHead, hFeet, out y);
        }

        static float TurnTo(float from, float to, float t) => from + Mathf.DeltaAngle(from * Mathf.Rad2Deg, to * Mathf.Rad2Deg) * Mathf.Deg2Rad * t;

        /// <summary>fb/lateperf: set while <see cref="DrawCasualties"/> places a settled body (no shadow, see there).</summary>
        bool bodyAtRest;

        void DrawCasualties(float time, WorldModel world, Vector3 focus, float distance)
        {
            BodiesDrawn = 0;
            if ((ProbeSkip & 4) != 0) return;   // fb/lateperf2: -perf-probe "nobodies"
            if (distance > (PerfFlags.OffDeaths ? OperationalDistance : StrategicDistance) || casualtySerial == 0) return;
            bool tactical = distance <= OperationalDistance;
            // from the operational zoom out the field thins (by seed, the same bodies stay) so it reads without clutter
            float thin = Mathf.SmoothStep(0f, .7f, (distance - OperationalDistance) / (StrategicDistance - OperationalDistance));
            float reach = PerfFlags.OffDeaths ? 30f : Mathf.Max(30f, distance * 2.4f), reach2 = reach * reach;
            int budget = PerfFlags.OffDeaths ? 96 : Mathf.Clamp(CasualtyBudget, 0, CasualtyCapacity), fade = Mathf.Max(1, budget / 10);
            float lifetime = PerfFlags.OffDeaths ? 22f : CasualtyLife;
            var view = world.View;
            int n = world.Grid.N;
            bool cull = Camera.main != null && !PerfFlags.LegacyUnitCull;
            povArmsDraw = false;
            int count = Math.Min(casualtySerial, CasualtyCapacity);
            for (int ci = 0; ci < count; ci++)
            {
                ref var c = ref casualties[ci];
                int rank = casualtySerial - 1 - c.Serial;
                if (rank >= budget || c.Epoch != world.Epoch) continue;
                float life = time - c.At;
                if (life > lifetime || life < -1f) continue;
                if (thin > 0f && c.Seed < thin) continue;
                // fb/firelook: a burning runner is drawn where his run has carried him (UnitRenderer.BurnDeath.cs)
                var bodyAt = c.Point;
                if (c.Burn == BurnRunner) { var off = BurnTravel(c, life * c.Rate, out _); bodyAt.x += off.x; bodyAt.z += off.y; }
                float dx = world.Grid.DxWrap(focus.x, bodyAt.x), dz = bodyAt.z - focus.z;
                if (dx * dx + dz * dz > reach2) continue;
                float drawX = focus.x + dx;
                if (cull && c.CachedAt != int.MinValue)
                {
                    var wp = new Vector3(drawX, c.Y, -bodyAt.z);
                    bool inView = true;
                    for (int k = 0; k < 6 && inView; k++) inView = viewPlanes[k].GetDistanceToPoint(wp) > -.4f;
                    if (!inView) continue;
                }
                // oldest first: past the budget's last tenth they sink, and every body sinks at the end of its time
                float sink = Mathf.Max(Mathf.Clamp01((life - (lifetime - Mathf.Min(CasualtySink, lifetime * .15f))) / Mathf.Min(CasualtySink, lifetime * .15f)), rank > budget - fade ? (rank - (budget - fade)) / (float)fade : 0f);
                if (sink >= 1f) continue;
                BodiesDrawn++;
                const float scale = .069f;
                var rig = RigFor(c.Torso, out int role);
                if (rig == null || soldiers[role] == null) { DrawProcedural(ref c, world, life, sink, scale); continue; }
                var clip = (SoldierRig.Clip)c.Clip;
                float age = life * c.Rate, dur = rig.Duration(clip);
                // fb/firelook: a burning death's own pose, timing and char (UnitRenderer.BurnDeath.cs)
                bool burning = c.Burn != BurnNone;
                float bFacing = 0f, bDown = 0f, bA = 0f, bB = 0f, bW = 0f; bool bUpper = false;
                if (burning)
                {
                    var bp = c.Point;
                    BurnPose(ref c, rig, age, ref bp, out bFacing, out bDown, out bA, out bB, out bW, out bUpper, out float settleAge);
                    dur = settleAge;
                }
                bool settled = age > dur + .05f, still = age > dur + 2.05f && sink <= 0f && (!burning || life > BurnCharSeconds + .5f);
                // fb/lateperf (2026-12-27): a body at rest lies flat, its shadow hidden under itself, so it goes to the batch's
                // no-shadow half: late game the thousands of bodies drew again into every shadow cascade (the units' share
                // of the triangles grew tenfold over a long match)
                bodyAtRest = settled && !PerfFlags.LegacyBodyShadows;
                if (still && c.InstOk && c.InstX == drawX && ((frameNo + c.Serial) & 127) != 0)
                {
                    figureTeam = c.Burn != BurnNone ? Charred(c.Team, BurnChar(life)) : c.Team;   // fb/firelook
                    if (tactical) PlaceRigged(role, c.Inst, c.InstPos, c.Rot, new float3(scale, scale * c.Scale, scale), c.InstFrame, 0f, 0f, false);
                    else (bodyAtRest ? soldiers[role].FarHalf() : soldiers[role]).Add(c.Inst);
                    continue;
                }
                float y;
                quaternion bodyRot;
                if (settled && c.CachedAt != int.MinValue && ((frameNo + c.Serial) & 127) != 0) { bodyRot = c.Rot; y = c.Y; }
                else
                {
                    float facing = burning ? bFacing : TurnTo(c.From, c.Facing, Mathf.SmoothStep(0f, 1f, age / .3f));
                    // lying along the slope as he goes down (UnitRenderer.Posture.cs LieCore; prone-fix 2026-12-13)
                    float down = LegacyPosture ? 0f : burning ? bDown : Mathf.SmoothStep(0, 1, age / Mathf.Max(.1f, dur * .7f));
                    bodyRot = LieOnSurface(view, n, bodyAt.x, bodyAt.z, facing, scale, down, out y);
                    if (settled) { c.Rot = bodyRot; c.CachedAt = frameNo; }
                    c.Y = y;   // also the cull point
                }
                // settled a little into soft ground, then down out of sight at the end
                float bed = Mathf.SmoothStep(0f, 1f, (age - dur) / 2f) * .0018f;
                var at = MapSpace.W(new float3(drawX, y - bed - sink * .045f, bodyAt.z));
                var scale3 = new float3(scale, scale * c.Scale, scale);
                float frameA, frameB = 0f, weight = 0f;
                bool upper = false;
                if (age < 0f)
                {
                    // the beat before he goes: struck, in the pose he last showed
                    frameA = c.FromFrame >= 0f ? c.FromFrame : rig.Frame(SoldierRig.Clip.Aim, 0f);
                    // fb/infantryanim: the flinch of his own stance, played so it ends on the stance as he starts to fall (the old one
                    // held the standing aim: a kneeling or prone man's torso rose to standing height for the beat)
                    frameB = PerfFlags.OffInfantryAnim ? rig.Frame(SoldierRig.Clip.Flinch, life + 1f) : rig.Frame(rig.FlinchFor(frameA), FlinchLength + life); weight = .8f; upper = true;
                }
                else if (burning) { frameA = bA; frameB = bB; weight = bW; upper = bUpper; }
                else
                {
                    frameA = rig.Frame(clip, age);
                    if (c.FromFrame >= 0f && age < .2f) { frameB = c.FromFrame; float w = 1f - age / .2f; weight = w * w * (3f - 2f * w); }
                }
                float charK = burning ? BurnChar(life) : 0f;
                if (burning) BurnFlames(c, new float3(drawX, y, bodyAt.z), life, settled ? 1f : bDown, bFacing, distance);
                var fallen = InstanceData.TRS(at, bodyRot, scale3, SoldierRig.Blend(burning ? Charred(c.Color.xyz, charK) : c.Color.xyz, frameA, frameB, weight, upper));
                if (still && settled) { c.Inst = fallen; c.InstPos = at; c.InstFrame = frameA; c.InstX = drawX; c.InstOk = true; }
                figureTeam = burning ? Charred(c.Team, charK) : c.Team;
                if (tactical) PlaceRigged(role, fallen, at, bodyRot, scale3, frameA, frameB, weight, upper);
                else (bodyAtRest ? soldiers[role].FarHalf() : soldiers[role]).Add(fallen);   // operational zoom: the body alone (the team gear is a pixel there)
            }
            bodyAtRest = false;
        }

        /// <summary>No baked rig: the knees give first, then the body topples (accelerating, like a falling weight) backward
        /// or forward, settles with a small bounce and stays.</summary>
        void DrawProcedural(ref Casualty c, WorldModel world, float age, float sink, float scale)
        {
            if (age < 0f) age = 0f;
            float seed = c.Seed;
            float dir = seed < .6f ? -1f : 1f;   // most fall back, away from the fire
            float buckle = Mathf.SmoothStep(0, 1, age / .25f);
            float t = Mathf.Clamp01((age - .12f) / .55f);
            float fall = t * t;
            float settle = age - .67f;
            float bounce = settle > 0 ? Mathf.Exp(-settle * 9f) * Mathf.Sin(settle * 22f) * .06f : 0f;
            var rot = quaternion.EulerZXY(dir * (fall * 1.48f - bounce), MapSpace.Yaw(c.Facing + (seed - .5f) * .9f), (seed - .5f) * .5f * fall);
            float drop = buckle * (1f - fall) * .14f * scale;
            var root = MapSpace.W(new float3(c.Point.x, world.GroundHeight(c.Point.x, c.Point.z) + fall * .015f - drop - sink * .03f, c.Point.z));
            DetailPart(c.Torso, root, rot, scale, c.Color);
            float knees = buckle * (1f - .75f * fall);
            for (int side = -1; side <= 1; side += 2)
            {
                var hip = root + math.rotate(rot, new float3(side * .072f, .454f, 0) * scale);
                var thigh = math.mul(rot, quaternion.EulerZXY(-knees * .7f, 0, side * fall * .12f));
                DetailPart(Detail.Thigh, hip, thigh, scale, c.Color);
                DetailPart(Detail.Shin, hip + math.rotate(thigh, new float3(0, -.245f, 0) * scale), math.mul(thigh, quaternion.RotateX(knees * 1.1f)), scale, c.Color);
                var shoulder = root + math.rotate(rot, new float3(side * .161f, .715f, .01f) * scale);
                // arms fly out as the body goes over, then lie loose
                float fling = Mathf.Sin(t * math.PI) * .9f + fall * .3f;
                var upperArm = math.mul(rot, quaternion.EulerZXY(dir * fling * (.6f + .4f * seed), 0, side * (.25f + fall * .4f)));
                DetailPart(Detail.UpperArm, shoulder, upperArm, scale, c.Color);
                DetailPart(Detail.Forearm, shoulder + math.rotate(upperArm, new float3(0, -.155f, 0) * scale), math.mul(upperArm, quaternion.RotateX(-.5f * buckle)), scale, c.Color);
            }
        }
    }
}
