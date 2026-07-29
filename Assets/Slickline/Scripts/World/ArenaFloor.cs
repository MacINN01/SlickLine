using UnityEngine;

namespace Slickline
{
	/// <summary>
	/// The arena floor: tiled concrete, with one large soft layer of soot and work-light pools
	/// stretched over the whole thing.
	///
	/// The two layers do different jobs. The tile carries the detail - joints, gravel, cracks,
	/// staining - at a fixed 8 units per repeat. The overlay carries variation the tile can't,
	/// because it never repeats: it breaks up the stamp, and it gives the map dim and bright
	/// regions that two players can actually refer to.
	///
	/// Sits under the oil layer, which sits under everything else.
	/// </summary>
	[ExecuteAlways]
	public class ArenaFloor : MonoBehaviour
	{
		[Tooltip("Floor size in world units. Should cover the playable area plus the walls.")]
		public Vector2 Size = new Vector2(44f, 44f);

		public int SortingOrder = -100;

		[Header("Grime and light")]
		public bool Overlay = true;

		[Tooltip("Strength of the soot and work-light layer over the tiled concrete.")]
		[Range(0f, 1f)] public float OverlayStrength = 1f;

		[Tooltip("Above the floor, still below the oil layer.")]
		public int OverlaySortingOrder = -99;

		private const string OverlayChildName = "FloorOverlay";

		private void Awake()
		{
			Build();
		}

		// No OnValidate here on purpose: this builds by adding components and children, and Unity
		// forbids AddComponent and DestroyImmediate from inside OnValidate. Editing Size in the
		// inspector therefore needs a recompile or a scene reload to show, which is the right
		// tradeoff for a value the scene builder sets once.
		private void Build()
		{
			TiledSurface surface = GetComponent<TiledSurface>();
			if (surface == null)
			{
				surface = gameObject.AddComponent<TiledSurface>();
			}

			surface.Kind = TiledSurface.Surface.Asphalt;
			surface.WorldSize = Size;
			surface.SortingOrder = SortingOrder;
			surface.Apply();

			BuildOverlay();
		}

		private void BuildOverlay()
		{
			Transform existing = transform.Find(OverlayChildName);

			GameObject child;
			if (existing != null)
			{
				child = existing.gameObject;
			}
			else
			{
				child = new GameObject(OverlayChildName);
				// DontSave matters: this component runs in the editor too, so without it every
				// recompile would leave another overlay behind in the saved scene.
				child.hideFlags = HideFlags.DontSave;
				child.transform.SetParent(transform, false);
			}

			SpriteRenderer renderer = child.GetComponent<SpriteRenderer>();
			if (renderer == null)
			{
				renderer = child.AddComponent<SpriteRenderer>();
			}

			// One sprite covering the arena rather than a tile, so the sprite is authored at
			// exactly this world size and drawn without repeating.
			renderer.sprite = SlicklineTextures.Grime(Mathf.Max(Size.x, Size.y));
			renderer.drawMode = SpriteDrawMode.Simple;
			renderer.sortingOrder = OverlaySortingOrder;
			renderer.color = new Color(1f, 1f, 1f, OverlayStrength);
			renderer.enabled = Overlay;

			// The grime sprite is square; stretch it to a non-square arena rather than tiling it.
			float authored = Mathf.Max(Size.x, Size.y);
			child.transform.localScale = new Vector3(Size.x / authored, Size.y / authored, 1f);
		}
	}
}
