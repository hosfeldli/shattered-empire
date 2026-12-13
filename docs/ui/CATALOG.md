# UI catalog (index)

Every screen, panel, widget, tooltip, notification, input path and in-world marker of the Unity client, graded 1–5 for
**clarity**, **visual quality**, **responsiveness** and **screen footprint** (5 = matches the best of StarCraft II,
Company of Heroes 3 and Age of Empires IV; 3 = functional but visibly below that bar; 1 = missing or broken).
Grades are from code review only (no Play Mode); the lead's final pass confirms them in play.

| Area | Detail file | Catalog status |
|---|---|---|
| Base, building, unit, build and terrain wheels; tool chip; placement | [catalog/base.md](catalog/base.md) | Done (round 1) |
| Menus, lobby, match setup, map builder, settings, release notes, post-match | [catalog/menus.md](catalog/menus.md) | Done (round 1); its "This round" column is a plan |
| HUD: selection panel, command card, control groups, production, placement and title cards | summary below | Summary only |
| Minimap, console, toasts, alerts, event log, bookmarks, pause | summary below | Summary only |
| Tooltips, hover cards, order and refusal feedback, cursors, field guide, hints | summary below | Summary only |
| In-world markers: selection, health, badges, order lines, rings, combat states | summary below | Summary only |
| Design system: type, colour, spacing, components, motion, sound, icons | summary below | Summary only |

## Summary grades (C clarity / V visual / R responsiveness / F footprint)

| Element | C | V | R | F | Main gap (vs SC2 / CoH3 / AoE4) | State after round 1 |
|---|---|---|---|---|---|---|
| Selection panel, units (`Hud.Selection.cs`) | 4 | 4 | 5 | 4 | Was: type boxes only, no per-unit health, no state, one text stance button | Rebuilt: portrait, role, per-unit tiles (24) with health / veterancy / state edge, SC2 click modifiers, combat-state pill, order strip with keycaps, cooldowns and "why unavailable" |
| Selection panel, buildings and sites (`Hud.Action.cs`) | 4 | 4 | 5 | 4 | Text-heavy; no portrait | Round 4: portrait header with owner edge, level / tier pips, status line; classes instead of inline styles; updates per snapshot |
| Command wheels (`RadialMenu.cs`, `Hud.Base*.cs`) | 3 | 4 | 5 | 4 | No keycaps per wedge; locked vs unaffordable vs done look alike; hover detail clipped to the centre disc | Keycap per wedge, positional digits, locked / unaffordable / done looks, side card with counters and armour |
| Minimap (`Minimap.cs`) | 4 | 4 | 5 | 4 | No filters; no team pings | Alt+click team pings (sent, relayed, drawn in the pinger's colour, logged); filters for units, objectives and weather; round 4: territory and fog-dimming filters |
| Alerts, toasts, event log, bookmarks (`Hud.Navigation.cs`, `Hud.Console.cs`) | 4 | 4 | 5 | 5 | Under-attack sound used a missing cue (silent) | Sound fixed (`notify`); ping entries in the log |
| Order and refusal feedback (`Commander*.cs`) | 3 | 3 | 5 | 5 | Command refusals showed raw server text; no sound | Every server refusal code has a plain sentence; confirm / denied cues (Order sounds setting) |
| Onboarding (`Hud.Onboarding.cs`) | 4 | 4 | 5 | 5 | Only the scripted tutorial; no in-match tips | One-time context hints with a setting and reset |
| Tooltips and hover cards (`Hud.Tooltips.cs`, `Hud.HoverCard.cs`) | 3 | 4 | 4 | 4 | No role / counters / facing lines; behaviour states not shown | Hover card shows the combat state and veterancy; counters and facing wait for combat's catalog (backlog H1b) |
| In-world markers (`Military/UnitRenderer.*`, `Commander.Markers/Rings`) | 3 | 3 | 5 | 4 | No suppression / cover / facing; selection circle plain | Ground ring amber / red / green inner ring for suppressed, pinned or broken, in cover; ring-count shape cue, selection glow and far-zoom band; round 4: order-acknowledged pulse |
| Menus, lobby, settings | 4 | 4 | 4 | 4 | See menus.md | F3 readout rebindable; FFA 3–8; random-map generation options; settings search and grouped Controls; round 4: Blight mode / difficulty / outbreak pickers, lobby ready count |
| Post-match | 2 | 3 | 4 | 5 | A 15 s text card; no stats | Summary screen: result, length, per-player rows from game-over stats, army chart (backlog P1b) |
| Keys and rebinding (`InputFacade.cs`) | 4 | 3 | 5 | 5 | F10 clash; F3 hard-wired | Fixed: `diagnostics` action, binding version 7 |

The backlog with priorities is in [PROGRESS.md](PROGRESS.md).
