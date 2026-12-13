using SE.Net;
using UnityEngine;

namespace SE.Runtime.App
{
    // Scale Phase 2 (snapshot interest, capability snap-compact-v1, server/delta.js): the player's camera footprint on the
    // ground is sent to the server about twice a second, and sooner when the view moves a lot. The server then sends
    // motion-only changes of units outside it once a second instead of five times. Players only: spectators share a
    // channel and get everything. When a screen corner looks above the horizon, no rect can bound the view, so a huge
    // rect is sent (no filtering). The server drops a rect older than 5 s, so a client that stops sending gets
    // everything again.
    public sealed partial class GameBootstrap
    {
        const float InterestPeriod = .5f;
        float interestAt = -1f;
        Vector4 interestSent = new Vector4(float.NaN, 0, 0, 0);
        static readonly Vector2[] InterestCorners = { new Vector2(0, 0), new Vector2(1, 0), new Vector2(0, 1), new Vector2(1, 1), new Vector2(.5f, .5f) };

        void StepInterest()
        {
            if (phase != Phase.Playing || net == null || net.State != GameConnection.Status.Ready || rts == null || rts.Cam == null) return;
            if (session.Spectator || !session.Ready || session.World?.Grid == null) return;
            var g = session.World.Grid;
            float w = Screen.width, h = Screen.height;
            bool bounded = rts.TryGround(new Vector2(w * .5f, h * .5f), out var centre);
            float minX = 0, maxX = 0, minZ = 0, maxZ = 0;
            if (bounded)
                for (int i = 0; i < InterestCorners.Length; i++)
                {
                    if (!rts.TryGround(new Vector2(InterestCorners[i].x * w, InterestCorners[i].y * h), out var p)) { bounded = false; break; }
                    float dx = g.DxWrap(centre.x, p.x), dz = p.z - centre.z;
                    minX = Mathf.Min(minX, dx); maxX = Mathf.Max(maxX, dx); minZ = Mathf.Min(minZ, dz); maxZ = Mathf.Max(maxZ, dz);
                }
            Vector4 rect = bounded
                ? new Vector4(centre.x + (minX + maxX) * .5f, centre.z + (minZ + maxZ) * .5f, (maxX - minX) * .5f, (maxZ - minZ) * .5f)
                : new Vector4(centre.x, centre.z, 1e4f, 1e4f);
            // a big move (a quarter of the view or more) goes out at once; otherwise at the regular period
            bool moved = float.IsNaN(interestSent.x)
                || Mathf.Abs(g.DxWrap(interestSent.x, rect.x)) > Mathf.Max(2f, interestSent.z * .25f)
                || Mathf.Abs(rect.y - interestSent.y) > Mathf.Max(2f, interestSent.w * .25f)
                || Mathf.Abs(rect.z - interestSent.z) > interestSent.z * .25f + 1f;
            if (!moved && time < interestAt) return;
            interestAt = time + InterestPeriod;
            interestSent = rect;
            net.SendView(rect.x, rect.y, rect.z, rect.w);
        }
    }
}
