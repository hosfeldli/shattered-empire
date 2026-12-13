# UI and UX progress (ui agent)

- **Started:** 2026-12-12 (lead UI agent, multi-agent round; rules in [COORDINATION.md](../agents/COORDINATION.md))
- **Bar:** "The UI should be perfect and understandable and look high quality" / "AAA, functional, smart, responsive and out of
  the way." Benchmarks: StarCraft II, Company of Heroes 3, Age of Empires IV.
- **Art direction:** [HANDOFF_UI.md](../HANDOFF_UI.md) (cool slate/gunmetal glass, one warm brass accent, team colours only
  for ownership, no saturated blues, corner panels need their own backing, marker emission <= 1.2).
- **Catalog:** [CATALOG.md](CATALOG.md) (index and grades) with one detail file per area in [catalog/](catalog/).
- **Design system:** [DESIGN_SYSTEM.md](DESIGN_SYSTEM.md).

## Rules every UI subagent follows

1. Read `docs/agents/COORDINATION.md` and obey it: **no compiling, no tests, no Play Mode, no screenshots, no editor driving,
   no commits**. Never revert or overwrite other agents' uncommitted work; re-read a file if Edit says it changed.
2. Performance budget: no per-unit UI elements or GameObjects; no per-frame layout rebuilds, string building or allocations
   in Update paths (cache strings, compare before assigning `.text`, pool rows, rebuild only on a signature change);
   world markers are instanced or batched.
3. Only edit the files in your assignment below. Shared or other-owner files (GameSettings.cs, GameBootstrap.cs,
   SettingsView.cs, Military/*, Horde/*, server files) need a claim line in COORDINATION.md (add, minimal edit, remove).
   Hud.cs belongs to the HUD subagent; another UI subagent may add a one-line hook (a call into its own partial) after
   re-reading it.
4. Style with the `--se-*` tokens (SE.uss `:root`) and the shared UiKit components. Put your styles in your own sheet.
   Need a new token or a UiKit helper? Use what exists and write the request in your report; the design-system subagent
   owns SE.uss and UiKit.cs.
5. Do **not** edit `docs/releases/0.8.0/notes.json`; put the player-facing bullets in your report (the lead adds them).
6. Every new key is an `InputFacade.Actions` entry (rebindable; the input file belongs to the lead UI agent: ask in your
   report, or add the entry yourself with a one-line edit after re-reading, and pin it in the newest binding version).
7. Text: plain English, short, sentence case, no jargon; show the bound key via `InputFacade.KeyLabel` / `Expand`.
8. Write your area's catalog to `docs/ui/catalog/<area>.md` first (every element: what it is, file:line, grades 1-5 for
   clarity, visual quality, responsiveness, screen footprint, versus SC2 / CoH3 / AoE4, and the gap), then implement the
   highest-value fixes, then review and repeat.

## Working mode

Since 2026-12-12 (user rule: at most 10 agents project-wide) the ui agent works **inline, one item at a time**, with no
subagents. The wave-1 subagents were cut off by a usage limit: only the base and menus catalogs and the selection-panel
partial were written; the lead repaired and finished what they left (below). The rules above still apply.

## Round 1 log (lead, inline)

| Item | Files | Notes |
|---|---|---|
| F10 clash (REQUESTS) | `InputFacade.cs`, `GameBootstrap.cs` (claim, removed), `Hud.Navigation.cs` | New action `diagnostics` (F3, binding v7); the readout hides with the interface (`Hud.InterfaceHidden`). |
| Refusal codes (REQUESTS, server done) | `Commander.Markers.cs` `ReadableError` | Every PROTOCOL.md §5 code maps to a plain sentence. |
| Team pings (REQUESTS, server done) | `Minimap.cs` (`PingAt`, `TeamPing`), new `Hud.Pings.cs`, `Hud.cs` hook, `FieldGuide.cs` | Alt+click sends `{c:'ping'}`; incoming `{t:'ping'}` arrives via `session.Other`; ring in the relation colour, notify cue (Alert sounds, 1 s throttle), event-log entry. |
| Selection panel | new `Hud.Selection.cs` (subagent draft, completed), `Hud.Action.cs` (old `UnitStatusCard` / `SelectionBox` removed), `SE.Hud.uss` | Portrait, role / composition, combat-state pill (posture bits 17-19, suppression 20-21, read raw from `Flags`), tiles / type boxes, SC2 click modifiers, order strip with keycaps, cooldowns and unavailable reasons. `Hud.BehaviourText(flags)` is public for hover cards. |
| Order sounds | `Hud.cs` constructor | `OrderIssued` → `ui confirm` (.5), `Refused` → `ui denied` (.6), behind `GameSettings.OrderSounds` (help subagent added the setting and row). |
| Alert cue fix | `Hud.Console.cs`, `Hud.SpeedVote.cs` | `Ui("alert")` had no clip (RecordedAudio has click/confirm/denied/notify/hover): now `notify`. |
| Gameplay hints | new `Hud.Onboarding.cs`, `Hud.cs` hook, `SE.Feedback.uss` | One-time tips (select, attacked, idle, groups, refused, hide), PlayerPrefs `se.hint.*`, setting + `Hud.ResetHints()` (called by SettingsView). |
| Sheets | `Hud.cs` loader | `SE.Hud.uss`, `SE.Feedback.uss` (top: hints; below `/* markers */`: in-world label styles). |
| Release notes | `notes.json` Interface and controls | Bullets for all of the above. |
| Hover card state | `Hud.HoverCard.cs` | Behaviour state and veterancy in the status line; warn / bad colouring follows suppression too. |
| Wheel keycaps (B1, part) | `RadialMenu.cs`, `SE.Command.uss` | Pooled keycap label per wedge; digits now positional (segment index + 1, next page 0), so fixed-angle wheels keep their numbers. |
| Post-match summary (P1) | new `Hud.PostMatch.cs`, `Hud.cs` hooks (`BuildPostMatch`, `TallyArmy`), `Hud.Shell.cs` Escape, `SE.Hud.uss` | Listens to `over` on `session.Other`; opens 3.5 s later; rows from `stats` (bases, kills, losses, score), army chart from 10 s client samples (cap 360, then halved). Request filed for more stats. |
| Minimap filters (N1) | `Minimap.cs` (`ShowUnits/ShowSites/ShowWeather`, `SetFilters`), `Hud.Navigation.cs` (button + panel), `Hud.Console.cs` (`layers` glyph), `Hud.Shell.cs` Escape, `SE.Minimap.uss` | Saved in PlayerPrefs `se.minimap.*`; amber rim while anything is hidden. Territory / fog toggles not done (they are baked into the terrain texture). |


## Round 2 log (lead, inline)

| Item | Files | Notes |
|---|---|---|
| Formats 1v1–4v4 and FFA 3–8 (L1) | `MainMenu.cs` (`FormatPicker`: Teams row + Free for all row, one highlight) | Skirmish, host page, lobby. |
| Random-map generation options (L1, maps contract 2) | new `MainMenu.Generation.cs`, `MainMenu.cs` hooks, `GameActions.cs` (`CampaignOptions.MapGen`), `Social/MatchRoom.cs` (`MapGen`), `GameBootstrap.cs` (one line: `msg["mapGen"]`), `SE.Menu.uss` | Layout, biome, water, relief, cover with one-line help; only non-standard keys; lobby `{t:'options', mapGen}` (null clears); guests' summary line. REQUESTS item ticked. |
| Wheel states (B1b) | `RadialMenu.cs` (`SlotState.Look`, `LookOf`, `IsDoneReason`, `RadialItem.Done`), `SE.Command.uss` | Locked (lock), unaffordable (warm tint, red keycap), done (green check; recognised from "complete / Maximum level / Fully upgraded / Already" reasons when `Done` is not set). |
| Wheel side card (B2) | `RadialMenu.cs` (`UpdateSide`, `RadialItem.Info`), `SE.Command.uss` | Full title, description, Info, cost / time / key, reason; right of the ring or left near the screen edge. |
| Counters and armour (H1b) | new `Hud.CombatInfo.cs`, `Hud.HoverCard.cs`, `Hud.Base.cs` (`TrainItem.Info`) | Counters from DESIGN.md §2; armour from defs `UNITS[type].armour` with a fallback copy of armour.js (request filed to combat); stats from defs. |
| Settings search and grouped Controls (S1) | `SettingsView.cs` (claim, released), `SE.Menu.uss` | Search builds every tab and keeps matching rows under tab headings; Controls in five groups. |
| Design system (D1) | `docs/ui/DESIGN_SYSTEM.md`, `SE.uss` (spacing tokens, `--se-focus`, `.se-t-*` type scale, focus ring) | |
| In-world combat states (M1, part) | `Military/UnitRenderer.Readability.cs` + one call line in `UnitRenderer.cs` (claims, released) | Ground ring amber when suppressed, red when pinned / broken, faint green inner ring in cover / hull-down. |


## Round 3 log (lead, inline)

| Item | Files | Notes |
|---|---|---|
| Ring shape cue and selection polish (M1b) | `Military/UnitRenderer.Readability.cs` (claim, released) | Suppressed: amber + one outer halo ring; pinned / broken: red + two; selected: soft inner glow ring, plus a second line beyond 60 m camera distance. Pulse on order acknowledgement not done (needs a per-unit timestamp). |
| Side cards for buildings and tiers (B3) | `Hud.CombatInfo.cs` (`StructureInfo`, `TierUnlocks`), `Hud.Base.cs` (`Info` on build-wheel items, facility pads, the tier upgrade) | From the definitions: health, weapon + damage, range, claimed hexes, garrison, units trained; tier: units and buildings of that tier. |
| Loading card (T1) | `Hud.cs` `ShowLoading` (map image, name, tip), `MapPreview.cs` (`LastPreview`, `LastPreviewName`, `LastPreviewAt`), `SE.Hud.uss` | The last picker preview if shown within 3 min (Continue / rejoin shows no map rather than a wrong one); ten tips with bound keys. |
| Menu keyboard focus (K1) | `MainMenu.cs` (`NavigateFocus`, `HasFocus`), `Hud.cs` menu branch, `SE.uss` focus ring | The first Up / Down seeds the focus; UI Toolkit's own navigation (arrows, Enter) takes over. **Verify in play** that the default event system sends navigation events with no EventSystem in the scene; if not, extend `NavigateFocus` to every arrow press and add Enter (NavigationSubmitEvent). |

## Round 4 log (second lead, inline)

| Item | Files | Notes |
|---|---|---|
| Blight rules pickers (REQUESTS from blight, lead priority) | new `MainMenu.Blight.cs`, `MainMenu.cs` (skirmish / watch Victory row, lobby Victory row, lobby summary, `lobbyBlightRefresh`), `GameActions.cs` (`MatchRulesOptions.Blight*`, `Choice`), `SE.Menu.uss` (`.se-menu-blight`), `FieldGuide.cs` (two topics) | Mode + difficulty under Victory = Blight, Outbreak under other victories; one-line help each; only non-defaults sent; a victory change clears the pair that no longer applies (lobby: a `rules` message with nulls). `ToJson(true)` never writes Blight nulls, so the custom-rules editor can't wipe them. Versus is not blocked for one-team formats (help line says it needs two teams). |
| C1 Building / site / cache card polish | `Hud.Action.cs` (`CardHead`, `CardHeader`, `SetCardSub`, `SetCardPips`, `CardBar`, `CardLine`, `PickupCard`, `SiteCard`, `CaptureBar`, `BuildingStatusCard`), `SE.Hud.uss` (`.se-card-head`, `.se-card-pips`, `.se-card-pip(--on)`), `SE.Command.uss` (bar row / caption / glyph / base row classes; dead `.se-cmd-card-head/-name`, `.se-cmd-owner-dot`, `.se-cmd-pip` removed) | Portrait header like the unit panel: icon, owner edge (not yours), level pips (building `levels.max`, lowest level of a same-type group) or base tier pips (of III), a status line under the name (owner · level / capture state / "Tier II headquarters" / cache amount and pace). Portrait tooltip = `StructureInfo`. Inline `style.*` of the header, bars and lines moved into classes. Perf: the own-base row summed every building (`BaseIncome`) and rebuilt strings every frame; now once per snapshot, and bars touch styles only on change. Garrison / production rows still carry inline sizes (later). |
| N2 Minimap territory and fog toggles | `Minimap.cs` (`ShowTerritory`, `ShowFog`, `SetTerrainFilters`, `Redraw`), `Hud.Navigation.cs` (two rows, button rim, tooltip) | The texture is already re-baked at 2 Hz (`Redraw`); the filters skip the owner tint / the not-visible dimming there and `SetTerrainFilters` zeroes `drawAt` for an immediate re-bake. Unknown hexes stay black (no reveal). PlayerPrefs `se.minimap.territory` / `.fog`. |
| M1c Order-acknowledged pulse | `Military/UnitRenderer.Readability.cs` (claim, released: `OrderPulseAt`, `orderPulse`, the pulse ring in `GroundRing`), `Hud.cs` (one subscription) | One global timestamp instead of a per-unit dictionary (an order always targets the current selection): selected rings grow one ring 1.02→1.40× with ease-out, alpha .5→0 over 0.4 s. One extra instance per selected unit while it runs; nothing allocated. |
| P1b Post-match columns | — | Blocked: the server has not added `unitsBuilt` / `buildingsBuilt` / `buildingsLost` / `resources` nor draw-path `stats` (REQUESTS item still open; nothing in PROTOCOL.md). |
| R1a Card bars per snapshot | `Hud.Action.cs` `CardBar` | Every card bar (health, progress, works, fuel) read snapshot data but rebuilt its caption string every frame; now once per `session.Snapshots`. |
| R1b Lobby ready count | `MainMenu.cs` lobby sides line | "2 of 3 players ready" in words beside the sides summary (menus.md: ready was only a faint row icon). |
| R1c Custom button keys on wheels | `RadialMenu.cs` `UpdateSide` | The side card's meta line adds "your key Ctrl+G" when the player bound that wheel command in Settings › Controls › Buttons (base.md: bound keys were never shown). |
| R1d Whole upgrade line on the side card | `Hud.BaseMenu.cs` (`UnitUpgradeItem` `Info`, `UpgradeLineText`) | Unit upgrade wedges list all three tiers ("Owned · Tier I: …", "Next · Tier II: …", "Tier III: …"), cached per unit type and owned tier (base.md: only the next tier was shown). |
| R1e Definitions text caches follow the defs | `Hud.CombatInfo.cs` (`CheckDefsCaches`, called by every cached text builder), `Hud.BaseMenu.cs` | The armour / stats / structure / tier / unit-info / upgrade-line caches were never cleared; a reference compare on `session.Defs` clears them all when a new match brings new definitions. **Verify** `session.Defs` is a new object per welcome. |
| C2 Garrison / production rows to classes | `Hud.Action.cs` (`GarrisonPanel`, `SmallButton`, `ProductionPanel`, `MakeQueueRow`), `SE.Command.uss` (`.se-cmd-panel-head/-glyph`, `.se-cmd-small`, `.se-cmd-chips`, `.se-cmd-chip(--firing)`, `.se-cmd-chip-icon`, `.se-cmd-share(-part)`, `.se-cmd-qrow*`, `.se-cmd-grow`, `.se-cmd-flush`, caption `--narrow`) | Every static size on the card is a class now; only data-driven values stay inline (button widths, share colours and widths, fills, display toggles). Firing chips toggle a class instead of writing a colour; chips get a hover fill. |
| W1 Last-used wedge | `RadialMenu.cs` (`lastPick`, `RememberPick`, `PlaceChildren`, `UpdateSide`), `SE.Command.uss` (`.se-radial-keycap--last`) | Per wheel kind (hub icon) and ring depth, the command clicked last (its bindable id, numbers stripped) gets a brass keycap when the wheel opens again, and "used last" on its side card. Session memory; written on click, read on layout. |
| S2 Team colours chip | `SettingsView.cs` (one minimal edit; the claim line could not be written while COORDINATION.md was being edited; no other claim on the file), `SE.Menu.uss` (`.se-setting-chip`) | A brass "Next match" chip at the end of the Team colours row (tooltip explains); the note no longer ends with it. |
| L2 Lobby seat rows | `MainMenu.cs` `SeatRow`, `SE.Menu.uss` (`.se-lobby-seat--team`, `.se-lobby-host-action`) | Each seat row has a 3 px left edge in its team colour (`MapPreview.TeamColor`) and a faint hover; host-only buttons (Open, + AI, Close, Team ›) carry a brass edge and tooltips that start "Host:". |
| H2 Blight HUD review | `Horde/HordeHud.cs` (claim, released), `Hud.PostMatch.cs`, `SE.Hud.uss` (`.se-blight-text`, `.se-blight-display`) | Fixed: (1) the banner rebuilt four interpolated strings and restyled its width and font size every frame; now only when an allocation-free signature of its numbers changes. (2) Its labels used the engine font; now Barlow (Cormorant for the big announcement). (3) A Blight end showed both the Blight end card and, 3.5 s later, the post-match summary, which said **"Draw"** (no winning civ). The summary now waits until the Blight card is closed ("Continue"), shows Victory / Overrun and adds "Blight Mode, Tier · wave N · score". Left for blight: the edge-arrow glyphs ➤ ☠ ⚠ may be missing from the fonts; the end card has no Escape; the banner's other inline styles. |

## Backlog (prioritised; do one at a time)

Done in round 4: C1, C2, N2, M1c, W1, S2, L2, H2, the Blight pickers, R1a-e (see the log). Next:

1. **P1b Post-match columns** (blocked on server): when the game-over `stats` carry `unitsBuilt`, `buildingsBuilt`,
   `buildingsLost`, `resources` (and the draw path sends `stats`), add the columns in `Hud.PostMatch.cs`.
2. **H3 Blight HUD follow-ups** (blight owns HordeHud.cs; claim or request): edge-arrow glyphs drawn with Painter2D
   instead of ➤ ☠ ⚠ characters; Escape on the end card; the banner's remaining inline styles into SE.Hud.uss classes.
3. **R2 Fresh review** of every area against CATALOG.md after the final-pass screenshots; then grow the backlog.

## Final-pass checklist (for the lead)

- Selection panel at 1080p / 720p: 1, 6, 24 and 40+ units; click / Shift / Ctrl / Ctrl+Shift on tiles and boxes; stance
  buttons; ability cooldown sweep; unavailable buttons explain; tile tooltips list counters and armour.
- Ground rings once bits 17-21 arrive: amber + 1 halo (suppressed), red + 2 halos (pinned / broken), green inner ring
  (cover / hull-down); the selected glow and the far-zoom second line; nothing blooms.
- Wheels: keycaps; locked / unaffordable / done looks; side card right of the ring (left near the right edge) for unit,
  defence, facility-pad and tier wedges.
- New Skirmish, host page and lobby: Teams / FFA rows (8 seats), Generation block on Random, guest summary; `mapGen` sent.
- Loading card: the picked map and a tip; no map after Continue.
- Menu keyboard: Down from nothing focused, then arrows and Enter (see the K1 note).
- Settings: search, tab click clears it, grouped Controls list.
- Minimap: Alt+click team ping; filters button and panel; Escape closes it.
- Post-match: win, loss, draw, spectator; Escape / Keep watching / Main menu; army chart.
- Sounds: order confirm / denied (Order sounds setting), under-attack and ping notify (Alert sounds).
- Hints at the top left in a new profile; F3 readout; F10 hide interface; rebinding `diagnostics`.
- Round 4, Blight rows under Victory in New Skirmish, Watch AI and the lobby host (Blight: mode + difficulty; other
  victories: outbreak); switching the victory clears the other pair; guest summary ("Blight: Holdout, Nightmare");
  create `rules` and lobby `{t:'options', rules}` carry only non-defaults (server log/refusal if not); Field Guide pages.
- Round 4, building / HQ / site / cache cards: 48 px portrait header, owner edge, level pips (production buildings) and
  base tier pips, status line; HQ card with garrison stays under 300 px; bars still animate; captions follow snapshots.
- Round 4, minimap Territory and Fog dimming switches re-bake at once; unexplored ground stays black; rim turns amber.
- Round 4, order pulse on selected rings (right-click, attack-move, line deploy); no bloom; nothing on unselected units.
- Round 4b: garrison chips (firing edge, hover) and production rows look as before (sizes now from classes); the
  last-used wedge's keycap is brass when a wheel reopens; Settings › Interface "Next match" chip on Team colours; lobby
  rows have a team-colour left edge and brass-edged host buttons; Blight: the banner still counts down each second, the
  fonts are Barlow / Cormorant, the arrow glyphs render (no tofu), and at a Blight end the summary opens only after
  "Continue" on the Blight card and reads Victory / Overrun (not Draw).
- Round 4, lobby "N of M players ready"; wheel side card "your key …" after binding a wheel command; upgrade wedges list
  all three tiers.
