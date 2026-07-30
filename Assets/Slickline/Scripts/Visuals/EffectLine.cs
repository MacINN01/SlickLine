using UnityEngine;

namespace Slickline
{
	/// <summary>
	/// A straight line from A to B that fades out and removes itself - the tracer for hitscan
	/// weapons. Before this existed the Harpoon Gun was invisible: a 13 m shot showed nothing but
	/// a muzzle ring, so the Slick learned what hit it from the health bar.
	///
	/// Drawn with the generated square sprite stretched between the endpoints rather than a
	/// LineRenderer: it needs no material setup, and it sorts with every other sprite in the
	/// scene instead of needing its own render queue thought.
	/// </summary>
	public class EffectLine : MonoBehaviour
	{
		private SpriteRenderer _renderer;
		private float _duration;
		private float _elapsed;
		private Color _color;
		private float _width;

		public static EffectLine Spawn(Vector2 from, Vector2 to, float width, float duration,
			Color color, int sortingOrder = 8)
		{
			GameObject go = new GameObject("EffectLine");
			Vector2 delta = to - from;
			go.transform.position = (from + to) * 0.5f;
			go.transform.rotation = Quaternion.Euler(0f, 0f,
				Mathf.Atan2(delta.y, delta.x) * Mathf.Rad2Deg);
			go.transform.localScale = new Vector3(delta.magnitude, width, 1f);

			SpriteRenderer renderer = go.AddComponent<SpriteRenderer>();
			renderer.sprite = SlicklineShapes.Square();
			renderer.sortingOrder = sortingOrder;
			renderer.color = color;

			EffectLine line = go.AddComponent<EffectLine>();
			line._renderer = renderer;
			line._duration = Mathf.Max(0.01f, duration);
			line._color = color;
			line._width = width;
			return line;
		}

		private void Update()
		{
			_elapsed += Time.deltaTime;
			float t = _elapsed / _duration;

			if (t >= 1f)
			{
				Destroy(gameObject);
				return;
			}

			// Thins as it fades, so the tail end reads as the shot dissipating rather than a bar
			// switching off.
			Color color = _color;
			color.a = _color.a * (1f - t);
			_renderer.color = color;

			Vector3 scale = transform.localScale;
			scale.y = _width * (1f - t * 0.7f);
			transform.localScale = scale;
		}
	}
}
