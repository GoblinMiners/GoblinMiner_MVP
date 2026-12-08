using UnityEngine;
using UnityEngine.SceneManagement;

/// <summary>
/// Makes the cave scene (DemoLvl) the active scene as soon as it is loaded alongside another level.
///
/// Objects made at runtime (terrain chunks, the shop counter, pickups, chests, falling rock...) are
/// put in the ACTIVE scene. If the outdoor scene were active they would be created there and be
/// destroyed when the outdoor scene closes. This runs before Mirror spawns the cave's network
/// objects (it subscribes before any NetworkManager does), so the World starts in its own scene.
/// </summary>
public static class LevelSegmentSceneActivator
{
    /// <summary>Scene that should be active whenever it is loaded.</summary>
    public static string PreferredActiveScene = "DemoLvl";

    [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
    private static void Init()
    {
        SceneManager.sceneLoaded -= OnSceneLoaded;
        SceneManager.sceneLoaded += OnSceneLoaded;
    }

    private static void OnSceneLoaded(Scene scene, LoadSceneMode mode)
    {
        if (mode == LoadSceneMode.Additive && scene.name == PreferredActiveScene)
            SceneManager.SetActiveScene(scene);
    }
}
