using SE.Runtime.Rendering;
using Unity.Mathematics;
using UnityEngine;

namespace SE.Runtime.Effects
{
    /// <summary>
    /// Trailer pass 3 (user: "the victors cheering with a flag rising"): when a side takes a site its colours go up a
    /// flagpole planted by the capture point: the flag climbs the pole over a few seconds (a halyard pull, quick then
    /// easing to the top) and flies there in the wind, a chain of short panels waving down its length. It stays while the
    /// site is held (the next capture of the same site replaces it). A few boxes per flag through one instanced batch.
    /// </summary>
    public sealed partial class EffectsRenderer
    {
        struct RaisedFlag { public float3 P; public float3 Color; public float Age; }
        readonly RaisedFlag[] raisedFlags = new RaisedFlag[16];
        int raisedCount;
        InstanceBatch flagParts;
        // trailer pass 4: the cloth (SE/FlagCloth: a grid bent into a wave in its vertex shader, the side's colours and emblem)
        Mesh flagCloth; Material flagClothMat; MaterialPropertyBlock flagProps;
        static readonly int FlagColorId = Shader.PropertyToID("_FlagColor"), FlagTimeId = Shader.PropertyToID("_FlagTime"),
            FlagDroopId = Shader.PropertyToID("_FlagDroop"), FlagSizeId = Shader.PropertyToID("_FlagSize");
        struct ClothDraw { public Matrix4x4 M; public float3 Color; public float Time, Droop; }
        readonly ClothDraw[] clothDraws = new ClothDraw[16];
        int clothCount;
        const float PoleHeight = .3f, FlagW = .11f, FlagH = .068f, RaiseTime = 4.5f;
        const int FlagPanels = 6;

        /// <summary>A site at map point p was taken by a side of this colour: its flag goes up (any earlier one there comes down).</summary>
        public void FlagRaise(float3 p, float3 color)
        {
            for (int i = 0; i < raisedCount; i++)
                if (math.lengthsq(raisedFlags[i].P.xz - p.xz) < .25f) { raisedFlags[i] = raisedFlags[--raisedCount]; i--; }
            if (raisedCount == raisedFlags.Length) { for (int i = 1; i < raisedCount; i++) raisedFlags[i - 1] = raisedFlags[i]; raisedCount--; }
            raisedFlags[raisedCount++] = new RaisedFlag { P = new float3(p.x, GroundOr(p), p.z), Color = color, Age = 0f };
        }

        void UpdateFlagRaises(float dt)
        {
            if (raisedCount == 0 && flagParts == null) return;
            if (flagParts == null) flagParts = new InstanceBatch(MeshKit.Box, RenderResources.Instanced, 256) { Bounds = new Bounds(Vector3.zero, Vector3.one * 1e4f) };
            flagParts.Clear();
            clothCount = 0;
            var wind = math.normalizesafe(new float2(Wind.x, Wind.z), new float2(.8f, .6f));
            for (int i = 0; i < raisedCount; i++)
            {
                ref var f = ref raisedFlags[i];
                f.Age += dt;
                var g = MapSpace.W(f.P);
                // the pole: a steel tube with a ball finial, set in a small concrete footing
                flagParts.Add(InstanceData.TRS(g + new float3(0, -.004f, 0), quaternion.identity, new float3(.026f, .012f, .026f), new float4(.52f, .5f, .47f, 0)));
                flagParts.Add(InstanceData.TRS(g, quaternion.identity, new float3(.0055f, PoleHeight, .0055f), new float4(.62f, .62f, .6f, 0)));
                flagParts.Add(InstanceData.TRS(g + new float3(0, PoleHeight, 0), quaternion.identity, new float3(.011f, .009f, .011f), new float4(.75f, .66f, .3f, 0)));
                // the halyard pull: hand over hand (a little surge each pull), easing in at the top
                float u = math.saturate(f.Age / RaiseTime);
                float rise = (1f - math.pow(1f - u, 2.2f)) * (1f - .025f * math.sin(u * 40f) * (1f - u));
                float top = .03f + (PoleHeight - FlagH - .045f) * rise + FlagH;
                // the cloth: panels along the wind, each turned a little more than the last (a travelling wave), drooping
                // more while it is still climbing slowly
                float t = f.Age * 5.2f, droop = math.lerp(.55f, .12f, math.saturate(f.Age / (RaiseTime + 1f)));
                float baseYaw = math.atan2(wind.x, -wind.y);
                float3 at = g + new float3(0, top - FlagH, 0) + new float3(0, 0, 0);
                if (!PerfFlags.OffClothFlag && EnsureFlagCloth() && clothCount < clothDraws.Length)
                {
                    // trailer pass 4: the cloth flag, its hoist on the pole, flying downwind with a slow swing
                    float yaw = baseYaw + math.sin(f.Age * .7f) * .18f;
                    clothDraws[clothCount++] = new ClothDraw { M = Matrix4x4.TRS(at, (Quaternion)quaternion.RotateY(yaw), Vector3.one), Color = f.Color, Time = f.Age + i * 1.7f, Droop = droop };
                    continue;
                }
                float seg = FlagW / FlagPanels, ang = baseYaw;
                for (int k = 0; k < FlagPanels; k++)
                {
                    float a = ang + math.sin(t - k * .85f) * (.16f + .07f * k);
                    var q = math.mul(quaternion.RotateY(a), quaternion.RotateZ(-droop * (k + 1) / FlagPanels * .5f));
                    var along = math.rotate(q, new float3(1, 0, 0));
                    float shade = .82f + .18f * math.sin(t - k * .85f + 1.2f);
                    flagParts.Add(InstanceData.TRS(at + along * seg * .5f, q, new float3(seg * 1.06f, FlagH, .0016f), new float4(f.Color * shade, 0)));
                    at += along * seg; ang = a;
                }
            }
            flagParts.MarkDirty();
        }

        void ClearFlagRaises() { raisedCount = 0; clothCount = 0; flagParts?.Clear(); flagParts?.MarkDirty(); }

        void DrawFlagRaises(WrapImages images)
        {
            flagParts?.DrawImages(images);
            if (clothCount == 0 || flagCloth == null) return;
            var rp = new RenderParams(flagClothMat) { matProps = flagProps, shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.On, receiveShadows = true, worldBounds = new Bounds(Vector3.zero, Vector3.one * 1e4f) };
            for (int i = 0; i < clothCount; i++)
            {
                ref var c = ref clothDraws[i];
                flagProps.SetColor(FlagColorId, new Color(c.Color.x, c.Color.y, c.Color.z, 1));
                flagProps.SetFloat(FlagTimeId, c.Time);
                flagProps.SetFloat(FlagDroopId, c.Droop);
                flagProps.SetVector(FlagSizeId, new Vector4(FlagW, FlagH, 0, 0));
                Graphics.RenderMesh(rp, flagCloth, 0, c.M);
            }
        }

        /// <summary>The cloth's grid (24 x 12 cells, uv = position on the flag) and its material, made on first use.</summary>
        bool EnsureFlagCloth()
        {
            if (flagCloth != null) return true;
            var shader = Resources.Load<Shader>("Shaders/FlagCloth");
            if (shader == null) return false;
            flagClothMat = new Material(shader) { name = "SE Flag Cloth", hideFlags = HideFlags.DontSave };
            flagProps = new MaterialPropertyBlock();
            const int nx = 24, ny = 12;
            var v = new Vector3[(nx + 1) * (ny + 1)]; var uv = new Vector2[v.Length]; var tri = new int[nx * ny * 6];
            for (int y = 0, k = 0; y <= ny; y++)
                for (int x = 0; x <= nx; x++, k++) { uv[k] = new Vector2(x / (float)nx, y / (float)ny); v[k] = new Vector3(uv[k].x * FlagW, uv[k].y * FlagH, 0); }
            for (int y = 0, t = 0; y < ny; y++)
                for (int x = 0; x < nx; x++)
                {
                    int a = y * (nx + 1) + x, b = a + 1, c = a + nx + 1, d = c + 1;
                    tri[t++] = a; tri[t++] = c; tri[t++] = b; tri[t++] = b; tri[t++] = c; tri[t++] = d;
                }
            flagCloth = new Mesh { name = "SE Flag Cloth", vertices = v, uv = uv, triangles = tri, hideFlags = HideFlags.DontSave };
            flagCloth.RecalculateNormals();
            flagCloth.bounds = new Bounds(new Vector3(FlagW * .5f, FlagH * .3f, 0), new Vector3(FlagW * 1.4f, FlagH * 2f, FlagW * .6f));
            return true;
        }

        void DisposeFlagRaises()
        {
            flagParts?.Dispose(); flagParts = null;
            if (flagCloth != null) Object.Destroy(flagCloth);
            if (flagClothMat != null) Object.Destroy(flagClothMat);
            flagCloth = null; flagClothMat = null;
        }
    }
}
