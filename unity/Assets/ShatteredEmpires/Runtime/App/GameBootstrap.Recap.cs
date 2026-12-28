using System.Collections.Generic;
using Newtonsoft.Json.Linq;
using SE.Core.Protocol;
using SE.Runtime.CameraControl;
using SE.Runtime.Input;
using SE.Runtime.Military;
using UnityEngine;

namespace SE.Runtime.App
{
    /// <summary>
    /// The match recap (fb/cinecam, 2026-12-28; user: "an end of match summary cinematic using AI and played moves"). The
    /// game-over report carries the server director's cut (server/sim/matchRecap.js: chapters of beats, each a moment of
    /// the match with its place, caption, the AI's intent behind it and a shot type). This plays it: a title card, then for
    /// each chapter a card (its name, what happened in it, the army and income curves drawn up to its end) and its beats
    /// filmed by the battle camera (Camera/BattleCam.cs Play), with the caption over each shot, and the result to close. A
    /// beat with recorded footage replays the real units fighting there (GameBootstrap.RecapFootage.cs, the server's
    /// matchReplay.js); one without is filmed over the map as the match left it (the server reveals the whole map at the
    /// end). The trailer score plays under it (AudioDirector.PlayMusic).
    /// Started from the post-match card ("Watch the match recap") or, for a spectator, on its own when the match ends
    /// (Settings › Camera). Any key or click ends it and opens the post-match card.
    /// </summary>
    public sealed partial class GameBootstrap
    {
        const float RecapTitle = 4f, RecapCard = 3.4f, RecapOutro = 5.5f;
        bool recapActive;
        JObject recapScript, recapReport;
        System.Action recapDone;
        readonly List<(int kind, int chapter, int beat)> recapItems = new List<(int, int, int)>();   // kind 0 title, 1 card, 2 beat, 3 outro
        int recapIndex;
        float recapItemEnd, recapStartedAt;

        void StartRecap(JObject recap, JObject report, System.Action done)
        {
            if (recap == null || !session.Ready || !(recap["chapters"] is JArray chapters) || chapters.Count == 0) { done?.Invoke(); return; }
            if (battleCam.Active) StopBattleCam();
            if (BodyCamViewing) bodyCam.Exit(session.Units, units);
            recapScript = recap; recapReport = report; recapDone = done;
            RecapFetch(recap);   // the beats' footage (GameBootstrap.RecapFootage.cs)
            recapItems.Clear();
            recapItems.Add((0, -1, -1));
            for (int c = 0; c < chapters.Count; c++)
            {
                if (!(chapters[c]?["beats"] is JArray beats) || beats.Count == 0) continue;
                recapItems.Add((1, c, -1));
                for (int b = 0; b < beats.Count; b++) recapItems.Add((2, c, b));
            }
            recapItems.Add((3, -1, -1));
            battleCam.Bind(session.World);
            battleCam.Begin(rts, session.World, time, true);
            recapActive = true; recapIndex = -1; recapItemEnd = 0f; recapStartedAt = time;
            hud?.SetCinematic(true, true);
            audioDirector?.PlayMusic(true);
            audioDirector?.CinematicDynamics(1f);
            NextRecapItem();
        }

        void EndRecap(bool finished = true)
        {
            if (!recapActive) return;
            recapActive = false;
            recapAskSerial++; ReelEnd();
            battleCam.End();
            UnitRenderer.HideOverlays = false;
            hud?.CineCardHide();
            hud?.SetCinematic(false, false);
            audioDirector?.PlayMusic(false);
            var done = recapDone; recapDone = null;
            if (finished) done?.Invoke();
        }

        JObject RecapBeat(int chapter, int beat) => (recapScript?["chapters"] as JArray)?[chapter]?["beats"]?[beat] as JObject;

        /// <summary>The map point of a beat's hex (or of the first beat of a chapter), false when it has none.</summary>
        bool RecapPoint(int tile, out float x, out float z)
        {
            var g = session.World.Grid;
            if (tile >= 0 && tile < g.N) { x = g.CenterX(tile); z = g.CenterZ(tile); return true; }
            x = z = 0f; return false;
        }

        static BattleCam.Shot RecapShot(string s) => s == "track" ? BattleCam.Shot.Track : s == "orbit" ? BattleCam.Shot.Orbit
            : s == "command" ? BattleCam.Shot.Command : s == "strike" ? BattleCam.Shot.Strike : BattleCam.Shot.Wide;

        /// <summary>A beat's first heading: varied per place, the same every viewing.</summary>
        static float RecapYaw(int tile) => (tile * 47 + 20) % 360;

        void NextRecapItem()
        {
            recapIndex++;
            if (recapIndex >= recapItems.Count) { EndRecap(); return; }
            var (kind, chapter, beat) = recapItems[recapIndex];
            var chapters = recapScript["chapters"] as JArray;
            float end = ProtocolDecoder.Float(recapScript["end"], session.Units.NewestTime);
            switch (kind)
            {
                case 0:
                {
                    ReelEnd();
                    // the title over a wide establishing shot of the first beat's ground
                    var first = RecapBeat(recapItems.Count > 2 ? recapItems[2].chapter : 0, 0);
                    if (first != null && RecapPoint(ProtocolDecoder.Int(first["k"], -1), out float x, out float z))
                        battleCam.Play(x, z, BattleCam.Shot.Wide, RecapTitle + RecapCard, time, true, RecapYaw(ProtocolDecoder.Int(first["k"], -1)) + 40f);
                    var title = recapScript["title"] as JObject;
                    hud?.CineCard("", ProtocolDecoder.Str(title?["cap"], "Match recap").ToUpperInvariant(), ProtocolDecoder.Str(title?["sub"], ""), null, -1f, true);
                    recapItemEnd = time + RecapTitle;
                    break;
                }
                case 1:
                {
                    ReelEnd();
                    var ch = chapters[chapter] as JObject;
                    // the chapter's first beat, wide, under its card (the beat then pushes in from here)
                    var b0 = RecapBeat(chapter, 0);
                    int k0 = ProtocolDecoder.Int(b0?["k"], -1);
                    if (RecapPoint(k0, out float x, out float z)) battleCam.Play(x, z, BattleCam.Shot.Wide, RecapCard + .6f, time, true, RecapYaw(k0) + 25f);
                    int n = 0; for (int i = 0; i <= chapter && i < chapters.Count; i++) if (chapters[i]?["beats"] is JArray bs && bs.Count > 0) n++;
                    float t0 = ProtocolDecoder.Float(ch?["t0"]), t1 = ProtocolDecoder.Float(ch?["t1"], end);
                    string span = $"minutes {Mathf.Max(0, Mathf.FloorToInt(t0 / 60f))}–{Mathf.Max(1, Mathf.CeilToInt(t1 / 60f))}";
                    string sub = ProtocolDecoder.Str(ch?["sub"], "");
                    hud?.CineCard("CHAPTER " + n, ProtocolDecoder.Str(ch?["n"], ""), sub.Length > 0 ? sub + "  ·  " + span : span, recapReport, t1, false);
                    hud?.CineCaption("", "", 0f);
                    recapItemEnd = time + RecapCard;
                    break;
                }
                case 2:
                {
                    var b = RecapBeat(chapter, beat);
                    int k = ProtocolDecoder.Int(b?["k"], -1);
                    float d = Mathf.Clamp(ProtocolDecoder.Float(b?["d"], 7f), 3f, 14f);
                    hud?.CineCardHide();
                    // the real footage of the moment when the server recorded it, else the final map
                    if (ReelBegin(b, out float rx, out float rz)) battleCam.Play(rx, rz, RecapShot(ProtocolDecoder.Str(b?["shot"], "wide")), d, time, true, RecapYaw(k));
                    else if (RecapPoint(k, out float x, out float z))
                    {
                        // from the chapter card's wide shot of the same ground: a glide in; otherwise a cut
                        bool glide = beat == 0;
                        battleCam.Play(x, z, RecapShot(ProtocolDecoder.Str(b?["shot"], "wide")), d, time, !glide, RecapYaw(k));
                    }
                    hud?.CineCaption(ProtocolDecoder.Str(b?["cap"], ""), ProtocolDecoder.Str(b?["sub"], ""), d - .4f);
                    recapItemEnd = time + d;
                    break;
                }
                default:
                {
                    ReelEnd();
                    var outro = recapScript["outro"] as JObject;
                    int k = ProtocolDecoder.Int(outro?["k"], -1);
                    if (RecapPoint(k, out float x, out float z)) battleCam.Play(x, z, BattleCam.Shot.Command, RecapOutro + 1f, time, true);
                    hud?.CineCaption("", "", 0f);
                    hud?.CineCard("", ProtocolDecoder.Str(outro?["cap"], "Match complete").ToUpperInvariant(), ProtocolDecoder.Str(outro?["sub"], ""), recapReport, end, true);
                    recapItemEnd = time + RecapOutro;
                    break;
                }
            }
        }

        /// <summary>StepBattleCam while the recap plays: the next item on time, any input ends it, the shot and the interface.</summary>
        void StepRecap(float dt, bool playing)
        {
            if (!playing || !session.Ready) { EndRecap(false); return; }
            if (time - recapStartedAt > .6f && !cineShotsCapturing && (InputFacade.AnyKeyDown || InputFacade.LeftDown || InputFacade.RightDown))
            {
                battleCamInputFrame = Time.frameCount;
                if (InputFacade.Pressed(KeyCode.Escape)) commander.EscapeFrame = Time.frameCount;
                EndRecap();
                return;
            }
            RecapAsksStep();
            if (time >= recapItemEnd) NextRecapItem();
            if (!recapActive) return;
            ReelStep(dt);
            battleCam.Step(dt, time);
            UnitRenderer.HideOverlays = true;
            hud?.SetCinematic(true, true);
            hud?.CineFade(battleCam.Fade);
        }
    }
}
