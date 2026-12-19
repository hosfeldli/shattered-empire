# Lane: polish (client fixes and UI), feedback pass 2026-12-18

Items in order: G1, G2, R36, R40, R27, R3, R53, R48.

## G1: building level chevrons anchored to the roof (done)
- `Runtime/Cities/CityRenderer.LevelDressing.cs`: `RankSpotOf` rewritten. Each staged model's roof is sampled once
  per model and stage on a 25×25 grid (`RoofGridOf`, same `MeshTopData`/`MeshTop` scan the damage marks use). The plaque's
  spot is searched per level: every grid point inside the plaque's circle (its half diagonal, so the fit holds for any
  building yaw, because the plaque is laid out in screen terms) must be roof, the flattest spot nearest the roof's centroid wins,
  and the plaque rests on the highest point under it. The flatness test relaxes in three passes (5 mm, 35 mm, 80 mm) so
  curved Quonset roofs and crowded roofs still get a roof spot; the ground in front of the doors is used only for a model
  without any roof. The old power-plant/lab apron exception is gone. The 5 mm first pass rejects the modelled roof emblem's
  rim, so the plaque goes beside the emblem, not over it.
- Improvement on the plan: the plan said "footprint roof height and centre". The exact centre is usually where the
  modelled emblem sits, so the spot is the flat area nearest the centre instead.
- Verify: a base with every facility at levels 1–3 from the default camera (compare `level-labels.jpg`). Each plaque lies
  flat on its own roof, inside the roof edges, not over the emblem; the AFV hall (Quonset) and the power plant have theirs
  on the roof too. Check a stage-1/2 damaged building as well.

## G2: rivers stay continuous when zoomed out (done)
- Cause: past `TerrainRenderer.LodDistance` a chunk draws its coarse ground LOD (a 6-triangle fan per hex, no carved
  channel). The river ribbon is laid on the detailed ground (+.014), so the coarse ground stood over it everywhere except
  about one spot per hex. Those spots also sat lower, in the valley height fog, so they read as pale dashes.
- `Runtime/Terrain/ChunkMeshJob.cs`: `CoarseHeight` (the Lo mesh's own plane) and `RiverLift`: each ribbon vertex packs its
  lift over the coarse ground into the TexCoord0 (`Biome`) slot, which water never used. Bank vertices also carry their
  outward direction and the ribbon's half width.
- `Runtime/Terrain/TerrainRenderer.cs`: chunks drawn with the Lo mesh draw their water with a second material
  (`farWaterMaterial`, `_RiverFar = 1`). It's a per-material float, so the SRP batcher still works; near chunks are unchanged.
- `Runtime/Resources/Shaders/Water.shader`: the vertex stage lifts by `uv0.r * .6 * _RiverFar` and, far away, widens a
  ribbon to at least ~3 px (`SE_ViewDistance * .0016` half width). Without that a sub-pixel stream still rasterises into dashes.
  There is no river foam to fade: the shader already keeps whitecaps off rivers (`1 - river`).
- Merge note: R36 (below) edits the same Water.shader fragment; the main checkout has someone's uncommitted Water.shader
  edits, so the lead must merge three ways.
- Verify: zoom fully out over a map with rivers and streams (compare `dotted-river.jpg`): one unbroken line, no white
  dashes. Zoom in through the LOD band (Settings → Terrain detail): no floating sheet over the channel near the camera.

## R36: less visible pattern on the ocean (done)
- `Runtime/Resources/Shaders/Water.shader` (fragment, the normal gradient only). The swell was a few fixed plane waves, which
  beat into a regular lattice. Now: (1) the waves run on a domain-warped plane (two large-scale noises, ±5.5 units, drifting
  slowly), so the crests bend and never line up; a third wave at an incommensurate heading was added. (2) A large-scale
  noise (`swell`, .4–1.3) swells and calms them patch by patch. (3) Two value-noise slope layers (finite differences of
  `SE_CloudNoise`), rotated 37° and −61°, at scales 1 : 2.618, scroll in different directions. (4) The normal strength
  fades to 35 % between 25 and 140 units of view distance.
- The plan suggested two normal-map textures. The shader has no textures and the project's water is fully procedural, so
  procedural layers do the same job without new assets. The cost is about 10 value-noise evaluations per water pixel.
- Merge note: the main checkout has someone's uncommitted Water.shader edits; this changes only the `gradient` block
  (and G2 the vertex stage and properties).
- Verify: open sea at operational and strategic zoom, calm and stormy weather: no repeating diagonal lattice; the
  whitecaps and rain ripples still show.

## R40: idle infantry never slide (done, client only)
- Cause: each man's drawn point *was* his place in the squad. A halted squad's places creep: the squad point settles
  (`TrackFoot` spring) after server yield steps (`actionOrders.js` makes an idle allied squad step aside .08 every 0.7 s)
  and snapshot corrections, and the settle/cover spreads ease about. That creep is slower than the walk threshold
  (`smoothstep(.3, 1.4, speed/leg)`), so he slid in his idle pose.
- `Runtime/Military/UnitRenderer.Infantry.cs`: new `PlantFigure` (static, Burst-safe), shared by `FollowFigure` (managed
  path) and the `SquadJob` (`UnitRenderer.Emit.cs`). Each man has an actual standing point (`figPx/figPz`) and a walking
  flag (`figWalk`). In a halted squad (speed < half a leg length/s) he stays planted until his place is half a stride
  away, then walks there at ≥1.6 leg/s, with the displacement eased in by his walk weight. He stops on his place. In a
  moving squad he closes on his place at no less than its own speed. The walk weight is driven by the speed he means to
  go at; the gait phase still advances by the ground actually covered, so his feet stay planted. A walking man plays the
  baked rig's full stride (`rigStride`). Three new per-figure arrays, no allocations.
- Server: no change needed. There is no idle jitter in `infantryBehaviour.js`; the only idle motion is the real yield
  step, which now shows as a short walk. The client's plant/step rule is the dead-band the plan asked for.
- Verify (Play Mode): halt rifle squads next to a road that other units drive through (they yield). Watch at battle zoom:
  men stand still, then take a few steps and stop; nobody glides. Marching and charging squads look as before; prone
  crawling still works; the operational-zoom figures behave the same way.

## R27: the minimap turns with the camera (done)
- `Runtime/UI/Minimap.cs`: every map layer (terrain images, storms, dots, marks, including the Blight overlay drawn through
  `MapToPanel`) now sits on one `rotor` element inside the clip. Each tick the camera's heading is read from the footprint
  the minimap already gets (`ViewCorners`: far-edge midpoint minus near-edge midpoint), and the rotor is turned by
  `-turn` about the disc centre (`style.rotate`, only when the angle changes). No GameBootstrap change was needed.
- North marker: the bezel's north tick moves round the rim to wherever north is (it is drawn brighter while rotation is
  on), and an "N" label sits just inside the rim at north (one UI element, moved by `translate`).
- Clicks: `ToMap` turns the clip-local point back by `+turn` before projecting, so left-click/drag (camera jump),
  right-click (orders), Alt+click (pings) all land where the map shows.
- Setting: `Minimap.RotateWithCamera` (PlayerPrefs `se.minimap.rotate`, default on), a "Rotate with camera" switch in the
  minimap filter panel (`Hud.Navigation.cs`, one row plus the tooltip). Off keeps north up and hides the "N".
- Verify (Play Mode): rotate the camera (Q/E or middle drag): the map turns so the view's forward is up, the footprint
  trapezoid stays upright, the N and tick track north. Click a spot on the turned map: the camera jumps there; right-click
  orders go there; turn the switch off: north up again. Check the Z local/close views and a wrapping map.

## R3: the "little cars" (done; needs a word with the user)
- Finding: civilian traffic was already gone from matches. `TrafficSystem` has not been constructed anywhere since
  cc67c9d (2026-11-11), and every parked or civilian car in the city builder is suppressed (`CityRenderer.Put`, `PutRot`,
  `Module` return early for `Part.Car`/`Part.Truck`). The menu and intro scenes don't use it either. **So the car in
  `little-car.jpg` is not civilian traffic.** It matches the **engineer's "Utility Car" upgrade**
  (`UnitRenderer.UpgradeKit.cs` `KitBegin`: an engineer with that kit is drawn as a small car painted half its body colour
  and half the team colour, with a team hard hat and an amber roof beacon). Engineers are automatic units that roam to
  repair and build, which explains a lone orange car driving across open fields.
- Change: deleted the dead `Runtime/Cities/TrafficSystem.cs` (+ .meta). Nothing referenced it, so traffic can't come back
  by accident. No gameplay or visual change.
- **For the lead / user:** the decision "remove the cars" assumed they were civilian. If the user also wants the engineer's
  utility car gone or made more obviously military (olive body with a team band, a crane or tool bed), that is an art /
  upgrade-kit call (R49 is redoing the upgrade lines anyway). I did not change it.
- Verify: none for the deletion beyond the compile. Confirm with the user that the orange car was an engineer: select one
  and check the hover card.

## R53: right-click on the wheel cancels production, refunded (done)
- Finding: right-click on a unit's training wedge already sent `cancelTrain` (−1; Shift all; Ctrl pause; Alt priority,
  `Hud.Base.cs` `TrainItem`). But the server kept what the item in progress had consumed ("cancelling never refunds"),
  and the wheel's other paid projects (building level upgrade, HQ tier, missile) had no right-click at all.
- Server `server/sim/actionProduction.js`: `cancelProduction` (cancelTrain) and `clearQueue` now **refund** what the
  abandoned item had consumed (`refund()`). Not-started items were never charged. A building that is lost or captured
  still refunds nothing (`dropProduction` unchanged). Reply: `cancelled: { count, refunded, lost: 0 }` (`lost` kept for
  older clients).
- Server `server/sim/actionBases.js` + `actionGame.js` (one import name, one `case`): new command
  `cancelProject { id }` cancels a paid project, an era level (`kind 'level'`), an HQ tier (`'tier'`) or a strategic missile
  (`'missile'`), and refunds its cost in full (all are paid up front). The perimeter purchase is not a project you can cancel.
- Client `Runtime/UI/Hud.Base.cs`: right-click on the level-upgrade, HQ-tier and build-missile wedges sends `cancelProject`
  while one is under way (their busy text says "right-click cancels (refunded)"). The cancel toast now reads "… · 80
  Materials refunded" (`RefundText`; research cancels, which stay unrefunded, keep the "lost" text). The training wedge's
  text now says "right-click cancels and refunds".
- Test updated (not run): `test/production-scheduler.test.js` "Test B" now expects the 80 consumed to be refunded on
  cancel/clear (1000 back) and not on a lost building (920).
- Not touched: unit-upgrade research cancel (Shift+right-click, no refund). R49 is redoing that menu.
- Verify: `node --test test/production-scheduler.test.js test/base-menu-rework-2026-11-20.test.js test/overhaul.test.js`.
  In Play Mode: queue a tank, let it reach ~50 %, right-click its wedge; the resources come back and the toast says so.
  Start a building level upgrade, HQ tier, or missile and right-click the wedge: it is cancelled and refunded in full.

## R48: infantry-scale munitions, no explosions from small arms (done)

**Files**: `server/sim/actionCombat.js` (impact event: `gr`/`rk` kit flags appended at the end), `Runtime/App/GameBootstrap.cs` ("impact", "hit" and "bhit" cases), `Runtime/Effects/EffectsRenderer.Combat.cs` (Flight.Small, shoulder-rocket body/flare/streak/trail at man scale, a grenade in flight is a small dark dot, new `BulletStrike` and `RocketHit`), `Runtime/Effects/EffectsRenderer.Upgrades.cs` (GrenadeBurst and RocketBackBlast shrunk to about a third).

- Small arms: the "hit" case used to call `fx.Impact(p, .3f, ...)` (a small explosion) on half of the heavy hits. It now calls `BulletStrike`: sparks and a grey fleck on armour, earth or masonry dust and chips otherwise.
- Building hits ("bhit", not destroyed) used to draw `fx.Explosion(p, .7f)` plus the explosion sound for every hit, including rifle fire. Now they draw masonry dust and chips with `AudioDirector.Strike`. Projectiles with a blast still draw their explosion via their own 'impact' event. Collapse is unchanged.
- Impact events for a squad's grenade (`gr`) no longer draw the generic shell blast (scale ≥ .6, about 15 m), only the flight's GrenadeBurst plus a quieter bang. A squad's rocket (`rk`) draws `RocketHit` (Explosion .24 plus flecks).
- An older server without the flags falls back to the previous generic blast.
- Not touched: GameBootstrap.GunRun.cs (air lane, the A-10 strafe), tank/AT gun rounds and artillery.

**Merge notes**: one-line edit in actionCombat.js (fields at the end). GameBootstrap.cs edits are confined to three event cases. If the R47 grenades lane changes GrenadeBurst sizes, keep its sizes and these man-scale proportions.

**Verify**: in a match, rifle squads firing at a building or a tank should show dust or sparks and never a fireball. A grenadier's grenade should be a small dark lob with a burst a few metres wide. An AT squad's rocket should be a thin dart with a small wisp trail and a modest burst. Artillery, tank HE and bombs should look unchanged.

## Release notes
### Fixes
- Rivers and streams no longer break into a dotted white line when you zoom out; they stay one continuous line at every zoom.
- Building level chevrons now sit on each building's roof instead of hanging off the edge or lying on the ground beside it.
### Visuals
Grenades and infantry rockets are now drawn at soldier scale, and rifle and machine-gun fire no longer makes explosions on buildings or vehicles: just sparks, dust and chips. Only weapons with a blast explode.
- Idle soldiers no longer glide over the ground: a man stands still, and when he needs to shift his spot he walks there and stops.
- The open sea no longer shows a repeating wave pattern: swells bend, rise and calm in patches across the water.
### Interface
- Right-click a unit on the production wheel to cancel it and get back everything it had used so far. Building upgrades, headquarters tier upgrades and missiles under construction cancel the same way, refunded in full.
- The minimap now turns with your camera, so what is ahead of you is always up. An N on the rim shows north. Turn it off with "Rotate with camera" in the minimap filters.
