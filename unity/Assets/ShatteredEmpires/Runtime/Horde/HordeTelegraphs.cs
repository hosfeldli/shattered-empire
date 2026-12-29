using SE.Core.World;
using SE.Runtime.Rendering;
using Unity.Mathematics;
using UnityEngine;
using UnityEngine.Rendering;

namespace SE.Runtime.Horde
{
    /// <summary>
    /// The Blight's telegraphs on the ground (docs/blight/DESIGN.md §1, §3): every dangerous move is announced for about a
    /// second before it lands. A 'windup' event (server hordeCreatures.js) starts a marker that fills over the wind-up.
    /// fb/tideclean (2026-12-29; the user on a Brute at a base: the red-orange glow and the red rings on the ground "should be
    /// removed"): every marker is now the Tide attack lanes' gradient chevrons (the lane texture), subtle, pointing the way
    /// the blow goes, with no ring and no filled disc: a strain's blow and a pounce or a spit are chevrons running in to the
    /// aim point, a blow all round (a slam, a swell, a shriek, a Delver breaking out) is six short chevrons sliding outward,
    /// a charge its lane, a climb or a Delver's tunnel a small chevron along its way. The chevrons light up in turn and turn
    /// from amber to red as the wind-up fills, with a brief flash when it lands. One instanced batch of terrain-flat decals
    /// (SE/GroundDecal), a fixed pool of marks: no allocation per event or per frame.
    /// On Blight lane maps the same batch also marks the gates: chevrons on the approach into each gate the next wave will
    /// use (amber, pulsing, between waves) or is using (red, fainter, during the wave).
    /// </summary>
    public sealed class HordeTelegraphs : System.IDisposable
    {
        public enum Shape : byte { Ring, Reticle, Lane, Scuff, Aimed }

        struct Mark
        {
            public bool Live;
            public Shape Shape;
            public float AX, AZ, BX, BZ, R, Start, Dur;
        }

        const int Max = 96;
        /// <summary>fb/tideclean: how strong the wind-up and move markers are drawn (the user dislikes coloured washes on the ground).</summary>
        const float Subtle = .6f;
        readonly Mark[] marks = new Mark[Max];
        int next;
        readonly InstanceBatch lanes;
        readonly Material laneMat;
        readonly Texture2D laneTex;

        public HordeTelegraphs()
        {
            var shader = Resources.Load<Shader>("Shaders/GroundDecal");
            if (shader == null) return;
            var quad = SE.Runtime.Effects.FadingMarks.Quad("SE blight telegraph quad");
            laneTex = Texture(2);
            laneMat = Mat(shader, laneTex, "SE blight telegraph lane");
            lanes = Batch(quad, laneMat);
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
                case "slam": case "swell": case "shriek": shape = Shape.Ring; break;   // a blow all round (ax, az)
                case "slamat": shape = Shape.Aimed; break;   // fb/tideclean: a strain's blow from (ax, az) landing on (bx, bz)
                case "pounce": case "spit": shape = Shape.Reticle; break;   // spit: a Mire Spitter's glob (fb/mire)
                case "charge": shape = Shape.Lane; break;
                case "climb": case "dig": shape = Shape.Scuff; break;   // dig: a Delver's tunnel, toward (bx, bz)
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
            if (lanes == null) return;
            lanes.Clear();
            if (!world.Ready) return;
            var grid = world.Grid;
            if (state != null) { Gates(world, state, time); Moves(world, state, time); }
            for (int i = 0; i < Max; i++)
            {
                ref var m = ref marks[i];
                if (!m.Live) continue;
                float k = (time - m.Start) / m.Dur;
                if (k > 1.35f || k < -.5f) { m.Live = false; continue; }
                // fill amber -> red; after it lands a brief hot flash that fades
                float f = Mathf.Clamp01(k), after = Mathf.Clamp01((k - 1f) / .35f);
                var col = Color.Lerp(new Color(1f, .72f, .2f), new Color(1f, .16f, .08f), f);
                float alpha = (k <= 1f ? .45f + .4f * f + .15f * Mathf.Sin(time * 18f) * f : (1f - after) * .9f) * Subtle;
                var c3 = new float3(col.r + after * .5f, col.g + after * .4f, col.b + after * .3f);
                float dx = grid.DxWrap(m.AX, m.BX), dz = m.BZ - m.AZ, len = Mathf.Sqrt(dx * dx + dz * dz);
                switch (m.Shape)
                {
                    case Shape.Lane:
                    {
                        if (len < .05f) continue;
                        float cx = m.AX + dx * .5f, cz = m.AZ + dz * .5f;
                        float yaw = math.atan2(dx, -dz);
                        lanes.Add(InstanceData.TRS(Flat(world, cx, cz), yaw, new float3(m.R * 2f, 1, len), new float4(c3, alpha)));
                        break;
                    }
                    case Shape.Ring:
                        Burst(world, m.AX, m.AZ, m.R, f, c3, alpha);
                        break;
                    case Shape.Aimed:
                    {
                        if (len < .05f) { Burst(world, m.BX, m.BZ, m.R, f, c3, alpha); break; }
                        // in to the aim point and on over the ground the blow covers
                        float over = m.R * .5f;
                        Chevrons(world, m.AX, m.AZ, m.AX + dx * (1f + over / len), m.AZ + dz * (1f + over / len), len + over, m.R * 1.1f, f, c3, alpha, false);
                        break;
                    }
                    case Shape.Reticle:
                        if (len < .05f) { Burst(world, m.BX, m.BZ, m.R, f, c3, alpha); break; }
                        Chevrons(world, m.AX, m.AZ, m.BX, m.BZ, 1.2f + m.R, m.R * 1.2f, f, c3, alpha, false);
                        break;
                    case Shape.Scuff:
                    {
                        if (len < .05f) break;
                        float run = Mathf.Min(len, m.R * 2.5f);
                        Chevrons(world, m.AX, m.AZ, m.AX + dx / len * run, m.AZ + dz / len * run, run, m.R * 1.6f, f, c3, alpha, false);
                        break;
                    }
                }
            }
            lanes.Upload();
        }

        /// <summary>
        /// fb/tideclean: gradient chevrons (the lane texture) on the ground from (ax, az) toward the end point (ex, ez), the
        /// last <paramref name="run"/> of the way, <paramref name="width"/> wide: a few segments that brighten toward the end
        /// and light up one after another as the wind-up fills (<paramref name="f"/> 0..1). On the heap's top where
        /// <paramref name="top"/> and the old heap is drawn.
        /// </summary>
        void Chevrons(WorldModel world, float ax, float az, float ex, float ez, float run, float width, float f, float3 col, float alpha, bool top)
        {
            float dx = world.Grid.DxWrap(ax, ex), dz = ez - az, len = Mathf.Sqrt(dx * dx + dz * dz);
            if (len < .05f || run < .05f || width < .01f) return;
            run = Mathf.Min(run, len);
            float ux = dx / len, uz = dz / len, yaw = math.atan2(-ux, uz);
            int segs = Mathf.Clamp(Mathf.RoundToInt(run / width), 1, 4);
            float seg = run / segs, x0 = ax + dx - ux * run, z0 = az + dz - uz * run;
            for (int i = 0; i < segs; i++)
            {
                float show = Mathf.Clamp01((f * 1.3f + .2f) * segs - i);
                if (show <= 0f) break;
                float c = (i + .5f) * seg, px = x0 + ux * c, pz = z0 + uz * c;
                float a = alpha * show * (.4f + .6f * (i + 1f) / segs);
                lanes.Add(InstanceData.TRS(top ? Top(world, px, pz) : Flat(world, px, pz), yaw, new float3(width, 1, seg * 1.04f), new float4(col, a)));
            }
        }

        /// <summary>fb/tideclean: a blow all round (x, z) of radius r: six short chevrons pointing outward, sliding out to the
        /// edge of the blow as the wind-up fills (no ring, no disc).</summary>
        void Burst(WorldModel world, float x, float z, float r, float f, float3 col, float alpha)
        {
            const int n = 6;
            float s = r * .45f, rc = r * (.35f + .4f * f), a = alpha * (.55f + .45f * f);
            for (int i = 0; i < n; i++)
            {
                float an = i * (Mathf.PI * 2f / n) + .3f, ux = Mathf.Cos(an), uz = Mathf.Sin(an);
                lanes.Add(InstanceData.TRS(Flat(world, x + ux * rc, z + uz * rc), math.atan2(-ux, uz), new float3(s, 1, s * 1.1f), new float4(col, a)));
            }
        }

        /// <summary>Lane maps: chevrons up the approach into every gate in use (state 2 next, 3 now).</summary>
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
            }
        }

        /// <summary>
        /// The Mire's moves (miremoves 2026-12-22, server mireMoves.js): amber while told, red once it acts, all as chevrons
        /// (fb/tideclean: no rings or discs). Flank: chevrons round the perimeter from the mass to the weak side. Breach:
        /// chevrons over the line where the mound will spill, lit as it fills toward its crest, fading once it crested.
        /// Lunge: a lane from the bulge to the target. Volley: chevrons running in to the structure the pile aims at.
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
                float alpha = (tell ? .55f + .35f * pulse : .5f + .25f * pulse) * Subtle;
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
                        break;
                    }
                    case MireMoves.Breach:
                    {
                        float dx = grid.DxWrap(m.SX, m.X), dz = m.Z - m.SZ, len = Mathf.Sqrt(dx * dx + dz * dz);
                        if (len < .05f) break;
                        if (m.Phase == MireMoves.After)
                        {
                            // crested: chevrons over the line to where it spills, fading
                            lanes.Add(InstanceData.TRS(Top(world, m.SX + dx * .5f, m.SZ + dz * .5f), math.atan2(-dx / len, dz / len), new float3(2.4f, 1, len + 1f), new float4(red, (1f - k) * .8f * Subtle)));
                            break;
                        }
                        float fill = tell ? .15f + .25f * k : .4f + .6f * m.Progress;
                        var c2 = math.lerp(amber, red, tell ? k * .5f : .5f + .5f * m.Progress);
                        Chevrons(world, m.SX, m.SZ, m.SX + dx, m.SZ + dz, len + 1f, 2.4f, fill, c2, alpha, true);
                        break;
                    }
                    case MireMoves.Lunge:
                    {
                        float dx = grid.DxWrap(m.SX, m.X), dz = m.Z - m.SZ, len = Mathf.Sqrt(dx * dx + dz * dz);
                        if (len < .05f) break;
                        float yaw = math.atan2(-dx / len, dz / len);
                        lanes.Add(InstanceData.TRS(Top(world, m.SX + dx * .5f, m.SZ + dz * .5f), yaw, new float3(1.3f, 1, len), new float4(col, alpha * .8f)));
                        break;
                    }
                    case MireMoves.Volley:
                        Chevrons(world, m.SX, m.SZ, m.X, m.Z, 3f, 1.6f, tell ? k : 1f, col, alpha, true);
                        break;
                }
            }
        }

        static float3 Flat(WorldModel world, float x, float z) => MapSpace.W(new float3(x, world.GroundHeight(x, z) + .02f, z));

        /// <summary>The Mire's bodies (GameBootstrap.Horde): the moves' markers sit on the heap's top, not on the ground under it.</summary>
        public MireBodies Bodies;
        float topTime;
        /// <summary>A point on the ground, or on the top of the Mire's heap where there is one (a move's markers lie in the mass).
        /// fb/tideclean: on the ground under the crowd (no heap there: a marker lifted to the field's pile height lay over the
        /// creatures and tinted them).</summary>
        float3 Top(WorldModel world, float x, float z) => MapSpace.W(new float3(x, world.GroundHeight(x, z) + .02f + (Bodies != null && !MireBodies.CrowdOn ? Bodies.HeapTop(x, z, topTime) + .15f : 0f), z));

        public void Draw()
        {
            if (lanes == null) return;
            lanes.Draw();
        }

        public void Clear() { for (int i = 0; i < Max; i++) marks[i].Live = false; }

        /// <summary>Captures (fb/tideclean shots): the aim point of the newest wind-up still filling, if any.</summary>
        public bool TryFilling(float time, out float x, out float z)
        {
            x = z = 0f;
            float best = -1f;
            for (int i = 0; i < Max; i++)
            {
                ref var m = ref marks[i];
                if (!m.Live || m.Shape == Shape.Scuff || (time - m.Start) / m.Dur > .8f || m.Start <= best) continue;
                best = m.Start; x = m.BX; z = m.BZ;
            }
            return best >= 0f;
        }

        public void Dispose()
        {
            lanes?.Dispose();
            if (laneMat != null) Object.Destroy(laneMat);
            if (laneTex != null) Object.Destroy(laneTex);
        }
    }
}
