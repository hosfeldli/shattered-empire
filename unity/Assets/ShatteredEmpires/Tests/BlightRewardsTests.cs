using Newtonsoft.Json.Linq;
using NUnit.Framework;
using SE.Runtime.Horde;

namespace SE.Tests
{
    /// <summary>
    /// The breather rewards on the client (blightally 2026-12-22; server hordeRewards.js rewardsWire): 'rw' is parsed into
    /// one offer per seat, a pick on the wire marks it, an unchanged wire does not re-parse (the revision stays), and the
    /// offers clear when the wire drops them (the wave began).
    /// </summary>
    public class BlightRewardsTests
    {
        static JObject Wire(int picked) => JObject.Parse(@"{ ""w"": 6, ""ph"": 1, ""rw"": [
            [0, 6, " + picked + @", [0, 5, ""Reinforcements"", ""3 Rifle Squads""], [1, 2, ""Armoured group"", ""2 tanks""], [2, 640, ""Supply cache"", ""+640 materials""]],
            [1, 6, 1, [0, 4, ""Reinforcements"", ""2 Rifle Squads""], [1, 2, ""Armoured group"", ""2 tanks""], [2, 640, ""Supply cache"", ""+640 materials""]]
        ] }");

        [Test]
        public void Offers_parse_per_seat_and_follow_the_pick()
        {
            var s = new HordeState();
            s.Apply(Wire(-1), 0f);
            var mine = s.RewardFor(0);
            Assert.NotNull(mine);
            Assert.AreEqual(3, mine.Count);
            Assert.AreEqual(6, mine.Wave);
            Assert.AreEqual(-1, mine.Picked, "open");
            Assert.AreEqual(HordeState.RewardArmour, mine.Options[1].Kind);
            Assert.AreEqual("Armoured group", mine.Options[1].Title);
            Assert.AreEqual(HordeState.RewardCache, mine.Options[2].Kind);
            Assert.AreEqual(640, mine.Options[2].Amount);
            Assert.AreEqual(1, s.RewardFor(1).Picked, "the AI ally's pick");
            Assert.IsNull(s.RewardFor(2));

            int rev = s.RewardRevision;
            s.Apply(Wire(-1), .1f);
            Assert.AreEqual(rev, s.RewardRevision, "an unchanged offer is not re-parsed");
            s.Apply(Wire(2), .2f);
            Assert.AreNotEqual(rev, s.RewardRevision, "the pick changes it");
            Assert.AreEqual(2, s.RewardFor(0).Picked);

            s.Apply(JObject.Parse(@"{ ""w"": 7, ""ph"": 2 }"), .3f);
            Assert.IsNull(s.RewardFor(0), "the offers close with the wave");
        }

        [Test]
        public void A_held_phase_reads_HELD_not_a_huge_clock()
        {
            Assert.AreEqual("0:45", HordeHud.Countdown(45));
            Assert.AreEqual("99:59", HordeHud.Countdown(HordeHud.HeldAfter));
            Assert.AreEqual("HELD", HordeHud.Countdown(1000000), "the fbreward staging holds its breather for 1e6 s");
        }
    }
}
