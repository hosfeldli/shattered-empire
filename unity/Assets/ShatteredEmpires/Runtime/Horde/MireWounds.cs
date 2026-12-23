using System;
using SE.Core.World;
using Unity.Mathematics;
using UnityEngine;

namespace SE.Runtime.Horde
{
    /// <summary>
    /// The Mire's wounds (blightfx lane, 2026-12-22; Round 3 "Blight look" part A; the user: the Blight fights are not fun or
    /// visually exciting): short-lived, client-side marks of damage on the heap, drawn by SE/MireSlick (MireHeap.hlsl
    /// MireWoundHeap / MireWoundShade) and stood on by the creatures (MireHeap.Surface through <see cref="MireWoundSet"/>):
    ///   crater    a shell or bomb ('throw' event) blows a clean hole in the slick, the bodies thrown out pile on its rim,
    ///             and the slick closes it again over a few seconds;
    ///   lane      sustained machine-gun and autocannon fire ('fire' at a knot) carves a channel through a dense front with
    ///             bodies stacked on its banks; it fills back in once the gun stops;
    ///   collapse  a pile shot down or a wall it climbed broken (the pile height drops: <see cref="ScanField"/>; a breach
    ///             beaten) slumps and spills outward in a ring instead of shrinking in place;
    ///   heave     the ground lifting in a ring where the Worm is about to burst out (MireWorms);
    /// and two that only shade the surface: a scorch (napalm, a flamer, burnt ground: charred black, embers while fresh,
    /// steam) and a hit flash (which weapons are landing on which knot, by colour). Fixed arrays, nothing allocated per
    /// frame; the nearest <see cref="MireWoundSet.Max"/> heap wounds and <see cref="ShadeMax"/> shading wounds to the view go
    /// to the GPU each frame. PerfFlags.OffBlightFx turns all of it off (the before shots).
    /// </summary>
    public sealed class MireWounds
    {
        public const int Crater = 0, Lane = 1, Collapse = 2, Heave = 3;
        public const int ShadeScorch = 0, ShadeFlash = 1;
        /// <summary>Flash colours: machine gun, cannon or shell, flame, rifle.</summary>
        public const int FlashMg = 0, FlashCannon = 1, FlashFlame = 2, FlashRifle = 3;
        public const int ShadeMax = 16;
        public const float CraterLife = 4.6f, CollapseLife = 2.8f, ScorchLife = 24f, FlashLife = .2f;

        struct W
        {
            public int Kind, Key;
            public float X, Z, R, Start, Life, VX, VZ, Amp, Hit;
        }

        readonly W[] heap = new W[96];
        readonly W[] shade = new W[96];
        int heapCount, shadeCount;
        readonly int[] pick = new int[96];
        readonly float[] pickD = new float[96];
        float period;
        bool wrap;

        /// <summary>This frame's heap wounds for the CPU heap (MireHeap.Surface, the creatures).</summary>
        public MireWoundSet Set;
        public int HeapCount => heapCount;
        public int ShadeCount => shadeCount;

        static readonly int AId = Shader.PropertyToID("_MireWoundA"), BId = Shader.PropertyToID("_MireWoundB");
        static readonly int SAId = Shader.PropertyToID("_MireShadeA"), SBId = Shader.PropertyToID("_MireShadeB"), NId = Shader.PropertyToID("_MireWoundN");
        static readonly Vector4[] ga = new Vector4[MireWoundSet.Max], gb = new Vector4[MireWoundSet.Max];
        static readonly Vector4[] sa = new Vector4[ShadeMax], sb = new Vector4[ShadeMax];

        public void Clear() { heapCount = shadeCount = 0; Set = default; }

        float Dx(float a, float b) { float d = b - a; if (wrap && period > 0f) d -= period * Mathf.Round(d / period); return d; }

        void AddHeap(in W w)
        {
            if (heapCount < heap.Length) { heap[heapCount++] = w; return; }
            // full: replace the oldest
            int o = 0;
            for (int i = 1; i < heapCount; i++) if (heap[i].Start < heap[o].Start) o = i;
            heap[o] = w;
        }

        void AddShade(in W w)
        {
            if (shadeCount < shade.Length) { shade[shadeCount++] = w; return; }
            int o = 0;
            for (int i = 1; i < shadeCount; i++) if (shade[i].Start < shade[o].Start) o = i;
            shade[o] = w;
        }

        /// <summary>A shell or bomb landed in the mass at (x, z) (map units) with this blast radius: a hole that closes again.</summary>
        public void AddCrater(float x, float z, float radius, float time)
        {
            float r = Mathf.Clamp(radius * 1.25f + .12f, .28f, 1.6f);
            AddHeap(new W { Kind = Crater, X = x, Z = z, R = r, Start = time, Life = CraterLife + r * 1.5f, Amp = 1f });
        }

        /// <summary>
        /// A burst of fire from shooter <paramref name="key"/> at (sx, sz) into the mass at (tx, tz); weight: how much it
        /// carves (a machine gun 1, an autocannon .8, a rifle volley .25). Sustained fire on the same spot deepens one lane.
        /// </summary>
        public void AddLaneHit(int key, float sx, float sz, float tx, float tz, float weight, float time)
        {
            float dx = Dx(sx, tx), dz = tz - sz, len = Mathf.Sqrt(dx * dx + dz * dz);
            if (len < .05f) return;
            dx /= len; dz /= len;
            for (int i = 0; i < heapCount; i++)
            {
                ref var w = ref heap[i];
                if (w.Kind != Lane || w.Key != key) continue;
                // the lane's end point (where the rounds land) near the new target: the same lane, deeper
                float ex = w.X + w.VX * .55f, ez = w.Z + w.VZ * .55f;
                float ddx = Dx(ex, tx), ddz = tz - ez;
                if (ddx * ddx + ddz * ddz > 1.2f * 1.2f) continue;
                w.Amp = Mathf.Min(1f, w.Amp + .16f * weight);
                w.Hit = time;
                // steer toward the new line (a traversing gun sweeps its lane)
                float k = .35f;
                float nx = Mathf.Lerp(w.VX / 1.75f, dx, k), nz = Mathf.Lerp(w.VZ / 1.75f, dz, k), nl = Mathf.Max(1e-3f, Mathf.Sqrt(nx * nx + nz * nz));
                w.VX = nx / nl * 1.75f; w.VZ = nz / nl * 1.75f;
                w.X = Mathf.Lerp(w.X, tx - dx * 1.1f, k); w.Z = Mathf.Lerp(w.Z, tz - dz * 1.1f, k);
                return;
            }
            // a new lane: from just in front of the knot (the front faces the gun) through its middle
            AddHeap(new W { Kind = Lane, Key = key, X = tx - dx * 1.1f, Z = tz - dz * 1.1f, VX = dx * 1.75f, VZ = dz * 1.75f, R = .2f, Start = time, Hit = time, Amp = .22f * weight, Life = 9999f });
        }

        /// <summary>A pile slumping (shot down, or its wall gone) at (x, z): a sag in the middle and a ring spilling outward.</summary>
        public void AddCollapse(float x, float z, float radius, float amp, float time)
        {
            for (int i = 0; i < heapCount; i++)
            {
                ref var w = ref heap[i];
                if (w.Kind != Collapse || time - w.Start > 1.5f) continue;
                float ddx = Dx(w.X, x), ddz = z - w.Z;
                if (ddx * ddx + ddz * ddz < 1.4f * 1.4f) { w.Amp = Mathf.Max(w.Amp, amp); return; }
            }
            AddHeap(new W { Kind = Collapse, X = x, Z = z, R = Mathf.Max(.5f, radius), Start = time, Life = CollapseLife, Amp = Mathf.Clamp(amp, .3f, 1.4f) });
        }

        /// <summary>The ground heaving in a ring (the Worm about to surface) at (x, z), k 0..1 how near it is; refreshed per frame by key.</summary>
        public void SetHeave(int key, float x, float z, float radius, float k, float time)
        {
            for (int i = 0; i < heapCount; i++)
            {
                ref var w = ref heap[i];
                if (w.Kind != Heave || w.Key != key) continue;
                w.X = x; w.Z = z; w.R = radius; w.Amp = k; w.Hit = time;
                return;
            }
            AddHeap(new W { Kind = Heave, Key = key, X = x, Z = z, R = radius, Start = time, Hit = time, Amp = k, Life = 9999f });
        }

        /// <summary>Scorched slick (napalm, a flamer's cone, burnt ground) at (x, z): charred black, embers while fresh, then it fades.</summary>
        public void AddScorch(float x, float z, float radius, float time)
        {
            for (int i = 0; i < shadeCount; i++)
            {
                ref var w = ref shade[i];
                if (w.Kind != ShadeScorch) continue;
                float ddx = Dx(w.X, x), ddz = z - w.Z;
                if (ddx * ddx + ddz * ddz < w.R * w.R * .36f) { w.Hit = time; w.R = Mathf.Max(w.R, radius); return; }
            }
            AddShade(new W { Kind = ShadeScorch, X = x, Z = z, R = Mathf.Clamp(radius, .15f, 1.6f), Start = time, Hit = time, Life = ScorchLife, Amp = 1f });
        }

        /// <summary>A hit flash on the mass at (x, z): its colour says which weapon (FlashMg / FlashCannon / FlashFlame / FlashRifle).</summary>
        public void AddFlash(float x, float z, float radius, int colour, float time)
        {
            // a burst lands several times at once: one flash, made brighter
            for (int i = 0; i < shadeCount; i++)
            {
                ref var w = ref shade[i];
                if (w.Kind != ShadeFlash || w.Key != colour || time - w.Start > .08f) continue;
                float ddx = Dx(w.X, x), ddz = z - w.Z;
                if (ddx * ddx + ddz * ddz < .09f) { w.Amp = Mathf.Min(1.6f, w.Amp + .3f); return; }
            }
            AddShade(new W { Kind = ShadeFlash, Key = colour, X = x, Z = z, R = radius, Start = time, Life = FlashLife, Amp = 1f });
        }

        /// <summary>The scorches (x, z, radius, seconds since fire last touched it) into buf; returns how many.</summary>
        public int Scorches(float4[] buf, float time)
        {
            int n = 0;
            for (int i = 0; i < shadeCount && n < buf.Length; i++)
                if (shade[i].Kind == ShadeScorch) buf[n++] = new float4(shade[i].X, shade[i].Z, shade[i].R, time - shade[i].Hit);
            return n;
        }

        /// <summary>
        /// A field message landed: hexes whose pile fell sharply (shot down, or the structure it climbed is gone) collapse
        /// (at most three a message; a spot that collapsed within 2 s is skipped). onCollapse(x, z, amp): the caller's spill.
        /// </summary>
        public void ScanField(MireField f, float time, Action<float, float, float> onCollapse)
        {
            if (f == null || f.Pile == null) return;
            int found = 0;
            for (int i = 0; i < f.ActiveCount && found < 3; i++)
            {
                int t = f.Active[i];
                int prev = f.PrevPile[t], now = f.Pile[t];
                if (prev < 25 || prev - now < 12 || f.Burning(t)) continue;
                float x = HexMath.CenterX(t, f.W), z = HexMath.CenterZ(t, f.W);
                bool recent = false;
                for (int k = 0; k < heapCount; k++)
                {
                    if (heap[k].Kind != Collapse || time - heap[k].Start > 2f) continue;
                    float ddx = Dx(heap[k].X, x), ddz = z - heap[k].Z;
                    if (ddx * ddx + ddz * ddz < 2.2f * 2.2f) { recent = true; break; }
                }
                if (recent) continue;
                float amp = Mathf.Clamp((prev - now) / 30f, .45f, 1.3f);
                AddCollapse(x, z, 1.05f, amp, time);
                onCollapse?.Invoke(x, z, amp);
                found++;
            }
        }

        /// <summary>Per frame: retire what is over, pick the wounds nearest the view (focus fx, fz), set the shader globals and <see cref="Set"/>.</summary>
        public void Build(float time, float fx, float fz, float mapPeriod, bool mapWrap)
        {
            period = mapPeriod; wrap = mapWrap;
            // retire
            int keep = 0;
            for (int i = 0; i < heapCount; i++)
            {
                var w = heap[i];
                bool alive = w.Kind == Lane ? w.Amp > .01f : w.Kind == Heave ? time - w.Hit < .25f : time - w.Start < w.Life;
                if (w.Kind == Lane)
                {
                    // the lane fills back in once the gun stops (half a second's grace)
                    float idle = time - w.Hit;
                    if (idle > .7f) { w.Amp -= (idle > 2.5f ? .45f : .2f) * Time.deltaTime; alive = w.Amp > .01f; }
                }
                if (alive) heap[keep++] = w;
            }
            heapCount = keep;
            keep = 0;
            for (int i = 0; i < shadeCount; i++) if (time - shade[i].Hit < shade[i].Life || time - shade[i].Start < shade[i].Life) shade[keep++] = shade[i];
            shadeCount = keep;

            var s = new MireWoundSet { Period = mapPeriod, Wrap = mapWrap };
            int n = Nearest(heap, heapCount, fx, fz, MireWoundSet.Max, 26f);
            for (int j = 0; j < n; j++)
            {
                var w = heap[pick[j]];
                float k, amp;
                switch (w.Kind)
                {
                    case Crater: k = Mathf.Clamp01((time - w.Start) / w.Life); amp = 1f; break;
                    case Lane: k = 0f; amp = Mathf.SmoothStep(0f, 1f, Mathf.Clamp01(w.Amp)); break;
                    case Collapse: k = Mathf.Clamp01((time - w.Start) / w.Life); amp = w.Amp; break;
                    default: k = 0f; amp = Mathf.Clamp01(w.Amp); break;
                }
                float r = w.Kind == Lane ? w.R + .1f * amp : w.R;
                s.Set(j, new float4(w.X, w.Z, r, amp), new float4(w.Kind, k, w.VX, w.VZ));
            }
            s.N = n;
            Set = s;
            for (int j = 0; j < MireWoundSet.Max; j++) { var A = s.A(j); var B = s.B(j); ga[j] = new Vector4(A.x, A.y, A.z, A.w); gb[j] = new Vector4(B.x, B.y, B.z, B.w); }

            int m = Nearest(shade, shadeCount, fx, fz, ShadeMax, 30f);
            for (int j = 0; j < ShadeMax; j++)
            {
                if (j >= m) { sa[j] = Vector4.zero; sb[j] = Vector4.zero; continue; }
                var w = shade[pick[j]];
                if (w.Kind == ShadeScorch)
                {
                    // fades over its last third after the last fire on it; fresh (embers) for the first few seconds
                    float since = time - w.Hit;
                    float amp = 1f - Mathf.Clamp01((since - w.Life * .6f) / (w.Life * .4f));
                    float fresh = Mathf.Clamp01(1f - since / 5f);
                    sa[j] = new Vector4(w.X, w.Z, w.R, amp); sb[j] = new Vector4(ShadeScorch, fresh, 0, 0);
                }
                else
                {
                    float amp = w.Amp * (1f - Mathf.Clamp01((time - w.Start) / w.Life));
                    sa[j] = new Vector4(w.X, w.Z, w.R, amp); sb[j] = new Vector4(ShadeFlash, w.Key, 0, 0);
                }
            }
            SetGlobals(n, m);
        }

        static void SetGlobals(int heapN, int shadeN)
        {
            Shader.SetGlobalVectorArray(AId, ga);
            Shader.SetGlobalVectorArray(BId, gb);
            Shader.SetGlobalVectorArray(SAId, sa);
            Shader.SetGlobalVectorArray(SBId, sb);
            Shader.SetGlobalVector(NId, new Vector4(heapN, shadeN, 0, 0));
        }

        /// <summary>No wounds on the slick (another match, the bench, or the effects switched off).</summary>
        public static void ClearGlobals()
        {
            for (int j = 0; j < MireWoundSet.Max; j++) { ga[j] = Vector4.zero; gb[j] = Vector4.zero; }
            for (int j = 0; j < ShadeMax; j++) { sa[j] = Vector4.zero; sb[j] = Vector4.zero; }
            SetGlobals(0, 0);
        }

        /// <summary>Up to max entries of list nearest (fx, fz) within reach, into pick[0..n); returns n.</summary>
        int Nearest(W[] list, int count, float fx, float fz, int max, float reach)
        {
            int n = 0;
            for (int i = 0; i < count; i++)
            {
                float dx = Dx(fx, list[i].X), dz = list[i].Z - fz, d = dx * dx + dz * dz;
                if (d > reach * reach) continue;
                if (n < max) { pick[n] = i; pickD[n] = d; n++; continue; }
                int far = 0;
                for (int k = 1; k < n; k++) if (pickD[k] > pickD[far]) far = k;
                if (d < pickD[far]) { pick[far] = i; pickD[far] = d; }
            }
            return n;
        }
    }

    /// <summary>
    /// The heap wounds of one frame, Burst-safe (MireHeap.Surface; MireBodies' job): the C# twin of MireHeap.hlsl
    /// MireWoundOne. Per wound A = (x, z, radius (map units), strength 0..1), B = (kind, progress 0..1, vx, vz: a lane's
    /// direction times its length). Keep in step with the shader.
    /// </summary>
    public unsafe struct MireWoundSet
    {
        public const int Max = 16;
        public int N;
        public float Period;
        public bool Wrap;
        fixed float d[Max * 8];

        public float4 A(int i) { int o = i * 8; return new float4(d[o], d[o + 1], d[o + 2], d[o + 3]); }
        public float4 B(int i) { int o = i * 8 + 4; return new float4(d[o], d[o + 1], d[o + 2], d[o + 3]); }

        public void Set(int i, float4 a, float4 b)
        {
            if ((uint)i >= Max) return;
            int o = i * 8;
            d[o] = a.x; d[o + 1] = a.y; d[o + 2] = a.z; d[o + 3] = a.w;
            d[o + 4] = b.x; d[o + 5] = b.y; d[o + 6] = b.z; d[o + 7] = b.w;
        }

        float Dx(float x0, float x1)
        {
            float v = x1 - x0;
            if (Wrap && Period > 0f) v -= Period * math.round(v / Period);
            return v;
        }

        /// <summary>Metres of heap the wounds add at map point m (negative: none; the hole is in fusedMul, 0 = no slick).</summary>
        public float Heap(float2 m, ref float fusedMul)
        {
            float lift = 0f;
            for (int i = 0; i < Max && i < N; i++) lift += One(A(i), B(i), m, ref fusedMul);
            return lift;
        }

        float One(float4 A, float4 B, float2 m, ref float fusedMul)
        {
            var p = new float2(Dx(A.x, m.x), m.y - A.y);
            float r = math.max(A.z, 1e-3f), s = A.w, kind = B.x, k = B.y;
            if (kind < .5f)
            {
                // crater: the hole opens at once, holds, then the slick closes in from the rim; bodies piled on the rim
                float dd = math.length(p) / r;
                if (dd > 2.2f) return 0f;
                float h = math.smoothstep(0f, .05f, k) * (1f - math.smoothstep(.3f, 1f, k));
                if (h > .01f) fusedMul *= math.smoothstep(.55f, 1.02f, dd / h);
                float rim = (dd - h * 1.02f - .18f) / .3f;
                return s * (2.6f * (1f - k) + .5f) * math.exp(-rim * rim) * math.smoothstep(0f, .04f, k);
            }
            if (kind < 1.5f)
            {
                // lane: a channel along (vx, vz) from A, half as wide as r, banks of bodies stacked either side
                float L = math.max(math.length(B.zw), 1e-3f);
                float2 dir = B.zw / L;
                float along = math.dot(p, dir);
                if (along < -.4f || along > L + .4f) return 0f;
                float w = math.abs(p.x * dir.y - p.y * dir.x) / r;
                if (w > 2.4f) return 0f;
                float taper = math.saturate(math.min(along + .15f, L - along) / .45f);
                fusedMul *= 1f - s * taper * (1f - math.smoothstep(.45f, 1f, w));
                float bank = (w - 1.3f) / .38f;
                return s * taper * 2.4f * math.exp(-bank * bank);
            }
            if (kind < 2.5f)
            {
                // collapse: the middle sags and a ring of bodies spills outward
                float dd = math.length(p) / r;
                if (dd > 2.6f) return 0f;
                float ring = (dd - (.3f + 1.2f * k)) / .32f;
                float sag = math.sin(math.PI * math.min(k * 1.7f, 1f)) * math.exp(-dd * dd / .3f);
                return s * ((1f - k) * 3.4f * math.exp(-ring * ring) - 3f * sag);
            }
            {
                // heave: the ground (and the slick on it) lifting in a broken ring
                float dd = math.length(p) / r;
                if (dd > 1.8f) return 0f;
                float ring = (dd - .72f) / .24f;
                float broken = .65f + .35f * math.sin(math.atan2(p.y, p.x) * 9f + r * 31f);
                return s * 3.2f * math.exp(-ring * ring) * broken;
            }
        }

        /// <summary>
        /// Where a body at map point m is pushed (map units) out of the holes and channels it stands in; edge 0..1: how much it
        /// was pushed (it lands on the rim or the bank, stacked over the others there).
        /// </summary>
        public float2 Push(float2 m, out float edge)
        {
            edge = 0f;
            float2 push = float2.zero;
            for (int i = 0; i < Max && i < N; i++)
            {
                float4 A = this.A(i), B = this.B(i);
                float kind = B.x;
                if (kind > 1.5f) continue;
                var p = new float2(Dx(A.x, m.x), m.y - A.y);
                float r = math.max(A.z, 1e-3f), s = A.w;
                if (kind < .5f)
                {
                    float k = B.y;
                    float h = math.smoothstep(0f, .05f, k) * (1f - math.smoothstep(.3f, 1f, k));
                    float dd = math.length(p) / r;
                    if (h < .02f || dd > h * 1.15f) continue;
                    float2 o = dd > 1e-3f ? p / (dd * r) : new float2(1f, 0f);
                    push += o * (h * 1.15f - dd) * r;
                    edge = math.max(edge, 1f - dd / (h * 1.15f));
                }
                else
                {
                    float L = math.max(math.length(B.zw), 1e-3f);
                    float2 dir = B.zw / L;
                    float along = math.dot(p, dir);
                    if (along < -.2f || along > L + .2f) continue;
                    float side = p.x * dir.y - p.y * dir.x;
                    float w = math.abs(side) / r;
                    float want = 1.15f * s;
                    if (w > want) continue;
                    float2 nrm = new float2(dir.y, -dir.x) * (side >= 0f ? 1f : -1f);
                    push += nrm * (want - w) * r;
                    edge = math.max(edge, s * (1f - w / math.max(want, 1e-3f)));
                }
            }
            return push;
        }
    }
}
