using UnityEngine;

namespace Slickline
{
	/// <summary>
	/// Edge-of-frame falloff, drawn as one sprite parented to the camera and stretched to the
	/// view each frame.
	///
	/// A post-process would be the usual way to do this, but the project runs the built-in
	/// pipeline with no post-processing stack and adding one for a single vignette would be a
	/// package dependency for eight lines of maths. One transparent sprite on top of everything
	/// costs a draw call and needs nothing installed.
	///
	/// It exists for two reasons beyond looking better: it pulls the eye toward the middle of the
	/// frame where both players are kept, and it hides the join where the arena floor ends and the
	/// camera's clear colour begins when a cornered player pushes the view past the wall.
	/// </summary>
	[RequireComponent(typeof(Camera))]
	public class ArenaAtmosphere : MonoBehaviour
	{
		[Tooltip("Strength of the corner falloff. 0 disables it.")]
		[Range(0f, 1f)] public float VignetteStrength = 0.30f;

		[Tooltip("Drawn above every gameplay sprite; the HUD is a UI canvas and still sits on top.")]
		public int SortingOrder = 200;

		[Tooltip("How far in front of the camera the overlay sits. Only has to clear the near plane.")]
		public float VignetteDistance = 1f;

		private SpriteRenderer _vignette;
		private Camera _camera;

		private void Awake()
		{
			_camera = GetComponent<Camera>();
			Build();
		}

		private void LateUpdate()
		{
			if (_vignette == null || _camera == null)
			{
				return;
			}

			bool visible = VignetteStrength > 0.001f;
			if (_vignette.enabled != visible)
			{
				_vignette.enabled = visible;
			}
			if (!visible)
			{
				return;
			}

			// Sized to exactly fill the frustum at the sprite's own distance in front of the camera.
			// Being parented to the camera at a fixed local Z, that distance never changes, so this
			// no longer has to track the zoom at all - which is just as well, because a perspective
			// camera zooms by moving rather than by changing a size.
			float height = 2f * VignetteDistance
				* Mathf.Tan(_camera.fieldOfView * 0.5f * Mathf.Deg2Rad);
			float width = height * _camera.aspect;
			// A hair oversized: rounding at the screen edge otherwise leaves a bright hairline.
			_vignette.transform.localScale = new Vector3(width * 1.02f, height * 1.02f, 1f);

			Color color = _vignette.color;
			color.a = VignetteStrength;
			_vignette.color = color;
		}

		private void Build()
		{
			GameObject go = new GameObject("Vignette");
			go.transform.SetParent(transform, false);
			// In front of the camera and behind nothing: sorting order decides the draw, this only
			// has to be inside the near/far planes.
			go.transform.localPosition = new Vector3(0f, 0f, VignetteDistance);

			_vignette = go.AddComponent<SpriteRenderer>();
			_vignette.sprite = SlicklineTextures.Vignette();
			_vignette.sortingOrder = SortingOrder;
			_vignette.color = new Color(1f, 1f, 1f, VignetteStrength);
		}
	}
}
