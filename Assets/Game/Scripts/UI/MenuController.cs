using System.Collections.Generic;
using UnityEngine;
using UnityEngine.UIElements;
using Mirror;

public class MenuController : MonoBehaviour
{
    [Header("Menu State")]
    private PanelRenderer _panelRenderer;
    private int _uiVersion = 0;
    
    public static MenuController Instance;

    // Containers
    private VisualElement _mainMenuContainer;
    private VisualElement _hostJoinContainer;
    private VisualElement _startNewLobbyContainer;
    private VisualElement _joinLobbyContainer;
    private VisualElement _waitingRoomContainer; 

    // Main Menu Buttons
    private Button _startButton;
    
    // Host/Join Buttons
    private Button _hostGameButton;
    private Button _joinGameButton;
    private Button _hostGameBackButton;

    // Start New Lobby
    private Button _createLobbyButton;
    private Button _startLobbyBackButton;
    private TextField _lobbyName; 
    private TextField _lobbyCode; 

    // Join Lobby
    private Button _joinLobbyButton;
    private Button _joinLobbyBackButton;
    private TextField _enterCode;
    private Label _errorField;
    
    [Header("Waiting Room UI")]
    private Button _startLobbyButton;
    private Button _waitingRoomBackButton;
    private Label[] _playerNames = new Label[4];

    [Header("Lobby code")]
    private Label _startLobbyStatus;   // messages on the Start New Lobby screen
    private VisualElement _codeBar;    // waiting room: code + Copy + Invite
    private Label _codeLabel;
    private Button _copyCodeButton;
    private Label _lobbyStatus;
    private VisualElement _friendsSection;
    private ScrollView _friendsList;
    private Button _refreshFriendsButton;
    private Button _overlayButton;
    private float _nextFriendsRefresh;
    private Toggle[] _playerReadies = new Toggle[4];

    private void Awake()
    {
        if (Instance == null) Instance = this;
    }

    private void OnEnable()
    {
        SteamLobby.Joining += OnSteamJoining;
        SteamLobby.Error += OnSteamError;
        SteamLobby.Status += OnSteamStatus;
        SteamLobby.CodeChanged += OnCodeChanged;
        _panelRenderer = GetComponentInChildren<PanelRenderer>(true);
        if (_panelRenderer != null) _panelRenderer.RegisterUIReloadCallback(OnUIReload);
    }

    private void OnDisable()
    {
        SteamLobby.Joining -= OnSteamJoining;
        SteamLobby.Error -= OnSteamError;
        SteamLobby.Status -= OnSteamStatus;
        SteamLobby.CodeChanged -= OnCodeChanged;
        if (_panelRenderer != null) _panelRenderer.UnregisterUIReloadCallback(OnUIReload);
    }
    
    private void OnDestroy()
    {
        if (Instance == this) Instance = null;
    }

    private void OnUIReload(PanelRenderer renderer, VisualElement root, int version)
    {
        if (root == null || version == _uiVersion) return;
        _uiVersion = version;

        // 1. Bind Containers
        _mainMenuContainer = root.Q<VisualElement>("MainMenuContainer");
        _hostJoinContainer = root.Q<VisualElement>("HostJoinContainer");
        _startNewLobbyContainer = root.Q<VisualElement>("StartNewLobbyContainer");
        _joinLobbyContainer = root.Q<VisualElement>("JoinLobbyContainer");
        _waitingRoomContainer = root.Q<VisualElement>("WaitingRoomContainer"); 

        // 2. Bind Main Menu
        _startButton = root.Q<Button>("StartButton");
        if (_startButton != null) _startButton.clicked += () => SwitchMenu(_hostJoinContainer);

        // 3. Bind Host/Join Menu
        _hostGameButton = root.Q<Button>("HostGameButton");
        _joinGameButton = root.Q<Button>("JoinGameButton");
        _hostGameBackButton = root.Q<Button>("HostGameBackButton");

        if (_hostGameButton != null) _hostGameButton.clicked += () => SwitchMenu(_startNewLobbyContainer);
        if (_joinGameButton != null) _joinGameButton.clicked += () => SwitchMenu(_joinLobbyContainer);
        if (_hostGameBackButton != null) _hostGameBackButton.clicked += () => SwitchMenu(_mainMenuContainer);

        // 4. Bind Start New Lobby
        _createLobbyButton = root.Q<Button>("CreateLobbyButton");
        _startLobbyBackButton = root.Q<Button>("StartLobbyBackButton");
        _lobbyName = root.Q<TextField>("LobbyName");
        _lobbyCode = root.Q<TextField>("LobbyCode");

        if (_startLobbyBackButton != null) _startLobbyBackButton.clicked += () => SwitchMenu(_hostJoinContainer);
        if (_createLobbyButton != null) _createLobbyButton.clicked += CreateLobby;

        // 5. Bind Join Lobby
        _joinLobbyButton = root.Q<Button>("JoinLobbyButton");
        _joinLobbyBackButton = root.Q<Button>("JoinLobbyBackButton");
        _enterCode = root.Q<TextField>("EnterCode");
        _errorField = root.Q<Label>("ErrorField");

        if (_joinLobbyBackButton != null) _joinLobbyBackButton.clicked += () => SwitchMenu(_hostJoinContainer);
        if (_joinLobbyButton != null) _joinLobbyButton.clicked += JoinLobby;

        // 6. Bind Waiting Room (Added here so the buttons actually wire up!)
        BindWaitingRoom(root);
        BindLobbyCode(root);

        // Force initial state
        SwitchMenu(_mainMenuContainer);
    }

    private void BindWaitingRoom(VisualElement root)
    {
        _startLobbyButton = root.Q<Button>("StartLobbyButton");
        _waitingRoomBackButton = root.Q<Button>("WaitingRoomBackButton");
        
        if (_waitingRoomBackButton != null) 
        {
            _waitingRoomBackButton.clicked += () => {
                if (NetworkServer.active && NetworkClient.isConnected)
                    NetworkManager.singleton.StopHost();
                else
                    NetworkManager.singleton.StopClient();
                    
                SwitchMenu(_hostJoinContainer);
            };
        }

        if (_startLobbyButton != null)
        {
            _startLobbyButton.clicked += () => {
                // Only the host can start the game, and only if all players are ready
                if (NetworkServer.active && (NetworkManager.singleton as NetworkRoomManager).allPlayersReady)
                {
                    (NetworkManager.singleton as NetworkRoomManager).ServerChangeScene((NetworkManager.singleton as NetworkRoomManager).GameplayScene);
                }
            };
        }

        // Find the 4 player slots based on your naming convention
        for (int i = 0; i < 4; i++)
        {
            int playerNum = i + 1; // 1, 2, 3, 4
            _playerNames[i] = root.Q<Label>($"Player{playerNum}Name");
            _playerReadies[i] = root.Q<Toggle>($"Player{playerNum}Ready");
    
            if (_playerReadies[i] != null) 
            {
                _playerReadies[i].RegisterValueChangedCallback(evt => {
                    if (NetworkClient.connection == null || NetworkClient.connection.identity == null) return;
    
                    CustomPlayerRoom localPlayer = NetworkClient.connection.identity.GetComponent<CustomPlayerRoom>();
                    if (localPlayer != null)
                    {
                        localPlayer.CmdChangeReadyState(evt.newValue);
                    }
                });
            }
        }
    }
    
    public void UpdatePlayerList()
    {
        
        // SAFETY CATCH: If the UI is currently being destroyed by a scene change, abort the update
        if (_playerReadies == null || _playerReadies[0] == null || _playerReadies[0].panel == null) return;
        
        NetworkRoomManager roomManager = NetworkManager.singleton as NetworkRoomManager;
        if (roomManager == null) return;

        // Hide the Start button if this player is just a client joining
        if (_startLobbyButton != null)
        {
            _startLobbyButton.style.display = NetworkServer.active ? DisplayStyle.Flex : DisplayStyle.None;
        }

        // Convert the Mirror HashSet into a standard List and sort it by index
        System.Collections.Generic.List<NetworkRoomPlayer> playerList = new System.Collections.Generic.List<NetworkRoomPlayer>(roomManager.roomSlots);
        playerList.Sort((a, b) => a.index.CompareTo(b.index));

        // Loop through the 4 UI slots and update them based on connected players
        for (int i = 0; i < 4; i++)
        {
            if (i < playerList.Count)
            {
                CustomPlayerRoom player = playerList[i] as CustomPlayerRoom;
                if (_playerNames[i] != null) _playerNames[i].text = $"Player {i + 1}";
            
                // Only allow the local player to physically click their own toggle
                if (_playerReadies[i] != null) 
                {
                    _playerReadies[i].SetValueWithoutNotify(player.readyToBegin);
                    _playerReadies[i].SetEnabled(player.isLocalPlayer);
                }
            }
            else
            {
                // Empty slot
                if (_playerNames[i] != null) _playerNames[i].text = "Waiting for player...";
                if (_playerReadies[i] != null) 
                {
                    _playerReadies[i].SetValueWithoutNotify(false);
                    _playerReadies[i].SetEnabled(false);
                }
            }
        }
    }

    // Helper method to turn off all menus and turn on the target
    private void SwitchMenu(VisualElement activeContainer)
    {
        if (_mainMenuContainer != null) _mainMenuContainer.style.display = DisplayStyle.None;
        if (_hostJoinContainer != null) _hostJoinContainer.style.display = DisplayStyle.None;
        if (_startNewLobbyContainer != null) _startNewLobbyContainer.style.display = DisplayStyle.None;
        if (_joinLobbyContainer != null) _joinLobbyContainer.style.display = DisplayStyle.None;
        if (_waitingRoomContainer != null) _waitingRoomContainer.style.display = DisplayStyle.None;

        if (activeContainer != null) activeContainer.style.display = DisplayStyle.Flex;
        if (activeContainer != null && activeContainer == _waitingRoomContainer) RefreshCodeBar();
    }

    private void CreateLobby()
    {
        if (NetworkManager.singleton == null) return;
        SetStartStatus("");
        if (NetworkServer.active) { SwitchMenu(_waitingRoomContainer); return; }   // already hosting
        if (GobmineSteam.Active && SteamLobby.Instance != null)
        {
            if (SteamLobby.Instance.Busy) return;   // still creating the last one
            // Steam: checks the code is free, makes the lobby, then starts the host (see OnCodeChanged).
            string custom = _lobbyCode != null ? _lobbyCode.value : "";
            SteamLobby.Instance.CreateLobby(_lobbyName != null ? _lobbyName.value : null, custom);
            return;
        }
        Debug.Log("Starting Host...");
        NetworkManager.singleton.StartHost();
        SwitchMenu(_waitingRoomContainer);
    }

    private void JoinLobby()
    {
        if (NetworkManager.singleton == null) return;
        string code = _enterCode != null ? _enterCode.value : "";
        if (GobmineSteam.Active && SteamLobby.Instance != null)
        {
            // Steam: finds the open game with this code (the waiting room shows when it's found).
            string error = SteamLobby.Instance.JoinByCode(code);
            if (error != null) ShowError(error);
            return;
        }
        Debug.Log("Joining Client...");
        // Without Steam, Mirror uses IP addresses: "localhost" or a LAN IP in the code box.
        if (!string.IsNullOrEmpty(code)) NetworkManager.singleton.networkAddress = code;
        NetworkManager.singleton.StartClient();
        SwitchMenu(_waitingRoomContainer);
    }

    // ---------------------------------------------------------------- lobby code UI

    /// <summary>
    /// Finds the code display in the waiting room (LobbyCodeBar / LobbyCodeLabel / CopyCodeButton /
    /// InviteButton). If the UXML doesn't have them, builds them in the top-right corner, so you can
    /// lay them out in UI Builder later by adding elements with those names.
    /// </summary>
    private void BindLobbyCode(VisualElement root)
    {
        // Friendlier text on the placeholder fields, but only while they still say the UI Builder defaults.
        Placeholder(_lobbyName, "Lobby name", "Optional");
        Placeholder(_lobbyCode, "Join code", "Leave blank for a random code");
        Placeholder(_enterCode, "Join code", "Code from the host, e.g. K7QF3M");
        if (_createLobbyButton != null && _createLobbyButton.text == "Button") _createLobbyButton.text = "Create Lobby";
        if (_joinLobbyButton != null && _joinLobbyButton.text == "Button") _joinLobbyButton.text = "Join";
        if (_startLobbyBackButton != null && _startLobbyBackButton.text == "Button") _startLobbyBackButton.text = "Back";
        if (_joinLobbyBackButton != null && _joinLobbyBackButton.text == "Button") _joinLobbyBackButton.text = "Back";
        if (_errorField != null && _errorField.text == "Label") _errorField.text = "";
        if (_lobbyCode != null) _lobbyCode.maxLength = SteamLobby.MaxCustomLength + 2;

        _startLobbyStatus = root.Q<Label>("StartLobbyStatus");
        if (_startLobbyStatus == null && _startNewLobbyContainer != null)
        {
            _startLobbyStatus = new Label { name = "StartLobbyStatus" };
            int at = _lobbyCode != null ? _startNewLobbyContainer.IndexOf(_lobbyCode) + 1 : _startNewLobbyContainer.childCount;
            _startNewLobbyContainer.Insert(Mathf.Clamp(at, 0, _startNewLobbyContainer.childCount), _startLobbyStatus);
        }

        _codeBar = root.Q<VisualElement>("LobbyCodeBar");
        _codeLabel = root.Q<Label>("LobbyCodeLabel");
        _copyCodeButton = root.Q<Button>("CopyCodeButton");
        _lobbyStatus = root.Q<Label>("LobbyStatus");
        _friendsSection = root.Q<VisualElement>("FriendsSection");
        _friendsList = root.Q<ScrollView>("FriendsList");
        _refreshFriendsButton = root.Q<Button>("RefreshFriendsButton");
        _overlayButton = root.Q<Button>("InviteButton");
        if (_codeBar == null && _waitingRoomContainer != null)
        {
            // Older layout without the lobby panel: a small bar in the top-right corner.
            _codeBar = new VisualElement { name = "LobbyCodeBar" };
            _codeBar.style.position = Position.Absolute;
            _codeBar.style.top = 24; _codeBar.style.right = 32;
            _codeBar.style.flexDirection = FlexDirection.Row;
            _codeBar.style.alignItems = Align.Center;
            _codeBar.style.backgroundColor = new Color(0.08f, 0.11f, 0.16f, 0.9f);
            _waitingRoomContainer.Add(_codeBar);
            _codeLabel = new Label { name = "LobbyCodeLabel" };
            _codeLabel.style.fontSize = 40;
            _codeLabel.style.color = Color.white;
            _codeBar.Add(_codeLabel);
            _copyCodeButton = new Button { name = "CopyCodeButton", text = "Copy code" };
            _codeBar.Add(_copyCodeButton);
        }
        if (_copyCodeButton != null) _copyCodeButton.clicked += CopyCode;
        if (_refreshFriendsButton != null) _refreshFriendsButton.clicked += RefreshFriends;
        // Steam's own invite screen. Only shown when Steam's overlay is running (game launched from Steam).
        if (_overlayButton != null) _overlayButton.clicked += () => { if (SteamLobby.Instance != null) SteamLobby.Instance.OpenInviteDialog(); };
        RefreshCodeBar();
    }

    private static void Placeholder(TextField field, string label, string hint)
    {
        if (field == null) return;
        if (field.label == "Text Field") field.label = label;
        if (field.textEdition.placeholder == "filler text") field.textEdition.placeholder = hint;
    }

    private void CopyCode()
    {
        string code = SteamLobby.Instance != null ? SteamLobby.Instance.Code : "";
        if (string.IsNullOrEmpty(code)) return;
        GUIUtility.systemCopyBuffer = code;
        if (_copyCodeButton != null) _copyCodeButton.text = "Copied!";
    }

    private void RefreshCodeBar()
    {
        if (_codeBar == null) return;
        string code = SteamLobby.Instance != null ? SteamLobby.Instance.Code : "";
        bool steam = GobmineSteam.Active && !string.IsNullOrEmpty(code);
        bool local = !GobmineSteam.Active && (NetworkServer.active || NetworkClient.active);
        if (_codeLabel != null)
        {
            _codeLabel.text = steam ? code : local ? "LAN" : "------";
            _codeLabel.style.fontSize = steam || !local ? 84 : 60;
        }
        if (_copyCodeButton != null) { _copyCodeButton.text = "Copy code"; _copyCodeButton.SetEnabled(steam); }
        if (_friendsSection != null) _friendsSection.style.display = steam ? DisplayStyle.Flex : DisplayStyle.None;
        if (_overlayButton != null)
            _overlayButton.style.display = steam && SteamLobby.Instance.CanInvite && SteamLobby.Instance.OverlayAvailable ? DisplayStyle.Flex : DisplayStyle.None;
        SetLobbyStatus(steam ? "Friends type this code on Join a Lobby, or accept your Steam invite."
            : local ? "No Steam: friends join with your IP address (localhost on this PC)."
            : GobmineSteam.Active ? "Setting up the lobby..." : "");
        if (steam) RefreshFriends();
    }

    private void Update()
    {
        // Keep the friends list fresh while the waiting room is open (who's online changes).
        if (_friendsList == null || _waitingRoomContainer == null) return;
        if (_waitingRoomContainer.resolvedStyle.display != DisplayStyle.Flex) return;
        if (Time.unscaledTime < _nextFriendsRefresh) return;
        if (GobmineSteam.Active && SteamLobby.Instance != null && SteamLobby.Instance.CanInvite) RefreshFriends();
        else _nextFriendsRefresh = Time.unscaledTime + 2f;
    }

    /// <summary>Fills the friends list: online friends get an Invite button.</summary>
    private void RefreshFriends()
    {
        _nextFriendsRefresh = Time.unscaledTime + 15f;
        if (_friendsList == null || SteamLobby.Instance == null) return;
        _friendsList.Clear();
        var friends = SteamLobby.Instance.GetFriends();
        int shown = 0;
        foreach (var f in friends)
        {
            if (!f.online) continue;
            shown++;
            var row = new VisualElement();
            row.style.flexDirection = FlexDirection.Row;
            row.style.alignItems = Align.Center;
            row.style.marginBottom = 4;
            row.style.paddingLeft = 8;
            var name = new Label(f.playingThis ? f.name + "  (in game)" : f.name);
            name.style.flexGrow = 1;
            name.style.flexShrink = 1;
            name.style.overflow = Overflow.Hidden;
            name.style.textOverflow = TextOverflow.Ellipsis;
            name.style.fontSize = 24;
            name.style.color = new Color(0.92f, 0.92f, 0.92f);
            row.Add(name);
            ulong id = f.id;
            var invite = new Button { text = "Invite" };
            invite.style.fontSize = 22;
            invite.style.height = 42;
            invite.style.width = 110;
            invite.style.flexShrink = 0;
            invite.clicked += () =>
            {
                bool sent = SteamLobby.Instance != null && SteamLobby.Instance.InviteFriend(id);
                invite.text = sent ? "Sent" : "Failed";
                invite.SetEnabled(!sent);
            };
            row.Add(invite);
            _friendsList.Add(row);
        }
        if (shown == 0)
        {
            var none = new Label(friends.Count == 0 ? "No Steam friends found." : "None of your Steam friends are online.");
            none.style.fontSize = 22;
            none.style.color = new Color(0.63f, 0.68f, 0.75f);
            none.style.whiteSpace = WhiteSpace.Normal;
            none.style.paddingLeft = 8;
            _friendsList.Add(none);
        }
    }

    private void SetLobbyStatus(string message)
    {
        if (_lobbyStatus != null) _lobbyStatus.text = message;
    }

    // ---------------------------------------------------------------- Steam events

    // Joining by code, invite or the friends list.
    private void OnSteamJoining()
    {
        ShowError("");
        SwitchMenu(_waitingRoomContainer);
    }

    // A new lobby has its code: the host has started, so show the waiting room.
    private void OnCodeChanged(string code)
    {
        if (!string.IsNullOrEmpty(code) && NetworkServer.active) { SetStartStatus(""); SwitchMenu(_waitingRoomContainer); }
        RefreshCodeBar();
    }

    private void OnSteamStatus(string message)
    {
        SetStartStatus(message);
        ShowError(message);
    }

    private void OnSteamError(string message, bool whileHosting)
    {
        Debug.LogWarning("[Steam] " + message);
        if (whileHosting) { SetStartStatus(message); SwitchMenu(_startNewLobbyContainer); }
        else { ShowError(message); SwitchMenu(_joinLobbyContainer); }
    }

    private void SetStartStatus(string message)
    {
        if (_startLobbyStatus != null) _startLobbyStatus.text = message;
    }

    private void ShowError(string message)
    {
        if (_errorField != null) _errorField.text = message;
    }
}
