# Shattered Empires — texture-atlas pipeline (2026-12-12, art lead: vehicles to stylised realism).
#
# Vertex colour cannot carry camouflage, panel lines, stencils or wear. Atlas models instead carry their own UVs into
# one layer of a shared texture array (Resources/Textures/UnitAtlas/<layer>.png, listed in layers.txt), bound globally
# as _SE_UnitAtlas by ModelLibrary and sampled by SE/InstancedLit:
#   RGB = baked albedo in vertex-colour space (paint and camouflage x ambient occlusion x grime x edge wear x dust)
#   A   = team mask: 1 where the instance colour (the team colour for atlas models) multiplies the paint
# All parts of one vehicle (hull, turret, gun, wheels, LOD-only track band) share a layer; they are modelled together in
# their assembled "drawn" space (what the renderer shows, before the vehicle scale), unwrapped and packed into one UV
# square, baked in Cycles with every part present (AO between parts), and exported each in its own pivot space.
#
#   mats()                                       the authoring materials (keys in SPEC; se_meshkit.PAL holds the same keys)
#   to_object(asset, name, coll)                 a se_meshkit.Asset as a Blender object with one material slot per key
#   finish(ob, bevel=..., weld=...)              weighted normals (and optional bevel modifier) applied
#   pack([objs], margin)                         smart-project every part, then pack all islands into one square
#   bake(objs, layer, out_png, size, markings)   Cycles bake: colour pass + team-mask pass -> one RGBA PNG (+ .meta)
#   export(ob, path, layer, scale, origin)       SEM2 writer (part space = (drawn - origin) / scale)
#   lod(objs, ratio, name)                       a joined, collapse-decimated copy (UVs carried) for merged LODs
#
# SEM2 (little endian): 'SEM2' u32 v u32 i char[36] layer, float3 pos[v], float3 normal[v], u8x4 colour[v],
# float surface[v], float2 uv0[v], float2 atlasUV[v] (u < -0.5: vertex-colour path), u32 index[i].
import bpy, bmesh, math, os, struct
from mathutils import Vector, Matrix

SURF = {'PLAIN': 0, 'CONCRETE': 1, 'BRICK': 2, 'SHEET': 3, 'ROOFTILE': 4, 'ASPHALT': 5, 'ARMOR': 6, 'RUBBER': 7,
        'FABRIC': 8, 'GLASS': 9, 'SOIL': 10, 'ROCK': 11, 'FOLIAGE': 12, 'SKIN': 13}

# Paint scheme (stylised realism): a three-tone disruptive camouflage, sRGB-valued like vertex colour, slightly
# lighter and warmer than real paint so it survives the desaturating grade. Every faction shares it; the team colour
# lives in the markings (team mask), never in the paint.
# vehicles lane (2026-12-22, user: vehicles 'too cartoonish'): lower-saturation, closer-valued tones like real NATO-style
# paint seen through dust (the old olive was a toy green and the black patches read as cartoon blots)
CAMO = [(.335, .335, .262), (.315, .285, .225), (.205, .205, .185)]   # olive drab, earth brown, dark drab
CAMO_AIR = [(.56, .59, .61), (.44, .47, .50), (.36, .38, .41)]   # aircraft: two greys (third tone a darker grey)
CAMO_HELI = [(.30, .33, .25), (.24, .26, .21), (.16, .17, .15)]  # helicopters: dark green tones
# second pass (2026-12-22): ground vehicles' camouflage at a smaller, crisper scale (drawn units; was 1.9: two soft blobs a
# hull, read as a smeared texture); aircraft keep their own
CAMO_SCALE_GROUND = 4.6
DUST = (.47, .42, .34)   # vehicles lane 2026-12-22: a little darker (the lower hull and wheels read as pale toy plastic)
STEEL = (.50, .50, .48)

# Authoring materials. col: base colour, or 'camo'. surf: SurfaceKind. wear: edge wear to bare metal (0..1).
# grime: lower-hull dirt and cavity grime (0..1). ao: ambient occlusion strength. team: the whole part is a team marking.
SPEC = {
    'paint':   dict(col='camo', surf='ARMOR', wear=1.0, grime=1.0, ao=.85),
    'edge':    dict(col='camo', surf='ARMOR', wear=1.2, grime=1.0, ao=.85, shade=.86),   # bolted-on plates, a touch darker
    # second pass (2026-12-22): tonal steps so turret, hull and skirts do not merge into one flat green
    'paint2':  dict(col='camo', surf='ARMOR', wear=1.0, grime=.9, ao=.85, shade=1.07),   # turret: a touch lighter (sun-faded)
    'skirt':   dict(col='camo', surf='ARMOR', wear=1.3, grime=1.25, ao=.85, shade=.90),  # side skirts: darker, dirtier
    'dark':    dict(col=(.20, .20, .19), surf='ARMOR', wear=.5, grime=.6, ao=.7),
    'steel':   dict(col=STEEL, surf='ARMOR', wear=0, grime=.6, ao=.7),
    'gun':     dict(col=(.12, .125, .13), surf='ARMOR', wear=.9, grime=.35, ao=.75),   # trailer pass 3: blackened gun steel, worn bright on the edges
    # 2026-12-13: tyres are dark grey dusty rubber (they read as black blocks), glass is dark tinted (the shader adds the
    # Fresnel sky reflection; the pale blue read as a solid block on canopies and windscreens)
    'rubber':  dict(col=(.19, .185, .17), surf='RUBBER', wear=0, grime=1.2, ao=.6),
    'glass':   dict(col=(.07, .095, .11), surf='GLASS', wear=0, grime=0, ao=.3),
    'optic':   dict(col=(.075, .095, .10), surf='GLASS', wear=0, grime=0, ao=.3),   # vehicles lane: dark coated glass (was a toy cyan)
    'lamp':    dict(col=(.95, .90, .72), surf='GLASS', wear=0, grime=0, ao=.3),
    'tail':    dict(col=(.80, .22, .14), surf='GLASS', wear=0, grime=0, ao=.3),
    'canvas':  dict(col=(.46, .43, .32), surf='FABRIC', wear=0, grime=.8, ao=.9),
    'tarp':    dict(col=(.34, .35, .25), surf='FABRIC', wear=0, grime=.8, ao=.9),
    'grille':  dict(col=(.10, .10, .10), surf='ARMOR', wear=0, grime=.4, ao=.6),
    'brass':   dict(col=(.62, .52, .30), surf='ARMOR', wear=0, grime=.3, ao=.6),
    'wood':    dict(col=(.42, .31, .20), surf='PLAIN', wear=0, grime=.6, ao=.8),
    'jerry':   dict(col=(.30, .33, .22), surf='ARMOR', wear=.8, grime=.6, ao=.8),
    'cable':   dict(col=(.22, .21, .19), surf='ARMOR', wear=0, grime=.6, ao=.6),
    'team':    dict(col=(.90, .90, .88), surf='ARMOR', wear=1.0, grime=.8, ao=.85, team=1),
    'trim':    dict(col=(.90, .90, .88), surf='ARMOR', wear=1.0, grime=.8, ao=.85, team=1),
    'glow':    dict(col=(.30, .50, .52), surf='SKIN', wear=0, grime=0, ao=0),   # vehicles lane: coated-lens teal (was toy cyan)
    'lens':    dict(col=(.11, .14, .15), surf='SKIN', wear=0, grime=0, ao=0),   # vehicles lane pass 2: dark coated sensor glass
    'sheet':   dict(col='camo', surf='ARMOR', wear=.8, grime=1.0, ao=.85),   # soft-skin vehicles: painted sheet metal
    'polymer': dict(col=(.26, .27, .25), surf='ARMOR', wear=0, grime=.5, ao=.7),
    # crews riding on vehicles (scout): field uniform, skin, kit
    'cloth':   dict(col=(.42, .43, .33), surf='FABRIC', wear=0, grime=.8, ao=.8),
    'cloth2':  dict(col=(.36, .37, .29), surf='FABRIC', wear=0, grime=.8, ao=.8),
    'webbing': dict(col=(.30, .30, .24), surf='FABRIC', wear=0, grime=.6, ao=.8),
    'skin':    dict(col=(.80, .62, .48), surf='SKIN', wear=0, grime=0, ao=.6),
    'boot':    dict(col=(.17, .15, .13), surf='RUBBER', wear=0, grime=1.0, ao=.6),
    'glove':   dict(col=(.24, .23, .21), surf='FABRIC', wear=0, grime=.4, ao=.6),
    'hardhat': dict(col=(.86, .70, .36), surf='PLAIN', wear=.4, grime=.5, ao=.7),
    # 2026-12-19 (the fighter jet): light-grey missiles and stores, never camouflaged or team-marked
    'stores':  dict(col=(.78, .79, .77), surf='ARMOR', wear=.3, grime=.25, ao=.7),
}

# ------------------------------------------------------------------ objects
def mats():
    out = {}
    for k, s in SPEC.items():
        m = bpy.data.materials.get('sa_' + k) or bpy.data.materials.new('sa_' + k)
        m['sa_key'] = k
        c = CAMO[0] if s['col'] == 'camo' else s['col']
        m.diffuse_color = tuple(c) + (1,)
        out[k] = m
    return out


def to_object(asset, name, coll=None, smooth_angle=40):
    """se_meshkit.Asset -> mesh object (one material slot per palette key used; faces keep their keys)."""
    coll = coll or bpy.context.scene.collection
    M = mats()
    bm = asset.bm
    keys_used = sorted({asset.keys[f[asset.mat]] for f in bm.faces})
    slot = {k: i for i, k in enumerate(keys_used)}
    me = bpy.data.meshes.new(name)
    bm.to_mesh(me)
    for k in keys_used: me.materials.append(M[k])
    pal = me.attributes.get('pal')
    for p in me.polygons:
        p.material_index = slot[asset.keys[pal.data[p.index].value]] if pal else 0
    for a in ('pal', 'bone'):
        if a in me.attributes: me.attributes.remove(me.attributes[a])
    ob = bpy.data.objects.new(name, me)
    coll.objects.link(ob)
    finish(ob, smooth_angle)
    return ob


def finish(ob, smooth_angle=40):
    """Merge coincident verts, smooth by angle and weighted normals (hard-surface shading), applied."""
    me = ob.data
    bm = bmesh.new(); bm.from_mesh(me)
    bmesh.ops.remove_doubles(bm, verts=bm.verts, dist=1e-5)
    bm.to_mesh(me); bm.free()
    for p in me.polygons: p.use_smooth = True
    sel([ob])
    try:
        bpy.ops.object.shade_smooth_by_angle(angle=math.radians(smooth_angle), keep_sharp_edges=True)
    except Exception:
        pass
    wn = ob.modifiers.new('wn', 'WEIGHTED_NORMAL'); wn.keep_sharp = True; wn.weight = 50
    apply_mods(ob)
    return ob


def cull(asset, rule):
    """Delete faces the game camera never sees (bellies, bottoms resting on a deck) from a se_meshkit.Asset before
    to_object: rule(centre, normal) -> True. Saves triangles and atlas space."""
    bm = asset.bm
    bm.normal_update()
    dead = [f for f in bm.faces if rule(f.calc_center_median(), f.normal)]
    if dead: bmesh.ops.delete(bm, geom=dead, context='FACES')
    return len(dead)


def apply_mods(ob):
    sel([ob])
    for m in list(ob.modifiers):
        try: bpy.ops.object.modifier_apply(modifier=m.name)
        except Exception: ob.modifiers.remove(m)


def sel(objs, active=None):
    for o in bpy.context.view_layer.objects:
        if o is not None: o.select_set(False)
    for o in objs: o.select_set(True)
    bpy.context.view_layer.objects.active = active or (objs[0] if objs else None)


# ------------------------------------------------------------------ UVs
def pack(objs, margin=.003, angle=55, weights=None):
    """Smart-project each part, scale islands to one texel density (weights: {obj name: density factor}), then pack
    every island of every part into the unit square."""
    for ob in objs:
        if not ob.data.uv_layers: ob.data.uv_layers.new(name='UVMap')
    sel(objs)
    bpy.ops.object.mode_set(mode='EDIT')
    bpy.ops.mesh.select_all(action='SELECT')
    bpy.ops.uv.smart_project(angle_limit=math.radians(angle), island_margin=margin, area_weight=0, correct_aspect=True, scale_to_bounds=False)
    bpy.ops.uv.select_all(action='SELECT')
    bpy.ops.uv.average_islands_scale()
    bpy.ops.object.mode_set(mode='OBJECT')
    if weights:
        for ob in objs:
            f = weights.get(ob.name, 1.0)
            if f != 1.0:
                uv = ob.data.uv_layers.active.data
                for d in uv: d.uv = d.uv * math.sqrt(f)
    sel(objs)
    bpy.ops.object.mode_set(mode='EDIT')
    bpy.ops.mesh.select_all(action='SELECT')
    bpy.ops.uv.select_all(action='SELECT')
    try:
        bpy.ops.uv.pack_islands(udim_source='CLOSEST_UDIM', rotate=True, margin_method='FRACTION', margin=margin, shape_method='CONCAVE')
    except TypeError:
        bpy.ops.uv.pack_islands(rotate=True, margin=margin)
    bpy.ops.object.mode_set(mode='OBJECT')


# ------------------------------------------------------------------ bake
def _n(nt, kind, **kw):
    node = nt.nodes.new(kind)
    for k, v in kw.items(): setattr(node, k, v)
    return node


def _math(nt, op, a, b=None, clamp=False):
    m = _n(nt, 'ShaderNodeMath', operation=op, use_clamp=clamp)
    for i, x in enumerate((a, b)):
        if x is None: continue
        if isinstance(x, (int, float)): m.inputs[i].default_value = x
        else: nt.links.new(x, m.inputs[i])
    return m.outputs[0]


def _mix(nt, fac, a, b):
    m = _n(nt, 'ShaderNodeMix', data_type='RGBA', blend_type='MIX')
    for sock, x in ((m.inputs['Factor'], fac), (m.inputs[6], a), (m.inputs[7], b)):
        if isinstance(x, (int, float)): sock.default_value = x
        elif isinstance(x, tuple): sock.default_value = tuple(x) + ((1,) if len(x) == 3 else ())
        else: nt.links.new(x, sock)
    return m.outputs[2]


def _mul(nt, a, b):
    m = _n(nt, 'ShaderNodeMix', data_type='RGBA', blend_type='MULTIPLY')
    m.inputs['Factor'].default_value = 1
    for sock, x in ((m.inputs[6], a), (m.inputs[7], b)):
        if isinstance(x, tuple): sock.default_value = tuple(x) + ((1,) if len(x) == 3 else ())
        elif isinstance(x, (int, float)): sock.default_value = (x, x, x, 1)
        else: nt.links.new(x, sock)
    return m.outputs[2]


def _smooth(nt, x, e0, e1):
    m = _n(nt, 'ShaderNodeMapRange', interpolation_type='SMOOTHSTEP')
    m.inputs['From Min'].default_value = e0; m.inputs['From Max'].default_value = e1
    nt.links.new(x, m.inputs['Value'])
    return m.outputs['Result']


def _noise(nt, pos, scale, detail=2, rough=.5, distort=0.):
    nz = _n(nt, 'ShaderNodeTexNoise')
    nz.inputs['Scale'].default_value = scale; nz.inputs['Detail'].default_value = detail
    nz.inputs['Roughness'].default_value = rough; nz.inputs['Distortion'].default_value = distort
    nt.links.new(pos, nz.inputs['Vector'])
    return nz.outputs['Fac']


def _n_val(nt, v):
    """A float socket as a grey colour (for _mul)."""
    cc = _n(nt, 'ShaderNodeCombineColor')
    for ch in ('Red', 'Green', 'Blue'): nt.links.new(v, cc.inputs[ch])
    return cc.outputs[0]


def _shape_mask(nt, pos, shapes):
    """1 inside any marking shape (drawn-space): ('box', centre, half, yaw) boxes and ('disc', centre, r, half_h)."""
    total = None
    for sh in shapes:
        if sh[0] == 'box':
            _, c, h, yaw = (sh + (0,))[:4]
            d = _n(nt, 'ShaderNodeVectorMath', operation='SUBTRACT'); nt.links.new(pos, d.inputs[0]); d.inputs[1].default_value = c
            v = d.outputs[0]
            if yaw:
                r = _n(nt, 'ShaderNodeVectorRotate', rotation_type='Z_AXIS'); r.inputs['Angle'].default_value = -yaw
                nt.links.new(v, r.inputs['Vector']); v = r.outputs[0]
            a = _n(nt, 'ShaderNodeVectorMath', operation='ABSOLUTE'); nt.links.new(v, a.inputs[0])
            s = _n(nt, 'ShaderNodeVectorMath', operation='SUBTRACT'); nt.links.new(a.outputs[0], s.inputs[0]); s.inputs[1].default_value = h
            sep = _n(nt, 'ShaderNodeSeparateXYZ'); nt.links.new(s.outputs[0], sep.inputs[0])
            mx = _math(nt, 'MAXIMUM', _math(nt, 'MAXIMUM', sep.outputs[0], sep.outputs[1]), sep.outputs[2])
            m = _math(nt, 'LESS_THAN', mx, 0.)
        else:   # disc in the xy plane
            _, c, r, hh = sh
            d = _n(nt, 'ShaderNodeVectorMath', operation='SUBTRACT'); nt.links.new(pos, d.inputs[0]); d.inputs[1].default_value = c
            sep = _n(nt, 'ShaderNodeSeparateXYZ'); nt.links.new(d.outputs[0], sep.inputs[0])
            rr = _math(nt, 'SQRT', _math(nt, 'ADD', _math(nt, 'MULTIPLY', sep.outputs[0], sep.outputs[0]), _math(nt, 'MULTIPLY', sep.outputs[1], sep.outputs[1])))
            m = _math(nt, 'MULTIPLY', _math(nt, 'LESS_THAN', rr, r), _math(nt, 'LESS_THAN', _math(nt, 'ABSOLUTE', sep.outputs[2]), hh))
        total = m if total is None else _math(nt, 'MAXIMUM', total, m)
    return total


def _bake_material(src, mode, markings, ground=0.0, camo_scale=1.9, seed=0.0, camo=None, panels=0.0, mark_fade=0.0):
    camo = camo or CAMO
    """Emission material for the bake. mode 'col' -> final albedo, 'mask' -> team mask in R."""
    key = src.get('sa_key', 'paint')
    s = SPEC[key]
    m = bpy.data.materials.new('bk_%s_%s' % (mode, key))
    m.use_nodes = True
    nt = m.node_tree; nt.nodes.clear()
    out = _n(nt, 'ShaderNodeOutputMaterial'); em = _n(nt, 'ShaderNodeEmission')
    nt.links.new(em.outputs[0], out.inputs['Surface'])
    geo = _n(nt, 'ShaderNodeNewGeometry')
    pos = geo.outputs['Position']
    seppos = _n(nt, 'ShaderNodeSeparateXYZ'); nt.links.new(pos, seppos.inputs[0])
    sepn = _n(nt, 'ShaderNodeSeparateXYZ'); nt.links.new(geo.outputs['Normal'], sepn.inputs[0])
    team = 1.0 if s.get('team') else 0.0
    shape = _shape_mask(nt, pos, markings) if markings and s['col'] == 'camo' else None
    # bodycam2 (the scout buggy): a sun-faded, scuffed marking; the shape scaled down and broken by a fine wear noise
    if mark_fade and shape is not None:
        wear = _smooth(nt, _noise(nt, pos, 90., 3, .65), .38, .62)
        shape = _math(nt, 'MULTIPLY', shape, _math(nt, 'MULTIPLY', _math(nt, 'ADD', _math(nt, 'MULTIPLY', wear, .55), .45), 1.0 - mark_fade))
    if mode == 'mask':
        val = shape if shape is not None else team
        if isinstance(val, float):
            em.inputs['Color'].default_value = (val, val, val, 1)
        else:
            nt.links.new(val, em.inputs['Color'])
        return m
    # --- base colour
    if s['col'] == 'camo':
        off = _n(nt, 'ShaderNodeVectorMath', operation='ADD'); nt.links.new(pos, off.inputs[0]); off.inputs[1].default_value = (seed, seed * .7, 0)
        p = off.outputs[0]
        n1 = _noise(nt, p, camo_scale, 2, .45, .35)
        off2 = _n(nt, 'ShaderNodeVectorMath', operation='ADD'); nt.links.new(p, off2.inputs[0]); off2.inputs[1].default_value = (7.3, 2.1, 5.5)
        n2 = _noise(nt, off2.outputs[0], camo_scale * 1.3, 2, .45, .35)
        brown = _smooth(nt, n1, .505, .515)
        black = _smooth(nt, n2, .585, .595)
        c = _mix(nt, brown, camo[0], camo[1])
        c = _mix(nt, black, c, camo[2])
        if s.get('shade'): c = _mul(nt, c, s['shade'])
        # painted markings: near-white under the team mask (the team colour multiplies it in game)
        if shape is not None: c = _mix(nt, shape, c, (.90, .90, .88))
    else:
        c = tuple(s['col'])
    # subtle paint mottling / fading (large and fine)
    mott = _noise(nt, pos, 14., 4, .6)
    fade = _math(nt, 'ADD', _math(nt, 'MULTIPLY', _math(nt, 'SUBTRACT', mott, .5), .16), 1.0)
    c = _mul(nt, c, fade)
    # --- panel lines (2026-12-13, aircraft): thin dark seams on a grid in drawn space, frames along the fuselage (y) and
    # ribs across the wings (x), jittered by a low noise so the grid does not read as graph paper; panels = strength
    if panels and s['col'] == 'camo':
        jit = _math(nt, 'MULTIPLY', _math(nt, 'SUBTRACT', _noise(nt, pos, 3., 1, .5), .5), .03)
        def seam(coord, freq):
            q = _math(nt, 'ADD', _math(nt, 'MULTIPLY', _math(nt, 'ADD', coord, jit), freq), .5)
            d = _math(nt, 'ABSOLUTE', _math(nt, 'SUBTRACT', _math(nt, 'FRACT', q), .5))
            return _math(nt, 'SUBTRACT', 1.0, _smooth(nt, d, .03, .075))
        line = _math(nt, 'MAXIMUM', seam(seppos.outputs['Y'], 11.), _math(nt, 'MULTIPLY', seam(seppos.outputs['X'], 8.), .8))
        c = _mul(nt, c, _n_val(nt, _math(nt, 'SUBTRACT', 1.0, _math(nt, 'MULTIPLY', line, panels))))
    # --- edge wear: Bevel normal vs true normal -> convex and concave edges; keep convex (AO says open)
    if s['wear'] > 0:
        bev = _n(nt, 'ShaderNodeBevel'); bev.samples = 8; bev.inputs['Radius'].default_value = .0045
        dot = _n(nt, 'ShaderNodeVectorMath', operation='DOT_PRODUCT')
        nt.links.new(bev.outputs[0], dot.inputs[0]); nt.links.new(geo.outputs['Normal'], dot.inputs[1])
        edge = _math(nt, 'SUBTRACT', 1.0, dot.outputs['Value'])
        chip = _noise(nt, pos, 60., 3, .7)
        wear = _smooth(nt, _math(nt, 'ADD', _math(nt, 'MULTIPLY', edge, 9.0 * s['wear']), _math(nt, 'MULTIPLY', _math(nt, 'SUBTRACT', chip, .5), 1.4)), .45, .75)
        c = _mix(nt, _math(nt, 'MULTIPLY', wear, .9), c, (.52, .51, .47))   # second pass: brighter worn-metal edges
    # --- ambient occlusion (all parts) and cavity grime
    ao = _n(nt, 'ShaderNodeAmbientOcclusion'); ao.samples = 24; ao.inputs['Distance'].default_value = .09; ao.only_local = False   # second pass: deeper creases (was .06)
    aof = _math(nt, 'ADD', _math(nt, 'MULTIPLY', ao.outputs['AO'], s['ao']), 1 - s['ao'])
    # --- dust and mud: lower hull gradient with noisy edge, dust on up-facing surfaces
    if s['grime'] > 0:
        low = _smooth(nt, _math(nt, 'ADD', seppos.outputs['Z'], _math(nt, 'MULTIPLY', _math(nt, 'SUBTRACT', _noise(nt, pos, 9., 3, .6), .5), .08)), ground + .26, ground + .05)
        cav = _math(nt, 'SUBTRACT', 1.0, ao.outputs['AO'])
        up = _smooth(nt, sepn.outputs['Z'], .55, .95)
        dustn = _smooth(nt, _noise(nt, pos, 6., 4, .6), .42, .7)
        g = _math(nt, 'MAXIMUM', _math(nt, 'MULTIPLY', low, .78),   # second pass: a stronger lower-hull gradient (was .58)
                   _math(nt, 'MULTIPLY', _math(nt, 'MULTIPLY', up, dustn), .32), clamp=True)
        g = _math(nt, 'MAXIMUM', g, _math(nt, 'MULTIPLY', cav, .5), clamp=True)
        c = _mix(nt, _math(nt, 'MULTIPLY', g, s['grime']), c, DUST)
        # streaks: vertical rain/oil streaks on side faces
        side = _math(nt, 'SUBTRACT', 1.0, _math(nt, 'ABSOLUTE', sepn.outputs['Z']))
        sc = _n(nt, 'ShaderNodeCombineXYZ'); nt.links.new(seppos.outputs['X'], sc.inputs[0]); nt.links.new(seppos.outputs['Y'], sc.inputs[1])
        sc.inputs[2].default_value = 0
        str_n = _noise(nt, sc.outputs[0], 40., 2, .5)
        streak = _math(nt, 'MULTIPLY', _smooth(nt, str_n, .55, .75), _math(nt, 'MULTIPLY', side, .30 * s['grime']))
        c = _mix(nt, streak, c, (.18, .16, .13))
    c = _mul(nt, c, None) if False else c
    aoc = _n(nt, 'ShaderNodeCombineColor')
    for ch in ('Red', 'Green', 'Blue'): nt.links.new(aof, aoc.inputs[ch])
    c = _mul(nt, c, aoc.outputs[0])
    if isinstance(c, tuple): em.inputs['Color'].default_value = tuple(c) + (1,)
    else: nt.links.new(c, em.inputs['Color'])
    return m


def bake(objs, layer, out_dir, size=1024, markings=(), ground=0.0, samples=48, margin=8, seed=0.0, camo=None, camo_scale=1.9, panels=0.0, mark_fade=0.0):
    """Bake colour and team mask of objs (already packed into one UV square) into <out_dir>/<layer>.png (RGBA)."""
    import numpy as np
    scene = bpy.context.scene
    prev = scene.render.engine
    scene.render.engine = 'CYCLES'; scene.cycles.samples = samples
    try: scene.cycles.device = 'GPU'
    except Exception: pass
    results = {}
    for mode in ('col', 'mask'):
        img = bpy.data.images.get('sa_bake_' + mode)
        if img: bpy.data.images.remove(img)
        img = bpy.data.images.new('sa_bake_' + mode, size, size, alpha=False, float_buffer=True)
        img.colorspace_settings.name = 'Non-Color'
        saved = []
        for ob in objs:
            me = ob.data
            orig = list(me.materials)
            saved.append((me, orig))
            for i, src in enumerate(orig):
                bm = _bake_material(src, mode, markings, ground, camo_scale=camo_scale, seed=seed, camo=camo, panels=panels, mark_fade=mark_fade)
                tex = bm.node_tree.nodes.new('ShaderNodeTexImage'); tex.image = img
                bm.node_tree.nodes.active = tex
                me.materials[i] = bm
        sel(objs)
        scene.render.bake.margin = margin
        scene.render.bake.target = 'IMAGE_TEXTURES'
        scene.render.bake.use_clear = True
        bpy.ops.object.bake(type='EMIT', margin=margin)
        px = np.empty(size * size * 4, dtype=np.float32); img.pixels.foreach_get(px)
        results[mode] = px.reshape(size, size, 4)
        for me, orig in saved:
            tmp = list(me.materials)
            for i, mm in enumerate(orig): me.materials[i] = mm
            for b in tmp:
                if b and b.name.startswith('bk_'): bpy.data.materials.remove(b)
    scene.render.engine = prev
    rgba = np.concatenate([results['col'][:, :, :3], results['mask'][:, :, :1]], axis=2)
    rgba = np.clip(rgba, 0, 1)
    out = bpy.data.images.get('sa_atlas_out')
    if out: bpy.data.images.remove(out)
    out = bpy.data.images.new('sa_atlas_out', size, size, alpha=True, float_buffer=False)
    out.colorspace_settings.name = 'Non-Color'
    out.pixels.foreach_set(rgba.reshape(-1))
    path = os.path.abspath(os.path.join(out_dir, layer + '.png'))
    out.filepath_raw = path; out.file_format = 'PNG'
    out.save()
    write_meta(path)
    register_layer(out_dir, layer)
    # a preview material on the parts (viewport check): the baked atlas through the UVs
    prev_mat(objs, out)
    return path


def prev_mat(objs, img):
    m = bpy.data.materials.get('sa_preview') or bpy.data.materials.new('sa_preview')
    m.use_nodes = True; nt = m.node_tree; nt.nodes.clear()
    o = _n(nt, 'ShaderNodeOutputMaterial'); b = _n(nt, 'ShaderNodeBsdfPrincipled')
    t = _n(nt, 'ShaderNodeTexImage'); t.image = img
    # the stored values are sRGB-coded (like vertex colour): view them as sRGB
    g = _n(nt, 'ShaderNodeGamma'); g.inputs[1].default_value = 2.2
    nt.links.new(t.outputs['Color'], g.inputs[0]); nt.links.new(g.outputs[0], b.inputs['Base Color'])
    b.inputs['Roughness'].default_value = .7
    nt.links.new(b.outputs[0], o.inputs['Surface'])
    m['sa_preview'] = 1
    return m


META = """fileFormatVersion: 2
guid: %s
TextureImporter:
  internalIDToNameTable: []
  externalObjects: {}
  serializedVersion: 13
  mipmaps:
    mipMapMode: 0
    enableMipMap: 1
    sRGBTexture: 0
    linearTexture: 0
    fadeOut: 0
    borderMipMap: 0
    mipMapsPreserveCoverage: 0
    alphaTestReferenceValue: 0.5
    mipMapFadeDistanceStart: 1
    mipMapFadeDistanceEnd: 3
  bumpmap:
    convertToNormalMap: 0
    externalNormalMap: 0
    heightScale: 0.25
    normalMapFilter: 0
    flipGreenChannel: 0
  isReadable: 0
  streamingMipmaps: 0
  streamingMipmapsPriority: 0
  vTOnly: 0
  ignoreMipmapLimit: 1
  grayScaleToAlpha: 0
  generateCubemap: 6
  cubemapConvolution: 0
  seamlessCubemap: 0
  textureFormat: 1
  maxTextureSize: 1024
  textureSettings:
    serializedVersion: 2
    filterMode: 2
    aniso: 4
    mipBias: 0
    wrapU: 1
    wrapV: 1
    wrapW: 1
  nPOTScale: 1
  lightmap: 0
  compressionQuality: 50
  spriteMode: 0
  spriteExtrude: 1
  spriteMeshType: 1
  alignment: 0
  spritePivot: {x: 0.5, y: 0.5}
  spritePixelsToUnits: 100
  spriteBorder: {x: 0, y: 0, z: 0, w: 0}
  spriteGenerateFallbackPhysicsShape: 1
  alphaUsage: 1
  alphaIsTransparency: 0
  spriteTessellationDetail: -1
  textureType: 0
  textureShape: 1
  singleChannelComponent: 0
  flipbookRows: 1
  flipbookColumns: 1
  maxTextureSizeSet: 0
  compressionQualitySet: 0
  textureFormatSet: 0
  ignorePngGamma: 0
  applyGammaDecoding: 0
  swizzle: 50462976
  cookieLightType: 0
  platformSettings:
  - serializedVersion: 4
    buildTarget: DefaultTexturePlatform
    maxTextureSize: 1024
    resizeAlgorithm: 0
    textureFormat: 25
    textureCompression: 1
    compressionQuality: 50
    crunchedCompression: 0
    allowsAlphaSplitting: 0
    overridden: 1
    ignorePlatformSupport: 0
    androidETC2FallbackOverride: 0
    forceMaximumCompressionQuality_BC6H_BC7: 0
  - serializedVersion: 4
    buildTarget: Standalone
    maxTextureSize: 1024
    resizeAlgorithm: 0
    textureFormat: 25
    textureCompression: 1
    compressionQuality: 50
    crunchedCompression: 0
    allowsAlphaSplitting: 0
    overridden: 1
    ignorePlatformSupport: 0
    androidETC2FallbackOverride: 0
    forceMaximumCompressionQuality_BC6H_BC7: 0
  spriteSheet:
    serializedVersion: 2
    sprites: []
    outline: []
    customData:
    physicsShape: []
    bones: []
    spriteID:
    internalID: 0
    vertices: []
    indices:
    edges: []
    weights: []
    secondaryTextures: []
    spriteCustomMetadata:
      entries: []
    nameFileIdTable: {}
  mipmapLimitGroupName:
  pSDRemoveMatte: 0
  userData:
  assetBundleName:
  assetBundleVariant:
"""


def write_meta(png):
    """Import settings shared by every atlas layer (linear, BC7, mipmapped, clamped, 1024): the runtime array needs
    every layer identical. An existing .meta keeps its guid."""
    import uuid, re
    meta = png + '.meta'
    guid = uuid.uuid5(uuid.NAMESPACE_URL, 'se-unit-atlas/' + os.path.basename(png)).hex
    if os.path.exists(meta):
        mm = re.search(r'guid: ([0-9a-f]{32})', open(meta).read())
        if mm: guid = mm.group(1)
    with open(meta, 'w', newline='\n') as fh: fh.write(META % guid)


def register_layer(out_dir, layer):
    path = os.path.join(out_dir, 'layers.txt')
    lines = open(path).read().splitlines() if os.path.exists(path) else [
        '# Unit texture atlas layers (ModelLibrary: Texture2DArray _SE_UnitAtlas, one PNG per layer, all identical import settings).',
        '# Order is the array index; models name their layer, so reordering is safe.']
    if layer not in [l.strip() for l in lines]:
        lines.append(layer)
        with open(path, 'w', newline='\n') as fh: fh.write('\n'.join(lines) + '\n')


# ------------------------------------------------------------------ export
def export(ob, path, layer, scale=(1, 1, 1), origin=(0, 0, 0), rot=None, tiles=None):
    """tiles: optional {material name: tile 0..15} for the tiling mode (InstancedLit: uv0.y = -(tile + 1), atlasUV in
    repeats of that tile of a 4 x 4 grid with 8 px gutters; unskinned models only). Other faces use unique UVs.
    SEM2 of ob (world = drawn space) in part space: p_part = R^-1 (p - origin) / scale (Blender axes; rot an optional
    3x3 rotation of the part in drawn space). Normals become R^-1 n * scale, normalised (the renderer's non-uniform
    scale turns them back). Colour white (all paint in the atlas). Returns (vertices, triangles)."""
    dg = bpy.context.evaluated_depsgraph_get()
    ev = ob.evaluated_get(dg)
    me = bpy.data.meshes.new_from_object(ev, preserve_all_data_layers=True, depsgraph=dg)
    me.transform(ob.matrix_world)
    bm = bmesh.new(); bm.from_mesh(me)
    bmesh.ops.triangulate(bm, faces=bm.faces[:])
    bm.to_mesh(me); bm.free()
    uvl = me.uv_layers.active
    normals = me.corner_normals
    tile_of = [(tiles or {}).get(m.name, -1) if m else -1 for m in me.materials] or [-1]
    surf_of = [SURF[SPEC[m.get('sa_key', 'paint')]['surf']] if m and m.get('sa_key') else 6 for m in me.materials] or [6]
    rinv = rot.inverted() if rot is not None else None
    sx, sy, sz = scale
    ox, oy, oz = origin
    verts, index, lookup = [], [], {}
    for poly in me.polygons:
        s = surf_of[poly.material_index] if poly.material_index < len(surf_of) else 6
        for li in poly.loop_indices:
            vi = me.loops[li].vertex_index
            p = me.vertices[vi].co - Vector((ox, oy, oz))
            n = normals[li].vector.copy()
            if rinv is not None: p = rinv @ p; n = rinv @ n
            p = Vector((p.x / sx, p.y / sy, p.z / sz))
            n = Vector((n.x * sx, n.y * sy, n.z * sz)).normalized()
            uv = uvl.data[li].uv if uvl else Vector((-1, -1))
            tl = tile_of[poly.material_index] if poly.material_index < len(tile_of) else -1
            key = (vi, round(n.x, 3), round(n.y, 3), round(n.z, 3), round(uv.x, 5), round(uv.y, 5), s, tl)
            i = lookup.get(key)
            if i is None:
                i = len(verts); lookup[key] = i
                verts.append((p, n, s, (uv.x, uv.y), tl))
            index.append(i)
    name = layer.encode('ascii')[:35]
    with open(path, 'wb') as fh:
        fh.write(b'SEM2'); fh.write(struct.pack('<II', len(verts), len(index)))
        fh.write(name + b'\0' * (36 - len(name)))
        for p, _, _, _, _ in verts: fh.write(struct.pack('<3f', p.x, p.z, p.y))
        for _, n, _, _, _ in verts: fh.write(struct.pack('<3f', n.x, n.z, n.y))
        for _ in verts: fh.write(struct.pack('<4B', 255, 255, 255, 255))
        for _, _, s, _, _ in verts: fh.write(struct.pack('<f', float(s)))
        for v in verts: fh.write(struct.pack('<2f', 0., -(v[4] + 1.) if v[4] >= 0 else 0.))
        for _, _, _, uv, _ in verts: fh.write(struct.pack('<2f', uv[0], uv[1]))
        fh.write(struct.pack('<%dI' % len(index), *index))
    bpy.data.meshes.remove(me)
    return len(verts), len(index) // 3


def lod(objs, ratio, name, coll=None, drop=None, min_long=0.0, target=0):
    """One joined, collapse-decimated copy of objs (world space, UVs and materials carried) for a merged LOD.
    drop(ob) -> True leaves a part out."""
    coll = coll or bpy.context.scene.collection
    dg = bpy.context.evaluated_depsgraph_get()
    copies = []
    for ob in objs:
        if drop and drop(ob): continue
        me = bpy.data.meshes.new_from_object(ob.evaluated_get(dg), preserve_all_data_layers=True, depsgraph=dg)
        me.transform(ob.matrix_world)
        d = bpy.data.objects.new(name + '_' + ob.name, me); coll.objects.link(d)
        copies.append(d)
    sel(copies)
    if len(copies) > 1: bpy.ops.object.join()
    out = bpy.context.view_layer.objects.active
    out.name = name
    if min_long > 0:   # drop parts too small to read at this distance (bolts, rails, antennas, handles)
        bm = bmesh.new(); bm.from_mesh(out.data)
        seen, kill = set(), []
        for f in bm.faces:
            if f in seen: continue
            seen.add(f); stack, isl = [f], []
            while stack:
                g = stack.pop(); isl.append(g)
                for e in g.edges:
                    for h in e.link_faces:
                        if h not in seen: seen.add(h); stack.append(h)
            vs = {v for g in isl for v in g.verts}
            ext = max(max(v.co[k] for v in vs) - min(v.co[k] for v in vs) for k in range(3))
            area = sum(g.calc_area() for g in isl)
            # thin parts (rails, antennas, cables): surface over three times the length is about a rod's diameter
            if ext < min_long or area / (3 * max(ext, 1e-6)) < min_long * .2: kill.extend(isl)
        if kill: bmesh.ops.delete(bm, geom=kill, context='FACES')
        bm.to_mesh(out.data); bm.free()
    if target:
        ratio = min(1.0, target / max(1, tris(out)))
    if ratio < 1:
        dec = out.modifiers.new('dec', 'DECIMATE'); dec.ratio = ratio; dec.use_collapse_triangulate = True
        apply_mods(out)
    # vehicles lane (2026-12-22): one collapse pass undershoots on hulls of many small closed parts (the detailed running
    # gear); a couple more passes toward the target, then the smallest islands go until it fits
    for _ in range(3):
        if not target or tris(out) <= target * 1.08: break
        dec = out.modifiers.new('dec', 'DECIMATE'); dec.ratio = max(.3, target / tris(out)); dec.use_collapse_triangulate = True
        apply_mods(out)
    if target and tris(out) > target * 1.08:
        bm = bmesh.new(); bm.from_mesh(out.data)
        seen, isles = set(), []
        for f in bm.faces:
            if f in seen: continue
            seen.add(f); stack, isl = [f], []
            while stack:
                g = stack.pop(); isl.append(g)
                for e in g.edges:
                    for h in e.link_faces:
                        if h not in seen: seen.add(h); stack.append(h)
            isles.append((sum(g.calc_area() for g in isl), isl))
        isles.sort(key=lambda t: t[0])
        total, kill = sum(len(f.verts) - 2 for f in bm.faces), []
        for area, isl in isles:
            if total <= target: break
            kill.extend(isl); total -= sum(len(f.verts) - 2 for f in isl)
        if kill: bmesh.ops.delete(bm, geom=kill, context='FACES')
        bm.to_mesh(out.data); bm.free()
    return out


def lod_mesh(ob, target, min_long=.012):
    """vehicles lane (2026-12-22): a decimated copy of ob's mesh (its own space, atlas UVs kept) for the merged LODs'
    repeated parts (road wheels): the detailed paired wheel is ~840 triangles, and fourteen of them as many closed
    islands left the collapse decimation of a whole vehicle far over its budget. Bolts and other specks are dropped."""
    dg = bpy.context.evaluated_depsgraph_get()
    me = bpy.data.meshes.new_from_object(ob.evaluated_get(dg), preserve_all_data_layers=True, depsgraph=dg)
    tmp = bpy.data.objects.new(ob.name + '_lodmesh', me); bpy.context.scene.collection.objects.link(tmp)
    bm = bmesh.new(); bm.from_mesh(me)
    seen, kill = set(), []
    for f in bm.faces:
        if f in seen: continue
        seen.add(f); stack, isl = [f], []
        while stack:
            g = stack.pop(); isl.append(g)
            for e in g.edges:
                for h in e.link_faces:
                    if h not in seen: seen.add(h); stack.append(h)
        vs = {v for g in isl for v in g.verts}
        if max(max(v.co[k] for v in vs) - min(v.co[k] for v in vs) for k in range(3)) < min_long: kill.extend(isl)
    if kill: bmesh.ops.delete(bm, geom=kill, context='FACES')
    bm.to_mesh(me); bm.free()
    if tris(tmp) > target:
        dec = tmp.modifiers.new('dec', 'DECIMATE'); dec.ratio = target / tris(tmp); dec.use_collapse_triangulate = True
        apply_mods(tmp)
    me = tmp.data
    bpy.data.objects.remove(tmp)
    return me


def tris(ob):
    return sum(len(p.vertices) - 2 for p in ob.data.polygons)
