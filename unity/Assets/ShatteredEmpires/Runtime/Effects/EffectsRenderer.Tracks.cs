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
                    float cleat = .85f + .15f * math.smoothstep(.35f, .65f, math.abs(math.frac(v * 10f) * 2f - 1f));   // track links
                    float ends = math.smoothstep(0f, .12f, v) * math.smoothstep(0f, .12f, 1f - v);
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
        /// <summary>trailer pass 3: the snow cover under the view 0..1 (Atmosphere.SnowCover, set per frame).</summary>
        public float GroundSnow;

        // trailer pass 3: each vehicle's marks chain from where its last mark ended (keyed by unit id), so the tread is one
        // continuous ribbon whatever the call cadence (a fixed-step capture or a slow frame used to leave a ladder of gaps)
        readonly System.Collections.Generic.Dictionary<int, float3> lastTrack = new System.Collections.Generic.Dictionary<int, float3>();
        float lastTrackPrune;

        public void TrackMark(float3 point, float3 velocity, float width, float wet) => TrackMark(-1, point, velocity, width, wet);

        public void TrackMark(int id, float3 point, float3 velocity, float width, float wet)
        {
            float speed = math.length(new float2(velocity.x, velocity.z));
            if (speed < .03f) { if (id >= 0) lastTrack.Remove(id); return; }
            EnsureTracks();
            if (tracks == null) return;
            var dir = new float3(velocity.x, 0, velocity.z) / speed;
            var rear = point - dir * (width * .4f);   // the marks start under the back of the hull
            float length; float3 mid;
            if (id >= 0 && lastTrack.TryGetValue(id, out var from) && math.lengthsq(rear.xz - from.xz) < .36f && math.lengthsq(rear.xz - from.xz) > 1e-6f)
            {
                var step = new float3(rear.x - from.x, 0, rear.z - from.z);
                float run = math.length(step);
                if (run < width * .35f) return;   // too short to draw yet: keep the chain anchored where it is
                dir = step / run;
                length = run + width * .5f;       // overlap the previous segment's soft end
                mid = (from + rear) * .5f;
            }
            else
            {
                length = math.max(.05f, speed * .15f * 1.25f);
                mid = rear - dir * (length * .5f);
            }
            if (id >= 0)
            {
                lastTrack[id] = rear;
                if (markClock - lastTrackPrune > 30f) { lastTrackPrune = markClock; if (lastTrack.Count > 512) lastTrack.Clear(); }
            }
            // the quad is flat: sit it on the highest of its middle and ends so bumps and crater lips do not bury pieces of it
            float y = point.y;
            if (GroundAt != null)
            {
                var half = dir * (length * .45f);
                y = math.max(GroundAt(mid.x, mid.z), math.max(GroundAt(mid.x + half.x, mid.z + half.z), GroundAt(mid.x - half.x, mid.z - half.z)));
            }
            float yaw = math.atan2(dir.x, dir.z);
            // trailer pass 3 (user: battles "visually represented"): treads press the ground into earthy ruts, not black ladders
            // (they read as the darkest thing in the battle); in snow they pack it into faint grey-blue ruts
            float shade = math.lerp(.78f, .58f, math.saturate(wet));   // x the texture (.55-.65): a churned-earth albedo, not black
            float snow = PerfFlags.OffBattleFx ? 0f : math.saturate(GroundSnow);
            shade = math.lerp(shade, 1.15f, snow);
            float alpha = math.lerp(.32f, .5f, math.saturate(wet)) * (1f - .35f * snow);
            var d = InstanceData.TRS(MapSpace.W(new float3(mid.x, y, mid.z)) + new float3(0, .005f, 0), MapSpace.Yaw(yaw),
                new float3(width, 1, length), new float4(shade * (1f - .06f * snow), shade * (.88f + .06f * snow), shade * (.72f + .3f * snow), alpha));
            tracks.Add(d, markClock);
            // battle-damage mask: heavy traffic wears a lane of churned ground that outlasts the tread marks
            StampDamage(mid, width * 1.1f, .05f + .05f * math.saturate(wet), 0);
        }

        void RefreshTracks(float now) { tracks?.Refresh(now); }
        void DrawTracks(WrapImages images) { tracks?.Draw(images); }
        void ClearTracks() { tracks?.Clear(); lastTrack.Clear(); }
        void DisposeTracks()
        {
            tracks?.Dispose();
            if (trackMaterial != null) Object.Destroy(trackMaterial);
            if (trackTexture != null) Object.Destroy(trackTexture);
        }
    }
}
