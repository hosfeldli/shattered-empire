# Shattered Empires - construction site kit (fb/construct, 2026-12-26).
#   headless:  powershell -File tools/blender/run-headless.ps1 tools/blender/build_construction.py <Models dir> [names...]
#
# User: "work on the construction graphics and visuals, they should be improved" (buildings going up, turrets included).
# Instanced pieces the construction renderer (Runtime/Cities/CityRenderer.Construction.cs) lays round any structure
# under construction: the scaffold wraps the structure's bounds bay by bay and lift by lift, a tower crane stands at big
# sites, an excavator and a mixer truck work the early stages, workers in hard hats and hi-vis vests hammer, carry and
# weld, the plot is fenced with mesh panels, and materials stand in stacks by the gate.
#
# Frame: modelled in METRES (the renderer draws them at 1/25, WorldScale.MetresPerUnit), origin at the bottom centre,
# +Y forward (Unity +Z), +X right, Z up. Every piece is on the vertex-colour path (palette x baked AO, no atlas), so
# a site costs no texture lookups beyond the master materials.
#   Cn_bay        one scaffold bay of one lift: 2.5 m along X, 2.0 m tall, 0.8 m deep (+Y outward, y = 0 the building
#                 side): four standards, ledgers, transoms, a plank deck at the foot, a guard rail and toe board outside
#   Cn_bay_brace  the same bay with a facade brace across its outer face
#   Cn_net        debris netting over the outer face of one bay (a slightly sagging dusty green sheet)
#   Cn_fence      a mesh fence panel 3.5 m long, 2.0 m tall, on two concrete feet
#   Cn_mast       a tower crane mast section: square lattice 1.6 m wide, 10 m tall (stretched to the height needed)
#   Cn_slew       the crane's slewing top at the mast head: cab, 24 m jib (+Y) with its trolley, 7 m counter-jib with
#                 concrete counterweights, the apex and its pendant ties
#   Cn_hook       the hook block (hangs under the trolley; the cable is drawn as a box)
#   Cn_dig_base   an excavator's tracked undercarriage (4.6 m long)
#   Cn_dig_top    the excavator's house, boom, arm and bucket (the bucket down at the dig, +Y)
#   Cn_mixer      a concrete mixer truck (8.5 m), the drum tilted back
#   Cn_hut        a site cabin (6 x 2.4 x 2.6 m) with door, windows and steps
#   Cn_stack_a    a pallet of shrink-wrapped blocks beside a stack of cement bags
#   Cn_stack_b    a rebar bundle on timber bearers
#   Cn_stack_c    planks and formwork boards, with a few pipes
#   Cn_worker_a   a worker swinging a hammer (raised), Cn_worker_b the same at the blow; Cn_worker_c carrying a plank on
#                 the shoulder; Cn_worker_d kneeling with a welding torch (1.75 m standing)
import sys, os, math, random
sys.path.insert(0, os.path.dirname(os.path.abspath(__file__)) if '__file__' in globals() else r"D:/Projects/shattered_empires/tools/blender")
from se_meshkit import Asset, PAL, PLAIN, CONCRETE, SHEET, ARMOR, RUBBER, FABRIC, GLASS, SOIL, SKIN, WOOD

OUT = sys.argv[sys.argv.index('--') + 1] if '--' in sys.argv and len(sys.argv) > sys.argv.index('--') + 1 else os.path.join(os.getcwd(), 'out')
ONLY = set(sys.argv[sys.argv.index('--') + 2:]) if '--' in sys.argv else set()
os.makedirs(OUT, exist_ok=True)

PAL.update({
    'tube':    ((.58, .59, .57), SHEET),     # galvanised scaffold tube
    'tube2':   ((.50, .51, .49), SHEET),
    'plank':   ((.56, .45, .31), WOOD),      # scaffold boards (weathered spruce)
    'plank2':  ((.47, .37, .26), WOOD),
    'toe':     ((.60, .50, .20), SHEET),     # toe board ends painted in hazard yellow
    'net':     ((.30, .40, .30), FABRIC),    # debris netting, dusty green
    'fence':   ((.55, .56, .54), SHEET),
    'foot':    ((.50, .49, .46), CONCRETE),
    'crane':   ((.66, .53, .17), SHEET),     # tower crane paint (field yellow, never toy yellow)
    'crane2':  ((.52, .42, .15), SHEET),
    'weight':  ((.56, .55, .51), CONCRETE),
    'cab':     ((.70, .70, .66), SHEET),
    'glass':   ((.22, .28, .31), GLASS),
    'dark':    ((.20, .20, .19), ARMOR),
    'track':   ((.17, .17, .16), RUBBER),
    'dig':     ((.68, .54, .18), SHEET),     # excavator yellow
    'steel':   ((.42, .43, .42), ARMOR),
    'drum':    ((.72, .71, .66), SHEET),
    'drum2':   ((.62, .30, .18), SHEET),     # the drum's painted stripe
    'truck':   ((.60, .62, .60), SHEET),
    'tyre':    ((.13, .13, .12), RUBBER),
    'hut':     ((.62, .64, .60), SHEET),
    'hut2':    ((.44, .47, .45), SHEET),
    'block':   ((.60, .58, .53), CONCRETE),
    'wrap':    ((.74, .75, .72), FABRIC),    # shrink wrap over the blocks
    'bag':     ((.68, .64, .54), FABRIC),
    'rebar':   ((.42, .28, .19), ARMOR),     # rusty bar
    'timber':  ((.52, .42, .29), WOOD),
    'pipe':    ((.34, .36, .38), SHEET),
    'pallet':  ((.50, .41, .29), WOOD),
    'vest':    ((.86, .50, .12), FABRIC),    # hi-vis orange
    'vest2':   ((.78, .80, .30), FABRIC),    # hi-vis yellow
    'band':    ((.80, .80, .76), SHEET),     # reflective bands
    'work':    ((.26, .29, .33), FABRIC),    # work trousers
    'boot':    ((.17, .15, .13), RUBBER),
    'skin':    ((.80, .62, .48), SKIN),
    'hat':     ((.90, .90, .86), PLAIN),     # white hard hat
    'hat2':    ((.86, .66, .18), PLAIN),     # yellow hard hat
    'tool':    ((.30, .30, .30), ARMOR),
})

def save(a, ao=.35, rays=14):
    if ONLY and a.name not in ONLY: return a
    v, f = a.export(os.path.join(OUT, a.name + '.bytes'), ao_radius=ao, ao_rays=rays, ground_ao=None)
    print('[se] %-14s %5d verts %5d tris' % (a.name, v, f))
    return a

T = .06   # stylised tube radius (real 24 mm; thick enough to read at combat zoom)

def tube(a, p0, p1, r=T, key='tube'):
    a.beam(p0, p1, r, key, segs=4)

# ------------------------------------------------------------------ scaffold
def bay(name, brace):
    a = Asset(name)
    L, H, D = 2.5, 2.0, .8
    xs, ys = (-L / 2, L / 2), (0.05, D)
    for x in xs:
        for y in ys:
            tube(a, (x, y, 0), (x, y, H))                                     # standards
    for z in (H - .02,):
        for y in ys: tube(a, (-L / 2 - .05, y, z), (L / 2 + .05, y, z))      # ledgers
        for x in xs: tube(a, (x, 0, z), (x, D + .05, z), key='tube2')        # transoms
    tube(a, (-L / 2, D, 1.0), (L / 2, D, 1.0))                                # guard rail
    tube(a, (-L / 2, D, .5), (L / 2, D, .5), r=T * .8, key='tube2')           # mid rail
    # the deck at the foot of the lift: four boards with gaps, a toe board outside
    for k in range(4):
        y = .12 + k * .17
        a.box((0, y, .05), (L - .06, .15, .05), 'plank' if k % 2 == 0 else 'plank2', bevel=0)
    a.box((0, D + .02, .14), (L - .1, .03, .16), 'plank2', bevel=0)
    a.box((L / 2 - .2, D + .035, .14), (.3, .01, .14), 'toe', bevel=0)
    if brace:
        tube(a, (-L / 2, D + .07, .05), (L / 2, D + .07, H - .05), r=T * .9, key='tube2')
    return save(a, ao=.5)

def net():
    a = Asset('Cn_net')
    L, H = 2.5, 2.0
    # a sheet in five vertical strips, sagging a little between the ties
    for k in range(5):
        x0 = -L / 2 + k * L / 5
        sag = .04 + .03 * ((k * 7) % 3) / 2
        a.box((x0 + L / 10, .95 + sag * .5, H / 2), (L / 5 + .01, .02, H - .05), 'net', bevel=0)
    for z in (.1, H - .1):
        a.box((0, .93, z), (L, .03, .05), 'net', bevel=0)
    return save(a, ao=.3)

def fence():
    a = Asset('Cn_fence')
    L, H = 3.5, 2.0
    for x in (-L / 2 + .05, L / 2 - .05):
        tube(a, (x, 0, .12), (x, 0, H), r=.035, key='fence')
        a.box((x, 0, .07), (.7, .22, .14), 'foot', bevel=.02)
    for z in (.15, H - .03):
        tube(a, (-L / 2 + .05, 0, z), (L / 2 - .05, 0, z), r=.035, key='fence')
    # the mesh: thin wires (opaque, so sparse)
    for k in range(1, 12):
        x = -L / 2 + .05 + k * (L - .1) / 12
        a.box((x, 0, (H + .15) / 2), (.012, .012, H - .18), 'fence', bevel=0)
    for k in range(1, 6):
        z = .15 + k * (H - .18) / 6
        a.box((0, 0, z), (L - .1, .012, .012), 'fence', bevel=0)
    return save(a, ao=.3)

# ------------------------------------------------------------------ tower crane
def mast():
    a = Asset('Cn_mast')
    W, H, step = 1.6, 10.0, 1.6
    c = [(-W / 2, -W / 2), (W / 2, -W / 2), (W / 2, W / 2), (-W / 2, W / 2)]
    for (x, y) in c: tube(a, (x, y, 0), (x, y, H), r=.09, key='crane')
    n = int(H / step)
    for i in range(n):
        z0, z1 = i * step, (i + 1) * step
        for s in range(4):
            (x0, y0), (x1, y1) = c[s], c[(s + 1) % 4]
            if i % 2 == 0: tube(a, (x0, y0, z0), (x1, y1, z1), r=.05, key='crane2')
            else: tube(a, (x1, y1, z0), (x0, y0, z1), r=.05, key='crane2')
            tube(a, (x0, y0, z1), (x1, y1, z1), r=.045, key='crane2')
    return save(a, ao=.6)

def slew():
    a = Asset('Cn_slew')
    # the slewing ring and turntable
    a.cyl((0, 0, 0), 'z', 1.1, 1.1, .5, 'crane2', segs=16)
    a.box((0, 0, .7), (1.8, 1.8, .4), 'crane', bevel=.03)
    # the operator's cab beside the mast head, windows to the jib
    a.box((1.35, .6, .9), (1.2, 1.6, 1.6), 'cab', bevel=.06)
    a.box((1.35, 1.41, 1.05), (1.0, .04, .9), 'glass', bevel=0)
    a.box((1.96, .7, 1.05), (.04, 1.2, .8), 'glass', bevel=0)
    # the jib: a triangular lattice along +Y, 24 m
    J, h, w = 24.0, 1.3, 1.1
    top, lo_l, lo_r = (0, 0, 1.0 + h), (-w / 2, 0, 1.0), (w / 2, 0, 1.0)
    def at(p, y): return (p[0], y, p[2])
    for p in (top, lo_l, lo_r): tube(a, at(p, .4), at(p, J), r=.08, key='crane')
    seg = 2.0
    for i in range(int((J - .4) / seg)):
        y0, y1 = .4 + i * seg, .4 + (i + 1) * seg
        tube(a, at(lo_l, y0), at(top, y1), r=.045, key='crane2')
        tube(a, at(lo_r, y0), at(top, y1), r=.045, key='crane2')
        tube(a, at(lo_l, y1), at(lo_r, y1), r=.045, key='crane2')
    # the jib tip, the trolley about two thirds out
    a.box((0, J, 1.0 + h * .5), (w + .2, .3, h + .2), 'crane', bevel=.02)
    a.box((0, 15.0, .78), (.9, 1.2, .35), 'dark', bevel=.03)
    # the counter-jib (-Y) with its concrete blocks and walkway rails
    C = 7.0
    for x in (-w / 2, w / 2): tube(a, (x, -.4, 1.0), (x, -C, 1.0), r=.09, key='crane')
    for i in range(4):
        y = -.8 - i * 1.6
        tube(a, (-w / 2, y, 1.0), (w / 2, y - .8, 1.0), r=.045, key='crane2')
    for k in range(3):
        a.box((0, -C + .7 + k * .95, .2), (1.8, .85, 1.6), 'weight', bevel=.05)
    for x in (-w / 2 - .1, w / 2 + .1): tube(a, (x, -.4, 1.9), (x, -C + .5, 1.9), r=.03, key='tube')
    # the apex (cat head) and its pendant ties out to the jib and the counter-jib
    apex = (0, 0, 1.0 + h + 4.5)
    for p in ((-.6, -.6, 1.0 + h), (.6, -.6, 1.0 + h), (-.6, .6, 1.0 + h), (.6, .6, 1.0 + h)):
        tube(a, p, apex, r=.07, key='crane')
    tube(a, apex, (0, 14.0, 1.0 + h), r=.03, key='dark')
    tube(a, apex, (0, -C + .8, 1.9), r=.03, key='dark')
    return save(a, ao=.8)

def hook():
    a = Asset('Cn_hook')
    a.box((0, 0, .45), (.5, .25, .7), 'crane', bevel=.04)
    a.cyl((0, 0, .1), 'z', .08, .08, .3, 'steel', segs=8)
    a.prism([(-.12, -.05), (.12, -.05), (.12, -.25), (0, -.32), (-.12, -.25)], 'y', -.04, .04, 'steel', bevel=0)
    return save(a, ao=.2)

# ------------------------------------------------------------------ plant
def dig_base():
    a = Asset('Cn_dig_base')
    for s in (-1, 1):
        x = s * 1.05
        a.box((x, 0, .45), (.6, 4.4, .9), 'track', bevel=.18)
        a.box((x, 0, .5), (.45, 3.4, .35), 'dark', bevel=.04)
        for k in range(5): a.cyl((x - s * .3, -1.5 + k * .75, .3), 'x', .2, .2, .08, 'steel', segs=10)
    a.box((0, 0, .8), (1.6, 2.8, .35), 'dark', bevel=.05)
    a.cyl((0, 0, .95), 'z', .9, .9, .25, 'steel', segs=16)
    return save(a, ao=.6)

def dig_top():
    a = Asset('Cn_dig_top')
    # the house (engine behind, cab to the left of the boom) from the slew ring at z = 1.1
    a.box((.2, -.7, 1.75), (2.4, 2.2, 1.2), 'dig', bevel=.08)
    a.box((0, -1.9, 1.6), (2.4, .6, 1.0), 'weight', bevel=.1)
    a.box((-.6, .5, 2.15), (.95, 1.1, 1.65), 'dig', bevel=.06)
    a.box((-.6, 1.06, 2.35), (.8, .04, .9), 'glass', bevel=0)
    a.box((-1.08, .5, 2.35), (.04, .9, .8), 'glass', bevel=0)
    # boom up and out, the arm down into the dig, bucket curled
    b0, b1, b2 = (.45, .6, 1.7), (.45, 3.7, 4.0), (.45, 5.6, 1.0)
    a.beam(b0, b1, .28, 'dig', segs=8)
    a.beam(b1, b2, .2, 'dig', segs=8)
    a.beam((.45, 1.0, 1.9), (.45, 3.1, 3.4), .1, 'steel', segs=6)        # boom ram
    a.prism([(5.6 + y, 1.0 + z) for (y, z) in ((-.3, .2), (.4, .3), (.55, -.4), (0, -.75), (-.45, -.35))], 'x', 0, .9, 'dark', bevel=.02)
    return save(a, ao=.6)

def mixer():
    a = Asset('Cn_mixer')
    # chassis and wheels
    a.box((0, 0, .95), (.9, 7.8, .3), 'dark', bevel=.03)
    for y in (2.6, -1.4, -2.7):
        for s in (-1, 1): a.cyl((s * 1.05, y, .5), 'x', .5, .5, .35, 'tyre', segs=14)
    # the cab at the front (+Y)
    a.box((0, 3.3, 1.75), (2.4, 1.6, 1.9), 'truck', bevel=.1)
    a.box((0, 4.11, 2.15), (2.0, .04, .8), 'glass', bevel=0)
    for s in (-1, 1): a.box((s * 1.21, 3.4, 2.15), (.04, 1.0, .7), 'glass', bevel=0)
    a.box((0, 4.1, 1.15), (2.3, .15, .4), 'dark', bevel=.03)
    # the drum: a tilted double cone on its frame
    import mathutils
    before = len(a.bm.verts)
    a.lathe([(0., -2.6), (.7, -2.2), (1.15, -.8), (1.2, .2), (.95, 1.4), (.5, 2.2), (.45, 2.5), (0., 2.5)], 'y', 'drum', segs=18)
    a.bm.verts.ensure_lookup_table()
    rot = mathutils.Matrix.Rotation(math.radians(-12), 3, 'X')
    for v in a.bm.verts[before:]:
        v.co = rot @ v.co
        v.co.y += -.9; v.co.z += 2.3
    a.box((0, -.6, 2.35), (2.45, .35, .3), 'drum2', bevel=0)
    a.box((0, -3.6, 1.6), (.8, .6, .9), 'steel', bevel=.03)      # the chute
    a.box((0, 1.9, 1.4), (1.6, .3, .9), 'dark', bevel=.02)
    return save(a, ao=.6)

def hut():
    a = Asset('Cn_hut')
    a.box((0, 0, 1.4), (6.0, 2.4, 2.5), 'hut', bevel=.06)
    a.box((0, 0, 2.7), (6.1, 2.5, .12), 'hut2', bevel=.02)
    for x in (-1.8, .4, 1.9): a.box((x, 1.21, 1.6), (1.0, .04, .8), 'glass', bevel=0)
    a.box((-.8, 1.21, 1.2), (.85, .05, 2.0), 'hut2', bevel=0)
    a.box((-.8, 1.6, .2), (1.0, .7, .4), 'pallet', bevel=.02)
    for x in (-2.7, 2.7):
        for y in (-1.0, 1.0): a.box((x, y, .07), (.4, .4, .15), 'foot', bevel=.02)
    return save(a, ao=.6)

def stack_a():
    a = Asset('Cn_stack_a')
    a.box((0, 0, .07), (1.2, 1.0, .14), 'pallet', bevel=.01)
    a.box((0, 0, .6), (1.14, .96, .9), 'wrap', bevel=.05)
    for k in range(3):
        a.box((0, 0, .26 + k * .3), (1.1, .92, .22), 'block', bevel=.01)
    a.box((1.4, 0, .07), (1.2, 1.0, .14), 'pallet', bevel=.01)
    rnd = random.Random(4)
    for layer in range(4):
        for i in range(3):
            a.box((1.4 + (i - 1) * .36 + rnd.uniform(-.02, .02), rnd.uniform(-.05, .05), .2 + layer * .14), (.34, .9, .13), 'bag', bevel=.04)
    return save(a, ao=.35)

def stack_b():
    a = Asset('Cn_stack_b')
    for y in (-1.6, 0, 1.6): a.box((0, y, .08), (1.1, .16, .16), 'timber', bevel=.01)
    rnd = random.Random(9)
    for k in range(26):
        x = (k % 9 - 4) * .1 + rnd.uniform(-.02, .02); z = .2 + (k // 9) * .085
        a.beam((x, -2.4, z), (x + rnd.uniform(-.03, .03), 2.4, z), .03, 'rebar', segs=5)
    return save(a, ao=.3)

def stack_c():
    a = Asset('Cn_stack_c')
    for y in (-1.1, 1.1): a.box((0, y, .06), (1.2, .12, .12), 'timber', bevel=.01)
    for layer in range(5):
        for i in range(5):
            a.box(((i - 2) * .22, 0, .16 + layer * .065), (.2, 3.0 - layer * .1, .055), 'plank' if (i + layer) % 2 else 'plank2', bevel=0)
    for k in range(3):
        a.cyl((1.0, -1.4, .12 + k * .2), 'y', .1, .1, 2.8, 'pipe', segs=10)
    return save(a, ao=.35)

# ------------------------------------------------------------------ workers
def worker(name, pose, vest='vest', hat='hat'):
    a = Asset(name)
    rnd = random.Random(hash(name) & 1023)
    lean = {'a': 0., 'b': .18, 'c': .05, 'd': 0.}[pose]
    def L(p):   # lean the upper body forward (+Y) about the hips
        x, y, z = p
        if z > .95: y += (z - .95) * lean
        return (x, y, z)
    if pose == 'd':
        # kneeling: one knee down, the other foot forward, torso upright, the torch in both hands at the work
        a.limb((-.12, 0, .95 * .62), (-.12, -.35, .3), .075, .06, 'work', segs=6)
        a.limb((-.12, -.35, .3), (-.12, -.3, .05), .06, .05, 'work', segs=6)
        a.box((-.12, -.42, .05), (.12, .28, .09), 'boot', bevel=.02)
        a.limb((.12, 0, .95 * .62), (.12, .4, .52), .075, .06, 'work', segs=6)
        a.limb((.12, .4, .52), (.12, .42, .05), .06, .05, 'work', segs=6)
        a.box((.12, .5, .05), (.12, .28, .09), 'boot', bevel=.02)
        hip = .62
    else:
        hip = .95
        stride = {'a': .08, 'b': .14, 'c': .2}[pose]
        for s, f in ((-1, -stride), (1, stride)):
            a.limb((s * .1, 0, hip), (s * .1, f * .5, .48), .08, .065, 'work', segs=6)
            a.limb((s * .1, f * .5, .48), (s * .1, f, .06), .065, .05, 'work', segs=6)
            a.box((s * .1, f + .05, .05), (.12, .28, .09), 'boot', bevel=.02)
    z0 = hip
    # torso in a hi-vis vest with reflective bands, the head and hard hat
    a.box(L((0, 0, z0 + .3)), (.42, .26, .62), vest, bevel=.06)
    for zb in (.2, .38): a.box(L((0, 0, z0 + zb)), (.43, .27, .035), 'band', bevel=0)
    a.ellipsoid(L((0, 0, z0 + .7)), (.1, .11, .12), 'skin', segs=8, rings=5)
    hc = L((0, 0, z0 + .78))
    a.ellipsoid(hc, (.13, .145, .09), hat, segs=8, rings=4)
    a.cyl((hc[0], hc[1], hc[2] - .02), 'z', .16, .16, .025, hat, segs=8, bevel=0)
    sh = z0 + .55
    if pose in ('a', 'b'):
        # left arm forward steadying the work, the right swinging the hammer (up in a, down at the blow in b)
        a.limb(L((-.24, 0, sh)), L((-.26, .35, sh - .25)), .055, .045, vest, segs=6)
        if pose == 'a':
            el, hand = L((.26, .05, sh + .22)), L((.24, -.05, sh + .5))
            head = (hand[0], hand[1] - .02, hand[2] + .22)
        else:
            el, hand = L((.26, .25, sh - .05)), L((.24, .5, sh - .25))
            head = (hand[0], hand[1] + .26, hand[2] - .05)
        a.limb(L((.24, 0, sh)), el, .055, .045, vest, segs=6)
        a.limb(el, hand, .045, .04, 'skin', segs=6)
        a.beam(hand, head, .02, 'pallet', segs=5)
        a.box(head, (.16, .08, .08), 'tool', bevel=.01)
    elif pose == 'c':
        # a plank on the right shoulder, steadied by the right hand
        a.limb(L((-.24, 0, sh)), L((-.27, .05, sh - .45)), .055, .045, vest, segs=6)
        a.limb(L((.24, 0, sh)), L((.28, .12, sh + .12)), .055, .045, vest, segs=6)
        a.box(L((.2, .3, sh + .14)), (.2, 3.2, .05), 'plank', bevel=.006)
    else:
        # welding: both hands forward holding the torch; a dark visor down
        for s in (-1, 1): a.limb((s * .22, 0, sh), (s * .08, .38, sh - .2), .055, .045, vest, segs=6)
        a.beam((0, .38, sh - .2), (0, .62, sh - .32), .025, 'tool', segs=5)
        a.box((0, .1, z0 + .7), (.2, .06, .14), 'dark', bevel=.01)
    return save(a, ao=.12)

bay('Cn_bay', False); bay('Cn_bay_brace', True); net(); fence()
mast(); slew(); hook()
dig_base(); dig_top(); mixer(); hut()
stack_a(); stack_b(); stack_c()
worker('Cn_worker_a', 'a', 'vest', 'hat'); worker('Cn_worker_b', 'b', 'vest', 'hat')
worker('Cn_worker_c', 'c', 'vest2', 'hat2'); worker('Cn_worker_d', 'd', 'vest', 'hat2')
print('[se] construction kit ->', OUT)
