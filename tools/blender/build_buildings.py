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
import bpy, sys, os, math, importlib, time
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
    'sandbag': ((.64, .58, .45), FABRIC), 'sandbag2': ((.58, .53, .41), FABRIC), 'gabion': ((.56, .52, .42), FABRIC),
    'olive2': ((.40, .44, .32), PLAIN), 'olive': ((.47, .51, .38), ARMOR), 'hazard': ((.64, .54, .30), PLAIN),
    'rust': ((.55, .37, .26), SHEET), 'crate': ((.50, .38, .24), PLAIN), 'earth': ((.50, .43, .32), SOIL),
    'timber': ((.52, .40, .27), PLAIN), 'gun': ((.30, .31, .30), ARMOR), 'slit': ((.08, .08, .08), PLAIN),
    'white': ((.84, .84, .81), PLAIN), 'stripe': ((.84, .83, .78), PLAIN), 'ore': ((.46, .36, .28), SOIL), 'coal': ((.20, .19, .18), SOIL),
    'grass': ((.40, .47, .30), SOIL),
    # 0.8.1 polish: sod on the defences' berms and roofs (the 'grass' tufts read as bright green squares in game)
    'sod': ((.27, .28, .19), SOIL),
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

def floodlight(a, x, y, h=.42):
    a.cyl((x, y, 0), 'z', .01, .008, h, 'steel', segs=8, bevel=0)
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
    for r in range(rows):
        n = int(length / .05)
        for k in range(n):
            off = -length / 2 + (k + .5 + (r % 2) * .5) * length / n
            px, py = (x + off, y) if along_x else (x, y + off)
            a.box((px, py, .012 + r * .022), (.048 if along_x else .03, .03 if along_x else .048, .022), 'sandbag', bevel=.006)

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

def headquarters(tier):
    """Base-art 2026-12-12 (user: the stacked sci-fi drum read as a toy and barely changed at 20 % health): a grounded
    command post. An octagonal reinforced-concrete command bunker (battered footing, buttresses, firing slits, sandbagged
    parapet) carries an offset two-storey command block; tier 2 adds an observation tower, tier 3 a taller tower with a
    flak platform and a second antenna array. The roof deck holds MG nests, a camouflage net, a generator, fuel drums, a
    lattice radio mast with guy wires, whip antennas and a dish. Team colour: two insignia plates, the flags and the mast
    beacon only (the old team bands are gone). Damage is hand placed (blast_override) on what the RTS camera sees: the
    command block's front corner and the parapet at s1; at s2 half the command block collapses, the bunker wall is
    breached, the tower top is blown off and the mast falls. The octagon's inradius stays .49 (the gates dock at .505)."""
    t = 'town' if tier == 1 else 'town_t%d' % tier
    a = Rec('Bld_' + t, t, seed=4100 + tier)
    R = .53                                       # bunker circumradius: inradius .49
    OCT = polygon(0, 0, R, 8, math.pi / 8)        # faces centred on k * 45 degrees
    a.prism(polygon(0, 0, .70, 8, math.pi / 8), 'z', -.08, .02, 'apron', bevel=.006, role='ground')
    a.prism(polygon(0, 0, .565, 8, math.pi / 8), 'z', .015, .055, 'conc_d', bevel=.006)        # battered footing
    a.prism(OCT, 'z', .05, .215, 'conc_hq', bevel=.006)                                          # bunker walls
    deck = .215
    a.prism(polygon(0, 0, R - .03, 8, math.pi / 8), 'z', deck - .004, deck + .004, 'roof_tar', bevel=0, role='detail')
    for k in range(8):
        ang = k * math.pi / 4
        # parapet, buttress at each corner, two firing slits per face, a drain stain under the parapet spout
        hq_face(a, k, R, deck, deck + .032, R * 2 * math.sin(math.pi / 8) + .004, .026, 'conc_hq2', bevel=.004)
        va = ang + math.pi / 8
        a.obox(math.sin(va) * (R - .005), math.cos(va) * (R - .005), .05, deck - .01, .05, .05, va, 'conc_hq2', bevel=.004)
        for s in (-1, 1):
            hq_face(a, k, R, .118, .142, .075, -.006, 'slit', bevel=0, along=s * .1)
            hq_face(a, k, R, .142, .152, .095, -.016, 'conc_hq2', bevel=.002, along=s * .1, role='detail')   # slit hood
    # the command block, offset forward: two storeys, chamfered corners, observation windows, a tar roof with a lip
    cy, bw, bd, top = .04, .50, .36, deck + .15
    a.prism(rounded_outline(0, cy, bw, bd, .05, n=1), 'z', deck, top, 'conc_hq', bevel=.005)
    for (ox, oy, w, d) in ((0, cy + bd / 2, bw - .14, .006), (0, cy - bd / 2, bw - .14, .006)):
        for f in range(2):
            z = deck + .035 + f * .062
            for k in range(4):
                x = -bw / 2 + .09 + k * (bw - .18) / 3
                a.box((x, oy + (.003 if oy > cy else -.003), z), (.058, .006, .026), 'window', bevel=0)
                a.box((x, oy + (.006 if oy > cy else -.006), z + .018), (.07, .012, .006), 'conc_hq2', bevel=0, role='detail')
    for sx in (-1, 1):   # side windows
        for f in range(2):
            a.box((sx * (bw / 2 + .003), cy, deck + .035 + f * .062), (.006, .1, .026), 'window', bevel=0)
    a.box((0, cy, top + .006), (bw - .03, bd - .03, .012), 'roof_tar', bevel=0)
    for s in (-1, 1):
        a.box((0, cy + s * (bd / 2 - .007), top + .016), (bw - .02, .014, .022), 'conc_hq2', bevel=.002)
        a.box((s * (bw / 2 - .007), cy, top + .016), (.014, bd - .02, .022), 'conc_hq2', bevel=.002)
    # entrance: a sandbagged blast porch on the command block's front, a steel door
    a.box((0, cy + bd / 2 + .03, deck + .045), (.12, .06, .09), 'conc_hq2', bevel=.004)
    a.box((0, cy + bd / 2 + .061, deck + .04), (.06, .004, .07), 'door', bevel=0)
    bag_line(a, -.09, cy + bd / 2 + .075, -.045, cy + bd / 2 + .075, rows=2, bag=.04, z0=deck)
    bag_line(a, .045, cy + bd / 2 + .075, .09, cy + bd / 2 + .075, rows=2, bag=.04, z0=deck)
    # roof deck clutter: MG nests on the two front diagonals, camouflage net over the back left, generator, drums
    for sx in (-1, 1):
        nx, ny = sx * .33, .30
        for (x0, y0, x1, y1) in ((nx - .06, ny + .05, nx + .06, ny + .05), (nx + sx * .06, ny + .05, nx + sx * .06, ny - .05)):
            bag_line(a, x0, y0, x1, y1, rows=3, bag=.034, z0=deck)
        a.beam((nx, ny, deck + .07), (nx + sx * .03, ny + .09, deck + .075), .004, 'gun', segs=6)
    for (x, y, h, tl) in ((-.30, -.26, .085, -.15), (-.16, -.36, .08, .12)):
        a.beam((x, y, deck), (x, y, deck + h), .004, 'timber', segs=4)
    a.rbox((-.24, -.30, deck + .078), (.24, .16, .004), (.1, -.08, .35), 'camonet')
    a.rbox((-.31, -.22, deck + .06), (.10, .12, .004), (.0, -.5, .35), 'camonet')
    a.box((.10, -.32, deck + .03), (.10, .07, .06), 'olive2', bevel=.006)                  # generator
    a.cyl((.10, -.36, deck + .06), 'z', .008, .008, .05, 'dark', segs=6, bevel=0)
    for k in range(4): a.cyl((.24 + (k % 2) * .03, -.12 - (k // 2) * .03, deck), 'z', .014, .014, .042, 'drum', segs=10, bevel=0)
    crates(a, -.40, .06, 2, deck)
    # radio mast with guy wires (back right), whip antennas and a dish on the command block
    mast_h = {1: .34, 2: .42, 3: .50}[tier]
    mx, my = .30, -.28
    lattice_mast(a, mx, my, deck, mast_h, w=.045)
    for (gx, gy) in ((.46, -.12), (.12, -.44), (.47, -.45)):
        a.beam((mx, my, deck + mast_h * .8), (gx, gy, deck + .004), .0012, 'cable', segs=3)
    a.beacon(mx, my, deck + mast_h + .13, .02, .9)
    for k in range(3): a.cyl((-.20 + k * .04, cy - .12, top + .012), 'z', .004, .003, .16 + k * .05, 'steel', segs=5, bevel=0)
    dish(a, .14, cy - .08, top + .07, .06, (.4, .5, 1))
    if tier >= 2:
        # observation tower on the command block's back left: a concrete shaft, a slit-windowed cab, a flat overhanging roof
        tx, ty = -.12, cy - .06
        t1 = top + (.17 if tier == 2 else .26)
        a.box((tx, ty, (top + t1) / 2), (.16, .16, t1 - top), 'conc_hq', bevel=.004)
        a.box((tx, ty, t1 + .04), (.19, .19, .08), 'conc_hq2', bevel=.004)
        for k in range(4):
            ang = k * math.pi / 2
            a.obox(tx + math.sin(ang) * .096, ty + math.cos(ang) * .096, t1 + .028, t1 + .056, .15, .006, ang, 'window', bevel=0)
        a.box((tx, ty, t1 + .088), (.23, .23, .016), 'roof_tar', bevel=.003)
        bag_line(a, tx - .08, ty + .08, tx + .08, ty + .08, rows=1, bag=.03, z0=t1 + .096)
        a.cyl((tx + .06, ty - .06, t1 + .096), 'z', .003, .003, .14, 'steel', segs=5, bevel=0)
        floodlight_at = (tx - .07, ty + .07, t1 + .096)
        a.box((floodlight_at[0], floodlight_at[1], floodlight_at[2] + .02), (.04, .02, .025), 'dark', bevel=.003)
        a.mount(.0, -.36, deck + .004)
    else:
        a.mount(.0, -.36, deck + .004)
    if tier >= 3:
        # flak platform on the back: a sandbagged gun pit on a concrete plinth, ammunition boxes, a second antenna array
        a.prism(polygon(-.30, .12, .09, 8, math.pi / 8), 'z', deck, deck + .05, 'conc_hq2', bevel=.004)
        for k in range(8):
            ang = k * math.pi / 4
            if k == 2: continue
            a.box((-.30 + math.sin(ang) * .085, .12 + math.cos(ang) * .085, deck + .065), (.05, .03, .03), 'sandbag', bevel=.008)
        crates(a, -.10, -.40, 2, deck)
        for k in range(4): a.cyl((.36, .10 + k * .035, deck), 'z', .003, .003, .2 + (k % 2) * .06, 'steel', segs=5, bevel=0)
        dish(a, .36, -.05, deck + .08, .07, (-.4, .3, 1))
    # the apron: hesco walls on the four diagonal faces (to one side, clear of the gates), floodlights, a parked jeep
    for k in (1, 3, 5, 7):
        ang = k * math.pi / 4
        s, c = math.sin(ang), math.cos(ang)
        for j in range(2):
            u = .07 + j * .085
            x, y = s * .585 + c * u, c * .585 - s * u
            a.obox(x, y, .02, .10, .08, .08, ang, 'gabion', bevel=.006)
    for s in (-1, 1): floodlight(a, s * .60, -.30, .30)
    # team colour: insignia plates on the command block front and back, flags, the mast beacon (no bands)
    a.mark(0, cy + bd / 2 + .004, top - .012, .09, .05, .006)
    a.mark(0, cy - bd / 2 - .004, top - .012, .09, .05, .006)
    a.flag(-.42, .45, .5); a.flag(.42, .45, .5)
    a.wall(0, 0, .98, .98); a.wall(0, 0, .98, .98, math.pi / 4)
    from se_buildkit import Blast
    tw = (-.12, cy - .06, top + (.17 if tier == 2 else .26) + .05) if tier >= 2 else (-.12, cy, top)
    # s1: the command block's front corner blown in, a parapet and wall-top breach at the front left and back right, the
    # tower cab holed; s2: those grown, half the command block collapsed, the bunker wall breached, tower top and mast down
    s1 = [Blast((.23, cy + .17, top - .02), .13, .12), Blast((-.42, .22, deck + .01), .12), Blast((.36, -.34, deck), .12),
          Blast(tw, .08)]
    s2 = [Blast((.21, cy + .15, top - .02), .17), Blast((-.42, .22, deck - .04), .16, .2),
          Blast((-.08, cy + .04, top), .22, .36, collapse=True), Blast((.38, -.36, deck - .05), .15, .2),
          Blast(tw, .12), Blast((mx, my, deck + mast_h * .6), .09), Blast((.05, -.47, .12), .10)]
    a.blast_override = {1: s1, 2: s2}

    def ruin(b, cy=cy, bw=bw, bd=bd, mx=mx, my=my, mast_h=mast_h):
        """s3: the command block and tower fall onto the bunker: a broad mound of slabs inside the wall stubs, a
        spill out through a breach, the mast lying across the apron, bent rebar stubs."""
        b.new_pid()
        b.heap(0, cy, bw * .5, bd * .52, .15, ['conc_hq~1', 'conc_hq~2', 'rubble', 'conc_hq', 'roof_tar~1'], 22)
        b.new_pid()
        b.heap(-.30, -.22, .16, .14, .08, ['conc_hq~1', 'rubble', 'rubble2'], 9)
        b.new_pid()
        b.heap(.42, .30, .14, .12, .06, ['conc_hq~1', 'rubble', 'conc_d~1'], 7)     # spill through the front breach
        if not b.lod:
            for k in range(5):
                ang = k * 1.3 + .4
                b.new_pid()
                b.slab(math.sin(ang) * .2, cy + math.cos(ang) * .13, .12 + (k % 2) * .03, .12, .09, .016, .5 + (k % 3) * .2, ang, 'conc_hq~1')
            for k in range(6):
                ang = k * 1.05
                b.column(math.sin(ang) * .22, cy + math.cos(ang) * .15, .06, .26 + (k % 3) * .05, .6 if k % 2 else 0, ang)
        b.new_pid()
        L = mast_h * .9
        b.a.beam((mx, my, .03), (mx + L * .8, my - L * .45, .025), .012, 'steel~2', segs=4)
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
    tower behind, and in front a trodden drill yard with faded lines, hurdles, a sandbagged range and a scout car."""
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
    jeep(a, .04, .29, 1.3, k=1.6)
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
    """R44: a vehicle assembly hall. One corrugated hall under twin gables with a .28 eave and two tank-sized bays (one open
    on a tank rolling out at its in-game size, one shut), side glazing and ridge lights; a two-storey brick office; and on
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
    # the bays: left shut, right open on a tank rolling out (both sized for the tank the hall builds)
    roller_door(a, -.30, y1, .30, .23)
    a.box((.10, y1 - .002, .12), (.30, .012, .24), 'interior', bevel=0, role='detail')
    for s in (-1, 1): a.box((.10 + s * .158, y1 + .006, .125), (.016, .016, .25), 'hazard', bevel=0)
    a.box((.10, y1 + .006, .252), (.33, .016, .02), 'hazard', bevel=0)
    tank(a, .10, .17, 0., UNIT_K)
    for x in (-.30, .10): a.accent(x, y1 + .017, .262, .2, .012, .012, .4)
    # the office: two storeys, flat roof, the emblem
    a.box((.42, -.25, EAVE_2ST / 2), (.22, .44, EAVE_2ST), 'brick', bevel=.008)
    parapet_roof(a, .42, -.25, .22, .44, EAVE_2ST, 'roof_tar')
    windows(a, .42, -.25, .22, .44, .0, 2, .12, 2); side_windows(a, .42, -.25, .22, .44, .0, 2, .12, 4, ('right',))
    a.box((.42, -.028, .05), (.05, .008, .09), 'door', bevel=0, role='detail')
    hvac(a, .42, -.42, EAVE_2ST + .01)
    emblem(a, .42, -.2, EAVE_2ST + .013, .14)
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
    eave (it stood a storey above every other facility), the crane to .40, and the howitzer is at its in-game size."""
    t = 'heavy_weapons'; a = Rec('Bld_' + t, t)
    plinth(a, 0, -.08, 1.04, .9)
    a.box((.12, -.18, .015), (.69, .48, .03), 'concrete2', bevel=.004)
    a.box((.12, -.18, EAVE_HALL / 2), (.67, .46, EAVE_HALL), 'brickr', bevel=.008)
    gable_x(a, -.215, .455, -.18, .46, EAVE_HALL, .33, 'roof_hvy', oh=.015)
    a.box((.12, -.18, .355), (.62, .14, .04), 'glassb', bevel=0)                        # clerestory monitor
    gable_x(a, -.19, .43, -.18, .14, .375, .40, 'roof_hvy', oh=.01)
    for k in range(5): a.box((-.18 + k * .15, .053, EAVE_HALL / 2), (.024, .02, EAVE_HALL), 'concrete2', bevel=.002, role='detail')
    roller_door(a, .12, .05, .30, .23)
    a.accent(.12, .07, .265, .32, .02, .012, .45)
    side_windows(a, .12, -.18, .67, .46, .03, 2, .12, 5, ('right',))
    a.box((-.39, -.2, .07), (.2, .36, .14), 'concrete', bevel=.01)                      # proof bunker, earth-banked
    a.prism([(-.5, -.39), (-.5, -.01), (-.47, -.01), (-.47, -.39)], 'z', 0, .1, 'earth', bevel=.01, inset=(1, .9))
    a.box((-.39, -.2, .146), (.21, .37, .012), 'concrete2', bevel=.003)
    # the gantry crane: legs on rails either side of the yard, a girder over the hall front, trolley and barrel
    for x in (-.24, .48):
        a.box((x, .02, .004), (.02, .84, .008), 'steel', bevel=0, role='ground')
        for y in (.1, .34):
            a.beam((x, y, 0), (x, y, .40), .011, 'crane', segs=6)
        a.beam((x, .1, .38), (x, .34, .38), .009, 'crane', segs=6)
        a.box((x, .22, .012), (.04, .3, .024), 'crane', bevel=.003)
    a.box((.12, .22, .41), (.76, .05, .05), 'crane', bevel=.004)
    for k in range(9): a.beam((-.24 + k * .09, .22, .385), (-.195 + k * .09, .22, .435), .003, 'dark', segs=4)
    a.accent(.12, .22, .435, .5, .012, .052, .35)
    a.box((.2, .22, .375), (.07, .07, .03), 'dark', bevel=.003)
    a.beam((.2, .22, .36), (.2, .22, .2), .002, 'steel', segs=4)
    a.cyl((.06, .22, .19), 'x', .018, .014, .34, 'gun', segs=10, bevel=0)                 # barrel on the hook
    # test pad and howitzer (in-game size)
    pad(a, .12, .3, .66, .3, 'tarmac')
    a.cyl((-.32, .29, .012), 'z', .13, .13, .008, 'concrete2', segs=20, bevel=0, role='ground')
    a.obox(-.32, .28, .012, .075, .12, .18, 0, 'olive', bevel=.006)
    a.obox(-.32, .30, .075, .1, .07, .08, 0, 'olive', bevel=.004)
    a.cyl((-.32, .33, .085), (0, 1, .5), .016, .012, .27, 'gun', segs=8, bevel=0)
    for s in (-1, 1): a.beam((-.32 + s * .04, .2, .025), (-.32 + s * .1, .1, .008), .008, 'olive', segs=6)
    for k in range(3): a.box((.42, .4 - k * .045, .02), (.08, .035, .04), 'crate', bevel=.003)
    a.wall(.12, -.18, .69, .48); a.wall(-.39, -.2, .22, .38)
    a.mark(.12, .062, .25, .3, .03, .006)
    a.flag(-.44, .36, .42)
    emblem(a, .12, .0, .33 - .204 * .18, .15, -math.atan(.204))      # on the front slope of the hall roof
    return finish(a)

def airfield():
    """Two pale arched hangars with open doors, a glazed control tower with a beacon, the runway with thresholds and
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
    for x in (.31, -.08):                                                           # arched hangars, doors to the front
        def arch_of(r, z0=.02, h=.25, n=14):
            return [(x - r * math.cos(math.pi * k / n), z0 + h * (r / .175) * math.sin(math.pi * k / n)) for k in range(n + 1)]
        a.prism(arch_of(.175), 'y', -.455, -.125, 'roof_air', bevel=0)
        a.box((x, -.12, .1), (.26, .012, .18), 'interior', bevel=0, role='detail')   # the open door: dark bay
        for s in (-1, 1): a.box((x + s * .15, -.118, .09), (.05, .016, .17), 'sidingd', bevel=0)
        a.accent(x, -.112, .195, .28, .022, .012, .45)
        a.box((x, -.47, .1), (.3, .02, .2), 'siding', bevel=.003)
        # R44: a glazed crown strip and ridge vents on the arch, and the door track in front of the bay
        a.box((x, -.29, .267), (.035, .3, .008), 'glassb', bevel=0, role='detail')
        for y in (-.43, -.15): a.box((x + .07, y, .258), (.03, .03, .016), 'sidingd', bevel=.002)
        a.box((x, -.105, .0168), (.36, .008, .002), 'steel', bevel=0, role='ground')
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
    for k in range(2): a.cyl((-.2 + k * .07, -.47, .03), 'x', .025, .025, .06, 'white', segs=12, bevel=0)
    a.beam((.47, .02, 0), (.47, .02, .22), .005, 'steel', segs=6)
    for k in range(3): a.cyl((.47 + k * .04, .02, .2), 'x', .02 - k * .004, .016 - k * .004, .04, 'hazard' if k % 2 == 0 else 'white', segs=8, bevel=0)
    jet(a, .1, -.03, math.pi / 2 + .25, k=1.15)                                     # R44: the in-game fighter's size
    # an earth revetment round the parked jet (sandbag-topped berms, open to the runway) and a netted store by the tower
    for (x0, x1, y0, y1) in ((-.10, -.06, -.12, .06), (.26, .30, -.12, .06)):
        a.prism([(x0, y0), (x1, y0), (x1, y1), (x0, y1)], 'z', 0, .06, 'earth', bevel=.008, inset=(.55, .92))
        bag_line(a, (x0 + x1) / 2, y0 + .02, (x0 + x1) / 2, y1 - .02, rows=1, bag=.04, z0=.05)
    oil(a, .12, -.02, .08, .05, .4)
    camo_net(a, -.2, -.46, .1, .07, .07)
    drums(a, -.26, -.4, 3)
    a.wall(.31, -.29, .35, .33); a.wall(-.08, -.29, .35, .33); a.wall(-.42, -.29, .16, .19); a.wall(-.43, .44, .25, .12)
    a.mark(-.42, -.226, .3, .08, .03, .006)
    a.box((.31, -.29, .2375), (.2, .22, .075), 'sidingd', bevel=.004)
    emblem(a, .31, -.29, .275, .16)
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
    for bay in range(2): roller_door(a, -.32 + bay * .25, cy + d / 2, .18, .17)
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
        a.beam((.39 + sx * .09, .2 + sy * .1, 0), (.39 + sx * .09, .2 + sy * .1, .34), .008, 'steel', segs=6)
    a.prism([(.31, .11), (.47, .11), (.47, .29), (.31, .29)], 'z', .22, .34, 'rust', bevel=.004, inset=(1, 1))
    a.prism([(.37, .18), (.41, .18), (.41, .22), (.37, .22)], 'z', .16, .22, 'rust', bevel=0, inset=(3.5, 3.5))
    a.box((.39, .2, .35), (.18, .2, .014), 'roof_dep', bevel=.002)
    cargo_truck(a, .39, .2, 0., k=1.5)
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
    for bay in range(2): a.mark(-.32 + bay * .25, cy + d / 2 + .01, .21, .03, .02, .015)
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
    length = abs(a1 - a0) * r
    n = max(1, int(length / bag))
    for row in range(rows):
        for k in range(n + (row % 2 == 0)):
            t = (k + (.5 if row % 2 == 0 else 1.0)) / (n + 1)
            ang = a0 + (a1 - a0) * t
            a.obox(math.sin(ang) * r, cy + math.cos(ang) * r, z0 + row * .021, z0 + row * .021 + .022, bag * .96, .032,
                   ang + math.pi / 2, key if (k + row) % 3 else 'sandbag2', bevel=.005)

def bag_line(a, x0, y0, x1, y1, rows=3, bag=.05, z0=0.):
    length = math.hypot(x1 - x0, y1 - y0); ang = math.atan2(x1 - x0, y1 - y0)
    n = max(1, int(length / bag))
    for row in range(rows):
        for k in range(n):
            t = (k + .5 + (row % 2) * .5) / (n + .5)
            a.obox(x0 + (x1 - x0) * t, y0 + (y1 - y0) * t, z0 + row * .021, z0 + row * .021 + .022, .032, bag * .96, ang,
                   'sandbag' if (k + row) % 3 else 'sandbag2', bevel=.005)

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

def light_mast(a, x, y, h=.3):
    a.beam((x, y, 0), (x, y, h), .004, 'steel', segs=6)
    a.box((x, y, h + .004), (.05, .012, .01), 'dark', bevel=0)
    for k in (-1, 1): a.box((x + k * .016, y + .008, h - .004), (.02, .01, .014), 'lamp', bevel=0)

def yard_motorpool():
    a = Rec('Bld_yard_motorpool', 'yard_motorpool')
    a.box((0, 0, .006), (.42, .30, .004), 'concrete2', bevel=0, role='ground')
    # R43: the trucks and the scout car at the size the game draws the real units (they were 60 % of it)
    for (x, yaw) in ((-.13, .04), (-.01, -.03)): cargo_truck(a, x, -.01, yaw, k=1.5)
    jeep(a, .14, .03, .3, k=1.6)
    camo_net(a, -.07, -.02, .28, .26, .13)
    for (x, y, w, d, g) in ((-.13, .08, .05, .03, .3), (0, .09, .04, .03, 1.), (.14, .1, .04, .02, .2), (.06, -.11, .06, .03, .6)): oil(a, x, y, w, d, g)
    drums(a, .16, -.1, 4)
    a.box((.1, -.11, .015), (.03, .02, .03), 'olive2', bevel=.002)
    return finish(a)

def yard_supply():
    a = Rec('Bld_yard_supply', 'yard_supply')
    a.box((0, 0, .006), (.40, .28, .004), 'earth', bevel=0, role='ground')
    for (x, y, n, k, tarp) in ((-.14, -.06, 3, 'crate', True), (-.07, -.07, 2, 'olive2', False), (-.14, .02, 2, 'crate', False),
                               (.0, -.06, 3, 'crate', True), (.07, -.07, 1, 'drum', False)):
        pallet_stack(a, x, y, n, k, tarp)
    drums(a, -.015, .03, 4)
    bag_arc(a, .07, -math.pi * .75, math.pi * .75, rows=2, bag=.04, cy=.045)
    for k in range(4): a.cyl((.14 + (k % 2) * .03, -.08 + (k // 2) * .035, 0), 'z', .014, .014, .05, 'gun', segs=8, bevel=0)   # shell cases
    light_mast(a, .17, .1)
    return finish(a)

def yard_comms():
    a = Rec('Bld_yard_comms', 'yard_comms')
    a.box((0, 0, .006), (.36, .28, .004), 'earth', bevel=0, role='ground')
    lattice_mast(a, -.1, -.05, 0, .38, w=.045)
    for k in range(3): a.beam((.02 + k * .04, -.09, .03), (.02 + k * .04, -.09, .2 + k * .05), .002, 'steel', segs=4)
    a.box((.06, -.09, .015), (.12, .04, .03), 'olive2', bevel=.003)
    dish(a, .12, .06, .1, .05, (-.4, .4, 1))
    a.box((-.02, .05, .025), (.08, .05, .05), 'olive', bevel=.004)       # generator
    a.cyl((-.04, .05, .05), 'z', .005, .005, .03, 'dark', segs=6, bevel=0)
    a.prism([(-.17, .02), (-.17, .12), (-.10, .12), (-.10, .02)], 'z', 0, .045, 'camonet', bevel=.006, inset=(.4, 1.))   # tent
    bag_line(a, -.17, .14, .1, .14, rows=2, bag=.04)
    return finish(a)

# ================================================================== build
# ================================================================== R43 (feedback 2026-12-18): base development dressing
# The lots CityRenderer.BaseDevelopment grows outside a held base's foundation (decoration only: no collision, no team
# colour). They were code boxes (user, decorative-issues.jpg: "flat grey crate boxes on a slab with blue rails, bare black
# poles"); these are the same three themes modelled in the facilities' language at true scale. Frame: +Y faces the hub,
# origin at the lot centre on the ground, each about .44 x .32 (the utility lot's pole line runs on to +Y .40).
def utility_pole(a, x, y, h=.40, arm=.075, transformer=False):
    """A wooden distribution pole: a slightly tapered post, a crossarm with three pin insulators, a brace."""
    a.cyl((x, y, 0), 'z', .0065, .0048, h, 'timber', segs=8, bevel=0)
    a.box((x, y, h - .02), (arm, .008, .008), 'timber', bevel=0)
    for s in (-1, 1): a.beam((x + s * arm * .3, y, h - .024), (x, y, h - .06), .0018, 'steel', segs=4)
    for k in (-1, 0, 1): a.cyl((x + k * arm * .42, y, h - .016), 'z', .0035, .0025, .012, 'concrete3', segs=6, bevel=0)
    if transformer:
        a.cyl((x, y - .014, h - .12), 'z', .014, .014, .035, 'sidingd', segs=10, bevel=0)
        a.box((x, y - .006, h - .1), (.02, .006, .006), 'steel', bevel=0)

def sag_wire(a, p0, p1, sag=.018, n=4):
    """A conductor hanging between two insulators: a catenary-ish polyline of n thin beams."""
    pts = []
    for k in range(n + 1):
        t = k / n
        pts.append(tuple(p0[i] + (p1[i] - p0[i]) * t for i in range(3)))
        pts[-1] = (pts[-1][0], pts[-1][1], pts[-1][2] - sag * 4 * t * (1 - t))
    for k in range(n): a.beam(pts[k], pts[k + 1], .0011, 'dark', segs=3, role='detail')

def chain_fence(a, pts, h=.075, step=.05, gate=None):
    """Galvanised fence along a closed or open polyline: posts every `step`, three rails (top, mid, bottom wire);
    gate = (segment index, t0, t1) leaves an opening."""
    for i in range(len(pts) - 1):
        (x0, y0), (x1, y1) = pts[i], pts[i + 1]
        L = math.hypot(x1 - x0, y1 - y0); n = max(1, int(round(L / step)))
        spans = [(0., 1.)]
        if gate and gate[0] == i: spans = [(0., gate[1]), (gate[2], 1.)]
        for (t0, t1) in spans:
            for z in (.012, h * .55, h):
                a.beam((x0 + (x1 - x0) * t0, y0 + (y1 - y0) * t0, z), (x0 + (x1 - x0) * t1, y0 + (y1 - y0) * t1, z), .0011, 'steel', segs=3, role='detail')
            for k in range(n + 1):
                t = k / n
                if t < t0 - 1e-6 or t > t1 + 1e-6: continue
                a.cyl((x0 + (x1 - x0) * t, y0 + (y1 - y0) * t, 0), 'z', .0022, .0022, h + .006, 'steel', segs=5, bevel=0)

def pad_transformer(a, x, y):
    """A pad-mounted distribution transformer (about 2.5 x 2 x 2.2 m): tank, radiator fins both sides, three bushings,
    a conservator drum on top, on a concrete plinth."""
    a.box((x, y, .006), (.09, .075, .012), 'concrete2', bevel=.002)
    a.box((x, y, .048), (.06, .045, .075), 'sidingd', bevel=.004)
    for s in (-1, 1):
        for j in range(4): a.box((x + s * .036, y - .015 + j * .01, .044), (.012, .003, .06), 'dark', bevel=0)
    for j in (-1, 0, 1): a.cyl((x + j * .016, y + .008, .086), 'z', .0045, .003, .026, 'concrete3', segs=6, bevel=0)
    a.cyl((x - .03, y - .014, .096), 'x', .011, .011, .06, 'sidingd', segs=10, bevel=0)

def decor_utility():
    t = 'decor_utility'; a = Rec('Bld_' + t, t)
    a.box((0, -.01, .006), (.32, .26, .004), 'concrete2', bevel=0, role='ground')
    a.box((0, -.01, .0085), (.28, .22, .002), 'earth', bevel=0, role='ground')
    for x in (-.065, .065): pad_transformer(a, x, -.04)
    # the switch kiosk: block walls, a flat roof, louvres and a steel door
    a.box((-.095, .055, .05), (.07, .055, .1), 'concrete', bevel=.003)
    a.box((-.095, .055, .103), (.08, .065, .008), 'roof_tar', bevel=.002)
    a.box((-.095, .0835, .045), (.028, .004, .075), 'door', bevel=0)
    a.box((-.13 - .002, .055, .07), (.004, .03, .02), 'grille', bevel=0)
    # the outgoing feeder: a gantry pole inside the yard, then a pole line toward the hub
    utility_pole(a, .09, .07, .36)
    poles = [(.09, .07, .36), (.07, .23, .40, True), (.05, .40, .40)]
    for p in poles[1:]: utility_pole(a, p[0], p[1], p[2], transformer=len(p) > 3)
    for i in range(len(poles) - 1):
        (x0, y0, h0), (x1, y1, h1) = poles[i][:3], poles[i + 1][:3]
        for k in (-1, 0, 1):
            sag_wire(a, (x0 + k * .075 * .42, y0, h0 - .012), (x1 + k * .075 * .42, y1, h1 - .012))
    # the fence, a gate on the hub side, a warning plate, drums and a cable drum
    chain_fence(a, [(-.14, -.12), (.14, -.12), (.14, .10), (-.14, .10), (-.14, -.12)], gate=(2, .05, .3))
    a.box((.0, .102, .05), (.03, .003, .02), 'hazard', bevel=0)
    drums(a, .1, -.1, 2)
    a.cyl((.115, .03, .025), 'x', .025, .025, .02, 'timber', segs=12, bevel=0)
    return finish(a)

def decor_yard():
    t = 'decor_yard'; a = Rec('Bld_' + t, t)
    a.box((0, 0, .006), (.42, .30, .004), 'earth', bevel=0, role='ground')
    a.box((-.06, .02, .008), (.24, .18, .003), 'concrete2', bevel=0, role='ground')
    # a corrugated store shed (one storey), its roller door to the hub
    a.box((-.06, .02, .06), (.2, .14, .12), 'siding', bevel=.004)
    gable_x(a, -.16, .04, .02, .14, .12, .155, 'roofm', oh=.012)
    roller_door(a, -.08, .09, .08, .085)
    a.box((.0, .091, .05), (.022, .004, .07), 'door', bevel=0)
    # two horizontal fuel tanks on saddles, a fill stand
    for y in (-.06, .01):
        for x in (.1, .18): a.box((x, y, .012), (.012, .04, .024), 'concrete2', bevel=.001)
        a.cyl((.075, y, .045), 'x', .028, .028, .13, 'white', segs=14, bevel=.003)
    a.box((.18, .08, .03), (.03, .025, .06), 'hazard', bevel=.002)
    pallet_stack(a, -.15, -.1, 2, 'crate', True); pallet_stack(a, -.08, -.11, 1, 'olive2')
    drums(a, .02, -.12, 4)
    light_mast(a, .19, -.12, .28)
    oil(a, .12, .07, .06, .03, .3)
    return finish(a)

def decor_camp():
    t = 'decor_camp'; a = Rec('Bld_' + t, t)
    a.box((0, 0, .006), (.42, .30, .004), 'earth', bevel=0, role='ground')
    # two squad tents (about 5 x 3 m, ridge 2.3 m) with walls, guy lines and pegs
    for x in (-.14, -.03):
        y0, y1, w, h = -.08, .1, .1, .09
        a.prism([(x - w / 2, .0), (x + w / 2, .0), (x + w / 2, .04), (x, h), (x - w / 2, .04)], 'y', y0, y1, 'camonet', bevel=0)
        a.box((x, y1 + .002, .03), (.03, .004, .05), 'dark', bevel=0)
        for s in (-1, 1):
            for yy in (y0 + .02, (y0 + y1) / 2, y1 - .02):
                a.beam((x + s * w / 2, yy, .04), (x + s * (w / 2 + .03), yy, 0), .0008, 'timber', segs=3, role='detail')
    # a timber hut with a sheet roof, a water bowser, a fire pit, crates
    a.box((.12, -.07, .045), (.12, .09, .09), 'timber', bevel=.003)
    gable_x(a, .06, .18, -.07, .09, .09, .12, 'roofm', oh=.01)
    a.box((.12, -.024, .04), (.025, .004, .065), 'door', bevel=0)
    a.cyl((.14, .08, .03), 'x', .025, .025, .08, 'olive2', segs=12, bevel=.002)
    for s in (-1, 1): a.cyl((.14 + s * .03, .08, .012), 'y', .012, .012, .01, 'rubber', segs=8, bevel=0)
    a.cyl((.04, .1, .004), 'z', .02, .02, .006, 'coal', segs=10, bevel=0)
    crates(a, .1, .02, 2)
    return finish(a)

makers = [lambda: headquarters(1), lambda: headquarters(2), lambda: headquarters(3), barracks, vehicle_works, heavy_weapons,
          airfield, generator, processor, lab, missile_silo, yard_motorpool, yard_supply, yard_comms,
          decor_utility, decor_yard, decor_camp,
          d_barricade, d_guard_post, d_bunker, d_at, d_aa, d_mg, d_fort, lambda: d_fort(2), lambda: d_fort(3), d_sensor, d_artillery, d_repair]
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
            v, f = a.export(p0, ao_radius=.07, ao_rays=12, atlas=BASE_ATLAS)
        lo = '-'
        if f > LOD_TRIS:
            b = realize(r, stage, lod=True)
            _, lo = b.export(os.path.join(OUT, b.name + '.bytes'), ao_radius=.07, ao_rays=8, atlas=BASE_ATLAS)
            if lo > f * .85:   # the cheap build saved nothing (coarser damage can add rubble): no level 1
                os.remove(os.path.join(OUT, b.name + '.bytes')); lo = '-'
        else:
            p = os.path.join(OUT, name + '_lo.bytes')
            if os.path.exists(p): os.remove(p)
        c = realize(r, stage, lod=True)
        se_lod.simplify_static(c, LOD2_LONG, LOD2_THIN, int(f * LOD2_SHARE), .5)
        _, l2 = c.export(os.path.join(OUT, name + '_lod2.bytes'), ao_radius=.07, ao_rays=5, atlas=BASE_ATLAS)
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
