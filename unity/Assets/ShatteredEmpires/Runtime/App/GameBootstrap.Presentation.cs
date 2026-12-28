using SE.Core.Protocol;
using SE.Core.World;
using System.Collections.Generic;
using Unity.Mathematics;
using UnityEngine;

namespace SE.Runtime.App
{
    public sealed partial class GameBootstrap
    {
        float3 EventPoint(CombatEvent e, bool origin, float lift)
        {
            bool exact = origin ? e.HasOrigin : e.HasDestination;
            int id = origin ? e.Shooter : e.Target;
            if (!exact) return UnitOrTile(id, origin ? e.From : e.To, lift);
            float x = origin ? e.Origin.X : e.Destination.X, z = origin ? e.Origin.Z : e.Destination.Z;
            float altitude = session.Units.TryGet(id, out var u) && u.Motion.Present ? AirAlt(id, u.Motion.Altitude) : 0;   // airhimars: an aircraft's drawn (zoom-compressed) height; fb/cleanup: with its terrain lift
            return new float3(x, session.World.GroundHeight(x, z) + lift + altitude, z);
        }

        /// <summary>fb/jank: the bore axis (map space) of the gun WeaponMuzzle last fired from, when it was drawn (else zero).</summary>
        float3 lastBore;

        float3 WeaponMuzzle(int id, float3 source, float3 target)
        {
            lastBore = default;
            if (!session.ActionRts) return source;
            var dir = math.normalizesafe(new float3(target.x - source.x, 0, target.z - source.z));
            if (!session.Units.TryGet(id, out var u))
            {
                // (workstream I) a defense's turret head slews onto what it fires at; tracers leave its barrel
                if (city != null && city.TryMuzzle(id, target, out var muzzle, out var cityBore)) { city.NoteShot(id, target, time); if (!PerfFlags.OffGunLay) lastBore = cityBore; return muzzle; }
                return source + new float3(0, .13f, 0);
            }
            string type = session.Units.Types.Name(u.TypeIndex);
            bool infantry = type == "militia" || type == "rifle_squad" || type == "engineer" || type == "special_forces" || type == "anti_armor";   // exo_infantry is the IFV since 2026-11-18
            // gun truck: the roof-ring HMG muzzle (ring (0, .447, -.06) + gun (0, .145, .33) in model units, x WorldScale.Vehicle,
            // above the .06 event lift); the mount turns onto the target, so the muzzle leads along the line of fire
            if (type == "armored_car") return source + dir * .065f + new float3(0, .08f, 0);
            // technical (2026-12-19): the bed HMG (post foot (0, .15, -.27) + gun .225 up, muzzle .265 ahead) x .235, above the lift
            if (type == "technical") return source + dir * .062f + new float3(0, .03f, 0);
            // missile battery (2026-11-19): from the muzzles of its raised launch pod (UnitRenderer.Launcher.cs), measured
            // from the unit's ground point (the launch event point carries a .08 lift)
            if (type == "missile_battery" && units != null && units.TryLauncherTip(session.Units, id, out var tip)) return source - new float3(0, .08f, 0) + tip;
            // the tanks (2026-11-20, drawn 25% larger with longer guns): muzzle (trunnion .17 + barrel .80 / .92) x .235 x 1.25
            // (x 1.12 more for the autonomous tank), at the gun's height
            // aamodel (2026-12-20): the SPAAG's twin guns as drawn (traversed and elevated, UnitRenderer.AirDefense.cs): the midpoint
            // of the two barrel tips over the unit's ground point; before it is drawn, ~.17 up and .1 ahead
            if (type == "air_defense")
                return units != null && units.TryAirDefenseMuzzle(session.Units, id, out var adTip, out _)
                    ? new float3(source.x + adTip.x, session.World.GroundHeight(source.x, source.z) + adTip.y, source.z + adTip.z)
                    : source + dir * .10f + new float3(0, .11f, 0);
            // vehicles lane (2026-12-22): the tank gun is 1.10 long (build_tank_atlas GUN_LENGTH, second pass), both tanks drawn
            // x1.1: (.17 + 1.10) x .235 x 1.1; the autonomous tank (.17 + .92) x .235 x 1.1 x 1.12
            // fb/jank (2026-12-27): the SP gun and the tanks fire from their barrel tips as drawn (traversed, elevated, on the hull's
            // tilt; UnitRenderer.GunLay.cs), along the bore; the fixed offsets below are the fallback when the gun was not drawn
            // fb/polishmove (2026-12-28): the towed field gun too (its tube elevates apart from the carriage), and the mortar
            // team's bomb leaves its tube's muzzle along the tube once the tube is set up
            if ((type == "sp_artillery" || type == "tank" || type == "autonomous_tank" || type == "field_gun") && units != null
                && units.TryGunMuzzle(session.Units, id, out var gunTip, out var bore)
                && math.lengthsq(gunTip.xz - source.xz) < 1f) { lastBore = bore; return gunTip; }
            if (type == "mortar_team" && units != null && units.TryMortarMuzzle(session.Units, id, out var mortarTip, out var mortarBore))
            {
                lastBore = mortarBore;
                return new float3(source.x + mortarTip.x, session.World.GroundHeight(source.x, source.z) + mortarTip.y, source.z + mortarTip.z);
            }
            if (type == "tank") return source + dir * .33f + new float3(0, .045f, 0);
            if (type == "autonomous_tank") return source + dir * .315f + new float3(0, .04f, 0);
            float length = infantry ? .035f : type.Contains("tank") || type == "sp_artillery" ? .30f : type == "exo_infantry" ? .2f : .12f;
            return source + dir * length + new float3(0, infantry ? .035f : .04f, 0);
        }
    }
}
