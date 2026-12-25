using Newtonsoft.Json.Linq;
using SE.Runtime.Input;
using SE.Runtime.Military;
using SE.Runtime.Rendering;
using UnityEngine;

namespace SE.Runtime.App
{
    /// <summary>
    /// Body cam controls (bodycam2, 2026-12-23, user: "mouse look and WASD in the body cam"). While a unit's view is open:
    /// <list type="bullet">
    /// <item>the mouse looks around (BodyCam.Look): on foot the head and then the body; on a vehicle or aircraft the camera
    /// on its mount, held clear of the hull or airframe (a turret view free-looks); left alone it settles back to the mount.
    /// The cursor is locked while looking; Left Alt frees it (again to capture it).</item>
    /// <item>W/A/S/D (or the arrows) move the unit shown, relative to where the camera faces: on foot W forward, S back, A and
    /// D strafe; on a vehicle W and S drive along the hull and A and D steer. They go out as short move orders through the
    /// normal command path ('move' with drive: the server checks ownership, distance and rate like any order), refreshed a
    /// few times a second while a key is held, and a stop when the keys are let go. Only one's own ground units: a
    /// spectator, an ally's or an enemy's unit, or an aircraft can only be looked around from.</item>
    /// <item>the strategy overlays are not drawn (UnitRenderer.HideOverlays, the territory line, order lines and markers,
    /// placement; GameBootstrap.cs) and the controls take their keys from the orders (InputFacade.BodyCamKeys).</item>
    /// </list>
    /// </summary>
    public sealed partial class GameBootstrap
    {
        static readonly int FirstPersonId = Shader.PropertyToID("_SE_FirstPerson");
        static readonly int FillId = Shader.PropertyToID("_SE_BodyCamFill");
        const float BodyCamFill = .6f;
        /// <summary>Degrees of look per pixel of mouse movement.</summary>
        const float BodyCamLookPerPixel = .11f;
        /// <summary>Seconds between drive orders while a key is held (the server drops faster ones: actionGame.js).</summary>
        const float DriveInterval = .25f;
        bool bcCursorFree, bcCursorOwned, bcDriving, bcOverlaysHidden;
        int bcDriveUnit;
        float bcDriveAt = -100f;
        Vector3 bcDriveDir;
        /// <summary>The capture tools' stand-in for the drive keys (x: D minus A, y: W minus S); zero: the keyboard.</summary>
        Vector2 bcSimDrive;
        float bcDriveClear = -1f;
        // trailer pass 3: the capture rig's stand-in for the right mouse button (the tank gunner's sight)
        bool bcSimSight;
        string bcDriveReply = "";   // the server's answer to the last drive order (capture logs)

        /// <summary>BodyCamBegin, every frame: the overlays, the cursor, the look and the drive keys.</summary>
        void BodyCamControl(bool playing)
        {
            bool shown = bodyCam.Viewing;
            if (shown != bcOverlaysHidden)
            {
                bcOverlaysHidden = shown;
                Shader.SetGlobalFloat(FirstPersonId, shown ? 1f : 0f);
                Shader.SetGlobalFloat(FillId, shown ? BodyCamFill : 0f);   // bodycam3: the ambient fill for faces in shade up close
            }
            UnitRenderer.HideOverlays = shown;
            InputFacade.BodyCamKeys = shown;
            if (shown) UnitRenderer.HoverId = 0;   // no hover ring or role glyph through the lens

            bool live = shown && playing && bodyCam.Mode == SE.Runtime.CameraControl.BodyCam.State.Live;
            // the cursor: locked while looking (Left Alt frees it and takes it again); back as it was when the view closes
            if (live)
            {
                if (InputFacade.BodyCamPressed(KeyCode.LeftAlt)) bcCursorFree = !bcCursorFree;
                bool capture = !bcCursorFree && Application.isFocused && !reviewCapturing;   // the capture tools drive the look themselves
                Cursor.lockState = capture ? CursorLockMode.Locked : CursorLockMode.None;
                Cursor.visible = !capture;
                bcCursorOwned = true;
                if (capture)
                {
                    var d = InputFacade.MouseDelta;
                    if (d.sqrMagnitude > 0f) bodyCam.Look(d.x * BodyCamLookPerPixel, -d.y * BodyCamLookPerPixel);
                }
            }
            else if (bcCursorOwned)
            {
                bcCursorOwned = false; bcCursorFree = false;
                Cursor.lockState = CursorLockMode.None; Cursor.visible = true;
            }

            // trailer pass 3: the right mouse button held looks through a tank's gunner's sight (BodyCam.GunnerSight)
            bodyCam.GunnerSight = live && (bcSimSight || !reviewCapturing && Application.isFocused && InputFacade.RightHeld);

            // driving: one's own ground unit only (no new trust in the client: the server validates every order)
            int id = bodyCam.UnitId;
            bool mine = live && net != null && !session.Spectator && session.Units.TryGet(id, out var r) && r.Owner == session.CivId && r.Hp > 0;
            bodyCam.CanDrive = mine && bodyCam.Category != 2;
            bool povNow = units.Pov.Frame == units.PovFrame;   // a frame without the unit's pose sends nothing (and stops nothing)
            float fwd = 0f, side = 0f;
            if (bodyCam.CanDrive && !reviewCapturing)
            {
                if (InputFacade.BodyCamHeld(KeyCode.W) || InputFacade.BodyCamHeld(KeyCode.UpArrow)) fwd += 1f;
                if (InputFacade.BodyCamHeld(KeyCode.S) || InputFacade.BodyCamHeld(KeyCode.DownArrow)) fwd -= 1f;
                if (InputFacade.BodyCamHeld(KeyCode.D) || InputFacade.BodyCamHeld(KeyCode.RightArrow)) side += 1f;
                if (InputFacade.BodyCamHeld(KeyCode.A) || InputFacade.BodyCamHeld(KeyCode.LeftArrow)) side -= 1f;
            }
            if (bodyCam.CanDrive && bcSimDrive != Vector2.zero) { fwd = bcSimDrive.y; side = bcSimDrive.x; }
            bool keys = fwd != 0f || side != 0f;
            bodyCam.Driving = keys;
            if (keys)
            {
                var pov = units.Pov;
                Vector3 dir;
                float reach;
                if (bodyCam.Category == 0)
                {
                    // on foot: where the camera looks, flattened; A and D step sideways to it
                    var f = rts.Cam.transform.forward; f.y = 0f;
                    if (f.sqrMagnitude < 1e-6f) f = pov.Rotation * Vector3.forward;
                    f.Normalize();
                    var right = new Vector3(f.z, 0f, -f.x);
                    dir = f * fwd + right * side;
                    reach = .14f;   // about 3.5 m ahead
                }
                else
                {
                    // a vehicle: along its hull, A and D turning the way it is driven (steering stays a hull matter, so a
                    // gunner's free look does not drive it sideways); S backs off the way it came
                    var f = pov.Body * Vector3.forward; f.y = 0f;
                    if (f.sqrMagnitude < 1e-6f) f = Vector3.forward;
                    f.Normalize();
                    float steer = side * (fwd < 0f ? -38f : 38f);
                    dir = Quaternion.Euler(0f, steer, 0f) * (fwd < 0f ? -f : f);
                    reach = .5f;    // about 12 m (the server takes up to .6): the vehicle keeps rolling between orders
                }
                dir.y = 0f; dir.Normalize();
                // bodycam3: ruins, decor houses and base dressing are composed on the client only, so the server's paths
                // run through them; the drive stops short of their walls instead (CityRenderer.DriveGuard.cs)
                bool vehicle = bodyCam.Category != 0;
                float clear = city != null ? city.ClearAhead(pov.Point, dir, reach, vehicle ? .035f : .009f, vehicle ? .05f : .06f) : reach;
                bcDriveClear = clear;
                if (clear < (vehicle ? .03f : .012f))
                {
                    if (bcDriving && net != null && bcDriveUnit > 0)
                        net.Command(new JObject { ["c"] = "move", ["units"] = new JArray(bcDriveUnit), ["drive"] = true, ["stop"] = true }, reply => { });
                    bcDriving = false; bcDriveDir = Vector3.zero;
                    return;
                }
                // trailer pass 3: a full step (no wall in the way) also sends its direction, so the server lays it out from
                // where the simulation has the vehicle; the vehicle drawn here trails that by the interpolation delay, and
                // a step aimed from here ended at or behind the real vehicle (it braked and stopped between steps)
                bool full = vehicle && clear >= reach - 1e-4f;
                reach = clear;
                bool turned = Vector3.Angle(dir, bcDriveDir) > 20f;
                if (povNow && (!bcDriving || Time.unscaledTime - bcDriveAt >= (turned ? .15f : DriveInterval)))
                {
                    var at = MapSpace.ToMap(pov.Point + dir * reach);
                    var order = new JObject
                    {
                        ["c"] = "move", ["units"] = new JArray(id), ["drive"] = true,
                        ["point"] = new JObject { ["x"] = session.World.Grid.BaseX(at.x), ["z"] = at.z },
                    };
                    if (full)
                    {
                        var from = MapSpace.ToMap(pov.Point);
                        float mdx = at.x - from.x, mdz = at.z - from.z;
                        if (Mathf.Abs(mdx) < 2f && mdx * mdx + mdz * mdz > 1e-8f)   // not across the map's wrap seam
                            order["dir"] = new JObject { ["x"] = mdx, ["z"] = mdz };
                    }
                    net.Command(order, reply => bcDriveReply = reply == null ? "" : reply.T + " " + reply.Error + " " + reply.ErrorCode);
                    bcDriveAt = Time.unscaledTime; bcDriveDir = dir; bcDriveUnit = id;
                }
                bcDriving = true;
            }
            else if (bcDriving)
            {
                // the keys let go (or the view closed, or the unit is not ours any more): it stops where it is
                bcDriving = false;
                if (net != null && bcDriveUnit > 0)
                    net.Command(new JObject { ["c"] = "move", ["units"] = new JArray(bcDriveUnit), ["drive"] = true, ["stop"] = true }, reply => { });
                bcDriveDir = Vector3.zero;
            }
        }
    }
}
