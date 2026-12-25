# Shattered Empires — the support and light vehicles that were code-built until 2026-12-12 (art round 2):
# the IFV and its turret, the scout car, the towed field gun, the mortar, the recon and strike drones and the
# civilian car. Built by build_military.py (build_all(save)); pivots and units follow UnitRenderer and the
# code-built fallbacks in Runtime/Rendering/MilitaryMeshes.cs:
#   Ifv         tracked hull on the renderer's tracks (links x +-.434, road wheels x +-.432, y .106), drawn .64 wide
#               x 1.12 long like the tanks; front deck flat at .375 so the renderer's team plates sit on it.
#   IfvTurret   origin on the hull's turret ring (drawn at hull z +.02, .86 wide, NOT the hull's proportions);
#               autocannon built in along +Y.
#   Scout       hull only (wheels drawn by the renderer: the shared Wheel at x +-.239, y -.38 / +.36, z .104), x .84.
#   FieldGun    the whole gun, wheels baked in; barrel along +Y; drawn x .84.
#   Mortar      origin on the baseplate on the ground, tube raised toward +Y; drawn at .09 (tiny).
#   ReconDrone  quadcopter about its centre, nose +Y; StrikeDrone a one-way delta-wing attack drone; drawn at .12.
#   CivilianCar the whole car, wheels baked (x +-.205, y +-.31, z .086, r .087); tinted per car by the traffic.
import math
from se_meshkit import Asset
from mathutils import Vector

def _arch(cy, cz, r, z_cut, n=9):
    """Wheel-arch points (y, z) from the front cut through the top to the rear cut of a circle at (cy, cz)."""
    a0 = math.asin(max(-1., min(1., (z_cut - cz) / r)))
    return [(cy + math.cos(a0 + (math.pi - 2 * a0) * k / (n - 1)) * r, cz + math.sin(a0 + (math.pi - 2 * a0) * k / (n - 1)) * r)
            for k in range(n)]

def _fender(a, x0, x1, cy, cz, r_in, r_out, z_cut, key='edge', bevel=.003, n=9):
    outer = _arch(cy, cz, r_out, z_cut, n)
    inner = list(reversed(_arch(cy, cz, r_in, z_cut, n)))
    a.prism(outer + inner, 'x', x0, x1, key, bevel=bevel)

def _whip(a, x, y, z, h, lean=(.004, -.006)):
    a.cyl((x, y, z), 'z', .012, .012, .022, 'dark', segs=8)
    a.beam((x, y, z + .022), (x + lean[0], y + lean[1], z + h), .0026, 'dark')

def _figure(a, x, y, z_hip, sitting=False, arms_to=None, facing=1):
    """A crewman from the hips up (vehicles only show the upper body): torso in the faction cloth, a helmet
    cover in the second tone, skin face. arms_to: where both hands go (a gun's grips or a wheel)."""
    t = .095 if not sitting else .085
    a.ellipsoid((x, y, z_hip + t * .55), (.046, .036, t * .62), 'cloth', segs=10, rings=6)
    a.box((x, y - facing * .012, z_hip + t * .55), (.07, .05, .07), 'webbing', bevel=.006)
    hz = z_hip + t * 1.18
    a.ellipsoid((x, y + facing * .004, hz), (.024, .024, .028), 'skin', segs=8, rings=5)
    a.ellipsoid((x, y, hz + .018), (.033, .035, .022), 'cloth2', segs=10, rings=5)
    if arms_to:
        for s in (-1, 1):
            sh = (x + s * .04, y, z_hip + t * .95)
            hx, hy, hz2 = arms_to
            a.limb(sh, (hx + s * .018, hy, hz2), .013, .011, 'cloth', segs=6)

# ======================================================================= infantry fighting vehicle
IFV_DECK, IFV_FRONT = .43, .375

def ifv_hull(save, name='Ifv'):
    a = Asset(name)
    deck, front = IFV_DECK, IFV_FRONT
    # Lower hull between the tracks: belly, nose and lower glacis.
    a.prism([(-.55, .09), (-.565, .27), (.53, .27), (.567, .205), (.552, .15), (.50, .08), (-.50, .08)], 'x', -.30, .30, 'paint', bevel=.014)
    # The tall, slab-sided upper hull over the tracks: high troop compartment, a step down to the flat engine
    # deck at the front, a short steep glacis. Tall and square where the tank is low and wedged.
    a.prism([(-.575, .262), (-.582, deck), (.22, deck), (.262, front), (.44, front), (.568, .285), (.556, .262)],
            'x', -.47, .47, 'paint', bevel=.012)
    for s in (-1, 1):
        # Full-length armour skirt with five bolt-on tiles (the reactive-armour look of a modern IFV).
        sx0, sx1 = (.47, .506) if s > 0 else (-.506, -.47)
        # vehicles lane, second pass (2026-12-22): the skirt ends higher (bottom .19, was .15) so the road wheels show,
        # and a darker, dirtier skirt tone (se_atlas 'skirt') against the hull
        a.prism([(-.56, .19), (-.56, .392), (.44, .392), (.548, .25), (.525, .19)], 'x', sx0, sx1, 'skirt', bevel=.01)
        for k in range(5):
            a.box((s * .517, -.44 + k * .19, .292), (.022, .176, .17), 'edge' if k % 2 == 0 else 'skirt', bevel=.008)
            a.cyl((s * .529, -.44 + k * .19, .355), (s, 0, 0), .007, .007, .006, 'dark', segs=6, bevel=0)
        # Vision blocks along the roof edge of the troop compartment.
        for k in range(3):
            a.box((s * .465, -.42 + k * .17, deck - .02), (.012, .05, .022), 'optic', bevel=0)
        # Headlight blocks on the nose corners with brush guards; tail lights; tow hooks.
        a.box((s * .37, .535, .305), (.075, .05, .045), 'dark', bevel=.006)
        a.box((s * .37, .562, .305), (.05, .006, .026), 'lamp', bevel=0)
        a.beam((s * .335, .57, .28), (s * .335, .575, .335), .004, 'steel'); a.beam((s * .405, .57, .28), (s * .405, .575, .335), .004, 'steel')
        a.box((s * .40, -.588, .38), (.05, .008, .026), 'tail', bevel=0)
        a.box((s * .19, .56, .13), (.05, .03, .04), 'steel', bevel=.006)
        # Rear stowage baskets either side of the ramp, with a rolled tarp and a jerry can.
        a.box((s * .37, -.615, .35), (.15, .06, .09), 'canvas', bevel=.012)
        a.beam((s * .30, -.645, .31), (s * .44, -.645, .31), .005, 'dark')
        a.box((s * .37, -.585, .23), (.07, .03, .10), 'edge', bevel=.006)
        # Drive sprocket (FRONT: front-engined) and idler (rear) on the real track path, and return rollers (vehicles lane
        # 2026-12-22: build_tank_atlas.sprocket_idler, model space)
        import build_tank_atlas as bta
        bta.sprocket_idler(a, s * .434, model=True, front_drive=True)
        bta.return_rollers(a, s * .434, s, model=True)
        # Whip antennas on the rear corners of the roof.
        _whip(a, s * .40, -.50, deck, .34)
    # Engine deck: louvred grille ahead of the step (kept clear of the team-plate spots at x +-.19..+-.34, y .28..36).
    a.box((0, .405, front + .006), (.52, .07, .012), 'edge', bevel=.003)
    for k in range(4):
        a.box((0, .382 + k * .016, front + .014), (.48, .008, .006), 'grille', bevel=0)
    # Driver's hatch and three periscopes on the front deck, the exhaust grille on the right flank.
    a.cyl((-.08, .30, front - .004), 'z', .055, .052, .02, 'edge', segs=16, bevel=.004)
    for k in range(3):
        a.box((-.08 + (k - 1) * .038, .352, front + .012), (.03, .012, .02), 'dark', bevel=0)
        a.box((-.08 + (k - 1) * .038, .3585, front + .012), (.022, .002, .012), 'optic', bevel=0)
    a.box((.475, .30, .34), (.012, .14, .05), 'grille', bevel=.002)
    # Step face between the decks: a dark gap line and two lifting eyes.
    a.box((0, .241, front + .03), (.80, .006, .01), 'dark', bevel=0)
    # Lower glacis trim vane, folded.
    a.box((0, .552, .222), (.48, .014, .07), 'edge', bevel=.004)
    # Troop compartment roof: two large hatches, a rolled tarp across the rear, rails.
    for x in (-.19, .19):
        a.box((x, -.36, deck + .006), (.24, .26, .014), 'edge', bevel=.003)
        a.beam((x - .08, -.47, deck + .015), (x + .08, -.47, deck + .015), .005, 'steel')
    a.cyl((-.26, -.555, deck + .03), 'x', .028, .028, .52, 'canvas', segs=12, bevel=0)
    for x in (-.44, .44):
        a.beam((x, -.53, deck + .01), (x, -.15, deck + .01), .006, 'steel')
    # Rear ramp: a big plate with its door, hinges at the bottom.
    a.box((0, -.585, .245), (.50, .02, .30), 'edge', bevel=.006)
    a.box((.12, -.597, .26), (.13, .006, .20), 'dark', bevel=.002)
    a.box((.12, -.6, .26), (.11, .004, .18), 'edge', bevel=0)
    a.cyl((-.24, -.59, .105), 'x', .018, .018, .48, 'dark', segs=8, bevel=0)
    # Turret ring.
    a.cyl((0, .018, deck - .01), 'z', .195, .195, .022, 'dark', segs=24)
    save(a, ground_ao=.085)

def ifv_turret(save, name='IfvTurret'):
    a = Asset(name)
    base, top = IFV_DECK + .002, IFV_DECK + .118
    gz = base + .062                                   # gun axis height
    a.cyl((0, 0, base - .012), 'z', .17, .175, .026, 'dark', segs=24)
    # A low, faceted two-man turret: a narrow wedge front, a stowage bustle; clearly smaller than a tank's.
    outline = [(-.10, .205), (.10, .205), (.205, .09), (.215, -.12), (.18, -.25), (-.18, -.25), (-.215, -.12), (-.205, .09)]
    a.prism(outline, 'z', base, top, 'paint', bevel=.014, inset=(.86, .92))
    for s in (-1, 1):
        a.prism([(s * .10, .205), (s * .205, .09), (s * .17, .23)], 'z', base + .015, top - .02, 'edge', bevel=.006)   # cheek plates
        for k in range(4):   # smoke grenade dischargers on the front cheeks
            a.cyl((s * (.15 + k * .016), .13 - k * .012, top - .02 - (k % 2) * .018), (s * .4, .85, .35), .012, .012, .05, 'dark', segs=8)
    # Mantlet and the 30 mm autocannon: recoil sleeve, slim barrel, a box muzzle brake. Coaxial MG to its right.
    a.box((0, .215, gz), (.13, .06, .085), 'edge', bevel=.012)
    # vehicles lane (2026-12-22): a real 30 mm gun's length and girth (was a 1.6 m stub, 0.16 m thick, with a box brake):
    # 2.4 m of 0.12 m barrel past the mantlet, a 0.18 m jacket, a slim cylindrical muzzle brake
    a.lathe([(0, .24), (.024, .24), (.024, .30), (.016, .315), (.0105, .325), (.0105, .735), (.0135, .74), (.0135, .772), (.0095, .776)],
            'y', 'dark', segs=12, center=(0, 0, gz))
    for t in (.745, .757):
        a.box((0, t + .005, gz), (.034, .006, .008), 'dark', bevel=0)
    a.lathe([(.0105, .325), (.0152, .33), (.0152, .45), (.0105, .455)], 'y', 'paint', segs=12, center=(0, 0, gz))  # barrel jacket
    for t in (.37, .42):
        a.lathe([(.0155, t), (.0172, t + .003), (.0172, t + .010), (.0155, t + .013)], 'y', 'steel', segs=12, center=(0, 0, gz))
    a.cyl((.062, .24, gz - .022), 'y', .008, .008, .11, 'dark', segs=8)
    # Anti-tank missile launcher on the left cheek: arm bracket and a twin-tube box with dark caps.
    a.box((-.20, -.03, gz + .005), (.05, .09, .04), 'dark', bevel=.006)
    a.box((-.265, -.02, gz + .025), (.09, .30, .09), 'edge', bevel=.01)
    for k in (-1, 1):
        a.cyl((-.265 + k * .021, .126, gz + .025), 'y', .025, .023, .012, 'dark', segs=12)
    a.box((-.265, -.02, gz + .072), (.07, .26, .006), 'paint', bevel=0)
    # Gunner's sight (front left of the roof) and the commander's independent viewer on a short mast (rear right).
    a.box((-.09, .14, top + .028), (.08, .08, .056), 'edge', bevel=.01)
    a.box((-.09, .181, top + .028), (.06, .004, .034), 'optic', bevel=0)
    a.cyl((.12, -.13, top), 'z', .02, .02, .06, 'dark', segs=10)
    a.box((.12, -.13, top + .085), (.085, .07, .05), 'edge', bevel=.01)
    a.box((.12, -.094, top + .085), (.06, .004, .03), 'optic', bevel=0)
    # Hatches.
    a.cyl((.10, -.02, top - .004), 'z', .058, .055, .018, 'edge', segs=16, bevel=.004)
    a.cyl((-.10, -.08, top - .004), 'z', .052, .05, .016, 'edge', segs=16, bevel=.004)
    # Bustle basket with a rolled tarp, and a whip antenna.
    a.box((0, -.275, base + .075), (.34, .06, .07), 'canvas', bevel=.012)
    for x in (-.17, .17):
        a.beam((x, -.25, base + .03), (x, -.31, base + .11), .006, 'dark')
    _whip(a, -.15, -.20, top, .30)
    save(a, ground_ao=None)

# ======================================================================= scout car
# The renderer's wheels: the shared Wheel (r .106, half width .039) at x +-.239, y -.38 and .36, centre z .104.
SC_TRACK, SC_REAR, SC_FRONT, SC_WZ, SC_R = .239, -.38, .36, .104, .106

# bodycam2 (2026-12-23, user: "the scout buggy's body isn't good"): rebuilt as a light recon buggy to the standard of the
# vehicles passes: a low open tub under a tubular roll cage, exposed long-travel suspension (wishbones up front, trailing
# arms behind, coil-over dampers), the renderer's big off-road tyres, a pintle gun on the cage over a standing gunner, a
# spare wheel, jerry cans and kit on the rear rack, panels, seams and fasteners for the matte weathered paint to catch.
# The gunner's eye is the body cam (UnitRenderer.BodyCam.cs: Kind.Buggy at SC_EYE x .84).
SC_GUN_Z, SC_EYE = .505, (0, -.205, .568)   # a helmet camera just over his helmet, behind his face

def _rings(a, p0, p1, n, r, key, segs=6):
    """n short rings along p0..p1 (a coil spring)."""
    p0, p1 = Vector(p0), Vector(p1)
    d = p1 - p0
    for k in range(n):
        a.cyl(p0 + d * ((k + .5) / n) - d.normalized() * .002, d, r, r, .004, key, segs=segs, bevel=0)

def scout(save, name='Scout'):
    """A light recon buggy: a low open tub under a tubular roll cage, long-travel suspension in the open, two seats, a
    standing gunner at a pintle machine gun on the cage, a spare wheel, jerry cans, an ammo crate and a rolled tarp on the
    rear rack. Wheels are the renderer's (SC_*)."""
    a = Asset(name)
    # LOD0 budget (6000): small fittings (under 5 cm drawn) go unchamfered
    _box = a.box
    a.box = lambda c, sz, key='paint', bevel=.006, taper=None: _box(c, sz, key, bevel if max(sz) >= .05 else 0, taper)
    # tubes run into each other at the joints: no end caps
    a.beam = lambda p0, p1, r, key='steel', segs=6: a.cyl(p0, Vector(p1) - Vector(p0), r, r, (Vector(p1) - Vector(p0)).length, key, segs, bevel=0, caps=False)
    T = .0095   # cage tube radius
    # ---- floor pan, tub, nose and engine bay
    a.prism([(-.47, .15), (-.49, .205), (.36, .205), (.50, .19), (.53, .165), (.47, .142), (-.40, .142)], 'x', -.125, .125, 'dark', bevel=.004)
    a.prism([(-.33, .17), (-.335, .255), (.19, .255), (.25, .24), (.29, .205), (.27, .17)], 'x', -.162, .162, 'sheet', bevel=.007)
    a.prism([(.24, .17), (.24, .246), (.40, .257), (.50, .238), (.535, .205), (.52, .168)], 'x', -.138, .138, 'sheet', bevel=.007)
    a.prism([(-.535, .17), (-.548, .25), (-.42, .285), (-.33, .29), (-.32, .17)], 'x', -.15, .15, 'sheet', bevel=.007)
    # seams, fasteners and louvres: the hood's centre seam and shut line, Dzus fasteners, the engine cover's louvres
    a.box((0, .38, .2575), (.003, .26, .002), 'dark', bevel=0)
    a.box((0, .262, .248), (.26, .003, .004), 'dark', bevel=0)
    for x in (-.12, .12):
        for y in (.28, .47):
            a.cyl((x, y, .247 + (.40 - abs(y - .40)) * .0), 'z', .005, .005, .012, 'steel', segs=5, bevel=0)
    for k in range(5):
        a.box((0, -.36 - k * .03, .289 - k * .006), (.17, .012, .004), 'grille', bevel=0)
    a.box((0, .536, .19), (.20, .006, .035), 'grille', bevel=0)                                  # radiator in the nose
    for s in (-1, 1):
        # tub side panels: two shut lines, a row of rivets along the sill, a raised rocker guard
        for y in (.13, -.12):
            a.box((s * .1625, y, .212), (.002, .003, .075), 'dark', bevel=0)
        for k in range(4):
            a.cyl((s * .162, .14 - k * .11, .18), (s, 0, 0), .0035, .0035, .003, 'steel', segs=4, bevel=0)
        a.box((s * .166, -.03, .176), (.01, .42, .018), 'edge', bevel=.003)
        # nose and engine bay side seams
        a.box((s * .1385, .40, .21), (.002, .004, .06), 'dark', bevel=0)
        a.box((s * .1505, -.44, .23), (.002, .004, .08), 'dark', bevel=0)
        # tail lights, exhaust tips
        a.box((s * .12, -.548, .235), (.03, .006, .016), 'tail', bevel=0)
    for x in (-.07, -.04):
        a.cyl((x, -.50, .175), 'y', .011, .012, .07, 'steel', segs=8)
    # ---- long-travel suspension, in the open: wishbones and coil-overs up front, trailing arms and coil-overs behind
    for s in (-1, 1):
        y = SC_FRONT
        a.cyl((s * .182, y, SC_WZ), (s, 0, 0), .028, .024, .022, 'dark', segs=8, bevel=0)              # hub carrier
        for dy in (-.05, .05):
            a.beam((s * .115, y + dy, .155), (s * .182, y, SC_WZ - .02), .0075, 'steel')         # lower wishbone
            a.beam((s * .12, y + dy * .8, .228), (s * .18, y, SC_WZ + .035), .0065, 'steel')     # upper wishbone
        top = (s * .118, y - .03, .335)
        a.beam((s * .172, y, SC_WZ - .005), top, .0055, 'steel')                                  # damper shaft
        a.cyl((s * .172, y, SC_WZ - .005), Vector(top) - Vector((s * .172, y, SC_WZ - .005)), .012, .012, .11, 'dark', segs=8, bevel=0)   # damper body
        _rings(a, (s * .162, y - .006, .16), top, 5, .019, 'edge')
        a.cyl(top, 'y', .012, .012, .05, 'dark', segs=6, bevel=0)                                          # remote reservoir
        a.beam((s * .11, y + .02, .23), (s * .182, y + .05, SC_WZ), .005, 'dark')                # steering rod
        y = SC_REAR
        a.cyl((s * .182, y, SC_WZ), (s, 0, 0), .028, .024, .022, 'dark', segs=8, bevel=0)
        a.beam((s * .13, y + .24, .165), (s * .182, y, SC_WZ), .011, 'dark', segs=8)             # trailing arm
        a.beam((s * .11, y + .20, .215), (s * .175, y + .01, SC_WZ + .03), .006, 'steel')        # radius rod
        top = (s * .125, y + .07, .35)
        a.beam((s * .175, y - .005, SC_WZ - .005), top, .0055, 'steel')
        a.cyl((s * .175, y - .005, SC_WZ - .005), Vector(top) - Vector((s * .175, y - .005, SC_WZ - .005)), .012, .012, .12, 'dark', segs=8, bevel=0)
        _rings(a, (s * .165, y + .005, .165), top, 6, .02, 'edge')
        a.beam((s * .12, y, .15), (s * .182, y, SC_WZ - .01), .006, 'steel')                     # half shaft
        # tube fender hoops over the tyres and short mud flaps behind them
        for yc in (SC_FRONT, SC_REAR):
            arc = _arch(yc, SC_WZ, SC_R + .03, .17, 6)
            for i in range(len(arc) - 1):
                a.beam((s * .225, arc[i][0], arc[i][1]), (s * .225, arc[i + 1][0], arc[i + 1][1]), .005, 'dark', segs=5)
            a.beam((s * .16, yc, .245), (s * .225, yc - .02, SC_WZ + SC_R + .03), .005, 'dark', segs=5)
        a.box((s * .235, SC_REAR - .135, .14), (.05, .004, .06), 'rubber', bevel=0)
    # ---- roll cage
    for s in (-1, 1):
        A0, A1 = (s * .15, .235, .25), (s * .135, .04, .47)
        B0, B1 = (s * .16, -.31, .255), (s * .14, -.30, .48)
        a.beam(A0, A1, T, 'dark', segs=6)                                       # A pillar
        a.beam(A1, B1, T, 'dark', segs=6)                                       # roof rail
        a.beam(B0, B1, T, 'dark', segs=6)                                       # main hoop leg
        a.beam(B1, (s * .13, -.52, .29), T * .9, 'dark', segs=5)                # rear stay
        a.beam((s * .144, .158, .34), (s * .153, -.303, .34), T * .85, 'dark', segs=5)   # door bar
        a.beam((s * .15, .2, .258), (s * .157, -.29, .258), T * .8, 'dark', segs=5)       # sill bar
        a.beam(A0, (s * .12, .505, .245), T * .9, 'dark', segs=5)               # nose tube
        a.beam((s * .12, .505, .245), (s * .105, .555, .215), T * .9, 'dark', segs=5)
        a.beam((s * .105, .555, .215), (s * .1, .55, .155), T * .9, 'dark', segs=5)
        a.beam((s * .12, .505, .245), (s * .1, .55, .155), T * .7, 'dark', segs=5)
        a.box((s * .14, .046, .462), (.022, .018, .02), 'dark', bevel=.003)     # gussets at the corners
        a.box((s * .142, -.298, .47), (.022, .02, .022), 'dark', bevel=.003)
        a.box((s * .165, .08, .38), (.004, .03, .022), 'dark', bevel=.002)      # mirror on the pillar
        a.beam((s * .14, .09, .375), (s * .164, .082, .38), .003, 'dark', segs=5)
    a.beam((-.135, .04, .47), (.135, .04, .47), T, 'dark', segs=6)
    a.beam((-.14, -.30, .48), (.14, -.30, .48), T, 'dark', segs=6)
    a.beam((-.138, -.13, .476), (.138, -.13, .476), T, 'dark', segs=6)         # the gun bar
    a.beam((-.155, -.305, .27), (.14, -.30, .475), T * .8, 'dark', segs=5)     # X brace in the main hoop
    a.beam((.155, -.305, .27), (-.14, -.30, .475), T * .8, 'dark', segs=5)
    a.beam((-.105, .555, .215), (.105, .555, .215), T * .9, 'dark', segs=5)    # bumper
    a.beam((-.13, -.52, .29), (.13, -.52, .29), T * .9, 'dark', segs=5)        # rear rack frame
    a.beam((-.13, -.52, .29), (-.13, -.33, .29), T * .7, 'dark', segs=5); a.beam((.13, -.52, .29), (.13, -.33, .29), T * .7, 'dark', segs=5)
    # lamps: a light bar on the cage's front bar, two round lamps on the nose tubes
    a.box((0, .052, .487), (.20, .02, .022), 'dark', bevel=.003)
    a.box((0, .0625, .487), (.18, .002, .012), 'lamp', bevel=0)
    for s in (-1, 1):
        a.cyl((s * .095, .51, .262), 'y', .02, .022, .022, 'dark', segs=10)
        a.cyl((s * .095, .532, .262), 'y', .016, .016, .002, 'lamp', segs=10, bevel=0)
    # ---- cockpit: dash, wheel, two bucket seats with their crew
    a.box((0, .15, .285), (.27, .04, .05), 'dark', bevel=.006)
    a.box((-.07, .17, .312), (.06, .012, .02), 'polymer', bevel=.002)          # gauges / radio head
    a.cyl((-.075, .07, .292), (0, -.55, 1), .007, .007, .07, 'dark', segs=6, bevel=0)
    a.cyl((-.075, .04, .335), (0, -.55, 1), .03, .03, .007, 'dark', segs=12, bevel=0)
    for x in (-.075, .075):
        a.box((x, -.07, .27), (.10, .10, .03), 'webbing', bevel=.008)
        a.box((x, -.125, .335), (.10, .025, .13), 'webbing', bevel=.007, taper=(.9, 1))
        for sx in (-1, 1): a.box((x + sx * .047, -.07, .29), (.014, .09, .035), 'webbing', bevel=.004)
    _figure(a, -.075, -.08, .275, sitting=True, arms_to=(-.075, .04, .34))
    _figure(a, .075, -.08, .275, sitting=True, arms_to=(.06, .02, .30))
    a.cyl((.06, -.02, .29), (0, 1, .25), .006, .006, .13, 'dark', segs=6, bevel=0)      # the passenger's carbine
    # ---- the pintle gun on the cage bar and its gunner standing behind the seats
    g = SC_GUN_Z
    # trailer pass 3 (user: "a proper model for the buggy's grey gun up close"): a heavy machine gun modelled for the
    # gunner's own view, which looks straight down onto it: the pintle post and its cradle, a receiver of riveted side
    # plates with the top cover, feed tray and hinge, the rear sight leaf, the charging handle, spade grips with the
    # butterfly trigger, a perforated barrel jacket with its carrying handle, the barrel and a slotted flash hider, and
    # the ammunition can feeding a belt of brass rounds into the left side. Gun steel is a blackened tone (gun), the
    # wear on the edges a little lighter (steel).
    a.beam((0, -.13, .44), (0, -.13, g - .02), .0075, 'dark', segs=8)                    # the pintle post
    a.cyl((0, -.13, g - .03), 'z', .012, .011, .012, 'dark', segs=10)                     # its swivel collar
    a.box((0, -.13, g - .017), (.044, .03, .008), 'dark', bevel=.002)                    # cradle
    for s in (-1, 1): a.box((s * .019, -.13, g - .008), (.005, .028, .018), 'dark', bevel=.0015)   # cradle cheeks
    # the receiver: side plates over a core, rivet rows, the top cover with its hinge and latch
    a.box((0, -.128, g), (.026, .104, .026), 'gun', bevel=.0025)
    for s in (-1, 1):
        a.box((s * .0138, -.128, g), (.0016, .098, .022), 'gun', bevel=.0006)
        for k in range(5): a.cyl((s * .0148, -.17 + k * .021, g + .006), 'x', .0013, .0013, .0012, 'steel', segs=6, bevel=0)
        for k in range(5): a.cyl((s * .0148, -.17 + k * .021, g - .007), 'x', .0013, .0013, .0012, 'steel', segs=6, bevel=0)
    a.box((0, -.122, g + .0145), (.024, .074, .004), 'gun', bevel=.0012, taper=(.94, .97))   # top cover
    a.cyl((0, -.159, g + .0142), 'x', .0024, .0024, .026, 'steel', segs=8, bevel=0)      # its hinge pin
    a.box((0, -.087, g + .0165), (.012, .006, .003), 'steel', bevel=.0008)              # cover latch
    a.box((-.0155, -.104, g + .002), (.006, .03, .012), 'gun', bevel=.001)              # feed tray mouth (left)
    # rear sight: a folding leaf with an aperture, on the cover's back
    a.box((0, -.15, g + .019), (.012, .003, .004), 'gun', bevel=.0006)
    a.box((0, -.15, g + .026), (.009, .0018, .011), 'steel', bevel=0)
    a.cyl((0, -.15, g + .028), 'y', .0026, .0026, .002, 'dark', segs=8, bevel=0)
    # the charging handle on the right and the back plate with spade grips and the butterfly trigger
    a.beam((.014, -.115, g + .003), (.03, -.115, g + .003), .0022, 'steel', segs=6)
    a.box((.031, -.115, g + .003), (.004, .01, .008), 'gun', bevel=.001)
    a.box((0, -.181, g), (.03, .005, .03), 'gun', bevel=.0015)
    for x in (-.013, .013):
        a.beam((x, -.183, g), (x, -.2, g - .004), .0035, 'gun', segs=6)
        a.limb((x, -.2, g - .004), (x * 1.05, -.205, g - .016), .0052, .0048, 'rubber', segs=8)   # rubber grips
    a.box((0, -.187, g - .002), (.014, .004, .008), 'steel', bevel=.0008)               # butterfly trigger
    # the barrel: trunnion block, a perforated jacket (rings and dark vent slots), carrying handle, barrel, flash hider
    a.box((0, -.072, g + .001), (.022, .012, .022), 'gun', bevel=.0015)
    a.cyl((0, -.066, g + .002), 'y', .0105, .0105, .07, 'gun', segs=14, bevel=.0008)
    for k in range(6):
        y = -.058 + k * .0105
        for j in range(6):
            ang = j / 6 * math.tau + .26
            a.box((math.cos(ang) * .0104, y, g + .002 + math.sin(ang) * .0104), (.0032, .006, .0032), 'grille', bevel=0)
    for y in (-.064, .003): a.cyl((0, y, g + .002), 'y', .0118, .0118, .004, 'steel', segs=14, bevel=0)
    a.beam((0, -.05, g + .0125), (0, -.05, g + .024), .0018, 'steel', segs=5)
    a.beam((0, -.022, g + .0125), (0, -.022, g + .024), .0018, 'steel', segs=5)
    a.beam((0, -.051, g + .024), (0, -.021, g + .024), .0026, 'rubber', segs=6)           # carrying handle
    a.cyl((0, .004, g + .002), 'y', .0058, .0058, .1, 'gun', segs=12, bevel=0)
    a.cyl((0, .104, g + .002), 'y', .0082, .0082, .026, 'gun', segs=12, bevel=.0006)
    for k in range(4): a.box((math.cos(k * math.pi / 2) * .0084, .111, g + .002 + math.sin(k * math.pi / 2) * .0084), (.002, .014, .002), 'grille', bevel=0)
    a.beam((0, .088, g + .008), (0, .088, g + .021), .0022, 'gun', segs=5)               # front sight post
    a.box((0, .088, g + .022), (.007, .003, .0025), 'gun', bevel=0)
    # the ammunition can on its bracket at the left, and the belt: links and brass rounds curving up into the feed tray
    a.box((-.042, -.118, g - .018), (.03, .056, .036), 'jerry', bevel=.003)
    a.box((-.042, -.118, g + .0005), (.032, .058, .003), 'jerry', bevel=.001)            # lid
    a.box((-.0575, -.118, g - .016), (.002, .03, .01), 'dark', bevel=0)                  # latch
    a.box((-.042, -.118, g + .004), (.012, .02, .003), 'dark', bevel=.0008)              # handle
    for k in range(7):
        t = k / 6
        x = -.034 + t * .016; z = g + .003 + math.sin(t * math.pi * .5) * .006
        a.box((x, -.106, z), (.0045, .004, .003), 'dark', bevel=0)                       # link
        a.cyl((x, -.115, z + .001), 'y', .0021, .0021, .019, 'brass', segs=6, bevel=0)   # round
        a.cyl((x, -.096, z + .001), 'y', .0021, .0008, .006, 'brass', segs=6, bevel=0)   # its bullet
    for s in (-1, 1):
        a.limb((s * .03, -.22, .258), (s * .028, -.222, .33), .015, .017, 'cloth', segs=7)
        a.limb((s * .028, -.222, .33), (s * .03, -.22, .40), .017, .02, 'cloth', segs=7)
    _figure(a, 0, -.22, .40, arms_to=(0, -.19, g - .004))
    # ---- the rear rack: the spare wheel, jerry cans, an ammo crate, a rolled tarp, a whip antenna
    a.lathe([(.05, -.032), (.084, -.034), (.093, -.022), (.094, 0), (.093, .022), (.084, .034), (.05, .032)], 'y', 'rubber', segs=18, center=(0, -.565, .335))
    for k in range(9):
        ang = k / 9 * math.tau
        a.box((math.cos(ang) * .093, -.565, .335 + math.sin(ang) * .093), (.012, .05, .012), 'rubber', bevel=0)   # tread blocks
    a.lathe([(0, -.026), (.05, -.026), (.05, .026), (0, .026)], 'y', 'steel', segs=12, center=(0, -.565, .335))
    a.box((0, -.54, .27), (.10, .02, .04), 'dark', bevel=.003)                          # the wheel's carrier
    for s in (-1, 1):
        x = s * .105
        a.box((x, -.44, .335), (.045, .085, .09), 'jerry', bevel=.005)
        a.box((x, -.44, .3815), (.03, .025, .006), 'dark', bevel=0)                    # handle
        a.box((x + s * .0228, -.44, .335), (.002, .06, .06), 'jerry', bevel=0)          # pressed X panel
        a.box((x, -.44, .335), (.047, .087, .006), 'dark', bevel=0)                     # strap
    a.box((0, -.40, .31), (.08, .06, .04), 'wood', bevel=.004)
    a.cyl((-.10, -.36, .315), 'x', .02, .02, .20, 'tarp', segs=10)
    _whip(a, .14, -.52, .29, .36)
    save(a, ground_ao=.09)

# ======================================================================= towed field gun
def field_gun(save, name='FieldGun'):
    """A towed howitzer in firing position: split trail spread on spades, a sloped gun shield, the tube along +Y
    (slightly elevated) with recoil cylinders and a muzzle brake, wheels baked in. The crew is drawn apart."""
    a = Asset(name)
    elev = Vector((0, 1, .11)).normalized()
    trun = Vector((0, -.05, .30))                                   # trunnion
    def on_gun(t, up=0., side=0.):
        return trun + elev * t + Vector((side, 0, up))
    # Axle, carriage and cradle.
    a.cyl((-.31, -.07, .13), 'x', .022, .022, .62, 'dark', segs=10, bevel=0)
    a.box((0, -.06, .20), (.20, .24, .10), 'paint', bevel=.01)
    a.box((0, -.04, .265), (.12, .18, .07), 'edge', bevel=.008)
    for s in (-1, 1):
        # Wheels: tyre, steel disc and hub.
        c = (s * .30, -.07, .13)
        a.lathe([(.085, -.03), (.118, -.032), (.13, -.02), (.13, .02), (.118, .032), (.085, .03)], 'x', 'rubber', segs=20, center=c)
        a.lathe([(0, -.026), (.085, -.026), (.085, .026), (0, .03)], 'x', 'steel', segs=16, center=c)
        a.cyl((s * .30 + s * .03, -.07, .13), (s, 0, 0), .028, .022, .018, 'dark', segs=10)
        # Split trail legs: box-section beams to the spades, a handspike ring and a spade at each end.
        root, tip = Vector((s * .08, -.14, .19)), Vector((s * .25, -.60, .05))
        a.beam(root, tip, .03, 'paint', segs=4)
        a.prism([(s * .21, -.63), (s * .30, -.60), (s * .29, -.57), (s * .20, -.60)], 'z', -.02, .08, 'steel', bevel=.003)
        a.cyl((s * .23, -.55, .065), 'z', .022, .022, .012, 'dark', segs=10, bevel=0)
        # Shield wings angled back from the main plate.
        a.prism([(s * .25, .115), (s * .34, .04), (s * .33, .03), (s * .24, .105)], 'z', .10, .30, 'paint', bevel=.003)
        # Recuperator and buffer cylinders above and beside the tube.
        a.cyl(tuple(on_gun(-.10, .045, s * .028)), elev, .019, .019, .50, 'paint', segs=10)
    # Main shield plate: a top notch for the tube, a sight window on the left.
    a.prism([(-.25, .10), (.25, .10), (.25, .27), (.19, .31), (.045, .31), (.045, .27), (-.045, .27), (-.045, .31), (-.19, .31), (-.25, .27)],
            'y', .105, .125, 'paint', bevel=.004)
    a.box((-.12, .127, .25), (.05, .004, .03), 'dark', bevel=0)
    a.box((0, .118, .06), (.40, .01, .07), 'edge', bevel=.003)                               # lower apron
    # The tube: breech ring, barrel, thicker forward section, double-baffle muzzle brake.
    a.box(tuple(on_gun(-.17)), (.09, .11, .085), 'dark', bevel=.008)
    a.cyl(tuple(on_gun(-.12)), elev, .036, .033, .30, 'paint', segs=14)
    a.cyl(tuple(on_gun(.18)), elev, .028, .026, .58, 'paint', segs=14)
    a.cyl(tuple(on_gun(.76)), elev, .036, .036, .07, 'dark', segs=12)
    for t in (.765, .815):
        a.box(tuple(on_gun(t)), (.09, .02, .05), 'dark', bevel=.003)
    # Elevating hand-wheel, sight on the left, ammunition crate by the trail.
    a.cyl((-.12, -.08, .23), 'x', .035, .035, .012, 'steel', segs=12, bevel=0)
    a.box((-.075, -.02, .35), (.03, .07, .04), 'dark', bevel=.004)
    a.box((-.075, .016, .355), (.022, .003, .022), 'optic', bevel=0)
    a.box((.12, -.36, .035), (.12, .07, .07), 'wood', bevel=.005)
    a.box((.12, -.36, .072), (.122, .072, .006), 'edge', bevel=0)
    save(a, ground_ao=.07)

# ======================================================================= mortar
def mortar(save, name='Mortar'):
    """The squad mortar set up: round baseplate, tube raised toward +Y on a bipod with its elevating screw, shock
    absorbers and sight; an open ammunition case beside it. Built large (the renderer draws it at .09)."""
    a = Asset(name)
    base = Vector((0, -.08, .04))
    axis = Vector((0, .27, .51)).normalized()
    # Baseplate: a ribbed disc with a ball socket.
    a.cyl((0, -.06, 0), 'z', .17, .155, .035, 'dark', segs=20)
    for k in range(6):
        ang = k / 6 * math.tau + .3
        a.box((math.cos(ang) * .09, -.06 + math.sin(ang) * .09, .04), (.16 if k % 3 == 0 else .12, .02, .02), 'steel', bevel=0)
    a.ellipsoid(tuple(base), (.05, .05, .04), 'dark', segs=10, rings=6)
    # Tube with its base cap and muzzle ring.
    a.cyl(tuple(base), axis, .048, .044, .07, 'dark', segs=14)
    a.cyl(tuple(base + axis * .07), axis, .042, .040, .50, 'paint', segs=14)
    a.cyl(tuple(base + axis * .57), axis, .047, .047, .025, 'dark', segs=14)
    collar = base + axis * .40
    a.cyl(tuple(collar - axis * .03), axis, .055, .055, .06, 'dark', segs=12)
    for s in (-1, 1):
        # shock absorbers either side of the collar
        a.cyl(tuple(collar + Vector((s * .06, 0, 0)) - axis * .06), axis, .016, .016, .12, 'steel', segs=8)
        # bipod legs with feet
        foot = Vector((s * .15, .19, .0))
        a.beam(tuple(foot), tuple(collar + Vector((s * .02, -.02, -.04))), .013, 'dark')
        a.box(tuple(foot + Vector((0, 0, .008))), (.04, .05, .016), 'dark', bevel=.003)
    # elevating screw and traverse handle, the cross chain between the legs
    a.beam((0, .17, .07), tuple(collar + Vector((0, -.02, -.05))), .016, 'steel')
    a.cyl((0, .17, .07), 'x', .008, .008, .10, 'dark', segs=6)
    a.beam((-.11, .185, .08), (.11, .185, .08), .005, 'steel')
    # sight on the left of the collar
    a.box(tuple(collar + Vector((-.075, .0, .02))), (.04, .05, .06), 'dark', bevel=.004)
    a.box(tuple(collar + Vector((-.075, .027, .035))), (.03, .004, .022), 'optic', bevel=0)
    # open ammunition case with three bombs
    a.box((.25, -.13, .035), (.17, .22, .07), 'wood', bevel=.005)
    a.box((.25, -.13, .072), (.15, .20, .004), 'dark', bevel=0)
    for k in range(3):
        x = .20 + k * .05
        a.cyl((x, -.22, .09), 'y', .02, .02, .13, 'edge', segs=10, bevel=0)
        a.cyl((x, -.09, .09), 'y', .02, .004, .05, 'brass', segs=10, bevel=0)
    save(a, ao_radius=.06)

# ======================================================================= drones
def recon_drone(save, name='ReconDrone'):
    """A quadcopter: a slim faceted body, four arms in an X to motor pods with two-blade rotors, a gimballed camera
    under the nose, landing skids. Plan: a clean X that reads at a dozen pixels."""
    a = Asset(name)
    body = [(-.075, .24), (.075, .24), (.11, .13), (.11, -.17), (.07, -.25), (-.07, -.25), (-.11, -.17), (-.11, .13)]
    a.prism(body, 'z', -.035, .045, 'paint', bevel=.012, inset=(.86, .9))
    a.prism([(-.05, .14), (.05, .14), (.075, -.12), (-.075, -.12)], 'z', .045, .07, 'edge', bevel=.008, inset=(.8, .85))
    a.box((0, -.17, .06), (.07, .08, .025), 'dark', bevel=.004)                  # battery
    a.cyl((0, .04, .07), 'z', .022, .02, .012, 'steel', segs=12)                  # GPS puck
    a.ellipsoid((0, .19, -.055), (.042, .042, .042), 'dark', segs=12, rings=8)   # camera ball
    a.box((0, .225, -.055), (.03, .006, .024), 'optic', bevel=0)
    for sx in (-1, 1):
        for sy, y in ((1, .29), (-1, -.31)):
            m = Vector((sx * .335, y, .05))
            a.beam((sx * .07, sy * .09, .02), tuple(m + Vector((0, 0, -.01))), .018, 'paint', segs=6)
            a.cyl(tuple(m + Vector((0, 0, -.03))), 'z', .036, .032, .06, 'dark', segs=12)
            a.cyl(tuple(m + Vector((0, 0, .03))), 'z', .012, .012, .012, 'steel', segs=8, bevel=0)
            ang = (.6 if sx * sy > 0 else -.6)
            c, s = math.cos(ang), math.sin(ang)
            before = set(a.bm.verts)
            for k in (-1, 1):
                a.box(tuple(m + Vector((.08 * k, 0, .042))), (.15, .024, .004), 'polymer', bevel=0)
            # the boxes are axis-aligned: turn the two blades about the hub after building
            for v in [v for v in a.bm.verts if v not in before]:
                d = v.co - m
                v.co = m + Vector((d.x * c - d.y * s, d.x * s + d.y * c, d.z))
            a.box(tuple(m + Vector((0, 0, -.065))), (.012, .012, .03), 'dark', bevel=0)   # motor-pod leg
    for sx in (-1, 1):
        a.beam((sx * .06, .10, -.03), (sx * .085, .12, -.10), .007, 'dark')
        a.beam((sx * .06, -.12, -.03), (sx * .085, -.14, -.10), .007, 'dark')
        a.beam((sx * .085, .19, -.10), (sx * .085, -.21, -.10), .009, 'dark')
    save(a, ao_radius=.05)

def strike_drone(save, name='StrikeDrone'):
    """A one-way attack drone: a cropped delta wing with wingtip fins, a cigar fuselage with the warhead in the nose
    (the renderer's ammunition kit fits over it) and a pusher propeller at the tail."""
    a = Asset(name)
    a.lathe([(0, .44), (.03, .42), (.048, .36), (.056, .25), (.058, .0), (.055, -.22), (.042, -.30), (.03, -.33)], 'y', 'paint', segs=14, center=(0, 0, .02))
    a.lathe([(.0575, .25), (.0595, .255), (.0595, .29), (.0575, .295)], 'y', 'edge', segs=14, center=(0, 0, .02))   # warhead band
    for s in (-1, 1):
        # cropped delta, thin, with a second-tone control surface along the trailing edge
        a.prism([(s * .04, .24), (s * .50, -.20), (s * .50, -.27), (s * .04, -.27)], 'z', .0, .018, 'paint', bevel=.004)
        a.prism([(s * .10, -.268), (s * .46, -.268), (s * .46, -.29), (s * .10, -.29)], 'z', .002, .014, 'edge', bevel=0)
        # wingtip fins above and below
        a.prism([(-.27, -.07), (-.14, -.07), (-.10, .0), (-.27, .0)], 'x', s * .495 - .007, s * .495 + .007, 'edge', bevel=.002)
        a.prism([(-.27, .018), (-.10, .018), (-.15, .13), (-.25, .13)], 'x', s * .495 - .007, s * .495 + .007, 'edge', bevel=.002)
        a.box((s * .505, -.22, .02), (.004, .02, .01), 'tail' if s < 0 else 'optic', bevel=0)
    # engine, pusher prop (two blades, crossed), exhaust
    a.cyl((0, -.36, .02), 'y', .03, .022, .04, 'dark', segs=10)
    a.box((0, -.375, .02), (.012, .012, .20), 'polymer', bevel=0)
    a.box((0, -.378, .02), (.20, .012, .012), 'polymer', bevel=0)
    a.box((0, .0, .065), (.04, .10, .018), 'dark', bevel=.004)                     # engine air scoop
    save(a, ao_radius=.05)

# ======================================================================= civilian car
CAR_X, CAR_Y, CAR_WZ, CAR_R = .205, .31, .086, .087

def civilian_car(save, name='CivilianCar'):
    """A saloon for the city traffic (tinted per car): a low body with wheel arches, a tapered glasshouse with
    pillars and a roof, bumpers, lights, mirrors and handles; wheels baked in."""
    a = Asset(name)
    low = .075
    side = [(-.49, low), (-.505, .16), (-.49, .222), (-.31, .232), (.27, .226), (.47, .2), (.502, .145), (.49, low)]
    side += _arch(CAR_Y, CAR_WZ, CAR_R + .012, low) + _arch(-CAR_Y, CAR_WZ, CAR_R + .012, low)
    a.prism(side, 'x', -.215, .215, 'sheet', bevel=.012)
    # glasshouse: glass walls leaning in, a sheet roof, pillars along the corners
    gb, gt = .226, .335
    plan = [(-.20, -.29), (.20, -.29), (.20, .16), (-.20, .16)]
    a.prism(plan, 'z', gb, gt, 'glass', bevel=0, inset=(.86, .66))
    cx = 0; cy = sum(p[1] for p in plan) / 4
    roof = [(cx + (x - cx) * .86, cy + (y - cy) * .66) for (x, y) in plan]
    a.prism([(x * 1.01, cy + (y - cy) * 1.02) for (x, y) in roof], 'z', gt, gt + .014, 'sheet', bevel=.006)
    for (x0, y0), (x1, y1) in zip(plan, roof):
        a.beam((x0 * 1.005, y0, gb), (x1 * 1.01, y1, gt + .004), .008, 'sheet', segs=4)
    for s in (-1, 1):   # B pillars
        a.beam((s * .2, -.06, gb), (s * .172, -.065, gt + .004), .008, 'sheet', segs=4)
        # door shut lines, handles, mirrors, sills
        for y in (-.065, .16):
            a.box((s * .2155, y, .17), (.002, .004, .1), 'dark', bevel=0)
        for y in (-.02, -.2):
            a.box((s * .217, y, .2), (.004, .03, .008), 'steel', bevel=0)
        a.box((s * .24, .13, .245), (.04, .025, .028), 'sheet', bevel=.004)
        a.box((s * .218, 0, .09), (.006, .42, .02), 'polymer', bevel=0)
        # lights
        a.box((s * .15, .497, .17), (.09, .012, .035), 'lamp', bevel=.003)
        a.box((s * .16, -.5, .185), (.08, .012, .032), 'tail', bevel=.003)
        # wheels: tyre and hubcap
        for y in (CAR_Y, -CAR_Y):
            c = (s * CAR_X, y, CAR_WZ)
            a.lathe([(.055, -.022), (.08, -.022), (.087, -.012), (.087, .012), (.08, .022), (.055, .022)], 'x', 'rubber', segs=16, center=c)
            a.lathe([(0, -.018), (.056, -.018), (.056, .018), (0, .018)], 'x', 'steel', segs=12, center=c)
    # bumpers, grille, number plates
    a.box((0, .505, .1), (.42, .04, .045), 'polymer', bevel=.008)
    a.box((0, -.508, .1), (.42, .04, .045), 'polymer', bevel=.008)
    a.box((0, .5, .155), (.2, .01, .035), 'dark', bevel=.002)
    a.box((0, .53, .1), (.1, .004, .025), 'lamp', bevel=0)
    a.box((0, -.53, .1), (.1, .004, .025), 'lamp', bevel=0)
    save(a, ground_ao=.075, ao_radius=.07)

def build_all(save):
    ifv_hull(save); ifv_turret(save); scout(save); field_gun(save); mortar(save)
    recon_drone(save); strike_drone(save); civilian_car(save)
