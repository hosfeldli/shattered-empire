# Lane noadmin: progress (2026-12-28b)

Branch `fb/noadmin` (from a13a7e70). Worktree `D:/Projects/se_scratch/fb/lateperf2`.

## Item 1: remove the server admin view (done)

The user (2026-12-28): "Remove the admin view, it's no longer needed."

**Removed**
- `server/admin.js` (the `Admin` class: name `Liam6642` + PIN `6642` defaults public in the repo, the match list,
  close / close-all, per-address and global rate limits) and `test/admin.test.js`.
- `server/index.js`: the import, `manager.admin = new Admin(...)` and `ws.addr` (the client address, used only for the
  admin rate limits).
- `server/matches.js`: the `'admin'` message case. An `{ t: 'admin' }` message now gets the generic
  `{ t: 'error', error: 'Unknown message' }`.
- The `{ t: 'closed', reason }` notice, which only the admin's "close match" sent: nothing sends it any more, and the
  web client's handler (and its `se.closedMsg` lobby message) is gone. The Unity client never handled it.
- The web dev client (`client/`, served only with `SERVE_CLIENT=1`): the "Server admin" pill, the PIN modal, its
  script and its CSS.
- `unity/.../App/LocalServerHost.cs`: the random `ADMIN_PIN` for hosted servers (a13a7e70), moot now.

**Kept / unrelated:** match listing for the lobby browser (`matches.js` `list`), closing seats (`closeSeat`,
`closed` seats in create), saves, `stopWorker`. Unrelated uses of the word left alone: "administer"/"administration" in
`server/sim/economy.js` (sprawl), `rulesets.js` (`administration: 'automatic'`) and the native-ruleset/UI tests about
it, the soldier's "Admin" pouch in `tools/blender/se_soldier.py`, BigQuery/IAM admin roles in docs and `infra/`.
`docs/archive` untouched. No current doc described the admin view.

**Files:** `server/admin.js` (deleted), `server/index.js`, `server/matches.js`, `test/admin.test.js` (deleted),
`client/index.html`, `client/main.js`, `client/style.css`, `unity/Assets/ShatteredEmpires/Runtime/App/LocalServerHost.cs`.

## Item 2: bundle Node in the release ZIP (done)

The user (2026-12-28): "Go ahead and bundle it."

**What changed**
- `tools/release.ps1`: bundling is the default. `-BundleNode` is replaced by `-NoBundleNode` (leave it out). The stage
  step calls the new `tools/bundle-node.ps1`; `-DryRun` prints the step.
- `tools/bundle-node.ps1` (new): copies the official **Node v22.24.0** win-x64 `node.exe` + its `LICENSE` into
  `ServerHost\node`. Node 22 is the LTS line the Cloud Run image runs (`node:22-slim`). The nodejs.org ZIP is
  downloaded once into `D:\Tools\node-runtime` (or `$env:SE_NODE_CACHE`). It is checked against the SHA-256 pinned in
  the script (from nodejs.org's SHASUMS256.txt), on download and on every later use. Offline, it falls back to this
  PC's `node.exe` (v26) with a WARNING line. `-NoFallback` makes that an error.
- `docs/RELEASING.md`: the new switch and package step. `BuildScript.cs`: a comment.
- The cache is filled: `D:\Tools\node-runtime\node-v22.24.0-win-x64.zip` (35.7 MB, checksum verified) and the
  extracted `node.exe` / `LICENSE`.

**Size cost:** `node.exe` is 87.4 MB unpacked. In the release ZIP (same .NET `Optimal` deflate as release.ps1)
node.exe + LICENSE add **33.4 MB**. The in-app updater downloads the whole ZIP, so every update is 33 MB bigger.

**Merge notes:** `release.ps1`'s `-BundleNode` switch is gone; anyone passing it gets a parameter error (use nothing,
or `-NoBundleNode`). A ZIP already made for the same sha before this change is reused without Node (`-Force` re-zips).

## Verification

- **Tests:** full run `node --test --test-concurrency=2 test/*.test.js`: 1060 tests, 1059 pass, 0 fail, 1 skipped
  (admin.test.js's 2 tests are gone). `npm run test:load` passes (average tick 10.1-10.5 ms).
- **Server on Node 22:** this branch's server started with the bundled `node.exe` v22.24.0; /api/health answered and
  `{ t: 'admin' }` got `Unknown message`.
- **Hosted server from Settings with the bundled runtime:** bundle-node.ps1 put Node 22 into
  `D:/Projects/se_scratch/fb/player_aabal/ServerHost/node` (this branch's `server/` copied in too). A `-review` run of
  that player (on DISPLAY2) hit `settings_server_on`: the log says `[host] server started on port 8137 (bundled Node)`,
  the running process was `player_aabal\\ServerHost\\node\\node.exe`, /api/health answered on 8137, an admin login got
  `Unknown message`, and on quit `[host] stopped` with no node.exe left. player_aabal's ServerHost was then put back as
  it was. Screenshot: `D:/Projects/se_scratch/shots/noadmin/menu_settings_server_on_hud.png` (Status: Running).
- **Not run:** no Unity build (the C# change is three deleted lines in LocalServerHost.cs and a comment in
  BuildScript.cs), no release.ps1 run (its -DryRun skips the stage step; the script parses with 0 errors).

## Check in Play Mode
1. A release ZIP holds `ServerHost/node/node.exe` (v22.24.0) and `LICENSE`.
2. Settings › Server › switch on, on a PC without Node.js installed: Running on port 8137.

## Release notes

### Interface
- Hosting your own server (Settings › Server) no longer needs Node.js installed: the game now ships its own Node 22
  runtime for it.

### Fixes
- Removed the old server admin sign-in. It's no longer needed, and its default PIN was public.
