using System;
using SE.Core.Units;
using SE.Core.World;
using SE.Runtime.Rendering;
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
        float[] flPitch = new float[0], flVx = new float[0], flVz = new float[0], flAccel = new float[0], flTurn = new float[0], flSide = new float[0];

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
        // fb/cleanup (2026-12-22, user: "the strategic bomber should fly 2x as high and it's okay if it leaves the camera a
        // little bit"): the bomber now cruises at 8.8 (runs at 6.6). Every height up to AirTop (4.4) maps exactly as before,
        // so the jets, Warthogs and helicopters look unchanged. Above AirTop a second segment runs on to AirTopHigh (8.8),
        // squeezed so the bomber's cruise straight above the screen centre lands just past the top edge of the view
        // (AirFrameOut: 110% of the half field of view). At the battle zoom a bomber overhead may leave the frame a little.
        // Zoomed out, where nothing is squeezed, it flies at its true doubled height.
        const float AirTop = 4.4f, AirTopHigh = 8.8f, AirKnee = 1.3f, AirFrame = .8f, AirFrameOut = 1.1f, AirSqueezeMin = .3f;
        static float airKnee = AirKnee, airSqueeze = 1f, airTopDrawn = AirTop, airSqueezeHigh = 1f;

        /// <summary>Sets the height compression for this frame's camera (called from <see cref="Update"/>).</summary>
        static void SetAirZoom(float camDist, Camera cam)
        {
            // bodycam: seen from a unit's own eye aircraft fly at their true heights (no squeeze that follows the camera's pitch)
            if (PovTrueHeights) { airKnee = AirKnee; airSqueeze = 1f; airTopDrawn = AirTop; airSqueezeHigh = 1f; return; }
            float pitch = cam != null ? Mathf.Asin(Mathf.Clamp(-cam.transform.forward.y, -1f, 1f)) : 50f * Mathf.Deg2Rad;
            float fovHalf = (cam != null && !cam.orthographic ? cam.fieldOfView : 40f) * .5f * Mathf.Deg2Rad;
            // the highest point straight above the focus that is still inside the top of the view
            float Top(float frame) => camDist * (Mathf.Sin(pitch) + Mathf.Cos(pitch) * Mathf.Tan(Mathf.Clamp(fovHalf * frame - pitch, -1.4f, 1.4f)));
            float top = Top(AirFrame);
            airKnee = Mathf.Min(AirKnee, .25f * camDist);
            airSqueeze = top >= AirTop ? 1f : Mathf.Clamp((top - airKnee) / (AirTop - airKnee), AirSqueezeMin, 1f);
            airTopDrawn = AirTop <= airKnee || airSqueeze >= 1f ? AirTop : airKnee + (AirTop - airKnee) * airSqueeze;
            float topOut = Top(AirFrameOut);
            airSqueezeHigh = topOut >= airTopDrawn + (AirTopHigh - AirTop) ? 1f : Mathf.Clamp((topOut - airTopDrawn) / (AirTopHigh - AirTop), AirSqueezeMin, 1f);
        }

        public static float DrawAlt(float alt)
            => alt > AirTop ? airTopDrawn + (alt - AirTop) * airSqueezeHigh
            : alt <= airKnee || airSqueeze >= 1f ? alt : airKnee + (alt - airKnee) * airSqueeze;

        void EnsureFlight(int n)
        {
            if (flPitch.Length >= n) return;
            Array.Resize(ref flPitch, n); Array.Resize(ref flVx, n); Array.Resize(ref flVz, n); Array.Resize(ref flAccel, n); Array.Resize(ref flTurn, n); Array.Resize(ref flSide, n);
            Array.Resize(ref flRef, n); Array.Resize(ref flLift, n); Array.Resize(ref flAhead, n);
        }

        // fb/cleanup (2026-12-22, user: "planes shouldn't so tightly sit at their height above the ground, they should slowly
        // adjust to new ground heights"). The server's altitude is height above the ground. Drawn as ground(x, z) + altitude,
        // every aircraft traced each hill and valley beneath it. Now the height is measured from a terrain reference that
        // follows the ground slowly. Its target is the highest ground under the aircraft and along its track ahead (up to
        // TerrainLook seconds, at most TerrainReach units), so the aircraft starts climbing before a ridge. The reference
        // then eases toward the target at a limited climb rate (TerrainClimb) and a slower descent rate (TerrainSink), so the
        // aircraft settles gently into a valley after a crest. flLift is the reference's height over the local ground.
        // DrawnAlt adds it to the drawn altitude, faded in from the ground (TerrainBlend), so take-off, landing and
        // touch-and-go servicing stay on the real ground. A floor keeps the aircraft at least TerrainClear above the local
        // ground (or at its own altitude, if lower), so it never clips a mountain.
        // Client only: the server has no terrain under its aircraft (AA range is horizontal; the Mire's reach and Spire hits
        // compare altitudes above the ground). Every client consumer of an aircraft's height reads DrawnAlt or DrawnAltitude.
        // That covers the model and its shadow, TryGetAirPose, TryGetDrawnPoint, AA turret aim, and the GameBootstrap event
        // points (bomb release, missiles, flak, flares, Spire globs). Weapon effects therefore leave the aircraft where it is
        // drawn.
        float[] flRef = new float[0], flLift = new float[0];
        // fb/farfps: the highest ground along the track ahead (the four look-ahead samples), refreshed every fourth frame per
        // aircraft, staggered by slot. GroundHeight is the full drawn-surface function (sectors, coast, pads, craters): five
        // calls per aircraft per frame were ~2 ms at 8,000 units. The reference eases with a ~1 s time constant, so a target
        // a few frames old does not show; the ground under the aircraft is still read every frame. -perf-legacy airlook.
        float[] flAhead = new float[0];
        TerrainView airGround;   // set each frame in Update
        const float TerrainLook = 2.6f, TerrainReach = 7f, TerrainClimb = .55f, TerrainSink = .22f, TerrainClear = .3f, TerrainBlend = .5f;
        static readonly float[] TerrainAhead = { 0f, .2f, .4f, .65f, 1f };   // look-ahead sample points, as shares of the reach

        /// <summary>Advance slot s's terrain reference; returns the reference's vertical speed (world units/s, for the pitch).</summary>
        float FollowTerrain(int s, float x, float z, float vx, float vz, float dt, bool reset)
        {
            if (PerfFlags.OffAirTerrain) { flLift[s] = 0f; return 0f; }   // -perf-off airterrain: the old fixed height over the ground (before shots)
            var view = airGround;
            float here = view.GroundHeight(x, z);
            float v = Mathf.Sqrt(vx * vx + vz * vz);
            float reach = Mathf.Min(TerrainReach, v * TerrainLook);
            float target = here;
            if (reset || dt <= 0f || PerfFlags.LegacyAirLook || ((frameNo + s) & 3) == 0)
            {
                float ahead = float.NegativeInfinity;
                if (reach > .05f)
                {
                    float dx = vx / v, dz = vz / v;
                    for (int k = 1; k < TerrainAhead.Length; k++)
                    {
                        float d = reach * TerrainAhead[k];
                        ahead = Mathf.Max(ahead, view.GroundHeight(x + dx * d, z + dz * d));
                    }
                }
                flAhead[s] = ahead;
            }
            target = Mathf.Max(target, flAhead[s]);
            if (reset || dt <= 0f) { flRef[s] = target; flLift[s] = target - here; return 0f; }
            float before = flRef[s];
            float gap = target - flRef[s];
            // an eased approach (about a second's time constant), capped at the climb and sink rates
            flRef[s] += Mathf.Clamp(gap * 1.2f, -TerrainSink, TerrainClimb) * dt;
            flLift[s] = flRef[s] - here;
            return (flRef[s] - before) / dt;
        }

        /// <summary>Slot s's drawn height above the local ground for server altitude alt: zoom-compressed (DrawAlt) plus the terrain lift.</summary>
        float DrawnAlt(int s, float alt)
        {
            float drawn = DrawAlt(alt);
            if (s >= flLift.Length) return drawn;
            float blend = Mathf.Clamp01((alt - .12f) / TerrainBlend);
            return Mathf.Max(drawn + flLift[s] * blend, Mathf.Min(drawn, TerrainClear));
        }

        /// <summary>
        /// Aircraft id's drawn height above the ground under it for a server altitude (an event's), with its terrain lift; for
        /// an aircraft not drawn, the zoom-compressed height alone.
        /// </summary>
        public float DrawnAltitude(UnitStore store, int id, float alt)
            => id > 0 && store.SlotOf.TryGetValue(id, out int s) && s < ids.Length && ids[s] == id && s < airLive.Length && airLive[s] ? DrawnAlt(s, alt) : DrawAlt(alt);

        void ResetFlight(int s, float vx, float vz, float altitude)
        {
            flPitch[s] = 0; flVx[s] = vx; flVz[s] = vz; flAccel[s] = 0; flTurn[s] = 0; flSide[s] = 0;
        }

        /// <summary>Update the pitch of the aircraft in slot s from its smoothed velocity and climb rate.</summary>
        void FlightAttitude(int s, Kind kind, float vx, float vz, float climb, float dt)
        {
            if (dt <= 0f) return;
            float v = Mathf.Sqrt(vx * vx + vz * vz);
            // forward acceleration: the change of velocity along the direction of flight (smoothed)
            float ax = (vx - flVx[s]) / dt, az = (vz - flVz[s]) / dt;
            float forward = v > .02f ? (ax * vx + az * vz) / v : 0f;
            // fb/heli: a helicopter's attitude is in its body frame (its nose is not always along its track: it side-slips and
            // pedal-turns while lining up a shot): pitch from the speed and acceleration along the nose, roll into a side-slip
            float hx = 0f, hz = 0f, vSide = 0f, aSide = 0f, vFore = v;
            if (kind == Kind.Heli)
            {
                hx = Mathf.Sin(airH[s]); hz = Mathf.Cos(airH[s]);
                vFore = vx * hx + vz * hz; forward = ax * hx + az * hz;
                vSide = vx * hz - vz * hx; aSide = ax * hz - az * hx;
                flSide[s] = Mathf.Lerp(flSide[s], Mathf.Clamp(vSide * .1f + aSide * .05f, -.22f, .22f), 1f - Mathf.Exp(-dt * 3f));
            }
            flAccel[s] = Mathf.Lerp(flAccel[s], Mathf.Clamp(forward, -6f, 6f), 1f - Mathf.Exp(-dt * 3f));
            flVx[s] = vx; flVz[s] = vz;
            float want;
            if (kind == Kind.Heli || kind == Kind.Drone || kind == Kind.Swarm || kind == Kind.Quad)
            {
                // cruise attitude grows with speed; accelerating tips the nose down further, braking flares it up
                // motion pass 3: a touch more of both (a gunship at 2 u/s cruises ~8° nose-down; a hard stop flares ~10°
                // nose-up), as in Company of Heroes / Iron Harvest helicopters
                float cruise = kind == Kind.Heli ? Mathf.Clamp(vFore * .065f, -.08f, .19f) : Mathf.Clamp(v * .065f, 0f, .19f);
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
            if (kind != Kind.Heli && kind != Kind.Drone && kind != Kind.Quad) return Mathf.Sin(time * .7f + phase) * .008f;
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
            mapPos = new float3(px[s], DrawnAlt(s, airAlt[s]), pz[s]);   // airhimars: the drawn (zoom-compressed) height; fb/cleanup: with the terrain lift
            heading = airH[s];
            return true;
        }

        // ---------------------------------------------------------------- weapon rails (fb/heli 2026-12-23)
        // user: "The helicopter should launch the missiles straight in front of it, this will help with the body cam as well".
        // The drawn pose of each aircraft (map position, Unity rotation with pitch and bank, model scale) is noted as it is
        // drawn (AddAircraft), so a launch event can leave from the weapon it came from as drawn this frame: the helicopter's
        // rocket pods and missile racks on its stub wings (tools/blender/build_military.py helicopter), the Warthog's
        // pods, the fighter jet's wing rails. Rounds alternate sides. Per-slot arrays, grown with the slots; no allocation
        // per launch or frame.
        float3[] poseAt = new float3[0];
        quaternion[] poseRot = new quaternion[0];
        float[] poseScale = new float[0];
        int[] poseFrame = new int[0];
        byte[] railNext = new byte[0];

        void NoteAirPose(int s, float3 pos, quaternion rot, float scale)
        {
            if (s >= poseAt.Length)
            {
                int n = Math.Max(s + 1, ids.Length);
                Array.Resize(ref poseAt, n); Array.Resize(ref poseRot, n); Array.Resize(ref poseScale, n); Array.Resize(ref poseFrame, n); Array.Resize(ref railNext, n);
            }
            poseAt[s] = pos; poseRot[s] = rot; poseScale[s] = scale; poseFrame[s] = frameNo;
        }

        /// <summary>
        /// fb/heli: the mouth of the weapon rail aircraft <paramref name="id"/> launches from, as drawn this frame, and the
        /// rail's axis (the airframe's nose, with its pitch), both in map space. <paramref name="missile"/>: the outboard
        /// missile rack (the helicopter's anti-tank missile), else the rocket pods. False when the aircraft is not drawn.
        /// </summary>
        public bool TryAirRail(UnitStore store, int id, bool missile, out float3 mouth, out float3 axis)
        {
            mouth = default; axis = default;
            if (!store.SlotOf.TryGetValue(id, out int s) || s >= ids.Length || ids[s] != id || s >= poseAt.Length || frameNo - poseFrame[s] > 2) return false;
            var kind = kindOf[s];
            if (!IsAir(kind)) return false;
            float side = (railNext[s] ^= 1) == 0 ? -1f : 1f;
            float size; float3 local;
            switch (kind)
            {
                // helicopter (build_military.helicopter, x side, z up, y forward -> Unity (x, z, y)): the rocket pod's mouth at
                // (.135, .105, .08), the four-missile rack's tips at (.215, .094, .055)
                case Kind.Heli: size = .28f; local = missile ? new float3(side * .27f, .111f, .08f) : new float3(side * .175f, .114f, .096f); break;   // aircombat: the rebuilt gunship's rack and pod mouths
                case Kind.Fighter: size = .48f; local = new float3(side * .33f, -.095f, .12f); break;    // the Warthog's wing stores (x .33)
                case Kind.Jet: size = .48f; local = new float3(side * .3f, -.05f, .1f); break;
                case Kind.Bomber: size = .64f; local = new float3(0f, -.06f, .05f); break;
                default: size = .12f; local = new float3(side * .1f, -.05f, .1f); break;
            }
            var rot = poseRot[s];
            var at = MapSpace.W(poseAt[s]) + math.rotate(rot, local * size * poseScale[s]);
            mouth = MapSpace.W(at);
            axis = math.normalizesafe(MapSpace.W(math.rotate(rot, new float3(0, 0, 1))), new float3(0, 0, 1));
            return true;
        }
    }
}
