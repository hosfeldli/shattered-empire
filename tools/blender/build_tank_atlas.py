# Main battle tank, stylised-realism remodel through the texture atlas (2026-12-12, art lead).
#   live:      node tools/blender/live.mjs code "import sys; sys.argv=['x','--','<Models>','<Atlas>']; exec(open(r'<this>').read())"
#   headless:  powershell -File tools/blender/run-headless.ps1 tools/blender/build_tank_atlas.py <Models dir> <UnitAtlas dir>
#
# Everything is modelled in DRAWN space (what UnitRenderer shows before the vehicle scale): x right, y forward, z up,
# 1 unit ~ 5.9 m at true scale. The renderer's contract (UnitRenderer.AddVehicle) fixes:
#   hull     drawn (.64, 1.12, 1) x its model, origin on the ground at the turret's axis  -> export scale (.64, 1.12, 1)
#   turret   drawn (.8, 1, 1), pivot at the hull origin                                     -> export scale (.8, 1, 1)
#   gun      uniform, origin at the trunnion (0, .17, .42) drawn, along +y, length .80 (the muzzle flash assumes it)
#   wheels   RoadWheel uniform, five per side at x +-.2765, height .106, y -.426 .. .403 (R .084 touches the track)
#   track    the renderer's links: loop at x +-.2765, .0915 wide, bottom .021, top .239 (+-.009), ends y +-.414 r .109
# Team colour is the atlas mask (se_atlas): markings on the turret roof and sides, the glacis and the front skirts.
import sys, os, math, importlib
sys.path.insert(0, os.path.dirname(os.path.abspath(__file__)) if '__file__' in globals() else r'D:/Projects/shattered_empires/tools/blender')
import bpy
from mathutils import Vector, Matrix
import se_meshkit, se_atlas
importlib.reload(se_meshkit); importlib.reload(se_atlas)
from se_meshkit import Asset

LAYER = 'Tank'
DECK = .305
WHEEL_X, WHEEL_Y = .2765, .106
WHEEL_Z = [(-.38 + (.36 + .38) * a / 4) * 1.12 for a in range(5)]   # drawn y of the five axles
TRUNNION = (0, .17, .42)
T_BASE, T_ROOF = .322, .468

# turret plan (drawn): wide wedge front with angled cheeks, long bustle
TURRET = [(-.12, .365), (.12, .365), (.282, .272), (.300, .10), (.296, -.30), (.272, -.43), (-.272, -.43), (-.296, -.30), (-.300, .10), (-.282, .272)]
T_INSET = (.935, .965)


def hull():
    a = Asset('Tank')
    # lower hull between the tracks: rear plate, flat belly, short lower glacis, sharp nose, long shallow upper glacis
    a.prism([(-.585, .072), (-.618, .17), (-.622, .296), (-.604, DECK), (.36, DECK), (.646, .207), (.656, .188), (.60, .118), (.50, .072)],
            'x', -.226, .226, 'paint', bevel=.012)
    for s in (-1, 1):
        x0, x1 = sorted((s * .224, s * .333))
        # sponson / fender slab over the track, following the glacis at the front
        a.prism([(-.624, .257), (-.624, .296), (-.606, DECK), (.36, DECK), (.625, .2145), (.61, .203), (.52, .257)], 'x', x0, x1, 'paint', bevel=.008)
        # side skirts in six bolted panels (the front two heavier), lower edge staggered a little
        ys = [-.585, -.40, -.215, -.03, .155, .36, .60]
        for k in range(6):
            heavy = k >= 4
            t = .022 if heavy else .012
            sx0, sx1 = sorted((s * .334, s * (.334 + t)))
            y0, y1 = ys[k] + .003, ys[k + 1] - .003
            zb = .148 + (.006 if k % 2 else 0)
            if k == 5:   # front panel: chamfered toward the idler
                a.prism([(y0, zb), (y0, .30), (y1, .262), (y1 - .03, zb + .015)], 'x', sx0, sx1, 'edge' if heavy else 'paint', bevel=.006)
            else:
                a.prism([(y0, zb), (y0, .30), (y1, .30), (y1, zb)], 'x', sx0, sx1, 'edge' if heavy else 'paint', bevel=.005)
            if heavy:   # bolt heads along the top and bottom of the heavy panels
                for j in range(3):
                    yy = y0 + (y1 - y0) * (j + .5) / 3
                    for zz in (.287, zb + .014):
                        a.cyl((s * (.334 + t), yy, zz), (s, 0, 0), .0045, .004, .004, 'dark', segs=6, bevel=0)
        # headlight cluster with a wire guard, on the fender front
        a.box((s * .275, .545, DECK - .028), (.05, .035, .028), 'dark', bevel=.004)
        a.box((s * .262, .5635, DECK - .026), (.018, .004, .014), 'lamp', bevel=0)
        a.box((s * .288, .5635, DECK - .026), (.018, .004, .014), 'lamp', bevel=0)
        for xx in (s * .245, s * .305):
            a.beam((xx, .53, DECK - .045), (xx, .575, DECK - .012), .0028, 'dark', segs=5)
        # tail lights and rear fender stowage: two jerry cans in a rack, and a stowage box
        a.box((s * .29, -.627, .285), (.03, .006, .016), 'tail', bevel=0)
        for j in range(2):
            a.box((s * .29, -.56 + j * .036, DECK + .028), (.042, .03, .056), 'jerry', bevel=.004)
            a.box((s * .29, -.56 + j * .036, DECK + .058), (.026, .008, .006), 'dark', bevel=0)
        a.box((s * .285, -.38, DECK + .022), (.075, .2, .044), 'edge', bevel=.006)
        # tow cable along the deck edge, with eyes at each end
        a.beam((s * .262, .32, DECK + .006), (s * .262, -.20, DECK + .006), .0055, 'cable', segs=6)
        a.beam((s * .252, .32, DECK + .006), (s * .252, -.20, DECK + .006), .0055, 'cable', segs=6)
        a.cyl((s * .257, .335, DECK + .006), 'z', .014, .014, .006, 'cable', segs=8, bevel=0)
        # tow shackles on the nose and the rear plate
        a.box((s * .15, .652, .165), (.04, .03, .03), 'steel', bevel=.004)
        a.box((s * .16, -.625, .14), (.04, .03, .035), 'steel', bevel=.004)
        # spare track links on the glacis edges
        for j in range(3):
            yy, zz = .42 + j * .055, DECK - (j * .055 + .06) * (DECK - .207) / (.646 - .36)
            a.box((s * .185, yy, zz + .012), (.055, .048, .01), 'dark', bevel=.003)
        # drive sprocket (rear) and idler (front) inside the track loop
        a.lathe([(0, -.03), (.088, -.03), (.098, -.018), (.098, .018), (.088, .03), (0, .03)], 'x', 'dark', segs=16, center=(s * WHEEL_X, -.414, .13))
        for t in range(10):
            ang = t / 10 * math.tau
            a.box((s * WHEEL_X, -.414 + math.cos(ang) * .1, .13 + math.sin(ang) * .1), (.034, .018, .018), 'dark', bevel=0)
        a.lathe([(0, -.03), (.084, -.03), (.09, -.02), (.09, .02), (.084, .03), (0, .03)], 'x', 'steel', segs=16, center=(s * WHEEL_X, .414, .13))
        # two return rollers each side, under the top run
        for yy in (-.15, .17):
            a.cyl((s * (WHEEL_X - .03), yy, .218), 'x', .019, .019, .06, 'dark', segs=10, bevel=0)
    # driver's hatch and periscopes in front of the turret
    a.cyl((0, .43, DECK - .004), 'z', .056, .052, .016, 'edge', segs=16, bevel=.003)
    for k in (-1, 0, 1):
        a.box((k * .045, .48 + abs(k) * -.006, DECK + .006), (.03, .012, .014), 'optic', bevel=.002)
    # engine deck: two large louvred grilles in raised frames, a central access panel with handles
    for x in (-.135, .135):
        a.box((x, -.40, DECK + .006), (.19, .34, .012), 'edge', bevel=.004)
        for k in range(9):
            a.box((x, -.55 + k * .037, DECK + .014), (.165, .022, .006), 'grille', bevel=0)
    a.box((0, -.20, DECK + .004), (.07, .16, .008), 'edge', bevel=.003)
    for yy in (-.15, -.25):
        a.beam((-.015, yy, DECK + .009), (.015, yy, DECK + .009), .003, 'steel', segs=5)
    # exhaust grille across the rear plate and a tow pintle
    a.box((0, -.624, .225), (.26, .012, .07), 'grille', bevel=.003)
    a.box((0, -.630, .225), (.27, .006, .08), 'dark', bevel=.002)
    a.box((0, -.632, .12), (.05, .03, .04), 'steel', bevel=.004)
    # turret ring
    a.cyl((0, 0, DECK - .006), 'z', .205, .205, .016, 'dark', segs=28, bevel=0)
    return a


def turret():
    a = Asset('Turret')
    a.cyl((0, 0, T_BASE - .012), 'z', .196, .2, .02, 'dark', segs=28, bevel=0)
    a.prism(TURRET, 'z', T_BASE, T_ROOF, 'paint', bevel=.012, inset=T_INSET)
    for s in (-1, 1):
        # composite cheek modules bolted to the front corners
        a.prism([(s * .125, .368), (s * .282, .276), (s * .292, .19), (s * .2, .29)], 'z', T_BASE + .012, T_ROOF - .01, 'edge', bevel=.008, inset=(.98, .98))
        # side stowage boxes on the turret flanks
        a.box((s * .312, -.24, T_BASE + .07), (.032, .2, .07), 'edge', bevel=.006)
        a.box((s * .330, -.24, T_BASE + .07), (.004, .17, .045), 'dark', bevel=0)
        # smoke grenade launchers, two rows of three, angled forward and out
        for r in range(2):
            for k in range(3):
                c = (s * (.268 + k * .014), .20 - k * .02, T_ROOF - .025 + r * .02)
                a.cyl(c, (s * .45, .8, .3), .0095, .0095, .045, 'dark', segs=8, bevel=0)
        # lifting eyes
        a.box((s * .2, .22, T_ROOF + .006), (.012, .02, .012), 'dark', bevel=.002)
        a.box((s * .22, -.36, T_ROOF + .006), (.012, .02, .012), 'dark', bevel=.002)
    # raised roof plates (panel lines in the bake)
    a.box((0, .17, T_ROOF + .002), (.30, .18, .004), 'edge', bevel=.002)
    a.box((0, -.30, T_ROOF + .002), (.38, .16, .004), 'edge', bevel=.002)
    # mantlet: a slim armoured block around the gun, and its sleeve
    a.box((0, .365, .418), (.15, .05, .105), 'edge', bevel=.012)
    a.cyl((0, .385, .42), 'y', .05, .046, .045, 'dark', segs=18, bevel=.003)
    a.box((.085, .392, .40), (.03, .03, .03), 'dark', bevel=.004)                        # coax port
    a.cyl((.085, .40, .40), 'y', .007, .007, .03, 'dark', segs=6, bevel=0)
    # gunner's primary sight on the front right of the roof: armoured box, doors, glass
    a.box((.17, .22, T_ROOF + .026), (.085, .095, .05), 'edge', bevel=.008)
    a.box((.17, .2685, T_ROOF + .028), (.06, .004, .028), 'optic', bevel=0)
    # commander's cupola (right) with periscope ring, hatch and a heavy MG with its ammo can
    cx, cy = .125, -.075
    a.cyl((cx, cy, T_ROOF), 'z', .078, .074, .03, 'edge', segs=18, bevel=.004)
    for k in range(6):
        ang = (k / 6 + .08) * math.tau
        a.box((cx + math.cos(ang) * .072, cy + math.sin(ang) * .072, T_ROOF + .02), (.018, .018, .012), 'optic', bevel=0)
    a.cyl((cx, cy, T_ROOF + .03), 'z', .062, .05, .014, 'paint', segs=18, bevel=.003)
    a.box((cx - .01, cy + .09, T_ROOF + .052), (.026, .07, .026), 'dark', bevel=.004)
    a.cyl((cx - .01, cy + .12, T_ROOF + .055), 'y', .0065, .006, .13, 'dark', segs=8, bevel=0)
    a.box((cx + .025, cy + .085, T_ROOF + .045), (.022, .03, .022), 'jerry', bevel=.003)
    a.beam((cx - .01, cy + .06, T_ROOF + .03), (cx - .01, cy + .08, T_ROOF + .05), .005, 'dark')
    # loader's hatch (left) and his machine gun on a pintle
    lx, ly = -.12, -.10
    a.cyl((lx, ly, T_ROOF), 'z', .066, .064, .014, 'edge', segs=18, bevel=.003)
    a.box((lx, ly + .08, T_ROOF + .035), (.018, .05, .02), 'dark', bevel=.003)
    a.cyl((lx, ly + .105, T_ROOF + .037), 'y', .005, .005, .09, 'dark', segs=6, bevel=0)
    a.beam((lx, ly + .07, T_ROOF), (lx, ly + .075, T_ROOF + .03), .005, 'dark')
    # wind sensor mast and two antenna bases with one whip, at the rear corners
    a.beam((0, -.38, T_ROOF), (0, -.38, T_ROOF + .07), .004, 'dark')
    a.box((0, -.38, T_ROOF + .072), (.03, .006, .006), 'dark', bevel=0)
    for s in (-1, 1):
        a.cyl((s * .22, -.40, T_ROOF), 'z', .013, .011, .022, 'dark', segs=8, bevel=0)
    a.beam((.22, -.40, T_ROOF + .022), (.226, -.43, T_ROOF + .29), .0022, 'dark', segs=4)
    # bustle rack: a tube frame around the rear with a tarp roll, kit bags, an ammo box and a jerry can
    zr0, zr1 = T_BASE + .03, T_ROOF - .005
    yb = -.43 * T_INSET[1]
    pts = [(-.285, -.38), (-.285, -.53), (.285, -.53), (.285, -.38)]
    for z in (zr0, zr1):
        for i in range(3):
            a.beam((pts[i][0], pts[i][1], z), (pts[i + 1][0], pts[i + 1][1], z), .0045, 'dark', segs=5)
    for (x, y) in pts + [(-.1, -.53), (.1, -.53)]:
        a.beam((x, y, zr0), (x, y, zr1), .0045, 'dark', segs=5)
    a.box((0, -.48, zr0 - .002), (.56, .10, .006), 'dark', bevel=0)
    a.cyl((-.27, -.465, zr0 + .036), 'x', .034, .034, .30, 'tarp', segs=12, bevel=.004)
    a.ellipsoid((.10, -.47, zr0 + .04), (.07, .045, .04), 'canvas', segs=10, rings=6)
    a.ellipsoid((.20, -.475, zr0 + .035), (.06, .045, .035), 'tarp', segs=10, rings=6)
    a.box((.0, -.50, zr0 + .06), (.07, .035, .035), 'jerry', bevel=.004)
    a.box((-.20, -.505, zr0 + .085), (.08, .03, .03), 'canvas', bevel=.006)
    return a


def spg_hull():
    """Self-propelled howitzer hull: the new MBT hull (drawn space) under its own name."""
    a = hull(); a.name = 'Howitzer'
    return a


def spg_turret():
    """Self-propelled howitzer cabin (drawn space; renderer: HowitzerTurret .8 wide about the hull origin, the tube's
    trunnion at (0, .17, .455)): a big, tall armoured box with an overhanging bustle, roof plates, a cupola with a machine
    gun, flank stowage boxes, a rear ammunition door, vision blocks and smoke dischargers."""
    a = Asset('HowitzerTurret')
    zb, zt = .322, .565
    a.cyl((0, 0, zb - .012), 'z', .2, .204, .02, 'dark', segs=28, bevel=0)
    plan = [(-.20, .30), (.20, .30), (.285, .20), (.29, -.40), (.27, -.56), (-.27, -.56), (-.29, -.40), (-.285, .20)]
    a.prism(plan, 'z', zb, zt, 'paint', bevel=.012, inset=(.96, .97))
    for s in (-1, 1):
        a.box((s * .305, -.16, zb + .10), (.035, .30, .10), 'edge', bevel=.008)            # flank stowage boxes
        a.box((s * .325, -.16, zb + .10), (.004, .26, .06), 'dark', bevel=0)
        for r in range(2):
            for k in range(3):
                a.cyl((s * (.26 + k * .014), .24 - k * .02, zt - .03 + r * .02), (s * .45, .8, .3), .0095, .0095, .045, 'dark', segs=8, bevel=0)
        a.box((s * .22, -.52, zt + .006), (.012, .02, .012), 'dark', bevel=.002)          # lifting eyes
        a.box((s * .14, .22, zt + .025), (.06, .06, .04), 'edge', bevel=.006)             # vision blocks
        a.box((s * .14, .253, zt + .025), (.045, .004, .022), 'optic', bevel=0)
    # roof armour plates, a crew hatch and the commander's cupola with a machine gun
    a.box((0, .05, zt + .004), (.44, .28, .008), 'edge', bevel=.003)
    a.box((0, -.33, zt + .004), (.46, .22, .008), 'edge', bevel=.003)
    a.cyl((-.12, -.18, zt + .004), 'z', .065, .062, .016, 'edge', segs=18, bevel=.003)
    cx, cy = .13, -.12
    a.cyl((cx, cy, zt), 'z', .075, .07, .032, 'edge', segs=18, bevel=.004)
    for k in range(6):
        ang = (k / 6 + .08) * math.tau
        a.box((cx + math.cos(ang) * .07, cy + math.sin(ang) * .07, zt + .022), (.018, .018, .012), 'optic', bevel=0)
    a.box((cx, cy + .09, zt + .055), (.026, .07, .026), 'dark', bevel=.004)
    a.cyl((cx, cy + .12, zt + .058), 'y', .0065, .006, .13, 'dark', segs=8, bevel=0)
    a.beam((cx, cy + .06, zt + .032), (cx, cy + .08, zt + .052), .005, 'dark')
    # air-conditioning box and antennas on the rear roof
    a.box((-.15, -.44, zt + .03), (.12, .10, .05), 'edge', bevel=.008)
    a.box((-.15, -.44, zt + .056), (.10, .08, .004), 'grille', bevel=0)
    for s in (-1, 1): a.cyl((s * .22, -.48, zt), 'z', .013, .011, .022, 'dark', segs=8, bevel=0)
    a.beam((.22, -.48, zt + .022), (.226, -.51, zt + .30), .0022, 'dark', segs=4)
    # rear ammunition door and a rack with a tarp roll
    a.box((0, -.565, zb + .12), (.20, .012, .14), 'edge', bevel=.004)
    a.box((0, -.572, zb + .12), (.16, .004, .10), 'dark', bevel=0)
    a.cyl((-.25, -.585, zb + .035), 'x', .03, .03, .50, 'tarp', segs=12, bevel=.004)
    for x in (-.25, .25): a.beam((x, -.56, zb + .02), (x, -.60, zb + .02), .004, 'dark')
    # mantlet and gun cradle around the trunnion (0, .17, .455)
    a.box((0, .315, .455), (.20, .07, .14), 'edge', bevel=.014)
    a.cyl((0, .35, .455), 'y', .06, .055, .06, 'dark', segs=18, bevel=.003)
    a.box((0, .30, .39), (.10, .05, .03), 'dark', bevel=.004)                              # recoil buffer housing
    return a


def spg_barrel():
    """155 mm tube (model space, trunnion at the origin, along +y, length .86 as before: the muzzle effects use it):
    recoil cylinders in the cradle, a long slim tapering tube, a fume extractor and a slotted multi-baffle brake."""
    a = Asset('HowitzerBarrel')
    L, r = .86, .024
    prof = [(0, 0), (r * 2.6, 0), (r * 2.6, .10), (r * 1.9, .13), (r * 1.7, .16), (r * 1.55, .40), (r * 2.0, .43), (r * 2.05, .52),
            (r * 1.9, .55), (r * 1.4, .58), (r * 1.3, L - .10), (r * 2.0, L - .095), (r * 2.0, L - .002), (r * 1.6, L)]
    a.lathe(prof, 'y', 'paint', segs=16)
    a.lathe([(r * .8, L - .001), (r * .78, L - .05)], 'y', 'dark', segs=12)
    for s in (-1, 1):   # recoil / recuperator cylinders under and over the tube
        a.cyl((0, .02, s * r * 2.4), 'y', .014, .014, .20, 'dark', segs=10, bevel=.002)
    for k in range(4):  # brake slots
        y = L - .085 + k * .02
        for s in (-1, 1): a.box((s * r * 2.0, y, 0), (.006, .008, r * 2.2), 'grille', bevel=0)
    for t in (.24, .34):
        a.lathe([(r * 1.55, t), (r * 1.7, t + .004), (r * 1.7, t + .014), (r * 1.55, t + .018)], 'y', 'dark', segs=16)
    return a


def barrel():
    a = Asset('GunBarrel')
    L, r = .80, .027
    prof = [(0, 0), (r * 2.3, 0), (r * 2.3, .05), (r * 1.7, .075), (r * 1.55, .09), (r * 1.5, .30), (r * 1.95, .33), (r * 2.0, .40),
            (r * 1.9, .44), (r * 1.42, .47), (r * 1.3, L - .03), (r * 1.38, L - .025), (r * 1.38, L - .004), (r * 1.22, L)]
    a.lathe(prof, 'y', 'paint', segs=16)
    a.lathe([(r * .82, L - .001), (r * .8, L - .04)], 'y', 'dark', segs=12)
    for t in (.18, .52, .64):
        rr = r * (1.5 if t < .3 else 1.36)
        a.lathe([(rr, t), (rr + .004, t + .003), (rr + .004, t + .013), (rr, t + .016)], 'y', 'dark', segs=16)
    a.box((0, L - .03, r * 1.38 + .008), (.016, .02, .012), 'dark', bevel=.002)
    a.box((0, .44, r * 1.95 + .004), (.012, .26, .004), 'dark', bevel=0)
    return a


def road_wheel():
    a = Asset('RoadWheel')
    w, R = .026, .084
    a.lathe([(0, -w * .7), (R * .26, -w * .8), (R * .74, -w * .95), (R * .80, -w * .9), (R * .80, w * .9), (R * .74, w * .95), (R * .26, w * .8), (0, w * .7)], 'x', 'paint', segs=14)
    a.lathe([(R * .80, -w * .92), (R * .94, -w), (R, -w * .72), (R, w * .72), (R * .94, w), (R * .80, w * .92)], 'x', 'rubber', segs=14)
    for s in (-1, 1):
        a.lathe([(0, s * (w * .7 + .008)), (R * .22, s * (w * .7 + .006)), (R * .26, s * w * .8)], 'x', 'dark', segs=8)
        for k in range(4):
            ang = k / 4 * math.tau
            a.cyl((s * w * .82, math.cos(ang) * R * .5, math.sin(ang) * R * .5), (s, 0, 0), .006, .005, .005, 'dark', segs=5, bevel=0)
    return a


def track_loop():
    """LOD-only track band following the renderer's link loop (both sides)."""
    a = Asset('TrackLoop')
    import bmesh
    pts = []
    straight, R, cz = .74, .109, .130
    for i in range(9):   # bottom run, front arc, top run, rear arc (model y,z -> drawn y = z * 1.12, z = height)
        pass
    path = []
    n = 12
    for k in range(n + 1):
        t = -math.pi / 2 + math.pi * k / n
        path.append((.37 + math.cos(t) * R, cz + math.sin(t) * R))
    for k in range(n + 1):
        t = math.pi / 2 + math.pi * k / n
        path.append((-.37 + math.cos(t) * R, cz + math.sin(t) * R))
    for s in (-1, 1):
        for th, (outer) in ((.009, True),):
            pass
        ring_o, ring_i = [], []
        for (zm, h) in path:
            c = Vector((0, zm, h - cz))
            d = c.normalized() if c.length > 0 else Vector((0, 0, 1))
            yy = zm * 1.12
            ring_o.append((yy + d.y * .009, h + d.z * .009))
            ring_i.append((yy - d.y * .009, h - d.z * .009))
        x0, x1 = sorted((s * (WHEEL_X - .0458), s * (WHEEL_X + .0458)))
        before = set(a.bm.faces)
        m = len(ring_o)
        vs = []
        for x in (x0, x1):
            vs.append([a.bm.verts.new((x, y, z)) for (y, z) in ring_o])
            vs.append([a.bm.verts.new((x, y, z)) for (y, z) in ring_i])
        o0, i0, o1, i1 = vs
        for k in range(m):
            j = (k + 1) % m
            a.bm.faces.new((o0[k], o0[j], o1[j], o1[k]))
            a.bm.faces.new((i0[j], i0[k], i1[k], i1[j]))
            a.bm.faces.new((o0[j], o0[k], i0[k], i0[j]))
            a.bm.faces.new((o1[k], o1[j], i1[j], i1[k]))
        faces = [f for f in a.bm.faces if f not in before]
        bmesh.ops.recalc_face_normals(a.bm, faces=faces)
        a._tag(faces, 'dark')
    return a


def build(coll):
    objs = {}
    rules = {
        # belly, and the bottoms of parts resting on the deck
        'Tank': lambda c, n: n.z < -.9 and (c.z < .08 or c.z > DECK - .016),
        # the turret's floor (over the ring and the deck) and bottoms resting on the roof
        'Turret': lambda c, n: n.z < -.9 and (c.z < T_BASE + .01 or c.z > T_ROOF - .006),
    }
    for fn in (hull, turret, barrel, road_wheel, track_loop):
        asset = fn()
        if asset.name in rules: se_atlas.cull(asset, rules[asset.name])
        ob = se_atlas.to_object(asset, asset.name, coll)
        objs[asset.name] = ob
    objs['GunBarrel'].location = TRUNNION
    objs['RoadWheel'].location = (-WHEEL_X, WHEEL_Z[2], WHEEL_Y)
    wheels = []
    for s in (-1, 1):
        for z in WHEEL_Z:
            if s == -1 and z == WHEEL_Z[2]: continue
            w = bpy.data.objects.new('RoadWheel_dup', objs['RoadWheel'].data)
            coll.objects.link(w)
            w.location = (s * WHEEL_X, z, WHEEL_Y)
            wheels.append(w)
    return objs, wheels


def run(models_dir, atlas_dir, bake=True, export=True):
    scene = bpy.data.scenes.get('TankAtlas') or bpy.data.scenes.new('TankAtlas')
    if bpy.context.window: bpy.context.window.scene = scene
    for ob in list(scene.collection.all_objects): bpy.data.objects.remove(ob, do_unlink=True)
    coll = scene.collection
    objs, wheels = build(coll)
    # ground plane: AO under the hull (not baked)
    bpy.ops.mesh.primitive_plane_add(size=6, location=(0, 0, 0)); ground = bpy.context.active_object; ground.name = 'Ground'
    parts = [objs[k] for k in ('Tank', 'Turret', 'GunBarrel', 'RoadWheel', 'TrackLoop')]
    se_atlas.pack(parts, margin=.004, weights={'TrackLoop': .25, 'RoadWheel': 1.6})
    markings = [
        ('box', (0, -.31, T_ROOF + .006), (.115, .062, .02), 0),           # turret roof: bold rear panel
        ('box', (0, -.06, .40), (.40, .15, .022), 0),                       # turret flanks: band
        ('box', (.165, .505, .262), (.055, .05, .05), 0),                   # glacis: a plate each side
        ('box', (-.165, .505, .262), (.055, .05, .05), 0),
        ('box', (.35, .45, .225), (.03, .085, .05), 0),                     # front skirts
        ('box', (-.35, .45, .225), (.03, .085, .05), 0),
        ('box', (0, -.627, .27), (.18, .02, .012), 0),                      # rear plate stripe
    ]
    if bake:
        bake_set = [objs['Tank'], objs['Turret'], objs['GunBarrel'], objs['RoadWheel'], objs['TrackLoop']]
        se_atlas.bake(bake_set, LAYER, atlas_dir, size=1024, markings=markings)
    ground.hide_set(True); ground.hide_render = True
    out = []
    if export:
        def ex(ob, name, scale, origin=(0, 0, 0)):
            v, t = se_atlas.export(ob, os.path.join(models_dir, name + '.bytes'), LAYER, scale, origin)
            out.append((name, v, t)); print('[se] %-14s %6d verts %6d tris' % (name, v, t))
        ex(objs['Tank'], 'Tank', (.64, 1.12, 1))
        ex(objs['Turret'], 'Turret', (.8, 1, 1))
        ex(objs['GunBarrel'], 'GunBarrel', (1, 1, 1), TRUNNION)
        ex(objs['RoadWheel'], 'RoadWheel', (1, 1, 1), tuple(objs['RoadWheel'].location))
        allp = [objs['Tank'], objs['Turret'], objs['GunBarrel'], objs['RoadWheel'], objs['TrackLoop']] + wheels
        l1 = se_atlas.lod(allp, 1, 'Tank_lod1', min_long=.035, target=1800)
        ex(l1, 'Tank_lod1', (.64, 1.12, 1))
        l2 = se_atlas.lod(allp, 1, 'Tank_lod2', min_long=.08, target=520, drop=lambda o: o.name.startswith('RoadWheel'))
        ex(l2, 'Tank_lod2', (.64, 1.12, 1))
        l1.hide_set(True); l2.hide_set(True)
        # split-turret merged LODs (motion's MergedVehicle: hull + running gear on the hull, turret + gun on its swivel)
        base = [objs['Tank'], objs['RoadWheel'], objs['TrackLoop']] + wheels
        top = [objs['Turret'], objs['GunBarrel']]
        for L, (tb, tt, ml) in ((1, (1100, 700, .035)), (2, (340, 180, .08))):
            b = se_atlas.lod(base, 1, 'TankBase_lod%d' % L, min_long=ml, target=tb, drop=(lambda o: o.name.startswith('RoadWheel')) if L == 2 else None)
            ex(b, 'TankBase_lod%d' % L, (.64, 1.12, 1)); b.hide_set(True)
            t = se_atlas.lod(top, 1, 'TankTop_lod%d' % L, min_long=ml, target=tt)
            ex(t, 'TankTop_lod%d' % L, (1, 1, 1)); t.hide_set(True)
    return objs, wheels, out


if __name__ == '__main__':
    args = sys.argv[sys.argv.index('--') + 1:] if '--' in sys.argv else []
    root = r'D:/Projects/shattered_empires/unity/Assets/ShatteredEmpires/Runtime/Resources'
    models = args[0] if len(args) > 0 else os.path.join(root, 'Models')
    atlas = args[1] if len(args) > 1 else os.path.join(root, 'Textures', 'UnitAtlas')
    os.makedirs(atlas, exist_ok=True)
    flags = args[2] if len(args) > 2 else ''
    run(models, atlas, bake='nobake' not in flags, export='noexport' not in flags)
