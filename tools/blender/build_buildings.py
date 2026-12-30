# Shattered Empires — every gameplay building, with destruction stages and LODs (se_buildkit).
#   headless:  "<blender.exe>" -b --factory-startup --python-exit-code 1 --python tools/blender/build_buildings.py -- <models dir> [names...]
# Frame: x right, +Y = the building's front (Unity +Z; it faces the headquarters), Z up, map units; a base parcel is
# about 1.0 x 0.9 and a storey 0.12. The client mirrors layout x (a recipe's +lx is the model's -X).
#
# Writes, per building key K (the layout type the client draws):
#   Bld_K_s0 .. Bld_K_s3   intact / damaged / heavily damaged / destroyed (SEM1, rigid)
#   Bld_K_sN_lo            a lower level of detail where the stage mesh is heavy (> LOD_TRIS triangles)
#   BuildingLayout.txt     layout records for every key (format of BaseLayout.txt plus roof / accent / band / beacon,
#                          and an "@N" suffix: drawn while the stage is <= N)
#   tools/blender/BuildingStats.txt   triangle counts per building, stage and LOD
# Collision walls are copied unchanged from the previous models (BaseLayout / DefenseLayout) or, for the four
# facilities that were module recipes, from the rectangles the client recorded for them (server/sim/actionFootprints.json
# for the airfield and missile silo), so no collision footprint changes.
import bpy, bmesh, sys, os, math, importlib, time
HERE = os.path.dirname(os.path.abspath(__file__)) if '__file__' in globals() else r"D:/Projects/shattered_empires/tools/blender"
sys.path.insert(0, HERE)
import se_meshkit; importlib.reload(se_meshkit)
import se_buildkit; importlib.reload(se_buildkit)
from se_meshkit import PAL, CONCRETE, BRICK, SHEET, ASPHALT, FABRIC, PLAIN, GLASS, SOIL, ARMOR, ROCK
from se_buildkit import Rec, realize, blasts_for, finalize_palette, BASE_ATLAS
import se_lod, struct

args = sys.argv[sys.argv.index('--') + 1:] if '--' in sys.argv else []
OUT = SE_OUT if 'SE_OUT' in globals() else (args[0] if args else os.path.join(os.getcwd(), 'out'))
# --lods-only (2026-12-12): keep the existing stage meshes and layout, (re)write only the _lo and _lod2 levels.
LODS_ONLY = '--lods-only' in args
args = [x for x in args if x != '--lods-only']
ONLY = set(args[1:])
# live Blender (base-art 2026-12-12): SE_ONLY = names to build, SE_NOBUILD = define the recipes and stop (a preview
# driver then calls realize() itself)
if 'SE_ONLY' in globals(): ONLY = set(SE_ONLY)
NOBUILD = bool(globals().get('SE_NOBUILD'))
os.makedirs(OUT, exist_ok=True)
LOD_TRIS = 1400   # a stage heavier than this gets a _lo (level 1); was 2600, which left most damaged stages without one
# _lod2 (every stage, art round 2): the _lo build with parts under min_long / thinner than min_thin dropped, then a
# gentle collapse toward LOD2_SHARE of the stage (never below half of what is left): roofs, walls and the silhouette.
LOD2_SHARE, LOD2_LONG, LOD2_THIN = .08, .09, .018

PAL.update({
    # base-art 2026-12-12: weathered, less pale; the Base atlas tiles (se_buildkit.BASE_ATLAS) add stains and streaks on top
    'concrete': ((.70, .69, .65), CONCRETE), 'concrete2': ((.58, .58, .55), CONCRETE), 'concrete3': ((.76, .75, .71), CONCRETE),
    'brick': ((.66, .56, .46), BRICK), 'brickr': ((.62, .42, .34), BRICK),
    'roofm': ((.60, .63, .61), SHEET), 'roofl': ((.50, .50, .48), CONCRETE), 'siding': ((.60, .63, .60), SHEET),
    'sidingd': ((.42, .45, .44), SHEET), 'tarmac': ((.34, .35, .34), ASPHALT),
    # base-art 2026-12-13: grimy, dark glass (bright sky-blue panes read toy-like from above)
    'window': ((.20, .23, .24), GLASS), 'glassb': ((.26, .30, .31), GLASS),
    'sandbag': ((.64, .58, .45), FABRIC), 'sandbag2': ((.58, .53, .41), FABRIC), 'sandbag3': ((.55, .52, .43), FABRIC), 'sandbag_mud': ((.43, .37, .28), FABRIC), 'gabion': ((.56, .52, .42), FABRIC),
    'olive2': ((.40, .44, .32), PLAIN), 'camo_brown': ((.40, .33, .24), PLAIN), 'olive': ((.47, .51, .38), ARMOR), 'hazard': ((.64, .54, .30), PLAIN),
    'rust': ((.55, .37, .26), SHEET), 'crate': ((.50, .38, .24), PLAIN), 'earth': ((.50, .43, .32), SOIL),
    'timber': ((.52, .40, .27), PLAIN), 'gun': ((.30, .31, .30), ARMOR), 'slit': ((.08, .08, .08), PLAIN),
    'white': ((.84, .84, .81), PLAIN), 'stripe': ((.84, .83, .78), PLAIN), 'ore': ((.46, .36, .28), SOIL), 'coal': ((.20, .19, .18), SOIL),
    'grass': ((.40, .47, .30), SOIL),
    # 0.8.1 polish: sod on the defences' berms and roofs (the 'grass' tufts read as bright green squares in game)
    'sod': ((.27, .28, .19), SOIL),
    # fb/defpass3 (2026-12-28): the defences' wear and the SAM site (build_defense_bodies.py): pale worn edges on concrete, soot,
    # the launchers' grey and the missiles (white, dark radome, red band), sand disruptive paint
    'conc_edge': ((.71, .70, .66), CONCRETE), 'soot': ((.25, .24, .22), CONCRETE), 'lgrey': ((.58, .60, .56), ARMOR),
    'lgrey2': ((.47, .49, .46), ARMOR), 'missile': ((.90, .90, .87), ARMOR), 'mnose': ((.22, .23, .24), ARMOR),
    'mband': ((.70, .18, .12), PLAIN), 'sandpaint': ((.66, .58, .41), PLAIN), 'cable': ((.20, .20, .19), ARMOR),
    # per-type roof families, so the halls read apart by colour as well as shape
    'roof_bar': ((.44, .50, .36), SHEET),      # barracks: olive-green corrugated gables
    'roof_veh': ((.48, .53, .57), SHEET),      # vehicle works: blue-grey sawtooth
    'roof_hvy': ((.56, .40, .33), SHEET),      # heavy weapons: oxide red
    'roof_air': ((.56, .57, .55), SHEET),      # airfield: pale arched hangars
    'roof_gen': ((.36, .38, .38), SHEET),      # generator: dark
    'roof_dep': ((.60, .49, .36), SHEET),      # processor: ochre
    'roof_lab': ((.62, .62, .60), CONCRETE),   # lab: white
    'crane': ((.68, .54, .26), PLAIN),
    # base-art 2026-12-12: the command post's weathered concrete, tar roofs and deck kit
    'apron': ((.50, .49, .46), CONCRETE), 'conc_d': ((.47, .46, .43), CONCRETE),
    'conc_hq': ((.60, .59, .55), CONCRETE), 'conc_hq2': ((.53, .52, .49), CONCRETE),
    'roof_tar': ((.30, .30, .29), ASPHALT), 'door': ((.28, .30, .27), ARMOR), 'camonet': ((.36, .38, .27), FABRIC),
    'drum': ((.34, .38, .27), ARMOR),
    # forward base (2026-12-30): the headquarters' pale concrete, its trim, roof decks and dark teal glass; the radar dome
    'hq_wall': ((.74, .72, .66), CONCRETE), 'hq_trim': ((.63, .61, .56), CONCRETE), 'hq_deck': ((.60, .585, .54), CONCRETE),
    'hq_glass': ((.16, .30, .36), GLASS), 'radome': ((.86, .86, .82), PLAIN),
    # roof emblems: a dark bevelled rim, the facility's accent (FacilityAccent, toned down) and a white sign
    'emb_rim': ((.22, .23, .23), PLAIN), 'emb_ink': ((.70, .69, .65), PLAIN),
    'acc_barracks': ((.42, .72, .36), PLAIN), 'acc_motor_works': ((.32, .52, .86), PLAIN), 'acc_heavy_weapons': ((.84, .30, .25), PLAIN),
    'acc_airfield': ((.58, .80, .90), PLAIN), 'acc_power_plant': ((.92, .78, .22), PLAIN), 'acc_depot': ((.92, .56, .20), PLAIN),
    'acc_advanced_lab': ((.26, .80, .70), PLAIN), 'acc_missile_silo': ((.86, .34, .66), PLAIN),
})
# base-art 2026-12-12/13: the emblems are stencilled roof signs, not neon: every accent pulled 70 % toward a faded grey
for _k in [k for k in PAL if k.startswith('acc_')]:
    (_r, _g, _b), _s = PAL[_k]
    PAL[_k] = ((_r * .3 + .44 * .7, _g * .3 + .44 * .7, _b * .3 + .41 * .7), _s)
finalize_palette()

BUILT = []

# ------------------------------------------------------------------ helpers (all on a Rec)
def rounded_outline(cx, cy, w, d, r, n=4):
    pts = []
    for (sx, sy, a0) in ((1, -1, -90), (1, 1, 0), (-1, 1, 90), (-1, -1, 180)):
        ox, oy = cx + sx * (w / 2 - r), cy + sy * (d / 2 - r)
        for k in range(n + 1):
            ang = math.radians(a0 + 90 * k / n)
            pts.append((ox + math.cos(ang) * r, oy + math.sin(ang) * r))
    return pts

def polygon(cx, cy, r, n, phase=0.):
    return [(cx + math.sin(phase + k * math.tau / n) * r, cy + math.cos(phase + k * math.tau / n) * r) for k in range(n)]

def plinth(a, cx, cy, w, d):
    a.prism(rounded_outline(cx, cy, w, d, .09), 'z', -.13, .01, 'concrete2', bevel=.008, role='ground')

def pad(a, cx, cy, w, d, key='tarmac'):
    a.box((cx, cy, .013), (w, d, .006), key, bevel=0, role='ground')

def windows(a, cx, cy, w, d, z0, floors, storey, n, sides=('front', 'back'), key='window'):
    for f in range(floors):
        z = z0 + storey * (f + .55)
        for k in range(n):
            x = cx - w / 2 + (k + .5) * w / n
            if 'front' in sides: a.box((x, cy + d / 2 + .003, z), (w / n * .55, .006, storey * .42), key, bevel=0)
            if 'back' in sides: a.box((x, cy - d / 2 - .003, z), (w / n * .55, .006, storey * .42), key, bevel=0)

def side_windows(a, cx, cy, w, d, z0, floors, storey, n, sides=('left', 'right'), key='window'):
    for f in range(floors):
        z = z0 + storey * (f + .55)
        for k in range(n):
            y = cy - d / 2 + (k + .5) * d / n
            if 'right' in sides: a.box((cx + w / 2 + .003, y, z), (.006, d / n * .55, storey * .42), key, bevel=0)
            if 'left' in sides: a.box((cx - w / 2 - .003, y, z), (.006, d / n * .55, storey * .42), key, bevel=0)

def gable_x(a, x0, x1, cy, depth, zeave, ridge, key, oh=.02):
    """A pitched roof whose ridge runs along x."""
    a.prism([(cy - depth / 2 - oh, zeave), (cy + depth / 2 + oh, zeave), (cy, ridge)], 'x', x0 - oh, x1 + oh, key, bevel=.003)

def gable_y(a, y0, y1, cx, width, zeave, ridge, key, oh=.02):
    a.prism([(cx - width / 2 - oh, zeave), (cx + width / 2 + oh, zeave), (cx, ridge)], 'y', y0 - oh, y1 + oh, key, bevel=.003)

def parapet_roof(a, cx, cy, w, d, z, key='roofl', lip='concrete2'):
    a.box((cx, cy, z + .006), (w - .01, d - .01, .012), key, bevel=0)
    for s in (-1, 1):
        a.box((cx, cy + s * (d / 2 - .006), z + .018), (w, .012, .024), lip, bevel=.002)
        a.box((cx + s * (w / 2 - .006), cy, z + .018), (.012, d, .024), lip, bevel=.002)

def roller_door(a, x, y, w, h, frame='hazard'):
    a.box((x, y + .004, h / 2 + .01), (w, .008, h), 'sidingd', bevel=0)
    for r in range(int(h / .028)): a.box((x, y + .009, .02 + r * .028), (w, .004, .004), 'siding', bevel=0)
    for s in (-1, 1): a.box((x + s * (w / 2 + .008), y + .006, h / 2 + .01), (.014, .012, h + .02), frame, bevel=0)
    a.box((x, y + .008, h + .025), (w + .03, .014, .016), frame, bevel=0)

def hvac(a, x, y, z):
    a.box((x, y, z + .025), (.09, .07, .05), 'siding', bevel=.005)
    a.cyl((x, y, z + .05), 'z', .025, .025, .006, 'grille', segs=12, bevel=0)

def floodlight(a, x, y, h=.42, role=None):
    a.cyl((x, y, 0), 'z', .01, .008, h, 'steel', segs=8, bevel=0, role=role)
    a.box((x, y + .015, h), (.06, .025, .03), 'dark', bevel=.004)
    a.box((x, y + .029, h), (.05, .003, .022), 'lamp', bevel=0)

def lattice_mast(a, x, y, z0, h, w=.05):
    for sx, sy in ((-1, -1), (1, -1), (1, 1), (-1, 1)):
        a.beam((x + sx * w / 2, y + sy * w / 2, z0), (x + sx * w * .2, y + sy * w * .2, z0 + h), .0035, 'steel')
    for k in range(int(h / .07)):
        z = z0 + k * .07; s = w / 2 * (1 - .6 * k * .07 / h)
        a.beam((x - s, y - s, z), (x + s, y + s, z + .07), .002, 'steel'); a.beam((x + s, y - s, z), (x - s, y + s, z + .07), .002, 'steel')
    a.beam((x, y, z0 + h), (x, y, z0 + h + .12), .0025, 'dark')

def sandbags(a, x, y, length, along_x=True, rows=3):
    # artaudit 2026-12-23: filled bags in running bond (build_defense_bodies dk_bag_run), was a stack of bevelled boxes
    p0, p1 = ((x - length / 2, y), (x + length / 2, y)) if along_x else ((x, y - length / 2), (x, y + length / 2))
    dk_bag_run(a, [p0, p1], rows=rows, seed=int(abs(x * 1000 + y * 100)) & 1023, L=.05, W=.03)

def hesco(a, x, y, n, along_x=True):
    for k in range(n):
        px, py = (x + k * .085, y) if along_x else (x, y + k * .085)
        a.box((px, py, .045), (.08, .08, .09), 'gabion', bevel=.006)

def silo(a, x, y, r, h, key='concrete3', cone=.06, segs=18):
    a.lathe([(0, 0), (r, 0), (r, h), (r * .25, h + cone), (0, h + cone)], 'z', key, segs=segs, center=(x, y, 0))

def hyperboloid(a, x, y, r, h, key='concrete3'):
    """A cooling tower: hyperbolic shell, open throat, dark interior at the top."""
    prof = [(0, 0), (r, 0), (r, .02)]
    for k in range(1, 7):
        t = k / 6
        prof.append((r * (1 - .36 * math.sin(t * math.pi * .72)), .02 + (h - .02) * t))
    top = prof[-1][0]
    prof += [(top * .86, h), (top * .78, h * .82), (0, h * .82)]
    a.lathe(prof, 'z', key, segs=22, center=(x, y, 0))
    a.cyl((x, y, h * .82 + .002), 'z', top * .78, top * .78, .004, 'coal', segs=16, bevel=0)

def conveyor(a, p0, p1, legs=3):
    a.beam(p0, p1, .016, 'sidingd', segs=4)
    a.beam((p0[0], p0[1], p0[2] + .022), (p1[0], p1[1], p1[2] + .022), .004, 'hazard', segs=4)
    for k in range(1, legs + 1):
        t = k / (legs + 1)
        x, y, z = (p0[i] + (p1[i] - p0[i]) * t for i in range(3))
        a.beam((x, y, 0), (x, y, z - .012), .005, 'steel', segs=4)

def dish(a, x, y, z, r, aim=(0, -.4, 1)):
    a.cyl((x, y, z - .05), 'z', .012, .012, .05, 'steel', segs=8, bevel=0)
    a.cyl((x, y, z), aim, r, r * .18, r * .45, 'concrete3', segs=18, bevel=0)

# feedback 2026-12-18 (R44): vehicles parked or on show in a facility are drawn at the size the game draws the real
# units (WorldScale.Vehicle: a tank is about .27 x .26 map units), not at a smaller "model railway" size; k scales them.
UNIT_K = 1.3

def tank(a, x, y, yaw, k=1.):
    """A main battle tank on show (the vehicle works' product); k = 1.3 is the in-game tank's size."""
    s, c = math.sin(yaw), math.cos(yaw)
    def P(u, v): return (x + (u * c + v * s) * k, y + (-u * s + v * c) * k)
    for side in (-1, 1):
        px, py = P(side * .062, 0)
        a.obox(px, py, .012 * k, .052 * k, .034 * k, .21 * k, yaw, 'gun', bevel=.006)
    px, py = P(0, 0)
    a.obox(px, py, .03 * k, .075 * k, .11 * k, .2 * k, yaw, 'olive', bevel=.006)
    tx, ty = P(0, -.02)
    a.cyl((tx, ty, .075 * k), 'z', .045 * k, .04 * k, .035 * k, 'olive', segs=12, bevel=0)
    bx, by = P(0, .02)
    a.cyl((bx, by, .093 * k), (s, c, .02), .007 * k, .006 * k, .16 * k, 'gun', segs=6, bevel=0)

def jet(a, x, y, yaw, key='siding', k=1.):
    s, c = math.sin(yaw), math.cos(yaw)
    def P(u, v): return (x + (u * c + v * s) * k, y + (-u * s + v * c) * k)
    nx, ny = P(0, .13); tx, ty = P(0, -.13)
    a.beam((tx, ty, .04 * k), (nx, ny, .04 * k), .02 * k, key, segs=8)
    a.cyl((nx, ny, .04 * k), (s, c, 0), .02 * k, .002 * k, .05 * k, key, segs=8, bevel=0)
    w = [P(-.13, -.06), P(0, .07), P(.13, -.06), P(0, -.03)]
    a.prism(w, 'z', .036 * k, .044 * k, key, bevel=0)
    tl = [P(-.06, -.14), P(0, -.09), P(.06, -.14)]
    a.prism(tl, 'z', .04 * k, .046 * k, key, bevel=0)
    fx, fy = P(0, -.12)
    a.obox(fx, fy, .045 * k, .1 * k, .008 * k, .06 * k, yaw, key, bevel=0)
    cx_, cy_ = P(0, .06)
    a.obox(cx_, cy_, .05 * k, .068 * k, .022 * k, .06 * k, yaw, 'glassb', bevel=0)
    for su in (-1, 1):                                                       # undercarriage, so it stands on the apron
        px, py = P(su * .04, -.03); a.beam((px, py, 0), (px, py, .036 * k), .003 * k, 'dark', segs=4)
    px, py = P(0, .09); a.beam((px, py, 0), (px, py, .03 * k), .003 * k, 'dark', segs=4)

# The type signs (as the client's old roof emblems drew them): bars (ox, oy, angle, width, length) in plate units, oy up.
_T, _D, _A = .13, .785, 1.5708
SIGNS = {
    'barracks': [(0, 0, _D, _T, .8), (0, 0, -_D, _T, .8)],                                                   # crossed rifles
    'motor_works': [(0, .18, _A, _T, .66), (0, -.18, _A, _T, .66), (-.3, 0, 0, _T, .48), (.3, 0, 0, _T, .48)],  # a track
    'heavy_weapons': [(0, .1, _D, .26, .26), (0, -.2, _A, _T, .62)],                                        # a shell on a barrel
    'airfield': [(0, 0, 0, _T, .76), (0, .08, _A, _T, .78), (0, -.28, _A, _T, .34)],                         # an aircraft
    'power_plant': [(.08, .17, -.5, _T, .38), (0, 0, 1.2, _T, .32), (-.08, -.17, -.5, _T, .38)],             # a bolt
    'depot': [(0, .25, _A, _T, .62), (0, -.25, _A, _T, .62), (-.25, 0, 0, _T, .62), (.25, 0, 0, _T, .62), (0, 0, _D, _T * .8, .66)],
    'advanced_lab': [(math.sin(k * math.pi / 4) * .29, math.cos(k * math.pi / 4) * .29, k * math.pi / 4 + math.pi / 2, _T * .9, .25) for k in range(8)]
                    + [(0, 0, _D, .15, .15)],                                                              # an orbit
    'missile_silo': [(0, -.08, 0, _T, .62), (-.1, .14, -_D, _T, .34), (.1, .14, _D, _T, .34)],              # an arrow
}

def emblem(a, cx, cy, z, size, tilt=0.):
    """The facility's roof emblem, part of the model: a bevelled dark rim, the accent plate and the raised white sign, lying
    on the roof at (cx, cy) whose top is z (tilt: the roof's pitch about x; positive lifts the front edge). It turns with the
    building, survives the damaged stages (scorched at stage 2) and goes with the ruin. The SEM1 export mirrors x, so the
    sign is laid out mirrored here and reads the right way round in game; its top points to the building's back."""
    t = a.t
    cos_t, sin_t = math.cos(tilt), math.sin(tilt)
    def P(u, v, h):   # plate frame (u right, v toward the back, h up off the roof) to model space
        y, zz = -v, h
        return (cx + u, cy + y * cos_t - zz * sin_t, z + y * sin_t + zz * cos_t)
    rim = size + .026
    a.rbox(P(0, 0, .0035), (rim, rim, .007), (tilt, 0, 0), 'emb_rim', role='emblem')
    a.rbox(P(0, 0, .0085), (rim - .014, rim - .014, .004), (tilt, 0, 0), 'emb_rim', role='emblem')    # bevel step
    a.rbox(P(0, 0, .0095), (size, size, .006), (tilt, 0, 0), 'acc_' + t, role='emblem')
    for (ox, oy, ang, w, h) in SIGNS[t]:
        u, v = -ox * size, oy * size                     # mirrored across u (see above)
        a.rbox(P(u, v, .0135), (w * size, h * size, .003), (tilt, 0, -ang), 'emb_ink', role='emblem', order='ZXY')
    a.protect.append((cx, cy, z, rim * .5 + .01))

def finish(r):
    BUILT.append(r)
    return r

# ================================================================== base facilities
def hq_face(a, k, R, z0, z1, w, d, key, bevel=.003, role=None, along=0.):
    """A box on face k (0..7, k * 45 degrees from +Y) of an octagon of circumradius R: d deep, centred d/2 inside the
    face plane (d < 0 stands proud of it), w across, `along` offset along the face."""
    ang = k * math.pi / 4
    rin = R * math.cos(math.pi / 8) - d / 2
    s, c = math.sin(ang), math.cos(ang)
    a.obox(s * rin + c * along, c * rin - s * along, z0, z1, w, abs(d), ang, key, bevel=bevel, role=role)

def oct_at(k, r, along=0.):
    """A point r out on face k (0..7, k * 45 degrees from +Y) of the headquarters' ring, `along` it: x, y, heading."""
    ang = k * math.pi / 4
    s, c = math.sin(ang), math.cos(ang)
    return s * r + c * along, c * r - s * along, ang

def ring_bags(a, x, y, z, r, rows=2, n=None, skip=None):
    """A closed ring of sandbags; skip = (heading, half width) leaves an opening."""
    n = n or max(8, int(math.tau * r / .05))
    for j in range(rows):
        for k in range(n):
            t = (k + .5 * (j % 2)) / n * math.tau
            if skip and abs((t - skip[0] + math.pi) % math.tau - math.pi) < skip[1]: continue
            a.sandbag((x + math.sin(t) * r, y + math.cos(t) * r, z + j * .02), t + math.pi / 2, .052, .032, .024, 'sandbag', bend=0, seed=k + j * 31)

HQ_SCALE = 1.4   # 2026-12-30 (user: "the hq should take up more of the plot and be larger visually"); the client's CityRenderer.HqScale

def headquarters(tier):
    """2026-12-30 (user picked it from three mockups): a forward operating base. A walled yard on the headquarters' old
    footprint holds a flat-roofed operations building in pale concrete, Nissen huts, a radio mast, a radar dome, guard
    towers and stores; no parked vehicles (user: none that do not match the game's own). Each tier grows upwards (user):
    I has HESCO walls, a one-storey building, one hut and two towers; II two storeys under a glazed command floor, a second
    hut, the dome, four higher towers; III concrete T-walls, three storeys under the command floor, the highest towers and
    mast. Roofs at .144 / .386 / .510 (CityRenderer.BurnOpenings.cs yardWalls has the same numbers for the fire). The gun stands in a sandbagged pit on the highest roof (the layout mount;
    empty until the headquarters gun is bought). Team colour: a plate over the door and one on the back, the flags and
    the mast beacon.
    Damage is hand placed (blast_override): s1 opens a roof corner, the yard wall and a hut; at s2 half the operations
    building has come down onto its floor slabs, the wall is breached twice, a tower, the dome and the mast are gone;
    s3 is a burnt-out shell: one corner of the building still stands over the mound, the dome is a broken bowl, the
    mast lies across the yard. All numbers here are drawn on the old plot (yard wall at .49); the model and its layout are
    written HQ_SCALE times as large, so the yard fills the plaza inside the ring road (wall .69, apron .85). The outline
    recorded here (.70) keeps soldiers' figures out of the wall; the server's (actionFootprints.json, written by hand) is an
    octagon of .63: measured with every plot built, the widest tank keeps a lane round the yard up to .66."""
    t = 'town' if tier == 1 else 'town_t%d' % tier
    a = Rec('Bld_' + t, t, seed=9200 + tier); a.scale = HQ_SCALE
    a.prism(polygon(0, 0, .61, 8, math.pi / 8), 'z', -.08, .02, 'apron', bevel=.006, role='ground')
    a.prism(polygon(0, 0, .545, 8, math.pi / 8), 'z', .018, .026, 'tarmac', bevel=0, role='ground')
    g = .026                                                       # the yard's surface
    for (x, y, w, d, ang) in ((.04, .27, .07, .05, .4), (-.06, .31, .06, .09, -1.2), (.30, .12, .05, .04, .2)):
        a.obox(x, y, g, g + .0008, w, d, ang, 'coal', bevel=0, role='ground')                     # oil stains
    # the yard wall: earth-filled HESCO baskets, from Tier III concrete T-walls; a gate with a lift barrier on each road
    wall_h = {1: .08, 2: .095, 3: .14}[tier]
    for k in range(8):
        for j in range(-2, 3):
            u = j * .08
            if k % 2 == 0 and abs(u) < .09: continue
            x, y, ang = oct_at(k, .485, u)
            if tier < 3:
                a.obox(x, y, .02, .02 + wall_h, .078, .062, ang, 'gabion', bevel=.007)
                a.obox(x, y, .02 + wall_h, .024 + wall_h, .056, .042, ang, 'earth', bevel=0, role='detail')
            else:
                a.obox(x, y, .02, .045, .076, .062, ang, 'hq_trim', bevel=.004)
                a.obox(x, y, .04, .02 + wall_h, .076, .026, ang, 'hq_wall', bevel=.004)
        if k % 2 == 0:
            for s in (-1, 1):
                x, y, ang = oct_at(k, .485, s * .092)
                a.obox(x, y, .02, wall_h + .05, .026, .062, ang, 'hq_trim', bevel=.003)
                if tier > 1: a.obox(x, y, wall_h + .01, wall_h + .033, .030, .066, ang, 'hazard', bevel=0, role='detail')
            p, q = oct_at(k, .485, -.08), oct_at(k, .485, .08)
            a.beam((p[0], p[1], .075), (q[0], q[1], .075), .0055, 'stripe', segs=5)
    # guard towers on the diagonals: a sandbagged platform on legs under a tin roof, a machine gun facing out
    h = {1: .15, 2: .20, 3: .28}[tier]
    leg = 'timber' if tier < 3 else 'steel'
    towers = (1, 7) if tier == 1 else (1, 3, 5, 7)
    for k in towers:
        x, y, ang = oct_at(k, .47)
        for (u, v) in ((-1, -1), (1, -1), (1, 1), (-1, 1)):
            a.beam((x + u * .05, y + v * .05, .02), (x + u * .044, y + v * .044, h), .006, leg, segs=5, role='steady')
            a.beam((x + u * .05, y + v * .05, h), (x + u * .05, y + v * .05, h + .098), .004, leg, segs=4, role='steady')
        for (u, v) in ((1, 0), (0, 1)):                              # cross braces on two sides
            a.beam((x - .05 + u * .1, y - .05, .04), (x - .05 + u * .1 + v * .1, y - .05 + u * .1, h - .02), .0035, leg, segs=4, role='steady')
        a.box((x, y, h), (.125, .125, .013), 'timber', bevel=.002)
        ring_bags(a, x, y, h + .006, .052, 2)
        s, c = math.sin(ang), math.cos(ang)
        a.beam((x, y, h + .056), (x + s * .1, y + c * .1, h + .054), .005, 'gun', segs=6)
        a.box((x, y, h + .102), (.15, .15, .013), 'roof_bar', bevel=.002)
    # the operations building: pale concrete, a strip of windows per storey, a sandbagged steel door on the front
    bw, bd, cy = .44, .27, -.03
    low = .02 + .124 * tier                                    # roof of the main block
    a.box((0, cy, .03), (bw + .03, bd + .03, .025), 'conc_d', bevel=.003)
    a.box((0, cy, (low + .02) / 2), (bw, bd, low - .02), 'hq_wall', bevel=.004)
    def storey(z, w, d, m, ww, wh, door=False):
        """The windows of one storey whose floor is at z: m on the front and back, two on each side, a sun hood over each."""
        for sy in (-1, 1):
            for i in range(m):
                if door and i == m // 2 and sy == 1: continue
                x = (i - (m - 1) / 2) * (w - .05) / m
                a.box((x, cy + sy * (d / 2 + .002), z + .068), (ww, .006, wh), 'hq_glass', bevel=0)
                a.box((x, cy + sy * (d / 2 + .006), z + .074 + wh / 2), (ww + .01, .014, .006), 'hq_trim', bevel=0, role='detail')
        for sx in (-1, 1):
            for i in (-1, 1): a.box((sx * (w / 2 + .002), cy + i * d * .22, z + .068), (.006, .05, wh), 'hq_glass', bevel=0)
    def lip(z, w, d):
        """A flat roof: the deck and a low parapet round it."""
        a.box((0, cy, z + .003), (w - .02, d - .02, .006), 'hq_deck', bevel=0)
        for (x, y, ww, dd) in ((0, d / 2 - .006, w, .012), (0, -d / 2 + .006, w, .012), (w / 2 - .006, 0, .012, d), (-w / 2 + .006, 0, .012, d)):
            a.box((x, cy + y, z + .012), (ww, dd, .026), 'hq_trim', bevel=.002)
    storey(.02, bw, bd, 5, .052, .036, door=True)
    for f in range(1, tier):
        z = .02 + .124 * f
        storey(z, bw, bd, 5, .052, .036)
        a.box((0, cy, z), (bw + .012, bd + .012, .010), 'hq_trim', bevel=.002)
        a.box((0, cy, z + .002), (bw - .012, bd - .012, .009), 'conc_d', bevel=0)                  # the floor a breach opens onto
    lip(low, bw, bd)
    roof = low
    if tier >= 2:                                                         # the glazed command floor
        cw, cd = .25, .22
        roof = low + .118
        a.box((0, cy, (low + roof) / 2), (cw, cd, roof - low), 'hq_trim', bevel=.004)
        storey(low - .004, cw, cd, 3, .066, .05)
        lip(roof, cw, cd)
    a.box((0, cy + bd / 2 + .03, .075), (.10, .07, .11), 'hq_trim', bevel=.004)               # blast porch, steel door, lamp
    a.box((0, cy + bd / 2 + .066, .062), (.05, .004, .08), 'door', bevel=0)
    a.box((0, cy + bd / 2 + .067, .118), (.05, .004, .008), 'lamp', bevel=0)
    for s in (-1, 1): bag_line(a, s * .10, cy + bd / 2 + .10, s * .045, cy + bd / 2 + .10, rows=2, bag=.045, z0=.02)
    # the gun pit on the highest roof, clear of everything a turning barrel would meet
    a.cyl((0, cy, roof + .004), 'z', .068, .064, .024, 'hq_trim', segs=16, bevel=.002)
    ring_bags(a, 0, cy, roof + .004, .078, 1, n=10)
    a.mount(0, cy, roof + .028)
    # roof kit at the ends of the main block
    hvac(a, -.172, cy - .065, low); hvac(a, -.172, cy + .055, low)
    dish(a, .175, cy - .08, low + .055, .036, (.7, .5, .8)); crates(a, .150, cy + .06, 2, low)
    for (x, y, wh) in ((.205, .115, .17), (.185, .12, .12)): a.cyl((x, cy + y, low), 'z', .0035, .002, wh, 'dark', segs=5, bevel=0)
    # the yard: huts, radio mast, radar dome (Tier I: a generator in its place), a stores tent, vehicles
    nissen(a, 'x', -.36, -.20, .235, .13, .085, 'roof_bar', door=1, windows_n=2)
    if tier >= 2: nissen(a, 'x', .20, .36, .235, .13, .085, 'roof_bar', door=-1, windows_n=2)
    mx, my, mast_h = -.33, -.15, {1: .40, 2: .60, 3: .82}[tier]
    a.box((mx, my, .032), (.085, .085, .02), 'conc_d', bevel=.003)
    n0 = len(a.parts)
    lattice_mast(a, mx, my, .04, mast_h, .06)
    for i in range(n0, len(a.parts)): a.parts[i] = a.parts[i][:3] + ('detail',)            # it falls whole (fallen_mast), no stumps
    for (gx, gy) in ((-.42, -.05), (-.24, -.27), (-.43, -.20)): a.beam((mx, my, .04 + mast_h * .82), (gx, gy, g), .0013, 'cable', segs=3)
    a.beacon(mx, my, .04 + mast_h + .13, .02, .9)
    rx, ry, rr = .335, -.15, .078                                    # (mast and dome stand clear of the side gates)
    if tier >= 2:
        a.cyl((rx, ry, .02), 'z', rr * .84, rr * .8, .03, 'hq_trim', segs=16, bevel=.002)
        a.ellipsoid((rx, ry, .02 + rr * .98), (rr, rr, rr), 'radome', segs=18, rings=11)
    else:
        a.box((rx, ry, .058), (.09, .13, .07), 'olive2', bevel=.006)
        a.box((rx, ry + .03, .096), (.06, .04, .006), 'grille', bevel=0)
        a.cyl((rx + .02, ry - .04, .09), 'z', .008, .008, .05, 'dark', segs=6, bevel=0)
    camo_net(a, -.02, -.30, .30, .16, .11); crates(a, -.08, -.30, 3, g); drums(a, .06, -.31, 4)
    if tier >= 2: pallet_stack(a, .20, -.29, 2, tarp=True)
    # the front yard: supplies under a tarpaulin and a sandbagged checkpoint inside the gate
    pallet_stack(a, -.12, .345, 3, tarp=True); pallet_stack(a, -.185, .34, 2); crates(a, -.13, .275, 2, g)
    bag_line(a, .07, .345, .16, .345, rows=2, bag=.045, z0=g); bag_line(a, .16, .345, .16, .285, rows=2, bag=.045, z0=g)
    drums(a, .12, .29, 4)
    for s in (-1, 1): floodlight(a, s * .534, -.221, .32, role='steady')                      # on the apron's corners
    a.mark(0, cy + bd / 2 + .004, low - .018, .11, .04, .006)
    a.mark(0, cy - bd / 2 - .004, low - .018, .11, .04, .006)
    a.flag(-.37, .393, .5); a.flag(.37, .393, .5)
    for q in (0., math.pi / 4):                                       # the yard's octagon as four crossed bars (two crossed squares are a star)
        a.wall(0, 0, .414, 1., q); a.wall(0, 0, 1., .414, q)

    from se_buildkit import Blast
    def at(k, z, r, rz, along=0., out=.485):
        x, y, _ = oct_at(k, out, along)
        return Blast((x, y, z), r, rz)
    s1 = [Blast((.20, cy + .12, low - .01), .11, .12), at(3, .09, .09, .10, -.10), Blast((-.27, .25, .10), .055, .05),
          Blast((-.19, cy - .12, low), .07, .08)]
    s2 = [Blast((.16, cy + .09, low - .03), .15, .20 + .05 * tier, collapse=True), Blast((-.20, cy - .11, low - .01), .12, .15),
          at(3, .08, .13, .16, -.08), at(7, h + .02, .12, .20, 0., .47), at(0, .07, .07, .10, .15),
          Blast((-.27, .25, .09), .09, .09), Blast((mx, my, .04 + mast_h * .65), .07, mast_h * .45)]
    if tier >= 2:
        s2.append(Blast((rx - .03, ry + .04, .12), .065, .07))
        s1.append(Blast((-.12, cy + .10, roof), .065, .07))
        s2.append(Blast((.10, cy + .07, roof), .13, .14))
    a.blast_override = {1: s1, 2: s2}

    def fallen_mast(b):
        """The mast toppled across the yard and over the back wall, its legs torn off at the foot."""
        A, L, key = b.a, min(mast_h * .9, .56), 'steel~1' if b.stage < 3 else 'steel~2'
        dx, dy = .55, -.835                                                # the way it fell; it rests on the back wall
        rise = wall_h * (1.35 if b.stage < 3 else .6)
        def P(f, side, up): return (mx + dx * L * f - dy * side, my + dy * L * f + dx * side, .045 + rise * f + up)
        w = lambda f: .026 * (1 - .6 * f)
        for s in (-1, 1):
            for up in (0, 1):
                b.new_pid(); A.beam(P(.03, s * w(0), up * .045), P(1, s * w(1), up * .02), .0035, key, segs=4)
        n = 5 if b.lod else 9
        for k in range(n):
            f, h2 = .05 + .9 * k / n, .05 + .9 * (k + 1) / n
            for s in (-1, 1):
                b.new_pid(); A.beam(P(f, s * w(f), 0), P(h2, s * w(h2), .035 * (1 - .5 * f)), .002, key, segs=3)
            b.new_pid(); A.beam(P(f, -w(f), .036 * (1 - .5 * f)), P(h2, w(h2), .036 * (1 - .5 * f)), .002, key, segs=3)
        for (sx, sy, z1) in ((-1, -1, .10), (1, 1, .075), (1, -1, .06)):
            b.new_pid(); A.beam((mx + sx * .03, my + sy * .03, .04), (mx + sx * .026 + .012, my + sy * .026 - .01, z1), .0035, key, segs=4)

    def tower_wreck(b, k):
        """A fallen guard tower: legs snapped, the tin roof on the ground beside them."""
        x, y, ang = oct_at(k, .43, .05 if k % 4 == 1 else -.05)
        b.slab(x, y, .045, .15, .15, .010, .28 + .1 * (k % 3), ang + .4, 'roof_bar~1')
        for j in range(3):
            b.new_pid()
            aa = ang + j * 1.3
            b.a.beam((x, y, .035 + j * .008), (x + math.sin(aa) * .13, y + math.cos(aa) * .13, .028), .005, leg + '~1', segs=4)

    def hurt(b, stage):
        if stage != 2: return
        x, y, _ = oct_at(7, .47)                                          # nothing of the fallen tower stays in the air
        z0 = max(wall_h + .02, h * .5)
        def loose(f):
            q = f.calc_center_median()
            return q.z > z0 and abs(q.x - x) < .13 and abs(q.y - y) < .13
        bmesh.ops.delete(b.a.bm, geom=[f for f in b.a.bm.faces if loose(f)], context='FACES')
        tower_wreck(b, 7); fallen_mast(b)
    a.damage_extra = hurt

    def ruin(b):
        """s3: what the generic pass (jagged stubs, mounds) cannot know: the corner that still stands, the storeys that
        came down as slabs, the broken dome, the fallen tower and mast."""
        A = b.a
        H = .06 + .09 * tier                                              # how high the surviving corner stands
        b.new_pid(); b.heap(.03, cy, bw * .52, bd * .60, .055 + .025 * tier, ['hq_wall~1', 'hq_wall~2', 'rubble', 'hq_trim', 'hq_deck~1'], 20 + 5 * tier)
        b.new_pid(); b.heap(.17, cy + .19, .13, .09, .045, ['hq_wall~1', 'rubble', 'rubble2'], 8)          # the front spill
        x0, y0 = -bw / 2, cy - bd / 2
        def wall(pts, axis, p, key):
            b.new_pid(); A.prism(pts, axis, p, p + .016, key, bevel=0)
        wall([(x0, .02), (x0 + .27, .02), (x0 + .25, .06), (x0 + .20, H * .42), (x0 + .165, H * .50), (x0 + .15, H * .74), (x0 + .10, H * .80), (x0 + .075, H), (x0, H * .95)], 'y', y0, 'hq_wall~1')
        wall([(y0, .02), (y0 + .21, .02), (y0 + .20, .07), (y0 + .15, H * .46), (y0 + .12, H * .52), (y0 + .10, H * .78), (y0 + .05, H * .86), (y0, H * .95)], 'x', x0, 'hq_wall~1')
        # burnt-out windows in it, soot over them
        for f in range(tier):
            for i in range(2 if f else 3):
                xx = x0 + .06 + i * .078
                if .088 + f * .124 > H * (.9 if i == 0 else .62 if i == 1 else .4): continue
                b.new_pid(); A.box((xx, y0 + .008, .088 + f * .124), (.05, .020, .036), 'interior', bevel=0)
                b.new_pid(); A.box((xx, y0 + .008, .116 + f * .124), (.04, .0175, .022), 'hq_wall~2', bevel=0)
            if .088 + f * .124 < H * .7:
                b.new_pid(); A.box((x0 + .008, y0 + .065, .088 + f * .124), (.020, .05, .036), 'interior', bevel=0)
        # floor and roof slabs hung off the standing corner and lying on the mound
        for k, (x, y, z, w, d, tilt, yaw) in enumerate(((-.10, cy - .04, .10, .20, .15, .42, .25), (.09, cy + .02, .085, .19, .14, -.34, -.5),
                                                        (.15, cy - .08, .06, .13, .11, .5, 1.1), (-.02, cy + .13, .055, .15, .10, .62, .1))[:2 + tier]):
            b.slab(x, y, z + .008 * tier, w, d, .012, tilt, yaw, ('hq_deck~1', 'conc_d~1', 'hq_trim~2', 'hq_wall~2')[k])
        if not b.lod:
            for k in range(7):
                ang = k * .9 + .3
                b.column(math.sin(ang) * .16, cy + math.cos(ang) * .10, .05, .13 + (k % 3) * .035 + .02 * tier, .6 if k % 2 else 0, ang)
        for k in towers: tower_wreck(b, k)
        fallen_mast(b)
    a.ruin_extra = ruin
    return finish(a)

# base-art 2026-12-13: wartime base kit (Nissen huts, oil stains, drums, jeeps, camouflage nets, revetments)
def arch_pts(c, w, h, n=12, z0=0.):
    """A Nissen half-ellipse in (across, z): c the centre across, w the span, h the crown height."""
    return [(c - w / 2 * math.cos(math.pi * k / n), z0 + h * math.sin(math.pi * k / n)) for k in range(n + 1)]

def nissen(a, axis, s0, s1, c, w, h, key='roof_bar', end='timber', door=1, windows_n=3):
    """A corrugated Nissen hut along axis ('x' or 'y') from s0 to s1, centred at c across, on a low concrete sill;
    timber end walls (door and windows on the `door` end), lapped ribs and small side windows under the curve."""
    def P(s, u, z): return (s, u, z) if axis == 'x' else (u, s, z)
    sill = (abs(s1 - s0) + .02, w + .02, .016) if axis == 'x' else (w + .02, abs(s1 - s0) + .02, .016)
    a.box(P((s0 + s1) / 2, c, .008), sill, 'concrete2', bevel=.003, role='detail')
    a.prism(arch_pts(c, w, h, z0=.012), axis, s0, s1, key, bevel=0)
    n = max(2, int(abs(s1 - s0) / .09))
    for k in range(1, n):                                                   # sheet laps / ribs
        s = s0 + (s1 - s0) * k / n
        a.prism(arch_pts(c, w + .006, h + .003, z0=.012), axis, s - .003, s + .003, 'sidingd', bevel=0, role='detail')
    for e, s in ((-1, s0), (1, s1)):                                        # end walls, a little inset
        lo, hi = (s0 - .002, s0 + .006) if e < 0 else (s1 - .006, s1 + .002)
        a.prism(arch_pts(c, w * .97, h * .97, z0=.012), axis, lo, hi, end, bevel=0)
        if e == door:
            a.box(P(s + e * .004, c, .05), (.008, .05, .08) if axis == 'x' else (.05, .008, .08), 'door', bevel=0)
            a.box(P(s + e * .012, c, .098), (.02, .07, .006) if axis == 'x' else (.07, .02, .006), 'sidingd', bevel=0)
            for side in (-1, 1):
                a.box(P(s + e * .004, c + side * w * .27, .085), (.008, .03, .03) if axis == 'x' else (.03, .008, .03), 'window', bevel=0)
    for k in range(windows_n):                                              # small side windows under the curve
        s = s0 + (s1 - s0) * (k + .5) / windows_n
        for side in (-1, 1):
            a.box(P(s, c + side * w * .47, .045), (.035, .012, .03) if axis == 'x' else (.012, .035, .03), 'window', bevel=0)

def jeep(a, x, y, yaw, key='olive', k=1.):
    """A light utility vehicle; k = 1.6 matches the in-game scout car (the default 1 is the old, toy-sized one)."""
    s, c = math.sin(yaw), math.cos(yaw)
    def P(u, v): return (x + (u * c + v * s) * k, y + (-u * s + v * c) * k)
    a.obox(x, y, .008 * k, .03 * k, .05 * k, .1 * k, yaw, key, bevel=.004)
    px, py = P(0, -.018); a.obox(px, py, .03 * k, .045 * k, .046 * k, .05 * k, yaw, key, bevel=.003)       # rear tub
    px, py = P(0, .03); a.obox(px, py, .03 * k, .036 * k, .048 * k, .035 * k, yaw, key, bevel=.003)        # bonnet
    px, py = P(0, .006); a.obox(px, py, .03 * k, .052 * k, .046 * k, .004 * k, yaw, 'glassb', bevel=0)     # screen
    for su in (-1, 1):
        for sv in (-1, 1):
            px, py = P(su * .026, sv * .033)
            a.cyl((px - c * .005 * su * k, py + s * .005 * su * k, .012 * k), (c, -s, 0), .012 * k, .012 * k, .01 * k, 'rubber', segs=8, bevel=0)

def drums(a, x, y, n=3, key='drum'):
    for k in range(n):
        a.cyl((x + (k % 2) * .022, y + (k // 2) * .022, 0), 'z', .01, .01, .03, key, segs=8, bevel=0)

def oil(a, x, y, w, d, ang=0.):
    """A dark oil stain on the ground (flat, under everything)."""
    a.obox(x, y, .0165, .0175, w, d, ang, 'coal', bevel=0, role='ground')

def camo_net(a, x, y, w, d, h, poles=True):
    """A camouflage net sagging over poles: a low tent of two slopes and drooping skirts."""
    a.prism([(y - d / 2, h * .55), (y, h), (y + d / 2, h * .55), (y + d / 2 - .01, h * .5), (y, h - .008), (y - d / 2 + .01, h * .5)],
            'x', x - w / 2, x + w / 2, 'camonet', bevel=0)
    if poles:
        for sx in (-1, 1): a.beam((x + sx * (w / 2 - .02), y, 0), (x + sx * (w / 2 - .02), y, h), .003, 'timber', segs=4)

# feedback 2026-12-18 (R44, user: the resource and production buildings "look strange and need some blender tweaks, their
# scales are odd"). One storey grammar for every base facility, so the halls read as one family next to the units:
#   - a storey is .12 (3 m, WorldScale.Storey); offices and barrack blocks are two storeys (eave .24);
#   - production halls that take vehicles have a .28 eave and .30-wide, .23-tall bays, so a tank (.27 x .26 in game) fits;
#   - single-storey annexes are .13; stacks, towers and masts (the vertical accents) stop at about .65;
#   - vehicles parked or on show are at their in-game size (UNIT_K), never the old small "model railway" props.
EAVE_HALL, EAVE_2ST, EAVE_1ST = .28, .24, .13

def barracks():
    """R44: an infantry depot. A two-storey brick barrack block under an olive-green gable (chimneys, ridge vents, a porch
    with steps, the emblem on the front slope), a corrugated Nissen mess hall turned across with its kitchen flue, a water
    tower behind, and in front a trodden drill yard with faded lines, hurdles, a sandbagged range (fb/unitexit: no scout car)."""
    t = 'barracks'; a = Rec('Bld_' + t, t)
    plinth(a, 0, -.08, 1.0, .9)
    cx, cy, w, d = -.17, -.21, .60, .38                                   # the barrack block
    a.box((cx, cy, .015), (w + .02, d + .02, .03), 'concrete2', bevel=.004)          # plinth course
    a.box((cx, cy, EAVE_2ST / 2), (w, d, EAVE_2ST), 'brick', bevel=.006)
    for s in (-1, 1): a.box((cx, cy + s * (d / 2 + .002), .122), (w + .004, .006, .01), 'concrete2', bevel=0, role='detail')  # string course
    windows(a, cx, cy, w, d, .0, 2, .12, 7)
    side_windows(a, cx, cy, w, d, .0, 2, .12, 2)
    gable_x(a, cx - w / 2, cx + w / 2, cy, d, EAVE_2ST, .33, 'roof_bar', oh=.016)
    a.box((cx, cy, .334), (w + .02, .02, .012), 'sidingd', bevel=0)                   # ridge cap
    for x in (-.40, -.17, .06):                                                        # chimneys through the back slope
        a.box((x, cy - .09, .30), (.04, .035, .12), 'brick', bevel=.003)
        a.box((x, cy - .09, .363), (.05, .045, .012), 'concrete2', bevel=0)
    for x in (-.29, -.05): a.box((x, cy, .34), (.04, .03, .02), 'sidingd', bevel=.002)    # ridge vents
    # the entrance: door, a porch roof on two posts, steps
    a.box((cx, cy + d / 2 + .004, .05), (.06, .008, .09), 'door', bevel=0, role='detail')
    a.box((cx, cy + d / 2 + .035, .108), (.14, .07, .01), 'roofm', bevel=.002)
    for s in (-1, 1): a.beam((cx + s * .06, cy + d / 2 + .065, 0), (cx + s * .06, cy + d / 2 + .065, .104), .004, 'steel', segs=4)
    a.box((cx, cy + d / 2 + .04, .008), (.12, .06, .016), 'concrete2', bevel=.002)
    for x in (-.40, .06): sandbags(a, x, cy + d / 2 + .03, .08, True, 2)
    # the mess hall, across, and its kitchen flue
    nissen(a, 'y', -.23, .27, .30, .30, .17, 'roof_bar', end='brick', door=1, windows_n=4)
    a.cyl((.40, -.17, .1), 'z', .014, .012, .16, 'steel', segs=8, bevel=0)
    a.smoke(.40, -.17, .28, False, .22)
    # water tower behind: four legs, a drum tank, conical cap
    for sx, sy in ((-1, -1), (1, -1), (1, 1), (-1, 1)):
        a.beam((.42 + sx * .045, -.43 + sy * .045, 0), (.42 + sx * .035, -.43 + sy * .035, .34), .006, 'steel', segs=6)
    a.lathe([(0, .34), (.075, .34), (.075, .45), (.032, .49), (0, .49)], 'z', 'roof_bar', segs=16, center=(.42, -.43, 0))
    # drill yard: trodden earth with a gravel square, faded lines, hurdles, a sandbagged range, a scout car, drums
    pad(a, -.17, .21, .60, .30, 'earth')
    a.box((-.25, .22, .0145), (.30, .2, .003), 'concrete2', bevel=0, role='ground')
    for k in range(3): a.box((-.36 + k * .11, .22, .0175), (.005, .17, .002), 'stripe', bevel=0, role='ground')
    for k in range(3):
        x = -.03 + k * .1
        for s in (-1, 1): a.box((x + s * .028, .17, .025), (.008, .008, .05), 'timber', bevel=0)
        a.box((x, .17, .048), (.066, .008, .008), 'timber', bevel=0)
    sandbags(a, .30, .37, .25)
    for k in range(3): a.box((.22 + k * .08, .405, .05), (.03, .006, .04), 'timber', bevel=0)   # range targets
    # fb/unitexit 2026-12-28 (user: "remove the decoration vehicles around buildings, they look horrible"): no scout car in the yard
    drums(a, .2, -.17, 3)
    camo_net(a, .2, -.36, .14, .1, .09)
    crates(a, .16, -.36, 2)
    hesco(a, -.48, -.48, 3)
    floodlight(a, -.46, .12)
    a.wall(-.17, -.2, .62, .44); a.wall(.3, .02, .36, .54); a.wall(.3, .37, .26, .04)
    a.mark(cx, cy + d / 2 + .004, .2, .08, .03, .006)
    a.flag(-.42, .33, .6)
    a.accent(-.42, .33, 0, .07, .03, .07, .4)
    slope = (.33 - EAVE_2ST) / (d / 2 + .016)
    emblem(a, -.33, cy + d / 4, .33 - slope * d / 4, .1, -math.atan(slope))
    return finish(a)

def vehicle_works():
    """R44: a vehicle assembly hall. One corrugated hall under twin gables with a .28 eave and two tank-sized bays (fb/unitexit: both
    shut; the client rolls one up for a new vehicle), side glazing and ridge lights; a two-storey brick office; and on
    the front apron an overhead gantry crane lifting a power pack, oil stains, a spare-track rack, tyres and drums."""
    t = 'motor_works'; a = Rec('Bld_' + t, t)
    plinth(a, 0, -.08, 1.04, .9)
    y0, y1 = -.49, .09
    a.box((-.10, -.2, .02), (.80, .58, .04), 'concrete2', bevel=.003)                  # base course
    for k, (x0, x1) in enumerate(((-.50, -.10), (-.10, .30))):                          # the twin spans, ridges front to back
        cx = (x0 + x1) / 2
        a.box((cx, -.2, EAVE_HALL / 2), (x1 - x0 - .004, y1 - y0, EAVE_HALL), 'sidingd' if k == 0 else 'siding', bevel=.006)
        gable_y(a, y0, y1, cx, x1 - x0, EAVE_HALL, .37, 'roof_veh', oh=.012)
        a.box((cx, -.2, .368), (.03, .56, .01), 'glassb', bevel=0, role='detail')         # ridge lights
        a.box((cx, y1 + .004, .305), (.24, .006, .04), 'glassb', bevel=0)                 # gable glazing
    for k in range(3): a.box((-.50 + k * .4, y1 + .006, EAVE_HALL / 2), (.03, .012, EAVE_HALL), 'steel', bevel=.002)   # piers
    # roof extract stacks under the client's spinning vent cowls (CityRenderer.Activity: motor_works, local x -.07 +- .0475,
    # z -.39, height .398; the client mirrors x)
    for x in (.0225, .1175):
        z = .37 - (.37 - EAVE_HALL) / .212 * abs(x - .10)
        a.cyl((x, -.39, z - .01), 'z', .022, .02, .388 - z, 'sidingd', segs=10, bevel=0)
    side_windows(a, -.10, -.2, .80, .58, .12, 1, .13, 6, ('left',), 'glassb')
    for j in range(4): a.box((-.504, -.44 + j * .14, .07), (.006, .03, .1), 'rust', bevel=0, role='detail')
    # the bays, both sized for the tank the hall builds. fb/unitexit 2026-12-28 (user: "remove the decoration vehicles around buildings, they look horrible"): both shut (the right one stood open on a
    # tank on show); the client rolls the door a new vehicle comes out of up and down (CityRenderer.FacilityDoors.cs)
    roller_door(a, -.30, y1, .30, .23)
    roller_door(a, .10, y1, .30, .23)
    for x in (-.30, .10): a.accent(x, y1 + .017, .262, .2, .012, .012, .4)
    # the office: artaudit 2026-12-23: three storeys (it stood as a two-storey hut beside the hall), a stair tower with
    # a glazed slot, a plinth course and a canopy over the door; flat roof, the emblem
    OFF = .36
    a.box((.42, -.25, .015), (.235, .455, .03), 'concrete2', bevel=.004)
    a.box((.42, -.25, OFF / 2), (.22, .44, OFF), 'brick', bevel=.008)
    for z in (.12, .24): a.box((.42, -.25, z), (.226, .446, .008), 'concrete2', bevel=.002)            # floor bands
    parapet_roof(a, .42, -.25, .22, .44, OFF, 'roof_tar')
    windows(a, .42, -.25, .22, .44, .0, 3, .12, 2); side_windows(a, .42, -.25, .22, .44, .0, 3, .12, 4, ('right',))
    a.box((.30, -.36, (OFF + .05) / 2), (.05, .1, OFF + .05), 'brick', bevel=.006)                  # stair tower
    a.box((.30, -.36, OFF + .055), (.058, .108, .01), 'concrete2', bevel=.002)
    a.box((.30, -.309, OFF / 2 + .03), (.02, .006, OFF - .1), 'glassb', bevel=0)
    a.box((.42, -.028, .05), (.05, .008, .09), 'door', bevel=0, role='detail')
    a.box((.42, -.012, .1), (.09, .032, .008), 'concrete2', bevel=.002)                               # door canopy
    hvac(a, .46, -.40, OFF + .01)
    emblem(a, .44, -.2, OFF + .013, .14)
    # apron: concrete, oil stains under the bays and the crane
    pad(a, -.06, .23, .84, .28, 'concrete2')
    for (x, y, w, d, g) in ((-.30, .16, .12, .06, .3), (.10, .32, .1, .05, -.5), (-.36, .3, .08, .05, .9), (.3, .14, .06, .04, 0)):
        oil(a, x, y, w, d, g)
    # the overhead gantry crane over the left bay's apron: legs, girders, trolley, a power pack on the hook
    for x in (-.47, -.13):
        a.box((x, .24, .004), (.016, .26, .006), 'steel', bevel=0, role='ground')
        for y in (.13, .35): a.beam((x, y, 0), (x, y, .3), .008, 'crane', segs=6)
        a.beam((x, .13, .29), (x, .35, .29), .007, 'crane', segs=6)
        a.beam((x, .13, .1), (x, .35, .1), .004, 'crane', segs=4)
    for y in (.21, .27): a.box((-.30, y, .31), (.36, .02, .03), 'crane', bevel=.003)
    a.box((-.30, .24, .335), (.06, .08, .025), 'dark', bevel=.003)
    a.beam((-.30, .24, .32), (-.30, .24, .13), .0018, 'steel', segs=4)
    a.box((-.30, .24, .095), (.09, .065, .06), 'gun', bevel=.004)                     # a power pack on the hook
    a.box((-.30, .24, .127), (.04, .012, .006), 'hazard', bevel=0)
    # yard clutter: spare-track rack, tyre stacks, drums, a jerrycan pallet
    for k in range(4): a.box((.38, .06 + k * .03, .02 + k * .004), (.11, .024, .006), 'gun', bevel=0)
    for k in range(2):
        for j in range(3): a.cyl((.30 + k * .06, .30, .014 + j * .026), 'z', .026, .026, .024, 'rubber', segs=12, bevel=0)
    drums(a, .44, .26, 4)
    a.box((.47, .14, .02), (.05, .05, .04), 'olive2', bevel=.003)
    floodlight(a, .48, .34, .36)
    a.wall(-.1, -.2, .8, .6); a.wall(.42, -.25, .24, .46)
    a.mark(.42, -.026, .16, .08, .03, .006)
    a.flag(-.48, .35, .42)
    return finish(a)

def heavy_weapons():
    """An oxide-red assembly hall under a clerestory monitor, with a portal gantry crane on rails across the yard (an
    artillery barrel on its hook), a proof bunker and a howitzer on the test pad. R44: the hall drops to the shared .28
    eave (it stood a storey above every other facility) and the howitzer is at its in-game size. artaudit 2026-12-23: the
    gantry spans the bay apron only, under the eave; the hall gains a cornice, gutter, tall windows and a stores lean-to."""
    t = 'heavy_weapons'; a = Rec('Bld_' + t, t)
    plinth(a, 0, -.08, 1.04, .9)
    a.box((.12, -.18, .015), (.69, .48, .03), 'concrete2', bevel=.004)
    a.box((.12, -.18, EAVE_HALL / 2), (.67, .46, EAVE_HALL), 'brickr', bevel=.008)
    gable_x(a, -.215, .455, -.18, .46, EAVE_HALL, .33, 'roof_hvy', oh=.015)
    a.box((.12, -.18, .355), (.62, .14, .04), 'glassb', bevel=0)                        # clerestory monitor
    gable_x(a, -.19, .43, -.18, .14, .375, .40, 'roof_hvy', oh=.01)
    for k in range(5): a.box((-.18 + k * .15, .053, EAVE_HALL / 2), (.024, .02, EAVE_HALL), 'concrete2', bevel=.002, role='detail')
    # artaudit 2026-12-23: the hall read as a plain brick box. A concrete eave cornice with a gutter, a sill band, tall
    # windows between the front pilasters either side of the bay, and a mono-pitch lean-to (stores) on the right flank
    a.box((.12, -.18, EAVE_HALL - .008), (.684, .474, .016), 'concrete2', bevel=.003)
    a.box((.12, .062, EAVE_HALL - .018), (.69, .014, .01), 'dark', bevel=0, role='detail')
    a.box((.12, .056, .085), (.672, .008, .008), 'concrete2', bevel=0, role='detail')
    for x in (-.135, -.075, .315, .375): a.box((x, .054, .165), (.036, .006, .14), 'glassb', bevel=0)
    a.prism([(.455, 0.), (.52, 0.), (.52, .125), (.455, .16)], 'y', -.38, -.14, 'brickr', bevel=.004)
    a.prism([(.448, .158), (.528, .118), (.528, .13), (.448, .17)], 'y', -.39, -.13, 'roof_hvy', bevel=.002)
    a.box((.523, -.26, .05), (.006, .05, .09), 'door', bevel=0, role='detail')
    roller_door(a, .12, .05, .30, .23)
    a.accent(.12, .07, .265, .32, .02, .012, .45)
    side_windows(a, .12, -.18, .67, .46, .16, 1, .12, 5, ('right',))
    a.box((-.39, -.2, .07), (.2, .36, .14), 'concrete', bevel=.01)                      # proof bunker, earth-banked
    a.prism([(-.5, -.39), (-.5, -.01), (-.47, -.01), (-.47, -.39)], 'z', 0, .1, 'earth', bevel=.01, inset=(1, .9))
    a.box((-.39, -.2, .146), (.21, .37, .012), 'concrete2', bevel=.003)
    # the yard gantry: artaudit 2026-12-23: a portal over the bay apron only (it was .76 wide and .40 tall, over the whole
    # hall front and above the ridge), legs on short rails, girder under the eave line, trolley and a barrel on the hook
    for x in (-.05, .29):
        a.box((x, .26, .004), (.018, .4, .008), 'steel', bevel=0, role='ground')
        for y in (.13, .33):
            a.beam((x, y, 0), (x, y, .29), .009, 'crane', segs=6)
        a.beam((x, .13, .27), (x, .33, .27), .007, 'crane', segs=6)
        a.beam((x, .13, .1), (x, .33, .1), .004, 'crane', segs=4)
        a.box((x, .23, .012), (.035, .22, .024), 'crane', bevel=.003)
    a.box((.12, .23, .30), (.40, .04, .04), 'crane', bevel=.004)
    for k in range(5): a.beam((-.04 + k * .07, .23, .282), (-.005 + k * .07, .23, .318), .0025, 'dark', segs=4)
    a.accent(.12, .23, .32, .3, .012, .042, .35)
    a.box((.14, .23, .27), (.06, .06, .025), 'dark', bevel=.003)
    a.beam((.14, .23, .258), (.14, .23, .15), .002, 'steel', segs=4)
    a.cyl((.02, .23, .14), 'x', .017, .013, .24, 'gun', segs=10, bevel=0)                 # barrel on the hook
    # the test pad
    pad(a, .12, .3, .66, .3, 'tarmac')
    a.cyl((-.32, .29, .012), 'z', .13, .13, .008, 'concrete2', segs=20, bevel=0, role='ground')
    # fb/unitexit 2026-12-28 (user: "remove the decoration vehicles around buildings, they look horrible"): the test pad stands empty (a howitzer sat on it)
    for k in range(3): a.box((.42, .4 - k * .045, .02), (.08, .035, .04), 'crate', bevel=.003)
    a.wall(.12, -.18, .69, .48); a.wall(-.39, -.2, .22, .38); a.wall(.4875, -.26, .065, .24)
    a.mark(.12, .062, .25, .3, .03, .006)
    a.flag(-.44, .36, .42)
    emblem(a, .12, .0, .33 - .204 * .18, .15, -math.atan(.204))      # on the front slope of the hall roof
    return finish(a)

def airfield():
    """A pale arched hangar (artaudit 2026-12-23: one, sized for the fighter) with open doors, a glazed control tower with a beacon, the runway with thresholds and
    edge lights, a parked jet on the apron and an ops hut."""
    t = 'airfield'; a = Rec('Bld_' + t, t)
    plinth(a, 0, -.08, 1.04, .9)
    pad(a, -.11, .19, 1.05, .23)                                                    # runway
    # base-art 2026-12-13: a weathered strip: tar-sealed repair patches, rubber on the touchdown zones, oil, short faded dashes
    for (x, y, w, d) in ((-.30, .15, .09, .06), (.05, .23, .06, .05), (.28, .16, .07, .04), (-.5, .22, .05, .07)):
        a.box((x, y, .0168), (w, d, .002), 'roof_tar', bevel=0, role='ground')
    for end in (-1, 1):
        for k in range(5): oil(a, -.11 + end * (.30 + k * .025), .19 + (k % 2 - .5) * .05, .06, .012, .05 * k)
    for k in range(8): a.box((.2 - k * .12, .19, .0175), (.04, .005, .002), 'stripe', bevel=0, role='ground')
    for end in (-1, 1):
        for k in range(4): a.box((-.11 + end * .47, .19 + (k - 1.5) * .045, .0175), (.07, .026, .003), 'stripe', bevel=0, role='ground')
    for k in range(6):
        for s in (-1, 1): a.box((.25 - k * .17, .19 + s * .123, .02), (.014, .014, .012), 'lamp', bevel=0)
    pad(a, .1, -.05, .76, .2, 'concrete2')                                          # apron
    # artaudit 2026-12-23: one main hangar sized for the fighter (two .35 hangars stood smaller than the jet's .35 span):
    # r .26, .27 high, a .42 x .22 door, buttressed ends, a crown strip and ridge vents
    x, r, H = .1, .26, .27
    arch = [(x - r * math.cos(math.pi * k / 18), .02 + H * math.sin(math.pi * k / 18)) for k in range(19)]
    a.prism(arch, 'y', -.465, -.125, 'roof_air', bevel=0)
    a.box((x, -.12, .12), (.42, .012, .22), 'interior', bevel=0, role='detail')       # the open door: dark bay
    for s in (-1, 1):
        a.box((x + s * .235, -.118, .1), (.05, .016, .2), 'sidingd', bevel=0)          # door leaves run back
        a.box((x + s * .262, -.135, .06), (.022, .03, .12), 'concrete2', bevel=.003)   # end buttresses
    a.box((x, -.112, .238), (.46, .016, .03), 'sidingd', bevel=.002)                 # door head
    a.accent(x, -.104, .238, .44, .022, .012, .45)
    a.box((x, -.47, .13), (.44, .02, .26), 'siding', bevel=.003)
    for k in (-1, 0, 1): a.box((x + k * .16, -.29, .02 + H * math.sin(math.acos(min(1, abs(k * .16) / r))) - .004), (.03, .32, .008), 'glassb', bevel=0, role='detail')
    for y in (-.43, -.16): a.box((x + .09, y, .02 + H * math.sin(math.acos(.09 / r)) - .002), (.03, .03, .016), 'sidingd', bevel=.002)
    a.box((x, -.105, .0168), (.52, .008, .002), 'steel', bevel=0, role='ground')
    # control tower
    a.box((-.42, -.29, .2), (.1, .12, .4), 'concrete', bevel=.006)
    a.prism(polygon(-.42, -.29, .1, 8, math.pi / 8), 'z', .40, .41, 'concrete2', bevel=0)
    a.prism(polygon(-.42, -.29, .1, 8, math.pi / 8), 'z', .41, .47, 'glassb', bevel=0, inset=(1.12, 1.12))
    a.prism(polygon(-.42, -.29, .118, 8, math.pi / 8), 'z', .47, .485, 'roofl', bevel=.003)
    a.beam((-.42, -.29, .485), (-.42, -.29, .57), .004, 'steel', segs=6)
    a.beacon(-.42, -.29, .585, .032, 1.2)
    a.box((-.36, -.42, .05), (.12, .1, .1), 'siding', bevel=.005)
    # ops hut, fuel bowser, windsock
    a.box((-.43, .44, .05), (.25, .12, .1), 'siding', bevel=.005)
    a.box((-.43, .44, .105), (.27, .14, .012), 'roof_air', bevel=.002)
    for k in range(2): a.cyl((-.30 + k * .065, -.47, .03), 'x', .025, .025, .06, 'white', segs=12, bevel=0)
    a.beam((.47, .02, 0), (.47, .02, .22), .005, 'steel', segs=6)
    for k in range(3): a.cyl((.47 + k * .04, .02, .2), 'x', .02 - k * .004, .016 - k * .004, .04, 'hazard' if k % 2 == 0 else 'white', segs=8, bevel=0)
    # fb/unitexit 2026-12-28 (user: "remove the decoration vehicles around buildings, they look horrible"): no parked jet on the apron, nor the revetment round it
    # (the new aircraft taxi out of the hangar across it); a netted store by the tower
    oil(a, .12, -.02, .08, .05, .4)
    camo_net(a, -.25, -.21, .1, .07, .07)
    drums(a, -.27, -.34, 3)
    a.wall(.1, -.295, .53, .34); a.wall(-.42, -.29, .16, .19); a.wall(-.43, .44, .25, .12)
    a.mark(-.42, -.226, .3, .08, .03, .006)
    a.box((.1, -.29, .286), (.16, .2, .048), 'sidingd', bevel=.004)                 # emblem plinth on the crown
    emblem(a, .1, -.29, .31, .15)
    return finish(a)

def generator():
    """R44: a gas-turbine power station at base scale (the two hyperbolic cooling towers were 12 m tall, toy-sized beside a
    tank). A brick turbine hall with tall windows and a glazed roof monitor, twin steel exhaust stacks, a pipe rack to a
    mechanical-draft cooling block (louvred cells, three fan stacks breathing steam), day fuel tanks in a bund, and the
    transformer yard with portal gantries and lines in front."""
    t = 'power_plant'; a = Rec('Bld_' + t, t)
    plinth(a, 0, -.08, 1.0, .9)
    cx, cy, w, d, eave = -.19, -.22, .54, .51, .26
    a.box((cx, cy, .015), (w + .02, d + .02, .03), 'concrete2', bevel=.004)
    a.box((cx, cy, eave / 2), (w, d, eave), 'brick', bevel=.008)
    parapet_roof(a, cx, cy, w, d, eave, 'roof_gen')
    for k in range(6): a.box((cx - w / 2 + .045 + k * .09, cy + d / 2 + .004, eave / 2), (.018, .012, eave), 'brick', bevel=.002, role='detail')  # pilasters
    windows(a, cx, cy, w - .06, d, .03, 1, .2, 5, ('front',), 'glassb')
    side_windows(a, cx, cy, w, d, .03, 1, .2, 4, ('left',), 'glassb')
    roller_door(a, -.04, cy + d / 2, .14, .17)
    # the roof monitor over the turbine floor and the roof plant
    a.box((-.26, -.36, eave + .03), (.34, .11, .05), 'glassb', bevel=0)
    a.box((-.26, -.36, eave + .058), (.36, .13, .012), 'roof_gen', bevel=.002)
    hvac(a, -.40, -.10, eave + .01); hvac(a, .03, -.14, eave + .01)
    # twin exhaust stacks at the back corner, banded, on a collar
    for x in (-.02, .055):
        a.cyl((x, -.43, eave), 'z', .034, .028, .38, 'concrete2', segs=14, bevel=0)
        a.cyl((x, -.43, eave), 'z', .042, .042, .03, 'sidingd', segs=14, bevel=0)
        for k in range(2): a.cyl((x, -.43, eave + .22 + k * .1), 'z', .031 - k * .002, .031 - k * .002, .014, 'hazard', segs=14, bevel=0, role='detail')
        a.smoke(x, -.43, eave + .4, False, .42)
    # pipe rack from the hall to the cooling block
    for y in (-.32, -.06):
        for x in (.115, .165): a.beam((x, y, 0), (x, y, .15), .005, 'steel', segs=4)
        a.beam((.1, y - .01, .15), (.18, y - .01, .15), .004, 'steel', segs=4)
    for (y, r) in ((-.33, .014), (-.30, .011)):
        a.beam((.08, y, .165), (.2, y, .165), r, 'siding', segs=8)
        a.beam((.08, y + .26, .165), (.2, y + .26, .165), r, 'siding', segs=8)
    # the mechanical-draft cooling block: three cells, louvred walls, a fan stack on each
    bx, by, bw, bd, bh = .31, -.15, .22, .56, .2
    a.box((bx, by, bh / 2), (bw, bd, bh), 'concrete3', bevel=.006)
    a.box((bx, by, bh + .006), (bw + .01, bd + .01, .012), 'concrete2', bevel=.002)
    for k in range(3):
        y = by - bd / 2 + (k + .5) * bd / 3
        for j in range(4): a.box((bx + bw / 2 + .003, y, .03 + j * .028), (.006, bd / 3 - .04, .012), 'grille', bevel=0)
        a.box((bx, y, bh + .01), (.2, .006, .004), 'steel', bevel=0, role='detail') if k else None
        a.cyl((bx, y, bh + .012), 'z', .075, .068, .07, 'concrete3', segs=20, bevel=0)
        a.cyl((bx, y, bh + .078), 'z', .062, .062, .004, 'coal', segs=16, bevel=0)
        a.beam((bx - .06, y, bh + .079), (bx + .06, y, bh + .079), .004, 'steel', segs=4)
        a.smoke(bx, y, bh + .11, True, .42)
    for j in range(4): a.box((bx, by + bd / 2 + .003, .03 + j * .028), (bw - .04, .006, .012), 'grille', bevel=0)
    a.beam((bx + .1, by + bd / 2 - .02, 0), (bx + .1, by + bd / 2 - .02, bh + .05), .003, 'steel', segs=4)   # cage ladder
    # day fuel tanks in a low bund (front right)
    a.box((.36, .27, .012), (.24, .16, .006), 'concrete2', bevel=0, role='ground')
    for (x0, y0, x1, y1) in ((.24, .19, .48, .20), (.24, .34, .48, .35), (.24, .19, .25, .35), (.47, .19, .48, .35)):
        a.box(((x0 + x1) / 2, (y0 + y1) / 2, .018), (x1 - x0, y1 - y0, .036), 'concrete', bevel=.002)
    for x in (.31, .41):
        a.cyl((x, .27, .006), 'z', .045, .045, .13, 'olive2', segs=16, bevel=.003)
        a.cyl((x, .27, .136), 'z', .045, .02, .015, 'olive2', segs=16, bevel=0)
    a.beam((.31, .27, .1), (.18, .27, .1), .004, 'steel', segs=4)
    # transformer yard: plinths, transformers with fins, insulators, portal gantries, lines
    pad(a, -.26, .3, .46, .24, 'concrete2')
    for k in range(3):
        x = -.4 + k * .14
        a.box((x, .28, .055), (.08, .07, .09), 'sidingd', bevel=.005)
        for j in range(4): a.box((x - .03 + j * .02, .318, .055), (.006, .008, .08), 'dark', bevel=0)
        for j in range(3): a.cyl((x - .025 + j * .025, .27, .1), 'z', .006, .004, .045, 'concrete3', segs=6, bevel=0)
    for x in (-.47, -.05):
        for y in (.2, .40): a.beam((x, y, 0), (x, y, .2), .006, 'steel', segs=4)
        a.beam((x, .2, .2), (x, .40, .2), .005, 'steel', segs=4)
    for y in (.24, .3, .36): a.beam((-.47, y, .195), (-.05, y, .195), .0015, 'dark', segs=4)
    for k in range(5): a.box((-.49 + k * .11, .44, .03), (.004, .004, .06), 'steel', bevel=0)
    a.wall(-.19, -.22, .56, .53); a.wall(.31, -.15, .24, .58); a.wall(-.26, .28, .3, .1)
    a.mark(-.04, .042, .21, .14, .025, .006)
    emblem(a, -.17, -.12, eave + .013, .18)
    return finish(a)

def processor():
    """R44: the materials processor as a working plant. An ochre-roofed processing hall (.24 eave, gabled) fed by a ground
    hopper and conveyor through its front wall, a crusher house tower rising out of the back, a gallery conveyor over the
    roof to a battery of three silos, a truck loadout tower with a cargo truck under the chute, and a bunded fuel farm and
    ore heap in front."""
    t = 'depot'; a = Rec('Bld_' + t, t)
    plinth(a, 0, -.08, 1.02, .9)
    cx, cy, w, d, eave, ridge = -.07, -.17, .76, .58, EAVE_2ST, .31
    a.box((cx, cy, .015), (w + .02, d + .02, .03), 'concrete2', bevel=.004)
    a.box((cx, cy, eave / 2), (w, d, eave), 'siding', bevel=.008)
    for k in range(9): a.box((cx - w / 2 + .04 + k * .085, cy + d / 2 + .003, eave / 2), (.01, .006, eave), 'sidingd', bevel=0, role='detail')
    gable_x(a, cx - w / 2, cx + w / 2, cy, d, eave, ridge, 'roof_dep', oh=.014)
    for x in (-.30, -.10, .10): a.box((x, cy, ridge + .008), (.06, .035, .022), 'sidingd', bevel=.002)   # ridge ventilators
    side_windows(a, cx, cy, w, d, .1, 1, .12, 4, ('left',), 'glassb')
    for bay in range(2): roller_door(a, -.32 + bay * .25, cy + d / 2, .18, .14)    # artaudit: 3.5 m, a truck's door (was .17)
    # the crusher house: a taller block rising out of the back of the hall
    a.box((-.32, -.36, .21), (.2, .17, .42), 'sidingd', bevel=.006)
    parapet_roof(a, -.32, -.36, .2, .17, .42, 'roof_dep')
    a.box((-.32, -.272, .37), (.16, .006, .05), 'glassb', bevel=0)
    a.box((-.22 - .003, -.36, .37), (.006, .12, .05), 'glassb', bevel=0)
    hvac(a, -.35, -.39, .43)
    # silo battery with its gallery
    for k in range(3):
        y = -.47 + k * .16
        silo(a, .40, y, .05, .38, 'concrete3', .05)
        a.band(.40, y, .054, .26, .03, 14, 0., .35, accent=True)
    a.box((.40, -.31, .445), (.06, .4, .02), 'steel', bevel=.002)
    for k in range(3): a.beam((.40, -.47 + k * .16, .43), (.40, -.47 + k * .16, .445), .01, 'steel', segs=6)
    # ore in: a ground hopper with a grizzly, its conveyor into the hall's front wall
    a.prism([(-.36, .28), (-.26, .28), (-.26, .38), (-.36, .38)], 'z', 0, .06, 'rust', bevel=.003, inset=(1.2, 1.2))
    for k in range(4): a.box((-.31, .29 + k * .028, .062), (.1, .004, .004), 'steel', bevel=0)
    conveyor(a, (-.31, .29, .055), (-.31, .135, .17), 1)
    a.box((-.31, .124, .17), (.06, .008, .05), 'interior', bevel=0, role='detail')
    # gallery conveyors: crusher house -> silos -> loadout bin
    conveyor(a, (-.22, -.34, .40), (.37, -.31, .455), 2)
    conveyor(a, (.40, -.11, .455), (.39, .12, .36), 1)
    # truck loadout tower (front right) with a cargo truck under the chute
    for sx, sy in ((-1, -1), (1, -1), (1, 1), (-1, 1)):
        a.beam((.39 + sx * .09, .2 + sy * .1, 0), (.39 + sx * .09, .2 + sy * .1, .30), .008, 'steel', segs=6)
    # artaudit 2026-12-23: the bin and chute come down to the truck (the chute hung .07 above its canvas)
    a.prism([(.31, .11), (.47, .11), (.47, .29), (.31, .29)], 'z', .19, .30, 'rust', bevel=.004, inset=(1, 1))
    a.prism([(.37, .18), (.41, .18), (.41, .22), (.37, .22)], 'z', .125, .19, 'rust', bevel=0, inset=(3.5, 3.5))
    a.box((.39, .2, .31), (.18, .2, .014), 'roof_dep', bevel=.002)
    # fb/unitexit 2026-12-28 (user: "remove the decoration vehicles around buildings, they look horrible"): the loadout bay stands empty (a cargo truck stood under the chute)
    # fuel farm: two horizontal tanks on saddles in a low bund, a fill stand; an ore heap by the hopper
    a.box((.03, .36, .015), (.30, .15, .004), 'concrete2', bevel=0, role='ground')
    for (x0, y0, x1, y1) in ((-.12, .285, .18, .295), (-.12, .425, .18, .435), (-.12, .285, -.11, .435), (.17, .285, .18, .435)):
        a.box(((x0 + x1) / 2, (y0 + y1) / 2, .02), (x1 - x0 + .002, y1 - y0 + .002, .04), 'concrete', bevel=.002)
    for y in (.325, .395):
        for x in (-.05, .1): a.box((x, y, .02), (.02, .05, .04), 'concrete2', bevel=.002)
        a.cyl((-.09, y, .055), 'x', .03, .03, .24, 'olive2', segs=14, bevel=.003)
        a.cyl((.03, y, .085), 'z', .008, .008, .01, 'dark', segs=8, bevel=0)
    a.beam((.15, .325, .05), (.15, .395, .05), .004, 'steel', segs=4)
    a.box((.22, .36, .05), (.03, .03, .1), 'hazard', bevel=.003)
    a.cyl((-.44, .3, .005), 'z', .07, .01, .07, 'ore', segs=12, bevel=0)
    a.cyl((-.42, -.5, .005), 'z', .07, .01, .06, 'coal', segs=12, bevel=0)                 # spill heap behind the crusher
    a.wall(-.07, -.17, .78, .59); a.wall(.39, .2, .22, .26); a.wall(.4, -.31, .1, .44); a.wall(-.39, -.45, .2, .2)
    for bay in range(2): a.mark(-.32 + bay * .25, cy + d / 2 + .01, .18, .03, .02, .015)
    slope = (ridge - eave) / (d / 2 + .014)
    emblem(a, .1, cy + d / 4, ridge - slope * d / 4, .16, -math.atan(slope))
    return finish(a)

def lab():
    """The systems lab: a white two-storey institute with a glass band and an observatory dome, a test wing with an
    antenna array, a big radome on its drum (accent ring) and a dish on a pedestal."""
    t = 'advanced_lab'; a = Rec('Bld_' + t, t)
    plinth(a, 0, -.08, 1.04, .9)
    a.box((.22, -.23, .15), (.43, .47, .30), 'roof_lab', bevel=.01)
    a.box((.22, -.23, .16), (.44, .48, .05), 'glassb', bevel=0, role='glass')
    windows(a, .22, -.23, .4, .47, .02, 1, .1, 5, ('front', 'back'), 'glassb')
    parapet_roof(a, .22, -.23, .43, .47, .30, 'roofl')
    a.cyl((.22, -.3, .30), 'z', .13, .13, .04, 'concrete2', segs=24, bevel=0)
    a.lathe([(0, .34), (.125, .34)] + [(.125 * math.cos(k * math.pi / 16), .34 + .125 * math.sin(k * math.pi / 16)) for k in range(1, 9)], 'z', 'concrete3', segs=24)
    a.box((.22, -.3, .43), (.03, .2, .09), 'dark', bevel=0, role='detail')                # the dome's slit
    a.box((-.30, -.19, .1), (.34, .56, .2), 'concrete', bevel=.008)
    parapet_roof(a, -.30, -.19, .34, .56, .2, 'roofl')
    windows(a, -.30, -.19, .34, .56, .0, 2, .09, 4, ('front',), 'glassb')
    side_windows(a, -.30, -.19, .34, .56, .0, 2, .09, 6, ('left',), 'glassb')
    a.box((-.03, -.2, .09), (.12, .2, .18), 'glassb', bevel=0)                            # glass atrium link
    a.box((-.03, -.2, .186), (.13, .21, .012), 'roofl', bevel=.002)
    for k in range(3):                                                                    # antenna array on the wing
        x = -.40 + k * .1
        a.beam((x, -.43, .21), (x, -.43, .52), .004, 'steel', segs=6)
        for j in range(2): a.box((x, -.43, .44 + j * .05), (.07 - j * .02, .005, .005), 'white', bevel=0)
    # radome on its drum at the front corner, dish on a pedestal
    a.cyl((-.30, .30, 0), 'z', .1, .1, .09, 'concrete', segs=20, bevel=.003)
    a.band(-.30, .30, .104, .075, .03, 20, 0., .55, accent=True)
    a.ellipsoid((-.30, .30, .17), (.11, .11, .1), 'roof_lab', segs=20, rings=10)
    a.cyl((.33, .27, 0), 'z', .04, .03, .12, 'concrete2', segs=12, bevel=0)
    dish(a, .33, .27, .16, .1, (-.3, .5, 1))
    pad(a, .06, .31, .4, .22, 'tarmac')
    # fb/unitexit 2026-12-28: a vehicle door in the institute's front (the server's FACILITY_DOORS advanced_lab), under the
    # glass band; the client rolls it up when a vehicle comes out
    roller_door(a, .22, .005, .24, .12)
    a.wall(.22, -.23, .43, .47); a.wall(-.30, -.19, .34, .56)
    a.mark(.22, .007, .27, .14, .03, .006)
    a.flag(.42, .29, .42)
    emblem(a, -.30, -.1, .213, .2)
    return finish(a)

def missile_silo():
    """The strategic missile facility: a hardstand with two massive blast doors (hazard seam), earth-and-concrete
    berms each side, a rear blast wall, a white missile on its erector with a service tower, and a low control bunker
    with its dish."""
    t = 'missile_silo'; a = Rec('Bld_' + t, t)
    plinth(a, .05, -.17, 1.12, .96)
    a.box((.1, -.17, .025), (.76, .76, .05), 'concrete2', bevel=.008)                  # hardstand
    # nuke VFX pass (2026-12-13): the blast doors are no longer modelled shut. The model has the open shaft (a steel lip
    # round a black well) and the rails the leaves run on; the client draws the two leaves and slides them apart at a
    # launch (CityRenderer.SiloDoors.cs: leaves .2 x .44, top at .063, sliding .18 out under the collar).
    a.cyl((.1, -.17, .0485), 'z', .172, .172, .003, 'steel', segs=20, bevel=0)           # the shaft's lip
    a.cyl((.1, -.17, .05), 'z', .155, .155, .0016, 'slit', segs=20, bevel=0)             # the well, black
    for s in (-1, 1):
        for k in (-1, 1): a.box((.1 + s * .27, -.17 + k * .16, .0505), (.3, .014, .004), 'steel', bevel=0, role='detail')   # rails
    for x in (.56, -.36):                                                                  # berms
        a.prism([(x - .045, -.56), (x + .045, -.56), (x + .045, .22), (x - .045, .22)], 'z', 0, .1, 'earth', bevel=.01, inset=(.6, .98))
        a.box((x, -.17, .105), (.03, .76, .012), 'grass', bevel=0)
    a.box((.1, -.62, .07), (.9, .066, .14), 'concrete', bevel=.006)                     # rear blast wall
    # nuke pass (2026-12-13): the missile lives in the shaft, not on an erector (it launched from underground and the
    # white missile stayed standing afterwards). A cast collar rings the doors, two steam vent stacks flank the shaft
    # (the client's SiloVent breathes from them while a missile is ready), the service gantry is a slim crane over the
    # rear wall, and red warning beacons stand at the pad corners.
    for k in range(16):                                                                   # the collar: battered segments
        ang = k * math.pi / 8
        a.obox(.1 + math.sin(ang) * .3, -.17 + math.cos(ang) * .3, .05, .1, .13, .05, ang, 'concrete' if k % 2 else 'concrete2', bevel=.006)
    for s in (-1, 1):                                                                     # vent stacks with grilles
        x = .1 + s * .3
        a.cyl((x, -.53, .05), 'z', .04, .036, .16, 'concrete2', segs=12, bevel=.004)
        a.cyl((x, -.53, .21), 'z', .03, .03, .012, 'dark', segs=12, bevel=0)
        for k in range(3): a.box((x, -.53 - .02 + k * .02, .222), (.06, .005, .004), 'grille', bevel=0, role='detail')
    a.beam((.32, -.56, .14), (.32, -.56, .44), .012, 'steel', segs=6)                     # service gantry
    a.beam((.32, -.56, .44), (.08, -.42, .44), .01, 'steel', segs=6)
    a.box((.08, -.42, .405), (.04, .04, .05), 'olive', bevel=.003)
    for x, y in ((-.26, -.5), (.46, -.5), (-.26, .16), (.46, .16)):                      # warning beacons
        a.cyl((x, y, .05), 'z', .008, .008, .08, 'steel', segs=6, bevel=0)
        a.beacon(x, y, .14, .022, 1.4)
    # control bunker
    a.box((-.39, .17, .085), (.21, .32, .17), 'concrete', bevel=.012)
    a.prism([(-.5, .0), (-.28, .0), (-.28, .34), (-.5, .34)], 'z', 0, .12, 'earth', bevel=.01, inset=(1.08, 1.05))
    a.box((-.39, .17, .176), (.22, .33, .014), 'concrete2', bevel=.003)
    roller_door(a, -.39, .33, .1, .11)
    dish(a, -.42, .12, .3, .07, (.3, .4, 1))
    for k in range(3): a.cyl((-.35 + k * .025, .26, .183), 'z', .004, .004, .08 + k * .03, 'steel', segs=4, bevel=0)
    a.wall(.1, -.17, .76, .76); a.wall(.56, -.17, .08, .78); a.wall(-.36, -.17, .08, .78); a.wall(.1, -.62, .9, .066)
    a.wall(-.39, .17, .23, .34)
    a.mark(-.39, .332, .15, .12, .025, .006)
    a.flag(.45, .32, .42)
    emblem(a, .1, .13, .05, .13)   # nuke VFX pass: lies on the hardstand in front of the shaft (it sat on the old doors)
    return finish(a)

# ================================================================== field defenses (bodies; heads stay in build_defenses.py)
def bag_arc(a, r, a0, a1, rows=3, bag=.05, key='sandbag', z0=0., cy=0.):
    # artaudit 2026-12-23: filled bags that bend round the arc (dk_bag_run), was straight boxes chording it
    n = max(2, int(abs(a1 - a0) * r / bag))
    pts = [(math.sin(a0 + (a1 - a0) * k / n) * r, cy + math.cos(a0 + (a1 - a0) * k / n) * r) for k in range(n + 1)]
    dk_bag_run(a, pts, rows=rows, z0=z0, seed=int(abs(r * 1000 + a0 * 100)) & 1023, L=bag)

def bag_line(a, x0, y0, x1, y1, rows=3, bag=.05, z0=0.):
    # artaudit 2026-12-23: filled bags in running bond (dk_bag_run), was bevelled boxes
    dk_bag_run(a, [(x0, y0), (x1, y1)], rows=rows, z0=z0, seed=int(abs(x0 * 1000 + y0 * 100 + z0 * 10)) & 1023, L=bag)

def crates(a, x, y, n=2, z0=0.):
    for k in range(n):
        a.box((x + k * .045, y, z0 + .018), (.04, .03, .036), 'crate', bevel=.003)
        a.box((x + k * .045, y, z0 + .037), (.042, .032, .003), 'olive', bevel=0)

def barrel(a, base, d, length, r0, r1, key='gun', segs=10, brake=True):
    a.cyl(base, d, r0, r1, length, key, segs=segs, bevel=0)
    if brake:
        tip = tuple(base[i] + d[i] * length for i in range(3))
        a.cyl(tip, d, r1 * 1.7, r1 * 1.7, length * .1, 'gun', segs=8, bevel=0)

def chevron_plate(a, x, y, z):
    a.box((x, y, z), (.09, .008, .05), 'concrete2', bevel=.002, role='detail')
    a.plate(x, y, z)

# defences agent 2026-12-13: the field-defence bodies (d_barricade .. d_repair) live in build_defense_bodies.py, run here
# in this namespace (it uses Rec, finish, polygon, se_buildkit); edit them there.
exec(compile(open(os.path.join(HERE, 'build_defense_bodies.py'), encoding='utf8').read(), 'build_defense_bodies.py', 'exec'))

# ================================================================== base-art 2026-12-13: yard clutter vignettes
# Drawn by CityRenderer.BasePresentation in the gaps between a held base's sockets (no collision walls, no team marks).
# Frame as the facilities: +Y faces the headquarters; each fits about 0.40 x 0.30.
def cargo_truck(a, x, y, yaw, key='olive2', canvas='camonet', k=1.):
    """A canvas-backed cargo truck; k = 1.5 matches the in-game cargo truck (about .16 x .25 map units)."""
    s, c = math.sin(yaw), math.cos(yaw)
    def P(u, v): return (x + (u * c + v * s) * k, y + (-u * s + v * c) * k)
    px, py = P(0, 0); a.obox(px, py, .012 * k, .022 * k, .05 * k, .16 * k, yaw, 'dark', bevel=0)              # chassis
    px, py = P(0, .055); a.obox(px, py, .02 * k, .055 * k, .052 * k, .045 * k, yaw, key, bevel=.004)           # cab
    px, py = P(0, .077); a.obox(px, py, .04 * k, .053 * k, .046 * k, .004 * k, yaw, 'glassb', bevel=0)         # screen
    px, py = P(0, -.025); a.obox(px, py, .022 * k, .032 * k, .056 * k, .11 * k, yaw, key, bevel=.002)          # bed
    px, py = P(0, -.025); a.obox(px, py, .032 * k, .066 * k, .054 * k, .108 * k, yaw, canvas, bevel=.008)      # canvas tilt
    for v in (.055, -.01, -.06):
        for u in (-1, 1):
            px, py = P(u * .026, v)
            a.cyl((px - c * .004 * u * k, py + s * .004 * u * k, .012 * k), (c, -s, 0), .012 * k, .012 * k, .009 * k, 'rubber', segs=8, bevel=0)

def pallet_stack(a, x, y, n=2, key='crate', tarp=False):
    a.box((x, y, .004), (.06, .06, .008), 'timber', bevel=0)
    for k in range(n): a.box((x + (k % 2) * .004, y, .008 + .014 + k * .028), (.052, .052, .026), key, bevel=.003)
    if tarp: a.box((x, y, .008 + n * .028 + .002), (.064, .064, .008), 'camonet', bevel=.004)

# ================================================================== build
makers = [lambda: headquarters(1), lambda: headquarters(2), lambda: headquarters(3), barracks, vehicle_works, heavy_weapons,
          airfield, generator, processor, lab, missile_silo,
          d_barricade, d_guard_post, d_bunker, d_at, d_aa, d_mg, d_fort, lambda: d_fort(2), lambda: d_fort(3), d_sensor, d_artillery, d_repair, d_mg2]
for m in makers: m()
recs = [r for r in BUILT if not ONLY or r.name in ONLY or r.t in ONLY]

stats, layout = [], []
for r in ([] if NOBUILD else recs):
    t0 = time.time()
    row = [r.name]
    for stage in range(4):
        name = r.name + '_s%d' % stage
        p0 = os.path.join(OUT, name + '.bytes')
        if LODS_ONLY and os.path.exists(p0):
            with open(p0, 'rb') as fh: f = struct.unpack_from('<II', fh.read(12), 4)[1] // 3
        else:
            a = realize(r, stage)
            v, f = a.export(p0, ao_radius=.07, ao_rays=12, atlas=BASE_ATLAS, scale=r.scale)
        lo = '-'
        if f > LOD_TRIS:
            b = realize(r, stage, lod=True)
            _, lo = b.export(os.path.join(OUT, b.name + '.bytes'), ao_radius=.07, ao_rays=8, atlas=BASE_ATLAS, scale=r.scale)
            if lo > f * .85:   # the cheap build saved nothing (coarser damage can add rubble): no level 1
                os.remove(os.path.join(OUT, b.name + '.bytes')); lo = '-'
        else:
            p = os.path.join(OUT, name + '_lo.bytes')
            if os.path.exists(p): os.remove(p)
        c = realize(r, stage, lod=True)
        se_lod.simplify_static(c, LOD2_LONG, LOD2_THIN, int(f * LOD2_SHARE), .5)
        _, l2 = c.export(os.path.join(OUT, name + '_lod2.bytes'), ao_radius=.07, ao_rays=5, atlas=BASE_ATLAS, scale=r.scale)
        row.append('%d/%s/%d' % (f, lo, l2))
    stats.append('%-26s ' % row[0] + '  '.join('s%d %-12s' % (i, c) for i, c in enumerate(row[1:])))
    layout += r.layout_lines({1: blasts_for(r, 1), 2: blasts_for(r, 2)})
    print('[se] %s  (%.1fs)' % (stats[-1], time.time() - t0), flush=True)

if ONLY and layout and not LODS_ONLY and not NOBUILD:
    # a partial build replaces only its own keys' records in the existing layout (base-art 2026-12-12)
    p = os.path.join(OUT, 'BuildingLayout.txt')
    keys = {r.t for r in recs}
    old = open(p).read().splitlines() if os.path.exists(p) else []
    kept = [l for l in old if not (len(l.split(' ')) > 1 and l.split(' ')[1] in keys)]
    with open(p, 'w', newline='\n') as fh: fh.write('\n'.join(kept + layout) + '\n')
if not ONLY and not NOBUILD:
    if not LODS_ONLY:
        with open(os.path.join(OUT, 'BuildingLayout.txt'), 'w') as fh: fh.write('\n'.join(layout) + '\n')
    with open(os.path.join(HERE, 'BuildingStats.txt'), 'w') as fh:
        fh.write('triangles per stage: full/_lo/_lod2 (s0 intact, s1 damaged, s2 heavily damaged, s3 destroyed)\n' + '\n'.join(stats) + '\n')
print('[se] wrote %d buildings to %s' % (len(recs), OUT))
