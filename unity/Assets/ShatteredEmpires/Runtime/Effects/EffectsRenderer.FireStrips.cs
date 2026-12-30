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
    /// -perf-off firestrip: the volume fronts at every zoom. (Checkpoint 2b: the strips are the front markers riding the fire's
    /// arrival field, EffectsRenderer.FireFront.cs; the ground reads the field's window, not a line map.)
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
            if (b.Ends)
            {
                // checkpoint 2b: a front marker's strip, its two ends laid on the field's contour (it bends with the line);
                // its image the root's (the body's wrap shift)
                float3 sh = root - MapSpace.W(b.Pos);
                a = MapSpace.W(b.EndA) + sh; c = MapSpace.W(b.EndB) + sh;
                float2 m2 = (a.xz + c.xz) * .5f;
                float2 tw = c.xz - a.xz;
                float lw = math.length(tw);
                half = math.max(lw * .5f * StripTune.y, .05f);
                if (lw > 1e-4f) { a.xz = m2 - tw / lw * half; c.xz = m2 + tw / lw * half; }
            }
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
                P = new float4(fps, math.frac(b.Seed * .6180339f) * 64f, 0f, math.smoothstep(.02f, .3f, b.Heat)),   // checkpoint 2b: a dying front fades, it does not pop
            };
        }

        void DrawStrips(Bounds bounds, float mix)
        {
            if (stripCount == 0 || mix <= 0f || stripMaterial == null) return;
            if (mix < 1f) for (int i = 0; i < stripCount; i++) stripGpu[i].P.w *= mix;
            stripBuffer.SetData(stripGpu, 0, 0, stripCount);
            stripBlock.SetBuffer(StripsId, stripBuffer);
            stripBlock.SetTexture(StripAtlasId, stripAtlas);
            stripBlock.SetTexture(StripFlowId, stripFlow != null ? stripFlow : (Texture)Texture2D.grayTexture);
            stripBlock.SetFloat(FxTimeId, fxClock);
            stripBlock.SetVector(StripLookId, StripLook);
            Graphics.RenderMeshPrimitives(new RenderParams(stripMaterial) { worldBounds = bounds, matProps = stripBlock, shadowCastingMode = ShadowCastingMode.Off, receiveShadows = false }, stripMesh, 0, stripCount);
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
