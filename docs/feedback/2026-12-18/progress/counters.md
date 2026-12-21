# Counters pass: rock beats paper (fb/counters, 2026-12-20)

User: "Also increase the rock beats paper balancing on units", then "Every unit should have a weakness or multiple though and
be strong against other units or have a strength. The AT units at super strong with basically no weakness, do balancing
with gameplay, visuals, damage/health".

## Method
New tool `tools/counter-matrix.mjs`: every pair of 21 units fights at equal value (materials + 2 × energy, budget 1500 a side)
on open ground, no AI, no economy, no structures, both sides attack-moving at each other for up to 180 s, sides swapped on
odd seeds, 6 worker processes (8 seeds take about 2.5 min). Mortars, SP guns, missile batteries and field guns hold their
ground against anything else (indirect fire from .75 of its reach): the job they are bought for. A duel at the time limit
goes to the side 15+ points ahead on value kept, else a draw. Aircraft are refuelled and rearmed in the duel (no airfield),
which flatters them; cells where neither side can hit the other (the fighter jet against ground units) read 50.

Cell = row unit's win % against the column unit (row unit's mean value kept %). Before: 6 seeds; after: 8 seeds.

## Before (7353abf)

| vs → | rifle | AT | mortar | SF | militia | tech | buggy | a.car | IFV | carrier | MBT | auto | fgun | SPG | AA | HIMARS | heli | hog | jet | bomber | drone |
|---|---|---|---|---|---|---|---|---|---|---|---|---|---|---|---|---|---|---|---|---|---|
| **rifle** | — | 100 (70) | 100 (30) | 0 (0) | 100 (52) | 0 (0) | 100 (79) | 0 (0) | 17 (6) | 0 (0) | 0 (0) | 0 (0) | 33 (13) | 0 (0) | 100 (79) | 100 (75) | 100 (50) | 0 (34) | 50 (100) | 0 (7) | 100 (48) |
| **AT** | 0 (0) | — | 67 (13) | 0 (0) | 0 (0) | 100 (40) | 100 (88) | 100 (60) | 100 (81) | 100 (76) | 50 (17) | 100 (68) | 100 (55) | 83 (46) | 100 (95) | 100 (95) | 0 (0) | 8 (35) | 50 (100) | 0 (2) | 92 (21) |
| **mortar** | 0 (0) | 33 (12) | — | 0 (0) | 67 (33) | 0 (0) | 100 (76) | 0 (0) | 0 (0) | 0 (0) | 0 (0) | 0 (0) | 0 (0) | 0 (0) | 42 (15) | 67 (14) | 0 (14) | 8 (28) | 50 (100) | 0 (13) | 8 (13) |
| **SF** | 100 (36) | 100 (82) | 100 (85) | — | 100 (55) | 50 (18) | 100 (92) | 33 (16) | 0 (0) | 0 (0) | 0 (0) | 0 (0) | 67 (25) | 0 (1) | 100 (94) | 100 (100) | 83 (47) | 0 (54) | 50 (100) | 0 (3) | 100 (50) |
| **militia** | 0 (0) | 100 (67) | 33 (8) | 0 (0) | — | 0 (0) | 100 (82) | 0 (0) | 83 (44) | 33 (11) | 0 (0) | 0 (0) | 67 (42) | 0 (2) | 100 (74) | 100 (80) | 100 (64) | 0 (54) | 50 (100) | 0 (13) | 100 (57) |
| **tech** | 100 (74) | 0 (0) | 100 (55) | 50 (19) | 100 (50) | — | 100 (79) | 0 (0) | 0 (0) | 0 (0) | 0 (0) | 0 (0) | 0 (0) | 0 (0) | 100 (80) | 100 (82) | 0 (0) | 0 (10) | 50 (100) | 0 (1) | 100 (32) |
| **buggy** | 0 (0) | 0 (0) | 0 (0) | 0 (0) | 0 (0) | 0 (0) | — | 0 (0) | 0 (0) | 0 (0) | 0 (0) | 0 (0) | 0 (0) | 0 (0) | 17 (1) | 100 (79) | 0 (0) | 0 (36) | 50 (100) | 0 (3) | 17 (4) |
| **a.car** | 100 (75) | 0 (0) | 100 (68) | 67 (33) | 100 (49) | 100 (61) | 100 (80) | — | 0 (0) | 0 (0) | 0 (0) | 0 (0) | 0 (0) | 0 (0) | 100 (88) | 100 (89) | 17 (18) | 0 (31) | 50 (100) | 0 (6) | 100 (38) |
| **IFV** | 83 (43) | 0 (0) | 100 (72) | 100 (73) | 17 (4) | 100 (89) | 100 (89) | 100 (81) | — | 100 (53) | 0 (0) | 0 (0) | 0 (0) | 100 (51) | 100 (97) | 100 (99) | 0 (0) | 0 (17) | 50 (100) | 0 (0) | 100 (42) |
| **carrier** | 100 (68) | 0 (0) | 100 (73) | 100 (82) | 67 (25) | 100 (87) | 100 (91) | 100 (84) | 0 (0) | — | 0 (0) | 0 (0) | 0 (0) | 17 (0) | 100 (96) | 100 (91) | 33 (5) | 0 (12) | 50 (100) | 0 (0) | 100 (63) |
| **MBT** | 100 (79) | 50 (12) | 100 (97) | 100 (93) | 100 (64) | 100 (95) | 100 (92) | 100 (88) | 100 (68) | 100 (88) | — | 0 (0) | 0 (0) | 100 (81) | 100 (99) | 100 (100) | 0 (0) | 0 (17) | 50 (100) | 0 (3) | 92 (31) |
| **auto** | 100 (60) | 0 (0) | 100 (97) | 100 (92) | 100 (27) | 100 (90) | 100 (86) | 100 (94) | 100 (79) | 100 (95) | 100 (65) | — | 83 (74) | 100 (94) | 100 (93) | 100 (100) | 0 (0) | 8 (29) | 50 (100) | 0 (12) | 100 (43) |
| **fgun** | 67 (20) | 0 (0) | 100 (69) | 33 (16) | 33 (12) | 100 (92) | 100 (95) | 100 (98) | 100 (74) | 100 (91) | 100 (50) | 17 (7) | — | 100 (46) | 100 (97) | 100 (98) | 8 (16) | 8 (27) | 50 (100) | 0 (16) | 8 (10) |
| **SPG** | 100 (78) | 17 (6) | 100 (80) | 100 (52) | 100 (84) | 100 (91) | 100 (93) | 100 (92) | 0 (0) | 83 (18) | 0 (0) | 0 (11) | 0 (0) | — | 100 (94) | 100 (100) | 8 (16) | 0 (6) | 50 (100) | 0 (5) | 0 (6) |
| **AA** | 0 (0) | 0 (0) | 58 (24) | 0 (0) | 0 (4) | 0 (0) | 83 (28) | 0 (0) | 0 (0) | 0 (0) | 0 (0) | 0 (0) | 0 (0) | 0 (0) | — | 17 (5) | 17 (11) | 100 (100) | 100 (100) | 83 (16) | 100 (22) |
| **HIMARS** | 0 (0) | 0 (0) | 33 (10) | 0 (0) | 0 (0) | 0 (0) | 0 (0) | 0 (0) | 0 (0) | 0 (0) | 0 (0) | 0 (0) | 0 (0) | 0 (0) | 83 (31) | — | 0 (8) | 8 (17) | 50 (100) | 0 (0) | 0 (8) |
| **heli** | 0 (0) | 100 (100) | 100 (100) | 17 (5) | 0 (0) | 100 (31) | 100 (89) | 83 (34) | 100 (37) | 67 (17) | 100 (100) | 100 (100) | 92 (100) | 92 (100) | 83 (28) | 100 (100) | — | 50 (100) | 0 (0) | 50 (100) | 50 (100) |
| **hog** | 100 (100) | 92 (100) | 92 (100) | 100 (100) | 100 (100) | 100 (100) | 100 (100) | 100 (100) | 100 (100) | 100 (100) | 100 (100) | 92 (100) | 92 (100) | 100 (100) | 0 (0) | 92 (100) | 50 (100) | — | 0 (0) | 50 (100) | 50 (100) |
| **jet** | 50 (100) | 50 (100) | 50 (100) | 50 (100) | 50 (100) | 50 (100) | 50 (100) | 50 (100) | 50 (100) | 50 (100) | 50 (100) | 50 (100) | 50 (100) | 50 (100) | 0 (0) | 50 (100) | 100 (100) | 100 (100) | — | 100 (100) | 100 (100) |
| **bomber** | 100 (100) | 100 (100) | 100 (100) | 100 (100) | 100 (100) | 100 (100) | 100 (100) | 100 (100) | 100 (100) | 100 (100) | 100 (100) | 100 (100) | 100 (100) | 100 (100) | 17 (5) | 100 (100) | 50 (100) | 50 (100) | 0 (0) | — | 50 (100) |
| **drone** | 0 (0) | 8 (7) | 92 (30) | 0 (0) | 0 (0) | 0 (0) | 83 (7) | 0 (12) | 0 (0) | 0 (0) | 8 (14) | 0 (7) | 92 (40) | 100 (65) | 0 (0) | 100 (76) | 50 (100) | 50 (100) | 0 (0) | 50 (100) | — |

## After

| vs → | rifle | AT | mortar | SF | militia | tech | buggy | a.car | IFV | carrier | MBT | auto | fgun | SPG | AA | HIMARS | heli | hog | jet | bomber | drone |
|---|---|---|---|---|---|---|---|---|---|---|---|---|---|---|---|---|---|---|---|---|---|
| **rifle** | — | 100 (70) | 0 (0) | 13 (4) | 100 (48) | 0 (0) | 100 (82) | 0 (0) | 0 (0) | 0 (0) | 0 (0) | 0 (0) | 100 (54) | 0 (0) | 100 (91) | 100 (73) | 0 (21) | 0 (31) | 50 (100) | 0 (7) | 100 (64) |
| **AT** | 0 (0) | — | 0 (0) | 0 (0) | 0 (0) | 100 (48) | 100 (97) | 100 (72) | 100 (85) | 100 (82) | 88 (20) | 100 (74) | 100 (81) | 13 (5) | 100 (97) | 100 (83) | 0 (4) | 13 (39) | 50 (100) | 0 (0) | 100 (51) |
| **mortar** | 100 (71) | 100 (79) | — | 0 (0) | 100 (75) | 13 (13) | 100 (80) | 13 (12) | 13 (11) | 13 (13) | 0 (2) | 0 (0) | 25 (14) | 0 (0) | 75 (59) | 75 (15) | 6 (12) | 6 (21) | 50 (100) | 0 (15) | 94 (39) |
| **SF** | 88 (28) | 100 (90) | 100 (59) | — | 100 (51) | 50 (20) | 100 (93) | 38 (16) | 0 (0) | 0 (0) | 0 (0) | 0 (0) | 88 (65) | 0 (0) | 100 (97) | 100 (100) | 75 (28) | 0 (53) | 50 (100) | 0 (3) | 100 (73) |
| **militia** | 0 (0) | 100 (82) | 0 (0) | 0 (0) | — | 0 (0) | 100 (83) | 13 (7) | 0 (0) | 0 (0) | 0 (0) | 0 (0) | 94 (61) | 0 (1) | 100 (87) | 100 (79) | 0 (22) | 0 (53) | 50 (100) | 0 (14) | 100 (69) |
| **tech** | 100 (74) | 0 (0) | 88 (50) | 50 (17) | 100 (55) | — | 100 (83) | 0 (1) | 0 (1) | 0 (0) | 0 (0) | 0 (0) | 0 (0) | 0 (0) | 88 (78) | 88 (74) | 0 (0) | 0 (12) | 50 (100) | 0 (1) | 100 (30) |
| **buggy** | 0 (0) | 0 (0) | 0 (0) | 0 (0) | 0 (0) | 0 (3) | — | 0 (2) | 0 (2) | 0 (2) | 0 (1) | 0 (4) | 0 (3) | 0 (0) | 88 (47) | 88 (72) | 0 (0) | 0 (27) | 50 (100) | 0 (2) | 13 (3) |
| **a.car** | 100 (68) | 0 (0) | 88 (62) | 63 (32) | 88 (44) | 100 (65) | 100 (83) | — | 0 (1) | 0 (1) | 0 (1) | 0 (1) | 0 (1) | 0 (0) | 100 (89) | 88 (80) | 13 (13) | 6 (40) | 50 (100) | 0 (5) | 100 (33) |
| **IFV** | 100 (100) | 0 (0) | 88 (63) | 100 (82) | 100 (100) | 100 (100) | 100 (91) | 100 (89) | — | 100 (59) | 0 (0) | 0 (0) | 0 (0) | 88 (41) | 100 (97) | 88 (88) | 88 (36) | 0 (15) | 50 (100) | 0 (0) | 100 (20) |
| **carrier** | 100 (100) | 0 (0) | 88 (64) | 100 (82) | 100 (100) | 100 (100) | 100 (96) | 100 (93) | 0 (1) | — | 0 (0) | 0 (0) | 0 (1) | 13 (0) | 100 (96) | 88 (80) | 100 (58) | 0 (10) | 50 (100) | 0 (0) | 100 (46) |
| **MBT** | 100 (96) | 13 (3) | 100 (96) | 100 (97) | 100 (91) | 100 (100) | 100 (95) | 100 (90) | 100 (69) | 100 (90) | — | 0 (0) | 0 (0) | 100 (73) | 100 (99) | 88 (89) | 0 (0) | 0 (14) | 50 (100) | 0 (2) | 19 (11) |
| **auto** | 100 (100) | 0 (0) | 100 (98) | 100 (100) | 100 (100) | 100 (100) | 100 (93) | 100 (95) | 100 (80) | 100 (96) | 100 (68) | — | 88 (79) | 88 (83) | 100 (94) | 100 (90) | 0 (0) | 6 (35) | 50 (100) | 0 (10) | 31 (9) |
| **fgun** | 0 (3) | 0 (0) | 75 (38) | 13 (2) | 6 (7) | 100 (93) | 100 (97) | 100 (98) | 100 (77) | 100 (93) | 100 (55) | 13 (10) | — | 94 (37) | 100 (98) | 100 (87) | 6 (12) | 6 (21) | 50 (100) | 0 (13) | 6 (7) |
| **SPG** | 100 (100) | 88 (32) | 100 (86) | 100 (78) | 100 (100) | 100 (100) | 100 (97) | 100 (100) | 13 (13) | 88 (33) | 0 (0) | 13 (13) | 6 (0) | — | 100 (94) | 100 (88) | 6 (12) | 0 (4) | 50 (100) | 0 (4) | 0 (4) |
| **AA** | 0 (0) | 0 (0) | 25 (24) | 0 (0) | 0 (4) | 13 (13) | 13 (16) | 0 (0) | 0 (0) | 0 (0) | 0 (0) | 0 (0) | 0 (0) | 0 (0) | — | 0 (3) | 100 (42) | 100 (100) | 100 (100) | 88 (17) | 88 (22) |
| **HIMARS** | 0 (0) | 0 (0) | 25 (7) | 0 (0) | 0 (0) | 13 (13) | 13 (13) | 13 (13) | 13 (13) | 13 (13) | 13 (13) | 0 (0) | 0 (0) | 0 (0) | 100 (57) | — | 0 (6) | 6 (13) | 50 (100) | 0 (0) | 0 (6) |
| **heli** | 100 (100) | 100 (100) | 94 (100) | 25 (13) | 100 (100) | 100 (28) | 100 (100) | 88 (32) | 13 (5) | 0 (0) | 100 (100) | 100 (100) | 94 (100) | 94 (100) | 0 (0) | 100 (100) | — | 50 (100) | 0 (0) | 50 (100) | 50 (100) |
| **hog** | 100 (100) | 88 (100) | 94 (100) | 100 (100) | 100 (100) | 100 (100) | 100 (100) | 94 (100) | 100 (100) | 100 (100) | 100 (100) | 94 (100) | 94 (100) | 100 (100) | 0 (0) | 94 (100) | 50 (100) | — | 0 (0) | 50 (100) | 50 (100) |
| **jet** | 50 (100) | 50 (100) | 50 (100) | 50 (100) | 50 (100) | 50 (100) | 50 (100) | 50 (100) | 50 (100) | 50 (100) | 50 (100) | 50 (100) | 50 (100) | 50 (100) | 0 (0) | 50 (100) | 100 (100) | 100 (100) | — | 100 (100) | 100 (100) |
| **bomber** | 100 (100) | 100 (100) | 100 (100) | 100 (100) | 100 (100) | 100 (100) | 100 (100) | 100 (100) | 100 (100) | 100 (100) | 100 (100) | 100 (100) | 100 (100) | 100 (100) | 13 (4) | 100 (100) | 50 (100) | 50 (100) | 0 (0) | — | 50 (100) |
| **drone** | 0 (0) | 0 (6) | 6 (11) | 0 (1) | 0 (0) | 0 (0) | 88 (9) | 0 (9) | 0 (0) | 0 (0) | 81 (35) | 69 (17) | 94 (40) | 100 (70) | 13 (2) | 100 (76) | 50 (100) | 50 (100) | 0 (0) | 50 (100) | — |

## Key matchups

| Matchup (row wins %, value kept) | Before | After |
|---|---|---|
| AT vs MBT | 50% (17) | 88% (20) |
| MBT vs AT | 50% (12) | 13% (3) |
| AT vs IFV | 100% (81) | 100% (85) |
| AT vs a.car | 100% (60) | 100% (72) |
| fgun vs MBT | 100% (50) | 100% (55) |
| IFV vs MBT | 0% (0) | 0% (0) |
| IFV vs rifle | 83% (43) | 100% (100) |
| MBT vs a.car | 100% (88) | 100% (90) |
| MBT vs rifle | 100% (79) | 100% (96) |
| mortar vs rifle | 0% (0) | 100% (71) |
| mortar vs AT | 33% (12) | 100% (79) |
| SPG vs AT | 17% (6) | 88% (32) |
| rifle vs AT | 100% (70) | 100% (70) |
| militia vs IFV | 83% (44) | 0% (0) |
| rifle vs heli | 100% (50) | 0% (21) |
| AA vs heli | 17% (11) | 100% (42) |
| IFV vs heli | 0% (0) | 88% (36) |
| jet vs heli | 100% (100) | 100% (100) |
| AA vs rifle | 0% (0) | 0% (0) |
| heli vs MBT | 100% (100) | 100% (100) |
| drone vs MBT | 8% (14) | 81% (35) |
| AA vs drone | 100% (22) | 88% (22) |

## Strengths and weaknesses of every unit (after; wins 75%+ / wins 25% or less at equal value)

| unit | strong against | weak against |
|---|---|---|
| rifle | AT, militia, buggy, fgun, AA, HIMARS, drone | mortar, SF, tech, a.car, IFV, carrier, MBT, auto, SPG, heli, hog, bomber |
| AT | tech, buggy, a.car, IFV, carrier, MBT, auto, fgun, AA, HIMARS, drone | rifle, mortar, SF, militia, SPG, heli, hog, bomber |
| mortar | rifle, AT, militia, buggy, AA, HIMARS, drone | SF, tech, a.car, IFV, carrier, MBT, auto, fgun, SPG, heli, hog, bomber |
| SF | rifle, AT, mortar, militia, buggy, fgun, AA, HIMARS, heli, drone | IFV, carrier, MBT, auto, SPG, hog, bomber |
| militia | AT, buggy, fgun, AA, HIMARS, drone | rifle, mortar, SF, tech, a.car, IFV, carrier, MBT, auto, SPG, heli, hog, bomber |
| tech | rifle, mortar, militia, buggy, AA, HIMARS, drone | AT, a.car, IFV, carrier, MBT, auto, fgun, SPG, heli, hog, bomber |
| buggy | AA, HIMARS | rifle, AT, mortar, SF, militia, tech, a.car, IFV, carrier, MBT, auto, fgun, SPG, heli, hog, bomber, drone |
| a.car | rifle, mortar, militia, tech, buggy, AA, HIMARS, drone | AT, IFV, carrier, MBT, auto, fgun, SPG, heli, hog, bomber |
| IFV | rifle, mortar, SF, militia, tech, buggy, a.car, carrier, SPG, AA, HIMARS, heli, drone | AT, MBT, auto, fgun, hog, bomber |
| carrier | rifle, mortar, SF, militia, tech, buggy, a.car, AA, HIMARS, heli, drone | AT, IFV, MBT, auto, fgun, SPG, hog, bomber |
| MBT | rifle, mortar, SF, militia, tech, buggy, a.car, IFV, carrier, SPG, AA, HIMARS | AT, auto, fgun, heli, hog, bomber, drone |
| auto | rifle, mortar, SF, militia, tech, buggy, a.car, IFV, carrier, MBT, fgun, SPG, AA, HIMARS | AT, heli, hog, bomber |
| fgun | mortar, tech, buggy, a.car, IFV, carrier, MBT, SPG, AA, HIMARS | rifle, AT, SF, militia, auto, heli, hog, bomber, drone |
| SPG | rifle, AT, mortar, SF, militia, tech, buggy, a.car, carrier, AA, HIMARS | IFV, MBT, auto, fgun, heli, hog, bomber, drone |
| AA | heli, hog, jet, bomber, drone | rifle, AT, mortar, SF, militia, tech, buggy, a.car, IFV, carrier, MBT, auto, fgun, SPG, HIMARS |
| HIMARS | AA | rifle, AT, mortar, SF, militia, tech, buggy, a.car, IFV, carrier, MBT, auto, fgun, SPG, heli, hog, bomber, drone |
| heli | rifle, AT, mortar, militia, tech, buggy, a.car, MBT, auto, fgun, SPG, HIMARS | SF, IFV, carrier, AA, jet |
| hog | rifle, AT, mortar, SF, militia, tech, buggy, a.car, IFV, carrier, MBT, auto, fgun, SPG, HIMARS | AA, jet |
| jet | heli, hog, bomber, drone | AA |
| bomber | rifle, AT, mortar, SF, militia, tech, buggy, a.car, IFV, carrier, MBT, auto, fgun, SPG, HIMARS | AA, jet |
| drone | buggy, MBT, fgun, SPG, HIMARS | rifle, AT, mortar, SF, militia, tech, a.car, IFV, carrier, AA, jet |

Every unit has at least one clear strength and several clear weaknesses. The exceptions are roles a duel cannot show: the
scout buggy (sight 8.8, beats only AA vehicles and missile trucks) and the missile battery (buildings, defences and set-up
guns at long range; it loses every duel to units that close in, as it did before). The Warthog and bomber beat every ground
unit because only air defence can reach them; in a match they fly limited sorties and need the airfield.

Before, the anti-armour squad beat 11 of 20 opponents, and its losses were only to infantry and aircraft: it beat mortars
(67%), SP guns (83%) and every vehicle, and drew MBTs 50/50. Now it crushes every vehicle (MBT 88%, all others 100%) and loses
clearly to rifles, militia, special forces, mortars (0%), SP guns (13%), helicopters, Warthogs and bombers.

## Every change (old → new)

| Where | Change | Why |
|---|---|---|
| weapons.js | new `vsInf` (infantry multiplier, default 1): mortar 1 → 2.2, howitzer 1 → 1.4, atgun .58 (hard-coded in actionCombat) → .3, rockets 1 → .4, drone_charge 1 → .5 | mortars lost to every infantry type even holding at range; AT rounds and rocket pods should be wasted on men |
| weapons.js | new `vsLight` (wheeled hulls, else `vsArmor`): drone_charge 1.3 | the drone's armour buff must not let it beat the AA vehicle |
| weapons.js | drone_charge vsArmor 1.3 → 2.2 (tracked) | one-way drones lost to MBTs 11/12 |
| weapons.js | flak groundMul .6 → .35 | with the floor change the AA vehicle beat rifles; AA should be weak on the ground |
| actionCombat.js | SMALL_ARMS_VS_LOWAIR rifle .12 → .05, carbine .1 → .04, smg_team .15 → .06, mg_light .2 → .15 (mg .3 kept) | massed rifles and militia beat helicopters 12/12 |
| actionCombat.js | minimum damage 1 → 0 for small arms against tracked hulls and aircraft | militia beat IFVs 10/12 on the 1-damage floor alone |
| actionCombat.js | Blight creatures keep the old infantry rule (atgun .58, nothing else) | Blight balance untouched |
| actionDefinitions.js + actionCombat.js | helicopter groundFireVulnerable (new) — → 2: double damage from flak, AA guns and autocannons (not from jet missiles) | the AA vehicle lost to helicopters 10/12 after the 1/3 AA cut; the cut itself is kept |
| actionDefinitions.js | anti_armor speed .77 → .58 (×.75), atk 25 → 30 | slow under shellfire and MG fire; hits armour harder while its rounds barely touch infantry |
| actionAI.js | buildArmy: an enemy army with 4+ AT squads that are over a quarter of its ground force is answered with mortars (tier I) or SP guns, plus rifles | the AI must not feed armour into massed AT |
| client | Hud.CombatInfo counters text rewritten from the matrix; Field Guide topic "Counters" | the hover card and the guide state the counters |
| tools | `counter-matrix.mjs` (new); `balance-catalog.mjs` mirrors vsInf, vsLight, the floor and the low-air values | |

Tried and dropped: a .4–.8 s set-up for AT squads (no shot on the move). Bounding overwatch packs a team up every few
seconds, and AT lost to MBTs 10/12 at equal cost even at .4 s, so the weakness is speed and soft targets instead. With no new
rule there is nothing new to show in the client beyond the hover text: the AT squad's lower speed shows on its stats line.

## AI and match length
`node tools/action-balance.mjs iron_front <seeds> 75 --teams=0,0,0,0,1,1,1,1` (4v4 Adaptive AIs, 75-min cap):

| | before, seeds 1–10 | after, seeds 1–10 | after, seeds 11–20 |
|---|---|---|---|
| Median (tool) | 49.6 | 53.3 | 51.0 |
| Quartiles | 39.8–52.5 | 48.5–54.1 | 45.3–51.8 |
| Shortest | 36.2 | 40.5 | 38.3 |
| Unfinished / over by 15 min | 0 / 0 | 0 / 0 | 0 / 0 |
| Team 0 wins | 5/10 | 1/10 | 5/10 |

After, all 20 seeds: median 51.0 (lengths 38, 40, 43, 45, 45, 46, 46, 49, 51, 51, 51, 52, 52, 53, 53, 54, 54, 59, 60, 64),
inside the 45–53 band. The 1/10 team 0 wins on seeds 1–10 did not repeat on seeds 11–20 (5/10), so it reads as seed noise.

Unit types in AI armies (seeds 1–10, built / value killed per value lost), before → after: rifle squads 4506 → 4971
(0.80 → 0.79), AT squads 2220 → 1912 (1.65 → 1.66), carriers 1647 → 1496, field guns 1154 → 1248 (3.10 → 2.60), mortars 793 →
795 (0.35 → 0.89), tanks 654 → 706 (2.17 → 2.25), AA vehicles 448 → 389, SP guns 110 → 131 (1.44 → 3.32), helicopters 98 →
124 (2.53 → 1.11). No type dominates: the mix keeps its shape, mortars and SP guns now pay for themselves, helicopters stop
being free kills against AA, and AT squads are bought a little less.

`node tools/ai-behaviour-probe.mjs iron_front 1,2,3 30 --teams=0,0,1,1`, before → after: goal changes per unit-minute 1.05 →
0.97, ping-pong 1.63 → 1.86 per 100 unit-min, stuck 0.4% both, idle under fire 0.1 → 0.0%, isolated 1.7 → 1.6%, AA alone
6.4 → 10.1% of AA time, retreats 1.73 → 1.25 per 100 unit-min, one-way drones spent with damage 0/0 → 3/5. Nothing new
looks broken.

The AI already counters by what it sees (actionAI.buildArmy, scaled by skill.counter): AT squads, field guns and IFVs against
armour; tanks, carriers or mortars against massed infantry; AA vehicles and fighter jets against air; artillery against
defences; no armoured cars against AT-heavy armies. New: SP guns or mortars and rifles against AT-heavy armies.

## Blight
Creatures are `move: 'infantry'`, so the new `vsInf` would have changed every weapon against them; they keep the old rule
(only the AT gun's .58). `node tools/blight-sim.mjs --mode survival --tier veteran --minutes 20`, seeds 3 / 1 / 7, before →
after: every run holds to the 20-minute limit at wave 9 in both builds; kills 22350 / 13482 / 20950 → 16360 / 16195 / 11934;
losses 91 / 80 / 81 → 73 / 90 / 74; hives burned 2 / 5 / 3 → 0 / 2 / 5. Nightmare seed 5 (purge and survival) is overrun at
wave 5 in 10.6–10.8 min in both builds. Kills run somewhat lower on two of three seeds (flak does less to creatures now,
AT squads are slower), within the seed-to-seed spread. Not broken.

## Round 2 (2026-12-21)
Merged feature/unity-client 32e6100 first (fast-forward). The coordinator asked to close the round-1 open issues.

| Change | Old → new | Why |
|---|---|---|
| Autonomous tank vision | 7.2 → 4.5 | an unmanned hull sees poorly on its own: it needs spotters to use its 4.95 reach |
| Railgun `vsLight` (wheeled hulls) | — → .45 | the slug over-penetrates light hulls; field guns were one gun a shot |
| AT squad `armourReach` (new, actionCombat.attackRange and acquire) | — → .5 (3.35 → 3.85 against vehicles only) | outranges the MBT's gun (3.49) so the team gets the first shots; against infantry and structures it stays 3.35, under the perimeter turret's 3.4 |
| Howitzer `vsInf` | 1.4 → 1.6 | SP guns must still beat the longer-reaching AT squads |

A flat AT range of 3.85 was tried first; it broke `orders-vision` ("the perimeter turret outranges infantry"), and an AT
squad that outranges base turrets would snipe them, so the extra reach applies to vehicles only.

Key cells (row win %, value kept), round 1 → round 2: AT vs MBT 88 (20) → 100 (33); field gun vs autonomous tank 13 (10) →
100 (60); autonomous tank vs field gun 88 → 0; SP gun vs AT 88 (32) → 75 (24); one-way drones vs autonomous tank 69 → 56;
autonomous tank vs MBT 100 (68) → 100 (67); helicopter vs autonomous tank 100 → 100.

The autonomous tank now loses to AT squads, field guns, helicopters, Warthogs and bombers (and about half the time to drone
flights) while still beating MBTs, IFVs, infantry, artillery and light vehicles.

**Infantry against aircraft.** No infantry unit or upgrade can engage aircraft: grenades, flamers and AT launchers are
ground-only, and the only SAM line belongs to the AA vehicle. Small arms now do no damage to helicopters except the special
forces' assault rifles (SF beat helicopters 75% at equal cost). Infantry's answer to air is to bring AA vehicles, IFVs,
carriers or fighter jets. Left as it is, as asked: air stays weak to AA, jets and IFV/carrier autocannons.

**Client.** The hover-card and Field Guide edits compile in Unity 6000.3.28f1 (batch mode, this worktree's -projectPath,
editor lock `counters`, Workshop assets copied, Library seeded from shots2): 0 errors, three times (after each text edit).
ProjectSettings restored with git checkout afterwards. Logs: D:/Projects/se_scratch/fb/counters_logs/compile*.log.

**Match length** (iron_front 4v4, 75-min cap). Final build: seeds 1–10 median 57.3 (36, 43, 54, 55, 55, 57, 64, 67, 75, 75
unfinished), seeds 11–20 median 44.1 (38, 38, 39, 40, 43, 44, 50, 55, 57, 75 unfinished); all 20: median 54.5, 2 unfinished.
An intermediate build (flat AT range 3.85) gave 45.1 on seeds 1–10. Seed-to-seed swings of 10–20 min between near-identical
builds make the half-medians unreliable, but the final build runs about 3–5 min longer than before (base 49.6, round 1 51.0)
and has 2 of 20 matches reaching the cap: slightly above the 45–53 band. AI armies (seeds 1–10): field guns built 1805 (round
1: 1248), AT squads 2157 (value killed per value lost 2.01), tanks 767 (1.82), mortars 900 (0.82), SP guns 173 (2.28),
helicopters 163 (1.15), autonomous tanks 14 (1.12). No unit type dominates.

**Tests.** npm test: 718 tests, 717 pass, 0 fail, 1 skipped; load test 1/1.

### Matrix after round 2 (8 seeds)

| vs → | rifle | AT | mortar | SF | militia | tech | buggy | a.car | IFV | carrier | MBT | auto | fgun | SPG | AA | HIMARS | heli | hog | jet | bomber | drone |
|---|---|---|---|---|---|---|---|---|---|---|---|---|---|---|---|---|---|---|---|---|---|
| **rifle** | — | 100 (70) | 0 (0) | 13 (4) | 100 (48) | 0 (0) | 100 (82) | 0 (0) | 0 (0) | 0 (0) | 0 (0) | 0 (0) | 100 (54) | 0 (0) | 100 (91) | 100 (73) | 0 (21) | 0 (31) | 50 (100) | 0 (7) | 100 (64) |
| **AT** | 0 (0) | — | 0 (0) | 0 (0) | 0 (0) | 100 (55) | 100 (93) | 100 (75) | 100 (89) | 100 (83) | 100 (33) | 100 (78) | 100 (83) | 25 (5) | 100 (97) | 100 (91) | 0 (4) | 13 (39) | 50 (100) | 0 (0) | 100 (51) |
| **mortar** | 100 (71) | 100 (79) | — | 0 (0) | 100 (75) | 13 (13) | 100 (80) | 13 (12) | 13 (11) | 13 (13) | 0 (2) | 0 (0) | 25 (14) | 0 (0) | 75 (59) | 75 (15) | 6 (12) | 6 (21) | 50 (100) | 0 (15) | 94 (39) |
| **SF** | 88 (28) | 100 (90) | 100 (59) | — | 100 (51) | 50 (20) | 100 (93) | 38 (16) | 0 (0) | 0 (0) | 0 (0) | 0 (0) | 88 (65) | 0 (0) | 100 (97) | 100 (100) | 75 (28) | 0 (53) | 50 (100) | 0 (3) | 100 (73) |
| **militia** | 0 (0) | 100 (82) | 0 (0) | 0 (0) | — | 0 (0) | 100 (83) | 13 (7) | 0 (0) | 0 (0) | 0 (0) | 0 (0) | 94 (61) | 0 (1) | 100 (87) | 100 (79) | 0 (22) | 0 (51) | 50 (100) | 0 (14) | 100 (69) |
| **tech** | 100 (74) | 0 (0) | 88 (50) | 50 (17) | 100 (55) | — | 100 (83) | 0 (1) | 0 (1) | 0 (0) | 0 (0) | 0 (0) | 0 (0) | 0 (0) | 88 (78) | 88 (74) | 0 (0) | 0 (12) | 50 (100) | 0 (1) | 100 (30) |
| **buggy** | 0 (0) | 0 (0) | 0 (0) | 0 (0) | 0 (0) | 0 (3) | — | 0 (2) | 0 (2) | 0 (2) | 0 (1) | 0 (4) | 0 (3) | 0 (0) | 88 (47) | 88 (72) | 0 (0) | 0 (25) | 50 (100) | 0 (2) | 13 (3) |
| **a.car** | 100 (68) | 0 (0) | 88 (62) | 63 (32) | 88 (44) | 100 (65) | 100 (83) | — | 0 (1) | 0 (1) | 0 (1) | 0 (2) | 0 (1) | 0 (0) | 100 (89) | 88 (80) | 13 (13) | 6 (40) | 50 (100) | 0 (5) | 100 (33) |
| **IFV** | 100 (100) | 0 (0) | 88 (63) | 100 (82) | 100 (100) | 100 (100) | 100 (91) | 100 (89) | — | 100 (59) | 0 (0) | 0 (0) | 0 (0) | 88 (41) | 100 (97) | 88 (88) | 88 (36) | 0 (15) | 50 (100) | 0 (0) | 100 (20) |
| **carrier** | 100 (100) | 0 (0) | 88 (64) | 100 (82) | 100 (100) | 100 (100) | 100 (96) | 100 (93) | 0 (1) | — | 0 (0) | 0 (0) | 0 (1) | 13 (0) | 100 (96) | 88 (80) | 100 (58) | 0 (11) | 50 (100) | 0 (0) | 100 (46) |
| **MBT** | 100 (96) | 0 (0) | 100 (96) | 100 (97) | 100 (91) | 100 (100) | 100 (95) | 100 (90) | 100 (69) | 100 (90) | — | 0 (0) | 0 (0) | 100 (73) | 100 (99) | 88 (89) | 0 (0) | 0 (14) | 50 (100) | 0 (2) | 19 (11) |
| **auto** | 100 (100) | 0 (0) | 100 (93) | 100 (100) | 100 (100) | 100 (100) | 100 (93) | 100 (88) | 100 (80) | 100 (97) | 100 (67) | — | 0 (0) | 88 (78) | 100 (93) | 100 (85) | 0 (0) | 0 (33) | 50 (100) | 0 (4) | 44 (11) |
| **fgun** | 0 (3) | 0 (0) | 75 (38) | 13 (2) | 6 (7) | 100 (93) | 100 (97) | 100 (98) | 100 (77) | 100 (93) | 100 (55) | 100 (60) | — | 94 (37) | 100 (98) | 100 (87) | 6 (12) | 6 (21) | 50 (100) | 0 (13) | 6 (7) |
| **SPG** | 100 (100) | 75 (24) | 100 (88) | 100 (82) | 100 (100) | 100 (100) | 100 (97) | 100 (100) | 13 (13) | 88 (32) | 0 (0) | 13 (4) | 6 (0) | — | 100 (94) | 100 (88) | 6 (12) | 0 (4) | 50 (100) | 0 (4) | 0 (4) |
| **AA** | 0 (0) | 0 (0) | 25 (24) | 0 (0) | 0 (4) | 13 (13) | 13 (16) | 0 (0) | 0 (0) | 0 (0) | 0 (0) | 0 (0) | 0 (0) | 0 (0) | — | 0 (3) | 100 (42) | 100 (100) | 100 (100) | 88 (17) | 88 (22) |
| **HIMARS** | 0 (0) | 0 (0) | 25 (7) | 0 (0) | 0 (0) | 13 (13) | 13 (13) | 13 (13) | 13 (13) | 13 (13) | 13 (13) | 0 (0) | 0 (0) | 0 (0) | 100 (57) | — | 0 (6) | 6 (13) | 50 (100) | 0 (0) | 0 (6) |
| **heli** | 100 (100) | 100 (100) | 94 (100) | 25 (13) | 100 (100) | 100 (28) | 100 (100) | 88 (32) | 13 (5) | 0 (0) | 100 (100) | 100 (100) | 94 (100) | 94 (100) | 0 (0) | 100 (100) | — | 50 (100) | 0 (0) | 50 (100) | 50 (100) |
| **hog** | 100 (100) | 88 (100) | 94 (100) | 100 (100) | 100 (100) | 100 (100) | 100 (100) | 94 (100) | 100 (100) | 100 (100) | 100 (100) | 100 (100) | 94 (100) | 100 (100) | 0 (0) | 94 (100) | 50 (100) | — | 0 (0) | 50 (100) | 50 (100) |
| **jet** | 50 (100) | 50 (100) | 50 (100) | 50 (100) | 50 (100) | 50 (100) | 50 (100) | 50 (100) | 50 (100) | 50 (100) | 50 (100) | 50 (100) | 50 (100) | 50 (100) | 0 (0) | 50 (100) | 100 (100) | 100 (100) | — | 100 (100) | 100 (100) |
| **bomber** | 100 (100) | 100 (100) | 100 (100) | 100 (100) | 100 (100) | 100 (100) | 100 (100) | 100 (100) | 100 (100) | 100 (100) | 100 (100) | 100 (100) | 100 (100) | 100 (100) | 13 (4) | 100 (100) | 50 (100) | 50 (100) | 0 (0) | — | 50 (100) |
| **drone** | 0 (0) | 0 (6) | 6 (11) | 0 (1) | 0 (0) | 0 (0) | 88 (9) | 0 (9) | 0 (0) | 0 (0) | 81 (35) | 56 (15) | 94 (40) | 100 (70) | 13 (2) | 100 (76) | 50 (100) | 50 (100) | 0 (0) | 50 (100) | — |

### Strengths and weaknesses after round 2

| unit | strong against | weak against |
|---|---|---|
| rifle | AT, militia, buggy, fgun, AA, HIMARS, drone | mortar, SF, tech, a.car, IFV, carrier, MBT, auto, SPG, heli, hog, bomber |
| AT | tech, buggy, a.car, IFV, carrier, MBT, auto, fgun, AA, HIMARS, drone | rifle, mortar, SF, militia, SPG, heli, hog, bomber |
| mortar | rifle, AT, militia, buggy, AA, HIMARS, drone | SF, tech, a.car, IFV, carrier, MBT, auto, fgun, SPG, heli, hog, bomber |
| SF | rifle, AT, mortar, militia, buggy, fgun, AA, HIMARS, heli, drone | IFV, carrier, MBT, auto, SPG, hog, bomber |
| militia | AT, buggy, fgun, AA, HIMARS, drone | rifle, mortar, SF, tech, a.car, IFV, carrier, MBT, auto, SPG, heli, hog, bomber |
| tech | rifle, mortar, militia, buggy, AA, HIMARS, drone | AT, a.car, IFV, carrier, MBT, auto, fgun, SPG, heli, hog, bomber |
| buggy | AA, HIMARS | rifle, AT, mortar, SF, militia, tech, a.car, IFV, carrier, MBT, auto, fgun, SPG, heli, hog, bomber, drone |
| a.car | rifle, mortar, militia, tech, buggy, AA, HIMARS, drone | AT, IFV, carrier, MBT, auto, fgun, SPG, heli, hog, bomber |
| IFV | rifle, mortar, SF, militia, tech, buggy, a.car, carrier, SPG, AA, HIMARS, heli, drone | AT, MBT, auto, fgun, hog, bomber |
| carrier | rifle, mortar, SF, militia, tech, buggy, a.car, AA, HIMARS, heli, drone | AT, IFV, MBT, auto, fgun, SPG, hog, bomber |
| MBT | rifle, mortar, SF, militia, tech, buggy, a.car, IFV, carrier, SPG, AA, HIMARS | AT, auto, fgun, heli, hog, bomber, drone |
| auto | rifle, mortar, SF, militia, tech, buggy, a.car, IFV, carrier, MBT, SPG, AA, HIMARS | AT, fgun, heli, hog, bomber |
| fgun | mortar, tech, buggy, a.car, IFV, carrier, MBT, auto, SPG, AA, HIMARS | rifle, AT, SF, militia, heli, hog, bomber, drone |
| SPG | rifle, AT, mortar, SF, militia, tech, buggy, a.car, carrier, AA, HIMARS | IFV, MBT, auto, fgun, heli, hog, bomber, drone |
| AA | heli, hog, jet, bomber, drone | rifle, AT, mortar, SF, militia, tech, buggy, a.car, IFV, carrier, MBT, auto, fgun, SPG, HIMARS |
| HIMARS | AA | rifle, AT, mortar, SF, militia, tech, buggy, a.car, IFV, carrier, MBT, auto, fgun, SPG, heli, hog, bomber, drone |
| heli | rifle, AT, mortar, militia, tech, buggy, a.car, MBT, auto, fgun, SPG, HIMARS | SF, IFV, carrier, AA, jet |
| hog | rifle, AT, mortar, SF, militia, tech, buggy, a.car, IFV, carrier, MBT, auto, fgun, SPG, HIMARS | AA, jet |
| jet | heli, hog, bomber, drone | AA |
| bomber | rifle, AT, mortar, SF, militia, tech, buggy, a.car, IFV, carrier, MBT, auto, fgun, SPG, HIMARS | AA, jet |
| drone | buggy, MBT, fgun, SPG, HIMARS | rifle, AT, mortar, SF, militia, tech, a.car, IFV, carrier, AA, jet |

## Tests (round 1)
`npm test`: 711 tests, 710 pass, 0 fail, 1 skipped; load test 1/1 pass. Four tests pinned old numbers and were updated with
a comment each: AT atk 25 -> 30 (action-units-defenses), a bounced rifle volley on a tank now does 0, not the 1-damage floor
(action-bases), one flak hit on a helicopter now takes ~16 % (airwing), and the Warthog test now compares AA damage against
the bomber, since the helicopter is now the most flak-vulnerable aircraft (warthog-flight). One run had a spectator-delta
timeout under the load of parallel sims; it passes alone and in the second full run.

## Open issues
- The AT squad set-up rule (no shot on the move) was dropped: it broke against bounding overwatch. A future pass could make
  squads with `def.setup` skip the rush phase instead.
- Fixed in round 2: the autonomous tank (now loses to field guns), AT survivors against MBTs, and the client compile.
- Round 2: matches run slightly longer (median 54.5 over 20 seeds, 2 at the 75-min cap); worth a look in the next AI pass.
- Helicopters still beat rifle squads slowly (rifles keep ~15–21% at 180 s), since small arms no longer reach them.
- Duels flatter aircraft (no fuel or ammunition limits) and do not test the missile battery against structures.

## Release notes

**Gameplay**
- Counters are much sharper: the right unit for the job now clearly wins at equal cost and the wrong one clearly loses. Hover any unit to see what it is strong and weak against; the Field Guide has a new Counters page.
- Anti-armour squads still destroy every vehicle, tanks included, but they are slower and their rockets barely hurt troops. Rifles, militia, special forces, mortars and artillery now beat them.
- Mortars and artillery now shred infantry in the open, anti-armour squads included, but stay weak against vehicles that reach them, special forces and aircraft.
- Tanks crush infantry and light vehicles but lose to anti-armour squads, field guns, helicopters, Warthogs and one-way drones. Rifles and machine guns now do nothing to a tank.
- IFVs and carriers shred infantry, light vehicles and helicopters with their autocannons, but lose to tanks, anti-armour squads and field guns.
- Air defence and autocannons now bring helicopters down quickly; rifles can no longer shoot them out of the sky. Air defence vehicles are weaker against ground troops.
- Helicopters hunt tanks and vehicles, not infantry: their rockets do little to troops on foot.
- One-way drones are now a real anti-tank weapon: a flight dives through a tank's thin roof. They still fall to air defence and do little to infantry and light vehicles.
- The AI now answers an army of anti-armour squads with mortars, artillery and rifles instead of feeding it more armour.
- The autonomous tank no longer sees far on its own: it needs other units to spot for its long-range railgun, and field guns now beat it. Its railgun slug passes straight through light vehicles.
- Anti-armour launchers now outreach a tank's gun, so a squad that sees a tank first wins clearly. Against infantry and buildings their reach is unchanged.
- Infantry still have no answer to aircraft of their own: bring air defence, IFVs, carriers or fighter jets against helicopters.
