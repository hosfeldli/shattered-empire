# Trees for the terrain: a painted leaf atlas, card-crowned tree meshes in three LODs, and far impostors rendered from them.
#
#   FoliageAtlas.png (Resources/Textures, 2048 x 2048, RGBA, sRGB):
#     top left   (u 0-.5, v .5-1)  the broadleaf leaf cluster: a forked twig under two layers of overlapping leaves (a
#                darker back layer fills the gaps, so the cluster reads as a leafy clump with a leafy edge, not a lace of holes)
#     top right  (u .5-1, v .5-1)  the spruce frond: paired branchlets, each a SOLID needle bed with needle strokes over it,
#                so the alpha is one serrated silhouette instead of thousands of 2-pixel needles (foliage lane 2026-12-22:
#                the hair-thin needles were the "pine needle speckle": at a mip or two they turned into sub-pixel alpha noise)
#     bottom     whole-tree impostors for the far LOD, RENDERED from each species' LOD0 mesh (Cycles, unlit: vertex colour x
#                atlas) so a far tree has the same crown, colour and baked shade as the near one: a side view per species
#                along the bottom, a top view per species above it (the RTS camera looks down at 45-52 degrees)
#     Colour is a light, nearly neutral detail layer: the tree's instance colour supplies the hue (species, season, biome,
#     burnt woods). SE/Foliage divides the detail by its mean (printed here as LEAF_MEAN; RenderResources.FoliageLeafMean),
#     so a textured crown, its impostor and the untextured far speck share one brightness. Shrubs (build_shrubs.py) and
#     town trees use the two top regions too; their layout must not move.
#     Import (Editor/FoliageImport.cs): mipmaps preserve alpha coverage at the .35 cutoff, 2048, high quality compression.
#   Tree<Species> / Tree<Species>Lo / Tree<Species>_lod2 (.bytes, SEM1) for Broadleaf, Fir (a Norway spruce), Poplar, Oak,
#     Birch: trunk and limbs (surface 13, bark: SE/Foliage keeps it untinted and furrows it), a crown of crossed leaf-cluster
#     cards (surface 12) whose normals point out of the crown volume so it lights as one leafy mass, baked crown occlusion in
#     the vertex colour; Lo keeps the same crown with fewer, larger crossed cards; _lod2 is three crossed impostor cards and
#     a crown-top card (8 triangles). Heights in model units (the terrain scales them by .38-.61, 1 unit = 25 m): spruce
#     and poplar stand taller than the round broadleaf, oak and birch lower and the oak much broader, as in life.
#
#   headless:  "<blender.exe>" -b --factory-startup --python-exit-code 1 --python tools/blender/build_trees.py -- <models dir> <textures dir> [--preview <png>]
import sys, os, math, random, struct
import numpy as np

args = sys.argv[sys.argv.index('--') + 1:] if '--' in sys.argv else []
OUT = os.path.abspath(args[0]) if args else os.path.join(os.getcwd(), 'out')
TEX = os.path.abspath(args[1]) if len(args) > 1 else OUT
PREVIEW = os.path.abspath(args[args.index('--preview') + 1]) if '--preview' in args else None
PLAIN, FOLIAGE, BARKS = 0, 12, 13

# ------------------------------------------------------------------ atlas painting
W = H = 2048
img = np.zeros((H, W, 4), np.float32)   # row 0 = bottom (Blender and Unity UV convention); sRGB-encoded colour
YY, XX = np.mgrid[0:H, 0:W].astype(np.float32)
CLIP = [0, W, 0, H]                      # the region being painted (nothing spills into the neighbouring region)


def paint(x0, x1, y0, y1, alpha, rgb):
    reg = img[y0:y1, x0:x1]
    a = np.clip(alpha, 0, 1)[..., None]
    reg[..., :3] = reg[..., :3] * (1 - a) + np.asarray(rgb, np.float32) * a
    reg[..., 3:] = reg[..., 3:] * (1 - a) + a


def box(ax, ay, bx, by, pad):
    x0, x1 = int(max(CLIP[0], min(ax, bx) - pad)), int(min(CLIP[1], max(ax, bx) + pad + 1))
    y0, y1 = int(max(CLIP[2], min(ay, by) - pad)), int(min(CLIP[3], max(ay, by) + pad + 1))
    return x0, x1, y0, y1


def leaf(px, py, ang, length, width, base, tint, kind='broad'):
    """One leaf (or needle stroke) from (px, py) at angle ang: an antialiased shape, shaded along and across."""
    ca, sa = math.cos(ang), math.sin(ang)
    ex, ey = px + ca * length, py + sa * length
    x0, x1, y0, y1 = box(px, py, ex, ey, width + 2)
    if x1 <= x0 or y1 <= y0: return
    dx, dy = XX[y0:y1, x0:x1] - px, YY[y0:y1, x0:x1] - py
    a = dx * ca + dy * sa
    b = -dx * sa + dy * ca
    t = np.clip(a / length, 0, 1)
    if kind == 'needle':
        half = width * (1 - t * .78)
    else:   # ovate, the widest point a third of the way out, a drawn-out tip
        half = width * np.power(np.maximum(np.sin(np.pi * np.power(t, .8)), 0), .62) * (1 - .18 * t)
    inside = np.clip(half - np.abs(b) + .6, 0, 1) * (a >= -.5) * (a <= length + .5)
    edge = 1 - np.clip(np.abs(b) / np.maximum(half, .01), 0, 1)
    if kind == 'needle':
        shade = base * (.82 + .18 * edge) * (.86 + .26 * t)
    else:
        shade = base * (.80 + .20 * edge) * (1 + .09 * np.clip(-b / np.maximum(half, .01), -1, 1))   # the leaf's sunlit half
        shade = shade + (np.abs(b) < 1.6) * .07 * (t < .9) * (t > .04)    # midrib
        shade = shade * (.92 + .14 * t)                                     # paler toward the tip
    rgb = np.clip(shade[..., None] * np.asarray(tint, np.float32), 0, 1)
    paint(x0, x1, y0, y1, inside, rgb)


def stem(p0, p1, r0, r1, col):
    (ax, ay), (bx, by) = p0, p1
    x0, x1, y0, y1 = box(ax, ay, bx, by, max(r0, r1) + 2)
    if x1 <= x0 or y1 <= y0: return
    dx, dy = XX[y0:y1, x0:x1] - ax, YY[y0:y1, x0:x1] - ay
    vx, vy = bx - ax, by - ay
    L2 = max(vx * vx + vy * vy, 1e-6)
    t = np.clip((dx * vx + dy * vy) / L2, 0, 1)
    d = np.hypot(dx - t * vx, dy - t * vy)
    r = r0 + (r1 - r0) * t
    rgb = np.asarray(col, np.float32)[None, None, :] * (.8 + .2 * (1 - np.clip(d / np.maximum(r, .5), 0, 1)))[..., None]
    paint(x0, x1, y0, y1, np.clip(r - d + .6, 0, 1), rgb)


def lens(p0, p1, width, col):
    """A solid needle bed along a branchlet: a lens-shaped fill under the needle strokes (no holes inside a frond)."""
    (ax, ay), (bx, by) = p0, p1
    x0, x1, y0, y1 = box(ax, ay, bx, by, width + 2)
    if x1 <= x0 or y1 <= y0: return
    L = math.hypot(bx - ax, by - ay); ca, sa = (bx - ax) / L, (by - ay) / L
    dx, dy = XX[y0:y1, x0:x1] - ax, YY[y0:y1, x0:x1] - ay
    a = dx * ca + dy * sa; b = -dx * sa + dy * ca
    t = np.clip(a / L, 0, 1)
    half = width * np.power(np.maximum(np.sin(np.pi * np.clip(t * .92 + .04, 0, 1)), 0), .55)
    inside = np.clip(half - np.abs(b) + .6, 0, 1) * (a >= 0) * (a <= L)
    shade = (.62 + .38 * (1 - np.clip(np.abs(b) / np.maximum(half, .01), 0, 1)))
    paint(x0, x1, y0, y1, inside, np.asarray(col, np.float32)[None, None, :] * shade[..., None])


BARKC = (.34, .29, .24)


def paint_cluster():
    """The broadleaf leaf cluster in the top-left 1024 x 1024: a forked twig growing up the card under ~330 leaves."""
    CLIP[:] = [6, 1018, 1030, 2042]
    rnd = random.Random(11)
    cx, y0 = 512, 1024
    twigs = []

    def grow(x, y, ang, length, depth):
        ex, ey = x + math.cos(ang) * length, y + math.sin(ang) * length
        twigs.append(((x, y), (ex, ey), 7.0 - depth * 1.9, 3.4 - depth * .8, depth))
        if depth < 3:
            for k in range(3 if depth == 0 else 2):
                t = .28 + k * .24 + rnd.uniform(-.05, .05)
                sx, sy = x + (ex - x) * t, y + (ey - y) * t
                side = 1 if (k + depth) % 2 else -1
                grow(sx, sy, ang + side * rnd.uniform(.5, .85), length * rnd.uniform(.42, .58), depth + 1)
    grow(cx, y0 + 12, math.pi / 2 + .04, 700, 0)
    ecx, ecy, erx, ery = cx, y0 + 560, 420, 420       # the cluster's rounded envelope
    for p0, p1, r0, r1, _ in twigs: stem(p0, p1, r0, r1, BARKC)

    def leaves(spacing, lmin, lmax, bmin, bmax, spread, layer):
        for p0, p1, _, _, depth in twigs:
            L = math.hypot(p1[0] - p0[0], p1[1] - p0[1]); ang0 = math.atan2(p1[1] - p0[1], p1[0] - p0[0])
            n = max(1, int(L / spacing))
            for k in range(n):
                t = (k + .7) / (n + .4)
                x, y = p0[0] + (p1[0] - p0[0]) * t, p0[1] + (p1[1] - p0[1]) * t
                if y < y0 + 110: continue
                side = 1 if (k + layer) % 2 else -1
                ang = ang0 + side * rnd.uniform(.5, 1.2) * spread
                Ln = rnd.uniform(lmin, lmax) * (1 - .22 * t)
                tipx, tipy = x + math.cos(ang) * Ln, y + math.sin(ang) * Ln
                if ((tipx - ecx) / erx) ** 2 + ((tipy - ecy) / ery) ** 2 > 1: continue
                tint = (rnd.uniform(.78, .90), 1.0, rnd.uniform(.66, .80))
                leaf(x, y, ang, Ln, Ln * rnd.uniform(.30, .38), rnd.uniform(bmin, bmax), tint)
            if depth >= 2:   # a leaf at every tip
                leaf(p1[0], p1[1], ang0 + rnd.uniform(-.25, .25), lmax * .9, lmax * .32, rnd.uniform(bmax - .1, bmax), (.84, 1, .74))
    for _ in range(260):   # a shaded fill of loose leaves deep in the clump (no see-through lace in the middle)
        while True:
            fx, fy = rnd.uniform(-1, 1), rnd.uniform(-1, 1)
            if fx * fx + fy * fy < .72: break
        Ln = rnd.uniform(56, 80)
        leaf(ecx + fx * erx * .92, ecy + fy * ery * .92, rnd.uniform(0, math.tau), Ln, Ln * .34, rnd.uniform(.24, .36), (rnd.uniform(.78, .9), 1.0, rnd.uniform(.66, .8)))
    leaves(19, 62, 88, .30, .44, 1.25, 0)     # the back layer: darker, wider, fills the gaps
    leaves(14, 54, 80, .52, .80, 1.0, 1)      # the front layer
    a = img[1024:2048, 0:1024, 3]
    inside = ((XX[1024:2048, 0:1024] - ecx) / erx) ** 2 + ((YY[1024:2048, 0:1024] - ecy) / ery) ** 2 <= 1
    print('[se] cluster coverage inside its envelope %.2f' % float((a[inside] > .35).mean()))


def paint_frond():
    """The spruce frond in the top-right 1024 x 1024: a stem growing up the card with paired branchlets, each a solid needle
    bed under needle strokes that point forward, darker at the stem, paler new growth at the tips."""
    CLIP[:] = [1030, 2042, 1030, 2042]
    rnd = random.Random(12)
    cx, y0 = 1536, 1024
    base, tip = (cx, y0 + 8), (cx + 6, y0 + 1004)
    n = 14
    for k in range(n):
        t = (k + .5) / n
        sx, sy = base[0] + (tip[0] - base[0]) * t, base[1] + (tip[1] - base[1]) * t
        reach = 430 * min(1, (t + .05) * 3.2) * (1 - t) ** .75 + 40
        for side in (-1, 1):
            a = math.pi / 2 - side * (1.05 - .35 * t + rnd.uniform(-.06, .06))
            ex, ey = sx + math.cos(a) * reach, sy + math.sin(a) * reach
            lens((sx, sy), (ex, ey), 15 * (1 - .4 * t) + 6, (.30, .36, .30))
            L = reach
            for j in range(int(L / 6.5)):
                u = j * 6.5 / L
                px, py = sx + (ex - sx) * u, sy + (ey - sy) * u
                nl = (40 + 18 * (1 - t)) * (1 - .45 * u) + 10
                for s2 in (-1, 1):
                    tint = (.82, 1.0, .86) if u < .8 else (.90, 1.0, .74)
                    leaf(px, py, a + s2 * rnd.uniform(.55, .85), nl * rnd.uniform(.85, 1.1), 3.4, rnd.uniform(.30, .42) + .22 * u, tint, 'needle')
            stem((sx, sy), (ex, ey), 3.4, 1.4, BARKC)
            for j in range(int(L / 9)):   # needles lying over the branchlet itself
                u = j * 9 / L
                px, py = sx + (ex - sx) * u, sy + (ey - sy) * u
                leaf(px, py, a + rnd.uniform(-.35, .35), 30 * (1 - .4 * u), 3.0, rnd.uniform(.36, .5) + .18 * u, (.84, 1.0, .82), 'needle')
    stem(base, tip, 8, 2.5, BARKC)
    for j in range(150):   # the leader's own needles
        u = j / 150
        px, py = base[0] + (tip[0] - base[0]) * u, base[1] + (tip[1] - base[1]) * u
        if py < y0 + 30: continue
        for s2 in (-1, 1):
            leaf(px, py, math.pi / 2 - s2 * rnd.uniform(.5, .9), 36 * (1 - .5 * u) + 10, 3.4, rnd.uniform(.32, .46) + .18 * u, (.84, 1.0, .84), 'needle')
    a = img[1024:2048, 1024:2048, 3]
    print('[se] frond coverage of its card %.2f' % float((a > .35).mean()))


paint_cluster()
paint_frond()
CLIP[:] = [0, W, 0, H]

# the mean linear detail of the leaf regions (SE/Foliage divides by it): luminance of the covered texels
def srgb_to_lin(c): return np.where(c <= .04045, c / 12.92, ((c + .055) / 1.055) ** 2.4)
top = img[1024:2048]
cov = top[..., 3] > .35
lin = srgb_to_lin(top[..., :3][cov])
LEAF_MEAN = float((lin @ np.array([.3, .59, .11], np.float32)).mean())
print('[se] LEAF_MEAN %.3f (RenderResources.FoliageLeafMean)' % LEAF_MEAN)

# ------------------------------------------------------------------ meshes (Unity space: y up)
def norm(v):
    l = math.sqrt(v[0] ** 2 + v[1] ** 2 + v[2] ** 2) or 1
    return (v[0] / l, v[1] / l, v[2] / l)
def add(a, b, s=1): return (a[0] + b[0] * s, a[1] + b[1] * s, a[2] + b[2] * s)
def cross(a, b): return (a[1] * b[2] - a[2] * b[1], a[2] * b[0] - a[0] * b[2], a[0] * b[1] - a[1] * b[0])
def c8(col, k=1.): return tuple(int(255 * max(0, min(1, ch * k))) for ch in col)


class Tree:
    def __init__(self, name): self.name, self.v, self.i = name, [], []

    def vert(self, p, n, c, s, uv):
        self.v.append((p, n, c, s, uv)); return len(self.v) - 1

    def tube(self, pts, radii, sides, col, marks=None):
        rings = []
        for k, (p, r) in enumerate(zip(pts, radii)):
            d = norm(tuple(b - a for a, b in zip(pts[max(0, k - 1)], pts[min(len(pts) - 1, k + 1)])))
            side = norm(cross(d, (0, 0, 1) if abs(d[2]) < .9 else (1, 0, 0)))
            up = cross(side, d)
            ring = []
            shade = .74 + .26 * (k / max(1, len(pts) - 1))
            if marks: shade *= marks(k)
            for j in range(sides):
                a = j / sides * math.tau
                n = add(tuple(x * math.cos(a) for x in side), tuple(x * math.sin(a) for x in up))
                ring.append(self.vert(add(p, n, r), n, c8(col, shade), BARKS, (0, 0)))
            rings.append(ring)
        for k in range(len(rings) - 1):
            for j in range(sides):
                a, b = rings[k][j], rings[k][(j + 1) % sides]
                c, d = rings[k + 1][j], rings[k + 1][(j + 1) % sides]
                self.i += [a, c, b, b, c, d]

    def card(self, center, right, up, uv0, uv1, normal_of, col):
        corners = [add(add(center, right, -1), up, -1), add(add(center, right, 1), up, -1),
                   add(add(center, right, 1), up, 1), add(add(center, right, -1), up, 1)]
        uvs = [(uv0[0], uv0[1]), (uv1[0], uv0[1]), (uv1[0], uv1[1]), (uv0[0], uv1[1])]
        ids = [self.vert(p, normal_of(p), col(p), FOLIAGE, uv) for p, uv in zip(corners, uvs)]
        self.i += [ids[0], ids[1], ids[2], ids[0], ids[2], ids[3]]

    def tris(self): return len(self.i) // 3

    def bounds(self):
        xs = [p[0] for p, *_ in self.v]; ys = [p[1] for p, *_ in self.v]; zs = [p[2] for p, *_ in self.v]
        return min(xs), max(xs), min(ys), max(ys), min(zs), max(zs)

    def write(self):
        os.makedirs(OUT, exist_ok=True)
        with open(os.path.join(OUT, self.name + '.bytes'), 'wb') as fh:
            fh.write(b'SEM1'); fh.write(struct.pack('<II', len(self.v), len(self.i)))
            for p, *_ in self.v: fh.write(struct.pack('<3f', *p))
            for _, n, *_ in self.v: fh.write(struct.pack('<3f', *n))
            for _, _, c, *_ in self.v: fh.write(struct.pack('<4B', c[0], c[1], c[2], 255))
            for _, _, _, s, _ in self.v: fh.write(struct.pack('<f', float(s)))
            for *_, uv in self.v: fh.write(struct.pack('<2f', *uv))
            fh.write(struct.pack('<%dI' % len(self.i), *self.i))
        print('[se] %-20s %5d verts %4d tris' % (self.name, len(self.v), self.tris()))


BARK = (.60, .47, .37)       # warm grey-brown (SE/Foliage keeps surface 13 untinted)
BIRCH = (.86, .84, .79)      # birch bark: chalk white with dark bands (marks)
TWIG = ((.006, .506), (.494, .994))
SPRIG = ((.506, .506), (.994, .994))
CROWN_TINT = (.86, .90, .80)


def broadleaf(name, lobes, clusters, sides, trunk_h, trunk_r, height, crossed=True, seed=5, size=(.10, .14),
              limbs=6, flare=True, bark=BARK, marks=None, hang=0., card_scale=1., dead=1):
    """trees2 (2026-12-23, "too busy, too thick, blocks the ground"): an OPEN broadleaf. The crown is a few separate clumps
    (lobes: 3-5, with real sky between them) on visible limbs, not one closed shell. Each clump is its own simple mass: its
    cards' normals are spherized about the clump (each clump lights as one ball), and its baked value is a plain lit top over
    a dark underside, so at the tactical zoom a tree reads as a few calm shapes, not leaf noise. A dead bare branch or two
    breaks the outline. hang > 0 turns the cards down (birch). lobes: [(centre, radii)] in model units."""
    r = random.Random(seed)
    t = Tree(name)
    spine = [(0, 0, 0), (.006, trunk_h * .25, .002), (.014, trunk_h * .5, -.006), (.010, trunk_h * .78, .004), (.0, trunk_h, .01)]
    t.tube(spine, [trunk_r, trunk_r * .80, trunk_r * .68, trunk_r * .58, trunk_r * .45], sides, bark, marks)
    if flare:
        for k in range(4):   # root flare into the ground
            a = k * math.pi / 2 + .4
            t.tube([(math.cos(a) * trunk_r * 1.7, -.012, math.sin(a) * trunk_r * 1.7), (math.cos(a) * trunk_r * .3, trunk_r * 1.6, math.sin(a) * trunk_r * .3)],
                   [trunk_r * .35, trunk_r * .45], 4, bark)
    lo = [l[0][1] - l[1][1] for l in lobes]; hi = [l[0][1] + l[1][1] for l in lobes]
    cy = (min(lo) + max(hi)) / 2; ry = (max(hi) - min(lo)) / 2
    lsides = 4 if sides > 5 else 3
    for (c, rad) in lobes[:limbs]:   # a limb into every clump, from a fork on the trunk, carried into the clump's heart
        start = (0, min(trunk_h * (.62 + r.uniform(0, .3)), c[1] - rad[1] * .4), 0)
        mid = (c[0] * .55, (start[1] + c[1]) * .5 + .015, c[2] * .55)
        t.tube([start, mid, (c[0], c[1] - rad[1] * .15, c[2])], [trunk_r * .46, trunk_r * .30, trunk_r * .14], lsides, bark)
    for k in range(dead):   # a dead bare branch reaching out of the crown between the clumps
        a = r.uniform(0, math.tau)
        start = (0, trunk_h * r.uniform(.78, .95), 0)
        reach = max(max(abs(l[0][0]) + l[1][0], abs(l[0][2]) + l[1][2]) for l in lobes) * r.uniform(.62, .75)
        mid = (math.cos(a) * reach * .55, start[1] + .07, math.sin(a) * reach * .55)
        end = (math.cos(a + .3) * reach, start[1] + .13, math.sin(a + .3) * reach)
        twig = (math.cos(a - .4) * reach * .8, start[1] + .19, math.sin(a - .4) * reach * .8)
        t.tube([start, mid, end], [trunk_r * .26, trunk_r * .16, trunk_r * .05], 3, bark)
        t.tube([mid, twig], [trunk_r * .11, trunk_r * .04], 3, bark)

    total = sum(l[1][0] * l[1][1] * l[1][2] for l in lobes)
    for (c, rad) in lobes:
        n = max(6, int(round(clusters * rad[0] * rad[1] * rad[2] / total)))

        def normal_of(p, c=c, rad=rad):
            # spherized about the clump (one ball of light per clump), lifted a little so the clump tops catch the sky
            return norm(((p[0] - c[0]) / rad[0], (p[1] - c[1]) / rad[1] + .30, (p[2] - c[2]) / rad[2]))

        def shade(p, c=c, rad=rad):
            v = max(-1., min(1., (p[1] - c[1]) / rad[1]))             # the clump's own top (1) to underside (-1)
            d = math.sqrt(sum(((p[j] - c[j]) / rad[j]) ** 2 for j in range(3)))
            under = max(0., min(1., (cy - p[1]) / ry))                   # the lower crown sits in the upper clumps' shade
            k = .25 + .46 * (v * .5 + .5) + .16 * min(1, d) - .10 * under   # trees2: .22 read too dark; halfway back toward the old tone
            return c8(CROWN_TINT, k)

        for _ in range(n):
            while True:
                d = (r.uniform(-1, 1), r.uniform(-1, 1), r.uniform(-1, 1))
                l = math.sqrt(sum(x * x for x in d))
                if .25 < l <= 1: break
            s = l ** .35
            p = (c[0] + d[0] / l * s * rad[0] * .84, c[1] + d[1] / l * s * rad[1] * .84, c[2] + d[2] / l * s * rad[2] * .84)
            out = norm(((p[0] - c[0]) / rad[0], (p[1] - c[1]) / rad[1] * .7 + .16 - hang, (p[2] - c[2]) / rad[2]))
            side = norm(cross(out, (r.uniform(-.3, .3), 1, r.uniform(-.3, .3))))
            sz = r.uniform(*size) * card_scale
            up = tuple(x * sz for x in out); right = tuple(x * sz * .95 for x in side)
            cen = add(p, out, sz * .30)
            t.card(cen, right, up, TWIG[0], TWIG[1], normal_of, shade)
            if crossed:
                right2 = tuple(x * sz * .9 for x in norm(cross(out, side)))
                t.card(cen, right2, up, TWIG[0], TWIG[1], normal_of, shade)
    return t


def spruce(name, tiers, arms, crossed=True, seed=9, height=1.12, reach0=.185, sides=6):
    """A Norway spruce: tiers of drooping frond cards around a straight leader, a narrow cone down to near the ground (about
    .4 of its height across), the lower tiers longer and heavier, the tip a short upright spire. Crossed: each branch also
    carries a second frond turned about it, so the tiers have depth from the side instead of reading as fins."""
    r = random.Random(seed)
    t = Tree(name)
    hs = height
    t.tube([(0, 0, 0), (0, .3 * hs, .004), (.004, .7 * hs, 0), (0, height, 0)], [.028, .021, .011, .002], sides, (.40, .32, .26))   # in the crown's shade

    def outward(p): return norm((p[0], .45 + (p[1] - .5 * hs) / hs * .35, p[2]))

    def shade(p):
        reach = math.hypot(p[0], p[2]); top = p[1] / hs
        k = .26 + .56 * min(1, reach / .13) + .12 * top   # trees2: dark gaps at the stem, lit frond tips
        return c8((.80, .86, .80), k)

    for k in range(tiers):
        f = k / tiers
        y = (.07 + f * .84) * hs
        reach = reach0 * (1 - f) ** .9 + .03
        for j in range(arms):
            if k > 1 and r.random() < .18: continue   # trees2: a missing branch here and there (sky through the tiers)
            a = j * math.tau / arms + k * 1.21 + r.uniform(-.2, .2)
            radial = (math.cos(a), 0, math.sin(a))
            reach_j = reach * r.uniform(.85, 1.12)
            droop = -.42 - .20 * (1 - f)
            along = norm((radial[0], droop * .55 + .18, radial[2]))
            side = norm(cross(along, (0, 1, 0)))
            flat = norm(add(side, (0, 1, 0), .75 if k % 2 else -.75))
            half = reach_j * .56
            up = tuple(x * half for x in along); right = tuple(x * half * .78 for x in flat)
            cen = add((0, y, 0), along, half * .95)
            t.card(cen, right, up, SPRIG[0], SPRIG[1], outward, shade)
            if crossed:
                tilt = norm(add(cross(along, flat), flat, .4))
                t.card(add(cen, (0, -.012, 0)), tuple(x * half * .72 for x in tilt), up, SPRIG[0], SPRIG[1], outward, shade)
    for a in (0, math.pi / 3, 2 * math.pi / 3):   # the leader's upright spire, a little ragged (trees2)
        right = (math.cos(a) * .03, 0, math.sin(a) * .03)
        lean = r.uniform(-.012, .012)
        t.card((lean, height - .05, -lean), right, (lean, .06, 0), SPRIG[0], SPRIG[1], outward, shade)
    return t


# ------------------------------------------------------------------ species
SPECIES = []   # (key, lod0, lo)
# a real broadleaf carries its crown over about two thirds of its height (the old .5-tall bare trunk read as a lollipop)
# trees2 (2026-12-23): open crowns of a few separate clumps on visible limbs, smaller and narrower than the closed shells
# before, so the ground and the units under and between trees stay in view from the RTS camera
BROAD = [((0, .84, .02), (.13, .10, .12)), ((.24, .64, .05), (.11, .09, .10)), ((-.22, .66, -.09), (.11, .09, .10)),
         ((.04, .58, -.23), (.10, .08, .09)), ((-.07, .52, .21), (.09, .07, .09))]
def narrow(lobes, k=.85, kr=.9):
    """trees2: draw a crown in toward its trunk (centres x k across, radii x kr), keeping the gaps between its clumps."""
    return [((c[0] * k, c[1], c[2] * k), (r[0] * kr, r[1], r[2] * kr)) for c, r in lobes]
BROAD = narrow(BROAD)
SPECIES.append(('Broadleaf', broadleaf('TreeBroadleaf', BROAD, 150, 8, .44, .040, 1.0, size=(.065, .09)),
                broadleaf('TreeBroadleafLo', BROAD, 52, 5, .44, .040, 1.0, limbs=5, flare=False, card_scale=1.4, size=(.07, .09), dead=0)))
SPECIES.append(('Fir', spruce('TreeFir', 14, 7), spruce('TreeFirLo', 8, 5, sides=4)))
# poplar: a narrow column of small clumps up a tall trunk
POPLAR = [((0, .44, .02), (.075, .10, .075)), ((.02, .63, -.01), (.085, .12, .085)), ((-.015, .84, .015), (.075, .11, .075)), ((.005, 1.01, 0), (.05, .08, .05))]
SPECIES.append(('Poplar', broadleaf('TreePoplar', POPLAR, 110, 8, .30, .032, 1.12, seed=7, size=(.055, .075), dead=0),
                broadleaf('TreePoplarLo', POPLAR, 42, 5, .30, .032, 1.12, seed=7, limbs=4, flare=False, card_scale=1.35, size=(.06, .075), dead=0)))
# oak: broad and layered, flat clumps spread wide on a short heavy trunk, two dead limbs
OAK_WIDE = [((0, .66, 0), (.17, .09, .16)), ((.32, .53, .07), (.12, .07, .11)), ((-.30, .55, -.06), (.12, .07, .12)),
       ((.04, .51, .30), (.11, .07, .10)), ((-.07, .53, -.29), (.11, .07, .10))]
OAK = narrow(OAK_WIDE, .86, .92)
SPECIES.append(('Oak', broadleaf('TreeOak', OAK, 170, 8, .40, .058, .82, seed=11, size=(.07, .10), dead=2),
                broadleaf('TreeOakLo', OAK, 60, 5, .40, .058, .82, seed=11, limbs=5, flare=False, card_scale=1.4, size=(.075, .10), dead=0)))
# birch: airy, a few small drooping clumps high on a slender white trunk
BIRCHL = [((0, .70, 0), (.10, .12, .10)), ((.13, .55, .05), (.08, .09, .08)), ((-.11, .58, -.06), (.08, .10, .08)), ((.02, .87, .01), (.06, .07, .06))]
def birch_marks(k): return .55 if k in (1, 3) else 1.0
SPECIES.append(('Birch', broadleaf('TreeBirch', BIRCHL, 100, 7, .64, .024, .9, seed=13, size=(.055, .075), bark=BIRCH, marks=birch_marks, hang=.55),
                broadleaf('TreeBirchLo', BIRCHL, 40, 5, .64, .024, .9, seed=13, limbs=4, flare=False, card_scale=1.35, size=(.06, .075), bark=BIRCH, marks=birch_marks, hang=.55, dead=0)))

# ------------------------------------------------------------------ impostor cells (bottom half of the atlas)
SIDE_H, TOP_S, PAD = 520, 392, 8
cells = {}
x = PAD
for key, hi, _ in SPECIES:
    x0b, x1b, y0b, y1b, z0b, z1b = hi.bounds()
    half_w = max(abs(x0b), abs(x1b), abs(z0b), abs(z1b))
    wpx = int(math.ceil(SIDE_H * (2 * half_w) / (y1b - y0b)))
    cells[key] = {'side': (x, PAD, wpx, SIDE_H), 'half_w': half_w, 'y0': y0b, 'y1': y1b}
    x += wpx + PAD
assert x <= W, 'impostor side cells overflow the atlas: %d' % x
for k, (key, _, _) in enumerate(SPECIES):
    cells[key]['top'] = (PAD + k * (TOP_S + PAD), SIDE_H + 3 * PAD, TOP_S, TOP_S)
print('[se] impostor side cells end at x %d of %d' % (x, W))


def uv_rect(cell):
    cx, cy, cw, ch = cell
    return (cx / W, cy / H), ((cx + cw) / W, (cy + ch) / H)


def save_png(path, name='FoliageAtlas'):
    import bpy
    im = bpy.data.images.get(name) or bpy.data.images.new(name, W, H, alpha=True, float_buffer=False)
    im.pixels.foreach_set(img.reshape(-1))
    im.filepath_raw = path; im.file_format = 'PNG'
    im.save()
    return im


def render_impostors():
    """Render each species' LOD0 from the side and from above (unlit: vertex colour x atlas, alpha-clipped at .35) into its cells."""
    import bpy
    tmpdir = os.path.join(TEX, '_impostor_tmp'); os.makedirs(tmpdir, exist_ok=True)
    atlas_path = os.path.join(tmpdir, 'atlas_leaves.png')
    save_png(atlas_path, 'FoliageAtlasLeaves')
    atlas = bpy.data.images.load(atlas_path)
    scene = bpy.context.scene   # headless and factory-started: this process's own empty scene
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
    mixc = nt.nodes.new('ShaderNodeMix'); mixc.data_type = 'RGBA'
    nt.links.new(lf.outputs['Fac'], sock(mixc.inputs, 'Factor', 'VALUE')); sock(mixc.inputs, 'A', 'RGBA').default_value = (1, 1, 1, 1)
    nt.links.new(tx.outputs['Color'], sock(mixc.inputs, 'B', 'RGBA'))
    mul = nt.nodes.new('ShaderNodeMix'); mul.data_type = 'RGBA'; mul.blend_type = 'MULTIPLY'; sock(mul.inputs, 'Factor', 'VALUE').default_value = 1
    nt.links.new(vc.outputs['Color'], sock(mul.inputs, 'A', 'RGBA')); nt.links.new(sock(mixc.outputs, 'Result', 'RGBA'), sock(mul.inputs, 'B', 'RGBA'))
    em = nt.nodes.new('ShaderNodeEmission'); nt.links.new(sock(mul.outputs, 'Result', 'RGBA'), em.inputs['Color'])
    # alpha: 1 off the leaves, the texture's alpha over the .35 cutoff on them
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
    for key, hi, _ in SPECIES:
        ob = blender_object(hi, mat); scene.collection.objects.link(ob)
        c = cells[key]; hw = c['half_w'] * 1.0; y0b, y1b = c['y0'], c['y1']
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
            img[cy:cy + ch, cx:cx + cw] = px
            bpy.data.images.remove(im)
        scene.collection.objects.unlink(ob)
    print('[se] impostors rendered')


def sock(sockets, name, kind):
    return next(x for x in sockets if x.name == name and x.type == kind)


def blender_object(t, mat):
    import bpy
    me = bpy.data.meshes.new(t.name)
    verts = [(p[0], p[2], p[1]) for p, *_ in t.v]   # Unity (x, y up, z) -> Blender (x, z, y)
    faces = [(t.i[k], t.i[k + 1], t.i[k + 2]) for k in range(0, len(t.i), 3)]
    me.from_pydata(verts, [], faces)
    col = me.color_attributes.new('Col', 'BYTE_COLOR', 'POINT')
    for k, (_, _, c, _, _) in enumerate(t.v): col.data[k].color_srgb = (c[0] / 255, c[1] / 255, c[2] / 255, 1)
    lf = me.attributes.new('leaf', 'FLOAT', 'POINT')
    for k, (_, _, _, s, _) in enumerate(t.v): lf.data[k].value = 1.0 if s == FOLIAGE else 0.0
    uvl = me.uv_layers.new(name='UV')
    for poly in me.polygons:
        for li in poly.loop_indices: uvl.data[li].uv = t.v[me.loops[li].vertex_index][4]
    me.materials.append(mat)
    me.update()
    return bpy.data.objects.new(t.name, me)


def far_cards(key, name):
    """The far LOD: three vertical impostor cards at 60 degrees and a crown-top card (8 triangles), sized to the tree."""
    t = Tree(name)
    c = cells[key]; hw = c['half_w']; y0b, y1b = c['y0'], c['y1']
    side0, side1 = uv_rect(c['side']); top0, top1 = uv_rect(c['top'])
    h = y1b - y0b
    white = lambda p: (255, 255, 255)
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
render_impostors()
for key, hi, lo in SPECIES:
    far_cards(key, 'Tree%s_lod2' % key).write()
os.makedirs(TEX, exist_ok=True)
save_png(os.path.join(TEX, 'FoliageAtlas.png'))
print('[se] FoliageAtlas', W, H, 'LEAF_MEAN %.3f' % LEAF_MEAN)
