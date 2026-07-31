using UnityEngine;

namespace Slickline
{
	/// <summary>
	/// A short-lived spray of sprite specks: sparks off a hit, embers off burning oil, debris off a
	/// Charge. The second half of the game's effect vocabulary, next to <see cref="EffectRing"/> -
	/// rings say "a shape happened here", specks say "something was destroyed here".
	///
	/// Written as one GameObject that moves N child renderers itself rather than as a Unity
	/// ParticleSystem: a particle system needs a material and a prefab to be authored and stored,
	/// while this stays code the same way every other visual in the project does, and a burst of a
	/// dozen quads costs nothing next to the oil grid it is drawn over.
	/// </summary>
	public class ImpactBurst : MonoBehaviour
	{
		private struct Speck
		{
			public Transform Transform;
			public SpriteRenderer Renderer;
			public Vector2 Velocity;
			public float StartScale;
			public float Spin;
		}

		[Tooltip("Fraction of speed lost per second. Higher = specks stop sooner.")]
		private const float Drag = 3.2f;

		private Speck[] _specks;
		private Color _color;
		private float _duration;
		private float _elapsed;

		/// <summary>
		/// Sprays <paramref name="count"/> specks from <paramref name="position"/>, biased along
		/// <paramref name="direction"/>. Pass Vector2.zero for an even ring in all directions.
		/// </summary>
		public static ImpactBurst Spawn(Vector2 position, Vector2 direction, int count, float speed,
			float size, Color color, float duration = 0.4f, float spreadDegrees = 55f,
			int sortingOrder = 12)
		{
			count = Mathf.Clamp(count, 1, 48);

			GameObject go = new GameObject("ImpactBurst");
			go.transform.position = position;

			ImpactBurst burst = go.AddComponent<ImpactBurst>();
			burst._color = color;
			burst._duration = Mathf.Max(0.05f, duration);
			burst._specks = new Speck[count];

			bool aimed = direction.sqrMagnitude > 0.0001f;
			float baseAngle = aimed ? Mathf.Atan2(direction.y, direction.x) * Mathf.Rad2Deg : 0f;
			float spread = aimed ? spreadDegrees : 180f;

			for (int i = 0; i < count; i++)
			{
				GameObject speckObject = new GameObject("Speck");
				speckObject.transform.SetParent(go.transform, false);

				SpriteRenderer renderer = speckObject.AddComponent<SpriteRenderer>();
				renderer.sprite = SlicklineShapes.Disc(16);
				renderer.sortingOrder = sortingOrder;
				renderer.color = color;

				float angle = baseAngle + Random.Range(-spread, spread);
				float radians = angle * Mathf.Deg2Rad;
				// Speed varies per speck so the front of the spray arrives before the back of it.
				float speckSpeed = speed * Random.Range(0.45f, 1.25f);
				float scale = size * Random.Range(0.6f, 1.35f);

				speckObject.transform.localScale = Vector3.one * scale;

				burst._specks[i] = new Speck
				{
					Transform = speckObject.transform,
					Renderer = renderer,
					Velocity = new Vector2(Mathf.Cos(radians), Mathf.Sin(radians)) * speckSpeed,
					StartScale = scale,
					Spin = Random.Range(-360f, 360f)
				};
			}

			return burst;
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

			float dt = Time.deltaTime;
			float damping = Mathf.Max(0f, 1f - Drag * dt);
			// Specks shrink and fade on the same curve, squared so they linger bright and then
			// vanish quickly rather than dissolving evenly across the whole lifetime.
			float fade = (1f - t) * (1f - t);

			for (int i = 0; i < _specks.Length; i++)
			{
				Speck speck = _specks[i];
				if (speck.Transform == null)
				{
					continue;
				}

				speck.Velocity *= damping;
				speck.Transform.position += (Vector3)(speck.Velocity * dt);
				speck.Transform.localScale = Vector3.one * (speck.StartScale * Mathf.Lerp(0.35f, 1f, fade));
				speck.Transform.Rotate(0f, 0f, speck.Spin * dt);

				Color color = _color;
				color.a = _color.a * fade;
				speck.Renderer.color = color;

				_specks[i] = speck;
			}
		}
	}
}
