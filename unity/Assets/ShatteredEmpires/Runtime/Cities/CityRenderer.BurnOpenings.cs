using System.Collections.Generic;
using SE.Runtime.Rendering;
using Unity.Mathematics;
using UnityEngine;

namespace SE.Runtime.Cities
{
    /// <summary>One window or door opening of a building, in the building's own frame (x right, y up from its ground datum,
    /// z forward, as <see cref="FootRect"/>): the middle of its face, its outward normal (horizontal), half its width, its
    /// sill and head heights.</summary>
    public struct Opening { public float3 Center, Normal; public float HalfW, Bottom, Top; }

    /// <summary>
    /// fb/buildingfire (2026-12-29): where a building's windows are, for its fire (EffectsRenderer.BuildingFire.cs): the
    /// flames pour out of real window heads, the fire spreads window to window from where it started and the soot streaks
    /// stand over real openings. A staged Blender model's openings are its glass: the stage-0 mesh is read once per type
    /// (ModelLibrary.GetEdited with an edit that only looks), its glass triangles welded into panes, each pane's box giving the
    /// opening. A recipe building's are its glazing modules, recorded as it is composed (beside its footprint walls,
    /// <see cref="RecordOpening"/>). Nothing per instance; a few dozen floats per type.
    /// </summary>
    public sealed partial class CityRenderer
    {
        static readonly Dictionary<string, List<Opening>> openingsOf = new Dictionary<string, List<Opening>>();
        static readonly Dictionary<string, List<Opening>> recordedOpenings = new Dictionary<string, List<Opening>>();
        static readonly Dictionary<string, float> modelTopOf = new Dictionary<string, float>();
        const int MaxOpenings = 48;

        /// <summary>A building type's openings (null when none are known) and its model's top (building frame).</summary>
        public static List<Opening> OpeningsOf(string type, out float top)
        {
            top = 0f;
            if (string.IsNullOrEmpty(type)) return null;
            if (!openingsOf.TryGetValue(type, out var list))
            {
                list = null;
                string key = StagedKey(type, 1);
                if (key != null)
                {
                    var found = new List<Opening>();
                    float meshTop = 0f;
                    ModelLibrary.GetEdited("Bld_" + key + "_s0", "openings", (pos, nrm, surf, index) => { ScanGlass(pos, surf, index, found, out meshTop); return new int[0]; });
                    if (found.Count > 0) { list = found; modelTopOf[type] = meshTop; }
                }
                if (list == null && recordedOpenings.TryGetValue(type, out var rec) && rec.Count > 0) list = rec;
                // a recipe building's list is still filling while its first instance composes: look again next time
                if (list != null || key != null) openingsOf[type] = list;
            }
            if (list != null && !modelTopOf.TryGetValue(type, out top))
            {
                foreach (var o in list) top = math.max(top, o.Top);
                top += .04f;
            }
            return list;
        }

        /// <summary>The glass triangles welded into panes; each pane's box (in the building frame: x mirrored from the mesh, as
        /// the layouts are) is an opening when it stands upright.</summary>
        static void ScanGlass(Vector3[] pos, Vector2[] surf, int[] index, List<Opening> found, out float meshTop)
        {
            meshTop = 0f;
            for (int i = 0; i < pos.Length; i++) meshTop = math.max(meshTop, pos[i].y);
            var weld = new Dictionary<Vector3Int, int>();
            var parent = new List<int>();
            var root = new int[pos.Length];
            for (int i = 0; i < pos.Length; i++)
            {
                root[i] = -1;
                if (Mathf.RoundToInt(surf[i].x) != (int)SurfaceKind.Glass) continue;
                var q = Vector3Int.RoundToInt(pos[i] * 400f);
                if (!weld.TryGetValue(q, out int w)) { w = parent.Count; weld[q] = w; parent.Add(w); }
                root[i] = w;
            }
            if (parent.Count == 0) return;
            int Find(int x) { while (parent[x] != x) { parent[x] = parent[parent[x]]; x = parent[x]; } return x; }
            for (int i = 0; i + 2 < index.Length; i += 3)
            {
                int a = root[index[i]], b = root[index[i + 1]], c = root[index[i + 2]];
                if (a < 0 || b < 0 || c < 0) continue;
                int ra = Find(a);
                parent[Find(b)] = ra; parent[Find(c)] = ra;
            }
            var lo = new Dictionary<int, Vector3>(); var hi = new Dictionary<int, Vector3>();
            for (int i = 0; i < pos.Length; i++)
            {
                if (root[i] < 0) continue;
                int r = Find(root[i]);
                var p = new Vector3(-pos[i].x, pos[i].y, pos[i].z);   // the building frame
                if (!lo.TryGetValue(r, out var l)) { lo[r] = p; hi[r] = p; continue; }
                lo[r] = Vector3.Min(l, p); hi[r] = Vector3.Max(hi[r], p);
            }
            foreach (var pair in lo)
            {
                Vector3 l = pair.Value, h = hi[pair.Key], size = h - l, mid = (l + h) * .5f;
                if (size.y < .012f) continue;                        // a skylight or a sliver
                bool alongX = size.x >= size.z;                      // the pane runs along x: it faces +-z
                float width = alongX ? size.x : size.z, depth = alongX ? size.z : size.x;
                if (width < .012f || depth > width * .8f) continue;  // not a flat upright pane
                var normal = alongX ? new float3(0, 0, mid.z >= 0 ? 1 : -1) : new float3(mid.x >= 0 ? 1 : -1, 0, 0);
                found.Add(new Opening { Center = new float3(mid.x, mid.y, mid.z) + normal * (depth * .5f), Normal = normal, HalfW = width * .5f, Bottom = l.y, Top = h.y });
                if (found.Count >= MaxOpenings) break;
            }
        }

        /// <summary>Called by RecordFootprint for a glazing module of the building being composed (world centre, scaled size and
        /// world yaw, as the walls): an upright pane becomes one of the type's openings.</summary>
        void RecordOpening(float x, float z, float3 size, float worldYaw, float lift)
        {
            if (recording == null || recordingType == null) return;
            if (!recordedOpenings.TryGetValue(recordingType, out var list)) recordedOpenings[recordingType] = list = new List<Opening>();
            if (list.Count >= MaxOpenings) return;
            bool facesZ = size.z < math.min(size.x, size.y) * .5f, facesX = size.x < math.min(size.z, size.y) * .5f;
            if (!facesZ && !facesX) return;
            math.sincos(recordYaw, out float sn, out float cs);
            float dx = x - recordX, dz = z - recordZ;
            float lx = dx * cs - dz * sn, lz = dx * sn + dz * cs;
            float ly = worldYaw - recordYaw;
            math.sincos(ly, out float ys, out float yc);
            // the module's own z (or x) axis in the building frame (Module: world = lx*cs + lz*sn, -lx*sn + lz*cs)
            var axis = facesZ ? new float3(ys, 0, yc) : new float3(yc, 0, -ys);
            if (math.dot(axis.xz, new float2(lx, lz)) < 0) axis = -axis;
            float half = (facesZ ? size.x : size.z) * .5f, thick = facesZ ? size.z : size.x;
            var at = new float3(lx, lift + size.y * .5f, lz) + axis * (thick * .5f);
            foreach (var o in list) if (math.distancesq(o.Center, at) < 1e-6f) return;
            list.Add(new Opening { Center = at, Normal = axis, HalfW = half, Bottom = lift, Top = lift + size.y });
        }
    }
}
