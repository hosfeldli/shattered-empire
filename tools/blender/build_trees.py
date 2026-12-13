# Trees for the terrain: a painted leaf atlas and card-crowned tree meshes.
#
#   FoliageAtlas.png (Resources/Textures): left half a broadleaf twig cluster, right half a fir sprig, painted
#     leaf by leaf and needle by needle into an RGBA image (alpha-tested in SE/InstancedLit, surface Foliage).
#     The colour is a light, nearly neutral detail layer: the tree's instance colour supplies the hue, so
#     groves, autumn stands and burnt woods still tint correctly.
#   TreeBroadleaf / TreeBroadleafLo / TreeFir / TreeFirLo (.bytes, SEM1): a tapered, curving trunk with root
#     flare and limbs, and a crown of crossed leaf-cluster cards. Card normals point out of the crown volume
#     (not along each card), so a crown lights like one leafy mass with a bright sunlit side and a shaded
#     side, instead of a scatter of dark shards. Cards deep in the crown carry baked occlusion.
#   Trees are ~1 unit tall; the terrain scales them to 11-17 m.
#
#   headless:  "<blender.exe>" -b --factory-startup --python-exit-code 1 --python tools/blender/build_trees.py -- <models dir> <textures dir>
import sys, os, math, random, struct
import numpy as np

if '--' in sys.argv:
    OUT = sys.argv[sys.argv.index('--') + 1]
    TEX = sys.argv[sys.argv.index('--') + 2]
else:
    OUT = TEX = os.path.join(os.getcwd(), 'out')
PLAIN, FOLIAGE = 0, 12

# ------------------------------------------------------------------ atlas
W, H = 1024, 1024   # 2026-12-12: top half the twig and sprig (as before), bottom half four whole-tree impostors
OY = [512]          # paint offset (rows): the twig and sprig go to the top half
img = np.zeros((H, W, 4), np.float32)   # row 0 = bottom (Blender and Unity UV convention)
YY, XX = np.mgrid[0:H, 0:W].astype(np.float32)


def paint(x0, x1, y0, y1, alpha, rgb):
    """Composite a coverage mask (alpha) with colour rgb (HxWx3 or 3) over the image region."""
    reg = img[y0:y1, x0:x1]
    a = np.clip(alpha, 0, 1)[..., None]
    reg[..., :3] = reg[..., :3] * (1 - a) + np.asarray(rgb, np.float32) * a
    reg[..., 3:] = reg[..., 3:] * (1 - a) + a


def leaf(px, py, ang, length, width, base, rnd, needle=False):
    py = py + OY[0]
    ca, sa = math.cos(ang), math.sin(ang)
    ex, ey = px + ca * length, py + sa * length
    pad = width + 2
    x0, x1 = int(max(0, min(px, ex) - pad)), int(min(W, max(px, ex) + pad + 1))
    y0, y1 = int(max(0, min(py, ey) - pad)), int(min(H, max(py, ey) + pad + 1))
    if x1 <= x0 or y1 <= y0: return
    dx, dy = XX[y0:y1, x0:x1] - px, YY[y0:y1, x0:x1] - py
    a = dx * ca + dy * sa            # along the leaf
    b = -dx * sa + dy * ca           # across
    t = np.clip(a / length, 0, 1)
    if needle: half = width * (1 - t * .7)
    else: half = width * np.power(np.maximum(np.sin(np.pi * t), 0), .75) * (1 - .25 * t)
    inside = np.clip(half - np.abs(b) + .5, 0, 1) * (a >= -.5) * (a <= length + .5)
    edge = 1 - np.clip(np.abs(b) / np.maximum(half, .01), 0, 1)
    shade = base * (.72 + .28 * edge)
    if not needle:
        shade = shade + (np.abs(b) < 1.1) * .10 * (t < .92)                      # midrib
        shade = shade * (1 - .12 * np.clip((t - .55) * 2, 0, 1) * (b > 0))        # curled half in shadow
    tint = np.array([.84, 1.0, .74]) if not needle else np.array([.80, 1.0, .86])
    rgb = np.clip(shade[..., None] * tint, 0, 1)
    paint(x0, x1, y0, y1, inside, rgb)


def stem(p0, p1, r0, r1, col):
    (ax, ay), (bx, by) = (p0[0], p0[1] + OY[0]), (p1[0], p1[1] + OY[0])
    x0, x1 = int(max(0, min(ax, bx) - r0 - 2)), int(min(W, max(ax, bx) + r0 + 3))
    y0, y1 = int(max(0, min(ay, by) - r0 - 2)), int(min(H, max(ay, by) + r0 + 3))
    dx, dy = XX[y0:y1, x0:x1] - ax, YY[y0:y1, x0:x1] - ay
    vx, vy = bx - ax, by - ay
    L2 = max(vx * vx + vy * vy, 1e-6)
    t = np.clip((dx * vx + dy * vy) / L2, 0, 1)
    d = np.hypot(dx - t * vx, dy - t * vy)
    r = r0 + (r1 - r0) * t
    paint(x0, x1, y0, y1, np.clip(r - d + .5, 0, 1), col)


rnd = random.Random(11)
# broadleaf cluster: a forked twig carrying ~110 leaves, growing up the card
twigs = []
def grow(x, y, ang, length, depth):
    ex, ey = x + math.cos(ang) * length, y + math.sin(ang) * length
    twigs.append(((x, y), (ex, ey), 3.2 - depth * .9, 1.6 - depth * .4))
    if depth < 2:
        for k in range(3 if depth == 0 else 2):
            t = .35 + k * .25 + rnd.uniform(-.05, .05)
            sx, sy = x + (ex - x) * t, y + (ey - y) * t
            grow(sx, sy, ang + (1 if k % 2 else -1) * rnd.uniform(.45, .8), length * rnd.uniform(.45, .6), depth + 1)
grow(256, 8, math.pi / 2 + .05, 470, 0)
for p0, p1, r0, r1 in twigs: stem(p0, p1, r0, r1, (.30, .27, .22))
for p0, p1, r0, r1 in twigs:
    n = int(math.hypot(p1[0] - p0[0], p1[1] - p0[1]) / 10)
    ang0 = math.atan2(p1[1] - p0[1], p1[0] - p0[0])
    for k in range(n):
        t = (k + 1) / (n + 1)
        x, y = p0[0] + (p1[0] - p0[0]) * t, p0[1] + (p1[1] - p0[1]) * t
        if y < 60: continue
        side = 1 if k % 2 else -1
        ang = ang0 + side * rnd.uniform(.55, 1.15)
        L = rnd.uniform(34, 58) * (1 - .25 * t)
        leaf(x, y, ang, L, L * .30, rnd.uniform(.42, .70), rnd)
    leaf(p1[0], p1[1], ang0 + rnd.uniform(-.2, .2), 60, 18, rnd.uniform(.5, .7), rnd)

# fir sprig: a stem with paired branchlets, every stem densely set with needles
def needles(p0, p1, density, length):
    L = math.hypot(p1[0] - p0[0], p1[1] - p0[1]); ang0 = math.atan2(p1[1] - p0[1], p1[0] - p0[0])
    for k in range(int(L / density)):
        t = k * density / L
        x, y = p0[0] + (p1[0] - p0[0]) * t, p0[1] + (p1[1] - p0[1]) * t
        for side in (-1, 1):
            leaf(x, y, ang0 + side * rnd.uniform(.55, .95), length * rnd.uniform(.8, 1.15) * (1 - .35 * t), 2.3, rnd.uniform(.32, .52), rnd, needle=True)
cx = 768
main = ((cx, 6), (cx + 6, 500))
stem(main[0], main[1], 4, 1.5, (.28, .24, .20))
for k in range(9):
    y = 50 + k * 50; reach = 230 * (1 - k / 11) + 30
    for side in (-1, 1):
        a = math.pi / 2 - side * (1.0 - k * .03)
        p1 = (cx + math.cos(a) * reach, y + math.sin(a) * reach * .55)
        stem((cx, y), p1, 2.4, 1.0, (.28, .24, .20))
        needles((cx, y), p1, 4.5, 24)
needles(main[0], main[1], 4, 26)

# whole-tree impostors (2026-12-12) for the cross-card far level: four 256 x 512 cells along the bottom half,
# u = cell / 4, v 0 .. .5: broadleaf, fir, poplar, oak. Painted leaf by leaf like the clusters, lit from the top left,
# the crown's interior darker than its rim, so a crossed pair of these reads as a round tree.
OY[0] = 0
IMP = {'broadleaf': 0, 'fir': 1, 'poplar': 2, 'oak': 3}

def crown_impostor(cell, trunk_top, trunk_w, lobes, n, leaf_len, seed):
    rr = random.Random(seed)
    x0 = cell * 256; cx = x0 + 128
    stem((cx, 2), (cx + 3, trunk_top), trunk_w, trunk_w * .45, (.30, .26, .21))
    for k in range(5):   # limbs into the crown
        lx, ly, lrx, lry = lobes[rr.randrange(len(lobes))]
        stem((cx + 2, trunk_top * (.6 + .08 * k)), (x0 + lx + rr.uniform(-.4, .4) * lrx, ly + rr.uniform(-.2, .4) * lry), trunk_w * .45, 1.2, (.30, .26, .21))
    ys = [l[1] - l[3] for l in lobes] + [l[1] + l[3] for l in lobes]
    ylo, yhi = min(ys), max(ys)
    pts = []
    while len(pts) < n:
        x, y = rr.uniform(0, 256), rr.uniform(ylo, yhi)
        q = min(math.hypot((x - lx) / lrx, (y - ly) / lry) for lx, ly, lrx, lry in lobes)
        if q <= 1: pts.append((q, x0 + x, y))
    pts.sort()
    for q, x, y in pts:
        h = (y - ylo) / max(1, yhi - ylo)
        base = .30 + .32 * q + .14 * h + .06 * (1 if x < cx else -1) * q
        L = leaf_len * rr.uniform(.75, 1.2)
        leaf(x, y, rr.uniform(0, math.tau), L, L * .32, min(.82, base), rr)

def fir_impostor(cell, seed):
    rr = random.Random(seed)
    x0 = cell * 256; cx = x0 + 128
    stem((cx, 2), (cx + 2, 505), 7, 1.5, (.28, .24, .20))
    tiers = 15
    for k in range(tiers):
        y = 40 + k * (455 / tiers)
        w = 118 * (1 - (y - 40) / 470) ** .9 + 8
        for side in (-1, 1):
            end = (cx + side * w * rr.uniform(.85, 1.05), y - 14 - 10 * (1 - k / tiers))
            needles((cx, y), end, 3.6, 24 + 10 * (1 - k / tiers))
            stem((cx, y), end, 2.2, .8, (.27, .23, .19))
    needles((cx, 440), (cx + 2, 508), 3.5, 18)

crown_impostor(IMP['broadleaf'], 250, 8, [(128, 350, 112, 120), (78, 310, 60, 62), (180, 318, 62, 58), (128, 430, 74, 62)], 1100, 24, 21)
fir_impostor(IMP['fir'], 22)
crown_impostor(IMP['poplar'], 140, 6, [(128, 300, 54, 200), (118, 200, 44, 90), (138, 420, 36, 80)], 900, 18, 23)
crown_impostor(IMP['oak'], 190, 12, [(128, 300, 124, 80), (60, 270, 66, 60), (196, 275, 60, 58), (110, 360, 80, 50), (160, 350, 70, 46)], 1200, 24, 24)

def save_png(path):
    import bpy
    im = bpy.data.images.new('FoliageAtlas', W, H, alpha=True, float_buffer=False)
    im.pixels.foreach_set(img.reshape(-1))
    im.filepath_raw = path; im.file_format = 'PNG'
    im.save()
os.makedirs(TEX, exist_ok=True)
save_png(os.path.join(TEX, 'FoliageAtlas.png'))
print('[se] FoliageAtlas', W, H)

# ------------------------------------------------------------------ meshes (Unity space: y up)
def norm(v):
    l = math.sqrt(v[0] ** 2 + v[1] ** 2 + v[2] ** 2) or 1
    return (v[0] / l, v[1] / l, v[2] / l)
def add(a, b, s=1): return (a[0] + b[0] * s, a[1] + b[1] * s, a[2] + b[2] * s)
def cross(a, b): return (a[1] * b[2] - a[2] * b[1], a[2] * b[0] - a[0] * b[2], a[0] * b[1] - a[1] * b[0])


class Tree:
    def __init__(self): self.v, self.i = [], []

    def vert(self, p, n, c, s, uv):
        self.v.append((p, n, c, s, uv)); return len(self.v) - 1

    def tube(self, pts, radii, sides, col):
        rings = []
        for k, (p, r) in enumerate(zip(pts, radii)):
            d = norm(tuple(b - a for a, b in zip(pts[max(0, k - 1)], pts[min(len(pts) - 1, k + 1)])))
            side = norm(cross(d, (0, 0, 1) if abs(d[2]) < .9 else (1, 0, 0)))
            up = cross(side, d)
            ring = []
            for j in range(sides):
                a = j / sides * math.tau
                n = add(tuple(x * math.cos(a) for x in side), tuple(x * math.sin(a) for x in up))
                shade = .78 + .22 * (k / max(1, len(pts) - 1))
                c = tuple(int(255 * min(1, ch * shade)) for ch in col)
                ring.append(self.vert(add(p, n, r), n, c, PLAIN, (0, 0)))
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

    def write(self, name):
        path = os.path.join(OUT, name + '.bytes')
        with open(path, 'wb') as fh:
            fh.write(b'SEM1'); fh.write(struct.pack('<II', len(self.v), len(self.i)))
            for p, *_ in self.v: fh.write(struct.pack('<3f', *p))
            for _, n, *_ in self.v: fh.write(struct.pack('<3f', *n))
            for _, _, c, *_ in self.v: fh.write(struct.pack('<4B', c[0], c[1], c[2], 255))
            for _, _, _, s, _ in self.v: fh.write(struct.pack('<f', float(s)))
            for *_, uv in self.v: fh.write(struct.pack('<2f', *uv))
            fh.write(struct.pack('<%dI' % len(self.i), *self.i))
        print('[se]', name, len(self.v), 'verts', len(self.i) // 3, 'tris')


BARK = (.62, .47, .36)    # multiplied by the green instance tint -> grey-brown bark
TWIG = ((.005, .505), (.495, .995))      # atlas regions (u0, v0), (u1, v1)
SPRIG = ((.505, .505), (.995, .995))
def cell_uv(name): c = IMP[name]; return ((c * .25 + .004, .008), ((c + 1) * .25 - .004, .492))


def broadleaf(name, lobes, clusters, sides, trunk_h=.52, trunk_r=.040, crossed=True, seed=5):
    """A broadleaf with VOLUME (2026-12-12): the crown is several lobes (sub-crowns), each a shell of leaf clusters;
    each cluster is two crossed cards (a tuft with depth from the side, not a flat umbrella of cards). Card normals
    blend the lobe's and the whole crown's outward direction, so the crown lights as lumpy masses with one sunlit
    side; clusters deep in the crown and under lobes carry baked occlusion.
    lobes: [(centre, radii)] in tree units (about 1 tall)."""
    r = random.Random(seed)
    t = Tree()
    spine = [(0, 0, 0), (.006, trunk_h * .23, .002), (.016, trunk_h * .5, -.006), (.012, trunk_h * .77, .004), (.0, trunk_h, .01)]
    t.tube(spine, [trunk_r, trunk_r * .75, trunk_r * .65, trunk_r * .55, trunk_r * .4], sides, BARK)
    for k in range(4):                                    # root flare
        a = k * math.pi / 2 + .4
        t.tube([(math.cos(a) * trunk_r * 1.4, -.01, math.sin(a) * trunk_r * 1.4), (math.cos(a) * .012, .07, math.sin(a) * .012)], [.012, .016], 4, BARK)
    lo = [l[0][1] - l[1][1] for l in lobes]; hi = [l[0][1] + l[1][1] for l in lobes]
    cy = (min(lo) + max(hi)) / 2; ry = (max(hi) - min(lo)) / 2
    rx = max(max(abs(l[0][0]) + l[1][0], abs(l[0][2]) + l[1][2]) for l in lobes)
    for (c, rad) in lobes[:6 if sides > 5 else 4]:       # a limb into every lobe
        start = (0, trunk_h * (.62 + r.uniform(0, .3)), 0)
        mid = ((start[0] + c[0]) * .5, (start[1] + c[1]) * .5 + .03, (start[2] + c[2]) * .5)
        t.tube([start, mid, c], [.015, .010, .004], 4, BARK)

    def crown_out(p):
        return norm((p[0] / rx, (p[1] - cy) / ry + .25, p[2] / rx))

    total = sum(l[1][0] * l[1][1] * l[1][2] for l in lobes)
    for (c, rad) in lobes:
        n = max(3, int(round(clusters * rad[0] * rad[1] * rad[2] / total)))

        def normal_of(p, c=c, rad=rad):
            lob = norm(((p[0] - c[0]) / rad[0], (p[1] - c[1]) / rad[1] + .2, (p[2] - c[2]) / rad[2]))
            return norm(add(lob, crown_out(p), 1.))

        def shade(p, c=c, rad=rad):
            d_lobe = math.sqrt(sum(((p[j] - c[j]) / rad[j]) ** 2 for j in range(3)))
            d_crown = math.sqrt((p[0] / rx) ** 2 + ((p[1] - cy) / ry) ** 2 + (p[2] / rx) ** 2)
            k = .42 + .30 * min(1, d_lobe) + .22 * min(1, d_crown) + .12 * (p[1] - c[1]) / rad[1]
            return tuple(int(255 * max(0, min(1, ch * k))) for ch in (.86, .90, .80))

        for _ in range(n):
            while True:
                d = (r.uniform(-1, 1), r.uniform(-1, 1), r.uniform(-1, 1))
                l = math.sqrt(sum(x * x for x in d))
                if .2 < l <= 1: break
            s = l ** .4
            p = (c[0] + d[0] / l * s * rad[0] * .9, c[1] + d[1] / l * s * rad[1] * .9, c[2] + d[2] / l * s * rad[2] * .9)
            out = norm(((p[0] - c[0]) * .7 + p[0] * .3, (p[1] - c[1]) * .6 + .12, (p[2] - c[2]) * .7 + p[2] * .3))
            side = norm(cross(out, (r.uniform(-.3, .3), 1, r.uniform(-.3, .3))))
            size = r.uniform(.085, .12) * (1.3 if not crossed else 1)
            up = tuple(x * size for x in out); right = tuple(x * size * .95 for x in side)
            cen = add(p, out, size * .5)
            t.card(cen, right, up, TWIG[0], TWIG[1], normal_of, shade)
            if crossed:   # the second card of the tuft, turned 90 degrees about the cluster's growth direction
                right2 = tuple(x * size * .9 for x in norm(cross(out, side)))
                t.card(cen, right2, up, TWIG[0], TWIG[1], normal_of, shade)
    t.write(name)


def fir(name, tiers, arms, crossed=True, seed=9, height=1.02, reach0=.30):
    """Tiers of drooping branch sprigs around a straight leader. Crossed (2026-12-12): each branch also carries a
    second sprig turned about the branch, so the tiers have depth from the side instead of reading as fins."""
    r = random.Random(seed)
    t = Tree()
    hs = height / 1.02
    t.tube([(0, 0, 0), (0, .3 * hs, .004), (.004, .7 * hs, 0), (0, height, 0)], [.030, .022, .012, .002], 6 if arms > 5 else 4, BARK)

    def outward(p):
        return norm((p[0], .55 + (p[1] - .55 * hs) * .3, p[2]))

    def shade(p):
        reach = math.hypot(p[0], p[2]); top = (p[1] - .12) / (.9 * hs)
        k = .45 + .45 * min(1, reach / .2) + .15 * top
        return tuple(int(255 * max(0, min(1, ch * k))) for ch in (.80, .86, .80))

    for k in range(tiers):
        y = (.14 + k * (.84 / tiers)) * hs
        reach = reach0 * (1 - (y / hs - .14) / .92) ** .85 + .045
        for j in range(arms):
            a = j * math.tau / arms + k * 1.21 + r.uniform(-.15, .15)
            radial = (math.cos(a), 0, math.sin(a))
            droop = -.32 - .15 * (1 - k / tiers)
            along = norm((radial[0], droop * .6 + .25, radial[2]))
            side = norm(cross(along, (0, 1, 0)))
            flat = norm(add(side, (0, 1, 0), .35))
            half = reach * .55 * r.uniform(.9, 1.1)
            up = tuple(x * half for x in along); right = tuple(x * half * .78 for x in flat)
            cen = add((0, y, 0), along, half)
            t.card(cen, right, up, SPRIG[0], SPRIG[1], outward, shade)
            if crossed:
                tilt = norm(add(cross(along, flat), flat, .4))
                t.card(add(cen, (0, -.015, 0)), tuple(x * half * .55 for x in tilt), up, SPRIG[0], SPRIG[1], outward, shade)
    for a in (0, math.pi / 3, 2 * math.pi / 3):
        right = (math.cos(a) * .045, 0, math.sin(a) * .045)
        t.card((0, height - .05, 0), right, (0, .07, 0), SPRIG[0], SPRIG[1], outward, shade)
    t.write(name)


def cross_cards(name, kind, width, height, crown_y, crown_r):
    """The far level (VISUAL_DIRECTION §9: 8-16 triangles): three vertical cards of the whole-tree impostor at 60
    degrees, plus a flat crown card of leaf cluster seen from above (the RTS camera looks down at 45-52 degrees)."""
    t = Tree()
    uv0, uv1 = cell_uv(kind)
    col = lambda p: tuple(int(255 * ch * (.62 + .38 * min(1, p[1] / height))) for ch in (.86, .90, .80))
    normal = lambda p: norm((p[0] * 1.5, .9, p[2] * 1.5))
    for k in range(3):
        a = k * math.pi / 3 + .25
        right = (math.cos(a) * width / 2, 0, math.sin(a) * width / 2)
        t.card((0, height / 2, 0), right, (0, height / 2, 0), uv0, uv1, normal, col)
    if kind == 'fir':   # a flat sprig over the tiers; a broadleaf twig seen flat reads as a star, so broadleaves have none
        t.card((0, crown_y, 0), (crown_r, 0, 0), (0, 0, crown_r), SPRIG[0], SPRIG[1], lambda p: (0, 1, 0), col)
    t.write(name)


os.makedirs(OUT, exist_ok=True)
# The broadleaf: a round crown of six lobes (the shape the terrain has always drawn, now with volume).
BROAD = [((0, .70, 0), (.20, .17, .20)), ((.17, .62, .05), (.15, .13, .15)), ((-.15, .64, .1), (.15, .14, .14)),
         ((.02, .60, -.17), (.15, .13, .14)), ((-.08, .56, -.06), (.14, .12, .14)), ((.08, .80, .06), (.13, .11, .13))]
broadleaf('TreeBroadleaf', BROAD, 150, 8)
broadleaf('TreeBroadleafLo', BROAD, 70, 5, crossed=False)
cross_cards('TreeBroadleaf_lod2', 'broadleaf', .72, 1.0, .68, .30)
fir('TreeFir', 14, 9)
fir('TreeFirLo', 8, 5, crossed=False)
cross_cards('TreeFir_lod2', 'fir', .62, 1.02, .4, .2)
# Species (2026-12-12; the terrain draws them once the world agent wires them, see REQUESTS.md):
# a tall narrow poplar and a broad, low-crowned oak.
POPLAR = [((0, .62, 0), (.10, .30, .10)), ((.03, .45, .03), (.09, .16, .09)), ((-.02, .86, .0), (.07, .14, .07)), ((0, .72, -.04), (.08, .18, .08))]
broadleaf('TreePoplar', POPLAR, 110, 8, trunk_h=.34, trunk_r=.032, seed=7)
broadleaf('TreePoplarLo', POPLAR, 50, 5, trunk_h=.34, trunk_r=.032, crossed=False, seed=7)
cross_cards('TreePoplar_lod2', 'poplar', .42, 1.0, .62, .12)
OAK = [((0, .58, 0), (.30, .16, .28)), ((.26, .52, .08), (.17, .12, .16)), ((-.25, .53, -.06), (.17, .12, .17)),
       ((.05, .52, .25), (.16, .11, .14)), ((-.06, .54, -.24), (.16, .11, .15)), ((-.05, .68, .05), (.18, .10, .17))]
broadleaf('TreeOak', OAK, 170, 8, trunk_h=.40, trunk_r=.055, seed=11)
broadleaf('TreeOakLo', OAK, 76, 5, trunk_h=.40, trunk_r=.055, crossed=False, seed=11)
cross_cards('TreeOak_lod2', 'oak', 1.0, .8, .56, .36)
