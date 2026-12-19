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

## Release notes

### Gameplay
- Barbed wire is now drawn as a line, like a trench: drag it across the ground and the engineers lay a continuous run of concertina wire with Czech hedgehogs on the side you choose (F flips it).
- Enemy infantry wade through barbed wire slowly and enemy vehicles grind over its hedgehogs at a crawl, held in your guns. Your own troops know the lanes through it.

### Visuals
- Barbed wire reads as a line in the ground: trampled earth, a double coil row on pickets and true-scale tank hedgehogs, with gaps and tipped hedgehogs where it was shelled.
