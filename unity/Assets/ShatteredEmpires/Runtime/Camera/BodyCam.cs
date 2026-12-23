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

        public float Fov = 74f;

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
        float eyeHeight = -1f, eyeHeightV;
        float stepPhaseLast; float lastSpeed;
        float trauma;
        float exposureTarget = 1f;
        float timeNow;
        // queued recoil kicks (a squad's volley or an MG burst: several over a short time)
        readonly float[] kickAt = new float[8]; readonly float[] kickSize = new float[8]; int kicks;
        // the shooter whose fire last came in, for a glance toward him
        int threat; float threatAt = -100f;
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
            fresh = true; StaticBurst = true;
            eyeHeight = -1f;
            Exposure = 1.25f; exposureTarget = 1f;   // the sensor opens a little bright and settles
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
            units.PovUnit = -1; units.PovFigure = -1;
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
                    QueueKick(0f, 1f);
                    if (t != "sniper") { QueueKick(.09f + R() * .05f, .45f); QueueKick(.22f + R() * .08f, .35f); }
                }
                else if (Category == 1)
                {
                    bool gun = t.Contains("tank") || t == "field_gun" || t == "sp_artillery" || t == "mech_infantry";
                    if (gun && t != "mech_infantry") { QueueKick(0f, 4.5f); trauma = Mathf.Min(1f, trauma + .55f); Blur = Mathf.Max(Blur, .55f); Exposure *= .8f; }
                    else for (int k = 0; k < (t == "mech_infantry" ? 3 : 5); k++) QueueKick(k * (t == "mech_infantry" ? .16f : .09f), t == "mech_infantry" ? 1.5f : .7f);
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
                leaveT += Time.unscaledDeltaTime;
                Static = Mathf.Clamp01(1f - leaveT / .3f);
                Blur = Whiteout = 0f; Black = 0f;
                if (leaveT >= .3f) Mode = State.Off;
                return;
            }
            float udt = Mathf.Min(Time.unscaledDeltaTime, .1f);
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
            cam.fieldOfView = Fov;
            cam.nearClipPlane = Category == 2 ? .01f : .0025f;
            cam.farClipPlane = 150f;
            ViewLod.Set(eye, 0f, false);
        }

        /// <summary>After the units are drawn (their pose recorded): the camera's exact pose this frame.</summary>
        public void EndFrame(float dt, UnitStore store, UnitRenderer units)
        {
            if (!Viewing) return;
            float udt = Mathf.Min(Time.unscaledDeltaTime, .1f);
            float t = Time.unscaledTime;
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
            Spring(ref kickPitch, ref kickPitchV, 0f, 16f, .55f, udt);
            Spring(ref kickYaw, ref kickYawV, 0f, 12f, .7f, udt);
            Spring(ref kickBack, ref kickBackV, 0f, 20f, .6f, udt);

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
                // ---- on foot: a helmet camera. Eye height by stance (kneeling, prone), lower and shakier when suppressed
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
                Spring(ref eyeHeight, ref eyeHeightV, h, 7f, .9f, udt);
                // gait: two footfalls per cycle; vertical bob, lateral sway and roll, a small nod
                float ph = pov.Gait, loco = Mathf.Clamp01(pov.Loco), run = Mathf.Clamp01(pov.Run);
                float amp = loco * (.0011f + run * .0019f);
                float bob = -Mathf.Abs(Mathf.Sin(ph)) * amp * 2f + amp;
                float sway = Mathf.Cos(ph) * amp * .9f;
                float steps = Mathf.Floor(ph / Mathf.PI);
                if (!fresh && steps != stepPhaseLast && loco > .15f) { Steps++; StepStrength = .4f + run * .6f; kickPitchV += (2f + run * 5f) * loco; }
                stepPhaseLast = steps;
                // stopping: the head dips forward and settles
                float decel = (lastSpeed - Speed) / Mathf.Max(udt, 1e-3f);
                if (decel > .25f) kickPitchV += Mathf.Min(decel, 2f) * 4f * udt * 60f * .1f;
                lastSpeed = Speed;
                baseYaw = MapSpace.Yaw(pov.Facing) * Mathf.Rad2Deg;
                float fwdYaw = baseYaw * Mathf.Deg2Rad;
                var fwd = new Vector3(Mathf.Sin(fwdYaw), 0f, Mathf.Cos(fwdYaw));
                var right = new Vector3(fwd.z, 0f, -fwd.x);
                at = pov.Point + Vector3.up * (eyeHeight + bob) + right * (sway + .003f) + fwd * (.004f + kickBack);
                // handheld: slow breathing drift and a restless head
                float breathRate = .28f + Breath * .45f;
                float breathe = Mathf.Sin(t * breathRate * Mathf.PI * 2f) * (.35f + Breath * .6f);
                float pitch = 4f + Suppression * 9f + breathe + Mathf.Cos(ph * 2f) * loco * (.5f + run) + Noise(t * .7f, 2.2f) * 1.4f;
                float roll = Mathf.Sin(ph) * loco * (.9f + run * 1.4f) - pov.TurnRate * 3.2f + Noise(t * .5f, 5.5f) * 1.2f;
                float headYaw = Noise(t * .35f, 8.8f) * 6f;
                wantYaw = baseYaw + headYaw;
                // glance toward fire coming in (for a moment), then back where he faces
                if (timeNow - threatAt < 1.8f && threat > 0 && units.TryGetPosition(store, threat, out var tp))
                {
                    var me = MapSpace.ToMap(pov.Point);
                    float ty = MapSpace.Yaw(Mathf.Atan2(tp.x - me.x, tp.y - me.z)) * Mathf.Rad2Deg;
                    float off = Mathf.DeltaAngle(baseYaw, ty);
                    if (Mathf.Abs(off) < 150f) wantYaw = baseYaw + off * .55f * Mathf.Clamp01(1f - (timeNow - threatAt) / 1.8f);
                }
                if (fresh) { yaw = wantYaw; yawVel = 0f; }
                yaw = Mathf.SmoothDampAngle(yaw, wantYaw, ref yawVel, .16f, 600f, udt);
                Spring(ref attPitch, ref attPitchV, pitch, 9f, .8f, udt);
                Spring(ref attRoll, ref attRollV, roll, 9f, .8f, udt);
                if (fresh) { attPitch = pitch; attRoll = roll; }
                rot = Quaternion.Euler(0f, yaw + kickYaw, 0f) * Quaternion.Euler(attPitch + kickPitch, 0f, attRoll) * Quaternion.Euler(shakeRot);
                Breath = Mathf.MoveTowards(Breath, Mathf.Clamp01(.15f + loco * .3f + run * .45f + Suppression * .45f + (timeNow - threatAt < 4f ? .25f : 0f)), udt * .25f);
            }
            else
            {
                // ---- a mount on a hull or an airframe: the body's attitude, ridden loosely (vehicles) or stiffly (aircraft)
                var f = pov.Rotation * Vector3.forward;
                baseYaw = Mathf.Atan2(f.x, f.z) * Mathf.Rad2Deg;
                var att = Quaternion.Inverse(Quaternion.Euler(0f, baseYaw, 0f)) * pov.Rotation;
                var e = att.eulerAngles;
                float wantPitch = Mathf.DeltaAngle(0f, e.x), wantRoll = Mathf.DeltaAngle(0f, e.z);
                bool air = pov.Category == 2;
                float tilt = !air ? 5f : Kind == "Heli" ? 13f : Kind == "Drone" || Kind == "Swarm" ? 34f : Kind == "Bomber" ? 9f : 6f;
                if (fresh) { attPitch = wantPitch; attRoll = wantRoll; yaw = baseYaw; yawVel = 0f; }
                // vehicles: an underdamped mount, so ruts and halts jolt it; aircraft: a stiff gimballed nose camera
                Spring(ref attPitch, ref attPitchV, wantPitch, air ? 10f : 13f, air ? .85f : .38f, udt);
                Spring(ref attRoll, ref attRollV, wantRoll, air ? 10f : 13f, air ? .85f : .4f, udt);
                yaw = Mathf.SmoothDampAngle(yaw, baseYaw + Noise(t * .3f, 3.3f) * (air ? 1.5f : 2.5f), ref yawVel, air ? .08f : .14f, 900f, udt);
                // engine: a buzz that grows with speed; rotor beat on a helicopter
                float speedK = Mathf.Clamp01(pov.Speed * 4f);
                float buzz = air ? (Kind == "Heli" ? .28f : Kind == "Drone" || Kind == "Swarm" ? .12f : .18f) : .07f + speedK * .35f;
                var vib = new Vector3(Noise(t * 31f, 1.9f), Noise(t * 27f, 6.1f), Noise(t * 37f, 9.3f)) * buzz;
                if (!air && speedK > .05f) vib.x += Noise(t * 4f, 12.4f) * speedK * 1.2f;   // terrain: slow pitching over the ground
                float decel = (lastSpeed - pov.Speed) / Mathf.Max(udt, 1e-3f);
                if (!air && decel > .15f) attPitchV += Mathf.Min(decel, 1.5f) * 30f * udt;   // braking: the hull and the camera nod
                lastSpeed = pov.Speed;
                at = pov.Point + pov.Rotation * new Vector3(0f, 0f, kickBack * 2f);
                rot = Quaternion.Euler(0f, yaw + kickYaw, 0f) * Quaternion.Euler(attPitch + tilt + kickPitch, 0f, attRoll) * Quaternion.Euler(vib + shakeRot);
                Breath = Mathf.MoveTowards(Breath, air ? 0f : .1f, udt * .3f);
            }

            // auto exposure: the sensor brightens toward the ground, darkens toward the sky, and catches up slowly
            var fwdDir = rot * Vector3.forward;
            exposureTarget = 1f - Mathf.Clamp01(fwdDir.y * 2.5f) * .3f + Mathf.Clamp01(-fwdDir.y * 2f) * .12f;
            if (Whiteout > .05f) exposureTarget *= .7f;
            Exposure = Mathf.Lerp(Exposure, exposureTarget, 1f - Mathf.Exp(-udt / 1.2f));
            // the brief shocks fade
            Whiteout = Mathf.Max(0f, Whiteout - udt * 1.4f);
            Blur = Mathf.Max(0f, Blur - udt * 1.6f);
            Glitch = Mathf.Max(0f, Glitch - udt * 3f);
            Static = Mathf.Max(0f, Static - udt / .35f);
            Black = 0f;

            eye = at; look = rot; fresh = false;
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
    }
}
