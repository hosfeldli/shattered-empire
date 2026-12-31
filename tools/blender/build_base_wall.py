# Shattered Empires — the base's perimeter wall (server buildings city_wall and city_gate), in modules.
#   headless:  "<blender.exe>" -b --factory-startup -t 1 --python-exit-code 1 --python tools/blender/build_base_wall.py -- <out dir> [names,comma | all] [quick]
#              quick: only the full models, no _lo and _lod2
# 2026-12-30 (user: "all the other buildings in the base need to be this quality level as well and the wall as well").
# The wall follows an arc of any radius (cityWalls.js), so it is made of modules the client sets along it
# (CityRenderer.Walls2.cs): a bay S long with the pier of its left end built on, posts and towers where two pieces meet,
# gate houses either side of a mouth, the sliding leaf's sections, forms for the work, broken ends and rubble.
# Parts, palette and rules are the base kit's (build_base_kit.py, docs/art/BASE_KIT.md); the T-wall panels, gate posts and
# guard towers are those of the Tier III headquarters.
#
# Frame: x along the wall (the client turns +x toward LOWER bearings), +y the field side, z up, z = 0 the ground; every
# foot goes on to z = -.05 for sloping ground. The server blocks .08 either side of the line: nothing solid passes it.
#
#   Wall_<level>a b c   bays, three kinds            Wall_<level>t td ts   post / tower at a joint, broken, stump
#   Wall_<level>d e s   chipped, breached, down      Wall_<level>gl gr     gate houses (gr: the mouth lies on +x), gld grd broken
#   Wall_<level>x y     broken end, the gap on +x / -x   Wall_<level>leaf (leafe: its edge)  a section of the sliding leaf
#   Wall_sill  Wall_form  Wall_cage  Wall_r1 r2 r3   threshold, a bay in its forms, a bay's bars, rubble of a breach
#
# Damage comes from the same recipes: a module built with a break line (z over x) is cut there, its breaks show rough core.
import sys, os, math, random, struct
HERE = os.path.dirname(os.path.abspath(__file__))
_WARGS = sys.argv[sys.argv.index('--') + 1:]
SE_OUT, SE_NOBUILD, SE_FAC = _WARGS[0], True, set()
_T = os.path.join(HERE, 'build_buildings.py')
exec(compile(open(_T, encoding='utf8').read(), _T, 'exec'))          # the helpers, the base kit and its palette
from se_buildkit import KAsset, rbox as _rbox
from mathutils import Vector, Matrix, Euler
import se_meshkit as K

PAL.update({
    'wall_core': ((.68, .65, .59), ROCK), 'wall_core2': ((.54, .51, .46), ROCK),         # the rough inside of broken concrete
    'wall_bar': ((.42, .27, .18), PLAIN),                                                 # rusted bars
    'wall_b': ((.81, .785, .72), CONCRETE), 'wall_ply': ((.66, .52, .34), PLAIN), 'wall_ply2': ((.56, .43, .28), PLAIN),
    'wall_fresh': ((.68, .675, .65), CONCRETE), 'wall_sheet': ((.50, .55, .51), SHEET), 'wall_steel': ((.40, .42, .41), PLAIN), 'wall_dirt': ((.45, .39, .30), SOIL), 'wall_joint': ((.33, .32, .29), CONCRETE),
})
finalize_palette()

S = .23                 # a bay
H = S / 2
TOP = {1: .114, 2: .170, 3: .247}      # the coping's top

# ------------------------------------------------------------------ the asset: kit calls, levels and the break line
class _Parts:
    """kit parts are recorded as (kind, args, kw, role) by the building recorder; here they are built at once."""
    def __init__(self, a): self.a = a
    def append(self, p): getattr(self.a, p[0])(*p[1], role=p[3], **p[2])

def _h(*k): return random.Random(hash(tuple(int(round(v * 1000)) for v in k)) & 0xffffff).random()

class WA(KAsset):
    """lv: level of detail 0, 1, 2. brk: the break line [(x, z), ...] or None; tilt: how much it rises per y."""
    def __init__(self, name, lv=0, brk=None, tilt=0., seed=1):
        super().__init__(name)
        self.lv, self.brk, self.tilt, self.seed = lv, brk, tilt, seed
        self.parts = _Parts(self)
        self.soot, self.dust = [], 0.

    # ---- the break
    def f(self, x, y=0.):
        b = self.brk
        if b is None: return 9.
        if x <= b[0][0]: z = b[0][1]
        elif x >= b[-1][0]: z = b[-1][1]
        else:
            for (x0, z0), (x1, z1) in zip(b, b[1:]):
                if x0 <= x <= x1: z = z0 + (z1 - z0) * (x - x0) / max(1e-6, x1 - x0); break
        return z + self.tilt * y
    def low(self, x0, x1, y=0.):
        xs = [x0, x1] + [p[0] for p in (self.brk or []) if x0 < p[0] < x1]
        return min(self.f(x, y) for x in xs)

    def slab(self, x0, x1, y0, y1, z0, z1, key, bevel=0., role=None):
        """A box by its faces; where the break line runs through it, a ragged piece with a rough top."""
        if x0 > x1: x0, x1 = x1, x0
        if self._skip(role): return self
        ym = (y0 + y1) / 2
        if self.brk is None or self.low(x0, x1, ym) >= z1:
            return KAsset.box(self, ((x0 + x1) / 2, ym, (z0 + z1) / 2), (x1 - x0, y1 - y0, z1 - z0), key, bevel=0 if self.lv else bevel)
        cuts = sorted({x0, x1} | {p[0] for p in self.brk if x0 + .002 < p[0] < x1 - .002})
        step = .030 if self.lv == 0 else 9.
        xs = [cuts[0]]
        for c in cuts[1:]:
            n = max(1, int((c - xs[-1]) / step)); s = xs[-1]
            for k in range(1, n): xs.append(s + (c - s) * (k + (_h(s, c, k, ym) - .5) * .5) / n)
            xs.append(c)
        tops = [min(z1, self.f(x, ym) + (_h(x, ym, z0, self.seed) - .5) * .016) for x in xs]
        run = []
        def flush():
            if len(run) < 2: run.clear(); return
            pts = [(run[0][0], z0)] + [(run[-1][0], z0)] + [(x, z) for x, z in reversed(run)]
            before = set(self.bm.faces)
            KAsset.prism(self, pts, 'y', y0, y1, key, bevel=0)
            for g in self.bm.faces:
                if g in before: continue
                c = g.calc_center_median()
                if (g.normal.z > .25 and c.z < z1 - .0015) or (abs(g.normal.x) > .6 and x0 + .002 < c.x < x1 - .002): self.set_key(g, 'wall_core')
            run.clear()
        for x, t in zip(xs, tops):
            if t > z0 + .003: run.append((x, t))
            else: flush()
        flush()
        return self

    def prof(self, pts, x0, x1, key, bevel=0., role=None):
        """A profile (y, z) drawn out from x0 to x1; cut level where the wall is broken."""
        if self._skip(role): return self
        if x0 > x1: x0, x1 = x1, x0
        zt = self.low(x0, x1) if self.brk else 9.
        hi, lo = max(p[1] for p in pts), min(p[1] for p in pts)
        if zt < hi:
            if zt <= max(lo, 0.) + .006: return self
            out = []
            for i, p in enumerate(pts):
                q = pts[(i + 1) % len(pts)]
                if p[1] <= zt: out.append(p)
                if (p[1] <= zt) != (q[1] <= zt):
                    t = (zt - p[1]) / (q[1] - p[1]); out.append((p[0] + (q[0] - p[0]) * t, zt + (_h(x0, i, zt) - .5) * .01))
            pts, bevel = out, 0
        before = set(self.bm.faces)
        KAsset.prism(self, pts, 'x', x0, x1, key, bevel=0 if self.lv else bevel)
        if zt < hi:
            for g in self.bm.faces:
                if g not in before and g.normal.z > .5 and g.calc_center_median().z > zt - .012: self.set_key(g, 'wall_core')
        return self

    # ---- the kit's vocabulary
    def _skip(self, role): return self.lv > 0 and role in ('detail', 'seam')
    def box(self, c, s, key='paint', bevel=0., role=None, taper=None):
        return self.slab(c[0] - s[0] / 2, c[0] + s[0] / 2, c[1] - s[1] / 2, c[1] + s[1] / 2, c[2] - s[2] / 2, c[2] + s[2] / 2, key, bevel, role)
    def prism(self, pts, axis, a, b, key='paint', bevel=0., inset=None, role=None):
        if self._skip(role): return self
        if self.lv: bevel = 0
        if self.brk is not None and axis == 'z':
            cx, cy = sum(p[0] for p in pts) / len(pts), sum(p[1] for p in pts) / len(pts)
            t = self.f(cx, cy)
            if t < b:
                if t <= a + .004: return self
                if inset: k = 1 - (1 - inset[0]) * (t - a) / (b - a); inset = (k, k)
                before = set(self.bm.faces)
                KAsset.prism(self, pts, axis, a, t, key, bevel=0, inset=inset)
                for g in list(self.bm.faces):
                    if g in before or g.normal.z < .7: continue
                    self.set_key(g, 'wall_core')
                    for v in g.verts: v.co.z = min(b, max(a + .002, self.f(v.co.x, v.co.y) + (_h(v.co.x, v.co.y) - .5) * .02))
                return self
        return KAsset.prism(self, pts, axis, a, b, key, bevel=bevel, inset=inset)
    def _segs(self, n): return n if self.lv == 0 else max(3 if n < 6 else 4, int(n * (.6 if self.lv == 1 else .5)))
    def cyl(self, c, axis, r1, r2, length, key='steel', segs=16, bevel=0., caps=True, role=None):
        if self._skip(role): return self
        if max(r1, r2) < (0, .0030, .0075)[self.lv]: return self
        if self.brk is not None and c[2] > self.f(c[0], c[1]) - .004: return self
        return KAsset.cyl(self, c, axis, r1, r2, length, key, segs=self._segs(segs), bevel=0, caps=caps)
    def beam(self, p0, p1, r, key='steel', segs=6, role=None):
        if self.brk is not None and max(p0[2] - self.f(p0[0], p0[1]), p1[2] - self.f(p1[0], p1[1])) > .012: return self
        d = Vector(p1) - Vector(p0)
        return self.cyl(p0, d, r, r, d.length, key, segs, role=role)
    def obox(self, cx, cy, z0, z1, w, d, ang, key, bevel=0., role=None):
        s, c = math.sin(ang), math.cos(ang)
        if abs(s) < 1e-4: return self.slab(cx - w / 2, cx + w / 2, cy - d / 2, cy + d / 2, z0, z1, key, bevel, role)
        if abs(c) < 1e-4: return self.slab(cx - d / 2, cx + d / 2, cy - w / 2, cy + w / 2, z0, z1, key, bevel, role)
        pts = [(cx + u * c + v * s, cy - u * s + v * c) for (u, v) in ((-w / 2, -d / 2), (w / 2, -d / 2), (w / 2, d / 2), (-w / 2, d / 2))]
        return self.prism(pts, 'z', z0, z1, key, bevel=bevel, role=role)

    # ---- debris (built whole: the break line does not cut it)
    def shard(self, c, w, h, t, rot, key='hq_wall', seed=0):
        """A broken piece of slab: an uneven five-sided plate w x h, t thick, its broken edges rough."""
        rnd = random.Random(seed * 131 + 7)
        n = 5 if self.lv == 0 else 4
        pts = []
        for k in range(n):
            q = (k + .5 + (rnd.random() - .5) * .5) / n * math.tau
            r = .5 * (.8 + .35 * rnd.random())
            pts.append((max(-.5, min(.5, math.cos(q) * r * 1.3)) * w, max(-.5, min(.5, math.sin(q) * r * 1.3)) * h))
        m = Matrix.Translation(Vector(c)) @ Euler(rot, 'XYZ').to_matrix().to_4x4()
        before = set(self.bm.faces)
        KAsset.prism(self, pts, 'y', -t / 2, t / 2, key, bevel=0)
        fs = [g for g in self.bm.faces if g not in before]
        for g in fs:
            if abs(g.normal.y) < .5: self.set_key(g, 'wall_core')
        for v in {v for g in fs for v in g.verts}: v.co = m @ v.co
        return self
    def lump(self, x, y, s, key='wall_core', seed=0, z=0.):
        """A lump of concrete: a skewed box half sunk in the ground."""
        rnd = random.Random(seed * 17 + 3)
        e = (rnd.random() * 1.2 - .6, rnd.random() * 1.2 - .6, rnd.random() * 3.1)
        _rbox(self, (x, y, z + s * .22), (s * (1 + .5 * rnd.random()), s * (.7 + .3 * rnd.random()), s * (.55 + .3 * rnd.random())), e, key)
    def mound(self, x, y, rx, ry, h, key='wall_core2', seed=0, n=9):
        """A low uneven heap of grit."""
        rnd = random.Random(seed * 77 + 5)
        if self.lv: n = 6 if self.lv == 1 else 5
        rings = []
        for (f, z) in ((1., -.012), (.62, .55), (.0, 1.)):
            if f == 0: rings.append([self.bm.verts.new((x + (rnd.random() - .5) * rx * .3, y + (rnd.random() - .5) * ry * .3, h))]); continue
            ph = rnd.random()
            rings.append([self.bm.verts.new((x + math.cos((k + ph) / n * math.tau) * rx * f * (.75 + .45 * rnd.random()),
                                             y + math.sin((k + ph) / n * math.tau) * ry * f * (.75 + .45 * rnd.random()),
                                             z if z < 0 else h * z * (.7 + .5 * rnd.random()))) for k in range(n)])
        fs = []
        for k in range(n):
            j = (k + 1) % n
            fs.append(self.bm.faces.new((rings[0][k], rings[0][j], rings[1][j], rings[1][k])))
            fs.append(self.bm.faces.new((rings[1][k], rings[1][j], rings[2][0])))
        bmesh.ops.recalc_face_normals(self.bm, faces=fs)
        if sum(g.normal.z for g in fs) < 0:
            for g in fs: g.normal_flip()
        self._tag(fs, key)
    def bar(self, p, lean, turn, l, r=.0017):
        """A bent bar standing out of a break: up, then over."""
        if self.lv: return
        q = (p[0] + math.cos(turn) * lean * l * .5, p[1] + math.sin(turn) * lean * l * .5, p[2] + l * .6)
        e = (q[0] + math.cos(turn) * l * .45, q[1] + math.sin(turn) * l * .45, q[2] + l * (.35 - lean * .5))
        KAsset.cyl(self, p, Vector(q) - Vector(p), r, r, (Vector(q) - Vector(p)).length, 'wall_bar', segs=3, bevel=0)
        KAsset.cyl(self, q, Vector(e) - Vector(q), r, r * .8, (Vector(e) - Vector(q)).length, 'wall_bar', segs=3, bevel=0)

    def colour_fn(self, key, p, n, col):
        k = key.split('~')[0]
        if k in ('lamp', 'hq_glass', 'window', 'stripe'): return col
        d = max(0., min(1., 1 - p.z / .034)) * .42                                       # the splash of the ground, only at the foot
        if k in ('wall_core2', 'wall_dirt', 'wall_core'): d *= .5
        col = tuple(c * (1 - d) + g * d for c, g in zip(col, (.36, .31, .24)))
        if self.dust: col = tuple(c * (1 - self.dust) + g * self.dust for c, g in zip(col, (.42, .37, .30)))
        for (c, r, s) in self.soot:
            w = max(0., 1 - math.sqrt((p.x - c[0]) ** 2 + ((p.y - c[1]) * .6) ** 2 + (p.z - c[2]) ** 2) / r) ** .7 * s
            col = tuple(q * (1 - w) + g * w for q, g in zip(col, (.15, .14, .13)))
        return col

# ------------------------------------------------------------------ bays
def foot(a, x0, x1, d, z, key='hq_trim'):
    """The inverted-T foot: a chamfered footing d either side."""
    a.prof([(-d, -.05), (d, -.05), (d, z), (d - .016, z + .012), (-d + .016, z + .012), (-d, z)], x0, x1, key)

def cracks(a, y, x, z, seed, n=6):
    if a.lv: return
    rnd = random.Random(seed)
    s = 1 if y > 0 else -1
    for b in range(2):
        px, pz = x, z
        ang = -1.9 + b * 1.1 + rnd.random() * .5
        for k in range(n - b * 2):
            l = .012 + .012 * rnd.random()
            t = ang + (rnd.random() - .5) * 1.3
            qx, qz = px + math.cos(t) * l, pz + math.sin(t) * l
            if qz < .03 or a.f(qx, y) < qz + .004: break
            KAsset.cyl(a, (px, y + s * .0004, pz), (qx - px, 0, qz - pz), .0013, .0010, math.hypot(qx - px, qz - pz) + .001, 'slit', segs=3, bevel=0, caps=False)
            px, pz = qx, qz

def spall(a, x, y, z, r, seed):
    """A patch where the face came off: rough core with two bars across it."""
    if a.f(x, y) < z + r: return
    s = 1 if y > 0 else -1
    rnd = random.Random(seed); n = 7 if a.lv == 0 else 5
    pts = [(x + math.cos(k / n * math.tau) * r * (.7 + .5 * rnd.random()) * 1.2, z + math.sin(k / n * math.tau) * r * (.7 + .5 * rnd.random())) for k in range(n)]
    KAsset.prism(a, pts, 'y', y, y + s * .0011, 'wall_core2', bevel=0)
    if a.lv == 0:
        for q in (-.35, .3): KAsset.cyl(a, (x - r * .9, y + s * .0014, z + q * r), 'x', .0012, .0012, r * 1.8, 'wall_bar', segs=3, bevel=0)

def crate(a, x, y, z, w=.034, d=.022, h=.018):
    a.slab(x - w / 2, x + w / 2, y - d / 2, y + d / 2, z, z + h, 'crate', role='detail')
    a.slab(x - w / 2 - .001, x + w / 2 + .001, y - d / 2 - .001, y + d / 2 + .001, z + h - .004, z + h, 'olive', role='detail')

def loophole(a, x, z, y0, y1, w=.022):
    a.slab(x - w / 2 - .007, x + w / 2 + .007, y0 - .003, y1 + .003, z - .012, z + .012, 'hq_trim')
    a.slab(x - w / 2, x + w / 2, y0 - .0036, y1 + .0036, z - .005, z + .004, 'slit')

def collars(a, x, z0, z1, w, y0, y1):
    """Two thin collars about a pier; the client paints the team's band into the recess between them."""
    for z in (z0 - .0045, z1): a.slab(x - w, x + w, y0, y1, z, z + .0045, 'hq_trim')

def bay1(a, v='a'):
    """Tier I: a low cast wall, two sunk fields between piers, a coping with a drip."""
    if a.lv == 2:
        a.slab(-H, H, -.030, .030, -.05, .020, 'hq_trim'); a.slab(-H, H, -.012, .012, .02, .102, 'hq_wall')
        a.slab(-H, H, -.023, .023, .102, .114, 'hq_trim'); a.slab(-H - .020, -H + .020, -.038, .038, 0, .132, 'hq_wall'); return
    foot(a, -H, H, .043, .014)
    a.slab(-H, H, -.0105, .0105, .02, .102, 'hq_wall' if v != 'c' else 'wall_b')
    a.slab(-H, H, -.017, .017, .024, .040, 'hq_trim', .0015)
    a.slab(-.010, .010, -.0165, .0165, .024, .102, 'hq_wall', .0015)
    a.slab(-H, H, -.0165, .0165, .082, .088, 'hq_trim')
    a.slab(-H, H, -.0125, .0125, .086, .101, 'wall_joint')                           # the dark joint the coping sits on
    a.slab(-H, H, -.025, .025, .100, .114, 'hq_trim', .0025)
    a.slab(-H - .020, -H + .020, -.038, .038, 0, .124, 'hq_wall', .002)
    a.slab(-H - .027, -H + .027, -.045, .045, .124, .135, 'hq_trim', .0025)
    a.slab(-H - .024, -H + .024, -.042, .042, .010, .034, 'hq_trim')
    collars(a, -H, .092, .104, .023, -.0405, .0405)
    for x in (-.082, -.026, .026, .082):                                          # form-tie holes
        a.slab(x - .002, x + .002, -.0112, .0112, .066, .070, 'slit', role='detail')
    if v == 'b': loophole(a, .054, .061, -.0105, .0105)
    if v == 'c':
        a.slab(.040, .068, -.0450, .0450, .002, .014, 'slit', role='detail')      # a drain through the foot
        a.slab(-.062, -.040, -.0235, -.010, .052, .076, 'sidingd', role='detail')   # a cable box and its pipe inside
        a.beam((-.051, -.016, .024), (-.051, -.016, .052), .0022, 'steel', segs=4, role='detail')

def tpanel(a, x, w, t, z0, z1, band=None, key='hq_wall'):
    """One T-wall panel, as in the headquarters' ring."""
    a.slab(x - w / 2, x + w / 2, -t / 2, t / 2, z0, z1, key, .003)
    if band: a.slab(x - w / 2 - .0005, x + w / 2 + .0005, -t / 2 - .0018, t / 2 + .0018, band, band + .006, 'hq_trim', role='detail')

def wire(a, x0, x1, z, posts, y=.004):
    """Three wires on posts that lean out over the field."""
    for x in posts: a.beam((x, y, z), (x, y + .032, z + .058), .0024, 'steel', segs=4)
    for f in (.36, .68, .97): a.beam((x0, y + .032 * f, z + .058 * f), (x1, y + .032 * f, z + .058 * f), .0014, 'dark', segs=3)

def bay2(a, v='a'):
    """Tier II: T-wall panels under a coping, a tapered buttress outside, a firing step inside, wire on top."""
    if a.lv == 2:
        a.slab(-H, H, -.040, .040, -.05, .024, 'hq_trim'); a.slab(-H, H, -.014, .014, .02, .160, 'hq_wall')
        a.slab(-H, H, -.021, .021, .160, .170, 'hq_trim'); a.slab(-H - .015, -H + .015, -.020, .045, 0, .180, 'hq_wall')
        a.slab(-H, H, -.060, -.014, .052, .068, 'hq_deck'); return
    foot(a, -H, H, .042, .016)
    a.slab(-H, H, -.007, .007, .02, .158, 'conc_d')
    for i in range(3): tpanel(a, -H + (i + .5) * S / 3, S / 3 - .0042, .028, .024, .160, .094, 'wall_b' if (v, i) in (('b', 2), ('c', 0)) else 'hq_wall')
    a.slab(-H, H, -.021, .021, .160, .170, 'hq_trim', .0025)
    a.slab(-H - .016, -H + .016, -.022, .024, 0, .180, 'hq_wall', .002)              # the pier and its buttress
    a.slab(-H - .021, -H + .021, -.027, .029, .180, .190, 'hq_trim', .002)
    a.prof([(.020, 0), (.062, 0), (.062, .026), (.032, .134), (.020, .142)], -H - .0125, -H + .0125, 'hq_trim', .002)
    collars(a, -H, .155, .168, .0185, -.0245, .0265)
    a.slab(-H, H, -.061, -.012, .060, .067, 'hq_deck')                                # the firing step
    a.slab(-H, H, -.064, -.058, .054, .070, 'hq_trim')
    for x in (-H, 0.): a.slab(x - .008, x + .008, -.058, -.012, 0, .060, 'hq_trim')
    wire(a, -H, H, .170, (0.,)); a.beam((-H, .004, .188), (-H, .036, .228), .0024, 'steel', segs=4)
    if v == 'b':
        for k in range(2): a.slab(.030, .078, -.078 + .006 * k, -.060, 0, .022 + .020 * k, 'hq_trim')     # steps up to it
    if v == 'c':
        loophole(a, 0., .128, -.014, .014)
        crate(a, .062, -.038, .067); crate(a, .066, -.036, .085, .028, .018, .014)

def bay3(a, v='a'):
    """Tier III: a battered wall of tall panels, a parapet with firing slits and a railed walk on buttressed brackets."""
    if a.lv == 2:
        a.slab(-H, H, -.046, .046, -.05, .028, 'hq_trim'); a.slab(-H, H, -.014, .028, .02, .174, 'hq_wall')
        a.slab(-H, H, .010, .038, .184, .247, 'hq_wall'); a.slab(-H - .015, -H + .015, .015, .052, 0, .247, 'hq_wall')
        a.slab(-H, H, -.072, .036, .166, .184, 'hq_trim'); a.slab(-H - .009, -H + .009, -.050, -.010, 0, .166, 'hq_wall'); return
    foot(a, -H, H, .050, .018)
    a.slab(-H, H, -.010, .016, .02, .176, 'conc_d')
    for i in range(3):
        x = -H + (i + .5) * S / 3; w = S / 6 - .0021
        a.prof([(-.014, .026), (.037, .026), (.031, .062), (.025, .178), (-.014, .178)], x - w, x + w, 'wall_b' if (v, i) in (('b', 0), ('c', 2)) else 'hq_wall', .0025)
    a.slab(-H, H, -.0155, .0325, .104, .111, 'hq_trim')
    a.slab(-H, H, .008, .038, .174, .186, 'hq_trim', .002)
    a.slab(-H, H, .012, .032, .184, .237, 'hq_wall')
    a.slab(-H, H, .006, .040, .237, .247, 'hq_trim', .0025)
    for x in (-.036, .060): loophole(a, x, .211, .012, .032, .020)
    a.prof([(.020, 0), (.064, 0), (.064, .030), (.046, .170), (.046, .240), (.020, .240)], -H - .015, -H + .015, 'hq_wall', .002)
    a.slab(-H - .021, -H + .021, .002, .053, .239, .253, 'hq_trim', .0025)
    collars(a, -H, .194, .209, .0175, .030, .0485)
    a.slab(-H, H, -.070, .012, .168, .177, 'hq_deck')                                 # the walk
    a.slab(-H, H, -.074, -.067, .160, .181, 'hq_trim')
    for x in (-H, 0.):
        a.prof([(-.012, 0), (-.052, 0), (-.052, .026), (-.034, .110), (-.067, .154), (-.067, .168), (-.012, .168)], x - .009, x + .009, 'hq_wall' if x else 'hq_trim')
    for f in (.55, 1.): a.beam((-H, -.070, .181 + .032 * f), (H, -.070, .181 + .032 * f), .0019, 'steel', segs=4)
    for x in (-H + .038, 0., H - .038): a.beam((x, -.070, .180), (x, -.070, .213), .0019, 'steel', segs=4, role='detail')
    if v == 'c':                                                                      # a floodlight on the pier
        a.beam((-H, .034, .250), (-H, .044, .274), .0030, 'hq_frame', segs=4)
        a.box((-H, .050, .279), (.026, .016, .016), 'hq_frame', role='detail'); a.box((-H, .0585, .278), (.021, .002, .011), 'lamp', role='detail')
    if v == 'b':                                                                      # a ladder up to the walk
        for s in (-1, 1): a.beam((.058 + s * .010, -.077, 0), (.058 + s * .010, -.077, .214), .0019, 'steel', segs=4)
        for k in range(8): a.beam((.048, -.077, .02 + k * .021), (.068, -.077, .02 + k * .021), .0015, 'steel', segs=3, role='detail')
    if v == 'c':
        crate(a, .040, -.012, .177); crate(a, .078, -.010, .177, .028); crate(a, .042, -.012, .195, .028, .018, .014)
        a.slab(-.076, -.050, -.030, -.012, .060, .094, 'sidingd', role='detail'); a.beam((-.063, -.022, .094), (-.063, -.022, .168), .0024, 'steel', segs=4, role='detail')

BAY = {1: bay1, 2: bay2, 3: bay3}
FACE = {1: (.0106, -.0106), 2: (.0141, -.0141), 3: (.0285, -.0141)}       # where cracks and patches lie, outside and inside

# ------------------------------------------------------------------ posts and towers at the joints
def post1(a):
    """Tier I: a square post, taller than the wall, with a lamp."""
    a.slab(-.055, .055, -.055, .055, -.05, .022, 'hq_trim', .002)
    a.slab(-.044, .044, -.044, .044, .02, .148, 'hq_wall', .003)
    a.slab(-.0475, .0475, -.0475, .0475, .040, .046, 'hq_trim')
    for z in (.109, .127): a.slab(-.047, .047, -.047, .047, z, z + .005, 'hq_trim')
    a.slab(-.053, .053, -.053, .053, .148, .160, 'hq_trim', .003)
    a.prism(kit_square(0, 0, .090), 'z', .160, .174, 'hq_trim', inset=(.42, .42))
    a.slab(-.0095, .0095, -.0095, .0095, .172, .191, 'lamp')

def light(a, x, y, z, s=1):
    """A searchlight that looks out over the field."""
    a.beam((x, y - .004, z - .024), (x, y - .004, z), .0036, 'hq_frame', segs=4)
    a.cyl((x, y - .008, z), (0, 1, -.22), .013, .015, .020, 'hq_frame', segs=10)
    a.cyl((x, y + .0115, z - .0043), (0, 1, -.22), .0128, .0128, .002, 'lamp', segs=10)

def tower2(a):
    """Tier II: a low square concrete tower with an open look-out under a hipped tin roof."""
    a.slab(-.079, .079, -.079, .079, -.05, .024, 'hq_trim', .003)
    a.slab(-.061, .061, -.061, .061, .02, .206, 'hq_wall')
    for sx in (-1, 1):
        for sy in (-1, 1): a.box((sx * .056, sy * .056, .113), (.028, .028, .186), 'hq_trim', bevel=.002)
    for z in (.158, .186): a.slab(-.066, .066, -.066, .066, z, z + .006, 'hq_trim', .0015)
    kit_window(a, 0, .061, .112, 0., .044, .044); kit_window(a, 0, -.061, .134, math.pi, .036, .026, cross=False)
    a.slab(-.020, .020, -.066, -.060, .02, .104, 'hq_trim'); a.slab(-.014, .014, -.0675, -.060, .024, .096, 'door')
    a.slab(-.082, .082, -.082, .082, .204, .217, 'hq_trim', .003)
    for (x0, x1, y0, y1) in ((-.076, .076, .062, .076), (-.076, .076, -.076, -.062), (.062, .076, -.062, .062), (-.076, -.062, -.062, .062)):
        a.slab(x0, x1, y0, y1, .217, .243, 'hq_wall'); a.slab(x0 - .003, x1 + .003, y0 - .003, y1 + .003, .243, .250, 'hq_trim')
    for sx in (-1, 1):
        for sy in (-1, 1): a.beam((sx * .068, sy * .068, .245), (sx * .068, sy * .068, .300), .0042, 'hq_frame', segs=4)
    kit_hip(a, 0, 0, .186, .298, .046)
    a.beam((0, .030, .264), (0, .118, .260), .0042, 'gun', segs=6); a.box((0, .052, .262), (.024, .020, .018), 'gun', role='detail')
    light(a, .046, .080, .262)

def tower3(a):
    """Tier III: the headquarters' concrete guard tower on an eight-sided base as deep as the wall."""
    a.prism(polygon(0, 0, .0855, 8, math.pi / 8), 'z', -.05, .030, 'hq_trim', bevel=.002)
    for z0, z1 in ((.028, .052), (.052, .080), (.080, .150), (.150, .176)): a.prism(polygon(0, 0, .0765, 8, math.pi / 8), 'z', z0, z1, 'hq_wall')
    for z in (.100, .122): a.prism(polygon(0, 0, .0800, 8, math.pi / 8), 'z', z, z + .005, 'hq_trim')
    a.prism(polygon(0, 0, .0855, 8, math.pi / 8), 'z', .174, .188, 'hq_trim', bevel=.002)
    for sx in (-1, 1):                                                                # the doors to the walk on both sides
        a.slab(sx * .046, sx * .060, -.034, -.006, .186, .252, 'hq_trim'); a.slab(sx * .048, sx * .0615, -.030, -.010, .188, .246, 'door')
    a.slab(-.020, .020, -.0745, -.068, .028, .104, 'hq_trim'); a.slab(-.014, .014, -.076, -.068, .030, .096, 'door')
    kit_window(a, 0, .0707, .150, 0., .034, .022, cross=False); a.slab(-.010, .010, .068, .0722, .064, .074, 'slit')
    g = globals(); keep = g['HQ_G']; g['HQ_G'] = .10
    try: kit_guard_tower(a, 0, 0, 0., .335, True)
    finally: g['HQ_G'] = keep

TOWER = {1: post1, 2: tower2, 3: tower3}

# ------------------------------------------------------------------ gates: m = +1 when the mouth lies on +x
def hazard_foot(a, x0, x1, y0, y1, z0=.026, z1=.050):
    a.slab(x0, x1, y0, y1, z0, z1, 'hazard')

def shield(a, x, y, z, w, h):
    """The frame of the team's plate; the plate itself is the client's."""
    s = 1 if y > 0 else -1
    for (x0, x1, z0, z1) in ((-w / 2, w / 2, h / 2 - .005, h / 2), (-w / 2, w / 2, -h / 2, -h / 2 + .005), (-w / 2, -w / 2 + .005, -h / 2, h / 2), (w / 2 - .005, w / 2, -h / 2, h / 2)):
        a.slab(x + x0, x + x1, y - s * .001, y + s * .004, z + z0, z + z1, 'hq_trim')

def gate1(a, m):
    """Tier I: a gate post like the headquarters', on one side a guard room under a green roof, on the other a cable pier."""
    X = lambda u: m * u
    a.slab(X(-.040), X(.045), -.056, .056, -.05, .020, 'hq_trim', .002)
    a.slab(X(-.030), X(.040), -.046, .046, .018, .158, 'hq_wall', .003)
    hazard_foot(a, X(-.032), X(.042), -.048, .048)
    a.slab(X(-.037), X(.045), -.053, .053, .156, .168, 'hq_trim', .0025)
    for sy in (-1, 1): shield(a, X(.005), sy * .046, .104, .040, .040)
    a.slab(X(-.004), X(.014), -.009, .009, .168, .186, 'lamp')
    if m < 0:                                                                         # the guard room
        a.slab(X(-.142), X(-.028), -.066, .066, -.05, .018, 'hq_trim', .002)
        a.slab(X(-.134), X(-.028), -.058, .058, .016, .122, 'hq_wall', .002)
        for sy in (-1, 1): a.slab(X(-.139), X(-.113), sy * .037, sy * .063, .016, .122, 'hq_trim')
        kit_window(a, X(-.074), .058, .078, 0., .050, .036); kit_window(a, X(-.060), -.058, .078, math.pi, .036, .036)
        a.slab(X(-.112), X(-.086), -.0625, -.056, .016, .094, 'door')
        kit_hip(a, X(-.084), 0, .124, .120, .038, d=.144)
        a.cyl((X(-.110), .026, .136), 'z', .007, .007, .034, 'steel', segs=6)
    else:
        a.slab(X(-.085), X(-.028), -.034, .034, -.05, .134, 'hq_wall', .002)
        a.slab(X(-.090), X(-.028), -.040, .040, .134, .144, 'hq_trim', .002)
        a.slab(X(-.070), X(-.044), -.047, -.032, .056, .098, 'sidingd', .001); a.beam((X(-.057), -.040, .02), (X(-.057), -.040, .056), .0024, 'steel', segs=4)
        light(a, X(-.058), .012, .170)
    for y in (.070,): a.cyl((X(.030), y, 0), 'z', .0075, .0075, .050, 'hazard', segs=8)

def gate2(a, m):
    """Tier II: a square gate tower with a flat roof either side of the mouth."""
    X = lambda u: m * u
    x0, x1 = -.090, .042
    a.slab(X(-.100), X(.050), -.072, .072, -.05, .024, 'hq_trim', .003)
    a.slab(X(x0), X(x1), -.056, .056, .02, .236, 'hq_wall')
    for u in (x0 + .004, x1 - .007):
        for sy in (-1, 1): a.box((X(u), sy * .051, .128), (.030, .028, .216), 'hq_trim', bevel=.002)
    for z in (.148, .172): a.slab(X(x0 - .004), X(.046), -.0615, .0615, z, z + .006, 'hq_trim')
    hazard_foot(a, X(.018), X(.0505), -.0665, .0665)
    for sy in (-1, 1):
        for z in (.102, .204): kit_window(a, X(-.024), sy * .056, z, 0. if sy > 0 else math.pi, .046, .040 if z < .15 else .030)
    kit_window(a, X(x1), 0, .204, m * math.pi / 2, .044, .030); kit_window(a, X(x1), 0, .104, m * math.pi / 2, .044, .040)
    kit_flat_roof(a, *sorted((X(-.096), X(.047))), -.063, .063, .236, rise=.022)
    if m < 0: kit_ac(a, X(-.040), 0, .249, .050, .040); a.beam((X(-.080), -.040, .25), (X(-.080), -.040, .352), .0022, 'dark', segs=4)
    else: kit_hatch(a, X(-.050), -.010, .249)
    light(a, X(.016), .052, .296)

def kit_hatch(a, x, y, z):
    a.slab(x - .022, x + .022, y - .020, y + .020, z, z + .012, 'hq_trim'); a.slab(x - .018, x + .018, y - .016, y + .016, z + .012, z + .015, 'sidingd')

def gate3(a, m):
    """Tier III: a two-storey gate house in the headquarters' grammar, a railed roof with a searchlight."""
    X = lambda u: m * u
    x0, x1 = sorted((X(-.146), X(.043)))
    a.slab(X(-.158), X(.060), -.080, .080, -.05, .028, 'hq_trim', .003)
    side = 2 if m > 0 else 3                                                          # the mouth's face; the other one carries the wall
    kit_block(a, x0, x1, -.060, .060, .026, 2, (2, 1), skip={(5 - side, None, None), (5 - side, 0, 0), (5 - side, 1, 0), (1, 0, 0 if m > 0 else 1)}, ww=.046, wh=.052)
    hazard_foot(a, X(.022), X(.0605), -.0775, .0775, .028, .052)
    u = X(-.098)                                                                      # the door at the back, and one to the walk
    a.slab(u - .022, u + .022, -.067, -.058, .026, .118, 'hq_trim'); a.slab(u - .016, u + .016, -.0685, -.058, .028, .110, 'door')
    a.slab(X(-.150), X(-.140), -.050, -.018, .176, .252, 'hq_trim'); a.slab(X(-.152), X(-.140), -.046, -.022, .178, .246, 'door')
    deck = kit_flat_roof(a, x0 - .008, x1 + .008, -.068, .068, .266, rise=.026)
    kit_rail(a, [(x0 - .002, -.062), (x1 + .002, -.062), (x1 + .002, .062), (x0 - .002, .062)], .310, .024, .07)
    if m < 0: kit_ac(a, X(-.090), -.012, deck, .060, .046)
    else:
        kit_hatch(a, X(-.100), -.020, deck)
        a.beam((X(-.120), .040, deck), (X(-.120), .040, .440), .0024, 'dark', segs=4); a.beam((X(-.134), .040, .405), (X(-.106), .040, .405), .0016, 'dark', segs=3)
    for sy in (-1, 1): shield(a, (x0 + x1) / 2, sy * .0675, .284, .060, .022)
    a.slab(X(-.004), X(.026), .026, .050, deck, .330, 'hq_wall', .002)
    light(a, X(.011), .052, .352)

GATE = {1: gate1, 2: gate2, 3: gate3}

def leaf(a, lv, end=False):
    """One section (.16 long, x from -.08 to .08) of the gate's sliding leaf, about the line it slides on. end: the section
    whose +x edge meets the other leaf, with the striped edge."""
    h = {1: .098, 2: .144, 3: .180}[lv]
    z = .010
    a.slab(-.08, .08, -.0062, .0062, z, z + .013, 'wall_steel')
    sheet = h * (.62 if lv < 3 else .78)
    a.slab(-.08, .08, -.0022, .0022, z + .010, sheet, 'wall_sheet')
    a.slab(-.08, .08, -.0052, .0052, sheet, sheet + .008, 'wall_steel')
    if lv == 1:                                                                      # tier I: the red and white rail of a barrier
        for k in range(4): a.slab(-.08 + k * .04, -.04 + k * .04, -.0062, .0062, h - .011, h, 'mband' if k % 2 else 'white')
    else: a.slab(-.08, .08, -.0066, .0066, h - .012, h, 'wall_steel', .0015)
    for x in (-.076, .076): a.slab(x - .004, x + .004, -.0062, .0062, z, h - .010, 'wall_steel')
    for x in (-.046, -.0155, .0155, .046):
        a.slab(x - .002, x + .002, -.0044, .0044, z + .012, sheet, 'wall_steel', role='detail')
        a.slab(x - .0018, x + .0018, -.0018, .0018, sheet + .006, h - .010, 'wall_steel', role='detail')
    if lv == 1: a.slab(-.071, .071, -.0052, .0052, z + sheet * .30, z + sheet * .30 + .012, 'hazard')
    else: a.slab(-.08, .08, -.0050, .0050, z + sheet * .46, z + sheet * .46 + .006, 'wall_steel')
    if end: a.slab(.062, .0805, -.0078, .0078, z, h - .012, 'hazard')
    for x in (-.05, .05): a.cyl((x, -.005, .006), 'y', .006, .006, .010, 'dark', segs=8, role='detail')

def sill(a):
    """The threshold, .20 long: a slab across the wall's line with the leaf's rail and a worn line at its outer edge."""
    a.slab(-.1005, .1005, -.104, .088, -.05, .004, 'hq_yard')
    a.slab(-.1005, .1005, -.0925, -.0835, .003, .0062, 'hq_frame')
    for y in (-.099, .082): a.slab(-.1005, .1005, y - .006, y + .006, .003, .0066, 'hq_trim')
    a.slab(-.066, .066, .060, .068, .003, .0052, 'stripe', role='detail')
    a.slab(-.1005, -.0985, -.080, .076, .003, .0047, 'slit', role='detail')

# ------------------------------------------------------------------ work in progress (drawn at each level's height: 1 = .17)
def cage(a):
    """A bay before the pour: the footing with its starter bars."""
    a.slab(-H, H, -.044, .044, -.05, .012, 'wall_fresh'); a.slab(-H, H, -.066, .066, -.05, .003, 'wall_dirt')
    n = 8 if a.lv == 0 else 5
    for k in range(n):
        x = -H + (k + .5) * S / n
        for y in (-.012, .012): KAsset.cyl(a, (x, y, .01), 'z', .0019 if a.lv == 0 else .003, .0019 if a.lv == 0 else .003, .150 + .018 * _h(k, y), 'wall_bar', segs=3 if a.lv == 0 else 3, bevel=0)
    for z in (.040, .080, .120):
        for y in (-.0145, .0145):
            if a.lv < 2: KAsset.cyl(a, (-H, y, z), 'x', .0016 if a.lv == 0 else .0026, .0016 if a.lv == 0 else .0026, S, 'wall_bar', segs=3, bevel=0)

def form(a):
    """A bay in its forms: plywood on studs and walers, raked props, the fresh pour between them, bars standing out."""
    a.slab(-H, H, -.046, .046, -.05, .012, 'wall_fresh'); a.slab(-H, H, -.076, .076, -.05, .003, 'wall_dirt')
    a.slab(-H, H, -.014, .014, .01, .146, 'wall_fresh')
    for s in (-1, 1):
        for k in range(2): a.slab(-H + k * H + .0012, -H + (k + 1) * H - .0012, s * .014, s * .019, .010, .166, 'wall_ply' if (k + s) % 2 else 'wall_ply2')
        if a.lv == 2: continue
        for z in (.040, .088, .136): a.slab(-H, H, s * .019, s * .027, z - .005, z + .005, 'timber')
        for k in range(4): a.slab(-H + (k + .5) * S / 4 - .004, -H + (k + .5) * S / 4 + .004, s * .027, s * .033, .012, .160, 'timber', role='detail')
        for x in (-.058, .058):
            a.beam((x, s * .032, .124), (x, s * .074, .004), .0038, 'timber', segs=4); a.slab(x - .006, x + .006, s * .070, s * .080, 0, .014, 'timber', role='detail')
    if a.lv == 0:
        for k in range(8):
            for y in (-.008, .008): KAsset.cyl(a, (-H + (k + .5) * S / 8, y, .144), 'z', .0019, .0019, .044 + .016 * _h(k, y, 3), 'wall_bar', segs=3, bevel=0)

# ------------------------------------------------------------------ rubble of a breach
def debris(a, seed, x0, x1, y0, y1, n, big, key=('hq_wall', 'hq_trim', 'wall_b')):
    """Broken plates and lumps strewn over a patch, flat enough to read as ground one can walk over."""
    rnd = random.Random(seed)
    m = n if a.lv == 0 else n * 2 // 3 if a.lv == 1 else max(2, n // 3)
    for k in range(m):
        x, y = x0 + (x1 - x0) * rnd.random(), y0 + (y1 - y0) * rnd.random()
        s = big * (.45 + .55 * rnd.random())
        if k % 2 == 0: a.shard((x, y, s * .14 + .004), s, s * (.7 + .3 * rnd.random()), .014 + .008 * rnd.random(), (1.57 + (rnd.random() - .5) * 1.1, (rnd.random() - .5) * .8, rnd.random() * 3.14), key[k // 2 % len(key)], seed * 31 + k)
        else: a.lump(x, y, s * .42, 'wall_core' if k % 4 == 1 else 'wall_core2', seed * 13 + k)

def rubble(a, k):
    """A stretch of a fallen wall, .24 long: a heap of grit along the old line, big plates on it, bars out of them."""
    rnd = random.Random(400 + k)
    a.soot = [((-.05 + .05 * (k % 3), 0, .02), .15, .42)]; a.dust = .22
    a.mound(-.045, .004, .100, .080, .026, 'wall_core2', k); a.mound(.055, -.010 + .02 * (k % 2), .095, .085, .032, 'wall_core', k + 9)
    big = .085 if k != 2 else .070
    for i in range(4 if a.lv == 0 else 3 if a.lv == 1 else 2):
        x, y = -.09 + .06 * i + (rnd.random() - .5) * .03, (rnd.random() - .5) * .10
        a.shard((x, y, .024 + .012 * rnd.random()), big, big * .8, .022, (1.57 - .55 * (rnd.random() - .3) * (1 if y > 0 else -1), (rnd.random() - .5) * .7, rnd.random() * 3.14), ('hq_wall', 'hq_trim')[i % 2], k * 50 + i)
        for j in range(2): a.bar((x + (rnd.random() - .5) * .05, y + (rnd.random() - .5) * .04, .022), .5 + .4 * rnd.random(), rnd.random() * 6.28, .040 + .02 * rnd.random())
    debris(a, 60 + k, -.12, .12, -.13, .15, 14, .040)
    if k == 1: a.shard((.02, .02, .048), .13, .060, .020, (1.15, .28, .5), 'hq_wall', 5)

# ------------------------------------------------------------------ the list
def damaged(lv, fn, brk, tilt=0., after=None, seed=1):
    def make(name, lod):
        a = WA(name, lod, brk, tilt, seed); fn(a)
        if after: after(a)
        return a
    return make
def whole(fn):
    def make(name, lod):
        a = WA(name, lod); fn(a); return a
    return make

MODS = {}
for _l in (1, 2, 3):
    T, n = TOP[_l], 'Wall_%d' % _l
    fo, fi = FACE[_l]
    for v in 'abc': MODS[n + v] = whole(lambda a, l=_l, v=v: BAY[l](a, v))
    def chipped(a, l=_l, T=T, fo=fo, fi=fi):
        cracks(a, fo, -.02, T * .80, 3 + l); cracks(a, fi, .02, T * .62 if l != 3 else T * .4, 9 + l)
        spall(a, -.060, fo, T * .42, .020, l); spall(a, .052, fi, T * .40, .015, l + 4)
        a.soot = [((.05, fo, T * .9), .13, .55), ((-.06, fo, T * .42), .05, .35)]
        debris(a, 20 + l, -.02, .11, .030 + .008 * l, .078, 4, .026)
        for k in range(3): a.bar((.040 + .016 * k, 0, T * (.70 - .02 * k)), .5, 1.2 + k, .024 + .004 * l)
    MODS[n + 'd'] = damaged(_l, BAY[_l], [(-.2, 9), (.010, 9), (.018, T * .93), (.034, T * .76), (.056, T * .69), (.080, T * .80), (.094, T * .97), (.100, 9)], .4, chipped, _l)
    def breached(a, l=_l, T=T, fo=fo, fi=fi):
        a.soot = [((.03, fo, T * .35), .17, .60), ((.03, fi, T * .35), .13, .4)]
        cracks(a, fo, -.070, T * .72, 13 + l); spall(a, -.066, fo, T * .30, .016, l + 8)
        a.mound(.03, .040, .085, .046, .018 + .004 * l, 'wall_core2', l); a.mound(.03, -.034, .075, .040, .014 + .004 * l, 'wall_core', l + 3)
        debris(a, 30 + l, -.05, .11, .020, .115, 9, .040 + .008 * l); debris(a, 33 + l, -.04, .10, -.095, -.020, 5, .036)
        for k in range(6): a.bar((-.045 + .026 * k, (-1) ** k * .006, max(.02, a.f(-.045 + .026 * k) - .006)), .3 + .12 * k, k * 1.3, .030 + .006 * l)
    MODS[n + 'e'] = damaged(_l, BAY[_l], [(-.2, 9), (-.088, 9), (-.082, T * .90), (-.064, T * .66), (-.044, T * .52), (-.018, T * .30), (.030, T * .22), (.064, T * .34), (.084, T * .60), (.100, T * .74), (.116, T * .86)], .5, breached, _l + 10)
    def down(a, l=_l, T=T, fo=fo, fi=fi):
        a.soot = [((0, fo, .02), .20, .55)]
        a.mound(-.04, .045, .095, .052, .022 + .005 * l, 'wall_core2', l + 5); a.mound(.045, -.030, .090, .055, .022 + .005 * l, 'wall_core', l + 6); a.mound(.07, .04, .06, .04, .02, 'wall_core2', l + 7)
        a.shard((-.03, .070, .026), .105, T * .62, .024, (1.30, .12, .20), 'hq_wall', l); a.shard((.070, .060, .030), .080, T * .50, .022, (1.75, -.2, -.35), 'hq_trim', l + 2)
        debris(a, 40 + l, -.11, .11, .010, .130, 10, .046 + .006 * l); debris(a, 44 + l, -.10, .10, -.105, -.020, 6, .038)
        for k in range(7): a.bar((-.09 + .030 * k, (-1) ** k * .006, max(.02, a.f(-.09 + .030 * k) - .006)), .4 + .08 * k, k * 1.9, .030 + .006 * l)
    MODS[n + 's'] = damaged(_l, BAY[_l], [(-.2, T * .60), (-.112, T * .52), (-.084, T * .30), (-.040, T * .20), (.010, T * .15), (.056, T * .24), (.090, T * .18), (.120, T * .22)], .3, down, _l + 20)
    for v, m in (('x', 1), ('y', -1)):
        line = [(-.2, 9), (-.100, 9), (-.092, T * .94), (-.060, T * .84), (-.040, T * .60), (-.008, T * .50), (.012, T * .33), (.050, T * .24), (.070, T * .10), (.116, .012)]
        def ended(a, m=m, l=_l, T=T, fo=fo, fi=fi):
            a.soot = [((m * .06, fo, T * .2), .20, .70), ((m * .06, fi, T * .2), .17, .55)]
            cracks(a, fo, -m * .070, T * .70, 23 + l)
            a.mound(m * .065, .010, .080, .070, .024 + .005 * l, 'wall_core2', l + 15); a.mound(m * .020, .055, .060, .035, .018, 'wall_core', l + 16)
            a.shard((m * .070, .052, .030), .085, T * .5, .022, (1.25, .1, .4 * m), 'hq_wall', l + 31)
            a.shard((m * .100, -.030, .024), .070, T * .4, .020, (1.80, -.1, -.5 * m), 'hq_trim', l + 32)
            debris(a, 50 + l, m * -.02 - .07, m * .02 + .11 if m > 0 else .06, -.105, .125, 11, .044 + .005 * l)
            for k in range(6): a.bar((m * (-.050 + .022 * k), (-1) ** k * .007, max(.02, a.f(m * (-.050 + .022 * k)) - .006)), .55, (0 if m > 0 else math.pi) + (k - 2.5) * .35, .034 + .007 * l)
        MODS[n + v] = damaged(_l, BAY[_l], line if m > 0 else [(-x, z) for x, z in reversed(line)], .3, ended, _l + 30)
    # the towers
    R = {1: .044, 2: .070, 3: .070}[_l]; TH = {1: .172, 2: .30, 3: .40}[_l]
    MODS[n + 't'] = whole(TOWER[_l])
    def torn(a, l=_l, R=R, TH=TH):
        a.soot = [((R * .4, R, TH * .55), .11 + .02 * l, .5), ((-R * .4, -R, TH * .5), .09, .35)]
        cracks(a, R * .86, -R * .3, TH * .40, 63 + l)
        debris(a, 70 + l, -.09, .09, .060, .125, 6, .036 + .006 * l); debris(a, 73 + l, -.07, .07, -.110, -.066, 4, .034)
        for k in range(6): a.bar((-R * .7 + R * .28 * k, (-1) ** k * R * .5, max(.02, a.f(-R * .7 + R * .28 * k, (-1) ** k * R * .5) - .008)), .4, k * 1.7, .030 + .006 * l)
    MODS[n + 'td'] = damaged(_l, TOWER[_l], [(-.2, TH * .74), (-R * .6, TH * .72), (-R * .2, TH * .60), (R * .3, TH * .54), (R * .7, TH * .42), (.2, TH * .40)], -.35, torn, _l + 40)
    def razed(a, l=_l, R=R, TH=TH):
        a.soot = [((0, R, .03), .16, .45)]
        a.mound(.02, .070, .10, .05, .028, 'wall_core2', l + 45); a.mound(-.03, -.066, .09, .045, .024, 'wall_core', l + 46); a.mound(0, 0, .06, .06, max(.03, TH * .15), 'wall_core2', l + 47)
        debris(a, 80 + l, -.11, .11, .040, .150, 10, .048 + .006 * l); debris(a, 83 + l, -.10, .10, -.125, -.040, 6, .042)
        a.shard((.040, .100, .034), .090, .080, .022, (1.2, .2, .5), 'hq_wall', l + 90)
        for k in range(6): a.bar((-R * .8 + R * .32 * k, (-1) ** k * R * .7, max(.02, a.f(-R * .8 + R * .32 * k) - .008)), .4, k * 1.7, .034 + .006 * l)
    MODS[n + 'ts'] = damaged(_l, TOWER[_l], [(-.2, TH * .30), (-R * .6, TH * .26), (-R * .1, TH * .14), (R * .4, TH * .18), (.2, TH * .10)], -.3, razed, _l + 50)
    # the gates: gl stands at the lower bearing (its mouth on -x), gr at the higher one
    for v, m in (('gl', -1), ('gr', 1)):
        MODS[n + v] = whole(lambda a, l=_l, m=m: GATE[l](a, m))
        GH = {1: .150, 2: .262, 3: .330}[_l]
        def broken(a, l=_l, m=m, GH=GH):
            a.soot = [((m * .02, .06, GH * .55), .11 + .02 * l, .5), ((-m * .05, -.06, GH * .5), .09, .35)]
            cracks(a, .0565 if l == 2 else .0605 if l == 3 else .0465, m * .0, GH * .36, 93 + l)
            debris(a, 100 + l, -.10, .07, .066, .130, 7, .040 + .006 * l); debris(a, 104 + l, -.10, .06, -.118, -.070, 4, .036)
            a.mound(-m * .04, 0, .05, .045, 0, 'wall_core2', l + 60)
            for k in range(6): a.bar((m * (.03 - .026 * k), (-1) ** k * .040, max(.02, a.f(m * (.03 - .026 * k), (-1) ** k * .040) - .008)), .4, k * 1.7, .030 + .006 * l)
        line = [(-.2, GH * .92), (-.120, GH * .86), (-.080, GH * .62), (-.040, GH * .66), (-.010, GH * .48), (.030, GH * .56), (.2, GH * .50)]
        MODS[n + v + 'd'] = damaged(_l, lambda a, l=_l, m=m: GATE[l](a, m), line if m > 0 else [(-x, z) for x, z in reversed(line)], -.30, broken, _l + 60)
    MODS[n + 'leaf'] = whole(lambda a, l=_l: leaf(a, l))
    if _l > 1: MODS[n + 'leafe'] = whole(lambda a, l=_l: leaf(a, l, True))
MODS['Wall_sill'] = whole(sill); MODS['Wall_form'] = whole(form); MODS['Wall_cage'] = whole(cage)
for _k in (1, 2, 3): MODS['Wall_r%d' % _k] = whole(lambda a, k=_k: rubble(a, k))

def shift_uv(path, seed):
    """Every kind of bay reads another part of the tiling concrete, so the same streak does not stand every S."""
    b = bytearray(open(path, 'rb').read())
    if b[:4] != b'SEM2': return
    v = struct.unpack_from('<I', b, 4)[0]; o = 48 + v * (12 + 12 + 4 + 4)
    du, dv = (seed * .37) % 1., (seed * .61) % 1.
    for i in range(v):
        if struct.unpack_from('<f', b, o + i * 8 + 4)[0] > -.5: continue
        p = o + v * 8 + i * 8
        x, y = struct.unpack_from('<2f', b, p); struct.pack_into('<2f', b, p, x + du, y + dv)
    open(path, 'wb').write(b)

names = list(MODS) if len(_WARGS) < 2 or _WARGS[1] == 'all' else [n for n in MODS if any(n == w or (w.endswith('*') and n.startswith(w[:-1])) for w in _WARGS[1].split(','))]
quick = len(_WARGS) > 2 and _WARGS[2] == 'quick'
sumtri = []
for i, name in enumerate(names):
    row = []
    for lod, suffix in ((0, ''), (1, '_lo'), (2, '_lod2')):
        if quick and lod: continue
        a = MODS[name](name + suffix, lod)
        if lod: a.drop_small(*((.022, .0032) if lod == 1 else (.060, .0100)))
        p = os.path.join(OUT, name + suffix + '.bytes')
        _, t = a.export(p, ao_radius=.055, ao_strength=AO_BASE, ao_rays=(16, 8, 5)[lod], atlas=BASE_ATLAS)
        shift_uv(p, sum(ord(c) for c in name))
        row.append(t)
    sumtri.append('%-12s %s' % (name, '/'.join(map(str, row))))
    print('[se] ' + sumtri[-1], flush=True)
