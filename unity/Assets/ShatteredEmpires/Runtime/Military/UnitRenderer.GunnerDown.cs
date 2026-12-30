using System.Collections.Generic;
using SE.Runtime.Rendering;
using UnityEngine;

namespace SE.Runtime.Military
{
    /// <summary>
    /// fb/gunner (2026-12-30, user: "the humvee still has the soldier on top even once it's on fire"): the armoured car, the
    /// technical and the scout buggy carry a gunner standing in the open at the gun, modelled into the mount. Once the vehicle
    /// burns (hp under 35, the deck fire of EffectsRenderer.VehicleBurn) he is off the gun: the same models are drawn with his
    /// triangles left out, close up (the mounts, the buggy) and as merged LODs, and in the hidden-unit silhouette. Repaired, he
    /// is back. The wreck has no crew at all (WarzoneRenderer.UnitWrecks.cs).
    /// </summary>
    public sealed partial class UnitRenderer
    {
        const int GunnerFabric = 8, GunnerSkin = 13;   // SurfaceKind of cloth, webbing and gloves, and of faces
        const float BurnHp = 35f, GunnerBackHp = 42f;

        bool[] gunnerDown = new bool[0];

        /// <summary>Off the gun under <see cref="BurnHp"/>, back above <see cref="GunnerBackHp"/> (so a repair does not flicker him).</summary>
        void StepGunner(int slot, float hp) => gunnerDown[slot] = hp < (gunnerDown[slot] ? GunnerBackHp : BurnHp);

        /// <summary>The model without its gunner, or <paramref name="whole"/> when it is not authored. On the armoured car and
        /// both mounts he is the only cloth and skin; the technical's driver sits forward of the bed; the buggy's gunner stands
        /// between its front seats and the tarp roll at the back.</summary>
        static Mesh GunnerDownMesh(string name, Mesh whole)
        {
            float back = float.MinValue, front = float.MaxValue;
            if (name.StartsWith("Scout", System.StringComparison.Ordinal)) { back = -.30f; front = -.15f; }
            else if (name.StartsWith("Technical_", System.StringComparison.Ordinal)) front = -.25f;
            var mesh = ModelLibrary.GetEdited(name, "gunnerdown", (p, nrm, surf, index) =>
            {
                var kept = new List<int>(index.Length);
                for (int i = 0; i + 2 < index.Length; i += 3)
                {
                    int a = index[i], b = index[i + 1], c = index[i + 2];
                    int s = Mathf.RoundToInt(surf[a].x);
                    float z = (p[a].z + p[b].z + p[c].z) / 3f;
                    if ((s == GunnerFabric || s == GunnerSkin) && z > back && z < front) continue;
                    kept.Add(a); kept.Add(b); kept.Add(c);
                }
                return kept.ToArray();
            });
            return mesh != null ? mesh : whole;
        }

        /// <summary>The merged LOD to draw for this vehicle: without the gunner while it burns.</summary>
        VLod GunnerDownLod(VLod m, int slot)
        {
            if (!gunnerDown[slot]) return m;
            var down = m == VLod.ArmoredCar ? VLod.ArmoredCarDown : m == VLod.Technical ? VLod.TechnicalDown : m == VLod.Scout ? VLod.ScoutDown : m;
            return merged[(int)down] != null ? down : m;
        }
    }
}
