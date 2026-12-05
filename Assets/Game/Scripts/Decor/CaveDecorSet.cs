using System;
using UnityEngine;

/// <summary>
/// What the cave decorator may place, and where. Lives at Resources/Gobmine/CaveDecor.
/// Fill it with Gobmine > Level Segments > Build Cave Decor Set (finds the imported packs' prefabs),
/// then tweak in the Inspector.
/// </summary>
[CreateAssetMenu(fileName = "CaveDecor", menuName = "Gobmine/Cave Decor Set")]
public sealed class CaveDecorSet : ScriptableObject
{
    public const string ResourcePath = "Gobmine/CaveDecor";

    [Serializable]
    public sealed class Entry
    {
        public GameObject prefab;
        [Tooltip("Props with the same group are placed together in clusters (camp, dwelling, ruins).")]
        public string group = "camp";
        [Min(0f)] public float weight = 1f;
        [Tooltip("Only placed between these depths (metres below the surface).")]
        public float minDepth = 0f, maxDepth = 9999f;
        public Vector2 scaleRange = new Vector2(1f, 1f);
        [Tooltip("Free space needed above the floor, in metres.")]
        [Min(0.5f)] public float headroom = 2.2f;
        [Tooltip("Half-width of the flat floor needed under it, in metres.")]
        [Min(0.1f)] public float footprint = 0.6f;
        [Tooltip("Can start a cluster: more props from the same group are placed around it.")]
        public bool clusterCentre;
        [Tooltip("Adds a glowing point light (only the nearest few are real lights).")]
        public bool addLight;
        public Color lightColour = new Color(1f, 0.72f, 0.4f);
        [Min(0f)] public float lightRange = 7f;
        [Min(0f)] public float lightIntensity = 2.2f;
        public Vector3 lightOffset = new Vector3(0f, 1f, 0f);
    }

    public Entry[] entries = new Entry[0];

    [Header("Placement")]
    [Tooltip("The cave is split into cubes this size; each may get one prop (or a cluster).")]
    [Min(2f)] public float cellSize = 6f;
    [Tooltip("Chance that a cube with usable floor gets something.")]
    [Range(0f, 1f)] public float chance = 0.45f;
    [Tooltip("Chance that a cluster-centre prop brings friends.")]
    [Range(0f, 1f)] public float clusterChance = 0.6f;
    public Vector2Int clusterSize = new Vector2Int(2, 5);
    [Min(1f)] public float clusterRadius = 3.5f;
    [Tooltip("Props never go shallower than this (keeps the spawn room and the ramp clear).")]
    public float minimumDepth = 10f;

    [Header("Streaming and lights")]
    [Min(10f)] public float spawnRadius = 45f;
    [Min(12f)] public float despawnRadius = 60f;
    [Tooltip("Only this many decor lights nearest the player are real lights; the rest just glow.")]
    [Range(0, 32)] public int maxRealLights = 8;

    private static CaveDecorSet _current;
    public static CaveDecorSet Current => _current != null ? _current : (_current = Resources.Load<CaveDecorSet>(ResourcePath));
}
