using UnityEngine;

namespace Slickline
{
	/// <summary>
	/// Static resupply point. A Hunter standing inside the radius for a couple of seconds refills
	/// every weapon it carries. Leaving resets the timer - no partial credit.
	///
	/// Same distance-check approach as the Beacon, for the same reason.
	/// </summary>
	public class AmmoTruck : MonoBehaviour
	{
		[Header("Resupply")]
		public float Radius = 2.5f;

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

			HunterWeapon weapon = CurrentUser.GetComponent<HunterWeapon>();
			if (weapon == null || !weapon.NeedsAmmo())
			{
				Progress = 0f;
				UpdateVisuals();
				return;
			}

			Progress += Time.deltaTime / Mathf.Max(0.01f, RefillTime);
			if (Progress >= 1f)
			{
				weapon.RefillAllAmmo();
				Progress = 0f;
				_readyAgainAt = Time.time + CooldownAfterRefill;
				EffectRing.Spawn(transform.position, Radius * 0.3f, Radius, 0.4f, ZoneColor);
			}

			UpdateVisuals();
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
				if ((player.Position - center).sqrMagnitude <= radiusSquared)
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
				artRenderer.sortingOrder = 2;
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
