using SE.Runtime.Rendering;
using Unity.Mathematics;

namespace SE.Runtime.Effects
{
    /// <summary>
    /// aircombat (2026-12-28, user: "All AA should launch small missiles that are fast, but easily avoided with flares or
    /// chaff"): every anti-aircraft weapon (the mobile air defense, the AA battery, perimeter and city AA, the SAM kit and
    /// MANPADS) launches a small guided missile, drawn here rather than as a tracer stream and flak.
    ///
    /// - Launch: a small hot pop and a puff of grey smoke at the tube.
    /// - Flight: a short boost out along the tube, then pursuit of the aircraft as it is drawn (the <see cref="AirTrack"/>
    ///   callback), so it closes on the aircraft wherever the client flight model puts it. A bright exhaust and, quality
    ///   permitting, a thin white smoke trail laid by distance travelled.
    /// - A decoyed missile (server dc) closes on the aircraft for the first ~40% of its flight, then veers off onto the
    ///   flares or chaff behind and below it and bursts there with a pale harmless pop; one that sees through them, or met
    ///   no decoys, bursts on the aircraft (a small proximity flash, shrapnel and a dark puff).
    /// Budget: at most <see cref="AAMissileCap"/> in flight (older ones finish; new ones past the cap are not drawn), about
    /// 2-3 particles a missile a frame, trail puffs only when <see cref="Intensity"/> allows. No allocation.
    /// </summary>
    public sealed partial class EffectsRenderer
    {
        /// <summary>Where aircraft <c>id</c> is drawn (map space, at altitude); false when it is not drawn.</summary>
        public delegate bool AirPoseFn(int id, out float3 position);
        /// <summary>Set by the bootstrap: the drawn pose of an aircraft, which an AA missile pursues.</summary>
        public AirPoseFn AirTrack;

        struct AAMissile
        {
            public float3 Pos, Last, Dir, Aim, Decoy, Shown;
            public float Age, Duration, Scale, Trail;
            public int Target;
            public bool Decoyed, Chaff, Sam, Started;
        }
        public const int AAMissileCap = 64;
        readonly AAMissile[] aaMissiles = new AAMissile[AAMissileCap];
        int aaMissileCount;
        /// <summary>Diagnostics (captures and tests): AA missiles launched, decoyed and bursting on aircraft since start.</summary>
        public int AAMissilesLaunched, AAMissilesDecoyed, AAMissilesHit;

        /// <summary>
        /// A small AA missile from <paramref name="muzzle"/> at aircraft <paramref name="target"/> (drawn now at
        /// <paramref name="aim"/>), flying <paramref name="duration"/> s. <paramref name="axis"/>: the tube's axis (zero: up
        /// and toward the aircraft). Decoyed: it veers onto <paramref name="decoy"/> (map point among the decoys);
        /// <paramref name="sam"/>: the heavier SAM round; <paramref name="scale"/> grows with camera distance.
        /// </summary>
        public void AAMissileLaunch(float3 muzzle, int target, float3 aim, float3 axis, float duration, bool decoyed, float3 decoy, bool chaff, bool sam, float scale, float delay = 0f)
        {
            if (aaMissileCount >= aaMissiles.Length) return;
            var toward = math.normalizesafe(aim - muzzle, Up);
            var dir = math.lengthsq(axis) > 1e-6f ? math.normalize(axis) : math.normalizesafe(toward + Up * .6f, Up);
            aaMissiles[aaMissileCount++] = new AAMissile
            {
                Pos = muzzle, Last = muzzle, Shown = muzzle, Dir = dir, Aim = aim, Decoy = decoy,
                Age = -math.max(0f, delay), Duration = math.max(.15f, duration), Scale = math.max(1f, scale),
                Target = target, Decoyed = decoyed, Chaff = chaff, Sam = sam,
            };
            AAMissilesLaunched++;
            if (delay <= 0f) { AAMissilePop(muzzle, dir, math.max(1f, scale), sam); aaMissiles[aaMissileCount - 1].Started = true; }
        }

        /// <summary>The launch: a hot pop at the tube mouth and a small puff of grey smoke blown back out of it.</summary>
        void AAMissilePop(float3 at, float3 dir, float scale, bool sam)
        {
            float s = (sam ? 1.3f : 1f) * math.min(scale, 2.6f);
            Emit(at + dir * .01f, float3.zero, math.max(.018f * s, PixelWorld(8f)), math.max(.07f * s, PixelWorld(16f)), .07f, new float3(1f, .95f, .8f), new float3(1f, .55f, .2f), 1f, true, 2.6f);
            Emit(at, -dir * .12f * s + new float3(0, .03f, 0), .02f * s, .09f * s, 1.1f + R() * .5f, new float3(.72f, .72f, .7f), new float3(.82f, .82f, .8f), .42f, false, 0, 2f, .02f);
            if (Intensity > .6f)
                Emit(at - dir * .02f, -dir * .2f * s + RandDir() * .03f, .014f * s, .06f * s, .8f + R() * .3f, new float3(.66f, .66f, .64f), new float3(.78f, .78f, .76f), .3f, false, 0, 2.4f, .015f);
            FlashLight(at, 1.1f, .5f + s * .2f, .02f, .07f);
        }

        void UpdateAAMissiles(float dt)
        {
            for (int i = 0; i < aaMissileCount; i++)
            {
                ref var m = ref aaMissiles[i];
                if (m.Age < 0f)
                {
                    m.Age += dt;
                    if (m.Age >= 0f) { AAMissilePop(m.Pos, m.Dir, m.Scale, m.Sam); m.Started = true; m.Age = 0f; }
                    continue;
                }
                m.Age += dt;
                // pursuit: the aircraft as drawn now (else the last place it was seen)
                if (m.Target > 0 && AirTrack != null && AirTrack(m.Target, out var drawn)) m.Aim = drawn;
                float t = m.Age / m.Duration;
                // decoyed: past ~40% of the flight the seeker locks onto the decoys behind the aircraft; they fall away below it
                const float veer = .4f;
                float3 goal = m.Aim;
                if (m.Decoyed && t > veer)
                {
                    float k = math.saturate((t - veer) / .25f);
                    goal = math.lerp(m.Aim, m.Decoy, k * k * (3 - 2 * k));
                }
                if (t >= 1f)
                {
                    if (m.Decoyed) { AAMissileFizzle(m.Shown, m.Scale); AAMissilesDecoyed++; }
                    else { AAMissileBurst(goal, m.Scale, m.Sam); AAMissilesHit++; }
                    aaMissiles[i--] = aaMissiles[--aaMissileCount];
                    continue;
                }
                // the boost: out along the tube for the first moment, then the remaining distance closes at the time left
                float left = math.max(dt, m.Duration - m.Age + dt);
                float boost = math.saturate(1f - m.Age / .14f);
                var close = (goal - m.Pos) * math.saturate(dt / left);
                float speed = math.length(goal - m.Pos) / left;
                m.Pos += math.lerp(close, m.Dir * speed * dt * 1.15f, boost * .85f);
                // a decoyed missile wobbles as it loses the lock (seen, not simulated: it reads as fooled)
                var shown = m.Pos;
                if (m.Decoyed && t > veer)
                {
                    float w = math.sin(m.Age * 31f + m.Target) * .035f * m.Scale * math.saturate((t - veer) * 3f);
                    var side = math.normalizesafe(math.cross(math.normalizesafe(goal - m.Pos, Up), Up), new float3(1, 0, 0));
                    shown += side * w + Up * w * .4f;
                }
                var step = shown - m.Shown;
                float len = math.length(step);
                var heading = len > 1e-6f ? step / len : m.Dir;
                m.Shown = shown;
                AAMissileTravel(ref m, shown, heading, len);
            }
        }

        /// <summary>The body, its bright motor and the thin smoke line behind it.</summary>
        void AAMissileTravel(ref AAMissile m, float3 p, float3 heading, float travelled)
        {
            float s = math.min(m.Scale, 2.8f) * (m.Sam ? 1.25f : 1f);
            missileBodies?.Add(InstanceData.TRS(MapSpace.W(p), quaternion.LookRotationSafe(MapSpace.W(heading), Up), new float3(math.max(.036f * s, PixelWorld(4f))), new float4(.9f, .9f, .86f, 0)));
            // the motor and the trail (TrackedExhaust: a held minimum on screen, the trail density by quality tier)
            TrackedExhaust(p - heading * .018f * s, heading, travelled, ref m.Trail, s * (m.Sam ? 1.3f : 1f), true, 6f);
        }

        /// <summary>A missile bursting on its aircraft: a small proximity flash, a spray of shrapnel and a dark puff.</summary>
        void AAMissileBurst(float3 p, float scale, bool sam)
        {
            // airflight (2026-12-29): a proximity airburst you can see (EffectsRenderer.AirBlast.cs); the old pop with -perf-off airblast
            if (!PerfFlags.OffAirBlast) { AirDetonation(p, sam ? .42f : .32f, scale, false); return; }
            float s = math.min(scale, 3f) * (sam ? 1.3f : 1f);
            Emit(p, float3.zero, math.max(.05f * s, PixelWorld(9f)), math.max(.3f * s, PixelWorld(22f)), .09f, new float3(1f, .95f, .75f), new float3(1f, .55f, .2f), 1f, true, 3f);
            for (int k = 0; k < 6; k++)
                Emit(p, RandDir() * (.9f + R() * .7f) * s, .005f * s, 0, .16f + R() * .12f, new float3(1f, .88f, .55f), new float3(1f, .45f, .12f), 1f, true, 2.2f, 1.4f, -.6f, Streak, default, true);
            Emit(p, Wind * .03f + new float3(0, .01f, 0), .06f * s, .1f * s, 3f + R() * 1.5f, new float3(.14f, .13f, .12f), new float3(.38f, .38f, .4f), .7f, false, 0, .8f, .006f);
            FlashLight(p, 1.8f, .8f + s * .3f, 0f, .12f);
        }

        /// <summary>A fooled missile self-destructing among the decoys: a pale pop and a wisp, no fire.</summary>
        void AAMissileFizzle(float3 p, float scale)
        {
            float s = math.min(scale, 3f);
            // airflight: the self-destruct puff held to a minimum size on screen (it was a few pixels at middle zoom)
            float pop = PerfFlags.OffAirBlast ? .03f * s : math.max(.03f * s, PixelWorld(7f)), wisp = PerfFlags.OffAirBlast ? .04f * s : math.max(.04f * s, PixelWorld(12f));
            Emit(p, float3.zero, pop, pop * 4.5f, .1f, new float3(1f, .96f, .86f), new float3(.9f, .75f, .5f), .8f, true, 2f);
            Emit(p, Wind * .04f, wisp, wisp * 2f, 2.6f + R(), new float3(.7f, .7f, .68f), new float3(.82f, .82f, .8f), .5f, false, 0, .8f, .006f);
        }

        // ---- easy to track (aircombat, user: "Improve the visuals of AA rockets and heli and jet rockets so they are easier to
        // track"): every rocket and missile (AA missiles, helicopter rocket pods and ATGMs, the jet's missiles, drone and
        // shoulder rockets) draws a white-hot exhaust core with a little bloom and a warm white smoke trail that hangs 1-2 s
        // and fades (thin for rockets, longer and thicker for missiles), each held to a minimum size on screen so they do not
        // vanish from the command view. Artillery keeps its thin grey thread and fuze glow (EffectsRenderer.Shells), so the two
        // read apart. Trail density follows the quality tier; the lowest tier still lays a short, sparse trail.

        /// <summary>The world size of <paramref name="px"/> screen pixels at the view distance (a ~40 degree vertical field of view).</summary>
        float PixelWorld(float px) => px * ViewDistance * .73f / math.max(360f, UnityEngine.Screen.height);

        /// <summary>
        /// One frame of a tracked rocket or missile at p flying along heading: the exhaust core (at least <paramref name="corePx"/>
        /// px) and its bloom behind the nozzle, and trail puffs laid every so far travelled (<paramref name="trail"/>: the running
        /// distance). <paramref name="missile"/>: the longer, thicker trail; <paramref name="scale"/>: the round's own size.
        /// </summary>
        void TrackedExhaust(float3 nozzle, float3 heading, float travelled, ref float trail, float scale, bool missile, float corePx = 7f)
        {
            float core = math.max(.012f * scale, PixelWorld(corePx));
            Emit(nozzle, float3.zero, core, 0, .035f, new float3(1f, .98f, .9f), new float3(1f, .7f, .35f), 1f, true, 3.2f, 0, 0, Streak, -heading * math.max(.07f * scale, core * 2.2f));
            Emit(nozzle - heading * core * .4f, float3.zero, core * 2.6f, 0, .03f, new float3(1f, .82f, .5f), new float3(1f, .5f, .18f), .38f, true, 1.8f);
            if (travelled <= 0f) return;
            bool low = Intensity < .3f;
            float width = math.max((missile ? .016f : .009f) * scale, PixelWorld(missile ? 4.5f : 3.5f));
            float spacing = width * (low ? 2.4f : Intensity >= .9f ? .9f : 1.4f);
            float life = (missile ? 1.8f : 1.3f) * (low ? .55f : 1f);
            trail += travelled;
            int budget = low ? 2 : 6;
            while (trail >= spacing && budget-- > 0)
            {
                trail -= spacing;
                var at = nozzle - heading * trail;
                float g = R() * .04f;
                Emit(at, Wind * .05f + new float3(0, .006f, 0), width, width * (missile ? 3.2f : 2.4f), life + R() * life * .4f,
                    new float3(.97f + g * .5f, .95f + g * .5f, .9f + g), new float3(.8f, .81f, .83f), missile ? .6f : .55f, false, 0, .7f, .008f);
            }
            if (trail > spacing * 2f) trail = 0f;
        }

        // ---- chaff (aircombat): the answer to a radar seeker ------------------------------------------------------------
        /// <summary>
        /// A chaff salvo from an aircraft at p: a cloud of foil that blossoms behind it and glitters as it drifts down: a
        /// soft grey-silver haze plus tiny additive glints born in sequence over three seconds at random points of the
        /// growing cloud, each a twinkle a fifth of a second long. Bounded: ~4 haze + up to 70 glints.
        /// </summary>
        public void Chaff(float3 p, float heading, float scale, float groundY = float.NegativeInfinity)
        {
            scale = math.max(.8f, scale);
            var back = new float3(-math.sin(heading), 0, -math.cos(heading));
            var centre = p + back * .1f * scale;
            // the dispenser pop
            Emit(p, float3.zero, .05f * scale, .16f * scale, .1f, new float3(.95f, .97f, 1f), new float3(.7f, .75f, .8f), .8f, true, 2f);
            for (int k = 0; k < 4; k++)
            {
                var o = RandDir() * .05f * scale;
                Emit(centre + o, back * .06f * scale + new float3(0, -.02f, 0), .05f * scale, .16f * scale, 3.2f + R(),
                    new float3(.74f, .76f, .8f), new float3(.82f, .84f, .86f), .16f, false, 0, 1.4f, -.004f);
            }
            int glints = Intensity >= .9f ? 70 : Intensity >= .5f ? 44 : 22;
            for (int k = 0; k < glints; k++)
            {
                float t = R() * 3f;
                float spread = (.04f + t * .07f) * scale;
                var at = centre + back * .05f * scale * math.min(t, 1.2f) + RandDir() * spread + new float3(0, -.035f * t * scale, 0);
                if (!float.IsNegativeInfinity(groundY) && at.y < groundY + .05f) continue;
                emitDelay = t;
                Emit(at, new float3(0, -.01f, 0) + Wind * .03f, (.006f + R() * .004f) * scale, 0, .12f + R() * .12f,
                    new float3(.95f, .98f, 1f), new float3(.72f, .78f, .86f), .9f, true, 3f, 1f, 0);
            }
            emitDelay = 0f;
            FlashLight(p, 1.2f, .7f + math.min(scale, 3f) * .4f, 0f, .2f);
        }
    }
}
