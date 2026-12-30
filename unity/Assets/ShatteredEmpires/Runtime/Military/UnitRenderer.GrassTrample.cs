using SE.Runtime.Rendering;
using Unity.Mathematics;
using UnityEngine;

namespace SE.Runtime.Military
{
    /// <summary>
    /// fb/grassgpu (2026-12-29): troops and vehicles press the GPU grass flat (Rendering/GrassField.cs trample buffer). Each
    /// ground unit drawn in detail inside the grass square stamps its footprint once a frame: a squad a soft disc of its ring,
    /// a vehicle its hull (a capsule along its heading, the grass pushed out and forward). Standing still keeps it flat;
    /// moving on leaves a trail that springs back over several seconds. Two fixed arrays, no allocation; GameBootstrap hands
    /// them to the grass field and clears the count. Off: -perf-off grasstrample.
    /// </summary>
    public sealed partial class UnitRenderer
    {
        public const int MaxGrassStamps = 2048;
        /// <summary>a: Unity xz centre, radius, strength; b: Unity xz heading, half length, push along the heading.</summary>
        public readonly Vector4[] GrassStampA = new Vector4[MaxGrassStamps], GrassStampB = new Vector4[MaxGrassStamps];
        public int GrassStampCount;
        /// <summary>The grass square (Unity x min, z min, x max, z max; empty: no stamps) and the world period (GameBootstrap).</summary>
        public Vector4 GrassRect;
        public float GrassPeriod;

        void GrassTrampleUnit(Kind kind, int slot, float x, float z, float mapYaw)
        {
            if (GrassStampCount >= MaxGrassStamps || GrassRect.z <= GrassRect.x) return;
            float ux = x, uz = -z;   // MapSpace.W
            if (GrassPeriod > 1f)
            {
                if (ux < GrassRect.x) ux += GrassPeriod * Mathf.Ceil((GrassRect.x - ux) / GrassPeriod);
                else if (ux > GrassRect.z) ux -= GrassPeriod * Mathf.Ceil((ux - GrassRect.z) / GrassPeriod);
            }
            if (ux < GrassRect.x - 1f || ux > GrassRect.z + 1f || uz < GrassRect.y - 1f || uz > GrassRect.w + 1f) return;
            float d = slot < ringSize.Length && ringSize[slot] > 0 ? ringSize[slot] : .30f;
            float uy = MapSpace.Yaw(mapYaw);
            var ax = new Vector2(math.sin(uy), math.cos(uy));
            int n = GrassStampCount++;
            if (IsFoot(kind))
            {
                // a squad: the men walk through it, bent and trodden rather than flattened
                GrassStampA[n] = new Vector4(ux, uz, math.clamp(d * .5f, .06f, .35f), .62f);
                GrassStampB[n] = new Vector4(ax.x, ax.y, 0f, .35f);
            }
            else
            {
                bool heavy = kind == Kind.Tank || kind == Kind.AutoTank || kind == Kind.SpGun || kind == Kind.Launcher || kind == Kind.AirDefense;
                GrassStampA[n] = new Vector4(ux, uz, math.clamp(d * .34f, .05f, .30f), heavy ? 1f : .85f);
                GrassStampB[n] = new Vector4(ax.x, ax.y, math.clamp(d * .42f, .04f, .45f), .55f);
            }
        }
    }
}
