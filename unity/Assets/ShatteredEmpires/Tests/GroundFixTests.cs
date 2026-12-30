using System.Collections.Generic;
using NUnit.Framework;
using SE.Core.Protocol;
using SE.Core.Stress;
using SE.Core.World;

namespace SE.Tests
{
    /// <summary>
    /// fb/groundfix (2026-12-29, user: "near base walls when there is a crater tanks can sit in them and appear under the ground"):
    /// hard ground (a compound's paving) carries no crater bowl, so the ground units stand on matches the paving drawn over it;
    /// craters elsewhere are untouched, and taking the hard ground away brings the bowl back.
    /// </summary>
    public class GroundFixTests
    {
        static int LandTile(WorldModel w, int from)
        {
            for (int i = from; i < w.Grid.N; i++)
            {
                if (w.IsSea(i) || w.IsLake(i) || w.IsRiver(i)) continue;
                bool dry = true;
                for (int d = 0; d < 6 && dry; d++) { int n = w.Grid.Nb[i * 6 + d]; dry = n >= 0 && !w.IsSea(n) && !w.IsLake(n) && !w.IsRiver(n); }
                if (dry) return i;
            }
            return -1;
        }

        [Test]
        public void HardGroundHasNoCraterBowl()
        {
            var gen = StressWorld.Generate(128, 3);
            var w = new WorldModel();
            w.Reset(128, 128, true);
            w.ApplyGeo(gen.Geo);
            int paved = LandTile(w, 128 * 40 + 20), open = LandTile(w, 128 * 80 + 60);
            Assert.GreaterOrEqual(paved, 0); Assert.GreaterOrEqual(open, 0);
            var chunks = new HashSet<int>(); var cells = new HashSet<int>();
            w.ApplyImpacts(new[]
            {
                new ImpactRecord { Tile = paved, Class = "bomb", Severity = 1, Heal = 1 },
                new ImpactRecord { Tile = open, Class = "bomb", Severity = 1, Heal = 1 },
            }, null, chunks, cells);
            float px = w.Grid.CenterX(paved), pz = w.Grid.CenterZ(paved), ox = w.Grid.CenterX(open), oz = w.Grid.CenterZ(open);
            var v = w.View;
            Assert.Less(v.DamageHeight(paved, px, pz), -.05f, "a fresh bomb crater is a bowl");
            float openBefore = w.GroundHeight(ox, oz);

            // a yard disc over the first crater and a lane (capsule) running off it
            chunks.Clear(); cells.Clear();
            var shapes = new List<WorldModel.HardShape>
            {
                new WorldModel.HardShape { Site = 7, Ax = px, Az = pz, Bx = px, Bz = pz, Half = .6f },
                new WorldModel.HardShape { Site = 7, Ax = px, Az = pz, Bx = px + 3f, Bz = pz, Half = .15f },
            };
            w.ApplyHardGround(shapes, null, chunks, cells);
            v = w.View;
            Assert.AreEqual(0f, v.DamageHeight(paved, px, pz), 1e-6f, "no bowl under the paving");
            Assert.AreEqual(0f, v.HardMask(paved, px + .5f, pz + .3f), 1e-6f, "inside the disc");
            int along = w.Grid.TileAt(px + 2.2f, pz);
            Assert.AreEqual(0f, v.HardMask(along, px + 2.2f, pz + .1f), 1e-6f, "on the lane, in a hex further along it");
            Assert.AreEqual(1f, v.HardMask(along, px + 2.2f, pz + .6f), 1e-6f, "beside the lane");
            Assert.AreEqual(openBefore, w.GroundHeight(ox, oz), 1e-6f, "a crater on open ground keeps its bowl");
            Assert.IsTrue(chunks.Contains(w.ChunkOf(paved)), "the cratered hex under the paving re-meshes");
            Assert.IsTrue(w.HardSiteKey.ContainsKey(7));

            // the same shapes again change nothing
            chunks.Clear();
            w.ApplyHardGround(shapes, null, chunks, cells);
            Assert.AreEqual(0, chunks.Count);

            // the paving gone (the base razed to nothing, -perf-off groundfix): the bowl is back
            w.ApplyHardGround(new List<WorldModel.HardShape>(), null, chunks, cells);
            v = w.View;
            Assert.Less(v.DamageHeight(paved, px, pz), -.05f);
            Assert.AreEqual(1f, v.HardMask(paved, px, pz), 1e-6f);
            Assert.IsFalse(w.HardSiteKey.ContainsKey(7));
            w.Dispose();
        }
    }
}
