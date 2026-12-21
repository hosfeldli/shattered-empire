using System.Collections;
using System.IO;
using System.Text;
using UnityEngine;

namespace SE.Runtime.App
{
    /// <summary>
    /// -audio-probe FILE (blightaudio 2026-12-20, a dev check of the match-scoped sound; inert without the option). Plays a
    /// Blight match (the 'fbmire' staging on a local server: -server ws://127.0.0.1:PORT/ws), looks at the nearest mass for
    /// a while, leaves to the menu the way the Leave button does, then starts an ordinary sandbox battle. At each step it
    /// writes every playing, audible AudioSource (and the Blight's own levels) to FILE, then quits.
    /// </summary>
    public sealed partial class GameBootstrap
    {
        readonly StringBuilder audioProbeLog = new StringBuilder();

        /// <summary>Awake: -audio-probe implies a sandbox on seed 3 with the Mire staging and the Blight.</summary>
        void PrepareAudioProbe()
        {
            if (!opts.Has("audio-probe")) return;
            opts.Default("mode", "sandbox");
            opts.Default("seed", "3");
            opts.Default("battle", "fbmire");
            opts.Default("objective", "horde");
        }

        IEnumerator AudioProbe()
        {
            string file = opts.Get("audio-probe");
            if (string.IsNullOrEmpty(file) || file == "1") file = Path.Combine(Application.persistentDataPath, "audio-probe.txt");
            float t0 = Time.realtimeSinceStartup;
            while (!(phase == Phase.Playing && hordeState.Active && hordeState.Live > 0) && Time.realtimeSinceStartup - t0 < 240f) yield return null;
            yield return new WaitForSecondsRealtime(20f);
            ProbeSnap("0 Blight match, the starting view");
            if (hordeState.Threats.Count > 0 && session.World.Ready)
            {
                var t = hordeState.Threats[0];
                rts.FocusTile(session.World.Grid.TileAt(t.X, t.Z), 14f);
            }
            yield return new WaitForSecondsRealtime(8f);
            ProbeSnap("1 Blight match, at the nearest mass");
            ShowMenu("");   // leaving the match (the Leave and post-match paths end here)
            yield return new WaitForSecondsRealtime(.5f);
            ProbeSnap("2 menu, 0.5 s after leaving");
            yield return new WaitForSecondsRealtime(6f);
            ProbeSnap("3 menu, 6.5 s after leaving");
            opts.Remove("battle"); opts.Remove("objective");
            StartMatch("sandbox", "");   // an ordinary battle (the 'mixed' staging), no Blight
            t0 = Time.realtimeSinceStartup;
            while (!(phase == Phase.Playing && session.Snapshots > 20) && Time.realtimeSinceStartup - t0 < 180f) yield return null;
            yield return new WaitForSecondsRealtime(2f);
            ProbeSnap("4 normal match, 2 s in");
            yield return new WaitForSecondsRealtime(18f);
            ProbeSnap("5 normal match, 20 s in");
            File.WriteAllText(file, audioProbeLog.ToString());
            Debug.Log("audio-probe: written " + file);
            yield return new WaitForSecondsRealtime(.5f);
            Application.Quit();
        }

        void ProbeSnap(string label)
        {
            var log = audioProbeLog;
            log.AppendLine($"== {label} (t {Time.realtimeSinceStartup:0} s; phase {phase}; Blight active {hordeState.Active}, live {hordeState.Live}, threats {hordeState.Threats.Count})");
            int n = 0;
            foreach (var s in UnityEngine.Object.FindObjectsByType<AudioSource>(FindObjectsInactive.Exclude, FindObjectsSortMode.None))
            {
                if (!s.isPlaying || s.volume < .0005f) continue;
                n++;
                log.AppendLine($"   {s.gameObject.name,-34} {(s.clip != null ? s.clip.name : "(one-shot)"),-26} vol {s.volume:0.000}");
            }
            log.AppendLine($"   audible sources: {n}");
            if (hordeAudio != null)
            {
                var (bed, far, near) = hordeAudio.Levels;
                var sb = new StringBuilder();
                foreach (var s in hordeAudio.Sources) if (s != null) sb.Append($" {(s.clip != null ? s.clip.name : "horn")}:{(s.isPlaying ? "playing" : "stopped")}@{s.volume:0.000}");
                log.AppendLine($"   Blight levels bed {bed:0.000} far {far:0.000} near {near:0.000};{sb}");
            }
            if (audioDirector != null)
            {
                var (voices, engines, beds) = audioDirector.MatchAudioState();
                log.AppendLine($"   world: voices {voices}, engines {engines}, match beds volume {beds:0.000}");
            }
            Debug.Log("audio-probe " + label);
        }
    }
}
