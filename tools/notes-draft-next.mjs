// Draft of the next version's in-game release notes (rc check, 2026-12-28), written from the 2026-12-28b lanes'
// progress files (docs/feedback/2026-12-28b/progress/*.md, "Release notes" sections) and the coordinator commits
// a13a7e70 (noadmin) and c6522121 (music default). Writes docs/releases/<version>/notes.json as a draft (draft: true);
// nothing is published. Images: none yet (the release adds them). Usage: node tools/notes-draft-next.mjs [version]
import fs from 'node:fs';
import { validateNotes } from './release-notes.mjs';

const version = process.argv[2] || '0.18.1';
const dir = `docs/releases/${version}`, file = `${dir}/notes.json`;
const bl = (items) => ({ type: 'bullets', items });
const n = {
  schema: 1, version, date: '2026-12-28', draft: true,
  title: `Shattered Empires ${version}`,
  summary: 'The Mire is now the Black Tide, with new strains, mutations and up to 8 players in co-op. Defences are rebuilt as modern SAM sites, HESCO and concrete perimeters with working gates, and go down with a click or a Ctrl-drag. Every unit has one clear upgrade, roads and bridges get their own tool, aircraft can escort, there is a battle camera and a match recap, a new adaptive score, and you can host your own server.',
  since: { version: '0.18.0', commit: '9eb12bf5' },
  sections: [
    { heading: 'Highlights', category: 'gameplay', blocks: [bl([
      'The Mire is now the Black Tide: new strains, wave mutations, flanking attacks and co-op for up to 8 players.',
      'AA batteries are now SAM sites: a missile launcher that turns to track aircraft, a spinning search radar, a fire-control shelter and spare missiles, dug in behind an earth berm.',
      'City walls are now a modern military perimeter: HESCO barriers, then concrete T-walls, then tall blast walls, with razor wire, sangars and guard towers. Gates slide open for your and your allies\' units and stay shut to enemies.',
      'Every unit now has one single-level upgrade that changes how it plays: smoke rounds for mortars, star shells for SP guns, active protection for the exo, foxholes for militia, a recoilless rifle for scout buggies, incendiary bombs and more.',
      'Battle camera: press F9 (or the camera button) and the camera follows the fighting across the map by itself, with establishing shots, tracking shots, orbits round sieges and small captions. Any key or click takes command back.',
      'Host your own server from Settings › Server for you and your friends. The game ships its own Node runtime for it, so nothing else needs installing.',
    ])] },
    { heading: 'The Black Tide', category: 'gameplay', blocks: [bl([
      'The wave mode and its enemy are now called the Black Tide everywhere: menus, lobby, HUD, notifications, the Field Guide and the match report.',
      'New strains: Brutes walk with the tide and smash walls and guns (bring anti-tank weapons), Spitters lob burning tar over the slick, Bulwarks shield the creatures round them, Delvers tunnel under your wall and erupt behind it, and Swarms fly low over walls.',
      'Strains are born at the hives: burn a hive and its strains stop coming. Troops standing on a hive\'s rot push it back a hex every few seconds; it grows back when they leave.',
      'Waves build: a thin vanguard, then the main body with its strains, then the crest, the heaviest push. The tide no longer stalls against a static wall: it answers with flanks down a second lane, Delvers and Swarms.',
      'Wave mutations: Fast Tide, Armoured Hides, Night of the Swarm, Acid Rain, Splitting and Swollen Hives. The next wave\'s mutation is announced in the breather; surge waves always carry one.',
      'New lobby rules: Mutations (rolled, every wave or off) and a Standing modifier that applies one mutation to every wave. Pick a player count (up to 8) instead of team formats.',
      'Breather rewards are always the same three: reinforcements, a vehicle group or a supply cache. The turret section, artillery barrage and weapon upgrade are gone.',
      'The slick is glossy, viscous tar that heaves and bubbles; its front glows where it advances and dries to a pale crust where it loses ground. Brutes mark where they will slam, Spitters mark where they will spit, Delvers leave a tremor trail.',
      'The setup page is plainer: difficulty first, then mode, mutations and modifier, with each rule\'s help in full. Wave notices name the strains coming, and banners mark the main body, the crest and new flanks.',
      'The creatures now screech, growl and hiss with recorded voices mixed into their calls.',
    ])] },
    { heading: 'Defences and walls', category: 'gameplay', blocks: [bl([
      'Placing defences is quicker: a click places the defence, and holding Ctrl and dragging lays a whole row, each spot checked and the row\'s cost shown. Defences face away from your base and line up beside their neighbours on their own.',
      'A construction site no longer lifts the fog around it: a building only gives vision once it is finished.',
      'Teammates can build defences in each other\'s territory outside their bases. You pay the normal price and own what you build. Inside a teammate\'s walls, everything stays theirs.',
      'A finished AA Battery beside a base (yours or a teammate\'s) now gives that base its anti-aircraft cover: its headquarters fires at aircraft.',
      'Every defence is easier to tell apart from above: bigger guns, camouflage paint and wear, pale concrete roofs and rims, and team-coloured stripes on every turret.',
      'Defences look manned and supplied: crews, ammunition crates, camo nets and spent brass. Damage reads in steps, from chipped concrete to a burnt-out wreck; damaged walls crack, then panels topple, then the wall is wrecked.',
      'Finishing a defence is a moment: the spot settles with a thud and a puff of dust, and a new turret\'s gun comes alive and sweeps its arc before it settles.',
      'City gates are steel gates with a guard booth, a barrier arm, hazard stripes and a concrete-block chicane. Trenches read better from above: a darker cut, a pale sandbag parapet and an unbroken wire belt.',
    ])] },
    { heading: 'Units, upgrades and bases', category: 'units', blocks: [bl([
      'New upgrade effects you can see: reactive tiles blow off tanks, smoke screens bloom round armoured cars and over mortar targets, star shells drift down over the battlefield.',
      'The engineers\' upgrade is Power Tools (they build and repair twice as fast), bought at the headquarters.',
      'Units you train now come out of their building\'s door: vehicles roll out of the bay under a rising shutter, squads file out of the barracks, aircraft taxi out of the hangar.',
      'Each further Materials Processor or Energy Generator you own yields less: 100 %, 85 %, 72 %, 61 % and so on, never under 40 %. Levels still add +40 %. The build wheel shows what the next one adds.',
      'Every infantry squad can now capture objectives, mortar crews and repair drone teams included. They still can\'t garrison buildings.',
      'Right-clicking an enemy or a base sends the whole selection there as one group that keeps closing in while the target is out of sight. Big groups no longer leave units behind, and orders onto unexplored sea or another island go to the nearest shore.',
    ])] },
    { heading: 'Air war', category: 'units', blocks: [bl([
      'Aircraft can escort: click one of your ground units (or right-click it with only aircraft selected) and they fly over it wherever it goes, attacking enemies that come near it and refuelling on their own.',
      'Bombers line up on their target: they turn onto a column\'s long axis, fly a straight run and walk a stick of ten bombs along it. A lined-up run hits far harder; a run across the line mostly misses.',
      'All anti-aircraft weapons now launch small, fast guided missiles: mobile air defense, AA Battery, perimeter and city AA, SAM Launcher and MANPADS. They fire slower, hit a little lighter and only engage aircraft.',
      'Every crewed aircraft carries flares and chaff: a few salvos a sortie, each fooling about half the missiles it answers. Landing rearms them; drones carry none. The fighter jet\'s Flares upgrade gives 8 salvos fooling 85%.',
      'The helicopter is rebuilt with real bulk and drawn larger, about 13 m long beside a tank. The mobile air defense carries two missile launch boxes.',
      'Bombers open their bay doors on the run and bombs fall as dark bodies. AA missiles leave a launch puff, a bright motor and a thin smoke trail; fooled missiles veer off onto the flares or chaff.',
    ])] },
    { heading: 'Roads, rivers and terrain', category: 'gameplay', blocks: [bl([
      'Infrastructure (T, formerly Terrain): roads and bridges moved here from the Build wheel, with the earthworks brush on the outer ring and a live ghost of what you plan, its cost, grade and build time.',
      'Roads in three qualities: dirt tracks, gravel roads and paved roads. Click a start and an end and the route follows easy grades and snaps to roads nearby, or drag a route.',
      'Bridges in three types: pontoon footbridges (infantry only), timber trestles (infantry and wheeled vehicles) and steel girder bridges (every unit). Hover a river and click.',
      'Rivers come in two kinds: shallow fords every unit wades (vehicles slowly) and deep rivers only infantry can swim. While Infrastructure is armed, or with Alt, rivers are marked red (deep) or green (ford).',
      'The map generator shapes rolling hills, ridgelines, terraces and dales; slopes stay drivable and bases keep their flat pads. Hills now read clearly from the command camera with soft light and shade.',
      'The flood and supply-drop map events are gone. The storm front that grounds aircraft is the one map event left.',
    ])] },
    { heading: 'AI', category: 'ai', blocks: [bl([
      'AI factions buy the engineers\' upgrade early, then the one upgrade of each unit type they field in numbers.',
      'AI engineers bridge rivers with the type their cut-off army needs: timber trestles for wheeled columns, steel girder bridges when tanks must cross.',
      'AI commanders stop building processors and generators once another would yield under half.',
      'AI teammates count the defences you build near their bases and build fewer duplicates. AI allies in Survival send a lookout to a gate they cannot see, so they still fortify far gates.',
    ])] },
    { heading: 'Visuals and audio', category: 'visuals', blocks: [bl([
      'Destroyed vehicles read as wrecks at a glance: crews burnt away, guns drooped, tracks thrown and wheels blown off, black with rust and never in their side\'s colours. Burning wrecks glow from inside, then smoulder.',
      'Facility doors open and close as units come out. Vehicles pitch and roll with the ground on slopes, ramps and rubble, settle on a spring and follow a bridge\'s deck.',
      'Fords are wide, pale and rippled; deep rivers are dark and fast between steep wet banks. Gravel roads and pontoon bridges have their own look, and construction-site lorries and cranes stand on wheels in their owner\'s paint.',
      'The parked decoration vehicles around buildings are gone.',
      'New music: an orchestral score that follows the fight you are looking at, with calm themes per region and for your base, tension, three battle intensities and a darker set for the Black Tide. Music now starts at 60 % for new players; saved volumes are kept.',
      'Stingers mark the big moments: victory, defeat, a Black Tide wave, a wall breached near you, a site you take.',
      'Better sound: real rocket and missile launches, flare pops, artillery, incoming-shell whistles, building-site tools, jet flybys, a distant-battle bed and birdsong, all credited in Settings.',
      'Space in the mix: reverb that matches towns, forests and mountains, muffled far explosions, and a voice cap so huge battles no longer pile up into clipping.',
    ])] },
    { heading: 'Interface', category: 'interface', blocks: [bl([
      'The base wheel: each unit\'s upgrade sits right beside it and one click starts it. The walls and centre gun moved to the circle buttons under the wheel. A new turret offers its three paths at once; an upgrade is one click.',
      'Selecting your base shows a small card in the bottom-right corner (tier, production, research, walls and turrets, threats, yield) instead of the large panel. It no longer flickers or pushes the wheel around.',
      'Match recap: "Watch the match recap" on the result screen plays a 45–90 s film of the match\'s real fighting, in chapters with captions, the AI\'s plans and army and economy graphs. When a match ends the whole map is revealed.',
      'New air wing chip at the bottom right: how many aircraft you have, flying and at base. Click it or press J to select every aircraft; J again keeps only aircraft or swaps to ground units (Shift+J: ground units only).',
      'Selected aircraft show what they are doing: a line to their patrol area, escorted unit, target or base, and a selected bomber shows its run on the ground. Patrol routes no longer draw as a tangle of thick lines.',
      'Shift + right-click captures work for big groups: queue several objectives and they are taken in order.',
      'Q selects every unit of the selected types in both key schemes, Ctrl+Q across the whole map. In the WASD scheme, selecting all units on screen moved to Y.',
      'Settings › Server: switch hosting on, press Play on my server and give friends the address shown (they enter it in Multiplayer › Advanced). It shows the port to forward on your router; the game opens no ports itself. Quitting stops it.',
      'The Materials and Power breakdowns show the share your processors and generators run at.',
      'The game sends an automatic crash report the next time it starts after a crash (system, settings, what was happening and the end of the log, with names removed). Settings › Share diagnostics turns it off.',
    ])] },
    { heading: 'Performance', category: 'performance', blocks: [bl([
      'Late-game battles draw far fewer shadow triangles: wreckage, trench details and rubble across the map no longer all go into every shadow cascade.',
      'Small groups of soldiers use their simpler distant models instead of the full close-up model in every pass.',
      'Bases with many compound roads no longer slow down road and trench building in long matches.',
    ])] },
  ],
  fixes: [
    'Fixed bases with all six defence slots filled by turrets (e.g. at Tier III) offering no way to build their city wall.',
    'City perimeter now shows the wall\'s price when only the wall is left to build (it read 0).',
    'Clicking the ground around your headquarters no longer opens the base menu: only the building itself does. Locked pads are no longer buttons.',
    'Formation slots no longer swap front and rear ranks, so columns stop crossing and piling up at river crossings and in rubble.',
    'Players whose select-like-units key had become unbound after a keybinding update get Q back, unless one of their own bindings uses Q.',
    'Bombers\' bombs now use their stick\'s share and radius (every bomb did full damage over a wide radius).',
    'The armoured car\'s smoke dischargers now show their smoke screen.',
    'Vehicles on a side slope leaned into the hill instead of with it, and leaned the wrong way in turns.',
    'Units leaving the Motor Works and Airfield came out where doors used to be before the buildings were resized.',
    'Removed the old server admin sign-in. It is no longer needed, and its default PIN was public.',
  ],
};
const r = validateNotes(n, { version, dir, allowDraft: true });
if (r.errors.length) { console.error(r.errors.join('\n')); process.exit(1); }
fs.mkdirSync(dir, { recursive: true });
fs.writeFileSync(file, JSON.stringify(n, null, 1).replace(/\n/g, '\r\n') + '\r\n');
console.log('ok', file, r.warnings.join('; '));
