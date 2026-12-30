# fb/treepass (2026-12-30, user: "do another full pass on trees and bushes"): the leaf sprays of the fourth-generation trees.
# A crown read as paper cut-outs because one card showed 3-6 leaves, each as large as a man's torso. Here a card shows a whole
# leafy branchlet: a forked twig with about a hundred small leaves, each a curved surface in 3D (folded along its midrib, arched,
# tilted its own way), rasterized from the front with a depth buffer. From that one render come
#   - colour: a light, near neutral detail (the instance tint carries species and season) with leaf-to-leaf value and hue,
#     veins, and the shade the leaves throw on each other (occlusion marched through the depth);
#   - normal: every leaf's own tilt, so the sun picks out single leaves instead of a flat card;
#   - light: how thin the spray is there (one leaf deep lets the sun through, a pile of leaves does not).
# Pure numpy: runs in Blender's bundled Python or any other (no bpy).
import math, random
import numpy as np


def _hash(a, b): return np.modf(np.abs(np.sin(a * 127.1 + b * 311.7) * 43758.5453))[0]


def outline(kind, t, side=None):
    """Half width of a leaf (0..1 of its widest) at t along the midrib."""
    s = np.clip(t, 0, 1)
    if kind == 'oak':       # English oak: narrow at the stalk, widest past the middle, 4-5 round lobes a side
        env = np.power(np.maximum(np.sin(np.pi * np.power(s, 1.25)), 0), .75)
        lobe = .5 + .5 * np.cos((s * 4.6 - .15) * 2 * np.pi)
        return env * (.60 + .40 * np.power(lobe, .7))
    if kind == 'birch':     # triangular-ovate with a drawn-out tip, double toothed
        env = np.power(np.maximum(np.sin(np.pi * np.power(s, .62)), 0), .8) * (1 - .30 * s)
        return env * (.93 + .07 * np.sin(s * 70))
    if kind == 'poplar':    # broad triangle, almost flat at the base
        return np.power(np.maximum(np.sin(np.pi * np.power(s, .55)), 0), .65) * (1 - .35 * s)
    if kind == 'hazel':     # nearly round with a short point
        return np.power(np.maximum(np.sin(np.pi * np.power(s, .95)), 0), .48) * (.95 + .05 * np.sin(s * 52))
    if kind == 'thorn':     # hawthorn: small, deeply three-lobed
        env = np.power(np.maximum(np.sin(np.pi * np.power(s, 1.1)), 0), .6)
        return env * (.62 + .38 * np.abs(np.cos(s * np.pi * 2.3 + .5)))
    # beech / lime: ovate, a drawn-out tip, finely toothed
    return np.power(np.maximum(np.sin(np.pi * np.power(s, .82)), 0), .62) * (1 - .14 * s) * (.96 + .04 * np.sin(s * 55))


class Spray:
    """One square cell, rendered at `ss` times its size. Units: 0..1 across the cell, z toward the viewer."""

    def __init__(self, size, seed, ss=3):
        self.n = size * ss; self.size = size; self.ss = ss
        n = self.n
        self.z = np.full((n, n), -9., np.float32)
        self.nrm = np.zeros((n, n, 3), np.float32); self.nrm[..., 2] = 1
        self.col = np.zeros((n, n, 3), np.float32)
        self.hit = np.zeros((n, n), bool)
        self.key = np.zeros((n, n), np.float32)       # the leaf's own alpha, .6-1: a rising cutoff takes whole leaves away one by one
        self.count = np.zeros((n, n), np.float32)     # leaves under each pixel (thickness)
        self.r = random.Random(seed)
        self.leaves = 0

    # -- rasterizing -------------------------------------------------------------------------------------------------
    def tri(self, P, UV, N, shader):
        n = self.n
        X = P[:, 0] * n; Y = P[:, 1] * n
        x0, x1 = int(max(0, math.floor(X.min()))), int(min(n - 1, math.ceil(X.max())))
        y0, y1 = int(max(0, math.floor(Y.min()))), int(min(n - 1, math.ceil(Y.max())))
        if x1 < x0 or y1 < y0: return
        d = (X[1] - X[0]) * (Y[2] - Y[0]) - (X[2] - X[0]) * (Y[1] - Y[0])
        if abs(d) < 1e-6: return
        yy, xx = np.mgrid[y0:y1 + 1, x0:x1 + 1]
        px, py = xx + .5, yy + .5
        b1 = ((px - X[0]) * (Y[2] - Y[0]) - (X[2] - X[0]) * (py - Y[0])) / d
        b2 = ((X[1] - X[0]) * (py - Y[0]) - (px - X[0]) * (Y[1] - Y[0])) / d
        b0 = 1 - b1 - b2
        m = (b0 >= -1e-5) & (b1 >= -1e-5) & (b2 >= -1e-5)
        if not m.any(): return
        u = b0 * UV[0, 0] + b1 * UV[1, 0] + b2 * UV[2, 0]
        v = b0 * UV[0, 1] + b1 * UV[1, 1] + b2 * UV[2, 1]
        z = b0 * P[0, 2] + b1 * P[1, 2] + b2 * P[2, 2]
        nn = b0[..., None] * N[0] + b1[..., None] * N[1] + b2[..., None] * N[2]
        shader(slice(y0, y1 + 1), slice(x0, x1 + 1), m, u, v, z, nn)

    def leaf(self, base, d, up, length, width, kind, tint, value, fold=.22, arch=.35, thick=1.):
        """A leaf from base along d (3D, unit) facing `up`: folded along the midrib, its tip arching down."""
        d = np.array(d, np.float64); d /= np.linalg.norm(d)
        up = np.array(up, np.float64); up -= d * up.dot(d)
        l = np.linalg.norm(up)
        if l < 1e-3: return
        up /= l; side = np.cross(up, d)
        if up[2] < 0: up = -up; side = -side       # seen from below: its pale underside, still facing the viewer
        nu, nv = 6, 2
        base = np.array(base, np.float64)
        us = np.linspace(0, 1, nu + 1); vs = np.linspace(-1, 1, 2 * nv + 1)
        P = np.zeros((nu + 1, 2 * nv + 1, 3)); N = np.zeros_like(P)
        for i, u in enumerate(us):
            for j, v in enumerate(vs):
                P[i, j] = base + d * u * length + side * v * width + up * (fold * abs(v) * width - arch * u * u * length)
                nn = up - side * (fold * np.sign(v)) * min(1, abs(v) * 3) + d * (2 * arch * u)
                N[i, j] = nn / np.linalg.norm(nn)
        lt = np.array(tint, np.float32); key = .60 + .40 * self.r.random()

        def sh(sy, sx, m, u, v, z, nn):
            h = outline(kind, u)
            ins = m & (np.abs(v) <= h)
            if not ins.any(): return
            self.count[sy, sx] += ins * thick
            nearer = ins & (z > self.z[sy, sx])
            if not nearer.any(): return
            self.z[sy, sx] = np.where(nearer, z, self.z[sy, sx]); self.hit[sy, sx] |= nearer; self.key[sy, sx] = np.where(nearer, key, self.key[sy, sx])
            # veins: a pale midrib and paired side veins running up and out; the blade a little darker toward the stalk
            rel = np.abs(v) / np.maximum(h, .05)
            mid = np.clip(1 - np.abs(v) / .055, 0, 1) * (u < .96)
            ph = (u - np.abs(v) * .34) * 8.5
            vein = np.clip(1 - np.abs(np.modf(np.abs(ph))[0] - .5) / .085, 0, 1) * (rel < .92) * (rel > .05)
            shade = value * (1 + .10 * mid + .045 * vein - .06 * (1 - u) + .05 * rel)
            c = shade[..., None] * lt
            self.col[sy, sx] = np.where(nearer[..., None], c, self.col[sy, sx])
            nl = nn / np.maximum(np.linalg.norm(nn, axis=-1, keepdims=True), 1e-6)
            self.nrm[sy, sx] = np.where(nearer[..., None], nl, self.nrm[sy, sx])
        for i in range(nu):
            for j in range(2 * nv):
                a, b, c, e = (i, j), (i, j + 1), (i + 1, j), (i + 1, j + 1)
                for tr in ((a, c, b), (b, c, e)):
                    self.tri(np.array([P[k] for k in tr]), np.array([(us[k[0]], vs[k[1]]) for k in tr]), np.array([N[k] for k in tr]), sh)
        self.leaves += 1

    def twig(self, p0, p1, r0, r1, col):
        """A round twig from p0 to p1 (3D)."""
        n = self.n
        (ax, ay, az), (bx, by, bz) = p0, p1
        pad = max(r0, r1) + 2 / n
        x0, x1 = int(max(0, (min(ax, bx) - pad) * n)), int(min(n - 1, (max(ax, bx) + pad) * n))
        y0, y1 = int(max(0, (min(ay, by) - pad) * n)), int(min(n - 1, (max(ay, by) + pad) * n))
        if x1 <= x0 or y1 <= y0: return
        yy, xx = np.mgrid[y0:y1 + 1, x0:x1 + 1]
        px, py = (xx + .5) / n, (yy + .5) / n
        vx, vy = bx - ax, by - ay; L2 = max(vx * vx + vy * vy, 1e-9)
        t = np.clip(((px - ax) * vx + (py - ay) * vy) / L2, 0, 1)
        dx, dy = px - ax - t * vx, py - ay - t * vy
        dist = np.hypot(dx, dy); r = r0 + (r1 - r0) * t
        ins = dist <= r
        h = np.sqrt(np.maximum(1 - (dist / np.maximum(r, 1e-6)) ** 2, 0))
        z = az + (bz - az) * t + h * r
        near = ins & (z > self.z[y0:y1 + 1, x0:x1 + 1])
        sy, sx = slice(y0, y1 + 1), slice(x0, x1 + 1)
        self.z[sy, sx] = np.where(near, z, self.z[sy, sx]); self.hit[sy, sx] |= near; self.key[sy, sx] = np.where(near, .75, self.key[sy, sx])
        self.count[sy, sx] += ins * 3.
        self.col[sy, sx] = np.where(near[..., None], np.array(col, np.float32) * (.75 + .25 * h)[..., None], self.col[sy, sx])
        nn = np.stack([dx / np.maximum(r, 1e-6), dy / np.maximum(r, 1e-6), np.maximum(h, .1)], -1)
        self.nrm[sy, sx] = np.where(near[..., None], nn / np.linalg.norm(nn, axis=-1, keepdims=True), self.nrm[sy, sx])

    # -- finishing ---------------------------------------------------------------------------------------------------
    def occlusion(self, reach=.055, dirs=12, steps=7, strength=2.2):
        """How much open sky each pixel sees over the leaves around it (marched through the depth buffer)."""
        z = np.where(self.hit, self.z, -9.)
        occ = np.zeros_like(z)
        for k in range(dirs):
            a = (k + .5) / dirs * math.tau
            horizon = np.zeros_like(z)
            for s in range(1, steps + 1):
                d = reach * (s / steps) ** 1.4
                ox, oy = int(round(math.cos(a) * d * self.n)), int(round(math.sin(a) * d * self.n))
                if ox == 0 and oy == 0: continue
                zz = np.roll(z, (-oy, -ox), (0, 1))
                rise = (zz - z) / d
                horizon = np.maximum(horizon, np.where(zz > -5, np.clip(rise * strength, 0, 3), 0))
            occ += horizon / np.sqrt(1 + horizon * horizon)          # sin of the horizon angle
        return 1 - occ / dirs

    def finish(self):
        """Downsampled to the cell: colour (sRGB), alpha, normal (tangent space, -1..1), light (0 thick .. 1 one leaf)."""
        ao = self.occlusion()
        ss, n = self.ss, self.size
        w = self.hit.astype(np.float32)

        def down(a):
            a = a.reshape(n, ss, n, ss, *a.shape[2:]); return a.mean((1, 3))
        alpha = down(w)
        safe = np.maximum(alpha, 1e-4)
        lit = self.col * (.42 + .58 * ao)[..., None]
        col = down(lit * w[..., None]) / safe[..., None]
        nrm = down(self.nrm * w[..., None]) / safe[..., None]
        light = np.where(self.hit, np.exp(-np.maximum(self.count - 1, 0) * .55), 0).astype(np.float32)
        light = down(light * w) / safe
        # a soft bleed of the colours past the leaf edges, so the mips never pull in black
        m = alpha > .02
        c2, n2, l2 = np.where(m[..., None], col, 0), np.where(m[..., None], nrm, 0), np.where(m, light, 0)
        ww = m.astype(np.float32)
        for _ in range(9):
            acc_c, acc_n, acc_l, acc_w = c2 * ww[..., None], n2 * ww[..., None], l2 * ww, ww.copy()
            for oy, ox in ((1, 0), (-1, 0), (0, 1), (0, -1), (2, 2), (-2, 2), (2, -2), (-2, -2), (5, 0), (-5, 0), (0, 5), (0, -5)):
                rw = np.roll(ww, (oy, ox), (0, 1))
                acc_c += np.roll(c2 * ww[..., None], (oy, ox), (0, 1)); acc_n += np.roll(n2 * ww[..., None], (oy, ox), (0, 1))
                acc_l += np.roll(l2 * ww, (oy, ox), (0, 1)); acc_w += rw
            f = (ww < .5) & (acc_w > 0)
            c2 = np.where(f[..., None], acc_c / np.maximum(acc_w, 1e-6)[..., None], c2)
            n2 = np.where(f[..., None], acc_n / np.maximum(acc_w, 1e-6)[..., None], n2)
            l2 = np.where(f, acc_l / np.maximum(acc_w, 1e-6), l2)
            ww = np.where(f, 1., ww)
        mean = c2[m].mean(0) if m.any() else np.ones(3)
        c2 = np.where((ww > .5)[..., None], c2, mean); l2 = np.where(ww > .5, l2, .5)
        return np.clip(c2, 0, 1), down(w * self.key), n2, l2


def branchlet(size, seed, kind, leaf, width_ratio, n_side, tilt=.55, droop=0., spread=1., fill=1., twig_col=(.42, .34, .27), ss=3, shape='fan', depth=.10, bare=0.):
    """A leafy branchlet growing up the cell from the middle of its lower edge (bare > 0: a winter twig without its leaves, that much thicker). leaf: length of a leaf as a share of the cell;
    n_side: side twigs; tilt: how far leaves turn away from the viewer (radians, one sigma); droop: hanging twigs (birch)."""
    s = Spray(size, seed, ss); r = s.r
    twigs = []     # (points, depth)

    def path(p, a, length, dep, rise, segs):
        pts = [p]; x, y, z = p; bend = r.uniform(-.25, .25) * (1 if dep else .5)
        for k in range(segs):
            a += bend / segs + r.uniform(-.10, .10) - droop * math.cos(a) * .0
            x += math.cos(a) * length / segs; y += math.sin(a) * length / segs - droop * length / segs * (k / segs) * .6
            z += rise / segs
            pts.append((x, y, z))
        twigs.append((pts, dep)); return pts, a
    main, _ = path((.5 + r.uniform(-.03, .03), .02, 0.), math.pi / 2 + r.uniform(-.12, .12), .80, 0, .02, 8)
    for k in range(n_side):
        t = .10 + .78 * (k + r.uniform(.2, .8)) / n_side
        seg = min(7, int(t * 8)); f = t * 8 - seg
        p = tuple(main[seg][j] + (main[seg + 1][j] - main[seg][j]) * f for j in range(3))
        side = 1 if k % 2 else -1
        reach = (.46 if shape == 'fan' else .36) * (1 - .55 * abs(t - .38) ** 1.1 * 1.6) * r.uniform(.78, 1.08) * spread
        ang = math.pi / 2 - side * r.uniform(.72, 1.12) * (1 - .35 * t)
        pts, a = path(p, ang, max(.08, reach), 1, r.uniform(-depth, depth), 5)
        for j in range(5 if bare else 3):                 # the finest twigs
            tt = (.20 + .17 * j if bare else .30 + .28 * j) + r.uniform(-.06, .06); sg = min(4, int(tt * 5)); ff = tt * 5 - sg
            q = tuple(pts[sg][i] + (pts[sg + 1][i] - pts[sg][i]) * ff for i in range(3))
            s2 = 1 if (j + k) % 2 else -1
            path(q, a + s2 * r.uniform(.5, 1.0), reach * r.uniform(.30, .48), 2, r.uniform(-depth, depth) * .6, 3)
    for pts, dep in twigs:
        r0 = (.0085, .0050, .0030)[dep] * (bare or 1.)
        for k in range(len(pts) - 1):
            a, b = pts[k], pts[k + 1]; m = len(pts) - 1
            s.twig(a, b, r0 * (1 - .6 * k / m), r0 * (1 - .6 * (k + 1) / m), twig_col)

    def put(p, a, back, z_off):
        if bare or not (.03 < p[0] < .97 and .02 < p[1] < .98): return
        ln = leaf * r.uniform(.72, 1.12) * (.92 if back else 1.)
        pitch = r.gauss(0, .38) - .12
        d = (math.cos(a) * math.cos(pitch), math.sin(a) * math.cos(pitch) - droop * .5, math.sin(pitch))
        tipx, tipy = p[0] + d[0] * ln, p[1] + d[1] * ln
        if not (.012 < tipx < .988 and .012 < tipy < .988): return
        up = (r.gauss(0, tilt), r.gauss(0, tilt) + .10, 1.)
        h = r.random(); v = r.gauss(0, 1)
        # leaf to leaf: a little yellower or bluer, lighter or darker; now and then a pale young one
        tint = (.84 + (h - .5) * .11, 1.0, .72 + (.5 - h) * .11)
        value = (.60 if back else .74) * (1 + .11 * max(-1.8, min(1.8, v)))
        if r.random() < .05 and not back: value *= 1.12; tint = (tint[0] * 1.04, 1., tint[2] * .88)
        s.leaf((p[0], p[1], p[2] + z_off), d, up, ln, ln * width_ratio * r.uniform(.88, 1.12), kind, tint, value,
               fold=r.uniform(.10, .38), arch=r.uniform(.05, .42))
    # leaves along every twig, alternate, and a whorl at its end; a sparser layer behind
    for layer, back in ((0, True), (1, False)):
        for pts, dep in twigs:
            if dep == 0: rng, step = (.22, 1.), leaf * (1.15 if back else .75)
            elif dep == 1: rng, step = (.16, 1.), leaf * (.85 if back else .46)
            else: rng, step = (.05, 1.), leaf * (.70 if back else .40)
            step /= fill
            L = sum(math.dist(pts[k], pts[k + 1]) for k in range(len(pts) - 1))
            n = max(1, int(L * (rng[1] - rng[0]) / step))
            for k in range(n):
                t = rng[0] + (rng[1] - rng[0]) * (k + r.uniform(.2, .8)) / n
                m = len(pts) - 1; sg = min(m - 1, int(t * m)); f = t * m - sg
                a0, b0 = pts[sg], pts[sg + 1]
                p = tuple(a0[i] + (b0[i] - a0[i]) * f for i in range(3))
                ta = math.atan2(b0[1] - a0[1], b0[0] - a0[0])
                side = 1 if (k + layer) % 2 else -1
                put(p, ta + side * r.uniform(.45, 1.25), back, (-.05 if back else .012) + r.uniform(-.02, .02))
            if not back and dep:
                e, q = pts[-1], pts[-2]; ta = math.atan2(e[1] - q[1], e[0] - q[0])
                for j in range(3 if dep == 1 else 2): put(e, ta + (j - 1) * .75 + r.uniform(-.25, .25), False, .02)
    c, a, nr, li = s.finish()
    print('[se] spray %-7s seed %d: %d leaves, cover %.2f' % (kind, seed, s.leaves, float((a > .35).mean())))
    return c, a, nr, li


def tuft(size, seed, kind, leaf, width_ratio, count, tilt=.6, ss=3, radius=.44, holes=.0):
    """A dense, rounded leafy tuft (the inside of a crown, a clipped bush): leaves all over a disc, the front ones lit."""
    s = Spray(size, seed, ss); r = s.r
    for k in range(count):
        f = k / count; back = f < .45
        rr = radius * math.sqrt(r.random()) * (1 if back else r.uniform(.8, 1.)); a0 = r.uniform(0, math.tau)
        p = (.5 + math.cos(a0) * rr, .5 + math.sin(a0) * rr, -.10 + .16 * f + r.uniform(-.03, .03) + (.10 * (1 - (rr / radius) ** 2) if not back else 0))
        a = a0 + r.gauss(0, .9)
        ln = leaf * r.uniform(.72, 1.12); pitch = r.gauss(0, .40)
        d = (math.cos(a) * math.cos(pitch), math.sin(a) * math.cos(pitch), math.sin(pitch))
        if not all(.012 < p[i] + d[i] * ln < .988 for i in (0, 1)): continue
        h = r.random(); v = r.gauss(0, 1)
        s.leaf(p, d, (r.gauss(0, tilt), r.gauss(0, tilt), 1.), ln, ln * width_ratio * r.uniform(.88, 1.12), kind,
               (.86 + (h - .5) * .16, 1., .72 + (.5 - h) * .16), (.56 if back else .74) * (1 + .11 * max(-1.8, min(1.8, v))), fold=r.uniform(.1, .38), arch=r.uniform(.05, .42))
    c, a, nr, li = s.finish()
    print('[se] tuft  %-7s seed %d: %d leaves, cover %.2f' % (kind, seed, s.leaves, float((a > .35).mean())))
    return c, a, nr, li


# ------------------------------------------------------------------ PNG in and out (no libraries; row 0 = bottom)
def png_write(path, img):
    import zlib, struct
    a = (np.clip(img, 0, 1) * 255 + .5).astype(np.uint8)[::-1]
    h, w, c = a.shape
    raw = np.zeros((h, w * c + 1), np.uint8)
    flat = a.reshape(h, w * c).astype(np.int16)
    up = np.zeros_like(flat); up[1:] = flat[:-1]
    raw[:, 0] = 2; raw[:, 1:] = ((flat - up) & 255).astype(np.uint8)      # the 'up' filter
    def chunk(t, d): return struct.pack('>I', len(d)) + t + d + struct.pack('>I', zlib.crc32(t + d) & 0xffffffff)
    with open(path, 'wb') as f:
        f.write(b'\x89PNG\r\n\x1a\n' + chunk(b'IHDR', struct.pack('>IIBBBBB', w, h, 8, {3: 2, 4: 6}[c], 0, 0, 0))
                + chunk(b'IDAT', zlib.compress(raw.tobytes(), 9)) + chunk(b'IEND', b''))


def png_read(path):
    import zlib, struct
    d = open(path, 'rb').read(); pos = 8; idat = b''
    while pos < len(d):
        n, t = struct.unpack('>I4s', d[pos:pos + 8]); body = d[pos + 8:pos + 8 + n]; pos += 12 + n
        if t == b'IHDR': w, h, bd, ct = struct.unpack('>IIBB', body[:10]); assert bd == 8 and ct in (2, 6)
        elif t == b'IDAT': idat += body
    c = 4 if ct == 6 else 3
    raw = np.frombuffer(zlib.decompress(idat), np.uint8).reshape(h, w * c + 1)
    out = np.zeros((h, w * c), np.uint8); prev = np.zeros(w * c, np.uint8)
    for y in range(h):
        f, line = raw[y, 0], raw[y, 1:].copy()
        if f == 2: line = line + prev
        elif f == 1:
            for x in range(c): line[x::c] = np.cumsum(line[x::c].astype(np.uint32)).astype(np.uint8)
        elif f in (3, 4):
            li = line.tolist(); pv = prev.tolist()
            for x in range(len(li)):
                a = li[x - c] if x >= c else 0; b = pv[x]
                if f == 3: li[x] = (li[x] + (a + b) // 2) & 255
                else:
                    e = pv[x - c] if x >= c else 0; p = a + b - e; pa, pb, pc = abs(p - a), abs(p - b), abs(p - e)
                    li[x] = (li[x] + (a if pa <= pb and pa <= pc else b if pb <= pc else e)) & 255
            line = np.array(li, np.uint8)
        out[y] = line; prev = line
    return out.reshape(h, w, c)[::-1].astype(np.float32) / 255


if __name__ == '__main__':      # a contact sheet of the sprays for review: python leaf_sprays.py <out.png>
    import sys
    cells = [branchlet(512, 11, 'oak', .105, .31, 9), branchlet(512, 12, 'oak', .105, .31, 9, fill=1.15), tuft(512, 13, 'oak', .10, .31, 230)]
    rows = []
    for c, a, n, l in cells:
        bg = np.array((.10, .13, .20), np.float32)
        rows.append(np.concatenate([c * np.array((.42, .50, .33)) * 1.5 * a[..., None] + bg * (1 - a[..., None]), n * .5 + .5, np.repeat(l[..., None], 3, -1), np.repeat(a[..., None], 3, -1)], 1))
    png_write(sys.argv[1], np.concatenate(rows, 0))
