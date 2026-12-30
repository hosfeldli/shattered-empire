using Unity.Mathematics;
using UnityEngine;

namespace SE.Runtime.Rendering
{
    /// <summary>
    /// fb/treelook (2026-12-29): what bends the trees besides the wind, as small global arrays SE/Foliage reads in
    /// SE_NatureTransform (SETreeLook.hlsl SE_TreeFxLean), so every tree, shrub and impostor responds with no per-tree state:
    ///   - blasts (<see cref="Blast"/>, subscribed to EffectsRenderer.Blast): the trees lean away from the detonation as its
    ///     shock front passes (30 units a second) and spring back over about a second; 8 live at once (oldest replaced);
    ///   - pushers (<see cref="Push"/>): a hull shoving through the wood (heavy vehicles: UnitRenderer calls it for
    ///     each visible tank, SP gun, APC and truck) leans the trees in its path forward and out (those beside it only brush), as long as
    ///     it stays. Call every frame while it is there; the 16 nearest the view are kept. The gameplay lane (forestdrive) can
    ///     call it for anything else that pushes trees (felled trunks, dozers): see docs/feedback/2026-12-29/progress/treelook.md;
    ///   - canopy cutouts (<see cref="Cut"/>): crowns between a selected unit and the camera dissolve (8 nearest the view).
    /// The lean is visual only (no gameplay, no server state). Off: -perf-off treepush / canopycut / treeshape.
    /// </summary>
    public static class TreeInteraction
    {
        const int MaxImpulses = 8, MaxPushers = 16, MaxCuts = 8, MaxCandidates = 96;
        static readonly int FxId = Shader.PropertyToID("_SE_TreeFx");
        static readonly int ImpulseId = Shader.PropertyToID("_SE_TreeImpulse"), ImpulseKId = Shader.PropertyToID("_SE_TreeImpulseK");
        static readonly int PushId = Shader.PropertyToID("_SE_TreePush"), PushDirId = Shader.PropertyToID("_SE_TreePushDir"), CutId = Shader.PropertyToID("_SE_TreeCut");
        static readonly int CutEyeId = Shader.PropertyToID("_SE_TreeCutEye"), CrownId = Shader.PropertyToID("_SE_TreeCrown");   // groundfix
        static Mesh crownOf;

        struct Impulse { public Vector3 Pos; public float Start, Strength, Radius; }
        static readonly Impulse[] impulses = new Impulse[MaxImpulses];
        static int impulseNext;
        static readonly Vector4[] impulseArr = new Vector4[MaxImpulses], impulseKArr = new Vector4[MaxImpulses];
        static readonly Vector4[] pushCand = new Vector4[MaxCandidates], pushDirCand = new Vector4[MaxCandidates], cutCand = new Vector4[MaxCandidates];
        static readonly float[] pushKey = new float[MaxCandidates], cutKey = new float[MaxCandidates];
        static int pushN, cutN;
        static readonly Vector4[] pushArr = new Vector4[MaxPushers], pushDirArr = new Vector4[MaxPushers], cutArr = new Vector4[MaxCuts];
        static Vector3 lastEye;
        /// <summary>Pushers set last frame (diagnostics).</summary>
        public static int PushersLastFrame, CutsLastFrame;

        /// <summary>EffectsRenderer.Blast: a detonation at a map point with the effects' strength (about .1 a muzzle, 1-3 a shell).</summary>
        public static void Blast(float3 mapPos, float strength)
        {
            if (PerfFlags.OffTreePush || strength < .05f) return;
            ref var im = ref impulses[impulseNext];
            impulseNext = (impulseNext + 1) % MaxImpulses;
            im.Pos = MapSpace.ToUnity(new Vector3(mapPos.x, mapPos.y, mapPos.z));
            im.Start = Time.time;
            im.Strength = Mathf.Min(.55f, .22f + strength * .14f);
            im.Radius = Mathf.Min(9f, 1.1f + strength * 1.6f);
        }

        /// <summary>
        /// This frame, shove the trees in a hull's path aside: unityPos the hull centre, heading its facing (Unity xz, any
        /// length), reachAhead / reachBehind how far the box runs along the heading, halfWidth the path's half-width. Trees
        /// whose root is in the path lean forward and out by strength (~.45 a tank); trees just beside it (to 1.6 half-widths)
        /// only brush the hull (a quarter of that) and spring back once it has gone.
        /// </summary>
        public static void Push(Vector3 unityPos, Vector2 heading, float reachAhead, float reachBehind, float halfWidth, float strength)
        {
            if (PerfFlags.OffTreePush) return;
            var h = heading.sqrMagnitude > 1e-8f ? heading.normalized : Vector2.up;
            int slot = Offer(pushCand, pushKey, ref pushN, new Vector4(unityPos.x, strength, unityPos.z, reachAhead), unityPos);
            if (slot >= 0) pushDirCand[slot] = new Vector4(h.x, h.y, halfWidth, reachBehind);
        }

        /// <summary>Thin the crowns that hide this Unity-space point (a selected unit) of radius radius from the camera this frame
        /// (groundfix: per tree, SETreeLook.hlsl SE_CanopyCut: only a crown the unit-to-eye ray passes through, its leaves dithered
        /// to about half, trunk kept, its shadow thinned alike).</summary>
        public static void Cut(Vector3 unityPos, float radius)
        {
            if (PerfFlags.OffCanopyCut) return;
            Offer(cutCand, cutKey, ref cutN, new Vector4(unityPos.x, unityPos.y, unityPos.z, radius), unityPos);
        }

        static int Offer(Vector4[] cand, float[] key, ref int n, Vector4 v, Vector3 p)
        {
            float d = (p - lastEye).sqrMagnitude;
            if (n < cand.Length) { cand[n] = v; key[n] = d; return n++; }
            // full: replace the farthest
            int worst = 0;
            for (int i = 1; i < n; i++) if (key[i] > key[worst]) worst = i;
            if (d >= key[worst]) return -1;
            cand[worst] = v; key[worst] = d;
            return worst;
        }

        static int Nearest(Vector4[] cand, float[] key, int n, Vector4[] dst, Vector4[] cand2 = null, Vector4[] dst2 = null)
        {
            int m = Mathf.Min(n, dst.Length);
            for (int k = 0; k < m; k++)
            {
                int best = k;
                for (int i = k + 1; i < n; i++) if (key[i] < key[best]) best = i;
                (cand[k], cand[best]) = (cand[best], cand[k]);
                (key[k], key[best]) = (key[best], key[k]);
                if (cand2 != null) (cand2[k], cand2[best]) = (cand2[best], cand2[k]);
                dst[k] = cand[k];
                if (dst2 != null) dst2[k] = cand2[k];
            }
            return m;
        }

        /// <summary>Once a frame (TerrainRenderer.Draw): the arrays for this frame from what was offered since the last call.</summary>
        public static void Flush(Vector3 eye)
        {
            lastEye = eye;
            float now = Time.time;
            int ni = 0;
            for (int k = 0; k < MaxImpulses; k++)
            {
                ref var im = ref impulses[k];
                float age = now - im.Start;
                if (im.Radius <= 0f || age > 2.2f + im.Radius / 30f) continue;
                impulseArr[ni] = new Vector4(im.Pos.x, im.Pos.y, im.Pos.z, age);
                impulseKArr[ni] = new Vector4(im.Strength, im.Radius, 0, 0);
                ni++;
            }
            int np = Nearest(pushCand, pushKey, pushN, pushArr, pushDirCand, pushDirArr);
            int nc = Nearest(cutCand, cutKey, cutN, cutArr);
            PushersLastFrame = np; CutsLastFrame = nc;
            pushN = cutN = 0;
            if (ni > 0) { Shader.SetGlobalVectorArray(ImpulseId, impulseArr); Shader.SetGlobalVectorArray(ImpulseKId, impulseKArr); }
            if (np > 0) { Shader.SetGlobalVectorArray(PushId, pushArr); Shader.SetGlobalVectorArray(PushDirId, pushDirArr); }
            if (nc > 0)
            {
                Shader.SetGlobalVectorArray(CutId, cutArr);
                Shader.SetGlobalVector(CutEyeId, eye);
                // groundfix: the broadleaf model's crown (object space), for the per-tree test
                var m = MeshKit.Deciduous;
                if (m != null && m != crownOf)
                {
                    crownOf = m;
                    var b = m.bounds;
                    Shader.SetGlobalVector(CrownId, new Vector4(b.min.y + b.size.y * .36f, b.max.y, Mathf.Max(b.extents.x, b.extents.z), 0));
                }
            }
            Shader.SetGlobalVector(FxId, new Vector4(ni, np, nc, PerfFlags.OffTreeShape ? 0f : 1f));
        }
    }
}
