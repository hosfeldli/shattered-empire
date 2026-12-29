using System;
using System.IO;
using UnityEditor;
using UnityEditor.Build.Reporting;
using UnityEngine;

namespace SE.EditorTools
{
    /// <summary>
    /// Command-line builds (CI and local):
    ///   Unity -batchmode -quit -projectPath unity -executeMethod SE.EditorTools.BuildScript.BuildWindows [-buildOutput PATH] [-il2cpp]
    /// Exits non-zero when the build fails, so CI stops. The scripting backend is Mono unless -il2cpp is given
    /// (ProjectSetup.Run; IL2CPP needs the Visual Studio C++ build tools). The output folder is cleared of the other
    /// backend's files first, so a Mono build over an IL2CPP one (or the reverse) never ships both.
    /// </summary>
    public static class BuildScript
    {
        static string Arg(string name, string def)
        {
            var args = Environment.GetCommandLineArgs();
            for (int i = 0; i + 1 < args.Length; i++) if (args[i] == name) return args[i + 1];
            return def;
        }

        static string GitShortHead()
        {
            try
            {
                var psi = new System.Diagnostics.ProcessStartInfo("git", "rev-parse --short=7 HEAD")
                {
                    WorkingDirectory = Path.GetFullPath(Path.Combine(Application.dataPath, "..", "..")),
                    RedirectStandardOutput = true, UseShellExecute = false, CreateNoWindow = true,
                };
                using (var p = System.Diagnostics.Process.Start(psi))
                {
                    string sha = p.StandardOutput.ReadToEnd().Trim();
                    p.WaitForExit(5000);
                    return p.ExitCode == 0 ? sha : "";
                }
            }
            catch { return ""; }
        }

        [MenuItem("Shattered Empires/Build Windows x64")]
        public static void BuildWindows() => Build(BuildTarget.StandaloneWindows64, Arg("-buildOutput", "Build/Windows/ShatteredEmpires.exe"));

        [MenuItem("Shattered Empires/Build macOS")]
        public static void BuildMac() => Build(BuildTarget.StandaloneOSX, Arg("-buildOutput", "Build/macOS/ShatteredEmpires.app"));

        static void Build(BuildTarget target, string output)
        {
            ProjectSetup.Run();
            PlayerSettings.fullScreenMode = FullScreenMode.FullScreenWindow;
            PlayerSettings.resizableWindow = true;
            Directory.CreateDirectory(Path.GetDirectoryName(Path.GetFullPath(output)));
            var backend = PlayerSettings.GetScriptingBackend(UnityEditor.Build.NamedBuildTarget.Standalone);
            if (target == BuildTarget.StandaloneWindows64) ClearOtherBackend(output, backend == ScriptingImplementation.IL2CPP);
            var options = new BuildPlayerOptions
            {
                scenes = new[] { "Assets/ShatteredEmpires/Scenes/Main.unity" },
                locationPathName = output,
                target = target,
                options = Arg("-development", "0") == "1" ? BuildOptions.Development : BuildOptions.None,
            };
            var report = BuildPipeline.BuildPlayer(options);
            var s = report.summary;
            Debug.Log($"Shattered Empires build {s.result} ({backend}): {s.totalSize / 1048576} MB, {s.totalErrors} errors, {s.totalTime.TotalSeconds:F0} s -> {output}");
            if (s.result == BuildResult.Succeeded)
            {
                // Steam app id next to the player (SteamInvites also reads it when started from a shortcut):
                // -steamAppId <id> or SE_STEAM_APP_ID, else Steam's development app (Spacewar, 480) until the
                // game has its own. A Steam-launched game gets its id from Steam and ignores this file.
                var dir = Path.GetDirectoryName(Path.GetFullPath(output));
                string appId = Arg("-steamAppId", Environment.GetEnvironmentVariable("SE_STEAM_APP_ID") ?? "480").Trim();
                if (!uint.TryParse(appId, out uint parsedAppId) || parsedAppId == 0) appId = "480";
                File.WriteAllText(Path.Combine(dir, "steam_appid.txt"), appId);
                Debug.Log("steam_appid.txt = " + appId);

                // build stamp for the in-app updater (Runtime/App/Updater.cs): -buildId <sha> (tools/release.ps1
                // passes it), else SE_BUILD_ID, else the repository's short HEAD. tools/release.ps1 rewrites
                // this file in the release ZIP with the published build id and date.
                string buildId = Arg("-buildId", Environment.GetEnvironmentVariable("SE_BUILD_ID") ?? GitShortHead()).Trim();
                string buildVersion = Arg("-buildVersion", Environment.GetEnvironmentVariable("SE_BUILD_VERSION") ?? "").Trim();
                if (!string.IsNullOrEmpty(buildId))
                {
                    File.WriteAllText(Path.Combine(dir, "build_id.txt"),
                        $"build={buildId}\nversion={buildVersion}\ndate={DateTime.UtcNow:yyyy-MM-ddTHH:mm:ss.fffZ}\n");
                    Debug.Log("build_id.txt = " + buildId);
                }
                CopyServerHost(dir);
            }
            if (Application.isBatchMode) EditorApplication.Exit(s.result == BuildResult.Succeeded ? 0 : 1);
        }

        /// <summary>aabal (host your own server, Settings › Server; Runtime/App/LocalServerHost.cs): the game's own Node server
        /// next to the player, in ServerHost/: server/ (the repository's, as built), node_modules/ws (its one dependency, with its
        /// licence) and a package.json marking the folder as ES modules. About 4 MB. No Node runtime: the player's installed
        /// Node.js is used, unless the release ZIP bundles one: tools/release.ps1 adds Node 22 LTS as ServerHost/node/node.exe
        /// (tools/bundle-node.ps1) unless -NoBundleNode.</summary>
        static void CopyServerHost(string dir)
        {
            try
            {
                string repo = Path.GetFullPath(Path.Combine(Application.dataPath, "..", ".."));
                string src = Path.Combine(repo, "server"), ws = Path.Combine(repo, "node_modules", "ws");
                if (!File.Exists(Path.Combine(src, "index.js")) || !Directory.Exists(ws)) { Debug.LogWarning("ServerHost: server/ or node_modules/ws missing; the build cannot host a server"); return; }
                string host = Path.Combine(dir, "ServerHost");
                if (Directory.Exists(host)) Directory.Delete(host, true);
                CopyTree(src, Path.Combine(host, "server"));
                CopyTree(ws, Path.Combine(host, "node_modules", "ws"));
                File.WriteAllText(Path.Combine(host, "package.json"), "{\n  \"name\": \"shattered-empires-server\",\n  \"private\": true,\n  \"type\": \"module\"\n}\n");
                Debug.Log("ServerHost copied -> " + host);
            }
            catch (Exception e) { Debug.LogWarning("ServerHost: could not copy the server: " + e.Message); }
        }

        static void CopyTree(string from, string to)
        {
            Directory.CreateDirectory(to);
            foreach (var f in Directory.GetFiles(from)) File.Copy(f, Path.Combine(to, Path.GetFileName(f)), true);
            foreach (var d in Directory.GetDirectories(from))
            {
                string name = Path.GetFileName(d);
                if (name == "node_modules" || name.StartsWith(".")) continue;
                CopyTree(d, Path.Combine(to, name));
            }
        }

        /// <summary>Removes the files only the other scripting backend writes from a Windows player folder: IL2CPP's
        /// GameAssembly.dll, &lt;name&gt;_Data/il2cpp_data and the &lt;name&gt;_BackUpThisFolder_ButDontShipItWithYourGame
        /// folder before a Mono build; the managed assemblies (&lt;name&gt;_Data/Managed) and MonoBleedingEdge before an
        /// IL2CPP build. Unity overwrites its own files but leaves the other backend's, and a folder holding both ships both.</summary>
        static void ClearOtherBackend(string output, bool il2cpp)
        {
            var dir = Path.GetDirectoryName(Path.GetFullPath(output));
            var name = Path.GetFileNameWithoutExtension(output);
            if (!Directory.Exists(dir)) return;
            void File_(string p) { if (File.Exists(p)) { File.Delete(p); Debug.Log("cleared " + p); } }
            void Dir_(string p) { if (Directory.Exists(p)) { Directory.Delete(p, true); Debug.Log("cleared " + p); } }
            try
            {
                if (il2cpp)
                {
                    Dir_(Path.Combine(dir, name + "_Data", "Managed"));
                    Dir_(Path.Combine(dir, "MonoBleedingEdge"));
                }
                else
                {
                    File_(Path.Combine(dir, "GameAssembly.dll"));
                    Dir_(Path.Combine(dir, name + "_Data", "il2cpp_data"));
                    Dir_(Path.Combine(dir, name + "_BackUpThisFolder_ButDontShipItWithYourGame"));
                }
            }
            catch (Exception e) { Debug.LogWarning("could not clear the other backend's files: " + e.Message); }
        }
    }
}
