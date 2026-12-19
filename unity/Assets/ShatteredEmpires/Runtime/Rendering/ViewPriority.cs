using SE.Core.World;
using UnityEngine;

namespace SE.Runtime.Rendering
{
    /// <summary>
    /// R37/R41 (pop-in, feedback pass 2026-12-18): one shared answer to "what should be built first". Every streaming
    /// queue (city cells and building patches, terrain chunks, trench nodes and groups, battlefield tiles) used to sort
    /// its work by distance from the camera's logical eye. With the tilted RTS camera that eye stands behind the
    /// focus, so ground behind the view (never seen) ranked level with the ground in the middle of the screen, and
    /// work in the direction of a pan started only once it was already on screen.
    /// <para>
    /// The rank here is: inside the view frustum grown by a prefetch margin first (the margin grows with the zoom
    /// distance and the view leads toward where the camera is panning), then everything else; within each group the
    /// squared ground distance to the led focus point. The frustum is taken from the frame's camera after it moved, so
    /// the queues work on what this frame will draw. Without a camera (menus, tools) <see cref="Valid"/> is false and
    /// callers keep their old order.
    /// </para>
    /// </summary>
    public static class ViewPriority
    {
        static readonly Plane[] planes = new Plane[6];
        static float focusX, focusZ, leadX, leadZ, lastX, lastZ, period;
        static bool wrap, haveLast;

        /// <summary>A camera view was set this session (<see cref="Begin"/>).</summary>
        public static bool Valid { get; private set; }
        /// <summary>The prefetch margin of this frame (world units) and how far ahead of the focus the view leads (map units).</summary>
        public static float Margin { get; private set; }
        public static float LeadDistance { get; private set; }
        /// <summary>Ranks at or above this are outside the prefetch frustum.</summary>
        public const double Outside = 1e12;

        /// <summary>
        /// Set this frame's view: call after the camera moved and before the streaming queues update.
        /// <paramref name="focusMap"/> is the ground point the camera looks at (map space), <paramref name="distance"/> the zoom distance.
        /// </summary>
        public static void Begin(Camera cam, Vector3 focusMap, float distance, float worldPeriod, bool worldWrap, float dt)
        {
            if (cam == null) { Valid = false; return; }
            period = worldPeriod; wrap = worldWrap;
            // pan velocity from the focus motion (a jump, such as a minimap click, is not a pan: no lead)
            float vx = 0, vz = 0;
            if (haveLast && dt > 1e-4f)
            {
                float dx = HexMath.DxWrap(lastX, focusMap.x, period, wrap), dz = focusMap.z - lastZ;
                float step = Mathf.Sqrt(dx * dx + dz * dz);
                if (step < Mathf.Max(4f, distance * .25f)) { vx = dx / dt; vz = dz / dt; }
            }
            lastX = focusMap.x; lastZ = focusMap.z; haveLast = true;
            focusX = focusMap.x; focusZ = focusMap.z;
            // lead the view by ~0.6 s of the pan, at most half a screen
            float lead = .6f, cap = Mathf.Max(2f, distance * .5f);
            float lx = vx * lead, lz = vz * lead, ll = Mathf.Sqrt(lx * lx + lz * lz);
            if (ll > cap) { lx *= cap / ll; lz *= cap / ll; ll = cap; }
            leadX = focusX + lx; leadZ = focusZ + lz;
            LeadDistance = ll;
            // the prefetch margin: a quarter of the zoom distance (a few cells at strategic zoom), plus the pan lead
            Margin = Mathf.Max(3f, distance * .25f) + ll;
            GeometryUtility.CalculateFrustumPlanes(cam, planes);
            for (int k = 0; k < 4; k++) planes[k].distance += Margin;   // left, right, bottom, top grow; near and far stay
            planes[5].distance += Margin;
            Valid = true;
        }

        /// <summary>
        /// The build rank of a ground area centred at map (x, z) with the given half extent and height range: lower
        /// first. Inside the prefetch frustum: the squared distance to the led focus; outside: <see cref="Outside"/> plus it.
        /// </summary>
        public static double Rank(float x, float z, float halfExtent, float minY = -.5f, float maxY = 2.5f)
        {
            float dx = HexMath.DxWrap(leadX, x, period, wrap), dz = z - leadZ;
            double d2 = (double)dx * dx + (double)dz * dz;
            return InView(x, z, halfExtent, minY, maxY) ? d2 : Outside + d2;
        }

        /// <summary>Whether the area at map (x, z) touches the prefetch frustum (tested at the wrap image nearest the view).</summary>
        public static bool InView(float x, float z, float halfExtent, float minY = -.5f, float maxY = 2.5f)
        {
            if (!Valid) return true;
            float nx = focusX + HexMath.DxWrap(focusX, x, period, wrap);
            var b = new Bounds(new Vector3(nx, (minY + maxY) * .5f, -z), new Vector3(halfExtent * 2f, Mathf.Max(.1f, maxY - minY), halfExtent * 2f));
            return GeometryUtility.TestPlanesAABB(planes, b);
        }
    }
}
