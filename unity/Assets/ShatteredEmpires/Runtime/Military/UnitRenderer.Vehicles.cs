using SE.Runtime.Rendering;
using Unity.Mathematics;
using UnityEngine;

namespace SE.Runtime.Military
{
    /// <summary>
    /// Motion pass (docs/art/MOTION.md, 2026-12-12): one hull attitude for every vehicle LOD. The spring-damper
    /// suspension (pitch, roll, and now heave) used to run only for the close-up model; the merged LOD beyond it was
    /// drawn flat and level, so at the usual battle zoom a tank slid over a hill like a counter on a map. Now every
    /// drawn vehicle tilts with the ground under its footprint, squats when it pulls away, dips its nose when it brakes,
    /// leans out of a turn, rocks back from its own gun and rides bumps on its springs (a body lagging the ground by
    /// centimetres, never sinking into it). Integrated once per slot per frame.
    /// </summary>
    public sealed partial class UnitRenderer
    {
        float[] accelSmooth = new float[0], heaveY = new float[0], heaveV = new float[0], treadTurn = new float[0];
        int[] attitudeFrame = new int[0];
        quaternion[] attitudeRot = new quaternion[0];
        float[] attitudeHeave = new float[0];
        SE.Core.World.TerrainView attView;   // this unit's view and posture, for the merged LOD (set in PassTwo)
        int attPosture;

        float[] turretVel = new float[0], turretAt = new float[0];
        int[] turretOwner = new int[0];
        /// <summary>bodycam2 (2026-12-23): a tank's main-gun elevation (rad, up positive), eased toward its target's height.</summary>
        float[] gunElev = new float[0];

        void EnsureVehicleMotion(int slots)
        {
            if (attitudeFrame.Length >= slots) return;
            int old = attitudeFrame.Length;
            System.Array.Resize(ref gunElev, slots);
            System.Array.Resize(ref accelSmooth, slots); System.Array.Resize(ref heaveY, slots); System.Array.Resize(ref heaveV, slots); System.Array.Resize(ref treadTurn, slots);
            System.Array.Resize(ref attitudeFrame, slots); System.Array.Resize(ref attitudeRot, slots); System.Array.Resize(ref attitudeHeave, slots);
            System.Array.Resize(ref turretVel, slots); System.Array.Resize(ref turretAt, slots); System.Array.Resize(ref turretOwner, slots);
            for (int i = old; i < slots; i++) { attitudeFrame[i] = int.MinValue; heaveY[i] = float.NaN; turretOwner[i] = -1; }
        }

        /// <summary>
        /// Turret traverse as a second-order system (motion pass 3, docs/art/MOTION.md): the turret's angular velocity
        /// ramps up at the motor's acceleration, is capped at the traverse rate, and is limited by the stopping distance
        /// so it settles onto the aim without overshoot. A target change therefore starts a smooth swing, not a jump to
        /// full rate (the showcase showed IFV and AA turrets swinging 14 degrees between frames 0.15 s apart). A turret
        /// not updated for a while (culled off screen) catches up with what it would have traversed meanwhile.
        /// </summary>
        void TurretSlew(int s, Kind kind, float want, float time, float dt)
        {
            float rate, accel;
            switch (kind)
            {
                case Kind.Tank: case Kind.AutoTank: rate = .75f; accel = 2.2f; break;     // ~43 deg/s, a heavy turret
                case Kind.SpGun: rate = .4f; accel = 1.1f; break;                          // a howitzer's mount
                case Kind.Ifv: rate = 1.15f; accel = 4f; break;                            // ~65 deg/s autocannon turret
                case Kind.AirDefense: rate = 1.4f; accel = 5f; break;
                case Kind.Launcher: rate = .7f; accel = 1.4f; break;                       // airhimars: the pod turntable (server POD .7)
                case Kind.ArmoredCar: case Kind.Technical: rate = 2.2f; accel = 9f; break;                      // a pintle mount swung by hand
                default: rate = 3.5f; accel = 30f; break;                                  // bodies: recoil direction only
            }
            if (turretOwner[s] != ids[s]) { turretOwner[s] = ids[s]; turretVel[s] = 0f; turretAt[s] = time; }
            float gap = time - turretAt[s];
            turretAt[s] = time;
            float err = Mathf.DeltaAngle(turret[s] * Mathf.Rad2Deg, want * Mathf.Rad2Deg) * Mathf.Deg2Rad;
            if (gap > .5f)
            {
                // unseen for a while: it kept traversing at its rate; arrive settled (or still swinging)
                turret[s] += Mathf.Clamp(err, -rate * gap, rate * gap);
                turretVel[s] = Mathf.Abs(err) > rate * gap ? Mathf.Sign(err) * rate : 0f;
                return;
            }
            if (dt <= 0f) return;
            float vWant = Mathf.Sign(err) * Mathf.Min(rate, Mathf.Sqrt(2f * accel * Mathf.Abs(err)) * .92f);
            turretVel[s] = Mathf.MoveTowards(turretVel[s], vWant, accel * dt);
            float step = turretVel[s] * dt;
            // settle: never step past the aim (the stopping-distance cap makes this a last-frame snap only)
            if (Mathf.Abs(step) >= Mathf.Abs(err) && Mathf.Sign(step) == Mathf.Sign(err) || Mathf.Abs(err) < .002f && Mathf.Abs(turretVel[s]) < .05f)
            { turret[s] = want; turretVel[s] = 0f; return; }
            turret[s] = Mathf.Repeat(turret[s] + step + math.PI, math.PI * 2f) - math.PI;
        }

        /// <summary>
        /// bodycam2 (2026-12-23): the main gun elevates toward what it aims at (the height difference over the range, plus a
        /// little superelevation with range), at a gun drive's ~11 deg/s, and settles back level when it has nothing to aim at.
        /// The drawn barrel and the turret-mounted body cam both follow it.
        /// </summary>
        void GunElevate(int s, float aimDy, float aimRange, float dt)
        {
            float want = aimRange > .05f ? Mathf.Clamp(Mathf.Atan2(aimDy, aimRange) + aimRange * .004f, -.12f, .3f) : 0f;
            gunElev[s] = Mathf.MoveTowards(gunElev[s], want, .19f * Mathf.Max(dt, 0f));
        }

        /// <summary>fb/polishmove: the rough-ground ride under a moving vehicle at p: pitch, roll and heave bumps in -.5 .. .5
        /// scaled by its speed (0 standing). Fixed fields over the map, so two hulls on the same track ride the same bumps.</summary>
        float RideBump(int slot, float3 p, out float roll, out float heave)
        {
            float amt = Mathf.Clamp01(Mathf.Abs(speed[slot]) / .45f);
            if (amt <= .01f) { roll = heave = 0f; return 0f; }
            roll = (Mathf.PerlinNoise(p.z * 2.9f + 11.3f, p.x * 2.9f + 5.1f) - .5f) * amt;
            heave = (Mathf.PerlinNoise(p.x * 3.7f + 23.9f, p.z * 3.7f + 17.2f) - .5f) * amt;
            return (Mathf.PerlinNoise(p.x * 2.3f + 3.7f, p.z * 2.3f + 41.1f) - .5f) * amt;
        }

        /// <summary>fb/polishmove: one road wheel's own travel over the rough ground (map units at scale 1), for the close model.</summary>
        float WheelBump(int slot, float sx, float sz) =>
            (Mathf.PerlinNoise(sx * 5.3f + 7.7f, sz * 5.3f + 2.9f) - .5f) * .016f * Mathf.Clamp01(Mathf.Abs(speed[slot]) / .45f);

        /// <summary>The hull's rotation (Unity space) this frame and its heave (map units, added to the ground height).</summary>
        quaternion HullAttitude(Kind kind, int slot, float3 p, float scale, float shotAge, SE.Core.World.TerrainView view, bool moving, int posture, out float heave)
        {
            if (attitudeFrame[slot] == frameNo) { heave = attitudeHeave[slot]; return attitudeRot[slot]; }
            bool fresh = attitudeFrame[slot] < frameNo - 2;   // not drawn for a while: start settled
            attitudeFrame[slot] = frameNo;
            float facing = yaw[slot];
            math.sincos(facing, out float sn, out float cs);
            bool tracked = kind == Kind.Tank || kind == Kind.AutoTank || kind == Kind.SpGun || kind == Kind.Ifv;
            // the ground under the footprint: nose and tail, left and right track
            float h = scale * .43f, w = scale * (tracked ? .3f : .26f);
            float f = view.GroundHeight(p.x + sn * h, p.z + cs * h) - view.GroundHeight(p.x - sn * h, p.z - cs * h);
            float r = view.GroundHeight(p.x + cs * w, p.z - sn * w) - view.GroundHeight(p.x - cs * w, p.z + sn * w);
            float pitch = Mathf.Clamp(-f / (h * 2), -.3f, .3f);
            float roll = Mathf.Clamp(r / (w * 2), -.28f, .28f);
            float dt = frameDt, rideHeave = 0f;
            if (fresh || dt <= 0f)
            {
                if (fresh) { suspensionPitch[slot] = pitch; suspensionRoll[slot] = roll; pitchRate[slot] = rollRate[slot] = 0f; lastSpeed[slot] = speed[slot]; accelSmooth[slot] = 0f; heaveY[slot] = p.y; heaveV[slot] = 0f; }
            }
            else
            {
                // weight transfer: squat on acceleration, nose dive on braking (harder), lean out of a turn
                float accel = (speed[slot] - lastSpeed[slot]) / dt;
                lastSpeed[slot] = speed[slot];
                // motion pass 3 (showcase logs): the server's speed wobbles a little (avoidance, corners), and at 7/s that
                // rocked a car's nose ±6° every second; a slower filter keeps real pull-aways and stops, not the wobble
                accelSmooth[slot] += (Mathf.Clamp(accel, -6f, 6f) - accelSmooth[slot]) * (1f - Mathf.Exp(-dt * 4f));
                float a = accelSmooth[slot];
                float transfer = a >= 0f ? a * (tracked ? .04f : .055f) : a * (tracked ? .06f : .08f);
                float targetPitch = pitch - Mathf.Clamp(transfer, -.065f, .05f);
                float lateral = turnRate[slot] * speed[slot];
                float targetRoll = roll + Mathf.Clamp(lateral * (tracked ? .1f : .16f), -.07f, .07f);
                if (!moving) targetPitch += Mathf.Sin(Time.time * 31f + slot) * .0015f;   // idling engine shudder
                if (posture == 6 && tracked) targetPitch -= .045f;   // hull-down (art round 2): nosed up against the crest, gun over it
                // fb/polishmove (2026-12-28, jank item 27: "tanks have no suspension bounce"): the map's height field is smooth at
                // a hull's length, so on the move nothing excited the springs. A ride over rough ground now does: two noise
                // fields over the map (bumps about half a hull apart) push pitch and roll, and a third the heave, scaled with
                // speed. The bumps pass at about the springs' own frequency at road pace, so the hull visibly rides and
                // rocks; wheeled hulls ride softer. Three Perlin samples a vehicle, no allocation.
                float ride = RideBump(slot, p, out float bumpRoll, out float bumpHeave);
                targetPitch += ride * (tracked ? .05f : .07f);
                targetRoll += bumpRoll * (tracked ? .035f : .05f);
                rideHeave = bumpHeave * (tracked ? .006f : .008f) * scale;
                float stiffness = tracked ? 55f : 70f, damping = tracked ? 11f : 7f;
                if (shotAge >= 0f && shotAge < .1f && Time.time - kickedAt[slot] > .4f && kind != Kind.Buggy && kind != Kind.Truck)
                {
                    kickedAt[slot] = Time.time;
                    // recoil: the hull pitches away from the gun's line of fire
                    float rel = Mathf.DeltaAngle(facing * Mathf.Rad2Deg, turret[slot] * Mathf.Rad2Deg) * Mathf.Deg2Rad;
                    float power = HullKick(kind, tracked);   // UnitRenderer.Recoil.cs: artillery hardest, the gun truck's MG barely
                    pitchRate[slot] -= Mathf.Cos(rel) * power;
                    rollRate[slot] -= Mathf.Sin(rel) * power;
                }
                float sdt = Mathf.Min(dt, 1f / 30f);
                // each track runs at the hull's turn rate times half the track base (a pivot: one forward, one back)
                if (tracked) treadTurn[slot] = (treadTurn[slot] + turnRate[slot] * dt * .28f * scale) % 1000f;
                pitchRate[slot] += (stiffness * (targetPitch - suspensionPitch[slot]) - damping * pitchRate[slot]) * sdt;
                rollRate[slot] += (stiffness * (targetRoll - suspensionRoll[slot]) - damping * rollRate[slot]) * sdt;
                suspensionPitch[slot] = Mathf.Clamp(suspensionPitch[slot] + pitchRate[slot] * sdt, -.34f, .34f);
                suspensionRoll[slot] = Mathf.Clamp(suspensionRoll[slot] + rollRate[slot] * sdt, -.32f, .32f);
                // heave: the body follows the ground on its springs (wheeled softer), never more than ~20 cm off it
                if (float.IsNaN(heaveY[slot]) || Mathf.Abs(heaveY[slot] - p.y) > .05f) { heaveY[slot] = p.y; heaveV[slot] = 0f; }
                float hk = tracked ? 120f : 80f, hd = tracked ? 17f : 10f;
                heaveV[slot] += (hk * (p.y + rideHeave - heaveY[slot]) - hd * heaveV[slot]) * sdt;
                heaveY[slot] += heaveV[slot] * sdt;
            }
            heave = float.IsNaN(heaveY[slot]) ? 0f : Mathf.Clamp(heaveY[slot] - p.y, -.008f, .012f);   // fb/polishmove: room for the ride (was -.004 .. .008)
            var rot = quaternion.EulerZXY(suspensionPitch[slot], MapSpace.Yaw(facing), suspensionRoll[slot]);
            attitudeRot[slot] = rot; attitudeHeave[slot] = heave;
            return rot;
        }
    }
}
