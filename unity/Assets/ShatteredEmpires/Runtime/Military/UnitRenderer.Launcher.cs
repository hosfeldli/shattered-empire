using System;
using SE.Core.Units;
using SE.Runtime.Rendering;
using Unity.Mathematics;
using UnityEngine;

namespace SE.Runtime.Military
{
    /// <summary>
    /// The missile battery sets up to fire (2026-11-19, server ACTION_UNITS.missile_battery.setup = 5 s). Its launch pod
    /// is drawn apart from the chassis: flat on the load bed for travel; while the server reports it setting up (flag
    /// 1024) the four stabiliser jacks lower; deployed (512) it stays on its jacks; on the move it folds back down. The
    /// eased 0..1 progress lives in deployState (the mortar team's, unused by vehicles).
    /// R30 (2026-12-18, HIMARS-style launcher): set-up 6 s and packing 5 s on the server (ACTION_UNITS.missile_battery
    /// setup / pack); a packing battery stands still with neither flag set, so the pod folds over PodStowTime, jacks last.
    /// airhimars (2026-12-20, user: the pod should "turn like the tank turrets"): the pod sits on a turntable. It traverses
    /// toward its target at the server's rate (vehicleBehaviour POD .7 rad/s, here TurretSlew Kind.Launcher, the tanks'
    /// second-order traverse), elevates once it is nearly laid (to an angle that grows with the range), holds while it
    /// fires, and with nothing to shoot lowers to a small lift, traverses back to ahead and settles flat on the bed.
    /// Each rocket leaves one of the six tube mouths along the pod's axis (TryLauncherTube: tip and direction).
    /// </summary>
    public sealed partial class UnitRenderer
    {
        /// <summary>Pod hinge on the chassis (model units): the close-range RocketTruck and the operational MeshKit.Rocket.</summary>
        /// R39 (2026-12-18): the close-range chassis is the true-scale HIMARS-style truck (tools/blender build_military.py
        /// himars_truck / himars_pod: HIMARS_HINGE, HIMARS_JACKS); the operational stand-in keeps its own spots (the Lo constants).
        static readonly float3 PodHinge = new float3(0, .29f, -.55f), PodHingeLo = new float3(0, .20f, -.5f);
        /// <summary>From the hinge to the middle of the tubes' muzzles, along the pod (model units).</summary>
        static readonly float3 PodMuzzle = new float3(0, .085f, .72f), PodMuzzleLo = new float3(0, .12f, .6f);
        /// <summary>airhimars: from the hinge forward to the turntable's vertical axis, the middle of the pod (model units).</summary>
        static readonly float3 PodPivot = new float3(0, 0, .36f), PodPivotLo = new float3(0, 0, .3f);
        /// <summary>airhimars: elevation (rad) at the shortest range (3.5) and at 9.5 and beyond; a small lift to traverse.</summary>
        const float PodElevNear = 30f * Mathf.Deg2Rad, PodElevFar = 55f * Mathf.Deg2Rad, PodLift = 6f * Mathf.Deg2Rad;
        /// <summary>airhimars: elevation rate (rad/s, ~26 deg/s; folding to drive off ~50 deg/s).</summary>
        const float PodElevRate = .45f, PodFoldRate = .9f;
        /// <summary>Seconds the pod takes to raise while setting up (the server's set-up is 5 s; the flag lands a tick late).</summary>
        const float PodRaiseTime = 5.8f;
        /// <summary>Seconds the pod takes to fold down while packing (the server's pack is 5 s; R30).</summary>
        const float PodStowTime = 4.8f;
        /// <summary>Stabiliser jacks under the housings at the bed's corners (lateral, along; model units).</summary>
        static readonly float2[] JackSpots = { new float2(-.21f, -.56f), new float2(.21f, -.56f), new float2(-.21f, .14f), new float2(.21f, .14f) },
            JackSpotsLo = { new float2(-.27f, -.47f), new float2(.27f, -.47f), new float2(-.27f, .12f), new float2(.27f, .12f) };
        /// <summary>R39: the HIMARS-style truck's wheels (model units, build_military.py HIMARS_TRACK / HIMARS_AXLES, rear to front):
        /// a tandem rear bogie and the front axle under the cab (UnitRenderer.AddVehicle).</summary>
        const float LauncherTrack = .185f;
        static readonly float[] LauncherAxles = { -.47f, -.25f, .40f };
        // per slot: the pod's muzzle centre (offset from the ground point, map space), its axis and its right and up vectors
        // (map space), the eased elevation (rad), what the pod is turning toward (map yaw; NaN: nothing) and that range,
        // and the next tube to fire (0..5)
        float3[] launcherTip = new float3[0], launcherDir = new float3[0], launcherRight = new float3[0], launcherUp = new float3[0];
        float[] podElev = new float[0], podAimYaw = new float[0], podAimRange = new float[0];
        int[] podTube = new int[0];
        bool[] podClose = new bool[0];

        void LauncherArrays()
        {
            int n = deployState.Length;
            if (launcherTip.Length == n) return;
            Array.Resize(ref launcherTip, n); Array.Resize(ref launcherDir, n); Array.Resize(ref launcherRight, n); Array.Resize(ref launcherUp, n);
            Array.Resize(ref podElev, n); Array.Resize(ref podAimYaw, n); Array.Resize(ref podAimRange, n); Array.Resize(ref podTube, n);
            Array.Resize(ref podClose, n);
        }

        /// <summary>
        /// What the pod traverses toward (called before TurretSlew): the target while the battery is on its jacks (setting up
        /// or set up), else ahead along the hull. range: map distance to the aim, or below 0 when there is none.
        /// </summary>
        float LauncherAim(int slot, int flags, bool moving, float hull, float aim, float range)
        {
            LauncherArrays();
            bool jacked = !moving && (flags & (DeployedFlag | SettingUpFlag)) != 0;
            bool engaged = jacked && range > 0f;
            podAimYaw[slot] = engaged ? aim : float.NaN;
            podAimRange[slot] = engaged ? range : 0f;
            return engaged ? aim : hull;
        }

        void LauncherStep(int slot, int flags, bool moving)
        {
            LauncherArrays();
            bool deployed = (flags & DeployedFlag) != 0, settingUp = (flags & SettingUpFlag) != 0;
            bool want = !moving && (deployed || settingUp);
            // jacks down over the set-up time, finish quickly once deployed, fold briskly to drive off
            float rate = !want ? (moving ? 1.3f : 1f / PodStowTime) : deployed ? 1.2f : 1f / PodRaiseTime;
            deployState[slot] = Mathf.MoveTowards(deployState[slot], want ? 1f : 0f, frameDt * rate);
            // the pod: a small lift to traverse on, then up to the firing angle as it comes within 90 degrees of the aim
            float rel = Mathf.Abs(Mathf.DeltaAngle(yaw[slot] * Mathf.Rad2Deg, turret[slot] * Mathf.Rad2Deg)) * Mathf.Deg2Rad;
            float elevWant = 0f;
            if (want && deployState[slot] > .3f)
            {
                elevWant = PodLift;
                float aim = podAimYaw[slot];
                if (!float.IsNaN(aim) && Mathf.Abs(Mathf.DeltaAngle(turret[slot] * Mathf.Rad2Deg, aim * Mathf.Rad2Deg)) < 90f)
                    elevWant = Mathf.Lerp(PodElevNear, PodElevFar, Mathf.Clamp01((podAimRange[slot] - 3.5f) / 6f));
            }
            else if (rel > .04f) elevWant = moving ? 0f : PodLift;   // still swinging back to ahead: keep it off the bed
            podElev[slot] = Mathf.MoveTowards(podElev[slot], elevWant, frameDt * (moving ? PodFoldRate : PodElevRate));
        }

        /// <summary>Jacks first (the first third of the set-up), eased.</summary>
        void LauncherPose(int slot, out float jacks)
        {
            float d = slot < deployState.Length ? deployState[slot] : 0f;
            jacks = Mathf.SmoothStep(0f, 1f, Mathf.Clamp01(d / .35f));
        }

        /// <summary>Whether the pod is off its rest (raised or traversed): the merged LOD bakes it stowed.</summary>
        bool LauncherPodMoved(int slot) => slot < podElev.Length && (podElev[slot] > .005f || deployState[slot] > .01f
            || Mathf.Abs(Mathf.DeltaAngle(yaw[slot] * Mathf.Rad2Deg, turret[slot] * Mathf.Rad2Deg)) > .5f);

        /// <summary>The pod's hinge (chassis model units) and rotation relative to the chassis: turntable, then elevation.</summary>
        void PodFrame(int slot, bool operational, out float3 hinge, out quaternion pod)
        {
            float elev = slot < podElev.Length ? podElev[slot] : 0f;
            var swivel = quaternion.RotateY(yaw[slot] - turret[slot]);   // as the turrets (MergedLods: map yaw into Unity space)
            var pivot = operational ? PodPivotLo : PodPivot;
            hinge = (operational ? PodHingeLo : PodHinge) + pivot + math.rotate(swivel, -pivot);
            pod = math.mul(swivel, quaternion.RotateX(-elev));   // nose up about the rear hinge
        }

        /// <summary>The pod and the stabiliser jacks, on a chassis drawn at <paramref name="at"/> (Unity space).</summary>
        void AddLauncherRig(int slot, float3 at, quaternion rot, float scale, float4 paint, bool operational)
        {
            LauncherArrays();
            LauncherPose(slot, out float jacks);
            PodFrame(slot, operational, out var hinge, out var pod);
            var podAt = at + math.rotate(rot, hinge * scale);
            var podRot = math.mul(rot, pod);
            if (operational) batches[(int)Model.LauncherPod].Add(InstanceData.TRS(podAt, podRot, new float3(scale), paint));
            else details[(int)Detail.RocketPod].Add(InstanceData.TRS(podAt, podRot, new float3(scale), paint));
            // where a rocket leaves: the muzzle end of the pod, as an offset from the unit's ground point in map space, and
            // the pod's axes (map space)
            var tip = math.rotate(rot, (hinge + math.rotate(pod, operational ? PodMuzzleLo : PodMuzzle)) * scale);
            var dir = math.rotate(podRot, new float3(0, 0, 1)); var right = math.rotate(podRot, new float3(1, 0, 0)); var up = math.rotate(podRot, new float3(0, 1, 0));
            launcherTip[slot] = new float3(tip.x, tip.y, -tip.z);
            launcherDir[slot] = new float3(dir.x, dir.y, -dir.z);
            launcherRight[slot] = new float3(right.x, right.y, -right.z) * scale;
            launcherUp[slot] = new float3(up.x, up.y, -up.z) * scale;
            podClose[slot] = !operational;
            if (jacks <= .01f) return;
            // stabilisers: a leg runs down out of each housing to a foot pad on the ground
            var steel = new float4(.50f, .53f, .52f, 0f);
            float top = .17f, foot = Mathf.Lerp(.15f, -.004f, jacks);
            foreach (var j in operational ? JackSpotsLo : JackSpots)
            {
                var footAt = at + math.rotate(rot, new float3(j.x, foot, j.y) * scale);
                batches[(int)Model.Plate].Add(InstanceData.TRS(footAt, rot, new float3(.024f, top - foot, .024f) * scale, steel));
                batches[(int)Model.Plate].Add(InstanceData.TRS(footAt, rot, new float3(.075f * jacks, .014f, .075f * jacks) * scale, steel));
            }
        }

        /// <summary>
        /// Where a missile battery's missile leaves its pod, as an offset from the unit's ground point (map space).
        /// False when the unit is not a drawn launcher.
        /// </summary>
        public bool TryLauncherTip(UnitStore store, int id, out float3 offset)
        {
            offset = default;
            if (!store.SlotOf.TryGetValue(id, out int s) || s >= launcherTip.Length || s >= ids.Length || ids[s] != id) return false;
            offset = launcherTip[s];
            return math.lengthsq(offset) > 0f;
        }

        /// <summary>
        /// airhimars: the next tube of a missile battery's pod to fire (the six cells in turn, top row first): the tube
        /// mouth as an offset from the unit's ground point and the pod's axis (map space, unit length), which a rocket
        /// leaves along. False when the unit is not a drawn launcher.
        /// </summary>
        public bool TryLauncherTube(UnitStore store, int id, out float3 offset, out float3 axis)
        {
            offset = default; axis = default;
            if (!TryLauncherTip(store, id, out offset)) return false;
            int s = store.SlotOf[id];
            axis = math.normalizesafe(launcherDir[s], new float3(0, .7f, .7f));
            if (podClose[s])
            {
                // build_military.py himars_pod: cells at x (col - 1) * .085, rows .05 / .12 up (the muzzle centre is .085)
                int k = podTube[s]; podTube[s] = (k + 1) % 6;
                int row = 1 - k / 3, col = k % 3;
                offset += launcherRight[s] * ((col - 1) * .085f) + launcherUp[s] * ((row - .5f) * .07f);
            }
            return true;
        }
    }
}
