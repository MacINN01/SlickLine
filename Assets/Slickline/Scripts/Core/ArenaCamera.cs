using UnityEngine;

namespace Slickline
{
	/// <summary>
	/// Shared camera for two local players, in the spirit of Brawl Stars' arena framing: one tilted
	/// perspective view that always contains both players, zooming out as they separate and pulling
	/// back in as they close. Clamped to the arena so the camera never shows the void outside the
	/// walls.
	///
	/// Written by hand instead of using Cinemachine so the project has no Cinemachine dependency -
	/// the whole behaviour is a hundred lines and fully deterministic, which matters more here than
	/// the features a virtual camera would bring.
	///
	/// **Perspective, pitched back.** Gameplay is untouched by that: everything still lives in the
	/// Z=0 plane. See <see cref="ArenaTilt"/> for the geometry and for why sprites that should stand
	/// up need counter-rotating. Sizes below are still expressed as *half the ground height covered*,
	/// the same quantity `orthographicSize` used to mean, and converted to a camera distance here -
	/// so the framing numbers stayed meaningful across the change.
	/// </summary>
	[RequireComponent(typeof(Camera))]
	public class ArenaCamera : MonoBehaviour
	{
		[Header("Tilt")]
		[Tooltip("Camera pitch in degrees off straight-down. 0 is the old flat top-down view; 40 is the tilt the arena is built for. Every billboard follows this.")]
		[Range(0f, 65f)] public float TiltDegrees = ArenaTilt.DefaultDegrees;

		[Tooltip("Vertical field of view. Narrow keeps the perspective gentle and the arena edges from bowing; wide exaggerates the depth.")]
		[Range(12f, 70f)] public float FieldOfView = 34f;

		[Header("Framing")]
		[Tooltip("Smallest half-height of ground covered, used when both players are on top of each other.")]
		public float MinimumSize = 8f;

		[Tooltip("Largest half-height of ground covered, used when players are at opposite corners.")]
		public float MaximumSize = 15f;

		[Tooltip("Extra world units kept between a player and the screen edge.")]
		public float Padding = 4f;

		[Tooltip("Seconds the camera takes to catch up. Higher = lazier, floatier camera.")]
		public float SmoothTime = 0.25f;

		[Header("Bounds")]
		[Tooltip("Arena centre. The camera never travels outside ArenaSize around this point.")]
		public Vector2 ArenaCenter = Vector2.zero;

		public Vector2 ArenaSize = new Vector2(44f, 44f);

		[Tooltip("How far past the arena edge the view may travel. The arena is barely wider than the view, so a hard clamp pins a cornered player to the edge of the screen; letting the camera show a few units of background keeps them framed.")]
		public float EdgeOvershoot = 4f;

		[Header("Shake")]
		[Tooltip("Scales every shake request at once, so the whole game's punch is one number.")]
		public float ShakeScale = 1f;

		[Tooltip("Largest offset a shake may reach, in world units. Stops stacked hits throwing the view off the arena.")]
		public float MaximumShake = 0.85f;

		private static ArenaCamera _instance;

		private Camera _camera;
		private Vector3 _positionVelocity;
		private float _sizeVelocity;
		private float _shakeAmplitude;
		private float _shakeDecayPerSecond;
		private Vector3 _shakeOffset;

		/// <summary>Half the ground height currently framed. The old `orthographicSize`.</summary>
		private float _size;

		/// <summary>
		/// Adds a shake. Static so anything that lands a hit can ask for one without holding a
		/// reference; a missing camera is a no-op rather than an error, which keeps the self-test
		/// and any camera-less scene working.
		/// </summary>
		public static void Shake(float amplitude, float duration = 0.2f)
		{
			if (_instance == null)
			{
				_instance = FindObjectOfType<ArenaCamera>();
				if (_instance == null)
				{
					return;
				}
			}

			_instance.AddShake(amplitude, duration);
		}

		public void AddShake(float amplitude, float duration)
		{
			// Takes the stronger of the two rather than summing, so a held flamethrower rattles
			// steadily instead of climbing into a screen-destroying wobble.
			_shakeAmplitude = Mathf.Min(MaximumShake,
				Mathf.Max(_shakeAmplitude, amplitude * ShakeScale));
			_shakeDecayPerSecond = _shakeAmplitude / Mathf.Max(0.05f, duration);
		}

		private void Awake()
		{
			_instance = this;
			_camera = GetComponent<Camera>();
			_size = Mathf.Clamp(MaximumSize, MinimumSize, MaximumSize);
			ApplyLens();

			// Start already in place. A perspective camera framing this arena sits tens of units
			// back, so without the snap the first quarter second of every round is the camera
			// smooth-damping out from wherever the scene left it.
			transform.position = new Vector3(ArenaCenter.x, ArenaCenter.y, 0f)
				+ ArenaTilt.ToCamera * DistanceForSize(_size);
		}

		private void OnValidate()
		{
			if (_camera == null)
			{
				_camera = GetComponent<Camera>();
			}
			ApplyLens();
		}

		/// <summary>
		/// Pushes the tilt to <see cref="ArenaTilt"/> and sets up the lens and the sort axis.
		/// </summary>
		private void ApplyLens()
		{
			ArenaTilt.Degrees = TiltDegrees;

			if (_camera == null)
			{
				return;
			}

			_camera.orthographic = false;
			_camera.fieldOfView = FieldOfView;
			transform.rotation = ArenaTilt.CameraRotation;

			// Depth for transparent sprites comes from world Y, not from distance to the camera.
			// Distance would be wrong: with the camera pitched back, a tall billboard's centre can be
			// nearer than a short one standing in front of it. Sorting on Y means "lower on the
			// ground draws in front", which is what a tilted view needs. This only breaks ties inside
			// one sorting order, which is why everything upright shares
			// ArenaTilt.UprightSortingOrder.
			_camera.transparencySortMode = TransparencySortMode.CustomAxis;
			_camera.transparencySortAxis = new Vector3(0f, 1f, 0f);
		}

		/// <summary>
		/// Camera distance needed to frame `size` of ground half-height.
		///
		/// The ground is inclined to the image plane, so its apparent height shrinks by cos(tilt) -
		/// divide that back out. This is the flat-plane approximation and ignores the fact that a
		/// tilted plane images as a trapezoid rather than a rectangle; over this tilt range the error
		/// is a fraction of the padding, and the alternative is solving for the trapezoid every
		/// frame to place a camera that is being smooth-damped anyway.
		/// </summary>
		private float DistanceForSize(float size)
		{
			float halfFov = FieldOfView * 0.5f * Mathf.Deg2Rad;
			float tilt = TiltDegrees * Mathf.Deg2Rad;
			return size * Mathf.Cos(tilt) / Mathf.Max(0.01f, Mathf.Tan(halfFov));
		}

		private void OnDestroy()
		{
			if (_instance == this)
			{
				_instance = null;
			}
		}

		private void LateUpdate()
		{
			RoundManager round = RoundManager.Instance;
			if (round == null || round.PlayerCount == 0)
			{
				return;
			}

			// Bounding box of every player still in the round.
			bool any = false;
			Vector2 min = Vector2.zero;
			Vector2 max = Vector2.zero;

			for (int i = 0; i < round.PlayerCount; i++)
			{
				SlicklinePlayer player = round.GetPlayer(i);
				if (player == null || !player.IsAlive)
				{
					continue;
				}

				Vector2 position = player.Position;
				if (!any)
				{
					min = max = position;
					any = true;
				}
				else
				{
					min = Vector2.Min(min, position);
					max = Vector2.Max(max, position);
				}
			}

			if (!any)
			{
				return;
			}

			Vector2 center = (min + max) * 0.5f;
			Vector2 span = max - min;

			// Size is half the ground *height* framed, so the horizontal span converts through the
			// aspect ratio - and through cos(tilt), because a given size covers less ground across
			// than it does up the screen once the plane is pitched away.
			float tilt = TiltDegrees * Mathf.Deg2Rad;
			float widthPerSize = Mathf.Max(0.1f, _camera.aspect) * Mathf.Cos(tilt);
			float sizeForHeight = (span.y * 0.5f) + Padding;
			float sizeForWidth = ((span.x * 0.5f) + Padding) / widthPerSize;
			float targetSize = Mathf.Clamp(Mathf.Max(sizeForHeight, sizeForWidth), MinimumSize, MaximumSize);

			_size = Mathf.SmoothDamp(_size, targetSize, ref _sizeVelocity, SmoothTime);

			// Keep the view inside the arena. Uses the smoothed size so clamping and zoom agree.
			float limitX = Mathf.Max(0f, (ArenaSize.x * 0.5f) + EdgeOvershoot - _size * widthPerSize);
			float limitY = Mathf.Max(0f, (ArenaSize.y * 0.5f) + EdgeOvershoot - _size);

			// The point on the ground the camera is looking at, then backed off along the tilt to get
			// the camera's own position. Solving for the look-at point rather than the camera
			// position keeps the clamp expressed in the arena's own coordinates.
			Vector3 groundTarget = new Vector3(
				Mathf.Clamp(center.x, ArenaCenter.x - limitX, ArenaCenter.x + limitX),
				Mathf.Clamp(center.y, ArenaCenter.y - limitY, ArenaCenter.y + limitY),
				0f);

			Vector3 target = groundTarget + ArenaTilt.ToCamera * DistanceForSize(_size);

			Vector3 smoothed = Vector3.SmoothDamp(transform.position - _shakeOffset, target,
				ref _positionVelocity, SmoothTime);

			// Shake is applied after smoothing and outside the damp state, so it never feeds back
			// into the follow velocity and the camera doesn't drift while it rattles.
			if (_shakeAmplitude > 0f)
			{
				_shakeAmplitude = Mathf.Max(0f, _shakeAmplitude - _shakeDecayPerSecond * Time.deltaTime);
				// Shaken across the camera's own right and up, not along world X/Y. With the camera
				// pitched back, a world-Y shake mostly pushes the view toward and away from the
				// ground, which reads as a zoom wobble instead of a rattle.
				_shakeOffset =
					transform.right * Random.Range(-_shakeAmplitude, _shakeAmplitude) +
					transform.up * Random.Range(-_shakeAmplitude, _shakeAmplitude);
			}
			else
			{
				_shakeOffset = Vector3.zero;
			}

			transform.position = smoothed + _shakeOffset;
		}
	}
}
