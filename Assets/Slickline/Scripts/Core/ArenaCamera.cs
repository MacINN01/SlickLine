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
	///
	/// **Four things stop the tighter framing being uncomfortable.** The zoom the scene builder
	/// ships is roughly a third closer than the one this camera was first tuned for, and at that
	/// distance the follow's own behaviour starts to show:
	///
	/// - a <see cref="DeadZone"/>, so a player shuffling on the spot does not drag the arena;
	/// - split <see cref="ZoomOutSmoothTime"/> / <see cref="ZoomInSmoothTime"/>, so widening is a
	///   fast correction and closing back in is a slow, ignorable one;
	/// - an <see cref="AimLead"/> toward where the Hunter is pointing, which is what buys back the
	///   reach a closer view costs - the Harpoon is longer than half the frame;
	/// - a snap on the first framed frame, because a round should open on the fight rather than
	///   glide in from wherever the scene was saved.
	///
	/// The cap on <see cref="MaximumSize"/> is the one honest compromise: two players on one screen
	/// can still separate further than the frame holds, and past that the HUD's edge markers are
	/// what say where they went.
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

		[Tooltip("World units the framing point may drift before the camera follows it at all. Stops the view creeping under a player who is only shuffling on the spot, which at this zoom reads as the whole arena sliding.")]
		public float DeadZone = 0.7f;

		[Header("Zoom")]
		[Tooltip("Seconds to widen the view. Short on purpose: someone leaving the frame is worse than a quick pull-back.")]
		public float ZoomOutSmoothTime = 0.16f;

		[Tooltip("Seconds to close the view back in. Long on purpose: a camera that snaps in the instant two players brush past each other is the classic arena-camera nausea.")]
		public float ZoomInSmoothTime = 0.7f;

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

		[Header("Aim lead")]
		[Tooltip("How far the view slides toward where the Hunter is pointing, in world units at full deflection. This is what buys back the reach the tighter zoom costs: the harpoon is longer than half the frame, so without a lead its target sits off screen.")]
		public float AimLead = 4.5f;

		[Tooltip("Seconds the aim lead takes to follow the cursor. Slower than the follow itself, so flicking the mouse across the screen does not throw the camera.")]
		public float AimLeadSmoothTime = 0.28f;

		[Tooltip("Fraction of Padding the aim lead may spend while framing two players. The two-player frame's contract is that it contains both of them, and the only slack it has to lead into is the padding it already keeps.")]
		[Range(0f, 1f)] public float GroupAimLeadBudget = 0.5f;

		[Header("Shake")]
		[Tooltip("Scales every shake request at once, so the whole game's punch is one number.")]
		public float ShakeScale = 1f;

		[Tooltip("Largest offset a shake may reach, in world units. Stops stacked hits throwing the view off the arena.")]
		public float MaximumShake = 0.85f;

		private static ArenaCamera _instance;

		/// <summary>The live arena camera, or null outside a round. Read by the HUD's edge markers.</summary>
		public static ArenaCamera Instance
		{
			get
			{
				if (_instance == null)
				{
					_instance = FindObjectOfType<ArenaCamera>();
				}
				return _instance;
			}
		}

		private Camera _camera;
		private Vector3 _positionVelocity;
		private float _sizeVelocity;
		private float _shakeAmplitude;
		private float _shakeDecayPerSecond;
		private Vector3 _shakeOffset;

		/// <summary>Half the ground height currently framed. What `orthographicSize` used to hold.</summary>
		private float _size;

		/// <summary>
		/// Half the ground height currently framed, in world units. Exposed for the scripted
		/// capture: under a perspective lens there is no `orthographicSize` to read back, so
		/// without this the framing is the one part of the camera nothing can measure.
		/// </summary>
		public float FramedSize => _size;

		/// <summary>How far the view is currently leaning toward the Hunter's aim, in world units.</summary>
		public Vector2 CurrentAimLead => _aimLead;

		/// <summary>Where the framing point sat last frame, so the dead zone has something to measure against.</summary>
		private Vector2 _heldCenter;

		/// <summary>Smoothed aim lead, in world units. Damped separately from the follow so the two do not fight.</summary>
		private Vector2 _aimLead;
		private Vector2 _aimLeadVelocity;

		/// <summary>The Hunter whose aim leads the view. Re-resolved whenever it goes away.</summary>
		private HunterWeapon _aimSource;

		/// <summary>
		/// False until the first frame that finds a player. The camera snaps to that framing instead
		/// of damping into it, so a round opens on the fight rather than gliding in from wherever the
		/// scene was saved.
		/// </summary>
		private bool _framed;

		/// <summary>
		/// Adds a shake. Static so anything that lands a hit can ask for one without holding a
		/// reference; a missing camera is a no-op rather than an error, which keeps the self-test
		/// and any camera-less scene working.
		/// </summary>
		public static void Shake(float amplitude, float duration = 0.2f)
		{
			ArenaCamera camera = Instance;
			if (camera == null)
			{
				return;
			}

			camera.AddShake(amplitude, duration);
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

			if (!MatchMode.SoloVsBot)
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

		/// <summary>
		/// The Hunter's weapon, which is the only thing in the game that has a cursor and therefore
		/// the only thing that can say where the player wants to look. Cached; the search only runs
		/// while there is nothing cached, which is the handful of frames before the players register.
		/// </summary>
		private HunterWeapon AimSource(RoundManager round)
		{
			if (_aimSource != null)
			{
				return _aimSource;
			}

			for (int i = 0; i < round.PlayerCount; i++)
			{
				SlicklinePlayer player = round.GetPlayer(i);
				if (player == null || player.Role != PlayerRole.Hunter)
				{
					continue;
				}

				HunterWeapon weapon = player.GetComponent<HunterWeapon>();
				if (weapon != null)
				{
					_aimSource = weapon;
					return weapon;
				}
			}

			return null;
		}

		/// <summary>
		/// How far to slide the view toward where the Hunter is pointing. Damped on its own state so
		/// it composes with the follow instead of fighting it.
		/// </summary>
		private Vector2 UpdateAimLead(RoundManager round, bool solo)
		{
			Vector2 desired = Vector2.zero;
			HunterWeapon source = AimLead > 0f ? AimSource(round) : null;

			if (source != null && source.isActiveAndEnabled)
			{
				Vector2 lead01 = source.AimLead01;
				// A world step covers a different fraction of the frame on each axis - the view is
				// `_size` of ground tall but `_size * WidthPerSize` wide - so the X term carries that
				// factor and both axes end up leading by the same fraction of the screen. AimLead is
				// therefore quoted in the vertical units, which are the same units as the sizes above.
				desired = new Vector2(lead01.x * AimLead * WidthPerSize, lead01.y * AimLead);

				if (!solo)
				{
					// Two-player framing promises to contain both players, and the only room it has
					// to lead into is the padding it already keeps off the edges.
					desired = Vector2.ClampMagnitude(desired, Padding * GroupAimLeadBudget);
				}
			}

			_aimLead = Vector2.SmoothDamp(_aimLead, desired, ref _aimLeadVelocity, AimLeadSmoothTime);
			return _aimLead;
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
			bool solo = ComputeSoloFraming(round, out center, out targetSize);
			if (!solo && !ComputeGroupFraming(round, out center, out targetSize))
			{
				return;
			}

			// Dead zone: below it the framing point is treated as not having moved at all. At this
			// zoom a player shuffling on the spot otherwise drags the whole arena with them.
			if (_framed && (center - _heldCenter).sqrMagnitude < DeadZone * DeadZone)
			{
				center = _heldCenter;
			}
			else
			{
				_heldCenter = center;
			}

			center += UpdateAimLead(round, solo);

			// Asymmetric on purpose. Widening is a correction - somebody is about to leave the frame -
			// so it happens quickly; closing back in is a comfort move and is allowed to take its time.
			float zoomSmoothTime = targetSize > _size ? ZoomOutSmoothTime : ZoomInSmoothTime;
			_size = _framed
				? Mathf.SmoothDamp(_size, targetSize, ref _sizeVelocity, zoomSmoothTime)
				: targetSize;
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

			// The first framed frame snaps. Awake can only guess the opening shot - the players
			// register in their own Start - so without this every round opens on a glide in from
			// the middle of the arena.
			Vector3 smoothed;
			if (_framed)
			{
				smoothed = Vector3.SmoothDamp(transform.position - _shakeOffset, target,
					ref _positionVelocity, SmoothTime);
			}
			else
			{
				smoothed = target;
				_positionVelocity = Vector3.zero;
				_sizeVelocity = 0f;
				_framed = true;
			}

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
