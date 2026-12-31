# Shattered Empires — Blender mesh kit and exporter.
#
# Assets are modelled as real hard-surface parts in Blender (profiles extruded into solids,
# chamfered edges, lathed wheels and barrels), then baked for the game's instanced renderer:
#   * vertex colour  = palette colour x ray-traced ambient occlusion (contact shadows between parts)
#   * uv1.x          = SurfaceKind (selects the material layer in SE/InstancedLit)
#   * normals        = area-weighted, split at 38 degrees (hard edges stay crisp, curved parts smooth)
# Blender is right-handed Z-up; Unity is left-handed Y-up. (x, y, z) -> (x, z, y) is a reflection, so
# Blender's counter-clockwise front faces become Unity's clockwise front faces without re-winding.
# Blender +Y (forward) therefore becomes Unity +Z, the convention of the game's meshes.
#
# Output (.bytes, little endian):  'SEM1' u32 vertexCount u32 indexCount
#   float3 position[v]  float3 normal[v]  u8x4 color[v]  float surface[v]  float2 uv[v]  u32 index[i]
import bmesh, math, struct, random
from mathutils import Vector, Matrix
from mathutils.bvhtree import BVHTree

# SurfaceKind (Runtime/Rendering/SurfaceTextures.cs)
PLAIN, CONCRETE, BRICK, SHEET, ROOFTILE, ASPHALT, ARMOR, RUBBER, FABRIC, GLASS, SOIL, ROCK, FOLIAGE, SKIN = range(14)
WOOD = 15   # artaudit 2026-12-23: procedural timber grain (SEMaterials.hlsl SE_SURFACE_WOOD); 14 is the tread band

# Master-material library (artaudit 2026-12-23; docs/art/ART_BIBLE.md §5, Runtime/Rendering/MasterMaterials.cs: keep the two
# tables in step). Canonical sRGB albedo and surface kind of each master material, for new world models (buildings,
# props, bridges, objectives): use these keys instead of ad-hoc colours so Blender models, code-built geometry and the
# bought packs' photos sit in one palette and one lighting response. The shader holds the roughness range, brightness
# band and wear per kind whatever the vertex colour, so these are the starting values, not a limit.
MASTER = {
    'm_paint':    ((.50, .53, .48), SHEET),     # painted metal (structures; units keep ARMOR)
    'm_paint2':   ((.42, .45, .41), SHEET),     # second tone of painted metal
    'm_concrete': ((.58, .57, .53), CONCRETE),
    'm_concrete2':((.50, .49, .46), CONCRETE),
    'm_brick':    ((.55, .40, .32), BRICK),
    'm_wood':     ((.45, .36, .26), WOOD),
    'm_rubber':   ((.15, .15, .14), RUBBER),
    'm_canvas':   ((.56, .54, .43), FABRIC),
    'm_glass':    ((.24, .30, .33), GLASS),
    'm_asphalt':  ((.33, .33, .32), ASPHALT),
    'm_tile':     ((.50, .34, .28), ROOFTILE),
    'm_steel':    ((.46, .48, .47), SHEET),     # bare and galvanised steel
    'm_hazard':   ((.62, .50, .18), SHEET),     # hazard and signal paint: field paint, never toy yellow
}

# Palette entries: colour (multiplied by the instance's faction paint) and surface kind.
PAL = {
    'paint':  ((.88, .90, .84), ARMOR),   # faction-painted armour
    'edge':   ((.72, .74, .68), ARMOR),   # secondary painted plates
    'paint2': ((.90, .92, .86), ARMOR),   # vehicles lane: the atlas turret tone (se_atlas), painted armour here
    'skirt':  ((.80, .82, .76), ARMOR),   # vehicles lane: the atlas skirt tone (se_atlas), painted armour here
    'dark':   ((.22, .23, .22), ARMOR),   # unpainted dark fittings
    'steel':  ((.50, .53, .52), ARMOR),   # bare steel, tools
    'gun':    ((.15, .155, .16), ARMOR),   # trailer pass 3: blackened gun steel (machine guns, barrels seen up close)
    'rubber': ((.15, .15, .15), RUBBER),
    'glass':  ((.30, .48, .58), GLASS),
    'optic':  ((.20, .60, .70), GLASS),
    'lamp':   ((.98, .90, .68), GLASS),
    'tail':   ((.85, .28, .16), GLASS),
    'canvas': ((.78, .76, .62), FABRIC),
    'sheet':  ((.84, .86, .80), SHEET),   # painted sheet metal (soft-skin vehicles)
    'grille': ((.12, .12, .12), ARMOR),
    'brass':  ((.62, .52, .30), ARMOR),
    'wood':   ((.42, .31, .20), PLAIN),
    'polymer':((.26, .27, .25), ARMOR),
    # soldiers: uniform and helmet cover take the faction tint; skin is exempt from tinting in the shader
    'cloth':  ((.86, .87, .80), FABRIC),
    'cloth2': ((.70, .72, .64), FABRIC),
    'webbing':((.46, .47, .40), FABRIC),
    'skin':   ((.80, .62, .48), SKIN),
    'boot':   ((.17, .15, .13), RUBBER),
    'glove':  ((.24, .23, .21), FABRIC),
    'hardhat':((.86, .70, .36), PLAIN),
    # tanks (build_tanks.py, 2026-11-20): 'trim' parts live in the team-colour trim meshes (white x the team colour);
    # 'glow' is exempt from the instance tint (SKIN surface), so lenses stay cyan and glow where the instance emits
    'trim':   ((.96, .96, .94), ARMOR),
    'glow':   ((.30, .50, .52), SKIN),   # vehicles lane: a coated-lens teal (was a toy cyan .55 .95 1)
    'lens':   ((.11, .14, .15), SKIN),   # vehicles lane pass 2: dark coated sensor glass for the autonomous tank (no glow)
    # atlas-textured vehicles (se_atlas.py, 2026-12-12): extra keys; their real look is the atlas bake (se_atlas.SPEC)
    'tarp':   ((.34, .35, .25), FABRIC),
    'jerry':  ((.30, .33, .22), ARMOR),
    'cable':  ((.22, .21, .19), ARMOR),
    'team':   ((.90, .90, .88), ARMOR),
    'stores': ((.80, .81, .79), ARMOR),   # 2026-12-19: air-to-air missiles and other light-grey stores
}
PAL.update(MASTER)   # artaudit: the master keys are palette keys too
# artaudit 2026-12-23: the muddied lower part of a sandbag (Asset.sandbag mud=); builders may override the colour
PAL.setdefault('sandbag_mud', ((.43, .37, .28), FABRIC))


# Level-of-detail build mode (2026-12-12, art round 2): builders run unchanged while DETAIL[0] > 0, and every part
# is made cheaper: no chamfers, fewer segments on cylinders, lathes and ellipsoids. se_lod.py sets it while it
# re-runs the builders to assemble the merged low LODs. 0 (the default) changes nothing.
DETAIL = [0]

def _segs(n, floor=4):
    d = DETAIL[0]
    if d <= 0: return n
    return max(floor, int(round(n * (.5 if d == 1 else .34))))


class Asset:
    """One exported mesh, built from parts in a single bmesh. A face int layer stores the palette key."""

    def __init__(self, name):
        self.name = name
        self.bm = bmesh.new()
        self.mat = self.bm.faces.layers.int.new('pal')
        self.bone_layer = self.bm.faces.layers.int.new('bone')
        self.bone = 0      # parts built while set are rigidly bound to this deform bone (skinned assets)
        self.keys = list(PAL.keys())

    # -------------------------------------------------------------- parts
    def _tag(self, faces, key):
        idx = self.keys.index(key)
        for f in faces:
            f[self.mat] = idx
            f[self.bone_layer] = self.bone

    def ellipsoid(self, c, r, key='cloth', segs=12, rings=8):
        """Ellipsoid centred at c with radii r (organic forms: heads, muscles, padding)."""
        before = set(self.bm.faces)
        segs, rings = _segs(segs, 6), _segs(rings, 4)
        res = bmesh.ops.create_uvsphere(self.bm, u_segments=segs, v_segments=rings, radius=1)
        for v in res['verts']:
            v.co = Vector((c[0] + v.co.x * r[0], c[1] + v.co.y * r[1], c[2] + v.co.z * r[2]))
        faces = [f for f in self.bm.faces if f not in before]
        return self._finish(faces, key, 0)

    # artaudit 2026-12-23 (user: "improve sandbag designs"): one filled sandbag as a soft form, not a bevelled box.
    # Cross-section: a flat, spread base (the bag slumps under its own fill and the course above), bulging sides and a
    # broad rounded crown. Along its length it is a pillow: full in the middle, the ends pressed thin (top and bottom
    # meet at the seam) but nearly full width; one end folded under, the other gathered into a tied neck with a short
    # ear. bend (radians across the bag) curves it round an arc so courses follow a curved wall instead of chording it.
    # mud (0..1) gives the faces in the lower part of the bag the muddy key. ~100 triangles (LOD: 20, no tie).
    # ten points, every turn under the exporter's 38 degree normal split, so the crown shades round, not faceted
    BAG_SECTION = ((.44, 0.), (.53, .26), (.50, .55), (.38, .82), (.15, .98), (-.15, .98), (-.38, .82), (-.50, .55), (-.53, .26), (-.44, 0.))
    BAG_SECTION_LO = ((.44, 0.), (.52, .40), (0., 1.), (-.52, .40), (-.44, 0.))

    def sandbag(self, c, ang, L=.052, W=.032, H=.022, key='sandbag', bend=0., mud=0., mud_key='sandbag_mud', seed=0, tie=1,
                lo=False, role=None):
        """A filled sandbag lying at c (bottom centre) along heading ang (0 = +Y): L long, W wide, H high."""
        rnd = random.Random(seed * 7919 + 17)
        lo = lo or DETAIL[0] > 0
        sec = self.BAG_SECTION_LO if lo else self.BAG_SECTION
        us = (-.96, -.68, 0., .68, .96) if not lo else (-.9, .9)
        sa, ca = math.sin(ang), math.cos(ang)
        R = (L / bend) if abs(bend) > 1e-4 else None
        sag = (rnd.random() - .5) * .16          # the crown dips or swells a little bag to bag
        lean = (rnd.random() - .5) * .10         # slumped to one side
        def P(u, y, z):
            s = u * L * .5
            if R is not None:                    # bend round a centre at across = R
                phi = s / R
                s, y = math.sin(phi) * (R - y), R - math.cos(phi) * (R - y)
            return Vector((c[0] + s * sa + y * ca, c[1] + s * ca - y * sa, c[2] + z))
        before = set(self.bm.faces)
        rings = []
        for u in us:
            e = max(0., 1 - abs(u) ** 3) ** .5   # pillow: thick middle, thin pressed ends
            ws, hs = .80 + .20 * e, .22 + .78 * e
            zc = H * .40 * (1 - e)               # the end seam sits a little above the ground
            r = []
            for (py, pz) in sec:
                y = py * W * ws + lean * W * pz * e
                z = zc + pz * H * hs * (1 + sag * e * (pz > .5))
                if not lo and 0 < pz < 1: y += (rnd.random() - .5) * .03 * W; z += (rnd.random() - .5) * .03 * H
                r.append(self.bm.verts.new(P(u, y, z if pz > 0 else zc * .5)))
            rings.append(r)
        n = len(sec)
        for k in range(len(rings) - 1):
            r0, r1 = rings[k], rings[k + 1]
            for i in range(n):
                j = (i + 1) % n
                self.bm.faces.new((r0[i], r0[j], r1[j], r1[i]))
        def fan(r, tip, flip):
            for i in range(n):
                j = (i + 1) % n
                self.bm.faces.new((r[j], r[i], tip) if not flip else (r[i], r[j], tip))
        fan(rings[0], self.bm.verts.new(P(-1.01, 0., H * .30)), False)        # the folded end
        zt = H * .38
        neck = self.bm.verts.new(P(1.04, 0., zt))
        fan(rings[-1], neck, True)                                             # gathered into the neck
        if tie and not lo:
            # the ear: a short flattened tuft past the tie (two crossed blades, four triangles)
            tw, tl = W * (.16 + rnd.random() * .06), .09 + rnd.random() * .06   # tl: in half-lengths
            tip = self.bm.verts.new(P(1.04 + tl, (rnd.random() - .5) * W * .2, zt + (rnd.random() - .3) * H * .25))
            l = self.bm.verts.new(P(1.06, -tw, zt)); rr = self.bm.verts.new(P(1.06, tw, zt))
            up = self.bm.verts.new(P(1.06, 0., zt + tw * .7)); dn = self.bm.verts.new(P(1.06, 0., zt - tw * .5))
            for (p0, p1) in ((l, up), (up, rr), (rr, dn), (dn, l)):
                self.bm.faces.new((p0, p1, tip))
        faces = [f for f in self.bm.faces if f not in before]
        bmesh.ops.recalc_face_normals(self.bm, faces=faces)
        self._tag(faces, key)
        if mud > 0 and mud_key in self.keys:
            low = c[2] + H * mud
            self._tag([f for f in faces if max(v.co.z for v in f.verts) <= low + 1e-6], mud_key)
        return self

    def limb(self, p0, p1, r0, r1, key='cloth', segs=14):
        """A tapered limb segment between two points with rounded joint caps."""
        d = Vector(p1) - Vector(p0)
        self.cyl(p0, d, r0, r1, d.length, key, segs, bevel=0)
        self.ellipsoid(p0, (r0, r0, r0), key, segs, 6)
        return self

    def _new(self, before):
        return [f for f in self.bm.faces if f.index < 0 or f not in before]

    def _finish(self, geom_faces, key, bevel):
        self._tag(geom_faces, key)
        if bevel > 0 and DETAIL[0] <= 0:
            edges = {e for f in geom_faces for e in f.edges}
            sharp = [e for e in edges if len(e.link_faces) == 2 and e.calc_face_angle(0) > math.radians(30)]
            if sharp:
                res = bmesh.ops.bevel(self.bm, geom=sharp, offset=bevel, offset_type='OFFSET', segments=1,
                                      profile=.5, affect='EDGES', clamp_overlap=True)
                self._tag(res['faces'], key)
        return self

    def box(self, c, s, key='paint', bevel=.006, taper=None):
        """Centre c, full size s. taper=(sx, sy) scales the top face (sloped sides)."""
        before = set(self.bm.faces)
        r = bmesh.ops.create_cube(self.bm, size=1)
        vs = r['verts']
        for v in vs:
            x, y, z = v.co
            if taper and z > 0:
                x *= taper[0]; y *= taper[1]
            v.co = Vector((c[0] + x * s[0], c[1] + y * s[1], c[2] + z * s[2]))
        faces = [f for f in self.bm.faces if f not in before]
        return self._finish(faces, key, bevel)

    def prism(self, pts, axis, a, b, key='paint', bevel=.006, inset=None):
        """Extrude a closed 2D profile. axis 'x': pts are (y, z), solid spans x in [a, b] (side profile).
        axis 'z': pts are (x, y), spans z in [a, b] (plan outline); inset scales the top (sloped walls)."""
        before = set(self.bm.faces)
        def P(p, t):
            if axis == 'x': return Vector((t, p[0], p[1]))
            if axis == 'y': return Vector((p[0], t, p[1]))
            return Vector((p[0], p[1], t))
        bottom = [self.bm.verts.new(P(p, a)) for p in pts]
        if axis == 'z' and inset:
            cx = sum(p[0] for p in pts) / len(pts); cy = sum(p[1] for p in pts) / len(pts)
            top = [self.bm.verts.new(P((cx + (p[0] - cx) * inset[0], cy + (p[1] - cy) * inset[1]), b)) for p in pts]
        else:
            top = [self.bm.verts.new(P(p, b)) for p in pts]
        n = len(pts)
        self.bm.faces.new(list(reversed(bottom)))
        self.bm.faces.new(top)
        for i in range(n):
            j = (i + 1) % n
            self.bm.faces.new((bottom[i], bottom[j], top[j], top[i]))
        faces = [f for f in self.bm.faces if f not in before]
        bmesh.ops.recalc_face_normals(self.bm, faces=faces)
        return self._finish(faces, key, bevel)

    def cyl(self, c, axis, r1, r2, length, key='steel', segs=16, bevel=.003, caps=True):
        """Cylinder/cone from c along axis ('x','y','z' or a Vector) for length; r1 at c, r2 at the far end."""
        before = set(self.bm.faces)
        d = Vector({'x': (1, 0, 0), 'y': (0, 1, 0), 'z': (0, 0, 1)}[axis]) if isinstance(axis, str) else Vector(axis).normalized()
        rot = Vector((0, 0, 1)).rotation_difference(d).to_matrix().to_4x4()
        m = Matrix.Translation(Vector(c) + d * length * .5) @ rot
        segs = _segs(segs, 5)
        bmesh.ops.create_cone(self.bm, cap_ends=caps, cap_tris=False, segments=segs, radius1=r1, radius2=r2,
                              depth=length, matrix=m)
        faces = [f for f in self.bm.faces if f not in before]
        return self._finish(faces, key, bevel)

    def beam(self, p0, p1, r, key='steel', segs=6):
        d = Vector(p1) - Vector(p0)
        return self.cyl(p0, d, r, r, d.length, key, segs, bevel=0)

    def lathe(self, profile, axis, key='steel', segs=24, bevel=0, center=(0, 0, 0)):
        """Revolve (radius, along) points about axis through center: wheels, hubs, barrels."""
        before = set(self.bm.faces)
        d = Vector({'x': (1, 0, 0), 'y': (0, 1, 0), 'z': (0, 0, 1)}[axis])
        rot = Vector((0, 0, 1)).rotation_difference(d).to_matrix()
        segs = _segs(segs, 6)
        rings = []
        for (rad, t) in profile:
            if rad < 1e-5:   # a pole: one vertex, joined with triangles
                rings.append([self.bm.verts.new(Vector(center) + rot @ Vector((0, 0, t)))] * segs)
                continue
            ring = []
            for k in range(segs):
                a = k / segs * math.tau
                ring.append(self.bm.verts.new(Vector(center) + rot @ Vector((math.cos(a) * rad, math.sin(a) * rad, t))))
            rings.append(ring)
        for i in range(len(rings) - 1):
            for k in range(segs):
                kk = (k + 1) % segs
                quad = (rings[i][k], rings[i][kk], rings[i + 1][kk], rings[i + 1][k])
                uniq = []
                for v in quad:
                    if v not in uniq: uniq.append(v)
                if len(uniq) >= 3: self.bm.faces.new(uniq)
        if profile[0][0] > 1e-4: self.bm.faces.new(list(reversed(rings[0])))
        if profile[-1][0] > 1e-4: self.bm.faces.new(rings[-1])
        faces = [f for f in self.bm.faces if f not in before]
        bmesh.ops.recalc_face_normals(self.bm, faces=faces)
        return self._finish(faces, key, bevel)

    def mirror_x(self, build):
        """Run build(sign) for both sides."""
        for s in (-1, 1): build(s)
        return self

    # -------------------------------------------------------------- level-of-detail assembly (se_lod.py)
    def merge(self, src, matrix=None, skip=None):
        """Copy another (unexported) asset's geometry into this one through a 4x4 matrix, keeping palette keys and
        bones. A matrix with a negative determinant (a mirror) has its faces re-wound so they still face out.
        skip(key) -> True leaves out faces of that palette key (e.g. 'glow' lenses that belong to another mesh)."""
        m = matrix if matrix is not None else Matrix.Identity(4)
        flip = m.to_3x3().determinant() < 0
        vmap = {}
        for v in src.bm.verts:
            vmap[v] = self.bm.verts.new(m @ v.co)
        for f in src.bm.faces:
            key = src.keys[f[src.mat]]
            if skip and skip(key): continue
            vs = [vmap[v] for v in f.verts]
            if flip: vs.reverse()
            try:
                g = self.bm.faces.new(vs)
            except ValueError:
                continue
            g[self.mat] = self.keys.index(key)
            g[self.bone_layer] = f[src.bone_layer]
        return self

    def islands(self):
        """Connected face groups (each primitive part is one)."""
        seen, out = set(), []
        for f in self.bm.faces:
            if f in seen: continue
            seen.add(f); stack, isl = [f], []
            while stack:
                g = stack.pop(); isl.append(g)
                for e in g.edges:
                    for h in e.link_faces:
                        if h not in seen:
                            seen.add(h); stack.append(h)
            out.append(isl)
        return out

    def drop_small(self, min_long, min_thin, keep_keys=()):
        """Remove parts too small to read at a LOD's distance: an island goes when its longest extent is under
        min_long, or it is thinner than min_thin (antennas, rails, bolts, thin cables). Thickness is surface area over
        three times the length (about a rod's diameter, two thirds of a plate's width), so a leaning rod whose box is
        wide still counts as thin."""
        kill = []
        for isl in self.islands():
            vs = {v for g in isl for v in g.verts}
            ext = sorted(max(v.co[k] for v in vs) - min(v.co[k] for v in vs) for k in range(3))
            area = sum(g.calc_area() for g in isl)
            if keep_keys and self.keys[isl[0][self.mat]].split('~')[0] in keep_keys: continue   # artaudit: e.g. sandbag courses
            if ext[2] < min_long or area / (3 * max(ext[2], 1e-6)) < min_thin: kill.extend(isl)
        if kill: bmesh.ops.delete(self.bm, geom=kill, context='FACES')
        return self

    def tri_count(self):
        return sum(len(f.verts) - 2 for f in self.bm.faces)

    def decimate(self, target):
        """Collapse-decimate to about `target` triangles when over it. Palette keys and bones are carried over from
        the nearest original face, so they survive whatever the modifier does to attributes."""
        tris = self.tri_count()
        if tris <= target: return self
        import bpy
        bmesh.ops.triangulate(self.bm, faces=self.bm.faces[:])
        self.bm.faces.ensure_lookup_table()
        src = BVHTree.FromBMesh(self.bm)
        keys = [(f[self.mat], f[self.bone_layer]) for f in self.bm.faces]
        me = bpy.data.meshes.new(self.name + '_dec')
        self.bm.to_mesh(me)
        ob = bpy.data.objects.new(self.name + '_dec', me)
        bpy.context.scene.collection.objects.link(ob)
        mod = ob.modifiers.new('dec', 'DECIMATE')
        mod.ratio = max(.02, target / tris)
        dg = bpy.context.evaluated_depsgraph_get()
        ev = ob.evaluated_get(dg)
        out = ev.to_mesh()
        nb = bmesh.new(); nb.from_mesh(out)
        ev.to_mesh_clear()
        bpy.data.objects.remove(ob); bpy.data.meshes.remove(me)
        pal = nb.faces.layers.int.get('pal')
        bone = nb.faces.layers.int.get('bone')
        if pal is None or bone is None:
            # the modifier dropped the face attributes: take them from the nearest original face
            pal = pal or nb.faces.layers.int.new('pal')
            bone = bone or nb.faces.layers.int.new('bone')
            for f in nb.faces:
                _, _, idx, _ = src.find_nearest(f.calc_center_median())
                if idx is not None:
                    f[pal], f[bone] = keys[idx]
        self.bm.free()
        self.bm, self.mat, self.bone_layer = nb, pal, bone
        return self

    # -------------------------------------------------------------- bake + export
    def export(self, path, ao_radius=.09, ao_rays=20, ao_strength=.62, ground_ao=None, split_angle=38, atlas=None, scale=1.):
        """atlas (base-art 2026-12-12, opt-in): (layer, rule) writes SEM2 in the InstancedLit tiling mode. rule(key,
        surface, face normal) -> (tile 0..15, repeat size in model units) or None (that face stays on the vertex-colour
        path). Tiled faces get box-projected UVs (the dominant normal axis), offset by +64 so they stay positive (the
        decoder treats u < -0.5 as untextured); the vertex colour (palette x AO) still multiplies the texture.
        scale (2026-12-30): the written size of the whole model; tiled textures keep their real repeat size."""
        bm = self.bm
        bmesh.ops.triangulate(bm, faces=bm.faces[:])
        bm.verts.ensure_lookup_table(); bm.faces.ensure_lookup_table()
        bm.normal_update()
        bvh = BVHTree.FromBMesh(bm)
        # Fixed, cosine-weighted hemisphere directions about +Z (deterministic builds); each vertex turns them
        # onto its normal. Cosine weighting is the proper ambient integral: grazing rays (which hit the next
        # part over on almost any flat deck) count for little, rays toward the sky for a lot.
        rnd = random.Random(7)
        dirs = []
        for k in range(ao_rays):
            u1, u2 = (k + rnd.random()) / ao_rays, rnd.random()
            r, phi = math.sqrt(u1), 2 * math.pi * u2
            dirs.append(Vector((r * math.cos(phi), r * math.sin(phi), math.sqrt(max(0., 1 - u1)))))
        # split_angle (2026-12-12, opt-in): organic low-poly parts (soldiers' 8-sided limbs) pass ~60 to shade round
        cos_split = math.cos(math.radians(split_angle))
        verts, index, lookup, ao_cache = [], [], {}, {}
        # Hits closer than this are coincident or touching geometry (a slab laid on a deck, a band on a drum):
        # not occlusion. Without it, coplanar roof decks baked to near-black.
        ao_min = max(.004, ao_radius * .06)

        def corner_normal(v, f):
            n = Vector()
            for g in v.link_faces:
                if g.normal.dot(f.normal) >= cos_split:
                    n += g.normal * max(g.calc_area(), 1e-9)
            return n.normalized() if n.length > 0 else f.normal

        def occlusion(p, n):
            key = (round(p.x, 4), round(p.y, 4), round(p.z, 4), round(n.x, 2), round(n.y, 2), round(n.z, 2))
            if key in ao_cache: return ao_cache[key]
            origin = p + n * .0015
            basis = Vector((0, 0, 1)).rotation_difference(n) if n.length > 0 else None
            hit = 0.0
            for d in dirs:
                w = basis @ d if basis is not None else d
                loc, _, _, dist = bvh.ray_cast(origin, w, ao_radius)
                if loc is not None and dist > ao_min: hit += 1 - (dist - ao_min) / (ao_radius - ao_min)
            o = hit / len(dirs)
            # Sky-facing faces always see most of the sky: never let a deck, roof or pad bake dark.
            if n.z > .5: o = min(o, .30 + (1 - n.z) * .5)
            if ground_ao is not None:   # vehicles sit on the ground: darken the underside and lower flanks
                o = max(o, max(0., 1 - (p.z - ground_ao) / .12) * .55 * max(0., -n.z * .5 + .5))
            ao_cache[key] = o
            return o

        tiling = {}   # vertex index in verts -> (tile, u, v)
        for f in bm.faces:
            fkey = self.keys[f[self.mat]]
            col, surf = PAL[fkey]
            bone = f[self.bone_layer]
            tl = atlas[1](fkey, surf, f.normal) if atlas else None
            if tl is not None:
                fn = f.normal; ax = max(range(3), key=lambda i: abs(fn[i]))
                pu, pv = ((0, 1), (1, 2), (0, 2))[(2, 0, 1).index(ax)]   # z: (x, y); x: (y, z); y: (x, z)
            for v in f.verts:
                n = corner_normal(v, f)
                ao = occlusion(v.co, n)
                shade = 1 - ao * ao_strength
                # env-art 2026-12-12: optional per-vertex colour (smooth burn / grime gradients); absent = palette colour
                vcol = self.colour_fn(fkey, v.co, n, col) if getattr(self, 'colour_fn', None) else col
                c = tuple(max(0, min(255, int(round(ch * shade * 255)))) for ch in vcol)
                uvk = None
                if tl is not None:
                    uvk = (tl[0], round(v.co[pu] * scale / tl[1] + 64, 5), round(v.co[pv] * scale / tl[1] + 64, 5))
                key = (v.index, round(n.x, 3), round(n.y, 3), round(n.z, 3), c, surf, bone, uvk)
                i = lookup.get(key)
                if i is None:
                    i = len(verts); lookup[key] = i
                    verts.append((v.co.copy(), n, c, surf, bone))
                    if uvk is not None: tiling[i] = uvk
                index.append(i)
        with open(path, 'wb') as fh:
            if atlas:
                name = atlas[0].encode('ascii')[:35]
                fh.write(b'SEM2'); fh.write(struct.pack('<II', len(verts), len(index)))
                fh.write(name + b'\0' * (36 - len(name)))
            else:
                fh.write(b'SEM1'); fh.write(struct.pack('<II', len(verts), len(index)))
            for p, _, _, _, _ in verts: fh.write(struct.pack('<3f', p.x * scale, p.z * scale, p.y * scale))
            for _, n, _, _, _ in verts: fh.write(struct.pack('<3f', n.x, n.z, n.y))
            for _, _, c, _, _ in verts: fh.write(struct.pack('<4B', c[0], c[1], c[2], 255))
            for _, _, _, s, _ in verts: fh.write(struct.pack('<f', float(s)))
            # uv0.x = deform bone index for skinned assets (0 for rigid models); uv0.y = -(tile + 1) on tiled vertices.
            for i, (_, _, _, _, b) in enumerate(verts):
                t = tiling.get(i)
                fh.write(struct.pack('<2f', float(b), -(t[0] + 1.) if t else 0.))
            if atlas:
                for i in range(len(verts)):
                    t = tiling.get(i)
                    fh.write(struct.pack('<2f', t[1], t[2]) if t else struct.pack('<2f', -1., -1.))
            fh.write(struct.pack('<%dI' % len(index), *index))
        self.baked = verts, index
        bm.free()
        return len(verts), len(index) // 3

    def preview_object(self, collection, armature=None, bone_names=None):
        """After export: a Blender object of the baked mesh (vertex colours; skinned to armature if given)."""
        import bpy
        verts, index = self.baked
        me = bpy.data.meshes.new(self.name)
        me.from_pydata([tuple(v[0]) for v in verts], [], [tuple(index[i:i + 3]) for i in range(0, len(index), 3)])
        col = me.color_attributes.new('Col', 'BYTE_COLOR', 'POINT')
        for i, v in enumerate(verts): col.data[i].color = (v[2][0] / 255, v[2][1] / 255, v[2][2] / 255, 1)
        me.update()
        ob = bpy.data.objects.new(self.name, me)
        collection.objects.link(ob)
        if armature is not None and bone_names:
            groups = [ob.vertex_groups.new(name=n) for n in bone_names]
            for i, v in enumerate(verts): groups[v[4]].add([i], 1.0, 'REPLACE')
            mod = ob.modifiers.new('Rig', 'ARMATURE'); mod.object = armature
            ob.parent = armature
        return ob
