using SE.Runtime.Rendering;
using Unity.Mathematics;
using UnityEngine;

namespace SE.Runtime.Effects
{
    /// <summary>
    /// Vehicle tracks and wheel ruts (world pass 2026-12-12): moving ground vehicles near the view press a strip of
    /// tread marks into the ground behind them, darker and deeper-looking on wet ground, that hold for a minute and
    /// fade over another. Derived on the client from unit motion (GameBootstrap's vehicle loop, every 0.15 s, at most
    /// 24 vehicles); one instanced decal batch with a procedural tread texture through SE/GroundDecal.
    /// Cost: a ring of <see cref="MaxTracks"/> quads, one draw.
    /// </summary>
    public sealed partial class EffectsRenderer
    {
        const int MaxTracks = 3000;   // R52: tracks last 8x longer
        const float TrackHold = 60f * RecoveryScale, TrackFade = 60f * RecoveryScale;
        FadingMarks tracks;
        Material trackMaterial;
        Texture2D trackTexture;
        bool tracksTried;

        void EnsureTracks()
        {
            if (tracksTried) return;
            tracksTried = true;
            var shader = Resources.Load<Shader>("Shaders/GroundDecal");
            if (shader == null || craterQuad == null) return;
            trackTexture = TreadTexture();
            trackMaterial = new Material(shader) { name = "SE track decals", enableInstancing = true };
            trackMaterial.SetTexture("_MainTex", trackTexture);
            tracks = new FadingMarks(FadingMarks.NewBatch(craterQuad, trackMaterial, MaxTracks, false), MaxTracks, TrackHold, TrackFade, sink: false);
        }

        /// <summary>Two dark tread bands along v (the quad's length), soft at the ends so segments overlap seamlessly.</summary>
        static Texture2D TreadTexture()
        {
            const int W = 32, H = 64;
            var t = new Texture2D(W, H, TextureFormat.RGBA32, true) { name = "SE tread", wrapMode = TextureWrapMode.Clamp, filterMode = FilterMode.Bilinear, anisoLevel = 4 };
            var px = new Color32[W * H];
            for (int y = 0; y < H; y++)
                for (int x = 0; x < W; x++)
                {
                    float u = (x + .5f) / W, v = (y + .5f) / H;
                    float band = math.max(1f - math.saturate(math.abs(u - .22f) / .13f), 1f - math.saturate(math.abs(u - .78f) / .13f));
                    band = math.smoothstep(0f, .45f, band);
                    float cleat = .75f + .25f * math.step(.5f, math.frac(v * 10f));   // track links
                    float ends = math.smoothstep(0f, .18f, v) * math.smoothstep(0f, .18f, 1f - v);
                    float a = band * cleat * ends;
                    byte g = (byte)(255 * (.55f + .1f * cleat));
                    px[y * W + x] = new Color32(g, g, g, (byte)(255 * a));
                }
            t.SetPixels32(px);
            t.Apply(true, true);
            return t;
        }

        /// <summary>
        /// A stretch of track behind a moving vehicle at a map point, heading along its velocity (map units per second);
        /// width: the vehicle's track gauge (map units), wet: ground wetness 0..1 (deeper, darker ruts).
        /// </summary>
        public void TrackMark(float3 point, float3 velocity, float width, float wet)
        {
            float speed = math.length(new float2(velocity.x, velocity.z));
            if (speed < .03f) return;
            EnsureTracks();
            if (tracks == null) return;
            // segment length covers the distance travelled between calls (0.15 s) with a little overlap
            float length = math.max(.05f, speed * .15f * 1.25f);
            var dir = new float3(velocity.x, 0, velocity.z) / speed;
            var mid = point - dir * (length * .5f + width * .4f);
            float y = GroundAt != null ? GroundAt(mid.x, mid.z) : point.y;
            float yaw = math.atan2(dir.x, dir.z);
            float shade = math.lerp(.34f, .22f, math.saturate(wet));
            var d = InstanceData.TRS(MapSpace.W(new float3(mid.x, y, mid.z)) + new float3(0, .005f, 0), MapSpace.Yaw(yaw),
                new float3(width, 1, length), new float4(shade, shade * .92f, shade * .82f, math.lerp(.45f, .7f, math.saturate(wet))));
            tracks.Add(d, markClock);
            // battle-damage mask: heavy traffic wears a lane of churned ground that outlasts the tread marks
            StampDamage(mid, width * 1.1f, .05f + .05f * math.saturate(wet), 0);
        }

        void RefreshTracks(float now) { tracks?.Refresh(now); }
        void DrawTracks(WrapImages images) { tracks?.Draw(images); }
        void ClearTracks() { tracks?.Clear(); }
        void DisposeTracks()
        {
            tracks?.Dispose();
            if (trackMaterial != null) Object.Destroy(trackMaterial);
            if (trackTexture != null) Object.Destroy(trackTexture);
        }
    }
}
