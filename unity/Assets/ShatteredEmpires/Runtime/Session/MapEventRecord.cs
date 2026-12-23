using System.Collections.Generic;
using Newtonsoft.Json.Linq;
using SE.Core.Protocol;

namespace SE.Runtime.Session
{
    /// <summary>
    /// One running map event (Round 4, 2026-12-22; server mapEvents.js mevWire, econ <c>mev</c>, once a second): a storm
    /// that grounds aircraft over a region or the whole map, a flood over a fordable river stretch, or a supply drop on
    /// contested ground. Records are pooled: <see cref="Parse"/> reuses the list's entries.
    /// </summary>
    public sealed class MapEventRecord
    {
        public const int Storm = 0, Flood = 1, Drop = 2;
        public const int Warning = 0, Live = 1;
        public int Id, Kind, Phase;
        /// <summary>Seconds to the next phase when the econ message came (warning: until it breaks; live: until it ends).</summary>
        public float Left;
        public float X, Z;
        /// <summary>Storm: radius in world units (0: the whole map).</summary>
        public float Radius;
        /// <summary>Flood: the hexes under water (a reused buffer, <see cref="TileCount"/> valid).</summary>
        public int[] Tiles = new int[16];
        public int TileCount;
        /// <summary>Drop: what is left in the crate, its resource (true: Energy), whether two sides stand on it, its cache id (-1 before it lands).</summary>
        public int Amount; public bool Energy, Contested; public int Cache = -1;

        /// <summary>Seconds left at realtime <paramref name="now"/> given the message's arrival <paramref name="at"/> (Time.time).</summary>
        public float LeftAt(float now, float at) => Left - (now - at) > 0f ? Left - (now - at) : 0f;

        /// <summary>Fills <paramref name="into"/> from the econ <c>mev</c> array (null or absent: no event).</summary>
        public static void Parse(JArray mev, List<MapEventRecord> into)
        {
            int n = 0;
            if (mev != null)
                foreach (var token in mev)
                {
                    if (!(token is JArray a) || a.Count < 6) continue;
                    if (n >= into.Count) into.Add(new MapEventRecord());
                    var e = into[n++];
                    e.Id = ProtocolDecoder.Int(a[0]); e.Kind = ProtocolDecoder.Int(a[1]); e.Phase = ProtocolDecoder.Int(a[2]);
                    e.Left = ProtocolDecoder.Float(a[3]); e.X = ProtocolDecoder.Float(a[4]); e.Z = ProtocolDecoder.Float(a[5]);
                    e.Radius = 0f; e.TileCount = 0; e.Amount = 0; e.Energy = false; e.Contested = false; e.Cache = -1;
                    if (e.Kind == Storm) e.Radius = a.Count > 6 ? ProtocolDecoder.Float(a[6]) : 0f;
                    else if (e.Kind == Flood && a.Count > 6 && a[6] is JArray tiles)
                    {
                        if (e.Tiles.Length < tiles.Count) e.Tiles = new int[tiles.Count];
                        for (int k = 0; k < tiles.Count; k++) e.Tiles[k] = ProtocolDecoder.Int(tiles[k], -1);
                        e.TileCount = tiles.Count;
                    }
                    else if (e.Kind == Drop && a.Count > 9)
                    {
                        e.Amount = ProtocolDecoder.Int(a[6]); e.Energy = ProtocolDecoder.Int(a[7]) == 1; e.Contested = ProtocolDecoder.Int(a[8]) == 1; e.Cache = ProtocolDecoder.Int(a[9], -1);
                    }
                }
            if (into.Count > n) into.RemoveRange(n, into.Count - n);
        }
    }
}
