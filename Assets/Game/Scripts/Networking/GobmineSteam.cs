using System;
using Mirror;
using UnityEngine;
#if GOBMINE_STEAMWORKS
using Steamworks;
#endif

/// <summary>
/// Starts the Steam API and switches Mirror to the Steam transport (FizzySteamworks).
///
/// Added to the NetworkManager object by ChangeRoomManager, before Mirror picks its transport.
/// Needs the Steamworks.NET and FizzySteamworks packages and the Steam client running.
/// For testing, steam_appid.txt next to the Assets folder holds 480 (Valve's test app);
/// put your own App ID there once you have one.
/// If any of that is missing, the game stays on the normal (KCP) transport and says why.
/// </summary>
public class GobmineSteam : MonoBehaviour
{
    /// <summary>The Steam API started and Mirror is using the Steam transport.</summary>
    public static bool Active { get; private set; }
    /// <summary>Why Steam isn't being used (shown in the log).</summary>
    public static string WhyNot { get; private set; } = "Steam not requested.";
    /// <summary>EditorPrefs key behind the Gobmine/Steam/Use Steam In Editor menu switch.</summary>
    public const string EditorPrefKey = "Gobmine.SteamInEditor";

    /// <summary>
    /// Call from the NetworkManager's Awake, BEFORE base.Awake(). Returns true if Mirror will use Steam.
    /// In the editor Steam is off unless useInEditor is ticked, so Multiplayer Play Mode keeps working on KCP.
    /// A build started with -nosteam also stays on KCP (handy for LAN tests on one PC).
    /// </summary>
    public static bool TrySetUp(NetworkManager manager, bool useInEditor)
    {
        Active = false;
#if UNITY_EDITOR
        // Also switched on from the menu: Gobmine/Steam/Use Steam In Editor.
        if (!useInEditor && !UnityEditor.EditorPrefs.GetBool(EditorPrefKey, false))
        { WhyNot = "Steam is off in the editor (Gobmine/Steam/Use Steam In Editor turns it on)."; return false; }
#endif
        if (Array.IndexOf(Environment.GetCommandLineArgs(), "-nosteam") >= 0) { WhyNot = "Started with -nosteam."; return false; }
#if GOBMINE_STEAMWORKS && GOBMINE_FIZZYSTEAMWORKS
        if (manager == null) { WhyNot = "No NetworkManager."; return false; }
        var steam = manager.GetComponent<GobmineSteam>();
        if (steam == null) steam = manager.gameObject.AddComponent<GobmineSteam>();
        if (!steam.StartSteam()) return false;

        Type fizzy = FindTransportType("FizzySteamworks");
        if (fizzy == null) { WhyNot = "FizzySteamworks transport not found."; return false; }
        var transport = manager.GetComponent(fizzy) as Transport;
        if (transport == null) transport = manager.gameObject.AddComponent(fizzy) as Transport;
        if (transport == null) { WhyNot = "Could not add the FizzySteamworks transport."; return false; }

        manager.transport = transport;
        Transport.active = transport;
        if (manager.GetComponent<SteamLobby>() == null) manager.gameObject.AddComponent<SteamLobby>();
        Active = true;
        WhyNot = null;
        Debug.Log($"[Steam] Using Steam networking as {SteamFriends.GetPersonaName()} ({SteamUser.GetSteamID()}).");
        return true;
#else
        WhyNot = "Steamworks.NET and/or FizzySteamworks packages are not installed.";
        return false;
#endif
    }

    private static Type FindTransportType(string name)
    {
        foreach (var assembly in AppDomain.CurrentDomain.GetAssemblies())
        {
            Type[] types;
            try { types = assembly.GetTypes(); } catch { continue; }
            foreach (Type t in types)
                if (t.Name == name && typeof(Transport).IsAssignableFrom(t) && !t.IsAbstract) return t;
        }
        return null;
    }

#if GOBMINE_STEAMWORKS
    private static bool _initialised;

    private bool StartSteam()
    {
        if (_initialised) return true;
        if (!Packsize.Test()) { WhyNot = "Steamworks.NET was built for the wrong platform (Packsize test failed)."; return false; }
        if (!DllCheck.Test()) { WhyNot = "steam_api DLL is the wrong version (DllCheck failed)."; return false; }
        try
        {
            if (!SteamAPI.Init())
            {
                WhyNot = "SteamAPI.Init failed: is Steam running and logged in, and does steam_appid.txt hold a valid App ID?";
                return false;
            }
        }
        catch (DllNotFoundException e)
        {
            WhyNot = "steam_api64.dll could not be loaded: " + e.Message;
            return false;
        }
        _initialised = true;
        return true;
    }

    private void Update()
    {
        if (_initialised) SteamAPI.RunCallbacks();
    }

    private void OnApplicationQuit()
    {
        if (!_initialised) return;
        SteamAPI.Shutdown();
        _initialised = false;
        Active = false;
    }
#endif
}
