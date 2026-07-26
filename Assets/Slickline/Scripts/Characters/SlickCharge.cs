using System.Collections.Generic;
using MoreMountains.TopDownEngine;
using UnityEngine;

namespace Slickline
{
	/// <summary>
	/// Slick ability 2 - Charge.
	/// A fast directional dash that lays oil the whole way, and hurts any Hunter it hits *while
	/// that Hunter is standing in oil*. The oil condition is the point of the ability: the Slick
	/// has to prepare the ground first, so Charge rewards map control instead of being a
	/// free ram attack.
	///
	/// Movement follows the same pattern as the engine's CharacterDash2D (take FreeMovement,
	/// lerp with MovePosition, hand control back) so it collides with walls like every other
	/// engine dash.
	/// </summary>
	public class SlickCharge : SlicklineAbility
	{
		[Header("Charge")]
		public float Distance = 7f;

		public float Duration = 0.28f;

		[Tooltip("Eases the dash so it starts fast and settles, rather than moving linearly.")]
		public AnimationCurve Curve = AnimationCurve.EaseInOut(0f, 0f, 1f, 1f);

		[Header("Oil trail")]
		public float TrailRadius = 1.1f;

		public float TankCost = 15f;

		[Header("Damage")]
		[Tooltip("Damage dealt to a Hunter hit while it is standing in oil. Hunters on dry ground are only shoved.")]
		public float Damage = 34f;

		public float HitRadius = 1.1f;

		[Tooltip("Knockback applied to a Hunter that gets hit, oiled or not.")]
		public float KnockbackForce = 12f;

		[Header("Feedback")]
		public Color RingColor = new Color(0.4f, 0.85f, 1f, 0.8f);

		private readonly List<SlicklinePlayer> _alreadyHit = new List<SlicklinePlayer>(4);
		private SlickOil _oil;
		private bool _charging;
		private float _timer;
		private Vector3 _origin;
		private Vector3 _destination;
		private Vector2 _lastTrailPosition;

		protected override void Initialization()
		{
			base.Initialization();
			_oil = GetComponent<SlickOil>();

			AbilityLabel = "CHARGE";
			if (string.IsNullOrEmpty(InputHint))
			{
				InputHint = "LShift / RShift";
			}
		}

		protected override void OnAbilityUsed()
		{
			Vector2 direction = ResolveDirection();
			if (direction.sqrMagnitude < 0.01f)
			{
				return;
			}

			_charging = true;
			_timer = 0f;
			_origin = transform.position;
			_destination = _origin + (Vector3)(direction.normalized * Distance);
			_lastTrailPosition = _origin;
			_alreadyHit.Clear();

			_controller.FreeMovement = false;
			_movement.ChangeState(CharacterStates.MovementStates.Dashing);

			_oil?.SpendTank(TankCost);
			EffectRing.Spawn(_origin, 0.3f, 2.2f, 0.3f, RingColor, 0.3f);
		}

		public override void ProcessAbility()
		{
			base.ProcessAbility();

			if (!_charging)
			{
				return;
			}

			if (_timer < Duration)
			{
				Vector3 next = Vector3.Lerp(_origin, _destination, Curve.Evaluate(_timer / Duration));
				_timer += Time.deltaTime;
				_controller.MovePosition(next);

				PaintTrail();
				CheckForHits();
			}
			else
			{
				StopCharge();
			}
		}

		private void PaintTrail()
		{
			OilField field = OilField.Instance;
			if (field == null)
			{
				return;
			}

			Vector2 position = transform.position;
			SlickOil.PaintSegment(field, _lastTrailPosition, position, TrailRadius);
			_lastTrailPosition = position;
		}

		private void CheckForHits()
		{
			RoundManager round = RoundManager.Instance;
			OilField field = OilField.Instance;
			if (round == null)
			{
				return;
			}

			Vector2 position = transform.position;
			float radiusSquared = HitRadius * HitRadius;

			for (int i = 0; i < round.PlayerCount; i++)
			{
				SlicklinePlayer target = round.GetPlayer(i);
				if (target == null || !target.IsAlive || target.Role != PlayerRole.Hunter)
				{
					continue;
				}
				if (_alreadyHit.Contains(target))
				{
					continue;
				}
				if ((target.Position - position).sqrMagnitude > radiusSquared)
				{
					continue;
				}

				_alreadyHit.Add(target);

				Vector2 direction = (target.Position - position).normalized;

				// Damage only lands if the Hunter is standing in oil - that's the whole design.
				bool targetIsOiled = field != null && field.IsOiled(target.Position);
				if (targetIsOiled && target.Health != null)
				{
					target.Health.Damage(Damage, gameObject, 0.1f, 0.4f, direction);
				}

				TopDownController targetController = target.GetComponent<TopDownController>();
				targetController?.Impact(direction, KnockbackForce);
			}
		}

		private void StopCharge()
		{
			_charging = false;
			_controller.FreeMovement = true;
			_movement.ChangeState(CharacterStates.MovementStates.Idle);
		}

		private Vector2 ResolveDirection()
		{
			// Prefer where the player is actually steering; fall back to the last direction they
			// held so a standing-still Charge still goes somewhere sensible.
			if (_inputManager != null)
			{
				if (_inputManager.PrimaryMovement.sqrMagnitude > 0.05f)
				{
					return _inputManager.PrimaryMovement;
				}
				if (_inputManager.LastNonNullPrimaryMovement.sqrMagnitude > 0.05f)
				{
					return _inputManager.LastNonNullPrimaryMovement;
				}
			}

			// TopDownController2D folds movement into the XY plane, so CurrentDirection is (x, y, 0).
			return _controller != null && _controller.CurrentDirection.sqrMagnitude > 0.05f
				? new Vector2(_controller.CurrentDirection.x, _controller.CurrentDirection.y)
				: Vector2.right;
		}
	}
}
