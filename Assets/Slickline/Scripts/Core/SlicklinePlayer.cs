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

		public Character Character { get; private set; }
		public Health Health { get; private set; }
		public CharacterMovement Movement { get; private set; }

		/// <summary>False once this player has been eliminated (0 HP).</summary>
		public bool IsAlive { get; private set; } = true;

		public Vector2 Position => transform.position;

		/// <summary>
		/// Running damage total waiting to be shown as a floating number. Stored on the player so
		/// each target accumulates independently and the state dies with them; see DamageNumbers.
		/// </summary>
		public DamageNumbers.Pending PendingDamageNumber;

		private SpriteRenderer _discRenderer;
		private Color _discColor;
		private Vector3 _discScale;
		private float _flashRemaining;
		private float _lastHealth;

		private void Awake()
		{
			Character = GetComponent<Character>();
			Health = GetComponent<Health>();
			Movement = Character.FindAbility<CharacterMovement>();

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

				// One place catches every damage path in the game, which is exactly why the flash
				// lives here - so the sound and the number can't drift out of sync with it.
				float taken = _lastHealth - current;
				DamageNumbers.Report(this, taken);
				SlicklineAudio.Play(Role == PlayerRole.Hunter ? SoundCue.HunterHurt : SoundCue.SlickHurt,
					Position);
			}
			_lastHealth = current;
		}

		private void UpdateFlash()
		{
			if (_discRenderer == null)
			{
				return;
			}

			if (_flashRemaining <= 0f)
			{
				return;
			}

			_flashRemaining = Mathf.Max(0f, _flashRemaining - Time.deltaTime);
			float t = HitFlashDuration <= 0f ? 0f : _flashRemaining / HitFlashDuration;

			_discRenderer.color = Color.Lerp(_discColor, Color.white, t);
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
			// The prefab's own fire colours are left alone here: an elimination is the one moment
			// that should look like an explosion rather than like a team colour.
			SlicklineVfx.Play(VfxKind.Explosion, transform.position, 1.3f);
			SlicklineAudio.Play(SoundCue.Death, Position);
			ArenaCamera.Shake(0.7f, 0.5f);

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
