using System.Runtime.InteropServices;
using Unity.Mathematics;
using UnityEngine;
using UnityEngine.Rendering;

namespace SE.Runtime.Effects
{
    /// <summary>
    /// Battle-damage mask (world round 3, 2026-12-12): one map-wide render texture (R churned earth, G scorch) that
    /// craters, blasts, scorches and vehicle tracks stamp into on the GPU. Overlapping damage adds up, so a shelled field
    /// becomes one continuous stretch of churned, scorched ground in Terrain.shader instead of a pile of crater decals.
    /// Stamps are queued by the effect calls and drawn once a frame in one procedural draw (no per-stamp objects); the
    /// mask heals linearly, by one 8-bit step every HealStep seconds of game time (full churn fades in about 6 minutes).
    /// Client-only: no server data, no traffic.
    /// </summary>
    public sealed partial class EffectsRenderer
    {
        [StructLayout(LayoutKind.Sequential)]
        struct DamageStamp
        {
            public float4 Rect;    // uv centre, uv radius (x, y)
            public float4 Amount;  // churn, scorch, seed, unused
        }

        const int MaxStampsPerFrame = 512;
        const float HealStep = 1.5f * RecoveryScale;   // R52: the battle-damage mask heals 8x slower (full churn ~48 min)
        static readonly int DamageTexId = Shader.PropertyToID("_SE_DamageTex");
        static readonly int DamageOnId = Shader.PropertyToID("_SE_DamageOn");
        static readonly int StampsId = Shader.PropertyToID("_SE_Stamps");
        static readonly int FogParamsId = Shader.PropertyToID("_SE_FogParams");

        RenderTexture damageTex;
        Material damageMaterial;
        GraphicsBuffer stampBuffer;
        CommandBuffer damageCmd;
        readonly DamageStamp[] stamps = new DamageStamp[MaxStampsPerFrame];
        int stampCount;
        float healClock;
        bool damageCleared, damageWrap = true, damageFailed;
        float damagePeriod, damageDepth;

        /// <summary>Adds damage around a map point: churn and scorch 0..1 (added up, saturating), radius in map units.</summary>
        void StampDamage(float3 p, float radius, float churn, float scorch)
        {
            if (damageFailed || damagePeriod <= 0f || damageDepth <= 0f || stampCount >= MaxStampsPerFrame - 1) return;
            float u = p.x / damagePeriod, v = p.z / damageDepth;
            if (damageWrap) u -= math.floor(u);
            else if (u < -.05f || u > 1.05f) return;
            if (v < -.05f || v > 1.05f) return;
            var rect = new float4(u, v, radius / damagePeriod, radius / damageDepth);
            var amount = new float4(churn, scorch, R() * 100f, 0);
            stamps[stampCount++] = new DamageStamp { Rect = rect, Amount = amount };
            // a stamp across the seam of a wrapping map is drawn on both sides
            if (damageWrap && (u < rect.z || u > 1f - rect.z))
                stamps[stampCount++] = new DamageStamp { Rect = new float4(u < .5f ? u + 1f : u - 1f, v, rect.z, rect.w), Amount = amount };
        }

        bool EnsureDamage()
        {
            if (damageFailed) return false;
            var fog = Shader.GetGlobalVector(FogParamsId);
            if (fog.x <= 0f || fog.y <= 0f) return false;
            float period = 1f / fog.x, depth = 1f / fog.y;
            int w = Mathf.Clamp(Mathf.RoundToInt(period * 6f), 128, 2048), h = Mathf.Clamp(Mathf.RoundToInt(depth * 6f), 128, 2048);
            if (damageTex != null && damageTex.width == w && damageTex.height == h && Mathf.Approximately(period, damagePeriod)) return true;
            if (damageMaterial == null)
            {
                var shader = Resources.Load<Shader>("Shaders/GroundDamage");
                if (shader == null || !SystemInfo.SupportsRenderTextureFormat(RenderTextureFormat.RG16)) { damageFailed = true; Shader.SetGlobalFloat(DamageOnId, 0); return false; }
                damageMaterial = new Material(shader) { name = "SE ground damage", hideFlags = HideFlags.DontSave };
                stampBuffer = new GraphicsBuffer(GraphicsBuffer.Target.Structured, MaxStampsPerFrame, Marshal.SizeOf<DamageStamp>());
                damageCmd = new CommandBuffer { name = "SE ground damage" };
            }
            if (damageTex != null) { damageTex.Release(); Object.Destroy(damageTex); }
            damageTex = new RenderTexture(w, h, 0, RenderTextureFormat.RG16, RenderTextureReadWrite.Linear)
            {
                name = "SE battle damage", filterMode = FilterMode.Bilinear, useMipMap = false,
                wrapModeU = TextureWrapMode.Repeat, wrapModeV = TextureWrapMode.Clamp,
            };
            damageTex.Create();
            damagePeriod = period; damageDepth = depth;
            damageCleared = false;
            Shader.SetGlobalTexture(DamageTexId, damageTex);
            Shader.SetGlobalFloat(DamageOnId, 1);
            return true;
        }

        void UpdateDamage(float gameDt, bool wrap)
        {
            damageWrap = wrap;
            if (!EnsureDamage()) return;
            healClock += math.max(0f, gameDt);
        }

        /// <summary>Draws the queued stamps and the healing step into the mask (once a frame, from Draw).</summary>
        void FlushDamage()
        {
            if (damageTex == null || damageMaterial == null) { stampCount = 0; return; }
            bool heal = healClock >= HealStep;
            if (stampCount == 0 && !heal && damageCleared) return;
            damageCmd.Clear();
            damageCmd.SetRenderTarget(damageTex);
            if (!damageCleared) { damageCmd.ClearRenderTarget(false, true, Color.clear); damageCleared = true; }
            if (heal)
            {
                int steps = Mathf.Min(8, (int)(healClock / HealStep));
                healClock -= steps * HealStep;
                damageMaterial.SetFloat("_HealSteps", steps);
                damageCmd.DrawProcedural(Matrix4x4.identity, damageMaterial, 1, MeshTopology.Triangles, 3, 1);
            }
            if (stampCount > 0)
            {
                stampBuffer.SetData(stamps, 0, 0, stampCount);
                damageMaterial.SetBuffer(StampsId, stampBuffer);
                damageCmd.DrawProcedural(Matrix4x4.identity, damageMaterial, 0, MeshTopology.Triangles, 6, stampCount);
                stampCount = 0;
            }
            Graphics.ExecuteCommandBuffer(damageCmd);
        }

        void ClearDamage() { damageCleared = false; stampCount = 0; healClock = 0; }

        void DisposeDamage()
        {
            if (damageTex != null) { damageTex.Release(); Object.Destroy(damageTex); }
            if (damageMaterial != null) Object.Destroy(damageMaterial);
            stampBuffer?.Release(); damageCmd?.Release();
            Shader.SetGlobalFloat(DamageOnId, 0);
        }
    }
}
