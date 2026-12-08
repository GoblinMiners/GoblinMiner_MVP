using UnityEngine;

/// <summary>
/// On every cave decoration: checks now and then that there is still rock under it. When the floor
/// has been dug away it falls (and disappears a little later) instead of floating in the air.
/// </summary>
public class CaveDecorProp : MonoBehaviour
{
    [Min(0.2f)] public float checkInterval = 0.75f;
    [Min(1f)] public float lifetimeAfterFalling = 12f;

    private float _nextCheck;
    private bool _falling;

    private void Start() { _nextCheck = Time.time + Random.Range(0f, checkInterval); }

    private void Update()
    {
        if (_falling || Time.time < _nextCheck) return;
        _nextCheck = Time.time + checkInterval;
        World world = World.Instance;
        if (world == null || !world.IsReady) return;
        if (world.SampleFluidTerrainDensity(transform.position + Vector3.down * 0.3f) >= 0f) Fall();
    }

    private void Fall()
    {
        _falling = true;
        foreach (MeshCollider mesh in GetComponentsInChildren<MeshCollider>()) mesh.convex = true;   // Moving bodies need convex shapes.
        var body = GetComponent<Rigidbody>();
        if (body == null) body = gameObject.AddComponent<Rigidbody>();
        body.isKinematic = false;
        body.mass = 40f;
        body.interpolation = RigidbodyInterpolation.Interpolate;
        Destroy(gameObject, lifetimeAfterFalling);
    }
}
