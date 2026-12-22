using System.Collections.Generic;
using NUnit.Framework;
using SE.Runtime.Horde;

namespace SE.Tests
{
    /// <summary>
    /// The Worm's death on the client (wormdeath 2026-12-22; the user: "the worm continuously explodes after it's killed"):
    /// a 'worm' ty 'die' plays once for a worm, its body collapses for MireWorms.DeathTime and is gone, and nothing the
    /// server still sends for it (a repeated death, its record) brings it back.
    /// </summary>
    public class MireWormsTests
    {
        static List<MireWorms.Info> One(int id, float time) => new List<MireWorms.Info>
        {
            new MireWorms.Info { Id = id, Phase = 1, Elapsed = 1f, Duration = 4f, X0 = 10f, Z0 = 10f, X1 = 14f, Z1 = 12f, Apex = 2f, Mass = 1f, Health = .2f, At = time },
        };

        [Test]
        public void A_dead_worm_dies_once_collapses_and_is_gone()
        {
            var w = new MireWorms();
            try
            {
                w.Sync(One(7, 0f), 0f);
                Assert.IsTrue(w.Has(7), "tracked while alive");
                Assert.IsTrue(w.NoteDeath(7, 1f), "the first death plays");
                Assert.IsFalse(w.NoteDeath(7, 1.05f), "a repeated death plays nothing");
                w.Sync(new List<MireWorms.Info>(), 1.5f);
                Assert.IsTrue(w.Has(7), "its body is still collapsing");
                w.Sync(One(7, 1.6f), 1.6f);   // a stale record for it
                w.Sync(new List<MireWorms.Info>(), 1f + MireWorms.DeathTime + .1f);
                Assert.IsFalse(w.Has(7), "gone once collapsed");
                w.Sync(One(7, 4f), 4f);
                Assert.IsFalse(w.Has(7), "a record still sent for a dead worm never brings it back");
                Assert.IsFalse(w.NoteDeath(7, 4f), "nor its death");
                w.Sync(One(8, 4f), 4f);
                Assert.IsTrue(w.Has(8), "the next worm is drawn");
                Assert.IsTrue(w.NoteDeath(9, 4f), "a death for a worm never seen still plays (once)");
                Assert.IsFalse(w.NoteDeath(9, 4.1f));
            }
            finally { w.Dispose(); }
        }
    }
}
