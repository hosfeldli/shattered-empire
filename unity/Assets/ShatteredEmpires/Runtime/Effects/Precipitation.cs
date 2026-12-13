using System;
using SE.Runtime.Rendering;
using Unity.Mathematics;
using UnityEngine;
using UnityEngine.Rendering;

namespace SE.Runtime.Effects
{
    /// <summary>
    /// Rain and snow drawn entirely on the GPU (weather pass, 2026-12-12; shader SE/Precipitation): one procedural
    /// draw of drops whose positions come from a hash of the index, the zoom level and the time. The shader thins the
    /// drops by the regional rain at each drop's column (so rain falls only under rain cells and storm curtains) and
    /// turns them into snowflakes where it is cold.
    /// Zoom (weather fix, 2026-12-13; "the rain looks too crazy when zooming, close in it covers the screen"): the old
    /// box scaled continuously with the zoom (every drop slid as the zoom changed) and held the same 19k drops in a
    /// 6-unit box close in, with world-sized streaks that filled the lens. Now the drops live in two nested,
    /// world-anchored zoom levels (tile 3 x 2^L) cross-faded by the fractional level, so the streak count on screen is
    /// about constant and nothing pops; streak length is capped in pixels, drops near the eye fade out, and rain streaks
    /// are gone past zoom ~50 (curtains, storm shade and wet ground carry it at strategic zoom).
    /// Cost: one draw of 6 vertices per drop (no buffers, no uploads), only while precipitation is near the view and
    /// the zoom is below 75. Tiers: the drop count scales with Effects quality; Weather intensity thins it.
    /// </summary>
    public sealed class Precipitation : IDisposable
    {
        /// <summary>Drops per zoom-level slot at Effects quality 1 (two slots are drawn).</summary>
        public const int DropsPerSlot = 7000;
        const float TileWidth = 3f, SlabHeight = .6f;   // per 2^L world units (shader _SE_PrecipLevel)
        /// <summary>Above this zoom distance nothing is drawn (the shader fades rain out by 50, snow by 75).</summary>
        public const float MaxZoom = 75f;
        static readonly int BoxId = Shader.PropertyToID("_SE_PrecipBox"), ParamsId = Shader.PropertyToID("_SE_PrecipParams"),
            LookId = Shader.PropertyToID("_SE_PrecipLook"), LevelId = Shader.PropertyToID("_SE_PrecipLevel");
        readonly Material material;
        readonly MaterialPropertyBlock block = new MaterialPropertyBlock();
        float clock;

        public Precipitation()
        {
            var shader = Resources.Load<Shader>("Shaders/Precipitation");
            if (shader != null) material = new Material(shader) { name = "SE precipitation" };
        }

        /// <summary>The half width of the area the drops can cover at this zoom (map units), for the weather probe.</summary>
        public static float Reach(float camDistance) => Mathf.Clamp(camDistance * 1.3f, 3f, 80f);

        /// <summary>
        /// Draw this frame's precipitation. focusMap: the view focus (map coordinates); groundY: eased ground height at the
        /// focus; amount: the strongest rain or snow near the view (0..1, gates the draw); visual: the player's weather
        /// intensity; dt in game seconds.
        /// </summary>
        public void Draw(float3 focusMap, float groundY, float camDistance, float amount, float visual, float dt)
        {
            clock += Mathf.Max(0f, dt);
            if (clock > 3600f) clock -= 3600f;
            if (material == null || amount < .02f || visual <= .01f || camDistance > MaxZoom) return;
            float quality = Mathf.Clamp(App.GameSettings.EffectsQuality, .25f, 1.25f);
            int perSlot = Mathf.Clamp((int)(DropsPerSlot * quality), 1500, DropsPerSlot * 5 / 4);
            // the zoom level: two nested tiles (2^L and 2^(L+1)), the inner fading out as the zoom reaches the outer one
            float z = Mathf.Log(Mathf.Max(camDistance, .6f), 2f);
            int level = Mathf.FloorToInt(z);
            float blend = z - level;
            float outer = Mathf.Pow(2f, level + 1);
            var centre = MapSpace.W(new float3(focusMap.x, groundY, focusMap.z));
            block.SetVector(BoxId, new Vector4(centre.x, centre.y, centre.z, camDistance));
            block.SetVector(ParamsId, new Vector4(0f, Mathf.Clamp01(visual), clock, perSlot));
            block.SetVector(LookId, new Vector4(.3f, .6f, 1f, 0f));
            block.SetVector(LevelId, new Vector4(level, blend, TileWidth, SlabHeight));
            float half = TileWidth * outer * .5f, height = SlabHeight * outer;
            var rp = new RenderParams(material)
            {
                worldBounds = new Bounds(new Vector3(centre.x, centre.y + height * .3f, centre.z), new Vector3(half * 2f, height * 1.2f + 2f, half * 2f)),
                matProps = block, shadowCastingMode = ShadowCastingMode.Off, receiveShadows = false,
            };
            Graphics.RenderPrimitives(rp, MeshTopology.Triangles, perSlot * 2 * 6, 1);
        }

        public void Dispose() { if (material != null) UnityEngine.Object.Destroy(material); }
    }
}
