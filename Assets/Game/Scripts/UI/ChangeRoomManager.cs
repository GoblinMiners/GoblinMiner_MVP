using Mirror;
using UnityEngine;

public class ChangeRoomManager : NetworkRoomManager
{
    // The waiting room shows four player slots.
    public const int MaxPlayers = 4;

    [Header("Steam")]
    [Tooltip("Builds use Steam networking when Steam is running. In the editor it stays on KCP (so Multiplayer Play Mode works) unless this is ticked.")]
    public bool useSteamInEditor = false;

    public override void Awake()
    {
        maxConnections = Mathf.Min(maxConnections, MaxPlayers);
        // Must run before base.Awake(): that is where Mirror picks up the transport.
        // Skipped on the duplicate manager that base.Awake() destroys when the Menu scene is reloaded.
        bool duplicate = singleton != null && singleton != this;
        if (!duplicate && !GobmineSteam.TrySetUp(this, useSteamInEditor)) Debug.Log("[Steam] Using the normal transport. " + GobmineSteam.WhyNot);
        base.Awake();
        // Opens/closes level segments (StartLvl <-> DemoLvl) during the game. Lives with this object.
        if (GetComponent<LevelSegmentManager>() == null) gameObject.AddComponent<LevelSegmentManager>();
    }

    public override void OnServerSceneChanged(string sceneName)
    {
        base.OnServerSceneChanged(sceneName);
        LevelSegmentManager segments = LevelSegmentManager.Instance;
        if (segments == null) return;
        if (LevelSegmentManager.SceneNameOf(sceneName) == LevelSegmentManager.SceneNameOf(RoomScene)) segments.ResetState();
        else segments.ServerGameplayStarted(sceneName);
    }

    public override void OnServerReady(NetworkConnectionToClient conn)
    {
        base.OnServerReady(conn);
        if (LevelSegmentManager.Instance != null) LevelSegmentManager.Instance.ServerClientReady(conn);
    }

    public override void OnStopServer()
    {
        if (LevelSegmentManager.Instance != null) LevelSegmentManager.Instance.ResetState();
        base.OnStopServer();
    }

    public override void OnClientChangeScene(string newSceneName, SceneOperation sceneOperation, bool customHandling)
    {
        // Players spawned while the outdoor scene was active live in it: move them before it unloads.
        if (sceneOperation == SceneOperation.UnloadAdditive) LevelSegmentManager.ClientBeforeUnload(newSceneName);
        base.OnClientChangeScene(newSceneName, sceneOperation, customHandling);
    }

    // Mirror only shows "Return to Room" while the Gameplay Scene is the active scene. With level
    // segments the cave becomes the active scene, so show it whenever we are in the game.
    public override void OnGUI()
    {
        if (!showRoomGUI) return;
        bool inRoom = Utils.IsSceneActive(RoomScene);
        if (NetworkServer.active && !inRoom)
        {
            GUILayout.BeginArea(new Rect(Screen.width - 150f, 10f, 140f, 30f));
            if (GUILayout.Button("Return to Room")) ServerChangeScene(RoomScene);
            GUILayout.EndArea();
        }
        if (inRoom) GUI.Box(new Rect(10f, 180f, 520f, 150f), "PLAYERS");
    }

    public override void OnStartClient()
    {
        base.OnStartClient();
        // Chests are spawned at runtime; clients must know their prefabs first.
        Inventory.ChestManager.RegisterClientPrefabs();
    }

    // Intentionally empty: the host starts the game with the Start button (MenuController).
    public override void OnRoomServerPlayersReady()
    {
        
        
        
        
    }
}

