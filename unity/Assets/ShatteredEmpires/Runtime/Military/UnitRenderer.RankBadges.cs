using System;
using SE.Core.World;
using SE.Runtime.Cities;
using SE.Runtime.Rendering;
using Unity.Mathematics;
using UnityEngine;
using UnityEngine.Rendering;

namespace SE.Runtime.Military
{
    /// <summary>
    /// fb/readable (2026-12-23, user: "the upgrade icons on buildings need to be done correctly as well"): a facility's
    /// level as a small screen-facing badge, a dark plate with a team border and one gold chevron per level, at the
    /// model's anchor (<see cref="FacilityAnchors"/>). It replaces the flat roof plaques, which were part of the composed
    /// cell batches and so turned with each building, lay on ridges and sloped roofs and overlapped the roof details.
    /// <para>
    /// The level is read live from the structure store every frame (not baked into the composed cell), so the badge
    /// changes the moment an upgrade finishes and shows the saved level straight after a restore. Shown from level 2
    /// (a building that has been upgraded; the menu's "Lv N" and the badge's N chevrons agree), at tactical zoom only;
    /// it fades out where the building-type cards take over (UnitRenderer.BuildingGlyphs.cs). Drawn with the unit icon
    /// shader (frame 4), depth-blind, at a constant size on screen, so it never sinks into a roof or a ridge.
    /// </para>
    /// </summary>
    public sealed partial class UnitRenderer
    {
        public static float RankBadgeFadeStart = 14f, RankBadgeFadeEnd = 20f, RankBadgePx = 17f;
        const int RankBadgeCapacity = 512;
        InstanceBatch rankBadges;

        void RankBadges(StructureStore structures, WorldModel world, Func<int, float4> civColor, float camX, Vector3 focus, float camDist)
        {
            rankBadges?.Clear();
            if (PerfFlags.OffReadable || structures == null || FacilityAnchors.Placed.Count == 0) return;
            float alpha = 1f - Mathf.SmoothStep(0f, 1f, Mathf.InverseLerp(RankBadgeFadeStart, RankBadgeFadeEnd, camDist));
            if (alpha <= .01f || !EnsureIcons()) return;
            if (rankBadges == null)
                rankBadges = new InstanceBatch(iconQuad, iconMaterial, 64)
                { Bounds = new Bounds(Vector3.zero, Vector3.one * 1e5f), Buffering = 3, Shadows = ShadowCastingMode.Off, ReceiveShadows = false };
            iconMaterial.SetVector(IconScreenId, new Vector4(2f / Mathf.Max(1, Screen.width), 2f / Mathf.Max(1, Screen.height), 0, 0));
            float size = RankBadgePx * Mathf.Max(.5f, Screen.height / 1080f);
            var grid = world.Grid;
            float reach = camDist * 1.6f + 4f;
            foreach (var kv in FacilityAnchors.Placed)
            {
                if (rankBadges.Count >= RankBadgeCapacity) break;
                if (!structures.Buildings.TryGetValue(kv.Key, out var b) || !b.Done || b.Level < 2) continue;
                var at = kv.Value;
                float dx = grid.DxWrap(focus.x, at.x), dz = at.z - focus.z;
                if (dx * dx + dz * dz > reach * reach) continue;
                // an anchor recorded for an earlier building with this id (the id was reused) is ignored until recomposed
                if (b.HasPosition && math.abs(grid.DxWrap(b.X, at.x)) + math.abs(b.Z - at.z) > 1.5f) continue;
                int level = math.min(b.Level, 5);
                float3 fill = b.Memory ? new float3(.5f, .5f, .5f) : IconFill(civColor(b.Owner).xyz);
                // the badge stands up the screen from its anchor: offset by its half height (as in the shader's frame 4)
                float half = .5f * (.48f * size + .27f * size * (level - 1));
                rankBadges.Add(new InstanceData
                {
                    Row0 = new float4(MapSpace.W(new float3(grid.NearX(at.x, camX), at.y, at.z)), size),
                    Row1 = new float4(level, 4f, alpha * (b.Memory ? .7f : 1f), 0f),
                    Row2 = new float4(0f, half + 1f, 0f, 0f),
                    Color = new float4(fill, 0f),
                });
            }
        }
    }
}
