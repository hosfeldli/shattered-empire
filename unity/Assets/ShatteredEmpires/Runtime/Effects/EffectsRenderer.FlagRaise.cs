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

        void ClearFlagRaises() { raisedCount = 0; flagParts?.Clear(); flagParts?.MarkDirty(); }
        void DrawFlagRaises(WrapImages images) => flagParts?.DrawImages(images);
        void DisposeFlagRaises() { flagParts?.Dispose(); flagParts = null; }
    }
}
