using System.IO;
using UnityEditor;
using UnityEditor.Callbacks;
using UnityEngine;

/// <summary>
/// Copies steam_appid.txt (from the project folder) next to the built .exe, so a build started
/// outside Steam still knows its App ID. Remove it from builds you upload to Steam: Steam supplies the ID there.
/// </summary>
public static class SteamBuildPostProcess
{
    [PostProcessBuild]
    public static void CopySteamAppId(BuildTarget target, string builtPath)
    {
        if (target != BuildTarget.StandaloneWindows64 && target != BuildTarget.StandaloneWindows &&
            target != BuildTarget.StandaloneLinux64 && target != BuildTarget.StandaloneOSX) return;
        string source = Path.Combine(Directory.GetCurrentDirectory(), "steam_appid.txt");
        if (!File.Exists(source)) return;
        string folder = target == BuildTarget.StandaloneOSX ? builtPath : Path.GetDirectoryName(builtPath);
        if (string.IsNullOrEmpty(folder) || !Directory.Exists(folder)) return;
        File.Copy(source, Path.Combine(folder, "steam_appid.txt"), true);
        Debug.Log("[Steam] Copied steam_appid.txt into the build folder.");
    }
}
