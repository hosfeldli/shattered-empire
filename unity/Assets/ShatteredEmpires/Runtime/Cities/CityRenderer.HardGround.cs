using System.Collections.Generic;
using System.Linq;
using SE.Core.Protocol;
using SE.Core.World;
using Unity.Mathematics;
using UnityEngine;

namespace SE.Runtime.Cities
{
    /// <summary>
    /// fb/groundfix (2026-12-29, user: "near base walls when there is a crater tanks can sit in them and appear under the ground").
    /// A compound's paving (the gravel hardstand and plaza of a held base, a destroyed base's slab, every compound's ring road,
    /// plot roads and the approach roads out of its gates) is draped once and replayed by the base compose cache whatever
    /// craters land on it (CityRenderer.BaseCache.cs: shells must not recompose a base). The units, though, stood on the shared
    /// ground with its crater bowls, so a tank on a shelled yard sank into a bowl the paving drawn over it hid: a hull under the
    /// ground. That paving is now hard ground (TerrainView.HardIndex): the craters' bowls, rims and drawn relief fade out where
    /// it lies, for the terrain, the units and the paving alike. The shapes are a disc over the yard (as far as its draped rim
    /// reaches) and a capsule chain along every compound lane outside it (RoadCurve.CompoundLanes, as last composed).
    /// </summary>
    public sealed partial class CityRenderer
    {
        /// <summary>How far past a compound lane's half-width its kerbs and pavements reach.</summary>
        const float HardLaneMargin = .05f;

        /// <summary>The draped yard's reach from the compound's centre (0: no yard), as BaseHardstandSteps / the legacy
        /// foundation / DestroyedBaseGround draw it.</summary>
        internal static float HardYardRadius(in ObjectiveSite site, BaseParcel[] lots)
        {
            var origin = new float2(site.X, site.Z);
            float foundation = FoundationRadius(origin, lots);
            bool held = site.Headquarters != 0 && site.Owner >= 0;
            if ((held || DestroyedLook(site)) && Scheme)   // a destroyed base keeps the hardstand it had
            {
                int wallTier = Mathf.Clamp(Mathf.Max(held ? Mathf.Clamp(Mathf.Max(site.Tier, 1), 1, 3) : DestroyedTier(site), site.DefenseLevel), 1, 3);
                float outer = foundation + .14f + (wallTier == 1 ? 0f : wallTier == 2 ? .14f : .24f);
                return outer + .24f;
            }
            if (held || DestroyedLook(site)) return foundation + .16f;
            return 0f;
        }

        /// <summary>Append site's hard-ground shapes (see above); nothing for a site with no compound.</summary>
        internal static void HardGroundShapes(in ObjectiveSite site, List<WorldModel.HardShape> into)
        {
            if (site.Parcels == null || site.Parcels.Length < MinRingParcels) return;
            int lotCount = 0;
            foreach (var p in site.Parcels) if (p.Id > 0) lotCount++;
            if (lotCount < MinRingParcels - 1 || lotCount > 12) return;
            var lots = site.Parcels.Where(p => p.Id > 0).ToArray();
            float yard = HardYardRadius(site, lots);
            var origin = new float2(site.X, site.Z);
            if (yard > 0) into.Add(new WorldModel.HardShape { Site = site.Id, Ax = site.X, Az = site.Z, Bx = site.X, Bz = site.Z, Half = yard });
            if (!RoadCurve.CompoundLanes.TryGetValue(site.Id, out var lanes) || lanes == null) return;
            foreach (var lane in lanes)
            {
                var pts = lane.Points;
                if (pts == null || pts.Length == 0) continue;
                float half = lane.Half + HardLaneMargin;
                // the polyline in runs of at least .3 (a ring road's chord sags under a centimetre)
                var a = pts[0]; float run = 0;
                for (int k = 1; k < pts.Length; k++)
                {
                    run += math.distance(pts[k - 1], pts[k]);
                    if (run < .3f && k < pts.Length - 1) continue;
                    var b = pts[k];
                    // inside the yard disc already
                    if (yard <= 0 || math.distance(a, origin) > yard - half || math.distance(b, origin) > yard - half)
                        into.Add(new WorldModel.HardShape { Site = site.Id, Ax = a.x, Az = a.y, Bx = b.x, Bz = b.y, Half = half });
                    a = b; run = 0;
                }
                if (pts.Length == 1 && (yard <= 0 || math.distance(a, origin) > yard - half))
                    into.Add(new WorldModel.HardShape { Site = site.Id, Ax = a.x, Az = a.y, Bx = a.x, Bz = a.y, Half = half });
            }
        }
    }
}
