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
	///
	/// The tank is a loop, not a trickle: it ONLY refills while the Slick is parked in oil -
	/// driving over oil no longer counts. Painting new ground costs fuel, so the Slick has to come
	/// home to its own slick and sit still to pay for the next expansion - which is what makes
	/// burning that slick away matter to the Hunter.
	///
	/// Oil is also home in two more ways (DESIGN.md): the Slick slowly regenerates health while
	/// submerged, and its sprite fades toward the oil colour so a parked Slick is genuinely hard
	/// to spot - which is what gives the Hunter's Motion Sensor a job.
	/// </summary>
	public class SlickOil : CharacterAbility
	{
		[Header("Oil trail")]
		[Tooltip("Radius in world units of the oil laid under the Slick.")]
		public float TrailRadius = 0.75f;

		[Tooltip("Minimum speed before the Slick starts laying oil, so it can't oil a spot by standing still.")]
		public float MinimumSpeedToDeposit = 0.4f;

		[Tooltip("Largest gap the trail will join up in one frame. Anything further apart is treated as a teleport and stamped in place instead of drawn as a line.")]
		public float MaximumJoinDistance = 2.5f;

		[Header("Oil tank")]
		public float TankCapacity = 100f;

		[Tooltip("Tank units spent per newly oiled cell. Only new cells cost anything, so driving over your own slick is free.")]
		public float CostPerCell = 0.35f;

		[Tooltip("Tank units regained per second while PARKED in oil. This is the only real refuel: driving over oil does not count, and off oil the tank does not recover. Refuelling always costs the Slick tempo.")]
		public float RefillOnOilPerSecond = 26f;

		[Tooltip("Speed below which the Slick counts as parked, for refuelling and for the deep-hide fade.")]
		public float SoakSpeedThreshold = 1.2f;

		[Header("Oil as home")]
		[Tooltip("Health regained per second while on oil. Slow on purpose: it rewards escaping into the slick, it does not out-heal a flamethrower to the face.")]
		public float HealOnOilPerSecond = 3f;

		[Tooltip("Colour the sprite fades toward while submerged. Should sit close to the oil colour so a hidden Slick reads as part of the slick.")]
		public Color HiddenColor = new Color(0.16f, 0.13f, 0.24f, 0.85f);

		[Tooltip("How far toward HiddenColor the sprite fades while MOVING on oil (0 = fully visible, 1 = fully blended).")]
		[Range(0f, 1f)] public float MovingHideStrength = 0.45f;

		[Tooltip("How far toward HiddenColor the sprite fades while PARKED in oil. Kept below 1 so a sharp eye can still find the Slick without the sensor.")]
		[Range(0f, 1f)] public float ParkedHideStrength = 0.85f;

		[Tooltip("How fast the fade moves between visible and hidden, in blend units per second.")]
		public float HideFadePerSecond = 2.5f;

		[Tooltip("Emergency trickle applied only when the tank is empty AND the Slick is on dry ground, so a Slick burned out of every drop of oil can still start a new puddle instead of being dead weight.")]
		public float StrandedTricklePerSecond = 2.2f;

		[Tooltip("Tank level (0-1) below which the stranded trickle applies.")]
		[Range(0f, 0.5f)] public float StrandedThreshold01 = 0.12f;

		[Header("Speed on oil vs dry ground")]
		[Tooltip("Speed multiplier while standing on oil.")]
		public float OilSpeedMultiplier = 1.18f;

		[Tooltip("Speed multiplier on dry ground. Combined with the above this is a ~64% difference (brief asks for 30%+).")]
		public float DrySpeedMultiplier = 0.72f;

		[Tooltip("Acceleration on oil. Low = drifty.")]
		public float OilAcceleration = 4f;

		[Tooltip("Acceleration on dry ground. High = immediate, grippy.")]
		public float DryAcceleration = 14f;

		[Header("Feedback")]
		[Tooltip("Seconds between the little spray puffs thrown out while driving on oil.")]
		public float SprayInterval = 0.13f;

		[Tooltip("Kept lighter than the oil underneath it: a dark puff on dark oil reads as a hole in the slick rather than as spray coming off it.")]
		public Color SprayColor = new Color(0.78f, 0.72f, 1f, 0.35f);

		/// <summary>0-1, for the HUD tank bar.</summary>
		public float TankLevel01 => TankCapacity <= 0f ? 0f : Mathf.Clamp01(_tank / TankCapacity);

		public bool IsOnOil { get; private set; }

		/// <summary>True while the tank is actually gaining fuel. Drives the HUD readout.</summary>
		public bool IsRefueling { get; private set; }

		/// <summary>Current refill rate in tank units per second, for the HUD and the self-test.</summary>
		public float CurrentRefillPerSecond { get; private set; }

		/// <summary>0 = fully visible, 1 = fully blended into the oil. For the sensor and self-test.</summary>
		public float HideBlend01 { get; private set; }

		private float _tank;
		private Vector2 _lastDepositPosition;
		private bool _hasLastPosition;
		private float _nextSprayTime;
		private SpriteRenderer _modelRenderer;
		private Color _visibleColor;

		protected override void Initialization()
		{
			base.Initialization();
			_tank = TankCapacity;

			if (_characterMovement != null)
			{
				// Interpolated speed is what makes the oil/dry acceleration difference readable.
				_characterMovement.InterpolateMovementSpeed = true;
			}

			// The model sprite is what fades toward the oil colour while submerged. Falls back to
			// any child renderer so a differently assembled character still hides.
			_modelRenderer = _model != null
				? _model.GetComponentInChildren<SpriteRenderer>()
				: GetComponentInChildren<SpriteRenderer>();
			if (_modelRenderer != null)
			{
				_visibleColor = _modelRenderer.color;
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
			RefillTank();
			HealInOil();
			UpdateHideFade();
			HandleDeposit(field, position);
			HandleSpray(position);
		}

		/// <summary>
		/// Oil is home: slow health regen while submerged. Deliberately no parked bonus - healing
		/// already stacks with refuelling and stealth, it does not need its own incentive too.
		/// </summary>
		private void HealInOil()
		{
			if (!IsOnOil || HealOnOilPerSecond <= 0f || _health == null)
			{
				return;
			}
			if (_health.CurrentHealth <= 0f || _health.CurrentHealth >= _health.MaximumHealth)
			{
				return;
			}

			_health.ReceiveHealth(HealOnOilPerSecond * Time.deltaTime, gameObject);
		}

		/// <summary>
		/// Fades the sprite toward the oil colour while submerged - deepest while parked - and back
		/// to full visibility on dry ground. This is what gives the Motion Sensor a job: without it
		/// a parked Slick is a bright sprite on a dark slick and the reveal has nothing to reveal.
		/// </summary>
		private void UpdateHideFade()
		{
			if (_modelRenderer == null)
			{
				return;
			}

			float target = 0f;
			if (IsOnOil)
			{
				float speed = _controller != null ? _controller.Speed.magnitude : 0f;
				target = speed < SoakSpeedThreshold ? ParkedHideStrength : MovingHideStrength;
			}

			HideBlend01 = Mathf.MoveTowards(HideBlend01, target, HideFadePerSecond * Time.deltaTime);
			_modelRenderer.color = Color.Lerp(_visibleColor, HiddenColor, HideBlend01);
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

		/// <summary>
		/// The refuel rule, and the reason the Slick has a positioning game at all: fuel comes from
		/// the oil, so the tank is a lap around your own slick rather than a passive timer.
		/// </summary>
		private void RefillTank()
		{
			float speed = _controller != null ? _controller.Speed.magnitude : 0f;
			float rate;

			if (IsOnOil && speed < SoakSpeedThreshold)
			{
				// Parked in oil is the ONLY real refuel. Driving over the slick keeps the speed
				// bonus but no longer pays for itself - filling the tank always costs tempo.
				rate = RefillOnOilPerSecond;
			}
			else if (!IsOnOil && TankLevel01 <= StrandedThreshold01)
			{
				// Anti-softlock only. Slow enough that it is never a strategy - a Slick with no oil
				// left has to survive long enough to paint a fresh patch.
				rate = StrandedTricklePerSecond;
			}
			else
			{
				rate = 0f;
			}

			CurrentRefillPerSecond = rate;
			IsRefueling = rate > 0f && _tank < TankCapacity;

			if (rate > 0f)
			{
				_tank = Mathf.Min(TankCapacity, _tank + rate * Time.deltaTime);
			}
		}

		/// <summary>Little puffs kicked out sideways while sliding on oil. Pure feel.</summary>
		private void HandleSpray(Vector2 position)
		{
			if (!IsOnOil || _controller == null || Time.time < _nextSprayTime)
			{
				return;
			}

			Vector2 velocity = _controller.Speed;
			if (velocity.magnitude < SoakSpeedThreshold)
			{
				return;
			}

			_nextSprayTime = Time.time + SprayInterval;

			// Thrown out behind the Slick, so the trail reads as spray rather than a halo. Kept
			// smaller than the character - a puff wider than the Slick looks like an explosion.
			Vector2 behind = position - velocity.normalized * 0.6f;
			EffectRing.Spawn(behind, 0.18f, 0.5f, 0.26f, SprayColor, 1f, -40);
		}

		private void HandleDeposit(OilField field, Vector2 position)
		{
			bool movingEnough = _controller != null && _controller.Speed.magnitude > MinimumSpeedToDeposit;
			if (!movingEnough || _tank <= 0f)
			{
				_lastDepositPosition = position;
				_hasLastPosition = true;
				return;
			}

			// Paint from the previous position to the current one so a fast Slick leaves a
			// continuous ribbon instead of dotted stamps. A jump larger than any one frame of
			// movement means the Slick was teleported (respawn, or the self-test harness), and
			// joining those two points would stripe oil clean across the arena.
			bool continuous = _hasLastPosition &&
			                  (position - _lastDepositPosition).sqrMagnitude < MaximumJoinDistance * MaximumJoinDistance;

			int cellsAdded = continuous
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
