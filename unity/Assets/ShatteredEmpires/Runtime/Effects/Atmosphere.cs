using System;
using SE.Core.Protocol;
using SE.Core.World;
using SE.Runtime.Rendering;
using Unity.Mathematics;
using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.Rendering.Universal;

namespace SE.Runtime.Effects
{
    /// <summary>
    /// Sky, light and weather. Reads the server's regional weather (cloud, rain, storm, fog, wind) at the
    /// camera and turns it into the scene: procedural sky, sun strength and colour, ambient light, fog,
    /// sky clouds with their shadows on the land, rain with splashes and rings on water,
    /// lightning in storms, and cinematic post-processing (ACES tonemapping, bloom, grading, vignette).
    /// Purely presentation: the weather itself is the server's.
    /// </summary>
    public sealed class Atmosphere : IDisposable
    {
        static readonly int CloudsId = Shader.PropertyToID("_SE_Clouds");
        static readonly int WindId = Shader.PropertyToID("_SE_Wind");
        static readonly int RainId = Shader.PropertyToID("_SE_Rain");
        static readonly int WetId = Shader.PropertyToID("_SE_Wetness");
        static readonly int FogBankId = Shader.PropertyToID("_SE_FogBank");
        static readonly int ValleyId = Shader.PropertyToID("_SE_Valley");
        static readonly int GlareId = Shader.PropertyToID("_SE_Glare"), HazeId = Shader.PropertyToID("_SE_Haze"), HazeColorId = Shader.PropertyToID("_SE_HazeColor"),
            AmbientSkyId = Shader.PropertyToID("_SE_AmbientSky"), AmbientEquatorId = Shader.PropertyToID("_SE_AmbientEquator"), AmbientGroundId = Shader.PropertyToID("_SE_AmbientGround"),
            HorizonId = Shader.PropertyToID("_Horizon"), OvercastId = Shader.PropertyToID("_Overcast"), FlashId = Shader.PropertyToID("_Flash");
        Color lastAmbientSky = Color.clear, lastAmbientEquator = Color.clear, lastAmbientGround = Color.clear;
        static bool Same(Color a, Color b) => Mathf.Abs(a.r - b.r) + Mathf.Abs(a.g - b.g) + Mathf.Abs(a.b - b.b) < 1e-3f;
        WorldModel groundWorld;
        Func<float, float, float> groundAt;

        readonly Light sun;
        readonly Camera cam;
        readonly Material sky;
        readonly Volume volume;
        readonly VolumeProfile profile;
        ColorAdjustments grading;
        Vignette vignette;
        public FilmGrain Grain;
        Bloom bloom;
        ChromaticAberration aberration;
        UniversalAdditionalCameraData cameraData;
        LensDistortion lens;
        SplitToning split;
        ShadowsMidtonesHighlights tones;
        DepthOfField dof;
        public float Glare = 1;
        /// <summary>Trailer pass 4 smokelight: the sun shafts' strength times this (battle haze thickens the beams); 1 off.</summary>
        public float ShaftBoost = 1f;
        public float Cloud, Rain, Storm, Fog, Wet;
        /// <summary>At the view, eased (weather pass 2026-12-12): Cold 0..1 (precipitation falls as snow above .5), lying
        /// SnowCover 0..1, and Gust 0..1 (slow eased gusting, stronger in storms; also _SE_Wind.w).</summary>
        public float Cold, SnowCover, Gust;
        float gustTarget, gustAt;
        float fogBankY; bool fogBankInit;
        // mood overrides for cinematic shots (dusk, night, dawn); defaults leave the day untouched
        public float Dim = 1f, SunTintAmount = 0f, SunElevation = -1f, SunAzimuth = -32f;
        /// <summary>The volumetric shroud reads scene depth; the depth copy is requested only while it draws.</summary>
        public bool NeedsDepth;
        Vector2 cloudDrift;
        public Color SunTint = Color.white;
        public Color AmbientTint = Color.white;
        public float Haze = .16f, Exposure = .08f;
        /// <summary>
        /// blightatmo (2026-12-22, Round 3 "Blight look"), set every frame by GameBootstrap.HordeMood and 0 outside a Blight
        /// match: <see cref="BlightSky"/> 0..1 a darker, greener sky and air over the Blight (deeper as a wave builds, eased
        /// back in the breather, darkest before a big wave); <see cref="Night"/> 0..1 a night wave's dark (a dim moonlit sun,
        /// low blue ambient, deep-blue air, no sun shafts, a little more bloom so flares, muzzle flashes and fire glow);
        /// <see cref="MassShade"/> 0..1 dimmer light at the view over a dense mass. Constants on the existing passes only.
        /// </summary>
        public float BlightSky, Night, MassShade;
        /// <summary>
        /// blightatmo: an illumination flare near the view at night (Horde/BlightNight.cs). <see cref="FlareLight"/> 0..1 (times
        /// <see cref="Night"/>) turns the main light toward <see cref="FlareLightDir"/> (Unity world, from the flare down to
        /// the view). The main light becomes a warm-white flare light with firm shadows, so everything throws a long shadow
        /// that swings as the flare swings. It reuses the main light's shadow map.
        /// </summary>
        public float FlareLight;
        public Vector3 FlareLightDir = Vector3.down;
        Quaternion flareSunBase;
        bool flareSunHeld;

        // ------------------------------------------------------------------ biome grade (R2, feedback 2026-12-18)
        /// <summary>The map's biome look (Landscape.BiomeLook, from defs.MAP_STYLE.biome), set before GameplayMood. Each biome
        /// has its own light and air: the sun's height and colour, ambient tint, haze and atmospheric perspective, white
        /// balance, standing valley mist, a floor of drifting fair-weather cloud (and its shadows) and the sun shafts' look.
        /// All of it is constants and a few globals: no per-pixel cost beyond the passes that already run.</summary>
        public int Biome;
        /// <summary>fb/polishfx: the map's season (0 summer, 1 autumn, 2 winter, 3 spring; TerrainRenderer.SetMapStyle). Clear
        /// spring days drop the biome's standing haze and cloud floor (they read as overcast, item 26); winter takes a lower,
        /// firmer exposure so snow, units and siege ground under a bright sky are not pale and toy-like (item 25).</summary>
        public int Season;
        bool biomeGrade;   // on in matches (GameplayMood), off in the menu so its staged look is unchanged
        //                                       temperate  desert   boreal   wetland  highland autumn
        static readonly float[] BSunElevation = { 48f,      56f,     36f,     44f,     42f,     40f };
        static readonly float[] BSunTintAmount = { .12f,    .22f,    .16f,    .12f,    .10f,    .26f };
        static readonly Color[] BSunTint = { new Color(1, .95f, .87f), new Color(1, .90f, .74f), new Color(.93f, .96f, 1f),
                                             new Color(.98f, .96f, .90f), new Color(1, .96f, .90f), new Color(1, .87f, .70f) };
        static readonly Color[] BAmbient = { Color.white, new Color(1.05f, .98f, .88f), new Color(.92f, .97f, 1.07f),
                                             new Color(.96f, 1f, 1f), new Color(.95f, .98f, 1.04f), new Color(1.04f, .98f, .91f) };
        static readonly Color[] BHorizon = { Color.white, new Color(1.10f, 1f, .84f), new Color(.93f, 1f, 1.08f),
                                             new Color(.97f, 1.02f, 1f), new Color(.96f, 1f, 1.04f), new Color(1.07f, 1f, .91f) };
        static readonly float[] BHaze =        { .16f,     .27f,    .20f,    .25f,    .14f,    .22f };
        static readonly float[] BExposure =    { .08f,     .09f,    .05f,    .08f,    .07f,    .07f };
        static readonly float[] BFogRange =    { 1f,       .86f,    .94f,    .82f,    1.08f,   .90f };   // atmospheric perspective: lower = nearer haze
        static readonly float[] BSaturation =  { 0f,       -7f,     -5f,     -2f,     0f,      5f };
        static readonly float[] BWarmth =      { 0f,       7f,      -8f,     -2f,     -3f,     6f };     // white balance temperature
        static readonly float[] BValleyMist =  { .20f,     0f,      .32f,    .45f,    .30f,    .36f };   // SECommon SE_FogBank (_SE_Valley.z)
        static readonly float[] BCloudFloor =  { .24f,     .10f,    .32f,    .34f,    .40f,    .28f };   // SE_CloudShadow / StormSky (_SE_Clouds.w)
        static readonly float[] BShafts =      { 1f,       1.2f,    .9f,     1.1f,    .9f,     1.3f };
        static readonly float[] BShaftHaze =   { 2.2f,     3.0f,    1.7f,    2.0f,    1.8f,    2.6f };   // the shafts' haze scale height
        // lighting pass (2026-12-22, graphics queue step 2): each biome's own grade under the ACES tonemapper (lift, gamma,
        // gain as rgb multipliers and an offset in w), and its contact-shadow darkness
        static readonly Vector4[] BLift =  { new Vector4(1f, 1f, 1.02f, 0f), new Vector4(1.02f, 1f, .97f, 0f), new Vector4(.98f, 1f, 1.04f, 0f),
                                             new Vector4(.99f, 1.01f, 1.02f, 0f), new Vector4(.99f, 1f, 1.03f, 0f), new Vector4(1.02f, 1f, .97f, 0f) };
        static readonly Vector4[] BGamma = { new Vector4(1f, 1f, 1f, 0f), new Vector4(1f, 1f, .99f, 0f), new Vector4(1f, 1f, 1.01f, 0f),
                                             new Vector4(1f, 1.01f, 1f, 0f), new Vector4(1f, 1f, 1f, 0f), new Vector4(1.01f, 1f, .99f, 0f) };
        static readonly Vector4[] BGain =  { new Vector4(1.01f, 1f, .98f, 0f), new Vector4(1.03f, 1f, .95f, 0f), new Vector4(.98f, 1f, 1.03f, 0f),
                                             new Vector4(1f, 1f, 1f, 0f), new Vector4(1f, 1f, 1.01f, 0f), new Vector4(1.03f, 1f, .94f, 0f) };
        static readonly float[] BContact = { .5f, .55f, .45f, .45f, .5f, .5f };
        int Look => biomeGrade ? Mathf.Clamp(Biome, 0, BSunElevation.Length - 1) : 0;
        WhiteBalance whiteBalance;
        LiftGammaGain liftGammaGain;

        // ------------------------------------------------------------------ time of day (lighting pass, 2026-12-22)
        /// <summary>The match's time of day: 0 dawn, 1 day (the default), 2 dusk, 3 night. Set before GameplayMood (from
        /// defs.MAP_STYLE.timeOfDay when the server sends one, or the -tod launch option); the captures switch it live.
        /// Each preset is data in the tables below, combined with the biome's own light (BSunTint, BAmbient, ...) so every
        /// biome has its own dawn, day, dusk and night, and the weather blends over it (overcast greys the low sun's colour
        /// and flattens the shadows exactly as it does by day).</summary>
        public int TimeOfDay = 1;
        public static readonly string[] TimeOfDayNames = { "dawn", "day", "dusk", "night" };
        public static int ParseTimeOfDay(string s)
        {
            int i = Array.IndexOf(TimeOfDayNames, (s ?? "").Trim().ToLowerInvariant());
            return i >= 0 ? i : 1;
        }
        //                                        dawn     day     dusk     night (moonlight)
        static readonly float[] TElevation =   { 18f,     -1f,    16f,     40f };   // -1: the biome's own sun height
        static readonly float[] TAzimuth =     { 64f,     -32f,   -82f,    20f };
        static readonly Color[] TSunTint =     { new Color(1f, .72f, .50f), Color.white, new Color(1f, .60f, .36f), new Color(.62f, .72f, 1f) };
        static readonly float[] TTintAmount =  { .62f,    -1f,    .72f,    .92f };  // -1: the biome's own tint amount
        static readonly float[] TSun =         { 1.05f,   1f,     1.0f,    .34f };  // sun (moon) strength
        static readonly Color[] TAmbient =     { new Color(.92f, .90f, 1.0f), Color.white, new Color(1.06f, .92f, .96f), new Color(.44f, .52f, .80f) };
        static readonly Color[] THorizon =     { new Color(1.04f, .86f, .74f), Color.white, new Color(1.14f, .84f, .70f), new Color(.30f, .37f, .54f) };
        static readonly float[] TExposure =    { .07f,    0f,     .2f,     .26f };   // (dawn .14 blew out the water)
        static readonly float[] TSaturation =  { -2f,     0f,     3f,      -22f };
        static readonly float[] TWarmth =      { 5f,      0f,     10f,     -16f };
        static readonly float[] TShadow =      { .92f,    1f,     .92f,    .72f };  // shadow strength
        static readonly float[] TMist =        { 1.1f,    1f,     1.3f,    1.25f }; // valley mist (daynight: dawn 2.0 read as fog over everything)
        static readonly float[] TFogRange =    { .97f,    1f,     .92f,    .80f };  // (dawn .86: a washed-out, milky distance)
        static readonly float[] TShafts =      { 1.5f,    1f,     1.4f,    0f };
        static readonly float[] TCity =        { 1.3f,    1f,     1.9f,    2.8f };  // lit windows (_SE_CityPower)
        static readonly float[] TUnitLift =    { 1.18f,   1.16f,  1.26f,   1.55f }; // units and threats a little brighter than the land (daynight: more at dusk and night, so units stay clear)
        static readonly string[] TSky =        { "SkyDawn", null, "SkyDusk", "SkyNight" };
        int Tod => biomeGrade ? Mathf.Clamp(TimeOfDay, 0, 3) : 1;

        // ------------------------------------------------------------------ day-night cycle (daynight, 2026-12-23)
        /// <summary>Seconds into the day-night cycle (0 = sunrise), or -1 for the fixed <see cref="TimeOfDay"/>. Set every frame
        /// by GameBootstrap.DayNight from the server's match clock (defs.DAY_CYCLE), so every player and spectator sees the
        /// same hour. The cycle blends the four presets above (<see cref="W"/>) and moves the sun along one arc: east at
        /// sunrise, high at noon, west at sunset, then the moon swings on round the north back to the east, so the light's
        /// direction is continuous all the way round (no jump, no stepping). A Blight night wave (<see cref="Night"/>)
        /// overrides it: the cycle eases back to the day while the scripted night darkens, so the two never stack.</summary>
        public float CycleTime = -1f;
        public float CyclePeriod = 1200f, CycleDay = 960f;
        /// <summary>The presets' weights (dawn, day, dusk, night) this frame: one-hot on the fixed time of day.</summary>
        readonly float[] W = { 0f, 1f, 0f, 0f };
        public bool CycleOn => biomeGrade && CycleTime >= 0f;
        /// <summary>fb/jank: how dark the hour is, 0 by day to 1 at night (dusk and dawn part way; a Blight night wave too), for
        /// effects that should glow brighter in the dark (shell trails).</summary>
        public float Gloom => Mathf.Clamp01(math.max(W[3] + W[2] * .55f + W[0] * .35f, Night));
        float T(float[] tbl) => W[0] * tbl[0] + W[1] * tbl[1] + W[2] * tbl[2] + W[3] * tbl[3];
        Color TC(Color[] tbl) => tbl[0] * W[0] + tbl[1] * W[1] + tbl[2] * W[2] + tbl[3] * W[3];
        void OneHot(int t) { for (int i = 0; i < 4; i++) W[i] = i == t ? 1f : 0f; }

        /// <summary>The presets' weights at <paramref name="c"/> seconds into a cycle of <paramref name="period"/> with
        /// <paramref name="day"/> seconds of daylight: dawn eases into the day over the first eighth of it, the day into dusk
        /// over the last eighth, dusk into night over the first quarter of the dark and night back into dawn over its last.</summary>
        public static void CycleWeights(float c, float period, float day, float[] w)
        {
            w[0] = w[1] = w[2] = w[3] = 0f;
            float a = day * .125f, n = (period - day) * .25f;
            if (c < a) { float s = Mathf.SmoothStep(0f, 1f, c / a); w[0] = 1f - s; w[1] = s; }
            else if (c < day - a) w[1] = 1f;
            else if (c < day) { float s = Mathf.SmoothStep(0f, 1f, (c - day + a) / a); w[1] = 1f - s; w[2] = s; }
            else if (c < day + n) { float s = Mathf.SmoothStep(0f, 1f, (c - day) / n); w[2] = 1f - s; w[3] = s; }
            else if (c < period - n) w[3] = 1f;
            else { float s = Mathf.SmoothStep(0f, 1f, (c - period + n) / n); w[3] = 1f - s; w[0] = s; }
        }

        /// <summary>The cycle's light direction: the sun from the dawn preset's bearing (east) through the biome's noon height
        /// to the dusk preset's (west) over the day, then the moon on round through the north, highest mid-night, back to
        /// the dawn bearing. The presets' own directions are the cycle's at sunrise and sunset.</summary>
        void CycleSun(int b, float c)
        {
            float adj = (BSunElevation[b] - 48f) * .2f, rise = TElevation[0] + adj, set = TElevation[2] + adj;
            if (c < CycleDay)
            {
                float u = c / CycleDay, low = Mathf.Lerp(rise, set, u);
                SunAzimuth = 64f - 238f * u + 92f * u * u;   // 64 at sunrise, -32 at noon (the day preset), -82 at sunset
                SunElevation = low + (BSunElevation[b] - low) * Mathf.Sin(Mathf.PI * u);
            }
            else
            {
                float v = (c - CycleDay) / Mathf.Max(1f, CyclePeriod - CycleDay), low = Mathf.Lerp(set, rise, v);
                SunAzimuth = -82f - 214f * v;                 // on round through the north to the sunrise bearing (64 - 360)
                SunElevation = low + (TElevation[3] + adj - low) * Mathf.Sin(Mathf.PI * v);
            }
        }

        /// <summary>The presets' sun tint, ambient, haze, exposure and sky, blended by <see cref="W"/> on the biome's own.</summary>
        void BlendMood(int b)
        {
            float amount = 0f; Color tint = Color.clear; int top = 0;
            for (int i = 0; i < 4; i++)
            {
                amount += W[i] * (TTintAmount[i] < 0 ? BSunTintAmount[b] : TTintAmount[i]);
                tint += W[i] * (i == 1 ? BSunTint[b] : Color.Lerp(BSunTint[b], TSunTint[i], .8f));
                if (W[i] > W[top]) top = i;
            }
            SunTintAmount = amount; SunTint = tint;
            AmbientTint = BAmbient[b] * TC(TAmbient); Haze = BHaze[b] * (1f - .3f * W[3]); Exposure = BExposure[b] + T(TExposure);
            SkyPhoto = TSky[top]; SkyExposure = 1f - .1f * W[3];
            Shader.SetGlobalVector(TimeOfDayId, new Vector4(top, W[3], W[0] + W[2], 0f));
        }

        /// <summary>Per frame in a match with the cycle on: the weights at the clock, the Blight's scripted night taking over
        /// from the cycle's (eased back to the day as it darkens), the sun on its arc and the blended mood.</summary>
        void CycleFrame()
        {
            int b = Mathf.Clamp(Biome, 0, BSunElevation.Length - 1);
            float c = Mathf.Repeat(CycleTime, CyclePeriod);
            CycleWeights(c, CyclePeriod, CycleDay, W);
            float scripted = Mathf.Clamp01(Night);
            if (scripted > 0f) { for (int i = 0; i < 4; i++) W[i] *= 1f - scripted; W[1] += scripted; }
            CycleSun(b, c);
            BlendMood(b);
        }
        /// <summary>ACES's offsets to the grade that was tuned under the Neutral tonemapper: ACES darkens the mid-tones and
        /// adds its own contrast and saturation. -grade exposure,contrast,saturation overrides them (look reviews).</summary>
        static float AcesExposure = .55f, AcesContrast = -8f, AcesSaturation = -4f;
        static readonly int FireGradeId = Shader.PropertyToID("_SE_FireGrade"), BurnFrontId = Shader.PropertyToID("_SE_BurnFront");   // fb/firelook
        static bool gradeArgsRead;
        static void ReadGradeArgs()
        {
            if (gradeArgsRead) return;
            gradeArgsRead = true;
            var a = Environment.GetCommandLineArgs();
            for (int i = 0; i + 1 < a.Length; i++)
            {
                if (a[i] != "-grade") continue;
                var v = a[i + 1].Split(',');
                var inv = System.Globalization.CultureInfo.InvariantCulture;
                if (v.Length > 0 && float.TryParse(v[0], System.Globalization.NumberStyles.Float, inv, out float e)) AcesExposure = e;
                if (v.Length > 1 && float.TryParse(v[1], System.Globalization.NumberStyles.Float, inv, out float c)) AcesContrast = c;
                if (v.Length > 2 && float.TryParse(v[2], System.Globalization.NumberStyles.Float, inv, out float s)) AcesSaturation = s;
            }
        }
        static readonly int CityPowerId = Shader.PropertyToID("_SE_CityPower"), UnitLiftId = Shader.PropertyToID("_SE_UnitLift"),
            SkyReflectId = Shader.PropertyToID("_SE_SkyReflect"), UnitNightId = Shader.PropertyToID("_SE_UnitNight"), TimeOfDayId = Shader.PropertyToID("_SE_TimeOfDay");
        // the valley mist's ceiling: the map's low ground (a percentile of the land heights, re-read every few seconds while
        // terrain arrives), so river bottoms and basins hold it and the hills stand clear wherever the camera is
        readonly float[] lowSamples = new float[768];
        float valleyY = .4f, valleyAt = -1f;

        public void GameplayMood()
        {
            int b = Mathf.Clamp(Biome, 0, BSunElevation.Length - 1);
            biomeGrade = true;
            int t = Mathf.Clamp(TimeOfDay, 0, 3);
            Dim = 1;
            // the biome's day, carried into the time of day: a low sun keeps a little of the biome's height and colour
            SunElevation = TElevation[t] < 0 ? BSunElevation[b] : TElevation[t] + (BSunElevation[b] - 48f) * .2f;
            SunAzimuth = TAzimuth[t];
            lightning = 0; Impact = 0; SkyTint = Color.white;
            // daynight: one preset is the cycle's blend with all its weight on it (the same tint, ambient, haze, exposure and sky)
            OneHot(t);
            if (CycleTime >= 0f) CycleFrame(); else BlendMood(b);
        }

        void UpdateValley(WorldModel world, float time)
        {
            if (time < valleyAt || world == null || !world.Ready) return;
            valleyAt = time + 4f;
            int n = world.Grid.N, step = Mathf.Max(1, n / lowSamples.Length), count = 0;
            for (int t = 0; t < n && count < lowSamples.Length; t += step)
                if (world.Known[t] != 0 && world.Height[t] > 0f) lowSamples[count++] = world.Height[t];
            if (count < 16) return;
            Array.Sort(lowSamples, 0, count);
            valleyY = lowSamples[(int)(count * .3f)] + .22f;
        }
        public void MenuMood()
        {
            Dim = .96f; SunElevation = 22; SunAzimuth = -46; SunTintAmount = .64f;
            SunTint = new Color(1, .77f, .54f); AmbientTint = new Color(.84f, .90f, 1); Haze = .45f; Exposure = .02f;
            Cloud = .18f; Rain = Storm = Fog = Wet = 0; lightning = 0; biomeGrade = false;
            SkyPhoto = "SkyDusk"; SkyExposure = .85f; SkyTint = new Color(1f, .93f, .88f);
        }

        // ------------------------------------------------------------------ photographed skies
        /// <summary>
        /// The panorama to show (Resources/Workshop/Sky), or null to follow the weather (cumulus in fair
        /// weather, overcast under cloud). Cinematics name a sky per beat. Changes crossfade through the
        /// procedural sky so two 4K panoramas never need to be resident at once.
        /// </summary>
        public string SkyPhoto;
        public float SkyExposure = 1f;
        public Color SkyTint = Color.white;
        /// <summary>Blast or catastrophe impulse (0-1+): lens kick, aberration and a brief exposure lift; decays.</summary>
        public float Impact;
        string shownSky;
        float skyBlend;
        // Where each photograph's sun sits (u of the brightest point above the horizon), so the
        // panorama can be turned to put it behind the scene's directional light.
        static float SunU(string sky) => sky switch
        {
            "SkyDusk" => .536f, "SkyFirestorm" => .278f, "SkyAshfall" => .433f, "SkyOvercast" => .725f,
            "SkyCumulus" => .794f, "SkyNight" => .406f, "SkyDawn" => .456f, _ => .5f
        };

        void UpdateSky(float dt, float overcast)
        {
            string want = SkyPhoto ?? (overcast > (shownSky == "SkyOvercast" ? .45f : .62f) ? "SkyOvercast" : "SkyCumulus");
            if (want != shownSky)
            {
                skyBlend = Mathf.MoveTowards(skyBlend, 0, dt * 1.6f);
                if (skyBlend <= 0)
                {
                    var tex = RenderResources.Sky(want);
                    shownSky = want;
                    sky.SetTexture(PanoId, tex);
                    sky.SetFloat(PanoSunId, SunU(want));
                    hasPhoto = tex != null;
                }
            }
            else skyBlend = Mathf.MoveTowards(skyBlend, hasPhoto ? 1 : 0, dt * .8f);
            // Fair-weather panoramas are partly hidden by heavy weather; cinematic skies stay as directed.
            float weather = SkyPhoto == null ? Mathf.Lerp(.92f, .55f, Mathf.Clamp01(Storm + Fog)) : 1f;
            sky.SetFloat(PanoAmountId, skyBlend * weather);
            sky.SetFloat(PanoExposureId, SkyExposure * Dim * Mathf.Lerp(1f, .12f, Mathf.Clamp01(Night)) * Mathf.Lerp(1f, .7f, Mathf.Clamp01(BlightSky)));
            sky.SetColor(PanoTintId, SkyTint);
        }
        bool hasPhoto;
        static readonly int PanoId = Shader.PropertyToID("_Pano"), PanoSunId = Shader.PropertyToID("_PanoSunU"),
            PanoAmountId = Shader.PropertyToID("_PanoAmount"), PanoExposureId = Shader.PropertyToID("_PanoExposure"),
            PanoTintId = Shader.PropertyToID("_PanoTint");
        public float3 WindMap = new float3(0.6f, 0, 0.3f);
        /// <summary>How strongly weather is drawn (a player setting, 0–1); the simulation's weather is unchanged.</summary>
        public float VisualIntensity = 1f;
        float lightningAt, lightning;
        readonly System.Random rng = new System.Random(17);
        public event Action<float> Thunder;   // distance-ish delay seconds, for the audio
        /// <summary>True while WeatherPresenter draws the regional weather (its strikes replace the camera's lightning).</summary>
        public bool RegionalWeather;
        /// <summary>How strongly recent regional lightning lights the view (StormClouds.ViewFlash).</summary>
        public float StrikeFlash;
        /// <summary>Wind added at the camera focus by a storm system (map x/z; WeatherPresenter.SystemWind).</summary>
        public float3 ExtraWind;

        public Atmosphere(Camera camera, Light sunLight)
        {
            cam = camera; sun = sunLight;
            ReadGradeArgs();
            // grain fix (2026-12-22): the close ground photo layers one mip notch softer (Terrain.shader _SE_DetailSoft)
            Shader.SetGlobalFloat("_SE_DetailSoft", SE.Runtime.PerfFlags.OffDetailSoft ? 1f : 1.6f);
            SE.Runtime.Rendering.MasterMaterials.Bind();   // artaudit 2026-12-23: the master-material response (after -perf-off is read)
            // roads pass (2026-12-23): the open-country dirt tracks in their worn look (SERoads.hlsl; 1: the old look)
            Shader.SetGlobalFloat("_SE_RoadsOld", SE.Runtime.PerfFlags.OffRoadFix ? 1f : 0f);
            // fb/polishfx (2026-12-28): the shader side of its kill switches (SECommon _SE_PolishOff)
            Shader.SetGlobalVector("_SE_PolishOff", new Vector4(SE.Runtime.PerfFlags.OffMireLight ? 1f : 0f, SE.Runtime.PerfFlags.OffFoam ? 1f : 0f,
                SE.Runtime.PerfFlags.OffWinterTone ? 1f : 0f, SE.Runtime.PerfFlags.OffFlameCards ? 1f : 0f));
            sky = new Material(Resources.Load<Shader>("Shaders/Sky")) { name = "SE Sky" };
            RenderSettings.skybox = sky;
            cam.clearFlags = CameraClearFlags.Skybox;
            var data = cam.GetUniversalAdditionalCameraData();
            cameraData = data;
            data.renderPostProcessing = true;
            data.stopNaN = true;
            data.antialiasing = AntialiasingMode.SubpixelMorphologicalAntiAliasing;
            profile = ScriptableObject.CreateInstance<VolumeProfile>();
            // lighting pass (2026-12-22): ACES, with the exposure and contrast retuned for its toe and shoulder (Update)
            var tone = profile.Add<Tonemapping>(true); tone.mode.Override(TonemappingMode.ACES);
            bloom = profile.Add<Bloom>(true); bloom.threshold.Override(1.35f); bloom.intensity.Override(.08f); bloom.scatter.Override(.4f); bloom.clamp.Override(4f);
            grading = profile.Add<ColorAdjustments>(true); grading.postExposure.Override(.18f); grading.contrast.Override(3f); grading.saturation.Override(-5f);
            var wb = profile.Add<WhiteBalance>(true); wb.temperature.Override(0f); whiteBalance = wb;
            liftGammaGain = profile.Add<LiftGammaGain>(true);
            vignette = profile.Add<Vignette>(true); vignette.intensity.Override(.035f); vignette.smoothness.Override(.6f);
            Grain = profile.Add<FilmGrain>(true); Grain.intensity.Override(0f);
            aberration = profile.Add<ChromaticAberration>(true); aberration.intensity.Override(0f);
            lens = profile.Add<LensDistortion>(true); lens.intensity.Override(0f); lens.scale.Override(1f);
            // Visual fidelity pass (0.8.0): a restrained filmic grade. Shadows lean cool and highlights warm (split
            // toning), deep shadows keep a little lift so dark hulls still read; all of it is baked into the colour
            // grading LUT, so it costs nothing per pixel beyond the LUT lookup the grade already does.
            split = profile.Add<SplitToning>(true);
            split.shadows.Override(new Color(.45f, .5f, .56f)); split.highlights.Override(new Color(.56f, .52f, .45f)); split.balance.Override(12f);
            tones = profile.Add<ShadowsMidtonesHighlights>(true);
            tones.shadows.Override(new Vector4(.97f, .99f, 1.03f, .04f));   // lighting pass: a little more lift under ACES's toe (was .015) tones.midtones.Override(new Vector4(1f, 1f, 1f, 0f)); tones.highlights.Override(new Vector4(1.02f, 1f, .97f, 0f));
            // Close-zoom depth of field: a half-resolution Gaussian far blur, only in the low battlefield view.
            dof = profile.Add<DepthOfField>(true); dof.mode.Override(DepthOfFieldMode.Off);
            var go = new GameObject("SE Post Volume");
            volume = go.AddComponent<Volume>();
            volume.isGlobal = true; volume.priority = 10; volume.sharedProfile = profile;
        }

        float R() => (float)rng.NextDouble();

        public void Update(WorldModel world, WeatherState wx, float3 focusMap, float camDistance, EffectsRenderer fx, float time, float dt)
        {
            // weather at the camera, eased so passing fronts change the light gradually
            float tc = 0.15f, tr = 0, ts = 0, tf = 0, tw = 0, tcold = Cold, tcover = 0;
            if (wx != null && world.Ready)
            {
                int tile = world.Grid.TileAt(focusMap.x, focusMap.z);
                if (tile >= 0)
                {
                    int w = world.Grid.W;
                    tc = wx.Sample(wx.Cloud, tile, w); tr = wx.Sample(wx.Rain, tile, w); ts = wx.Sample(wx.Storm, tile, w);
                    tf = wx.Sample(wx.Fog, tile, w); tw = wx.Sample(wx.Wet, tile, w);
                    tcold = wx.Sample(wx.Snow, tile, w); tcover = wx.Sample(wx.SnowCover, tile, w);
                }
                float a = wx.WindAngle;
                var windTarget = new float3(math.cos(a), 0, math.sin(a)) * math.max(0.15f, wx.WindSpeed) + ExtraWind;   // plus a storm system's own wind at the focus
                // eased (weather pass 2026-12-12): a new snapshot or a passing storm system turns the wind over a few
                // seconds instead of snapping every particle, tree and cloud to the new direction
                WindMap = math.lerp(WindMap, windTarget, 1f - Mathf.Exp(-dt * 0.6f));
            }
            float k = 1f - Mathf.Exp(-dt * 0.8f);
            Cloud = Mathf.Lerp(Cloud, tc, k); Rain = Mathf.Lerp(Rain, tr, k); Storm = Mathf.Lerp(Storm, ts, k);
            Fog = Mathf.Lerp(Fog, tf, k); Wet = Mathf.Lerp(Wet, Mathf.Max(tw, tr), k);
            Cold = Mathf.Lerp(Cold, tcold, k); SnowCover = Mathf.Lerp(SnowCover, tcover, k);
            // gusts: a new target every few seconds (stronger and more frequent in storms), eased toward
            if (time >= gustAt)
            {
                gustAt = time + 2.5f + R() * 5f * (1f - Storm * .6f);
                gustTarget = Mathf.Clamp01(R() * (.45f + Storm * .55f) + Storm * .35f + Mathf.Clamp01(math.length(WindMap) - .6f) * .2f);
            }
            Gust = Mathf.Lerp(Gust, gustTarget, 1f - Mathf.Exp(-dt * 1.3f));
            float overcast = Mathf.Clamp01(Cloud * 0.85f + Storm * 0.4f);
            // With the regional weather drawn (WeatherPresenter), storms darken the ground where they are, so the
            // camera's own sample dims the whole view less the further out it is: at strategic zoom a storm must
            // read as a dark patch, not as a dark screen.
            if (RegionalWeather) overcast *= Mathf.Lerp(1f, .35f, Mathf.Clamp01((camDistance - 30f) / 120f));
            // lightning in storms: the regional strikes (StormClouds, with directional thunder) or, without them, at the camera
            lightning = Mathf.Max(0, lightning - dt * 6f);
            if (RegionalWeather) lightning = Mathf.Max(lightning, StrikeFlash * 1.1f);
            else if (Storm > 0.35f && time > lightningAt)
            {
                lightningAt = time + 3f + R() * 9f / Storm;
                lightning = 0.8f + R() * 0.6f;
                Thunder?.Invoke(0.5f + R() * 3f);
            }
            float flash = Mathf.Max(fx != null ? fx.Flash : 0, lightning);
            UpdateSky(dt, overcast);
            // Shock-front refraction needs the opaque colour copy; pay for it only while a wave is live.
            if (cameraData != null) cameraData.requiresColorOption = fx != null && fx.DistortionActive ? CameraOverrideOption.On : CameraOverrideOption.UsePipelineSettings;
            if (cameraData != null) cameraData.requiresDepthOption = NeedsDepth ? CameraOverrideOption.On : CameraOverrideOption.UsePipelineSettings;
            Impact = Mathf.Max(0, Impact - dt * 1.4f);
            if (fx != null) Impact = Mathf.Max(Impact, fx.Flash * .9f);   // strategic strikes kick the lens
            float kick = Mathf.Clamp01(Impact);
            aberration.intensity.Override(Mathf.Clamp01(kick * .55f + Storm * .04f));
            lens.intensity.Override(-kick * .22f);
            lens.scale.Override(1f - kick * .03f);
            // a little more bloom than before (.065): muzzle flashes, tracers, fires and blasts glow; sunlit concrete stays below the threshold
            bloom.intensity.Override(.1f * Mathf.Clamp01(Glare) + .14f * Mathf.Clamp01(Night)); bloom.scatter.Override(.55f);
            Shader.SetGlobalFloat(GlareId, Mathf.Clamp01(Glare));
            int tod = Tod;
            // daynight: the cycle's preset weights, sun arc and mood at the match clock; else all weight on the fixed preset
            if (CycleOn) CycleFrame(); else OneHot(tod);
            // lighting pass (2026-12-22): a stronger sun and darker shade in clear weather (was 1.38 and .85, with the
            // ambient 12% brighter), so shadows read as shadows; overcast flattens it back to the old soft light.
            // blightatmo: a night wave dims the sun to moonlight, a dense mass at the view shades it (BlightSky, Night, MassShade)
            float night = Mathf.Clamp01(Night), gloom = Mathf.Clamp01(BlightSky), shade = Mathf.Clamp01(MassShade);
            float dark = Mathf.Lerp(1f, .2f, night) * (1f - .3f * shade) * (1f - .2f * gloom);
            sun.intensity = (Mathf.Lerp(1.58f, .94f, overcast) * T(TSun) * dark + flash * 2.5f) * Dim;   // 0.8.1 polish: .78 under full overcast read as dusk in storms
            // the low sun's colour greys under cloud; a night wave turns it to moonlight
            sun.color = Color.Lerp(Color.Lerp(Color.Lerp(new Color(1f, .97f, .92f), new Color(.93f, .96f, 1f), overcast), SunTint, SunTintAmount * Mathf.Lerp(1f - overcast * .55f, 1f, W[1])), new Color(.6f, .7f, 1f), night * .85f);
            if (SunElevation >= 0) sun.transform.rotation = Quaternion.Euler(SunElevation, SunAzimuth, 0);
            sun.shadowStrength = Mathf.Lerp(Mathf.Lerp(.95f, .55f, overcast) * T(TShadow), .4f, night);
            float flareK = Mathf.Clamp01(FlareLight) * night;
            if (flareK > 0f && FlareLightDir.sqrMagnitude > .01f)
            {
                if (!flareSunHeld || SunElevation >= 0) { flareSunBase = sun.transform.rotation; flareSunHeld = true; }
                sun.transform.rotation = Quaternion.Slerp(flareSunBase, Quaternion.LookRotation(FlareLightDir), Mathf.Clamp01(flareK * 1.5f));
                sun.intensity += .3f * flareK * Dim;
                sun.color = Color.Lerp(sun.color, new Color(1f, .9f, .74f), flareK);
                sun.shadowStrength = Mathf.Lerp(sun.shadowStrength, .82f, flareK);
            }
            else if (flareSunHeld) { sun.transform.rotation = flareSunBase; flareSunHeld = false; }
            float ambientShade = Mathf.Lerp(.88f, 1f, overcast);
            // RenderSettings' ambient colours are written only when they change: each write re-derives the ambient probe
            var nightAmbient = Color.Lerp(Color.Lerp(Color.white, new Color(.86f, .92f, .8f), gloom), new Color(.34f, .4f, .55f), night) * (1f - .2f * shade);
            var ambientSky = Color.Lerp(new Color(.48f, .55f, .66f) * ambientShade, new Color(.54f, .58f, .63f), overcast) * (1 + flash) * AmbientTint * nightAmbient;
            var ambientEquator = new Color(.36f, .41f, .47f) * ambientShade * AmbientTint * nightAmbient;
            var ambientGround = new Color(.23f, .25f, .25f) * ambientShade * AmbientTint * nightAmbient;
            if (!Same(ambientSky, lastAmbientSky) || !Same(ambientEquator, lastAmbientEquator) || !Same(ambientGround, lastAmbientGround))
            {
                lastAmbientSky = ambientSky; lastAmbientEquator = ambientEquator; lastAmbientGround = ambientGround;
                RenderSettings.ambientSkyColor = ambientSky;
                RenderSettings.ambientEquatorColor = ambientEquator;
                RenderSettings.ambientGroundColor = ambientGround;
                Shader.SetGlobalColor(AmbientSkyId, ambientSky.linear);
                Shader.SetGlobalColor(AmbientEquatorId, ambientEquator.linear);
                Shader.SetGlobalColor(AmbientGroundId, ambientGround.linear);
            }
            var horizon = Color.Lerp(new Color(.69f, .76f, .83f), new Color(.59f, .64f, .69f), overcast);
            horizon = Color.Lerp(horizon, new Color(.87f, .76f, .64f), Mathf.Clamp01((32 - SunElevation) / 30) * SunTintAmount * .45f);
            int look = Look;
            // fb/polishfx: how clear the day is (no cloud, fog, rain, Blight air or night), the clear-spring and winter weights
            float clearDay = Mathf.Clamp01(1f - overcast * 3f) * Mathf.Clamp01(1f - (Fog + Rain) * 3f) * (1f - gloom) * (1f - night);
            float springK = biomeGrade && Season == 3 && !SE.Runtime.PerfFlags.OffSpringClear ? clearDay : 0f;
            float winterK = biomeGrade && !SE.Runtime.PerfFlags.OffWinterTone ? Mathf.Max(Season == 2 ? 1f : 0f, Mathf.Clamp01(SnowCover * 1.5f)) * (1f - night) : 0f;
            // clear spring air: a cleaner, bluer distance
            horizon = Color.Lerp(horizon, new Color(.6f, .72f, .86f), springK * .3f);
            // R2: the biome's air colours the distance (dusty warm desert, cold blue boreal, golden autumn), less so under cloud
            horizon = Color.Lerp(horizon, horizon * BHorizon[look], 1f - overcast * .6f);
            // the time of day's air (dawn's rose, dusk's amber, night's blue-black), less so under cloud except at night
            horizon = Color.Lerp(horizon, horizon * TC(THorizon), Mathf.Lerp(1f - overcast * .5f, 1f, W[3]));
            // blightatmo: the Blight's air is a sick olive, a night wave's a deep blue-black
            horizon = Color.Lerp(horizon, new Color(.3f, .37f, .24f), gloom * .8f);
            horizon = Color.Lerp(horizon, new Color(.05f, .065f, .1f), night * .9f);
            RenderSettings.fog = true; RenderSettings.fogMode = FogMode.Linear;
            RenderSettings.fogColor = horizon;
            float fogScale = (1f - Mathf.Clamp01(Fog * 0.7f + Rain * 0.35f)) * BFogRange[look] * T(TFogRange) * (1f - .18f * gloom) * (1f + .25f * springK);
            // ranges are measured from the logical eye: the telephoto camera stands EyeOffset further back
            float eyeOffset = ViewLod.Telephoto ? ViewLod.EyeOffset : 0f;
            RenderSettings.fogStartDistance = camDistance * 1.65f * fogScale + eyeOffset;
            RenderSettings.fogEndDistance = (camDistance * 3.8f + 125f) * Mathf.Max(.42f, fogScale) + eyeOffset;
            Shader.SetGlobalVector(HazeId, new Vector4((Haze * (1f - .5f * springK) * (1f - .2f * winterK) + Fog * .6f) * .035f, camDistance * .9f + eyeOffset, 0, 0));
            FollowShadowDistance(eyeOffset, camDistance);
            Shader.SetGlobalColor(HazeColorId, horizon.linear);
            sky.SetColor(HorizonId, horizon);
            sky.SetFloat(OvercastId, Mathf.Max(overcast, gloom * .75f));
            sky.SetFloat(FlashId, flash * 0.6f);
            grading.saturation.Override(Mathf.Lerp(-5f, -15f, overcast) + BSaturation[look] + T(TSaturation) + AcesSaturation - 10f * gloom - 18f * night);
            if (whiteBalance != null) { whiteBalance.temperature.Override((BWarmth[look] + T(TWarmth)) * (1f - overcast * .5f) - 14f * night); whiteBalance.tint.Override(-9f * gloom * (1f - night)); }
            grading.postExposure.Override(Exposure + AcesExposure + flash * .8f + kick * .35f - .22f * winterK);
            // fb/firelook: the fire's grade (Billboard.shader _SE_FireGrade): a fire keeps one brightness through the day, so
            // the time of day's exposure lift (night +.26 stops) is taken back off it, and a little more in the dark
            Shader.SetGlobalVector(FireGradeId, new Vector4(SE.Runtime.PerfFlags.OffFireGrade ? 0f : 1f,
                SE.Runtime.PerfFlags.OffFireGrade ? 1f : Mathf.Pow(2f, -T(TExposure)) * (1f - .1f * night),
                SE.Runtime.PerfFlags.OffFlameFlow ? 0f : 1f, SE.Runtime.PerfFlags.OffFireSmoke6 ? 0f : 1f));
            Shader.SetGlobalVector(BurnFrontId, new Vector4(SE.Runtime.PerfFlags.OffBurnFront ? 0f : 1f, Mathf.Pow(2f, -T(TExposure)) * (1f - .1f * night),
                SE.Runtime.PerfFlags.OffCrownBurn ? 0f : SE.Runtime.PerfFlags.OffTreeFire ? 1f : 2f, Gloom));   // fb/treepass: 2, the fire's line climbs the plants (Foliage.shader SE_BurnLine)
            grading.contrast.Override(Mathf.Lerp(8f, 4f, overcast) + AcesContrast + 6f * night + 6f * winterK + 4f * springK);
            if (springK > 0f || winterK > 0f) grading.saturation.Override(grading.saturation.value + 5f * springK + 6f * winterK);
            // trailer pass 4 grade2 (user: "contrast, colour grading and bloom"): a firmer, richer grade (more contrast, a
            // little more colour) and a lower bloom threshold so muzzle flashes, fires and blasts glow; day-night unchanged
            if (!SE.Runtime.PerfFlags.OffGrade2)
            {
                grading.contrast.Override(grading.contrast.value + 7f);
                grading.saturation.Override(grading.saturation.value + 6f);
                bloom.threshold.Override(1.1f);
                bloom.intensity.Override(bloom.intensity.value + .06f);
            }
            else bloom.threshold.Override(1.35f);
            if (liftGammaGain != null)
            {
                liftGammaGain.lift.Override(Vector4.Lerp(BLift[look], new Vector4(1, 1, 1, 0), overcast * .5f));
                liftGammaGain.gamma.Override(BGamma[look]);
                liftGammaGain.gain.Override(Vector4.Lerp(BGain[look], new Vector4(1, 1, 1, 0), overcast * .5f));
            }
            // shared lighting globals: lit windows at dusk and night, units kept a little brighter than the land, the
            // sky the water reflects (WaterSurface: the horizon's colour, so a dusk sea turns amber), and contact shadows
            // as dark as the sun's shadow is strong
            Shader.SetGlobalFloat(CityPowerId, biomeGrade ? T(TCity) : 1f);
            Shader.SetGlobalFloat(UnitLiftId, T(TUnitLift));
            // daynight follow-up: the unit-only moonlit lift (SECommon SE_UnitNightLift): full at night, partly at dusk, and
            // under a Blight night wave too; the moon's colour follows the night ambient
            float unitNight = biomeGrade ? Mathf.Max(W[3] + .45f * W[2], night) : 0f;
            var moon = new Color(.42f, .52f, .78f).linear;
            Shader.SetGlobalVector(UnitNightId, new Vector4(unitNight, moon.r, moon.g, moon.b));
            var skyReflect = Color.Lerp(horizon, ambientSky, .35f).linear;
            Shader.SetGlobalVector(SkyReflectId, new Vector4(skyReflect.r, skyReflect.g, skyReflect.b, biomeGrade ? .36f * W[0] + .3f * W[1] + .55f * (W[2] + W[3]) : 0f));
            SE.Runtime.Military.UnitRenderer.ContactStrength = BContact[look] * Mathf.Lerp(1f, .7f, overcast) * Mathf.Lerp(1f, .8f, W[3]) * Mathf.Lerp(1f, .7f, night);
            // a soft frame close in (the battlefield view), almost none at strategic zoom where the edges matter
            vignette.intensity.Override(Mathf.Lerp(.15f, .05f, Mathf.InverseLerp(4f, 60f, camDistance)) + Storm * .04f + night * .1f + gloom * .04f);
            UpdateDepthOfField(camDistance, eyeOffset);
            UpdateAmbientOcclusion(camDistance, eyeOffset);
            // sun shafts (world round 3, Ultra): beams through cloud gaps and past ridges and buildings in the low views
            if (shaftsAllowed && sun != null && !SE.Runtime.PerfFlags.OffShafts)
            {
                shafts ??= new SunShafts();
                float elevation = Mathf.Asin(Mathf.Clamp(-sun.transform.forward.y, -1f, 1f)) * Mathf.Rad2Deg;
                shafts.Draw(cam, DepthAvailable, .28f * ShaftBoost * BShafts[look] * T(TShafts) * Mathf.Clamp01(1f - overcast * 1.1f) * Dim * (1f - night) * (1f - .5f * gloom), elevation, camDistance, BShaftHaze[look]);
            }
            var windU = MapSpace.W(WindMap);
            // Cloud fields drift by an integrated offset (wind x time would jump whenever the wind changed);
            // shadows on the land, the volumetric cumulus and the shroud all read the same offset.
            cloudDrift += new Vector2(windU.x, windU.z) * (dt * .02f);
            if (cloudDrift.sqrMagnitude > 1e6f) cloudDrift = Vector2.zero;
            // w (R2): the biome's floor of drifting fair-weather cloud, so low cloud shadows cross the land even in clear weather
            Shader.SetGlobalVector(CloudsId, new Vector4(Mathf.Clamp01(Cloud), cloudDrift.x, cloudDrift.y, biomeGrade && UltraPreset && !PerfFlags.OffClouds ? BCloudFloor[look] * Mathf.Clamp01(VisualIntensity) * (1f - .55f * springK) : 0f));   // 2026-12-19 perf: the clear-weather cloud deck (StormSky over most of the view) on Ultra only
            Shader.SetGlobalVector(WindId, new Vector4(windU.x, windU.z, math.length(WindMap), Gust));
            Shader.SetGlobalFloat(RainId, Rain);
            // regional wetness is in the ground field; the camera's rain wets everything only up close, where it is falling on the view
            Shader.SetGlobalFloat(WetId, Wet * 0.5f * (RegionalWeather ? Mathf.Clamp01(1f - (camDistance - 15f) / 50f) : 1f));
            if (world != null && groundWorld != world) { groundWorld = world; groundAt = world.GroundHeight; }
            // ground fog banks (SECommon SE_FogBank): the layer's ceiling follows the ground at the view, eased so it
            // does not jump while panning over ridges; the fog then fills what lies below it (valleys, river bottoms)
            if (groundAt != null && world != null && world.Ready)
            {
                float groundY = groundAt(focusMap.x, focusMap.z);
                fogBankY = fogBankInit ? Mathf.Lerp(fogBankY, groundY, 1f - Mathf.Exp(-dt * .35f)) : groundY;
                fogBankInit = true;
            }
            Shader.SetGlobalVector(FogBankId, new Vector4(fogBankY + .35f, 1.1f + Fog * .9f, RegionalWeather ? Mathf.Clamp01(VisualIntensity) : 0f, 0f));
            // R2: standing valley mist over the map's low ground (thicker on cool, damp biomes; none in the desert)
            if (biomeGrade) UpdateValley(world, time);
            Shader.SetGlobalVector(ValleyId, new Vector4(valleyY, .55f, biomeGrade ? Mathf.Clamp01(BValleyMist[look] * T(TMist) * (1f - .6f * springK)) : 0f, 0f));
            // Rain and snow (weather pass, 2026-12-12): with the regional weather the drops are drawn on the GPU under the
            // rain cells (Precipitation); the effects pool only adds splash rings close in. Without it, the CPU streaks.
            bool ready = world != null && world.Ready;
            if (RegionalWeather && ready)
            {
                if (camDistance <= Precipitation.MaxZoom)
                {
                    float near = Mathf.Max(Rain, Storm * .8f, PrecipitationNear(focusMap, Precipitation.Reach(camDistance)));
                    precipitation.Draw(focusMap, fogBankY, camDistance, near, VisualIntensity, dt);
                }
                // splash rings only where they read (close and battle zoom), thinning out by zoom 22
                if (fx != null && Rain > 0.05f && Cold < .5f && camDistance < 22f && VisualIntensity > 0.01f)
                    fx.Rain(focusMap, Rain * VisualIntensity * Mathf.Clamp01((22f - camDistance) / 10f), WindMap, groundAt, Mathf.Clamp(camDistance * 0.55f, 1.5f, 12f), true);
            }
            else if (fx != null && Rain > 0.05f && camDistance < 40f && ready && VisualIntensity > 0.01f)
                fx.Rain(focusMap, Rain * VisualIntensity * Mathf.Lerp(1f, 0.3f, camDistance / 140f), WindMap, groundAt, Mathf.Clamp(camDistance * 0.55f, 4f, 30f));
        }

        readonly Precipitation precipitation = new Precipitation();

        /// <summary>The strongest rain or storm at the corners of the precipitation box (map coordinates), so a rain
        /// curtain at the edge of the view is drawn even while the focus itself is dry.</summary>
        static float PrecipitationNear(float3 focusMap, float half)
        {
            var f = WeatherField.Current;
            if (f == null || !f.Active) return 0f;
            float best = 0f;
            for (int k = 0; k < 4; k++)
            {
                float x = focusMap.x + ((k & 1) == 0 ? -half : half), z = focusMap.z + ((k & 2) == 0 ? -half : half);
                best = Mathf.Max(best, f.Sample(WeatherField.Channel.Rain, x, z), f.Sample(WeatherField.Channel.Storm, x, z) * .8f);
            }
            return best;
        }

        // URP measures the shadow distance from the real eye. The quality preset's distance is kept as the
        // base (re-read whenever something else sets it) and pushed back by the telephoto offset, so the
        // shadowed band still covers what the player sees; the base is restored on exit (the asset is shared).
        float shadowBase = -1f, shadowSet = -1f;
        void FollowShadowDistance(float eyeOffset, float camDistance)
        {
            var urp = GraphicsSettings.currentRenderPipeline as UniversalRenderPipelineAsset;
            if (urp == null) return;
            if (shadowBase < 0 || Mathf.Abs(urp.shadowDistance - shadowSet) > .01f)
            {
                if (shadowBase < 0) Application.quitting += RestoreShadowDistance;
                shadowBase = urp.shadowDistance;
            }
            shadowSet = shadowBase + eyeOffset;
            if (Mathf.Abs(urp.shadowDistance - shadowSet) > .5f) urp.shadowDistance = shadowSet;
            else shadowSet = urp.shadowDistance;
            FollowCascadeSplits(urp, eyeOffset, camDistance);
        }

        // Client Phase 3 (client-perf): URP splits the cascades as fractions of the whole shadow distance, measured from the
        // real eye. With the telephoto camera standing EyeOffset back (about 78 units at strategic zoom), the near cascade
        // (0.25 of 208) ended before the first visible ground, so one cascade did all the work at half the resolution. The
        // splits are now the asset's fractions of the shadowed band past the offset. -perf-legacy cascades keeps the asset's.
        static readonly Vector3 Base4Split = new Vector3(.067f, .2f, .467f);
        const float Base2Split = .25f;
        //
        // Shadow pass (2026-12-23): close in, the near cascade is also fitted to the ground in view. On the High preset (two
        // cascades) its end stood ~33 units from the eye at every zoom, so at the battlefield camera (eye ~2.4 units from the
        // focus) one shadow texel covered ~30 screen pixels: a soldier's sun shadow was a soft blob whose filter showed
        // horizontal texel bands crawling as the men moved. The near cascade now ends at most 2.5 eye distances (+3) from
        // the eye, and the 4-cascade splits are capped at 1x / 3x / 8x that, so close views get 3-4x finer shadow texels.
        // Further out the cap is past the asset's split and changes nothing. -perf-off tightcascade keeps the old splits.
        float cascadeOffset = -1f, cascadeCap = -1f;
        void FollowCascadeSplits(UniversalRenderPipelineAsset urp, float eyeOffset, float camDistance)
        {
            if (SE.Runtime.PerfFlags.LegacyCascades || shadowBase <= 0f) return;
            float cap = SE.Runtime.PerfFlags.OffTightCascade ? 1e6f : (eyeOffset + camDistance) * 2.5f + 3f;
            if (Mathf.Abs(eyeOffset - cascadeOffset) < .25f && Mathf.Abs(cap - cascadeCap) < Mathf.Max(.25f, cap * .04f)) return;
            cascadeOffset = eyeOffset; cascadeCap = cap;
            float total = shadowBase + eyeOffset;
            // a split given as a distance from the eye, as a fraction of the shadowed distance
            float F(float d) => Mathf.Clamp(d / total, .01f, .99f);
            float D(float s) => eyeOffset + s * shadowBase;
            urp.cascade2Split = F(Mathf.Min(D(Base2Split), cap));
            float a = F(Mathf.Min(D(Base4Split.x), cap));
            float b = Mathf.Max(F(Mathf.Min(D(Base4Split.y), cap * 3f)), a + .01f);
            float c = Mathf.Max(F(Mathf.Min(D(Base4Split.z), cap * 8f)), b + .01f);
            urp.cascade4Split = new Vector3(a, Mathf.Min(b, .98f), Mathf.Min(c, .99f));
        }

        void RestoreShadowDistance()
        {
            var urp = GraphicsSettings.currentRenderPipeline as UniversalRenderPipelineAsset;
            if (urp != null && shadowBase > 0) urp.shadowDistance = shadowBase;
        }

        // ------------------------------------------------------------------ quality-scaled screen effects
        int aoTier = 1;
        bool dofAllowed = true;
        /// <summary>Body cam 2026-12-23: a unit's point of view is shown (a small sensor: everything in focus).</summary>
        public static bool NoDepthOfField;
        int shadowTier = 2;

        /// <summary>
        /// Graphics settings (GameBootstrap.ApplyQuality): ambient occlusion 0 off / 1 half resolution, 4 samples /
        /// 2 full resolution, 8 samples; depth of field in the close view; the sun's soft-shadow filter (High on the
        /// High shadow setting, the pipeline's Medium otherwise).
        /// </summary>
        public void ApplyQuality(int ambientOcclusion, bool depthOfField, int shadows)
        {
            aoTier = Mathf.Clamp(ambientOcclusion, 0, 2);
            dofAllowed = depthOfField;
            shadowTier = shadows;
            shaftsAllowed = UltraPreset = SE.Runtime.App.GameSettings.GraphicsPreset == "ultra";
            aoApplied = -1;   // re-apply the tier on the next update
            var light = sun != null ? sun.GetUniversalAdditionalLightData() : null;
            if (light != null) light.softShadowQuality = shadowTier >= 3 && !SE.Runtime.PerfFlags.OffSoftHigh ? SoftShadowQuality.High : SoftShadowQuality.UsePipelineSettings;
        }

        void UpdateDepthOfField(float camDistance, float eyeOffset)
        {
            // fades in below zoom 7 (the low battlefield camera is below 2.6): the blur starts a little behind the
            // focus and reaches full strength several zooms further back, so the ground at the focus stays sharp
            float k = dofAllowed && !NoDepthOfField && !cam.orthographic ? Mathf.InverseLerp(7f, 3f, camDistance) : 0f;
            if (k <= 0f)
            {
                if (dof.mode.value != DepthOfFieldMode.Off) dof.mode.Override(DepthOfFieldMode.Off);
                return;
            }
            float eye = camDistance + eyeOffset;
            float start = eye + camDistance * Mathf.Lerp(12f, .9f, k);
            if (dof.mode.value != DepthOfFieldMode.Gaussian) dof.mode.Override(DepthOfFieldMode.Gaussian);
            dof.gaussianStart.Override(start);
            dof.gaussianEnd.Override(start + camDistance * Mathf.Lerp(30f, 7f, k));
            dof.gaussianMaxRadius.Override(1f);
            dof.highQualitySampling.Override(aoTier >= 2);
        }

        // URP's SSAO renderer feature (SE_Renderer) keeps its settings internal; they are reached once by reflection
        // and written only when a value moves by a few percent (a zoom bucket), so nothing is allocated per frame.
        SunShafts shafts;
        bool shaftsAllowed;   // the Ultra preset (ApplyQuality)
        /// <summary>The Ultra preset is active (set by ApplyQuality): sun shafts, and the full-resolution shroud (Shroud.cs).</summary>
        public static bool UltraPreset { get; private set; }
        ScreenSpaceAmbientOcclusion[] aoFeatures;
        object[] aoSettings;
        System.Reflection.FieldInfo aoRadius, aoFalloff, aoIntensity, aoDownsample, aoSamples, aoMethod, aoBlur;
        int aoApplied = -1;
        /// <summary>The camera depth texture exists this frame (the shroud asks for it; ambient occlusion copies it): soft particles can use it.</summary>
        public bool DepthAvailable => NeedsDepth || (aoFeatures != null && aoActive && aoTier > 0);
        float aoShownRadius = -1f, aoShownFalloff = -1f, aoShownIntensity = -1f;
        bool aoActive = true, aoLooked;

        void FindAmbientOcclusion()
        {
            aoLooked = true;
            try
            {
                aoFeatures = Resources.FindObjectsOfTypeAll<ScreenSpaceAmbientOcclusion>();
                if (aoFeatures == null || aoFeatures.Length == 0) { aoFeatures = null; return; }
                aoActive = aoFeatures[0].isActive;
                const System.Reflection.BindingFlags F = System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Public;
                var settingsField = typeof(ScreenSpaceAmbientOcclusion).GetField("m_Settings", F);
                if (settingsField == null) return;
                aoSettings = new object[aoFeatures.Length];
                for (int i = 0; i < aoFeatures.Length; i++) aoSettings[i] = settingsField.GetValue(aoFeatures[i]);
                var t = settingsField.FieldType;
                aoRadius = t.GetField("Radius", F); aoFalloff = t.GetField("Falloff", F); aoIntensity = t.GetField("Intensity", F);
                aoDownsample = t.GetField("Downsample", F); aoSamples = t.GetField("Samples", F);
                aoMethod = t.GetField("AOMethod", F); aoBlur = t.GetField("BlurQuality", F);
                if (SE.Runtime.Rendering.GrassField.Supported) GroundAmbientOcclusion(Resources.Load<Shader>("Shaders/GroundedAO"), F);
            }
            catch (Exception e) { Debug.LogWarning("Ambient occlusion settings unavailable: " + e.Message); aoSettings = null; }
        }

        /// <summary>fb/grassfix: the occlusion takes the GPU grass as the ground under it (GroundedAO.shader); null puts URP's own
        /// shader back. The feature makes its material again from the shader it holds.</summary>
        void GroundAmbientOcclusion(Shader shader, System.Reflection.BindingFlags F)
        {
            var shaderField = typeof(ScreenSpaceAmbientOcclusion).GetField("m_Shader", F);
            var materialField = typeof(ScreenSpaceAmbientOcclusion).GetField("m_Material", F);
            if (shaderField == null || materialField == null || (shader != null && !shader.isSupported)) { if (shader != null) Debug.LogWarning("Shattered Empires: the grass-aware ambient occlusion is unavailable; URP's own stays"); return; }
            foreach (var f in aoFeatures)
            {
                if (f == null) continue;
                shaderField.SetValue(f, shader);
                var old = materialField.GetValue(f) as Material;
                materialField.SetValue(f, null);
                if (old != null) UnityEngine.Rendering.CoreUtils.Destroy(old);
            }
            aoGrounded = shader != null;
        }
        bool aoGrounded;

        void SetAo(System.Reflection.FieldInfo f, object value)
        {
            if (f == null || aoSettings == null) return;
            for (int i = 0; i < aoSettings.Length; i++) if (aoSettings[i] != null) f.SetValue(aoSettings[i], value);
        }

        void UpdateAmbientOcclusion(float camDistance, float eyeOffset)
        {
            if (!aoLooked) FindAmbientOcclusion();
            if (aoFeatures == null) return;
            // Half-precision depth in URP's SSAO cannot resolve contact detail once the telephoto eye is hundreds of
            // units away, and the shade is a few pixels wide there anyway: off beyond zoom 95 (that also saves its cost).
            bool active = aoTier > 0 && camDistance < 95f && !SE.Runtime.PerfFlags.OffSsao;
            if (active != aoActive)
            {
                aoActive = active;
                for (int i = 0; i < aoFeatures.Length; i++) if (aoFeatures[i] != null) aoFeatures[i].SetActive(active);
            }
            if (!active || aoSettings == null) return;
            if (aoApplied != aoTier)
            {
                aoApplied = aoTier;
                SetAo(aoDownsample, aoTier < 2);
                if (aoSamples != null) SetAo(aoSamples, Enum.ToObject(aoSamples.FieldType, aoTier >= 2 ? 1 : 2));   // Medium (8) : Low (4)
                // grain fix (2026-12-22, "grainy up close"): the renderer's blue-noise SSAO is re-seeded every frame, and with
                // 4 samples, a medium blur and the wider vehicle-sized radius it crawled over the ground near the camera as a
                // fine grain. Interleaved gradient noise is a fixed screen pattern the high-quality (bilateral, two pass)
                // blur removes, so the shade is smooth and still. -perf-off aofix restores the old pair.
                bool fix = !SE.Runtime.PerfFlags.OffAoFix;
                if (aoMethod != null) SetAo(aoMethod, Enum.ToObject(aoMethod.FieldType, fix ? 1 : 0));   // InterleavedGradient : BlueNoise
                if (aoBlur != null) SetAo(aoBlur, Enum.ToObject(aoBlur.FieldType, fix ? 0 : 1));         // High : Medium
                aoShownRadius = aoShownFalloff = aoShownIntensity = -1f;
            }
            // lighting pass (2026-12-22): tuned for the top-down camera, the radius about a vehicle's size (a hull's
            // width close in, growing slowly so the foot of a building block still darkens at operational zoom; it was
            // .03 close in, a few pixels of edge darkening), at a moderate strength
            float radius = Mathf.Clamp(.14f + camDistance * .004f, .14f, .45f);
            float eye = camDistance + eyeOffset;
            float falloff = eye * 4f + 20f;   // URP fades AO linearly with depth: the focus keeps ~3/4 of it
            float intensity = Mathf.Lerp(.68f, .5f, Mathf.InverseLerp(10f, 95f, camDistance));
            if (Mathf.Abs(radius - aoShownRadius) > aoShownRadius * .06f) { aoShownRadius = radius; SetAo(aoRadius, radius); }
            if (Mathf.Abs(falloff - aoShownFalloff) > aoShownFalloff * .08f) { aoShownFalloff = falloff; SetAo(aoFalloff, falloff); }
            if (Mathf.Abs(intensity - aoShownIntensity) > .03f) { aoShownIntensity = intensity; SetAo(aoIntensity, intensity); }
        }

        /// <summary>The renderer asset is shared (and saved in the editor): put back what SE_Renderer.asset holds.</summary>
        void RestoreAmbientOcclusion()
        {
            if (aoFeatures == null) return;
            for (int i = 0; i < aoFeatures.Length; i++) if (aoFeatures[i] != null) aoFeatures[i].SetActive(true);
            SetAo(aoRadius, .12f); SetAo(aoFalloff, 400f); SetAo(aoIntensity, .85f); SetAo(aoDownsample, true);
            if (aoMethod != null) SetAo(aoMethod, Enum.ToObject(aoMethod.FieldType, 0));
            if (aoBlur != null) SetAo(aoBlur, Enum.ToObject(aoBlur.FieldType, 1));
            if (aoSamples != null) SetAo(aoSamples, Enum.ToObject(aoSamples.FieldType, 2));
            if (aoGrounded) GroundAmbientOcclusion(null, System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Public);
        }

        public void Dispose()
        {
            RestoreShadowDistance();
            RestoreAmbientOcclusion();
            precipitation.Dispose();
            shafts?.Dispose();
            if (volume != null) UnityEngine.Object.Destroy(volume.gameObject);
            if (profile != null) UnityEngine.Object.Destroy(profile);
        }
    }
}
