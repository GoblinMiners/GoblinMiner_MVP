using System.Collections;
using System.Collections.Generic;
using System.Text;
using Mirror;
using UnityEngine;
using UnityEngine.SceneManagement;

/// <summary>
/// Opens and closes level segments (scenes) while a game is running, for every player at once.
///
/// How it works (server decides, clients follow):
///   - The game starts in the lobby's Gameplay Scene (StartLvl). Every player counts as being in it.
///   - Walking into a LevelSegmentZone with "Load Scene" loads that scene for everyone, alongside the
///     ones already open. Clients are told first, so the network objects in the new scene (the cave
///     World, chests...) are spawned on their side only once their copy of the scene exists.
///   - Walking into a zone with "Mark Player In" records which scene that player is in now.
///   - A scene is closed only when no player is in it any more AND every player's current scene is
///     fully loaded. So if one player is outside and another in the cave, both stay open.
///   - Before a scene closes, players standing in it are moved to a scene that stays, and its network
///     objects are despawned (the World first, so it saves while its chests still exist).
///
/// Lives on the NetworkManager object (added by ChangeRoomManager), so it survives scene changes.
/// </summary>
public class LevelSegmentManager : MonoBehaviour
{
    public static LevelSegmentManager Instance { get; private set; }

    [Tooltip("Seconds between zone checks on the server.")]
    [Min(0.05f)] public float checkInterval = 0.2f;
    [Tooltip("Small text box listing open scenes and which scene each player is in. Editor and development builds only.")]
    public bool showDebugOverlay = true;

    private readonly HashSet<string> _loaded = new HashSet<string>();
    private readonly HashSet<string> _busy = new HashSet<string>();
    private readonly Dictionary<uint, string> _playerSegment = new Dictionary<uint, string>();
    private readonly Dictionary<LevelSegmentZone, HashSet<uint>> _inside = new Dictionary<LevelSegmentZone, HashSet<uint>>();
    private readonly HashSet<string> _closeCandidates = new HashSet<string>();
    private readonly List<NetworkIdentity> _players = new List<NetworkIdentity>();
    private readonly List<LevelSegmentZone> _zones = new List<LevelSegmentZone>();
    private string _startScene;
    private float _nextCheck;
    private bool _running;
    private GUIStyle _overlayStyle;

    /// <summary>Scenes open on the server right now.</summary>
    public IEnumerable<string> LoadedSegments => _loaded;
    public bool IsRunning => _running;

    private void Awake()
    {
        if (Instance != null && Instance != this) { Destroy(this); return; }
        Instance = this;
    }

    private void OnDestroy() { if (Instance == this) Instance = null; }

    // ------------------------------------------------------------------ server lifecycle

    /// <summary>Server: the lobby just loaded the first gameplay scene.</summary>
    public void ServerGameplayStarted(string sceneName)
    {
        ResetState();
        _startScene = SceneNameOf(sceneName);
        _loaded.Add(_startScene);
        _running = true;
    }

    /// <summary>Server: back to the lobby, or stopped. Forget everything.</summary>
    public void ResetState()
    {
        StopAllCoroutines();
        _loaded.Clear(); _busy.Clear(); _playerSegment.Clear(); _inside.Clear(); _closeCandidates.Clear();
        _running = false;
    }

    /// <summary>Server: a client became ready mid-game. Send it the extra scenes that are open.</summary>
    public void ServerClientReady(NetworkConnectionToClient conn)
    {
        if (!_running || conn == null || conn is LocalConnectionToClient) return;
        string main = SceneNameOf(NetworkManager.networkSceneName);
        foreach (string scene in _loaded)
            if (scene != main && !_busy.Contains(scene))
                conn.Send(new SceneMessage { sceneName = scene, sceneOperation = SceneOperation.LoadAdditive });
    }

    private void Update()
    {
        if (!_running || !NetworkServer.active || Time.unscaledTime < _nextCheck) return;
        _nextCheck = Time.unscaledTime + checkInterval;

        CollectPlayers();
        _zones.Clear();
        _zones.AddRange(LevelSegmentZone.All);
        foreach (LevelSegmentZone zone in _zones)
        {
            if (zone == null || !zone.isActiveAndEnabled) continue;
            HashSet<uint> inside;
            if (!_inside.TryGetValue(zone, out inside)) _inside[zone] = inside = new HashSet<uint>();
            foreach (NetworkIdentity player in _players)
            {
                bool now = zone.Contains(player.transform.position);
                bool was = inside.Contains(player.netId);
                if (now && !was) { inside.Add(player.netId); PlayerEntered(zone, player); }
                else if (!now && was) inside.Remove(player.netId);
            }
        }
        CleanUp();
    }

    private void CollectPlayers()
    {
        _players.Clear();
        foreach (NetworkConnectionToClient conn in NetworkServer.connections.Values)
        {
            NetworkIdentity player = conn != null ? conn.identity : null;
            if (player == null || player.GetComponent<PlayerNetworkRegistration>() == null) continue;   // Room players etc.
            _players.Add(player);
            if (!_playerSegment.ContainsKey(player.netId))
                _playerSegment[player.netId] = SegmentSceneOf(player.gameObject) ?? _startScene;
        }
    }

    private void CleanUp()
    {
        // Players that left the game no longer keep a scene open.
        List<uint> gone = null;
        foreach (uint id in _playerSegment.Keys)
            if (!NetworkServer.spawned.ContainsKey(id)) (gone ?? (gone = new List<uint>())).Add(id);
        if (gone != null)
        {
            foreach (uint id in gone)
            {
                _closeCandidates.Add(_playerSegment[id]);
                _playerSegment.Remove(id);
                foreach (HashSet<uint> set in _inside.Values) set.Remove(id);
            }
            TryCloseCandidates();
        }
        // Zones from closed scenes.
        List<LevelSegmentZone> deadZones = null;
        foreach (LevelSegmentZone zone in _inside.Keys)
            if (zone == null) (deadZones ?? (deadZones = new List<LevelSegmentZone>())).Add(zone);
        if (deadZones != null) foreach (LevelSegmentZone zone in deadZones) _inside.Remove(zone);
    }

    private void PlayerEntered(LevelSegmentZone zone, NetworkIdentity player)
    {
        if (!string.IsNullOrEmpty(zone.loadScene)) ServerLoad(zone.loadScene);
        if (!string.IsNullOrEmpty(zone.markPlayerIn))
        {
            string scene = SceneNameOf(zone.markPlayerIn);
            string old;
            _playerSegment.TryGetValue(player.netId, out old);
            if (old == scene) return;
            _playerSegment[player.netId] = scene;
            if (!string.IsNullOrEmpty(old)) _closeCandidates.Add(old);
            // A player marked into a scene that isn't open yet (walked fast) gets it loaded.
            if (!_loaded.Contains(scene)) ServerLoad(scene);
            TryCloseCandidates();
        }
    }

    // ------------------------------------------------------------------ loading

    /// <summary>Server: open a scene for everyone (does nothing if it is open or opening).</summary>
    public void ServerLoad(string sceneName)
    {
        string scene = SceneNameOf(sceneName);
        if (!NetworkServer.active || _loaded.Contains(scene) || _busy.Contains(scene)) return;
        if (SceneUtility.GetBuildIndexByScenePath(scene) < 0 && !InBuild(scene))
        {
            Debug.LogError($"[LevelSegments] '{scene}' is not in File > Build Profiles > Scene List, so it can't be loaded.");
            return;
        }
        _busy.Add(scene);
        StartCoroutine(Load(scene));
    }

    private IEnumerator Load(string scene)
    {
        // Clients first: while they load, Mirror holds back incoming messages, so the spawn messages
        // for this scene's objects are handled after their copy of the scene exists.
        foreach (NetworkConnectionToClient conn in NetworkServer.connections.Values)
            if (conn != null && !(conn is LocalConnectionToClient) && conn.isReady)
                conn.Send(new SceneMessage { sceneName = scene, sceneOperation = SceneOperation.LoadAdditive });

        AsyncOperation op = SceneManager.LoadSceneAsync(scene, LoadSceneMode.Additive);
        while (op != null && !op.isDone) yield return null;
        // Mirror spawns the scene's network objects as the scene finishes loading.
        _busy.Remove(scene);
        _loaded.Add(scene);
        Debug.Log($"[LevelSegments] Opened {scene}. Open now: {string.Join(", ", _loaded)}");
        TryCloseCandidates();
    }

    // ------------------------------------------------------------------ closing

    private void TryCloseCandidates()
    {
        if (_closeCandidates.Count == 0) return;
        // Wait while any player's own scene is still opening: never leave someone without a level.
        foreach (string scene in _playerSegment.Values)
            if (!_loaded.Contains(scene) || _busy.Contains(scene)) return;

        List<string> close = null;
        foreach (string candidate in _closeCandidates)
        {
            if (!_loaded.Contains(candidate) || _busy.Contains(candidate)) continue;
            if (_playerSegment.ContainsValue(candidate)) continue;   // Someone is still there.
            if (_loaded.Count - (close != null ? close.Count : 0) <= 1) break;   // Always keep one open.
            (close ?? (close = new List<string>())).Add(candidate);
        }
        // Candidates that still have players stay candidates only while they are empty.
        _closeCandidates.RemoveWhere(c => !_loaded.Contains(c) || _playerSegment.ContainsValue(c));
        if (close == null) return;
        foreach (string scene in close)
        {
            _closeCandidates.Remove(scene);
            _busy.Add(scene);
            StartCoroutine(Unload(scene));
        }
    }

    private IEnumerator Unload(string sceneName)
    {
        Scene scene = SceneManager.GetSceneByName(sceneName);
        Scene keep = PickSceneToKeep(scene);
        if (!scene.IsValid() || !keep.IsValid())
        {
            _busy.Remove(sceneName);
            yield break;
        }

        // 1. Players live in whichever scene was active when they spawned: move them somewhere that stays.
        foreach (NetworkConnectionToClient conn in NetworkServer.connections.Values)
        {
            NetworkIdentity player = conn != null ? conn.identity : null;
            if (player != null && player.gameObject.scene == scene && player.transform.parent == null)
                SceneManager.MoveGameObjectToScene(player.gameObject, keep);
        }

        // 2. Despawn this scene's network objects. The World goes first so it saves while its chests still exist.
        var doomed = new List<NetworkIdentity>();
        foreach (NetworkIdentity identity in NetworkServer.spawned.Values)
            if (identity != null && identity.gameObject.scene == scene && !IsPlayer(identity)) doomed.Add(identity);
        doomed.Sort((a, b) => (b.GetComponent<World>() != null).CompareTo(a.GetComponent<World>() != null));
        foreach (NetworkIdentity identity in doomed)
            if (identity != null) NetworkServer.Destroy(identity.gameObject);

        // 3. Clients unload theirs (they move their copies of players out first: ChangeRoomManager.OnClientChangeScene).
        foreach (NetworkConnectionToClient conn in NetworkServer.connections.Values)
            if (conn != null && !(conn is LocalConnectionToClient) && conn.isReady)
                conn.Send(new SceneMessage { sceneName = sceneName, sceneOperation = SceneOperation.UnloadAdditive });

        // 4. Unload here (the host's client shares the server's scenes).
        if (SceneManager.GetActiveScene() == scene) SceneManager.SetActiveScene(keep);
        AsyncOperation op = SceneManager.UnloadSceneAsync(scene, UnloadSceneOptions.UnloadAllEmbeddedSceneObjects);
        while (op != null && !op.isDone) yield return null;
        _busy.Remove(sceneName);
        _loaded.Remove(sceneName);
        Debug.Log($"[LevelSegments] Closed {sceneName}. Open now: {string.Join(", ", _loaded)}");
    }

    private static bool IsPlayer(NetworkIdentity identity) =>
        identity.connectionToClient != null && identity.connectionToClient.identity == identity;

    // ------------------------------------------------------------------ client side

    /// <summary>
    /// Client: a scene is about to be unloaded. Move our copies of players out of it first, or they
    /// would be destroyed with it. (On the host the server already did this.)
    /// </summary>
    public static void ClientBeforeUnload(string sceneName)
    {
        Scene scene = SceneManager.GetSceneByName(SceneNameOf(sceneName));
        if (!scene.IsValid()) scene = SceneManager.GetSceneByPath(sceneName);
        if (!scene.IsValid()) return;
        Scene keep = PickSceneToKeep(scene);
        if (!keep.IsValid()) return;
        foreach (NetworkIdentity identity in NetworkClient.spawned.Values)
        {
            if (identity == null || identity.gameObject.scene != scene || identity.transform.parent != null) continue;
            if (identity.GetComponent<PlayerNetworkRegistration>() != null)
                SceneManager.MoveGameObjectToScene(identity.gameObject, keep);
        }
        if (SceneManager.GetActiveScene() == scene) SceneManager.SetActiveScene(keep);
    }

    // ------------------------------------------------------------------ helpers

    private static Scene PickSceneToKeep(Scene leaving)
    {
        Scene preferred = SceneManager.GetSceneByName(LevelSegmentSceneActivator.PreferredActiveScene);
        if (preferred.IsValid() && preferred.isLoaded && preferred != leaving) return preferred;
        for (int i = 0; i < SceneManager.sceneCount; i++)
        {
            Scene s = SceneManager.GetSceneAt(i);
            if (s != leaving && s.isLoaded && s.name != "DontDestroyOnLoad") return s;
        }
        return default(Scene);
    }

    private string SegmentSceneOf(GameObject go)
    {
        string name = go.scene.IsValid() ? go.scene.name : null;
        return name != null && _loaded.Contains(name) ? name : null;
    }

    /// <summary>"Assets/Game/Scene/DemoLvl.unity" or "DemoLvl" -> "DemoLvl".</summary>
    public static string SceneNameOf(string sceneNameOrPath)
    {
        if (string.IsNullOrEmpty(sceneNameOrPath)) return sceneNameOrPath;
        string name = sceneNameOrPath;
        int slash = name.LastIndexOf('/');
        if (slash >= 0) name = name.Substring(slash + 1);
        if (name.EndsWith(".unity")) name = name.Substring(0, name.Length - 6);
        return name;
    }

    private static bool InBuild(string sceneName)
    {
        for (int i = 0; i < SceneManager.sceneCountInBuildSettings; i++)
            if (SceneNameOf(SceneUtility.GetScenePathByBuildIndex(i)) == sceneName) return true;
        return false;
    }

    /// <summary>Server: which scene a player counts as being in (for debugging and other systems).</summary>
    public string SegmentOf(NetworkIdentity player)
    {
        string scene;
        return player != null && _playerSegment.TryGetValue(player.netId, out scene) ? scene : null;
    }

    private void OnGUI()
    {
        if (!showDebugOverlay || !(Application.isEditor || Debug.isDebugBuild)) return;
        if (!NetworkClient.active && !NetworkServer.active) return;
        if (!_running && !NetworkClient.active) return;

        var text = new StringBuilder("Scenes open here: ");
        bool first = true;
        for (int i = 0; i < SceneManager.sceneCount; i++)
        {
            Scene s = SceneManager.GetSceneAt(i);
            if (!s.isLoaded) continue;
            text.Append(first ? "" : ", ").Append(s.name);
            if (s == SceneManager.GetActiveScene()) text.Append("*");
            first = false;
        }
        if (_running)
        {
            text.Append("\nServer: ");
            int n = 1;
            foreach (NetworkIdentity player in _players)
            {
                if (player == null) continue;
                text.Append(n > 1 ? " | " : "").Append("P").Append(n++).Append(player.isLocalPlayer ? " (you)" : "")
                    .Append(": ").Append(SegmentOf(player) ?? "?");
            }
            if (_busy.Count > 0) text.Append("\nLoading/closing: ").Append(string.Join(", ", _busy));
        }
        if (_overlayStyle == null)
        {
            _overlayStyle = new GUIStyle(GUI.skin.box) { alignment = TextAnchor.UpperLeft, fontSize = 12 };
            _overlayStyle.normal.textColor = new Color(0.8f, 1f, 0.8f);
        }
        GUIContent content = new GUIContent(text.ToString());
        Vector2 size = _overlayStyle.CalcSize(content);
        GUI.Box(new Rect(Screen.width * 0.5f - size.x * 0.5f, 6f, size.x + 8f, size.y + 4f), content, _overlayStyle);
    }
}
