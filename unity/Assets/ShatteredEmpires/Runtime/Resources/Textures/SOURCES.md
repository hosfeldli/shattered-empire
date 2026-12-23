# Surface assets

`GroundGrass.jpg` and `GroundGrassNormal.jpg`: unmodified Color and NormalGL maps from
**Grass 001**, ambientCG, 2K JPG release. [Asset](https://ambientcg.com/a/Grass001),
[CC0 1.0 license](https://docs.ambientcg.com/license/). Renamed for Unity resource loading.
The maps are imported with mipmaps and anisotropic filtering; the normal is imported as a normal map.

`TerrainAtlas.png` and `ArchitectureAtlas.png`: generated with the built-in imagegen tool.
Prompts, intended materials and provenance are recorded in `docs/WORLD_VISUAL_PASS.md`.
Grass now uses the separate ambientCG material; the atlas supplies earth, limestone and aggregate.
# Foliage branch cutouts

`FoliageBranches.png`: **Leafy tree/plant branch**, qubodup, based on a source photograph by titus.
CC0 1.0. [Source and license](https://opengameart.org/content/leafy-treeplant-branch).
The original masked PNG is retained. Unity imports it at up to 1024 pixels with alpha-coverage
preserving mipmaps. It supplies many small photographed leaves per twig on branching 3D trees;
the same alpha cutoff is applied in visible, depth and shadow rendering.

## Ground and military material pass — 12 November 2026

All new maps are original unmodified 1K JPEG files from ambientCG, under
[CC0 1.0](https://docs.ambientcg.com/license/):

- `GroundEarth.jpg` / `GroundEarthNormal.jpg`: Color and NormalGL maps of
  [Ground 037](https://ambientcg.com/view?id=Ground037), a photographed woodland floor.
- `UnitFabric.jpg` / `UnitFabricRoughness.jpg`: Color and Roughness maps of
  [Fabric 061](https://ambientcg.com/view?id=Fabric061).
- `UnitArmor.jpg` / `UnitArmorRoughness.jpg`: Color and Roughness maps of
  [Metal 032](https://ambientcg.com/view?id=Metal032). Used as restrained surface detail
  beneath faction paint, with low gloss; not as shiny bare-metal vehicle bodies.

`material-sources.json` records download URLs, file names and SHA-256 checksums.
`tools/prepare-surface-materials.cjs` reproduces the copies. Unity applies mipmaps,
anisotropic filtering and platform texture compression. Normal and roughness maps
are imported in linear space. No downloaded ZIP or unused full material library is shipped.

## Fire flipbook — flame2 lane, 20 December 2026

`FlameAtlas.png`: an 8 x 8 flipbook of 128 x 256 frames (1024 x 2048), generated for this project by
`tools/blender/build_flame_flipbook.py`: a Mantaflow fire simulation in Blender 5.3 (resolution 96, vorticity 1.6,
flame vorticity 2.5, burning rate 2.0), each frame's flame field summed through the volume, normalised and packed;
the last 16 frames cross-fade into the first so it loops. Channels: r heat, g hot-air halo, a coverage; imported as a
linear (non-colour) texture. Original work, no third-party content; same terms as the rest of the project's generated media.

`ExplosionAtlas.png` and `ExplosionHeat.png` (explosions lane, 22 December 2026): an 8 x 8 flipbook of one ground
blast (1024 x 1024 at 128 px a frame, and a 512 x 512 heat atlas), generated for this project by
`tools/blender/build_explosion_flipbook.py`: a Mantaflow smoke-and-fire simulation in Blender 5.3 (resolution 64, a
charge that emits once and bursts outward, vorticity 1.4), each frame composited through the volume by the script.
The atlas holds six-way lighting (r lit from the right, g from the left, b from above, a coverage); the heat atlas
holds the fire's temperature. Each played frame is cropped to a window that grows with the blast. Both are imported
as linear (non-colour) textures. Original work, no third-party content; same terms as the rest of the project's
generated media. Without them the client bakes a small procedural fallback (EffectsRenderer.Explosions).
