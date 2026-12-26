using SE.Runtime.Rendering;
using Unity.Mathematics;

namespace SE.Runtime.Effects
{
    /// <summary>
    /// fb/craters (2026-12-26): the client's fresh shell craters (the copy of the server's addCrater made as a shell lands)
    /// go into the shared crater field (CraterField) instead of a dark decal each, so they merge with each other and with
    /// the server's craters (the same hole drawn twice is the same hole: the field keeps the larger of the two). They hold
    /// and fade like the other marks. Off with <c>-perf-off craters</c>: the old bowl decal.
    /// </summary>
    public sealed partial class EffectsRenderer
    {
        const int MaxFieldCraters = 2000;
        CraterField craterField;
        FadingMarks fieldCraters;

        void SetupCraterField()
        {
            craterField = CraterField.Acquire();
            if (craterField == null) return;
            fieldCraters = new FadingMarks(FadingMarks.NewBatch(craterField.Quad, craterField.Ground, MaxFieldCraters, false), MaxFieldCraters, CraterHold, CraterFade, sink: false);
            craterField.AddSource(fieldCraters.Batch);
        }

        /// <summary>A fresh crater of about the server's size at map point p (false when the field is off).</summary>
        bool FieldCrater(float3 p, float size, float soot = 0f)
        {
            if (fieldCraters == null) return false;
            float r = size * .9f;
            // the quad spans the churn: it lies on the highest ground under it
            float y = p.y;
            if (GroundAt != null)
            {
                float d = r * 1.5f;
                y = math.max(GroundAt(p.x, p.z), math.max(math.max(GroundAt(p.x + d, p.z), GroundAt(p.x - d, p.z)), math.max(GroundAt(p.x, p.z + d), GroundAt(p.x, p.z - d))));
            }
            float side = 2f * CraterField.Extent * r;
            var inst = InstanceData.TRS(MapSpace.W(new float3(p.x, y + .02f, p.z)), R() * 6.283f, new float3(side, 1f, side), new float4(R(), 1f, soot, 1f));
            fieldCraters.Add(inst, markClock);
            return true;
        }

        void RefreshFieldCraters() => fieldCraters?.Refresh(markClock);

        void DrawFieldCraters(WrapImages images)
        {
            if (fieldCraters == null) return;
            // the warzone normally brings the mask up to date first; this covers scenes without one (the menu district)
            craterField.Render(images, (x, z) => GroundAt != null ? GroundAt(x, -z) : 0f);
            fieldCraters.Draw(images);
        }

        void ClearFieldCraters() => fieldCraters?.Clear();

        void DisposeFieldCraters()
        {
            if (fieldCraters == null) return;
            craterField.RemoveSource(fieldCraters.Batch);
            fieldCraters.Dispose();
            CraterField.Release(craterField);
            fieldCraters = null; craterField = null;
        }
    }
}
