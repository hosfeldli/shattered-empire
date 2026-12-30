using NUnit.Framework;
using SE.Runtime.Horde;
using UnityEngine;

namespace SE.Tests
{
    /// <summary>
    /// The Blight's sound. blightaudio (2026-12-20): nothing of it may outlive a match (its swarm loop once played on
    /// through the menu). fb/tidemass (2026-12-29; the user: "remove all the synth audio and stick with the audio
    /// effects"): it is recorded sound effects only - HordeAudio owns no source and synthesizes nothing; every Blight
    /// one-shot it registers is a file under Resources/Audio/Recorded.
    /// </summary>
    public class BlightAudioTests
    {
        const float Dt = .05f;

        [Test]
        public void ResetAndFadeLeaveNothingAudible()
        {
            var a = new HordeAudio();
            try
            {
                for (float t = 0; t < 6f; t += Dt) { a.Update(1f, 1f, Dt); a.Swarm(1f, .8f, 10f, .3f, 1f, Dt); a.Drone(1f, 1f, Dt); }
                a.Horn(); a.Arrival();
                Assert.AreEqual(0, a.Sources.Length, "no match-scoped source: nothing to leak");
                Assert.AreEqual(0, a.Loops.Length, "no loops: the bed, drone and swarm were synthesized or chittering");
                a.Reset();
                var (bed, far, near) = a.Levels;
                Assert.AreEqual(0f, bed); Assert.AreEqual(0f, far); Assert.AreEqual(0f, near); Assert.AreEqual(0f, a.DroneLevel);
                for (float t = 0; t < 6f; t += Dt) { a.Update(1f, 1f, Dt); a.Swarm(1f, .8f, 10f, .3f, 1f, Dt); }
                for (float t = 0; t < 20f; t += Dt) a.Fade(Dt);
                (bed, far, near) = a.Levels;
                Assert.AreEqual(0f, bed); Assert.AreEqual(0f, far); Assert.AreEqual(0f, near);
            }
            finally { a.Dispose(); }
        }

        [Test]
        public void EveryBlightShotIsARecording()
        {
            HordeAudio.Register();
            int n = 0;
            foreach (var kv in HordeAudio.BlightShots())
            {
                foreach (var c in kv.clips)
                {
                    Assert.IsNotNull(c, kv.key);
                    Assert.IsTrue(Resources.Load<AudioClip>("Audio/Recorded/" + c.name) != null || Resources.Load<AudioClip>("Workshop/Audio/" + c.name) != null, kv.key + ": " + c.name + " is not a recording (synthesized?)");
                    n++;
                }
            }
            Assert.Greater(n, 0, "the recorded growls, hisses, crunches and the Worm");
            foreach (var k in new[] { "blight_screech", "blight_chitter", "blight_shriek", "blight_pounce", "blight_tremor", "blight_rise", "blight_burn", "blight_slam", "blight_blast", "blight_breach", "blight_splat" })
                Assert.IsFalse(HordeAudio.HasShot(k), k + " had only a synthesized sound: it stays silent");
        }
    }
}
