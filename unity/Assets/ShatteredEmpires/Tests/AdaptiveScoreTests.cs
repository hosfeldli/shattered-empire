using NUnit.Framework;
using SE.Core.World;
using SE.Runtime.Audio;
using Unity.Mathematics;
using UnityEngine;

namespace SE.Tests
{
    /// <summary>
    /// fb/music (2026-12-28): the adaptive score follows the fighting near the view. Heavy fighting in view climbs to a
    /// battle layer within seconds; it holds through a short lull (hysteresis) and steps back down to calm only after
    /// the view has been quiet for a while; fighting far from the view does not raise it at all.
    /// </summary>
    public class AdaptiveScoreTests
    {
        const float Dt = .05f;
        GameObject camGo;
        AudioDirector audio;
        WorldModel world;

        [SetUp]
        public void Make()
        {
            camGo = new GameObject("score test camera");
            audio = new AudioDirector(camGo.AddComponent<Camera>());
            world = new WorldModel();
        }

        [TearDown]
        public void Drop() { audio.Dispose(); Object.DestroyImmediate(camGo); }

        void Run(float seconds, System.Action each = null)
        {
            for (float t = 0; t < seconds; t += Dt) { each?.Invoke(); audio.Update(Dt, null, id => null, world, float3.zero, 30f, 0, 0, 0, 0); }
        }

        [Test]
        public void FightingInViewClimbsHoldsAndFallsBackWithHysteresis()
        {
            Run(1f);
            Assume.That(audio.ScoreState.track, Is.Not.Null, "no generated score in Audio/Score");
            Assert.AreEqual(AudioDirector.ScoreLayer.Calm, audio.ScoreState.layer);
            int n = 0;
            Run(8f, () => { if (n++ % 4 == 0) audio.Play("explosion_big", new float3(2, 0, 1), 1f, 6f, 3, 30f); audio.BattleNear = 1.5f; });
            Assert.GreaterOrEqual((int)audio.ScoreState.layer, (int)AudioDirector.ScoreLayer.BattleMed, "heavy fighting in view");
            var peak = audio.ScoreState.layer;
            audio.BattleNear = 0;
            Run(6f);
            Assert.AreEqual(peak, audio.ScoreState.layer, "a short lull keeps the battle layer");
            Run(150f);
            Assert.AreEqual(AudioDirector.ScoreLayer.Calm, audio.ScoreState.layer, "long quiet returns to calm");
        }

        [Test]
        public void FightingFarFromTheViewStaysCalm()
        {
            Run(1f);
            Assume.That(audio.ScoreState.track, Is.Not.Null, "no generated score in Audio/Score");
            int n = 0;
            Run(8f, () => { if (n++ % 4 == 0) audio.Play("explosion_big", new float3(300, 0, 0), 1f, 6f, 3, 30f); });
            Assert.LessOrEqual((int)audio.ScoreState.layer, (int)AudioDirector.ScoreLayer.Tension, "a battle 300 away is not this view's battle");
        }

        [Test]
        public void RecapOverrideTakesTheScoreAndHandsItBack()
        {
            Run(1f);
            Assume.That(audio.ScoreState.track, Is.Not.Null, "no generated score in Audio/Score");
            audio.RecapMusic(true);
            Run(1f);
            Assert.AreEqual("sc_recap", audio.ScoreState.track);
            audio.RecapMusic(false);
            Run(1f);
            StringAssert.StartsWith("sc_calm_", audio.ScoreState.track);
        }
    }
}
