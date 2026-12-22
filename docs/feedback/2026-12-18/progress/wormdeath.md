# wormdeath: the Worm keeps exploding after it is killed

Lane `fb/wormdeath` (from `feature/unity-client` 5f93e3f, live 0.12.0). The user: "There is a worm bug where it
continuously explodes after it's killed."

## Reproduction (headless)

The Worm was killed on a boss wave (seed 11, wave 5) in each way it can die, and its `horde`/`worm` events were counted
for 300 ticks after:

| death | 0.12.0 events after the kill | boss kills credited |
| --- | --- | --- |
| shot down in the air | none | **0** |
| shelled on its mound | none | 1 |
| burnt to death as it lands | **318 `impact`, 23 `die`**, never removed | **23** |
| burnt to death as it surfaces | one more `die` | **2** |

## Root cause

`server/sim/mireWorm.js`. `stepOne` signals that a worm is gone by returning `false`, but the arc branch always returned
`true` after `impact()`, and the mound branch always returned `true` after `erupt()`.

When the worm landed on burning ground (napalm, flamethrowers, a burning hive: `m.FIRE`), `impact()` burnt it to death:
`hurt` credited the kill, `died` emitted `die`, and the unit was deleted. But the record stayed in `h.worms` in its arc
phase, with `t1` already past. Every tick after that it ran `impact()` again:

- `strike()`: the blow and real damage to everything round the landing point;
- another `impact` event (the eruption and burst on the client);
- while the ground still burnt, another `hurt`, then another `die` and another boss kill.

This went on for the rest of the wave. It is the "continuously explodes" the user saw. The same hole after `erupt()`
gave a second death and a second boss kill to a worm burnt as it surfaced. A match saved in that state kept the dead
record, so it kept exploding after a restore too.

Two smaller faults turned up on the way:

- A worm shot down above ground scored no boss kill. Its unit is no pack, so `hordeHit` ignored it.
- A warhead could not reach the mound. `strategicBlast` never called `wormBlast`.

## Fix

Server (`server/sim/mireWorm.js`):
- A death is final. `died()` latches `w.dead` and emits `die` once only, and `hurt()` does nothing to a dead worm. The arc
  and mound branches return `!w.dead`, so a dead worm leaves the list on the tick it dies. `wormBlast` removes it by the
  same flag.
- `stepOne` drops a record with `hp 0` and no unit (one saved by the old bug) without another death.
- A worm that lands in fire strikes first, then burns, so its `impact` comes before its `die`.
- The `die` event now carries `d` (the bodies its mass bursts into, `WORM.deathSpill` = 15 % of its full mass, drawn only)
  and `r` (their reach).

`server/sim/hordePacks.js`: `hordeHit` credits the Worm's boss kill when it is shot down (score, stats). The killer's own
kill count still comes from combat, as for every unit.

`server/sim/actionCombat.js`: `strategicBlast` calls `wormBlast`, so a warhead on the mound hurts it like a shell does
(x2).

Client:
- `MireWorms.cs`:
  - `NoteDeath(id)` latches each worm's death. It returns true the first time only.
  - The dead worm's track is kept for `DeathTime` (1.8 s). The pose is frozen where it died, and `Collapse` slumps the
    body under its own weight into the tar: the head topples first, each segment falls and sinks, and the glow and
    girth fade.
  - `Spill` throws a burst of the creatures that formed it off every segment (and off the mound's humps for a death under
    the ground), once. The clingers fall off fast while it slumps.
  - A dead worm's id is never brought back, whatever the server still sends.
  - `Dispose` works in edit mode.
- `GameBootstrap.Horde.cs`:
  - The `die` case plays only when `NoteDeath` is true: gore, the eruption, a burst, bodies flung out of the splash
    (`NoteThrow` with `d`/`r`), a small shake, the sounds and the "THE WORM IS DEAD" banner.
  - `HordeKill` draws nothing for a `blight_worm` kill event, so the death is not drawn twice.

## Tests

- `test/mire-worm-death.test.js` (new) covers each way the Worm dies: shot down, shelled on its mound, a warhead on its
  mound, burnt as it lands, under the ground and as it surfaces. Each gives exactly one `die`, then no `impact`,
  `erupt` or `swat` event (the only events its blows and swats come with), no record, no unit, one boss kill and one
  scored kill. It also checks a death across a save and restore, a save holding a dead record from the old bug, and
  `wormClear`. Against the 0.12.0 code, 4 of the 9 tests fail.
- `unity/.../Tests/MireWormsTests.cs` (new, EditMode) checks that a death plays once, the body collapses and is gone,
  and neither a stale record nor a repeated `die` brings it back.

## Release notes

- Fixed the Worm exploding over and over after it died. A worm that burnt to death as it landed kept striking the ground, damaging your units and buildings, and counting as killed again, every moment for the rest of the wave.
- The Worm now dies once and reads like it: its body collapses into the tar where it fell and the mass that formed it bursts apart in a spray of creatures, then it is gone.
- A Worm shot down in the air now counts as a boss kill in your score and match stats, and a strategic missile on its mound now hurts it like a shell does.
