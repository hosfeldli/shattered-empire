using System;
using SE.Runtime.Audio;
using UnityEngine;

namespace SE.Runtime.Horde
{
    /// <summary>
    /// The Blight's sound: recorded sound effects only. fb/tidemass (2026-12-29; the user: "remove all the synth audio and
    /// stick with the audio effects"): every synthesized Blight sound is gone (the screeches, growls, acid spits, roar,
    /// ground tremor, rising body, hive burn, slams, splat, the wave horn, the distant horn and arrival rumble, the
    /// tension bed and the arrival drone), and earlier (the same day: "remove the chittering/screeching noise") the
    /// chitters and the swarm loops. What is left are the recordings under Resources/Audio/Recorded, registered as
    /// positional one-shots (RecordedAudio.Shots, so AudioDirector.Play mixes them like any other sound):
    /// <list type="bullet">
    /// <item>blight_growl (mire_growl_*), and the telegraphs and roars that used synthesized growls: blight_swell,
    /// blight_coil and blight_roar;</item>
    /// <item>blight_spit (mire_hiss_*);</item>
    /// <item>blight_wet, a hit or a death: the carapace crunch (blight_crunch_*);</item>
    /// <item>the Worm's leap, dive and eruption (blight_worm_*: RecordedAudio).</item>
    /// </list>
    /// An event with no recording is silent (no synthesized stand-in): the wave horn and the arrival horn and rumble,
    /// the tension bed and the drone, blight_tremor, blight_rise, blight_burn, blight_slam, blight_blast, blight_breach
    /// and blight_splat. The class keeps its match-lifecycle surface (Update, Drone, Swarm, Arrival, Horn, Fade, Reset)
    /// so the bootstrap's calls stay valid; it owns no audio source now, so there is nothing left to leak between matches.
    /// </summary>
    public sealed class HordeAudio : IDisposable
    {
        static bool registered;
        float bedLevel, farLevel, nearLevel, droneLevel;

        /// <summary>The keys that reuse the recorded growls (they were synthesized growls).</summary>
        public static readonly string[] GrowlKeys = { "blight_swell", "blight_coil", "blight_roar" };

        public HordeAudio() { Register(); }

        /// <summary>Registers the positional one-shots from the recordings (once per process).</summary>
        public static void Register()
        {
            if (registered) return;
            registered = true;
            RecordedAudio.Load();   // first: Load skips itself once any shot is registered
            var shots = RecordedAudio.Shots;
            // a hit or a death cracks a carapace (the recorded crunch)
            if (shots.TryGetValue("blight_crunch", out var crunch) && crunch.Length > 0) shots["blight_wet"] = crunch;
            // the growl telegraphs and the roar of a strain or a Colossus: the recorded growls
            if (shots.TryGetValue("blight_growl", out var growl) && growl.Length > 0)
                foreach (var k in GrowlKeys) shots[k] = growl;
        }

        /// <summary>The registered Blight one-shots (key, clips), for the tests: every clip is a recording.</summary>
        public static System.Collections.Generic.IEnumerable<(string key, AudioClip[] clips)> BlightShots()
        {
            foreach (var kv in RecordedAudio.Shots) if (kv.Key.StartsWith("blight_", StringComparison.Ordinal)) yield return (kv.Key, kv.Value);
        }

        /// <summary>Whether a one-shot key has any sound registered.</summary>
        public static bool HasShot(string key) => RecordedAudio.Shots.ContainsKey(key);

        /// <summary>The wave horn: silent (it was synthesized; no recording replaces it).</summary>
        public void Horn(float volume = 1f) { }

        /// <summary>The tension bed's level (0 calm .. 1 overrun) is still followed; nothing plays (it was synthesized).</summary>
        public void Update(float pressure, float master, float dt, bool hush = false)
        {
            bedLevel = hush ? Mathf.MoveTowards(bedLevel, 0f, dt * .6f) : Mathf.MoveTowards(bedLevel, Mathf.Clamp01(pressure) * master, dt * .25f);
        }

        /// <summary>The swarm's levels (the loops themselves were removed: chittering).</summary>
        public void Swarm(float density, float closeness, float distance, float pan, float master, float dt)
        {
            density = Mathf.Clamp01(density); closeness = Mathf.Clamp01(closeness);
            float far = density * Mathf.Lerp(1f, .4f, Mathf.Clamp01((distance - 20f) / 100f)) * Mathf.Lerp(1f, .6f, closeness);
            float near = Mathf.Sqrt(density) * closeness;
            farLevel = Mathf.MoveTowards(farLevel, far * master, dt * .35f);
            nearLevel = Mathf.MoveTowards(nearLevel, near * master, dt * .6f);
        }

        /// <summary>Outside a Blight match: every level falls to zero.</summary>
        public void Fade(float dt)
        {
            Update(0, 0, dt);
            Swarm(0, 0, 0, 0, 0, dt);
            Drone(0, 0, dt);
        }

        /// <summary>The pre-wave drone's level (silent: it was synthesized).</summary>
        public void Drone(float level, float master, float dt)
        {
            float want = Mathf.Clamp01(level) * master;
            droneLevel = want > droneLevel ? Mathf.MoveTowards(droneLevel, want, dt * .08f) : Mathf.MoveTowards(droneLevel, want, dt * .9f);
        }

        /// <summary>A big wave 12 s out: silent (the distant horn and rumble were synthesized).</summary>
        public void Arrival(float volume = 1f) { }

        /// <summary>Zeroes every level at once (match end, leaving, the menu, a new match).</summary>
        public void Reset() { bedLevel = farLevel = nearLevel = droneLevel = 0; }

        /// <summary>The match-scoped sources: none any more (only positional one-shots through the AudioDirector).</summary>
        public AudioSource[] Sources => Array.Empty<AudioSource>();

        /// <summary>The looping sources: none any more.</summary>
        public AudioSource[] Loops => Array.Empty<AudioSource>();

        public float DroneLevel => droneLevel;

        /// <summary>The current levels (bed, far swarm, near swarm): all zero after Reset.</summary>
        public (float bed, float far, float near) Levels => (bedLevel, farLevel, nearLevel);

        public void Dispose() { Reset(); }
    }
}
