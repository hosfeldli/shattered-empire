using System.Collections.Generic;
using SE.Core.World;
using UnityEngine;
using UnityEngine.Rendering;

namespace SE.Runtime.Horde
{
    /// <summary>
    /// The Mire's slick (R7 R8 R21 R56): one tar surface over the hexes whose creatures have fused, drawn by SE/MireSlick.
    /// The map is cut into chunks of 8x8 hexes; a chunk's mesh is a grid of 33x33 vertices that hugs the terrain
    /// (WorldModel.GroundHeight, baked when the chunk is first needed, at most two a frame) and the shader lifts it by the
    /// field (MireField's textures), clips it where the mass is thin, piles it where the server says the mass is piled,
    /// and lifts it onto the structures it climbs. Only chunks within a hex of mass are drawn, as one RenderMesh each
    /// (the image nearest the camera on a wrapping map), with frustum culling on the chunk bounds. Cost follows the
    /// screen area the slick covers, not the number of creatures in it. No per-frame allocation.
    /// 2026-12-19: 65x65 vertices a chunk (a vertex every ~5 m, was ~11 m: coarse triangles cut under the terrain on
    /// slopes), and a chunk is re-sampled when the ground under it changes (WorldModel.GeometryRevision), a few a frame.
    /// 2026-12-20 (mirevol lane): the surface is a heap of bodies now (MireHeap.hlsl: it rises with density into mounds and
    /// towers ~15 m across), so 97x97 vertices a chunk (one every ~3.6 m) and taller bounds.
    /// </summary>
    public sealed class MireSurface
    {
        const int ChunkHex = 8, Verts = 81;
        const float HexX = 1.7320508f, RowZ = 1.5f;
        static readonly float ChunkX = ChunkHex * HexX, ChunkZ = ChunkHex * RowZ;
        Material material;
        Mesh[] meshes;
        int cx, cz, revision = -1;
        int[] occupied;           // frame stamp: a chunk near mass this revision
        int[] builtAt;            // the ground's geometry revision each chunk mesh was sampled at
        readonly List<int> drawList = new List<int>();
        readonly Plane[] planes = new Plane[6];
        int stamp;
        public int Chunks => drawList.Count;
        public bool CastShadows = true;

        public MireSurface()
        {
            var shader = Resources.Load<Shader>("Shaders/MireSlick");
            if (shader == null) { Debug.LogError("Shattered Empires: missing shader Shaders/MireSlick; the Mire's slick will not draw"); return; }
            material = new Material(shader) { name = "Mire slick", enableInstancing = false };
        }

        void Ensure(MireField f)
        {
            int nx = Mathf.CeilToInt(f.W / (float)ChunkHex) + 1, nz = Mathf.CeilToInt(f.H / (float)ChunkHex) + 1;
            if (meshes != null && nx == cx && nz == cz) return;
            Clear();
            cx = nx; cz = nz;
            meshes = new Mesh[cx * cz];
            occupied = new int[cx * cz];
            builtAt = new int[cx * cz];
            revision = -1;
        }

        /// <summary>Which chunks are near mass (a field message landed), then which are on screen; builds missing meshes.</summary>
        public void Update(MireField f, WorldModel world, Camera cam, float camX)
        {
            drawList.Clear();
            if (material == null || f == null || f.Q == null || !f.HasMass || world == null || !world.Ready || cam == null) return;
            Ensure(f);
            if (revision != f.Revision)
            {
                revision = f.Revision;
                stamp++;
                float q0 = Mathf.Sqrt(f.Fuse * (MireHeap.Film ? .2f : .5f) / (f.Cap * f.Layers)) * 255f;   // a hex this thin never fuses (fb/tidemass: the film from a third of the fuse)
                for (int i = 0; i < f.ActiveCount; i++)
                {
                    int t = f.Active[i];
                    if (f.Q[t] < q0 && f.PrevQ[t] < q0) continue;
                    float x = HexMath.CenterX(t, f.W), z = HexMath.CenterZ(t, f.W);
                    // the chunks within about a hex of the centre (the slick reaches past its hex)
                    Mark(f, x - 1.2f, z - 1.2f); Mark(f, x + 1.2f, z - 1.2f); Mark(f, x - 1.2f, z + 1.2f); Mark(f, x + 1.2f, z + 1.2f);
                }
            }
            GeometryUtility.CalculateFrustumPlanes(cam, planes);
            int built = 0;
            for (int c = 0; c < occupied.Length; c++)
            {
                if (occupied[c] != stamp) continue;
                int ix = c % cx, iz = c / cx;
                float x0 = ix * ChunkX - HexX * .5f, z0 = iz * ChunkZ - 1f;
                float offset = f.Wrap ? world.Grid.NearX(x0 + ChunkX * .5f, camX) - (x0 + ChunkX * .5f) : 0f;
                var b = new Bounds(new Vector3(x0 + ChunkX * .5f + offset, 0f, -(z0 + ChunkZ * .5f)), new Vector3(ChunkX + 1f, 8f, ChunkZ + 1f));
                if (meshes[c] != null) { var mb = meshes[c].bounds; b.center = new Vector3(b.center.x, mb.center.y, b.center.z); b.size = new Vector3(b.size.x, mb.size.y + 1f, b.size.z); }
                if (!GeometryUtility.TestPlanesAABB(planes, b)) continue;
                if (meshes[c] == null)
                {
                    if (built >= 2) continue;   // spread the terrain sampling over frames
                    meshes[c] = BuildChunk(world, x0, z0);
                    builtAt[c] = world.GeometryRevision;
                    built++;
                }
                else if (builtAt[c] != world.GeometryRevision && built < 2)
                {
                    // the ground changed under it (craters, a new view): re-sample, keeping the old mesh until then
                    Object.Destroy(meshes[c]);
                    meshes[c] = BuildChunk(world, x0, z0);
                    builtAt[c] = world.GeometryRevision;
                    built++;
                }
                drawList.Add(c | (Mathf.RoundToInt(offset / f.Period) + 8) << 24);
            }
        }

        void Mark(MireField f, float x, float z)
        {
            float period = f.Period;
            if (f.Wrap) x = HexMath.FPosMod(x + HexX * .5f, period) - HexX * .5f;
            int ix = Mathf.FloorToInt((x + HexX * .5f) / ChunkX), iz = Mathf.FloorToInt((z + 1f) / ChunkZ);
            if (ix < 0 || iz < 0 || ix >= cx || iz >= cz) return;
            occupied[iz * cx + ix] = stamp;
        }

        static Mesh BuildChunk(WorldModel world, float x0, float z0)
        {
            var pos = new Vector3[Verts * Verts];
            float sx = ChunkX / (Verts - 1), sz = ChunkZ / (Verts - 1);
            for (int j = 0; j < Verts; j++)
                for (int i = 0; i < Verts; i++)
                {
                    float x = x0 + i * sx, z = z0 + j * sz;
                    pos[j * Verts + i] = new Vector3(x, world.GroundHeight(x, z) + .004f, -z);
                }
            var idx = new int[(Verts - 1) * (Verts - 1) * 6];
            int k = 0;
            for (int j = 0; j < Verts - 1; j++)
                for (int i = 0; i < Verts - 1; i++)
                {
                    int a = j * Verts + i, b = a + 1, c = a + Verts, d = c + 1;
                    // map z grows away from Unity z: wind so the faces point up in Unity space
                    idx[k++] = a; idx[k++] = b; idx[k++] = c;
                    idx[k++] = b; idx[k++] = d; idx[k++] = c;
                }
            var mesh = new Mesh { name = "Mire slick chunk", indexFormat = IndexFormat.UInt16 };
            mesh.SetVertices(pos);
            mesh.SetTriangles(idx, 0);
            mesh.RecalculateBounds();
            // the heap rises above the ground (towers of bodies, piles climbing structures): grow the bounds upward
            var bb = mesh.bounds; bb.Expand(new Vector3(0f, 2.8f, 0f)); bb.center += new Vector3(0f, 1.3f, 0f);
            mesh.bounds = bb;
            mesh.UploadMeshData(true);
            return mesh;
        }

        public void Draw(MireField f)
        {
            if (material == null || drawList.Count == 0) return;
            var rp = new RenderParams(material)
            {
                shadowCastingMode = CastShadows ? ShadowCastingMode.On : ShadowCastingMode.Off,
                receiveShadows = true,
            };
            foreach (int key in drawList)
            {
                int c = key & 0xffffff, image = (key >> 24) - 8;
                var mesh = meshes[c];
                if (mesh == null) continue;
                Graphics.RenderMesh(rp, mesh, 0, Matrix4x4.Translate(new Vector3(image * f.Period, 0f, 0f)));
            }
        }

        /// <summary>Forget the chunk meshes (a new map, or the terrain changed under them).</summary>
        public void Clear()
        {
            if (meshes != null) foreach (var m in meshes) if (m != null) Object.Destroy(m);
            meshes = null; drawList.Clear(); revision = -1;
        }

        public void Dispose()
        {
            Clear();
            if (material != null) Object.Destroy(material);
        }
    }
}
