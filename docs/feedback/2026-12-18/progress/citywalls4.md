# City walls, round 4: rocks and pacing, the open-ground rise, backlit wall faces (fb/citywalls4, 2026-12-24)

The coordinator's round 4, pathing and pacing first:
1. Serpentine ended 1 of 6 matches with rocks on, against 4 of 6 with rocks off. Find which rocks hold the armies up,
   fix the placement rule generally, and rerun the 24-match set. The target is the pre-walls level, about 17 of 24.
2. The open-ground rise (266 to 328): run an A/B on the same seeds with only the headquarters disc toggled, and fix it
   if it comes from that change.
3. Art: backlit damaged faces are near-black, and the damage reads as blocky black marks. Spalls should read as broken
   concrete, and the form-tie holes should not read as windows.

Branch fb/citywalls4, from feature/unity-client a65c35bd. Nothing pushed. The server is unchanged this round.

## 1. Rocks and pacing

**Which rocks hold armies up.** `rocktrace.mjs` (scratch, `D:\Projects\se_scratch\fb\citywalls4_shots\`) checks every
ground unit with a goal every 2 s.
- A unit is "held" if it made under a third of its expected progress and was not fighting.
- A held unit within its radius + .3 of a rock's blocking disc charges that rock.

Serpentine seeds 1 to 6, 40 minutes, rocks on:
- Held time totalled 66,196 unit-seconds. Only 464 of it (0.7 %) was at rocks.
- The worst single rock held units for 96 unit-seconds in a whole match: a .37 boulder on hills, t5252 seed 3. That
  seed is the one match of the six that ended.
- The other rocks with any held time are mostly large boulders on hills, beside one other rock or more. Each holds a
  few tens of unit-seconds.

**Route lengths.** `rockroutes.mjs` (scratch) measures the tank route from every start to every site, with the match's
rocks and with none. On serpentine seed 1 the routes are 0.2 % longer with rocks, and no route fails. The coarse router
ignores rocks, and the fine corridor goes round them.

**More seeds.** Serpentine seeds 7 to 18: rocks on 7 of 12 ended, rocks off 6 of 12. Over 18 seeds that is 8 with rocks
against 10 without. The 1-of-6 on seeds 1 to 6 was seed noise.

**A general rule tried and dropped.** I widened the lanes rocks avoid from 1 hex to 2 hexes either side of the armies'
routes. That cut rocks by 15 to 25 % (serpentine 187 to 164, mirefen_gap 116 to 84). Endings went down, not up: 24 of
48 against 28 with the current rule. Fewer rocks with fewer endings means the rock count is not what decides the
endings at this sample size. I kept the current rule.

**Pacing, 48 matches per set.** Maps twin_rivers, fortress_pass, serpentine and mirefen_gap; seeds 1 to 12; 2-player AI
matches; 40-minute cap. Seeds 1 to 6 are round 3's runs. The server is the same, and the runs are deterministic. "Mean
all" counts matches open at the cap as 40.

| Set | ended, seeds 1-6 | ended, seeds 7-12 | ended, all 48 | mean ended | mean all | ended under 25 min |
|---|---|---|---|---|---|---|
| pre-walls (bf5a9f2) | 17 | 18 | 35 | 32.7 min | 34.7 min | 4 |
| current, rocks on | 13 | 15 | 28 | 33.5 min | 36.2 min | 0 |
| current, rocks off | 16 | 17 | 33 | 32.9 min | 35.1 min | 3 |
| lanes 2 hexes wide (dropped) | 14 | 10 | 24 | 31.1 min | 35.6 min | 4 |

Ended per map over 12 seeds:

| Set | fortress_pass | mirefen_gap | serpentine | twin_rivers |
|---|---|---|---|---|
| pre-walls | 10 | 11 | 7 | 7 |
| rocks on | 8 | 8 | 5 | 7 |
| rocks off | 10 | 8 | 6 | 9 |
| lanes 2 wide | 6 | 7 | 4 | 7 |

- With walls and rocks, matches end about 15 % less often than before walls (28 of 48 against 35). They last about
  1.5 minutes longer on average. None end too fast.
- The gap is spread across all four maps; serpentine is not special.
- Rocks hold well under 1 % of held time, and fewer rocks gave fewer endings. So the ending gap does not come from rocks
  holding armies up. Sets of 24 swing by 3 to 4.
- I did not reach the 17-of-24 target. The data does not point to a pathing or rock cause that I could fix here. The
  rest of the gap is in how AI matches play out with walls (siege and mending, fb/wallpace and aimarch). Under my rules
  I don't touch those knobs.

## 2. The open-ground rise: A/B with only the headquarters disc toggled

The path probe: 9 maps, seeds 1 to 6, 30-minute AI matches; stuck means 8 s or more. Variants:
- "no disc": the disc stands aside while the headquarters stands, as before round 3.
- "disc": the current tree.
- Each also run with a near-null change (`CENTRE_BLOCK.base` .549 or .551 instead of .55). It moves only empty and
  destroyed sites, so it shows how far the chaos of AI matches alone moves the counts.

| Variant | orders | arrived | open ground | base court | all stuck |
|---|---|---|---|---|---|
| no disc | 202,770 | 96.7 % | 266 | 205 | 541 |
| no disc, .549 | 201,795 | 97.0 % | 266 | 225 | 550 |
| no disc, .551 | 196,637 | 96.7 % | 305 | 204 | 582 |
| disc (current) | 201,288 | 96.8 % | 328 | 180 | 572 |
| disc, .549 | 199,236 | 97.1 % | 325 | 168 | 553 |

- The A/B is exact: the "no disc" run reproduces round 3's merged-tree numbers to the episode, so round 3's comparison
  already had only the disc toggled.
- **The disc does move episodes.** Open ground goes from 266–305 (mean 279) to 325–328 (mean 327), about +48. Base
  court goes from 204–225 (mean 211) to 168–180 (mean 174), about −37.
- **The total does not change:** 541–582 (mean 558) without the disc, 553–572 (mean 562) with it.
- The extra open-ground episodes look like the ones already there. Almost all are AI assault columns (mech infantry,
  armoured cars, tanks), mostly far from any building, about 40 % with a long-blocked route and 25–30 % in a crowd of
  three or more, in the same shares with and without the disc.
- So the disc frees units that used to jam in the headquarters courtyard. Some of them then jam later, in assault
  columns out in the open. Total stuck time is the same, and no new kind of stuck appears.
- I kept the disc, and there is nothing of its own to fix. Assault-column jams in the open are the next pathing target
  if total stuck time is to fall. They involve AI group orders, not walls.

## 3. Wall art (`CityRenderer.Walls.cs`)

- **Backlit faces.**
  - The wall's concrete bodies (panels, coping, merlons, broken stubs, pilasters, posts, towers, caps and piers) carry a
    small self-light (`Lift` = .1 emission).
  - A wall with the sun behind it now reads as mid-grey concrete instead of black. Lit faces barely change.
  - Emission is scaled by `_SE_CityPower`, like lit windows, so the lift is about 2.8 times stronger at night.
  - I kept it small for that reason. It is visual only and does not change vision or gameplay.
- **Spalls.** Chips are lighter raw concrete (.84, .82, .76) with their own small lift (.14), so they read as broken
  concrete instead of dark holes. The spall strip along a knocked-out top gets the same treatment.
- **Cracks.** Cracks are now the face colour, darker, and no longer black (a 30 % blend from the crack colour towards
  the face). They are a little thinner (.005), so they read as cracks instead of blocky black marks.
- **Form-tie holes.** The holes are smaller (.005 instead of .008) and fainter (35 % of the way to the face colour), so
  they no longer read as windows at low zoom.

**Captures** (`tools/fb-shots.mjs --scenario=walls`, the same names before and after):
- Before (round 3): `D:\Projects\se_scratch\fb\citywalls3_shots\art4\`
- After: `D:\Projects\se_scratch\fb\citywalls4_shots\art2\`
- Compare `walls_damage_low` for the backlit damaged faces, spalls and cracks, and `walls_l2_low` and `walls_l3_low` for
  the lit faces and tie holes. Close, low and tactical shots are there for every level, damage, forms, breach and exits.
- The jersey barriers in the foreground of `walls_damage_low` are base perimeter pieces, not wall pieces, and are
  unchanged.

## What changed

- `unity/Assets/ShatteredEmpires/Runtime/Cities/CityRenderer.Walls.cs`: `Lift` and `SpallLift`, the spall colour,
  crack and tie-hole colour and size.
- `docs/feedback/2026-12-18/progress/citywalls4.md`: this file.

## Tests

`npm test`: 911 tests, 910 pass, 0 fail, 1 skipped (plus 1 separate test, passing).

## Release notes

- Backlit city walls read as grey concrete instead of black. Spalled chunks show as raw concrete, cracks read as fine cracks, and the form-tie holes are smaller and fainter.
