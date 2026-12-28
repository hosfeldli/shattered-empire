# Lane crashreport (2026-12-28b): automatic crash reporting

Why: a player crashed 3 times in one PvP match on 0.18.0 (5–13 min into each session, RTX 5070 Ti, Ryzen 7 9800X3D,
Ultra, D3D11). `client_errors` had nothing: native crashes kill the process before any row is sent, and we had no way
to see why without asking the player for files.

## Item: automatic crash reports: done (see Verification)

### Client (`unity/Assets/ShatteredEmpires/Runtime/App/CrashReporter.cs`, new)
- **Session marker.** `persistentDataPath/Diagnostics/session-<id>.json` (start time, pid, version, build, build date,
  Unity version, GPU/driver/API/VRAM, CPU, RAM, OS) written at start-up; deleted on `Application.quitting` (clean exit).
  One file per session, so a second running instance is never taken for a crash (pid + start time check).
- **Rolling live file.** `live-<id>.json`, rewritten every 10 s and within 1 s of an error, serialised on the main
  thread and written on a worker (tmp + replace): in a match or not, match id and mode, spectator, seconds into the
  match, quality / resolution / fullscreen / vsync / target FPS / battle detail, the last 12 ten-second samples (FPS,
  longest frame, working set, Unity allocated / reserved, managed heap, graphics driver memory), the last 12 errors /
  exceptions / asserts from `logMessageReceivedThreaded` (scrubbed), and out-of-memory signs (allocation failures in
  the log, Unity's low-memory event, working set over 90 % of RAM).
- **Next launch.** 4 s after start-up, on a worker thread (`Task.Run`, 60 s cap): every new
  `%TEMP%\<company>\<product>\Crashes\Crash_*` folder (also `%LOCALAPPDATA%\Temp\...`) becomes a `native_crash`
  report, paired with the session it ended; every marker left with no crash folder becomes an `unclean_exit` (killed,
  hung, power loss). **Unity 6000.3 writes no `error.log`** (verified: a crash folder holds only `Player.log` and
  `crash.dmp`), so: the stack trace and module list (name, base, size) are parsed from the end of the folder's
  `Player.log` (the handler's own RaiseException frame skipped; unsymbolised frames become `UnityPlayer+0xdb819`,
  module-relative, so they are stable across runs of a build and can be symbolised later); the exception code comes
  from the **exception record of `crash.dmp`**, read locally (header, stream directory and the 40-byte
  MINIDUMP_EXCEPTION_STREAM only; the dump is never sent or copied). `error.log` parsing is kept for other players.
  `fault_module`/`fault_offset` = the first frame below the crash handler. `stack_hash` = FNV-1a of code | module
  | top 8 frames. The log tail (last 300 lines, 300 chars each, max 32 000 chars) comes from the crash folder's
  `Player.log` (cut at "Crash!!!": the module list is dropped), else `Player-prev.log` when its time fits the
  session, else the session's own kept tail (`tail-<id>.txt`: the start of its Player.log up to start-up, then every
  log line from `logMessageReceivedThreaded`, written with the live file). Verified that Unity does **not** keep a
  Player-prev.log after an unclean exit, so the kept tail is what unclean-exit reports carry. The GPU driver version is
  read from the session's Player.log ("Driver: ...") into `gpu_driver`.
- **Sending.** `POST <server>/api/telemetry` (https/http from the configured ws/wss server), 10 s timeout, a
  coroutine (never blocks a frame), at most 3 reports a launch, capped at 64 KB (the log tail gives way first). Any
  2xx or a definitive 4xx is final; 408/429/5xx/network failures retry on later launches, 3 attempts.
  `Diagnostics/crash-sent.json` records every report id and crash folder sent (last 200), so nothing goes twice;
  `Diagnostics/last-crash-report.json` keeps the last report built.
- **Privacy.** `crash.dmp` is never opened. Scrubbed: `C:\Users\<name>` → `C:\Users\<user>` (and `/home`, `/Users`),
  the Windows user name anywhere, the machine name, the player's in-game name (`se.name`, unless "Commander"), emails,
  IPv4 (except 127.0.0.1 / 0.0.0.0) and IPv6 addresses, Steam ids, the Steam persona name (`SocialPlatform.Current.PlayerName`)
  and friend names in the `[Steam]` log lines (signed in as, InviteUserToLobby, JoinRequested, LobbyChatUpdate, friend
  ... is in lobby). The server scrubs every string again. *Share
  diagnostics* off: nothing is sent; what was found is recorded as skipped. Off in the editor, in automated runs
  (`-perf`, `-perf-soak`, `-review`, `-fb-shots`, `-release-shots`, `-audio-probe`, `-mode stress`) and with
  `-no-crash-report`. The Settings note under *Share diagnostics* now mentions crash reports.
- **Dev only:** `-dev-force-crash SECONDS [-dev-crash-kind AccessViolation|FatalError|Abort|PureVirtualFunction|MonoAbort]`
  calls `UnityEngine.Diagnostics.Utils.ForceCrash`, honoured only in development builds or with `SE_DEV_TOOLS=1`.
- Hooks: `GameBootstrap.CrashReport.cs` (new partial), one line in `GameBootstrap.Start`, one line at the top of
  `GameBootstrap.TelemetryFrame`; `ClientTelemetry.WorkingSetMb` made internal.

### Server
- `server/telemetry/schema.js`: schema v4, table `client_crashes` (source `crash`, so ordinary client rows cannot write
  it), `server_instance_minute.client_crashes` / `client_crashes_refused`, saved view `v_client_crashes_by_stack`.
  Clustering of non-server tables is now `client_version, match_id` (unchanged for the existing client tables).
- `server/telemetry/index.js`: `Telemetry.crash()` (validation: install id, 32-hex report id, kind; 96 KB cap; repeats
  dropped by report id and BigQuery insertId `crash-<id>`; 3 per install with one more every 20 min; 30 a minute per
  instance; partitioned on the crash time when it is inside the last 30 days; `log_tail` capped at 40 000 chars);
  `client()` routes `{t:'telemetry', kind:'crash'}` from the WebSocket to it; the no-op telemetry answers `off`.
  `TELEMETRY_LOCAL_FILE` (only when `TELEMETRY_DATASET` is unset): rows are appended to a JSON-lines file, for local
  testing without BigQuery.
- `server/telemetry/http.js` (new) + one route in `server/index.js`: `POST /api/telemetry` (202 accepted / 202 final
  refusal / 429 / 413 / 400 / 405); CORS now allows POST.
- `test/crash-reports-2026-12-28.test.js` (new, 7 tests).
- `tools/crash-report.mjs` (new): recent crashes grouped by faulting module and stack hash (`--days`, `--version`,
  `--install`, `--show <report_id>`, `--file <local jsonl>`).
- `docs/TELEMETRY.md`: table row and a "Crash reports" section.

### For the lead: GCP steps (NOT done by this lane)
The table must exist before the deploy that ships this server, or crash rows are rejected (the rest of telemetry is
unaffected). From the main checkout after merging, with an account that has BigQuery admin on the project:

```
node tools/telemetry-setup.mjs --dry-run          # expect: creating table client_crashes (63 columns), updating server_instance_minute (+2 columns), view v_client_crashes_by_stack
node tools/telemetry-setup.mjs
```

Equivalent `bq` commands if you prefer (schema from `node -e "import('./server/telemetry/schema.js').then(m=>console.log(JSON.stringify(m.fieldsOf('client_crashes'))))" > client_crashes.json`):

```
bq mk --table --time_partitioning_field event_time --time_partitioning_type DAY --time_partitioning_expiration 15552000 \
  --clustering_fields client_version,match_id --description "Client crash reports (schema v4)" \
  stem-471602:se_telemetry.client_crashes ./client_crashes.json
```

(`telemetry-setup.mjs` also adds the two `server_instance_minute` columns and the view; with `bq` alone those would
need `bq update` with the merged schema.) Reading: `node tools/crash-report.mjs --days 7`.

### Merge notes
- Shared files touched minimally: `GameBootstrap.cs` (1 line in `Start`), `GameBootstrap.Telemetry.cs` (1 line),
  `ClientTelemetry.cs` (`private` → `internal`), `SettingsView.cs` (one note string), `server/index.js` (import, CORS
  methods, 1 route). No protocol or snapshot change.

### What to check in Play Mode / a player
- Launch, quit normally, relaunch: nothing is reported (`Player.log` has no `[crash] report` line).
- Kill the process (Task Manager), relaunch: `[crash] report <id> (unclean_exit, ...) -> 202` in `Player.log`, and
  `Diagnostics/last-crash-report.json` holds it.

## Release notes
### Fixes
- The game now sends an automatic crash report the next time it starts after a crash (system, settings, what was
  happening and the end of the game's log, with names removed; never memory dumps), so crashes can be fixed without
  asking you for files. Settings › Share diagnostics turns it off.

## Verification (2026-12-28)
- `node --test test/crash-reports-2026-12-28.test.js` + the three telemetry suites: 19/19 pass (one old assertion caught
  a column named `exception_name` as a personal column: renamed `exception_type`).
- Full `npm test`: 976 tests, 975 pass, 1 skipped, 0 fail.
- Unity player build (BuildWindows, Mono): 0 errors, 4 builds during verification; final at
  `D:/Projects/se_scratch/fb/player_crashreport/` (435 MB; delete when merged).
- End to end against a local server (`PORT=8199 TELEMETRY_LOCAL_FILE=.../crashreport_logs/rows.jsonl node server/index.js`),
  player with `-server ws://127.0.0.1:8199/ws -noUpdateCheck`:
  1. `-mode ai`, killed with `taskkill /F` after 70 s; relaunch → `[crash] report 42cbfbf0… (unclean_exit, 2408 bytes) -> 202`.
  2. `-mode ai -dev-force-crash 45` (SE_DEV_TOOLS=1) → Unity wrote `Crash_2026-12-28_124451371`; relaunch →
     `native_crash` 202, paired with its session (match id, 39.6 s in, last heartbeat 1.5 s before).
  3. After the fault-module fix, crash 2 → relaunch → `[crash] report 0952fe2e… (native_crash, 5348 bytes) -> 202`:
     0xc0000005 Access Violation, UnityPlayer.dll +0xdb819, frames down through CrashReporter:ForceCrash →
     GameBootstrap:Update, match 20c8d1 (ai), Ultra, driver 32.0.32031.5009, samples, the forced-crash error line.
  4. Clean close (WM_CLOSE) → the session's marker, live and tail files are deleted; no report on the next launch.
  5. Server rows: insertId `crash-<report_id>`, schema_version 4, 56 columns filled; no user name, machine name,
     Steam persona or Steam id anywhere in the rows (checked by search). `tools/crash-report.mjs --file rows.jsonl`
     groups the 4 reports into 3 groups.
  - The sent JSON is kept at `D:/Projects/se_scratch/fb/crashreport_logs/sent-native-crash.json`.
- Not tested live: Share diagnostics off (skipped path), a server that is down (retry path), il2cpp players.
- Cleanup: the test crash folders and `last-crash-report.json` were removed from this PC's real game folders; the
  test reports stay recorded in `Diagnostics/crash-sent.json`, so nothing from these tests can reach production.
- No visual change apart from the Settings › Interface note under Share diagnostics, so no screenshots.
