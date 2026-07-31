using MoreMountains.TopDownEngine;
using UnityEngine;

namespace Slickline
{
	/// <summary>
	/// Slick ability 3 - Pull. The doc's leash: grabs a Hunter and drags it for a few seconds,
	/// dealing medium damage, usable only in swim mode. In a team game it separates Hunters; in
	/// this 1v1 it is the ambush's opening move - the Slick settles into its oil, vanishes, and
	/// hauls the Hunter onto ground where Charge hits three times harder.
	///
	/// The drag is the Dragline's tether inverted: a clamp radius around a moving anchor (the
	/// Slick), shrinking at ReelSpeed. Inside the circle the Hunter steers freely - it can shoot,
	/// dodge, even walk toward the Slick - it simply cannot get further away than the line allows.
	/// Same physics rule as the trap: the clamp writes Rigidbody2D.position in FixedUpdate,
	/// because that is the only write TopDownController2D does not overwrite.
	///
	/// Counterplay is geometry, not mashing: the line snaps the instant a wall crosses it, so the
	/// Hunter's escape is to break line of sight - and shooting back down the line is always
	/// available, which is exactly the trade the doc wants ("kill more effectively" in oil, not
	/// "kill for free").
	/// </summary>
	public class SlickPull : SlicklineAbility
	{
		[Header("Grab")]
		[Tooltip("Furthest Hunter the leash can land on. Just inside the Harpoon's 13m so the sniper always outranges the leash - the Slick has to have closed some distance before this threatens.")]
		public float Range = 8f;

		[Tooltip("Layers that block the grab and cut a live line. A wall between the two is both the reason a grab fails and the Hunter's way out of one.")]
		public LayerMask BlockingLayers;

		[Tooltip("Tank fuel spent on the grab. Cheaper than Burst: the leash is a setup, the payoff still has to be bought separately.")]
		public float TankCost = 12f;

		[Header("Leash")]
		[Tooltip("Seconds the line holds. The doc's number.")]
		public float LeashDuration = 4f;

		[Tooltip("World units per second the leash radius shrinks. Over the full duration this reels in most of the grab range; a Hunter that runs early loses less ground.")]
		public float ReelSpeed = 2.1f;

		[Tooltip("The reel stops at this distance - the point of Pull is delivering the Hunter onto oiled ground, not stacking two characters on one spot.")]
		public float MinimumDistance = 1.6f;

		[Tooltip("Seconds the Slick may be out of swim mode before the line snaps. Covers drifting over a burned patch of its own slick; standing on dry ground for longer than this drops the catch.")]
		public float SwimGraceSeconds = 0.5f;

		[Tooltip("Separation speed, in world units per second, above which the line parts. Running from the leash is ~8 (hunter speed plus the reel) and holds; a Charge away or a harpoon yank on the Slick is 25+ and snaps. This is what keeps the leash honest under violent movement - nothing gets towed at dash speed - and it makes a hard knockback on either end a rescue.")]
		public float SnapSpeed = 15f;

		[Header("Damage")]
		[Tooltip("Damage per second while held, ticked in small bites. Medium by the doc: the full 4s ride costs about a Burst and a half, and unlike Burst it cannot be walked out of.")]
		public float DamagePerSecond = 4.5f;

		[Tooltip("Seconds between damage ticks.")]
		public float TickInterval = 0.7f;

		[Tooltip("Speed multiplier on the held Hunter. Mild - the shrinking circle does the dragging; this only makes fighting the line feel like wading.")]
		[Range(0.2f, 1f)] public float HeldSpeedMultiplier = 0.85f;

		[Header("Look")]
		[Tooltip("The line's colour. The Slick's own violet, darker than the Dragline's hunter-orange, so whose leash it is reads at a glance.")]
		public Color LineColor = new Color(0.62f, 0.4f, 0.95f, 0.9f);

		[Tooltip("Thickness of the drawn line in world units. Matched to the Dragline's for the same on-screen reasons.")]
		public float LineThickness = 0.22f;

		/// <summary>True while a Hunter is on the line. Read by the HUD label, the bot and the self-test.</summary>
		public bool IsLeashing => _victim != null;

		/// <summary>Current clamp radius, for the self-test to watch shrink.</summary>
		public float CurrentLeashRadius { get; private set; }

		/// <summary>
		/// Ready needs a live grab, not just a cooldown: swim mode on, and a Hunter in range with a
		/// clear line. Folding the whole gate into IsReady keeps the HUD honest - the cell lights
		/// up exactly when pressing the key would do something - and it means a press can never
		/// spend the long cooldown on a whiff.
		/// </summary>
		public override bool IsReady => base.IsReady && !IsLeashing
			&& _oil != null && _oil.IsSwimming && FindTarget() != null;

		private const int LineSegmentCount = 4;

		private SlickOil _oil;
		private SlickConcealment _conceal;
		private SlicklinePlayer _victim;
		private Rigidbody2D _victimBody;
		private SlowEffect _victimSlow;
		private float _leashedFor;
		private float _outOfSwimFor;
		private float _nextTickTime;
		private SpriteRenderer[] _lineSegments;

		protected override void Initialization()
		{
			base.Initialization();
			_oil = GetComponent<SlickOil>();
			_conceal = GetComponent<SlickConcealment>();

			if (BlockingLayers == 0)
			{
				BlockingLayers = LayerManager.ObstaclesLayerMask;
			}

			AbilityLabel = "PULL";
			if (string.IsNullOrEmpty(InputHint))
			{
				InputHint = "E / Enter";
			}

			BuildLineSegments();
		}

		/// <summary>
		/// Same construction as the Dragline's rope, for the same two reasons: stretched squares
		/// need no material a built player could lose, and several segments along a curve can sag,
		/// which one quad never can.
		/// </summary>
		private void BuildLineSegments()
		{
			_lineSegments = new SpriteRenderer[LineSegmentCount];
			for (int i = 0; i < LineSegmentCount; i++)
			{
				GameObject segment = new GameObject("PullLine" + i);
				segment.transform.SetParent(transform, false);
				SpriteRenderer renderer = segment.AddComponent<SpriteRenderer>();
				renderer.sprite = SlicklineShapes.Square();
				renderer.color = LineColor;
				renderer.sortingOrder = 4;
				renderer.enabled = false;
				_lineSegments[i] = renderer;
			}
		}

		/// <summary>Nearest living Hunter inside Range with a clear line. Null when there is no grab.</summary>
		public SlicklinePlayer FindTarget()
		{
			RoundManager round = RoundManager.Instance;
			if (round == null)
			{
				return null;
			}

			Vector2 origin = transform.position;
			SlicklinePlayer best = null;
			float bestSquared = Range * Range;

			for (int i = 0; i < round.PlayerCount; i++)
			{
				SlicklinePlayer player = round.GetPlayer(i);
				if (player == null || !player.IsAlive || player.Role != PlayerRole.Hunter)
				{
					continue;
				}

				float distanceSquared = (player.Position - origin).sqrMagnitude;
				if (distanceSquared > bestSquared)
				{
					continue;
				}
				if (LineOfSight.Blocked(origin, player.Position, BlockingLayers))
				{
					continue;
				}

				best = player;
				bestSquared = distanceSquared;
			}

			return best;
		}

		protected override void OnAbilityUsed()
		{
			SlicklinePlayer target = FindTarget();
			if (target == null)
			{
				// IsReady checked a target an instant ago; losing it between the press and this
				// frame is possible but rare, and the cooldown is already spent. Shrug visibly.
				EffectRing.Spawn(transform.position, 0.3f, 1.2f, 0.25f,
					new Color(1f, 1f, 1f, 0.4f), 0.5f);
				return;
			}

			_victim = target;
			_victimBody = target.GetComponent<Rigidbody2D>();
			_victimSlow = target.GetComponent<SlowEffect>();
			_leashedFor = 0f;
			_outOfSwimFor = 0f;
			_nextTickTime = Time.time + TickInterval;
			CurrentLeashRadius = Vector2.Distance(transform.position, target.Position);

			_oil?.SpendTank(TankCost);
			SlicklineAudio.Play("pull", 0.85f);
			ArenaCamera.Shake(0.3f, 0.25f);

			// One ring at each end, so the grab reads as a connection rather than two unrelated
			// flashes.
			EffectRing.Spawn(transform.position, 0.3f, 1.6f, 0.3f, LineColor, 0.4f);
			EffectRing.Spawn(target.Position, 0.2f, 1.8f, 0.35f,
				new Color(LineColor.r, LineColor.g, LineColor.b, 0.8f), 0.45f);
		}

		public override void ProcessAbility()
		{
			base.ProcessAbility();

			if (_victim == null)
			{
				return;
			}

			RoundManager round = RoundManager.Instance;
			if (round == null || round.State != RoundState.Playing
			    || _player == null || !_player.IsAlive || !_victim.IsAlive)
			{
				Release(snapped: false);
				return;
			}

			_leashedFor += Time.deltaTime;
			if (_leashedFor >= LeashDuration)
			{
				Release(snapped: false);
				return;
			}

			// The leash is a swim power all the way through, with just enough grace to survive the
			// Slick drifting across a burned cell of its own slick.
			_outOfSwimFor = _oil != null && _oil.IsSwimming ? 0f : _outOfSwimFor + Time.deltaTime;
			if (_outOfSwimFor > SwimGraceSeconds)
			{
				Release(snapped: true);
				return;
			}

			// A wall across the line cuts it - the Hunter's designed escape.
			if (LineOfSight.Blocked(transform.position, _victim.Position, BlockingLayers))
			{
				Release(snapped: true);
				return;
			}

			CurrentLeashRadius = Mathf.Max(MinimumDistance, CurrentLeashRadius - ReelSpeed * Time.deltaTime);

			// Refreshed each frame with a short duration, like the Dragline's drag, so it lapses on
			// its own the moment anything releases the line.
			_victimSlow?.ApplySlow(HeldSpeedMultiplier, 0.25f);

			// A monster with a Hunter on its line is not hidden from anyone. Mirrors the Dragline
			// revealing a caught Slick - being in a leash fight makes both ends visible.
			_conceal?.Reveal(0.25f);

			if (Time.time >= _nextTickTime)
			{
				_nextTickTime = Time.time + TickInterval;
				if (DamagePerSecond > 0f && _victim.Health != null)
				{
					Vector2 direction = ((Vector2)transform.position - _victim.Position).normalized;
					_victim.Health.Damage(DamagePerSecond * TickInterval, gameObject, 0.05f, 0f, direction);
				}
			}
		}

		/// <summary>
		/// The clamp, on the physics clock for the same reason the Dragline's is: the controller
		/// recomputes its move from the rigidbody every step, so a position written anywhere else
		/// is overwritten before it renders. Writing Rigidbody2D.position is a teleport and skips
		/// collision - safe here because it is always inward along a line both ends just proved
		/// clear of walls, and never further than one frame of reeling.
		/// </summary>
		private void FixedUpdate()
		{
			if (_victim == null)
			{
				return;
			}

			// The round ending freezes the Character - which stops ProcessAbility, but not this.
			// Without the check the clamp keeps dragging a frozen Hunter across the end screen.
			RoundManager round = RoundManager.Instance;
			if (round == null || round.State != RoundState.Playing || !_victim.IsAlive)
			{
				Release(snapped: false);
				return;
			}

			Vector2 anchor = transform.position;
			Vector2 offset = (Vector2)_victim.transform.position - anchor;
			float distance = offset.magnitude;

			if (distance <= CurrentLeashRadius || distance < 0.001f)
			{
				return;
			}

			// The pair ended last step clamped at the radius, so the overshoot accumulated in one
			// step IS the separation speed. Wrenched apart faster than the reel can answer, the
			// line parts rather than towing anyone at dash speed (which would also skip collision).
			if ((distance - CurrentLeashRadius) / Time.fixedDeltaTime > SnapSpeed)
			{
				Release(snapped: true);
				return;
			}

			Vector2 clamped = anchor + offset / distance * CurrentLeashRadius;

			if (_victimBody != null)
			{
				_victimBody.position = clamped;
			}
			else
			{
				_victim.transform.position = new Vector3(clamped.x, clamped.y,
					_victim.transform.position.z);
			}
		}

		private void Release(bool snapped)
		{
			if (snapped && _victim != null)
			{
				EffectRing.Spawn(_victim.Position, 0.2f, 1.4f, 0.3f,
					new Color(1f, 1f, 1f, 0.6f), 0.4f);
				SlicklineAudio.Play("dragline_hit", 0.5f);
			}

			_victim = null;
			_victimBody = null;
			_victimSlow = null;

			if (_lineSegments != null)
			{
				for (int i = 0; i < _lineSegments.Length; i++)
				{
					if (_lineSegments[i] != null)
					{
						_lineSegments[i].enabled = false;
					}
				}
			}
		}

		/// <summary>
		/// Drawn in LateUpdate so the endpoints are this frame's, not last physics step's - a line
		/// lagging its own endpoints reads as elastic in the wrong way.
		/// </summary>
		private void LateUpdate()
		{
			if (_victim == null || _lineSegments == null)
			{
				return;
			}

			Vector2 anchor = transform.position;
			Vector2 toVictim = _victim.Position - anchor;
			float span = toVictim.magnitude;
			if (span < 0.001f)
			{
				return;
			}

			Vector2 direction = toVictim / span;
			Vector2 perpendicular = new Vector2(-direction.y, direction.x);

			// Taut against the clamp = no sag; Hunter walking inward = slack that hangs. Same
			// vocabulary as the Dragline, so a leash is a leash whoever owns it.
			float slack = Mathf.Clamp01(1f - span / Mathf.Max(0.01f, CurrentLeashRadius));
			float sag = slack * Mathf.Min(1.2f, span * 0.22f)
				* (0.85f + 0.15f * Mathf.Sin(Time.time * 3.1f));

			// Brightens over the ride: the line is also the timer, and a Hunter should be able to
			// read "nearly over" off it.
			float life = Mathf.Clamp01(_leashedFor / Mathf.Max(0.01f, LeashDuration));
			Color color = Color.Lerp(LineColor, new Color(0.95f, 0.85f, 1f), life * 0.5f);
			color.a = 0.9f;

			Vector2 previous = Vector2.zero;
			for (int i = 0; i < _lineSegments.Length; i++)
			{
				float t = (i + 1f) / _lineSegments.Length;
				float bulge = sag * 4f * t * (1f - t);
				Vector2 current = direction * (span * t) + perpendicular * bulge;

				Vector2 segment = current - previous;
				float length = segment.magnitude;

				SpriteRenderer renderer = _lineSegments[i];
				renderer.enabled = true;
				renderer.color = color;
				renderer.transform.localPosition = (previous + current) * 0.5f;
				renderer.transform.localRotation =
					Quaternion.Euler(0f, 0f, Mathf.Atan2(segment.y, segment.x) * Mathf.Rad2Deg);
				renderer.transform.localScale = new Vector3(length, LineThickness, 1f);

				previous = current;
			}
		}
	}
}
