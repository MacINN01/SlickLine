using UnityEngine;

namespace Slickline
{
	/// <summary>
	/// Draws one of <see cref="SlicklineTextures"/>' tiling surfaces at a size given in world
	/// units, repeating the tile rather than stretching it.
	///
	/// Why not just scale the transform, the way the old flat-colour walls did: scaling a textured
	/// sprite stretches its texels, so a 13 x 1.6 wall and a 1.6 x 10 wall would show the same
	/// plate at wildly different densities and neither at the density the tile was authored for.
	/// A tiled SpriteRenderer sized in world units keeps one texel the same size everywhere on the
	/// map, which is the whole point of generating the tile against a world-unit scale.
	///
	/// Consequence to be aware of: the transform keeps its unit scale, so anything that used to
	/// read size off localScale - colliders in particular - has to be given its size directly.
	///
	/// Like <see cref="ShapeSprite"/>, the sprite is requested at runtime because generated
	/// textures are HideFlags.DontSave and would be gone by the time a saved scene loads.
	/// </summary>
	[ExecuteAlways]
	[RequireComponent(typeof(SpriteRenderer))]
	public class TiledSurface : MonoBehaviour
	{
		public enum Surface
		{
			Asphalt,
			Steel,
			Hazard
		}

		public Surface Kind = Surface.Asphalt;

		[Tooltip("Size of the drawn area in world units. The tile repeats to fill it.")]
		public Vector2 WorldSize = Vector2.one;

		[Tooltip("Multiplied into the surface. Leave white to show the generated colours as authored.")]
		public Color Tint = Color.white;

		public int SortingOrder;

		private void Awake()
		{
			Apply();
		}

		private void OnValidate()
		{
			WorldSize = new Vector2(Mathf.Max(0.01f, WorldSize.x), Mathf.Max(0.01f, WorldSize.y));
			Apply();
		}

		/// <summary>Re-reads the surface and size. Call after changing WorldSize from code.</summary>
		public void Apply()
		{
			SpriteRenderer renderer = GetComponent<SpriteRenderer>();
			if (renderer == null)
			{
				return;
			}

			switch (Kind)
			{
				case Surface.Steel:
					renderer.sprite = SlicklineTextures.Steel();
					break;
				case Surface.Hazard:
					renderer.sprite = SlicklineTextures.Hazard();
					break;
				default:
					renderer.sprite = SlicklineTextures.Asphalt();
					break;
			}

			// Continuous rather than Adaptive: Adaptive snaps to whole tiles, which would round a
			// 1.6-unit wall up or down to the nearest 8-unit plate.
			renderer.drawMode = SpriteDrawMode.Tiled;
			renderer.tileMode = SpriteTileMode.Continuous;
			renderer.size = WorldSize;
			renderer.color = Tint;
			renderer.sortingOrder = SortingOrder;
		}
	}
}
