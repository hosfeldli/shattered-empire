using SE.Core.Protocol;
using Unity.Mathematics;
using UnityEngine;

namespace SE.Runtime.App
{
    /// <summary>Air presentation from the event stream (workstream D): flak volleys bursting at altitude.</summary>
    public sealed partial class GameBootstrap
    {
        /// <summary>
        /// The drawn height above the ground of aircraft <paramref name="id"/> for a server altitude. It is zoom-compressed
        /// (airhimars), plus the aircraft's slow terrain lift (fb/cleanup, UnitRenderer.Flight.cs FollowTerrain), so an event
        /// point sits on the aircraft as it is drawn.
        /// </summary>
        float AirAlt(int id, float altitude)
            => units != null ? units.DrawnAltitude(session.Units, id, altitude) : SE.Runtime.Military.UnitRenderer.DrawAlt(altitude);

        /// <summary>
        /// A 'flak' event (action RTS): the volley bursts around the aircraft as it is drawn (the client flight
        /// model leads the server track), at the server's altitude, one puff per offset triple. Bursts are scaled
        /// up with camera distance so they still read at mid zoom.
        /// </summary>
        void PresentFlak(CombatEvent e)
        {
            if (!e.HasDestination || fx == null) return;
            float x = e.Destination.X, z = e.Destination.Z;
            if (e.Target > 0 && units != null && units.TryGetPosition(session.Units, e.Target, out var drawn)) { x = drawn.x; z = drawn.y; }
            float altitude = AirAlt(e.Target, e.Altitude > 0 ? e.Altitude : 1.6f);   // airhimars: as the aircraft is drawn (zoom-compressed)
            var centre = new float3(x, session.World.GroundHeight(x, z) + altitude, z);
            if (!Near(centre, Mathf.Max(60f, rts.Distance * 3f))) return;
            float scale = Mathf.Clamp(rts.Distance / 16f, 1f, 3.2f);
            fx.FlakVolley(centre, e.Bursts, scale, e.Outcome == "hit");
            audioDirector?.Play("flak", centre, 0.8f, 5f, 2, rts.Distance);
        }

        /// <summary>R32: where an AA round aimed at aircraft <paramref name="id"/> goes: the aircraft as drawn (the client flight model leads the server track), else the event point.</summary>
        float3 AirAim(int id, float3 fallback)
        {
            if (units != null && id > 0 && units.TryGetAirPose(session.Units, id, out var pose, out _))
                return new float3(pose.x, session.World.GroundHeight(pose.x, pose.z) + pose.y, pose.z);
            return fallback;
        }

        /// <summary>
        /// R32: an anti-aircraft volley at an aircraft (the mobile air defense's flak guns, an AA battery, a base's AA turret):
        /// a twin tracer stream climbing to it; the server's 'flak' event bursts the shells around it at altitude.
        /// </summary>
        void PresentAAVolley(float3 muzzle, int target, float3 fallback, bool battery, int shooter = 0)
        {
            if (fx == null) return;
            var aim = AirAim(target, fallback);
            // aamodel (2026-12-20): the mobile air defense's twin guns: a flash at each barrel tip and the stream from both
            float3 twin = default;
            if (shooter > 0 && units != null && units.TryAirDefenseMuzzle(session.Units, shooter, out _, out var right)) twin = right;
            if (math.lengthsq(twin) > 0f) { fx.Muzzle(muzzle + twin, true, aim - muzzle); fx.Muzzle(muzzle - twin, true, aim - muzzle); }
            else fx.Muzzle(muzzle, true, aim - muzzle);
            fx.AAStream(muzzle, aim, battery ? 8 : 6, battery ? .5f : .4f, Mathf.Clamp(rts.Distance / 16f, 1f, 2.4f), twin);
        }

        /// <summary>
        /// R50 (user: "have flares actually fire if the flying vehicle has them"): the server's 'flare' event (the Flares
        /// upgrade decoyed an anti-aircraft hit, actionUnitUpgrades.incoming, or answered a guided missile's launch,
        /// launchDecoy; its cooldown comes from the upgrade level) is drawn as a salvo of burning decoys ejected from the
        /// aircraft as it is drawn, arcing down with smoke trails (EffectsRenderer.Air.cs Flares).
        /// fb/flares (2026-12-21, user: "make flares visually appear when used"): the salvo was ~1 px stars for under two
        /// seconds at play zoom; it now scales harder with camera distance (1x at close zoom to 3.5x at operational zoom),
        /// falls from the drawn aircraft (or the server's altitude and heading when the aircraft is not drawn), and stops
        /// above the ground.
        /// </summary>
        void PresentFlares(CombatEvent e)
        {
            if (fx == null) return;
            int id = e.Target > 0 ? e.Target : e.Shooter;
            float3 at; float heading = e.Heading;
            if (units != null && id > 0 && units.TryGetAirPose(session.Units, id, out var pose, out var drawnHeading))
            {
                at = new float3(pose.x, session.World.GroundHeight(pose.x, pose.z) + pose.y, pose.z);
                heading = drawnHeading;
            }
            else if (e.HasDestination)
            {
                float x = e.Destination.X, z = e.Destination.Z;
                at = new float3(x, session.World.GroundHeight(x, z) + AirAlt(id, e.Altitude > 0 ? e.Altitude : 1.5f), z);
            }
            else return;
            if (!Near(at, Mathf.Max(60f, rts.Distance * 3f))) return;
            fx.Flares(at, heading, FlareScale(), session.World.GroundHeight(at.x, at.z));
            fbFlareAt = Time.realtimeSinceStartup; fbFlareP = at; fbFlareHeading = heading;   // the -fb-shots 'flares' group frames it
            audioDirector?.Play("launch", at, 0.5f, 5f, 1, rts.Distance);
        }

        /// <summary>fb/flares: how large a flare salvo is drawn for the current camera distance: 1 close in, growing with the
        /// distance (about the same size on screen from battle zoom out) to 6 at the default 40 and beyond.</summary>
        float FlareScale() => Mathf.Clamp(rts.Distance / 7f, 1f, 6f);
    }
}
