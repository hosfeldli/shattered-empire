# baseui: Black Tide, the base card, HQ clicks, resource taper

Lane `fb/baseui`, base ebba43f3, worktree `D:/Projects/se_scratch/fb/polishmove`. Brief: `BRIEF-1228b.md`.

## Items

### 1. The Blight/Mire mode is now "Black Tide" (done)
- Client: every player-facing mention goes through `UI/ModeNames.cs` (`Mode` "Black Tide", `Enemy` "The Black Tide",
  `EnemyLower` "the Black Tide", `ModeUpper` / `EnemyUpper`, new `Heart` "Heart of the Black Tide", `Hive`
  "Black Tide hive"). Files: MainMenu (title item, setup page, Victory choice, lobby, team cards, map list), Hud.Shell
  (army limit line), Hud.PostMatch, Hud.Report, HordeHud (outbreak caption, end card, kill tally), HordeState
  (creature names, Fast Tide text), MireMoves, GameBootstrap.Horde (announcements), GameBootstrap.BattleCam (recap
  title), MapPreview, FieldGuide (six topics, rewritten so they read naturally: "Black Tide: the tide", ...),
  ButtonHotkeys doc.
- Server: one module, `server/sim/modeNames.js` (`MODE_NAME`, `ENEMY_NAME`, `ENEMY_LOWER`, `HEART_NAME`, `HIVE_NAME`).
  Notifications (horde.js, mireWorm.js), mutation and move texts (mireMutations.js, mireMoves.js), the reward refusal
  (hordeRewards.js), AI chatter (actionAI.js), the flamethrower upgrade text (baseMenuDefs.js), map descriptions
  (mapCatalog.js), match-rule names and the lobby summary (matchRules.js), the match report's "the Black Tide"
  (matchReport.js), the horde civ's name `HORDE_NAME` and the creature names (hordeDefs.js).
- Strains are "Brute", "Spitter", "Bulwark", "Delver", "Swarm" (the "Mire " prefix is gone); the tide creature's
  tally name is "Tide". Internal ids, file names, shaders, protocol and rule keys are unchanged.
- `test/modeNames.test.js` scans every string literal under `server/` (comments and regex literals skipped) for a
  capitalised "Mire"/"Blight" word and fails on any; plus the names on the defs and the rules summary.
- Merge notes: tests that assert on rule-error text were updated (`horde-mode.test.js`, `mire-mutations.test.js`).
  Any lane adding a server string with "Mire"/"Blight" will fail the new test; use modeNames.js.

### 2. The base info card (done)
- `UI/Hud.BaseInfo.cs` (new): an own operational base now shows a 360 px card docked bottom-right instead of the old
  panel (header, income row, garrison panel, condition bar and the full command grid that repeated the wheel, up to
  560x440 px). Rows: condition / works bar, Production (training what, %, queued, or why it waits), Research (tier
  works or a building's upgrade), Defences (wall level and breaches, turrets, garrison), Threats (hostile units in the
  zone plus 3.5, or contested), Yield (base income with the taper), Processors and Generators (owned, share each, what
  the next adds).
- The glitchy pop-up, causes found and fixed:
  1. `Hud.Action.ActionCard` rebuilt the panel (clear, cross-fade, height ease) whenever the base's contested flag,
     capture flag or free-pad count changed, which a fight at the base does over and over. For an own base those are
     left out of the signature now; the card updates them in place.
  2. The wheel keeps out of the selection panel's bounds (`FillKeepOut`), read from `worldBound` every frame. While the
     panel faded, slid and eased its height in, the wheel was pushed to a new place each frame. The base card's
     keep-out is now its fixed docked rectangle, and the card's rows have fixed heights (no wrap, ellipsis).
  3. The panel's buttons took the pointer; the card and its rows now ignore picking.
- Kept: the radial wheel and its one-click upgrades as upgrade1 made them (no changes to Hud.BaseMenu or RadialMenu).
- Merge notes: `Hud.Action.cs` (ActionCard signature, card width/picking reset, SiteCard's own-base branch now calls
  `BaseInfoCard`), `Hud.Base.cs` (FillKeepOut, one line). The old own-base panel code in SiteCard was removed; the
  command grid is still used for buildings.

### 3. Clicking round the HQ (done)
- `Session/Commander.Action.cs` `SelectActionObjective`: a site with a headquarters is never selected through its
  zone, its marker or its tile; only the building's footprint pick (`SelectActionRing`, `PickBuilding`, radius .54)
  opens the base. Ruins and outposts keep zone selection (captures need it).
- `Session/Commander.Rings.cs` `SelectActionRing`: a click on a locked pad (not free, nothing built) is open ground now;
  free pads still open their facility ring, built pads select their building, defence slots open the perimeter wheel.
- Box select is untouched (it never used the site test). Other entry points to the base wheel (HQ click, selection
  from the HUD, `SelectObjective` callers) are unchanged.
- `Commander.DevLeftClick` (capture runs only) runs a click's selection steps at a screen point; the `baseui` fb-shots
  group logs a ring of clicks round the HQ.

### 4. Diminishing returns on resource buildings (done)
- `server/sim/economyTaper.js` (new): per player and kind, the i-th Materials Processor or Energy Generator yields
  0.85^i of a full one (100, 85, 72, 61, 52, 44 %, floor 40 %). **Per player**, not per base: the user said "as you
  build more", and per base would only move the spam to the next base. Generators and processors taper separately.
  Levels still add +40 % each; the taper applies to the kind's summed output, so all of a player's processors run at
  the same average share (none is "the bad one" to demolish). Headquarters income, outposts and towns do not taper.
- `actionBases.productionStep` sums a kind's output per player into reused arrays (no per-step allocation) and adds it
  after the building loop. The constants are on the definitions (`ACTION_BUILDINGS.depot.taper`), so the client has
  them.
- Client (`UI/Hud.Taper.cs`, new): the facility wedge's detail starts with "Your 3rd: +123 Materials/min (72 % yield)";
  the base wheel's income line and the base card include levels and the taper; the Materials / Power popover's
  Processors / Generators rows say "each at 86 %".
- AI: `actionAIEconomy.worthBuilding` stops a kind once the next would yield under half (`TAPER_FLOOR` .5, the fifth);
  used by the build lists in `actionAI.js` and the proxy's in `actionAIProxy.js`; the ring site goes to the next
  building on the list.
- `test/economy-taper-2026-12-28.test.js`: the curve, the rate after each processor, levels, per player and per kind,
  construction does not count, the AI's stopping point, the defs.

## Verification
- Targeted: economy-taper, modeNames, action-bases-2026-11, horde-mode, mire-mutations: 47/47 pass.
- Full run (`node --test --test-concurrency=2`): 1050 tests, 1049 pass, 0 fail, 1 skipped (the macOS swap script);
  `npm run test:load`: 1/1 pass.
- Unity BuildWindows (Mono): Succeeded, 0 errors, 443 MB, 145 s.
- Headless AI, 4 players, crossroads + highland_fork, seeds 1 and 2, 60 min cap (`tools/pacing-probe.mjs`):

  | | before (ebba43f3) | after |
  |---|---|---|
  | median length | 48.5 min | 53.6 min |
  | decided | 3/4 | 3/4 |
  | Materials income /min at 20 / 30 / 40 min | 1978 / 2679 / 4070 | 1504 / 1925 / 2628 |
  | Energy income /min at 20 / 30 / 40 min | 525 / 845 / 1237 | 481 / 602 / 888 |
  | army value at 30 min | 6495 | 5485 |
  | spent on units / facilities / works | 46 / 10.5 / 9.2 % | 50.8 / 14.8 / 5.3 % |
  | stock left (surviving seats, median) | 3263 M | 557 M |

  From minute 15 on, the AI's income is about a quarter lower. It no longer banks a 3k stock, it spends a larger
  share on units and facilities, and matches run five minutes longer (decided just as often). Tier II at 2.7 min both.
- Clicks round the HQ (fb-shots `baseui`, radius in tiles from the HQ centre, four bearings): r 0 to .45 = the base
  (the HQ footprint), r .8 to 1.2 = the base only on the footprint's corners, ground otherwise; r 1.6 / 2.2 = the depot
  or barracks there; open ground = nothing; the HQ centre = the base.
- Screenshots (1920x1080, vertical monitor): `D:/Projects/se_scratch/fb/baseui_runs/shots_after/` and
  `shots_before/` (menu pages, the Black Tide reward HUD), `shots_after/baseui/` (card with the wheel, clicks, the
  taper wedge); the base panel before: `D:/Projects/se_scratch/fb/qamove_ui_before/21_base_wheel.png`.
- Iterated after the first shots: the ruin perk line ran past the narrow card's edge (now wraps; keep-out 280 px
  tall), the Processors row ellipsised ("2 at 93 % each · next 72 %" now), and the taper wedge shot found no free pad
  with two depots on a tier I base (it builds one now).

## What to check in Play Mode
- Click your HQ: the wheel and the small card open. Click the open ground, the plaza, a locked pad, the marker: nothing
  opens (the selection clears). Click a free pad: its facility ring. Box select across the base: units only.
- With the wheel open, the card sits bottom-right and never moves the wheel while it appears; fight at the base and
  watch the card: rows change, the card does not flash.
- Build a second and third processor: the wedge says what the next one adds; the Materials popover shows the share.
- Title, setup page, lobby, HUD wave panel, end card, Field Guide: "Black Tide".

## Release notes
### Gameplay
- Each further Materials Processor or Energy Generator you own yields less: 100 %, 85 %, 72 %, 61 % and so on, never under 40 %. Levels still add +40 %. The build wheel shows what the next one adds.
### Mire
- The wave mode is now called Black Tide, and its enemy the Black Tide, everywhere: menus, lobby, HUD, notifications, the Field Guide and the match report. Its strains are simply Brutes, Spitters, Bulwarks, Delvers and Swarms.
### AI
- AI commanders stop building processors and generators once another would yield under half, and use the ring site for something else.
### Interface
- Selecting your base shows a small card in the bottom-right corner (tier, production, research, walls and turrets, threats, yield) instead of the large panel that covered a third of the screen. It no longer flickers or pushes the wheel around, and clicks pass through it.
- The Materials and Power breakdowns show the share your processors and generators run at.
### Fixes
- Clicking the ground around your headquarters no longer opens the base menu: only the building itself does. Locked pads are no longer buttons.
