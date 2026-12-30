using Unity.Mathematics;
using UnityEngine;
using SE.Runtime.Rendering;

namespace SE.Runtime.Effects
{
    public sealed partial class EffectsRenderer
    {
        struct Flight
        {
            public float3 From, To, Last;
            public float Age, Duration, Arc, Trail;
            public bool Grenade;   // a thrown grenade: a lob, then a small blast where it lands
            public bool Rocket, Strategic, Warhead;
            public bool Small;     // R48: an infantry munition (a squad's grenade or shoulder-fired rocket): drawn at man scale
            // effects pass (2026-11-18, EffectsRenderer.Missiles): a missile battery round, an air-defense
            // interceptor, the age at which an interceptor kills this flight (-1: never), whether an interceptor
            // that found no visible missile bursts on arrival, and the path length since the last trail puff
            public bool Missile, Interceptor, BurstAtEnd;
            public float KillAt, TrailDistance;
            // 2026-11-19: an indirect-fire round drawn as a dark shell body instead of a tracer (1 mortar bomb, 2 howitzer shell)
            public byte Shell;
            // airhimars: a HIMARS rocket (EffectsRenderer.Himars.cs): the pod's tube axis it leaves along (map space)
            public bool Himars;
            public float3 Dir;
            // fb/heli (2026-12-23): fired from an aircraft's weapon rail (EffectsRenderer.Rails.cs): out along Dir, the
            // airframe's nose, then onto the target
            public bool Rail;
            // fb/flares (2026-12-21): a guided missile the target's flares decoyed: it flies toward the aircraft (Bend), then
            // swings off onto the flares behind it (To) and bursts there (the server's 'impact' with o 'decoy')
            public bool Decoy;
            public float3 Bend;
            // fb/jank (2026-12-27): a howitzer shell laid along its gun's bore: Bend is the correction that bends the parabola's
            // start onto the bore (FlightPosition: + Bend t(1-t)^2, nothing at the target)
            public bool Laid;
            // aircombat (2026-12-28): a bomb from a bomber's stick: a dark finned body that leaves the bay level and falls
            // nose-down onto its mark (FlightPosition: the height falls as t squared), no tracer glow
            public bool Bomb;
        }
        readonly Flight[] flights = new Flight[512];
        int flightCount;
        InstanceBatch missileBodies;
        public float3 Wind;
        // effect lights: EffectsRenderer.Lights.cs (lighting pass 2026-12-22; was a pool of 8 URP point lights here)

        public void EngineTrail(float3 point, float3 velocity, bool damaged, bool dusty)
        {
            float speed = math.length(velocity);
            // smoke pass: a damaged vehicle trails 1.6 s puffs at .32 alpha (was 2.2 s at .42)
            if (damaged) Emit(point + new float3(0, .12f, 0), Wind * .12f + new float3(0, .12f, 0), .035f, .11f, 1.6f,
                new float3(.13f, .14f, .14f), new float3(.40f), .32f, false, 0, .5f, .03f);
            if (speed < .04f || !dusty) return;
            Emit(point - math.normalizesafe(velocity) * .16f + new float3(0, .018f, 0), Wind * .08f + new float3(0, .04f, 0), .024f, .075f, .7f,
                new float3(.49f, .43f, .33f), new float3(.55f, .52f, .45f), .18f * math.min(1, speed), false, 0, .8f, .01f);
        }

        /// <param name="emplacement">fired by a structure (the Artillery Emplacement): a heavier shell (EffectsRenderer.Shells.cs)</param>
        /// <param name="launchAxis">airhimars: the tube axis a HIMARS rocket leaves along (map space; zero: toward the target at 45 degrees)</param>
        /// <param name="delay">airhimars: seconds before the round leaves (a HIMARS ripple); it still lands at the end of its duration after that</param>
        /// <param name="rail">fb/heli: fired from an aircraft's weapon rail along <paramref name="launchAxis"/> (the nose; EffectsRenderer.Rails.cs)</param>
        public void Projectile(float3 from, float3 to, string weapon, float duration, bool emplacement = false, float3 launchAxis = default, float delay = 0f, bool rail = false)
        {
            if (flightCount >= flights.Length) return;
            bool strategic = weapon == "warhead" && duration > 3;
            float distance = math.distance(from, to);
            // R30 (2026-12-18): the HIMARS-style battery's rocket ("himars") flies a missile's climb-and-dive, lofted far higher
            bool himars = weapon == "himars", missile = weapon == "missile" || himars;
            flights[flightCount++] = new Flight {
                From = from, To = to, Last = from, Duration = math.max(.05f, duration),
                Grenade = weapon == "grenade",
                Small = weapon == "grenade" || weapon == "at_rocket",
                // a missile battery round climbs out, cruises and dives (MissileHeight); a strategic missile lofts high.
                // R29 (2026-12-18): indirect fire flies a true parabola (FlightPosition) whose apex grows with range: the mortar
                // a steep high-angle lob (~.6 x range), the howitzer a long arc (~.36 x range)
                Arc = weapon == "howitzer" && !PerfFlags.OffGunLay ? HowitzerArc(from, to, launchAxis) : weapon == "grenade" ? .06f + distance * .22f : strategic ? math.min(13, distance * .48f) : himars ? math.min(7.5f, 2.4f + distance * .62f) : missile ? math.min(4.2f, .9f + distance * .36f) : weapon == "mortar" ? math.min(5f, .4f + distance * .6f) : weapon == "howitzer" ? math.min(4.4f, .3f + distance * .36f) : weapon == "bombs" ? .20f : .03f,
                Rocket = weapon == "warhead" || missile || weapon == "rockets" || weapon == "aam" || weapon == "drone_strike" || weapon == "at_rocket",
                Strategic = strategic,
                Warhead = weapon == "warhead",
                Missile = missile, KillAt = -1,
                Shell = (byte)(weapon == "mortar" ? 1 : weapon == "howitzer" ? (emplacement ? 3 : 2) : 0),
                Himars = himars, Dir = himars ? (math.lengthsq(launchAxis) > 1e-6f ? math.normalize(launchAxis) : DefaultLaunchAxis(from, to)) : default,
                Age = himars ? -math.max(0f, delay) : 0f,
                Bomb = weapon == "bombs" && from.y - to.y > .25f,
            };
            if ((weapon == "howitzer" || weapon == "mortar") && !PerfFlags.OffGunLay) LayAlongBore(ref flights[flightCount - 1], launchAxis);
            else if (weapon == "atgun" && !PerfFlags.OffGunLay) LayAlongBore(ref flights[flightCount - 1], launchAxis, true);   // fb/polishmove: the towed gun's flat round
            rail &= !himars && !strategic && math.lengthsq(launchAxis) > 1e-6f;
            if (rail)
            {
                ref var r = ref flights[flightCount - 1];
                r.Rail = true; r.Dir = math.normalize(launchAxis); r.Age = -math.max(0f, delay);
                if (delay <= 0f) RailLaunch(from, r.Dir, missile);
            }
            else if (himars) { if (delay <= 0f) HimarsLaunch(from, flights[flightCount - 1].Dir); }
            else if (strategic || missile) MissileLaunch(from, to, strategic ? 1f : .6f, strategic);
        }

        /// <summary>
        /// fb/flares: a guided missile decoyed by flares (server launch event dc): it leaves toward the aircraft as drawn at
        /// <paramref name="aircraft"/>, then veers off in a curve onto the flares at <paramref name="decoy"/>, over the flight's duration.
        /// </summary>
        public void DecoyedMissile(float3 from, float3 aircraft, float3 decoy, string weapon, float duration)
        {
            int before = flightCount;
            Projectile(from, decoy, weapon, duration);
            if (flightCount == before) return;
            ref var f = ref flights[flightCount - 1];
            f.Decoy = true;
            // the control point: past the aircraft along the line of approach, so the first half of the flight closes on it
            f.Bend = aircraft + (aircraft - from) * .15f;
        }

        void UpdateFlights(float dt)
        {
            if (dt <= 0) return;
            if (missileBodies == null) missileBodies = new InstanceBatch(MeshKit.StrategicMissile, RenderResources.Instanced, 64)
                { Bounds = new Bounds(Vector3.zero, Vector3.one * 1e4f) };
            missileBodies.Clear();
            BeginShells();
            for (int i = 0; i < flightCount; i++)
            {
                ref var f = ref flights[i];
                if (f.Age < 0f)
                {
                    // airhimars: a rippled rocket still waiting in its tube; it leaves when its delay is up
                    f.Age += dt;
                    if (f.Age >= 0f) { if (f.Rail) RailLaunch(f.From, f.Dir, f.Missile); else HimarsLaunch(f.From, f.Dir); f.Age = 0f; }
                    continue;
                }
                f.Age += dt;
                // shot down (EffectsRenderer.Missiles): the interceptor reaches it now
                if (f.KillAt >= 0 && f.Age >= f.KillAt) { InterceptBurst(f.Last, f.Strategic); flights[i--] = flights[--flightCount]; continue; }
                if (f.Age > f.Duration + .05f)
                {
                    if (f.Grenade) GrenadeBurst(f.To);
                    if (f.Interceptor && f.BurstAtEnd) InterceptBurst(f.To, f.Strategic);
                    flights[i--] = flights[--flightCount]; continue;
                }
                float t = math.saturate(f.Age / f.Duration);
                float3 p = FlightPosition(f, t);
                if (f.Strategic && !f.Interceptor) p = ClampStrategic(f, t, p);   // R18: never under the terrain along the arc
                var step = p - f.Last;
                var heading = math.normalizesafe(step, new float3(0, 0, 1));
                if (f.Himars)
                {
                    HimarsTravel(ref f, p, heading, math.length(step));
                    f.Last = p;
                    continue;
                }
                if (f.Missile || f.Strategic || f.Interceptor)
                {
                    // guided missiles (effects pass): the body, a hot motor and a lingering, drifting smoke trail
                    MissileTravel(ref f, p, heading, math.length(step));
                    f.Last = p;
                    continue;
                }
                if (f.Shell != 0)
                {
                    ShellTravel(ref f, p, heading, math.length(step));
                    f.Last = p;
                    continue;
                }
                if (f.Bomb)
                {
                    // aircombat: the bomb itself, nose turning down as it falls, and a faint streak of air behind it
                    missileBodies.Add(InstanceData.TRS(MapSpace.W(p), quaternion.LookRotationSafe(MapSpace.W(heading), new float3(0, 1, 0)),
                        new float3(.055f), new float4(.24f, .26f, .2f, 0)));
                    // (a faint grey streak of displaced air so the falling stick reads against the ground)
                    Emit(p, float3.zero, .006f, 0, .05f, new float3(.5f, .5f, .5f), new float3(.6f, .6f, .6f), .35f, false, 0, 0, 0, Streak, -heading * .09f);
                    f.Last = p;
                    continue;
                }
                if (f.Grenade)
                {
                    // R48: a hand grenade is a small dark object in a lob, not a glowing tracer
                    Emit(p, float3.zero, .0035f, 0, .04f, new float3(.16f, .17f, .14f), new float3(.16f, .17f, .14f), .95f, false);
                    f.Last = p;
                    continue;
                }
                if (f.Rocket && !f.Warhead)
                {
                    // aircombat ("easier to track"): rockets and air-launched missiles draw a held-size body, a white-hot core with
                    // bloom and a warm white trail that hangs ~1 s (EffectsRenderer.AAMissiles.TrackedExhaust); shells keep their grey thread
                    float rb = f.Small ? .026f : .04f;
                    missileBodies.Add(InstanceData.TRS(MapSpace.W(p), quaternion.LookRotationSafe(MapSpace.W(heading), new float3(0, 1, 0)),
                        new float3(math.max(rb, PixelWorld(f.Small ? 3f : 4f))), new float4(.93f, .92f, .86f, 0)));   // R48: a shoulder rocket ~0.75 m
                    TrackedExhaust(p - heading * rb * .5f, heading, math.length(step), ref f.TrailDistance, f.Small ? .7f : 1f, false, f.Small ? 5f : 7f);
                    f.Last = p;
                    continue;
                }
                if (f.Rocket)
                    missileBodies.Add(InstanceData.TRS(MapSpace.W(p), quaternion.LookRotationSafe(MapSpace.W(heading), new float3(0, 1, 0)),
                        new float3(.44f), new float4(.93f, .92f, .86f, 0)));
                float size = f.Warhead ? .055f : f.Strategic ? .035f : f.Small ? .007f : f.Rocket ? .016f : .007f;
                Emit(p, float3.zero, size, 0, .04f, new float3(1, .84f, .5f), new float3(1, .50f, .18f), 1, true,
                    f.Rocket ? 2f : 1f, 0, 0, Streak, -heading * (f.Warhead ? .65f : f.Small ? .045f : f.Rocket ? .12f : .07f));
                f.Trail += dt;
                if (f.Warhead && !f.Strategic)
                {
                    var trail = f.From - p;
                    if (math.lengthsq(trail) > .1f)
                        Emit((f.From + p) * .5f, float3.zero, .032f, 0, math.max(.025f, dt * 1.4f),
                            new float3(.78f, .79f, .77f), new float3(.68f, .71f, .72f), .22f, false, 0, 0, 0, Streak, trail);
                }
                else if (f.Rocket && f.Trail >= (f.Small ? .03f : .045f))
                {
                    f.Trail = 0;
                    // R48: a shoulder rocket's trail is a thin wisp (the rocket-pod puffs were metres across at man scale)
                    if (f.Small) Emit(p - heading * .02f, Wind * .08f, .008f, .03f, .8f, new float3(.78f, .79f, .77f), new float3(.62f, .63f, .64f), .28f, false, 0, .6f, .015f);
                    else Emit(p - heading * (f.Warhead ? .25f : .05f), Wind * .10f, size * 1.8f, f.Warhead || f.Strategic ? .18f : .10f,
                        f.Warhead || f.Strategic ? 4f : 1.2f, new float3(.78f, .79f, .77f), new float3(.58f, .60f, .61f), f.Warhead ? .60f : .30f, false, 0, .6f, .025f);
                }
                f.Last = p;
            }
            UpdateAAMissiles(dt);   // aircombat: the small AA missiles (EffectsRenderer.AAMissiles.cs)
            UpdateFalls(dt);   // airflight: aircraft shot down, falling (EffectsRenderer.AirBlast.cs)
            missileBodies.MarkDirty();
            EndShells();
        }

        /// <summary>
        /// A squad's volley (battle feel, 2026-12-12): the server sends one 'fire' event per squad shot, which drew one thin
        /// tracer for twelve men. This spreads `shots` rounds over the squad's frontage and over `window` seconds (delayed
        /// births, no timers): a pin-prick muzzle flash at each rifle, a tracer on most rounds, and dust kicked up where the
        /// misses land around the target. Pooled particles only; 3-5 per round.
        /// </summary>
        /// <summary>Diagnostics (showcase): small-arms shots presented (volley rounds and single tracers) since start.</summary>
        public int ShotsPresented;

        public void Volley(float3 centre, float3 target, int shots, float spread, float window, float groundY)
        {
            ShotsPresented += shots;
            var d = target - centre;
            float len = math.length(new float2(d.x, d.z));
            if (len < .08f) return;
            var along = new float3(d.x / len, 0, d.z / len);
            var side = new float3(along.z, 0, -along.x);
            float tracerSize = TracerWidth(false);
            float fs = FlashScale;   // trailer pass 3: the volley's flashes and dust read from the middle and wide zoom
            AddHeat(centre, .012f * shots);   // the battle haze builds over sustained small-arms fire too
            for (int k = 0; k < shots; k++)
            {
                emitDelay = R() * window;
                var from = centre + side * (R() - .5f) * spread + along * (R() - .5f) * spread * .45f;
                var miss = side * (R() - .5f) * .22f + along * (R() - .3f) * .25f;
                var to = target + miss;
                to.y = math.lerp(target.y, groundY, R() * .7f);
                var dir = math.normalizesafe(to - from);
                Emit(from + dir * .012f * fs, float3.zero, .007f * fs, 0, .04f, new float3(1f, .86f, .5f), new float3(1f, .45f, .12f), .9f, true, 1.4f, 0, 0, Streak, dir * .03f * fs);
                float dist = math.length(to - from);
                const float speed = 16f;
                if (R() < .7f)
                    Emit(from, dir * speed, tracerSize, 0, dist / speed, new float3(1f, .9f, .58f), new float3(1f, .58f, .22f), .95f, true, 2.6f, 0, 0, Streak, dir * TracerLength(false));
                // a miss kicks dust where it lands
                if (R() < .55f)
                {
                    emitDelay += dist / speed;
                    var ground = new float3(to.x, groundY + .006f, to.z);
                    Emit(ground, new float3((R() - .5f) * .08f, .22f + R() * .2f, (R() - .5f) * .08f) * math.min(fs, 2.2f), .014f * math.min(fs, 2.2f), .05f * math.min(fs, 2.2f), .45f + R() * .3f,
                        new float3(.52f, .46f, .36f), new float3(.62f, .58f, .5f), .55f, false, 0, 2.2f, -.6f);
                }
            }
            emitDelay = 0f;
        }

        /// <summary>Tracer thickness: readable at mid zoom (a hairline below ~1.5 px vanished), growing gently with distance.</summary>
        float TracerWidth(bool heavy) => (heavy ? .015f : .0105f) * math.clamp(math.sqrt(ViewDistance / 6f), 1f, 3.2f);

        /// <summary>
        /// A machine-gun or autocannon burst (battle feel): rounds tracers walked over window seconds from one muzzle, each
        /// a little off the last, with a flicker of flash at the muzzle for each, so one server shot reads as a sustained burst.
        /// </summary>
        public void Burst(float3 from, float3 target, int rounds, float window, bool heavy, float groundY)
        {
            var d = target - from;
            float len = math.length(d);
            if (len < .08f) return;
            var dir = d / len;
            var side = math.normalizesafe(new float3(dir.z, 0, -dir.x));
            ShotsPresented += rounds;
            AddHeat(from, (heavy ? .02f : .01f) * rounds);
            float speed = heavy ? 12f : 17f, width = TracerWidth(heavy), length = TracerLength(heavy);
            for (int k = 0; k < rounds; k++)
            {
                emitDelay = window * k / math.max(1, rounds - 1) + R() * .02f;
                var to = target + side * (R() - .5f) * .14f + new float3(0, (R() - .5f) * .03f, 0);
                var rd = math.normalizesafe(to - from);
                Emit(from + rd * .015f, float3.zero, heavy ? .016f : .01f, 0, .035f, new float3(1f, .86f, .5f), new float3(1f, .45f, .12f), .95f, true, 1.6f, 0, 0, Streak, rd * (heavy ? .07f : .04f));
                Emit(from, rd * speed, width, 0, math.length(to - from) / speed, heavy ? new float3(1f, .75f, .4f) : new float3(1f, .9f, .58f), new float3(1f, .58f, .22f), .95f, true, 2.6f, 0, 0, Streak, rd * length);
                if (R() < .5f)
                {
                    emitDelay += math.length(to - from) / speed;
                    Emit(new float3(to.x, groundY + .006f, to.z), new float3((R() - .5f) * .08f, .22f + R() * .2f, (R() - .5f) * .08f), heavy ? .02f : .014f, .05f, .45f + R() * .3f,
                        new float3(.52f, .46f, .36f), new float3(.62f, .58f, .5f), .55f, false, 0, 2.2f, -.6f);
                }
            }
            emitDelay = 0f;
        }
        float TracerLength(bool heavy) => (heavy ? .26f : .2f) * math.clamp(math.sqrt(ViewDistance / 6f), 1f, 2.6f);

        /// <summary>
        /// R24 (feedback 2026-12-18): one server round of a bunker MG stream (12 rounds .2 s apart, server def.burst) drawn as
        /// MgStreamRounds rounds spread over `window` seconds, so the stream reads as continuous fire: every third round
        /// (counted across the burst by `round`, the event's bu) is a heavy tracer, every round flickers at the embrasure,
        /// throws a brass case out sideways and may kick dust where it lands; a little dust rises from the embrasure lip.
        /// Pooled particles only (no allocation).
        /// </summary>
        public const int MgStreamRounds = 4;
        public void MgStream(float3 from, float3 target, int round, float window, float groundY, float muzzleGroundY)
        {
            var d = target - from;
            float len = math.length(d);
            if (len < .08f) return;
            var dir = d / len;
            var side = math.normalizesafe(new float3(dir.z, 0, -dir.x));
            ShotsPresented += MgStreamRounds;
            AddHeat(from, .012f * MgStreamRounds);
            float speed = 15f, width = TracerWidth(true), length = TracerLength(true);
            for (int k = 0; k < MgStreamRounds; k++)
            {
                emitDelay = window * k / MgStreamRounds + R() * .012f;
                int n = math.max(0, round - 1) * MgStreamRounds + k;
                var to = target + side * (R() - .5f) * .16f + new float3(0, (R() - .5f) * .035f, 0);
                var rd = math.normalizesafe(to - from);
                float flight = math.length(to - from) / speed;
                Emit(from + rd * .015f, float3.zero, .013f + R() * .004f, 0, .03f, new float3(1f, .86f, .5f), new float3(1f, .45f, .12f), .95f, true, 1.6f, 0, 0, Streak, rd * .06f);
                if (n % 3 == 0)
                    Emit(from, rd * speed, width, 0, flight, new float3(1f, .78f, .42f), new float3(1f, .55f, .2f), .95f, true, 2.6f, 0, 0, Streak, rd * length);
                // brass: a small bright case thrown out to the side, falling
                Emit(from - dir * .02f + side * .012f, side * (.22f + R() * .18f) + new float3(0, .28f + R() * .2f, 0) - dir * .05f, .0045f, 0, .32f + R() * .12f,
                    new float3(.95f, .78f, .38f), new float3(.6f, .45f, .2f), .9f, false, .4f, .6f, -3.2f);
                if (R() < .45f)
                {
                    float delay = emitDelay;
                    emitDelay += flight;
                    Emit(new float3(to.x, groundY + .006f, to.z), new float3((R() - .5f) * .08f, .2f + R() * .2f, (R() - .5f) * .08f), .014f, .05f, .4f + R() * .3f,
                        new float3(.52f, .46f, .36f), new float3(.62f, .58f, .5f), .55f, false, 0, 2.2f, -.6f);
                    emitDelay = delay;
                }
            }
            // the muzzle blast kicks dust off the embrasure lip (one soft puff per server round)
            emitDelay = R() * window;
            Emit(new float3(from.x + dir.x * .03f, muzzleGroundY + .02f, from.z + dir.z * .03f), new float3(dir.x * .12f, .06f + R() * .05f, dir.z * .12f), .03f, .07f, .5f + R() * .3f,
                new float3(.55f, .5f, .42f), new float3(.66f, .62f, .55f), .35f, false, 0, 2.4f, .05f);
            emitDelay = 0f;
        }

        public void Impact(float3 p, float scale, int biome, bool armor = false)
        {
            // explosions lane (2026-12-22): a blast by its legacy scale through the calibre path (EffectsRenderer.Explosions)
            if (!PerfFlags.OffExplosionFx && !armor) { Detonate(p, CalibreOfScale(scale), biome); return; }
            // Water produces spray; armored impacts produce sparks; earth and rock throw different debris.
            if (biome <= 1 && !armor)
            {
                for (int k = 0; k < 12 * Intensity; k++)
                    Emit(p, new float3(R() - .5f, .8f + R() * 1.3f, R() - .5f) * scale,
                        .025f * scale, .035f, .6f + R() * .3f, new float3(.72f, .83f, .86f), new float3(.60f, .72f, .77f), .75f, false, 0, .5f, -2.8f);
                Emit(p + new float3(0, .015f, 0), float3.zero, .1f, scale * 1.4f, 1.6f, new float3(.73f, .84f, .85f), new float3(.63f, .72f, .75f), .45f, false, 0, 0, 0, Ring);
                return;
            }
            LegacyExplosion(p, scale * (armor ? .40f : .9f));   // battle feel: shell impacts a little heavier (was .78)
            var color = armor ? new float3(.49f, .48f, .42f) : biome >= 9 ? new float3(.49f, .47f, .43f) : biome == 5 ? new float3(.69f, .58f, .39f) : new float3(.40f, .34f, .24f);
            for (int k = 0; k < 7 * Intensity; k++)
            {
                float3 vel = new float3(R() - .5f, .4f + R() * .6f, R() - .5f) * scale;
                Emit(p, vel, .025f * scale, .025f, .8f + R() * .4f, color, color * .8f, .9f, false, 0, .5f, -2f);
            }
            if (armor) for (int k = 0; k < 8; k++)
                Emit(p, RandDir() * (R() + .7f), .004f, 0, .18f + R() * .25f, new float3(1, .85f, .55f), new float3(.95f, .28f, .05f), .9f, true, 2, .5f, -1f, Streak, default, true);
        }

        /// <summary>
        /// R48 (2026-12-18, user: "shooting should never have an explosion"): a bullet or a burst striking home, with no
        /// fireball: on armour or steel a spray of sparks and a grey fleck; on a building a puff of masonry dust and chips;
        /// otherwise a small kick of earth. Explosions are only for weapons with a blast (their 'impact' events).
        /// </summary>
        public void BulletStrike(float3 p, bool armour, bool masonry = false)
        {
            if (armour)
            {
                for (int k = 0; k < 5; k++)
                    Emit(p, RandDir() * (R() * .6f + .5f), .003f, 0, .12f + R() * .18f, new float3(1, .86f, .56f), new float3(.95f, .32f, .06f), .9f, true, 2, .5f, -1f, Streak, default, true);
                Emit(p, new float3(0, .05f, 0), .012f, .03f, .35f, new float3(.45f, .45f, .43f), new float3(.55f, .55f, .53f), .35f, false, 0, 1.5f, .01f);
                return;
            }
            var dust = masonry ? new float3(.62f, .60f, .55f) : new float3(.52f, .46f, .36f);
            Emit(p, new float3((R() - .5f) * .1f, .18f + R() * .15f, (R() - .5f) * .1f), masonry ? .02f : .014f, .05f, .5f + R() * .3f,
                dust, dust * 1.12f, .55f, false, 0, 2.2f, -.4f);
            for (int k = 0; k < 3; k++)
                Emit(p, new float3(R() - .5f, .5f + R() * .6f, R() - .5f) * .35f, .004f, 0, .4f + R() * .3f, dust * .8f, dust * .7f, .9f, false, 0, .5f, -2f);
        }

        /// <summary>
        /// R48: a squad's shoulder-fired rocket landing: a small HEAT burst at man scale (a short flash, a tight dust
        /// cloud and a few flecks), about a third of a shell's blast.
        /// </summary>
        public void RocketHit(float3 p, int biome)
        {
            // explosions lane: a small HEAT blast through the calibre path (a fireball ~4 m, a little earth)
            if (!PerfFlags.OffExplosionFx) { Detonate(p, new Calibre(.12f, .12f, .55f, .35f, .4f, .4f, BlastKind.Small), biome); return; }
            LegacyExplosion(p, .24f);
            var color = biome >= 9 ? new float3(.49f, .47f, .43f) : biome == 5 ? new float3(.69f, .58f, .39f) : new float3(.40f, .34f, .24f);
            for (int k = 0; k < 4 * Intensity; k++)
                Emit(p, new float3(R() - .5f, .4f + R() * .6f, R() - .5f) * .3f, .01f, .012f, .6f + R() * .3f, color, color * .8f, .9f, false, 0, .5f, -2f);
        }

        public void Capture(float3 p, float3 color)
        {
            Emit(p + new float3(0, .025f, 0), float3.zero, .25f, 1.1f, 1.25f, color, color, .6f, true, .15f, 0, 0, Ring);
            for (int i = 0; i < 6; i++)
                Emit(p + new float3((R() - .5f) * .5f, .08f, (R() - .5f) * .5f), new float3(0, .18f, 0), .015f, 0, .8f, color, color, .6f, true);
        }
        /// <summary>
        /// Trailer lane 2026-12-24 (user: "there's no firing animation or muzzle shake or anything"): the body cam wearer's own
        /// shot, drawn at his own muzzle (map space) so it reads from behind the gun: a hot flash with the flash hider's prongs,
        /// light on the ground and walls around him, a tracer leaving the barrel, a brass case thrown out to the right and a
        /// wisp of smoke. A vehicle's gun (heavy) adds a big blast, a shock of smoke and dust kicked off the ground around the
        /// hull. Pooled particles only.
        /// </summary>
        public void PovShot(float3 muzzle, float3 dir, float3 target, bool heavy, float groundY)
        {
            dir = math.normalizesafe(dir, new float3(0, 0, 1));
            var side = math.normalizesafe(new float3(dir.z, 0, -dir.x));
            var up = math.cross(side, dir);
            AddHeat(muzzle, heavy ? .05f : .015f);
            FlashLight(muzzle + dir * .02f, heavy ? 1.6f : .32f, heavy ? .7f : .12f, .01f, heavy ? .09f : .04f, 45f, new float3(1f, .72f, .38f));
            float s = heavy ? 3.2f : 1f;
            // the core and the forward jet
            Emit(muzzle + dir * .008f * s, float3.zero, .016f * s, .08f, .045f, new float3(1f, .93f, .7f), new float3(1f, .5f, .14f), 1f, true, 2f, 0, 0, Puff);
            Emit(muzzle + dir * .012f * s, float3.zero, .011f * s, 0, .05f, new float3(1f, .82f, .45f), new float3(.9f, .3f, .05f), .95f, true, 1.6f, 0, 0, Streak, dir * .045f * s);
            // the flash hider's prongs: short petals out to the sides
            for (int k = 0; k < 4; k++)
            {
                float a = k * 1.5708f + .785f;
                var petal = side * math.cos(a) + up * math.sin(a);
                Emit(muzzle + dir * .006f * s, float3.zero, .005f * s, 0, .04f, new float3(1f, .8f, .45f), new float3(1f, .4f, .1f), .85f, true, 1.4f, 0, 0, Streak, (petal * .7f + dir * .5f) * .02f * s);
            }
            // the round: a tracer from the barrel to where it lands
            if (math.lengthsq(target - muzzle) > .01f)
            {
                ShotsPresented++;
                float len = math.length(target - muzzle), speed = heavy ? 11f : 16f;
                var rd = (target - muzzle) / len;
                Emit(muzzle + rd * .01f, rd * speed, TracerWidth(heavy) * (heavy ? 1f : 1.3f), 0, len / speed, new float3(1f, .86f, .5f), new float3(1f, .55f, .2f), .95f, true, 2.6f, 0, 0, Streak, rd * TracerLength(heavy));
            }
            // smoke off the muzzle, drifting up
            Emit(muzzle + dir * .01f * s, dir * .04f * s + new float3(0, .015f, 0), .006f * s, .05f * s, heavy ? 1.6f : .7f, new float3(.62f, .6f, .56f), new float3(.72f, .7f, .67f), heavy ? .5f : .28f, false, 0, 2.2f, .03f);
            if (!heavy)
            {
                // brass: a bright case thrown out to the right and back, tumbling down
                Emit(muzzle - dir * .016f + side * .003f, side * (.12f + R() * .05f) + new float3(0, .09f + R() * .04f, 0) - dir * .03f, .0016f, 0, .5f,
                    new float3(.98f, .8f, .4f), new float3(.65f, .48f, .2f), .95f, false, .5f, .6f, -2.6f);
                return;
            }
            // a gun's blast: the fireball, and the ground around the hull thrown up in a ring of dust
            Emit(muzzle + dir * .03f, dir * .3f, .03f, .35f, .08f, new float3(1f, .9f, .62f), new float3(1f, .45f, .12f), .95f, true, 1.8f, 4f);
            for (int k = 0; k < 9; k++)
            {
                float a = k / 9f * 6.2832f;
                var o = new float3(math.cos(a), 0, math.sin(a));
                var at = new float3(muzzle.x - dir.x * .03f + o.x * .05f, groundY + .008f, muzzle.z - dir.z * .03f + o.z * .05f);
                Emit(at, o * (.16f + R() * .08f) + dir * .1f + new float3(0, .05f + R() * .04f, 0), .03f, .1f, .9f + R() * .5f,
                    new float3(.5f, .45f, .36f), new float3(.64f, .6f, .52f), .5f, false, 0, 2.4f, .02f);
            }
        }
    }
}
