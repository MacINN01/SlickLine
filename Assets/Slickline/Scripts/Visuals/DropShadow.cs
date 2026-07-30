using UnityEngine;

namespace Slickline
{
	/// <summary>
	/// A cheap drop shadow: a child SpriteRenderer that mirrors this object's sprite in dark
	/// translucent grey, offset a fixed distance in world space. Nothing in the scene casts real
	/// shadows (flat sprites, no lights), and this one component is what stops the whole arena
	/// looking like paper cutouts on a table.
	///
	/// The offset is specified in world units and divided back out by the parent's lossy scale,
	/// so a wall stretched to 12x1.6 gets the same shadow direction as a character - a local
	/// offset would shear differently on every non-uniformly scaled object.
	/// </summary>
	[RequireComponent(typeof(SpriteRenderer))]
	public class DropShadow : MonoBehaviour
	{
		[Tooltip("Shadow offset in world units. One light direction for the whole arena.")]
		public Vector2 WorldOffset = new Vector2(0.2f, -0.24f);

		[Range(0f, 1f)] public float Alpha = 0.35f;

		[Tooltip("Uniform scale of the shadow relative to the source sprite.")]
		public float Scale = 1f;

		[Tooltip("Sorting order of the shadow. Keep below every solid object so shadows always land on the ground layers.")]
		public int SortingOrder;

		private SpriteRenderer _source;
		private SpriteRenderer _shadow;

		private void Awake()
		{
			_source = GetComponent<SpriteRenderer>();

			GameObject shadowObject = new GameObject("Shadow");
			shadowObject.transform.SetParent(transform, false);
			_shadow = shadowObject.AddComponent<SpriteRenderer>();
			_shadow.color = new Color(0f, 0f, 0f, Alpha);
			_shadow.sortingOrder = SortingOrder;
			shadowObject.transform.localScale = Vector3.one * Scale;

			ApplyOffset();
			SyncSprite();
		}

		private void ApplyOffset()
		{
			Vector3 lossy = transform.lossyScale;
			_shadow.transform.localPosition = new Vector3(
				WorldOffset.x / Mathf.Max(0.0001f, Mathf.Abs(lossy.x)),
				WorldOffset.y / Mathf.Max(0.0001f, Mathf.Abs(lossy.y)),
				0f);
		}

		// Synced every frame rather than once: ShapeSprite assigns the source sprite in its own
		// Awake with no ordering guarantee relative to this one, and the source renderer gets
		// toggled (weapon cones, death). A sprite compare per object per frame is nothing.
		private void LateUpdate()
		{
			if (_shadow.sprite != _source.sprite)
			{
				SyncSprite();
			}
			if (_shadow.enabled != _source.enabled)
			{
				_shadow.enabled = _source.enabled;
			}
		}

		private void SyncSprite()
		{
			_shadow.sprite = _source.sprite;
		}
	}
}
