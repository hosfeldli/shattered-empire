# Shattered Empires — field defenses, built in Blender (same kit and bake as build_bases.py).
#   headless:  "<blender.exe>" -b --factory-startup --python-exit-code 1 --python tools/blender/build_defenses.py -- <models dir>
# Frame: x right, +Y = the emplacement's front (Unity +Z), Z up, map units (a hex is 2 across; a tank is ~.5 long).
# Static bodies are Def_<type>.bytes; turret heads that track their target are separate meshes with their
# pivot at the origin (Def_<kind>_head<level>.bytes), placed by the client on the body's mount point.
# Writes DefenseLayout.txt (same record format as BaseLayout.txt, plus):
#   mount <type> x z height         where the turret head's pivot sits on the body
import bpy, bmesh, sys, os, math, importlib
HERE = os.path.dirname(os.path.abspath(__file__)) if '__file__' in globals() else r"D:/Projects/shattered_empires/tools/blender"
sys.path.insert(0, HERE)
import se_meshkit; importlib.reload(se_meshkit)
from se_meshkit import Asset, PAL, CONCRETE, SHEET, FABRIC, PLAIN, GLASS, SOIL, ARMOR
import se_buildkit; importlib.reload(se_buildkit)
# defences agent 2026-12-13: the static bodies are the staged Bld_* models (build_buildings.py -> build_defense_bodies.py);
# their Def_* bodies (construction sites, fallbacks) are copies of the s0 stage. This script writes the turret heads, the
# perimeter T-wall and the trench post (Base atlas tiles), and DefenseLayout.txt. SE_BODIES = True writes the old bodies.
BODY_NAMES = {'Def_barricade', 'Def_guard_post', 'Def_bunker', 'Def_at_base', 'Def_aa_base', 'Def_mg_base', 'Def_fort',
              'Def_sensor_post', 'Def_artillery_base', 'Def_repair_point'}
WRITE_BODIES = bool(globals().get('SE_BODIES'))

if 'SE_OUT' in globals(): OUT = SE_OUT
elif '--' in sys.argv: OUT = sys.argv[sys.argv.index('--') + 1]
else: OUT = os.path.join(os.getcwd(), 'out')
os.makedirs(OUT, exist_ok=True)

PAL.update({
    'concrete': ((.74, .72, .66), CONCRETE), 'concrete2': ((.60, .60, .56), CONCRETE), 'roofl': ((.72, .72, .69), CONCRETE),
    'sandbag': ((.66, .60, .46), FABRIC), 'sandbag2': ((.58, .53, .41), FABRIC), 'earth': ((.50, .43, .32), SOIL),
    'timber': ((.52, .40, .27), PLAIN), 'olive': ((.47, .51, .38), ARMOR), 'gun': ((.30, .31, .30), ARMOR),
    'hazard': ((.86, .66, .16), PLAIN), 'crate': ((.52, .41, .26), PLAIN), 'roofm': ((.60, .63, .61), SHEET),
    'slit': ((.08, .08, .08), PLAIN), 'window': ((.30, .42, .48), GLASS),
    'conc_hq': ((.60, .59, .55), CONCRETE), 'conc_hq2': ((.53, .52, .49), CONCRETE), 'conc_d': ((.47, .46, .43), CONCRETE),
    'olive': ((.42, .45, .33), ARMOR), 'olive2': ((.36, .39, .29), ARMOR), 'gun': ((.27, .28, .27), ARMOR),
    # fb/defpass3 (2026-12-28): head paint that reads from the command camera: a sand disruptive pattern over the olive, the
    # SAM launchers' pale grey with white missiles (dark radome, red band); 'team' is the team panel of the _team meshes
    # (white x the team colour, drawn by the client in their own batch)
    'sandpaint': ((.66, .58, .41), ARMOR), 'darkpaint': ((.25, .27, .21), ARMOR), 'rust': ((.50, .33, .22), ARMOR),
    'lgrey': ((.58, .60, .56), ARMOR), 'lgrey2': ((.47, .49, .46), ARMOR), 'missile': ((.90, .90, .87), ARMOR),
    'mnose': ((.22, .23, .24), ARMOR), 'mband': ((.70, .18, .12), PLAIN), 'team': ((.92, .92, .90), PLAIN),
})
import se_sam; importlib.reload(se_sam)
layout = []
def wall(t, x, y, w, d, yaw=0.): layout.append('wall %s %.4f %.4f %.4f %.4f %.4f' % (t, x, y, w / 2, d / 2, yaw))
def mark(t, x, y, z, w, h, d): layout.append('mark %s %.4f %.4f %.4f %.4f %.4f %.4f' % (t, x, y, z, w, h, d))
def flag(t, x, y, h): layout.append('flag %s %.4f %.4f %.4f' % (t, x, y, h))
def mount(t, x, y, h): layout.append('mount %s %.4f %.4f %.4f' % (t, x, y, h))
built = []

def save(a, ao=.06):
    if a.name in BODY_NAMES and not WRITE_BODIES: built.append(a); return a
    v, f = a.export(os.path.join(OUT, a.name + '.bytes'), ao_radius=ao, ao_rays=14, atlas=se_buildkit.BASE_ATLAS)
    print('[se] %-22s %5d verts %5d tris' % (a.name, v, f))
    built.append(a)
    return a

# ------------------------------------------------------------------ helpers
def ring_band(a, r0, r1, z0, z1, key, segs=24, taper=1.0):
    """A closed annular solid between radii r0 < r1, heights z0 < z1; taper scales the top radii (berms)."""
    bm = a.bm; before = set(bm.faces)
    rings = []
    for (r, z) in ((r0, z0), (r1, z0), (r1 * taper, z1), (r0, z1)):
        rings.append([bm.verts.new((math.cos(k / segs * math.tau) * r, math.sin(k / segs * math.tau) * r, z)) for k in range(segs)])
    for i in range(4):
        A, B = rings[i], rings[(i + 1) % 4]
        for k in range(segs):
            kk = (k + 1) % segs
            bm.faces.new((A[k], A[kk], B[kk], B[k]))
    faces = [f for f in bm.faces if f not in before]
    bmesh.ops.recalc_face_normals(bm, faces=faces)
    return a._finish(faces, key, 0)

def obox(a, cx, cy, z0, z1, w, d, ang, key, bevel=.004):
    """A box w across and d along heading ang (0 = +Y), standing from z0 to z1."""
    s, c = math.sin(ang), math.cos(ang)
    pts = [(cx + u * c + v * s, cy - u * s + v * c) for (u, v) in ((-w / 2, -d / 2), (w / 2, -d / 2), (w / 2, d / 2), (-w / 2, d / 2))]
    return a.prism(pts, 'z', z0, z1, key, bevel=bevel)

def polygon(cx, cy, r, n, phase=0.):
    return [(cx + math.sin(phase + k * math.tau / n) * r, cy + math.cos(phase + k * math.tau / n) * r) for k in range(n)]

def bag_arc(a, r, a0, a1, rows=3, bag=.05, key='sandbag', z0=0., cy=0.):
    """Sandbags stacked along an arc of radius r from angle a0 to a1 (0 = +Y, clockwise in plan)."""
    length = abs(a1 - a0) * r
    n = max(1, int(length / bag))
    for row in range(rows):
        for k in range(n + (row % 2 == 0)):
            t = (k + (.5 if row % 2 == 0 else 1.0)) / (n + 1)
            ang = a0 + (a1 - a0) * t
            obox(a, math.sin(ang) * r, cy + math.cos(ang) * r, z0 + row * .021, z0 + row * .021 + .022, bag * .96, .032,
                 ang + math.pi / 2, key if (k + row) % 3 else 'sandbag2', bevel=.005)

def bag_line(a, x0, y0, x1, y1, rows=3, bag=.05, z0=0.):
    length = math.hypot(x1 - x0, y1 - y0); ang = math.atan2(x1 - x0, y1 - y0)
    n = max(1, int(length / bag))
    for row in range(rows):
        for k in range(n):
            t = (k + .5 + (row % 2) * .5) / (n + .5)
            obox(a, x0 + (x1 - x0) * t, y0 + (y1 - y0) * t, z0 + row * .021, z0 + row * .021 + .022, .032, bag * .96, ang,
                 'sandbag' if (k + row) % 3 else 'sandbag2', bevel=.005)

def crates(a, x, y, n=2):
    for k in range(n):
        a.box((x + k * .045, y, .018), (.04, .03, .036), 'crate', bevel=.003)
        a.box((x + k * .045, y, .037), (.042, .032, .003), 'olive', bevel=0)

def barrel(a, base, direction, length, r0, r1, key='gun', segs=10, brake=True):
    d = direction
    a.cyl(base, d, r0, r1, length, key, segs=segs, bevel=0)
    if brake:
        tip = tuple(base[i] + d[i] * length for i in range(3))
        a.cyl(tip, d, r1 * 1.7, r1 * 1.7, length * .1, 'gun', segs=8, bevel=0)

def unit(v):
    l = math.sqrt(sum(c * c for c in v)); return tuple(c / l for c in v)

def chevron_plate(a, t, x, y, z):
    """A small front plate the client paints team chevrons on (one per upgrade level)."""
    a.box((x, y, z), (.09, .008, .05), 'concrete2', bevel=.002)
    layout.append("plate %s %.4f %.4f %.4f" % (t, x, y, z))

# ------------------------------------------------------------------ static bodies
def barricade():
    t = 'barricade'; a = Asset('Def_' + t)
    bag_arc(a, .62, -.42, .42, rows=3, cy=-.62)               # a shallow arc, centre of curvature behind
    a.box((0, -.09, .002), (.44, .12, .004), 'earth', bevel=0)
    for k in range(5):                                        # wire pickets on the enemy side
        x = -.2 + k * .1
        a.beam((x, .15, 0), (x, .15, .07), .004, 'timber')
    for s in (-1, 1): a.beam((-.2, .15, .06 if s > 0 else .03), (.2, .15, .06 if s > 0 else .03), .002, 'gun')
    for s in (-1, 1):                                         # hedgehogs at the ends
        x = s * .21
        for ang in (0, math.pi / 3, -math.pi / 3):
            a.beam((x - math.cos(ang) * .04, .1 - math.sin(ang) * .04, .0), (x + math.cos(ang) * .04, .1 + math.sin(ang) * .04, .065), .007, 'gun')
    save(a)
    for k in range(3):
        ang = -.32 + k * .32
        wall(t, math.sin(ang) * .62, math.cos(ang) * .62 - .62, .22, .05, ang)

def guard_post():
    """A watchtower: four braced legs, a sandbagged cabin with a searchlight and a front MG."""
    t = 'guard_post'; a = Asset('Def_' + t)
    a.prism(polygon(0, 0, .19, 8, math.pi / 8), 'z', -.03, .012, 'concrete2', bevel=.004)
    h = .40
    for sx, sy in ((-1, -1), (1, -1), (1, 1), (-1, 1)):
        a.beam((sx * .11, sy * .11, 0), (sx * .075, sy * .075, h), .011, 'timber', segs=6)
    for k in range(3):
        z0, z1 = .03 + k * .12, .03 + (k + 1) * .12
        for (p, q) in (((-1, -1), (1, -1)), ((1, -1), (1, 1)), ((1, 1), (-1, 1)), ((-1, 1), (-1, -1))):
            s0 = .11 - (.035 * z0 / h); s1 = .11 - (.035 * z1 / h)
            a.beam((p[0] * s0, p[1] * s0, z0), (q[0] * s1, q[1] * s1, z1), .004, 'timber', segs=4)
    for k in range(7): a.box((.105, -.06 + k * .02 * 0, .02 + k * .05), (.006, .05, .006), 'gun', bevel=0)   # ladder rungs
    for s in (-1, 1): a.beam((.105, s * .025, 0), (.105, s * .025, .37), .003, 'gun', segs=4)
    a.box((0, 0, h + .006), (.23, .23, .014), 'concrete2', bevel=.003)                  # floor
    for (x0, y0, x1, y1) in ((-.10, .10, .10, .10), (.10, -.10, .10, .10), (-.10, -.10, -.10, .10)):
        bag_line(a, x0, y0, x1, y1, rows=2, z0=h + .013)
    for sx, sy in ((-1, -1), (1, -1), (1, 1), (-1, 1)):
        a.beam((sx * .105, sy * .105, h + .01), (sx * .105, sy * .105, h + .13), .005, 'timber', segs=4)
    a.prism([(-.15, -.15), (.15, -.15), (.15, .15), (-.15, .15)], 'z', h + .13, h + .145, 'roofm', bevel=.003, inset=(.75, .75))
    a.box((0, 0, h + .15), (.13, .13, .012), 'roofm', bevel=.002)
    barrel(a, (0, .09, h + .07), (0, 1, 0), .10, .009, .007)                             # MG
    a.box((0, .085, h + .065), (.03, .05, .025), 'gun', bevel=.003)
    a.cyl((-.08, .09, h + .14), (0, 1, -.2), .02, .024, .03, 'gun', segs=10, bevel=0)   # searchlight
    a.cyl((-.08, .121, h + .134), (0, 1, -.2), .021, .021, .003, 'window', segs=10, bevel=0)
    save(a)
    wall(t, 0, 0, .26, .26)
    mark(t, 0, .107, h + .03, .1, .025, .006)

def bunker():
    """A low octagonal pillbox in an earth berm: firing slits all round, an entrance trench at the back."""
    t = 'bunker'; a = Asset('Def_' + t)
    ring_band(a, .25, .38, -.02, .05, 'earth', segs=16, taper=.78)                      # berm
    a.prism(polygon(0, 0, .27, 8, math.pi / 8), 'z', -.02, .13, 'concrete', bevel=.008, inset=(.86, .86))
    a.prism(polygon(0, 0, .265, 8, math.pi / 8), 'z', .13, .175, 'concrete2', bevel=.01, inset=(.92, .92))
    a.prism(polygon(0, 0, .17, 8, math.pi / 8), 'z', .175, .195, 'concrete', bevel=.006, inset=(.85, .85))
    for k in range(5):                                                                 # slits (front five faces)
        ang = (k - 2) * math.tau / 8
        obox(a, math.sin(ang) * .228, math.cos(ang) * .228, .075, .098, .13, .03, ang, 'slit', bevel=0)
        obox(a, math.sin(ang) * .238, math.cos(ang) * .238, .068, .074, .15, .03, ang, 'concrete2', bevel=0)
    barrel(a, (0, .2, .086), (0, 1, 0), .1, .01, .008)
    # rear entrance: a short sandbagged trench
    a.box((0, -.33, .0), (.08, .16, .01), 'earth', bevel=0)
    bag_line(a, -.06, -.26, -.06, -.42, rows=2); bag_line(a, .06, -.26, .06, -.42, rows=2)
    a.box((0, -.235, .05), (.07, .01, .09), 'slit', bevel=0)
    chevron_plate(a, t, 0, .245, .155)
    save(a)
    wall(t, 0, 0, .5, .5); wall(t, 0, 0, .5, .5, math.pi / 4)
    mark(t, 0, 0, .197, .12, .006, .12)

def at_base():
    """Anti-armor emplacement: a sandbag and earth revetment ring open at the back, ready ammunition."""
    t = 'turret'; a = Asset('Def_at_base')
    ring_band(a, .23, .33, -.02, .045, 'earth', segs=18, taper=.82)
    a.cyl((0, 0, -.02), 'z', .235, .235, .032, 'concrete2', segs=18, bevel=0)           # gun floor
    bag_arc(a, .24, -2.3, 2.3, rows=3)
    crates(a, -.12, -.17, 2); crates(a, .08, -.17, 1)
    a.cyl((0, 0, .012), 'z', .1, .1, .012, 'gun', segs=16, bevel=0)                     # turntable ring
    chevron_plate(a, t, 0, .305, .04)
    save(a)
    wall(t, 0, 0, .52, .52)
    mount(t, 0, 0, .024)

def aa_base():
    """AA battery: an octagonal concrete platform behind a sandbag parapet, ready racks and a director."""
    t = 'aa_battery'; a = Asset('Def_aa_base')
    a.prism(polygon(0, 0, .30, 8, math.pi / 8), 'z', -.03, .04, 'concrete2', bevel=.006)
    for k in range(8):
        a0 = k * math.tau / 8 + .12; a1 = (k + 1) * math.tau / 8 - .12
        if k == 4: continue                                                          # rear gap
        bag_arc(a, .265, a0, a1, rows=2, z0=.04)
    for k in range(3):                                                               # shell racks
        ang = math.pi + (k - 1) * .5
        obox(a, math.sin(ang) * .19, math.cos(ang) * .19, .04, .085, .07, .03, ang, 'olive', bevel=.003)
        for j in range(4): a.cyl((math.sin(ang) * .19 + (j - 1.5) * .014 * math.cos(ang), math.cos(ang) * .19 - (j - 1.5) * .014 * math.sin(ang), .085), 'z', .005, .004, .025, 'hazard', segs=6, bevel=0)
    a.cyl((0, 0, .04), 'z', .11, .11, .014, 'gun', segs=16, bevel=0)
    chevron_plate(a, t, 0, .29, .07)
    save(a)
    wall(t, 0, 0, .56, .56); wall(t, 0, 0, .56, .56, math.pi / 4)
    mount(t, 0, 0, .054)

def mg_base():
    """Perimeter turret: a squat concrete plinth with a sandbag collar."""
    t = 'city_turret'; a = Asset('Def_mg_base')
    a.prism(polygon(0, 0, .16, 6, math.pi / 6), 'z', -.03, .07, 'concrete', bevel=.006, inset=(.88, .88))
    bag_arc(a, .175, -2.5, 2.5, rows=2)
    a.cyl((0, 0, .07), 'z', .07, .07, .01, 'gun', segs=12, bevel=0)
    chevron_plate(a, t, 0, .135, .045)
    save(a)
    wall(t, 0, 0, .26, .26)
    mount(t, 0, 0, .08)

def fort():
    """Outpost: a hexagonal earth-and-concrete star fort, bastion towers, a central blockhouse with a gun."""
    t = 'fort'; a = Asset('Def_' + t)
    outer = polygon(0, 0, .47, 6, math.pi / 6)
    for k in range(6):                                                              # curtain walls
        (x0, y0), (x1, y1) = outer[k], outer[(k + 1) % 6]
        ang = math.atan2(x1 - x0, y1 - y0); L = math.hypot(x1 - x0, y1 - y0)
        mx, my = (x0 + x1) / 2, (y0 + y1) / 2
        if k == 3:                                                                   # the gate side
            for s in (-1, 1):
                ox, oy = mx + math.sin(ang) * s * L * .32, my + math.cos(ang) * s * L * .32
                obox(a, ox, oy, -.02, .10, .06, L * .36, ang, 'concrete', bevel=.006)
            continue
        obox(a, mx, my, -.02, .10, .065, L * .86, ang, 'concrete', bevel=.006)
        obox(a, mx * 1.08, my * 1.08, -.02, .045, .07, L * .9, ang, 'earth', bevel=.01)
    for k, (x, y) in enumerate(outer):                                              # bastions
        a.prism(polygon(x, y, .075, 6, math.pi / 6), 'z', -.02, .15, 'concrete2', bevel=.006)
        a.prism(polygon(x, y, .08, 6, math.pi / 6), 'z', .15, .165, 'concrete', bevel=.004)
    a.cyl((0, 0, -.02), 'z', .41, .41, .025, 'earth', segs=6, bevel=0)                 # inner yard
    a.prism(polygon(0, 0, .17, 8, math.pi / 8), 'z', 0, .17, 'concrete', bevel=.008)   # blockhouse
    a.prism(polygon(0, 0, .175, 8, math.pi / 8), 'z', .17, .19, 'concrete2', bevel=.004)
    for k in range(8):
        ang = k * math.tau / 8
        obox(a, math.sin(ang) * .165, math.cos(ang) * .165, .10, .12, .08, .02, ang, 'slit', bevel=0)
    crates(a, .17, -.2, 2); crates(a, -.25, .08, 2)
    a.cyl((-.22, -.14, 0), 'z', .007, .006, .5, 'concrete2', segs=6, bevel=0)
    chevron_plate(a, t, 0, .175, .145)
    save(a)
    for k in range(6):
        (x0, y0), (x1, y1) = outer[k], outer[(k + 1) % 6]
        ang = math.atan2(x1 - x0, y1 - y0)
        if k != 3: wall(t, (x0 + x1) / 2, (y0 + y1) / 2, .07, math.hypot(x1 - x0, y1 - y0) * .86, ang)
    wall(t, 0, 0, .34, .34); wall(t, 0, 0, .34, .34, math.pi / 4)
    flag(t, -.22, -.14, .5)
    mark(t, 0, 0, .192, .12, .006, .12)
    mount(t, 0, 0, .19)

def sensor_post():
    t = 'sensor_post'; a = Asset('Def_' + t)
    a.prism(polygon(0, 0, .22, 8, math.pi / 8), 'z', -.03, .015, 'concrete2', bevel=.004)
    for sx, sy in ((-1, -1), (1, -1), (1, 1), (-1, 1)):
        a.beam((sx * .06, sy * .06, 0), (sx * .02, sy * .02, .55), .005, 'gun', segs=4)
    for k in range(7):
        z = .02 + k * .075; s = .06 - .04 * z / .55
        for (p, q) in (((-1, -1), (1, 1)), ((1, -1), (-1, 1))):
            a.beam((p[0] * s, p[1] * s, z), (q[0] * s, q[1] * s, z + .075), .002, 'gun', segs=4)
    a.box((.11, -.08, .055), (.13, .1, .09), 'olive', bevel=.006); a.box((.11, -.08, .104), (.15, .12, .01), 'roofm', bevel=.003)
    bag_arc(a, .2, .6, 2.6, rows=2)
    a.box((0, 0, .555), (.05, .05, .02), 'gun', bevel=.003)
    chevron_plate(a, t, -.06, .16, .04)
    save(a)
    wall(t, .11, -.08, .13, .1)
    mount(t, 0, 0, .57)

def artillery_base():
    t = 'artillery_post'; a = Asset('Def_artillery_base')
    ring_band(a, .30, .42, -.02, .06, 'earth', segs=20, taper=.8)
    a.cyl((0, 0, -.02), 'z', .31, .31, .03, 'concrete2', segs=20, bevel=0)
    bag_arc(a, .31, -2.4, 2.4, rows=3)
    a.prism([(-.12, -.36), (.12, -.36), (.1, -.24), (-.1, -.24)], 'z', -.02, .07, 'concrete', bevel=.006)    # ammo bunker
    a.box((0, -.235, .03), (.06, .01, .05), 'slit', bevel=0)
    crates(a, .16, -.2, 2)
    a.cyl((0, 0, .01), 'z', .13, .13, .01, 'gun', segs=16, bevel=0)
    chevron_plate(a, t, 0, .39, .05)
    save(a)
    wall(t, 0, -.3, .24, .12)
    mount(t, 0, 0, .02)

def repair_point():
    t = 'repair_point'; a = Asset('Def_' + t)
    a.prism([(-.26, -.22), (.26, -.22), (.26, .22), (-.26, .22)], 'z', -.03, .012, 'concrete2', bevel=.006)
    for k in range(6): a.box((-.25 + k * .1, .215, .013), (.05, .012, .002), 'hazard', bevel=0)
    for s in (-1, 1):
        for y in (-.15, .15): a.beam((s * .2, y, 0), (s * .2, y, .3), .009, 'hazard', segs=6)
        a.beam((s * .2, -.15, .3), (s * .2, .15, .3), .008, 'hazard', segs=6)
    a.box((0, 0, .305), (.42, .03, .022), 'hazard', bevel=.003)
    a.box((.05, 0, .26), (.04, .04, .05), 'gun', bevel=.003); a.beam((.05, 0, .235), (.05, 0, .14), .0015, 'gun', segs=4)
    a.box((-.2, -.19, .05), (.09, .06, .1), 'olive', bevel=.005); crates(a, .12, -.19, 2)
    for k in range(2): a.cyl((.22, .02 + k * .05, 0), 'z', .02, .02, .07, 'gun', segs=10, bevel=0)
    chevron_plate(a, t, -.12, .222, .04)
    save(a)
    wall(t, -.2, -.19, .09, .06)

# fb/baseclean (2026-12-24): the perimeter T-wall (Def_wall) is gone with the tier walls behind the base sockets

def trench_post():
    """A trench-side revetment post with a sandbag cap (for the trench renderer)."""
    a = Asset('Def_trench_post')
    a.beam((0, 0, -.06), (0, 0, .07), .008, 'timber', segs=6)
    for k in range(3): obox(a, 0, .01, .0 + k * .02, .02 + k * .02, .05, .03, 0, 'sandbag' if k % 2 else 'sandbag2', bevel=.004)
    save(a, ao=.04)

# ------------------------------------------------------------------ turret heads (pivot at the origin)
# defences agent 2026-12-13: remodelled so each head names its weapon at RTS zoom (the MG head was a plain dome).
# Kept: pivot at the origin, +Y forward, and the muzzle points CityRenderer.Defenses.TryMuzzle uses (forward, up):
# AT .35 (L1) / .39 (L2+), .07; AA .19, .30; MG .20, .045; fort .42, .055; artillery .46, .23.
# Painted olive drab (the client tints the head only faintly with the team colour); bare gun steel; Base atlas tiles.
def gun_tube(a, base, d, length, r0, r1, brake=None, key='gun', segs=10):
    """A gun tube from base along d with an optional muzzle brake ('double' baffles or 'slot')."""
    d = unit(d)
    a.cyl(base, d, r0, r1, length, key, segs=segs, bevel=0)
    tip = tuple(base[i] + d[i] * length for i in range(3))
    if brake == 'double':
        for k in (0, 1):
            p = tuple(tip[i] - d[i] * (.012 + k * .016) for i in range(3))
            a.cyl(p, d, r1 * 1.45, r1 * 1.45, .008, 'gun', segs=10, bevel=0)
        a.cyl(tuple(tip[i] - d[i] * .03 for i in range(3)), d, r1 * 1.15, r1 * 1.15, .03, 'gun', segs=10, bevel=0)
    elif brake == 'slot':
        a.cyl(tuple(tip[i] - d[i] * .024 for i in range(3)), d, r1 * 1.55, r1 * 1.55, .024, 'gun', segs=8, bevel=0)
    return tip

def mg_gun(a, x, y, z, length=.135, jacket=True):
    """A belt-fed MG on the head: receiver, perforated cooling jacket (ribs), slim barrel, flash hider, ammo box."""
    a.box((x, y + .012, z), (.018, .045, .02), 'gun', bevel=.002)
    if jacket:
        a.cyl((x, y + .034, z), 'y', .0105, .0105, .065, 'gun', segs=8, bevel=0)
        for k in range(4): a.cyl((x, y + .042 + k * .015, z), 'y', .0125, .0125, .004, 'steel', segs=8, bevel=0)
    a.cyl((x, y + .034, z), 'y', .0055, .0048, length - .03, 'gun', segs=6, bevel=0)
    a.cyl((x, y + length - .006, z), 'y', .0075, .0075, .012, 'gun', segs=6, bevel=0)

def camo(a, x, y, z, w, d, ang=0., seed=1, keys=('sandpaint', 'darkpaint'), n=3, t=.0015, up=True):
    """fb/defpass3: disruptive paint patches over a flat top (up) or a face: thin plates proud of it, so the pattern reads
    from the command camera (the faces the camera sees are the tops)."""
    import random
    rnd = random.Random(seed)
    for k in range(n):
        u, v = (rnd.random() - .5) * w * .5, (rnd.random() - .5) * d * .5
        pw, pd = w * (.25 + .22 * rnd.random()), d * (.25 + .22 * rnd.random())
        c, s = math.cos(ang), math.sin(ang)
        px, py = x + u * c + v * s, y - u * s + v * c
        if up: obox(a, px, py, z, z + t, pw, pd, ang + (rnd.random() - .5) * .6, keys[k % len(keys)], bevel=0)
        else: obox(a, px, py, z - pd * .5, z + pd * .5, pw, t, ang, keys[k % len(keys)], bevel=0)

def team_mesh(name):
    """fb/defpass3: the head's team-painted panels, a mesh of its own (<head>_team): the client draws it in the team colour
    beside the head (CityRenderer.Defenses AnimateTurrets), so the owner reads from above without tinting the whole gun."""
    return Asset(name + '_team')

def save_team(t):
    if len(t.bm.faces): save(t, ao=.02)

def at_head(level):
    # fb/defpass3: drawn 1.25x by the client (CityRenderer.UpgradeKit HeadScale) so the gun dominates its pit from above;
    # a heavier tube with a thermal sleeve, sand disruptive paint on every top surface, a closed roof plate at level 2, the
    # team panels in Def_at_head<level>_team
    a = Asset('Def_at_head%d' % level); t = team_mesh(a.name)
    L = .31 if level >= 2 else .27
    a.cyl((0, 0, 0), 'z', .09, .086, .018, 'gun', segs=16, bevel=0)                     # race ring
    a.cyl((0, 0, .018), 'z', .072, .062, .02, 'olive', segs=14, bevel=.002)             # pedestal
    camo(a, 0, 0, .038, .1, .1, 0, seed=level * 7 + 1, n=2)
    if level <= 2:
        # cradle with recoil and recuperator cylinders, breech, the long tube with a double-baffle brake
        a.box((0, .0, .056), (.05, .12, .03), 'olive', bevel=.004)
        for s in (-1, 1): a.prism([(-.03, .03), (.04, .03), (.035, .075), (-.02, .075)], 'x', s * .03 - .007, s * .03 + .007, 'olive', bevel=.002)   # trunnion cheeks
        a.box((0, -.07, .062), (.036, .044, .03), 'gun', bevel=.003)                     # breech
        a.box((0, -.07, .0775), (.03, .036, .002), 'rust', bevel=0)                      # worn breech top
        a.cyl((0, .03, .045), 'y', .009, .009, .08, 'steel', segs=8, bevel=0)              # recoil cylinder under the tube
        gun_tube(a, (0, .06, .066), (0, 1, .04), L - .03, .0145, .0105, 'double')
        a.cyl((0, .12, .0684), (0, 1, .04), .0165, .0165, .07, 'sandpaint', segs=10, bevel=0)   # thermal sleeve
        # gun shield: a split, angled armour plate with a sloped top lip and a sight window, sand patches over the olive
        w = .22 if level == 1 else .25
        for s in (-1, 1):
            obox(a, s * w * .3, .1, .012, .125, w * .42, .012, s * -.32, 'olive', bevel=.003)
            obox(a, s * w * .3, .095, .125, .138, w * .4, .03, s * -.32, 'olive', bevel=.002)
            camo(a, s * w * .3, .095, .138, w * .38, .028, s * -.32, seed=level * 11 + s, n=2)
            camo(a, s * w * .3 + math.sin(s * -.32) * .0075, .1 + math.cos(s * -.32) * .0075, .07, w * .4, .09, s * -.32, seed=level * 13 + s, n=2, up=False)
            obox(t, s * w * .3 - math.sin(s * -.32) * .011, .095 - math.cos(s * -.32) * .011, .1381, .1396, w * .34, .007, s * -.32, 'team', bevel=0)
        obox(a, .045, .1, .085, .1, .02, .016, 0, 'slit', bevel=0)
        if level == 2:                                                                     # side wings and a roof plate: a closed shield
            for s in (-1, 1): a.prism([(-.06, .012), (.08, .012), (.07, .11), (-.02, .085)], 'x', s * .118 - .006, s * .118 + .006, 'olive', bevel=.003)   # sloped side wings
            a.prism([(-.12, -.02), (.12, -.02), (.12, .075), (-.12, .075)], 'z', .108, .116, 'olive', bevel=.002)   # the roof plate
            camo(a, 0, .025, .116, .22, .09, 0, seed=31, n=4)
            obox(t, 0, -.012, .1162, .1177, .2, .012, 0, 'team', bevel=0)
        a.box((.04, -.02, .095), (.012, .03, .02), 'gun', bevel=.002)                      # sight
        for (x, y) in [(-.075, -.06), (.075, -.07)]: a.box((x, y, .045), (.032, .024, .022), 'olive2', bevel=.002)   # ready rounds
        obox(t, 0, -.07, .0785, .0795, .03, .008, 0, 'team', bevel=0)                      # stencil on the breech
    else:
        # level 3: a low armoured wedge turret round the long gun, coax MG and a sight head: a tank destroyer's mount
        a.prism([(-.095, -.1), (.095, -.1), (.105, .04), (.058, .115), (-.058, .115), (-.105, .04)], 'z', .035, .105, 'olive', bevel=.005, inset=(.86, .82))
        camo(a, 0, .0, .1052, .15, .16, 0, seed=41, n=5)
        a.box((0, -.115, .07), (.16, .045, .055), 'olive', bevel=.004)                     # bustle
        obox(t, 0, -.12, .0976, .0991, .14, .016, 0, 'team', bevel=0)
        a.box((0, .11, .07), (.055, .032, .048), 'olive', bevel=.004)                       # mantlet
        gun_tube(a, (0, .115, .07), (0, 1, .02), L - .02, .015, .011, 'double')
        a.cyl((0, .17, .0711), (0, 1, .02), .0175, .0175, .07, 'sandpaint', segs=10, bevel=0)   # thermal sleeve
        a.cyl((.028, .12, .062), 'y', .004, .004, .04, 'gun', segs=6, bevel=0)              # coax
        a.box((-.042, .0, .113), (.032, .036, .018), 'gun', bevel=.003)                      # sight head
        a.cyl((.047, -.03, .105), 'z', .021, .019, .012, 'olive', segs=10, bevel=0)         # hatch
        obox(t, .047, -.03, .117, .1185, .022, .022, .785, 'team', bevel=0)
        for s in (-1, 1): a.box((s * .1, -.02, .085), (.013, .065, .032), 'olive2', bevel=.002)   # stowage
        for s in (-1, 1): a.box((s * .1, -.02, .1015), (.012, .06, .002), 'sandpaint', bevel=0)
    save(a); save_team(t)

def aa_pack(a, x, d, rows, cols, base_y, base_z, length, key='olive'):
    """aircombat 2026-12-28 (user: "All AA should launch small missiles"): a pack of rows x cols missile tubes along d
    (raised at the mount's elevation), centred across at x, from (base_y, base_z) on the trunnion axis: tubes, a frame
    band near each end and a dark mouth with a frangible cover on every tube (the missiles leave the front face)."""
    r, gap = .0135, .029
    n = (0, -d[2], d[1])                       # across the pack, perpendicular to d in the y-z plane
    for i in range(cols):
        for j in range(rows):
            cx = x + (i - (cols - 1) / 2) * gap
            o = (j - (rows - 1) / 2) * gap
            b = (cx, base_y + n[1] * o, base_z + n[2] * o)
            a.cyl(b, d, r, r, length, key, segs=10, bevel=0)
            tip = tuple(b[k] + d[k] * length for k in range(3))
            a.cyl(tip, d, r * .82, r * .82, .004, 'gun', segs=10, bevel=0)
    for t in (.05, length - .04):              # the frame bands round the pack
        c = (x, base_y + d[1] * t, base_z + d[2] * t)
        w = cols * gap + .006
        h = rows * gap + .006
        for j in (-1, 1):
            e = (c[0], c[1] + n[1] * j * h / 2, c[2] + n[2] * j * h / 2)
            a.cyl((e[0] - w / 2, e[1], e[2]), 'x', .0035, .0035, w, 'gun', segs=4, bevel=0)
        for i in (-1, 1):
            a.cyl((c[0] + i * w / 2, c[1] - n[1] * h / 2, c[2] - n[2] * h / 2), n, .0035, .0035, h, 'gun', segs=4, bevel=0)

def aa_head(level):
    # fb/defpass3 (user: "the AA should look more like a SAM site"): a trainable SAM launcher, the missiles in plain sight on
    # their rails (white bodies, dark radomes, a red band): two at level 1, four at 2, six at 3, an optical tracker from 2 and
    # a tracking radar dish on the yoke at 3. The pivot, the AA kind and the muzzle point (the missile tips, CityRenderer.
    # Defenses TryMuzzle: forward .10, up .18) follow se_sam. Also on the headquarters' roof (Def_aa_head2/3).
    a = Asset('Def_aa_head%d' % level); t = team_mesh(a.name)
    n = 1 if level == 1 else 2 if level == 2 else 3
    se_sam.launcher(a, n, team=t)
    for s in (-1, 1): a.box((s * .07, -.06, .03), (.03, .04, .018), 'lgrey2', bevel=.002)    # cable boxes on the drum
    a.box((0, -.085, .05), (.05, .02, .03), 'lgrey2', bevel=.002)                             # the operator's display
    a.box((0, -.0955, .055), (.036, .002, .016), 'window', bevel=0)
    if level >= 2:                                                                            # optical tracker over the yoke
        a.box((.075, .0, .145), (.026, .03, .024), 'lgrey2', bevel=.002)
        a.cyl((.075, .016, .147), 'y', .008, .008, .004, 'window', segs=8, bevel=0)
        a.beam((.075, 0, .128), (.075, 0, .134), .004, 'gun', segs=4)
    if level >= 3:                                                                            # the tracking radar on a mast behind
        se_sam.dish(a, (0, -.075, .2), (0, .7, .55), .048, mast_from=(0, -.07, .05))
    save(a); save_team(t)

def mg_head(level):
    a = Asset('Def_mg_head%d' % level)
    # an armoured MG turret: a faceted, sloped box with a front mantlet, roof hatch and vision block (no dome)
    a.prism(polygon(0, -.005, .072, 8, math.pi / 8), 'z', 0, .07, 'olive', bevel=.005, inset=(.74, .72))
    a.cyl((0, -.03, .07), 'z', .022, .02, .01, 'olive', segs=10, bevel=0)                   # commander's hatch
    a.box((0, .035, .074), (.03, .01, .01), 'slit', bevel=0)                                 # vision block
    a.box((0, .058, .045), (.05 if level == 1 else .07, .022, .032), 'olive', bevel=.004)  # mantlet
    xs = (0,) if level == 1 else (-.018, .018)
    for x in xs: mg_gun(a, x, .06, .045, .14)
    for x in xs: a.box((x + (.028 if x >= 0 else -.028), .02, .03), (.022, .03, .022), 'olive2', bevel=.002)   # ammo boxes
    if level >= 3:
        obox(a, 0, .1, .012, .075, .15, .01, 0, 'olive', bevel=.003)                     # gun shield
        for s in (-1, 1): obox(a, s * .07, .085, .012, .07, .04, .01, s * -.5, 'olive', bevel=.002)
        a.cyl((-.06, .0, .08), (0, 1, -.12), .016, .019, .026, 'olive', segs=10, bevel=0)  # searchlight
        a.cyl((-.06, .026, .077), (0, 1, -.12), .017, .017, .003, 'lamp', segs=10, bevel=0)
    save(a)

def fort_head():
    a = Asset('Def_fort_head')
    # a heavy casemate turret: a faceted concrete-and-steel cupola, the gun in a ball mantlet, periscopes
    a.prism(polygon(0, 0, .125, 8, math.pi / 8), 'z', 0, .075, 'olive', bevel=.006, inset=(.78, .78))
    a.prism(polygon(0, 0, .09, 8, math.pi / 8), 'z', .075, .083, 'gun', bevel=.002)
    a.lathe([(0, -.03), (.036, -.026), (.04, 0), (.034, .02), (0, .026)], 'y', 'olive', segs=12, center=(0, .1, .045))   # ball mantlet
    gun_tube(a, (0, .11, .045), (0, 1, .03), .31, .016, .012, 'slot')
    for s in (-1, 1): a.cyl((s * .05, -.03, .08), 'z', .007, .007, .022, 'gun', segs=6, bevel=0)
    a.cyl((-.05, -.06, .083), 'z', .022, .022, .01, 'olive', segs=10, bevel=0)
    save(a)

def artillery_head():
    # fb/defpass3: drawn 1.15x by the client; sand-and-brown disruptive paint over the olive on every top surface, a heavier
    # tube with a thermal sleeve, aiming poles at the trails, the team panels in Def_artillery_head_team
    a = Asset('Def_artillery_head'); t = team_mesh(a.name)
    a.cyl((0, 0, 0), 'z', .125, .115, .02, 'gun', segs=18, bevel=0)                         # turntable
    a.box((0, -.01, .04), (.1, .16, .04), 'olive', bevel=.005)                              # carriage
    camo(a, 0, -.01, .06, .1, .16, 0, seed=51, n=3)
    for s in (-1, 1):                                                                       # trails/outriggers with spades
        a.beam((s * .04, -.06, .03), (s * .1, -.19, .012), .012, 'olive', segs=4)
        a.box((s * .102, -.198, .012), (.042, .013, .032), 'gun', bevel=.002)
        a.prism([(-.06, .03), (.07, .03), (.085, .13), (-.02, .12)], 'x', s * .055 - .009, s * .055 + .009, 'olive', bevel=.003)   # cradle cheeks
        a.beam((s * .06, -.05, .05), (s * .06, .05, .11), .009, 'steel', segs=6)              # equilibrators
    d = unit((0, 1, .36))
    a.cyl((0, .0, .09), d, .032, .032, .1, 'olive', segs=10, bevel=0)                        # cradle sleeve
    for zo in (-.028, .028):                                                                # recoil and recuperator cylinders
        a.cyl((0, .0 + d[1] * .02, .09 + zo * .7 + d[2] * .02), d, .011, .011, .14, 'gun', segs=8, bevel=0)
    a.box((0, -.04, .08), (.055, .065, .055), 'gun', bevel=.004)                             # breech block
    a.box((0, -.04, .1085), (.045, .05, .002), 'rust', bevel=0)
    gun_tube(a, (0, .08, .09), d, .40, .023, .017, 'double')
    a.cyl(tuple((0, .08, .09)[i] + d[i] * .1 for i in range(3)), d, .026, .026, .09, 'sandpaint', segs=10, bevel=0)   # thermal sleeve
    for s in (-1, 1):                                                                        # split shield, camouflaged
        obox(a, s * .072, .07, .02, .155, .095, .012, s * -.25, 'olive', bevel=.004)
        obox(a, s * .072, .066, .155, .162, .093, .024, s * -.25, 'olive', bevel=.002)
        camo(a, s * .072, .066, .162, .09, .022, s * -.25, seed=60 + s, n=2)
        camo(a, s * .072 + math.sin(s * -.25) * .007, .07 + math.cos(s * -.25) * .007, .09, .095, .12, s * -.25, seed=62 + s, n=3, up=False)
        obox(t, s * .072 - math.sin(s * -.25) * .009, .066 - math.cos(s * -.25) * .009, .1621, .1636, .08, .006, s * -.25, 'team', bevel=0)
    a.box((-.065, -.11, .05), (.045, .055, .032), 'olive2', bevel=.003)                      # ammo tray
    a.box((-.065, -.11, .0665), (.04, .05, .002), 'sandpaint', bevel=0)
    obox(t, 0, -.04, .1091, .1105, .04, .01, 0, 'team', bevel=0)                             # the breech stencil
    for s in (-1, 1):                                                                        # aiming poles, red and white
        for k in range(3): a.cyl((s * .13, -.2, .0 + k * .03), 'z', .0035, .0035, .03, 'mband' if k % 2 else 'missile', segs=5, bevel=0)
    save(a); save_team(t)

def build_all():
    barricade(); guard_post(); bunker(); at_base(); aa_base(); mg_base(); fort(); sensor_post(); artillery_base(); repair_point()
    trench_post()
    for lv in (1, 2, 3): at_head(lv); aa_head(lv); mg_head(lv)
    fort_head(); artillery_head()

build_all()
with open(os.path.join(OUT, 'DefenseLayout.txt'), 'w') as fh: fh.write('\n'.join(layout) + '\n')
# 2026-12-12 (art round 2, client-perf request): <name>_lod1 / _lod2 of every body and head, same frame, footprint and
# mount (se_lod.export_lods re-runs the builders in the cheap-part mode; the layout records are not rewritten).
import se_lod
_snap = list(layout), list(built)
se_lod.export_lods(build_all)
layout[:], built[:] = _snap
print('[se] wrote %d defense models and %d layout records to %s' % (len(built), len(layout), OUT))
