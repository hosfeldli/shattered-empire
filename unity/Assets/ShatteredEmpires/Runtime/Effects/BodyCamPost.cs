using SE.Runtime.CameraControl;
using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.Rendering.RenderGraphModule;
using UnityEngine.Rendering.RenderGraphModule.Util;
using UnityEngine.Rendering.Universal;

namespace SE.Runtime.Effects
{
    /// <summary>
    /// Body cam footage (2026-12-23): while a unit's point of view is shown (<see cref="BodyCam"/>), one full-screen pass
    /// after URP's post-processing turns the frame into helmet-camera footage (SE/BodyCam): a wide action-camera lens with
    /// barrel distortion and light colour fringing toward the corners, the camera's sharpening and a compressed stream's
    /// chroma and macroblocks, a punchy, slightly warm grade with a lifted black floor (bodycam2), fine grain, lens
    /// shading, glare when the lens faces the sun, and the shocks the
    /// controller drives (blast blur and whiteout, the static and tearing of a feed taking over or dying, the black of a
    /// lost signal). Exposure follows the controller's slow auto-exposure. Nothing runs while no view is shown.
    /// PerfFlags.OffBodycamFx (-perf-off bodycamfx) shows the view without the footage look.
    /// </summary>
    public sealed class BodyCamPost : System.IDisposable
    {
        static readonly int ShockId = Shader.PropertyToID("_SE_BodyCam"), FeedId = Shader.PropertyToID("_SE_BodyCam2"), SunId = Shader.PropertyToID("_SE_BodyCam3"), SightId = Shader.PropertyToID("_SE_BodyCam4"), LensId = Shader.PropertyToID("_SE_BodyCam5");
        readonly BodyCam view;
        readonly Material material;
        readonly FootagePass pass;
        Camera target;
        bool on;

        public BodyCamPost(BodyCam view)
        {
            this.view = view;
            var shader = Resources.Load<Shader>("Shaders/BodyCam");
            if (shader == null) shader = Shader.Find("SE/BodyCam");
            if (shader == null) { Debug.LogWarning("Shattered Empires: SE/BodyCam shader missing; the body cam shows without its footage look"); return; }
            material = new Material(shader) { name = "SE body cam", hideFlags = HideFlags.DontSave };
            pass = new FootagePass(material);
            RenderPipelineManager.beginCameraRendering += BeginCamera;
        }

        /// <summary>Per frame, after the controller placed the camera.</summary>
        public void Update(Camera cam)
        {
            target = cam;
            on = material != null && view != null && view.Active && !PerfFlags.OffBodycamFx;
            if (!on) return;
            material.SetVector(ShockId, new Vector4(view.Static, view.Black, view.Blur, view.Whiteout));
            material.SetVector(FeedId, new Vector4(view.Glitch, Time.time % 600f, Mathf.Max(.2f, view.Exposure), view.Shake));
            material.SetVector(SunId, new Vector4(view.SunView.x, view.SunView.y, view.Glare, view.SceneGain));
            material.SetVector(SightId, new Vector4(view.SightView, view.SightJolt, view.SightSlew, 0f));   // trailer pass 3: the tank gunner's sight
            // trailer pass 4 (user: "a subtle depth of field, motion blur on fast turns, lens dirt that catches explosions, fine
            // film grain"; players can turn it off: Settings > Camera > Body cam lens): -perf-off lensfx
            bool lens = !PerfFlags.OffLensFx && SE.Runtime.App.GameSettings.BodyCamLens;
            material.SetVector(LensId, new Vector4(lens ? 1f : 0f, SE.Runtime.App.GameSettings.ReducedMotion ? 0f : view.TurnBlur, .8f, .9f));
        }

        void BeginCamera(ScriptableRenderContext context, Camera cam)
        {
            if (!on || cam != target) return;
            cam.GetUniversalAdditionalCameraData()?.scriptableRenderer?.EnqueuePass(pass);
        }

        public void Dispose()
        {
            RenderPipelineManager.beginCameraRendering -= BeginCamera;
            if (material != null) Object.Destroy(material);
        }

        /// <summary>The camera colour through SE/BodyCam into a copy that becomes the camera colour.</summary>
        sealed class FootagePass : ScriptableRenderPass
        {
            readonly Material material;

            public FootagePass(Material material)
            {
                this.material = material;
                renderPassEvent = RenderPassEvent.AfterRenderingPostProcessing;
                requiresIntermediateTexture = true;
            }

            public override void RecordRenderGraph(RenderGraph renderGraph, ContextContainer frameData)
            {
                var resources = frameData.Get<UniversalResourceData>();
                if (resources.isActiveTargetBackBuffer) return;
                var source = resources.activeColorTexture;
                if (!source.IsValid()) return;
                var desc = renderGraph.GetTextureDesc(source);
                desc.name = "SE body cam"; desc.clearBuffer = false;
                var destination = renderGraph.CreateTexture(desc);
                renderGraph.AddBlitPass(new RenderGraphUtils.BlitMaterialParameters(source, destination, material, 0), "SE body cam footage");
                resources.cameraColor = destination;
            }
        }
    }
}
