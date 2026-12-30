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
    ///   * it turns about its own line to face the camera (the bake is a side view at ~45 degrees down, as the combat camera);
    ///     seen end-on it turns toward the camera and shortens, so a line running away from the view piles up as a real one;
    ///   * colour from a ramp in the shader (FireStrip.shader): day, night and the zone grade stay the game's.
    /// The ground under it: the FRONT LINE MAP (<see cref="FrontMapRes"/>², RGHalf, a window round the view, 15 Hz): r a glowing
    /// line along every front segment's foot (about half a flame's height wide), g the char just behind it (the burning side), so
    /// Terrain.shader paints a continuous glowing edge with black right behind it; the fire light map lights the grass and trunks
    /// in front (SplatBodies). The volume fronts fade out as the strips fade in (zoom 5.5-7.5; _SE_FrontStripMix).
    /// -perf-off firestrip: the volume fronts at every zoom and no front line map.
    /// </summary>
    public sealed partial class EffectsRenderer
    {
        const int MaxStrips = 1536, FrontMapRes = 256;
        // the bake (build_fire_strip.py): the frame is 5.1 m wide over a 4.5 m burner, its foot .14 m above the frame's bottom
        // on the 1.91 m screen-up axis, flames ~1.5 m
        const float StripFrameOverFuel = 5.1f / 4.5f, StripFootV = .14f / 1.91f, StripAspect = 288f / 768f, StripFlameM = 1.5f, StripFrameM = 5.1f;

        [StructLayout(LayoutKind.Sequential)]
        struct StripGpu
        {
            public float4 A;   // xyz the card's left foot (Unity world), w seed
            public float4 B;   // xyz its right foot, w heat
            public float4 M;   // xyz its middle foot, w the card's height (world, along its face)
            public float4 P;   // x frames a second, y frame offset, z variant, w fade
        }

        /// <summary>Look-dev knobs (live through script eval): x the ramp's heat scale, y the core's emission, z the flame's
        /// opacity, w the smoke's (FireStrip.shader _SE_StripLook).</summary>
        public static Vector4 StripLook = new Vector4(1f, 1.6f, .55f, .75f);
        /// <summary>x flame height, y strip length, z ground line width, w ground line strength (multipliers).</summary>
        public static Vector4 StripTune = new Vector4(1f, 1f, 1f, 1f);
        static readonly int StripLookId = Shader.PropertyToID("_SE_StripLook");
        readonly StripGpu[] stripGpu = new StripGpu[MaxStrips];
        int stripCount;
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
            UpdateFrontMap();
            if (PerfFlags.OffFireStrip || !SheetsOn || !StripsReady()) { Shader.SetGlobalFloat(FrontStripMixId, 0f); return 0f; }
            float mix = 1f - math.smoothstep(5.5f, 7.5f, ViewDistance);
            if (mix < .002f) mix = 0f; else if (mix > .998f) mix = 1f;
            Shader.SetGlobalFloat(FrontStripMixId, mix);
            return mix;
        }

        /// <summary>One front body as a strip (root its middle foot in Unity world, wrapped as the body's).</summary>
        void AddStrip(in FireBody b, float3 root)
        {
            if (stripCount >= MaxStrips || b.Heat < .02f) return;
            var ax = MapSpace.W(new float3(b.Axis.x, 0, b.Axis.y));
            float half = StripHalf(b.Length) * StripTune.y;
            float3 a = root - ax * half, c = root + ax * half;
            a.y = MapSpace.W(new float3(0, b.GyA, 0)).y; c.y = MapSpace.W(new float3(0, b.GyB, 0)).y;
            // the strip's flames as tall as the body's, within what the bake stands: the card scales uniformly with its length and
            // stretches up at most a third
            float len = half * 2f, natural = len * StripFlameM / StripFrameM;   // the bake's flame height on a card this long
            float want = b.Height * (.45f + .55f * b.Heat);
            float stretch = math.clamp(want / math.max(natural, .01f), .35f, 1.35f) * StripTune.x;
            float cardH = len * StripAspect * stretch;
            // real tempo: a flame h metres tall (a game unit is 12 m) puffs ~1.5 / sqrt(h) Hz; the sim ran at 24 fps with ~1.5 m
            // flames, so it plays at 24 sqrt(1.5 / h)
            float hm = math.max(natural * stretch * 12f, .3f);
            float fps = 24f * math.sqrt(StripFlameM / hm);
            stripGpu[stripCount++] = new StripGpu
            {
                A = new float4(a, b.Seed), B = new float4(c, b.Heat), M = new float4(root, cardH),
                P = new float4(fps, math.frac(b.Seed * .6180339f) * 64f, 0f, 1f),
            };
        }

        void DrawStrips(Bounds bounds, float mix)
        {
            if (stripCount == 0 || mix <= 0f || stripMaterial == null) return;
            if (mix < 1f) for (int i = 0; i < stripCount; i++) stripGpu[i].P.w = mix;
            stripBuffer.SetData(stripGpu, 0, 0, stripCount);
            stripBlock.SetBuffer(StripsId, stripBuffer);
            stripBlock.SetTexture(StripAtlasId, stripAtlas);
            stripBlock.SetTexture(StripFlowId, stripFlow != null ? stripFlow : (Texture)Texture2D.grayTexture);
            stripBlock.SetFloat(FxTimeId, fxClock);
            stripBlock.SetVector(StripLookId, StripLook);
            Graphics.RenderMeshPrimitives(new RenderParams(stripMaterial) { worldBounds = bounds, matProps = stripBlock, shadowCastingMode = ShadowCastingMode.Off, receiveShadows = false }, stripMesh, 0, stripCount);
        }

        // ---- the front line map (Terrain.shader paints the glowing edge from it) ----
        Texture2D frontMap;
        float[] frontR, frontG;
        ushort[] frontPx;
        float frontMapAt = -1f;
        bool frontMapLive;

        void UpdateFrontMap()
        {
            bool want = !PerfFlags.OffFireStrip && SheetsOn && ViewDistance < 14f && bodyCount > 0;
            if (!want)
            {
                if (frontMapLive) { frontMapLive = false; Shader.SetGlobalVector(FrontRectId, Vector4.zero); }
                return;
            }
            if (frontMapLive && fxClock - frontMapAt < 1f / 15f && fxClock >= frontMapAt) return;
            frontMapAt = fxClock;
            if (frontMap == null)
            {
                frontMap = new Texture2D(FrontMapRes, FrontMapRes, TextureFormat.RGHalf, false, true) { name = "SE front line map", wrapMode = TextureWrapMode.Clamp, filterMode = FilterMode.Point };
                frontR = new float[FrontMapRes * FrontMapRes]; frontG = new float[FrontMapRes * FrontMapRes];
                frontPx = new ushort[FrontMapRes * FrontMapRes * 2];
                Shader.SetGlobalTexture(FrontTexId, frontMap);
            }
            float size = math.clamp(ViewDistance * 2.2f + 6f, 12f, 40f), texel = size / FrontMapRes;
            float minX = math.floor((ViewFocus.x - size * .5f) / texel) * texel, minZ = math.floor((-ViewFocus.z - size * .5f) / texel) * texel;   // world z = -map z
            System.Array.Clear(frontR, 0, frontR.Length); System.Array.Clear(frontG, 0, frontG.Length);
            int any = 0;
            for (int i = 0; i < bodyCount; i++)
            {
                var b = bodies[i];
                if (b.Kind != BodyFront || b.Heat < .03f) continue;
                float half = StripHalf(b.Length) / StripFrameOverFuel;   // the burning fuel's length, not the card's margin
                var out2 = new float2(b.Axis.y, -b.Axis.x);   // toward the ground still to burn (Axis = (-dir.y, dir.x))
                // the glowing line: about half a flame's height wide, brightest where the flames stand tallest
                float w = math.clamp(b.Height * .12f, .03f, .07f) * StripTune.z;
                SplatLine(frontR, b.Pos.xz, b.Axis, half, w, math.saturate(b.Heat * (.45f + .8f * b.Height) * StripTune.w), minX, minZ, texel);
                // the char right behind it (the burning side)
                SplatLine(frontG, b.Pos.xz - out2 * (w + .07f), b.Axis, half, .12f, 1f, minX, minZ, texel);
                any++;
            }
            for (int k = 0; k < frontR.Length; k++)
            {
                frontPx[k * 2] = Mathf.FloatToHalf(math.min(frontR[k], 2f));
                frontPx[k * 2 + 1] = Mathf.FloatToHalf(math.min(frontG[k], 1f));
            }
            frontMap.SetPixelData(frontPx, 0);
            frontMap.Apply(false, false);
            frontMapLive = any > 0;
            Shader.SetGlobalVector(FrontRectId, frontMapLive ? new Vector4(minX, minZ, 1f / texel, 1f) : Vector4.zero);
        }

        /// <summary>A capsule along a front segment into one of the front map's channels (max, so overlaps stay one line).</summary>
        void SplatLine(float[] ch, float2 mapMid, float2 axis, float half, float width, float value, float minX, float minZ, float texel)
        {
            float x = mapMid.x, dxw = x - ViewFocus.x;
            if (viewPeriod > 0f) x -= viewPeriod * math.round(dxw / viewPeriod);
            // in the map's world-z-flipped window: z is -map z, so the axis's z flips too
            float2 c = new float2(x, -mapMid.y), ax = new float2(axis.x, -axis.y);
            float reach = half + width;
            int x0 = (int)math.floor((c.x - reach - minX) / texel), x1 = (int)math.floor((c.x + reach - minX) / texel);
            int z0 = (int)math.floor((c.y - reach - minZ) / texel), z1 = (int)math.floor((c.y + reach - minZ) / texel);
            if (x1 < 0 || z1 < 0 || x0 >= FrontMapRes || z0 >= FrontMapRes) return;
            x0 = math.max(x0, 0); z0 = math.max(z0, 0); x1 = math.min(x1, FrontMapRes - 1); z1 = math.min(z1, FrontMapRes - 1);
            float inv = 1f / (width * width);
            for (int j = z0; j <= z1; j++)
            {
                float pz = minZ + (j + .5f) * texel - c.y;
                int row = j * FrontMapRes;
                for (int i = x0; i <= x1; i++)
                {
                    float px = minX + (i + .5f) * texel - c.x;
                    float along = px * ax.x + pz * ax.y;
                    float across = -px * ax.y + pz * ax.x;
                    float over = math.max(math.abs(along) - half, 0f);
                    float d2 = (across * across + over * over) * inv;
                    if (d2 >= 1f) continue;
                    float f = 1f - d2; f *= f;
                    float v = value * f;
                    if (v > ch[row + i]) ch[row + i] = v;
                }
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
