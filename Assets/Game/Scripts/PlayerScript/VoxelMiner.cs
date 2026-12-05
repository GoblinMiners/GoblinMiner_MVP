using UnityEngine;
using Mirror;
#if ENABLE_INPUT_SYSTEM
using UnityEngine.InputSystem;
#endif

/// <summary>
/// Hold left mouse to dig at the crosshair. The hole is always centred on where you aim.
///
/// Scroll wheel picks the dig size, from the smallest up to the biggest size this player has
/// bought (Dig size upgrade). Mining speed and power upgrades make each player dig faster.
/// The client only sends its aim and the size step it picked; the server works out radius,
/// strength and swing rate from that player's own upgrades, so nothing can be faked.
/// </summary>
public class VoxelMiner : NetworkBehaviour
{
    [Header("Dependencies")]
    [SerializeField] private Transform cameraPivot;
    [SerializeField] private LayerMask terrainLayer=1;
    [Header("Mining Settings")]
    [SerializeField] private float reach=10f;
    [Tooltip("Only used if there is no shop catalogue (Resources/Shop/ShopCatalog). The catalogue's Dig size line sets the radius.")]
    [SerializeField] private float carveRadius=0.5f;
    [Tooltip("Digging strength per second before upgrades. Surface stone (hardness 1) clears a spot in roughly 6 / this seconds.")]
    [SerializeField] private float minePower=15f;
    [Tooltip("Seconds between swings before Mining speed upgrades.")]
    [SerializeField] private float mineRate=0.1f;
    [Tooltip("How far into the rock the dig centre sits, as a part of the radius, so the hole goes into the wall instead of half into the air.")]
    [SerializeField, Range(0f, 0.9f)] private float centreIntoRock=0.35f;

    private float _mineTimer;
    private int _sizeStep;
    private float _sizeShownUntil;
    private GobminePlayerEquipment _gear;
    private GUIStyle _sizeStyle;
    private Camera _viewCamera;

    [Header("Crosshair")]
    [SerializeField] private bool showCrosshair = true;
    [SerializeField, Min(2f)] private float crosshairSize = 9f;
    [SerializeField, Min(1f)] private float crosshairThickness = 2f;
    [SerializeField] private Color crosshairColor = new Color(1f, 1f, 1f, 0.9f);
    [Tooltip("Crosshair colour when nothing diggable is in reach.")]
    [SerializeField] private Color crosshairOutOfReachColor = new Color(1f, 1f, 1f, 0.35f);

    /// <summary>For a custom HUD: where the dig ray lands on screen (GUI coordinates, y down), and whether it hits something in reach.</summary>
    public Vector2 AimScreenPoint { get; private set; }
    public bool AimInReach { get; private set; }

    // For a custom HUD.
    /// <summary>Dig size picked with the scroll wheel (0 = smallest).</summary>
    public int DigSizeStep => _sizeStep;
    /// <summary>How many sizes this player can pick from (1 + Dig size upgrades owned).</summary>
    public int DigSizeCount => (Gear != null ? Gear.MiningLevel(ShopCatalog.MiningStat.Size) : 0) + 1;
    /// <summary>Radius in metres of the picked dig size.</summary>
    public float DigRadius => Gear != null ? Gear.DigRadius(_sizeStep, carveRadius) : carveRadius;

    private GobminePlayerEquipment Gear => _gear != null ? _gear : (_gear = GetComponent<GobminePlayerEquipment>());

    /// <summary>Seconds between swings for this player, including Mining speed upgrades.</summary>
    public float SwingInterval
    {
        get
        {
            float speed = Gear != null ? Mathf.Max(0.1f, Gear.MiningValue(ShopCatalog.MiningStat.Speed, 1f)) : 1f;
            return Mathf.Clamp(mineRate / speed, 0.03f, 2f);
        }
    }

    private void Update()
    {
        if(!isLocalPlayer)return;
        if (GobminePlayerEquipment.LocalMenuOpen) { _mineTimer=0; return; }
        UpdateSizeFromScroll();
        if(World.Instance==null || !World.Instance.CanMine || cameraPivot==null)return;
        bool held=false;
#if ENABLE_INPUT_SYSTEM
        held=Mouse.current!=null && Mouse.current.leftButton.isPressed;
#elif ENABLE_LEGACY_INPUT_MANAGER
        held=Input.GetMouseButton(0);
#endif
        if(!held){_mineTimer=0;return;}
        float interval=SwingInterval;_mineTimer+=Time.deltaTime;
        if(_mineTimer<interval)return;
        _mineTimer=Mathf.Min(_mineTimer-interval,interval);
        CmdMine(cameraPivot.forward,_sizeStep);
    }

    private void UpdateSizeFromScroll()
    {
        int owned = Gear != null ? Gear.MiningLevel(ShopCatalog.MiningStat.Size) : 0;
        float scroll = 0f;
#if ENABLE_INPUT_SYSTEM
        if (Mouse.current != null) scroll = Mouse.current.scroll.ReadValue().y;
#elif ENABLE_LEGACY_INPUT_MANAGER
        scroll = Input.mouseScrollDelta.y;
#endif
        int before = _sizeStep;
        if (scroll > 0.01f) _sizeStep++;
        else if (scroll < -0.01f) _sizeStep--;
        _sizeStep = Mathf.Clamp(_sizeStep, 0, owned);
        if (_sizeStep != before || scroll != 0f) _sizeShownUntil = Time.unscaledTime + 1.5f;
    }

    [Command]
    private void CmdMine(Vector3 direction,int sizeStep)
    {
        GobminePlayerEquipment gear = Gear;
        float radius = gear != null ? gear.DigRadius(sizeStep, carveRadius) : carveRadius;
        float power = gear != null ? Mathf.Max(0.1f, gear.MiningValue(ShopCatalog.MiningStat.Power, 1f)) : 1f;
        // Strength per swing is fixed by the starting swing rate, so Speed upgrades really add swings.
        float amount = minePower * Mathf.Clamp(mineRate, 0.03f, 2f) * power;
        MiningServerValidation.TryMineWith(this,cameraPivot,direction,reach,radius,amount,SwingInterval,terrainLayer,centreIntoRock);
    }

    private Camera ViewCamera
    {
        get
        {
            if (_viewCamera != null && _viewCamera.isActiveAndEnabled) return _viewCamera;
            _viewCamera = GetComponentInChildren<Camera>();
            if (_viewCamera == null || !_viewCamera.isActiveAndEnabled) _viewCamera = Camera.main;
            return _viewCamera;
        }
    }

    /// <summary>
    /// The dig ray starts at the camera pivot, which is not always exactly where the camera
    /// is. Put the crosshair where that ray actually lands, so what you aim at is what you dig.
    /// </summary>
    private void UpdateAim()
    {
        AimScreenPoint = new Vector2(Screen.width * 0.5f, Screen.height * 0.5f);
        AimInReach = false;
        Camera cam = ViewCamera;
        if (cam == null || cameraPivot == null) return;

        float range = reach;
        World world = World.Instance;
        int mask = terrainLayer.value;
        if (world != null) { range = Mathf.Min(reach, world.maxMineReach); mask |= 1 << world.terrainLayer; }

        Vector3 aimPoint;
        RaycastHit hit;
        if (Physics.Raycast(cameraPivot.position, cameraPivot.forward, out hit, range, mask, QueryTriggerInteraction.Ignore) &&
            !hit.collider.transform.IsChildOf(transform))
        {
            aimPoint = hit.point;
            AimInReach = hit.collider.GetComponentInParent<Chunk>() != null || hit.collider.GetComponentInParent<MineableOreChunk>() != null;
        }
        else aimPoint = cameraPivot.position + cameraPivot.forward * range;

        Vector3 screen = cam.WorldToScreenPoint(aimPoint);
        if (screen.z > 0f) AimScreenPoint = new Vector2(screen.x, Screen.height - screen.y);
    }

    private void DrawCrosshair()
    {
        Vector2 c = AimScreenPoint;
        float s = crosshairSize, t = crosshairThickness, gap = 3f;
        Color old = GUI.color;
        Texture tex = Texture2D.whiteTexture;
        // Dark outline first so it reads on bright and dark rock alike.
        GUI.color = new Color(0f, 0f, 0f, 0.6f);
        DrawCross(tex, c, s + 1f, t + 2f, gap - 1f);
        GUI.color = AimInReach ? crosshairColor : crosshairOutOfReachColor;
        DrawCross(tex, c, s, t, gap);
        GUI.color = old;
    }

    private static void DrawCross(Texture tex, Vector2 c, float s, float t, float gap)
    {
        GUI.DrawTexture(new Rect(c.x - gap - s, c.y - t * 0.5f, s, t), tex);
        GUI.DrawTexture(new Rect(c.x + gap, c.y - t * 0.5f, s, t), tex);
        GUI.DrawTexture(new Rect(c.x - t * 0.5f, c.y - gap - s, t, s), tex);
        GUI.DrawTexture(new Rect(c.x - t * 0.5f, c.y + gap, t, s), tex);
    }

    private void OnGUI()
    {
        if (!isLocalPlayer || GobminePlayerEquipment.LocalMenuOpen) return;
        if (Event.current.type == EventType.Repaint) UpdateAim();
        if (GobminePlayerEquipment.UseCustomHud) return;
        if (showCrosshair && Event.current.type == EventType.Repaint) DrawCrosshair();
        int owned = Gear != null ? Gear.MiningLevel(ShopCatalog.MiningStat.Size) : 0;
        if (owned <= 0 && Time.unscaledTime > _sizeShownUntil) return;   // Nothing to pick yet.

        if (_sizeStyle == null)
        {
            _sizeStyle = new GUIStyle(GUI.skin.label) { alignment = TextAnchor.MiddleCenter, fontSize = 14 };
            _sizeStyle.normal.textColor = new Color(1f, 1f, 1f, 0.85f);
        }
        float radius = Gear != null ? Gear.DigRadius(_sizeStep, carveRadius) : carveRadius;
        string text = owned > 0
            ? $"Dig size {_sizeStep + 1}/{owned + 1}  ({radius * 2f:0.##} m)  - scroll to change"
            : "Dig size upgrades are in the shop";
        GUI.Label(new Rect(AimScreenPoint.x - 200f, AimScreenPoint.y + 18f, 400f, 22f), text, _sizeStyle);
    }
}
