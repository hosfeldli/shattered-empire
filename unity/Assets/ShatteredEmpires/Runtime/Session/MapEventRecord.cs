using System.Collections.Generic;
using Newtonsoft.Json.Linq;
using SE.Core.Protocol;

namespace SE.Runtime.Session
{
    /// <summary>
    /// One running map event (Round 4, 2026-12-22; server mapEvents.js mevWire, econ <c>mev</c>, once a second): a storm
    /// that grounds aircraft over a region or the whole map. (The flood and the supply drop were removed 2026-12-28; the
    /// storm is the only kind left.) Records are pooled: <see cref="Parse"/> reuses the list's entries.
    /// </summary>
    public sealed class MapEventRecord
    {
        public const int Storm = 0;
        public const int Warning = 0, Live = 1;
        public int Id, Kind, Phase;
        /// <summary>Seconds to the next phase when the econ message came (warning: until it breaks; live: until it ends).</summary>
        public float Left;
        public float X, Z;
        /// <summary>Storm: radius in world units (0: the whole map).</summary>
        public float Radius;

        /// <summary>Seconds left at realtime <paramref name="now"/> given the message's arrival <paramref name="at"/> (Time.time).</summary>
        public float LeftAt(float now, float at) => Left - (now - at) > 0f ? Left - (now - at) : 0f;

        /// <summary>Fills <paramref name="into"/> from the econ <c>mev</c> array (null or absent: no event). Unknown kinds are skipped.</summary>
        public static void Parse(JArray mev, List<MapEventRecord> into)
        {
            int n = 0;
            if (mev != null)
                foreach (var token in mev)
                {
                    if (!(token is JArray a) || a.Count < 6 || ProtocolDecoder.Int(a[1]) != Storm) continue;
                    if (n >= into.Count) into.Add(new MapEventRecord());
                    var e = into[n++];
                    e.Id = ProtocolDecoder.Int(a[0]); e.Kind = Storm; e.Phase = ProtocolDecoder.Int(a[2]);
                    e.Left = ProtocolDecoder.Float(a[3]); e.X = ProtocolDecoder.Float(a[4]); e.Z = ProtocolDecoder.Float(a[5]);
                    e.Radius = a.Count > 6 ? ProtocolDecoder.Float(a[6]) : 0f;
                }
            if (into.Count > n) into.RemoveRange(n, into.Count - n);
        }
    }
}
