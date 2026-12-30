# fb/treepass: a small software renderer for the foliage models (no Unity, no Blender, no GPU): SEM1 .bytes + atlas, the game's
# telephoto view, sun, ambient, exposure and ACES, with SE/Foliage's leaf lighting written out twice: `old` (F3, FoliageAtlas2) and
# `new` (F4, FoliageAtlas3 + FoliageLeafN). Used to judge a model or a leaf before a build, and to count overdraw.
#   python preview_trees.py <out.png> <job.json>   job: {"dir_new":..., "dir_old":..., "tex_old":..., "tune":{...}, "cells":[...]}
#   cell: {"model":"F4_TreeOak","px":300,"yaw":20,"pitch":30,"sun":"day|shade|night","tint":[..],"scale":.5}
import sys, os, json, math
import numpy as np
sys.path.insert(0, os.path.dirname(os.path.abspath(__file__)))
import leaf_sprays as LS

lin = lambda c: np.where(c <= .04045, c / 12.92, ((np.maximum(c, 0) + .055) / 1.055) ** 2.4)
gam = lambda c: np.where(c <= .0031308, c * 12.92, 1.055 * np.maximum(c, 1e-9) ** (1 / 2.4) - .055)
smooth = lambda a, b, x: (lambda t: t * t * (3 - 2 * t))(np.clip((x - a) / (b - a), 0, 1))
sat = lambda x: np.clip(x, 0, 1)
lerp = lambda a, b, t: a + (b - a) * t
def nz(v): return v / np.maximum(np.linalg.norm(v, axis=-1, keepdims=True), 1e-9)


def aces(c):       # Stephen Hill's fit of the ACES RRT + ODT (sRGB in, linear sRGB out)
    A = np.array([[.59719, .35458, .04823], [.07600, .90834, .01566], [.02840, .13383, .83777]])
    B = np.array([[1.60475, -.53108, -.07367], [-.10208, 1.10813, -.00605], [-.00327, -.07276, 1.07602]])
    v = c @ A.T; v = (v * (v + .0245786) - .000090537) / (v * (.983729 * v + .4329510) + .238081)
    return sat(v @ B.T)


def load(path):
    d = open(path, 'rb').read(); assert d[:4] == b'SEM1'
    nv, ni = np.frombuffer(d, '<u4', 2, 4); o = 12; out = {}
    for k, t, c in (('p', '<f4', 3), ('n', '<f4', 3), ('c', 'u1', 4), ('s', '<f4', 1), ('uv', '<f4', 2)):
        a = np.frombuffer(d, t, int(nv) * c, o).reshape(-1, c); o += a.nbytes; out[k] = a.astype(np.float64)
    out['c'] /= 255; out['i'] = np.frombuffer(d, '<u4', int(ni), o).reshape(-1, 3).astype(int); return out


def mips(atlas, coverage):
    """RGBA linear colour, coverage-preserving in 512 cells (FoliageSprays.BuildMips) or plain."""
    a = atlas.astype(np.float32).copy()
    if coverage: a[..., :3] = lin(a[..., :3])
    out = [a]; n = a.shape[0]; cells = n // 512
    want = (a[..., 3].reshape(cells, 512, cells, 512) > .35).mean((1, 3)) if coverage else None
    cur = a
    while cur.shape[0] > 8:
        h = cur.shape[0] // 2; q = cur.reshape(h, 2, h, 2, -1)
        if coverage:
            w = q[..., 3:4] + 1 / 512; rgb = (q[..., :3] * w).sum((1, 3)) / w.sum((1, 3)); nxt = np.concatenate([rgb, q[..., 3:4].mean((1, 3))], -1)
        else: nxt = q.mean((1, 3))
        cur = nxt; o = nxt.copy()
        s = h // cells if coverage else 0
        if coverage and s >= 2:
            for y in range(cells):
                for x in range(cells):
                    if not .02 < want[y, x] < .98: continue
                    b = nxt[y * s:(y + 1) * s, x * s:(x + 1) * s, 3]; lo, hi = .25, 6.
                    for _ in range(14):
                        m = (lo + hi) / 2
                        if (b * m > .35).mean() < want[y, x]: lo = m
                        else: hi = m
                    o[y * s:(y + 1) * s, x * s:(x + 1) * s, 3] = np.clip(b * (lo + hi) / 2, 0, 1)
        out.append(o)
    return out


def sample(mp, u, v, lod):
    lod = float(np.clip(lod, 0, len(mp) - 1)); l0 = int(lod); f = lod - l0
    def bil(m):
        n = m.shape[0]; x = np.clip(u * n - .5, 0, n - 1.001); y = np.clip(v * n - .5, 0, n - 1.001)
        xi, yi = x.astype(int), y.astype(int); fx, fy = (x - xi)[..., None], (y - yi)[..., None]; x1, y1 = np.minimum(xi + 1, n - 1), np.minimum(yi + 1, n - 1)
        return (m[yi, xi] * (1 - fx) + m[yi, x1] * fx) * (1 - fy) + (m[y1, xi] * (1 - fx) + m[y1, x1] * fx) * fy
    a = bil(mp[l0])
    return a if f < .02 or l0 + 1 >= len(mp) else a * (1 - f) + bil(mp[l0 + 1]) * f


# the sky and the sun (Atmosphere.cs, temperate, clear): linear
SUN = {'day': dict(col=lin(np.array([1., .968, .914])) * 1.58, el=48, amb=np.array([[.48, .55, .66], [.36, .41, .47], [.23, .25, .25]]) * .88, ev=.63),
       'night': dict(col=lin(np.array([.65, .74, .99])) * 1.58 * .34, el=40, amb=np.array([[.48, .55, .66], [.36, .41, .47], [.23, .25, .25]]) * .88 * np.array([.44, .52, .80]), ev=.89)}

TUNE = dict(crown=1.0, bump=.85, detail=.80, wrap=.45, sunao=.55, ambLow=(.60, .68, .50), ambHigh=(1.15, 1.20, 1.04), trans=(1.12, 1.20, .40), transK=.55, transBack=.60, scatter=.085, bounce=.35, rim=.25, sheen=.02, edge=.30, lift=.22)


def ambient(n, amb):
    a = lin(amb); y = n[..., 1:2]
    return np.where(y >= 0, lerp(a[1], a[0], np.maximum(y, 0)), lerp(a[1], a[2], np.maximum(-y, 0)))


def render(cell, mesh, atl, leafn, ground=np.array([.44, .49, .28]), tune=TUNE, ss=2):
    W = int(cell.get('w', cell['px'] * 1.35)); H = int(cell.get('h', cell['px'] * 1.25)); px = cell['px'] * ss
    new = cell.get('new', cell['model'].startswith('F4')); T = tune
    yaw, pitch = math.radians(cell.get('yaw', 0)), math.radians(cell.get('pitch', 32))
    mode = cell.get('sun', 'day'); S = SUN['night' if mode.startswith('night') else 'day']
    # view: the camera looks along -vd; right, up on the screen
    vd = np.array([math.sin(yaw) * math.cos(pitch), math.sin(pitch), math.cos(yaw) * math.cos(pitch)])   # toward the camera
    right = np.array([math.cos(yaw), 0, -math.sin(yaw)]); up = np.cross(vd, right)
    rel = {'day': 40, 'shade': 160, 'night': 40, 'nightshade': 160}[mode] if 'sunrel' not in cell else cell['sunrel']   # the sun's azimuth from the camera's side
    a = yaw + math.radians(rel); el = math.radians(S['el'])
    sd = np.array([math.sin(a) * math.cos(el), math.sin(el), math.cos(a) * math.cos(el)])
    P = mesh['p']; hgt = P[:, 1].max()
    sc = px / hgt        # px: the plant's own height on the screen if seen from the side
    cx, cy = W * ss / 2, H * ss * .86
    X = P @ right * sc + cx; Y = cy - (P @ up) * sc; Z = P @ vd
    scale = cell.get('scale', .5)
    # the shadow map
    sr = nz(np.cross(np.array([0, 1., 0]), sd)); su = np.cross(sd, sr); SN = 420; ext = 1.6 * hgt; off = np.array([0, hgt * .45, 0])
    sx = ((P - off) @ sr / ext + .5) * SN; sy = ((P - off) @ su / ext + .5) * SN; sz = (P - off) @ sd
    smap = np.full((SN, SN), -9.)
    uv = mesh['uv']; surf = mesh['s'][:, 0]

    def tris(X, Y, W, H, cb, lodpx):
        for tri in mesh['i']:
            x, y = X[tri], Y[tri]; x0, x1 = max(0, int(x.min())), min(W - 1, int(x.max()) + 1); y0, y1 = max(0, int(y.min())), min(H - 1, int(y.max()) + 1)
            if x1 <= x0 or y1 <= y0: continue
            d = (x[1] - x[0]) * (y[2] - y[0]) - (x[2] - x[0]) * (y[1] - y[0])
            if abs(d) < 1e-7: continue
            yy, xx = np.mgrid[y0:y1, x0:x1]; qx, qy = xx + .5, yy + .5
            b1 = ((qx - x[0]) * (y[2] - y[0]) - (x[2] - x[0]) * (qy - y[0])) / d; b2 = ((x[1] - x[0]) * (qy - y[0]) - (qx - x[0]) * (y[1] - y[0])) / d; b0 = 1 - b1 - b2
            m = (b0 >= 0) & (b1 >= 0) & (b2 >= 0)
            if not m.any(): continue
            U = uv[tri]; g = np.array([[(U[1, k] - U[0, k]) * (y[2] - y[0]) - (U[2, k] - U[0, k]) * (y[1] - y[0]), (x[1] - x[0]) * (U[2, k] - U[0, k]) - (x[2] - x[0]) * (U[1, k] - U[0, k])] for k in (0, 1)]) / d
            lod = math.log2(max(1e-6, max(np.hypot(*g[:, 0]), np.hypot(*g[:, 1])) * lodpx * 2048))
            cb(tri, slice(y0, y1), slice(x0, x1), m, b0[m], b1[m], b2[m], lod)

    def mix(v, b0, b1, b2): return b0[:, None] * v[0] + b1[:, None] * v[1] + b2[:, None] * v[2]

    def shadow(tri, sy_, sx_, m, b0, b1, b2, lod):
        z = b0 * sz[tri[0]] + b1 * sz[tri[1]] + b2 * sz[tri[2]]
        if surf[tri[0]] == 12:
            q = mix(uv[tri], b0, b1, b2); ok = sample(atl, q[:, 0], q[:, 1], lod)[:, 3] > .35
        else: ok = np.ones(len(z), bool)
        s = smap[sy_, sx_]; t = s[m]; t = np.where(ok & (z > t), z, t); s[m] = t
    tris(sx, sy, SN, SN, shadow, 1.)

    def lit_at(p):
        q = p - off; ix = ((q @ sr / ext + .5) * SN); iy = ((q @ su / ext + .5) * SN); zz = q @ sd; acc = 0
        for oy in (-2, 0, 2):
            for ox in (-2, 0, 2):
                jx = np.clip((ix + ox).astype(int), 0, SN - 1); jy = np.clip((iy + oy).astype(int), 0, SN - 1); acc = acc + (smap[jy, jx] < zz + .012)
        return .05 + .95 * acc / 9.

    img = np.zeros((H * ss, W * ss, 3)); zb = np.full((H * ss, W * ss), -9.); cov = np.zeros((H * ss, W * ss)); layers = np.zeros((H * ss, W * ss)); shaded = np.zeros((H * ss, W * ss))
    # the ground plane: grass colour under the plant with its shadow
    yy, xx = np.mgrid[0:H * ss, 0:W * ss]; A = (xx - cx) / sc; Bv = (cy - yy) / sc
    # point on y=0 seen at screen (A, B): p = right A + up B + vd t, p.y = 0
    t = -(up[1] * Bv) / vd[1]; G = right * A[..., None] + up * Bv[..., None] + vd * t[..., None]
    gl = lit_at(G); rng = np.random.default_rng(3); noise = rng.random((H, W)).repeat(ss, 0).repeat(ss, 1)
    galb = lin(ground) * (.85 + .3 * noise)[..., None]; img[:] = galb * (S['col'] * (sd[1] * gl)[..., None] + ambient(np.array([[[0, 1., 0]]]), S['amb']))
    tint = np.array(cell.get('tint', [.40, .47, .30])); vx, vy = cell.get('vary', [.5, .35])
    value = .84 + vx * .28; hue = lerp(np.array([1.09, 1.03, .82]), np.array([.91, 1., 1.09]), sat(vy * 1.1 + .07)); mean = cell.get('mean', .205)

    def shade(tri, sy_, sx_, m, b0, b1, b2, lod):
        leaf = surf[tri[0]] == 12; z = b0 * Z[tri[0]] + b1 * Z[tri[1]] + b2 * Z[tri[2]]
        q = mix(uv[tri], b0, b1, b2); vc = mix(mesh['c'][tri], b0, b1, b2); n0 = nz(mix(mesh['n'][tri], b0, b1, b2)); p = mix(P[tri], b0, b1, b2)
        L = layers[sy_, sx_]; L[m] += 1
        zz = zb[sy_, sx_]; front = z > zz[m]; sh = shaded[sy_, sx_]; sh[m] += front
        if leaf:
            tx = sample(atl, q[:, 0], q[:, 1], lod); fn = np.cross(P[tri[1]] - P[tri[0]], P[tri[2]] - P[tri[0]]); fn = fn / max(np.linalg.norm(fn), 1e-12); facing = abs(fn @ vd)
            cut = .35
            if new: cut = .35 + T['edge'] * (1 - smooth(.05, .32, facing))
            ok = tx[:, 3] > cut
            if not new:
                keep = smooth(.07, .27, facing); ii = np.nonzero(m); py, pxx = (ii[0] + sy_.start) // ss, (ii[1] + sx_.start) // ss
                ok &= keep > np.modf(52.9829189 * np.modf(py * .00583715 + pxx * .06711056)[0])[0]
        else: tx = None; ok = np.ones(len(z), bool)
        ok &= front
        if not ok.any(): return
        tb = np.array([.21, .17, .125])
        if not leaf:
            alb = lin(vc[:, :3]) * (.75 + .5 * (np.sin(q[:, :1] * 6.28 * 5) * .5 + .5)); n = n0; lit = lit_at(p)[:, None]
            col = alb * (S['col'] * lit * (sat(n @ sd) * .75 + sat((n @ sd + .35) / 1.35) * .25)[:, None] + ambient(n, S['amb']))
        else:
            alb = lin(sat(tint * vc[:, :3])); ao = vc[:, 3:4]; lit = lit_at(p + sd * (T['lift'] if new else .10))[:, None]; n = n0; th = .5
            if new:
                nt = sample(leafn, q[:, 0] * 2, (q[:, 1] - .5) * 2, lod - 1); tn = nt[:, :2] * 2 - 1; th = nt[:, 2:3]
                E = np.stack([P[tri[1]] - P[tri[0]], P[tri[2]] - P[tri[0]]]); D = np.stack([uv[tri[1]] - uv[tri[0]], uv[tri[2]] - uv[tri[0]]]); dd = np.linalg.det(D)
                if abs(dd) > 1e-12:
                    du = (E[0] * D[1, 1] - E[1] * D[0, 1]) / dd; dv = (-E[0] * D[1, 0] + E[1] * D[0, 0]) / dd
                    n = nz(n0 * T['crown'] + (nz(du) * tn[:, :1] + nz(dv) * tn[:, 1:2]) * T['bump'])
                det = lerp(1., tx[:, :3] / mean, T['detail']) * value * hue
                tops = sat(n0[:, 1:2] * 1.4 - .25) * ao * ao; det = det * lerp(1., np.array([1.12, 1.10, .82]), tops * .38)
                alb = alb * det; nl = (n @ sd)[:, None]; W_ = T['wrap']
                dif = sat((nl + W_) / (1 + W_)) * lerp(T['sunao'], 1., ao)
                amb = ambient(n, S['amb']) * lerp(np.array(T['ambLow']), np.array(T['ambHigh']), ao)
                und = sat(-n0[:, 1:2] * .6 + .4) * T['bounce']; amb = amb + lin(ground) * S['col'] * sd[1] * und * np.array([1.0, 1.0, .7])
                back = sat(-(n0 @ sd))[:, None]; vb = sat(-(vd @ sd)); thr = (back * T['transK'] + vb ** 3 * T['transBack']) * lerp(.35, 1., th) * lerp(.5, 1., ao)
                col = alb * (S['col'] * dif * lit + amb) + alb * np.array(T['trans']) * S['col'] * thr * lerp(.45, 1., lit) + alb * np.array(T['trans']) * S['col'] * T['scatter'] * lerp(.45, 1., ao)
                rim = (1 - sat(n @ vd)[:, None]) ** 3; col = col + alb * amb * rim * T['rim']
                hv = nz((sd + vd)[None])[0]; col = col + S['col'] * sat(n @ hv)[:, None] ** 20 * T['sheen'] * lit * sat(nl * 2)
            else:
                ii = np.floor(p / max(P[:, 1].max(), .05) * 7 * .5 / .5); ch = np.modf(np.abs(np.sin((ii[:, 0] * 1.7 + ii[:, 1] * 3.3) * 127.1 + (ii[:, 2] * 1.7 + ii[:, 1] * 3.3) * 311.7) * 43758.5453))[0][:, None]
                det = lerp(1., tx[:, :3] / .205, .55) * value * hue * (.86 + ch * .26)
                tops = sat(n[:, 1:2] * 1.4 - .25) * ao * ao; det = det * lerp(1., np.array([1.14, 1.13, .82]), tops * .38)
                alb = alb * det; nl = (n @ sd)[:, None]; dif = sat((nl + .52) / 1.52) * lerp(.40, 1., ao)
                amb = ambient(n, S['amb']) * lerp(np.array([.22, .26, .32]), np.array([1.04, 1.04, 1.]), ao)
                vb = sat(-(vd @ sd)); thr = (sat(-nl) * .30 + vb ** 4 * .62) * (.55 + .45 * ao)
                col = alb * (S['col'] * dif * lit + amb) + alb * np.array([1.18, 1.16, .58]) * S['col'] * thr * lit
                col = col + alb * amb * (1 - sat(n @ vd)[:, None]) ** 3 * .55
        zz[m] = np.where(ok, z, zz[m]); I = img[sy_, sx_]; t_ = I[m]; t_[ok] = np.clip(col, 0, 1)[ok]; I[m] = t_; c = cov[sy_, sx_]; c[m] = np.maximum(c[m], ok)
    tris(X, Y, W * ss, H * ss, shade, ss)
    img = img.reshape(H, ss, W, ss, 3).mean((1, 3))
    out = gam(aces(img * 2 ** S['ev'] * .8)); lum = (out @ np.array([.21, .72, .07]))[..., None]; out = lerp(lum, out, .97); out = sat((out - .41) * 1.07 + .41)
    covered = cov > 0
    return out, dict(cover=float(covered.sum()) / ss / ss, layers=float(layers.sum() / max(1, covered.sum())), shaded=float(shaded.sum() / max(1, covered.sum())))


if __name__ == '__main__':
    out, job = sys.argv[1], json.load(open(sys.argv[2])); tune = dict(TUNE); tune.update(job.get('tune', {}))
    an = mips(LS.png_read(os.path.join(job['dir_new'], 'FoliageAtlas3.png')), True); ln = mips(LS.png_read(os.path.join(job['dir_new'], 'FoliageLeafN.png')), False)
    ao = None; rows, row = [], []
    for c in job['cells']:
        if c == '|': rows.append(row); row = []; continue
        old = not c['model'].startswith('F4')
        if old and ao is None: ao = mips(LS.png_read(os.path.join(job['tex_old'], 'FoliageAtlas2.png')), True)
        im, st = render(c, load(os.path.join(job['dir_old' if old else 'dir_new'], c['model'] + '.bytes')), ao if old else an, ln, tune=tune)
        print('[pv] %-14s px %3d pitch %2d %-6s covered %6d px, card layers per covered px %.2f, shaded (z-tested, draw order) %.2f' % (c['model'], c['px'], c.get('pitch', 32), c.get('sun', 'day'), st['cover'], st['layers'], st['shaded'])); sys.stdout.flush()
        row.append(im)
    if row: rows.append(row)
    WW = max(sum(i.shape[1] for i in r) for r in rows); sheet = []
    for r in rows:
        h = max(i.shape[0] for i in r); line = np.full((h, WW, 3), .12); x = 0
        for i in r: line[:i.shape[0], x:x + i.shape[1]] = i; x += i.shape[1]
        sheet.append(line)
    LS.png_write(out, np.concatenate(sheet, 0)[::-1])
