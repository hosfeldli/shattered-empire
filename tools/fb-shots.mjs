// Feedback-pass capture in one command (visfix lane, 2026-12-19): starts a local server from this checkout, runs a
// Windows player build with -fb-shots (unity/.../GameBootstrap.FeedbackShots.cs, server/sim/devFeedbackScenario.js) and
// stops the server when the player quits. PNGs (1920 px wide by default) land in --out.
//
// Usage: node tools/fb-shots.mjs --player=D:/path/ShatteredEmpires.exe --out=D:/path/shots [--only=jet,warthog]
//          [--port=8095] [--width=1920] [--height=1080] [--quality=high] [--seed=3]
// Groups for --only: base, flamer, himars, technical, aa, flares, warthog, jet, helilaunch (fb/heli: the helicopter lining up and firing), wildfire, rivers, strategic, burnt, benchmire, benchpile (default: all; a full
// run takes about 8 minutes, most of it waiting for burnt ground to smoulder and cool).
// --only=explosions (explosions lane, 2026-12-22; never in the default run): a lab of every blast in the game (mortar, howitzer,
// bomb, missile, himars, tank HE, AT hit, rocket, vehicle, turret pop, building collapse, flak, water, strategic), each framed
// mid-explosion at close and tactical zoom, then an 8 s barrage of about 30 shells/s logged as "FB-SHOTS perf barrage_*" (about 5 minutes).
// --scenario=mire (shots2, 2026-12-20): a horde sandbox with the 'fbmire' staging (the Mire tide at a defended base, the Worm,
// Spore Spires over held helicopters); its groups are mireworm, mirespire, mire, mirecreatures, mirehive (about 4 minutes),
// and (blightatmo, 2026-12-22) mireatmo (the Blight sky, spore haze, a forced big-wave arrival and night wave) and mirecorrupt.
// --only=mirescale (fb/mirescale, 2026-12-24): the tide on the defended line beside your units and base at close, tactical, operational and strategic zoom.
// --scenario=ref (shoreline, 2026-12-22): the fixed reference views for visual reviews ('fbref' staging: a quiet sandbox, units of yours
// on the coast), once per biome in --biomes (default temperate,autumn,boreal; fb/cleanup 2026-12-22: the arid biome is gone): <biome>_tactical / _operational / _strategic, the coast
// close, with units, low, tactical, operational and far, river_close / river_tactical, mountain_close / mountain_tactical, lake_tactical,
// and FB-SHOTS perf lines (frame time at three zooms, a full terrain rebuild) in fb-shots-<biome>.log. About 2 minutes a biome:
//   node tools/fb-shots.mjs --player=D:/path/ShatteredEmpires.exe --out=D:/path/shots --scenario=ref
// Lighting (2026-12-22): --scenario=ref also shoots <biome>_tactical_<tod> and <biome>_coast_units_<tod> for dawn, dusk and
// night, and --only=wildfire adds wildfire_battle_night / wildfire_close_night.
// Roads (2026-12-23): --scenario=ref --only=roads (any --seed) runs only the open-country roads group: an FB-SHOTS roads audit
// line (road surface against the ground, one-sided edges, class steps) and roads_<biome>_* views of the problem spots and road kinds.
// Add --perf-off=roadfix for the roads as they were before the roads pass.
// Example (re-capture the Fighter Jet after a model change):
//   node tools/fb-shots.mjs --player=D:/Projects/se_scratch/fb/player_visfix/ShatteredEmpires.exe --out=D:/Projects/se_scratch/shots/visfix --only=jet
import { spawn } from 'node:child_process';
import { mkdirSync, mkdtempSync, existsSync, rmSync } from 'node:fs';
import { tmpdir } from 'node:os';
import { join, dirname, resolve } from 'node:path';
import { fileURLToPath } from 'node:url';

const arg = (k, d) => { const a = process.argv.find((s) => s.startsWith(`--${k}=`)); return a ? a.slice(k.length + 3) : d; };
const player = arg('player'), out = resolve(arg('out', 'fb-shots')), only = arg('only', ''), port = +arg('port', 8095);
if (!player || !existsSync(player)) { console.error('fb-shots: --player=<ShatteredEmpires.exe> is required'); process.exit(2); }
mkdirSync(out, { recursive: true });
rmSync(join(out, 'fb_done.txt'), { force: true });
const root = resolve(dirname(fileURLToPath(import.meta.url)), '..');
const snap = mkdtempSync(join(tmpdir(), 'se-fbshots-'));
const server = spawn(process.execPath, ['server/index.js'], { cwd: root, env: { ...process.env, PORT: String(port), SNAPSHOT_DIR: snap }, stdio: ['ignore', 'pipe', 'pipe', 'ipc'] });
server.stdout.resume(); server.stderr.resume();
const stop = () => { try { server.kill(); } catch { /* gone */ } };
process.on('exit', stop);
await new Promise((res, rej) => { server.on('message', (m) => m?.t === 'listening' && res()); server.on('exit', (c) => rej(new Error('server exited ' + c))); setTimeout(res, 15000); });
const biomes = arg('scenario', '') === 'ref' || arg('scenario', '') === 'roads' || arg('scenario', '') === 'base' ? arg('biomes', 'temperate,autumn,boreal').split(',').filter(Boolean) : [null];
let ok = true;
for (const biome of biomes) {
  rmSync(join(out, 'fb_done.txt'), { force: true });
  const args = ['-fb-shots', out, '-server', `ws://127.0.0.1:${port}/ws`, '-seed', arg('seed', '3'), '-screen-fullscreen', '0',
    '-screen-width', arg('width', '1920'), '-screen-height', arg('height', '1080'), '-quality', arg('quality', 'high'), '-vsync', arg('vsync', '2'), '-logFile', join(out, biome ? `fb-shots-${biome}.log` : 'fb-shots.log')];
  if (only) args.push('-fb-only', only);
  if (arg('scenario', '') === 'mire') args.push('-battle', 'fbmire', '-objective', 'horde');
  // --scenario=moves (miremoves, 2026-12-22): the Mire's moves forced in turn at a defended line ('fbmoves'); group 'moves'
  if (arg('scenario', '') === 'moves') args.push('-battle', 'fbmoves', '-objective', 'horde');
  // --scenario=blightfx (2026-12-22): the Mire hurt, a tide on a line of machine guns and flamers under shellfire ('fbfx'); group 'blightfx'
  if (arg('scenario', '') === 'blightfx') args.push('-battle', 'fbfx', '-objective', 'horde');
  // --scenario=reward (blightally, 2026-12-22): a horde sandbox in a breather with a reward offer open (group 'reward', under a minute)
  if (arg('scenario', '') === 'reward') args.push('-battle', 'fbreward', '-objective', 'horde');
  // --scenario=claim (claimunseen, 2026-12-20): fog on, two rifle squads right-click a never-seen site (group 'claim', about 1 minute)
  if (arg('scenario', '') === 'claim') args.push('-battle', 'fbclaim');
  // --scenario=veh (vehicles, 2026-12-22): every vehicle in a row, close from three sides, the row at four zooms, the aircraft followed (group 'veh', about 2 minutes)
  if (arg('scenario', '') === 'veh') args.push('-battle', 'fbveh');
  // --scenario=deaths (fb/deaths, 2026-12-24): the 'fbveh' staging's rifle squads fight; falls through the body cam, then the bodies at six zooms (about 2 minutes)
  if (arg('scenario', '') === 'deaths') args.push('-battle', 'fbveh', '-fb-only', 'deaths');
  // --scenario=mev (mapevents, 2026-12-22): a storm forced over a ford near your base (floods and supply drops removed 2026-12-28)
  // ('fbmev'); --scenario=mevoff stages the same scene without the events (the before frames). Group 'mev' (about 45 s)
  if (arg('scenario', '') === 'mev') args.push('-battle', 'fbmev');
  if (arg('scenario', '') === 'mevoff') args.push('-battle', 'fbmevoff');
  // --scenario=turret (mapevents, 2026-12-23): the turret choice pass at your Tier II base ('fbturret'); --scenario=turretoff the
  // same base without the sandbag conversions and with the old wheel (-perf-off turretui): the before frames. Group 'turret' (about 1 minute)
  if (arg('scenario', '') === 'turret') args.push('-battle', 'fbturret');
  if (arg('scenario', '') === 'turretoff') args.push('-battle', 'fbturretoff', '-perf-off', 'turretui');
  // --scenario=ruins (ruins, 2026-12-22): ruined cities of each kind with units for scale, the damage bands on your base (group 'ruins', about 3 minutes)
  if (arg('scenario', '') === 'ruins') args.push('-battle', 'fbruins');
  // --scenario=razed (destroyedbase, 2026-12-23): a destroyed base, then the same base recaptured and restored (group 'razed',
  // about a minute); --scenario=razedold stages the old rule's city ruin on the destroyed base (the before frames)
  if (arg('scenario', '') === 'razed') args.push('-battle', 'fbrazed', '-fb-only', 'razed');
  if (arg('scenario', '') === 'razedold') args.push('-battle', 'fbrazedold', '-fb-only', 'razed');
  // --scenario=walls (fb/citywalls, 2026-12-23): your city's wall at each level, hostiles turned back at a gate, a breach, a large rock (group 'walls')
  if (arg('scenario', '') === 'walls') args.push('-battle', 'fbwalls', '-fb-only', 'walls');
  // --scenario=walllook (2026-12-30): the authored wall at each level: gate shut and open, in work, damaged, breached, from the play camera and close (group 'walllook')
  if (arg('scenario', '') === 'walllook') args.push('-battle', 'fbwalls', '-fb-only', 'walllook');
  // rcpolish (2026-12-28; server devRcPolishScenario.js, client GameBootstrap.RcPolishShots.cs): --scenario=samroof the HQ roof's
  // city AA launcher at defence level 2 and 3; --scenario=sitefog a construction site in the fog before and after it is finished;
  // --scenario=tidewalls a ~70 s camera run of the Black Tide breaking on your reinforced wall (for a recording, no stills)
  // fb/forestdrive (2026-12-29; server devForestDriveScenario.js, client GameBootstrap.ForestDriveShots.cs): --scenario=forest a tank column through a wood, then the wood worn by a long match
  if (arg('scenario', '') === 'forest') args.push('-battle', 'fbforest');
  // fb/infantryanim (2026-12-29; server devInfantryScenario.js, client GameBootstrap.InfantryShots.cs): --scenario=infantry squads flinching,
  // kneeling, going prone and digging in close up, the foot-marks lane (a squad, the repair drone team, an IFV) on grass, mud and snow, day
  // and night (~4 min); add --perf-off=infantryanim,footmarks for the before frames
  if (arg('scenario', '') === 'infantry') args.push('-battle', 'fbinfantry');
  // fb/groundfix (2026-12-29; server devGroundFixScenario.js, client GameBootstrap.GroundFixShots.cs): --scenario=crater tanks in shell craters
  // by the base walls (court, yard, gate, approach road, open ground) close and tactical; add --perf-off=groundfix for the before frames
  if (arg('scenario', '') === 'crater') args.push('-battle', 'fbcrater');
  if (arg('scenario', '') === 'samroof') args.push('-battle', 'fbsamroof2');
  if (arg('scenario', '') === 'sitefog') args.push('-battle', 'fbsitefog');
  if (arg('scenario', '') === 'tidewalls') args.push('-battle', 'fbwallstide', '-objective', 'horde');
  // fb/tidemass (2026-12-29), the same staging: --scenario=tidemass stills of the tide on open ground, on the outworks and on the
  // wall at close / tactical / far zoom (rc_tidemass_<place>_<zoom>_after; _before with --perf-off=tidecrowd), --scenario=tidespecials
  // a ~35 s camera run from strain to strain, --scenario=tideopen a ~32 s tactical-zoom run over the open ground as the tide comes on,
  // --scenario=tideclean (fb/tideclean) the first Brute at a base at close / mid / far zoom by day (with FPS lines), then by night
  for (const k of ['tidemass', 'tidespecials', 'tideopen', 'tideclean']) if (arg('scenario', '') === k) args.push('-battle', 'fbwallstide', '-objective', 'horde', '-fb-only', k);
  // --scenario=ally (fb/allybuild, 2026-12-28): a teammate's base helped (wall, slot turret, bunker) and its wheels, your Tier III
  // base with six slot turrets and no wall (the wall entry); a horde sandbox, where the AI seat is your ally (group 'allybuild')
  if (arg('scenario', '') === 'ally') args.push('-battle', 'fbally', '-objective', 'horde', '-fb-only', 'allybuild');
  // --scenario=rubble (fb/rubble, 2026-12-25): wrecks, scrap, ruins on rubble aprons, fresh dust, damage bands and a battered field
  // (group 'rubble', about a minute); --scenario=rubbleold stages the rules before (no heaps, every hull standing) with
  // --perf-off rubble on the client: the before frames
  if (arg('scenario', '') === 'rubble') args.push('-battle', 'fbrubble', '-fb-only', 'rubble');
  // --scenario=battlefx (fb/battlefx, 2026-12-25): a big battle with a scripted barrage, the wreck field, ruins, damaged buildings,
  // a live collapse, the wall breach and the battle's aftermath at combat, tactical and operational zoom (group 'battlefx', about 4 minutes)
  if (arg('scenario', '') === 'battlefx') args.push('-battle', 'fbbattlefx', '-fb-only', 'battlefx');
  // --scenario=fxweak (fb/fxweak, 2026-12-25): the same staging, framed on collapse dust (paving and grass), craters on paving
  // and grass, the two-piece breach in a reinforced wall, brick rubble and the dust under heaps, and the wreck field and the
  // battle's aftermath at operational and wide zoom (group 'fxweak', about 3 minutes); add --perf-off=fxweak for this pass off
  if (arg('scenario', '') === 'fxweak') args.push('-battle', 'fbbattlefx', '-fb-only', 'fxweak');
  // --scenario=craters (fb/craters, 2026-12-26): the same staging, shell craters only: on paving, in your yard and on grass at three
  // zooms, a heavy shelling of your yard and of open grass (overlapping craters), the aftermath (group 'craters', about 2.5 minutes)
  if (arg('scenario', '') === 'craters') args.push('-battle', 'fbbattlefx', '-fb-only', 'craters');
  // --scenario=construct (fb/construct, 2026-12-26): buildings going up ('fbconstruct'): your base expanding, a facility finishing, each
  // facility at 10/35/60/85 %, one in a level upgrade, and a turret, bunker, AA battery and guard post under construction (group 'construct', about 3 minutes)
  if (arg('scenario', '') === 'construct') args.push('-battle', 'fbconstruct', '-fb-only', 'construct');
  // --scenario=flames (fb/flames, 2026-12-26): every fire in one staging ('fbflames'): the flamethrower turret at levels I-III,
  // the flame troopers, a burning building and wreck, the forest fire and the burning base at mid zoom and at night (group
  // 'flames', about 2 minutes). Before frames: --perf-off=flames
  if (arg('scenario', '') === 'flames') args.push('-battle', 'fbflames', '-fb-only', 'flames');
  // --scenario=firelate (fb/firelook, 2026-12-30): a forest fire lit seven minutes into the match, filmed by day and night once the match is
  // ten minutes old ('fbfirelate', group 'firelate', about 15 minutes; SE_FB_FIRELATE=10 in the environment lights it at once)
  if (arg('scenario', '') === 'firelate') args.push('-battle', 'fbfirelate', '-fb-only', 'firelate');
  // --scenario=bldfire (fb/buildingfire, 2026-12-29): buildings burning at every damage band, one through all of them (time-lapse),
  // a collapse, vehicles smouldering and on fire ('fbbldfire', group 'bldfire', about 8 minutes, day then night)
  if (arg('scenario', '') === 'bldfire') args.push('-battle', 'fbbldfire', '-fb-only', 'bldfire');
  // --scenario=arty (fb/jank, 2026-12-27): a firing line (SP guns, mortar, tank, field gun) on a target group ('fbarty'): the SP
  // gun laying and firing close, the line at tactical and operational zoom, shells in flight (group 'arty', about 2 minutes).
  // Before frames: --perf-off=arty (the old fixed barrel lay, muzzle offsets, arcs, launch and no trail)
  // --scenario=air (airctl, 2026-12-28): an air wing over a ground column ('fbair'): the air wing chip, the split, the order lines
  if (arg('scenario', '') === 'air') args.push('-battle', 'fbair', '-fb-only', 'airctl');
  // --scenario=aircombat (aircombat, 2026-12-28): a bomber's run on a column, AA missiles against flares and chaff, the rebuilt helicopter ('fbaircombat')
  if (arg('scenario', '') === 'aircombat') args.push('-battle', 'fbaircombat', '-fb-only', 'aircombat');
  // --scenario=airflight (airflight, 2026-12-29): dogfights, a fighter jet on helicopters, the Warthog's gun run, SAM detonations and shoot-downs ('fbairflight'; -fb-tour <s> per follow)
  if (arg('scenario', '') === 'airflight') args.push('-battle', 'fbairflight', '-fb-only', 'airflight');
  // --scenario=bombrun (fb/bombchevron, 2026-12-29): two bombers' planned runs beside the Black Tide's gate lane (flat ground, a slope) at
  // close / combat / middle / far zoom, by night, real-speed clips and FPS lines ('fbbombrun' on Hollow Vale; --map-id=citadel_hill for a
  // second place, any Blight lane map works). Before: --perf-off=bombchevron
  if (arg('scenario', '') === 'bombrun') args.push('-battle', 'fbbombrun', '-objective', 'horde', '-map-id', arg('map-id', 'hollow_vale'), '-fb-only', 'bombrun');
  if (arg('scenario', '') === 'arty') args.push('-battle', 'fbarty', '-fb-only', 'arty');
  // --scenario=upgrades (fb/upgrade1, 2026-12-28): upgraded units under fire ('fbupgrades'): the line's kit, reactive tiles and
  // active protection, smoke screens, a star shell, the headquarters' and the barracks' wheels (group 'upgrades', about 1.5 minutes)
  if (arg('scenario', '') === 'upgrades') args.push('-battle', 'fbupgrades', '-fb-only', 'upgrades');
  if (arg('scenario', '') === 'rubbleold') args.push('-battle', 'fbrubbleold', '-fb-only', 'rubble', '-perf-off', 'rubble');
  // --scenario=art (artaudit, 2026-12-23): every ring facility, field structure, infantry type and aircraft, settlements, point sites, a bridge (group 'art', about 4 minutes)
  if (arg('scenario', '') === 'art') args.push('-battle', 'fbart');
  // --scenario=roads (artaudit, 2026-12-23): the 'fbroads' staging (paved roads to the nearest cities, a dirt lane, a river
  // crossing) and the roads group alone; per --biomes like ref. Before frames of the road fixes: --perf-off=roadfix
  if (arg('scenario', '') === 'roads') args.push('-battle', 'fbroads', '-fb-only', 'roads');
  // --scenario=ridge (fb/cleanup, 2026-12-22): a Warthog, a helicopter and a bomber patrolling across the high ground by your base
  // ('fbridge'); group 'ridge' (about 1 minute). Before shots of the slow terrain following: --perf-off=airterrain
  if (arg('scenario', '') === 'ridge') args.push('-battle', 'fbridge');
  // --scenario=report (fb/matchreport, 2026-12-22): a staged counter battle (EFFECTIVE / RESISTED markers), an adaptation notice,
  // then a forced match end with a 38-minute report ('fbreport'); groups 'counters' and 'report' (about 1.5 minutes).
  // --scenario=reportblight: the same in a Blight sandbox (the report's Mire band, waves and moves). Before shots:
  // --perf-off=counters,matchreport
  if (arg('scenario', '') === 'report') args.push('-battle', 'fbreport');
  if (arg('scenario', '') === 'reportblight') args.push('-battle', 'fbreport', '-objective', 'horde');
  // --scenario=readable (fb/readable, 2026-12-23): a big three-sided mixed fight at every zoom (unit icons, ground team rings,
  // counter tags over the smoke) and the unit renderer's cost per zoom ('fbreadable'; group 'readable', about 1.5 minutes).
  // Before shots: --perf-off=readable
  if (arg('scenario', '') === 'readable') args.push('-battle', 'fbreadable');
  // --scenario=bridges (worldart, 2026-12-23): intact timber and paved river crossings near your base, each close, low and
  // at tactical zoom, two at night ('fbbridges'; group 'bridges')
  if (arg('scenario', '') === 'bridges') args.push('-battle', 'fbbridges');
  // --scenario=infra (fb/infra, 2026-12-28): each road quality and bridge type, a deep river and a ford, the relief around your
  // base and the Infrastructure wheel and tool previews ('fbinfra'; group 'infra', about 2 minutes). Run the server with
  // SE_RELIEF=0 for the relief before the relief pass.
  if (arg('scenario', '') === 'infra') args.push('-battle', 'fbinfra', '-fb-only', 'infra');
  // --scenario=icons (fb/icons, 2026-12-23): the same fight with --only=icons: zoom stills, still-camera frame sequences of a
  // moving army, a split and a merge, a slow zoom out, the icon-count flicker and the cost per zoom. Before: --perf-off=iconsmooth
  if (arg('scenario', '') === 'icons') args.push('-battle', 'fbreadable');
  // --scenario=base (fb/baseground, 2026-12-26): your base at Tier I, II and III ('fbbase1', restaged 'fbbase2' / 'fbbase3'): the compound's
  // ground, roads, plots and edge at operational, tactical and combat zoom, per --biomes like ref (group 'baseground', about 1.5 minutes a biome)
  if (arg('scenario', '') === 'base') args.push('-battle', 'fbbase1', '-fb-only', 'baseground');
  // --scenario=qa (fb/qamove, 2026-12-28): the order and selection checks on the 'fbqa' staging (GameBootstrap.QaChecks.cs):
  // select like units on screen and map-wide, and a right-click capture then a Shift-queued one (FB-QA lines in the log)
  if (arg('scenario', '') === 'qa') args.push('-battle', 'fbqa');
  // --scenario=exit (fb/unitexit, 2026-12-28): units leaving a Motor Works, Barracks, Heavy Weapons Plant and Airfield (frame
  // sequences), a column out through a city gate, vehicles tilting on a slope, the base without decoration vehicles and an
  // FB-SHOTS exitperf A/B of the hull tilt and gates in a big army ('fbexit', group 'unitexit'). Before: --perf-off=unitexit
  if (arg('scenario', '') === 'exit') args.push('-battle', 'fbexit', '-fb-only', 'unitexit');
  // --scenario=terrainlook (fb/terrainlook, 2026-12-28): the relief at the command camera (add --map=medium: the default sandbox
  // is the legacy 64-hex world) with an FB-SHOTS tlperf A/B of the relief shading, then each vehicle of the 'fbveh' row beside
  // its wreck ('fbveh', group 'terrainlook', about 2 minutes). Before: --perf-off=relief,unitwrecks. The main menu's wrecks:
  // run the player alone with -tl-menu <dir>.
  // fb/grassgpu (2026-12-29; client GameBootstrap.GrassShots.cs): --scenario=ref --only=grassgpu --vsync=0 the GPU grass per biome: a meadow
  // from close to command zoom, by night, the reference wood's edge, plains, FB-SHOTS perf grass lines (blades on / off), and wind and trample
  // frame sequences (gg_<biome>_wind/, gg_<biome>_trample/). Before (the old tuft cards): add --perf-off=grassgpu
  if (arg('scenario', '') === 'terrainlook') args.push('-battle', 'fbveh', '-fb-only', 'terrainlook');
  // --scenario=wrecks (fb/wrecks, 2026-12-28): each vehicle of the 'fbveh' row beside its wreck, close and tactical, the row at
  // battle, tactical, command and strategic zoom, burning and smouldering, and an FB-SHOTS wreckperf A/B of 600 wrecks on screen
  // (group 'wrecks', about 2 minutes). Before: --perf-off=wreck2 (the first live-model wrecks).
  if (arg('scenario', '') === 'wrecks') args.push('-battle', 'fbveh', '-fb-only', 'wrecks');
  if (biome) args.push(...(arg('scenario', '') === 'roads' || arg('scenario', '') === 'base' ? [] : ['-battle', 'fbref']), '-biome', biome);
  // --perf-off=a,b: feature switches (PerfFlags.ParseOff), e.g. mirepile for the Mire's piling off (a before shot)
  if (arg('perf-off', '')) args.push('-perf-off', arg('perf-off', ''));
  // --vsync=0 (foliage2, 2026-12-23): uncapped frames, so the FB-SHOTS perf lines measure cost rather than the display's refresh
  if (arg('vsync', '')) args.push('-vsync', arg('vsync', ''));
  // --map=small|medium|large (forest masses, 2026-12-23): the sandbox on a procedural map of that size (the default sandbox is a
  // 64-hex legacy world), e.g. --scenario=ref --map=small for the world generator's woods at strategic zoom
  if (arg('map', '')) args.push('-map', arg('map', ''));
  // --tod=dawn|day|dusk|night (lighting, 2026-12-22): the match's time of day (Atmosphere presets); the ref and wildfire
  // groups also take their own dawn / dusk / night shots whatever this is
  if (arg('tod', '')) args.push('-tod', arg('tod', ''));
  // --extra="-grade .4,-5,-4": further player arguments, space separated (look reviews)
  if (arg('extra', '')) args.push(...arg('extra', '').split(' ').filter(Boolean));
  console.log(`fb-shots: ${player} ${args.join(' ')}`);
  const run = spawn(player, args, { stdio: 'ignore' });
  // the user's standing rule (2026-12-28): test runs open on the vertical monitor (moved, not resized, no focus taken)
  const place = 'D:/Projects/se_scratch/fb/_tools/place-window.ps1';
  if (existsSync(place)) spawn('powershell', ['-ExecutionPolicy', 'Bypass', '-File', place, '-ProcessId', String(run.pid)], { stdio: 'ignore' });
  const timer = setTimeout(() => { console.error('fb-shots: timed out'); run.kill(); }, +arg('timeout', 20) * 60 * 1000);   // --timeout=<minutes>
  const code = await new Promise((res) => run.on('exit', res));
  clearTimeout(timer);
  const done = existsSync(join(out, 'fb_done.txt'));
  ok = ok && done;
  console.log(`fb-shots: player exited ${code}; ${done ? 'complete' : 'INCOMPLETE (see the log)'}${biome ? ' (' + biome + ')' : ''} -> ${out}`);
}
stop();
rmSync(snap, { recursive: true, force: true });
process.exit(ok ? 0 : 1);
