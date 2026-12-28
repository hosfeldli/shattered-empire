# Builds the close-range military models in Blender and writes them for Unity.
#   "<blender.exe>" -b --factory-startup --python-exit-code 1 --python tools/blender/build_military.py -- <out-dir>
# Units and pivots match Runtime/Rendering/MilitaryMeshes.cs (the code-built fallbacks): hulls stand on
# the origin facing +Y (Unity +Z); turrets turn about the vertical axis through the origin; barrels
# start at their trunnion and run along +Y; wheels are centred and roll about X; the main rotor sits on
# its hub at the origin. Every model is a real solid with chamfered edges and baked ambient occlusion.
import sys, os, math, bmesh
sys.path.insert(0, os.path.dirname(os.path.abspath(__file__)))
from se_meshkit import Asset
from mathutils import Vector, Matrix

out = sys.argv[sys.argv.index('--') + 1] if '--' in sys.argv else os.path.join(os.getcwd(), 'out')
os.makedirs(out, exist_ok=True)
built = []

# Optional name filter (2026-12-12): extra arguments after the models dir build only those models
# (their builders still run; the rest are not written). e.g. -- <models dir> Bomber Bomber_lod1 Bomber_lod2
ONLY = set(sys.argv[sys.argv.index('--') + 2:]) if '--' in sys.argv else set()

# 2026-12-12: models moved to the texture-atlas pipeline (SEM2, se_atlas.py) are written by their own scripts
# (build_tank_atlas.py, build_atlas_vehicles.py); this script must not overwrite them with the vertex-colour versions.
def _atlas_owned():
    p = os.path.join(os.path.dirname(os.path.abspath(__file__)), 'ATLAS_MODELS.txt')
    return {l.strip() for l in open(p).read().splitlines() if l.strip() and not l.startswith('#')} if os.path.exists(p) else set()
ATLAS_OWNED = _atlas_owned()

def save(a, **kw):
    if ONLY and a.name not in ONLY: return
    if a.name in ATLAS_OWNED:
        print('[se] %-18s skipped (atlas model, see ATLAS_MODELS.txt)' % a.name); return
    v, t = a.export(os.path.join(out, a.name + '.bytes'), **kw)
    built.append((a.name, v, t))
    print('[se] %-18s %6d verts %6d tris' % (a.name, v, t))

# ======================================================================= main battle tank hull
def tank_hull(name, autonomous=False, artillery=False):
    a = Asset(name)
    deck = .335 if not autonomous else .305
    # Lower hull side profile (y, z): rear plate, engine deck, flat roof, upper and lower glacis, belly.
    a.prism([(-.555, .10), (-.575, .30), (-.53, deck), (.18, deck), (.525, .225), (.55, .17), (.49, .085), (-.49, .085)],
            'x', -.30, .30, 'paint', bevel=.008)
    # Sponsons / fenders over the running gear, with a raked front fender.
    for s in (-1, 1):
        x0, x1 = (.30, .47) if s > 0 else (-.47, -.30)
        a.prism([(-.55, .255), (-.55, deck - .012), (.44, deck - .012), (.54, .275), (.52, .255)], 'x', x0, x1, 'paint', bevel=.006)
        # Side skirts outside the track run: six bolted panels, the front two heavier.
        for k in range(6):
            y0 = -.43 + k * .155
            thick = .016 if k < 4 else .024
            a.box((s * (.512 + thick * .5), y0 + .072, .222), (thick, .148, .118 if k < 4 else .126), 'edge' if k % 2 else 'paint', bevel=.004)
            a.cyl((s * (.512 + thick + .001), y0 + .02, .262), (s, 0, 0), .006, .006, .004, 'dark', segs=6, bevel=0)
            a.cyl((s * (.512 + thick + .001), y0 + .12, .262), (s, 0, 0), .006, .006, .004, 'dark', segs=6, bevel=0)
        a.box((s * .512, .48, .21), (.014, .07, .09), 'paint', bevel=.003, taper=(1, .6))
        # Drive sprocket (rear) and idler (front): toothed and spoked lathed wheels inside the track loop.
        a.lathe([(0, -.03), (.088, -.03), (.10, -.02), (.10, .02), (.088, .03), (0, .03)], 'x', 'dark', segs=20, center=(s * .434, -.40, .13))
        for t in range(12):
            ang = t / 12 * math.tau
            a.box((s * .434, -.40 + math.cos(ang) * .104, .13 + math.sin(ang) * .104), (.05, .016, .016), 'dark', bevel=0)
        a.lathe([(0, -.028), (.085, -.028), (.092, -.018), (.092, .018), (.085, .028), (0, .028)], 'x', 'steel', segs=20, center=(s * .434, .41, .14))
        # Return rollers on the hull side above the track's upper run.
        for k in range(3):
            a.cyl((.40 if s > 0 else -.46, -.20 + k * .20, .228), 'x', .018, .018, .06, 'dark', segs=10, bevel=0)
        # Headlight clusters with brush guards, tail lights, fender tool stowage.
        a.box((s * .40, .47, .318), (.06, .03, .03), 'dark', bevel=.003)
        a.box((s * .40, .487, .318), (.04, .006, .018), 'lamp', bevel=0)
        a.beam((s * .37, .49, .30), (s * .37, .50, .345), .004, 'steel'); a.beam((s * .43, .49, .30), (s * .43, .50, .345), .004, 'steel')
        a.box((s * .40, -.565, .30), (.045, .008, .022), 'tail', bevel=0)
        a.box((s * .385, -.10, deck + .018), (.13, .32, .03), 'edge', bevel=.004)     # stowage bin
        a.beam((s * .45, -.35, deck), (s * .45, .25, deck), .007, 'wood')          # tool handle
        a.box((s * .45, .28, deck), (.012, .06, .006), 'steel', bevel=0)            # shovel blade
        # Tow hooks and shackles.
        a.cyl((s * .20, .54, .14), 'y', .016, .016, .03, 'steel', segs=8)
        a.cyl((s * .22, -.585, .16), 'y', .016, .016, .025, 'steel', segs=8)
    # Driver's station: hatch, three periscopes; glacis splash guard.
    a.cyl((0.10, .30, deck - .005), 'z', .055, .052, .02, 'edge', segs=18)
    for k in range(3):
        a.box((.10 + (k - 1) * .04, .36, deck + .012), (.03, .012, .02), 'dark', bevel=0)
        a.box((.10 + (k - 1) * .04, .366, deck + .012), (.022, .002, .012), 'optic', bevel=0)
    a.box((0, .20, deck + .006), (.42, .012, .012), 'edge', bevel=.002)
    # Engine deck: louvred grilles, access panels with lifting handles, exhaust over the rear plate.
    for k in range(9):
        a.box((-.15, -.45 + k * .028, deck + .006), (.17, .012, .008), 'grille', bevel=0)
        a.box((.15, -.45 + k * .028, deck + .006), (.17, .012, .008), 'grille', bevel=0)
    for x in (-.15, .15):
        a.box((x, -.335, deck + .004), (.20, .30, .006), 'edge', bevel=.002)
        a.beam((x - .06, -.20, deck + .01), (x - .06, -.20, deck + .03), .004); a.beam((x + .06, -.20, deck + .01), (x + .06, -.20, deck + .03), .004)
    a.box((0, -.585, .27), (.30, .02, .06), 'grille', bevel=.003)
    # Rear stowage: two jerry cans and a track-section rack.
    for x in (-.24, .24):
        a.box((x, -.592, .19), (.07, .03, .10), 'paint', bevel=.006)
    if artillery:
        a.box((0, -.50, .17), (.48, .14, .10), 'steel', bevel=.004)
        a.cyl((-.22, -.53, .16), 'x', .027, .027, .44, 'dark', segs=10)
    # Turret ring race (visible when the turret is traversed).
    a.cyl((0, -.015, deck - .01), 'z', .215, .215, .022, 'dark', segs=28)
    save(a, ground_ao=.085)

# ======================================================================= turrets
def turret(name, kind=0):
    """kind 0 manned MBT turret, 1 remote-weapon unmanned turret, 2 howitzer cabin."""
    a = Asset(name)
    base = .335 if kind != 1 else .30
    top = base + (.165 if kind == 0 else .115 if kind == 1 else .23)
    a.cyl((0, -.015, base - .01), 'z', .205, .21, .03, 'dark', segs=28)
    if kind == 2:
        a.prism([(-.27, .20), (.27, .20), (.29, -.36), (-.29, -.36)], 'z', base + .02, top, 'paint', bevel=.01, inset=(.94, .94))
        a.box((0, .225, base + .14), (.24, .06, .16), 'edge', bevel=.008)
        a.cyl((0, .20, base + .135), 'y', .07, .07, .06, 'dark', segs=20)
        for s in (-1, 1):
            a.box((s * .292, -.08, base + .12), (.012, .22, .12), 'edge', bevel=.003)         # side ammo doors
            a.box((s * .21, -.36, top - .04), (.08, .05, .06), 'dark', bevel=.004)             # rear vents
        a.box((.12, -.10, top + .02), (.10, .12, .04), 'edge', bevel=.006)
        a.cyl((-.13, -.12, top), 'z', .05, .048, .03, 'edge', segs=16)
    else:
        # Wedge-armour plan outline with raked cheeks, swept sides and a long bustle.
        outline = [(-.12, .262), (.12, .262), (.275, .15), (.293, -.06), (.27, -.30), (.215, -.40), (-.215, -.40), (-.27, -.30), (-.293, -.06), (-.275, .15)]
        a.prism(outline, 'z', base + .015, top, 'paint', bevel=.012, inset=(.93, .95))
        # Add-on armour wedges over the cheeks.
        for s in (-1, 1):
            a.prism([(s * .13, .26), (s * .27, .155), (s * .20, .30)], 'z', base + .03, top - .02, 'edge', bevel=.006)
        # Mantlet around the trunnion (pivot at y .17, z .42).
        a.box((0, .235, .425), (.17, .07, .11), 'edge', bevel=.012)
        a.cyl((0, .20, .42), 'y', .055, .05, .09, 'dark', segs=20)
        if kind == 0:
            # Commander's cupola with vision blocks, loader's hatch with pintle machine gun.
            a.cyl((.115, -.12, top - .005), 'z', .075, .07, .035, 'edge', segs=20)
            for k in range(6):
                ang = k / 6 * math.tau
                a.box((.115 + math.cos(ang) * .072, -.12 + math.sin(ang) * .072, top + .015), (.02, .02, .016), 'optic', bevel=0)
            a.cyl((.115, -.12, top + .03), 'z', .062, .055, .014, 'paint', segs=20)
            a.cyl((-.12, -.08, top - .003), 'z', .06, .058, .014, 'edge', segs=18)
            a.beam((-.12, -.02, top + .01), (-.12, .02, top + .07), .006, 'dark')
            a.box((-.12, .03, top + .075), (.03, .07, .03), 'dark', bevel=.003)
            a.cyl((-.12, .065, top + .08), 'y', .006, .006, .13, 'dark', segs=6)
            a.box((-.12, .00, top + .07), (.012, .03, .045), 'dark', bevel=0)    # ammo box
            # Independent commander's panoramic sight on a mast.
            a.cyl((-.17, .05, top), 'z', .022, .022, .05, 'dark', segs=12)
            a.box((-.17, .05, top + .07), (.07, .06, .045), 'edge', bevel=.006)
            a.box((-.17, .081, top + .07), (.05, .004, .03), 'optic', bevel=0)
            # Gunner's primary sight with armoured doors.
            a.box((.16, .17, top + .025), (.08, .09, .06), 'edge', bevel=.008)
            a.box((.16, .216, top + .025), (.06, .004, .036), 'optic', bevel=0)
        else:
            # Unmanned turret: sensor mast and stabilised remote weapon station.
            a.box((0, -.20, top + .02), (.074, .08, .05), 'steel', bevel=.006)
            a.cyl((0, -.20, top + .045), 'z', .012, .012, .12, 'dark', segs=8)
            a.box((0, -.20, top + .17), (.07, .05, .05), 'edge', bevel=.006)
            a.box((0, -.174, top + .17), (.06, .003, .03), 'optic', bevel=0)
            a.box((.15, .04, top + .03), (.07, .10, .05), 'edge', bevel=.006)
            a.cyl((.15, .09, top + .035), 'y', .007, .007, .14, 'dark', segs=6)
        for s in (-1, 1):
            # Smoke grenade dischargers: four angled tubes per side.
            for k in range(4):
                a.cyl((s * (.20 + k * .018), .10 - k * .012, base + .12 + (k % 2) * .03), (s * .35, .9, .3), .014, .014, .06, 'dark', segs=8)
            # Bustle stowage boxes and lifting eyes.
            a.box((s * .26, -.30, base + .10), (.05, .16, .09), 'edge', bevel=.006)
            a.cyl((s * .22, .10, top + .005), (s, 0, 0), .012, .012, .012, 'steel', segs=8)
        # Rear bustle basket: welded rails.
        for z in (base + .09, base + .15):
            a.beam((-.24, -.43, z), (.24, -.43, z), .006); a.beam((-.24, -.43, z), (-.24, -.36, z), .006); a.beam((.24, -.43, z), (.24, -.36, z), .006)
        for x in (-.20, -.07, .07, .20):
            a.beam((x, -.43, base + .06), (x, -.43, base + .155), .005)
        a.box((0, -.405, base + .11), (.40, .04, .05), 'canvas', bevel=.01)     # rolled tarp in the basket
        # Two whip antennas on bases at the rear corners.
        for s in (-1, 1):
            a.cyl((s * .21, -.33, top), 'z', .012, .012, .02, 'dark', segs=8)
            a.beam((s * .21, -.33, top + .02), (s * .215, -.335, top + .30), .0025, 'dark')
    save(a, ground_ao=None)

# ======================================================================= gun barrels
def barrel(name, artillery=False):
    a = Asset(name)
    L = .86 if artillery else .68
    r = .041 if artillery else .031
    prof = [(0, 0), (r * 1.75, 0), (r * 1.75, .05), (r * 1.25, .07), (r * 1.25, .14),
            (r * 1.38, .15), (r * 1.38, .30), (r * 1.25, .31)]
    if artillery:
        prof += [(r * 1.2, .55), (r * 1.6, .56), (r * 1.6, .63), (r * 1.15, .64), (r * 1.1, L - .09)]
    else:
        prof += [(r * 1.25, .36), (r * 1.62, .38), (r * 1.62, .46), (r * 1.25, .48), (r * 1.18, .56), (r * 1.18, L - .06)]
    prof += [(r * 1.0, L - .06), (r, L)]
    a.lathe(prof, 'y', 'paint', segs=20)
    a.lathe([(r * .78, L - .001), (r * .7, L - .06)], 'y', 'dark', segs=20)          # bore
    # Thermal sleeve clamps.
    for t in (.17, .25, .52) if not artillery else (.20, .40):
        a.lathe([(r * 1.32, t), (r * 1.45, t + .004), (r * 1.45, t + .014), (r * 1.32, t + .018)], 'y', 'steel', segs=20)
    if artillery:
        # Double-baffle muzzle brake.
        a.box((0, L - .04, 0), (r * 3.4, .08, r * 2.0), 'dark', bevel=.006)
        for s in (-1, 1): a.box((s * r * 1.75, L - .04, 0), (.004, .05, r * 1.6), 'grille', bevel=0)
    else:
        a.box((0, L - .05, r * 1.25), (.012, .02, .012), 'dark', bevel=0)         # muzzle reference sensor
    save(a)

# ======================================================================= wheels
def road_wheel(name):
    a = Asset(name)
    w, R = .025, .084
    a.lathe([(0, -w), (R * .72, -w), (R * .80, -w * .92), (R * .80, w * .92), (R * .72, w), (0, w)], 'x', 'steel', segs=24)
    a.lathe([(R * .80, -w * .9), (R * .95, -w), (R, -w * .7), (R, w * .7), (R * .95, w), (R * .80, w * .9)], 'x', 'rubber', segs=24)
    a.lathe([(0, w + .006), (R * .3, w + .004), (R * .32, w)], 'x', 'dark', segs=16)
    a.lathe([(0, -w - .006), (R * .3, -w - .004), (R * .32, -w)], 'x', 'dark', segs=16)
    for k in range(6):
        ang = k / 6 * math.tau
        for s in (-1, 1):
            a.cyl((s * (w + .001), math.cos(ang) * R * .48, math.sin(ang) * R * .48), (s, 0, 0), .006, .005, .006, 'dark', segs=6, bevel=0)
    save(a)

def truck_wheel(name):
    a = Asset(name)
    w, R = .039, .106
    # Tyre carcass with sidewall bulge, then 18 chevron tread lugs.
    a.lathe([(R * .58, -w), (R * .80, -w * 1.02), (R * .93, -w * .95), (R * .985, -w * .7), (R * .985, w * .7), (R * .93, w * .95),
             (R * .80, w * 1.02), (R * .58, w)], 'x', 'rubber', segs=28)
    for k in range(18):
        ang = k / 18 * math.tau
        c, s_ = math.cos(ang), math.sin(ang)
        for side in (-1, 1):
            off = side * w * .38
            a.box((off, c * R * .99, s_ * R * .99), (w * .62, .016, .010), 'rubber', bevel=0)
    # Steel rim, centre-tyre-inflation hub and wheel nuts on the outer face.
    a.lathe([(0, w * .9), (R * .45, w * .85), (R * .58, w * .7), (R * .60, w), (R * .58, -w), (R * .45, -w * .8), (0, -w * .85)], 'x', 'steel', segs=24)
    a.lathe([(0, w * 1.25), (R * .18, w * 1.2), (R * .2, w * .9)], 'x', 'dark', segs=12)
    for k in range(8):
        ang = k / 8 * math.tau
        a.cyl((w * .9, math.cos(ang) * R * .32, math.sin(ang) * R * .32), 'x', .007, .006, .012, 'dark', segs=6, bevel=0)
    a.colour_fn = tyre_colour(R)
    save(a)


def tyre_colour(R):
    """2026-12-13 (tyres read as flat black blocks): rubber shaded by where it is on the tyre, before AO and the renderer's
    tint: a dusty, worn tread (lighter on the lugs' faces), a dark sidewall with a lighter moulded lettering band and
    a dusty shoulder. Radial only, so it reads the same at any wheel spin."""
    def fn(key, co, n, col):
        if key != 'rubber': return col
        r = math.hypot(co.y, co.z) / R
        if r > .955: return (.36, .33, .28) if abs(n.x) < .5 else (.30, .28, .24)       # tread face, lug sides
        if r > .88: return (.27, .255, .225)                                              # shoulder: dust and wear
        if .70 < r < .78: return (.25, .25, .24)                                          # moulded lettering band
        return (.19, .19, .18)                                                            # sidewall
    return fn

# ======================================================================= wheeled armour and trucks
def carrier(name):
    """Eight-wheeled infantry carrier with a remote weapon station."""
    a = Asset(name)
    # Lower V-hull between the wheels, upper armoured body over them.
    a.prism([(-.49, .14), (-.49, .23), (.45, .23), (.50, .16), (.44, .09), (-.44, .09)], 'x', -.22, .22, 'paint', bevel=.008)
    a.prism([(-.50, .22), (-.50, .41), (.20, .425), (.47, .33), (.50, .25), (.48, .22)], 'x', -.30, .30, 'paint', bevel=.01)
    for s in (-1, 1):
        # Bolt-on armour panels along the flanks with stand-off gaps.
        for k in range(4):
            a.box((s * .307, -.38 + k * .22, .32), (.012, .20, .14), 'edge' if k % 2 else 'paint', bevel=.004)
        a.box((s * .26, .44, .31), (.05, .025, .026), 'dark', bevel=.003)
        a.box((s * .26, .452, .31), (.035, .004, .016), 'lamp', bevel=0)
        a.box((s * .27, -.505, .28), (.04, .006, .02), 'tail', bevel=0)
        a.beam((s * .30, .36, .40), (s * .36, .40, .42), .004, 'dark')                     # mirror arm
        a.box((s * .36, .40, .43), (.006, .03, .04), 'dark', bevel=0)
        for k in range(4):
            a.box((s * .262, -.38 + k * .245, .19), (.10, .12, .025), 'dark', bevel=.003)    # wheel arch liners
    # Driver's hatch and periscopes, troop roof hatches, rear ramp outline.
    a.cyl((.14, .24, .418), 'z', .05, .048, .016, 'edge', segs=16)
    for k in range(3): a.box((.14 + (k - 1) * .035, .29, .425), (.026, .012, .018), 'optic', bevel=0)
    for k in range(2): a.box((0, -.12 - k * .17, .418), (.30, .13, .014), 'edge', bevel=.003)
    a.box((0, -.508, .30), (.40, .008, .16), 'edge', bevel=.002)
    a.box((.18, -.513, .30), (.03, .006, .03), 'dark', bevel=0)
    # Remote weapon station: base, cradle, sight block and cannon.
    a.cyl((0, -.05, .425), 'z', .085, .08, .03, 'dark', segs=20)
    a.box((0, -.05, .48), (.13, .14, .07), 'edge', bevel=.01)
    a.box((.08, -.01, .49), (.05, .07, .05), 'dark', bevel=.005)
    a.box((.08, .022, .49), (.035, .003, .03), 'optic', bevel=0)
    a.cyl((-.02, .02, .48), 'y', .014, .012, .24, 'dark', segs=10)
    a.cyl((-.02, .24, .48), 'y', .018, .016, .02, 'dark', segs=10)
    for s in (-1, 1):
        for k in range(3): a.cyl((s * .07, -.10, .47 + k * .016), (s, -.3, .5), .009, .009, .04, 'dark', segs=6)
    a.beam((-.24, -.40, .41), (-.245, -.405, .66), .0025, 'dark')
    # 2026-12-13 (unit art): field stowage and crew detail. Roof bins along the rear edges with a tarp roll and kit bags,
    # jerry cans either side of the ramp, pioneer tools along the roof's front edge, tow cables along the lower flanks,
    # the commander's hatch beside the weapon station and a second whip antenna.
    for s in (-1, 1):
        a.box((s * .245, -.33, .44), (.08, .26, .04), 'edge', bevel=.004)
        a.box((s * .245, -.33, .462), (.084, .264, .006), 'dark', bevel=.001)                    # bin lids
        a.box((s * .22, -.535, .34), (.06, .03, .085), 'jerry', bevel=.004)
        a.box((s * .22, -.535, .34), (.012, .034, .07), 'dark', bevel=0)                       # can strap
        a.beam((s * .31, .32, .245), (s * .31, -.40, .245), .0055, 'cable', segs=6)
        a.beam((s * .31, .32, .232), (s * .31, -.40, .232), .0055, 'cable', segs=6)
        a.cyl((s * .31, .335, .238), 'x', .012, .012, .012, 'cable', segs=8)
    a.cyl((-.245, -.33, .49), 'y', .024, .024, .22, 'tarp', segs=12, bevel=.004)
    a.box((.245, -.40, .485), (.07, .08, .04), 'canvas', bevel=.012)                          # kit bags on the bin
    a.box((.23, -.27, .48), (.06, .06, .035), 'tarp', bevel=.01)
    a.beam((-.26, .175, .433), (-.06, .175, .433), .006, 'wood', segs=6)                       # shovel
    a.box((-.035, .175, .433), (.045, .006, .034), 'steel', bevel=.002)
    a.beam((.04, .15, .433), (.22, .15, .433), .006, 'wood', segs=6)                           # axe
    a.box((.225, .15, .433), (.012, .045, .02), 'steel', bevel=.002)
    a.cyl((-.16, .05, .425), 'z', .046, .044, .014, 'edge', segs=16)                          # commander's hatch
    for k in range(3): a.box((-.16 + (k - 1) * .03, .1, .434), (.02, .01, .016), 'optic', bevel=0)
    a.beam((.24, -.42, .41), (.245, -.425, .64), .0025, 'dark')
    save(a, ground_ao=.09)

# Light 4x4 gun truck ("armored car"). The wheels are drawn by the client (the shared 'Wheel' model at 1.15x,
# centred at x +-CAR_TRACK, y +-CAR_AXLE, z CAR_WHEEL_Z); the roof-ring gun mount 'ArmoredCarMount' turns
# about the vertical axis through its origin, which the client places on the roof ring at (0, CAR_RING_Y, CAR_ROOF).
# Keep these in step with UnitRenderer.AddVehicle (Kind.ArmoredCar).
CAR_TRACK, CAR_AXLE, CAR_WHEEL_R, CAR_WHEEL_Z = .27, .31, .122, .12
CAR_ROOF, CAR_RING_Y, CAR_GUN_Z, CAR_MUZZLE_Y = .447, -.06, .145, .33

def _arch(cy, cz, r, z_cut, n=9):
    """Wheel-arch points (y, z) from the front cut through the top to the rear cut of a circle at (cy, cz)."""
    a0 = math.asin(max(-1., min(1., (z_cut - cz) / r)))
    return [(cy + math.cos(a0 + (math.pi - 2 * a0) * k / (n - 1)) * r, cz + math.sin(a0 + (math.pi - 2 * a0) * k / (n - 1)) * r)
            for k in range(n)]

def _gun_truck_body(a, lo=False):
    """lo: the operational-zoom version (no chamfers, no small fittings)."""
    R, ax, wz = CAR_WHEEL_R + .028, CAR_AXLE, CAR_WHEEL_Z
    low, b = .165, 0 if lo else 1
    # Wide, low tub with a long sloped hood and big wheel arches cut through it (the fender gaps).
    side = [(-.505, low), (-.515, .30), (.10, .305), (.44, .287), (.50, .252), (.508, .195), (.49, low)]
    side += _arch(ax, wz, R, low, 7 if lo else 9) + _arch(-ax, wz, R, low, 7 if lo else 9)
    a.prism(side, 'x', -.30, .30, 'paint', bevel=.008 * b)
    # Chassis, axles and diff housings under the tub: the ground clearance reads as a dark gap.
    a.box((0, 0, .148), (.36, .80, .045), 'dark', bevel=.004 * b)
    if not lo:
        for y in (ax, -ax):
            a.cyl((-.23, y, wz), 'x', .022, .022, .46, 'dark', segs=8, bevel=0)
            a.cyl((0, y, wz), 'y', .05, .05, .07, 'dark', segs=10)
    for s in (-1, 1):
        # Fender flares proud of the body over each wheel, and the rocker step between the arches.
        for y in (ax, -ax):
            outer = _arch(y, wz, R + .03, low - .02, 7 if lo else 9)
            inner = list(reversed(_arch(y, wz, R, low - .02, 7 if lo else 9)))
            a.prism(outer + inner, 'x', min(s * .295, s * .33), max(s * .295, s * .33), 'edge', bevel=.003 * b)
        a.box((s * .305, 0, .18), (.04, ax * 2 - R * 2 - .02, .03), 'dark', bevel=.003 * b)
        # Headlights in the grille corners, tail lights.
        a.box((s * .215, .503, .235), (.075, .02, .04), 'dark', bevel=.004 * b)
        a.box((s * .215, .514, .235), (.055, .004, .026), 'lamp', bevel=0)
        a.box((s * .25, -.517, .265), (.05, .008, .025), 'tail', bevel=0)
        # Four doors with armoured windows.
        xw = lambda z: .28 - .028 * (z - .295) / (CAR_ROOF - .295)      # the cab's sloped flank
        for y0, y1 in ((-.03, .07), (-.19, -.07)):
            a.prism([(s * (xw(.37) + .001), .37), (s * (xw(.425) + .001), .425), (s * (xw(.425) + .006), .425), (s * (xw(.37) + .006), .37)],
                    'y', y0, y1, 'glass', bevel=0)
            if lo: continue
            a.box((s * (xw(.33) + .003), (y0 + y1) / 2 - .01, .33), (.008, (y1 - y0) * .9, .045), 'edge', bevel=.002)
            a.box((s * (xw(.355) + .004), y1 - .025, .355), (.006, .025, .008), 'dark', bevel=0)
        if lo: continue
        for y in (.095, -.05):
            a.box((s * (xw(.37) + .002), y, .37), (.006, .006, .14), 'dark', bevel=0)
        # Mirror on an arm off the windscreen pillar; rear-corner whip antennas.
        a.beam((s * .27, .12, .33), (s * .345, .135, .345), .005, 'dark')
        a.box((s * .35, .135, .355), (.01, .035, .05), 'dark', bevel=.002)
        a.cyl((s * .25, -.47, .30), 'z', .012, .012, .025, 'dark', segs=8)
        a.beam((s * .25, -.47, .325), (s * .255, -.475, .66), .0028, 'dark')
    # Armoured cab: flanks leaning in, raked windscreen and back, flat roof with the gunner's ring.
    a.prism([(-.28, -.245), (.28, -.245), (.28, .152), (-.28, .152)], 'z', .295, CAR_ROOF, 'paint', bevel=.01 * b, inset=(.9, .8))
    d = Vector((-.0397, CAR_ROOF - .295)).normalized(); nrm = Vector((d.y, -d.x)) * .005
    for x0, x1 in ((-.235, -.014), (.014, .235)):
        p0 = Vector((.152, .295)) + d * .03; p1 = Vector((.152, .295)) + d * .145
        a.prism([tuple(p0), tuple(p1), tuple(p1 + nrm), tuple(p0 + nrm)], 'x', x0, x1, 'glass', bevel=0)
    a.cyl((0, CAR_RING_Y, CAR_ROOF - .004), 'z', .112, .112, .012, 'dark', segs=12 if lo else 20, bevel=.003 * b)
    # Hood: louvred engine vents; grille, bumper and brush guard.
    for k in range(5):
        a.box((0, .22 + k * .035, .298 - k * .002), (.20, .014, .012), 'grille', bevel=0)
    if lo:
        a.box((0, .507, .215), (.24, .012, .07), 'grille', bevel=0)
    else:
        for k in range(7):
            a.box(((k - 3) * .036, .507, .215), (.014, .012, .07), 'grille', bevel=0)
    a.box((0, .525, .17), (.60, .04, .05), 'dark', bevel=.005 * b)
    if not lo:
        for x in (-.11, .11):
            a.beam((x, .535, .19), (x, .53, .275), .007, 'dark')
        a.beam((-.11, .53, .27), (.11, .53, .27), .007, 'dark')
    # Rear deck: spare tyre laid flat, stowage boxes, jerry cans on the tailgate.
    a.cyl((0, -.385, .30), 'z', .095, .095, .045, 'rubber', segs=10 if lo else 16, bevel=.003 * b)
    a.cyl((0, -.385, .343), 'z', .055, .05, .006, 'steel', segs=8 if lo else 12, bevel=0)
    for s in (-1, 1):
        a.box((s * .2, -.36, .33), (.12, .2, .06), 'edge', bevel=.006 * b)
        a.box((s * .12, -.525, .22), (.08, .03, .11), 'paint', bevel=.006 * b)
    return a

def armored_car(name):
    a = Asset(name)
    _gun_truck_body(a)
    save(a, ground_ao=.09)

def armored_car_lo(name):
    """The whole gun truck in one mesh, wheels included, for the operational zoom (no per-wheel instances there)."""
    a = Asset(name)
    _gun_truck_body(a, lo=True)
    w, R = .045, CAR_WHEEL_R
    for sx in (-1, 1):
        for sy in (-1, 1):
            c = (sx * CAR_TRACK, sy * CAR_AXLE, CAR_WHEEL_Z)
            a.lathe([(R * .6, -w), (R, -w * .7), (R, w * .7), (R * .6, w)], 'x', 'rubber', segs=10, center=c)
            a.lathe([(0, -w * .8), (R * .6, -w * .8), (R * .6, w * .8), (0, w * .8)], 'x', 'steel', segs=8, center=c)
    save(a, ground_ao=.09)

def armored_car_mount(name):
    """Roof-ring weapon station: turntable, three-panel gunner's shield, heavy machine gun on a pintle and its gunner.
    Origin = ring centre on the roof; the gun points along +Y with its muzzle at (0, CAR_MUZZLE_Y, CAR_GUN_Z)."""
    a = Asset(name)
    g = CAR_GUN_Z
    a.cyl((0, 0, 0), 'z', .108, .10, .022, 'dark', segs=20)
    a.cyl((0, 0, .022), 'z', .09, .09, .01, 'edge', segs=20, bevel=0)
    # Shield: a broad front plate with a slot for the gun and two raked wings, all team-painted so the
    # weapon station reads (and turns) from the RTS camera.
    a.prism([(-.12, .02), (.12, .02), (.12, .195), (.026, .195), (.026, g - .022), (-.026, g - .022), (-.026, .195), (-.12, .195)],
            'y', .07, .088, 'paint', bevel=.003)
    for s in (-1, 1):
        a.prism([(s * .118, .088), (s * .185, .0), (s * .172, -.01), (s * .105, .074)], 'z', .02, .18, 'paint', bevel=.003)
    a.box((0, .072, .178), (.05, .004, .026), 'glass', bevel=0)
    # Pintle, cradle and the gun: receiver, barrel jacket, barrel, flash hider, ammo can, spade grips.
    a.beam((0, .03, .02), (0, .03, g - .02), .013, 'dark')
    a.box((0, .03, g), (.048, .16, .052), 'dark', bevel=.005)
    a.box((-.045, .04, g - .008), (.038, .075, .048), 'edge', bevel=.004)
    a.cyl((0, .11, g), 'y', .017, .017, .13, 'dark', segs=8)
    a.cyl((0, .24, g), 'y', .009, .009, .07, 'dark', segs=8, bevel=0)
    a.cyl((0, .305, g), 'y', .013, .012, CAR_MUZZLE_Y - .305, 'dark', segs=8)
    for x in (-.016, .016):
        a.beam((x, -.05, g), (x, -.075, g), .006, 'dark')
    # The gunner, standing in the ring behind his gun.
    a.ellipsoid((0, -.07, .10), (.052, .04, .07), 'cloth', segs=10, rings=6)
    a.ellipsoid((0, -.068, .185), (.026, .026, .03), 'skin', segs=8, rings=5)
    a.ellipsoid((0, -.07, .203), (.035, .037, .023), 'cloth2', segs=10, rings=5)
    for s in (-1, 1):
        a.limb((s * .047, -.065, .14), (s * .02, -.08, g), .014, .012, 'cloth', segs=6)
    save(a)

def cargo_truck(name, kind='cargo'):
    a = Asset(name)
    # Chassis rails and fuel tanks.
    for s in (-1, 1):
        a.box((s * .14, -.05, .13), (.04, .98, .05), 'dark', bevel=.003)
        a.cyl((s * .29, .05, .155), 'y', .045, .045, .16, 'steel', segs=14)
        a.box((s * .245, .48, .145), (.06, .03, .04), 'dark', bevel=.003)                 # bumper ends
    a.box((0, .49, .145), (.46, .03, .045), 'dark', bevel=.004)
    # Forward-control cab: sloped windscreen, armoured door panels, roof hatch, mirrors.
    a.prism([(.18, .16), (.18, .44), (.38, .44), (.47, .30), (.48, .16)], 'x', -.25, .25, 'sheet', bevel=.012)
    a.prism([(.39, .43), (.465, .31), (.468, .312), (.393, .432)], 'x', -.22, .22, 'glass', bevel=0)
    for s in (-1, 1):
        a.box((s * .252, .30, .35), (.004, .14, .08), 'glass', bevel=0)
        a.beam((s * .25, .43, .39), (s * .31, .45, .40), .004, 'dark')
        a.box((s * .315, .45, .38), (.006, .03, .06), 'dark', bevel=0)
        a.box((s * .21, .487, .21), (.05, .004, .025), 'lamp', bevel=0)
        a.box((s * .26, .30, .19), (.03, .14, .03), 'dark', bevel=.002)                   # step
    a.cyl((0, .31, .44), 'z', .05, .05, .014, 'dark', segs=16)
    a.box((0, .487, .30), (.30, .004, .05), 'grille', bevel=0)
    # Load bed.
    a.box((0, -.18, .19), (.50, .62, .02), 'sheet', bevel=.004)
    for s in (-1, 1): a.box((s * .245, -.18, .235), (.01, .62, .07), 'sheet', bevel=.002)
    a.box((0, -.49, .235), (.50, .01, .07), 'sheet', bevel=.002)
    for s in (-1, 1): a.box((s * .23, -.495, .175), (.04, .006, .02), 'tail', bevel=0)
    if kind == 'cargo':
        # Canvas canopy over five bows: slight sag between bows reads as fabric.
        pts = []
        for k in range(17):
            ang = math.pi * k / 16
            pts.append((math.cos(ang) * .245, .27 + math.sin(ang) * .21))
        a.prism(pts, 'y', -.485, .12, 'canvas', bevel=0)
        for k in range(5):
            y = -.45 + k * .14
            for j in range(16):
                a0 = math.pi * j / 16; a1 = math.pi * (j + 1) / 16
                a.beam((math.cos(a0) * .25, y, .27 + math.sin(a0) * .215), (math.cos(a1) * .25, y, .27 + math.sin(a1) * .215), .004, 'canvas')
        for s in (-1, 1):
            for k in range(5): a.beam((s * .248, -.46 + k * .14, .26), (s * .248, -.46 + k * .14, .29), .003, 'dark')   # tie-down straps
    elif kind == 'rocket':
        # 2026-11-19: the chassis only. The launch pod is its own model (rocket_pod, RocketPod) hinged at
        # (0, -.46, .20) so it can lie flat for travel and raise to fire; UnitRenderer draws the stabiliser jacks.
        for s in (-1, 1):
            a.box((s * .20, -.46, .215), (.05, .07, .05), 'dark', bevel=.004)       # pod hinge brackets
            a.box((s * .27, -.47, .17), (.06, .06, .06), 'steel', bevel=.004)       # rear stabiliser housings
            a.box((s * .27, .12, .17), (.06, .06, .06), 'steel', bevel=.004)        # forward stabiliser housings
        a.box((0, .02, .215), (.30, .04, .03), 'dark', bevel=.003)                    # travel rest under the pod's nose
        a.cyl((0, -.30, .20), 'z', .045, .045, .05, 'steel', segs=12)                 # elevation ram mount
    # (the 'radar' kind, R38's AA gun on this truck, was replaced by the air_defense_* models below, aamodel 2026-12-20)
    save(a, ground_ao=.075)

# aamodel (2026-12-20, user: "Also improve the AA model"): the mobile air defense (unit air_defense) is a modern
# self-propelled anti-aircraft gun on an 8x8 armoured hull, in four parts so the client can animate it:
#   AirDefense        the hull (wheels drawn apart: the shared 'Wheel' at x +-AD_TRACK, y AD_AXLES, z AD_WHEEL_Z);
#   AirDefenseTurret  the turret about its ring (origin on the hull roof at AD_RING), turning about z;
#   AirDefenseGuns    the twin 35 mm autocannons in their armoured housings outside the turret cheeks, elevating together
#                     about the trunnion axis (origin AD_TRUNNION, turret-local), barrels along +y, muzzles at
#                     (+-AD_GUN_X, AD_MUZZLE_Y, 0);
#   AirDefenseRadar   the search radar antenna, spinning about z on its pedestal at the turret rear (origin AD_RADAR,
#                     turret-local).
# Drawn at UnitRenderer.AirDefenseScale (1.18) x WorldScale.Vehicle: 1 model unit = 6.9 m, so the hull is 7.7 m long,
# 3.4 m over the wheels, 2.4 m to the roof and ~4.9 m to the top of the radar. Keep AD_* in step with
# UnitRenderer.AirDefense.cs (AdTrack, AdAxles, AdRing, AdTrunnion, AdGunX, AdMuzzleY, AdRadar, AdRest) and
# build_atlas_vehicles.py (the AirDefense entry).
AD_TRACK, AD_AXLES, AD_WHEEL_Z = .207, (-.36, -.15, .16, .37), .104
AD_ROOF, AD_RING_Y = .345, -.06
AD_RING = (0, AD_RING_Y, AD_ROOF)
AD_TRUNNION = (0, .035, .088)
AD_GUN_X, AD_MUZZLE_Y = .205, .318    # aircombat: the launch boxes' centre line and front face (was the guns' muzzles at .548)
AD_RADAR = (0, -.19, .215)
AD_REST = math.radians(30)          # the guns' rest elevation (and the merged LODs' pose): raised, so it reads as AA

def _ad_glacis_z(y):
    """Height of the upper glacis (from the roof edge at y .28 down to the nose at y .545)."""
    return AD_ROOF - (AD_ROOF - .262) * (y - .28) / (.545 - .28)

def air_defense_hull(name):
    a = Asset(name)
    roof = AD_ROOF
    # Lower hull between the wheels (a shallow V belly), the upper body over them (sponsons), a steep upper glacis
    # sloping down to a blunt nose and a slightly raked rear.
    a.prism([(-.50, .11), (-.535, .245), (.555, .245), (.565, .205), (.48, .092), (-.44, .086)], 'x', -.172, .172, 'paint', bevel=.008)
    for s in (-1, 1):
        a.prism([(-.42, .086), (.44, .092), (.44, .118), (-.42, .112)], 'x', min(s * .172, s * .10), max(s * .172, s * .10), 'dark', bevel=0)
    a.prism([(-.535, .232), (-.552, .322), (-.53, roof), (.28, roof), (.545, .262), (.558, .232)], 'x', -.245, .245, 'paint', bevel=.012)
    a.box((0, -.04, .229), (.47, .98, .008), 'dark', bevel=0)                                      # shadow line under the sponsons
    for s in (-1, 1):
        # Bolt-on armour modules down the flanks, with stand-off gaps between them, and a top rail.
        for k, (y, w) in enumerate(((-.445, .15), (-.285, .15), (-.125, .15), (.035, .15), (.19, .14), (.335, .13))):
            a.box((s * .249, y, .287), (.008, w, .086), 'edge' if k % 2 else 'paint', bevel=.003)
        a.box((s * .246, -.05, .3405), (.012, .96, .009), 'edge', bevel=.002)
        # Wheel-well liners and mud flaps behind each pair of wheels.
        for y in AD_AXLES: a.box((s * .205, y, .224), (.092, .25, .01), 'dark', bevel=0)
        for y in (AD_AXLES[0] - .125, AD_AXLES[2] - .125):
            a.box((s * .205, y, .19), (.074, .006, .064), 'rubber', bevel=0)
        # Tow cables along the lower flanks, a shackle at each end.
        a.beam((s * .252, .40, .242), (s * .252, -.49, .242), .0055, 'cable', segs=6)
        a.cyl((s * .252, .41, .242), (s, 0, 0), .011, .011, .01, 'steel', segs=8, bevel=0)
        # Headlight clusters in guards on the nose corners, convoy lights, tail lights.
        a.box((s * .19, .55, .248), (.06, .02, .03), 'dark', bevel=.003)
        a.box((s * .175, .561, .248), (.022, .004, .02), 'lamp', bevel=0)
        a.box((s * .205, .561, .248), (.022, .004, .02), 'tail', bevel=0)
        a.beam((s * .16, .565, .233), (s * .16, .565, .265), .003, 'dark')
        a.beam((s * .22, .565, .233), (s * .22, .565, .265), .003, 'dark')
        a.beam((s * .16, .565, .265), (s * .22, .565, .265), .003, 'dark')
        a.box((s * .20, -.552, .31), (.04, .006, .022), 'tail', bevel=0)
        a.cyl((s * .12, .556, .16), 'y', .013, .013, .016, 'steel', segs=8, bevel=0)                        # towing eyes
        a.cyl((s * .12, -.528, .16), (0, -1, 0), .013, .013, .016, 'steel', segs=8, bevel=0)
        # Mirror arms and mirrors by the driver's station, folded close to the hull.
        a.beam((s * .24, .30, .335), (s * .275, .33, .345), .0035, 'dark')
        a.box((s * .278, .332, .352), (.006, .026, .036), 'dark', bevel=0)
        # Jerry cans either side of the rear door; whip antennas on the rear corners.
        a.box((s * .125, -.548, .19), (.055, .03, .075), 'jerry', bevel=.004)
        a.box((s * .125, -.548, .19), (.012, .034, .062), 'dark', bevel=0)
        a.cyl((s * .215, -.50, roof), 'z', .011, .011, .02, 'dark', segs=8, bevel=0)
        a.beam((s * .215, -.50, roof + .02), (s * .222, -.51, roof + .32), .0024, 'dark')
    # Rear door with its handle and vision block.
    a.box((0, -.548, .265), (.19, .008, .11), 'edge', bevel=.002)
    a.box((.06, -.553, .265), (.03, .006, .008), 'steel', bevel=0)
    a.box((0, -.553, .30), (.04, .004, .014), 'optic', bevel=0)
    # Upper glacis: the engine air intake grille on the right (the power pack sits front right), the driver's hatch
    # and periscopes on the left, a splash board and spare track-width tools across the glacis foot.
    y0, y1 = .31, .48
    for k in range(6):
        yy = y0 + (y1 - y0) * k / 5
        a.prism([(yy - .009, _ad_glacis_z(yy - .009) + .001), (yy + .009, _ad_glacis_z(yy + .009) + .001),
                 (yy + .009, _ad_glacis_z(yy + .009) + .007), (yy - .009, _ad_glacis_z(yy - .009) + .007)], 'x', .03, .20, 'grille', bevel=0)
    a.prism([(y0 - .02, _ad_glacis_z(y0 - .02) + .001), (y1 + .02, _ad_glacis_z(y1 + .02) + .001),
             (y1 + .02, _ad_glacis_z(y1 + .02) + .004), (y0 - .02, _ad_glacis_z(y0 - .02) + .004)], 'x', .02, .21, 'dark', bevel=0)
    a.cyl((-.11, .225, roof), 'z', .052, .05, .014, 'edge', segs=16, bevel=.002)                                 # driver's hatch
    a.box((-.11, .225, roof + .016), (.012, .07, .006), 'dark', bevel=0)
    for k in range(3):
        yy = .305
        a.box((-.11 + (k - 1) * .034, yy, _ad_glacis_z(yy) + .01), (.026, .014, .016), 'glass', bevel=0)
    a.box((0, .552, .228), (.40, .012, .012), 'edge', bevel=.002)                                    # splash board
    # Exhaust on the right flank, behind the intake, under a perforated guard.
    a.box((.251, .245, .30), (.006, .08, .036), 'grille', bevel=0)
    for k in range(4): a.box((.255, .215 + k * .02, .30), (.004, .004, .042), 'dark', bevel=0)
    # Roof: turret race, panel lines and hatch lids, a stowage bin with a rolled tarp behind the turret, pioneer tools.
    a.cyl((0, AD_RING_Y, roof), 'z', .192, .19, .008, 'dark', segs=28, bevel=0)
    for y in (.255, -.30):
        a.box((0, y, roof + .0005), (.42, .004, .002), 'dark', bevel=0)
    for s in (-1, 1): a.box((s * .21, -.03, roof + .0005), (.004, .52, .002), 'dark', bevel=0)
    a.box((0, -.455, roof + .022), (.40, .11, .044), 'edge', bevel=.005)
    a.box((0, -.455, roof + .045), (.404, .114, .005), 'dark', bevel=.001)
    a.cyl((-.20, -.425, roof + .07), 'x', .021, .021, .26, 'tarp', segs=10, bevel=0)
    a.box((.12, -.47, roof + .066), (.09, .07, .04), 'canvas', bevel=.012)
    for x in (-.14, .03, .17): a.box((x, -.425, roof + .07), (.006, .045, .046), 'dark', bevel=0)   # straps
    a.beam((.22, .27, roof + .006), (.22, .02, roof + .006), .006, 'wood', segs=6)                    # shovel and pick
    a.box((.22, .29, roof + .006), (.04, .035, .006), 'steel', bevel=.002)
    a.beam((.185, .26, roof + .006), (.185, .03, roof + .006), .006, 'wood', segs=6)
    a.box((.185, .025, roof + .006), (.05, .012, .014), 'steel', bevel=.002)
    save(a, ground_ao=.085)

def air_defense_turret(name):
    """The turret about its ring (origin on the hull roof): a faceted welded turret carrying the tracking radar on its
    face, the guns' trunnion bearings on its cheeks, the search radar pedestal at the rear, the crew hatches, sights,
    smoke dischargers and a stowage basket. The guns (air_defense_guns) and radar antenna (air_defense_radar) are
    separate so the client can elevate and spin them."""
    a = Asset(name)
    ty, tz = AD_TRUNNION[1], AD_TRUNNION[2]
    top = .148
    a.cyl((0, 0, -.004), 'z', .178, .172, .02, 'dark', segs=24, bevel=0)
    outline = [(-.112, .200), (.112, .200), (.152, .135), (.158, -.150), (.128, -.235), (-.128, -.235), (-.158, -.150), (-.152, .135)]
    a.prism(outline, 'z', .014, top, 'paint', bevel=.012, inset=(.9, .93))
    # Add-on armour on the front cheeks and a raised roof plate.
    for s in (-1, 1):
        a.prism([(s * .112, .202), (s * .153, .137), (s * .147, .128), (s * .108, .192)], 'z', .03, top - .012, 'edge', bevel=.004)
    a.box((0, -.03, top + .004), (.20, .26, .008), 'edge', bevel=.003)
    # Tracking radar: a round dish in a rimmed drum on the turret face, between the guns, its feed horn on a tripod.
    a.lathe([(0, .188), (.058, .188), (.062, .194), (.062, .214), (.056, .216), (.050, .209), (.030, .204), (0, .202)], 'y', 'edge', segs=18, center=(0, 0, tz))
    a.cyl((0, .202, tz), 'y', .03, .03, .002, 'polymer', segs=12, bevel=0)
    for k in range(3):
        ang = math.radians(90 + k * 120)
        a.beam((math.cos(ang) * .045, .208, tz + math.sin(ang) * .045), (0, .236, tz), .0025, 'dark')
    a.cyl((0, .232, tz), 'y', .009, .007, .01, 'dark', segs=8, bevel=0)
    a.box((0, .175, tz - .062), (.10, .05, .03), 'edge', bevel=.006)                                 # radar chin mount
    # Trunnion bearings on the cheeks (the guns' housings ride on them).
    for s in (-1, 1):
        a.cyl((s * .145, ty, tz), (s, 0, 0), .05, .046, .03, 'edge', segs=14)
        a.cyl((s * .175, ty, tz), (s, 0, 0), .03, .03, .004, 'dark', segs=12, bevel=0)
    # Roof: the commander's hatch with vision blocks round it (left rear), the gunner's hatch (right), the gunner's
    # periscopic sight (front right) and an electro-optical tracker with laser rangefinder (front left).
    a.cyl((-.072, -.10, top + .008), 'z', .056, .054, .018, 'edge', segs=16, bevel=.002)
    a.cyl((-.072, -.10, top + .026), 'z', .046, .044, .008, 'paint', segs=16, bevel=0)
    for k in range(5):
        ang = math.radians(-60 + k * 30)
        a.box((-.072 + math.sin(ang) * .062, -.10 + math.cos(ang) * .062, top + .02), (.013, .01, .012), 'glass', bevel=0)
    a.cyl((.08, -.085, top + .008), 'z', .045, .043, .014, 'edge', segs=14, bevel=.002)
    a.box((.08, -.13, top + .016), (.03, .012, .008), 'dark', bevel=0)
    a.box((.085, .105, top + .032), (.06, .06, .05), 'edge', bevel=.008)
    a.box((.085, .1365, top + .036), (.044, .004, .024), 'optic', bevel=0)
    a.box((.085, .105, top + .06), (.064, .066, .006), 'dark', bevel=.001)
    a.box((-.085, .09, top + .022), (.05, .05, .03), 'dark', bevel=.004)
    a.cyl((-.085, .07, top + .052), 'y', .025, .025, .07, 'edge', segs=12)
    a.cyl((-.085, .14, top + .052), 'y', .017, .017, .004, 'optic', segs=10, bevel=0)
    # Search radar pedestal at the rear of the roof.
    a.box((0, AD_RADAR[1], top + .012), (.11, .09, .024), 'edge', bevel=.005)
    a.cyl((0, AD_RADAR[1], top + .02), 'z', .03, .026, AD_RADAR[2] - top - .02, 'dark', segs=12, bevel=0)
    # Smoke grenade dischargers on the rear flanks (two banks of four), firing forward and out.
    for s in (-1, 1):
        a.box((s * .14, -.155, .09), (.03, .07, .05), 'dark', bevel=.003)
        for k in range(4):
            a.cyl((s * .148, -.13 - (k // 2) * .03, .085 + (k % 2) * .03), (s * .6, .55, .58), .0125, .0125, .05, 'dark', segs=7, bevel=0)
    # Stowage basket at the rear under the radar (bedrolls, kit bags), grab rails, whip antennas.
    a.box((0, -.262, .075), (.22, .05, .07), 'canvas', bevel=.012)
    for x in (-.11, .11): a.beam((x, -.235, .04), (x, -.29, .11), .005, 'dark')
    a.beam((-.11, -.29, .11), (.11, -.29, .11), .005, 'dark')
    for s in (-1, 1):
        a.beam((s * .148, -.14, .128), (s * .148, .05, .128), .004, 'dark')
        for y in (-.14, .05): a.beam((s * .148, y, .128), (s * .138, y, .118), .004, 'dark')
        a.cyl((s * .108, -.215, top), 'z', .011, .011, .016, 'dark', segs=8, bevel=0)
        a.beam((s * .108, -.215, top + .016), (s * .114, -.225, top + .27), .0024, 'dark')
    # Panel lines on the roof plate and a lifting eye at each corner.
    a.box((0, .045, top + .0085), (.18, .003, .002), 'dark', bevel=0)
    for x, y in ((-.12, .15), (.12, .15), (-.11, -.20), (.11, -.20)):
        a.cyl((x, y, top), 'z', .008, .008, .01, 'steel', segs=8, bevel=0)
    save(a, ground_ao=None)

def air_defense_guns(name):
    """aircombat 2026-12-28 (user: "All AA should launch small missiles"): the mount's two four-round missile launch boxes
    (the twin 35 mm guns before), elevating together about the trunnion axis (origin; the boxes along +y): each box outside
    the turret cheek on an arm from its trunnion stub, ribbed, with a dark front face of four tube mouths and their
    frangible covers (the muzzle face at AD_MUZZLE_Y, where the missiles leave) and an umbilical into the turret."""
    a = Asset(name)
    for s in (-1, 1):
        x = s * AD_GUN_X
        a.cyl((s * .176, 0, 0), (s, 0, 0), .028, .028, .006, 'dark', segs=12, bevel=0)                        # trunnion stub
        a.box((s * .180, .0, 0), (.022, .07, .052), 'dark', bevel=.004)                                    # arm
        a.box((x, .10, 0), (.074, .42, .094), 'paint', bevel=.008)                                         # the box, y -.11 .. .31
        for y in (-.06, .06, .18): a.box((x, y, 0), (.080, .012, .100), 'edge', bevel=.002)                 # stiffening ribs
        a.box((x, .313, 0), (.066, .006, .086), 'dark', bevel=0)                                           # front face
        for dx in (-.0175, .0175):
            for dz in (-.0215, .0215):
                a.cyl((x + dx, .312, dz), 'y', .0145, .0145, .006, 'edge', segs=10, bevel=0)               # tube mouth rim
                a.cyl((x + dx, .316, dz), 'y', .0115, .0115, .002, 'polymer', segs=10, bevel=0)            # cover
        a.box((x, -.113, 0), (.068, .006, .088), 'dark', bevel=0)                                          # rear blast cap
        a.box((x, .10, s * 0 + .050), (.030, .30, .006), 'edge', bevel=.001)                                # top rail
        a.beam((s * .168, -.04, .028), (x - s * .03, -.07, .044), .008, 'dark', segs=6)                    # umbilical
    save(a, ground_ao=None)

def air_defense_radar(name):
    """The search radar antenna about its turntable (origin on the pedestal): a curved slatted reflector tilted to the
    sky, its feed horn on an arm in front and an IFF interrogator bar along the top. The client spins it about z."""
    a = Asset(name)
    a.cyl((0, 0, 0), 'z', .034, .03, .02, 'dark', segs=12, bevel=0)
    a.box((0, 0, .04), (.05, .036, .04), 'edge', bevel=.004)
    p = Asset('_ad_radar')
    W, n = .34, 9
    for i in range(n):
        x = (i + .5) / n * W - W / 2
        p.box((x, .55 * x * x, 0), (W / n + .003, .012, .094), 'edge', bevel=0)
    for z in (-.05, .05): p.box((0, .012, z), (W * .97, .02, .008), 'dark', bevel=0)                  # rim
    p.box((0, -.012, 0), (W * .6, .008, .03), 'dark', bevel=0)                                          # back frame
    for s in (-1, 1): p.beam((0, -.012, -.02), (s * .15, .006, -.04), .004, 'dark')
    p.beam((0, .006, -.045), (0, .085, -.012), .0045, 'dark')                                           # feed arm and horn
    p.box((0, .09, -.008), (.03, .016, .02), 'dark', bevel=.002)
    p.box((0, .004, .066), (.26, .01, .018), 'dark', bevel=.002)                                        # IFF bar
    p.box((0, .004, .057), (.03, .01, .012), 'dark', bevel=0)
    a.merge(p, Matrix.Translation((0, 0, .095)) @ Matrix.Rotation(math.radians(16), 4, 'X'))
    save(a, ground_ao=None)

# 2026-12-19 (feedback follow-up): the technical, a civilian single-cab pickup with a heavy machine gun on a pintle in the
# bed, at true scale (WorldScale.Vehicle: 1 model unit = 5.875 m): 5.3 m long (y +-.45), 1.9 m wide (x +-.16), 1.8 m to the
# cab roof (.31), wheelbase 3.1 m. The wheels are drawn by the client (the shared 'Wheel' at TECH_WHEEL_SCALE, centred at
# x +-TECH_TRACK, y TECH_AXLES, z TECH_WHEEL_Z); the gun mount 'TechnicalMount' (pintle, gun and the standing gunner)
# turns about the vertical axis through its origin, which the client places on the bed floor at TECH_MOUNT.
# Keep these in step with UnitRenderer (TechTrack, TechAxleRear/Front, TechWheelY, TechWheelScale, TechMount) and the
# muzzle in GameBootstrap.Presentation.WeaponMuzzle.
TECH_TRACK, TECH_AXLES, TECH_WHEEL_Z, TECH_WHEEL_SCALE = .138, (-.245, .29), .066, .62
TECH_MOUNT, TECH_GUN_Z, TECH_MUZZLE_Y = (0, -.27, .15), .225, .265

def _tech_body(a):
    R, wz = .079, TECH_WHEEL_Z
    rear, front = TECH_AXLES
    low = .07
    # Lower body (the tub): flat top at the bed floor (.15), wheel arches cut through it.
    side = [(-.448, low + .008), (-.452, .15), (.44, .15), (.452, .132), (.456, .095), (.446, low)]
    side += _arch(front, wz, R, low) + _arch(rear, wz, R, low)
    a.prism(side, 'x', -.158, .158, 'sheet', bevel=.008)
    a.box((0, .02, .075), (.20, .74, .03), 'dark', bevel=.003)                                    # chassis rails under the tub
    for y in (front, rear): a.cyl((-.12, y, wz), 'x', .014, .014, .24, 'dark', segs=8, bevel=0)  # axles
    # Front clip: the bonnet sloping down to the grille.
    a.prism([(.195, .148), (.195, .21), (.36, .207), (.43, .199), (.452, .183), (.456, .148)], 'x', -.152, .152, 'sheet', bevel=.008)
    a.box((0, .30, .211), (.006, .20, .004), 'edge', bevel=0)                                     # bonnet crease
    # Single cab: raked windscreen, flat roof, upright back.
    a.prism([(-.075, .148), (-.078, .298), (-.062, .312), (.10, .312), (.125, .305), (.205, .212), (.21, .148)], 'x', -.150, .150, 'sheet', bevel=.009)
    d = (Vector((.125, .305)) - Vector((.205, .212))).normalized(); nrm = Vector((d.y, -d.x)) * .004
    p0 = Vector((.205, .212)) + d * .012; p1 = Vector((.205, .212)) + d * .112
    a.prism([tuple(p0), tuple(p1), tuple(p1 - nrm), tuple(p0 - nrm)], 'x', -.135, .135, 'glass', bevel=0)
    a.box((0, -.0785, .262), (.21, .004, .052), 'glass', bevel=0)                                 # rear window
    for s in (-1, 1):
        a.box((s * .1505, .032, .262), (.004, .158, .062), 'glass', bevel=0)                      # door window
        a.box((s * .1515, .113, .262), (.004, .006, .066), 'sheet', bevel=0)                       # A-pillar frame edge
        a.box((s * .1585, .118, .19), (.002, .003, .08), 'dark', bevel=0)                         # door shut lines
        a.box((s * .1585, -.062, .19), (.002, .003, .08), 'dark', bevel=0)
        a.box((s * .159, -.035, .205), (.003, .022, .006), 'steel', bevel=0)                      # door handle
        a.beam((s * .148, .165, .232), (s * .186, .172, .238), .004, 'dark')                     # mirror arm and mirror
        a.box((s * .19, .172, .245), (.008, .022, .032), 'dark', bevel=.002)
        a.box((s * .159, .03, .078), (.008, .26, .012), 'dark', bevel=.002)                       # side step
        # Fender flares over both wheels, proud of the body.
        for y in (front, rear):
            outer = _arch(y, wz, R + .011, low - .004)
            inner = list(reversed(_arch(y, wz, R, low - .004)))
            a.prism(outer + inner, 'x', min(s * .154, s * .171), max(s * .154, s * .171), 'edge', bevel=.002)
        # Lights: headlights in dark surrounds, tail lights on the bed corners.
        a.box((s * .112, .452, .182), (.062, .01, .03), 'dark', bevel=.002)
        a.box((s * .112, .456, .182), (.05, .004, .022), 'lamp', bevel=0)
        a.box((s * .148, -.451, .195), (.014, .006, .048), 'tail', bevel=0)
    # Grille, bumpers and a welded bull bar.
    a.box((0, .455, .17), (.15, .006, .045), 'grille', bevel=0)
    for k in range(3): a.box((0, .4585, .155 + k * .015), (.15, .002, .004), 'steel', bevel=0)
    a.box((0, .463, .105), (.33, .022, .04), 'steel', bevel=.004)
    a.box((0, -.459, .098), (.31, .02, .03), 'steel', bevel=.004)
    a.box((0, -.472, .088), (.03, .03, .012), 'dark', bevel=.002)                                 # tow hitch
    for x in (-.09, .09): a.beam((x, .472, .085), (x, .478, .215), .007, 'dark')
    a.beam((-.09, .478, .215), (.09, .478, .215), .007, 'dark')
    a.beam((-.09, .476, .15), (.09, .476, .15), .006, 'dark')
    # Bed: headboard, side walls with capped rails, tailgate, a ribbed floor.
    a.box((0, -.088, .19), (.30, .012, .08), 'sheet', bevel=.003)
    for s in (-1, 1):
        a.prism([(-.448, .148), (-.448, .228), (-.083, .228), (-.083, .148)], 'x', min(s * .146, s * .158), max(s * .146, s * .158), 'sheet', bevel=.003)
        a.box((s * .152, -.266, .229), (.016, .366, .007), 'edge', bevel=.002)
    a.box((0, -.446, .19), (.30, .012, .08), 'sheet', bevel=.003)
    a.box((0, -.4535, .214), (.05, .003, .008), 'dark', bevel=0)                                  # tailgate latch
    for k in range(7): a.box(((k - 3) * .04, -.266, .1525), (.012, .35, .004), 'edge', bevel=0)
    # Sport bar behind the cab with two spot lamps; a whip antenna on the cab corner.
    for s in (-1, 1):
        a.beam((s * .138, -.097, .226), (s * .128, -.097, .335), .007, 'dark')
        a.beam((s * .128, -.097, .335), (s * .14, -.16, .226), .006, 'dark')
        a.cyl((s * .07, -.093, .345), 'y', .014, .016, .02, 'dark', segs=10)
        a.cyl((s * .07, -.083, .345), 'y', .012, .012, .003, 'lamp', segs=10, bevel=0)
    a.beam((-.128, -.097, .335), (.128, -.097, .335), .007, 'dark')
    a.cyl((.135, -.07, .298), 'z', .008, .008, .014, 'dark', segs=8)
    a.beam((.135, -.07, .312), (.14, -.078, .56), .0025, 'dark')
    # Cargo: ammunition boxes against the headboard, jerry cans and the spare tyre at the tailgate.
    for i, x in enumerate((-.10, -.045)):
        a.box((x, -.125, .175 + (i == 1) * .0), (.05, .06, .045), 'jerry', bevel=.004)
        a.box((x, -.125, .199), (.052, .062, .004), 'dark', bevel=0)
    a.box((-.10, -.125, .2235), (.05, .06, .045), 'jerry', bevel=.004)
    for x in (.085, .125): a.box((x, -.405, .195), (.035, .062, .085), 'jerry', bevel=.004)
    a.lathe([(.035, -.016), (.06, -.016), (.066, -.008), (.066, .008), (.06, .016), (.035, .016)], 'z', 'rubber', segs=16, center=(-.085, -.39, .168))
    a.lathe([(0, -.012), (.036, -.012), (.036, .012), (0, .012)], 'z', 'steel', segs=10, center=(-.085, -.39, .168))
    # The driver behind the windscreen (head and shoulders show through the tinted glass) and his wheel.
    a.ellipsoid((-.065, .03, .225), (.042, .032, .052), 'cloth', segs=10, rings=6)
    a.ellipsoid((-.065, .035, .283), (.022, .022, .026), 'skin', segs=8, rings=5)
    a.ellipsoid((-.065, .032, .298), (.026, .027, .016), 'cloth2', segs=8, rings=5)
    a.cyl((-.065, .12, .245), (0, -.6, 1), .026, .026, .006, 'dark', segs=12, bevel=0)
    return a

def technical(name):
    a = Asset(name)
    _tech_body(a)
    save(a, ground_ao=.07)

def technical_mount(name):
    """The bed's weapon: a pintle post bolted to the floor, a 12.7 mm heavy machine gun (finned barrel, muzzle brake,
    ammunition box, spade grips) and the gunner standing behind it. Origin = the post's foot on the bed floor
    (TECH_MOUNT); the gun points along +Y with its muzzle at (0, TECH_MUZZLE_Y, TECH_GUN_Z)."""
    a = Asset(name)
    g = TECH_GUN_Z
    a.cyl((0, 0, 0), 'z', .032, .03, .01, 'dark', segs=12)
    a.cyl((0, 0, .01), 'z', .013, .011, g - .03, 'dark', segs=10)
    a.box((0, 0, g - .022), (.044, .03, .016), 'dark', bevel=.003)                               # cradle yoke
    a.box((0, .005, g), (.036, .12, .042), 'dark', bevel=.004)                                    # receiver
    a.box((0, .015, g + .024), (.03, .07, .008), 'steel', bevel=.002)                             # feed cover
    a.cyl((0, .065, g), 'y', .009, .009, .17, 'dark', segs=8)                                     # barrel
    for k in range(5): a.cyl((0, .075 + k * .016, g), 'y', .0145, .0145, .007, 'dark', segs=10, bevel=0)   # cooling fins
    a.cyl((0, .235, g), 'y', .0125, .011, TECH_MUZZLE_Y - .235, 'dark', segs=10)                  # muzzle brake
    a.box((-.036, .02, g - .008), (.03, .05, .038), 'jerry', bevel=.003)                          # ammunition box
    a.beam((-.024, .04, g + .008), (-.012, .03, g + .016), .004, 'steel')                         # belt into the feed
    for x in (-.013, .013): a.beam((x, -.055, g), (x, -.078, g - .004), .005, 'dark')            # spade grips
    a.beam((0, .08, g + .016), (0, .08, g + .03), .003, 'dark')                                   # front sight post
    # The gunner, standing in the bed behind the gun (the bed walls hide him below the thighs).
    y = -.105
    for s in (-1, 1):
        a.limb((s * .024, y - .004, .0), (s * .022, y, .085), .015, .017, 'cloth', segs=7)
        a.limb((s * .022, y, .085), (s * .025, y + .004, .158), .017, .02, 'cloth', segs=7)
    a.ellipsoid((0, y, .2), (.046, .032, .062), 'cloth', segs=10, rings=6)
    a.box((0, y + .02, .2), (.07, .03, .06), 'webbing', bevel=.006)
    a.ellipsoid((0, y + .004, .285), (.024, .024, .028), 'skin', segs=8, rings=5)
    a.ellipsoid((0, y, .302), (.029, .031, .02), 'cloth2', segs=10, rings=5)                     # shemagh / cap
    for s in (-1, 1):
        a.limb((s * .045, y + .002, .245), (s * .03, y + .05, .21), .013, .012, 'cloth', segs=6)
        a.limb((s * .03, y + .05, .21), (s * .013, -.07, g), .012, .011, 'cloth', segs=6)
    save(a)

# R30/R39 (2026-12-18, user: missile truck -> "a HIMARS-style launcher", and the rocket truck was the wrong size next to the
# other vehicles): a 6x6 launcher truck at true scale (WorldScale.Vehicle: 1 model unit = 5.9 m): ~7 m long, ~2.4 m wide,
# ~3 m tall, an armoured forward-control cab over the front axle, a tandem rear bogie and the launcher module behind it.
# The pod is its own model (himars_pod) hinged at HIMARS_HINGE at the back of the cradle; UnitRenderer.Launcher draws the
# stabiliser jacks out of the four housings and raises the pod. Keep HIMARS_* in step with UnitRenderer.Launcher.cs
# (PodHinge, PodMuzzle, JackSpots) and UnitRenderer.AddVehicle (LauncherAxles, LauncherTrack).
HIMARS_TRACK, HIMARS_AXLES, HIMARS_HINGE = .185, (-.47, -.25, .40), (0, -.55, .29)
HIMARS_JACKS = ((-.21, -.56), (.21, -.56), (-.21, .14), (.21, .14))

def himars_truck(name):
    a = Asset(name)
    # Ladder frame, rear bumper and the front bumper / tow hooks.
    for s in (-1, 1):
        a.box((s * .12, -.03, .14), (.05, 1.14, .05), 'dark', bevel=.003)
        a.box((s * .14, .585, .14), (.04, .02, .04), 'steel', bevel=.003)              # tow hooks
    a.box((0, -.60, .145), (.40, .02, .045), 'dark', bevel=.003)
    a.box((0, .575, .16), (.40, .03, .05), 'dark', bevel=.004)
    # Armoured forward-control cab (LSAC): flat sides, sloped windscreen and a short nose over the front axle.
    a.prism([(.24, .23), (.24, .52), (.46, .52), (.555, .42), (.57, .23)], 'x', -.20, .20, 'sheet', bevel=.012)
    a.prism([(.465, .51), (.548, .425), (.551, .428), (.468, .513)], 'x', -.17, .17, 'glass', bevel=0)
    a.box((0, .515, .335), (.004, .035, .19), 'sheet', bevel=0)                         # windscreen centre pillar
    a.box((0, .515, .20), (.30, .07, .07), 'sheet', bevel=.006)                          # lower nose, under the cab
    a.box((0, .552, .20), (.26, .006, .05), 'grille', bevel=0)
    for s in (-1, 1):
        a.box((s * .202, .39, .42), (.004, .11, .07), 'glass', bevel=0)                  # door windows
        a.box((s * .201, .36, .31), (.006, .16, .12), 'sheet', bevel=.003)                # armour door panel
        a.box((s * .16, .555, .235), (.05, .006, .03), 'lamp', bevel=0)
        a.beam((s * .20, .50, .45), (s * .255, .52, .46), .004, 'dark')                  # mirror arms
        a.box((s * .26, .52, .44), (.006, .03, .06), 'dark', bevel=0)
        a.box((s * .215, .30, .20), (.03, .12, .02), 'dark', bevel=.002)                 # boarding step
        a.box((s * .19, .40, .235), (.11, .25, .012), 'sheet', bevel=.003)               # front fender
        a.box((s * .19, -.36, .225), (.11, .44, .012), 'sheet', bevel=.003)              # tandem fender
    a.cyl((-.08, .36, .52), 'z', .05, .05, .016, 'dark', segs=16)                        # roof hatch
    a.box((.09, .33, .53), (.10, .08, .02), 'dark', bevel=.003)                          # roof stowage
    a.cyl((.17, .215, .24), 'z', .018, .016, .31, 'dark', segs=10)                       # exhaust stack behind the cab
    a.cyl((-.17, .215, .24), 'z', .03, .03, .26, 'steel', segs=12)                       # air intake
    # Fuel tank and battery box between the axles.
    a.cyl((-.205, -.08, .17), 'y', .04, .04, .17, 'steel', segs=14)
    a.box((.205, .00, .17), (.04, .14, .07), 'sheet', bevel=.004)
    # Launcher module: deck, turntable, cradle and the pod's hinge brackets, the elevation ram and the travel rest.
    a.box((0, -.21, .235), (.40, .78, .03), 'sheet', bevel=.004)
    a.cyl((0, -.30, .25), 'z', .15, .15, .025, 'steel', segs=24)
    a.box((0, -.30, .27), (.34, .52, .03), 'dark', bevel=.004)
    for s in (-1, 1):
        a.box((s * .16, -.55, .275), (.04, .06, .05), 'dark', bevel=.004)               # hinge brackets
        a.box((s * .19, -.30, .28), (.02, .44, .05), 'sheet', bevel=.003)                # cradle side rails
        a.box((s * .17, -.603, .19), (.05, .006, .02), 'tail', bevel=0)
    a.cyl((0, -.30, .27), 'z', .04, .04, .04, 'steel', segs=12)                          # elevation ram mount
    a.box((0, .12, .27), (.24, .04, .05), 'dark', bevel=.003)                            # travel rest under the pod's nose
    # Stabiliser housings (the client lowers the jacks from these).
    for x, y in HIMARS_JACKS: a.box((x, y, .19), (.05, .05, .07), 'steel', bevel=.004)
    save(a, ground_ao=.075)

def himars_pod(name):
    # The launch pod container about its hinge (origin; on the chassis at HIMARS_HINGE): a six-cell box along +Y with
    # the cell caps at the front (+Y), banded with stiffeners; UnitRenderer raises it about X to fire.
    a = Asset(name)
    a.box((0, .36, .085), (.30, .72, .17), 'edge', bevel=.008)
    for k in range(4): a.box((0, .07 + k * .19, .085), (.312, .022, .178), 'dark', bevel=.003)
    a.box((0, .722, .085), (.27, .006, .145), 'dark', bevel=0)
    for i in range(6):
        a.cyl(((i % 3 - 1) * .085, .72, .05 + i // 3 * .07), 'y', .032, .032, .012, 'paint', segs=12)
    a.box((0, -.004, .085), (.28, .008, .15), 'dark', bevel=0)
    for s in (-1, 1): a.box((s * .10, .36, .174), (.03, .05, .012), 'steel', bevel=.002)  # hoisting lugs
    a.cyl((0, .22, -.01), 'z', .03, .03, .02, 'steel', segs=10)                          # elevation ram eye
    save(a, ground_ao=None)

def rocket_pod(name):
    # The missile battery's launch pod about its hinge (origin; on the chassis at (0, -.46, .20)): eight tubes
    # along +Y with their caps at the front; UnitRenderer raises it about X to fire.
    a = Asset(name)
    a.box((0, .26, .07), (.46, .52, .14), 'edge', bevel=.008)
    for i in range(8):
        a.cyl(((i % 4 - 1.5) * .10, -.01, .09 + i // 4 * .068), 'y', .035, .035, .56, 'dark', segs=12)
        a.cyl(((i % 4 - 1.5) * .10, .555, .09 + i // 4 * .068), 'y', .025, .02, .01, 'paint', segs=12)
    a.box((0, .26, .145), (.44, .50, .008), 'paint', bevel=.002)
    a.cyl((0, .16, 0), 'z', .03, .03, .02, 'steel', segs=10)                       # elevation ram eye
    save(a, ground_ao=None)

# ======================================================================= aircraft
def fighter(name, bomber=False):
    a = Asset(name)
    if bomber:
        # Blended flying wing: sawtooth trailing edge, low cockpit hump, buried intakes.
        plan = [(0, .62), (.78, -.12), (.80, -.20), (.60, -.15), (.42, -.32), (.22, -.18), (0, -.36),
                (-.22, -.18), (-.42, -.32), (-.60, -.15), (-.80, -.20), (-.78, -.12)]
        a.prism(plan, 'z', -.03, .02, 'paint', bevel=.012)
        a.prism([(0, .55), (.20, .05), (.13, -.25), (0, -.30), (-.13, -.25), (-.20, .05)], 'z', .02, .09, 'paint', bevel=.02, inset=(.7, .85))
        a.box((0, .33, .10), (.10, .10, .03), 'glass', bevel=.01, taper=(.7, .6))
        for s in (-1, 1):
            a.box((s * .14, .05, .11), (.10, .14, .03), 'dark', bevel=.008, taper=(.8, .7))
            a.box((s * .14, -.26, .04), (.12, .04, .02), 'grille', bevel=.004)
        save(a)
        return
    # Fuselage: lofted rings from radome to nozzle.
    rings = [(.0, .64), (.035, .58), (.06, .48), (.075, .35), (.085, .20), (.09, .05), (.09, -.20), (.085, -.38), (.07, -.50), (.065, -.56)]
    a.lathe([(r, y) for (r, y) in rings], 'y', 'paint', segs=16)
    a.lathe([(.062, -.50), (.07, -.57), (.055, -.60), (.04, -.58)], 'y', 'dark', segs=16)            # nozzle petals
    # Bubble canopy.
    a.lathe([(0, .44), (.04, .40), (.052, .30), (.05, .20), (.03, .12), (0, .10)], 'y', 'glass', segs=14, center=(0, 0, .065))
    # Chin intake.
    a.box((0, .16, -.085), (.11, .20, .07), 'paint', bevel=.012, taper=(.9, 1))
    a.box((0, .262, -.085), (.09, .006, .05), 'grille', bevel=0)
    for s in (-1, 1):
        # Cropped delta wing with leading-edge extension, missile rails, wingtip missiles.
        a.prism([(s * .08, .30), (s * .52, -.18), (s * .53, -.30), (s * .08, -.32)], 'z', -.012, .008, 'paint', bevel=.004)
        a.cyl((s * .535, .02, -.002), 'y', .012, .012, .30, 'edge', segs=8)
        a.cyl((s * .535, .32, -.002), 'y', .012, .001, .05, 'dark', segs=8)
        for k, x in enumerate((.22, .36)):
            a.box((s * x, -.08, -.03), (.008, .14, .02), 'dark', bevel=0)
            a.cyl((s * x, -.20, -.05), 'y', .016, .016, .26, 'edge', segs=8)
            a.cyl((s * x, .06, -.05), 'y', .016, .001, .05, 'dark', segs=8)
        # All-moving tailplanes.
        a.prism([(s * .07, -.38), (s * .27, -.52), (s * .27, -.58), (s * .07, -.56)], 'z', -.008, .006, 'paint', bevel=.003)
    # Fin with rudder line and antenna fairing.
    a.prism([(-.32, .07), (-.56, .07), (-.58, .24), (-.48, .24)], 'x', -.006, .006, 'paint', bevel=.003)
    a.box((0, -.52, .17), (.014, .06, .004), 'dark', bevel=0)
    save(a)

def bomber(name, detail=0):
    """Stealth bomber (2026-12-12 remodel; the old one was a 420-triangle slab). The same blended flying-wing plan
    (nose +Y .62, span +-.8, sawtooth trailing edge), now with a raised centre body, two engine nacelle humps
    with intake lips and recessed exhaust troughs, split elevons and panel plates in a second tone, a faceted
    windscreen and wingtip lights. detail 1 drops the small parts and bevels, detail 2 keeps the plan and the hump."""
    a = Asset(name)
    bev = (lambda b: b) if detail == 0 else (lambda b: 0)
    plan = [(0, .62), (.78, -.12), (.80, -.20), (.60, -.15), (.42, -.32), (.22, -.18), (0, -.36),
            (-.22, -.18), (-.42, -.32), (-.60, -.15), (-.80, -.20), (-.78, -.12)]
    a.prism(plan, 'z', -.03, .015, 'paint', bevel=bev(.01))
    # centre body: a broad low hump blending into the wing, then the cockpit ridge on it
    a.prism([(0, .56), (.24, .08), (.17, -.24), (0, -.30), (-.17, -.24), (-.24, .08)], 'z', .015, .07, 'paint', bevel=bev(.02), inset=(.72, .86))
    if detail == 2:
        save(a, ao_radius=.05, ao_rays=6)
        return
    a.prism([(0, .46), (.09, .30), (.07, .14), (-.07, .14), (-.09, .30)], 'z', .07, .1, 'paint', bevel=bev(.012), inset=(.7, .8))
    # faceted windscreen: two raked glass panes and a dark frame between them
    for s in (-1, 1):
        a.prism([(0, .42), (s * .075, .31), (s * .05, .24), (0, .27)], 'z', .098, .104, 'glass', bevel=0)
    a.box((0, .33, .104), (.008, .16, .004), 'dark', bevel=0)
    for s in (-1, 1):
        # engine nacelle hump over each intake, intake lip in front, exhaust trough behind (heat-shield plate)
        a.prism([(s * .1, .14), (s * .25, .1), (s * .27, -.18), (s * .12, -.2)], 'z', .015, .06, 'paint', bevel=bev(.015), inset=(.75, .85))
        a.prism([(s * .13, .155), (s * .24, .118), (s * .235, .095), (s * .135, .13)], 'z', .035, .062, 'dark', bevel=0)
        a.prism([(s * .13, -.2), (s * .26, -.19), (s * .25, -.28), (s * .14, -.29)], 'z', .012, .02, 'dark', bevel=0)
        a.prism([(s * .145, -.21), (s * .245, -.2), (s * .24, -.26), (s * .15, -.27)], 'z', .02, .024, 'steel', bevel=0)
        # split elevons and outboard drag rudders along the sawtooth trailing edge, a shade darker than the skin
        a.prism([(s * .43, -.3), (s * .58, -.155), (s * .6, -.135), (s * .45, -.275)], 'z', .012, .019, 'edge', bevel=0)
        a.prism([(s * .62, -.145), (s * .78, -.19), (s * .78, -.165), (s * .63, -.125)], 'z', .012, .019, 'edge', bevel=0)
        a.prism([(s * .24, -.19), (s * .4, -.3), (s * .42, -.28), (s * .26, -.17)], 'z', .012, .019, 'edge', bevel=0)
        if detail == 0:
            # wing panels (second tone), wingtip navigation lights, upper fuel-door and antenna details
            a.prism([(s * .32, .2), (s * .6, -.02), (s * .55, -.06), (s * .3, .14)], 'z', .012, .017, 'edge', bevel=0)
            a.box((s * .79, -.16, .0), (.012, .03, .01), 'tail' if s < 0 else 'glass', bevel=0)
            a.box((s * .05, .18, .1), (.02, .03, .004), 'dark', bevel=0)
            a.box((s * .2, -.05, .062), (.03, .05, .004), 'edge', bevel=0)
    if detail == 0:
        a.box((0, -.12, .072), (.006, .08, .012), 'dark', bevel=0)     # dorsal antenna blade
        a.box((0, -.05, -.034), (.16, .22, .006), 'edge', bevel=0)     # bomb-bay doors (seen banking)
    save(a, ao_radius=.06, ao_rays=12 if detail == 0 else 6)

# ---------------------------------------------------------------- the Fighter Jet (2026-12-19 remodel, art lane fb/jet)
# Model frame (Blender): nose +Y, up +Z, x to starboard; 1 model unit = 14.3 m (the Warthog's true scale, drawn at .48).
# The upgrade kit (UnitRenderer.UpgradeKit.cs, Kind.Jet) hangs the Missile Racks rounds on the empty stations named in
# JET_KIT_STATIONS: keep the two in step.
JET_KIT_STATIONS = ((.046, -.10, -.074), (.25, -.15, -.034), (.37, -.19, -.028))   # (x, y, z) per side: belly, mid wing, outer wing


def _jet_ring(y, w, zt, zb, n=2.0, zc=0.0, chine=0.0, m=24, x0=0.0):
    """A closed fuselage section at station y: a superellipse of half-width w, zt above and zb below the centre zc,
    exponent n (2 round, higher boxier). chine pulls the mid-height sides out into a soft edge (0..1)."""
    pts = []
    for k in range(m):
        t = math.tau * k / m
        c, s_ = math.cos(t), math.sin(t)
        x = w * math.copysign(abs(c) ** (2 / n), c)
        if chine: x *= 1 + chine * .18 * (1 - abs(s_)) ** 6
        z = (zt if s_ > 0 else zb) * math.copysign(abs(s_) ** (2 / n), s_)
        pts.append(Vector((x0 + x, y, zc + z)))
    return pts


def _jet_surface(a, stations, key, span_axis='x', n=5, cap=True):
    """A tapered lifting surface lofted through aerofoil sections. stations: (span position, leading-edge y,
    trailing-edge y, height, thickness ratio). span_axis 'x' (wings, tailplanes: the height is z) or 'z' (fins: the
    height is x, the section stands upright)."""
    rings = []
    for sp, le, te, h, th in stations:
        ch = le - te; yc = (le + te) * .5
        ring = []
        for px, pz in aerofoil(ch, th, n):
            pz = math.copysign(max(abs(pz), .0022), pz) if abs(pz) > 1e-6 else pz
            ring.append(Vector((sp, yc + px, h + pz)) if span_axis == 'x' else Vector((h + pz, yc + px, sp)))
        rings.append(ring)
    return _loft(a, rings, key, cap, cap, closed=True)


def _jet_intake(x_in, x_ot, x_ob, zt, zb, y, rake=0.0, ch=.008):
    """A caret intake/duct section (a trapezoid, the outer wall leaning in toward the bottom, chamfered corners); rake
    moves the top edge forward (the raked mouth)."""
    def Y(z): return y + rake * (z - zb) / (zt - zb)
    return [Vector((x_in, Y(zt - ch), zt - ch)), Vector((x_in + ch, Y(zt), zt)), Vector((x_ot - ch, Y(zt), zt)),
            Vector((x_ot, Y(zt - ch), zt - ch)), Vector((x_ob, Y(zb + ch), zb + ch)), Vector((x_ob - ch, Y(zb), zb)),
            Vector((x_in + ch, Y(zb), zb)), Vector((x_in, Y(zb + ch), zb + ch))]


def _jet_inset(ring, k):
    cx = sum(p.x for p in ring) / len(ring); cz = sum(p.z for p in ring) / len(ring)
    return [Vector((cx + (p.x - cx) * k, p.y, cz + (p.z - cz) * k)) for p in ring]


def _jet_aam(a, x, y, z, length=.27, r=.0095, segs=8):
    """An air-to-air missile centred at (x, y, z), nose +Y: light-grey body, ogive nose with a dark seeker window,
    and cruciform tail fins."""
    y0 = y - length * .5
    a.cyl((x, y0, z), 'y', r, r, length * .82, 'stores', segs=segs, bevel=0)
    a.lathe([(r, y0 + length * .82), (r * .82, y0 + length * .90), (r * .45, y0 + length * .97), (0, y0 + length)], 'y', 'stores', segs=segs)
    a.lathe([(r * .5, y0 + length * .96), (r * .2, y0 + length * .995), (0, y0 + length * 1.002)], 'y', 'dark', segs=segs)
    a.box((x, y0 + length * .07, z), (r * 5.2, length * .11, .0025), 'stores', bevel=0, taper=None)
    a.box((x, y0 + length * .07, z), (.0025, length * .11, r * 5.2), 'stores', bevel=0)
    a.cyl((x, y0 + length * .74, z), 'y', r * 1.02, r * 1.02, length * .02, 'dark', segs=segs, bevel=0)   # warhead band


def jet_fighter(name):
    """The Fighter Jet (unit 'jet_fighter', 2026-12-19 remodel): an original twin-engine air-superiority fighter at the
    Warthog's true scale (1 model unit = 14.3 m: 1.33 long = 19 m, .91 span = 13 m with the wingtip rounds).
    An area-ruled lofted fuselage with a drooped, chined radome and a raised bubble canopy on a dorsal spine; caret side
    intakes with lips and splitter gaps under leading-edge root extensions that blend into a shoulder wing (44 deg
    leading edge, aerofoil section, taper and anhedral); twin engine nacelles under a flat beaver tail ending in petalled
    nozzles; twin canted fins and all-moving stabilators; six air-to-air missiles (wingtip rails, two underwing pylons a
    side). Two-tone grey through the atlas (build_atlas_vehicles.py 'Jet'), the team colour on the fin flashes and
    roundels."""
    from mathutils import Matrix
    a = Asset(name)
    # --- fuselage: (y, half width, above, below, exponent, centre z, chine)
    st = [(.700, .0025, .0025, .0025, 2.0, -.017, 0), (.684, .011, .010, .010, 2.0, -.016, 0),
          (.650, .023, .021, .020, 2.1, -.014, .2), (.600, .035, .032, .030, 2.2, -.011, .5),
          (.545, .046, .042, .038, 2.3, -.007, .7), (.485, .055, .050, .045, 2.4, -.004, .8),
          (.420, .062, .055, .050, 2.5, -.002, .7), (.340, .066, .057, .054, 2.6, 0, .5),
          (.260, .068, .058, .056, 2.7, 0, .3), (.170, .070, .058, .058, 2.8, 0, .1),
          (.080, .069, .056, .058, 3.0, 0, 0), (-.020, .078, .052, .056, 3.2, 0, 0),     # waist over the wing root (area rule)
          (-.120, .098, .046, .052, 3.6, 0, 0), (-.240, .108, .040, .046, 4.0, 0, 0),
          (-.360, .106, .036, .042, 4.0, 0, 0), (-.460, .096, .032, .038, 3.6, 0, 0),
          (-.530, .088, .028, .034, 3.2, 0, 0)]
    rings = [_jet_ring(y, w, zt, zb, n, zc, chn) for (y, w, zt, zb, n, zc, chn) in st]
    _loft(a, rings[:6], 'edge', True, False, closed=True)          # radome, a shade darker than the skin
    _loft(a, rings[5:], 'paint', False, True, closed=True)
    a.beam((0, .69, -.017), (0, .728, -.017), .0022, 'dark')       # pitot boom
    a.lathe([(0, .545), (.006, .542), (.007, .534), (0, .530)], 'y', 'optic', segs=8, center=(.016, 0, .036))   # IRST ball
    a.box((.06, .37, .012), (.006, .05, .008), 'dark', bevel=0)     # gun port (starboard)
    # --- raised bubble canopy on the forward fuselage, its windscreen frame and aft hoop, and the dorsal spine behind it
    can = [(.508, .010, .036, .052), (.478, .031, .036, .077), (.440, .042, .040, .094), (.385, .046, .042, .103),
           (.325, .045, .044, .104), (.265, .040, .046, .097), (.215, .028, .048, .085), (.185, .011, .050, .071)]
    canopy_loft(a, can, 'glass')
    canopy_hoop(a, (.445, .042, .040, .094), .010, 'edge')
    canopy_hoop(a, (.226, .032, .047, .089), .008, 'edge')
    spine = [(.240, .036, .040, .086), (.150, .040, .040, .078), (.040, .040, .040, .068), (-.100, .036, .034, .056),
             (-.240, .028, .030, .046), (-.340, .012, .028, .036)]
    canopy_loft(a, spine, 'paint')
    a.box((0, -.02, .068), (.003, .04, .016), 'dark', bevel=0, taper=(1, .5))   # antenna blade on the spine
    for s in (-1, 1):
        # --- caret intake under the leading-edge root extension: raked mouth, lip, splitter gap; the duct runs back
        # into the engine bay
        duct = [(.300, .076, .136, .118, .028, -.050, .03), (.230, .075, .136, .119, .030, -.052, 0),
                (.120, .074, .132, .118, .032, -.054, 0), (.000, .074, .126, .116, .032, -.054, 0),
                (-.110, .074, .118, .110, .028, -.050, 0), (-.200, .074, .110, .104, .024, -.044, 0)]
        drings = []
        for (y, xi, xt, xb, zt, zb, rk) in duct:
            r = _jet_intake(xi, xt, xb, zt, zb, y, rk)
            drings.append([Vector((p.x * s, p.y, p.z)) for p in r])
        _loft(a, drings, 'paint', False, True)
        mouth = drings[0]
        inner = _jet_inset(mouth, .78)
        _loft(a, [mouth, inner], 'edge', False, False, closed=True)                 # the intake lip
        deep = [Vector((p.x, p.y - .045, p.z)) for p in _jet_inset(mouth, .72)]
        _loft(a, [inner, deep], 'dark', False, True, closed=True)                  # the dark duct beyond it
        a.box((s * .0715, .262, -.012), (.006, .07, .06), 'dark', bevel=0)        # splitter-plate diverter in the gap
        # leading-edge root extension: from over the intake forward of the mouth to the wing leading edge
        a.prism([(s * .066, .455), (s * .080, .410), (s * .108, .320), (s * .136, .225), (s * .158, .130),
                 (s * .158, .040), (s * .066, .040)], 'z', .022, .034, 'paint', bevel=.003, inset=(.92, .97))
        # --- shoulder wing: 44 deg leading edge, aerofoil section tapering to the tip, slight anhedral
        _jet_surface(a, [(s * .070, .180, -.360, .022, .050), (s * .250, .006, -.315, .015, .045),
                         (s * .432, -.170, -.270, .008, .045)], 'paint')
        a.box((s * .436, -.200, .008), (.010, .15, .010), 'polymer', bevel=0)     # wingtip launch rail
        a.box((s * .432, -.168, .008), (.006, .012, .006), 'tail' if s < 0 else 'optic', bevel=0)   # navigation light
        _jet_aam(a, s * .441, -.205, -.004)
        # underwing pylons with a missile each
        for x, y in ((.19, -.110), (.31, -.150)):
            zw = .022 - (x - .07) * .038
            a.box((s * x, y + .01, zw - .016), (.007, .12, .026), 'polymer', bevel=.002, taper=(1, 1.08))
            _jet_aam(a, s * x, y, zw - .040)
        # --- engine nacelles bulging under the flat beaver tail, petalled nozzles, and the tail sting between them
        cx, cz = s * .052, -.006
        a.lathe([(.034, -.06), (.044, -.16), (.047, -.30), (.046, -.44), (.043, -.53)], 'y', 'paint', segs=16, center=(cx, 0, cz))
        def petals(y, r, notch, m=24):
            return [Vector((cx + math.cos(math.tau * k / m) * r * (1 if k % 2 == 0 else notch), y,
                            cz + math.sin(math.tau * k / m) * r * (1 if k % 2 == 0 else notch))) for k in range(m)]
        ringA = petals(-.525, .0445, 1.0); ringB = petals(-.560, .0440, .965); ringC = petals(-.618, .0370, .955)
        _loft(a, [ringA, ringB, ringC], 'steel', False, False, closed=True)
        lip = petals(-.614, .0310, 1.0)
        _loft(a, [ringC, lip], 'dark', False, False, closed=True)
        _loft(a, [lip, petals(-.575, .0290, 1.0)], 'grille', False, True, closed=True)
        a.lathe([(.0455, -.522), (.0462, -.530), (.0455, -.538)], 'y', 'dark', segs=16, center=(cx, 0, cz))   # nozzle seam ring
        # --- all-moving stabilator on a pivot fairing
        _jet_surface(a, [(s * .090, -.400, -.600, -.006, .045), (s * .262, -.548, -.624, -.014, .045)], 'paint')
        # --- twin fins canted out 20 deg, with a rudder line, an aerial fairing at the tip and the tail light
        fin = Asset(name + '_fin')
        _jet_surface(fin, [(.0, -.255, -.545, 0, .050), (.235, -.468, -.585, 0, .045)], 'paint', span_axis='z')
        fin.box((0, -.585, .228), (.012, .045, .014), 'dark', bevel=0)                    # fin-tip fairing
        fin.box((0, -.610, .226), (.008, .008, .008), 'tail' if s < 0 else 'lamp', bevel=0)
        a.merge(fin, Matrix.Translation((s * .074, 0, .034)) @ Matrix.Rotation(s * math.radians(20), 4, 'Y'))
        # ventral strakes under the nacelles
        a.prism([(-.30, -.040), (-.50, -.040), (-.52, -.068), (-.40, -.068)], 'x', s * .098 - .003, s * .098 + .003, 'paint', bevel=0)
    # beaver tail between the nozzles, with the brake-chute fairing
    a.prism([(-.06, -.50), (.06, -.50), (.035, -.60), (-.035, -.60)], 'z', -.010, .010, 'paint', bevel=.004, inset=(.9, .96))
    save(a)


def warthog(name):
    """The Warthog ground-attack jet (unit 'fighter'; air lane 2026-12-23 redesign, the old one read as a round blimp):
    true proportions at 1 model unit = 14.3 m (1.17 long = 16.7 m with the gun, 1.22 span = 17.5 m). A slab-sided
    lofted fuselage with a round nose and the GAU-8 muzzle under it, the bubble canopy well forward on a raised cockpit,
    a straight, thick, low wing (aerofoil section, outer panels with dihedral and drooped tips) carrying the main-gear
    fairings, the two engine nacelles high on short pylons over the rear fuselage, a straight tailplane with the twin
    fins at its tips, and three stores a side (a bomb, a missile, a rocket pod). Matte grey through the atlas."""
    from mathutils import Matrix
    a = Asset(name)
    st = [(.570, .004, .004, .004, 2.0, -.020, 0), (.556, .020, .020, .020, 2.0, -.018, 0), (.530, .034, .034, .034, 2.2, -.013, 0),
          (.485, .045, .047, .043, 2.4, -.007, 0), (.425, .051, .054, .049, 2.6, -.002, 0), (.340, .055, .058, .053, 2.9, 0, 0),
          (.200, .056, .056, .055, 3.2, 0, 0), (.050, .056, .053, .055, 3.4, 0, 0), (-.100, .052, .050, .051, 3.2, .002, 0),
          (-.250, .045, .045, .045, 3.0, .006, 0), (-.380, .036, .039, .035, 2.7, .010, 0), (-.480, .026, .033, .025, 2.4, .013, 0),
          (-.560, .012, .022, .012, 2.2, .016, 0)]
    rings = [_jet_ring(y, w, zt, zb, n, zc, chn, m=16) for (y, w, zt, zb, n, zc, chn) in st]
    _loft(a, rings[:4], 'edge', True, False, closed=True)       # the nose cap a shade darker
    _loft(a, rings[3:], 'paint', False, True, closed=True)
    # the GAU-8: a fairing under the nose and the seven-barrel muzzle cluster just left of the centreline
    a.cyl((-.010, .50, -.030), 'y', .015, .015, .09, 'dark', segs=10)
    for k in range(6):
        ang = k * math.pi / 3
        a.cyl((-.010 + math.cos(ang) * .007, .595, -.030 + math.sin(ang) * .007), 'y', .0028, .0028, .045, 'steel', segs=6)
    # raised cockpit: a bubble canopy with its bow frame and the rear hoop, a short fairing behind it
    can = [(.455, .012, .036, .050), (.430, .030, .036, .078), (.390, .038, .040, .094), (.335, .040, .044, .100),
           (.280, .036, .046, .094), (.245, .022, .048, .080), (.228, .008, .050, .066)]
    canopy_loft(a, can, 'glass')
    canopy_hoop(a, (.392, .038, .040, .094), .008, 'edge')
    canopy_hoop(a, (.300, .038, .045, .097), .006, 'edge')
    canopy_loft(a, [(.250, .030, .040, .074), (.150, .030, .040, .066), (.050, .024, .040, .058), (-.040, .010, .040, .050)], 'paint')
    for s in (-1, 1):
        # the straight wing: inner panel flat, the outer panel with dihedral, a drooped tip
        _jet_surface(a, [(s * .045, .105, -.105, -.032, .17), (s * .300, .092, -.088, -.032, .16)], 'paint', n=3)
        _jet_surface(a, [(s * .300, .092, -.088, -.032, .16), (s * .575, .072, -.068, -.006, .13)], 'paint', n=3)
        _jet_surface(a, [(s * .575, .072, -.068, -.006, .13), (s * .615, .062, -.050, -.018, .10)], 'edge', n=3)
        # main-gear fairing under the wing's leading edge
        a.lathe([(.0, .175), (.020, .160), (.028, .110), (.028, .020), (.020, -.040), (.0, -.070)], 'y', 'paint', segs=12, center=(s * .135, 0, -.058))
        a.cyl((s * .135, .150, -.086), 'x', .016, .016, .014, 'rubber', segs=10)   # the half-exposed main wheel
        # three stores a side on pylons: a bomb inboard, a missile, a rocket pod outboard
        for x, kind in ((.225, 'bomb'), (.330, 'msl'), (.440, 'pod')):
            zw = -.042 + (x - .30) * .09 if x > .30 else -.042
            a.box((s * x, .015, zw - .012), (.008, .08, .016), 'dark', bevel=0)
            if kind == 'bomb':
                a.lathe([(0, .085), (.014, .070), (.019, .030), (.019, -.030), (.012, -.060), (0, -.070)], 'y', 'steel', segs=10, center=(s * x, 0, zw - .040))
            elif kind == 'msl':
                a.cyl((s * x, -.045, zw - .033), 'y', .009, .009, .11, 'edge', segs=8)
                a.lathe([(0, .085), (.009, .065)], 'y', 'dark', segs=8, center=(s * x, 0, zw - .033))
            else:
                a.cyl((s * x, -.055, zw - .036), 'y', .017, .017, .12, 'edge', segs=10)
                a.lathe([(.0, .066), (.015, .066)], 'y', 'dark', segs=10, center=(s * x, 0, zw - .036))
        # engine nacelles high over the rear fuselage on short pylons: dark intake face, exhaust
        cx, cz = s * .100, .088
        a.box((s * .055, -.245, .052), (.050, .11, .028), 'paint', bevel=.006)
        a.lathe([(.034, -.108), (.045, -.125), (.047, -.180), (.046, -.300), (.040, -.385), (.034, -.405)], 'y', 'paint', segs=16, center=(cx, 0, cz))
        a.lathe([(.0, -.110), (.036, -.110)], 'y', 'grille', segs=16, center=(cx, 0, cz))
        a.lathe([(.031, -.395), (.028, -.420)], 'y', 'dark', segs=14, center=(cx, 0, cz))
        a.lathe([(.0, -.412), (.027, -.412)], 'y', 'dark', segs=14, center=(cx, 0, cz))
        # straight tailplane and the twin fins standing at its tips
        _jet_surface(a, [(s * .020, -.445, -.555, .014, .09), (s * .205, -.462, -.552, .014, .08)], 'paint', n=3)
        fin = Asset(name + '_fin')
        _jet_surface(fin, [(-.040, -.420, -.575, 0, .08), (.165, -.455, -.565, 0, .07)], 'paint', span_axis='z', n=3)
        a.merge(fin, Matrix.Translation((s * .207, 0, .014)))
    save(a)


def helicopter(name):
    """The attack helicopter (unit 'helicopter'). aircombat 2026-12-28 (user: "the helicopter model is way too skinny and
    small"): the same tandem-cockpit gunship rebuilt with bulk (the 2026-12-23 one was a pencil, .11 wide on 1.29 long):
    a fuselage ~1.6x wider and ~1.35x deeper with broad slab sides and chines, a heavier nose sensor turret and chin gun,
    deep avionics sponsons, big engine nacelles either side of a thick mast fairing, a tail boom twice as thick, long stub
    wings (span .60) with a chunky 19-tube rocket pod inboard, a four-missile rack outboard and wingtip dispensers, a
    broad fin and tailplane, and stout main and tail wheels. The length is unchanged (nose .59, tail -.735); the rotor
    hub (UnitRenderer: model (0, .08, .346)) and the tail rotor ((.060, -.665, .295)) are where the renderer puts them.
    The renderer draws it ~1.75x larger than before (UnitRenderer.AddAircraft), so it reads beside the tanks."""
    a = Asset(name)
    st = [(.545, .012, .014, .014, 2.0, .105, 0), (.520, .040, .044, .046, 2.2, .108, 0), (.475, .060, .066, .066, 2.6, .114, 0),
          (.395, .074, .082, .078, 2.9, .124, .3), (.290, .082, .094, .084, 3.0, .134, .4), (.170, .088, .104, .088, 3.1, .144, .4),
          (.040, .090, .108, .090, 3.1, .150, .3), (-.080, .084, .100, .082, 2.9, .156, .2), (-.190, .068, .082, .064, 2.6, .164, 0),
          (-.280, .050, .060, .046, 2.4, .172, 0)]
    _loft(a, [_jet_ring(y, w, zt, zb, n, zc, chn, m=18) for (y, w, zt, zb, n, zc, chn) in st], 'paint', True, False, closed=True)
    # tail boom: thick at the root, tapering and rising a little to the fin
    boom = [(-.280, .050, .060, .046, 2.4, .172, 0), (-.400, .040, .046, .036, 2.3, .184, 0), (-.520, .032, .035, .028, 2.1, .196, 0),
            (-.660, .026, .028, .022, 2.0, .206, 0)]
    _loft(a, [_jet_ring(y, w, zt, zb, n, zc, chn, m=18) for (y, w, zt, zb, n, zc, chn) in boom], 'paint', False, True, closed=True)
    # tandem canopy: the gunner's low in front, the pilot's raised behind, framed
    front = [(.470, .024, .160, .186), (.440, .052, .168, .226), (.390, .066, .175, .246), (.330, .070, .182, .256), (.300, .068, .186, .256)]
    rear = [(.300, .070, .196, .272), (.250, .076, .200, .290), (.180, .078, .204, .298), (.120, .074, .208, .292), (.080, .060, .212, .276)]
    canopy_loft(a, front, 'glass'); canopy_loft(a, rear, 'glass')
    for stn in ((.390, .066, .175, .246), (.300, .071, .186, .273), (.180, .078, .204, .298)):
        canopy_hoop(a, stn, .010, 'paint')
    # nose sensor turret and the chin gun under the gunner
    a.lathe([(0, .592), (.034, .582), (.042, .556), (.036, .530)], 'y', 'dark', segs=14, center=(0, 0, .096))
    a.box((0, .585, .096), (.044, .004, .024), 'optic', bevel=0)
    a.cyl((0, .380, .030), 'z', .032, .026, .030, 'dark', segs=12)
    a.cyl((0, .395, .040), 'y', .009, .008, .15, 'dark', segs=8)
    for s in (-1, 1):
        # engine nacelles on the shoulders, intakes forward, exhausts turned out
        a.lathe([(.030, .072), (.046, .050), (.050, -.040), (.048, -.130), (.038, -.178)], 'y', 'paint', segs=14, center=(s * .098, 0, .262))
        a.lathe([(.0, .074), (.030, .074)], 'y', 'grille', segs=14, center=(s * .098, 0, .262))
        a.box((s * .126, -.188, .262), (.030, .040, .042), 'dark', bevel=.005)
        # deep avionics sponson along the lower flank
        a.box((s * .094, .040, .098), (.048, .30, .072), 'paint', bevel=.014, taper=(1, .9))
        a.box((s * .119, .060, .110), (.004, .12, .030), 'dark', bevel=0)
        # stub wing: a thick aerofoil out to .30, with slight anhedral
        _jet_surface(a, [(s * .085, .090, -.045, .168, .15), (s * .305, .075, -.030, .156, .12)], 'paint', n=3)
        # inboard: a chunky rocket pod on its pylon (19 tubes: dark face, a ring of tube mouths)
        a.box((s * .175, .025, .158), (.012, .070, .028), 'dark', bevel=0)
        a.cyl((s * .175, -.080, .114), 'y', .038, .038, .175, 'edge', segs=14)
        a.lathe([(.0, .096), (.034, .096)], 'y', 'dark', segs=14, center=(s * .175, 0, .114))
        a.lathe([(.034, .096), (.039, .090), (.039, -.072), (.034, -.082)], 'y', 'paint', segs=14, center=(s * .175, 0, .114))
        # outboard: the four-missile rack under its pylon
        a.box((s * .270, .028, .156), (.010, .060, .026), 'dark', bevel=0)
        a.box((s * .270, .012, .136), (.044, .085, .008), 'dark', bevel=0)
        for dx in (-.0115, .0115):
            for dz in (0, -.022):
                a.cyl((s * .270 + dx, -.036, .122 + dz), 'y', .0088, .0088, .112, 'edge', segs=8)
                a.cyl((s * .270 + dx, .076, .122 + dz), 'y', .0088, .002, .012, 'dark', segs=8)
        # wingtip countermeasure dispenser
        a.box((s * .309, .020, .156), (.016, .100, .016), 'dark', bevel=.003)
        # fixed main gear: a stout strut and a fat tyre
        a.beam((s * .070, .200, .075), (s * .130, .212, .032), .010, 'dark')
        a.cyl((s * .130 - .013, .212, .032), 'x', .032, .032, .026, 'rubber', segs=14)
        a.cyl((s * .130 + s * .014 - .004, .212, .032), 'x', .014, .014, .008, 'steel', segs=10)
    a.cyl((0, .080, .258), 'z', .058, .036, .072, 'paint', segs=14)      # mast fairing
    a.cyl((0, .080, .328), 'z', .017, .017, .018, 'dark', segs=10)       # mast to the hub at .346
    # broad swept fin, the tail rotor gearbox on its right, the tailplane and the tail wheel
    a.prism([(-.585, .205), (-.700, .205), (-.738, .405), (-.672, .410)], 'x', -.011, .011, 'paint', bevel=.004)
    a.cyl((.011, -.665, .295), 'x', .026, .022, .042, 'dark', segs=12)
    a.prism([(-.585, .194), (-.680, .194), (-.680, .210), (-.585, .210)], 'x', -.155, .155, 'paint', bevel=.003)
    for s in (-1, 1):
        a.prism([(-.640, .180), (-.690, .180), (-.692, .240), (-.655, .236)], 'x', s * .155 - .005, s * .155 + .005, 'paint', bevel=.002)   # end plates
    a.beam((0, -.600, .175), (0, -.616, .118), .008, 'dark')
    a.cyl((-.009, -.616, .114), 'x', .018, .018, .018, 'rubber', segs=12)
    save(a)

def canopy_section(st, n=9):
    """An arch over the fuselage at station st = (y, half width, base z, top z): a superellipse from side to side."""
    y, w, zb, zt = st
    out = []
    for k in range(n):
        t = math.pi * k / (n - 1)
        c, s_ = math.cos(t), math.sin(t)
        out.append(Vector((w * math.copysign(abs(c) ** .7, c), y, zb + (zt - zb) * s_ ** .55)))
    return out


def _loft(a, rings, key, cap0=True, cap1=True, closed=False):
    """Faces between rings of equal length (open strips unless closed), with optional n-gon end caps."""
    before = set(a.bm.faces)
    R = [[a.bm.verts.new(p) for p in r] for r in rings]
    n = len(R[0])
    for i in range(len(R) - 1):
        for k in range(n if closed else n - 1):
            kk = (k + 1) % n
            a.bm.faces.new((R[i][k], R[i][kk], R[i + 1][kk], R[i + 1][k]))
    if cap0: a.bm.faces.new(list(reversed(R[0])))
    if cap1: a.bm.faces.new(R[-1])
    faces = [f for f in a.bm.faces if f not in before]
    bmesh.ops.recalc_face_normals(a.bm, faces=faces)
    return a._finish(faces, key, 0)


def canopy_loft(a, stations, key):
    _loft(a, [canopy_section(st) for st in stations], key)


def canopy_hoop(a, st, width, key):
    """A frame hoop standing proud of the glass at a station."""
    y, w, zb, zt = st
    _loft(a, [canopy_section((y - width * .5, w + .004, zb, zt + .004)), canopy_section((y + width * .5, w + .004, zb, zt + .004))], key, False, False)


def aerofoil(chord, thick, n=4):
    """A symmetric aerofoil (NACA 00xx thickness) as a closed ring: leading edge at +x, n points a side."""
    pts = []
    xs = [(1 - math.cos(math.pi * i / n)) * .5 for i in range(n + 1)]   # cosine spacing: round nose, sharp tail
    def half(x): return 5 * thick * (.2969 * math.sqrt(x) - .126 * x - .3516 * x * x + .2843 * x ** 3 - .1036 * x ** 4)
    for x in xs: pts.append((.5 - x, half(x)))                        # upper, nose to tail
    for x in reversed(xs[1:-1]): pts.append((.5 - x, -half(x)))      # lower, tail back to the nose
    return [(px * chord, pz * chord) for px, pz in pts]


def rotor(name):
    """2026-12-13: four aerofoil blades (cambered-thickness section, taper, wash-out twist, a slight droop and a swept,
    light-painted tip) on a hub with blade grips and pitch links (the blades were flat planks)."""
    a = Asset(name)
    # aircombat 2026-12-28: a heavier hub and broader blades for the bulkier gunship
    a.cyl((0, 0, 0), 'z', .085, .06, .05, 'dark', segs=16)
    a.cyl((0, 0, .05), 'z', .036, .024, .024, 'steel', segs=12)
    a.cyl((0, 0, -.02), 'z', .055, .055, .012, 'steel', segs=14)           # swashplate
    for k in range(4):
        ang = k * math.pi / 2
        c, s = math.cos(ang), math.sin(ang)
        span = Vector((c, s, 0)); chordv = Vector((-s, c, 0)); up = Vector((0, 0, 1))
        # blade grip and pitch link at the root
        a.box(tuple(span * .075 + up * .026), (.05 if abs(c) > .5 else .03, .05 if abs(s) > .5 else .03, .016), 'steel', bevel=.003)
        a.beam(tuple(span * .05 + chordv * .02 - up * .02), tuple(span * .07 + chordv * .022 + up * .02), .004, 'steel')
        rings, tips = [], []
        for r, ch, tw, sweep in ((.08, .058, .16, 0), (.16, .056, .13, 0), (.32, .052, .09, 0), (.48, .047, .05, 0),
                                 (.555, .044, .03, .005), (.59, .022, .02, .02)):
            ring = []
            for px, pz in aerofoil(ch, .12, 3):
                # pitch: leading edge up by the wash-out twist; the swept tip trails the chord line
                x2 = px * math.cos(tw) - pz * math.sin(tw); z2 = px * math.sin(tw) + pz * math.cos(tw)
                droop = -.012 * (r / .59) ** 2
                ring.append(span * r + chordv * (x2 - sweep) + up * (.026 + z2 + droop))
            (tips if r > .5 else rings).append(ring)
        _loft(a, rings + tips[:1], 'dark')
        _loft(a, tips, 'edge')    # light-painted tip (it marks the disc when spinning)
    save(a, ao_rays=8)

# ======================================================================= small arms
def rifle(name):
    a = Asset(name)
    # Modern carbine: upper/lower receiver, free-float handguard, barrel, collapsible stock, curved magazine, optic.
    a.box((0, -.01, .005), (.032, .13, .045), 'polymer', bevel=.003)
    a.box((0, .095, .02), (.036, .11, .036), 'polymer', bevel=.004)
    for k in range(5): a.box((.019, .06 + k * .016, .02), (.002, .008, .016), 'dark', bevel=0)      # handguard slots
    a.cyl((0, .15, .022), 'y', .006, .006, .10, 'dark', segs=8)
    a.cyl((0, .245, .022), 'y', .01, .01, .012, 'dark', segs=8)                     # flash hider
    a.box((0, -.115, 0), (.026, .08, .04), 'polymer', bevel=.004, taper=(1, 1))
    a.box((0, -.155, -.01), (.032, .012, .06), 'dark', bevel=.003)                  # butt pad
    a.beam((0, -.075, .018), (0, -.11, .015), .005, 'dark')
    # Curved magazine.
    for k in range(4):
        a.box((0, .025 - k * .008, -.03 - k * .012), (.02, .028, .016), 'polymer', bevel=.002)
    a.box((0, -.05, -.035), (.02, .022, .05), 'polymer', bevel=.003)               # pistol grip
    a.box((0, -.027, -.022), (.006, .02, .004), 'dark', bevel=0)                    # trigger guard
    # Rail and reflex optic.
    a.box((0, .03, .033), (.014, .17, .006), 'dark', bevel=0)
    a.box((0, -.005, .05), (.022, .045, .028), 'dark', bevel=.004)
    a.box((0, .018, .05), (.016, .002, .02), 'optic', bevel=0)
    a.box((0, .115, .045), (.006, .01, .018), 'dark', bevel=0)                     # front sight
    save(a, ao_radius=.02, ao_rays=12)

# 2026-11-20: the two tanks (hulls, turrets, barrels and team trim) are the stylized models of build_tanks.py; the
# realistic tank_hull / turret / barrel above still build the self-propelled gun.
from build_tanks import build_all as build_tanks
build_tanks(save)
tank_hull('Howitzer', artillery=True)
turret('HowitzerTurret', 2)
barrel('HowitzerBarrel', artillery=True)
road_wheel('RoadWheel'); truck_wheel('Wheel')
carrier('Carrier'); armored_car('ArmoredCar'); armored_car_lo('ArmoredCarLo'); armored_car_mount('ArmoredCarMount')
cargo_truck('CargoTruck', 'cargo'); himars_truck('RocketTruck'); himars_pod('RocketPod');   # R30/R39: was cargo_truck(.., 'rocket'), rocket_pod
air_defense_hull('AirDefense'); air_defense_turret('AirDefenseTurret'); air_defense_guns('AirDefenseGuns'); air_defense_radar('AirDefenseRadar')   # aamodel 2026-12-20: was cargo_truck(.., 'radar') (R38)
technical('Technical'); technical_mount('TechnicalMount')   # 2026-12-19: the technical (atlas: build_atlas_vehicles.py)
fighter('Fighter'); warthog('Warthog'); jet_fighter('Jet')
for level, suffix in enumerate(('', '_lod1', '_lod2')): bomber('Bomber' + suffix, level)
helicopter('Helicopter'); rotor('Rotor')
rifle('Rifle')
# 2026-12-12 (art round 2): the support and light vehicles that were code-built (IFV, scout, field gun, mortar,
# drones, civilian car), then the merged low LODs of every vehicle and aircraft (se_lod.py).
from build_support import build_all as build_support
build_support(save)
import se_lod
se_lod.build_all(save, globals())
# The manifest keeps the entries of models not rebuilt this run (a name-filtered build updates only its own lines).
manifest = os.path.join(out, 'MANIFEST.txt')
rows = {}
if os.path.exists(manifest):
    for line in open(manifest).read().splitlines()[1:]:
        p = line.split()
        if len(p) == 3: rows[p[0]] = (int(p[1]), int(p[2]))
for n, v, t in built: rows[n] = (v, t)
with open(manifest, 'w') as fh:
    fh.write('Built by tools/blender/build_military.py\n')
    for n, (v, t) in rows.items(): fh.write('%s %d %d\n' % (n, v, t))
print('[se] wrote %d models to %s' % (len(built), out))
