using System.Collections;
using System.IO;
using Newtonsoft.Json.Linq;
using SE.Runtime.CameraControl;
using UnityEngine;

namespace SE.Runtime.App
{
    /// <summary>
    /// Capture for the battle camera and the match recap (fb/cinecam, 2026-12-28; dev only, nothing in normal play).
    ///   -cine-shots DIR -cine-kind live     an AI-vs-AI observer match (-mode observe on a local -server): the match runs at
    ///                                       speed 4 for -cine-wait real minutes (default 5), then the battle camera films it
    ///                                       at speed 1 for -cine-seconds (default 90)
    ///   -cine-shots DIR -cine-kind recap    the 'fbrecap' sandbox staging (three real fights, the match ends at 84 s), then
    ///                                       the recap plays to its end
    /// Frames are the presented window (interface included) as JPEG at -cine-fps (default 10) real frames a second,
    /// frame_00000.jpg on; every shot and caption is logged as "CINE-SHOTS ..." lines, and the player quits when done.
    /// </summary>
    public sealed partial class GameBootstrap
    {
        bool cineShotsStarted, cineShotsCapturing;

        void PrepareCineShots()
        {
            if (!opts.Has("cine-shots")) return;
            if (opts.Get("cine-kind", "live") == "recap")
            {
                opts.Default("mode", "sandbox");
                opts.Default("seed", "3");
                opts.Default("battle", "fbrecap");   // three real fights, then the recap with its footage (devReportScenario.js stageRecap)
            }
            else opts.Default("mode", "observe");
        }

        void StepCineShots()
        {
            if (cineShotsStarted || !opts.Has("cine-shots")) return;
            if (phase != Phase.Playing || session.Snapshots < 8) return;
            cineShotsStarted = true;
            StartCoroutine(CineShots());
        }

        IEnumerator CineShots()
        {
            string dir = opts.Get("cine-shots");
            Directory.CreateDirectory(dir);
            bool recap = opts.Get("cine-kind", "live") == "recap";
            float fps = Mathf.Clamp(opts.Float("cine-fps", 10f), 1f, 30f);
            while (terrain.DirtyCount > 0 || descentT >= 0) yield return null;
            if (recap)
            {
                Debug.Log("CINE-SHOTS recap: waiting for the staged match to end");
                while (!session.MatchOver || hud?.OverReport == null) yield return null;
                yield return new WaitForSecondsRealtime(1.5f);
                var report = hud.OverReport;
                if (!(report["recap"] is JObject script)) { Debug.Log("CINE-SHOTS recap: the report carries no recap"); CineQuit(); yield break; }
                Debug.Log("CINE-SHOTS recap script " + script.ToString(Newtonsoft.Json.Formatting.None));
                bool done = false;
                StartRecap(script, report, () => done = true);
                cineShotsCapturing = true;
                yield return CineCapture(dir, fps, () => done || !recapActive, 150f);
            }
            else
            {
                float wait = Mathf.Max(0f, opts.Float("cine-wait", 5f)) * 60f;
                if (session.Spectator) session.Net?.ObserverCommand(new JObject { ["c"] = "speed", ["speed"] = 4 });
                Debug.Log($"CINE-SHOTS live: {wait / 60f:0.#} real minutes for the match to develop");
                float until = Time.realtimeSinceStartup + wait;
                while (Time.realtimeSinceStartup < until) yield return null;
                if (session.Spectator) session.Net?.ObserverCommand(new JObject { ["c"] = "speed", ["speed"] = 1 });
                yield return new WaitForSecondsRealtime(1f);
                cineShotsCapturing = true;
                ToggleBattleCam();
                float seconds = Mathf.Max(10f, opts.Float("cine-seconds", 90f));
                float end = Time.realtimeSinceStartup + seconds;
                yield return CineCapture(dir, fps, () => Time.realtimeSinceStartup >= end || !battleCam.Active, seconds + 5f);
                StopBattleCam();
            }
            cineShotsCapturing = false;
            File.WriteAllText(Path.Combine(dir, "cine_done.txt"), "done");
            CineQuit();
        }

        void CineQuit() { if (!Application.isEditor) Application.Quit(); }

        IEnumerator CineCapture(string dir, float fps, System.Func<bool> finished, float limit)
        {
            int frame = 0, serial = -1;
            BattleCam.Shot lastShot = (BattleCam.Shot)(-1);
            float start = Time.realtimeSinceStartup, next = start;
            while (!finished() && Time.realtimeSinceStartup - start < limit)
            {
                yield return new WaitForEndOfFrame();
                if (battleCam.Current != lastShot || battleCam.CaptionSerial != serial)
                {
                    lastShot = battleCam.Current; serial = battleCam.CaptionSerial;
                    Debug.Log($"CINE-SHOTS t={Time.realtimeSinceStartup - start:0.0} frame={frame} shot={lastShot} caption=\"{battleCam.Caption}\" sub=\"{battleCam.SubCaption}\" at={battleCam.Subject0} d={rts.Distance:0.0} pitch={rts.PitchOverride:0} fov={rts.Cam.fieldOfView:0}");
                }
                if (Time.realtimeSinceStartup >= next)
                {
                    next += 1f / fps;
                    if (next < Time.realtimeSinceStartup) next = Time.realtimeSinceStartup + 1f / fps;   // a slow frame: no burst after it
                    var tex = ScreenCapture.CaptureScreenshotAsTexture();
                    File.WriteAllBytes(Path.Combine(dir, $"frame_{frame++:00000}.jpg"), tex.EncodeToJPG(82));
                    Destroy(tex);
                }
                yield return null;
            }
            Debug.Log($"CINE-SHOTS captured {frame} frames in {Time.realtimeSinceStartup - start:0.0} s");
        }
    }
}
