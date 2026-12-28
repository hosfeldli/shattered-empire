# Vehicles moved onto the texture atlas (2026-12-12, art lead): the IFV, autonomous tank, SP gun and the wheeled
# vehicles keep their builders' geometry (build_support.py, build_tanks.py, build_military.py) but are baked through
# se_atlas: three-tone camouflage, AO, edge wear, dust and streaks in a texture layer, team colour as markings (atlas
# mask) instead of a team-tinted hull, and merged LODs that carry the same texture.
#   live:      node tools/blender/live.mjs code "VEH=['Ifv']; exec(open(r'<this>').read())"
#   headless:  powershell -File tools/blender/run-headless.ps1 tools/blender/build_atlas_vehicles.py <Models> <UnitAtlas> Ifv Carrier ...
#
# Parts are placed in DRAWN space through the renderer's transforms (UnitRenderer.AddVehicle) for the bake and the
# merged LODs, and exported back into their own model space (se_atlas.export: (drawn - origin) / scale).
import sys, os, math, importlib
HERE = os.path.dirname(os.path.abspath(__file__)) if '__file__' in globals() else r'D:/Projects/shattered_empires/tools/blender'
sys.path.insert(0, HERE)
import bpy
from mathutils import Matrix, Vector
import se_meshkit, se_atlas, build_tanks, build_support, build_tank_atlas
for _m in (se_meshkit, se_atlas, build_tanks, build_support, build_tank_atlas): importlib.reload(_m)

ROOT = r'D:/Projects/shattered_empires/unity/Assets/ShatteredEmpires/Runtime/Resources'
PROP = (.64, 1.12, 1.)


def military():
    """build_military.py's builders without running its module-level build (exec of the definitions only)."""
    path = os.path.join(HERE, 'build_military.py')
    src = open(path).read()
    cut = src.index('\nfrom build_tanks import build_all as build_tanks')
    ns = {'__file__': path, '__name__': 'build_military_defs'}
    old = sys.argv
    sys.argv = ['x', '--', os.path.join(os.environ.get('TEMP', '.'), 'se_military_scratch')]
    try: exec(compile(src[:cut], path, 'exec'), ns)
    finally: sys.argv = old
    return ns


def capture(call):
    got = {}
    call(lambda a, **kw: got.__setitem__(a.name, a))
    return got


def mil(ns, fn, *args, **kw):
    got = {}
    old = ns['save']; ns['save'] = lambda a, **k: got.__setitem__(a.name, a)
    try: ns[fn](*args, **kw)
    finally: ns['save'] = old
    return list(got.values())[0]


def one(f, name=None):
    got = capture(lambda s: f(s) if name is None else f(s, name))
    return list(got.values())[0]


# ------------------------------------------------------------------ vehicle table
# parts: (export name, asset thunk, scale (x, y fwd, z), origin (drawn), elevation about x for the bake/LOD pose)
# gear: running gear for the merged LODs: ('tracked',) or ('wheeled', track, axle ys, z, wheel scale)
# markings: team-mask shapes in drawn space (se_atlas._shape_mask); only camouflaged surfaces take them
# vehicles lane (2026-12-22): every vehicle's team colour cut to small tactical plates and thin stripes (the old panels and
# bands painted whole flanks: a toy look)
MK_HOWITZER = [('box', (0, -.15, .585), (.06, .05, .04), 0),        # cabin roof: air-recognition square
               ('box', (0, -.12, .45), (.30, .20, .008), 0)]        # cabin flank stripe
MK_HIMARS = [('box', (0, .40, .52), (.07, .05, .03), 0),          # R30/R39: cab roof square
             ('box', (0, .40, .34), (.40, .06, .012), 0)]         # cab door stripe
MK_CARRIER = [('box', (0, -.30, .45), (.05, .036, .08), 0),          # roof, behind the weapon station
              ('box', (.36, -.05, .30), (.03, .05, .025), 0), ('box', (-.36, -.05, .30), (.03, .05, .025), 0)]   # flank plates
MK_CAR = [('box', (.17, .33, .296), (.03, .028, .04), 0), ('box', (-.17, .33, .296), (.03, .028, .04), 0)]     # hood plates
MK_CAB = [('box', (0, .38, .47), (.07, .05, .05), 0),               # cab roof
          ('box', (.334, .36, .33), (.03, .04, .03), 0), ('box', (-.334, .36, .33), (.03, .04, .03), 0)]       # cab doors
# aamodel 2026-12-20: the AA gun's team colour as on the IFV: bands on the flank armour modules, the turret cheeks behind
# the gun bearings and a panel on the turret roof behind the hatches (drawn space; turret ring at (0, -.06, .345))
MK_AD = [('box', (.25, -.285, .30), (.012, .032, .014), 0), ('box', (-.25, -.285, .30), (.012, .032, .014), 0),
         ('box', (.25, .035, .30), (.012, .032, .014), 0), ('box', (-.25, .035, .30), (.012, .032, .014), 0),
         ('box', (.15, -.115, .43), (.025, .04, .03), 0), ('box', (-.15, -.115, .43), (.025, .04, .03), 0),
         ('box', (0, -.255, .497), (.07, .03, .012), 0)]
# bodycam2 (2026-12-23): the rebuilt recon buggy's one small faded mark, a plate on the hood's left (drawn space, x .84)
MK_SCOUT = [('box', (-.06, .36, .216), (.02, .017, .02), 0)]
# its paint: a matte, sun-faded sand and olive over dust (the shared olive read as a toy on the open tub)
CAMO_SCOUT = [(.47, .43, .33), (.39, .37, .28), (.29, .28, .22)]
MK_TECH = [('box', (.155, .03, .19), (.02, .055, .03), 0), ('box', (-.155, .03, .19), (.02, .055, .03), 0),   # 2026-12-19: door panels
           ('disc', (0, .33, .21), .04, .02)]                                                               # and a hood roundel
# the technical's paint: a faded civilian white, sand and mud repaint instead of the military camouflage
CAMO_TECH = [(.66, .63, .55), (.55, .47, .34), (.30, .27, .22)]
# air lane 2026-12-23 (helicopter and Warthog redesign): small, faded national markings only (no bands or big panels)
MK_WARTHOG = [('disc', (.44, .0, .0), .036, .10), ('disc', (-.44, .0, .0), .036, .10),   # wing-top roundels, outboard
              ('box', (.207, -.50, .10), (.03, .05, .04), 0), ('box', (-.207, -.50, .10), (.03, .05, .04), 0)]   # fin flashes
MK_HELI = [('box', (0, -.67, .32), (.05, .06, .06), 0),               # fin flash (aircombat 2026-12-28: the bulkier gunship)
           ('box', (.225, .03, .18), (.04, .04, .025), 0), ('box', (-.225, .03, .18), (.04, .04, .025), 0)]   # stub-wing tops
MK_RECON = [('box', (0, .0, .075), (.07, .13, .04), 0)]       # top deck panel (2026-12-13: drones on the atlas)
MK_STRIKE = [('disc', (.30, -.10, .02), .05, .06), ('disc', (-.30, -.10, .02), .05, .06)]   # wing-top roundels
MK_BOMBER = [('disc', (.45, -.08, .03), .075, .15), ('disc', (-.45, -.08, .03), .075, .15)]   # wing-top roundels
MK_JET = [('disc', (.28, -.17, .014), .045, .018), ('disc', (-.28, -.17, .014), .045, .018),    # 2026-12-19: roundels on the wings
          ('box', (.14, -.50, .19), (.04, .05, .03), 0), ('box', (-.14, -.50, .19), (.04, .05, .03), 0)]   # fin flashes on the canted fins
# the jet's paint (2026-12-19 remodel): a two-tone air-superiority grey (light and medium grey in soft disruptive patches)
CAMO_JET = [(.60, .63, .66), (.47, .50, .54), (.47, .50, .54)]
# air lane 2026-12-23: the Warthog in a dark, matte two-tone ground-attack grey (the shared light air greys read as a toy)
CAMO_WARTHOG = [(.42, .44, .45), (.35, .37, .38), (.29, .31, .32)]


def table(ns):
    T = {}
    T['Ifv'] = dict(
        parts=[('Ifv', lambda: one(build_support.ifv_hull), PROP, (0, 0, 0), 0),
               ('IfvTurret', lambda: one(build_support.ifv_turret), (.86, 1, 1), (0, .02, 0), 0)],
        gear=('tracked', 6), ground=.0,
        # vehicles lane (2026-12-22): small tactical plates and a thin skirt stripe instead of full-length white bands
        markings=[('box', (0, -.43, .445), (.06, .045, .03), 0),                   # troop roof: air-recognition square
                  ('box', (.335, .12, .325), (.03, .10, .008), 0), ('box', (-.335, .12, .325), (.03, .10, .008), 0),   # skirt stripes
                  ('box', (.17, .40, .385), (.03, .035, .03), 0), ('box', (-.17, .40, .385), (.03, .035, .03), 0)],    # front deck plates
        cull=lambda c, n: n.z < -.9 and c.z < .095, seed=1.7)
    T['Autonomous'] = dict(
        parts=[('Autonomous', lambda: one(build_tanks.auto_hull), PROP, (0, 0, 0), 0),
               ('RemoteTurret', lambda: one(build_tanks.auto_turret), (.8, 1, 1), (0, 0, 0), 0),
               ('AutoBarrel', lambda: one(build_tanks.auto_barrel), (1, 1, 1), (0, .17, .362), 0)],
        gear=('tracked', 6), ground=.0,
        markings=[],   # its team colour is the emissive light strips (AutoTrim / RemoteTrim, still drawn)
        cull=lambda c, n: n.z < -.9 and c.z < .095, seed=3.1)
    T['Howitzer'] = dict(
        parts=[('Howitzer', build_tank_atlas.spg_hull, PROP, (0, 0, 0), 0, True),   # 2026-12-12: remodelled in drawn space
               ('HowitzerTurret', build_tank_atlas.spg_turret, (.8, 1, 1), (0, 0, 0), 0, True),
               ('HowitzerBarrel', build_tank_atlas.spg_barrel, (1, 1, 1), (0, .17, .455), .25)],
        gear=('tracked', 7), ground=.0, markings=MK_HOWITZER, cull=lambda c, n: n.z < -.9 and c.z < .095, seed=5.3)
    T['Carrier'] = dict(
        parts=[('Carrier', lambda: mil(ns, 'carrier', 'Carrier'), (1, 1, 1), (0, 0, 0), 0)],
        gear=('wheeled', .30, [-.38 + (.36 + .38) * i / 3 for i in range(4)], .104, 1.), ground=.0, markings=MK_CARRIER,
        cull=lambda c, n: n.z < -.9 and c.z < .1, seed=7.9)
    T['ArmoredCar'] = dict(
        parts=[('ArmoredCar', lambda: mil(ns, 'armored_car', 'ArmoredCar'), (1, 1, 1), (0, 0, 0), 0),
               ('ArmoredCarMount', lambda: mil(ns, 'armored_car_mount', 'ArmoredCarMount'), (1, 1, 1), (0, -.06, .447), 0)],
        gear=('wheeled', .27, [-.31, .31], .12, 1.15), ground=.0, markings=MK_CAR,
        cull=lambda c, n: n.z < -.9 and c.z < .1, seed=9.2)
    T['CargoTruck'] = dict(
        parts=[('CargoTruck', lambda: mil(ns, 'cargo_truck', 'CargoTruck', 'cargo'), (1, 1, 1), (0, 0, 0), 0)],
        gear=('wheeled', .277, [-.38, -.01, .36], .104, 1.), ground=.0, markings=MK_CAB,
        cull=lambda c, n: n.z < -.9 and c.z < .1, seed=11.4)
    T['RocketTruck'] = dict(
        # R30/R39 (2026-12-18): the HIMARS-style launcher (build_military.himars_truck / himars_pod), true scale
        parts=[('RocketTruck', lambda: mil(ns, 'himars_truck', 'RocketTruck'), (1, 1, 1), (0, 0, 0), 0),
               ('RocketPod', lambda: mil(ns, 'himars_pod', 'RocketPod'), (1, 1, 1), ns['HIMARS_HINGE'], 0)],
        gear=('wheeled', ns['HIMARS_TRACK'], list(ns['HIMARS_AXLES']), .104, 1.), ground=.0, markings=MK_HIMARS,
        cull=lambda c, n: n.z < -.9 and c.z < .1, seed=13.6)
    # aamodel (2026-12-20): the 8x8 self-propelled AA gun (build_military.air_defense_*): hull, turret on its ring, the
    # twin guns on their trunnions (baked and LOD'd at the rest elevation AD_REST) and the search radar antenna. 'split'
    # exports the hull, turret (with the radar) and guns as separate merged LODs, so mid zoom still traverses and
    # elevates (UnitRenderer.AirDefense.cs).
    ring = ns['AD_RING']
    trun = tuple(r + t for r, t in zip(ring, ns['AD_TRUNNION']))
    radar = tuple(r + t for r, t in zip(ring, ns['AD_RADAR']))
    T['AirDefense'] = dict(
        parts=[('AirDefense', lambda: mil(ns, 'air_defense_hull', 'AirDefense'), (1, 1, 1), (0, 0, 0), 0),
               ('AirDefenseTurret', lambda: mil(ns, 'air_defense_turret', 'AirDefenseTurret'), (1, 1, 1), ring, 0),
               ('AirDefenseGuns', lambda: mil(ns, 'air_defense_guns', 'AirDefenseGuns'), (1, 1, 1), trun, ns['AD_REST']),
               ('AirDefenseRadar', lambda: mil(ns, 'air_defense_radar', 'AirDefenseRadar'), (1, 1, 1), radar, 0)],
        gear=('wheeled', ns['AD_TRACK'], list(ns['AD_AXLES']), ns['AD_WHEEL_Z'], 1.), ground=.0, markings=MK_AD,
        cull=lambda c, n: n.z < -.9 and c.z < .1, seed=15.8,
        split=dict(base=(0,), top=(1, 3), guns=(2,), budget=((1000, 420), (520, 200), (300, 100))))
    T['Scout'] = dict(
        parts=[('Scout', lambda: one(build_support.scout), (.84, .84, .84), (0, 0, 0), 0)],
        gear=('wheeled', .239 * .84, [-.38 * .84, .36 * .84], .104 * .84, .84), ground=.0, markings=MK_SCOUT,
        cull=lambda c, n: n.z < -.9 and c.z < .13, seed=17.1, camo=CAMO_SCOUT, camo_scale=3.4, panels=.16, mark_fade=.45)
    T['Technical'] = dict(
        # 2026-12-19: the technical, true scale (build_military.technical / technical_mount)
        parts=[('Technical', lambda: mil(ns, 'technical', 'Technical'), (1, 1, 1), (0, 0, 0), 0),
               ('TechnicalMount', lambda: mil(ns, 'technical_mount', 'TechnicalMount'), (1, 1, 1), ns['TECH_MOUNT'], 0)],
        gear=('wheeled', ns['TECH_TRACK'], list(ns['TECH_AXLES']), ns['TECH_WHEEL_Z'], ns['TECH_WHEEL_SCALE']), ground=.0, markings=MK_TECH,
        cull=lambda c, n: n.z < -.9 and c.z < .08, seed=31.4, camo=CAMO_TECH, camo_scale=1.3)
    T['Warthog'] = dict(
        parts=[('Warthog', lambda: mil(ns, 'warthog', 'Warthog'), (1, 1, 1), (0, 0, 0), 0)],
        gear=None, ground=-1.0, markings=MK_WARTHOG, cull=None, seed=21.0, camo=CAMO_WARTHOG, camo_scale=1.6, panels=.14)
    # 2026-12-19: the Fighter Jet (build_military.jet_fighter, remodelled the same day): two-tone grey with panel lines,
    # the aircraft LOD budget (the Warthog's 1300 / 340)
    T['Jet'] = dict(
        parts=[('Jet', lambda: mil(ns, 'jet_fighter', 'Jet'), (1, 1, 1), (0, 0, 0), 0)],
        gear=None, ground=-1.0, markings=MK_JET, cull=None, seed=33.0, camo=CAMO_JET, camo_scale=2.6, panels=.12, lod=(1300, 340))
    T['Helicopter'] = dict(
        parts=[('Helicopter', lambda: mil(ns, 'helicopter', 'Helicopter'), (1, 1, 1), (0, 0, 0), 0)],
        gear=None, ground=-1.0, markings=MK_HELI, cull=None, seed=23.0, camo=se_atlas.CAMO_HELI, camo_scale=2.2, panels=.14)
    T['Bomber'] = dict(
        parts=[('Bomber', lambda: mil(ns, 'bomber', 'Bomber', 0), (1, 1, 1), (0, 0, 0), 0)],
        gear=None, ground=-1.0, markings=MK_BOMBER, cull=None, seed=25.0, camo=se_atlas.CAMO_AIR, camo_scale=1.2, panels=.32,
        lod=(260, 110))   # 2026-12-13: the flying wing is 634 triangles; the shared aircraft budget left lod1 at 586
    T['ReconDrone'] = dict(
        parts=[('ReconDrone', lambda: one(build_support.recon_drone), (1, 1, 1), (0, 0, 0), 0)],
        gear=None, ground=-1.0, markings=MK_RECON, cull=None, seed=27.0, camo=se_atlas.CAMO_AIR, camo_scale=3.0, lod=(420, 110))
    T['StrikeDrone'] = dict(
        parts=[('StrikeDrone', lambda: one(build_support.strike_drone), (1, 1, 1), (0, 0, 0), 0)],
        gear=None, ground=-1.0, markings=MK_STRIKE, cull=None, seed=29.0, camo=se_atlas.CAMO_AIR, camo_scale=2.4, panels=.3, lod=(300, 110))
    T['FieldGun'] = dict(
        parts=[('FieldGun', lambda: one(build_support.field_gun), (.84, .84, .84), (0, 0, 0), 0)],
        gear=None, ground=.0, markings=[], cull=None, seed=19.3)
    return T


def _place(ob, scale, origin, elev):
    ob.matrix_world = Matrix.Translation(origin) @ Matrix.Rotation(elev, 4, 'X') @ Matrix.Diagonal(tuple(scale) + (1,))


def build(name, ns=None):
    ns = ns or military()
    spec = table(ns)[name]
    scene = bpy.data.scenes.get('Atlas_' + name) or bpy.data.scenes.new('Atlas_' + name)
    if bpy.context.window: bpy.context.window.scene = scene
    for ob in list(scene.collection.all_objects): bpy.data.objects.remove(ob, do_unlink=True)
    coll = scene.collection
    parts = []
    for i, part in enumerate(spec['parts']):
        pname, thunk, scale, origin, elev = part[:5]
        drawn = len(part) > 5 and part[5]   # the asset is already modelled in drawn space
        asset = thunk()
        asset.name = pname
        if i == 0 and spec.get('cull'):
            # cull rule in model space for the hull (its belly): the hull sits on z 0 in both spaces
            se_atlas.cull(asset, spec['cull'])
        ob = se_atlas.to_object(asset, pname, coll)
        if not drawn: _place(ob, scale, origin, elev)
        se_atlas.sel([ob]); bpy.ops.object.transform_apply(location=False, rotation=False, scale=True)
        # keep the drawn placement as the matrix (translation/rotation) for export; scale is applied into the mesh
        ob['sa_scale'] = list(scale); ob['sa_origin'] = list(origin); ob['sa_elev'] = elev
        parts.append(ob)
    extras, lod_only = [], []
    gear = spec.get('gear')
    if gear and gear[0] == 'tracked':
        # vehicles lane (2026-12-22): seven or six road wheels (build_tank_atlas.wheel_layout, UnitRenderer RoadWheelR7 / R6)
        wz, wy, wsc = build_tank_atlas.wheel_layout(gear[1] if len(gear) > 1 else 7)
        w = se_atlas.to_object(build_tank_atlas.road_wheel(), name + 'Wheel', coll)
        w.scale = (wsc, wsc, wsc); w.location = (-build_tank_atlas.WHEEL_X, wz[2], wy)
        t = se_atlas.to_object(build_tank_atlas.track_loop(), name + 'Track', coll)
        # second pass: the merged LODs' cheap round wheel (build_tank_atlas.road_wheel_lod), baked apart from the hull
        wl = se_atlas.to_object(build_tank_atlas.road_wheel_lod(), name + 'WheelLod', coll)
        wl.scale = (wsc, wsc, wsc); wl.location = (-.95, 0, wy)
        extras += [w, t, wl]
        for s in (-1, 1):
            for z in wz:
                d = bpy.data.objects.new(name + 'Wheel_dup', w.data); coll.objects.link(d)
                d.scale = (wsc, wsc, wsc); d.location = (s * build_tank_atlas.WHEEL_X, z, wy); lod_only.append(d)
    elif gear and gear[0] == 'wheeled':
        _, track, ys, zc, ws = gear
        wa = mil(ns, 'truck_wheel', 'LodWheel')
        w = se_atlas.to_object(wa, name + 'Wheel', coll)
        w.scale = (ws, ws, ws); w.location = (-track, ys[0], zc)
        extras.append(w)
        for s in (-1, 1):
            for y in ys:
                d = bpy.data.objects.new(name + 'Wheel_dup', w.data); coll.objects.link(d)
                d.scale = (ws, ws, ws); d.location = (s * track, y, zc); lod_only.append(d)
    return spec, parts, extras, lod_only


def run(name, models_dir, atlas_dir, bake=True, export=True, ns=None):
    spec, parts, extras, lod_only = build(name, ns)
    bpy.ops.mesh.primitive_plane_add(size=6, location=(0, 0, min(0., spec.get('ground', 0)))); ground = bpy.context.active_object; ground.name = 'Ground'
    weights = {e.name: (.25 if e.name.endswith('Track') else .35 if e.name.endswith('WheelLod') else 1.0) for e in extras}
    se_atlas.pack(parts + extras, margin=.004, weights=weights)
    if bake:
        se_atlas.bake(parts + extras, name, atlas_dir, size=1024, markings=spec['markings'], ground=spec.get('ground', 0), seed=spec.get('seed', 0), camo=spec.get('camo'), camo_scale=spec.get('camo_scale', se_atlas.CAMO_SCALE_GROUND), panels=spec.get('panels', 0.0), mark_fade=spec.get('mark_fade', 0.0))
    ground.hide_set(True); ground.hide_render = True
    out = []
    if export:
        for ob in parts:
            scale, origin, elev = ob['sa_scale'], ob['sa_origin'], ob['sa_elev']
            rot = Matrix.Rotation(elev, 3, 'X') if elev else None
            v, t = se_atlas.export(ob, os.path.join(models_dir, ob.name + '.bytes'), name, tuple(scale), tuple(origin), rot)
            out.append((ob.name, v, t)); print('[se] %-16s %6d verts %6d tris' % (ob.name, v, t))
        hull_scale = tuple(parts[0]['sa_scale'])
        # vehicles lane (2026-12-22): the LOD wheels are the cheap round WheelLod (the detailed paired road wheels as many
        # closed islands held the collapse decimation far over budget, and decimated alone they turned to diamonds)
        if spec.get('gear') and spec['gear'][0] == 'tracked' and lod_only:
            wl = next(e for e in extras if e.name.endswith('WheelLod'))
            wl.location = extras[0].location.copy()
            for d in lod_only: d.data = wl.data
            bpy.context.view_layer.update()
            extras[0].hide_render = True
            extras = [e for e in extras if e is not extras[0]]
        allp = parts + extras + lod_only
        allp = [o for o in allp if not o.name.endswith('Track')] + [o for o in allp if o.name.endswith('Track')]
        budget = spec.get('lod') or ((1800, 480) if spec.get('gear') and spec['gear'][0] == 'tracked' else (1300, 340))
        l1 = se_atlas.lod(allp, 1, name + '_lod1', min_long=.035, target=budget[0])
        v, t = se_atlas.export(l1, os.path.join(models_dir, name + '_lod1.bytes'), name, hull_scale); out.append((name + '_lod1', v, t))
        l2 = se_atlas.lod(allp, 1, name + '_lod2', min_long=.08, target=budget[1],
                          drop=(lambda o: 'Wheel' in o.name) if spec.get('gear') and spec['gear'][0] == 'tracked' else None)
        v, t = se_atlas.export(l2, os.path.join(models_dir, name + '_lod2.bytes'), name, hull_scale); out.append((name + '_lod2', v, t))
        print('[se] %s lods %s' % (name, out[-2:]))
        l1.hide_set(True); l2.hide_set(True)
        if spec.get('gear') and spec['gear'][0] == 'tracked' and len(parts) > 1:
            # split-turret merged LODs (motion's MergedVehicle): hull + running gear in hull space, turret + gun in drawn
            # space on the swivel (uniform scale)
            base = [parts[0]] + extras + lod_only
            top = parts[1:]
            for L, (tb, tt, ml) in ((1, (1100, 700, .035)), (2, (340, 180, .08))):
                b = se_atlas.lod(base, 1, '%sBase_lod%d' % (name, L), min_long=ml, target=tb,
                                 drop=(lambda o: 'Wheel' in o.name) if L == 2 else None)
                v, t = se_atlas.export(b, os.path.join(models_dir, b.name + '.bytes'), name, hull_scale); out.append((b.name, v, t)); b.hide_set(True)
                tp = se_atlas.lod(top, 1, '%sTop_lod%d' % (name, L), min_long=ml, target=tt)
                v, t = se_atlas.export(tp, os.path.join(models_dir, tp.name + '.bytes'), name, (1, 1, 1)); out.append((tp.name, v, t)); tp.hide_set(True)
        sp = spec.get('split')
        if sp:
            # aamodel (2026-12-20): a wheeled turret vehicle split three ways for the merged LODs: hull + wheels in hull
            # space ('<name>Base'), the turret group in its ring's space ('<name>Top', origin = the first top part's) and
            # the elevating guns in their trunnion space, unelevated ('<name>Guns')
            base = [parts[i] for i in sp['base']] + extras + lod_only
            top = [parts[i] for i in sp['top']]
            guns = [parts[i] for i in sp['guns']]
            g0 = guns[0]
            grot = Matrix.Rotation(g0['sa_elev'], 3, 'X') if g0['sa_elev'] else None
            for L, ml in ((1, .035), (2, .08)):
                bb, tb, gb = (b[L - 1] for b in sp['budget'])
                b = se_atlas.lod(base, 1, '%sBase_lod%d' % (name, L), min_long=ml, target=bb)
                v, t = se_atlas.export(b, os.path.join(models_dir, b.name + '.bytes'), name, hull_scale); out.append((b.name, v, t)); b.hide_set(True)
                tp = se_atlas.lod(top, 1, '%sTop_lod%d' % (name, L), min_long=ml * .7, target=tb)
                v, t = se_atlas.export(tp, os.path.join(models_dir, tp.name + '.bytes'), name, (1, 1, 1), tuple(top[0]['sa_origin'])); out.append((tp.name, v, t)); tp.hide_set(True)
                gp = se_atlas.lod(guns, 1, '%sGuns_lod%d' % (name, L), min_long=ml * .5, target=gb)
                v, t = se_atlas.export(gp, os.path.join(models_dir, gp.name + '.bytes'), name, (1, 1, 1), tuple(g0['sa_origin']), grot); out.append((gp.name, v, t)); gp.hide_set(True)
            print('[se] %s split lods %s' % (name, out[-6:]))
    return out


def main(names, models_dir, atlas_dir, bake=True, export=True):
    ns = military()
    res = []
    for n in names: res += run(n, models_dir, atlas_dir, bake, export, ns)
    return res


if __name__ == '__main__' and '--' in sys.argv:
    args = sys.argv[sys.argv.index('--') + 1:]
    main(args[2:], args[0], args[1])
elif 'VEH' in globals():
    RESULT = main(VEH, globals().get('MODELS', os.path.join(ROOT, 'Models')), globals().get('ATLAS', os.path.join(ROOT, 'Textures', 'UnitAtlas')),
                  bake='nobake' not in globals().get('FLAGS', ''), export='noexport' not in globals().get('FLAGS', ''))
    print(RESULT)
