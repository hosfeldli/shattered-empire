using UnityEngine;

namespace SE.Runtime.Military
{
    /// <summary>
    /// Trailer pass 3 (user: "the victors cheering with a flag rising"): when a side takes a site, its infantry at ease near
    /// it cheer for a while (SoldierRig.Clip.Cheer: the rifle punched up overhead, a bounce on the toes; each man on his own
    /// phase, a few keep their idle). Presentation only, from the capture event (GameBootstrap.cs); a squad that moves or
    /// fights plays its usual clips. A handful of captures are remembered, so the per-squad test is a short loop and costs
    /// nothing while no capture is recent.
    /// </summary>
    public sealed partial class UnitRenderer
    {
        /// <summary>How long (seconds) and how near (map units) men cheer after their side takes a site.</summary>
        public const float CheerTime = 16f, CheerRadius = 2.2f;
        struct CheerSite { public float X, Z, At; public int Owner; }
        readonly CheerSite[] cheers = new CheerSite[8];
        int cheerCount;
        // AddSquad: this squad is at a site its side has just taken
        bool squadCheer;

        /// <summary>A site at map (x, z) was taken by owner at this time (the render clock AddSquad sees).</summary>
        public void NoteCapture(float x, float z, int owner, float time)
        {
            if (cheerCount == cheers.Length) { for (int i = 1; i < cheerCount; i++) cheers[i - 1] = cheers[i]; cheerCount--; }
            cheers[cheerCount++] = new CheerSite { X = x, Z = z, At = time, Owner = owner };
        }

        bool CheersAt(float x, float z, int owner, float time)
        {
            bool hit = false;
            for (int i = 0; i < cheerCount; i++)
            {
                ref var c = ref cheers[i];
                float age = time - c.At;
                if (age > CheerTime || age < -1f) { cheers[i] = cheers[--cheerCount]; i--; continue; }
                if (c.Owner != owner) continue;
                float dx = x - c.X, dz = z - c.Z;
                if (dx * dx + dz * dz < CheerRadius * CheerRadius) hit = true;
            }
            return hit;
        }
    }
}
