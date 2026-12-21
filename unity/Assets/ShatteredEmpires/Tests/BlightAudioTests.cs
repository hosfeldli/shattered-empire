using NUnit.Framework;
using SE.Runtime.Horde;
using UnityEngine;

namespace SE.Tests
{
    /// <summary>
    /// The Blight's match-scoped sound (blightaudio 2026-12-20): after a Blight match its swarm loop kept playing through
    /// the menu and into the next match, because only the tension bed was faded once the horde was gone. These drive
    /// HordeAudio as a match would, then end the match the two ways the client does (Reset on a lifecycle event, Fade
    /// while no Blight match is shown) and check that nothing is left playing or audible.
    /// </summary>
    public class BlightAudioTests
    {
        const float Dt = .05f;

        static void Drive(HordeAudio a, float seconds, float density = 1f, float closeness = .8f, float distance = 10f)
        {
            for (float t = 0; t < seconds; t += Dt) { a.Update(1f, 1f, Dt); a.Swarm(density, closeness, distance, .3f, 1f, Dt); }
        }

        static void AssertSilent(HordeAudio a)
        {
            var (bed, far, near) = a.Levels;
            Assert.AreEqual(0f, bed, "tension bed level"); Assert.AreEqual(0f, far, "far swarm level"); Assert.AreEqual(0f, near, "near swarm level");
            foreach (var s in a.Sources) Assert.IsFalse(s.isPlaying, (s.clip != null ? s.clip.name : "the horn") + " still playing");
            foreach (var s in a.Loops) Assert.AreEqual(0f, s.volume, "volume of " + (s.clip != null ? s.clip.name : "a loop"));
        }

        [Test]
        public void ResetStopsEveryBlightSourceAndZeroesTheLevels()
        {
            var a = new HordeAudio();
            try
            {
                Drive(a, 6f);
                a.Horn();
                var (bed, far, near) = a.Levels;
                Assert.Greater(bed, 0f); Assert.Greater(far, 0f); Assert.Greater(near, 0f);
                a.Reset();   // match end, leaving, the menu, a new match
                AssertSilent(a);
                Assert.Greater(a.Sources[0].volume, 0f, "the horn still sounds in the next Blight match");
            }
            finally { a.Dispose(); }
        }

        [Test]
        public void FadeOutsideABlightMatchSilencesTheSwarmToo()
        {
            var a = new HordeAudio();
            try
            {
                Drive(a, 6f);
                for (float t = 0; t < 20f; t += Dt) a.Fade(Dt);   // the menu, or a normal match, with the horde gone
                var (bed, far, near) = a.Levels;
                Assert.AreEqual(0f, bed); Assert.AreEqual(0f, far, "the 0.10.0 leak: the swarm loop never faded"); Assert.AreEqual(0f, near);
                foreach (var s in a.Loops) { Assert.AreEqual(0f, s.volume); Assert.IsFalse(s.isPlaying); }
            }
            finally { a.Dispose(); }
        }

        [Test]
        public void SwarmIsARoarFromAfarAndClicksUpClose()
        {
            var a = new HordeAudio();
            try
            {
                var far = a.Loops[1]; var near = a.Loops[2];
                Assert.IsNotNull(far.clip, "blight_swarm_far is in Resources/Audio/Recorded");
                Assert.IsNotNull(near.clip, "blight_swarm_near is in Resources/Audio/Recorded");
                Assert.AreEqual(1, far.clip.channels); Assert.AreEqual(1, near.clip.channels);
                Drive(a, 8f, 1f, 0f, 60f);
                Assert.Greater(far.volume, 0f); Assert.AreEqual(0f, near.volume, "a distant tide has no close clicks");
                float distantDense = far.volume;
                Drive(a, 8f, 1f, 1f, 3f);
                Assert.Greater(near.volume, far.volume, "up close the single scrabbles lead");
                Drive(a, 8f, .2f, 0f, 60f);
                Assert.Less(far.volume, distantDense, "a thin horde is quieter than a dense one");
                a.Reset();
                AssertSilent(a);
            }
            finally { a.Dispose(); }
        }
    }
}
