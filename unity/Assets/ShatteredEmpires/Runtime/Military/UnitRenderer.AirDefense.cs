using System;
using SE.Core.Units;
using SE.Runtime.Rendering;
using Unity.Mathematics;
using UnityEngine;

namespace SE.Runtime.Military
{
    /// <summary>
    /// aamodel (2026-12-20, user: "Also improve the AA model"): the mobile air defense (air_defense) is an 8x8 self-propelled
    /// anti-aircraft gun drawn in four parts (tools/blender/build_military.py air_defense_*): the hull on its eight wheels,
    /// the turret on its ring (traversed by <see cref="TurretSlew"/> like the tanks' turrets), the twin 35 mm guns on their
    /// trunnions, elevating toward an aircraft at the angle it is drawn at (its zoom-compressed height over the ground
    /// range), and the search radar antenna spinning on its pedestal. With nothing to shoot the guns rest raised
    /// (<see cref="AdRest"/>), so it reads as anti-aircraft from the battle camera; at a ground target they come down.
    /// Each burst kicks the guns back a touch. Beyond the detail distance the split merged LODs (AirDefenseBase / Top /
    /// Guns) keep the traverse and elevation. Tracers and muzzle flashes leave the two barrel tips
    /// (<see cref="TryAirDefenseMuzzle"/>, GameBootstrap.WeaponMuzzle and PresentAAVolley).
    /// Keep the constants in step with build_military.py AD_*.
    /// </summary>
    public sealed partial class UnitRenderer
    {
        /// <summary>Wheels: the shared 'Wheel' at x +-AdTrack, centre height AdWheelY, axles rear to front (model units).</summary>
        const float AdTrack = .207f, AdWheelY = .104f;
        static readonly float[] AdAxles = { -.36f, -.15f, .16f, .37f };
        /// <summary>The turret ring on the hull roof, the trunnion axis in the turret, the radar pedestal top in the turret
        /// (Unity axes: x right, y up, z forward; model units).</summary>
        static readonly float3 AdRing = new float3(0, .345f, -.06f), AdTrunnion = new float3(0, .088f, .035f), AdRadar = new float3(0, .215f, -.19f);
        /// <summary>The barrels' lateral offset and the muzzle along them, from the trunnion axis (model units).</summary>
        const float AdGunX = .205f, AdMuzzleZ = .318f;   // aircombat 2026-12-28: the launch boxes' front face (was the gun muzzles, .548)
        /// <summary>Gun elevation (rad): at rest (the merged LODs' baked pose too), the lowest and highest against aircraft,
        /// and against ground targets.</summary>
        const float AdRest = 30f * Mathf.Deg2Rad, AdAirMin = 20f * Mathf.Deg2Rad, AdAirMax = 78f * Mathf.Deg2Rad, AdGround = 3f * Mathf.Deg2Rad;
        /// <summary>The aircraft's height over the ground range is lifted half again before the angle is taken: at battle zoom a
        /// true 15 deg lay on a helicopter a few cells off foreshortens to nearly level, so the guns are drawn a touch steeper.</summary>
        const float AdAirLift = 1.5f;
        /// <summary>Elevation rate (rad/s, ~57 deg/s: a fast AA mount) and the radar's spin (rad/s, about one turn in 2 s).</summary>
        const float AdElevRate = 1f, AdRadarSpin = 3.1f;

        // per slot: eased gun elevation (rad), what it wants, and the muzzle midpoint (offset from the ground point, map
        // space) and the right vector between the two barrels (map space, half the separation)
        float[] adElev = new float[0], adElevWant = new float[0];
        float3[] adTip = new float3[0], adRight = new float3[0];
        int[] adOwner = new int[0];

        void AirDefenseArrays()
        {
            int n = yaw.Length;
            if (adElev.Length == n) return;
            int old = adElev.Length;
            Array.Resize(ref adElev, n); Array.Resize(ref adElevWant, n); Array.Resize(ref adTip, n); Array.Resize(ref adRight, n);
            Array.Resize(ref adOwner, n);
            for (int i = old; i < n; i++) { adElev[i] = AdRest; adElevWant[i] = AdRest; adOwner[i] = -1; }
        }

        /// <summary>
        /// The guns' elevation this frame (called after TurretSlew): toward an aircraft target at the angle it is drawn at,
        /// down to a ground target, else back to the raised rest. aimSlot: the target's slot (or -1), range its map distance.
        /// </summary>
        void AirDefenseStep(int slot, int aimSlot, float range)
        {
            AirDefenseArrays();
            if (adOwner[slot] != ids[slot]) { adOwner[slot] = ids[slot]; adElev[slot] = AdRest; adTip[slot] = default; }
            float want = AdRest;
            if (aimSlot >= 0 && aimSlot < kindOf.Length && range > 0f)
            {
                if (IsAir(kindOf[aimSlot]) && aimSlot < airLive.Length && airLive[aimSlot])
                    want = Mathf.Clamp(Mathf.Atan2((DrawnAlt(aimSlot, airAlt[aimSlot]) - .12f) * AdAirLift, range), AdAirMin, AdAirMax);
                else if (!IsAir(kindOf[aimSlot])) want = AdGround;
            }
            adElevWant[slot] = want;
            adElev[slot] = Mathf.MoveTowards(adElev[slot], want, frameDt * AdElevRate);
        }

        /// <summary>The turret, guns and radar on a hull drawn at <paramref name="at"/>/<paramref name="rot"/> (Unity space),
        /// close up (detail meshes) or as the split merged LODs; records the muzzles for the tracers.</summary>
        void AirDefenseRig(int slot, float3 at, quaternion rot, float scale, float4 paint, float shotAge, bool merged)
        {
            AirDefenseArrays();
            float elev = slot < adElev.Length ? adElev[slot] : AdRest;
            var swivel = math.mul(rot, quaternion.RotateY(yaw[slot] - turret[slot]));
            var ringAt = at + math.rotate(rot, AdRing * scale);
            // a burst kicks the guns back along their axis, then they run out again
            float kick = shotAge >= 0f && shotAge < .35f ? Mathf.Exp(-shotAge * 13f) * .004f : 0f;   // aircombat: a launch only jolts the boxes
            var gunRot = math.mul(swivel, quaternion.RotateX(-elev));
            var gunAt = ringAt + math.rotate(swivel, AdTrunnion * scale) - math.rotate(gunRot, new float3(0, 0, kick * scale));
            if (merged)
            {
                PutLod(VLod.AirDefenseTop, ringAt, swivel, new float3(scale), paint);
                PutLod(VLod.AirDefenseGuns, gunAt, gunRot, new float3(scale), paint);
            }
            else
            {
                details[(int)Detail.AirDefenseTurret].Add(InstanceData.TRS(ringAt, swivel, new float3(scale), paint));
                details[(int)Detail.AirDefenseGuns].Add(InstanceData.TRS(gunAt, gunRot, new float3(scale), paint));
                var spin = math.mul(swivel, quaternion.RotateY(Time.time * AdRadarSpin + slot * 1.7f));
                details[(int)Detail.AirDefenseRadar].Add(InstanceData.TRS(ringAt + math.rotate(swivel, AdRadar * scale), spin, new float3(scale), paint));
            }
            // the muzzles (both barrel tips' midpoint) as an offset from the unit's ground point, and the half-separation (map space)
            var tip = gunAt + math.rotate(gunRot, new float3(0, 0, AdMuzzleZ * scale)) - at;
            var right = math.rotate(gunRot, new float3(AdGunX * scale, 0, 0));
            adTip[slot] = new float3(tip.x, tip.y, -tip.z);
            adRight[slot] = new float3(right.x, right.y, -right.z);
        }

        /// <summary>
        /// Where a mobile air defense's guns fire from: the midpoint of its two barrel tips as an offset from the unit's
        /// ground point, and the vector from there to the right-hand tip (map space). False when it is not drawn.
        /// </summary>
        public bool TryAirDefenseMuzzle(UnitStore store, int id, out float3 offset, out float3 right)
        {
            offset = default; right = default;
            if (!store.SlotOf.TryGetValue(id, out int s) || s >= adTip.Length || s >= ids.Length || ids[s] != id || adOwner[s] != id) return false;
            offset = adTip[s]; right = adRight[s];
            return math.lengthsq(offset) > 0f;
        }
    }
}
