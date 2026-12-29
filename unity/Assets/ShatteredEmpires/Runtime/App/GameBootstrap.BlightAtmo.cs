using SE.Runtime.Horde;
using Unity.Mathematics;
using UnityEngine;

namespace SE.Runtime.App
{
    /// <summary>
    /// Round 3 "Blight look", part B (blightatmo 2026-12-22): the Blight's atmosphere, its telegraph extras and its sound.
    /// <list type="bullet">
    /// <item><b>Blight weather</b>: the sky darkens and sickens with the wave (Atmosphere.BlightSky), eases back in the
    /// breather and closes in again before the next wave; spore haze drifts over the slick near the view; the light dims
    /// over a dense mass (Atmosphere.MassShade).</item>
    /// <item><b>Night waves</b> (server hordeDirector.nightFor, wire 'nt'): dusk falls over the last 30 s of the breather,
    /// the wave is fought in the dark (Atmosphere.Night) under illumination flares (BlightNight) with muzzle flashes lit,
    /// and dawn comes back in the next breather.</item>
    /// <item><b>Corruption of the land</b> (MireCorruption): ground and trees under long-held slick turn grey and dead.</item>
    /// <item><b>A big wave's arrival</b> (a surge or the finale, wire 'boss'): the sky closes in over the last 25 s, a low
    /// drone rises, and 12 s out a distant horn and a rumble roll in, with a tremor.</item>
    /// <item><b>Sound</b>: a front under heavy fire gets layered gunfire and screams from the mass; big explosions in the
    /// mass burst wet and crack; the tension bed and the drone fall silent in the breather.</item>
    /// </list>
    /// All of it is idle outside a Blight match. Switches: -perf-off blightsky, sporehaze, corruption, nightlights, blightaudio.
    /// </summary>
    public sealed partial class GameBootstrap
    {
        MireCorruption mireCorruption;
        BlightNight blightNight;
        float nightBlend, arrivalBlend, massShade, massShadeAt, hazeBudget, hazeQualityAt;
        int hazeRate;
        int arrivalCued = -1;
        // the front's fire near the view: a leaky count of the shots (time constant FrontTau), the last few muzzles and aims
        const float FrontTau = 1.5f;
        float frontHeat, frontGunAt, frontScreamAt, nightFlashAt, splatAt;
        readonly float3[] frontFrom = new float3[12], frontTo = new float3[12];
        int frontCount, frontNext;
        /// <summary>Captures (-fb-shots): force the night (0..1) or a big wave's arrival (0..1) regardless of the phase; -1 off.</summary>
        float fbForceNight = -1f, fbForceArrival = -1f;
        /// <summary>Captures: the slick and its creatures are not drawn (the corrupted ground under them shows).</summary>
        bool fbHideMire;
        System.Func<float, float, float> blightGround;
        object blightGroundOf;

        /// <summary>The gloom HordeMood eases toward: by the wave's pressure in a wave, eased back in the breather and closing in
        /// over its last 20 s, all the way before a big wave. An Outbreak (a side show) stays lighter.</summary>
        float BlightGloomTarget(float pressure)
        {
            var s = hordeState;
            if (s.IsOutbreak) return .2f + .3f * pressure;
            if (SE.Runtime.PerfFlags.OffBlightSky || s.Phase == HordeState.Wave) return .55f + .45f * pressure;
            float closing = 1f - Mathf.Clamp01((s.Countdown - 2f) / 20f);
            return Mathf.Max(.3f + .25f * closing, ArrivalTarget());
        }

        /// <summary>A big wave's approach 0..1 over the last 25 s of the breather (a surge with the Worm, or the finale).</summary>
        float ArrivalTarget()
        {
            if (fbForceArrival >= 0f) return fbForceArrival;
            var s = hordeState;
            bool between = s.Phase == HordeState.Prep || s.Phase == HordeState.Breather;
            return between && s.BossNext && !s.IsOutbreak ? 1f - Mathf.Clamp01((s.Countdown - 2f) / 25f) : 0f;
        }

        /// <summary>The night 0..1 a night wave wants now: dusk over the last 30 s of the breather, dark through the wave.</summary>
        float NightTarget()
        {
            if (fbForceNight >= 0f) return fbForceNight;
            var s = hordeState;
            if (!s.NightNext || s.IsOutbreak) return 0f;
            if (s.Phase == HordeState.Wave) return 1f;
            return s.Phase == HordeState.Prep || s.Phase == HordeState.Breather ? 1f - Mathf.Clamp01((s.Countdown - 3f) / 30f) : 0f;
        }

        /// <summary>
        /// After HordeMood (which eased its blend and set the dim and the tints): the Blight sky, the night and the mass's
        /// shade on the atmosphere, the spore haze, the corruption, the flares. <paramref name="on"/> false outside a Blight match.
        /// </summary>
        void BlightAtmoFrame(bool on, float dt)
        {
            if (atmosphere == null || rts == null) return;
            bool sky = on && !SE.Runtime.PerfFlags.OffBlightSky;
            nightBlend = Mathf.MoveTowards(nightBlend, sky ? NightTarget() : 0f, dt * (on ? .1f : .5f));
            arrivalBlend = Mathf.MoveTowards(arrivalBlend, sky ? ArrivalTarget() : 0f, dt * .15f);
            if (hordeMoodBlend <= 0f && nightBlend <= 0f && arrivalBlend <= 0f)
            {
                if (atmosphere.BlightSky != 0f || atmosphere.Night != 0f || atmosphere.MassShade != 0f) { atmosphere.BlightSky = atmosphere.Night = atmosphere.MassShade = atmosphere.FlareLight = 0f; }
                if (!on) return;
            }
            atmosphere.BlightSky = sky ? Mathf.Clamp01(hordeMoodBlend * .75f + arrivalBlend * .45f) : 0f;
            atmosphere.Night = nightBlend;
            if (hordeMoodSaved) atmosphere.Dim *= 1f - .32f * arrivalBlend;   // HordeMood set Dim from its saved value this frame
            if (!on) { atmosphere.MassShade = massShade = Mathf.MoveTowards(massShade, 0f, dt); atmosphere.FlareLight = 0f; blightNight?.Clear(); return; }
            var world = session.World;
            if (world == null || !world.Ready) return;
            if (!ReferenceEquals(blightGroundOf, world)) { blightGroundOf = world; blightGround = world.GroundHeight; }   // one delegate per map, not per frame
            var f = hordeState.IsMire ? hordeState.Mire : null;
            // the mass's shade at the view (4 Hz): the share of thick slick round the focus, close in only
            if (time >= massShadeAt)
            {
                massShadeAt = time + .25f;
                float want = 0f;
                if (sky && f != null && f.HasMass && rts.Distance < 60f)
                {
                    int thick = 0, n = 0;
                    float r = Mathf.Clamp(rts.Distance * .25f, 1.5f, 6f);
                    for (int k = 0; k < 13; k++)
                    {
                        float a = k * 2.39996f, rr = k == 0 ? 0f : r * Mathf.Sqrt(k / 12f);
                        int t = world.Grid.TileAt(rts.Focus.x + Mathf.Cos(a) * rr, rts.Focus.z + Mathf.Sin(a) * rr);
                        n++;
                        if (t >= 0 && t < f.N && f.CreaturesOf(f.Q[t]) >= f.Fuse) thick++;
                    }
                    want = thick / (float)n * (1f - Mathf.Clamp01((rts.Distance - 20f) / 40f));
                }
                massShade = Mathf.Lerp(massShade, want, .35f);
            }
            atmosphere.MassShade = massShade;
            if (f != null) SporeHaze(f, world, dt);
            // night lights: the flares over the front nearest the view (toward the view, where the line is)
            if (!SE.Runtime.PerfFlags.OffNightLights && (nightBlend > 0f || blightNight != null))
            {
                blightNight ??= new BlightNight();
                float3? front = null;
                float best = Mathf.Max(30f, rts.Distance * 1.6f);
                best *= best;
                foreach (var t in hordeState.Threats)
                {
                    float dx = world.Grid.DxWrap(rts.Focus.x, t.X), dz = t.Z - rts.Focus.z, d = dx * dx + dz * dz;
                    if (d < best) { best = d; front = new float3(rts.Focus.x + dx * .7f, 0, rts.Focus.z + dz * .7f); }
                }
                string preset = GameSettings.GraphicsPreset;
                blightNight.Update(fx, nightBlend, hordeState.Phase == HordeState.Wave, front, fx.Wind, blightGround, new float3(rts.Focus.x, 0, rts.Focus.z), rts.Distance, time, dt, preset == "low" ? 1 : preset == "medium" ? 2 : BlightNight.MaxFlares);
                // the strongest flare near the view steers the main light: long shadows that swing with it (not on Low)
                atmosphere.FlareLight = preset == "low" ? 0f : blightNight.LightAmount;
                atmosphere.FlareLightDir = blightNight.LightDir;
            }
        }

        /// <summary>
        /// Spore haze: slow, wide, faint puffs drifting off the thick slick near the view, more of them as the gloom deepens.
        /// From the shared particle ring (a few a second; none on the Low preset or at strategic zoom).
        /// </summary>
        void SporeHaze(MireField f, SE.Core.World.WorldModel world, float dt)
        {
            if (SE.Runtime.PerfFlags.OffSporeHaze || !f.HasMass || rts.Distance > 90f) { hazeBudget = 0f; return; }
            if (time >= hazeQualityAt)
            {
                hazeQualityAt = time + 3f;
                string preset = GameSettings.GraphicsPreset;
                hazeRate = preset == "low" ? 0 : preset == "medium" ? 6 : 12;
            }
            if (hazeRate == 0) return;
            hazeBudget = Mathf.Min(4f, hazeBudget + dt * hazeRate * (.5f + hordeMoodBlend + nightBlend * .3f));
            float reach = Mathf.Clamp(rts.Distance * 1.1f, 6f, 45f), fuse = Mathf.Max(1f, f.Fuse);
            float size = Mathf.Clamp(rts.Distance * .07f, .45f, 2.4f), alpha = Mathf.Lerp(.17f, .1f, Mathf.Clamp01(rts.Distance / 80f));
            var g = world.Grid;
            var drift = new float3(atmosphere.WindMap.x, 0, atmosphere.WindMap.z) * .03f;
            while (hazeBudget >= 1f)
            {
                hazeBudget -= 1f;
                for (int tries = 0; tries < 6; tries++)
                {
                    int t = f.Active[UnityEngine.Random.Range(0, f.ActiveCount)];
                    if (f.CreaturesOf(f.Q[t]) < fuse) continue;
                    float x = g.NearX(g.CenterX(t), rts.Focus.x) + UnityEngine.Random.Range(-.8f, .8f), z = g.CenterZ(t) + UnityEngine.Random.Range(-.8f, .8f);
                    float dx = x - rts.Focus.x, dz = z - rts.Focus.z;
                    if (dx * dx + dz * dz > reach * reach) continue;
                    fx.SporeHaze(new float3(x, world.GroundHeight(x, z) + f.PileMetres(t, 1f) / SE.Runtime.Rendering.WorldScale.MetresPerUnit + UnityEngine.Random.Range(.06f, .3f), z), size, alpha, drift);
                    break;
                }
            }
        }

        /// <summary>The Mire's field each frame (PresentMire): the corruption of the land under it.</summary>
        void CorruptionFrame(MireField f, float dt)
        {
            mireCorruption ??= new MireCorruption();
            if (!wildsRead && f.N > 0)
            {
                // blightmaps (2026-12-29): a generated Blight world's wilds (server defs.BLIGHT_WILDS: two hexes a byte, 0..15)
                wildsRead = true;
                var wilds = DecodeWilds(session?.Welcome?.Defs?["BLIGHT_WILDS"], f.N);
                mireCorruption.SetFloor(wilds);
                if (wilds != null) { int lit = 0; foreach (byte b in wilds) if (b > 0) lit++; Debug.Log($"Blight wilds: {lit} of {f.N} hexes"); }
            }
            mireCorruption.AfterOnly = MireBodies.CrowdOn;   // fb/tidemass: no stain under the crowd itself, a faint grey where it has been
            mireCorruption.Update(f, dt, !SE.Runtime.PerfFlags.OffCorruption);
        }

        /// <summary>
        /// The shared events in a Blight match that are not the Blight's own (HordeEvents): a front's fire near the view
        /// (counted for the heavy-fire layers, lit at night) and blasts in the mass (a wet burst and cracks, on the blast).
        /// </summary>
        void BlightAtmoEvent(SE.Core.Protocol.CombatEvent e, SE.Core.World.WorldModel world)
        {
            if (e.Kind == "fire")
            {
                if (hordeState.Phase != HordeState.Wave || !e.HasDestination) return;
                var muzzle = EventPoint(e, true, .06f);
                float hear = Mathf.Max(25f, rts.Distance * 1.5f);
                float dx = world.Grid.DxWrap(rts.Focus.x, muzzle.x), dz = muzzle.z - rts.Focus.z;
                if (dx * dx + dz * dz > hear * hear) return;
                frontHeat += 1f;
                frontFrom[frontNext] = muzzle;
                frontTo[frontNext] = new float3(e.Destination.X, world.GroundHeight(e.Destination.X, e.Destination.Z), e.Destination.Z);
                frontNext = (frontNext + 1) % frontFrom.Length; frontCount = Mathf.Min(frontCount + 1, frontFrom.Length);
                // a night wave: muzzle flashes light the ground round them (a few a second, from the pooled combat lights)
                if (nightBlend > .3f && !SE.Runtime.PerfFlags.OffNightLights && time >= nightFlashAt && Near(muzzle, Mathf.Max(40f, rts.Distance * 2f)))
                {
                    nightFlashAt = time + .08f;
                    fx.NightFlash(muzzle, 1.1f * nightBlend, .55f + .25f * nightBlend);
                }
                return;
            }
            if (e.Kind == "impact" && hordeState.IsMire && !SE.Runtime.PerfFlags.OffBlightAudio && e.HasDestination && e.Radius >= .2f && time >= splatAt)
            {
                var f = hordeState.Mire;
                int t = world.Grid.TileAt(e.Destination.X, e.Destination.Z);
                if (t < 0 || t >= f.N || f.CreaturesOf(f.Q[t]) < f.Fuse * .4f) return;
                var p = new float3(e.Destination.X, world.GroundHeight(e.Destination.X, e.Destination.Z), e.Destination.Z);
                if (!Near(p, Mathf.Max(60f, rts.Distance * 3f))) return;
                splatAt = time + .12f;
                float big = Mathf.Clamp01(e.Radius / .8f);
                // the blast's crack, then the mass bursts wet and its shells crack as the bodies come down
                audioDirector?.Play("blight_splat", p, .65f + .35f * big, 4f + 3f * big, 2, rts.Distance, .02f);
                int cracks = 1 + Mathf.RoundToInt(big * 2f);
                for (int k = 0; k < cracks; k++)
                    audioDirector?.Play("blight_wet", p + new float3(UnityEngine.Random.Range(-.3f, .3f), 0, UnityEngine.Random.Range(-.3f, .3f)), .6f + .2f * big, 2.5f, 1, rts.Distance, .1f + k * .11f + UnityEngine.Random.Range(0f, .05f));
            }
        }

        /// <summary>
        /// The front's sound per frame: under heavy fire near the view, extra gunfire layers from the recent muzzles and
        /// screams from the mass they hit, both thickening with the rate of fire (from about 8 shots a second near the view).
        /// </summary>
        void FrontAudio(float dt)
        {
            frontHeat *= Mathf.Exp(-dt / FrontTau);
            if (audioDirector == null || SE.Runtime.PerfFlags.OffBlightAudio || frontCount == 0 || hordeState.Phase != HordeState.Wave || hordeOver) return;
            float rate = frontHeat / FrontTau, heavy = Mathf.Clamp01((rate - 8f) / 30f);
            if (heavy <= .02f) return;
            if (time >= frontGunAt)
            {
                frontGunAt = time + 1f / (2f + 10f * heavy) * UnityEngine.Random.Range(.6f, 1.4f);
                int i = UnityEngine.Random.Range(0, frontCount);
                var at = frontFrom[i] + new float3(UnityEngine.Random.Range(-.25f, .25f), 0, UnityEngine.Random.Range(-.25f, .25f));
                audioDirector.Play(UnityEngine.Random.value < .55f ? "mg" : "rifle", at, .45f + .45f * heavy, 3f, 0, rts.Distance, UnityEngine.Random.Range(0f, .08f));
            }
            if (time >= frontScreamAt)
            {
                frontScreamAt = time + 1f / (.5f + 2.5f * heavy) * UnityEngine.Random.Range(.6f, 1.4f);
                int i = UnityEngine.Random.Range(0, frontCount);
                var at = frontTo[i] + new float3(UnityEngine.Random.Range(-.4f, .4f), 0, UnityEngine.Random.Range(-.4f, .4f));
                audioDirector.Play("blight_growl", at, .3f + .35f * heavy, 4f, 1, rts.Distance);   // tidemass: a growl at the front, no screech
            }
        }

        /// <summary>
        /// A big wave's approach, once per wave (HordeWaveCues): 12 s out, a distant horn and a rumble from the ground, with a
        /// tremor. The drone (HordeSound) has been rising since 30 s out.
        /// </summary>
        void ArrivalCue()
        {
            var s = hordeState;
            bool between = s.Phase == HordeState.Prep || s.Phase == HordeState.Breather;
            if (!between || !s.BossNext || s.IsOutbreak || s.Countdown > 12 || s.Countdown <= 0 || arrivalCued == s.WaveNo + 1) return;
            arrivalCued = s.WaveNo + 1;
            if (SE.Runtime.PerfFlags.OffBlightAudio) return;
            hordeAudio?.Arrival(GameSettings.ReducedMotion ? .75f : 1f);
            fx.Shake = Mathf.Max(fx.Shake, GameSettings.ReducedMotion ? .03f : .12f);
        }

        /// <summary>The drone's level: rising over the last 30 s before a big wave, silent otherwise (and in every breather).</summary>
        float DroneTarget()
        {
            if (SE.Runtime.PerfFlags.OffBlightAudio) return 0f;
            if (fbForceArrival >= 0f) return fbForceArrival;
            var s = hordeState;
            bool between = s.Phase == HordeState.Prep || s.Phase == HordeState.Breather;
            return between && s.BossNext && !s.IsOutbreak ? 1f - Mathf.Clamp01((s.Countdown - 1f) / 30f) : 0f;
        }

        /// <summary>The tension bed falls silent in the breather (until its last 15 s, or a big wave's drone takes over).</summary>
        bool BedHushed()
        {
            var s = hordeState;
            bool between = s.Phase == HordeState.Prep || s.Phase == HordeState.Breather;
            return between && !s.IsOutbreak && s.Countdown > 15 && !SE.Runtime.PerfFlags.OffBlightAudio;
        }

        bool wildsRead;

        /// <summary>defs.BLIGHT_WILDS (base64, hex t in the low nibble of byte t/2 when t is even) as one byte a hex; null: none.</summary>
        static byte[] DecodeWilds(Newtonsoft.Json.Linq.JToken token, int n)
        {
            if (token == null || token.Type != Newtonsoft.Json.Linq.JTokenType.String) return null;
            byte[] packed;
            try { packed = System.Convert.FromBase64String((string)token); } catch (System.FormatException) { return null; }
            if (packed.Length < (n + 1) / 2) return null;
            var lv = new byte[n];
            for (int t = 0; t < n; t++) lv[t] = (byte)(((t & 1) == 0 ? packed[t >> 1] & 15 : packed[t >> 1] >> 4) * 17);
            return lv;
        }

        /// <summary>A new match (or none): no corruption, no flares, a clear sky, no queued cue.</summary>
        void ResetBlightAtmo()
        {
            mireCorruption?.Clear(); blightNight?.Clear(); wildsRead = false;
            nightBlend = arrivalBlend = massShade = 0f; arrivalCued = -1;
            frontHeat = 0f; frontCount = frontNext = 0; hazeBudget = 0f;
            if (atmosphere != null) atmosphere.BlightSky = atmosphere.Night = atmosphere.MassShade = atmosphere.FlareLight = 0f;
        }

        void DisposeBlightAtmo()
        {
            mireCorruption?.Dispose(); blightNight?.Dispose();
            mireCorruption = null; blightNight = null;
        }
    }
}
