using MoreMountains.TopDownEngine;
using UnityEngine;

namespace Slickline
{
	/// <summary>
	/// The Hunter's side of the oil. Standing in a slick costs it speed and grip, which is what
	/// turns the Slick's painting into map control rather than decoration: before this, oil did
	/// nothing to the Hunter at all, so the Slick could cover the arena and still be ignored.
	///
	/// It is the mirror of <see cref="SlickOil"/>'s surface handling and uses the same channel
	/// (<c>MovementSpeedMultiplier</c>), which is free on the Hunter - temporary effects such as the
	/// Burst slow ride the engine's separate ContextSpeedStack, so the two multiply cleanly.
	///
	/// A CharacterAbility so the Character owns its update order and freezes it at round end.
	/// </summary>
	public class OilTraction : CharacterAbility
	{
		[Header("On oil")]
		[Tooltip("Speed multiplier while standing in oil. The Slick is still much faster there - this only stops the Hunter treating a slick as normal ground.")]
		public float OiledSpeedMultiplier = 0.78f;

		[Tooltip("Acceleration while on oil. Low = the Hunter slides through turns instead of cornering.")]
		public float OiledAcceleration = 5.5f;

		[Header("Feedback")]
		[Tooltip("Seconds between the small skid rings drawn under a Hunter moving through oil.")]
		public float SkidInterval = 0.28f;

		public Color SkidColor = new Color(0.75f, 0.72f, 0.9f, 0.3f);

		/// <summary>True while this character is standing in oil. Read by the HUD.</summary>
		public bool IsOnOil { get; private set; }

		private float _dryAcceleration;
		private float _dryDeceleration;
		private float _nextSkidTime;

		protected override void Initialization()
		{
			base.Initialization();

			if (_characterMovement != null)
			{
				// Captured rather than hard-coded so the scene stays the single source of truth for
				// how the Hunter handles on dry ground.
				_dryAcceleration = _characterMovement.Acceleration;
				_dryDeceleration = _characterMovement.Deceleration;
				_characterMovement.InterpolateMovementSpeed = true;
			}
		}

		public override void ProcessAbility()
		{
			base.ProcessAbility();

			OilField field = OilField.Instance;
			if (field == null || _characterMovement == null)
			{
				return;
			}

			Vector2 position = transform.position;
			IsOnOil = field.IsOiled(position);

			_characterMovement.MovementSpeedMultiplier = IsOnOil ? OiledSpeedMultiplier : 1f;
			_characterMovement.Acceleration = IsOnOil ? OiledAcceleration : _dryAcceleration;
			_characterMovement.Deceleration = IsOnOil ? OiledAcceleration : _dryDeceleration;

			HandleSkid(position);
		}

		/// <summary>Faint rings under the boots while sliding, so losing grip is visible, not just felt.</summary>
		private void HandleSkid(Vector2 position)
		{
			if (!IsOnOil || _controller == null || Time.time < _nextSkidTime)
			{
				return;
			}

			if (_controller.Speed.magnitude < 1.5f)
			{
				return;
			}

			_nextSkidTime = Time.time + SkidInterval;
			EffectRing.Spawn(position, 0.2f, 1.1f, 0.45f, SkidColor, 0.25f, -40);

			// Oil kicked up behind the boots. Thrown against the direction of travel, so the spray
			// reads as the Hunter fighting the surface rather than gliding over it.
			Vector2 travel = new Vector2(_controller.Speed.x, _controller.Speed.y);
			if (travel.sqrMagnitude > 0.01f)
			{
				ImpactBurst.Spawn(position, -travel.normalized, 3, 2.4f, 0.1f,
					new Color(0.18f, 0.15f, 0.24f, 0.75f), 0.4f, 35f, -39);
			}
		}
	}
}
