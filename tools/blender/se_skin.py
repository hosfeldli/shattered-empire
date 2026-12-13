# Shattered Empires — export of modelled, smooth-skinned Blender objects (2026-12-12, art: stylised-realism pass).
#
# The older se_meshkit.Asset builds a mesh from primitives with one bone per face. This module exports real Blender
# objects instead: parts modelled in the viewport (modifiers, bevels, weighted normals), weighted to an armature with
# up to two bones per vertex, their colour painted by a Cycles bake into vertex colour.
#
#   prepare(objs, name)        duplicates the parts in rest pose with their modifiers applied (Armature removed) and
#                              joins them into one object (custom normals, vertex groups and material slots kept)
#   bake_colours(ob, ...)      Cycles bake of each material's albedo x ambient occlusion x grime into a corner colour
#                              attribute 'Col' (the materials' 'se_key' names the palette entry)
#   lod(ob, ratio)             a decimated copy (colours and weights interpolated, re-limited to two bones)
#   export(ob, path, bones)    SEM1 writer
#
# SEM1 for skinned meshes (docs/art/ANIMATION.md §2): uv0.x = first deform bone (as before), uv0.y = 0 for a rigid vertex
# or (second bone + 1) + its weight (weight in [0, 0.5], the smaller of the two), so old rigid meshes stay valid.
import bpy, bmesh, math, struct
from mathutils import Vector

SURF = {'PLAIN': 0, 'CONCRETE': 1, 'BRICK': 2, 'SHEET': 3, 'ROOFTILE': 4, 'ASPHALT': 5, 'ARMOR': 6, 'RUBBER': 7,
        'FABRIC': 8, 'GLASS': 9, 'SOIL': 10, 'ROCK': 11, 'FOLIAGE': 12, 'SKIN': 13}


def _select_only(objs, active=None):
    for o in bpy.context.view_layer.objects: o.select_set(False)
    for o in objs: o.select_set(True)
    bpy.context.view_layer.objects.active = active or (objs[0] if objs else None)


def prepare(objs, name, coll=None):
    """Rest-pose copies of objs with modifiers applied (Armature dropped), joined into one object named name."""
    coll = coll or bpy.context.scene.collection
    dups = []
    dg = bpy.context.evaluated_depsgraph_get()
    for ob in objs:
        arm_mods = [m for m in ob.modifiers if m.type == 'ARMATURE']
        saved = [(m, m.show_viewport) for m in arm_mods]
        for m in arm_mods: m.show_viewport = False
        dg.update()
        ev = ob.evaluated_get(dg)
        me = bpy.data.meshes.new_from_object(ev, preserve_all_data_layers=True, depsgraph=dg)
        for m, v in saved: m.show_viewport = v
        d = bpy.data.objects.new(ob.name + '_x', me)
        d.matrix_world = ob.matrix_world.copy()
        coll.objects.link(d)
        # vertex groups by name (new_from_object keeps the weights but the object needs the group names)
        for g in ob.vertex_groups: d.vertex_groups.new(name=g.name)
        dups.append(d)
    dg.update()
    _select_only(dups, dups[0])
    if len(dups) > 1: bpy.ops.object.join()
    out = bpy.context.view_layer.objects.active
    out.name = name; out.data.name = name
    bpy.ops.object.transform_apply(location=True, rotation=True, scale=True)
    return out


def _bake_material(src, ao_distance, grime):
    """An emission material: palette colour x AO x a grime gradient toward the ground (bake source)."""
    key = src.get('se_key', src.name)
    col = src.get('se_col', (.8, .8, .8))
    m = bpy.data.materials.new('bake_' + key)
    m.use_nodes = True
    nt = m.node_tree; nt.nodes.clear()
    out = nt.nodes.new('ShaderNodeOutputMaterial')
    em = nt.nodes.new('ShaderNodeEmission')
    ao = nt.nodes.new('ShaderNodeAmbientOcclusion'); ao.samples = 32; ao.inputs['Distance'].default_value = ao_distance
    ao.only_local = False
    rgb = nt.nodes.new('ShaderNodeRGB'); rgb.outputs[0].default_value = tuple(col) + (1,)
    # ao strength: lerp(1, ao, strength)
    mixao = nt.nodes.new('ShaderNodeMix'); mixao.data_type = 'FLOAT'
    mixao.inputs['A'].default_value = 1.0; mixao.inputs['Factor'].default_value = src.get('se_ao', .65)
    nt.links.new(ao.outputs['AO'], mixao.inputs['B'])
    mul = nt.nodes.new('ShaderNodeMix'); mul.data_type = 'RGBA'; mul.blend_type = 'MULTIPLY'; mul.inputs['Factor'].default_value = 1
    nt.links.new(rgb.outputs[0], mul.inputs['A'])
    # grime: below grime[0] (height), mix toward dust by up to grime[1] (dark boots lighten, light cloth darkens)
    geo = nt.nodes.new('ShaderNodeNewGeometry')
    sep = nt.nodes.new('ShaderNodeSeparateXYZ'); nt.links.new(geo.outputs['Position'], sep.inputs[0])
    mr = nt.nodes.new('ShaderNodeMapRange'); mr.inputs['From Min'].default_value = 0; mr.inputs['From Max'].default_value = grime[0]
    mr.inputs['To Min'].default_value = 1; mr.inputs['To Max'].default_value = 0
    nt.links.new(sep.outputs['Z'], mr.inputs['Value'])
    gm = nt.nodes.new('ShaderNodeMath'); gm.operation = 'MULTIPLY'; gm.inputs[1].default_value = grime[1] * src.get('se_grime', 1.0)
    nt.links.new(mr.outputs['Result'], gm.inputs[0])
    soil = nt.nodes.new('ShaderNodeMix'); soil.data_type = 'RGBA'; soil.blend_type = 'MIX'
    soil.inputs['B'].default_value = (.46, .40, .32, 1)   # dust and dried mud
    nt.links.new(gm.outputs[0], soil.inputs['Factor'])
    nt.links.new(mul.outputs['Result'], soil.inputs['A'])
    aocol = nt.nodes.new('ShaderNodeCombineColor')
    for ch in ('Red', 'Green', 'Blue'): nt.links.new(mixao.outputs['Result'], aocol.inputs[ch])
    nt.links.new(aocol.outputs[0], mul.inputs['B'])
    last = soil.outputs['Result']
    wear = src.get('se_wear', 0)
    if wear > 0:
        # edge wear (2026-12-13): convex edges (pointiness) lighten toward bare metal / faded cloth
        wm = nt.nodes.new('ShaderNodeMapRange'); wm.inputs['From Min'].default_value = .505; wm.inputs['From Max'].default_value = .56
        wm.inputs['To Min'].default_value = 0; wm.inputs['To Max'].default_value = wear
        nt.links.new(geo.outputs['Pointiness'], wm.inputs['Value'])
        worn = nt.nodes.new('ShaderNodeRGB')
        worn.outputs[0].default_value = tuple(min(1, c * 1.55 + .1) for c in col) + (1,)
        wmix = nt.nodes.new('ShaderNodeMix'); wmix.data_type = 'RGBA'; wmix.blend_type = 'MIX'
        nt.links.new(wm.outputs['Result'], wmix.inputs['Factor'])
        nt.links.new(last, wmix.inputs['A'])
        wmul = nt.nodes.new('ShaderNodeMix'); wmul.data_type = 'RGBA'; wmul.blend_type = 'MULTIPLY'; wmul.inputs['Factor'].default_value = 1
        nt.links.new(worn.outputs[0], wmul.inputs['A']); nt.links.new(aocol.outputs[0], wmul.inputs['B'])
        nt.links.new(wmul.outputs['Result'], wmix.inputs['B'])
        last = wmix.outputs['Result']
    nt.links.new(last, em.inputs['Color'])
    nt.links.new(em.outputs[0], out.inputs['Surface'])
    return m


def bake_colours(ob, ao_distance=.04, grime=(.12, .35), samples=64):
    """Bakes palette colour x AO x grime into ob's corner colour attribute 'Col' (Cycles)."""
    scene = bpy.context.scene
    prev_engine = scene.render.engine
    scene.render.engine = 'CYCLES'
    scene.cycles.samples = samples
    try: scene.cycles.device = 'GPU'
    except Exception: pass
    me = ob.data
    if 'Col' in me.color_attributes: me.color_attributes.remove(me.color_attributes['Col'])
    ca = me.color_attributes.new('Col', 'FLOAT_COLOR', 'POINT')   # per vertex: no corner splits on smooth parts
    me.color_attributes.active_color = ca
    originals = list(me.materials)
    bakes = [_bake_material(m, ao_distance, grime) for m in originals]
    for i, b in enumerate(bakes): me.materials[i] = b
    _select_only([ob])
    scene.render.bake.target = 'VERTEX_COLORS'
    bpy.ops.object.bake(type='EMIT', target='VERTEX_COLORS')
    for i, m in enumerate(originals): me.materials[i] = m
    for b in bakes: bpy.data.materials.remove(b)
    scene.render.engine = prev_engine
    return ob


def lod(ob, ratio, name, bones):
    """A decimated copy (collapse), with weights re-limited to two bones per vertex."""
    me = ob.data.copy(); d = ob.copy(); d.data = me; d.name = name
    bpy.context.scene.collection.objects.link(d)
    for m in list(d.modifiers): d.modifiers.remove(m)
    dec = d.modifiers.new('dec', 'DECIMATE'); dec.ratio = ratio; dec.use_collapse_triangulate = True
    _select_only([d])
    bpy.ops.object.modifier_apply(modifier='dec')
    limit_weights(d, bones)
    return d


def limit_weights(ob, bones, limit=2):
    names = set(bones)
    for v in ob.data.vertices:
        gs = sorted([(g.weight, g.group) for g in v.groups if ob.vertex_groups[g.group].name in names], reverse=True)
        for w, gi in gs[limit:]: ob.vertex_groups[gi].remove([v.index])


def export(ob, path, bones, surfaces=None, min_weight=.02, atlas=None):
    """SEM1 (Unity space) with uv0 = (bone, second bone + 1 + weight); colour from 'Col', surface from the material's
    'se_surf' (SurfaceKind name). Returns (vertices, triangles).
    atlas = (layer, keys, scale) writes SEM2 instead (2026-12-12, uniform camouflage): faces whose material se_key is in
    keys sample the atlas layer at a box projection of the rest-pose position (scale: atlas units per model unit), every
    other face keeps the vertex-colour path (atlas u = -1). The vertex colour (palette x AO x grime) still multiplies.
    2026-12-13 (infantry layout, atlas = (layer, keys, scale, 'quad')): EVERY face samples the layer, so the faction tint
    no longer reaches the kit: camouflage keys project into the left half (u .0-.5; the shader mirrors it and moves it to
    the lower half per man), FABRIC faces into the fabric quadrant (u .5-1, v 0-.5), everything else onto the white patch.
    The vertex colour alpha carries the material's per-man variant code ('se_var', 255 = none)."""
    me = ob.data
    bm_tri = me.copy()
    tmp = bpy.data.objects.new('_tri', bm_tri); bpy.context.scene.collection.objects.link(tmp)
    tmp.matrix_world = ob.matrix_world
    for g in ob.vertex_groups: tmp.vertex_groups.new(name=g.name)
    _select_only([tmp])
    tri = tmp.modifiers.new('tri', 'TRIANGULATE'); tri.keep_custom_normals = True
    bpy.ops.object.modifier_apply(modifier='tri')
    me = tmp.data
    bidx = {n: i for i, n in enumerate(bones)}
    gname = {g.index: g.name for g in tmp.vertex_groups}
    col = me.color_attributes.get('Col')
    normals = me.corner_normals
    surf_of = []
    atl_of = [bool(atlas) and m is not None and m.get("se_key", "") in atlas[1] for m in me.materials]
    quad = bool(atlas) and len(atlas) > 3 and atlas[3] == 'quad'
    # 'simple' (2026-12-13, the operational-zoom figure: a posed, unskinned LOD): team faces sample the A = 1 patch (the
    # instance colour is the team colour), camouflage keys the A = .3 patch (a light team cast), the rest the white patch
    simple = bool(atlas) and len(atlas) > 3 and atlas[3] == 'simple'
    team_of = [m is not None and m.get('se_key', '').startswith('team') for m in me.materials]
    fab_of = [m is not None and m.get('se_surf', '') == 'FABRIC' for m in me.materials]
    var_of = [int(m.get('se_var', 255)) if m else 255 for m in me.materials]
    for m in me.materials:
        s = m.get('se_surf', 'PLAIN') if m else 'PLAIN'
        surf_of.append(SURF.get(s, 0) if isinstance(s, str) else int(s))
    vskin = []
    for v in me.vertices:
        gs = sorted([(g.weight, bidx[gname[g.group]]) for g in v.groups if gname.get(g.group) in bidx and g.weight > 0], reverse=True)[:2]
        if not gs: gs = [(1., 0)]
        if len(gs) == 2 and gs[1][0] / (gs[0][0] + gs[1][0]) >= min_weight:
            w2 = gs[1][0] / (gs[0][0] + gs[1][0])
            vskin.append((float(gs[0][1]), gs[1][1] + 1 + min(w2, .5)))
        else:
            vskin.append((float(gs[0][1]), 0.))
    verts, index, lookup = [], [], {}
    for poly in me.polygons:
        s = surf_of[poly.material_index] if surf_of else 0
        for li in poly.loop_indices:
            vi = me.loops[li].vertex_index
            n = normals[li].vector
            c = (col.data[vi].color if col.domain == 'POINT' else col.data[li].color) if col else (1, 1, 1, 1)
            # linear float colour -> 8-bit sRGB-free storage (the game reads vertex colour as authored values)
            c8 = tuple(max(0, min(255, int(round(ch * 255)))) for ch in c[:3])
            uv = (-1., -1.)
            mi = poly.material_index
            a8 = var_of[mi] if var_of else 255
            if simple:
                a8 = 255
                uv = (.92, .62) if team_of[mi] else (.82, .62) if atl_of[mi] else (.97, .97)
            elif quad:
                co, k = me.vertices[vi].co, atlas[2]
                ax = max(range(3), key=lambda j: abs(poly.normal[j]))
                a, b = [(1, 2), (0, 2), (0, 1)][ax]
                if team_of[mi]: uv = (.625 + co[a] * .6, .83 + (co[b] - (.88 if b == 2 else 0)) * .6)   # team gear: scuffed paint, A = 1
                elif atl_of[mi]: uv = (.25 + co[a] * k + ax * .04, .03 + co[b] * k)
                elif fab_of[mi]: uv = (.75 + co[a] * k * .9, .03 + co[b] * k)
                else: uv = (.97, .97)
            elif atl_of and atl_of[poly.material_index]:
                co, k = me.vertices[vi].co, atlas[2]
                ax = max(range(3), key=lambda j: abs(poly.normal[j]))   # box projection by the face normal (no stretch)
                a, b = [(1, 2), (0, 2), (0, 1)][ax]
                uv = (.5 + co[a] * k + ax * .1, .35 + co[b] * k)   # stays inside the clamped layer for k <= .6
            key = (vi, round(n.x, 3), round(n.y, 3), round(n.z, 3), c8, a8, s, round(uv[0], 4), round(uv[1], 4))
            i = lookup.get(key)
            if i is None:
                i = len(verts); lookup[key] = i
                verts.append((me.vertices[vi].co.copy(), n.copy(), c8 + (a8,), s, vskin[vi], uv))
            index.append(i)
    with open(path, 'wb') as fh:
        if atlas:
            nm = atlas[0].encode("ascii")[:35]
            fh.write(b'SEM2'); fh.write(struct.pack('<II', len(verts), len(index))); fh.write(nm + bytes(36 - len(nm)))
        else:
            fh.write(b'SEM1'); fh.write(struct.pack('<II', len(verts), len(index)))
        for p, *_ in verts: fh.write(struct.pack('<3f', p.x, p.z, p.y))
        for _, n, *_ in verts: fh.write(struct.pack('<3f', n.x, n.z, n.y))
        for _, _, c, *_ in verts: fh.write(struct.pack('<4B', c[0], c[1], c[2], c[3]))
        for _, _, _, s, *_ in verts: fh.write(struct.pack('<f', float(s)))
        for _, _, _, _, b, _ in verts: fh.write(struct.pack('<2f', b[0], b[1]))
        if atlas:
            for *_, uv in verts: fh.write(struct.pack('<2f', uv[0], uv[1]))
        fh.write(struct.pack('<%dI' % len(index), *index))
    bpy.data.objects.remove(tmp, do_unlink=True); bpy.data.meshes.remove(bm_tri) if bm_tri.users == 0 else None
    return len(verts), len(index) // 3
