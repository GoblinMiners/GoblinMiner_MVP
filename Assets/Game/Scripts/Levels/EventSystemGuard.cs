using System.Collections.Generic;
using UnityEngine;
using UnityEngine.EventSystems;

/// <summary>
/// Each level has its own EventSystem (the inventory UI needs one). With two levels open only one
/// may run; when its level closes, the next one takes over. Put it on each level's EventSystem.
/// </summary>
[RequireComponent(typeof(EventSystem))]
public class EventSystemGuard : MonoBehaviour
{
    private EventSystem _system;
    private static readonly List<EventSystemGuard> all = new List<EventSystemGuard>();

    private void Awake() { _system = GetComponent<EventSystem>(); }
    private void OnEnable() { if (!all.Contains(this)) all.Add(this); Refresh(); }
    private void OnDestroy() { all.Remove(this); Refresh(); }

    private static void Refresh()
    {
        all.RemoveAll(g => g == null);
        for (int i = 0; i < all.Count; i++)
            if (all[i]._system != null) all[i]._system.enabled = i == 0;
    }
}
