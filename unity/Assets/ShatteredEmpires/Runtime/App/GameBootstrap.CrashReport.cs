namespace SE.Runtime.App
{
    /// <summary>
    /// Automatic crash reports (<see cref="CrashReporter"/>, fb/crashreport 2026-12-28): marks the session at start-up,
    /// reports earlier crashes and unclean exits in the background, and feeds the match state once per frame. Benchmarks,
    /// reviews and capture runs are left out (they are killed on purpose and never talk to the live server).
    /// </summary>
    public sealed partial class GameBootstrap
    {
        string crashMode = "";

        bool AutomatedRun => opts.Has("perf") || opts.Has("perf-soak") || opts.Has("review") || opts.Has("fb-shots") || opts.Has("release-shots")
            || opts.Has("audio-probe") || opts.Has("cine-shots") || opts.Get("mode") == "stress";

        void CrashReportStart() => CrashReporter.Begin(opts, serverUrl, this, AutomatedRun);

        void CrashReportFrame(double frameMs)
        {
            if (pendingMode != null && pendingMode != "rejoin-same") crashMode = pendingMode;
            bool live = phase == Phase.Playing && session != null && session.Ready && !session.MatchOver;
            CrashReporter.Frame(frameMs, live, live ? session.Welcome?.Match : null, crashMode, live && session.Spectator);
        }
    }
}
