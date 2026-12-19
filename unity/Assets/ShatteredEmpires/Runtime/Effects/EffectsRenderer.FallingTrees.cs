using SE.Runtime.Rendering;
using Unity.Mathematics;
using UnityEngine;
using UnityEngine.Rendering;

namespace SE.Runtime.Effects
{
    /// <summary>
    /// Trees knocked down by a strategic shock front, tipping over in a wave (feedback 2026-12-18 R15). When a warhead
    /// bursts the client hides the standing trees in the front's reach (GameBootstrap.KnockTrees, sticky TreeScars) and
    /// stands a proxy tree in their place for each. A proxy stays upright until the front reaches it (the client front's
    /// own law: radius = far * sqrt(age / duration), EffectsRenderer.TerrainShock), then falls away from ground zero,
    /// accelerating, bounces once and lies there; a few seconds later it sinks out as the server's felled-timber rows
    /// (wildfire.js 'bn', drawn by the terrain chunk job as lying trunks) take over. The front throws a dust puff off
    /// each tree as it goes over. Bounded: <see cref="MaxFalling"/> proxies, two instanced batches rebuilt per frame
    /// only while any proxy lives; nothing allocated after the first blast.
    /// </summary>
    public sealed partial class EffectsRenderer
    {
        const int MaxFalling = 3000;
        const float FallTime = 1.1f, FallLie = 9f, FallSink = 3f;

        struct FallingTree { public float3 P; public float Yaw, Scale, Height, Start, Angle; public float4 Color; public bool Conifer, Dusted; }
        readonly FallingTree[] falling = new FallingTree[MaxFalling];
        int fallingCount;
        float fallingClock;
        InstanceBatch fallConifer, fallBroadleaf;

        /// <summary>
        /// Stand a proxy tree at map point p (ground height) that falls toward map angle `angle` (radians, from +x toward
        /// +z, away from ground zero) once the front reaches it, `delay` seconds from now.
        /// </summary>
        public void FallTree(float3 p, float angle, float delay, float scale, bool conifer, float4 color)
        {
            if (fallingCount >= MaxFalling) return;
            falling[fallingCount++] = new FallingTree
            {
                P = p, Yaw = R() * 6.283f, Scale = scale, Height = .9f + R() * .35f, Start = fallingClock + delay, Angle = angle + (R() - .5f) * .35f,
                Color = color, Conifer = conifer,
            };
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

        void UpdateFallingTrees(float dt)
        {
            fallingClock += dt;
            if (fallingCount == 0 && (fallConifer == null || fallConifer.Count == 0)) return;
            if (fallConifer == null)
            {
                var big = new Bounds(Vector3.zero, Vector3.one * 1e5f);
                fallConifer = new InstanceBatch(MeshKit.Conifer, RenderResources.TreeFoliage, 512) { Bounds = big, Shadows = ShadowCastingMode.Off };
                fallBroadleaf = new InstanceBatch(MeshKit.Deciduous, RenderResources.TreeFoliage, 512) { Bounds = big, Shadows = ShadowCastingMode.Off };
            }
            fallConifer.Clear(); fallBroadleaf.Clear();
            int keep = 0;
            for (int i = 0; i < fallingCount; i++)
            {
                var f = falling[i];
                float age = fallingClock - f.Start;
                if (age > FallTime + FallLie + FallSink) continue;
                // tip: accelerating fall over FallTime, a small bounce at the end; then lying, then sinking out
                float tip = 0f;
                if (age > 0f)
                {
                    float u = math.saturate(age / FallTime);
                    tip = u * u * 1.5f;
                    if (u >= 1f) { float b = math.saturate((age - FallTime) / .35f); tip = 1.5f - .06f * math.sin(b * math.PI); }
                    if (!f.Dusted && Intensity >= .4f)
                    {
                        f.Dusted = true;
                        var o = new float3(math.cos(f.Angle), 0, math.sin(f.Angle));
                        Emit(f.P + o * .2f * f.Scale + new float3(0, .05f, 0), o * .5f + new float3(0, .08f, 0), .12f * f.Scale + .05f, .4f, 1.6f + R(),
                            new float3(.56f, .52f, .45f), new float3(.66f, .63f, .58f), .35f, false, 0, 1.4f, .02f);
                    }
                }
                float sink = math.saturate((age - FallTime - FallLie) / FallSink) * .25f * f.Scale;
                var dir = new float3(math.cos(f.Angle), 0, -math.sin(f.Angle));   // map (cos, sin) in Unity space
                var axis = math.normalize(math.cross(new float3(0, 1, 0), dir));
                var q = math.mul(quaternion.AxisAngle(axis, math.min(tip, 1.5f)), quaternion.RotateY(f.Yaw));
                var inst = InstanceData.TRS(MapSpace.W(f.P - new float3(0, sink, 0)), q, new float3(f.Scale, f.Scale * f.Height, f.Scale), f.Color);
                if (f.Conifer) fallConifer.Add(inst); else fallBroadleaf.Add(inst);
                falling[keep++] = f;
            }
            fallingCount = keep;
        }

        void DrawFallingTrees(WrapImages images)
        {
            if (fallConifer == null) return;
            if (fallConifer.Count > 0) fallConifer.DrawImages(images);
            if (fallBroadleaf.Count > 0) fallBroadleaf.DrawImages(images);
        }

        void ClearFallingTrees() { fallingCount = 0; fallConifer?.Clear(); fallBroadleaf?.Clear(); }

        void DisposeFallingTrees() { fallConifer?.Dispose(); fallBroadleaf?.Dispose(); }
    }
}
