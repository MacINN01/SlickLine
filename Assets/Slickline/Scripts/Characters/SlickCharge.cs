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
		public AnimationCurve Curve = FastStartCurve();

		[Header("Oil trail")]
		public float TrailRadius = 1.1f;

		public float TankCost = 15f;

		[Header("Damage")]
		[Tooltip("Damage dealt to a Hunter hit while it is standing in oil. DESIGN.md calls this critical: two oiled hits end a Hunter, which is why standing in the Slick's territory should be terrifying.")]
		public float Damage = 55f;

		[Tooltip("Damage dealt to a Hunter hit on dry ground. Lower on purpose, but not zero: a Charge that connects should always mean something, or the Slick has no answer at all to a Hunter who keeps its feet clean.")]
		public float DryDamage = 16f;

		public float HitRadius = 1.1f;

		[Tooltip("Knockback applied to a Hunter that gets hit, oiled or not.")]
		public float KnockbackForce = 15f;

		[Header("Scripted control")]
		[Tooltip("Set by the bot AI (and the capture harness) immediately before UseAbility to steer the dash. Cleared the moment it is used.")]
		[HideInInspector] public Vector2 ScriptDirection;

		[Header("Feedback")]
		public Color RingColor = new Color(0.4f, 0.85f, 1f, 0.8f);

		[Tooltip("Seconds between the fading discs dropped along the dash path.")]
		public float AfterimageInterval = 0.045f;

		private readonly List<SlicklinePlayer> _alreadyHit = new List<SlicklinePlayer>(4);
		private SlickOil _oil;
		private bool _charging;
		private float _nextAfterimageTime;
		private float _timer;
		private Vector3 _origin;
		private Vector3 _destination;
		private Vector2 _lastTrailPosition;
		private TrailRenderer _trail;
		private Vector3 _previousPosition;
		private float _previousProgress;
		private float _stuckTime;

		/// <summary>
		/// The shape a dash should have: leaves hard, settles at the end. What the Curve tooltip
		/// always promised.
		/// </summary>
		private static AnimationCurve FastStartCurve()
		{
			return new AnimationCurve(
				new Keyframe(0f, 0f, 0f, 2.6f),
				new Keyframe(1f, 1f, 0.15f, 0f));
		}

		/// <summary>
		/// The old field default was AnimationCurve.EaseInOut - a dash that spends its first third
		/// accelerating, which read as input lag on every Charge. Scenes built before the default
		/// changed still carry that curve in their serialized data, so an untouched stock curve is
		/// upgraded here; anything hand-tuned in the inspector is left alone.
		/// </summary>
		private static bool IsLegacyEaseInOut(AnimationCurve curve)
		{
			if (curve == null || curve.length != 2)
			{
				return false;
			}

			Keyframe first = curve.keys[0];
			Keyframe last = curve.keys[1];
			return Mathf.Approximately(first.time, 0f) && Mathf.Approximately(first.value, 0f)
				&& Mathf.Approximately(last.time, 1f) && Mathf.Approximately(last.value, 1f)
				&& Mathf.Abs(first.outTangent) < 0.001f && Mathf.Abs(last.inTangent) < 0.001f;
		}

		protected override void Initialization()
		{
			base.Initialization();
			_oil = GetComponent<SlickOil>();

			AbilityLabel = "CHARGE";
			if (string.IsNullOrEmpty(InputHint))
			{
				InputHint = "LShift / RShift";
			}

			if (IsLegacyEaseInOut(Curve))
			{
				Curve = FastStartCurve();
			}

			BuildTrail();
		}

		/// <summary>
		/// A glowing streak that follows the dash. The afterimage rings mark where the Slick was;
		/// this connects them into one continuous motion the eye can actually track.
		/// </summary>
		private void BuildTrail()
		{
			GameObject trailObject = new GameObject("ChargeTrail");
			trailObject.transform.SetParent(transform, false);

			_trail = trailObject.AddComponent<TrailRenderer>();
			_trail.material = SlicklineParticles.AdditiveMaterial();
			_trail.time = 0.35f;
			_trail.minVertexDistance = 0.12f;
			_trail.widthCurve = new AnimationCurve(new Keyframe(0f, 0.9f), new Keyframe(1f, 0.05f));
			_trail.numCapVertices = 4;
			_trail.sortingOrder = 8;
			_trail.emitting = false;

			Gradient gradient = new Gradient();
			gradient.SetKeys(
				new[]
				{
					new GradientColorKey(RingColor, 0f),
					new GradientColorKey(RingColor, 1f)
				},
				new[]
				{
					new GradientAlphaKey(0.85f, 0f),
					new GradientAlphaKey(0f, 1f)
				});
			_trail.colorGradient = gradient;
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
			_previousPosition = _origin;
			_previousProgress = 0f;
			_stuckTime = 0f;

			_controller.FreeMovement = false;
			_movement.ChangeState(CharacterStates.MovementStates.Dashing);

			_oil?.SpendTank(TankCost);
			EffectRing.Spawn(_origin, 0.3f, 2.2f, 0.3f, RingColor, 0.3f);
			ArenaCamera.Shake(0.22f, 0.2f);
			ArenaCamera.Kick(direction.normalized, 0.22f);
			_nextAfterimageTime = 0f;

			if (_trail != null)
			{
				_trail.Clear();
				_trail.emitting = true;
			}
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
				// Control is locked for the whole dash, so grinding against a wall is the worst
				// place to spend it. Compare the ground actually covered with what the curve asked
				// for; a sustained shortfall means a wall, and the dash ends there instead of
				// pinning the Slick for the remainder. The window is a few physics steps long
				// because frames without a physics step legitimately move nothing.
				float progress = Curve.Evaluate(Mathf.Clamp01(_timer / Duration));
				float expectedStep = (progress - _previousProgress) * Distance;
				float actualStep = (transform.position - _previousPosition).magnitude;
				if (expectedStep > 0.02f && actualStep < expectedStep * 0.2f)
				{
					_stuckTime += Time.deltaTime;
					if (_stuckTime > 0.1f)
					{
						StopCharge();
						return;
					}
				}
				else if (actualStep > 0.001f)
				{
					_stuckTime = 0f;
				}
				_previousPosition = transform.position;
				_previousProgress = progress;

				Vector3 next = Vector3.Lerp(_origin, _destination, progress);
				_timer += Time.deltaTime;
				_controller.MovePosition(next);

				PaintTrail();
				DropAfterimage();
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

		/// <summary>
		/// Fading discs dropped along the dash. A 0.28s dash is over before the eye tracks it, so
		/// without a streak behind it the Slick just teleports.
		/// </summary>
		private void DropAfterimage()
		{
			if (Time.time < _nextAfterimageTime)
			{
				return;
			}

			_nextAfterimageTime = Time.time + AfterimageInterval;
			EffectRing.Spawn(transform.position, 0.75f, 0.25f, 0.3f,
				new Color(RingColor.r, RingColor.g, RingColor.b, 0.4f), 1f, 8);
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

				// Oiled ground is still the point: it nearly triples the hit. Dry ground now costs
				// the Hunter something too, so the Slick is never completely toothless.
				bool targetIsOiled = field != null && field.IsOiled(target.Position);
				float damage = targetIsOiled ? Damage : DryDamage;
				if (damage > 0f && target.Health != null)
				{
					target.Health.Damage(damage, gameObject, 0.1f, 0.4f, direction);
				}

				TopDownController targetController = target.GetComponent<TopDownController>();
				targetController?.Impact(direction, KnockbackForce);

				// A hard, wide ring on an oiled hit and a thin one on a dry hit, so the player
				// learns the difference from the feedback rather than from the health bar.
				EffectRing.Spawn(target.Position, 0.3f, targetIsOiled ? 2.6f : 1.5f,
					targetIsOiled ? 0.35f : 0.22f,
					targetIsOiled ? new Color(1f, 0.95f, 0.85f, 0.9f) : new Color(1f, 1f, 1f, 0.5f),
					0.4f);
				ArenaCamera.Shake(targetIsOiled ? 0.55f : 0.25f, 0.3f);
				ArenaCamera.Kick(direction, targetIsOiled ? 0.5f : 0.2f);
				// The oiled hit is the ability's whole payoff, so it earns the longest freeze
				// in the game; the dry clip barely registers.
				HitStop.Do(targetIsOiled ? 0.09f : 0.04f);
			}
		}

		private void StopCharge()
		{
			_charging = false;
			_controller.FreeMovement = true;
			_movement.ChangeState(CharacterStates.MovementStates.Idle);

			// Stops adding new points; the existing streak fades out on its own time.
			if (_trail != null)
			{
				_trail.emitting = false;
			}
		}

		private Vector2 ResolveDirection()
		{
			// A scripted aim wins over everything: the bot and the capture harness have no input
			// manager to steer with. Consumed on read so a stale direction can never leak into the
			// next Charge the player triggers themselves.
			if (ScriptDirection.sqrMagnitude > 0.01f)
			{
				Vector2 scripted = ScriptDirection;
				ScriptDirection = Vector2.zero;
				return scripted;
			}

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
