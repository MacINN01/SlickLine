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
	/// the whole behaviour is a couple of hundred lines and fully deterministic, which matters more
	/// here than the features a virtual camera would bring.
	///
	/// **Perspective, pitched back.** Gameplay is untouched by that: every collider, all movement and
	/// the oil grid still live in the Z=0 plane. <see cref="ArenaTilt"/> holds the angle and the
	/// geometry, and explains why sprites that should stand up need counter-rotating.
	///
	/// Every size below still means *half the ground height covered*, exactly what
	/// `orthographicSize` used to mean, and is converted to a camera distance here. That is
	/// deliberate: the framing numbers were tuned by eye against the old projection and they keep
	/// their meaning across the change.
	/// </summary>
	[RequireComponent(typeof(Camera))]
	public class ArenaCamera : MonoBehaviour
	{
		[Header("Tilt")]
		[Tooltip("Camera pitch in degrees off straight-down. 0 is a flat top-down view. Every billboard in the scene follows this.")]
		[Range(0f, 65f)] public float TiltDegrees = ArenaTilt.DefaultDegrees;

		[Tooltip("Vertical field of view. Narrow keeps the perspective gentle; wide exaggerates the depth and bows the arena edges.")]
		[Range(12f, 70f)] public float FieldOfView = 15f;

		[Tooltip("Orthographic lens instead of perspective. The old flat look when combined with TiltDegrees 0; exists so capture builds can compare lenses without a rebuild.")]
		public bool Orthographic;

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

		[Header("Solo focus")]
		[Tooltip("Half-height of ground covered while playing solo against the bot. The two-player framing exists to keep both humans on screen; solo, the screen belongs to the one human, so the view sits closer, Brawl-Stars style.")]
		public float FocusSize = 9.5f;

		[Tooltip("Fraction of the human-to-bot distance the view leads by, so the fight is on screen without the camera abandoning the player.")]
		[Range(0f, 0.5f)] public float FocusLeadFraction = 0.35f;

		[Tooltip("Cap on that lead, in world units.")]
		public float MaximumFocusLead = 3f;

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

		/// <summary>Half the ground height currently framed. What `orthographicSize` used to hold.</summary>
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
			ApplyCommandLineOverrides();
			ApplyLens();

			// Start already in place. A perspective camera framing this depot sits tens of units
			// back, so without the snap the first fraction of a second of every round is the camera
			// smooth-damping in from wherever the scene left it.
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

		private void OnDestroy()
		{
			if (_instance == this)
			{
				_instance = null;
			}
		}

		/// <summary>
		/// Lens overrides from the player's command line, so one build can capture every candidate
		/// projection: `-slFov 15`, `-slTilt 0`, `-slOrtho`. Batch captures only exercise the public
		/// API, so a lens that ships broken would otherwise need a rebuild per variant to notice.
		/// </summary>
		private void ApplyCommandLineOverrides()
		{
			string[] args = System.Environment.GetCommandLineArgs();
			for (int i = 0; i < args.Length; i++)
			{
				if (string.Equals(args[i], "-slOrtho", System.StringComparison.OrdinalIgnoreCase))
				{
					Orthographic = true;
					continue;
				}

				if (i + 1 >= args.Length
				    || !float.TryParse(args[i + 1], System.Globalization.NumberStyles.Float,
					    System.Globalization.CultureInfo.InvariantCulture, out float value))
				{
					continue;
				}

				if (string.Equals(args[i], "-slFov", System.StringComparison.OrdinalIgnoreCase))
				{
					FieldOfView = Mathf.Clamp(value, 12f, 70f);
				}
				else if (string.Equals(args[i], "-slTilt", System.StringComparison.OrdinalIgnoreCase))
				{
					TiltDegrees = Mathf.Clamp(value, 0f, 65f);
				}
			}
		}

		/// <summary>Publishes the tilt and sets up the lens and the transparency sort axis.</summary>
		private void ApplyLens()
		{
			ArenaTilt.Degrees = TiltDegrees;

			if (_camera == null)
			{
				return;
			}

			_camera.orthographic = Orthographic;
			if (Orthographic)
			{
				// _size is 0 when OnValidate runs before Awake; the edit-time view just needs
				// something sensible.
				_camera.orthographicSize = _size > 0f ? _size : MaximumSize;
			}
			else
			{
				_camera.fieldOfView = FieldOfView;
			}
			transform.rotation = ArenaTilt.CameraRotation;

			// Depth for transparent sprites comes from world Y rather than distance to the camera.
			// Distance is wrong once the camera is pitched: a tall billboard's centre can be nearer
			// than a short thing standing in front of it. Sorting on Y means "lower on the ground
			// draws in front". This only breaks ties *within* a sorting order, so the scene's
			// explicit orders - floor, plates, walls, props, characters - all still win first.
			_camera.transparencySortMode = TransparencySortMode.CustomAxis;
			_camera.transparencySortAxis = new Vector3(0f, 1f, 0f);
		}

		/// <summary>
		/// Camera distance needed to frame `size` of ground half-height.
		///
		/// The ground is inclined to the image plane, so it images shorter than it is - hence the
		/// cos(tilt). This is the flat-plane approximation and ignores that a tilted plane images as
		/// a trapezoid rather than a rectangle; across this tilt range the error is a fraction of
		/// Padding, against solving the trapezoid every frame for a camera that is being
		/// smooth-damped anyway.
		/// </summary>
		private float DistanceForSize(float size)
		{
			float halfFov = FieldOfView * 0.5f * Mathf.Deg2Rad;
			float tilt = TiltDegrees * Mathf.Deg2Rad;
			return size * Mathf.Cos(tilt) / Mathf.Max(0.01f, Mathf.Tan(halfFov));
		}

		/// <summary>
		/// Ground width covered per unit of size. Narrower than the plain aspect ratio, because the
		/// pitched plane also loses width to foreshortening.
		/// </summary>
		private float WidthPerSize
		{
			get
			{
				return Mathf.Max(0.1f, _camera.aspect)
					* Mathf.Cos(TiltDegrees * Mathf.Deg2Rad);
			}
		}

		/// <summary>
		/// Solo-vs-bot framing: the view belongs to the human, at a fixed, closer size, led a
		/// little toward the bot so the threat is on screen. Falls through to group framing when
		/// the mode is off or the human is dead - the bot winning is still worth watching.
		/// </summary>
		private bool ComputeSoloFraming(RoundManager round, out Vector2 center, out float targetSize)
		{
			center = Vector2.zero;
			targetSize = 0f;

			// Exactly one human: the screen is theirs whichever side they play. Two bots fall
			// through to group framing below.
			if (!MatchMode.SoloHuman)
			{
				return false;
			}

			SlicklinePlayer human = null;
			SlicklinePlayer other = null;
			for (int i = 0; i < round.PlayerCount; i++)
			{
				SlicklinePlayer player = round.GetPlayer(i);
				if (player == null || !player.IsAlive)
				{
					continue;
				}

				if (player.Role == MatchMode.HumanRole)
				{
					human = player;
				}
				else
				{
					other = player;
				}
			}

			if (human == null)
			{
				return false;
			}

			Vector2 lead = other != null
				? Vector2.ClampMagnitude((other.Position - human.Position) * FocusLeadFraction,
					MaximumFocusLead)
				: Vector2.zero;

			center = human.Position + lead;
			targetSize = Mathf.Clamp(FocusSize, MinimumSize, MaximumSize);
			return true;
		}

		/// <summary>Two-player framing: the bounding box of everyone still alive.</summary>
		private bool ComputeGroupFraming(RoundManager round, out Vector2 center, out float targetSize)
		{
			center = Vector2.zero;
			targetSize = 0f;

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
				return false;
			}

			center = (min + max) * 0.5f;
			Vector2 span = max - min;

			// Size is half the ground *height* framed, so a horizontal span converts through the
			// ground width per size rather than the raw aspect ratio.
			float sizeForHeight = (span.y * 0.5f) + Padding;
			float sizeForWidth = ((span.x * 0.5f) + Padding) / WidthPerSize;
			targetSize = Mathf.Clamp(Mathf.Max(sizeForHeight, sizeForWidth), MinimumSize, MaximumSize);
			return true;
		}

		private void LateUpdate()
		{
			RoundManager round = RoundManager.Instance;
			if (round == null || round.PlayerCount == 0)
			{
				return;
			}

			Vector2 center;
			float targetSize;
			if (!ComputeSoloFraming(round, out center, out targetSize)
			    && !ComputeGroupFraming(round, out center, out targetSize))
			{
				return;
			}

			_size = Mathf.SmoothDamp(_size, targetSize, ref _sizeVelocity, SmoothTime);
			if (Orthographic)
			{
				_camera.orthographicSize = _size;
			}

			// Keep the view inside the arena. Uses the smoothed size so clamping and zoom agree.
			float limitX = Mathf.Max(0f, (ArenaSize.x * 0.5f) + EdgeOvershoot - _size * WidthPerSize);
			float limitY = Mathf.Max(0f, (ArenaSize.y * 0.5f) + EdgeOvershoot - _size);

			// Solve for the point on the ground the camera looks at, then back off along the tilt.
			// Clamping the look-at point rather than the camera keeps the bounds expressed in the
			// arena's own coordinates.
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
				// Along the camera's own right and up, not world X/Y: with the camera pitched back a
				// world-Y shake mostly pushes the view toward and away from the ground, which reads
				// as a zoom wobble instead of a rattle.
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
