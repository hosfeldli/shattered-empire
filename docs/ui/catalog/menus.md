# Menus catalog (menus subagent, wave 1)

Scope: main menu, skirmish / watch setup, multiplayer pages, lobby, match rules, map picker and preview, map builder,
settings (every tab), controls and rebinding, release notes, update banner, pause-menu entry points, loading and title,
the game-over card and the new post-match summary. Grades are 1-5 against StarCraft II, Company of Heroes 3 and
Age of Empires IV: **C** clarity, **V** visual quality, **R** responsiveness (input, feedback, no layout jumps),
**F** footprint (uses space well, out of the way). Paths are relative to `unity/Assets/ShatteredEmpires/Runtime/`.
Grades are "before this round". **Status (lead, after the usage-limit cut-off): the subagent stopped before writing any code. The "This round" column and the post-match section below are the PLAN, not done work; none of it is built yet, and the requests listed at the end were not filed.**

## Main menu (B15)

| Element | Where | C | V | R | F | Gap vs benchmarks | This round |
|---|---|---|---|---|---|---|---|
| Frame (left, full height, 460 / 880 wide) | `UI/MainMenu.cs:34`, `SE.Menu.uss:8` | 4 | 4 | 4 | 4 | Width animates; fine. AoE4 uses a darker full-bleed backdrop for wide pages; ours keeps the world visible (good). | - |
| Title block "SHATTERED / EMPIRES" | `MainMenu.cs:308` | 4 | 3 | 5 | 4 | Font only; no emblem/logo mark. SC2/AoE4 have a crafted logo lock-up. | Request: logo art (art) |
| Root items (Continue, New Skirmish, Multiplayer, Map builder, Training & Extras, Settings, Quit) | `MainMenu.cs:312` | 5 | 4 | 4 | 5 | Mouse only: no keyboard/controller focus ring or arrow navigation. | Keyboard focus (Up/Down/Enter) on every menu list; focus ring style |
| Inline quit confirm (4 s) | `MainMenu.cs:325` | 5 | 4 | 5 | 5 | - | - |
| Status line + version + build | `MainMenu.cs:46` | 4 | 3 | 5 | 5 | - | - |
| Escape / mouse back = one level | `MainMenu.cs:91` | 5 | - | 5 | - | Parity with SC2. | - |

## New Skirmish / Watch AI Match (one setup page)

| Element | Where | C | V | R | F | Gap | This round |
|---|---|---|---|---|---|---|---|
| Format segmented (1v1-4v4, FFA 3, FFA 4) | `MainMenu.cs:473` | 4 | 4 | 4 | 4 | No FFA 5-8 (8-player FFA is the scale target); one row cannot hold 10 segments. | Two rows: Teams (1v1-4v4) and Free for all (3-8 players) |
| Seat rows (you, allies, rivals; difficulty / personality cycles; income; close seat) | `MainMenu.cs:705` | 4 | 3 | 4 | 4 | Cycle chips hide the options (CoH3 uses dropdowns). Rows stay 36 px; fine to 8 seats. | Team colours follow the colourblind setting; 8 distinct team colours |
| "Every AI" difficulty + help line | `MainMenu.cs:476` | 5 | 4 | 5 | 4 | - | - |
| Rules: victory, starting resources (+ help lines), custom rules editor | `MainMenu.cs:489`, `MainMenu.Rules.cs` | 4 | 4 | 4 | 3 | Custom rules expand inline (long page). | - |
| Battlefield: map picker (preview, filter Fits / All, list), Map builder button | `MapPreview.cs:667` | 4 | 4 | 4 | 4 | Preview 136 px is small next to AoE4's large minimap preview. | - |
| Random world: style, size, seed (roll / clear) | `MainMenu.cs:511` | 4 | 4 | 4 | 4 | None of the new generation options (layout, biome, water, relief, cover). | Generation options row block (maps contract 2), sent as `mapGen` |
| Commander name | `MainMenu.cs:526` | 4 | 4 | 4 | 4 | - | - |
| Watching: speed, spectator view | `MainMenu.cs:563` | 5 | 4 | 5 | 4 | - | - |
| Start / Watch (footer) | `MainMenu.cs:534` | 5 | 4 | 5 | 5 | Enter does not start. | Enter on the page presses the primary button |

## Multiplayer

| Element | Where | C | V | R | F | Gap | This round |
|---|---|---|---|---|---|---|---|
| Host a lobby + opening format | `MainMenu.cs:773` | 4 | 4 | 4 | 4 | Same 6-format limit. | Teams / FFA rows |
| Browse public lobbies (4 s refresh, Watch / Join) | `MainMenu.cs:826` | 4 | 4 | 4 | 4 | No ping or sort; acceptable for the player count. | - |
| Join a friend (Steam) | `MainMenu.cs:1012` | 4 | 4 | 4 | 4 | - | - |
| Join / Spectate by code (paste, Enter) | `MainMenu.cs:1065` | 5 | 4 | 5 | 5 | - | - |
| Advanced (name, server) | `MainMenu.cs:797` | 4 | 3 | 4 | 5 | - | - |

## Lobby (B16)

| Element | Where | C | V | R | F | Gap | This round |
|---|---|---|---|---|---|---|---|
| Code row: code, copy, Private/Public, Invite Steam friends | `MainMenu.cs:1120` | 5 | 4 | 5 | 4 | - | - |
| Format row (host edits, guests read) | `MainMenu.cs:1129` | 4 | 4 | 4 | 4 | FFA 5-8 missing. | Teams / FFA rows |
| Teams with seat rows (dot, name, tags, income, AI cycles, + AI / Close / Sit / Team ›, ready icon) | `MainMenu.cs:1388` | 3 | 3 | 4 | 4 | Who is ready is a faint icon at the row end; no "3 of 4 ready" summary; team colour only on a 10 px dot; host controls not labelled. CoH3 shows a clear READY tag per row. | READY / NOT READY tag per human; ready summary line; team band colour; host-only hint |
| Spectators + Watch instead / Take a seat | `MainMenu.cs:1142` | 4 | 4 | 4 | 4 | - | - |
| Battlefield (picker; host only), random world style/size | `MainMenu.cs:1148` | 4 | 4 | 4 | 4 | No generation options. | Generation options for the host; summary for guests |
| Rules (victory, start, custom) / summary text for guests | `MainMenu.cs:1159`, `:1343` | 4 | 3 | 4 | 4 | Guests see one long line. | Summary includes the generation options |
| Starting bases (custom map; MAP_BUILDER_TEAMS) | `MainMenu.Builder.cs:70` | 4 | 4 | 4 | 4 | - | - |
| Invite Steam friends list | `MainMenu.cs:1519` | 4 | 3 | 4 | 3 | Takes vertical space under the columns. | - |
| Footer: Leave, Ready, Waiting / Start match | `MainMenu.cs:1181` | 4 | 4 | 4 | 5 | Start disabled reason only in tooltip. | - |

## Map builder (`UI/MapBuilder.cs`, maps agent owns the Generation tab through a claim)

| Element | Where | C | V | R | F | Gap |
|---|---|---|---|---|---|---|
| Canvas (paint, base markers in team colours), info line | `MapBuilder.cs:472` | 4 | 3 | 4 | 4 | Point-filtered texture; no zoom; no symmetry tools (maps stream F plans symmetry). |
| Paint tab: Brush (ocean, land, hills, mountain…), Bases (place/remove), Points of interest (8 kinds), Brush size, Map size, Name, Undo / Clear, 4 save slots, help text | `MapBuilder.cs:505` | 4 | 3 | 4 | 3 | Long right column; help is a wall of text. |
| Generation tab: Forest coverage, Dense forest, Season, Tree height, Hills height / gradient, Ruins, Power supplies, Generate switches (rivers, lakes, neutral cities, outposts, supply caches, base streets), Standard generation | `MapBuilder.cs:647` | 3 | 3 | 4 | 3 | Labels without one-line explanations (tooltips only); new biome / water / relief / features keys from maps contract 2 not yet shown (maps adds them). |
| Footer: Use this map | `MapBuilder.cs:572` | 5 | 4 | 5 | 5 | - |

## Settings (`UI/SettingsView.cs`, shared by the main and pause menus)

| Tab / row | C | V | R | F | Gap | This round |
|---|---|---|---|---|---|---|
| Header, tabs column, scrolling pane, footer "Restore defaults (this tab)" | 4 | 4 | 4 | 4 | No search across tabs (SC2 and AoE4 have neither; CoH3 has descriptions per row). | Search box over every tab; each row has a one-line explanation |
| Graphics: Preset (Low/Med/High/Ultra/Custom), Shadows, Shadow distance, Terrain detail, Vegetation density, Vegetation distance, Effects and particles, Unit detail distance, **Large battle detail**, Cloud deck, Weather effects, Render scale, Anti-aliasing, Post-processing, **Ambient occlusion**, **Depth of field**, Vertical sync, Frame rate limit | 3 | 4 | 4 | 4 | Explanations are a paragraph after the rows; no "costs FPS" hint; nothing says what applies instantly. Preset to Custom works. | Per-row line ("Big FPS cost", what it does); preset note |
| Display: Window mode | 4 | 4 | 4 | 5 | No resolution / monitor choice (borderless at native). | Explanation line |
| Audio: Master, Effects, Ambience, Music, Sound credits | 4 | 4 | 5 | 5 | - | Lines |
| Interface: Interface scale, High-contrast markers, Open unit wheel on selection, Reduce UI motion, **Team colours** (Standard / Colourblind-safe), **Alert sounds**, Check for updates, Share diagnostics | 3 | 4 | 4 | 4 | Team colours applies next match but that is buried in a paragraph. | "Next match" tag; per-row lines |
| Camera: Edge pan, Pan speed, Screen shake, Reduced motion | 4 | 4 | 5 | 5 | - | Lines |
| Controls: Camera keys (Arrow / WASD), every action (keycap, "Also: …" conflict), Buttons (find, per button chord, remove) | 3 | 3 | 4 | 3 | One flat list of 46 actions with long labels; conflicts only say "Also: X" with no fix; no grouping; new actions (camera bookmarks, idle units, event log, toggle HUD, diagnostics) mixed in. SC2 groups hotkeys and offers swap. | Grouped (Camera, Selection and groups, Orders, Build and wheels, Interface, Game speed); conflicts in red with **Swap** and **Clear other**; search filters actions too; reset per tab kept |

## In-match entry points (owned by the hud subagent, listed for completeness)

| Element | Where | C | V | R | F | Note |
|---|---|---|---|---|---|---|
| Pause menu (Resume, Settings, Field guide, Invite, Leave match, Quit) | `UI/Hud.Shell.cs:800` | 5 | 4 | 5 | 5 | Pushes the same SettingsView. |
| Loading strip and title card (B17) | `UI/Hud.cs:355` | 4 | 3 | 4 | 5 | Text strip only; AoE4/CoH3 show a map preview and tip on loading. Request to hud. |
| Game-over result card | `UI/Hud.Action.cs:1095`, `Hud.cs:761` | 4 | 3 | 4 | 5 | Disappears after 15 s; no stats, no path back to the menu besides the pause menu. | Opens the post-match summary |

## Post-match summary (new, `UI/PostMatch.cs`)

Was: nothing (the result card only). SC2/CoH3/AoE4 all have a score screen with per-player rows, tabs and a timeline.
Planned (not built): full-screen summary 3 s after game over: result banner (Victory / Defeat / Draw / Match complete) with how it was won
and the match duration; per-player rows grouped by team in team colours (HQs held, kills, units lost, units built,
buildings built / lost, resources gathered, score) filled from the server's game-over `stats`, with columns the server
does not send yet shown as "—" (request filed); your own client-side tallies (units fielded, peak army, buildings, held
HQs) and a timeline of your army size with the match's events (falls, battles, lost bases) drawn from what the client
saw. Buttons: Keep watching (closes), Main menu (leaves the match).

## Release notes and update banner

| Element | Where | C | V | R | F | Gap |
|---|---|---|---|---|---|---|
| "What's new" window (version list, search, categories, charts, images) | `UI/ReleaseNotes.cs` | 5 | 4 | 4 | 4 | Rich; parity or better. |
| Update banner (available / progress / failure link) | `UI/UpdateBanner.cs` | 5 | 3 | 5 | 5 | Inline styles; fine. |

## Requests from this area
- design-system: a `.se-focus` ring token / style for keyboard focus on buttons (local fallback in SE.Menu.uss).
- hud: loading strip with the map preview and a tip line (B17 polish).
- server: richer game-over `stats` (see REQUESTS.md).
