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

			// The sprite is one world unit across, so scale is the view size. The camera zooms
			// between players, so this has to track orthographicSize rather than be set once.
			float height = _camera.orthographicSize * 2f;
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
			go.transform.localPosition = new Vector3(0f, 0f, 1f);

			_vignette = go.AddComponent<SpriteRenderer>();
			_vignette.sprite = SlicklineTextures.Vignette();
			_vignette.sortingOrder = SortingOrder;
			_vignette.color = new Color(1f, 1f, 1f, VignetteStrength);
		}
	}
}
