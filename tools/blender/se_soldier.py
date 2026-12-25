# Shattered Empires — infantry models, stylised realism (art pass 2026-12-12).
#
# Real modelled parts instead of the 2026-11 box figure: a continuous clothed body shell (skin modifier + subdivision,
# smooth-skinned to the rig by bone heat, two bones per vertex), a shaped head, a fitted plate carrier (ray-cast onto the
# body), webbing, pack, boots, gloved fists and a proper weapon, all with bevels and weighted normals. Proportions follow
# real anthropometry with a light stylisation (head and hands ~1.1x, kit one size up), so close up the men look like
# soldiers, not toys, and from the RTS camera the helmet, carrier, pack and weapon read as clear masses.
#
# build(role, rig) -> (parts, team_parts): Blender objects in the rig's rest space. Rigid parts carry ob['bone']; the body
# carries vertex groups. Materials carry the palette (se_key, se_col, se_surf, se_ao, se_grime) read by se_skin.
import bpy, bmesh, math
from mathutils import Vector, Matrix
from mathutils.bvhtree import BVHTree

PAL = {  # authored albedo, SurfaceKind, AO strength, grime, edge wear (2026-12-13: true colours; the whole body is on the
    # atlas path, so the faction tint no longer reaches it: the uniform takes the camouflage layer, the kit its own colours)
    'uniform': ((.93, .93, .88), 'FABRIC', .7, 1, 0), 'uniform2': ((.80, .81, .74), 'FABRIC', .7, 1, 0),
    'kit': ((.55, .46, .33), 'FABRIC', .65, .8, .18), 'kit2': ((.36, .37, .27), 'FABRIC', .65, .8, .15),
    'webbing': ((.38, .38, .29), 'FABRIC', .6, .8, .1),
    'gun': ((.20, .20, .20), 'PLAIN', .5, .2, .55), 'polymer': ((.19, .19, .18), 'ARMOR', .5, .2, .35),
    'steel': ((.45, .47, .47), 'ARMOR', .5, .3, .3), 'rubber': ((.13, .13, .13), 'RUBBER', .4, 1, 0),
    'team': ((.85, .85, .85), 'PLAIN', .55, 0, 0), 'teamdark': ((.56, .56, .56), 'PLAIN', .5, 0, 0),
    # 2026-12-13: muted headgear (the team colour is on a band only): a camouflage cloth helmet cover (on the atlas like the
    # uniform), its gathered rim, and an olive drab hard hat with scuffed edges
    'cover': ((.86, .86, .80), 'FABRIC', .7, 1, 0), 'cover2': ((.70, .70, .63), 'FABRIC', .7, 1, 0),
    'hardhat': ((.40, .40, .30), 'ARMOR', .55, .8, .35),
    'skin': ((.80, .62, .48), 'SKIN', .6, 0, 0), 'boot': ((.22, .19, .15), 'RUBBER', .4, 1.2, .12),
    'glove': ((.30, .27, .21), 'FABRIC', .45, .3, .1), 'optic': ((.20, .60, .70), 'GLASS', .2, 0, 0),
    'glass': ((.30, .48, .58), 'GLASS', .2, 0, 0), 'wood': ((.45, .31, .19), 'PLAIN', .5, .3, .3),
    'paint': ((.62, .63, .58), 'ARMOR', .6, 1, .45), 'balaclava': ((.26, .26, .24), 'FABRIC', .5, 0, 0),
    'hair': ((.20, .15, .11), 'SKIN', .5, 0, 0), 'eye': ((.11, .10, .09), 'SKIN', .2, 0, 0),
    'lip': ((.66, .45, .38), 'SKIN', .5, 0, 0),
}
# Per-man variety (2026-12-13, docs/art/ANIMATION.md §4b): a material named '<key>~<variant>' writes a code into the vertex
# colour's alpha; the shader decodes it with the man's seed (from his instance scale): code = mode * 32 + bit.
# mode 0 show the part if the bit is set, 1 hide it, 2 turn the uniform to skin (rolled sleeves), 3 stubble, 4 alternate
# kit colour (ranger green instead of coyote). The bits' odds are in InstancedLit (SE_VariantOdds).
VARIANT = {'noglasses': (1, 0), 'goggles': (0, 1), 'sleeve': (2, 2), 'cuff': (0, 2), 'grenades': (0, 3), 'roll': (1, 4),
           'stubble': (3, 5), 'scarf': (0, 6), 'nopads': (1, 7), 'alt': (4, 8)}
COLL = [None]
BODY_RATIO = .6   # the body shell's collapse (skin + subdivision is denser than the silhouette needs)


def mat(key):
    m = bpy.data.materials.get('se_' + key)
    if m is None:
        m = bpy.data.materials.new('se_' + key)
        base, _, var = key.partition('~')
        c, s, ao, gr, wear = PAL.get(base, ((.7, .7, .7), 'PLAIN', .6, 1, 0))
        m['se_key'] = base; m['se_col'] = c; m['se_surf'] = s; m['se_ao'] = ao; m['se_grime'] = gr; m['se_wear'] = wear
        if var:
            mode, bit = VARIANT[var]
            m['se_var'] = mode * 32 + bit
        m.diffuse_color = tuple(c) + (1,)
    return m


def to_obj(name, bm, key, bone=None, smooth=True):
    me = bpy.data.meshes.new(name)
    bm.to_mesh(me); bm.free()
    ob = bpy.data.objects.new(name, me)
    COLL[0].objects.link(ob)
    me.materials.append(mat(key))
    for p in me.polygons: p.use_smooth = smooth
    if bone: ob['bone'] = bone
    return ob


def add_mat(ob, key):
    m = mat(key)
    for i, s in enumerate(ob.data.materials):
        if s == m: return i
    ob.data.materials.append(m); return len(ob.data.materials) - 1


def bevel(ob, width=.004, segs=1, angle=40, wn=True):
    b = ob.modifiers.new('bev', 'BEVEL'); b.width = width; b.segments = segs
    b.limit_method = 'ANGLE'; b.angle_limit = math.radians(angle); b.miter_outer = 'MITER_ARC'
    if wn:
        w = ob.modifiers.new('wn', 'WEIGHTED_NORMAL'); w.keep_sharp = True; w.weight = 50
    return ob


def rbox(name, c, s, key, bone=None, bev=.006, segs=1, taper=None, rot=None):
    bm = bmesh.new()
    bmesh.ops.create_cube(bm, size=1)
    for v in bm.verts:
        x, y, z = v.co
        if taper and z > 0: x *= taper[0]; y *= taper[1]
        v.co = Vector((x * s[0], y * s[1], z * s[2]))
    if rot:
        for r in (rot if isinstance(rot[0], (list, tuple)) else [rot]):
            bmesh.ops.rotate(bm, verts=bm.verts, matrix=Matrix.Rotation(r[0], 3, r[1]))
    bmesh.ops.translate(bm, verts=bm.verts, vec=Vector(c))
    ob = to_obj(name, bm, key, bone)
    if bev: bevel(ob, bev, segs)
    return ob


def loft(name, rings, key, bone=None, cap0=True, cap1=True, smooth=True):
    bm = bmesh.new()
    R = [[bm.verts.new(Vector(p)) for p in r] for r in rings]
    n = len(rings[0])
    for i in range(len(R) - 1):
        for k in range(n):
            kk = (k + 1) % n
            bm.faces.new((R[i][k], R[i][kk], R[i + 1][kk], R[i + 1][k]))
    if cap0: bm.faces.new(list(reversed(R[0])))
    if cap1: bm.faces.new(R[-1])
    bmesh.ops.recalc_face_normals(bm, faces=bm.faces[:])
    return to_obj(name, bm, key, bone, smooth)


def ring_on(c, axis, rx, ry, n=12, p=2.2):
    d = Vector(axis).normalized()
    u = Vector((0, 0, 1))
    if abs(d.dot(u)) > .95: u = Vector((0, 1, 0))
    xa = d.cross(u).normalized(); ya = xa.cross(d).normalized()
    out = []
    for k in range(n):
        a = k / n * math.tau
        ca, sa = math.cos(a), math.sin(a)
        out.append(tuple(Vector(c) + xa * math.copysign(abs(ca) ** (2 / p), ca) * rx + ya * math.copysign(abs(sa) ** (2 / p), sa) * ry))
    return out


def cyl(name, c, axis, r1, r2, L, key, bone=None, segs=12, bev=0):
    bm = bmesh.new()
    d = Vector(axis).normalized()
    rot = Vector((0, 0, 1)).rotation_difference(d).to_matrix().to_4x4()
    m = Matrix.Translation(Vector(c) + d * L * .5) @ rot
    bmesh.ops.create_cone(bm, cap_ends=True, cap_tris=False, segments=segs, radius1=r1, radius2=r2, depth=L, matrix=m)
    ob = to_obj(name, bm, key, bone)
    if bev: bevel(ob, bev, 1, 50)
    return ob


def blob(name, c, r, key, bone, segs=10, rings=7, shape=None):
    bm = bmesh.new()
    bmesh.ops.create_uvsphere(bm, u_segments=segs, v_segments=rings, radius=1)
    for v in bm.verts:
        p = Vector((v.co.x * r[0], v.co.y * r[1], v.co.z * r[2]))
        if shape: p = shape(v.co, p)
        v.co = Vector(c) + p
    return to_obj(name, bm, key, bone)


# ------------------------------------------------------------------ the clothed body shell
HC = Vector((0, .012, .874))       # head centre


def body(bulk=1.0, sleeves=1.0):
    """Jacket and trousers as one continuous shell (skin modifier on a joint graph, one subdivision), applied."""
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
    ob = bpy.data.objects.new('Body', me); COLL[0].objects.link(ob)
    sk = ob.modifiers.new('skin', 'SKIN'); sk.use_smooth_shade = True; sk.branch_smoothing = .4
    for i, k in enumerate(names): me.skin_vertices[0].data[i].radius = J[k][1]
    me.skin_vertices[0].data[names.index('pelvis')].use_root = True
    sub = ob.modifiers.new('sub', 'SUBSURF'); sub.levels = 1
    dg = bpy.context.evaluated_depsgraph_get()
    nm = bpy.data.meshes.new_from_object(ob.evaluated_get(dg))
    ob.modifiers.clear(); old = ob.data; ob.data = nm; bpy.data.meshes.remove(old)
    nm.materials.clear(); nm.materials.append(mat('uniform')); nm.materials.append(mat('uniform~sleeve'))
    for p in nm.polygons:
        p.use_smooth = True
        c = p.center   # the forearm below the rolled cuff (rest pose: the arms hang at the sides)
        if abs(c.x) > .135 and .4 < c.z < .538: p.material_index = 1
    return ob


class Fit:
    """Ray-casts onto the body shell to fit worn kit."""
    def __init__(self, ob):
        bm = bmesh.new(); bm.from_mesh(ob.data)
        self.bvh = BVHTree.FromBMesh(bm); bm.free()

    def at(self, z, a, cy=-.004):
        d = Vector((math.sin(a), math.cos(a), 0))
        hit = self.bvh.ray_cast(Vector((0, cy, z)), d, .4)
        return hit[0] if hit[0] is not None else Vector((0, cy, z)) + d * .1


# ------------------------------------------------------------------ head, hands, boots
def _g(x, z, x0, z0, sx, sz):
    return math.exp(-((x - x0) / sx) ** 2 - ((z - z0) / sz) ** 2)


def head(face='skin', glasses=True):
    """2026-12-13: a face with form (brow ridge, eye sockets with eyes, nose, cheekbones, lips, chin, jaw), short hair at
    the temples and nape, a stubble region (per-man variant) and ears with a rim."""
    R = (.056, .066, .074)
    def shape(u, p):
        x, y, z = u
        X, Y, Z = p
        if z < 0:   # the jaw narrows toward the chin, the back of the skull does not
            X *= 1 + .2 * z; Y *= 1 + .12 * z * (1 if y < 0 else .2)
        if y < -.2 and z > -.2: Y *= 1.06
        if y > 0:
            f = min(1, y * 1.6)   # features fade out toward the sides
            ax = abs(x)
            d = (.007 * _g(ax, z, 0, .2, .55, .1)            # brow ridge
                 - .009 * _g(ax, z, .34, .03, .15, .1)        # eye sockets
                 + .005 * _g(ax, z, .52, -.16, .18, .16)       # cheekbones
                 + .004 * _g(ax, z, 0, -.55, .3, .06)          # lips
                 - .0025 * _g(ax, z, 0, -.62, .25, .03)        # mouth line
                 + .007 * _g(ax, z, 0, -.82, .26, .12)         # chin
                 + .003 * _g(ax, z, .7, -.55, .15, .2))        # jaw corners
            if face == 'skin':   # nose: bridge to tip, then the base and wings
                d += .004 * _g(ax, z, 0, .02, .08, .12) + .019 * _g(ax, z, 0, -.27, .09, .1) + .008 * _g(ax, z, .14, -.36, .07, .05)
            Y += d * f
        return Vector((X, Y, Z))
    ob = blob('Head', HC, R, face, 'head', 48, 32, shape)
    dec = ob.modifiers.new('dec', 'DECIMATE'); dec.ratio = .13   # fine sampling for the features, then ~390 triangles (2026-12-13: LOD0 budget; was .2)
    if face == 'skin':
        for k in ('hair', 'skin~stubble', 'lip'): add_mat(ob, k)
        for p in ob.data.polygons:
            c = p.center - HC; x, y, z = c.x / R[0], c.y / R[1], c.z / R[2]
            if z > -.15 and (y < .05 or z > .5) or (y > .6 and .14 < z < .26 and abs(x) < .55): p.material_index = 1   # hair, brows
            elif y > .3 and -.68 < z < -.5 and abs(x) < .3: p.material_index = 3                                         # lips
            elif z < -.3 and y > -.2: p.material_index = 2                                                             # jaw and chin
        for s in (-1, 1):   # eyes, set in the sockets
            blob('Eye', HC + Vector((s * .019, .056, .0005)), (.0085, .004, .0055), 'eye', 'head', 6, 4)
    for s in (-1, 1):
        def ear(u, p):   # a rim and a hollow
            return Vector((p.x * (1 - .5 * max(0, -u.x * s)), p.y, p.z))
        blob('Ear', HC + Vector((s * .054, -.002, -.006)), (.009, .015, .021), face, 'head', 6, 4, ear)
    if glasses:
        bm = bmesh.new()
        rings = [[(HC.x + math.sin(math.radians(-70 + k * 17.5)) * .058, HC.y + math.cos(math.radians(-70 + k * 17.5)) * .067 + .004, z)
                  for k in range(9)] for z in (HC.z - .001, HC.z + .011)]
        R2 = [[bm.verts.new(Vector(p)) for p in r] for r in rings]
        for k in range(8): bm.faces.new((R2[0][k], R2[0][k + 1], R2[1][k + 1], R2[1][k]))
        to_obj('Glasses', bm, 'gun~noglasses', 'head')   # single sided (LOD0 budget): only ever seen from the front


def hand(sx, el, wr):
    """2026-12-13: a gloved hand closed round a grip: a padded palm, four fingers curled round the grip axis (forward),
    a thumb wrapped over them from the other side, knuckle padding and a gauntlet cuff over the sleeve."""
    wrist = Vector(wr); d = (wrist - Vector(el)).normalized()
    fwd = Vector((0, 1, 0)); fwd = (fwd - d * fwd.dot(d)).normalized()
    pn = -sx * d.cross(fwd).normalized()     # palm normal: toward the body when the arm hangs
    bone = 'forearm.' + ('R' if sx > 0 else 'L')
    # palm and back of the hand
    bm = bmesh.new(); bmesh.ops.create_uvsphere(bm, u_segments=8, v_segments=6, radius=1)
    c = wrist + d * .03 + pn * .002
    for v in bm.verts:
        x, y, z = v.co
        v.co = c + fwd * x * .023 * (1 + .1 * z) + pn * y * .014 + d * z * .03
    to_obj('Palm', bm, 'glove', bone)
    # fingers curled round a grip running along fwd: a quarter-plus arc from the knuckles (back of the hand) to the palm
    gc = wrist + d * .062 + pn * .011
    for i, (f, r, sweep) in enumerate(((.016, .0068, 1.0), (.0055, .0072, 1.0), (-.0055, .0069, .97), (-.0158, .006, .9))):
        rings = []
        for k in range(4):   # 2026-12-13 (LOD0 budget): four rings of four sides
            a = math.radians(-35 + 215 * sweep * k / 3)
            ctr = gc + fwd * f + (-pn * math.cos(a) + d * math.sin(a)) * .0185
            tan = (pn * math.sin(a) + d * math.cos(a)).normalized()
            rr = r * (1 - .18 * k / 3)
            rings.append(ring_on(tuple(ctr), tuple(tan), rr, rr * .9, 4, 2.4))
        loft('Finger', rings, 'glove', bone)
    # thumb: from the base of the palm round the grip, over the index finger on the palm side
    t0 = wrist + d * .022 + fwd * .02 + pn * .01
    t1 = gc + fwd * .024 + pn * .016 - d * .006
    t2 = gc + fwd * .012 + pn * .02 + d * .008
    rings = [ring_on(tuple(p), tuple(t), r, r, 5, 2.4) for p, t, r in
             ((t0, t1 - t0, .0075), (t1, t2 - t0, .0068), (t2, t2 - t1, .0055))]
    loft('Thumb', rings, 'glove', bone)
    # gauntlet cuff over the end of the sleeve
    rings = [ring_on(tuple(wrist + d * o), tuple(d), r, r * .92, 10, 2.2) for o, r in ((-.012, .031), (.008, .029))]
    loft('Cuff', rings, 'glove', bone, False, False)


def boot(sx, bulk=1.0):
    ax, ay = sx * .078, -.004
    bone = 'foot.' + ('R' if sx > 0 else 'L')
    n = 10   # 2026-12-13 (LOD0 budget; was 12)
    rings = []
    for z in (0, .016, .04, .07, .1, .125):
        t = min(1, z / .1) ** 1.3
        r = []
        for k in range(n):
            a = k / n * math.tau
            fx = math.sin(a) * .039 * bulk   # 2026-12-13: narrower (read as clown shoes at the RTS zoom)
            fy = (math.cos(a) * .088 + .038) if math.cos(a) > 0 else .038 + math.cos(a) * .08
            x = fx * (1 - t) + math.sin(a) * .038 * bulk * t
            y = fy * (1 - t) + math.cos(a) * .044 * bulk * t
            zz = z + (.006 * (math.cos(a) - .5) if z < .02 and math.cos(a) > .5 else 0)
            r.append((ax + x, ay + y, zz))
        rings.append(r)
    ob = loft('Boot', rings, 'boot', bone, True, False)
    # 2026-12-13 (LOD0 budget): no bevel (it doubled the toe cap's edge loops)
    sole = [[(ax + math.sin(k / n * math.tau) * .042 * bulk, ay + .038 + math.cos(k / n * math.tau) * (.092 if math.cos(k / n * math.tau) > 0 else .083), z)
             for k in range(n)] for z in (0, .014)]
    loft('Sole', sole, 'rubber', bone)


# ------------------------------------------------------------------ headgear (2026-12-13, user: muted gear, team on a band)
# The headgear is muted kit now: a camouflage cloth cover on the helmets, a camouflage patrol cap, an olive hard hat and the
# exo's armour paint. Only a narrow band (the cover's elastic band, a cap band, reflective tape) and a recognition patch on
# the crown carry the team colour, in the team overlay mesh (SoldierTeam<r>); the selection and hover rings do the rest.
def _shell_pt(c, rx, ry, rz, a, phi, grow=0.):
    return c + Vector((math.sin(a) * math.sin(phi) * (rx + grow), math.cos(a) * math.sin(phi) * (ry + grow), math.cos(phi) * (rz + grow)))


def shell_band(name, c, rx, ry, rz, phi0, phi1, key='team', n=16, grow=.003):
    """A band hugging an ellipsoid shell between two polar angles (an elastic band round a helmet cover)."""
    rings = [[tuple(_shell_pt(c, rx, ry, rz, k / n * math.tau, phi, grow)) for k in range(n)] for phi in (phi0, phi1)]
    return loft(name, rings, key, 'head', False, False)


def crown_patch(name, c, rx, ry, rz, x0, x1, y0, y1, key='team', grow=.004, nx=3, ny=3):
    """A patch laid on the crown of an ellipsoid shell, projected straight down (seen from the RTS camera)."""
    bm = bmesh.new(); V = []
    for j in range(ny + 1):
        row = []
        for i in range(nx + 1):
            x = x0 + (x1 - x0) * i / nx; y = y0 + (y1 - y0) * j / ny
            q = 1 - (x / (rx + grow)) ** 2 - ((y - c.y) / (ry + grow)) ** 2
            row.append(bm.verts.new((x, y, c.z + (rz + grow) * math.sqrt(max(q, 0)))))
        V.append(row)
    for j in range(ny):
        for i in range(nx): bm.faces.new((V[j][i], V[j][i + 1], V[j + 1][i + 1], V[j + 1][i]))
    bmesh.ops.recalc_face_normals(bm, faces=bm.faces[:])
    for f in bm.faces:
        if f.normal.z < 0: f.normal_flip()
    return to_obj(name, bm, key, 'head')


def helmet(kind='combat'):
    """kind: combat (rim at the ears), bump (high cut, NVG), exo (full with visor). Combat and bump helmets wear a
    camouflage cloth cover (gathered at the rim, an elastic band round it); the exo's is armour paint."""
    c = Vector((0, .006, .878)); rx, ry, rz = .074, .084, .097
    if kind == 'exo': rx, ry, rz = .08, .09, .102
    cloth = kind != 'exo'
    def rimz(a):
        f = max(math.cos(a), 0) ** 1.5
        side = abs(math.sin(a)) * (math.cos(a) > -.3)
        if kind == 'bump': return .905 * f + .878 * (1 - f) + .004 * side
        if kind == 'exo': return .87 * f + .835 * (1 - f)
        return .9 * f + .862 * (1 - f) + .006 * side
    n, m = 16, 5
    bm = bmesh.new()
    R = []
    for j in range(m + 1):
        t = j / m
        row = []
        for k in range(n):
            a = k / n * math.tau
            phi = max(math.acos(max(-.5, min(.99, (rimz(a) - c.z) / rz))) * (1 - t), .001)
            p = c + Vector((math.sin(a) * math.sin(phi) * rx, math.cos(a) * math.sin(phi) * ry, math.cos(phi) * rz))
            if cloth and 0 < j < m:   # loose cloth: soft folds running up from the rim, fading toward the crown
                fold = .0024 * math.sin(a * 5 + 1.3) * math.sin(a * 3 + .4) * (1 - t)
                p += (p - c).normalized() * fold
            row.append(bm.verts.new(p))
        R.append(row)
    for i in range(m):
        for k in range(n):
            kk = (k + 1) % n
            bm.faces.new((R[i][k], R[i][kk], R[i + 1][kk], R[i + 1][k]))
    bmesh.ops.remove_doubles(bm, verts=bm.verts, dist=1e-5)
    bmesh.ops.recalc_face_normals(bm, faces=bm.faces[:])
    rim = [tuple(v.co) for v in R[0]]
    ob = to_obj('Helmet', bm, 'cover' if cloth else 'paint', 'head')
    w = ob.modifiers.new('wn', 'WEIGHTED_NORMAL'); w.keep_sharp = True
    # 2026-12-13 (LOD0 budget): no inner shell (the head fills it); a short lip turned in under the rim gives the edge
    lip = [tuple(c + (Vector(p) - c) * .9 + Vector((0, 0, .004))) for p in rim]
    loft('HelmetLip', [rim, lip], 'cover2' if cloth else 'polymer', 'head', False, False)
    if cloth:
        # the cover's spare cloth gathered and tied off at the back of the rim
        blob('CoverTie', c + Vector((0, -ry * .93, rimz(math.pi) - c.z + .006)), (.026, .008, .01), 'cover2', 'head', 6, 4)
    # team: a narrow band round the shell just above the rim (the cover's elastic band, the exo's painted stripe) and,
    # on the helmets, a recognition patch on the crown (what the RTS camera sees first)
    if kind == 'exo':
        shell_band('TeamBand', c, rx, ry, rz, 1.2, 1.36, grow=.001)
        crown_patch('TeamStripe', c, rx, ry, rz, -.009, .009, -.07, .08, grow=.001, nx=1, ny=6)
    else:
        lo = 1.33 if kind == 'combat' else 1.0   # combat: below the goggle strap, just above the brow
        shell_band('TeamBand', c, rx, ry, rz, lo - .21, lo, grow=.0028)
        # 0.8.1 polish: teams were hard to tell apart at battle zoom: the crown patch covers most of the top (was .052 square)
        crown_patch('TeamPatch', c, rx, ry, rz, -.036, .036, -.05, .02, grow=.0045, nx=4, ny=4)
    # dark fittings belong to the body mesh (they keep their colour)
    if kind in ('combat', 'bump'):
        rbox('NvgMount', (0, .09, .916), (.03, .012, .024), 'gun', 'head', .003, 1, rot=(-.35, 'X'))
        for sx in (-1, 1): rbox('Rail', (sx * .073, .007, .888), (.008, .05, .012), 'gun', 'head', 0)
    if kind == 'combat':
        # per-man: goggles pushed up on the helmet front (strap round the shell, two lenses)
        rings = [ring_on((0, .006, z), (0, 0, 1), rx * r + .003, ry * r + .003, 16, 2) for z, r in ((.93, .84), (.942, .8))]
        loft('GoggleStrap', rings, 'rubber~goggles', 'head', False, False)
        for sx in (-1, 1):
            cyl('GoggleLens', (sx * .021, .062, .944), (0, .85, .5), .013, .012, .012, 'glass~goggles', 'head', 8)
        rbox('GoggleBridge', (0, .072, .948), (.014, .008, .01), 'rubber~goggles', 'head', 0)
    if kind == 'bump':
        # night-vision goggles flipped up, counterweight at the back
        rbox('Nvg', (0, .1, .925), (.05, .024, .022), 'gun', 'head', .004, 1, rot=(-.5, 'X'))
        for sx in (-1, 1): cyl('NvgTube', (sx * .013, .108, .935), (0, .5, 1), .009, .009, .03, 'gun', 'head', 8)
        rbox('Counterweight', (0, -.08, .9), (.05, .02, .03), 'kit', 'head', .005, 1, rot=(.4, 'X'))
    if kind == 'exo':
        rbox('Visor', (0, .07, .872), (.1, .03, .036), 'optic', 'head', .006, 1, taper=(.9, .8))
        rbox('Jaw', (0, .052, .825), (.09, .04, .04), 'polymer', 'head', .008, 1)


def _lathe(name, prof, cy, sy, key, segs):
    bm = bmesh.new()
    rings = []
    for rad, z in prof:
        if rad < 1e-5: rings.append([bm.verts.new((0, cy, z))] * segs); continue
        rings.append([bm.verts.new((math.cos(k / segs * math.tau) * rad, cy + math.sin(k / segs * math.tau) * rad * sy, z)) for k in range(segs)])
    for i in range(len(rings) - 1):
        for k in range(segs):
            kk = (k + 1) % segs
            q = []
            for v in (rings[i][k], rings[i][kk], rings[i + 1][kk], rings[i + 1][k]):
                if v not in q: q.append(v)
            if len(q) >= 3: bm.faces.new(q)
    bmesh.ops.recalc_face_normals(bm, faces=bm.faces[:])
    return to_obj(name, bm, key, 'head')


def _lathe_band(name, rad, z0, z1, cy, sy, segs, key='team', grow=.0022):
    rings = [[(math.cos(k / segs * math.tau) * (rad + grow), cy + math.sin(k / segs * math.tau) * (rad + grow) * sy, z) for k in range(segs)] for z in (z0, z1)]
    return loft(name, rings, key, 'head', False, False)


def cap():
    """militia: soft patrol cap in the camouflage cloth with a peak; a team band round its base"""
    prof = [(0, .955), (.05, .953), (.064, .94), (.068, .91), (.068, .89), (0, .89)]
    _lathe('Cap', prof, .006, 1.12, 'cover', 14)
    rbox('Peak', (0, .088, .893), (.09, .05, .007), 'cover2', 'head', .002, 1, rot=(.18, 'X'))
    _lathe_band('TeamBand', .068, .892, .906, .006, 1.12, 14)


def hardhat():
    """engineer: an olive drab hard hat with a brim; team-colour reflective tape round the crown and along the ridge"""
    prof = [(0, .968), (.055, .964), (.075, .945), (.08, .91), (.083, .888), (.1, .884), (.1, .878), (.074, .88), (0, .88)]
    ob = _lathe('Hardhat', prof, .008, 1.1, 'hardhat', 16)
    w = ob.modifiers.new('wn', 'WEIGHTED_NORMAL'); w.keep_sharp = True
    _lathe_band('TeamBand', .0805, .897, .911, .008, 1.1, 16)
    rbox('Ridge', (0, .008, .962), (.02, .13, .012), 'hardhat', 'head', .004, 1)
    rbox('TeamTape', (0, .008, .9685), (.012, .118, .002), 'team', 'head', 0)
    rbox('EarDef', (.07, .0, .865), (.018, .04, .045), 'polymer', 'head', .006, 1)
    rbox('EarDef', (-.07, .0, .865), (.018, .04, .045), 'polymer', 'head', .006, 1)


# ------------------------------------------------------------------ torso kit
def carrier(fit, bulk=1.0, pouches='rifle'):
    zs = [.535, .575, .615, .655, .695, .74]
    n = 16
    bm = bmesh.new()
    R = []
    for z in zs:
        row = []
        for k in range(n):
            a = k / n * math.tau
            p = fit.at(z, a)
            o = p - Vector((0, -.004, z)); o.z = 0; o.normalize()
            row.append(bm.verts.new(p + o * .024))
        R.append(row)
    for i in range(len(R) - 1):
        for k in range(n):
            kk = (k + 1) % n
            bm.faces.new((R[i][k], R[i][kk], R[i + 1][kk], R[i + 1][k]))
    kill = [f for f in bm.faces if f.calc_center_median().z > .64 and abs(math.sin(math.atan2(f.calc_center_median().x, f.calc_center_median().y))) > .62]
    bmesh.ops.delete(bm, geom=kill, context='FACES')
    bmesh.ops.recalc_face_normals(bm, faces=bm.faces[:])
    ob = to_obj('Vest', bm, 'kit', 'chest')
    ob.modifiers.new('sol', 'SOLIDIFY').thickness = .012
    ob.modifiers['sol'].offset = -1
    ob.modifiers['sol'].use_rim_only = True   # 2026-12-13 (LOD0 budget): the outer face and the edges; the inner face lies on the body
    bevel(ob, .003, 1, 50)
    for sx in (-1, 1):
        rings = []
        for k in range(7):
            a = math.pi * k / 6
            p = Vector((sx * .072 * bulk, math.cos(a) * .075 * bulk - .006, .74 + math.sin(a) * .028))
            rings.append([p + Vector((-.024, 0, 0)), p + Vector((.024, 0, 0)), p + Vector((.024, 0, .01)), p + Vector((-.024, 0, .01))])
        loft('Strap', rings, 'kit', 'chest')
    xs = (-.05, 0, .05) if pouches != 'sf' else (-.06, -.02, .02, .06)
    for x in xs:
        p = fit.at(.6, math.atan2(x, .1))
        rbox('MagPouch', (x, p.y + .03, .6), (.038, .03, .058), 'kit~alt', 'chest', .006, 1)
        rbox('MagFlap', (x, p.y + .031, .627), (.04, .034, .012), 'kit2', 'chest', 0)
    for sx in (-1, 1):   # per-man: a pair of grenade pouches low on the flanks of the carrier
        p = fit.at(.565, math.radians(sx * 62))
        cyl('GrenadePouch', (p.x + sx * .012, p.y + .012, .54), (0, 0, 1), .019, .019, .05, 'kit2~grenades', 'chest', 8)
        cyl('Grenade', (p.x + sx * .012, p.y + .012, .59), (0, 0, 1), .014, .01, .016, 'webbing~grenades', 'chest', 8)
    p = fit.at(.685, 0)
    rbox('Admin', (0, p.y + .022, .68), (.1, .018, .045), 'kit2', 'chest', .005, 1)
    p = fit.at(.625, math.radians(-110))
    rbox('Radio', (p.x - .012, p.y, .635), (.03, .045, .07), 'polymer', 'chest', .006, 1)
    if pouches in ('rifle', 'sf'):
        cyl('Antenna', (p.x - .012, p.y - .01, .67), (0, -.15, 1), .0025, .0015, .2, 'gun', 'chest', 4)
    p = fit.at(.62, math.radians(110))
    rbox('Ifak', (p.x + .014, p.y, .62), (.03, .05, .06), 'uniform2', 'chest', .006, 1)


def chest_rig(fit):
    """militia: a chest rig of magazine pouches over the jacket, and a scarf"""
    for x in (-.06, -.02, .02, .06):
        p = fit.at(.6, math.atan2(x, .1))
        rbox('RigPouch', (x, p.y + .02, .6), (.036, .028, .06), 'webbing', 'chest', .005, 1)
    p = fit.at(.58, 0)
    rbox('RigBack', (0, p.y + .004, .585), (.17, .012, .06), 'webbing', 'chest', .004, 1)
    for sx in (-1, 1):
        rings = []
        for k in range(7):
            a = math.pi * k / 6
            p = Vector((sx * .07, math.cos(a) * .08 - .006, .64 + math.sin(a) * .13 if k < 4 else .74 - (k - 3) * .03))
            rings.append([p + Vector((-.009, 0, 0)), p + Vector((.009, 0, 0)), p + Vector((.009, 0, .006)), p + Vector((-.009, 0, .006))])
        loft('RigStrap', rings, 'webbing', 'chest')
    # scarf wound at the throat
    rings = [ring_on((0, .0, z), (0, 0, 1), r, r * .95, 12, 2) for z, r in ((.762, .058), (.79, .054), (.808, .046))]
    loft('Scarf', rings, 'uniform2', 'chest', False, False)


def exo_armour(fit):
    """exo: armoured torso shell, shoulder pauldrons, limb plates and the power unit"""
    zs = [.53, .58, .63, .68, .73]
    n = 16
    bm = bmesh.new(); R = []
    for z in zs:
        row = []
        for k in range(n):
            a = k / n * math.tau
            p = fit.at(z, a); o = p - Vector((0, -.004, z)); o.z = 0; o.normalize()
            row.append(bm.verts.new(p + o * .016))
        R.append(row)
    for i in range(len(R) - 1):
        for k in range(n):
            kk = (k + 1) % n
            bm.faces.new((R[i][k], R[i][kk], R[i + 1][kk], R[i + 1][k]))
    bmesh.ops.recalc_face_normals(bm, faces=bm.faces[:])
    ob = to_obj('Cuirass', bm, 'paint', 'chest')
    ob.modifiers.new('sol', 'SOLIDIFY').thickness = .016
    bevel(ob, .004, 1, 40)
    for sx in (-1, 1):
        def pauldron(u, p):
            return Vector((p.x, p.y, p.z * (1 if u.z > 0 else .3)))
        blob('Pauldron', (sx * .15, -.006, .745), (.062, .068, .05), 'paint', 'upperarm.' + ('R' if sx > 0 else 'L'), 10, 6, pauldron)
        side = 'R' if sx > 0 else 'L'
        rbox('ThighPlate', (sx * .082, .05, .36), (.06, .03, .1), 'paint', 'thigh.' + side, .008, 1, rot=(.05, 'X'))
        rbox('ShinPlate', (sx * .078, .045, .18), (.05, .025, .11), 'paint', 'shin.' + side, .008, 1)
        rbox('Forearm', (sx * .168, .045, .48), (.04, .03, .08), 'paint', 'forearm.' + side, .007, 1)
    p = fit.at(.64, math.pi)
    rbox('PowerUnit', (0, p.y - .05, .66), (.17, .08, .2), 'steel', 'chest', .015, 1, taper=(.9, .9))
    rbox('PowerGlow', (0, p.y - .091, .66), (.024, .004, .14), 'optic', 'chest', 0)
    for sx in (-1, 1): cyl('Exhaust', (sx * .06, p.y - .07, .75), (0, 0, 1), .014, .012, .05, 'gun', 'chest', 8)


def belt(fit, extra=()):
    n = 16
    rings = [[fit.at(z, k / n * math.tau, -.006) + Vector((math.sin(k / n * math.tau), math.cos(k / n * math.tau), 0)) * .016 for k in range(n)] for z in (.497, .523)]
    ob = loft('Belt', rings, 'webbing', 'hips', False, False)
    ob.modifiers.new('sol', 'SOLIDIFY').thickness = .008
    ob.modifiers['sol'].offset = -1
    ob.modifiers['sol'].use_rim_only = True   # 2026-12-13 (LOD0 budget): outer face and edges only
    for a, w, key in ((120, .05, 'kit'), (-125, .05, 'kit'), (180, .07, 'kit')) + tuple(extra):
        a = math.radians(a)
        p = fit.at(.5, a, -.006); o = Vector((math.sin(a), math.cos(a), 0))
        cen = p + o * .026 + Vector((0, 0, -.006))
        bx = rbox('HipPouch', (0, 0, 0), (w, .032, .05), key, 'hips', .006, 1)
        bx.data.transform(Matrix.Translation(cen) @ Matrix.Rotation(-a, 4, 'Z'))


# ------------------------------------------------------------------ back
def pack(fit, kind='assault'):
    p = fit.at(.665, math.pi); y = p.y - .045
    if kind == 'assault':
        rbox('Pack', (0, y - .005, .655), (.18, .085, .21), 'kit', 'chest', .022, 2, taper=(.92, .85))
        rbox('PackLid', (0, y - .008, .758), (.16, .07, .03), 'uniform2', 'chest', .012, 1)
        rbox('PackPocket', (0, y - .055, .615), (.12, .025, .09), 'kit2', 'chest', .008, 1)
        for sx in (-1, 1): rbox('PackStrap', (sx * .07, y - .049, .655), (.014, .004, .16), 'uniform2', 'chest', 0)
        cyl('Roll', (-.1, y - .002, .792), (1, 0, 0), .022, .022, .2, 'kit2~roll', 'chest', 10)
    elif kind == 'hydration':
        rbox('Pack', (0, y + .01, .66), (.15, .05, .2), 'kit', 'chest', .015, 2, taper=(.9, .9))
    elif kind == 'tools':
        rbox('Pack', (0, y - .012, .645), (.21, .1, .24), 'kit', 'chest', .022, 2, taper=(.92, .85))
        rbox('PackLid', (0, y - .015, .765), (.19, .08, .03), 'uniform2', 'chest', .012, 1)
        cyl('Haft', (-.08, y - .06, .5), (.05, 0, 1), .009, .009, .38, 'wood', 'chest', 6)
        rbox('Spade', (-.081, y - .062, .52), (.06, .008, .075), 'steel', 'chest', .004, 1)
        cyl('Coil', (.075, y - .065, .62), (0, 1, 0), .035, .035, .03, 'kit', 'chest', 12)
    elif kind == 'rockets':
        rbox('Pack', (0, y + .01, .64), (.15, .06, .18), 'kit', 'chest', .015, 1)
        for x in (-.05, .05):
            cyl('RocketTube', (x, y - .04, .5), (0, 0, 1), .038, .038, .36, 'uniform2', 'chest', 12)
            cyl('TubeCap', (x, y - .04, .86), (0, 0, 1), .041, .041, .02, 'gun', 'chest', 12)
    elif kind == 'mortar':
        rbox('Pack', (0, y + .005, .64), (.16, .07, .19), 'kit', 'chest', .015, 1)
        d = Vector((0, -.2, 1)).normalized()
        cyl('MortarTube', (.05, y - .06, .5), d, .034, .034, .42, 'gun', 'chest', 12)
        cyl('Muzzle', tuple(Vector((.05, y - .06, .5)) + d * .42), d, .038, .038, .02, 'gun', 'chest', 12)
        rbox('Baseplate', (-.04, y - .06, .62), (.1, .016, .1), 'gun', 'chest', .006, 1)
    elif kind in ('fuel', 'fuel_slung'):
        # flame squad (2026-12-14): twin fuel tanks and a pressure bottle on a carrying frame, olive drab with scuffed edges.
        # 'fuel_slung' (flame2 2026-12-20, role 8): the flame trooper with his rifle in his hands; the flame wand rides
        # stowed upright in clips on the right of the pack, its hose a short loop from the right tank
        rbox('Frame', (0, y + .008, .62), (.17, .03, .24), 'webbing', 'chest', .006, 1)
        for x in (-.056, .056):
            cyl('FuelTank', (x, y - .05, .43), (0, 0, 1), .047, .047, .37, 'hardhat', 'chest', 10)
            cyl('TankDome', (x, y - .05, .80), (0, 0, 1), .047, .028, .03, 'hardhat', 'chest', 10)
            cyl('TankBase', (x, y - .05, .405), (0, 0, 1), .03, .047, .025, 'hardhat', 'chest', 10)
            cyl('TankValve', (x, y - .05, .83), (0, 0, 1), .011, .011, .028, 'steel', 'chest', 8)
            cyl('TankBand', (x, y - .05, .70), (0, 0, 1), .0495, .0495, .016, 'webbing', 'chest', 10)
        cyl('Bottle', (0, y - .105, .5), (0, 0, 1), .025, .025, .22, 'steel', 'chest', 10)
        cyl('BottleCap', (0, y - .105, .72), (0, 0, 1), .025, .012, .02, 'steel', 'chest', 10)
        if kind == 'fuel':
            # the hose leaves the right tank base and curls round the right hip toward the gun (the gun carries the other end)
            pts = [(.056, y - .05, .405), (.08, y - .03, .37), (.13, y + .02, .36), (.165, y + .09, .38), (.17, p.y + .16, .41)]
            rings = [ring_on(pts[i], tuple(Vector(pts[min(i + 1, len(pts) - 1)]) - Vector(pts[max(i - 1, 0)])), .011, .011, 8, 2) for i in range(len(pts))]
            loft('Hose', rings, 'rubber', 'hips')
        else:
            # the stowed wand: nozzle up beside the right tank, leaning out a little, held by two clips on the frame
            base = Vector((.122, y - .078, .44)); ax = Vector((.1, -.06, 1)).normalized()
            cyl('Wand', tuple(base), tuple(ax), .014, .014, .33, 'gun', 'chest', 10)
            cyl('FuelPipe', tuple(base + Vector((-.012, .008, 0))), tuple(ax), .007, .007, .3, 'steel', 'chest', 6)
            cyl('Shroud', tuple(base + ax * .21), tuple(ax), .023, .023, .11, 'steel', 'chest', 12)
            cyl('ShroudRib', tuple(base + ax * .25), tuple(ax), .025, .025, .008, 'gun', 'chest', 12)
            cyl('Nozzle', tuple(base + ax * .32), tuple(ax), .018, .011, .045, 'gun', 'chest', 10)
            rbox('Igniter', tuple(base + ax * .33 + Vector((.0, .02, 0))), (.014, .016, .03), 'steel', 'chest', .002)
            rbox('WandGrip', tuple(base + ax * .05 + Vector((0, .012, 0))), (.018, .03, .05), 'polymer', 'chest', .004)
            for k in (.12, .27): rbox('WandClip', tuple(base + ax * k + Vector((-.02, .02, 0))), (.05, .012, .014), 'webbing', 'chest', 0)
            # the hose: a short loop from the right tank base down and back up to the wand's grip
            pts = [(.056, y - .05, .405), (.085, y - .085, .375), (.115, y - .09, .385), (.124, y - .082, .43)]
            rings = [ring_on(pts[i], tuple(Vector(pts[min(i + 1, len(pts) - 1)]) - Vector(pts[max(i - 1, 0)])), .010, .010, 8, 2) for i in range(len(pts))]
            loft('Hose', rings, 'rubber', 'chest')
    elif kind == 'satchel':
        a = math.radians(-130); q = fit.at(.47, a, -.006)
        rbox('Satchel', (q.x - .02, q.y - .02, .46), (.04, .1, .08), 'uniform2', 'hips', .01, 1)
        cyl('Canteen', (.0, fit.at(.47, math.pi).y - .03, .47), (0, 0, 1), .025, .025, .06, 'webbing', 'hips', 10)


# ------------------------------------------------------------------ weapons (weapon bone frame: origin at the receiver, +Y muzzle)
def weapon(kind, o):
    o = Vector(o)
    def B(n, c, s, k='gun', bev=0, taper=None): return rbox(n, tuple(o + Vector(c)), s, k, 'weapon', bev, 1, taper)
    def C(n, c, ax, r1, r2, L, k='gun', segs=8): return cyl(n, tuple(o + Vector(c)), ax, r1, r2, L, k, 'weapon', segs)
    if kind == 'pistol':
        B('Slide', (0, .03, .006), (.02, .1, .026), 'gun', .003)
        B('Frame', (0, .02, -.01), (.019, .08, .012), 'polymer')
        B('PGrip', (0, -.012, -.04), (.018, .03, .058), 'polymer', .004)
        return
    if kind == 'flamer':
        # flame squad (2026-12-14): a flamethrower wand: rear pistol grip and valve, fuel pipe under the barrel, perforated heat
        # shield, nozzle and an igniter box under the muzzle; the hose stub leaves the rear grip downward
        C('Wand', (0, -.09, .012), (0, 1, 0), .015, .015, .33, 'gun', 10)
        C('FuelPipe', (0, -.07, -.008), (0, 1, 0), .008, .008, .31, 'steel', 8)
        C('Shroud', (0, .13, .012), (0, 1, 0), .024, .024, .12, 'steel', 12)
        for yy in (.17, .23): C('ShroudRib', (0, yy, .012), (0, 1, 0), .026, .026, .008, 'gun', 12)
        C('Nozzle', (0, .25, .012), (0, 1, 0), .019, .012, .05, 'gun', 10)
        B('Igniter', (0, .265, -.016), (.016, .035, .016), 'steel', .002)
        B('Valve', (0, -.02, .034), (.022, .035, .02), 'steel', .003)
        B('Grip', (0, -.045, -.034), (.018, .022, .05), 'polymer', .004, (1, 1.2))
        B('ForeGrip', (-.004, .09, -.032), (.018, .022, .045), 'polymer', .004)
        C('HoseStub', (0, -.09, -.004), (0, -.35, -1), .011, .011, .09, 'rubber', 8)
        B('Sling', (-.015, .0, -.01), (.003, .2, .008), 'webbing')
        return
    if kind == 'launcher':
        x = .052
        C('Tube', (x, -.24, .03), (0, 1, 0), .038, .038, .56, 'uniform2', 12)
        C('Bell', (x, .32, .03), (0, 1, 0), .046, .042, .05, 'gun', 12)
        C('Back', (x, -.27, .03), (0, -1, 0), .044, .05, .05, 'gun', 12)
        B('LGrip', (x, .02, -.04), (.018, .028, .06), 'polymer', .003)
        B('LFore', (x, .17, -.035), (.018, .024, .05), 'polymer', .003)
        B('Sight', (x - .045, .04, .045), (.02, .06, .035), 'gun', .003)
        C('SightLens', (x - .045, .072, .045), (0, 1, 0), .009, .009, .003, 'optic', 8)
        return
    ak = kind == 'ak'; L = .82 if kind == 'carbine' else 1.0
    furn = 'wood' if ak else 'polymer'
    B('Upper', (0, 0, .012), (.026, .15, .03), 'gun', .003)
    B('Lower', (0, -.012, -.012), (.024, .1, .024), 'gun', .003)
    if ak:
        B('Handguard', (0, .12, .008), (.03, .11, .03), 'wood', .006)
    else:
        rings = [ring_on(o + Vector((0, y, .014)), (0, 1, 0), .019, .019, 8, 2.6) for y in (.075, .075 + .13 * L)]
        bevel(loft('Handguard', rings, 'polymer', 'weapon'), .002, 1, 30)
    end = .075 + .13 * L
    C('Barrel', (0, end, .014), (0, 1, 0), .0055, .0055, .09 * L, 'gun', 8)
    if kind == 'carbine':
        C('Suppressor', (0, end + .05 * L, .014), (0, 1, 0), .013, .013, .1, 'gun', 10)
    else:
        C('Muzzle', (0, end + .09 * L, .014), (0, 1, 0), .009, .008, .028, 'gun', 8)
    B('FrontSight', (0, end - .005, .04), (.006, .01, .022))
    if ak:
        for i in range(3): B('Mag', (0, .03 - i * .014, -.034 - i * .022), (.016, .03, .024), 'gun')
    else:
        for i in range(3): B('Mag', (0, .028 - i * .009, -.034 - i * .022), (.016, .03, .024), 'gun')
    B('Grip', (0, -.045, -.034), (.018, .022, .05), furn, .004, (1, 1.2))
    if ak:
        B('Stock', (0, -.13, -.006), (.026, .1, .045), 'wood', .006, (1, .8))
    else:
        C('Buffer', (0, -.07, .012), (0, -1, 0), .011, .011, .07, 'gun', 8)
        B('Stock', (0, -.135, .002), (.024, .065, .048), 'polymer', .006, (1, .7))
        B('Butt', (0, -.17, -.002), (.026, .012, .06), 'rubber')
        B('Rail', (0, .03, .03), (.012, .17, .006))
        C('Optic', (0, -.012, .05), (0, 1, 0), .0145, .0145, .055, 'gun', 10)
        B('OpticMount', (0, .015, .037), (.014, .03, .012))
        C('Lens', (0, .043, .05), (0, 1, 0), .012, .012, .002, 'optic', 10)
    B('Sling', (-.015, -.02, -.01), (.003, .2, .008), 'webbing')


# ------------------------------------------------------------------ roles
ROLE_KIT = {
    # role: headgear, torso, back, face, bulk, belt extras
    0: ('combat', 'carrier', 'assault', 'skin', 1.0),
    1: ('hardhat', 'carrier_light', 'tools', 'skin', 1.0),
    2: ('cap', 'chest_rig', 'satchel', 'skin', .97),
    3: ('bump', 'carrier_sf', 'hydration', 'balaclava', 1.03),
    4: ('exo', 'exo', 'none', 'skin', 1.16),
    5: ('combat', 'carrier', 'rockets', 'skin', 1.0),
    6: ('combat', 'carrier', 'mortar', 'skin', 1.0),
    7: ('combat', 'carrier', 'fuel', 'skin', 1.0),   # flame squad (2026-12-14): the trooper firing his flamer
    8: ('combat', 'carrier', 'fuel_slung', 'skin', 1.0),   # flame2 (2026-12-20): the flame trooper with his rifle, the wand stowed
}


HEAD_K, HAND_K = .91, .88   # trailer pass 4: head (with headgear) and hand scale


def _shrink(objs, pivot, k):
    for ob in objs:
        if ob.type != 'MESH': continue
        for v in ob.data.vertices: v.co = pivot + (v.co - pivot) * k


def build(role, weapon_kind, weapon_at, el, wr, coll):
    """Builds role's parts into coll. el(s), wr(s) give the rig's rest elbow and wrist. Returns (body_parts, team_parts)."""
    COLL[0] = coll
    before = set(coll.objects)
    hg, torso, back, face, bulk = ROLE_KIT[role]
    shell = body(bulk)
    fit = Fit(shell)
    pre = set(coll.objects)
    head(face, glasses=face == 'skin' and hg not in ('exo',))
    head_objs = [o for o in coll.objects if o not in pre]
    hand_objs = {}
    for sx in (-1, 1):
        pre = set(coll.objects)
        hand(sx, el(sx), wr(sx))
        hand_objs[sx] = [o for o in coll.objects if o not in pre]
    for sx in (-1, 1): boot(sx, 1.08 if role == 4 else 1.0)
    team_before = set(coll.objects)
    if hg in ('combat', 'bump', 'exo'): helmet(hg)
    elif hg == 'cap': cap()
    elif hg == 'hardhat': hardhat()
    head_objs += [o for o in coll.objects if o not in team_before]
    if torso == 'carrier': carrier(fit, bulk)
    elif torso == 'carrier_sf': carrier(fit, bulk, 'sf')
    elif torso == 'carrier_light': carrier(fit, bulk, 'light')
    elif torso == 'chest_rig': chest_rig(fit)
    elif torso == 'exo': exo_armour(fit)
    if role != 4:
        for sx in (-1, 1):
            side = 'R' if sx > 0 else 'L'
            # knee pad on the shin (reads in the kneel) and a cargo pocket on the outer thigh
            blob('KneePad', (sx * .077, .062, .262), (.034, .016, .036), 'kit2~nopads', 'shin.' + side, 6, 4)
            rbox('Cargo', (sx * .128, .012, .37), (.016, .05, .06), 'uniform2', 'thigh.' + side, .008, 1)
    # per-man variety (2026-12-13): rolled sleeves (a rolled cuff below the elbow; the forearm turns to skin in the shader)
    # and a neck scarf; not for the balaclava'd special forces or the armoured exo
    if role in (3, 4):
        for p in shell.data.polygons: p.material_index = 0
    else:
        for sx in (-1, 1):
            e, w = Vector(el(sx)), Vector(wr(sx)); d = (w - e).normalized()
            c = e + (w - e) * .17
            rings = [ring_on(tuple(c + d * o), tuple(d), r, r * .97, 10, 2.2) for o, r in ((-.012, .036), (0, .04), (.012, .035))]   # 10 sides (LOD0 budget)
            loft('Cuff', rings, 'uniform2~cuff', 'forearm.' + ('R' if sx > 0 else 'L'), False, False)
        if role != 2:
            rings = [ring_on((0, -.004, z), (0, 0, 1), r, r * .96, 14, 2) for z, r in ((.752, .066), (.776, .058), (.8, .046))]
            loft('Scarf', rings, 'kit2~scarf', 'chest', False, False)   # single sided (LOD0 budget): its inside is the neck
    belt(fit, ((60, .04, 'steel'),) if role == 1 else ())
    # 2026-12-13 (LOD0 budget, 4,500 triangles): the smooth body shell takes a light collapse once the kit is fitted to it
    dec = shell.modifiers.new('dec', 'DECIMATE'); dec.ratio = BODY_RATIO; dec.use_symmetry = True; dec.symmetry_axis = 'X'
    if back != 'none': pack(fit, back)
    weapon(weapon_kind, weapon_at)
    # trailer pass 4 (user: "close soldiers look toy-like ... less chunky heads and hands"): the head with its headgear
    # and the gloved hands come down to a man's proportions (head and helmet ~1/7.6 of his height, was ~1/7; hands 12 %
    # smaller), scaled about the chin and the grip so the neck and the hold on the weapon stay where they were
    _shrink(head_objs, Vector((0, .006, .806)), HEAD_K)
    for sx in (-1, 1):
        w, e = Vector(wr(sx)), Vector(el(sx))
        _shrink(hand_objs[sx], w + (w - e).normalized() * .04, HAND_K)
    objs = [o for o in coll.objects if o not in before]
    team = [o for o in objs if all(m and m.get('se_key', '').startswith('team') for m in o.data.materials)]
    return [o for o in objs if o not in team], team
