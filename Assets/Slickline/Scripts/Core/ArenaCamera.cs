using UnityEngine;

namespace Slickline
{
	/// <summary>
	/// Shared top-down camera for two local players, in the spirit of Brawl Stars' arena framing:
	/// one view that always contains both players, zooming out as they separate and pulling back
	/// in as they close. Clamped to the arena so the camera never shows the void outside the walls.
	///
	/// Written by hand instead of using Cinemachine so the project has no Cinemachine dependency -
	/// the whole behaviour is 60 lines and fully deterministic, which matters more here than the
	/// features a virtual camera would bring.
	/// </summary>
	[RequireComponent(typeof(Camera))]
	public class ArenaCamera : MonoBehaviour
	{
		[Header("Framing")]
		[Tooltip("Smallest orthographic size, used when both players are on top of each other.")]
		public float MinimumSize = 8f;

		[Tooltip("Largest orthographic size, used when players are at opposite corners.")]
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
		[Tooltip("Orthographic size while playing solo against the bot. The two-player framing exists to keep both humans on screen; solo, the screen belongs to the one human, so the view sits closer, Brawl-Stars style.")]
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
			_camera.orthographic = true;
		}

		private void OnDestroy()
		{
			if (_instance == this)
			{
				_instance = null;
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

			// Orthographic size is half the view height, so the horizontal span has to be
			// converted through the aspect ratio before comparing.
			float sizeForHeight = (span.y * 0.5f) + Padding;
			float sizeForWidth = ((span.x * 0.5f) + Padding) / Mathf.Max(0.1f, _camera.aspect);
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

			_camera.orthographicSize = Mathf.SmoothDamp(_camera.orthographicSize, targetSize,
				ref _sizeVelocity, SmoothTime);

			// Keep the view inside the arena. Uses the smoothed size so clamping and zoom agree.
			float halfHeight = _camera.orthographicSize;
			float halfWidth = halfHeight * _camera.aspect;
			float limitX = Mathf.Max(0f, (ArenaSize.x * 0.5f) + EdgeOvershoot - halfWidth);
			float limitY = Mathf.Max(0f, (ArenaSize.y * 0.5f) + EdgeOvershoot - halfHeight);

			Vector3 target = new Vector3(
				Mathf.Clamp(center.x, ArenaCenter.x - limitX, ArenaCenter.x + limitX),
				Mathf.Clamp(center.y, ArenaCenter.y - limitY, ArenaCenter.y + limitY),
				transform.position.z);

			Vector3 smoothed = Vector3.SmoothDamp(transform.position - _shakeOffset, target,
				ref _positionVelocity, SmoothTime);

			// Shake is applied after smoothing and outside the damp state, so it never feeds back
			// into the follow velocity and the camera doesn't drift while it rattles.
			if (_shakeAmplitude > 0f)
			{
				_shakeAmplitude = Mathf.Max(0f, _shakeAmplitude - _shakeDecayPerSecond * Time.deltaTime);
				_shakeOffset = new Vector3(
					Random.Range(-_shakeAmplitude, _shakeAmplitude),
					Random.Range(-_shakeAmplitude, _shakeAmplitude),
					0f);
			}
			else
			{
				_shakeOffset = Vector3.zero;
			}

			transform.position = smoothed + _shakeOffset;
		}
	}
}
