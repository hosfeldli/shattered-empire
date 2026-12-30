using SE.Core.Protocol;
using Unity.Mathematics;
using UnityEngine;

namespace SE.Runtime.App
{
    /// <summary>
    /// fb/forestdrive (2026-12-29, user: "large vehicles should push trees and slow as they drive through forests to make dirt
    /// roads as traffic goes"; "trees should fall over if they are directly in front of a large vehicle"). The client side of
    /// the heavy hulls (server forestDrive.js; defs UNITS[type].heavyHull):
    /// - the server's worn edges reach the terrain (TerrainRenderer.SetTracks: lanes cut through the woods, grass trodden off
    ///   tracks) whenever the battlefield block changes; the decals are WornTracks (WarzoneRenderer);
    /// - a moving heavy hull in or beside a wood near the view shoves: its push builds at its fell strength (defs fellStrength,
    ///   tank 1 .. field gun .6) and, after <see cref="PushNeed"/> s of sustained push, the trees directly in front of its hull
    ///   (a disc of its hull width, just ahead along its heading: TerrainRenderer.Fell) topple away from it
    ///   (EffectsRenderer.FallTree) and stay down. Nothing beside the path falls (user, 2026-12-29: "It should be harder for
    ///   vehicles to push trees over and it should only be in their immediate path"); light vehicles fell nothing;
    /// - each frame the nearest <see cref="MaxPushers"/> heavy hulls near the view bend the trees and grass beside them aside
    ///   (Foliage.shader _SE_Pushers: xz position in Unity space, radius, strength). A hull that drives on, or leaves the
    ///   list, lets them spring back over about half a second (its strength eases out).
    /// Bounded: no per-unit objects; one global vector array a frame. Off: -perf-off treepush / treefell / forestdrive.
    /// </summary>
    public sealed partial class GameBootstrap
    {
        const int MaxPushers = 16;
        const float PushNeed = .8f, PushReach = 55f, FellReach = 45f;
        struct Pusher { public int Id; public float2 P; public float R, S; public bool Live; }
        readonly Pusher[] pushers = new Pusher[MaxPushers];
        readonly Vector4[] pusherVectors = new Vector4[MaxPushers];
        readonly int[] candidates = new int[64];
        int candidateCount;
        float candidateAt;
        int tracksRev = int.MinValue;
        sbyte[] heavyByType = new sbyte[0];
        float[] radiusByType = new float[0], strengthByType = new float[0];
        readonly System.Collections.Generic.Dictionary<int, float> pushBuilt = new System.Collections.Generic.Dictionary<int, float>();
        readonly System.Collections.Generic.List<int> pushGone = new System.Collections.Generic.List<int>();
        static readonly int PushersId = Shader.PropertyToID("_SE_Pushers"), PusherCountId = Shader.PropertyToID("_SE_PusherCount");
        static readonly string[] HeavyFallback = { "tank", "autonomous_tank", "sp_artillery", "mech_infantry", "air_defense", "missile_battery", "field_gun" };

        bool HeavyType(int typeIndex, out float radius)
        {
            radius = .22f;
            if (typeIndex < 0) return false;
            if (typeIndex >= heavyByType.Length)
            {
                int n = math.max(typeIndex + 1, heavyByType.Length * 2);
                System.Array.Resize(ref heavyByType, n); System.Array.Resize(ref radiusByType, n); System.Array.Resize(ref strengthByType, n);
            }
            if (heavyByType[typeIndex] == 0)
            {
                string name = session.Units.Types.Name(typeIndex);
                var def = session.Defs?["UNITS"]?[name];
                bool heavy = def?["heavyHull"] != null ? ProtocolDecoder.Bool(def["heavyHull"]) : System.Array.IndexOf(HeavyFallback, name) >= 0;
                heavyByType[typeIndex] = (sbyte)(heavy ? 1 : -1);
                radiusByType[typeIndex] = def != null ? ProtocolDecoder.Float(def["radius"], .22f) : .22f;
                strengthByType[typeIndex] = def != null ? ProtocolDecoder.Float(def["fellStrength"], 1f) : 1f;
            }
            radius = radiusByType[typeIndex];
            return heavyByType[typeIndex] > 0;
        }

        bool WoodedNear(int tile)
        {
            var world = session.World;
            if (tile < 0 || tile >= world.Terrain.Length) return false;
            if (world.Terrain[tile] == 4 || terrain.BurntStanding(tile)) return true;   // fb/treepass: and among charred trunks
            for (int d = 0; d < 6; d++) { int n = world.Grid.Neighbor(tile, d); if (n >= 0 && (world.Terrain[n] == 4 || terrain.BurntStanding(n))) return true; }
            return false;
        }

        /// <summary>Once a frame, after the warzone (GameBootstrap.Update).</summary>
        void ForestDriveFrame(float dt)
        {
            var world = session.World;
            if (!world.Ready || terrain == null) return;
            if (terrain.OnFall == null && fx != null) terrain.OnFall = (inst, species, p, angle) =>
            {
                // fb/treepass: a hull's or a lane's tree at once; a charred trunk (ash turning to scrub) one after another over half a minute, near the view only
                if (angle < 50f) fx.FallTree(inst, species, p, angle, 0f, 22f);
                else if (Near(p, FellReach)) fx.FallTree(inst, species, p, angle - 100f, 1f + UnityEngine.Random.value * 28f, 22f);
            };
            if (fx != null && fx.TreeModel == null) fx.TreeModel = terrain.TreeModel;   // fb/treepass: the falling trees are the models that stood there
            if (tracksRev != session.BattlefieldRevision) { tracksRev = session.BattlefieldRevision; terrain.SetTracks(session.Battlefield?.Tracks); }
            var store = session.Units;
            bool close = rts.Distance < 90f;
            // the heavy hulls near the view, in or beside a wood (rescanned 5 times a second)
            candidateAt -= dt;
            if (candidateAt <= 0f)
            {
                candidateAt = .2f;
                candidateCount = 0;
                if (close && !(SE.Runtime.PerfFlags.OffTreePush && SE.Runtime.PerfFlags.OffTreeFell))
                    for (int slot = 0; slot < store.SlotCount && candidateCount < candidates.Length; slot++)
                    {
                        ref var u = ref store.Records[slot];
                        if (!u.InUse || !HeavyType(u.TypeIndex, out _)) continue;
                        if (!WoodedNear(u.Tile)) continue;
                        if (!units.TryGetPosition(store, u.Id, out var xz) || !Near(new float3(xz.x, 0, xz.y), PushReach)) continue;
                        candidates[candidateCount++] = u.Id;
                    }
            }
            bool fell = !SE.Runtime.PerfFlags.OffTreeFell;
            for (int k = 0; k < MaxPushers; k++) pushers[k].Live = false;
            for (int c = 0; c < candidateCount; c++)
            {
                int id = candidates[c];
                if (!store.TryGet(id, out var u) || !HeavyType(u.TypeIndex, out float r)) continue;
                if (!units.TryGetPosition(store, id, out var xz)) continue;
                float2 v = new float2(u.Motion.Vx, u.Motion.Vz);
                float speed = math.length(v);
                var at = new float2(xz.x, xz.y);
                float2 dir = speed > 1e-4f ? v / speed : float2.zero;
                // shoving: the push builds while the hull drives on (faster for a heavier hull); when it is enough, the trees
                // directly in front go over: a disc of the hull's width just ahead of it, nothing beside the path
                pushBuilt.TryGetValue(id, out float built);
                if (fell && speed > .04f && Near(new float3(xz.x, 0, xz.y), FellReach))
                {
                    terrain.CrushShrubs(at.x + dir.x * r * .35f, at.y + dir.y * r * .35f, r * .95f);   // fb/treepass: bushes under it stay flat
                    fx?.CrushFallen(at.x, at.y, r * .9f, dt);   // and the trees it felled
                    built += dt * strengthByType[u.TypeIndex];
                    if (built >= PushNeed)
                    {
                        built = 0f;
                        var ahead = at + dir * (r * .9f + .12f);
                        terrain.Fell(ahead.x, ahead.y, r * .75f, math.atan2(dir.y, dir.x));
                    }
                }
                else built = math.max(0f, built - dt);
                pushBuilt[id] = built;
                // the trees beside it bend aside and spring back; those in front lean ahead of the bow while the push builds
                if (!SE.Runtime.PerfFlags.OffTreePush) Push(id, at + dir * (r * .35f), r + .38f);
            }
            UploadPushers(dt);
            // hulls no longer near a wood: their push is dropped (bounded, no per-frame garbage: a reused list)
            if (pushBuilt.Count > 96)
            {
                pushGone.Clear();
                foreach (var kv in pushBuilt) if (System.Array.IndexOf(candidates, kv.Key, 0, candidateCount) < 0) pushGone.Add(kv.Key);
                foreach (var id in pushGone) pushBuilt.Remove(id);
            }
        }

        void Push(int id, float2 p, float radius)
        {
            int free = -1, weakest = -1;
            for (int k = 0; k < MaxPushers; k++)
            {
                if (pushers[k].Id == id && pushers[k].S > 0f) { pushers[k].P = p; pushers[k].R = radius; pushers[k].Live = true; return; }
                if (pushers[k].S <= 0f && free < 0) free = k;
                if (!pushers[k].Live && (weakest < 0 || pushers[k].S < pushers[weakest].S)) weakest = k;
            }
            int s = free >= 0 ? free : weakest;
            if (s < 0) return;
            pushers[s] = new Pusher { Id = id, P = p, R = radius, S = .001f, Live = true };
        }

        void UploadPushers(float dt)
        {
            int n = 0;
            for (int k = 0; k < MaxPushers; k++)
            {
                ref var q = ref pushers[k];
                // in: eases in over ~.15 s; out (the hull gone or driven off): springs back over ~.5 s
                q.S = q.Live ? math.min(1f, q.S + dt * 7f) : math.max(0f, q.S - dt * 2f);
                if (q.S <= 0f) continue;
                var w = SE.Runtime.Rendering.MapSpace.W(new float3(q.P.x, 0, q.P.y));
                pusherVectors[n++] = new Vector4(w.x, w.z, q.R, q.S);
            }
            if (capturePush is Vector4 cp && n < MaxPushers) pusherVectors[n++] = new Vector4(cp.x, -cp.y, cp.z, cp.w);   // fb/treepass: a capture's own hull (TreePassShots.cs)
            for (int k = n; k < MaxPushers; k++) pusherVectors[k] = Vector4.zero;
            Shader.SetGlobalVectorArray(PushersId, pusherVectors);
            Shader.SetGlobalFloat(PusherCountId, n);
        }
    }
}
