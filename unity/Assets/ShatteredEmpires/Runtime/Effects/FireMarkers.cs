using Unity.Mathematics;

namespace SE.Runtime.Effects
{
    /// <summary>
    /// fb/firelook checkpoint 2b: the FRONT MARKERS riding the fire's arrival field (<see cref="FireField"/>): each is one strip of
    /// the fire line with a persistent identity. Every frame a marker steps onto the field's zero contour along its gradient (and
    /// glides there, never faster than <see cref="MaxSpeed"/>), so it moves with the front and never slides along it; ten times a
    /// second the crowded give way (the younger fades out over ~1 s) and the gaps fill (a new one fades in where the front has
    /// stretched); a marker keeps its seed for its life. Only round the view; the spacing (<see cref="Gap"/>) is the caller's,
    /// wider from higher up. Plain C# (EffectsRenderer.FireFront.cs draws them; tools/firefield's harness measures them).
    /// </summary>
    public sealed class FireMarkers
    {
        public struct Marker { public float2 P, Grad, To; public float Seed, Fade, Bad, Heat; public int Id; public bool Dying, Seen; }
        public const int Max = 400;
        public const float MaxSpeed = .4f;
        /// <summary>The spacing along the front (.55 close in); each strip is <see cref="Len"/> long (they overlap by about a third).</summary>
        public float Gap = .55f;
        public float Len => Gap * 1.55f;
        public readonly Marker[] M = new Marker[Max];
        public int Count;
        int nextId = 1;
        float tickAt = -1f;

        public void Clear() { Count = 0; }

        /// <summary>Measurements for the hand-back (read and reset by a script): the largest step a marker took in one frame, the
        /// largest the front under a marker moved in one frame, the frames counted and the steps over .02 a frame.</summary>
        public static float StatStep, StatContour;
        public static int StatFrames, StatOver;
        public static void ResetStats() { StatStep = StatContour = 0f; StatFrames = StatOver = 0; }

        /// <summary>One Newton step of a point onto the field's zero contour (along its gradient, at most .06 a step); true while
        /// the point sits on a stretch of front.</summary>
        public static bool OntoFront(FireField field, ref float2 p, float t, out float2 grad, out float heat)
        {
            bool ok = field.Sample(p.x, p.y, t, out float f, out grad, out heat, out bool straddles);
            float g2 = math.lengthsq(grad);
            if (!ok || g2 < 1e-6f) return false;
            float2 step = -f * grad / g2;
            float l = math.length(step);
            if (l > .06f) step *= .06f / l;
            p += step;
            return straddles || math.abs(f) < .5f;
        }

        /// <summary>A strip's end: walked along the contour from p (its gradient grad) for len (its sign the side), in two steps
        /// each laid back on the contour, so the strip bends with the line; where the line turns hard (a finger's tip, a bay
        /// closing, two fronts meeting) the end stops short on the line instead of sticking off it as a lone tongue.</summary>
        public static float2 Walk(FireField field, float2 p, float2 grad, float len, float t)
        {
            float2 o = math.normalizesafe(grad, new float2(1, 0));
            float2 dir = new float2(-o.y, o.x) * math.sign(len), q = p;
            float step = math.abs(len) * .5f;
            for (int s = 0; s < 2; s++)
            {
                q += dir * step;
                OntoFront(field, ref q, t, out var g, out _);
                OntoFront(field, ref q, t, out g, out _);
                if (math.lengthsq(g) < 1e-6f) break;
                float2 go = math.normalize(g), tn = new float2(-go.y, go.x);
                dir = math.dot(tn, dir) < 0f ? -tn : tn;
            }
            // still off the line (it ended or turned back within the strip's length): pull the end in toward p, at last onto p (an
            // end left off the line was a lone flame creeping out over the green)
            for (int k = 0; k < 2; k++)
            {
                if (OnLine(field, q, t)) return q;
                q = math.lerp(p, q, .5f);
                OntoFront(field, ref q, t, out _, out _);
            }
            return OnLine(field, q, t) ? q : p;
        }

        static bool OnLine(FireField field, float2 q, float t)
        {
            if (!field.Sample(q.x, q.y, t, out float f, out var g, out _, out _)) return false;
            float gl = math.length(g);
            return gl > 1e-3f && math.abs(f) / gl < .06f;
        }

        /// <summary>Ride, thin and fill round the view (focus map xz, reach its radius, period the map's wrap or 0).</summary>
        public void Update(FireField field, float t, float dt, float2 focus, float reach, float period)
        {
            float reach2 = reach * reach;
            if (dt > 0f) StatFrames++;
            for (int m = 0; m < Count; m++)
            {
                ref var mk = ref M[m];
                var to = mk.P;
                bool on = OntoFront(field, ref to, t, out var grad, out float heat);
                on &= OntoFront(field, ref to, t, out grad, out heat);
                // glide, never jump: a real front moves well under .4 a second (where two fronts meet, the contour under a marker
                // can leap; it follows over a few frames or fades out)
                float2 mv = to - mk.P;
                float ml = math.length(mv), cap = MaxSpeed * dt;
                float2 was = mk.P;
                mk.P += ml > cap ? mv * (cap / ml) : mv;
                if (on && mk.Seen && !mk.Dying && dt > 0f)
                {
                    float st = math.length(mk.P - was), ct = math.length(to - mk.To);
                    if (st > StatStep) StatStep = st;
                    if (ct > StatContour) StatContour = ct;
                    if (st > .02f) StatOver++;
                }
                mk.To = to; mk.Seen = on;
                mk.Grad = grad;
                mk.Bad = on ? 0f : mk.Bad + dt;
                if (mk.Bad > .3f) mk.Dying = true;
                mk.Heat = heat;
                mk.Fade = math.saturate(mk.Fade + (mk.Dying ? -dt : dt));
                float dx = mk.P.x - focus.x, dz = mk.P.y - focus.y;
                if (period > 0f) dx -= period * math.round(dx / period);
                if ((mk.Dying && mk.Fade <= 0f) || dx * dx + dz * dz > reach2 * 1.3f) { M[m] = M[--Count]; m--; }
            }
            if (t >= tickAt && t - tickAt < .1f) return;
            tickAt = t;
            BuildHash(period);
            Thin(period);
            Spawn(field, t, focus, reach2, period);
        }

        // ---- a spatial hash of the markers (cells Gap wide), so thinning and filling cost by the front's length, not its square ----
        const int HashSize = 2048;
        readonly int[] head = new int[HashSize];
        readonly int[] next = new int[Max];
        float hashCell = 1f;
        int hashCols;

        static int HashOf(int cx, int cz) => (int)(((uint)cx * 73856093u ^ (uint)cz * 19349663u) & (HashSize - 1));

        void CellOf(float2 p, float period, out int cx, out int cz)
        {
            float x = p.x;
            if (period > 0f) x -= period * math.floor(x / period);
            cx = (int)math.floor(x / hashCell);
            if (hashCols > 0 && cx >= hashCols) cx = hashCols - 1;   // the wrap's last, part column joins the one before
            cz = (int)math.floor(p.y / hashCell);
        }

        void BuildHash(float period)
        {
            hashCell = math.max(Gap, .05f);
            hashCols = period > 0f ? math.max(1, (int)math.floor(period / hashCell)) : 0;
            for (int h = 0; h < HashSize; h++) head[h] = -1;
            for (int m = 0; m < Count; m++) Insert(m, period);
        }

        void Insert(int m, float period)
        {
            CellOf(M[m].P, period, out int cx, out int cz);
            int h = HashOf(cx, cz);
            next[m] = head[h]; head[h] = m;
        }

        /// <summary>The first live marker other than self within r of p (-1 if none).</summary>
        int Near(float2 p, float r2, int self, float period)
        {
            CellOf(p, period, out int cx, out int cz);
            for (int dz = -1; dz <= 1; dz++)
                for (int dx = -1; dx <= 1; dx++)
                {
                    int x = cx + dx;
                    if (hashCols > 0) x = ((x % hashCols) + hashCols) % hashCols;
                    for (int m = head[HashOf(x, cz + dz)]; m >= 0; m = next[m])
                    {
                        if (m == self || M[m].Dying) continue;
                        float2 d = M[m].P - p;
                        if (period > 0f) d.x -= period * math.round(d.x / period);
                        if (math.lengthsq(d) < r2) return m;
                    }
                }
            return -1;
        }

        void Thin(float period)
        {
            float near2 = Gap * .55f * Gap * .55f;
            for (int a = 0; a < Count; a++)
            {
                if (M[a].Dying) continue;
                // the younger gives way (repeat: one may crowd several)
                for (int guard = 0; guard < 4; guard++)
                {
                    int b = Near(M[a].P, near2, a, period);
                    if (b < 0) break;
                    if (M[a].Id > M[b].Id) { M[a].Dying = true; break; }
                    M[b].Dying = true;
                }
            }
        }

        void Spawn(FireField field, float t, float2 focus, float reach2, float period)
        {
            var list = field.Front;
            int nx = field.Columns;
            float gap2 = Gap * .8f * Gap * .8f;
            for (int q = 0; q < list.Count && Count < Max; q++)
            {
                int id = list[q], i = id % nx, j = id / nx;
                float x = field.CellCenterX(i), z = field.CellCenterZ(j);
                float dx = x - focus.x, dz = z - focus.y;
                if (period > 0f) { float k = period * math.round(dx / period); dx -= k; x -= k; }
                if (dx * dx + dz * dz > reach2) continue;
                float fc = field.FAt(i, j, t);
                if (fc >= FireField.FMax || fc < 0f) continue;
                // the contour between this cell and its most burnt 4-neighbour
                float bestF = 0f; int bi = 0, bj = 0;
                for (int n = 0; n < 4; n++)
                {
                    int di = n == 0 ? 1 : n == 1 ? -1 : 0, dj = n == 2 ? 1 : n == 3 ? -1 : 0;
                    float fb = field.FAt(i + di, j + dj, t);
                    if (fb < bestF) { bestF = fb; bi = di; bj = dj; }
                }
                if (bestF >= 0f) continue;
                float s = fc / (fc - bestF);
                var p = new float2(x + bi * field.CellX * s, z + bj * field.CellZ * s);
                if (Near(p, gap2, -1, period) >= 0) continue;
                // none where the front is dead (nothing left to burn): it has no flames to show
                field.Sample(p.x, p.y, t, out _, out var g, out float heat, out _);
                if (heat < .05f) continue;
                int mid = nextId++;
                M[Count] = new Marker { P = p, Grad = g, To = p, Id = mid, Seed = math.frac(math.sin(mid * 12.9898f) * 43758.5453f) * 97f, Fade = 0f, Heat = heat };
                Insert(Count, period);
                Count++;
            }
        }
    }
}
