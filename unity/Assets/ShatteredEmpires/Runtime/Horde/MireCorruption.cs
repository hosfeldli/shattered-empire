using System.Collections.Generic;
using UnityEngine;

namespace SE.Runtime.Horde
{
    /// <summary>
    /// Corruption of the land (blightatmo 2026-12-22, Round 3 "Blight look"): ground and trees under long-held slick turn
    /// grey and dead, and recover slowly once the Mire has gone. Client-side presentation of the Mire's field (MireField):
    /// per hex a value 0..1 that rises while the fused mass sits on the hex (full in about <see cref="RiseSeconds"/> under a
    /// thick slick, slower under a thin one) and falls by <see cref="RecoverSeconds"/> once the hex is clear.
    /// <para>The shaders read one global R8 texture, <c>_SE_BlightTex</c> (one texel per hex, the map UV every per-hex
    /// texture uses: SECommon SE_MapUV), switched on by <c>_SE_BlightParams.x</c> (1 while a Blight match draws it, 0 in every
    /// other match, so the shaders skip it). Terrain.shader tints the ground toward grey dead earth with a ragged noise
    /// edge (SE_Corruption); InstancedLit greys the foliage of trees standing on a corrupted hex (read once per tree at its
    /// root, SE_CorruptionOwn, carried in fireI.r). No new sampler: the terrain borrows the ground texture's, the trees the
    /// fire texture's.</para>
    /// <para>Cost: only the hexes with mass or corruption are walked, four times a second; the texture (a few tens of KB)
    /// is re-sent only then and only when something changed. Nothing is allocated per frame.</para>
    /// </summary>
    public sealed class MireCorruption : System.IDisposable
    {
        /// <summary>Seconds of thick slick that turn a hex fully dead; seconds a fully dead hex takes to recover once clear.</summary>
        public const float RiseSeconds = 45f, RecoverSeconds = 150f;
        /// <summary>The mass (as a share of the fuse level) a hex needs before it starts to corrupt; under which it recovers.</summary>
        public const float Onset = .5f, ClearAt = .25f;
        const float Tick = .25f;
        static readonly int TexId = Shader.PropertyToID("_SE_BlightTex"), ParamsId = Shader.PropertyToID("_SE_BlightParams");

        Texture2D tex;
        byte[] px = new byte[0];
        float[] level = new float[0];
        bool[] listed = new bool[0];
        readonly List<int> live = new List<int>();
        int w, h;
        float clock;
        bool dirty, on;

        /// <summary>Hexes corrupted now (read only; tests and captures).</summary>
        public int Count => live.Count;
        /// <summary>fb/tidemass (2026-12-29): the crowd tide: a hex the mass holds stays its own colour (the creatures carry the
        /// mass); the grey shows, fainter (<c>_SE_BlightParams.y</c>), only on ground the tide has left, as it recovers.</summary>
        public bool AfterOnly;
        public const float AfterStrength = .55f;
        /// <summary>Corruption 0..1 of hex t.</summary>
        public float At(int t) => t >= 0 && t < level.Length ? level[t] : 0f;

        /// <summary>blightmaps (2026-12-29): the Tide's wilds of a generated Blight world (server defs.BLIGHT_WILDS,
        /// blightMaps.blightWilds): a standing grey under the land beyond the heartland's wall, one byte per hex (0..255), laid
        /// under the Mire's own corruption (the texture shows the larger). Null: none. Applied at the next update.</summary>
        byte[] floor;
        bool floorDone;
        public void SetFloor(byte[] perHex) { floor = perHex; floorDone = false; }
        byte Floor(int t) => floor != null && t < floor.Length ? floor[t] : (byte)0;

        void Ensure(MireField f)
        {
            if (tex != null && f.W == w && f.H == h) return;
            Release();
            w = f.W; h = f.H;
            px = new byte[f.N]; level = new float[f.N]; listed = new bool[f.N]; live.Clear();
            tex = new Texture2D(w, h, TextureFormat.R8, false, true)
            {
                name = "SE Mire corruption", filterMode = FilterMode.Bilinear, hideFlags = HideFlags.DontSave,
                wrapModeU = f.Wrap ? TextureWrapMode.Repeat : TextureWrapMode.Clamp, wrapModeV = TextureWrapMode.Clamp,
            };
            tex.SetPixelData(px, 0);
            tex.Apply(false, false);
        }

        /// <summary>
        /// Per frame in a Mire match (GameBootstrap.PresentMire): grows the corruption under the mass, heals what was left,
        /// and keeps the globals set. <paramref name="enabled"/> false (PerfFlags.OffCorruption) switches the look off.
        /// </summary>
        public void Update(MireField f, float dt, bool enabled)
        {
            // (blightmaps: the wilds' floor needs only the grid, so it shows from the start, before the field's first data)
            if (f == null || f.Q == null && (floor == null || f.N <= 0)) return;
            if (!enabled) { if (on) { on = false; Shader.SetGlobalVector(ParamsId, Vector4.zero); } return; }
            Ensure(f);
            if (!floorDone && floor != null && floor.Length == f.N)
            {
                floorDone = true;
                for (int t = 0; t < f.N; t++) if (floor[t] > px[t]) { px[t] = floor[t]; dirty = true; }
                if (dirty) { dirty = false; tex.SetPixelData(px, 0); tex.Apply(false, false); }
            }
            clock += dt;
            if (clock >= Tick && f.Q != null)
            {
                float step = clock;
                clock = 0f;
                float fuse = Mathf.Max(1f, f.Fuse), rise = step / RiseSeconds, heal = step / RecoverSeconds;
                // the mass: hexes it holds now start to die (or keep dying)
                for (int i = 0; i < f.ActiveCount; i++)
                {
                    int t = f.Active[i];
                    float m = f.CreaturesOf(f.Q[t]) / fuse;
                    if (m < Onset) continue;
                    float k = Mathf.Clamp01((m - Onset) / 2f) * .8f + .2f;   // a thick slick kills faster than a thin one
                    if (level[t] >= 1f) continue;
                    level[t] = Mathf.Min(1f, level[t] + rise * k);
                    if (!listed[t]) { listed[t] = true; live.Add(t); }
                    byte held = AfterOnly ? Floor(t) : (byte)Mathf.Max(Floor(t), level[t] * 255f);
                    if (held != px[t]) { px[t] = held; dirty = true; }
                }
                // the corrupted hexes the mass has left recover slowly
                for (int k = live.Count - 1; k >= 0; k--)
                {
                    int t = live[k];
                    if (f.CreaturesOf(f.Q[t]) >= fuse * ClearAt) continue;
                    level[t] = Mathf.Max(0f, level[t] - heal);
                    byte b = (byte)Mathf.Max(Floor(t), level[t] * (floor != null && AfterOnly ? 255f * AfterStrength : 255f));
                    if (b != px[t]) { px[t] = b; dirty = true; }
                    if (level[t] <= 0f) { listed[t] = false; live[k] = live[live.Count - 1]; live.RemoveAt(live.Count - 1); }
                }
                if (dirty) { dirty = false; tex.SetPixelData(px, 0); tex.Apply(false, false); }
            }
            Shader.SetGlobalTexture(TexId, tex);
            // (with the wilds the after-tide grey is scaled into the texture instead, so the wilds draw at full strength)
            Shader.SetGlobalVector(ParamsId, new Vector4(live.Count > 0 || floorDone ? 1f : 0f, AfterOnly && floor == null ? AfterStrength : 1f, 0f, 0f));
            on = true;
        }

        /// <summary>A new match (or none): the land is clean again and the shaders stop reading the texture.</summary>
        public void Clear()
        {
            System.Array.Clear(level, 0, level.Length); System.Array.Clear(px, 0, px.Length); System.Array.Clear(listed, 0, listed.Length);
            live.Clear(); clock = 0f; dirty = false; floor = null; floorDone = false;
            if (tex != null) { tex.SetPixelData(px, 0); tex.Apply(false, false); }
            Shader.SetGlobalVector(ParamsId, Vector4.zero);
            on = false;
        }

        /// <summary>Captures (-fb-shots): runs time forward on the corruption, as if the field had held for this long.</summary>
        public void Age(MireField f, float seconds)
        {
            for (float s = 0; s < seconds; s += Tick) { clock = Tick; Update(f, 0f, true); }
        }

        void Release()
        {
            if (tex != null) { if (Application.isPlaying) Object.Destroy(tex); else Object.DestroyImmediate(tex); }
            tex = null;
        }

        public void Dispose() { Clear(); Release(); }
    }
}
