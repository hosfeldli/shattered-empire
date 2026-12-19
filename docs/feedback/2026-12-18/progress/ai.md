# Lane: ai (Workstream H) — progress

Branch `fb/ai`. Items in order: R54, R9 + R20, R10, R55 (H4).

Note on scope: the RTS ("action") ruleset that every match now runs uses `actionAI.js` + `actionAIOps.js` /
`actionAIWorks.js` / `actionAITactics.js`. `ai.js`, `ai2/`, `missions.js`, `governor.js`, `planner.js` and
`autonomy.js` belong to the classic (native) ruleset; they are touched only where `DIFFICULTY` changed shape.

## R54 — allied AIs capture sites their teammate holds — **done**

Root cause (not the scoring filter, which already excluded allied owners): the AI's objective is *sticky*
(`p.target`). When the human teammate captured the site the AI was walking to (or had been capturing together with it:
allied claimants share progress), the AI kept the objective: `secureSite` braced its squads inside the zone and, because
they were "holding, uncontested, not yet ours", refreshed `p.progressAt` every plan, so the bounded-operation timeout
never fired and the squads stood in the teammate's site for good. Sites the teammate was *in the middle of* capturing
were also picked as expansions, and pickets/raids read only `owner`.

Changes:
- `actionAIOps.js`: new `allyClaim(game, civ, siteId)` reads the **live** site (team vision and ownership are shared, so
  this is not cheating): true when an ally owns it, or an ally is the current claimant with progress. Used by pickets
  (no new picket, existing pickets released), raid captures (not chosen, an active one dropped).
- `actionAI.js`: the expansion candidates exclude `allyClaim` sites; a sticky objective that becomes ally-claimed is
  dropped at the next plan (`supportAllySite`): if enemy ground forces are within 7 of it, the committed troops (or the
  nearest, up to 16, ~1.4× the threat) guard it for 45 s (`p.guard`, which `troopsFor` now respects); the site is avoided
  as an objective for 2 minutes either way. The note log says why ("held by an ally" / "Helping an ally hold …").
- `troopsFor` now also gets `game` in the final expansion draft (it was missing, so `keepCapture` and the guard
  exclusion did not apply there).

Test (written, not run): `test/ai-ally-sites-2026-12-18.test.js` — a 2v2 (human + AI vs 2 AI) where the human holds the
two nearest ruins (the AI had them in intel as free: the stale-belief case) and is capturing a third; over 6 minutes the
allied AI never targets, pickets or raids them. Second case: the human takes the AI's current expansion target; the AI
drops it within 12 s and does not pick it again.

Verify: `node --test test/ai-ally-sites-2026-12-18.test.js`; in Play Mode, a 2v2 with an AI teammate: capture the ruin
nearest the AI's base early and watch that its squads turn away (the AI notes appear in the spectator inspector).

## Release notes (suggested, ≤ 260 chars each)

### AI
- Allied AIs no longer send troops to capture sites you (or another ally) already hold or are capturing. If enemies threaten your site, the AI troops heading there help you hold it instead.
