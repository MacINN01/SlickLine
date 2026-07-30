using MoreMountains.TopDownEngine;
using UnityEngine;

namespace Slickline
{
	/// <summary>
	/// Drives the Slick when the round is played solo against the bot.
	///
	/// Puppets the character the same way SlicklineDemoCapture does - ScriptDrivenInput plus
	/// SetMovement for steering, and the abilities' public UseAbility() for Burst and Charge - so
	/// the bot goes through exactly the code paths a second player would, cooldowns, tank costs
	/// and reveal rules included. The character's input manager is unlinked, so a human mashing
	/// the Player 2 keys cannot fight the bot for the wheel.
	///
	/// A small state machine rather than a utility scorer: five states, decided a few times a
	/// second (the interval doubles as the bot's reaction time), acted on every frame. The Slick's
	/// whole game is positioning - keep distance, hold oil, block beacons - so every state is a
	/// movement policy, and abilities fire as punctuation inside them.
	/// </summary>
	public class SlickAI : MonoBehaviour
	{
		private enum AIState
		{
			/// <summary>Default: orbit the Hunter at a respectful range, painting oil the whole way.</summary>
			Kite,
			/// <summary>Hunter too close: run, Burst to slow it, Charge out if cornered.</summary>
			Flee,
			/// <summary>A beacon is being channelled: stand in its ring, which halts the channel.</summary>
			Contest,
			/// <summary>Commit to a Charge through the Hunter, then break off.</summary>
			Attack,
			/// <summary>Park in oil to heal and refill the tank while the Hunter is far away.</summary>
			Recover
		}

		[Header("Ranges")]
		[Tooltip("Hunter closer than this is a threat - the flamethrower reaches 4.2, plus a margin for its walking speed.")]
		public float DangerRange = 5.5f;

		[Tooltip("Preferred orbit distance while kiting. Far enough to be safe, close enough that the round stays a fight.")]
		public float ComfortRange = 9f;

		[Tooltip("Hunter inside this range is worth a panic Burst - it lands damage AND the slow that makes the escape work.")]
		public float BurstRange = 3.4f;

		[Tooltip("Longest range at which the bot commits to an attacking Charge.")]
		public float ChargeAttackRange = 6.5f;

		[Header("Thresholds")]
		[Tooltip("Tank level (0-1) below which the bot goes home to its oil to refuel.")]
		[Range(0f, 1f)] public float RefuelBelow = 0.35f;

		[Tooltip("Health fraction below which the bot hides in oil to heal instead of fighting.")]
		[Range(0f, 1f)] public float HealBelow = 0.5f;

		[Tooltip("The Hunter must be at least this far away before the bot will stand still to refuel or heal - parking is the Slick's most punishable moment.")]
		public float SafeDistanceToSettle = 9f;

		[Header("Aggression")]
		[Tooltip("Chance per decision tick of a harass Charge at a dry Hunter (an oiled Hunter is always worth it).")]
		[Range(0f, 1f)] public float DryChargeChance = 0.12f;

		[Tooltip("Seconds after an attacking Charge before the bot considers another. The hit-and-run rhythm.")]
		public float PostAttackCooldown = 4.5f;

		[Header("Pacing")]
		[Tooltip("Seconds between decisions. This is the bot's reaction time - lower is meaner.")]
		public float DecisionInterval = 0.25f;

		[Tooltip("Length of the obstacle-avoidance feelers, in world units.")]
		public float WhiskerLength = 1.7f;

		/// <summary>Current state name, for the self-test and debugging overlays.</summary>
		public string CurrentStateName => _state.ToString();

		// The avoidance fan, tried in order: straight, then increasingly sideways. Shared and
		// static because every bot steers the same way.
		private static readonly float[] AvoidanceAngles = { 0f, 30f, -30f, 60f, -60f, 100f, -100f };

		private SlicklinePlayer _player;
		private Character _character;
		private CharacterMovement _movement;
		private SlickOil _oil;
		private SlickBurst _burst;
		private SlickCharge _charge;
		private Health _health;
		private LayerMask _obstacleMask;

		private AIState _state = AIState.Kite;
		private float _nextDecisionTime;
		private float _noAttackUntil;
		private float _orbitSign = 1f;
		private float _nextOrbitFlipTime;
		private SlicklinePlayer _hunter;
		private Beacon _contestedBeacon;
		private Vector2 _recoverTarget;
		private bool _hasRecoverTarget;

		// Randomised once per bot so two of them would not wander in lockstep.
		private float _wanderSeed;

		/// <summary>
		/// Puts a bot on a Slick. Called by the loadout screen when BOT is picked. The rename and
		/// the hint change happen here, immediately, because the HUD rebuilds its panels in the
		/// same frame - Start() on the new component would run one frame too late for it.
		/// </summary>
		public static SlickAI Activate(SlicklinePlayer player)
		{
			if (player == null || player.Role != PlayerRole.Slick)
			{
				return null;
			}

			SlickAI ai = player.GetComponent<SlickAI>();
			if (ai == null)
			{
				ai = player.gameObject.AddComponent<SlickAI>();
			}

			player.DisplayName = "SLICK BOT";
			foreach (SlicklineAbility ability in player.GetComponents<SlicklineAbility>())
			{
				ability.InputHint = "BOT";
			}

			return ai;
		}

		private void Start()
		{
			_player = GetComponent<SlicklinePlayer>();
			_character = _player != null ? _player.Character : GetComponent<Character>();
			_movement = _character != null ? _character.FindAbility<CharacterMovement>() : null;
			_oil = GetComponent<SlickOil>();
			_burst = GetComponent<SlickBurst>();
			_charge = GetComponent<SlickCharge>();
			_health = GetComponent<Health>();
			_obstacleMask = LayerManager.ObstaclesLayerMask;
			_wanderSeed = Random.Range(0f, 64f);

			if (_character == null || _movement == null)
			{
				Debug.LogError("SlickAI: no Character/CharacterMovement to drive, disabling.");
				enabled = false;
				return;
			}

			// Same takeover the capture harness performs: movement listens to SetMovement, and
			// unlinking the input manager makes every ability's HandleInput a no-op.
			_movement.ScriptDrivenInput = true;
			_character.SetInputManager(null);
		}

		private void Update()
		{
			if (Time.timeScale == 0f)
			{
				return;
			}

			RoundManager round = RoundManager.Instance;
			if (round == null || round.State != RoundState.Playing
			    || _player == null || !_player.IsAlive)
			{
				_movement.SetMovement(Vector2.zero);
				return;
			}

			// Frozen covers the loadout screen and the end of round; driving a frozen character
			// would queue movement for the exact frame it unfreezes.
			if (_character.ConditionState.CurrentState != CharacterStates.CharacterConditions.Normal)
			{
				return;
			}

			if (Time.time >= _nextDecisionTime)
			{
				_nextDecisionTime = Time.time + DecisionInterval;
				Decide(round);
			}

			Act();
		}

		#region Decisions

		private void Decide(RoundManager round)
		{
			_hunter = FindHunter(round);
			_contestedBeacon = FindChannelledBeacon(round);

			float distance = _hunter != null
				? Vector2.Distance(transform.position, _hunter.Position)
				: float.MaxValue;
			float health01 = _health != null && _health.MaximumHealth > 0f
				? _health.CurrentHealth / _health.MaximumHealth
				: 1f;
			float tank01 = _oil != null ? _oil.TankLevel01 : 1f;

			// Priority order is the Slick's rulebook: survive the flame, then hold the objective,
			// then keep the engine (health and tank) running, then look for a hit, then just play
			// the map.
			if (distance < DangerRange)
			{
				SetState(AIState.Flee);
			}
			else if (_contestedBeacon != null && health01 > 0.3f)
			{
				SetState(AIState.Contest);
			}
			else if ((health01 < HealBelow || tank01 < RefuelBelow) && distance > SafeDistanceToSettle)
			{
				SetState(AIState.Recover);
			}
			else if (WantsAttack(distance, health01))
			{
				SetState(AIState.Attack);
			}
			else
			{
				SetState(AIState.Kite);
			}

			// The orbit direction flips on a slow random clock so the kiting path wanders the
			// whole arena instead of wearing a circular groove around the Hunter.
			if (Time.time >= _nextOrbitFlipTime)
			{
				_nextOrbitFlipTime = Time.time + Random.Range(4f, 8f);
				_orbitSign = Random.value < 0.5f ? -1f : 1f;
			}
		}

		private void SetState(AIState state)
		{
			if (_state == state)
			{
				return;
			}

			_state = state;
			_hasRecoverTarget = false;
		}

		private bool WantsAttack(float distance, float health01)
		{
			if (_hunter == null || _charge == null || !_charge.IsReady
			    || Time.time < _noAttackUntil
			    || distance > ChargeAttackRange
			    || health01 < 0.35f)
			{
				return false;
			}

			// An oiled Hunter is the ability's whole payoff and always worth the commit; a dry one
			// is only worth the occasional harassing knock so the Hunter can never fully relax.
			OilField field = OilField.Instance;
			bool hunterOiled = field != null && field.IsOiled(_hunter.Position);
			return hunterOiled || Random.value < DryChargeChance;
		}

		private SlicklinePlayer FindHunter(RoundManager round)
		{
			for (int i = 0; i < round.PlayerCount; i++)
			{
				SlicklinePlayer player = round.GetPlayer(i);
				if (player != null && player.IsAlive && player.Role == PlayerRole.Hunter)
				{
					return player;
				}
			}
			return null;
		}

		private Beacon FindChannelledBeacon(RoundManager round)
		{
			for (int i = 0; i < round.Beacons.Count; i++)
			{
				Beacon beacon = round.Beacons[i];
				if (beacon != null && !beacon.IsActivated && beacon.CurrentActivator != null)
				{
					return beacon;
				}
			}
			return null;
		}

		#endregion

		#region Acting

		private void Act()
		{
			switch (_state)
			{
				case AIState.Flee: ActFlee(); break;
				case AIState.Contest: ActContest(); break;
				case AIState.Attack: ActAttack(); break;
				case AIState.Recover: ActRecover(); break;
				default: ActKite(); break;
			}
		}

		private void ActFlee()
		{
			if (_hunter == null)
			{
				ActKite();
				return;
			}

			Vector2 position = transform.position;
			Vector2 away = position - _hunter.Position;
			float distance = away.magnitude;
			away = distance > 0.01f ? away / distance : Vector2.right;

			// Burst first: the slow is what turns "running" into "getting away", and it re-oils
			// the ground under the bot's own escape route.
			if (distance < BurstRange && CanBurst())
			{
				_burst.UseAbility();
			}

			// Cornered or point-blank: Charge straight out. The trail it lays is the road back.
			if (distance < 3f && CanCharge())
			{
				Vector2 exit = SteerAround(away);
				if (exit.sqrMagnitude > 0.01f)
				{
					_charge.ScriptDirection = exit;
					_charge.UseAbility();
					return;
				}
			}

			Move(away);
		}

		private void ActContest()
		{
			if (_contestedBeacon == null)
			{
				ActKite();
				return;
			}

			Vector2 position = transform.position;
			Vector2 toBeacon = (Vector2)_contestedBeacon.transform.position - position;
			float insideRadius = _contestedBeacon.Radius * 0.5f;

			// Standing anywhere in the ring halts the channel; halfway in means a grazing
			// harpoon knockback doesn't bounce the bot out of it.
			if (toBeacon.magnitude > insideRadius)
			{
				Move(toBeacon);
				return;
			}

			Move(Vector2.zero);

			// The Hunter is by definition in the same ring - if it presses in, Burst is both the
			// eviction notice and fresh oil on the beacon.
			if (_hunter != null && CanBurst()
			    && Vector2.Distance(position, _hunter.Position) < BurstRange)
			{
				_burst.UseAbility();
			}
		}

		private void ActAttack()
		{
			if (_hunter == null || _charge == null || !_charge.IsReady)
			{
				SetState(AIState.Kite);
				return;
			}

			Vector2 toHunter = _hunter.Position - (Vector2)transform.position;
			float distance = toHunter.magnitude;

			// Close to inside the dash's reach before committing, so the Charge connects instead
			// of dying on the approach.
			if (distance > _charge.Distance * 0.85f)
			{
				Move(toHunter);
				return;
			}

			_charge.ScriptDirection = toHunter.normalized;
			_charge.UseAbility();
			_noAttackUntil = Time.time + PostAttackCooldown;
			SetState(AIState.Flee);
		}

		private void ActRecover()
		{
			// Abort the pit stop the moment the Hunter closes - Decide() would also catch it, but
			// a quarter second of standing still inside flamethrower range is already a mistake.
			if (_hunter != null
			    && Vector2.Distance(transform.position, _hunter.Position) < SafeDistanceToSettle * 0.65f)
			{
				SetState(AIState.Kite);
				return;
			}

			OilField field = OilField.Instance;
			Vector2 position = transform.position;

			if (field != null && field.IsOiled(position))
			{
				// Parked. Stillness is the refuel and the heal; concealment comes free.
				Move(Vector2.zero);
				return;
			}

			if (!_hasRecoverTarget)
			{
				_hasRecoverTarget = TryFindOilNearby(field, out _recoverTarget);
			}

			if (_hasRecoverTarget)
			{
				Vector2 toTarget = _recoverTarget - position;
				if (toTarget.magnitude < 0.4f)
				{
					_hasRecoverTarget = false; // arrived on a cell that turned out dry: re-probe
				}
				Move(toTarget);
			}
			else
			{
				// No oil worth reaching: keep moving, which lays the puddle to park in next tick.
				ActKite();
			}
		}

		private void ActKite()
		{
			Vector2 position = transform.position;

			if (_hunter == null)
			{
				// Nobody to orbit: wander on noise, painting territory.
				Move(WanderDirection());
				return;
			}

			Vector2 fromHunter = position - _hunter.Position;
			float distance = fromHunter.magnitude;
			Vector2 radial = distance > 0.01f ? fromHunter / distance : Vector2.right;
			Vector2 tangent = new Vector2(-radial.y, radial.x) * _orbitSign;

			// Spring toward the comfort ring: too close pushes out, too far eases back in, and the
			// tangent keeps the bot circling rather than standing at the perfect radius.
			float radialError = Mathf.Clamp((ComfortRange - distance) * 0.25f, -1f, 1f);
			Vector2 desired = tangent + radial * radialError + WanderDirection() * 0.35f;

			Move(desired);
		}

		#endregion

		#region Steering

		/// <summary>Slow Perlin drift, so wandering and kiting have a hand-driven wobble to them.</summary>
		private Vector2 WanderDirection()
		{
			float t = Time.time * 0.35f;
			float angle = (Mathf.PerlinNoise(t, _wanderSeed) - 0.5f) * 4f * Mathf.PI;
			return new Vector2(Mathf.Cos(angle), Mathf.Sin(angle));
		}

		private void Move(Vector2 desired)
		{
			if (desired.sqrMagnitude < 0.01f)
			{
				_movement.SetMovement(Vector2.zero);
				return;
			}

			_movement.SetMovement(SteerAround(desired.normalized));
		}

		/// <summary>
		/// Whisker avoidance: try the desired heading, then fan out until a clear one appears.
		/// Clear means no wall inside WhiskerLength and still on the arena's oil grid a little
		/// further out - the grid doubles as the "is this still the playfield" test.
		/// </summary>
		private Vector2 SteerAround(Vector2 desired)
		{
			for (int i = 0; i < AvoidanceAngles.Length; i++)
			{
				Vector2 candidate = Rotate(desired, AvoidanceAngles[i]);
				if (IsClear(candidate))
				{
					return candidate;
				}
			}

			// Boxed in on every feeler: back straight out.
			return -desired;
		}

		private bool IsClear(Vector2 direction)
		{
			Vector2 position = transform.position;

			if (Physics2D.Raycast(position, direction, WhiskerLength, _obstacleMask).collider != null)
			{
				return false;
			}

			OilField field = OilField.Instance;
			return field == null || field.Contains(position + direction * (WhiskerLength + 1f));
		}

		/// <summary>
		/// Probes a coarse ring pattern around the bot for oiled ground far enough from the
		/// Hunter to park on. A handful of grid reads a few times a second, not a search.
		/// </summary>
		private bool TryFindOilNearby(OilField field, out Vector2 target)
		{
			target = default;
			if (field == null)
			{
				return false;
			}

			Vector2 position = transform.position;
			float bestDistance = float.MaxValue;

			for (float radius = 2.5f; radius <= 10f; radius += 2.5f)
			{
				for (int step = 0; step < 8; step++)
				{
					float angle = step * Mathf.PI * 0.25f;
					Vector2 point = position + new Vector2(Mathf.Cos(angle), Mathf.Sin(angle)) * radius;

					if (!field.IsOiled(point))
					{
						continue;
					}
					if (_hunter != null
					    && Vector2.Distance(point, _hunter.Position) < SafeDistanceToSettle * 0.8f)
					{
						continue;
					}

					float distance = radius; // ring order already sorts by distance
					if (distance < bestDistance)
					{
						bestDistance = distance;
						target = point;
					}
				}

				if (bestDistance < float.MaxValue)
				{
					return true;
				}
			}

			return false;
		}

		private bool CanBurst()
		{
			return _burst != null && _burst.IsReady && _oil != null && _oil.TankLevel01 > 0.15f;
		}

		private bool CanCharge()
		{
			return _charge != null && _charge.IsReady;
		}

		private static Vector2 Rotate(Vector2 vector, float degrees)
		{
			float radians = degrees * Mathf.Deg2Rad;
			float sin = Mathf.Sin(radians);
			float cos = Mathf.Cos(radians);
			return new Vector2(vector.x * cos - vector.y * sin, vector.x * sin + vector.y * cos);
		}

		#endregion
	}
}
