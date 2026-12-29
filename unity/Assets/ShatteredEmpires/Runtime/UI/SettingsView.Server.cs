using SE.Runtime.App;
using UnityEngine;
using UnityEngine.UIElements;

namespace SE.Runtime.UI
{
    /// <summary>
    /// Settings › Server: host your own server (user request 2026-12-28). A switch starts or stops the game's own server on
    /// this PC (<see cref="LocalServerHost"/>; off by default, never started on its own), with the port, the addresses
    /// friends join with and what to forward on a router. The game opens no firewall or router port itself.
    /// </summary>
    public sealed partial class SettingsView
    {
        void ServerTab(VisualElement c)
        {
            UiKit.Text("Run a Shattered Empires server on this PC and play on it with friends. It stays off until you switch it on, and stops when you switch it off or quit the game.", "se-settings-note", c);

            Toggle hostSwitch = null;
            TextField portField = null;
            Label status = null, detail = null, lanText = null, forwardText = null;
            UnityEngine.UIElements.Button mine = null;   // assigned before Refresh can run (captured by the local function)
            hostSwitch = UiKit.Switch(LocalServerHost.Running || LocalServerHost.Starting, v =>
            {
                if (v) { if (!LocalServerHost.Start()) hostSwitch.SetValueWithoutNotify(false); }
                else LocalServerHost.Stop();
                Refresh();
            });
            UiKit.SettingRow("Host a server on this PC", hostSwitch, c);

            portField = new TextField { value = LocalServerHost.Port.ToString() };
            portField.AddToClassList("se-menu-field");
            portField.style.width = 110;
            portField.maxLength = 5;
            portField.tooltip = "The TCP port the server listens on (1024-65535; default " + LocalServerHost.DefaultPort + "). Change it while the server is off.";
            portField.RegisterValueChangedCallback(e =>
            {
                if (int.TryParse(e.newValue, out int p) && p >= 1024 && p <= 65535) { LocalServerHost.Port = p; Refresh(); }
            });
            UiKit.SettingRow("Port", portField, c);

            status = UiKit.Text("", "se-setting-label", null);
            status.style.whiteSpace = WhiteSpace.Normal;
            UiKit.SettingRow("Status", status, c);
            detail = UiKit.Text("", "se-settings-note", c);   // the full state and any error (the row label is short)

            var play = UiKit.El(null, null);
            play.style.flexDirection = FlexDirection.Row;
            mine = UiKit.Button("Play on my server", () => { if (game != null) game.Server = LocalServerHost.LoopbackUrl; Refresh(); }, play);
            mine.tooltip = "Lobbies you host and codes you join now use the server on this PC";
            var pub = UiKit.Button("Public server", () => { if (game != null) game.Server = LaunchOptions.PublicServer; Refresh(); }, play);
            pub.tooltip = "Back to the public server";
            UiKit.SettingRow("Play on", play, c);

            var lanRow = UiKit.El(null, null);
            lanRow.style.flexDirection = FlexDirection.Row;
            lanText = UiKit.Text("", "se-setting-label", lanRow);
            UiKit.Button("Copy", () => GUIUtility.systemCopyBuffer = LanUrl(), lanRow).tooltip = "Copy the address for friends on your network";
            UiKit.SettingRow("Friends on your network", lanRow, c);

            var publicField = new TextField { value = LocalServerHost.PublicHost };
            publicField.AddToClassList("se-menu-field");
            publicField.style.flexGrow = 1;
            publicField.maxLength = 80;
            publicField.tooltip = "Your public IP address or a DNS name, for friends over the internet (Steam invites carry it)";
            publicField.RegisterValueChangedCallback(e => { LocalServerHost.PublicHost = e.newValue; Refresh(); });
            UiKit.SettingRow("Your public address", publicField, c);
            var copyRow = UiKit.El(null, null);
            copyRow.style.flexDirection = FlexDirection.Row;
            UiKit.Button("Copy friends' address", () => GUIUtility.systemCopyBuffer = LocalServerHost.FriendUrl(), copyRow).tooltip =
                "Copy the address friends over the internet enter (your public address, or else your network address)";
            UiKit.SettingRow("Friends over the internet", copyRow, c);

            forwardText = UiKit.Text("", "se-settings-note", c);
            UiKit.Text("How friends join: Multiplayer › Advanced › Server, paste your address, then Join by code with your lobby's code (a Steam invite fills the address in for them). " +
                "While you host, your PC runs every match on the server for everyone, so large matches need a strong PC. Switching the server off ends the matches on it.", "se-settings-note", c);

            var logBox = UiKit.Text("", "se-settings-note", null);
            logBox.style.display = DisplayStyle.None;
            UiKit.SettingRow("Server log", UiKit.Button("Show the last lines", () =>
            {
                logBox.text = LocalServerHost.Tail();
                if (logBox.text.Length == 0) logBox.text = "(nothing yet)";
                logBox.style.display = logBox.resolvedStyle.display == DisplayStyle.None ? DisplayStyle.Flex : DisplayStyle.None;
            }), c);
            c.Add(logBox);

            void Refresh()
            {
                bool on = LocalServerHost.Running || LocalServerHost.Starting;
                if (hostSwitch.value != on) hostSwitch.SetValueWithoutNotify(on);
                hostSwitch.EnableInClassList("se-switch--on", on);
                portField.SetEnabled(!on);
                mine.SetEnabled(LocalServerHost.Running);
                bool usingIt = game != null && game.Server == LocalServerHost.LoopbackUrl;
                status.text = LocalServerHost.Running ? (usingIt ? "Running, you play on it" : "Running") : LocalServerHost.Starting ? "Starting…" : "Off";
                detail.text = LocalServerHost.Status + (LocalServerHost.Running ? usingIt ? " Lobbies you host and codes you join use it." : " Press Play on my server to use it." : "");
                lanText.text = LanUrl();
                var lan = LocalServerHost.LanAddresses();
                string pc = lan.Count > 0 ? lan[0] : "this PC";
                forwardText.text = "Friends over the internet: on your router, forward TCP port " + LocalServerHost.Port + " to " + pc +
                    ". When Windows asks whether Node.js may use your networks, allow it. The game opens no ports itself. Find your public address by searching \"what is my IP\" in a browser.";
            }
            Refresh();
            // the state changes on its own (the server starts listening, or stops): a light poll while the tab is shown
            status.schedule.Execute(Refresh).Every(500);
        }

        static string LanUrl()
        {
            var lan = LocalServerHost.LanAddresses();
            return lan.Count > 0 ? "ws://" + lan[0] + ":" + LocalServerHost.Port + "/ws" : "(no network connection)";
        }

        static void ServerDefaults()
        {
            if (!LocalServerHost.Running && !LocalServerHost.Starting) LocalServerHost.Port = LocalServerHost.DefaultPort;
            LocalServerHost.PublicHost = "";
        }
    }
}
