using UnityEngine;

namespace Inventory
{
	/// <summary>
	/// Gives a chest its look. The chest prefab is a plain 1 m box; this hides that box and puts the
	/// chest type's model in its place (bottom on the box's bottom, centred), then fits the box
	/// collider to the model so pressing E works on what you see. Without a model it builds a simple
	/// wooden chest from boxes, so a chest is never invisible.
	/// Runs on the server and on every client, so every machine shows the same chest.
	/// </summary>
	public static class ChestModel
	{
		private const string VisualName = "Chest Visual";
		private static Material _wood, _darkWood, _metal;

		public static void Apply(StorageBox chest, ChestType type)
		{
			if (chest == null) return;
			Transform root = chest.transform;
			if (root.Find(VisualName) != null) return;   // already done

			var visual = new GameObject(VisualName).transform;
			visual.SetParent(root, false);
			visual.gameObject.layer = root.gameObject.layer;

			bool usedModel = false;
			if (type != null && type.model != null)
			{
				GameObject model = Object.Instantiate(type.model, visual, false);
				model.transform.localRotation = Quaternion.Euler(0f, type.modelYaw, 0f);
				model.transform.localScale = Vector3.one * type.modelScale;
				StripToVisual(model);
				usedModel = model.GetComponentInChildren<Renderer>() != null;
				if (!usedModel) Object.Destroy(model);
			}
			if (!usedModel) BuildSimpleChest(visual);

			// Hide the placeholder box (only the root's own renderer; the visual stays).
			if (root.TryGetComponent(out MeshRenderer boxRenderer)) boxRenderer.enabled = false;

			FitToBox(root, visual);
		}

		/// <summary>Removes everything but meshes and renderers from the model copy.</summary>
		private static void StripToVisual(GameObject model)
		{
			foreach (var c in model.GetComponentsInChildren<Collider>(true)) Object.Destroy(c);
			foreach (var r in model.GetComponentsInChildren<Rigidbody>(true)) Object.Destroy(r);
			foreach (var l in model.GetComponentsInChildren<Light>(true)) l.enabled = false;
			foreach (var b in model.GetComponentsInChildren<MonoBehaviour>(true)) Object.Destroy(b);
			foreach (var t in model.GetComponentsInChildren<Transform>(true)) t.gameObject.layer = model.transform.parent.gameObject.layer;
		}

		/// <summary>Puts the visual's bottom on the box's bottom, centres it, and fits the box collider to it.</summary>
		private static void FitToBox(Transform root, Transform visual)
		{
			if (!TryLocalBounds(root, visual, out Bounds b)) return;
			// The placeholder box is 1 m centred on the pivot, so its bottom is at y = -0.5.
			visual.localPosition += new Vector3(-b.center.x, -0.5f - b.min.y, -b.center.z);
			if (!TryLocalBounds(root, visual, out b)) return;
			if (root.TryGetComponent(out BoxCollider box))
			{
				box.center = b.center;
				box.size = Vector3.Max(b.size, new Vector3(0.3f, 0.3f, 0.3f));
			}
		}

		private static bool TryLocalBounds(Transform root, Transform visual, out Bounds local)
		{
			local = default;
			bool any = false;
			foreach (Renderer r in visual.GetComponentsInChildren<Renderer>())
			{
				Bounds w = r.bounds;
				Vector3 min = w.min, max = w.max;
				for (int i = 0; i < 8; i++)
				{
					var corner = new Vector3((i & 1) == 0 ? min.x : max.x, (i & 2) == 0 ? min.y : max.y, (i & 4) == 0 ? min.z : max.z);
					Vector3 p = root.InverseTransformPoint(corner);
					if (!any) { local = new Bounds(p, Vector3.zero); any = true; }
					else local.Encapsulate(p);
				}
			}
			return any;
		}

		private static void BuildSimpleChest(Transform parent)
		{
			EnsureMaterials();
			Part(parent, "Body", new Vector3(0f, 0.27f, 0f), new Vector3(0.9f, 0.54f, 0.6f), _wood);
			Part(parent, "Lid", new Vector3(0f, 0.64f, 0f), new Vector3(0.94f, 0.2f, 0.64f), _darkWood);
			Part(parent, "Band Left", new Vector3(-0.3f, 0.38f, 0f), new Vector3(0.06f, 0.78f, 0.66f), _metal);
			Part(parent, "Band Right", new Vector3(0.3f, 0.38f, 0f), new Vector3(0.06f, 0.78f, 0.66f), _metal);
			Part(parent, "Lock", new Vector3(0f, 0.52f, 0.33f), new Vector3(0.12f, 0.14f, 0.05f), _metal);
		}

		private static void Part(Transform parent, string name, Vector3 position, Vector3 size, Material material)
		{
			GameObject part = GameObject.CreatePrimitive(PrimitiveType.Cube);
			part.name = name;
			Object.Destroy(part.GetComponent<Collider>());
			part.layer = parent.gameObject.layer;
			part.transform.SetParent(parent, false);
			part.transform.localPosition = position;
			part.transform.localScale = size;
			if (material != null) part.GetComponent<Renderer>().sharedMaterial = material;
		}

		private static void EnsureMaterials()
		{
			if (_wood != null) return;
			_wood = MakeMaterial(new Color(0.52f, 0.33f, 0.17f), 0.25f, 0f);
			_darkWood = MakeMaterial(new Color(0.36f, 0.22f, 0.11f), 0.25f, 0f);
			_metal = MakeMaterial(new Color(0.42f, 0.42f, 0.45f), 0.6f, 0.9f);
		}

		private static Material MakeMaterial(Color colour, float smoothness, float metallic)
		{
			Shader shader = Shader.Find("Universal Render Pipeline/Lit");
			if (shader == null) shader = Shader.Find("Standard");
			if (shader == null) return null;
			var m = new Material(shader) { name = "Chest (runtime)", color = colour };
			if (m.HasProperty("_BaseColor")) m.SetColor("_BaseColor", colour);
			if (m.HasProperty("_Smoothness")) m.SetFloat("_Smoothness", smoothness);
			if (m.HasProperty("_Metallic")) m.SetFloat("_Metallic", metallic);
			return m;
		}
	}
}
