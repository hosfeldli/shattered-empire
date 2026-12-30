using SE.Core.Protocol;
using Unity.Mathematics;
using UnityEngine;
using SE.Runtime.Effects;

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

        /// <summary>aircombat: the drawn pose of an aircraft for the AA missiles' pursuit (EffectsRenderer.AirTrack).</summary>
        bool TrackAirPose(int id, out float3 position)
        {
            position = default;
            if (units == null || id <= 0 || !units.TryGetAirPose(session.Units, id, out var pose, out _)) return false;
            position = new float3(pose.x, session.World.GroundHeight(pose.x, pose.z) + pose.y, pose.z);
            return true;
        }
        EffectsRenderer.AirPoseFn trackAirPose;

        /// <summary>
        /// aircombat (2026-12-28, user: "All AA should launch small missiles that are fast, but easily avoided with flares or
        /// chaff"): an AA weapon's launch at an aircraft (the mobile air defense, an AA battery, perimeter and city AA, the SAM
        /// kit, MANPADS, a jet's missiles) is a small guided missile from the tube, pursuing the aircraft as it is drawn; one
        /// the aircraft's decoys fooled (server dc) veers off onto them, just behind and below where the aircraft was at the
        /// launch (the server's aim point), and bursts there. The mobile air defense fires from its left and right boxes in turn.
        /// </summary>
        void PresentAAMissile(CombatEvent e, float3 muzzle, float3 target, float3 axis)
        {
            if (fx == null) return;
            if (trackAirPose == null) { trackAirPose = TrackAirPose; fx.AirTrack = trackAirPose; }
            var aim = AirAim(e.Target, target);
            if (units != null && e.Shooter > 0 && units.TryAirDefenseMuzzle(session.Units, e.Shooter, out _, out var right))
                muzzle += right * ((e.Seq & 1) == 0 ? 1f : -1f);
            float scale = Mathf.Clamp(rts.Distance / 11f, 1f, 2.8f);
            var decoy = new float3(target.x, aim.y - .28f * scale, target.z);
            if (math.lengthsq(axis) < 1e-6f)
            {
                // up out of the tube, leaning toward the aircraft (the launchers are raised ~50 degrees)
                var flat = math.normalizesafe(new float3(aim.x - muzzle.x, 0, aim.z - muzzle.z), new float3(0, 0, 1));
                axis = math.normalizesafe(flat + new float3(0, 1.2f, 0));
            }
            fx.AAMissileLaunch(muzzle, e.Target, aim, axis, e.Flight > 0 ? e.Flight : .45f, e.Decoy, decoy, false,
                e.Sam || ProtocolDecoder.Str(session.Defs?["WEAPON_KEYS"]?[e.Weapon], "") == "airburst", scale, e.Delay);
            fbAAMissileAt = Time.realtimeSinceStartup; fbAAMissileShooter = e.Shooter; fbAAMissileTarget = e.Target;   // the -fb-shots 'aamissile' group frames it
        }
        float fbAAMissileAt = -1f; int fbAAMissileShooter, fbAAMissileTarget;
        float fbBombAt = -1f; int fbBombShooter;   // the -fb-shots 'bombrun' group frames the first bomb of a stick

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
            // aircombat: chaff against a radar seeker (server ch), a glittering foil cloud; flares otherwise
            if (e.Chaff) fx.Chaff(at, heading, FlareScale(), session.World.GroundHeight(at.x, at.z));
            else fx.Flares(at, heading, FlareScale(), session.World.GroundHeight(at.x, at.z));
            fbFlareAt = Time.realtimeSinceStartup; fbFlareP = at; fbFlareHeading = heading;   // the -fb-shots 'flares' group frames it
            audioDirector?.Play("flare", at, 0.5f, 5f, 1, rts.Distance);   // fb/music: a recorded flare pop (the launch take without one)
        }

        static bool IsAircraftType(string t) => t == "fighter" || t == "jet_fighter" || t == "bomber" || t == "helicopter" || t.Contains("drone");

        /// <summary>
        /// airflight (2026-12-29, user: "I also don't see any explosions for the sam site missiles"): an aircraft's 'kill' event. It
        /// used to draw nothing (the aircraft vanished). Now, where it was last drawn (UnitRenderer.TryLastAirPose; else the event
        /// point at a cruise height), a fireball in the air, debris and its burning wreck falling along its last heading to the
        /// ground (EffectsRenderer.AirBlast.cs). A grounded aircraft (destroyed on its pad) gets the ground burst only.
        /// </summary>
        void PresentShotDown(CombatEvent e, string type, float3 ground, float reach)
        {
            if (fx == null || PerfFlags.OffAirBlast) return;
            float size = type == "bomber" ? .7f : type == "helicopter" ? .4f : type.Contains("drone") ? .15f : .45f;
            float3 at, vel = float3.zero;
            if (units != null && units.TryLastAirPose(e.Target, out var pose, out var nose, out float drawnSpeed)) { at = pose; vel = nose * drawnSpeed; }
            else at = ground + new float3(0, AirAlt(e.Target, type == "helicopter" ? 1.2f : 2.4f), 0);
            fbShotDownAt = Time.realtimeSinceStartup; fbShotDownP = at;   // airflight: the -fb-shots 'airflight' group frames it
            if (!Near(at, reach)) return;
            float scale = Mathf.Clamp(rts.Distance / 11f, 1f, 2.8f);
            if (at.y - ground.y < .15f) fx.Detonate(ground, new EffectsRenderer.Calibre(size * .8f, .9f, .6f, 1.1f, .8f, 1.2f, BlastKind.Vehicle), 2, false);
            else fx.AircraftShotDown(at, vel, size, scale);
            audioDirector?.Play("explosion_big", at, .9f, 7f, 3, rts.Distance);
            audioDirector?.Loss(at, e.Owner == session.CivId, rts.Distance);
        }

        /// <summary>fb/flares: how large a flare salvo is drawn for the current camera distance: 1 close in, growing with the
        /// distance (about the same size on screen from battle zoom out) to 6 at the default 40 and beyond.</summary>
        float FlareScale() => Mathf.Clamp(rts.Distance / 7f, 1f, 6f);
    }
}
