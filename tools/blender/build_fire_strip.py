# Shattered Empires — baked fire for combat zoom (fb/firelook, 2026-12-30): a burning front strip (and, later, a torching
# crown), simulated in Mantaflow and seen from the game's own camera pitch.
#
#   headless: "<blender.exe>" -b --factory-startup --python-exit-code 1 --python tools/blender/build_fire_strip.py -- \
#             <out dir> <name> [work dir]
#   env: SE_FS_SEED (variant), SE_FS_RES (base resolution along the strip, default 112), SE_FS_NOISE (upres, default 2),
#        SE_FS_TEST=1 (a short run that writes preview frames only), SE_FS_PITCH (degrees down, default 45)
#
# Why: the procedural volume failed three rounds at combat zoom (separate orange smears with a sideways grain, no foot). Every
# shipped game takes the fire's shape from a simulation; this bakes one for exactly our view.
#
# The sim: a line burner about 3 x as long as its flames are tall (a row of overlapping, uneven fuel beds with a noisy fuel
# texture, so the foot is ragged and the heights differ), a light wind leaning the flames back and a little sideways, flame
# smoke on so soot leaves the tips. Real scale (metres, 24 fps), so the tempo is a real fire's.
# The view: every frame is projected along the game camera's ray (orthographic, pitched SE_FS_PITCH down, looking across the
# strip), front to back through the smoke: r = the flame light reaching the eye (premultiplied by the smoke in front of it),
# sqrt-encoded; g = the smoke's opacity; b = the flame's own coverage; a = 1 (kept opaque so no tool pre-multiplies the
# colour away). Colour comes from a ramp in the game's shader, so day, night and zone tint stay the game's.
# The loop: 64 frames, the last CROSS cross-faded into the frames before the start, so frame 63 runs on into frame 0.
# Motion: optical flow between consecutive frames (pyramidal Lucas-Kanade, as build_flame_flow.py) at a quarter size, so the
# shader slides between frames instead of cross-dissolving.
# Output: <name>Atlas.png (8 x 8 frames of FW x FH, frame k at column k % 8, row k / 8 from the BOTTOM) and <name>Flow.png
# (8 x 8 of FW/4 x FH/4; r, g the flow k -> k+1 in frame uv, .5 + d / (2 RANGE); b trust).
# Everything here is generated: no third-party content.
import bpy, sys, os, math, time
import numpy as np

argv = sys.argv[sys.argv.index('--') + 1:] if '--' in sys.argv else []
OUTDIR = argv[0] if argv else os.getcwd()
NAME = argv[1] if len(argv) > 1 else 'FireStripA'
WORK = argv[2] if len(argv) > 2 else os.path.join(OUTDIR, NAME + '_sim')
os.makedirs(WORK, exist_ok=True); os.makedirs(OUTDIR, exist_ok=True)
SEED = int(os.environ.get('SE_FS_SEED', '1'))
RES = int(os.environ.get('SE_FS_RES', '112'))
NOISE = int(os.environ.get('SE_FS_NOISE', '2'))
TEST = os.environ.get('SE_FS_TEST', '0') == '1'
PITCH = math.radians(float(os.environ.get('SE_FS_PITCH', '45')))
E = lambda k, v: float(os.environ.get('SE_FS_' + k, v))
rng = np.random.default_rng(SEED)

FRAMES, CROSS = 64, 12
START = int(E('START', 56))                  # the first loop frame: the front has settled
COLS, FW, FH = 8, 768, 288
RANGE = .08                                  # the largest flow stored, in frame uv
L = 4.5                                      # strip length (m); flames ~1.5 m
X0, X1, Y0, Y1, Z0, Z1 = -2.9, 2.9, -1.1, 1.7, 0.0, 3.4   # domain (m): x along the strip, y away from the camera, z up
FX0, FX1 = -2.55, 2.55                       # the frame's horizontal extent (m)
UP0 = -.14                                   # the frame's bottom on the screen-up axis (m); its top follows from the aspect
UP1 = UP0 + (FX1 - FX0) * FH / FW

scene = bpy.context.scene
for ob in list(scene.objects): bpy.data.objects.remove(ob, do_unlink=True)
LAST = START + FRAMES + CROSS + 1
if TEST: LAST = min(LAST, int(E('TESTLAST', 70)))
scene.frame_start, scene.frame_end = 1, LAST
scene.render.fps = 24

bpy.ops.mesh.primitive_cube_add(size=1, location=((X0 + X1) / 2, (Y0 + Y1) / 2, (Z0 + Z1) / 2))
dom = bpy.context.active_object; dom.name = 'Domain'; dom.scale = (X1 - X0, Y1 - Y0, Z1 - Z0)
bpy.ops.object.transform_apply(location=False, rotation=False, scale=True)
mod = dom.modifiers.new('Fluid', 'FLUID'); mod.fluid_type = 'DOMAIN'
d = mod.domain_settings
d.domain_type = 'GAS'
d.resolution_max = RES
d.use_adaptive_domain = False
d.cache_directory = WORK
d.cache_type = 'REPLAY'        # stepped frame by frame below (a background bake_all left the grids empty: build_flame_flipbook.py)
d.cache_frame_start, d.cache_frame_end = 1, LAST
d.vorticity = E('VORT', .35)
d.use_dissolve_smoke = True
d.dissolve_speed = int(E('DISS', 18))
d.use_dissolve_smoke_log = True
d.alpha, d.beta = E('ALPHA', .1), E('BETA', 2.0)
d.burning_rate = E('BURN', .55)
d.flame_smoke = E('FSMOKE', 1.5)
d.flame_vorticity = E('FVORT', 2.0)
d.flame_ignition = 1.25
d.flame_max_temp = 2.4
d.time_scale = 1.0
try:
    d.use_noise = NOISE > 1
    if NOISE > 1:
        d.noise_scale = NOISE
        d.noise_strength = E('NSTR', 1.6)
        d.noise_pos_scale = E('NPOS', 2.0)
        d.noise_time_anim = E('NTIME', .1)
except Exception as ex:
    print('[se] noise not set:', ex); NOISE = 1

# the fuel bed: overlapping low mounds of uneven size and fuel along the line, a noise texture on each so the foot breaks into
# separate licks; one or two weak stretches (low flame and embers, never nothing)
tex = bpy.data.textures.new('Bed noise', 'CLOUDS'); tex.noise_scale = E('TEXS', .22); tex.noise_depth = 2
n = 11
xs = np.linspace(-L / 2 + .3, L / 2 - .3, n) + rng.uniform(-.12, .12, n)
weak = set(rng.choice(n, 2, replace=False).tolist())
for i, x in enumerate(xs):
    r = rng.uniform(.24, .36)
    bpy.ops.mesh.primitive_uv_sphere_add(radius=1, location=(float(x), float(rng.uniform(-.08, .08)), .02), segments=20, ring_count=10)
    src = bpy.context.active_object; src.name = 'Bed%d' % i
    src.scale = (r * rng.uniform(1.1, 1.6), r * rng.uniform(.55, .8), r * E('BEDZ', .12))
    bpy.ops.object.transform_apply(location=False, rotation=False, scale=True)
    fm = src.modifiers.new('Fluid', 'FLUID'); fm.fluid_type = 'FLOW'
    f = fm.flow_settings
    f.flow_type = 'FIRE'
    f.flow_behavior = 'INFLOW'
    f.flow_source = 'MESH'
    f.surface_distance = .04
    f.fuel_amount = float(rng.uniform(.9, 1.5) * (.6 if i in weak else 1) * E('FUEL', 1.35))
    f.temperature = float(rng.uniform(1.0, 1.6))
    f.use_initial_velocity = True
    f.velocity_normal = 0
    f.velocity_coord = (0, 0, float(rng.uniform(.8, 1.3) * E('VUP', 1.0)))
    f.use_texture = True
    f.noise_texture = tex
    f.texture_map_type = 'AUTO'
    f.texture_size = 1.0
    f.texture_offset = float(rng.uniform(0, 1))
    f.subframes = 1
# a light wind: back (away from the camera, the way a front leans toward its fuel) and a little along the strip
bpy.ops.object.effector_add(type='WIND', location=(0, -2.5, 1))
wind = bpy.context.active_object
wa = math.radians(E('WINDANG', 18)) * (1 if SEED % 2 else -1)
wind.rotation_euler = (-math.pi / 2, 0, 0)                     # the wind blows along the object's +z: point it at +y
wind.rotation_euler.rotate_axis('Y', wa)
wind.field.strength = E('WIND', 1.2)
wind.field.flow = 0.0
wind.field.noise = E('WINDNOISE', .6)
wind.field.seed = SEED

bpy.context.view_layer.objects.active = dom
for o in scene.objects: o.select_set(o is dom)
print('[se] strip %s seed %d res %d noise %d frames %d' % (NAME, SEED, RES, NOISE, LAST))

CY, SY = math.cos(PITCH), math.sin(PITCH)
# the camera ray looks along v = (0, cos p, -sin p); the screen's up axis is eu = (0, sin p, cos p); right is +x.
def grids():
    ds = dom.evaluated_get(bpy.context.evaluated_depsgraph_get()).modifiers['Fluid'].domain_settings
    flame = np.array(ds.flame_grid, dtype=np.float32)
    dens = np.array(ds.density_grid, dtype=np.float32)
    rx, ry, rz = tuple(ds.domain_resolution)
    if NOISE > 1 and flame.size == rx * ry * rz * NOISE ** 3: rx, ry, rz = rx * NOISE, ry * NOISE, rz * NOISE
    if flame.size != rx * ry * rz: raise RuntimeError('grid %d vs %s' % (flame.size, (rx, ry, rz)))
    if dens.size != flame.size: dens = np.zeros_like(flame)
    return flame.reshape(rz, ry, rx), dens.reshape(rz, ry, rx), (rx, ry, rz)

SMOKE_K = E('SMOKEK', 5.0)    # smoke extinction per (density x metre)
def project(flame, dens, res):
    rx, ry, rz = res
    cx, cy, cz = (X1 - X0) / rx, (Y1 - Y0) / ry, (Z1 - Z0) / rz
    step = min(cy, cz) * .8
    ts = np.arange(-4.0, 3.0, step, dtype=np.float32)
    ups = UP1 - (np.arange(FH, dtype=np.float32) + .5) * (UP1 - UP0) / FH          # rows top-down
    xs = FX0 + (np.arange(FW, dtype=np.float32) + .5) * (FX1 - FX0) / FW
    gxf = np.clip((xs - X0) / cx - .5, 0, rx - 1.001); gx0 = np.floor(gxf).astype(np.int32); fx = (gxf - gx0)[None, :]
    R = np.zeros((FH, FW), np.float32); G = np.zeros((FH, FW), np.float32); B = np.zeros((FH, FW), np.float32)
    for r in range(FH):
        u = ups[r]
        y = u * SY + ts * CY; z = u * CY - ts * SY
        ok = (y >= Y0) & (y <= Y1) & (z >= Z0) & (z <= Z1)
        if not ok.any(): continue
        y, z = y[ok], z[ok]
        gy = np.clip((y - Y0) / cy - .5, 0, ry - 1.001); gz = np.clip((z - Z0) / cz - .5, 0, rz - 1.001)
        y0 = np.floor(gy).astype(np.int32); z0 = np.floor(gz).astype(np.int32); wy = (gy - y0)[:, None]; wz = (gz - z0)[:, None]
        def line(g):   # (T, rx): the grid bilinear in (y, z) along each sample's x line
            return ((g[z0, y0] * (1 - wy) + g[z0, y0 + 1] * wy) * (1 - wz) + (g[z0 + 1, y0] * (1 - wy) + g[z0 + 1, y0 + 1] * wy) * wz)
        fl = line(flame); dn = line(dens)
        fl = fl[:, gx0] * (1 - fx) + fl[:, gx0 + 1] * fx                   # (T, FW)
        dn = dn[:, gx0] * (1 - fx) + dn[:, gx0 + 1] * fx
        # front to back (t grows away from the camera): the transmittance before each sample
        tau = np.cumsum(np.clip(dn, 0, None) * SMOKE_K * step, axis=0)
        T = np.exp(-(tau - np.clip(dn, 0, None) * SMOKE_K * step))
        e = np.clip(fl, 0, None)
        R[r] = (e * T).sum(axis=0) * step
        B[r] = e.sum(axis=0) * step
        G[r] = 1 - np.exp(-tau[-1])
    return R, G, B

def save_png(path, arr):   # arr top-down (h, w, 4) in 0..1
    h, w = arr.shape[:2]
    img = bpy.data.images.new(os.path.basename(path), w, h, alpha=True, float_buffer=False)
    img.colorspace_settings.name = 'Non-Color'
    img.pixels.foreach_set(np.ascontiguousarray(arr[::-1], dtype=np.float32).ravel())
    img.filepath_raw = os.path.abspath(path); img.file_format = 'PNG'; img.save()
    bpy.data.images.remove(img)

raw = []
t0 = time.time()
for fr in range(1, LAST + 1):
    scene.frame_set(fr)
    if fr % 10 == 0: print('[se] frame', fr, '%.0f s' % (time.time() - t0)); sys.stdout.flush()
    if fr < START - CROSS and not (TEST and fr % 10 == 0): continue
    fl, dn, res = grids()
    if fr == START - CROSS or (TEST and fr == 10): print('[se] grid', res, 'flame max %.3f' % float(fl.max()), 'density max %.3f' % float(dn.max()))
    R, G, B = project(fl, dn, res)
    if TEST:
        if fr % 10 == 0:
            pk = max(np.percentile(R, 99.8), 1e-4)
            r = np.clip(R / pk, 0, 1) ** .5
            save_png(os.path.join(OUTDIR, '%s_test_%03d.png' % (NAME, fr)), np.dstack([r, np.clip(G, 0, 1) * .8 + r * .2, np.clip(G, 0, 1) * .6, np.ones_like(R)]))
        continue
    raw.append((R, G, B))
print('[se] simulated in %.0f s' % (time.time() - t0))
if TEST: sys.exit(0)

# raw[i] is source frame START - CROSS + i; loop frame k = source START + k, the last CROSS fading into START - CROSS + j
peak = float(np.percentile(np.stack([r[0] for r in raw]), 99.7)) or 1.0
bpeak = float(np.percentile(np.stack([r[2] for r in raw]), 99.7)) or 1.0
xx = (np.arange(FW) + .5) / FW
endfade = np.clip(np.minimum(xx, 1 - xx) / .07, 0, 1)[None, :]
yy = (np.arange(FH) + .5) / FH          # top-down
topfade = np.clip((yy) / .05, 0, 1)[:, None]
frames = []
for k in range(FRAMES):
    R, G, B = raw[CROSS + k]
    if k >= FRAMES - CROSS:
        j = k - (FRAMES - CROSS); t = (j + .5) / CROSS
        R2, G2, B2 = raw[j]
        R = R * (1 - t) + R2 * t; G = G * (1 - t) + G2 * t; B = B * (1 - t) + B2 * t
    fr = np.clip(R / peak, 0, 1.0) * endfade * topfade
    fb = np.clip(B / bpeak, 0, 1.0) * endfade * topfade
    sm = np.clip(G, 0, 1) * endfade * topfade
    frames.append((np.sqrt(fr), sm, np.clip(fb * 1.6, 0, 1) ** .7))

atlas = np.zeros((FH * (FRAMES // COLS), FW * COLS, 4), np.float32)   # top-down rows
for k, (r, g, b) in enumerate(frames):
    row, c = k // COLS, k % COLS
    oy = (FRAMES // COLS - 1 - row) * FH                                 # row k/8 from the bottom
    a = atlas[oy:oy + FH, c * FW:(c + 1) * FW]
    a[..., 0] = r; a[..., 1] = g; a[..., 2] = b; a[..., 3] = 1
save_png(os.path.join(OUTDIR, NAME + 'Atlas.png'), atlas)
print('[se] atlas', atlas.shape, 'peak %.4f bpeak %.4f' % (peak, bpeak))

# ---- optical flow (the Lucas-Kanade of build_flame_flow.py, on the frames above) ----
def box(a, r):
    p = np.pad(a, r, mode='edge'); c = np.cumsum(np.cumsum(p, 0), 1); c = np.pad(c, ((1, 0), (1, 0))); n = 2 * r + 1
    return (c[n:, n:] - c[:-n, n:] - c[n:, :-n] + c[:-n, :-n]) / (n * n)
def blur(a, r, passes=2):
    for _ in range(passes): a = box(a, r)
    return a
def sample(a, x, y):
    h, w = a.shape; x = np.clip(x, 0, w - 1.001); y = np.clip(y, 0, h - 1.001)
    x0 = np.floor(x).astype(int); y0 = np.floor(y).astype(int); fx = x - x0; fy = y - y0
    return a[y0, x0] * (1 - fx) * (1 - fy) + a[y0, x0 + 1] * fx * (1 - fy) + a[y0 + 1, x0] * (1 - fx) * fy + a[y0 + 1, x0 + 1] * fx * fy
def down(a):
    h, w = a.shape; return a[:h // 2 * 2, :w // 2 * 2].reshape(h // 2, 2, w // 2, 2).mean(axis=(1, 3))
def up(a, h, w):
    yy, xx = np.mgrid[0:h, 0:w].astype(np.float32); return sample(a, (xx + .5) / 2 - .5, (yy + .5) / 2 - .5)
def lk(i0, i1, levels=4, iters=5, win=4):
    p0, p1 = [i0], [i1]
    for _ in range(levels - 1): p0.append(down(p0[-1])); p1.append(down(p1[-1]))
    h, w = p0[-1].shape; u = np.zeros((h, w), np.float32); v = np.zeros((h, w), np.float32)
    for lv in range(levels - 1, -1, -1):
        a, b = p0[lv], p1[lv]; h, w = a.shape
        if u.shape != a.shape: u = up(u, h, w) * 2; v = up(v, h, w) * 2
        yy, xx = np.mgrid[0:h, 0:w].astype(np.float32)
        for _ in range(iters):
            bw = sample(b, xx + u, yy + v)
            gx = (np.gradient(a, axis=1) + np.gradient(bw, axis=1)) * .5; gy = (np.gradient(a, axis=0) + np.gradient(bw, axis=0)) * .5
            it = bw - a
            sxx = blur(gx * gx, win, 1) + 1e-4; syy = blur(gy * gy, win, 1) + 1e-4; sxy = blur(gx * gy, win, 1)
            sxt = blur(gx * it, win, 1); syt = blur(gy * it, win, 1)
            det = sxx * syy - sxy * sxy
            du = (-syy * sxt + sxy * syt) / det; dv = (sxy * sxt - sxx * syt) / det
            conf = np.clip(det / (det + 2e-5), 0, 1)
            u += np.clip(du * conf, -2, 2); v += np.clip(dv * conf, -2, 2)
            u = blur(u, 1, 1); v = blur(v, 1, 1)
    return u, v
# at half size (384 x 144): the tongues are tens of pixels, the flow is smooth
HW, HH = FW // 2, FH // 2; OW, OH = FW // 4, FH // 4
def half(a): return a.reshape(HH, 2, HW, 2).mean(axis=(1, 3))
out = np.zeros((OH * (FRAMES // COLS), OW * COLS, 4), np.float32)
mags = []
for k in range(FRAMES):
    r0, g0, b0 = frames[k]; r1, g1, b1 = frames[(k + 1) % FRAMES]
    i0 = half(r0 * .8 + b0 * .4 + g0 * .25); i1 = half(r1 * .8 + b1 * .4 + g1 * .25)
    c0 = half(np.maximum(b0, g0 * .6)); c1 = half(np.maximum(b1, g1 * .6))
    u, v = lk(i0, i1)
    wgt = np.clip(np.maximum(c0, c1) * 2.5, 0, 1) ** 1.5
    big = 10
    su = blur(u * wgt, big) / np.maximum(blur(wgt, big), 1e-3); sv = blur(v * wgt, big) / np.maximum(blur(wgt, big), 1e-3)
    u = u * wgt + su * (1 - wgt); v = v * wgt + sv * (1 - wgt)
    u = blur(u, 2); v = blur(v, 2)
    conf = np.clip(blur(wgt, 4) * 1.6, 0, 1)
    du = u / HW; dv = -v / HH           # frame uv: v grows upward (the image rows run top-down)
    du = du.reshape(OH, 2, OW, 2).mean(axis=(1, 3)); dv = dv.reshape(OH, 2, OW, 2).mean(axis=(1, 3)); cf = conf.reshape(OH, 2, OW, 2).mean(axis=(1, 3))
    mags.append(float(np.percentile(np.sqrt(du * du + dv * dv), 99)))
    row, c = k // COLS, k % COLS
    oy = (FRAMES // COLS - 1 - row) * OH
    o = out[oy:oy + OH, c * OW:(c + 1) * OW]
    o[..., 0] = np.clip(.5 + du / (2 * RANGE), 0, 1); o[..., 1] = np.clip(.5 + dv / (2 * RANGE), 0, 1); o[..., 2] = cf; o[..., 3] = 1
print('[se] flow 99th percentile (frame uv): min %.4f median %.4f max %.4f (range %.3f)' % (min(mags), float(np.median(mags)), max(mags), RANGE))
save_png(os.path.join(OUTDIR, NAME + 'Flow.png'), out)
# a preview strip of 8 frames for review
prev = np.concatenate([np.dstack([frames[k][0], frames[k][1] * .7 + frames[k][0] * .3, frames[k][1] * .5, np.ones((FH, FW), np.float32)]).astype(np.float32) for k in range(0, 64, 8)], axis=0)
save_png(os.path.join(OUTDIR, NAME + '_preview.png'), prev)
print('[se] done in %.0f s' % (time.time() - t0))
