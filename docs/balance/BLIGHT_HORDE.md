Summary
The Blight becomes a true horde mode: each creature is far weaker, and waves keep growing in numbers without end. Wave 1 brings about 30 bodies, wave 20 about 3,600 and wave 40 about 11,000 (one player, Veteran). Players have no army limit in this mode.
Today's Blight scales the other way. Creature health and damage grow every wave, the live cap is 180 creatures for one player (600 at most), and a wave that would go over the cap is turned into fewer, tougher elites (hordeDefs.js, planRoster).
Three changes make the new version work:
• Flat strength, growing numbers. Health and damage barely change over a run. The body count is what climbs.
• Packs. The server simulates the swarm as packs of 8–40 bodies, so 10,000 bodies cost about the same as the 500 or so individual creatures Blight already handles.
• No army limit. Players can build as many units as they can afford, and income grows with the horde.
The modes, lanes, hives, rot, husks, special creatures, warnings and difficulty tiers all stay.
Wave growth
A wave fields 30 × wave^1.6 swarm bodies for one Veteran player, with no upper limit. That gives about 1,200 bodies at wave 10, 3,600 at wave 20 and 11,000 at wave 40.
The count is multiplied by 1 + 0.55 per extra player and by the difficulty's budget (0.6 / 1 / 1.4 / 1.9). Specials and bosses come on top. The time pressure from the current design is dropped: the count rises per wave only, so players always know what the next wave brings.
Creatures
Swarm creatures lose about two-thirds of their health so that one machine-gun burst drops several. Specials stay individual units with their warnings, but only a few come per wave. The Colossus stays a real boss.
Swarm (simulated in packs)
Creature
Health now → new
Damage now → new
Points now → new
Change
Crawler
30 → 8
3 → 1.5
3 → 1
Most of every wave; climbs walls as a pile (see Packs)
Husk
48 → 12
3.5 → 2
4 → 1
Still rises from your dead, 0.17 per man
Spitter
52 → 18
6 → 3
7 → 3
Acid splash unchanged in size
Mauler
260 → 90
20 → 10
16 → 8
Still 4× against structures; the swarm's wall-breaker
Broodsac
120 → 40
3 → 1.5
12 → 5
Bursts into 6 Crawlers, which join the nearest Crawler pack
Specials (individual units)
Creature
Health now → new
Per wave
First wave
Leaper
70 → 35
1 per 4 waves
4
Bloater
150 → 60
1 per 5 waves
6
Screamer
90 → 40
1 per 8 waves
8
Colossus
2,400 (unchanged)
every 5th wave, +1 per 15 waves
5
Specials keep their abilities, warnings and counters from the current design. The Bloater's blast and the Colossus's slam and charge are unchanged, so they stay the threats players must pick out of the crowd. A Screamer's frenzy now applies to every pack it reaches, so one Screamer can speed up hundreds of bodies.
Scaling per wave
• Health: ×(1 + 0.01 per wave), at most ×1.5 (today: grows without limit).
• Damage: unchanged over the run (today: +4% per pressure level).
• Speed: up to +20% (today: up to +35%).
• Elite conversion is removed. Bodies over the live budget wait in a reserve and pour in as the front dies.
Packs
A pack is one server unit that stands for 8–40 bodies of one swarm creature. The server moves, targets and damages the pack; each player's client draws its bodies. With 500 live packs as the target, the server handles about as many entities as Blight's current cap of 600 creatures while showing 10,000+ bodies.
What a pack holds
• kind (crawler, husk, spitter, mauler), n (bodies left), per-body health, and front (health left on the body currently taking hits).
• A footprint radius that grows with the square root of n, so a big pack covers more ground and is easier to hit with area fire.
• The usual creature fields it already has: lane, flow-field steering, surge rally, frenzy.
Rules
1.  Movement. Packs steer on the existing flow fields (soft, hard, flank) and lane waypoints, as creatures do now.
2.  Contact damage. A pack attacks with only the bodies that fit around its target: about 6 around an infantry squad, 10 around a vehicle and 12 along a building edge. A 40-body pack surrounds a target rather than hitting it 40 times.
3.  Taking damage. Damage kills bodies one at a time, and overkill carries over to the next body. Area damage kills the share of the pack inside the blast (see Weapons).
4.  Split. A pack splits in two when it is over 40 bodies, when it stretches past 1.5 hexes, or when part of it is blocked and part is free.
5.  Merge. Two packs of the same kind merge when they are within half a hex and the total is 40 or fewer.
6.  Wall piles. A pack against a wall builds a pile from its bodies. Once the pile reaches 12, bodies climb over at 4 a second and form a new pack on the far side. This replaces today's rule that 3 stuck Crawlers start climbing.
7.  Husks. A dead infantry squad raises a husk pack where it fell, as today.
8.  Broodsac bursts add their Crawlers to the nearest Crawler pack within 1 hex, or start a new one.
Everything stays on the server and uses the match's seeded random numbers, so replays and saves stay deterministic. Specials and bosses stay individual units because there are only a few of them.
Weapons against the swarm
Weapons that hit an area or fire long bursts carry the late game, and rifles fall off. That pushes players toward combined arms without new rules. Today's weapon definitions (weapons.js) already have the hooks: burst counts on hitscan weapons and a blast radius on shells and bombs.
Weapon
Against a pack
Role over a run
Rifles (burst 3)
Up to 3 bodies per burst
Main defence for waves 1–10, then backup
Machine gun (burst 6)
Up to 6 bodies per burst
Backbone of every line
Tank coax
Up to 4 bodies per burst at short range
Clears packs that reach the tanks
Mortar, howitzer, bombs (blast 1 hex)
Kills every body in the lethal core, half in the outer ring
Breaks packs before they reach the walls
Tank cannon HE (blast 0.46–0.52)
A small area kill
Good on packs piled at a wall
Tank trample
Kills bodies under the hull as it drives through, at most 8 per second
Lets armour push into thin packs; thick ones slow it down
Two additions
• Flame Squad (Tier I infantry): a short cone that kills bodies over time and leaves burning ground for 6 seconds. Packs steer around fire, so it can hold a gap.
• Wire obstacle (field defence): cheap, slowed packs by half while they crossed it. Removed 2026-12-23 (user: "Remove the barbed wire line"); old saves drop and refund it.
The current design doc notes there is no dedicated anti-swarm weapon yet; these two fill that gap.
Player side
Players have no army limit in Blight matches (objective horde): they can build as many units as they can pay for. Outside Blight, the normal limits stay.
Army limit removed
• Today armyCapacity in actionProduction.js caps each player at 140 / 220 / 300 capacity by era (and the match's armyLimit). In a horde match it returns no limit.
• Production queues never wait in the capacity state. They wait only on materials and energy.
• The HUD shows the unit count with no maximum.
• Blight Outbreak (the horde as a third party in a normal war) keeps the normal limits, because that is a normal match.
Income grows with the horde
With no limit, money decides army size, so income has to keep pace with the waves.
• Kill bounty: 0.25 materials per swarm body, 3 per special, 60 per Colossus, paid to whoever made the kill.
• Wave drop: today's drop (160 materials + 34 a wave, 40 energy + 11 a wave) stays.
• At wave 20 (about 3,600 bodies) the bounty adds about 900 materials, close to the wave drop of about 840, so the horde roughly doubles what a wave pays.
• Hive and Heart payouts stay as they are.
Defences
Field defences (bunkers, sandbags, turrets) need no capacity today, and that stays. Players hold lines with a mix of units and works, not units alone.
Kept from Blight
Everything below works as it does now, now fed by packs.
• Modes: Survival, Holdout (12 / 15 / 20 / 25 waves by difficulty, then The Tide), Purge (hives, then the Heart), Versus (spite sends extra bodies to the leading team) and Outbreak.
• Difficulty: Recruit, Veteran, Nightmare and Apocalypse keep their breather lengths, husk rates and payouts. Their wave budget (0.6 / 1 / 1.4 / 1.9) now multiplies body count, and their health and damage multipliers stay as they are.
• Players: body count grows by 1 + 0.55 per extra player, and each player's base gets its share of spawns.
• Lane maps: Hollow Vale, Mill Crossing, Citadel Hill, Saltcliff and Last Bastion keep the guarantee that nothing spawns behind the players. A lane now carries a stream of packs.
• Hives and rot: hives spawn packs; the rot still speeds and heals creatures on it, and recedes when a hive burns.
• Warnings: surge, wind-up and breach events, gate arrows and the horn before each wave stay as they are.
• AI allies: they still fortify the gate in use between waves (actionAI.blightStep).
One open bug carries over: horde save and restore loses the horde state's v and civ fields (docs/agents/REQUESTS.md). It should be fixed before packs add more state to saves.
Network and Unity rendering
The server sends packs, not bodies, and each player's client turns every pack into its bodies. That keeps network traffic in line with what Blight sends today.
Network
• A pack goes out as a creature motion record does now (tile, position, heading, velocity: about 6–10 bytes per moving creature per update), plus its body count and spread when they change.
• 500 moving packs at 10 updates a second is at most about 50 KB/s per player, before the existing cut for creatures outside the camera. Sending 10,000 bodies one by one would take about 1 MB/s.
• New events: split, merge, pile (wall pile height) and climb (bodies going over), so the client can animate them.
Drawing the bodies
• Each pack's bodies are laid out in a jittered disc around its centre, seeded by pack id and body number, so every player sees the same crowd.
• Bodies drift toward the pack's heading with a little jostle and stagger, so a pack reads as a mob, not a formation.
• When n drops, the bodies nearest the hit play a death animation and leave a corpse decal for 20 seconds, up to a fixed number on screen.
• A wall pile is drawn as bodies stacked up the wall to the pile height, and climbers animate up and over.
• HordeBatch already draws creatures in instanced batches. It needs GPU vertex animation for the swarm and three levels of detail: full models close up, the existing low-detail models at mid range, and flat sprites or a moving texture on the rot from far out.
Target: 20,000 bodies on screen at 60 FPS on the reference PC (i5-8600K, RX 7600 XT, 1080p, High). This is a goal to measure, not a result.
Performance budgets
The server's horde step stays at or under 3 ms with 500 live packs, the same target the current design sets for 600 creatures. Every safeguard acts on the horde, never on the players' armies.
Budget
Target
Where it is measured
Horde step (server)
≤ 3 ms at 500 packs
PROFILE hooks in hordeCreatures.js
Whole server update
well under 100 ms (10 a second)
the worker's tick stats; it warns above 50 ms average
Network per player
≤ 50 KB/s at 500 packs
snapshot sizes
Client
60 FPS with 20,000 bodies drawn
Unity benchmark on the reference PC
When the horde gets too big
1.  Bigger packs. When live packs reach 500, the largest pack size rises from 40 to 80, and then to 120, so more bodies fit in the same number of entities.
2.  Reserve. Bodies past the live budget wait at the spawn and come in as the front dies, so the pressure never stops.
3.  Client detail. Corpses, far-off bodies and effects drop in detail before the frame rate does.
The risk without an army limit
Player units cost the server more per unit than packs do: they path, aim and pick targets one by one. A solo player at wave 30 could field several hundred units. The project's goal of 8,000 units in an 8-player match gives headroom, but large armies need to be part of every benchmark. If the server falls behind, the horde valves above act first.
Build plan
Build a Crawler-only prototype first and measure it before anything else. If the server and client hold their budgets at 5,000 bodies, the rest is content and tuning.
1.  Fix the save bug (horde v and civ lost on restore) so pack state saves cleanly.
2.  Prototype: a blight_pack unit with move, contact damage and burst and area kills, on Hollow Vale with Crawler packs only, scaled to 5,000 bodies. Measure the horde step, whole server update, snapshot size and client FPS.
3.  Packs in full: split, merge, wall piles and climbing, husk and Broodsac packs, and save and restore (horde.js, hordeCreatures.js, hordeDefs.js).
4.  New scaling: the body-count curve, flat health and damage, reserve instead of elites, specials per wave (hordeDefs.js: planRoster, hordeScale, wavePoints).
5.  No army limit in horde matches (actionProduction.armyCapacity), the kill bounty, and the HUD count.
6.  Weapons: burst and area kills against packs, tank trample and Flame Squad (wire removed 2026-12-23) (actionCombat.js, weapons.js, actionDefinitions.js).
7.  Unity: pack expansion, deaths, piles and climbing in HordeRenderer and HordeBatch, GPU vertex animation, and far-off detail levels.
8.  Balance: sims across every mode and tier. Target: a solo Veteran Survival run usually ends between waves 18 and 25.
Tests
[ ] Bodies are conserved: every split, merge, climb and burst keeps the total count.
[ ] Damage is conserved: bodies killed match damage dealt and weapon kill limits.
[ ] Save and restore keep every pack's kind, count and health.