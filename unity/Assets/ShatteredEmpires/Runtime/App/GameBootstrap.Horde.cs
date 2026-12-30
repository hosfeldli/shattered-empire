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
        MireSurface mireSurface;
        MireBodies mireBodies;
        SE.Core.World.WorldModel camFloorWorld;   // trailer pass 4: the ground CameraFloor reads
        MireWorms mireWorms;                      // the Worm (boss waves of the Mire; mireWorm.js)
        MireObstacles mireObst;                   // what the Mire piles against (trees, walls, buildings; mirepile 2026-12-20)
        MireSpires mireSpires;                    // Spore Spires (the Mire's anti-air; mireSpires.js)
        bool delverWarned, swarmWarned;
        float digTrailAt;            // mire2: the first Delver tremor and Swarm bite are explained once a match
        MireStrains mireStrains;                  // fb/mire: the Brutes and Spitters (mireStrains.js)
        static readonly int MireFilmId = Shader.PropertyToID("_SE_MireFilm");
        /// <summary>fb/tidemass: the first-sighting banner of each strain (MireStrains kind order; null: the kind has its own banner).</summary>
        static readonly string[][] StrainIntro =
        {
            new[] { "A BRUTE HAS JOINED THE TIDE", "The hulking one smashes walls and guns. Small arms barely scratch it: anti-tank guns and tanks." },
            new[] { "A SPITTER HAS JOINED THE TIDE", "It lobs burning tar over the mass at your troops. Outrange it with artillery or mortars, or move off the mark." },
            new[] { "A BULWARK HAS JOINED THE TIDE", "The plated mound shields the creatures round it from your fire. Kill it first with anti-tank weapons or artillery." },
            null,
            null,
        };   // fb/tidemass: the slick as a film under the crowd
        bool spireWarned;                         // the first spire of a match is announced
        int movesAnnounced;                       // the Mire's moves (miremoves): the kinds whose first appearance was announced (bits)
        System.Action<float3, float> wormMoundFx;   // cached: no per-frame delegate
        float mireQualityAt = -1f;
        GameConnection hordeNet;
        int hordeWave = -1, hordePhase = -1;
        float hordePingAt, hordeMoodBlend;
        bool hordeMoodSaved;
        bool hordeOver;                           // the match is decided: the Blight falls silent (HordeMessage "over")
        float savedDim, savedTintAmount, savedHaze;
        Color savedTint, savedAmbient;

        void HordeMessage(ServerMessage m)
        {
            switch (m.T)
            {
                case "welcome": ResetHordeMatch(); break;
                case "s":
                    if (m.Raw?["horde"] is JObject h)
                    {
                        if (session?.World != null && session.World.Ready) hordeState.Mire.Ensure(session.World.Grid);   // the Mire's field is sized per map
                        hordeState.Apply(h, time);
                    }
                    break;
                case "over":
                    // any match end: the Blight's beds and swarm stop now and stay silent under the end card
                    hordeOver = true; hordeAudio?.Reset();
                    if (m.Raw?["winner"]?["horde"] is JObject run && hordeState.Active) { EnsureHorde(); hordeHud?.ShowDefeat(run, time); }
                    break;
            }
        }

        /// <summary>
        /// Forgets the last match's Blight: its state, its drawn creatures and ground, and its sound (HordeAudio.Reset).
        /// On every welcome, and through <see cref="EndMatchAudio"/> when a match is left or a new one starts.
        /// </summary>
        void ResetHordeMatch()
        {
            hordeState.Reset(); hordeWave = hordePhase = -1; blazeCount = 0; hordeOver = false;
            hordeRenderer?.Clear(); hordeTelegraphs?.Clear(); mireSurface?.Clear(); mireBodies?.Clear(); mireBodies?.ForgetGround(); mireWorms?.Clear(); mireSpires?.Clear(); mireStrains?.Clear();
            mireWounds?.Clear(); MireWounds.ClearGlobals(); mireWoundRev = -1; mireHuskAcc = 0;   // blightfx
            spireWarned = false; movesAnnounced = 0; delverWarned = swarmWarned = false;
            MireMoves.SetGlobals(default);   // no move lifts the slick of the next match (or the bench)
            hordeAudio?.Reset();
            ResetBlightAtmo();   // blightatmo: no corruption, flares or Blight sky carried into the next match
        }

        /// <summary>
        /// The match-scoped sound's one teardown (blightaudio 2026-12-20): the Blight's horn, tension bed and swarm, and
        /// the world's match beds, voices and engines (AudioDirector.ResetMatch). Called from ShowMenu (match over and
        /// left, a lobby closed, back to the menu) and StartMatch (a new match, with or without the Blight).
        /// </summary>
        void EndMatchAudio()
        {
            ResetHordeMatch();
            audioDirector?.ResetMatch();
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
                hordeAudio?.Fade(dt);   // the bed and the swarm alike (0.10.0 left the swarm's loop running here)
                HordeMood(0, dt);
                BlightAtmoFrame(false, dt);
                if (hordeBench != null && phase == Phase.Playing) HordeBenchFrame(dt);   // the pack bench (GameBootstrap.HordeBench.cs)
                else if (phase == Phase.Playing && !SE.Runtime.PerfFlags.OffTurretFlame)
                {
                    // fb/turrets (2026-12-26): outside the Blight, a flamethrower turret's burning ground (server flames.scorch 'blaze'
                    // events, visual only there) burns the same way
                    foreach (var e in session.Events)
                        if (e.Kind == "blaze" && e.HasDestination) NoteBlaze(e.Destination.X, e.Destination.Z, e.Radius > 0 ? e.Radius : .5f, e.Flight > 0 ? e.Flight : 5f);
                    if (blazeCount > 0) TickBlazes();
                }
                return;
            }
            // adaptive pack detail: the swarm's bodies get cheaper before the frame rate drops
            HordeRenderer.AdaptDetail(Time.unscaledDeltaTime * 1000f, 1000f / 60f, Time.unscaledDeltaTime);
            EnsureHorde();
            var world = session.World;
            // blight-ui: the gates, masses and the Heart on the minimap; your team for the Versus chips
            hordeMinimap.Attach(hud?.Map, true);
            if (hordeHud != null)
            {
                hordeHud.MyTeam = HordeMyTeam();
                // blightally: the breather reward picker shows this seat's offer and sends the pick (server hordeRewards.js)
                hordeHud.MyCiv = session.Spectator ? -1 : session.CivId;
                hordeHud.PickReward ??= i => net?.Command(new JObject { ["c"] = "blightPick", ["i"] = i }, r => { });
            }
            HordeWaveCues();
            HordeEvents(world);
            TickBlazes();
            float camX = SE.Runtime.Rendering.ViewLod.EyeOr(rts.Cam).x;
            hordeRenderer.Update(session.Units, world, hordeState, rts.Cam, camX, rts.Distance, time, dt);
            if (hordeState.IsMire) PresentMire(world, camX, dt);
            hordeTelegraphs.Bodies = mireBodies;   // miremoves: the moves' markers lie on the heap's top
            hordeTelegraphs.Update(world, time, hordeState);
            hordeHud?.Update(hordeState, time, p => rts.ToScreen(p), world.GroundHeight, new Vector2(rts.Focus.x, rts.Focus.z), rts.Distance);
            float pressure = hordeState.Pressure * (hordeState.IsOutbreak ? .45f : 1f);
            if (hordeOver) hordeAudio?.Fade(dt);
            else HordeSound(pressure, world, dt);
            HordeMood(pressure, dt);
            BlightAtmoFrame(true, dt);   // blightatmo: the Blight sky, night waves, spore haze, flares (GameBootstrap.BlightAtmo.cs)
            FrontAudio(dt);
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

        /// <summary>
        /// The Blight's sound per frame: the tension bed on the pressure (music level), and the swarm on the live count
        /// and the nearest mass (effects level): its distance and the zoom decide far roar against close clicks, its side
        /// the pan. Now and then a chitter rises from that mass, more often the more of them there are and the closer.
        /// </summary>
        void HordeSound(float pressure, SE.Core.World.WorldModel world, float dt)
        {
            if (hordeAudio == null || audioDirector == null) return;
            float musicMaster = audioDirector.Master * Mathf.Max(.35f, audioDirector.MusicVolume * 1.5f);
            hordeAudio.Update(pressure, musicMaster, dt, BedHushed());   // blightatmo: silent in the breather
            hordeAudio.Drone(DroneTarget(), musicMaster, dt);   // blightatmo: rising before a big wave
            float density = hordeState.Live / Mathf.Max(60f, hordeState.Cap * .5f);
            float best = float.MaxValue, bx = 0, bz = 0;
            foreach (var t in hordeState.Threats)
            {
                float dx = world.Grid.DxWrap(rts.Focus.x, t.X), dz = t.Z - rts.Focus.z, d = dx * dx + dz * dz;
                if (d < best) { best = d; bx = dx; bz = dz; }
            }
            float dist = best < float.MaxValue ? Mathf.Sqrt(best) : 200f;
            audioDirector.MireNear = 1f - Mathf.Clamp01((dist - 8f) / (40f + rts.Distance * .6f));   // fb/music: the Mire set where the Blight is near
            float closeness = (1f - Mathf.Clamp01((dist - 5f) / 35f)) * (1f - Mathf.Clamp01((rts.Distance - 12f) / 70f));
            float pan = 0;
            if (dist > .5f && dist < 200f)
            {
                var right = rts.Cam.transform.right;   // Unity +x is map east, Unity +z is map north (map -z)
                pan = Mathf.Clamp((bx * right.x - bz * right.z) / dist, -1f, 1f);
            }
            hordeAudio.Swarm(density, closeness, dist, pan, audioDirector.Master * audioDirector.Effects, dt);
            // fb/tidemass (2026-12-29; the user: "remove the chittering/screeching noise from the black tide, it's very annoying"):
            // no positional chitters any more; the swarm loops are gone too (HordeAudio.Swarm keeps only its levels)
        }

        void DrawHorde()
        {
            if (hordeState.Active && phase == Phase.Playing) { hordeRenderer?.Draw(); hordeTelegraphs?.Draw(); if (!fbHideMire) { if (!MireBodies.CrowdOn) mireSurface?.Draw(hordeState.Mire); mireBodies?.Draw(); } mireWorms?.Draw(); mireSpires?.Draw(); mireStrains?.Draw(); }   // tidemass: no slick under the crowd
            else if (hordeBench != null && phase == Phase.Playing)
            {
                if (hordeBench.Mire) { if (!MireBodies.CrowdOn) mireSurface?.Draw(hordeState.Mire); mireBodies?.Draw(); mireWorms?.Draw(); mireStrains?.Draw(); }
                else hordeRenderer?.Draw();
            }
        }

        /// <summary>
        /// The Mire (R7 R8 R21 R56): the slick over the fused mass (MireSurface) and the creatures drawn out of the field
        /// (MireBodies). Shadows and body budgets follow the graphics preset (read every few seconds, not every frame).
        /// </summary>
        void PresentMire(SE.Core.World.WorldModel world, float camX, float dt)
        {
            var f = hordeState.Mire;
            f.Ensure(world.Grid);
            mireSurface ??= new MireSurface();
            mireBodies ??= new MireBodies();
            // trailer pass 4: the cameras keep above the heap (CameraFloor; RtsCamera, BodyCam)
            camFloorWorld = world;
            if (SE.Runtime.CameraControl.CameraFloor.Lift == null)
            {
                SE.Runtime.CameraControl.CameraFloor.Lift = (x, z) => mireBodies != null && hordeState != null && hordeState.Mire != null && hordeState.Mire.HasMass ? mireBodies.HeapTop(x, z, time) : 0f;
                SE.Runtime.CameraControl.CameraFloor.Ground = (x, z) => camFloorWorld != null ? camFloorWorld.GroundHeight(x, z) : 0f;
            }
            // fb/tidemass (2026-12-29): the tide as a crowd of creatures (MireCrowd) standing on the bare ground: the user (2026-12-29)
            // "I kind of don't like the ground below the horde turning black it takes away the horde aspect". The slick is not
            // drawn at all (its film height still seats the bodies: MireHeap.Film); the land it held greys only once the tide has
            // passed (MireCorruption.AfterOnly). -perf-off tidecrowd: the heap of tar and the per-hex bodies (the before)
            bool crowd = MireBodies.CrowdOn;
            MireHeap.Film = crowd;
            Shader.SetGlobalFloat(MireFilmId, crowd ? 1f : 0f);
            if (crowd && mireBodies.Crowd == null)
            {
                // the GPU crowd (MireCrowdGpu: 60,000 creatures), or the Burst one with -perf-off tidegpu or no compute shaders
                MireCrowdBase cr = null;
                if (!SE.Runtime.PerfFlags.OffTideGpu) { var g = new MireCrowdGpu(); if (g.Ok) cr = g; else g.Dispose(); }
                mireBodies.Crowd = cr ?? new MireCrowd();
                mireQualityAt = 0f;
            }
            if (crowd) mireBodies.CrowdDust ??= (p, v, wet) => { if (Near(p, Mathf.Max(20f, rts.Distance * 2f))) fx.TideKick(p, v, wet, Mathf.Clamp(rts.Distance / 6f, .8f, 1.6f)); };
            if (time >= mireQualityAt)
            {
                mireQualityAt = time + 3f;
                string preset = GameSettings.GraphicsPreset;
                bool low = preset == "low", high = preset == "high" || preset == "ultra";
                bool gpuCrowd = mireBodies.Crowd is MireCrowdGpu;
                if (mireBodies.Crowd != null) mireBodies.Crowd.MaxAgents = gpuCrowd ? (low ? 24000 : preset == "medium" ? 45000 : 65000) : (low ? 7000 : preset == "medium" ? 12000 : 18000);
                mireSurface.CastShadows = !low && !crowd;   // a film a few centimetres high casts nothing worth its pass
                mireBodies.Shadows = high;
                mireBodies.Budget0 = low ? 600 : preset == "medium" ? 1200 : 2000;
                mireBodies.Budget1 = low ? 8000 : preset == "medium" ? 14000 : 20000;
                if (gpuCrowd) { mireBodies.Budget1 = low ? 10000 : preset == "medium" ? 20000 : 32000; mireBodies.BudgetImpostor = MireCrowdGpu.Capacity; }
            }
            f.SetGlobals(time);
            CorruptionFrame(f, dt);   // blightatmo: the land under long-held slick dies (MireCorruption)
            // the obstacle field round the focus (rebuilt only when the city or the trees change, or the view moves far)
            if (!SE.Runtime.PerfFlags.OffMirePile)
            {
                mireObst ??= new MireObstacles();
                mireObst.Update(world, city, terrain, rts.Focus, time);
            }
            mireBodies.Obstacles = mireObst;
            // the Mire's moves (miremoves): the tells and moves lift the slick (SE/MireSlick) and the heap the creatures stand on
            var moveSet = MireMoves.Build(hordeState.Moves, time, f.Period, f.Wrap);
            MireMoves.SetGlobals(moveSet);
            mireBodies.Heap.Moves = moveSet;
            PresentBlightFx(f, world);   // blightfx: craters, lanes, collapses, scorch and flashes into the slick and the heap
            if (!crowd) mireSurface.Update(f, world, rts.Cam, camX);   // tidemass: the slick is not drawn under the crowd
            // the worms: phases and points from the horde block, the motion drawn here (MireWorms); first, so the bodies
            // clinging to them (2026-12-20) go out with this frame's creatures
            mireWorms ??= new MireWorms();
            wormMoundFx ??= (p, s) => fx.BlightSpores(p, s);
            mireWorms.Sync(hordeState.Worms, time);
            BlightFxWorms();
            mireWorms.Update(world, camX, time, wormMoundFx, mireBodies, dt);
            // fb/mire: the strains, standing on the heap; fb/tidemass: forms of the mass, before the bodies so the creatures
            // clambering over them go out with this frame's (and the spires, towers of the mass, likewise)
            mireStrains ??= new MireStrains();
            mireStrains.Update(session.Units, world, mireBodies, rts.Cam, camX, time, dt);
            if (hordeState.Spires.Count > 0 || (mireSpires != null && mireSpires.Count > 0))
            {
                mireSpires ??= new MireSpires();
                mireSpires.Sync(hordeState.Spires, time);
                mireSpires.Update(world, rts.Cam.transform.position, camX, time, mireBodies, rts.Cam);
            }
            // fb/tidemass: what the crowd parts round this frame: the players' units it can bite (MireBodies.Prey); the forms
            // it heaps up against (strains, spires)
            if (mireBodies.Crowd != null)
            {
                var cr = mireBodies.Crowd;
                cr.ClearDiscs();
                for (int i = 0; i < mireBodies.PreyCount; i++) cr.AddDisc(mireBodies.Prey[i].x, mireBodies.Prey[i].y, .07f, 0f);
                mireStrains.AddDiscs(cr);
                mireSpires?.AddDiscs(cr);
            }
            mireBodies.Update(f, world, rts.Cam, rts.Cam.transform.position, camX, time, dt);
            // fb/tidemass (2026-12-29; the user: "I also haven't seen the new enemies"): a strain's first appearance this match
            // gets a banner naming it and its counter and a minimap ping where it is (the Delver and the Swarm keep their own
            // banners on their tremor and their first bite; they still get the ping)
            while (mireStrains.TakeSighting(out int sk, out float sx0, out float sz0))
            {
                if (!HordeHud.Callouts) continue;   // tidemass: no first-sighting banner, ping or roar
                if (HordeHud.Callouts && hud?.Map != null) hud.Map.Ping(world.Grid.TileAt(sx0, sz0));
                if (hordeState.IsOutbreak || sk >= StrainIntro.Length || StrainIntro[sk] == null) continue;
                hordeHud?.Announce(StrainIntro[sk][0], StrainIntro[sk][1], sk < MireStrains.Accent.Length ? MireStrains.Accent[sk] : new Color(.95f, .55f, .15f), time, "NEW STRAIN");
                audioDirector?.Play("blight_roar", new float3(sx0, world.GroundHeight(sx0, sz0), sz0), .9f, 12f, 2, rts.Distance);
            }
            // mire2: a digging Delver's tremor trail, a scuff in the ground every .4 s where it passes under (a few at most)
            if (hordeState.Digs.Count > 0 && time - digTrailAt > .4f)
            {
                digTrailAt = time;
                foreach (var d in hordeState.Digs)
                    if (!d.Rising) hordeTelegraphs.Begin("dig", d.X, d.Z, d.GX, d.GZ, .32f, 1.4f, time);   // tideclean: a small chevron toward where it digs
            }
        }

        /// <summary>Wave start: the horn, a shake and the warning; a wave cleared: the relief.</summary>
        void HordeWaveCues()
        {
            var s = hordeState;
            if (hordeWave < 0) { hordeWave = s.WaveNo; hordePhase = s.Phase; return; }
            ArrivalCue();   // blightatmo: a big wave's distant horn and rumble, 12 s out
            if (s.IsOutbreak)
            {
                // a side show: one warning when the outbreak begins, no wave horns
                if (s.WaveNo == 1 && hordeWave == 0) hordeHud?.Announce(SE.Runtime.UI.ModeNames.ModeUpper + " OUTBREAK", "Hives have broken out of the ground. They attack whoever is nearest.", new Color(.85f, .75f, .3f), time, "THE GROUND SPLITS");
                hordeWave = s.WaveNo; hordePhase = s.Phase;
                return;
            }
            bool tide = s.FinalWave > 0 && s.WaveNo >= s.FinalWave;
            if (s.WaveNo > hordeWave && s.Phase == HordeState.Wave)
            {
                hordeAudio?.Horn(GameSettings.ReducedMotion ? .7f : 1f);
                audioDirector?.Stinger("wave");   // fb/music
                fx.Shake = Mathf.Max(fx.Shake, GameSettings.ReducedMotion ? .05f : tide ? .45f : .3f);
                if (tide) hordeHud?.Announce("THE TIDE", "Every hive empties at once. Hold this and the line is yours.", new Color(.95f, .2f, .15f), time, "FINAL WAVE");
                else
                {
                    // lane maps: name the gate (the lane states arrive once a second, so fall back to the plain line)
                    string via = s.LaneNames(HordeState.LaneActive);
                    if (via.Length == 0) via = s.LaneNames(HordeState.LaneNext);
                    // the Mire's boss: every fifth wave part of it fuses into the Worm (server mireWorm.js)
                    bool fifth = s.WaveNo % 5 == 0;
                    string big = "The Worm: " + SE.Runtime.UI.ModeNames.EnemyLower + " fuses into one and leaps your lines.";
                    string sub = fifth ? big : s.WaveNo == 1 ? "They are coming. Hold the line." : $"{s.Total} of them. Hold the line.";
                    if (via.Length > 0) sub = fifth ? $"The Worm comes through {via}." : $"{s.Total} of them, through {via}.";
                    if (s.NightNext) sub += " They come in the dark.";   // blightatmo: a night wave
                    if (s.Mutations != 0) sub += " Mutated: " + HordeState.MutationList(s.Mutations) + ".";   // mire2
                    hordeHud?.Announce(s.FinalWave > 0 ? $"WAVE {s.WaveNo} / {s.FinalWave}" : $"WAVE {s.WaveNo}", sub, new Color(.92f, .28f, .2f), time, fifth ? "THE WORM" : SE.Runtime.UI.ModeNames.EnemyUpper + " ATTACKS");
                }
            }
            else if (s.Phase == HordeState.Breather && hordePhase == HordeState.Wave)
            {
                hordeHud?.Announce($"WAVE {s.WaveNo} SURVIVED", s.MutationsNext != 0 ? "Supplies dropped. The next wave comes mutated: " + HordeState.MutationList(s.MutationsNext) + "." : "Supplies dropped. Rebuild before the next one.", new Color(.72f, .86f, .3f), time, "WAVE CLEARED");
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
                if (e.Kind != "horde")
                {
                    // packs (docs/blight/HORDE_PACKS.md §1.3): where they are hit decides which bodies fall when n drops
                    switch (e.Kind)
                    {
                        case "fire":
                            if (e.Target > 0 && hordeState.IsMire && BlightFxFire(e, world)) break;   // blightfx: a shot at a Mire knot
                            if (e.Target > 0 && hordeRenderer.IsPack(e.Target))
                            {
                                // the impact point, else the bodies facing the shooter
                                if (e.HasDestination) hordeRenderer.NoteHit(e.Target, e.Destination.X, e.Destination.Z, time);
                                else if (e.HasOrigin) hordeRenderer.NoteHit(e.Target, e.Origin.X, e.Origin.Z, time);
                            }
                            break;
                        case "impact":
                            if (e.HasDestination) hordeRenderer.NoteBlast(world.Grid, e.Destination.X, e.Destination.Z, Mathf.Max(.15f, e.Radius), time);
                            break;
                        case "kill":
                            if (hordeRenderer.IsPack(e.Target)) hordeRenderer.NoteKilled(e.Target, time);
                            break;
                        case "blaze":
                            if (e.HasDestination) { NoteBlaze(e.Destination.X, e.Destination.Z, e.Radius > 0 ? e.Radius : .6f, e.Flight > 0 ? e.Flight : 6f); BlightFxBlaze(e.Destination.X, e.Destination.Z, e.Radius > 0 ? e.Radius : .6f); }
                            break;
                    }
                    BlightAtmoEvent(e, world);   // blightatmo: the front's fire, blasts in the mass
                    continue;
                }
                var p = EventPoint(e, false, 0);
                bool near = Near(p, reach);
                if (fbShotsStarted) FbHordeEvent(e, p);   // -fb-shots (shots2): the Worm's and the spires' moments to frame
                switch (e.Outcome)
                {
                    // ---- 2026-12-14: horde packs (docs/blight/HORDE_PACKS.md §1.3; drawn by HordeRenderer.Packs)
                    case "split":
                        hordeRenderer.NoteSplit(e.Shooter, e.Target, e.Damage, time);
                        break;
                    case "merge":
                        hordeRenderer.NoteMerge(e.Shooter, e.Target, e.Damage, time);
                        break;
                    case "pile":
                        if (e.HasDestination && hordeRenderer.TryPackCentre(e.Shooter, out float pcx, out float pcz))
                            hordeRenderer.NotePile(e.Shooter, e.Destination.X, e.Destination.Z, pcx, pcz, e.Damage, 0f, time);
                        break;
                    case "climb":
                        if (e.HasOrigin && e.HasDestination)
                        {
                            hordeRenderer.NoteClimb(world, e.Shooter, e.Target, e.Damage, e.Origin.X, e.Origin.Z, e.Destination.X, e.Destination.Z, e.Flight > 0 ? e.Flight : 1.1f, time);
                            if (near) fx.BlightClimb(new float3(e.Origin.X, world.GroundHeight(e.Origin.X, e.Origin.Z) + .1f, e.Origin.Z), .4f);
                        }
                        break;
                    case "trample":
                        if (e.HasDestination) hordeRenderer.NoteHit(e.Target, e.Destination.X, e.Destination.Z, time);
                        if (near && UnityEngine.Random.value < .5f) audioDirector?.Play("blight_wet", p, .8f, 2.5f, 1, rts.Distance);
                        break;
                    case "strike":
                        hordeRenderer.NoteStrike(e.Shooter, time);
                        if (near && UnityEngine.Random.value < .3f) audioDirector?.Play("blight_wet", p, .55f, 2f, 1, rts.Distance);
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
                        bool bruteSlam = mireStrains != null && mireStrains.Has(e.Shooter);   // fb/mire: a Brute's blow, on its aim point
                        var at = e.HasOrigin && !bruteSlam ? EventPoint(e, true, 0) : p;
                        fx.BlightSlam(at, Mathf.Max(.5f, e.Radius));
                        if (bruteSlam && near) { fx.BlightEruption(at, .7f); fx.Shake = Mathf.Max(fx.Shake, GameSettings.ReducedMotion ? .03f : .14f * Mathf.Clamp01(18f / Mathf.Max(1f, rts.Distance))); }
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
                        audioDirector?.Play("blight_tremor", p, .8f, 8f, 2, rts.Distance);   // tidemass: no screech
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
                        if (e.HasDestination) hordeRenderer.NoteSpawnPoint(e.Target, e.Destination.X, e.Destination.Z, time);
                        if (near) { fx.BlightBurst(p); audioDirector?.Play("blight_wet", p, 1f, 3f, 2, rts.Distance); }
                        break;
                    case "hive":
                        fx.BlightEruption(p, 1.4f);
                        if (HordeHud.Callouts && hud?.Map != null) hud.Map.Ping(e.To);
                        break;
                    case "burn":
                        fx.BlightHiveBurn(p);
                        audioDirector?.Play("blight_burn", p, 1f, 12f, 4, rts.Distance);
                        if (e.UnitType == "blight_heart") { fx.Shake = Mathf.Max(fx.Shake, GameSettings.ReducedMotion ? .05f : .4f); hordeHud?.Announce("THE HEART IS BURNING", SE.Runtime.UI.ModeNames.Enemy + " dies with it.", new Color(.72f, .86f, .3f), time, "PURGE"); }
                        else if (!hordeState.IsOutbreak) hordeHud?.Announce("HIVE BURNED", $"The rot recedes. +{e.Amount} materials.", new Color(.72f, .86f, .3f), time, "OBJECTIVE");
                        break;
                    // ---- 2026-12-12: telegraphed specials, surges and breaches (docs/blight/DESIGN.md §3, server hordeCreatures.js)
                    case "windup":
                    {
                        // ty = the ability, f = seconds, r = radius / lane width; origin = the creature, destination = the aim point
                        float ax = e.HasOrigin ? e.Origin.X : p.x, az = e.HasOrigin ? e.Origin.Z : p.z;
                        // fb/mire: a strain's blow lands where it aims (the Brute's ring on the aim point, the Spitter's reticle)
                        bool strainUp = mireStrains != null && mireStrains.Has(e.Shooter);
                        if (strainUp) mireStrains.NoteWindup(e.Shooter, time);
                        if (strainUp && e.UnitType == "slam") hordeTelegraphs.Begin("slamat", ax, az, p.x, p.z, e.Radius, e.Flight, time);   // tideclean: chevrons in to the aim point
                        else hordeTelegraphs.Begin(e.UnitType, ax, az, p.x, p.z, e.Radius, e.Flight, time);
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
                            case "spit": audioDirector?.Play("blight_swell", at2, .8f, 5f, 2, rts.Distance); break;   // fb/mire: a Spitter's sac fills
                        }
                        break;
                    }
                    case "pounce":
                    {
                        var from2 = e.HasOrigin ? EventPoint(e, true, 0) : p;
                        hordeRenderer.NoteLeap(e.Shooter, from2.x, from2.z, p.x, p.z, time, .32f, .45f);
                        if (near) fx.BlightPounce(from2, p);   // tidemass: no screech (blight_pounce)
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
                        audioDirector?.Play("blight_growl", p, 1f, 14f, 3, rts.Distance);   // tidemass: a low growl, not the shriek
                        break;
                    case "breach":
                        fx.BlightBreach(p);
                        audioDirector?.Play("blight_breach", p, 1f, 8f, 3, rts.Distance);
                        if (HordeHud.Callouts && hud?.Map != null) hud.Map.Ping(e.To);
                        break;
                    case "surge":
                        if (near) fx.BlightSurge(p, e.Damage);   // tidemass: no screech
                        break;
                    case "throw":
                        // the Mire (mire.js mireBlast): a shell blew a hole in the mass; Flight = bodies thrown clear
                        mireBodies?.NoteThrow(world, p.x, p.z, e.Radius, Mathf.RoundToInt(e.Flight), time);
                        BlightFxThrow(world, p, e.Radius, e.Damage);   // blightfx: the crater, the dead and the spray
                        if (near) { fx.BlightBurst(p); audioDirector?.Play("blight_wet", p, 1f, 4f, 2, rts.Distance); }
                        break;
                    case "worm":
                        // the Worm (server mireWorm.js): ty = rise / impact / erupt / die; Radius = the blow's reach
                        switch (e.UnitType)
                        {
                            case "rise":
                                fx.BlightEruption(p, 2f);
                                fx.Shake = Mathf.Max(fx.Shake, GameSettings.ReducedMotion ? .05f : .25f);
                                audioDirector?.Play("blight_worm_leap", p, 1f, 30f, 5, rts.Distance);   // blightaudio: the mass heaves up grinding
                                hordeHud?.Announce("THE WORM", SE.Runtime.UI.ModeNames.Enemy + " has fused into one. It leaps your lines and burrows under them: shell the mound.", new Color(.95f, .3f, .12f), time, "BOSS");
                                break;
                            case "impact":
                                fx.BlightEruption(p, 2.4f);
                                if (near) fx.BlightBurst(p);
                                mireBodies?.NoteThrow(world, p.x, p.z, Mathf.Max(.5f, e.Radius), 90, time);   // bodies flung out of the splash
                                if (near) fx.Shake = Mathf.Max(fx.Shake, GameSettings.ReducedMotion ? .06f : .35f);
                                audioDirector?.Play("blight_worm_dive", p, 1f, 18f, 5, rts.Distance);   // crushes in and grinds under
                                audioDirector?.Play("blight_blast", p, .55f, 12f, 3, rts.Distance);
                                break;
                            case "erupt":
                                fx.BlightEruption(p, 2f);
                                if (near) fx.BlightBreach(p);
                                mireBodies?.NoteThrow(world, p.x, p.z, Mathf.Max(.5f, e.Radius), 50, time);
                                if (near) fx.Shake = Mathf.Max(fx.Shake, GameSettings.ReducedMotion ? .05f : .3f);
                                audioDirector?.Play("blight_worm_erupt", p, 1f, 20f, 5, rts.Distance);   // bursts out and leaps again
                                audioDirector?.Play("blight_tremor", p, .6f, 12f, 3, rts.Distance);
                                break;
                            case "mark":
                                // wormtarget (2026-12-22): it rears up for a leap (Damage: tenths of a second until it goes);
                                // the ground where it will land trembles and the minimap pings it: clear out or shell it now
                                fx.BlightSpores(p, .9f);
                                fx.BlightEruption(p, .5f);
                                audioDirector?.Play("blight_tremor", p, .9f, 12f, 3, rts.Distance);
                                if (HordeHud.Callouts && hud?.Map != null) hud.Map.Ping(e.To);
                                break;
                            case "swat":
                            {
                                // it snapped an aircraft out of the air (Target, at Altitude): the head lunges, tar and embers burst
                                var sAt = AirAim(e.Target, new float3(p.x, world.GroundHeight(p.x, p.z) + AirAlt(e.Target, e.Altitude), p.z));
                                fx.MireSwat(sAt, Mathf.Clamp(rts.Distance / 16f, 1f, 3f));
                                mireWorms?.NoteSwat(e.Shooter, sAt.x, sAt.y, sAt.z, time);
                                audioDirector?.Play("blight_slam", sAt, 1f, 10f, 3, rts.Distance);
                                audioDirector?.Play("blight_roar", sAt, .8f, 14f, 3, rts.Distance);
                                break;
                            }
                            case "die":
                                // wormdeath (2026-12-22): one death, whatever arrives after it (MireWorms latches the id); its body
                                // collapses into the tar where it died and the mass that formed it bursts apart (MireWorms.Spill),
                                // with bodies flung out of the splash (Damage: the bodies it bursts into, Radius their reach)
                                if (mireWorms != null && !mireWorms.NoteDeath(e.Shooter, time)) break;
                                fx.BlightGore(p, .08f, true);
                                fx.BlightEruption(p, 1.6f);
                                if (near) fx.BlightBurst(p);
                                mireBodies?.NoteThrow(world, p.x, p.z, Mathf.Max(.5f, e.Radius), Mathf.Max(60, e.Damage), time);
                                if (near) fx.Shake = Mathf.Max(fx.Shake, GameSettings.ReducedMotion ? .05f : .3f);
                                audioDirector?.Play("blight_worm_dive", p, .9f, 20f, 4, rts.Distance);   // the mass collapses
                                audioDirector?.Play("blight_roar", p, .7f, 20f, 4, rts.Distance);
                                hordeHud?.Announce("THE WORM IS DEAD", "It melts back into the tar.", new Color(.72f, .86f, .3f), time, "BOSS SLAIN");
                                break;
                        }
                        break;
                    case "mmove":
                        HordeMove(e, world, p, near);
                        break;
                    case "recede":
                        if (near) fx.BlightRecede(p, e.Radius);   // world: the rot dries and flakes away
                        if (e.UnitType == "push" && near) audioDirector?.Play("blight_burst", p, .8f, 8f, 2, rts.Distance);   // fb/mire: troops held a nest: its rot shrinks
                        break;
                    // ---- fb/mire (2026-12-28): the strains (server mireStrains.js) and the wave's beats
                    case "sglob":
                    {
                        if (!near) break;
                        float3 sFrom = mireStrains != null && mireStrains.TryMouth(world, e.Shooter, time, mireBodies, out var sm) ? sm : EventPoint(e, true, .12f);
                        float sx = e.HasDestination ? e.Destination.X : p.x, sz = e.HasDestination ? e.Destination.Z : p.z;
                        fx.MireGlob(sFrom, new float3(sx, world.GroundHeight(sx, sz), sz), Mathf.Max(.3f, e.Flight), Mathf.Clamp(rts.Distance / 24f, .8f, 1.6f));
                        audioDirector?.Play("blight_spit", sFrom, .9f, 4f, 2, rts.Distance);
                        break;
                    }
                    case "sland":
                        if (!near) break;
                        fx.MireGlobBurst(p, Mathf.Clamp(rts.Distance / 16f, 1.2f, 2.6f), e.Damage > 0);
                        if (BlightFx) fx.MireFireColumn(p, Mathf.Max(.4f, e.Radius) * .6f, 1f, .9f);
                        audioDirector?.Play("blight_wet", p, 1f, 4f, 2, rts.Distance);
                        break;
                    case "strain":
                        if (e.UnitType == "born")
                        {
                            mireStrains ??= new MireStrains();
                            mireStrains.NoteBorn(e.Shooter, e.Damage, p.x, p.z, time);
                            if (near) { fx.BlightEruption(p, e.Damage == 0 ? 1.1f : .8f); fx.BlightSpores(p, 1f); }
                            audioDirector?.Play(e.Damage == 0 ? "blight_roar" : "blight_rise", p, .9f, 8f, 2, rts.Distance);
                        }
                        else if (e.UnitType == "die")
                        {
                            mireStrains?.NoteDeath(e.Shooter, e.Damage, p.x, p.z, time);
                            if (near) fx.BlightEruption(p, e.Damage == 0 ? 1.2f : .7f);   // tar, not flesh: it melts back into the mass
                            if (e.Flight > 0) mireBodies?.NoteThrow(world, p.x, p.z, 1f, Mathf.RoundToInt(e.Flight), time);   // a Brute bursts into creatures
                            audioDirector?.Play("blight_wet", p, 1f, 6f, 3, rts.Distance);
                        }
                        // ---- mire2: the Delver's tunnel (dig: it goes under toward a rear building at A; rise: the ground
                        // shakes at B for Flight seconds; erupt: it breaks out), and a half Brute split from a dead one
                        else if (e.UnitType == "dig")
                        {
                            mireStrains?.NoteDig(e.Shooter, p.x, p.z, time);   // tidemass: its ridge sinks into the ground
                            if (near) { fx.BlightEruption(p, .5f); fx.BlightSpores(p, .6f); }
                            audioDirector?.Play("blight_burst", p, .7f, 6f, 2, rts.Distance);
                        }
                        else if (e.UnitType == "rise")
                        {
                            float rf = e.Flight > 0 ? e.Flight : 2.6f;
                            hordeTelegraphs.Begin("slam", p.x, p.z, p.x, p.z, 1.1f, rf, time);   // the ring where it will break out
                            if (near) { fx.BlightSpores(p, 1.2f); fx.Shake = Mathf.Max(fx.Shake, GameSettings.ReducedMotion ? .02f : .08f * Mathf.Clamp01(18f / Mathf.Max(1f, rts.Distance))); }
                            if (HordeHud.Callouts && hud?.Map != null && e.To >= 0) hud.Map.Ping(e.To);
                            audioDirector?.Play("blight_rise", p, 1f, 10f, 3, rts.Distance);
                            if (!delverWarned) { delverWarned = true; hordeHud?.Announce("DELVER", "Something is tunnelling under your line. Hold a reserve behind the wall.", new Color(.95f, .55f, .15f), time, "TREMOR"); }
                        }
                        else if (e.UnitType == "erupt")
                        {
                            mireStrains ??= new MireStrains();
                            mireStrains.NoteBorn(e.Shooter, MireStrains.Delver, p.x, p.z, time);
                            if (near) { fx.BlightEruption(p, 1.3f); fx.BlightSlam(p, 1f); fx.BlightSpores(p, 1.4f); fx.Shake = Mathf.Max(fx.Shake, GameSettings.ReducedMotion ? .03f : .16f * Mathf.Clamp01(18f / Mathf.Max(1f, rts.Distance))); }
                            audioDirector?.Play("blight_slam", p, 1f, 8f, 3, rts.Distance);
                        }
                        else if (e.UnitType == "split")
                        {
                            mireStrains ??= new MireStrains();
                            mireStrains.NoteBorn(e.Shooter, MireStrains.Brute, p.x, p.z, time);
                            if (near) fx.BlightEruption(p, .8f);
                        }
                        break;
                    case "swarm":
                        // mire2: a Swarm biting (every couple of seconds while it eats); the first time, what it is and its counter
                        if (!swarmWarned) { swarmWarned = true; hordeHud?.Announce("SWARM", "Fliers are over your wall. Anti-aircraft guns, autocannons and machine guns bring them down.", new Color(.95f, .55f, .15f), time, "LOW AIR"); }
                        break;
                    case "flank":
                        // mire2: part of the wave comes round another way (the minimap pings it; the notice names the place)
                        if (HordeHud.Callouts && hud?.Map != null && e.To >= 0) hud.Map.Ping(e.To);
                        hordeAudio?.Horn(.5f);
                        hordeHud?.Announce("FLANK", "Part of the wave is coming round another way. Move a reserve to meet it.", new Color(.95f, .55f, .15f), time, SE.Runtime.UI.ModeNames.EnemyUpper + " MOVES");
                        break;
                    case "beat":
                        // the wave's beats (horde.js BEATS): the vanguard probes, the main body, the crest
                        if (hordeState.IsOutbreak) break;
                        hordeAudio?.Horn(e.Damage >= 2 ? .8f : .55f);
                        if (e.Damage == 1) hordeHud?.Announce("THE MAIN BODY", "The bulk of the wave is coming, Brutes leading.", new Color(.95f, .4f, .18f), time, "SECOND SURGE");
                        else if (e.Damage >= 2) hordeHud?.Announce("THE CREST", "The last of the wave breaks over your lines. Hold it and it is over.", new Color(.95f, .22f, .15f), time, "FINAL SURGE");
                        break;
                    // ---- 2026-12-19: the Mire against aircraft (server mireSpires.js)
                    case "glob":
                    {
                        // a Spore Spire lobs a glob from its mouth to where the aircraft will be (Altitude) over Flight seconds
                        mireSpires?.NoteShot(e.Shooter, time);
                        if (!near || !e.HasDestination) break;
                        float3 gFrom = mireSpires != null && mireSpires.TryMouth(world, e.Shooter, out var mouth) ? mouth : EventPoint(e, true, MireSpires.Height);
                        float gx = e.Destination.X, gz = e.Destination.Z;
                        var gTo = new float3(gx, world.GroundHeight(gx, gz) + AirAlt(e.Target, e.Altitude), gz);   // airhimars: drawn height
                        fx.MireGlob(gFrom, gTo, e.Flight, Mathf.Clamp(rts.Distance / 16f, 1f, 2.6f));
                        audioDirector?.Play("blight_spit", gFrom, .8f, 4f, 2, rts.Distance);
                        break;
                    }
                    case "globhit":
                        // the glob reached the aircraft (Damage > 0): a burning splash on it as drawn; a miss already burst in the air
                        if (e.Damage > 0 && near)
                        {
                            var hitAt = AirAim(e.Target, p);
                            fx.MireGlobBurst(hitAt, Mathf.Clamp(rts.Distance / 16f, 1f, 2.6f), true);
                            audioDirector?.Play("blight_wet", hitAt, .9f, 4f, 2, rts.Distance);
                        }
                        break;
                    case "spire":
                        // ty = grow / die (shot down) / burn / wither
                        switch (e.UnitType)
                        {
                            case "grow":
                                if (near) { fx.BlightEruption(p, .8f); fx.BlightSpores(p, 1.5f); }
                                audioDirector?.Play("blight_rise", p, .9f, 8f, 3, rts.Distance);
                                if (HordeHud.Callouts && hud?.Map != null) hud.Map.Ping(e.To);
                                if (!spireWarned) { spireWarned = true; hordeHud?.Announce("SPORE SPIRE", SE.Runtime.UI.ModeNames.Enemy + " grows spires under your aircraft. Keep them off the slick, or shell and burn the spires.", new Color(.95f, .45f, .12f), time, "ANTI-AIR"); }
                                break;
                            case "die":
                                if (BlightFx) mireSpires?.NoteDeath(e.Shooter, time);   // blightfx: it slumps and withers
                                fx.BlightGore(p, .06f, true);
                                audioDirector?.Play("blight_wet", p, 1f, 6f, 3, rts.Distance);
                                break;
                            case "burn":
                                fx.BlightGore(p, .05f, true);
                                fx.BlightHiveBurn(p);
                                break;
                            case "wither":
                                if (BlightFx) mireSpires?.NoteDeath(e.Shooter, time);
                                if (near) fx.BlightRecede(p, .6f);
                                break;
                        }
                        break;
                }
            }
        }

        /// <summary>
        /// The Mire's moves (miremoves 2026-12-22, server mireMoves.js 'mmove' events): ty = flank / breach / lunge /
        /// volley, Damage = the stage (0 the tell starts, 1 it acts, 2 beaten: a pile collapsed, a bulge or a coil shot
        /// apart, 3 it lands: a pile crests, the globs burst); Origin = where it gathers, Destination = where it strikes.
        /// The tell: a sound from the mass, a minimap ping and, the first time a kind comes in a match, a banner with its
        /// counter. The ground markers and the slick's motion follow the horde block's 'mv' (HordeTelegraphs, MireMoves).
        /// </summary>
        void HordeMove(SE.Core.Protocol.CombatEvent e, SE.Core.World.WorldModel world, float3 p, bool near)
        {
            int kind = e.UnitType == "flank" ? MireMoves.Flank : e.UnitType == "breach" ? MireMoves.Breach : e.UnitType == "lunge" ? MireMoves.Lunge : e.UnitType == "volley" ? MireMoves.Volley : -1;
            if (kind < 0) return;
            float ox = e.HasOrigin ? e.Origin.X : p.x, oz = e.HasOrigin ? e.Origin.Z : p.z;
            var from = new float3(ox, world.GroundHeight(ox, oz), oz);
            float scale = Mathf.Clamp(rts.Distance / 16f, 1f, 2.6f);
            switch (e.Damage)
            {
                case 0:
                    if (HordeHud.Callouts && hud?.Map != null) { hud.Map.Ping(e.To >= 0 ? e.To : world.Grid.TileAt(p.x, p.z)); if (kind == MireMoves.Flank) hud.Map.Ping(world.Grid.TileAt(ox, oz)); }
                    switch (kind)
                    {
                        case MireMoves.Flank: audioDirector?.Play("blight_growl", from, .8f, 10f, 2, rts.Distance); break;   // tidemass: no screech
                        case MireMoves.Breach: audioDirector?.Play("blight_swell", from, 1f, 10f, 3, rts.Distance); audioDirector?.Play("blight_tremor", from, .5f, 8f, 2, rts.Distance); break;
                        case MireMoves.Lunge: audioDirector?.Play("blight_coil", from, 1f, 8f, 3, rts.Distance); break;
                        case MireMoves.Volley: audioDirector?.Play("blight_coil", from, .9f, 8f, 3, rts.Distance); audioDirector?.Play("blight_swell", from, .6f, 6f, 2, rts.Distance); break;
                    }
                    if ((movesAnnounced & (1 << kind)) == 0)
                    {
                        movesAnnounced |= 1 << kind;
                        hordeHud?.Announce(MireMoves.Titles[kind], MireMoves.Counters[kind], new Color(.95f, .55f, .15f), time, SE.Runtime.UI.ModeNames.EnemyUpper + " MOVES");
                    }
                    break;
                case 1:
                    switch (kind)
                    {
                        case MireMoves.Flank: audioDirector?.Play("blight_roar", from, .9f, 16f, 3, rts.Distance); break;
                        case MireMoves.Lunge:
                            if (near) { fx.BlightCharge(from + new float3(0, .04f, 0), p + new float3(0, .02f, 0)); fx.BlightBurst(p); fx.Shake = Mathf.Max(fx.Shake, GameSettings.ReducedMotion ? .03f : .12f); }
                            mireBodies?.NoteThrow(world, p.x, p.z, Mathf.Max(.5f, e.Radius), 40, time);
                            break;
                        case MireMoves.Volley:
                        {
                            // three globs from the coiled pile's top to the structure (and either side of it)
                            var top = from + new float3(0, .28f, 0);
                            for (int i = 0; i < 3; i++)
                            {
                                float a = i * 2.1f + e.To * .37f, r = i == 0 ? 0f : .6f;
                                float gx = p.x + Mathf.Cos(a) * r, gz = p.z + Mathf.Sin(a) * r;
                                fx.MireGlob(top, new float3(gx, world.GroundHeight(gx, gz), gz), Mathf.Max(.6f, e.Flight) * (.92f + .08f * i), scale);
                            }
                            audioDirector?.Play("blight_spit", from, 1f, 10f, 3, rts.Distance);
                            audioDirector?.Play("blight_slam", from, .5f, 8f, 2, rts.Distance);
                            break;
                        }
                    }
                    break;
                case 2:
                    // beaten: the pile slumps, the bulge or the coil bursts apart
                    if (near) { fx.BlightBurst(from); fx.BlightGore(from, .05f, true); }
                    if (kind == MireMoves.Breach) BlightFxPileBeaten(world, ox, oz);   // blightfx: it slumps and spills outward
                    audioDirector?.Play("blight_wet", from, 1f, 8f, 3, rts.Distance);
                    if (kind == MireMoves.Breach) hordeHud?.Announce("THE PILE COLLAPSED", "It broke before it could crest your line.", new Color(.72f, .86f, .3f), time, "BREACH BROKEN");
                    break;
                case 3:
                    if (kind == MireMoves.Breach)
                    {
                        fx.BlightBreach(from);
                        fx.BlightEruption(p, 1.4f);
                        mireBodies?.NoteThrow(world, ox, oz, 1.2f, 90, time);
                        fx.Shake = Mathf.Max(fx.Shake, GameSettings.ReducedMotion ? .05f : near ? .3f : .1f);
                        audioDirector?.Play("blight_breach", from, 1f, 14f, 4, rts.Distance);
                        audioDirector?.Play("blight_roar", from, .8f, 14f, 3, rts.Distance);
                        if (HordeHud.Callouts && hud?.Map != null) hud.Map.Ping(e.To);
                        hordeHud?.Announce("THE LINE IS BREACHED", "The pile crested and spilled over your works.", new Color(.95f, .2f, .15f), time, "BREACH");
                    }
                    else if (kind == MireMoves.Volley)
                    {
                        if (near) for (int i = 0; i < 3; i++) fx.MireGlobBurst(p + new float3(Mathf.Cos(i * 2.1f) * .4f * (i > 0 ? 1 : 0), .05f, Mathf.Sin(i * 2.1f) * .4f * (i > 0 ? 1 : 0)), scale, true);
                        audioDirector?.Play("blight_blast", p, .8f, 9f, 3, rts.Distance);
                        audioDirector?.Play("blight_wet", p, .8f, 5f, 2, rts.Distance);
                    }
                    break;
            }
        }

        /// <summary>
        /// A 'kill' event for a Blight creature (called from the shared event pass): ichor and remains instead of a
        /// soldier's fall. Returns false for every other unit type.
        /// </summary>
        bool HordeKill(SE.Core.Protocol.CombatEvent e)
        {
            if (!HordeTypes.Is(e.UnitType)) return false;
            if (e.UnitType == "blight_worm") return true;   // wormdeath: its 'worm' ty 'die' event draws its one death
            var p = EventPoint(e, false, 0);
            if (!Near(p, Mathf.Max(60f, rts.Distance * 3f))) return true;
            var kind = HordeTypes.KindOf(e.UnitType);
            bool big = kind == CreatureKind.Mauler || kind == CreatureKind.Colossus || kind == CreatureKind.Hive || kind == CreatureKind.Broodsac
                || kind == CreatureKind.Bloater || kind == CreatureKind.Heart;
            fx.BlightGore(p, big ? .05f : .022f, big);
            if (kind == CreatureKind.Colossus) audioDirector?.Play("blight_roar", p, big ? .9f : .45f, big ? 5f : 2.5f, 2, rts.Distance);   // tidemass: no screech for the rest
            audioDirector?.Play("blight_wet", p, .7f, 2f, 1, rts.Distance);
            if (kind == CreatureKind.Colossus) { fx.Shake = Mathf.Max(fx.Shake, .2f); hordeHud?.Announce("COLOSSUS FELLED", "", new Color(.72f, .86f, .3f), time, "BOSS SLAIN"); }
            return true;
        }

        /// <summary>Darker, sicker, hazier light in a horde match, deepening with the pressure; restored afterwards.</summary>
        void HordeMood(float pressure, float dt)
        {
            float target = hordeState.Active && phase == Phase.Playing ? BlightGloomTarget(pressure) : 0f;   // blightatmo: eased back in the breather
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

        // ---- Flame Squad (blight-client 2026-12-14, docs/blight/HORDE_PACKS.md §1.4): the jet and the burning ground
        struct Blaze { public float X, Z, R, Until, Next, Start; }
        readonly Blaze[] blazes = new Blaze[96];
        int blazeCount;
        float flamerCone = -1f;
        readonly float4[] wandBuf = new float4[3];   // flame2 pass 2: the volley's flame troopers (UnitRenderer.FlameTroopers)
        // fb/flames: when each flamethrower turret last fired (the 'flames' captures wait for a fresh volley; a handful of turrets)
        readonly System.Collections.Generic.Dictionary<int, float> turretFlameAt = new System.Collections.Generic.Dictionary<int, float>();

        /// <summary>A flamer volley ('fire' with weapon flamer): a jet over the cone from the squad toward its target.</summary>
        void Flamer(SE.Core.Protocol.CombatEvent e, float3 muzzle, float3 target)
        {
            // fb/turrets: a flamethrower turret's jet leaves its nozzle (CityRenderer.TryMuzzle); -perf-off turretflame draws none
            bool turret = session.Structures.Buildings.ContainsKey(e.Shooter);
            if (turret && SE.Runtime.PerfFlags.OffTurretFlame) return;
            if (flamerCone < 0f) flamerCone = Mathf.Max(.1f, SE.Core.Protocol.ProtocolDecoder.Float(session.Defs?["WEAPONS"]?["flamer"]?["cone"], .42f));
            // flame2 pass 2: a rifle squad's flame troopers each throw their own stream from the wand (where they were last
            // drawn up close); the first is the lead jet with the landing fire, smoke and splashes. Further out, or a
            // Flame Squad, one stream from the squad's muzzle.
            int men = turret ? 0 : units.FlameTroopers(e.Shooter, time, wandBuf);
            // fb/flames: the stream ends at the weapon's reach (actionUnitUpgrades: turret 2.3, 2.7 from level II; troopers up to 2.4)
            // and a turret's projector throws a heavier jet than a trooper's wand, heavier at each level
            int flameLevel = turret && session.Structures.Buildings.TryGetValue(e.Shooter, out var flameTurret) ? Mathf.Clamp(flameTurret.Level, 1, 3) : 0;
            float flameReach = turret ? (flameLevel >= 2 ? 2.85f : 2.45f) : 2.55f, flameBulk = turret ? 1.1f + .15f * flameLevel : 1f;
            // fb/firelook: a turret's jet leaves the nozzle along the barrel as drawn (the head may still be slewing round)
            bool turretTurning = false;
            if (turret && !SE.Runtime.PerfFlags.OffFlameSpread && city.TryMuzzleAsDrawn(e.Shooter, target, out var drawnMuzzle, out float barrel))
            {
                float tdx = session.World.Grid.DxWrap(drawnMuzzle.x, target.x), tdz = target.z - drawnMuzzle.z;
                // a head still swinging round to its target (more than ~20 degrees off) holds this jet: never a jet sideways
                turretTurning = math.abs(Mathf.DeltaAngle(barrel * Mathf.Rad2Deg, math.atan2(tdx, tdz) * Mathf.Rad2Deg)) > 20f;
                float dist = math.min(math.length(new float2(tdx, tdz)), flameReach);
                muzzle = drawnMuzzle;
                target = new float3(muzzle.x + math.sin(barrel) * dist, target.y, muzzle.z + math.cos(barrel) * dist);
            }
            if (men == 0 && !turretTurning) fx.FlamerJet(turret ? muzzle : muzzle + new float3(0, -.02f, 0), target, turret ? flamerCone * .8f : flamerCone, turret ? 1.25f : 1.1f, true, flameReach, flameBulk);
            // fb/firelook (2026-12-29, user: "make sure they only leave the direction the unit is facing and from the actual
            // unit"): each stream leaves the man's own wand and runs along the way he faces (the renderer turns a flame trooper
            // to his target), reaching as far as the target. A man still turning (more than ~55 degrees off) holds his fire this
            // volley; if every man is, the best-facing one fires, but never sideways or behind him. -perf-off flamespread: the old
            // streams straight at the target.
            bool spreadOn = !SE.Runtime.PerfFlags.OffFlameSpread;
            int lead = -1; float bestDot = -2f;
            for (int m = 0; m < men && spreadOn; m++)
            {
                var foot = wandBuf[m].xyz;
                var toT = math.normalizesafe(new float3(target.x - foot.x, 0, target.z - foot.z), new float3(0, 0, 1));
                float dot = math.dot(toT, new float3(math.sin(wandBuf[m].w), 0, math.cos(wandBuf[m].w)));
                if (dot > bestDot) { bestDot = dot; lead = m; }
            }
            bool fired = false;
            for (int m = 0; m < men; m++)
            {
                var foot = wandBuf[m].xyz;
                var toTarget = new float3(target.x - foot.x, 0, target.z - foot.z);
                var aim = math.normalizesafe(toTarget, new float3(0, 0, 1));
                var at = target + new float3(aim.z, 0, -aim.x) * ((m - (men - 1) * .5f) * .07f);   // each man's stream lands beside the last
                if (spreadOn)
                {
                    var facingDir = new float3(math.sin(wandBuf[m].w), 0, math.cos(wandBuf[m].w));
                    float dot = math.dot(aim, facingDir);
                    if (dot < .57f && !(m == lead && dot > 0f)) continue;   // turning toward it still (or facing away): no stream
                    if (dot < .57f && fired) continue;
                    aim = facingDir;
                    float reach = math.min(math.length(toTarget), flameReach);
                    at = foot + aim * reach; at.y = target.y;
                }
                var wand = foot + aim * .028f + new float3(0, .03f, 0);
                fx.FlamerJet(wand, at, flamerCone, 1.1f, !fired, flameReach, !fired ? .85f : .7f);
                fired = true;
            }
            if (!turret)
            {
                units.NoteFlame(e.Shooter, time);   // flame2: its flame troopers swap the rifle for the wand (UnitRenderer.ManTorso)
                units.NoteShot(e.Shooter, e.Target, time, new Vector2(target.x, target.z));
            }
            else { units.NoteShot(0, e.Target, time, null); if (fbShotsStarted) turretFlameAt[e.Shooter] = time; }
            audioDirector?.Play("flame", muzzle, .8f, 2.5f, 2, rts.Distance);
        }

        /// <summary>A 'blaze' event: ground at (x, z) burns for the given seconds (renewed if it already burns there).</summary>
        void NoteBlaze(float x, float z, float r, float seconds)
        {
            for (int i = 0; i < blazeCount; i++)
            {
                ref var b = ref blazes[i];
                float dx = b.X - x, dz = b.Z - z;
                if (dx * dx + dz * dz < .04f) { b.Until = Mathf.Max(b.Until, time + seconds); return; }
            }
            if (blazeCount >= blazes.Length) return;
            blazes[blazeCount++] = new Blaze { X = x, Z = z, R = Mathf.Max(.2f, r), Until = time + seconds, Next = time, Start = time };
            var p = new float3(x, session.World.GroundHeight(x, z), z);
            if (Near(p, Mathf.Max(60f, rts.Distance * 3f))) { fx.Ignite(p, Mathf.Max(.2f, r)); audioDirector?.Play("fire_crackle", p, .6f, 3f, 1, rts.Distance); }
        }

        void TickBlazes()
        {
            float reach = Mathf.Max(60f, rts.Distance * 3f);
            for (int i = blazeCount - 1; i >= 0; i--)
            {
                ref var b = ref blazes[i];
                if (time > b.Until) { blazes[i] = blazes[--blazeCount]; continue; }
                if (time < b.Next) continue;
                b.Next = time + .12f;
                var p = new float3(b.X, session.World.GroundHeight(b.X, b.Z), b.Z);
                if (!Near(p, reach)) continue;
                // full strength, dying down over the last two seconds
                fx.BurningGround(p, b.R, Mathf.Clamp01((b.Until - time) / 2f));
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
            mireSurface?.Dispose(); mireBodies?.Dispose(); mireWorms?.Dispose(); mireSpires?.Dispose(); mireStrains?.Dispose(); mireStrains = null; mireObst?.Dispose(); mireSurface = null; mireBodies = null; mireWorms = null; mireSpires = null; mireObst = null;
            hordeRenderer?.Dispose(); hordeHud?.Dispose(); hordeAudio?.Dispose(); hordeTelegraphs?.Dispose();
            hordeMinimap?.Attach(null, false);
            DisposeBlightAtmo();
        }
    }
}
