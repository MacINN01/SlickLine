using UnityEngine;

namespace Slickline
{
	/// <summary>
	/// Draws the arena floor as a single grid sprite generated at load.
	/// Sits under the oil layer, which sits under everything else.
	/// </summary>
	[ExecuteAlways]
	public class ArenaFloor : MonoBehaviour
	{
		public int Cells = 44;
		public int PixelsPerCell = 8;
		public Color FloorColor = new Color(0.16f, 0.18f, 0.21f);
		public Color LineColor = new Color(0.21f, 0.24f, 0.28f);
		public int SortingOrder = -100;

		private void Awake()
		{
			SpriteRenderer renderer = GetComponent<SpriteRenderer>();
			if (renderer == null)
			{
				renderer = gameObject.AddComponent<SpriteRenderer>();
			}

			renderer.sprite = SlicklineShapes.GridPanel(Cells, PixelsPerCell, FloorColor, LineColor);
			renderer.sortingOrder = SortingOrder;
		}
	}
}
