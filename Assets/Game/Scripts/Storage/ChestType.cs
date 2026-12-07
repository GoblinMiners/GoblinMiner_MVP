using UnityEngine;

namespace Inventory
{
	[CreateAssetMenu(fileName = "ChestType", menuName = "Goblin Miner/Chest Type")]
	public class ChestType : ScriptableObject
	{
		[Tooltip("ID number used when saving. Never change or reuse one once assigned.")]
		public int chestTypeId;

		[Tooltip("How many slots this chest has.")]
		[Min(1)] public int slotCount = 24;

		[Tooltip("Item types this chest accepts. Leave empty(0) to accept anything.")]
		public ItemType[] allowedTypes;

		public GameObject prefab;

		[Tooltip("Model shown for this chest (any mesh prefab, e.g. a chest from an art pack). Its colliders are removed and the chest's box collider is fitted to it. Empty = a simple wooden chest built from boxes.")]
		public GameObject model;

		[Tooltip("Uniform scale applied to the model.")]
		[Min(0.05f)] public float modelScale = 1f;

		[Tooltip("Extra turn (degrees around Y) so the model's front faces the chest's front.")]
		public float modelYaw = 0f;
	}
}