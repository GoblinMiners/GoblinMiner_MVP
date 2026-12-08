using System.IO;
using System.Linq;
using UnityEditor;
using UnityEditor.Build.Reporting;
using UnityEngine;

/// <summary>
/// Menu: Gobmine/Steam.
///  - Use Steam In Editor: Play mode uses Steam networking (needs Steam running). Off = KCP,
///    which Multiplayer Play Mode needs.
///  - Build Windows Test: builds the game to Builds/SteamTest/GoblinMiner.exe (with steam_appid.txt),
///    to run on a second computer signed in to a different Steam account.
/// </summary>
public static class GobmineSteamTools
{
    private const string ToggleMenu = "Gobmine/Steam/Use Steam In Editor";

    [MenuItem(ToggleMenu, priority = 0)]
    private static void Toggle()
    {
        bool on = !EditorPrefs.GetBool(GobmineSteam.EditorPrefKey, false);
        EditorPrefs.SetBool(GobmineSteam.EditorPrefKey, on);
        Debug.Log(on ? "[Steam] Play mode will use Steam networking (Steam must be running)."
                     : "[Steam] Play mode is back on the normal transport (KCP).");
    }

    [MenuItem(ToggleMenu, true)]
    private static bool ToggleValidate()
    {
        Menu.SetChecked(ToggleMenu, EditorPrefs.GetBool(GobmineSteam.EditorPrefKey, false));
        return !EditorApplication.isPlaying;
    }

    [MenuItem("Gobmine/Steam/Build Windows Test", priority = 20)]
    private static void BuildWindowsTest()
    {
        string[] scenes = EditorBuildSettings.scenes.Where(s => s.enabled).Select(s => s.path).ToArray();
        if (scenes.Length == 0) { Debug.LogError("[Steam] No scenes are ticked in Build Settings."); return; }
        string folder = Path.Combine(Directory.GetCurrentDirectory(), "Builds", "SteamTest");
        Directory.CreateDirectory(folder);
        var options = new BuildPlayerOptions
        {
            scenes = scenes,
            locationPathName = Path.Combine(folder, "GoblinMiner.exe"),
            target = BuildTarget.StandaloneWindows64,
            options = BuildOptions.Development,
        };
        BuildReport report = BuildPipeline.BuildPlayer(options);
        if (report.summary.result == BuildResult.Succeeded)
        {
            Debug.Log($"[Steam] Test build ready: {options.locationPathName} ({report.summary.totalSize / (1024 * 1024)} MB). Zip the SteamTest folder and run it on the other computer.");
            EditorUtility.RevealInFinder(options.locationPathName);
        }
        else Debug.LogError($"[Steam] Test build failed ({report.summary.result}, {report.summary.totalErrors} errors). See the Console.");
    }
}
