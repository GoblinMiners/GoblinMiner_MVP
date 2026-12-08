using System.Collections.Generic;
using UnityEngine;

/// <summary>
/// A box in a level that does something when a player walks into it (server only):
///   - Load Scene: makes sure that scene is loaded for everyone (e.g. the cave, near the cave mouth).
///   - Mark Player In: records that this player is now in that scene. A scene is closed only when
///     every player has been marked into a different scene, so nobody ever has their level unloaded
///     under them.
/// Put "load" zones a little before the doorway and "mark" zones a little past it, so walking either
/// way loads the next level before you get there and only closes the old one once you are through.
///
/// Uses the BoxCollider's box (set as a trigger, so it never blocks anything). Players are checked by
/// position on the server, which works for remote players whose movement arrives over the network.
/// </summary>
[RequireComponent(typeof(BoxCollider))]
public class LevelSegmentZone : MonoBehaviour
{
    [Tooltip("Scene to load for everyone when a player enters. Scene name as in Build Settings, e.g. DemoLvl. Leave empty for none.")]
    public string loadScene;
    [Tooltip("Scene this player counts as being in after entering. Leave empty for none.")]
    public string markPlayerIn;
    [SerializeField] private Color gizmoColour = new Color(0.2f, 0.8f, 1f, 0.25f);

    private BoxCollider _box;
    private static readonly List<LevelSegmentZone> all = new List<LevelSegmentZone>();
    public static IReadOnlyList<LevelSegmentZone> All => all;

    private void Awake()
    {
        _box = GetComponent<BoxCollider>();
        _box.isTrigger = true;
    }

    private void OnEnable() { if (!all.Contains(this)) all.Add(this); }
    private void OnDisable() { all.Remove(this); }

    /// <summary>True if the point is inside this zone's box (rotation and scale respected).</summary>
    public bool Contains(Vector3 worldPoint)
    {
        if (_box == null) _box = GetComponent<BoxCollider>();
        Vector3 local = transform.InverseTransformPoint(worldPoint) - _box.center;
        Vector3 half = _box.size * 0.5f;
        return Mathf.Abs(local.x) <= half.x && Mathf.Abs(local.y) <= half.y && Mathf.Abs(local.z) <= half.z;
    }

    private void OnDrawGizmos()
    {
        BoxCollider box = GetComponent<BoxCollider>();
        if (box == null) return;
        Gizmos.matrix = transform.localToWorldMatrix;
        Gizmos.color = gizmoColour;
        Gizmos.DrawCube(box.center, box.size);
        Gizmos.color = new Color(gizmoColour.r, gizmoColour.g, gizmoColour.b, 1f);
        Gizmos.DrawWireCube(box.center, box.size);
    }
}
