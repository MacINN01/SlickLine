using MoreMountains.TopDownEngine;
using UnityEngine;

namespace Slickline
{
	/// <summary>
	/// Static resupply point. A Hunter standing inside the radius for a couple of seconds refills
	/// every weapon it carries and collects a full set of Oil Burners. Leaving resets the timer - no
	/// partial credit.
	///
	/// The burners are the reason to come back here rather than to a burner you already planted: a
	/// planted one refills tanks, but only the truck hands out more of them.
	///
	/// Same distance-check-plus-line-of-sight approach as the Beacon, for the same reasons.
	/// </summary>
	public class AmmoTruck : MonoBehaviour
	{
		[Header("Resupply")]
		public float Radius = 2.5f;

		[Tooltip("Layers that block presence. A Hunter behind one of these is not at the truck, whatever the distance says.")]
		public LayerMask BlockingLayers;

		[Tooltip("Seconds a Hunter must stay inside to get a refill.")]
		public float RefillTime = 2f;

		[Tooltip("Seconds before the same Hunter can refill again.")]
		public float CooldownAfterRefill = 3f;

		[Header("Look")]
		public Color BodyColor = new Color(0.55f, 0.6f, 0.42f);
		public Color ZoneColor = new Color(0.6f, 0.9f, 0.5f, 0.25f);

		[Tooltip("Art for the truck itself. When set, this replaces the two generated boxes below it.")]
		public Sprite BodySprite;

		[Tooltip("Scale applied to BodySprite. The art pack is 16 pixels per unit, so a van is about 2 units long at 1.")]
		public float BodyScale = 2.2f;

		/// <summary>0-1 progress of the Hunter currently resupplying. Drives the HUD prompt.</summary>
		public float Progress { get; private set; }

		public SlicklinePlayer CurrentUser { get; private set; }

		private SpriteRenderer _zoneRenderer;
		private float _readyAgainAt;

		private void Awake()
		{
			if (BlockingLayers == 0)
			{
				BlockingLayers = LayerManager.ObstaclesLayerMask;
			}
			BuildVisuals();
		}

		private void Update()
		{
			RoundManager round = RoundManager.Instance;
			if (round == null || round.State != RoundState.Playing)
			{
				return;
			}

			SlicklinePlayer hunter = FindHunterInRange(round);

			if (hunter == null || hunter != CurrentUser)
			{
				Progress = 0f;
				CurrentUser = hunter;
			}

			if (CurrentUser == null || Time.time < _readyAgainAt)
			{
				UpdateVisuals();
				return;
			}

			if (!NeedsResupply(CurrentUser))
			{
				Progress = 0f;
				UpdateVisuals();
				return;
			}

			Progress += Time.deltaTime / Mathf.Max(0.01f, RefillTime);
			if (Progress >= 1f)
			{
				GiveResupply(CurrentUser);
				Progress = 0f;
				_readyAgainAt = Time.time + CooldownAfterRefill;
				EffectRing.Spawn(transform.position, Radius * 0.3f, Radius, 0.4f, ZoneColor);
				SlicklineAudio.Play("refill", 0.7f);
				// A resupply is what the Hunter left the fight for; a small zoom step makes the
				// moment land instead of passing as a ring and a sound.
				ArenaCamera.Punch(0.25f);
			}

			UpdateVisuals();
		}

		/// <summary>
		/// What the truck can still do for this Hunter: top up the tank, or hand back spent gadget
		/// charges. Split out from the refill itself so the two stay in step - the timer must not start
		/// for a Hunter who has nothing to collect, and it must not refuse one who is only short of
		/// gadgets.
		/// </summary>
		private bool NeedsResupply(SlicklinePlayer hunter)
		{
			HunterWeapon weapon = hunter.GetComponent<HunterWeapon>();
			if (weapon != null && weapon.NeedsAmmo())
			{
				return true;
			}

			return SpentGadget(hunter) != null;
		}

		private void GiveResupply(SlicklinePlayer hunter)
		{
			hunter.GetComponent<HunterWeapon>()?.RefillAllAmmo();

			// Back to a full set in one visit, not one per trip: a gadget's real cost is its deployed cap
			// and how long each one lasts, and neither of those is anything the truck can shorten. Making
			// the Hunter walk back twice would only tax the trip.
			SpentGadget(hunter)?.RestockCharges(int.MaxValue);
		}

		/// <summary>
		/// The gadget this Hunter actually took, if it opts into truck resupply and is short of charges.
		/// Written against SlicklineAbility rather than naming a gadget type, so the Dragline and the Oil
		/// Burner are both served by one rule and a fourth gadget needs no change here at all - see
		/// SlicklineAbility.RestockableAtTruck for why the opt-in exists.
		///
		/// The enabled check matters just as much: HunterLoadout leaves the unchosen gadgets on the
		/// character and disables them rather than destroying them, so every Hunter carries all three
		/// components whether they picked them or not. Without it the truck would start a resupply timer
		/// for a Motion Sensor Hunter and quietly refill gadgets they cannot use.
		/// </summary>
		private SlicklineAbility SpentGadget(SlicklinePlayer hunter)
		{
			SlicklineAbility[] abilities = hunter.GetComponents<SlicklineAbility>();
			for (int i = 0; i < abilities.Length; i++)
			{
				SlicklineAbility ability = abilities[i];
				if (ability != null && ability.enabled && ability.RestockableAtTruck && ability.NeedsCharges)
				{
					return ability;
				}
			}

			return null;
		}

		private SlicklinePlayer FindHunterInRange(RoundManager round)
		{
			Vector2 center = transform.position;
			float radiusSquared = Radius * Radius;

			for (int i = 0; i < round.PlayerCount; i++)
			{
				SlicklinePlayer player = round.GetPlayer(i);
				if (player == null || !player.IsAlive || player.Role != PlayerRole.Hunter)
				{
					continue;
				}
				if ((player.Position - center).sqrMagnitude <= radiusSquared
				    && !LineOfSight.Blocked(center, player.Position, BlockingLayers))
				{
					return player;
				}
			}

			return null;
		}

		private void BuildVisuals()
		{
			GameObject zone = new GameObject("ResupplyZone");
			zone.transform.SetParent(transform, false);
			_zoneRenderer = zone.AddComponent<SpriteRenderer>();
			_zoneRenderer.sprite = SlicklineShapes.Disc();
			_zoneRenderer.color = ZoneColor;
			_zoneRenderer.sortingOrder = -20;
			zone.transform.localScale = Vector3.one * (Radius * 2f);

			if (BodySprite != null)
			{
				GameObject art = new GameObject("TruckArt");
				art.transform.SetParent(transform, false);
				art.transform.localScale = Vector3.one * BodyScale;
				SpriteRenderer artRenderer = art.AddComponent<SpriteRenderer>();
				artRenderer.sprite = BodySprite;
				// Tinted like the placeholder boxes are. The art is flat greyscale, so without
				// this the depot's centre block is the only pure white object on the map and reads
				// as unpainted rather than as the Hunter's station.
				artRenderer.color = BodyColor;
				artRenderer.sortingOrder = 2;

				// Same treatment the walls get: grounds the truck on the asphalt.
				DropShadow artShadow = art.AddComponent<DropShadow>();
				artShadow.WorldOffset = new Vector2(0.22f, -0.28f);
				artShadow.Alpha = 0.4f;
				artShadow.SortingOrder = 0;
				return;
			}

			// Placeholder truck, used when no art is assigned.
			GameObject body = new GameObject("TruckBody");
			body.transform.SetParent(transform, false);
			SpriteRenderer bodyRenderer = body.AddComponent<SpriteRenderer>();
			bodyRenderer.sprite = SlicklineShapes.Square();
			bodyRenderer.color = BodyColor;
			bodyRenderer.sortingOrder = 1;
			body.transform.localScale = new Vector3(3.2f, 1.8f, 1f);

			GameObject cab = new GameObject("TruckCab");
			cab.transform.SetParent(transform, false);
			SpriteRenderer cabRenderer = cab.AddComponent<SpriteRenderer>();
			cabRenderer.sprite = SlicklineShapes.Square();
			cabRenderer.color = BodyColor * 0.7f;
			cabRenderer.sortingOrder = 2;
			cab.transform.localPosition = new Vector3(1.3f, 0f, 0f);
			cab.transform.localScale = new Vector3(1f, 1.5f, 1f);
		}

		private void UpdateVisuals()
		{
			Color color = ZoneColor;
			// Brightens as the refill completes.
			color.a = ZoneColor.a * (0.6f + 0.8f * Progress);
			_zoneRenderer.color = color;
		}

		private void OnDrawGizmosSelected()
		{
			Gizmos.color = new Color(0.6f, 0.9f, 0.5f, 0.6f);
			Gizmos.DrawWireSphere(transform.position, Radius);
		}
	}
}
