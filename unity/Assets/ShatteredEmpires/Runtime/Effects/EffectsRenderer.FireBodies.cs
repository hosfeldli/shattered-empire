using System.Runtime.InteropServices;
using SE.Runtime.Rendering;
using Unity.Mathematics;
using UnityEngine;
using UnityEngine.Rendering;

namespace SE.Runtime.Effects
{
    /// <summary>
    /// fb/firelook (2026-12-29; the user: "forest fires and buildings are just 1000 tiny flames that jolt quickly and die, fires
    /// don't die they surge and smolder from burning areas and trees and the same flame licks and grows"; then the lead's nine
    /// changes from real fire footage): persistent flame bodies. A burning tree, a cell of the front, a building's seat of
    /// fire, a burning hull is ONE long-lived flame tied to what is burning (<see cref="KeepFlame"/>, renewed each fire tick
    /// under a stable key), never a stream of short particles. Its heat follows the fuel on slow curves (catching over a couple
    /// of seconds, dying back over many more once nothing renews it); a smouldering patch keeps a low flame that can flare back.
    /// Each body is drawn as one or two soft columns rooted on the fuel line (SE/FireBody: a world-fixed flame field, so
    /// neighbouring bodies merge into one ragged sheet; its tempo from its size by the fire-puffing law), and its tips feed a
    /// lazy six-way lit smoke (dark over crowns and buildings, grey over a smoulder) drifting with the wind. One instanced draw
    /// of at most <see cref="MaxBodyShells"/> columns. Building and hull bodies also light the fire light map (a burning hex
    /// lights it itself). -perf-off firebody: the particle flames as before.
    /// </summary>
    public sealed partial class EffectsRenderer
    {
        const int MaxBodies = 480, MaxBodyShells = 2400;

        /// <summary>Kinds: 0 ground (low, wide: grass and litter, the front's band), 1 crown (a tree burning, from its foot up
        /// through its crown), 2 building seat, 3 smoulder, 4 hull (a burning vehicle or wreck), 5 sheet (a flame stuck to a
        /// facade over a window or along a roof edge, <see cref="KeepSheet"/>), 6 front (a segment of a fire line,
        /// <see cref="KeepFront"/>).</summary>
        public const int BodyGround = 0, BodyCrown = 1, BodySeat = 2, BodySmoulder = 3, BodyHull = 4, BodySheet = 5, BodyFront = 6;

        /// <summary>A sheet or front: Axis the unit direction it runs along (map xz), Length its half-length along it; Radius
        /// is then its half-depth across. Plain bodies have Length 0 (round).</summary>
        struct FireBody { public int Key, Kind; public float3 Pos; public float Radius, Height, Target, Heat, Seen, Seed; public float2 Axis; public float Length; public float GyA, GyB; public float3 EndA, EndB; public bool Ends; public float Fade, Eh, Er; public float3 Ep; public bool Evict; public float Phase, Fps, CardH; public float3 GA, GB, GR; public float4 SortR; public float K, Vis; public bool StripOn, Quick; }   // fb/buildingfire anti-flash: Fade 0..1 its fade-in, Eh/Er/Ep its height, radius and root eased toward Height/Radius/Pos (buildings and hulls), Evict given way to the budget (fades out fast); GyA/GyB: a front's ground at its strip's two ends (FireStrips.cs); EndA/EndB (map) a front marker's strip ends on the fire's contour (FireFront.cs); Phase..StripOn: its strip's state, glided and integrated a frame at a time (FireStrips.cs TickStrip; GA/GB/GR its ends and root, map; SortR its pieces' places in the last frame's draw order, from 1; K how end-on it is seen, eased; Vis 0..1 how far it has flared up; Quick: at its heat's own pace (a building's or a flamethrower's flames, not the forest's))

        [StructLayout(LayoutKind.Sequential)]
        struct FireBodyGpu
        {
            public float4 BaseH;    // xyz root (Unity world), w height at full heat
            public float4 Params;   // x radius (across), y heat 0..1, z seed, w kind
            public float4 Anim;     // x the field's rise so far (its cells, .6 of the flame's height each), y its phase (puffs so far), z the puff rate (Hz), w the field's cells a world unit across
            public float4 Shape;    // xy the axis (Unity xz), z the half-length along it (0: round), w flags (1 the field is anchored in the world, so neighbouring fronts run on as one; 2 the top leans out along the facade's normal)
        }

        /// <summary>The most flames one body is drawn as (its sub-flames, <see cref="SubFlame"/>).</summary>
        const int SubMax = 5;

        readonly FireBody[] bodies = new FireBody[MaxBodies];
        int bodyCount;
        readonly System.Collections.Generic.Dictionary<int, int> bodyIndex = new System.Collections.Generic.Dictionary<int, int>(512);
        readonly FireBodyGpu[] bodyGpu = new FireBodyGpu[MaxBodyShells];
        // fb/buildingfire anti-flash: the drawn flames' view depth, tie-break and order, sorted back to front before upload
        readonly FireBodyGpu[] bodySorted = new FireBodyGpu[MaxBodyShells];
        readonly float[] bodyDepth = new float[MaxBodyShells];
        readonly int[] bodyTie = new int[MaxBodyShells], bodyOrder = new int[MaxBodyShells];
        float3 viewEye, viewFwd = new float3(0, 0, 1);
        BodyDepthOrder bodyCmp;
        sealed class BodyDepthOrder : System.Collections.Generic.IComparer<int>
        {
            public float[] D; public int[] T;
            public int Compare(int a, int b) { int c = D[b].CompareTo(D[a]); return c != 0 ? c : T[a].CompareTo(T[b]); }
        }
        // per sub-flame (body i's k-th at i * SubMax + k): x how far its field has risen (in its cells), y its phase in puffs, integrated
        // a frame at a time (EffectsRenderer.Update), so a flame that grows or shrinks never jumps its field
        readonly float2[] bodyAnim = new float2[MaxBodies * SubMax];
        GraphicsBuffer bodyBuffer;
        Material bodyMaterial;
        Mesh bodyMesh;
        bool bodyTried;
        readonly MaterialPropertyBlock bodyBlock = new MaterialPropertyBlock();
        static readonly int FireBodiesId = Shader.PropertyToID("_SE_FireBodies");

        /// <summary>Persistent flame bodies replace the forest, building and hull particle flames.</summary>
        bool BodiesOn => !PerfFlags.OffFireBody && !PerfFlags.OffFlameTongue && EnsureTongues();

        /// <summary>Keep a fire's flame burning this tick (map units): key stable per burning thing, root on its fuel line,
        /// radius and height of the flame at full heat, level the fuel's heat 0..1.</summary>
        void KeepFlame(int key, int kind, float3 mapRoot, float radius, float height, float level)
        {
            int i = KeepBody(key, kind, mapRoot, radius, height, level);
            if (i >= 0) { bodies[i].Axis = default; bodies[i].Length = 0f; }
        }

        /// <summary>Flame sheets and fronts are drawn (-perf-off firesheet: callers keep their plain bodies).</summary>
        bool SheetsOn => BodiesOn && !PerfFlags.OffFireSheet;

        /// <summary>Keep a flame SHEET burning this tick (map units): a flame stuck to a facade, over a window head or along a
        /// roof edge. mapRoot the middle of its foot on the wall (the upper half of a window's opening, or the roof edge), normal
        /// the facade's outward normal (horizontal), width its full width along the wall, height its full height (a window's tip
        /// .1-.25 above its head), level 0..1. It hugs the wall (within ~.04 units, the half in the wall hidden by the depth
        /// test), leans out a little at the top and pulses at its width's rate (a 1.5 m window ~1.2 Hz). No-op with
        /// -perf-off firesheet (check <see cref="SheetsOn"/> and keep a plain body instead).</summary>
        void KeepSheet(int key, float3 mapRoot, float3 normal, float width, float height, float level)
        {
            if (!SheetsOn) return;
            var n = math.normalizesafe(new float2(normal.x, normal.z), new float2(0, 1));
            const float depth = .035f;
            int i = KeepBody(key, BodySheet, mapRoot + new float3(n.x, 0, n.y) * (depth * .5f), depth, height, level);
            if (i >= 0) { bodies[i].Axis = new float2(-n.y, n.x); bodies[i].Length = math.max(width * .5f, depth); }
        }

        /// <summary>Keep a segment of a fire FRONT burning this tick (map units): mapRoot the middle of the segment on the
        /// ground, tangent the direction the front runs (horizontal), radius its half-length along it (widen ~1.2x so
        /// neighbours overlap), height its flame height, level 0..1. A low band, deep about a third of its length; its flame
        /// field is anchored in the world, so neighbouring segments continue one fire line. No-op with -perf-off firesheet.</summary>
        void KeepFront(int key, float3 mapRoot, float3 tangent, float radius, float height, float level, float gyA = float.NaN, float gyB = float.NaN)
        {
            if (!SheetsOn) return;
            var t = math.normalizesafe(new float2(tangent.x, tangent.z), new float2(1, 0));
            int i = KeepBody(key, BodyFront, mapRoot, math.clamp(radius * .55f, .05f, .35f), height, level);   // fb/firelook: deeper (a thin band read as a ribbon from above)
            if (i >= 0) { bodies[i].Axis = t; bodies[i].Length = math.max(radius, .05f); bodies[i].Quick = float.IsNaN(gyA); bodies[i].GyA = float.IsNaN(gyA) ? mapRoot.y : gyA; bodies[i].GyB = float.IsNaN(gyB) ? mapRoot.y : gyB; }
        }

        /// <summary>The body under key, made if new (and near the view): its index, or -1.</summary>
        int KeepBody(int key, int kind, float3 mapRoot, float radius, float height, float level)
        {
            if (!bodyIndex.TryGetValue(key, out int i))
            {
                // a new flame only near the view (a body is drawn and smokes only there; one off-view comes back up in ~2 s
                // when the view reaches it): a burning city far off costs nothing
                float vx = mapRoot.x - ViewFocus.x, vz = mapRoot.z - ViewFocus.z;
                if (viewPeriod > 0f) vx -= viewPeriod * math.round(vx / viewPeriod);
                if (vx * vx + vz * vz > ViewDistance * ViewDistance * 2.2f + 4f) return -1;
                if (bodyCount == MaxBodies)
                {
                    // the coolest gives way: found once a tick (TickBodies), not per call. fb/buildingfire anti-flash: it fades
                    // out over ~.4 s (Evict) and the new flame takes its place once it has gone, so nothing vanishes in a frame
                    if (bodyLow < 0 || bodyLow >= bodyCount || bodyLowValue >= level) return -1;
                    bodies[bodyLow].Evict = true;
                    bodyLow = -1;
                    return -1;
                }
                i = bodyCount++;
                bodies[i] = new FireBody { Key = key, Heat = 0f, Seed = math.frac(math.sin(key * 12.9898f) * 43758.5453f) * 97f, Eh = height, Er = radius, Ep = mapRoot };
                bodyIndex[key] = i;
                // every sub-flame starts at its own phase, so no two puff together
                for (int k = 0; k < SubMax; k++) bodyAnim[i * SubMax + k] = new float2(0f, math.frac(bodies[i].Seed * (.371f + .113f * k)));
            }
            ref var b = ref bodies[i];
            b.Kind = kind; b.Pos = mapRoot; b.Radius = radius; b.Height = height; b.Target = level; b.Seen = markClock;
            return i;
        }

        void RemoveBody(int i)
        {
            bodyIndex.Remove(bodies[i].Key);
            int last = --bodyCount;
            if (i != last)
            {
                bodies[i] = bodies[last]; bodyIndex[bodies[i].Key] = i;
                for (int k = 0; k < SubMax; k++) bodyAnim[i * SubMax + k] = bodyAnim[last * SubMax + k];
            }
        }

        /// <summary>Sub-flame k of a body (of <see cref="SubFlames"/>): its root's offset from the body's (world units), its
        /// radius, its height at full heat and its seed.</summary>
        static void SubFlame(in FireBody b, int k, out float3 off, out float r, out float h, out float seed)
        {
            off = default; r = b.Radius; h = b.Height; seed = b.Seed;
            float wide = Wide(b);
            if (wide > 0f)
            {
                // a wide low body (burning grass and litter, a smoulder bed): three narrower, taller tongues spread across it, so
                // it reads as a ragged band of flames rather than one flat blob
                // (the middle one is the main flame, narrowing into it as the body lowers; the outer two grow in, DrawBodies)
                int j = k == 0 ? 0 : k == 1 ? -1 : 1;
                float a0 = b.Seed * 2.3f;
                off = new float3(math.cos(a0), 0, math.sin(a0)) * (j * b.Radius * .62f);
                h = math.max(b.Height * 1.5f, b.Radius * .9f) * (.75f + .5f * math.frac(b.Seed * (3.1f + j)));
                r = b.Radius * .42f; seed = b.Seed + j * 13.1f;
                if (k == 0) { h = math.lerp(b.Height, h, wide); r = math.lerp(b.Radius, r, wide); }
                return;
            }
            if (k == 0) return;
            if (PerfFlags.OffFireShape)
            {
                // the plain column: a crown or a big seat gets a second, narrower and taller column off its axis
                float a = b.Seed * 2.1f;
                off = new float3(math.cos(a), 0, math.sin(a)) * (b.Radius * .35f);
                h = b.Height * 1.2f; r = b.Radius * .55f; seed = b.Seed + 31.7f;
                return;
            }
            // edge flames round the main one (a crown, a seat, a hull): each its own size, height, lean and phase, smaller and
            // so quicker (1.3-1.6x the main's rate by the puffing law), heights log-normal about the mean, clamped .6-1.5x
            float s = b.Seed + k * 7.31f;
            float h1 = math.frac(s * .6180339f), h2 = math.frac(s * .4142136f + .3f), h3 = math.frac(s * .7320508f + .6f), h4 = math.frac(s * .2360680f + .1f);
            float ang = b.Seed * 2.1f + k * 2.39996f + (h1 - .5f) * .8f;
            off = new float3(math.cos(ang), 0, math.sin(ang)) * (b.Radius * (.42f + .33f * h2));
            float g = (h1 + h3 + h4 - 1.5f) * 2f;
            h = b.Height * math.clamp(math.exp(.33f * g) * (b.Kind == BodyHull ? .8f : .9f), .6f, 1.5f);
            r = b.Radius * (.38f + .22f * h3);
            seed = b.Seed + k * 13.1f;
        }

        /// <summary>How far a ground flame or a smoulder is spread into its three tongues, 0..1: by degrees, as it sinks from
        /// taller than wide to low and wide (switched at .8, a smoulder's own proportions, embers changed shape in one frame).</summary>
        static float Wide(in FireBody b) => b.Kind == BodyGround || b.Kind == BodySmoulder ? math.smoothstep(.6f, .8f, b.Radius / math.max(b.Height, 1e-3f)) : 0f;

        /// <summary>How many flames a body is drawn as (at most; <see cref="DrawBodies"/> draws fewer far from the view).</summary>
        static int SubFlames(in FireBody b)
        {
            if (b.Kind == BodySheet || b.Kind == BodyFront) return 1;
            if (Wide(b) > 0f) return 3;
            if (PerfFlags.OffFireShape) return b.Kind == BodyCrown || b.Kind == BodySeat && b.Radius > .12f ? 2 : 1;
            // a burning crown: one large body and three edge flames; a building's seat and a hull: two or three
            return b.Kind == BodyCrown ? 4 : b.Kind == BodySeat ? (b.Radius > .1f ? 4 : 3) : b.Kind == BodyHull ? 3 : 1;
        }

        /// <summary>Whether a body's sub-flame k buds the body's one clump a puff (its main flame, on the tall kinds).</summary>
        static bool BudsClump(in FireBody b, int k) => k == 0 && (b.Kind == BodyCrown || b.Kind == BodySeat || b.Kind == BodyHull || b.Kind == BodySheet);

        /// <summary>The fire-puffing law at the game's scale: a flame drawn r units in radius is 2r x 12 m wide and puffs at
        /// 1.5 / sqrt(D) Hz (Xia et al.; a burning tree ~.55 Hz, a building seat ~1 Hz).</summary>
        static float PuffRate(float r) => 1.5f / math.sqrt(math.max(2f * r * 12f, .3f));

        /// <summary>A sub-flame's puff rate: from its width; a sheet's from its width along the wall; every front at one rate
        /// (a fire line's flamelets, ~1-3 m, puff at about .8 Hz).</summary>
        static float SubPuff(in FireBody b, float r, float h) => b.Kind == BodyFront ? FrontPuff : b.Kind == BodySheet ? PuffRate(b.Length) : PuffRate(r);

        const float FrontPuff = .8f, FrontCells = 8f;
        float frontAnim;

        /// <summary>fb/buildingfire anti-flash: the kinds drawn at their eased height, radius and root (buildings, their rubble
        /// and flame-ground fires, hulls); the forest's crowns, ground and fronts as they are kept.</summary>
        static bool EasedBody(int kind) => kind == BodySeat || kind == BodySheet || kind == BodySmoulder || kind == BodyHull;

        /// <summary>fb/buildingfire anti-flash: how much of a body is drawn, 0..1: its fade-in, and its last heat (it shrinks away
        /// before it is removed rather than vanishing from a third of its height).</summary>
        static float BodyShow(in FireBody b) => math.smoothstep(0f, 1f, b.Fade) * math.smoothstep(.01f, .06f, b.Heat);

        /// <summary>The flames' motion, a frame at a time on the effects clock: each sub-flame's phase advances at its puff rate
        /// and its field rises at what the eye sees of a real flame, .6 x its height per puff (McCaffrey: a structure crosses the
        /// top 60 % of the flame in one period, a third of the gas speed; SE/FireBody's field cell is .6 of the flame's height,
        /// so the rise is counted in cells, one a puff). Integrated, not t x rate, so a flame that grows as it catches, or dies
        /// back, never jumps its field.</summary>
        void AdvanceBodies(float dt, bool running = true)
        {
            stripDt = dt; stripRunning = running;
            if (dt <= 0f) return;
            // every front shares one clock, so where neighbouring segments overlap their fields match
            frontAnim += FrontPuff * dt;
            float ease = 1f - math.exp(-dt * 5f);   // fb/buildingfire anti-flash: ~.2 s
            for (int i = 0; i < bodyCount; i++)
            {
                ref var b = ref bodies[i];
                // fb/buildingfire anti-flash: a new flame grows in over ~.4 s, and a building's or a hull's flame follows a step in
                // its height, radius or root (a hit adding fire, a floor going, the roof's flamelets laid out afresh) over ~.2 s,
                // so none of them jumps in a frame (a hull's root follows it at once: it moves with the vehicle)
                b.Fade = math.min(1f, b.Fade + dt * 2.5f);
                if (EasedBody(b.Kind))
                {
                    b.Eh += (b.Height - b.Eh) * ease; b.Er += (b.Radius - b.Er) * ease;
                    if (b.Kind == BodyHull || math.distancesq(b.Ep, b.Pos) > .36f) b.Ep = b.Pos; else b.Ep += (b.Pos - b.Ep) * ease;
                }
                if (b.Kind == BodyFront)
                {
                    long t0 = StripStats ? System.Diagnostics.Stopwatch.GetTimestamp() : 0;
                    TickStrip(ref b, dt, running);   // its strip's ends, card and phase (FireStrips.cs)
                    if (StripStats) statTickTicks += System.Diagnostics.Stopwatch.GetTimestamp() - t0;
                }
                int n = SubFlames(b);
                for (int k = 0; k < n; k++)
                {
                    SubFlame(b, k, out _, out float r, out float h, out _);
                    float f = SubPuff(b, r, h);
                    ref var a = ref bodyAnim[i * SubMax + k];
                    a.x += f * dt;
                    a.y += f * dt;
                }
            }
        }

        /// <summary>The heat follows the fuel slowly (up over ~2 s, down over ~8 s once nothing renews it); the tips smoke.</summary>
        // the fire's frame cost by part, for the profiler and the hand-back's cost check (perf3.cs reads them by name)
        static readonly Unity.Profiling.ProfilerMarker PmBodies = new Unity.Profiling.ProfilerMarker("SE.Fire.Bodies"), PmForest = new Unity.Profiling.ProfilerMarker("SE.Fire.Forest"),
            PmSplat = new Unity.Profiling.ProfilerMarker("SE.Fire.Splat"), PmDraw = new Unity.Profiling.ProfilerMarker("SE.Fire.Draw");
        void TickBodies(float dt)
        {
            TickFireField(dt);   // checkpoint 2b: the fire's arrival field, its front markers and its window (FireFront.cs)
            if (dt <= 0f) return;
            using var pm = PmBodies.Auto();
            bodyLow = -1; bodyLowValue = float.MaxValue;
            for (int i = 0; i < bodyCount; i++)
            {
                ref var b = ref bodies[i];
                bool fed = markClock - b.Seen < 1.2f && !b.Evict;
                float target = fed ? b.Target : 0f;
                float rate = b.Evict ? 2.5f : target > b.Heat ? .55f : (fed ? .3f : .13f);
                b.Heat += (target - b.Heat) * math.saturate(dt * rate * 2f);
                if (!fed && b.Heat < .012f) { RemoveBody(i); i--; continue; }   // (fb/buildingfire anti-flash: .02 -> .012, where BodyShow has it all but gone)
                if (!b.Evict && b.Heat + b.Target < bodyLowValue) { bodyLowValue = b.Heat + b.Target; bodyLow = i; }
                BodySmoke(b, dt);
            }
            // a budget on all the bodies' smoke together (a city of burning buildings must not fill the screen with billows)
            bodySmokeBudget = math.min(BodySmokePerSecond * .5f, bodySmokeBudget + dt * BodySmokePerSecond);
        }

        const float BodySmokePerSecond = 40f;
        float bodySmokeBudget;
        int bodyLow = -1;
        float bodyLowValue = float.MaxValue;

        /// <summary>Smoke continuing the flame's motion from its tips: dark over a crown or a building, grey over a smoulder
        /// (a hull keeps its own white-grey smoke, VehicleBurn). Thin, lazy, six-way lit; near the view only.</summary>
        void BodySmoke(in FireBody b, float dt)
        {
            if (b.Kind == BodyHull || b.Heat < .1f || ViewDistance > 70f) return;
            // about three times the flame's volume in smoke: a burning crown or building pours it out
            float rate = b.Kind == BodyCrown || b.Kind == BodySeat || b.Kind == BodySheet ? .8f : .35f;
            if (b.Kind == BodySeat || b.Kind == BodySheet) { SmokeThin(out _, out float fewer); rate *= fewer; }   // fb/buildingfire: fewer of a building's billows at combat zoom
            if (bodySmokeBudget < 1f || R() > rate * b.Heat * dt * math.max(.4f, Intensity)) return;
            float dx = b.Pos.x - ViewFocus.x, dz = b.Pos.z - ViewFocus.z;
            if (viewPeriod > 0f) dx -= viewPeriod * math.round(dx / viewPeriod);
            if (dx * dx + dz * dz > ViewDistance * ViewDistance * 1.4f) return;
            bodySmokeBudget -= 1f;
            bool dark = b.Kind == BodyCrown || b.Kind == BodySeat || b.Kind == BodySheet;
            float g = dark ? .07f + R() * .05f : .38f + R() * .08f;
            float s = math.max(b.Radius, .12f) * (dark ? 1.3f : .9f), clear = 1f;
            if (b.Kind == BodySeat || b.Kind == BodySheet) { SmokeThin(out float thin, out clear); s *= thin; }   // fb/buildingfire: a building's smoke thinner at combat zoom (BuildingFire.cs)
            var top = b.Pos + new float3((R() - .5f) * b.Radius, b.Height * (.8f + .2f * b.Heat), (R() - .5f) * b.Radius);
            // a sheet or a front smokes all along its length
            if (b.Length > 0f) top += new float3(b.Axis.x, 0, b.Axis.y) * ((R() - .5f) * 2f * b.Length);
            // a column, not a blanket: it climbs off the tips (hot smoke rises fast), spreads only a little, cools grey
            FireSmoke6(top, Wind * .1f + new float3(0, .3f + .15f * R(), 0), s, s * 1.5f, 5f + R() * 2.5f,
                new float3(g, g * .97f, g * .95f), new float3(.3f, .3f, .3f), (dark ? .32f : .18f) * (1f - .5f * FireFar) * clear, .45f, .05f, dark ? .2f * b.Heat : .05f, b.Pos.y);
        }

        void DrawBodies(Bounds bounds)
        {
            using var pm = PmDraw.Auto();
            if (bodyCount == 0) return;
            if (!bodyTried)
            {
                bodyTried = true;
                var sh = Resources.Load<Shader>("Shaders/FireBody");
                if (sh != null && sh.isSupported)
                {
                    bodyMaterial = new Material(sh) { name = "SE fire bodies" };
                    bodyBuffer = new GraphicsBuffer(GraphicsBuffer.Target.Structured, MaxBodyShells, Marshal.SizeOf<FireBodyGpu>());
                    bodyMesh = BodyMesh();
                }
            }
            if (bodyMaterial == null || !EnsureTongues()) return;
            // the volume ends its own rays at the scene depth, so with the depth texture it needs no depth test (a trunk in the
            // fire hides only the flame behind it)
            // (measured: with no depth test every hidden flame pixel ran the volume; the depth test keeps early-Z)
            bodyMaterial.SetFloat(ZTestId, (float)CompareFunction.LessEqual);
            if (fireNoise == null) fireNoise = FireNoise();
            float cullR2 = ViewDistance * ViewDistance * 2.2f + 4f;
            var eye = Camera.main;   // fb/buildingfire anti-flash: the view the bodies are sorted for
            if (eye != null) { viewEye = eye.transform.position; viewFwd = eye.transform.forward; }
            int n = 0;
            float stripMix = BeginStrips();   // fb/firelook checkpoint 2: combat zoom draws the fronts as baked strips (FireStrips.cs)
            for (int i = 0; i < bodyCount && n < MaxBodyShells - SubMax; i++)
            {
                var b = bodies[i];
                if (b.Heat < .01f) continue;
                // only what can be on screen
                float cx = b.Pos.x - ViewFocus.x, cz = b.Pos.z - ViewFocus.z;
                if (viewPeriod > 0f) cx -= viewPeriod * math.round(cx / viewPeriod);
                if (cx * cx + cz * cz > cullR2) continue;
                var root = MapSpace.W(b.Pos);
                if (wrapNow && periodNow > 0f) root.x += periodNow * math.round((camXNow - root.x) / periodNow);
                if (b.Kind == BodyFront && stripMix > 0f) { AddStrip(i, root); if (stripMix >= 1f) continue; }
                // fb/buildingfire anti-flash (begin): drawn at its eased size and root (buildings, hulls), grown in and shrunk away
                float show = BodyShow(b);
                if (show < .02f) continue;
                if (EasedBody(b.Kind)) { root += MapSpace.W(b.Ep - b.Pos); b.Height = b.Eh; b.Radius = b.Er; }
                else if (b.Kind == BodyFront && b.Ends && b.StripOn) root += MapSpace.W(GlideFront(ref b));   // fb/firelook: a front marker's, as its strip glides (FireStrips.cs)
                // sub-flames by distance: all five near the camera, three at middle range, the main one far out; blended, so a
                // zoom or a pan grows and shrinks the edge flames rather than switching them (5 -> 3 at reach 6-8, 3 -> 1 at 18-22)
                float reach = ViewDistance + .5f * math.sqrt(cx * cx + cz * cz);
                int subs = math.min(SubFlames(b), reach < 8f ? 5 : reach < 22f ? 3 : 1);
                float midW = 1f - math.smoothstep(18f, 22f, reach), nearW = 1f - math.smoothstep(6f, 8f, reach);
                if (b.Kind == BodyGround || b.Kind == BodySmoulder) midW *= Wide(b);   // its outer tongues grow in as it widens
                // fb/buildingfire anti-flash (end)
                for (int k = 0; k < subs; k++)
                {
                    SubFlame(b, k, out var off, out float r, out float h, out float seed);
                    float w = show * (k == 0 ? 1f : k < 3 ? midW : nearW);   // fb/buildingfire anti-flash
                    if (w < .02f) continue;
                    var a = b.Kind == BodyFront ? new float2(frontAnim) : bodyAnim[i * SubMax + k];
                    // a sheet or a front runs along its axis (Unity xz); its field: a front's anchored in the world, so neighbours
                    // continue one line, a sheet's tongues about a third of its height wide
                    float4 shape = default; float cells = 1.6f / math.max(r, .06f);
                    if (b.Length > 0f)
                    {
                        var ax = MapSpace.W(new float3(b.Axis.x, 0, b.Axis.y));
                        shape = new float4(ax.x, ax.z, b.Length, b.Kind == BodyFront ? 1 : 2);
                        cells = b.Kind == BodyFront ? FrontCells : 1.6f / math.max(h * .35f, .04f);
                    }
                    if (BudsClump(b, k)) shape.w += 4;
                    float puff = SubPuff(b, r, h);
                    h *= w; r *= .4f + .6f * w;   // fb/buildingfire anti-flash: (the field's cells and rate from the full size, so it never swims)
                    var at = root + off;
                    bodyDepth[n] = math.dot(at + new float3(0, h * .5f, 0) - viewEye, viewFwd); bodyTie[n] = unchecked(b.Key * SubMax + k); bodyOrder[n] = n;   // fb/buildingfire anti-flash
                    bodyGpu[n++] = new FireBodyGpu { BaseH = new float4(at, h), Params = new float4(r, b.Heat, seed, b.Kind), Anim = new float4(a.x, a.y, puff, cells), Shape = shape };
                }
            }
            DrawStrips(bounds, stripMix);
            if (n == 0) return;
            // fb/buildingfire anti-flash (the user saw flames flash): the volumes blend premultiplied, so their order shows; drawn
            // in body order, a body removed (its slot taken by the last) swapped two overlapping flames in one frame. Back to
            // front by view depth, ties by key, so the order holds from frame to frame and is the right one
            bodyCmp ??= new BodyDepthOrder { D = bodyDepth, T = bodyTie };
            System.Array.Sort(bodyOrder, 0, n, bodyCmp);
            for (int j = 0; j < n; j++) bodySorted[j] = bodyGpu[bodyOrder[j]];
            bodyBuffer.SetData(bodySorted, 0, 0, n);
            bodyBlock.SetBuffer(FireBodiesId, bodyBuffer);
            bodyBlock.SetFloat(FxTimeId, fxClock);
            bodyBlock.SetTexture(FireNoiseId, fireNoise);
            bodyBlock.SetFloat(FireShapeId, PerfFlags.OffFireShape ? 0f : 1f);
            if (FireCards > 0 && EnsureCards())
            {
                // the step-3 A/B: the same flames as baked cards
                int m = math.min(FireCards, CardSets.Length - 1);
                bodyBlock.SetTexture(CardAtlasId, cardAtlas[m]);
                bodyBlock.SetTexture(CardFlowId, cardFlow[m] != null ? cardFlow[m] : (Texture)Texture2D.grayTexture);
                bodyBlock.SetVector(CardParamsId, new Vector4(CardRate[m], 1.3f, .7f, cardFlow[m] != null ? 1f : 0f));
                Graphics.RenderMeshPrimitives(new RenderParams(cardMaterial) { worldBounds = bounds, matProps = bodyBlock, shadowCastingMode = ShadowCastingMode.Off, receiveShadows = false }, cardMesh, 0, n);
                return;
            }
            Graphics.RenderMeshPrimitives(new RenderParams(bodyMaterial) { worldBounds = bounds, matProps = bodyBlock, shadowCastingMode = ShadowCastingMode.Off, receiveShadows = false }, bodyMesh, 0, n);
        }

        /// <summary>fb/firelook, the research's step-3 A/B (not a shipped look): 0 draws the bodies as procedural volumes
        /// (SE/FireBody), 1 as baked cards of Unity Labs' CC0 Flame03, 2 of its Flame02-temperature (SE/FireCards), on the
        /// same bodies, sizes, lean and puff phase. Set with the command-line argument <c>-firecards N</c>.</summary>
        public static int FireCards = ParseFireCards();
        static int ParseFireCards()
        {
            var a = System.Environment.GetCommandLineArgs();
            for (int i = 0; i + 1 < a.Length; i++) if (a[i] == "-firecards" && int.TryParse(a[i + 1], out int v)) return v;
            return 0;
        }
        static readonly string[] CardSets = { null, "CC0Flame03", "CC0Flame02t" };
        // atlas frames a puff: each set played so it decorrelates as fast as the volume does at the same puff rate (measured
        // on the sources: Flame03 at 1 source frame in 67 ms for a .78 Hz crown, Flame02-temperature 1 in 45 ms; 2 a frame)
        static readonly float[] CardRate = { 0f, 9.6f, 14.3f };
        static readonly int CardAtlasId = Shader.PropertyToID("_SE_CardAtlas"), CardFlowId = Shader.PropertyToID("_SE_CardFlow"), CardParamsId = Shader.PropertyToID("_SE_CardParams");
        Material cardMaterial; Mesh cardMesh; bool cardTried;
        readonly Texture2D[] cardAtlas = new Texture2D[3], cardFlow = new Texture2D[3];

        bool EnsureCards()
        {
            if (!cardTried)
            {
                cardTried = true;
                var sh = Resources.Load<Shader>("Shaders/FireCards");
                if (sh != null && sh.isSupported)
                {
                    cardMaterial = new Material(sh) { name = "SE fire cards (A/B)" };
                    // a strip: 2 across, 9 up, so the curved lean bends it
                    const int rows = 9;
                    var verts = new Vector3[2 * rows]; var uvs = new Vector2[2 * rows]; var tris = new int[(rows - 1) * 6];
                    for (int r = 0; r < rows; r++)
                        for (int c = 0; c < 2; c++) { verts[r * 2 + c] = new Vector3(c, r / (float)(rows - 1), 0); uvs[r * 2 + c] = new Vector2(c, r / (float)(rows - 1)); }
                    for (int r = 0, t = 0; r < rows - 1; r++) { int v = r * 2; tris[t++] = v; tris[t++] = v + 2; tris[t++] = v + 1; tris[t++] = v + 1; tris[t++] = v + 2; tris[t++] = v + 3; }
                    cardMesh = new Mesh { name = "SE fire card", vertices = verts, uv = uvs, triangles = tris, bounds = new Bounds(Vector3.zero, Vector3.one * 1000f) };
                    for (int s = 1; s < CardSets.Length; s++)
                    {
                        cardAtlas[s] = Resources.Load<Texture2D>("Textures/" + CardSets[s] + "Atlas");
                        cardFlow[s] = Resources.Load<Texture2D>("Textures/" + CardSets[s] + "Flow");
                    }
                }
            }
            int m = math.min(FireCards, CardSets.Length - 1);
            return cardMaterial != null && cardAtlas[m] != null;
        }

        Texture3D fireNoise;
        static readonly int FireNoiseId = Shader.PropertyToID("_SE_FireNoise"), FireShapeId = Shader.PropertyToID("_SE_FireShape");

        /// <summary>The flame field's noise: 64^3 of tiling gradient noise, 8 lattice cells a side (one trilinear tap in
        /// SE/FireBody instead of eight hashes), its contrast normalised (mean .5, sd .2), 256 KB.</summary>
        static Texture3D FireNoise()
        {
            const int S = 64;
            var v = new float[S * S * S];
            var rep = new float3(8f);
            double sum = 0, sq = 0;
            int i = 0;
            for (int z = 0; z < S; z++)
                for (int y = 0; y < S; y++)
                    for (int x = 0; x < S; x++)
                    {
                        float f = noise.pnoise(new float3(x, y, z) * (8f / S), rep);
                        v[i++] = f; sum += f; sq += (double)f * f;
                    }
            float mean = (float)(sum / v.Length), sd = (float)math.sqrt(math.max(sq / v.Length - mean * mean, 1e-8));
            var px = new byte[v.Length];
            for (i = 0; i < v.Length; i++) px[i] = (byte)math.clamp(math.round((.5f + (v[i] - mean) / sd * .2f) * 255f), 0f, 255f);
            var t = new Texture3D(S, S, S, TextureFormat.R8, false) { name = "SE fire noise", wrapMode = TextureWrapMode.Repeat, filterMode = FilterMode.Bilinear };
            t.SetPixelData(px, 0);
            t.Apply(false, true);
            return t;
        }

        /// <summary>The body's bounding hull: the tongue lathe (14 sides, 12 rings) closed at its root by a cap whose centre is
        /// flagged uv.y = -1, so every ray into the volume enters through exactly one front face, from any side.</summary>
        static Mesh BodyMesh()
        {
            var m = TongueMesh();
            var verts = new System.Collections.Generic.List<Vector3>(m.vertices);
            var uvs = new System.Collections.Generic.List<Vector2>(m.uv);
            var tris = new System.Collections.Generic.List<int>(m.triangles);
            const int sides = 14;
            int c = verts.Count;
            verts.Add(Vector3.zero); uvs.Add(new Vector2(0f, -1f));
            // the root ring is the lathe's first (v = 0): fan it to the centre, facing down
            for (int s = 0; s < sides; s++) { tris.Add(c); tris.Add(s); tris.Add(s + 1); }
            m.name = "SE fire body hull";
            m.SetVertices(verts); m.SetUVs(0, uvs); m.SetTriangles(tris, 0);
            m.bounds = new Bounds(Vector3.zero, Vector3.one * 1e5f);
            return m;
        }

        /// <summary>Building and hull bodies' light into the fire light map (a burning hex lights it itself), pulsing with them.</summary>
        void SplatBodies(float minX, float minZ, float texel)
        {
            using var pm = PmSplat.Auto();
            for (int i = 0; i < bodyCount; i++)
            {
                var b = bodies[i];
                // fb/firelook step 4: the front's flame line lights the ground and trunks it is reaching (the hex's own light
                // sits at its middle); short-ranged, so the line reads as lit ground, not an orange wash
                // (checkpoint 2: a little ahead of the line, so the grass and trunks in front catch it)
                if (b.Kind == BodyFront && b.Heat >= .05f) { SplatFire(b.Pos + new float3(b.Axis.y * .12f, b.Height * .5f, -b.Axis.x * .12f), .12f + b.Height * .5f, .75f * b.Heat, 1.1f + b.Height * 1.6f, minX, minZ, texel); continue; }
                if (b.Heat < .05f || (b.Kind != BodySeat && b.Kind != BodyHull && b.Kind != BodyCrown && b.Kind != BodySheet)) continue;
                float s = math.max(b.Radius, b.Length) * 2f;
                // a burning tree lights the trunks and the ash round it (the lead: "fire lights its surroundings ... strong at
                // night"); weaker than a seat, the light map's knee keeps a whole stand from summing to white
                float k = b.Kind == BodyCrown ? .45f : 1f;
                SplatFire(b.Pos + new float3(0, b.Height * .4f, 0), .08f + s * .5f, (.4f + s * 1.6f) * b.Heat * k, .6f + s * 2.6f, minX, minZ, texel);
            }
        }

        /// <summary>One wildfire tick of a burning hex near the view as persistent bodies (no particle flames). Close in: each of
        /// its burning trees burns as one body from its foot up through its crown and above it, and on the front (and where it
        /// has no trees) a low wide body of burning grass and litter laps the neighbouring cells', so the front reads as one
        /// continuous band. Far out: one tall body per hex, the rolling wall of the crown fire. Keys are the hex's tile.</summary>
        int ForestBodies(int i, float3 p, float level, bool front, bool close)
        {
            int tile = fireTile[i];
            float k0 = front ? 1f : .65f;
            if (ViewDistance > FarFireDistance)
            {
                // checkpoint 2b: far out too the front's markers carry the flames (FireFront.cs), never a flame per hex
                if (FieldOn && field.Any) return 1;
                float far = math.saturate((ViewDistance - FarFireDistance) / 60f);
                KeepFlame(tile * 8 + 7, BodyGround, new float3(p.x + (front ? fireOut[i].x * .2f : 0f), p.y, p.z + (front ? fireOut[i].y * .2f : 0f)),
                    .5f, (front ? .55f : .3f) * (.6f + .4f * level) * (1f + .4f * far), math.saturate(level * k0 + .15f));
                return 1;
            }
            if (SheetsOn) return FrontBodies(i, p, level, close);
            int trees = TreesNear != null ? TreesNear(p.x, p.z, .8f, treeBuf) : 0;
            if (trees > 0)
            {
                int lit = math.min(trees, 1 + (int)(level * 2.2f));
                for (int k = 0; k < lit; k++)
                {
                    var t = treeBuf[k * trees / lit];
                    float h = math.clamp(t.z, .15f, 1.6f), cr = math.clamp(t.w, .06f, .5f);
                    float gy = GroundAt != null ? GroundAt(t.x, t.y) : p.y;
                    KeepFlame(tile * 8 + k, BodyCrown, new float3(t.x, gy, t.y), math.clamp(cr * .9f, .08f, .4f), h * 1.05f, math.saturate(level * k0 + .15f));
                }
            }
            if (front || trees == 0)
            {
                var at = p;
                if (front) { at.x += fireOut[i].x * .25f; at.z += fireOut[i].y * .25f; }
                at.y = GroundOr(at);
                KeepFlame(tile * 8 + 7, BodyGround, at, .42f, (.12f + .12f * level) * (front ? 1.1f : .7f), math.saturate(level * k0 + .1f));
            }
            return ForestSparks(p, level, close);
        }

        /// <summary>fb/firelook: how charred a hex's standing trees are (GroundField.CharAt): its crowns burn through a window
        /// of it and die as it fills.</summary>
        public System.Func<int, float> HexChar;
        /// <summary>fb/firelook: a hex's ash (GroundField.AshAt): burnt ground is behind the front, never ahead of it.</summary>
        public System.Func<int, float> HexAsh;

        static float Hash01(int k) => math.frac(math.sin(k * 12.9898f + 4.1414f) * 43758.5453f);

        /// <summary>
        /// fb/firelook step 4 (the coordinator: "one ragged, continuous burning edge ... black behind, green ahead, uneven
        /// heights, some gaps and a few flare-ups; behind it only smoulder, glowing trunks and smoke"). A burning hex near the
        /// view as the fire's structure rather than a flame per tree:
        ///   * the burning EDGE: every edge of the hex that faces ground still to burn carries two front segments
        ///     (<see cref="KeepFront"/>, the field anchored in the world so the neighbours' run on as one band) just inside the
        ///     edge, each its own height, now and then a gap, a few of them flaring up, all surging slowly; an edge with no
        ///     trees ahead of it burns low and dies down (the fire has nowhere to go);
        ///   * the CROWNS in the hex burn through a window of its char (<see cref="HexChar"/>), the trees nearest the edge it
        ///     came in by first, each seated in its crown; once a crown's window is past its flame dies (its leaves then fall
        ///     away, Foliage.shader);
        ///   * behind the edge (no edge left, or every crown burnt out): only a smoulder here and there, the trunks' embers and
        ///     the hex's smoke.
        /// Keys: tile * 8 + 0..5 the crowns, + 6 the smoulder; the front segments their own range (<see cref="FrontKey"/>).
        /// </summary>
        int FrontBodies(int i, float3 p, float level, bool close)
        {
            using var pm = PmForest.Auto();
            int tile = fireTile[i], edges = fireEdges[i], fuel = fireFuel[i];
            float c = HexChar != null ? HexChar(tile) : .3f;
            int spent = 1;
            bool fieldOn = FieldOn && field.Any;   // checkpoint 2b: the front is the field's markers (FireFront.cs), not the hex's edges
            if (edges != 0 && fireGrid != null && !fieldOn)
            {
                float cx = fireGrid.CenterX(tile), cz = fireGrid.CenterZ(tile);
                for (int d = 0; d < 6; d++)
                {
                    if ((edges & (1 << d)) == 0) continue;
                    int nb = fireGrid.Neighbor(tile, d);
                    if (nb < 0) continue;
                    float2 dir = math.normalizesafe(new float2(fireGrid.DxWrap(cx, fireGrid.CenterX(nb)), fireGrid.CenterZ(nb) - cz));
                    float2 tan = new float2(-dir.y, dir.x);
                    bool ahead = (fuel & (1 << d)) != 0;
                    for (int s = 0; s < 2; s++)
                    {
                        int key = FrontKey(tile, d, s);
                        float h0 = Hash01(key), h1 = Hash01(key + 7919), h2 = Hash01(key + 104729);
                        // just inside the edge (its middle .866 out), wandering in and out a little
                        float2 at2 = new float2(p.x, p.z) + dir * (.74f + .16f * h1) + tan * ((s - .5f) * .5f + (h2 - .5f) * .08f);
                        var at = new float3(at2.x, 0, at2.y);
                        at.y = GroundOr(at);
                        // a slow surge (10-25 s) of its own, and a few flare-ups
                        float surge = .5f + .5f * math.sin(markClock * (.25f + .35f * h1) + h0 * 40f);
                        float flare = h0 > .88f ? 1.6f : 1f;
                        // a fresh hex (blaze 1) already carries a proper flame line; one facing ground it cannot take dies down
                        float h = (ahead ? .3f + .4f * h2 : .09f + .07f * h2) * (.6f + .8f * surge) * flare * (.7f + .3f * level);
                        // a gap in the line is low flame and embers, never nothing (the coordinator, checkpoint 2: never below
                        // 15-20 % of the edge's height)
                        if (h0 < .1f) h *= .2f;
                        float lv = math.saturate((ahead ? .6f + .4f * level : .3f + .25f * level) * (.8f + .2f * surge));
                        // the baked strip's two ends on the ground (FireStrips.cs: it follows the ground at both ends and the middle)
                        float half = StripHalf(.27f + .05f * h1);
                        var ea = new float3(at.x - tan.x * half, 0, at.z - tan.y * half); var eb = new float3(at.x + tan.x * half, 0, at.z + tan.y * half);
                        KeepFront(key, at, new float3(tan.x, 0, tan.y), .27f + .05f * h1, h, lv, GroundOr(ea), GroundOr(eb));
                    }
                    spent++;
                }
            }
            // the crowns: each through its window of the hex's char, those nearest the edge the fire came in by catching first
            int trees = TreesNear != null ? TreesNear(p.x, p.z, .9f, treeBuf) : 0;
            bool any = false;
            float2 back = -fireOut[i];   // toward the burnt side (the fire came from there)
            // fb/treepass: with the arrival field every tree is on its own clock (EffectsRenderer.TreeFires.cs); the loop below is the look without it
            if (fieldOn) any = CrownFires(p, tile, level);
            for (int k = 0, slot = 0; !fieldOn && k < trees && slot < 6; k++)
            {
                var t = treeBuf[k];
                // a charred snag (a burnt-out hex's remains, ChunkMeshJob: a third as wide) has no crown left to burn: a flame
                // there floated over a bare pole
                if (t.w < .1f) continue;
                // one tree comes back once per part it is drawn in (its batches): one flame each
                bool dup = false;
                for (int q = 0; q < k && !dup; q++) dup = math.abs(treeBuf[q].x - t.x) < .02f && math.abs(treeBuf[q].y - t.y) < .02f;
                if (dup) continue;
                int tk = (int)(t.x * 73.1f) * 7919 + (int)(t.y * 91.7f);
                float ht = Hash01(tk);
                float proj = math.dot(new float2(t.x - p.x, t.y - p.z), back);   // +: nearer where it came from, caught earlier
                // its crown catches at char s (the side the fire came in by first, ~0-14 s after the hex) and burns ~10 s; every
                // crown is out by char .65, before its leaves start to fall (Foliage.shader SE_CrownBurn, from .66)
                float s0 = math.clamp(.17f - .19f * math.clamp(proj, -1f, 1f) + (ht - .5f) * .1f, 0f, .36f);
                float win = math.smoothstep(s0, s0 + .05f, c) * (1f - math.smoothstep(s0 + .18f, s0 + .29f, c));
                if (c < s0 + .29f) any = true;
                if (fieldOn)
                {
                    // checkpoint 2b: a crown torches as the front passes its tree (the field's age there), about a third of
                    // them, each for ~10 s: at combat zoom a few at a time along the line, not every crown of the hex together
                    float age = FieldAge(t.x, t.y);
                    if (!float.IsNaN(age))
                    {
                        float a0 = 1f + 3f * ht;
                        win = ht < .38f ? math.smoothstep(a0, a0 + 2f, age) * (1f - math.smoothstep(a0 + 8f, a0 + 12f, age)) : 0f;
                        if (age < a0 + 12f) any = true;
                    }
                }
                if (win < .04f) continue;
                float h = math.clamp(t.z, .15f, 1.6f), cr = math.clamp(t.w, .06f, .5f);
                float gy = GroundAt != null ? GroundAt(t.x, t.y) : p.y;
                // seated in the crown (a fifth of the way up the tree), its tongues among the leaves and licking a little
                // above them (taller, they hovered over the crown as a fireball)
                float lvC = math.saturate((.35f + .65f * level) * win);
                if (fieldOn)
                {
                    // checkpoint 2b (the coordinator: "the round orange blobs under the oaks' crowns are the old volumes; give the
                    // crowns the baked look too, seated in the leaves"): at every zoom the crowns burn (out to FarFireDistance), a
                    // baked strip standing in the crown, its foot a third of the way up the tree among the leaves, turned to the
                    // camera (no switch to the old volumes when zooming out)
                    var root = new float3(t.x, gy + h * .32f, t.y);
                    KeepFront(CrownStripKey(t.x, t.y), root, new float3(crownTan.x, 0, crownTan.y), math.clamp(cr * 1.05f, .1f, .45f), h * (.55f + .2f * ht), lvC, root.y, root.y);
                }
                else KeepFlame(tile * 8 + slot, BodyCrown, new float3(t.x, gy + h * .2f, t.y), math.clamp(cr * .85f, .07f, .36f), h * (.62f + .25f * ht), lvC);
                slot++;
            }
            // behind the edge: a smoulder here and there
            if (edges == 0 || !any) SmoulderBody(tile, p, .55f + .45f * level);
            return spent + ForestSparks(p, level, close) - 1;
        }

        /// <summary>A crown strip's key: its tree's (map position to 1/64 unit, the map's wrap folded in), so a crown's flame
        /// stays on its tree (keyed by hex and slot, a key moved to the next tree when one ahead of it caught or burnt out:
        /// 2026-12-30, its strip slid a unit in a frame). Clear of the front segments' range (from 0x50000000) and the markers'
        /// (from 0x60000000).</summary>
        int CrownStripKey(float x, float z)
        {
            if (viewPeriod > 0f) x -= viewPeriod * math.floor(x / viewPeriod);
            int ix = (int)math.floor(x * 64f), iz = (int)math.floor(z * 64f);
            return unchecked((int)0x58000000 + ((ix * 73856093 ^ iz * 19349663) & 0x07FFFFFF));
        }

        /// <summary>Front segment keys: their own range, clear of the crown and smoulder keys (tile * 8 + k) and the others.</summary>
        static int FrontKey(int tile, int d, int s) => unchecked((int)0x50000000 + tile * 12 + d * 2 + s);

        /// <summary>Sparks over a burning hex near the view; returns the particles spent (1 for the hex itself). (2026-12-30: no more
        /// shimmer: it was the explosions' shock front, a ring racing out over the trees every few seconds.)</summary>
        int ForestSparks(float3 p, float level, bool close)
        {
            int spent = 1;
            if (close && R() < level * .5f)
            {
                var v = new float3(Wind.x * .35f + (R() - .5f) * .3f, .4f + R() * .5f, Wind.z * .35f + (R() - .5f) * .3f);
                Emit(p + new float3((R() - .5f) * 1.2f, .2f + R() * .35f, (R() - .5f) * 1.2f), v, .005f + R() * .003f, 0, 1.6f + R() * 1.6f,
                    new float3(1f, .62f, .2f), new float3(.9f, .22f, .04f), 1f, true, 2.5f, .5f, .1f, Streak, default, true);
                spent++;
            }
            return spent;
        }

        /// <summary>A smouldering hex near the view keeps one small, dull persistent flame on about a quarter of them (stable by
        /// tile), swelling now and then as if it might flare back.</summary>
        void SmoulderBody(int tile, float3 p, float s)
        {
            // fb/firelook step 4: only on ground the front left a moment ago (its smoulder still high), and fewer: a flame on a
            // quarter of every burnt hex read as flecks spread evenly over the whole burn
            if (s < .6f || math.frac(math.sin(tile * 91.17f) * 43758.5453f) > .2f) return;
            float a = math.frac(math.sin(tile * 17.3f) * 9631.7f) * 6.283f;
            var at = p + new float3(math.cos(a) * .3f, 0, math.sin(a) * .3f);
            at.y = GroundOr(at);
            // fb/firelook step 4: low and dull (bright flecks over the burnt ground read as a fire everywhere)
            KeepFlame(tile * 8 + 6, BodySmoulder, at, .08f + .04f * s, .09f + .06f * s, math.saturate(.18f + .22f * s * (.6f + .4f * math.sin(markClock * .21f + tile))));
        }

        void DisposeBodies()
        {
            bodyBuffer?.Release(); bodyBuffer = null;
            if (bodyMaterial != null) Object.Destroy(bodyMaterial);
            if (bodyMesh != null) Object.Destroy(bodyMesh);
            if (fireNoise != null) Object.Destroy(fireNoise);
            if (cardMaterial != null) Object.Destroy(cardMaterial);
            if (cardMesh != null) Object.Destroy(cardMesh);
            DisposeStrips();
        }
    }
}
