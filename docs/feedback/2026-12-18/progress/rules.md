# Lane: rules (combat rules, balance and unit roles)

Branch `fb/rules`, worktree `D:/Projects/se_scratch/fb/rules`. Items in the order assigned: R17, R26, R45, R46, R19,
R24, R31, R42, R30 + R39, R29. Nothing was compiled, tested or run (lane rule); `node --check` only.

## R17: trenches can't be destroyed (done)
- `server/sim/fieldworks.js`: `damageFieldworks` is a no-op (kept as an export); the crew repair loop and the weathering
  of abandoned finished works are gone; a finished segment with hp != 100 (old save) is restored to 100. Unfunded plans
  still lapse; city growth and the owner's elimination still remove segments (not destruction by combat).
- `server/sim/combat.js`: the HE wear call is removed (legacy ruleset).
- `server/sim/actionCombat.js`: the strategic-blast trench wear (`strategicGround`) and the per-shell wear in
  `resolveProjectiles` are removed; `TRENCH.wear` deleted. Troop protection rules (`TRENCH.*` cover) untouched, so
  blasts still hurt the troops inside.
- Client `Runtime/Battlefields/TrenchRenderer.cs`: `curDamage` is always 0 (no caved-in arms, knocked-off bags, tilted
  revetments) and `Hp` no longer feeds the rebuild hash. The `Hp` protocol field is still sent (always 100); no protocol change.
- `test/fieldworks.test.js`: the "degrades the trench" assertion now asserts the trench is untouched.
- Verify: `node --test test/fieldworks.test.js`; in Play Mode shell a finished trench line with mortars/artillery and a
  nuke: troops inside take losses, the trench mesh stays intact and never disappears.

## Release notes
### Gameplay
- Trenches can no longer be destroyed. Shelling, bombs and even nuclear strikes still hurt the troops inside, but the
  works themselves stay put for the rest of the match.
