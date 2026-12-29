# Lane aabal: progress (2026-12-28b)

Branch `fb/aabal` (from 0e3471be). Worktree `D:/Projects/se_scratch/fb/lateperf2`.

## Item 1: anti-air vs bombers (done; the reach is in, set to 0, decision for the user)

The user (2026-12-28): "Should anti-air counter bombers harder, for example with more range against them? Yes, AA should
still win 50%". The request rested on aircombat's counter matrix: "bomber vs AA 67%" (6 seeds, budget 1500).

**That 67% does not reproduce.**
- `tools/counter-matrix.mjs 6 --units=air_defense,bomber` gives 50 / 50, both at this base and at the fb/aircombat tip
  (d3767fa3).
- With 24 seeds, AA wins 67% at both. The seed-by-seed results are identical at the two commits.
- The 67% for the bomber in aircombat.md probably came from an earlier state of that lane.

**A bench bug.** The tool's workers never received `--budget` or `--seconds`. They are forked with no arguments, so every
run used 1500 and 180 whatever was asked. Fixed: the workers get the same arguments.

**Numbers.** 60 seeds each. Cells are AA's win % against bombers, with AA's mean value kept in brackets. 'n' is the
number of units on each side.

| budget | n (AA v bombers) | value AA / bombers | BOMBER_REACH 0 (shipped) | BOMBER_REACH 1.6 |
|---|---|---|---|---|
| 1000 | 3 v 1 | 1110 / 970 | 100 (55) | - |
| 1500 (the default) | 4 v 2 | 1480 / 1940 | 75 (13) | 83 (20) |
| 2000 | 5 v 2 | 1850 / 1940 | 97 (24) | - |
| 3000 | 8 v 3 | 2960 / 2910 | 52 (9) | 63 (10) |
| 4000 | 11 v 4 | 4070 / 3880 | 46 (9) | 55 (11) |
| 6000 | 16 v 6 | 5920 / 5820 | 71 (11) | 72 (14) |

At near-equal value (3000, 4000, 6000; 180 duels) mobile AA already wins 56% on average. At the default budget it wins
75%, even though the bombers there are worth 31% more. The duel also refuels and rearms the aircraft every second, which
flatters them: in a real match a bomber flies home to rearm.

**What changed**
- **The extra reach.** Every AA missile launcher can reach further against a bomber:
  - which launchers: the mobile air defense and the perimeter AA turret (`flak`), the AA Battery and headquarters AA
    (`airburst`);
  - how: `WEAPONS.flak/airburst.bomberReach`, read by `actionCombat.attackRange` and by `acquire`'s query radius;
  - only bombers: helicopters, jets, the Warthog and drones are always engaged at the normal range.
- **It is set to 0** (`weapons.js BOMBER_REACH`). Every number above 0 moves AA further from 50%. At 0 the sim is
  unchanged: the 24-seed outcomes are identical to the fb/aircombat tip. AA against helicopters, jets and the ground is
  untouched.
- **Turning it on** is one constant. 1.6 gives the right-hand column above.
- **No client change.** Range rings and tooltips do not show it while it is 0.

**Files:** `server/sim/weapons.js`, `server/sim/actionCombat.js`, `tools/counter-matrix.mjs`, new `test/aabal-2026-12-28.test.js`.

**Tests:** aabal, aircombat, flares, action-air: 21/21 pass.

## Item 2: host your own server from Settings (done; bundling Node needs a decision)

The user's queued request: "have the ability to host your own server in settings".

**What was there**
- The client connects to one WebSocket URL: `GameBootstrap.serverUrl`, saved as `se.server`, by default
  `wss://game.liamhosfeld.com/ws`.
- Players could already type a custom server in Multiplayer › Advanced › Server. Lobbies, join-by-code and the lobby
  browser all use it.
- Release builds refused loopback addresses (`LaunchOptions.ResolveServer`: old dev builds had saved localhost).
- The release ZIP (`tools/release.ps1`) holds only the Unity player: no server and no Node.
- The server is `node server/index.js`: PORT, SNAPSHOT_DIR, one dependency (`ws`), no child processes (worker threads
  only). The Dockerfile ships `server/` + `node_modules` + `package.json` on node:22.

**What changed**
- **The server ships with the player.** `SE.EditorTools.BuildScript` copies `server/`, `node_modules/ws` (with its
  licence) and a `{"type":"module"}` package.json into `<game>/ServerHost/` after every build. That is 4.3 MB, about
  1.3 MB zipped. release.ps1 robocopies the build folder, so the ZIP and the in-app updater carry it.
- **Settings › Server tab** (new `UI/SettingsView.Server.cs`; one tab added in `SettingsView.cs`):
  - "Host a server on this PC" switch, off by default and never started on its own;
  - Port (default 8137, editable while off);
  - a live status line;
  - "Play on my server" / "Public server" buttons, which set the game's server address;
  - "Friends on your network": `ws://<LAN IP>:<port>/ws`, with a Copy button;
  - "Your public address" (optional, typed by the host) and "Copy friends' address";
  - a note: forward TCP <port> on your router to <LAN IP>, allow Node.js when Windows Firewall asks, the game opens no
    ports itself, find your public IP by searching "what is my IP";
  - a "how friends join" note;
  - "Server log": the last 12 lines of the server's output.
- **`App/LocalServerHost.cs` (new).**
  - **Start.** It starts `node <game>/ServerHost/server/index.js` (the repository's `server/` in the editor) as a hidden
    child process. The environment it gets:
    - PORT;
    - SNAPSHOT_DIR = `<persistentDataPath>/HostedServer/snapshots`;
    - APP_VERSION;
    - SE_PARENT_PID.

    It strips the GCS and telemetry variables, so a hosted server never talks to Google Cloud.
  - **Node.** It uses a bundled `ServerHost/node/node.exe` if one is there, else `node.exe` on PATH, else
    `Program Files\nodejs`. If none is found, the tab says to install Node.js 20+.
  - **Ready and errors.** It detects "listening on :", and translates EADDRINUSE / EACCES into a short message.
- **Stopping.**
  - The switch stops it (Process.Kill).
  - Quitting the game stops it (`Application.quitting`).
  - If the game dies without quitting, `server/index.js` sees that SE_PARENT_PID is gone and saves and exits within
    about 2 s (tested: exited 1.9 s after its parent).
- **Joining.**
  - `LaunchOptions.ResolveServer` accepts this PC's own hosted server over loopback in any build. Other loopback
    addresses still fall back to the public server.
  - Multiplayer › Advanced shows a "My server" button while it runs.
  - Steam invites made while you play on your loopback hosted server carry the friends' address (your public address if
    typed, else your LAN address) instead of 127.0.0.1 (`GameBootstrap`: `Server = LocalServerHost.AdvertisedUrl(serverUrl)`).
- **Captures.** Review captures gained pages `settings_server` and `settings_server_on` (the latter starts the hosted
  server).
- **`tools/release.ps1 -BundleNode`.** An off-by-default switch that copies this PC's node.exe (and its LICENSE) into
  `ServerHost\node\`. **Not used until the user decides** (below).

**Decision for the user: bundle a Node runtime?**
- **Without it:** hosting works for players who have Node.js 20+ installed. Everyone else is told to install it.
- **With it** (`release.ps1 -BundleNode`): about +100 MB unpacked and +37 MB in the ZIP. The ZIP is about 217 MB today,
  so that is about +17%. That is measured with this PC's Node 26 node.exe; a Node 22 LTS node.exe is somewhat smaller.
  It needs no install. It adds Node's licence (MIT-style) to the ZIP.

**Merge notes**
- Small edits to shared files:
  - `GameBootstrap.cs`: one expression in the Steam lobby request;
  - `GameBootstrap.Review.cs`: two page names and one wait;
  - `MainMenu.cs`: the "My server" button and two review pages;
  - `SettingsView.cs`: partial, the tab name, the switch case, Restore defaults.
- `server/index.js` gains only the SE_PARENT_PID watch (inert unless set).

**Verification**
- **The server from a ServerHost layout.** A scratch copy of server/ + ws + package.json was started with node, and
  /api/health answered. With SE_PARENT_PID set to a short-lived process, the server exited 1.9 s after it.
- **Player build:** `D:/Projects/se_scratch/fb/player_aabal/`, 0 errors. ServerHost/ is copied in by the build.
- **Review capture of the player build.** `settings_server_on` started the hosted server with the installed Node; the
  log shows "[host] server started on port 8137" and, on quit, "[host] stopped". No hosted node.exe was left
  running.
- **Screenshots** (1920x1080, `D:/Projects/se_scratch/shots/aabal/`):
  - `before/menu_settings_hud.png` (from baseui's earlier capture, no Server tab);
  - `after/menu_settings_server_hud.png` (off) and `after/menu_settings_server_on_hud.png` (running);
  - `after/menu_settings_hud.png`.
- **Tests.** The full run: 1050 tests, 1049 pass, 0 fail, 1 skipped. `npm run test:load` passes (average tick 9.8-10.2 ms).

**Check in Play Mode**
1. Settings › Server › switch on: the status goes from Starting… to Running on port 8137. Windows Firewall may ask about
   Node.js.
2. Press "Play on my server" and host a lobby. A second PC on the LAN enters the shown `ws://192.168.x.x:8137/ws` in
   Multiplayer › Advanced and joins by code.
3. Quit the game: no node.exe is left running.

## Release notes

### Interface
- Settings › Server: host your own server for you and your friends. Switch it on, press Play on my server, and give friends the address shown (they enter it in Multiplayer › Advanced). Off by default; quitting the game stops it.
- The Server tab shows the address friends join with, the port to forward on your router and a Copy button. The game opens no firewall or router ports itself. Hosting needs Node.js 20 or newer installed.
