using System;
using Mirror;
using UnityEngine;
#if GOBMINE_STEAMWORKS
using Steamworks;
#endif

/// <summary>
/// Steam lobbies on top of Mirror's Steam transport.
///
/// Host: CreateLobby() makes a friends-only Steam lobby, starts the Mirror host and stores the
/// host's Steam ID in the lobby, so friends can join from the Steam overlay (Shift+Tab, "Join game"
/// or an invite). Clients read that Steam ID and connect to it.
/// Join by code: paste the host's Steam ID (or a lobby ID) into the join box.
///
/// Added by GobmineSteam only when Steam networking is active. The menu talks to it through the
/// plain-type API below, so the menu code doesn't need the Steamworks package.
/// </summary>
public class SteamLobby : MonoBehaviour
{
    public static SteamLobby Instance { get; private set; }

    /// <summary>Raised when we start joining a friend's game from Steam (invite / overlay), so the menu can show the waiting room.</summary>
    public static event Action JoiningFromSteam;
    /// <summary>Raised with a readable message when something Steam-side fails.</summary>
    public static event Action<string> Error;

    /// <summary>The host's Steam ID as text (what friends type to join), or empty.</summary>
    public string HostCode { get; private set; } = "";

    private const string HostAddressKey = "HostAddress";
    private const string NameKey = "name";

#if GOBMINE_STEAMWORKS
    private Callback<LobbyCreated_t> _lobbyCreated;
    private Callback<GameLobbyJoinRequested_t> _joinRequested;
    private Callback<LobbyEnter_t> _lobbyEntered;
    private CSteamID _lobby = CSteamID.Nil;
    private bool _waitingForLobby;
    private string _pendingName;
#endif

    private void Awake()
    {
        if (Instance != null && Instance != this) { Destroy(this); return; }
        Instance = this;
    }

    private void OnDestroy()
    {
        if (Instance == this) Instance = null;
    }

#if GOBMINE_STEAMWORKS
    private void Start()
    {
        _lobbyCreated = Callback<LobbyCreated_t>.Create(OnLobbyCreated);
        _joinRequested = Callback<GameLobbyJoinRequested_t>.Create(OnJoinRequested);
        _lobbyEntered = Callback<LobbyEnter_t>.Create(OnLobbyEntered);

        // Launched from a Steam invite while the game was closed: Steam passes "+connect_lobby <id>".
        string[] args = Environment.GetCommandLineArgs();
        for (int i = 0; i < args.Length - 1; i++)
        {
            if (args[i] == "+connect_lobby" && ulong.TryParse(args[i + 1], out ulong id))
            {
                JoiningFromSteam?.Invoke();
                SteamMatchmaking.JoinLobby(new CSteamID(id));
                break;
            }
        }
    }

    private void Update()
    {
        // Leave the Steam lobby once Mirror has stopped (Back button, host quit, disconnect).
        if (_lobby != CSteamID.Nil && !_waitingForLobby && !NetworkServer.active && !NetworkClient.active)
            Leave();
    }
#endif

    /// <summary>Host: create a Steam lobby and start the Mirror host. Returns false if Steam isn't usable.</summary>
    public bool CreateLobby(string lobbyName)
    {
#if GOBMINE_STEAMWORKS
        if (_waitingForLobby) return true;
        var manager = NetworkManager.singleton;
        if (manager == null) return false;
        _waitingForLobby = true;
        _pendingName = string.IsNullOrWhiteSpace(lobbyName) ? SteamFriends.GetPersonaName() + "'s mine" : lobbyName.Trim();
        SteamMatchmaking.CreateLobby(ELobbyType.k_ELobbyTypeFriendsOnly, manager.maxConnections);
        return true;
#else
        return false;
#endif
    }

    /// <summary>
    /// Client: join using a host's Steam ID or a lobby ID typed into the join box.
    /// Returns an error message, or null if joining started.
    /// </summary>
    public string JoinByCode(string code)
    {
#if GOBMINE_STEAMWORKS
        var manager = NetworkManager.singleton;
        if (manager == null) return "No network manager.";
        if (string.IsNullOrWhiteSpace(code) || !ulong.TryParse(code.Trim(), out ulong value))
            return "Enter your friend's Steam code (a long number), or join from the Steam friends list.";
        var id = new CSteamID(value);
        if (id.IsLobby())
        {
            SteamMatchmaking.JoinLobby(id);
            return null;
        }
        if (!id.IsValid() || !id.BIndividualAccount()) return "That doesn't look like a Steam code.";
        manager.networkAddress = id.m_SteamID.ToString();
        manager.StartClient();
        return null;
#else
        return "Steam isn't available.";
#endif
    }

    /// <summary>Opens the Steam overlay's invite dialog for the current lobby.</summary>
    public void OpenInviteDialog()
    {
#if GOBMINE_STEAMWORKS
        if (_lobby != CSteamID.Nil) SteamFriends.ActivateGameOverlayInviteDialog(_lobby);
#endif
    }

#if GOBMINE_STEAMWORKS
    private void OnLobbyCreated(LobbyCreated_t result)
    {
        _waitingForLobby = false;
        if (result.m_eResult != EResult.k_EResultOK)
        {
            Error?.Invoke("Steam couldn't create a lobby (" + result.m_eResult + ").");
            return;
        }
        _lobby = new CSteamID(result.m_ulSteamIDLobby);
        HostCode = SteamUser.GetSteamID().m_SteamID.ToString();
        SteamMatchmaking.SetLobbyData(_lobby, HostAddressKey, HostCode);
        SteamMatchmaking.SetLobbyData(_lobby, NameKey, _pendingName ?? "");
        Debug.Log($"[Steam] Lobby '{_pendingName}' created. Friends can join from Steam, or with code {HostCode}.");
        if (!NetworkServer.active) NetworkManager.singleton.StartHost();
    }

    private void OnJoinRequested(GameLobbyJoinRequested_t request)
    {
        if (NetworkServer.active || NetworkClient.active) return; // already in a game
        JoiningFromSteam?.Invoke();
        SteamMatchmaking.JoinLobby(request.m_steamIDLobby);
    }

    private void OnLobbyEntered(LobbyEnter_t entered)
    {
        _lobby = new CSteamID(entered.m_ulSteamIDLobby);
        if (NetworkServer.active) return; // the host enters its own lobby too

        string host = SteamMatchmaking.GetLobbyData(_lobby, HostAddressKey);
        if (string.IsNullOrEmpty(host))
        {
            Error?.Invoke("That lobby has no host address.");
            Leave();
            return;
        }
        HostCode = host;
        if (NetworkClient.active) return;
        NetworkManager.singleton.networkAddress = host;
        NetworkManager.singleton.StartClient();
    }

    // While the host waits in the room: shows the code friends can type, plus the Steam invite button.
    private void OnGUI()
    {
        if (_lobby == CSteamID.Nil || !NetworkServer.active || string.IsNullOrEmpty(HostCode)) return;
        if (NetworkManager.singleton is NetworkRoomManager room && !Utils.IsSceneActive(room.RoomScene)) return;
        GUILayout.BeginArea(new Rect(10, Screen.height - 90, 330, 80), GUI.skin.box);
        GUILayout.Label("Steam code: " + HostCode);
        GUILayout.BeginHorizontal();
        if (GUILayout.Button("Copy code")) GUIUtility.systemCopyBuffer = HostCode;
        if (GUILayout.Button("Invite friends")) OpenInviteDialog();
        GUILayout.EndHorizontal();
        GUILayout.EndArea();
    }

    private void Leave()
    {
        if (_lobby != CSteamID.Nil) SteamMatchmaking.LeaveLobby(_lobby);
        _lobby = CSteamID.Nil;
        HostCode = "";
    }
#endif
}
