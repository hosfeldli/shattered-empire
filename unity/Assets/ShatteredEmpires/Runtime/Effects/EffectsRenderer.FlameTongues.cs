using SE.Runtime.Rendering;
using Unity.Mathematics;
using UnityEngine;

namespace SE.Runtime.Effects
{
    /// <summary>
    /// fb/firelook (2026-12-29, redirect A: "the problem is the flat cards themselves"): flame tongues as instanced 3D shells.
    /// Every flame the emitters ask for (wildfire, buildings, wrecks, burning men, napalm, the flamer's jet and landing fire)
    /// goes to <see cref="EmitTongue"/> instead of a camera-facing card while the view is closer than
    /// <see cref="TongueFarDistance"/>: the same particle record in its own GPU ring, drawn as a low-poly teardrop lathe
    /// (<see cref="TongueMesh"/>, 308 triangles) by SE/FlameTongue, rooted where it was born, bent by rising world-space
    /// noise and the wind, and shaded by its optical depth from the view angle, so it has thickness and no card edge from
    /// straight above, from the side or orbiting. Far out the cards stay (flatness cannot be seen there, and they are
    /// cheaper), and the far-zoom wildfire cards (FireFar) are always cards. One draw for every tongue; nothing per fire.
    /// -perf-off flametongue: the cards at every zoom.
    /// </summary>
    public sealed partial class EffectsRenderer
    {
        /// <summary>Past this camera distance new flames are cards.</summary>
        const float TongueFarDistance = 70f;
        readonly ParticleRing tongueRing = new ParticleRing(8192);
        Material tongueMaterial;
        Mesh tongueMesh;
        bool tongueTried, tongueCardOnly;

        /// <summary>New flames this frame are 3D tongues (false: cards).</summary>
        bool TonguesOn => !PerfFlags.OffFlameTongue && !tongueCardOnly && ViewDistance < TongueFarDistance && EnsureTongues();

        bool EnsureTongues()
        {
            if (!tongueTried)
            {
                tongueTried = true;
                var sh = Resources.Load<Shader>("Shaders/FlameTongue");
                if (sh != null && sh.isSupported)
                {
                    tongueMaterial = new Material(sh) { name = "SE flame tongues" };
                    tongueMesh = TongueMesh();
                }
            }
            return tongueMaterial != null;
        }

        /// <summary>A teardrop lathe: 14 sides, 12 rings packed toward the full foot, closed at root and tip (uv: x around, y up).</summary>
        static Mesh TongueMesh()
        {
            const int sides = 14, rings = 12;
            var verts = new Vector3[(sides + 1) * rings];
            var uvs = new Vector2[verts.Length];
            for (int r = 0; r < rings; r++)
            {
                float v = math.pow(r / (float)(rings - 1), 1.25f);
                for (int s = 0; s <= sides; s++)
                {
                    float a = s / (float)sides;
                    verts[r * (sides + 1) + s] = new Vector3(math.cos(a * 6.2832f), v, math.sin(a * 6.2832f));
                    uvs[r * (sides + 1) + s] = new Vector2(a, v);
                }
            }
            var tris = new int[sides * (rings - 1) * 6];
            int t = 0;
            for (int r = 0; r < rings - 1; r++)
                for (int s = 0; s < sides; s++)
                {
                    int i0 = r * (sides + 1) + s, i1 = i0 + 1, i2 = i0 + sides + 1, i3 = i2 + 1;
                    tris[t++] = i0; tris[t++] = i2; tris[t++] = i1;
                    tris[t++] = i1; tris[t++] = i2; tris[t++] = i3;
                }
            var m = new Mesh { name = "SE flame tongue" };
            m.vertices = verts; m.uv = uvs; m.triangles = tris;
            m.bounds = new Bounds(Vector3.zero, Vector3.one * 1e5f);
            return m;
        }

        /// <summary>A 3D flame tongue (map units; the flipbook emit's parameters). body: the alpha flame body (cooler, more
        /// opaque, a sooty top) rather than the hot core.</summary>
        void EmitTongue(float3 mapPos, float3 mapVel, float size, float grow, float life, float alpha, float heat, float drag, float rise, bool body)
        {
            if (life <= 0f) return;
            float born = fxClock + emitDelay;
            var g = new ParticleGpu
            {
                PosBirth = new float4(MapSpace.W(mapPos), born),
                VelLife = new float4(MapSpace.W(mapVel), life),
                Color0 = new float4(1, 1, 1, alpha),
                Color1 = new float4(1, 1, 1, Flame),
                Motion = new float4(size, grow, drag, rise),
                Spin = new float4(0, 0, R() * 100f, heat),
                Stretch = new float4(0, 0, 0, body ? 16 : 0),
            };
            if (!tongueRing.Write(g, born + life)) Skipped++;
        }

        void TickTongues()
        {
            tongueRing.Retire(fxClock);
        }

        void DrawTongues(Bounds bounds)
        {
            if (tongueMaterial == null || tongueRing.Window == 0) return;
            tongueRing.Draw(tongueMaterial, fxClock, bounds, tongueMesh);
        }

        void DisposeTongues()
        {
            tongueRing.Dispose();
            if (tongueMaterial != null) Object.Destroy(tongueMaterial);
            if (tongueMesh != null) Object.Destroy(tongueMesh);
        }
    }
}
