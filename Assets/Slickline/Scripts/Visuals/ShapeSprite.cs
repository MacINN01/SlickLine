using UnityEngine;

namespace Slickline
{
	/// <summary>
	/// Assigns a procedurally generated sprite to this object's SpriteRenderer at load.
	///
	/// Why this exists: SlicklineShapes generates its textures at runtime and marks them
	/// HideFlags.DontSave, so a sprite assigned while building the scene in the editor is gone by
	/// the time the game runs - the renderer ends up with a null sprite and draws nothing.
	/// Anything in the saved scene that wants a generated sprite must therefore ask for it at
	/// runtime, which is exactly what this component does.
	/// </summary>
	[ExecuteAlways]
	[RequireComponent(typeof(SpriteRenderer))]
	public class ShapeSprite : MonoBehaviour
	{
		public enum Shape
		{
			Square,
			Disc,
			Ring,
			// The two character drawings live in SlicklineCharacterSprites but are assigned
			// through this same component, for the same reason every generated sprite is.
			HunterCharacter,
			SlickCharacter
		}

		public Shape Kind = Shape.Square;
		public Color Color = Color.white;
		public int SortingOrder;

		[Tooltip("Ring only: fraction of the radius the ring occupies.")]
		[Range(0.02f, 1f)] public float RingThickness = 0.12f;

		private void Awake()
		{
			Apply();
		}

		private void OnValidate()
		{
			Apply();
		}

		private void Apply()
		{
			SpriteRenderer renderer = GetComponent<SpriteRenderer>();
			if (renderer == null)
			{
				return;
			}

			switch (Kind)
			{
				case Shape.Disc:
					renderer.sprite = SlicklineShapes.Disc();
					break;
				case Shape.Ring:
					renderer.sprite = SlicklineShapes.Ring(64, RingThickness);
					break;
				case Shape.HunterCharacter:
					renderer.sprite = SlicklineCharacterSprites.Hunter();
					break;
				case Shape.SlickCharacter:
					renderer.sprite = SlicklineCharacterSprites.Slick();
					break;
				default:
					renderer.sprite = SlicklineShapes.Square();
					break;
			}

			renderer.color = Color;
			renderer.sortingOrder = SortingOrder;
		}
	}
}
