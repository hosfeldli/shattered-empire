using SE.Core.Protocol;
using SE.Runtime.Effects;
using UnityEngine;

namespace SE.Runtime.App
{
    /// <summary>
    /// The day-night cycle (daynight, 2026-12-23; user: "add a day-night cycle to the game").
    /// <list type="bullet">
    /// <item><b>Server-authoritative.</b> The hour is the server's match clock: defs.DAY_CYCLE { period, day, start } names
    /// the cycle (20 minutes: 16 of daylight with dawn and dusk at its ends, 4 of night; a match starts 90 s after sunrise,
    /// in the morning) and the time is the snapshots' match time (UnitStore.RenderTime, interpolated so the light never
    /// steps), which the server saves with the match. Every player and spectator, a restored save and a rejoin all see the
    /// same hour.</item>
    /// <item><b>Blight.</b> The server sends no cycle in Blight matches (and tutorials): the Blight keeps its own scripted,
    /// wave-driven nights. Should a scripted night ever run with the cycle on, it overrides the cycle (Atmosphere.CycleFrame
    /// eases the cycle back to the day as the scripted night darkens), so the two never stack.</item>
    /// <item><b>Visual only.</b> Night changes no vision or combat.</item>
    /// <item><b>Off switches.</b> Settings, "Day-night cycle" (a fixed day); a -tod launch option (a fixed preset); feedback
    /// captures run with a fixed day unless -daycycle is given; -daytime S pins the clock at S seconds into the cycle.</item>
    /// </list>
    /// </summary>
    public sealed partial class GameBootstrap
    {
        float dayPeriod, dayLength = 960f, dayStart = 90f;
        /// <summary>Captures (-daytime or the daynight group): the clock pinned at this many seconds into the cycle; -1 off.</summary>
        float fbDayTime = -1f;

        /// <summary>At a match's welcome: the cycle the server sends (none in Blight matches, tutorials and older servers).</summary>
        void ReadDayCycle(Newtonsoft.Json.Linq.JToken cycle)
        {
            if (cycle != null && cycle.Type != Newtonsoft.Json.Linq.JTokenType.Object) cycle = null;   // Blight sends DAY_CYCLE: null, a JValue rather than a C# null
            dayPeriod = cycle == null ? 0f : Mathf.Max(0f, ProtocolDecoder.Float(cycle["period"], 0f));
            dayLength = Mathf.Clamp(ProtocolDecoder.Float(cycle?["day"], dayPeriod * .8f), dayPeriod * .2f, dayPeriod * .95f);
            dayStart = ProtocolDecoder.Float(cycle?["start"], 90f);
            fbDayTime = opts.Has("daytime") ? Mathf.Max(0f, opts.Float("daytime", 0f)) : -1f;
        }

        /// <summary>Whether this match's light follows the cycle (or a pinned capture hour).</summary>
        bool DayCycleActive => GameSettings.DayNightCycle && (fbDayTime >= 0f
            || dayPeriod > 0f && !opts.Has("tod") && (!opts.Has("fb-shots") || opts.Has("daycycle")));

        /// <summary>Per frame, before the atmosphere: the cycle's time from the match clock (or -1 for the fixed day).</summary>
        void DayNightFrame()
        {
            if (atmosphere == null) return;
            bool on = phase == Phase.Playing && DayCycleActive;
            float period = dayPeriod > 0f ? dayPeriod : 1200f;
            atmosphere.CyclePeriod = period;
            atmosphere.CycleDay = dayPeriod > 0f ? dayLength : 960f;
            atmosphere.CycleTime = !on ? -1f : fbDayTime >= 0f ? fbDayTime : Mathf.Repeat(session.Units.RenderTime + dayStart, period);
            hud?.SetDayTime(atmosphere.CycleTime, atmosphere.CyclePeriod, atmosphere.CycleDay);
        }
    }
}
