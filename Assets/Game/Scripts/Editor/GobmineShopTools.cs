using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.SceneManagement;

/// <summary>
/// Gobmine/Shop/Add Shop To StartLvl: puts the shop counter into StartLvl as a normal scene object,
/// where the game would otherwise build it at runtime. Then move or rotate it like anything else
/// and save the scene. While StartLvl has a ShopCounter, the automatic one isn't built.
/// You can also swap its look: add your own model as a child and hide the brown box's renderer
/// (keep the box collider so players can press E on it).
/// </summary>
public static class GobmineShopTools
{
    private const string MaterialPath = "Assets/Game/Materials/ShopCounter.mat";

    [MenuItem("Gobmine/Shop/Add Shop To StartLvl")]
    private static void AddShop()
    {
        Scene scene = SceneManager.GetSceneByName(ShopPlacement.SceneName);
        if (!scene.IsValid() || !scene.isLoaded)
        {
            string path = FindScenePath(ShopPlacement.SceneName);
            if (path == null) { Debug.LogError("[Shop] Couldn't find the StartLvl scene."); return; }
            if (!EditorSceneManager.SaveCurrentModifiedScenesIfUserWantsTo()) return;
            scene = EditorSceneManager.OpenScene(path, OpenSceneMode.Single);
        }

        if (ShopCounter.SceneHasCounter(scene))
        {
            ShopCounter existing = Object.FindFirstObjectByType<ShopCounter>();
            if (existing != null) Selection.activeGameObject = existing.gameObject;
            Debug.Log("[Shop] StartLvl already has a shop counter: it's selected. Move it and save the scene.");
            return;
        }

        Physics.SyncTransforms();
        Vector3 top = new Vector3(ShopPlacement.Spot.x, 300f, ShopPlacement.Spot.y);
        float groundY = 20f;
        if (Physics.Raycast(top, Vector3.down, out RaycastHit hit, 600f, ~0, QueryTriggerInteraction.Ignore)) groundY = hit.point.y;
        Vector3 face = new Vector3(ShopPlacement.FacePoint.x - ShopPlacement.Spot.x, 0f, ShopPlacement.FacePoint.y - ShopPlacement.Spot.y);

        ShopCounter shop = ShopCounter.Build(new Vector3(ShopPlacement.Spot.x, groundY + 0.5f, ShopPlacement.Spot.y),
            face.sqrMagnitude > 0.01f ? Quaternion.LookRotation(face) : Quaternion.identity, scene);
        var renderer = shop.GetComponent<Renderer>();
        if (renderer != null) renderer.sharedMaterial = CounterMaterial();

        Undo.RegisterCreatedObjectUndo(shop.gameObject, "Add shop to StartLvl");
        EditorSceneManager.MarkSceneDirty(scene);
        Selection.activeGameObject = shop.gameObject;
        SceneView.FrameLastActiveSceneView();
        Debug.Log("[Shop] Shop counter added to StartLvl and selected. Move it where you want it, then save the scene (Ctrl+S).");
    }

    private static Material CounterMaterial()
    {
        var mat = AssetDatabase.LoadAssetAtPath<Material>(MaterialPath);
        if (mat != null) return mat;
        Shader shader = Shader.Find("Universal Render Pipeline/Lit") ?? Shader.Find("Standard");
        mat = new Material(shader) { name = "ShopCounter" };
        var colour = new Color(0.55f, 0.36f, 0.18f);
        mat.color = colour;
        if (mat.HasProperty("_BaseColor")) mat.SetColor("_BaseColor", colour);
        System.IO.Directory.CreateDirectory(System.IO.Path.GetDirectoryName(MaterialPath));
        AssetDatabase.CreateAsset(mat, MaterialPath);
        return mat;
    }

    private static string FindScenePath(string name)
    {
        foreach (string guid in AssetDatabase.FindAssets(name + " t:Scene"))
        {
            string path = AssetDatabase.GUIDToAssetPath(guid);
            if (System.IO.Path.GetFileNameWithoutExtension(path) == name) return path;
        }
        return null;
    }
}
