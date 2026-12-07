using Inventory;
using UnityEditor;
using UnityEngine;

/// <summary>
/// Gives chest types without a model the small chest from the Low Poly Dungeon pack
/// (SM_LPD_Crate_ChestSmall_01). Runs once by itself after scripts compile; clear a chest
/// type's Model afterwards and it stays cleared (then the chest uses the simple built-in look).
/// Also on the menu: Gobmine/Chests/Assign Chest Models.
/// </summary>
[InitializeOnLoad]
public static class GobmineChestModelSetup
{
    private const string ModelName = "SM_LPD_Crate_ChestSmall_01";
    private const string DoneKey = "Gobmine.ChestModelsAssigned.";

    static GobmineChestModelSetup()
    {
        EditorApplication.delayCall += () =>
        {
            if (EditorApplication.isPlayingOrWillChangePlaymode) return;
            Assign(onlyFirstTime: true);
        };
    }

    [MenuItem("Gobmine/Chests/Assign Chest Models")]
    private static void AssignFromMenu() => Assign(onlyFirstTime: false);

    private static void Assign(bool onlyFirstTime)
    {
        GameObject model = FindModel();
        if (model == null)
        {
            if (!onlyFirstTime) Debug.LogWarning($"[Chests] Couldn't find {ModelName} in the project. Chests will use the simple built-in look.");
            return;
        }

        int changed = 0;
        foreach (string guid in AssetDatabase.FindAssets("t:ChestType"))
        {
            string key = DoneKey + guid;
            if (onlyFirstTime && EditorPrefs.GetBool(key, false)) continue;
            var type = AssetDatabase.LoadAssetAtPath<ChestType>(AssetDatabase.GUIDToAssetPath(guid));
            EditorPrefs.SetBool(key, true);
            if (type == null || type.model != null) continue;
            Undo.RecordObject(type, "Assign chest model");
            type.model = model;
            EditorUtility.SetDirty(type);
            changed++;
        }
        if (changed > 0)
        {
            AssetDatabase.SaveAssets();
            Debug.Log($"[Chests] Gave {changed} chest type(s) the {model.name} model.");
        }
    }

    private static GameObject FindModel()
    {
        foreach (string filter in new[] { ModelName + " t:Prefab", ModelName + " t:Model" })
        {
            foreach (string guid in AssetDatabase.FindAssets(filter))
            {
                string path = AssetDatabase.GUIDToAssetPath(guid);
                if (System.IO.Path.GetFileNameWithoutExtension(path) != ModelName) continue;
                var go = AssetDatabase.LoadAssetAtPath<GameObject>(path);
                if (go != null) return go;
            }
        }
        return null;
    }
}
