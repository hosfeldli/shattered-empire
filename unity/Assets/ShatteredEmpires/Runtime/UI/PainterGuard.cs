using UnityEngine;
using UnityEngine.UIElements;

namespace SE.Runtime.UI
{
    /// <summary>
    /// Cheap sanity checks for every Painter2D path (0.8.1 crash fix). UI Toolkit tessellates each Fill / Stroke into one
    /// mesh of at most 65,535 vertices; a path fed a huge, infinite or NaN coordinate, radius or line width, or one that
    /// grows without bound, throws in the tessellation job and can then exhaust memory and crash the player natively
    /// (0.8.0: an order line from a point just in front of the camera plane projected millions of pixels long and was
    /// drawn as hundreds of thousands of dashes in one path).
    /// <list type="bullet">
    /// <item><see cref="Ok(Vector2)"/>: finite and within <see cref="MaxCoord"/> panel pixels (NaN fails every comparison);</item>
    /// <item><see cref="Radius"/>, <see cref="Width"/>: clamp to sane bounds;</item>
    /// <item><see cref="ClipSegment"/>: clips a segment to a rectangle (the visible panel plus a margin) before it is dashed;</item>
    /// <item><see cref="Usable(Rect)"/>: a layout rectangle that can be painted into.</item>
    /// </list>
    /// No allocation; a few comparisons per point.
    /// </summary>
    public static class PainterGuard
    {
        /// <summary>The furthest a path point may lie from the panel origin, in panel pixels (well beyond any screen).</summary>
        public const float MaxCoord = 16384f;
        /// <summary>The largest radius any arc in the game needs (the radial menu is about 200 px).</summary>
        public const float MaxRadius = 2048f;
        public const float MaxWidth = 64f;
        /// <summary>The most dashes one dotted line may hold (a full-screen diagonal at 9 px per dash is about 500).</summary>
        public const int MaxDashes = 600;

        public static bool Ok(float v) => v >= -MaxCoord && v <= MaxCoord;
        public static bool Ok(Vector2 v) => v.x >= -MaxCoord && v.x <= MaxCoord && v.y >= -MaxCoord && v.y <= MaxCoord;
        /// <summary>A finite (not NaN, not infinite) number of any size.</summary>
        public static bool Finite(float v) => !float.IsNaN(v) && !float.IsInfinity(v);
        public static bool Finite(Vector3 v) => Finite(v.x) && Finite(v.y) && Finite(v.z);
        /// <summary>A circle that can be drawn: a sane centre and a radius in (0, <see cref="MaxRadius"/>].</summary>
        public static bool Ok(Vector2 c, float r) => Ok(c) && r > 0f && r <= MaxRadius;
        /// <summary>A unit (or any finite, bounded) direction.</summary>
        public static bool OkDir(Vector2 d) => d.x >= -2f && d.x <= 2f && d.y >= -2f && d.y <= 2f;

        public static float Radius(float r) => r > 0f ? (r < MaxRadius ? r : MaxRadius) : 0f;
        public static float Width(float w) => w > .1f ? (w < MaxWidth ? w : MaxWidth) : (w > 0f ? .1f : 1f);

        /// <summary>Clamps a point into the sane coordinate range (NaN becomes 0).</summary>
        public static Vector2 Clamp(Vector2 v) => new Vector2(ClampCoord(v.x), ClampCoord(v.y));
        static float ClampCoord(float v) => v >= -MaxCoord ? (v <= MaxCoord ? v : MaxCoord) : (v <= MaxCoord ? -MaxCoord : 0f);

        /// <summary>A layout rectangle that is finite, not empty and not absurdly large.</summary>
        public static bool Usable(Rect r) => Ok(r.min) && Ok(r.max) && r.width > 0f && r.height > 0f;

        /// <summary>
        /// Clips the segment a→b to <paramref name="box"/> (Liang–Barsky). False when either end is not finite or the
        /// segment misses the box; otherwise a and b are moved onto the part inside it.
        /// </summary>
        public static bool ClipSegment(ref Vector2 a, ref Vector2 b, Rect box)
        {
            if (!Finite(a.x) || !Finite(a.y) || !Finite(b.x) || !Finite(b.y)) return false;
            float dx = b.x - a.x, dy = b.y - a.y, t0 = 0f, t1 = 1f;
            if (!Clip(-dx, a.x - box.xMin, ref t0, ref t1) || !Clip(dx, box.xMax - a.x, ref t0, ref t1)
                || !Clip(-dy, a.y - box.yMin, ref t0, ref t1) || !Clip(dy, box.yMax - a.y, ref t0, ref t1)) return false;
            var a0 = a;
            if (t1 < 1f) b = new Vector2(a0.x + dx * t1, a0.y + dy * t1);
            if (t0 > 0f) a = new Vector2(a0.x + dx * t0, a0.y + dy * t0);
            return Ok(a) && Ok(b);
        }

        static bool Clip(float p, float q, ref float t0, ref float t1)
        {
            if (p == 0f) return q >= 0f;
            float r = q / p;
            if (p < 0f) { if (r > t1) return false; if (r > t0) t0 = r; }
            else { if (r < t0) return false; if (r < t1) t1 = r; }
            return true;
        }

        /// <summary>Strokes a full circle when its centre and radius are sane; skips it otherwise.</summary>
        public static void Ring(Painter2D p, Vector2 c, float r)
        {
            if (!Ok(c, r)) return;
            p.BeginPath(); p.Arc(c, r, 0f, 360f); p.ClosePath(); p.Stroke();
        }
    }
}
