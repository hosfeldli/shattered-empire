# Shattered Empires — the forward air base (Bld_airfield). Run by build_buildings.py in its own namespace; the shared parts are
# build_base_kit.py's, the rules docs/art/BASE_KIT.md.
# 2026-12-30 (user: every base building at the headquarters' level): one large hollow arched hangar with ribs, a framed glazed
# gable over the open door and a brick lean-to workshop; a control tower with a banded concrete shaft, a gallery and a flared
# glazed cab on a brick ground floor; a bunded fuel point between them; a brick operations hut across the runway; a jointed
# concrete apron and a marked, lit runway with a windsock.
# Kept free and level for the game's own aircraft: the way out of the hangar (x .1 +- .25 in front of y -.12), the apron and
# the runway. The door is .42 wide and .22 high at (.1, -.12): CityRenderer.FacilityDoors.cs AirfieldDoors and the server's
# FACILITY_DOORS say the same.
import random
from mathutils import Matrix, Vector, Euler
PAL.update({
    'air_slab': ((.74, .725, .665), CONCRETE), 'air_orange': ((.74, .40, .19), PLAIN), 'air_line': ((.74, .61, .26), PLAIN),
    'air_floor': ((.52, .52, .49), CONCRETE), 'air_in': ((.46, .475, .455), SHEET),
    'roof_air': ((.76, .765, .725), SHEET), 'air_run': ((.56, .56, .545), ASPHALT), 'air_joint': ((.42, .42, .405), ASPHALT),   # the old roof_air was too dark in the game
    'air_rib': ((.84, .835, .78), PLAIN), 'air_side': ((.70, .73, .70), SHEET), 'air_beam': ((.54, .575, .56), SHEET),
})
finalize_palette()
AIR_X, AIR_R, AIR_W, AIR_H = .1, .262, .070, .300        # the hangar: its axis, half span, upright wall, the arch above it
AIR_SNAP = .252                                           # where the control tower breaks from stage 2 on

def air_arch(r, w, h, n=14, x=AIR_X, z=0.):
    return [(x - r, z)] + [(x - r * math.cos(math.pi * k / n), w + h * math.sin(math.pi * k / n)) for k in range(n + 1)] + [(x + r, z)]

def air_band(a, y0, y1, out, inn, key, n=14, role=None):
    """A slice of the hangar's shell between y0 and y1, `out` outside and `inn` inside its centre line."""
    o = air_arch(AIR_R + out, AIR_W, AIR_H + out, n); i = air_arch(AIR_R - inn, AIR_W, AIR_H - inn, n)
    a.prism(o + i[::-1], 'y', y0, y1, key, bevel=0, role=role)

def air_top(u, out=0.):
    r = AIR_R + out
    return AIR_W + (AIR_H + out) * math.sqrt(max(0., 1 - (u / r) ** 2))

def air_digit(a, x, y, d, s, z):
    """A painted runway digit; `s` is half its size, negative at the -x end, where it is read the other way. x is mirrored on export."""
    seg = {'a': (0, 1, 1), 'b': (.5, .5, 0), 'c': (.5, -.5, 0), 'd': (0, -1, 1), 'e': (-.5, -.5, 0), 'f': (-.5, .5, 0), 'g': (0, 0, 1)}
    for q in {0: 'abcdef', 2: 'abged', 7: 'abc', 9: 'abcdfg'}[d]:
        u, v, flat = seg[q]; m = abs(s)
        a.box((x - v * s, y + u * s, z), ((m * .32, m * 1.32, .0016) if flat else (m * 1.0, m * .32, .0016)), 'stripe', bevel=0, role='ground')

def airfield():
    t = 'airfield'; a = Rec('Bld_' + t, t); a.keep_detail_bevels = True; a.cut_glass = True
    G = .012; X = AIR_X; Y0, Y1 = -.462, -.128
    air_ground(a, G)
    air_hangar(a, G, X, Y0, Y1)
    air_workshop(a, X)
    air_tower(a)
    air_fuel(a, G)
    air_hut(a, G)
    air_yard(a, G)
    a.wall(.1, -.295, .53, .34); a.wall(-.42, -.29, .16, .19); a.wall(-.43, .44, .25, .12)
    air_damage(a, X, Y0, Y1)
    return finish(a)

def air_damage(a, X, Y0, Y1):
    """s1: holes in the barrel, the gable and the cab. s2: the tower snapped, its cab crashed through the hangar's flank. s3: bare arches."""
    from se_buildkit import Blast
    tx, ty = -.42, -.29
    a.blast_override = {
        1: [Blast((.270, -.375, .280), .085, .085), Blast((-.070, -.140, .300), .055, .070), Blast((-.350, -.225, .610), .055, .050), Blast((.460, -.170, .130), .055, .045)],
        2: [Blast((-.095, -.310, .280), .135, .125), Blast((.265, -.385, .280), .120, .100), Blast((.250, -.140, .290), .060, .065), Blast((tx, ty, .640), .140, .130),
            Blast((.440, -.410, .120), .100, .100), Blast((-.330, .480, .150), .075, .060)]}
    Y = [Y0 + .034 + (Y1 - Y0 - .068) * (k + .5) / 6 for k in range(6)]

    def arc(b, y0, y1, t0, t1, key, out=.006, inn=.004, move=None):
        """A piece of the barrel between the angles t0 and t1 (degrees from the -x eave); move = (x, z, turn) lays it down there."""
        n = max(2, int(abs(t1 - t0) / (22 if b.lod else 13)))
        T = [math.radians(t0 + (t1 - t0) * k / n) for k in range(n + 1)]
        pts = [(X - (AIR_R + out) * math.cos(t), AIR_W + (AIR_H + out) * math.sin(t)) for t in T] + [(X - (AIR_R - inn) * math.cos(t), AIR_W + (AIR_H - inn) * math.sin(t)) for t in T[::-1]]
        if move:
            mx, mz = sum(p[0] for p in pts) / len(pts), sum(p[1] for p in pts) / len(pts); c, s = math.cos(move[2]), math.sin(move[2])
            pts = [(move[0] + (x - mx) * c - (z - mz) * s, move[1] + (x - mx) * s + (z - mz) * c) for (x, z) in pts]
        b.new_pid(); b.a.prism(pts, 'y', y0, y1, key, bevel=0)

    def shaft(b, p, q, lv, cab):
        """A length of the fallen tower from p to q, with the gallery and the cab at its far end."""
        p, q = Vector(p), Vector(q); d = q - p; L = d.length; d.normalize()
        ex = d.cross(Vector((0, 0, 1))).normalized(); ey = d.cross(ex)
        m = Matrix((ex, ey, d)).transposed().to_4x4(); m.translation = p
        def put(res, key): b.a._tag(list({f for v in res['verts'] for f in v.link_faces}), key)
        def cube(c, s, key): b.new_pid(); put(bmesh.ops.create_cube(b.a.bm, size=1, matrix=m @ Matrix.Translation(Vector(c)) @ Matrix.Diagonal((s[0], s[1], s[2], 1))), key)
        def drum(z, h, r0, r1, key):
            b.new_pid(); put(bmesh.ops.create_cone(b.a.bm, cap_ends=True, cap_tris=False, segments=8, radius1=r0, radius2=r1, depth=h, matrix=m @ Matrix.Translation(Vector((0, 0, z + h / 2))) @ Matrix.Rotation(math.pi / 8, 4, 'Z')), key)
        hw = .046
        cube((0, 0, L / 2), (hw * 2, hw * 2, L), 'hq_wall' + lv)
        for (u, v) in ((-1, -1), (1, -1), (1, 1), (-1, 1)): cube((u * hw, v * hw, L / 2 + .006 * u), (.020, .020, L + .014 * v), 'hq_trim' + lv)
        cube((0, 0, L * .62), (hw * 2 + .026, hw * 2 + .026, .012), 'hq_trim' + lv)
        if not b.lod:
            for s in (-1, 1): cube((0, s * hw, L * .30), (.024, .006, L * .34), 'interior'); cube((s * hw, 0, L * .30), (.006, .024, L * .34), 'interior')
        if cab:
            drum(L, .014, .118, .118, 'hq_trim' + lv); drum(L + .014, .026, .088, .088, 'hq_wall' + lv); drum(L + .040, .058, .086, .104, 'interior')
            drum(L + .096, .014, .118, .118, 'hq_trim' + lv)
            for k in range(0 if b.lod else 8):
                t = math.pi / 8 + k * math.pi / 4; b.new_pid()
                b.a.beam(tuple(m @ Vector((math.cos(t) * .088, math.sin(t) * .088, L + .038))), tuple(m @ Vector((math.cos(t) * .106, math.sin(t) * .106, L + .098))), .0040, 'hq_frame~1', segs=4)

    def snapped(b, z, lv):
        """The jagged top of what still stands of the shaft."""
        rnd = random.Random(5); hw = .046
        for k in range(4):
            u, v = ((0, 1), (1, 0), (0, -1), (-1, 0))[k]
            H = [z + .012 + .050 * rnd.random() for _ in range(5)]
            pts = [(-hw, z - .012), (hw, z - .012)] + [(hw - hw * 2 * j / 4, H[j]) for j in range(5)]
            c = (tx + u * (hw - .005), ty + v * (hw - .005))
            b.new_pid()
            if v: b.a.prism([(c[0] + p[0], p[1]) for p in pts], 'y', c[1] - .005, c[1] + .005, 'hq_wall' + lv, bevel=0)
            else: b.a.prism([(c[1] + p[0], p[1]) for p in pts], 'x', c[0] - .005, c[0] + .005, 'hq_wall' + lv, bevel=0)
        b.new_pid(); b.a.box((tx, ty, z), (hw * 1.8, hw * 1.8, .010), 'interior', bevel=0)
        b.new_pid(); b.heap(tx, ty, .036, .036, .030, ['hq_wall~1', 'rubble', 'hq_trim~1'], 6)

    def crater(b, x, y, r, key, seed):
        """A shell hole in the paving: a ragged lip of broken slabs round a dark hollow."""
        rnd = random.Random(seed); A = b.a; n = 9 if b.lod else 15
        R = [r * (.78 + .44 * rnd.random()) for _ in range(n)]
        def ring(k0, z, jit): return [A.bm.verts.new((x + math.sin(k * math.tau / n + .13 * (k % 2)) * R[k] * k0, y + math.cos(k * math.tau / n + .13 * (k % 2)) * R[k] * k0, z + jit * rnd.random())) for k in range(n)]
        b.new_pid(); rings = [ring(1., .0130, .001), ring(.74, .0215, .010), ring(.50, .0172, .002)]
        lip = [A.bm.faces.new((rings[j][k], rings[j][(k + 1) % n], rings[j + 1][(k + 1) % n], rings[j + 1][k])) for j in (0, 1) for k in range(n)]
        mid = A.bm.verts.new((x, y, .0163)); bowl = [A.bm.faces.new((rings[2][k], rings[2][(k + 1) % n], mid)) for k in range(n)]
        for q in lip + bowl:
            q.normal_update()
            if q.normal.z < 0: q.normal_flip()
        A._tag(lip[:n], 'rubble2'); A._tag(lip[n:], 'conc_d~2'); A._tag(bowl, 'interior')
        for k in range(5 if b.lod else 11):                                                     # slabs tipped outwards on the lip, smaller bits beyond it
            t = k * math.tau / 11 * (2.2 if b.lod else 1) + .5 * rnd.random(); far = k % 4 == 3; q = R[int(t / math.tau * n) % n] * (1.25 if far else .84); m = r * (.16 if far else .34 + .30 * rnd.random())
            b.slab(x + math.sin(t) * q, y + math.cos(t) * q, .016 if far else .024, m * 1.2, m, .008, (.1 if far else -.30 - .35 * rnd.random()), -t, (key + '~1', 'conc_d~1', key + '~2')[k % 3])

    def no_posts(b):
        """The generic pass sets straight posts into every hole; an arched hall has none."""
        dead = [q for q in b.a.bm.faces if b.a.key_of(q).split('~')[0] == 'frame' and abs(q.calc_center_median().x - X) < .29 and q.calc_center_median().y < -.10]
        if dead: bmesh.ops.delete(b.a.bm, geom=dead, context='FACES')

    def hurt(b, stage):
        no_posts(b)
        if stage == 1:
            for y in (Y[1], Y[2]): arc(b, y - .0045, y + .0045, 98, 152, 'air_rib~1')          # the ribs stay up across the hole
            return
        kit_drop(a, b, 'tower'); kit_clear(b, tx, ty, .16, AIR_SNAP + .02)
        snapped(b, AIR_SNAP, '~1')
        shaft(b, (-.292, -.300, .058), (-.152, -.300, .238), '~1', True)                        # slid off its stump, it leans on the hangar
        b.new_pid(); b.heap(-.290, -.300, .055, .095, .060, ['hq_wall~1', 'rubble', 'hq_trim~1'], 11)
        for (y, t0, t1) in ((Y[0], 20, 44), (Y[1], 0, 26), (Y[4], 30, 62), (Y[1], 96, 150), (Y[2], 104, 150)): arc(b, y - .0045, y + .0045, t0, t1, 'air_rib~1')
        b.new_pid(); b.heap(-.060, -.320, .110, .095, .075, ['roof_air~1', 'rubble', 'hq_wall~1', 'brick~1'], 16)
        arc(b, -.420, -.330, 60, 96, 'roof_air~1', 0, .006, (.020, .066, .30))
        b.new_pid(); b.heap(.425, -.405, .055, .060, .070, ['brick~1', 'rubble', 'brick', 'roof_air~1'], 12)
        b.slab(.440, -.350, .070, .110, .090, .008, .45, .3, 'roof_air~1')
    a.damage_extra = hurt

    def ruin(b):
        A = b.a; rnd = random.Random(31)
        for q in ('tower', 'rib', 'gable', 'lamp', 'sock', 'stand'): kit_drop(a, b, q)
        kit_clear(b, tx, ty, .15, .172)
        # the barrel's arches: one still whole, the others broken off at different heights
        for (y, t0, t1) in ((Y[0], 0, 74), (Y[0], 118, 180), (Y[1], 0, 180), (Y[2], 0, 40), (Y[2], 96, 180), (Y[3], 0, 28), (Y[3], 138, 180), (Y[4], 0, 62), (Y[4], 150, 180), (Y[5], 0, 34), (Y[5], 112, 180)):
            arc(b, y - .0055, y + .0055, t0, t1, 'air_rib~1' if rnd.random() < .6 else 'air_rib~2')
        for (t, y0, y1) in ((24, Y[0], Y[4]), (146, Y[1], Y[5]), (66, Y[0], Y[1])):              # purlins between them
            c = (X - AIR_R * math.cos(math.radians(t)), AIR_W + AIR_H * math.sin(math.radians(t)))
            b.new_pid(); A.beam((c[0], y0 - .02, c[1]), (c[0], y1 + .03, c[1] - .012), .0036, 'hq_rib~2', segs=4)
        arc(b, Y[0] - .010, Y[1] + .012, 4, 52, 'roof_air~1', -.001, .008); arc(b, Y[4] - .006, Y[5] + .010, 134, 176, 'roof_air~2', -.001, .008)   # sheets still on the frame
        for (y0, y1, t0, t1, mv) in ((-.420, -.300, 60, 112, (.150, .074, .22)), (-.300, -.190, 70, 118, (.030, .062, -.30)), (-.250, -.150, 40, 84, (.230, .066, .55)), (-.400, -.320, 100, 140, (.000, .090, .80))):
            arc(b, y0, y1, t0, t1, 'roof_air~1' if t0 != 70 else 'roof_air~2', 0, .006, mv)
        for (x, y, h, k) in ((.120, -.330, .075, 16), (.220, -.250, .060, 10), (-.040, -.340, .070, 12)):
            b.new_pid(); b.heap(x, y, .105, .080, h, ['rubble', 'roof_air~1', 'hq_wall~1', 'brick~1', 'air_side~1'], k)
        snapped(b, .170, '~2')
        shaft(b, (-.360, -.285, .120), (-.255, -.292, .062), '~2', False); shaft(b, (-.235, -.300, .060), (-.120, -.312, .082), '~2', True)
        b.new_pid(); b.heap(-.330, -.255, .060, .070, .050, ['hq_wall~1', 'rubble', 'hq_trim~1'], 10)
        # workshop: a corner of brick left standing, its roof down across it
        wx1 = .480
        b.new_pid(); A.prism([(-.452, 0), (-.300, 0), (-.305, .040), (-.345, .055), (-.372, .096), (-.420, .104), (-.452, .126)], 'x', wx1 - .016, wx1, 'brick~1', bevel=0)
        b.new_pid(); A.prism([(.372, 0), (wx1, 0), (wx1, .124), (.446, .098), (.425, .060), (.390, .048)], 'y', -.452, -.438, 'brick~1', bevel=0)
        b.slab(.430, -.330, .062, .120, .140, .008, .42, .2, 'roof_air~1'); b.slab(.425, -.205, .040, .110, .090, .008, -.30, .9, 'roof_air~2')
        # operations hut: its chimney and a gable stand
        b.new_pid(); A.prism([(-.519, 0), (-.491, 0), (-.491, .150), (-.503, .168), (-.519, .158)], 'y', .402, .426, 'brick~1', bevel=0)
        b.new_pid(); A.prism([(.386, 0), (.494, 0), (.494, .070), (.470, .118), (.440, .140), (.425, .096), (.400, .088), (.386, .050)], 'x', -.555, -.543, 'brick~1', bevel=0)
        b.slab(-.420, .430, .058, .130, .100, .008, .40, 1.5, 'roof_air~1'); b.slab(-.350, .465, .044, .090, .080, .008, -.35, .4, 'roof_air~2')
        # lamp posts, windsock and work stand on the ground, all on the lot
        for (p, q) in (((-.480, -.040, .020), (-.130, -.075, .024)), ((.480, .345, .020), (.130, .330, .024)), ((-.150, .344, .018), (.060, .352, .020))):
            b.new_pid(); A.beam(p, q, .0080 if p[1] != .344 else .0042, 'steel~1' if p[1] != .344 else 'white~1', segs=6)
        b.new_pid(); A.cyl((.066, .352, .022), (.94, -.2, -.05), .016, .010, .060, 'air_orange~1', segs=8, bevel=0)
        b.slab(.430, -.075, .030, .055, .046, .005, .6, .4, 'crane~1')
        crater(b, .175, -.022, .072, 'air_slab', 3); crater(b, -.130, .196, .086, 'air_run', 8); crater(b, .385, .160, .050, 'air_run', 12)
        pts = [(-.212 + math.sin(k * .449) * .105 * (.75 + .5 * rnd.random()), -.320 + math.cos(k * .449) * .135 * (.75 + .5 * rnd.random())) for k in range(14)]
        b.new_pid(); A.prism(pts[::-1], 'z', .010, .0146, 'soot', bevel=0)
    a.ruin_extra = ruin

def air_ground(a, G):
    a.prism(rounded_outline(-.425, .435, .320, .190, .045), 'z', -.13, .008, 'concrete2', bevel=.008, role='ground')
    a.prism(rounded_outline(-.425, .435, .290, .160, .035), 'z', .007, G - .0005, 'hq_yard', bevel=0, role='ground')
    a.prism(rounded_outline(0, -.08, 1.04, .9, .09), 'z', -.13, .008, 'concrete2', bevel=.008, role='ground')
    a.prism(rounded_outline(0, -.08, 1.005, .865, .075), 'z', .007, G, 'hq_yard', bevel=0, role='ground')
    ax0, ax1, ay0, ay1 = -.245, .455, -.125, .070                                      # the apron and its joints
    a.box(((ax0 + ax1) / 2, (ay0 + ay1) / 2, G + .0004), (ax1 - ax0, ay1 - ay0, .0016), 'air_slab', bevel=0, role='ground')
    for k in range(8): a.box((ax0 + (ax1 - ax0) * k / 7, (ay0 + ay1) / 2, G + .0008), (.0035, ay1 - ay0, .0018), 'conc_d', bevel=0, role='ground')
    a.box(((ax0 + ax1) / 2, ay0 + .100, G + .0008), (ax1 - ax0, .0035, .0018), 'conc_d', bevel=0, role='ground')
    ry, rw = .190, .226                                                                # the runway
    a.box((0, ry, G + .0006), (1.036, rw + .024, .0018), 'air_slab', bevel=0, role='ground')
    a.box((0, ry, G + .0012), (1.036, rw, .0024), 'air_run', bevel=0, role='ground')
    zr = G + .0030
    for k in range(-4, 5): a.box((k * .115, ry, zr - .0004), (.0025, rw, .0010), 'air_joint', bevel=0, role='ground')
    for s in (-1, 1): a.box((0, ry + s * (rw / 2 - .010), zr), (1.030, .0050, .0014), 'stripe', bevel=0, role='ground')
    for k in range(-2, 3): a.box((k * .120, ry, zr), (.066, .0060, .0014), 'stripe', bevel=0, role='ground')
    for e in (-1, 1):
        for k in range(8):
            v = (k - 3.5) * .0245 + (.006 if k > 3 else -.006)
            a.box((e * .468, ry + v, zr), (.066, .0140, .0014), 'stripe', bevel=0, role='ground')
        for k, d in enumerate((2, 7) if e < 0 else (0, 9)): air_digit(a, e * .385, ry + (.050 * k - .025) * e, d, .0215 * e, zr)
    a.box((AIR_X, -.030, G + .0018), (.0080, .200, .0016), 'air_line', bevel=0, role='ground')
    for s in (-1, 1): a.box((AIR_X + s * .036, .082, zr), (.080, .0070, .0014), 'air_line', bevel=0, role='ground')
    for j in range(8): a.box((AIR_X + (j - 3.5) * .052, .0655, G + .0020), (.030, .0060, .0016), 'air_line', bevel=0, role='ground')
    for k in range(8):
        for s in (-1, 1):
            x = -.455 + k * .130
            a.cyl((x, ry + s * (rw / 2 + .0075), G), 'z', .0068, .0050, .010, 'air_orange', segs=6, bevel=0, role='detail')
            a.box((x, ry + s * (rw / 2 + .0075), G + .0125), (.0075, .0075, .006), 'lamp', bevel=0, role='detail')

def air_hangar(a, G, X, Y0, Y1):
    for s in (-1, 1): a.box((X + s * AIR_R, (Y0 + Y1) / 2, .016), (.034, Y1 - Y0 + .010, .034), 'hq_trim', bevel=.002)
    air_band(a, Y0 + .006, Y1 - .010, 0., .012, 'roof_air', role='shell')
    for k in range(6):
        y = Y0 + .034 + (Y1 - Y0 - .068) * (k + .5) / 6
        air_band(a, y - .0045, y + .0045, .0070, .002, 'air_rib', role='rib')
    for (y0, y1) in ((Y0 - .003, Y0 + .023), (Y1 - .024, Y1 + .006)): air_band(a, y0, y1, .013, .016, 'hq_trim', role='shell')
    a.box((X, (Y0 + Y1) / 2, G + .0010), (AIR_R * 2 - .03, Y1 - Y0, .0020), 'air_floor', bevel=0, role='ground')
    a.box((X, -.22, G + .0024), (.0080, .19, .0016), 'air_line', bevel=0, role='ground')
    for y in (-.395, -.295, -.195):                                                    # buttresses on the open flank
        a.prism([(X - AIR_R - .030, 0), (X - AIR_R + .004, 0), (X - AIR_R + .004, .118), (X - AIR_R - .006, .118)], 'y', y - .010, y + .010, 'hq_trim', bevel=0)
    n = 14; i_ = air_arch(AIR_R - .014, AIR_W, AIR_H - .014, n)
    for s in (-1, 1):                                                                  # the front beside the door
        u0, u1 = .211, AIR_R - .012
        a.prism([(X + s * u0, 0), (X + s * u1, 0), (X + s * u1, .075), (X + s * (u1 - .006), .128), (X + s * .2235, .190), (X + s * u0, .212)], 'y', Y1 - .016, Y1 - .004, 'air_side', bevel=0)
    gz = .246; gu = (AIR_R - .014) * math.sqrt(1 - ((gz - AIR_W) / (AIR_H - .014)) ** 2)   # the glazed gable over it
    seg = [(X - gu, gz)] + [p for p in i_ if p[1] > gz + .004] + [(X + gu, gz)]
    a.prism(seg, 'y', Y1 - .016, Y1 - .008, 'hq_glass', bevel=0, role='gable')
    inner = lambda u: AIR_W + (AIR_H - .014) * math.sqrt(max(0., 1 - (u / (AIR_R - .014)) ** 2))
    for k in range(-4, 5):
        u = k * .0430
        if inner(u) - gz > .01: a.box((X + u, Y1 - .006, (gz + inner(u)) / 2), (.0050 if k else .0075, .008, inner(u) - gz), 'hq_frame', bevel=0, role='gable')
    zt = gz + .056; ut = (AIR_R - .014) * math.sqrt(1 - ((zt - AIR_W) / (AIR_H - .014)) ** 2)
    a.box((X, Y1 - .006, zt), (ut * 2, .008, .0050), 'hq_frame', bevel=0, role='gable')
    a.box((X, Y1 + .004, .236), (.580, .024, .028), 'air_beam', bevel=.002)            # head beam with the door's rail
    a.box((X, Y1 + .010, .2235), (.580, .010, .005), 'hq_frame', bevel=0)
    a.accent(X, Y1 + .0195, .238, .44, .018, .008, .45)
    for s in (-1, 1):                                                                  # open door leaves run back, three deep
        for j in range(3): a.box((X + s * (.2420 + j * .0065), Y1 + .004 + j * .0065, .1165), (.0560, .0050, .209), ('air_beam', 'air_side', 'air_beam')[j], bevel=0)
        xx, yy = X + s * .255, Y1 + .0200
        kit_window(a, xx, yy - .001, .178, 0., .038, .036)
        for z in (.040, .105): a.box((xx, yy, z), (.056, .004, .005), 'siding', bevel=0, role='detail')
        a.box((X + s * .2835, Y1 + .004, .118), (.010, .024, .236), 'hazard', bevel=0)
        for j in range(4): a.box((X + s * .2835, Y1 + .0045, .028 + j * .056), (.0105, .025, .022), 'dark', bevel=0, role='detail')
    a.box((X, Y1 + .016, G + .0016), (.560, .0070, .0020), 'steel', bevel=0, role='ground')
    for s in (-1, 1):                                                                  # inside: benches, lamps
        a.box((X + s * .222, -.265, .034), (.034, .150, .044), 'olive2', bevel=0); a.box((X + s * .220, -.265, .058), (.040, .156, .005), 'timber', bevel=0)
        for j in range(3): a.box((X + s * .222, -.205 - j * .052, .068), (.020, .024, .016), ('crate', 'mband', 'olive')[j], bevel=0, role='detail')
        a.box((X + s * .110, -.235, .2915), (.012, .16, .008), 'lamp', bevel=0, role='detail')
    bk = air_arch(AIR_R - .010, AIR_W, AIR_H - .010, n)                                # the back wall
    a.prism(bk, 'y', Y0 + .003, Y0 + .015, 'air_side', bevel=0, role='shell')
    a.box((X, Y0 + .001, .052), (AIR_R * 2 - .02, .010, .104), 'brick', bevel=0); a.box((X, Y0 - .001, .107), (AIR_R * 2 - .02, .014, .008), 'hq_trim', bevel=0)
    for u in (-.165, -.0825, 0., .0825, .165): a.box((X + u, Y0 - .001, air_top(u) / 2 - .008), (.016, .014, air_top(u) - .016), 'hq_trim', bevel=0)
    for u in (-.124, -.041, .041, .124):
        kit_window(a, X + u, Y0 + .003, .172, math.pi, .050, .086)
        if abs(u) < .1: kit_window(a, X + u, Y0 + .003, .282, math.pi, .050, .050)
    a.box((X - .041, Y0 - .005, .054), (.044, .006, .084), 'door', bevel=0, role='detail'); a.box((X - .041, Y0 - .012, .100), (.062, .022, .006), 'sidingd', bevel=0, role='detail')
    for u in (.041, .124): kit_window(a, X + u, Y0 - .004, .062, math.pi, .046, .040)
    t_ = 47 * math.pi / 180; ru, rz = AIR_R * math.cos(t_), AIR_W + AIR_H * math.sin(t_); tl = math.atan2(AIR_H * math.cos(t_), AIR_R * math.sin(t_))
    for s in (-1, 1):                                                                  # roof lights on both flanks
        for y in (-.385, -.292, -.200):
            a.rbox((X + s * (ru + .003), y, rz + .003), (.094, .040, .008), (0, s * tl, 0), 'hq_frame', role='detail')
            a.rbox((X + s * (ru + .0045), y, rz + .0045), (.084, .032, .008), (0, s * tl, 0), 'window')
    for y in (-.432, -.172):                                                           # ridge ventilators and the emblem's board
        a.cyl((X, y, AIR_W + AIR_H - .004), 'z', .016, .014, .020, 'sidingd', segs=10, bevel=0); a.cyl((X, y, AIR_W + AIR_H + .016), 'z', .023, .009, .013, 'hq_rib', segs=10, bevel=0)
    a.box((X, -.300, AIR_W + AIR_H - .004), (.186, .186, .034), 'air_beam', bevel=.003)
    emblem(a, X, -.300, AIR_W + AIR_H + .013, .15)

def air_workshop(a, X):
    wx0, wx1, wy0, wy1 = X + AIR_R + .002, .480, -.452, -.142; wcy = (wy0 + wy1) / 2; wd = wy1 - wy0; e0, e1 = .128, .182
    a.box(((wx0 + wx1) / 2, wcy, .016), (wx1 - wx0 + .010, wd + .012, .032), 'hq_trim', bevel=.002)
    a.prism([(wx0, .02), (wx1, .02), (wx1, e0), (wx0, e1)], 'y', wy0, wy1, 'brick', bevel=.002)
    a.prism([(wx0 - .012, e1 + .005), (wx1 + .016, e0 - .008), (wx1 + .016, e0 + .001), (wx0 - .012, e1 + .014)], 'y', wy0 - .012, wy1 + .012, 'roof_air', bevel=0)
    a.box((wx1 + .017, wcy, e0 - .006), (.008, wd + .020, .009), 'air_beam', bevel=0)
    sl = (e1 - e0 + .013) / (wx1 - wx0 + .028); rf = lambda x: e0 + .001 + (wx1 + .016 - x) * sl
    for k in range(6): a.beam((wx0 - .010, wy0 + wd * (k + .5) / 6, rf(wx0 - .010) + .001), (wx1 + .014, wy0 + wd * (k + .5) / 6, rf(wx1 + .014) + .001), .0022, 'hq_rib', segs=4)
    for y in (wcy - .078, wcy + .078):
        a.rbox((wx1 - .050, y, rf(wx1 - .050) + .002), (.058, .040, .008), (0, math.atan(sl), 0), 'hq_frame', role='detail'); a.rbox((wx1 - .050, y, rf(wx1 - .050) + .004), (.050, .032, .008), (0, math.atan(sl), 0), 'window')
    for k in range(5): a.box((wx1 + .002, wy0 + .008 + (wd - .016) * k / 4, e0 / 2), (.014, .016, e0 - .004), 'hq_trim', bevel=0)
    for k in range(4): kit_window(a, wx1, wy0 + .008 + (wd - .016) * (k + .5) / 4, .076, math.pi / 2, .042, .050)
    a.box(((wx0 + wx1) / 2, wy1 + .004, .056), (.066, .008, .084), 'air_beam', bevel=0)   # roller door to the apron
    for j in range(4): a.box(((wx0 + wx1) / 2, wy1 + .009, .028 + j * .019), (.064, .003, .004), 'siding', bevel=0, role='detail')
    a.box(((wx0 + wx1) / 2, wy1 + .009, .103), (.084, .016, .007), 'hazard', bevel=0, role='detail')
    kit_window(a, (wx0 + wx1) / 2, wy0, .080, math.pi, .050, .050)
    a.cyl((wx0 + .028, wcy, rf(wx0 + .028) - .01), 'z', .0105, .0095, .098, 'sidingd', segs=8, bevel=0); a.cyl((wx0 + .028, wcy, rf(wx0 + .028) + .084), 'z', .0155, .0080, .012, 'hq_frame', segs=8, bevel=0, role='detail')

def air_tower(a):
    """The control tower. Everything above its ground floor has the role 'tower' (the damaged stages drop it and lay it down)."""
    tx, ty = -.42, -.29; tx0, tx1, ty0, ty1 = -.497, -.343, -.382, -.198
    a.box((tx, ty, .016), (tx1 - tx0 + .014, ty1 - ty0 + .014, .032), 'hq_trim', bevel=.002)
    kit_block(a, tx0, tx1, ty0, ty1, .022, 1, (2, 3), wall='brick', skip={(0, 0, 1)}, ww=.038, wh=.050)
    dk = kit_flat_roof(a, tx0, tx1, ty0, ty1, .022 + ST, .020)
    a.box((tx + .038, ty1 + .004, .064), (.040, .010, .084), 'door', bevel=0, role='detail'); a.box((tx + .038, ty1 + .016, .112), (.062, .036, .006), 'hq_trim', bevel=0)
    S0, SB, S1, hw = dk - .004, AIR_SNAP, .520, .046
    def shaft(z0, z1):
        a.box((tx, ty, (z0 + z1) / 2), (hw * 2, hw * 2, z1 - z0), 'hq_wall', bevel=0, role='shell')
        for (u, v) in ((-1, -1), (1, -1), (1, 1), (-1, 1)): a.box((tx + u * hw, ty + v * hw, (z0 + z1) / 2), (.020, .020, z1 - z0), 'hq_trim', bevel=.002, role='shell')
    shaft(S0, SB)
    kit_window(a, tx, ty - hw, .206, math.pi, .022, .048)
    for s in (-1, 1): kit_window(a, tx + s * hw, ty, .206, s * math.pi / 2, .022, .048)
    n0 = len(a.parts)
    shaft(SB, S1)
    for z in (.262, .382, .500): a.box((tx, ty, z), (hw * 2 + .026, hw * 2 + .026, .012), 'hq_trim', bevel=.001)
    for (z, h) in ((.322, .076), (.441, .076)):
        for q, ang in enumerate((0., math.pi / 2, math.pi, -math.pi / 2)):
            if q % 2 and z < .4: continue
            kit_window(a, tx + math.sin(ang) * hw, ty + math.cos(ang) * hw, z, ang, .022, h - .022)
    O = lambda r, k: (tx + math.sin(math.pi / 8 + k * math.pi / 4) * r, ty + math.cos(math.pi / 8 + k * math.pi / 4) * r)
    octo = lambda r: polygon(tx, ty, r, 8, math.pi / 8)
    a.prism(octo(.062), 'z', S1 - .020, S1 + .016, 'hq_wall', bevel=0, inset=(1.55, 1.55))
    a.prism(octo(.118), 'z', S1 + .014, S1 + .028, 'hq_trim', bevel=.002); g = S1 + .028   # the gallery
    kit_rail(a, [O(.113, k) for k in range(8)], g, .034, .05)
    a.prism(octo(.082), 'z', g, g + .026, 'hq_wall', bevel=0)                              # the cab, leaning outwards
    a.prism(octo(.080), 'z', g + .026, g + .092, 'hq_glass', bevel=0, inset=(1.22, 1.22))
    for k in range(8):
        p, q = O(.081, k), O(.099, k); p2, q2 = O(.081, k + 1), O(.099, k + 1); m, m2 = O(.0885, k), O(.0885, k + 1)
        a.beam((p[0], p[1], g + .025), (q[0], q[1], g + .093), .0036, 'hq_frame', segs=4)
        a.beam(((p[0] + p2[0]) / 2, (p[1] + p2[1]) / 2, g + .025), ((q[0] + q2[0]) / 2, (q[1] + q2[1]) / 2, g + .093), .0024, 'hq_frame', segs=4)
        a.beam((m[0], m[1], g + .050), (m2[0], m2[1], g + .050), .0020, 'hq_frame', segs=4)
    r0 = g + .092
    a.prism(octo(.112), 'z', r0, r0 + .014, 'hq_trim', bevel=.003); a.prism(octo(.100), 'z', r0 + .013, r0 + .017, 'roofl', bevel=0)
    a.cyl((tx, ty, r0 + .015), 'z', .030, .028, .020, 'hq_wall', segs=10, bevel=0); a.cyl((tx, ty, r0 + .034), 'z', .006, .006, .020, 'steel', segs=6, bevel=0)
    a.rbox((tx, ty + .004, r0 + .064), (.092, .006, .026), (.22, 0, .5), 'hq_rib'); a.rbox((tx, ty - .002, r0 + .062), (.030, .014, .012), (0, 0, .5), 'hq_frame')
    for (u, v, h) in ((-.062, -.040, .110), (.060, -.046, .080), (.055, .050, .060)): a.cyl((tx + u, ty + v, r0 + .015), 'z', .0028, .0014, h, 'dark', segs=4, bevel=0)
    for i in range(n0, len(a.parts)): a.parts[i] = a.parts[i][:3] + ('tower',)
    a.mark(tx, ty + hw + .005, .212, .062, .046, .006)
    a.beacon(tx - .062, ty - .040, r0 + .134, .022, 1.2); kit_ac(a, tx - .052, ty + .066, dk, .040, .030)

def air_fuel(a, G):
    fx = -.212
    for (x, y, w, d) in ((fx, -.446, .086, .010), (fx, -.190, .086, .010), (fx - .038, -.318, .010, .256), (fx + .038, -.318, .010, .256)): a.box((x, y, .022), (w, d, .032), 'hq_trim', bevel=0)
    for y in (-.392, -.248): a.box((fx, y, .032), (.056, .014, .044), 'concrete2', bevel=0)
    a.cyl((fx, -.426, .080), 'y', .034, .034, .212, 'olive', segs=14, bevel=.003)
    for y in (-.424, -.216): a.cyl((fx, y, .080), 'y', .0355, .0355, .006, 'hq_frame', segs=14, bevel=0)
    a.cyl((fx, -.330, .112), 'z', .010, .010, .012, 'steel', segs=8, bevel=0, role='detail'); a.cyl((fx, -.400, .110), 'z', .0032, .0032, .052, 'steel', segs=5, bevel=0, role='detail')
    a.box((fx, -.158, .040), (.050, .030, .060), 'air_orange', bevel=.002); a.box((fx, -.158, .073), (.056, .036, .006), 'hq_frame', bevel=0); a.box((fx, -.1420, .052), (.034, .003, .020), 'white', bevel=0, role='detail')
    for (p, q) in (((fx, -.214, .080), (fx, -.180, .080)), ((fx, -.180, .082), (fx, -.180, .040)), ((fx, -.180, .040), (fx, -.165, .040))): a.beam(p, q, .0046, 'steel', segs=5)
    for (p, q) in (((-.186, -.150, .052), (-.178, -.140, .020)), ((-.178, -.140, .020), (-.200, -.128, .016)), ((-.200, -.128, .016), (-.226, -.132, .016))): a.beam(p, q, .0034, 'dark', segs=4)

def air_hut(a, G):
    ox0, ox1, oy0, oy1 = -.555, -.305, .380, .500; ocy, ocx = .440, -.430; oe, orr = .112, .160
    a.box((ocx, ocy, .018), (ox1 - ox0 + .012, oy1 - oy0 + .012, .024), 'hq_trim', bevel=.002)
    a.box((ocx, ocy, (oe + .02) / 2), (ox1 - ox0, oy1 - oy0, oe - .02), 'brick', bevel=.002)
    for x in (ox0, ox1):
        for y in (oy0, oy1): a.box((x, y, oe / 2), (.022, .022, oe), 'hq_trim', bevel=.001)
    gable_x(a, ox0 + .004, ox1 - .004, ocy, oy1 - oy0, oe - .002, orr, 'roof_air', oh=.014)
    for e in (-1, 1):
        x = ox0 - .0115 if e < 0 else ox1 + .0015
        a.prism([(oy0 + .010, oe), (oy1 - .010, oe), (ocy, orr - .011)], 'x', x, x + .010, 'brick', bevel=0)
    a.box((ocx, ocy, orr + .002), (ox1 - ox0 + .024, .012, .007), 'air_beam', bevel=0)
    for k in range(5):
        for s in (-1, 1): a.beam((ox0 + .025 + k * .050, ocy + s * .006, orr - .002), (ox0 + .025 + k * .050, ocy + s * .073, oe - .001), .0020, 'hq_rib', segs=3)
    for k in range(4):
        x = ox0 + .036 + k * .0595
        kit_window(a, x, oy0, .066, math.pi, .038, .044)
        if k != 2: kit_window(a, x, oy1, .066, 0., .038, .044)
    xd = ox0 + .036 + 2 * .0595
    a.box((xd, oy1 + .004, .056), (.036, .008, .076), 'door', bevel=0, role='detail'); a.box((xd, oy1 + .018, .100), (.060, .036, .006), 'hq_trim', bevel=0)
    for s in (-1, 1): a.beam((xd + s * .026, oy1 + .032, G), (xd + s * .026, oy1 + .032, .099), .0026, 'steel', segs=4)
    kit_window(a, ox1, ocy, .066, math.pi / 2, .052, .044); kit_window(a, ox0, ocy, .066, -math.pi / 2, .052, .044)
    a.box((ox0 + .050, ocy - .026, .160), (.028, .024, .062), 'brick', bevel=0); a.box((ox0 + .050, ocy - .026, .193), (.036, .032, .008), 'hq_trim', bevel=0)
    a.cyl((ox1 - .034, ocy, orr), 'z', .0032, .0018, .150, 'dark', segs=5, bevel=0)
    for z in (.245, .285): a.box((ox1 - .034, ocy, z), (.058 if z < .26 else .038, .0028, .0028), 'steel', bevel=0, role='detail')

def air_yard(a, G):
    """Clear of the lanes: windsock, a yellow work stand, stores under a net, fire point, lamps."""
    wx, wy = -.160, .344
    a.cyl((wx, wy, G), 'z', .016, .014, .008, 'hq_trim', segs=8, bevel=0); a.beam((wx, wy, G), (wx, wy, .235), .0042, 'white', segs=6, role='sock')
    for k in range(5): a.cyl((wx - .004 - k * .024, wy + k * .004, .226 - k * .006), (-.96, .16, -.22), .0205 - k * .0026, .0180 - k * .0026, .0268, 'air_orange' if k % 2 == 0 else 'white', segs=8, bevel=0, role='sock')
    sx, sy = .432, -.072
    for (u, v) in ((-.022, -.018), (.022, -.018), (.022, .018), (-.022, .018)): a.beam((sx + u, sy + v, G), (sx + u, sy + v, .124), .0028, 'crane', segs=4, role='stand')
    a.box((sx, sy, .092), (.052, .044, .005), 'crane', bevel=0, role='stand')
    for z in (.108, .124): a.beam((sx - .022, sy - .018, z), (sx + .022, sy - .018, z), .0022, 'crane', segs=4, role='stand'); a.beam((sx + .022, sy - .018, z), (sx + .022, sy + .018, z), .0022, 'crane', segs=4, role='stand')
    for j in range(5): a.box((sx - .032 - j * .011, sy, .078 - j * .016), (.012, .038, .004), 'steel', bevel=0, role='stand')
    for s in (-1, 1): a.beam((sx - .026, sy + s * .019, .092), (sx - .086, sy + s * .019, G), .0026, 'crane', segs=4, role='stand')
    n0 = len(a.parts)
    pallet_stack(a, -.470, -.450, 2, tarp=True); pallet_stack(a, -.400, -.458, 1); crates(a, -.348, -.462, 1); drums(a, -.300, -.480, 6)
    pallet_stack(a, .300, .340, 1, tarp=True); drums(a, .362, .332, 2)
    camo_net(a, -.435, -.105, .120, .090, .076); crates(a, -.462, -.105, 2); drums(a, -.400, -.120, 3)
    kit_lift(a, n0, G)
    a.box((.330, -.108, .036), (.026, .016, .048), 'mband', bevel=0)
    floodlight(a, -.490, -.030, .40, role='lamp'); floodlight(a, .480, .345, .40, role='lamp')
