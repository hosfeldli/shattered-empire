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

def scout(save, name='Scout'):
    """An open light-strike scout car: a low narrow tub between big flared fenders, a roll cage carrying a
    machine gun, two crew, a spare wheel and jerry cans at the back. Reads as fast and light from above."""
    a = Asset(name)
    low = .125
    # Tub: low and narrow between the wheels; the hood top passes .244 at y .36 (the renderer's team plates).
    a.prism([(-.53, low), (-.545, .24), (-.20, .25), (.10, .25), (.50, .24), (.535, .19), (.52, low)], 'x', -.185, .185, 'paint', bevel=.01)
    a.box((0, -.01, .115), (.30, .86, .03), 'dark', bevel=.003)                                  # skid plate / chassis
    for s in (-1, 1):
        for y in (SC_REAR, SC_FRONT):
            # flared fenders over each wheel, linked to the tub by a mudguard
            _fender(a, min(s * .18, s * .295), max(s * .18, s * .295), y, SC_WZ, SC_R + .014, SC_R + .036, low - .005)
            a.box((s * .205, y, .232), (.05, .14, .012), 'edge', bevel=.002)
            a.cyl((s * .12, y, SC_WZ), 'x', .02, .02, .10, 'dark', segs=8, bevel=0)              # suspension arm stub
        # side rails / nerf bars between the fenders, door cut-outs
        a.beam((s * .20, SC_REAR + .14, .16), (s * .20, SC_FRONT - .14, .16), .013, 'dark')
        a.box((s * .186, -.05, .215), (.004, .20, .03), 'dark', bevel=0)
        # headlights, tail lights
        a.box((s * .12, .525, .205), (.06, .02, .04), 'dark', bevel=.004)
        a.box((s * .12, .536, .205), (.045, .004, .028), 'lamp', bevel=0)
        a.box((s * .15, -.547, .21), (.04, .006, .02), 'tail', bevel=0)
    # Hood: louvres down the centre, a brush bar across the nose.
    for k in range(4):
        a.box((0, .17 + k * .045, .249 - k * .0012), (.14, .016, .008), 'grille', bevel=0)
    a.box((0, .53, .16), (.30, .03, .07), 'grille', bevel=.004)
    for x in (-.13, .13):
        a.beam((x, .545, .13), (x, .56, .25), .008, 'dark')
    a.beam((-.13, .56, .25), (.13, .56, .25), .008, 'dark')
    # Folding windscreen frame with a low glass pane.
    a.prism([(.10, .25), (.06, .33), (.066, .332), (.106, .252)], 'x', -.16, .16, 'glass', bevel=0)
    a.beam((-.165, .10, .25), (-.165, .06, .335), .006, 'dark'); a.beam((.165, .10, .25), (.165, .06, .335), .006, 'dark')
    a.beam((-.165, .06, .335), (.165, .06, .335), .006, 'dark')
    # Seats and the driver (left) with his wheel; the gunner stands at the cage gun behind.
    for x in (-.085, .085):
        a.box((x, -.04, .275), (.11, .10, .04), 'webbing', bevel=.008)
        a.box((x, -.095, .33), (.11, .025, .12), 'webbing', bevel=.006, taper=(1, 1))
    a.cyl((-.085, .045, .31), (0, -.5, 1), .03, .03, .008, 'dark', segs=12, bevel=0)
    _figure(a, -.085, -.04, .275, sitting=True, arms_to=(-.085, .04, .315))
    _figure(a, .085, -.05, .275, sitting=True)
    # Roll cage: front hoop, rear hoop, top rails and diagonals.
    cage = .43
    for s in (-1, 1):
        a.beam((s * .175, .07, .25), (s * .155, .02, cage - .01), .011, 'dark')
        a.beam((s * .175, -.33, .25), (s * .155, -.30, cage), .011, 'dark')
        a.beam((s * .155, .02, cage - .01), (s * .155, -.30, cage), .011, 'dark')
        a.beam((s * .175, -.33, .25), (s * .155, .02, cage - .01), .008, 'dark')
    a.beam((-.155, .02, cage - .01), (.155, .02, cage - .01), .011, 'dark')
    a.beam((-.155, -.30, cage), (.155, -.30, cage), .011, 'dark')
    a.beam((-.155, -.14, cage - .005), (.155, -.14, cage - .005), .01, 'dark')
    # Pintle machine gun on the cage's middle bar, firing forward over the cab; the gunner behind it.
    g = cage + .035
    a.beam((0, -.14, cage), (0, -.14, g - .012), .01, 'dark')
    a.box((0, -.125, g), (.034, .10, .036), 'dark', bevel=.004)
    a.cyl((0, -.075, g + .002), 'y', .012, .012, .07, 'dark', segs=8)
    a.cyl((0, -.005, g + .002), 'y', .0065, .0065, .13, 'dark', segs=8, bevel=0)
    a.cyl((0, .125, g + .002), 'y', .009, .008, .022, 'dark', segs=8)
    a.box((-.03, -.12, g - .006), (.03, .05, .04), 'edge', bevel=.004)                       # ammo can
    _figure(a, 0, -.24, .26, arms_to=(0, -.175, g - .005))
    # Rear deck: spare wheel standing up, two jerry cans, an ammo crate, a whip antenna.
    a.lathe([(.05, -.03), (.082, -.03), (.088, -.018), (.088, .018), (.082, .03), (.05, .03)], 'y', 'rubber', segs=16, center=(0, -.53, .29))
    a.lathe([(0, -.025), (.05, -.025), (.05, .025), (0, .025)], 'y', 'steel', segs=12, center=(0, -.53, .29))
    for x in (-.13, .13):
        a.box((x, -.45, .295), (.06, .10, .09), 'paint' if x < 0 else 'edge', bevel=.006)
    a.box((0, -.42, .27), (.10, .06, .045), 'wood', bevel=.004)
    _whip(a, .16, -.50, .25, .34)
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
