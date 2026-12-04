using System;
using UnityEngine;

/// <summary>
/// The items the shop sells. Upgrades (tool tiers, suits, air tank, boots) come from the
/// expedition settings' recipes; this list is for items that go into the buyer's bag.
/// Kept at Resources/Shop/ShopCatalog so the server and every client read the same list.
/// </summary>
[CreateAssetMenu(fileName = "ShopCatalog", menuName = "Goblin Miner/Shop Catalog")]
public sealed class ShopCatalog : ScriptableObject
{
    public const string ResourcePath = "Shop/ShopCatalog";

    [Serializable]
    public sealed class ItemOffer
    {
        [Tooltip("What the buyer gets.")]
        public ItemSO item;
        [Tooltip("How many of the item one purchase gives.")]
        [Min(1)] public int amount = 1;
        [Tooltip("What it costs, by item ID (ores are 1-6).")]
        public GobmineExpeditionSettings.Cost[] costs = new GobmineExpeditionSettings.Cost[0];
        [Tooltip("Optional. Only offered once the buyer has this upgrade, so offers can follow a progression.")]
        public GobmineResearch requiresUpgrade = GobmineResearch.None;
    }

    public ItemOffer[] items = new ItemOffer[0];

    public enum MiningStat { Speed = 0, Power = 1, Size = 2 }

    [Serializable]
    public sealed class MiningUpgradeStep
    {
        [Tooltip("Speed and Power: how many times the starting value. Size: dig radius in metres.")]
        [Min(0.01f)] public float value = 1f;
        public GobmineExpeditionSettings.Cost[] costs = new GobmineExpeditionSettings.Cost[0];
    }

    [Serializable]
    public sealed class MiningUpgradeLine
    {
        public string label = "Mining";
        [Tooltip("Value before any upgrade is bought.")]
        [Min(0.01f)] public float baseValue = 1f;
        [Tooltip("Bought one at a time, in order.")]
        public MiningUpgradeStep[] steps = new MiningUpgradeStep[0];

        public int MaxLevel => steps != null ? steps.Length : 0;
        public float Value(int level)
        {
            if (level <= 0 || steps == null || steps.Length == 0) return baseValue;
            return steps[Mathf.Min(level, steps.Length) - 1].value;
        }
    }

    [Header("Mining upgrades (each player buys their own)")]
    [Tooltip("How often you swing. Values are multipliers of the starting swing rate.")]
    public MiningUpgradeLine miningSpeed = new MiningUpgradeLine
    {
        label = "Mining speed", baseValue = 1f,
        steps = new[]
        {
            Step(1.25f, 2, 15), Step(1.5f, 2, 30), Step(1.8f, 3, 15), Step(2.15f, 4, 12), Step(2.6f, 5, 8)
        }
    };
    [Tooltip("How much each swing digs. Values are multipliers of the starting strength. Deep rock needs this.")]
    public MiningUpgradeLine miningPower = new MiningUpgradeLine
    {
        label = "Mining power", baseValue = 1f,
        steps = new[]
        {
            Step(1.4f, 2, 20), Step(1.9f, 3, 12), Step(2.6f, 3, 25), Step(3.5f, 4, 20), Step(4.75f, 6, 6)
        }
    };
    [Tooltip("Biggest dig radius you can pick with the scroll wheel, in metres. Always centred on the crosshair.")]
    public MiningUpgradeLine miningSize = new MiningUpgradeLine
    {
        label = "Dig size", baseValue = 0.5f,
        steps = new[]
        {
            Step(0.75f, 2, 25), Step(1f, 3, 20), Step(1.25f, 4, 15), Step(1.5f, 5, 10)
        }
    };

    public MiningUpgradeLine Line(MiningStat stat) =>
        stat == MiningStat.Speed ? miningSpeed : stat == MiningStat.Power ? miningPower : miningSize;

    private static MiningUpgradeStep Step(float value, int itemId, int amount) => new MiningUpgradeStep
    {
        value = value,
        costs = new[] { new GobmineExpeditionSettings.Cost { itemId = itemId, amount = amount } }
    };

    private static ShopCatalog loaded;
    private static bool searched;

    /// <summary>The catalogue in Resources, or null (the shop then only sells upgrades).</summary>
    public static ShopCatalog Current
    {
        get
        {
            if (!searched)
            {
                loaded = Resources.Load<ShopCatalog>(ResourcePath);
                searched = true;
            }
            return loaded;
        }
    }
}
