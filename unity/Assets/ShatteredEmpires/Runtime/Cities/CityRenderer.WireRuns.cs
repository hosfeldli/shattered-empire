using SE.Core.Protocol;
using SE.Core.World;
using SE.Runtime.Rendering;
using Unity.Mathematics;
using UnityEngine;

namespace SE.Runtime.Cities
{
    /// <summary>
    /// R22 (2026-12-19, user: "have the barbed wire be drawn more like a trench line and not as a defense and also add
    /// tank spikes to the barbed wire"): barbed wire is a line in the ground, like a trench (feedback/2026-12-18
    /// trench-previous.jpg), not a placed emplacement. The server lays a drawn wire line as a chain of `wire` posts
    /// (server wireWorks.js), each one <see cref="WireSpan"/> long along its width axis (map (cos yaw, -sin yaw)), cut
    /// from the stroke so that consecutive posts share their ends; so drawing every post as its own straight stretch
    /// gives one unbroken run with no neighbour lookup. Each stretch is a trampled earth strip, a double row of
    /// concertina on pickets (the code-built <see cref="Part.Wire"/> belt, short pieces so the coils keep their
    /// proportions) and, on its front (map (sin yaw, cos yaw), the side the player drew it to face), Czech hedgehogs at
    /// true scale (≈1.3 m, <see cref="WorldScale"/>; the old base dressing ones were several times too big).
    /// Cell-baked like every structure (no per-frame cost): about a dozen instances per post.
    /// </summary>
    public sealed unsafe partial class CityRenderer
    {
        /// <summary>One post's stretch (map units); the server's WIRE.span and ACTION_BUILDINGS.wire.width.</summary>
        public const float WireSpan = .6f;
        const int WirePieces = 4;                                    // belt pieces per stretch (3.75 m each)
        const float CoilScale = 1f / WorldScale.MetresPerUnit;        // the belt mesh is ~1 unit long, .83 tall: 1 m pickets
        const float HedgehogScale = 1.45f / WorldScale.MetresPerUnit;  // the hedgehog mesh is ~.9 across: ~1.3 m
        static readonly float3 WireEarth = new float3(.27f, .225f, .165f);
        static readonly float3 WireSteel = new float3(.62f, .61f, .57f);
        static readonly float3 HedgehogSteel = new float3(.50f, .43f, .35f);
        static readonly float3 WireTimber = new float3(.50f, .40f, .27f);

        /// <summary>A wire post: its stretch of the run (under construction: the pickets go in first, then the coils and the hedgehogs).</summary>
        void WireRun(in BuildingRecord b, float cx, float cz, float yaw)
        {
            float memory = b.Memory ? .6f : 1f;
            int band = b.Done ? StructureStore.DamageBand(b.Hp) : 0;
            float progress = b.Done ? 1f : Mathf.Clamp01(b.Progress / 100f);
            math.sincos(yaw, out float sn, out float cs);
            var along = new float2(cs, -sn);   // the run
            var front = new float2(sn, cs);    // the hedgehog side
            var centre = new float2(cx, cz);
            float2 At(float s, float f) => centre + along * s + front * f;

            // the trampled strip the wiring party worked along: what reads as a line at strategic zoom
            GroundRect(centre, yaw, 0, 0, WireSpan, .085f, -.0022f, WireEarth * memory * (b.Done ? 1f : .9f), SurfaceKind.Soil);

            // two rows of concertina side by side, in short pieces; damage cuts gaps (stable per post)
            float piece = WireSpan / WirePieces;
            int built = b.Done ? WirePieces : Mathf.FloorToInt(progress * WirePieces * 1.2f);
            for (int row = 0; row < 2; row++)
            {
                float f = row == 0 ? -.012f : .012f;
                for (int k = 0; k < WirePieces; k++)
                {
                    if (k >= built) break;
                    if (band > 0 && Hash(b.Id * 4 + row, 31 + k) < band * .2f) continue;
                    float s = -WireSpan * .5f + piece * (k + .5f);
                    var p = At(s, f + (Hash(b.Id, 40 + k * 2 + row) - .5f) * .004f);
                    float sag = band >= 2 ? .75f : 1f;
                    float height = CoilScale * (row == 0 ? 1f : .92f) * sag;
                    Put(Part.Wire, new float3(p.x, Ground(p.x, p.y) - .002f, p.y), yaw + (Hash(b.Id, 60 + k) - .5f) * .05f,
                        new float3(piece * 1.04f, height, CoilScale * .9f), WireSteel * memory);
                }
            }
            // the pickets of a stretch still being wired, and the survey stakes at its ends
            if (!b.Done)
            {
                for (int k = 0; k <= WirePieces; k++)
                {
                    if (k > Mathf.CeilToInt(progress * (WirePieces + 1) * 1.6f)) break;
                    var p = At(-WireSpan * .5f + piece * k, 0);
                    Put(Part.Box, new float3(p.x, Ground(p.x, p.y) - .002f, p.y), yaw, new float3(.0026f, .042f, .0026f), WireTimber * memory);
                }
                var team = CivColor(b.Owner).xyz * memory;
                for (int e = -1; e <= 1; e += 2)
                {
                    var p = At(e * WireSpan * .5f, -.03f);
                    Put(Part.Box, new float3(p.x, Ground(p.x, p.y), p.y), yaw, new float3(.004f, .05f, .004f), WireTimber * memory);
                    Put(Part.Box, new float3(p.x, Ground(p.x, p.y) + .042f, p.y), yaw, new float3(.006f, .006f, .006f), team, .3f);
                }
            }
            // Czech hedgehogs in front, two per stretch, a little irregular; shelled ones lie tipped over
            if (b.Done || progress > .6f)
                for (int k = 0; k < 2; k++)
                {
                    float s = (k == 0 ? -.15f : .15f) + (Hash(b.Id, 70 + k) - .5f) * .05f;
                    var p = At(s, .07f + (Hash(b.Id, 72 + k) - .5f) * .02f);
                    if (band >= 3 && Hash(b.Id, 74 + k) < .5f) continue;
                    float turn = yaw + (Hash(b.Id, 76 + k) - .5f) * .9f;
                    float y = Ground(p.x, p.y) - .003f;
                    var size = new float3(HedgehogScale);
                    if (band >= 2 && Hash(b.Id, 78 + k) < .5f) size.y *= .7f;   // knocked askew
                    Put(Part.TankObstacle, new float3(p.x, y, p.y), turn, size, HedgehogSteel * memory);
                }
        }
    }
}
