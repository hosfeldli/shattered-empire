using SE.Core.Units;
using SE.Runtime.Effects;
using SE.Runtime.Rendering;
using Unity.Mathematics;
using UnityEngine;

namespace SE.Runtime.Military
{
    /// <summary>
    /// fb/jank (2026-12-27, user: "the artillery's shells don't leave the actual gun at the correct angle"). The SP gun's
    /// barrel was drawn at a fixed 14 deg (and baked so in its merged turret LOD) while its shells left a point ahead of the
    /// hull toward the target and climbed at ~55 deg. Now:
    /// - the barrel lays to the howitzer's launch angle for the range it aims at (<see cref="EffectsRenderer.HowitzerLay"/>,
    ///   the same angle the shell's arc is built from), at a gun drive's rate, and settles back to its travel lay with nothing
    ///   to aim at. Beyond the vehicle detail distance the merged turret LOD is drawn with its baked barrel cut off past the
    ///   cabin face (<see cref="ModelLibrary.GetCut"/>) and the barrel drawn as its own part, so it elevates out there too;
    /// - each drawn tracked gun (SP gun, tanks) records its muzzle tip and bore axis (map space), and
    ///   GameBootstrap.WeaponMuzzle fires from there; the shell starts along the bore (EffectsRenderer.Projectile, Laid).
    /// -perf-off gunlay restores the fixed lay, the old muzzle offsets and the old arcs.
    /// </summary>
    public sealed partial class UnitRenderer
    {
        /// <summary>The SP gun's travel lay (rad): the barrel as it was always drawn, with nothing to aim at.</summary>
        const float SpGunRest = .25f;
        /// <summary>The SP gun's elevation drive (rad/s, ~23 deg/s): it visibly lays before a first shot.</summary>
        const float SpGunLayRate = .4f;
        /// <summary>Local z past which the merged SP gun turret LOD is cut (the cabin face is at .41; the barrel runs to 1.2).</summary>
        const float HowitzerCabinFace = .44f;

        float[] gunLay = new float[0];
        int[] gunLayOwner = new int[0], gunTipFrame = new int[0];
        float3[] gunTip = new float3[0], gunAxis = new float3[0];
        static float spBarrelLength = -1f, tankBarrelLength = -1f, autoBarrelLength = -1f;
        bool howitzerTopCut;

        void EnsureGunLay(int slot)
        {
            if (slot < gunLay.Length) return;
            int old = gunLay.Length, n = math.max(slot + 1, ids.Length);
            System.Array.Resize(ref gunLay, n); System.Array.Resize(ref gunLayOwner, n); System.Array.Resize(ref gunTipFrame, n);
            System.Array.Resize(ref gunTip, n); System.Array.Resize(ref gunAxis, n);
            for (int i = old; i < n; i++) { gunLayOwner[i] = -1; gunTipFrame[i] = int.MinValue; gunLay[i] = SpGunRest; }
        }

        /// <summary>The SP gun's barrel lays toward its launch angle for the range it aims at (aimRange &lt; 0: nothing).</summary>
        void GunLay(int s, float aimRange, float dt)
        {
            EnsureGunLay(s);
            if (gunLayOwner[s] != ids[s]) { gunLayOwner[s] = ids[s]; gunLay[s] = SpGunRest; gunTipFrame[s] = int.MinValue; }
            float want = aimRange > .05f ? EffectsRenderer.HowitzerLay(aimRange) : SpGunRest;
            gunLay[s] = Mathf.MoveTowards(gunLay[s], want, SpGunLayRate * Mathf.Max(dt, 0f));
        }

        /// <summary>The SP gun's barrel elevation as drawn (rad, up positive).</summary>
        float SpGunElevation(int slot) => PerfFlags.OffGunLay || slot >= gunLay.Length || gunLayOwner[slot] != ids[slot] ? SpGunRest : gunLay[slot];

        static float BarrelLength(Kind kind)
        {
            if (spBarrelLength < 0f)
            {
                spBarrelLength = MilitaryMeshes.HowitzerBarrel != null ? MilitaryMeshes.HowitzerBarrel.bounds.max.z : 1.05f;
                tankBarrelLength = MilitaryMeshes.GunBarrel != null ? MilitaryMeshes.GunBarrel.bounds.max.z : 1.1f;
                autoBarrelLength = MilitaryMeshes.AutoBarrel != null ? MilitaryMeshes.AutoBarrel.bounds.max.z : .92f;
            }
            return kind == Kind.SpGun ? spBarrelLength : kind == Kind.AutoTank ? autoBarrelLength : tankBarrelLength;
        }

        /// <summary>
        /// A tracked gun's barrel on its turret (Unity space: <paramref name="ring"/> the turret's origin, <paramref name="swivel"/>
        /// its rotation): drawn when <paramref name="draw"/>, and its muzzle tip and bore recorded for <see cref="TryGunMuzzle"/>.
        /// </summary>
        void GunBarrel(Kind kind, int slot, float3 ring, quaternion swivel, float scale, float recoil, float4 paint, bool draw)
        {
            float y = kind == Kind.AutoTank ? .362f : kind == Kind.SpGun ? .455f : .420f;
            float elev = kind == Kind.SpGun ? SpGunElevation(slot) : .02f + gunElev[slot];
            var bore = math.mul(swivel, quaternion.RotateX(-elev));
            var axis = math.rotate(bore, new float3(0, 0, 1));
            // the barrel runs back along its own bore (an elevated howitzer recoils down and back into the cabin)
            var pivot = ring + math.rotate(swivel, new float3(0, y, .17f) * scale) - axis * (recoil * scale);
            if (draw)
                DetailPart(kind == Kind.SpGun ? Detail.HowitzerBarrel : kind == Kind.AutoTank ? Detail.AutoBarrel : Detail.Barrel, pivot, bore, scale, paint);
            if (PerfFlags.OffGunLay) return;
            EnsureGunLay(slot);
            var tip = pivot + axis * (BarrelLength(kind) * scale);
            gunTip[slot] = MapSpace.ToMap(tip);
            gunAxis[slot] = MapSpace.ToMap(axis);
            gunTipFrame[slot] = frameNo;
            if (kind != Kind.SpGun) gunLayOwner[slot] = ids[slot];   // (the SP gun's owner is kept by GunLay)
        }

        /// <summary>
        /// Where a tracked gun's round leaves, as drawn in the last few frames: its muzzle tip and bore axis (map space).
        /// False when it was not drawn lately (off screen, or -perf-off gunlay): the caller keeps its own estimate.
        /// </summary>
        public bool TryGunMuzzle(UnitStore store, int id, out float3 tip, out float3 axis)
        {
            tip = default; axis = default;
            if (PerfFlags.OffGunLay || !store.SlotOf.TryGetValue(id, out int s) || s >= gunTip.Length || s >= ids.Length || ids[s] != id
                || gunLayOwner[s] != id || frameNo - gunTipFrame[s] > 6) return false;
            tip = gunTip[s]; axis = gunAxis[s];
            return true;
        }
    }
}
