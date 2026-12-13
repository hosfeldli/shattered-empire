# Shattered Empires - trench and fieldworks detail kit (trenches agent, 2026-12-13).
#   headless:  powershell -File tools/blender/run-headless.ps1 tools/blender/build_fieldworks.py <Models dir>
#   live:      SE_OUT = r'...'; SE_PREVIEW = True; exec(open(r'.../build_fieldworks.py').read())
#
# Instanced pieces the trench renderer (Runtime/Battlefields/TrenchRenderer.cs) lays along its swept earthworks: the cut
# and banks stay one swept mesh per 8x8-hex group; everything a player recognises as a trench (sandbag courses, plank
# and corrugated-sheet revetment, duckboards, concertina wire, dugout entrances, MG nests, foxholes, spoil heaps and
# shell-blown wreckage) comes from these models, on the shared "Base" atlas layer (burlap, planks, corrugated sheet,
# rust, packed earth tiles; se_buildkit.BASE_ATLAS), with LOD1/LOD2 from se_lod.
#
# Frame: modelled at TEN times map scale (1 unit = 2.5 m; the renderer draws them at scale .1), origin at the bottom
# centre, +Y along the trench, +X across it (the renderer turns +X toward the side it needs), Z up.
#   Fw_bags      a parapet course: two rows of pillow bags in running bond, nominal length .82 (stretched to the bay)
#   Fw_planks    timber revetment: boards on round posts, .35 tall, 1.2 long (one fire bay); +X = the earth behind
#   Fw_sheet     corrugated-sheet revetment on steel pickets, same frame
#   Fw_duck      a duckboard: two stringers and slats, .36 wide, .6 long
#   Fw_wire      a concertina belt on screw pickets, 2.3 long
#   Fw_dugout    a dugout entrance for the rear wall: timber frame, dark doorway, gas curtain, bagged and sheeted roof
#                (+X = into the bank; the trench is at -X)
#   Fw_mgnest    an MG nest on the parapet: a bagged horseshoe open to the trench (-X), MG on its tripod facing +X
#   Fw_foxhole   a one-man pit with a spoil ring and bags on its front (+X)
#   Fw_spoil     a lumpy spoil heap, 1.0 long
#   Fw_debris    caved-in works: split boards, a snapped post, burst bags and earth clods
import bpy, bmesh, sys, os, math, random, importlib
HERE = os.path.dirname(os.path.abspath(__file__)) if '__file__' in globals() else r"D:/Projects/shattered_empires/tools/blender"
sys.path.insert(0, HERE)
import se_meshkit; importlib.reload(se_meshkit)
from se_meshkit import Asset, PAL, SHEET, FABRIC, PLAIN, SOIL, ARMOR, ROCK
import se_buildkit; importlib.reload(se_buildkit)

if 'SE_OUT' in globals(): OUT = SE_OUT
elif '--' in sys.argv: OUT = sys.argv[sys.argv.index('--') + 1]
else: OUT = os.path.join(os.getcwd(), 'out')
os.makedirs(OUT, exist_ok=True)
PREVIEW = bool(globals().get('SE_PREVIEW'))

# one palette with the defences and bases (base-art round 2 values): weathered burlap, grey-brown timber, rusty sheet
PAL.update({
    'sandbag': ((.66, .60, .46), FABRIC), 'sandbag2': ((.58, .53, .41), FABRIC), 'sandbag3': ((.52, .50, .42), FABRIC),
    'timber': ((.50, .40, .28), PLAIN), 'timber2': ((.42, .34, .24), PLAIN), 'timber3': ((.34, .28, .21), PLAIN),
    'earth': ((.42, .34, .25), SOIL), 'earth2': ((.33, .27, .20), SOIL), 'mud': ((.25, .20, .15), SOIL),
    'roofm': ((.50, .50, .46), SHEET), 'rust': ((.46, .32, .22), SHEET), 'gun': ((.24, .25, .24), ARMOR),
    'steel': ((.36, .36, .34), ARMOR), 'canvas': ((.46, .44, .33), FABRIC), 'slit': ((.05, .045, .04), PLAIN),
    'crate': ((.40, .42, .30), ARMOR), 'brass': ((.62, .50, .28), ARMOR),
})
# atlas rule: the Base layer's tiles, keyed by palette (slit / gun / brass stay flat)
ATLAS_KEYS = {'sandbag': (6, .14), 'sandbag2': (6, .14), 'sandbag3': (6, .14), 'timber': (7, .30), 'timber2': (7, .30),
              'timber3': (7, .30), 'earth': (10, .40), 'earth2': (10, .40), 'mud': (10, .40), 'roofm': (3, .26),
              'rust': (9, .30), 'canvas': (6, .20), 'crate': (5, .30)}
def fw_rule(key, surf, n):
    return ATLAS_KEYS.get(key.split('~')[0])
FW_ATLAS = ('Base', fw_rule)

built = []
def save(a, ao=.12):
    v, f = a.export(os.path.join(OUT, a.name + '.bytes'), ao_radius=ao, ao_rays=14, atlas=FW_ATLAS,
                    ground_ao=None)
    print('[se] %-14s %5d verts %5d tris' % (a.name, v, f))
    built.append(a)
    return a


def bag(a, x, y, z, ang, key='sandbag', L=.30, W=.20, H=.095, tilt=0.):
    """A pillow sandbag lying along heading ang (0 = +Y): tapered, chamfered top; tilt lifts one end."""
    s, c = math.sin(ang), math.cos(ang)
    pts = [(x + u * c + v * s, y - u * s + v * c) for (u, v) in ((-W / 2, -L / 2), (W / 2, -L / 2), (W / 2, L / 2), (-W / 2, L / 2))]
    a.prism(pts, 'z', z, z + H, key, bevel=.024, inset=(.80, .88))
    if tilt:
        # nudge the far end up (hand-laid, uneven)
        pass


def bag_course(a, y0, y1, rows, z0, x=0., seed=1, L=.30, W=.22, H=.088, skip=()):
    rnd = random.Random(seed)
    span = y1 - y0
    n = max(1, int(round(span / L)))
    for row in range(rows):
        off = .5 if row % 2 else 0.
        for k in range(n + 1):
            t = (k - off + .5) / n
            if t < -.02 or t > 1.02: continue
            if (row, k) in skip: continue
            y = y0 + min(max(t, L / 2 / span), 1 - L / 2 / span) * span
            key = rnd.choice(('sandbag', 'sandbag', 'sandbag2', 'sandbag3'))
            bag(a, x + (rnd.random() - .5) * .03, y + (rnd.random() - .5) * .02, z0 + row * H * .92 + (rnd.random() - .5) * .01,
                (rnd.random() - .5) * .12, key, L=L * (.94 + rnd.random() * .1), W=W, H=H)


# ------------------------------------------------------------------ strips
def fw_bags():
    a = Asset('Fw_bags')
    bag_course(a, -.41, .41, 2, 0., seed=3)
    save(a)


def fw_planks():
    a = Asset('Fw_planks')
    rnd = random.Random(11)
    H, L = .35, 1.2
    z = 0.
    k = 0
    while z < H - .02:
        h = .075 + rnd.random() * .02
        key = ('timber', 'timber2', 'timber3')[k % 3 if rnd.random() < .7 else rnd.randrange(3)]
        # boards butt at a random joint: two pieces per course
        j = (rnd.random() - .5) * .6
        for (y0, y1) in ((-L / 2, j - .006), (j + .006, L / 2)):
            a.box((.012 + rnd.random() * .008, (y0 + y1) / 2, z + h / 2), (.028, y1 - y0, h - .008), key, bevel=.006)
        z += h; k += 1
    for y in (-L / 2 + .05, 0., L / 2 - .05):
        a.cyl((-.02, y, -.04), 'z', .032, .028, H + .10, 'timber2', segs=7, bevel=0)
    # a wire tie and a stray plank leaning at the top
    a.box((-.005, L * .28, H + .01), (.02, .26, .05), 'timber3', bevel=.004)
    save(a)


def corrugated(a, x, y0, y1, z0, z1, key, pitch=.06, depth=.018):
    """A corrugated sheet in the Y-Z plane at x (ridges vertical), as a zig-zag prism along Z."""
    n = max(2, int((y1 - y0) / pitch))
    pts = []
    for i in range(n + 1):
        y = y0 + (y1 - y0) * i / n
        pts.append((x + (depth if i % 2 else 0.), y))
    back = [(px + .006, py) for (px, py) in reversed(pts)]
    a.prism(pts + back, 'z', z0, z1, key, bevel=0)


def fw_sheet():
    a = Asset('Fw_sheet')
    rnd = random.Random(5)
    H, L = .35, 1.2
    y = -L / 2
    i = 0
    while y < L / 2 - .05:
        w = .38 + rnd.random() * .1
        y1 = min(L / 2, y + w)
        key = 'rust' if rnd.random() < .35 else 'roofm'
        corrugated(a, .008 * (i % 2), y, y1 + .02, -.02 + rnd.random() * .02, H - rnd.random() * .03, key)
        y = y1; i += 1
    for yy in (-L / 2 + .06, L / 2 - .06):
        a.beam((-.015, yy, -.05), (-.02, yy, H + .06), .014, 'gun', segs=5)
    save(a)


def fw_duck():
    a = Asset('Fw_duck')
    rnd = random.Random(7)
    L, W = .6, .36
    for x in (-.11, .11):
        a.box((x, 0, .02), (.035, L, .04), 'timber3', bevel=.004)
    n = 7
    for k in range(n):
        if k == 4 and rnd.random() < 2: continue     # one slat gone
        y = -L / 2 + (k + .5) * L / n + (rnd.random() - .5) * .01
        a.box(((rnd.random() - .5) * .02, y, .048), (W * (.94 + rnd.random() * .08), .052, .018),
              rnd.choice(('timber', 'timber2')), bevel=.004)
    save(a)


def fw_wire():
    a = Asset('Fw_wire')
    L, r = 2.3, .19
    turns = 10
    steps = turns * (8 if se_meshkit.DETAIL[0] <= 0 else 4 if se_meshkit.DETAIL[0] == 1 else 3)
    prev = None
    for i in range(steps + 1):
        t = i / steps; th = t * turns * math.tau
        p = (math.cos(th) * r, -L / 2 + L * t, r + math.sin(th) * r * .9)
        if prev: a.beam(prev, p, .0075, 'steel', segs=3)
        prev = p
    for k in range(4):
        y = -L / 2 + .15 + k * (L - .3) / 3
        x = (-1) ** k * .12
        a.beam((x, y, -.05), (x * 1.1, y, .5), .014, 'gun', segs=4)
        a.box((x * 1.05, y, .45), (.035, .035, .012), 'gun', bevel=0)   # the picket's eye
    for z in (.18, .44):
        a.beam((.12, -L / 2 + .15, z), (-.12, L / 2 - .15, z + .02), .005, 'steel', segs=3)
    save(a, ao=.08)


# ------------------------------------------------------------------ set pieces
def fw_dugout():
    a = Asset('Fw_dugout')
    rnd = random.Random(21)
    W, H = .34, .30
    # the doorway: dark void set into the bank, the frame flush with the trench wall at x = 0
    a.box((.10, 0, H / 2 - .02), (.20, W, H + .04), 'slit', bevel=0)
    for y in (-W / 2 - .025, W / 2 + .025):
        a.box((.0, y, H / 2 - .03), (.05, .05, H + .08), 'timber2', bevel=.006)
    a.box((.0, 0, H + .03), (.07, W + .16, .06), 'timber3', bevel=.006)             # lintel
    a.box((-.02, -W * .18, H * .55), (.012, W * .62, H * .9), 'canvas', bevel=0)     # the gas curtain, half drawn
    # roof: a corrugated sheet over the entrance, bags weighing it down, earth over the top
    corrugated(a, 0, -W / 2 - .12, W / 2 + .12, H + .06, H + .062, 'rust')
    # (lay the sheet flat: a thin slab reads better from above)
    a.box((.14, 0, H + .075), (.34, W + .28, .02), 'roofm', bevel=0)
    bag_course(a, -W / 2 - .14, W / 2 + .14, 2, H + .085, x=.05, seed=4, L=.26, W=.20, H=.08)
    bag_course(a, -W / 2 - .14, W / 2 + .14, 1, H + .085, x=.25, seed=6, L=.26, W=.20, H=.08)
    # cheek walls of bags beside the frame, and a crate by the door
    for s in (-1, 1):
        for row in range(3):
            bag(a, -.02, s * (W / 2 + .19), row * .085, math.pi / 2 + (rnd.random() - .5) * .2, rnd.choice(('sandbag', 'sandbag2')), L=.24, W=.18, H=.085)
    a.box((-.16, W / 2 + .10, .06), (.14, .20, .12), 'crate', bevel=.008)
    save(a)


def mg(a, x, y, z, yaw=0.):
    """An MG on a low tripod, barrel along +X."""
    c, s = math.cos(yaw), math.sin(yaw)
    def R(px, py, pz): return (x + px * c - py * s, y + px * s + py * c, z + pz)
    a.beam(R(-.10, 0, .10), R(.34, 0, .12), .020, 'gun', segs=6)          # receiver + barrel
    a.box(R(-.04, 0, .12), (.20, .07, .07), 'gun', bevel=.006)
    a.beam(R(.08, 0, .12), R(.26, 0, .125), .032, 'gun', segs=7)          # jacket
    a.box(R(-.04, -.07, .10), (.10, .06, .07), 'crate', bevel=.006)        # ammo can
    for (px, py) in ((.12, .08), (.12, -.08), (-.16, 0)):
        a.beam(R(0, 0, .10), R(px, py, 0), .012, 'gun', segs=4)


def fw_mgnest():
    a = Asset('Fw_mgnest')
    rnd = random.Random(9)
    # a horseshoe of bags round the front (+X), open at the back (-X) where the trench is
    for row in range(3):
        r = .44 - row * .025
        n = 9 - row
        for k in range(n + 1):
            t = -1.25 + 2.5 * (k + (.5 if row % 2 else 0)) / n
            if row == 2 and abs(t) < .18: continue          # the firing gap in the top course
            if t > 1.25: continue
            x, y = math.cos(t) * r, math.sin(t) * r
            bag(a, x, y, row * .085, math.atan2(-math.sin(t), math.cos(t)) + math.pi / 2 + (rnd.random() - .5) * .15,
                rnd.choice(('sandbag', 'sandbag', 'sandbag2', 'sandbag3')), L=.28, W=.20, H=.085)
    # floor of trodden earth and the gun on the sill
    a.prism([(math.cos(t) * .42, math.sin(t) * .42) for t in [(-1.3 + 2.6 * k / 10) for k in range(11)]] + [(-.1, 0)], 'z', -.02, .01, 'mud', bevel=0)
    mg(a, .18, 0, .17)
    # spent casings and an ammo box
    for k in range(6):
        a.cyl((.05 + rnd.random() * .15, -.15 + rnd.random() * .3, .012), 'x', .008, .008, .03, 'brass', segs=5, bevel=0)
    a.box((-.05, .24, .06), (.14, .09, .10), 'crate', bevel=.008)
    save(a)


def fw_foxhole():
    a = Asset('Fw_foxhole')
    rnd = random.Random(13)
    se_buildkit.berm_band(a, .16, .42, .11, key='earth', segs=14, seed=5)
    a.prism([(math.cos(k / 10 * math.tau) * .17, math.sin(k / 10 * math.tau) * .17) for k in range(10)], 'z', -.02, .004, 'slit', bevel=0)
    for k in range(5):
        t = -.9 + k * .45
        bag(a, math.cos(t) * .27, math.sin(t) * .27, .07, -t + math.pi / 2 + (rnd.random() - .5) * .2,
            rnd.choice(('sandbag', 'sandbag2')), L=.24, W=.17, H=.08)
    a.box((.05, -.33, .08), (.03, .03, .22), 'timber3', bevel=0)     # a marker stake
    save(a)


def lump_mound(a, L, W, H, key, seed, cx=0., cy=0.):
    """A lumpy elongated mound (a displaced half-ellipsoid)."""
    rnd = random.Random(seed)
    nu, nv = 10, 6
    bm = a.bm; before = set(bm.faces)
    rows = []
    for i in range(nu + 1):
        u = -1 + 2 * i / nu
        ring = []
        for j in range(nv + 1):
            v = -1 + 2 * j / nv
            e = max(0., 1 - u * u) * max(0., 1 - v * v)
            h = H * math.sqrt(e) * (.75 + .5 * se_buildkit.vnoise((u * 2.3, v * 2.3, seed), 1.6, seed))
            if i in (0, nu) or j in (0, nv): h = -.02
            ring.append(bm.verts.new((cx + v * W / 2 * (1 + .15 * math.sin(u * 3 + seed)), cy + u * L / 2, h)))
        rows.append(ring)
    for i in range(nu):
        for j in range(nv):
            bm.faces.new((rows[i][j], rows[i + 1][j], rows[i + 1][j + 1], rows[i][j + 1]))
    faces = [f for f in bm.faces if f not in before]
    bmesh.ops.recalc_face_normals(bm, faces=faces)
    for f in faces:
        if f.normal.z < 0: f.normal_flip()
    a._finish(faces, key, 0)


def fw_spoil():
    a = Asset('Fw_spoil')
    lump_mound(a, 1.0, .50, .16, 'earth', 3)
    lump_mound(a, .45, .30, .10, 'earth2', 8, cx=.12, cy=.30)
    rnd = random.Random(4)
    for k in range(7):
        se_buildkit.rbox(a, ((rnd.random() - .5) * .5, (rnd.random() - .5) * .9, .05 + rnd.random() * .05),
                         (.05 + rnd.random() * .05, .05 + rnd.random() * .05, .04), (rnd.random(), rnd.random(), rnd.random()), key='earth2')
    save(a)


def fw_debris():
    a = Asset('Fw_debris')
    rnd = random.Random(17)
    lump_mound(a, .70, .34, .12, 'mud', 2)
    for k in range(5):     # split boards, thrown at angles
        se_buildkit.rbox(a, ((rnd.random() - .5) * .3, (rnd.random() - .5) * .6, .08 + rnd.random() * .06),
                         (.03, .30 + rnd.random() * .25, .07), ((rnd.random() - .5) * .9, (rnd.random() - .5) * .6, rnd.random() * 3),
                         key=rnd.choice(('timber', 'timber2', 'timber3~1')))
    a.cyl((.05, -.1, 0), (0.45, 0.25, 1.0), .03, .026, .30, 'timber2~1', segs=6, bevel=0)   # snapped post
    for k in range(4):     # burst bags slumped on the heap
        bag(a, (rnd.random() - .5) * .3, (rnd.random() - .5) * .5, .07 + rnd.random() * .04, rnd.random() * 3,
            rnd.choice(('sandbag', 'sandbag2', 'sandbag3')), L=.26, W=.20, H=.06)
    save(a)


def build_all():
    fw_bags(); fw_planks(); fw_sheet(); fw_duck(); fw_wire()
    fw_dugout(); fw_mgnest(); fw_foxhole(); fw_spoil(); fw_debris()


se_buildkit.finalize_palette() if hasattr(se_buildkit, 'finalize_palette') else None
build_all()
if not globals().get('SE_NOLOD'):
    import se_lod
    keep = list(built)
    se_lod.export_lods(build_all)
    built[:] = keep
print('[se] wrote %d fieldworks models to %s' % (len(built), OUT))

if PREVIEW:
    col = bpy.data.collections.get('Fieldworks') or bpy.data.collections.new('Fieldworks')
    if col.name not in bpy.context.scene.collection.children: bpy.context.scene.collection.children.link(col)
    for ob in list(col.objects): bpy.data.objects.remove(ob)
    for i, a in enumerate(built):
        ob = a.preview_object(col)
        ob.location = ((i % 5) * 2.6, (i // 5) * 2.8, 0)

