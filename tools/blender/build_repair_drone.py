# Repair Drone Team models (2026-12-23; the unit replaced the Support Truck, server/sim/repairDrones.js).
#   tools\blender\run-headless.ps1 tools/blender/build_repair_drone.py <models dir>
# Modelled in metres, Blender Z up and +Y forward (Unity +Z); the client scales them (UnitRenderer.RepairDrone.cs).
#   RepairDrone  the quadcopter airframe without its propellers: origin at the centre of the body, a camera gimbal
#                and a welding arm with its torch under the nose; motor hubs at (+-.40, +-.40, .085)
#   RepairRotor  one two-blade propeller, hub at the origin, spun by the client about its vertical axis
#   DroneCase    the open launch case on the ground with the controller's ground station (tablet on a stand and
#                an antenna mast): origin on the ground at the case centre, the hinge along the rear edge
import sys, os, math
sys.path.insert(0, os.path.dirname(os.path.abspath(__file__)))
from se_meshkit import Asset

out = sys.argv[sys.argv.index('--') + 1] if '--' in sys.argv else os.path.join(os.getcwd(), 'out')
os.makedirs(out, exist_ok=True)
HUB = .40          # motor hub offset on both axes
HUB_Z = .085       # motor top (propeller plane)


def save(a, **kw):
    v, t = a.export(os.path.join(out, a.name + '.bytes'), **kw)
    print('[se] %-14s %6d verts %6d tris' % (a.name, v, t))


def quad():
    a = Asset('RepairDrone')
    # body: a low faceted shell (painted, takes the faction colour), a dark battery tray under it, a top cover plate
    a.prism([(-.17, -.035), (-.15, .045), (.13, .05), (.19, .0), (.15, -.04)], 'x', -.11, .11, 'paint', bevel=.01)
    a.box((0, -.01, .058), (.15, .2, .014), 'edge', bevel=.004)
    a.box((0, -.03, -.06), (.13, .22, .04), 'dark', bevel=.006)
    a.box((0, -.17, .02), (.05, .02, .03), 'lamp', bevel=.002)            # rear status light
    a.cyl((0, -.06, .07), (0, 0, 1), .012, .012, .05, 'steel', segs=8)     # GPS puck mast
    a.cyl((0, -.06, .1), (0, 0, 1), .03, .03, .012, 'dark', segs=12)
    # four arms (carbon tubes) to the motor pods, with landing legs under each motor
    for sx in (-1, 1):
        for sy in (-1, 1):
            a.beam((sx * .07, sy * .07, .01), (sx * HUB, sy * HUB, .03), .016, 'polymer', segs=8)
            a.cyl((sx * HUB, sy * HUB, .04), (0, 0, 1), .048, .042, .055, 'dark', segs=14, bevel=.003)   # motor bell
            a.cyl((sx * HUB, sy * HUB, HUB_Z - .012), (0, 0, 1), .014, .014, .02, 'steel', segs=8)       # shaft
            a.beam((sx * HUB, sy * HUB, .015), (sx * (HUB + .02), sy * (HUB + .02), -.13), .009, 'polymer', segs=6)
            a.box((sx * (HUB + .02), sy * (HUB + .02), -.135), (.03, .03, .012), 'rubber', bevel=.002)
            # prop guard ring segment on the outer side of each rotor (thin, painted)
            for k in range(5):
                ang = math.atan2(sy, sx) + (k - 2) * .32
                p0 = (sx * HUB + math.cos(ang - .16) * .2, sy * HUB + math.sin(ang - .16) * .2, HUB_Z - .02)
                p1 = (sx * HUB + math.cos(ang + .16) * .2, sy * HUB + math.sin(ang + .16) * .2, HUB_Z - .02)
                a.beam(p0, p1, .007, 'edge', segs=5)
    # camera gimbal under the nose
    a.cyl((0, .14, -.06), (1, 0, 0), .035, .035, .06, 'dark', segs=12)
    a.cyl((0, .17, -.06), (0, 1, 0), .018, .02, .02, 'optic', segs=10)
    # welding arm: a two-link arm folded down and forward, ending in a torch nozzle with a brass tip
    a.beam((.05, .05, -.07), (.07, .2, -.16), .012, 'steel', segs=8)
    a.beam((.07, .2, -.16), (.06, .3, -.22), .01, 'steel', segs=8)
    a.cyl((.06, .3, -.22), (0, .45, -.9), .016, .009, .07, 'dark', segs=10)
    a.cyl((.06, .33, -.28), (0, .45, -.9), .008, .005, .025, 'brass', segs=8)
    a.box((.05, .1, -.085), (.05, .06, .03), 'tail', bevel=.003)            # orange gas cartridge
    save(a, ao_radius=.05)


def rotor():
    a = Asset('RepairRotor')
    a.cyl((0, 0, 0), (0, 0, 1), .02, .016, .02, 'dark', segs=10)
    for s in (-1, 1):
        # a tapered blade pair, 0.36 m across, the tips slightly swept
        a.prism([(0.0, -.013 * s), (s * .17, -.008 * s), (s * .18, .004 * s), (.0, .013 * s)], 'z', -.004, .004, 'polymer', bevel=0)
    save(a, ao_radius=.02, ao_strength=.3)


def case():
    a = Asset('DroneCase')
    W, D, H = .62, .44, .2
    # hard case body (painted: faction colour), dark foam inside, latches and a carry handle
    a.box((0, 0, H * .5), (W, D, H), 'paint', bevel=.02)
    a.box((0, 0, H - .01), (W - .06, D - .06, .02), 'dark', bevel=.004)
    a.box((-.12, .02, H - .005), (.26, .3, .012), 'grille', bevel=.002)    # the empty drone cradle
    for sx in (-1, 1):
        a.box((sx * .2, D * .5 + .006, H * .72), (.05, .014, .04), 'steel', bevel=.003)
    a.box((0, D * .5 + .012, H * .45), (.16, .02, .025), 'dark', bevel=.006)
    # the lid, opened past vertical about the rear hinge: its side profile (y, z) rotated about (hy, hz)
    ang = math.radians(100)
    hy, hz = -D * .5, H
    def rot(y, z):
        return (hy + y * math.cos(ang) - z * math.sin(ang), hz + y * math.sin(ang) + z * math.cos(ang))
    a.prism([rot(0, 0), rot(D, 0), rot(D, .05), rot(0, .05)], 'x', -W * .5, W * .5, 'paint', bevel=.01)
    a.prism([rot(.03, -.012), rot(D - .03, -.012), rot(D - .03, 0), rot(.03, 0)], 'x', -W * .5 + .03, W * .5 - .03, 'dark', bevel=0)
    # ground station: a rugged tablet on a short stand beside the case, and a whip antenna on a tripod
    a.beam((W * .5 + .16, .05, 0), (W * .5 + .16, .05, .42), .014, 'steel', segs=6)
    for k in range(3):
        t = k / 3 * math.tau
        a.beam((W * .5 + .16, .05, .2), (W * .5 + .16 + math.cos(t) * .14, .05 + math.sin(t) * .14, 0), .01, 'steel', segs=5)
    a.box((W * .5 + .16, .02, .5), (.26, .03, .18), 'polymer', bevel=.012, taper=None)
    a.box((W * .5 + .16, .036, .5), (.22, .005, .14), 'optic', bevel=0)     # the lit screen
    a.beam((-W * .5 - .12, -.05, 0), (-W * .5 - .12, -.05, .95), .006, 'dark', segs=5)
    for k in range(3):
        t = k / 3 * math.tau + .5
        a.beam((-W * .5 - .12, -.05, .25), (-W * .5 - .12 + math.cos(t) * .12, -.05 + math.sin(t) * .12, 0), .008, 'steel', segs=5)
    a.box((-W * .5 - .12, -.05, .2), (.08, .06, .1), 'dark', bevel=.006)    # the radio
    save(a, ao_radius=.08, ground_ao=0.0)


quad()
rotor()
case()
