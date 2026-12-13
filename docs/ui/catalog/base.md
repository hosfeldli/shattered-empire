# Catalog: base, building and command wheels (base subagent)

Files: `Runtime/UI/RadialMenu.cs`, `Hud.Base.cs`, `Hud.BaseMenu.cs`, `Hud.DefenseBar.cs`, `Hud.DefenseRanges.cs`,
`Runtime/Input/ButtonHotkeys.cs`, `Runtime/Resources/UI/SE.Command.uss`.

Grades 1-5 (5 = matches or beats the benchmark): **C** clarity, **V** visual quality, **R** responsiveness, **F** footprint
(5 = small, out of the way). Benchmarks: StarCraft II (SC2) command grid, Company of Heroes 3 (CoH3) build menu and
tooltips, Age of Empires IV (AoE4) grid and tooltips, Halo Wars (HW) base wheel.

Line numbers are from the start of round 1 (before the changes below); "after" notes describe round 1.

## Round 1 catalog (before)

| Element | Where | C | V | R | F | Gap versus the benchmarks |
|---|---|---|---|---|---|---|
| Radial wheel component (nine 40° segments, centre info disc, outer arc, sub-rings, pages, confirm, pulse, cooldown sweep, progress ring, badge, caption, status glyph) | `RadialMenu.cs:80-1254` | 3 | 4 | 5 | 4 | Solid engine (no per-frame allocation, transform-only motion, reduce-motion honoured, keep-out clamping). Gaps: the only hover readout is the 116 px centre disc, so descriptions clip at two lines ("what it does / unlocks / per-level effects" cannot fit; AoE4 and CoH3 show a full tooltip card). No per-wedge hotkey keycap (SC2/AoE4 print the key on every button). Digits are assigned to occupied segments in order, so on fixed-angle wheels a key moves when an item appears or disappears (Militia is 7 at Tier I/II, 6 at Tier III). Locked and unaffordable look the same (dimmed icon + lock), and "done" has no state at all. |
| Centre info disc (name, detail, cost, time, key, reason, refusal flash) | `RadialMenu.cs:966-1051` | 3 | 4 | 5 | 5 | Good compact readout; too small for full details; key shows "[3]" text, not a keycap. |
| Base (HQ) wheel: tier upgrade 0°, buggy upgrade 40°, buggy 80°, engineers 120°, perimeter 240°, militia upgrade 280°, militia 320°; outer arc base production, rally, all production; hub pips + income | `Hud.BaseMenu.cs:36-74`, `Hud.Base.cs:559-576, 981-1013, 1103-1119` | 4 | 4 | 5 | 4 | Matches the BASE_MENU_REWORK layout and HW's hub idea. Tier upgrade says "Unlocks N sites and Tier II units" but not which units / facilities (AoE4 age-up tooltips list them). |
| Pad facility ring (empty pad clicked in the world: 8 facilities, world ghost on hover, locks: tier, needs, taken) | `Hud.Base.cs:1143-1187`, `Hud.BaseMenu.cs:56-67` | 3 | 4 | 5 | 5 | Shows cost/time/desc; does not say what each facility trains or produces per minute; unaffordable shows a lock glyph. |
| Pad hover hint at the cursor | `Hud.Base.cs:151-203` | 4 | 3 | 5 | 5 | Good; plain text strip. |
| Building wheel (paired: level 0°, four units at 80/120/200/320 with their upgrades to the left; generic: upgrades + training + garrison + missile) and outer arc (rally, reinforce, clear queue, demolish) | `Hud.BaseMenu.cs:247-270`, `Hud.Base.cs:1208-1351` | 4 | 4 | 5 | 4 | Queue count, progress ring and queue-state glyph per unit (better than HW). Click modifiers are crammed into the reason line. Level upgrade text does not state the mechanic per level (-15 % time, veterancy rank). |
| Training wedge (W1 queues: count, progress, state glyph, repeat stroke, Shift/Alt/Ctrl, right-click variants) | `Hud.Base.cs:1450-1521` | 4 | 4 | 5 | 5 | Unit stats (health, damage, range, command) and its upgrade owned here are missing from the hover. |
| Unit upgrade wedge (three tiers, per building) | `Hud.BaseMenu.cs:103-147` | 3 | 4 | 5 | 5 | Only the next tier's numbers; no view of all three tiers; "complete" state not visually distinct. |
| Engineers wedge + panel (three upgrades, one wedge per engineer) | `Hud.BaseMenu.cs:179-243` | 4 | 4 | 5 | 5 | Good; done upgrades use the green "active" stroke only. |
| Perimeter wheel (turret path choice with confirm, path levels, centre turret, rebuild) | `Hud.BaseMenu.cs:336-470` | 4 | 4 | 5 | 5 | Path choice lists the three levels; level wedges show only the next level. |
| Outpost wheel (tier, militia/buggy + upgrades, three plots, garrison) | `Hud.BaseMenu.cs:273-333` | 4 | 4 | 5 | 5 | Plot build ring lacks the production rate of each option. |
| Garrison wedge + sub-ring (eject, exit rally, occupants) and unit-wheel Garrison targets | `Hud.Base.cs:665-822` | 4 | 4 | 5 | 5 | Good. |
| Build wheel (B): trench, road, sandbags, watchtower, bunker, AT, AA, outpost, artillery; outer arc sensor post, repair station | `Hud.Base.cs:1864-1940` | 3 | 4 | 5 | 4 | Description only; no combat stats (range, damage, health, territory claimed), which CoH3 shows for emplacements. Positional digits needed for muscle memory (B then 5 = bunker every time). |
| Terrain wheel (T) | `Hud.Base.cs:1942-1974` | 4 | 4 | 5 | 5 | Fine. |
| Unit wheel (C): move, attack-move, hold, withdraw, abilities with cooldown, air missions, dig in, garrison / leave, detach | `Hud.Base.cs:1976-2088` | 4 | 4 | 5 | 4 | Fine; per-wedge keycaps would teach the direct hotkeys. |
| Secured-ruin wheel (Establish base) | `Hud.Base.cs:1121-1139` | 4 | 4 | 5 | 5 | Fine. |
| Defensive build bar | (removed 2026-11-16; the Build wheel replaces it) | - | - | - | - | Spec B11 is superseded. |
| Tool chip (placement / target / patrol / terrain / stroke cost, rotate keys, Shift several, cancel) | `Hud.DefenseBar.cs:55-212` | 4 | 4 | 5 | 4 | Good. Rotate keycaps fixed at build time (a rebind shows the old key until restart). |
| Placement feedback at the cursor (refusal in red, snap note and ×3 surcharge in amber, partial strokes) | `Hud.DefenseBar.cs:213-292` | 4 | 3 | 5 | 5 | Explains refusals at the cursor (reasons come from `Commander.PlacementRefusal`). Text only, no glyph. |
| Defense range toggle (minimap console button) | `Hud.DefenseRanges.cs` | 4 | 4 | 5 | 5 | Fine; tooltip names no key. |
| Button hotkeys (any wheel item / HUD button can be bound in Settings › Controls › Buttons) | `ButtonHotkeys.cs` | 3 | - | 5 | 5 | A bound key is never shown on the wheel, so players cannot see or learn it. |
| Smart defaults | - | 2 | - | - | - | The wheels forget what you used last (AoE4/SC2 have no equivalent; HW keeps the cursor on the last wedge). |
| Map-builder / Blight-mode building options | - | - | - | - | - | None exist on the server today (matchRules has no building toggles; Blight rules are mode/difficulty/outbreak only). Nothing to surface. |

## Round 1 changes

Not started: the subagent stopped (usage limit) after this catalog; no code in this area was changed in round 1. The gaps above are the backlog (see ../PROGRESS.md).
