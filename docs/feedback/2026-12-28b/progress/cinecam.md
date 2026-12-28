# fb/cinecam: the battle camera and the end-of-match recap (2026-12-28b)

Lane **cinecam**, branch `fb/cinecam` from a90aa526 (worktree `D:/Projects/se_scratch/fb/polishmove`).
Brief: `D:/Projects/se_scratch/fb/BRIEF-1228b.md`. Evidence: `D:/Projects/se_scratch/fb/cinecam_shots/`.

The user: "add an in-game cinematic cam to follows battles across the map automatically and also make an end of match
summary cinematic using AI and played moves".

## C1. Battle camera (live, players and spectators): done
- **Open it:** F9 (new action `battlecam`, Controls > Camera; bindings v9 pin it for existing players), the camera button
  in the top bar (players and spectators), or the observer popover's "Battle camera" row. **Leave it:** any key, any
  click, the wheel or a deliberate mouse move takes command back (Escape leaves the camera, not into the menu).
- **What it films** (`Runtime/Camera/BattleCam.cs`): an interest field of 4-hex cells fed by the frame's combat events
  (`GameBootstrap.BattleCam.cs NoteBattleEvents`): shots, impacts and deaths heat a cell (decaying over ~14 s), with
  flags for artillery, air, captures, base assaults, wall breaches, the Mire, strategic strikes and kills, and the axis
  of fire. The director scores cells by heat, flags and how long since the camera last showed them, holds a shot 6–15 s
  and moves on early only for something much bigger (a strategic strike, a base falling).
- **Shots:** a wide establishing shot of a new fight first, then a close one chosen from the fight: a low **tracking**
  shot across the line of fire, an **orbit** round a siege or base assault, a high telephoto **command** view of a
  broad front, a **strike** framing for artillery and air. Moves inside one fight glide; jumps across the map cut
  through a short black fade. Springs smooth everything; the camera lifts over terrain, the camera floor and buildings
  in the line of sight.
- **Captions:** small, bottom left ("Ashfall assaults Signal Point", "Artillery hammers Red Pact's lines near Iron
  Gate"), fade after 5.5 s; Settings > Camera > "Battle camera captions" turns them off. Letterbox bars are thin; the
  rest of the interface is hidden while it films (its logic keeps running).
- **Fair:** a player's camera sees only the events its fog of war lets through (the server's per-viewer filter), so it
  never shows anything you could not see.
- **Cost:** no per-unit objects; one fixed-size cell array, a scan of the hot cells twice a second, one survey of the
  units round the subject per shot. `-perf-off battlecam` turns it off whole.

## C2. End-of-match recap: done
- "Watch the match recap" on the result screen; spectators get it automatically 3.5 s after the end (Settings > Camera >
  "Play the match recap when spectating"). Any key or click ends it and returns to the result screen.
- **The timeline** (server, `matchReport.js`, bounded): the report already kept army curves, battles, captures and the
  AI's moves; it now also keeps every side's income curve, first contact, eliminations (who, where, conceded or not),
  heavy strikes (≥8 artillery/air impacts in one area within 20 s, read from the event stream; every strategic
  warhead), and the place (hex) of each battle, capture and AI move. Caps: 16 falls, 24 strikes.
- **The director** (`server/sim/matchRecap.js directRecap`, a deterministic in-game "AI" director, no external
  service): finds the turning point (the winner's last comeback from behind, else its steepest rise mid-match), scores
  every recorded moment and cuts the story into chapters: **The Opening**, **Escalation**, **The Turning Point**,
  **The Final Act**, each with a chapter card (its summary line and the army and economy graphs drawn up to that
  chapter's end). Beats get captions like "Minute 23: Ashfall storms Iron Gate" with the AI's intent under them
  ("The Iron Front's plan: fell back to defend Old Mill"), a shot type and a length; the whole recap is scaled to 45–90 s.
  The title card, chapters and the result card ("Ashfall wins · Military Domination · match length 30:00").
- **The real footage** (the user, mid-lane: "The end of match summary should have the actual combat and troop
  movements"; `server/sim/matchReplay.js`, `GameBootstrap.RecapFootage.cs`). Each beat replays what really happened
  there: the real units moving, firing and dying.
  - *Recording (server).* Every snapshot round (5 Hz) the match thread already writes every unit's quantised record
    into a table for the snapshot thread (`ActionGame.snapTable`). The recorder copies 14 of those fields per unit (id,
    owner, type, hex, health, flags, position, yaw, velocity, altitude, kit and men, air state, target) into a 10 s
    pre-roll ring whose buffers are reused, with the round's combat events (the same objects the clients were sent).
    Once a second it looks for fighting (combat events per 8-unit cell, kills weighted) and for the report's new base
    captures and eliminations. Each one opens a window round that place: filled from the pre-roll, then live, and
    cropped to the units within 11 map units, until the fighting stops (at most 32 s). Bounded: 18 windows and 80 MB of
    footage at most, the weakest closed window first. The pre-roll ring is about 23 MB at 8,000 units. No extra traffic
    during the match, and no work in the simulation beyond the copy.
  - *Choosing (server, match end).* `attachReplay` gives each recap beat the window that best matches its time and place
    (`rw`) and a playback start (`rt`), encodes only the windows used (positions as base64 Int32 frames, events as sent),
    and drops the rest. The worker hands them to the match manager with the game-over message. The manager serves them
    by index (`replay` command) to players and spectators, only once the match is over (the footage is not filtered by
    fog), and they go when the match is retired (10 minutes after the end).
  - *Playback (client).* The recap asks for the windows it needs when it starts. A beat with footage swaps a replay unit
    store in for the live one (`ClientSession.SetReplayUnits`; snapshots keep going to `LiveUnits`), feeds it the
    recorded frames in time as ordinary full unit sets (`UnitStore.Apply`), and puts the recorded combat events into the
    frame's event list. So the ordinary renderers and effects draw it exactly like the live game: interpolation,
    tracers, impacts, deaths and wrecks. The battle camera films it over the window's centre with the beat's shot type.
    The live units come back on every card and at the end.
  - *Why recorded snapshots and not a re-simulation from orders:* the simulation is deterministic only inside one
    server process (its AI, timing and saves). Re-running a 30-minute 8-player match up to each battle would cost minutes
    of server CPU at the end of every match. Copying what the clients were already shown costs one copy per round and
    plays back exactly.
  - *What is not replayed:* buildings, walls and terrain are shown as the match left them (the server reveals the whole
    map at the end, `actionGame.revealAtEnd`). A beat with no footage (a quiet moment, or a window that was evicted or
    has not arrived yet) is filmed over that final map.
- **The film** (`GameBootstrap.Recap.cs`): the battle camera films every beat with its shot type (it circles the turning
  point), with wider letterbox bars and the cinematic music and dynamics.

## Files
- Server: `server/sim/matchRecap.js`, `server/sim/matchReplay.js` (new); `server/sim/game.js` (the recorder's hook in
  `snapshots`), `server/worker.js` (the footage goes to the manager at the end), `server/matches.js` (`serveReplay`), `server/sim/matchReport.js` (timeline, recap on the wire, report v2),
  `server/sim/actionGame.js` (noteFall, the reveal at the end), `server/sim/devReportScenario.js` (the staged report has
  places, income, first contact, strikes and a fall for the recap capture).
- Client: `Runtime/Camera/BattleCam.cs`, `Runtime/App/GameBootstrap.BattleCam.cs`, `GameBootstrap.Recap.cs`,
  `GameBootstrap.RecapFootage.cs`, `GameBootstrap.CineShots.cs` (dev capture: `-cine-shots DIR -cine-kind live|recap`), `Runtime/UI/Hud.Cinematic.cs`
  (new); `GameBootstrap.cs` (hooks), `InputFacade.cs` (F9, `AnyKeyDown`, bindings v9), `GameSettings.cs`,
  `SettingsView.cs`, `Hud.PostMatch.cs`, `Hud.Report.cs` (chart drawn up to a time), `Hud.Shell.cs` (observer row),
  `Icons.cs` (camera icon), `PerfFlags.cs`, `Session/ClientSession.cs` (`Units` is the live store or the recap's
  replay store; `LiveUnits`), `Core/Protocol/ProtocolDecoder.cs` (`Event(JObject)` split out of the snapshot decoder), `Resources/UI/SE.Hud.uss` (the `se-cine-*` styles).
- Tests: `test/match-recap-2026-12-28.test.js`.

## Merge notes
- `InputFacade.cs`: BindingVersion 9 + `V9Actions`. If another lane also bumps it, take the higher number and pin both
  lists.
- `SE.Hud.uss`: appended block at the end (`fb/cinecam`).
- `GameBootstrap.cs` Present: `rts.Update` is skipped while the battle camera drives; `StepBattleCam` + `hud.CineFrame`
  after `BodyCamBegin`; `NoteBattleEvents` before `PresentEvents`; commander gets `BattleCamTakesPointer`.
- `actionGame.js`: an `endGame` override and `revealAtEnd` (also on the draw path); `noteFall` in `checkVictory`.
- `Hud.Shell.cs` ObserverPopover: a Camera section at the end.
- `ClientSession.Units` is now a property (live store or the recap's replay store); snapshots apply to `LiveUnits`.
  Code that must reach the live store while the recap plays should use `LiveUnits`.
- `ProtocolDecoder.cs`: the combat-event initialiser moved into `public static CombatEvent Event(JObject)` (fb/upgrade1
  added `Reactive` to it: kept). A lane that adds an event field adds it there.
- `server/sim/game.js snapshots`: one line calls `replayRound` before the share is dropped. `server/matches.js`:
  `case 'replay'` in the worker messages, a `replay` guard at the top of `cmd`/`obsCmd`, `serveReplay`.
- `GameBootstrap.FeedbackShots.cs` TakeFeedbackStage: `fbrecap` added to the list.

## Verification
- Targeted: `test/match-recap-2026-12-28.test.js` 7/7 (director, turning point, footage windows within the 80 MB budget, cropping, combat events in a filmed window); blight-director and horde-packs save/restore 25/25 after the strike-window fix.
- Full run (`node --test --test-concurrency=2`, low priority, under BUILD_LOCK): 1006 tests, 1005 pass, 0 fail, 1 skipped. `npm run test:load`: pass (tick p95 31-36 ms, p99 44-65 ms, under the 100 ms budget).
- Real server end to end (ws probe, fbrecap): the match ends at 86 s, the worker posts `replay {n:1, bytes:102910}`, and the `replay` command serves 104 battle frames (rifle_squad, tank, anti_armor).
- Unity build: Windows Mono, 0 errors.
- Recap capture (player, DISPLAY2, fbrecap): 359 frames in 40.5 s; "RECAP footage 0: from 0.1 s (106 frames)". The frames show the recorded tanks and infantry fighting, explosions and wrecks under the chapter captions. Video: `D:/Projects/se_scratch/fb/cinecam_shots/recap_footage.mp4` (4.0 MB).
- Battle camera capture (AI-vs-AI observer, 5 min at x4 then x1): follows "Artillery at Hollowgate", orbits "Meridian Reclamation takes Hollowgate" and "Verdant Accord takes Ironford". The capture is about 1 fps because the machine was loaded, so the video plays at 4x: `D:/Projects/se_scratch/fb/cinecam_shots/battlecam_live.mp4` (4.0 MB).
- Known gap: in the fbrecap stage only the first of three fights got a footage window matched to a beat; the other beats fall back to the final-state map.

## Release notes
### Interface
- Battle camera: press F9 (or the camera button) and the camera follows the fighting across the map by itself, with wide establishing shots, low tracking shots, orbits round sieges and small captions. Any key or click takes command back.
- Match recap: "Watch the match recap" on the result screen plays a 45–90 s film of the match's real fighting, replayed where and when it happened, in chapters (opening, escalation, turning point, final act) with captions, the AI's plans and army and economy graphs.
### Gameplay
- When a match ends the whole map is revealed to everyone, so the result screen and the recap show every front.
