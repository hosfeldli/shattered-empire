# Shattered Empires — the explosion flipbook (explosions lane, 2026-12-22), simulated in Blender and packed for the particle shader.
#
#   headless: "<blender.exe>" -b --factory-startup --python-exit-code 1 --python tools/blender/build_explosion_flipbook.py -- <out dir> [work dir]
#
# A Mantaflow gas simulation of a ground burst: a small, squat charge of fuel and smoke on the floor of a cubic domain
# (a GEOMETRY flow, so it emits once), thrown outward hard by its initial velocity and then left to burn, roll and rise, so the fireball blooms, turns over
# into a rising, cooling plume and ends as rolling smoke. Every frame is rendered by numpy straight from the voxel grids
# (no render engine, so the result is the same on any machine) and packed into two atlases of 8 x 8 frames that play
# once through a particle's life (more frames early, where the fireball changes fastest). Each frame is cropped to a window
# that grows with the blast (.24 of the domain at the first frame, all of it at the last, bottom-anchored), so a young
# fireball keeps its detail; the shader grows the quad by the same window:
#
#   ExplosionAtlas.png  1024 x 1024, 128 px frames: six-way style lighting of the smoke, unpremultiplied:
#                       r lit from screen right (+x), g lit from the left (-x), b lit from above, a coverage (1 - transmittance)
#   ExplosionHeat.png   512 x 512, 64 px frames (grey): the fire's emission seen through the smoke in front of it
#
# The shader (Billboard.shader, kind 5) blends r/g/b by the sun's direction in the particle's screen frame, adds the heat
# through a blackbody ramp, and fades the coverage. Frame k sits at column k % 8, row k / 8 counted from the TOP of the
# image (the shader flips v). The charge sits at the bottom centre of each frame (the billboard's pivot is the ground).
# Everything here is generated (no third-party content; CC0 as the rest of the project's generated media).
import bpy, sys, os, math
import numpy as np

argv = sys.argv[sys.argv.index('--') + 1:] if '--' in sys.argv else []
OUT = argv[0] if argv else os.getcwd()
WORK = argv[1] if len(argv) > 1 else os.path.join(OUT, 'explosion_sim')
os.makedirs(OUT, exist_ok=True); os.makedirs(WORK, exist_ok=True)

RES = int(os.environ.get('SE_EXP_RES', '64'))    # the committed atlases: 64
SIM = int(os.environ.get('SE_EXP_FRAMES', '56'))      # simulated frames (24 fps)
COLS, FRAMES, FW, HW = 8, 64, 128, 64
E = lambda k, v: float(os.environ.get('SE_EXP_' + k, v))

# headless with --factory-startup only: the default scene, emptied (never run this in a live Blender)
scene = bpy.context.scene
for ob in list(bpy.data.objects): bpy.data.objects.remove(ob, do_unlink=True)
scene.frame_start, scene.frame_end = 1, SIM + 1
scene.render.fps = 24

def add_cube(name, size, loc, scale=(1, 1, 1)):
    bpy.ops.mesh.primitive_cube_add(size=size, location=loc)
    ob = bpy.context.active_object; ob.name = name; ob.scale = scale
    bpy.ops.object.transform_apply(location=False, rotation=False, scale=True)
    return ob

def add_sphere(name, r, loc, scale=(1, 1, 1)):
    bpy.ops.mesh.primitive_uv_sphere_add(radius=r, location=loc, segments=24, ring_count=12)
    ob = bpy.context.active_object; ob.name = name; ob.scale = scale
    bpy.ops.object.transform_apply(location=False, rotation=False, scale=True)
    return ob

# the domain: a 1 m cube standing on the floor (z 0..1)
dom = add_cube('Domain', 1.0, (0, 0, .5))
mod = dom.modifiers.new('Fluid', 'FLUID'); mod.fluid_type = 'DOMAIN'
d = mod.domain_settings
d.domain_type = 'GAS'
d.resolution_max = RES
d.use_adaptive_domain = False
d.cache_directory = WORK
d.cache_type = 'REPLAY'
d.cache_frame_start, d.cache_frame_end = 1, SIM + 1
d.vorticity = E('VORT', 1.4)
d.use_dissolve_smoke = True
d.dissolve_speed = int(E('DISSOLVE', 90))   # slow: the plume should still be there at the end
d.use_dissolve_smoke_log = True
d.alpha, d.beta = E('ALPHA', 0.0), E('BETA', 1.0)     # heat lifts it; the smoke itself is a little heavy (it spreads, then rises)
d.burning_rate = E('BURN', .55)
d.flame_smoke = E('FSMOKE', 3.0)
d.flame_vorticity = E('FVORT', 1.6)
d.flame_ignition = 1.1
d.flame_max_temp = 3.0
d.time_scale = E('TSCALE', .75)
# the ground is a wall; the sides and the top are open, so the smoke leaves the frame instead of piling against it
for side, wall in (('bottom', True), ('top', False), ('front', False), ('back', False), ('left', False), ('right', False)):
    try: setattr(d, 'use_collision_border_' + side, wall)
    except Exception as ex: print('[se] border', side, ex)

# the charge: a squashed, lumpy sphere half in the ground, blowing fuel and smoke outward and up for its first frames
src = add_sphere('Charge', E('CHARGE', .06), (0, 0, .045), (1, 1, .85))
fm = src.modifiers.new('Fluid', 'FLUID'); fm.fluid_type = 'FLOW'
f = fm.flow_settings
f.flow_type = 'BOTH'
f.flow_behavior = 'GEOMETRY'   # the charge: all its fuel and smoke at once, on the first frame
f.flow_source = 'MESH'
f.surface_distance = 1.5
f.volume_density = 1.0
f.density = 1.0
f.fuel_amount = E('FUEL', 2.0)
f.temperature = E('TEMP', 2.6)
f.smoke_color = (.12, .11, .10)
f.use_initial_velocity = True
f.velocity_normal = E('BURST', 3.0)
f.velocity_coord = (0, 0, E('LIFT', .35))
tex = bpy.data.textures.new('Charge noise', 'CLOUDS'); tex.noise_scale = .12; tex.noise_depth = 2
f.use_texture = True
f.noise_texture = tex
f.texture_map_type = 'AUTO'
bpy.context.view_layer.objects.active = dom
for o in scene.objects: o.select_set(o is dom)
print('[se] simulating at resolution', RES, 'frames', SIM, flush=True)

def grids():
    dd = dom.evaluated_get(bpy.context.evaluated_depsgraph_get()).modifiers['Fluid'].domain_settings
    dens = np.array(dd.density_grid, dtype=np.float32)
    flame = np.array(dd.flame_grid, dtype=np.float32)
    rx, ry, rz = tuple(dd.domain_resolution)
    if rx * ry * rz != dens.size:
        n = round(dens.size ** (1 / 3)); rx = ry = rz = n
    if flame.size != dens.size: flame = np.zeros_like(dens)
    return dens.reshape(rz, ry, rx), flame.reshape(rz, ry, rx)

KD, KE = E('KD', 110.0), E('KE', 9.0)   # extinction and emission per unit density per domain length

def render(dens, flame):
    """Front-to-back along +y (the camera at -y looking at the domain, z up, x right). Returns right, left, top lighting
    (unpremultiplied), coverage and emission, all rows top-down, columns left to right."""
    rz, ry, rx = dens.shape
    step = 1.0 / ry
    sigma = np.clip(dens, 0, None) * KD
    tau = sigma * step
    # light reaching each voxel from +x, -x and +z (above): transmittance through the smoke between it and that side
    def toward(axis, positive):
        # the optical depth from each voxel's centre out to the lit side of the domain
        c = (np.flip(np.cumsum(np.flip(tau, axis), axis), axis) if positive else np.cumsum(tau, axis)) - tau * .5
        return np.exp(-c)
    l_right, l_left, l_top = toward(2, True), toward(2, False), toward(0, True)   # +z: from above
    alpha_v = 1 - np.exp(-tau)
    t_view = np.cumprod(np.concatenate([np.ones_like(alpha_v[:, :1, :]), 1 - alpha_v[:, :-1, :]], axis=1), axis=1)
    w = t_view * alpha_v
    cov = w.sum(axis=1)
    lit = [ (w * l).sum(axis=1) for l in (l_right, l_left, l_top) ]
    emit = (t_view * np.clip(flame, 0, None) * step * KE).sum(axis=1)
    safe = np.maximum(cov, 1e-4)
    lit = [ np.where(cov > 1e-3, l / safe, 1.0) for l in lit ]
    flipz = lambda img: img[::-1, :]   # rows top-down (the grid's z runs up)
    return [flipz(l) for l in lit], flipz(cov), flipz(emit)

def resize(img, w, h, rect=(0, 1, 0, 1)):
    """Bilinear resample of the source window rect = (x0, x1, y0, y1), fractions of the image (rows top-down), to w x h."""
    sh, sw = img.shape
    x0, x1, y0, y1 = rect
    ys = y0 * sh + (np.arange(h) + .5) * (y1 - y0) * sh / h - .5; xs = x0 * sw + (np.arange(w) + .5) * (x1 - x0) * sw / w - .5
    y0 = np.clip(np.floor(ys).astype(int), 0, sh - 1); y1 = np.clip(y0 + 1, 0, sh - 1); fy = np.clip(ys - y0, 0, 1)[:, None]
    x0 = np.clip(np.floor(xs).astype(int), 0, sw - 1); x1 = np.clip(x0 + 1, 0, sw - 1); fx = np.clip(xs - x0, 0, 1)[None, :]
    a = img[y0][:, x0] * (1 - fx) + img[y0][:, x1] * fx
    b = img[y1][:, x0] * (1 - fx) + img[y1][:, x1] * fx
    return a * (1 - fy) + b * fy

# which simulated frame each atlas frame shows: denser early, where the fireball changes fastest
pick = [int(round(1 + (SIM - 1) * (k / (FRAMES - 1)) ** 1.45)) for k in range(FRAMES)]   # (a short test run repeats frames)
want = set(pick)
frames = {}
for fr in range(1, SIM + 1):
    scene.frame_set(fr)
    if fr % 10 == 0: print("[se] simulated", fr, flush=True)
    if fr not in want: continue
    dens, flame = grids()
    if fr == pick[len(pick) // 2]: print('[se] frame', fr, 'grid', dens.shape, 'density max', float(dens.max()), 'flame max', float(flame.max()))
    frames[fr] = render(dens, flame)

emits = np.stack([frames[p][2] for p in pick])
peak = float(np.percentile(emits[emits > 1e-4], 99.9)) if (emits > 1e-4).any() else 1.0
print('[se] emission peak', peak)

atlas = np.zeros((FW * 8, FW * 8, 4), dtype=np.float32)
heat = np.zeros((HW * 8, HW * 8), dtype=np.float32)
xx = (np.arange(FW) + .5) / FW
edge = np.clip(np.minimum(xx, 1 - xx) / .05, 0, 1)
edge2 = edge[None, :] * np.clip(((np.arange(FW) + .5) / FW) / .05, 0, 1)[:, None]   # fade the sides and the top (rows top-down), not the ground
# Each frame shows a window of the domain that grows with the blast (bottom-anchored, centred): the young fireball fills its
# frame at full resolution instead of a corner of it. The shader scales the quad by the same curve (Billboard.shader BlastScale).
def window(k): return .24 + .76 * (k / (FRAMES - 1)) ** .85
for k, p in enumerate(pick):
    (lr, ll, lt), cov, emit = frames[p]
    r, c = k // COLS, k % COLS
    s = window(k); rect = (.5 - s / 2, .5 + s / 2, 1 - s, 1)
    tile = np.stack([resize(lr, FW, FW, rect), resize(ll, FW, FW, rect), resize(lt, FW, FW, rect), np.clip(resize(cov, FW, FW, rect), 0, 1) * edge2], -1)
    atlas[r * FW:(r + 1) * FW, c * FW:(c + 1) * FW] = np.clip(tile, 0, 1)
    he = np.clip(resize(emit, HW, HW, rect) / peak, 0, 1.0) ** E('HEATGAMMA', 1.4)
    hx = (np.arange(HW) + .5) / HW; he *= (np.clip(np.minimum(hx, 1 - hx) / .05, 0, 1)[None, :])
    heat[r * HW:(r + 1) * HW, c * HW:(c + 1) * HW] = he

def save(name, data, w, h, channels):
    img = bpy.data.images.new(name, w, h, alpha=channels == 4, float_buffer=False)
    img.colorspace_settings.name = 'Non-Color'
    px = data if channels == 4 else np.stack([data, data, data, np.ones_like(data)], -1)
    img.pixels.foreach_set(px[::-1].ravel())   # Blender images are bottom-up; the atlas rows are top-down
    img.filepath_raw = os.path.join(OUT, name + '.png')
    img.file_format = 'PNG'
    if channels == 1: img.alpha_mode = 'NONE'
    img.save()
    print('[se] wrote', img.filepath_raw, w, h)

save('ExplosionAtlas', atlas, FW * 8, FW * 8, 4)
save('ExplosionHeat', heat, HW * 8, HW * 8, 1)
print('[se] frames', pick)
