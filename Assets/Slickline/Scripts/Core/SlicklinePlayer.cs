using MoreMountains.TopDownEngine;
using UnityEngine;

namespace Slickline
{
	public enum PlayerRole
	{
		Hunter,
		Slick
	}

	/// <summary>
	/// Role tag + lifecycle glue that sits next to the TopDown Engine's Character.
	///
	/// The brief asks for one shared PlayerController with role-specific components. In this
	/// project the "shared controller" is the engine's own Character + TopDownController2D +
	/// CharacterMovement stack, and this component is the thin layer on top that says which side
	/// the character plays for, keeps the round manager informed, and exposes the handful of
	/// references every role-specific component needs (health, movement, oil field).
	/// </summary>
	[RequireComponent(typeof(Character))]
	public class SlicklinePlayer : MonoBehaviour
	{
		[Header("Identity")]
		public PlayerRole Role = PlayerRole.Hunter;

		[Tooltip("Shown on the HUD and on the end-of-round screen.")]
		public string DisplayName = "Hunter";

		[Tooltip("Used for the HUD panel accent and the health bar fill.")]
		public Color RoleColor = new Color(1f, 0.45f, 0.2f);

		[Header("Hit feedback")]
		[Tooltip("Seconds the role disc flashes white and swells after taking damage.")]
		public float HitFlashDuration = 0.14f;

		[Tooltip("How much larger the disc pops on a hit. 1 = no pop.")]
		public float HitFlashScale = 1.25f;

		[Tooltip("Damage in one hit at or above which the game freezes for a few frames. Keeps hit stop for Charges and point-blank Scatter Gun shots rather than every flame tick.")]
		public float HeavyHitDamage = 12f;

		[Header("Critical health")]
		[Tooltip("Health fraction below which the character's disc pulses a warning colour.")]
		[Range(0f, 1f)] public float CriticalHealth01 = 0.3f;

		public Color CriticalColor = new Color(1f, 0.25f, 0.25f);

		[Header("Motion")]
		[Tooltip("Degrees the body leans into its own movement. 0 disables the lean.")]
		public float LeanDegrees = 9f;

		[Tooltip("Height of the run bob, as a fraction of the body's size.")]
		public float BobAmount = 0.07f;

		[Tooltip("Bobs per second at full speed.")]
		public float BobRate = 7f;

		[Tooltip("Speed treated as 'full sprint' when scaling lean and bob.")]
		public float ReferenceSpeed = 8f;

		public Character Character { get; private set; }
		public Health Health { get; private set; }
		public CharacterMovement Movement { get; private set; }

		/// <summary>False once this player has been eliminated (0 HP).</summary>
		public bool IsAlive { get; private set; } = true;

		public Vector2 Position => transform.position;

		private SpriteRenderer _discRenderer;
		private Color _discColor;
		private Vector3 _discScale;
		private float _flashRemaining;
		private float _lastHealth;

		private Transform _model;
		private Vector3 _modelScale;
		private Vector2 _previousPosition;
		private float _bobPhase;
		private float _smoothedSpeed;

		private void Awake()
		{
			Character = GetComponent<Character>();
			Health = GetComponent<Health>();
			Movement = Character.FindAbility<CharacterMovement>();

			// The body sprite. Leaning and bobbing it - rather than the root - keeps the collider,
			// the aim marker and the oil brush exactly where the simulation put them.
			_model = transform.Find("Model");
			if (_model != null)
			{
				_modelScale = _model.localScale;
			}

			_previousPosition = transform.position;

			// The role disc under the sprite is the one thing on a character that is a flat colour,
			// which makes it the readable surface to flash. Found by name because the scene builder
			// creates it there; a missing disc just means no flash, never an error.
			Transform disc = transform.Find("Base");
			_discRenderer = disc != null ? disc.GetComponent<SpriteRenderer>() : null;
			if (_discRenderer != null)
			{
				_discColor = _discRenderer.color;
				_discScale = disc.localScale;
			}
		}

		private void Update()
		{
			TrackDamage();
			UpdateFlash();
			UpdateBody();
		}

		/// <summary>
		/// Polls health rather than subscribing: the engine's Health raises OnHit only for some
		/// damage paths, and every hit in this game should flash. A float compare per frame is
		/// cheaper than the bug where one weapon silently has no feedback.
		/// </summary>
		private void TrackDamage()
		{
			if (Health == null)
			{
				return;
			}

			float current = Health.CurrentHealth;
			if (current < _lastHealth - 0.01f && IsAlive)
			{
				_flashRemaining = HitFlashDuration;
				ReactToHit(_lastHealth - current);
			}
			_lastHealth = current;
		}

		/// <summary>
		/// Everything a hit does besides subtracting health. Scaled by the size of the hit, so a
		/// flamethrower tick is a couple of sparks and a Charge is a freeze, a kick and a shower -
		/// the feedback tells the player how badly they were hit before they read the bar.
		/// </summary>
		private void ReactToHit(float amount)
		{
			Vector2 direction = Health.LastDamageDirection;
			if (direction.sqrMagnitude < 0.0001f)
			{
				direction = Random.insideUnitCircle.normalized;
			}
			else
			{
				direction.Normalize();
			}

			float weight = Mathf.Clamp01(amount / Mathf.Max(1f, HeavyHitDamage));

			ImpactBurst.Spawn(
				(Vector2)transform.position + direction * 0.3f,
				direction,
				Mathf.RoundToInt(Mathf.Lerp(3f, 14f, weight)),
				Mathf.Lerp(3f, 8f, weight),
				Mathf.Lerp(0.09f, 0.2f, weight),
				Color.Lerp(new Color(1f, 0.95f, 0.8f, 0.9f), RoleColor, 0.35f),
				Mathf.Lerp(0.25f, 0.5f, weight));

			ArenaCamera.Kick(direction, Mathf.Lerp(0.05f, 0.35f, weight));

			if (amount >= HeavyHitDamage)
			{
				Juice.HitStop(Mathf.Lerp(0.05f, 0.09f, weight));
			}
		}

		/// <summary>
		/// Lean and bob. Reads speed from the transform rather than the controller so it works the
		/// same whether the character is walking, dashing or being knocked back by a Charge.
		/// </summary>
		private void UpdateBody()
		{
			if (_model == null)
			{
				return;
			}

			Vector2 position = transform.position;
			Vector2 delta = position - _previousPosition;
			_previousPosition = position;

			if (!IsAlive)
			{
				_model.localScale = _modelScale;
				_model.localRotation = Quaternion.identity;
				return;
			}

			float deltaTime = Mathf.Max(0.0001f, Time.deltaTime);
			float speed = delta.magnitude / deltaTime;
			// Smoothed so a single frame of collision jitter doesn't snap the body sideways.
			_smoothedSpeed = Mathf.Lerp(_smoothedSpeed, speed, Mathf.Clamp01(deltaTime * 12f));
			float speed01 = Mathf.Clamp01(_smoothedSpeed / Mathf.Max(0.01f, ReferenceSpeed));

			_bobPhase += deltaTime * BobRate * speed01;
			float bob = Mathf.Sin(_bobPhase * Mathf.PI * 2f) * BobAmount * speed01;

			// Squash and stretch stay volume-preserving: what the bob adds in height it takes off
			// the width, so the body pumps instead of inflating.
			_model.localScale = new Vector3(
				_modelScale.x * (1f - bob),
				_modelScale.y * (1f + bob),
				_modelScale.z);

			float lean = -Mathf.Clamp(delta.x / deltaTime / Mathf.Max(0.01f, ReferenceSpeed), -1f, 1f) * LeanDegrees;
			_model.localRotation = Quaternion.Slerp(_model.localRotation,
				Quaternion.Euler(0f, 0f, lean), Mathf.Clamp01(deltaTime * 10f));
		}

		private void UpdateFlash()
		{
			if (_discRenderer == null)
			{
				return;
			}

			// A character on its last third of health pulses towards red. It is the one piece of
			// state a player has to read off the other character rather than off their own panel,
			// so it belongs in the world and not only in the HUD.
			Color baseColor = _discColor;
			float criticalPulse = 0f;
			if (IsAlive && Health != null && Health.MaximumHealth > 0f)
			{
				float health01 = Health.CurrentHealth / Health.MaximumHealth;
				if (health01 <= CriticalHealth01)
				{
					// Beats faster the closer to death the character is.
					float rate = Mathf.Lerp(9f, 4f, health01 / Mathf.Max(0.01f, CriticalHealth01));
					criticalPulse = (0.5f + Mathf.Sin(Time.time * rate) * 0.5f) * 0.75f;
					baseColor = Color.Lerp(_discColor, CriticalColor, criticalPulse);
				}
			}

			if (_flashRemaining <= 0f)
			{
				_discRenderer.color = baseColor;
				_discRenderer.transform.localScale = _discScale * (1f + criticalPulse * 0.06f);
				return;
			}

			_flashRemaining = Mathf.Max(0f, _flashRemaining - Time.deltaTime);
			float t = HitFlashDuration <= 0f ? 0f : _flashRemaining / HitFlashDuration;

			_discRenderer.color = Color.Lerp(baseColor, Color.white, t);
			_discRenderer.transform.localScale = _discScale * Mathf.Lerp(1f, HitFlashScale, t);
		}

		private void OnEnable()
		{
			if (Health != null)
			{
				Health.OnDeath += HandleDeath;
			}
		}

		private void OnDisable()
		{
			if (Health != null)
			{
				Health.OnDeath -= HandleDeath;
			}
		}

		private void Start()
		{
			RoundManager.Instance?.RegisterPlayer(this);
		}

		private void HandleDeath()
		{
			if (!IsAlive)
			{
				return;
			}

			IsAlive = false;

			// The end screen takes a moment to appear, so the elimination itself needs a beat of
			// its own or the round looks like it just stopped.
			EffectRing.Spawn(transform.position, 0.4f, 4.5f, 0.5f, RoleColor, 0.3f);
			EffectRing.Spawn(transform.position, 0.2f, 2.2f, 0.25f, new Color(1f, 1f, 1f, 0.85f), 0.5f);
			ImpactBurst.Spawn(transform.position, Vector2.zero, 22, 7.5f, 0.24f,
				new Color(RoleColor.r, RoleColor.g, RoleColor.b, 0.95f), 0.8f);
			ImpactBurst.Spawn(transform.position, Vector2.zero, 10, 4f, 0.18f,
				new Color(1f, 1f, 1f, 0.9f), 0.5f);

			ArenaCamera.Shake(0.7f, 0.5f);
			// Snap in and freeze: an elimination ends the round, and the last frame of it should be
			// legible before the end screen drops over the top.
			ArenaCamera.Punch(-1.1f);
			Juice.HitStop(0.14f, 0.02f);

			RoundManager.Instance?.NotifyPlayerEliminated(this);
		}

		/// <summary>Stops the character taking input - used when the round ends.</summary>
		public void FreezeForRoundEnd()
		{
			if (!IsAlive || Character == null)
			{
				return;
			}

			Character.Freeze();
		}
	}
}
