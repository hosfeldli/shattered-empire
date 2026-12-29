using System;
using Newtonsoft.Json.Linq;
using SE.Core.Protocol;
using SE.Core.World;
using UnityEngine;

namespace SE.Runtime.Horde
{
    /// <summary>
    /// The Mire's density field as the server sends it (server/sim/mire.js mireWire; R7 R8 R21 R56): per hex the creatures
    /// standing in it (quantised: q 0..255, creatures = (q / 255)^2 x cap x layers), a meta byte (bits 0-2 the flow
    /// direction 0-5 or 6 holding; 3 burning ground: no fusing; 4 on a structure: climbing it; 5 a trench filling) and the
    /// pile height above the ground (decimetres). Deltas arrive at 2.5 Hz ('mf'), a keyframe every 4 s and on joining
    /// ('mk'); a delta is applied only on top of the sequence before it, else the field waits for the next keyframe.
    ///
    /// The client keeps the previous and the current target and blends between them over the send interval (CPU arrays for
    /// the bodies, two RGBA32 textures for the slick: r mass, g pile, b meta), so the mass flows instead of stepping.
    /// Everything is sized once per map (no per-frame allocation); the textures are uploaded only when a message lands.
    /// </summary>
    public sealed class MireField
    {
        public const int WireVersion = 1;
        /// <summary>Creatures in a hex at which the bodies fuse into the slick; one layer; layers at most; a swallowed vehicle.</summary>
        public float Fuse = 40f, Cap = 240f, Layers = 10f, Swallow = 120f;
        public int W, H, N;
        public float Period;
        public bool Wrap;
        public byte[] Q, Meta, Pile, PrevQ, PrevPile;
        /// <summary>Hexes with mass now or at the previous target (drawn, fading out), in tile order.</summary>
        public int[] Active;
        public int ActiveCount;
        /// <summary>Bumped when a message changed the field (the surface rebuilds its chunk occupancy).</summary>
        public int Revision;
        public float AppliedAt = -100f, Interval = .4f;
        public Texture2D PrevTex, NextTex;
        public float Total;
        byte[] pixels, prevPixels, buf = new byte[1 << 16];
        int seq = -1;
        bool synced;

        static readonly int PrevId = Shader.PropertyToID("_MirePrev"), NextId = Shader.PropertyToID("_MireNext"), BlendId = Shader.PropertyToID("_MireBlend");
        static readonly int GridId = Shader.PropertyToID("_MireGrid"), ParamsId = Shader.PropertyToID("_MireParams");

        public bool HasMass => ActiveCount > 0;

        public void Ensure(HexGrid g)
        {
            if (g == null || (Q != null && g.W == W && g.H == H)) return;
            W = g.W; H = g.H; N = g.N; Period = g.Period; Wrap = g.Wrap;
            Q = new byte[N]; Meta = new byte[N]; Pile = new byte[N]; PrevQ = new byte[N]; PrevPile = new byte[N];
            Active = new int[N]; ActiveCount = 0;
            pixels = new byte[N * 4]; prevPixels = new byte[N * 4];
            Release();
            PrevTex = MakeTex("Mire field (previous)");
            NextTex = MakeTex("Mire field (next)");
            synced = false; seq = -1; Revision++;
        }

        Texture2D MakeTex(string name)
        {
            var t = new Texture2D(W, H, TextureFormat.RGBA32, false, true)
            {
                name = name, filterMode = FilterMode.Point, wrapModeU = Wrap ? TextureWrapMode.Repeat : TextureWrapMode.Clamp, wrapModeV = TextureWrapMode.Clamp,
                hideFlags = HideFlags.DontSave,
            };
            t.SetPixelData(pixels, 0);
            t.Apply(false, false);
            return t;
        }

        public void Release()
        {
            if (PrevTex != null) UnityEngine.Object.Destroy(PrevTex);
            if (NextTex != null) UnityEngine.Object.Destroy(NextTex);
            PrevTex = NextTex = null;
        }

        public void Clear()
        {
            if (Q == null) return;
            Array.Clear(Q, 0, N); Array.Clear(Meta, 0, N); Array.Clear(Pile, 0, N); Array.Clear(PrevQ, 0, N); Array.Clear(PrevPile, 0, N);
            Array.Clear(pixels, 0, pixels.Length); Array.Clear(prevPixels, 0, prevPixels.Length);
            ActiveCount = 0; Total = 0; synced = false; seq = -1; Revision++;
            Upload();
        }

        /// <summary>The 'mfc' constants (server mireConstants: fuse, cap, layers, swallow, wire version).</summary>
        public void ApplyConstants(JArray c)
        {
            if (c == null || c.Count < 4) return;
            Fuse = ProtocolDecoder.Float(c[0]); Cap = ProtocolDecoder.Float(c[1]); Layers = ProtocolDecoder.Float(c[2]); Swallow = ProtocolDecoder.Float(c[3]);
            if (Fuse <= 0) Fuse = 40f; if (Cap <= 0) Cap = 240f; if (Layers <= 0) Layers = 10f;
        }

        /// <summary>One snapshot's field parts: the keyframe first (a viewer that joined), then the delta.</summary>
        public void Apply(string key, string delta, float time)
        {
            if (Q == null || (key == null && delta == null)) return;
            Begin(time);
            bool changed = false;
            if (key != null) changed |= Decode(key);
            if (delta != null) changed |= Decode(delta);
            if (changed) Finish();
        }

        /// <summary>A new target: what was the target becomes the previous one (the blend restarts).</summary>
        void Begin(float time)
        {
            Buffer.BlockCopy(Q, 0, PrevQ, 0, N);
            Buffer.BlockCopy(Pile, 0, PrevPile, 0, N);
            Buffer.BlockCopy(pixels, 0, prevPixels, 0, pixels.Length);
            float gap = time - AppliedAt;
            Interval = Mathf.Clamp(gap, .2f, .8f);
            AppliedAt = time;
        }

        bool Decode(string b64)
        {
            int need = b64.Length * 3 / 4 + 4;
            if (buf.Length < need) buf = new byte[Mathf.NextPowerOfTwo(need)];
            if (!Convert.TryFromBase64String(b64, buf, out int len) || len < 9) return false;
            if (buf[0] != WireVersion) return false;
            bool key = (buf[1] & 1) != 0;
            int s = buf[2] | buf[3] << 8, w = buf[4] | buf[5] << 8, count = buf[6] | buf[7] << 8 | buf[8] << 16;
            if (w != W) return false;
            if (!key)
            {
                if (synced && s == seq) return false;                       // already in the keyframe of this snapshot
                if (!synced || s != ((seq + 1) & 0xffff)) { synced = false; return false; }   // a gap: wait for a keyframe
            }
            else
            {
                Array.Clear(Q, 0, N); Array.Clear(Meta, 0, N); Array.Clear(Pile, 0, N);
                for (int i = 0; i < pixels.Length; i += 4) { pixels[i] = 0; pixels[i + 1] = 0; pixels[i + 2] = 0; }
            }
            int p = 9, t = -1;
            for (int i = 0; i < count && p < len; i++)
            {
                int v = 0, shift = 0;
                while (p < len) { byte b = buf[p++]; v |= (b & 127) << shift; if (b < 128) break; shift += 7; }
                t = t < 0 ? v : t + 1 + v;
                if (p + 3 > len || (uint)t >= (uint)N) break;
                byte q = buf[p], m = buf[p + 1], h = buf[p + 2];
                p += 3;
                Q[t] = q; Meta[t] = q > 0 ? m : (byte)0; Pile[t] = q > 0 ? h : (byte)0;
                int o = t * 4;
                pixels[o] = q; pixels[o + 1] = Pile[t]; pixels[o + 2] = Meta[t]; pixels[o + 3] = 255;
            }
            seq = s; synced = true;
            return true;
        }

        void Finish()
        {
            ActiveCount = 0;
            float total = 0f, k = Cap * Layers / (255f * 255f);
            for (int t = 0; t < N; t++)
            {
                if ((Q[t] | PrevQ[t]) == 0) continue;
                Active[ActiveCount++] = t;
                total += Q[t] * Q[t] * k;
            }
            Total = total;
            Revision++;
            Upload();
        }

        void Upload()
        {
            if (PrevTex == null || NextTex == null) return;
            PrevTex.SetPixelData(prevPixels, 0); PrevTex.Apply(false, false);
            NextTex.SetPixelData(pixels, 0); NextTex.Apply(false, false);
        }

        /// <summary>The blend between the previous and the current target (0..1).</summary>
        public float Blend(float time) => Mathf.Clamp01((time - AppliedAt) / (SE.Runtime.PerfFlags.OffMireAlign || MireHeap.Film ? Interval : Mathf.Min(Interval, BlendWindow)));   // fb/tidemass: the film under the crowd eases over the whole interval
        /// <summary>blightfx (2026-12-22, the user: the drawn Mire did not match where it was): the slick reaches a new message
        /// within this many seconds instead of over the whole send interval (it trailed the bodies, which take the newest
        /// counts at once, and the server, by up to 0.8 s).</summary>
        public const float BlendWindow = .22f;

        public float CreaturesOf(byte q) => q * q * (Cap * Layers / (255f * 255f));

        /// <summary>Creatures in hex t now (blended).</summary>
        public float Mass(int t, float blend) => Mathf.Lerp(CreaturesOf(PrevQ[t]), CreaturesOf(Q[t]), blend);

        /// <summary>Pile height above the ground at hex t now, in metres (blended).</summary>
        public float PileMetres(int t, float blend) => Mathf.Lerp(PrevPile[t], Pile[t], blend) * .1f;

        /// <summary>The flow direction at hex t (0-5, the server's NB order), or 6 holding.</summary>
        public int Dir(int t) { int d = Meta[t] & 7; return d > 6 ? 6 : d; }
        public bool Burning(int t) => (Meta[t] & 8) != 0;
        public bool Climbing(int t) => (Meta[t] & 16) != 0;
        public bool Trench(int t) => (Meta[t] & 32) != 0;
        /// <summary>2026-12-19: tar at a fire line (meta bit 7: a burning neighbour, server mire.js mireWire).</summary>
        public bool Scorched(int t) => (Meta[t] & 128) != 0;

        /// <summary>The shader globals for the slick and the bodies (once a frame).</summary>
        public void SetGlobals(float time)
        {
            if (NextTex == null) return;
            Shader.SetGlobalTexture(PrevId, PrevTex);
            Shader.SetGlobalTexture(NextId, NextTex);
            Shader.SetGlobalFloat(BlendId, Blend(time));
            Shader.SetGlobalVector(GridId, new Vector4(W, H, Period, Wrap ? 1f : 0f));
            Shader.SetGlobalVector(ParamsId, new Vector4(Fuse, Cap * Layers, time, Cap));
        }

        /// <summary>
        /// HordeBench (GameBootstrap.HordeBench.cs): a synthetic field, as if the server had sent it. mass[t] creatures,
        /// dir[t] the flow (6 holding), pileDm[t] the pile in decimetres; the previous target becomes what was shown.
        /// </summary>
        public void Inject(float[] mass, byte[] dir, byte[] pileDm, float time)
        {
            if (Q == null) return;
            Begin(time);
            float max = Cap * Layers;
            for (int t = 0; t < N; t++)
            {
                float m = mass[t];
                byte q = m < .25f ? (byte)0 : (byte)Mathf.Clamp(Mathf.RoundToInt(255f * Mathf.Sqrt(m / max)), 1, 255);
                Q[t] = q; Meta[t] = q > 0 ? dir[t] : (byte)0; Pile[t] = q > 0 ? pileDm[t] : (byte)0;
                int o = t * 4;
                pixels[o] = q; pixels[o + 1] = Pile[t]; pixels[o + 2] = Meta[t]; pixels[o + 3] = 255;
            }
            synced = false;
            Finish();
        }
    }
}
