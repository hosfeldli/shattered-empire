using UnityEngine;
using UnityEngine.Experimental.Rendering;
using UnityEngine.Rendering;
using UnityEngine.Rendering.RenderGraphModule;
using UnityEngine.Rendering.Universal;

namespace SE.Runtime.Landscape
{
    /// <summary>
    /// Draws SE/Shroud: never-explored ground as a drifting bank of volumetric cloud (see the shader). One
    /// full-screen triangle per frame; the camera depth texture is requested while it is active. The shader's
    /// rays come from here: the world-space ray origin and direction at the four screen corners, so the march
    /// is exact for both the perspective camera and the orthographic action-RTS camera.
    /// </summary>
    public sealed class Shroud : System.IDisposable
    {
        static readonly int ParamsId = Shader.PropertyToID("_SE_ShroudParams");
        static readonly int LitId = Shader.PropertyToID("_SE_ShroudLit");
        static readonly int ShadeId = Shader.PropertyToID("_SE_ShroudShade");
        static readonly int WindId = Shader.PropertyToID("_SE_ShroudWind");
        static readonly int HazeId = Shader.PropertyToID("_SE_HazeColor");
        static readonly int CloudLayerId = Shader.PropertyToID("_SE_CloudLayer");
        static readonly int OnId = Shader.PropertyToID("_SE_ShroudOn");
        static readonly int RayOriginId = Shader.PropertyToID("_SE_ShroudRayO");
        static readonly int RayDirectionId = Shader.PropertyToID("_SE_ShroudRayD");
        static readonly int CameraId = Shader.PropertyToID("_SE_ShroudCam");
        static readonly int ToneId = Shader.PropertyToID("_SE_ShroudTone");
        /// <summary>Brightness of the unexplored cloud bank (1 = the old pale cloud). 2026-11-19: a dark overcast, so
        /// ground you have no sight of reads as dark at a glance.</summary>
        public float BankTone = .4f;
        /// <summary>0.8.1 Halo Wars fog (user: "remove total fog of war, just leave the map greyed out"): the whole map is
        /// known from the start and greyed by SE_ApplyFog outside sight, so the volumetric bank over never-explored ground is
        /// off. The pass (and its half-resolution path) still draws the low cumulus for a low perspective camera. Turning
        /// this back on also needs FogField.BankHeights.</summary>
        public bool UnexploredBank;
        readonly Material material;
        readonly Mesh triangle;
        Vector2 drift;
        Camera target;
        Matrix4x4 rayOrigins, rayDirections;
        public bool Active { get; private set; }
        /// <summary>
        /// World round 3: march the bank at half resolution and composite it with a depth-aware upsample (a render
        /// graph pass enqueued on the camera's URP renderer) below the Ultra preset; Ultra keeps the full-resolution
        /// draw. About a quarter of the march cost; the shroud is the largest full-screen cost on Low to High.
        /// Late-perf lane (2026-12-27): Ultra now runs the same render graph pass at full resolution. The old plain
        /// Graphics.RenderMesh draw (a UniversalForward pass in the transparent queue, no declared depth input) turned the
        /// body cam view almost black on Ultra while the render graph path was correct (bisected with -perf-off
        /// shroudfull). Every preset now shares the explicit pass; the plain draw is only a fallback.
        /// </summary>
        public bool HalfResolution => !SE.Runtime.Effects.Atmosphere.UltraPreset || SE.Runtime.PerfFlags.OffShroudFull;
        ShroudHalfPass halfPass;
        bool halfQueued;

        public Shroud()
        {
            // shipped through Resources, so the player build always contains it
            var shader = Resources.Load<Shader>("Shaders/Shroud");
            if (shader == null) shader = Shader.Find("SE/Shroud");
            if (shader == null) { Debug.LogWarning("Shattered Empires: SE/Shroud shader missing; fog of war draws without the cloud bank"); return; }
            material = new Material(shader) { name = "SE shroud", hideFlags = HideFlags.DontSave };
            triangle = new Mesh { name = "SE shroud triangle", hideFlags = HideFlags.DontSave };
            triangle.SetVertices(new[] { new Vector3(-1, -1, 0), new Vector3(3, -1, 0), new Vector3(-1, 3, 0) });
            triangle.SetTriangles(new[] { 0, 1, 2 }, 0);
            triangle.bounds = new Bounds(Vector3.zero, Vector3.one * 1e6f);
            RenderPipelineManager.beginCameraRendering += BeginCamera;
        }

        /// <summary>Per frame. <paramref name="on"/>: a match is showing (sky clouds); <paramref name="fogOfWar"/>: unexplored ground is shrouded.</summary>
        public void Draw(Camera cam, bool on, bool fogOfWar, bool wrap, Vector2 wind, float dt, float daylight)
        {
            fogOfWar &= UnexploredBank;   // 0.8.1 Halo Wars fog: no cloud bank; SE_ApplyFog greys everything outside sight
            // nothing to draw (and no depth copy to pay for) without fog of war on the orthographic camera, which has no sky clouds
            Active = on && material != null && cam != null && (fogOfWar || !(cam.orthographic || SE.Runtime.Rendering.ViewLod.Telephoto));
            if (!Active) Shader.SetGlobalFloat(OnId, 0);
            if (!Active) return;
            target = cam;
            drift += wind * dt * .25f;
            var haze = Shader.GetGlobalColor(HazeId);
            if (haze.maxColorComponent < .05f) haze = new Color(.70f, .74f, .78f);
            float day = Mathf.Clamp01(daylight);
            var lit = Color.Lerp(haze, Color.white, .7f) * Mathf.Lerp(.4f, 1.12f, day);
            var shade = Color.Lerp(haze, new Color(.36f, .40f, .47f), .5f) * Mathf.Lerp(.3f, .85f, day);
            Shader.SetGlobalVector(ParamsId, new Vector4(wrap ? 1 : 0, -.4f, 6.5f, fogOfWar ? 2.4f : 0f));
            // low cumulus 325-525 m up, seen toward the horizon from a low perspective camera only; never from
            // the orthographic action camera, which looks down on the battlefield
            // (the telephoto match camera also looks down from above that layer: no cumulus for it either)
            Shader.SetGlobalVector(CloudLayerId, new Vector4(13f, 21f, cam.orthographic || SE.Runtime.Rendering.ViewLod.Telephoto ? 0f : 1f, 0));
            Shader.SetGlobalColor(LitId, lit);
            Shader.SetGlobalFloat(OnId, fogOfWar ? 1 : 0);
            Shader.SetGlobalColor(ShadeId, shade);
            Shader.SetGlobalFloat(ToneId, BankTone);
            Shader.SetGlobalVector(WindId, new Vector4(drift.x, Time.time, drift.y, 0));
            SetRays(cam);
            // half resolution: the pass is enqueued in BeginCamera; the plain draw is the fallback when that fails
            halfQueued = material.passCount >= 3 && cam.GetUniversalAdditionalCameraData()?.scriptableRenderer != null;
            if (halfQueued) return;
            Graphics.RenderMesh(new RenderParams(material) { camera = cam, shadowCastingMode = ShadowCastingMode.Off, receiveShadows = false,
                worldBounds = new Bounds(cam.transform.position, Vector3.one * 1e5f) }, triangle, 0, Matrix4x4.identity);
        }

        // Re-derive the rays just before the camera renders, in case it moved after Draw (late camera updates).
        void BeginCamera(ScriptableRenderContext context, Camera cam)
        {
            if (!Active || cam != target || material == null) return;
            SetRays(cam);
            if (!halfQueued) return;
            halfPass ??= new ShroudHalfPass(material, triangle);
            halfPass.Full = !HalfResolution;
            cam.GetUniversalAdditionalCameraData().scriptableRenderer.EnqueuePass(halfPass);
        }

        /// <summary>
        /// The half-resolution shroud (world round 3): pass 1 of SE/Shroud marches into a half-size colour target and an
        /// eye-depth target, then pass 2 composites it over the camera colour with a bilateral upsample against the
        /// full-resolution depth, so the bank edge stays sharp on hills, buildings and units. It runs before transparents,
        /// as the full-resolution draw did (queue Transparent-40), after URP has copied the depth.
        /// </summary>
        sealed class ShroudHalfPass : ScriptableRenderPass
        {
            static readonly int HalfId = Shader.PropertyToID("_SE_ShroudHalf");
            static readonly int HalfDepthId = Shader.PropertyToID("_SE_ShroudHalfDepth");
            static readonly int TargetId = Shader.PropertyToID("_SE_ShroudTarget");
            readonly Material material;
            readonly Mesh triangle;
            /// <summary>Ultra: march at full resolution (the composite then reads one texel per pixel).</summary>
            public bool Full;
            class PassData { public Material Material; public Mesh Triangle; public int Pass; }

            public ShroudHalfPass(Material material, Mesh triangle)
            {
                this.material = material; this.triangle = triangle;
                renderPassEvent = RenderPassEvent.BeforeRenderingTransparents;
                ConfigureInput(ScriptableRenderPassInput.Depth);
            }

            public override void RecordRenderGraph(RenderGraph renderGraph, ContextContainer frameData)
            {
                var resources = frameData.Get<UniversalResourceData>();
                var camera = frameData.Get<UniversalCameraData>();
                if (!resources.cameraDepthTexture.IsValid() || !resources.activeColorTexture.IsValid()) return;
                var full = camera.cameraTargetDescriptor;
                int w = Full ? Mathf.Max(1, full.width) : Mathf.Max(1, (full.width + 1) / 2), h = Full ? Mathf.Max(1, full.height) : Mathf.Max(1, (full.height + 1) / 2);
                material.SetVector(TargetId, new Vector4(1f / w, 1f / h, w, h));
                var color = renderGraph.CreateTexture(new TextureDesc(w, h)
                    { colorFormat = GraphicsFormat.R16G16B16A16_SFloat, filterMode = FilterMode.Point, clearBuffer = false, name = "SE shroud half" });
                var depth = renderGraph.CreateTexture(new TextureDesc(w, h)
                    { colorFormat = GraphicsFormat.R32_SFloat, filterMode = FilterMode.Point, clearBuffer = false, name = "SE shroud half depth" });
                using (var builder = renderGraph.AddRasterRenderPass<PassData>("SE shroud (half resolution)", out var data))
                {
                    data.Material = material; data.Triangle = triangle; data.Pass = 1;
                    builder.SetRenderAttachment(color, 0, AccessFlags.Write);
                    builder.SetRenderAttachment(depth, 1, AccessFlags.Write);
                    builder.UseTexture(resources.cameraDepthTexture, AccessFlags.Read);
                    builder.SetGlobalTextureAfterPass(color, HalfId);
                    builder.SetGlobalTextureAfterPass(depth, HalfDepthId);
                    builder.SetRenderFunc((PassData d, RasterGraphContext ctx) => ctx.cmd.DrawMesh(d.Triangle, Matrix4x4.identity, d.Material, 0, d.Pass));
                }
                using (var builder = renderGraph.AddRasterRenderPass<PassData>("SE shroud composite", out var data))
                {
                    data.Material = material; data.Triangle = triangle; data.Pass = 2;
                    builder.SetRenderAttachment(resources.activeColorTexture, 0, AccessFlags.ReadWrite);
                    builder.UseTexture(color, AccessFlags.Read);
                    builder.UseTexture(depth, AccessFlags.Read);
                    builder.UseTexture(resources.cameraDepthTexture, AccessFlags.Read);
                    builder.SetRenderFunc((PassData d, RasterGraphContext ctx) => ctx.cmd.DrawMesh(d.Triangle, Matrix4x4.identity, d.Material, 0, d.Pass));
                }
            }
        }

        /// <summary>
        /// Corner rays (bottom-left, bottom-right, top-left, top-right): origin on the camera plane, direction
        /// scaled to a unit step along the view axis, so scene point = origin + direction * linear eye depth.
        /// </summary>
        void SetRays(Camera cam)
        {
            float near = cam.nearClipPlane, far = Mathf.Max(cam.farClipPlane, near + 1e-3f);
            for (int k = 0; k < 4; k++)
            {
                float u = k & 1, v = k >> 1;
                var p0 = cam.ViewportToWorldPoint(new Vector3(u, v, near));
                var p1 = cam.ViewportToWorldPoint(new Vector3(u, v, far));
                var d = (p1 - p0) / (far - near);
                var o = p0 - d * near;
                rayOrigins.SetRow(k, new Vector4(o.x, o.y, o.z, 0));
                rayDirections.SetRow(k, new Vector4(d.x, d.y, d.z, 0));
            }
            material.SetMatrix(RayOriginId, rayOrigins);
            material.SetMatrix(RayDirectionId, rayDirections);
            material.SetVector(CameraId, new Vector4(cam.orthographic ? 1 : 0, near, far, 0));
        }

        public void Dispose()
        {
            RenderPipelineManager.beginCameraRendering -= BeginCamera;
            if (material != null) Object.Destroy(material);
            if (triangle != null) Object.Destroy(triangle);
        }
    }
}
