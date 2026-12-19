using UnityEngine;
using UnityEngine.Rendering;

namespace SE.Runtime.Effects
{
    /// <summary>
    /// Sun shafts (world round 3, 2026-12-12; Ultra only): light scattered in the low haze, marched along each pixel ray
    /// through the sun's shadow map and the drifting cloud shadows, so beams of light fall through gaps in the clouds and
    /// between ridges, buildings and smoke-free air, with shadowed lanes behind them. One additive full-screen triangle
    /// (12 shadow taps per pixel) drawn before the transparents; it needs the camera depth copy (present at Ultra, which
    /// runs SSAO). The looking-down action camera sees almost none (the effect follows the view's horizontality), so the
    /// pass is skipped there; it shows in the low battlefield view and the cinematic cameras.
    /// </summary>
    public sealed class SunShafts : System.IDisposable
    {
        static readonly int RayOriginId = Shader.PropertyToID("_SE_ShaftRayO");
        static readonly int RayDirectionId = Shader.PropertyToID("_SE_ShaftRayD");
        static readonly int CameraId = Shader.PropertyToID("_SE_ShaftCam");
        static readonly int ParamsId = Shader.PropertyToID("_SE_ShaftParams");
        readonly Material material;
        readonly Mesh triangle;
        Camera target;
        Matrix4x4 rayOrigins, rayDirections;
        bool active;

        public SunShafts()
        {
            var shader = Resources.Load<Shader>("Shaders/SunShafts");
            if (shader == null) return;
            material = new Material(shader) { name = "SE sun shafts", hideFlags = HideFlags.DontSave };
            triangle = new Mesh { name = "SE sun shafts triangle", hideFlags = HideFlags.DontSave };
            triangle.SetVertices(new[] { new Vector3(-1, -1, 0), new Vector3(3, -1, 0), new Vector3(-1, 3, 0) });
            triangle.SetTriangles(new[] { 0, 1, 2 }, 0);
            triangle.bounds = new Bounds(Vector3.zero, Vector3.one * 1e6f);
            RenderPipelineManager.beginCameraRendering += BeginCamera;
        }

        /// <param name="enabled">Ultra preset, depth copy available, a match showing</param>
        /// <param name="strength">0..1: the sun's share of the light (clear to broken sky), scaled by the haze</param>
        /// <param name="hazeHeight">the scattering haze's scale height (R2: the biome's air, tall dusty desert haze to low cold boreal air)</param>
        public void Draw(Camera cam, bool enabled, float strength, float sunElevation, float camDistance, float hazeHeight = 2.2f)
        {
            // horizontal views only: a camera pitched steeply down has almost no air in front of it
            active = enabled && material != null && cam != null && strength > .01f && sunElevation > 2f && cam.transform.forward.y > -.72f;
            if (!active) return;
            target = cam;
            // reach: the beams fill the near air, a few dozen units at the battlefield view
            material.SetVector(ParamsId, new Vector4(strength, Mathf.Clamp(camDistance * 9f, 18f, 90f), hazeHeight, 0));
            SetRays(cam);
            Graphics.RenderMesh(new RenderParams(material) { camera = cam, shadowCastingMode = ShadowCastingMode.Off, receiveShadows = false,
                worldBounds = new Bounds(cam.transform.position, Vector3.one * 1e5f) }, triangle, 0, Matrix4x4.identity);
        }

        void BeginCamera(ScriptableRenderContext context, Camera cam)
        {
            if (active && cam == target && material != null) SetRays(cam);
        }

        /// <summary>Corner rays as in Shroud.cs: origin on the camera plane, direction with a unit forward component.</summary>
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
