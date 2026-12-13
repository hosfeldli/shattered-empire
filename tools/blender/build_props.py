# Shattered Empires — props: typed vehicle wrecks (art round 2, 2026-12-12).
#   "<blender.exe>" -b --factory-startup --python-exit-code 1 --python tools/blender/build_props.py -- <models dir> [names...]
# Wrecks replace the generic code-built hulls in WarzoneRenderer (MeshKit.Wreck, WorldMeshes.LightVehicleWreck /
# AircraftWreck) once the world agent wires them (REQUESTS.md). Frame and size follow those meshes so WarzoneRenderer's
# placement (WreckScale per type, the ground-following PlaceWreck with half extents .45 x .3 of the scale) still fits:
# x right, +Y the hull's front (Unity +Z), Z up, resting on z = 0, about .66 wide and 1.0 long (aircraft ~1.5 span).
#   Wreck_Tank        tracked hull, burnt out: turret knocked askew, gun drooping, a track thrown, fender torn
#   Wreck_TankTurret  a turret blown off (catastrophic kill, dv 4): lying on its side, origin on the ground under it
#   Wreck_Apc         wheeled armour (carrier, IFV, gun truck): roof caved, wheels burnt to rims, ramp down
#   Wreck_Truck       soft-skin truck: crushed cab, bare canopy bows, bed tipped, wheels gone to rims
#   Wreck_Light       scout car / civilian car: crumpled tub, bent roll cage, rims
#   Wreck_Gun         field gun tipped onto one wheel, trail splayed, shield bent
#   Wreck_Heli        fuselage on its side, tail boom snapped off, blades bent to the ground
#   Wreck_Jet         fuselage broken behind the cockpit, one wing snapped, panels scattered
# Palette: burnt paint, rust and soot (never the near-white faction paint: wrecks do not carry the team colour), with
# noise-driven patches and a crumple pass so no two panels read clean. Each has a _lod1 (about 30 %).
import sys, os, math, random
sys.path.insert(0, os.path.dirname(os.path.abspath(__file__)))
from se_meshkit import Asset, PAL, ARMOR, RUBBER, SOIL
from mathutils import Vector, Matrix, noise

OUT = sys.argv[sys.argv.index('--') + 1] if '--' in sys.argv else os.path.join(os.getcwd(), 'out')
ONLY = set(sys.argv[sys.argv.index('--') + 2:]) if '--' in sys.argv else set()
os.makedirs(OUT, exist_ok=True)

PAL.update({
    'burnt':  ((.32, .28, .24), ARMOR),    # paint burnt to a brown-grey
    'burnt2': ((.25, .22, .20), ARMOR),
    'rust':   ((.54, .31, .17), ARMOR),    # heat-blued steel gone to rust (env-art 2026-12-12: warmer, reads at range)
    'soot':   ((.14, .13, .12), ARMOR),    # never below ~.12 (crushes under the grade)
    'ash':    ((.48, .46, .42), SOIL),     # ash and dust drifts on decks
    'rim':    ((.30, .28, .26), RUBBER),   # wheels burnt down to the steel
    # env-art 2026-12-12: the fire burns upward, so the lower hull keeps dirty paint; torn edges show bare steel
    'paint_old': ((.37, .38, .29), ARMOR),
    'steel_bare': ((.53, .53, .50), ARMOR),
})

def weather(a, seed, amp=.009):
    """Crumple (a small 3D noise displacement) and burn the paint: env-art 2026-12-12, the burnt panels are split into
    a few cells and coloured PER VERTEX (Asset.colour_fn) as smooth gradients instead of whole faces flipped to another
    key: soot over the tops and up from the hatches, rust blooms on the flanks, dirty paint surviving low on the hull
    (the fire burns upward), ash drifted on the decks and the odd bare-steel scrape."""
    off = Vector((seed * 1.7, seed * .9, seed * 2.3))
    for v in a.bm.verts:
        p = v.co * 9 + off
        v.co += Vector((noise.noise(p), noise.noise(p + Vector((5, 1, 2))), noise.noise(p + Vector((2, 7, 3))))) * amp
    keys = a.keys
    import bmesh
    for _ in range(2):
        long_edges = [e for e in a.bm.edges if e.calc_length() > .12 and any(keys[f[a.mat]] in ('burnt', 'burnt2') for f in e.link_faces)]
        if long_edges: bmesh.ops.subdivide_edges(a.bm, edges=long_edges, cuts=1, use_grid_fill=True)
    P = {k: PAL[k][0] for k in ('rust', 'soot', 'ash', 'paint_old', 'steel_bare')}

    def mix(c, d, t):
        t = max(0., min(1., t))
        return (c[0] + (d[0] - c[0]) * t, c[1] + (d[1] - c[1]) * t, c[2] + (d[2] - c[2]) * t)

    def ss(e0, e1, x):
        t = max(0., min(1., (x - e0) / (e1 - e0)))
        return t * t * (3 - 2 * t)

    def burn(key, p, n, col):
        if key not in ('burnt', 'burnt2'): return col
        q = Vector(p) * 6 + off
        n1 = noise.noise(q)
        n2 = noise.noise(q * 2.7 + Vector((3, 1, 4)))
        c = col
        c = mix(c, P['paint_old'], ss(.13, .05, p[2]) * ss(-.35, .1, n1 + n2 * .3))                # surviving paint, low
        c = mix(c, P['rust'], ss(-.12, .3, n1 + n2 * .35) * (1 - max(0., n.z) * .7))               # rust blooms, flanks
        c = mix(c, P['soot'], ss(.1, .3, p[2]) * max(0., n.z) * ss(-.4, .1, -n1) * .85)             # sooted tops
        c = mix(c, P['ash'], max(0., n.z - .6) * 2.5 * ss(.2, .5, n2))                              # ash on decks
        c = mix(c, P['steel_bare'], ss(.48, .62, noise.noise(q * 3.3 + Vector((4, 4, 4)))))        # scrapes
        return c
    a.colour_fn = burn

built = []
def save(a, **kw):
    if ONLY and a.name not in ONLY: return
    v, t = a.export(os.path.join(OUT, a.name + '.bytes'), **kw)
    import se_meshkit
    n = a.name + ('_lod%d' % se_meshkit.DETAIL[0] if se_meshkit.DETAIL[0] else '')
    built.append((n, v, t))
    print('[se] %-20s %6d verts %6d tris' % (n, v, t))

def rotated(a, build, origin, rx=0., ry=0., rz=0.):
    """Build parts with build(a), then turn just those parts about origin (x, then y, then z, in radians)."""
    before = set(a.bm.verts)
    build(a)
    m = Matrix.Rotation(rz, 3, 'Z') @ Matrix.Rotation(ry, 3, 'Y') @ Matrix.Rotation(rx, 3, 'X')
    o = Vector(origin)
    for v in a.bm.verts:
        if v not in before: v.co = o + m @ (v.co - o)

def rim(a, c, r=.075, w=.05):
    a.lathe([(r * .55, -w / 2), (r, -w / 2), (r, w / 2), (r * .55, w / 2)], 'x', 'rim', segs=12, center=c)
    a.lathe([(0, -w * .4), (r * .55, -w * .4), (r * .55, w * .4), (0, w * .4)], 'x', 'soot', segs=10, center=c)

# ----------------------------------------------------------------------- env-art round 2: wreck dressing
def torn_plate(a, origin, w, h, yaw, bends, key='burnt', thick=.008, seed=0):
    """A plate torn loose and bent: `len(bends)` segments up its height, each bent further out about its lower edge
    (radians, toward local +y), narrowing and ragged toward the free end. Local frame: the plate stands in x-z at
    `origin` (its foot), then turns by yaw about z."""
    r = random.Random(seed)
    o = Vector(origin)
    seg = h / len(bends)
    base = Vector((0, 0, 0)); ang = 0.
    def place(build):
        rotated(a, build, o, rz=yaw)
    for i, b in enumerate(bends):
        ang += b
        d = Vector((0, math.sin(ang), math.cos(ang)))
        c = o + base + d * seg * .5
        ww = w * (1 - .14 * i * (.5 + r.random()))
        place(lambda a, c=c, ww=ww, ang=ang: rotated(a, lambda a: a.box(tuple(c), (ww, thick, seg * 1.02), key, bevel=0), tuple(c), rx=-ang))
        base = base + d * seg
    # ragged free edge: two or three teeth
    for t in range(2 + r.randrange(2)):
        tx = (r.random() - .5) * w * .7
        c = o + base + Vector((tx, math.sin(ang) * seg * .18, math.cos(ang) * seg * .18))
        place(lambda a, c=c: rotated(a, lambda a: a.box(tuple(c), (w * (.12 + r.random() * .12), thick, seg * .36), key, bevel=0), tuple(c), rx=-ang, ry=(r.random() - .5) * .6))

def open_hatch(a, hinge, r, rx=0., rz=0., key='burnt2'):
    """A round hatch lid thrown open on its hinge (lid lies +y of the hinge when shut, then turns rx about x, rz about z)."""
    h = Vector(hinge)
    rotated(a, lambda a: (a.cyl((h.x, h.y + r, h.z), 'z', r, r * .96, .009, key, segs=12, bevel=0),
                          a.box((h.x, h.y + r * .2, h.z + .008), (r * .5, r * .3, .006), 'soot', bevel=0)), tuple(h), rx=rx, rz=rz)

def debris_skirt(a, seed, n=14, r0=.42, r1=.74, aspect=1.3, wheels=1, links=5, cans=3):
    """What a vehicle fire and a cook-off throw around a hull: torn plate fragments (some bent double), a run of track
    links, a road wheel lying flat, jerry cans and ammunition boxes, all lying on the ground (z ~ 0)."""
    r = random.Random(seed)
    def spot(lo=r0, hi=r1):
        ang = r.uniform(0, math.tau); rad = r.uniform(lo, hi)
        return math.cos(ang) * rad, math.sin(ang) * rad * aspect
    for k in range(n):
        x, y = spot()
        sx, sy = r.uniform(.025, .085), r.uniform(.02, .06)
        key = r.choice(['burnt', 'burnt2', 'rust', 'soot', 'burnt'])
        if r.random() < .35:   # bent double
            torn_plate(a, (x, y, 0), sx, sy * 1.6, r.uniform(0, math.tau), [1.35, .9], key, thick=.006, seed=seed * 31 + k)
        else:
            rotated(a, lambda a: a.box((x, y, .005), (sx, sy, .007), key, bevel=0), (x, y, 0), rx=r.uniform(-.35, .35), ry=r.uniform(-.35, .35), rz=r.uniform(0, 3.2))
    if links:
        x, y = spot(r0 * .9, r1 * .9); yaw = r.uniform(0, math.tau)
        for k in range(links):
            lx, ly = x + math.cos(yaw) * k * .05, y + math.sin(yaw) * k * .05
            rotated(a, lambda a: a.box((lx, ly, .006), (.044, .1, .012), 'soot', bevel=0), (lx, ly, 0), rz=yaw + math.pi / 2 + (r.random() - .5) * .3, rx=(r.random() - .5) * .2)
    for k in range(wheels):
        x, y = spot()
        rotated(a, lambda a: rim(a, (x, y, .022), .062, .04), (x, y, .022), ry=math.pi / 2)
    for k in range(cans):
        x, y = spot(r0 * .8, r1)
        key = 'paint_old' if k % 2 == 0 else 'rust'
        rotated(a, lambda a: a.box((x, y, .022), (.035, .05, .045) if k % 2 == 0 else (.07, .035, .03), key, bevel=.003), (x, y, 0), rz=r.uniform(0, 3.2), rx=(math.pi / 2 if r.random() < .5 else 0))

# ======================================================================= tracked
def wreck_tank(name='Wreck_Tank', thrown=False):
    """thrown: the turret was blown off (Wreck_TankHull; the renderer lays Wreck_TankTurret beside it)."""
    a = Asset(name)
    deck = .27
    a.prism([(-.49, .05), (-.51, .22), (-.47, deck), (.08, deck), (.46, .17), (.49, .11), (.44, .04), (-.44, .04)], 'x', -.25, .25, 'burnt', bevel=.008)
    # right side (env-art round 2): the skirt in panels, one gone (the track shows), one torn loose and bent out,
    # the track and its wheels in place behind them
    a.prism([(-.48, deck - .05), (-.48, deck - .01), (.36, deck - .01), (.42, deck - .05)], 'x', .25, .32, 'burnt2', bevel=.003)
    for i, (y0, y1) in enumerate(((-.48, -.26), (-.25, -.03), (-.02, .2), (.21, .42))):
        if i == 1: continue
        if i == 2:
            torn_plate(a, (.325, (y0 + y1) * .5, .1), y1 - y0 - .01, .12, -math.pi / 2, [.25, .45], 'burnt2', seed=4)
            continue
        a.box((.325, (y0 + y1) * .5, .165), (.012, y1 - y0 - .008, .15), 'burnt2', bevel=0)
    a.prism([(-.47, .06), (-.47, .17), (.40, .17), (.46, .10), (.43, .06)], 'x', .28, .33, 'soot', bevel=0)
    # the glacis corner peeled back by the penetrating hit; the driver's hatch open
    torn_plate(a, (.2, .44, .16), .12, .1, 0., [.35, .5], 'burnt', seed=9)
    open_hatch(a, (-.12, .25, deck + .004), .045, rx=0., rz=1.9)
    for k in range(5): rim(a, (.29, -.34 + k * .17, .07), .065, .04)
    # left side: the track thrown off and lying unrolled on the ground, the fender torn up and back
    for k in range(9):
        a.box((-.42 - (k % 2) * .006, -.42 + k * .105, .008), (.11, .095, .014), 'soot', bevel=0)
    for k in (0, 1, 3, 4): rim(a, (-.27, -.34 + k * .17, .07), .065, .04)
    rotated(a, lambda a: a.box((-.29, .30, deck - .01), (.07, .26, .012), 'burnt2', bevel=0), (-.29, .17, deck), rx=.55)
    # engine deck: a grille torn open, the access plate flung up, ash in the corners
    a.box((0, -.33, deck + .004), (.32, .2, .008), 'soot', bevel=0)
    rotated(a, lambda a: a.box((.12, -.34, deck + .01), (.17, .2, .01), 'burnt', bevel=0), (.205, -.34, deck), ry=-.9)
    a.box((0, .10, deck + .003), (.2, .16, .006), 'soot', bevel=0)
    if not thrown:
        # the turret knocked off its ring: slewed, slid back and tilted onto the rear deck, the gun drooping,
        # both roof hatches thrown open
        def turret(a):
            a.prism([(-.12, .22), (.12, .22), (.24, .12), (.25, -.06), (.21, -.28), (-.21, -.28), (-.25, -.06), (-.24, .12)], 'z', deck, deck + .13, 'burnt', bevel=.01, inset=(.92, .94))
            a.box((0, .25, deck + .065), (.17, .07, .09), 'burnt2', bevel=.008)
            a.cyl((0, .28, deck + .065), (0, 1, -.18), .03, .026, .32, 'rust', segs=10)
            a.cyl((0, .59, deck + .008), (0, 1, -.35), .026, .024, .18, 'soot', segs=10)   # the tube bent down at a kink
            a.cyl((.09, -.1, deck + .13), 'z', .055, .05, .025, 'soot', segs=12)           # cupola ring
            open_hatch(a, (.09, -.15, deck + .158), .046, rx=1.75)                          # commander's lid standing open
            open_hatch(a, (-.1, -.06, deck + .134), .04, rx=-2.3, rz=.4)                    # loader's lid flung back
            a.box((0, -.3, deck + .06), (.3, .06, .07), 'rust', bevel=.004)                   # bustle rack, burnt bare
        rotated(a, turret, (0, -.05, deck), rx=-.10, ry=.12, rz=.45)
        # the open turret ring left where it sat
        a.cyl((0, -.02, deck - .006), 'z', .18, .18, .012, 'soot', segs=20, bevel=0)
    else:
        # the turret is gone: an open, burnt-out ring into the fighting compartment, its rim torn and flared by the
        # cook-off, the deck around it blackened
        a.cyl((0, -.02, deck - .07), 'z', .17, .17, .072, 'soot', segs=20, bevel=0)
        a.cyl((0, -.02, deck + .002), 'z', .2, .2, .01, 'burnt2', segs=20, bevel=0)
        a.cyl((0, -.02, deck + .006), 'z', .165, .165, .006, 'soot', segs=20, bevel=0)
        for k in range(7):
            ang = k / 7 * math.tau + .3
            torn_plate(a, (math.sin(ang) * .185, -.02 + math.cos(ang) * .185, deck), .1, .085, -ang, [.35, .55], 'burnt2' if k % 2 else 'rust', seed=20 + k)
        # what is left inside: the gun breech dropped askew and a seat frame
        rotated(a, lambda a: a.box((0, -.02, deck - .02), (.1, .22, .07), 'soot', bevel=.004), (0, -.02, deck), rx=.3, rz=.5)
        rotated(a, lambda a: a.cyl((0, .1, deck + .01), 'y', .022, .02, .16, 'rust', segs=8), (0, -.02, deck), rx=.5, rz=.5)
        a.box((0, -.02, deck + .003), (.46, .5, .004), 'soot', bevel=0)
    debris_skirt(a, 3 if not thrown else 33, n=14 if not thrown else 20, wheels=1, links=6, cans=3)
    weather(a, 3)
    save(a, ground_ao=.05)

def wreck_tank_turret(name='Wreck_TankTurret'):
    """A turret thrown clear by an ammunition cook-off, lying on its cheek; origin on the ground under its middle."""
    a = Asset(name)
    def t(a):
        a.prism([(-.12, .22), (.12, .22), (.24, .12), (.25, -.06), (.21, -.28), (-.21, -.28), (-.25, -.06), (-.24, .12)], 'z', 0, .13, 'burnt', bevel=.01, inset=(.92, .94))
        a.cyl((0, -.02, -.01), 'z', .17, .17, .02, 'soot', segs=16)
        a.box((0, .25, .065), (.17, .07, .09), 'burnt2', bevel=.008)
        a.cyl((0, .28, .065), 'y', .03, .026, .24, 'rust', segs=10)                   # snapped short
    rotated(a, t, (0, 0, 0), ry=1.25, rz=.3)
    for v in a.bm.verts: v.co.z += .25
    weather(a, 5)
    save(a, ground_ao=.05)

# ======================================================================= wheeled armour
def wreck_apc(name='Wreck_Apc'):
    a = Asset(name)
    a.prism([(-.48, .1), (-.49, .2), (.44, .2), (.49, .14), (.43, .08), (-.43, .08)], 'x', -.2, .2, 'burnt2', bevel=.006)
    # the upper hull, its roof caved in the middle (two plates meeting low)
    a.prism([(-.49, .19), (-.49, .34), (.18, .35), (.44, .28), (.48, .2)], 'x', -.29, .29, 'burnt', bevel=.008)
    a.box((0, -.05, .36), (.5, .5, .01), 'soot', bevel=0)
    for s in (-1, 1):
        rotated(a, lambda a: a.box((s * .14, -.05, .345), (.28, .46, .014), 'burnt', bevel=0), (s * .28, -.05, .35), ry=s * .28)
    # wheels: burnt to rims, two missing on the left
    for s in (-1, 1):
        for k in range(4):
            if s < 0 and k in (1, 2): continue
            rim(a, (s * .29, -.36 + k * .24, .075), .08, .055)
    # rear ramp down on the ground, a bent remote-weapon mount, open hatches
    rotated(a, lambda a: a.box((0, -.6, .2), (.38, .02, .25), 'burnt', bevel=0), (0, -.49, .09), rx=-1.15)
    rotated(a, lambda a: a.cyl((0, -.05, .37), 'y', .012, .012, .22, 'rust', segs=6), (0, -.05, .37), rx=-.4, rz=.5)
    for x in (-.15, .15):
        rotated(a, lambda a: a.box((x, .22, .36), (.1, .1, .01), 'burnt2', bevel=0), (x, .17, .36), rx=-1.0)
    # env-art round 2: the side plate over the missing wheels torn open, debris round the hull
    torn_plate(a, (-.295, 0, .14), .3, .14, math.pi / 2, [.3, .5], 'burnt', seed=7)
    debris_skirt(a, 7, n=11, wheels=1, links=0, cans=3)
    weather(a, 7)
    save(a, ground_ao=.06)

def wreck_truck(name='Wreck_Truck'):
    a = Asset(name)
    for s in (-1, 1): a.box((s * .14, -.05, .11), (.04, .96, .05), 'soot', bevel=0)
    # crushed, burnt-out cab: lower than it was, windscreen gone (a dark hole), roof dented
    a.prism([(.18, .13), (.18, .36), (.34, .37), (.45, .27), (.47, .13)], 'x', -.24, .24, 'burnt', bevel=.008)
    a.prism([(.35, .35), (.44, .27), (.445, .272), (.355, .352)], 'x', -.2, .2, 'soot', bevel=0)
    # the load bed tipped to one side, its canopy burnt away to the bare bows (two bent over)
    def bed(a):
        a.box((0, -.2, .16), (.46, .6, .02), 'burnt2', bevel=0)
        for s in (-1, 1): a.box((s * .225, -.2, .2), (.01, .6, .06), 'burnt', bevel=0)
        for k in range(5):
            y = -.46 + k * .13
            bend = .25 if k in (1, 3) else 0
            pts = [(math.cos(math.pi * j / 8) * .22, y, .21 + math.sin(math.pi * j / 8) * .19 * (1 - bend * (j / 8))) for j in range(9)]
            for p0, p1 in zip(pts, pts[1:]): a.beam(p0, p1, .006, 'rust')
    rotated(a, bed, (.23, -.2, .14), ry=.16)
    for s in (-1, 1):
        for y in (.33, -.13, -.38):
            if s > 0 and y == -.13: continue
            rim(a, (s * .25, y, .07), .07, .06)
    a.box((.3, -.5, .02), (.13, .13, .04), 'rim', bevel=0)                            # a wheel come off, lying flat
    debris_skirt(a, 11, n=8, wheels=0, links=0, cans=5)                                 # env-art round 2: spilled load
    weather(a, 11)
    save(a, ground_ao=.06)

def wreck_light(name='Wreck_Light'):
    a = Asset(name)
    a.prism([(-.48, .1), (-.5, .2), (.1, .22), (.46, .2), (.5, .15), (.47, .1)], 'x', -.18, .18, 'burnt', bevel=.008)
    a.box((0, -.05, .1), (.3, .8, .03), 'soot', bevel=0)
    for s in (-1, 1):
        for y in (.33, -.36):
            if s < 0 and y < 0: continue
            rim(a, (s * .22, y, .07), .07, .05)
            a.box((s * .21, y, .2), (.07, .16, .01), 'burnt2', bevel=0)
    # the roll cage bent over to one side
    def cage(a):
        for s in (-1, 1):
            a.beam((s * .15, .05, .22), (s * .14, .0, .4), .01, 'rust'); a.beam((s * .15, -.3, .22), (s * .14, -.28, .41), .01, 'rust')
            a.beam((s * .14, .0, .4), (s * .14, -.28, .41), .01, 'rust')
        a.beam((-.14, .0, .4), (.14, .0, .4), .01, 'rust')
    rotated(a, cage, (.15, -.1, .22), ry=.6)
    a.box((-.1, -.45, .23), (.1, .08, .06), 'soot', bevel=0)                          # burnt stowage
    a.box((.32, .3, .015), (.1, .06, .03), 'burnt2', bevel=0)                          # a door blown off
    weather(a, 13)
    save(a, ground_ao=.06)

def wreck_gun(name='Wreck_Gun'):
    a = Asset(name)
    def gun(a):
        a.cyl((-.3, 0, .13), 'x', .02, .02, .6, 'soot', segs=8)
        a.box((0, 0, .2), (.18, .22, .09), 'burnt', bevel=.006)
        a.cyl((0, -.1, .29), (0, 1, .1), .028, .024, .7, 'rust', segs=10)
        a.prism([(-.24, .09), (.24, .09), (.24, .29), (-.24, .29)], 'y', .11, .125, 'burnt2', bevel=0)
        rim(a, (.3, 0, .13), .12, .055)
        for s in (-1, 1): a.beam((s * .07, -.1, .18), (s * .34, -.55, .03), .025, 'burnt', segs=4)
    rotated(a, gun, (-.3, 0, 0), ry=-.38)                                               # tipped onto its left wheel
    rim(a, (-.42, .1, .02), .12, .05)                                                   # the other wheel, off and flat
    weather(a, 17)
    save(a, ground_ao=.05)

# ======================================================================= aircraft
def wreck_heli(name='Wreck_Heli'):
    a = Asset(name)
    def body(a):
        a.lathe([(0, .45), (.06, .42), (.1, .3), (.12, .1), (.12, -.1), (.09, -.25), (.05, -.32)], 'y', 'burnt', segs=12, center=(0, 0, .12))
        a.prism([(.38, .17), (.3, .25), (.18, .27), (.1, .22)], 'x', -.06, .06, 'soot', bevel=0)
        a.cyl((0, .06, .26), 'z', .04, .03, .04, 'soot', segs=8)
    rotated(a, body, (0, 0, 0), ry=1.2)
    for v in a.bm.verts: v.co.z += .02
    # the tail boom snapped off and lying apart, fin up
    def tail(a):
        a.cyl((.05, -.42, .06), (0, -1, .05), .045, .025, .42, 'burnt2', segs=8)
        a.prism([(-.82, .06), (-.9, .06), (-.92, .2), (-.86, .2)], 'x', -.006, .006, 'burnt', bevel=0)
    rotated(a, tail, (0, -.42, 0), rz=.4)
    # blades bent down into the ground
    for k in range(3):
        ang = k * 2.1 + .4
        c, s = math.cos(ang), math.sin(ang)
        a.beam((.12 + c * .05, .05 + s * .05, .28), (.12 + c * .35, .05 + s * .35, .12), .012, 'soot', segs=4)
        a.beam((.12 + c * .35, .05 + s * .35, .12), (.12 + c * .55, .05 + s * .55, .01), .01, 'soot', segs=4)
    weather(a, 19, .005)
    save(a, ground_ao=.05)

def wreck_jet(name='Wreck_Jet'):
    a = Asset(name)
    a.lathe([(.02, .55), (.05, .5), (.07, .35), (.08, .15), (.08, -.05)], 'y', 'burnt', segs=12, center=(0, 0, .07))   # forward fuselage
    def aft(a):
        a.lathe([(.08, -.1), (.08, -.35), (.06, -.5), (.04, -.56)], 'y', 'burnt2', segs=12, center=(0, 0, .07))
        a.prism([(-.32, .1), (-.5, .1), (-.54, .3), (-.44, .3)], 'x', -.006, .006, 'burnt', bevel=0)
        a.prism([(.07, -.38), (.26, -.5), (.26, -.56), (.07, -.55)], 'z', .05, .06, 'burnt2', bevel=0)
    rotated(a, aft, (0, -.08, .07), rz=.35, ry=.2)
    a.prism([(-.07, .12), (-.52, .06), (-.52, -.06), (-.07, -.1)], 'z', .02, .04, 'burnt', bevel=.003)                     # left wing, intact
    rotated(a, lambda a: a.prism([(.07, .12), (.36, .09), (.36, -.07), (.07, -.1)], 'z', .02, .04, 'burnt', bevel=.003), (.07, 0, .03), ry=.25)
    rotated(a, lambda a: a.prism([(.25, .3), (.43, .28), (.43, .16), (.25, .18)], "z", .0, .015, "burnt2", bevel=0), (.34, .23, 0), rz=.7)   # a skin panel thrown clear
    a.box((.5, -.25, .008), (.16, .14, .012), 'burnt2', bevel=0)                                                         # snapped wingtip
    a.box((0, .4, .1), (.06, .12, .03), 'soot', bevel=0)                                                                  # canopy gone
    weather(a, 23, .004)
    save(a, ground_ao=.04)

def build_all():
    wreck_tank(); wreck_tank('Wreck_TankHull', thrown=True); wreck_tank_turret(); wreck_apc(); wreck_truck(); wreck_light(); wreck_gun(); wreck_heli(); wreck_jet()

build_all()
import se_lod
se_lod.export_lods(build_all, levels={1: (.30, .05, .012)})
with open(os.path.join(OUT, 'PROPS_MANIFEST.txt'), 'w') as fh:
    fh.write('Built by tools/blender/build_props.py (name vertices triangles)\n')
    for n, v, t in built: fh.write('%s %d %d\n' % (n, v, t))
print('[se] wrote %d props to %s' % (len(built), OUT))
