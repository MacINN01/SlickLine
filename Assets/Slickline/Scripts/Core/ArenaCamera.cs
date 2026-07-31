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

		[Header("Shake")]
		[Tooltip("Scales every shake request at once, so the whole game's punch is one number.")]
		public float ShakeScale = 1f;

		[Tooltip("Largest offset a shake may reach, in world units. Stops stacked hits throwing the view off the arena.")]
		public float MaximumShake = 0.85f;

		[Header("Kick & punch")]
		[Tooltip("Largest directional kick, in world units. A kick shoves the whole view along the direction of a hit; shake only rattles it.")]
		public float MaximumKick = 1.1f;

		[Tooltip("How quickly a kick springs back to centre. Higher = snappier.")]
		public float KickRecovery = 9f;

		[Tooltip("Largest zoom punch, in orthographic size units. Negative punches zoom in.")]
		public float MaximumPunch = 1.6f;

		[Tooltip("How quickly a zoom punch settles back to the framing size.")]
		public float PunchRecovery = 7f;

		private static ArenaCamera _instance;

		private Camera _camera;
		private Vector3 _positionVelocity;
		private float _sizeVelocity;
		private float _currentSize;
		private float _shakeAmplitude;
		private float _shakeDecayPerSecond;
		private Vector3 _shakeOffset;
		private Vector2 _kickOffset;
		private float _punch;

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

		/// <summary>
		/// Shoves the view along <paramref name="direction"/> and lets it spring back. Where shake
		/// says "something loud happened", a kick says which way it went - the flamethrower kicks
		/// back against the aim, a Charge hit kicks along it.
		/// </summary>
		public static void Kick(Vector2 direction, float strength)
		{
			if (direction.sqrMagnitude < 0.0001f || strength <= 0f)
			{
				return;
			}

			if (_instance == null)
			{
				_instance = FindObjectOfType<ArenaCamera>();
				if (_instance == null)
				{
					return;
				}
			}

			Vector2 kick = _instance._kickOffset + direction.normalized * (strength * _instance.ShakeScale);
			_instance._kickOffset = Vector2.ClampMagnitude(kick, _instance.MaximumKick);
		}

		/// <summary>
		/// A one-off zoom step that eases back out. Negative snaps the view in (an elimination),
		/// positive pulls it out (a beacon completing).
		/// </summary>
		public static void Punch(float sizeDelta)
		{
			if (_instance == null)
			{
				_instance = FindObjectOfType<ArenaCamera>();
				if (_instance == null)
				{
					return;
				}
			}

			_instance._punch = Mathf.Clamp(_instance._punch + sizeDelta * _instance.ShakeScale,
				-_instance.MaximumPunch, _instance.MaximumPunch);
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
			_currentSize = _camera.orthographicSize;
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

			// Orthographic size is half the view height, so the horizontal span has to be
			// converted through the aspect ratio before comparing.
			float sizeForHeight = (span.y * 0.5f) + Padding;
			float sizeForWidth = ((span.x * 0.5f) + Padding) / Mathf.Max(0.1f, _camera.aspect);
			float targetSize = Mathf.Clamp(Mathf.Max(sizeForHeight, sizeForWidth), MinimumSize, MaximumSize);

			// The framing size is tracked separately from the camera's own so the zoom punch can be
			// added on top without the damp reading its own effect back in as a new target.
			_currentSize = Mathf.SmoothDamp(_currentSize, targetSize, ref _sizeVelocity, SmoothTime);

			float deltaTime = Time.unscaledDeltaTime;
			_punch = Mathf.MoveTowards(_punch, 0f, Mathf.Abs(_punch) * PunchRecovery * deltaTime +
			                                       0.05f * deltaTime);
			_camera.orthographicSize = Mathf.Max(1f, _currentSize + _punch);

			// Keep the view inside the arena. Uses the smoothed size so clamping and zoom agree.
			float halfHeight = _currentSize;
			float halfWidth = halfHeight * _camera.aspect;
			float limitX = Mathf.Max(0f, (ArenaSize.x * 0.5f) + EdgeOvershoot - halfWidth);
			float limitY = Mathf.Max(0f, (ArenaSize.y * 0.5f) + EdgeOvershoot - halfHeight);

			Vector3 target = new Vector3(
				Mathf.Clamp(center.x, ArenaCenter.x - limitX, ArenaCenter.x + limitX),
				Mathf.Clamp(center.y, ArenaCenter.y - limitY, ArenaCenter.y + limitY),
				transform.position.z);

			Vector3 offset = _shakeOffset + (Vector3)_kickOffset;
			Vector3 smoothed = Vector3.SmoothDamp(transform.position - offset, target,
				ref _positionVelocity, SmoothTime);

			// Shake and kick are applied after smoothing and outside the damp state, so they never
			// feed back into the follow velocity and the camera doesn't drift while it rattles.
			// Both run on unscaled time: a hit stop should freeze the world, not the punch that
			// sold it.
			if (_shakeAmplitude > 0f)
			{
				_shakeAmplitude = Mathf.Max(0f, _shakeAmplitude - _shakeDecayPerSecond * deltaTime);
				_shakeOffset = new Vector3(
					Random.Range(-_shakeAmplitude, _shakeAmplitude),
					Random.Range(-_shakeAmplitude, _shakeAmplitude),
					0f);
			}
			else
			{
				_shakeOffset = Vector3.zero;
			}

			_kickOffset = Vector2.Lerp(_kickOffset, Vector2.zero,
				Mathf.Clamp01(KickRecovery * deltaTime));

			transform.position = smoothed + _shakeOffset + (Vector3)_kickOffset;
		}
	}
}
