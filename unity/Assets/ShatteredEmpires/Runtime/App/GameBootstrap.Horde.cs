using Newtonsoft.Json.Linq;
using SE.Core.Protocol;
using SE.Net;
using SE.Runtime.Horde;
using Unity.Mathematics;
using UnityEngine;

namespace SE.Runtime.App
{
    /// <summary>
    /// BLIGHT survival mode presentation (docs/gameplay-overhaul/HORDE_MODE.md): reads the snapshot's 'horde' block,
    /// draws the creatures and the corrupted ground (HordeRenderer), plays their effects and sounds from the event
    /// stream, darkens and sickens the light as the pressure rises, sounds the horn and shakes the camera when a wave
    /// starts, pings the minimap toward massing creatures, and shows the HUD and the defeat screen (HordeHud).
    /// Everything here is idle (and allocates nothing) in every other mode.
    /// </summary>
    public sealed partial class GameBootstrap
    {
        readonly HordeState hordeState = new HordeState();
        HordeRenderer hordeRenderer;
        HordeHud hordeHud;
        HordeAudio hordeAudio;
        HordeTelegraphs hordeTelegraphs;
        HordeMinimap hordeMinimap;
        GameConnection hordeNet;
        int hordeWave = -1, hordePhase = -1;
        float hordePingAt, hordeMoodBlend;
        bool hordeMoodSaved;
        float savedDim, savedTintAmount, savedHaze;
        Color savedTint, savedAmbient;

        void HordeMessage(ServerMessage m)
        {
            switch (m.T)
            {
                case "welcome": hordeState.Reset(); hordeWave = hordePhase = -1; hordeRenderer?.Clear(); hordeTelegraphs?.Clear(); break;
                case "s":
                    if (m.Raw?["horde"] is JObject h) hordeState.Apply(h, time);
                    break;
                case "over":
                    if (m.Raw?["winner"]?["horde"] is JObject run && hordeState.Active) { EnsureHorde(); hordeHud?.ShowDefeat(run, time); hordeAudio?.Silence(); }
                    break;
            }
        }

        void EnsureHorde()
        {
            hordeRenderer ??= new HordeRenderer();
            hordeTelegraphs ??= new HordeTelegraphs();
            hordeMinimap ??= new HordeMinimap(hordeState);
            if (hordeHud == null && uiDocument != null) hordeHud = new HordeHud(uiDocument.rootVisualElement);
            if (hordeAudio == null && audioDirector != null) hordeAudio = new HordeAudio();
        }

        /// <summary>Per frame, before the shared event pass (which clears this frame's events).</summary>
        void PresentHorde(float dt)
        {
            if (net != null && !ReferenceEquals(net, hordeNet)) { if (hordeNet != null) hordeNet.Message -= HordeMessage; hordeNet = net; net.Message += HordeMessage; }
            bool active = hordeState.Active && phase == Phase.Playing;
            if (!active)
            {
                if (hordeHud != null && hordeHud.Visible) hordeHud.SetVisible(false);
                hordeMinimap?.Attach(null, false);
                hordeAudio?.Update(0, 0, dt);
                HordeMood(0, dt);
                return;
            }
            EnsureHorde();
            var world = session.World;
            // blight-ui: the gates, masses and the Heart on the minimap; your team for the Versus chips
            hordeMinimap.Attach(hud?.Map, true);
            if (hordeHud != null) hordeHud.MyTeam = HordeMyTeam();
            HordeWaveCues();
            HordeEvents(world);
            float camX = SE.Runtime.Rendering.ViewLod.EyeOr(rts.Cam).x;
            hordeRenderer.Update(session.Units, world, hordeState, rts.Cam, camX, rts.Distance, time, dt);
            hordeTelegraphs.Update(world, time, hordeState);
            hordeHud?.Update(hordeState, time, p => rts.ToScreen(p), world.GroundHeight, new Vector2(rts.Focus.x, rts.Focus.z), rts.Distance);
            float pressure = hordeState.Pressure * (hordeState.IsOutbreak ? .45f : 1f);
            float musicMaster = audioDirector != null ? audioDirector.Master * Mathf.Max(.35f, audioDirector.MusicVolume * 1.5f) : 0;
            hordeAudio?.Update(pressure, musicMaster, dt);
            // the chorus: the sheer number of them, louder the closer the biggest mass is to the view
            float mass = hordeState.Live / Mathf.Max(60f, hordeState.Cap * .5f);
            if (hordeState.Threats.Count > 0)
            {
                var t0 = hordeState.Threats[0];
                float dx = t0.X - rts.Focus.x, dz = t0.Z - rts.Focus.z, d = Mathf.Sqrt(dx * dx + dz * dz);
                mass *= Mathf.Lerp(1f, .35f, Mathf.Clamp01((d - 8f) / 40f));
            }
            hordeAudio?.Chorus(mass, musicMaster, dt);
            HordeMood(pressure, dt);
            // minimap pings toward the largest masses (every few seconds during a wave)
            if (hordeState.Phase == HordeState.Wave && time > hordePingAt && hud?.Map != null && world.Ready)
            {
                hordePingAt = time + 3f;
                int n = 0;
                foreach (var t in hordeState.Threats) { if (n++ >= 3) break; hud.Map.Ping(world.Grid.TileAt(t.X, t.Z)); }
                foreach (var b in hordeState.Burrows) hud.Map.Ping(world.Grid.TileAt(b.x, b.y));
            }
            // Blight lane maps: the gate the next wave comes through, pinged through the last 15 s of the breather
            if ((hordeState.Phase == HordeState.Prep || hordeState.Phase == HordeState.Breather) && hordeState.Countdown <= 15 && time > hordePingAt && hud?.Map != null && world.Ready)
            {
                hordePingAt = time + 3f;
                foreach (var l in hordeState.Lanes) if (l.State == HordeState.LaneNext) hud.Map.Ping(world.Grid.TileAt(l.X, l.Z));
            }
        }

        void DrawHorde() { if (hordeState.Active && phase == Phase.Playing) { hordeRenderer?.Draw(); hordeTelegraphs?.Draw(); } }

        /// <summary>Wave start: the horn, a shake and the warning; a wave cleared: the relief.</summary>
        void HordeWaveCues()
        {
            var s = hordeState;
            if (hordeWave < 0) { hordeWave = s.WaveNo; hordePhase = s.Phase; return; }
            if (s.IsOutbreak)
            {
                // a side show: one warning when the outbreak begins, no wave horns
                if (s.WaveNo == 1 && hordeWave == 0) hordeHud?.Announce("BLIGHT OUTBREAK", "Hives have broken out of the ground. They attack whoever is nearest.", new Color(.85f, .75f, .3f), time, "THE GROUND SPLITS");
                hordeWave = s.WaveNo; hordePhase = s.Phase;
                return;
            }
            bool tide = s.FinalWave > 0 && s.WaveNo >= s.FinalWave;
            if (s.WaveNo > hordeWave && s.Phase == HordeState.Wave)
            {
                hordeAudio?.Horn(GameSettings.ReducedMotion ? .7f : 1f);
                fx.Shake = Mathf.Max(fx.Shake, GameSettings.ReducedMotion ? .05f : tide ? .45f : .3f);
                if (tide) hordeHud?.Announce("THE TIDE", "Every hive empties at once. Hold this and the line is yours.", new Color(.95f, .2f, .15f), time, "FINAL WAVE");
                else
                {
                    // lane maps: name the gate (the lane states arrive once a second, so fall back to the plain line)
                    string via = s.LaneNames(HordeState.LaneActive);
                    if (via.Length == 0) via = s.LaneNames(HordeState.LaneNext);
                    string sub = s.WaveNo % 5 == 0 ? "A Colossus walks with them." : s.WaveNo == 1 ? "They are coming. Hold the line." : $"{s.Total} of them. Hold the line.";
                    if (via.Length > 0) sub = s.WaveNo % 5 == 0 ? $"A Colossus comes through {via}." : $"{s.Total} of them, through {via}.";
                    hordeHud?.Announce(s.FinalWave > 0 ? $"WAVE {s.WaveNo} / {s.FinalWave}" : $"WAVE {s.WaveNo}", sub, new Color(.92f, .28f, .2f), time, s.WaveNo % 5 == 0 ? "BOSS WAVE" : "THE BLIGHT ATTACKS");
                }
            }
            else if (s.Phase == HordeState.Breather && hordePhase == HordeState.Wave)
            {
                hordeHud?.Announce($"WAVE {s.WaveNo} SURVIVED", "Supplies dropped. Rebuild before the next one.", new Color(.72f, .86f, .3f), time, "WAVE CLEARED");
                audioDirector?.Ui("confirm", .6f);
            }
            hordeWave = s.WaveNo; hordePhase = s.Phase;
        }

        /// <summary>The Blight's events this frame: strikes, acid, slams, infection, risings, tunnels, hives.</summary>
        void HordeEvents(SE.Core.World.WorldModel world)
        {
            float reach = Mathf.Max(60f, rts.Distance * 3f);
            foreach (var e in session.Events)
            {
                if (e.Kind != "horde") continue;
                var p = EventPoint(e, false, 0);
                bool near = Near(p, reach);
                switch (e.Outcome)
                {
                    case "strike":
                        hordeRenderer.NoteStrike(e.Shooter, time);
                        if (near && UnityEngine.Random.value < .3f) audioDirector?.Play("blight_wet", p, .55f, 2f, 1, rts.Distance);
                        if (near && UnityEngine.Random.value < .08f) audioDirector?.Play("blight_screech", p, .5f, 3f, 1, rts.Distance);
                        break;
                    case "spit":
                        hordeRenderer.NoteStrike(e.Shooter, time);
                        if (!near) break;
                        var from = e.HasOrigin ? EventPoint(e, true, .08f) : p;
                        fx.BlightSpit(from + new float3(0, .06f, 0), p + new float3(0, .02f, 0));
                        if (UnityEngine.Random.value < .5f) audioDirector?.Play("blight_spit", from, .6f, 2.5f, 1, rts.Distance);
                        break;
                    case "slam":
                        hordeRenderer.NoteStrike(e.Shooter, time);
                        var at = e.HasOrigin ? EventPoint(e, true, 0) : p;
                        fx.BlightSlam(at, Mathf.Max(.5f, e.Radius));
                        audioDirector?.Play("blight_slam", at, 1f, 6f, 3, rts.Distance);
                        break;
                    case "infect":
                        if (near) fx.BlightSpores(p, 1f);
                        break;
                    case "rise":
                        hordeRenderer.Rising[e.Shooter] = time;
                        if (near) { fx.BlightEruption(p, .4f); fx.BlightSpores(p, .8f); audioDirector?.Play("blight_rise", p, .8f, 3f, 2, rts.Distance); }
                        break;
                    case "burrow":
                        fx.BlightEruption(p, 1.2f);
                        audioDirector?.Play("blight_screech", p, 1f, 6f, 3, rts.Distance);
                        audioDirector?.Play("blight_tremor", p, .8f, 8f, 2, rts.Distance);
                        break;
                    case "tremor":
                        fx.BlightEruption(p, .6f);
                        fx.Shake = Mathf.Max(fx.Shake, GameSettings.ReducedMotion ? .03f : .12f);
                        audioDirector?.Play("blight_tremor", p, 1f, 10f, 3, rts.Distance);
                        hordeHud?.Announce("TREMORS", "Something is tunnelling up near your lines.", new Color(.95f, .55f, .3f), time, "WARNING");
                        break;
                    case "spawn":
                        if (near) { fx.BlightSpores(p, 2f); audioDirector?.Play("blight_growl", p, .8f, 5f, 2, rts.Distance); }
                        break;
                    case "roar":
                        fx.BlightEruption(p, 1.6f);
                        fx.Shake = Mathf.Max(fx.Shake, GameSettings.ReducedMotion ? .05f : .22f);
                        audioDirector?.Play("blight_roar", p, 1f, 30f, 5, rts.Distance);
                        hordeHud?.Announce("A COLOSSUS HAS RISEN", "Bring everything you have.", new Color(.95f, .2f, .15f), time, "BOSS");
                        break;
                    case "burst":
                        if (near) { fx.BlightBurst(p); audioDirector?.Play("blight_wet", p, 1f, 3f, 2, rts.Distance); }
                        break;
                    case "hive":
                        fx.BlightEruption(p, 1.4f);
                        if (hud?.Map != null) hud.Map.Ping(e.To);
                        break;
                    case "burn":
                        fx.BlightHiveBurn(p);
                        audioDirector?.Play("blight_burn", p, 1f, 12f, 4, rts.Distance);
                        if (e.UnitType == "blight_heart") { fx.Shake = Mathf.Max(fx.Shake, GameSettings.ReducedMotion ? .05f : .4f); hordeHud?.Announce("THE HEART IS BURNING", "The Blight dies with it.", new Color(.72f, .86f, .3f), time, "PURGE"); }
                        else if (!hordeState.IsOutbreak) hordeHud?.Announce("HIVE BURNED", $"The rot recedes. +{e.Amount} materials.", new Color(.72f, .86f, .3f), time, "OBJECTIVE");
                        break;
                    // ---- 2026-12-12: telegraphed specials, surges and breaches (docs/blight/DESIGN.md §3, server hordeCreatures.js)
                    case "windup":
                    {
                        // ty = the ability, f = seconds, r = radius / lane width; origin = the creature, destination = the aim point
                        float ax = e.HasOrigin ? e.Origin.X : p.x, az = e.HasOrigin ? e.Origin.Z : p.z;
                        hordeTelegraphs.Begin(e.UnitType, ax, az, p.x, p.z, e.Radius, e.Flight, time);
                        hordeRenderer.NoteWindup(e.Shooter, time, e.Flight);
                        if (e.UnitType == "climb")
                        {
                            hordeRenderer.NoteLeap(e.Shooter, ax, az, p.x, p.z, time + e.Flight * .4f, e.Flight * .6f, .12f);
                            // world: dirt kicked off the wall top as it hauls itself over (EffectsRenderer.Blight)
                            if (near) { float mx = (ax + p.x) * .5f, mz = (az + p.z) * .5f; fx.BlightClimb(new float3(mx, world.GroundHeight(mx, mz) + .1f, mz), e.Flight * .4f); }
                            break;
                        }
                        if (!near) break;
                        var at2 = new float3(ax, p.y, az);
                        switch (e.UnitType)
                        {
                            case "slam": case "charge": audioDirector?.Play("blight_roar", at2, .8f, 8f, 3, rts.Distance); break;
                            case "swell": audioDirector?.Play("blight_swell", at2, .9f, 5f, 2, rts.Distance); break;
                            case "shriek": audioDirector?.Play("blight_coil", at2, .9f, 6f, 2, rts.Distance); break;
                            case "pounce": audioDirector?.Play("blight_coil", at2, .7f, 3f, 1, rts.Distance); break;
                        }
                        break;
                    }
                    case "pounce":
                    {
                        var from2 = e.HasOrigin ? EventPoint(e, true, 0) : p;
                        hordeRenderer.NoteLeap(e.Shooter, from2.x, from2.z, p.x, p.z, time, .32f, .45f);
                        if (near) { fx.BlightPounce(from2, p); audioDirector?.Play("blight_pounce", p, .9f, 3f, 2, rts.Distance); }
                        break;
                    }
                    case "charge":
                        if (near) { fx.BlightCharge(EventPoint(e, true, 0), p); fx.Shake = Mathf.Max(fx.Shake, GameSettings.ReducedMotion ? .03f : .15f); }
                        audioDirector?.Play("blight_roar", p, 1f, 14f, 4, rts.Distance);
                        break;
                    case "blast":
                        // Half = a dud (shot before it swelled): a small pop
                        fx.BlightBlast(p, e.Radius, e.Half);   // world: caustic burst and a lingering acid pool, or a small pop
                        if (!e.Half) { fx.Shake = Mathf.Max(fx.Shake, GameSettings.ReducedMotion ? .03f : .14f); }
                        audioDirector?.Play("blight_blast", p, e.Half ? .55f : 1f, e.Half ? 4f : 9f, 3, rts.Distance);
                        break;
                    case "shriek":
                        hordeRenderer.NoteFrenzy(world.Grid, p.x, p.z, e.Radius, time + Mathf.Max(1f, e.Flight));
                        fx.BlightShriek(p, e.Radius);
                        audioDirector?.Play("blight_shriek", p, 1f, 14f, 4, rts.Distance);
                        break;
                    case "breach":
                        fx.BlightBreach(p);
                        audioDirector?.Play("blight_breach", p, 1f, 8f, 3, rts.Distance);
                        if (hud?.Map != null) hud.Map.Ping(e.To);
                        break;
                    case "surge":
                        if (near) { fx.BlightSurge(p, e.Damage); audioDirector?.Play("blight_screech", p, 1f, 10f, 3, rts.Distance); }
                        break;
                    case "recede":
                        if (near) fx.BlightRecede(p, e.Radius);   // world: the rot dries and flakes away
                        break;
                }
            }
        }

        /// <summary>
        /// A 'kill' event for a Blight creature (called from the shared event pass): ichor and remains instead of a
        /// soldier's fall. Returns false for every other unit type.
        /// </summary>
        bool HordeKill(SE.Core.Protocol.CombatEvent e)
        {
            if (!HordeTypes.Is(e.UnitType)) return false;
            var p = EventPoint(e, false, 0);
            if (!Near(p, Mathf.Max(60f, rts.Distance * 3f))) return true;
            var kind = HordeTypes.KindOf(e.UnitType);
            bool big = kind == CreatureKind.Mauler || kind == CreatureKind.Colossus || kind == CreatureKind.Hive || kind == CreatureKind.Broodsac
                || kind == CreatureKind.Bloater || kind == CreatureKind.Heart;
            fx.BlightGore(p, big ? .05f : .022f, big);
            if (big || UnityEngine.Random.value < .25f) audioDirector?.Play(kind == CreatureKind.Colossus ? "blight_roar" : "blight_screech", p, big ? .9f : .45f, big ? 5f : 2.5f, 2, rts.Distance);
            audioDirector?.Play("blight_wet", p, .7f, 2f, 1, rts.Distance);
            if (kind == CreatureKind.Colossus) { fx.Shake = Mathf.Max(fx.Shake, .2f); hordeHud?.Announce("COLOSSUS FELLED", "", new Color(.72f, .86f, .3f), time, "BOSS SLAIN"); }
            return true;
        }

        /// <summary>Darker, sicker, hazier light in a horde match, deepening with the pressure; restored afterwards.</summary>
        void HordeMood(float pressure, float dt)
        {
            float target = hordeState.Active && phase == Phase.Playing ? (hordeState.IsOutbreak ? .2f + .3f * pressure : .55f + .45f * pressure) : 0f;
            if (target <= 0f && hordeMoodBlend <= 0f) return;
            if (!hordeMoodSaved)
            {
                hordeMoodSaved = true;
                savedDim = atmosphere.Dim; savedTint = atmosphere.SunTint; savedTintAmount = atmosphere.SunTintAmount; savedAmbient = atmosphere.AmbientTint; savedHaze = atmosphere.Haze;
            }
            hordeMoodBlend = Mathf.MoveTowards(hordeMoodBlend, target, dt * .2f);
            float k = hordeMoodBlend;
            atmosphere.Dim = Mathf.Lerp(savedDim, savedDim * .6f, k);
            atmosphere.SunTint = Color.Lerp(savedTint, new Color(.78f, .86f, .52f), k);
            atmosphere.SunTintAmount = Mathf.Lerp(savedTintAmount, .55f, k);
            atmosphere.AmbientTint = Color.Lerp(savedAmbient, new Color(.62f, .7f, .52f), k);
            atmosphere.Haze = Mathf.Lerp(savedHaze, savedHaze + .22f, k);
            if (k <= 0f)
            {
                atmosphere.Dim = savedDim; atmosphere.SunTint = savedTint; atmosphere.SunTintAmount = savedTintAmount; atmosphere.AmbientTint = savedAmbient; atmosphere.Haze = savedHaze;
                hordeMoodSaved = false;
            }
        }

        /// <summary>Your team (the Versus chips mark it); -1 when unknown (spectating).</summary>
        int HordeMyTeam()
        {
            var w = session.Welcome;
            if (w?.Civs == null || session.Spectator) return -1;
            foreach (var c in w.Civs) if (c.Id == session.CivId) return c.Team;
            return -1;
        }

        void DisposeHorde()
        {
            if (hordeNet != null) hordeNet.Message -= HordeMessage;
            hordeRenderer?.Dispose(); hordeHud?.Dispose(); hordeAudio?.Dispose(); hordeTelegraphs?.Dispose();
            hordeMinimap?.Attach(null, false);
        }
    }
}
