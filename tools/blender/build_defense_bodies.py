# Shattered Empires â€” field-defence bodies (staged Bld_<key>_s0..s3), exec'd by build_buildings.py into its namespace
# (Rec, finish, polygon, se_buildkit, math are taken from there). Owner: defences art agent (2026-12-13).
#
# Stylised-realism field fortification (Company of Heroes 3 / Iron Harvest / Steel Division): weathered cast concrete,
# filled sandbags (slumped, tied, bent round curves) laid in bond, timber revetments, piled earth with sod, steel obstacles, camouflage nets.
# Every type reads its role from the silhouette alone:
#   barricade      a low bagged firing line with concertina wire and hedgehogs in front
#   guard_post     a tall braced timber watchtower, pitched tin roof, MG and searchlight
#   bunker         a squat earth-banked concrete pillbox with hooded embrasures and a rear trench entrance
#   turret (AT)    a sandbagged gun pit behind a row of dragon's teeth, shell crates in the rear
#   aa_battery     an open octagonal concrete platform, ready racks of upright shells, a fire-control mast
#   city_turret    a concrete gun tower (the MG cupola sits on it), firing ports, a searchlight mast
#   fort           a hexagonal earth rampart faced with gabions, bastions, a gate and a central blockhouse
#   sensor_post    a guyed lattice mast with a radar array and dish, equipment shelter and generator
#   artillery_post a wide bermed howitzer pit, ammunition bunker under a camouflage net, shell stacks
#   repair_point   a vehicle repair pad: portal gantry with a chain hoist, inspection pit, tool shed, tyres
# Contract kept from the 2026-11 bodies: every wall, mount, mark, plate and flag record (collision, the head pivot,
# team marks); the head pivot heights (turret .024, aa .054, city_turret .08, fort .19, artillery .02); the bunker
# embrasure height (CityRenderer.Defenses EmbrasureHeight .11 / reach .24). Team colour is never in the mesh: only
# the layout's plates, marks and flags carry it. Destroyed (s3) stages carry a hand-made wreck (rec.ruin_extra).
import random as _dk_random

_B = se_buildkit.Blast


class _Raw:
    """The kit's Rec vocabulary on a builder's raw Asset (hand-made ruins): drops the role keyword."""
    def __init__(self, asset): self.a = asset
    def box(self, *a, role=None, **k): self.a.box(*a, **k)
    def prism(self, *a, role=None, **k): self.a.prism(*a, **k)
    def cyl(self, *a, role=None, **k): self.a.cyl(*a, **k)
    def beam(self, *a, role=None, **k): self.a.beam(*a, **k)
    def rbox(self, *a, role=None, **k): se_buildkit.rbox(self.a, *a, **k)
    def sandbag(self, *a, role=None, **k): self.a.sandbag(*a, **k)
    def obox(self, cx, cy, z0, z1, w, d, ang, key, bevel=.004, role=None):
        s, c = math.sin(ang), math.cos(ang)
        self.a.prism([(cx + u * c + v * s, cy - u * s + v * c) for (u, v) in ((-w / 2, -d / 2), (w / 2, -d / 2), (w / 2, d / 2), (-w / 2, d / 2))], 'z', z0, z1, key, bevel=bevel)


# ------------------------------------------------------------------ kit
def dk_bag(a, x, y, z, ang, key='sandbag', L=.052, W=.032, H=.022, role=None, bend=0., mud=0., seed=0):
    """One filled sandbag (se_meshkit Asset.sandbag: slumped base, rounded crown, a tied end), lying along heading ang.
    artaudit 2026-12-23: was a tapered bevelled prism (read as a stack of boxes)."""
    a.sandbag((x, y, z), ang, L, W, H, key, bend=bend, mud=mud, seed=seed, role=role)


def dk_bag_run(a, pts, rows=3, z0=0., seed=1, gap=None, L=.052, top_sag=True, W=.032, H=.022):
    """Sandbags in running bond along a polyline (pts), stretcher bags along the run; jittered like hand-laid work.
    Each bag bends with the run (heading change across its own length), the bottom course is muddied.
    gap = (t0, t1): a firing gap in the top row (fraction along the run)."""
    rnd = _dk_random.Random(seed)
    segs = []
    total = 0.
    for i in range(len(pts) - 1):
        l = math.hypot(pts[i + 1][0] - pts[i][0], pts[i + 1][1] - pts[i][1]); segs.append((total, l, i)); total += l
    def at(t):
        t = min(max(t, 0.), total)
        for (t0, l, i) in segs:
            if t <= t0 + l or i == len(segs) - 1:
                u = (t - t0) / max(l, 1e-6)
                (x0, y0), (x1, y1) = pts[i], pts[i + 1]
                return x0 + (x1 - x0) * u, y0 + (y1 - y0) * u, math.atan2(x1 - x0, y1 - y0)
    n = max(1, int(total / (L * .98)))
    for row in range(rows):
        off = .5 if row % 2 else 0.
        for k in range(n + (1 if row % 2 == 0 else 0)):
            t = (k + off + .25) / (n + .5) * total
            if t > total: continue
            if gap and row == rows - 1 and gap[0] <= t / total <= gap[1]: continue
            x, y, ang = at(t)
            a0, a1 = at(t - L * .5)[2], at(t + L * .5)[2]
            bend = (a1 - a0 + math.pi) % math.tau - math.pi
            r = rnd.random()
            key = 'sandbag' if r < .58 else 'sandbag2' if r < .86 else 'sandbag3'
            z = z0 + row * H * .88 + (rnd.random() - .5) * .002
            if top_sag and row == rows - 1: z -= .002
            dk_bag(a, x + (rnd.random() - .5) * .004, y + (rnd.random() - .5) * .004, z, ang + (rnd.random() - .5) * .10, key,
                   L=L * (.94 + rnd.random() * .1), W=W, H=H, bend=bend, mud=.38 if row == 0 and z0 < .012 else 0., seed=seed * 131 + row * 17 + k)


def dk_arc(r, a0, a1, n=12, cx=0., cy=0.):
    return [(cx + math.sin(a0 + (a1 - a0) * k / n) * r, cy + math.cos(a0 + (a1 - a0) * k / n) * r) for k in range(n + 1)]


def dk_stakes(a, pts, step=.07, h=.07, z0=-.01):
    """Timber revetment stakes behind a bag wall (on the polyline)."""
    for i in range(len(pts) - 1):
        (x0, y0), (x1, y1) = pts[i], pts[i + 1]
        l = math.hypot(x1 - x0, y1 - y0)
        for k in range(max(1, int(l / step))):
            u = (k + .5) / max(1, int(l / step))
            a.box((x0 + (x1 - x0) * u, y0 + (y1 - y0) * u, z0 + h / 2), (.0055, .0055, h), 'timber', bevel=0, role='detail')


def dk_wire(a, x0, y0, x1, y1, r=.026, turns=None, z=0.):
    """Concertina wire on steel pickets: a coil (helix of thin beams) with a top strand."""
    L = math.hypot(x1 - x0, y1 - y0); ang = math.atan2(x1 - x0, y1 - y0)
    ux, uy = (x1 - x0) / L, (y1 - y0) / L; nx, ny = uy, -ux
    turns = turns or max(3, int(L / .028))
    steps = turns * 6
    prev = None
    for i in range(steps + 1):
        t = i / steps; th = t * turns * math.tau
        p = (x0 + ux * L * t + nx * math.cos(th) * r, y0 + uy * L * t + ny * math.cos(th) * r, z + r + math.sin(th) * r)
        if prev: a.beam(prev, p, .0016, 'steel~1', segs=3, role='detail')
        prev = p
    for k in range(max(2, int(L / .11)) + 1):
        u = k / max(2, int(L / .11))
        px, py = x0 + ux * L * u, y0 + uy * L * u
        a.beam((px, py, z - .01), (px, py, z + r * 2.4), .0028, 'gun', segs=4, role='detail')
    a.beam((x0, y0, z + r * 2.1), (x1, y1, z + r * 2.1), .0011, 'steel~1', segs=3, role='detail')


def dk_hedgehog(a, x, y, s=.05, yaw=0.):
    """A Czech hedgehog: three angle-iron girders crossed in 3D."""
    c, sn = math.cos(yaw), math.sin(yaw)
    def R(px, py, pz): return (x + px * c + py * sn, y - px * sn + py * c, pz)
    for (p, q) in (((-1, -.35, 0), (1, .35, 1.6)), ((1, -.35, 0), (-1, .35, 1.6)), ((0, -1.05, .8), (0, 1.05, .8))):
        P = R(p[0] * s, p[1] * s, p[2] * s * .55); Q = R(q[0] * s, q[1] * s, q[2] * s * .55)
        a.beam(P, Q, .0045, 'gun', segs=4, role='detail')


def dk_tooth(a, x, y, s=.034, key='conc_hq2'):
    """A dragon's tooth: a truncated concrete pyramid on a footing."""
    a.prism([(x - s, y - s), (x + s, y - s), (x + s, y + s), (x - s, y + s)], 'z', -.01, s * 1.9, key, bevel=.003, inset=(.38, .38), role='shell')


def dk_crate(a, x, y, z=0., ang=0., w=.04, d=.028, h=.026, key='crate'):
    a.obox(x, y, z, z + h, w, d, ang, key, bevel=.0025, role='detail')
    a.obox(x, y, z + h, z + h + .003, w * 1.02, d * .4, ang, 'olive', bevel=0, role='detail')


def dk_ammo(a, x, y, z=0., ang=0.):
    """A steel ammunition box (olive, with a lid ridge)."""
    a.obox(x, y, z, z + .016, .028, .014, ang, 'olive', bevel=.002, role='detail')
    a.obox(x, y, z + .016, z + .019, .02, .004, ang, 'gun', bevel=0, role='detail')


def dk_shells(a, x, y, n=4, z=0., r=.0045, h=.03):
    """Upright artillery shells in a row (brass cases, dark heads)."""
    for k in range(n):
        a.cyl((x + k * r * 2.3, y, z), 'z', r, r, h * .65, 'brass', segs=6, bevel=0, role='detail')
        a.cyl((x + k * r * 2.3, y, z + h * .65), 'z', r, r * .25, h * .35, 'gun', segs=6, bevel=0, role='detail')


def dk_casings(a, x, y, n=6, seed=3, spread=.05):
    rnd = _dk_random.Random(seed)
    for k in range(n):
        ang = rnd.random() * math.tau
        px, py = x + (rnd.random() - .5) * spread, y + (rnd.random() - .5) * spread
        a.cyl((px, py, .004), (math.cos(ang), math.sin(ang), 0), .0035, .0035, .02, 'brass', segs=5, bevel=0, role='detail')


def dk_drum(a, x, y, z=0., key='drum', r=.017, h=.045):
    a.cyl((x, y, z), 'z', r, r, h, key, segs=10, bevel=.002, role='detail')
    a.cyl((x, y, z + h * .33), 'z', r * 1.04, r * 1.04, .003, 'gun', segs=10, bevel=0, role='detail')


def dk_jerry(a, x, y, ang=0.):
    a.obox(x, y, 0, .028, .02, .008, ang, 'jerry', bevel=.0015, role='detail')


def dk_net(a, x, y, z, w, d, yaw=0., seed=5, key='camonet'):
    """A camouflage net: a patchwork of thin tilted panels sagging toward the edges (a scrim over a frame)."""
    rnd = _dk_random.Random(seed)
    nx, ny = 3, 3
    c, s = math.cos(yaw), math.sin(yaw)
    for i in range(nx):
        for j in range(ny):
            u = (i + .5) / nx - .5; v = (j + .5) / ny - .5
            px, py = x + (u * w) * c + (v * d) * s, y - (u * w) * s + (v * d) * c
            sag = (abs(u) + abs(v)) * .03
            a.rbox((px, py, z - sag), (w / nx * 1.12, d / ny * 1.12, .004),
                   ((rnd.random() - .5) * .08 - v * .18, (rnd.random() - .5) * .08 + u * .18, -yaw + (rnd.random() - .5) * .1),
                   key if (i + j) % 3 else 'olive2', role='detail')


def dk_berm(a, r0, r1, h, key='earth', grass=True, segs=20, a0=-math.pi, a1=math.pi, seed=1, cx=0., cy=0.):
    """Piled earth round a pit (or along an arc a0..a1, 0 = +Y): se_buildkit.berm_band, sod tufts on the crest."""
    n = max(4, int(segs * (a1 - a0) / math.tau + .5))
    a.berm(r0, r1, h, key, a0=a0, a1=a1, segs=n, cx=cx, cy=cy, seed=seed, role='ground')
    if not grass: return
    rnd = _dk_random.Random(seed)
    for k in range(n):
        if rnd.random() > .5: continue
        tm = a0 + (a1 - a0) * (k + .5) / n; rm = r0 + (r1 - r0) * (.3 + rnd.random() * .2)
        a.obox(cx + math.sin(tm) * rm, cy + math.cos(tm) * rm, h * .55, h * .55 + .008, .03 + rnd.random() * .025, .022, tm + rnd.random(), 'sod', bevel=.004, role='detail')   # 0.8.1: sod, lower


def dp2_revet(a, r, a0, a1, h, n, t, niches=(), key='conc_hq', z0=-.012, cap='conc_hq2', posts=False):
    """fb/defpass2: a poured-concrete revetment wall along an arc (radius r, bearings a0..a1, n bays), coped, with the bay
    joints recessed and, at the bearings in niches, a ready-round niche (a dark recess with a shell rack) in its inner face."""
    step = (a1 - a0) / n
    chord = 2 * r * math.sin(step / 2) * 1.03
    for k in range(n):
        t0 = a0 + (k + .5) * step
        x, y = math.sin(t0) * r, math.cos(t0) * r
        a.obox(x, y, z0, h, chord, t, t0, key, bevel=.003, role='shell')
        xc, yc = math.sin(t0) * (r + .002), math.cos(t0) * (r + .002)
        a.obox(xc, yc, h, h + .01, chord * .99, t + .012, t0, cap, bevel=.002, role='detail')   # coping
        if posts:   # timber revetment: a post at each bay joint, leaning back into the bank
            tj = a0 + k * step
            a.beam((math.sin(tj) * (r - t * .6), math.cos(tj) * (r - t * .6), z0), (math.sin(tj) * (r - t * .2), math.cos(tj) * (r - t * .2), h + .014), .006, 'timber', segs=5, role='detail')
    for nb in niches:
        x, y = math.sin(nb) * (r - t * .5 - .001), math.cos(nb) * (r - t * .5 - .001)
        a.obox(x, y, .012, .055, .05, .006, nb, 'slit', bevel=0, role='detail')
        for j in range(3):
            u = (j - 1) * .014
            dk_shells(a, x + u * math.cos(nb) - math.sin(nb) * .01, y - u * math.sin(nb) - math.cos(nb) * .01, 1, .012, .0045, .034)


def dk_plate(a, x, y, z, post=True):
    """The front plate the client paints rank bars on: a weathered board on a timber stake (keeps the plate record)."""
    if post: a.box((x, y - .004, (z + .03) / 2 - .01), (.01, .01, z + .03), 'timber', bevel=0, role='detail')
    a.box((x, y, z), (.085, .007, .045), 'conc_d', bevel=.0015, role='detail')
    a.plate(x, y, z)


def dk_spill(b, x, y, n=6, spread=.06, keys=('sandbag~1', 'sandbag~2', 'sandbag2~2')):
    """s3: burst sandbags spilled from a wall, half sunk in their own sand."""
    a, r = b.a, b.rnd
    b.new_pid()
    b.heap(x, y, spread * .8, spread * .6, .022, ['earth~1', 'sandbag~2', 'earth'], 3)
    for k in range(n):
        b.new_pid()
        px, py = x + (r.random() - .5) * spread * 2, y + (r.random() - .5) * spread * 1.6
        key = keys[k % len(keys)]
        if key.startswith('sandbag'):   # artaudit 2026-12-23: a burst bag, slumped flat and half sunk
            a.sandbag((px, py, -.004), r.random() * 6.28, .05, .034, .013, key, bend=(r.random() - .5) * .8, seed=k + int(px * 997))
        else:
            se_buildkit.rbox(a, (px, py, .008), (.05, .03, .016), ((r.random() - .5) * .5, (r.random() - .5) * .4, r.random() * 6.28), key)


def dk_scorch(b, x, y, rx, ry):
    b.new_pid()
    b.heap(x, y, rx, ry, .012, ['scorch', 'earth~2', 'scorch'], 2)


def dk_gun_wreck(b, x, y, yaw, length=.3, r=.012, z=.02, tilt=.12, shield=.12):
    """s3: a knocked-out gun lying in its pit: the barrel slewed and drooped, the shield torn off and tipped."""
    a = b.a
    b.new_pid()
    c, s = math.cos(yaw), math.sin(yaw)
    tip = (x + s * length, y + c * length, z + math.sin(-tilt) * length + .02)
    a.cyl((x, y, z + .02), (tip[0] - x, tip[1] - y, tip[2] - z - .02), r, r * .8, length, 'gun~2', segs=8, bevel=0)
    a.box((x - s * .03, y - c * .03, z + .02), (.05, .06, .04), 'olive~2', bevel=0)
    se_buildkit.rbox(a, (x + c * .09, y - s * .09, .03), (shield, .012, .07), (.9, .3, -yaw + .4), 'olive~2')
    b.new_pid()
    b.heap(x, y, .08, .07, .02, ['scorch', 'olive~2', 'rubble2'], 4)


# ------------------------------------------------------------------ 1. sandbag barricade
def d_barricade():
    a = Rec('Bld_barricade', 'barricade')
    a.keep_detail_bevels = True
    arc = dk_arc(.62, -.42, .42, 10, 0, -.62)
    a.box((0, -.07, .001), (.5, .14, .004), 'earth', bevel=0, role='ground')                 # trodden firing step
    dk_bag_run(a, arc, rows=3, seed=11, gap=(.42, .56))
    dk_stakes(a, [(x, y - .022) for (x, y) in arc], step=.12, h=.06)
    # concertina wire on the enemy side, two hedgehogs at the flanks
    dk_wire(a, -.22, .15, .22, .15, r=.022)
    # R43: the flank hedgehogs at true scale (about 1.6 m across, .7 m tall; they read twice the size of the bags)
    for s in (-1, 1): dk_hedgehog(a, s * .245, .095, .032, s * .5)
    # behind the wall: an ammo box, a jerrycan, a spade
    dk_ammo(a, -.13, -.1, 0, .2); dk_ammo(a, -.105, -.1, 0, .1); dk_jerry(a, .14, -.1, -.3)
    a.beam((.17, -.085, 0), (.19, -.05, .06), .002, 'timber', segs=4, role='detail')
    for k in range(3):
        ang = -.32 + k * .32
        a.wall(math.sin(ang) * .62, math.cos(ang) * .62 - .62, .22, .05, ang)
    a.blast_override = {1: [_B((.1, 0, .03), .07)], 2: [_B((.1, 0, .03), .1), _B((-.15, -.03, .03), .09), _B((0, .15, .03), .08)]}

    def ruin(b):
        for (x, y) in ((-.15, -.04), (.02, .0), (.17, -.05)): dk_spill(b, x, y, 5, .05)
        dk_scorch(b, .05, .05, .1, .06)
        b.new_pid(); dk_hedgehog(_Raw(b.a), .2, .08, .032, 1.3)
    a.ruin_extra = ruin
    return finish(a)


# ------------------------------------------------------------------ 2. watchtower
def d_guard_post():
    a = Rec('Bld_guard_post', 'guard_post')
    a.keep_detail_bevels = True
    h = .40
    for sx, sy in ((-1, -1), (1, -1), (1, 1), (-1, 1)):                                     # footings and legs
        a.box((sx * .115, sy * .115, .0), (.04, .04, .03), 'conc_d', bevel=.003, role='ground')
        a.beam((sx * .115, sy * .115, 0), (sx * .08, sy * .08, h), .0105, 'timber', segs=4, role='tall')
    for k in range(3):                                                                       # X bracing on every face
        z0, z1 = .02 + k * .125, .02 + (k + 1) * .125
        s0 = .115 - .035 * z0 / h; s1 = .115 - .035 * z1 / h
        for (p, q) in (((-1, -1), (1, -1)), ((1, -1), (1, 1)), ((1, 1), (-1, 1)), ((-1, 1), (-1, -1))):
            a.beam((p[0] * s0, p[1] * s0, z0), (q[0] * s1, q[1] * s1, z1), .0042, 'timber', segs=4, role='detail')
            a.beam((q[0] * s0, q[1] * s0, z0), (p[0] * s1, p[1] * s1, z1), .0042, 'timber', segs=4, role='detail')
        a.beam((-s1, -s1, z1), (s1, -s1, z1), .005, 'timber', segs=4, role='detail')
        a.beam((-s1, s1, z1), (s1, s1, z1), .005, 'timber', segs=4, role='detail')
    for s in (-1, 1): a.beam((s * .028, -.125, 0), (s * .028, -.09, h + .01), .0035, 'timber', segs=4, role='detail')   # ladder
    for k in range(9):
        z = .03 + k * .044; y = -.125 + .035 * z / h
        a.beam((-.028, y, z), (.028, y, z), .0022, 'timber', segs=3, role='detail')
    dk_bag_run(a, [(-.17, .1), (.17, .1)], rows=2, seed=21, L=.05)                                # sandbag skirt at the foot
    # platform and cabin
    a.box((0, 0, h + .007), (.25, .25, .014), 'timber', bevel=.002, role='shell')
    for (p, q) in (((-.115, .115), (.115, .115)), ((.115, .115), (.115, -.115)), ((-.115, -.115), (-.115, .115))):
        dk_bag_run(a, [p, q], rows=2, z0=h + .014, seed=int(p[0] * 100 + 30), L=.046)
    a.box((.06, -.115, h + .035), (.11, .012, .04), 'timber', bevel=0, role='detail')          # plank parapet by the hatch
    for sx, sy in ((-1, -1), (1, -1), (1, 1), (-1, 1)):
        a.beam((sx * .108, sy * .108, h + .014), (sx * .108, sy * .108, h + .135), .0055, 'timber', segs=4, role='detail')
    # pitched tin roof (ridge along x), deep eaves
    a.prism([(-.16, h + .128), (.16, h + .128), (0, h + .19)], 'x', -.16, .16, 'roofm', bevel=.002, role='shell')
    a.box((0, 0, h + .192), (.33, .012, .006), 'rust', bevel=0, role='detail')
    # MG on the front, searchlight on the corner, whip antenna
    a.box((0, .1, h + .062), (.028, .05, .022), 'gun', bevel=.002, role='detail')
    a.cyl((0, .12, h + .066), 'y', .0065, .0055, .085, 'gun', segs=6, bevel=0, role='detail')
    a.cyl((-.085, .1, h + .11), (0, 1, -.25), .018, .022, .03, 'olive', segs=10, bevel=0, role='detail')
    a.cyl((-.085, .129, h + .102), (0, 1, -.25), .02, .02, .003, 'lamp', segs=10, bevel=0, role='glass')
    a.beam((.1, -.1, h + .17), (.1, -.1, h + .32), .0015, 'gun', segs=3, role='detail')
    a.blast_override = {1: [_B((.1, .1, h + .1), .1)],
                        2: [_B((.1, .1, h + .1), .14), _B((-.08, -.05, h + .14), .12, .2, True), _B((.11, .11, .2), .06)]}

    def ruin(b):
        a2 = b.a
        b.new_pid()
        # the tower lies where it fell: two legs and the cabin floor across the ground, roof sheets beside
        for s in (-1, 1): a2.beam((s * .05, -.05, .01), (s * .05 + .1, .32, .02), .01, 'timber~2', segs=4)
        se_buildkit.rbox(a2, (.12, .36, .02), (.22, .2, .014), (.15, .1, .25), 'timber~2')
        se_buildkit.rbox(a2, (-.1, .3, .015), (.18, .1, .005), (.3, .2, .9), 'roofm~1')
        dk_spill(b, .14, .36, 5, .07)
        for sx, sy in ((-1, -1), (1, -1)): b.column(sx * .115, sy * .115, 0, .08 + (sx + 1) * .03, .5, sx)
        dk_scorch(b, .05, .15, .16, .2)
    a.ruin_extra = ruin
    a.wall(0, 0, .26, .26)
    a.mark(0, .126, h + .03, .07, .02, .006)
    return finish(a)


# ------------------------------------------------------------------ 3. bunker (pillbox)
def d_bunker():
    a = Rec('Bld_bunker', 'bunker')
    a.keep_detail_bevels = True
    R = .27
    dk_berm(a, .25, .40, .09, segs=16, a0=1.15, a1=math.tau - 1.15, seed=3)                                                     # earth piled up the walls
    a.prism(polygon(0, 0, R, 8, math.pi / 8), 'z', -.02, .15, 'conc_hq', bevel=.006, inset=(.93, .93), role='shell')
    a.prism(polygon(0, 0, R + .018, 8, math.pi / 8), 'z', .15, .185, 'conc_hq2', bevel=.008, inset=(.96, .96), role='shell')   # roof slab overhang
    a.prism(polygon(0, -.02, .21, 8, math.pi / 8), 'z', .185, .205, 'earth', bevel=.004, inset=(.78, .74), role='detail')     # earth cover on the roof
    # 0.8.1 polish: the three sod squares on the roof read as bright green tiles in game; the earth cover stays plain
    for k in (-1, 0, 1):                                                                     # hooded embrasures, front three faces
        ang = k * math.tau / 8
        rr = R * math.cos(math.pi / 8)
        a.obox(math.sin(ang) * (rr - .005), math.cos(ang) * (rr - .005), .088, .118, .12, .03, ang, 'slit', bevel=0, role='detail')
        a.obox(math.sin(ang) * (rr + .012), math.cos(ang) * (rr + .012), .118, .132, .16, .04, ang, 'conc_hq2', bevel=.003, role='detail')   # visor
        for s in (-1, 1):                                                                    # splayed cheeks
            px = math.sin(ang) * (rr + .01) + math.cos(ang) * s * .07; py = math.cos(ang) * (rr + .01) - math.sin(ang) * s * .07
            a.obox(px, py, .08, .132, .014, .036, ang + s * .5, 'conc_hq', bevel=.002, role='detail')
    a.cyl((0, R - .01, .1), 'y', .008, .007, .06, 'gun', segs=6, bevel=0, role='detail')     # MG barrel in the centre slit
    # fb/defpass3 (2026-12-28: the defences must read apart from the command camera): MG barrels out of the flank slits too, soot
    # blown up the visors over every slit, a pale worn edge round the roof slab and disruptive paint on its top (the faces the
    # camera sees), so the bunker is a pale-rimmed, patterned pillbox from above and not a brown disc
    for k in (-1, 1):
        ang = k * math.tau / 8; rr = R * math.cos(math.pi / 8)
        a.cyl((math.sin(ang) * (rr - .01), math.cos(ang) * (rr - .01), .1), (math.sin(ang), math.cos(ang), 0), .008, .007, .06, 'gun', segs=6, bevel=0, role='detail')
    for k in (-1, 0, 1):
        ang = k * math.tau / 8; rr = R * math.cos(math.pi / 8) + .0335
        a.obox(math.sin(ang) * rr, math.cos(ang) * rr, .118, .1335, .1, .002, ang, 'soot', bevel=0, role='detail')
    a.prism(polygon(0, 0, R + .02, 8, math.pi / 8), 'z', .181, .1862, 'conc_edge', bevel=.003, inset=(.97, .97), role='shell')
    _pt = _dk_random.Random(33)
    for k in range(8):
        ang = k * math.tau / 8 + (_pt.random() - .5) * .3; rr = .245
        a.obox(math.sin(ang) * rr, math.cos(ang) * rr, .1862, .1875, .07 + .04 * _pt.random(), .03 + .015 * _pt.random(), ang + math.pi / 2, 'olive2' if k % 2 else 'camo_brown', bevel=0, role='detail')
    for k in (-2, 2, 3, -3):                                                                 # small pistol ports on the flanks and rear
        ang = k * math.tau / 8
        a.obox(math.sin(ang) * (R * .925 - .004), math.cos(ang) * (R * .925 - .004), .1, .113, .04, .02, ang, 'slit', bevel=0, role='detail')
    # roof kit: periscope, vent with a cap, a few sandbags and a scrap of net
    a.cyl((.07, -.04, .2), 'z', .009, .009, .04, 'gun', segs=6, bevel=0, role='detail')
    a.box((.07, -.034, .238), (.02, .014, .01), 'gun', bevel=.001, role='detail')
    a.cyl((-.09, -.07, .2), 'z', .011, .011, .035, 'rust', segs=8, bevel=0, role='detail')
    a.cyl((-.09, -.07, .235), 'z', .018, .018, .005, 'rust', segs=8, bevel=0, role='detail')
    dk_bag_run(a, dk_arc(.235, -.9, .9, 5), rows=1, z0=.185, seed=31)
    # fb/defpass2 (2026-12-28, user: the defences need a clear upgrade that reads from the command camera): a cast observation
    # cupola on the roof (a domed steel-capped drum with a vision slit and a hood), a thick concrete collar round its foot,
    # and disruptive camouflage paint over the casemate's faces and the roof slab's edge, so the bunker stands up from the
    # ground as a pillbox and not a grey disc
    cx, cy = -.02, .035
    a.cyl((cx, cy, .2), 'z', .1, .092, .022, 'conc_hq2', segs=14, bevel=.004, role='shell')                     # collar
    a.cyl((cx, cy, .222), 'z', .074, .07, .05, 'conc_hq', segs=14, bevel=.003, role='shell')                    # drum
    a.lathe([(.07, 0), (.074, .006), (.062, .024), (.036, .038), (0, .043)], 'z', 'gun', segs=14, center=(cx, cy, .272), role='detail')   # steel cap
    a.obox(cx, cy + .066, .244, .257, .07, .02, 0, 'slit', bevel=0, role='detail')                              # vision slit
    a.obox(cx, cy + .074, .257, .265, .09, .03, 0, 'conc_hq2', bevel=.002, role='detail')                       # its hood
    _cam = _dk_random.Random(77)
    for k in range(8):
        if k == 4: continue                                                                     # the rear face (the door)
        ang = k * math.tau / 8
        rr = R * math.cos(math.pi / 8) + .003
        for j in range(2):
            u = (j - .5) * .09 + (_cam.random() - .5) * .04; w = .09 + .06 * _cam.random(); z0 = .03 + .03 * _cam.random() + j * .03
            px = math.sin(ang) * rr + math.cos(ang) * u; py = math.cos(ang) * rr - math.sin(ang) * u
            a.obox(px, py, z0, min(.148, z0 + .05 + .04 * _cam.random()), w, .006, ang, 'olive2' if (k + j) % 2 else 'camo_brown', bevel=0, role='detail')
        # the slab edge above: a patch on every other face
        if k % 2 == 0:
            rs = (R + .018) * math.cos(math.pi / 8) + .003
            a.obox(math.sin(ang) * rs, math.cos(ang) * rs, .152, .186, .08 + .04 * _cam.random(), .004, ang, 'olive2', bevel=0, role='detail')
    # rear entrance: steps down a sandbagged trench to a steel door
    a.box((0, -.34, -.005), (.08, .18, .012), 'earth', bevel=0, role='ground')
    for s in (-1, 1): dk_bag_run(a, [(s * .055, -.25), (s * .055, -.43)], rows=3, z0=.0, seed=40 + s)
    a.obox(0, -R * .925 - .002, .0, .1, .06, .012, 0, 'door', bevel=.002, role='detail')
    a.box((0, -R * .925 - .006, .105), (.08, .012, .012), 'conc_hq2', bevel=.001, role='detail')
    dk_plate(a, 0, R * .925 + .03, .158, post=False)
    a.wall(0, 0, .5, .5); a.wall(0, 0, .5, .5, math.pi / 4)
    a.mark(.02, -.15, .204, .05, .004, .05)   # fb/defpass2: behind the cupola
    a.blast_override = {1: [_B((.16, .14, .19), .09)],
                        2: [_B((.16, .14, .19), .13), _B((-.2, .05, .12), .1), _B((.02, .22, .1), .07)]}

    def ruin(b):
        # the roof slab cracked in two and dropped into the casemate, a breach on the front-right
        b.new_pid(); b.slab(.05, .04, .13, .3, .22, .035, .35, .4, 'conc_hq2~1')
        b.new_pid(); b.slab(-.1, -.06, .1, .2, .24, .035, -.5, -.3, 'conc_hq2~2')
        b.new_pid(); b.heap(.2, .2, .11, .09, .05, ['conc_hq~1', 'rubble', 'earth~1'], 7)
        for k in range(4): b.column(-.18 + k * .1, .18 - (k % 2) * .3, .05, .16 + (k % 2) * .05, .5, k)
        dk_scorch(b, .0, .32, .12, .07)
    a.ruin_extra = ruin
    return finish(a)


# ------------------------------------------------------------------ 4. anti-armour emplacement (gun pit)
def d_at():
    a = Rec('Bld_turret', 'turret')
    a.keep_detail_bevels = True
    dk_berm(a, .245, .40, .085, segs=18, a0=-2.4, a1=2.4, seed=5)                             # fb/defpass2: a higher bank
    a.cyl((0, 0, -.02), 'z', .25, .25, .028, 'earth', segs=18, bevel=0, role='ground')           # pit floor
    a.cyl((0, 0, .006), 'z', .165, .165, .003, 'conc_d', segs=18, bevel=0, role='ground')        # fb/defpass2: a pale gun apron
    a.cyl((0, 0, .007), 'z', .115, .115, .004, 'timber', segs=14, bevel=0, role='ground')        # timber platform
    a.cyl((0, 0, .01), 'z', .1, .1, .014, 'gun', segs=16, bevel=0, role='ground')                 # turntable ring
    front = dk_arc(.235, -2.25, 2.25, 14)
    dk_bag_run(a, front, rows=3, seed=51)
    # fb/defpass2: a poured-concrete revetment inside the bags (it stands proud of them, coped), with ready-round niches
    dp2_revet(a, .198, -2.2, 2.2, .105, 12, .03, niches=(-1.1, 1.1), cap='conc_edge')   # fb/defpass3: a pale worn coping
    a.obox(0, .135, .0094, .0102, .1, .045, 0, 'soot', bevel=0, role='detail')                    # fb/defpass3: muzzle blast on the apron
    a.obox(0, -.24, -.01, .05, .085, .045, 0, 'conc_hq2', bevel=.004, role='shell')               # ready-ammunition locker
    a.obox(0, -.215, .0, .042, .05, .004, 0, 'door', bevel=0, role='detail')
    for k in range(-2, 3):                                                                   # dragon's teeth across the field of fire
        dk_tooth(a, k * .082, .395 - abs(k) * .028, .028 if k % 2 else .032)
    # rear: shell crates in a niche, spent casings, ammo boxes
    dk_crate(a, -.11, -.19, 0, .3); dk_crate(a, -.07, -.21, 0, .2); dk_crate(a, -.09, -.2, .026, .25)
    dk_ammo(a, .1, -.2, 0, -.4); dk_shells(a, .05, -.16, 4, 0)
    dk_casings(a, .07, .02, 7, 3, .08)
    dk_plate(a, 0, .30, .095)
    a.blast_override = {1: [_B((.18, .12, .05), .1)], 2: [_B((.18, .12, .05), .13), _B((-.2, .05, .05), .12), _B((0, -.25, .04), .1)]}

    def ruin(b):
        dk_gun_wreck(b, .02, .0, 2.4, .3, .013, .02, .25)
        dk_spill(b, .2, .1, 6, .06); dk_spill(b, -.18, .12, 5, .05)
        dk_scorch(b, 0, -.05, .15, .12)
    a.ruin_extra = ruin
    a.wall(0, 0, .52, .52)
    a.mount(0, 0, .024)
    return finish(a)


# ------------------------------------------------------------------ 5. AA battery: a SAM site
# fb/defpass3 (2026-12-28, user: "the AA should look more like a SAM site"; all AA fires small guided missiles): a revetted
# launch position. A horseshoe earth berm (sod on the crest, a sandbag lip on the inside), open at the rear; inside it the
# launcher's poured pad with a pale worn edge, painted bearing marks and the scorch of launches behind the launcher; at the
# rear, the fire-control shelter (a cabin on skids with its air-conditioner, antennas and camouflage paint on the roof), the
# search radar on its trailer (the client turns the array on its mast head, CityRenderer.UpgradeKit MountSearch: Blender
# (.17, -.30), top z .232), a generator, cable runs to the pad and a cradle of reload missiles. The launcher itself is the
# head (Def_aa_head1..3, se_sam). Contract kept: mount (0, 0, .054), the two collision squares, the front plate.
SAM_RADAR = (.17, -.30, .232)


def d_aa():
    a = Rec('Bld_aa_battery', 'aa_battery')
    a.keep_detail_bevels = True
    a.cyl((0, 0, -.02), 'z', .3, .3, .026, 'earth', segs=20, bevel=0, role='ground')                       # the floor
    dk_berm(a, .2, .345, .105, segs=20, a0=-2.5, a1=2.5, seed=6)                                          # the horseshoe berm
    dk_bag_run(a, dk_arc(.205, -2.35, 2.35, 16), rows=2, seed=61)                                         # a bag lip inside it
    dk_stakes(a, [(x * .94, y * .94) for (x, y) in dk_arc(.205, -2.3, 2.3, 10)], step=.09, h=.05)
    # the launcher's pad: an octagon of poured concrete, a pale worn edge, the turntable ring
    a.prism(polygon(0, 0, .155, 8, math.pi / 8), 'z', -.03, .04, 'conc_hq', bevel=.006, inset=(.97, .97), role='shell')
    a.prism(polygon(0, 0, .157, 8, math.pi / 8), 'z', .034, .042, 'conc_edge', bevel=.003, inset=(.95, .95), role='detail')
    a.prism(polygon(0, 0, .135, 8, math.pi / 8), 'z', .04, .0425, 'conc_d', bevel=0, role='detail')         # the worn floor
    a.cyl((0, 0, .04), 'z', .112, .112, .014, 'gun', segs=18, bevel=0, role='detail')
    for k in range(8):                                                                                     # bearing marks
        ang = k * math.tau / 8 + math.tau / 16
        a.obox(math.sin(ang) * .127, math.cos(ang) * .127, .0425, .0445, .006, .026, ang, 'hazard', bevel=0, role='detail')
    a.obox(0, -.125, .0426, .0438, .14, .05, 0, 'soot', bevel=0, role='detail')                            # launch scorch
    a.obox(.03, -.14, .0428, .044, .07, .03, .3, 'soot', bevel=0, role='detail')
    # the fire-control shelter: a cabin on skids, door and steps, air-conditioner, two whip antennas, camouflage on the roof
    cx, cy, cang = -.185, -.27, .35
    def C(u, v): return (cx + u * math.cos(cang) + v * math.sin(cang), cy - u * math.sin(cang) + v * math.cos(cang))
    for s in (-1, 1): a.obox(*C(s * .035, 0), -.005, .012, .012, .12, cang, 'gun', bevel=0, role='detail')   # skids
    a.obox(cx, cy, .012, .085, .085, .115, cang, 'olive', bevel=.004, role='shell')
    a.obox(cx, cy, .085, .092, .092, .122, cang, 'olive2', bevel=.002, role='detail')
    for (u, v, w, d, key) in ((-.02, .03, .05, .04, 'sandpaint'), (.022, -.025, .04, .05, 'camo_brown'), (-.015, -.035, .03, .03, 'sandpaint')):
        a.obox(*C(u, v), .092, .0935, w, d, cang + .3, key, bevel=0, role='detail')
    a.obox(*C(.0435, -.01), .012, .07, .003, .03, cang, 'door', bevel=0, role='detail')
    a.obox(*C(.06, -.01), -.005, .012, .02, .03, cang, 'conc_d', bevel=.001, role='detail')                # the step
    a.obox(*C(-.044, .02), .03, .06, .012, .04, cang, 'gun', bevel=.002, role='detail')                    # air-conditioner
    a.obox(*C(-.0505, .02), .034, .056, .002, .032, cang, 'slit', bevel=0, role='detail')
    for (u, v) in ((-.03, -.05), (.03, .05)): a.beam((*C(u, v), .092), (*C(u, v), .19), .0015, 'gun', segs=3, role='detail')
    a.mark(*C(0, .02), .0935, .05, .004, .05)
    # the search radar on its trailer: bed, wheels, outriggers, the mast and its rotator (the array turns on the client)
    rx, ry, rz = SAM_RADAR
    a.obox(rx, ry, .018, .04, .07, .12, -.2, 'olive', bevel=.003, role='shell')
    for sd in (-1, 1):                                                                                     # wheels, outriggers
        a.cyl((rx + sd * .036 - .006, ry - .025, .014), 'x', .014, .014, .012, 'rubber', segs=10, bevel=0, role='detail')
        a.beam((rx + sd * .03, ry + .035, .02), (rx + sd * .05, ry + .045, -.005), .003, 'gun', segs=4, role='detail')
    a.obox(rx, ry + .055, .015, .025, .02, .05, -.2, 'gun', bevel=0, role='detail')                        # the drawbar
    a.box((rx, ry, .055), (.05, .05, .03), 'olive2', bevel=.003, role='detail')                            # the equipment box
    for s in (-1, 1): a.beam((rx + s * .014, ry, .07), (rx, ry, rz - .006), .0045, 'gun', segs=4, role='tall')
    a.beam((rx, ry + .014, .07), (rx, ry, rz - .006), .0035, 'gun', segs=4, role='detail')
    a.cyl((rx, ry, rz - .008), 'z', .012, .012, .008, 'lgrey2', segs=10, bevel=0, role='detail')            # the rotator
    # the generator, cable runs to the pad, a cradle of reload missiles
    a.obox(-.02, -.37, -.005, .04, .07, .045, .1, 'olive2', bevel=.003, role='detail')
    a.cyl((.005, -.385, .04), 'z', .004, .004, .02, 'gun', segs=5, bevel=0, role='detail')
    for (p, q) in (((-.14, -.24), (-.06, -.14)), ((.14, -.26), (.07, -.135)), ((-.02, -.35), (-.11, -.29))):
        a.beam((p[0], p[1], .004), (q[0], q[1], .006), .003, 'cable', segs=4, role='detail')
    for k in range(2):                                                                                     # reload rack
        y0 = -.205 + k * .028
        a.cyl((-.03, y0, .03), 'x', .0115, .0115, .16, 'missile', segs=10, bevel=0, role='detail')
        a.cyl((.13, y0, .03), 'x', .0115, .0016, .04, 'mnose', segs=10, bevel=0, role='detail')
        a.cyl((.08, y0, .03), 'x', .0121, .0121, .01, 'mband', segs=10, bevel=0, role='detail')
    for x in (-.01, .09): a.obox(x, -.19, -.005, .025, .012, .075, 0, 'olive2', bevel=.002, role='detail')
    dk_plate(a, 0, .36, .05, post=True)
    a.blast_override = {1: [_B((.2, .14, .06), .1)], 2: [_B((.2, .14, .06), .14), _B((-.18, -.27, .06), .11), _B((-.05, .25, .05), .08)]}

    def ruin(b):
        dk_gun_wreck(b, -.02, .02, .9, .2, .012, .05, -.1, .08)
        b.new_pid(); b.a.beam((rx, ry, .045), (rx - .25, ry + .17, .02), .005, 'gun~2', segs=4)               # the radar mast down
        b.new_pid(); b.a.cyl((.06, .09, .02), (.8, .5, -.1), .0115, .0115, .12, 'missile~2', segs=8, bevel=0)  # a missile thrown out
        b.new_pid(); b.heap(cx, cy, .08, .07, .05, ['olive~2', 'scorch', 'rubble2'], 6)                       # the shelter burnt out
        for (x, y) in ((.2, .12), (-.2, .14), (.05, .26)): dk_spill(b, x, y, 4, .05)
        dk_scorch(b, 0, 0, .17, .17)
    a.ruin_extra = ruin
    a.wall(0, 0, .56, .56); a.wall(0, 0, .56, .56, math.pi / 4)
    a.mount(0, 0, .054)
    return finish(a)


# ------------------------------------------------------------------ 6. perimeter turret (concrete gun tower)
def d_mg():
    a = Rec('Bld_city_turret', 'city_turret')
    a.keep_detail_bevels = True
    a.prism(polygon(0, 0, .17, 6, math.pi / 6), 'z', -.03, .012, 'conc_d', bevel=.004, role='ground')        # footing
    a.prism(polygon(0, 0, .155, 6, math.pi / 6), 'z', .0, .064, 'conc_hq', bevel=.006, inset=(.9, .9), role='shell')   # battered tower
    a.prism(polygon(0, 0, .143, 6, math.pi / 6), 'z', .064, .078, 'conc_hq2', bevel=.004, role='shell')    # cap ring
    a.cyl((0, 0, .074), 'z', .075, .075, .007, 'gun', segs=12, bevel=0, role='detail')                    # race ring
    for k in range(6):                                                                       # firing ports, rear door
        ang = k * math.tau / 6
        rr = .155 * math.cos(math.pi / 6) * .95
        if k == 3:
            a.obox(math.sin(ang) * rr, math.cos(ang) * rr, .0, .05, .045, .01, ang, 'door', bevel=.002, role='detail')
            continue
        a.obox(math.sin(ang) * (rr - .002), math.cos(ang) * (rr - .002), .034, .042, .04, .01, ang, 'slit', bevel=0, role='detail')
    dk_bag_run(a, dk_arc(.185, -2.55, 2.55, 10), rows=2, seed=71)                              # blast collar at the foot
    for k in range(5): a.box((-.115, -.07 + 0, .012 + k * .012), (.004, .022, .002), 'gun', bevel=0, role='detail')   # rungs
    # searchlight mast at the rear (was a code part)
    a.beam((0, -.19, 0), (0, -.19, .23), .0045, 'gun', segs=4, role='tall')
    a.cyl((0, -.19, .228), (0, .3, -.15), .016, .019, .026, 'olive', segs=10, bevel=0, role='detail')
    a.cyl((0, -.165, .216), (0, .3, -.15), .017, .017, .003, 'lamp', segs=10, bevel=0, role='glass')
    dk_plate(a, 0, .135, .045, post=False)
    a.blast_override = {1: [_B((.12, .08, .06), .07)], 2: [_B((.12, .08, .06), .1), _B((-.1, -.1, .07), .09)]}

    def ruin(b):
        b.new_pid(); b.heap(.02, .02, .13, .12, .05, ['conc_hq~1', 'rubble', 'conc_hq~2'], 8)
        b.new_pid(); b.a.beam((0, -.19, .01), (.15, -.05, .015), .005, 'gun~2', segs=4)
        dk_spill(b, .13, .1, 4, .04); dk_scorch(b, 0, .05, .12, .1)
    a.ruin_extra = ruin
    a.wall(0, 0, .26, .26)
    a.mount(0, 0, .08)
    return finish(a)



# ------------------------------------------------------------------ 6b. perimeter turret, fb/turrets (2026-12-26)
# The user: "improve the turret designs, they don't really match the game's design ... these turrets should connect with
# the base and colors and themes naturally". The perimeter turret is a piece of the base now, not a field work: a
# chamfered pad of the same apron concrete as the base yard (flush with it, a precast kerb round it), a battered
# octagonal drum of the headquarters' cast concrete with four buttresses and a steel race ring, ready-use lockers and
# a floodlight like the base's lamp posts. No sandbags. Team colour only in the small front plate and the door mark.
# The head (tools/blender/build_turrets.py Def_pt_*) shows the path and level. Contract as city_turret: mount (0, 0, .08),
# the same collision square, the front plate. Drawn unless -perf-off turret2 (CityRenderer.StagedModels StagedKey).
TURRET2_PAD = [(-.205, -.245), (.205, -.245), (.245, -.205), (.245, .205), (.205, .245), (-.205, .245), (-.245, .205), (-.245, -.205)]


def d_mg2():
    a = Rec('Bld_city_turret2', 'city_turret2')
    a.keep_detail_bevels = True
    pad = TURRET2_PAD
    a.prism(pad, 'z', -.04, .003, 'apron', bevel=.002, role='ground')                                 # the pad, flush with the yard
    for k in range(8):                                                                                   # precast kerb round it
        (x0, y0), (x1, y1) = pad[k], pad[(k + 1) % 8]
        mx, my = (x0 + x1) / 2, (y0 + y1) / 2
        L = math.hypot(x1 - x0, y1 - y0); ang = math.atan2(x1 - x0, y1 - y0)
        n = math.hypot(mx, my); ix, iy = -mx / n * .008, -my / n * .008
        a.obox(mx + ix, my + iy, -.01, .011, .016, L + .004, ang, 'conc_hq2', bevel=.002, role='ground')
    for s in (-1, 1):                                                                                    # expansion joints
        a.box((s * .195, 0, .0034), (.09, .003, .001), 'conc_d', bevel=0, role='ground')
        a.box((0, s * .195, .0034), (.003, .09, .001), 'conc_d', bevel=0, role='ground')
    a.box((.165, .12, .0036), (.04, .03, .0012), 'grille', bevel=0, role='ground')                     # a drain grate
    # the emplacement: a battered octagonal drum, coping, race ring
    a.prism(polygon(0, 0, .148, 8, math.pi / 8), 'z', -.004, .058, 'conc_hq', bevel=.006, inset=(.9, .9), role='shell')
    a.prism(polygon(0, 0, .142, 8, math.pi / 8), 'z', .058, .07, 'conc_hq2', bevel=.004, role='shell')
    a.prism(polygon(0, 0, .143, 8, math.pi / 8), 'z', .0675, .0706, 'conc_edge', bevel=.002, inset=(.98, .98), role='detail')   # fb/defpass3: worn edge
    for k in range(16):                                                                                  # fb/defpass3: a hazard ring round the race
        ang = (k + .5) * math.tau / 16
        a.obox(math.sin(ang) * .108, math.cos(ang) * .108, .0706, .0716, .036, .022, ang + math.pi / 2, 'hazard' if k % 2 else 'gun', bevel=0, role='detail')
    a.cyl((0, 0, .07), 'z', .088, .086, .01, 'gun', segs=18, bevel=0, role='detail')
    for k in range(4):                                                                                   # buttresses on the diagonals
        ang = math.pi / 4 + k * math.pi / 2
        r = .138
        a.prism([(math.sin(ang) * r + u * math.cos(ang) + v * math.sin(ang), math.cos(ang) * r - u * math.sin(ang) + v * math.cos(ang))
                 for (u, v) in ((-.022, -.026), (.022, -.026), (.016, .03), (-.016, .03))], 'z', -.004, .046, 'conc_hq2', bevel=.003, role='shell')
    # steel fittings: the rear door, an ammunition hatch, rungs up the side, the lifting eyes on the coping
    rr = .148 * math.cos(math.pi / 8)
    a.obox(0, -rr * .94, .004, .05, .05, .01, 0, 'door', bevel=.002, role='detail')
    a.obox(0, -rr * .94 - .004, .05, .056, .056, .006, 0, 'conc_hq2', bevel=0, role='detail')         # lintel
    a.obox(-rr * .67, rr * .67, .02, .04, .03, .008, math.pi / 4, 'door', bevel=.001, role='detail')   # ammunition hatch
    for k in range(4): a.box((rr * .97, -.03, .012 + k * .012), (.004, .022, .002), 'gun', bevel=0, role='detail')
    for k in range(4):
        ang = k * math.pi / 2
        a.cyl((math.sin(ang) * .118, math.cos(ang) * .118, .07), 'z', .005, .005, .006, 'gun', segs=6, bevel=0, role='detail')
    # ready-use lockers at the rear corners of the pad, a cable trunk to the drum
    for s in (-1, 1):
        a.obox(s * .17, -.175, .003, .036, .05, .034, s * .2, 'olive', bevel=.003, role='detail')
        a.obox(s * .17, -.175, .036, .04, .052, .036, s * .2, 'olive2', bevel=0, role='detail')
        a.box((s * .17, -.157, .022), (.012, .002, .006), 'hazard', bevel=0, role='detail')
    a.box((.0, -.19, .006), (.02, .07, .006), 'gun', bevel=0, role='detail')
    # floodlight at the right rear corner, the base's lamp-post style
    a.beam((.2, -.2, 0), (.2, -.2, .19), .0042, 'gun', segs=6, role='tall')
    a.box((.2, -.2, .004), (.022, .022, .008), 'conc_hq2', bevel=.002, role='detail')
    a.cyl((.2, -.188, .186), (0, .35, -.12), .013, .016, .022, 'gun', segs=10, bevel=0, role='detail')
    a.cyl((.2, -.168, .18), (0, .35, -.12), .014, .014, .003, 'lamp', segs=10, bevel=0, role='glass')
    # the team's marks: the front plate (rank bars, CityRenderer AuthoredDefense) and a painted stripe over the door
    a.box((0, rr * .95, .034), (.07, .006, .03), 'conc_hq2', bevel=.002, role='detail')
    a.plate(0, rr * .95 + .004, .034)
    a.mark(0, -rr * .94 - .007, .062, .05, .01, .004)
    a.blast_override = {1: [_B((.1, .09, .05), .07)], 2: [_B((.1, .09, .05), .1), _B((-.09, -.08, .06), .09)]}

    def ruin(b):
        b.new_pid(); b.heap(.02, .02, .14, .12, .045, ['conc_hq~1', 'rubble', 'conc_hq~2'], 9)
        b.new_pid(); b.a.beam((.2, -.2, .01), (.05, -.1, .016), .0045, 'gun~2', segs=4)
        dk_scorch(b, 0, .03, .13, .11)
    a.ruin_extra = ruin
    a.wall(0, 0, .26, .26)
    a.mount(0, 0, .08)
    return finish(a)

# ------------------------------------------------------------------ 7. outpost (fort): a forward mini-base in three tiers
# outpost agent 0.8.1 (user: "improve the outpost designs since they are supposed to be mini-bases"). The outpost's
# level is its tier; each tier is its own model (Bld_fort = tier 1, Bld_fort_t2, Bld_fort_t3), drawn by the client by
# level (CityRenderer.StagedModels StagedKey). Every tier keeps the same contract: the five rampart walls and the
# command post's two walls (collision), the mount (.19, the casemate head), the front plate, the roof mark and the flag;
# the client reads them from the tier-1 layout ("fort"), so they must not move between tiers.
# Layout, Blender frame (the client mirrors x): the hexagon's faces point to bearings 0, 60 .. 300 (0 = +Y). The server
# lays plot facilities at map bearings 0 / 120 / 240, which are Blender bearings 0 / 240 / 120: the gate (face 240)
# opens toward the second plot, and the faces at 60, 180 and 300 look onto free ground between the plots, where the
# vehicle bay, the supply dump and the wire go. The client draws the yard, a ring track at r ~.7 and the lanes out to
# the plots (CityRenderer.BasePresentation OutpostYard).
#   tier 1  forward outpost: earth banks faced with low HESCO cells, sandbagged MG pits at the corners, a half-buried
#           command post, a bell tent, a jeep, a whip antenna, a boom gate, wire on the free faces
#   tier 2  fortified: taller HESCO, concrete drum bastions, a buttressed command post with a blast porch, a Nissen
#           billet, a gate watchtower, a lattice comms mast, a supply dump and a vehicle bay outside the walls
#   tier 3  stronghold: bastions roofed as casemates, a radio annex, the radar mast (the client spins its array on
#           top, CityRenderer.UpgradeKit MountMast), a generator, concrete gate pillars and T-walls, floodlights
FORT_R = .47
FORT_MAST = (.14, .2425)   # the comms / radar mast foot (bearing 30, r .28); UpgradeKit puts the radar array on its top
FORT_MAST_H = (0., .36, .50)


def _fpolar(r, deg): return (math.sin(math.radians(deg)) * r, math.cos(math.radians(deg)) * r)


def _fort_face(k):
    """Face k of the rampart hexagon (its outward bearing is 60k + 60 degrees): midpoint, outward normal, heading, length."""
    outer = polygon(0, 0, FORT_R, 6, math.pi / 6)
    (x0, y0), (x1, y1) = outer[k], outer[(k + 1) % 6]
    mx, my = (x0 + x1) / 2, (y0 + y1) / 2
    n = math.hypot(mx, my)
    return mx, my, mx / n, my / n, math.atan2(x1 - x0, y1 - y0), math.hypot(x1 - x0, y1 - y0)


def _fort_mg(a, x, y, yaw):
    """A machine gun on a tripod, its barrel along yaw."""
    s, c = math.sin(yaw), math.cos(yaw)
    for k in range(3):
        g = yaw + math.pi + (k - 1) * 1.1
        a.beam((x + math.sin(g) * .022, y + math.cos(g) * .022, 0), (x, y, .038), .0022, 'gun', segs=3, role='detail')
    a.obox(x, y, .036, .05, .011, .034, yaw, 'gun', bevel=0, role='detail')
    a.beam((x + s * .015, y + c * .015, .045), (x + s * .065, y + c * .065, .046), .0026, 'gun', segs=4, role='detail')


def _fort_tower(a, x, y, h=.30, yaw=0.):
    """A braced timber gate tower: four legs, a sandbagged cabin, a pitched tin roof, a searchlight."""
    for sx, sy in ((-1, -1), (1, -1), (1, 1), (-1, 1)):
        a.beam((x + sx * .06, y + sy * .06, 0), (x + sx * .042, y + sy * .042, h), .0065, 'timber', segs=4, role='tall')
    for z0 in (.03, .16):
        for (p, q) in (((-1, -1), (1, 1)), ((1, -1), (-1, 1))):
            a.beam((x + p[0] * .055, y + p[1] * .055, z0), (x + q[0] * .045, y + q[1] * .045, z0 + .12), .0025, 'timber', segs=3, role='detail')
    a.box((x, y, h + .005), (.11, .11, .01), 'timber', bevel=.002, role='shell')
    # artaudit 2026-12-23: the cabin parapet is two courses of small bags (was four sandbag-coloured slabs)
    sq = [(x - .05, y - .05), (x + .05, y - .05), (x + .05, y + .05), (x - .05, y + .05), (x - .05, y - .05)]
    dk_bag_run(a, sq, rows=2, z0=h + .01, seed=int(x * 1000) & 255, L=.034, W=.014, H=.018)
    for sx, sy in ((-1, -1), (1, -1), (1, 1), (-1, 1)):
        a.box((x + sx * .048, y + sy * .048, h + .07), (.006, .006, .08), 'timber', bevel=0, role='detail')
    a.prism([(x - .07, h + .105), (x + .07, h + .105), (x, h + .145)], 'y', y - .07, y + .07, 'roofm', bevel=.002, role='detail')
    a.box((x + .03, y + .055, h + .07), (.022, .02, .018), 'dark', bevel=0, role='detail')            # searchlight
    a.box((x + .03, y + .066, h + .07), (.016, .003, .013), 'lamp', bevel=0, role='detail')


def _fort_boom(a, px, py, along, up=.95):
    """A boom barrier pivoted on a post, raised up (painted bands, muted)."""
    a.box((px, py, .03), (.018, .018, .06), 'conc_d', bevel=.002, role='detail')
    L = .15; tx, ty = math.sin(along), math.cos(along)
    for k in range(4):
        t0, t1 = k / 4, (k + 1) / 4
        p0 = (px + tx * L * t0 * math.cos(up), py + ty * L * t0 * math.cos(up), .06 + L * t0 * math.sin(up))
        p1 = (px + tx * L * t1 * math.cos(up), py + ty * L * t1 * math.cos(up), .06 + L * t1 * math.sin(up))
        a.beam(p0, p1, .004, 'hazard' if k % 2 == 0 else 'white', segs=4, role='detail')


def _fort_twall(a, x, y, ang):
    """A concrete T-wall section: footing and a tall slab."""
    a.obox(x, y, 0, .02, .05, .03, ang, 'conc_d', bevel=0, role='shell')
    a.obox(x, y, .02, .13, .05, .011, ang, 'conc_d', bevel=.0015, role='shell')


def _fort_tent(a, x, y, yaw, w=.09, d=.12):
    """A canvas bell tent on a timber floor."""
    a.obox(x, y, 0, .006, w + .02, d + .02, yaw, 'timber', bevel=0, role='detail')
    a.prism(polygon(x, y, max(w, d) * .55, 8, math.pi / 8), 'z', .006, .07, 'canvas', bevel=.003, inset=(.18, .18), role='shell')
    a.cyl((x, y, .07), 'z', .003, .003, .015, 'timber', segs=4, bevel=0, role='detail')

def d_fort(tier=1):
    name, t = ('Bld_fort', 'fort') if tier == 1 else ('Bld_fort_t%d' % tier, 'fort_t%d' % tier)
    a = Rec(name, t)
    a.keep_detail_bevels = True
    outer = polygon(0, 0, FORT_R, 6, math.pi / 6)
    gh = .085 if tier == 1 else .115                                                            # HESCO height
    # ---- ground: trodden earth inside the banks, a slab round the command post, a track from the gate
    a.prism(polygon(0, 0, .445, 6, math.pi / 6), 'z', -.02, .004, 'earth', bevel=0, role='ground')
    a.prism(polygon(0, 0, .255, 8, math.pi / 8), 'z', -.01, .007, 'conc_d' if tier == 1 else 'apron', bevel=0, role='ground')
    gx, gy, gnx, gny, gang, gL = _fort_face(3)
    head = math.atan2(gnx, gny)
    a.obox(gnx * .33, gny * .33, -.01, .0065, .12, .2, head, 'apron' if tier > 1 else 'earth', bevel=0, role='ground')
    # ---- ramparts: an outer earth bank with sod, HESCO cells on the inner face (steel mesh posts at the joints)
    for k in range(6):
        mx, my, nx, ny, ang, L = _fort_face(k)
        segs = [(-.43, .43)] if k != 3 else [(-.43, -.15), (.15, .43)]
        for (u0, u1) in segs:
            um = (u0 + u1) / 2 * L; ul = (u1 - u0) * L
            cx, cy = mx + math.sin(ang) * um, my + math.cos(ang) * um
            bank = .05 if tier == 1 else .065
            a.obox(cx + nx * .035, cy + ny * .035, -.02, bank, .1, ul, ang, 'earth', bevel=.014, role='shell')
            a.obox(cx + nx * .04, cy + ny * .04, bank, bank + .006, .06, ul * .96, ang, 'sod', bevel=.004, role='detail')
            nbox = max(2, int(ul / .085))
            for j in range(nbox):
                tt = (j + .5) / nbox - .5
                hx, hy = cx - nx * .025 + math.sin(ang) * tt * ul, cy - ny * .025 + math.cos(ang) * tt * ul
                a.obox(hx, hy, -.01, gh, .058, ul / nbox * .96, ang, 'gabion', bevel=.007, role='shell')
                cap = 'conc_d' if tier == 3 else 'earth'
                a.obox(hx, hy, gh, gh + (.01 if tier == 3 else .007), .056 if tier == 3 else .048, ul / nbox * (.97 if tier == 3 else .8), ang, cap, bevel=0, role='detail')
    # ---- the gate
    for s in (-1, 1):
        px, py = gx + math.sin(gang) * s * .15 * gL, gy + math.cos(gang) * s * .15 * gL
        if tier < 3:
            a.box((px, py, .08), (.022, .022, .16), 'timber', bevel=.002, role='tall')
        else:
            a.box((px + gnx * .01, py + gny * .01, .09), (.045, .045, .18), 'conc_hq', bevel=.004, role='tall')
            a.box((px + gnx * .01, py + gny * .01, .185), (.05, .05, .012), 'conc_hq2', bevel=.002, role='detail')
            # a steel gate leaf, swung open against the inner face
            lx, ly = px - gnx * .05 - math.sin(gang) * s * .02, py - gny * .05 - math.cos(gang) * s * .02
            a.obox(lx, ly, .005, .1, .006, .06, head, 'door', bevel=0, role='detail')
    if tier < 3:
        px, py = gx - math.sin(gang) * .15 * gL + gnx * .015, gy - math.cos(gang) * .15 * gL + gny * .015
        _fort_boom(a, px, py, gang, .95)
    # a sandbagged sentry position and a chicane outside the gate
    ox, oy = gx + gnx * .1, gy + gny * .1
    sx_, sy_ = ox + math.sin(gang) * .13, oy + math.cos(gang) * .13
    dk_bag_run(a, dk_arc(.042, head - 2.2, head + 2.2, 4, sx_, sy_), rows=1, seed=60 + tier, L=.05)
    if tier < 3:
        cx_, cy_ = ox - math.sin(gang) * .1 + gnx * .03, oy - math.cos(gang) * .1 + gny * .03   # the chicane: a two-course bag wall
        dk_bag_run(a, [(cx_ - math.sin(gang) * .06, cy_ - math.cos(gang) * .06), (cx_ + math.sin(gang) * .06, cy_ + math.cos(gang) * .06)], rows=2, seed=70 + tier, L=.05)
    else:
        for j in range(3):
            _fort_twall(a, ox - math.sin(gang) * (.07 + j * .052) + gnx * .05, oy - math.cos(gang) * (.07 + j * .052) + gny * .05, gang)
    # ---- the corners: MG pits (tier 1), concrete drum bastions (2), roofed casemates (3)
    for k, (x, y) in enumerate(outer):
        ox, oy = x / FORT_R, y / FORT_R
        face = math.atan2(ox, oy)
        if tier == 1:
            a.prism(polygon(x, y, .07, 6, math.pi / 6), 'z', -.02, .03, 'earth', bevel=0, inset=(.8, .8), role='shell')
            dk_bag_run(a, dk_arc(.062, face - 1.5, face + 1.5, 4, x, y), rows=1, z0=.028, seed=80 + k, L=.05)
            if k in (0, 2, 4): _fort_mg(a, x - ox * .01, y - oy * .01 + 0, face)
        else:
            top = .14 if tier == 2 else .16
            a.prism(polygon(x, y, .078, 6, math.pi / 6), 'z', -.02, top, 'conc_hq', bevel=.006, inset=(.94, .94), role='shell')
            a.prism(polygon(x, y, .082, 6, math.pi / 6), 'z', top, top + .012, 'conc_hq2', bevel=0, role='detail')
            a.obox(x + ox * .07, y + oy * .07, top - .05, top - .036, .05, .01, face, 'slit', bevel=0, role='detail')
            a.obox(x + ox * .077, y + oy * .077, top - .034, top - .028, .06, .014, face, 'conc_hq2', bevel=0, role='detail')   # hood
            if tier == 3:
                # casemate roof: a low concrete cap with a cupola and bagged edges
                a.cyl((x, y, top + .012), 'z', .045, .04, .03, 'conc_hq2', segs=8, bevel=0, role='detail')
                a.cyl((x, y, top + .042), 'z', .028, .022, .018, 'gun', segs=8, bevel=0, role='detail')
                a.obox(x + ox * .03, y + oy * .03, top + .05, top + .056, .03, .006, face, 'slit', bevel=0, role='detail')
    # ---- the command post: a concrete blockhouse (walls and the head mount unchanged)
    a.prism(polygon(0, 0, .17, 8, math.pi / 8), 'z', 0, .17, 'conc_hq', bevel=.007, inset=(.95, .95), role='shell')
    a.prism(polygon(0, 0, .178, 8, math.pi / 8), 'z', .17, .19, 'conc_hq2', bevel=.004, role='shell')
    for k in range(8):
        ang = k * math.tau / 8
        a.obox(math.sin(ang) * .155, math.cos(ang) * .155, .1, .118, .07, .02, ang, 'slit', bevel=0, role='detail')
        if tier > 1:                                                                        # hooded slits, buttresses
            a.obox(math.sin(ang) * .17, math.cos(ang) * .17, .12, .128, .085, .02, ang, 'conc_hq2', bevel=0, role='detail')
            bang = ang + math.pi / 8
            a.prism([(math.sin(bang) * .16 + math.cos(bang) * u, math.cos(bang) * .16 - math.sin(bang) * u) for u in (-.016, .016)] +
                    [(math.sin(bang) * .215 + math.cos(bang) * u, math.cos(bang) * .215 - math.sin(bang) * u) for u in (.016, -.016)],
                    'z', 0, .07, 'conc_hq', bevel=.004, inset=(.6, .9), role='shell')
    a.obox(0, -.16, 0, .09, .05, .02, 0, 'door', bevel=.002, role='detail')
    if tier == 1:
        dk_berm(a, .175, .27, .08, grass=False, seed=7)                                                    # half buried in earth
        dk_bag_run(a, [(-.06, -.215), (.06, -.215)], rows=2, seed=31, L=.05)                 # blast wall before the door
    else:
        a.prism(polygon(0, 0, .19, 8, math.pi / 8), 'z', -.01, .035, 'conc_d', bevel=.004, inset=(.94, .94), role='shell')   # battered footing
        for s in (-1, 1): a.obox(s * .05, -.205, 0, .085, .012, .07, 0, 'conc_hq', bevel=.002, role='shell')              # blast porch
        a.obox(0, -.205, .085, .097, .115, .075, 0, 'conc_hq2', bevel=.002, role='detail')
    dk_plate(a, 0, .175, .145, post=False)
    # ---- inside the walls
    # the flag on a pole beside the gate track
    a.cyl((-.114, -.245, 0), 'z', .006, .0045, .5, 'gun', segs=6, bevel=0, role='tall')
    a.box((-.114, -.245, .006), (.03, .03, .012), 'conc_d', bevel=0, role='detail')
    # comms: a whip antenna (1), a lattice mast (2) or the radar mast (3; the client spins its array on the top)
    mx_, my_ = FORT_MAST
    if tier == 1:
        a.beam((mx_, my_, 0), (mx_, my_, .3), .003, 'gun', segs=4, role='tall')
        a.box((mx_ + .03, my_ - .02, .015), (.04, .028, .03), 'olive2', bevel=.003, role='detail')     # field radio set
        for k in range(3):
            g = k * math.tau / 3
            a.beam((mx_, my_, .2), (mx_ + math.sin(g) * .09, my_ + math.cos(g) * .09, 0), .0008, 'steel', segs=3, role='detail')
    else:
        h = FORT_MAST_H[tier - 1]
        a.box((mx_, my_, .006), (.06, .06, .012), 'conc_d', bevel=0, role='detail')
        lattice_mast(a, mx_, my_, 0, h, w=.045)
        if tier == 2:
            for k in (-1, 1): a.beam((mx_ + k * .012, my_, h * .7), (mx_ + k * .03, my_, h + .06), .0015, 'steel', segs=3)
            a.cyl((mx_, my_ + .012, h * .75), (0, 1, .4), .022, .006, .012, 'conc_hq2', segs=10, bevel=0, role='detail')   # small dish
        else:
            a.box((mx_, my_, h + .01), (.03, .03, .02), 'gun', bevel=0, role='detail')        # rotator (the array is the client's)
        for k in range(3):
            g = k * math.tau / 3 + .3
            a.beam((mx_, my_, h * .8), (mx_ + math.sin(g) * .14, my_ + math.cos(g) * .14, 0), .0009, 'steel', segs=3, role='detail')
    # the supply corner (bearings 110-160): crates, drums, a tent (1) or pallets under a net (2+)
    if tier == 1:
        _fort_tent(a, .2, -.2, math.radians(135))
        dk_crate(a, .27, -.06, 0, .3); dk_crate(a, .29, -.1, 0, .1); dk_crate(a, .28, -.08, .026, .2)
        dk_drum(a, .12, -.29); dk_drum(a, .15, -.3); dk_drum(a, .135, -.27, .045)
    else:
        pallet_stack(a, .27, -.12, 3, 'crate', True); pallet_stack(a, .25, -.2, 2, 'olive2')
        pallet_stack(a, .18, -.26, 2, 'crate'); drums(a, .11, -.3, 4)
        dk_net(a, .24, -.17, .1, .17, .16, math.radians(-40), seed=9)
        for (px, py) in ((.32, -.1), (.17, -.3)): a.beam((px, py, 0), (px, py, .095), .003, 'timber', segs=4, role='detail')
    # the front sector: a jeep (1, 2) or a generator by the radar mast (3)
    if tier < 3:
        pass   # fb/unitexit 2026-12-28: no jeep (user: decoration vehicles round buildings "look horrible")
    else:
        a.box((.04, .31, .02), (.07, .04, .04), 'olive', bevel=.004, role='detail')            # generator
        a.cyl((.02, .31, .04), 'z', .005, .005, .03, 'dark', segs=6, bevel=0, role='detail')
        dk_drum(a, -.03, .3)
    # the west sector: a bell tent (1) or a Nissen billet (2+); the gate tower (2+)
    if tier == 1:
        _fort_tent(a, -.28, .03, math.radians(-30), .08, .11)
        dk_ammo(a, -.2, -.05, 0, .4); dk_ammo(a, -.21, -.03, 0, .3); dk_jerry(a, -.17, .1, .5)
    else:
        nissen(a, 'y', -.06, .1, -.29, .085, .075, door=-1, windows_n=2)
        _fort_tower(a, -.2, -.3, .28)
    if tier == 3:
        # the radio annex on the command post's east side, whip antennas on its roof; floodlights on two bastions
        a.obox(.235, 0, 0, .11, .09, .1, math.pi / 2, 'conc_hq', bevel=.004, role='shell')
        a.obox(.235, 0, .11, .122, .1, .11, math.pi / 2, 'roof_tar', bevel=.002, role='detail')
        a.obox(.282, 0, .02, .085, .006, .03, math.pi / 2, 'door', bevel=0, role='detail')
        for k in (-1, 1): a.beam((.24, k * .03, .122), (.24, k * .03, .3), .0016, 'steel', segs=3, role='detail')
        for v in (1, 5):
            x, y = outer[v]
            floodlight(a, x * .82, y * .82, .3)
    # ---- outside the walls, on the free faces (bearings 60, 180, 300)
    def out(deg, r): return _fpolar(r, deg)
    if tier == 1:
        for deg in (60, 180, 300):
            mx, my, nx, ny, ang, L = _fort_face(deg // 60 - 1)
            ex, ey = mx + nx * .1, my + ny * .1
            dk_wire(a, ex - math.sin(ang) * .2, ey - math.cos(ang) * .2, ex + math.sin(ang) * .2, ey + math.cos(ang) * .2, r=.018, turns=5)
    else:
        # the back face keeps its wire; hedgehogs at its ends
        mx, my, nx, ny, ang, L = _fort_face(2)
        ex, ey = mx + nx * .1, my + ny * .1
        dk_wire(a, ex - math.sin(ang) * .22, ey - math.cos(ang) * .22, ex + math.sin(ang) * .22, ey + math.cos(ang) * .22, r=.018, turns=7)
        for s in (-1, 1): dk_hedgehog(a, ex + math.sin(ang) * s * .27, ey + math.cos(ang) * s * .27, .04, s)
        # the vehicle bay (bearing 300): a bagged revetment open to the ring track, a scout buggy under a net
        bx, by = out(300, .6)
        h3 = math.radians(300)
        rv = dk_arc(.085, h3 + math.pi - 1.5, h3 + math.pi + 1.5, 6, bx, by)
        dk_bag_run(a, rv, rows=2, seed=71, L=.045)
        # fb/unitexit 2026-12-28: the bay stands empty (a scout buggy stood in it)
        if tier == 3: dk_net(a, bx, by, .08, .16, .14, h3, seed=13)
        # the supply dump (bearing 60): fuel drums and ammunition on pallets
        sx2, sy2 = out(60, .58)
        pallet_stack(a, sx2 - .04, sy2 + .03, 2, 'olive2'); pallet_stack(a, sx2 + .03, sy2 - .03, 3, 'crate', True)
        drums(a, sx2 + .03, sy2 + .05, 4 if tier == 2 else 2, 'drum'); dk_jerry(a, sx2 - .07, sy2 - .02, .3)
        if tier == 3:
            a.cyl((sx2 - .06, sy2 - .08, 0), (math.cos(.5), -math.sin(.5), 0), .022, .022, .1, 'olive', segs=10, bevel=.002, role='detail')   # fuel tank
    # ---- contract records (identical on every tier; the client reads the tier-1 copies)
    for k in range(6):
        (x0, y0), (x1, y1) = outer[k], outer[(k + 1) % 6]
        ang = math.atan2(x1 - x0, y1 - y0)
        if k != 3: a.wall((x0 + x1) / 2, (y0 + y1) / 2, .07, math.hypot(x1 - x0, y1 - y0) * .86, ang)
    a.wall(0, 0, .34, .34); a.wall(0, 0, .34, .34, math.pi / 4)
    a.flag(-.114, -.245, .5)
    a.mark(0, 0, .192, .06, .004, .06)
    a.mount(0, 0, .19)
    # ---- damage: the command post and a bastion first, then the post caves in and the mast goes
    a.blast_override = {1: [_B((.1, .1, .18), .1), _B(tuple(outer[1]) + (.1,), .09)],
                        2: [_B((.1, .1, .18), .15, .22, True), _B(tuple(outer[1]) + (.1,), .13), _B(tuple(outer[4]) + (.1,), .12),
                            _B((.22, -.16, .06), .1), _B((FORT_MAST[0], FORT_MAST[1], .25), .08)]}

    def ruin(b):
        b.new_pid(); b.heap(0, 0, .19, .17, .1, ['conc_hq~1', 'conc_hq~2', 'rubble', 'conc_hq2~1'], 12)
        if not b.lod:
            for k in range(3): b.slab(math.sin(k * 2.1) * .12, math.cos(k * 2.1) * .12, .08, .12, .1, .02, .5, k * 2.1, 'conc_hq2~1')
        for (x, y) in outer[::2]: dk_spill(b, x * .8, y * .8, 3, .05, ('gabion~2', 'earth~1', 'sandbag~2'))
        dk_gun_wreck(b, .12, -.05, 1.9, .26, .011, .06, .2)
        dk_scorch(b, -.2, -.05, .12, .1)
        if tier >= 2:   # the mast across the yard
            b.new_pid()
            for s in (-1, 1): b.a.beam((FORT_MAST[0] + s * .015, FORT_MAST[1], .01), (FORT_MAST[0] - .3 + s * .01, FORT_MAST[1] + .2, .02), .003, 'steel~2', segs=3)
    a.ruin_extra = ruin
    return finish(a)


# ------------------------------------------------------------------ 8. radar / sensor post
def d_sensor():
    a = Rec('Bld_sensor_post', 'sensor_post')
    a.keep_detail_bevels = True
    a.prism(polygon(0, 0, .2, 8, math.pi / 8), 'z', -.03, .012, 'conc_d', bevel=.004, role='ground')
    H = .55
    for sx, sy in ((-1, -1), (1, -1), (1, 1), (-1, 1)):                                     # tapered four-leg lattice
        a.beam((sx * .06, sy * .06, 0), (sx * .022, sy * .022, H), .0048, 'gun', segs=4, role='tall')
    for k in range(7):
        z = .02 + k * .075; s0 = .06 - .038 * z / H; s1 = .06 - .038 * (z + .075) / H
        for (p, q) in (((-1, -1), (1, -1)), ((1, -1), (1, 1)), ((1, 1), (-1, 1)), ((-1, 1), (-1, -1))):
            a.beam((p[0] * s0, p[1] * s0, z), (q[0] * s1, q[1] * s1, z + .075), .0017, 'gun', segs=3, role='detail')
    for (gx, gy) in ((.28, .2), (-.28, .2), (0, -.3)):                                      # guy wires to ground anchors
        a.beam((gx, gy, .0), (0, 0, H * .78), .0009, 'steel', segs=3, role='detail')
        a.box((gx, gy, .004), (.016, .016, .01), 'conc_d', bevel=0, role='detail')
    # head: a rotator, a slatted search-radar array and a small dish
    a.box((0, 0, H + .01), (.05, .05, .02), 'gun', bevel=.003, role='detail')
    a.cyl((0, 0, H + .02), 'z', .012, .012, .02, 'gun', segs=8, bevel=0, role='detail')
    a.box((0, .005, H + .06), (.2, .012, .045), 'olive', bevel=.002, role='detail')
    for k in range(5): a.box((-.08 + k * .04, .013, H + .06), (.004, .006, .05), 'gun', bevel=0, role='detail')
    a.lathe([(0, 0), (.035, .01), (.045, .022)], 'y', 'conc_hq2', segs=12, center=(.06, -.03, H + .035), role='detail')
    # equipment shelter, generator, cable reel, sandbag wall
    a.box((.11, -.08, .055), (.13, .1, .09), 'olive2', bevel=.005, role='shell')
    a.box((.11, -.08, .104), (.15, .12, .008), 'roofm', bevel=.002, role='detail')
    a.obox(.11, -.029, .0, .07, .03, .006, 0, 'door', bevel=0, role='detail')
    a.cyl((.11, -.08, .108), 'z', .006, .006, .05, 'gun', segs=6, bevel=0, role='detail')   # aerial stub
    a.box((-.13, -.1, .02), (.07, .045, .04), 'olive', bevel=.004, role='detail')            # generator
    a.cyl((-.155, -.1, .04), 'z', .005, .005, .03, 'rust', segs=6, bevel=0, role='detail')
    dk_drum(a, -.15, -.035); a.cyl((-.08, .12, .0), 'x', .02, .02, .02, 'timber', segs=10, bevel=0, role='detail')
    dk_bag_run(a, dk_arc(.2, .6, 2.6, 8), rows=2, seed=91)
    dk_plate(a, -.06, .16, .04)
    a.wall(.11, -.08, .13, .1)
    a.mount(0, 0, .57)

    def ruin(b):
        b.new_pid()
        for sx in (-1, 1): b.a.beam((sx * .04, 0, .01), (sx * .03 + .32, .25, .02), .0045, 'gun~2', segs=4)   # the fallen mast
        se_buildkit.rbox(b.a, (.3, .26, .02), (.2, .015, .05), (.2, 1.2, .6), 'olive~2')
        b.new_pid(); b.heap(.11, -.08, .08, .06, .04, ['olive~2', 'rubble2', 'roofm~2'], 5)
        dk_scorch(b, .0, .0, .13, .13)
    a.ruin_extra = ruin
    return finish(a)


# ------------------------------------------------------------------ 9. artillery emplacement
def d_artillery():
    a = Rec('Bld_artillery_post', 'artillery_post')
    a.keep_detail_bevels = True
    dk_berm(a, .315, .49, .1, segs=22, a0=-2.45, a1=2.45, seed=9)                               # fb/defpass2: a higher bank
    a.cyl((0, 0, -.02), 'z', .31, .31, .026, 'earth', segs=20, bevel=0, role='ground')
    a.cyl((0, 0, .005), 'z', .205, .205, .003, 'conc_d', segs=20, bevel=0, role='ground')     # fb/defpass2: a pale gun apron
    a.cyl((0, 0, .004), 'z', .15, .15, .005, 'timber', segs=16, bevel=0, role='ground')
    a.cyl((0, 0, .008), 'z', .13, .13, .01, 'gun', segs=16, bevel=0, role='ground')
    a.obox(0, .17, .0082, .009, .13, .06, 0, 'soot', bevel=0, role='detail')                      # fb/defpass3: muzzle blast on the apron
    front = dk_arc(.31, -2.35, 2.35, 18)
    dk_bag_run(a, front, rows=3, seed=101)
    # fb/defpass2: a plank revetment on posts inside the bags (it stands proud of them), shell niches either side of the gun
    dp2_revet(a, .287, -2.3, 2.3, .078, 16, .016, key='timber', cap='timber', posts=True, niches=(-1.25, 1.25))
    # ammunition bunker at the back under a net on poles
    a.prism([(-.13, -.38), (.13, -.38), (.11, -.25), (-.11, -.25)], 'z', -.02, .07, 'conc_hq', bevel=.006, role='shell')
    a.box((0, -.315, .078), (.24, .14, .016), 'earth', bevel=.004, role='detail')
    a.obox(0, -.246, 0, .055, .06, .008, 0, 'door', bevel=0, role='detail')
    for sx in (-1, 1):
        for sy in (-.17, -.41):
            a.beam((sx * .17, sy, 0), (sx * .16, sy, .17), .0035, 'timber', segs=4, role='detail')
    dk_net(a, 0, -.29, .15, .38, .27, 0, seed=12, key='olive2')
    # shell stacks, cartridge cases, crates
    for k in range(3): dk_shells(a, -.2 + k * .025, -.16 + (k % 2) * .012, 3, 0, .006, .042)
    dk_crate(a, .16, -.2, 0, .4, .05, .03); dk_crate(a, .2, -.17, 0, .6, .05, .03)
    dk_casings(a, .05, .05, 6, 9, .12)
    dk_plate(a, 0, .37, .11)
    a.blast_override = {1: [_B((.25, .2, .05), .12)], 2: [_B((.25, .2, .05), .16), _B((-.28, .1, .05), .14), _B((0, -.3, .06), .12, .16, True)]}

    def ruin(b):
        dk_gun_wreck(b, 0, .02, .6, .4, .02, .03, .3, .16)
        b.new_pid(); b.heap(0, -.31, .14, .08, .06, ['conc_hq~1', 'earth~1', 'rubble'], 7)
        for (x, y) in ((.25, .18), (-.27, .12), (.0, .32)): dk_spill(b, x, y, 5, .05)
        dk_scorch(b, 0, -.05, .2, .18)
    a.ruin_extra = ruin
    a.wall(0, -.3, .24, .12)
    a.mount(0, 0, .02)
    return finish(a)


# ------------------------------------------------------------------ 10. forward repair station
def d_repair():
    a = Rec('Bld_repair_point', 'repair_point')
    a.keep_detail_bevels = True
    a.prism([(-.26, -.22), (.26, -.22), (.26, .22), (-.26, .22)], 'z', -.03, .012, 'apron', bevel=.006, role='ground')
    a.box((0, .04, .0125), (.1, .26, .002), 'slit', bevel=0, role='ground')                     # inspection pit
    for s in (-1, 1): a.box((s * .058, .04, .013), (.012, .27, .003), 'conc_d', bevel=0, role='ground')
    for k in range(5): a.box((-.2 + k * .1, .21, .0128), (.045, .016, .0015), 'hazard', bevel=0, role='ground')   # worn stripes
    # portal gantry: two braced steel frames and a hoist beam across (rust-streaked olive)
    for s in (-1, 1):
        for y in (-.13, .17):
            a.box((s * .19, y, .0), (.03, .03, .02), 'conc_d', bevel=.002, role='ground')
            a.beam((s * .19, y, .01), (s * .19, y, .29), .0075, 'olive', segs=4, role='tall')
        a.beam((s * .19, -.13, .29), (s * .19, .17, .29), .008, 'olive', segs=4, role='shell')
        a.beam((s * .19, -.13, .05), (s * .19, .17, .22), .0035, 'olive', segs=4, role='detail')
    a.box((0, .02, .3), (.42, .026, .03), 'olive', bevel=.003, role='shell')
    a.box((.04, .02, .27), (.04, .036, .03), 'gun', bevel=.003, role='detail')                    # trolley and chain hoist
    a.beam((.04, .02, .255), (.04, .02, .14), .0014, 'steel', segs=3, role='detail')
    a.box((.04, .02, .135), (.022, .016, .016), 'hazard', bevel=.002, role='detail')
    # tool shed, workbench, tyres, drums, spare road wheels
    a.box((-.19, -.175, .05), (.11, .07, .1), 'roofm', bevel=.004, role='shell')
    a.box((-.19, -.175, .104), (.125, .085, .008), 'rust', bevel=.002, role='detail')
    a.box((-.06, -.19, .025), (.08, .03, .05), 'timber', bevel=.002, role='detail')
    for k in range(3): a.cyl((.22, -.17 + k * .0, .004 + k * .012), 'z', .022, .022, .011, 'rubber', segs=12, bevel=0, role='detail')
    dk_drum(a, .21, -.08); dk_drum(a, .235, -.05); dk_jerry(a, .17, -.18, .4); dk_jerry(a, .155, -.19, .5)
    for k in range(2): a.cyl((-.235, .05 + k * .05, .03), 'x', .025, .025, .012, 'gun', segs=10, bevel=0, role='detail')
    dk_crate(a, .12, -.19, 0, .1)
    dk_plate(a, -.12, .222, .04)
    a.blast_override = {1: [_B((.2, .1, .28), .1)], 2: [_B((.2, .1, .28), .14), _B((-.2, -.15, .1), .12), _B((-.2, .12, .3), .1)]}

    def ruin(b):
        b.new_pid(); b.a.beam((-.2, .0, .02), (.22, .06, .1), .012, 'olive~2', segs=4)        # the hoist beam down across the pit
        b.a.beam((.19, .17, .0), (.17, .1, .12), .007, 'olive~2', segs=4)
        b.new_pid(); b.heap(-.19, -.17, .08, .06, .04, ['roofm~2', 'rubble2', 'timber~2'], 5)
        dk_scorch(b, .05, 0, .18, .14)
    a.ruin_extra = ruin
    a.wall(-.2, -.19, .09, .06)
    return finish(a)
