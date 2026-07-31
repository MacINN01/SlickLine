using System.Collections.Generic;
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
	/// A small state machine rather than a utility scorer: eight states, decided a few times a
	/// second (the interval doubles as the bot's reaction time), acted on every frame. The Slick's
	/// whole game is territory - claim ground, vanish into it, ambush out of it, retreat back into
	/// it - so every state is a movement policy anchored to the oil, and abilities fire as
	/// punctuation inside them.
	///
	/// Long-range movement goes through <see cref="ArenaNav"/>, not through the whiskers. The
	/// whiskers only ever knew what was within a couple of units of the nose, so in the depot every
	/// beacon behind a wall was "unreachable", every one of them ended up shelved, and the bot
	/// finished the round parked in the first puddle it had painted. Routing turns those goals back
	/// into places the bot can actually get to; Stalk and the settle cap below make sure that when
	/// it runs out of goals it comes hunting rather than sits down.
	/// </summary>
	public class SlickAI : MonoBehaviour
	{
		private enum AIState
		{
			/// <summary>Mid-range fallback: orbit the Hunter, painting oil the whole way.</summary>
			Kite,
			/// <summary>Hunter too close: run INTO the slick, Burst to slow it, Charge out if cornered.</summary>
			Flee,
			/// <summary>A beacon is being channelled: stand in its ring, which halts the channel.</summary>
			Contest,
			/// <summary>Commit to a Charge through the Hunter, then break off.</summary>
			Attack,
			/// <summary>Park in oil: heal, refuel, and disappear. Doubles as the ambush setup.</summary>
			Recover,
			/// <summary>Paint territory - beacon rings first - while the Hunter is frozen or far.</summary>
			Claim,
			/// <summary>Hidden in oil with Charge ready: hold dead still and spring when the Hunter walks in.</summary>
			Ambush,
			/// <summary>Nothing left to build and nothing to heal: go and find the Hunter.</summary>
			Stalk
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
		[Tooltip("Chance per decision tick of a harass Charge at a dry Hunter (an oiled Hunter is always worth it). Kept rare: the monster's real attack is the ambush, not coin-flip rams into the open.")]
		[Range(0f, 1f)] public float DryChargeChance = 0.05f;

		[Tooltip("Seconds after an attacking Charge before the bot considers another. The hit-and-run rhythm.")]
		public float PostAttackCooldown = 4.5f;

		[Header("Territory & ambush")]
		[Tooltip("Hunter farther than this and the monster stops shadowing it: it claims fresh ground or sinks into its oil, instead of pacing the open like a lost chicken.")]
		public float LurkWhenHunterBeyond = 11f;

		[Tooltip("While hidden in oil with Charge ready, a Hunter inside this range arms an ambush instead of a retreat.")]
		public float AmbushRange = 8f;

		[Tooltip("Distance at which the ambush springs: a Charge out of concealment, almost always through oiled ground the Hunter is standing on.")]
		public float AmbushStrikeRange = 4.8f;

		[Tooltip("Concealment level (0-1) the bot needs before it trusts its cover enough to sit still and ambush.")]
		[Range(0f, 1f)] public float AmbushConcealment = 0.45f;

		[Header("Pacing")]
		[Tooltip("Seconds between decisions. This is the bot's reaction time - lower is meaner.")]
		public float DecisionInterval = 0.25f;

		[Tooltip("Length of the obstacle-avoidance feelers, in world units. At oil speed the bot covers 7-8 units a second, so short feelers notice a wall about a quarter second before wearing it.")]
		public float WhiskerLength = 2.6f;

		[Tooltip("Longest the bot may hold perfectly still by choice - a topped-up Recover or a laid ambush. Past this it gets up and goes hunting: an ambush nobody walks into is just camping, and a monster that never appears is not a monster.")]
		public float MaxSettleSeconds = 12f;

		[Tooltip("Seconds the bot must keep moving after outstaying MaxSettleSeconds, before it is allowed to hold still again. Without it the bot simply parks for another full stint the moment the cap resets.")]
		public float MinRoamSeconds = 8f;

		/// <summary>Current state name, for the self-test and debugging overlays.</summary>
		public string CurrentStateName => _state.ToString();

		/// <summary>Open cells in the nav bake, or -1 when routing is unavailable. For the self-test.</summary>
		public int NavOpenCellCount => _nav != null ? _nav.OpenCellCount : -1;

		// The avoidance fan, tried in order: straight, then increasingly sideways. Shared and
		// static because every bot steers the same way.
		private static readonly float[] AvoidanceAngles = { 0f, 30f, -30f, 60f, -60f, 100f, -100f };

		/// <summary>The character's own radius. What the whiskers cast and what the nav bake erodes by.</summary>
		private const float BodyRadius = 0.4f;

		/// <summary>
		/// Goals nearer than this are steered at directly when the line is clear, so close-quarters
		/// work keeps the whiskers' fine control instead of snapping to cell centres.
		/// </summary>
		private const float DirectSteerRange = 4f;

		/// <summary>How far down the route to aim. Far enough to smooth corners, near enough to hug them.</summary>
		private const int NavLookaheadCells = 4;

		/// <summary>Seconds a beacon stays shelved after the bot fails to make progress toward it.</summary>
		private const float BeaconShelfSeconds = 45f;

		private SlicklinePlayer _player;
		private Character _character;
		private CharacterMovement _movement;
		private SlickOil _oil;
		private SlickBurst _burst;
		private SlickCharge _charge;
		private SlickConcealment _conceal;
		private Health _health;
		private TopDownController _controller;
		private LayerMask _obstacleMask;
		private ArenaNav _nav;

		private Vector2 _lastDesired;
		private float _stuckSince = -1f;
		private float _unstickUntil;
		private Vector2 _unstickDirection;

		/// <summary>When the bot last started holding still, or -1 while it is moving.</summary>
		private float _stillSince = -1f;

		/// <summary>Time before which holding still is off the table, after outstaying a settle.</summary>
		private float _settleBlockedUntil;

		/// <summary>-1 or +1 while rounding an obstacle, 0 in the open. The wall-following memory.</summary>
		private float _detourSign;

		private Beacon _claimTarget;
		private float _claimOrbitUntil;
		private float _claimBestDistance;
		private float _claimLastProgressTime;

		// Shelved beacons and their expiry, in step. A list rather than the single slot this used to
		// be: with one slot, two goals the bot could not reach simply took turns evicting each
		// other, and it spent the round ping-ponging between the same two walls.
		private readonly List<Beacon> _shelvedBeacons = new List<Beacon>();
		private readonly List<float> _shelvedUntil = new List<float>();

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
			_conceal = GetComponent<SlickConcealment>();
			_health = GetComponent<Health>();
			_controller = GetComponent<TopDownController>();
			_obstacleMask = LayerManager.ObstaclesLayerMask;
			_wanderSeed = Random.Range(0f, 64f);

			if (_character == null || _movement == null)
			{
				Debug.LogError("SlickAI: no Character/CharacterMovement to drive, disabling.");
				enabled = false;
				return;
			}

			// Baked once, here, because every wall in this arena is static scenery placed by the
			// scene builder. A null grid is survivable - the bot falls back to whiskers, which is
			// exactly the behaviour it had before routing existed - so this warns rather than fails.
			_nav = ArenaNav.Build(BodyRadius, _obstacleMask);
			if (_nav == null || _nav.OpenCellCount == 0)
			{
				Debug.LogWarning("SlickAI: no navigation grid (missing OilField or an all-solid bake), "
					+ "falling back to whisker steering only.");
				_nav = null;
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
			CheckStuck();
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

			OilField field = OilField.Instance;
			bool onOil = field != null && field.IsOiled(transform.position);

			// Every state that holds the bot still by choice - a topped-up pit stop, a laid ambush -
			// is capped by the same clock. Standing in oil is a strong play for a few seconds and an
			// absent opponent after a minute, and the old code had nothing that could ever get the
			// bot back up once it was full with no reachable beacon left to paint. The cooldown is
			// what makes the cap mean anything: without it the bot moves for one tick, the clock
			// resets, and it settles straight back down for another full stint.
			//
			// Only the discretionary parks count. Contest also stands still, for as long as the
			// Hunter keeps channelling, and that is the bot doing its job - capping it would evict
			// the Slick from a beacon it is winning and then forbid the ambush that follows.
			bool discretionaryPark = _state == AIState.Recover || _state == AIState.Ambush;
			if (discretionaryPark && _stillSince >= 0f && Time.time - _stillSince > MaxSettleSeconds)
			{
				_settleBlockedUntil = Time.time + MinRoamSeconds;
			}
			bool maySettle = Time.time >= _settleBlockedUntil;

			bool ambushArmed = onOil && CanCharge() && health01 > 0.3f && maySettle
				&& _conceal != null && _conceal.Concealment01 >= AmbushConcealment;

			// Priority order is the monster's rulebook: use the headstart, spring a set trap,
			// survive the flame, hold the objective, then keep the engine running, look for a hit,
			// and - when the Hunter is far - claim ground, top up, or go and find it. Kite is the
			// fallback, never the plan.
			if (round.InHeadstart)
			{
				SetState(AIState.Claim);
			}
			else if (distance < DangerRange)
			{
				// A Hunter walking onto a hidden, charged monster is not danger - it is the trap
				// working. Point blank is still a flee: a Charge needs room to build into a hit.
				SetState(ambushArmed && distance > 2f ? AIState.Ambush : AIState.Flee);
			}
			else if (_contestedBeacon != null && health01 > 0.3f)
			{
				SetState(AIState.Contest);
			}
			else if (ambushArmed && distance < AmbushRange)
			{
				SetState(AIState.Ambush);
			}
			else if (NeedsRecovery(health01, tank01) && distance > SafeDistanceToSettle && maySettle)
			{
				// maySettle gates the wounded pit stop too, which makes the cap a guarantee rather
				// than a suggestion: no bar the bot can fail to clear - a heal ceiling it can never
				// reach, a tank draining as fast as it fills - is able to hold it still forever.
				// Twelve seconds of stillness is already a full heal at the regen rate, so anything
				// past it is the bot waiting on a number that is not coming.
				SetState(AIState.Recover);
			}
			else if (WantsAttack(distance, health01))
			{
				SetState(AIState.Attack);
			}
			else if (distance > LurkWhenHunterBeyond)
			{
				// Fit and with fresh ground to take: expand the territory. Short of full, sink into
				// the oil and wait - stillness is the heal, the refuel and the disappearing act at
				// once. The tank threshold is hysteretic: painting drains fuel, so without the low
				// exit bar a Claim trip to a far beacon flip-flops into Recover at every puddle.
				//
				// Topped up with the map already painted is the case that used to end the round
				// early: there was no third option, so the bot fell into Recover and stood in its
				// puddle until the clock ran out. It stalks now. The arena is claimed, the monster
				// has nothing left to build, so it goes looking for the thing it built it against.
				bool fit = health01 > 0.85f
					&& tank01 > (_state == AIState.Claim ? 0.2f : 0.6f);

				if (fit && PickClaimBeacon() != null)
				{
					SetState(AIState.Claim);
				}
				else if (!fit && maySettle)
				{
					SetState(AIState.Recover);
				}
				else
				{
					SetState(AIState.Stalk);
				}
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

			// The settle clock measures stillness within one state, so entering a new one starts it
			// over. Otherwise time spent legitimately parked on a contested beacon is charged to the
			// ambush that follows it, and that ambush is cut short before it has begun.
			_stillSince = -1f;
		}

		/// <summary>
		/// Hysteretic pit-stop rule: enter Recover at the low bars, but once parked, stay until
		/// genuinely topped up. Without the spread the bot leaves the pit at 51% health, re-enters
		/// two ticks later, and spends the round commuting.
		/// </summary>
		private bool NeedsRecovery(float health01, float tank01)
		{
			if (_state == AIState.Recover)
			{
				return health01 < 0.9f || tank01 < 0.75f;
			}
			return health01 < HealBelow || tank01 < RefuelBelow;
		}

		private bool WantsAttack(float distance, float health01)
		{
			if (_hunter == null || _charge == null || !_charge.IsReady
			    || Time.time < _noAttackUntil
			    || distance > ChargeAttackRange
			    || health01 < 0.45f)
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
				case AIState.Claim: ActClaim(); break;
				case AIState.Ambush: ActAmbush(); break;
				case AIState.Stalk: ActStalk(); break;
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

			// The retreat runs INTO the slick, not merely away: of the escape headings that are
			// physically clear, the one with the most oil ahead wins. On oil the monster outruns
			// the Hunter, fades out, and heals - dry retreat is how it used to die.
			Vector2 escape = OiledEscape(away);

			// Cornered or point-blank: Charge out along the same oiled heading. The trail it lays
			// is the road back.
			if (distance < 3f && CanCharge() && escape.sqrMagnitude > 0.01f)
			{
				_charge.ScriptDirection = escape;
				_charge.UseAbility();
				return;
			}

			Move(escape);
		}

		/// <summary>
		/// Best flee heading: a fan of candidates around straight-away, scored by how well each
		/// keeps distance and how much oil lies along it. Falls back to reversing when boxed in.
		/// </summary>
		private Vector2 OiledEscape(Vector2 away)
		{
			OilField field = OilField.Instance;
			Vector2 position = transform.position;
			Vector2 best = Vector2.zero;
			float bestScore = float.MinValue;

			for (int i = 0; i < AvoidanceAngles.Length; i++)
			{
				Vector2 candidate = Rotate(away, AvoidanceAngles[i]);
				if (!IsClear(candidate))
				{
					continue;
				}

				float score = Vector2.Dot(candidate, away) + OilAhead(field, position, candidate) * 1.4f;
				if (score > bestScore)
				{
					bestScore = score;
					best = candidate;
				}
			}

			return best.sqrMagnitude > 0.01f ? best : -away;
		}

		/// <summary>Fraction (0-1) of probe points along `direction` that are oiled.</summary>
		private static float OilAhead(OilField field, Vector2 from, Vector2 direction)
		{
			if (field == null)
			{
				return 0f;
			}

			int hits = 0;
			for (int i = 1; i <= 3; i++)
			{
				if (field.IsOiled(from + direction * (i * 2f)))
				{
					hits++;
				}
			}
			return hits / 3f;
		}

		private void ActAmbush()
		{
			if (_hunter == null || !CanCharge())
			{
				SetState(AIState.Kite);
				return;
			}

			Vector2 toHunter = _hunter.Position - (Vector2)transform.position;
			float distance = toHunter.magnitude;

			if (distance <= AmbushStrikeRange)
			{
				// The spring: a Charge out of near-invisibility, usually through ground the Hunter
				// is already standing in the Slick's oil on - which is the crit.
				_charge.ScriptDirection = toHunter.normalized;
				_charge.UseAbility();
				_noAttackUntil = Time.time + PostAttackCooldown;
				SetState(AIState.Flee);
				return;
			}

			// Holding dead still IS the ambush: stillness keeps concealment, refuels the tank and
			// lets the Hunter make the mistake of walking closer.
			Move(Vector2.zero);
		}

		private void ActClaim()
		{
			Beacon target = PickClaimBeacon();
			if (target == null)
			{
				// Every objective ring painted: spread the web between them.
				Move(WanderDirection());
				return;
			}

			if (target != _claimTarget)
			{
				_claimTarget = target;
				_claimOrbitUntil = 0f;
				_claimBestDistance = float.MaxValue;
				_claimLastProgressTime = Time.time;
			}

			Vector2 position = transform.position;
			Vector2 toBeacon = (Vector2)target.transform.position - position;
			float distance = toBeacon.magnitude;

			// Progress is measured along the route, not across the map: rounding the centre room
			// legitimately takes the bot further from the beacon as the crow flies, and the old
			// straight-line measure read that as being stuck and shelved a beacon it was walking
			// straight at. Progress must also beat the steering jitter - wobble moves the bot a unit
			// or two around a point, so anything under two units of gain is noise.
			float routeDistance = RouteDistance(target.transform.position);
			if (routeDistance < _claimBestDistance - 2f)
			{
				_claimBestDistance = routeDistance;
				_claimLastProgressTime = Time.time;
			}
			else if (_claimOrbitUntil <= 0f && Time.time - _claimLastProgressTime > 6f)
			{
				ShelveBeacon(target);
				_claimTarget = null;
				return;
			}

			// Phase one: drive straight over the beacon, so its centre gets painted - orbiting the
			// rim alone leaves a dry heart that RingIsPainted rightly refuses to sign off on.
			if (_claimOrbitUntil <= 0f)
			{
				if (distance > 0.6f)
				{
					// No route at all means the bake says this beacon is walled off from here.
					// Shelving it immediately is the whole difference between moving on and six
					// seconds of grinding a wall before moving on.
					if (!MoveTo(target.transform.position))
					{
						ShelveBeacon(target);
						_claimTarget = null;
					}
					return;
				}
				_claimOrbitUntil = Time.time + 4.5f;
			}

			// Phase two: one timed lap paints the ring. A timer rather than angle bookkeeping -
			// RingIsPainted retires the beacon on the next pick either way.
			if (Time.time >= _claimOrbitUntil)
			{
				_claimOrbitUntil = 0f;
				_claimTarget = null;
				return;
			}

			Vector2 inward = distance > 0.01f ? toBeacon / distance : Vector2.right;
			Vector2 tangent = new Vector2(-inward.y, inward.x) * _orbitSign;
			float radialError = distance - target.Radius * 0.55f;
			Move(tangent + inward * Mathf.Clamp(radialError * 0.8f, -1f, 1f));
		}

		/// <summary>
		/// Nearest beacon still worth painting: unactivated, with an unoiled ring, and - the part
		/// that was missing - actually reachable on foot. Claiming the objectives first is what
		/// turns the headstart into a power curve rather than ten seconds of scribbling in a corner.
		///
		/// "Nearest" is route length, not straight-line distance. In a depot those are different
		/// numbers, and picking on the straight line is how the bot kept choosing the beacon behind
		/// the wall it was standing against.
		/// </summary>
		private Beacon PickClaimBeacon()
		{
			RoundManager round = RoundManager.Instance;
			OilField field = OilField.Instance;
			if (round == null || field == null)
			{
				return null;
			}

			Beacon best = null;
			float bestDistance = float.MaxValue;

			for (int i = 0; i < round.Beacons.Count; i++)
			{
				Beacon beacon = round.Beacons[i];
				if (beacon == null || beacon.IsActivated || RingIsPainted(field, beacon)
				    || IsShelved(beacon))
				{
					continue;
				}

				// A beacon with no route is not a candidate at all. Without routing every beacon
				// looked equally available, so the bot committed to one it could never reach and
				// only discovered the truth six seconds later, over and over.
				float distance = RouteDistance(beacon.transform.position);
				if (distance == float.MaxValue)
				{
					continue;
				}

				if (distance < bestDistance)
				{
					bestDistance = distance;
					best = beacon;
				}
			}

			return best;
		}

		/// <summary>
		/// Walking distance to a point, or float.MaxValue when nothing connects the two. Falls back
		/// to the straight line when there is no grid, which keeps the bot working - badly, the way
		/// it always did - on a scene with no oil field to bake bounds from.
		/// </summary>
		private float RouteDistance(Vector2 point)
		{
			if (_nav == null)
			{
				return Vector2.Distance(transform.position, point);
			}

			return _nav.TryGetPathDistance(transform.position, point, out float distance)
				? distance
				: float.MaxValue;
		}

		private void ShelveBeacon(Beacon beacon)
		{
			if (beacon == null)
			{
				return;
			}

			float until = Time.time + BeaconShelfSeconds;
			int existing = _shelvedBeacons.IndexOf(beacon);
			if (existing >= 0)
			{
				_shelvedUntil[existing] = until;
				return;
			}

			_shelvedBeacons.Add(beacon);
			_shelvedUntil.Add(until);
		}

		private bool IsShelved(Beacon beacon)
		{
			int index = _shelvedBeacons.IndexOf(beacon);
			if (index < 0)
			{
				return false;
			}

			if (Time.time >= _shelvedUntil[index])
			{
				_shelvedBeacons.RemoveAt(index);
				_shelvedUntil.RemoveAt(index);
				return false;
			}

			return true;
		}

		private static bool RingIsPainted(OilField field, Beacon beacon)
		{
			Vector2 center = beacon.transform.position;
			if (!field.IsOiled(center))
			{
				return false;
			}

			float radius = beacon.Radius * 0.6f;
			int oiled = 0;
			for (int step = 0; step < 4; step++)
			{
				float angle = step * Mathf.PI * 0.5f;
				Vector2 point = center + new Vector2(Mathf.Cos(angle), Mathf.Sin(angle)) * radius;
				if (field.IsOiled(point))
				{
					oiled++;
				}
			}
			return oiled >= 3;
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
				if ((_recoverTarget - position).magnitude < 0.4f)
				{
					_hasRecoverTarget = false; // arrived on a cell that turned out dry: re-probe
				}
				else if (!MoveTo(_recoverTarget))
				{
					// Oil on the wrong side of a wall. Drop it and probe again next tick rather
					// than walk into the wall between here and it.
					_hasRecoverTarget = false;
				}
			}

			if (!_hasRecoverTarget)
			{
				// No oil worth reaching: keep moving, which lays the puddle to park in next tick.
				ActKite();
			}
		}

		/// <summary>
		/// Nothing to claim, nothing to heal: close the distance. The Slick wins by attrition inside
		/// its own territory, so this is a walk toward the Hunter and no further than the comfort
		/// ring - at which point Kite takes over and the usual orbit-and-ambush game resumes.
		/// Routed, because "walk toward the Hunter" across a depot is a walk into a wall otherwise.
		/// </summary>
		private void ActStalk()
		{
			if (_hunter == null)
			{
				Move(WanderDirection());
				return;
			}

			if (Vector2.Distance(transform.position, _hunter.Position) <= ComfortRange)
			{
				ActKite();
				return;
			}

			if (!MoveTo(_hunter.Position))
			{
				// No route to the Hunter - it is in the yard behind a closed shell, or the bake is
				// wrong. Keep painting rather than stand there.
				Move(WanderDirection());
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

		/// <summary>
		/// Steer at a world goal, through the arena rather than at it. Close up, or with the goal in
		/// plain sight, the whiskers keep doing their job - they turn tighter than cell centres do.
		/// Anything further goes through the nav grid, so a beacon two rooms away is a route through
		/// the doorways instead of a heading into the wall between here and there.
		///
		/// Returns false when nothing connects the bot to the goal, which is the caller's cue to
		/// pick a different one. That return is the fix for the camping: unreachable used to be
		/// indistinguishable from far, so the bot committed to goals it could never satisfy until
		/// every one of them was shelved and standing still was all it had left.
		/// </summary>
		private bool MoveTo(Vector2 goal)
		{
			Vector2 position = transform.position;
			Vector2 direct = goal - position;

			if (direct.sqrMagnitude <= DirectSteerRange * DirectSteerRange && IsClear(direct.normalized))
			{
				Move(direct);
				return true;
			}

			if (_nav == null)
			{
				Move(direct);
				return true;
			}

			if (_nav.TryGetWaypoint(position, goal, NavLookaheadCells, out Vector2 waypoint))
			{
				// Still steered through the whiskers: the grid picks the doorway, the whiskers keep
				// the body off its frame and off anything the bake never knew about.
				Move(waypoint - position);
				return true;
			}

			return false;
		}

		private void Move(Vector2 desired)
		{
			// A triggered unstick overrides steering for a beat: the bot slides sideways out of
			// whatever it was grinding against before resuming its goal.
			if (Time.time < _unstickUntil)
			{
				_movement.SetMovement(_unstickDirection);
				_stillSince = -1f;
				return;
			}

			if (desired.sqrMagnitude < 0.01f)
			{
				_movement.SetMovement(Vector2.zero);
				_lastDesired = Vector2.zero;
				if (_stillSince < 0f)
				{
					_stillSince = Time.time;
				}
				return;
			}

			_stillSince = -1f;
			_lastDesired = desired.normalized;
			_movement.SetMovement(SteerAround(_lastDesired));
		}

		/// <summary>
		/// Watchdog: wanting to move but not moving for half a second means wedged on geometry the
		/// whiskers didn't resolve. Slide along whichever perpendicular is clear for a moment, then
		/// hand control back. Cheap insurance - whatever steering misses, this catches.
		/// </summary>
		private void CheckStuck()
		{
			if (_lastDesired.sqrMagnitude < 0.01f || _controller == null || Time.time < _unstickUntil)
			{
				_stuckSince = -1f;
				return;
			}

			if (_controller.Speed.magnitude > 0.5f)
			{
				_stuckSince = -1f;
				return;
			}

			if (_stuckSince < 0f)
			{
				_stuckSince = Time.time;
				return;
			}

			if (Time.time - _stuckSince > 0.5f)
			{
				Vector2 left = new Vector2(-_lastDesired.y, _lastDesired.x);
				_unstickDirection = IsClear(left) ? left
					: IsClear(-left) ? -left
					: -_lastDesired;
				_unstickUntil = Time.time + 0.7f;
				_stuckSince = -1f;
			}
		}

		/// <summary>
		/// Whisker avoidance with an oil preference: every clear heading is scored by how close it
		/// stays to the desired one plus a small bonus for oil ahead. Alignment dominates, so goals
		/// are never overridden - but among comparable headings the bot always drifts back onto its
		/// own slick, where it is faster, hidden and healing. Clear means no wall inside
		/// WhiskerLength and still on the arena's oil grid a little further out - the grid doubles
		/// as the "is this still the playfield" test.
		/// </summary>
		private Vector2 SteerAround(Vector2 desired)
		{
			OilField field = OilField.Instance;
			Vector2 position = transform.position;
			Vector2 best = Vector2.zero;
			bool found = false;
			float bestScore = float.MinValue;
			float bestAngle = 0f;
			bool straightClear = IsClear(desired);

			// In the open, forget any detour. Against an obstacle, remember which way we started
			// rounding it and keep favouring that side: without the memory the symmetric fan picks
			// left one frame and right the next, and the bot orbits in front of a long wall
			// forever instead of following it to its end.
			if (straightClear)
			{
				_detourSign = 0f;
			}

			for (int i = 0; i < AvoidanceAngles.Length; i++)
			{
				float angle = AvoidanceAngles[i];
				Vector2 candidate = Rotate(desired, angle);
				if (!IsClear(candidate))
				{
					continue;
				}

				float score = Vector2.Dot(candidate, desired) + OilAhead(field, position, candidate) * 0.35f;
				if (_detourSign != 0f && angle != 0f && Mathf.Sign(angle) == _detourSign)
				{
					score += 0.5f;
				}

				if (score > bestScore)
				{
					bestScore = score;
					best = candidate;
					bestAngle = angle;
					found = true;
				}
			}

			if (!straightClear && found && bestAngle != 0f)
			{
				_detourSign = Mathf.Sign(bestAngle);
			}

			// Boxed in on every feeler: back straight out.
			return found ? best : -desired;
		}

		private bool IsClear(Vector2 direction)
		{
			Vector2 position = transform.position;

			// A circle cast, not a ray: a ray fired from a body already pressed against a wall
			// starts past the collider's surface and sails through it, which reported "clear"
			// straight into the wall - the bot pinned itself on wall faces for whole rounds. The
			// cast is the character's own radius, so clear means the body actually fits.
			if (Physics2D.CircleCast(position, BodyRadius, direction, WhiskerLength, _obstacleMask).collider != null)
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
					// Oil two metres away through a wall is not a pit stop. The ring probe is blind
					// to geometry, so the reachability check is what stops the bot walking at its
					// own puddle in the next room and calling that a plan.
					if (RouteDistance(point) == float.MaxValue)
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
