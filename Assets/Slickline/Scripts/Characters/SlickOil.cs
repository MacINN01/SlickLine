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
	/// The tank is a loop, not a trickle: it ONLY refills while the Slick is standing in oil, and
	/// fastest when it parks there. Painting new ground costs fuel, so the Slick has to come home to
	/// its own slick to pay for the next expansion - which is what makes burning that slick away
	/// matter to the Hunter.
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

		[Tooltip("Tank units regained per second while parked in oil. This is the only real refuel: moving does not refuel at all, and off oil the tank does not recover.")]
		public float RefillOnOilPerSecond = 28f;

		[Tooltip("Speed below which the Slick counts as parked.")]
		public float SoakSpeedThreshold = 1.2f;

		[Tooltip("Seconds the Slick must hold still before the tank starts filling. The delay is the whole cost of refuelling: committing to a refill means committing to standing in one place, which is exactly when a Hunter can close.")]
		public float StillDelayBeforeRefill = 0.6f;

		[Tooltip("Emergency trickle applied only when the tank is empty AND the Slick is on dry ground, so a Slick burned out of every drop of oil can still start a new puddle instead of being dead weight.")]
		public float StrandedTricklePerSecond = 2.2f;

		[Tooltip("Tank level (0-1) below which the stranded trickle applies.")]
		[Range(0f, 0.5f)] public float StrandedThreshold01 = 0.12f;

		[Header("Speed on oil vs dry ground")]
		[Tooltip("Speed multiplier while standing on oil. In its own slick the monster is never the one being chased.")]
		public float OilSpeedMultiplier = 1.26f;

		[Tooltip("Speed multiplier on dry ground. Combined with the above this is a ~64% difference (brief asks for 30%+).")]
		public float DrySpeedMultiplier = 0.72f;

		[Tooltip("Acceleration on oil. Low = drifty.")]
		public float OilAcceleration = 4f;

		[Tooltip("Acceleration on dry ground. High = immediate, grippy.")]
		public float DryAcceleration = 14f;

		[Header("Swim mode")]
		[Tooltip("Seconds of continuous contact with oil before the Slick counts as swimming. The delay is what makes swim a state rather than a boolean: skimming across a puddle mid-chase does not grant the submerged powers, settling into one does. Exit is instant - the moment the Slick leaves oil it is a land animal again.")]
		public float SwimEnterDelay = 0.35f;

		[Header("Feedback")]
		[Tooltip("Seconds between the little spray puffs thrown out while driving on oil.")]
		public float SprayInterval = 0.13f;

		[Tooltip("Kept lighter than the oil underneath it: a dark puff on dark oil reads as a hole in the slick rather than as spray coming off it.")]
		public Color SprayColor = new Color(0.78f, 0.72f, 1f, 0.35f);

		/// <summary>0-1, for the HUD tank bar.</summary>
		public float TankLevel01 => TankCapacity <= 0f ? 0f : Mathf.Clamp01(_tank / TankCapacity);

		public bool IsOnOil { get; private set; }

		/// <summary>
		/// Swim mode, the doc's explicit state: the Slick has been in oil for SwimEnterDelay and is
		/// still there. This is the single gate for everything oil grants - concealment, regen and
		/// Pull all ask this one question, so "submerged" cannot mean three different things.
		/// </summary>
		public bool IsSwimming { get; private set; }

		/// <summary>Seconds of continuous contact with oil. Feeds the swim gate and the HUD.</summary>
		public float OnOilFor { get; private set; }

		/// <summary>True while the tank is actually gaining fuel. Drives the HUD readout.</summary>
		public bool IsRefueling { get; private set; }

		/// <summary>Current refill rate in tank units per second, for the HUD and the self-test.</summary>
		public float CurrentRefillPerSecond { get; private set; }

		/// <summary>Seconds the Slick has been holding still. Drives the refuel delay and the HUD.</summary>
		public float StillFor { get; private set; }

		/// <summary>
		/// Time until which the trail is switched off. Set by the Harpoon's pull.
		///
		/// Laying oil is a consequence of *driving*, and being hauled across the floor on a rope is
		/// not driving. Without this the harpoon could never do the thing the doc names it for: the
		/// Slick painted a fresh trail all the way along the pull and arrived still standing in its
		/// own oil, measured as "in oil True -> True" by the self-test.
		/// </summary>
		[HideInInspector] public float SuppressDepositUntil;

		public bool IsDepositSuppressed => Time.time < SuppressDepositUntil;

		private float _tank;
		private Vector2 _lastDepositPosition;
		private bool _hasLastPosition;
		private float _nextSprayTime;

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

			// Entry is earned, exit is immediate: a leash or a heal that lingered for a beat after
			// the Slick was burned out of its oil would read as a bug, not as grace.
			OnOilFor = IsOnOil ? OnOilFor + Time.deltaTime : 0f;
			IsSwimming = IsOnOil && OnOilFor >= SwimEnterDelay;

			ApplySurfaceSpeed();
			RefillTank();
			HandleDeposit(field, position);
			HandleSpray(position);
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
		/// sitting still in your own oil, so the tank is a deliberate pit stop rather than a passive
		/// timer or something you top up while driving.
		///
		/// Moving over oil pays nothing. The Slick has to stop, hold still through
		/// StillDelayBeforeRefill, and only then does the tank climb - which is the window a Hunter
		/// gets to punish a refuel.
		/// </summary>
		private void RefillTank()
		{
			float speed = _controller != null ? _controller.Speed.magnitude : 0f;

			// Stillness is tracked as a run, not a flag: any movement resets it, so a Slick cannot
			// nudge around and keep collecting fuel.
			if (speed < SoakSpeedThreshold)
			{
				StillFor += Time.deltaTime;
			}
			else
			{
				StillFor = 0f;
			}

			bool settled = StillFor >= StillDelayBeforeRefill;
			float rate;

			if (!settled)
			{
				rate = 0f;
			}
			else if (IsOnOil)
			{
				rate = RefillOnOilPerSecond;
			}
			else if (TankLevel01 <= StrandedThreshold01)
			{
				// Anti-softlock only. Slow enough that it is never a strategy - a Slick with no oil
				// left has to hold still on dry ground, which is the worst place to do it.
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
			if (!movingEnough || _tank <= 0f || IsDepositSuppressed)
			{
				// The position is still tracked while suppressed, so the trail resumes from where
				// the Slick actually is rather than striping a line back to where it was grabbed.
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
				: field.AddOil(position, TrailRadius, requireLineOfSight: true);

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
				// Line-of-sight paint: the depot's fences and sills are 0.6 units thick, thinner
				// than the deposit radius, so an unchecked stamp would bleed through them.
				added += field.AddOil(point, radius, requireLineOfSight: true);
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
