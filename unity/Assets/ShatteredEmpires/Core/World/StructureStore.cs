using System.Collections.Generic;
using SE.Core.Protocol;

namespace SE.Core.World
{
    /// <summary>
    /// Buildings and cities as last reported, with change detection by render cell. Production values,
    /// staffing and other state that does not change how a building looks never dirty a cell, so a
    /// building completing or a district changing rebuilds one cell, never a whole city.
    /// </summary>
    public sealed class StructureStore
    {
        public readonly Dictionary<int, BuildingRecord> Buildings = new Dictionary<int, BuildingRecord>();
        public readonly Dictionary<int, CityRecord> Cities = new Dictionary<int, CityRecord>();
        readonly Dictionary<int, long> visualKey = new Dictionary<int, long>();
        readonly HashSet<int> seen = new HashSet<int>();
        readonly List<int> gone = new List<int>();
        public int Revision { get; private set; }
        /// <summary>The civilization's era drives every building's architecture (0 Reclamation .. 4 Advanced Systems).</summary>
        public readonly Dictionary<int, int> CivAge = new Dictionary<int, int>();
        /// <summary>R23: buildings whose level or tier went up since the last drain (the client flashes them); the reader clears it.</summary>
        public readonly List<int> Upgraded = new List<int>();

        /// <summary>R23: an upgrade finished: the same building, seen live, a level or tier higher.</summary>
        void NoteUpgrade(in BuildingRecord prev, in BuildingRecord b)
        {
            if (b.Done && prev.Done && !b.Memory && !prev.Memory && b.Owner == prev.Owner && (b.Level > prev.Level || (b.Tier > prev.Tier && b.Type == "town")) && Upgraded.Count < 32)
                Upgraded.Add(b.Id);
        }

        public void Clear()
        {
            Buildings.Clear(); Cities.Clear(); visualKey.Clear(); CivAge.Clear(); Upgraded.Clear();
            Revision++;
        }

        /// <summary>R37/R41: the visual key of a building as last applied (<see cref="VisualKey"/> of its current record).</summary>
        public bool TryGetVisualKey(int id, out long key) => visualKey.TryGetValue(id, out key);

        /// <summary>What a building looks like, packed: anything outside this key is not visual.</summary>
        /// <summary>Damage band of a building (target spec §8.3): 0 intact (85–100%), 1 light (60–85), 2 heavy (35–60), 3 critical (below 35).</summary>
        public static int DamageBand(int hpPercent) => hpPercent >= 85 ? 0 : hpPercent >= 60 ? 1 : hpPercent >= 35 ? 2 : 3;

        public static long VisualKey(in BuildingRecord b)
        {
            unchecked
            {
                long k = (b.Type ?? "").GetHashCode();
                k = k * 31 + b.Owner;
                k = k * 31 + b.Level;
                k = k * 31 + b.Tier;
                k = k * 31 + (b.Done ? 1 : 0);
                k = k * 31 + (b.Done ? 0 : b.Progress / 10);    // construction shows in 10% steps
                k = k * 31 + DamageBand(b.Hp);                   // damage shows in the design's bands
                k = k * 31 + b.Era;
                k = k * 31 + (b.Fire ? 1 : 0);
                k = k * 31 + (b.Memory ? 1 : 0);
                k = k * 31 + b.Tile;
                k = k * 31 + (b.Path ?? "").GetHashCode();   // perimeter turret path and HQ centre gun (upgrade visuals)
                k = k * 31 + b.Gun;
                k = k * 31 + b.Upgrading;                         // R23: the upgrade scaffold rises in quarters
                if (b.HasPosition) { k = k * 31 + b.X.GetHashCode(); k = k * 31 + b.Z.GetHashCode(); }
                if (b.HasYaw) k = k * 31 + b.Yaw.GetHashCode();
                return k;
            }
        }

        /// <summary>Apply a full building list; adds every render cell whose look changed to dirtyCells.</summary>
        public void ApplyBuildings(BuildingRecord[] list, WorldModel world, HashSet<int> dirtyCells)
        {
            seen.Clear();
            foreach (var b in list)
            {
                if (b.Tile < 0 || b.Tile >= world.Grid.N) continue;
                seen.Add(b.Id);
                long key = VisualKey(b);
                if (!visualKey.TryGetValue(b.Id, out long old) || old != key)
                {
                    if (Buildings.TryGetValue(b.Id, out var prev)) { if (prev.Tile != b.Tile) dirtyCells.Add(world.ChunkOf(prev.Tile)); else NoteUpgrade(prev, b); }
                    dirtyCells.Add(world.ChunkOf(b.Tile));
                    visualKey[b.Id] = key;
                }
                Buildings[b.Id] = b;
            }
            gone.Clear();
            foreach (var id in Buildings.Keys) if (!seen.Contains(id)) gone.Add(id);
            foreach (var id in gone)
            {
                dirtyCells.Add(world.ChunkOf(Buildings[id].Tile));
                Buildings.Remove(id);
                visualKey.Remove(id);
            }
            if (dirtyCells.Count > 0) Revision++;
        }

        /// <summary>
        /// Apply a keyed building delta (Pass 4, econ 'bd'): changed or added records and the ids that left. Ends in the
        /// same state, dirty cells and revision as <see cref="ApplyBuildings"/> given the whole list.
        /// </summary>
        public void ApplyBuildingChanges(BuildingRecord[] updated, int[] removed, WorldModel world, HashSet<int> dirtyCells)
        {
            bool changed = false;
            if (removed != null)
                foreach (int id in removed)
                    if (Buildings.TryGetValue(id, out var prev))
                    {
                        dirtyCells.Add(world.ChunkOf(prev.Tile));
                        Buildings.Remove(id); visualKey.Remove(id);
                        changed = true;
                    }
            if (updated != null)
                foreach (var b in updated)
                {
                    if (b.Tile < 0 || b.Tile >= world.Grid.N)
                    {
                        // ApplyBuildings never keeps a record off the map
                        if (Buildings.TryGetValue(b.Id, out var off)) { dirtyCells.Add(world.ChunkOf(off.Tile)); Buildings.Remove(b.Id); visualKey.Remove(b.Id); changed = true; }
                        continue;
                    }
                    long key = VisualKey(b);
                    if (!visualKey.TryGetValue(b.Id, out long old) || old != key)
                    {
                        if (Buildings.TryGetValue(b.Id, out var prev)) { if (prev.Tile != b.Tile) dirtyCells.Add(world.ChunkOf(prev.Tile)); else NoteUpgrade(prev, b); }
                        dirtyCells.Add(world.ChunkOf(b.Tile));
                        visualKey[b.Id] = key;
                        changed = true;
                    }
                    Buildings[b.Id] = b;
                }
            if (changed || dirtyCells.Count > 0) Revision++;
        }

        public void ApplyCities(CityRecord[] list, WorldModel world, HashSet<int> dirtyCells)
        {
            seen.Clear();
            foreach (var c in list)
            {
                seen.Add(c.Id);
                if (!Cities.TryGetValue(c.Id, out var prev) || prev.Tier != c.Tier || prev.Owner != c.Owner || (int)prev.Pop / 10 != (int)c.Pop / 10)
                    if (c.Tile >= 0 && c.Tile < world.Grid.N) dirtyCells.Add(world.ChunkOf(c.Tile));
                Cities[c.Id] = c;
            }
            gone.Clear();
            foreach (var id in Cities.Keys) if (!seen.Contains(id)) gone.Add(id);
            foreach (var id in gone) Cities.Remove(id);
        }
    }
}
