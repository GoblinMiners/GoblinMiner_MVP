using Inventory;
using System;
using System.Collections.Generic;
using System.Text;
using Mirror;
using UnityEngine;
using UnityEngine.InputSystem;

/// <summary>
/// This player's own upgrades (tool tier, suits, air tank, boots) and the shop window.
///
/// Upgrades are per player, not shared: each player buys their own at the shop counter in
/// the spawn room, paying from their own bag. The server owns the upgrade flags and syncs
/// them to everyone (other players' gear can matter for effects). Upgrades last for the
/// session; there are no player accounts yet, so they are not saved per player.
/// </summary>
[DisallowMultipleComponent]
[RequireComponent(typeof(NetworkIdentity), typeof(PlayerInventory))]
public sealed class GobminePlayerEquipment : NetworkBehaviour
{
    [SyncVar(hook = nameof(OnGearChanged))] private int unlocked;
    [SyncVar(hook = nameof(OnGearChanged))] private int miningSpeedLevel;
    [SyncVar(hook = nameof(OnGearChanged))] private int miningPowerLevel;
    [SyncVar(hook = nameof(OnGearChanged))] private int miningSizeLevel;
    [SyncVar(hook = nameof(OnFreeShoppingChanged))] private bool freeShopping;
    private PlayerInventory _inventory;
    private bool _shopOpen;
    private string _message;
    private float _messageUntil, _nextServerMessage, _nextPurchase;
    private Vector2 _scroll;
    private int _openedFrame;

    private static bool _localShopOpen;
    /// <summary>Frame a local menu last closed. The key that closed it must not also reopen something.</summary>
    public static int LastMenuCloseFrame { get; private set; } = -10;
    /// <summary>Set by the inventory window while it is open.</summary>
    public static bool InventoryMenuOpen { get; set; }
    /// <summary>A menu that takes the mouse is open: the shop or the inventory. Stops looking and mining.</summary>
    public static bool LocalMenuOpen => _localShopOpen || InventoryMenuOpen;

    /// <summary>This player's upgrade flags (GobmineResearch bits).</summary>
    public int Unlocks => unlocked;
    public int ToolTier => GobmineExpeditionRules.ToolTier(unlocked);
    public bool Has(GobmineResearch bit) => GobmineExpeditionRules.Has(unlocked, bit);

    /// <summary>How many steps of a mining upgrade this player owns (0 = none).</summary>
    public int MiningLevel(ShopCatalog.MiningStat stat) =>
        stat == ShopCatalog.MiningStat.Speed ? miningSpeedLevel :
        stat == ShopCatalog.MiningStat.Power ? miningPowerLevel : miningSizeLevel;

    /// <summary>The current value of a mining upgrade line for this player (multiplier, or radius for Size).</summary>
    public float MiningValue(ShopCatalog.MiningStat stat, float fallback)
    {
        ShopCatalog catalog = ShopCatalog.Current;
        return catalog != null ? catalog.Line(stat).Value(MiningLevel(stat)) : fallback;
    }

    /// <summary>Dig radius for a size step, clamped to what this player owns.</summary>
    public float DigRadius(int sizeStep, float fallback)
    {
        ShopCatalog catalog = ShopCatalog.Current;
        if (catalog == null) return fallback;
        return catalog.miningSize.Value(Mathf.Clamp(sizeStep, 0, miningSizeLevel));
    }

    /// <summary>Resources path of the expedition settings, so the shop works without the cave loaded.</summary>
    public const string ShopRecipesResource = "Gobmine/ExpeditionSettings";
    private static GobmineExpeditionSettings _shopRecipesAsset;

    /// <summary>
    /// Where the shop's upgrade recipes come from: the cave's World when it's loaded, otherwise the
    /// same settings asset loaded from Resources. The shop stands outside in StartLvl, where the
    /// cave (and its World) is often closed, so it must not depend on the World.
    /// </summary>
    public static GobmineExpeditionSettings ShopRecipes
    {
        get
        {
            World world = World.Instance;
            if (world != null && world.ExpeditionEnabled) return world.ExpeditionProfile;
            if (_shopRecipesAsset == null) _shopRecipesAsset = Resources.Load<GobmineExpeditionSettings>(ShopRecipesResource);
            return _shopRecipesAsset;
        }
    }

    /// <summary>Debug shopping (free purchases) is only offered in the Editor and development builds.</summary>
    public static bool DebugShoppingAllowed => Application.isEditor || Debug.isDebugBuild;
    public bool FreeShopping => freeShopping && DebugShoppingAllowed;

    /// <summary>The upgrade flags of the player that owns this component, or the world's old shared ones.</summary>
    public static int UnlocksOf(Component player)
    {
        GobminePlayerEquipment gear = player != null ? player.GetComponent<GobminePlayerEquipment>() : null;
        if (gear != null) return gear.unlocked;
        World world = World.Instance;
        return world != null ? world.ExpeditionUnlocks : 0;
    }

    private void Awake() { _inventory = GetComponent<PlayerInventory>(); }

    public override void OnStartServer()
    {
        base.OnStartServer();
        // Worlds saved before upgrades were per player keep their shared unlocks as a starting point.
        World world = World.Instance;
        unlocked = world != null ? world.ExpeditionUnlocks : 0;
    }

    public override void OnStartLocalPlayer()
    {
        base.OnStartLocalPlayer();
        Local = this;
        if (_inventory != null) _inventory.Changed += RaiseShopChanged;   // Affordability depends on the bag.
        RaiseShopChanged();
    }

    public override void OnStopLocalPlayer()
    {
        SetShopOpen(false);
        if (_inventory != null) _inventory.Changed -= RaiseShopChanged;
        if (Local == this) Local = null;
        base.OnStopLocalPlayer();
    }
    private void OnDisable() { if (isLocalPlayer) SetShopOpen(false); }

    private void Update()
    {
        if (!isLocalPlayer || !_shopOpen) return;

        Keyboard keyboard = Keyboard.current;
        // On the host the shop opens in the same frame E was pressed; don't treat that press as "close".
        bool closeKey = Time.frameCount > _openedFrame && keyboard != null &&
            (keyboard.escapeKey.wasPressedThisFrame || keyboard.eKey.wasPressedThisFrame);
        if (closeKey || !ShopCounter.AnyInReach(transform.position)) SetShopOpen(false);
    }

    private void SetShopOpen(bool open)
    {
        if (_shopOpen == open) return;
        _shopOpen = open;
        _localShopOpen = open;
        if (open) _openedFrame = Time.frameCount;
        else LastMenuCloseFrame = Time.frameCount;
        Cursor.lockState = open ? CursorLockMode.None : CursorLockMode.Locked;
        Cursor.visible = open;
        ShopOpenChanged?.Invoke(open);
        RaiseShopChanged();
    }

    private void OnGearChanged(int oldValue, int newValue) { if (isLocalPlayer) RaiseShopChanged(); }
    private void OnFreeShoppingChanged(bool oldValue, bool newValue) { if (isLocalPlayer) RaiseShopChanged(); }
    private void RaiseShopChanged() { if (isLocalPlayer) ShopChanged?.Invoke(); }

    // ======================================================== public API for shop / HUD UI
    // Everything a uGUI (or UI Toolkit) shop screen or HUD needs. Use GobminePlayerEquipment.Local,
    // listen to the events, call GetShopEntries() to fill the list and Buy(entry) from a button.
    // The server still checks every purchase (reach, price, order), so the UI can't cheat.

    /// <summary>The local player's equipment, or null before the player has spawned.</summary>
    public static GobminePlayerEquipment Local { get; private set; }

    /// <summary>The local player's shop opened (true) or closed (false).</summary>
    public static event Action<bool> ShopOpenChanged;
    /// <summary>Something the shop shows changed: upgrades, bag contents, free shopping, open state. Refresh the list.</summary>
    public static event Action ShopChanged;
    /// <summary>A message for the local player ("Bought ...", "Not enough resources", "Bag full").</summary>
    public static event Action<string> MessageReceived;

    /// <summary>Set true when your own shop screen exists; the built-in debug window is then not drawn.</summary>
    public static bool UseCustomShopUI { get; set; }
    /// <summary>Set true when your own HUD shows depth, upgrades and messages; the built-in boxes are then not drawn.</summary>
    public static bool UseCustomHud { get; set; }

    public bool IsShopOpen => _shopOpen;
    public void CloseShop() { if (isLocalPlayer) SetShopOpen(false); }

    public enum ShopEntryKind { MiningUpgrade, Upgrade, Item }

    /// <summary>One row of the shop.</summary>
    public struct ShopEntry
    {
        public ShopEntryKind Kind;
        /// <summary>Mining: the stat (0 speed, 1 power, 2 size). Upgrade: recipe index. Item: offer index.</summary>
        public int Index;
        public string Label;           // "Mining speed 2/5", "Tier 1 tool - silver", "1 TestPotion"
        public string Detail;          // "x1.25 -> x1.5", "0.75 m -> 1 m", or empty
        public GobmineExpeditionSettings.Cost[] Costs;
        public string CostText;        // "15 Copper (have 3)" or "free"
        public bool Affordable;
        public bool Maxed;             // Mining line fully bought (shown, not buyable)
        public ItemSO Item;            // Item rows only, for the icon
    }

    /// <summary>
    /// Fills a list with what this player can buy right now: the three mining lines, the next step
    /// of each upgrade line, then items. Pass the same list each time to avoid garbage.
    /// </summary>
    public List<ShopEntry> GetShopEntries(List<ShopEntry> into = null)
    {
        into = into ?? new List<ShopEntry>();
        into.Clear();

        ShopCatalog catalog = ShopCatalog.Current;
        if (catalog != null)
        {
            for (int s = 0; s <= 2; s++)
            {
                var stat = (ShopCatalog.MiningStat)s;
                var line = catalog.Line(stat);
                if (line == null) continue;
                int level = MiningLevel(stat);
                bool size = stat == ShopCatalog.MiningStat.Size;
                string now = size ? $"{line.Value(level):0.##} m" : $"x{line.Value(level):0.##}";
                bool maxed = level >= line.MaxLevel;
                var costs = maxed ? null : line.steps[level].costs;
                into.Add(new ShopEntry
                {
                    Kind = ShopEntryKind.MiningUpgrade, Index = s, Maxed = maxed, Costs = costs,
                    Label = maxed ? line.label + " (max)" : $"{line.label} {level + 1}/{line.MaxLevel}",
                    Detail = maxed ? now : now + " -> " + (size ? $"{line.steps[level].value:0.##} m" : $"x{line.steps[level].value:0.##}"),
                    CostText = maxed ? "" : CostText(costs),
                    Affordable = !maxed && CanAfford(costs)
                });
            }
        }

        GobmineExpeditionSettings profile = ShopRecipes;
        if (profile != null && profile.recipes != null)
        {
            var recipes = profile.recipes;
            for (int i = 0; i < recipes.Length; i++)
            {
                var r = recipes[i];
                if (Has(r.unlock) || !Has(r.prerequisite)) continue;   // Only the next step of each line.
                into.Add(new ShopEntry
                {
                    Kind = ShopEntryKind.Upgrade, Index = i, Label = r.label, Detail = "",
                    Costs = r.costs, CostText = CostText(r.costs), Affordable = CanAfford(r.costs)
                });
            }
        }

        if (catalog != null)
        {
            for (int i = 0; i < catalog.items.Length; i++)
            {
                var offer = catalog.items[i];
                if (offer == null || offer.item == null || !Has(offer.requiresUpgrade)) continue;
                into.Add(new ShopEntry
                {
                    Kind = ShopEntryKind.Item, Index = i, Item = offer.item,
                    Label = offer.amount + " " + offer.item.itemName, Detail = offer.item.description,
                    Costs = offer.costs, CostText = CostText(offer.costs), Affordable = CanAfford(offer.costs)
                });
            }
        }
        return into;
    }

    /// <summary>Asks the server to buy a shop row. The answer arrives as a message and ShopChanged.</summary>
    public void Buy(ShopEntry entry)
    {
        if (!isLocalPlayer || entry.Maxed) return;
        switch (entry.Kind)
        {
            case ShopEntryKind.MiningUpgrade: CmdBuyMiningUpgrade(entry.Index); break;
            case ShopEntryKind.Upgrade: CmdBuyUpgrade(entry.Index); break;
            case ShopEntryKind.Item: CmdBuyItem(entry.Index); break;
        }
    }

    public void BuyMiningUpgrade(ShopCatalog.MiningStat stat) { if (isLocalPlayer) CmdBuyMiningUpgrade((int)stat); }
    public void BuyUpgrade(int recipeIndex) { if (isLocalPlayer) CmdBuyUpgrade(recipeIndex); }
    public void BuyItem(int offerIndex) { if (isLocalPlayer) CmdBuyItem(offerIndex); }

    /// <summary>Debug only: turn free shopping on or off (ignored outside the Editor and development builds).</summary>
    public void SetFreeShopping(bool on) { if (isLocalPlayer && DebugShoppingAllowed) CmdSetFreeShopping(on); }
    public bool FreeShoppingRequested => freeShopping;

    /// <summary>True if this player's bag holds every cost (always true with free shopping).</summary>
    public bool CanAfford(GobmineExpeditionSettings.Cost[] costs) => CanAffordLocally(costs);

    /// <summary>"15 Copper (have 3), 5 Silver (have 0)", or "free".</summary>
    public string CostText(GobmineExpeditionSettings.Cost[] costs)
    {
        var text = new StringBuilder();
        AppendCosts(text, costs);
        return text.ToString();
    }

    // ---------------------------------------------------------------- server

    /// <summary>Server: called when this player presses E on a shop counter.</summary>
    [Server]
    public void ServerOpenShop(ShopCounter counter)
    {
        if (counter == null || !counter.InReach(transform.position)) return;
        var health = GetComponent<GobminePlayerHealth>();
        if (health != null && health.IsDead) return;
        if (connectionToClient != null) TargetOpenShop(connectionToClient);
    }

    [Server]
    private bool ServerCanShop(out string message)
    {
        message = null;
        var health = GetComponent<GobminePlayerHealth>();
        if (health != null && health.IsDead) { message = "A living player is required."; return false; }
        if (!ShopCounter.AnyInReach(transform.position)) { message = "Walk back to the shop counter to buy."; return false; }
        if (Time.unscaledTime < _nextPurchase) return false;
        _nextPurchase = Time.unscaledTime + 0.25f;
        return true;
    }

    /// <summary>Server: takes the cost from the bag, or nothing when debug free shopping is on.</summary>
    [Server]
    private bool ServerPay(GobmineExpeditionSettings.Cost[] costs) => FreeShopping || _inventory.ServerTrySpend(costs);

    [Command]
    private void CmdSetFreeShopping(bool on)
    {
        if (!DebugShoppingAllowed) { ServerMessage("Free shopping is only for development builds."); return; }
        freeShopping = on;
        ServerMessage(on ? "Debug: everything in the shop is free." : "Debug: shop prices are back.");
    }

    [Command]
    private void CmdBuyMiningUpgrade(int statIndex)
    {
        if (!ServerCanShop(out string message)) { ServerMessage(message); return; }
        ShopCatalog catalog = ShopCatalog.Current;
        if (catalog == null || statIndex < 0 || statIndex > 2) return;

        var stat = (ShopCatalog.MiningStat)statIndex;
        var line = catalog.Line(stat);
        int level = MiningLevel(stat);
        if (line == null || level >= line.MaxLevel) { ServerMessage(line != null ? line.label + " is maxed out." : null); return; }
        var step = line.steps[level];
        if (!ServerPay(step.costs)) { ServerMessage("Not enough resources in your bag."); return; }

        if (stat == ShopCatalog.MiningStat.Speed) miningSpeedLevel = level + 1;
        else if (stat == ShopCatalog.MiningStat.Power) miningPowerLevel = level + 1;
        else miningSizeLevel = level + 1;
        ServerMessage("Bought " + line.label + " " + (level + 1) + ".");
    }

    [Command]
    private void CmdBuyUpgrade(int recipeIndex)
    {
        if (!ServerCanShop(out string message)) { ServerMessage(message); return; }
        GobmineExpeditionSettings profile = ShopRecipes;
        if (profile == null || profile.recipes == null) { ServerMessage("The shop has no upgrades set up."); return; }
        var recipes = profile.recipes;
        if (recipeIndex < 0 || recipeIndex >= recipes.Length) return;

        var recipe = recipes[recipeIndex];
        if (Has(recipe.unlock)) { ServerMessage("You already have " + recipe.label + "."); return; }
        if (!Has(recipe.prerequisite)) { ServerMessage("Buy the previous upgrade first."); return; }
        if (!ServerPay(recipe.costs)) { ServerMessage("Not enough resources in your bag."); return; }

        unlocked |= (int)recipe.unlock;
        ServerMessage("Bought " + recipe.label + ".");
    }

    [Command]
    private void CmdBuyItem(int offerIndex)
    {
        if (!ServerCanShop(out string message)) { ServerMessage(message); return; }
        ShopCatalog catalog = ShopCatalog.Current;
        if (catalog == null || offerIndex < 0 || offerIndex >= catalog.items.Length) return;

        var offer = catalog.items[offerIndex];
        if (offer == null || offer.item == null || offer.amount <= 0) return;
        if (!Has(offer.requiresUpgrade)) { ServerMessage("Buy the upgrade it needs first."); return; }
        if (!_inventory.Bag.HasRoomOrStackFor(offer.item) && !_inventory.Hotbar.HasRoomOrStackFor(offer.item))
        { ServerMessage("No room in your bag."); return; }
        if (!ServerPay(offer.costs)) { ServerMessage("Not enough resources in your bag."); return; }

        int leftover = _inventory.AddItem(offer.item, offer.amount);
        // Anything that did not fit is put on the ground in front of the buyer, never lost.
        if (leftover > 0)
        {
            if (World.Instance != null) World.Instance.ServerDropItem(_inventory, offer.item, leftover);
            else ServerMessage($"{leftover} {offer.item.itemName} didn't fit in your bag.");   // No cave world to drop it into.
        }
        ServerMessage("Bought " + offer.amount + " " + offer.item.itemName + ".");
    }

    /// <summary>Server, editor test tools only.</summary>
    [Server]
    public void ServerGrantForTesting(int mask)
    {
        unlocked |= mask & 511;
        ShopCatalog catalog = ShopCatalog.Current;
        if (catalog == null) return;
        miningSpeedLevel = catalog.miningSpeed.MaxLevel;
        miningPowerLevel = catalog.miningPower.MaxLevel;
        miningSizeLevel = catalog.miningSize.MaxLevel;
    }

    [Server]
    public void ServerMessage(string message)
    {
        if (string.IsNullOrEmpty(message) || Time.unscaledTime < _nextServerMessage || connectionToClient == null) return;
        _nextServerMessage = Time.unscaledTime + 0.5f;
        TargetMessage(connectionToClient, message);
    }

    [TargetRpc]
    private void TargetMessage(NetworkConnectionToClient target, string message)
    { _message = message; _messageUntil = Time.unscaledTime + 4f; MessageReceived?.Invoke(message); }

    [TargetRpc]
    private void TargetOpenShop(NetworkConnectionToClient target) => SetShopOpen(true);

    // ---------------------------------------------------------------- local UI

    private static string ItemName(int itemId)
    {
        ItemSO item = PlayerInventory.FindItem(itemId);
        return item != null ? item.itemName : "item " + itemId;
    }

    private void AppendCosts(StringBuilder text, GobmineExpeditionSettings.Cost[] costs)
    {
        if (costs == null || costs.Length == 0 || FreeShopping) { text.Append("free"); return; }
        for (int i = 0; i < costs.Length; i++)
        {
            if (i > 0) text.Append(", ");
            long have = _inventory.GetWholeQuantity(costs[i].itemId);
            text.Append(costs[i].amount).Append(' ').Append(ItemName(costs[i].itemId)).Append(" (have ").Append(have).Append(')');
        }
    }

    private bool CanAffordLocally(GobmineExpeditionSettings.Cost[] costs)
    {
        if (costs == null || FreeShopping) return true;
        foreach (var c in costs)
            if (_inventory.GetWholeQuantity(c.itemId) < c.amount) return false;
        return true;
    }

    private void OnGUI()
    {
        if (!isLocalPlayer) return;
        World world = World.Instance;
        bool inCave = world != null && world.ExpeditionEnabled;

        // The depth line only means something while the cave is loaded; the shop works either way.
        if (inCave && !UseCustomHud)
        GUI.Box(new Rect(12, Screen.height - 74, 640, 60),
            $"Depth {world.DepthAt(transform.position):0.0} m | Rock x{world.DepthHardnessMultiplier(transform.position):0.0} harder | Tool tier {ToolTier}\n" +
            $"Speed {MiningLevel(ShopCatalog.MiningStat.Speed)} | Power {MiningLevel(ShopCatalog.MiningStat.Power)} | Dig size {MiningLevel(ShopCatalog.MiningStat.Size)} | Shop: E at the counter");
        if (!UseCustomHud && Time.unscaledTime < _messageUntil) GUI.Box(new Rect(12, Screen.height - 116, 620, 38), _message);
        if (!_shopOpen || UseCustomShopUI) return;

        var settings = ShopRecipes;
        GUILayout.BeginArea(new Rect(20, 100, Mathf.Min(680, Screen.width - 40), Mathf.Min(620, Screen.height - 210)), GUI.skin.box);
        GUILayout.Label("SHOP - pay with what is in your bag. Upgrades are yours alone.");
        _scroll = GUILayout.BeginScrollView(_scroll);

        if (DebugShoppingAllowed)
        {
            bool wantFree = GUILayout.Toggle(freeShopping, " DEBUG: free shopping (Editor / development builds only)");
            if (wantFree != freeShopping) CmdSetFreeShopping(wantFree);
            GUILayout.Space(4);
        }

        ShopCatalog miningCatalog = ShopCatalog.Current;
        if (miningCatalog != null)
        {
            GUILayout.Label("MINING");
            for (int s = 0; s <= 2; s++)
            {
                var stat = (ShopCatalog.MiningStat)s;
                var line = miningCatalog.Line(stat);
                if (line == null) continue;
                int level = MiningLevel(stat);
                string now = stat == ShopCatalog.MiningStat.Size ? $"{line.Value(level):0.##} m" : $"x{line.Value(level):0.##}";
                if (level >= line.MaxLevel) { GUILayout.Label($"{line.label}: {now} (max)"); continue; }

                var step = line.steps[level];
                string next = stat == ShopCatalog.MiningStat.Size ? $"{step.value:0.##} m" : $"x{step.value:0.##}";
                var text = new StringBuilder($"{line.label} {level + 1}/{line.MaxLevel}: {now} -> {next}  -  ");
                AppendCosts(text, step.costs);
                GUI.enabled = CanAffordLocally(step.costs);
                if (GUILayout.Button(text.ToString())) CmdBuyMiningUpgrade(s);
                GUI.enabled = true;
            }
            GUILayout.Space(8);
        }

        GUILayout.Label("UPGRADES");
        var owned = new StringBuilder();
        for (int i = 0; settings != null && settings.recipes != null && i < settings.recipes.Length; i++)
        {
            var r = settings.recipes[i];
            if (Has(r.unlock)) { owned.Append(owned.Length > 0 ? ", " : "").Append(r.label); continue; }
            if (!Has(r.prerequisite)) continue;   // Only the next step in each line is for sale.

            var text = new StringBuilder(r.label).Append("  -  ");
            AppendCosts(text, r.costs);
            GUI.enabled = CanAffordLocally(r.costs);
            if (GUILayout.Button(text.ToString())) CmdBuyUpgrade(i);
            GUI.enabled = true;
        }
        GUILayout.Label("Owned: " + (owned.Length > 0 ? owned.ToString() : "nothing yet"));

        ShopCatalog catalog = ShopCatalog.Current;
        if (catalog != null && catalog.items.Length > 0)
        {
            GUILayout.Space(8);
            GUILayout.Label("ITEMS");
            for (int i = 0; i < catalog.items.Length; i++)
            {
                var offer = catalog.items[i];
                if (offer == null || offer.item == null || !Has(offer.requiresUpgrade)) continue;

                var text = new StringBuilder().Append(offer.amount).Append(' ').Append(offer.item.itemName).Append("  -  ");
                AppendCosts(text, offer.costs);
                GUI.enabled = CanAffordLocally(offer.costs);
                if (GUILayout.Button(text.ToString())) CmdBuyItem(i);
                GUI.enabled = true;
            }
        }

        GUILayout.EndScrollView();
        GUILayout.Label("E or Esc closes the shop.");
        GUILayout.EndArea();
    }
}
