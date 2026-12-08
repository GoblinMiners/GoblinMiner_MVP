#if UNITY_EDITOR
using System;
using System.Collections.Generic;
using System.IO;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.Rendering;
using UnityEngine.SceneManagement;
using Mirror;

/// <summary>
/// Gobmine > Level Segments: builds the outdoor start level and wires it to the cave.
///   1. Convert built-in materials in the imported packs to URP (they render pink otherwise).
///   2. Fill Resources/Gobmine/CaveDecor with props from the packs.
///   3. Set up DemoLvl: zones in the entrance ramp, decorator, one-sun / one-EventSystem helpers.
///   4. Build StartLvl: terrain on top of the rock with an opening over the ramp, sky, sun, spawns,
///      zones, cave mouth, trees and rocks. Adds it to the build and makes the lobby start there.
/// Safe to run again: StartLvl is rebuilt from scratch, DemoLvl only gets missing pieces replaced.
/// </summary>
public static class GobmineLevelSegmentBuilder
{
    private const string StartScenePath = "Assets/Game/Scene/StartLvl.unity";
    private const string CaveScenePath = "Assets/Game/Scene/DemoLvl.unity";
    private const string MenuScenePath = "Assets/Game/Scene/Menu.unity";
    private const string StartAssetsFolder = "Assets/Game/Scene/StartLvl";
    private const string DecorAssetPath = "Assets/Game/Resources/Gobmine/CaveDecor.asset";

    // Terrain: 256 x 256 m, its flat ground at the top of the rock (y = 20 with the default World).
    private const float TerrainSize = 256f, TerrainHeight = 60f;
    private static readonly Vector2 TerrainOrigin = new Vector2(-128f, -190f);
    private static readonly Vector3 SpawnCentre = new Vector3(0f, 0f, -86f);

    private static readonly string[] PackFolders =
    {
        "Assets/Altar_Ruins_FREE", "Assets/Holotna", "Assets/InnerverseInteractive", "Assets/LoafbrrAssets",
        "Assets/LowPolyDungeonFree", "Assets/LowPolyDungeonsLite", "Assets/Ruins_creation_kit"
    };

    [MenuItem("Gobmine/Level Segments/Build Everything (1-4)")]
    public static void BuildEverything()
    {
        if (!EditorSceneManager.SaveCurrentModifiedScenesIfUserWantsTo()) return;
        ImportPackUrpMaterials();
        ConvertPackMaterials();
        BuildCaveDecorSet();
        SetUpCaveScene();
        BuildStartScene();
        Debug.Log("[Level Segments] Done. Play from the Menu scene: the lobby now starts in StartLvl.");
    }

    // ================================================================ 1. materials

    [MenuItem("Gobmine/Level Segments/0. Import URP Materials Shipped With Packs (Holotna)")]
    public static void ImportPackUrpMaterials()
    {
        // Some packs ship their URP materials as a package to unpack (Holotna Mountain: _URP/URP.unitypackage).
        foreach (string guid in AssetDatabase.FindAssets("URP", ExistingFolders(PackFolders)))
        {
            string path = AssetDatabase.GUIDToAssetPath(guid);
            if (!path.EndsWith("/_URP/URP.unitypackage")) continue;
            string marker = Path.GetDirectoryName(path) + "/.imported";
            if (File.Exists(marker)) continue;
            AssetDatabase.ImportPackage(path, false);
            File.WriteAllText(marker, "Imported by Gobmine > Level Segments.");
            Debug.Log($"[Level Segments] Imported {path}.");
        }
    }

    [MenuItem("Gobmine/Level Segments/1. Convert Built-in Materials In Imported Packs")]
    public static void ConvertPackMaterials()
    {
        Shader lit = Shader.Find("Universal Render Pipeline/Lit");
        if (lit == null) { Debug.LogError("[Level Segments] URP Lit shader not found."); return; }
        int converted = 0;
        foreach (string guid in AssetDatabase.FindAssets("t:Material", ExistingFolders(PackFolders)))
        {
            string path = AssetDatabase.GUIDToAssetPath(guid);
            var mat = AssetDatabase.LoadAssetAtPath<Material>(path);
            if (mat == null || mat.shader == null) continue;
            string shader = mat.shader.name;
            bool specular = shader == "Standard (Specular setup)" || shader == "Legacy Shaders/Specular";
            bool builtIn = shader == "Standard" || specular || shader.StartsWith("Legacy Shaders/") ||
                           shader == "Hidden/InternalErrorShader";
            if (!builtIn || shader.Contains("Skybox") || shader.Contains("Particle")) continue;

            Texture main = Tex(mat, "_MainTex"), bump = Tex(mat, "_BumpMap"), metal = Tex(mat, "_MetallicGlossMap"),
                    spec = Tex(mat, "_SpecGlossMap"), occ = Tex(mat, "_OcclusionMap"), emit = Tex(mat, "_EmissionMap");
            Color colour = mat.HasProperty("_Color") ? mat.GetColor("_Color") : Color.white;
            Color specColour = mat.HasProperty("_SpecColor") ? mat.GetColor("_SpecColor") : Color.gray;
            Color emission = mat.HasProperty("_EmissionColor") ? mat.GetColor("_EmissionColor") : Color.black;
            float gloss = mat.HasProperty("_Glossiness") ? mat.GetFloat("_Glossiness") : 0.3f;
            float metallic = mat.HasProperty("_Metallic") ? mat.GetFloat("_Metallic") : 0f;
            float mode = mat.HasProperty("_Mode") ? mat.GetFloat("_Mode") : 0f;
            float cutoff = mat.HasProperty("_Cutoff") ? mat.GetFloat("_Cutoff") : 0.5f;
            Vector2 tiling = mat.mainTextureScale, offset = mat.mainTextureOffset;

            mat.shader = lit;
            mat.SetTexture("_BaseMap", main); mat.SetColor("_BaseColor", colour);
            mat.SetTextureScale("_BaseMap", tiling); mat.SetTextureOffset("_BaseMap", offset);
            mat.SetTexture("_BumpMap", bump); mat.SetTexture("_OcclusionMap", occ);
            mat.SetTexture("_MetallicGlossMap", metal); mat.SetTexture("_SpecGlossMap", spec);
            mat.SetFloat("_Smoothness", gloss); mat.SetFloat("_Metallic", metallic);
            mat.SetColor("_SpecColor", specColour);
            mat.SetFloat("_WorkflowMode", specular ? 0f : 1f);
            Keyword(mat, "_SPECULAR_SETUP", specular);
            Keyword(mat, "_NORMALMAP", bump != null);
            Keyword(mat, "_OCCLUSIONMAP", occ != null);
            Keyword(mat, "_METALLICSPECGLOSSMAP", specular ? spec != null : metal != null);
            bool emits = emit != null || emission.maxColorComponent > 0.01f;
            mat.SetTexture("_EmissionMap", emit); mat.SetColor("_EmissionColor", emission);
            Keyword(mat, "_EMISSION", emits);
            bool cut = mode == 1f;
            mat.SetFloat("_AlphaClip", cut ? 1f : 0f); mat.SetFloat("_Cutoff", cutoff);
            Keyword(mat, "_ALPHATEST_ON", cut);
            if (mode >= 2f)
            {
                mat.SetFloat("_Surface", 1f); mat.SetFloat("_Blend", 0f);
                mat.SetOverrideTag("RenderType", "Transparent");
                mat.renderQueue = (int)RenderQueue.Transparent;
                Keyword(mat, "_SURFACE_TYPE_TRANSPARENT", true);
            }
            EditorUtility.SetDirty(mat);
            converted++;
        }
        AssetDatabase.SaveAssets();
        Debug.Log($"[Level Segments] Converted {converted} built-in materials to URP Lit.");
    }

    private static Texture Tex(Material m, string name) => m.HasProperty(name) ? m.GetTexture(name) : null;
    private static void Keyword(Material m, string k, bool on) { if (on) m.EnableKeyword(k); else m.DisableKeyword(k); }

    // ================================================================ 2. decor set

    [MenuItem("Gobmine/Level Segments/2. Build Cave Decor Set")]
    public static void BuildCaveDecorSet()
    {
        var set = AssetDatabase.LoadAssetAtPath<CaveDecorSet>(DecorAssetPath);
        if (set == null)
        {
            Directory.CreateDirectory(Path.GetDirectoryName(DecorAssetPath));
            set = ScriptableObject.CreateInstance<CaveDecorSet>();
            AssetDatabase.CreateAsset(set, DecorAssetPath);
        }
        var entries = new List<CaveDecorSet.Entry>();
        Color warm = new Color(1f, 0.7f, 0.38f), elven = new Color(0.55f, 0.85f, 1f);

        // Old mining camp near the first caverns.
        Add(entries, "Mine_Cart_AA", "camp", 12, 80, 2f, cluster: true, footprint: 0.9f);
        Add(entries, "Mine_Cart_BA", "camp", 12, 80, 1f, footprint: 0.9f);
        Add(entries, "Post_Reinforced_A", "camp", 12, 80, 1f, headroom: 3f);
        Add(entries, "Ladder_Short", "camp", 12, 80, 0.5f);
        Add(entries, "SM_LPD_Crate_CrateLarge_01", "camp", 12, 90, 1.5f, cluster: true);
        Add(entries, "SM_LPD_Crate_CrateMedium_01", "camp", 12, 90, 1.5f);
        Add(entries, "SM_LPD_Crate_CrateSmall_01", "camp", 12, 90, 1.5f, footprint: 0.4f);
        Add(entries, "SM_LPD_Crate_BarrelUpright_01", "camp", 12, 90, 1.5f, footprint: 0.4f);
        Add(entries, "SM_LPD_Crate_BarrelSide_01", "camp", 12, 90, 1f);
        Add(entries, "SM_LPD_Crate_SackUpright_01", "camp", 12, 90, 1f, footprint: 0.4f);
        Add(entries, "SM_LPD_Crate_HandcartLoaded_01", "camp", 12, 90, 1f, footprint: 0.9f);
        Add(entries, "SM_LPD_Crate_FirewoodStack_01", "camp", 12, 90, 1f);
        Add(entries, "SM_LPD_Light_LanternFloor_01", "camp", 12, 90, 1.5f, footprint: 0.3f, light: warm);
        Add(entries, "SM_LPD_Light_TorchStanding_01", "camp", 12, 90, 1.5f, footprint: 0.3f, light: warm, lightY: 1.6f);
        Add(entries, "SM_LPD_Light_BrazierTripodLit_01", "camp", 12, 90, 1f, light: warm, lightY: 1.1f);
        Add(entries, "Cave_Rocks_A", "camp", 12, 9999, 0.8f);
        Add(entries, "Cave_Rocks_B", "camp", 12, 9999, 0.8f);

        // Abandoned dwellings deeper down.
        Add(entries, "SM_LPD_Light_FirePitLit_01", "dwelling", 35, 140, 1.5f, cluster: true, light: warm, lightY: 0.6f);
        Add(entries, "SM_LPD_Furn_TableLong_01", "dwelling", 35, 140, 1.5f, cluster: true, footprint: 0.9f);
        Add(entries, "SM_LPD_Furn_TableSmall_01", "dwelling", 35, 140, 1f);
        Add(entries, "SM_LPD_Furn_BenchPlank_01", "dwelling", 35, 140, 1f);
        Add(entries, "SM_LPD_Furn_StoolRound_01", "dwelling", 35, 140, 1f, footprint: 0.3f);
        Add(entries, "SM_LPD_Furn_ChairPlain_01", "dwelling", 35, 140, 1f, footprint: 0.35f);
        Add(entries, "SM_LPD_Furn_BunkStraw_01", "dwelling", 35, 140, 0.8f, footprint: 0.9f);
        Add(entries, "SM_LPD_Furn_KitBedroll_01", "dwelling", 35, 140, 1f);
        Add(entries, "SM_LPD_Furn_CupboardOpen_01", "dwelling", 35, 140, 0.6f);
        Add(entries, "SM_LPD_Crate_ChestSmall_01", "dwelling", 35, 140, 0.8f, footprint: 0.4f);
        Add(entries, "SM_LPD_Crate_PotClay_01", "dwelling", 35, 140, 1f, footprint: 0.3f);
        Add(entries, "SM_LPD_Crate_UrnUrn_01", "dwelling", 35, 140, 0.8f, footprint: 0.3f);
        Add(entries, "SM_LPD_Light_CandleTriple_01", "dwelling", 35, 140, 1f, footprint: 0.25f, light: warm, lightY: 0.5f);
        Add(entries, "SM_LPD_Light_OilLampBrass_01", "dwelling", 35, 140, 0.8f, footprint: 0.25f, light: warm, lightY: 0.4f);
        Add(entries, "SM_LPD_Struct_PillarBroken_01", "dwelling", 35, 9999, 0.8f, headroom: 3f);
        Add(entries, "SM_LPD_Struct_RubbleHeapMound_01", "dwelling", 35, 9999, 0.8f, footprint: 0.9f);

        // Ruins, deepest.
        foreach (string arch in new[] { "Arch_1", "Arch_2", "Arch_3" })
            Add(entries, arch, "ruins", 55, 9999, 1f, cluster: true, headroom: 4.5f, footprint: 1.2f, folder: "Assets/Altar_Ruins_FREE/Prefabs");
        Add(entries, "Gate_broken", "ruins", 55, 9999, 1f, cluster: true, headroom: 4.5f, footprint: 1.2f, folder: "Assets/Altar_Ruins_FREE/Prefabs");
        Add(entries, "Altar_2", "ruins", 55, 9999, 0.8f, cluster: true, headroom: 2.5f, footprint: 1f, light: elven, lightY: 1.4f, folder: "Assets/Altar_Ruins_FREE/Prefabs");
        Add(entries, "Column", "ruins", 55, 9999, 1.2f, headroom: 4.5f, folder: "Assets/Altar_Ruins_FREE/Prefabs");
        Add(entries, "Broken_column", "ruins", 55, 9999, 1.2f, headroom: 3f, folder: "Assets/Altar_Ruins_FREE/Prefabs");
        Add(entries, "Column_broken_small", "ruins", 55, 9999, 1.2f, folder: "Assets/Altar_Ruins_FREE/Prefabs");
        Add(entries, "Stone_post_1", "ruins", 55, 9999, 1f, folder: "Assets/Altar_Ruins_FREE/Prefabs");
        Add(entries, "Stone_post_2", "ruins", 55, 9999, 1f, folder: "Assets/Altar_Ruins_FREE/Prefabs");
        Add(entries, "Wall_broken_1", "ruins", 55, 9999, 0.8f, headroom: 3f, footprint: 1f, folder: "Assets/Altar_Ruins_FREE/Prefabs");
        Add(entries, "Rubble_1", "ruins", 55, 9999, 1f, folder: "Assets/Altar_Ruins_FREE/Prefabs");
        Add(entries, "Rubble_3", "ruins", 55, 9999, 1f, folder: "Assets/Altar_Ruins_FREE/Prefabs");
        Add(entries, "SM_LPD_Light_CandleHolder_01", "ruins", 55, 9999, 1.2f, footprint: 0.25f, light: elven, lightY: 0.8f);

        set.entries = entries.ToArray();
        EditorUtility.SetDirty(set);
        AssetDatabase.SaveAssets();
        Debug.Log($"[Level Segments] Cave decor set has {entries.Count} props ({DecorAssetPath}).");
    }

    private static void Add(List<CaveDecorSet.Entry> list, string prefabName, string group, float minDepth, float maxDepth,
        float weight, bool cluster = false, float headroom = 2.2f, float footprint = 0.6f, Color? light = null,
        float lightY = 1f, string folder = null)
    {
        GameObject prefab = FindPrefab(prefabName, folder);
        if (prefab == null) { Debug.LogWarning($"[Level Segments] Prefab '{prefabName}' not found; skipped."); return; }
        var e = new CaveDecorSet.Entry
        {
            prefab = prefab, group = group, weight = weight, minDepth = minDepth, maxDepth = maxDepth,
            clusterCentre = cluster, headroom = headroom, footprint = footprint, scaleRange = new Vector2(0.95f, 1.1f)
        };
        if (light.HasValue)
        {
            e.addLight = true; e.lightColour = light.Value; e.lightOffset = new Vector3(0f, lightY, 0f);
            e.lightRange = 7f; e.lightIntensity = 2.2f;
        }
        list.Add(e);
    }

    private static GameObject FindPrefab(string name, string folder = null)
    {
        string[] folders = folder != null ? new[] { folder } : ExistingFolders(PackFolders);
        string best = null;
        foreach (string guid in AssetDatabase.FindAssets(name + " t:Prefab", folders))
        {
            string path = AssetDatabase.GUIDToAssetPath(guid);
            if (Path.GetFileNameWithoutExtension(path) != name || path.Contains("/Demo")) continue;
            if (best == null || path.Length < best.Length) best = path;   // Prefer the main folder over Old/ copies.
        }
        return best != null ? AssetDatabase.LoadAssetAtPath<GameObject>(best) : null;
    }

    private static string[] ExistingFolders(string[] folders) => Array.FindAll(folders, AssetDatabase.IsValidFolder);

    // ================================================================ 3. cave scene

    [MenuItem("Gobmine/Level Segments/3. Set Up DemoLvl For Segments")]
    public static void SetUpCaveScene()
    {
        Scene scene = EditorSceneManager.OpenScene(CaveScenePath, OpenSceneMode.Single);
        World world = UnityEngine.Object.FindFirstObjectByType<World>();
        if (world == null) { Debug.LogError("[Level Segments] DemoLvl has no World."); return; }

        foreach (Light l in UnityEngine.Object.FindObjectsByType<Light>(FindObjectsSortMode.None))
            if (l.type == LightType.Directional) Ensure<ExclusiveSceneLight>(l.gameObject).priority = 0;
        foreach (EventSystem es in UnityEngine.Object.FindObjectsByType<EventSystem>(FindObjectsSortMode.None))
            Ensure<EventSystemGuard>(es.gameObject);

        GameObject atmosphere = Fresh("Cave Atmosphere");
        var a = atmosphere.AddComponent<SceneAtmosphere>();
        a.CaptureFromRenderSettings(); a.outdoor = false;

        Fresh("Cave Decorator").AddComponent<CaveDecorator>();

        // Zones along the entrance ramp. Going in: "load StartLvl" (already open) then "in the cave"
        // (closes StartLvl once everyone is in). Coming out: "in the cave", then "load StartLvl" in time.
        GameObject zones = Fresh("Level Segment Zones");
        Vector3 a0 = world.entranceInside, b0 = world.entranceOutside;
        Zone(zones.transform, "Zone - load StartLvl (on the way up)", Vector3.Lerp(a0, b0, 0.55f), new Vector3(9f, 8f, 3f), "StartLvl", null);
        Zone(zones.transform, "Zone - player is in the cave", Vector3.Lerp(a0, b0, 0.25f), new Vector3(9f, 8f, 3f), null, "DemoLvl");

        // Two torches at the bottom of the ramp.
        GameObject torch = FindPrefab("SM_LPD_Light_TorchStanding_01");
        if (torch != null)
        {
            GameObject torches = Fresh("Ramp Torches");
            float floorY = a0.y - world.entranceRadius;
            foreach (float x in new[] { -2.8f, 2.8f })
            {
                var t = (GameObject)PrefabUtility.InstantiatePrefab(torch, scene);
                t.transform.SetParent(torches.transform, true);
                t.transform.position = new Vector3(a0.x + x, floorY, a0.z - 1.5f);
                AddPointLight(t.transform, new Vector3(0f, 1.6f, 0f), new Color(1f, 0.7f, 0.38f), 8f, 2.5f);
            }
        }

        EditorSceneManager.MarkSceneDirty(scene);
        EditorSceneManager.SaveScene(scene);
        Debug.Log("[Level Segments] DemoLvl set up (zones, decorator, atmosphere, light/EventSystem guards, torches).");
    }

    // ================================================================ 4. start scene

    [MenuItem("Gobmine/Level Segments/4. Build StartLvl")]
    public static void BuildStartScene()
    {
        // Read the cave's numbers so the outdoor level lines up with the ramp.
        Scene cave = EditorSceneManager.OpenScene(CaveScenePath, OpenSceneMode.Single);
        World world = UnityEngine.Object.FindFirstObjectByType<World>();
        if (world == null) { Debug.LogError("[Level Segments] DemoLvl has no World."); return; }
        float top = world.TopOfRockY;
        Vector3 rampIn = world.entranceInside, rampOut = world.entranceOutside;
        float rampRadius = world.entranceRadius;

        Directory.CreateDirectory(StartAssetsFolder);
        Scene scene = EditorSceneManager.NewScene(NewSceneSetup.EmptyScene, NewSceneMode.Single);

        // Where the ramp comes out of the rock: roof crosses the top at one end, floor at the other.
        float RampZAtCentreY(float y) => Mathf.Lerp(rampIn.z, rampOut.z, Mathf.InverseLerp(rampIn.y, rampOut.y, y));
        float holeNearZ = RampZAtCentreY(top - rampRadius);   // Roof reaches the surface.
        float holeFarZ = RampZAtCentreY(top + rampRadius);    // Floor reaches the surface.
        Vector3 mouth = new Vector3(rampOut.x, top, holeFarZ);
        Vector2 hole = new Vector2(rampOut.x, (holeNearZ + holeFarZ) * 0.5f);

        // ---------------- terrain
        var data = new TerrainData { heightmapResolution = 257, alphamapResolution = 256 };
        data.size = new Vector3(TerrainSize, TerrainHeight, TerrainSize);
        int res = data.heightmapResolution;
        var heights = new float[res, res];
        for (int zi = 0; zi < res; zi++)
        for (int xi = 0; xi < res; xi++)
        {
            float wx = TerrainOrigin.x + xi * TerrainSize / (res - 1);
            float wz = TerrainOrigin.y + zi * TerrainSize / (res - 1);
            heights[zi, xi] = Mathf.Clamp01(Height(wx, wz, hole, holeNearZ) / TerrainHeight);
        }
        data.SetHeights(0, 0, heights);

        // Opening over the ramp.
        int holeRes = data.holesResolution;
        var solid = new bool[holeRes, holeRes];
        float cell = TerrainSize / holeRes;
        for (int zi = 0; zi < holeRes; zi++)
        for (int xi = 0; xi < holeRes; xi++)
        {
            float wx = TerrainOrigin.x + (xi + 0.5f) * cell, wz = TerrainOrigin.y + (zi + 0.5f) * cell;
            bool open = Mathf.Abs(wx - rampOut.x) < rampRadius + 0.6f && wz > holeFarZ - 0.6f && wz < holeNearZ + 0.8f;
            solid[zi, xi] = !open;
        }
        data.SetHoles(0, 0, solid);

        // Paint: grass, a dirt path to the mouth, rock on steep slopes.
        var layers = new List<TerrainLayer>();
        TerrainLayer grass = FindTerrainLayer("UNS_Grass"), dirt = FindTerrainLayer("UNS_Dirt"), rock = FindTerrainLayer("Ground02");
        if (grass != null) layers.Add(grass);
        if (dirt != null) layers.Add(dirt);
        if (rock != null) layers.Add(rock);
        data.terrainLayers = layers.ToArray();
        if (layers.Count > 0)
        {
            int ares = data.alphamapResolution;
            var alpha = new float[ares, ares, layers.Count];
            for (int zi = 0; zi < ares; zi++)
            for (int xi = 0; xi < ares; xi++)
            {
                float wx = TerrainOrigin.x + (xi + 0.5f) * TerrainSize / ares, wz = TerrainOrigin.y + (zi + 0.5f) * TerrainSize / ares;
                float steep = data.GetSteepness((xi + 0.5f) / ares, (zi + 0.5f) / ares);
                float onPath = PathAmount(wx, wz, mouth);
                float r = rock != null ? Mathf.InverseLerp(24f, 38f, steep) : 0f;
                float d = dirt != null ? Mathf.Clamp01(onPath) * (1f - r) : 0f;
                float g = Mathf.Max(0f, 1f - r - d);
                int k = 0;
                if (grass != null) alpha[zi, xi, k++] = g;
                if (dirt != null) alpha[zi, xi, k++] = d;
                if (rock != null) alpha[zi, xi, k] = r;
            }
            data.SetAlphamaps(0, 0, alpha);
        }
        AssetDatabase.CreateAsset(data, StartAssetsFolder + "/StartLvl_Terrain.asset");

        GameObject terrainGo = Terrain.CreateTerrainGameObject(data);
        terrainGo.name = "Terrain";
        terrainGo.transform.position = new Vector3(TerrainOrigin.x, top, TerrainOrigin.y);
        Terrain terrain = terrainGo.GetComponent<Terrain>();
        Shader terrainShader = Shader.Find("Universal Render Pipeline/Terrain/Lit");
        if (terrainShader != null)
        {
            string matPath = StartAssetsFolder + "/StartLvl_TerrainLit.mat";
            var mat = AssetDatabase.LoadAssetAtPath<Material>(matPath);
            if (mat == null) { mat = new Material(terrainShader); AssetDatabase.CreateAsset(mat, matPath); }
            terrain.materialTemplate = mat;
        }
        terrain.drawInstanced = true;

        // ---------------- sun, sky, atmosphere
        var sunGo = new GameObject("Sun");
        sunGo.transform.rotation = Quaternion.Euler(48f, -35f, 0f);
        Light sun = sunGo.AddComponent<Light>();
        sun.type = LightType.Directional; sun.intensity = 1.25f; sun.color = new Color(1f, 0.95f, 0.86f);
        sun.shadows = LightShadows.Soft;
        sunGo.AddComponent<ExclusiveSceneLight>().priority = 10;
        RenderSettings.sun = sun;

        Material sky = FindAsset<Material>("UNS_Skybox_Procedural");
        if (sky != null) RenderSettings.skybox = sky;
        RenderSettings.ambientMode = AmbientMode.Skybox; RenderSettings.ambientIntensity = 1f;
        RenderSettings.fog = true; RenderSettings.fogMode = FogMode.ExponentialSquared;
        RenderSettings.fogDensity = 0.0045f; RenderSettings.fogColor = new Color(0.68f, 0.78f, 0.86f);
        var atmosphere = new GameObject("Outdoor Atmosphere").AddComponent<SceneAtmosphere>();
        atmosphere.CaptureFromRenderSettings(); atmosphere.outdoor = true;

        // ---------------- EventSystem (inventory UI needs one while outside)
        var esGo = new GameObject("EventSystem");
        esGo.AddComponent<EventSystem>();
        Type inputModule = Type.GetType("UnityEngine.InputSystem.UI.InputSystemUIInputModule, Unity.InputSystem");
        if (inputModule != null) esGo.AddComponent(inputModule); else esGo.AddComponent<StandaloneInputModule>();
        esGo.AddComponent<EventSystemGuard>();

        // ---------------- spawns (facing the cave mouth)
        GameObject spawns = new GameObject("Player Spawns");
        Vector2[] offsets = { new Vector2(-2.5f, 0f), new Vector2(2.5f, 0f), new Vector2(-2.5f, -3.5f), new Vector2(2.5f, -3.5f) };
        for (int i = 0; i < offsets.Length; i++)
        {
            float x = SpawnCentre.x + offsets[i].x, z = SpawnCentre.z + offsets[i].y;
            var s = new GameObject($"Player {i + 1} Spawn");
            s.transform.SetParent(spawns.transform, false);
            s.transform.position = new Vector3(x, top + Height(x, z, hole, holeNearZ) + 0.15f, z);
            s.transform.rotation = Quaternion.LookRotation(new Vector3(mouth.x - x, 0f, mouth.z - z));
            s.AddComponent<NetworkStartPosition>();
        }

        // ---------------- zones. Going in: "outside" (just past the spawn), then "load the cave" well
        // before the mouth, so the cave and its ramp are already there when you can see into it.
        GameObject zones = new GameObject("Level Segment Zones");
        Zone(zones.transform, "Zone - player is outside", new Vector3(mouth.x, top + 8f, SpawnCentre.z + 3f), new Vector3(100f, 24f, 4f), null, "StartLvl");
        Zone(zones.transform, "Zone - load DemoLvl (well before the mouth)", new Vector3(mouth.x, top + 8f, SpawnCentre.z + 11f), new Vector3(100f, 24f, 6f), "DemoLvl", null);

        // ---------------- cave mouth dressing
        GameObject mouthRoot = new GameObject("Cave Mouth");
        PlaceFrame(mouthRoot.transform, scene, new Vector3(rampOut.x, top, holeNearZ + 0.3f), rampRadius);
        PlaceFrame(mouthRoot.transform, scene, new Vector3(rampOut.x, top, holeFarZ - 0.2f), rampRadius);
        GameObject torch = FindPrefab("SM_LPD_Light_TorchStanding_01");
        foreach (float x in new[] { -rampRadius - 1.6f, rampRadius + 1.6f })
            if (torch != null)
            {
                float z = holeFarZ - 1.5f;
                var t = Place(torch, mouthRoot.transform, scene, new Vector3(rampOut.x + x, top + Height(rampOut.x + x, z, hole, holeNearZ), z), 0f, 1f);
                AddPointLight(t.transform, new Vector3(0f, 1.6f, 0f), new Color(1f, 0.7f, 0.38f), 9f, 2.5f);
            }
        GameObject cart = FindPrefab("Mine_Cart_AA");
        if (cart != null) Place(cart, mouthRoot.transform, scene, new Vector3(rampOut.x + 5.5f, top + Height(rampOut.x + 5.5f, holeFarZ - 6f, hole, holeNearZ), holeFarZ - 6f), 70f, 1f);
        string[] crates = { "SM_LPD_Crate_CrateLarge_01", "SM_LPD_Crate_BarrelUpright_01", "SM_LPD_Crate_CrateMedium_01" };
        for (int i = 0; i < crates.Length; i++)
        {
            GameObject p = FindPrefab(crates[i]);
            if (p == null) continue;
            float x = rampOut.x - 5f - i * 1.2f, z = holeFarZ - 5f + i * 0.7f;
            Place(p, mouthRoot.transform, scene, new Vector3(x, top + Height(x, z, hole, holeNearZ), z), i * 37f, 1f);
        }
        // Cliffs either side of the mouth.
        string[] cliffs = { "UNS_Rock_Cliff_01", "UNS_Rock_Cliff_02", "UNS_Rock_Cliff_03", "UNS_Rock_Cliff_04" };
        float[] cliffX = { -8f, 8f, -13f, 13f };
        for (int i = 0; i < cliffs.Length; i++)
        {
            GameObject p = FindPrefab(cliffs[i]);
            if (p == null) continue;
            float x = rampOut.x + cliffX[i], z = holeNearZ + 2f + (i / 2) * 3f;
            Place(p, mouthRoot.transform, scene, new Vector3(x, top + Height(x, z, hole, holeNearZ) - 0.5f, z), i * 90f + 20f, 1.4f);
        }

        // ---------------- nature
        Scatter(scene, hole, holeNearZ, mouth, top);

        string path = StartScenePath;
        EditorSceneManager.SaveScene(scene, path);
        AddToBuild(path);
        PointLobbyAtStart(path);
        Debug.Log($"[Level Segments] Built {path}: terrain at y={top}, cave mouth at z={holeFarZ:0.0}..{holeNearZ:0.0}.");
    }

    // Ground height above the top of the rock at a point (metres).
    private static float Height(float wx, float wz, Vector2 hole, float holeNearZ)
    {
        float toHole = new Vector2(wx - hole.x, wz - hole.y).magnitude;
        // A ridge rising behind the mouth, so the ramp looks like it goes into a hill.
        float ridge = 14f * Smooth(holeNearZ + 0.5f, holeNearZ + 24f, wz) * (1f - Smooth(18f, 48f, Mathf.Abs(wx - hole.x)));
        // Mountains ringing the valley.
        float ring = new Vector2(wx, (wz + 80f) * 0.85f).magnitude;
        float mountains = 34f * Smooth(78f, 128f, ring);
        // Gentle bumps everywhere except right at the mouth (where the ground must meet the rock exactly).
        float bumps = Mathf.PerlinNoise(wx * 0.04f + 13f, wz * 0.04f + 7f) * 2.4f + Mathf.PerlinNoise(wx * 0.15f, wz * 0.15f) * 0.5f;
        float settle = Smooth(4f, 18f, toHole);
        return (ridge + mountains + bumps) * settle;
    }

    private static float PathAmount(float wx, float wz, Vector3 mouth)
    {
        float along = Mathf.InverseLerp(SpawnCentre.z - 6f, mouth.z + 2f, wz);
        if (along <= 0f || along >= 1.05f) return 0f;
        float wiggle = Mathf.Sin(wz * 0.12f) * 1.5f * (1f - along);
        float width = 2.2f + along * 2.5f;
        return 1f - Smooth(width, width + 2f, Mathf.Abs(wx - mouth.x - wiggle));
    }

    private static float Smooth(float a, float b, float v) { float t = Mathf.Clamp01((v - a) / (b - a)); return t * t * (3f - 2f * t); }

    private static void Scatter(Scene scene, Vector2 hole, float holeNearZ, Vector3 mouth, float top)
    {
        var rng = new System.Random(20261205);
        GameObject root = new GameObject("Nature");
        var trees = Prefabs("UNS_Spruce_01", "UNS_Spruce_02", "Tree01A", "Tree01B");
        var rocks = Prefabs("UNS_Standard_Rock_01", "UNS_Standard_Rock_02", "UNS_Standard_Rock_03", "UNS_Standard_Rock_04", "Rock01", "Rock02");
        var small = Prefabs("UNS_Bush", "Bush01", "UNS_Grass", "Grass01A", "Grass01B", "Flower01A", "Flowers01A", "UNS_Flower", "UNS_Mushroom_Patch", "Pebbles01", "UNS_Tiny_Rock_01", "UNS_Log", "UNS_Stump");
        int placed = 0;
        placed += Sprinkle(scene, root.transform, rng, trees, 170, 0.85f, 1.35f, hole, holeNearZ, mouth, top, keepPath: 9f, maxSteep: 32f);
        placed += Sprinkle(scene, root.transform, rng, rocks, 60, 0.7f, 1.6f, hole, holeNearZ, mouth, top, keepPath: 5f, maxSteep: 40f);
        placed += Sprinkle(scene, root.transform, rng, small, 380, 0.8f, 1.3f, hole, holeNearZ, mouth, top, keepPath: 3f, maxSteep: 30f, nearPath: true);
        Debug.Log($"[Level Segments] Placed {placed} trees, rocks and plants.");
    }

    private static int Sprinkle(Scene scene, Transform parent, System.Random rng, List<GameObject> prefabs, int count,
        float minScale, float maxScale, Vector2 hole, float holeNearZ, Vector3 mouth, float top, float keepPath, float maxSteep,
        bool nearPath = false)
    {
        if (prefabs.Count == 0) return 0;
        int placed = 0, tries = 0;
        while (placed < count && tries++ < count * 20)
        {
            float wx, wz;
            if (nearPath && rng.NextDouble() < 0.6)
            {
                wz = Mathf.Lerp(SpawnCentre.z - 12f, mouth.z - 2f, (float)rng.NextDouble());
                wx = mouth.x + ((float)rng.NextDouble() * 2f - 1f) * 18f;
            }
            else
            {
                wx = TerrainOrigin.x + 6f + (float)rng.NextDouble() * (TerrainSize - 12f);
                wz = TerrainOrigin.y + 6f + (float)rng.NextDouble() * (TerrainSize - 12f);
            }
            if (new Vector2(wx - hole.x, wz - hole.y).magnitude < 9f) continue;                       // Keep the mouth clear.
            if (new Vector2(wx - SpawnCentre.x, wz - SpawnCentre.z).magnitude < 7f) continue;         // And the spawn.
            if (PathAmount(wx, wz, mouth) > 0.05f || (Mathf.Abs(wx - mouth.x) < keepPath && wz > SpawnCentre.z - 8f && wz < holeNearZ + 2f)) continue;
            float h = Height(wx, wz, hole, holeNearZ);
            float slope = Vector3.Angle(Vector3.up, Vector3.Cross(
                new Vector3(0f, Height(wx, wz + 0.5f, hole, holeNearZ) - Height(wx, wz - 0.5f, hole, holeNearZ), 1f),
                new Vector3(1f, Height(wx + 0.5f, wz, hole, holeNearZ) - Height(wx - 0.5f, wz, hole, holeNearZ), 0f)));
            if (slope > maxSteep) continue;
            GameObject prefab = prefabs[rng.Next(prefabs.Count)];
            float scale = Mathf.Lerp(minScale, maxScale, (float)rng.NextDouble());
            Place(prefab, parent, scene, new Vector3(wx, top + h - 0.05f, wz), (float)rng.NextDouble() * 360f, scale);
            placed++;
        }
        return placed;
    }

    private static List<GameObject> Prefabs(params string[] names)
    {
        var list = new List<GameObject>();
        foreach (string n in names) { GameObject p = FindPrefab(n); if (p != null) list.Add(p); }
        return list;
    }

    private static void PlaceFrame(Transform parent, Scene scene, Vector3 at, float radius)
    {
        // Timber frame: two posts and a beam across the top of the opening.
        GameObject post = FindPrefab("Post_Reinforced_A") ?? FindPrefab("Post_A");
        GameObject beam = FindPrefab("Beam_A");
        if (post == null) return;
        foreach (float x in new[] { -radius - 0.25f, radius + 0.25f })
            FitHeight(Place(post, parent, scene, new Vector3(at.x + x, at.y - 0.3f, at.z), 0f, 1f), 3.6f);
        if (beam != null) FitWidth(Place(beam, parent, scene, new Vector3(at.x, at.y + 3.2f, at.z), 0f, 1f), radius * 2f + 1.2f);
    }

    private static void FitHeight(GameObject go, float height)
    {
        Bounds b; if (!TryBounds(go, out b) || b.size.y < 0.01f) return;
        go.transform.localScale *= height / b.size.y;
    }

    private static void FitWidth(GameObject go, float width)
    {
        Bounds b; if (!TryBounds(go, out b)) return;
        float w = Mathf.Max(b.size.x, b.size.z);
        if (w > 0.01f) go.transform.localScale *= width / w;
    }

    private static bool TryBounds(GameObject go, out Bounds bounds)
    {
        bounds = default(Bounds); bool any = false;
        foreach (Renderer r in go.GetComponentsInChildren<Renderer>())
        { if (!any) { bounds = r.bounds; any = true; } else bounds.Encapsulate(r.bounds); }
        return any;
    }

    private static GameObject Place(GameObject prefab, Transform parent, Scene scene, Vector3 position, float yaw, float scale)
    {
        var go = (GameObject)PrefabUtility.InstantiatePrefab(prefab, scene);
        go.transform.SetParent(parent, true);
        go.transform.position = position;
        go.transform.rotation = Quaternion.Euler(0f, yaw, 0f) * go.transform.rotation;
        go.transform.localScale = go.transform.localScale * scale;
        return go;
    }

    private static void AddPointLight(Transform parent, Vector3 offset, Color colour, float range, float intensity)
    {
        var go = new GameObject("Light");
        go.transform.SetParent(parent, false);
        go.transform.localPosition = offset;
        Light l = go.AddComponent<Light>();
        l.type = LightType.Point; l.color = colour; l.range = range; l.intensity = intensity; l.shadows = LightShadows.None;
    }

    // ================================================================ helpers

    private static LevelSegmentZone Zone(Transform parent, string name, Vector3 centre, Vector3 size, string load, string mark)
    {
        var go = new GameObject(name);
        go.transform.SetParent(parent, false);
        go.transform.position = centre;
        var box = go.AddComponent<BoxCollider>();
        box.isTrigger = true; box.size = size;
        var zone = go.AddComponent<LevelSegmentZone>();
        zone.loadScene = load ?? ""; zone.markPlayerIn = mark ?? "";
        go.layer = LayerMask.NameToLayer("Ignore Raycast");
        return zone;
    }

    private static T Ensure<T>(GameObject go) where T : Component
    {
        T c = go.GetComponent<T>();
        return c != null ? c : go.AddComponent<T>();
    }

    private static GameObject Fresh(string name)
    {
        GameObject old = GameObject.Find(name);
        if (old != null) UnityEngine.Object.DestroyImmediate(old);
        return new GameObject(name);
    }

    private static TerrainLayer FindTerrainLayer(string name) => FindAsset<TerrainLayer>(name);

    private static T FindAsset<T>(string name) where T : UnityEngine.Object
    {
        foreach (string guid in AssetDatabase.FindAssets(name + " t:" + typeof(T).Name))
        {
            string path = AssetDatabase.GUIDToAssetPath(guid);
            if (Path.GetFileNameWithoutExtension(path) == name) return AssetDatabase.LoadAssetAtPath<T>(path);
        }
        return null;
    }

    private static void AddToBuild(string path)
    {
        var scenes = new List<EditorBuildSettingsScene>(EditorBuildSettings.scenes);
        scenes.RemoveAll(s => s.path == path);
        int menu = scenes.FindIndex(s => s.path == MenuScenePath);
        scenes.Insert(menu >= 0 ? menu + 1 : scenes.Count, new EditorBuildSettingsScene(path, true));
        if (!scenes.Exists(s => s.path == CaveScenePath)) scenes.Add(new EditorBuildSettingsScene(CaveScenePath, true));
        EditorBuildSettings.scenes = scenes.ToArray();
    }

    private static void PointLobbyAtStart(string path)
    {
        Scene menu = EditorSceneManager.OpenScene(MenuScenePath, OpenSceneMode.Additive);
        bool changed = false;
        foreach (GameObject root in menu.GetRootGameObjects())
            foreach (NetworkRoomManager room in root.GetComponentsInChildren<NetworkRoomManager>(true))
            {
                Undo.RecordObject(room, "Lobby starts in StartLvl");
                room.GameplayScene = path;
                EditorUtility.SetDirty(room);
                changed = true;
            }
        if (changed) EditorSceneManager.SaveScene(menu);
        else Debug.LogWarning("[Level Segments] No NetworkRoomManager found in the Menu scene; set its Gameplay Scene to StartLvl by hand.");
        EditorSceneManager.CloseScene(menu, true);
    }
}
#endif
