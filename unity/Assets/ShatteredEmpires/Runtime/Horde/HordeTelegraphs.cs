using SE.Core.World;
using SE.Runtime.Rendering;
using Unity.Mathematics;
using UnityEngine;
using UnityEngine.Rendering;

namespace SE.Runtime.Horde
{
    /// <summary>
    /// The Blight's telegraphs on the ground (docs/blight/DESIGN.md §1, §3): every dangerous move is announced for about a
    /// second before it lands. A 'windup' event (server hordeCreatures.js) starts a marker that fills over the wind-up:
    /// a ring for a slam, a swell (bloater burst) or a shriek, a landing reticle for a pounce, a lane for a charge, a
    /// small scuff for a climb. Amber turning red as it fills, a hard flash when it lands. Three instanced batches of
    /// terrain-flat decals (SE/GroundDecal), a fixed pool of marks: no allocation per event or per frame.
    /// On Blight lane maps the same batches also mark the gates: chevrons on the approach into each gate the next wave
    /// will use (amber, pulsing, between waves) or is using (red, fainter, during the wave), and a ring on the gate.
    /// </summary>
    public sealed class HordeTelegraphs : System.IDisposable
    {
        public enum Shape : byte { Ring, Reticle, Lane, Scuff }

        struct Mark
        {
            public bool Live;
            public Shape Shape;
            public float AX, AZ, BX, BZ, R, Start, Dur;
        }

        const int Max = 96;
        readonly Mark[] marks = new Mark[Max];
        int next;
        readonly InstanceBatch rings, fills, lanes;
        readonly Material ringMat, fillMat, laneMat;
        readonly Texture2D ringTex, fillTex, laneTex;

        public HordeTelegraphs()
        {
            var shader = Resources.Load<Shader>("Shaders/GroundDecal");
            if (shader == null) return;
            var quad = SE.Runtime.Effects.FadingMarks.Quad("SE blight telegraph quad");
            ringTex = Texture(0); fillTex = Texture(1); laneTex = Texture(2);
            ringMat = Mat(shader, ringTex, "SE blight telegraph ring");
            fillMat = Mat(shader, fillTex, "SE blight telegraph fill");
            laneMat = Mat(shader, laneTex, "SE blight telegraph lane");
            rings = Batch(quad, ringMat); fills = Batch(quad, fillMat); lanes = Batch(quad, laneMat);
        }

        static Material Mat(Shader s, Texture2D t, string name)
        {
            var m = new Material(s) { name = name, enableInstancing = true, renderQueue = 2460 };
            m.SetTexture("_MainTex", t);
            return m;
        }

        static InstanceBatch Batch(Mesh quad, Material m) => new InstanceBatch(quad, m, 32)
        { Bounds = new Bounds(Vector3.zero, Vector3.one * 1e5f), Buffering = 2, Shadows = ShadowCastingMode.Off, ReceiveShadows = false };

        /// <summary>0: a crisp ring; 1: a soft disc; 2: a lane with chevrons pointing along +v.</summary>
        static Texture2D Texture(int kind)
        {
            const int S = 128;
            var t = new Texture2D(S, S, TextureFormat.RGBA32, true) { name = "SE blight telegraph " + kind, wrapMode = TextureWrapMode.Clamp };
            var px = new Color32[S * S];
            for (int y = 0; y < S; y++) for (int x = 0; x < S; x++)
            {
                float u = (x + .5f) / S - .5f, v = (y + .5f) / S - .5f, r = Mathf.Sqrt(u * u + v * v) * 2f;
                float a;
                if (kind == 0) a = Mathf.Clamp01(1f - Mathf.Abs(r - .92f) * 18f) + Mathf.Clamp01(1f - Mathf.Abs(r - .8f) * 40f) * .35f;
                else if (kind == 1) a = Mathf.Clamp01((1f - r) * 3f) * (.55f + .45f * r);
                else
                {
                    float side = Mathf.Clamp01((.5f - Mathf.Abs(u)) * 10f);
                    float chevron = Mathf.Repeat(v * 4f - Mathf.Abs(u) * 2.2f, 1f);
                    a = side * (.35f + .65f * Mathf.Clamp01(1f - Mathf.Abs(chevron - .5f) * 6f)) * Mathf.Clamp01((.5f - Mathf.Abs(v)) * 8f);
                }
                px[y * S + x] = new Color(1f, 1f, 1f, a);
            }
            t.SetPixels32(px);
            t.Apply(true);
            return t;
        }

        /// <summary>A 'windup' event: what to draw for the ability (server AB_NAME), from (ax, az) to (bx, bz), radius / width r, over seconds.</summary>
        public void Begin(string ability, float ax, float az, float bx, float bz, float r, float seconds, float time)
        {
            Shape shape;
            switch (ability)
            {
                case "slam": case "swell": case "shriek": shape = Shape.Ring; break;
                case "pounce": case "spit": shape = Shape.Reticle; break;   // spit: a Mire Spitter's glob (fb/mire)
                case "charge": shape = Shape.Lane; break;
                case "climb": shape = Shape.Scuff; break;
                default: return;
            }
            ref var m = ref marks[next];
            next = (next + 1) % Max;
            m.Live = true; m.Shape = shape; m.AX = ax; m.AZ = az; m.BX = bx; m.BZ = bz;
            m.R = Mathf.Max(.25f, r); m.Start = time; m.Dur = Mathf.Max(.2f, seconds);
            // a charge's lane runs on past the target point (the server's charge range): draw it long
            if (shape == Shape.Lane) { float dx = bx - ax, dz = bz - az, l = Mathf.Sqrt(dx * dx + dz * dz); if (l > .01f) { float k = Mathf.Max(1f, 5f / l); m.BX = ax + dx * k; m.BZ = az + dz * k; } }
        }

        public void Update(WorldModel world, float time, HordeState state = null)
        {
            if (rings == null) return;
            rings.Clear(); fills.Clear(); lanes.Clear();
            if (!world.Ready) return;
            var grid = world.Grid;
            if (state != null) { Gates(world, state, time); Moves(world, state, time); }
            for (int i = 0; i < Max; i++)
            {
                ref var m = ref marks[i];
                if (!m.Live) continue;
                float k = (time - m.Start) / m.Dur;
                if (k > 1.35f || k < -.5f) { m.Live = false; continue; }
                // fill amber -> red; after it lands a brief white-hot flash that fades
                float f = Mathf.Clamp01(k), after = Mathf.Clamp01((k - 1f) / .35f);
                var col = Color.Lerp(new Color(1f, .72f, .2f), new Color(1f, .16f, .08f), f);
                float alpha = k <= 1f ? .45f + .4f * f + .15f * Mathf.Sin(time * 18f) * f : (1f - after) * .9f;
                var c4 = new float4(col.r + after, col.g + after * .8f, col.b + after * .6f, alpha);
                if (m.Shape == Shape.Lane)
                {
                    float dx = grid.DxWrap(m.AX, m.BX), dz = m.BZ - m.AZ, len = Mathf.Sqrt(dx * dx + dz * dz);
                    if (len < .05f) continue;
                    float cx = m.AX + dx * .5f, cz = m.AZ + dz * .5f;
                    float yaw = math.atan2(dx, -dz);
                    lanes.Add(InstanceData.TRS(Flat(world, cx, cz), yaw, new float3(m.R * 2f, 1, len), c4));
                    // the filled part grows from the creature toward the end
                    float fl = len * f, fx = m.AX + dx / len * fl * .5f, fz = m.AZ + dz / len * fl * .5f;
                    if (fl > .05f) fills.Add(InstanceData.TRS(Flat(world, fx, fz), yaw, new float3(m.R * 1.6f, 1, fl), new float4(c4.xyz, alpha * .45f)));
                    continue;
                }
                float r = m.Shape == Shape.Scuff ? m.R * 2.5f : m.Shape == Shape.Reticle ? m.R * 1.6f : m.R;
                float px = m.Shape == Shape.Ring ? m.AX : m.BX, pz = m.Shape == Shape.Ring ? m.AZ : m.BZ;
                var p = Flat(world, px, pz);
                rings.Add(InstanceData.TRS(p, m.Shape == Shape.Reticle ? time * 2f : 0f, new float3(r * 2f, 1, r * 2f), c4));
                float inner = Mathf.Max(.05f, r * 2f * f);
                fills.Add(InstanceData.TRS(p, 0f, new float3(inner, 1, inner), new float4(c4.xyz, alpha * .5f)));
            }
            rings.Upload(); fills.Upload(); lanes.Upload();
        }

        /// <summary>Lane maps: chevrons up the approach into every gate in use (state 2 next, 3 now) and a ring on it.</summary>
        void Gates(WorldModel world, HordeState s, float time)
        {
            if (s.Lanes.Count == 0 || s.Phase == HordeState.Over) return;
            var grid = world.Grid;
            foreach (var l in s.Lanes)
            {
                if (l.State != HordeState.LaneNext && l.State != HordeState.LaneActive) continue;
                bool next = l.State == HordeState.LaneNext;
                float dx = grid.DxWrap(l.AX, l.X), dz = l.Z - l.AZ, len = Mathf.Sqrt(dx * dx + dz * dz);
                if (len < .5f) continue;
                // the last stretch into the gate, at most 10 units of it
                float run = Mathf.Min(10f, len), ux = dx / len, uz = dz / len;
                // the texture's chevrons point along -v at this yaw: turn it half round so they point in, toward the gate
                float cx = l.X - ux * run * .5f, cz = l.Z - uz * run * .5f, yaw = math.atan2(-ux, uz);
                float pulse = next ? .55f + .3f * Mathf.Sin(time * 4f) : .38f;
                var col = next ? new float4(1f, .72f, .2f, pulse) : new float4(1f, .2f, .1f, pulse);
                lanes.Add(InstanceData.TRS(Flat(world, cx, cz), yaw, new float3(3.2f, 1, run), col));
                rings.Add(InstanceData.TRS(Flat(world, l.X, l.Z), 0f, new float3(5.5f, 1, 5.5f), new float4(col.xyz, pulse * .8f)));
            }
        }

        /// <summary>
        /// The Mire's moves (miremoves 2026-12-22, server mireMoves.js): amber while told, red once it acts.
        /// Flank: chevrons round the perimeter from the mass to the weak side and a ring there. Breach: a ring on the
        /// mound with a disc that fills toward its crest, then chevrons over the line where it spills. Lunge: a lane from
        /// the bulge to the target that fills over the tell, a spinning reticle on the target. Volley: a ring on the
        /// coiling pile, a reticle on the structure it aims at.
        /// </summary>
        void Moves(WorldModel world, HordeState s, float time)
        {
            if (s.Moves.Count == 0 || s.Phase == HordeState.Over) return;
            topTime = time;
            var grid = world.Grid;
            var amber = new float3(1f, .72f, .2f);
            var red = new float3(1f, .16f, .08f);
            foreach (var m in s.Moves)
            {
                if (time - m.At > 3f) continue;
                float k = MireMoves.K(m, time);
                bool tell = m.Phase == MireMoves.Tell;
                float pulse = .5f + .5f * Mathf.Sin(time * (tell ? 9f : 5f));
                var col = tell ? math.lerp(amber, red, k) : red;
                float alpha = tell ? .55f + .35f * pulse : .5f + .25f * pulse;
                switch (m.Kind)
                {
                    case MireMoves.Flank:
                    {
                        // an arc of chevrons at the perimeter's radius, from the mass's side round to the weak side
                        float cx = m.CX, cz = m.CZ;
                        float rx = grid.DxWrap(cx, m.X), rz = m.Z - cz, R = Mathf.Max(3f, Mathf.Sqrt(rx * rx + rz * rz));
                        float a1 = Mathf.Atan2(rz, rx), a0 = Mathf.Atan2(m.SZ - cz, grid.DxWrap(cx, m.SX));
                        float da = Mathf.DeltaAngle(a0 * Mathf.Rad2Deg, a1 * Mathf.Rad2Deg) * Mathf.Deg2Rad;
                        const int segs = 6;
                        // the tell sweeps the arrow round as it fills; acting it stays drawn whole
                        int shown = tell ? Mathf.Clamp(Mathf.CeilToInt(segs * Mathf.Clamp01(k * 1.4f + .15f)), 1, segs) : segs;
                        for (int i = 0; i < shown; i++)
                        {
                            float aa = a0 + da * (i + .15f) / segs, ab = a0 + da * (i + .85f) / segs;
                            float x0 = cx + Mathf.Cos(aa) * R, z0 = cz + Mathf.Sin(aa) * R, x1 = cx + Mathf.Cos(ab) * R, z1 = cz + Mathf.Sin(ab) * R;
                            float dx = x1 - x0, dz = z1 - z0, len = Mathf.Sqrt(dx * dx + dz * dz);
                            if (len < .05f) continue;
                            float yaw = math.atan2(-dx / len, dz / len);
                            float fade = .55f + .45f * (i + 1f) / segs;
                            lanes.Add(InstanceData.TRS(Top(world, (x0 + x1) * .5f, (z0 + z1) * .5f), yaw, new float3(2.6f, 1, len), new float4(col, alpha * fade)));
                        }
                        float ring = 6f + 1.2f * pulse;
                        rings.Add(InstanceData.TRS(Top(world, m.X, m.Z), 0f, new float3(ring, 1, ring), new float4(col, alpha)));
                        fills.Add(InstanceData.TRS(Top(world, m.X, m.Z), 0f, new float3(ring * .8f, 1, ring * .8f), new float4(col, alpha * .3f)));
                        break;
                    }
                    case MireMoves.Breach:
                    {
                        if (m.Phase == MireMoves.After)
                        {
                            // crested: chevrons over the line to where it spills, fading
                            float dx = grid.DxWrap(m.SX, m.X), dz = m.Z - m.SZ, len = Mathf.Sqrt(dx * dx + dz * dz);
                            if (len > .05f) lanes.Add(InstanceData.TRS(Top(world, m.SX + dx * .5f, m.SZ + dz * .5f), math.atan2(-dx / len, dz / len), new float3(2.4f, 1, len + 1f), new float4(red, (1f - k) * .8f)));
                            rings.Add(InstanceData.TRS(Top(world, m.X, m.Z), 0f, new float3(4f, 1, 4f), new float4(red, (1f - k) * .8f)));
                            break;
                        }
                        float fill = tell ? .15f + .25f * k : .4f + .6f * m.Progress;
                        float ringR = 4.2f + .5f * pulse;
                        var c2 = math.lerp(amber, red, tell ? k * .5f : .5f + .5f * m.Progress);
                        rings.Add(InstanceData.TRS(Top(world, m.SX, m.SZ), 0f, new float3(ringR, 1, ringR), new float4(c2, alpha)));
                        rings.Add(InstanceData.TRS(Top(world, m.SX, m.SZ), time * 1.5f, new float3(ringR * .55f, 1, ringR * .55f), new float4(c2, alpha * .7f)));
                        fills.Add(InstanceData.TRS(Top(world, m.SX, m.SZ), 0f, new float3(ringR * fill, 1, ringR * fill), new float4(c2, alpha * .55f)));
                        break;
                    }
                    case MireMoves.Lunge:
                    {
                        float dx = grid.DxWrap(m.SX, m.X), dz = m.Z - m.SZ, len = Mathf.Sqrt(dx * dx + dz * dz);
                        if (len < .05f) break;
                        float yaw = math.atan2(-dx / len, dz / len);
                        lanes.Add(InstanceData.TRS(Top(world, m.SX + dx * .5f, m.SZ + dz * .5f), yaw, new float3(1.3f, 1, len), new float4(col, alpha * .8f)));
                        float fl = len * (tell ? k : 1f);
                        if (fl > .05f) fills.Add(InstanceData.TRS(Top(world, m.SX + dx / len * fl * .5f, m.SZ + dz / len * fl * .5f), yaw, new float3(1.1f, 1, fl), new float4(col, alpha * .5f)));
                        float rr = 2.4f;
                        rings.Add(InstanceData.TRS(Top(world, m.X, m.Z), time * 2f, new float3(rr, 1, rr), new float4(col, alpha)));
                        fills.Add(InstanceData.TRS(Top(world, m.X, m.Z), 0f, new float3(rr * (tell ? k : 1f), 1, rr * (tell ? k : 1f)), new float4(col, alpha * .5f)));
                        break;
                    }
                    case MireMoves.Volley:
                    {
                        float rs = 3f + .5f * pulse;
                        rings.Add(InstanceData.TRS(Top(world, m.SX, m.SZ), time * (tell ? 3f : 0f), new float3(rs, 1, rs), new float4(col, alpha)));
                        float rt = 2.6f;
                        rings.Add(InstanceData.TRS(Top(world, m.X, m.Z), time * 2f, new float3(rt, 1, rt), new float4(col, alpha)));
                        fills.Add(InstanceData.TRS(Top(world, m.X, m.Z), 0f, new float3(rt * (tell ? k : 1f), 1, rt * (tell ? k : 1f)), new float4(col, alpha * .5f)));
                        break;
                    }
                }
            }
        }

        static float3 Flat(WorldModel world, float x, float z) => MapSpace.W(new float3(x, world.GroundHeight(x, z) + .02f, z));

        /// <summary>The Mire's bodies (GameBootstrap.Horde): the moves' markers sit on the heap's top, not on the ground under it.</summary>
        public MireBodies Bodies;
        float topTime;
        /// <summary>A point on the ground, or on the top of the Mire's heap where there is one (a move's markers lie in the mass).</summary>
        float3 Top(WorldModel world, float x, float z) => MapSpace.W(new float3(x, world.GroundHeight(x, z) + .02f + (Bodies != null ? Bodies.HeapTop(x, z, topTime) + .15f : 0f), z));

        public void Draw()
        {
            if (rings == null) return;
            fills.Draw(); lanes.Draw(); rings.Draw();
        }

        public void Clear() { for (int i = 0; i < Max; i++) marks[i].Live = false; }

        public void Dispose()
        {
            rings?.Dispose(); fills?.Dispose(); lanes?.Dispose();
            if (ringMat != null) Object.Destroy(ringMat);
            if (fillMat != null) Object.Destroy(fillMat);
            if (laneMat != null) Object.Destroy(laneMat);
            if (ringTex != null) Object.Destroy(ringTex);
            if (fillTex != null) Object.Destroy(fillTex);
            if (laneTex != null) Object.Destroy(laneTex);
        }
    }
}
