using System.Collections.Generic;
using SE.Core.Protocol;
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

        /// <summary>Forward base (2026-12-30): the headquarters is a walled yard, so its fire, soot and breaches belong to the
        /// buildings inside (tools/blender/build_headquarters.py), whose heights differ per tier, not to the recorded
        /// footprint (the yard wall). Keyed by the staged model.</summary>
        static readonly Dictionary<string, List<FootRect>> yardWalls = new Dictionary<string, List<FootRect>>
        {
            // the core, the brick quarters, the signals wing, the plant room, then what stands on the core (x is the recipe's, mirrored)
            ["town"] = new List<FootRect> { Yard(0f, -.08f, .22f, .22f, .305f), Yard(-.4125f, -.09f, .1875f, .145f, .176f), Yard(.4125f, -.09f, .1875f, .145f, .20f), Yard(0f, -.392f, .155f, .086f, .17f) },
            ["town_t2"] = new List<FootRect> { Yard(0f, -.08f, .22f, .22f, .425f), Yard(-.4125f, -.09f, .1875f, .145f, .296f), Yard(.4125f, -.09f, .1875f, .145f, .28f), Yard(0f, -.392f, .155f, .086f, .17f), Yard(0f, -.08f, .16f, .16f, .594f) },
            ["town_t3"] = new List<FootRect> { Yard(0f, -.08f, .22f, .22f, .425f), Yard(-.4125f, -.09f, .1875f, .145f, .296f), Yard(.4125f, -.09f, .1875f, .145f, .31f), Yard(0f, -.392f, .155f, .086f, .17f), Yard(0f, -.08f, .16f, .16f, .839f) },
        };

        /// <summary>2026-12-30 (user: "the hq should take up more of the plot and be larger visually"): the headquarters' yard is
        /// this many times its old plot (yard wall .679 from the centre, apron .854); radii and heights that go with it use this.</summary>
        public const float HqScale = 1.4f;
        static FootRect Yard(float x, float z, float halfW, float halfD, float top) => new FootRect { X = -x, Z = z, HalfW = halfW, HalfD = halfD, Top = top };

        /// <summary>The name a building burns under: its type, or for the headquarters the model of its tier.</summary>
        public string FireKey(in BuildingRecord b) => b.Type == "town" && b.HasPosition && b.City > 0 ? StagedKey("town", SiteTier(b.City)) ?? "town" : b.Type;

        /// <summary>The walls a fire burns on (by <see cref="FireKey"/>): the recorded footprint, or the building in the headquarters' yard.</summary>
        public static bool FireWalls(string key, out List<FootRect> rects)
            => yardWalls.TryGetValue(key, out rects) || Footprints.TryGetValue(key, out rects) && rects.Count > 0;

        /// <summary>The walls that come down in a collapse: for the headquarters the yard wall as well as the building in it.</summary>
        public static bool CollapseWalls(string key, out List<FootRect> rects)
        {
            if (!yardWalls.TryGetValue(key, out var block)) return Footprints.TryGetValue(key, out rects) && rects.Count > 0;
            rects = new List<FootRect>(block);
            if (Footprints.TryGetValue("town", out var yard)) foreach (var w in yard) { var r = w; r.Top = .13f * HqScale; rects.Add(r); }
            return true;
        }
        static readonly Dictionary<string, List<Opening>> recordedOpenings = new Dictionary<string, List<Opening>>();
        static readonly Dictionary<string, float> modelTopOf = new Dictionary<string, float>();
        static readonly Dictionary<string, RoofGrid> roofOf = new Dictionary<string, RoofGrid>();
        const int MaxOpenings = 48;

        /// <summary>A staged model's roof as a coarse height grid in the building frame (the highest upward-facing surface over
        /// each cell, thin things such as chimneys, posts and rails worn away), so a roof fire roots on a pitched roof's slope
        /// instead of the walls' top (its middle buried, its bottom cut flat by the slope).</summary>
        sealed class RoofGrid { public float X0, Z0, Cell; public int NX, NZ; public float[] H; }

        /// <summary>The roof's height (building frame, over the ground datum) at x, z; false when the type's model gives none
        /// there (a recipe building, or off the roof).</summary>
        public static bool RoofAt(string type, float x, float z, out float h)
        {
            h = 0f;
            if (type == null || !roofOf.TryGetValue(type, out var g) || g == null) return false;
            return Sample(g, x, z, out h) && h > .05f;
        }

        static bool Sample(RoofGrid g, float x, float z, out float h)
        {
            h = 0f;
            int i = (int)math.floor((x - g.X0) / g.Cell), j = (int)math.floor((z - g.Z0) / g.Cell);
            if (i < 0 || j < 0 || i >= g.NX || j >= g.NZ) return false;
            h = g.H[j * g.NX + i];
            return true;
        }

        static readonly Dictionary<string, RoofGrid[]> roofStages = new Dictionary<string, RoofGrid[]>();
        static readonly RoofGrid NoRoof = new RoofGrid();

        /// <summary>As <see cref="RoofAt(string, float, float, out float)"/> on the model as it stands at damage stage `stage`
        /// (MeshStage: 1 damaged, 2 heavily damaged): what is left of its roof, or where it has gone, the top of what stands
        /// (a broken wall, the rubble: about the floor when nothing is left over that spot, h then 0..05); false off the model.
        /// Its grid is read from that stage's mesh the first time it is asked for. Stage 0, or a stage with no model: the intact
        /// roof.</summary>
        public static bool RoofAt(string type, int stage, float x, float z, out float h)
        {
            h = 0f;
            if (stage <= 0 || type == null) return RoofAt(type, x, z, out h);
            stage = math.min(stage, 3);
            if (!roofStages.TryGetValue(type, out var arr)) { arr = new RoofGrid[4]; roofStages[type] = arr; }
            if (arr[stage] == null)
            {
                string key = StagedKey(type, 1);
                RoofGrid grid = null;
                if (key != null) ModelLibrary.GetEdited("Bld_" + key + "_s" + stage, "roof", (pos, nrm, surf, index) => { grid = ScanRoof(pos, nrm, index); return new int[0]; });
                arr[stage] = grid ?? NoRoof;
            }
            var g = arr[stage];
            if (g == NoRoof) return RoofAt(type, x, z, out h);
            if (!Sample(g, x, z, out h)) return false;
            h = math.max(h, 0f);
            return true;
        }

        static RoofGrid ScanRoof(Vector3[] pos, Vector3[] nrm, int[] index)
        {
            if (pos == null || pos.Length == 0 || index == null) return null;
            float x0 = 1e9f, x1 = -1e9f, z0 = 1e9f, z1 = -1e9f;
            for (int i = 0; i < pos.Length; i++)
            {
                float x = -pos[i].x, z = pos[i].z;   // the building frame
                x0 = math.min(x0, x); x1 = math.max(x1, x); z0 = math.min(z0, z); z1 = math.max(z1, z);
            }
            float ext = math.max(x1 - x0, z1 - z0);
            if (ext < .05f) return null;
            const int N = 28;
            float cell = ext / N;
            int nx = math.clamp((int)math.ceil((x1 - x0) / cell), 1, N), nz = math.clamp((int)math.ceil((z1 - z0) / cell), 1, N);
            var h = new float[nx * nz];
            for (int k = 0; k < h.Length; k++) h[k] = -1f;
            bool hasN = nrm != null && nrm.Length == pos.Length;
            for (int t = 0; t + 2 < index.Length; t += 3)
            {
                int a = index[t], b = index[t + 1], c = index[t + 2];
                Vector3 pa = pos[a], pb = pos[b], pc = pos[c];
                float ny;
                if (hasN) ny = (nrm[a].y + nrm[b].y + nrm[c].y) / 3f;
                else { var cr = Vector3.Cross(pb - pa, pc - pa); float m = cr.magnitude; if (m < 1e-9f) continue; ny = cr.y / m; }
                if (ny < .3f) continue;   // walls, undersides
                float ax = -pa.x, az = pa.z, bx = -pb.x, bz = pb.z, cx = -pc.x, cz = pc.z;
                float den = (bz - cz) * (ax - cx) + (cx - bx) * (az - cz);
                if (math.abs(den) < 1e-9f) continue;
                int i0 = math.max(0, (int)math.floor((math.min(ax, math.min(bx, cx)) - x0) / cell)), i1 = math.min(nx - 1, (int)math.floor((math.max(ax, math.max(bx, cx)) - x0) / cell));
                int j0 = math.max(0, (int)math.floor((math.min(az, math.min(bz, cz)) - z0) / cell)), j1 = math.min(nz - 1, (int)math.floor((math.max(az, math.max(bz, cz)) - z0) / cell));
                for (int j = j0; j <= j1; j++)
                    for (int i = i0; i <= i1; i++)
                    {
                        float px = x0 + (i + .5f) * cell, pz = z0 + (j + .5f) * cell;
                        float w1 = ((bz - cz) * (px - cx) + (cx - bx) * (pz - cz)) / den, w2 = ((cz - az) * (px - cx) + (ax - cx) * (pz - cz)) / den, w3 = 1f - w1 - w2;
                        if (w1 < -1e-4f || w2 < -1e-4f || w3 < -1e-4f) continue;
                        float y = w1 * pa.y + w2 * pb.y + w3 * pc.y;
                        int k = j * nx + i;
                        if (y > h[k]) h[k] = y;
                    }
            }
            // wear thin tall things away (a 3x3 minimum over the cells with a surface well off the ground; the ground round the
            // building does not pull the roof's edge down)
            var o = new float[h.Length];
            for (int j = 0; j < nz; j++)
                for (int i = 0; i < nx; i++)
                {
                    float v = h[j * nx + i];
                    if (v > .05f)
                        for (int dj = -1; dj <= 1; dj++)
                            for (int di = -1; di <= 1; di++)
                            {
                                int ii = i + di, jj = j + dj;
                                if (ii < 0 || jj < 0 || ii >= nx || jj >= nz) continue;
                                float w = h[jj * nx + ii];
                                if (w > .05f && w < v) v = w;
                            }
                    o[j * nx + i] = v;
                }
            return new RoofGrid { X0 = x0, Z0 = z0, Cell = cell, NX = nx, NZ = nz, H = o };
        }

        /// <summary>A building type's openings (null when none are known) and its model's top (building frame; 0 when unknown).</summary>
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
                    RoofGrid roof = null;
                    ModelLibrary.GetEdited("Bld_" + key + "_s0", "openings", (pos, nrm, surf, index) => { ScanGlass(pos, nrm, surf, index, found, out meshTop); roof = ScanRoof(pos, nrm, index); return new int[0]; });
                    roofOf[type] = roof;
                    modelTopOf[type] = meshTop;
                    if (found.Count > 0) list = found;
                }
                if (list == null && recordedOpenings.TryGetValue(type, out var rec) && rec.Count > 0) list = rec;
                // a recipe building's list is still filling while its first instance composes: look again next time
                if (list != null || key != null) openingsOf[type] = list;
            }
            // (a model with no glass still gives its top, for the fire on its roof)
            if (!modelTopOf.TryGetValue(type, out top) && list != null)
            {
                foreach (var o in list) top = math.max(top, o.Top);
                top += .04f;
            }
            return list;
        }

        /// <summary>The glass triangles welded into panes; each pane's box (in the building frame: x mirrored from the mesh, as
        /// the layouts are) is an opening when it stands upright.</summary>
        static void ScanGlass(Vector3[] pos, Vector3[] nrm, Vector2[] surf, int[] index, List<Opening> found, out float meshTop)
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
            var lo = new Dictionary<int, Vector3>(); var hi = new Dictionary<int, Vector3>(); var facing = new Dictionary<int, Vector3>();
            bool hasN = nrm != null && nrm.Length == pos.Length;
            for (int i = 0; i < pos.Length; i++)
            {
                if (root[i] < 0) continue;
                int r = Find(root[i]);
                var p = new Vector3(-pos[i].x, pos[i].y, pos[i].z);   // the building frame
                var fn = hasN ? new Vector3(-nrm[i].x, nrm[i].y, nrm[i].z) : Vector3.zero;
                if (!lo.TryGetValue(r, out var l)) { lo[r] = p; hi[r] = p; facing[r] = fn; continue; }
                lo[r] = Vector3.Min(l, p); hi[r] = Vector3.Max(hi[r], p); facing[r] += fn;
            }
            foreach (var pair in lo)
            {
                Vector3 l = pair.Value, h = hi[pair.Key], size = h - l, mid = (l + h) * .5f;
                if (size.y < .012f) continue;                        // a skylight or a sliver
                bool alongX = size.x >= size.z;                      // the pane runs along x: it faces +-z
                float width = alongX ? size.x : size.z, depth = alongX ? size.z : size.x;
                if (width < .012f || depth > width * .8f) continue;  // not a flat upright pane
                // the way the pane faces: its own normals where they agree (a pane on an inner face of an L or a courtyard faces
                // in toward the middle), else away from the middle (a double-sided pane)
                var fs = facing[pair.Key];
                float side = alongX ? fs.z : fs.x, mag = math.abs(fs.x) + math.abs(fs.y) + math.abs(fs.z);
                float sgn = mag > 1e-4f && math.abs(side) > .35f * mag ? math.sign(side) : (alongX ? mid.z : mid.x) >= 0 ? 1f : -1f;
                var normal = alongX ? new float3(0, 0, sgn) : new float3(sgn, 0, 0);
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
