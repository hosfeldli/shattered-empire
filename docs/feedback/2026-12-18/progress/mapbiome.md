# mapbiome: choose any map's biome and season (for 0.14.0)

Lane `fb/artaudit` (the world and art agent). The user's request: "Allow any map to have the season/biome set."

## Design

Every map can now have its look chosen: catalog maps, authored maps, Blight lane maps, map-builder sketches and generated maps. The choice is a match option `look` holding `{ biome?, season? }`. Leaving a value out, or setting it to "Map default", keeps the map's own look.

### What an override changes: the look only

The override replaces `biome` and `season` in the client's `defs.MAP_STYLE`. That covers:
- the ground palette;
- tree species and colours, and the season's leaves, frost and bare birches;
- lying snow;
- the colour grading and the day-night presets per biome.

It does not change:
- the terrain layout, heights, water, rivers or lakes;
- sites, lanes, roads or the terrain classes;
- movement, vision or the economy.

The terrain is built in the World constructor before the look is read. On the server, nothing apart from that one `MAP_STYLE` line reads the biome for gameplay. `test/map-look.test.js` checks this on all 25 catalog maps.

### Generated and sketch maps

These keep their generation Biome (layout, biome, water, relief under "Generation"). That control does shape the terrain: it biases moisture and temperature, so it changes forest and marsh. The new "Map look" control sits on top of it and changes only the look.

### Seasons

Season is its own control: summer, autumn, winter, spring.
- **A biome override brings its own season:** winter for boreal tundra, summer for the others. A season the map set for itself is kept.
- **A season override always wins.** For example, an autumn biome in winter shows autumn ground with frosted, bare trees.

### Where it is chosen

| Place | Behaviour |
|---|---|
| New Skirmish and Watch AI (same screen) | A "Map look" block under Battlefield, for any map. |
| Lobby | The host's "Map look" block in the battlefield panel. The server keeps it in the room and sends it to every client. Everyone else sees "Look: Autumn · Winter" in the rules summary line. |

### Saved with the match

`persist.js` saves `look` beside `mapGen` and `rules`, and a restore passes it back to the constructor. Restore, rejoin and replays therefore show the same look. Rejoin and spectators get `MAP_STYLE` in the welcome.

### Map preview

The menu's map preview is not tinted by the look. It draws terrain-class colours (water, land, hills, mountains, roads) that never depended on the biome. Tinting it would mean threading the look into the MapPicker texture build, so it was left out.

### Not touched

The foliage agent owns the trees, grass and shrubs. This change only chooses which biome or season set a map uses.

## Files

**Server**
- `server/sim/sketchMaps.js`: `LOOK_CHOICES`, `parseLook` (validates; drops 'default'), `applyLook`.
- `server/sim/actionGame.js`: `this.look`, and `MAP_STYLE` built with `applyLook`.
- `server/sim/persist.js`: saves `look`.
- `server/matches.js`:
  - create: `opts.look`;
  - lobby: `options` takes `look`, with `null` clearing it, validated before anything changes;
  - the room's `look`, and `workerData.look`;
  - a sandbox (dev captures) now accepts a catalog map id, so a catalog map can be captured in any look. 'custom' still needs a lobby.

**Client**
- `UI/MainMenu.Look.cs`: the "Map look" rows, and `LookSummary`.
- `UI/MainMenu.cs`: the skirmish and lobby blocks, the lobby refresh and the summary.
- `UI/GameActions.cs`: `CampaignOptions.Look`.
- `Social/MatchRoom.cs`: `MatchRoom.Look`.
- `App/GameBootstrap.cs`:
  - sends `look`;
  - capture options `-map-id <catalog id>`, `-look-biome` and `-look-season`.

**Tests**
- `test/map-look.test.js`: 27 tests.
  - Two unit tests: `parseLook` (accepts, drops defaults, rejects unknown ids) and `applyLook` (seasons).
  - One test per catalog map. It loads the map without a look, with each of the five biomes, and with a season-only look. It checks that `MAP_STYLE` follows the choice and that the ground, water, sites, roads and scenario match the map's own exactly. It also saves and restores a match with a look.

## Verification

**Tests**
- `node --test test/map-look.test.js`: 27/27 pass. All 25 catalog maps load with each of the 5 biomes and a season-only look, with identical gameplay.
- `npm test`: 872 tests, 871 pass, 0 fail, 1 skipped.

**Captures** (release player, `D:/Projects/se_scratch/fb/artaudit_shots/`):
- Fjordmark (`-map-id fjordmark`), in `w2/fjord_temperate`, `w2/fjord_autumn` and `w2/fjord_boreal`:
  - temperate summer: green fields and broadleaf woods;
  - autumn: russet and yellow trees on warmer ground;
  - boreal winter: snow and spruce.
  The coast, roads and base are the same in all three.
- Blight map Hollow Vale (`-map-id hollow_vale -objective horde`), in `w3/hollow_default` (its own green look) and `w3/hollow_autumn` (`-look-biome autumn -look-season autumn`). The same terrain in two looks.

**Found while capturing.** No Blight match finished its welcome. The server sends `DAY_CYCLE: null` there, and the client's `ReadDayCycle` threw on it, so the map look (`SetMapStyle`), the HUD and the descent were skipped. This is fixed in `GameBootstrap.DayNight.cs` (see worldart.md section 6). It came in with the day-night cycle and is not in a release.

## Release notes

- Any map can now have its look chosen: catalog maps, Blight maps, your own sketches and generated worlds. Pick a biome (temperate, autumn, boreal tundra, wetland or highland) and a season (summer, autumn, winter or spring) in New Skirmish, Watch AI or the lobby, where the host chooses for everyone. "Map default" keeps the map's own look.
- The look changes only how the map looks: ground colours, trees and their seasons, snow and the light. The ground, water, bases, lanes and gameplay stay exactly as the map was designed.
- The chosen look is saved with the match, so a restored save or a rejoin looks the same.
