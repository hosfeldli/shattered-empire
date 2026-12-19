# Mire anti-air lane progress (2026-12-19)

Branch `fb/mireair` (from feature/unity-client, merged with bb3929c, the legacy roster removal). The user's request:
"The mire need something to deal with air troops."

## Part 1: Spore Spires (server) - done, tested

`server/sim/mireSpires.js` (new). The Mire grows stationary Spore Spires (`blight_spire`, a knot-style Blight unit: in
`game.units`, not a mover, not in `h.live`) out of dense, stable slick near player aircraft. They only exist while
players field aircraft.

- Cap: `min(10, ceil(aircraft * 0.5))`. A growth check runs every 5 s at most. The spire sprouts on the densest hex within 2
  tiles of an aircraft's tile, with mass at least 150, no fire or blocking, and at least 3.5 tiles from other spires. It drains 80 mass
  from the hex and its neighbours. It takes 8 s to grow before it can fire.
- 200 hp (times the mode's hp multiplier). It lobs a glob every 3.6 s for 22 damage, at range 5 tiles. It only targets aircraft
  between altitude 0.1 and 1.7, so it hits helicopters, drones and jets making low runs (Warthog runs at 0.52). Cruising jets
  at 2.1 and bombers at 2.6 and above are safe. Flight time is 1 s + 0.13 s per tile, with a lead on the target's velocity.
  The glob hits if the target is within 0.8 + its radius and 1 altitude unit of the landing point, so aircraft that turn hard dodge it.
- Death: normal damage; burning ground under it costs 40%/s of its max hp; a slick thinner than 20 creatures in its hex and the ring around it makes it
  wither at 12%/s. Death events tell the client whether it died, burned or withered.
- Kill credit goes through `hordeHit`, the same as other Blight specials. Wire: `hordeWire.sp = [[uid,x,z,hp%,grown%,state]]`.
- Hooks: 3 lines in `horde.js` (spireHooks / spireStep / spireWire). CREATURES gets a `blight_spire` entry in `hordeDefs.js`.
- Save and restore: spire state lives on `h` (spires, globs, spireNext) and round-trips exactly (tested).

## Part 2: the Worm's swat - done, tested

`server/sim/mireWorm.js`: `WORM.swat = { dmg: 110, r: 1, alt: 1.1, low: 1.1 }`. During the arc the head and 3 points
behind it are checked every 2 ticks. Aircraft at altitude 1.1 or lower within 1 tile plus their radius take 110 damage, once per
leap. The eruption strike now hits low aircraft (altitude 1.1 or lower) with the swat instead of skipping them. Event
`{o:'worm', ty:'swat'}`.

## Part 3: AI - done

`server/sim/actionAIAir.js`: the AI's air AA filter treats `blight_spire` like `air_defense`.

## Part 4: client - done (compiled with Roslyn against the Unity DLLs; not compiled or played in the Unity editor)

- Model: `tools/blender/build_mire_spire.py` writes `Resources/Models/MireSpire.bytes` (3,360 tris) and `MireSpire_lod1.bytes`
  (859 tris). It's a glossy black stalk with three ridged collars, a spore sac with a lip, roots and thorns, and orange glow in
  the grooves, veins and throat. It uses the Mire/Worm visual language and the `SE/MireWorm` shader (the same vertex-colour channels).
- `Horde/MireSpires.cs`: 2 instanced HordeBatches (LOD switch at 45 units), at most 16. Each spire grows in, sways, kicks
  when it fires, charges its glow before a shot, and melts when burning or withering. It's created only when spires exist.
- `Effects/EffectsRenderer.MireAir.cs`: glob arc (beads plus trail, scheduled with emitDelay, so nothing runs per frame),
  splash or hit burst, and the Worm's swat burst.
- `Horde/MireWorms.cs`: the swat snap, where the first 7 segments lunge for 0.45 s.
- `App/GameBootstrap.Horde.cs`: event wiring, a one-time "SPORE SPIRE" announcement and a map ping on the first growth, and sounds.
- `Horde/HordeMinimap.cs` (spike glyph), `Horde/HordeHud.cs` (kill name), `UI/FieldGuide.cs` (new entry).

## Verification

- `npm test`: 676 tests, 675 pass, 0 fail (1 skipped), and the load test passes.
- `test/mire-air.test.js` (new, 5/5): spires appear only with aircraft and respect the cap; globs hit only low aircraft;
  fire kills spires; save and restore is exact; the Worm swats a helicopter mid-arc once per leap. `mire-worm.test.js` 3/3.
- Mire bench, after the merge, with no aircraft in the bench: 10k hordeStep p95 1.35 ms and tick p95 2.41 ms; 100k
  hordeStep p95 1.33 ms and tick p95 2.31 ms. A probe with 20 held helicopters over slick grew 7 spires, and spireStep took
  0.006 ms per call.
- Renders: `D:/Projects/se_scratch/shots/mireair/spire.png` and `glob.png`.

Not verified in game: the Unity editor compile and Play Mode, how the spire looks in game, how readable the glob arc is,
the swat snap, the minimap glyph, and how AI air wings behave near spires. The tests hold aircraft in place with a test-only harness.

## Release notes

### Blight
- The Mire now fights back against aircraft. While you field aircraft, it grows Spore Spires out of thick slick: tall tar stalks that lob burning globs at helicopters, drones and jets on low attack runs.
- Spore Spire globs fly a slow, visible arc, so aircraft that turn away in time dodge them. Shoot a spire down, shell it, or burn the slick under it. Spires also wither when the slick around them thins out.
- The Worm now snaps low-flying aircraft out of the air when it leaps through them or bursts out of the ground beneath them.

### Air
- High-flying jets and bombers are out of a Spore Spire's reach. Helicopters, drones and jets diving in low are not.

### AI
- AI air wings now treat Spore Spires as air defence and avoid hunting targets under them.
