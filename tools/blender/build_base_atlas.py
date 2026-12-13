# Shattered Empires — the "Base" tiling atlas layer for buildings (base-art, 2026-12-12).
#   headless:  "<blender.exe>" -b --factory-startup --python tools/blender/build_base_atlas.py -- <UnitAtlas dir>
#
# One 1024 x 1024 layer of the shared unit atlas (ModelLibrary _SE_UnitAtlas, InstancedLit tiling mode): a 4 x 4 grid of
# 256 px cells, each a 240 px tileable material with 8 px wrapped gutters (the shader repeats inside the inner 240 px).
# RGB is a near-neutral detail map with a mean of about .86: the vertex colour (palette x AO x scorch) still multiplies
# it, so one concrete tile serves every concrete tone. A = 1 (the instance colour, a building's fog-memory tint, keeps
# multiplying as it did on the vertex-colour path). Weathering is what this layer is for: water streaks under every
# ledge, formwork joints, stains, cracks, rust runs, worn paint, patched roofing.
# Tiles (index: material) — se_meshkit.BASE_TILES maps palette surfaces onto them:
#   0 cast concrete walls      1 concrete slab / deck     2 tar roofing           3 corrugated sheet
#   4 brick                    5 painted steel panels     6 sandbag burlap        7 timber planks
#   8 camouflage net           9 rusted steel            10 gravel / packed earth 11 cinder block
#  12 asphalt                 13 roof sheet (painted)    14 plaster render        15 plain grime (fallback)
import sys, os, math
import numpy as np

N, CELL, GUT = 240, 256, 8
rng = np.random.default_rng(1207)


def pnoise(cells, seed, size=N):
    """Tileable value noise: a cells x cells random lattice, smoothstep-interpolated, periodic."""
    g = np.random.default_rng(seed).random((cells, cells))
    x = np.arange(size) * cells / size
    i0 = np.floor(x).astype(int); f = x - i0; f = f * f * (3 - 2 * f); i1 = (i0 + 1) % cells
    a = g[np.ix_(i0, i0)]; b = g[np.ix_(i0, i1)]; c = g[np.ix_(i1, i0)]; d = g[np.ix_(i1, i1)]
    fy, fx = f[:, None], f[None, :]
    return (a * (1 - fx) + b * fx) * (1 - fy) + (c * (1 - fx) + d * fx) * fy


def fbm(seed, base=4, octaves=5, gain=.5, size=N):
    out = np.zeros((size, size)); amp = 1.; tot = 0.
    for o in range(octaves):
        out += pnoise(base * 2 ** o, seed + o * 31, size) * amp; tot += amp; amp *= gain
    return out / tot


def streaks(seed, density=26, length=.55, strength=1.):
    """Water streaks running down (rows are bottom-up: row N-1 is the top of the tile) from random sources, tileable in x;
    each streak fades with distance from its source and wanders slightly."""
    out = np.zeros((N, N))
    r = np.random.default_rng(seed)
    cols = np.arange(N)
    for k in range(density):
        x0 = r.random() * N; top = r.random() * N; w = 1.5 + r.random() * 4; L = N * length * (.4 + r.random())
        s = (.3 + .7 * r.random()) * strength
        for dy in range(int(L)):
            y = int(top - dy) % N
            xc = x0 + math.sin(dy * .05 + k) * 1.5
            d = np.minimum(np.abs(cols - xc), N - np.abs(cols - xc))
            out[y] += s * np.exp(-(d / w) ** 2) * (1 - dy / L) ** 1.5
    return np.clip(out, 0, 1)


def cracks(seed, n=6, strength=1.):
    """Thin dark wandering lines (tileable by wrapping the walk)."""
    out = np.zeros((N, N)); r = np.random.default_rng(seed)
    for k in range(n):
        x, y = r.random() * N, r.random() * N; ang = r.random() * 6.28
        for step in range(int(40 + r.random() * 90)):
            ang += (r.random() - .5) * .7
            x = (x + math.cos(ang)) % N; y = (y + math.sin(ang)) % N
            out[int(y), int(x)] = max(out[int(y), int(x)], strength * (.6 + .4 * r.random()))
            if r.random() < .02:   # a branch
                bx, by, ba = x, y, ang + (r.random() - .5) * 2
                for s2 in range(int(10 + r.random() * 25)):
                    ba += (r.random() - .5) * .6
                    bx = (bx + math.cos(ba)) % N; by = (by + math.sin(ba)) % N
                    out[int(by), int(bx)] = max(out[int(by), int(bx)], strength * .6)
    # soften by one pixel
    return np.clip(out * .6 + .1 * (np.roll(out, 1, 0) + np.roll(out, -1, 0) + np.roll(out, 1, 1) + np.roll(out, -1, 1)), 0, 1)


def lines(period, width, axis=0, jitter=0., seed=0):
    """Joint lines every `period` px along an axis (0: horizontal lines)."""
    i = np.arange(N)
    d = np.abs(((i + .5) % period) - period / 2) - (period / 2 - width)
    m = np.clip(d / max(width, 1e-3), 0, 1)
    return (m[:, None] * np.ones((1, N))) if axis == 0 else (np.ones((N, 1)) * m[None, :])


def gray(v, tint=(1, 1, 1)):
    return np.stack([v * tint[0], v * tint[1], v * tint[2]], -1)


def t_cast_concrete():
    v = .86 + (fbm(11) - .5) * .24 + (fbm(12, base=16, octaves=3) - .5) * .08
    v -= lines(60, 1.2, 0) * .10                                   # formwork pour joints
    v -= lines(80, .8, 1) * .05                                    # board joints
    v -= streaks(13, 34, .7) * .20                                 # rain streaks under ledges
    v -= np.clip((fbm(14, 3) - .62) * 2.2, 0, 1) * .12             # damp patches
    v -= cracks(15, 4) * .16
    pits = (np.random.default_rng(16).random((N, N)) < .004) * .18
    v -= pits
    # rising damp and dirt splash at the bottom of each repeat (rows are bottom-up)
    y = np.arange(N)[:, None] / N
    v -= np.clip(.16 - y, 0, 1) * .5 * (.7 + .6 * fbm(17, 6))
    return gray(v, (1, .995, .975))


def t_slab():
    v = .87 + (fbm(21) - .5) * .22 + (fbm(22, base=24, octaves=2) - .5) * .07
    v -= np.maximum(lines(120, 1.3, 0), lines(120, 1.3, 1)) * .14   # expansion joints
    v -= cracks(23, 7) * .2
    oil = np.clip((fbm(24, 5) - .64) * 3, 0, 1)
    v -= oil * .16
    v -= np.clip((fbm(25, 2) - .58) * 2, 0, 1) * .08
    return gray(v, (1, .99, .97))


def t_tar():
    v = .86 + (fbm(31, 8) - .5) * .12
    v -= lines(48, 1.0, 0) * .10                                  # roll seams
    patch = np.clip((fbm(32, 3) - .6) * 4, 0, 1)
    v += patch * .07                                              # newer patches, lighter
    v -= np.clip((fbm(33, 4) - .62) * 3, 0, 1) * .12              # dried puddles
    v += (np.random.default_rng(34).random((N, N)) - .5) * .05    # grit
    return gray(v)


def t_corrugated():
    x = np.arange(N)
    rib = .5 + .5 * np.cos(x / N * 2 * math.pi * 12)
    v = .80 + rib[None, :] * .12 + (fbm(41) - .5) * .08
    v -= lines(120, 1.0, 0) * .08                                 # sheet laps
    rust = streaks(42, 40, .6)
    v -= rust * .18
    v -= cracks(43, 2) * .05
    t = np.stack([v - rust * .02, v - rust * .06, v - rust * .10], -1)   # rust runs warm
    return t


def t_brick():
    v = np.zeros((N, N)); r = np.random.default_rng(51)
    rows, cols = 24, 8
    h, w = N / rows, N / cols
    for j in range(rows):
        off = (j % 2) * w / 2
        for i in range(cols + 1):
            x0 = int(i * w - off); y0 = int(j * h)
            tone = .80 + (r.random() - .5) * .16
            for yy in range(y0, y0 + int(h)):
                xs = (np.arange(x0, x0 + int(w)) % N)
                v[yy % N, xs] = tone
    mortar = np.maximum(lines(h, .9, 0), 0)
    vert = np.zeros((N, N))
    for j in range(rows):
        off = (j % 2) * w / 2
        for i in range(cols + 1):
            x = int(i * w - off) % N
            vert[int(j * h):int(j * h + h), x] = 1
    v = np.where((mortar > .5) | (vert > .5), .93, v)
    v += (fbm(52, 8) - .5) * .10
    v -= streaks(53, 18, .5) * .12
    return gray(v, (1, .97, .94))


def t_panels():
    v = .85 + (fbm(61) - .5) * .08
    v -= np.maximum(lines(80, 1.0, 0), lines(120, 1.0, 1)) * .16  # panel seams
    rv = np.zeros((N, N))
    for y in range(6, N, 80):
        for x in range(6, N, 12): rv[y, x] = rv[(y + 68) % N, x] = 1
    v -= rv * .12
    chips = np.clip((fbm(62, 16, 3) - .70) * 6, 0, 1)            # chipped paint: lighter bare metal
    v += chips * .08
    v -= streaks(63, 22, .4) * .12
    return gray(v)


def t_burlap():
    x = np.arange(N)
    weave = (.5 + .5 * np.sin(x / 3.0))[:, None] * (.5 + .5 * np.sin(x / 3.0))[None, :]
    v = .82 + weave * .035 + (fbm(71, 8) - .5) * .14
    v -= np.clip((fbm(72, 3) - .6) * 2.5, 0, 1) * .12             # damp, mud
    return gray(v, (1, .98, .93))


def t_planks():
    v = np.zeros((N, N)); r = np.random.default_rng(81)
    pw = N / 10
    grain = fbm(82, 2) * .5 + pnoise(60, 83)[:, :] * .0
    for k in range(10):
        tone = .82 + (r.random() - .5) * .14
        v[:, int(k * pw):int(k * pw + pw)] = tone
    stretch = fbm(84, 3)
    v += (np.sin(np.arange(N)[None, :] * .9 + stretch * 30) * .5 + .5) * .05
    v -= lines(pw, 1.0, 1) * .2
    v -= streaks(85, 12, .4) * .1
    return gray(v, (1, .96, .9))


def t_net():
    a = fbm(91, 3); b = fbm(92, 6)
    v = .78 + (a - .5) * .3 + (b - .5) * .12
    holes = ((np.arange(N)[:, None] % 10 < 1) | (np.arange(N)[None, :] % 10 < 1)) * .08
    return gray(v - holes, (.97, 1, .9))


def t_rust():
    v = .76 + (fbm(101, 5) - .5) * .22
    pit = np.clip((fbm(102, 20, 2) - .6) * 3, 0, 1)
    v -= pit * .12
    t = np.stack([v * 1.04, v * .92, v * .80], -1)
    return t


def t_gravel():
    r = np.random.default_rng(111)
    v = .82 + (fbm(112, 6) - .5) * .14 + (r.random((N, N)) - .5) * .14
    v += np.clip((pnoise(60, 113) - .7) * 2, 0, 1) * .08
    return gray(v, (1, .98, .94))


def t_cinder():
    v = .85 + (fbm(121, 8) - .5) * .1 + (np.random.default_rng(122).random((N, N)) - .5) * .06
    v -= np.maximum(lines(30, 1.0, 0), 0) * .14
    vert = np.zeros((N, N))
    for j in range(8):
        off = (j % 2) * 30
        for x in range(0, N, 60): vert[j * 30:(j + 1) * 30, (x + off) % N] = 1
    v -= vert * .12
    v -= streaks(123, 20, .5) * .12
    return gray(v)


def t_asphalt():
    r = np.random.default_rng(131)
    v = .86 + (fbm(132, 5) - .5) * .12 + (r.random((N, N)) - .5) * .08
    v -= cracks(133, 6) * .22
    v -= np.clip((fbm(134, 3) - .6) * 3, 0, 1) * .1
    return gray(v)


def t_roofsheet():
    x = np.arange(N)
    rib = (np.abs(((x + .5) % 24) - 12) < 1.4).astype(float)
    v = .86 - rib[None, :] * .08 + (fbm(141) - .5) * .08
    v -= np.clip((fbm(142, 3) - .6) * 2.5, 0, 1) * .1
    v -= streaks(143, 20, .5) * .1
    return gray(v)


def t_plaster():
    v = .87 + (fbm(151, 6) - .5) * .12
    v -= streaks(152, 30, .6) * .16
    v -= cracks(153, 5) * .14
    spall = np.clip((fbm(154, 4) - .7) * 4, 0, 1)
    v -= spall * .1
    return gray(v, (1, .99, .96))


def t_grime():
    v = .88 + (fbm(161) - .5) * .12 - streaks(162, 20, .5) * .1
    return gray(v)


TILES = [t_cast_concrete, t_slab, t_tar, t_corrugated, t_brick, t_panels, t_burlap, t_planks,
         t_net, t_rust, t_gravel, t_cinder, t_asphalt, t_roofsheet, t_plaster, t_grime]


def build():
    img = np.ones((1024, 1024, 4), dtype=np.float32)
    for t, fn in enumerate(TILES):
        tile = np.clip(fn(), 0, 1)
        padded = np.pad(tile, ((GUT, GUT), (GUT, GUT), (0, 0)), mode='wrap')   # gutters continue the pattern
        cx, cy = t % 4, t // 4                                                  # cy counts up from the bottom (uv v)
        img[cy * CELL:(cy + 1) * CELL, cx * CELL:(cx + 1) * CELL, :3] = padded
    return img


if __name__ == '__main__' or 'SE_ATLAS_OUT' in globals():
    import bpy
    args = sys.argv[sys.argv.index('--') + 1:] if '--' in sys.argv else []
    out_dir = globals().get('SE_ATLAS_OUT') or (args[0] if args else os.path.join(os.getcwd(), 'out'))
    os.makedirs(out_dir, exist_ok=True)
    img = build()
    path = os.path.abspath(os.path.join(out_dir, 'Base.png'))
    im = bpy.data.images.new('SE_BaseAtlas', 1024, 1024, alpha=True, float_buffer=False)
    im.colorspace_settings.name = 'Non-Color'
    im.pixels.foreach_set(img.ravel())   # bpy pixels are bottom-up, like uv v and the array rows here
    im.filepath_raw = path; im.file_format = 'PNG'; im.save()
    sys.path.insert(0, os.path.dirname(os.path.abspath(__file__)) if '__file__' in globals() else r"D:/Projects/shattered_empires/tools/blender")
    try:
        import se_atlas
        se_atlas.write_meta(path)
        se_atlas.register_layer(out_dir, 'Base')
    except Exception as e:   # se_atlas imports bpy-only helpers; the layer still works once registered by hand
        print('[base-atlas] meta/register skipped:', e)
    print('[base-atlas] wrote', path)
