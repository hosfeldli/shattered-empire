using SE.Runtime.Effects;
using SE.Runtime.Rendering;
using Unity.Mathematics;
using UnityEngine;

namespace SE.Runtime.Military
{
    /// <summary>
    /// Contact shadows (lighting pass, 2026-12-22, graphics queue step 2): a soft dark blob on the ground under every
    /// vehicle and squad, so units sit on the land instead of floating over it when the sun's shadow falls to one side,
    /// is too thin to resolve at operational zoom, or is lost under cloud. One instanced decal batch (SE/GroundDecal with a
    /// black tint and a procedural radial falloff): vehicles get an oval along the hull sized to their footprint
    /// (<see cref="RingSizeOf"/>), squads drawn as simple figures a broad faint patch over the squad, and each man drawn
    /// in full detail close up a small blob at his feet. Fades out toward strategic zoom (the badges take over there).
    /// About one instance per unit; nothing is allocated per frame. -perf-off contact turns it off.
    /// </summary>
    public sealed partial class UnitRenderer
    {
        const int ContactShadowCapacity = 4096;
        InstanceBatch contactShadows;
        Material contactMaterial;
        Texture2D contactTexture;
        bool contactTried;
        float contactFade = 1f;

        /// <summary>The blob's darkness at its heart (0..1): stronger in clear weather, when the sun's shadow is also strong.</summary>
        public static float ContactStrength = .5f;

        bool EnsureContactShadows()
        {
            if (contactTried) return contactShadows != null;
            contactTried = true;
            var shader = Resources.Load<Shader>("Shaders/GroundDecal");
            if (shader == null) return false;
            contactTexture = BlobTexture();
            contactMaterial = new Material(shader) { name = "SE contact shadows", enableInstancing = true };
            contactMaterial.SetTexture("_MainTex", contactTexture);
            var quad = FadingMarks.Quad("SE contact shadow quad");
            contactShadows = FadingMarks.NewBatch(quad, contactMaterial, ContactShadowCapacity, false);
            contactShadows.Buffering = 3;   // rewritten every frame
            return true;
        }

        /// <summary>A soft round falloff (a squared smoothstep from the centre), white with the shape in alpha.</summary>
        static Texture2D BlobTexture()
        {
            const int S = 64;
            var t = new Texture2D(S, S, TextureFormat.RGBA32, true) { name = "SE contact shadow", wrapMode = TextureWrapMode.Clamp, filterMode = FilterMode.Bilinear };
            var px = new Color32[S * S];
            for (int y = 0; y < S; y++)
                for (int x = 0; x < S; x++)
                {
                    float u = (x + .5f) / S * 2f - 1f, v = (y + .5f) / S * 2f - 1f;
                    float r = math.sqrt(u * u + v * v);
                    float a = 1f - math.smoothstep(.15f, 1f, r);
                    a *= a;
                    px[y * S + x] = new Color32(0, 0, 0, (byte)(255f * a));
                }
            t.SetPixels32(px);
            t.Apply(true, true);
            return t;
        }

        void BeginContactShadows(float camDist)
        {
            contactShadows?.Clear();
            // full strength through battle and operational zoom, gone by strategic zoom
            contactFade = 1f - math.saturate((camDist - 45f) / 40f);
        }

        bool ContactOn => contactFade > 0f && !PerfFlags.OffContact && !CaptureHideRings;

        /// <summary>The blob under one ground unit at its drawn position (map space), facing its hull.</summary>
        void ContactShadow(Kind kind, int slot, float x, float ground, float z, float mapYaw, bool closeSquad)
        {
            if (!ContactOn || !EnsureContactShadows() || contactShadows.Count >= ContactShadowCapacity) return;
            float d = slot < ringSize.Length && ringSize[slot] > 0 ? ringSize[slot] : .30f;
            float4 c;
            float3 s;
            if (IsFoot(kind))
            {
                if (closeSquad) return;   // each man gets his own (FigureContactShadow)
                // a broad, faint patch where the men stand: the squad reads as on the ground, not as a dark disc
                s = new float3(d * .8f, 1f, d * .8f);
                c = new float4(0, 0, 0, ContactStrength * .38f * contactFade);
            }
            else
            {
                // an oval along the hull, a little longer than the drawn footprint's width
                float k = kind == Kind.Tank || kind == Kind.AutoTank || kind == Kind.SpGun ? 1f : .92f;
                s = new float3(d * .78f * k, 1f, d * 1.18f * k);
                c = new float4(0, 0, 0, ContactStrength * contactFade);
            }
            contactShadows.Add(InstanceData.TRS(MapSpace.W(new float3(x, ground + .004f, z)), MapSpace.Yaw(mapYaw), s, c));
        }

        /// <summary>A small blob at one man's feet (map space), for the men drawn in full detail close up.</summary>
        void FigureContactShadow(float3 foot, float scale)
        {
            if (!ContactOn || contactShadows == null && !EnsureContactShadows() || contactShadows.Count >= ContactShadowCapacity) return;
            float r = scale * .42f;
            contactShadows.Add(InstanceData.TRS(MapSpace.W(foot + new float3(0, .003f, 0)), 0f, new float3(r, 1f, r), new float4(0, 0, 0, ContactStrength * .8f * contactFade)));
        }

        void UploadContactShadows() => contactShadows?.Upload();
        void DrawContactShadows() => contactShadows?.Draw();
        int ContactShadowInstances() => contactShadows != null ? contactShadows.Count : 0;

        void DisposeContactShadows()
        {
            contactShadows?.Dispose();
            if (contactMaterial != null) Object.Destroy(contactMaterial);
            if (contactTexture != null) Object.Destroy(contactTexture);
        }
    }
}
