using Unity.Mathematics;

namespace SE.Runtime.Military
{
    /// <summary>
    /// Motion pass (docs/art/MOTION.md, 2026-12-12): loose squads. The server moves one point per squad; where each man
    /// stands around it is presentation. The old places were a stamped double file (moving) or an even double line
    /// (fighting), rotated rigidly with the squad's heading, so a squad swung round its centre like a tray. Now:
    ///  - each man has his own spacing, side and depth in the file (traits), and a slow wander about that place (two
    ///    sine drifts of his own period), so the file breathes instead of marching in step;
    ///  - halted at ease the squad loosens into an irregular knot rather than holding the file;
    ///  - the men behind the centre take the heading the squad had when it was where they are now (a 1.75 s heading
    ///    trail per squad), so a column bends round a corner and snakes after its lead instead of pivoting.
    /// Shared by AddSquad (UnitRenderer.cs) and the Burst SquadJob (UnitRenderer.Emit.cs): plain static arithmetic only.
    /// Cost: a few sines per man, 9 floats per squad.
    /// </summary>
    public sealed partial class UnitRenderer
    {
        const int TrailLen = 8;
        const float TrailStepSeconds = .25f;
        float[] trailYaw = new float[0], trailAt = new float[0];

        static float TraitS(int seed, int k) => TraitD(seed, k);   // fb/squadjob: the double sine (as Mono runs math.sin(float)), exact in Burst too

        /// <summary>
        /// Man f's place in the squad's frame (x: right, y: forward, map units at operational scale 1).
        /// spread: 0 file .. 1 firing line; settle: 0 moving .. 1 halted at ease (loose knot).
        /// </summary>
        static float2 SquadSlot(int f, int figures, int id, float spread, float settle, float time, float reach)
        {
            int seed = id * 31 + f * 7;
            float ta = TraitS(seed, 40), tb = TraitS(seed, 41), tc = TraitS(seed, 42), td = TraitS(seed, 43);
            int rows = (figures + 1) / 2;
            // the file: alternating sides at uneven offsets, uneven gaps between the men
            float rowGap = math.min(.122f, 2f * (reach - .06f) / math.max(1, rows - 1));
            float along = ((rows - 1) * .5f - f / 2) * rowGap + (ta - .5f) * rowGap * .5f;
            float side = (f % 2 == 0 ? -1f : 1f) * (.03f + .05f * tb);
            var file = new float2(side, along);
            // the firing line: uneven intervals and depth, men picking their own spots; in contact (a wider reach,
            // SquadReach) the line opens out to 3-4 m intervals and staggers deeper
            float colGap = math.min(.11f, 2f * (reach - .045f) / math.max(1, figures - 1));
            float depth = .075f * math.max(1f, reach / SquadRingReach);
            var line = new float2((f - (figures - 1) * .5f) * colGap + (tc - .5f) * colGap * .55f, (td - .5f) * depth);
            // at ease: an irregular knot (a jittered golden-angle disc)
            float r = reach * .6f * math.sqrt((f + .5f) / math.max(1, figures)) * (.75f + .45f * ta);
            float a = f * 2.39996f + (id % 97) * .37f + tb * 1.3f;
            var knot = new float2(math.sin(a) * r, math.cos(a) * r * .85f);
            var o = math.lerp(math.lerp(file, knot, settle * (1f - spread)), line, spread);
            // his own slow wander about the place (less in a firing line: he has picked his spot)
            float wander = 1f - .6f * spread;
            o.x += .02f * wander * math.sin(time * (.35f + .3f * tc) + ta * 6.2832f);
            o.y += .016f * wander * math.sin(time * (.25f + .25f * td) + tb * 6.2832f);
            return o;
        }

        /// <summary>The reach of a squad's men in contact (motion pass 3): a full squad fans out past its team ring.</summary>
        const float CombatReach = .40f;

        /// <summary>
        /// How far a squad's men may stand from its point: the team ring's reach on the move and at ease, opening toward
        /// <see cref="CombatReach"/> as the squad deploys to fight (spread) and goes to ground under fire (cover), so a
        /// squad in contact spreads to 10-20 m instead of bunching inside its selection ring. Both inputs are eased, so the
        /// clamp never jumps. One-man units keep their own small reach. Shared by AddSquad and the Burst SquadJob.
        /// </summary>
        static float SquadReach(float ringReach, float spread, float cover)
            => ringReach < SquadRingReach - 1e-4f ? ringReach : math.lerp(ringReach, CombatReach, math.saturate(math.max(spread * .55f, cover)));

        /// <summary>Keep the squad's heading trail: a sample every TrailStepSeconds, newest first (reset: fill with the heading).</summary>
        static unsafe void TrailStep(float* ring, float* at, int slot, float facing, float time, bool reset)
        {
            float* r = ring + slot * TrailLen;
            if (reset || time - at[slot] > TrailStepSeconds * TrailLen || time < at[slot])
            {
                for (int k = 0; k < TrailLen; k++) r[k] = facing;
                at[slot] = time;
                return;
            }
            if (time - at[slot] < TrailStepSeconds) return;
            for (int k = TrailLen - 1; k > 0; k--) r[k] = r[k - 1];
            r[0] = facing;
            at[slot] = time;
        }

        /// <summary>The squad's heading <paramref name="delay"/> seconds ago (now: <paramref name="facing"/>).</summary>
        static unsafe float TrailFacing(float* ring, float* at, int slot, float facing, float time, float delay)
        {
            if (delay <= 0f) return facing;
            float* r = ring + slot * TrailLen;
            float age0 = math.max(0f, time - at[slot]);   // age of r[0]
            float prevAge = 0f, prev = facing;
            for (int k = 0; k < TrailLen; k++)
            {
                float age = age0 + k * TrailStepSeconds;
                if (delay <= age)
                {
                    float t = age > prevAge ? (delay - prevAge) / (age - prevAge) : 1f;
                    return prev + WrapAngle(r[k] - prev) * t;
                }
                prevAge = age; prev = r[k];
            }
            return prev;
        }

        static float WrapAngle(float d)
        {
            const float Tau = math.PI * 2f;
            d -= math.floor(d / Tau + .5f) * Tau;
            return d;
        }

        void EnsureFormation(int slots)
        {
            if (trailAt.Length >= slots) return;
            System.Array.Resize(ref trailAt, slots);
            System.Array.Resize(ref trailYaw, slots * TrailLen);
            // the avoidance entries: one per unit slot, then TreeCap tree trunks (see BuildAvoidance)
            System.Array.Resize(ref avoidNext, slots + TreeCap);
            System.Array.Resize(ref avoidRadius, slots + TreeCap); System.Array.Resize(ref avoidX, slots + TreeCap); System.Array.Resize(ref avoidZ, slots + TreeCap);
        }

        // ------------------------------------------------------------------ local avoidance (motion pass, round 2)
        // Men step round vehicles, other squads and tree trunks near their squad: a spatial hash of every ground unit's
        // drawn point and of the trees round the camera focus (cells AvoidCell across, built once a frame), from which each
        // squad gathers up to MaxObstacles discs once, and each man is pushed out of them.
        const float AvoidCell = .5f;
        const int AvoidBuckets = 4096, MaxObstacles = 12;
        int[] avoidHead = new int[AvoidBuckets], avoidNext = new int[0];
        float[] avoidRadius = new float[0], avoidX = new float[0], avoidZ = new float[0];

        static int AvoidBucket(int cx, int cz) => (int)((uint)(cx * 73856093 ^ cz * 19349663) % AvoidBuckets);

        // ------------------------------------------------------------------ trees (motion pass 3)
        // Tree trunks come from the terrain's built chunks (TerrainRenderer.TreePoints) round the camera focus, re-read
        // only when the terrain rebuilt trees or the focus moved a few units; each frame they go into the hash before the
        // units (so a squad's gather finds vehicles and squads first). Only where men are drawn as figures (not strategic).
        const int TreeCap = 8192;   // R12 (2026-12-18): woods are about twice as dense; the trunks round the focus still fit
        /// <summary>The terrain whose built trees men step round (set by GameBootstrap; null: no trees in the avoidance).</summary>
        public SE.Runtime.Landscape.TerrainRenderer Trees;
        readonly Unity.Mathematics.float3[] treePts = new Unity.Mathematics.float3[TreeCap];
        int treeCount, treeVersionSeen = -1;
        float treeAtX = float.NaN, treeAtZ, treeRadiusSeen;
        /// <summary>Diagnostics: tree trunks in the avoidance hash this frame.</summary>
        public int AvoidTrees => treeCount;

        void RefreshTrees(UnityEngine.Vector3 focus, float camDist, int level)
        {
            if (Trees == null || level == 0) { treeCount = 0; treeAtX = float.NaN; return; }
            float radius = math.clamp(camDist * .9f, 5f, 16f);
            float mx = focus.x - treeAtX, mz = focus.z - treeAtZ;
            if (Trees.TreeVersion == treeVersionSeen && !float.IsNaN(treeAtX) && mx * mx + mz * mz < 9f && math.abs(radius - treeRadiusSeen) < 2f) return;
            treeVersionSeen = Trees.TreeVersion; treeAtX = focus.x; treeAtZ = focus.z; treeRadiusSeen = radius;
            treeCount = Trees.TreePoints(focus.x, focus.z, radius + 1.5f, treePts);
        }

        /// <summary>Rebuild the avoidance hash (PassTwo prologue): the trees round the focus, then every drawn ground unit.</summary>
        void BuildAvoidance(SE.Core.Units.UnitStore store, UnityEngine.Vector3 focus, float camDist, int level)
        {
            System.Array.Fill(avoidHead, -1);
            int n = System.Math.Min(store.SlotCount, avoidNext.Length - TreeCap);
            RefreshTrees(focus, camDist, level);
            int treeBase = avoidNext.Length - TreeCap;
            for (int t = 0; t < treeCount; t++)
            {
                int e = treeBase + t;
                float x = treePts[t].x, z = treePts[t].y;
                avoidX[e] = x; avoidZ[e] = z; avoidRadius[e] = treePts[t].z;
                int b = AvoidBucket((int)math.floor(x / AvoidCell), (int)math.floor(z / AvoidCell));
                avoidNext[e] = avoidHead[b]; avoidHead[b] = e;
            }
            for (int s = 0; s < n; s++)
            {
                avoidNext[s] = -1; avoidRadius[s] = 0f;
                ref var u = ref store.Records[s];
                if (!u.InUse || ids[s] != u.Id || (u.Flags & GarrisonedFlag) != 0) continue;
                var k = kindOf[s];
                if (IsAir(k)) continue;
                // a vehicle's hull (half its length), a squad's core (other squads' men keep out of it)
                float r = IsFoot(k) ? .075f : k == Kind.Tank || k == Kind.AutoTank || k == Kind.SpGun ? .15f : k == Kind.Buggy ? .08f : .12f;
                avoidRadius[s] = r;
                avoidX[s] = IsFoot(k) ? sqX[s] : px[s]; avoidZ[s] = IsFoot(k) ? sqZ[s] : pz[s];
                float x = avoidX[s], z = avoidZ[s];
                int b = AvoidBucket((int)math.floor(x / AvoidCell), (int)math.floor(z / AvoidCell));
                avoidNext[s] = avoidHead[b]; avoidHead[b] = s;
            }
        }

        /// <summary>
        /// The obstacles around a squad at (x, z) (base image), relative to it: xy offset, z radius. Plain arithmetic over
        /// pinned arrays, shared by AddSquad and the Burst SquadJob.
        /// </summary>
        static unsafe int GatherObstacles(int self, float x, float z, int* head, int* next, float* radius, float* ox, float* oz, float period, bool wrap, float3* obs)
        {
            int count = 0, cx = (int)math.floor(x / AvoidCell), cz = (int)math.floor(z / AvoidCell);
            for (int ix = cx - 1; ix <= cx + 1; ix++)
                for (int iz = cz - 1; iz <= cz + 1; iz++)
                    for (int s = head[AvoidBucket(ix, iz)]; s >= 0 && count < MaxObstacles; s = next[s])
                    {
                        if (s == self || radius[s] <= 0f) continue;
                        float dx = ox[s] - x, dz = oz[s] - z;
                        if (wrap) dx -= period * math.round(dx / period);
                        if (dx * dx + dz * dz > .36f) continue;
                        obs[count++] = new float3(dx, dz, radius[s]);
                    }
            return count;
        }

        /// <summary>Push a man (offset rx, rz from his squad's point) out of the gathered obstacle discs, round the side he is on.</summary>
        static unsafe void AvoidObstacles(ref float rx, ref float rz, float3* obs, int count, int seed)
        {
            for (int k = 0; k < count; k++)
            {
                float dx = rx - obs[k].x, dz = rz - obs[k].y, r = obs[k].z + .012f;
                float d2 = dx * dx + dz * dz;
                if (d2 >= r * r) continue;
                if (d2 < 1e-8f) { float a = TraitS(seed, 45) * 6.2832f; dx = math.sin(a); dz = math.cos(a); d2 = 1f; }
                float d = math.sqrt(d2);
                rx = obs[k].x + dx / d * r; rz = obs[k].y + dz / d * r;
            }
        }
    }
}
