# Lane: fieldworks (R22, R51, R23)

Worktree `D:/Projects/se_scratch/fb/fieldworks`, branch `fb/fieldworks`, from feature/unity-client at 9f026ae.

## R22: barbed wire drawn as a line, with tank hedgehogs: done

**Design (deviates from the plan in one place, on purpose).** The plan suggested building the wire in `TrenchRenderer`
and making it a non-building. I kept each stretch of wire as an ordinary `wire` building (a "post") and made the
*placement* and the *drawing* line-based instead:
- Server: a new drag command `wireLine { points, reverse, preview }` (`server/sim/wireWorks.js`) cuts the stroke into
  0.6-unit (15 m) chords whose ends meet and lays one `wire` post per chord, each yawed along the stroke with its front
  (hedgehog side) on the stroke's left, the same convention as a trench's fire side (F flips it). Each post passes the
  build wheel's own placement rules (`actionBases.siteRefusal`, now exported); failing posts are skipped and listed,
  the rest are built by the engineers like any field defence. Overlap with existing wire is refused (`wired`).
- Why buildings: the Blight's wire map (`hordePacks.wireStep`), the Mire lane's crossing cost, the AI's gate works,
  damage, repair, persistence, fog memory and the snapshot all keep working with no protocol change and no new
  fields. The client draws consecutive posts as one continuous run with no neighbour lookup, because the server
  makes the chord ends coincide.
- Rules (`server/sim/wireField.js`, hooked in `actionOrders.unitMotion` pace, one line): **hostile** infantry inside
  the coil belt move at ×0.4; **hostile** vehicles touching the belt or the hedgehog row move at ×0.14 (tracked)
  or ×0.08 (wheeled): they grind over it at a crawl under fire. Own and allied troops cross freely ("they know the
  lanes"). Wire stays `passable` (no obstacle cells), so pathing is untouched. I didn't do a hard block for vehicles:
  vehicle-only obstacles would need changes to the nav obstacle lists that many systems read (cover, horde, building
  lookup), with a real risk of vehicles stuck on long lines and no way to test now. The crawl gives the same
  gameplay (vehicles held in your guns).
- Def change (`actionDefinitions.js`, wire line only): cost 15 → 12 per post, radius .26 → .14, width/depth .50/.34 →
  .60/.20, new flag `line: true`, new description.
- Client: `CityRenderer.WireRuns.cs` (new): per post, a trampled earth strip (what reads as a line at strategic zoom),
  two rows of concertina in short belt pieces, and two Czech hedgehogs on the front at ~1.3 m (the old base-dressing
  ones were ~3× too big). Under construction: pickets and survey stakes first, then coils, then hedgehogs.
  Damage cuts gaps, sags the coils and tips hedgehogs. Cell-baked like every structure (≈12 instances per post),
  so there's no per-frame cost. Hooked in `CityRenderer.ComposeBuilding` (2 lines).
- Placement UI: the build wheel's Barbed Wire (`Hud.Base.cs`, any def with `line`) opens the trench stroke tool with
  option `wire` (`Commander.BeginWire`, `WireStroke`); the stroke sends `wireLine` instead of `trenchWorld`. The
  preview, red skipped posts, chip price ("12 Materials / post"), F flip and Shift-keep all reuse the trench tool.
  Chevrons are thinned to every third post.

**Files:** `server/sim/wireWorks.js` (new), `server/sim/wireField.js` (new), `server/sim/actionGame.js` (command case +
import), `server/sim/actionOrders.js` (import + 2 lines), `server/sim/actionBases.js` (`export` on siteRefusal),
`server/sim/actionDefinitions.js` (wire def), `Runtime/Cities/CityRenderer.WireRuns.cs` (new), `CityRenderer.cs`,
`Commander.Rings.cs`, `Commander.Action.cs`, `Commander.FieldPreview.cs`, `Hud.Base.cs`, `Hud.DefenseBar.cs`,
`Hud.HoverCard.cs`.

**Verify:** compile; in a skirmish open Build → Barbed Wire, drag a curve across open ground (preview shows posts,
red where refused, e.g. across a road), press F to flip, release. Look for one continuous wire line with hedgehogs on
the chevron side, with engineers building it post by post. Send enemy infantry and a tank across it: both slow sharply
inside it, and your own troops don't. Blight packs still slow at wire hexes. Look at damaged wire (artillery) for gaps.
Horde bench (`GameBootstrap.HordeBench`) wire posts now draw as runs.

**Overlaps:** Mire Blight lane (wire crossing cost): wire is still `wire` buildings, one per 15 m, so per-hex or
per-building reads keep working; a line now puts several posts in one hex. Rules lane R17 (trenches indestructible)
is untouched. Not done: the AI still places single wire posts at its gates (`actionAI.GATE_WORKS`), and doesn't yet
draw wire lines in front of its trench lines (a good follow-up in `actionAIWorks.dig`).

## R51: troops dig in by themselves, posture to suit the expected fight: done

Built on the upgrades lane's Entrenching Tools (R49 `mods.dig`, `dug()`), merged into this branch from feature/unity-client d9dd8d4.
- Server (`infantryBehaviour.js`, `DIG`, `digIn`, `expected`): every infantry squad (men > 1, not a deployed mortar)
  that holds still on open ground digs in. After 20 s it reaches level 1 (foxholes, cover .15); after 50 s, level 2 (a scrape
  line, cover .25). The cover goes through `actionCombat.cover` as a max with the other cover (1 line), and it is lost the
  moment the squad moves. Not in towns, on roads, rivers, lakes or water, in ruins (already .3 cover) or in a trench.
  A suppressed squad digs no further. Entrenching Tools speeds it up: its delay (10/7/4 s) replaces the 20 s, scaled
  for level 2, and its own blast, small-arms and suppression cuts still stack on top. `haltAt` (R49's field) is now kept for
  every infantry squad, with the same meaning.
- Expected engagement: a halted squad out of contact re-reads the threat every 2 s (one `movers.query`, radius 6, module
  array). It goes **prone** if it was shelled in the last 40 s or visible enemy armour or artillery is within 6. It goes
  **kneeling/crouched** (COVER) if visible enemy infantry is within 6. Otherwise it **stands at ease**. Once in contact, the
  existing behaviour logic takes over as before.
- Wire: the dig level goes in unit flags bits 22-23 (`behaviour.behaviourBits`, `DUG_SHIFT`). It's the same Int32 field,
  so no protocol change, and the record is re-sent only when the level changes. New unit field `dug` (in `UNIT_KEYS`,
  initialised 0 in `makeUnit`).
- Client: `UnitFlags.Dug`. In `EffectsRenderer.Foxholes.cs` (new), each dug-in squad near the camera stamps a line of
  four two-man pits (level 1) and a scrape trough joining them (level 2). The decals use a procedural pit texture on
  SE/GroundDecal in one instanced FadingMarks ring (2400). They are held 16 min and fade over 16 min (×RecoveryScale, the
  R52 8× rule), so a held line leaves its holes behind. They are stamped once per squad per level and spot, from
  GameBootstrap's near-camera infantry pass (3 lines).
- Not done: a **sitting** pose at rest. The soldier rig has no sit clip (`UnitRenderer` poses: kneel, prone, cower...), so
  "at ease" stays standing (the client already plays idle variety there). That needs an art pass (a Blender sit/rest clip).
  Men are also not drawn sunk into their holes.

**Files:** `server/sim/infantryBehaviour.js`, `behaviour.js`, `actionCombat.js` (import + 1 line), `unitShape.js`;
`Core/Units/UnitFlags.cs`, `Runtime/Effects/EffectsRenderer.Foxholes.cs` (new), `EffectsRenderer.cs` (4 hook calls),
`Runtime/App/GameBootstrap.cs` (3 lines).

**Verify:** halt a rifle squad in open grass. After 20 s pits appear round it, after 50 s a scrape joins them; move it
and the pits stay (they fade after half an hour) while the cover is gone (the hover card cover/sim). Walk an enemy tank
into view within 6: the squad drops prone; enemy infantry: it kneels. Check `tools/trench-sim.mjs` or the combat
balance sims: halted squads now get cover by default, so defenders are a bit stronger (cover .15 / .25 is below trench
cover). Run `node tools/scale-bench.mjs ... --verify` (the flags change for dug squads only).

## R23: base and defence upgrades read bigger and clearer: done

- HQ growth: the headquarters stands 18% taller per base tier (was 10%), so 1.00 / 1.18 / 1.36. One constant,
  `HqTierGrowth`/`HqTierScale` (`CityRenderer.UpgradeVisuals.cs`), used by `ComposeBuilding`'s `AuthoredBase` call and
  `HeadquartersTierDressing` (the dressing follows). Staged per-tier HQ models, where they exist, keep their own size.
- Base perimeter by tier (`BasePerimeter`, 1 line in `ComposeBasePresentationSteps` after YardClutter). Tier 1 has a
  sandbag line in short runs at the slab's edge. Tier 2 adds a gravel apron (+.26) with a ring of concrete jersey barriers,
  some with a team band. Tier 3 has a wider apron (+.40), bastion walls (the authored DefWall when present, else
  concrete with a coping) and six corner bastions with team beacons. The ring opens for the compound's lanes, map roads,
  water and any positioned non-socket building on its line, so the entrances stay gates. It is drawn inside the
  compound's recorded presentation (BaseCache key already has tier and perimeter level), so a replay costs nothing more.
- Defences: the turret head already changes per level (`Def_*_head1..3`); new is a **level badge** from level 2, a
  post beside the emplacement with a team plate and one gold bar per level, flat on top to read from the strategic camera
  (`LevelBadge`, 2 lines in `AuthoredDefense`).
- Upgrade build-up: a new public econ field `bu` (end of `actionGame.buildingRecord`, sent to everyone, omitted when
  idle) is 1..4 by quarter of a running `level`/`tier`/`perimeter` project. The client decodes it to
  `BuildingRecord.Upgrading`, adds it to `StructureStore.VisualKey` (so a cell recomposes at most 4 times per upgrade), and
  draws scaffolding that climbs in quarters round the HQ or the defence (poles, rails, planks, hazard tape, a lamp,
  a team pennant). It's static per stage, cell-baked, with no per-frame work.
- Flash: `StructureStore` notes buildings whose level goes up (or, for the HQ, its tier) in `Upgraded`, both on full and
  delta updates, live records only. GameBootstrap drains it each frame (near the camera) into `EffectsRenderer.UpgradeFlash`
  (new `EffectsRenderer.UpgradeFlash.cs`): an additive ring, a short glare, team sparks and settling dust. No shake, no debris.

**Files:** `Runtime/Cities/CityRenderer.UpgradeVisuals.cs` (new), `Runtime/Effects/EffectsRenderer.UpgradeFlash.cs` (new),
`CityRenderer.cs` (2 lines), `CityRenderer.BasePresentation.cs` (1 line + comment), `CityRenderer.Slicing.cs` (1 line),
`CityRenderer.Defenses.cs` (3 lines), `Core/Protocol/Messages.cs`, `ProtocolDecoder.cs` (`bu`), `Core/World/StructureStore.cs`,
`Runtime/App/GameBootstrap.cs` (11 lines), `server/sim/actionGame.js` (`bu` at the end of the building record).

**Verify:** compile. Advance a base 1→2→3 and check that the HQ gets visibly taller, the sandbag line becomes barriers on
gravel and then bastion walls with bastions, and that gaps stay open at every road and causeway. While the tier
project runs, scaffolding climbs round the HQ in four steps, and it flashes when the tier lands. Upgrade a defence to
levels 2 and 3 for the badge bars, the scaffold during the work and the flash. An enemy's upgrade shows its scaffold too
(`bu` is public). Check `delta.js`/scale-bench snapshot size (one small int on upgrading buildings only).

**Overlaps:** upgrades lane (R49/R47 menus) didn't touch these renderer files. Its project kinds are read by name in
`bu`, so a new structural project kind needs adding there. Rules lane R24 (bunkers): bunkers get the badge like
any levelled defence.

## Release notes

### Gameplay
- Barbed wire is now drawn as a line, like a trench: drag it across the ground and the engineers lay a continuous run of concertina wire with Czech hedgehogs on the side you choose (F flips it).
- Enemy infantry wade through barbed wire slowly and enemy vehicles grind over its hedgehogs at a crawl, held in your guns. Your own troops know the lanes through it.

- Infantry dig in by themselves when they hold a spot: foxholes after 20 seconds and a scrape line after 50, each giving cover until they move. Entrenching Tools digs much faster.
- Halted squads take the posture for the fight they expect: prone under shellfire or with enemy armour in sight, kneeling when enemy troops are near, at ease otherwise.

### Visuals
- Base upgrades read at a glance: the headquarters grows much taller with each tier, and the base perimeter steps up from a sandbag line to concrete barriers on a gravel apron to bastion walls with corner bastions.
- Upgrading defences and headquarters stand in scaffolding that climbs as the work goes on (enemy upgrades show it too), and the new level arrives with a flash.
- Upgraded defences carry a level badge beside the gun, one gold bar per level, readable from the strategic camera.
- Dug-in squads leave their foxholes and scrapes on the battlefield, and they fade only slowly after the troops move on.
- Barbed wire reads as a line in the ground: trampled earth, a double coil row on pickets and true-scale tank hedgehogs, with gaps and tipped hedgehogs where it was shelled.
