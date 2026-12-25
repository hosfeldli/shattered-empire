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
WHEEL_X = .2765
# vehicles lane (2026-12-22): real running gear, in step with UnitRenderer (RoadWheelR7 / R6, RoadWheelRear / Front): seven
# road wheels (R .055, 0.65 m) on the MBT chassis, six (R .064) on the IFV and the autonomous tank, evenly between the
# sprocket and the idler (hull model y -.31 .. .30, x 1.12 drawn), centres .022 + R up. The RoadWheel mesh is built at R7.
WHEEL_R = .055
def wheel_layout(n=7):
    """(drawn y of each axle, centre height, scale of the R7 RoadWheel mesh) for n road wheels a side."""
    r = WHEEL_R if n == 7 else .064
    return [(-.31 + .61 * a / (n - 1)) * 1.12 for a in range(n)], .022 + r, r / WHEEL_R
WHEEL_Z, WHEEL_Y, _ = wheel_layout(7)
TRUNNION = (0, .17, .42)
GUN_LENGTH = 1.10   # vehicles lane 2026-12-22: 6.5 m from the trunnion (was .80, then .95); GameBootstrap.WeaponMuzzle uses it
T_BASE, T_ROOF = .322, .452   # second pass: a little lower (was .468)

# turret plan (drawn): wide wedge front with angled cheeks, long bustle
TURRET = [(-.10, .30), (.10, .30), (.232, .228), (.250, .10), (.250, -.24), (.222, -.33), (-.222, -.33), (-.250, -.24), (-.250, .10), (-.232, .228)]
T_INSET = (.86, .92)   # second pass: the walls raked well in (was .935 .965; a box on the deck)


# vehicles lane (2026-12-22): the track path as UnitRenderer.TrackPoint runs it: the convex hull of the drive sprocket, the
# end road wheels and the idler (hull MODEL space: fore-aft, height; drawn fore-aft = x 1.12). Raised sprocket and idler,
# lower run flat under the wheels, upper run over the return rollers (in step with UnitRenderer.TrackCircles).
TRACK_CIRCLES = [(-.375, .150, .060), (-.31, .077, .055), (.30, .077, .055), (.372, .140, .056)]
SPROCKET, IDLER = TRACK_CIRCLES[0], TRACK_CIRCLES[3]


def track_path(n=40):
    """Counter-clockwise (fore-aft, height) points of the track's inner path, model space."""
    pts = sorted((c[0] + math.cos(k / n * math.tau) * c[2], c[1] + math.sin(k / n * math.tau) * c[2]) for c in TRACK_CIRCLES for k in range(n))
    cross = lambda o, a, b: (a[0] - o[0]) * (b[1] - o[1]) - (a[1] - o[1]) * (b[0] - o[0])
    hull = []
    for p in pts:
        while len(hull) >= 2 and cross(hull[-2], hull[-1], p) <= 0: hull.pop()
        hull.append(p)
    lower = len(hull) + 1
    for p in reversed(pts[:-1]):
        while len(hull) >= lower and cross(hull[-2], hull[-1], p) <= 0: hull.pop()
        hull.append(p)
    return sag(hull[:-1])


# second pass (2026-12-22): the upper run sags between its supports (sprocket top, the three return rollers' tops, idler
# top) instead of running ruler-straight; in step with UnitRenderer.BuildTrackPath (ROLLER_Y model fore-aft, top .203)
ROLLER_Y, ROLLER_TOP, TRACK_SAG = (-.20, -.02, .17), .203, .007


def sag(path, step=.035):
    """Subdivide the path to <= step and drop the upper run between its supports by a parabola of depth TRACK_SAG."""
    out = []
    for i in range(len(path)):
        p0, p1 = path[i], path[(i + 1) % len(path)]
        d = math.hypot(p1[0] - p0[0], p1[1] - p0[1]); k = max(1, int(math.ceil(d / step)))
        for j in range(k): out.append((p0[0] + (p1[0] - p0[0]) * j / k, p0[1] + (p1[1] - p0[1]) * j / k))
    sup = [(SPROCKET[0], SPROCKET[1] + SPROCKET[2])] + [(y, ROLLER_TOP) for y in ROLLER_Y] + [(IDLER[0], IDLER[1] + IDLER[2])]
    res = []
    for (x, y) in out:
        if y > .17 and sup[0][0] < x < sup[-1][0]:
            for a, b in zip(sup, sup[1:]):
                if a[0] <= x <= b[0]:
                    t = (x - a[0]) / (b[0] - a[0])
                    y = min(y, a[1] + (b[1] - a[1]) * t - TRACK_SAG * 4 * t * (1 - t)); break
        res.append((x, y))
    return res


def sprocket_idler(a, x, model=False, front_drive=False):
    """Drive sprocket (toothed rims either side of a hub) and idler (a plain dished wheel) on the track path, at x. Drawn
    space, or the tracked hulls' MODEL space (model=True: fore-aft / 1.12 and x / .64 as the renderer draws them; the wheels
    are then authored 6% small so they stretch to round). front_drive: the IFV's sprocket is at the front."""
    ky, kx = (1.0, 1 / .64) if model else (1.12, 1.0)
    kr = 1 / 1.06 if model else 1.0
    sp, idl = (IDLER, SPROCKET) if front_drive else (SPROCKET, IDLER)
    sy, sz, sr = sp[0] * ky, sp[1], sp[2] * kr
    for o in (-.016 * kx, .016 * kx):
        a.lathe([(0, -.006 * kx), (sr * .86, -.006 * kx), (sr * .86, .006 * kx), (0, .006 * kx)], 'x', 'dark', segs=18, center=(x + o, sy, sz))
        for t in range(11):
            ang = (t + (.5 if o > 0 else 0)) / 11 * math.tau
            a.box((x + o, sy + math.cos(ang) * sr * .9 * (1 / 1.12 if model else 1), sz + math.sin(ang) * sr * .9), (.012 * kx, .014, .014), 'dark', bevel=0)
    a.lathe([(0, -.026 * kx), (sr * .34, -.026 * kx), (sr * .4, -.016 * kx), (sr * .4, .016 * kx), (sr * .34, .026 * kx), (0, .026 * kx)], 'x', 'steel', segs=12, center=(x, sy, sz))
    iy, iz, ir = idl[0] * ky, idl[1], idl[2] * kr
    a.lathe([(0, -.022 * kx), (ir * .5, -.024 * kx), (ir * .92, -.02 * kx), (ir, -.012 * kx), (ir, .012 * kx), (ir * .92, .02 * kx), (ir * .5, .024 * kx), (0, .022 * kx)], 'x', 'steel', segs=18, center=(x, iy, iz))
    a.lathe([(0, -.028 * kx), (ir * .22, -.028 * kx), (ir * .26, -.022 * kx)], 'x', 'dark', segs=8, center=(x, iy, iz))


def return_rollers(a, x, inner, model=False):
    """Three return rollers under the upper run, on stub axles from the hull side (inner: the hull side's sign toward 0)."""
    ky, kx = (1.0, 1 / .64) if model else (1.12, 1.0)
    for yy in (-.20, -.02, .17):
        a.cyl((x - inner * .015 * kx, yy * ky, .182), 'x', .021, .021, .05 * kx, 'dark', segs=10, bevel=0)
        a.cyl((x - inner * .042 * kx, yy * ky, .182), 'x', .008, .008, .02 * kx, 'steel', segs=8, bevel=0)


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
            zb = .19 + (.005 if k % 2 else 0)   # second pass: shorter skirts (was .148): the road wheels show
            if k == 5:   # front panel: chamfered toward the idler
                a.prism([(y0, zb), (y0, .30), (y1, .262), (y1 - .03, zb + .015)], 'x', sx0, sx1, 'skirt', bevel=.006)
            else:
                a.prism([(y0, zb), (y0, .30), (y1, .30), (y1, zb)], 'x', sx0, sx1, 'skirt', bevel=.005)
            a.beam((s * (.334 + t), y0 + .004, zb + .002), (s * (.334 + t), y1 - .004, zb + .002), .0025, 'dark', segs=4)   # rubber strip on the edge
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
        # drive sprocket (rear) and idler (front) on the track path (vehicles lane 2026-12-22)
        sprocket_idler(a, s * WHEEL_X)
        return_rollers(a, s * WHEEL_X, s)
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
    a.cyl((0, 0, DECK - .006), 'z', .19, .19, .016, 'dark', segs=28, bevel=0)
    a.cyl((0, 0, DECK - .004), 'z', .205, .205, .0055, 'grille', segs=28, bevel=0)      # second pass: the ring's shadow gap
    # weld seams: the upper glacis to the deck, the deck to the sponsons, and the rear deck plate joint
    a.beam((-.226, .36, DECK + .001), (.226, .36, DECK + .001), .0025, 'dark', segs=4)
    for s in (-1, 1):
        a.beam((s * .226, .36, DECK + .001), (s * .226, -.60, DECK + .001), .0022, 'dark', segs=4)
        a.beam((s * .226, .36, DECK + .001), (s * .226, .646, .207 + .001), .0022, 'dark', segs=4)
    a.beam((-.226, -.22, DECK + .001), (.226, -.22, DECK + .001), .0022, 'dark', segs=4)
    return a


def turret():
    # vehicles lane, second pass (2026-12-22, user: "the tanks don't look correct"): a real MBT turret's proportions. The
    # old one covered the whole deck (a casemate on tracks): this one is ~63% of the hull's length and ~70% of its width,
    # centred on a visible ring with engine deck behind and glacis ahead, walls raked in (inset), a wedge front either side
    # of a centred mantlet and gun shield, a dark crease at the base (the overhang shadow), weld seams round the roof.
    a = Asset('Turret')
    a.cyl((0, 0, T_BASE - .012), 'z', .172, .176, .02, 'dark', segs=28, bevel=0)                 # ring collar
    a.prism(TURRET, 'z', T_BASE - .004, T_BASE + .012, 'grille', bevel=0, inset=(1.0, 1.0))      # overhang crease
    a.prism(TURRET, 'z', T_BASE + .01, T_ROOF, 'paint2', bevel=.01, inset=T_INSET)
    # roof weld seam round the plan edge, and two across the roof (plate joints)
    rp = [(x * T_INSET[0], y * T_INSET[1]) for (x, y) in TURRET]
    for i in range(len(rp)):
        p0, p1 = rp[i], rp[(i + 1) % len(rp)]
        a.beam((p0[0] * .97, p0[1] * .97, T_ROOF + .001), (p1[0] * .97, p1[1] * .97, T_ROOF + .001), .0022, 'dark', segs=4)
    for yy in (.06, -.20):
        a.beam((-.19, yy, T_ROOF + .001), (.19, yy, T_ROOF + .001), .0018, 'dark', segs=4)
    for s in (-1, 1):
        # spaced wedge add-on armour over the turret front either side of the mantlet: raked plates from the roof edge
        # forward and down, with a bolted edge strip
        x0, x1 = sorted((s * .085, s * .232))
        a.prism([(.235, T_BASE + .016), (.235, T_ROOF - .004), (.30, T_ROOF - .006), (.392, T_BASE + .046), (.384, T_BASE + .018)], 'x', x0, x1, 'edge', bevel=.006)
        a.beam((s * .087, .30, T_ROOF - .006), (s * .087, .392, T_BASE + .046), .0035, 'dark', segs=5)
        for j in range(3):
            t = (j + .5) / 3
            a.cyl((s * (.087 + .145 * t), .346 + .004, (T_ROOF - .006 + T_BASE + .046) * .5 + .003), (0, .55, .83), .004, .0035, .004, 'dark', segs=6, bevel=0)
        # side stowage boxes on the raked turret flanks, behind the cheeks
        a.box((s * .238, -.17, T_BASE + .062), (.026, .17, .058), 'edge', bevel=.006)
        a.box((s * .2525, -.17, T_BASE + .062), (.004, .14, .036), 'dark', bevel=0)
        # smoke grenade launchers, two rows of three, on the cheeks, angled forward and out
        for r in range(2):
            for k in range(3):
                c = (s * (.205 + k * .012), .17 - k * .018, T_ROOF - .024 + r * .017)
                a.cyl(c, (s * .45, .8, .3), .008, .008, .04, 'dark', segs=8, bevel=0)
        # lifting eyes
        a.box((s * .16, .19, T_ROOF + .005), (.01, .018, .01), 'dark', bevel=.002)
        a.box((s * .17, -.29, T_ROOF + .005), (.01, .018, .01), 'dark', bevel=.002)
    # mantlet: a centred armoured block round the gun, standing proud of the wedges, with the gun shield collar
    a.box((0, .345, .418), (.13, .09, .108), 'edge', bevel=.012)
    a.box((0, .392, .418), (.10, .012, .088), 'edge', bevel=.006)                    # gun shield plate
    a.cyl((0, .396, .42), 'y', .032, .029, .036, 'edge', segs=18, bevel=.003)       # gun sleeve
    a.box((.075, .40, .392), (.022, .02, .022), 'dark', bevel=.003)                    # coax port
    a.cyl((.075, .41, .392), 'y', .006, .006, .02, 'dark', segs=6, bevel=0)
    # gunner's primary sight on the front right of the roof: armoured box, doors, glass
    a.box((.135, .19, T_ROOF + .022), (.07, .08, .044), 'edge', bevel=.007)
    a.box((.135, .2305, T_ROOF + .024), (.05, .004, .024), 'optic', bevel=0)
    # commander's cupola (right) with periscope ring, hatch and a heavy MG with its ammo can
    cx, cy = .095, -.06
    a.cyl((cx, cy, T_ROOF), 'z', .066, .062, .026, 'edge', segs=18, bevel=.004)
    for k in range(6):
        ang = (k / 6 + .08) * math.tau
        a.box((cx + math.cos(ang) * .061, cy + math.sin(ang) * .061, T_ROOF + .017), (.015, .015, .01), 'optic', bevel=0)
    a.cyl((cx, cy, T_ROOF + .026), 'z', .052, .042, .012, 'paint2', segs=24, bevel=.003)
    # trailer pass 3 (user: the cupola "reads as flat grey"): armoured hoods over the periscopes, the hatch's hinge, handle
    # and locking wheel, and the heavy MG modelled (receiver, top cover, perforated jacket, barrel, flash hider, belt)
    for k in range(6):
        ang = (k / 6 + .08) * math.tau
        a.box((cx + math.cos(ang) * .064, cy + math.sin(ang) * .064, T_ROOF + .0245), (.019, .019, .004), 'edge', bevel=.001)
    a.cyl((cx - .036, cy, T_ROOF + .036), 'y', .0045, .0045, .03, 'dark', segs=8, bevel=0)               # hatch hinge
    a.beam((cx + .012, cy - .012, T_ROOF + .039), (cx + .026, cy - .004, T_ROOF + .039), .0022, 'steel', segs=5)   # handle
    a.cyl((cx, cy, T_ROOF + .038), 'z', .012, .012, .003, 'dark', segs=10, bevel=0)                     # locking wheel
    gx, gy, gz = cx - .01, cy + .078, T_ROOF + .046
    a.beam((gx, cy + .052, T_ROOF + .026), (gx, gy - .005, gz - .01), .0045, 'dark')                      # the mount arm
    a.box((gx, gy - .004, gz - .009), (.018, .02, .006), 'dark', bevel=.0015)                             # cradle
    a.box((gx, gy, gz), (.017, .052, .017), 'gun', bevel=.0018)                                            # receiver
    a.box((gx, gy + .002, gz + .0095), (.015, .036, .003), 'gun', bevel=.0008)                             # top cover
    for sx in (-1, 1): a.box((gx + sx * .009, gy, gz), (.0012, .046, .013), 'gun', bevel=.0004)          # side plates
    a.beam((gx - .005, gy - .028, gz), (gx - .006, gy - .04, gz - .004), .0022, 'gun', segs=5)           # spade grips
    a.beam((gx + .005, gy - .028, gz), (gx + .006, gy - .04, gz - .004), .0022, 'gun', segs=5)
    a.cyl((gx, gy + .026, gz + .001), 'y', .0068, .0068, .036, 'gun', segs=12, bevel=.0005)                # barrel jacket
    for k in range(4):
        for j in range(5):
            ang = j / 5 * math.tau + .3
            a.box((gx + math.cos(ang) * .0067, gy + .031 + k * .007, gz + .001 + math.sin(ang) * .0067), (.0022, .0036, .0022), 'grille', bevel=0)
    a.cyl((gx, gy + .062, gz + .001), 'y', .0036, .0034, .06, 'gun', segs=10, bevel=0)                    # barrel
    a.cyl((gx, gy + .122, gz + .001), 'y', .0052, .005, .014, 'gun', segs=10, bevel=.0004)                 # flash hider
    a.box((cx + .022, cy + .074, T_ROOF + .04), (.019, .026, .019), 'jerry', bevel=.003)
    for k in range(5): a.cyl((cx + .013 - k * .0028, cy + .074, gz + .002 + k * .0012), 'y', .0014, .0014, .011, 'brass', segs=5, bevel=0)
    # loader's hatch (left) and his machine gun on a pintle
    lx, ly = -.10, -.085
    a.cyl((lx, ly, T_ROOF), 'z', .056, .054, .012, 'edge', segs=18, bevel=.003)
    a.box((lx, ly + .07, T_ROOF + .03), (.016, .045, .018), 'dark', bevel=.003)
    a.cyl((lx, ly + .092, T_ROOF + .032), 'y', .0045, .0045, .08, 'dark', segs=6, bevel=0)
    a.beam((lx, ly + .06, T_ROOF), (lx, ly + .065, T_ROOF + .027), .0045, 'dark')
    # wind sensor mast and two antenna bases with one whip, at the rear corners
    a.beam((0, -.30, T_ROOF), (0, -.30, T_ROOF + .06), .0035, 'dark')
    a.box((0, -.30, T_ROOF + .062), (.026, .005, .005), 'dark', bevel=0)
    for s in (-1, 1):
        a.cyl((s * .17, -.31, T_ROOF), 'z', .011, .009, .02, 'dark', segs=8, bevel=0)
    a.beam((.17, -.31, T_ROOF + .02), (.175, -.34, T_ROOF + .27), .002, 'dark', segs=4)
    # bustle rack: a tube frame round the short rear overhang with a tarp roll, kit bags, an ammo box and a jerry can
    zr0, zr1 = T_BASE + .028, T_ROOF - .006
    pts = [(-.215, -.32), (-.215, -.415), (.215, -.415), (.215, -.32)]
    for z in (zr0, zr1):
        for i in range(3):
            a.beam((pts[i][0], pts[i][1], z), (pts[i + 1][0], pts[i + 1][1], z), .004, 'dark', segs=5)
    for (x, y) in pts + [(-.08, -.415), (.08, -.415)]:
        a.beam((x, y, zr0), (x, y, zr1), .004, 'dark', segs=5)
    a.box((0, -.37, zr0 - .002), (.42, .085, .005), 'dark', bevel=0)
    a.cyl((-.205, -.36, zr0 + .03), 'x', .028, .028, .23, 'tarp', segs=12, bevel=.004)
    a.ellipsoid((.08, -.365, zr0 + .034), (.06, .038, .034), 'canvas', segs=10, rings=6)
    a.ellipsoid((.165, -.37, zr0 + .03), (.048, .038, .03), 'tarp', segs=10, rings=6)
    a.box((-.02, -.385, zr0 + .05), (.06, .03, .03), 'jerry', bevel=.004)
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
    """155 mm tube (model space, trunnion at the origin, along +y, length 1.05 since 2026-12-22; WeaponMuzzle uses .30 x 1):
    recoil cylinders in the cradle, a long slim tapering tube, a fume extractor and a slotted multi-baffle brake."""
    a = Asset('HowitzerBarrel')
    # vehicles lane (2026-12-22): a 155 mm L52's girth (0.30 m tube, was 0.37 m with a 0.5 m bulb) and more of its length
    # (6.2 m from the trunnion, was 5.1 m), a slim fume extractor, a double-baffle brake
    L = 1.05
    rt, rm, re, rb = .0255, .0215, .031, .034
    prof = [(0, 0), (.062, 0), (.062, .10), (.045, .13), (.038, .16), (rt, .19), (rt, .44), (re * .9, .46), (re, .48), (re, .58),
            (re * .9, .60), (rt - .002, .62), (rm, L - .11), (rb * .7, L - .105), (rb, L - .095), (rb, L - .045), (rb * .8, L - .04),
            (rb * .8, L - .03), (rb, L - .025), (rb, L - .002), (rb * .8, L)]
    a.lathe(prof, 'y', 'paint', segs=18)
    a.lathe([(rm * .78, L - .001), (rm * .76, L - .05)], 'y', 'dark', segs=12)
    for s in (-1, 1):   # recoil / recuperator cylinders under and over the tube
        a.cyl((0, .02, s * .05), 'y', .013, .013, .20, 'dark', segs=10, bevel=.002)
    for k in range(2):  # brake ports
        y = L - .085 + k * .055
        for s in (-1, 1): a.box((s * rb, y, 0), (.005, .03, rb * 1.3), 'grille', bevel=0)
    for t in (.28, .36):
        a.lathe([(rt, t), (rt + .002, t + .003), (rt + .002, t + .011), (rt, t + .014)], 'y', 'dark', segs=16)
    return a


def barrel():
    # vehicles lane (2026-12-22, user: the tank "too cartoonish"): a real 120 mm smoothbore's proportions. The old tube was
    # 0.41 m across with a 0.64 m bulb (twice a real gun) and 4.7 m long; this one is 5.6 m from the trunnion, a 0.26 m
    # thermal-sleeved tube tapering to a 0.21 m muzzle, a slim 0.33 m bore evacuator a third of the way out, sleeve straps,
    # the muzzle reference sensor on top, and the gun shield / cradle stub at the trunnion (drawn units: 1 = 5.875 m).
    a = Asset('GunBarrel')
    L = GUN_LENGTH
    # second pass: slimmer (0.24 m at the breech end, 0.19 m at the muzzle) and longer, the evacuator a gentle swell
    r0, r1, rm, re = .0205, .0180, .0158, .0232          # tube at the breech end, mid, muzzle; evacuator
    prof = [(0, 0), (.036, 0), (.036, .045), (.031, .055), (.025, .07), (r0, .085),
            (r0, .36), (re * .95, .38), (re, .40), (re, .49), (re * .95, .51), (r1 + .0008, .53),
            (r1, .70), (rm + .0012, L - .05), (rm + .0026, L - .045), (rm + .0026, L - .004), (rm + .001, L)]
    a.lathe(prof, 'y', 'paint', segs=28)   # trailer pass 3: rounder (the gun camera looks along it from a hand's width away)
    a.lathe([(rm * .62, L - .001), (rm * .6, L - .05)], 'y', 'dark', segs=14)
    # trailer pass 3: a canvas mantlet cover gathered round the tube's root, and the sleeve's panel seams and latches
    a.lathe([(.034, .225), (.036, .232), (.031, .24), (.033, .248), (.027, .256), (.0285, .262), (r0 + .002, .272), (r0 + .0005, .278)], 'y', 'canvas', segs=24)
    for ang in (.62, math.pi - .62):
        for y0, y1, rr in ((.09, .36, r0), (.53, .70, r1)):
            a.box((math.cos(ang) * (rr + .0006), (y0 + y1) / 2, math.sin(ang) * (rr + .0006)), (.0018, y1 - y0, .0018), 'edge', bevel=0)
    for t in (.12, .31, .58, .76):
        rr = r0 if t < .5 else r1
        a.box((0, t, -(rr + .0012)), (.006, .008, .003), 'dark', bevel=.0006)                          # sleeve latches underneath
    # thermal sleeve straps (thin, flush)
    for t, rr in ((.18, r0), (.27, r0), (.60, r1 + .0006), (.80, r1 - .001), (.93, rm + .0011)):
        a.lathe([(rr, t), (rr + .0016, t + .002), (rr + .0016, t + .008), (rr, t + .010)], 'y', 'dark', segs=18)
    # muzzle reference sensor: a small box on a stalk at the muzzle top, and its mirror cable run along the top
    a.box((0, L - .028, rm + .009), (.010, .016, .008), 'dark', bevel=.0015)
    a.beam((0, .54, r1 + .0022), (0, L - .04, rm + .0022), .0011, 'dark', segs=4)
    return a


def road_wheel():
    """A paired road wheel (vehicles lane 2026-12-22): two dished steel discs with rubber tyres either side of the track's
    guide horns, a domed hub cap and bolt circle on the outer face."""
    a = Asset('RoadWheel')
    w, R, g = .024, WHEEL_R, .0035          # half width, radius, half gap between the pair
    for s in (-1, 1):
        o, i = s * w, s * g
        a.lathe([(0, o * .78), (R * .30, o * .86), (R * .72, o * .98), (R * .80, o), (R * .80, i), (0, i)], 'x', 'paint', segs=16)
        a.lathe([(R * .80, o * .99), (R * .95, o), (R, o * .80), (R, i * 1.3 if s > 0 else i * 1.3), (R * .80, i)], 'x', 'rubber', segs=16)
        a.lathe([(0, o * .78 + s * .006), (R * .2, o * .78 + s * .005), (R * .26, o * .84)], 'x', 'dark', segs=10)
        for k in range(6):
            ang = k / 6 * math.tau
            a.cyl((o * .9, math.cos(ang) * R * .42, math.sin(ang) * R * .42), (s, 0, 0), .0035, .003, .004, 'dark', segs=5, bevel=0)
    return a


def road_wheel_lod():
    """vehicles lane, second pass (2026-12-22): the merged LODs' road wheel, built cheap but round (~100 triangles): ten
    segments, one tyre band and two flat discs. Collapse-decimating the detailed 836-triangle wheel left diamonds. Baked
    into the atlas beside the vehicle (no AO from the hull), then laid on the axles for the LODs only; never exported alone."""
    a = Asset('RoadWheelLod')
    w, R = .024, WHEEL_R
    a.lathe([(R * .80, -w), (R, -w * .75), (R, w * .75), (R * .80, w)], 'x', 'rubber', segs=10)
    a.lathe([(0, -w * 1.02), (R * .80, -w * 1.0)], 'x', 'paint', segs=10)
    a.lathe([(R * .80, w * 1.0), (0, w * 1.02)], 'x', 'paint', segs=10)
    return a


def track_loop():
    """LOD-only track band following the renderer's link loop (both sides)."""
    a = Asset('TrackLoop')
    import bmesh
    path = [(zm * 1.12, h) for (zm, h) in track_path(12)]   # drawn (fore-aft, height), counter-clockwise
    m = len(path)
    for s in (-1, 1):
        ring_o, ring_i = [], []
        for k, (yy, h) in enumerate(path):
            p0, p1 = path[k - 1], path[(k + 1) % m]
            t = Vector((p1[0] - p0[0], p1[1] - p0[1])).normalized()
            n = Vector((t.y, -t.x))            # outward (right of the counter-clockwise direction)
            ring_o.append((yy + n.x * .009, h + n.y * .009))
            ring_i.append((yy - n.x * .009, h - n.y * .009))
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
    for fn in (hull, turret, barrel, road_wheel, road_wheel_lod, track_loop):
        asset = fn()
        if asset.name in rules: se_atlas.cull(asset, rules[asset.name])
        ob = se_atlas.to_object(asset, asset.name, coll)
        objs[asset.name] = ob
    objs['GunBarrel'].location = TRUNNION
    objs['RoadWheel'].location = (-WHEEL_X, WHEEL_Z[2], WHEEL_Y)
    objs['RoadWheelLod'].location = (-.95, 0, WHEEL_Y)   # apart for the bake (laid on the axle for the LODs)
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
    parts = [objs[k] for k in ('Tank', 'Turret', 'GunBarrel', 'RoadWheel', 'RoadWheelLod', 'TrackLoop')]
    se_atlas.pack(parts, margin=.004, weights={'TrackLoop': .25, 'RoadWheel': 1.6, 'RoadWheelLod': .35})
    # vehicles lane (2026-12-22): team colour as real units carry it, not as big white panels: a thin recognition stripe
    # along each turret flank, a small air-recognition square on the bustle roof, and a tactical plate on each front skirt
    markings = [
        ('box', (0, -.22, T_ROOF + .006), (.05, .035, .02), 0),            # turret roof: a small air-recognition panel
        ('box', (0, .06, .395), (.40, .04, .016), 0),                      # turret flanks: a small patch either side
        ('box', (.35, .47, .262), (.03, .05, .018), 0),                    # front skirts: tactical plates
        ('box', (-.35, .47, .262), (.03, .05, .018), 0),
    ]
    if bake:
        bake_set = [objs['Tank'], objs['Turret'], objs['GunBarrel'], objs['RoadWheel'], objs['RoadWheelLod'], objs['TrackLoop']]
        se_atlas.bake(bake_set, LAYER, atlas_dir, size=1024, markings=markings, camo_scale=se_atlas.CAMO_SCALE_GROUND)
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
        # the merged LODs' wheels: the cheap round RoadWheelLod on all fourteen axles (road_wheel_lod)
        lod_wheel = objs['RoadWheelLod']; lod_wheel.location = objs['RoadWheel'].location
        for w in wheels: w.data = lod_wheel.data
        bpy.context.view_layer.update()
        allp = [objs['Tank'], objs['Turret'], objs['GunBarrel'], lod_wheel, objs['TrackLoop']] + wheels
        l1 = se_atlas.lod(allp, 1, 'Tank_lod1', min_long=.035, target=1800)
        ex(l1, 'Tank_lod1', (.64, 1.12, 1))
        l2 = se_atlas.lod(allp, 1, 'Tank_lod2', min_long=.08, target=520, drop=lambda o: o.name.startswith('RoadWheel'))
        ex(l2, 'Tank_lod2', (.64, 1.12, 1))
        l1.hide_set(True); l2.hide_set(True)
        # split-turret merged LODs (motion's MergedVehicle: hull + running gear on the hull, turret + gun on its swivel)
        base = [objs['Tank'], lod_wheel, objs['TrackLoop']] + wheels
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
