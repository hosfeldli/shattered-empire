# fb/treepass (2026-12-30, user: "do another full pass on trees and bushes"): the fourth-generation broadleaves and bushes.
# What it changes against build_foliage2.py (F3_, kept for -perf-off treepass):
#   - leaves: a card is a whole leafy branchlet of a hundred or more small leaves (leaf_sprays.py), rendered with its own
#     normals and thickness, not 3-6 giant leaves;
#   - cards: a six- to eight-sided piece cut to the branchlet's outline and arched like a drooping fan (no flat square, little
#     empty texture to shade), rooted on the twig that carries it, so leaves grow from branches;
#   - crowns: the twigs gather into boughs with soft gaps between them, so a crown has masses, creases and a broken edge at
#     every distance; the shade is one occlusion term in the vertex alpha (no darkened leaf colour under it any more);
#   - trunks slimmer, leaning, with low limbs; bushes are leafy domes down to the ground, without a grass skirt.
# Output (model units as F2/F3: 1 = 25 m, a tree is drawn at .38-.61):
#   F4_<name>[Lo].bytes (SEM1), FoliageAtlas3.png (2048: the top left 1024 square is the new sprays, the rest FoliageAtlas2's
#   bark, spruce, fern and far cells), FoliageLeafN.png (1024: the sprays' normal x, y and thickness).
#   "<blender dir>/5.3/python/bin/python.exe" tools/blender/build_trees4.py <models dir> <textures dir> [--only oak,bush] [--sprays <cache dir>]
import sys, os, math, random, struct
import numpy as np
sys.path.insert(0, os.path.dirname(os.path.abspath(__file__)))
import leaf_sprays as LS

args = [a for a in sys.argv[1:] if not a.startswith('--')]
def opt(name, d=None): return sys.argv[sys.argv.index(name) + 1] if name in sys.argv else d
OUT, TEX = os.path.abspath(sys.argv[1]), os.path.abspath(sys.argv[2])
ONLY = set((opt('--only') or 'oak,bush').split(','))
CACHE = opt('--sprays')
FOLIAGE, BARKS = 12, 13
AW = 2048

# ------------------------------------------------------------------ vectors
def norm(v):
    l = math.sqrt(v[0] ** 2 + v[1] ** 2 + v[2] ** 2) or 1.
    return (v[0] / l, v[1] / l, v[2] / l)
def add(a, b, s=1.): return (a[0] + b[0] * s, a[1] + b[1] * s, a[2] + b[2] * s)
def sub(a, b): return (a[0] - b[0], a[1] - b[1], a[2] - b[2])
def mul(a, s): return (a[0] * s, a[1] * s, a[2] * s)
def cross(a, b): return (a[1] * b[2] - a[2] * b[1], a[2] * b[0] - a[0] * b[2], a[0] * b[1] - a[1] * b[0])
def dot(a, b): return a[0] * b[0] + a[1] * b[1] + a[2] * b[2]
def rot(v, axis, ang):
    axis = norm(axis); c, s = math.cos(ang), math.sin(ang)
    return add(add(mul(v, c), mul(cross(axis, v), s)), mul(axis, dot(axis, v) * (1 - c)))
def c8(rgb, a): return tuple(int(255 * max(0., min(1., x)) + .5) for x in rgb) + (int(255 * max(0., min(1., a)) + .5),)


class Mesh:
    def __init__(self, name): self.name, self.v, self.i = name, [], []
    def vert(self, p, n, c, s, uv): self.v.append((p, n, c, s, uv)); return len(self.v) - 1

    def tube(self, pts, radii, sides, rgb, marks=None):
        """A tapered tube; bark UVs: u wraps by girth, v runs along (the shader tiles the bark strip)."""
        rings, length = [], 0.
        girth = max(1., round(math.tau * radii[0] / .050))
        for k, (p, r) in enumerate(zip(pts, radii)):
            if k: length += math.dist(pts[k], pts[k - 1])
            d = norm(sub(pts[min(len(pts) - 1, k + 1)], pts[max(0, k - 1)]))
            side = norm(cross(d, (0, 0, 1) if abs(d[2]) < .9 else (1, 0, 0))); up = cross(side, d)
            ring = []
            for j in range(sides + 1):
                a = j / sides * math.tau
                n = add(mul(side, math.cos(a)), up, math.sin(a))
                ring.append(self.vert(add(p, n, r), n, c8(mul(rgb, marks(k) if marks else 1.), 1.), BARKS, (j / sides * girth, length * 2.2)))
            rings.append(ring)
        for k in range(len(rings) - 1):
            for j in range(sides):
                a, b, c, d = rings[k][j], rings[k][j + 1], rings[k + 1][j], rings[k + 1][j + 1]
                self.i += [a, c, b, b, c, d]

    def tris(self): return len(self.i) // 3
    def write(self, prefix='F4_'):
        os.makedirs(OUT, exist_ok=True)
        with open(os.path.join(OUT, prefix + self.name + '.bytes'), 'wb') as f:
            f.write(b'SEM1' + struct.pack('<II', len(self.v), len(self.i)))
            f.write(np.array([p for p, *_ in self.v], '<f4').tobytes()); f.write(np.array([n for _, n, *_ in self.v], '<f4').tobytes())
            f.write(np.array([c for _, _, c, *_ in self.v], 'u1').tobytes()); f.write(np.array([s for *_, s, _ in self.v], '<f4').tobytes())
            f.write(np.array([uv for *_, uv in self.v], '<f4').tobytes()); f.write(np.array(self.i, '<u4').tobytes())
        ys = [p[1] for p, *_ in self.v]; xs = [abs(p[0]) for p, *_ in self.v]
        print('[se] %-22s %5d verts %5d tris (leaf %d)  height %.2f half width %.2f' % (prefix + self.name, len(self.v), self.tris(),
              sum(1 for k in range(0, len(self.i), 3) if self.v[self.i[k]][3] == FOLIAGE), max(ys), max(xs)))


# ------------------------------------------------------------------ the sprays
SPRAYS = {   # name: (cell x, y in the atlas, painter)
    'oak': (0, 1024, lambda: LS.branchlet(512, 11, 'oak', .100, .31, 10, fill=1.10, ss=3)),
    'broad': (0, 1536, lambda: LS.branchlet(512, 23, 'broad', .105, .30, 10, fill=1.05, ss=3)),
    'hazel': (512, 1536, lambda: LS.branchlet(512, 37, 'hazel', .092, .40, 10, fill=1.05, ss=3)),
    'birch': (512, 1024, lambda: LS.branchlet(512, 41, 'birch', .075, .36, 11, fill=.95, droop=.25, ss=3)),
}


# winter twigs: the same branchlets without their leaves, under the leaf half of the atlas. A bare tree's cards show these
# (SE/Foliage moves the uv: SE_TwigUV): cell 0 for every species, cell 1 for the birch
TWIG = 320
TWIGS = {
    'twig': (0, 704, lambda: LS.branchlet(TWIG, 11, 'oak', .1, .3, 13, ss=4, bare=1.15, twig_col=(.50, .44, .38))),
    'twigbirch': (320, 704, lambda: LS.branchlet(TWIG, 41, 'birch', .1, .3, 14, ss=4, bare=1.0, droop=.25, twig_col=(.47, .39, .36))),
}


def hull(points):
    pts = sorted(set(map(tuple, points)))
    def half(ps):
        h = []
        for p in ps:
            while len(h) > 1 and (h[-1][0] - h[-2][0]) * (p[1] - h[-2][1]) - (h[-1][1] - h[-2][1]) * (p[0] - h[-2][0]) <= 0: h.pop()
            h.append(p)
        return h
    a, b = half(pts), half(pts[::-1]); return a[:-1] + b[:-1]


def cut_polygon(alpha, sides):
    """The smallest polygon of `sides` corners round the leaves of a cell (0..1 coordinates): hull edges are dropped one by one,
    each time the one whose removal (extending its neighbours to their meeting point) adds the least area."""
    n = alpha.shape[0]
    ys, xs = np.nonzero(alpha > .30)
    P = [(x / n, y / n) for x, y in hull(np.stack([xs, ys], 1))]
    def meet(a, b, c, d):
        r = (b[0] - a[0], b[1] - a[1]); s = (d[0] - c[0], d[1] - c[1]); den = r[0] * s[1] - r[1] * s[0]
        if abs(den) < 1e-9: return None
        t = ((c[0] - a[0]) * s[1] - (c[1] - a[1]) * s[0]) / den
        return (a[0] + r[0] * t, a[1] + r[1] * t) if t > 0 else None
    while len(P) > sides:
        best = None
        for k in range(len(P)):
            a, b, c, d = P[k - 1], P[k], P[(k + 1) % len(P)], P[(k + 2) % len(P)]
            q = meet(a, b, d, c)
            if q is None: continue
            area = abs((b[0] - q[0]) * (c[1] - q[1]) - (c[0] - q[0]) * (b[1] - q[1])) / 2
            if best is None or area < best[0]: best = (area, k, q)
        if best is None: break
        _, k, q = best; j = (k + 1) % len(P)
        P[k] = q; P.pop(j)
    return [(min(1.02, max(-.02, x)), min(1.02, max(-.02, y))) for x, y in P]


CELL = {}
# the leaves' own colour (linear): measured against photographs (a lime and a wood edge in June), green over red is 1.2-1.3 in
# sRGB, not the 1.5 the species tints alone give; the mean stays SE_SPRAY_MEAN (Foliage.shader)
GRADE = np.array((1.24, .94, .80)); MEAN = .196
def load_sprays():
    atlas = LS.png_read(os.path.join(TEX, 'FoliageAtlas2.png'))
    nmap = np.zeros((1024, 1024, 4), np.float32); nmap[...] = (.5, .5, .5, 1)
    for name, (cx, cy, paint) in SPRAYS.items():
        cache = os.path.join(CACHE, 'spray_%s.npz' % name) if CACHE else None
        if cache and os.path.exists(cache): z = np.load(cache); c, a, n, l = z['c'], z['a'], z['n'], z['l']
        else:
            c, a, n, l = paint()
            if cache: os.makedirs(CACHE, exist_ok=True); np.savez(cache, c=c, a=a, n=n, l=l)
        s = a.shape[0]
        a = a.copy(); a[:3] = a[-3:] = 0; a[:, :3] = a[:, -3:] = 0      # nothing leaks into the next cell
        lc = np.where(c <= .04045, c / 12.92, ((np.maximum(c, 0) + .055) / 1.055) ** 2.4) * GRADE
        lc *= MEAN / float((lc[a > .35] @ np.array([.3, .59, .11])).mean())
        c = np.where(lc <= .0031308, lc * 12.92, 1.055 * np.maximum(lc, 1e-9) ** (1 / 2.4) - .055)
        atlas[cy:cy + s, cx:cx + s, :3] = c; atlas[cy:cy + s, cx:cx + s, 3] = a
        y = cy - 1024
        nmap[y:y + s, cx:cx + s, :2] = np.clip(n[..., :2] * .5 + .5, 0, 1); nmap[y:y + s, cx:cx + s, 2] = l
        CELL[name] = dict(x=cx / AW, y=cy / AW, s=s / AW, hi=cut_polygon(a, 7), lo=cut_polygon(a, 5), cover=float((a > .35).mean()))
        q = CELL[name]['hi']; area = abs(sum(q[k - 1][0] * q[k][1] - q[k][0] * q[k - 1][1] for k in range(len(q)))) / 2
        print('[se] cell %-6s cover %.2f, cut area %.2f (leaves fill %.0f%% of the cut card)' % (name, CELL[name]['cover'], area, 100 * CELL[name]['cover'] / area))
    for name, (cx, cy, paint) in TWIGS.items():
        cache = os.path.join(CACHE, 'spray_%s.npz' % name) if CACHE else None
        if cache and os.path.exists(cache): z = np.load(cache); c, a = z['c'], z['a']
        else:
            c, a, n, l = paint()
            if cache: np.savez(cache, c=c, a=a, n=n, l=l)
        a = a.copy(); a[:4] = a[-4:] = 0; a[:, :4] = a[:, -4:] = 0
        lc = np.where(c <= .04045, c / 12.92, ((np.maximum(c, 0) + .055) / 1.055) ** 2.4)
        lc *= MEAN / float((lc[a > .35] @ np.array([.3, .59, .11])).mean())
        atlas[cy:cy + TWIG, cx:cx + TWIG, :3] = np.where(lc <= .0031308, lc * 12.92, 1.055 * np.maximum(lc, 1e-9) ** (1 / 2.4) - .055); atlas[cy:cy + TWIG, cx:cx + TWIG, 3] = a
        print('[se] twig %-9s cover %.3f' % (name, float((a > .35).mean())))
    lin = lambda c: np.where(c <= .04045, c / 12.92, ((np.maximum(c, 0) + .055) / 1.055) ** 2.4)
    top = atlas[1024:2048, 0:1024]; m = top[..., 3] > .35
    print('[se] LEAF_MEAN4 %.3f (RenderResources.FoliageLeafMean4: the mean linear leaf colour of the new sprays)' % float((lin(top[..., :3][m]) @ np.array([.3, .59, .11])).mean()))
    os.makedirs(TEX, exist_ok=True)
    LS.png_write(os.path.join(OUT if opt('--texout') is None else opt('--texout'), 'FoliageAtlas3.png'), atlas)
    LS.png_write(os.path.join(OUT if opt('--texout') is None else opt('--texout'), 'FoliageLeafN.png'), nmap[..., :3])


# ------------------------------------------------------------------ occlusion
_FIB = []
for _k in range(48):
    _y = 1 - (_k + .5) / 48 * 2; _r = math.sqrt(max(0., 1 - _y * _y)); _a = _k * 2.39996323
    _FIB.append((math.cos(_a) * _r, _y, math.sin(_a) * _r))
_FIB = np.array(_FIB)


def sky(points, blobs, opacity):
    """Sky seen from each point through soft spheres [(centre, radius)], weighted toward the zenith (0..1)."""
    out = []
    C = np.array([c for c, _ in blobs])[None, None]; R = np.array([r for _, r in blobs])[None, None]
    w = np.clip(.35 + .65 * _FIB[:, 1], .08, None)
    for s in range(0, len(points), 400):
        P = np.asarray(points[s:s + 400], np.float64)[:, None, None, :]
        D = _FIB[None, :, None, :]; oc = P - C
        b = (oc * D).sum(-1); disc = b * b - (oc * oc).sum(-1) + R * R
        q = np.sqrt(np.maximum(disc, 0)); t0 = np.maximum(-b - q, 0); t1 = -b + q
        chord = np.where((disc > 0) & (t1 > 0), np.maximum(t1 - t0, 0), 0)
        tr = np.prod(1 - opacity * np.clip(chord / (2 * R), 0, 1), axis=2)
        out.append((tr * w).sum(1) / w.sum())
    return np.concatenate(out)


# ------------------------------------------------------------------ skeleton (space colonization, as build_foliage2.colonize)
class Limb:
    def __init__(self, pts, radii, depth): self.pts, self.radii, self.depth = pts, radii, depth


def skeleton(r, sp):
    """Runions et al. 2007: branches grow toward points scattered in the crown's envelope; radii by the pipe model."""
    th, tr = sp['trunk_h'], sp['trunk_r']; ec, er, ymin = sp['env_c'], sp['env_r'], sp['env_ymin']
    la = r.uniform(0, math.tau); lean = (math.cos(la) * sp['lean'], 0, math.sin(la) * sp['lean'])
    bumps = [(r.uniform(0, math.tau), r.uniform(0, math.tau), r.randint(2, 4)) for _ in range(3)]
    A = []
    if sp.get('_puffs'):                     # the crown's masses (crown_puffs): the limbs grow into each of them
        P = sp['_puffs']; w = [q[1] ** 2 for q in P]
        while len(A) < sp['attractors']:
            c, rad = r.choices(P, w)[0]; d = norm((r.gauss(0, 1), r.gauss(0, 1), r.gauss(0, 1))); s = r.random() ** .4 * .82
            p = tuple(c[j] + d[j] * s * rad * (1, sp['squash'], 1)[j] for j in range(3))
            if p[1] > ymin: A.append(p)
    while len(A) < sp['attractors']:
        d = (r.uniform(-1, 1), r.uniform(-1, 1), r.uniform(-1, 1)); l = math.sqrt(dot(d, d))
        if not 1e-3 < l <= 1: continue
        d = mul(d, 1 / l); az, el = math.atan2(d[2], d[0]), math.asin(max(-1, min(1, d[1])))
        lump = 1 + sum(sp.get('lump', .11) * math.sin(f * az + p1) * math.cos(f * el + p2) for p1, p2, f in bumps)
        s = r.random() ** sp['shell'] * lump
        p = tuple(ec[j] + d[j] * s * er[j] + lean[j] * 1.6 for j in range(3))
        if p[1] > ymin: A.append(p)
    D, di, dk = sp['step'], sp['influence'], sp['kill']
    nodes, parent = [(0, -.012, 0)], [-1]
    nt = max(3, int(th / D)); wx, wz = r.uniform(0, 6), r.uniform(0, 6)
    for k in range(1, nt + 1):
        t = k / nt
        nodes.append((lean[0] * t ** 1.4 + math.sin(t * 4 + wx) * .006 * t, th * t, lean[2] * t ** 1.4 + math.sin(t * 4 + wz) * .006 * t)); parent.append(k - 1)
    last = len(nodes) - 1
    active = [i >= int(nt * sp['grow_from']) for i in range(len(nodes))]
    a0 = r.uniform(0, math.tau)
    for j in range(sp['seed_limbs']):        # the main limbs leave the trunk one above the other, low ones first
        a = a0 + j * 2.39996 + r.uniform(-.3, .3); el = r.uniform(*sp['seed_el'])
        d = (math.cos(a) * math.cos(el), math.sin(el), math.sin(a) * math.cos(el))
        prev = max(1, last - int(round((sp['seed_limbs'] - 1 - j) * sp.get('seed_drop', .5))))
        for k in range(max(1, int(sp['seed_len'] * r.uniform(.75, 1.2) / D))):
            q = add(nodes[prev], d, D); d = norm(add(d, (r.uniform(-.14, .14), .05, r.uniform(-.14, .14))))
            nodes.append(q); parent.append(prev); active.append(True); prev = len(nodes) - 1
    Aa = np.array(A); trop = np.array((0, sp['trop'], 0)); kid_of = {}
    for it in range(260):
        if not len(Aa): break
        P = np.array(nodes); ai = np.nonzero(np.array(active))[0]
        dd = np.linalg.norm(Aa[:, None] - P[ai][None], axis=2); near = dd.argmin(1); dmin = dd.min(1)
        infl = np.nonzero(dmin < di)[0]
        if not len(infl): break
        grow, added = {}, []
        for a in infl: grow.setdefault(int(ai[near[a]]), []).append(a)
        for n, al in grow.items():
            v = Aa[al] - P[n]; v = (v / np.linalg.norm(v, axis=1)[:, None]).sum(0); v = v / max(1e-6, np.linalg.norm(v)) + trop + np.array([r.uniform(-.10, .10) for _ in range(3)])
            q = P[n] + D * v / max(1e-6, np.linalg.norm(v))
            if any(math.dist(nodes[c], q) < D * .5 for c in kid_of.get(n, ())): continue
            kid_of.setdefault(n, []).append(len(nodes)); nodes.append(tuple(q)); parent.append(n); active.append(True); added.append(q)
        if not added: break
        Aa = Aa[np.linalg.norm(Aa[:, None] - np.array(added)[None], axis=2).min(1) > dk]
    N = len(nodes); kids = [[] for _ in range(N)]
    for i in range(1, N): kids[parent[i]].append(i)
    rad = [0.] * N
    for i in range(N - 1, -1, -1): rad[i] = 1. if not kids[i] else sum(rad[c] ** 2.2 for c in kids[i]) ** (1 / 2.2)
    k = tr / rad[0]; rad = [max(.0011, x * k) for x in rad]
    for i in range(last + 1): rad[i] = tr * (1.12 - .40 * (i / last) ** .8)
    rad = [min(x, tr * .62) if i > last else x for i, x in enumerate(rad)]
    chains = []

    def walk(start, depth, pts):
        n = start
        while True:
            ks = sorted(kids[n], key=lambda c: -rad[c])
            if not ks: break
            if depth == 0 and n >= last and len(ks) > 1:
                for c in ks: walk(c, 1, [n, c])
                break
            for c in ks[1:]: walk(c, depth + 1, [n, c])
            n = ks[0]; pts.append(n)
        chains.append((depth, pts))
    walk(1, 0, [0, 1])
    limbs = []
    for depth, idx in chains:
        step = 1 if depth == 0 else 2
        keep = idx[::step] + ([idx[-1]] if (len(idx) - 1) % step else [])
        if len(keep) < 2: keep = [idx[0], idx[-1]]
        pts = [nodes[i] for i in keep]
        for _ in range(2): pts = [pts[0]] + [tuple(.25 * a + .5 * b + .25 * c for a, b, c in zip(pts[j - 1], pts[j], pts[j + 1])) for j in range(1, len(pts) - 1)] + [pts[-1]]
        rr = [rad[i] for i in keep]
        if depth: rr = [x * (1 - .62 * (j / max(1, len(rr) - 1)) ** 1.5) for j, x in enumerate(rr)]
        limbs.append(Limb(pts, rr, depth))
    limbs.sort(key=lambda l: l.depth)
    return limbs


def resample(pts, radii, spacing):
    kp, kr, acc = [pts[0]], [radii[0]], 0.
    for k in range(1, len(pts) - 1):
        acc += math.dist(pts[k], pts[k - 1])
        if acc >= spacing: kp.append(pts[k]); kr.append(radii[k]); acc = 0.
    return kp + [pts[-1]], kr + [radii[-1]]


def boughs(points, k, r):
    """k-means over the twig tips: the crown's masses."""
    P = np.array(points); C = P[[r.randrange(len(P))]]
    while len(C) < k: C = np.vstack([C, P[np.linalg.norm(P[:, None] - C[None], axis=2).min(1).argmax()]])
    for _ in range(12):
        a = np.linalg.norm(P[:, None] - C[None], axis=2).argmin(1)
        C = np.array([P[a == j].mean(0) if (a == j).any() else C[j] for j in range(k)])
    R = np.array([max(.03, np.linalg.norm(P[a == j] - C[j], axis=1).max()) if (a == j).any() else .03 for j in range(k)])
    return a, C, R


def spray_card(m, cell, root, twig, face, size, flip, normal_of, colour_of, lo, arch=.20, droop=.22, base=.10):
    """One branchlet: the cut polygon of its cell, rooted at `root`, growing along `twig` and facing `face`; its middle arches up
    toward the light and its tip and sides hang (a fan, not a plane)."""
    c = CELL[cell]; P = c['lo' if lo else 'hi']
    fn = norm(sub(face, mul(twig, dot(face, twig)))); right = norm(cross(twig, fn))
    cu = sum(p[0] for p in P) / len(P); cv = sum(p[1] for p in P) / len(P)

    def at(u, v):
        x, y = (u - .5) * 2, (v - base) * 2
        h = arch * (1 - x * x) - droop * max(0., v - .35) ** 2 * 2.0
        return add(add(add(root, right, x * size * (-1 if flip else 1)), twig, y * size), fn, h * size)
    ids = []
    for u, v in ([] if lo else [(cu, cv)]) + P:
        p = at(u, v); n = norm(cross(sub(at(u + .02, v), at(u - .02, v)), sub(at(u, v + .02), at(u, v - .02))))
        if dot(n, fn) < 0: n = mul(n, -1)
        nn = normal_of(p, n)
        ids.append(m.vert(p, nn, colour_of(p, len(ids)), FOLIAGE, (c['x'] + min(.998, max(.002, u)) * c['s'], c['y'] + min(.998, max(.002, v)) * c['s'])))
    if lo:
        for k in range(1, len(P) - 1): m.i += [ids[0], ids[k], ids[k + 1]]
    else:
        for k in range(len(P)): m.i += [ids[0], ids[1 + k], ids[1 + (k + 1) % len(P)]]


def leaf_out(m, r, sp, tips, lo, ground=False):
    """Hang the sprays on the twig tips [(point, direction, weight)], gathered into boughs; occlusion into the vertex alpha."""
    pts = [t[0] for t in tips]
    own, C, R = boughs(pts, sp['boughs'], random.Random(5))
    pull = sp['gather']
    pts = [tuple(p[j] + (C[own[k]][j] - p[j]) * pull for j in range(3)) for k, p in enumerate(pts)]
    mn = np.min(pts, 0) - sp['size'][1] * .6; mx = np.max(pts, 0) + sp['size'][1] * .6
    if ground: mn[1] = 0
    ce = (mn + mx) / 2; re = np.maximum(.02, (mx - mn) / 2)
    if ground: ce[1] = mx[1] * .30; re[1] = mx[1] * .70

    def env(p): return norm(tuple((p[j] - ce[j]) / (re[j] * re[j]) + (.0 if j != 1 else .18 / re[1]) for j in range(3)))
    order = list(range(len(pts))); r.shuffle(order)
    n = int(sp['cards'] * (sp['lo_cards'] if lo else 1.))
    cards = []
    for q in range(n):
        k = order[q % len(order)]; p, d = pts[k], tips[k][1]; again = q // len(order)
        e = env(p); b = C[own[k]]; out = norm(add(sub(p, tuple(b)), e, .35 * float(R[own[k]])))
        j = lambda s: (r.gauss(0, s), r.gauss(0, s), r.gauss(0, s))
        face = norm(add(add(add(mul(e, .55), out, .45), (0, sp['up'], 0)), j(sp['scatter'])))
        twig = norm(add(add(add(mul(d, .8), out, .55), (0, -sp.get('hang', .1), 0)), j(.45 + .25 * again)))
        if abs(dot(twig, face)) > .93: twig = norm(add(twig, j(.9)))
        size = r.uniform(*sp['size']) * (sp['lo_size'] if lo else 1.) * .5
        root = add(add(p, j(.012 + .018 * again)), twig, -size * sp.get('sink', .55))
        if ground and root[1] < .02: root = (root[0], .02, root[2])
        cards.append((root, twig, face, size, r.choice(sp['cells']), r.random() < .5, own[k], r.gauss(0, 1), r.gauss(0, 1)))
    if sp.get('core') and not lo:            # a dark leafy heart: no holes through a bush to the ground behind it
        for q in range(sp['core']):
            a = q * 2.39996; y = (q + .5) / sp['core']
            d = norm((math.cos(a), y * 1.1 - .1, math.sin(a)))
            c0 = tuple(ce[j] + d[j] * re[j] * .42 for j in range(3))
            tw = norm(add(cross(d, (0, 1, 0)), (0, .8, 0))); s = float(re[0]) * .42
            cards.append((add(c0, tw, -s * .8), tw, d, s, sp['cells'][0], q % 2 == 0, int(np.linalg.norm(C - np.array(c0), axis=1).argmin()), 0., -1.5))
    blobs = [(tuple(p), sp['size'][1] * sp['blob']) for p in pts]
    # the occlusion at every card corner, all at once (the corners are made twice: once to ask, once to write)
    probe = Mesh('probe')
    for root, twig, face, size, cell, flip, bo, h, v in cards: spray_card(probe, cell, root, twig, face, size, flip, lambda p, n: n, lambda p, i: (0, 0, 0, 0), lo, sp['arch'], sp['droop'])
    ao = sky([v[0] for v in probe.v], blobs, sp['opacity'])
    q0, q1 = np.percentile(ao, 3), np.percentile(ao, 96); ao = np.clip((ao - q0) / max(1e-4, q1 - q0), 0, 1)
    it = iter(ao)
    hue = [random.Random(77 + j).gauss(0, 1) for j in range(len(C))]
    for root, twig, face, size, cell, flip, bo, h, v in cards:
        b, br = tuple(C[bo]), float(R[bo])

        def normal_of(p, n):
            e = env(p); o = norm(add(sub(p, b), (0, br * .35, 0)))
            return norm(add(add(mul(e, sp['n_env']), o, sp['n_bough']), n, sp['n_card']))

        def colour_of(p, i):
            a = float(next(it))
            if ground: a *= .55 + .45 * min(1., p[1] / (float(mx[1]) * .35))
            w = h * .022 + hue[bo] * .026; val = .90 + .022 * v + .02 * hue[bo]
            return c8((val * (.955 + w), val, val * (.94 - w * 1.2)), .04 + .96 * a)
        spray_card(m, cell, root, twig, face, size, flip, normal_of, colour_of, lo, sp['arch'], sp['droop'])
    return blobs


def crown_puffs(sp, seed):
    """The crown's masses: a list of (centre, radius). Tiers of soft globes over a dome, uneven in size and height, one side
    fuller (the light side), a low limb or two breaking the lower edge."""
    r = random.Random(seed * 7 + 1); out = []; la = r.uniform(0, math.tau); full = r.uniform(0, math.tau)
    for n, ring, y, rad, jit in sp['tiers']:
        a0 = r.uniform(0, math.tau)
        for k in range(n):
            a = a0 + (k + r.uniform(-.22, .22)) / n * math.tau; g = 1 + sp['uneven'] * math.cos(a - full)
            rr = ring * g * r.uniform(.90, 1.08); q = rad * r.uniform(.84, 1.14) * (1 + (g - 1) * .5)
            out.append(((math.cos(a) * rr + math.cos(la) * sp['lean'] * 1.4, y + r.uniform(-jit, jit), math.sin(a) * rr + math.sin(la) * sp['lean'] * 1.4), q))
    return out


def fewest_cards(cards, want, puffs, sq, sp, lo, ground):
    """Which of the candidate branchlets to keep: one at a time, the one that closes most of what still shows through the crown
    from twelve directions round it (30 and 52 degrees up, the game's own views). The crown closes with the fewest cards, so
    small leaves cost no more layers than the large ones did, and no direction looks through a hole."""
    G = 40; views = [(math.radians(y), math.radians(p)) for p, o in ((30, 0), (52, 30)) for y in range(o, 360, 60)]
    C = np.array([c for c, _ in puffs]); R = np.array([q for _, q in puffs]); mid = C.mean(0); half = float((np.linalg.norm(C - mid, axis=1) + R).max()) * 1.12
    ax = (np.arange(G) + .5) / G * 2 - 1; gx, gy = np.meshgrid(ax * half, ax * half); gx, gy = gx.ravel(), gy.ravel()
    M = np.zeros((len(cards), len(views), G * G), np.float32); T = np.zeros((len(views), G * G), np.float32)
    P = []
    for root, twig, face, size, cell, flip, bo, h, v in cards:
        q = Mesh('q'); spray_card(q, cell, root, twig, face, size, flip, lambda p, n: n, lambda p, i: (0, 0, 0, 0), lo, sp['arch'], sp['droop'])
        P.append(np.array([a[0] for a in q.v[(0 if lo else 1):]]) - mid)
    for j, (y, p) in enumerate(views):
        vd = np.array([math.sin(y) * math.cos(p), math.sin(p), math.cos(y) * math.cos(p)]); ri = np.array([math.cos(y), 0, -math.sin(y)]); up = np.cross(vd, ri)
        for c, q in zip(C, R):
            c = c - mid; T[j] = np.maximum(T[j], ((gx - c @ ri) ** 2 + ((gy - c @ up) / (.5 + .5 * sq)) ** 2 < (q * .93) ** 2))
        if ground: T[j] *= (gy > -mid[1] * math.cos(p) - .35 * half * math.sin(p))
        for k, pts in enumerate(P):
            x, yv = pts @ ri, pts @ up; ins = np.ones(G * G, bool); area = .5 * np.sum(x * np.roll(yv, -1) - np.roll(x, -1) * yv); s = 1 if area > 0 else -1
            for a in range(len(x)):
                b = (a + 1) % len(x); ins &= ((x[b] - x[a]) * (gy - yv[a]) - (yv[b] - yv[a]) * (gx - x[a])) * s >= 0
            fn = np.cross(pts[1] - pts[0], pts[3] - pts[0]); fn = fn / max(1e-9, np.linalg.norm(fn)); f = abs(fn @ vd)
            front = cards[k][2] @ vd if isinstance(cards[k][2], np.ndarray) else float(np.dot(cards[k][2], vd))
            M[k, j] = ins * (.70 * min(1., max(0., (f - .08) / .30)) * (1. if front > 0 else .55))
    M = M.reshape(len(cards), -1); T = T.reshape(-1); left = np.ones(G * G * len(views), np.float32); keep = []; free = np.ones(len(cards), bool)
    for _ in range(min(want, len(cards))):
        gain = M @ (left * left * T) / (M.sum(1) ** .35 + 1.); gain[~free] = -1; k = int(gain.argmax())
        keep.append(k); free[k] = False; left *= 1 - M[k]
    print('[se]   closed %.1f%% of the crown with %d of %d cards' % (100 * (1 - float((left * T).sum() / T.sum())), len(keep), len(cards)))
    return [cards[k] for k in sorted(keep)]


def leaf_shell(m, r, sp, puffs, lo, ground=False):
    """The leaves: branchlets all over the open side of every mass, growing out of it and facing the light, hanging at the rim.
    A place that lies inside a neighbouring mass gets none (it would never be seen), so the count goes into the visible shell."""
    sq = sp['squash']; C = np.array([c for c, _ in puffs]); R = np.array([q for _, q in puffs])
    top = float((C[:, 1] + R * sq).max()); mid = C.mean(0); bottom = float((C[:, 1] - R * sq).min())
    ext = np.maximum(.05, np.abs(C - mid).max(0) + R.max() * .7)
    want = int(sp['cards'] * (sp['lo_cards'] if lo else 1.)); area = (R ** 2).sum()
    places = []
    for k, (c, q) in enumerate(puffs):
        n = max(3, int(round(want * sp['over'] * q * q / area))); a0 = r.uniform(0, math.tau)
        for i in range(n):
            y = 1 - (i + .5) / n * (1 + sp['under']); a = a0 + i * 2.39996323 + r.gauss(0, .22); rr = math.sqrt(max(0., 1 - y * y))
            d = norm((math.cos(a) * rr + r.gauss(0, .10), y + r.gauss(0, .10), math.sin(a) * rr + r.gauss(0, .10)))
            p = np.array([c[0] + d[0] * q, c[1] + d[1] * q * sq, c[2] + d[2] * q])
            inside = 9.
            for j in range(len(puffs)):
                if j != k:
                    e = p - C[j]; e[1] /= sq; inside = min(inside, float(np.linalg.norm(e) / R[j]))
            if ground and p[1] < .02: p[1] = .02 + r.random() * .04
            if k in sp.get('heart', ()):        # the masses in the middle: a few leaves deep inside, so no hole shows through the crown
                if d[1] < -.3: continue
                inside = 9.; p = p - np.array(d) * q * .25
            places.append((inside, k, d, p))
    places = [t for t in places if t[0] > .60]        # deep inside a neighbour: never seen
    r.shuffle(places)
    cards = []
    for inside, k, d, p in places:
        j = lambda s: (r.gauss(0, s), r.gauss(0, s), r.gauss(0, s))
        out = norm((p[0] - mid[0], (p[1] - mid[1]) * .5, p[2] - mid[2]))
        face = norm(add(add(add(mul(d, .62), out, .20), (0, sp['up'], 0)), j(sp['scatter'])))
        hor = norm((d[0] + out[0] * .5, .001, d[2] + out[2] * .5))
        side = cross(hor, (0, 1, 0))
        twig = norm(add(add(add(mul(hor, 1.), (0, .55 * max(0., d[1]) - sp['hang'], 0)), side, r.gauss(0, .55)), j(.16)))
        if d[1] > .80: a = r.uniform(0, math.tau); twig = norm((math.cos(a), sp.get('top', .22), math.sin(a)))      # the very top: every way (a bush: draped over it, never a loose flake)
        if abs(dot(twig, face)) > .9: twig = norm(add(twig, side, .9))
        size = r.uniform(*sp['size']) * (sp['lo_size'] if lo else 1.) * .5
        t2 = norm(sub(twig, mul(norm(face), dot(twig, norm(face)))))
        root = add(tuple(p - np.array(d) * size * sp['sink']), t2, -size * sp['back'])
        if ground: root = (root[0], max(.015, root[1]), root[2])
        cards.append((root, twig, face, size, r.choice(sp['cells']), r.random() < .5, k, r.gauss(0, 1), r.gauss(0, 1)))
    cards = fewest_cards(cards, want, puffs, sq, sp, lo, ground)
    # young shoots standing up out of the top (a hazel's or an elder's outline is never a smooth dome)
    stood = []
    for q in range(int(round(sp.get('shoots', 0) * (.6 if lo else 1.)))):
        best = None
        for _ in range(24):                  # spread over the masses, never a tuft: the place furthest from the shoots before it
            k = r.choices(range(len(puffs)), [max(.02, c[1] - bottom) ** .5 for c, _ in puffs])[0]; c, rad = puffs[k]
            a = r.uniform(0, math.tau); off = rad * r.uniform(.05, .70); at = (c[0] + math.cos(a) * off, c[2] + math.sin(a) * off)
            s = min([math.hypot(at[0] - u, at[1] - v) for u, v in stood], default=9.) + r.uniform(0, .05)
            if best is None or s > best[0]: best = (s, k, a, off, at)
        _, k, a, off, at = best; c, rad = puffs[k]; stood.append(at); lean = r.uniform(.15, .60)
        twig = norm((math.cos(a) * lean, 1., math.sin(a) * lean)); b = r.uniform(0, math.tau)
        size = r.uniform(*sp['size']) * r.uniform(.50, .85) * .5 * (1.2 if lo else 1.)
        p = (c[0] + math.cos(a) * off, c[1] + rad * sq * math.sqrt(max(0., 1 - (off / rad) ** 2)), c[2] + math.sin(a) * off)
        for turn in (0., math.pi / 2):       # a crossed pair, so a shoot has body from every side
            cards.append((add(p, twig, -size * .55), twig, norm((math.cos(b + turn), .30, math.sin(b + turn))), size, r.choice(sp['cells']), r.random() < .5, k, r.gauss(0, 1), r.gauss(.5, 1)))
    blobs = [(c, float(q) * sp['blob']) for c, q in puffs]
    probe = Mesh('probe')
    for root, twig, face, size, cell, flip, bo, h, v in cards: spray_card(probe, cell, root, twig, face, size, flip, lambda p, n: n, lambda p, i: (0, 0, 0, 0), lo, sp['arch'], sp['droop'])
    ao = sky([v[0] for v in probe.v], blobs, sp['opacity'])
    q0, q1 = np.percentile(ao, 2), np.percentile(ao, 92); ao = np.clip((ao - q0) / max(1e-4, q1 - q0), 0, 1)
    it = iter(ao); hue = [random.Random(77 + j).gauss(0, 1) for j in range(len(puffs))]
    for root, twig, face, size, cell, flip, bo, h, v in cards:
        b, br = tuple(C[bo]), float(R[bo])

        def normal_of(p, n):
            o = norm((p[0] - b[0], (p[1] - b[1]) / sq + br * .15, p[2] - b[2]))
            e = norm(((p[0] - mid[0]) / ext[0], (p[1] - mid[1]) / ext[1] + .25, (p[2] - mid[2]) / ext[2]))
            return norm(add(add(mul(e, sp['n_env']), o, sp['n_bough']), n, sp['n_card']))

        def colour_of(p, i):
            a = float(next(it))
            if ground: a *= .50 + .50 * min(1., max(0., p[1]) / (top * .35))
            w = h * .020 + hue[bo] * .022; val = .90 + .022 * v + .018 * hue[bo]
            return c8((val * (.955 + w) * sp.get('warm', 1.), val * sp.get('green', 1.), val * (.94 - w * 1.2)), .04 + .96 * a)
        spray_card(m, cell, root, twig, face, size, flip, normal_of, colour_of, lo, sp['arch'], sp['droop'])
    return blobs


def shade_bark(m, n0, n1, blobs):
    ao = sky([v[0] for v in m.v[n0:n1]], blobs, .5)
    for k in range(n0, n1):
        p, n, c, s, uv = m.v[k]; f = .74 + .26 * float(ao[k - n0])
        m.v[k] = (p, n, (int(c[0] * f), int(c[1] * f), int(c[2] * f), c[3]), s, uv)


def tree(name, sp, seed, lo=False):
    r = random.Random(seed); sp = dict(sp); sp['_puffs'] = crown_puffs(sp, seed); limbs = skeleton(r, sp); trunk = limbs[0]
    m = Mesh(name)
    for l in limbs:
        if l is not trunk and l.radii[0] < sp['trunk_r'] * sp['min_bark'] * (2.4 if lo else 1): continue
        if lo and l.depth > 1: continue
        sides = (5 if l is trunk else 3) if lo else (8 if l is trunk else 5 if l.depth == 1 else 3)
        pts, radii = resample(l.pts, l.radii, (.045, .06, .09, .13)[min(3, l.depth)] * (2. if lo else 1.))
        if l is trunk:         # the root flare: the foot of the trunk opens out into the ground
            radii = [x * (1 + sp['flare'] * math.exp(-max(0., p[1]) / (sp['trunk_r'] * .9))) for p, x in zip(pts, radii)]
            if not lo: pts = [pts[0], add(pts[0], sub(pts[1], pts[0]), .45)] + pts[1:]; radii = [radii[0], radii[0] * .55 + radii[1] * .30] + radii[1:]
        m.tube(pts, radii, sides, sp['bark'], sp.get('marks') if l is trunk or l.depth == 1 else None)
    nb = len(m.v)
    blobs = leaf_shell(m, random.Random(seed * 31 + 7), sp, sp['_puffs'], lo)
    shade_bark(m, 0, nb, blobs)
    if not lo: print('[se]   %s: %d limbs, %d masses, bark %d verts' % (name, len(limbs), len(sp['_puffs']), nb))
    return m


def bush(name, sp, seed, lo=False, far=False):
    """A shrub: many stems out of one root crown under a lumpy dome of leaves that reaches the ground all round.
    far: the same dome in a dozen broad cards (drawn past 26 units, a bush is ten pixels there), so it keeps its size and colour."""
    if far: sp = dict(sp, lo_cards=sp['far_cards'] / sp['cards'], lo_size=sp['far_size'], shoots=0); lo = True
    r = random.Random(seed); m = Mesh(name); puffs = crown_puffs(sp, seed)
    if not lo:
        for j, (c, q) in enumerate(puffs[:sp['stems']]):
            b = (r.uniform(-.05, .05), -.01, r.uniform(-.05, .05)); t = add(c, norm(c), q * .5)
            m.tube([b, (t[0] * .45, t[1] * .55, t[2] * .45), t], [.014, .010, .004], 3, sp['bark'])
    nb = len(m.v)
    blobs = leaf_shell(m, r, sp, puffs, lo, ground=True)
    if nb: shade_bark(m, 0, nb, blobs)
    # rooted a little into the ground (its ragged lower edge hung clear of a slope), the top where it was
    top = max(p[0][1] for p in m.v); k = (top + SINK) / top
    m.v = [((p[0], p[1] * k - SINK, p[2]),) + tuple(rest) for p, *rest in m.v]
    return m


SINK = .045
BARK = (.62, .56, .48)
# tiers: (masses, ring radius, height, mass radius, height jitter), the crown from the top down
OAK4 = dict(trunk_h=.17, trunk_r=.031, flare=.55, lean=.030, env_c=(0, .47, 0), env_r=(.40, .29, .38), env_ymin=.20, attractors=420, step=.030,
            influence=.21, kill=.052, trop=.0, seed_limbs=6, seed_el=(.12, .55), seed_len=.22, seed_drop=.6, shell=.42, grow_from=.65, min_bark=.38,
            tiers=[(1, .02, .635, .200, .01), (1, .0, .46, .20, .0), (5, .175, .560, .158, .025), (7, .268, .410, .145, .035), (5, .228, .290, .112, .02)], uneven=.10, squash=.82,
            bark=BARK, cards=196, over=3.9, under=.45, size=(.135, .180), cells=['oak'], up=.55, scatter=.24, hang=.30, sink=.30, back=1.05, arch=.20, droop=.30,
            blob=.92, opacity=.80, n_env=.35, n_bough=.62, n_card=.22, lo_cards=.30, lo_size=1.55, heart=(1,))
# an ash or a lime: a tall oval crown on a clear trunk
BROAD4 = dict(OAK4, trunk_h=.34, trunk_r=.029, flare=.50, lean=.022, env_c=(0, .71, 0), env_r=(.29, .33, .28), env_ymin=.42, attractors=380, trop=.04, seed_limbs=4, seed_el=(.60, 1.0), seed_len=.16,
              tiers=[(1, .02, .945, .118, .015), (1, .0, .70, .15, .0), (4, .105, .845, .112, .035), (6, .172, .690, .112, .055), (4, .135, .530, .092, .035)], uneven=.17, squash=.92,
              cards=150, size=(.112, .150), cells=['broad'], hang=.24)
# a Lombardy poplar: a narrow column of upright branchlets almost down to the ground
POPLAR4 = dict(OAK4, trunk_h=.20, trunk_r=.026, flare=.45, lean=.010, env_c=(0, .66, 0), env_r=(.12, .45, .12), env_ymin=.24, attractors=320, step=.026, influence=.15, kill=.036, trop=.12, seed_limbs=5, seed_el=(.9, 1.3), seed_len=.10,
               tiers=[(1, .0, 1.020, .048, .01), (1, .0, .78, .066, .0), (1, .0, .56, .070, .0), (2, .024, .920, .058, .02), (3, .042, .790, .062, .035), (3, .052, .640, .066, .035), (3, .052, .485, .066, .035), (3, .036, .325, .058, .025)], uneven=.16, squash=1.35,
               heart=(1, 2), cards=122, size=(.082, .112), cells=['broad'], hang=-.75, up=.35, scatter=.26, droop=.12, lo_cards=.32)
# a silver birch: a light, open crown of small leaves hanging from fine twigs, on a pale trunk
def birch_marks(k): return .55 if k in (1, 3) else 1.0
BIRCH4 = dict(OAK4, trunk_h=.44, trunk_r=.019, flare=.35, lean=.030, env_c=(0, .64, 0), env_r=(.20, .30, .20), env_ymin=.40, attractors=320, step=.026, influence=.17, kill=.040, trop=-.02, seed_limbs=5, seed_el=(.45, .95), seed_len=.08, seed_drop=1.6,
              tiers=[(1, .02, .860, .062, .01), (1, .0, .66, .080, .0), (3, .062, .775, .070, .035), (5, .112, .640, .068, .055), (4, .104, .480, .058, .045)], uneven=.24, squash=1.12,
              bark=(.90, .88, .84), marks=birch_marks, cards=96, size=(.088, .122), cells=['birch'], hang=.62, up=.45, scatter=.30, droop=.42, green=1.0, warm=1.03)
BUSH4 = dict(stems=6, lean=0., bark=(.54, .47, .39), tiers=[(1, .03, .42, .21, .03), (1, .0, .24, .24, .0), (4, .235, .345, .180, .06), (7, .345, .165, .160, .045)], uneven=.16, squash=.92, heart=(1,), cards=108, shoots=8, top=-.30, warm=1.05, green=.96, over=3.2, under=.45,
             size=(.20, .28), cells=['hazel'], up=.42, scatter=.40, hang=.22, sink=.35, back=1.05, arch=.22, droop=.30,
             blob=.92, opacity=.75, n_env=.35, n_bough=.62, n_card=.22, lo_cards=.36, lo_size=1.50, far_cards=13, far_size=2.05)
# dry-country scrub (sage, juniper, saltbush): a low, open cushion of small leaves with the stems showing
DRY4 = dict(BUSH4, stems=7, tiers=[(1, .03, .185, .125, .02), (1, .0, .10, .14, .0), (4, .20, .165, .115, .04), (6, .335, .090, .100, .03)], uneven=.24, squash=.88, cards=84, shoots=7, over=3.0, under=.35, up=.38, scatter=.46,
            size=(.145, .205), cells=['birch'], warm=1.04, green=.98, far_cards=11, far_size=2.0)

if __name__ == '__main__':
    os.makedirs(OUT, exist_ok=True)
    load_sprays()
    if 'oak' in ONLY:
        tree('TreeOak', OAK4, 11).write(); tree('TreeOakLo', OAK4, 11, lo=True).write()
    if 'bush' in ONLY:
        bush('Shrub', BUSH4, 3).write(); bush('ShrubLo', BUSH4, 3, lo=True).write(); bush('Shrub_lod2', BUSH4, 3, far=True).write()
    if 'dry' in ONLY:
        bush('ShrubDry', DRY4, 5).write(); bush('ShrubDryLo', DRY4, 5, lo=True).write(); bush('ShrubDry_lod2', DRY4, 5, far=True).write()
    if 'broad' in ONLY:
        tree('TreeBroadleaf', BROAD4, 5).write(); tree('TreeBroadleafLo', BROAD4, 5, lo=True).write()
    if 'poplar' in ONLY:
        tree('TreePoplar', POPLAR4, 7).write(); tree('TreePoplarLo', POPLAR4, 7, lo=True).write()
    if 'birch' in ONLY:
        tree('TreeBirch', BIRCH4, 29).write(); tree('TreeBirchLo', BIRCH4, 29, lo=True).write()
