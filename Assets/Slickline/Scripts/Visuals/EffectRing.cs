using UnityEngine;

namespace Slickline
{
	/// <summary>
	/// A ring that expands and fades out, then removes itself. The project's one and only
	/// "visual effect", used for the Burst shockwave, the Charge trail flash and the Motion
	/// Sensor ping - placeholder-grade on purpose, per the brief.
	///
	/// These are spawned on ability use (every few seconds at most), never per frame, so a
	/// straight Instantiate/Destroy is honest here; a pool would be ceremony without benefit.
	/// </summary>
	public class EffectRing : MonoBehaviour
	{
		/// <summary>
		/// Rings are drawn on the ground, so they sort below anything standing up
		/// (<see cref="ArenaTilt.UprightSortingOrder"/>) and a wall in front of a blast hides that
		/// part of it. They used to sit above everything, which was fine when walls were flat paint
		/// and wrong the moment walls had height.
		/// </summary>
		public const int GroundEffectSortingOrder = 6;

		private SpriteRenderer _renderer;
		private float _duration;
		private float _elapsed;
		private float _startRadius;
		private float _endRadius;
		private Color _color;

		public static EffectRing Spawn(Vector2 position, float startRadius, float endRadius,
			float duration, Color color, float thickness01 = 0.15f,
			int sortingOrder = GroundEffectSortingOrder)
		{
			GameObject go = new GameObject("EffectRing");
			go.transform.position = position;

			SpriteRenderer renderer = go.AddComponent<SpriteRenderer>();
			renderer.sprite = SlicklineShapes.InkRing(96, thickness01);
			renderer.sortingOrder = sortingOrder;

			EffectRing ring = go.AddComponent<EffectRing>();
			ring._renderer = renderer;
			ring._duration = Mathf.Max(0.01f, duration);
			ring._startRadius = startRadius;
			ring._endRadius = endRadius;
			ring._color = color;
			ring.Apply(0f);

			return ring;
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

			Apply(t);
		}

		private void Apply(float t)
		{
			// Sprites are 1 unit across, so scale = diameter.
			float radius = Mathf.Lerp(_startRadius, _endRadius, t);
			transform.localScale = Vector3.one * (radius * 2f);

			Color color = _color;
			color.a = _color.a * (1f - t);
			_renderer.color = color;
		}
	}
}
