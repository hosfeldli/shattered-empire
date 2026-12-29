using System;
using System.Collections;
using System.IO;
using System.Text;
using SE.Runtime.Audio;
using Unity.Mathematics;
using UnityEngine;

namespace SE.Runtime.App
{
    /// <summary>
    /// -music-shots DIR [-music-scene menu|war|mire] (fb/music 2026-12-28, a dev capture; inert without the option). Records
    /// the final mix (MixRecorder, WAV per segment) and logs the adaptive score's state each second, with wall-clock
    /// segment marks so an external screen recording can be cut to match:
    /// <list type="bullet">
    /// <item>menu: 25 s on the title screen.</item>
    /// <item>war: a sandbox battle (the 'mixed' staging): 25 s over quiet ground 70 map units away, a 20 s pan from there
    /// to the fighting, 30 s over the battle.</item>
    /// <item>mire: a Blight match (the 'fbmire' staging): waits for a wave, then 35 s over the nearest mass.</item>
    /// </list>
    /// Quits when done.
    /// </summary>
    public sealed partial class GameBootstrap
    {
        readonly StringBuilder musicShotsLog = new StringBuilder();

        void PrepareMusicShots()
        {
            if (!opts.Has("music-shots")) return;
            string scene = opts.Get("music-scene");
            if (scene == "mire") { opts.Default("mode", "sandbox"); opts.Default("seed", "3"); opts.Default("battle", "fbmire"); opts.Default("objective", "horde"); }
            else if (scene != "menu") { opts.Default("mode", "sandbox"); opts.Default("seed", "3"); }
        }

        IEnumerator MusicShots()
        {
            string dir = opts.Get("music-shots");
            if (string.IsNullOrEmpty(dir) || dir == "1") dir = Path.Combine(Application.persistentDataPath, "music-shots");
            Directory.CreateDirectory(dir);
            string scene = opts.Get("music-scene"); if (string.IsNullOrEmpty(scene)) scene = "war";
            while (audioDirector == null) yield return null;
            var rec = audioDirector.ListenerObject.AddComponent<MixRecorder>();
            float t0 = Time.realtimeSinceStartup;
            if (scene == "menu")
            {
                yield return new WaitForSecondsRealtime(3f);
                yield return Segment(rec, dir, "menu", 25f, null);
            }
            else
            {
                while (!(phase == Phase.Playing && session.Snapshots > 20) && Time.realtimeSinceStartup - t0 < 240f) yield return null;
                rts.UserControl = false;
                if (scene == "mire")
                {
                    t0 = Time.realtimeSinceStartup;
                    while (!(hordeState.Phase == SE.Runtime.Horde.HordeState.Wave && hordeState.Live > 20 && hordeState.Threats.Count > 0) && Time.realtimeSinceStartup - t0 < 300f) yield return null;
                    yield return new WaitForSecondsRealtime(4f);
                    if (hordeState.Threats.Count > 0) { var t = hordeState.Threats[0]; rts.Focus = new Vector3(t.X, rts.Focus.y, t.Z); rts.Distance = rts.TargetDistance = 22f; }
                    yield return Segment(rec, dir, "mire_wave", 35f, () =>
                    {
                        if (hordeState.Threats.Count == 0) return;
                        var t = hordeState.Threats[0];
                        rts.Focus = Vector3.Lerp(rts.Focus, new Vector3(t.X, rts.Focus.y, t.Z), Time.unscaledDeltaTime * .4f);
                    });
                }
                else
                {
                    // let the staged fight start, then find it: the hottest unit position by the effects' battle heat
                    yield return new WaitForSecondsRealtime(20f);
                    Vector3 battle = rts.Focus; float hottest = -1f;
                    for (int s = 0; s < session.Units.SlotCount; s += 3)
                    {
                        var u = session.Units.Records[s];   // a copy: no ref locals in an iterator
                        if (!u.InUse || !units.TryGetPosition(session.Units, u.Id, out var xz)) continue;
                        float h = fx.BattleIntensityNear(new float3(xz.x, 0, xz.y), 6f);
                        if (h > hottest) { hottest = h; battle = new Vector3(xz.x, rts.Focus.y, xz.y); }
                    }
                    // quiet ground ~70 units away, on land
                    var w = session.World; Vector3 quiet = battle;
                    foreach (var dir2 in new[] { new Vector2(1, 0), new Vector2(-1, 0), new Vector2(0, 1), new Vector2(0, -1), new Vector2(.7f, .7f), new Vector2(-.7f, -.7f) })
                    {
                        var q = battle + new Vector3(dir2.x, 0, dir2.y) * 70f;
                        int tile = w.Grid.TileAt(q.x, q.z);
                        if (tile >= 0 && !w.IsSea(tile)) { quiet = q; break; }
                    }
                    musicShotsLog.AppendLine($"battle {battle.x:F1},{battle.z:F1} heat {hottest:F2}  quiet {quiet.x:F1},{quiet.z:F1}");
                    rts.Focus = quiet; rts.Distance = rts.TargetDistance = 22f;
                    yield return new WaitForSecondsRealtime(4f);
                    yield return Segment(rec, dir, "quiet", 25f, () => rts.Focus = quiet);
                    float start = Time.realtimeSinceStartup;
                    yield return Segment(rec, dir, "pan_to_battle", 20f, () =>
                    {
                        float k = Mathf.SmoothStep(0, 1, Mathf.Clamp01((Time.realtimeSinceStartup - start) / 18f));
                        rts.Focus = Vector3.Lerp(quiet, battle, k); rts.Distance = rts.TargetDistance = Mathf.Lerp(22f, 18f, k);
                    });
                    yield return Segment(rec, dir, "battle", 30f, () => rts.Focus = battle);
                }
            }
            File.WriteAllText(Path.Combine(dir, "music-shots-" + scene + ".log"), musicShotsLog.ToString());
            Debug.Log("music-shots: done " + dir);
            yield return new WaitForSecondsRealtime(.5f);
            Application.Quit();
        }

        IEnumerator Segment(MixRecorder rec, string dir, string name, float seconds, Action each)
        {
            musicShotsLog.AppendLine($"seg {name} utc {DateTime.UtcNow:O}");
            rec.Begin(Path.Combine(dir, name + ".wav"));
            float t0 = Time.realtimeSinceStartup, next = 0f;
            while (Time.realtimeSinceStartup - t0 < seconds)
            {
                each?.Invoke();
                float t = Time.realtimeSinceStartup - t0;
                if (t >= next)
                {
                    next += 1f;
                    var (layer, region, intensity, track) = audioDirector.ScoreState;
                    var (voices, engines, beds) = audioDirector.MatchAudioState();
                    musicShotsLog.AppendLine($"t {name} {t:F0} layer {layer} region {region} intensity {intensity:F2} track {track} battleNear {audioDirector.BattleNear:F2} voices {voices} engines {engines} focus {rts.Focus.x:F0},{rts.Focus.z:F0}");
                }
                yield return null;
            }
            rec.End();
            musicShotsLog.AppendLine($"end {name} utc {DateTime.UtcNow:O}");
        }
    }
}
