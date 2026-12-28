using SE.Core.Protocol;
using SE.Runtime.Rendering;
using Unity.Mathematics;
using UnityEngine;

namespace SE.Runtime.Cities
{
    /// <summary>
    /// fb/baseground (2026-12-26, user: "Improve the ground and roads of the base so that it feels more cohesive"). A held base
    /// was a patchwork: a gridded concrete disc, a paler gridded plaza disc on it, pads in three materials and tones, team-washed
    /// open plots with neon rims, salmon / pink facility lot lines (accents 72 % toward grey), concrete causeways laid half across
    /// the asphalt ring road, raised walkway slabs for spokes, tan grime washes, a gridded gravel band per tier and a jagged rim
    /// that broke into dirt in hex-like rings. Now one designed compound in four materials, each one tone across the base
    /// (SEBaseYard.hlsl SE_BaseYard2, selected by <see cref="SchemeBit"/>):
    /// - a compacted gravel hardstand between everything, in the map's look (temperate, autumn, boreal with snow, wetland,
    ///   highland), widening with the wall tier and thinning at its rim into trodden earth that fades into the terrain's verge
    ///   (TerritoryField widens that verge to the wall; Terrain.shader drives tyre tracks through it);
    /// - concrete aprons: the HQ plaza (out to the ring road, with a kerb and a drain round the podium) and every plot;
    /// - asphalt roads: the ring road, the spokes from the HQ gates, the access roads to the plots and the entrances, with kerbed
    ///   pavements, white edge lines, a dashed centre line and plain junction boxes where they meet;
    /// - paint: plot lines in worn white, the facility's accent only as two short ticks at the threshold, open plots marked
    ///   in fresh white with a dashed team line and team lamps, locked plots as graded gravel with a dashed survey line.
    /// -perf-off baseground restores the base-art yard (the before shots).
    /// </summary>
    public sealed unsafe partial class CityRenderer
    {
        /// <summary>Surface bit read by SE/GroundOverlay: the yard quad uses the compound's one material scheme (SE_BaseYard2).</summary>
        const int SchemeBit = 256;
        static bool Scheme => !PerfFlags.OffBaseGround;
        /// <summary>A yard surface in the compound scheme (the old base-art yard with -perf-off baseground).</summary>
        static SurfaceKind Yard2(SurfaceKind kind, int extra = 0) => Yard(kind, extra | (Scheme ? SchemeBit : 0));

        static readonly float3 ApronConcrete = new float3(.535f, .53f, .505f);
        static readonly float3 RoadAsphalt = new float3(.255f, .258f, .265f);
        static readonly float3 PaintWhite = new float3(.82f, .81f, .77f);
        static readonly int YardLookId = Shader.PropertyToID("_SE_YardLook");
        Vector4 yardLook = new Vector4(-1, -1, -1, -1);

        /// <summary>The hardstand's gravel in the map's look (UI.Minimap.BiomeLook, set from the match's MAP_STYLE).</summary>
        static float3 HardstandGravel
        {
            get
            {
                switch (UI.Minimap.BiomeLook)
                {
                    case Landscape.BiomeLook.Boreal: return new float3(.53f, .53f, .525f);
                    case Landscape.BiomeLook.Autumn: return new float3(.50f, .465f, .405f);
                    case Landscape.BiomeLook.Wetland: return new float3(.43f, .42f, .38f);
                    case Landscape.BiomeLook.Highland: return new float3(.50f, .49f, .46f);
                    default: return new float3(.485f, .465f, .425f);
                }
            }
        }

        /// <summary>_SE_YardLook for SE_BaseYard2 and Terrain.shader: x snow on the gravel (boreal), y damp (wetland), w scheme on.</summary>
        void SetYardLook()
        {
            int look = UI.Minimap.BiomeLook;
            var v = new Vector4(look == Landscape.BiomeLook.Boreal ? .72f : look == Landscape.BiomeLook.Highland ? .12f : 0f,
                look == Landscape.BiomeLook.Wetland ? .8f : 0f, 0f, Scheme ? 1f : 0f);
            if (v == yardLook) return;
            yardLook = v;
            Shader.SetGlobalVector(YardLookId, v);
        }

        /// <summary>
        /// The compound's own ground under a held base: the gravel hardstand with its soft rim and the HQ plaza out to the ring
        /// road (a kerb, a drain round the podium, a worn painted ring and lamps).
        /// </summary>
        /// fb/lateperf (2026-12-27): resumable, yielding between and inside its draped discs; composed in one go it was the
        /// longest unsliced step of a base recompose (50-190 ms frames, the late-game city hitches).
        System.Collections.Generic.IEnumerator<bool> BaseHardstandSteps(ObjectiveSite site, float2 origin, float2[] nodes, float foundation, int tier, float3 team, float glow, float memory)
        {
            SetYardLook();
            // the hardstand grows with the wall tier (the old gravel apron band, UpgradeVisuals.BasePerimeter, folded in)
            int wallTier = Mathf.Clamp(Mathf.Max(tier, site.DefenseLevel), 1, 3);
            float outer = foundation + .14f + (wallTier == 1 ? 0f : wallTier == 2 ? .14f : .24f);
            var gravel = HardstandGravel * memory;
            { var e = GroundSectorSteps(origin, 0, outer - .30f, 0, 2 * math.PI, -.0050f, gravel, Yard2(SurfaceKind.Soil)); while (e.MoveNext()) yield return false; }
            { var e = GroundBandSteps(origin, outer - .62f, outer + .24f, -.0049f, gravel, Yard2(SurfaceKind.Soil, EdgeBit), 3); while (e.MoveNext()) yield return false; }   // in three rings, so it drapes

            // the plaza: concrete out under the ring road's inner pavement
            float ring = float.MaxValue;
            foreach (var n in nodes) ring = math.min(ring, math.distance(origin, n));
            float plaza = math.clamp(ring - .09f, .80f, 1.35f);
            { var e = GroundSectorSteps(origin, 0, plaza, 0, 2 * math.PI, -.0035f, ApronConcrete * memory, Yard2(SurfaceKind.Concrete)); while (e.MoveNext()) yield return false; }
            GroundSector(origin, plaza - .014f, plaza, 0, 2 * math.PI, -.0032f, KerbConcrete * .92f * memory, Yard2(SurfaceKind.Concrete));
            // a drain round the HQ podium and a worn painted ring with a hint of the team
            GroundSector(origin, .60f, .64f, 0, 2 * math.PI, -.0030f, ApronConcrete * .70f * memory, Yard2(SurfaceKind.Concrete));
            GroundSector(origin, .735f, .750f, 0, 2 * math.PI, -.0015f, math.lerp(PaintWhite, team, .22f) * memory, Yard2(SurfaceKind.Plain));
            for (int k = 0; k < 8; k++)
            {
                float a = k * math.PI * .25f + math.PI * .125f;
                GroundLight(origin + Polar(a) * .87f, a, new float3(.026f, .010f, .026f), new float3(1f, .86f, .62f), .45f * glow);
            }
        }

        /// <summary>
        /// A spoke from a gate in the HQ drum across the plaza to the ring road: an asphalt service lane with kerbs, painted
        /// chevrons pointing out to its plot (faintly lit in the team colour while the plot's building works) and a plain asphalt
        /// junction box where it meets the ring road and the plot's access road.
        /// </summary>
        void DockingSpoke(float2 origin, float2 node, float hubY, float3 team, bool live, float glow, float memory)
        {
            var dir = math.normalizesafe(node - origin, new float2(0, 1));
            var side = new float2(-dir.y, dir.x);
            float yaw = math.atan2(dir.x, dir.y);
            float r0 = .50f, r1 = math.distance(origin, node);
            const float Half = .062f;
            int pieces = Mathf.Max(2, Mathf.CeilToInt((r1 - r0) / .12f));
            var asphalt = RoadAsphalt * memory;
            for (int k = 0; k < pieces; k++)
            {
                var a = origin + dir * math.lerp(r0, r1, k / (float)pieces);
                var b = origin + dir * math.lerp(r0, r1, (k + 1) / (float)pieces);
                CompoundBand(a, b, side, side, -Half, Half, -Half, Half, 0, asphalt, Yard2(SurfaceKind.Asphalt, LaneBit));
                if (math.distance(origin, b) > r1 - .17f) continue;   // the kerbs stop at the junction box
                for (int s = -1; s <= 1; s += 2)
                    CompoundBand(a, b, side, side, s * Half, s * (Half + .007f), s * Half, s * (Half + .007f), .0055f, KerbConcrete * memory, Yard2(SurfaceKind.Concrete));
            }
            // the junction box over the ring road's kerbs and pavements (no markings across it). fixall: the crossing itself, in
            // the roads' own asphalt: the access road's carriageway wide, across the ring road and its kerbs (a lighter disc
            // wider than both roads read as a patch laid over the junction)
            // (the spoke's own width on its inner half, the access road's on the outer)
            GroundRect(node, yaw, 0, -.064f, 2 * (Half + .007f), .128f, .0057f, asphalt, Yard2(SurfaceKind.Asphalt));
            GroundRect(node, yaw, 0, .064f, .19f, .128f, .0057f, asphalt, Yard2(SurfaceKind.Asphalt));
            // chevrons on the spoke, pointing out
            var paint = (live ? math.lerp(PaintWhite, team, .30f) : PaintWhite * .92f) * memory;
            for (int k = 0; k < 2; k++)
            {
                var at = origin + dir * math.lerp(r0 + .10f, r1 - .24f, k);
                for (int s = -1; s <= 1; s += 2)
                    GroundRect(at - dir * .012f + side * (s * .018f), yaw - s * .75f, 0, 0, .010f, .05f, .0008f, paint, Yard2(SurfaceKind.Plain));
            }
            if (live && glow > 0) GroundLight(origin + dir * (r0 + .02f), yaw, new float3(.05f, .006f, .012f), math.lerp(team, new float3(1f), .3f), .25f * glow);
            // the gate in the bunker wall: a steel blast door under a concrete lintel with a team stripe
            var gate = origin + dir * .505f;
            Put(Part.Siding, new float3(gate.x, hubY + .03f, gate.y), yaw, new float3(.12f, .105f, .05f), new float3(.27f, .28f, .26f) * memory);
            Put(Part.Concrete, new float3(gate.x, hubY + .135f, gate.y), yaw, new float3(.14f, .02f, .058f), new float3(.50f, .495f, .47f) * memory);
            Put(Part.Box, new float3(gate.x, hubY + .142f, gate.y + 0), yaw, new float3(.10f, .008f, .060f), math.lerp(team, new float3(.5f), .2f) * memory, .1f * glow);
        }

        /// <summary>A built plot in the scheme: a concrete apron with a kerb, a worn white lot line, the facility's accent as two
        /// ticks at the threshold corners, and the hazard threshold under the building's front.</summary>
        void SocketPadV2(float2 center, float yaw, float w, float d, string type, float memory, float alt, bool outward)
        {
            float pw = w + .08f, pd = d + .08f;
            const float Round = .14f;
            GroundRoundRect(center, yaw, pw, pd, Round, -.0030f - alt, ApronConcrete * memory, Yard2(SurfaceKind.Concrete));
            GroundRoundOutline(center, yaw, pw, pd, Round, .022f, -.0026f - alt, KerbConcrete * .92f * memory, Yard2(SurfaceKind.Concrete));
            GroundRoundOutline(center, yaw, pw - .056f, pd - .056f, Round - .028f, .010f, -.0020f - alt, PaintWhite * .94f * memory, Yard2(SurfaceKind.Plain));
            float edge = outward ? -(d * .5f - .01f) : d * .5f - .01f;
            if (FacilityAccent(type, out var accent))
            {
                var tick = math.lerp(accent, PaintWhite, .40f) * memory;
                for (int sx = -1; sx <= 1; sx += 2)
                    GroundRect(center, yaw, sx * (pw * .5f - .12f), edge - math.sign(edge) * .045f, .10f, .016f, -.0019f - alt, tick, Yard2(SurfaceKind.Plain));
            }
            int stripes = outward ? 13 : 7;
            for (int k = 0; k < stripes; k++)
            {
                float x = (k - (stripes - 1) * .5f) * .042f;
                GroundRect(center, yaw, x, edge, .036f, .035f, .0008f - alt, (k % 2 == 0 ? math.lerp(Hazard, new float3(.55f, .52f, .44f), .30f) : PaintDark) * memory, Yard2(SurfaceKind.Plain));
            }
        }

        /// <summary>An open plot in the scheme: a fresh concrete apron ringed in thick white paint, a dashed team line inside it,
        /// a white build cross and the team-lit corner lamps (it still stands out, without a team-washed floor or neon rim).</summary>
        void OpenSocketV2(float2 center, float yaw, float w, float d, float3 team, float glow, float memory, float alt)
        {
            float pw = w + .02f, pd = d + .02f;
            const float Round = .14f;
            var bright = math.lerp(team, new float3(1f), .30f);
            GroundRoundRect(center, yaw, pw, pd, Round, -.0030f - alt, ApronConcrete * 1.03f * memory, Yard2(SurfaceKind.Concrete));
            GroundRoundOutline(center, yaw, pw, pd, Round, .052f, -.0013f - alt, PaintWhite * memory, Yard2(SurfaceKind.Plain));
            GroundRoundOutline(center, yaw, pw - .14f, pd - .14f, Round - .07f, .016f, -.0011f - alt, math.lerp(team, PaintWhite, .35f) * memory, Yard2(SurfaceKind.Plain), .08f);
            GroundRect(center, yaw, 0, 0, .30f, .055f, -.0010f - alt, PaintWhite * memory, Yard2(SurfaceKind.Plain));
            GroundRect(center, yaw, 0, 0, .055f, .30f, -.0010f - alt, PaintWhite * memory, Yard2(SurfaceKind.Plain));
            for (int sx = -1; sx <= 1; sx += 2)
                for (int sz = -1; sz <= 1; sz += 2)
                {
                    var at = LocalToMap(center, yaw, sx * (pw * .5f - Round * .3f), sz * (pd * .5f - Round * .3f));
                    GroundLight(at, yaw, new float3(.040f, .026f, .040f), bright, 1.4f * glow);
                }
        }

        /// <summary>A plot of a later tier in the scheme: graded gravel inside a dashed survey line, one dot per tier it needs.</summary>
        void LockedSocketV2(float2 center, float yaw, float w, float d, int needs, float memory, float alt)
        {
            const float Round = .14f;
            GroundRoundRect(center, yaw, w, d, Round, -.0030f - alt, HardstandGravel * .93f * memory, Yard2(SurfaceKind.Soil));
            GroundRoundOutline(center, yaw, w, d, Round, .012f, -.0026f - alt, PaintWhite * .80f * memory, Yard2(SurfaceKind.Plain), .06f);
            for (int k = 0; k < needs; k++)
                GroundSector(LocalToMap(center, yaw, (k - (needs - 1) * .5f) * .07f, 0), 0, .022f, 0, 2 * math.PI, -.0012f - alt,
                    PaintWhite * .80f * memory, Yard2(SurfaceKind.Plain), 8);
        }
    }
}
