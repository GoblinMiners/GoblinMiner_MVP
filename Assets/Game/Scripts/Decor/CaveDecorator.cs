using System.Collections.Generic;
using Mirror;
using UnityEngine;
using UnityEngine.SceneManagement;

/// <summary>
/// Places ruins, lamps, old mining gear and other props on cave floors around the local player.
///
/// - The same for every player: each cube of the cave is decided by the world seed and the cube's
///   position, so nothing goes over the network and everyone sees the same layout.
/// - Depth bands come from the decor set (camp near the first caverns, dwellings deeper, ruins deepest).
/// - Props stream in and out with distance. Only the nearest few lamps are real lights.
/// - Props are on the Ignore Raycast layer, so mining and E-interaction see through them.
/// Put one in the cave scene (DemoLvl). Visual only: the server doesn't need it.
/// </summary>
public class CaveDecorator : MonoBehaviour
{
    [Tooltip("Leave empty to use Resources/Gobmine/CaveDecor.")]
    [SerializeField] private CaveDecorSet decorSet;
    [Min(0.05f)] [SerializeField] private float updateInterval = 0.25f;
    [Tooltip("Cubes checked per update, so a fresh area fills in over a few frames instead of in one hitch.")]
    [Min(1)] [SerializeField] private int cellsPerUpdate = 24;

    private readonly Dictionary<Vector3Int, List<GameObject>> _cells = new Dictionary<Vector3Int, List<GameObject>>();
    private readonly List<Light> _lights = new List<Light>();
    private readonly List<Vector3Int> _drop = new List<Vector3Int>();
    private readonly List<Vector3Int> _todo = new List<Vector3Int>();
    private float _nextUpdate, _nextLightSort;
    private int _seed = int.MinValue;
    private int _ignoreRaycastLayer;

    private CaveDecorSet Set => decorSet != null ? decorSet : CaveDecorSet.Current;

    private void Awake() { _ignoreRaycastLayer = LayerMask.NameToLayer("Ignore Raycast"); }

    private void OnDestroy() { ClearAll(); }

    private void Update()
    {
        if (Time.unscaledTime < _nextUpdate) return;
        _nextUpdate = Time.unscaledTime + updateInterval;

        World world = World.Instance;
        CaveDecorSet set = Set;
        Transform viewer = NetworkClient.localPlayer != null ? NetworkClient.localPlayer.transform : null;
        if (world == null || !world.IsReady || set == null || set.entries == null || set.entries.Length == 0 || viewer == null) return;
        if (_seed != world.seed) { ClearAll(); _seed = world.seed; }

        Vector3 centre = viewer.position;
        float size = set.cellSize;

        // Forget far cubes (they come back identical when you return).
        _drop.Clear();
        foreach (var pair in _cells)
            if (((Vector3)pair.Key * size + Vector3.one * size * 0.5f - centre).sqrMagnitude > set.despawnRadius * set.despawnRadius)
                _drop.Add(pair.Key);
        foreach (Vector3Int key in _drop)
        {
            foreach (GameObject go in _cells[key]) if (go != null) Destroy(go);
            _cells.Remove(key);
        }

        // Fill near cubes, closest first, a few per update.
        _todo.Clear();
        int r = Mathf.CeilToInt(set.spawnRadius / size);
        Vector3Int c = Vector3Int.FloorToInt(centre / size);
        for (int x = -r; x <= r; x++)
        for (int y = -r; y <= r; y++)
        for (int z = -r; z <= r; z++)
        {
            Vector3Int cell = new Vector3Int(c.x + x, c.y + y, c.z + z);
            if (_cells.ContainsKey(cell)) continue;
            if (((Vector3)cell * size + Vector3.one * size * 0.5f - centre).sqrMagnitude > set.spawnRadius * set.spawnRadius) continue;
            _todo.Add(cell);
        }
        _todo.Sort((a, b) => ((Vector3)a * size - centre).sqrMagnitude.CompareTo(((Vector3)b * size - centre).sqrMagnitude));
        for (int i = 0; i < _todo.Count && i < cellsPerUpdate; i++) _cells[_todo[i]] = Decorate(world, set, _todo[i]);

        if (Time.unscaledTime >= _nextLightSort) { _nextLightSort = Time.unscaledTime + 0.5f; SortLights(set, centre); }
    }

    private List<GameObject> Decorate(World world, CaveDecorSet set, Vector3Int cell)
    {
        var made = new List<GameObject>();
        var rng = new System.Random(Hash(_seed, cell));
        if (rng.NextDouble() > set.chance) return made;

        Vector3 origin = (Vector3)cell * set.cellSize;
        Vector3 point = origin + new Vector3((float)rng.NextDouble(), (float)rng.NextDouble(), (float)rng.NextDouble()) * set.cellSize;
        Vector3 floor;
        if (!FindFloor(world, set, point, set.cellSize + 2f, out floor)) return made;
        float depth = world.DepthAt(floor);
        if (depth < set.minimumDepth) return made;

        CaveDecorSet.Entry main = Pick(set, rng, depth, null);
        if (main == null || !Fits(world, main, floor)) return made;
        made.Add(Spawn(world, set, main, floor, rng));

        if (main.clusterCentre && rng.NextDouble() < set.clusterChance)
        {
            int extra = rng.Next(set.clusterSize.x, set.clusterSize.y + 1);
            for (int i = 0; i < extra; i++)
            {
                float angle = (float)rng.NextDouble() * Mathf.PI * 2f;
                float dist = 1.2f + (float)rng.NextDouble() * (set.clusterRadius - 1.2f);
                Vector3 around = floor + new Vector3(Mathf.Cos(angle) * dist, 1.5f, Mathf.Sin(angle) * dist);
                Vector3 f;
                if (!FindFloor(world, set, around, 4f, out f)) continue;
                CaveDecorSet.Entry e = Pick(set, rng, depth, main.group);
                if (e != null && Fits(world, e, f)) made.Add(Spawn(world, set, e, f, rng));
            }
        }
        return made;
    }

    private static CaveDecorSet.Entry Pick(CaveDecorSet set, System.Random rng, float depth, string group)
    {
        float total = 0f;
        foreach (CaveDecorSet.Entry e in set.entries)
            if (Usable(e, depth, group)) total += e.weight;
        if (total <= 0f) return null;
        float roll = (float)rng.NextDouble() * total;
        foreach (CaveDecorSet.Entry e in set.entries)
        {
            if (!Usable(e, depth, group)) continue;
            roll -= e.weight;
            if (roll <= 0f) return e;
        }
        return null;
    }

    private static bool Usable(CaveDecorSet.Entry e, float depth, string group) =>
        e != null && e.prefab != null && e.weight > 0f && depth >= e.minDepth && depth <= e.maxDepth &&
        (group == null || e.group == group);

    /// <summary>Walk down from a point in the air to the first rock below it.</summary>
    private static bool FindFloor(World world, CaveDecorSet set, Vector3 start, float maxDrop, out Vector3 floor)
    {
        floor = start;
        if (start.y >= world.TopOfRockY - 1f) return false;
        if (world.SampleFluidTerrainDensity(start) < 0f) return false;   // Started inside rock.
        const float step = 0.25f;
        for (float d = 0f; d <= maxDrop; d += step)
        {
            Vector3 p = start + Vector3.down * d;
            if (world.SampleFluidTerrainDensity(p) < 0f)
            {
                floor = p + Vector3.up * step * 0.5f;
                return !InKeepClearArea(world, floor);
            }
        }
        return false;
    }

    /// <summary>Enough flat floor and headroom for this prop.</summary>
    private static bool Fits(World world, CaveDecorSet.Entry e, Vector3 floor)
    {
        if (world.SampleFluidTerrainDensity(floor + Vector3.up * e.headroom) < 0f) return false;
        float f = e.footprint;
        Vector3[] corners = { new Vector3(f, 0, f), new Vector3(-f, 0, f), new Vector3(f, 0, -f), new Vector3(-f, 0, -f) };
        foreach (Vector3 o in corners)
        {
            if (world.SampleFluidTerrainDensity(floor + o + Vector3.down * 0.35f) >= 0f) return false;   // Overhangs an edge.
            if (world.SampleFluidTerrainDensity(floor + o + Vector3.up * 0.35f) < 0f) return false;     // Wall or slope in the way.
        }
        return world.FluidAt(floor + Vector3.up * 0.3f) == GobmineFluidKind.None;
    }

    private static bool InKeepClearArea(World world, Vector3 p)
    {
        // The spawn room (and a margin) and the entrance ramp stay clear.
        if (Mathf.Abs(p.x) < 14f && Mathf.Abs(p.z) < 14f && p.y > -6f && p.y < 10f) return true;
        if (world.entranceTunnel)
        {
            Vector3 a = world.entranceInside, b = world.entranceOutside, ab = b - a;
            float t = Mathf.Clamp01(Vector3.Dot(p - a, ab) / ab.sqrMagnitude);
            if ((p - (a + ab * t)).sqrMagnitude < (world.entranceRadius + 2.5f) * (world.entranceRadius + 2.5f)) return true;
        }
        return false;
    }

    private GameObject Spawn(World world, CaveDecorSet set, CaveDecorSet.Entry e, Vector3 floor, System.Random rng)
    {
        float yaw = (float)rng.NextDouble() * 360f;
        float scale = Mathf.Lerp(e.scaleRange.x, e.scaleRange.y, (float)rng.NextDouble());
        GameObject go = Instantiate(e.prefab, floor + Vector3.down * 0.05f, Quaternion.Euler(0f, yaw, 0f));
        if (go.scene != gameObject.scene) SceneManager.MoveGameObjectToScene(go, gameObject.scene);
        go.transform.localScale = Vector3.Scale(go.transform.localScale, Vector3.one * scale);
        go.name = e.prefab.name + " (cave decor)";
        if (_ignoreRaycastLayer >= 0) SetLayer(go.transform, _ignoreRaycastLayer);

        // Something to stand against and to fall with when the floor is dug away.
        if (go.GetComponentInChildren<Collider>() == null)
        {
            Bounds b;
            if (TryRendererBounds(go, out b))
            {
                var box = go.AddComponent<BoxCollider>();
                box.center = go.transform.InverseTransformPoint(b.center);
                Vector3 s = go.transform.lossyScale;
                box.size = new Vector3(b.size.x / Mathf.Max(0.0001f, s.x), b.size.y / Mathf.Max(0.0001f, s.y), b.size.z / Mathf.Max(0.0001f, s.z));
            }
        }
        go.AddComponent<CaveDecorProp>();

        foreach (Light l in go.GetComponentsInChildren<Light>(true)) _lights.Add(l);
        if (e.addLight)
        {
            var lightGo = new GameObject("Decor light");
            lightGo.transform.SetParent(go.transform, false);
            lightGo.transform.localPosition = e.lightOffset;
            Light l = lightGo.AddComponent<Light>();
            l.type = LightType.Point; l.color = e.lightColour; l.range = e.lightRange; l.intensity = e.lightIntensity;
            l.shadows = LightShadows.None;
            l.enabled = false;   // The light budget turns on the nearest few.
            _lights.Add(l);
        }
        return go;
    }

    private void SortLights(CaveDecorSet set, Vector3 centre)
    {
        _lights.RemoveAll(l => l == null);
        _lights.Sort((a, b) => (a.transform.position - centre).sqrMagnitude.CompareTo((b.transform.position - centre).sqrMagnitude));
        for (int i = 0; i < _lights.Count; i++) _lights[i].enabled = i < set.maxRealLights;
    }

    private void ClearAll()
    {
        foreach (var list in _cells.Values) foreach (GameObject go in list) if (go != null) Destroy(go);
        _cells.Clear(); _lights.Clear();
    }

    private static bool TryRendererBounds(GameObject go, out Bounds bounds)
    {
        bounds = default(Bounds);
        bool any = false;
        foreach (Renderer r in go.GetComponentsInChildren<Renderer>())
        {
            if (r is ParticleSystemRenderer) continue;
            if (!any) { bounds = r.bounds; any = true; } else bounds.Encapsulate(r.bounds);
        }
        return any;
    }

    private static void SetLayer(Transform t, int layer)
    {
        t.gameObject.layer = layer;
        for (int i = 0; i < t.childCount; i++) SetLayer(t.GetChild(i), layer);
    }

    private static int Hash(int seed, Vector3Int c)
    {
        unchecked
        {
            int h = seed * 486187739;
            h = (h ^ c.x) * 16777619 + 73856093;
            h = (h ^ c.y) * 16777619 + 19349663;
            h = (h ^ c.z) * 16777619 + 83492791;
            return h;
        }
    }
}
