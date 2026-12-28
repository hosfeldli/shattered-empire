using SE.Runtime.Rendering;
using Unity.Mathematics;
using UnityEngine;
using UnityEngine.Rendering;

namespace SE.Runtime.Military
{
    /// <summary>
    /// bodycam2 (2026-12-23, user: "better soldier models and animations for the close-up view"). While a body cam is shown,
    /// rigged soldiers within <see cref="CloseRange"/> of its lens are drawn with the close figure of
    /// tools/blender/build_soldier_close.py (Models/SoldierClose&lt;r&gt;, ~20,000 triangles: a smooth clothed body with fabric
    /// folds, gloved hands with jointed fingers, rounded kit, a detailed weapon with its optic and sling) instead of the
    /// 4,500-triangle LOD0. It is built on the same skeleton, so it plays every baked clip of SoldierAnim&lt;r&gt; (idles,
    /// gaits locked to the ground, aim, fire, reloads, the flinch of a near miss, kneel, prone, deaths) and the per-man look.
    /// The man carrying the camera is drawn as his first-person cut (Models/SoldierArms&lt;r&gt;: forearms, gloved hands, sleeves
    /// and his weapon) at his own animation frame, and the camera rides his head bone (<see cref="PovHead"/>), so his rifle
    /// sits in frame, sways and bobs with his gait, kicks when he fires and comes down for the reload. Nothing changes and
    /// nothing extra is drawn while no body cam is shown: the command view keeps the LOD chain.
    /// </summary>
    public sealed partial class UnitRenderer
    {
        /// <summary>World units (about 8 m): squad-mates nearer than this to the body cam's lens get the close figure.</summary>
        public const float CloseRange = .32f;
        /// <summary>The body cam's lens this frame and last (BodyCam.EndFrame), for the close figures' range.</summary>
        public Vector3 PovEye;
        public bool PovEyeOk;
        /// <summary>trailer pass 4 (user: "close soldiers look toy-like"): the command camera's lens and the range round it
        /// inside which men get the close figure too (GameBootstrap sets it each frame from the zoom; 0 = off, as at any
        /// tactical or strategic zoom), at most <see cref="OrbitCloseMax"/> a frame. -perf-off soldier2 turns it off.</summary>
        public Vector3 OrbitEye;
        public float OrbitRange;
        public const int OrbitCloseMax = 48;

        readonly InstanceBatch[] soldierClose = new InstanceBatch[9], soldierCloseTeam = new InstanceBatch[9], soldierArms = new InstanceBatch[9];
        // AddSquad: the figure being added is the camera's own man (draw his first-person cut, record his frame)
        bool povArmsDraw;
        /// <summary>Close figures drawn this frame (perf logs).</summary>
        public int CloseDrawn { get; private set; }
        int closeCount;

        // the camera man's rig this frame: role, two-pose blend, the figure transform (Unity space)
        int povRigRole = -1, povRigFrame = -1;
        float povFrameA, povFrameB, povWeight; bool povUpper;

        // per figure: how far his weapon is up (0 low ready .. 1 shouldered), and the frame it was last stepped on
        float[] figRaise = new float[0]; int[] figRaiseFrame = new int[0];

        /// <summary>
        /// bodycam2 (user: "infantry must bring their weapons up to fire ... no firing from the hip or from a lowered rifle"):
        /// the weapon's raise for one figure this frame. Engaged (aiming, or a shot in the last 2.5 s) it comes up to the shoulder
        /// in ~.35 s; otherwise it comes down to low ready in ~.6 s. A figure not seen for a while starts settled.
        /// </summary>
        float WeaponRaise(int fig, bool engaged)
        {
            if (fig < 0) return engaged ? 1f : 0f;
            if (figRaise.Length <= fig) { int n = Mathf.Max(fig + 1, figClip.Length); System.Array.Resize(ref figRaise, n); System.Array.Resize(ref figRaiseFrame, n); }
            if (figRaiseFrame[fig] < frameNo - 3 || figClip[fig] < 0) figRaise[fig] = engaged ? 1f : 0f;   // first seen: as he stands
            else if (figRaiseFrame[fig] != frameNo) figRaise[fig] = Mathf.MoveTowards(figRaise[fig], engaged ? 1f : 0f, frameDt / (engaged ? .35f : .6f));
            figRaiseFrame[fig] = frameNo;
            return figRaise[fig];
        }
        float3 povRigAt; quaternion povRigRot; float3 povRigScale;

        void CreateCloseSoldiers()
        {
            for (int r = 0; r < rigs.Length; r++)
            {
                var rig = rigs[r];
                if (rig == null) continue;
                InstanceBatch Make(Mesh m, ShadowCastingMode shadows) => m == null ? null : new InstanceBatch(m, rig.Material, 16)
                { Bounds = new Bounds(Vector3.zero, Vector3.one * 1e5f), Buffering = 3, Shadows = shadows };
                soldierClose[r] = Make(rig.CloseMesh, ShadowCastingMode.On);
                soldierCloseTeam[r] = Make(rig.CloseTeamMesh, ShadowCastingMode.Off);
                soldierArms[r] = Make(rig.ArmsMesh, ShadowCastingMode.Off);   // bodycam3: its extra fill is the shader's (InstancedLit nearFill)
            }
        }

        void ClearCloseSoldiers() { foreach (var b in soldierClose) b?.Clear(); foreach (var b in soldierCloseTeam) b?.Clear(); foreach (var b in soldierArms) b?.Clear(); CloseDrawn = closeCount; closeCount = 0; }
        void UploadCloseSoldiers() { foreach (var b in soldierClose) b?.Upload(); foreach (var b in soldierCloseTeam) b?.Upload(); foreach (var b in soldierArms) b?.Upload(); }
        void DrawCloseSoldiers() { foreach (var b in soldierClose) b?.Draw(); foreach (var b in soldierCloseTeam) b?.Draw(); foreach (var b in soldierArms) b?.Draw(); }
        void DisposeCloseSoldiers() { foreach (var b in soldierClose) b?.Dispose(); foreach (var b in soldierCloseTeam) b?.Dispose(); foreach (var b in soldierArms) b?.Dispose(); }

        /// <summary>AddRigged: draws the figure (and its team overlay) close up or through the LOD chain, or as the camera
        /// man's first-person cut. False when it was the camera man (no worn kit plates for him).</summary>
        bool PlaceRigged(int role, in InstanceData figure, float3 at, quaternion rot, float3 scale3, float frameA, float frameB, float weight, bool upper)
        {
            if (povArmsDraw)
            {
                soldierArms[role]?.Add(figure);
                PovArmsAdded = soldierArms[role] != null ? soldierArms[role].Count : -1;
                povRigRole = role; povRigFrame = frameNo;
                povFrameA = frameA; povFrameB = frameB; povWeight = weight; povUpper = upper;
                povRigAt = at; povRigRot = rot; povRigScale = scale3;
                return false;
            }
            if (PovUnit > 0 && PovEyeOk && soldierClose[role] != null)
            {
                float dx = at.x - PovEye.x, dy = at.y - PovEye.y, dz = at.z - PovEye.z;
                if (dx * dx + dy * dy + dz * dz < CloseRange * CloseRange)
                {
                    soldierClose[role].Add(figure);
                    if (soldierCloseTeam[role] != null)
                    {
                        var d = figure;
                        d.Color = SoldierRig.Blend(figureTeam, frameA, frameB, weight, upper);
                        soldierCloseTeam[role].Add(d);
                    }
                    closeCount++;
                    return true;
                }
            }
            else if (OrbitRange > 0f && closeCount < OrbitCloseMax && soldierClose[role] != null)
            {
                float dx = at.x - OrbitEye.x, dy = at.y - OrbitEye.y, dz = at.z - OrbitEye.z;
                if (dx * dx + dy * dy + dz * dz < OrbitRange * OrbitRange)
                {
                    soldierClose[role].Add(figure);
                    if (soldierCloseTeam[role] != null)
                    {
                        var d = figure;
                        d.Color = SoldierRig.Blend(figureTeam, frameA, frameB, weight, upper);
                        soldierCloseTeam[role].Add(d);
                    }
                    closeCount++;
                    return true;
                }
            }
            (bodyAtRest ? soldiers[role].FarHalf() : soldiers[role]).Add(figure);   // fb/lateperf: a body at rest casts no shadow
            AddTeamGear(role, figure, frameA, frameB, weight, upper);   // helmet and shoulders in the team colour
            return true;
        }

        /// <summary>AddSquad: the camera's own man, drawn as his first-person cut when his role has one (a rig; otherwise
        /// he stays undrawn as before).</summary>
        bool PovArmsFor(Detail torso) => RigFor(torso, out int role) != null && soldierArms[role] != null;

        /// <summary>
        /// The camera man's head this frame (Unity space): a point on the head bone (rig units, the rest pose: x right, y up,
        /// z forward) carried through his animation and figure transform, and the head's rotation. False when he was not
        /// drawn through a rig this frame.
        /// </summary>
        public bool PovHead(Vector3 local, out Vector3 point, out Quaternion rotation) => PovBone(2, local, out point, out rotation);   // bone 2: the head (build_soldiers.DEFORM)

        /// <summary>bodycam2: the same for his weapon (bone 13, the rifle's own frame: it rises to the shoulder and kicks).</summary>
        public bool PovWeapon(Vector3 local, out Vector3 point, out Quaternion rotation) => PovBone(13, local, out point, out rotation);

        /// <summary>bodycam2: how far the camera man's weapon is up this frame (0 low ready .. 1 shouldered: WeaponRaise).</summary>
        public float PovRaise;
        /// <summary>Trailer lane 2026-12-24: the camera man's fire clip is playing this frame (the rifle's kick; BodyCam.cs draws
        /// his muzzle flash and takes the recoil as it starts).</summary>
        public bool PovFiring;
        /// <summary>bodycam3: the arms batch's count after the camera man was added (capture logs; -1: no arms batch).</summary>
        public int PovArmsAdded;

        bool PovBone(int bone, Vector3 local, out Vector3 point, out Quaternion rotation)
        {
            point = default; rotation = Quaternion.identity;
            if (povRigRole < 0 || povRigFrame != frameNo || rigs[povRigRole] == null || !rigs[povRigRole].HasBones) return false;
            var rig = rigs[povRigRole];
            var m = rig.BoneMatrix(bone, povFrameA);
            if (povWeight > .004f)
            {
                var b = rig.BoneMatrix(bone, povFrameB);
                for (int i = 0; i < 16; i++) m[i] = Mathf.Lerp(m[i], b[i], povWeight);
            }
            var posed = m.MultiplyPoint3x4(local);
            point = (Vector3)povRigAt + (Quaternion)povRigRot * Vector3.Scale(posed, povRigScale);
            var fwd = m.MultiplyVector(Vector3.forward); var up = m.MultiplyVector(Vector3.up);
            rotation = (Quaternion)povRigRot * Quaternion.LookRotation(fwd, up);
            return true;
        }
    }
}
