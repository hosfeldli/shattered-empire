# titlescreen: a title screen worth opening the game for, sides you can read, and the Mire's own screen

Lane `fb/titlescreen`, worktree `D:/Projects/se_scratch/fb/titlescreen`, from `feature/unity-client` 905ca854.
The trailer (GameBootstrap.Showcase.cs) is untouched.

User asks:
1. "revamp the title screen to be cooler and more useable of the game, not the trailer"
2. Added later:
   - "too hard to tell who will be on what team, especially when switching to the Mire game mode"
   - "when Mire mode is selected, the setup UI switches to a different, spooky view"
   - "the main menu background must be more interesting: a living scene with motion and atmosphere"

## Screenshots (1920x1080, `-review` captures: the menu page composited with the HUD)

Before: `D:/Projects/se_scratch/fb/titlescreen_shots/before/` (the base build) and `.../before2/`. before2 is the base code
plus only the extra review captures: mixed teams, the Blight, and a Blight lobby.
After: `D:/Projects/se_scratch/fb/titlescreen_shots/a5/` (final). Earlier iterations are in a1 to a4.

| What | Before | After |
|---|---|---|
| Title screen | before/menu_root_hud.png | a5/menu_root_hud.png |
| Title, keyboard / controller focus | (none) | a5/menu_root_focus_hud.png |
| Title, short window / UI scale 1.6 | (none) | a5/menu_root_compact_hud.png |
| Backdrop alone | before/menu.png | a5/menu.png |
| New Skirmish, 3 v 2 (mixed teams, one empty seat) | before2/menu_skirmish_teams_hud.png | a5/menu_skirmish_teams_hud.png |
| Mire mode setup, squad of three | before2/menu_skirmish_blight_hud.png (Victory: Blight, "Rival · Team 2" rows) | a5/menu_blight_teams_hud.png |
| Mire mode, Versus (two teams against one Mire) | (same page) | a5/menu_blight_versus_hud.png |
| Blight setup, default | (no own page) | a5/menu_blight_hud.png |
| Lobby, 2v2 | before2/menu_lobby_hud.png | a5/menu_lobby_hud.png |
| Blight lobby (host, AI, guest, open seat) | before2/menu_lobby_blight_hud.png | a5/menu_lobby_blight_hud.png |
| Watch AI Match | before/menu_training_hud.png (it was under Training) | a5/menu_watch_hud.png |

## What changed

### Title screen (MainMenu.Title.cs, SE.Menu.uss "Title screen")
- **No boxed panel.** A logo lockup stands on gradient scrims over the live backdrop:
  - a Painter2D shattered brass shield;
  - SHATTERED over a ruled, tracked EMPIRES;
  - a tagline under it.
  - Embers drift up on the right. "Reduce UI motion" turns them off.
- **Every way to play is one click.** Quick Skirmish, Blight and Watch AI Match start at once with the last setup. The
  setup is shown under each name, e.g. "1v1 vs Adaptive AI · Random pangaea · Domination". Each has a **Set up** button
  that opens its full page with Start focused.
  - New Skirmish, Blight and Watch each remember their own setup in PlayerPrefs: rules, look, generation and incomes.
- **Continue** shows only while a match is still running on the server. It says what the match was and when it started.
  A finished match clears it.
- **Multiplayer** has a **Host** button that opens a lobby at once. A **friend's code** field joins straight from the
  title screen.
- Map builder, Training, Settings and Quit sit in one row. Quit asks inline.
- **Keyboard and controller:**
  - The first Up/Down, D-pad, stick or A press focuses the primary action. Focus and hover slide the item and light a
    brass edge.
  - B goes back.
- **Compact layout** below 860 px logical height (UI scale 1.6 at 1080p, small windows): captions and the tagline are
  dropped and the logo is smaller. 1440p is the same layout scaled up.
- Music: the first title screen of a session opens on the menu theme. The intro track joins the menu playlist.

### The backdrop: a living scene (GameBootstrap.MenuDistrict.cs)
- **The compound:** level-2 concrete city walls, a gate on the road and a breach in rubble.
  - Damaged and burning buildings.
  - Wrecks, some still burning; craters and scorched ground; two smoke columns.
- **Motion:**
  - Tanks and squads patrol inside the wall, and a squad holds the breach.
  - Two helicopters orbit wide.
  - Shells land on the far plain now and then. "Reduce motion" turns them off.
  - The camera drifts around slowly and breathes in and out.
- **Atmosphere:**
  - A lower, redder dusk sun through haze.
  - The sun creeps along the horizon so the long shadows turn, and the cloud thickens and thins.
  - The menu's patrols draw no team rings.

### Sides you can read (MainMenu.Teams.cs)
- **Setup pages:** every seat sits inside a card for its side.
  - The card has the team's colour down its edge, its name ("Team 2 · Red") and a "your team" tag. Cards are separated
    by "vs".
  - Each card has **+ Add AI**. Each AI row has **Move ›** (to the other team) and ✕.
  - The format follows the cards. A third AI on one side makes it 3v3 with an "Empty seat (uneven sides)" on the other.
  - Free for all is one card with each player's colour. Add and remove change the player count (up to 8).
- **The Blight's co-op modes** (everything but Versus): the server puts every seat on one side (actionGame.js), and the
  page now shows exactly that.
  - **"Your squad · allied against the Mire"** faces a **"The Mire"** card showing the mode and difficulty.
  - A **Squad size** picker (Solo, 2, 3, 4) replaces Teams / Free for all. **Add an AI ally** and ✕ change the squad.
  - The map preview shows only the squad's starts. The server drops the seats past the squad.
- **Blight Versus** keeps the team cards; each says it holds its walls against the Mire.
- **Lobby:** a card per team with names, "your team" and **Join team**. The host still has **Team ›** for a player.
  - A Blight co-op lobby shows one squad card, and the team moves are hidden because they mean nothing there.
- Switching mode, format or team redraws the cards at once.

### The Mire's own screen (MainMenu.Mire.cs, SE.Menu.uss "The Mire")
- **Blight is its own page from the title screen.** Picking Victory: Blight in New Skirmish switches to it, carrying the
  map, sides and rules.
- **While the Blight setup, a Blight lobby or Watch AI against the Blight is open:**
  - The world sinks into a green-black murk.
  - Tar creeps in from the edges. Tendrils reach in and pull back, a tar mass swells along the bottom, ember eyes open
    and close, and spores drift up. All of it is Painter2D.
  - The panel turns tar-dark with ember accents: sections, selected segments, the map choice and Start.
  - The page opens on a **THE MIRE** title that flickers now and then, a line of what it is, and a threat line that
    follows the mode and difficulty ("SURVIVAL · VETERAN · IT LEARNS YOUR WALLS").
  - The Mire's options come first, then "Who holds the walls".
- **Sound:** the swarm is heard far off (blight_swarm_far and near). It fades in and out with the view and follows the
  master and ambience volumes.
- "Reduce UI motion" keeps the look but stills the tar and the flicker.

### Fixes on the way
- The Blight mode row's fifth option (Endless) was cut off at the column edge (before2/menu_skirmish_blight_hud.png). Its
  segments are now 76 px wide.
- The Blight page's map builder says "Use in Blight".

## Files
- New:
  - `Runtime/UI/MainMenu.Title.cs`
  - `Runtime/UI/MainMenu.Teams.cs`
  - `Runtime/UI/MainMenu.Mire.cs`
- Changed:
  - `Runtime/UI/MainMenu.cs`, `MainMenu.Blight.cs`, `MainMenu.Builder.cs`
  - `Runtime/Resources/UI/SE.Menu.uss`
  - `Runtime/UI/Icons.cs` (a "blight" icon)
  - `Runtime/UI/Hud.cs` (one line: the controller tick)
  - `Runtime/App/GameBootstrap.MenuDistrict.cs`
  - `Runtime/App/GameBootstrap.cs`: three small hooks: the backdrop tick, se.match cleared when a match ends, the
    Continue label.
  - `GameBootstrap.Review.cs` (new capture pages)
  - `Runtime/Audio/AudioDirector.cs`, `RecordedAudio.cs`

## Known limits
- The Cormorant title font does not load in this Unity build. Every Cormorant title, the old menu's included, renders
  in the default sans. The logo is set for that.
- In the lobby you can only move yourself to another team ("Join team") or have the host move a player ("Team ›"). The
  server has no message to move an AI between teams, so the host closes a seat and opens one on the other side instead.

## Release notes
- New title screen: a live, walled front-line compound at dusk with patrols, helicopters, smoke and distant shelling behind a new logo, with embers rising.
- Every way to play is one click from the title screen: Quick Skirmish, Blight and Watch AI Match start with your last setup, and Set up changes it.
- Continue appears only while your last match is still running, and says what it was. Join a friend's match by typing their code on the title screen.
- The title screen works with keyboard and controller (D-pad or stick to move, A to choose, B to go back) and has a compact layout for small windows and large UI scales.
- Setup and lobby show each side as its own card, with its colour, name and your team marked. Add AI, Move › and ✕ build any sides, and the format follows.
- Blight co-op now shows what it is: your squad, allied against the Mire. Squad size replaces teams, and the map preview shows only your squad's bases.
- The Blight has its own screen: tar creeps in from the edges, the panel turns ember-dark, the swarm is heard far off, and the Mire's mode and difficulty come first.
- Fixed: the fifth Blight mode (Endless) was cut off at the edge of the setup page.
