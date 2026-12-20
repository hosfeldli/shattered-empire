# Shattered Empires — the fire flipbook (flame2 lane, 2026-12-20), simulated in Blender and packed for the particle shader.
#
#   headless: "<blender.exe>" -b --factory-startup --python-exit-code 1 --python tools/blender/build_flame_flipbook.py -- <out.png> [work dir]
#
# A Mantaflow gas simulation of a small fuel fire (a flat burner at the bottom of a tall domain, vorticity for the licking
# and tearing) is baked, then every frame's flame field is projected along the view axis (an emission-only render: the sum
# of the flame density through the volume, which is what an additive billboard shows) and packed into an 8 x 8 atlas of
# 128 x 256 frames, 1024 x 2048 in all. The committed FlameAtlas.png is this script with its defaults
# (resolution 96: 48 x 48 x 96 cells, about 20 minutes on one busy desktop; higher resolutions make taller, smoother columns). The last 16 simulated frames are cross-faded into the first 16, so frame 63 flows
# into frame 0 (the shader plays each particle at its own rate and phase round the loop).
# Channels (EffectsRenderer.FlameAtlas, Billboard.shader): r heat (the projected flame, normalised, gamma'd so the
# white-hot core sits at the root), g the projected smoke-free fuel/temperature mix used as a soft outer glow, a coverage.
# Everything here is generated: no third-party content (CC0 as the rest of the project's generated media).
import bpy, sys, os, math
import numpy as np

argv = sys.argv[sys.argv.index('--') + 1:] if '--' in sys.argv else []
OUT = argv[0] if argv else os.path.join(os.getcwd(), 'FlameAtlas.png')
WORK = argv[1] if len(argv) > 1 else os.path.join(os.path.dirname(OUT), 'flame_sim')
os.makedirs(WORK, exist_ok=True)

FRAMES, CROSS, START = 64, 16, 48           # loop length, cross-fade frames, first used frame (the fire has settled)
COLS, FW, FH = 8, 128, 256
RES = int(os.environ.get('SE_FLAME_RES', '96'))
E = lambda k, v: float(os.environ.get('SE_FLAME_' + k, v))   # tuning overrides

scene = bpy.context.scene
for ob in list(scene.objects): bpy.data.objects.remove(ob, do_unlink=True)
scene.frame_start, scene.frame_end = 1, START + FRAMES + CROSS + 2
scene.render.fps = 24

# the domain: 1 wide, 1 deep, 2 tall (the billboard's .72 x 1.35 quad, with headroom for torn-off licks)
bpy.ops.mesh.primitive_cube_add(size=1, location=(0, 0, 1))
dom = bpy.context.active_object; dom.name = 'Domain'; dom.scale = (1, 1, 2)
bpy.ops.object.transform_apply(location=False, rotation=False, scale=True)
mod = dom.modifiers.new('Fluid', 'FLUID'); mod.fluid_type = 'DOMAIN'
d = mod.domain_settings
d.domain_type = 'GAS'
d.resolution_max = RES
d.use_adaptive_domain = False
d.cache_directory = WORK
d.cache_type = 'REPLAY'   # stepped frame by frame below (a background bake_all left the grids empty)
d.cache_frame_start, d.cache_frame_end = 1, scene.frame_end
d.vorticity = E('VORT', 1.6)
d.use_dissolve_smoke = True
d.dissolve_speed = 6
d.alpha, d.beta = 0.0, E('BETA', 1.6)                  # buoyancy from heat only (no smoke lift)
d.burning_rate = E('BURN', 2.0)
d.flame_smoke = 0.0
d.flame_vorticity = E('FVORT', 2.5)
d.flame_ignition = 1.25
d.flame_max_temp = 2.6
d.time_scale = 1.0

# the burner: a flat disc a little off the floor; its fuel flows in with a gentle lift and a noisy texture so the root
# breaks into separate licks instead of one smooth cone
bpy.ops.mesh.primitive_uv_sphere_add(radius=.17, location=(0, 0, .12), segments=24, ring_count=12)
src = bpy.context.active_object; src.name = 'Burner'; src.scale = (1, 1, .45)
bpy.ops.object.transform_apply(location=False, rotation=False, scale=True)
fm = src.modifiers.new('Fluid', 'FLUID'); fm.fluid_type = 'FLOW'
f = fm.flow_settings
f.flow_type = 'FIRE'
f.flow_behavior = 'INFLOW'
f.flow_source = 'MESH'
f.surface_distance = .06
f.volume_density = 1.0
f.fuel_amount = E('FUEL', 1.4)
f.temperature = 1.6
f.use_initial_velocity = True
f.velocity_normal = 0
f.velocity_coord = (0, 0, .6)
tex = bpy.data.textures.new('Burner noise', 'CLOUDS'); tex.noise_scale = E('TEXS', .18); tex.noise_depth = 2
f.use_texture = os.environ.get("SE_FLAME_TEX", "1") == "1"
f.noise_texture = tex
f.texture_map_type = 'AUTO'
f.texture_size = 1.0
f.texture_offset = 0.0

bpy.context.view_layer.objects.active = dom
for o in scene.objects: o.select_set(o is dom)
print('[se] simulating at resolution', RES, 'frames', scene.frame_end)

def projected(frame):
    d = dom.evaluated_get(bpy.context.evaluated_depsgraph_get()).modifiers['Fluid'].domain_settings   # the grids live on the evaluated domain
    flame = np.array(d.flame_grid, dtype=np.float32)
    temp = np.array(d.heat_grid, dtype=np.float32)
    rx, ry, rz = tuple(d.domain_resolution)
    if rx * ry * rz != flame.size:   # the domain is 1 x 1 x 2: n x n x 2n cells
        n = round((flame.size / 2) ** (1 / 3)); rx, ry, rz = n, n, 2 * n
    if temp.size != flame.size: temp = flame
    if frame == START: print('[se] grid', rx, ry, rz, 'flame max', float(flame.max()), 'temp max', float(temp.max()))
    flame = flame.reshape(rz, ry, rx)
    temp = temp.reshape(rz, ry, rx)
    # emission seen along the depth axis (y): the sum through the volume; the temperature mixed in at a low weight so the
    # hottest gas just above the burner reads as the core
    heat = flame.sum(axis=1) / ry
    warm = np.clip(temp, 0, None).sum(axis=1) / ry
    return heat[::-1, :], warm[::-1, :]     # rows top-down

def resize(img, w, h):
    # bilinear resize with numpy only
    sh, sw = img.shape
    ys = (np.arange(h) + .5) * sh / h - .5; xs = (np.arange(w) + .5) * sw / w - .5
    y0 = np.clip(np.floor(ys).astype(int), 0, sh - 1); y1 = np.clip(y0 + 1, 0, sh - 1); fy = np.clip(ys - y0, 0, 1)[:, None]
    x0 = np.clip(np.floor(xs).astype(int), 0, sw - 1); x1 = np.clip(x0 + 1, 0, sw - 1); fx = np.clip(xs - x0, 0, 1)[None, :]
    a = img[y0][:, x0] * (1 - fx) + img[y0][:, x1] * fx
    b = img[y1][:, x0] * (1 - fx) + img[y1][:, x1] * fx
    return a * (1 - fy) + b * fy

raw = []
for fr in range(1, START + FRAMES + CROSS):
    scene.frame_set(fr)   # REPLAY: each step simulates the next frame
    if fr < START: continue
    h, w = projected(fr)
    raw.append((resize(h, FW, FH), resize(w, FW, FH)))
# normalisation over the whole loop (a robust peak, so one hot frame does not dim the rest)
peak = np.percentile(np.stack([r[0] for r in raw]), 99.7) or 1.0
wpeak = np.percentile(np.stack([r[1] for r in raw]), 99.5) or 1.0
frames = []
for k in range(FRAMES):
    h, w = raw[k]
    if k < CROSS:   # the tail fades into the head: frame 63 -> 0 continues the simulation
        t = (k + .5) / CROSS
        th, tw = raw[FRAMES + k]
        h = th * (1 - t) + h * t; w = tw * (1 - t) + w * t
    frames.append((h / peak, w / wpeak))

atlas = np.zeros((FH * (FRAMES // COLS), FW * COLS, 4), dtype=np.float32)
xx = (np.arange(FW) + .5) / FW
edge_x = np.clip(np.minimum(xx, 1 - xx) / .06, 0, 1)[None, :]
yy = (np.arange(FH) + .5) / FH
edge_y = np.clip(np.minimum(yy, 1 - yy) / .03, 0, 1)[:, None]
for k, (h, w) in enumerate(frames):
    h = np.clip(h, 0, 1.5); w = np.clip(w, 0, 1.5)
    cover = np.clip(h * 1.8, 0, 1) ** .8 * edge_x * edge_y             # the visible tongue
    heat = np.clip(h, 0, 1) ** .7 * edge_x * edge_y                     # white-hot where the flame is thick
    glow = np.clip(w, 0, 1) ** 1.2 * edge_x * edge_y                    # the hot air around it (soft halo)
    r, c = k // COLS, k % COLS
    # Blender images are bottom-up: row 0 of the atlas (frames 0-7) goes at the bottom, as the shader's uv expects
    oy = r * FH
    atlas[oy:oy + FH, c * FW:(c + 1) * FW, 0] = heat[::-1, :]
    atlas[oy:oy + FH, c * FW:(c + 1) * FW, 1] = glow[::-1, :]
    atlas[oy:oy + FH, c * FW:(c + 1) * FW, 3] = cover[::-1, :]

img = bpy.data.images.new('FlameAtlas', FW * COLS, FH * (FRAMES // COLS), alpha=True, float_buffer=False)
img.colorspace_settings.name = 'Non-Color'
img.pixels.foreach_set(atlas.ravel())
img.filepath_raw = os.path.abspath(OUT)
img.file_format = 'PNG'
img.save()
print('[se] wrote', OUT, atlas.shape, 'peak', float(peak), 'warm peak', float(wpeak))
