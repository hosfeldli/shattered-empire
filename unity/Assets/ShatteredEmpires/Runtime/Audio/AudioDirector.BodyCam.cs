using UnityEngine;

namespace SE.Runtime.Audio
{
    /// <summary>
    /// Body cam sound (trailer lane 2026-12-24, tools/bodycam-audio.mjs): what the helmet or mount microphone hears of the
    /// unit wearing it, on top of the world heard through the close mic (<see cref="CloseMic"/>). On foot: his breathing,
    /// calm or hard with the effort and the fire around him (BodyCam.Breath); every footfall on earth, snow or rubble with
    /// the kit rattling (BodyCam.Steps); the sleeve and webbing as he moves; his own rifle right by the ear with its action
    /// cycling and the spent case bouncing away. On foot and in vehicles: the squad radio now and then (squelch and garbled
    /// chatter, no words) and static as the view opens and the signal drops. Presentation only, two-dimensional (the
    /// microphone rides on him), under the Effects volume.
    /// </summary>
    public sealed partial class AudioDirector
    {
        AudioSource bcBreathCalm, bcBreathHard;
        readonly AudioSource[] bcVoices = new AudioSource[6];
        int bcNext, bcSteps = int.MinValue;
        bool bcWasOn;
        float bcRadioAt, bcClothAt, bcBreathMix, bcShotAt = -10f;

        AudioSource BcSource()
        {
            var s = bcVoices[bcNext];
            if (s == null)
            {
                s = bcVoices[bcNext] = root.AddComponent<AudioSource>();
                s.playOnAwake = false; s.spatialBlend = 0f; s.priority = 8; s.dopplerLevel = 0f; s.reverbZoneMix = 0f;
            }
            bcNext = (bcNext + 1) % bcVoices.Length;
            return s;
        }

        void BcPlay(string key, float volume, float delay = 0f, float pitch = 1f)
        {
            if (!RecordedAudio.Shots.TryGetValue(key, out var clips) || clips.Length == 0) return;
            var s = BcSource();
            s.Stop();
            s.clip = clips[rng.Next(clips.Length)];
            s.volume = Mathf.Clamp01(volume * Effects * Master);
            s.pitch = pitch * (.96f + (float)rng.NextDouble() * .08f);
            if (delay > 0f) s.PlayDelayed(delay); else s.Play();
        }

        AudioSource BcLoop(string key)
        {
            if (!RecordedAudio.Loops.TryGetValue(key, out var clip)) return null;
            var s = root.AddComponent<AudioSource>();
            s.playOnAwake = false; s.spatialBlend = 0f; s.loop = true; s.clip = clip; s.volume = 0f; s.priority = 8; s.reverbZoneMix = 0f;
            return s;
        }

        /// <summary>
        /// Per frame from GameBootstrap.BodyCamPresent. <paramref name="on"/>: a unit's view is shown and live;
        /// <paramref name="category"/> 0 on foot, 1 ground vehicle, 2 aircraft; <paramref name="breath"/> effort 0..1;
        /// <paramref name="steps"/> the footfall counter and <paramref name="stepStrength"/> the last one's weight;
        /// <paramref name="staticBurst"/> the signal opened or dropped this frame; <paramref name="snow"/> snow cover 0..1 at the eye.
        /// </summary>
        public void BodyCam(bool on, int category, float breath, int steps, float stepStrength, bool staticBurst, float snow, float dt)
        {
            if (staticBurst) BcPlay("bc_static", .42f);
            if (bcBreathCalm == null) { bcBreathCalm = BcLoop("bc_breath_calm"); bcBreathHard = BcLoop("bc_breath_hard"); }
            bool foot = on && category == 0;
            if (on && !bcWasOn) { bcSteps = steps; bcRadioAt = time + 2.5f + (float)rng.NextDouble() * 3f; bcClothAt = time + .3f; }
            bcWasOn = on;
            // breathing: the calm loop fades into the hard one with the effort (eased, so a single shot does not gasp)
            bcBreathMix = Mathf.MoveTowards(bcBreathMix, foot ? Mathf.Clamp01(breath) : 0f, dt * .6f);
            float g = foot ? Effects * Master : 0f;
            BcBed(bcBreathCalm, g * .20f * (1f - bcBreathMix), dt);
            BcBed(bcBreathHard, g * .26f * bcBreathMix, dt);
            if (!on) return;
            if (foot && steps != bcSteps)
            {
                bcSteps = steps;
                string ground = snow > .35f ? "bc_step_snow" : urbanEcho > .45f ? "bc_step_hard" : "bc_step_soil";
                BcPlay(ground, .16f + .22f * Mathf.Clamp01(stepStrength), 0f, .9f + (float)rng.NextDouble() * .2f);
                if (time >= bcClothAt && rng.NextDouble() < .35) { BcPlay("bc_cloth", .12f, .05f); bcClothAt = time + 1.2f; }
            }
            // the squad net: a call now and then, more often while the fighting is close
            if (category != 2 && time >= bcRadioAt)
            {
                BcPlay("bc_radio", .30f);
                bcRadioAt = time + Mathf.Lerp(22f, 9f, Mathf.Clamp01(battleHeat)) * (.7f + (float)rng.NextDouble() * .6f);
            }
        }

        void BcBed(AudioSource s, float target, float dt)
        {
            if (s == null) return;
            s.volume = Mathf.MoveTowards(s.volume, target, dt * .8f);
            if (s.volume > .001f && !s.isPlaying) { s.time = (float)rng.NextDouble() * s.clip.length * .9f; s.Play(); }
            else if (s.volume <= .001f && s.isPlaying) s.Stop();
        }

        /// <summary>The viewed unit fired (UnitRenderer.ShotNoted): on foot his own rifle right by the ear, its action and
        /// the spent case; the world's own report of the shot still plays from the unit as always.</summary>
        public void BodyCamShot(int category, string unitType)
        {
            if (category != 0 || time - bcShotAt < .12f) return;
            bcShotAt = time;
            BcPlay(unitType == "sniper" ? "bc_rifle_close_heavy" : "bc_rifle_close", .42f);
            BcPlay("bc_rifle_mech", .30f, .045f);
            if (rng.NextDouble() < .25) BcPlay("bc_cloth", .1f, .2f);
        }
    }
}
