# Shattered Empires — the close-range soldier for the body cam (bodycam2, 2026-12-23).
#
#   headless: "<blender.exe>" -b --factory-startup --python-exit-code 1 --python tools/blender/build_soldier_close.py -- <models dir> [--roles 0,8]
#
# The body cam shows squad-mates a few metres from the lens, where the 4,500-triangle LOD0 of build_soldiers.py reads as
# blocky (a faceted body shell, four-sided fingers that read as mittens, hard-edged pouches and a flat sling). This builds
# the same men in more detail on the SAME skeleton (build_soldiers.make_rig, the same deform bones in the same order), so
# the baked animation SoldierAnim<r>.bytes drives it unchanged and every clip (idles, gaits, aim, fire, reloads, flinch,
# kneel, prone, deaths) plays on it:
#   - the clothed body shell at two subdivisions (was one, then collapsed to 60%), with fine fabric folds;
#   - the face sampled densely (no 87% collapse);
#   - gloved hands with three-jointed fingers and a thumb, knuckle padding and a cuff;
#   - soft kit (carrier, pouches, pack, helmet cover, boots) rounded by a subdivision over its bevels;
#   - the weapon with two-segment bevels, an optic with its bells and turrets, a charging handle, rail ribs and a real
#     sling strap hanging between its swivels.
# Written into the models directory, for each role:
#   SoldierClose<r>.bytes, SoldierCloseTeam<r>.bytes   the close figure and its team overlay (SEM2, as Soldier<r>)
#   SoldierArms<r>.bytes                                 the first-person cut: forearms, hands, lower sleeves and the weapon
# Triangle budget (docs/feedback/2026-12-18/progress/bodycam2.md): close figure + team <= 20,000; arms <= 7,000. The
# script prints the counts and fails if a role is over.
import bpy, sys, os, math, importlib
from mathutils import Vector, Matrix

HERE = os.path.dirname(os.path.abspath(__file__)) if '__file__' in globals() else r"D:/Projects/shattered_empires/tools/blender"
sys.path.insert(0, HERE)
BS = {'__name__': 'build_soldiers', '__file__': os.path.join(HERE, 'build_soldiers.py'), 'SE_NO_MAIN': True}
exec(compile(open(os.path.join(HERE, 'build_soldiers.py'), encoding='utf8').read(), 'build_soldiers.py', 'exec'), BS)
se_soldier, se_skin = BS['se_soldier'], BS['se_skin']
OUT = BS['OUT']
DEFORM = BS['DEFORM']
BUDGET, ARMS_BUDGET = 20000, 16000   # bodycam4: the first-person rifle (one man draws it)
PREVIEW = None
FP_PREVIEW = None
PREVIEW_FRAMES = (0,)

ORIG = {k: getattr(se_soldier, k) for k in ('cyl', 'blob', 'ring_on', 'weapon', 'head', 'pack', 'boot')}
SOFT = {'kit', 'kit2', 'webbing', 'uniform2', 'cover', 'cover2', 'boot', 'glove', 'rubber', 'balaclava'}
HARD = {'gun', 'polymer', 'steel', 'optic', 'glass', 'paint', 'hardhat', 'wood', 'fpblack', 'fpdark', 'fde', 'fplens', 'fpglint'}


# ---------------------------------------------------------------- finer primitives (the module's own, more segments)
def cyl(name, c, axis, r1, r2, L, key, bone=None, segs=12, bev=0):
    return ORIG['cyl'](name, c, axis, r1, r2, L, key, bone, max(8, int(segs * 1.5)), bev)


def blob(name, c, r, key, bone, segs=10, rings=7, shape=None):
    if segs < 24: segs, rings = int(segs * 1.7), int(rings * 1.7)
    return ORIG['blob'](name, c, r, key, bone, segs, rings, shape)


def ring_on(c, axis, rx, ry, n=12, p=2.2):
    return ORIG['ring_on'](c, axis, rx, ry, n * 2 if n <= 10 else n + n // 2, p)


def head(face='skin', glasses=True):
    ORIG['head'](face, glasses)
    for ob in se_soldier.COLL[0].objects:
        if ob.name.startswith('Head') and 'dec' in ob.modifiers: ob.modifiers['dec'].ratio = .42   # was .13


def body(bulk=1.0, sleeves=1.0):
    """build_soldiers' body shell at two subdivisions, with fine fabric folds (a displacement of soft noise)."""
    return BS_BODY(bulk, sleeves, levels=2)


def BS_BODY(bulk, sleeves, levels):
    b = bulk
    J = {
        'pelvis': ((0, -.006, .485), (.1 * b, .072 * b)),
        'waist':  ((0, -.002, .55), (.096 * b, .066 * b)),
        'chest':  ((0, .002, .64), (.116 * b, .079 * b)),
        'uchest': ((0, -.004, .712), (.126 * b, .075 * b)),
        'neckb':  ((0, -.006, .765), (.05, .048)),
        'neckt':  ((0, .004, .808), (.038, .038)),
    }
    sv = sleeves * b
    for s, n in ((1, 'R'), (-1, 'L')):
        J['sh' + n] = ((s * .13, -.008, .74), (.05 * sv, .048 * sv))
        J['ua' + n] = ((s * .146, .0, .66), (.038 * sv, .037 * sv))
        J['el' + n] = ((s * .16, .01, .565), (.033 * sv, .032 * sv))
        J['fa' + n] = ((s * .165, .025, .5), (.031 * sv, .03 * sv))
        J['wr' + n] = ((s * .17, .04, .405), (.027 * sv, .025 * sv))
        J['hip' + n] = ((s * .072, -.004, .44), (.066 * b, .07 * b))
        J['th' + n] = ((s * .076, .004, .36), (.06 * b, .062 * b))
        J['kn' + n] = ((s * .077, .02, .262), (.046 * b, .048 * b))
        J['ca' + n] = ((s * .078, .004, .19), (.045 * b, .05 * b))
        J['an' + n] = ((s * .078, .0, .1), (.042 * b, .044 * b))
    E = [('pelvis', 'waist'), ('waist', 'chest'), ('chest', 'uchest'), ('uchest', 'neckb'), ('neckb', 'neckt')]
    for n in 'RL':
        E += [('uchest', 'sh' + n), ('sh' + n, 'ua' + n), ('ua' + n, 'el' + n), ('el' + n, 'fa' + n), ('fa' + n, 'wr' + n),
              ('pelvis', 'hip' + n), ('hip' + n, 'th' + n), ('th' + n, 'kn' + n), ('kn' + n, 'ca' + n), ('ca' + n, 'an' + n)]
    names = list(J)
    me = bpy.data.meshes.new('Body')
    me.from_pydata([J[k][0] for k in names], [(names.index(a), names.index(c)) for a, c in E], [])
    ob = bpy.data.objects.new('Body', me); se_soldier.COLL[0].objects.link(ob)
    sk = ob.modifiers.new('skin', 'SKIN'); sk.use_smooth_shade = True; sk.branch_smoothing = .4
    for i, k in enumerate(names): me.skin_vertices[0].data[i].radius = J[k][1]
    me.skin_vertices[0].data[names.index('pelvis')].use_root = True
    sub = ob.modifiers.new('sub', 'SUBSURF'); sub.levels = levels; sub.render_levels = levels
    # fabric folds: a fine soft noise along the normals (creases round the joints read at a few metres)
    tex = bpy.data.textures.get('se_folds') or bpy.data.textures.new('se_folds', 'CLOUDS')
    tex.noise_scale = .022; tex.noise_depth = 1
    dsp = ob.modifiers.new('folds', 'DISPLACE'); dsp.texture = tex; dsp.strength = .0028; dsp.mid_level = .5
    dsp.texture_coords = 'LOCAL'
    dg = bpy.context.evaluated_depsgraph_get()
    nm = bpy.data.meshes.new_from_object(ob.evaluated_get(dg))
    ob.modifiers.clear(); old = ob.data; ob.data = nm; bpy.data.meshes.remove(old)
    nm.materials.clear(); nm.materials.append(se_soldier.mat('uniform')); nm.materials.append(se_soldier.mat('uniform~sleeve'))
    for p in nm.polygons:
        p.use_smooth = True
        c = p.center
        if abs(c.x) > .135 and .4 < c.z < .538: p.material_index = 1
    return ob


# ---------------------------------------------------------------- hands: gloved, with jointed fingers
def hand(sx, el, wr):
    """A gloved hand closed round a grip: a shaped palm, four fingers in three joints each curled round the grip (forward),
    the thumb wrapped over them from the other side, knuckle padding and a cuff over the sleeve."""
    wrist = Vector(wr); d = (wrist - Vector(el)).normalized()
    fwd = Vector((0, 1, 0)); fwd = (fwd - d * fwd.dot(d)).normalized()
    pn = -sx * d.cross(fwd).normalized()
    bone = 'forearm.' + ('R' if sx > 0 else 'L')
    import bmesh
    bm = bmesh.new(); bmesh.ops.create_uvsphere(bm, u_segments=14, v_segments=10, radius=1)
    c = wrist + d * .03 + pn * .002
    for v in bm.verts:
        x, y, z = v.co
        w = 1 + .1 * z - .08 * max(0, -z) ** 2
        v.co = c + fwd * x * .023 * w + pn * y * .014 * (1 - .25 * max(0, y)) + d * z * .03
    se_soldier.to_obj('Palm', bm, 'glove', bone)
    gc = wrist + d * .062 + pn * .011
    for i, (f, r, sweep) in enumerate(((.016, .0068, 1.0), (.0055, .0072, 1.0), (-.0055, .0069, .97), (-.0158, .006, .9))):
        rings = []
        K = 9
        for k in range(K):
            t = k / (K - 1)
            a = math.radians(-35 + 215 * sweep * t)
            ctr = gc + fwd * f + (-pn * math.cos(a) + d * math.sin(a)) * .0185
            tan = (pn * math.sin(a) + d * math.cos(a)).normalized()
            knuckle = 1 + .1 * math.exp(-((t - .33) / .07) ** 2) + .08 * math.exp(-((t - .66) / .07) ** 2)
            rr = r * (1 - .2 * t) * knuckle
            if k == K - 1: rr *= .7   # the rounded finger tip
            rings.append(ORIG['ring_on'](tuple(ctr), tuple(tan), rr, rr * .9, 8, 2.2))
        se_soldier.loft('Finger', rings, 'glove', bone)
        # knuckle pad on the back of the hand over each finger's first joint
        a = math.radians(-35)
        kp = gc + fwd * f + (-pn * math.cos(a) + d * math.sin(a)) * .0225
        se_soldier.rbox('Knuckle', tuple(kp), (.009, .006, .007), 'rubber', bone, .002, 1)
    t0 = wrist + d * .022 + fwd * .02 + pn * .01
    t1 = gc + fwd * .024 + pn * .016 - d * .006
    t2 = gc + fwd * .012 + pn * .02 + d * .008
    t3 = gc + fwd * .006 + pn * .021 + d * .016
    rings = [ORIG['ring_on'](tuple(p), tuple(t), r, r, 8, 2.2) for p, t, r in
             ((t0, t1 - t0, .0078), ((t0 + t1) * .5, t1 - t0, .0076), (t1, t2 - t0, .0068), (t2, t3 - t1, .0058), (t3, t3 - t2, .0042))]
    se_soldier.loft('Thumb', rings, 'glove', bone)
    rings = [ORIG['ring_on'](tuple(wrist + d * o), tuple(d), r, r * .92, 16, 2.2) for o, r in ((-.014, .031), (-.004, .0315), (.009, .029))]
    se_soldier.loft('Cuff', rings, 'glove', bone, False, False)


# ---------------------------------------------------------------- the weapon: more parts, a real sling
def weapon(kind, o):
    coll = se_soldier.COLL[0]
    before = set(coll.objects)
    ORIG['weapon'](kind, o)
    made = [ob for ob in coll.objects if ob not in before]
    if kind in ('pistol', 'launcher'): return
    for ob in made:
        if ob.name.startswith('Sling'): bpy.data.objects.remove(ob, do_unlink=True)
    o = Vector(o)
    def B(n, c, s, k='gun', bev=.0015): return se_soldier.rbox(n, tuple(o + Vector(c)), s, k, 'weapon', bev, 2)
    def C(n, c, ax, r1, r2, L, k='gun', segs=12): return ORIG['cyl'](n, tuple(o + Vector(c)), ax, r1, r2, L, k, 'weapon', segs)
    # the sling: a flat strap from the rear swivel on the stock, sagging under the gun to the front swivel
    rear, front = Vector((-.014, -.15, -.02)), Vector((-.014, .13, -.006))
    rings = []
    for k in range(15):
        t = k / 14
        p = rear.lerp(front, t) + Vector((0, 0, -.075 * math.sin(math.pi * t) ** 1.2))
        tng = (front - rear) + Vector((0, 0, -.075 * math.pi * math.cos(math.pi * t) * 1.2))
        side = Vector((1, 0, 0)); up = tng.normalized().cross(side).normalized()
        q = o + p
        rings.append([tuple(q + side * .0015 + up * .0065), tuple(q - side * .0015 + up * .0065), tuple(q - side * .0015 - up * .0065), tuple(q + side * .0015 - up * .0065)])
    se_soldier.loft('SlingStrap', rings, 'webbing', 'weapon', True, True, False)
    C('SwivelR', tuple(rear + Vector((.008, 0, .002))), (1, 0, 0), .004, .004, .006, 'steel', 8)
    C('SwivelF', tuple(front + Vector((.008, 0, .002))), (1, 0, 0), .004, .004, .006, 'steel', 8)
    if kind == 'ak':
        B('DustCover', (0, -.01, .028), (.022, .12, .008), 'gun')
        B('Charging', (.016, .03, .016), (.008, .012, .006), 'steel')
        return
    # the optic (rifle, carbine): objective and ocular bells, the two turrets, flip caps
    C('Objective', (0, .03, .05), (0, 1, 0), .0165, .0175, .016, 'gun', 16)
    C('Ocular', (0, -.026, .05), (0, 1, 0), .0165, .016, .014, 'gun', 16)
    C('TurretTop', (0, .008, .063), (0, 0, 1), .0062, .0062, .008, 'gun', 12)
    C('TurretSide', (.013, .008, .05), (1, 0, 0), .0062, .0062, .008, 'gun', 12)
    B('FlipCap', (0, .049, .064), (.03, .003, .012), 'polymer')
    # receiver details: charging handle, ejection port and its cover, forward assist, rail ribs on the handguard
    B('Charging', (0, -.075, .03), (.02, .012, .006), 'gun')
    B('Port', (.0135, .0, .012), (.002, .035, .011), 'polymer', 0)
    C('Assist', (.012, -.03, .022), (0, 1, 0), .004, .004, .012, 'steel', 8)
    for k in range(9): B('RailRib', (0, -.05 + k * .019, .034), (.013, .004, .004), 'gun', 0)
    for sx in (-1, 1):
        for k in range(4): B('Vent', (sx * .0195, .1 + k * .022, .014), (.002, .012, .005), 'polymer', 0)


# ---------------------------------------------------------------- bodycam4: the first-person rifle (SoldierArms only)
# (2026-12-23, coordinator: "the first-person rifle is still a blocky grey shape ... a real model at first-person detail")
# The man's own AR-pattern rifle or carbine as he sees it from the stock: a matte black upper and lower with a full-length
# top rail, an octagonal free-float handguard with M-LOK slots, a gas block, barrel and a pronged flash hider (the carbine a
# suppressor), a curved dark-earth polymer magazine, grip and stock with a cheek riser and rubber butt pad, a low-power
# variable optic on a cantilever mount (bells, power ring, turrets, a blue-green coated objective and a bright rear lens that
# catches the sky: the glint), folded back-up sights, charging handle, ejection port cover and a webbing sling. Same layout
# and grips as the close figure's weapon (the hands, the sight point in BodyCam.OverSight and the animation are unchanged).
# Only in the first-person cut: the squad-mates keep the close figure's weapon.
FP_PAL = {
    'fpblack': ((.075, .076, .08), 'PLAIN', .55, .1, .65),   # anodised and phosphate black, edges worn to grey metal
    'fpdark': ((.035, .035, .037), 'PLAIN', .3, 0, 0),       # slots, ports and bores
    'fde': ((.36, .29, .20), 'ARMOR', .5, .1, .35),           # dark-earth polymer furniture
    'fplens': ((.10, .26, .30), 'GLASS', .15, 0, 0),          # coated objective
    'fpglint': ((.17, .25, .29), 'GLASS', 0, 0, 0),           # the ocular lens: dark coated glass that catches the sky (GLASS sheen)
}
FP_KINDS = ('rifle', 'carbine')


def fp_rifle(kind, o):
    se_soldier.PAL.update(FP_PAL)
    o = Vector(o); L = .82 if kind == 'carbine' else 1.0
    made = []
    def B(n, c, s, k='fpblack', bev=.0012, segs=2, taper=None):
        made.append(se_soldier.rbox(n, tuple(o + Vector(c)), s, k, 'weapon', bev, segs, taper)); return made[-1]
    def C(n, c, ax, r1, r2, Ln, k='fpblack', segs=16, bev=0):
        made.append(ORIG['cyl'](n, tuple(o + Vector(c)), ax, r1, r2, Ln, k, 'weapon', segs, bev)); return made[-1]
    def LOFT(n, pts, rx, ry, k, nn=12, p=2.2, cap0=True, cap1=True):
        rings = []
        for i, pt in enumerate(pts):
            a, b = Vector(pts[max(i - 1, 0)]), Vector(pts[min(i + 1, len(pts) - 1)])
            rings.append(ORIG['ring_on'](tuple(o + Vector(pt)), tuple(b - a), rx[i] if isinstance(rx, (list, tuple)) else rx,
                                         ry[i] if isinstance(ry, (list, tuple)) else ry, nn, p))
        made.append(se_soldier.loft(n, rings, k, 'weapon', cap0, cap1)); return made[-1]
    # receivers
    B('Upper', (0, 0, .014), (.025, .15, .028), bev=.0016)
    B('Lower', (0, -.012, -.011), (.0235, .1, .022), bev=.0016)
    B('Magwell', (0, .03, -.026), (.0265, .044, .028), bev=.0018, taper=(1, .96))
    B('PortCover', (.0129, .006, .013), (.0014, .038, .012))
    B('Port', (.0123, .006, .0135), (.0012, .03, .007), 'fpdark', 0, 1)
    B('Deflector', (.0132, -.021, .019), (.005, .008, .011), bev=.0015)
    C('Assist', (.0105, -.03, .022), (.35, -1, 0), .0042, .0042, .012, segs=12)
    B('Charging', (0, -.08, .027), (.017, .014, .006))
    B('ChargeLatch', (-.009, -.084, .027), (.007, .008, .0055))
    B('Guard', (0, -.023, -.0335), (.007, .042, .003))
    B('Trigger', (0, -.02, -.027), (.003, .004, .011), 'steel', .0006, 1)
    C('Selector', (.0122, -.036, -.006), (1, 0, 0), .0036, .0036, .002, 'fpblack', 12)
    B('BoltCatch', (-.0125, .012, -.008), (.0016, .014, .008))
    # top rail with its cross slots, receiver to handguard tip
    rail0, rail1 = -.072, .072 + .15 * L
    B('Rail', (0, (rail0 + rail1) / 2, .0295), (.0125, rail1 - rail0, .004))
    n = int((rail1 - rail0) / .0105)
    for k in range(n): B('RailRib', (0, rail0 + .005 + k * .0105, .0327), (.0148, .0055, .0026), bev=.0005, segs=1)
    # free-float handguard: an octagon tube, M-LOK slots on the sides and bottom, a gas block at its end
    end = .072 + .15 * L
    LOFT('Handguard', [(0, .072, .013), (0, .076, .013), (0, end - .004, .013), (0, end, .013)],
         [.0185, .0205, .0205, .0195], [.0175, .0195, .0195, .0185], 'fpblack', 8, 2.0)
    for sx in (-1, 1):
        for k in range(3): B('Mlok', (sx * .0193, .095 + k * .035 * L, .006), (.003, .018, .005), 'fpdark', 0, 1)
    for k in range(3): B('MlokB', (0, .095 + k * .035 * L, -.0062), (.006, .018, .003), 'fpdark', 0, 1)
    C('Barrel', (0, end, .013), (0, 1, 0), .0057, .0057, .1 * L, segs=14)
    C('GasBlock', (0, end + .004, .013), (0, 1, 0), .0095, .0095, .012, segs=14)
    tip = end + .1 * L
    if kind == 'carbine':
        C('Suppressor', (0, tip - .01, .013), (0, 1, 0), .0155, .0155, .12, segs=20, bev=.002)
        C('SupCap', (0, tip + .11, .013), (0, 1, 0), .0155, .0125, .006, segs=20)
        C('Bore', (0, tip + .1155, .013), (0, 1, 0), .004, .004, .001, 'fpdark', 10)
    else:
        C('Flash', (0, tip, .013), (0, 1, 0), .0085, .0085, .032, segs=16)
        for k in range(4):
            a = k * math.pi / 2 + math.pi / 4
            B('Prong', (math.sin(a) * .0082, tip + .02, .013 + math.cos(a) * .0082), (.0022, .018, .0022), 'fpdark', 0, 1)
    # folded back-up sights
    B('FrontSight', (0, end - .012, .0365), (.011, .009, .006))
    B('RearSight', (0, -.062, .0355), (.013, .01, .006))
    # magazine: a curved dark-earth polymer magazine with grip ribs and a flared base plate
    pts = []
    for i in range(7):
        t = i / 6
        pts.append((0, .03 + .028 * t ** 1.4, -.035 - .088 * t))
    LOFT('Mag', pts, .0088, .0168, 'fde', 12, 4.0)
    for i in (2, 3, 4):
        t = i / 6
        for sx in (-1, 1): B('MagRib', (sx * .0089, .03 + .028 * t ** 1.4, -.035 - .088 * t), (.0012, .03, .0035), 'fde', .0004, 1)
    B('MagBase', (0, .03 + .028 + .002, -.126), (.021, .04, .008), 'fde', .002, 2)
    # pistol grip and its beavertail, dark-earth polymer
    LOFT('Grip', [(0, -.037, -.02), (0, -.042, -.04), (0, -.05, -.062), (0, -.056, -.084)], [.0098, .0102, .0104, .0102],
         [.0158, .0165, .0168, .016], 'fde', 12, 2.6)
    B('Beaver', (0, -.047, -.017), (.02, .016, .006), 'fde', .002, 2)
    # stock: buffer tube, castle nut, a dark-earth stock with a cheek riser, rubber butt pad and a QD socket
    C('Buffer', (0, -.075, .013), (0, -1, 0), .0118, .0118, .088, segs=16)
    C('Castle', (0, -.075, .013), (0, -1, 0), .0142, .0142, .006, segs=16)
    B('Stock', (0, -.142, .004), (.027, .072, .052), 'fde', .004, 2, taper=(1, .78))
    B('Cheek', (0, -.135, .032), (.023, .052, .011), 'fde', .003, 2)
    B('Butt', (0, -.18, -.001), (.029, .012, .066), 'rubber', .003, 2)
    C('QD', (.014, -.112, .0), (1, 0, 0), .0045, .0045, .004, 'steel', 12)
    # the optic: a low-power variable on a cantilever mount
    B('Mount', (0, -.008, .036), (.017, .066, .008))
    for y in (-.03, .015):
        C('Ring', (0, y, .0505), (0, 1, 0), .0148, .0148, .009, segs=20)
        B('RingCap', (.0, y + .0045, .0645), (.009, .009, .004))
    C('Tube', (0, -.04, .0505), (0, 1, 0), .0126, .0126, .085, segs=24)
    C('ObjCone', (0, .045, .0505), (0, 1, 0), .0126, .0186, .016, segs=24)
    C('Objective', (0, .061, .0505), (0, 1, 0), .0186, .0186, .016, segs=24, bev=.0008)
    C('LensFront', (0, .077, .0505), (0, 1, 0), .0165, .0165, .0008, 'fplens', 24)
    C('OcuCone', (0, -.048, .0505), (0, -1, 0), .0126, .0176, .008, segs=24)
    C('Ocular', (0, -.056, .0505), (0, -1, 0), .0176, .0176, .02, segs=24, bev=.0008)
    C('PowerRing', (0, -.05, .0505), (0, -1, 0), .019, .019, .005, segs=24)
    B('Throw', (.017, -.052, .0505), (.006, .004, .004))
    C('LensRear', (0, -.0762, .0505), (0, -1, 0), .0158, .0158, .0006, 'fpglint', 24)
    C('TurretTop', (0, .0, .063), (0, 0, 1), .0078, .0078, .011, segs=16, bev=.0006)
    C('TurretSide', (.0126, .0, .0505), (1, 0, 0), .0078, .0078, .011, segs=16, bev=.0006)
    C('Illum', (-.0126, .0, .0505), (-1, 0, 0), .0072, .0072, .009, segs=16)
    # the sling: a flat strap from the stock's QD socket, sagging under the gun to a swivel at the handguard's front
    rear, front = Vector((.016, -.112, .0)), Vector((-.02, end - .02, .004))
    rings = []
    for k in range(17):
        t = k / 16
        p = rear.lerp(front, t) + Vector((0, 0, -.07 * math.sin(math.pi * t) ** 1.2))
        tng = (front - rear) + Vector((0, 0, -.07 * math.pi * math.cos(math.pi * t) * 1.2))
        side = Vector((1, 0, 0)); up = tng.normalized().cross(side).normalized()
        q = o + p
        rings.append([tuple(q + side * .0016 + up * .0062), tuple(q - side * .0016 + up * .0062), tuple(q - side * .0016 - up * .0062), tuple(q + side * .0016 - up * .0062)])
    made.append(se_soldier.loft('SlingStrap', rings, 'webbing', 'weapon', True, True, False))
    C('SwivelF', tuple(front + Vector((.003, 0, .004))), (1, 0, 0), .0045, .0045, .006, 'steel', 10)
    for ob in made:
        for m in ob.modifiers:
            if m.type == 'BEVEL': m.segments = max(m.segments, 2)
    return made


# ---------------------------------------------------------------- bodycam4: a leaner close pack and boots
# (coordinator: "the third-person soldiers look chunky up close, the backpack and boots in particular")
def pack(fit, kind='assault'):
    if kind != 'assault': return ORIG['pack'](fit, kind)
    p = fit.at(.665, math.pi); y = p.y - .038
    K = lambda n, c, s, k, bev, segs=2, taper=None: se_soldier.rbox(n, c, s, k, 'chest', bev, segs, taper)
    # a slimmer assault pack, rounded at the shoulders, with a lid, side compression straps, MOLLE rows and a grab handle
    K('Pack', (0, y - .002, .65), (.158, .068, .2), 'kit', .02, 2, (.9, .82))
    K('PackLid', (0, y - .004, .748), (.146, .062, .022), 'kit2', .01, 2)
    K('PackPocket', (0, y - .042, .61), (.11, .018, .085), 'kit2', .007, 2)
    for z in (.588, .612, .636):
        K('Molle', (0, y - .052, z), (.104, .003, .006), 'webbing', 0, 1)
    for sx in (-1, 1):
        K('PackStrap', (sx * .062, y - .037, .655), (.013, .003, .17), 'webbing', 0, 1)
        K('Compress', (sx * .079, y - .004, .62), (.003, .05, .01), 'webbing', 0, 1)
        K('Compress', (sx * .079, y - .004, .69), (.003, .05, .01), 'webbing', 0, 1)
    K('Handle', (0, y + .006, .764), (.05, .008, .006), 'webbing', .002, 1)
    se_soldier.cyl('Roll', (-.088, y + .002, .778), (1, 0, 0), .018, .018, .176, 'kit2~roll', 'chest', 12)


def boot(sx, bulk=1.0):
    """A trimmer combat boot: a narrower last with a shaped toe and heel, a padded ankle collar, a lugged sole with a heel
    block (build_soldiers' boot, rounder and about 8% slimmer)."""
    bulk *= .92
    ax, ay = sx * .078, -.004
    bone = 'foot.' + ('R' if sx > 0 else 'L')
    n = 16
    rings = []
    for z in (.012, .026, .048, .072, .096, .116, .128):
        t = min(1, z / .1) ** 1.3
        r = []
        for k in range(n):
            a = k / n * math.tau
            ca = math.cos(a)
            fx = math.sin(a) * .036 * bulk * (1 - .18 * max(0, ca) ** 3)   # the toe narrows
            fy = (ca * .086 + .036) if ca > 0 else .036 + ca * .074
            x = fx * (1 - t) + math.sin(a) * .036 * bulk * t
            y = fy * (1 - t) + ca * .041 * bulk * t
            zz = z - (.008 * max(0, ca - .4) * (1 - t) if z < .05 else 0)   # the toe springs up a little
            r.append((ax + x, ay + y, zz))
        rings.append(r)
    se_soldier.loft('Boot', rings, 'boot', bone, False, False)
    col = [ORIG['ring_on']((ax, ay + .002, z), (0, 0, 1), .039 * bulk, .045 * bulk, 18, 2.2) for z in (.112, .124, .132)]
    se_soldier.loft('Collar', col, 'boot', bone, False, True)
    # sole: a lugged outsole a touch wider than the upper, a heel block, a toe bumper
    sole = [[(ax + math.sin(k / n * math.tau) * .039 * bulk * (1 - .16 * max(0, math.cos(k / n * math.tau)) ** 3),
              ay + .036 + math.cos(k / n * math.tau) * (.09 if math.cos(k / n * math.tau) > 0 else .078), z) for k in range(n)] for z in (0, .007, .014)]
    se_soldier.loft('Sole', sole, 'rubber', bone)
    se_soldier.rbox('Heel', (ax, ay - .02, .006), (.064 * bulk, .05, .012), 'rubber', bone, .003, 2)


def finish(objs):
    """Soft kit rounded by a subdivision over its bevel; hard parts get a second bevel segment."""
    for ob in objs:
        keys = {m.get('se_key', '') for m in ob.data.materials if m}
        if ob.name.startswith(('Body', 'Head', 'Finger', 'Thumb', 'Palm', 'Team', 'Eye', 'Glasses', 'SlingStrap', 'Cuff', 'Knuckle',
                                'Boot', 'Collar', 'Lace', 'Molle', 'Compress', 'PackStrap', 'Handle', 'Sole', 'Heel', 'ToeCap', 'Tongue')): continue   # bodycam4: already smooth or flat strips
        if keys and keys <= SOFT:
            for m in [m for m in ob.modifiers if m.type == 'WEIGHTED_NORMAL']: ob.modifiers.remove(m)
            s = ob.modifiers.new('round', 'SUBSURF'); s.levels = 1; s.render_levels = 1
        elif keys and keys <= HARD:
            for m in ob.modifiers:
                if m.type == 'BEVEL': m.segments = max(m.segments, 2)


def build_role(role, coll):
    arm = BS['make_rig'](coll, 'RigClose_' + BS['ROLES'][role], BS['WEAPON'][role], (0, 0, 0))
    clips, _ = BS['animate'](arm)
    starts = {c[0]: c[1] for c in clips}
    bpy.context.scene.frame_set(0)
    before = set(coll.objects)
    parts, team = se_soldier.build(role, BS['WEAPON'][role], BS['WEAPON_AT'], BS['ELBOW'], BS['WRIST'], coll)
    finish([o for o in parts if o.type == 'MESH'])
    body_ob = next(o for o in parts if o.name.startswith('Body'))
    BS['bind'](arm, body_ob, [o for o in parts + team if o is not body_ob])
    b = se_skin.prepare(parts, 'SoldierCloseBody_' + BS['ROLES'][role], coll)
    t = se_skin.prepare(team, 'SoldierCloseTeam_' + BS['ROLES'][role], coll)
    for o in parts + team: o.hide_render = True
    se_skin.bake_colours(b, ao_distance=.05, grime=(.16, .4))
    se_skin.bake_colours(t, ao_distance=.03, grime=(0, 0))
    se_skin.limit_weights(b, DEFORM); se_skin.limit_weights(t, DEFORM)
    atl = ('Infantry', BS['CAMO_KEYS'], .42, 'quad')
    nb = se_skin.export(b, os.path.join(OUT, 'SoldierClose%d.bytes' % role), DEFORM, atlas=atl)[1]
    nt = se_skin.export(t, os.path.join(OUT, 'SoldierCloseTeam%d.bytes' % role), DEFORM, atlas=atl)[1]
    # the first-person cut: what the man sees of himself (forearms, hands, the sleeves below the elbow's upper half, the
    # weapon); his own shoulders, chest kit and helmet would fill the lens
    keep = {'forearm.L', 'forearm.R', 'weapon', 'upperarm.L', 'upperarm.R'}
    kind = BS['WEAPON'][role]; fp = kind in FP_KINDS
    a = b.copy(); a.data = b.data.copy(); a.name = 'SoldierArms_' + BS['ROLES'][role]; coll.objects.link(a)
    gname = {g.index: g.name for g in a.vertex_groups}
    import bmesh
    bm = bmesh.new(); bm.from_mesh(a.data)
    bm.verts.ensure_lookup_table()
    dl = bm.verts.layers.deform.active
    kill = []
    for v in bm.verts:
        ws = sorted(((w, gname.get(g, '')) for g, w in v[dl].items()), reverse=True) if dl else []
        top = ws[0][1] if ws else ''
        if top not in keep or (top.startswith('upperarm') and v.co.z > .62) or (fp and top == 'weapon'): kill.append(v)
    bmesh.ops.delete(bm, geom=kill, context='VERTS')
    bm.to_mesh(a.data); bm.free()
    if fp:
        # bodycam4: the first-person rifle in place of the close figure's (fp_rifle), rigid to the weapon bone
        se_soldier.COLL[0] = coll
        objs = fp_rifle(kind, BS['WEAPON_AT'])
        for ob in objs:
            g = ob.vertex_groups.new(name='weapon'); g.add(list(range(len(ob.data.vertices))), 1.0, 'REPLACE')
        w = se_skin.prepare(objs, 'SoldierArmsRifle_' + BS['ROLES'][role], coll)
        for ob in objs: bpy.data.objects.remove(ob, do_unlink=True)
        se_skin.bake_colours(w, ao_distance=.012, grime=(0, 0))
        se_skin._select_only([a, w], a); bpy.ops.object.join()
        if FP_PREVIEW: fp_preview(a, FP_PREVIEW.replace('.png', '_%d.png' % role))
    na = se_skin.export(a, os.path.join(OUT, 'SoldierArms%d.bytes' % role), DEFORM, atlas=atl)[1]
    print('[se] close %-14s tris: figure %d + team %d = %d (budget %d), arms %d (budget %d)' % (BS['ROLES'][role], nb, nt, nb + nt, BUDGET, na, ARMS_BUDGET))
    if nb + nt > BUDGET or na > ARMS_BUDGET: raise SystemExit('[se] over the triangle budget: role %d' % role)
    if PREVIEW: preview(arm, b, t, PREVIEW.replace('.png', '_%d.png' % role), [starts['idle'], starts['walk'] + 5, starts['aim'] + 2, starts['reload'] + 14, starts['run'] + 6])
    names = [o.name for o in coll.objects if o not in before] + [arm.name, a.name]
    for n in names:
        ob = bpy.data.objects.get(n)
        if ob is not None: bpy.data.objects.remove(ob, do_unlink=True)


def preview(arm, b, t, png, frames):
    """Authoring review only: the close figure posed (idle, aim, walk, reload), Workbench with its baked colours."""
    scene = bpy.context.scene
    for ob in (b, t):
        m = ob.modifiers.new('Rig', 'ARMATURE'); m.object = arm
    for ob in scene.objects:
        if ob.type == 'MESH' and ob not in (b, t): ob.hide_render = True
    cam_d = bpy.data.cameras.new('pv'); cam_d.lens = 85
    cam = bpy.data.objects.new('pv', cam_d); scene.collection.objects.link(cam); scene.camera = cam
    cam.location = (1.3, 2.4, 1.0); cam.rotation_euler = (math.radians(80), 0, math.radians(152))
    scene.render.engine = 'BLENDER_WORKBENCH'
    sh = scene.display.shading; sh.light = 'STUDIO'; sh.color_type = 'VERTEX'; sh.show_shadows = True; sh.show_cavity = True
    scene.render.resolution_x, scene.render.resolution_y = 900, 1100
    for i, f in enumerate(frames):
        scene.frame_set(f)
        scene.render.filepath = png.replace('.png', '_f%03d.png' % f)
        bpy.ops.render.render(write_still=True)
    scene.frame_set(0)


def fp_preview(a, png):
    """Authoring review only: the first-person cut in its rest (aim) pose from about the body cam's sight point
    (BodyCam.OverSight, Unity rig (x, y up, z fwd) = (.045, .856, .012)), Workbench with its baked colours, plus a side view."""
    scene = bpy.context.scene
    hidden = [ob for ob in scene.objects if ob.type == 'MESH' and ob is not a and not ob.hide_render]
    for ob in hidden: ob.hide_render = True
    a.hide_render = False
    cam_d = bpy.data.cameras.new('fpv'); cam_d.angle = math.radians(62); cam_d.clip_start = .005
    cam = bpy.data.objects.new('fpv', cam_d); scene.collection.objects.link(cam); scene.camera = cam
    scene.render.engine = 'BLENDER_WORKBENCH'
    sh = scene.display.shading; sh.light = 'STUDIO'; sh.color_type = 'VERTEX'; sh.show_shadows = False; sh.show_cavity = True
    scene.render.resolution_x, scene.render.resolution_y = 1280, 720
    for tag, loc, rot in (('eye', (.045, .012, .856), (math.radians(88.5), 0, 0)), ('side', (.75, .3, .78), (math.radians(88), 0, math.radians(90))),
                          ('top', (.3, .1, 1.2), (math.radians(40), 0, math.radians(110)))):
        cam.location = loc; cam.rotation_euler = rot
        scene.render.filepath = png.replace('.png', '_' + tag + '.png')
        bpy.ops.render.render(write_still=True)
    bpy.data.objects.remove(cam, do_unlink=True)
    for ob in hidden: ob.hide_render = False


def main():
    argv = sys.argv[sys.argv.index('--') + 1:] if '--' in sys.argv else []
    roles = [int(x) for x in argv[argv.index('--roles') + 1].split(',')] if '--roles' in argv else [0, 1, 2, 3, 5, 6, 7, 8]
    global PREVIEW, PREVIEW_FRAMES
    if '--preview' in argv: PREVIEW = argv[argv.index('--preview') + 1]
    global FP_PREVIEW
    if '--fppreview' in argv: FP_PREVIEW = argv[argv.index('--fppreview') + 1]
    if '--frames' in argv: PREVIEW_FRAMES = tuple(int(x) for x in argv[argv.index('--frames') + 1].split(','))
    for k, f in (('cyl', cyl), ('blob', blob), ('ring_on', ring_on), ('weapon', weapon), ('head', head), ('hand', hand), ('body', body), ('pack', pack), ('boot', boot)):
        setattr(se_soldier, k, f)
    se_soldier.BODY_RATIO = .75   # a light collapse of the twice-subdivided shell once the kit is fitted (the LOD0 uses .6 of one subdivision)
    bpy.context.scene.render.fps = int(BS['FPS'])
    coll = bpy.data.collections.new('SE Close Soldiers'); bpy.context.scene.collection.children.link(coll)
    for r in roles: build_role(r, coll)
    print('[se] wrote %d close soldiers to %s' % (len(roles), OUT))


main()
