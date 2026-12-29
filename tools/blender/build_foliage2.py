# Foliage 2 (2026-12-23, user: "make super duper good looking bushes, trees, and grass"): the second-generation vegetation.
# Everything here is new and loads under an F2_ prefix (ModelLibrary redirects Tree*/Shrub* to it), so `-perf-off foliage2`
# still draws the first generation (build_trees.py / build_shrubs.py output, untouched) for before/after captures.
#
#   FoliageAtlas2.png (Resources/Textures, 2048 x 2048, RGBA, sRGB; Editor/FoliageImport.cs keeps alpha coverage at .35)
#     y 1536-2048  x    0- 512  broadleaf cluster A (ovate, finely toothed leaves on a forked twig)
#                  x  512-1024  broadleaf cluster B (looser, a leafy fringe: the clump outline)
#     y 1024-1536  x    0- 512  oak cluster (lobed leaves, dense)
#                  x  512-1024  birch cluster (small toothed leaves on hanging twigs, airy)
#     y 1024-2048  x 1024-2048  spruce frond (as build_trees.py, redrawn: fuller layered branchlets, upturned tips)
#     y    0- 740  x    0-1340  far impostors (side views, then top views), rendered from each species' LOD0
#     y    0-1024  x 1344-1440  furrowed bark (tiles in u and v); x 1440-1536 birch bark (white, dark lenticels)
#     y  512-1024  x 1536-2048  fern frond (arching, for shrub skirts)
#     y    0- 512  x 1536-2048  grass tuft (shrub skirts: the shrub sits in the grass, not on the ground)
#     Leaf colour is a light, near neutral detail layer (the instance colour carries species, season and biome);
#     SE/Foliage (_Foliage2) divides by LEAF_MEAN (RenderResources.FoliageLeafMean2).
#   GrassAtlas.png (Resources/Textures, 1024 x 1024, 4 x 4 cells of 256): row 3 lush tufts, row 2 dry and seeding tufts,
#     row 1 wildflower sprays in their own colours (drawn untinted), row 0 forest floor (fern clumps, herbs, bramble).
#   F2_Tree<Species>[Lo|_lod2], F2_Shrub[Dry|Snow][Lo|_lod2], F2_GrassPatch (.bytes, SEM1).
#     Trees: surface 13 bark carries UVs into the bark strips (u wraps by girth, v by length); 12 leaf cards.
#     Grass: surface 14 tuft cards (tinted), 15 flower cards (own colour); uv.x = 2 * card + u, so the shader picks a
#     cell per card and instance; the normal carries the card's root (x, z) and its height (y) for the distance shrink.
#
#   headless:  "<blender.exe>" -b --factory-startup --python-exit-code 1 --python tools/blender/build_foliage2.py -- <models dir> <textures dir> [--preview <png>]
import sys, os, math, random, struct
import numpy as np

args = sys.argv[sys.argv.index('--') + 1:] if '--' in sys.argv else []
OUT = os.path.abspath(args[0]) if args else os.path.join(os.getcwd(), 'out')
TEX = os.path.abspath(args[1]) if len(args) > 1 else OUT
PREVIEW = os.path.abspath(args[args.index('--preview') + 1]) if '--preview' in args else None
PLAIN, FOLIAGE, BARKS, TUFT, FLOWER = 0, 12, 13, 14, 15
PREFIX = 'F2_'

# ------------------------------------------------------------------ painting (numpy canvases, row 0 = bottom)
class Canvas:
    def __init__(self, w, h):
        self.w, self.h = w, h
        self.img = np.zeros((h, w, 4), np.float32)
        self.YY, self.XX = np.mgrid[0:h, 0:w].astype(np.float32)
        self.clip = [0, w, 0, h]

    def paint(self, x0, x1, y0, y1, alpha, rgb):
        reg = self.img[y0:y1, x0:x1]
        a = np.clip(alpha, 0, 1)[..., None]
        reg[..., :3] = reg[..., :3] * (1 - a) + np.asarray(rgb, np.float32) * a
        reg[..., 3:] = reg[..., 3:] * (1 - a) + a

    def box(self, ax, ay, bx, by, pad):
        c = self.clip
        x0, x1 = int(max(c[0], min(ax, bx) - pad)), int(min(c[1], max(ax, bx) + pad + 1))
        y0, y1 = int(max(c[2], min(ay, by) - pad)), int(min(c[3], max(ay, by) + pad + 1))
        return x0, x1, y0, y1

    def leaf(self, px, py, ang, length, width, base, tint, kind='broad', light=0.):
        """One leaf from (px, py) toward ang: an antialiased shape, softly shaded (a quiet card: no dark speckle)."""
        ca, sa = math.cos(ang), math.sin(ang)
        ex, ey = px + ca * length, py + sa * length
        x0, x1, y0, y1 = self.box(px, py, ex, ey, width * 1.3 + 2)
        if x1 <= x0 or y1 <= y0: return
        dx, dy = self.XX[y0:y1, x0:x1] - px, self.YY[y0:y1, x0:x1] - py
        a = dx * ca + dy * sa
        b = -dx * sa + dy * ca
        t = np.clip(a / length, 0, 1)
        if kind == 'needle':
            half = width * (1 - t * .78)
        elif kind == 'oak':      # lobed: four rounded lobes a side, deep sinuses, a rounded tip
            env = np.power(np.maximum(np.sin(np.pi * np.power(t, .9)), 0), .55)
            lobes = .62 + .38 * np.abs(np.sin(t * np.pi * 4.2 + .4))
            half = width * env * lobes
        elif kind == 'birch':    # small, triangular-ovate, toothed
            env = np.power(np.maximum(np.sin(np.pi * np.power(t, .65)), 0), .7) * (1 - .35 * t)
            half = width * env * (.92 + .08 * np.sin(t * 60))
        elif kind == 'pinna':    # a fern leaflet: long, blunt, parallel sided
            half = width * np.power(np.maximum(np.sin(np.pi * np.clip(t * .85 + .08, 0, 1)), 0), .35)
        else:                    # ovate, widest a third of the way out, a drawn-out tip, finely toothed
            half = width * np.power(np.maximum(np.sin(np.pi * np.power(t, .8)), 0), .62) * (1 - .18 * t)
            half = half * (.95 + .05 * np.sin(t * 46))
        inside = np.clip(half - np.abs(b) + .6, 0, 1) * (a >= -.5) * (a <= length + .5)
        edge = 1 - np.clip(np.abs(b) / np.maximum(half, .01), 0, 1)
        side = np.clip(-b / np.maximum(half, .01), -1, 1)
        if kind == 'needle':
            shade = base * (.86 + .14 * edge) * (.90 + .20 * t)
        else:
            shade = base * (.88 + .12 * edge) * (1 + (.05 + light) * side)
            shade = shade + (np.abs(b) < 1.2) * .035 * (t < .9) * (t > .05)    # a faint midrib
            shade = shade * (.95 + .10 * t)
        rgb = np.clip(shade[..., None] * np.asarray(tint, np.float32), 0, 1)
        self.paint(x0, x1, y0, y1, inside, rgb)

    def stem(self, p0, p1, r0, r1, col):
        (ax, ay), (bx, by) = p0, p1
        x0, x1, y0, y1 = self.box(ax, ay, bx, by, max(r0, r1) + 2)
        if x1 <= x0 or y1 <= y0: return
        dx, dy = self.XX[y0:y1, x0:x1] - ax, self.YY[y0:y1, x0:x1] - ay
        vx, vy = bx - ax, by - ay
        L2 = max(vx * vx + vy * vy, 1e-6)
        t = np.clip((dx * vx + dy * vy) / L2, 0, 1)
        d = np.hypot(dx - t * vx, dy - t * vy)
        r = r0 + (r1 - r0) * t
        rgb = np.asarray(col, np.float32)[None, None, :] * (.82 + .18 * (1 - np.clip(d / np.maximum(r, .5), 0, 1)))[..., None]
        self.paint(x0, x1, y0, y1, np.clip(r - d + .6, 0, 1), rgb)

    def blade(self, x, y, height, lean, width, col0, col1, curl=0., steps=10):
        """A grass blade: a tapered curve from (x, y) rising height px, leaning lean px at its tip (with curl: droops)."""
        pts = []
        for k in range(steps + 1):
            t = k / steps
            bx = x + lean * t * t + curl * t ** 3
            by = y + height * t - abs(curl) * .35 * t ** 4
            pts.append((bx, by))
        for k in range(steps):
            t = k / steps; t1 = (k + 1) / steps
            c = tuple(a + (b - a) * t for a, b in zip(col0, col1))
            self.stem(pts[k], pts[k + 1], width * (1 - t * .85) + .55, width * (1 - t1 * .85) + .45, c)

    def ellipse(self, cx, cy, rx, ry, ang, col):
        ca, sa = math.cos(ang), math.sin(ang)
        r = max(rx, ry)
        x0, x1, y0, y1 = self.box(cx - r, cy - r, cx + r, cy + r, 2)
        if x1 <= x0 or y1 <= y0: return
        dx, dy = self.XX[y0:y1, x0:x1] - cx, self.YY[y0:y1, x0:x1] - cy
        a = (dx * ca + dy * sa) / max(rx, .3); b = (-dx * sa + dy * ca) / max(ry, .3)
        d = np.sqrt(a * a + b * b)
        inside = np.clip((1 - d) * min(rx, ry) + .6, 0, 1)
        shade = .86 + .14 * (1 - np.clip(d, 0, 1))
        self.paint(x0, x1, y0, y1, inside, np.asarray(col, np.float32)[None, None, :] * shade[..., None])

    def lens(self, p0, p1, width, col):
        (ax, ay), (bx, by) = p0, p1
        x0, x1, y0, y1 = self.box(ax, ay, bx, by, width + 2)
        if x1 <= x0 or y1 <= y0: return
        L = math.hypot(bx - ax, by - ay); ca, sa = (bx - ax) / L, (by - ay) / L
        dx, dy = self.XX[y0:y1, x0:x1] - ax, self.YY[y0:y1, x0:x1] - ay
        a = dx * ca + dy * sa; b = -dx * sa + dy * ca
        t = np.clip(a / L, 0, 1)
        half = width * np.power(np.maximum(np.sin(np.pi * np.clip(t * .92 + .04, 0, 1)), 0), .55)
        inside = np.clip(half - np.abs(b) + .6, 0, 1) * (a >= 0) * (a <= L)
        shade = (.70 + .30 * (1 - np.clip(np.abs(b) / np.maximum(half, .01), 0, 1)))
        self.paint(x0, x1, y0, y1, inside, np.asarray(col, np.float32)[None, None, :] * shade[..., None])


W = H = 2048
A = Canvas(W, H)
BARKC = (.36, .30, .25)
LEAF = (.84, 1.0, .74)


def cluster(cx0, cy0, size, seed, kind, leaf_len, spacing, layers=2, fill=180, droop=0., lean=0., envelope=.82):
    """A leaf cluster in the size x size cell at (cx0, cy0): a forked twig growing up the card, leaves along it in a back
    (shaded) and a front (lit) layer, and a loose fill deep in the clump so the middle is never lace. The clump is lit
    from the upper left and shaded toward its base and right (a soft value ramp, not per-leaf speckle)."""
    s = size / 1024.
    A.clip[:] = [cx0 + 4, cx0 + size - 4, cy0 + 4, cy0 + size - 4]
    rnd = random.Random(seed)
    cx, y0 = cx0 + size / 2, cy0
    twigs = []

    def grow(x, y, ang, length, depth):
        bend = rnd.uniform(-.12, .12) - droop * depth * .35
        ex, ey = x + math.cos(ang + bend) * length, y + math.sin(ang + bend) * length
        twigs.append(((x, y), (ex, ey), (7.0 - depth * 1.9) * s * 1.6, (3.4 - depth * .8) * s * 1.6, depth))
        if depth < 3:
            for k in range(3 if depth == 0 else 2):
                t = .26 + k * .25 + rnd.uniform(-.05, .05)
                sx, sy = x + (ex - x) * t, y + (ey - y) * t
                side = 1 if (k + depth) % 2 else -1
                grow(sx, sy, ang + bend + side * rnd.uniform(.5, .9), length * rnd.uniform(.42, .6), depth + 1)
    grow(cx, y0 + 10 * s, math.pi / 2 + lean, 700 * s, 0)
    ecx, ecy, erx, ery = cx, y0 + 560 * s, 430 * s * envelope / .82, 430 * s * envelope / .82
    for p0, p1, r0, r1, _ in twigs: A.stem(p0, p1, r0, r1, BARKC)

    def value(x, y):
        # the clump's own light: brighter up and to the left, darker low and toward the twig's base
        u = (x - ecx) / erx; v = (y - ecy) / ery
        return .80 + .14 * max(-1, min(1, v * .8 - u * .4)) - .10 * max(0, -v - .3)

    def tint():
        h = rnd.random()
        return (LEAF[0] + (h - .5) * .10, 1.0, LEAF[2] + (.5 - h) * .10)   # a little yellower or bluer leaf by leaf

    def leaves(spacing, lmin, lmax, bmin, bmax, spread, layer):
        for p0, p1, _, _, depth in twigs:
            L = math.hypot(p1[0] - p0[0], p1[1] - p0[1]); ang0 = math.atan2(p1[1] - p0[1], p1[0] - p0[0])
            n = max(1, int(L / spacing))
            for k in range(n):
                t = (k + .7) / (n + .4)
                x, y = p0[0] + (p1[0] - p0[0]) * t, p0[1] + (p1[1] - p0[1]) * t
                if y < y0 + 100 * s: continue
                side = 1 if (k + layer) % 2 else -1
                ang = ang0 + side * rnd.uniform(.5, 1.2) * spread - droop * .6
                Ln = rnd.uniform(lmin, lmax) * (1 - .2 * t)
                tipx, tipy = x + math.cos(ang) * Ln, y + math.sin(ang) * Ln
                if ((tipx - ecx) / erx) ** 2 + ((tipy - ecy) / ery) ** 2 > 1: continue
                wk = {'oak': .42, 'birch': .40}.get(kind, .34)
                A.leaf(x, y, ang, Ln, Ln * rnd.uniform(wk - .04, wk + .03), rnd.uniform(bmin, bmax) * value(x, y), tint(), kind)
            if depth >= 2:
                A.leaf(p1[0], p1[1], ang0 + rnd.uniform(-.25, .25) - droop * .4, lmax * .9, lmax * .32, bmax * value(*p1), tint(), kind)
    lmin, lmax = leaf_len[0] * s, leaf_len[1] * s
    for _ in range(fill):
        while True:
            fx, fy = rnd.uniform(-1, 1), rnd.uniform(-1, 1)
            if fx * fx + fy * fy < .62: break
        Ln = rnd.uniform(lmin * 1.0, lmax * .95)
        x, y = ecx + fx * erx * .9, ecy + fy * ery * .9
        A.leaf(x, y, rnd.uniform(0, math.tau), Ln, Ln * .36, rnd.uniform(.46, .56) * value(x, y), tint(), kind)
    leaves(spacing * 1.35 * s, lmin * 1.05, lmax * 1.05, .56, .66, 1.25, 0)     # the back layer
    if layers > 1: leaves(spacing * s, lmin, lmax, .70, .86, 1.0, 1)             # the front layer
    reg = A.img[cy0:cy0 + size, cx0:cx0 + size, 3]
    inside = ((A.XX[cy0:cy0 + size, cx0:cx0 + size] - ecx) / erx) ** 2 + ((A.YY[cy0:cy0 + size, cx0:cx0 + size] - ecy) / ery) ** 2 <= 1
    print('[se] %s cluster coverage %.2f' % (kind, float((reg[inside] > .35).mean())))


def frond(cx0, cy0, w, h, seed):
    """The spruce frond (w x h cell): a stem up the card with paired branchlets, each a solid needle bed under forward
    needle strokes; dark at the stem, pale new growth toward the upturned tips."""
    A.clip[:] = [cx0 + 6, cx0 + w - 6, cy0 + 6, cy0 + h - 6]
    rnd = random.Random(seed)
    cx = cx0 + w / 2
    base, tip = (cx, cy0 + 8), (cx + 6, cy0 + h - 20)
    n = 16
    for k in range(n):
        t = (k + .5) / n
        sx, sy = base[0] + (tip[0] - base[0]) * t, base[1] + (tip[1] - base[1]) * t
        reach = (w * .44) * min(1, (t + .05) * 3.0) * (1 - t) ** .7 + 36
        for side in (-1, 1):
            a = math.pi / 2 - side * (1.0 - .35 * t + rnd.uniform(-.06, .06))
            ex, ey = sx + math.cos(a) * reach, sy + math.sin(a) * reach + reach * .10   # the tips turn up
            A.lens((sx, sy), (ex, ey), 16 * (1 - .4 * t) + 7, (.34, .40, .33))
            L = reach
            for j in range(int(L / 6.0)):
                u = j * 6.0 / L
                px, py = sx + (ex - sx) * u, sy + (ey - sy) * u
                nl = (38 + 16 * (1 - t)) * (1 - .45 * u) + 10
                for s2 in (-1, 1):
                    tint = (.84, 1.0, .86) if u < .78 else (.92, 1.0, .74)
                    A.leaf(px, py, a + s2 * rnd.uniform(.55, .85), nl * rnd.uniform(.85, 1.1), 3.6, rnd.uniform(.42, .52) + .22 * u, tint, 'needle')
            A.stem((sx, sy), (ex, ey), 3.4, 1.4, BARKC)
            for j in range(int(L / 9)):
                u = j * 9 / L
                px, py = sx + (ex - sx) * u, sy + (ey - sy) * u
                A.leaf(px, py, a + rnd.uniform(-.35, .35), 30 * (1 - .4 * u), 3.2, rnd.uniform(.48, .58) + .16 * u, (.86, 1.0, .84), 'needle')
    A.stem(base, tip, 8, 2.5, BARKC)
    for j in range(170):
        u = j / 170
        px, py = base[0] + (tip[0] - base[0]) * u, base[1] + (tip[1] - base[1]) * u
        if py < cy0 + 30: continue
        for s2 in (-1, 1):
            A.leaf(px, py, math.pi / 2 - s2 * rnd.uniform(.5, .9), 34 * (1 - .5 * u) + 10, 3.4, rnd.uniform(.44, .54) + .16 * u, (.86, 1.0, .84), 'needle')
    reg = A.img[cy0:cy0 + h, cx0:cx0 + w, 3]
    print('[se] frond coverage %.2f' % float((reg > .35).mean()))


def fern(C, cx0, cy0, w, h, seed, tint=(.86, 1.0, .72), grain=1.0, clip=None, bend=1.2, n=34, pw=.075):
    """A fern frond up a w x h cell: a curved rachis with paired pinnae that shorten to the tip (C: the canvas; clip: the
    cell it may paint in, when the frond is offset inside a shared cell)."""
    C.clip[:] = list(clip) if clip else [cx0 + 3, cx0 + w - 3, cy0 + 3, cy0 + h - 3]
    rnd = random.Random(seed)
    x0, y0 = cx0 + w * .5, cy0 + 4
    n = int(n)
    pts = [(x0 + math.sin(k / n * abs(bend)) * w * .10 * (1 if bend > 0 else -1), y0 + (h - 14) * k / n) for k in range(n + 1)]
    for k in range(n):
        C.stem(pts[k], pts[k + 1], 3.2 * grain * (1 - k / n * .7), 3.2 * grain * (1 - (k + 1) / n * .7), (.44, .50, .30))
    for k in range(2, n):
        t = k / n
        px, py = pts[k]
        L = w * .30 * math.sin(math.pi * min(1, t * 1.02)) ** .7 + 4
        for side in (-1, 1):
            ang = math.pi / 2 - side * (1.05 - .45 * t) + rnd.uniform(-.06, .06)
            C.leaf(px, py, ang, L, L * pw + 1.4, rnd.uniform(.70, .84) * (.88 + .12 * t), tint, 'pinna')
    if not clip:
        reg = C.img[cy0:cy0 + h, cx0:cx0 + w, 3]
        print('[se] fern coverage %.2f' % float((reg > .35).mean()))


def grass_tuft(C, cx0, cy0, w, h, seed, blades=60, tall=.9, lean=.35, width=3.4, cols=((.50, .62, .36), (.86, 1.0, .70)), curl=0., seeds=0, seedcol=(.86, .80, .62)):
    """A tuft of grass in a w x h cell: blades fanning out of a narrow base at the bottom, long in the middle, short and
    leaning at the sides; the base darker (it sits in its own shade), the tips paler."""
    C.clip[:] = [cx0 + 2, cx0 + w - 2, cy0 + 1, cy0 + h - 2]
    rnd = random.Random(seed)
    order = sorted(range(blades), key=lambda k: rnd.random())
    for k in order:
        f = rnd.uniform(-1, 1)
        x = cx0 + w * .5 + f * w * .17
        hh = (h - 8) * tall * (1 - .55 * abs(f) ** 1.5) * rnd.uniform(.55, 1.0)
        ln = f * w * lean * rnd.uniform(.6, 1.1) + rnd.uniform(-8, 8)
        ln = max(-(x - cx0) + 14, min(cx0 + w - 14 - x, ln))   # the tip stays inside the cell (no straight cut at its edge)
        c0 = tuple(c * rnd.uniform(.86, 1.06) for c in cols[0]); c1 = tuple(min(1, c * rnd.uniform(.88, 1.05)) for c in cols[1])
        C.blade(x, cy0 + 1, hh, ln, width * rnd.uniform(.8, 1.25), c0, c1, curl=curl * rnd.uniform(-1, 1) * w * .25)
    for k in range(seeds):   # seed stems: a thin stalk and an oat-like head of spikelets
        x = cx0 + w * (.5 + rnd.uniform(-.14, .14))
        hh = (h - 6) * rnd.uniform(.88, 1.0)
        ln = rnd.uniform(-.12, .12) * w
        C.blade(x, cy0 + 1, hh, ln, 1.4, cols[0], seedcol)
        tx, ty = x + ln, cy0 + 1 + hh
        for j in range(7):
            u = j / 7
            C.ellipse(tx - ln * .12 * u + (j % 2 * 2 - 1) * 3.0, ty - u * h * .16, 2.2, 4.6, .3 * (j % 2 * 2 - 1), seedcol)


def flowers(C, cx0, cy0, w, h, seed, kind):
    """A spray of wildflowers in their own colours (drawn untinted): a few stems with leaves and heads."""
    C.clip[:] = [cx0 + 2, cx0 + w - 2, cy0 + 1, cy0 + h - 2]
    rnd = random.Random(seed)
    green0, green1 = (.30, .42, .20), (.46, .60, .30)
    n = {'daisy': 7, 'butter': 9, 'purple': 6, 'poppy': 5}[kind]
    for k in range(n):
        x = cx0 + w * (.5 + rnd.uniform(-.30, .30))
        hh = (h - 30) * rnd.uniform(.45, .9)
        ln = rnd.uniform(-.10, .10) * w
        C.blade(x, cy0 + 1, hh, ln, 1.8, green0, green1)
        for j in range(2):
            C.leaf(x + ln * .2, cy0 + hh * (.2 + .2 * j), math.pi / 2 + (j * 2 - 1) * rnd.uniform(.7, 1.1), hh * .28, hh * .06 + 2, .9, green1)
        tx, ty = x + ln, cy0 + 1 + hh
        if kind == 'daisy':
            for p in range(12):
                a = p / 12 * math.tau
                C.ellipse(tx + math.cos(a) * 6, ty + math.sin(a) * 3.2, 5.0, 1.8, a, (.97, .96, .92))
            C.ellipse(tx, ty, 3.6, 2.6, 0, (.95, .78, .18))
        elif kind == 'butter':
            for p in range(5):
                a = p / 5 * math.tau + .3
                C.ellipse(tx + math.cos(a) * 3.6, ty + math.sin(a) * 2.6, 3.6, 2.8, a, (1.0, .86, .10))
            C.ellipse(tx, ty, 2.0, 1.6, 0, (.86, .66, .06))
        elif kind == 'purple':
            for p in range(16):
                C.ellipse(tx + rnd.uniform(-5, 5), ty + rnd.uniform(-2, 6), 2.4, 3.4, rnd.uniform(0, 3), (.56, .30, .70))
        else:
            for p in range(4):
                a = p / 4 * math.tau + .6
                C.ellipse(tx + math.cos(a) * 4.5, ty + math.sin(a) * 3.0, 6.0, 4.4, a, (.86, .12, .08))
            C.ellipse(tx, ty, 2.2, 1.8, 0, (.12, .08, .06))


def herbs(C, cx0, cy0, w, h, seed, broad=True):
    """Low broad-leaved woodland herbs (or a bramble tangle): rosettes of wide leaves on short stalks."""
    C.clip[:] = [cx0 + 2, cx0 + w - 2, cy0 + 1, cy0 + h - 2]
    rnd = random.Random(seed)
    for k in range(26 if broad else 40):
        x = cx0 + w * (.5 + rnd.uniform(-.32, .32))
        hh = (h - 20) * rnd.uniform(.25, .62) * (1 - abs(x - cx0 - w * .5) / w)
        ang = math.pi / 2 + rnd.uniform(-1.0, 1.0)
        C.stem((x, cy0 + 1), (x + math.cos(ang) * hh * .6, cy0 + 1 + math.sin(ang) * hh * .6), 1.6, 1.0, (.42, .48, .28))
        L = hh * (.55 if broad else .32) + 10
        C.leaf(x + math.cos(ang) * hh * .55, cy0 + 1 + math.sin(ang) * hh * .55, ang + rnd.uniform(-.6, .6), L, L * (.42 if broad else .3),
               rnd.uniform(.62, .84), (.86, 1.0, .74), 'broad' if broad else 'oak')


def bark_strip(x0, w, h, birch=False):
    """Bark in a w x h strip at x0 (y 0..h), tiling in both directions: vertical furrows and plates (or birch: chalk white
    with dark horizontal lenticels and a few black diamond scars). Grey detail around 1 (the vertex colour is the bark hue)."""
    rnd = np.random.RandomState(7 if birch else 5)
    yy, xx = np.mgrid[0:h, 0:w].astype(np.float32)
    u = xx / w; v = yy / h
    def wave(fu, fv, ph): return np.sin((u * fu + v * fv) * math.tau + ph)
    if not birch:
        # long vertical furrows (a few per width) wandering slowly, cross-cut into plates
        wob = wave(0, 3, 0) * .05 + wave(1, 7, 1.3) * .03
        f = np.abs(np.sin((u + wob) * math.tau * 5))
        plates = np.abs(np.sin((v * 11 + np.floor((u + wob) * 5) * .37) * math.tau))
        ridge = np.clip(f * 1.4 - .25, 0, 1) * (.75 + .25 * np.clip(plates * 2, 0, 1))
        grain = wave(9, 61, .7) * .05 + wave(17, 93, 2.1) * .03
        val = .58 + .52 * ridge + grain
        rgb = np.stack([val * 1.02, val, val * .96], -1)
    else:
        val = np.full((h, w), 1.0, np.float32) + wave(3, 21, .3) * .03
        rgb = np.stack([val, val, val * .98], -1)
        for k in range(70):   # lenticels: short dark horizontal dashes
            cy, cxp = rnd.uniform(0, h), rnd.uniform(0, w)
            L, t = rnd.uniform(.12, .35) * w, rnd.uniform(1.5, 3.5)
            d = np.maximum(np.abs(((xx - cxp + w / 2) % w) - w / 2) - L / 2, 0) ** 2 / 4 + ((yy - cy) / t) ** 2
            rgb *= (1 - .55 * np.exp(-d))[..., None]
        for k in range(6):    # black scars where branches fell
            cy, cxp = rnd.uniform(0, h), rnd.uniform(0, w)
            d = (np.abs(((xx - cxp + w / 2) % w) - w / 2) / (w * .12)) + np.abs((yy - cy) / 18)
            rgb *= (1 - .78 * np.clip(1.2 - d, 0, 1))[..., None]
    A.img[0:h, x0:x0 + w, :3] = np.clip(rgb * .5, 0, 1)   # stored at half (the shader doubles it): headroom for the ridges
    A.img[0:h, x0:x0 + w, 3] = 1


# the cells
cluster(0, 1536, 512, 11, 'broad', (60, 86), 15, fill=200)
cluster(512, 1536, 512, 21, 'broad', (52, 78), 13, fill=140, envelope=.88, lean=.08)
cluster(0, 1024, 512, 31, 'oak', (64, 92), 15, fill=220)
cluster(512, 1024, 512, 41, 'birch', (40, 58), 9, fill=190, droop=.55, envelope=.84)
frond(1024, 1024, 1024, 1024, 12)
bark_strip(1344, 96, 1024)
bark_strip(1440, 96, 1024, birch=True)
fern(A, 1536, 512, 512, 512, 61)
grass_tuft(A, 1536, 0, 512, 512, 71, blades=90, tall=.92, lean=.42, width=5.5, cols=((.56, .66, .44), (.88, 1.0, .74)))
A.clip[:] = [0, W, 0, H]


def srgb_to_lin(c): return np.where(c <= .04045, c / 12.92, ((c + .055) / 1.055) ** 2.4)
top = A.img[1024:2048]
cov = top[..., 3] > .35
LEAF_MEAN = float((srgb_to_lin(top[..., :3][cov]) @ np.array([.3, .59, .11], np.float32)).mean())
print('[se] LEAF_MEAN2 %.3f (RenderResources.FoliageLeafMean2)' % LEAF_MEAN)

# the grass atlas
G = Canvas(1024, 1024)
CELL = 256
def gcell(col, row): return col * CELL, row * CELL
lush = ((.52, .64, .40), (.88, 1.0, .74))
grass_tuft(G, *gcell(0, 3), CELL, CELL, 101, blades=70, tall=.86, lean=.40, width=3.0, cols=lush)
grass_tuft(G, *gcell(1, 3), CELL, CELL, 102, blades=56, tall=.70, lean=.55, width=3.6, cols=lush, curl=.4)
grass_tuft(G, *gcell(2, 3), CELL, CELL, 103, blades=80, tall=.95, lean=.30, width=2.6, cols=lush, seeds=2)
grass_tuft(G, *gcell(3, 3), CELL, CELL, 104, blades=46, tall=.62, lean=.60, width=4.2, cols=lush, curl=.6)
dry = ((.66, .64, .46), (.97, .95, .80))
grass_tuft(G, *gcell(0, 2), CELL, CELL, 201, blades=60, tall=.92, lean=.35, width=2.2, cols=dry, curl=.5, seeds=3)
grass_tuft(G, *gcell(1, 2), CELL, CELL, 202, blades=50, tall=.70, lean=.60, width=2.6, cols=dry, curl=.9)
grass_tuft(G, *gcell(2, 2), CELL, CELL, 203, blades=40, tall=.98, lean=.25, width=1.9, cols=dry, seeds=5)
grass_tuft(G, *gcell(3, 2), CELL, CELL, 204, blades=64, tall=.55, lean=.70, width=2.8, cols=dry, curl=1.2)
flowers(G, *gcell(0, 1), CELL, CELL, 301, 'daisy')
flowers(G, *gcell(1, 1), CELL, CELL, 302, 'butter')
flowers(G, *gcell(2, 1), CELL, CELL, 303, 'purple')
flowers(G, *gcell(3, 1), CELL, CELL, 304, 'poppy')
for k in range(3):   # a fern clump: three fronds fanning from one crown
    fern(G, (k - 1) * 40, 0, CELL, int(CELL * (.80 + .12 * (k == 1))), 401 + k, grain=.7, clip=(2, CELL - 2, 1, CELL - 2), bend=(k - 1) * 1.6 + .3, n=17, pw=.045)
for k in range(2):   # bracken: two taller, paler fronds
    fern(G, CELL + (k * 2 - 1) * 28, 0, CELL, CELL - 6, 411 + k, tint=(.92, 1.0, .66), grain=.7, clip=(CELL + 2, 2 * CELL - 2, 1, CELL - 2), bend=(k * 2 - 1) * 1.4, n=17, pw=.045)
herbs(G, *gcell(2, 0), CELL, CELL, 421, broad=True)
herbs(G, *gcell(3, 0), CELL, CELL, 422, broad=False)
G.clip[:] = [0, 1024, 0, 1024]
gcov = G.img[..., 3] > .35
tufts = np.zeros(gcov.shape, bool); tufts[512:1024] = True; tufts[0:256] = True
GRASS_MEAN = float((srgb_to_lin(G.img[..., :3][gcov & tufts]) @ np.array([.3, .59, .11], np.float32)).mean())
print('[se] GRASS_MEAN %.3f (RenderResources.GrassLeafMean)' % GRASS_MEAN)

# ------------------------------------------------------------------ meshes (Unity space: y up)
def norm(v):
    l = math.sqrt(v[0] ** 2 + v[1] ** 2 + v[2] ** 2) or 1
    return (v[0] / l, v[1] / l, v[2] / l)
def add(a, b, s=1): return (a[0] + b[0] * s, a[1] + b[1] * s, a[2] + b[2] * s)
def sub(a, b): return (a[0] - b[0], a[1] - b[1], a[2] - b[2])
def mul(a, s): return (a[0] * s, a[1] * s, a[2] * s)
def cross(a, b): return (a[1] * b[2] - a[2] * b[1], a[2] * b[0] - a[0] * b[2], a[0] * b[1] - a[1] * b[0])
def dot(a, b): return a[0] * b[0] + a[1] * b[1] + a[2] * b[2]
def c8(col, k=1., a=1.): return tuple(int(255 * max(0, min(1, ch * k))) for ch in col) + (int(255 * max(0, min(1, a))),)
def rot(v, axis, ang):   # Rodrigues
    axis = norm(axis); c, s = math.cos(ang), math.sin(ang)
    return add(add(mul(v, c), mul(cross(axis, v), s)), mul(axis, dot(axis, v) * (1 - c)))


class Mesh:
    def __init__(self, name): self.name, self.v, self.i = name, [], []

    def vert(self, p, n, c, s, uv):
        if len(c) == 3: c = c + (255,)
        self.v.append((p, n, c, s, uv)); return len(self.v) - 1

    def tube(self, pts, radii, sides, col, marks=None, uv_rect=None):
        """A tapered tube along pts; bark UVs: u wraps once per ~.06 of girth, v runs with the length."""
        rings = []
        length = 0.
        girth = max(1., round(math.tau * radii[0] / .065))
        for k, (p, r) in enumerate(zip(pts, radii)):
            if k: length += math.sqrt(sum((a - b) ** 2 for a, b in zip(pts[k], pts[k - 1])))
            d = norm(tuple(b - a for a, b in zip(pts[max(0, k - 1)], pts[min(len(pts) - 1, k + 1)])))
            side = norm(cross(d, (0, 0, 1) if abs(d[2]) < .9 else (1, 0, 0)))
            up = cross(side, d)
            ring = []
            shade = .70 + .30 * (k / max(1, len(pts) - 1))
            if marks: shade *= marks(k)
            for j in range(sides + 1):
                a = j / sides * math.tau
                n = add(tuple(x * math.cos(a) for x in side), tuple(x * math.sin(a) for x in up))
                ring.append(self.vert(add(p, n, r), n, c8(col, shade), BARKS, (j / sides * girth, length * 1.6)))
            rings.append(ring)
        for k in range(len(rings) - 1):
            for j in range(sides):
                a, b = rings[k][j], rings[k][j + 1]
                c, d = rings[k + 1][j], rings[k + 1][j + 1]
                self.i += [a, c, b, b, c, d]

    def card(self, center, right, up, uv0, uv1, normal_of, col, surface=FOLIAGE, normal=None):
        corners = [add(add(center, right, -1), up, -1), add(add(center, right, 1), up, -1),
                   add(add(center, right, 1), up, 1), add(add(center, right, -1), up, 1)]
        uvs = [(uv0[0], uv0[1]), (uv1[0], uv0[1]), (uv1[0], uv1[1]), (uv0[0], uv1[1])]
        ids = [self.vert(p, normal if normal is not None else normal_of(p), col(p), surface, uv) for p, uv in zip(corners, uvs)]
        self.i += [ids[0], ids[1], ids[2], ids[0], ids[2], ids[3]]

    def tris(self): return len(self.i) // 3

    def bounds(self):
        xs = [p[0] for p, *_ in self.v]; ys = [p[1] for p, *_ in self.v]; zs = [p[2] for p, *_ in self.v]
        return min(xs), max(xs), min(ys), max(ys), min(zs), max(zs)

    def write(self, prefix=None):
        prefix = PREFIX if prefix is None else prefix
        os.makedirs(OUT, exist_ok=True)
        with open(os.path.join(OUT, prefix + self.name + '.bytes'), 'wb') as fh:
            fh.write(b'SEM1'); fh.write(struct.pack('<II', len(self.v), len(self.i)))
            for p, *_ in self.v: fh.write(struct.pack('<3f', *p))
            for _, n, *_ in self.v: fh.write(struct.pack('<3f', *n))
            for _, _, c, *_ in self.v: fh.write(struct.pack('<4B', *c))
            for _, _, _, s, _ in self.v: fh.write(struct.pack('<f', float(s)))
            for *_, uv in self.v: fh.write(struct.pack('<2f', *uv))
            fh.write(struct.pack('<%dI' % len(self.i), *self.i))
        print('[se] %-24s %5d verts %4d tris' % (prefix + self.name, len(self.v), self.tris()))


def R(x0, y0, x1, y1, inset=4):   # an atlas rectangle in pixels -> uv (u0, v0), (u1, v1)
    return ((x0 + inset) / W, (y0 + inset) / H), ((x1 - inset) / W, (y1 - inset) / H)
BL_A, BL_B = R(0, 1536, 512, 2048), R(512, 1536, 1024, 2048)
OAKC, BIRCHC = R(0, 1024, 512, 1536), R(512, 1024, 1024, 1536)
SPRIG = R(1024, 1024, 2048, 2048)
FERNC, SKIRT = R(1536, 512, 2048, 1024), R(1536, 0, 2048, 512)

BARK = (.56, .45, .36)       # warm grey-brown (SE/Foliage keeps surface 13 untinted)
BIRCH = (.90, .88, .84)
CROWN = (.88, .92, .82)


def crown_tree(name, lobes, cards, sides, trunk_h, trunk_r, cells, seed=5, size=(.07, .095), limbs=6, flare=True,
               bark=BARK, marks=None, hang=0., card_scale=1., dead=1, crossed=True, twigs=2, sub=2, spray=.14):
    """An open broadleaf: a trunk forking into limbs that carry a few separate clumps (sky and ground show between them).
    Each clump is a main mass and `sub` smaller lobes pushed outward and up, so its outline is lumpy, not a ball. Cards sit
    on the clump's outer shell, each rolled at random about its outward axis (no regular rows), cells mixed per card.
    Normals: the clump's sphere, lifted toward the sky and blended a little with the whole crown's. Vertex value: a lit
    top over a shaded underside and darker toward the clump's heart and the lower crown (the shader adds the light).
    foliage round 2: each lobe has its own hue and value (a crown is never one green), vertex ALPHA carries the canopy's
    ambient occlusion (deep inside the crown and under the clumps dark, the sunlit outer shell 1: SE/Foliage darkens the
    sky light and part of the sun there, so a crown has visible depth), and a few larger single 'spray' cards stand out of
    each lobe's shell so the outline is ragged, not a row of balls."""
    r = random.Random(seed)
    t = Mesh(name)
    spine = [(0, 0, 0), (.006, trunk_h * .25, .002), (.014, trunk_h * .5, -.006), (.010, trunk_h * .78, .004), (.0, trunk_h, .01)]
    t.tube(spine, [trunk_r, trunk_r * .80, trunk_r * .68, trunk_r * .58, trunk_r * .45], sides, bark, marks)
    if flare:
        for k in range(4):   # root flare into the ground
            a = k * math.pi / 2 + .4
            t.tube([(math.cos(a) * trunk_r * 1.9, -.014, math.sin(a) * trunk_r * 1.9), (math.cos(a) * trunk_r * .9, trunk_r * .7, math.sin(a) * trunk_r * .9),
                    (math.cos(a) * trunk_r * .3, trunk_r * 1.9, math.sin(a) * trunk_r * .3)], [trunk_r * .30, trunk_r * .40, trunk_r * .42], 4, bark)
    # the clumps and their lobes
    clumps = []
    for (c, rad) in lobes:
        parts = [(c, rad)]
        for k in range(sub):
            a = r.uniform(0, math.tau)
            out = norm((math.cos(a), r.uniform(.1, .6), math.sin(a)))
            pr = tuple(x * r.uniform(.44, .70) for x in rad)
            pc = (c[0] + out[0] * rad[0] * .62, c[1] + out[1] * rad[1] * .55, c[2] + out[2] * rad[2] * .62)
            parts.append((pc, pr))
        clumps.append((c, rad, parts))
    lo = [l[0][1] - l[1][1] for l in lobes]; hi = [l[0][1] + l[1][1] for l in lobes]
    cy = (min(lo) + max(hi)) / 2; ry = (max(hi) - min(lo)) / 2
    cx_all = sum(l[0][0] for l in lobes) / len(lobes); cz_all = sum(l[0][2] for l in lobes) / len(lobes)
    span = max(max(abs(l[0][0] - cx_all) + l[1][0], abs(l[0][2] - cz_all) + l[1][2]) for l in lobes)
    lsides = 5 if sides > 5 else 3
    for (c, rad, parts) in clumps[:limbs]:   # a limb into every clump from a fork on the trunk, a twig into each lobe
        start = (0, min(trunk_h * (.62 + r.uniform(0, .3)), c[1] - rad[1] * .4), 0)
        mid = (c[0] * .55, (start[1] + c[1]) * .5 + .015, c[2] * .55)
        end = (c[0], c[1] - rad[1] * .15, c[2])
        t.tube([start, mid, end], [trunk_r * .48, trunk_r * .32, trunk_r * .16], lsides, bark)
        if twigs:
            for (pc, pr) in parts[1:1 + twigs]:
                t.tube([mid, (pc[0] * .8 + mid[0] * .2, pc[1] - pr[1] * .3, pc[2] * .8 + mid[2] * .2)], [trunk_r * .18, trunk_r * .06], 3, bark)
    for k in range(dead):   # a dead bare branch reaching out of the crown between the clumps
        a = r.uniform(0, math.tau)
        start = (0, trunk_h * r.uniform(.78, .95), 0)
        reach = span * r.uniform(.62, .75)
        mid = (math.cos(a) * reach * .55, start[1] + .07, math.sin(a) * reach * .55)
        end = (math.cos(a + .3) * reach, start[1] + .13, math.sin(a + .3) * reach)
        twig = (math.cos(a - .4) * reach * .8, start[1] + .19, math.sin(a - .4) * reach * .8)
        t.tube([start, mid, end], [trunk_r * .26, trunk_r * .16, trunk_r * .05], 3, bark)
        t.tube([mid, twig], [trunk_r * .11, trunk_r * .04], 3, bark)

    vol = [p[1][0] * p[1][1] * p[1][2] for cl in clumps for p in cl[2]]
    total = sum(vol)
    for (c, rad, parts) in clumps:
        for (pc, pr) in parts:
            n = max(4, int(round(cards * pr[0] * pr[1] * pr[2] / total)))

            def normal_of(p, c=c, rad=rad, pc=pc, pr=pr):
                own = norm(((p[0] - pc[0]) / pr[0], (p[1] - pc[1]) / pr[1] + .25, (p[2] - pc[2]) / pr[2]))
                clump = norm(((p[0] - c[0]) / rad[0], (p[1] - c[1]) / rad[1] + .3, (p[2] - c[2]) / rad[2]))
                whole = norm(((p[0] - cx_all) / span, (p[1] - cy) / ry + .4, (p[2] - cz_all) / span))
                return norm(add(add(mul(own, .45), mul(clump, .35)), mul(whole, .20)))

            lobe_h = r.uniform(-1, 1); lobe_v = r.uniform(-1, 1)               # this lobe's own hue (yellower / bluer) and value

            def shade(p, c=c, rad=rad, pc=pc, pr=pr, lobe_h=lobe_h, lobe_v=lobe_v):
                v = max(-1., min(1., (p[1] - c[1]) / (rad[1] * 1.2)))          # the clump's top (1) to underside (-1)
                d = math.sqrt(sum(((p[j] - pc[j]) / pr[j]) ** 2 for j in range(3)))
                under = max(0., min(1., (cy - p[1]) / ry))                     # the lower crown in the upper clumps' shade
                k = .52 + .26 * (v * .5 + .5) + .12 * min(1, d) - .08 * under + lobe_v * .07
                h = r.random() - .5 + lobe_h * .9
                col = (CROWN[0] + h * .085, CROWN[1] - abs(h) * .02, CROWN[2] - h * .10)
                # canopy occlusion: how deep in the whole crown, in its lobe, and under the clump
                shell = math.sqrt(((p[0] - cx_all) / span) ** 2 + ((p[1] - cy) / ry) ** 2 + ((p[2] - cz_all) / span) ** 2)
                sh = max(0., min(1., (shell - .22) / .70)); sh = sh * sh * (3 - 2 * sh)
                ao = (.16 + .84 * sh) * (.58 + .42 * min(1, d)) * (.70 + .30 * (v * .5 + .5)) * (1 - .30 * under)
                return c8(col, k, max(.10, min(1., ao * 1.12)))

            for _ in range(n):
                while True:
                    d = (r.uniform(-1, 1), r.uniform(-1, 1), r.uniform(-1, 1))
                    l = math.sqrt(sum(x * x for x in d))
                    if .2 < l <= 1: break
                s = l ** .3
                p = (pc[0] + d[0] / l * s * pr[0] * .86, pc[1] + d[1] / l * s * pr[1] * .86, pc[2] + d[2] / l * s * pr[2] * .86)
                out = norm(((p[0] - pc[0]) / pr[0], (p[1] - pc[1]) / pr[1] * .7 + .18 - hang, (p[2] - pc[2]) / pr[2]))
                side = norm(cross(out, (0, 1, 0) if abs(out[1]) < .95 else (1, 0, 0)))
                side = rot(side, out, r.uniform(-1.2, 1.2))   # rolled about its outward axis
                sz = r.uniform(*size) * card_scale * (1.15 if d[1] / l < -.3 else 1.0)
                up = mul(out, sz); right = mul(side, sz * .95)
                cen = add(p, out, sz * .28)
                cell = cells[r.randrange(len(cells))]
                t.card(cen, right, up, cell[0], cell[1], normal_of, shade)
                if crossed:
                    right2 = mul(norm(cross(out, side)), sz * .9)
                    t.card(cen, right2, up, cell[0], cell[1], normal_of, shade)
            for _ in range(int(round(n * spray))):   # ragged outline: a larger single card standing out of the lobe's shell
                a = r.uniform(0, math.tau); el = r.uniform(-.35, .85)
                d = norm((math.cos(a) * math.cos(el), math.sin(el), math.sin(a) * math.cos(el)))
                p = (pc[0] + d[0] * pr[0] * 1.02, pc[1] + d[1] * pr[1] * 1.0, pc[2] + d[2] * pr[2] * 1.02)
                out = norm((d[0], d[1] * .7 + .22 - hang, d[2]))
                side = rot(norm(cross(out, (0, 1, 0) if abs(out[1]) < .95 else (1, 0, 0))), out, r.uniform(-1.2, 1.2))
                sz = r.uniform(*size) * card_scale * 1.28
                cell = cells[r.randrange(len(cells))]
                t.card(add(p, out, sz * .45), mul(side, sz * .95), mul(out, sz), cell[0], cell[1], normal_of, shade)
    return t


def spruce(name, tiers, arms, crossed=True, seed=9, height=1.12, reach0=.19, sides=6, stubs=True):
    """A Norway spruce: tiers of drooping, layered fronds around a straight leader, a narrow cone with sky between the
    tiers (about 1 branch in 6 missing), lower tiers longer and heavier, dead stubs low on the stem, an upright spire."""
    r = random.Random(seed)
    t = Mesh(name)
    hs = height
    t.tube([(0, -.01, 0), (0, .3 * hs, .004), (.004, .7 * hs, 0), (0, height, 0)], [.030, .022, .011, .002], sides, (.42, .33, .27))
    if stubs:
        for k in range(7):   # dead lower branches: thin grey stubs
            a = k * 2.39996; y = (.05 + k * .022) * hs
            t.tube([(0, y, 0), (math.cos(a) * .07, y - .012, math.sin(a) * .07)], [.004, .0012], 3, (.46, .42, .38))

    def outward(p): return norm((p[0], .42 + (p[1] - .5 * hs) / hs * .35, p[2]))

    arm_tone = [0.]

    def shade(p):
        # foliage round 2: the value a little flatter (the occlusion in alpha does the depth), each arm its own tone, and
        # the occlusion: dark at the stem and under the tier above, the tips in the light
        reach = math.hypot(p[0], p[2]); top = p[1] / hs
        k = .50 + .32 * min(1, reach / .13) + .12 * top + arm_tone[0] * .07
        ao = (.18 + .82 * min(1, reach / .15) ** 1.3) * (.80 + .20 * top)
        return c8((.80 + arm_tone[0] * .03, .86, .80 - arm_tone[0] * .04), k, max(.1, min(1, ao)))

    for k in range(tiers):
        f = k / tiers
        y = (.07 + f * .84) * hs
        reach = reach0 * (1 - f) ** .9 + .03
        for j in range(arms):
            if k > 1 and r.random() < .15: continue
            arm_tone[0] = r.uniform(-1, 1)
            a = j * math.tau / arms + k * 1.21 + r.uniform(-.2, .2)
            radial = (math.cos(a), 0, math.sin(a))
            reach_j = reach * r.uniform(.85, 1.12)
            droop = -.52 - .24 * (1 - f)
            along = norm((radial[0], droop * .55 + .16, radial[2]))
            side = norm(cross(along, (0, 1, 0)))
            flat = norm(add(side, (0, 1, 0), .70 if k % 2 else -.70))
            half = reach_j * .60
            up = mul(along, half); right = mul(flat, half * .98)
            cen = add((0, y + r.uniform(-.012, .012), 0), along, half * .92)
            t.card(cen, right, up, SPRIG[0], SPRIG[1], outward, shade)
            if crossed:
                tilt = norm(add(cross(along, flat), flat, .4))
                t.card(add(cen, (0, -.012, 0)), mul(tilt, half * .72), up, SPRIG[0], SPRIG[1], outward, shade)
    for a in (0, math.pi / 3, 2 * math.pi / 3):   # the leader's upright spire
        right = (math.cos(a) * .03, 0, math.sin(a) * .03)
        lean = r.uniform(-.010, .010)
        t.card((lean, height - .05, -lean), right, (lean, .06, 0), SPRIG[0], SPRIG[1], outward, shade)
    return t


def narrow(lobes, k=.85, kr=.9):
    return [((c[0] * k, c[1], c[2] * k), (r[0] * kr, r[1], r[2] * kr)) for c, r in lobes]


SPECIES = []
# foliage round 2: more lobes of unequal size (a big leader mass, a heavy low limb reaching out to one side, a small high
# knot), so the crown's outline is asymmetric and lumpy instead of a ring of equal balls
BROAD = narrow([((0, .86, .02), (.14, .10, .12)), ((.25, .65, .05), (.12, .09, .10)), ((-.22, .68, -.09), (.10, .09, .10)),
                ((.04, .58, -.24), (.10, .08, .09)), ((-.08, .53, .22), (.09, .07, .09)), ((.31, .50, -.13), (.08, .06, .07)),
                ((-.10, 1.0, -.04), (.07, .06, .07))])
SPECIES.append(('Broadleaf', crown_tree('TreeBroadleaf', BROAD, 186, 8, .44, .040, (BL_A, BL_B), size=(.050, .073), limbs=7, sub=3),
                crown_tree('TreeBroadleafLo', BROAD, 40, 5, .44, .040, (BL_A, BL_B), limbs=5, flare=False, card_scale=1.45, size=(.06, .08), dead=0, twigs=0, sub=1)))
SPECIES.append(('Fir', spruce('TreeFir', 17, 8), spruce('TreeFirLo', 9, 6, sides=4, stubs=False)))
POPLAR = [((0, .44, .02), (.075, .10, .075)), ((.02, .63, -.01), (.085, .12, .085)), ((-.015, .84, .015), (.075, .11, .075)), ((.005, 1.01, 0), (.05, .08, .05))]
SPECIES.append(('Poplar', crown_tree('TreePoplar', POPLAR, 160, 8, .30, .032, (BL_B,), seed=7, size=(.046, .064), dead=0, sub=1),
                crown_tree('TreePoplarLo', POPLAR, 44, 5, .30, .032, (BL_B,), seed=7, limbs=4, flare=False, card_scale=1.35, size=(.055, .07), dead=0, twigs=0, sub=1)))
OAK = narrow([((0, .66, 0), (.17, .09, .16)), ((.32, .53, .07), (.12, .07, .11)), ((-.30, .55, -.06), (.12, .07, .12)),
              ((.04, .51, .30), (.11, .07, .10)), ((-.07, .53, -.29), (.11, .07, .10)), ((.20, .74, -.16), (.09, .06, .08)),
              ((-.36, .44, .17), (.08, .05, .08))], .86, .92)
SPECIES.append(('Oak', crown_tree('TreeOak', OAK, 196, 8, .40, .058, (OAKC, OAKC, BL_A), seed=11, size=(.055, .080), dead=2, limbs=7, sub=3),
                crown_tree('TreeOakLo', OAK, 44, 5, .40, .058, (OAKC,), seed=11, limbs=5, flare=False, card_scale=1.4, size=(.07, .09), dead=0, twigs=0, sub=1)))
BIRCHL = [((0, .70, 0), (.10, .12, .10)), ((.13, .55, .05), (.08, .09, .08)), ((-.11, .58, -.06), (.08, .10, .08)), ((.02, .87, .01), (.06, .07, .06))]
def birch_marks(k): return .55 if k in (1, 3) else 1.0
SPECIES.append(('Birch', crown_tree('TreeBirch', BIRCHL, 150, 7, .64, .024, (BIRCHC,), seed=13, size=(.046, .064), bark=BIRCH, marks=birch_marks, hang=.55, dead=1),
                crown_tree('TreeBirchLo', BIRCHL, 42, 5, .64, .024, (BIRCHC,), seed=13, limbs=4, flare=False, card_scale=1.35, size=(.055, .07), bark=BIRCH, marks=birch_marks, hang=.55, dead=0, twigs=0, sub=1)))

# ------------------------------------------------------------------ shrubs
SGREEN = (.86, .90, .80); SDARK = (.30, .40, .30); SDRY = (.80, .82, .70); SNOW = (.97, .98, 1.0)


def shrub(name, lobes, per_lobe, stems, cells, size=(.13, .18), seed=3, snow=None, skirt=10, crossed=True, twigs=0, region=None):
    """A shrub that grows out of the ground: a low, irregular mound of leaf-cluster cards on short woody stems, wider than
    tall and heaviest at the bottom, its lower leaves hanging to the ground and a skirt of grass and fern fronds round
    its foot leaning out into the field (no floating ball: the base is hidden in growth and darkened into the soil)."""
    r = random.Random(seed)
    m = Mesh(name)
    rx = max(max(abs(c[0]) + rad[0], abs(c[2]) + rad[2]) for c, rad in lobes)
    top = max(c[1] + rad[1] for c, rad in lobes); cy = top * .45
    for k in range(stems):
        c, rad = lobes[k % len(lobes)]
        a = (r.uniform(-.04, .04), -.01, r.uniform(-.04, .04))
        b = (c[0] * .75 + r.uniform(-.05, .05), c[1] * (.5 + r.uniform(0, .3)), c[2] * .75 + r.uniform(-.05, .05))
        m.tube([a, b], [.022, .008], 3, (.56, .44, .34))
        for j in range(twigs):
            tt = .45 + .25 * j; p = tuple(x + (y - x) * tt for x, y in zip(a, b))
            m.tube([p, add(p, (r.uniform(-.18, .18), r.uniform(.08, .2), r.uniform(-.18, .18)))], [.009, .003], 3, (.56, .44, .34))

    def mound_out(p): return norm((p[0] / rx, (p[1] - cy) / max(.01, top - cy) + .35, p[2] / rx))
    for (c, rad) in lobes:
        def normal_of(p, c=c, rad=rad):
            lob = norm(((p[0] - c[0]) / rad[0], (p[1] - c[1]) / rad[1] + .25, (p[2] - c[2]) / rad[2]))
            return norm(add(lob, mound_out(p), 1.2))

        lobe_h, lobe_v = r.uniform(-1, 1), r.uniform(-1, 1)   # foliage round 2: each lobe its own hue and value

        def shade(p, c=c, rad=rad, lobe_h=lobe_h, lobe_v=lobe_v):
            d_lobe = math.sqrt(sum(((p[j] - c[j]) / rad[j]) ** 2 for j in range(3)))
            ground = max(0, min(1, p[1] / (top * .55)))                 # darker toward the soil
            k = (.52 + .18 * min(1, d_lobe) + .20 * max(-1, min(1, p[1] / top - .2)) + lobe_v * .06) * (.80 + .20 * ground)
            # occlusion (vertex alpha): the mound's heart and its foot dark, the outer top in the light
            mo = math.sqrt((p[0] / rx) ** 2 + ((p[1] - cy) / max(.01, top - cy)) ** 2 + (p[2] / rx) ** 2)
            ao = (.22 + .78 * min(1, d_lobe)) * (.40 + .60 * ground) * (.55 + .45 * min(1, mo))
            ao = max(.1, min(1, ao * 1.15))
            h = r.random() - .5 + lobe_h * .8
            base = (SGREEN[0] + h * .08, SGREEN[1], SGREEN[2] - h * .09) if snow is None else SDARK
            if snow is None: return c8(base, k, ao)
            f = max(0, min(1, (p[1] / top - .55) / .3)) * max(0, min(1, d_lobe * 1.3))
            return c8(tuple(a + (b - a) * f for a, b in zip(base, snow)), k + (1 - k) * f * .8, ao + (1 - ao) * f)
        for _ in range(per_lobe):
            while True:
                d = (r.uniform(-1, 1), r.uniform(-.7, 1), r.uniform(-1, 1))
                l = math.sqrt(sum(x * x for x in d))
                if .3 < l <= 1: break
            s = l ** .35
            p = (c[0] + d[0] / l * s * rad[0] * .88, max(.025, c[1] + d[1] / l * s * rad[1] * .88), c[2] + d[2] / l * s * rad[2] * .88)
            out = norm(((p[0] - c[0]) * .7 + p[0] * .4, (p[1] - c[1]) * .6 + .15, (p[2] - c[2]) * .7 + p[2] * .4))
            if p[1] < top * .3: out = norm(add(out, (0, -.5, 0)))   # the lowest leaves hang down to the ground
            side = norm(cross(out, (0, 1, 0) if abs(out[1]) < .95 else (1, 0, 0)))
            side = rot(side, out, r.uniform(-1.0, 1.0))
            sz = r.uniform(*size)
            up = mul(out, sz); right = mul(side, sz * .95)
            cen = add(p, out, sz * .40)
            cell = (region or cells)[r.randrange(len(region or cells))]
            m.card(cen, right, up, cell[0], cell[1], normal_of, shade)
            if crossed:
                m.card(cen, mul(norm(cross(out, side)), sz * .9), up, cell[0], cell[1], normal_of, shade)
    # the skirt: grass tufts and fern fronds round the foot, leaning outward, rooted a little below the ground
    for k in range(skirt):
        a = k / max(1, skirt) * math.tau + r.uniform(-.3, .3)
        rr = rx * r.uniform(.55, .95)
        base = (math.cos(a) * rr, -.02, math.sin(a) * rr)
        outdir = (math.cos(a), 0, math.sin(a))
        fern_card = (k % 3 == 1) and snow is None
        hgt = (top * r.uniform(.34, .50)) if not fern_card else top * r.uniform(.42, .58)
        lean = .55 if fern_card else .30
        upv = norm(add((0, 1, 0), outdir, lean)); upv = mul(upv, hgt * .5)
        right = mul(norm(cross((0, 1, 0), outdir)), hgt * (.55 if fern_card else .75))
        cen = add(base, upv)
        col = lambda p, hb=base[1]: c8(SGREEN if snow is None else SDRY, .55 + .40 * max(0, min(1, (p[1] - hb) / max(.01, hgt))), .35 + .65 * max(0, min(1, (p[1] - hb) / max(.01, hgt))))
        nrm = norm(add((0, 1, 0), outdir, .5))
        cell = FERNC if fern_card else SKIRT
        m.card(cen, right, upv, cell[0], cell[1], None, col, normal=nrm)
    return m


def shrub_far(name, width, height, cell, col, top_col=None):
    m = Mesh(name)
    shade = lambda p: c8(col, .58 + .42 * min(1, p[1] / height))
    nrm = lambda p: norm((p[0] * 1.5, .9, p[2] * 1.5))
    for a in (.4, .4 + math.pi / 2):
        m.card((0, height * .5 - .01, 0), (math.cos(a) * width / 2, 0, math.sin(a) * width / 2), (0, height * .5, 0), cell[0], cell[1], nrm, shade)
    m.card((0, height * .78, 0), (width * .42, 0, 0), (0, 0, width * .42), cell[0], cell[1], lambda p: (0, 1, 0), (lambda p: c8(top_col)) if top_col else shade)
    return m


# foliage round 2: an uneven bush (a taller back mass, a low lobe sprawling out at the front, a knot standing up), not a dome
def fern_clump(name, fronds, seed, herbs=3, lo=False):
    """foliage round 2: forest-floor undergrowth for wood edges and glades (ShrubFern, its own batch): a fern crown of
    fronds arching out from one root, low bramble and herb leaves at its foot, a few grass blades. About .25 tall in model
    units (well under a man at the game's scale: it never hides infantry). Vertex alpha: occlusion, dark at the crown."""
    r = random.Random(seed)
    m = Mesh(name)
    FERN = (.80, .96, .62)
    for k in range(fronds):
        a = k / fronds * math.tau + r.uniform(-.35, .35)
        outd = (math.cos(a), 0, math.sin(a))
        ln = r.uniform(.20, .30) * (1.0 if k % 3 else 1.18)
        tilt = r.uniform(.70, 1.05)                                   # from the vertical: the fronds arch outward
        up = norm(add(mul((0, 1, 0), math.cos(tilt)), outd, math.sin(tilt)))
        side = norm(cross(up, (0, 1, 0))) if abs(up[1]) < .98 else (1, 0, 0)
        side = rot(side, up, r.uniform(-.5, .5))                      # the frond's face turned toward the sky a little
        half = mul(up, ln * .5); right = mul(side, ln * .30)
        cen = add((outd[0] * .012, -.008, outd[2] * .012), half)
        col = lambda p: c8((FERN[0] + r.uniform(-.04, .04), FERN[1], FERN[2]), .62 + .30 * max(0, min(1, p[1] / .2)),
                           .30 + .70 * max(0, min(1, math.hypot(p[0], p[2]) / .22)))
        nrm = norm(add((0, 1, 0), outd, .6))
        m.card(cen, right, half, FERNC[0], FERNC[1], None, col, normal=nrm)
    for k in range(herbs):   # bramble and herb leaves: low clusters, almost flat, at the foot
        a = r.uniform(0, math.tau); rr = r.uniform(.05, .14)
        p = (math.cos(a) * rr, .03, math.sin(a) * rr)
        sz = r.uniform(.07, .10)
        upv = norm((math.cos(a) * .8, .6, math.sin(a) * .8)); upv = mul(upv, sz)
        right = mul(norm(cross((0, 1, 0), (math.cos(a), 0, math.sin(a)))), sz)
        cell = BL_A if k % 2 else OAKC
        m.card(p, right, upv, cell[0], cell[1], None, lambda q: c8((.74, .86, .62), .70, .45 + .4 * max(0, min(1, q[1] / .08))), normal=norm((math.cos(a) * .4, 1, math.sin(a) * .4)))
    for k in range(0 if lo else 2):   # a few grass blades through it
        a = r.uniform(0, math.tau)
        base = (math.cos(a) * .10, -.01, math.sin(a) * .10)
        upv = (0, .10, 0); right = mul(norm(cross((0, 1, 0), (math.cos(a), 0, math.sin(a)))), .09)
        m.card(add(base, upv), right, upv, SKIRT[0], SKIRT[1], None, lambda q, b=base: c8(SGREEN, .55 + .40 * max(0, min(1, (q[1] - b[1]) / .2)), .4 + .6 * max(0, min(1, (q[1] - b[1]) / .2))), normal=(0, 1, 0))
    return m


BUSH = [((0, .26, 0), (.28, .21, .27)), ((.27, .17, .10), (.21, .15, .19)), ((-.25, .20, .12), (.20, .18, .18)),
        ((.05, .16, -.28), (.22, .14, .18)), ((-.12, .38, -.06), (.16, .14, .15)), ((.18, .10, -.19), (.17, .10, .15)),
        ((.08, .44, .10), (.10, .10, .10)), ((-.33, .09, -.14), (.14, .08, .13))]
SCRUB = [((0, .18, 0), (.24, .14, .24)), ((.27, .13, .12), (.17, .11, .16)), ((-.26, .12, -.08), (.18, .11, .17)),
         ((.06, .14, -.27), (.16, .10, .15))]
MOUND = [((0, .24, 0), (.30, .20, .28)), ((.25, .16, .12), (.19, .15, .19)), ((-.24, .17, .08), (.20, .15, .18)),
         ((.02, .15, -.26), (.20, .14, .18))]
SHRUBS = [
    shrub('Shrub', BUSH, 6, 7, (BL_A, BL_B, BL_A, OAKC), seed=3, skirt=12, twigs=1),
    shrub('ShrubLo', BUSH, 3, 0, (BL_A, BL_B), crossed=False, size=(.17, .23), seed=3, skirt=6),
    shrub_far('Shrub_lod2', .95, .52, BL_A, SGREEN),
    shrub('ShrubDry', SCRUB, 6, 5, (SPRIG,), size=(.07, .10), seed=5, twigs=1, skirt=8),
    shrub('ShrubDryLo', SCRUB, 3, 0, (SPRIG,), crossed=False, size=(.11, .14), seed=5, skirt=4),
    shrub_far('ShrubDry_lod2', .9, .38, SPRIG, SDRY),
    shrub('ShrubSnow', MOUND, 6, 3, (BL_A, OAKC), seed=7, snow=SNOW, skirt=6),
    shrub('ShrubSnowLo', MOUND, 3, 0, (BL_A,), crossed=False, size=(.17, .23), seed=7, snow=SNOW, skirt=3),
    shrub_far('ShrubSnow_lod2', .95, .45, BL_A, SDARK, top_col=SNOW),
    fern_clump('ShrubFern', 9, 21),
    fern_clump('ShrubFernLo', 5, 21, herbs=1, lo=True),
    shrub_far('ShrubFern_lod2', .55, .22, FERNC, (.66, .80, .52)),
]


# ------------------------------------------------------------------ grass patch
def grass_patch(name, tufts, radius, seed, flowers_every=3, lo=False, lawn=0):
    """One grass instance: a patch of `tufts` tufts scattered over `radius` (two crossed tuft cards each, rooted a little
    below the ground; every few tufts a flower spray beside it). uv.x = 2 * card id + u (the shader picks each card's
    atlas cell per instance); normal = (root x, height, root z) for the distance shrink; vertex value: dark at the
    root, full at the tip (it sits in its own shade); vertex alpha: the card's own random (cell and keep choices)."""
    # foliage round 2 (lawn read): plus `lawn` short, wide, two-card tufts between the tall ones, so at close and low zoom
    # the patch reads as a continuous sward over the ground rather than separate tufts on bare soil
    r = random.Random(seed)
    m = Mesh(name)
    card_id = 0
    total = tufts + lawn
    for k in range(total):
        short = int((k + 1) * tufts / total) == int(k * tufts / total)   # round 2b: tall tufts spread through the patch, not all at its heart
        a = k * 2.39996 + r.uniform(-.3, .3)
        rr = radius * math.sqrt((k + .5) / total) * r.uniform(.85, 1.1)
        root = (math.cos(a) * rr, -.0015, math.sin(a) * rr)
        # foliage round 2b (user: "much more lush"): the lawn tufts are bigger and lie back toward the ground (below), so
        # from the RTS camera they show their blades' faces and knit into a carpet; the tall tufts vary more in height
        hgt = r.uniform(.010, .016) if short else r.uniform(.011, .026)
        wid = hgt * (r.uniform(2.4, 3.2) if short else r.uniform(1.25, 1.7))
        yaw = r.uniform(0, math.pi)
        kinds = [TUFT, TUFT] if lo or short else [TUFT, TUFT, TUFT]
        if not lo and not short and flowers_every and k % flowers_every == 1: kinds.append(FLOWER)
        for j, kind in enumerate(kinds):
            ya = yaw + j * math.pi / (2 if lo else 3) + (r.uniform(-.4, .4) if kind == FLOWER else 0)
            off = (0, 0, 0) if kind != FLOWER else (math.cos(ya + 1.2) * wid * .25, 0, math.sin(ya + 1.2) * wid * .25)
            base = add(root, off)
            h = hgt * (1.08 if kind == FLOWER else 1.0)
            w = wid * (.62 if kind == FLOWER else 1.0)
            right = (math.cos(ya) * w * .5, 0, math.sin(ya) * w * .5)
            # fanned: each card tilts out of the vertical about its own width (alternately), so from the RTS camera a
            # tuft shows the faces of its blades instead of three edge-on strokes crossing in an X
            lean = .80 if short else .55
            tilt = (lean if j % 2 == 0 else -lean) * r.uniform(.85, 1.12) if kind == TUFT else r.uniform(-.2, .2)
            up = (math.cos(ya + 1.5708) * h * math.sin(tilt) * .5, h * math.cos(tilt) * .5, math.sin(ya + 1.5708) * h * math.sin(tilt) * .5)
            base = add(base, (-up[0] * .35, 0, -up[2] * .35))
            cen = add(base, up)
            rnd = r.random()
            col = lambda p, b=base, hh=h, rnd=rnd: c8((1, 1, 1), .50 + .50 * max(0, min(1, (p[1] - b[1]) / hh)), rnd)
            nrm = (base[0], h, base[2])
            u0 = (card_id + (1000 if short else 0)) * 2   # round 2b: lawn cards carry card ids from 1000 (SE/Foliage keeps them grass)
            m.card(cen, right, up, (u0, 0), (u0 + 1, 1), None, col, surface=kind, normal=nrm)
            card_id += 1
    return m


GRASS = [grass_patch('GrassPatch', 20, .21, 17, lawn=58), grass_patch('GrassPatchLo', 10, .21, 17, lo=True, lawn=20)]


# ------------------------------------------------------------------ broadleaf 3 (fb/broadleaf, 2026-12-29)
# User: "the geometry of a tree is very clear and honestly this isn't how a tree looks ... oak trees have such clear geometry
# that we need to find a better design, the oak trees and bushes have the same issue of strange shading". The F2 crowns were
# 5-7 lobes, each lit as its own ball (normals spherized per lobe, a lit top over a dark underside baked per lobe): "lit balls
# on sticks" with a hard light/shadow edge per clump, and radial cards that showed as streaks edge-on.
# Broadleaf 3 grows each tree on a real branch skeleton (trunk, limbs, sub-branches, twigs; per-species habit after photo
# references: open-grown oak = short heavy trunk forking low into 3-5 limbs that spread near horizontally, a dome wider than
# tall; broadleaf = a leader with ascending limbs, an ovoid crown; poplar = a column of steep short laterals; birch = a slender
# leader with arching, drooping twigs), and hangs MANY small clumps of leaf cards on the branch tips. Cards lie roughly
# tangent to the crown (face-on from outside: no edge-on streaks), rolled at random. Lighting:
#   - normals: 75 % from the WHOLE crown envelope (an ellipsoid fitted to the clumps), 25 % from the card's own clump, so the
#     crown lights as one leafy mass with only a soft ripple per clump;
#   - occlusion (vertex alpha, the shader's canopy AO) and value: ray cast through the crown (every clump a soft sphere), so
#     deep and underside leaves are dark and the sunlit shell is bright, with no per-lobe top/bottom bands; limbs inside the
#     crown take the same occlusion in their colour.
# Written as F3_<name> (ModelLibrary loads them unless -perf-off broadleaf; the F2 models stay for before/after shots).
PREFIX3 = 'F3_'
_FIB = []
for _k in range(40):   # fixed ray directions over the sphere (Fibonacci), for the occlusion
    _y = 1 - (_k + .5) / 40 * 2; _rr = math.sqrt(max(0., 1 - _y * _y)); _a = _k * 2.39996323
    _FIB.append((math.cos(_a) * _rr, _y, math.sin(_a) * _rr))
_FIB = np.array(_FIB, np.float64)


def crown_occlusion(points, clumps, opacity=.75):
    """Sky visibility of each point through the crown: rays in 40 directions (weighted to the sky), each clump a soft sphere
    that takes `opacity` of the light along its diameter. points: N x 3, clumps: [(centre, radius)]. Returns N values 0-1."""
    if not len(points) or not clumps: return np.ones(len(points))
    P = np.asarray(points, np.float64)[:, None, None, :]                  # N 1 1 3
    D = _FIB[None, :, None, :]                                            # 1 D 1 3
    C = np.array([c for c, _ in clumps], np.float64)[None, None, :, :]    # 1 1 K 3
    R = np.array([r for _, r in clumps], np.float64)[None, None, :]
    oc = P - C
    b = (oc * D).sum(-1)                                                  # N D K
    cc = (oc * oc).sum(-1) - R * R
    disc = b * b - cc
    s = np.sqrt(np.maximum(disc, 0))
    t0 = np.maximum(-b - s, 0.); t1 = -b + s
    chord = np.where((disc > 0) & (t1 > 0), np.maximum(t1 - t0, 0.), 0.)
    trans = np.prod(1 - opacity * np.clip(chord / (2 * R), 0, 1), axis=2)  # N D
    w = np.clip(.30 + .70 * _FIB[:, 1], .05, None)                        # the sky above lights most, the ground a little
    return (trans * w[None, :]).sum(1) / w.sum()


class Limb:
    def __init__(self, pts, radii, depth): self.pts, self.radii, self.depth, self.kids = pts, radii, depth, []


def grow_limb(r, start, d, length, radius, depth, sp, out):
    """One branch as a polyline bending with the species' tropism and a random wiggle; children along it; recurse."""
    nseg = sp['segs'][min(depth, len(sp['segs']) - 1)]
    pts, radii = [start], [radius]
    p, d = start, norm(d)
    for k in range(nseg):
        trop = sp['trop'][min(depth, len(sp['trop']) - 1)]
        w = sp['wiggle']
        d = norm(add(add(d, (0, trop, 0)), (r.uniform(-w, w), r.uniform(-w, w) * .5, r.uniform(-w, w))))
        p = add(p, d, length / nseg)
        pts.append(p); radii.append(radius * (1 - .45 * (k + 1) / nseg))
    limb = Limb(pts, radii, depth); out.append(limb)
    if depth >= sp['depth']: return limb
    nk = sp['kids'][depth]
    nk = r.randint(nk[0], nk[1])
    for j in range(nk):
        t = sp['kid_t'][0] + (sp['kid_t'][1] - sp['kid_t'][0]) * (j + r.uniform(.2, .8)) / nk
        seg = min(nseg - 1, int(t * nseg)); f = t * nseg - seg
        a, b = pts[seg], pts[seg + 1]
        at = add(a, sub(b, a), f)
        ad = norm(sub(b, a))
        # a child leaves at the species' angle, turned about the parent at the golden angle (no two on one side)
        perp = norm(cross(ad, (0, 1, 0) if abs(ad[1]) < .95 else (1, 0, 0)))
        perp = rot(perp, ad, j * 2.39996 + r.uniform(-.5, .5) + depth * 1.1)
        ang = r.uniform(*sp['angle'][min(depth, len(sp['angle']) - 1)])
        cd = norm(add(mul(ad, math.cos(ang)), perp, math.sin(ang)))
        cd = norm(add(cd, (0, sp['kid_up'], 0)))
        ln = length * r.uniform(*sp['ratio']) * (1 - .35 * t if sp.get('taper_kids') else 1)
        rad = radii[seg] * r.uniform(.50, .64)
        limb.kids.append(grow_limb(r, at, cd, ln, rad, depth + 1, sp, out))
    return limb


def resample(pts, radii, spacing):
    """Keep a polyline's points about `spacing` apart along it (first and last always): fewer bark rings on long limbs."""
    kp, kr, acc = [pts[0]], [radii[0]], 0.
    for k in range(1, len(pts) - 1):
        acc += math.dist(pts[k], pts[k - 1])
        if acc >= spacing: kp.append(pts[k]); kr.append(radii[k]); acc = 0.
    kp.append(pts[-1]); kr.append(radii[-1])
    return kp, kr


def colonize(r, sp):
    """A skeleton by space colonization (Runions et al. 2007): attraction points fill the species' crown envelope (a lumpy
    ellipsoid, denser toward its shell), and branches grow from the top of the trunk toward the points near them until every
    point is reached. Radii by the pipe model (a parent's area is its children's). Returns the chains as Limbs: the trunk
    (depth 0, ending at the fork), and from every branching the lighter children as new chains one depth further out."""
    th, tr = sp['trunk_h'], sp['trunk_r']
    ec, er, ymin = sp['env_c'], sp['env_r'], sp['env_ymin']
    bumps = [(r.uniform(0, math.tau), r.uniform(0, math.tau), r.randint(2, 4)) for _ in range(3)]
    A = []
    while len(A) < sp['attractors']:
        d = (r.uniform(-1, 1), r.uniform(-1, 1), r.uniform(-1, 1)); l = math.sqrt(sum(x * x for x in d))
        if l > 1 or l < 1e-3: continue
        d = mul(d, 1 / l)
        az, el = math.atan2(d[2], d[0]), math.asin(max(-1, min(1, d[1])))
        lump = 1 + sum(.10 * math.sin(f * az + p1) * math.cos(f * el + p2) for p1, p2, f in bumps)   # a billowing outline
        s = r.random() ** sp.get('shell', .35) * lump
        p = (ec[0] + d[0] * s * er[0], ec[1] + d[1] * s * er[1], ec[2] + d[2] * s * er[2])
        if p[1] < ymin: continue
        A.append(p)
    D, di, dk = sp['step'], sp['influence'], sp['kill']
    nodes = [(0, -.012, 0)]; parent = [-1]
    nt = max(2, int(th / D))
    for k in range(1, nt + 1):
        nodes.append((r.uniform(-.008, .008), th * k / nt, r.uniform(-.008, .008))); parent.append(k - 1)
    t_last = len(nodes) - 1
    active = [i >= int(nt * sp.get('grow_from', .8)) for i in range(len(nodes))]
    # the main limbs, started from the fork in the species' habit (an oak's spread low and wide); growth carries them on
    nl = sp.get('seed_limbs', 0)
    a0 = r.uniform(0, math.tau)
    for j in range(nl):
        a = a0 + j * math.tau / nl + r.uniform(-.4, .4)
        el = r.uniform(*sp['seed_el'])
        d = (math.cos(a) * math.cos(el), math.sin(el), math.sin(a) * math.cos(el))
        prev = t_last if j % 2 == 0 or nt < 3 else t_last - 1
        for k in range(max(1, int(sp['seed_len'] * r.uniform(.8, 1.2) / D))):
            q = add(nodes[prev], d, D)
            d = norm(add(d, (r.uniform(-.1, .1), .04, r.uniform(-.1, .1))))
            nodes.append(q); parent.append(prev); active.append(True); prev = len(nodes) - 1
    Aa = np.array(A, np.float64)
    trop = np.array((0, sp['trop'], 0))
    kid_of = {}
    for it in range(260):
        if not len(Aa): break
        P = np.array(nodes, np.float64)
        ai = np.nonzero(np.array(active))[0]
        dd = np.linalg.norm(Aa[:, None, :] - P[ai][None, :, :], axis=2)
        near = dd.argmin(1); dmin = dd.min(1)
        infl = np.nonzero(dmin < di)[0]
        if not len(infl): break
        grow = {}
        for a in infl: grow.setdefault(int(ai[near[a]]), []).append(a)
        added = []
        for n, al in grow.items():
            v = Aa[al] - P[n]; v = (v / np.linalg.norm(v, axis=1)[:, None]).sum(0)
            v = v / max(1e-6, np.linalg.norm(v)) + trop + np.array([r.uniform(-.08, .08) for _ in range(3)])
            v = v / max(1e-6, np.linalg.norm(v))
            q = P[n] + D * v
            if any(math.dist(nodes[c], q) < D * .5 for c in kid_of.get(n, ())): continue
            kid_of.setdefault(n, []).append(len(nodes))
            nodes.append(tuple(q)); parent.append(n); active.append(True); added.append(q)
        if not added: break
        Q = np.array(added)
        Aa = Aa[np.linalg.norm(Aa[:, None, :] - Q[None, :, :], axis=2).min(1) > dk]
    N = len(nodes)
    kids = [[] for _ in range(N)]
    for i in range(1, N): kids[parent[i]].append(i)
    rad = [0.] * N
    for i in range(N - 1, -1, -1):
        rad[i] = 1. if not kids[i] else sum(rad[c] ** 2.0 for c in kids[i]) ** (1 / 2.0)
    k = tr / rad[0]
    rad = [max(.0012, x * k) for x in rad]
    for i in range(t_last + 1): rad[i] = tr * (1 - .30 * i / max(1, t_last))
    rad = [min(x, tr * .72) if i > t_last else x for i, x in enumerate(rad)]
    chains = []

    def walk(start, depth, pts):
        n = start
        while True:
            ks = sorted(kids[n], key=lambda c: -rad[c])
            if not ks: break
            if n >= t_last - 1 and depth == 0 and len(ks) > 1:
                for c in ks: walk(c, 1, [n, c])
                break
            for c in ks[1:]: walk(c, depth + 1, [n, c])
            n = ks[0]; pts.append(n)
        chains.append((depth, pts))
    walk(1, 0, [0, 1])
    limbs = []
    for depth, idx in chains:
        step = 1 if depth == 0 else (2 if depth <= 1 else 3)
        keep = idx[::step] + ([idx[-1]] if (len(idx) - 1) % step else [])
        if len(keep) < 2: keep = [idx[0], idx[-1]]
        pts = [nodes[i] for i in keep]
        for _ in range(2):   # smooth the zig-zag of the growth steps (the ends stay put)
            pts = [pts[0]] + [tuple(.25 * a + .5 * b + .25 * c for a, b, c in zip(pts[j - 1], pts[j], pts[j + 1])) for j in range(1, len(pts) - 1)] + [pts[-1]]
        rr = [rad[i] for i in keep]
        if depth: rr = [x * (1 - .62 * (j / max(1, len(rr) - 1)) ** 1.5) for j, x in enumerate(rr)]   # taper to a fine tip
        l = Limb(pts, rr, depth)
        limbs.append(l)
    limbs.sort(key=lambda l: l.depth)
    print('[se] colonize %d nodes, %d chains, %d points left' % (N, len(limbs), len(Aa)))
    return limbs, limbs[0]


def branch_tree(name, sp, seed, lo=False):
    """A broadleaf on a branch skeleton with many small leaf clumps on its tips (see the section header). sp: the species."""
    r = random.Random(seed)
    t = Mesh(name)
    th, tr = sp['trunk_h'], sp['trunk_r']
    if sp.get('sc'):
        limbs, trunk = colonize(r, sp)
    else:
        limbs = []
        # the trunk: a sinuous stem to the fork; a leader runs on above it for excurrent species
        trunk_pts = [(0, -.012, 0)]
        for k in range(1, 5):
            trunk_pts.append((r.uniform(-.012, .012), th * k / 4, r.uniform(-.012, .012)))
        trunk = Limb(trunk_pts, [tr * (1 - .30 * k / 4) for k in range(5)], 0); limbs.append(trunk)
        top = trunk_pts[-1]
        if sp.get('leader'):
            lead = grow_limb(r, top, (0, 1, 0), sp['leader'], tr * .68, 1, dict(sp, trop=[.0, .0], wiggle=.05, depth=1), [])
            limbs.append(lead)
            # laterals up the leader (poplar, birch, broadleaf)
            lp = lead.pts
            n = sp['laterals']
            for j in range(n):
                u = (j + .5) / n
                seg = min(len(lp) - 2, int(u * (len(lp) - 1))); f = u * (len(lp) - 1) - seg
                at = add(lp[seg], sub(lp[seg + 1], lp[seg]), f)
                a = j * 2.39996 + r.uniform(-.3, .3)
                el = sp['lat_el'][0] + (sp['lat_el'][1] - sp['lat_el'][0]) * u + r.uniform(-.08, .08)
                d = (math.cos(a) * math.cos(el), math.sin(el), math.sin(a) * math.cos(el))
                ln = sp['lat_len'] * (sp['lat_shape'](u)) * r.uniform(.8, 1.15)
                grow_limb(r, at, d, ln, tr * .38 * (1 - .5 * u), 2 if sp['depth'] > 2 else 1, sp, limbs)
        # the limbs from the fork (decurrent: oak, broadleaf)
        for j in range(sp['limbs']):
            a = j * math.tau / sp['limbs'] + r.uniform(-.35, .35) + seed
            el = r.uniform(*sp['limb_el'])
            d = (math.cos(a) * math.cos(el), math.sin(el), math.sin(a) * math.cos(el))
            start = add(top, (0, -r.uniform(0, th * .22), 0)) if j else top
            grow_limb(r, start, d, sp['limb_len'] * r.uniform(.82, 1.12), tr * r.uniform(.55, .70), 1, sp, limbs)
        for k in range(sp.get('dead', 0)):   # a dead limb sticking out bare (drawn in the hi model only)
            a = r.uniform(0, math.tau)
            d = (math.cos(a) * .8, .45, math.sin(a) * .8)
            dl = grow_limb(r, add(top, (0, -.02, 0)), d, sp['limb_len'] * .9, tr * .30, 2, dict(sp, depth=2), [])
            dl.dead = True; limbs.append(dl)
    # the leaf clumps: on every tip, and along the outer part of the finest branches
    maxd = max(l.depth for l in limbs)
    clumps = []
    for l in limbs:
        if getattr(l, 'dead', False) or l is trunk: continue
        tip = sp.get('sc') or l.depth >= sp['clump_depth'] or not l.kids
        if tip:
            rc = r.uniform(*sp['clump_r'])
            clumps.append((add(l.pts[-1], (0, rc * .25, 0)), rc, l))
            for u in (sp['clump_along'] if not sp.get('sc') or l.depth >= 2 else ()):
                k = int(u * (len(l.pts) - 1)); p = l.pts[k]
                if r.random() < .75: clumps.append((add(p, (r.uniform(-.02, .02), rc * .3, r.uniform(-.02, .02))), rc * r.uniform(.7, .95), l))
        elif l.depth == sp['clump_depth'] - 1:
            # the outer half of the branch below the twigs leafs out too (the crown is a mass, not leaves on stick ends)
            for u in sp.get('inner_along', ()):
                k = int(u * (len(l.pts) - 1)); p = l.pts[k]
                if r.random() < .7:
                    rc = r.uniform(*sp['clump_r']) * .9
                    clumps.append((add(p, (r.uniform(-.02, .02), rc * .35, r.uniform(-.02, .02))), rc, l))
    # the crown envelope (an ellipsoid round the clumps) and the occluders
    mins = [min(c[0][j] - c[1] for c in clumps) for j in range(3)]
    maxs = [max(c[0][j] + c[1] for c in clumps) for j in range(3)]
    ce = tuple((a + b) / 2 for a, b in zip(mins, maxs)); re = tuple(max(.02, (b - a) / 2) for a, b in zip(mins, maxs))
    occl = [(c, rc * sp['density']) for c, rc, _ in clumps]
    # Lo: about half the clumps, each larger (the same crown, fewer and bigger cards; the occlusion stays the hi crown's)
    leafy = [(c, rc * 1.25, l) for c, rc, l in clumps if r.random() < sp.get('lo_keep', .5)] if lo else clumps

    def env_n(p):
        g = tuple((p[j] - ce[j]) / (re[j] * re[j]) for j in range(3))
        return norm(add(norm(g), (0, .22, 0)))

    # bark: tubes, darkened where the crown shades them
    bark_ids = []
    for l in limbs:
        if lo and (l.depth > sp['lo_bark'] or getattr(l, 'dead', False)): continue
        if sp.get('sc') and l is not trunk and l.radii[0] < sp['trunk_r'] * sp['min_bark'] * (2.2 if lo else 1): continue   # twigs hidden in their clumps
        sides = 7 if l is trunk else (5 if l.depth <= 1 else 3)
        if lo: sides = 5 if l is trunk else 3
        pts, radii = resample(l.pts, l.radii, (.045, .065, .09, .13)[min(3, l.depth)] * (2.0 if lo else 1.0))
        v0 = len(t.v)
        if os.environ.get('SE_DEBUG'): print('[se]   chain d%d r%.4f rings %d sides %d' % (l.depth, l.radii[0], len(pts), sides))
        t.tube(pts, [max(x, .0012) for x in radii], sides, sp['bark'], sp.get('marks') if l is trunk else None)
        bark_ids.append((v0, len(t.v)))
    if sp.get('flare', True) and not lo:
        for k in range(4):
            a = k * math.pi / 2 + .4
            v0 = len(t.v)
            t.tube([(math.cos(a) * tr * 1.9, -.014, math.sin(a) * tr * 1.9), (math.cos(a) * tr * .9, tr * .7, math.sin(a) * tr * .9),
                    (math.cos(a) * tr * .3, tr * 1.9, math.sin(a) * tr * .3)], [tr * .30, tr * .40, tr * .42], 4, sp['bark'])
    nb = len(t.v)
    print('[se]   %s: bark %d tris, %d clumps' % (name, len(t.i) // 3, len(clumps)))
    bark_ao = crown_occlusion([v[0] for v in t.v], occl, .8)
    for k in range(nb):
        p, n, c, s, uv = t.v[k]
        f = .58 + .42 * float(bark_ao[k])
        t.v[k] = (p, n, (int(c[0] * f), int(c[1] * f), int(c[2] * f), c[3]), s, uv)
    # leaf cards
    cells = sp['cells']
    card_corners = []
    rc2 = sum(rc * rc for _, rc, _ in leafy)
    for (cc, rc, l) in leafy:
        if 'cards_total' in sp: n = max(1, int(round(sp['cards_total'] * rc * rc / rc2 * (sp['lo_cards'] if lo else 1) + r.random() - .5)))
        else: n = max(2, int(round(sp['cards'] * (rc / sp['clump_r'][1]) ** 2 * (sp['lo_cards'] if lo else 1))))
        ldir = norm(sub(l.pts[-1], l.pts[-2]))
        lobe_h, lobe_v = r.uniform(-1, 1), r.uniform(-1, 1)
        for _ in range(n):
            while True:
                d = (r.uniform(-1, 1), r.uniform(-1, 1), r.uniform(-1, 1))
                ll = math.sqrt(sum(x * x for x in d))
                if .15 < ll <= 1: break
            d = mul(d, 1 / ll); s = ll ** .45
            p = add(cc, d, s * rc * .8)
            eo = env_n(p)
            fn = norm(add(add(mul(d, .55), mul(eo, .45)), (r.uniform(-.45, .45), r.uniform(-.2, .45), r.uniform(-.45, .45))))
            # the twig (card v) runs out along the branch, lifted, turned into the card plane and rolled at random
            twig = norm(add(ldir, (0, .5 - sp.get('hang', 0) * 1.4, 0)))
            upd = sub(twig, mul(fn, dot(twig, fn)))
            if dot(upd, upd) < 1e-4: upd = norm(cross(fn, (1, 0, 0)))
            upd = rot(norm(upd), fn, r.uniform(-.9, .9))
            right = norm(cross(upd, fn))
            sz = r.uniform(*sp['size']) * (sp['lo_size'] if lo else 1)
            cen = add(p, upd, sz * .25)
            cell = cells[r.randrange(len(cells))]
            card_corners.append((cen, mul(right, sz * .95), mul(upd, sz), cell, (cc, rc), lobe_h, lobe_v))
    pts = []
    for cen, rgt, up, *_ in card_corners:
        pts += [add(add(cen, rgt, -1), up, -1), add(add(cen, rgt, 1), up, -1), add(add(cen, rgt, 1), up, 1), add(add(cen, rgt, -1), up, 1)]
    ao = crown_occlusion(pts, occl, sp['opacity'])
    lo_q, hi_q = np.percentile(ao, 4), np.percentile(ao, 97)
    ao = np.clip((ao - lo_q) / max(1e-4, hi_q - lo_q), 0, 1) ** .9
    ylo, yhi = mins[1], maxs[1]
    k = 0
    for cen, rgt, up, cell, (cc, rc), lobe_h, lobe_v in card_corners:
        h = r.random() - .5 + lobe_h * .7

        def shade(p, cc=cc, rc=rc, h=h, lobe_v=lobe_v):
            nonlocal k
            a = float(ao[k]); k += 1
            topk = max(0., min(1., (p[1] - ylo) / max(.01, yhi - ylo)))
            v = .50 + .36 * a + .08 * topk + lobe_v * .045
            col = (CROWN[0] + h * .075, CROWN[1] - abs(h) * .02, CROWN[2] - h * .09)
            return c8(col, v, max(.12, min(1., .14 + .86 * a)))

        def normal_of(p, cc=cc, rc=rc):
            own = norm(add(sub(p, cc), (0, rc * .3, 0)))
            return norm(add(mul(env_n(p), .75), mul(own, .25)))
        t.card(cen, rgt, up, cell[0], cell[1], normal_of, shade)
    return t


def bush3(name, sp, seed, lo=False, snow=None, base=None):
    """A broadleaf bush (hazel, hawthorn, dogwood) on many stems: 5-8 stems rising and arching out of one root crown, a few
    side shoots, and many small leaf clumps along the upper stems and on every tip, down to the ground at the edge (no blob).
    Normals from the bush's envelope, occlusion ray cast through its clumps, as branch_tree; a grass and fern skirt."""
    r = random.Random(seed)
    m = Mesh(name)
    limbs = []
    for j in range(sp['stems']):
        a = j * math.tau / sp['stems'] + r.uniform(-.4, .4)
        el = r.uniform(*sp['stem_el'])
        d = (math.cos(a) * math.cos(el), math.sin(el), math.sin(a) * math.cos(el))
        st = (r.uniform(-.03, .03), -.01, r.uniform(-.03, .03))
        grow_limb(r, st, d, sp['stem_len'] * r.uniform(.75, 1.15), .020, 1, sp, limbs)
    clumps = []
    for l in limbs:
        rc = r.uniform(*sp['clump_r'])
        clumps.append((add(l.pts[-1], (0, rc * .2, 0)), rc, l))
        for u in sp['clump_along']:
            p = l.pts[int(u * (len(l.pts) - 1))]
            clumps.append((add(p, (0, rc * .2, 0)), rc * r.uniform(.75, 1.0), l))
    mins = [min(c[0][j] - c[1] for c in clumps) for j in range(3)]; mins[1] = 0.
    maxs = [max(c[0][j] + c[1] for c in clumps) for j in range(3)]
    ce = tuple((a + b) / 2 for a, b in zip(mins, maxs)); ce = (ce[0], maxs[1] * .38, ce[2])
    re = tuple(max(.02, (b - a) / 2) for a, b in zip(mins, maxs))
    occl = [(c, rc * sp['density']) for c, rc, _ in clumps]
    leafy = [(c, rc * 1.3, l) for c, rc, l in clumps if r.random() < .45] if lo else clumps
    rc2 = sum(rc * rc for _, rc, _ in leafy)

    def env_n(p):
        g = tuple((p[j] - ce[j]) / (re[j] * re[j]) for j in range(3))
        return norm(add(norm(g), (0, .35, 0)))
    if not lo:
        for l in limbs:
            if l.depth > 1: continue   # side shoots hide in their clumps
            m.tube(l.pts[::2] + ([l.pts[-1]] if (len(l.pts) - 1) % 2 else []), [max(.003, x) for x in (l.radii[::2] + ([l.radii[-1]] if (len(l.radii) - 1) % 2 else []))], 3, (.56, .44, .34))
        sao = crown_occlusion([v[0] for v in m.v], occl, .8)
        for k in range(len(m.v)):
            p, n, c, s, uv = m.v[k]; f = .55 + .45 * float(sao[k])
            m.v[k] = (p, n, (int(c[0] * f), int(c[1] * f), int(c[2] * f), c[3]), s, uv)
    cards = []
    for (cc, rc, l) in leafy:
        n = max(1, int(round(sp['cards_total'] * rc * rc / rc2 * (sp['lo_cards'] if lo else 1) + r.random() - .5)))
        ldir = norm(sub(l.pts[-1], l.pts[-2]))
        lobe_h, lobe_v = r.uniform(-1, 1), r.uniform(-1, 1)
        for _ in range(n):
            while True:
                d = (r.uniform(-1, 1), r.uniform(-1, 1), r.uniform(-1, 1))
                ll = math.sqrt(sum(x * x for x in d))
                if .15 < ll <= 1: break
            d = mul(d, 1 / ll)
            p = add(cc, d, ll ** .45 * rc * .8); p = (p[0], max(.03, p[1]), p[2])
            eo = env_n(p)
            fn = norm(add(add(mul(d, .5), mul(eo, .5)), (r.uniform(-.4, .4), r.uniform(-.1, .45), r.uniform(-.4, .4))))
            twig = norm(add(ldir, (0, .4, 0)))
            upd = sub(twig, mul(fn, dot(twig, fn)))
            if dot(upd, upd) < 1e-4: upd = norm(cross(fn, (1, 0, 0)))
            upd = rot(norm(upd), fn, r.uniform(-.9, .9)); right = norm(cross(upd, fn))
            sz = r.uniform(*sp['size']) * (sp['lo_size'] if lo else 1)
            cell = sp['cells'][r.randrange(len(sp['cells']))]
            cards.append((add(p, upd, sz * .25), mul(right, sz * .95), mul(upd, sz), cell, (cc, rc), lobe_h, lobe_v))
    pts = []
    for cen, rgt, up, *_ in cards:
        pts += [add(add(cen, rgt, -1), up, -1), add(add(cen, rgt, 1), up, -1), add(add(cen, rgt, 1), up, 1), add(add(cen, rgt, -1), up, 1)]
    ao = crown_occlusion(pts, occl, sp['opacity'])
    lo_q, hi_q = np.percentile(ao, 4), np.percentile(ao, 97)
    ao = np.clip((ao - lo_q) / max(1e-4, hi_q - lo_q), 0, 1) ** .9
    top = maxs[1]
    k = 0
    leaf_rgb = base or SGREEN
    for cen, rgt, up, cell, (cc, rc), lobe_h, lobe_v in cards:
        h = r.random() - .5 + lobe_h * .7

        def shade(p, h=h, lobe_v=lobe_v):
            nonlocal k
            a = float(ao[k]); k += 1
            ground = max(0., min(1., p[1] / (top * .5)))
            v = (.50 + .36 * a + lobe_v * .05) * (.82 + .18 * ground)
            al = max(.12, min(1., (.14 + .86 * a) * (.55 + .45 * ground)))
            col = (leaf_rgb[0] + h * .07, leaf_rgb[1], leaf_rgb[2] - h * .08) if snow is None else leaf_rgb
            if snow is None: return c8(col, v, al)
            f = max(0., min(1., (p[1] / top - .5) / .3)) * max(0., min(1., a * 1.4 - .2))
            return c8(tuple(x + (y - x) * f for x, y in zip(col, snow)), v + (1 - v) * f * .8, al + (1 - al) * f)

        def normal_of(p, cc=cc, rc=rc):
            own = norm(add(sub(p, cc), (0, rc * .3, 0)))
            return norm(add(mul(env_n(p), .75), mul(own, .25)))
        m.card(cen, rgt, up, cell[0], cell[1], normal_of, shade)
    # the skirt (as shrub): grass tufts and fern fronds round the foot
    rx = max(re[0], re[2])
    for j in range(sp['skirt'] if not lo else sp['skirt'] // 3):
        a = j / max(1, sp['skirt']) * math.tau + r.uniform(-.3, .3)
        rr = rx * r.uniform(.55, .95)
        b0 = (ce[0] + math.cos(a) * rr, -.02, ce[2] + math.sin(a) * rr)
        outdir = (math.cos(a), 0, math.sin(a))
        fern_card = (j % 3 == 1) and snow is None
        hgt = top * (r.uniform(.30, .44) if not fern_card else r.uniform(.38, .52))
        upv = mul(norm(add((0, 1, 0), outdir, .55 if fern_card else .30)), hgt * .5)
        right = mul(norm(cross((0, 1, 0), outdir)), hgt * (.55 if fern_card else .75))
        col = lambda p, hb=b0[1], hgt=hgt: c8(SGREEN if snow is None else SDRY, .55 + .40 * max(0, min(1, (p[1] - hb) / max(.01, hgt))), .35 + .65 * max(0, min(1, (p[1] - hb) / max(.01, hgt))))
        cell = FERNC if fern_card else SKIRT
        m.card(add(b0, upv), right, upv, cell[0], cell[1], None, col, normal=norm(add((0, 1, 0), outdir, .5)))
    return m


# the species (model units; the terrain scales a tree by .38-.61, 1 unit = 25 m)
OAK3 = dict(trunk_h=.26, trunk_r=.060, limbs=4, limb_el=(.30, .62), limb_len=.40, leader=0, depth=3, segs=[4, 4, 3, 2],
            trop=[0, .10, .06, .10], wiggle=.30, kids=[(0, 0), (3, 4), (2, 3)], kid_t=(.30, .98), angle=[(.5, .8), (.55, .95), (.5, .9)],
            kid_up=.22, ratio=(.46, .62), clump_depth=3, clump_r=(.050, .080), clump_along=(.55,), inner_along=(.55, .85), cards=10, density=.85, opacity=.62,
            size=(.040, .060), cells=(OAKC, OAKC, BL_A), bark=BARK, dead=1, lo_bark=1, lo_cards=.30, lo_size=1.55)
BROAD3 = dict(trunk_h=.36, trunk_r=.042, limbs=3, limb_el=(.62, .95), limb_len=.30, leader=.44, laterals=4, lat_el=(.55, .85),
              lat_len=.22, lat_shape=lambda u: 1.0 - .55 * u, depth=3, segs=[4, 4, 3, 2], trop=[0, .14, .08, .10], wiggle=.26,
              kids=[(0, 0), (2, 3), (2, 3)], kid_t=(.35, .98), angle=[(.45, .75), (.5, .85), (.5, .85)], kid_up=.30, ratio=(.48, .64),
              clump_depth=3, clump_r=(.046, .072), clump_along=(.55,), inner_along=(.5, .8), cards=10, density=.85, opacity=.62, size=(.038, .056),
              cells=(BL_A, BL_B), bark=BARK, dead=0, lo_bark=1, lo_cards=.30, lo_size=1.55)
POPLAR3 = dict(trunk_h=.22, trunk_r=.034, limbs=0, limb_el=(1, 1), limb_len=0, leader=.86, laterals=16, lat_el=(1.05, 1.25),
               lat_len=.13, lat_shape=lambda u: .75 + .5 * math.sin(math.pi * min(1, u * 1.15)) - .45 * u, depth=2, segs=[4, 4, 3],
               trop=[0, .22, .15], wiggle=.16, kids=[(0, 0), (1, 2)], kid_t=(.45, .95), angle=[(.3, .5), (.3, .55)], kid_up=.4,
               ratio=(.45, .65), clump_depth=2, clump_r=(.036, .056), clump_along=(.45,), inner_along=(.6,), cards=9, density=.85, opacity=.60,
               size=(.034, .050), cells=(BL_B,), bark=BARK, dead=0, lo_bark=1, lo_cards=.32, lo_size=1.5, flare=True)
BIRCH3 = dict(trunk_h=.30, trunk_r=.024, limbs=0, limb_el=(1, 1), limb_len=0, leader=.58, laterals=14, lat_el=(.55, .95),
              lat_len=.17, lat_shape=lambda u: 1.0 - .6 * u, depth=3, segs=[4, 4, 3, 3], trop=[0, .02, -.10, -.22], wiggle=.22,
              kids=[(0, 0), (2, 3), (2, 2)], kid_t=(.35, .98), angle=[(.4, .7), (.45, .8), (.4, .7)], kid_up=-.05, ratio=(.48, .66),
              clump_depth=3, clump_r=(.036, .054), clump_along=(.3, .65), inner_along=(.5, .8), cards=8, density=.75, opacity=.55, size=(.032, .046),
              cells=(BIRCHC,), bark=BIRCH, marks=birch_marks, hang=.35, dead=0, lo_bark=1, lo_cards=.32, lo_size=1.5)
# space-colonized crowns (the habit comes from the envelope, the trunk height and the tropism)
POPLAR3 = dict(POPLAR3, sc=1, trunk_h=.20, env_c=(0, .66, 0), env_r=(.12, .45, .12), env_ymin=.24, attractors=320, step=.026, influence=.15,
               kill=.036, trop=.12, shell=.45, grow_from=.6, cards_total=330, clump_r=(.030, .048), clump_along=(.6,), min_bark=.26)
OAK3 = dict(OAK3, sc=1, trunk_h=.24, env_c=(0, .50, 0), env_r=(.49, .27, .47), env_ymin=.30, attractors=440, step=.030, influence=.21,
            kill=.050, trop=.0, seed_limbs=4, seed_el=(.10, .38), seed_len=.26, shell=.35, grow_from=.75, cards_total=430, clump_r=(.036, .060), clump_along=(.6,), min_bark=.26)
BROAD3 = dict(BROAD3, sc=1, trunk_h=.34, env_c=(0, .71, 0), env_r=(.31, .33, .30), env_ymin=.42, attractors=400, step=.030, influence=.20,
              kill=.048, trop=.04, seed_limbs=3, seed_el=(.75, 1.05), seed_len=.12, shell=.35, grow_from=.75, cards_total=370, clump_r=(.034, .056), clump_along=(.6,), min_bark=.26)
BIRCH3 = dict(BIRCH3, sc=1, trunk_h=.30, env_c=(0, .64, 0), env_r=(.20, .30, .20), env_ymin=.38, attractors=320, step=.026, influence=.17,
              kill=.040, trop=-.05, shell=.40, grow_from=.7, cards_total=300, clump_r=(.028, .046), clump_along=(.6,), min_bark=.26)
SPECIES3 = [('Broadleaf', branch_tree('TreeBroadleaf', BROAD3, 5), branch_tree('TreeBroadleafLo', BROAD3, 5, lo=True)),
            SPECIES[1],
            ('Poplar', branch_tree('TreePoplar', POPLAR3, 7), branch_tree('TreePoplarLo', POPLAR3, 7, lo=True)),
            ('Oak', branch_tree('TreeOak', OAK3, 11), branch_tree('TreeOakLo', OAK3, 11, lo=True)),
            ('Birch', branch_tree('TreeBirch', BIRCH3, 13), branch_tree('TreeBirchLo', BIRCH3, 13, lo=True))]
BUSH3 = dict(stems=7, stem_el=(.72, 1.20), stem_len=.50, segs=[3, 3, 2], trop=[0, -.06, .02], wiggle=.30, depth=2,
             kids=[(0, 0), (1, 2)], kid_t=(.35, .85), angle=[(.5, .8), (.5, .9)], kid_up=.10, ratio=(.45, .65),
             clump_r=(.075, .115), clump_along=(.35, .7), cards_total=104, density=.85, opacity=.65, size=(.070, .100),
             cells=(BL_A, BL_B, BL_A, OAKC), skirt=12, lo_cards=.24, lo_size=1.5)
SNOWBUSH3 = dict(BUSH3, stems=6, stem_len=.45, cells=(BL_A, OAKC), skirt=6)
SHRUBS3 = [bush3('Shrub', BUSH3, 3), bush3('ShrubLo', BUSH3, 3, lo=True),
           bush3('ShrubSnow', SNOWBUSH3, 7, snow=SNOW, base=SDARK), bush3('ShrubSnowLo', SNOWBUSH3, 7, lo=True, snow=SNOW, base=SDARK)]

# ------------------------------------------------------------------ impostors (bottom left of the atlas)
SIDE_H, TOP_S, PAD = 376, 256, 8
cells = {}
x = PAD
IMP_SPECIES = SPECIES3   # fb/broadleaf: the far cards show the new trees (the F2 _lod2 cards share these cells)
for key, hi, _ in IMP_SPECIES:
    x0b, x1b, y0b, y1b, z0b, z1b = hi.bounds()
    half_w = max(abs(x0b), abs(x1b), abs(z0b), abs(z1b))
    wpx = int(math.ceil(SIDE_H * (2 * half_w) / (y1b - y0b)))
    cells[key] = {'side': (x, PAD, wpx, SIDE_H), 'half_w': half_w, 'y0': y0b, 'y1': y1b}
    x += wpx + PAD
assert x <= 1340, 'impostor side cells overflow their region: %d' % x
for k, (key, _, _) in enumerate(IMP_SPECIES):
    cells[key]['top'] = (PAD + k * (TOP_S + PAD), SIDE_H + 3 * PAD, TOP_S, TOP_S)
assert PAD + len(SPECIES) * (TOP_S + PAD) <= 1340 and SIDE_H + 3 * PAD + TOP_S <= 1024
print('[se] impostor side cells end at x %d' % x)


def uv_rect(cell):
    cx, cy, cw, ch = cell
    return (cx / W, cy / H), ((cx + cw) / W, (cy + ch) / H)


def save_png(canvas, path, name):
    import bpy
    im = bpy.data.images.get(name) or bpy.data.images.new(name, canvas.w, canvas.h, alpha=True, float_buffer=False)
    im.pixels.foreach_set(canvas.img.reshape(-1))
    im.filepath_raw = path; im.file_format = 'PNG'
    im.save()
    return im


def sock(sockets, name, kind):
    return next(x for x in sockets if x.name == name and x.type == kind)


def blender_object(t, mat):
    import bpy
    me = bpy.data.meshes.new(t.name)
    verts = [(p[0], p[2], p[1]) for p, *_ in t.v]
    faces = [(t.i[k], t.i[k + 1], t.i[k + 2]) for k in range(0, len(t.i), 3)]
    me.from_pydata(verts, [], faces)
    col = me.color_attributes.new('Col', 'BYTE_COLOR', 'POINT')
    for k, (_, _, c, _, _) in enumerate(t.v): col.data[k].color_srgb = (c[0] / 255, c[1] / 255, c[2] / 255, 1)
    lf = me.attributes.new('leaf', 'FLOAT', 'POINT')
    for k, (_, _, _, s, _) in enumerate(t.v): lf.data[k].value = 1.0 if s == FOLIAGE else 0.0
    uvl = me.uv_layers.new(name='UV')
    for poly in me.polygons:
        for li in poly.loop_indices:
            p, n, c, s, uv = t.v[me.loops[li].vertex_index]
            if s == BARKS: uv = (((1440 if c[0] > 190 else 1344) + (uv[0] % 1) * 96) / W, (uv[1] % 1) * .5)
            uvl.data[li].uv = uv
    me.materials.append(mat)
    me.update()
    return bpy.data.objects.new(t.name, me)


def render_impostors():
    """Each species' LOD0 from the side and from above (unlit: vertex colour x atlas, alpha-clipped at .35) into its cells."""
    import bpy
    import tempfile; tmpdir = tempfile.mkdtemp(prefix='se_impostor_')  # outside the Unity project
    atlas_path = os.path.join(tmpdir, 'atlas_leaves.png')
    save_png(A, atlas_path, 'FoliageAtlas2Leaves')
    atlas = bpy.data.images.load(atlas_path)
    scene = bpy.context.scene
    try: scene.render.engine = 'CYCLES'
    except TypeError as e: print('[se] engine', e)
    scene.cycles.device = 'CPU'; scene.cycles.samples = 24; scene.cycles.use_denoising = False
    scene.cycles.max_bounces = 0; scene.cycles.transparent_max_bounces = 128
    scene.render.film_transparent = True; scene.render.filter_size = 1.0
    scene.render.image_settings.file_format = 'PNG'; scene.render.image_settings.color_mode = 'RGBA'
    try: scene.view_settings.view_transform = 'Standard'
    except TypeError: pass
    world = bpy.data.worlds.new('SE_ImpWorld'); scene.world = world; world.color = (0, 0, 0)
    mat = bpy.data.materials.new('SE_ImpMat'); mat.use_nodes = True
    nt = mat.node_tree; nt.nodes.clear()
    out = nt.nodes.new('ShaderNodeOutputMaterial')
    vc = nt.nodes.new('ShaderNodeAttribute'); vc.attribute_name = 'Col'
    lf = nt.nodes.new('ShaderNodeAttribute'); lf.attribute_name = 'leaf'
    uv = nt.nodes.new('ShaderNodeUVMap'); uv.uv_map = 'UV'
    tx = nt.nodes.new('ShaderNodeTexImage'); tx.image = atlas; tx.interpolation = 'Linear'
    nt.links.new(uv.outputs['UV'], tx.inputs['Vector'])
    # leaves: vertex colour x atlas; bark: vertex colour x 2 x bark strip (as the shader)
    two = nt.nodes.new('ShaderNodeMix'); two.data_type = 'RGBA'; two.blend_type = 'MULTIPLY'; sock(two.inputs, 'Factor', 'VALUE').default_value = 1
    nt.links.new(tx.outputs['Color'], sock(two.inputs, 'A', 'RGBA')); sock(two.inputs, 'B', 'RGBA').default_value = (4.59, 4.59, 4.59, 1)   # the strip is stored at half (sRGB): x 2^2.2 in linear
    mixc = nt.nodes.new('ShaderNodeMix'); mixc.data_type = 'RGBA'
    nt.links.new(lf.outputs['Fac'], sock(mixc.inputs, 'Factor', 'VALUE'))
    nt.links.new(sock(two.outputs, 'Result', 'RGBA'), sock(mixc.inputs, 'A', 'RGBA'))
    nt.links.new(tx.outputs['Color'], sock(mixc.inputs, 'B', 'RGBA'))
    mulc = nt.nodes.new('ShaderNodeMix'); mulc.data_type = 'RGBA'; mulc.blend_type = 'MULTIPLY'; sock(mulc.inputs, 'Factor', 'VALUE').default_value = 1
    nt.links.new(vc.outputs['Color'], sock(mulc.inputs, 'A', 'RGBA')); nt.links.new(sock(mixc.outputs, 'Result', 'RGBA'), sock(mulc.inputs, 'B', 'RGBA'))
    em = nt.nodes.new('ShaderNodeEmission'); nt.links.new(sock(mulc.outputs, 'Result', 'RGBA'), em.inputs['Color'])
    inv = nt.nodes.new('ShaderNodeMath'); inv.operation = 'SUBTRACT'; inv.inputs[0].default_value = 1
    nt.links.new(lf.outputs['Fac'], inv.inputs[1])
    gt = nt.nodes.new('ShaderNodeMath'); gt.operation = 'GREATER_THAN'; gt.inputs[1].default_value = .35
    nt.links.new(tx.outputs['Alpha'], gt.inputs[0])
    mx = nt.nodes.new('ShaderNodeMath'); mx.operation = 'MAXIMUM'
    nt.links.new(inv.outputs[0], mx.inputs[0]); nt.links.new(gt.outputs[0], mx.inputs[1])
    tr = nt.nodes.new('ShaderNodeBsdfTransparent')
    ms = nt.nodes.new('ShaderNodeMixShader')
    nt.links.new(mx.outputs[0], ms.inputs['Fac']); nt.links.new(tr.outputs[0], ms.inputs[1]); nt.links.new(em.outputs[0], ms.inputs[2])
    nt.links.new(ms.outputs[0], out.inputs['Surface'])
    cam_data = bpy.data.cameras.new('SE_ImpCam'); cam_data.type = 'ORTHO'
    cam = bpy.data.objects.new('SE_ImpCam', cam_data); scene.collection.objects.link(cam); scene.camera = cam
    for key, hi, _ in IMP_SPECIES:
        ob = blender_object(hi, mat); scene.collection.objects.link(ob)
        c = cells[key]; hw = c['half_w']; y0b, y1b = c['y0'], c['y1']
        for view in ('side', 'top'):
            cx, cy, cw, ch = c[view]
            scene.render.resolution_x, scene.render.resolution_y = cw, ch; scene.render.resolution_percentage = 100
            if view == 'side':
                cam.location = (0, -10, (y0b + y1b) / 2); cam.rotation_euler = (math.pi / 2, 0, 0)
                cam_data.ortho_scale = max(2 * hw, y1b - y0b)
            else:
                cam.location = (0, 0, 10); cam.rotation_euler = (0, 0, 0)
                cam_data.ortho_scale = 2 * hw
            path = os.path.join(tmpdir, '%s_%s.png' % (key, view))
            scene.render.filepath = path
            bpy.ops.render.render(write_still=True)
            im = bpy.data.images.load(path)
            px = np.array(im.pixels[:], np.float32).reshape(ch, cw, 4)
            A.img[cy:cy + ch, cx:cx + cw] = px
            bpy.data.images.remove(im)
        scene.collection.objects.unlink(ob)
    print('[se] impostors rendered')


def far_cards(key, name):
    t = Mesh(name)
    c = cells[key]; hw = c['half_w']; y0b, y1b = c['y0'], c['y1']
    side0, side1 = uv_rect(c['side']); top0, top1 = uv_rect(c['top'])
    h = y1b - y0b
    white = lambda p: (255, 255, 255, 255)
    normal = lambda p: norm((p[0] * 1.6, .9, p[2] * 1.6))
    for k in range(3):
        a = k * math.pi / 3 + .25
        right = (math.cos(a) * hw, 0, math.sin(a) * hw)
        t.card((0, (y0b + y1b) / 2, 0), right, (0, h / 2, 0), side0, side1, normal, white)
    crown_y = y0b + h * (.80 if key in ('Fir', 'Poplar') else .74)
    t.card((0, crown_y, 0), (hw, 0, 0), (0, 0, hw), top0, top1, lambda p: (0, 1, 0), white)
    return t


import bpy
bpy.ops.wm.read_factory_settings(use_empty=True)
for key, hi, lo in SPECIES:
    hi.write(); lo.write()
for m in SHRUBS + GRASS: m.write()
for key, hi, lo in SPECIES3:   # fb/broadleaf
    if key != 'Fir': hi.write(PREFIX3); lo.write(PREFIX3)
for m in SHRUBS3: m.write(PREFIX3)
if not os.environ.get('SE_NO_IMPOSTORS'): render_impostors()   # look-dev runs skip the Cycles render
for key, hi, lo in SPECIES:
    far_cards(key, 'Tree%s_lod2' % key).write()
    if key != 'Fir': far_cards(key, 'Tree%s_lod2' % key).write(PREFIX3)
os.makedirs(TEX, exist_ok=True)
save_png(A, os.path.join(TEX, 'FoliageAtlas2.png'), 'FoliageAtlas2')
save_png(G, os.path.join(TEX, 'GrassAtlas.png'), 'GrassAtlas')
print('[se] FoliageAtlas2 LEAF_MEAN2 %.3f GRASS_MEAN %.3f' % (LEAF_MEAN, GRASS_MEAN))


# ------------------------------------------------------------------ preview (Eevee lineup; shapes, not the game's shading)
if PREVIEW:
    bpy.ops.wm.read_factory_settings(use_empty=True)
    sc = bpy.context.scene
    for eng in ('BLENDER_EEVEE_NEXT', 'BLENDER_EEVEE'):
        try: sc.render.engine = eng; break
        except TypeError: pass
    atlas = bpy.data.images.load(os.path.join(TEX, 'FoliageAtlas2.png'))
    gatlas = bpy.data.images.load(os.path.join(TEX, 'GrassAtlas.png'))

    def mat(name, img, tint, kind):
        m = bpy.data.materials.new(name); m.use_nodes = True
        nt = m.node_tree; bsdf = next(n for n in nt.nodes if n.type == 'BSDF_PRINCIPLED')
        vc = nt.nodes.new('ShaderNodeVertexColor'); vc.layer_name = 'Col'
        tex = nt.nodes.new('ShaderNodeTexImage'); tex.image = img
        m1 = nt.nodes.new('ShaderNodeMix'); m1.data_type = 'RGBA'; m1.blend_type = 'MULTIPLY'; m1.inputs[0].default_value = 1
        nt.links.new(vc.outputs['Color'], m1.inputs[6]); nt.links.new(tex.outputs['Color'], m1.inputs[7])
        m2 = nt.nodes.new('ShaderNodeMix'); m2.data_type = 'RGBA'; m2.blend_type = 'MULTIPLY'; m2.inputs[0].default_value = 1
        k = {'leaf': .2 / LEAF_MEAN, 'bark': 2.0, 'grass': .2 / GRASS_MEAN, 'flower': 1.0}[kind]
        m2.inputs[7].default_value = (tint[0] * k, tint[1] * k, tint[2] * k, 1)
        nt.links.new(m1.outputs[2], m2.inputs[6]); nt.links.new(m2.outputs[2], bsdf.inputs['Base Color'])
        if kind != 'bark':
            nt.links.new(tex.outputs['Alpha'], bsdf.inputs['Alpha'])
            try: m.surface_render_method = 'DITHERED'
            except Exception: pass
            try:
                bsdf.inputs['Subsurface Weight'].default_value = 0.0
                bsdf.inputs['Transmission Weight'].default_value = 0.0
            except Exception: pass
        bsdf.inputs['Roughness'].default_value = .8
        m.use_backface_culling = False
        return m

    def place(t, loc, scale, tint, yaw=0., grass_tint=None):
        rnd = random.Random(hash(t.name) & 0xffff)
        cy, sy = math.cos(yaw), math.sin(yaw)
        verts = []
        for p, *_ in t.v:
            x, z = p[0] * cy - p[2] * sy, p[0] * sy + p[2] * cy
            verts.append((loc[0] + x * scale, loc[1] - z * scale, loc[2] + p[1] * scale))
        faces = [tuple(t.i[k:k + 3]) for k in range(0, len(t.i), 3)]
        me = bpy.data.meshes.new(t.name); me.from_pydata(verts, [], faces)
        col = me.color_attributes.new('Col', 'BYTE_COLOR', 'POINT')
        for k, (_, _, c, _, _) in enumerate(t.v): col.data[k].color_srgb = (c[0] / 255, c[1] / 255, c[2] / 255, 1)
        uvl = me.uv_layers.new(name='UV')
        picks = {}
        for poly in me.polygons:
            for li in poly.loop_indices:
                p, n, c, s, uv = t.v[me.loops[li].vertex_index]
                if s == BARKS: uv = (((1440 if c[0] > 190 else 1344) + (uv[0] % 1) * 96) / W, (uv[1] % 1) * .5)
                elif s in (TUFT, FLOWER):
                    cid = int(uv[0] // 2); lu = uv[0] - cid * 2
                    if cid not in picks: picks[cid] = (rnd.randrange(4), 1 if s == FLOWER else (3 if rnd.random() < .75 else 2))
                    colx, row = picks[cid]
                    uv = ((colx + min(.999, lu)) / 4, (row + uv[1]) / 4)
                uvl.data[li].uv = uv
        kinds = {}
        for poly in me.polygons:
            s = t.v[poly.vertices[0]][3]
            kind = 'bark' if s in (BARKS, PLAIN) else 'grass' if s == TUFT else 'flower' if s == FLOWER else 'leaf'
            if kind not in kinds:
                img = gatlas if kind in ('grass', 'flower') else atlas
                me.materials.append(mat(t.name + kind, img, (1, 1, 1) if kind in ('bark', 'flower') else (grass_tint or tint), kind)); kinds[kind] = len(me.materials) - 1
            poly.material_index = kinds[kind]
        ob = bpy.data.objects.new(t.name, me); sc.collection.objects.link(ob)
        return ob

    summer = (.40, .48, .31); spruce_t = (.24, .33, .25); grass_t = (.47, .53, .33); autumn = (.76, .44, .14)
    lineup = [(SPECIES[0][1], summer), (SPECIES[3][1], summer), (SPECIES[2][1], summer), (SPECIES[4][1], (.46, .52, .30)), (SPECIES[1][1], spruce_t), (SPECIES[0][1], autumn)]
    for k, (t, tint) in enumerate(lineup):
        place(t, ((k - 2.5) * 13, 6, 0), 26 * .5, tint, yaw=k * 1.3)
    by = {m.name: m for m in SHRUBS}
    for k, nm in enumerate(('Shrub', 'Shrub', 'ShrubDry', 'ShrubSnow')):
        tint = (.38, .47, .30) if k == 0 else (.62, .42, .18) if k == 1 else (.56, .53, .38) if k == 2 else (.93, .95, .98)
        place(by[nm], ((k - 1.5) * 7, -4, 0), 25 * .2, tint, yaw=k)
    rg = random.Random(3)
    for k in range(260):   # a meadow of grass patches in front
        place(GRASS[0], (rg.uniform(-30, 30), rg.uniform(-16, 0), 0), 25 * rg.uniform(.8, 1.15), grass_t, yaw=rg.uniform(0, 6.3))
    bpy.ops.mesh.primitive_plane_add(size=120, location=(0, 0, 0))
    gm = bpy.data.materials.new('ground'); gm.use_nodes = True
    next(n for n in gm.node_tree.nodes if n.type == 'BSDF_PRINCIPLED').inputs['Base Color'].default_value = (.11, .14, .06, 1)
    bpy.context.object.data.materials.append(gm)
    sun = bpy.data.objects.new('sun', bpy.data.lights.new('sun', 'SUN')); sc.collection.objects.link(sun)
    sun.rotation_euler = (math.radians(45), 0, math.radians(-35)); sun.data.energy = 4.5; sun.data.angle = .05
    sc.world = bpy.data.worlds.new('w'); sc.world.use_nodes = True
    bg = next(n for n in sc.world.node_tree.nodes if n.type == 'BACKGROUND'); bg.inputs[0].default_value = (.50, .62, .80, 1); bg.inputs[1].default_value = 1.0
    try: sc.view_settings.view_transform = 'AgX'
    except TypeError: pass
    cam = bpy.data.objects.new('cam', bpy.data.cameras.new('cam')); sc.collection.objects.link(cam); sc.camera = cam
    sc.render.resolution_x, sc.render.resolution_y = 1600, 900
    for tag, loc, rotx, lens in (('rts', (0, -62, 52), 50, 40), ('low', (0, -40, 7), 82, 32)):
        cam.location = loc; cam.rotation_euler = (math.radians(rotx), 0, 0); cam.data.lens = lens
        sc.render.filepath = PREVIEW.replace('.png', '_%s.png' % tag)
        bpy.ops.render.render(write_still=True)
        print('[se] preview', sc.render.filepath)
