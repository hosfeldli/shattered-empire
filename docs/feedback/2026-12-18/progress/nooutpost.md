# The Outpost leaves; Field Repair takes its place (fb/nooutpost, 2026-12-24)

Tree: feature/unity-client 447c9038. Nothing pushed.

User: "remove the outpost from the game and replace its spot with field repair".

## What "the Outpost" is, and what stays

The Outpost was the buildable `fort` structure (2026-11-20, BASE_MENU_REWORK.md §7): a tiny base with a gun, claims, militia and buggies, three build plots by tier, an engineer and a radar at tier 3. That is what has been removed.

Two other things share the word and stay:
- **Map outposts.** These are the point sites (OUTPOST_TYPES): Materials Relay, Abandoned Energy Plant, Radar Station, Repair Station and Defensive Position. They are captured, not built. The AI's raids and pickets that "capture outposts" go to these, so that logic is unchanged.
- **The `fort` art key.** It is also the ruin art of Military Installation sites and the body art of the Artillery Emplacement.

If the user meant the map's point sites, this needs another pass.

## Changes

### Server
- `fort` is gone from ACTION_BUILDINGS: no build-wheel entry, garrison, levels, trains or armour entry. OUTPOST (baseMenuDefs) and RULESET.outpost are gone. actionOutposts.js is deleted.
- The `outpostBuild` command answers "Outposts have left the game." (code `removed`).
- The building wire no longer carries the plot fields `ol` and `pi`.
- actionEngineers.maintainOutposts and the tier-3 radar detection (actionUnitUpgrades.detectRadius) are gone.
- **Older saves (persist.js, REMOVED_BUILDINGS.fort):**
  - an outpost is dropped and its cost refunded (300/90), plus each tier it had been raised to, or was being raised to (200/80, 320/140);
  - its plot facilities stay as ordinary free-standing facilities;
  - an engineer that served an outpost falls back to the nearest base, as it already did when its outpost fell;
  - `fort` ruins and memories are kept (`keepRuins`), because Military Installation sites use that ruin art.
- **Older replays:** a replay that orders an outpost now gets an error for that order, so it diverges from that point.

### AI
- aiOutpost and the outpost tier and plot purchases (actionAIUpgrades step 5) are deleted.
- Outposts no longer count as production buildings in actionAI.
- Per the coordinator, there is no replacement. The AI expands by capturing settlements (the Expanding state), as before.
- Correction to the brief: the AI did found outposts before this change. The endgame lane's final set logged "Founding an outpost." 43 times across 48 matches.

### Field Repair
I chose the existing Forward Repair Station (`repair_point`), renamed **Field Repair**:
- It is already a buildable field structure. It mends friendly units and structures within 2.4 at 3.5 HP/s each, and can stand on neutral ground.
- It already has its own model, wreck and staging art (Def_repair_point; the gallery's repair site uses the same look).
- Until now it was only on the build wheel's outer support arc.

Making the Field Repair ability (rather than the structure) the new entry would have given the build wheel something you can't place.

Where Field Repair now sits:
- **Build wheel:** the Outpost's segment (Hud.Base BuildWheelOrder: trench, road, barricade, guard post, bunker, AT, AA, **Field Repair**, artillery). It has left the outer arc.
- **Defence palette:** the Outpost's last place (Hud.Action Defenses).
- **Text:** hover card "Field Repair · mends nearby units and structures". The Field Guide, build tooltip and dock tooltip say Field Repair instead of outposts.

Field Repair also takes the Outpost's wheel key (8; B opens the wheel).

### Client
- The outpost command layout (tier, militia, plots) is gone from Hud.BaseMenu.
- The outpost yard and plot-lane ground art is gone (CityRenderer.Outposts.cs now only draws a `fort` ruin).
- The fort model and its ruin stay, for Military Installation ruins and older replays.

### Captures
The art audit staging (`--scenario=art`) puts a tank and an armoured car at 35 % health in front of the Field Repair. The new frames are:
- `art_fieldrepair_close` and `art_fieldrepair_later` (8 s on);
- `art_fieldrepair_tactical`;
- `art_fieldrepair_wheel`: the build wheel with the Field Repair segment hovered.

The staging also widened its spot search: the radar and the Field Repair had been refused at every spot of the old ring, so they were missing from the art line-up. The captures are in D:/se_ffapace/no/final.

### Tests and docs
- test/no-outpost-2026-12-24.test.js:
  - nothing can build an Outpost, and the command is refused;
  - Field Repair is placeable and mends a unit beside it;
  - an old save's outpost is refunded with its tier, and the fort ruin is kept.
- base-menu-rework, action-influence and nav-fuzz tests were updated.
- BASE_MENU_REWORK.md has a note; the balance catalogue row is gone.

## Overlaps with fb/baseclean

- **Build-wheel order line (Hud.Base BuildWheelOrder).** This lane changes the same line baseclean will touch if it removes the guard watchtower (`guard_post`) from the wheel, so expect a one-line merge there.
- **Field-structure lists.** Hud.Action Defenses, StressScale and devFeedbackScenario FB_ART_FIELD also list `guard_post`.

## Release notes

- The Outpost has been removed. Its place in the build wheel is now Field Repair, a small station that mends your nearby units and structures, also on neutral ground.
- Saved games with Outposts load: each one is removed and its cost, including any tiers bought, is refunded. Facilities built on its plots stay.
