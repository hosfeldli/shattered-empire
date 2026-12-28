using SE.Core.Units;
using SE.Runtime.Rendering;
using UnityEngine;

namespace SE.Runtime.Military
{
    /// <summary>
    /// Motion probe (docs/art/MOTION.md): the drawn pose of one unit, for the showcase's per-unit camera follow
    /// (<c>Showcase.Follow</c>) and its readout. Read-only; nothing here runs unless the harness asks.
    /// </summary>
    public sealed partial class UnitRenderer
    {
        /// <summary>The renderer's kind name of a unit (Tank, Truck, Heli, Fighter, Infantry, ...), or null.</summary>
        internal string KindName(UnitStore store, int id)
            => store.SlotOf.TryGetValue(id, out int s) && s < ids.Length && ids[s] == id ? kindOf[s].ToString() : null;

        /// <summary>Where the unit is drawn (map x, z; a squad at its smoothed point, an aircraft where it flies).</summary>
        internal bool TryGetDrawnPoint(UnitStore store, int id, out Vector2 xz, out float altitude)
        {
            xz = default; altitude = 0f;
            if (!store.SlotOf.TryGetValue(id, out int s) || s >= px.Length || ids[s] != id) return false;
            var k = kindOf[s];
            bool foot = IsFoot(k);
            xz = foot && s < sqX.Length ? new Vector2(sqX[s], sqZ[s]) : new Vector2(px[s], pz[s]);
            altitude = IsAir(k) && airLive[s] ? DrawnAlt(s, airAlt[s]) : 0f;   // airhimars: as drawn (zoom-compressed)
            return true;
        }

        /// <summary>fb/lateperf2 (soak diagnostics): per rig role, the figures in its batch this frame, how many of them sit in
        /// the no-shadow half, and whether the shadow half and the no-shadow half took the GPU (LOD-picking) path.</summary>
        internal string SoldierBatchStats()
        {
            var sb = new System.Text.StringBuilder(160);
            for (int r = 0; r < soldiers.Length; r++)
            {
                var b = soldiers[r];
                if (b == null) continue;
                int far = b.TotalCount - b.Count;
                sb.Append(r).Append(':').Append(b.Count).Append('/').Append(far).Append(b.GpuPath ? "g" : "c").Append(far > 0 && b.FarHalf().GpuPath ? "g" : "c").Append(' ');
            }
            return sb.ToString();
        }

        int probeId = -1;
        float probeAt;
        Vector2 probeAt2;

        /// <summary>One line of motion state for the followed unit (speed, turn rate, body attitude, turret, flight).</summary>
        internal string MotionReadout(UnitStore store, int id)
        {
            if (!store.SlotOf.TryGetValue(id, out int s) || s >= px.Length || ids[s] != id) return "gone";
            var k = kindOf[s];
            var sb = new System.Text.StringBuilder(160);
            // the drawn point's own speed since the last readout (what the eye sees), beside the smoothed speed
            var p = IsFoot(k) && s < sqX.Length ? new Vector2(sqX[s], sqZ[s]) : new Vector2(px[s], pz[s]);
            float now = Time.time, drawn = 0f;
            if (probeId == id && now > probeAt) drawn = (p - probeAt2).magnitude / (now - probeAt);
            probeId = id; probeAt = now; probeAt2 = p;
            sb.Append(k).Append(" #").Append(id)
              .Append(" v ").Append(speed[s].ToString("0.00")).Append(" drawn ").Append(drawn.ToString("0.00"))
              .Append(" yawRate ").Append((turnRate[s] * Mathf.Rad2Deg).ToString("0")).Append("deg/s");
            if (IsAir(k))
            {
                sb.Append(" alt ").Append(airAlt[s].ToString("0.00"))
                  .Append(" pitch ").Append((s < flPitch.Length ? flPitch[s] * Mathf.Rad2Deg : 0f).ToString("0.0"))
                  .Append(" bank ").Append((airBank[s] * Mathf.Rad2Deg).ToString("0.0"))
                  .Append(" turn ").Append((s < flTurn.Length ? flTurn[s] * Mathf.Rad2Deg : 0f).ToString("0")).Append("deg/s");
            }
            else if (!IsFoot(k))
            {
                sb.Append(" pitch ").Append((suspensionPitch[s] * Mathf.Rad2Deg).ToString("0.0"))
                  .Append(" roll ").Append((suspensionRoll[s] * Mathf.Rad2Deg).ToString("0.0"))
                  .Append(" accel ").Append((s < accelSmooth.Length ? accelSmooth[s] : 0f).ToString("0.00"));
                if (HasTurret(k))
                    sb.Append(" turret ").Append(Mathf.DeltaAngle(yaw[s] * Mathf.Rad2Deg, turret[s] * Mathf.Rad2Deg).ToString("0")).Append("deg")
                      .Append(" slew ").Append((s < turretVel.Length ? turretVel[s] * Mathf.Rad2Deg : 0f).ToString("0")).Append("deg/s");
            }
            else
            {
                // prone fix (2026-12-13): the server posture / suppression and how many men are drawn lying, crawling, dashing
                int flags = store.Records[s].Flags, lying = 0, crawl = 0, dash = 0, dive = 0, men = 0;
                for (int f = 0; f < MaxFigures; f++)
                {
                    int i = s * MaxFigures + f;
                    if (i >= figStance.Length || figStance[i] < 0) continue;
                    men++;
                    if (figStance[i] == 2) lying++;
                    if (figClip[i] == (int)SoldierRig.Clip.Crawl) crawl++;
                    else if (figClip[i] == (int)SoldierRig.Clip.Dash) dash++;
                    else if (figClip[i] == (int)SoldierRig.Clip.Dive) dive++;
                }
                sb.Append(" posture ").Append((flags >> 17) & 7).Append(" supp ").Append((flags >> 20) & 3)
                  .Append(" men ").Append(men).Append(" lying ").Append(lying).Append(" crawl ").Append(crawl).Append(" dash ").Append(dash).Append(" dive ").Append(dive);
            }
            return sb.ToString();
        }
    }
}
