using System.Collections.Generic;
using System.Text;
using NUnit.Framework;
using SE.Core.Protocol;

namespace SE.Tests
{
    /// <summary>snap-bin-v1 unit-section decoder (docs/performance/PROTOCOL.md §2; client phase 3, CP3-NET).</summary>
    public sealed class BinarySnapshotTests
    {
        sealed class W
        {
            public readonly List<byte> B = new List<byte>();
            public W Uv(long v) { do { byte c = (byte)(v & 127); v >>= 7; if (v != 0) c |= 128; B.Add(c); } while (v != 0); return this; }
            public W Sv(long v) => Uv(v >= 0 ? 2 * v : -2 * v - 1);
            public W Str(string s) { var u = Encoding.UTF8.GetBytes(s); Uv(u.Length); B.AddRange(u); return this; }
        }

        static byte[] Frame(int flags, W units)
        {
            var json = Encoding.UTF8.GetBytes("{\"t\":\"s\",\"time\":1}");
            var b = new List<byte> { 0x53, 1, (byte)flags, 0, (byte)json.Length, 0, 0, 0 };
            b.AddRange(json);
            b.AddRange(units.B);
            return b.ToArray();
        }

        static BinaryUnitSection Decode(BinarySnapshotDecoder d, byte[] frame)
        {
            Assert.IsTrue(BinarySnapshotDecoder.TryHeader(frame, frame.Length, out int flags, out int at, out int len));
            var s = BinaryUnitSection.Rent();
            d.Decode(frame, at + len, frame.Length - at - len, flags, s);
            return s;
        }

        [Test]
        public void FullRecordMoveAndRoutes()
        {
            var d = new BinarySnapshotDecoder();
            // frame 1: FULL + DICT_RESET, strings ["tank"], one full record (id 7), one kind-0 route
            var w = new W().Uv(1).Str("tank")
                .Uv(1).Sv(7).Sv(2).Uv(1).Sv(100).Sv(90).Sv(0).Uv(0).Sv(0).Sv(0).Sv(1).Uv(0)
                .Sv(12500).Sv(-3250).Sv(1571).Sv(150).Sv(-20).Sv(4).Sv(0).Sv(3).Sv(-1)
                .Uv(0).Uv(0)
                .Uv(1).Sv(7).Uv(0).Uv(2).Sv(1250).Sv(-325).Sv(100).Sv(50)
                .Uv(0);
            var s = Decode(d, Frame(BinarySnapshotDecoder.FlagFull | BinarySnapshotDecoder.FlagDictReset, w));
            Assert.IsTrue(s.Full);
            Assert.AreEqual(1, s.Units.Count);
            var u = s.Units[0];
            Assert.AreEqual(7, u.Id); Assert.AreEqual("tank", u.Type); Assert.AreEqual(100, u.Tile); Assert.AreEqual(90, u.Hp);
            Assert.AreEqual(12.5f, u.Motion.X, 1e-5f); Assert.AreEqual(-3.25f, u.Motion.Z, 1e-5f); Assert.AreEqual(1.571f, u.Motion.Yaw, 1e-5f);
            Assert.AreEqual(1.5f, u.Motion.Vx, 1e-5f); Assert.AreEqual(2f, u.Motion.Cooldown, 1e-5f); Assert.AreEqual(3, u.Motion.Equipment);
            Assert.AreEqual(1, s.Routes.Count);
            Assert.AreEqual(2, s.Routes[0].Length);
            Assert.AreEqual(13.5f, s.Routes[0][1].X, 1e-5f); Assert.AreEqual(-2.75f, s.Routes[0][1].Z, 1e-5f);
            s.Release();

            // frame 2: delta: unit 7 moves (mask x | z), route continues (drop 1, append 1), nothing else
            w = new W().Uv(0).Uv(0)
                .Uv(1).Sv(7).Uv(0b110).Sv(250).Sv(-50)
                .Uv(0)
                .Uv(1).Sv(7).Uv(1).Uv(1).Uv(1).Sv(100).Sv(0)
                .Uv(0);
            s = Decode(d, Frame(0, w));
            Assert.AreEqual(0, d.Unknown);
            Assert.AreEqual(1, s.Moves.Count);
            Assert.AreEqual(12.75f, s.Moves[0].X, 1e-5f); Assert.AreEqual(-3.3f, s.Moves[0].Z, 1e-5f); Assert.AreEqual(100, s.Moves[0].Tile);
            Assert.AreEqual(2, s.Routes[0].Length);
            Assert.AreEqual(13.5f, s.Routes[0][0].X, 1e-5f); Assert.AreEqual(14.5f, s.Routes[0][1].X, 1e-5f);
            s.Release();

            // frame 3: a move for a unit the decoder does not hold is skipped and counted; unit 7 leaves
            w = new W().Uv(0).Uv(0).Uv(1).Sv(9).Uv(1).Sv(5).Uv(1).Sv(7).Uv(0).Uv(1).Sv(7);
            s = Decode(d, Frame(0, w));
            Assert.AreEqual(1, d.Unknown);
            Assert.AreEqual(0, s.Moves.Count);
            CollectionAssert.AreEqual(new[] { 7 }, s.Gone);
            CollectionAssert.AreEqual(new[] { 7 }, s.RoutesGone);
            s.Release();
        }
    }
}
