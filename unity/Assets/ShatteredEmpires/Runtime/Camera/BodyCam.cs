using System;
using SE.Core.Units;
using SE.Runtime.Military;
using SE.Runtime.Rendering;
using Unity.Mathematics;
using UnityEngine;

namespace SE.Runtime.CameraControl
{
    /// <summary>
    /// Body cam (2026-12-23, user: "the cinematic cam that should have that body cam look and feel and be available when
    /// you click on a unit an eye should appear to see their view"). A unit's own point of view, filmed like helmet or
    /// body-cam footage: one soldier's helmet camera in a squad, the commander's hatch on a tank or a gun truck's weapon
    /// mount, the cab of a lorry, the chin sight of a helicopter, a jet's nose camera and a drone's gimbal ball.
    ///
    /// The view rides the pose <see cref="UnitRenderer"/> records while it draws the unit (UnitRenderer.BodyCam.cs), so
    /// it never lags the body it is mounted on. On top of it this adds what a strapped-on camera does: it looks where the
    /// man faces or the turret points, a little late, and glances toward whoever is shooting at him; it bobs and sways
    /// with his real gait (each footfall a small jolt, a dip as he stops, a roll as he turns), rides lower and shakes
    /// under suppression, kicks with every shot he fires, and jolts and blurs, or whites out, when a blast lands close.
    /// A vehicle's mount rides the hull's suspension loosely, so ruts and stops jolt it, with engine vibration growing
    /// with speed. The look of the footage (lens, grade, noise, exposure lag) is <c>BodyCamPost</c>; the
    /// sound, <c>AudioDirector</c>'s close-mic mode. Presentation only: the game keeps running and orders still work by key.
    /// </summary>
    public sealed class BodyCam
    {
        public enum State { Off, Live, Lost, Leaving }
        public State Mode { get; private set; }
        /// <summary>The view is the unit's (live or the signal-lost moment).</summary>
        public bool Viewing => Mode == State.Live || Mode == State.Lost;
        /// <summary>Anything to draw: viewing, or the static of the cut back to the command view.</summary>
        public bool Active => Mode != State.Off;
        public int UnitId { get; private set; } = -1;
        /// <summary>The unit's type (server key) and the renderer's kind (Infantry, Tank, Heli ...).</summary>
        public string UnitType = "", Kind = "";
        /// <summary>0 on foot, 1 ground vehicle, 2 aircraft.</summary>
        public int Category;
        /// <summary>Seconds since the view opened, and since the signal was lost.</summary>
        public float LiveTime, LostTime;

        // ---- the footage (read by BodyCamPost; all 0..1 unless noted)
        public float Static = 1f, Black, Blur, Whiteout, Shake;
        /// <summary>Exposure multiplier (auto-exposure, lagging the scene).</summary>
        public float Exposure = 1f;
        /// <summary>A short digital glitch (a man taking over the camera, a hard jolt).</summary>
        public float Glitch;
        /// <summary>bodycam2: the sun's viewport position, its glare in the lens (0..1), and the scene's brightness against
        /// what the auto-exposure has settled on (facing the sun the frame is brighter until the sensor stops down).</summary>
        public Vector2 SunView; public float Glare, SceneGain = 1f;

        // ---- for the sound (AudioDirector close-mic mode)
        /// <summary>The camera, map coordinates (x east, y up, z south).</summary>
        public Vector3 EyeMap;
        /// <summary>Breathing effort 0 (calm) .. 1 (gasping), suppression 0..1, the unit's speed (map units / s).</summary>
        public float Breath, Suppression, Speed;
        /// <summary>Counts footfalls (each a step sound) and the strength of the last.</summary>
        public int Steps; public float StepStrength;
        /// <summary>Time (Time.time) of the last close blast strong enough to deafen for a moment, and how strong.</summary>
        public float DeafenAt = -100f, Deafen;
        /// <summary>Set when the view opened or the signal was lost this frame (static bursts for the sound).</summary>
        public bool StaticBurst;

        /// <summary>Vertical field of view; bodycam2: wider (was 74), since the lens's barrel distortion magnifies the middle ~1.3x.</summary>
        public float Fov = 84f;
        /// <summary>Trailer pass 3 (user: "a proper tank gunner's sight view with a reticle, the gun's recoil and blast"): the
        /// tank's gunner's sight in place of its gun camera (V in the view, GameBootstrap.BodyCamControl.cs). Only a tank's
        /// view shows it.</summary>
        public bool GunnerSight;
        /// <summary>The sight as shown 0..1, the gun's jolt just after it fires 0..1 and the turret's slewing (BodyCamPost).</summary>
        public float SightView, SightJolt, SightSlew;
        const float SightFov = 22f;
        float sightNear;
        float sightYawLast; bool sightHave;
        /// <summary>The mount's own attitude this frame (degrees, nose up and right-wing-down positive; for the capture logs).</summary>
        public float MountPitch, MountRoll;
        /// <summary>bodycam3: the shouldered camera's state this frame (capture logs).</summary>
        public string SightInfo = "";
        /// <summary>bodycam2: the helmet camera on the head bone (rig units, rest pose: right of the brow, on the helmet's front).</summary>
        static readonly Vector3 HelmetCam = new Vector3(.03f, .93f, .075f);
        // bodycam2: the helmet camera with the rifle shouldered, in the weapon bone's rest frame (rig units: the optic's
        // ocular sits at about (.056, .802, .124), build_soldier_close.py). bodycam3: right down on the sight line, a touch
        // left and just over the optic's top at an eye relief back (was .028, .868, .035: the rifle sat at the frame's foot)
        static readonly Vector3 OverSight = new Vector3(.045f, .868f, .02f);
        /// <summary>Trailer lane 2026-12-24: the rifle's flash hider in the weapon bone's rest frame (build_soldier_close.py fp_rifle:
        /// the barrel's tip about .3 rig units ahead of WEAPON_AT, on the bore line).</summary>
        static readonly Vector3 Muzzle = new Vector3(.056f, .765f, .45f);

        // ---- bodycam2 controls (App/GameBootstrap.BodyCamControl.cs)
        /// <summary>The mouse look away from the mount (degrees; yaw to the right, pitch down positive): on foot the head
        /// and then the body, on a vehicle or aircraft the camera on its mount. Held to what the mount allows; left alone
        /// for two seconds it settles back.</summary>
        public float LookYaw, LookPitch;
        /// <summary>The viewer is driving the unit (a move key held): the look is held against the body turning under it.</summary>
        public bool Driving;
        /// <summary>The viewer may drive this unit (one of their own ground units; set by the controls).</summary>
        public bool CanDrive;
        float lookIdle = 99f, lastBodyYaw = float.NaN;

        /// <summary>The mouse moved (degrees).</summary>
        public void Look(float dYaw, float dPitch) { LookYaw += dYaw; LookPitch += dPitch; lookIdle = 0f; }

        /// <summary>How far the view may turn from the mount: a turret view free-looks, a hull or cab camera keeps clear of
        /// the hull behind it, a nose camera of the airframe; a drone's gimbal turns all the way round.</summary>
        void LookLimits(out float yawMax, out float up, out float down)
        {
            if (Category == 0) { yawMax = 180f; up = 55f; down = 50f; return; }
            if (Category == 2)
            {
                if (Kind == "Drone" || Kind == "Swarm" || Kind == "Quad") { yawMax = 180f; up = 45f; down = 45f; }
                else if (Kind == "Heli") { yawMax = 110f; up = 25f; down = 45f; }
                else { yawMax = 60f; up = 20f; down = 30f; }
                return;
            }
            switch (Kind)
            {
                case "Tank": case "AutoTank": case "SpGun": case "Ifv": case "ArmoredCar": case "Technical": case "AirDefense":
                    yawMax = 150f; up = 20f; down = 20f; break;
                case "Buggy": yawMax = 140f; up = 25f; down = 25f; break;   // the gunner stands in an open cage
                default: yawMax = 100f; up = 20f; down = 25f; break;          // a cab or hull hatch
            }
        }

        readonly RtsCamera rts;
        readonly Camera cam;
        // the command view kept while the unit's view is shown
        Vector3 savedFocus; float savedDistance, savedYaw, savedPitch, savedNear, savedFar;
        bool savedControl;
        // the camera pose (Unity space) last frame, used to cull and pick LOD before this frame's pose is known
        Vector3 eye; Quaternion look = Quaternion.identity;
        bool fresh;
        float leaveT;
        // look direction (degrees): smoothed yaw and its rate; attitude springs (pitch, roll), kicks
        float yaw, yawVel, glanceYaw, glanceUntil = -1f;
        float attPitch, attPitchV, attRoll, attRollV;
        float kickPitch, kickPitchV, kickYaw, kickYawV, kickBack, kickBackV;
        Quaternion adsRot = Quaternion.identity; bool adsHave;   // bodycam4: the shouldered eye's trailing rotation
        float eyeHeight = -1f, eyeHeightV;
        /// <summary>Trailer pass 4: the view's sideways swing this frame, -1..1 (BodyCamPost's turn blur).</summary>
        public float TurnBlur;
        float floorRise;   // trailer pass 4: how far the lens is held up over the Mire (CameraFloor)
        float stepPhaseLast; float lastSpeed;
        float trauma;
        float exposureTarget = 1f;
        float timeNow;
        // queued recoil kicks (a squad's volley or an MG burst: several over a short time)
        readonly float[] kickAt = new float[8]; readonly float[] kickSize = new float[8]; int kicks;
        // the shooter whose fire last came in, for a glance toward him
        int threat; float threatAt = -100f;
        // trailer lane 2026-12-24 (user: "there's no firing animation or muzzle shake"): his own shot waits for the fire clip
        // (UnitRenderer.PovFiring) so the flash, the rifle's kick and the camera's recoil land on the same frame
        float ownAt = -100f; int ownTarget; bool firingLast, vehicleShot, vehicleHeavy;
        // trailer lane 2026-12-24 (user: "the body cam views are too jolty"): the head bone's pose, low-passed, so the
        // clips' frame-to-frame jitter and footfall snaps don't reach the lens (a steady handheld, not a shaken one)
        Vector3 headAt; Quaternion headRotS = Quaternion.identity; bool headHave;
        /// <summary>Trailer lane 2026-12-24: the viewed unit's own shot, as it shows (Unity space: the muzzle, the way it
        /// points, the target unit or 0, a gun's blast or a rifle's). GameBootstrap.BodyCam.cs draws the flash there.</summary>
        public System.Action<Vector3, Vector3, int, bool> OwnShot;
        /// <summary>Own shots shown since the view opened (capture logs).</summary>
        public int OwnShots;
        System.Random rng = new System.Random(7);

        public BodyCam(RtsCamera rts) { this.rts = rts; cam = rts.Cam; }

        float R() => (float)rng.NextDouble();

        /// <summary>Open the unit's view. False when it cannot be shown (gone, a garrisoned squad).</summary>
        public bool Enter(int id, UnitStore store, UnitRenderer units)
        {
            if (id <= 0 || !store.TryGet(id, out var r) || r.Hp <= 0) return false;
            if (Mode == State.Live || Mode == State.Lost) RestoreUnit(units);
            if (Mode == State.Off)
            {
                savedFocus = rts.Focus; savedDistance = rts.TargetDistance; savedYaw = rts.Yaw; savedPitch = rts.PitchOverride;
                savedControl = rts.UserControl; savedNear = cam.nearClipPlane; savedFar = cam.farClipPlane;
            }
            UnitId = id;
            UnitType = store.Types.Name(r.TypeIndex);
            units.PovUnit = id; units.PovFigure = -1;
            UnitRenderer.PovTrueHeights = true;
            rts.UserControl = false; rts.FollowTarget = null;
            Mode = State.Live; LiveTime = 0f; LostTime = 0f;
            Static = 1f; Black = 0f; Blur = .6f; Whiteout = 0f; Glitch = .6f; trauma = 0f; kicks = 0;
            ownAt = -100f; firingLast = false; vehicleShot = false; headHave = false; OwnShots = 0; SightView = SightJolt = SightSlew = 0f; sightHave = false;
            fresh = true; StaticBurst = true;
            eyeHeight = -1f;
            Exposure = 1.25f; exposureTarget = 1f;   // the sensor opens a little bright and settles
            LookYaw = LookPitch = 0f; lookIdle = 99f; lastBodyYaw = float.NaN; Driving = false;
            return true;
        }

        /// <summary>Back to the command view (a short burst of static over the cut).</summary>
        public void Exit(UnitStore store, UnitRenderer units)
        {
            if (!Viewing) return;
            RestoreUnit(units);
            // the command view comes back over the unit (or where its signal died), at the zoom it had
            var at = units.TryGetPosition(store, UnitId, out var xz) ? new Vector3(xz.x, rts.Focus.y, xz.y) : rts.Focus;
            rts.Focus = at;
            rts.TargetDistance = rts.Distance = Mathf.Max(rts.MinDistance, savedDistance);
            rts.Yaw = savedYaw; rts.PitchOverride = savedPitch; rts.UserControl = savedControl;
            cam.nearClipPlane = savedNear; cam.farClipPlane = savedFar;
            rts.Apply();
            Mode = State.Leaving; leaveT = 0f; Static = 1f; Black = 0f; StaticBurst = true;
            UnitId = -1;
        }

        /// <summary>Drop the view at once (the match ended, the menu opened mid-transition).</summary>
        public void Reset(UnitStore store, UnitRenderer units)
        {
            if (Viewing) Exit(store, units);
            Mode = State.Off; Static = 0f; Black = 0f;
        }

        void RestoreUnit(UnitRenderer units)
        {
            units.PovUnit = -1; units.PovFigure = -1; units.PovEyeOk = false; units.PovBodyTurn = 0f; units.PovRaise = 0f;
            UnitRenderer.PovTrueHeights = false;
        }

        /// <summary>A shot the combat stream presented (UnitRenderer.ShotNoted): the unit's own fire kicks the camera,
        /// fire coming in makes it flinch and glance.</summary>
        public void OnShot(int shooter, int target, UnitStore store)
        {
            if (Mode != State.Live) return;
            if (shooter == UnitId)
            {
                string t = UnitType;
                if (Category == 0)
                {
                    // the squad's volley: this man's own shot is the big kick, his mates' a few softer cracks near him
                    ownAt = timeNow; ownTarget = target;   // his own round: on the fire clip's first frame (EndFrame)
                    if (t != "sniper") { QueueKick(.09f + R() * .05f, .45f); QueueKick(.22f + R() * .08f, .35f); }
                }
                else if (Category == 1)
                {
                    bool gun = t.Contains("tank") || t == "field_gun" || t == "sp_artillery" || t == "mech_infantry";
                    if (gun && t != "mech_infantry") { QueueKick(0f, 4.5f); trauma = Mathf.Min(1f, trauma + .55f); Blur = Mathf.Max(Blur, .55f); Exposure *= .8f; SightJolt = 1f; }
                    else for (int k = 0; k < (t == "mech_infantry" ? 3 : 5); k++) QueueKick(k * (t == "mech_infantry" ? .16f : .09f), t == "mech_infantry" ? 1.5f : .7f);
                    vehicleShot = true; ownTarget = target; vehicleHeavy = gun && t != "mech_infantry";
                }
                else for (int k = 0; k < 4; k++) QueueKick(k * .07f, .5f);   // a door gun or cannon burst
            }
            else if (target == UnitId)
            {
                threat = shooter; threatAt = timeNow;
                trauma = Mathf.Min(1f, trauma + (Category == 0 ? .16f : .1f));
                if (Category == 0) QueueKick(0f, -.35f);   // a flinch: the head ducks
            }
        }

        void QueueKick(float delay, float size)
        {
            if (kicks >= kickAt.Length) return;
            kickAt[kicks] = timeNow + delay; kickSize[kicks] = size; kicks++;
        }

        /// <summary>A blast (EffectsRenderer.Blast: map point, strength): close ones jolt, blur and white out the view.</summary>
        public void OnBlast(float3 p, float scale)
        {
            if (Mode != State.Live) return;
            float dx = p.x - EyeMap.x, dz = p.z - EyeMap.z, dy = p.y - EyeMap.y;
            float d = Mathf.Sqrt(dx * dx + dz * dz + dy * dy * .25f);
            float s = Mathf.Min(scale, 2.5f);
            float reach = .4f + s * 1.1f;   // 10 m plus ~28 m per unit of strength
            float k = Mathf.Clamp01(1f - d / reach);
            if (k <= 0f) return;
            k *= k;
            trauma = Mathf.Min(1f, trauma + k * (.5f + s * .35f));
            Blur = Mathf.Max(Blur, k * 1.2f);
            float near = Mathf.Clamp01(1f - d / (.18f + s * .32f));
            Whiteout = Mathf.Max(Whiteout, near * near * Mathf.Min(1f, .55f + s * .3f));
            if (near > .25f) Glitch = Mathf.Max(Glitch, near * .8f);
            if (near > .35f && Category == 0) { DeafenAt = timeNow; Deafen = Mathf.Max(Deafen, near); }
            QueueKick(0f, -1.5f * k * (Category == 2 ? .4f : 1f));
        }

        /// <summary>Before the world updates (after the command camera's own update): the view centres on the unit, so
        /// level of detail, sound, effects and weather treat it as the closest zoom, and the camera stands at last
        /// frame's pose for culling.</summary>
        public void BeginFrame(float dt, UnitStore store, UnitRenderer units)
        {
            timeNow = Time.time;
            StaticBurst = false;
            if (Mode == State.Off) return;
            if (Mode == State.Leaving)
            {
                leaveT += Mathf.Min(Time.deltaTime, .1f);
                Static = Mathf.Clamp01(1f - leaveT / .3f);
                Blur = Whiteout = 0f; Black = 0f;
                if (leaveT >= .3f) Mode = State.Off;
                return;
            }
            float udt = Mathf.Min(Time.deltaTime, .1f);   // trailer lane 2026-12-24: the game clock (was real time: a frame-locked capture ran every spring and wobble 6x fast)
            if (Mode == State.Live)
            {
                LiveTime += udt;
                bool alive = store.TryGet(UnitId, out var r) && r.Hp > 0 && (r.Flags & 16384) == 0;   // garrisoned (flag 16384): out of sight
                if (!alive) { Mode = State.Lost; LostTime = 0f; StaticBurst = true; RestoreUnit(units); }
                else
                {
                    Suppression = Mathf.MoveTowards(Suppression, ((r.Flags >> 20) & 3) / 3f, udt * 1.5f);
                    if (units.TryGetPosition(store, UnitId, out var xz)) rts.Focus = new Vector3(xz.x, rts.Focus.y, xz.y);
                }
            }
            else
            {
                LostTime += udt;
                if (LostTime > 2.1f) { Mode = State.Live; Exit(store, units); return; }
            }
            rts.Distance = rts.TargetDistance = rts.MinDistance;
            if (!fresh) Place();
        }

        void Place()
        {
            cam.transform.SetPositionAndRotation(eye, look);
            cam.fieldOfView = Mathf.Lerp(Fov, SightFov, SightView);
            cam.nearClipPlane = Mathf.Lerp(Category == 2 ? .01f : Category == 0 ? .0012f : .0025f, Mathf.Max(.0025f, sightNear), SightView * SightView);   // bodycam2: his own rifle a hand's width from the lens
            cam.farClipPlane = 150f;
            ViewLod.Set(eye, 0f, false);
        }

        /// <summary>After the units are drawn (their pose recorded): the camera's exact pose this frame.</summary>
        public void EndFrame(float dt, UnitStore store, UnitRenderer units)
        {
            if (!Viewing) return;
            float udt = Mathf.Min(Time.deltaTime, .1f);   // trailer lane 2026-12-24: the game clock (was real time: a frame-locked capture ran every spring and wobble 6x fast)
            float t = Time.time;
            var pov = units.Pov;
            bool current = pov.Frame == units.PovFrame && Mode == State.Live;
            if (!current && fresh) { Static = 1f; return; }   // nothing recorded yet: hold the static
            if (current)
            {
                Category = pov.Category; Kind = pov.KindName;
                if (units.PovFigureChanged) { units.PovFigureChanged = false; Glitch = 1f; Static = Mathf.Max(Static, .7f); fresh = true; }
            }

            // queued recoil kicks
            for (int k = 0; k < kicks; k++)
                if (timeNow >= kickAt[k])
                {
                    float size = kickSize[k];
                    if (size >= 0f)
                    {
                        kickPitchV -= size * (Category == 1 ? 26f : 38f) * (.8f + R() * .4f);
                        kickYawV += (R() - .5f) * size * 22f;
                        kickBackV -= size * (Category == 1 ? .006f : .004f);
                        trauma = Mathf.Min(1f, trauma + size * (Category == 0 ? .05f : .06f));
                        if (Category == 0) Exposure = Mathf.Min(Exposure * 1.06f, 1.6f);   // the muzzle flash lifts the frame
                    }
                    else { kickPitchV += -size * 30f; trauma = Mathf.Min(1f, trauma - size * .12f); }
                    kicks--; kickAt[k] = kickAt[kicks]; kickSize[k] = kickSize[kicks]; k--;
                }
            SpringSub(ref kickPitch, ref kickPitchV, 0f, 16f, .55f, udt);
            SpringSub(ref kickYaw, ref kickYawV, 0f, 12f, .7f, udt);
            SpringSub(ref kickBack, ref kickBackV, 0f, 20f, .6f, udt);

            // bodycam2: the mouse look, held to what the mount allows; left alone (and not driving) it settles back
            LookLimits(out float lookYawMax, out float lookUp, out float lookDown);
            LookYaw = lookYawMax < 179f ? Mathf.Clamp(LookYaw, -lookYawMax, lookYawMax) : Mathf.DeltaAngle(0f, LookYaw);
            LookPitch = Mathf.Clamp(LookPitch, -lookUp, lookDown);
            lookIdle += udt;
            if (lookIdle > 2f && !Driving) { float settle = 1f - Mathf.Exp(-udt / .7f); LookYaw -= LookYaw * settle; LookPitch -= LookPitch * settle; }

            trauma = Mathf.Max(0f, trauma - udt * .9f);
            Shake = Mathf.Max(trauma * trauma, Suppression * .18f);
            float shakeDeg = Shake * (Category == 2 ? 2.2f : 3.2f);
            var shakeRot = new Vector3(Noise(t * 21f, 1.3f), Noise(t * 19f, 4.1f), Noise(t * 17f, 7.7f)) * shakeDeg;

            Vector3 at; Quaternion rot;
            float baseYaw, wantYaw;
            if (Mode == State.Lost)
            {
                // the signal dies: an infantryman's camera drops and tips over, a hull's lurches
                float fall = Mathf.SmoothStep(0f, 1f, Mathf.Clamp01(LostTime / .55f));
                at = eye;
                if (Category == 0) at.y = Mathf.Lerp(eye.y, eye.y - Mathf.Max(0f, eyeHeight - .012f), fall * .08f + .0f);
                rot = look * Quaternion.Euler(fall * (Category == 0 ? 22f : 8f) * udt * 6f, 0f, fall * (Category == 0 ? 70f : 12f) * udt * 3f);
                eye = at; look = rot;
                Static = Mathf.Max(Static, Mathf.Clamp01(LostTime / .28f));
                Black = Mathf.Clamp01((LostTime - .55f) / .5f) * .85f;
                Blur = Mathf.Max(Blur, .6f);
                cam.transform.SetPositionAndRotation(eye, look);
                Place();
                EyeMap = MapSpace.ToMap(eye);
                return;
            }

            Speed = pov.Speed;
            if (pov.Category == 0)
            {
                // ---- on foot: a helmet camera. Eye height by stance (kneeling, prone), lower and shakier when suppressed.
                // bodycam2: when his rig drew him this frame the camera rides his head bone instead (below), so the view
                // follows his animation exactly: the gait's bob and sway, the aim, the reload, his body and head turning
                bool rigHead = units.PovHead(HelmetCam, out var headPos, out var headRot);
                float stand = .066f, h;
                switch (pov.Pose)
                {
                    case 5: case 6: case 9: h = .016f; break;    // prone, crawl, dive
                    case 7: h = .036f; break;                    // cowering
                    case 4: case 8: h = .052f; break;            // a crouching dash, a retreat
                    case 1: case 2: case 10: h = .042f; break;   // kneeling, deployed, working
                    default: h = Mathf.Lerp(stand, .042f, pov.Kneel); break;
                }
                h -= Suppression * .008f;
                if (eyeHeight < 0f || fresh) eyeHeight = h;
                SpringSub(ref eyeHeight, ref eyeHeightV, h, 7f, .9f, udt);
                // gait: two footfalls per cycle; vertical bob, lateral sway and roll, a small nod
                float ph = pov.Gait, loco = Mathf.Clamp01(pov.Loco), run = Mathf.Clamp01(pov.Run);
                float amp = loco * (.0011f + run * .0019f);
                float bob = -Mathf.Abs(Mathf.Sin(ph)) * amp * 2f + amp;
                float sway = Mathf.Cos(ph) * amp * .9f;
                float steps = Mathf.Floor(ph / Mathf.PI);
                if (!fresh && steps != stepPhaseLast && loco > .15f) { Steps++; StepStrength = .4f + run * .6f; kickPitchV += (1.2f + run * 2.6f) * loco * (rigHead ? .25f : .7f); }
                stepPhaseLast = steps;
                // stopping: the head dips forward and settles
                float decel = (lastSpeed - Speed) / Mathf.Max(udt, 1e-3f);
                if (decel > .25f) kickPitchV += Mathf.Min(decel, 2f) * 4f * udt * 60f * .1f;
                lastSpeed = Speed;
                baseYaw = MapSpace.Yaw(pov.Facing) * Mathf.Rad2Deg;
                // bodycam2: the mouse look turns his head up to 35 deg, then his body (drawn turned: UnitRenderer.PovBodyTurn,
                // applied from the next frame, so this frame's view adds the difference). While he is driven the look is
                // held in the world: his own turn toward where he walks is taken back out of it
                float oldBody = -units.PovBodyTurn * Mathf.Rad2Deg;
                float ownYaw = baseYaw - oldBody;
                if (Driving && !float.IsNaN(lastBodyYaw)) LookYaw -= Mathf.DeltaAngle(lastBodyYaw, ownYaw);
                lastBodyYaw = ownYaw;
                // shouldered, the head stays on the stock: the look turns his body and the rifle with it
                float headMax = 35f * (1f - Mathf.Clamp01(units.PovRaise));
                float headLook = Mathf.Clamp(LookYaw, -headMax, headMax), bodyLook = LookYaw - headLook;
                units.PovBodyTurn = -bodyLook * Mathf.Deg2Rad;
                float lookCorr = bodyLook - oldBody + headLook;
                float fwdYaw = baseYaw * Mathf.Deg2Rad;
                var fwd = new Vector3(Mathf.Sin(fwdYaw), 0f, Mathf.Cos(fwdYaw));
                var right = new Vector3(fwd.z, 0f, -fwd.x);
                at = pov.Point + Vector3.up * (eyeHeight + bob) + right * (sway + .003f) + fwd * (.004f + kickBack);
                // handheld: slow breathing drift and a restless head
                float breathRate = .28f + Breath * .45f;
                float breathe = Mathf.Sin(t * breathRate * Mathf.PI * 2f) * (.35f + Breath * .6f);
                float pitch = 4f + Suppression * 9f + breathe + Mathf.Cos(ph * 2f) * loco * (.5f + run) + Noise(t * .7f, 2.2f) * 1.4f;
                float roll = Mathf.Sin(ph) * loco * (.9f + run * 1.4f) - pov.TurnRate * 3.2f + Noise(t * .5f, 5.5f) * 1.2f;
                // bodycam2: the helmet turns with his head, and his head with his body: a few degrees of restless head
                // and a short lag (was 6 deg and .16 s, which floated the view off the man)
                float headYaw = Noise(t * .35f, 8.8f) * 3f;
                wantYaw = baseYaw + headYaw;
                // glance toward fire coming in (for a moment), then back where he faces
                if (timeNow - threatAt < 1.8f && threat > 0 && units.TryGetPosition(store, threat, out var tp))
                {
                    var me = MapSpace.ToMap(pov.Point);
                    float ty = MapSpace.Yaw(Mathf.Atan2(tp.x - me.x, tp.y - me.z)) * Mathf.Rad2Deg;
                    float off = Mathf.DeltaAngle(baseYaw, ty);
                    if (Mathf.Abs(off) < 150f) wantYaw = baseYaw + off * .55f * Mathf.Clamp01(1f - (timeNow - threatAt) / 1.8f);
                }
                wantYaw += lookCorr;
                if (fresh) { yaw = wantYaw; yawVel = 0f; }
                yaw = Mathf.SmoothDampAngle(yaw, wantYaw, ref yawVel, .13f, 600f, udt);   // trailer lane: .13 s (was .06: a path's corner snapped the view)
                SpringSub(ref attPitch, ref attPitchV, pitch, 14f, .8f, udt);
                SpringSub(ref attRoll, ref attRollV, roll, 14f, .8f, udt);
                MountPitch = -attPitch; MountRoll = attRoll;
                if (fresh) { attPitch = pitch; attRoll = roll; }
                rot = Quaternion.Euler(0f, yaw + kickYaw, 0f) * Quaternion.Euler(Mathf.Clamp(attPitch + kickPitch + LookPitch, -60f, 60f), 0f, attRoll) * Quaternion.Euler(shakeRot);
                if (rigHead)
                {
                    // on his helmet: the head bone's pose, plus what the clips do not carry (a glance toward fire coming
                    // in, a few degrees of restless head, the jolt of his own shots and the flinch of a near miss)
                    float extraYaw = Mathf.DeltaAngle(baseYaw, yaw);
                    float extraPitch = 1.5f + Suppression * 5f + Noise(t * .7f, 2.2f) * .8f + breathe * .5f;
                    float extraRoll = Noise(t * .5f, 5.5f) * .8f - pov.TurnRate * 1.5f;
                    if (!headHave || fresh) { headAt = headPos; headRotS = headRot; headHave = true; }
                    float hk = 1f - Mathf.Exp(-udt / .045f), hrk = 1f - Mathf.Exp(-udt / .07f);
                    headAt = Vector3.Lerp(headAt, headPos, hk); headRotS = Quaternion.Slerp(headRotS, headRot, hrk);
                    headPos = headAt; headRot = headRotS;
                    at = headPos + headRot * new Vector3(0f, 0f, kickBack);
                    // the head's heading, nod and tilt; a man lying prone or bent over the gun lifts his face to look ahead,
                    // so the nod is held between 25 deg up and 10 deg down, the tilt to half
                    var hf = headRot * Vector3.forward; var hr = headRot * Vector3.right;
                    float hYaw = Mathf.Atan2(hf.x, hf.z) * Mathf.Rad2Deg;
                    float hPitch = Mathf.Clamp(-Mathf.Asin(Mathf.Clamp(hf.y, -1f, 1f)) * Mathf.Rad2Deg, -25f, 10f);
                    float hRoll = -Mathf.Asin(Mathf.Clamp(hr.y, -1f, 1f)) * Mathf.Rad2Deg * .5f;
                    rot = Quaternion.Euler(0f, hYaw + extraYaw + kickYaw * .6f, 0f) * Quaternion.Euler(Mathf.Clamp(hPitch + extraPitch + kickPitch * .6f + LookPitch, -60f, 60f), 0f, hRoll + extraRoll) * Quaternion.Euler(shakeRot);
                    // shouldered (UnitRenderer.PovRaise): his cheek goes down onto the stock, so the camera comes down to the sight
                    // line just behind the optic and looks along the rifle: the raise brings the optic and handguard up into the
                    // lower middle of the frame, each shot kicks the view with it, and lowering it lifts the head back off the gun
                    float raise = Mathf.SmoothStep(0f, 1f, units.PovRaise);
                    SightInfo = "head";
                    if (raise <= .01f) adsHave = false;
                    if (raise > .01f && units.PovWeapon(OverSight, out var sightPos, out var sightRot))
                    {
                        var sf = sightRot * Vector3.forward;
                        float sYaw = Mathf.Atan2(sf.x, sf.z) * Mathf.Rad2Deg;
                        float sPitch = -Mathf.Asin(Mathf.Clamp(sf.y, -1f, 1f)) * Mathf.Rad2Deg;
                        var aimRot = Quaternion.Euler(0f, sYaw + kickYaw + headLook, 0f) * Quaternion.Euler(Mathf.Clamp(sPitch + 1.5f + kickPitch * .45f + extraPitch * .2f + LookPitch + breathe * .3f, -60f, 60f), Noise(t * .4f, 3.3f) * .35f, hRoll * .3f) * Quaternion.Euler(shakeRot);
                        // bodycam4 (coordinator: "a little sway and recoil kick when firing"): the eye trails the rifle by a few
                        // hundredths of a second and takes less of the kick than the gun does, and his breathing drifts the eye
                        // a little off the sight line, so the rifle visibly kicks up and settles and sways in the frame
                        if (!adsHave || fresh) { adsRot = aimRot; adsHave = true; }
                        adsRot = Quaternion.Slerp(adsRot, aimRot, 1f - Mathf.Exp(-udt * 16f));
                        aimRot = adsRot;
                        at = Vector3.Lerp(at, sightPos + sightRot * new Vector3(0f, 0f, kickBack), raise);
                        SightInfo = string.Format(System.Globalization.CultureInfo.InvariantCulture, "sight ok raise {0:F2} cam-sight {1:F4} pitch {2:F1}", raise, Vector3.Distance(at, sightPos), sPitch);
                        rot = Quaternion.Slerp(rot, aimRot, raise);
                    }
                }
                // his own round shows with the fire clip's first frame (or a third of a second after the event without a rig)
                bool firingNow = units.PovFiring;
                if (timeNow - ownAt < .6f && ((firingNow && !firingLast) || (!rigHead && timeNow - ownAt > .05f) || timeNow - ownAt > .35f))
                {
                    ownAt = -100f;
                    QueueKick(0f, 1.25f);
                    trauma = Mathf.Min(1f, trauma + .06f);
                    Vector3 mz, md;
                    if (rigHead && units.PovWeapon(Muzzle, out var mp, out var mr)) { mz = mp; md = mr * Vector3.forward; }
                    else { var lf = rot * Vector3.forward; mz = at + lf * .02f - (rot * Vector3.up) * .004f + (rot * Vector3.right) * .002f; md = lf; }
                    OwnShots++; OwnShot?.Invoke(mz, md, ownTarget, false);
                }
                firingLast = firingNow;
                if (!rigHead) headHave = false;
                Breath = Mathf.MoveTowards(Breath, Mathf.Clamp01(.15f + loco * .3f + run * .45f + Suppression * .45f + (timeNow - threatAt < 4f ? .25f : 0f)), udt * .25f);
            }
            else
            {
                // ---- a camera bolted to a hull, a turret or gun, or an airframe (bodycam2, 2026-12-23, user: "physically
                // attached ... as if bolted on"): the view IS the mount's rotation this frame, with no smoothing of its yaw
                // or attitude. What a real bolted mount adds is kept small: the bracket's own stiff spring (a few tenths of a
                // degree of lag and overshoot when the hull jolts), suspension and engine judder, the gun's kick. A drone's
                // camera is a stabilised gimbal ball: level, slewing after the airframe's heading.
                bool air = pov.Category == 2;
                bool gimbal = air && (Kind == "Drone" || Kind == "Swarm" || Kind == "Quad");
                var mountRot = pov.Rotation;
                var f = mountRot * Vector3.forward;
                baseYaw = Mathf.Atan2(f.x, f.z) * Mathf.Rad2Deg;
                var att = Quaternion.Inverse(Quaternion.Euler(0f, baseYaw, 0f)) * mountRot;
                var e = att.eulerAngles;
                float wantPitch = Mathf.DeltaAngle(0f, e.x), wantRoll = Mathf.DeltaAngle(0f, e.z);
                MountPitch = -wantPitch; MountRoll = wantRoll;
                // the mount's fixed down-angle: a hull or turret camera a few degrees, the helicopter's chin sight more
                float tilt = !air ? (Kind == "Tank" || Kind == "AutoTank" ? 2.5f : 5f) : Kind == "Heli" ? 10f : gimbal ? 34f : Kind == "Bomber" ? 9f : 6f;
                if (fresh) { attPitch = wantPitch; attRoll = wantRoll; attPitchV = attRollV = 0f; yaw = baseYaw; yawVel = 0f; }
                // the bracket: a stiff spring on the body's attitude (w 34 rad/s, damping .45), its lag clamped to 1.5 deg
                SpringSub(ref attPitch, ref attPitchV, wantPitch, 34f, .45f, udt);
                SpringSub(ref attRoll, ref attRollV, wantRoll, 34f, .45f, udt);
                attPitch = wantPitch + Mathf.Clamp(Mathf.DeltaAngle(wantPitch, attPitch), -1.5f, 1.5f);
                attRoll = wantRoll + Mathf.Clamp(Mathf.DeltaAngle(wantRoll, attRoll), -1.5f, 1.5f);
                float lagPitch = Mathf.DeltaAngle(wantPitch, attPitch), lagRoll = Mathf.DeltaAngle(wantRoll, attRoll);
                // engine and running gear: a buzz that grows with speed, track and wheel judder over the ground; rotor beat
                float speedK = Mathf.Clamp01(pov.Speed * 4f);
                float buzz = air ? (Kind == "Heli" ? .22f : gimbal ? .04f : .14f) : .06f + speedK * .28f;
                var vib = new Vector3(Noise(t * 31f, 1.9f), Noise(t * 27f, 6.1f) * .5f, Noise(t * 37f, 9.3f)) * buzz;
                if (!air && speedK > .05f) vib.x += Noise(t * 11f, 12.4f) * speedK * .35f;   // suspension judder (the hull's own pitch is in the mount)
                float decel = (lastSpeed - pov.Speed) / Mathf.Max(udt, 1e-3f);
                if (!air && decel > .15f) attPitchV += Mathf.Min(decel, 1.5f) * 24f * udt;   // braking: the bracket nods past the hull
                lastSpeed = pov.Speed;
                at = pov.Point + mountRot * new Vector3(0f, 0f, kickBack * 2f);
                if (gimbal)
                {
                    // stabilised: level horizon, the gimbal slewing after the heading (a quarter-second servo)
                    if (fresh) yaw = baseYaw;
                    yaw = Mathf.SmoothDampAngle(yaw, baseYaw, ref yawVel, .25f, 400f, udt);
                    rot = Quaternion.Euler(0f, yaw + kickYaw + LookYaw, 0f) * Quaternion.Euler(tilt + LookPitch + kickPitch * .3f, 0f, 0f) * Quaternion.Euler(vib + shakeRot * .4f);
                }
                else
                {
                    yaw = baseYaw;
                    // bodycam2: the mouse look turns the camera on its mount (about the mount's own up and right axes)
                    rot = mountRot * Quaternion.Euler(0f, LookYaw, 0f) * Quaternion.Euler(tilt + LookPitch + lagPitch + kickPitch, kickYaw, lagRoll) * Quaternion.Euler(vib + shakeRot);
                    // trailer pass 3: the gunner's sight looks along the gun (no hatch tilt, no free look), and the narrow lens
                    // takes the gun's jolt scaled down to what the optic shows: a hard shove up and back, then the settle
                    bool sightOk = GunnerSight && (Kind == "Tank" || Kind == "AutoTank");
                    SightView = Mathf.MoveTowards(SightView, sightOk ? 1f : 0f, udt * 5f);
                    if (SightView > 0f)
                    {
                        float k = SightFov / Mathf.Max(20f, Fov);
                        var sightRot = mountRot * Quaternion.Euler(lagPitch * k + kickPitch * k * 1.6f, kickYaw * k, lagRoll * .5f) * Quaternion.Euler(vib * k * 1.5f + shakeRot * k);
                        rot = Quaternion.Slerp(rot, sightRot, SightView);
                        // the sight's window, forward at the mantlet beside the gun
                        at += mountRot * new Vector3(-.012f, .004f, .03f) * pov.Scale * SightView;
                        sightNear = 1.05f * pov.Scale;   // and the near plane past the muzzle: the own gun never crosses the lens
                    }
                    float sy = Mathf.Atan2(f.x, f.z) * Mathf.Rad2Deg;
                    SightSlew = sightHave ? Mathf.Clamp01(Mathf.Abs(Mathf.DeltaAngle(sightYawLast, sy)) / Mathf.Max(udt, 1e-3f) / 40f) : 0f;
                    sightYawLast = sy; sightHave = true;
                }
                if (vehicleShot)
                {
                    vehicleShot = false;
                    var gf = pov.Rotation * Vector3.forward;
                    OwnShots++; OwnShot?.Invoke(pov.Point + gf * (vehicleHeavy ? .06f : .03f), gf, ownTarget, vehicleHeavy);
                }
                Breath = Mathf.MoveTowards(Breath, air ? 0f : .1f, udt * .3f);
                SightJolt = Mathf.Max(0f, SightJolt - udt * 2.2f);
            }

            // auto exposure (bodycam2): what the lens faces sets how bright the scene is: the sky and above all the sun
            // brighter, the ground darker. The frame takes that at once (SceneGain) and the sensor catches up after it, a
            // little faster stopping down than opening up, so turning into the sun flares the frame and turning away
            // leaves it dark for a moment before it opens
            var fwdDir = rot * Vector3.forward;
            Vector3 toSun = Vector3.up;
            var sun = RenderSettings.sun != null ? RenderSettings.sun : GpuCulling.Sun;
            if (sun != null) toSun = -sun.transform.forward;
            float facing = Vector3.Dot(fwdDir, toSun) * Mathf.Clamp01(toSun.y * 6f + .3f);
            Glare = Mathf.Clamp01((facing - .55f) / .4f);
            Glare *= Glare;
            var sv = cam.WorldToViewportPoint(at + toSun * 100f);
            SunView = sv.z > 0f ? new Vector2(sv.x, sv.y) : new Vector2(.5f, 3f);
            float scene = (1f + Mathf.Clamp01((facing - .1f) / .8f) * .45f + Mathf.Clamp01(fwdDir.y * 2.5f) * .2f) * (1f - Mathf.Clamp01(-fwdDir.y * 2f) * .12f);
            if (Whiteout > .05f) scene *= 1.4f;
            exposureTarget = 1f / scene;
            if (fresh) Exposure = exposureTarget * 1.2f;   // the sensor opens a little bright and settles
            Exposure = Mathf.Lerp(Exposure, exposureTarget, 1f - Mathf.Exp(-udt / (exposureTarget < Exposure ? .7f : 1.4f)));
            SceneGain = scene;
            // the brief shocks fade
            Whiteout = Mathf.Max(0f, Whiteout - udt * 1.4f);
            Blur = Mathf.Max(0f, Blur - udt * 1.6f);
            Glitch = Mathf.Max(0f, Glitch - udt * 3f);
            Static = Mathf.Max(0f, Static - udt / .35f);
            Black = 0f;

            // trailer pass 4 (user: "the mire shot clips below the mire"): the lens never goes under the Mire's heap; it rides
            // up over the tide at once and settles back slowly (CameraFloor)
            {
                var mp = MapSpace.ToMap(at);
                float top = CameraFloor.TopAt(mp.x, mp.z);
                if (top > float.NegativeInfinity)
                {
                    float need = top - at.y;
                    floorRise = need >= floorRise ? need : Mathf.Lerp(floorRise, need, 1f - Mathf.Exp(-udt * 1.5f));
                }
                else floorRise = Mathf.Lerp(floorRise, 0f, 1f - Mathf.Exp(-udt * 1.5f));
                if (floorRise > 0f) at.y += floorRise;
            }
            // trailer pass 4 lens: how fast the view swings sideways (for the turn blur: -1..1, + to the right)
            {
                float dYaw = fresh ? 0f : Mathf.DeltaAngle(look.eulerAngles.y, rot.eulerAngles.y);
                float want = Mathf.Clamp(dYaw / Mathf.Max(udt, 1e-3f) / 260f, -1f, 1f);
                want = Mathf.Sign(want) * Mathf.Max(0f, Mathf.Abs(want) - .25f) / .75f;
                TurnBlur = Mathf.Lerp(TurnBlur, want, 1f - Mathf.Exp(-udt / .05f));
            }
            eye = at; look = rot; fresh = false;
            units.PovEye = eye; units.PovEyeOk = true;   // bodycam2: the close figures' range (UnitRenderer.CloseSoldier.cs)
            Place();
            EyeMap = MapSpace.ToMap(eye);
        }

        /// <summary>Signed smooth noise in -1..1.</summary>
        static float Noise(float x, float seed) => (Mathf.PerlinNoise(x, seed) - .5f) * 2f;

        /// <summary>A damped spring toward a target (angular frequency w, damping ratio z), semi-implicit.</summary>
        static void Spring(ref float x, ref float v, float target, float w, float z, float dt)
        {
            v += (-2f * z * w * v - w * w * (x - target)) * dt;
            x += v * dt;
        }

        /// <summary><see cref="Spring"/> in substeps, stable for stiff springs at a slow frame.</summary>
        static void SpringSub(ref float x, ref float v, float target, float w, float z, float dt)
        {
            int n = Mathf.Clamp(Mathf.CeilToInt(w * dt / .35f), 1, 12);
            for (int i = 0; i < n; i++) Spring(ref x, ref v, target, w, z, dt / n);
        }
    }
}
