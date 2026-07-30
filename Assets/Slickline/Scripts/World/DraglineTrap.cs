using MoreMountains.TopDownEngine;
using UnityEngine;

namespace Slickline
{
	/// <summary>
	/// The Dragline: a hidden line trap a Hunter stakes into the ground.
	///
	/// Rules, from DESIGN.md:
	/// - hidden while it sits in oil, and it stays hidden after the Slick paints over it
	/// - the Slick has to *pull* to break it, not wait it out
	/// - triggering pings the Hunter who placed it
	///
	/// The leash is a positional tether rather than a slow: while caught, the Slick may move freely
	/// inside LeashRadius of the stake and simply cannot leave it. A slow would have read as "the
	/// Slick is sluggish for a moment"; a tether reads as being held, which is the whole point, and
	/// it keeps the escape in the Slick's hands instead of on a timer.
	///
	/// Presence is a distance check for the same reason Beacon uses one: no trigger collider means
	/// no missed OnTriggerExit leaving a Slick leashed to a trap it already broke.
	/// </summary>
	public class DraglineTrap : MonoBehaviour
	{
		[Header("Arming")]
		[Tooltip("Seconds after placement before the trap can catch anything, so a Hunter can't stake one directly under a Slick that is already on top of it.")]
		public float ArmDelay = 0.5f;

		[Tooltip("How close the Slick has to come to trip the line.")]
		public float TriggerRadius = 0.9f;

		[Header("Leash")]
		[Tooltip("Resting length of the line. The Slick moves completely freely inside this circle - the line is slack there and does not pull at all. Raised from 1.7: at that length the leash read as being nailed to the floor rather than tied to something.")]
		public float LeashRadius = 3.2f;

		[Tooltip("How much further than LeashRadius the Slick can drag the line before it is fully taut. This is the whole difference between a tether and a pin: inside this band the Slick does move outward, just against rising resistance, so pulling produces visible give and the line can be fought.")]
		public float MaximumStretch = 2f;

		[Tooltip("World units per second the line pays out when the Slick is pulling flat out against a slack line. The rate falls away as the line tightens, so the first metre comes easily and the last barely comes at all.")]
		public float PullOutSpeed = 5f;

		[Tooltip("World units per second the line hauls the Slick back in while it is stretched and the Slick is not actively pulling outward. This is what makes it a tug of war: let up and you lose ground.")]
		public float RetractSpeed = 3.2f;

		[Tooltip("Outward pull the Slick has to accumulate against a taut line to snap it. Only counts while the line is stretched, and counts faster the tighter it is, so the way out is to drag it to full tension and keep driving. Tuned so a fully committed pull takes a couple of seconds - the accrual is roughly the Slick's speed per second at full tension, and at the old value of 6 a taut line parted in under one.")]
		public float StruggleToBreak = 16f;

		[Tooltip("Hard cap on how long the line can hold, whatever the Slick does. A safety net against a Slick that stops steering entirely, not a designed escape route - which is why it is several times longer than pulling free takes.")]
		public float MaximumLeashSeconds = 8f;

		[Tooltip("Speed multiplier applied while caught, before the stretch resistance on top. Mild - the tether does the holding, this only makes thrashing against the line feel heavy.")]
		[Range(0.2f, 1f)] public float LeashSpeedMultiplier = 0.7f;

		[Header("Look")]
		public Color LineColor = new Color(1f, 0.62f, 0.25f, 0.9f);

		[Tooltip("Thickness of the drawn line in world units. The arena camera shows about seventy world units across a 900px view, so 0.13 came out a 1.6px hairline - thin enough that the sag and the strain thickening, which are the whole visual story of the leash, were both invisible at gameplay zoom.")]
		public float LineThickness = 0.22f;

		[Tooltip("Diameter of the ping ring drawn on a caught Slick. Has to clear the Slick's own 1.65-unit disc by a good margin: matched to it, the ping read as an outline on the character rather than as a marker calling it out.")]
		public float PingDiameter = 2.9f;

		/// <summary>The Hunter that staked this trap. Its role colour is what the ping wears.</summary>
		public SlicklinePlayer Owner { get; private set; }

		/// <summary>True once ArmDelay has passed and before anything has been caught.</summary>
		public bool IsArmed => !IsLeashing && Time.time >= _armedAt;

		/// <summary>True while a Slick is held on the line.</summary>
		public bool IsLeashing => _caught != null;

		/// <summary>
		/// True while the stake is sitting under oil and therefore drawn at zero alpha.
		/// Once triggered the trap is visible whatever it is standing in.
		/// </summary>
		public bool IsHiddenInOil { get; private set; }

		/// <summary>0-1 progress towards snapping the line. Read by the self-test and the strain visuals.</summary>
		public float Struggle01 => Mathf.Clamp01(_struggle / Mathf.Max(0.01f, StruggleToBreak));

		/// <summary>
		/// 0 while the line is slack, 1 when it is drawn out to its full stretch. The Slick's read on how
		/// hard it is pulling and the Hunter's read on how close the line is to parting.
		/// </summary>
		public float Tension01 { get; private set; }

		/// <summary>Furthest the Slick can currently get from the stake, line fully taut.</summary>
		public float MaximumReach => LeashRadius + MaximumStretch;

		public float SecondsLeashed { get; private set; }

		/// <summary>The ability that staked this trap, so the trap can report in when it is gone.</summary>
		private HunterDragline _ownerAbility;

		private SlicklinePlayer _caught;
		private TopDownController _caughtController;
		private Rigidbody2D _caughtBody;
		private SlowEffect _caughtSlow;
		private SlickConcealment _caughtConcealment;
		private float _armedAt;
		private float _struggle;
		private float _outwardEffort;
		private float _stretch;
		private const int LineSegmentCount = 4;

		private SpriteRenderer _plateRenderer;
		private SpriteRenderer _stakeRenderer;
		private SpriteRenderer _ringRenderer;
		private SpriteRenderer[] _lineSegments;
		private Transform _ping;

		/// <summary>
		/// Builds a trap at a position. Sprites are passed in rather than loaded here because
		/// AssetDatabase is editor-only - the scene builder hands them to the ability, which hands
		/// them here, and a null sprite falls back to a generated shape exactly like the walls do.
		/// </summary>
		public static DraglineTrap Place(SlicklinePlayer owner, Vector2 position,
			Sprite plateSprite, Sprite stakeSprite, HunterDragline ownerAbility = null)
		{
			GameObject go = new GameObject("DraglineTrap");
			go.transform.position = position;

			DraglineTrap trap = go.AddComponent<DraglineTrap>();
			trap.Owner = owner;
			trap._ownerAbility = ownerAbility;
			trap.BuildVisuals(plateSprite, stakeSprite);
			trap._armedAt = Time.time + trap.ArmDelay;

			// A short flare at placement, seen only by whoever is looking: it tells the Hunter the
			// stake went in, and it is gone long before it could mark the spot for the Slick.
			Color accent = owner != null ? owner.RoleColor : trap.LineColor;
			EffectRing.Spawn(position, 0.15f, 0.9f, 0.35f, new Color(accent.r, accent.g, accent.b, 0.7f), 0.4f);

			return trap;
		}

		private void Update()
		{
			RoundManager round = RoundManager.Instance;
			if (round == null || round.State != RoundState.Playing)
			{
				return;
			}

			if (_caught == null)
			{
				UpdateConcealment();
				LookForVictim(round);
			}
			else
			{
				UpdateLeash();
			}

			UpdateVisuals();
		}

		#region Trigger & leash

		/// <summary>
		/// The doc's stealth rule. Note this is a *world* state, not a per-player one: both players
		/// share one screen and one camera, so there is no way to hide the stake from the Slick and
		/// not from the Hunter. Hidden-in-oil is the closest honest reading - and it still cuts the
		/// right way, because the Slick is the one who decides where the oil goes.
		/// </summary>
		private void UpdateConcealment()
		{
			OilField field = OilField.Instance;
			IsHiddenInOil = field != null && field.IsOiled(transform.position);
		}

		private void LookForVictim(RoundManager round)
		{
			if (Time.time < _armedAt)
			{
				return;
			}

			float radiusSquared = TriggerRadius * TriggerRadius;

			for (int i = 0; i < round.PlayerCount; i++)
			{
				SlicklinePlayer player = round.GetPlayer(i);
				if (player == null || !player.IsAlive || player.Role != PlayerRole.Slick)
				{
					continue;
				}
				if (((Vector2)player.Position - (Vector2)transform.position).sqrMagnitude > radiusSquared)
				{
					continue;
				}

				Catch(player);
				return;
			}
		}

		private void Catch(SlicklinePlayer victim)
		{
			_caught = victim;
			_caughtController = victim.GetComponent<TopDownController>();
			_caughtBody = victim.GetComponent<Rigidbody2D>();
			_caughtSlow = victim.GetComponent<SlowEffect>();
			_caughtConcealment = victim.GetComponent<SlickConcealment>();
			_struggle = 0f;
			_stretch = 0f;
			_outwardEffort = 0f;
			Tension01 = 0f;
			SecondsLeashed = 0f;
			IsHiddenInOil = false;

			SpawnPing();

			EffectRing.Spawn(transform.position, 0.2f, LeashRadius * 1.4f, 0.4f,
				new Color(1f, 0.85f, 0.55f, 0.9f), 0.35f);
			SlicklineAudio.Play("dragline_hit", 0.85f);
			ArenaCamera.Shake(0.4f, 0.3f);
		}

		private void UpdateLeash()
		{
			if (!_caught.IsAlive)
			{
				Release(broken: false);
				return;
			}

			SecondsLeashed += Time.deltaTime;

			Vector2 stake = transform.position;
			Vector2 toVictim = (Vector2)_caught.Position - stake;
			float distance = toVictim.magnitude;
			Vector2 outward = distance > 0.001f ? toVictim / distance : Vector2.right;

			// Tension is maintained in FixedUpdate along with the line's length, since that is where the
			// payout is integrated. This method only reads it.

			// What the Slick is *trying* to do, not what it managed. A Slick pinned against a tether has
			// an achieved speed of nearly zero by definition, so reading Speed would measure the leash
			// rather than the effort against it.
			_outwardEffort = _caughtController != null
				? Mathf.Max(0f, Vector2.Dot(_caughtController.CurrentMovement, outward))
				: 0f;

			// Struggle only accrues against a line that is actually under tension, and accrues faster
			// the tighter it is. That is what makes the escape a tug rather than a wait: the Slick has to
			// drag the line out to full stretch and keep driving, and letting up loses the tension it
			// had built. Sitting inside the slack circle earns nothing at all.
			if (Tension01 > 0.01f && _outwardEffort > 0f)
			{
				_struggle += _outwardEffort * (0.3f + 0.7f * Tension01) * Time.deltaTime;
			}

			// The line pulls the accumulated strain back out of the Slick when it stops fighting, so a
			// half-hearted pull is worth nothing and the Slick cannot bank progress across several
			// unrelated lunges.
			if (_outwardEffort <= 0.01f)
			{
				_struggle = Mathf.Max(0f, _struggle - StruggleToBreak * 0.35f * Time.deltaTime);
			}

			// The clamp itself lives in this component's FixedUpdate. Doing it here did nothing at
			// all: the controller recomputes its move from the rigidbody's position every physics
			// step and calls MovePosition itself, so a MovePosition queued from Update is simply
			// overwritten. The self-test caught it - the leashed Slick reached 10.6 m of a 1.7 m
			// tether, which is to say the leash was decorative.

			// Heavier the tighter the line, so the resistance is felt as weight and not only as a wall.
			// Refreshed every frame with a short duration so it lapses on its own the moment the line
			// snaps, instead of needing an explicit clear that a death could skip.
			float drag = Mathf.Lerp(LeashSpeedMultiplier, LeashSpeedMultiplier * 0.7f, Tension01);
			_caughtSlow?.ApplySlow(drag, 0.25f);

			// A caught Slick is a found Slick. Without this the trap would ping a position the
			// Hunter still cannot see anything at, because the Slick is submerged in its own oil -
			// which is exactly the ground a trap gets placed on.
			_caughtConcealment?.Reveal(0.25f);

			if (_struggle >= StruggleToBreak || SecondsLeashed >= MaximumLeashSeconds)
			{
				Release(broken: true);
			}
		}

		/// <summary>
		/// The tether, applied on the physics clock because that is the only place a position
		/// written to a rigidbody survives.
		///
		/// This used to clamp hard to LeashRadius, and that single line is what made the whole trap feel
		/// wrong. Pinned at exactly the leash length, the Slick's outward movement produced *zero*
		/// displacement - pulling was physically indistinguishable from standing still, so there was
		/// nothing to tug against and the line read as a nail through the floor. The struggle counter was
		/// already there; it just had no physical expression.
		///
		/// Now the line gives. Past the slack radius the Slick keeps a shrinking fraction of the ground
		/// it tries to take, down to StretchResistance at full stretch, and only stops dead at
		/// MaximumReach. Let up and RetractSpeed hauls it back towards slack. The result is a rope: it
		/// stretches, it resists, it recoils, and it can be fought.
		///
		/// Assigning `Rigidbody2D.position` rather than calling MovePosition is deliberate: it takes
		/// effect immediately and overrides a move the controller has already queued this step,
		/// which is exactly the fight this has to win. It is a teleport, and teleports skip collision.
		/// Safe here only because it is always *inward*, towards a stake the Hunter was standing on, and
		/// never further than one frame of movement.
		/// </summary>
		private void FixedUpdate()
		{
			if (_caught == null || !_caught.IsAlive)
			{
				return;
			}

			// How much line is currently paid out, integrated as its own state rather than read back off
			// the Slick's position.
			//
			// Deriving it from position is what broke the first attempt at this: it computed an allowance
			// by multiplying the *current* stretch by a factor below one, which at fifty steps a second
			// decayed the line's length by about 83% every second. The Slick could never accumulate any
			// give at all - the harness measured a peak tension of 4% against a 3.2 m slack radius, which
			// is a rigid tether with extra arithmetic. A rope pays out and takes up over time, so the
			// length has to be integrated over time.
			//
			// The payout rate falls to nothing as the line tightens, so the first metre comes easily and
			// the last is barely winnable - which is the feel of leaning on a rope.
			float tension = MaximumStretch <= 0f ? 1f : Mathf.Clamp01(_stretch / MaximumStretch);
			if (_outwardEffort > 0.01f)
			{
				float pull = Mathf.Clamp01(_outwardEffort / 4f);
				_stretch += PullOutSpeed * pull * (1f - tension) * Time.fixedDeltaTime;
			}
			else
			{
				_stretch -= RetractSpeed * Time.fixedDeltaTime;
			}

			_stretch = Mathf.Clamp(_stretch, 0f, MaximumStretch);
			Tension01 = MaximumStretch <= 0f ? 1f : Mathf.Clamp01(_stretch / MaximumStretch);

			Vector2 stake = transform.position;
			Vector2 offset = (Vector2)_caught.transform.position - stake;
			float distance = offset.magnitude;

			if (distance < 0.001f)
			{
				return;
			}

			Vector2 outward = offset / distance;
			float allowed = LeashRadius + _stretch;

			if (distance <= allowed)
			{
				return;
			}

			Vector2 clamped = stake + outward * allowed;

			if (_caughtBody != null)
			{
				_caughtBody.position = clamped;
			}
			else
			{
				_caught.transform.position = new Vector3(clamped.x, clamped.y, _caught.transform.position.z);
			}
		}

		private void Release(bool broken)
		{
			if (broken && _caught != null)
			{
				// The snap: one ring off the stake and one off the Slick, so the line visibly parts
				// in the middle rather than simply disappearing.
				EffectRing.Spawn(transform.position, LeashRadius * 0.5f, 0.15f, 0.25f,
					new Color(1f, 0.9f, 0.7f, 0.85f), 0.5f);
				EffectRing.Spawn(_caught.Position, 0.2f, 1.4f, 0.3f,
					new Color(1f, 1f, 1f, 0.6f), 0.4f);
				ArenaCamera.Shake(0.3f, 0.25f);
			}

			_caught = null;
			_caughtController = null;
			_caughtBody = null;
			_caughtSlow = null;
			_caughtConcealment = null;
			Tension01 = 0f;

			// Reported before the object goes, not collected afterwards. Destroy only lands at the end of
			// the frame, so an ability that waited to notice a null reference would be told nothing - the
			// same trap the Oil Burner's bookkeeping fell into.
			_ownerAbility?.OnTrapRemoved(this);

			ClearPing();
			Destroy(gameObject);
		}

		#endregion

		#region Ping

		/// <summary>
		/// The trap's report back to its owner. It fires when the line catches, not when it breaks:
		/// a ping on the break would arrive exactly as the Slick leaves, which is the least useful
		/// moment for it. Tracking the Slick for as long as it is held means the Hunter gets a live
		/// position for the whole window it can actually act on.
		/// </summary>
		private void SpawnPing()
		{
			ClearPing();

			GameObject ping = new GameObject("DraglinePing");
			SpriteRenderer renderer = ping.AddComponent<SpriteRenderer>();
			renderer.sprite = SlicklineShapes.Ring(64, 0.20f);
			renderer.color = Owner != null ? Owner.RoleColor : LineColor;
			renderer.sortingOrder = 30;
			ping.transform.position = _caught.Position;

			_ping = ping.transform;
		}

		private void ClearPing()
		{
			if (_ping != null)
			{
				Destroy(_ping.gameObject);
				_ping = null;
			}
		}

		private void OnDestroy()
		{
			ClearPing();
		}

		#endregion

		#region Visuals

		private void BuildVisuals(Sprite plateSprite, Sprite stakeSprite)
		{
			// A plate set into the floor. Sorted below the props and above the grates, so the trap
			// looks like part of the ground rather than an object dropped on it.
			GameObject plate = new GameObject("Plate");
			plate.transform.SetParent(transform, false);
			plate.transform.localScale = Vector3.one * (plateSprite != null ? 0.85f : TriggerRadius * 2f);
			_plateRenderer = plate.AddComponent<SpriteRenderer>();
			_plateRenderer.sprite = plateSprite != null ? plateSprite : SlicklineShapes.Disc();
			_plateRenderer.sortingOrder = -97;

			GameObject stake = new GameObject("Stake");
			stake.transform.SetParent(transform, false);
			stake.transform.localScale = Vector3.one * (stakeSprite != null ? 0.42f : 0.3f);
			_stakeRenderer = stake.AddComponent<SpriteRenderer>();
			_stakeRenderer.sprite = stakeSprite != null ? stakeSprite : SlicklineShapes.Square();
			_stakeRenderer.sortingOrder = 1;

			// The trigger circle, drawn thin. It is the one piece of information the Hunter needs
			// back from a trap it can no longer see the point of: how wide the thing actually is.
			GameObject ring = new GameObject("TriggerRing");
			ring.transform.SetParent(transform, false);
			ring.transform.localScale = Vector3.one * (TriggerRadius * 2f);
			_ringRenderer = ring.AddComponent<SpriteRenderer>();
			_ringRenderer.sprite = SlicklineShapes.Ring(64, 0.07f);
			_ringRenderer.sortingOrder = -96;

			// The line is drawn as a short chain of stretched squares rather than one, so it can sag.
			// A single quad can only ever be a straight bar, which is a large part of why the old leash
			// looked like a rigid rod - it was one, visually as well as mechanically. Four segments along
			// a quadratic curve is enough to read as rope at this zoom.
			//
			// Squares rather than a LineRenderer: a LineRenderer needs a material, and Shader.Find in a
			// built player is exactly the kind of thing that survives the editor and comes out magenta in
			// the build.
			_lineSegments = new SpriteRenderer[LineSegmentCount];
			for (int i = 0; i < LineSegmentCount; i++)
			{
				GameObject segment = new GameObject("Line" + i);
				segment.transform.SetParent(transform, false);
				SpriteRenderer renderer = segment.AddComponent<SpriteRenderer>();
				renderer.sprite = SlicklineShapes.Square();
				renderer.color = LineColor;
				renderer.sortingOrder = 4;
				renderer.enabled = false;
				_lineSegments[i] = renderer;
			}
		}

		private void UpdateVisuals()
		{
			Color accent = Owner != null ? Owner.RoleColor : LineColor;

			if (IsLeashing)
			{
				DrawLine(accent);
				UpdatePing(accent);
				SetBodyAlpha(1f, accent);
				return;
			}

			for (int i = 0; i < _lineSegments.Length; i++)
			{
				_lineSegments[i].enabled = false;
			}

			// Hidden means hidden: alpha 0 rather than a disabled renderer, so the trap keeps
			// updating and can still catch something it can't be seen doing.
			if (IsHiddenInOil)
			{
				SetBodyAlpha(0f, accent);
				return;
			}

			// Armed and visible: a slow breathe on the ring so a staked trap doesn't read as scenery.
			float pulse = 0.55f + Mathf.Abs(Mathf.Sin(Time.time * 2.2f)) * 0.3f;
			SetBodyAlpha(pulse, accent);
		}

		private void SetBodyAlpha(float alpha, Color accent)
		{
			// The plate stays cool and dark - it is set into the floor. Only the stake and the ring
			// carry the owner's colour, which is what makes a trap findable without labelling it.
			_plateRenderer.color = new Color(0.24f, 0.27f, 0.33f, alpha);
			_stakeRenderer.color = new Color(accent.r, accent.g, accent.b, alpha);
			_ringRenderer.color = new Color(accent.r, accent.g, accent.b, alpha * 0.75f);
		}

		/// <summary>
		/// Draws the line as a curve that sags when there is slack and straightens as it comes under
		/// tension. The sag is the visual half of the user-facing complaint that the line was "so tight":
		/// a rope hanging between two points does not draw a perfect straight bar, and one that did read
		/// as a solid rod no matter what the Slick was doing.
		///
		/// The bulge is perpendicular to the line and proportional to how much slack is left, so at full
		/// stretch the curve flattens into the straight, thin, strained line it should be.
		/// </summary>
		private void DrawLine(Color accent)
		{
			Vector2 stake = transform.position;
			Vector2 toVictim = (Vector2)_caught.Position - stake;
			float span = toVictim.magnitude;
			if (span < 0.001f)
			{
				return;
			}

			Vector2 direction = toVictim / span;
			Vector2 perpendicular = new Vector2(-direction.y, direction.x);

			// How much rope is not currently being used. At the slack radius the whole stretch band is
			// spare and the line hangs; at full stretch there is nothing left to hang.
			float slack = Mathf.Clamp01(1f - Tension01);
			float sag = slack * Mathf.Min(MaximumStretch * 0.45f, span * 0.22f);

			// A slow sway on the hanging line, so a slack rope is not a static arc.
			sag *= 0.85f + 0.15f * Mathf.Sin(Time.time * 3.1f);

			// Thickens and brightens as the strain builds, so the last moments before it parts look it.
			float strain = 1f + Struggle01 * 0.9f;
			// Warms towards white as it comes under tension, so a line about to part is the brightest
			// thing on the floor. Near-opaque even when slack: it is drawn across the Slick's own oil,
			// which is nearly black, and a translucent rope there simply vanishes.
			Color strained = Color.Lerp(accent, new Color(1f, 0.95f, 0.85f), Tension01 * 0.6f);
			Color color = new Color(strained.r, strained.g, strained.b, 0.88f + 0.12f * Tension01);

			Vector2 previous = Vector2.zero;
			for (int i = 0; i < _lineSegments.Length; i++)
			{
				float t = (i + 1f) / _lineSegments.Length;
				// Quadratic bulge: zero at both ends, widest in the middle.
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
				renderer.transform.localScale = new Vector3(length, LineThickness * strain, 1f);

				previous = current;
			}
		}

		private void UpdatePing(Color accent)
		{
			if (_ping == null)
			{
				return;
			}

			_ping.position = _caught.Position;

			// Same sweep pulse as the Motion Sensor's ping, on purpose: both are the Hunter being
			// told where the Slick is, and they should read as one piece of vocabulary.
			float pulse = 0.9f + 0.3f * Mathf.Sin(Time.time * 12f);
			_ping.localScale = Vector3.one * (PingDiameter * pulse);
		}

		#endregion

		private void OnDrawGizmosSelected()
		{
			Gizmos.color = new Color(1f, 0.62f, 0.25f, 0.7f);
			Gizmos.DrawWireSphere(transform.position, TriggerRadius);
			Gizmos.color = new Color(1f, 0.62f, 0.25f, 0.35f);
			Gizmos.DrawWireSphere(transform.position, LeashRadius);
			Gizmos.color = new Color(1f, 0.4f, 0.2f, 0.25f);
			Gizmos.DrawWireSphere(transform.position, MaximumReach);
		}
	}
}
