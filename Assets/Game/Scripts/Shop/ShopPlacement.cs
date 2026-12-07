using UnityEngine;
using UnityEngine.SceneManagement;

/// <summary>
/// Puts the shop outside, in StartLvl, beside the player spawns. Every machine builds the same
/// counter whenever StartLvl loads (it is not a network object), and it closes with that scene.
/// To place it yourself, drop a ShopCounter (prefab or object) into StartLvl: then nothing is built.
/// </summary>
public static class ShopPlacement
{
    public const string SceneName = "StartLvl";
    /// <summary>Where the counter stands (x, z): right of the spawns, which sit around (0, -86).</summary>
    public static Vector2 Spot = new Vector2(6.5f, -87.5f);
    /// <summary>The counter's front faces this point (the middle of the spawns).</summary>
    public static Vector2 FacePoint = new Vector2(0f, -87f);

    [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
    private static void Hook()
    {
        // Play mode starts without a domain reload in this project, so never subscribe twice.
        SceneManager.sceneLoaded -= OnSceneLoaded;
        SceneManager.sceneLoaded += OnSceneLoaded;
    }

    private static void OnSceneLoaded(Scene scene, LoadSceneMode mode)
    {
        if (scene.name != SceneName || ShopCounter.SceneHasCounter(scene)) return;

        Vector3 top = new Vector3(Spot.x, 300f, Spot.y);
        if (!TryGround(scene, top, out float groundY))
        {
            Debug.LogWarning("[Shop] Couldn't find the ground in StartLvl for the shop; placing it at the spawn height.");
            groundY = 20f;
        }
        Vector3 toFace = new Vector3(FacePoint.x - Spot.x, 0f, FacePoint.y - Spot.y);
        // The counter's long side is its local X, so its front (local Z) looks at the spawns.
        Quaternion rotation = toFace.sqrMagnitude > 0.01f ? Quaternion.LookRotation(toFace) : Quaternion.identity;
        ShopCounter.Build(new Vector3(Spot.x, groundY + 0.5f, Spot.y), rotation, scene);
    }

    /// <summary>Highest solid ground below the point that belongs to this scene (terrain, rocks).</summary>
    private static bool TryGround(Scene scene, Vector3 from, out float y)
    {
        y = 0f;
        bool found = false;
        foreach (RaycastHit hit in Physics.RaycastAll(from, Vector3.down, 600f, ~0, QueryTriggerInteraction.Ignore))
        {
            if (hit.collider.gameObject.scene != scene) continue;
            if (!found || hit.point.y > y) { y = hit.point.y; found = true; }
        }
        return found;
    }
}
