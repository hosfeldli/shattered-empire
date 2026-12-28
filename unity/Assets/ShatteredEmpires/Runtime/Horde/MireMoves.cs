using System.Collections.Generic;
using Unity.Mathematics;
using UnityEngine;

namespace SE.Runtime.Horde
{
    /// <summary>
    /// The Mire's moves on the client (miremoves 2026-12-22; server mireMoves.js, docs/blight/DESIGN.md §10): flank
    /// surges, breach piles, tendril lunges and tar volleys, each telegraphed before it hurts. The horde block's 'mv'
    /// lists the live ones (HordeState.Moves); this class turns them into the shader's move globals (SE/MireSlick through
    /// MireHeap.hlsl MireMoveLift: the slick ripples and leans, the mound rises and writhes, the bulge stretches, the pile
    /// coils) and the same set for the CPU heap (MireHeap.Moves: the creatures stand on the lifted surface). The ground
    /// markers are drawn by HordeTelegraphs.Moves, the minimap's by HordeMinimap; the sounds and effects come from the
    /// 'mmove' events (GameBootstrap.Horde.cs). Fixed arrays: nothing is allocated per frame.
    /// </summary>
    public static class MireMoves
    {
        /// <summary>One live move as the server sent it ([id, kind, phase, s x10, length x10, sx, sz, x, z, cx, cz, progress %]).</summary>
        public struct Info
        {
            public int Id, Kind, Phase;
            public float Elapsed, Length, SX, SZ, X, Z, CX, CZ, Progress, At;
        }

        public const int Flank = 0, Breach = 1, Lunge = 2, Volley = 3;
        public const int Tell = 0, Acting = 1, After = 2;
        public const int Max = 4;
        /// <summary>The banner, the subtitle (the counter) and the tag of each kind's first appearance (HordeHud.Announce).</summary>
        public static readonly string[] Titles = { "FLANK SURGE", "BREACH PILE", "TENDRIL LUNGE", "TAR VOLLEY" };
        public static readonly string[] Counters =
        {
            SE.Runtime.UI.ModeNames.Enemy + " is swinging round to your weakest side. Keep a mobile reserve and defend every approach.",
            "It is piling up against your line to climb over it. Shell or burn the mound before it crests.",
            "The slick lashes out at exposed guns and support units. Screen them with infantry; fire at the bulge.",
            "A tall pile is coiling to fling tar over your walls. Put artillery on the piles.",
        };

        static readonly int AId = Shader.PropertyToID("_MireMoveA"), BId = Shader.PropertyToID("_MireMoveB"), NId = Shader.PropertyToID("_MireMoveN");
        static readonly Vector4[] a = new Vector4[Max], b = new Vector4[Max];

        /// <summary>How far a move is through its phase (0..1) at <paramref name="time"/> (the server's seconds, extrapolated).</summary>
        public static float K(in Info m, float time) => Mathf.Clamp01((m.Elapsed + time - m.At) / Mathf.Max(.1f, m.Length));

        /// <summary>The moves as the heap sees them this frame (at most <see cref="Max"/>; a stale list, more than 3 s old, is none).</summary>
        public static MireMoveSet Build(List<Info> moves, float time, float period, bool wrap)
        {
            var s = new MireMoveSet { Period = period, Wrap = wrap };
            if (moves == null) return s;
            for (int i = 0; i < moves.Count && s.N < Max; i++)
            {
                var m = moves[i];
                if (time - m.At > 3f) continue;
                var A = new float4(m.SX, m.SZ, m.X, m.Z);
                var B = new float4(m.Kind, m.Phase, K(m, time), Mathf.Clamp01(m.Progress));
                s.Set(s.N++, A, B);
            }
            return s;
        }

        /// <summary>Metres of lift the set puts on the heap at map point (x, z) (tests, tools; MireMoveSet.Lift).</summary>
        public static float LiftAt(in MireMoveSet s, float x, float z, float t, out float boost)
        {
            boost = 0f;
            return s.N > 0 ? s.Lift(new float2(x, z), t, ref boost) : 0f;
        }

        /// <summary>The set into SE/MireSlick's globals (MireHeap.hlsl _MireMoveA / _MireMoveB / _MireMoveN).</summary>
        public static void SetGlobals(in MireMoveSet s)
        {
            for (int i = 0; i < Max; i++) { var A = s.A(i); var B = s.B(i); a[i] = new Vector4(A.x, A.y, A.z, A.w); b[i] = new Vector4(B.x, B.y, B.z, B.w); }
            Shader.SetGlobalVectorArray(AId, a);
            Shader.SetGlobalVectorArray(BId, b);
            Shader.SetGlobalFloat(NId, s.N);
        }
    }

    /// <summary>
    /// Up to four live moves for the heap (Burst-safe; MireHeap.Surface). <see cref="Lift"/> is the C# twin of
    /// MireHeap.hlsl MireMoveOne: metres of lift at a map point and how fused the move makes bare ground. Keep in step.
    /// </summary>
    public struct MireMoveSet
    {
        public int N;
        public float Period;
        public bool Wrap;
        public float4 A0, A1, A2, A3, B0, B1, B2, B3;

        public float4 A(int i) => i == 0 ? A0 : i == 1 ? A1 : i == 2 ? A2 : A3;
        public float4 B(int i) => i == 0 ? B0 : i == 1 ? B1 : i == 2 ? B2 : B3;

        public void Set(int i, float4 a, float4 b)
        {
            switch (i)
            {
                case 0: A0 = a; B0 = b; break;
                case 1: A1 = a; B1 = b; break;
                case 2: A2 = a; B2 = b; break;
                default: A3 = a; B3 = b; break;
            }
        }

        float Dx(float x0, float x1)
        {
            float d = x1 - x0;
            if (Wrap && Period > 0f) d -= Period * math.round(d / Period);
            return d;
        }

        /// <summary>Metres of lift at map point m (all live moves); boost: how fused they make bare ground.</summary>
        public float Lift(float2 m, float t, ref float boost)
        {
            float lift = 0f;
            for (int i = 0; i < 4 && i < N; i++) lift += One(A(i), B(i), m, t, ref boost);
            return lift;
        }

        float One(float4 A, float4 B, float2 m, float t, ref float boost)
        {
            float kind = B.x, ph = B.y, k = math.saturate(B.z), prog = math.saturate(B.w);
            var p = new float2(Dx(A.x, m.x), m.y - A.y);
            var st = new float2(Dx(A.x, A.z), A.w - A.y);
            float L = math.max(math.length(st), 1e-3f);
            float2 d = st / L;
            if (kind < .5f)
            {
                float f = math.exp(-math.dot(p, p) / 90f);
                float a = ph < .5f ? math.smoothstep(0f, 1f, k) : 1f - .55f * k;
                float along = math.dot(p, d);
                float wave = math.sin(along * 2.4f - t * 7.5f) * .5f + .5f;
                return a * f * (1.8f * wave + 1.5f * math.clamp(along / 6f, -1f, 1f));
            }
            if (kind < 1.5f)
            {
                float r = math.length(p);
                if (ph < 1.5f)
                {
                    float g = math.exp(-r * r / 3.2f);
                    float writhe = .65f + .35f * math.sin(math.atan2(p.y, p.x) * 3f + t * 5.5f + r * 2f);
                    float grow = ph < .5f ? k * .5f : .5f + .5f * prog;
                    return g * (2f + 6f * grow) * writhe;
                }
                float s = math.dot(p, d), w = p.x * d.y - p.y * d.x;
                float ds = s - k * (L + 2f);
                return 3.5f * math.exp(-ds * ds / 1.5f) * math.exp(-w * w / 4f) * (1f - k);
            }
            if (kind < 2.5f)
            {
                float s = math.clamp(math.dot(p, d), 0f, L);
                float2 e = p - d * s;
                float w2 = math.dot(e, e);
                if (ph < .5f)
                {
                    float reach = L * .45f * math.smoothstep(0f, 1f, k);
                    float sr = math.clamp(math.dot(p, d), 0f, reach);
                    float2 q = p - d * sr;
                    return math.exp(-math.dot(q, q) / .5f) * (1.5f + 3f * k) * (.85f + .15f * math.sin(t * 14f));
                }
                float head = math.saturate(k * 2.2f) * L;
                float arm = (s <= head ? 1f : 0f) * math.exp(-w2 / .08f);
                boost = math.max(boost, arm * (1f - math.saturate(k * 1.6f - .6f)));
                float dh = s - head;
                return arm * 1.2f + math.exp(-(dh * dh + w2) / .35f) * 3.5f * (1f - k);
            }
            {
                float r = math.length(p);
                float g = math.exp(-r * r / 1.4f);
                if (ph < .5f) return g * k * (2.5f + 1.8f * math.sin(math.atan2(p.y, p.x) * 3f + t * 9f));
                return -2f * g * (1f - k);
            }
        }
    }
}
