using System;
using SE.Core.Units;
using Unity.Mathematics;
using UnityEngine;

namespace SE.Runtime.Military
{
    /// <summary>
    /// Aircraft attitude (presentation only). The server flies fixed-wing aircraft with a limited, smoothly changing
    /// turn rate and helicopters with limited acceleration (server/sim/actionFlight.js); FlySnapshot follows that
    /// track on a Hermite curve. Here the attitude comes from the motion itself: helicopters pitch nose-down while
    /// accelerating and flare nose-up while braking, with a gentle hover bob when slow; jets pitch with their climb
    /// and dive (down into a gun or bombing run, up as they pull out). Bank is set in FlySnapshot from the turn.
    /// </summary>
    public sealed partial class UnitRenderer
    {
        float[] flPitch = new float[0], flVx = new float[0], flVz = new float[0], flAccel = new float[0], flTurn = new float[0];

        // airhimars (2026-12-20, coordinator: the raised flight heights put jets (3.4) and bombers (4.4) above the top of
        // the screen at the battle zoom). The drawn height is compressed with the camera, on the client only: the server
        // altitude (gameplay: AA, Spires, the worm) is untouched. Up to a knee (1.3, less when very close) an aircraft is
        // drawn at its true height, so helicopters and low fliers keep theirs; above the knee the height is squeezed so the
        // highest cruise (the bomber's 4.4) straight above the screen centre stays inside the top of the view (80% of the
        // half field of view, from the camera's distance, pitch and FOV). Zoomed out (beyond ~13 at the battle pitch)
        // nothing is compressed. The mapping is monotonic, so the order of heights and every climb and dive still read.
        // Every client consumer of an aircraft's height goes through DrawAlt: the model (and with it its cast shadow),
        // TryGetAirPose (gun runs, AA tracers, flares), TryGetDrawnPoint (selection, Commander.ScreenOf), and the event
        // points of missiles, flak and Spire globs (GameBootstrap).
        // AirSqueezeMin: close in, the squeeze stops at .3 so a dive (2.8 -> .52) still reads as one; the very highest
        // fliers may then leave the top of a close, low view, which shows only a small patch of ground anyway
        const float AirTop = 4.4f, AirKnee = 1.3f, AirFrame = .8f, AirSqueezeMin = .3f;
        static float airKnee = AirKnee, airSqueeze = 1f;

        /// <summary>Sets the height compression for this frame's camera (called from <see cref="Update"/>).</summary>
        static void SetAirZoom(float camDist, Camera cam)
        {
            float pitch = cam != null ? Mathf.Asin(Mathf.Clamp(-cam.transform.forward.y, -1f, 1f)) : 50f * Mathf.Deg2Rad;
            float half = (cam != null && !cam.orthographic ? cam.fieldOfView : 40f) * .5f * Mathf.Deg2Rad * AirFrame;
            // the highest point straight above the focus that is still inside the top of the view
            float top = camDist * (Mathf.Sin(pitch) + Mathf.Cos(pitch) * Mathf.Tan(Mathf.Clamp(half - pitch, -1.4f, 1.4f)));
            airKnee = Mathf.Min(AirKnee, .25f * camDist);
            airSqueeze = top >= AirTop ? 1f : Mathf.Clamp((top - airKnee) / (AirTop - airKnee), AirSqueezeMin, 1f);
        }

        public static float DrawAlt(float alt) => alt <= airKnee || airSqueeze >= 1f ? alt : airKnee + (alt - airKnee) * airSqueeze;

        void EnsureFlight(int n)
        {
            if (flPitch.Length >= n) return;
            Array.Resize(ref flPitch, n); Array.Resize(ref flVx, n); Array.Resize(ref flVz, n); Array.Resize(ref flAccel, n); Array.Resize(ref flTurn, n);
        }

        void ResetFlight(int s, float vx, float vz, float altitude)
        {
            flPitch[s] = 0; flVx[s] = vx; flVz[s] = vz; flAccel[s] = 0; flTurn[s] = 0;
        }

        /// <summary>Update the pitch of the aircraft in slot s from its smoothed velocity and climb rate.</summary>
        void FlightAttitude(int s, Kind kind, float vx, float vz, float climb, float dt)
        {
            if (dt <= 0f) return;
            float v = Mathf.Sqrt(vx * vx + vz * vz);
            // forward acceleration: the change of velocity along the direction of flight (smoothed)
            float ax = (vx - flVx[s]) / dt, az = (vz - flVz[s]) / dt;
            float forward = v > .02f ? (ax * vx + az * vz) / v : 0f;
            flAccel[s] = Mathf.Lerp(flAccel[s], Mathf.Clamp(forward, -6f, 6f), 1f - Mathf.Exp(-dt * 3f));
            flVx[s] = vx; flVz[s] = vz;
            float want;
            if (kind == Kind.Heli || kind == Kind.Drone || kind == Kind.Swarm)
            {
                // cruise attitude grows with speed; accelerating tips the nose down further, braking flares it up
                // motion pass 3: a touch more of both (a gunship at 2 u/s cruises ~8° nose-down; a hard stop flares ~10°
                // nose-up), as in Company of Heroes / Iron Harvest helicopters
                float cruise = Mathf.Clamp(v * .065f, 0f, .19f);
                want = Mathf.Clamp(cruise + flAccel[s] * .09f, -.26f, .36f);
            }
            else
            {
                // flight-path angle: nose down in a dive, up in a climb (positive pitch is nose-down)
                // nose-up is limited by airspeed (motion pass 3): a jet still rolling for takeoff while the server already
                // lifts it no longer stands on its tail (24° nose-up at walking pace); at flying speed the full angle
                want = Mathf.Clamp(-Mathf.Atan2(climb, Mathf.Max(.5f, v)), -.42f * Mathf.Clamp01(.25f + v / 2f), .42f);
            }
            flPitch[s] = Mathf.Lerp(flPitch[s], want, 1f - Mathf.Exp(-dt * 4f));
        }

        float AirPitch(int slot, Kind kind)
        {
            if (slot < flPitch.Length && airLive[slot]) return flPitch[slot];
            return kind == Kind.Heli ? Mathf.Clamp(speed[slot] * .12f, 0, .22f) : 0f;
        }

        /// <summary>A slow hover bob: noticeable for a helicopter holding still, fading out as it picks up speed.</summary>
        float HoverBob(int slot, Kind kind, float time, float phase)
        {
            if (kind != Kind.Heli && kind != Kind.Drone) return Mathf.Sin(time * .7f + phase) * .008f;
            float still = 1f - Mathf.Clamp01(speed[slot] / .8f);
            return Mathf.Sin(time * 1.1f + phase) * (.006f + .012f * still) + Mathf.Sin(time * 2.3f + phase * 1.7f) * .003f * still;
        }

        /// <summary>
        /// Drawn pose of an airborne unit (camera-independent base image): position with altitude and its heading.
        /// Used by gun-run effects so the muzzle flash and tracers leave the aircraft where it is drawn.
        /// </summary>
        public bool TryGetAirPose(UnitStore store, int id, out float3 mapPos, out float heading)
        {
            mapPos = default; heading = 0;
            if (!store.SlotOf.TryGetValue(id, out int s) || s >= px.Length || ids[s] != id || !airLive[s]) return false;
            mapPos = new float3(px[s], DrawAlt(airAlt[s]), pz[s]);   // airhimars: the drawn (zoom-compressed) height
            heading = airH[s];
            return true;
        }
    }
}
