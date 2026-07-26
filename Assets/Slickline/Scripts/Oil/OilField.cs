using UnityEngine;

namespace Slickline
{
	/// <summary>
	/// The oil layer for the whole arena.
	///
	/// Design note (this is the one non-obvious decision in the project):
	/// oil is NOT made of GameObjects. It is a single byte grid covering the arena, drawn as one
	/// Texture2D on one SpriteRenderer. One cell = one byte = one texel.
	///
	/// Why: the brief asks for 200+ simultaneous oil tiles at 30fps+. A GameObject-per-tile
	/// approach costs a Transform, a SpriteRenderer and a draw call per tile, and every lookup
	/// ("am I standing on oil?") becomes a physics query. With a grid, the arena holds 6400 cells,
	/// lookups are O(1) array indexing, the whole layer is 1 draw call, and nothing is ever
	/// instantiated or destroyed at runtime. Burning oil in a cone is a bounded loop over cells,
	/// not a collider sweep.
	///
	/// Cell states: Dry (0), Oil (1), Sealed (2 - an activated beacon permanently cleaned it).
	/// </summary>
	[ExecuteAlways]
	public class OilField : MonoBehaviour
	{
		public const byte CellDry = 0;
		public const byte CellOil = 1;
		public const byte CellSealed = 2;

		public static OilField Instance { get; private set; }

		[Header("Arena")]
		[Tooltip("Size of the oil layer in world units. Should cover the whole playable arena.")]
		public Vector2 ArenaSize = new Vector2(44f, 44f);

		[Tooltip("World size of one oil cell. 0.5 gives 88x88 = 7744 cells over a 44x44 arena.")]
		public float CellSize = 0.5f;

		[Header("Look")]
		public Color OilColor = new Color(0.09f, 0.07f, 0.13f, 0.92f);

		[Tooltip("Second oil shade, scattered by a hash so the slick isn't a flat block of colour.")]
		public Color OilColorVariant = new Color(0.16f, 0.11f, 0.22f, 0.92f);

		[Tooltip("Colour of ground permanently cleaned by an activated beacon.")]
		public Color SealedColor = new Color(0.35f, 0.62f, 0.55f, 0.18f);

		public int SortingOrder = -50;

		/// <summary>Number of cells currently holding oil. Shown in the HUD so the perf claim is testable.</summary>
		public int OilCellCount { get; private set; }

		public int Width { get; private set; }
		public int Height { get; private set; }

		private byte[] _cells;
		private Color32[] _pixels;
		private Texture2D _texture;
		private SpriteRenderer _renderer;
		private bool _pixelsDirty;
		private Vector2 _origin; // bottom-left corner of the grid, in world space

		#region Lifecycle

		private void Awake()
		{
			Instance = this;
			Build();
		}

		private void OnEnable()
		{
			Instance = this;
			if (_cells == null)
			{
				Build();
			}
		}

		private void OnDestroy()
		{
			if (Instance == this)
			{
				Instance = null;
			}
			if (_texture != null)
			{
				if (Application.isPlaying)
				{
					Destroy(_texture);
				}
				else
				{
					DestroyImmediate(_texture);
				}
			}
		}

		private void LateUpdate()
		{
			// One texture upload per frame at most, and only when something actually changed.
			if (_pixelsDirty && _texture != null)
			{
				_texture.SetPixels32(_pixels);
				_texture.Apply(false);
				_pixelsDirty = false;
			}
		}

		#endregion

		#region Build

		private void Build()
		{
			Width = Mathf.Max(1, Mathf.RoundToInt(ArenaSize.x / CellSize));
			Height = Mathf.Max(1, Mathf.RoundToInt(ArenaSize.y / CellSize));
			_origin = (Vector2)transform.position - ArenaSize * 0.5f;

			_cells = new byte[Width * Height];
			_pixels = new Color32[Width * Height];
			OilCellCount = 0;

			Color32 clear = new Color32(0, 0, 0, 0);
			for (int i = 0; i < _pixels.Length; i++)
			{
				_pixels[i] = clear;
			}

			_texture = new Texture2D(Width, Height, TextureFormat.RGBA32, false)
			{
				name = "OilFieldTexture",
				filterMode = FilterMode.Point,
				wrapMode = TextureWrapMode.Clamp,
				hideFlags = HideFlags.DontSave
			};
			_texture.SetPixels32(_pixels);
			_texture.Apply(false);

			_renderer = GetComponent<SpriteRenderer>();
			if (_renderer == null)
			{
				_renderer = gameObject.AddComponent<SpriteRenderer>();
			}

			// pixelsPerUnit = 1/CellSize makes one texel exactly one cell wide in world space.
			Sprite sprite = Sprite.Create(_texture, new Rect(0, 0, Width, Height),
				new Vector2(0.5f, 0.5f), 1f / CellSize, 0, SpriteMeshType.FullRect);
			sprite.name = "OilFieldSprite";
			sprite.hideFlags = HideFlags.DontSave;

			_renderer.sprite = sprite;
			_renderer.sortingOrder = SortingOrder;
		}

		#endregion

		#region Coordinate helpers

		/// <summary>True if the world position sits inside the oil layer's bounds.</summary>
		public bool Contains(Vector2 worldPosition)
		{
			Vector2 local = worldPosition - _origin;
			return local.x >= 0f && local.y >= 0f && local.x < ArenaSize.x && local.y < ArenaSize.y;
		}

		private bool TryGetCell(Vector2 worldPosition, out int x, out int y)
		{
			Vector2 local = worldPosition - _origin;
			x = Mathf.FloorToInt(local.x / CellSize);
			y = Mathf.FloorToInt(local.y / CellSize);
			return x >= 0 && y >= 0 && x < Width && y < Height;
		}

		/// <summary>World-space centre of a cell.</summary>
		public Vector2 CellCenter(int x, int y)
		{
			return _origin + new Vector2((x + 0.5f) * CellSize, (y + 0.5f) * CellSize);
		}

		#endregion

		#region Queries

		/// <summary>O(1) test used every frame by the Slick's speed modifier and the Charge ability.</summary>
		public bool IsOiled(Vector2 worldPosition)
		{
			if (_cells == null || !TryGetCell(worldPosition, out int x, out int y))
			{
				return false;
			}
			return _cells[y * Width + x] == CellOil;
		}

		/// <summary>True if oil can never be laid here again (inside an activated beacon).</summary>
		public bool IsSealed(Vector2 worldPosition)
		{
			if (_cells == null || !TryGetCell(worldPosition, out int x, out int y))
			{
				return false;
			}
			return _cells[y * Width + x] == CellSealed;
		}

		#endregion

		#region Mutations

		/// <summary>
		/// Paints a filled circle of oil. Returns the number of cells that actually became oiled,
		/// which the Slick uses to decide whether to spend tank fuel.
		/// </summary>
		public int AddOil(Vector2 center, float radius)
		{
			if (_cells == null)
			{
				return 0;
			}

			GetCircleBounds(center, radius, out int minX, out int maxX, out int minY, out int maxY);
			float radiusSquared = radius * radius;
			int added = 0;

			for (int y = minY; y <= maxY; y++)
			{
				int rowOffset = y * Width;
				for (int x = minX; x <= maxX; x++)
				{
					int index = rowOffset + x;
					if (_cells[index] != CellDry)
					{
						continue; // already oiled, or sealed by a beacon
					}
					if ((CellCenter(x, y) - center).sqrMagnitude > radiusSquared)
					{
						continue;
					}
					SetCell(index, x, y, CellOil);
					added++;
				}
			}

			return added;
		}

		/// <summary>Burns/clears oil in a circle. Sealed cells stay sealed.</summary>
		public int RemoveOil(Vector2 center, float radius)
		{
			if (_cells == null)
			{
				return 0;
			}

			GetCircleBounds(center, radius, out int minX, out int maxX, out int minY, out int maxY);
			float radiusSquared = radius * radius;
			int removed = 0;

			for (int y = minY; y <= maxY; y++)
			{
				int rowOffset = y * Width;
				for (int x = minX; x <= maxX; x++)
				{
					int index = rowOffset + x;
					if (_cells[index] != CellOil)
					{
						continue;
					}
					if ((CellCenter(x, y) - center).sqrMagnitude > radiusSquared)
					{
						continue;
					}
					SetCell(index, x, y, CellDry);
					removed++;
				}
			}

			return removed;
		}

		/// <summary>
		/// Burns oil inside a cone - the flamethrower's only job as far as the oil layer is
		/// concerned. Walks the cone's bounding box and rejects cells by angle; still bounded by
		/// range, so cost is constant regardless of how much oil exists on the map.
		/// </summary>
		public int RemoveOilInCone(Vector2 origin, Vector2 direction, float range, float halfAngleDegrees)
		{
			if (_cells == null || direction.sqrMagnitude < 0.0001f)
			{
				return 0;
			}

			direction.Normalize();
			GetCircleBounds(origin, range, out int minX, out int maxX, out int minY, out int maxY);
			float cosHalfAngle = Mathf.Cos(halfAngleDegrees * Mathf.Deg2Rad);
			float rangeSquared = range * range;
			int removed = 0;

			for (int y = minY; y <= maxY; y++)
			{
				int rowOffset = y * Width;
				for (int x = minX; x <= maxX; x++)
				{
					int index = rowOffset + x;
					if (_cells[index] != CellOil)
					{
						continue;
					}

					Vector2 toCell = CellCenter(x, y) - origin;
					float distanceSquared = toCell.sqrMagnitude;
					if (distanceSquared > rangeSquared)
					{
						continue;
					}
					// Cells right on top of the nozzle always burn - no meaningful angle there.
					if (distanceSquared > 0.01f &&
					    Vector2.Dot(toCell / Mathf.Sqrt(distanceSquared), direction) < cosHalfAngle)
					{
						continue;
					}

					SetCell(index, x, y, CellDry);
					removed++;
				}
			}

			return removed;
		}

		/// <summary>
		/// Called once when a beacon finishes activating: clears the radius and marks it so the
		/// Slick can never oil it again.
		/// </summary>
		public void SealArea(Vector2 center, float radius)
		{
			if (_cells == null)
			{
				return;
			}

			GetCircleBounds(center, radius, out int minX, out int maxX, out int minY, out int maxY);
			float radiusSquared = radius * radius;

			for (int y = minY; y <= maxY; y++)
			{
				int rowOffset = y * Width;
				for (int x = minX; x <= maxX; x++)
				{
					if ((CellCenter(x, y) - center).sqrMagnitude > radiusSquared)
					{
						continue;
					}
					SetCell(rowOffset + x, x, y, CellSealed);
				}
			}
		}

		/// <summary>Wipes every cell back to dry. Used on round restart.</summary>
		public void ClearAll()
		{
			if (_cells == null)
			{
				return;
			}

			Color32 clear = new Color32(0, 0, 0, 0);
			for (int i = 0; i < _cells.Length; i++)
			{
				_cells[i] = CellDry;
				_pixels[i] = clear;
			}
			OilCellCount = 0;
			_pixelsDirty = true;
		}

		#endregion

		#region Internals

		/// <summary>
		/// Clamped cell bounding box of a world-space circle. Every mutation below iterates this
		/// box with plain loops - no delegates, no closures, so the oil system allocates nothing
		/// per frame no matter how hard the Slick is driving.
		/// </summary>
		private void GetCircleBounds(Vector2 center, float radius,
			out int minX, out int maxX, out int minY, out int maxY)
		{
			Vector2 local = center - _origin;
			minX = Mathf.Max(0, Mathf.FloorToInt((local.x - radius) / CellSize));
			maxX = Mathf.Min(Width - 1, Mathf.CeilToInt((local.x + radius) / CellSize));
			minY = Mathf.Max(0, Mathf.FloorToInt((local.y - radius) / CellSize));
			maxY = Mathf.Min(Height - 1, Mathf.CeilToInt((local.y + radius) / CellSize));
		}

		private void SetCell(int index, int x, int y, byte state)
		{
			byte previous = _cells[index];
			if (previous == state)
			{
				return;
			}

			if (previous == CellOil)
			{
				OilCellCount--;
			}
			if (state == CellOil)
			{
				OilCellCount++;
			}

			_cells[index] = state;
			_pixels[index] = ColorForCell(x, y, state);
			_pixelsDirty = true;
		}

		private Color32 ColorForCell(int x, int y, byte state)
		{
			switch (state)
			{
				case CellOil:
					// Cheap deterministic hash so the slick has two shades instead of one flat colour.
					bool variant = (((x * 73856093) ^ (y * 19349663)) & 3) == 0;
					return variant ? OilColorVariant : OilColor;
				case CellSealed:
					return SealedColor;
				default:
					return new Color32(0, 0, 0, 0);
			}
		}

		#endregion

		private void OnDrawGizmosSelected()
		{
			Gizmos.color = new Color(0.2f, 0.9f, 0.8f, 0.5f);
			Gizmos.DrawWireCube(transform.position, new Vector3(ArenaSize.x, ArenaSize.y, 0.1f));
		}
	}
}
