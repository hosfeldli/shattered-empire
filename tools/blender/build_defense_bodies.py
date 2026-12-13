# Shattered Empires — field-defence bodies (staged Bld_<key>_s0..s3), exec'd by build_buildings.py into its namespace
# (Rec, finish, polygon, se_buildkit, math are taken from there). Owner: defences art agent (2026-12-13).
#
# Stylised-realism field fortification (Company of Heroes 3 / Iron Harvest / Steel Division): weathered cast concrete,
# pillow-shaped sandbags laid in bond, timber revetments, piled earth with sod, steel obstacles, camouflage nets.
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
    def obox(self, cx, cy, z0, z1, w, d, ang, key, bevel=.004, role=None):
        s, c = math.sin(ang), math.cos(ang)
        self.a.prism([(cx + u * c + v * s, cy - u * s + v * c) for (u, v) in ((-w / 2, -d / 2), (w / 2, -d / 2), (w / 2, d / 2), (-w / 2, d / 2))], 'z', z0, z1, key, bevel=bevel)


# ------------------------------------------------------------------ kit
def dk_bag(a, x, y, z, ang, key='sandbag', L=.052, W=.032, H=.022, role=None):
    """One pillow-shaped sandbag (tapered top, rounded edges), lying along heading ang."""
    s, c = math.sin(ang), math.cos(ang)
    a.prism([(x + u * c + v * s, y - u * s + v * c) for (u, v) in ((-W / 2, -L / 2), (W / 2, -L / 2), (W / 2, L / 2), (-W / 2, L / 2))],
            'z', z, z + H, key, bevel=.0065, inset=(.84, .9), role=role)


def dk_bag_run(a, pts, rows=3, z0=0., seed=1, gap=None, L=.052, top_sag=True):
    """Sandbags in running bond along a polyline (pts), stretcher bags along the run; jittered like hand-laid work.
    gap = (t0, t1): a firing gap in the top row (fraction along the run)."""
    rnd = _dk_random.Random(seed)
    segs = []
    total = 0.
    for i in range(len(pts) - 1):
        l = math.hypot(pts[i + 1][0] - pts[i][0], pts[i + 1][1] - pts[i][1]); segs.append((total, l, i)); total += l
    def at(t):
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
            key = 'sandbag' if rnd.random() < .68 else 'sandbag2'
            z = z0 + row * .0195 + (rnd.random() - .5) * .002
            if top_sag and row == rows - 1: z -= .002
            dk_bag(a, x + (rnd.random() - .5) * .004, y + (rnd.random() - .5) * .004, z, ang + (rnd.random() - .5) * .14, key)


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
        a.obox(cx + math.sin(tm) * rm, cy + math.cos(tm) * rm, h * .55, h * .55 + .012, .03 + rnd.random() * .025, .022, tm + rnd.random(), 'grass', bevel=.004, role='detail')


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
        se_buildkit.rbox(a, (px, py, .008), (.05, .03, .016), ((r.random() - .5) * .5, (r.random() - .5) * .4, r.random() * 6.28), keys[k % len(keys)])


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
    for s in (-1, 1): dk_hedgehog(a, s * .245, .095, .046, s * .5)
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
        b.new_pid(); dk_hedgehog(_Raw(b.a), .2, .08, .044, 1.3)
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
    for (x, y) in ((-.08, -.1), (.1, .06), (-.02, .1)): a.obox(x, y, .2, .209, .05, .03, x * 9, 'grass', bevel=.004, role='detail')
    for k in (-1, 0, 1):                                                                     # hooded embrasures, front three faces
        ang = k * math.tau / 8
        rr = R * math.cos(math.pi / 8)
        a.obox(math.sin(ang) * (rr - .005), math.cos(ang) * (rr - .005), .088, .118, .12, .03, ang, 'slit', bevel=0, role='detail')
        a.obox(math.sin(ang) * (rr + .012), math.cos(ang) * (rr + .012), .118, .132, .16, .04, ang, 'conc_hq2', bevel=.003, role='detail')   # visor
        for s in (-1, 1):                                                                    # splayed cheeks
            px = math.sin(ang) * (rr + .01) + math.cos(ang) * s * .07; py = math.cos(ang) * (rr + .01) - math.sin(ang) * s * .07
            a.obox(px, py, .08, .132, .014, .036, ang + s * .5, 'conc_hq', bevel=.002, role='detail')
    a.cyl((0, R - .01, .1), 'y', .008, .007, .06, 'gun', segs=6, bevel=0, role='detail')     # MG barrel in the centre slit
    for k in (-2, 2, 3, -3):                                                                 # small pistol ports on the flanks and rear
        ang = k * math.tau / 8
        a.obox(math.sin(ang) * (R * .925 - .004), math.cos(ang) * (R * .925 - .004), .1, .113, .04, .02, ang, 'slit', bevel=0, role='detail')
    # roof kit: periscope, vent with a cap, a few sandbags and a scrap of net
    a.cyl((.07, -.04, .2), 'z', .009, .009, .04, 'gun', segs=6, bevel=0, role='detail')
    a.box((.07, -.034, .238), (.02, .014, .01), 'gun', bevel=.001, role='detail')
    a.cyl((-.09, -.07, .2), 'z', .011, .011, .035, 'rust', segs=8, bevel=0, role='detail')
    a.cyl((-.09, -.07, .235), 'z', .018, .018, .005, 'rust', segs=8, bevel=0, role='detail')
    dk_bag_run(a, dk_arc(.235, -.9, .9, 5), rows=1, z0=.185, seed=31)
    # rear entrance: steps down a sandbagged trench to a steel door
    a.box((0, -.34, -.005), (.08, .18, .012), 'earth', bevel=0, role='ground')
    for s in (-1, 1): dk_bag_run(a, [(s * .055, -.25), (s * .055, -.43)], rows=3, z0=.0, seed=40 + s)
    a.obox(0, -R * .925 - .002, .0, .1, .06, .012, 0, 'door', bevel=.002, role='detail')
    a.box((0, -R * .925 - .006, .105), (.08, .012, .012), 'conc_hq2', bevel=.001, role='detail')
    dk_plate(a, 0, R * .925 + .03, .158, post=False)
    a.wall(0, 0, .5, .5); a.wall(0, 0, .5, .5, math.pi / 4)
    a.mark(0, -.06, .204, .05, .004, .05)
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
    dk_berm(a, .245, .38, .06, segs=18, a0=-2.4, a1=2.4, seed=5)
    a.cyl((0, 0, -.02), 'z', .25, .25, .028, 'earth', segs=18, bevel=0, role='ground')           # pit floor
    a.cyl((0, 0, .006), 'z', .115, .115, .004, 'timber', segs=14, bevel=0, role='ground')        # timber platform
    a.cyl((0, 0, .01), 'z', .1, .1, .014, 'gun', segs=16, bevel=0, role='ground')                 # turntable ring
    front = dk_arc(.235, -2.25, 2.25, 14)
    dk_bag_run(a, front, rows=3, seed=51)
    dk_stakes(a, [(x * .9, y * .9) for (x, y) in front[2:-2]], step=.1, h=.06)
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


# ------------------------------------------------------------------ 5. AA battery
def d_aa():
    a = Rec('Bld_aa_battery', 'aa_battery')
    a.keep_detail_bevels = True
    a.prism(polygon(0, 0, .31, 8, math.pi / 8), 'z', -.03, .04, 'conc_hq', bevel=.006, inset=(.97, .97), role='shell')
    a.prism(polygon(0, 0, .2, 8, math.pi / 8), 'z', .04, .044, 'conc_d', bevel=0, role='detail')           # worn gun floor
    for k in range(8):                                                                       # parapet: 7 bagged faces, rear open
        if k == 4: continue
        a0 = k * math.tau / 8 + .1; a1 = (k + 1) * math.tau / 8 - .1
        dk_bag_run(a, dk_arc(.272, a0, a1, 3), rows=2, z0=.04, seed=60 + k)
    for k in range(3):                                                                       # ready racks of upright shells
        ang = math.pi + (k - 1) * .55
        x, y = math.sin(ang) * .2, math.cos(ang) * .2
        a.obox(x, y, .04, .07, .075, .03, ang, 'olive2', bevel=.002, role='detail')
        for j in range(4):
            u = (j - 1.5) * .016
            dk_shells(a, x + u * math.cos(ang), y - u * math.sin(ang), 1, .07, .005, .036)
    a.cyl((0, 0, .04), 'z', .11, .11, .014, 'gun', segs=16, bevel=0, role='detail')
    # fire-control post at the rear gap: a lattice mast with a small radar dish, a tripod rangefinder
    for s in (-1, 1): a.beam((s * .02, -.25, .04), (0, -.25, .4), .004, 'gun', segs=4, role='tall')
    a.beam((0, -.28, .04), (0, -.25, .4), .004, 'gun', segs=4, role='detail')
    for k in range(4): a.beam((-.018 + .002 * k, -.25, .08 + k * .08), (.016 - .002 * k, -.255, .12 + k * .08), .0015, 'gun', segs=3, role='detail')
    a.lathe([(0, 0), (.06, .012), (.075, .03)], 'z', 'conc_hq2', segs=14, center=(0, -.25, .38), role='detail')
    a.cyl((0, -.25, .4), (0, .5, 1), .004, .004, .05, 'gun', segs=4, bevel=0, role='detail')
    a.cyl((.14, -.2, .04), 'z', .004, .004, .07, 'gun', segs=4, bevel=0, role='detail')
    a.box((.14, -.2, .115), (.07, .012, .012), 'olive', bevel=.002, role='detail')
    dk_plate(a, 0, .3, .07, post=False)
    a.blast_override = {1: [_B((.2, .14, .06), .1)], 2: [_B((.2, .14, .06), .14), _B((-.18, -.12, .06), .13), _B((-.05, .25, .05), .08)]}

    def ruin(b):
        dk_gun_wreck(b, -.02, .02, .9, .22, .009, .05, -.1, .1)
        b.new_pid(); b.a.beam((0, -.25, .045), (.3, -.05, .05), .005, 'gun~2', segs=4)                  # the mast across the platform
        for (x, y) in ((.2, .12), (-.2, .14), (.05, .26)): dk_spill(b, x, y, 4, .05)
        dk_scorch(b, 0, 0, .16, .16)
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


# ------------------------------------------------------------------ 7. outpost (fort)
def d_fort():
    a = Rec('Bld_fort', 'fort')
    a.keep_detail_bevels = True
    outer = polygon(0, 0, .47, 6, math.pi / 6)
    a.cyl((0, 0, -.02), 'z', .43, .43, .024, 'earth', segs=6, bevel=0, role='ground')           # trodden yard
    for k in range(6):                                                                       # ramparts: earth bank faced with gabions
        (x0, y0), (x1, y1) = outer[k], outer[(k + 1) % 6]
        ang = math.atan2(x1 - x0, y1 - y0); L = math.hypot(x1 - x0, y1 - y0)
        mx, my = (x0 + x1) / 2, (y0 + y1) / 2
        nx, ny = mx / math.hypot(mx, my), my / math.hypot(mx, my)
        segs = [(-.43, .43)] if k != 3 else [(-.43, -.15), (.15, .43)]
        for (u0, u1) in segs:
            um = (u0 + u1) / 2 * L; ul = (u1 - u0) * L
            cx, cy = mx + math.sin(ang) * um, my + math.cos(ang) * um
            a.obox(cx + nx * .03, cy + ny * .03, -.02, .06, .1, ul, ang, 'earth', bevel=.012, role='shell')         # outer bank
            a.obox(cx + nx * .03, cy + ny * .03, .06, .068, .07, ul * .98, ang, 'grass', bevel=.004, role='detail')
            nbox = max(2, int(ul / .062))
            for j in range(nbox):                                                            # gabion row on the inner face
                t = (j + .5) / nbox - .5
                gx, gy = cx - nx * .025 + math.sin(ang) * t * ul, cy - ny * .025 + math.cos(ang) * t * ul
                a.obox(gx, gy, -.01, .1, .058, ul / nbox * .96, ang, 'gabion', bevel=.004, role='shell')
                a.obox(gx, gy, .1, .106, .05, ul / nbox * .8, ang, 'earth', bevel=0, role='detail')
        if k == 3:                                                                           # the gate: timber doors on posts, a chicane
            for s in (-1, 1):
                px, py = mx + math.sin(ang) * s * .15 * L, my + math.cos(ang) * s * .15 * L
                a.box((px, py, .07), (.024, .024, .16), 'timber', bevel=.002, role='tall')
                a.obox(mx + math.sin(ang) * s * .075 * L - nx * .02, my + math.cos(ang) * s * .075 * L - ny * .02, 0, .1, .012, .13 * L, ang + s * .5, 'timber', bevel=.002, role='shell')
            a.obox(mx - nx * .07, my - ny * .07, 0, .06, .03, .16, ang, 'sandbag', bevel=.006, role='detail')
    for k, (x, y) in enumerate(outer):                                                       # bastions: concrete drums, slits, bagged tops
        a.prism(polygon(x, y, .078, 6, math.pi / 6), 'z', -.02, .14, 'conc_hq', bevel=.006, inset=(.94, .94), role='shell')
        a.prism(polygon(x, y, .082, 6, math.pi / 6), 'z', .14, .152, 'conc_hq2', bevel=.003, role='detail')
        ox, oy = x / .47, y / .47
        a.obox(x + ox * .07, y + oy * .07, .09, .104, .05, .01, math.atan2(ox, oy), 'slit', bevel=0, role='detail')
        dk_bag_run(a, dk_arc(.06, math.atan2(ox, oy) - 1.3, math.atan2(ox, oy) + 1.3, 3, x, y), rows=1, z0=.152, seed=80 + k, L=.04)
    # blockhouse: two-level concrete, slits all round, a bagged roof edge round the gun position
    a.prism(polygon(0, 0, .17, 8, math.pi / 8), 'z', 0, .17, 'conc_hq', bevel=.007, inset=(.95, .95), role='shell')
    a.prism(polygon(0, 0, .175, 8, math.pi / 8), 'z', .17, .19, 'conc_hq2', bevel=.004, role='shell')
    for k in range(8):
        ang = k * math.tau / 8
        a.obox(math.sin(ang) * .155, math.cos(ang) * .155, .1, .118, .07, .02, ang, 'slit', bevel=0, role='detail')
    a.obox(0, -.155, 0, .09, .05, .02, 0, 'door', bevel=.002, role='detail')
    # yard kit: a supply tent, crates, drums, a parked jerrycan stack, the flagpole
    a.prism([(-.27, -.12), (-.13, -.12), (-.13, .02), (-.27, .02)], 'z', 0, .05, 'canvas', bevel=.004, role='shell')
    a.prism([(-.142, .05), (-.258, .05), (-.2, .085)], 'y', -.12, .02, 'tarp', bevel=.002, role='detail')
    dk_crate(a, .17, -.2, 0, .3); dk_crate(a, .21, -.19, 0, .1); dk_crate(a, .19, -.2, .026, .2)
    dk_drum(a, .22, .12); dk_drum(a, .25, .1); dk_drum(a, .235, .14, .045)
    a.cyl((-.22, -.14, 0), 'z', .007, .005, .5, 'gun', segs=6, bevel=0, role='tall')
    dk_plate(a, 0, .175, .145, post=False)
    for k in range(6):
        (x0, y0), (x1, y1) = outer[k], outer[(k + 1) % 6]
        ang = math.atan2(x1 - x0, y1 - y0)
        if k != 3: a.wall((x0 + x1) / 2, (y0 + y1) / 2, .07, math.hypot(x1 - x0, y1 - y0) * .86, ang)
    a.wall(0, 0, .34, .34); a.wall(0, 0, .34, .34, math.pi / 4)
    a.flag(-.22, -.14, .5)
    a.mark(0, 0, .192, .06, .004, .06)
    a.mount(0, 0, .19)
    a.blast_override = {1: [_B((.1, .1, .18), .1), _B(tuple(outer[1]) + (.1,), .09)],
                        2: [_B((.1, .1, .18), .15, .22, True), _B(tuple(outer[1]) + (.1,), .13), _B(tuple(outer[4]) + (.1,), .12), _B((.3, -.1, .06), .1)]}

    def ruin(b):
        b.new_pid(); b.heap(0, 0, .17, .16, .1, ['conc_hq~1', 'conc_hq~2', 'rubble', 'conc_hq2~1'], 14)
        if not b.lod:
            for k in range(3): b.slab(math.sin(k * 2.1) * .12, math.cos(k * 2.1) * .12, .08, .12, .1, .02, .5, k * 2.1, 'conc_hq2~1')
        for (x, y) in outer[::2]: dk_spill(b, x * .8, y * .8, 4, .05, ('gabion~2', 'earth~1', 'sandbag~2'))
        dk_gun_wreck(b, .12, -.05, 1.9, .26, .011, .06, .2)
        dk_scorch(b, -.2, -.05, .12, .1)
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
    dk_berm(a, .315, .47, .075, segs=22, a0=-2.45, a1=2.45, seed=9)
    a.cyl((0, 0, -.02), 'z', .31, .31, .026, 'earth', segs=20, bevel=0, role='ground')
    a.cyl((0, 0, .004), 'z', .15, .15, .005, 'timber', segs=16, bevel=0, role='ground')
    a.cyl((0, 0, .008), 'z', .13, .13, .01, 'gun', segs=16, bevel=0, role='ground')
    front = dk_arc(.31, -2.35, 2.35, 18)
    dk_bag_run(a, front, rows=3, seed=101)
    dk_stakes(a, [(x * .93, y * .93) for (x, y) in front[3:-3]], step=.11, h=.06)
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
