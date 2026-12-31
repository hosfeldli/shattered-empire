using SE.Runtime.Rendering;
using Unity.Mathematics;
using UnityEngine;
using UnityEngine.Rendering;

namespace SE.Runtime.Effects
{
    /// <summary>
    /// Trees going over: knocked down in a wave by a strategic shock front (feedback 2026-12-18 R15), or pushed over by a heavy
    /// hull (fb/forestdrive). When a warhead bursts the client hides the standing trees in the front's reach
    /// (GameBootstrap.KnockTrees, sticky TreeScars) and stands a proxy tree in their place for each. A proxy stays upright until
    /// the front reaches it (the client front's own law: radius = far * sqrt(age / duration), EffectsRenderer.TerrainShock),
    /// then falls away from ground zero, accelerating, rocks once and lies there; later it sinks out (after a blast the server's
    /// felled-timber rows, wildfire.js 'bn', drawn by the terrain chunk job as lying trunks, take over).
    /// fb/treepass (2026-12-30): a tree a hull pushes over is the very instance that stood there (model, turn, size, colour, snow,
    /// charred or bare), in the frame the chunk stops drawing it, with the same detail levels and shadow, so nothing pops. It
    /// turns about its foot with crown and trunk together, comes to rest along the slope it falls on, propped a little by its
    /// crown, which is pressed together on the ground side. Bounded: <see cref="MaxFalling"/> proxies, one instanced batch per kind
    /// rebuilt per frame only while any proxy lives; nothing allocated after the first.
    /// </summary>
    public sealed partial class EffectsRenderer
    {
        const int MaxFalling = 3000, FallKinds = 4;
        const float FallTime = 1.35f, FallLie = 9f, FallSink = 4f, FallLo = 13f, FallShadow = 36f;

        struct FallingTree { public InstanceData I; public float3 P; public float Start, Angle, Lie, Rest, Prop, Length, Crush; public int Kind; public bool Dusted, Landed; }
        readonly FallingTree[] falling = new FallingTree[MaxFalling];
        int fallingCount;
        float fallingClock;
        InstanceBatch[] fallBatches;
        /// <summary>The high and low model of a tree batch (TerrainRenderer.TreeModel).</summary>
        public delegate void TreeModelOf(int species, out Mesh hi, out Mesh lo);
        public TreeModelOf TreeModel;
        /// <summary>Diagnostics: trees going over or lying.</summary>
        public int FallenTrees => fallingCount;
        // per kind (0 broadleaf or birch, 1 conifer, 2 oak, 3 poplar): how far its crown props the trunk off the ground (radians),
        // how much of its width is left on the ground side when it lies, the crown's radius over the tree's width scale
        static readonly float[] FallProp = { .13f, .10f, .17f, .06f }, FallPress = { .60f, .66f, .56f, .74f }, FallCrown = { .38f, .30f, .48f, .20f };

        /// <summary>
        /// Stand a proxy tree at map point p (ground height) that falls toward map angle `angle` (radians, from +x toward
        /// +z, away from ground zero) once the front reaches it, `delay` seconds from now.
        /// </summary>
        public void FallTree(float3 p, float angle, float delay, float scale, bool conifer, float4 color) =>
            FallTree(InstanceData.TRS(MapSpace.W(p), R() * 6.283f, new float3(scale, scale * (.9f + R() * .35f), scale), color), conifer ? 1 : 0, p, angle + (R() - .5f) * .35f, delay, FallLie);

        /// <summary>fb/treepass: the instance `inst` of batch `species`, rooted at map point p, goes over toward `angle` after `delay` s and lies for `lie` s.</summary>
        public void FallTree(in InstanceData inst, int species, float3 p, float angle, float delay, float lie)
        {
            if (fallingCount >= MaxFalling) return;
            species = math.clamp(species, 0, FallKinds - 1);
            // where it comes to rest: along the ground in the direction of the fall, its crown a little up (a burnt or bare crown gives way)
            float height = math.sqrt(inst.Row0.y * inst.Row0.y + inst.Row1.y * inst.Row1.y + inst.Row2.y * inst.Row2.y);
            float2 dir = new float2(math.cos(angle), math.sin(angle));
            float reach = math.max(.05f, height * .8f), slope = 0f;
            if (GroundAt != null) slope = math.clamp(math.atan2(GroundAt(p.x + dir.x * reach, p.z + dir.y * reach) - GroundAt(p.x, p.z), reach), -.6f, .6f);
            bool thin = inst.Color.w < -.5f || inst.Color.w > 50f;
            falling[fallingCount++] = new FallingTree
            {
                I = inst, P = p, Start = fallingClock + delay, Angle = angle, Lie = lie, Kind = species,
                Rest = math.PI * .5f - slope, Prop = FallProp[species] * (thin ? .5f : 1f), Length = height * .92f,
            };
        }

        /// <summary>fb/treepass: a hull of radius r drives over map point (x, z): a felled tree there is pressed to the ground under it, for good.</summary>
        public void CrushFallen(float x, float z, float r, float dt)
        {
            for (int i = 0; i < fallingCount; i++)
            {
                ref var f = ref falling[i];
                if (!f.Landed || f.Crush >= 1f) continue;
                float dx = x - f.P.x, dz = z - f.P.z, reach = f.Length + r;
                if (dx > reach || dx < -reach || dz > reach || dz < -reach) continue;
                math.sincos(f.Angle, out float s, out float c);
                float along = math.clamp(dx * c + dz * s, .1f * f.Length, f.Length);   // the nearest point of the stem
                dx -= c * along; dz -= s * along;
                if (dx * dx + dz * dz < r * r) f.Crush = math.min(1f, f.Crush + dt * 4f);
            }
        }

        /// <summary>Seconds after the burst before the front of the shock in `slot` reaches distance d (0 when unknown).</summary>
        public float ShockArrival(int slot, float d)
        {
            if (slot < 0 || slot >= ShockLimit) return 0f;
            ref var s = ref shocks[slot];
            if (s.Far <= 0f) return 0f;
            float k = math.saturate(d / s.Far);
            return s.Duration * k * k;
        }

        /// <summary>How far over (0 upright, 1 at rest) a tree is `age` seconds into its fall: slow off the stump, gathering speed, one small rock on landing.</summary>
        static float FallCurve(float age)
        {
            if (age <= 0f) return 0f;
            float u = age / FallTime;
            if (u < 1f) return .12f * u * u + .88f * u * u * u * u;
            float b = age - FallTime;
            return 1f - .045f * math.exp(-5f * b) * math.abs(math.sin(b * 9f));
        }

        void UpdateFallingTrees(float dt)
        {
            fallingClock += dt;
            if (fallingCount == 0 && (fallBatches == null || FallDrawn() == 0)) return;
            if (fallBatches != null && fallingCount > 0 && TreeModel != null)
            {
                // the map's look changed since (a boreal map's broadleaf is the birch): its own models again
                TreeModel(0, out var now, out _);
                if (now != null && fallBatches[0].Mesh != now) DisposeFallingTrees();
            }
            if (fallBatches == null)
            {
                var big = new Bounds(Vector3.zero, Vector3.one * 1e5f);
                fallBatches = new InstanceBatch[FallKinds];
                for (int k = 0; k < FallKinds; k++)
                {
                    Mesh hi = null, lo = null;
                    TreeModel?.Invoke(k, out hi, out lo);
                    hi = hi != null ? hi : k == 1 ? MeshKit.Conifer : MeshKit.Deciduous;
                    fallBatches[k] = new InstanceBatch(hi, RenderResources.TreeFoliage, 64)
                    {
                        Bounds = big, Buffering = 3, GpuCull = true, GpuMinCount = 1, Lods = new[] { lo != null ? lo : hi }, LodDistances = new[] { FallLo }, NoShadowDistance = FallShadow,
                    };
                }
            }
            for (int k = 0; k < FallKinds; k++)
            {
                fallBatches[k].Clear();
                fallBatches[k].LodFade = PerfFlags.OffTreeFade ? 0f : .03f;   // as the standing trees (TerrainRenderer.Trees.cs)
                fallBatches[k].Shadows = fallingCount <= 400 && !PerfFlags.OffTreeShadows ? ShadowCastingMode.On : ShadowCastingMode.Off;   // a whole wood blown down: without
            }
            int keep = 0;
            for (int i = 0; i < fallingCount; i++)
            {
                var f = falling[i];
                float age = fallingClock - f.Start;
                if (age > FallTime + f.Lie + FallSink) continue;
                float over = FallCurve(age);
                var o = new float3(math.cos(f.Angle), 0, math.sin(f.Angle));
                float width = math.sqrt(f.I.Row0.x * f.I.Row0.x + f.I.Row1.x * f.I.Row1.x + f.I.Row2.x * f.I.Row2.x);
                if (age > 0f && !f.Dusted && Intensity >= .4f && f.Lie <= FallLie)
                {
                    f.Dusted = true;
                    Emit(f.P + o * .2f * width + new float3(0, .05f, 0), o * .5f + new float3(0, .08f, 0), .12f * width + .05f, .4f, 1.6f + R(),
                        new float3(.56f, .52f, .45f), new float3(.66f, .63f, .58f), .35f, false, 0, 1.4f, .02f);
                }
                if (age > FallTime && !f.Landed)
                {
                    // the crown hits the ground: a little dust along it
                    f.Landed = true;
                    if (Intensity >= .4f && f.Lie > FallLie)
                        for (int k = 0; k < 2; k++)
                            Emit(f.P + o * (.35f + .3f * k) * width + new float3(0, .03f, 0), new float3((R() - .5f) * .25f, .05f, (R() - .5f) * .25f), .10f * width + .03f, .25f, 1.2f + R() * .6f,
                                new float3(.50f, .46f, .39f), new float3(.62f, .59f, .53f), .22f, false, 0, 1.4f, .02f);
                }
                float land = math.smoothstep(.80f, 1.12f, age / FallTime), gone = math.smoothstep(0f, 1f, math.saturate((age - FallTime - f.Lie) / FallSink));
                float sink = gone * (FallCrown[f.Kind] * width + .05f);
                fallBatches[f.Kind].Add(Tipped(f.I, f.Angle, (f.Rest - f.Prop * (1f - .8f * f.Crush)) * over, math.lerp(1f, FallPress[f.Kind] * (1f - .6f * f.Crush), land), sink));
                falling[keep++] = f;
            }
            fallingCount = keep;
        }

        /// <summary>An instance tipped over by `tilt` radians toward map angle `angle` about its foot; press: how much of its width is
        /// left along the fall (which is up and down once it lies), sink: lowered into the ground.</summary>
        static InstanceData Tipped(in InstanceData d, float angle, float tilt, float press, float sink)
        {
            var dir = new float3(math.cos(angle), 0, -math.sin(angle));   // map (cos, sin) in Unity space
            var turn = new float3x3(quaternion.AxisAngle(math.cross(new float3(0, 1, 0), dir), tilt));
            var m = new float3x3(d.Row0.xyz, d.Row1.xyz, d.Row2.xyz);   // the rows as columns
            m = math.transpose(m);
            // pressed along the fall before it turns: dir ends up pointing into the ground
            var k = float3x3.identity;
            float q = 1f - press;
            k.c0 -= dir * (dir.x * q); k.c1 -= dir * (dir.y * q); k.c2 -= dir * (dir.z * q);
            m = math.mul(turn, math.mul(k, m));
            return new InstanceData
            {
                Row0 = new float4(m.c0.x, m.c1.x, m.c2.x, d.Row0.w), Row1 = new float4(m.c0.y, m.c1.y, m.c2.y, d.Row1.w - sink), Row2 = new float4(m.c0.z, m.c1.z, m.c2.z, d.Row2.w), Color = d.Color,
            };
        }

        int FallDrawn() { int n = 0; foreach (var b in fallBatches) n += b.Count; return n; }

        void DrawFallingTrees(WrapImages images)
        {
            if (fallBatches == null) return;
            foreach (var b in fallBatches) if (b.Count > 0) b.DrawImages(images);
        }

        void ClearFallingTrees() { fallingCount = 0; DisposeFallingTrees(); }   // another map: another look, other models

        void DisposeFallingTrees() { if (fallBatches != null) foreach (var b in fallBatches) b.Dispose(); fallBatches = null; }
    }
}
