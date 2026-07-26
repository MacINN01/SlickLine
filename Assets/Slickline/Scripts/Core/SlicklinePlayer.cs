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

		public Character Character { get; private set; }
		public Health Health { get; private set; }
		public CharacterMovement Movement { get; private set; }

		/// <summary>False once this player has been eliminated (0 HP).</summary>
		public bool IsAlive { get; private set; } = true;

		public Vector2 Position => transform.position;

		private void Awake()
		{
			Character = GetComponent<Character>();
			Health = GetComponent<Health>();
			Movement = Character.FindAbility<CharacterMovement>();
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
