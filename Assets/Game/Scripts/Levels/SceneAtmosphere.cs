using System.Collections.Generic;
using Mirror;
using UnityEngine;
using UnityEngine.Rendering;

/// <summary>
/// Sky, ambient light and fog for one level. Unity only uses the ACTIVE scene's lighting settings,
/// and the cave becomes the active scene once it loads, so without this the outdoor level would get
/// the cave's sky. Each frame the local player's position picks: above the top of the rock = the
/// outdoor atmosphere, below = the cave atmosphere (whichever of those levels is open).
/// The values are copied from each scene's Lighting settings by Gobmine > Level Segments menu items.
/// </summary>
public class SceneAtmosphere : MonoBehaviour
{
    [Tooltip("This is the outdoor level's atmosphere (used above the top of the rock).")]
    public bool outdoor;
    public Material skybox;
    public AmbientMode ambientMode = AmbientMode.Skybox;
    public Color ambientSkyColor = new Color(0.5f, 0.6f, 0.7f);
    public Color ambientEquatorColor = new Color(0.4f, 0.4f, 0.4f);
    public Color ambientGroundColor = new Color(0.2f, 0.2f, 0.2f);
    [Min(0f)] public float ambientIntensity = 1f;
    public bool fog;
    public Color fogColor = new Color(0.5f, 0.55f, 0.6f);
    public FogMode fogMode = FogMode.ExponentialSquared;
    [Min(0f)] public float fogDensity = 0.01f;
    public float fogStart = 20f, fogEnd = 150f;

    private static readonly List<SceneAtmosphere> all = new List<SceneAtmosphere>();
    private static SceneAtmosphere _applied;
    private static int _lastFrame = -1;

    private void OnEnable() { if (!all.Contains(this)) all.Add(this); }
    private void OnDisable() { all.Remove(this); if (_applied == this) _applied = null; }

    /// <summary>Copy the current RenderSettings into this component (editor tooling).</summary>
    public void CaptureFromRenderSettings()
    {
        skybox = RenderSettings.skybox;
        ambientMode = RenderSettings.ambientMode;
        ambientSkyColor = RenderSettings.ambientSkyColor;
        ambientEquatorColor = RenderSettings.ambientEquatorColor;
        ambientGroundColor = RenderSettings.ambientGroundColor;
        ambientIntensity = RenderSettings.ambientIntensity;
        fog = RenderSettings.fog; fogColor = RenderSettings.fogColor; fogMode = RenderSettings.fogMode;
        fogDensity = RenderSettings.fogDensity; fogStart = RenderSettings.fogStartDistance; fogEnd = RenderSettings.fogEndDistance;
    }

    private void LateUpdate()
    {
        if (_lastFrame == Time.frameCount) return;   // One atmosphere picks for everyone.
        _lastFrame = Time.frameCount;

        Transform viewer = NetworkClient.localPlayer != null ? NetworkClient.localPlayer.transform
            : Camera.main != null ? Camera.main.transform : null;
        if (viewer == null) return;
        World world = World.Instance;
        bool wantOutdoor = world == null || viewer.position.y >= world.TopOfRockY - 1f;

        SceneAtmosphere pick = null;
        foreach (SceneAtmosphere a in all)
            if (a != null && a.outdoor == wantOutdoor) { pick = a; break; }
        if (pick == null) foreach (SceneAtmosphere a in all) if (a != null) { pick = a; break; }
        if (pick == null || pick == _applied) return;
        pick.Apply();
    }

    private void Apply()
    {
        _applied = this;
        RenderSettings.skybox = skybox;
        RenderSettings.ambientMode = ambientMode;
        RenderSettings.ambientSkyColor = ambientSkyColor;
        RenderSettings.ambientEquatorColor = ambientEquatorColor;
        RenderSettings.ambientGroundColor = ambientGroundColor;
        RenderSettings.ambientIntensity = ambientIntensity;
        RenderSettings.fog = fog; RenderSettings.fogColor = fogColor; RenderSettings.fogMode = fogMode;
        RenderSettings.fogDensity = fogDensity; RenderSettings.fogStartDistance = fogStart; RenderSettings.fogEndDistance = fogEnd;
        DynamicGI.UpdateEnvironment();
    }
}
