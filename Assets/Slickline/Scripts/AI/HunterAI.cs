using MoreMountains.TopDownEngine;
using UnityEngine;

namespace Slickline
{
	/// <summary>
	/// Drives the Hunter when the round is played solo as the Slick - the mirror of SlickAI, and
	/// the bot MatchMode.HumanRole was written in anticipation of.
	///
	/// Puppets the character the same way SlickAI and the capture harness do - ScriptDrivenInput
	/// plus SetMovement for steering, and the weapon's public SetAimDirection / Fire /
	/// ReleaseTrigger for shooting - so the bot goes through exactly the code paths a human
	/// Hunter would: same ammo economy, same truck trips, same gadget charges, same line-of-sight
	/// rules. The input manager is unlinked, so a human mashing the Player 1 keys cannot fight it
	/// for the wheel.
	///
	/// It also cannot cheat the Slick's concealment: its sight range collapses with
	/// SlickConcealment.Concealment01, so a submerged Slick is as invisible to the bot as it is to
	/// a person squinting at the screen, and the honest answers are the same ones a person has -
	/// the Motion Sensor's one charge, a dragline's ping, or sweeping the flamethrower through
	/// the oil on a hunch.
	///
	/// Three states. The Hunter's game is a checklist, not a territory: burn toward the Slick when
	/// it is known, stand on beacons when it is not, and keep the tank full in between. Whatever
	/// kit the loadout screen picked for it - one weapon, one gadget - is the kit it plays.
	/// </summary>
	public class HunterAI : MonoBehaviour
	{
		private enum AIState
		{
			/// <summary>Push the Slick's known or last-known position and shoot on sight.</summary>
			Hunt,
			/// <summary>Stand on the ammo truck until every carried weapon is full.</summary>
			Refill,
			/// <summary>Stand on the nearest unactivated beacon and channel it.</summary>
			Channel
		}

		[Header("Perception")]
		[Tooltip("Beyond this the Slick is not spotted even with clear line of sight and no concealment.")]
		public float SightRange = 15f;

		[Tooltip("Fraction of sight range left against a fully submerged Slick. Its concealment scales the range down toward this floor - nearly point blank.")]
		[Range(0f, 1f)] public float ConcealedSightFraction = 0.09f;

		[Tooltip("Seconds the bot keeps pushing the last seen position after losing sight.")]
		public float MemorySeconds = 3f;

		[Tooltip("Seconds of continuous sight before the bot opens fire. Its trigger reaction time.")]
		public float ReactionDelay = 0.22f;

		[Tooltip("Seconds without a sighting before the Motion Sensor charge is spent. Long enough that the single use goes to a genuine disappearance, not a corner.")]
		public float SensorAfterUnseenSeconds = 6f;

		[Header("Fighting")]
		[Tooltip("Fraction of the current weapon's range the bot tries to fight at. The flamethrower wants to press in; the harpoon multiplies this off a 13m range and stands off.")]
		[Range(0.2f, 1f)] public float PreferredRangeFraction = 0.55f;

		[Tooltip("Ammo fraction of the current weapon below which the bot breaks for the truck (when it can disengage).")]
		[Range(0f, 1f)] public float RefillBelowFraction = 0.25f;

		[Header("Steering")]
		[Tooltip("How hard oiled ground repels the pathing. The Hunter loses speed and grip in oil, so it walks the dry lane when one exists - but alignment dominates, so it still wades in after a target.")]
		public float OilAvoidance = 0.35f;

		[Tooltip("Length of the obstacle-avoidance feelers, in world units.")]
		public float WhiskerLength = 2.4f;

		[Header("Pacing")]
		[Tooltip("Seconds between decisions. This is the bot's reaction time - lower is meaner.")]
		public float DecisionInterval = 0.22f;

		/// <summary>Current state name, for the self-test and debugging overlays.</summary>
		public string CurrentStateName => _state.ToString();

		// The avoidance fan, tried in order: straight, then increasingly sideways. Same fan as
		// SlickAI's, because both characters steer the same arena.
		private static readonly float[] AvoidanceAngles = { 0f, 30f, -30f, 60f, -60f, 100f, -100f };

		private SlicklinePlayer _player;
		private Character _character;
		private CharacterMovement _movement;
		private HunterWeapon _weapon;
		private HunterMotionSensor _sensor;
		private HunterDragline _dragline;
		private HunterOilBurner _burner;
		private TopDownController _controller;
		private AmmoTruck _truck;
		private LayerMask _obstacleMask;

		private AIState _state = AIState.Hunt;
		private float _nextDecisionTime;

		private SlicklinePlayer _slick;
		private SlickConcealment _slickConcealment;

		// Perception memory.
		private bool _seen;
		private Vector2 _lastKnownPosition;
		private float _lastSeenTime = float.NegativeInfinity;
		private float _seenSince = float.NegativeInfinity;

		// Steering memory - same watchdog-and-detour scheme as SlickAI.
		private Vector2 _lastDesired;
		private float _stuckSince = -1f;
		private float _unstickUntil;
		private Vector2 _unstickDirection;
		private float _detourSign;
		private float _orbitSign = 1f;
		private float _nextOrbitFlipTime;

		private Beacon _channelTarget;
		private bool _stakedAtTarget;

		private Vector2 _navDirection;
		private float _nextNavTime;

		/// <summary>
		/// Puts a bot on a Hunter. Called by the loadout screen when BOT is picked for the Hunter's
		/// control row. The rename and the hint change happen here, immediately, because the HUD
		/// rebuilds its panels in the same frame - Start() on the new component would run one frame
		/// too late for it. Same contract as SlickAI.Activate.
		/// </summary>
		public static HunterAI Activate(SlicklinePlayer player)
		{
			if (player == null || player.Role != PlayerRole.Hunter)
			{
				return null;
			}

			HunterAI ai = player.GetComponent<HunterAI>();
			if (ai == null)
			{
				ai = player.gameObject.AddComponent<HunterAI>();
			}

			player.DisplayName = "HUNTER BOT";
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
			_weapon = GetComponent<HunterWeapon>();
			_sensor = GetComponent<HunterMotionSensor>();
			_dragline = GetComponent<HunterDragline>();
			_burner = GetComponent<HunterOilBurner>();
			_controller = GetComponent<TopDownController>();
			_truck = FindObjectOfType<AmmoTruck>();
			_obstacleMask = LayerManager.ObstaclesLayerMask;

			if (_character == null || _movement == null || _weapon == null)
			{
				Debug.LogError("HunterAI: no Character/CharacterMovement/HunterWeapon to drive, disabling.");
				enabled = false;
				return;
			}

			// Same takeover the capture harness performs: movement listens to SetMovement, and
			// unlinking the input manager makes every ability's HandleInput a no-op - including the
			// weapon's mouse aim, which would otherwise re-aim it at the cursor every frame.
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

			// Frozen covers the loadout screen, the Slick's headstart and the end of round.
			// Perception still runs: a Hunter waiting out the headstart watches the Slick leave.
			Perceive();

			if (_character.ConditionState.CurrentState != CharacterStates.CharacterConditions.Normal)
			{
				return;
			}

			if (Time.time >= _nextDecisionTime)
			{
				_nextDecisionTime = Time.time + DecisionInterval;
				Decide(round);
			}

			Act(round);
			CheckStuck();
		}

		#region Perception

		private void Perceive()
		{
			if (_slick == null || !_slick.IsAlive)
			{
				_slick = FindSlick();
				_slickConcealment = _slick != null ? _slick.GetComponent<SlickConcealment>() : null;
			}

			if (_slick == null)
			{
				_seen = false;
				return;
			}

			Vector2 position = transform.position;
			Vector2 toSlick = _slick.Position - position;

			// Concealment scales the sight range down, not a coin flip per frame: a submerged Slick
			// is only noticed almost underfoot, exactly like it reads on screen. Ability reveals and
			// the Motion Sensor push Concealment01 back toward 0, so those flow through for free.
			float concealment = _slickConcealment != null ? _slickConcealment.Concealment01 : 0f;
			float effectiveRange = SightRange * Mathf.Lerp(1f, ConcealedSightFraction, concealment);

			bool seenNow = toSlick.sqrMagnitude <= effectiveRange * effectiveRange
				&& !LineOfSight.Blocked(position, _slick.Position, _obstacleMask);

			// A sprung dragline pings its owner: the trap's location is honest knowledge even
			// through walls, exactly as it would be for a human reading the ping off the HUD.
			if (!seenNow && _dragline != null && _dragline.IsAnyLeashing && _dragline.LastPlaced != null)
			{
				_lastKnownPosition = _dragline.LastPlaced.transform.position;
				_lastSeenTime = Time.time;
			}

			if (seenNow)
			{
				if (!_seen)
				{
					_seenSince = Time.time;
				}
				_lastKnownPosition = _slick.Position;
				_lastSeenTime = Time.time;
			}
			_seen = seenNow;
		}

		private SlicklinePlayer FindSlick()
		{
			RoundManager round = RoundManager.Instance;
			if (round == null)
			{
				return null;
			}

			for (int i = 0; i < round.PlayerCount; i++)
			{
				SlicklinePlayer player = round.GetPlayer(i);
				if (player != null && player.IsAlive && player.Role == PlayerRole.Slick)
				{
					return player;
				}
			}
			return null;
		}

		#endregion

		#region Decisions

		private void Decide(RoundManager round)
		{
			float distance = _slick != null
				? Vector2.Distance(transform.position, _slick.Position)
				: float.MaxValue;
			bool slickKnown = Time.time - _lastSeenTime < MemorySeconds;

			HunterWeapon.WeaponMode mode = _weapon.CurrentMode;
			float ammo01 = mode.AmmoCapacity > 0 ? mode.CurrentAmmo / (float)mode.AmmoCapacity : 1f;

			// Ammo first: an empty weapon loses every fight this bot picks. But never turn tail
			// with the Slick visibly on top of it - an about-face there is a free chase for the
			// Slick and a dead Hunter at the truck.
			if (_state == AIState.Refill)
			{
				if (!_weapon.NeedsAmmo() || (_seen && distance < 3f))
				{
					_state = AIState.Hunt;
				}
			}
			else if (ammo01 < RefillBelowFraction && _truck != null && !(_seen && distance < 6f))
			{
				_state = AIState.Refill;
			}
			else if (slickKnown)
			{
				_state = AIState.Hunt;
				PickWeaponFor(distance);
			}
			else
			{
				_state = AIState.Channel;
			}

			// Blind for a while: spend the sensor charge to find out where the Slick went. IsReady
			// carries the whole gate - the single charge, and whether the loadout even equipped it.
			if (!_seen && _sensor != null && _sensor.IsReady
			    && Time.time - _lastSeenTime > SensorAfterUnseenSeconds)
			{
				_sensor.UseAbility();
			}

			// The strafe direction flips on a slow random clock so fights wander instead of the
			// bot wearing a circular groove around its target.
			if (Time.time >= _nextOrbitFlipTime)
			{
				_nextOrbitFlipTime = Time.time + Random.Range(3f, 7f);
				_orbitSign = Random.value < 0.5f ? -1f : 1f;
			}
		}

		/// <summary>
		/// Cycles to the carried weapon that suits the current distance: flamethrower in close,
		/// harpoon at long range, scatter gun between. With the loadout's usual single weapon this
		/// is a no-op; the full three-weapon kit (the self-test's default) actually switches.
		/// </summary>
		private void PickWeaponFor(float distance)
		{
			for (int i = 0; i < _weapon.EquippedCount; i++)
			{
				if (SuitsDistance(_weapon.CurrentMode, distance))
				{
					return;
				}
				_weapon.SwitchWeapon();
			}
			// Full cycle with no fit: the kit simply lacks a weapon for this range. Stay put -
			// the movement code will close or open the gap toward CurrentMode's preference.
		}

		private static bool SuitsDistance(HunterWeapon.WeaponMode mode, float distance)
		{
			if (mode.Kind == HunterWeapon.WeaponKind.Cone)
			{
				return distance <= 5f;
			}
			if (mode.PullDistance > 0f)
			{
				return distance > 5f; // the harpoon's job is exactly the range the flame can't reach
			}
			return distance > 3f && distance <= 7f;
		}

		#endregion

		#region Acting

		private void Act(RoundManager round)
		{
			switch (_state)
			{
				case AIState.Refill: ActRefill(); break;
				case AIState.Channel: ActChannel(round); break;
				default: ActHunt(); break;
			}
		}

		private void ActHunt()
		{
			Vector2 position = transform.position;
			Vector2 target = _seen && _slick != null ? _slick.Position : _lastKnownPosition;
			Vector2 toTarget = target - position;
			float distance = toTarget.magnitude;

			HunterWeapon.WeaponMode mode = _weapon.CurrentMode;
			float preferred = mode.Range * PreferredRangeFraction;

			if (!_seen)
			{
				// Walking the memory: push the last known spot; Decide flips to Channel once the
				// memory expires. Burn a path if the ground underfoot is slowing us down.
				Move(distance > 0.8f ? NavigateToward(target) : WanderDirection());
				BurnPathIfOiled();
				return;
			}

			// Movement policy per weapon: the flamethrower presses in, the harpoon stands off and
			// backpedals, everything else holds the ring. The strafe keeps the bot a moving target
			// at its chosen range instead of a mannequin.
			bool standoff = mode.PullDistance > 0f;
			if (distance > preferred)
			{
				// Routed, not straight: a visible Slick can still be on the far side of a sill or
				// a fence, and walking the wall face is exactly the bug this bot shipped with.
				Move(NavigateToward(target));
			}
			else if (standoff && distance < preferred * 0.7f)
			{
				Move(-toTarget);
			}
			else
			{
				Vector2 inward = distance > 0.01f ? toTarget / distance : Vector2.right;
				Vector2 tangent = new Vector2(-inward.y, inward.x) * _orbitSign;
				float radialError = Mathf.Clamp((distance - preferred) * 0.6f, -1f, 1f);
				Move(tangent + inward * radialError);
			}

			TryFire(target, distance, mode);
		}

		private void TryFire(Vector2 target, float distance, HunterWeapon.WeaponMode mode)
		{
			if (Time.time - _seenSince < ReactionDelay)
			{
				return;
			}

			Vector2 position = transform.position;
			if (distance > mode.Range * 0.97f || LineOfSight.Blocked(position, target, _obstacleMask))
			{
				return;
			}

			_weapon.SetAimDirection(target - position);
			if (mode.SemiAuto)
			{
				// The bot has no trigger to let go of; Fire's own rate limit paces the taps.
				_weapon.ReleaseTrigger();
			}
			_weapon.Fire();
		}

		/// <summary>
		/// Nothing to shoot at, standing in the Slick's oil: burn along the walking direction.
		/// OilTraction is bleeding speed off every step here, and a flame lane costs less than the
		/// chase it would otherwise lose - but only on a comfortable budget, because clearing
		/// ground is never worth walking to the truck mid-hunt.
		/// </summary>
		private void BurnPathIfOiled()
		{
			HunterWeapon.WeaponMode mode = _weapon.CurrentMode;
			if (mode.Kind != HunterWeapon.WeaponKind.Cone
			    || mode.AmmoCapacity <= 0
			    || mode.CurrentAmmo / (float)mode.AmmoCapacity < 0.4f)
			{
				return;
			}

			OilField field = OilField.Instance;
			if (field == null || !field.IsOiled(transform.position) || _lastDesired.sqrMagnitude < 0.01f)
			{
				return;
			}

			_weapon.SetAimDirection(_lastDesired);
			_weapon.Fire();
		}

		private void ActRefill()
		{
			if (_truck == null)
			{
				_state = AIState.Hunt;
				return;
			}

			Vector2 toTruck = (Vector2)_truck.transform.position - (Vector2)transform.position;
			// Well inside the radius, so a knockback graze doesn't reset the refill timer.
			Move(toTruck.magnitude > _truck.Radius * 0.4f
				? NavigateToward(_truck.transform.position)
				: Vector2.zero);
		}

		private void ActChannel(RoundManager round)
		{
			Beacon target = NearestUnactivatedBeacon(round);
			if (target == null)
			{
				// Every beacon done means the round is over; this is one frame of limbo at most.
				Move(Vector2.zero);
				return;
			}

			if (target != _channelTarget)
			{
				_channelTarget = target;
				_stakedAtTarget = false;
			}

			Vector2 position = transform.position;
			Vector2 toBeacon = (Vector2)target.transform.position - position;

			if (toBeacon.magnitude > 0.6f)
			{
				Move(NavigateToward(target.transform.position));
				BurnPathIfOiled();
				return;
			}

			Move(Vector2.zero);
			PlaceGadgets(target, position);

			// A contested ring with no visible contester means the Slick is submerged somewhere in
			// it. Sweep the flame through the ring: it burns the cover away and forces the fight -
			// the same answer a human on this kit reaches for.
			HunterWeapon.WeaponMode mode = _weapon.CurrentMode;
			if (target.IsContested && !_seen
			    && mode.Kind == HunterWeapon.WeaponKind.Cone
			    && mode.CurrentAmmo > mode.AmmoCapacity * 0.2f)
			{
				float sweep = Time.time * 3.2f;
				_weapon.SetAimDirection(new Vector2(Mathf.Cos(sweep), Mathf.Sin(sweep)));
				_weapon.Fire();
			}
		}

		/// <summary>
		/// The deployables want to be at the objective: a dragline staked on a beacon catches the
		/// Slick that comes to contest it, and a burner makes the channel a safe zone. Both gates
		/// ride on IsReady, which already answers whether the loadout equipped the gadget at all.
		/// </summary>
		private void PlaceGadgets(Beacon beacon, Vector2 position)
		{
			if (_stakedAtTarget)
			{
				return;
			}

			if (_dragline != null && _dragline.IsReady
			    && _dragline.DeployedCount < _dragline.MaximumDeployed)
			{
				_dragline.UseAbility();
				_stakedAtTarget = true;
			}
			else if (_burner != null && _burner.IsReady
			         && _burner.DeployedCount < _burner.MaximumDeployed
			         && OilField.Instance != null && OilField.Instance.IsOiled(position))
			{
				// Only worth a charge where there is oil for it to burn.
				_burner.UseAbility();
				_stakedAtTarget = true;
			}
		}

		private Beacon NearestUnactivatedBeacon(RoundManager round)
		{
			Beacon nearest = null;
			float nearestDistance = float.MaxValue;
			Vector2 position = transform.position;

			for (int i = 0; i < round.Beacons.Count; i++)
			{
				Beacon beacon = round.Beacons[i];
				if (beacon == null || beacon.IsActivated)
				{
					continue;
				}

				float distance = ((Vector2)beacon.transform.position - position).sqrMagnitude;
				if (distance < nearestDistance)
				{
					nearestDistance = distance;
					nearest = beacon;
				}
			}

			return nearest;
		}

		#endregion

		#region Steering

		/// <summary>
		/// Routed direction toward a goal, throttled to a few A* queries a second. Falls back to
		/// the straight line when no route exists, which hands the problem back to the whiskers -
		/// never worse than the pre-pathfinding behaviour.
		/// </summary>
		private Vector2 NavigateToward(Vector2 target)
		{
			if (Time.time >= _nextNavTime)
			{
				_nextNavTime = Time.time + 0.15f;
				Vector2 position = transform.position;
				_navDirection = ArenaNav.TryDirection(position, target, out Vector2 routed)
					? routed
					: target - position;
			}
			return _navDirection;
		}

		/// <summary>Slow Perlin drift for the rare moment with no goal at all.</summary>
		private Vector2 WanderDirection()
		{
			float t = Time.time * 0.35f;
			float angle = (Mathf.PerlinNoise(t, 17.3f) - 0.5f) * 4f * Mathf.PI;
			return new Vector2(Mathf.Cos(angle), Mathf.Sin(angle));
		}

		private void Move(Vector2 desired)
		{
			if (Time.time < _unstickUntil)
			{
				_movement.SetMovement(_unstickDirection);
				return;
			}

			if (desired.sqrMagnitude < 0.01f)
			{
				_movement.SetMovement(Vector2.zero);
				_lastDesired = Vector2.zero;
				return;
			}

			_lastDesired = desired.normalized;
			_movement.SetMovement(SteerAround(_lastDesired));
		}

		/// <summary>
		/// Whisker avoidance with an oil aversion - SlickAI's steering with the oil bonus turned
		/// into a penalty, because oil costs this character speed and grip instead of granting
		/// them. Alignment dominates, so the aversion picks the dry lane when both lead to the
		/// goal but never stops the bot wading in after a target.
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

			// Wall-following memory, same as SlickAI: keep favouring the side we started rounding
			// an obstacle on, or the symmetric fan mills in front of long walls forever.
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

				float score = Vector2.Dot(candidate, desired) - OilAhead(field, position, candidate) * OilAvoidance;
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

			return found ? best : -desired;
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

		private bool IsClear(Vector2 direction)
		{
			Vector2 position = transform.position;

			// A circle cast, not a ray, for SlickAI's reason: a ray from a body already pressed
			// against a wall starts past the collider and reports "clear" straight into it.
			if (Physics2D.CircleCast(position, 0.4f, direction, WhiskerLength, _obstacleMask).collider != null)
			{
				return false;
			}

			OilField field = OilField.Instance;
			return field == null || field.Contains(position + direction * (WhiskerLength + 1f));
		}

		/// <summary>
		/// Watchdog: wanting to move but not moving for half a second means wedged on geometry the
		/// whiskers didn't resolve. Slide along whichever perpendicular is clear, then resume.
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
