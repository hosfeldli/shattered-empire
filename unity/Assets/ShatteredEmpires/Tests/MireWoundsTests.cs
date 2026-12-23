using NUnit.Framework;
using SE.Runtime.Horde;
using Unity.Mathematics;

namespace SE.Tests
{
    /// <summary>
    /// The Mire hurt (blightfx 2026-12-22): MireWounds turns shell blasts, machine-gun fire and slumping piles into heap
    /// wounds, and MireWoundSet (the C# twin of MireHeap.hlsl MireWoundOne) cuts them into the slick and the heap the
    /// creatures stand on: a crater is a clean hole that closes again, a lane a channel with banks, and bodies standing
    /// in either are pushed out to the rim or the bank.
    /// </summary>
    public class MireWoundsTests
    {
        [TearDown] public void Clear() => MireWounds.ClearGlobals();

        [Test]
        public void A_crater_opens_a_hole_that_closes()
        {
            var w = new MireWounds();
            w.AddCrater(10f, 10f, .5f, 0f);
            w.Build(1f, 10f, 10f, 100f, false);
            Assert.AreEqual(1, w.Set.N);
            float mul = 1f;
            w.Set.Heap(new float2(10f, 10f), ref mul);
            Assert.Less(mul, .05f, "the middle of a fresh crater has no slick");
            float rimMul = 1f, rim = w.Set.Heap(new float2(10f + .9f, 10f), ref rimMul);
            Assert.Greater(rim, .2f, "bodies heaped on the rim");
            float farMul = 1f, far = w.Set.Heap(new float2(20f, 10f), ref farMul);
            Assert.AreEqual(1f, farMul, 1e-5f); Assert.AreEqual(0f, far, 1e-5f);
            float life = MireWounds.CraterLife + 1.5f * math.clamp(.5f * 1.25f + .12f, .28f, 1.6f);
            w.Build(life - .05f, 10f, 10f, 100f, false);
            float lateMul = 1f;
            w.Set.Heap(new float2(10f, 10f), ref lateMul);
            Assert.Greater(lateMul, .95f, "the slick has closed over it");
            w.Build(life + .1f, 10f, 10f, 100f, false);
            Assert.AreEqual(0, w.Set.N, "retired");
        }

        [Test]
        public void Bodies_in_a_crater_are_pushed_to_its_rim()
        {
            var w = new MireWounds();
            w.AddCrater(10f, 10f, .5f, 0f);
            w.Build(1f, 10f, 10f, 100f, false);
            var push = w.Set.Push(new float2(10.2f, 10f), out float edge);
            Assert.Greater(push.x, .2f, "outward");
            Assert.AreEqual(0f, push.y, 1e-4f);
            Assert.Greater(edge, 0f);
            w.Set.Push(new float2(14f, 10f), out float none);
            Assert.AreEqual(0f, none, 1e-5f, "outside: not pushed");
        }

        [Test]
        public void Sustained_fire_carves_one_lane()
        {
            var w = new MireWounds();
            for (int i = 0; i < 8; i++) w.AddLaneHit(7, 0f, 10f, 6f, 10f, 1f, i * .1f);
            Assert.AreEqual(1, w.HeapCount, "the same gun on the same spot: one lane, deeper");
            w.Build(.8f, 5f, 10f, 100f, false);
            float mul = 1f;
            w.Set.Heap(new float2(5.6f, 10f), ref mul);
            Assert.Less(mul, .5f, "a channel through the mass along the line of fire");
            float bankMul = 1f, bank = w.Set.Heap(new float2(5.6f, 10f + .26f), ref bankMul);
            Assert.Greater(bank, .2f, "bodies stacked at its edge");
            var push = w.Set.Push(new float2(5.6f, 10.05f), out float edge);
            Assert.Greater(push.y, 0f, "pushed out sideways to the near bank");
            Assert.Greater(edge, 0f);
            w.AddLaneHit(8, 0f, 0f, 6f, 0f, 1f, 1f);
            Assert.AreEqual(2, w.HeapCount, "another gun: its own lane");
        }

        [Test]
        public void Scorch_merges_and_is_listed()
        {
            var w = new MireWounds();
            w.AddScorch(5f, 5f, .8f, 0f);
            w.AddScorch(5.2f, 5f, .8f, 1f);
            var buf = new float4[8];
            Assert.AreEqual(1, w.Scorches(buf, 2f), "a nearby scorch refreshes the one there");
            Assert.AreEqual(1f, buf[0].w, 1e-4f, "age since the last hit");
        }
    }
}
