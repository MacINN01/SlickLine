using MoreMountains.TopDownEngine;
using UnityEngine;

namespace Slickline
{
	/// <summary>
	/// The Slick's defining component: lays oil while moving, moves fast on oil and sluggishly on
	/// dry ground, and manages the oil tank that limits how much it can lay.
	///
	/// It's a CharacterAbility rather than a plain MonoBehaviour so the engine's Character owns its
	/// update order and freezes it with everything else at the end of a round. It takes no input -
	/// laying oil is a consequence of moving, not a button.
	///
	/// Speed feel: dry ground is slow AND sticky (high acceleration, stops dead), oil is fast AND
	/// slippery (low acceleration, drifts). That contrast is what makes the Slick feel unlike the
	/// Hunter beyond the raw speed numbers.
	/// </summary>
	public class SlickOil : CharacterAbility
	{
		[Header("Oil trail")]
		[Tooltip("Radius in world units of the oil laid under the Slick.")]
		public float TrailRadius = 0.75f;

		[Tooltip("Minimum speed before the Slick starts laying oil, so it can't oil a spot by standing still.")]
		public float MinimumSpeedToDeposit = 0.4f;

		[Header("Oil tank")]
		public float TankCapacity = 100f;

		[Tooltip("Tank units spent per newly oiled cell. Only new cells cost anything, so driving over your own slick is free.")]
		public float CostPerCell = 0.35f;

		[Tooltip("Tank units regained per second, always. Tuned so continuous laying drains slowly rather than instantly: the Slick can paint a long ribbon, then has to reuse it while the tank recovers.")]
		public float RefillPerSecond = 14f;

		[Header("Speed on oil vs dry ground")]
		[Tooltip("Speed multiplier while standing on oil.")]
		public float OilSpeedMultiplier = 1.35f;

		[Tooltip("Speed multiplier on dry ground. Combined with the above this is a ~59% difference (brief asks for 30%+).")]
		public float DrySpeedMultiplier = 0.85f;

		[Tooltip("Acceleration on oil. Low = drifty.")]
		public float OilAcceleration = 4f;

		[Tooltip("Acceleration on dry ground. High = immediate, grippy.")]
		public float DryAcceleration = 14f;

		/// <summary>0-1, for the HUD tank bar.</summary>
		public float TankLevel01 => TankCapacity <= 0f ? 0f : Mathf.Clamp01(_tank / TankCapacity);

		public bool IsOnOil { get; private set; }

		private float _tank;
		private Vector2 _lastDepositPosition;
		private bool _hasLastPosition;

		protected override void Initialization()
		{
			base.Initialization();
			_tank = TankCapacity;

			if (_characterMovement != null)
			{
				// Interpolated speed is what makes the oil/dry acceleration difference readable.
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

			ApplySurfaceSpeed();
			HandleDeposit(field, position);
		}

		private void ApplySurfaceSpeed()
		{
			// MovementSpeedMultiplier is the "terrain" channel. Temporary effects such as the
			// Burst slow use the engine's ContextSpeedStack instead, so the two multiply cleanly
			// and neither overwrites the other.
			_characterMovement.MovementSpeedMultiplier = IsOnOil ? OilSpeedMultiplier : DrySpeedMultiplier;
			_characterMovement.Acceleration = IsOnOil ? OilAcceleration : DryAcceleration;
			_characterMovement.Deceleration = IsOnOil ? OilAcceleration : DryAcceleration;
		}

		private void HandleDeposit(OilField field, Vector2 position)
		{
			_tank = Mathf.Min(TankCapacity, _tank + RefillPerSecond * Time.deltaTime);

			bool movingEnough = _controller != null && _controller.Speed.magnitude > MinimumSpeedToDeposit;
			if (!movingEnough || _tank <= 0f)
			{
				_lastDepositPosition = position;
				_hasLastPosition = true;
				return;
			}

			// Paint from the previous position to the current one so a fast Slick leaves a
			// continuous ribbon instead of dotted stamps.
			int cellsAdded = _hasLastPosition
				? PaintSegment(field, _lastDepositPosition, position, TrailRadius)
				: field.AddOil(position, TrailRadius);

			_tank = Mathf.Max(0f, _tank - cellsAdded * CostPerCell);
			_lastDepositPosition = position;
			_hasLastPosition = true;
		}

		/// <summary>
		/// Stamps overlapping circles along a segment. Also used by the Charge ability for its
		/// dash trail, which is why it's public and static-ish in spirit.
		/// </summary>
		public static int PaintSegment(OilField field, Vector2 from, Vector2 to, float radius)
		{
			float distance = Vector2.Distance(from, to);
			int steps = Mathf.Max(1, Mathf.CeilToInt(distance / Mathf.Max(0.05f, radius * 0.8f)));
			int added = 0;

			for (int i = 1; i <= steps; i++)
			{
				Vector2 point = Vector2.Lerp(from, to, i / (float)steps);
				added += field.AddOil(point, radius);
			}

			return added;
		}

		/// <summary>Used by the Charge ability, which spends tank fuel for its trail.</summary>
		public void SpendTank(float amount)
		{
			_tank = Mathf.Max(0f, _tank - amount);
		}
	}
}
