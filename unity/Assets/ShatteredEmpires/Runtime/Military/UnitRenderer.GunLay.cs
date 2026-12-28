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
    /// fb/polishmove (2026-12-28, "towed field guns and mortars have no barrel lay"): the towed field gun's tube, breech and
    /// recuperators are split from its carriage (MilitaryMeshes.FieldGunTube) and elevate about its trunnion to the flat
    /// anti-tank round's launch angle (<see cref="FieldGunLay"/>); it records its muzzle like the tracked guns. The mortar's
    /// tube is too small to lay apart from its bipod (.09 scale), so it keeps its fixed ~62 deg; its bomb now leaves the muzzle
    /// along that tube (<see cref="TryMortarMuzzle"/>, EffectsRenderer.Projectile) instead of from the squad's centre.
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

        /// <summary>Whether the towed field gun is drawn as carriage and tube (its authored model split; not -perf-off gunlay).</summary>
        static bool FieldGunSplit => MilitaryMeshes.FieldGunTube != null && !PerfFlags.OffGunLay;
        /// <summary>The field gun's elevation drive (rad/s, ~17 deg/s: a hand-cranked drive).</summary>
        const float FieldGunLayRate = .3f;

        /// <summary>
        /// The towed gun lays onto what it aims at: the height difference over the range plus the flat round's small
        /// superelevation (its flight's .03 apex: 4 x .03 over the range), at a hand drive's rate; with nothing to aim at it
        /// settles back to its travel lay (the model's baked ~6 deg). Kept in gunElev as the change from the baked lay.
        /// </summary>
        void FieldGunLay(int s, float aimDy, float aimRange, float dt)
        {
            EnsureGunLay(s);
            float want = aimRange > .05f ? Mathf.Clamp(Mathf.Atan2(aimDy + .12f, aimRange), -.1f, .3f) - MilitaryMeshes.FieldGunBakedLay : 0f;
            gunElev[s] = Mathf.MoveTowards(gunElev[s], want, FieldGunLayRate * Mathf.Max(dt, 0f));
        }

        /// <summary>The towed gun's carriage and its tube laid about the trunnion (Unity space, as the whole model was drawn),
        /// and its muzzle tip and bore recorded for <see cref="TryGunMuzzle"/>.</summary>
        void FieldGunParts(int slot, float3 at, quaternion rot, float scale, float4 paint)
        {
            float elev = MilitaryMeshes.FieldGunBakedLay + gunElev[slot];
            var lay = quaternion.RotateX(-gunElev[slot]);   // up positive (RotateX turns +z down)
            var tubeRot = math.mul(rot, lay);
            float3 trunnion = (float3)MilitaryMeshes.FieldGunTrunnion * scale;
            var pivot = at + math.rotate(rot, trunnion);
            details[(int)Detail.FieldGunCarriage].Add(InstanceData.TRS(at, rot, new float3(scale), paint));
            details[(int)Detail.FieldGunTube].Add(InstanceData.TRS(pivot - math.rotate(tubeRot, trunnion), tubeRot, new float3(scale), paint));
            EnsureGunLay(slot);
            math.sincos(elev, out float se, out float ce);
            var axis = math.rotate(rot, new float3(0, se, ce));
            gunTip[slot] = MapSpace.ToMap(pivot + axis * (MilitaryMeshes.FieldGunMuzzle * scale));
            gunAxis[slot] = MapSpace.ToMap(axis);
            gunTipFrame[slot] = frameNo;
            gunLayOwner[slot] = ids[slot];
        }

        /// <summary>The mortar tube's muzzle (model units, Unity axes; build_support.py mortar: the tube at ~62 deg up the
        /// facing) and its bore, and the tube's drawn scale.</summary>
        static readonly float3 MortarTip = new float3(0, .581f, .207f), MortarBore = new float3(0, .883f, .469f);
        const float MortarTubeScale = .09f;

        /// <summary>
        /// A mortar team's muzzle as its tube stands set up (deployed): the offset from the ground under the tube (the squad's
        /// point) and the bore axis, map space. False while it is not set up, so the caller keeps its own estimate.
        /// </summary>
        public bool TryMortarMuzzle(UnitStore store, int id, out float3 offset, out float3 axis)
        {
            offset = default; axis = default;
            if (PerfFlags.OffGunLay || !store.SlotOf.TryGetValue(id, out int s) || s >= ids.Length || ids[s] != id || s >= kindOf.Length
                || kindOf[s] != Kind.Mortar || s >= deployState.Length || deployState[s] < .9f) return false;
            var turn = quaternion.RotateY(MapSpace.Yaw(yaw[s]));
            offset = MapSpace.ToMap(math.rotate(turn, MortarTip * MortarTubeScale));
            axis = MapSpace.ToMap(math.rotate(turn, MortarBore));
            return true;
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
