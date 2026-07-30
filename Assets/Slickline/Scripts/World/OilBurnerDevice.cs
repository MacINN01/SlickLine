using UnityEngine;

namespace Slickline
{
	/// <summary>
	/// A lit oil burner, staked to the ground and left behind.
	///
	/// Rules, from DESIGN.md - the weapons section says a Hunter's tank is "refilled at the truck or
	/// at oil burners", and the ability table asks for "a small temporary safe zone". Both of those
	/// describe a *placed object*, not a one-off blast, which is what this replaces: the burner is a
	/// forward truck the Hunter carries in and plants, and everything it does it does while standing
	/// there on its own.
	///
	/// - it burns the oil inside its radius continuously, so the Slick can keep painting into the
	///   circle and the circle keeps eating it. Cells go back to Dry rather than Scorched: sterilising
	///   the ground is the Beacon's job and it is permanent, while this is the temporary version.
	/// - it refills any Hunter's weapon that stands in it, on the same stand-still timer the truck
	///   uses. It does *not* hand out fresh burners - a burner that restocks burners is a loop, and
	///   restocking is the one thing the truck still has that this does not.
	/// - it burns out. Lifetime is the whole cost of the thing: the safe zone is only as good as the
	///   ninety seconds it lasts, and the last stretch is telegraphed so nobody is standing in a
	///   circle that quietly stopped being one.
	/// - the Slick can put it out by standing in it, and burns the entire time it does. One rule, two
	///   halves: the fire hurts whatever is in it, and being in it is the only way to smother it. That
	///   makes killing a burner a priced decision rather than a free chore, and it prices itself -
	///   the circle is dry, so SlickRegen cannot heal through the smother.
	///
	/// One radius does both jobs on purpose. Two - a wide burn and a tight resupply - needs two rings
	/// drawn on the floor to be honest about it, and the floor already carries oil, grates and beacon
	/// zones. The circle it keeps dry is the circle it refuels in.
	///
	/// Presence is a distance check, matching Beacon, AmmoTruck and DraglineTrap: no trigger collider
	/// means no missed OnTriggerExit leaving a Hunter credited to a burner that already burnt out.
	/// </summary>
	public class OilBurnerDevice : MonoBehaviour
	{
		[Header("Burn & resupply")]
		[Tooltip("Radius of the safe circle, in world units. Also the radius a Hunter has to stand inside to resupply.")]
		public float Radius = 3.4f;

		[Tooltip("Seconds between burn passes. The field skips cells that are already dry, so this is a handful of array reads most of the time and only costs work when the Slick has actually painted into the circle.")]
		public float BurnInterval = 0.15f;

		[Tooltip("How far the burn edge is allowed to fall short of Radius, as a fraction. Each pass picks a slightly different reach, which leaves the rim ragged instead of stamped. The inner part of the circle is cleared by every pass and so is always dry.")]
		[Range(0f, 0.3f)] public float EdgeRaggedness = 0.09f;

		[Tooltip("Seconds a Hunter must stand inside to get a refill. Shorter than the truck's - the truck is safe and this is wherever the fight is.")]
		public float RefillTime = 2f;

		[Tooltip("Seconds before the same burner will refill again.")]
		public float CooldownAfterRefill = 4f;

		[Header("Fire vs the Slick")]
		[Tooltip("Damage per second dealt to a Slick standing inside the radius. Hunters are deliberately NOT burned: this is their own equipment, and they have to stand in it to resupply.")]
		public float SlickDamagePerSecond = 9f;

		[Tooltip("Seconds between burn ticks. Applied as discrete hits rather than continuously so the engine's damage flicker reads as burning instead of strobing every frame.")]
		public float DamageInterval = 0.4f;

		[Tooltip("Seconds a Slick has to stay inside before the fire catches. Running through the edge of the circle is free; standing in it is not. Without this a Slick clipping the rim took a full tick instantly, which made the burner a free chip-damage aura.")]
		public float DamageGrace = 0.25f;

		[Header("Smothering")]
		[Tooltip("How much punishment the burner takes before it goes out. Paired with SmotherPerSecond this is the seconds of committed contact it costs the Slick to kill one.")]
		public float MaximumIntegrity = 100f;

		[Tooltip("Integrity lost per second while a Slick is inside the radius. At 25 a kill costs four seconds of standing in the fire, which at SlickDamagePerSecond is a bit over a third of the Slick's health.")]
		public float SmotherPerSecond = 25f;

		[Tooltip("Integrity recovered per second once the Slick leaves. Without this the Slick could chip a burner down in four separate one-second visits and heal in oil between each, which costs it nothing - the recovery is what forces the trade to be taken in one go.")]
		public float IntegrityRegenPerSecond = 15f;

		[Tooltip("Seconds after the last contact before integrity starts coming back.")]
		public float IntegrityRegenDelay = 2f;

		[Header("Life")]
		[Tooltip("Seconds the burner stays lit before it burns out. Set by the ability that placed it.")]
		public float Lifetime = 90f;

		[Tooltip("Seconds of guttering warning before it dies. The flame drops and the ring thins, so a Hunter about to lean on the circle can see it is nearly gone.")]
		public float WarningSeconds = 15f;

		[Header("Look")]
		public Color FlameColor = new Color(1f, 0.66f, 0.24f, 1f);

		[Tooltip("Tint on the barrel art. Lightened well past the pack's own rust so the drum reads at the arena's zoom - at 0.62,0.34,0.26 it was a dark speck against burnt ground.")]
		public Color BodyColor = new Color(0.95f, 0.55f, 0.4f);

		[Tooltip("Scale applied to the barrel art. The pack is 16 pixels per unit, so a drum is about one unit at 1. Sized to read as a waist-high drum next to a 1.65-unit character.")]
		public float BodyScale = 1.75f;

		/// <summary>The Hunter that planted this one. Its role colour edges the zone.</summary>
		public SlicklinePlayer Owner { get; private set; }

		/// <summary>Seconds of burn left. Zero once it has gone out.</summary>
		public float SecondsRemaining { get; private set; }

		/// <summary>True in the final <see cref="WarningSeconds"/> - the flame is guttering.</summary>
		public bool IsGuttering => SecondsRemaining <= WarningSeconds;

		/// <summary>Oil cells this burner has eaten since it was lit. Read by the self-test.</summary>
		public int OilCellsBurned { get; private set; }

		/// <summary>Weapon refills this burner has handed out. Read by the self-test.</summary>
		public int RefillsGiven { get; private set; }

		/// <summary>0-1 progress of the Hunter currently resupplying, for the HUD prompt.</summary>
		public float RefillProgress { get; private set; }

		public SlicklinePlayer CurrentUser { get; private set; }

		/// <summary>Punishment left before the fire is smothered. Starts at <see cref="MaximumIntegrity"/>.</summary>
		public float Integrity { get; private set; }

		/// <summary>1 when untouched, 0 the moment it is smothered out. Drives the damaged look.</summary>
		public float Integrity01 => MaximumIntegrity <= 0f ? 1f : Mathf.Clamp01(Integrity / MaximumIntegrity);

		/// <summary>True while a Slick is standing in the fire putting it out.</summary>
		public bool IsBeingSmothered { get; private set; }

		/// <summary>True when a Slick put this one out rather than it burning down. Read by the self-test.</summary>
		public bool WasSmothered { get; private set; }

		/// <summary>Total damage this burner has done to Slicks. Read by the self-test.</summary>
		public float SlickDamageDealt { get; private set; }

		private SpriteRenderer _ringRenderer;
		private SpriteRenderer _bodyRenderer;
		private SpriteRenderer _flameRenderer;
		private SpriteRenderer _flameCoreRenderer;
		private SpriteRenderer _glowRenderer;
		private SpriteRenderer _hearthRenderer;
		private float _nextBurnAt;
		private float _readyAgainAt;
		private float _nextEmberAt;
		private float _nextDamageAt;
		private float _integrityRegenAt;
		private float _lastSmotherEffectAt;
		private float _slickInsideSince = -1f;
		private float _fireStrength = 1f;
		private readonly System.Collections.Generic.List<SlicklinePlayer> _insideBuffer =
			new System.Collections.Generic.List<SlicklinePlayer>(4);

		/// <summary>
		/// The ability that placed this burner, so the burner can hand its totals back when it dies.
		/// Null for one placed directly, which is what the self-test does when it wants a burner nothing
		/// owns.
		/// </summary>
		private HunterOilBurner _ownerAbility;

		/// <summary>
		/// Lights a burner at a position. The barrel sprite is passed in rather than loaded here
		/// because AssetDatabase is editor-only - the scene builder hands it to the ability, which
		/// hands it here, and a null sprite falls back to a generated shape exactly like the walls do.
		/// </summary>
		public static OilBurnerDevice Place(SlicklinePlayer owner, Vector2 position, Sprite barrelSprite,
			float lifetime, HunterOilBurner ownerAbility = null)
		{
			GameObject go = new GameObject("OilBurner");
			go.transform.position = position;

			OilBurnerDevice burner = go.AddComponent<OilBurnerDevice>();
			burner.Owner = owner;
			burner._ownerAbility = ownerAbility;
			burner.Lifetime = lifetime;
			burner.SecondsRemaining = lifetime;
			burner.Integrity = burner.MaximumIntegrity;
			burner.BuildVisuals(barrelSprite);

			// Ignition: one fast ring out to the edge of what it will keep clear, so the circle is
			// legible from the moment it lights rather than having to be inferred from the flame.
			EffectRing.Spawn(position, 0.3f, burner.Radius, 0.45f,
				new Color(1f, 0.72f, 0.3f, 0.9f), 0.3f, 9);
			SlicklineAudio.Play("burner", 0.85f);
			ArenaCamera.Shake(0.25f, 0.2f);

			// The first pass runs immediately - a burner planted in a slick should be standing in a
			// dry circle on the next frame, not a sixth of a second later.
			burner.BurnNow();

			return burner;
		}

		private void Update()
		{
			RoundManager round = RoundManager.Instance;
			if (round == null || round.State != RoundState.Playing)
			{
				return;
			}

			SecondsRemaining = Mathf.Max(0f, SecondsRemaining - Time.deltaTime);

			if (SecondsRemaining <= 0f)
			{
				Extinguish(smothered: false);
				return;
			}

			if (Time.time >= _nextBurnAt)
			{
				BurnNow();
			}

			// Before the resupply, so a burner that is going out this frame does not also hand a
			// Hunter a refill on its way down.
			UpdateSlickContest(round);
			if (Integrity <= 0f)
			{
				Extinguish(smothered: true);
				return;
			}

			UpdateResupply(round);
			UpdateVisuals();

			// The flame is a loop kept alive frame by frame rather than a clip started once, so it
			// stops on its own when the burner is destroyed and cannot outlive the object.
			SlicklineAudio.MaintainLoop("burner_loop", IsGuttering ? 0.12f : 0.22f);
		}

		#region Burning

		private void BurnNow()
		{
			_nextBurnAt = Time.time + BurnInterval;

			OilField field = OilField.Instance;
			if (field == null)
			{
				return;
			}

			// Each pass reaches a slightly different distance, so the boundary between wet and burnt
			// ends up uneven instead of a drawn circle. Only ever *short* of Radius: reaching past it
			// would clear ground the ring on the floor does not promise.
			float reach = Radius * (1f - Random.value * EdgeRaggedness);
			OilCellsBurned += field.RemoveOil(transform.position, reach);
		}

		#endregion

		#region Fire vs the Slick

		/// <summary>
		/// The one rule that makes a burner killable and dangerous at the same time: a Slick inside the
		/// radius is burning, and while it burns it is also smothering the fire.
		///
		/// Both halves are deliberately tied to plain presence rather than to an ability. A "destroy the
		/// burner" button would be a chore with a cooldown; standing in it is a decision the Slick makes
		/// continuously and can abandon halfway. It prices itself, too - the circle is dry by definition,
		/// so <see cref="SlickRegen"/> is switched off for exactly as long as the Slick is paying.
		///
		/// Hunters in the radius are untouched. It is their equipment, they have to stand in it to
		/// resupply, and a burner that punished its owner for using it would never be planted.
		/// </summary>
		private void UpdateSlickContest(RoundManager round)
		{
			float radiusSquared = Radius * Radius;
			Vector2 center = transform.position;

			// Gathered before anything is decided, because the entry timestamp has to be set *before*
			// it is compared against. The first version set it after this loop, so on the frame a Slick
			// arrived the comparison ran against the sentinel -1 and read as "the grace expired ages
			// ago" - the fire always caught instantly and the grace did nothing at all. The self-test
			// measured it: 4 damage taken from a 0.13 s brush through a 0.25 s grace.
			_insideBuffer.Clear();
			for (int i = 0; i < round.PlayerCount; i++)
			{
				SlicklinePlayer player = round.GetPlayer(i);
				if (player == null || !player.IsAlive || player.Role != PlayerRole.Slick)
				{
					continue;
				}
				if ((player.Position - center).sqrMagnitude > radiusSquared)
				{
					continue;
				}

				_insideBuffer.Add(player);
			}

			IsBeingSmothered = _insideBuffer.Count > 0;

			if (!IsBeingSmothered)
			{
				_slickInsideSince = -1f;

				if (Time.time >= _integrityRegenAt && Integrity < MaximumIntegrity)
				{
					Integrity = Mathf.Min(MaximumIntegrity,
						Integrity + IntegrityRegenPerSecond * Time.deltaTime);
				}
				return;
			}

			// Start of an entry: the fire needs a moment to catch, so brushing the rim while running
			// past costs nothing and standing in it costs everything. Without this a Slick clipping the
			// edge took a full tick instantly, which made a burner a free chip-damage aura.
			if (_slickInsideSince < 0f)
			{
				_slickInsideSince = Time.time;
				// One whoosh as the fire catches, not one per tick. A sting every 0.4 s for the four
				// seconds a smother takes is a machine gun, and the flame loop is already carrying the
				// fact that something is burning.
				SlicklineAudio.Play("burner", 0.4f, 1.3f);
			}

			// The damage tick is gated once, here, rather than inside the per-Slick call. Gating it
			// per-Slick meant the first one through the loop consumed the tick and every other Slick
			// standing in the same fire took nothing - invisible with the demo's single Slick, and
			// directly at odds with the smother rate below, which does scale with the count.
			if (Time.time >= _nextDamageAt && Time.time >= _slickInsideSince + DamageGrace)
			{
				_nextDamageAt = Time.time + DamageInterval;
				for (int i = 0; i < _insideBuffer.Count; i++)
				{
					Burn(_insideBuffer[i], center);
				}
			}

			// Nothing can hide inside a fire. Refreshed with a short duration every frame so it lapses
			// on its own the moment the Slick leaves, the same way the Dragline's reveal does.
			for (int i = 0; i < _insideBuffer.Count; i++)
			{
				_insideBuffer[i].GetComponent<SlickConcealment>()?.Reveal(0.25f);
			}

			// Scales with how many are on it, so a second Slick is worth bringing in a mode that
			// ever has one. With the demo's single Slick this is just SmotherPerSecond.
			Integrity -= SmotherPerSecond * _insideBuffer.Count * Time.deltaTime;
			_integrityRegenAt = Time.time + IntegrityRegenDelay;
			SmotherFeedback();
		}

		/// <summary>
		/// Burn damage, applied in discrete ticks. Calling Health.Damage every frame with a fraction of
		/// a hitpoint would be arithmetically identical and look terrible - the engine runs its damage
		/// flicker per call, so a per-frame burn strobes the sprite. A tick every 0.4 s reads as being
		/// on fire and still lands five times in the two seconds it takes to smother anything.
		///
		/// Zero invulnerability window on purpose: a burn is not a hit to be traded, it is a place the
		/// Slick chose to stand, and an i-frame here would let it stand there for free.
		/// </summary>
		private void Burn(SlicklinePlayer slick, Vector2 center)
		{
			if (SlickDamagePerSecond <= 0f || slick.Health == null)
			{
				return;
			}

			// Scaled by how much fuel is left. A guttering burner looks nearly dead and used to hit
			// exactly as hard as a fresh one, which is the same class of lie as a glow drawn wider than
			// the ground it clears - the warning has to mean something to both players. _fireStrength is
			// set from the same value the visual pass uses, so the number and the picture cannot disagree.
			float amount = SlickDamagePerSecond * DamageInterval * Mathf.Max(0.15f, _fireStrength);
			Vector2 away = (Vector2)slick.Position - center;
			Vector2 direction = away.sqrMagnitude > 0.0001f ? away.normalized : Vector2.up;

			slick.Health.Damage(amount, gameObject, 0.1f, 0f, direction);
			SlickDamageDealt += amount;

			// A hot flare on the Slick itself, so the damage is attributed to the fire rather than
			// looking like it walked into something invisible.
			EffectRing.Spawn(slick.Position, 0.25f, 1.5f, 0.28f,
				new Color(1f, 0.6f, 0.25f, 0.75f), 0.4f, 11);
		}

		/// <summary>
		/// The fire being beaten down: dark rings collapsing inward, the opposite direction to every
		/// ring the burner throws when it is winning. Rate-limited independently of the damage tick so
		/// the two do not have to share a cadence.
		/// </summary>
		private void SmotherFeedback()
		{
			if (Time.time < _lastSmotherEffectAt + 0.12f)
			{
				return;
			}

			_lastSmotherEffectAt = Time.time;
			EffectRing.Spawn(transform.position, Radius * 0.55f, 0.2f, 0.3f,
				new Color(0.16f, 0.13f, 0.2f, 0.6f), 0.5f, 10);
		}

		#endregion

		#region Resupply

		/// <summary>
		/// The truck's rule, deliberately unchanged: leaving resets the timer, no partial credit. It
		/// is the same contract in a worse place, which is the whole trade the gadget offers.
		/// </summary>
		private void UpdateResupply(RoundManager round)
		{
			// A fire being beaten out is not also servicing a tank. This is what makes defending a burner
			// urgent rather than optional: the Slick standing in it does not just start a four-second
			// clock, it switches the resupply off for as long as it stands there.
			if (IsBeingSmothered)
			{
				RefillProgress = 0f;
				return;
			}

			SlicklinePlayer hunter = FindHunterInRange(round);

			if (hunter != CurrentUser)
			{
				RefillProgress = 0f;
				CurrentUser = hunter;
			}

			if (CurrentUser == null || Time.time < _readyAgainAt)
			{
				return;
			}

			HunterWeapon weapon = CurrentUser.GetComponent<HunterWeapon>();
			if (weapon == null || !weapon.NeedsAmmo())
			{
				RefillProgress = 0f;
				return;
			}

			RefillProgress += Time.deltaTime / Mathf.Max(0.01f, RefillTime);
			if (RefillProgress < 1f)
			{
				return;
			}

			weapon.RefillAllAmmo();
			RefillsGiven++;
			RefillProgress = 0f;
			_readyAgainAt = Time.time + CooldownAfterRefill;
			EffectRing.Spawn(transform.position, Radius * 0.25f, Radius, 0.4f,
				new Color(1f, 0.8f, 0.4f, 0.5f), 0.25f, 9);
			SlicklineAudio.Play("refill", 0.7f);
		}

		private SlicklinePlayer FindHunterInRange(RoundManager round)
		{
			Vector2 center = transform.position;
			float radiusSquared = Radius * Radius;

			// Any Hunter, not only the one that planted it. DESIGN.md's resupply line is about the
			// team's tanks, and a burner that only served its owner would be a worse truck for the
			// one player who already knows where it is.
			for (int i = 0; i < round.PlayerCount; i++)
			{
				SlicklinePlayer player = round.GetPlayer(i);
				if (player == null || !player.IsAlive || player.Role != PlayerRole.Hunter)
				{
					continue;
				}
				if ((player.Position - center).sqrMagnitude <= radiusSquared)
				{
					return player;
				}
			}

			return null;
		}

		#endregion

		#region Burnout

		/// <summary>
		/// Puts the burner out, either way it can happen. The two read differently on purpose: running
		/// out of fuel is a slow pale collapse the Hunter was warned about, while being smothered is
		/// fast, dark and low - the Slick did that, and it should look like something was done to the
		/// burner rather than like a timer reached zero.
		///
		/// The burner reports its own totals to the ability here rather than leaving them to be collected.
		/// The ability used to pull them during its prune sweep, and that sweep only runs when something
		/// reads one of its properties - so by the time anyone asked, the destroyed device was already
		/// null and its counts were gone. The self-test caught it exactly: "device damage so far 12"
		/// while alive, "banked burn damage 0" a few seconds later. Pushing on death is the only ordering
		/// that does not depend on who happens to read what, and when.
		/// </summary>
		private void Extinguish(bool smothered)
		{
			WasSmothered = smothered;
			SecondsRemaining = 0f;
			_ownerAbility?.OnBurnerExtinguished(this);

			if (smothered)
			{
				EffectRing.Spawn(transform.position, Radius * 0.8f, 0.15f, 0.35f,
					new Color(0.2f, 0.16f, 0.24f, 0.85f), 0.55f, 11);
				EffectRing.Spawn(transform.position, 0.2f, Radius * 0.5f, 0.5f,
					new Color(0.5f, 0.5f, 0.55f, 0.4f), 0.3f, 10);
				SlicklineAudio.Play("burner", 0.5f, 0.42f);
				ArenaCamera.Shake(0.3f, 0.25f);
			}
			else
			{
				// Collapsing inward rather than expanding: every other ring in the game opens outward
				// and means something happened here. This one closing means the circle is gone.
				EffectRing.Spawn(transform.position, Radius, 0.2f, 0.5f,
					new Color(0.7f, 0.7f, 0.72f, 0.55f), 0.3f, 9);
				SlicklineAudio.Play("burner", 0.35f, 0.6f);
			}

			Destroy(gameObject);
		}

		#endregion

		#region Visuals

		private void BuildVisuals(Sprite barrelSprite)
		{
			// Deliberately NOT a filled zone disc under the ring. The first version stacked one at
			// Radius, a glow at 0.85 Radius and the flame on top, and three concentric discs of
			// different sizes read as a target reticle painted on the floor rather than as ground that
			// has been burnt - especially with two of them on screen. What sells "burnt" is the absence
			// of oil, which the field already draws for free; all this has to add is the light falling
			// on it and an edge.
			//
			// One soft pool, and it must stay INSIDE Radius. At 1.7x it spilled a dull brown wash well
			// past the ground the burner actually keeps dry, which both read as a mud crater and lied
			// about how big the safe circle was - the worst thing a gameplay visual can do. What says
			// "burnt" is the floor showing through where the oil is gone; the light only has to sit on
			// it. Not a Light2D: the runtime assembly does not reference URP, and the lamps that do are
			// placed by the scene builder in the editor.
			GameObject glow = new GameObject("Glow");
			glow.transform.SetParent(transform, false);
			glow.transform.localScale = Vector3.one * (Radius * 1.05f);
			_glowRenderer = glow.AddComponent<SpriteRenderer>();
			_glowRenderer.sprite = SlicklineShapes.Disc();
			_glowRenderer.sortingOrder = -20;

			// The rim, thin. It is the one thing the Hunter needs told: how far the dry ground reaches.
			// It also carries the resupply progress, the job the truck gives its zone disc.
			GameObject ring = new GameObject("BurnRing");
			ring.transform.SetParent(transform, false);
			ring.transform.localScale = Vector3.one * (Radius * 2f);
			_ringRenderer = ring.AddComponent<SpriteRenderer>();
			_ringRenderer.sprite = SlicklineShapes.Ring(64, 0.035f);
			_ringRenderer.sortingOrder = -19;

			// A tight hot pool right under the drum, so the barrel sits in its own light and does not
			// read as a speck dropped on a big flat circle.
			GameObject hearth = new GameObject("Hearth");
			hearth.transform.SetParent(transform, false);
			hearth.transform.localScale = Vector3.one * (Radius * 0.42f);
			_hearthRenderer = hearth.AddComponent<SpriteRenderer>();
			_hearthRenderer.sprite = SlicklineShapes.Disc();
			_hearthRenderer.sortingOrder = -18;

			GameObject body = new GameObject("Barrel");
			body.transform.SetParent(transform, false);
			body.transform.localScale = Vector3.one * (barrelSprite != null ? BodyScale : 0.8f);
			_bodyRenderer = body.AddComponent<SpriteRenderer>();
			_bodyRenderer.sprite = barrelSprite != null ? barrelSprite : SlicklineShapes.Square();
			_bodyRenderer.color = BodyColor;
			_bodyRenderer.sortingOrder = 1;

			// The flame sits above the drum's mouth. Pushed high enough to clear a Hunter standing on
			// the burner: at 0.42 the character's own sprite swallowed it completely, which hid the one
			// part of the object that says it is still lit.
			GameObject flame = new GameObject("Flame");
			flame.transform.SetParent(transform, false);
			flame.transform.localPosition = new Vector3(0f, 0.78f, 0f);
			_flameRenderer = flame.AddComponent<SpriteRenderer>();
			_flameRenderer.sprite = SlicklineShapes.Disc();
			_flameRenderer.color = FlameColor;
			_flameRenderer.sortingOrder = 12;

			// A near-white core inside the flame. The Hunter sprite is bright orange and stands directly
			// on the drum when resupplying, and an orange flame on an orange character is invisible by
			// colour even when it sorts above it - sorting was never the problem. White reads against
			// either player, so the burner still looks lit while someone is using it.
			GameObject core = new GameObject("FlameCore");
			core.transform.SetParent(flame.transform, false);
			_flameCoreRenderer = core.AddComponent<SpriteRenderer>();
			_flameCoreRenderer.sprite = SlicklineShapes.Disc();
			_flameCoreRenderer.sortingOrder = 13;
		}

		private void UpdateVisuals()
		{
			Color accent = Owner != null ? Owner.RoleColor : FlameColor;

			// Guttering fades everything towards nothing over the warning window, so the burner
			// visibly dies instead of vanishing at full brightness.
			float life = IsGuttering
				? Mathf.Clamp01(SecondsRemaining / Mathf.Max(0.01f, WarningSeconds))
				: 1f;

			// Being smothered dims the fire on the same scale that running out of fuel does, so one
			// number drives the whole look and the two causes are never fighting over the flame's size.
			// Squared, because linear integrity barely showed until the burner was nearly dead and the
			// Slick needs to see its work landing from the first second.
			float health = Integrity01 * Integrity01;
			float strength = life * Mathf.Lerp(0.25f, 1f, health);

			// Only the FUEL state is published to the damage path, not the combined strength.
			//
			// Scaling the burn by integrity as well seemed tidier and was a balance bug: the Slick's own
			// smothering weakened the fire punishing it, so the attack defended itself and each tick hurt
			// less than the last. The self-test priced it - killing a burner cost 17 of the Slick's 90 HP
			// instead of the ~36 this is tuned around, which makes a 90-second forward base nearly free
			// to delete. Guttering still has to mean something, so fuel scales damage; being beaten down
			// only changes how the fire looks, and the visuals below keep using both.
			_fireStrength = life;

			// Two sine terms at unrelated speeds so the flicker never settles into a visible beat, and
			// the rate climbs as the fire weakens - whether from fuel or from being beaten down. A dying
			// fire sputters rather than simply dimming, which is the difference between "nearly out" and
			// "someone turned the brightness down".
			float rate = Mathf.Lerp(34f, 11f, strength);
			float flicker = 0.82f + 0.12f * Mathf.Sin(Time.time * rate) + 0.06f * Mathf.Sin(Time.time * rate * 2.45f);

			_flameRenderer.transform.localScale = Vector3.one * (0.62f * flicker * (0.5f + 0.5f * strength));
			_flameRenderer.color = new Color(FlameColor.r, FlameColor.g, FlameColor.b * (0.7f + 0.3f * strength),
				(0.8f + 0.2f * flicker) * (0.35f + 0.65f * strength));

			// The white core shrinks faster than the flame around it, so a burner under attack loses its
			// hot centre first and reads as choking rather than just smaller.
			_flameCoreRenderer.transform.localScale = Vector3.one * (0.42f * Mathf.Lerp(0.35f, 1f, health));
			_flameCoreRenderer.color = new Color(1f, 0.95f, 0.82f,
				(0.55f + 0.25f * flicker) * Mathf.Lerp(0.15f, 1f, strength));

			// Kept faint on purpose. These are light falling on burnt floor, not a coloured floor decal -
			// at 0.075/0.17 the pair tinted the whole circle a flat brown and buried the floor tiling
			// that is doing the actual work of saying the oil is gone.
			_glowRenderer.color = new Color(1f, 0.55f, 0.24f, 0.045f * flicker * strength);
			_hearthRenderer.color = new Color(1f, 0.72f, 0.36f, 0.12f * flicker * strength);

			// The rim carries the owner's colour - the same way the Dragline's stake does, so a Hunter
			// can tell its own kit from a teammate's without a label - and it brightens as a refill
			// lands, which is the job the truck gives its zone disc. Under a smother it drags towards a
			// cold violet, the Slick's own colour: the ring is the Hunter's read on its own burner, and
			// it should be obvious at a glance that something is taking it away.
			float rim = (0.5f + 0.2f * flicker + 0.45f * RefillProgress) * life;
			Color rimColor = Color.Lerp(new Color(0.45f, 0.3f, 0.75f), accent, health);
			_ringRenderer.color = new Color(rimColor.r, rimColor.g, rimColor.b, Mathf.Clamp01(rim));

			_bodyRenderer.color = new Color(BodyColor.r, BodyColor.g, BodyColor.b, 0.55f + 0.45f * strength);

			// Embers, thinning out as it dies. Cheap - one small ring every fifth of a second.
			if (Time.time >= _nextEmberAt)
			{
				_nextEmberAt = Time.time + (strength < 0.5f ? 0.55f : 0.2f);
				float angle = Random.Range(0f, Mathf.PI * 2f);
				float distance = Random.Range(0.1f, Radius * 0.5f);
				Vector2 at = (Vector2)transform.position +
				             new Vector2(Mathf.Cos(angle), Mathf.Sin(angle)) * distance;
				EffectRing.Spawn(at, 0.05f, 0.28f, 0.3f,
					new Color(1f, 0.78f, 0.35f, 0.5f * strength), 1f, 9);
			}
		}

		#endregion

		private void OnDrawGizmosSelected()
		{
			Gizmos.color = new Color(1f, 0.6f, 0.25f, 0.7f);
			Gizmos.DrawWireSphere(transform.position, Radius);
		}
	}
}
