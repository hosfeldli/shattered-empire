# Lane tidemass: progress (2026-12-29)

Branch `fb/tidemass` (from 3bdb0285). Worktree `D:/Projects/se_scratch/fb/polishmove`.

The user (2026-12-29): "The issue with the tide is that it isn't physical enough it doesn't feel like it's really in the
world and it jolts between hexes more like a liquid than a mass of creatures and clips through everything. I also haven't
seen the new enemies."

## Root causes

- **Liquid, jolting.** The server's Mire is a density per hex sent at 2.5 Hz. The client invented its bodies per hex from
  hashes (`MireBodies`): each body streamed inside its hex and wrapped round, and when a hex's count changed bodies rose
  out of the tar or slumped into it. Nothing carried a body from one hex to the next, so the mass pulsed hex by hex.
- **Clipping, the sheet.** The bodies stood on a tar heap up to 7.5 m tall (plus piles and banks against obstacles,
  `MireHeap`) that covered buildings and walls; bodies were half buried in it and walked through anything under it.
- **New enemies unseen.** The strains came one at a time from wave 3 (Brute), 5 (Spitter), 6 (Bulwark, Swarm) and 7-10
  (Delver) in a tide of 3,000+, with no callout for the Brute, Spitter or Bulwark. (Sims: hollow_vale, Veteran, seed 3.)

## What changed

- **A crowd of persistent creatures (`Horde/MireCrowd.cs`, Burst jobs).** Each creature lives on: it is handed on to a
  neighbouring hex with room when its hex has too many (scored by the flow direction), rises only where the field has
  more than the crowd, and dies (slumps, 1.25 s) only beyond a 5 % margin. Steering: goal seeking and the flow, throttled
  by how full the ground ahead is; separation from up to 28 neighbours (spatial hash); obstacles from `MireObstacles`'
  distance field: creatures slide along walls and buildings, climb low ones, and pile up and climb a wall only under
  pressure (stack height from the press); terrain height for ground contact; blasts throw them; units and strains push
  them aside (discs). One representative creature per N of the field above the budget (low 7,000 / medium 12,000 /
  high 18,000 drawn), with hysteresis.
- **No dark ground under the tide** (the user, 2026-12-29: "I kind of don't like the ground below the horde turning black
  it takes away the horde aspect"). With the crowd on, the slick (`MireSurface` / `MireSlick`) is neither built nor
  drawn: the bodies stand on the normal terrain (their film height, 6 cm, still seats them: `MireHeap.Film`), cast their
  own shadows, and the mass reads from the bodies, gathered in three packs per hex (dense cores, ragged rims, ground showing
  between). Far away the impostors grow up to 1.35x so the packs' silhouettes overlap.
  The corrupted-ground marker (`MireCorruption`, grey dead ground after the slick held a hex 45 s) now shows only where
  the tide has *passed*, at 55 % strength, and fades over 150 s; a hex the mass holds keeps its colour.
- **GPU crowd** (the user, 2026-12-29: "it should hit 30FPS with 60,000 creatures and the creatures should pile and horde
  up, use the GPU as much as possible"): `Horde/MireCrowdGpu.cs` + `Resources/Shaders/MireCrowd.compute`. Agents
  (up to 98,304) live in GraphicsBuffers; a spatial hash, separation, flow, prey, blasts, the obstacle texture
  (MireObstacles), a ground-height window (512² samples, Burst, async) and the heap/stack term run in one Steer kernel
  that also culls, picks the level and writes the instance; three indirect draws read the buffers. The CPU keeps only the
  per-hex books (Burst, over the active hexes): targets, moves to neighbours, kills, spawns, uploaded as a few hundred
  records a frame; a 300-byte async read-back returns stats and dust. MaxAgents: low 24k / medium 45k / high 65k.
  `-perf-off tidegpu` runs the Burst crowd instead.
- **Piling.** Pressed bodies stack (height from the press, and they climb onto the backs of those beside them), bodies
  pressing into a wall add to the press, and a body standing on a heap at least as high as a wall goes over it: the mass
  heaps up against walls and spills over.
- **No hex clumping** (the user, 2026-12-29: "the tide seems to group on hexes"). A creature's spot is no longer a pack
  or slot inside its hex: it is a wide gaussian round the hex centre (sigma .72 of the radius, out to 1.9), so each hex's
  bodies overlap well into its neighbours. The lattice of gaussians sums to a near-flat sheet (about 4% ripple at the hex
  spacing), and an edge between a full and a thin hex fades over a whole hex. A world-space warp, not tied to the grid,
  gathers the sheet into slow swirls and runnels, and separation evens out what is left. The server's per-hex density →
  client target mapping is unchanged: how many bodies a hex homes is still exact, only where they stand is continuous.
- **Strains read at a glance** (the user, 2026-12-29: "special units are hard to distinguish"). Each strain's eyes, seams
  and sac burn in its own colour (`_Strain` in MireCreature.shader), and a coloured rim outlines it: Brute white-hot
  amber, Spitter acid green, Bulwark cold blue, Delver violet, Swarm cyan, against the mass's dull orange. They keep
  ~~their own models~~ (superseded by the forms below); a form is drawn at least 40 px tall.
- **Ground rings.** Each strain also stands in a thin pulsing ring of its colour on the ground
  (`SE/MireStrainRing`, one additive instanced quad per strain; `-perf-off strainring` turns them off).
- **The Swarm is a flock of birds** (the user, 2026-12-29: "For the flying tide unit I'm thinking more of a swarm of
  birds"). `Horde/MireFlock.cs` with `MireFlock.compute` and `MireBird.shader` fly 120 small dark birds per swarm on
  the GPU, for up to 32 swarms (3,840 birds, one thread each, no CPU work per bird, no readback):
  - boids: separation, alignment and cohesion against 7 of the swarm's birds, resampled every frame;
  - a slowly turning, stretching cloud round the swarm's server position, drawn out along its course;
  - while it attacks, a rolling 40% of the birds streams down onto the target and pulls back up;
  - each health drop (AA, flak, machine guns, flamers) blows a hole in the cloud round the hit point;
  - the living count follows its health, so the birds past it drop out, tumble, lie a moment and vanish.
  Wings beat in the vertex shader, each bird on its own phase, and glide on a dive. Birds cast shadows, so a speckle
  shows on the ground. A bird is held at about 3 px, so a far swarm reads as a dark swirling cloud. The birds are
  raven-dark with a faint cyan sheen, flapping, never shaped like your aircraft. The server is unchanged: one entity per
  swarm with its health. `-perf-off tideflock` brings back the old single body.
- **One relentless surge** (the user, 2026-12-29: "they should continue all surging together, non-stop, they seem to
  hang back and not horde-crowd-surge up"). Three things made the tide hang back:
  - The wave's beats. The vanguard, the main body and the crest rose up to 1.7 spawn windows apart, so the tide came
    as a staged trickle. Now the whole wave rises within ~.36 of its window, back to back (`horde.js` BEATS/beatOf),
    and an early wave rises within half its window.
  - Numerical smearing. Each hex hands on a fixed share of its mass a step, so a moving body smears into a long thin
    tail behind it. Now a thin hex runs up to 1.7x faster (`MIRE.catchUp`), so the rear closes on the front.
  - Milling bodies. On the client, a creature stood idle round its spot unless it was at the front. Now every body
    leans and presses forward along the flow (MireCrowd.compute), so the rear pushes the front.
  The server still holds the mass only at the flow field's goals and behind obstacles; the strains keep their roles.
  Balance: turtle income 1 was w22, w18, w13 before on seeds 3/4/5, and w18, w18, w16 after (average 17.7 → 17.3, within
  seed noise). AI w16 → w16, turtle income 2 w26 → w26 (seed 3).
- **Recorded sound effects only** (the user, 2026-12-29: "remove all the synth audio and stick with the audio
  effects"). `HordeAudio.cs` no longer synthesizes anything and owns no audio source.
  - Still heard: growls (mire_growl_*, also used for the swell and coil telegraphs and the roar), the spit hiss
    (mire_hiss_*), the hit and death crunch, and the Worm's leap, dive and eruption.
  - The crunch and Worm files were rebuilt by `tools/blight-swarm-audio.mjs` from the CC0 recordings alone, without
    the synthesized clicks, rasps, thumps and sub swells they used to carry.
  - Now silent (their only sound was synthesized): the wave horn, the distant horn and arrival rumble, the tension bed,
    the pre-wave drone, tremor, rise, hive burn, slam, blast, breach and the shell splat in the mass.
  - The shared `AudioSynth` code is kept (the base game still uses it). The Mire music (`sc_mire_*`) is the music
    lane's score, not a synthesized effect, and is unchanged.
- **Server model unchanged**: it already simulates the tide as per-hex density (cluster/flow, `mire.js`); no individual
  creatures cross the network, so 60,000 needs no protocol change. Individual bodies are cosmetic per client (seeded by
  hex and slot, not frame-identical across clients); the counts per hex, the fronts and all damage are the server's.
- **No more chittering or screeching** (the user, 2026-12-29: "remove the chittering/screeching noise from the black
  tide, it's very annoying"): the positional chitters, the swarm loops (far skitter, near clicks and rasps; also on the
  menu), every screech, shriek and pounce call, the bed's chittering layer and the screech overtones inside the Colossus
  roar and the hive burn are gone. Kept, low and physical: the arrival drone and rumble, growls, tremors, the carapace
  crunch on hits, the horn and the Worm's grinding. Removed files: `blight_chitter_0..3`, `blight_swarm_far/near`,
  `mire_screech_01..03` (+ .meta); Credits.txt and SOURCES.md updated (the three screech recordings dropped).
- **Dust and splatter** where creatures run (`EffectsRenderer.TideKick`: dirt on dry ground, tar flicks on wet).
- **Strains by wave 6.** Each strain now comes as a single first one at its intro wave (Brute 3, Spitter 4, Bulwark 5,
  Delver 6, Swarm 6) before its full table; the strain glows brighter for its first 20 s. Field Guide text updated. (The
  first-sighting banner, ping and roar were removed again: see "No Tide callouts".)
- `-perf-off tidecrowd` (the old heap and bodies), `tidedust`, `tidecollide`.
- **Strains are forms of the mass** (the user, 2026-12-29: "Enemies built like the worm was are preferred over the current
  singular models, they should be forms of the mass and not different entities"). New `Horde/MireForms.cs`: a form is a
  few fused lobes of the Worm's hide (SE/MireWorm, new form mode `extra.w 3`: closed ellipsoid lobes, lumped like the
  Worm, seams and eyes in the strain's accent via a per-kind `_Ember`), creatures clambering over it (MireBodies
  clingers, as on the Worm), creatures streaming in over the ground to feed its foot, fallers it sheds. The forms:
  - **Brute** — a heaving mound (skirt, body, shoulders) rolling forward, two arms of the heap that rear up on the windup
    and slam down on the strike; 80 clingers.
  - **Bulwark** — a shield wall: five fused columns in a shallow arc across its front, a base and a buttress of bodies
    behind; bobs in a wave, shoves forward on its windup; 95 clingers.
  - **Spitter** — a column rearing 6.6 m out of the heap to a Worm maw; bends back as its sac swells (top lobe glow) and
    whips forward on the spit; globs leave from the maw.
  - **Delver** — a low ridge of bodies ploughing through the heap behind a drill of tar; on `dig` it sinks into the
    ground (new `NoteDig`), on `erupt` a column of the mass bursts up 4.8 m and slumps into the ridge (with a spray of
    bodies).
  - **Spore Spire** (MireSpires) — the mass piled into a tower: nine tapering lobes along a swaying spine, a maw at the
    crown, 150 creatures climbing it in spirals, 24 feeding its foot; it swells before each glob as before.
  - **Swarm** — unchanged: the bird murmuration.
  Every form rises out of the heap over 1.6 s when born or first seen (melting, from below the surface), sheds creatures
  as it is hurt (about 80 per full health lost) and shrinks toward 55 %, and on death bursts into ~34 creatures and
  melts back down over 1.7 s. The GPU crowd heaps up against each form: a form disc (kind `2 + height/100`) draws the
  bodies within 2.8 radii in and stacks them up its flanks to ~half its height (MireCrowd.compute). The server is
  unchanged (each strain is still one unit: roles, health, windups and balance as before). Removed: the per-strain
  Blender models and VATs (`MireBrute/Spitter/Bulwark/Delver/Swarm 0/1/Vat0/Vat1`, `MireSpire(_lod1)`) and their scripts
  (`tools/blender/build_mire_strains.py`, `build_mire_strains2.py`, `build_mire_spire.py`); the forms and the Worm are
  built in code, so Blender was not needed.
- **No Tide callouts** (the user, 2026-12-29: "remove the alerts and information on what the AI is doing and what's being
  attacked the notifications are just annoying"). Server: every Tide `notify` about what it is doing goes through
  `server/sim/tideNotices.js` (`TIDE.notices = false`): wave countdowns and announcements, "on the move", lane and
  flank names, tremors, new hives, outbreaks, retaliation, the Worm, the rot tip, the moves' counter notices
  (mireMoves), the strains' counter notices (mireStrains), the Worm's (mireWorm). Kept: results (wave cleared, a hive
  burned, the Heart open, the relief column, allies fallen, rewards). Client: `HordeHud.Callouts = false` drops every
  danger/warning banner (waves, The Tide, the outbreak, strains, moves, flank, beats, tremors, boss risen, breach) and
  every Tide minimap ping and screen-edge threat marker; relief banners (wave survived, hive burned, boss slain, pile
  collapsed) stay. The wave panel itself (wave n/m, countdown, count) is unchanged. Tests now assert the silence.

## Spawn table and balance (tools/blight-sim.mjs --waves, hollow_vale, Veteran, seed 3)

| | Brute | Spitter | Bulwark | Delver | Swarm | Worm |
|---|---|---|---|---|---|---|
| before | w3 | w5 | w6 | w7-10 | w6 | w5 |
| after | w3 (5.1 min) | w4 (7.1) | w5 (9.2) | w6 (11.2) | w6 (11.2) | w5 |

| run | before | after |
|---|---|---|
| AI 2 players | overrun w17/30 (38.1 min) | overrun w16 (33.9 min) |
| turtle, income 1 | overrun w22 (48.3 min) | overrun w22 (48.1 min) |
| turtle, income 2 (strong wall) | overrun w25 (56.9 min) | overrun w26 (57.7 min) |

## Performance (GPU crowd, `--only=tidebench`, 1920x1080 High, fbwallstide map; other lanes' Unity editors were running)

Each cell: avg FPS / GPU ms / main-thread ms / render-thread ms. Counts are crowd agents.

| Creatures | Scene | Close | Tactical | Far | Wide |
|---|---|---|---|---|---|
| 7,800 | flow | 53 / 17.7 / 4.6 / 2.0 | 54 / 17.0 / 4.2 / 1.7 | 40 / 23.9 / 5.0 / 2.2 | 45 / 21.4 / 4.6 / 2.1 |
| 7,800 | pile | 59 / 15.6 / 3.9 / 2.1 | 59 / 16.1 / 4.4 / 2.0 | 42 / 22.6 / 5.1 / 2.5 | 40 / 22.8 / 5.2 / 2.5 |
| 30,000 | flow | 86 / 11.3 / 3.3 / 2.1 | 83 / 11.2 / 3.0 / 1.8 | 48 / 20.1 / 4.0 / 2.6 | 44 / 21.2 / 4.1 / 2.6 |
| 30,000 | pile | 61 / 14.7 / 3.6 / 2.5 | 50 / 17.8 / 4.4 / 2.5 | 45 / 20.9 / 4.1 / 2.4 | 48 / 19.6 / 4.5 / 2.7 |
| 60,000 | flow | 47 / 19.8 / 3.6 / 2.3 | 47 / 20.1 / 3.5 / 2.2 | 40 / 23.4 / 4.5 / 2.6 | 45 / 20.5 / 4.5 / 2.6 |
| 60,000 | pile | 41 / 21.9 / 3.6 / 2.1 | 42 / 22.5 / 4.3 / 2.6 | 39 / 23.1 / 5.8 / 2.3 | 44 / 21.3 / 4.1 / 2.8 |

At 60,000, the wide zoom draws 59,876 creatures, all as impostors. The 7,800 rows ran first, while the machine was
busiest, so they come out slower than the 30,000 rows. Mire CPU stays at 0.10–0.17 ms and GC at 0 B/frame. The Burst CPU
crowd (`-perf-off tidegpu`) capped at ~17k agents, ran at 25–41 FPS and took 15–33 ms of main thread. The GPU is the
bound: 15–24 ms. Main thread stays 3–6 ms at every count.

## Release notes

### Mire
- The Black Tide is now a crowd of creatures that each live on: they run from hex to hex instead of rising and sinking in place, keep their distance from each other, and flow round buildings and walls instead of passing through them.
- The tide piles up against walls and climbs them only when the press behind is great enough; blasts throw creatures aside, and your units and the strains push through the crowd.
- The tar sheet under the tide is now a thin, patchy film of corrupted ground: it no longer heaps over buildings. The creatures cast shadows and kick up dust and tar as they run.
- Every strain now appears by wave 6 on Veteran: the first Brute on wave 3, Spitter on 4, Bulwark on 5, Delver and Swarm on 6, a single one each before the full numbers.
- The ground under the Black Tide no longer turns black: the creatures stand on the real terrain in dense packs, and the land greys faintly only where the tide has passed.
- The Black Tide is now simulated and drawn on the graphics card: up to 65,000 creatures on High, which pile up against walls and pour over them.

- The Black Tide no longer bunches into hex-shaped clumps: its creatures spread across hex borders in one continuous, swirling mass.
- The strains are now forms of the Black Tide itself: the mass heaps into a Brute's rolling mound with slamming arms, a Bulwark's shield wall, a Spitter's rearing column, a Delver's burrowing ridge and a Spore Spire's tower, crawling with creatures.
- Strain forms rise out of the horde, shed creatures as they are hurt and burst apart into the mass when they die; the horde heaps up against them. Each glows in its own colour (Brute amber, Spitter green, Bulwark blue, Delver violet, Swarm cyan).
- The Swarm is now a flock of small dark birds that swirl, stretch and dive onto your guns: anti-aircraft fire tears holes in it and birds drop out of the sky as it is shot down.
- Each strain stands in a pulsing ring of its own colour, so you can pick it out of the horde.
- The Black Tide surges as one crowd: a wave now rises all at once instead of in staged beats, its stragglers run to catch up, and every creature presses forward instead of milling about.

### Audio
- The Black Tide no longer chitters, screeches or shrieks: its swarm loops and screeches are gone. You hear it as a low rumble, growls and the crunch of hits.
- The Black Tide uses recorded sound effects only: its synthesized horn, drone, tension bed, tremors, slams and bursts are gone, and its crunches and the Worm are rebuilt from real recordings.

### Interface
- The Black Tide no longer sends alerts: no wave, strain, flank or move banners, no minimap pings or edge markers for its masses, and no notices of what it is doing. Results (wave survived, hive burned) still show.
- The Field Guide gives the waves the Spitter, the Bulwark and the Delver first appear.
