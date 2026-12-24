using SE.Runtime.CameraControl;
using SE.Runtime.Effects;
using SE.Runtime.Input;
using SE.Runtime.UI;
using SE.Runtime.Rendering;
using UnityEngine;

namespace SE.Runtime.App
{
    /// <summary>
    /// Body cam (2026-12-23): a selected unit's own point of view, filmed like helmet or body-cam footage
    /// (Camera/BodyCam.cs for the mount and its motion, Effects/BodyCamPost.cs for the look, Hud.BodyCam.cs for the
    /// overlay). Opened from the eye on the selected unit's card or the body cam key (V; N with the WASD camera keys);
    /// the key again, the eye, Escape or a right click leave it, and so do the menu, the end of the match and the unit's
    /// death (after a moment of lost signal). The game keeps running while it is shown.
    /// </summary>
    public sealed partial class GameBootstrap
    {
        BodyCam bodyCam;
        BodyCamPost bodyCamPost;
        int bodyCamInputFrame = -1;

        /// <summary>The unit's point of view is shown (input goes to the view, not the battlefield).</summary>
        bool BodyCamViewing => bodyCam != null && bodyCam.Viewing;

        void InitBodyCam()
        {
            bodyCam = new BodyCam(rts);
            bodyCamPost = new BodyCamPost(bodyCam);
            units.ShotNoted += (shooter, target) =>
            {
                bodyCam.OnShot(shooter, target, session.Units);
                // trailer lane 2026-12-24: the wearer's own rifle by the ear (AudioDirector.BodyCam.cs)
                if (shooter == bodyCam.UnitId && bodyCam.Mode == BodyCam.State.Live) audioDirector?.BodyCamShot(bodyCam.Category, bodyCam.UnitType);
            };
            // trailer lane 2026-12-24 (user: "there's no firing animation or muzzle shake or anything"): the wearer's own shot at
            // his own muzzle: the flash and its light, the round's tracer, brass and smoke; a gun's blast throws up the dust
            bodyCam.OwnShot = (muzzle, dir, target, heavy) =>
            {
                var world = session?.World; if (fx == null || world == null) return;
                var m = (Unity.Mathematics.float3)MapSpace.ToMap(muzzle); var d = (Unity.Mathematics.float3)MapSpace.ToMap(dir);
                var to = heavy ? m : m + d * 3f;
                if (!heavy && target > 0 && units.TryGetPosition(session.Units, target, out var tp)) to = new Unity.Mathematics.float3(tp.x, world.GroundHeight(tp.x, tp.y) + .03f, tp.y);
                fx.PovShot(m, d, to, heavy, world.GroundHeight(m.x, m.z));
            };
            fx.Blast += bodyCam.OnBlast;
            Hud.BodyCamToggle = PerfFlags.OffBodycam ? null : (System.Action<int>)ToggleBodyCam;
            Hud.BodyCamUnit = () => bodyCam != null && bodyCam.Viewing ? bodyCam.UnitId : -1;
        }

        /// <summary>The eye button: open this unit's view, or leave it when it is the one shown.</summary>
        void ToggleBodyCam(int id)
        {
            if (bodyCam == null || phase != Phase.Playing) return;
            if (bodyCam.Viewing && (id <= 0 || id == bodyCam.UnitId)) { bodyCam.Exit(session.Units, units); bodyCamInputFrame = Time.frameCount; return; }
            if (id > 0) bodyCam.Enter(id, session.Units, units);
        }

        /// <summary>Opens the view of a unit for the capture tools (GameBootstrap.FeedbackShots.cs).</summary>
        bool EnterBodyCam(int id) => bodyCam != null && bodyCam.Enter(id, session.Units, units);

        /// <summary>Present, right after the command camera's update: keys, leaving, and the view's frame start.</summary>
        void BodyCamBegin(float dt)
        {
            if (bodyCam == null) return;
            bool playing = phase == Phase.Playing && !(hud?.MenuVisible ?? false);
            if (bodyCam.Viewing && !playing) bodyCam.Exit(session.Units, units);
            if (playing && !PerfFlags.OffBodycam)
            {
                if (InputFacade.Action("bodycam"))
                {
                    bodyCamInputFrame = Time.frameCount;
                    if (bodyCam.Viewing) bodyCam.Exit(session.Units, units);
                    else
                    {
                        int pick = -1, n = 0;
                        foreach (int id in units.Selected) { pick = id; if (++n > 1) break; }
                        if (n == 1) bodyCam.Enter(pick, session.Units, units);
                        else commander.Say(n == 0 ? "Select a unit for its body cam" : "Select one unit for its body cam", false, Time.unscaledTime);
                    }
                }
                else if (bodyCam.Viewing && (InputFacade.Pressed(KeyCode.Escape) || InputFacade.RightDown))
                {
                    commander.EscapeFrame = Time.frameCount;   // Escape leaves the view, not into the pause menu
                    bodyCamInputFrame = Time.frameCount;
                    bodyCam.Exit(session.Units, units);
                }
            }
            BodyCamControl(playing && !PerfFlags.OffBodycam);   // bodycam2: overlays, cursor, mouse look, WASD (GameBootstrap.BodyCamControl.cs)
            bodyCam.BeginFrame(dt, session.Units, units);
            Atmosphere.NoDepthOfField = bodyCam.Viewing;
        }

        /// <summary>The commander sees the pointer as over the interface while the view is shown (no orders by click).</summary>
        bool BodyCamTakesPointer => BodyCamViewing || bodyCamInputFrame == Time.frameCount;

        /// <summary>Present, right after the units are drawn: the exact pose of the view this frame.</summary>
        void BodyCamEnd(float dt)
        {
            if (bodyCam == null) return;
            bodyCam.EndFrame(dt, session.Units, units);
        }

        /// <summary>Present, after the atmosphere: the view's own fog, footage pass, sound and overlay.</summary>
        void BodyCamPresent()
        {
            if (bodyCam == null) return;
            if (bodyCam.Viewing)
            {
                // at eye level the haze starts close and closes the far ground off (the command view's fog is set for height).
                // bodycam2: clear air (was 1.5 to 90, a grey wash over everything past ~40 m): aerial haze from ~100 m,
                // closing the far ground off at the far plane
                RenderSettings.fogStartDistance = 4f;
                RenderSettings.fogEndDistance = 150f;
            }
            bodyCamPost?.Update(rts.Cam);
            if (audioDirector != null)
            {
                // close mic: the world through a helmet microphone, dipping hard for a moment after a close blast
                float deafen = bodyCam.Deafen * Mathf.Exp(-Mathf.Max(0f, Time.time - bodyCam.DeafenAt) / 1.6f);
                audioDirector.CloseMic(bodyCam.Viewing, Mathf.Lerp(bodyCam.Category == 0 ? 7000f : 4200f, 700f, Mathf.Clamp01(deafen)));
                // trailer lane 2026-12-24: his breathing, footfalls, kit, the squad radio and the signal's static (AudioDirector.BodyCam.cs)
                audioDirector.BodyCam(bodyCam.Mode == BodyCam.State.Live, bodyCam.Category, bodyCam.Breath, bodyCam.Steps, bodyCam.StepStrength,
                    bodyCam.StaticBurst, atmosphere != null ? atmosphere.SnowCover : 0f, Time.unscaledDeltaTime);
            }
            hud?.DrawBodyCam(bodyCam);
        }

        void ResetBodyCam()
        {
            if (bodyCam == null) return;
            bodyCam.Reset(session.Units, units);
            BodyCamControl(false);   // bodycam2: the cursor, the overlays and the keys back as they were
            Atmosphere.NoDepthOfField = false;
            audioDirector?.CloseMic(false, 22000f);
            hud?.DrawBodyCam(bodyCam);
        }
    }
}
