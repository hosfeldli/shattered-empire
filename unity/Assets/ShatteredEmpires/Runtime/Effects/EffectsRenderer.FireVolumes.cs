using System.Runtime.InteropServices;
using SE.Runtime.Rendering;
using Unity.Mathematics;
using UnityEngine;
using UnityEngine.Rendering;

namespace SE.Runtime.Effects
{
    /// <summary>
    /// fb/firelook (2026-12-29, redirect B): the big fires near the camera (a burning building's roof fire, a burning vehicle's
    /// deck) as small raymarched volumes. Each fire tick asks for its volume (<see cref="RequestFireVolume"/>: a stable key,
    /// a base point, radius, height, intensity); a request lives a short while and fades if not renewed, so a fire that goes
    /// out or leaves the view fades instead of popping. Each frame the <see cref="MaxFireVolumes"/> nearest the view focus
    /// (the High and Ultra effects tiers only, closer than <see cref="VolumeFarDistance"/>) go to one instanced draw of a box
    /// each, in which SE/FireVolume marches a rising 3D noise flame (12 steps, temperature from density and height,
    /// absorption front to back, stopped at the scene depth). The 3D tongues and smoke burn round it as before. One small
    /// buffer, one draw; nothing per fire beyond its slot. -perf-off firevolume: tongues only.
    /// </summary>
    public sealed partial class EffectsRenderer
    {
        const int MaxFireVolumes = 8, VolumeSlots = 64;
        const float VolumeFarDistance = 55f;

        [StructLayout(LayoutKind.Sequential)]
        struct FireVolumeGpu
        {
            public float4 BaseRadius;   // xyz base (Unity world), w radius
            public float4 Params;       // x height, y intensity, z seed, w fade
        }

        struct FireVolumeReq { public int Key; public float3 Base; public float Radius, Height, Intensity, Seen, Fade; }
        readonly FireVolumeReq[] volReqs = new FireVolumeReq[VolumeSlots];
        int volCount;
        readonly FireVolumeGpu[] volGpu = new FireVolumeGpu[MaxFireVolumes];
        readonly int[] volPick = new int[MaxFireVolumes];
        GraphicsBuffer volBuffer;
        Material volMaterial;
        Mesh volMesh;
        bool volTried;
        readonly MaterialPropertyBlock volBlock = new MaterialPropertyBlock();
        static readonly int FireVolumesId = Shader.PropertyToID("_SE_FireVolumes"), ZTestId = Shader.PropertyToID("_ZTest"), SoftParticlesId = Shader.PropertyToID("_SE_SoftParticles");

        bool VolumesOn => !PerfFlags.OffFireVolume && Intensity >= .9f && ViewDistance < VolumeFarDistance;

        /// <summary>A fire's volume this tick (map units): key stable per fire, base the point it burns up from.</summary>
        void RequestFireVolume(int key, float3 mapBase, float radius, float height, float intensity)
        {
            if (!VolumesOn) return;
            int i = 0;
            for (; i < volCount; i++) if (volReqs[i].Key == key) break;
            if (i == volCount)
            {
                if (volCount == VolumeSlots)
                {
                    // the stalest gives way
                    int old = 0;
                    for (int k = 1; k < volCount; k++) if (volReqs[k].Seen < volReqs[old].Seen) old = k;
                    i = old;
                }
                else volCount++;
                volReqs[i] = new FireVolumeReq { Key = key, Fade = 0f };
            }
            ref var r = ref volReqs[i];
            r.Base = mapBase; r.Radius = radius; r.Height = height; r.Intensity = intensity; r.Seen = fxClock;
        }

        void DrawFireVolumes(Bounds bounds, float dt)
        {
            if (volCount == 0) return;
            if (!volTried)
            {
                volTried = true;
                var sh = Resources.Load<Shader>("Shaders/FireVolume");
                if (sh != null && sh.isSupported)
                {
                    volMaterial = new Material(sh) { name = "SE fire volumes" };
                    volMesh = VolumeBox();
                    volBuffer = new GraphicsBuffer(GraphicsBuffer.Target.Structured, MaxFireVolumes, Marshal.SizeOf<FireVolumeGpu>());
                }
            }
            // fade in while renewed, out once not (a fire tick is ~.15 s), and forget the faded
            for (int i = 0; i < volCount; i++)
            {
                ref var r = ref volReqs[i];
                bool live = fxClock - r.Seen < .45f && VolumesOn;
                r.Fade = math.saturate(r.Fade + (live ? dt * 2.5f : -dt * 2f));
                if (!live && r.Fade <= 0f) { volReqs[i] = volReqs[--volCount]; i--; }
            }
            if (volMaterial == null || volCount == 0) return;
            // the nearest few to the view focus
            int n = 0;
            for (int i = 0; i < volCount; i++)
            {
                float d = math.distancesq(volReqs[i].Base.xz, ViewFocus.xz);
                if (n < MaxFireVolumes) { volPick[n++] = i; continue; }
                int far = 0;
                for (int k = 1; k < n; k++) if (math.distancesq(volReqs[volPick[k]].Base.xz, ViewFocus.xz) > math.distancesq(volReqs[volPick[far]].Base.xz, ViewFocus.xz)) far = k;
                if (d < math.distancesq(volReqs[volPick[far]].Base.xz, ViewFocus.xz)) volPick[far] = i;
            }
            for (int k = 0; k < n; k++)
            {
                var r = volReqs[volPick[k]];
                var b = MapSpace.W(r.Base);
                if (wrapNow && periodNow > 0f) b.x += periodNow * math.round((camXNow - b.x) / periodNow);
                volGpu[k] = new FireVolumeGpu { BaseRadius = new float4(b, r.Radius), Params = new float4(r.Height, r.Intensity, (r.Key & 1023) * .731f, r.Fade) };
            }
            // with the scene depth the march stops at what stands in the fire (and the box is drawn whatever is in front of
            // its far side); without it, the plain depth test against the box's far side
            volMaterial.SetFloat(ZTestId, Shader.GetGlobalFloat(SoftParticlesId) > .5f ? (float)CompareFunction.Always : (float)CompareFunction.LessEqual);
            volBuffer.SetData(volGpu, 0, 0, n);
            volBlock.SetBuffer(FireVolumesId, volBuffer);
            volBlock.SetFloat(FxTimeId, fxClock);
            Graphics.RenderMeshPrimitives(new RenderParams(volMaterial) { worldBounds = bounds, matProps = volBlock, shadowCastingMode = ShadowCastingMode.Off, receiveShadows = false }, volMesh, 0, n);
        }

        /// <summary>A box x, z in -1..1, y in 0..1 (the volume's local frame).</summary>
        static Mesh VolumeBox()
        {
            var v = new Vector3[8];
            for (int i = 0; i < 8; i++) v[i] = new Vector3((i & 1) != 0 ? 1 : -1, (i & 2) != 0 ? 1 : 0, (i & 4) != 0 ? 1 : -1);
            int[] t =
            {
                0, 2, 3, 0, 3, 1,  4, 5, 7, 4, 7, 6,  0, 4, 6, 0, 6, 2,  1, 3, 7, 1, 7, 5,  0, 1, 5, 0, 5, 4,  2, 6, 7, 2, 7, 3,
            };
            var m = new Mesh { name = "SE fire volume box" };
            m.vertices = v; m.triangles = t;
            m.bounds = new Bounds(Vector3.zero, Vector3.one * 1e5f);
            return m;
        }

        void DisposeFireVolumes()
        {
            volBuffer?.Release(); volBuffer = null;
            if (volMaterial != null) Object.Destroy(volMaterial);
            if (volMesh != null) Object.Destroy(volMesh);
        }
    }
}
