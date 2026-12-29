# Shattered Empires — perimeter turret heads, fb/turrets (2026-12-26), built in Blender (same kit and bake as build_defenses.py).
#   headless:  "<blender.exe>" -b --factory-startup --python-exit-code 1 --python tools/blender/build_turrets.py -- <models dir>
# The user: "improve the turret designs, they don't really match the game's design. The anti-infantry upgrades should
# give it a flamethrower, these turrets should connect with the base and colors and themes naturally."
#
# Every head sits on the perimeter turret's emplacement (Bld_city_turret2, build_defense_bodies.py d_mg2) and is drawn
# per frame by the client (CityRenderer.Defenses AnimateTurrets), its head chosen by path and level
# (CityRenderer.UpgradeKit UpgradeMount):
#   Def_pt_mg          no path yet: a faceted steel cupola with a heavy machine gun in a mantlet
#   Def_pt_fl1..3      flamethrower (the 'ai' path): a flame projector with a coaxial MG, fuel tanks and hoses at the rear;
#                      larger armoured tanks and a heat-shielded nozzle at II, twin projectors in an armoured tank box at III
#   Def_pt_aa1..3      anti-air: twin, then quad autocannons in an enclosed gunhouse (the client spins the level III radar)
#   Def_pt_av1..3      anti-vehicle: a long gun behind a shield, a closed sloped turret at II, a missile launcher at III
# Frame: pivot at the origin, +Y forward (Unity +Z), Z up, map units. The muzzle points are those
# CityRenderer.Defenses.TryMuzzle uses (forward, up): MG and flamer .20, .045; AA .19, .30; AV .35 (I) / .39 (II, III), .07.
# Palette: the base's weathered blue-grey steel and cast concrete (build_buildings.py), not the field works' olive drab;
# oxide-red fuel tanks with hazard bands. The client tints a head only faintly with the team colour.
# Writes Def_pt_*.bytes and their _lod1 / _lod2 (se_lod.export_lods).
import bpy, sys, os, math, importlib
HERE = os.path.dirname(os.path.abspath(__file__)) if '__file__' in globals() else r"D:/Projects/shattered_empires/tools/blender"
sys.path.insert(0, HERE)
import se_meshkit; importlib.reload(se_meshkit)
from se_meshkit import Asset, PAL, CONCRETE, SHEET, FABRIC, PLAIN, GLASS, ARMOR
import se_buildkit; importlib.reload(se_buildkit)

if 'SE_OUT' in globals(): OUT = SE_OUT
elif '--' in sys.argv: OUT = sys.argv[sys.argv.index('--') + 1]
else: OUT = os.path.join(os.getcwd(), 'out')
os.makedirs(OUT, exist_ok=True)

PAL.update({
    'tsteel': ((.47, .49, .48), ARMOR),      # the base's weathered blue-grey plate (siding, gantries)
    'tsteel2': ((.36, .38, .38), ARMOR),     # darker plate: mantlets, cheeks, frames
    'tconc': ((.60, .59, .55), CONCRETE),    # headquarters cast concrete
    'gun': ((.17, .18, .18), ARMOR), 'steel': ((.50, .53, .52), ARMOR),
    'fuel': ((.50, .25, .18), SHEET),        # oxide-red pressure tanks
    'hazard': ((.64, .54, .30), PLAIN), 'brass': ((.62, .52, .30), ARMOR), 'cable': ((.20, .20, .19), ARMOR),
    'slit': ((.08, .08, .08), PLAIN), 'olive2': ((.40, .44, .32), PLAIN), 'stripe': ((.84, .83, .78), PLAIN), 'lamp': ((.98, .90, .68), GLASS),
    # fb/defpass3: the SAM head's missiles (se_sam) and the team panels of the _team meshes (white x the team colour)
    'missile': ((.90, .90, .87), ARMOR), 'mnose': ((.22, .23, .24), ARMOR), 'mband': ((.70, .18, .12), PLAIN),
    'team': ((.92, .92, .90), PLAIN), 'window': ((.30, .42, .48), GLASS), 'lgrey': ((.58, .60, .56), ARMOR),
})
import se_sam; importlib.reload(se_sam)
built = []


def save(a, ao=.05):
    v, f = a.export(os.path.join(OUT, a.name + '.bytes'), ao_radius=ao, ao_rays=14, atlas=se_buildkit.BASE_ATLAS)
    print('[se] %-18s %5d verts %5d tris' % (a.name, v, f))
    built.append(a)
    return a


def save_team(t):
    """fb/defpass3: a head's team-painted panels, a mesh of their own (<head>_team) that the client draws in the team colour
    beside the head (CityRenderer.Defenses AnimateTurrets): the owner reads from above without tinting the whole gun."""
    if len(t.bm.faces): save(t, ao=.02)


def team_roof(t, w=.082, front=.082, rear=-.072, z1=.074):
    """fb/defpass3: the team panel across the gunhouse roof plate (cupola), toward its rear."""
    obox(t, 0, rear + (front - rear) * .3, z1 + .0042, z1 + .0057, w * .9, (front - rear) * .2, 0, 'team', bevel=0)


def unit(v):
    l = math.sqrt(sum(c * c for c in v)); return tuple(c / l for c in v)


def obox(a, cx, cy, z0, z1, w, d, ang, key, bevel=.003):
    s, c = math.sin(ang), math.cos(ang)
    pts = [(cx + u * c + v * s, cy - u * s + v * c) for (u, v) in ((-w / 2, -d / 2), (w / 2, -d / 2), (w / 2, d / 2), (-w / 2, d / 2))]
    return a.prism(pts, 'z', z0, z1, key, bevel=bevel)


def gun_tube(a, base, d, length, r0, r1, brake=None, key='gun', segs=10):
    d = unit(d)
    a.cyl(base, d, r0, r1, length, key, segs=segs, bevel=0)
    tip = tuple(base[i] + d[i] * length for i in range(3))
    if brake == 'double':
        for k in (0, 1):
            p = tuple(tip[i] - d[i] * (.012 + k * .016) for i in range(3))
            a.cyl(p, d, r1 * 1.45, r1 * 1.45, .008, 'gun', segs=10, bevel=0)
    elif brake == 'slot':
        a.cyl(tuple(tip[i] - d[i] * .024 for i in range(3)), d, r1 * 1.55, r1 * 1.55, .024, 'gun', segs=8, bevel=0)
    return tip


def race(a, r=.088):
    """The turntable on the emplacement's steel race ring."""
    a.cyl((0, 0, 0), 'z', r, r * .97, .012, 'gun', segs=18, bevel=0)
    a.cyl((0, 0, .012), 'z', r * .9, r * .88, .006, 'tsteel2', segs=18, bevel=0)


def cupola(a, w=.082, front=.082, rear=-.072, z0=.016, z1=.074, key='tsteel'):
    """A faceted, sloped steel gunhouse (chamfered front, flat rear), its top inset so every face leans in."""
    plan = [(-w, rear), (w, rear), (w * 1.06, .015), (w * .62, front), (-w * .62, front), (-w * 1.06, .015)]
    a.prism(plan, 'z', z0, z1, key, bevel=.004, inset=(.8, .78))
    a.box((0, (rear + front) * .5 - .004, z1 + .002), (w * 1.1, (front - rear) * .55, .004), 'tsteel2', bevel=.001)   # roof plate
    # weld seams and lifting eyes: the little steel detail the base's gantries have
    for s in (-1, 1):
        a.cyl((s * w * .7, rear + .015, z1 + .004), 'x', .004, .004, .008, 'gun', segs=6, bevel=0)


def hatch(a, x, y, z, r=.02):
    a.cyl((x, y, z), 'z', r, r * .92, .008, 'tsteel2', segs=12, bevel=0)
    a.box((x, y + r * .6, z + .009), (r * 1.1, .004, .004), 'gun', bevel=0)


def periscope(a, x, y, z):
    a.box((x, y, z + .006), (.016, .012, .012), 'tsteel2', bevel=.001)
    a.box((x, y + .0065, z + .008), (.012, .001, .005), 'slit', bevel=0)


def mg_gun(a, x, y, z, length=.135, jacket=True):
    """A belt-fed heavy MG: receiver, ribbed cooling jacket, slim barrel, flash hider."""
    a.box((x, y + .012, z), (.018, .045, .02), 'gun', bevel=.002)
    if jacket:
        a.cyl((x, y + .034, z), 'y', .0105, .0105, .065, 'gun', segs=8, bevel=0)
        for k in range(4): a.cyl((x, y + .042 + k * .015, z), 'y', .0125, .0125, .004, 'steel', segs=8, bevel=0)
    a.cyl((x, y + .034, z), 'y', .0055, .0048, length - .03, 'gun', segs=6, bevel=0)
    a.cyl((x, y + length - .006, z), 'y', .0075, .0075, .012, 'gun', segs=6, bevel=0)


def team_band(a, z, w=.082, rear=-.072):
    """A light painted band round the rear of the gunhouse: the client's faint team tint shows best on it."""
    a.box((0, rear - .001, z), (w * 1.7, .003, .01), 'stripe', bevel=0)


# ------------------------------------------------------------------ the machine-gun head (no path chosen yet)
def pt_mg():
    a = Asset('Def_pt_mg'); t = Asset(a.name + '_team')
    race(a)
    cupola(a)
    hatch(a, -.022, -.028, .076); periscope(a, .03, .02, .074)
    a.box((0, .072, .045), (.052, .026, .034), 'tsteel2', bevel=.004)                    # mantlet
    a.cyl((0, .085, .045), 'y', .014, .014, .012, 'tsteel2', segs=10, bevel=0)           # ball
    mg_gun(a, 0, .065, .045, .14)
    a.box((.07, .01, .036), (.024, .036, .026), 'olive2', bevel=.002)                    # ammunition box on the cheek
    team_band(a, .05)
    team_roof(t)
    save(a); save_team(t)


# ------------------------------------------------------------------ flamethrower (the anti-infantry path)
def tank(a, x, y, z0, r, h, bands=2):
    """An upright pressure tank: a cylinder with domed ends, hazard bands and a valve."""
    a.cyl((x, y, z0 + r * .5), 'z', r, r, h - r, 'fuel', segs=12, bevel=0)
    a.lathe([(0, 0), (r * .7, r * .08), (r, r * .5)], 'z', 'fuel', segs=12, center=(x, y, z0))
    a.lathe([(r, 0), (r * .7, r * .42), (0, r * .5)], 'z', 'fuel', segs=12, center=(x, y, z0 + h - r * .5))
    for k in range(bands):
        a.cyl((x, y, z0 + h * (.3 + .38 * k)), 'z', r * 1.04, r * 1.04, .005, 'hazard', segs=12, bevel=0)
    a.cyl((x, y, z0 + h), 'z', .004, .004, .01, 'brass', segs=6, bevel=0)                # valve
    return (x, y, z0 + h + .01)


def hose(a, p0, p1, sag=.018, r=.0038, n=5):
    """A flexible fuel hose from p0 to p1, sagging between them."""
    prev = p0
    for k in range(1, n + 1):
        t = k / n
        p = tuple(p0[i] + (p1[i] - p0[i]) * t for i in range(3))
        p = (p[0], p[1], p[2] - math.sin(t * math.pi) * sag)
        a.beam(prev, p, r, 'cable', segs=5)
        prev = p


def projector(a, x, z, level):
    """The flame projector: a heavy tube from the mantlet, cooling fins, the nozzle, an igniter and its pilot light.
    Its tip is at y .20 (the muzzle point)."""
    y0 = .07
    a.cyl((x, y0, z), 'y', .017, .014, .105, 'tsteel2', segs=12, bevel=0)                # projector tube
    if level >= 2:                                                                       # heat-shield fins
        for k in range(4): a.cyl((x, y0 + .03 + k * .018, z), 'y', .02, .02, .004, 'steel', segs=10, bevel=0)
    a.cyl((x, y0 + .105, z), 'y', .012, .015, .018, 'gun', segs=10, bevel=0)             # nozzle cone
    a.cyl((x, y0 + .123, z), 'y', .0155, .0155, .007, 'brass', segs=10, bevel=0)         # nozzle lip (tip ~ .20)
    a.box((x, y0 + .112, z - .019), (.008, .02, .008), 'brass', bevel=0)                  # igniter under the nozzle
    a.box((x, y0 + .124, z - .019), (.006, .004, .006), 'lamp', bevel=0)                  # its pilot flame
    a.cyl((x, y0 - .01, z + .02), 'y', .006, .006, .07, 'gun', segs=6, bevel=0)           # fuel feed line along the top


def pt_flame(level):
    a = Asset('Def_pt_fl%d' % level); tm = Asset(a.name + '_team')
    race(a)
    w = .082 if level == 1 else .09
    cupola(a, w=w, front=.08, rear=-.05)
    hatch(a, -.026, -.02, .076); periscope(a, .032, .025, .074)
    a.box((0, .07, .045), (.05 if level < 3 else .078, .026, .036), 'tsteel2', bevel=.004)   # mantlet
    xs = (0,) if level < 3 else (-.024, .024)
    for x in xs: projector(a, x, .045, level)
    # the coaxial machine gun beside the projector (the turret keeps its MG against what the flame cannot reach)
    cx = .036 if level < 3 else .056
    a.cyl((cx, .07, .056), 'y', .0045, .0042, .09, 'gun', segs=6, bevel=0)
    a.cyl((cx, .155, .056), 'y', .0065, .0065, .01, 'gun', segs=6, bevel=0)
    # fuel tanks on a frame behind the gunhouse, hoses forward to the projector(s)
    if level == 1:
        tops = [tank(a, s * .03, -.085, .014, .02, .07) for s in (-1, 1)]
        a.box((0, -.085, .03), (.09, .012, .006), 'tsteel2', bevel=0)                     # strap
        a.box((0, -.085, .066), (.09, .012, .006), 'tsteel2', bevel=0)
        a.cyl((0, -.105, .03), 'z', .009, .009, .045, 'steel', segs=8, bevel=0)            # propellant bottle
    elif level == 2:
        tops = [tank(a, s * .034, -.088, .014, .024, .082) for s in (-1, 1)]
        for s in (-1, 1): obox(a, s * .066, -.088, .014, .09, .008, .07, 0, 'tsteel')    # armoured side plates
        a.box((0, -.122, .052), (.13, .008, .07), 'tsteel', bevel=.002)                    # rear plate
        a.cyl((0, -.088, .03), 'z', .01, .01, .05, 'steel', segs=8, bevel=0)
    else:
        tops = [tank(a, x, -.09, .014, .022, .084, bands=1) for x in (-.05, 0, .05)]
        # an armoured box round the tanks, open at the top, hazard chevrons on its rear face
        for s in (-1, 1): obox(a, s * .08, -.09, .012, .094, .008, .07, 0, 'tsteel')
        a.box((0, -.126, .053), (.168, .008, .082), 'tsteel', bevel=.002)
        for k in range(5): obox(a, -.06 + k * .03, -.1305, .03, .07, .012, .002, .6, 'hazard', bevel=0)
        # a searchlight on the right cheek for the night attacks the flame meets
        a.cyl((.098, .02, .07), (0, 1, -.12), .016, .019, .024, 'tsteel2', segs=10, bevel=0)
        a.cyl((.098, .044, .067), (0, 1, -.12), .017, .017, .003, 'lamp', segs=10, bevel=0)
    for i, t in enumerate(tops):
        x = xs[min(i, len(xs) - 1)] if len(xs) > 1 else 0
        hose(a, t, (x, .06, .07), sag=.012)
    team_band(a, .05, w=w, rear=-.05)
    team_roof(tm, w, .08, -.05)
    save(a); save_team(tm)


# ------------------------------------------------------------------ anti-air
def aa_pack(a, x, d, rows, cols, base_y, base_z, length, key='tsteel'):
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

def pt_aa(level):
    # fb/defpass3 (user: "the AA should look more like a SAM site"): a turreted SAM launcher in the base's steel: an armoured
    # drum on the race, the trainable launcher with its missiles in plain sight (two, four, six), an optical tracker from II;
    # the client spins the level III search radar behind it (CityRenderer.UpgradeKit MountRadar). Team panels in _team.
    a = Asset('Def_pt_aa%d' % level); t = Asset(a.name + '_team')
    race(a, .092)
    a.prism([(math.sin(k * math.tau / 8 + math.pi / 8) * .084, math.cos(k * math.tau / 8 + math.pi / 8) * .084) for k in range(8)], 'z', .016, .046, 'tsteel', bevel=.004, inset=(.92, .92))
    a.box((0, -.07, .04), (.07, .03, .04), 'tsteel2', bevel=.003)                          # the electronics bustle
    se_sam.launcher(a, 1 if level == 1 else 2 if level == 2 else 3, key='tsteel', key2='tsteel2', team=t, base=False)
    a.box((0, -.0855, .045), (.05, .002, .02), 'window', bevel=0)                          # the operator's sight window
    if level >= 2:
        a.box((.075, .0, .145), (.026, .03, .024), 'tsteel2', bevel=.002)                  # optical tracker
        a.cyl((.075, .016, .147), 'y', .008, .008, .004, 'window', segs=8, bevel=0)
        a.beam((.075, 0, .128), (.075, 0, .134), .004, 'gun', segs=4)
    if level >= 3:                                                                       # the radar post (the client spins its dish)
        a.box((0, -.08, .07), (.03, .02, .012), 'tsteel2', bevel=.001)
    obox(t, 0, -.07, .0601, .0615, .06, .022, 0, 'team', bevel=0)                         # the bustle's roof
    team_band(a, .035, w=.085, rear=-.085)
    save(a); save_team(t)


# ------------------------------------------------------------------ anti-vehicle
def pt_av(level):
    a = Asset('Def_pt_av%d' % level); t = Asset(a.name + '_team')
    race(a, .092)
    L = .25 if level == 1 else .29
    if level == 1:
        # an open mount behind a split, angled shield: cradle, recoil cylinder, breech, the long tube with a double brake
        a.cyl((0, 0, .018), 'z', .07, .062, .02, 'tsteel2', segs=14, bevel=.002)
        a.box((0, .0, .056), (.05, .12, .03), 'tsteel2', bevel=.004)
        for s in (-1, 1): a.prism([(-.03, .03), (.04, .03), (.035, .075), (-.02, .075)], 'x', s * .03 - .007, s * .03 + .007, 'tsteel2', bevel=.002)
        a.box((0, -.07, .062), (.034, .04, .028), 'gun', bevel=.003)
        a.cyl((0, .03, .045), 'y', .009, .009, .08, 'steel', segs=8, bevel=0)
        gun_tube(a, (0, .08, .066), (0, 1, .02), L, .0125, .009, 'double')
        for s in (-1, 1):
            obox(a, s * .062, .1, .012, .125, .088, .012, s * -.3, 'tsteel', bevel=.003)
            obox(a, s * .062, .095, .125, .136, .084, .03, s * -.3, 'tsteel', bevel=.002)
        obox(a, .045, .1, .085, .1, .02, .016, 0, 'slit', bevel=0)
        for (x, y) in ((-.07, -.06), (.07, -.07)): a.box((x, y, .045), (.03, .022, .02), 'olive2', bevel=.002)
    else:
        # a closed, sloped turret: a faceted gunhouse with a bustle, the gun in a mantlet, a commander's cupola
        a.prism([(-.09, -.1), (.09, -.1), (.1, .04), (.058, .11), (-.058, .11), (-.1, .04)], 'z', .02, .1, 'tsteel', bevel=.005, inset=(.86, .82))
        a.box((0, -.11, .062), (.15, .04, .05), 'tsteel', bevel=.004)
        a.box((0, .105, .066), (.052, .03, .046), 'tsteel2', bevel=.004)
        gun_tube(a, (0, .11, .07), (0, 1, .015), L - .02, .013, .0095, 'double')
        a.cyl((.026, .115, .062), 'y', .004, .004, .04, 'gun', segs=6, bevel=0)            # coax
        hatch(a, -.03, -.03, .1, .022); periscope(a, .045, .03, .1)
        for s in (-1, 1): a.box((s * .096, -.03, .07), (.012, .06, .03), 'tsteel2', bevel=.002)   # stowage bins
        if level >= 3:
            # a wire-guided missile launcher on the left of the turret: a two-round box on a bracket, its sight
            a.box((-.118, .0, .076), (.05, .03, .012), 'tsteel2', bevel=0)
            a.box((-.15, .02, .1), (.05, .17, .05), 'olive2', bevel=.004)
            for s in (-1, 1): a.cyl((-.15 + s * .012, .105, .1), 'y', .011, .011, .004, 'gun', segs=8, bevel=0)
            a.box((-.15, -.07, .11), (.03, .02, .03), 'gun', bevel=.002)
            a.box((-.15, -.059, .116), (.018, .001, .012), 'slit', bevel=0)
    team_band(a, .05, w=.09, rear=-.13 if level >= 2 else -.09)
    if level == 1:
        for s in (-1, 1): obox(t, s * .062 - math.sin(s * -.3) * .01, .095 - math.cos(s * -.3) * .01, .1362, .1377, .07, .007, s * -.3, 'team', bevel=0)
    else:
        obox(t, 0, -.055, .1003, .1018, .12, .014, 0, 'team', bevel=0)
    save(a); save_team(t)


def build_all():
    pt_mg()
    for lv in (1, 2, 3): pt_flame(lv); pt_aa(lv); pt_av(lv)


build_all()
import se_lod
se_lod.export_lods(build_all)
print('[se] wrote %d turret heads to %s' % (len(built), OUT))
