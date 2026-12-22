using Newtonsoft.Json.Linq;
using NUnit.Framework;
using SE.Runtime.Horde;

namespace SE.Tests
{
    /// <summary>
    /// The Mire's moves on the client (miremoves 2026-12-22; server mireMoves.js movesWire 'mv'): the horde block's moves
    /// are read into HordeState.Moves, MireMoves.Build turns them into the heap's move set (extrapolated, stale ones
    /// dropped, four at most), and the lift (the C# twin of MireHeap.hlsl MireMoveOne) raises the slick where each tell
    /// and move should show: the flank's lean toward the weak side, the breach's mound, the lunge's bulge and arm.
    /// </summary>
    public class MireMovesTests
    {
        static HordeState Parsed(string mv, float time)
        {
            var s = new HordeState();
            s.Apply(JObject.Parse("{\"w\":5,\"ph\":2,\"mv\":" + mv + "}"), time);
            return s;
        }

        [Test]
        public void The_wire_is_read_into_moves()
        {
            var s = Parsed("[[3,1,1,25,200,10.5,20.25,12,22,8,9,40],[4,2,0,5,15,1,2,3,4,1,2,0]]", 7f);
            Assert.AreEqual(2, s.Moves.Count);
            var b = s.Moves[0];
            Assert.AreEqual(3, b.Id); Assert.AreEqual(MireMoves.Breach, b.Kind); Assert.AreEqual(MireMoves.Acting, b.Phase);
            Assert.AreEqual(2.5f, b.Elapsed, 1e-4f); Assert.AreEqual(20f, b.Length, 1e-4f);
            Assert.AreEqual(10.5f, b.SX, 1e-4f); Assert.AreEqual(20.25f, b.SZ, 1e-4f); Assert.AreEqual(12f, b.X, 1e-4f); Assert.AreEqual(22f, b.Z, 1e-4f);
            Assert.AreEqual(8f, b.CX, 1e-4f); Assert.AreEqual(.4f, b.Progress, 1e-4f); Assert.AreEqual(7f, b.At, 1e-4f);
            s.Apply(JObject.Parse("{\"w\":5,\"ph\":2}"), 8f);
            Assert.AreEqual(0, s.Moves.Count, "no 'mv': no moves");
        }

        [Test]
        public void The_set_extrapolates_and_drops_stale_moves()
        {
            var s = Parsed("[[1,2,0,5,15,0,0,4,0,0,0,0],[2,0,0,0,40,0,0,10,0,0,0,0],[3,0,0,0,40,0,0,10,0,0,0,0],[4,0,0,0,40,0,0,10,0,0,0,0],[5,0,0,0,40,0,0,10,0,0,0,0]]", 10f);
            Assert.AreEqual(1f / 3f, MireMoves.K(s.Moves[0], 10f), 1e-4f);
            Assert.AreEqual(2f / 3f, MireMoves.K(s.Moves[0], 10.5f), 1e-4f, "half a second later");
            Assert.AreEqual(1f, MireMoves.K(s.Moves[0], 20f), 1e-4f, "clamped");
            Assert.AreEqual(MireMoves.Max, MireMoves.Build(s.Moves, 10f, 100f, false).N, "four at most");
            Assert.AreEqual(0, MireMoves.Build(s.Moves, 13.5f, 100f, false).N, "a list more than 3 s old is none");
        }

        [Test]
        public void Each_tell_lifts_the_slick_where_it_should()
        {
            Assert.AreEqual(0f, MireMoves.LiftAt(default, 1f, 1f, 0f, out _), "no moves: no lift");
            // flank, late in its tell: the mass leans toward the weak side (+x), away from it it sinks
            var flank = MireMoves.Build(Parsed("[[1,0,0,38,40,0,0,10,0,0,0,0]]", 0f).Moves, 0f, 100f, false);
            float ahead = 0f, behind = 0f;
            for (int i = 0; i < 8; i++) { ahead += MireMoves.LiftAt(flank, 4f + i * .3f, 0f, i * .1f, out _); behind += MireMoves.LiftAt(flank, -4f - i * .3f, 0f, i * .1f, out _); }
            Assert.Greater(ahead, behind + 4f, "it leans toward the weak side");
            Assert.AreEqual(0f, MireMoves.LiftAt(MireMoves.Build(Parsed("[[1,0,0,0,40,0,0,10,0,0,0,0]]", 0f).Moves, 0f, 100f, false), 4f, 0f, 0f, out _), 1e-3f, "at the start of the tell: still");
            // breach piling near its crest: a mound metres high at the pile, nothing far from it
            var breach = MireMoves.Build(Parsed("[[2,1,1,50,200,5,5,6,5,0,0,90]]", 0f).Moves, 0f, 100f, false);
            Assert.Greater(MireMoves.LiftAt(breach, 5f, 5f, .3f, out _), 3f);
            Assert.Less(MireMoves.LiftAt(breach, 15f, 5f, .3f, out _), .01f);
            // lunge: the bulge stretches toward the target over the tell; as it acts, the arm makes bare ground fused
            var bulge = MireMoves.Build(Parsed("[[3,2,0,14,15,0,0,6,0,0,0,0]]", 0f).Moves, 0f, 100f, false);
            Assert.Greater(MireMoves.LiftAt(bulge, 2.2f, 0f, 0f, out _), 1.5f, "stretched part of the way");
            var arm = MireMoves.Build(Parsed("[[3,2,1,3,10,0,0,6,0,0,0,0]]", 0f).Moves, 0f, 100f, false);
            MireMoves.LiftAt(arm, 3f, 0f, 0f, out float boost);
            Assert.Greater(boost, .5f, "the arm shows over bare ground");
            MireMoves.LiftAt(arm, 3f, 2f, 0f, out float aside);
            Assert.Less(aside, .05f, "only along the arm");
        }
    }
}
