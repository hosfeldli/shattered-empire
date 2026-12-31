namespace SE.Runtime
{
    /// <summary>
    /// Diagnostic switches for A/B performance measurements (docs/performance). Each one restores the code path that
    /// an optimisation replaced, so one build can measure before and after under identical conditions. Set from the
    /// command line with -perf-legacy geometry,streets,spoil,territory,basekey,trees,unitcull,compose,decode,unitbounds,unitlod,turrets,unitui,
    /// cascades,gpucull,cityregions,unitjobs,unitemit,snapbin
    /// (or all); all off in normal play.
    /// </summary>
    public static class PerfFlags
    {
        /// <summary>Apply geometry updates immediately, blocking on running terrain jobs (ClientSession.Geometry).</summary>
        public static bool LegacyGeometry;
        /// <summary>Compose every cell's streets from scratch (no CityRenderer street cache).</summary>
        public static bool LegacyStreets;
        /// <summary>Re-place all crater spoil on every warzone rebuild (no per-tile cache).</summary>
        public static bool LegacySpoil;
        /// <summary>Rebuild the territory textures synchronously on the main thread.</summary>
        public static bool LegacyTerritory;
        /// <summary>Base compound cache keyed on the map-wide road revision and maturity; lanes always re-published.</summary>
        public static bool LegacyBaseKey;
        /// <summary>Pass 2: one shared no-tree flag for towns and battle wasteland, and trees re-derived from the current (capped) crater list (TerrainRenderer).</summary>
        public static bool LegacyTrees;
        /// <summary>Pass 2: build every unit's detailed model and figures across the whole map, not just those in view (UnitRenderer).</summary>
        public static bool LegacyUnitCull;
        /// <summary>fb/lateperf: bodies at rest cast shadows again (UnitRenderer.Casualties.cs). <c>-perf-legacy bodyshadows</c>.</summary>
        public static bool LegacyBodyShadows;
        /// <summary>fb/lateperf: the trench pump spends its slowest piece every frame again (TrenchRenderer.Pump). <c>-perf-legacy trenchpump</c>.</summary>
        public static bool LegacyTrenchPump;
        /// <summary>fb/lateperf2: every road query walks every base's compound lanes again (RoadCurve.RoadDistance). <c>-perf-legacy roadlanes</c>.</summary>
        public static bool LegacyRoadLanes;
        /// <summary>fb/lateperf2: rigged soldier batches under 256 figures draw every figure at its full mesh again (no GPU LOD). <c>-perf-legacy soldierlod</c>.</summary>
        public static bool LegacySoldierLod;
        /// <summary>fb/lateperf2: map-wide compute-culled batches take the GPU path only from 256 instances again (InstanceBatch). <c>-perf-legacy shadows2</c>.</summary>
        public static bool LegacyShadows2;
        /// <summary>Pass 2: compose each dirty city cell start to finish in one frame, coupled base cells together (no time slicing, CityRenderer.Slicing.cs).</summary>
        public static bool LegacyCompose;
        /// <summary>Scale phase 2: unit batches keep the fixed 1e5 bounds (drawn by the camera and every shadow cascade wherever they are).</summary>
        public static bool LegacyUnitBounds;
        /// <summary>Scale phase 2: no unit distance LOD (full figures and detailed vehicles across the tactical view), no unit shadow cut, no strategic badge culling.</summary>
        public static bool LegacyUnitLod;
        /// <summary>Scale phase 2: every defense turret head on the map built and drawn each frame with 1e5 bounds (CityRenderer.Defenses.cs).</summary>
        public static bool LegacyTurrets;
        /// <summary>Scale phase 2: per-unit UI loops (hover pick, health bars, cursor, engine sounds) walk every unit, off-screen ones included.</summary>
        public static bool LegacyUnitUi;
        /// <summary>Client phase 3: the URP asset's cascade splits as they are (not remapped past the telephoto offset; Atmosphere.FollowCascadeSplits), and 2 cascades on every tier.</summary>
        public static bool LegacyCascades;
        /// <summary>Client phase 3: batches marked GpuCull draw every instance with RenderMeshPrimitives (no compute frustum / distance cull, no GPU LOD lists; GpuCulling.cs).</summary>
        public static bool LegacyGpuCull;
        /// <summary>Client phase 3: city cells drawn one batch per part per cell (no merged region batches, CityRenderer.Regions.cs).</summary>
        public static bool LegacyCityRegions;
        /// <summary>Client phase 3: unit pass 1 (positions, phases, squad springs) on the main thread for every slot, no Burst job (UnitRenderer.Jobs.cs).</summary>
        public static bool LegacyUnitJobs;
        /// <summary>Client phase 3 (B1): unit pass 2 builds every instance on the main thread (ground heights, simple squad figures, hull + turret bodies and team rings; no Burst emission, UnitRenderer.Emit.cs).</summary>
        public static bool LegacyUnitEmit;
        /// <summary>fb/midfps: every squad handed to the Burst emitter also built again on the main thread by AddSquad (the
        /// trailer pass 3 regression: its simple figures drawn twice and its men stepped twice a frame).</summary>
        public static bool LegacySquadTwice;
        /// <summary>fb/midfps: every rigged squad rebuilt every frame (no every-2nd/3rd-frame rebuild of distant squads, UnitRenderer.Slicing.cs).</summary>
        public static bool LegacySquadSlice;
        /// <summary>fb/midfps: the old detailed-vehicle distances (34 on High: multi-part vehicles across the whole operational view).</summary>
        public static bool LegacyVehicleLod;
        /// <summary>fb/midfps: the detailed tracked vehicles' track links placed on the main thread (no Burst track job, UnitRenderer.Tracks.cs).</summary>
        public static bool LegacyTrackJob;
        /// <summary>fb/squadjob: build the rigged squads on the main thread (no Burst RigJob, UnitRenderer.RigJob.cs).</summary>
        public static bool LegacyRigJob;
        /// <summary>fb/farfps: the silo blast doors rebuilt every frame (no rebuild-on-change, CityRenderer.SiloDoors.cs). <c>-perf-legacy silodoors</c>.</summary>
        public static bool LegacySiloDoors;
        /// <summary>fb/farfps: AnimateTurrets as before (head batches looked up by name per turret and frame, culled by the box test of every wrap image; CityRenderer.Defenses.cs). <c>-perf-legacy turretanim</c>.</summary>
        public static bool LegacyTurretAnim;
        /// <summary>fb/farfps: the city's built-hex and street-parcel maps rebuilt every frame a cell is dirty (CityRenderer.UpdateCells). <c>-perf-legacy occupancy</c>.</summary>
        public static bool LegacyOccupancy;
        /// <summary>fb/farfps: every aircraft samples the ground along its track ahead every frame (UnitRenderer.Flight.cs FollowTerrain). <c>-perf-legacy airlook</c>.</summary>
        public static bool LegacyAirLook;

        // ---- 2026-12-19 (feedback-pass verification: a frame-time regression to bisect). -perf-off a,b,...: each switch turns
        // one recent feature OFF (not a legacy path) so one build measures what it costs. All on in normal play.
        /// <summary>No clear-weather cloud deck (R2, Atmosphere: Ultra only by default).</summary>
        public static bool OffClouds;
        /// <summary>No shrubs, scrub or hedgerows (the TerrainRenderer understory batch).</summary>
        public static bool OffShrubs;
        /// <summary>No boulders (R13, TerrainRenderer rocks batch).</summary>
        public static bool OffRocks;
        /// <summary>Half the tree density (about the forest density before R12).</summary>
        public static bool OffDensity;
        /// <summary>No trees drawn at all (their total cost).</summary>
        public static bool OffTrees;
        /// <summary>Far water drawn with the near material (no G2 lift, narrowing or meander).</summary>
        public static bool OffRiverFar;
        /// <summary>No wildfire flames, embers, smoke or lights (EffectsRenderer.Wildfire).</summary>
        public static bool OffWildfire;
        /// <summary>No shadows from trees and rocks.</summary>
        public static bool OffTreeShadows;
        /// <summary>2026-12-20 (mirepile): the Mire does not pile against trees, walls and buildings (no MireObstacles field).</summary>
        public static bool OffMirePile;
        /// <summary>2026-12-22 (lighting): no contact-shadow blobs under units (UnitRenderer.ContactShadows.cs).</summary>
        public static bool OffContact;
        /// <summary>fb/construct: the old construction sites (squashed body, posts) instead of the staged generic building site (CityRenderer.Construction.cs).</summary>
        public static bool OffConstruct;
        /// <summary>2026-12-22 (lighting): no effect lights on surfaces (EffectsRenderer.Lights.cs) / no fire ground glow (Wildfire).</summary>
        public static bool OffFxLights, OffFireGlow;
        /// <summary>2026-12-22 (grain): no SSAO at all / the old SSAO noise (blue noise, medium blur) / the old sharp close ground photo mips.</summary>
        public static bool OffSsao, OffAoFix, OffDetailSoft;
        /// <summary>2026-12-23 (artaudit): no master-material response (SEMaterials.hlsl: roughness ranges, brightness band, grime and dust); before/after captures.</summary>
        public static bool OffMaster;
        /// <summary>2026-12-23 (shadows): the near shadow cascade is not fitted to the zoom (Atmosphere.FollowCascadeSplits): the old coarse close-in shadows.</summary>
        public static bool OffTightCascade;
        /// <summary>2026-12-23 (roads): the open-country roads as before the roads pass (x-only height pad, no crease lift, square-on hex edges, width steps, the old dirt track look).</summary>
        public static bool OffRoadFix;
        /// <summary>2026-12-22 (blightatmo): no Blight weather (the darker, greener sky, the night waves' dark, the shade over a dense mass); the old pressure dim stays.</summary>
        public static bool OffBlightSky;
        /// <summary>2026-12-22 (blightatmo): no spore haze drifting over the slick (EffectsRenderer.BlightAtmo particles).</summary>
        public static bool OffSporeHaze;
        /// <summary>2026-12-22 (blightatmo): no corruption of the land under long-held slick (MireCorruption texture; the shaders skip it).</summary>
        public static bool OffCorruption;
        /// <summary>2026-12-22 (blightatmo): no night-wave lights (illumination flares and muzzle-flash lights, BlightNight).</summary>
        public static bool OffNightLights;
        /// <summary>2026-12-22 (blightatmo): no extra Blight sound layers (heavy-fire gunfire and screams, wet bursts in the mass, the arrival drone, horn and rumble).</summary>
        public static bool OffBlightAudio;
        /// <summary>fb/music 2026-12-28: no reverb of the space around the listener (AudioDirector.Music.cs UpdateReverb).</summary>
        public static bool OffAudioReverb;
        /// <summary>fb/tidemass (2026-12-29): the Black Tide as a crowd of persistent creatures on a corrupted-ground film (MireCrowd); off:
        /// the old heap of tar with bodies drawn per hex (the before shots). tidedust: the dust and splatter the crowd kicks up;
        /// tidecollide: its collisions with structures and each other (the bodies walk through, as a check of the cost).</summary>
        public static bool OffTideCrowd, OffTideDust, OffTideCollide, OffTideGpu, OffTideFlock, OffStrainRing;   // tideflock: the Swarm as one body, not a flock of birds; strainring: no ground rings   // tidegpu: the Burst crowd instead of the GPU one
        /// <summary>fb/cleanup 2026-12-22: aircraft sit at a fixed height over the ground under them (no slow terrain reference, UnitRenderer.Flight.cs).</summary>
        public static bool OffAirTerrain;
        /// <summary>fb/matchreport 2026-12-22: no counter markers or adaptation notices (Hud.Counters.cs) and the old army-only post-match chart (before captures).</summary>
        public static bool OffCounters, OffMatchReport;
        /// <summary>2026-12-22 (blightfx): none of the Mire's damage and fire effects (craters, lanes, collapses, husks, tar stains, hit flashes, burning bodies, fire columns, scorch, the Worm's surfacing and core, the spires' swell and slump): the before shots.</summary>
        public static bool OffBlightFx;
        /// <summary>blightfx (2026-12-22): -perf-off mirealign: the Mire drawn as before the alignment fix (the slick blended over
        /// the whole send interval, emptied hexes slumping for 1.3 s, rounds ending on the ground at the knot) for a before shot.</summary>
        public static bool OffMireAlign;
        /// <summary>mapevents turret pass (2026-12-23): -perf-off turretui: the perimeter wheel without the sandbag position's turret wedge,
        /// the path and upgrade side cards and the perimeter hover roles (the before shots).</summary>
        public static bool OffTurretUi;
        /// <summary>airctl 2026-12-28: -perf-off airctl: no air wing chip, no aircraft/ground split buttons, no escort button, no air
        /// order lines and the old aircraft click radius (the before shots).</summary>
        public static bool OffAirCtl;
        /// <summary>fb/readable 2026-12-23: no unit icons or ground team rings (the old strategic badges and enemy glyphs), the old small counter tags (before shots).</summary>
        public static bool OffReadable;
        /// <summary>fb/icons 2026-12-23: the unit icons as 0.13.0 shipped them (per-frame grid clusters, no tracking or glide, appearing from 17) for before shots.</summary>
        public static bool OffIconSmooth;
        /// <summary>2026-12-22 (explosions): the old procedural blasts (no simulated fireball and smoke sprites, dirt plumes, calibre table or blast light budget; EffectsRenderer.Explosions).</summary>
        public static bool OffExplosionFx;
        /// <summary>trailer pass 3: -perf-off battlefx: muzzle flashes, impact dust and gun smoke at their old fixed sizes (no zoom scaling).</summary>
        public static bool OffBattleFx;
        /// <summary>Body cam 2026-12-23: no eye button or hotkey (the unit's point of view cannot be opened).</summary>
        public static bool OffBodycam;
        /// <summary>Body cam 2026-12-23: the view opens without its footage look (lens, grade, noise, static; BodyCamPost).</summary>
        public static bool OffBodycamFx;
        /// <summary>fb/cinecam 2026-12-28: -perf-off battlecam: no battle camera, no interest field and no match recap.</summary>
        public static bool OffBattleCam;
        /// <summary>Foliage2 2026-12-23: the first-generation vegetation (build_trees.py / build_shrubs.py models and FoliageAtlas, the old
        /// grass tufts on InstancedLit): before shots and the A/B frame time of the new trees, shrubs and grass.</summary>
        public static bool OffFoliage2;
        /// <summary>fb/deaths 2026-12-24: bodies as before (one per squad killed, 96 kept for 22 s, close zoom only): the A/B frame time.</summary>
        public static bool OffDeaths;

        // trailer pass 4 (2026-12-25): each graphics addition has its own switch for before shots and A/B frame times
        /// <summary>trailer pass 4: -perf-off camfloor: no cameras ride over the Mire heap (CameraFloor).</summary>
        public static bool OffCamFloor;
        /// <summary>trailer pass 4: -perf-off soldier2: no close soldiers: slimmer proportions, fabric/webbing/helmet materials and detail maps (CloseSoldier2).</summary>
        public static bool OffSoldier2;
        /// <summary>trailer pass 4: -perf-off clothflag: no the captured flag as cloth with an emblem (was waving boards).</summary>
        public static bool OffClothFlag;
        /// <summary>trailer pass 4: -perf-off lensfx: no body cam depth of field, turn blur, lens dirt and grain.</summary>
        public static bool OffLensFx;
        /// <summary>trailer pass 4: -perf-off smokelight: no light shafts in smoke and dust, rim-lit smoke, fire and blast light on the ground.</summary>
        public static bool OffSmokeLight;
        /// <summary>trailer pass 4: -perf-off blast2: no dirt column, shock ring, debris, near-camera shake, lasting scorch marks.</summary>
        public static bool OffBlast2;
        /// <summary>trailer pass 4: -perf-off ground2: no trampled snow, footprints, churned mud, craters filling with water or snow.</summary>
        public static bool OffGround2;
        /// <summary>trailer pass 4: -perf-off vehfx: no track scroll and suspension, dust trails, damage smoke and burning wrecks.</summary>
        public static bool OffVehFx;
        /// <summary>trailer pass 4: -perf-off bldcollapse: no buildings collapse in stages to rubble.</summary>
        public static bool OffBldCollapse;
        /// <summary>fb/rubble (2026-12-25): -perf-off rubble: no rubble heaps, crushed-wreck scrap, wreck smoulder, dust aprons or
        /// passability marks (WarzoneRenderer.Rubble.cs); wrecks guess the thrown turret again. The 0.15.0 look, for before captures and A/B.</summary>
        public static bool OffRubble;
        /// <summary>trailer pass 4: -perf-off mirewet: no the Mire close up: wet gloss, blooming embers, livelier creatures.</summary>
        public static bool OffMireWet;
        /// <summary>trailer pass 4: -perf-off splash: no shell splashes on water and shoreline foam.</summary>
        public static bool OffSplash;
        /// <summary>trailer pass 4: -perf-off grade2: no the shared contrast, colour and bloom grade.</summary>
        public static bool OffGrade2;
        /// <summary>trailer pass 4: -perf-off tactical: no combat/tactical zoom readability: silhouettes, team tint, contact shadows.</summary>
        public static bool OffTactical;

        /// <summary>fb/battlefx (2026-12-25): -perf-off plumes: no persistent smoke columns over burning wrecks, damaged buildings and
        /// fresh ruins (EffectsRenderer.Plumes.cs); the old small fires and thin puffs.</summary>
        public static bool OffPlumes;
        /// <summary>fb/battlefx: -perf-off wreckfx: wrecks keep the old light char and small scorch (WarzoneRenderer.Wreck).</summary>
        public static bool OffWreckFx;
        /// <summary>fb/battlefx: -perf-off ruinfx: ruins and damaged buildings without the standing broken walls, frames and
        /// burning breaches; rubble keeps its old tints.</summary>
        public static bool OffRuinFx;
        /// <summary>fb/battlefx: -perf-off haze2: the battle haze thinned away at tactical zoom as before (EffectsRenderer.Battle.cs).</summary>
        public static bool OffHaze2;
        /// <summary>fb/battlefx: -perf-off craterfx: no crater and scorch decals over the server's craters.</summary>
        public static bool OffCraterFx;
        /// <summary>fb/fxweak (2026-12-25): -perf-off fxweak: the destruction fixes of the fxweak pass off (warm collapse dust with a
        /// debris skirt, crater and dust decals drawn under units with their own textures, broken breach ends and spill, brick
        /// rubble material, wider wreck columns and the field smoke). -perf-off fieldsmoke: only the lasting field smoke off.</summary>
        public static bool OffFxWeak;
        public static bool OffFieldSmoke;
        /// <summary>fb/craters: shell craters as one shared field of damaged ground (CraterField); off: the fxweak crater decals.</summary>
        public static bool OffCraters;
        /// <summary>fb/baseground: one material scheme for a held base's ground (gravel hardstand, concrete aprons, marked asphalt roads,
        /// neutral plot markings, a soft edge into the land); off: the base-art yard as it was.</summary>
        public static bool OffBaseGround;
        /// <summary>fb/turrets (2026-12-26): -perf-off defslots: no blue defence-slot outlines on the ground (CityRenderer.DefenceSlots.cs).
        /// -perf-off turret2: the old turret models (sandbag-collared bodies, the 0.15.0 heads). -perf-off turretflame: no flame jets or
        /// burning ground from flamethrower turrets (the server still deals the damage).</summary>
        public static bool OffDefenceSlots, OffTurret2, OffTurretFlame;
        /// <summary>fb/buildfeel (2026-12-28): -perf-off defdress: no defence dressing (crates, camo nets, crew, damage debris;
        /// CityRenderer.DefenceDress.cs). -perf-off buildfeel: that and the placement feel too (drag lines, line snap, auto-facing,
        /// the settle stamp, the turret waking on completion).</summary>
        public static bool OffDefenceDress, OffBuildFeel;
        /// <summary>fb/flames (2026-12-26): -perf-off flames: every fire drawn as it was at 2b8794e8 (flamethrower jets, burning
        /// buildings and wrecks, burning ground, wildfire and Mire fire tongues): no layered flame volumes, rolling fireballs,
        /// fire-lit smoke, ground heat glow or heat lights under building and wreck fires, and the old flipbook and ribbon shading.</summary>
        public static bool OffFlames;
        /// <summary>fb/jank (2026-12-27): -perf-off gunlay: the SP gun's barrel back at its fixed 14 deg lay, shells from the old fixed
        /// muzzle offset on the old arc (no barrel elevation, no barrel-true muzzle or launch direction). -perf-off shelltrail: no
        /// shell trail (smoke thread and fuze glow). -perf-off gunblast: the old, smaller artillery launch (no smoke ring, dust kick,
        /// shake or extra recoil). -perf-off arty: all three.</summary>
        public static bool OffGunLay, OffShellTrail, OffGunBlast;
        /// <summary>fb/unitexit (2026-12-28) A/B switches: -perf-off tilt (the hull tilt as before: terrain only, roll the wrong
        /// way), gates (city wall gates drawn open and still), doors (no facility door animation, the short old roll-out).
        /// -perf-off unitexit: all three.</summary>
        public static bool OffTilt, OffGates, OffDoors;
        /// <summary>fb/lateperf (2026-12-27) diagnostics: -perf-off shafts (no sun shafts), shroudfull (the half-resolution shroud on
        /// Ultra too), softhigh (the pipeline soft-shadow filter on Ultra).</summary>
        public static bool OffShafts, OffShroudFull, OffSoftHigh;
        /// <summary>fb/polishfx (2026-12-28), each the old look back for before/after shots (-perf-off polishfx: all of them):
        /// mirelight (effect lights burn hot discs into the Mire tide), rubble2 (the smooth rubble mounds and whole wall panels lying
        /// flat at a breach), artyflash (the howitzer's wide, hot launch light), shelltrail2 (the shell trail at a fixed width),
        /// flamecards (flame tongues as flat cards at ruin angles), flamereach (the jet drawn past a target that backed away),
        /// springclear (the haze and grey cloud floor kept in clear weather), wintertone (the bright, pale winter grade and unit
        /// snow), foam (the faint shore foam), siteferns (woodland-floor ferns inside a construction or slot clearing).</summary>
        public static bool OffMireLight, OffRubble2, OffArtyFlash, OffShellTrail2, OffFlameCards, OffFlameReach, OffSpringClear, OffWinterTone, OffFoam, OffSiteFerns;
        /// <summary>fb/defpass2 (2026-12-28), the old look back for before/after shots and cost checks (-perf-off defpass2: all):
        /// walls2 (the thin city wall, its old damage and plain gates), trench2 (the old trench colours, the gappy front bags and
        /// wire). The defence bodies' new models (tools/blender/build_defense_bodies.py) have no switch: compare an older build.</summary>
        public static bool OffWalls2, OffTrench2;
        /// <summary>fb/terrainlook (2026-12-28): -perf-off relief (or terrainlook): no relief shading on the ground (no hillshade, hollow
        /// shade or height tint; Landscape/ReliefField.cs builds nothing), the ground lit as before.</summary>
        public static bool OffRelief;
        /// <summary>fb/terrainlook: -perf-off sitetrucks (the construction lorries as the old wheelless body with yellow or grey markings),
        /// unitwrecks (wrecks as the older typed wreck models instead of the live vehicle models burnt out). -perf-off terrainlook: all.</summary>
        public static bool OffSiteTrucks, OffUnitWrecks;
        /// <summary>fb/defpass3 (2026-12-28), the runtime parts of the defence upgrade (-perf-off defpass3: all): deftrim (the turret
        /// heads' team-painted panels, one more instance per visible head), samradar (the SAM site's turning search radar).
        /// The new heads, bodies and walls have no switch (walls2 still draws the pre-defpass2 wall): compare an older build.</summary>
        public static bool OffDefTrim, OffSamRadar;
        /// <summary>fb/wrecks (2026-12-28): -perf-off wreck2: the burnt live-model wrecks as fb/terrainlook left them (crew aboard,
        /// gun level, tracks and wheels on, the camouflage-like burn) instead of the stripped, damaged and blackened hulls.</summary>
        public static bool OffWreck2;
        /// <summary>fb/firelook (2026-12-29), each also under -perf-off firelook: firegrade (the fire colour as before: no ACES
        /// retune, no per-time-of-day emissive), flameflow (the flame flipbook's plain crossfade instead of the motion-vector
        /// blend), firesmoke6 (fire smoke as flat puffs instead of six-way lit), burnfront (the hex-blocky burn on the ground
        /// instead of the feathered front, ember band and smoulder), crownburn (burning trees without the crown burn-away and
        /// ember-speckled trunks), firelightmap (no fire light map: fires light only through the 32 fx lights), burnstages
        /// (building and vehicle fires as before), firefar (no far-zoom fire cards and big wind-driven embers), burndeath
        /// (infantry killed by fire play the plain die_burn: no runner, flailer, engulfing flames or charring), flamespread (a
        /// squad's flamethrower men are its first men, and each jet goes straight at the target whichever way he faces),
        /// firesheet (no flame sheets or fronts: KeepSheet and KeepFront draw nothing, callers keep their bodies), fireshape
        /// (fire bodies keep the plain column: no sub-flames, curved lean, saw-tooth top, budding clumps or zone colour), firestrip (no baked front strips or ground front line at combat zoom: the volume fronts at every zoom), firefield (the fronts on the burning hexes' edges as before, not on the arrival field's contour; the ground's burn per hex).</summary>
        public static bool OffFireGrade, OffFlameFlow, OffFireSmoke6, OffBurnFront, OffCrownBurn, OffFireLightMap, OffBurnStages, OffFireFar, OffBurnDeath, OffFlameSpread, OffFlameProc, OffFlameTongue, OffFireVolume, OffFireBody, OffFireSheet, OffFireShape, OffFireStrip, OffFireField;
        /// <summary>fb/buildingfire (2026-12-29), each also under -perf-off buildingfire: bldseats (a burning building's flames as
        /// fb/firelook left them: seats on random wall faces instead of out of its real windows and along its roof line, no surge,
        /// no collapse sparks), bldsurface (no persistent char spreading from the fire's origin, no deep-orange window glow, no soot
        /// streaks over the openings: the light-map char), vehfire2 (a burning vehicle or wreck as before: one flame body or
        /// short-lived flames on the deck instead of steady flames from its hatches, cabin and engine deck). The rework (the user:
        /// "the fire is way too fast and very cylindrical always"): bldinterior (no room fires behind the windows, no glowing
        /// cracks in the char), collapse2 (a collapse as before: no gout, no rubble fire decaying to smoulder), flamejet2 (the
        /// flamethrower jet and its landing as before: haze, ground glow, teardrop flames), napalm2 (burning ground as before:
        /// particle flames instead of a low sooty pool of flamelets), bldlight (no extra light from burning windows and roofs into
        /// the fire light map).</summary>
        public static bool OffBldSeats, OffBldSurface, OffVehFire2, OffBldInterior, OffCollapse2, OffFlameJet2, OffNapalm2, OffBldLight;
        /// <summary>fb/treelook (2026-12-29), the old tree look back for before/after shots and cost checks (-perf-off treelook: all):
        /// impostors (the cross-card band past 36 and the specks past 150 instead of the baked impostors), treefade (hard per-chunk
        /// LOD switches instead of the dithered per-tree crossfade), canopyshade (no crown shade on the ground past the tree shadow
        /// band), treeshape (no per-tree crown warp, lean, bare trees or forest-edge saplings), treepush (no blast or vehicle lean),
        /// xray (no team silhouettes of own units hidden by trees), canopycut (no cutout over the selected units).</summary>
        public static bool OffImpostors, OffTreeFade, OffCanopyShade, OffTreeShape, OffTreePush, OffXray, OffCanopyCut;
        /// <summary>fb/forestdrive (2026-12-29), -perf-off forestdrive (all): worntracks (no trail / track / dirt road decals from the
        /// server's worn edges), treepush (shared with treelook: also no trees bent aside by heavy hulls), treefell (no trees toppled ahead of a
        /// hull, and the server's felled lanes not cut out of the woods).</summary>
        public static bool OffWornTracks, OffTreeFell;
        /// <summary>fb/groundfix (2026-12-29), -perf-off groundfix: craters under a compound's paving again (no hard ground: units sink into a
        /// crater the cached yard hides), and hulls rest on their centre point (no bridging of a crater narrower than the hull, no crater relief).</summary>
        public static bool OffGroundFix;
        /// <summary>fb/groundfix: worn tracks as the old per-hex decal segments instead of continuous ribbons (-perf-off trackline).</summary>
        public static bool OffTrackLine;
        /// <summary>airflight (2026-12-29), -perf-off airflight (all): jetflight (fixed-wing aircraft drawn the old way: the nose
        /// chasing the server velocity with a lag, the position pulled sideways onto the track), gunnose (the Warthog's cannon from
        /// the old offset point with the nose level, not from its GAU-8 muzzle with the nose on the impacts), airblast (AA missile
        /// detonations as the old small pop, and no mid-air explosion or falling wreck when an aircraft is shot down).</summary>
        public static bool OffJetFlight, OffGunNose, OffAirBlast;
        /// <summary>fb/broadleaf (2026-12-29), -perf-off broadleaf: the F2 oaks, broadleaves, poplars, birches and bushes (a few lobes lit as
        /// balls) instead of the branch-skeleton F3 models, and no edge-on leaf-card fade or soft crown terminator in SE/Foliage.</summary>
        public static bool OffBroadleaf;
        /// <summary>fb/grassgpu (2026-12-29), -perf-off grassgpu: the old instanced tuft cards instead of the GPU blade field
        /// (Rendering/GrassField.cs); grasstrample: the blade field without its trample buffer (troops and vehicles no longer flatten it).</summary>
        public static bool OffGrassGpu, OffGrassTrample;
        /// <summary>fb/bombchevron (2026-12-29), -perf-off bombchevron: a selected bomber's planned run drawn the old way (thin dashed lines,
        /// a dashed footprint box and a dot per bomb) instead of the Tide lanes' gradient chevrons (Commander.AirWing.cs BombRunMark).</summary>
        public static bool OffBombChevron;
        /// <summary>fb/infantryanim (2026-12-29), -perf-off infantryanim: the old infantry motion (a squad-wide flinch on any hit, the
        /// old stance transitions, kneeling men upright on slopes, the simple figures sunk into the ground to kneel) and the old
        /// dig-in marks; foxholes: only the dig-in marks go back (flat pit decals and a thin scrape line at a hashed heading, the
        /// men not in their holes); footmarks: squads trample a line of ground marks again and the IFVs leave none (the old rule).</summary>
        public static bool OffInfantryAnim, OffFoxholes, OffFootMarks;
        /// <summary>fb/treepass (2026-12-30), -perf-off treepass: the F3 broadleaves and bushes with their large painted leaves
        /// (FoliageAtlas2) instead of the F4 models on the leaf sprays (FoliageAtlas3, FoliageLeafN) and their crown light in SE/Foliage.</summary>
        public static bool OffTreePass;
        /// <summary>fb/treepass, -perf-off treefire: burning trees without the glowing line that climbs them, a third of the crowns torching, and none in a hex that has burnt out.</summary>
        public static bool OffTreeFire;

        public static void ParseOff(string list)
        {
            if (string.IsNullOrEmpty(list)) return;
            foreach (var raw in list.Split(','))
            {
                var k = raw.Trim().ToLowerInvariant();
                if (k == "clouds") OffClouds = true;
                if (k == "shrubs") OffShrubs = true;
                if (k == "rocks") OffRocks = true;
                if (k == "density") OffDensity = true;
                if (k == "trees") OffTrees = true;
                if (k == "riverfar") OffRiverFar = true;
                if (k == "wildfire") OffWildfire = true;
                if (k == "treeshadows") OffTreeShadows = true;
                if (k == "mirepile") OffMirePile = true;
                if (k == "contact") OffContact = true;
                if (k == "construct") OffConstruct = true;
                if (k == "fxlights") OffFxLights = true;
                if (k == "fireglow") OffFireGlow = true;
                if (k == "ssao") OffSsao = true;
                if (k == "aofix") OffAoFix = true;
                if (k == "detailsoft") OffDetailSoft = true;
                if (k == "master") OffMaster = true;
                if (k == "tightcascade") OffTightCascade = true;
                if (k == "roadfix") OffRoadFix = true;
                if (k == "blightsky") OffBlightSky = true;
                if (k == "sporehaze") OffSporeHaze = true;
                if (k == "corruption") OffCorruption = true;
                if (k == "nightlights") OffNightLights = true;
                if (k == "blightaudio") OffBlightAudio = true;
                if (k == "audioreverb") OffAudioReverb = true;
                if (k == "tidecrowd") OffTideCrowd = true;
                if (k == "tidegpu") OffTideGpu = true;
                if (k == "tideflock") OffTideFlock = true;
                if (k == "strainring") OffStrainRing = true;
                if (k == "tidedust") OffTideDust = true;
                if (k == "tidecollide") OffTideCollide = true;
                if (k == "airterrain") OffAirTerrain = true;
                if (k == "counters") OffCounters = true;
                if (k == "matchreport") OffMatchReport = true;
                if (k == "blightfx") OffBlightFx = true;
                if (k == "mirealign") OffMireAlign = true;
                if (k == "turretui") OffTurretUi = true;
                if (k == "airctl") OffAirCtl = true;
                if (k == "readable") OffReadable = true;
                if (k == "iconsmooth") OffIconSmooth = true;
                if (k == "explosions") OffExplosionFx = true;
                if (k == "battlefx") OffBattleFx = true;
                if (k == "bodycam") OffBodycam = true;
                if (k == "bodycamfx") OffBodycamFx = true;
                if (k == "battlecam") OffBattleCam = true;
                if (k == "foliage2") OffFoliage2 = true;
                if (k == "deaths") OffDeaths = true;
                if (k == "camfloor") OffCamFloor = true;
                if (k == "soldier2") OffSoldier2 = true;
                if (k == "clothflag") OffClothFlag = true;
                if (k == "lensfx") OffLensFx = true;
                if (k == "smokelight") OffSmokeLight = true;
                if (k == "blast2") OffBlast2 = true;
                if (k == "ground2") OffGround2 = true;
                if (k == "vehfx") OffVehFx = true;
                if (k == "bldcollapse") OffBldCollapse = true;
                if (k == "rubble") OffRubble = true;
                if (k == "mirewet") OffMireWet = true;
                if (k == "splash") OffSplash = true;
                if (k == "grade2") OffGrade2 = true;
                if (k == "tactical") OffTactical = true;
                if (k == "plumes" || k == "destfx") OffPlumes = true;
                if (k == "wreckfx" || k == "destfx") OffWreckFx = true;
                if (k == "ruinfx" || k == "destfx") OffRuinFx = true;
                if (k == "haze2" || k == "destfx") OffHaze2 = true;
                if (k == "craterfx" || k == "destfx") OffCraterFx = true;
                if (k == "fxweak") { OffFxWeak = true; OffFieldSmoke = true; }
                if (k == "fieldsmoke") OffFieldSmoke = true;
                if (k == "craters" || k == "fxweak") OffCraters = true;
                if (k == "baseground") OffBaseGround = true;
                if (k == "defslots" || k == "turrets") OffDefenceSlots = true;
                if (k == "defdress" || k == "buildfeel") OffDefenceDress = true;
                if (k == "buildfeel") OffBuildFeel = true;
                if (k == "turret2" || k == "turrets") OffTurret2 = true;
                if (k == "turretflame" || k == "turrets") OffTurretFlame = true;
                if (k == "flames") OffFlames = true;
                if (k == "gunlay" || k == "arty") OffGunLay = true;
                if (k == "shelltrail" || k == "arty") OffShellTrail = true;
                if (k == "gunblast" || k == "arty") OffGunBlast = true;
                if (k == "tilt" || k == "unitexit") OffTilt = true;
                if (k == "gates" || k == "unitexit") OffGates = true;
                if (k == "doors" || k == "unitexit") OffDoors = true;
                if (k == "shafts") OffShafts = true;
                if (k == "shroudfull") OffShroudFull = true;
                if (k == "softhigh") OffSoftHigh = true;
                bool pf = k == "polishfx";
                if (pf || k == "mirelight") OffMireLight = true;
                if (pf || k == "rubble2") OffRubble2 = true;
                if (pf || k == "artyflash") OffArtyFlash = true;
                if (pf || k == "shelltrail2") OffShellTrail2 = true;
                if (pf || k == "flamecards") OffFlameCards = true;
                if (pf || k == "flamereach") OffFlameReach = true;
                if (pf || k == "springclear") OffSpringClear = true;
                if (pf || k == "wintertone") OffWinterTone = true;
                if (pf || k == "foam") OffFoam = true;
                if (pf || k == "siteferns") OffSiteFerns = true;
                bool dp2 = k == "defpass2";
                if (dp2 || k == "walls2") OffWalls2 = true;
                if (dp2 || k == "trench2") OffTrench2 = true;
                if (k == "relief" || k == "terrainlook") OffRelief = true;
                if (k == "sitetrucks" || k == "terrainlook") OffSiteTrucks = true;
                if (k == "unitwrecks" || k == "terrainlook") OffUnitWrecks = true;
                bool dp3 = k == "defpass3";
                if (dp3 || k == "deftrim") OffDefTrim = true;
                if (dp3 || k == "samradar") OffSamRadar = true;
                if (k == "wreck2") OffWreck2 = true;
                bool fl = k == "firelook";
                if (fl || k == "firegrade") OffFireGrade = true;
                if (fl || k == "flameflow") OffFlameFlow = true;
                if (fl || k == "firesmoke6") OffFireSmoke6 = true;
                if (fl || k == "burnfront") OffBurnFront = true;
                if (fl || k == "crownburn") OffCrownBurn = true;
                if (fl || k == "firelightmap") OffFireLightMap = true;
                if (fl || k == "burnstages") OffBurnStages = true;
                if (fl || k == "firefar") OffFireFar = true;
                if (fl || k == "burndeath") OffBurnDeath = true;
                if (fl || k == "flamespread") OffFlameSpread = true;
                if (fl || k == "flameproc") OffFlameProc = true;
                if (fl || k == "flametongue") OffFlameTongue = true;
                if (fl || k == "firevolume") OffFireVolume = true;
                if (fl || k == "firebody") OffFireBody = true;
                bool bf = k == "buildingfire";
                if (bf || k == "bldseats") OffBldSeats = true;
                if (bf || k == "bldsurface") OffBldSurface = true;
                if (bf || k == "vehfire2") OffVehFire2 = true;
                if (bf || k == "bldinterior") OffBldInterior = true;
                if (bf || k == "collapse2") OffCollapse2 = true;
                if (bf || k == "flamejet2") OffFlameJet2 = true;
                if (bf || k == "napalm2") OffNapalm2 = true;
                if (bf || k == "bldlight") OffBldLight = true;
                if (fl || k == "firesheet") OffFireSheet = true;
                if (fl || k == "fireshape") OffFireShape = true;
                if (fl || k == "firestrip") OffFireStrip = true;
                if (fl || k == "firefield") OffFireField = true;
                bool tl = k == "treelook";
                if (tl || k == "impostors") OffImpostors = true;
                if (tl || k == "treefade") OffTreeFade = true;
                if (tl || k == "canopyshade") OffCanopyShade = true;
                if (tl || k == "treeshape") OffTreeShape = true;
                if (tl || k == "forestdrive" || k == "treepush") OffTreePush = true;
                if (tl || k == "xray") OffXray = true;
                if (tl || k == "canopycut") OffCanopyCut = true;
                bool fd = k == "forestdrive";
                if (fd || k == "worntracks") OffWornTracks = true;
                if (fd || k == "treefell") OffTreeFell = true;
                if (k == "groundfix") OffGroundFix = true;
                if (k == "trackline") OffTrackLine = true;
                bool af = k == "airflight";
                if (af || k == "jetflight") OffJetFlight = true;
                if (af || k == "gunnose") OffGunNose = true;
                if (af || k == "airblast") OffAirBlast = true;
                if (k == "broadleaf") OffBroadleaf = true;
                if (k == "grassgpu") OffGrassGpu = true;
                if (k == "grassgpu" || k == "grasstrample") OffGrassTrample = true;
                if (k == "bombchevron") OffBombChevron = true;
                if (k == "infantryanim") OffInfantryAnim = true;
                if (k == "infantryanim" || k == "foxholes") OffFoxholes = true;
                if (k == "footmarks") OffFootMarks = true;
                if (k == "treepass") OffTreePass = true;
                if (k == "treefire") OffTreeFire = true;
            }
        }

        public static string DescribeOff() =>
            (OffClouds ? "clouds," : "") + (OffShrubs ? "shrubs," : "") + (OffRocks ? "rocks," : "") + (OffDensity ? "density," : "") +
            (OffTrees ? "trees," : "") + (OffRiverFar ? "riverfar," : "") + (OffWildfire ? "wildfire," : "") + (OffTreeShadows ? "treeshadows," : "") + (OffMirePile ? "mirepile," : "") + (OffContact ? "contact," : "") + (OffFxLights ? "fxlights," : "") + (OffFireGlow ? "fireglow," : "") + (OffSsao ? "ssao," : "") + (OffAoFix ? "aofix," : "") + (OffDetailSoft ? "detailsoft," : "") + (OffTightCascade ? "tightcascade," : "") + (OffRoadFix ? "roadfix," : "") +
            (OffConstruct ? "construct," : "") + (OffBlightSky ? "blightsky," : "") + (OffSporeHaze ? "sporehaze," : "") + (OffCorruption ? "corruption," : "") + (OffNightLights ? "nightlights," : "") + (OffBlightAudio ? "blightaudio," : "") + (OffAirTerrain ? "airterrain," : "") + (OffBlightFx ? "blightfx," : "") + (OffMireAlign ? "mirealign," : "") + (OffCounters ? "counters," : "") + (OffMatchReport ? "matchreport," : "") + (OffTurretUi ? "turretui," : "") + (OffAirCtl ? "airctl," : "") + (OffReadable ? "readable," : "") + (OffIconSmooth ? "iconsmooth," : "") + (OffExplosionFx ? "explosions," : "") + (OffBattleFx ? "battlefx," : "") + (OffBodycam ? "bodycam," : "") + (OffBodycamFx ? "bodycamfx," : "") + (OffFoliage2 ? "foliage2," : "") + (OffDeaths ? "deaths," : "") + (OffMaster ? "master," : "") + (OffCamFloor ? "camfloor," : "") + (OffSoldier2 ? "soldier2," : "") + (OffClothFlag ? "clothflag," : "") + (OffLensFx ? "lensfx," : "") + (OffSmokeLight ? "smokelight," : "") + (OffBlast2 ? "blast2," : "") + (OffGround2 ? "ground2," : "") + (OffVehFx ? "vehfx," : "") + (OffBldCollapse ? "bldcollapse," : "") + (OffRubble ? "rubble," : "") + (OffMireWet ? "mirewet," : "") + (OffSplash ? "splash," : "") + (OffGrade2 ? "grade2," : "") + (OffTactical ? "tactical," : "") + (OffPlumes ? "plumes," : "") + (OffWreckFx ? "wreckfx," : "") + (OffRuinFx ? "ruinfx," : "") + (OffHaze2 ? "haze2," : "") + (OffCraterFx ? "craterfx," : "") + (OffFxWeak ? "fxweak," : "") + (OffFieldSmoke ? "fieldsmoke," : "") + (OffCraters ? "craters," : "") + (OffBaseGround ? "baseground," : "") + (OffFlames ? "flames," : "") + (OffGunLay ? "gunlay," : "") + (OffShellTrail ? "shelltrail," : "") + (OffGunBlast ? "gunblast," : "") + (OffShafts ? "shafts," : "") + (OffShroudFull ? "shroudfull," : "") + (OffTilt ? "tilt," : "") + (OffGates ? "gates," : "") + (OffDoors ? "doors," : "") + (OffSoftHigh ? "softhigh," : "") + (OffAudioReverb ? "audioreverb," : "") +
            (OffMireLight ? "mirelight," : "") + (OffRubble2 ? "rubble2," : "") + (OffArtyFlash ? "artyflash," : "") + (OffShellTrail2 ? "shelltrail2," : "") + (OffFlameCards ? "flamecards," : "") + (OffFlameReach ? "flamereach," : "") + (OffSpringClear ? "springclear," : "") + (OffWinterTone ? "wintertone," : "") + (OffFoam ? "foam," : "") + (OffSiteFerns ? "siteferns," : "") + (OffWalls2 ? "walls2," : "") + (OffRelief ? "relief," : "")
            + (OffSiteTrucks ? "sitetrucks," : "") + (OffUnitWrecks ? "unitwrecks," : "") + (OffTrench2 ? "trench2," : "") + (OffDefTrim ? "deftrim," : "") + (OffSamRadar ? "samradar," : "") + (OffWreck2 ? "wreck2," : "") + (OffFireGrade ? "firegrade," : "") + (OffFlameFlow ? "flameflow," : "") + (OffFireSmoke6 ? "firesmoke6," : "") + (OffBurnFront ? "burnfront," : "") + (OffCrownBurn ? "crownburn," : "") + (OffFireLightMap ? "firelightmap," : "")
            + (OffBurnStages ? "burnstages," : "") + (OffFireFar ? "firefar," : "") + (OffBurnDeath ? "burndeath," : "") + (OffFlameSpread ? "flamespread," : "") + (OffFlameProc ? "flameproc," : "") + (OffFlameTongue ? "flametongue," : "") + (OffFireVolume ? "firevolume," : "") + (OffFireBody ? "firebody," : "") + (OffFireSheet ? "firesheet," : "") + (OffFireShape ? "fireshape," : "") + (OffFireStrip ? "firestrip," : "") + (OffFireField ? "firefield," : "")
            + (OffBldSeats ? "bldseats," : "") + (OffBldSurface ? "bldsurface," : "") + (OffVehFire2 ? "vehfire2," : "") + (OffBldInterior ? "bldinterior," : "") + (OffCollapse2 ? "collapse2," : "") + (OffFlameJet2 ? "flamejet2," : "") + (OffNapalm2 ? "napalm2," : "") + (OffBldLight ? "bldlight," : "") + (OffImpostors ? "impostors," : "") + (OffTreeFade ? "treefade," : "") + (OffCanopyShade ? "canopyshade," : "") + (OffTreeShape ? "treeshape," : "")
            + (OffTreePush ? "treepush," : "") + (OffXray ? "xray," : "") + (OffCanopyCut ? "canopycut," : "") + (OffWornTracks ? "worntracks," : "") + (OffTreeFell ? "treefell," : "") + (OffTideCrowd ? "tidecrowd," : "") + (OffTideDust ? "tidedust," : "") + (OffTideCollide ? "tidecollide," : "") + (OffTideGpu ? "tidegpu," : "") + (OffTideFlock ? "tideflock," : "") + (OffStrainRing ? "strainring," : "") + (OffGroundFix ? "groundfix," : "")
            + (OffTrackLine ? "trackline," : "") + (OffJetFlight ? "jetflight," : "") + (OffGunNose ? "gunnose," : "") + (OffAirBlast ? "airblast," : "") + (OffBroadleaf ? "broadleaf," : "") + (OffGrassGpu ? "grassgpu," : "") + (OffGrassTrample ? "grasstrample," : "") + (OffBombChevron ? "bombchevron," : "") + (OffInfantryAnim ? "infantryanim," : "") + (OffFoxholes ? "foxholes," : "") + (OffFootMarks ? "footmarks," : "") + (OffTreePass ? "treepass," : "")
            + (OffTreeFire ? "treefire," : "");

        public static void Parse(string list)
        {
            if (string.IsNullOrEmpty(list)) return;
            foreach (var raw in list.Split(','))
            {
                var k = raw.Trim().ToLowerInvariant();
                bool all = k == "all";
                if (all || k == "geometry") LegacyGeometry = true;
                if (all || k == "streets") LegacyStreets = true;
                if (all || k == "spoil") LegacySpoil = true;
                if (all || k == "territory") LegacyTerritory = true;
                if (all || k == "basekey") LegacyBaseKey = true;
                if (all || k == "trees") LegacyTrees = true;
                if (all || k == "unitcull") LegacyUnitCull = true;
                if (all || k == "bodyshadows") LegacyBodyShadows = true;
                if (all || k == "trenchpump") LegacyTrenchPump = true;
                if (all || k == "roadlanes") LegacyRoadLanes = true;
                if (all || k == "soldierlod") LegacySoldierLod = true;
                if (all || k == "shadows2") LegacyShadows2 = true;
                if (all || k == "compose") LegacyCompose = true;
                if (all || k == "unitbounds") LegacyUnitBounds = true;
                if (all || k == "unitlod") LegacyUnitLod = true;
                if (all || k == "turrets") LegacyTurrets = true;
                if (all || k == "unitui") LegacyUnitUi = true;
                if (all || k == "cascades") LegacyCascades = true;
                if (all || k == "gpucull") LegacyGpuCull = true;
                if (all || k == "cityregions") LegacyCityRegions = true;
                if (all || k == "unitjobs") LegacyUnitJobs = true;
                if (all || k == "unitemit") LegacyUnitEmit = true;
                if (all || k == "squadtwice") LegacySquadTwice = true;
                if (all || k == "squadslice") LegacySquadSlice = true;
                if (all || k == "vehiclelod") LegacyVehicleLod = true;
                if (all || k == "trackjob") LegacyTrackJob = true;
                if (all || k == "rigjob") LegacyRigJob = true;
                if (all || k == "silodoors") LegacySiloDoors = true;
                if (all || k == "turretanim") LegacyTurretAnim = true;
                if (all || k == "occupancy") LegacyOccupancy = true;
                if (all || k == "airlook") LegacyAirLook = true;
                if (all || k == "decode") SE.Core.Protocol.ProtocolDecoder.LegacyDecode = true;
                if (all || k == "snapbin")
                {
                    SE.Net.GameConnection.LegacyNoBinary = true;   // client phase 3: no snap-bin-v1 in the hello
                    SE.Core.Stress.StressScale.LegacyJsonUnits = true;   // B5: the stress scene's units as JSON-shaped arrays again
                }
            }
        }

        public static string Describe() =>
            (LegacyGeometry ? "geometry," : "") + (LegacyStreets ? "streets," : "") + (LegacySpoil ? "spoil," : "") +
            (LegacyTerritory ? "territory," : "") + (LegacyBaseKey ? "basekey," : "") +
            (LegacyTrees ? "trees," : "") + (LegacyUnitCull ? "unitcull," : "") + (LegacyBodyShadows ? "bodyshadows," : "") + (LegacyTrenchPump ? "trenchpump," : "") +
            (LegacyRoadLanes ? "roadlanes," : "") + (LegacySoldierLod ? "soldierlod," : "") + (LegacyShadows2 ? "shadows2," : "") +
            (LegacyCompose ? "compose," : "") +
            (LegacyUnitBounds ? "unitbounds," : "") + (LegacyUnitLod ? "unitlod," : "") +
            (LegacyTurrets ? "turrets," : "") + (LegacyUnitUi ? "unitui," : "") + (LegacyCascades ? "cascades," : "") + (LegacyGpuCull ? "gpucull," : "") + (LegacyCityRegions ? "cityregions," : "") + (LegacyUnitJobs ? "unitjobs," : "") + (LegacyUnitEmit ? "unitemit," : "") + (LegacySquadTwice ? "squadtwice," : "") + (LegacySquadSlice ? "squadslice," : "") + (LegacyVehicleLod ? "vehiclelod," : "") + (LegacyTrackJob ? "trackjob," : "") + (LegacyRigJob ? "rigjob," : "") + (LegacySiloDoors ? "silodoors," : "") + (LegacyTurretAnim ? "turretanim," : "") + (LegacyOccupancy ? "occupancy," : "") + (LegacyAirLook ? "airlook," : "") +
            (SE.Core.Protocol.ProtocolDecoder.LegacyDecode ? "decode," : "") + (SE.Net.GameConnection.LegacyNoBinary ? "snapbin," : "") +
            (DescribeOff().Length > 0 ? "off:" + DescribeOff() : "");
    }
}
