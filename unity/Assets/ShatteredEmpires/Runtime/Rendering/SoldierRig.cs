using System;
using UnityEngine;

namespace SE.Runtime.Rendering
{
    /// <summary>
    /// A rigged, animated infantry model from tools/blender/build_soldiers.py: the rest mesh
    /// (Models/Soldier&lt;role&gt;, uv0.x = bone) and its baked bone animation (Models/SoldierAnim&lt;role&gt;,
    /// SEA2 or the older SEA1), uploaded as a float texture that SE/InstancedLit samples per vertex. Each
    /// instance chooses its own frame (instance colour alpha = 2 + frame), so every soldier animates
    /// independently in one instanced draw. Two-pose blends (crossfades and upper-body layers) use the
    /// encoding of docs/art/ANIMATION.md §4 (<see cref="Blend"/>).
    /// </summary>
    public sealed class SoldierRig : IDisposable
    {
        /// <summary>
        /// Baked clips (docs/art/ANIMATION.md §3). The first nine are the 2026-11 set; an older bake lacks the
        /// rest, so every lookup goes through <see cref="Resolve"/>, which falls back to the closest clip baked.
        /// </summary>
        public enum Clip
        {
            Idle, Walk, Run, Aim, Fire, Die, Kneel, Hop, Deploy,
            IdleLook, IdleCheck, WalkAim, Dash, Retreat, Dive, Crawl, Reload, KneelFire, KneelReload,
            Prone, ProneFire, ProneReload, ToKneel, FromKneel, ToProne, FromProne, Cower, Flinch, Throw, Work,
            DieFwd, DieSpin, DieBlast, DieKneel, DieProne, DieBurn,
            // fb/deaths (2026-12-24): knocked back, knees buckling, crumpling, thrown sideways (right / left) and forward by a blast
            DieBack, DieKnees, DieCrumple, DieTumble, DieTumbleL, DieThrown,
            // trailer pass 3: the victors' cheer after a capture (rifle punched up overhead, a bounce on the toes)
            Cheer,
            // fb/infantryanim (2026-12-29): kneel <-> prone without standing up, and flinches built on the stance each plays over
            // (aiming a / b, low ready, kneeling, prone), so the hit torso never jumps to another stance's height
            KneelToProne, ProneToKneel, FlinchA, FlinchB, FlinchLow, FlinchKneel, FlinchProne,
        }
        public const int ClipCount = (int)Clip.FlinchProne + 1;
        public struct ClipInfo { public int Start, Count; public float Fps; public bool Loop; }

        public Mesh Mesh;
        /// <summary>Team-colour overlay (helmet / cap, shoulder pads) on the same bones (Models/SoldierTeam&lt;role&gt;), or null.</summary>
        public Mesh TeamMesh;
        /// <summary>Levels of detail on the same bones (index 0 = <see cref="Mesh"/>; missing levels repeat the level above).</summary>
        public readonly Mesh[] Lods = new Mesh[3], TeamLods = new Mesh[3];
        public Material Material;
        public Texture2D Animation;
        public readonly ClipInfo[] Clips = new ClipInfo[ClipCount];
        /// <summary>Bit b set when deform bone b belongs to the upper body (the layered blend's mask).</summary>
        public int UpperMask;
        /// <summary>bodycam2: the close figure, its team overlay and the first-person cut on the same bones
        /// (Models/SoldierClose&lt;r&gt;, SoldierCloseTeam&lt;r&gt;, SoldierArms&lt;r&gt;, tools/blender/build_soldier_close.py), or null.</summary>
        public Mesh CloseMesh, CloseTeamMesh, ArmsMesh;
        // the baked skinning matrices kept on the CPU (the body cam rides the head bone): per frame, per bone, 3 rows of 4
        float[] bones; int boneCount, frameCount;
        public bool HasBones => bones != null;

        static readonly string[] ClipNames =
        {
            "idle", "walk", "run", "aim", "fire", "die", "kneel", "hop", "deploy",
            "idle_look", "idle_check", "walk_aim", "dash", "retreat", "dive", "crawl", "reload", "kneel_fire", "kneel_reload",
            "prone", "prone_fire", "prone_reload", "to_kneel", "from_kneel", "to_prone", "from_prone", "cower", "flinch", "throw", "work",
            "die_fwd", "die_spin", "die_blast", "die_kneel", "die_prone", "die_burn",
            "die_back", "die_knees", "die_crumple", "die_tumble", "die_tumble_l", "die_thrown",
            "cheer",
            "kneel_to_prone", "prone_to_kneel", "flinch_a", "flinch_b", "flinch_low", "flinch_kneel", "flinch_prone",
        };

        // Fallback for a clip missing from the bake (ANIMATION.md §3), followed until a baked clip is found.
        static readonly Clip[] Fallback =
        {
            Clip.Idle, Clip.Idle, Clip.Walk, Clip.Idle, Clip.Aim, Clip.Idle, Clip.Aim, Clip.Walk, Clip.Kneel,
            Clip.Idle, Clip.Idle, Clip.Walk, Clip.Run, Clip.Run, Clip.Prone, Clip.Prone, Clip.Aim, Clip.Fire, Clip.Kneel,
            Clip.Kneel, Clip.Prone, Clip.Prone, Clip.Kneel, Clip.Aim, Clip.Prone, Clip.Aim, Clip.Kneel, Clip.Aim, Clip.Aim, Clip.Deploy,
            Clip.Die, Clip.Die, Clip.Die, Clip.Die, Clip.Die, Clip.DieFwd,
            Clip.Die, Clip.DieFwd, Clip.DieFwd, Clip.DieBlast, Clip.DieBlast, Clip.DieFwd,
            Clip.Idle,
            Clip.ToProne, Clip.FromProne, Clip.Flinch, Clip.FlinchA, Clip.FlinchA, Clip.FlinchA, Clip.FlinchA,
        };

        static readonly int UpperMaskId = Shader.PropertyToID("_SE_UpperMask");

        /// <summary>Whether this bake contains the clip itself (not a fallback).</summary>
        public bool Has(Clip clip) => Clips[(int)clip].Count > 0;

        /// <summary>The clip to play for <paramref name="clip"/>: itself when baked, else its closest baked fallback.</summary>
        public Clip Resolve(Clip clip)
        {
            for (int guard = 0; guard < 6 && Clips[(int)clip].Count <= 0; guard++) clip = Fallback[(int)clip];
            return clip;
        }

        /// <summary>
        /// Ground a gait clip covers per loop, in rig units (the soldier stands ~.96 tall): 2 x stride / planted share in
        /// tools/blender/build_soldiers.py, whose gaits are keyed every frame so the planted foot moves back at one constant
        /// speed (2026-12-13; the retreat loop holds two strides). The renderer plays a gait clip at this distance per loop,
        /// so the planted foot stays put on the ground. 0 for clips that are not gaits.
        /// </summary>
        public static float Travel(Clip clip) => clip switch
        {
            Clip.Walk => .6071f, Clip.WalkAim => .5f, Clip.Run => 1.3636f, Clip.Dash => 1.35f, Clip.Retreat => 2.7273f, Clip.Crawl => .28f,
            _ => 0f,
        };

        /// <summary>
        /// fb/infantryanim: the flinch built on the stance of the clip a frame belongs to (kneeling, prone, low ready or aiming),
        /// so a hit layered over that frame keeps the torso where it is; the old standing-aim Flinch when the bake has none.
        /// </summary>
        public Clip FlinchFor(float frame)
        {
            var c = Clip.Aim;
            for (int k = 0; k < ClipCount; k++)
            {
                var ci = Clips[k];
                if (ci.Count > 0 && frame >= ci.Start && frame <= ci.Start + ci.Count) { c = (Clip)k; break; }
            }
            var f = c switch
            {
                Clip.Kneel or Clip.KneelFire or Clip.KneelReload or Clip.ToKneel or Clip.ProneToKneel or Clip.Deploy or Clip.Work or Clip.Cower => Clip.FlinchKneel,
                Clip.Prone or Clip.ProneFire or Clip.ProneReload or Clip.Crawl or Clip.Dive or Clip.ToProne or Clip.KneelToProne => Clip.FlinchProne,
                Clip.Idle or Clip.IdleLook or Clip.IdleCheck or Clip.Walk or Clip.Run or Clip.Dash or Clip.Retreat or Clip.Hop or Clip.Cheer
                    or Clip.FromKneel or Clip.FromProne => Clip.FlinchLow,
                _ => Clip.FlinchA,
            };
            return Has(f) ? f : Clip.Flinch;
        }

        /// <summary>The clip's length in seconds (0 when nothing is baked for it).</summary>
        public float Duration(Clip clip)
        {
            var c = Clips[(int)Resolve(clip)];
            return c.Count > 0 && c.Fps > 0 ? c.Count / c.Fps : 0;
        }

        /// <summary>The rig of a role, or null when its model or animation is missing or unreadable.</summary>
        public static SoldierRig Load(int role)
        {
            var mesh = ModelLibrary.Get("Soldier" + role);
            var asset = Resources.Load<TextAsset>("Models/SoldierAnim" + role);
            if (mesh == null || asset == null) return null;
            try
            {
                var rig = new SoldierRig { Mesh = mesh, TeamMesh = ModelLibrary.Get("SoldierTeam" + role) };
                rig.CloseMesh = ModelLibrary.Get("SoldierClose" + role); rig.CloseTeamMesh = ModelLibrary.Get("SoldierCloseTeam" + role); rig.ArmsMesh = ModelLibrary.Get("SoldierArms" + role);
                for (int l = 0; l < 3; l++)
                {
                    rig.Lods[l] = ModelLibrary.GetLod("Soldier" + role, l) ?? mesh;
                    rig.TeamLods[l] = rig.TeamMesh != null ? ModelLibrary.GetLod("SoldierTeam" + role, l) ?? rig.TeamMesh : null;
                }
                rig.Decode(asset.bytes, role);
                Resources.UnloadAsset(asset);
                return rig;
            }
            catch (Exception e)
            {
                Debug.LogWarning("Shattered Empires: soldier animation " + role + " unreadable (" + e.Message + "); using the procedural figure");
                return null;
            }
        }

        void Decode(byte[] d, int role)
        {
            bool sea2 = d.Length >= 20 && d[0] == 'S' && d[1] == 'E' && d[2] == 'A' && d[3] == '2';
            bool sea1 = d.Length >= 16 && d[0] == 'S' && d[1] == 'E' && d[2] == 'A' && d[3] == '1';
            if (!sea1 && !sea2) throw new FormatException("not SEA1/SEA2");
            int bones = BitConverter.ToInt32(d, 4), frames = BitConverter.ToInt32(d, 8), clips = BitConverter.ToInt32(d, 12);
            int o = sea2 ? 20 : 16;
            // SEA1 is the 14-bone 2026-11 skeleton: chest, head, both arms and the weapon form the upper body
            UpperMask = sea2 ? BitConverter.ToInt32(d, 16) : (1 << 1) | (1 << 2) | (1 << 3) | (1 << 4) | (1 << 5) | (1 << 6) | (1 << 13);
            for (int c = 0; c < clips; c++, o += 32)
            {
                string name = System.Text.Encoding.ASCII.GetString(d, o, 16).TrimEnd('\0');
                int index = Array.IndexOf(ClipNames, name);
                if (index < 0) continue;
                int flags = BitConverter.ToInt32(d, o + 28);
                Clips[index] = new ClipInfo { Start = BitConverter.ToInt32(d, o + 16), Count = BitConverter.ToInt32(d, o + 20),
                    Fps = BitConverter.ToSingle(d, o + 24), Loop = (flags & 1) != 0 };
            }
            int floats = bones * frames * 12;
            if (bones <= 0 || frames <= 0 || d.Length != o + floats * 4) throw new FormatException("size mismatch");
            var data = new float[floats];
            Buffer.BlockCopy(d, o, data, 0, floats * 4);
            Animation = new Texture2D(bones * 3, frames, TextureFormat.RGBAFloat, false, true)
            { name = "Soldier animation " + role, filterMode = FilterMode.Point, wrapMode = TextureWrapMode.Clamp, hideFlags = HideFlags.DontUnloadUnusedAsset };
            Animation.SetPixelData(data, 0);
            this.bones = data; boneCount = bones; frameCount = frames;
            Animation.Apply(false, true);
            // never unloaded behind our back (an unused-asset sweep would leave every soldier invisible)
            Material = new Material(RenderResources.Instanced) { name = "SE Soldier " + role, enableInstancing = true, hideFlags = HideFlags.DontUnloadUnusedAsset };
            Material.SetFloat("_Skinned", 1);
            Material.SetTexture("_SE_AnimTex", Animation);
            Material.SetFloat(UpperMaskId, UpperMask);   // an exact integer below 2^24
        }

#if UNITY_EDITOR
        static readonly int SkinnedId = Shader.PropertyToID("_Skinned"), AnimTexId = Shader.PropertyToID("_SE_AnimTex");

        /// <summary>
        /// fb/polishmove (2026-12-28, editor only): re-importing InstancedLit.shader during Play broke the soldiers until
        /// Play restarted. A runtime material's values can be rebuilt from the shader's Properties block on re-import, which
        /// loses the undeclared bone texture and resets _Skinned and the mask: without them the skinning reads nothing. Put
        /// them back when they are gone (one property read per role a frame; compiled out of players).
        /// </summary>
        public void EditorReassert()
        {
            if (Material == null || Animation == null) return;
            // _Skinned alone tells: a re-import resets it together with the texture. Never read the texture back here: the shader does not
            // declare _SE_AnimTex, so GetTexture logs an error per role a frame, which filled the console and the memory (2026-12-29 crash).
            if (Material.GetFloat(SkinnedId) > .5f) return;
            Material.SetFloat(SkinnedId, 1);
            Material.SetTexture(AnimTexId, Animation);
            Material.SetFloat(UpperMaskId, UpperMask);
        }
#endif

        /// <summary>bodycam2: deform bone b's skinning matrix (rest to posed, rig units, Unity space) at a fractional frame.</summary>
        public Matrix4x4 BoneMatrix(int b, float frame)
        {
            var m = Matrix4x4.identity;
            if (bones == null || b < 0 || b >= boneCount) return m;
            float f = Mathf.Clamp(frame, 0f, frameCount - 1.001f);
            int f0 = (int)f, f1 = Mathf.Min(f0 + 1, frameCount - 1);
            float t = f - f0;
            int o0 = (f0 * boneCount + b) * 12, o1 = (f1 * boneCount + b) * 12;
            for (int r = 0; r < 3; r++)
                for (int c = 0; c < 4; c++)
                    m[r, c] = Mathf.Lerp(bones[o0 + r * 4 + c], bones[o1 + r * 4 + c], t);
            return m;
        }

        /// <summary>The baked frame (fractional) for a clip at a time in seconds (loops or holds the last frame).</summary>
        public float Frame(Clip clip, float seconds)
        {
            var c = Clips[(int)Resolve(clip)];
            if (c.Count <= 0) return 0;
            float f = seconds * c.Fps;
            f = c.Loop ? Mathf.Repeat(f, c.Count) : Mathf.Clamp(f, 0f, c.Count - 1.001f);
            return c.Start + f;
        }

        /// <summary>A clip at a phase in [0, 1) (gaits follow the distance walked, not the clock; one-shots clamp).</summary>
        public float Cycle(Clip clip, float phase01)
        {
            var c = Clips[(int)Resolve(clip)];
            if (c.Count <= 0) return 0;
            float p = c.Loop ? Mathf.Repeat(phase01, 1f) : Mathf.Clamp(phase01, 0f, .999f);
            return c.Start + p * c.Count;
        }

        /// <summary>
        /// The instance colour for a soldier (docs/art/ANIMATION.md §4): frame A with weight 1 - w, frame B with weight
        /// w, over the whole body or (upperOnly) only the bones in <see cref="UpperMask"/>. With w ≈ 0 it is the
        /// plain encoding (rgb tint, alpha 2 + frame), so a figure that is not blending costs nothing extra in the shader.
        /// </summary>
        public static Vector4 Blend(Vector3 tint, float frameA, float frameB, float w, bool upperOnly)
        {
            if (w <= .004f) return new Vector4(tint.x, tint.y, tint.z, 2f + frameA);
            int r = Mathf.Clamp(Mathf.RoundToInt(tint.x * 255f), 0, 255), g = Mathf.Clamp(Mathf.RoundToInt(tint.y * 255f), 0, 255),
                b = Mathf.Clamp(Mathf.RoundToInt(tint.z * 255f), 0, 255);
            float packed = r * 65536 + g * 256 + b;
            float weight = Mathf.Clamp01(w);
            return new Vector4(packed, -(2f + frameB), upperOnly ? 2f + weight : weight, 2f + frameA);
        }

        public void Dispose()
        {
            if (Material != null) UnityEngine.Object.Destroy(Material);
            if (Animation != null) UnityEngine.Object.Destroy(Animation);
        }
    }
}
