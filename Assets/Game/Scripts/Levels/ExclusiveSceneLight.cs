using System.Collections.Generic;
using UnityEngine;

/// <summary>
/// When two levels are open at once, each brings its own sun. Only the one with the highest
/// priority stays on; the others switch back on when it goes away (its scene closes).
/// Put it on each level's Directional Light: StartLvl priority 10, DemoLvl priority 0.
/// </summary>
[RequireComponent(typeof(Light))]
public class ExclusiveSceneLight : MonoBehaviour
{
    public int priority;

    private Light _light;
    private static readonly List<ExclusiveSceneLight> all = new List<ExclusiveSceneLight>();

    private void Awake() { _light = GetComponent<Light>(); }
    private void OnEnable() { if (!all.Contains(this)) all.Add(this); Refresh(); }
    private void OnDisable() { all.Remove(this); if (_light != null) _light.enabled = true; Refresh(); }

    private static void Refresh()
    {
        all.RemoveAll(l => l == null);
        ExclusiveSceneLight best = null;
        foreach (ExclusiveSceneLight l in all)
            if (best == null || l.priority > best.priority) best = l;
        foreach (ExclusiveSceneLight l in all)
            if (l._light != null) l._light.enabled = l == best;
    }
}
