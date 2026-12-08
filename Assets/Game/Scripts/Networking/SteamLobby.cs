using System;
using System.Text;
using Mirror;
using UnityEngine;
#if GOBMINE_STEAMWORKS
using Steamworks;
#endif

/// <summary>
/// Steam lobbies with short join codes, on top of Mirror's Steam transport.
///
/// Host: CreateLobby() picks a code (or uses the one the host typed), asks Steam that no open
/// Goblin Miner lobby already uses it, then makes the lobby, starts the Mirror host and stores
/// the code and the host's Steam ID in the lobby. Each lobby gets a new code; Steam deletes the
/// lobby (and so the code) when the last player leaves.
/// Client: JoinByCode() searches Steam's lobbies for that code and joins the match, then connects
/// to the host's Steam ID. Friends can also join from the Steam overlay or an invite.
///
/// The menu uses the plain-type API and events below, so it doesn't need the Steamworks package.
/// </summary>
public class SteamLobby : MonoBehaviour
{
    public static SteamLobby Instance { get; private set; }

    /// <summary>Joining has started from an invite, the friends list or a code: show the waiting room.</summary>
    public static event Action Joining;
    /// <summary>Something failed. The bool is true if it happened while hosting (creating the lobby).</summary>
    public static event Action<string, bool> Error;
    /// <summary>Progress text for the menu ("Checking code...", "Looking for game...").</summary>
    public static event Action<string> Status;
    /// <summary>The lobby's join code changed (new lobby, joined one, or left).</summary>
    public static event Action<string> CodeChanged;

    /// <summary>Code length when the game picks one.</summary>
    public const int GeneratedLength = 6;
    public const int MinCustomLength = 4;
    public const int MaxCustomLength = 10;
    /// <summary>Letters and digits that can't be mixed up when read out (no 0/O, 1/I/L).</summary>
    public const string CodeAlphabet = "ABCDEFGHJKMNPQRSTUVWXYZ23456789";

    /// <summary>This lobby's join code (host and clients), or empty.</summary>
    public string Code { get; private set; } = "";
    /// <summary>True while the menu should wait (checking a code, creating, searching).</summary>
    public bool Busy => _pending != Pending.None;

    // Lobby data keys. "gobmine" tells our lobbies apart from every other game on the same App ID
    // (480 is shared by everyone testing Steam).
    private const string GameKey = "gobmine";
    private const string GameValue = "1";
    private const string CodeKey = "code";
    private const string HostAddressKey = "HostAddress";
    private const string NameKey = "name";
    private const int MaxCodeAttempts = 6;

    private enum Pending { None, CheckingCode, Creating, Searching }
    private Pending _pending;

#if GOBMINE_STEAMWORKS
    private Callback<LobbyCreated_t> _lobbyCreated;
    private Callback<GameLobbyJoinRequested_t> _joinRequested;
    private Callback<LobbyEnter_t> _lobbyEntered;
    private CallResult<LobbyMatchList_t> _lobbyList;
    private CSteamID _lobby = CSteamID.Nil;
    private string _pendingName, _pendingCode;
    private bool _pendingCustom;
    private int _attempts;
    private bool _joinable = true;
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

    // ------------------------------------------------------------------ codes

    /// <summary>Upper-cases and drops spaces and dashes, so "k7q-f3m" works.</summary>
    public static string Normalise(string code)
    {
        if (string.IsNullOrEmpty(code)) return "";
        var sb = new StringBuilder(code.Length);
        foreach (char ch in code.Trim())
        {
            if (ch == ' ' || ch == '-' || ch == '_') continue;
            sb.Append(char.ToUpperInvariant(ch));
        }
        return sb.ToString();
    }

    /// <summary>Null if the host may use this code, otherwise why not.</summary>
    public static string CheckCustomCode(string normalised)
    {
        if (normalised.Length < MinCustomLength || normalised.Length > MaxCustomLength)
            return $"Codes are {MinCustomLength}-{MaxCustomLength} letters or numbers.";
        foreach (char ch in normalised)
            if (!((ch >= 'A' && ch <= 'Z') || (ch >= '0' && ch <= '9')))
                return "Codes can only use letters and numbers.";
        return null;
    }

    public static string GenerateCode()
    {
        var bytes = new byte[GeneratedLength];
        using (var rng = System.Security.Cryptography.RandomNumberGenerator.Create()) rng.GetBytes(bytes);
        var sb = new StringBuilder(GeneratedLength);
        foreach (byte b in bytes) sb.Append(CodeAlphabet[b % CodeAlphabet.Length]);
        return sb.ToString();
    }

    private void SetCode(string code)
    {
        code = code ?? "";
        if (code == Code) return;
        Code = code;
        CodeChanged?.Invoke(Code);
    }

    // ------------------------------------------------------------------ public API

    /// <summary>
    /// Host: make a lobby. customCode empty = the game picks a code. Returns false if Steam isn't usable;
    /// otherwise the result arrives later (the host starts, or Error is raised).
    /// </summary>
    public bool CreateLobby(string lobbyName, string customCode)
    {
#if GOBMINE_STEAMWORKS
        if (Busy) return true;
        if (NetworkManager.singleton == null) return false;

        string code = Normalise(customCode);
        _pendingCustom = code.Length > 0;
        if (_pendingCustom)
        {
            string problem = CheckCustomCode(code);
            if (problem != null) { Error?.Invoke(problem, true); return true; }
        }
        else code = GenerateCode();

        _pendingName = string.IsNullOrWhiteSpace(lobbyName) ? SteamFriends.GetPersonaName() + "'s mine" : lobbyName.Trim();
        _attempts = 1;
        CheckCodeIsFree(code);
        return true;
#else
        return false;
#endif
    }

    /// <summary>
    /// Client: join with a code. Returns an error to show now, or null if the search started
    /// (then Joining or Error follows). A host's 17-digit Steam ID also works.
    /// </summary>
    public string JoinByCode(string rawCode)
    {
#if GOBMINE_STEAMWORKS
        if (Busy) return null;
        var manager = NetworkManager.singleton;
        if (manager == null) return "No network manager.";
        string code = Normalise(rawCode);
        if (code.Length == 0) return "Type the code the host is showing.";

        // Older style: the host's Steam ID (or a lobby ID) pasted in.
        if (code.Length >= 15 && ulong.TryParse(code, out ulong value))
        {
            var id = new CSteamID(value);
            if (id.IsLobby()) { _pending = Pending.Searching; Joining?.Invoke(); SteamMatchmaking.JoinLobby(id); return null; }
            if (!id.IsValid() || !id.BIndividualAccount()) return "That doesn't look like a Steam ID.";
            manager.networkAddress = id.m_SteamID.ToString();
            manager.StartClient();
            Joining?.Invoke();
            return null;
        }

        string problem = CheckCustomCode(code);
        if (problem != null) return "That isn't a valid code. " + problem;

        _pending = Pending.Searching;
        _pendingCode = code;
        Status?.Invoke("Looking for game " + code + "...");
        RequestLobbiesWithCode(code);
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

    /// <summary>A Steam friend for the invite list.</summary>
    public struct Friend
    {
        public ulong id;
        public string name;
        public bool online;
        public bool playingThis;   // already in this game (or another Spacewar test game on App ID 480)
    }

    /// <summary>
    /// Your Steam friends, online first, then by name. Empty without Steam. Uses no overlay,
    /// so it works in the editor and in builds not launched from Steam.
    /// </summary>
    public System.Collections.Generic.List<Friend> GetFriends()
    {
        var list = new System.Collections.Generic.List<Friend>();
#if GOBMINE_STEAMWORKS
        int count = SteamFriends.GetFriendCount(EFriendFlags.k_EFriendFlagImmediate);
        uint app = SteamUtils.GetAppID().m_AppId;
        for (int i = 0; i < count; i++)
        {
            CSteamID id = SteamFriends.GetFriendByIndex(i, EFriendFlags.k_EFriendFlagImmediate);
            EPersonaState state = SteamFriends.GetFriendPersonaState(id);
            bool playing = SteamFriends.GetFriendGamePlayed(id, out FriendGameInfo_t game) && game.m_gameID.AppID().m_AppId == app;
            list.Add(new Friend
            {
                id = id.m_SteamID,
                name = SteamFriends.GetFriendPersonaName(id),
                online = state != EPersonaState.k_EPersonaStateOffline,
                playingThis = playing,
            });
        }
        list.Sort((a, b) =>
        {
            int c = b.playingThis.CompareTo(a.playingThis);
            if (c == 0) c = b.online.CompareTo(a.online);
            return c != 0 ? c : string.Compare(a.name, b.name, StringComparison.OrdinalIgnoreCase);
        });
#endif
        return list;
    }

    /// <summary>
    /// Sends a Steam invite to this lobby. The friend gets it in their Steam chat; accepting it
    /// starts the game (or, if it's running, joins straight away). Returns false if there's no lobby.
    /// </summary>
    public bool InviteFriend(ulong friendId)
    {
#if GOBMINE_STEAMWORKS
        if (_lobby == CSteamID.Nil) return false;
        bool sent = SteamMatchmaking.InviteUserToLobby(_lobby, new CSteamID(friendId));
        Debug.Log($"[Steam] Invite to {SteamFriends.GetFriendPersonaName(new CSteamID(friendId))}: {(sent ? "sent" : "failed")}.");
        return sent;
#else
        return false;
#endif
    }

    /// <summary>
    /// True when Steam's overlay (Shift+Tab) is running in this game. Steam only adds it to games
    /// launched through Steam, so it's false in the editor and in test builds started by hand.
    /// </summary>
    public bool OverlayAvailable
    {
        get
        {
#if GOBMINE_STEAMWORKS
            return SteamUtils.IsOverlayEnabled();
#else
            return false;
#endif
        }
    }

    /// <summary>True when there's a Steam lobby to invite friends into.</summary>
    public bool CanInvite
    {
        get
        {
#if GOBMINE_STEAMWORKS
            return _lobby != CSteamID.Nil;
#else
            return false;
#endif
        }
    }

#if GOBMINE_STEAMWORKS
    // ------------------------------------------------------------------ Steam

    private void Start()
    {
        _lobbyCreated = Callback<LobbyCreated_t>.Create(OnLobbyCreated);
        _joinRequested = Callback<GameLobbyJoinRequested_t>.Create(OnJoinRequested);
        _lobbyEntered = Callback<LobbyEnter_t>.Create(OnLobbyEntered);
        _lobbyList = CallResult<LobbyMatchList_t>.Create(OnLobbyList);

        // Launched from a Steam invite while the game was closed: Steam passes "+connect_lobby <id>".
        string[] args = Environment.GetCommandLineArgs();
        for (int i = 0; i < args.Length - 1; i++)
        {
            if (args[i] == "+connect_lobby" && ulong.TryParse(args[i + 1], out ulong id))
            {
                _pending = Pending.Searching;
                Joining?.Invoke();
                SteamMatchmaking.JoinLobby(new CSteamID(id));
                break;
            }
        }
    }

    private void Update()
    {
        if (_lobby == CSteamID.Nil || _pending != Pending.None) return;

        // Leave the Steam lobby once Mirror has stopped (Back button, host quit, disconnect).
        if (!NetworkServer.active && !NetworkClient.active) { Leave(); return; }

        // Host: nobody can join once the game has left the waiting room, so hide the lobby until it's back.
        if (NetworkServer.active && NetworkManager.singleton is NetworkRoomManager room)
        {
            bool inRoom = Utils.IsSceneActive(room.RoomScene);
            if (inRoom != _joinable)
            {
                _joinable = inRoom;
                SteamMatchmaking.SetLobbyJoinable(_lobby, inRoom);
            }
        }
    }

    private void RequestLobbiesWithCode(string code)
    {
        SteamMatchmaking.AddRequestLobbyListStringFilter(GameKey, GameValue, ELobbyComparison.k_ELobbyComparisonEqual);
        SteamMatchmaking.AddRequestLobbyListStringFilter(CodeKey, code, ELobbyComparison.k_ELobbyComparisonEqual);
        SteamMatchmaking.AddRequestLobbyListDistanceFilter(ELobbyDistanceFilter.k_ELobbyDistanceFilterWorldwide);
        SteamMatchmaking.AddRequestLobbyListResultCountFilter(5);
        _lobbyList.Set(SteamMatchmaking.RequestLobbyList());
    }

    private void CheckCodeIsFree(string code)
    {
        _pending = Pending.CheckingCode;
        _pendingCode = code;
        Status?.Invoke("Checking code " + code + "...");
        RequestLobbiesWithCode(code);
    }

    private void OnLobbyList(LobbyMatchList_t result, bool ioFailure)
    {
        if (ioFailure)
        {
            bool hosting = _pending == Pending.CheckingCode;
            _pending = Pending.None;
            Error?.Invoke("Couldn't reach Steam's lobby list. Check your connection and try again.", hosting);
            return;
        }

        int found = (int)result.m_nLobbiesMatching;
        if (_pending == Pending.CheckingCode)
        {
            if (found == 0)
            {
                _pending = Pending.Creating;
                Status?.Invoke("Creating lobby...");
                // Public so code searches can find it. The menu has no lobby browser, so the code is the way in.
                SteamMatchmaking.CreateLobby(ELobbyType.k_ELobbyTypePublic, NetworkManager.singleton.maxConnections);
            }
            else if (_pendingCustom)
            {
                _pending = Pending.None;
                Error?.Invoke($"The code {_pendingCode} is already in use. Pick another, or leave it blank for a random one.", true);
            }
            else if (_attempts < MaxCodeAttempts)
            {
                _attempts++;
                CheckCodeIsFree(GenerateCode());
            }
            else
            {
                _pending = Pending.None;
                Error?.Invoke("Couldn't find a free code. Please try again.", true);
            }
            return;
        }

        if (_pending == Pending.Searching)
        {
            if (found == 0)
            {
                _pending = Pending.None;
                Error?.Invoke($"No open game has the code {_pendingCode}. Check it, or the host may have started or closed the game.", false);
                return;
            }
            Joining?.Invoke();
            SteamMatchmaking.JoinLobby(SteamMatchmaking.GetLobbyByIndex(0));
        }
    }

    private void OnLobbyCreated(LobbyCreated_t result)
    {
        if (_pending != Pending.Creating) return;
        _pending = Pending.None;
        if (result.m_eResult != EResult.k_EResultOK)
        {
            Error?.Invoke("Steam couldn't create a lobby (" + result.m_eResult + ").", true);
            return;
        }
        _lobby = new CSteamID(result.m_ulSteamIDLobby);
        _joinable = true;
        string host = SteamUser.GetSteamID().m_SteamID.ToString();
        SteamMatchmaking.SetLobbyData(_lobby, GameKey, GameValue);
        SteamMatchmaking.SetLobbyData(_lobby, CodeKey, _pendingCode);
        SteamMatchmaking.SetLobbyData(_lobby, HostAddressKey, host);
        SteamMatchmaking.SetLobbyData(_lobby, NameKey, _pendingName ?? "");
        Debug.Log($"[Steam] Lobby '{_pendingName}' created with code {_pendingCode}.");
        // Start hosting first: the menu moves to the waiting room when the code arrives while hosting.
        if (!NetworkServer.active) NetworkManager.singleton.StartHost();
        SetCode(_pendingCode);
    }

    private void OnJoinRequested(GameLobbyJoinRequested_t request)
    {
        if (NetworkServer.active || NetworkClient.active || Busy) return; // already in a game
        _pending = Pending.Searching;
        Joining?.Invoke();
        SteamMatchmaking.JoinLobby(request.m_steamIDLobby);
    }

    private void OnLobbyEntered(LobbyEnter_t entered)
    {
        var lobby = new CSteamID(entered.m_ulSteamIDLobby);
        if (NetworkServer.active) { _lobby = lobby; return; } // the host enters its own lobby too

        _pending = Pending.None;
        if (entered.m_EChatRoomEnterResponse != (uint)EChatRoomEnterResponse.k_EChatRoomEnterResponseSuccess)
        {
            var why = (EChatRoomEnterResponse)entered.m_EChatRoomEnterResponse;
            string message = why == EChatRoomEnterResponse.k_EChatRoomEnterResponseFull ? "That game is full."
                : why == EChatRoomEnterResponse.k_EChatRoomEnterResponseDoesntExist ? "That game has closed."
                : "Couldn't join that game (" + why + ").";
            Error?.Invoke(message, false);
            return;
        }

        _lobby = lobby;
        string host = SteamMatchmaking.GetLobbyData(_lobby, HostAddressKey);
        if (string.IsNullOrEmpty(host))
        {
            Leave();
            Error?.Invoke("That lobby has no host address.", false);
            return;
        }
        SetCode(SteamMatchmaking.GetLobbyData(_lobby, CodeKey));
        if (NetworkClient.active) return;
        NetworkManager.singleton.networkAddress = host;
        NetworkManager.singleton.StartClient();
    }

    private void Leave()
    {
        if (_lobby != CSteamID.Nil) SteamMatchmaking.LeaveLobby(_lobby);
        _lobby = CSteamID.Nil;
        _joinable = true;
        SetCode("");
    }
#endif
}
