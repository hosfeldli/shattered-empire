using System.Runtime.InteropServices;
using SE.Runtime.Rendering;
using Unity.Mathematics;
using UnityEngine;
using UnityEngine.Rendering;

namespace SE.Runtime.Effects
{
    /// <summary>
    /// fb/firelook checkpoint 2 (2026-12-30; the coordinator: the procedural volume failed three rounds at combat zoom, "if that
    /// fails, go to baked"): at combat zoom every front segment (<see cref="KeepFront"/>) is drawn as a BAKED STRIP: a Mantaflow
    /// line fire seen from the game's own camera pitch (tools/blender/build_fire_strip.py: r the flame light, g the smoke's
    /// opacity, b the flame's coverage; 8 x 8 frames of 768 x 288, optical flow between them), so the fire line is one line, not
    /// pieces:
    ///   * each strip runs a third longer than its segment's share of the edge (neighbours overlap by about a third) and a gap is
    ///     a low strip (FrontBodies), never nothing;
    ///   * its foot follows the ground at both ends and the middle (the ends' heights kept with the body, GyA / GyB);
    ///   * it stands on its line, up the camera's up (the bake is a side view at ~45 degrees down, as the combat camera), so its
    ///     tongues stand upright on screen where the line slopes; seen end-on (a line running away from the view) it fades
    ///     into three narrow pieces standing on the line, square to the view, each a window of the bake a third as wide
    ///     (tongues at their natural size), so the line reads as a column of single flames on it and none stands out across
    ///     it (the turned, shortened strip stuck out ~6 m into the grass and the black like a comb, 2026-12-30);
    ///   * colour from a ramp in the shader (FireStrip.shader): day, night and the zone grade stay the game's.
    /// The ground under it: the FRONT LINE MAP (<see cref="FrontMapRes"/>², RGHalf, a window round the view, 15 Hz): r a glowing
    /// line along every front segment's foot (about half a flame's height wide), g the char just behind it (the burning side), so
    /// Terrain.shader paints a continuous glowing edge with black right behind it; the fire light map lights the grass and trunks
    /// in front (SplatBodies). The volume fronts fade out as the strips fade in (zoom 5.5-7.5; _SE_FrontStripMix).
    /// -perf-off firestrip: the volume fronts at every zoom. (Checkpoint 2b: the strips are the front markers riding the fire's
    /// arrival field, EffectsRenderer.FireFront.cs; the ground reads the field's window, not a line map.)
    /// </summary>
    public sealed partial class EffectsRenderer
    {
        const int MaxStrips = 2048, FrontMapRes = 256;
        // the bake (build_fire_strip.py): the frame is 5.1 m wide over a 4.5 m burner, its foot .14 m above the frame's bottom
        // on the 1.91 m screen-up axis, flames ~1.5 m
        const float StripFrameOverFuel = 5.1f / 4.5f, StripFootV = .14f / 1.91f, StripAspect = 288f / 768f, StripFlameM = 1.5f, StripFrameM = 5.1f;

        [StructLayout(LayoutKind.Sequential)]
        struct StripGpu
        {
            public float4 A;   // xyz the card's left foot (Unity world), w seed
            public float4 B;   // xyz its right foot, w heat
            public float4 M;   // xyz its middle foot, w the card's height (world, along its face)
            public float4 P;   // x its frame (0..64, integrated on the CPU: TickStrip), y unused, z the bake's window width (0 the whole frame; a piece), w fade
        }

        /// <summary>Look-dev knobs (live through script eval): x the ramp's heat scale, y the core's emission, z the flame's
        /// opacity, w the smoke's (FireStrip.shader _SE_StripLook).</summary>
        public static Vector4 StripLook = new Vector4(1f, 1.6f, .55f, .75f);
        /// <summary>x flame height, y strip length, z ground line width, w ground line strength (multipliers).</summary>
        public static Vector4 StripTune = new Vector4(1f, 1f, 1f, 1f);
        static readonly int StripLookId = Shader.PropertyToID("_SE_StripLook");
        readonly StripGpu[] stripGpu = new StripGpu[MaxStrips];
        int stripCount;
        float3 stripCam, stripFwd, stripRight, stripUp;   // the camera (Unity world): how end-on each strip is seen, the draw order
        const float PieceW = .3f;   // an end-on strip's pieces: each this share of the strip's length and of the bake's frame
        const float PieceAt = .62f;   // the outer two this far from the middle to each end
        GraphicsBuffer stripBuffer;
        Material stripMaterial;
        Mesh stripMesh;
        Texture2D stripAtlas, stripFlow;
        bool stripTried;
        readonly MaterialPropertyBlock stripBlock = new MaterialPropertyBlock();
        static readonly int StripsId = Shader.PropertyToID("_SE_FireStrips"), StripAtlasId = Shader.PropertyToID("_SE_StripAtlas"),
            StripFlowId = Shader.PropertyToID("_SE_StripFlow"), FrontStripMixId = Shader.PropertyToID("_SE_FrontStripMix"),
            FrontTexId = Shader.PropertyToID("_SE_FrontTex"), FrontRectId = Shader.PropertyToID("_SE_FrontRect");

        /// <summary>A front strip's half-length along the edge for a segment of half-length r (the two segments of an edge
        /// sit .5 apart: these overlap by about a third), with the bake's margin round the burner.</summary>
        static float StripHalf(float r) => (r * 1.25f + .03f) * StripFrameOverFuel;

        bool StripsReady()
        {
            if (!stripTried)
            {
                stripTried = true;
                var sh = Resources.Load<Shader>("Shaders/FireStrip");
                stripAtlas = Resources.Load<Texture2D>("Textures/FireStripAAtlas");
                stripFlow = Resources.Load<Texture2D>("Textures/FireStripAFlow");
                if (sh != null && sh.isSupported && stripAtlas != null)
                {
                    stripMaterial = new Material(sh) { name = "SE fire strips" };
                    stripBuffer = new GraphicsBuffer(GraphicsBuffer.Target.Structured, MaxStrips, Marshal.SizeOf<StripGpu>());
                    // three columns (left foot, middle, right foot) by two rows (foot, top)
                    var verts = new Vector3[6]; var uvs = new Vector2[6];
                    for (int c = 0; c < 3; c++) for (int r = 0; r < 2; r++) { verts[c * 2 + r] = Vector3.zero; uvs[c * 2 + r] = new Vector2(c * .5f, r); }
                    var tris = new[] { 0, 1, 3, 0, 3, 2, 2, 3, 5, 2, 5, 4 };
                    stripMesh = new Mesh { name = "SE fire strip", vertices = verts, uv = uvs, triangles = tris, bounds = new Bounds(Vector3.zero, Vector3.one * 1e5f) };
                }
            }
            return stripMaterial != null;
        }

        /// <summary>How far the fronts are drawn as strips (1 at combat zoom, 0 from ~7.5 out), and the frame's strips reset.</summary>
        float BeginStrips()
        {
            stripCount = 0;
            if (PerfFlags.OffFireStrip || !SheetsOn || !StripsReady()) { Shader.SetGlobalFloat(FrontStripMixId, 0f); return 0f; }
            var cam = Camera.main;
            stripCam = cam != null ? (float3)cam.transform.position : float3.zero;
            stripFwd = cam != null ? (float3)cam.transform.forward : new float3(0, 0, 1);
            stripRight = cam != null ? (float3)cam.transform.right : new float3(1, 0, 0);
            stripUp = cam != null ? (float3)cam.transform.up : new float3(0, 1, 0);
            float mix = 1f - math.smoothstep(5.5f, 7.5f, ViewDistance);
            if (mix < .002f) mix = 0f; else if (mix > .998f) mix = 1f;
            Shader.SetGlobalFloat(FrontStripMixId, mix);
            return mix;
        }

        /// <summary>A strip's targets this frame (map, from its root): its two ends, its card height and its tempo.</summary>
        void StripTargets(in FireBody b, out float3 oa, out float3 ob, out float cardH, out float fps)
        {
            float half;
            if (b.Ends)
            {
                // checkpoint 2b: a front marker's strip, its two ends laid on the field's contour (it bends with the line)
                oa = b.EndA - b.Pos; ob = b.EndB - b.Pos;
                float2 m2 = (oa.xz + ob.xz) * .5f, tw = ob.xz - oa.xz;
                float lw = math.length(tw);
                half = math.max(lw * .5f * StripTune.y, .05f);
                if (lw > 1e-4f) { oa.xz = m2 - tw / lw * half; ob.xz = m2 + tw / lw * half; }
            }
            else
            {
                half = StripHalf(b.Length) * StripTune.y;
                var ax = new float3(b.Axis.x, 0, b.Axis.y) * half;
                oa = -ax; ob = ax; oa.y = b.GyA - b.Pos.y; ob.y = b.GyB - b.Pos.y;
            }
            // the strip's flames as tall as the body's, within what the bake stands: the card scales uniformly with its length and
            // stretches up at most a third
            float len = half * 2f, natural = len * StripFlameM / StripFrameM;   // the bake's flame height on a card this long
            float want = b.Height * (.45f + .55f * b.Heat);
            float stretch = math.clamp(want / math.max(natural, .01f), .35f, 1.35f) * StripTune.x;
            cardH = len * StripAspect * stretch;
            // real tempo: a flame h metres tall (a game unit is 12 m) puffs ~1.5 / sqrt(h) Hz; the sim ran at 24 fps with ~1.5 m
            // flames, so it plays at 24 sqrt(1.5 / h)
            float hm = math.max(natural * stretch * 12f, .3f);
            fps = 24f * math.sqrt(StripFlameM / hm);
        }

        /// <summary>A front body's strip, once a frame (AdvanceBodies), on or off screen (2026-12-30, the user saw flames flash,
        /// jump and clip): its root and its two ends (map) glide toward this frame's targets (the root at most .6 unit/s, easing
        /// over ~.3 s, the ends .25 over ~.6 s), its card height over ~.3 s and its tempo over ~1 s, so a walked end that snaps, a marker that steps or goes off
        /// the line never jumps the strip; each end goes to the target nearer it (when the line's direction turns over, its
        /// ends never pass through each other, so its flames neither shrink to nothing nor mirror); and its frame PHASE is
        /// integrated here (dt x frames a second), never time x a rate that changes (which played the bake at -240..+290 frames
        /// a second 150 s into a match, and worse with time). Stops while the game is paused. A new strip starts at its targets
        /// (its fade, from the heat, at 0).</summary>
        void TickStrip(ref FireBody b, float dt, bool running)
        {
            StripTargets(b, out var oa, out var ob, out float cardH, out float fps);
            float3 ta = b.Pos + oa, tb = b.Pos + ob;
            if (!b.StripOn)
            {
                b.StripOn = true; b.GR = b.Pos; b.GA = ta; b.GB = tb; b.CardH = cardH; b.Fps = fps; b.Phase = math.frac(b.Seed * .6180339f) * 64f;
                b.Eh = b.Height; b.K = -1f;
                return;
            }
            if (dt <= 0f) return;
            if (math.length(MapDelta(b.GA, tb)) + math.length(MapDelta(b.GB, ta)) < math.length(MapDelta(b.GA, ta)) + math.length(MapDelta(b.GB, tb))) { var sw = ta; ta = tb; tb = sw; }
            // the ends slower than the root: an end whose walk along the line turned back (a bay closing) drew its strip in within
            // a third of a second, squeezing its flames sideways
            // (from higher up the markers stand further apart, their strips as much longer: as much faster too)
            float wide = b.Ends ? math.max(1f, fronts.Gap / .55f) : 1f;
            float tau = b.Quick ? .3f : .6f, most = b.Quick ? .6f : .25f * wide;
            b.GR = Glide(b.GR, b.Pos, dt, .3f, .6f * wide); b.GA = Glide(b.GA, ta, dt, tau, most); b.GB = Glide(b.GB, tb, dt, tau, most);
            b.CardH += math.clamp((cardH - b.CardH) * (1f - math.exp(-dt / .3f)), -.6f * dt, .6f * dt);
            if (b.Ends) b.Eh += math.clamp((b.Height - b.Eh) * (1f - math.exp(-dt / .3f)), -.6f * dt, .6f * dt);   // its volume's (GlideFront)
            // a front catching, or dying where nothing is left to burn, takes about a second: from its heat alone (.02 to .3) a new
            // strip stood at full height within ten frames, a flash beside a line that had been dark
            float vis = math.smoothstep(.02f, .3f, b.Heat);
            b.Vis = b.Quick ? vis : b.Vis + math.clamp(vis - b.Vis, -1.4f * dt, .9f * dt);
            b.Fps += (fps - b.Fps) * (1f - math.exp(-dt));
            if (running) { b.Phase += dt * b.Fps; if (b.Phase >= 64f) b.Phase -= 64f * math.floor(b.Phase / 64f); }
        }

        /// <summary>A front marker's body as its VOLUME draws it (from the middle zoom out, FireBodies.cs DrawBodies): along its
        /// strip's glided ends, at its eased height, its root moved by the returned offset (map). As the marker gave it this frame,
        /// a volume swung square across the line and back from one frame to the next wherever the field is nearly level (its
        /// gradient turns over there), a big flame flashing on and off (2026-12-30).</summary>
        float3 GlideFront(ref FireBody b)
        {
            float2 ln = MapDelta(b.GA, b.GB).xz;
            float l = math.length(ln);
            b.Axis = math.normalizesafe(ln, new float2(1, 0));
            b.Length = math.max(l * .5f / 1.2f, .05f);
            b.Radius = math.clamp(b.Length * .55f, .05f, .35f);
            b.Height = b.Eh;
            return MapDelta(b.Pos, b.GR);
        }

        /// <summary>From one map point to another, the nearest way round a wrapping map.</summary>
        float3 MapDelta(float3 from, float3 to)
        {
            var d = to - from;
            if (viewPeriod > 0f) d.x -= viewPeriod * math.round(d.x / viewPeriod);
            return d;
        }

        /// <summary>A point eased toward its target over tau seconds, at most <paramref name="most"/> units a second.</summary>
        float3 Glide(float3 cur, float3 tgt, float dt, float tau, float most)
        {
            float3 d = MapDelta(cur, tgt);
            // further than this is another flame (a body is keyed by its flame, so not expected), not a slide across the ground
            if (math.lengthsq(d) > 2.5f * 2.5f) return tgt;
            d *= 1f - math.exp(-dt / tau);
            float l = math.length(d), cap = most * dt;
            return cur + (l > cap ? d * (cap / l) : d);
        }

        /// <summary>One front body as a strip (root its middle foot in Unity world, wrapped as the body's).</summary>
        void AddStrip(int body, float3 root)
        {
            ref var b = ref bodies[body];
            if (stripCount >= MaxStrips || b.Vis < .005f || !b.StripOn) return;
            // its glided root and ends, from the body's (the wrap the body's)
            float3 rt = root + MapSpace.W(MapDelta(b.Pos, b.GR));
            float3 a = root + MapSpace.W(MapDelta(b.Pos, b.GA)), c = root + MapSpace.W(MapDelta(b.Pos, b.GB));
            float cardH = b.Quick ? b.CardH : b.CardH * (.4f + .6f * b.Vis), fps = b.Fps;   // it rises from the ground as it catches, and sinks as it dies
            float len = math.max(math.length(c.xz - a.xz), .05f);
            float fade = b.Quick ? b.Vis : math.smoothstep(0f, 1f, b.Vis);   // checkpoint 2b: a dying front fades, it does not pop
            // how end-on the strip is seen (how steeply its two halves climb the screen, so a slope counts, and a strip bent into
            // the view, whose tongues smeared into one diagonal streak): the whole strip as it lies fades out as three pieces
            // standing on the line fade in
            float2 vh = math.normalizesafe(stripCam.xz - rt.xz, new float2(0f, 1f));
            float3 e0 = rt - a, e1 = c - rt;
            float ux = math.abs(math.dot(e0, stripUp)) + math.abs(math.dot(e1, stripUp));
            float sl = math.length(new float2(math.dot(e0, stripRight), math.dot(e0, stripUp))) + math.length(new float2(math.dot(e1, stripRight), math.dot(e1, stripUp)));
            float steep = sl > 1e-4f ? ux / sl : 0f;   // the sine of its angle on the screen
            // and a strip bent hard, or folded back, whose one half is squeezed on the screen though the other lies flat
            float r0 = math.dot(e0, stripRight), r1 = math.dot(e1, stripRight);
            float flat = sl > 1e-4f && r0 * r1 > 0f ? math.min(math.abs(r0), math.abs(r1)) * 2f / sl : 0f;   // the cosine of a straight one's angle
            float kt = math.max(math.smoothstep(.42f, .74f, steep), 1f - math.smoothstep(.2f, .45f, flat));
            // (eased: a short strip whose ends turned, or a line turning end-on, crossfaded to its pieces in a frame; a new one starts
            // as it is seen, and one nearly upright on the screen never shows whole, a thin streak)
            b.K = b.K < 0f ? kt : b.K + (kt - b.K) * (1f - math.exp(-stripDt / .15f));
            float k = b.K, whole = (1f - k) * (1f - math.smoothstep(.78f, .93f, steep));
            if (whole > .02f)
            {
                stripKey[stripCount] = b.Key; stripSub[stripCount] = 0; stripFps[stripCount] = fps; stripBody[stripCount] = body; stripDepth[stripCount] = math.dot(rt - stripCam, stripFwd);
                stripGpu[stripCount++] = new StripGpu
                {
                    A = new float4(a, b.Seed), B = new float4(c, b.Heat), M = new float4(rt, cardH),
                    P = new float4(b.Phase, 0f, 0f, fade * whole),
                };
            }
            if (k > .02f)
            {
                // at the middle and ~.62 of the way to each end (on the contour), square to the view, the strip's card height
                // varied by their own seed, each its own window of the bake and its frame a fixed offset from the strip's
                float2 right = new float2(-vh.y, vh.x) * (len * PieceW * .5f);
                for (int q = 0; q < 3 && stripCount < MaxStrips; q++)
                {
                    float3 p = q == 0 ? rt : math.lerp(rt, q == 1 ? a : c, PieceAt);
                    float sd = b.Seed + 13.1f * (q + 1);
                    float3 pa = p, pb = p;
                    pa.xz -= right; pb.xz += right;
                    float ph = b.Phase + math.frac(sd * .6180339f) * 64f;
                    stripKey[stripCount] = b.Key; stripSub[stripCount] = (byte)(q + 1); stripFps[stripCount] = fps; stripBody[stripCount] = body; stripDepth[stripCount] = math.dot(p - stripCam, stripFwd);
                    stripGpu[stripCount++] = new StripGpu
                    {
                        A = new float4(pa, sd), B = new float4(pb, b.Heat), M = new float4(p, cardH * (.75f + .45f * math.frac(sd * 2.7183f))),
                        P = new float4(ph >= 64f ? ph - 64f : ph, 0f, PieceW, fade * k),
                    };
                }
            }
        }

        // the draw order (back to front) and, for the hand-back's check, each strip's last frame
        readonly int[] stripKey = new int[MaxStrips], stripOrder = new int[MaxStrips];
        readonly byte[] stripSub = new byte[MaxStrips];
        readonly float[] stripFps = new float[MaxStrips];
        readonly int[] stripBody = new int[MaxStrips];
        readonly float[] stripDepth = new float[MaxStrips], stripRank = new float[MaxStrips];
        readonly StripGpu[] stripSorted = new StripGpu[MaxStrips];
        float stripDt; bool stripRunning;

        /// <summary>The strips' smoothness counters (set StripStats, read after a run; FireStrips.cs DrawStrips): the largest
        /// error of a frame's phase advance against dt x its frames a second (a share), the smallest advance, the largest step of
        /// an end, of the middle foot, of the card height and of the fade a frame (and whose: key and piece), and the swaps in draw
        /// order between overlapping strips.</summary>
        public static bool StripStats;
        public static int StatStripFrames, StatSwaps, StatEndKey, StatEndSub, StatFadeKey, StatFadeSub;
        public static float StatPhaseErr, StatPhaseMin = 1e9f, StatEndStep, StatRootStep, StatHStep, StatFadeStep;
        public static void ResetStripStats() { StatStripFrames = StatSwaps = StatEndKey = StatEndSub = StatFadeKey = StatFadeSub = StatSplats = 0; StatPhaseErr = StatEndStep = StatRootStep = StatHStep = StatFadeStep = 0f; StatPhaseMin = 1e9f; statTickTicks = statSplatTicks = 0; }
        /// <summary>The CPU the strips' state and the flame splat cost while counting: ms a frame (TickStrip, all bodies) and ms a
        /// window refill (SplatFlames).</summary>
        public static double StatTickMs => StatStripFrames > 0 ? statTickTicks * 1000.0 / System.Diagnostics.Stopwatch.Frequency / StatStripFrames : 0;
        public static double StatSplatMs => StatSplats > 0 ? statSplatTicks * 1000.0 / System.Diagnostics.Stopwatch.Frequency / StatSplats : 0;
        public static int StatSplats;
        static long statTickTicks, statSplatTicks;
        struct StripPrev { public float3 A, B, M; public float H, Ph, W; public int Rank, Frame; }
        readonly System.Collections.Generic.Dictionary<long, StripPrev> stripPrev = new System.Collections.Generic.Dictionary<long, StripPrev>(1024);

        /// <summary>The strips' draw order, back to front, carried over from the last frame: two trade places only once the one drawn
        /// first is nearer the camera by SortMargin. (Premultiplied over: overlapping strips that swapped their order flashed, as
        /// bodies were removed by moving the last into the gap, or as two at about one depth wobbled past each other; a depth held
        /// per strip still swapped two that moved together, one a frame before the other.)</summary>
        void OrderStrips()
        {
            const float SortMargin = .15f;
            for (int i = 0; i < stripCount; i++)
            {
                float r = bodies[stripBody[i]].SortR[stripSub[i]];
                stripRank[i] = r > 0f ? r : MaxStrips + 1 + i;   // a new one last, then in by its depth
                stripOrder[i] = i;
            }
            System.Array.Sort(stripRank, stripOrder, 0, stripCount);
            int moves = 0;
            for (int i = 1; i < stripCount && moves < 40000; i++)
            {
                int s = stripOrder[i], j = i - 1; float d = stripDepth[s];
                while (j >= 0 && stripDepth[stripOrder[j]] < d - SortMargin) { stripOrder[j + 1] = stripOrder[j]; j--; moves++; }
                stripOrder[j + 1] = s;
            }
            if (moves >= 40000)
            {
                // the view turned right round: from scratch
                for (int i = 0; i < stripCount; i++) { stripOrder[i] = i; stripRank[i] = -stripDepth[i]; }
                System.Array.Sort(stripRank, stripOrder, 0, stripCount);
            }
            for (int r = 0; r < stripCount; r++) { int i = stripOrder[r]; bodies[stripBody[i]].SortR[stripSub[i]] = r + 1; }
        }

        void DrawStrips(Bounds bounds, float mix)
        {
            if (stripCount == 0 || mix <= 0f || stripMaterial == null) return;
            if (mix < 1f) for (int i = 0; i < stripCount; i++) stripGpu[i].P.w *= mix;
            OrderStrips();
            for (int i = 0; i < stripCount; i++) stripSorted[i] = stripGpu[stripOrder[i]];
            if (StripStats) CountStripStats();
            stripBuffer.SetData(stripSorted, 0, 0, stripCount);
            stripBlock.SetBuffer(StripsId, stripBuffer);
            stripBlock.SetTexture(StripAtlasId, stripAtlas);
            stripBlock.SetTexture(StripFlowId, stripFlow != null ? stripFlow : (Texture)Texture2D.grayTexture);
            stripBlock.SetFloat(FxTimeId, fxClock);
            stripBlock.SetVector(StripLookId, StripLook);
            Graphics.RenderMeshPrimitives(new RenderParams(stripMaterial) { worldBounds = bounds, matProps = stripBlock, shadowCastingMode = ShadowCastingMode.Off, receiveShadows = false }, stripMesh, 0, stripCount);
        }

        void CountStripStats()
        {
            int frame = ++StatStripFrames;
            if (stripPrev.Count > 16384) stripPrev.Clear();
            StripPrev last = default; bool lastHad = false;
            for (int r = 0; r < stripCount; r++)
            {
                int i = stripOrder[r];
                ref var s = ref stripSorted[r];
                long id = ((long)(uint)stripKey[i] << 2) | stripSub[i];
                bool had = stripPrev.TryGetValue(id, out var pv) && pv.Frame == frame - 1;
                if (had)
                {
                    float es = math.max(math.distance(s.A.xyz, pv.A), math.distance(s.B.xyz, pv.B)), fs = math.abs(s.P.w - pv.W);
                    if (es > StatEndStep) { StatEndStep = es; StatEndKey = stripKey[i]; StatEndSub = stripSub[i]; }
                    if (fs > StatFadeStep) { StatFadeStep = fs; StatFadeKey = stripKey[i]; StatFadeSub = stripSub[i]; }
                    StatRootStep = math.max(StatRootStep, math.distance(s.M.xyz, pv.M));
                    StatHStep = math.max(StatHStep, math.abs(s.M.w - pv.H));
                    float adv = s.P.x - pv.Ph;
                    if (adv < -32f) adv += 64f;
                    float want = stripDt * stripFps[i];
                    if (stripRunning && want > 1e-4f)
                    {
                        StatPhaseErr = math.max(StatPhaseErr, math.abs(adv / want - 1f));
                        StatPhaseMin = math.min(StatPhaseMin, adv);
                    }
                    // two neighbours in this frame's order that were the other way round last frame, where they overlap
                    if (lastHad && last.Rank > pv.Rank && math.distance(s.M.xz, stripSorted[r - 1].M.xz) < .5f * (math.distance(s.A.xz, s.B.xz) + math.distance(stripSorted[r - 1].A.xz, stripSorted[r - 1].B.xz)))
                        StatSwaps++;
                }
                last = pv; lastHad = had;
                stripPrev[id] = new StripPrev { A = s.A.xyz, B = s.B.xyz, M = s.M.xyz, H = s.M.w, Ph = s.P.x, W = s.P.w, Rank = r, Frame = frame };
            }
        }

        void DisposeStrips()
        {
            stripBuffer?.Release(); stripBuffer = null;
            if (stripMaterial != null) Object.Destroy(stripMaterial);
            if (stripMesh != null) Object.Destroy(stripMesh);
            if (frontMap != null) Object.Destroy(frontMap);
        }
    }
}
