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
				// A refill is the Hunter's reward for leaving the fight, so it lands with something
				// louder than a ring: shells thrown out of the truck and a short zoom step.
				ImpactBurst.Spawn(transform.position, Vector2.zero, 14, Radius * 1.6f, 0.16f,
					new Color(0.8f, 1f, 0.65f, 0.9f), 0.6f);
				ArenaCamera.Punch(0.25f);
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

			// The zone also breathes while a refill is running and dims flat while the truck is on
			// its cooldown, so a Hunter can tell "working" from "come back later" without the HUD.
			float scale = 1f;
			if (Progress > 0f)
			{
				float pulse = Mathf.Sin(Time.time * Mathf.Lerp(4f, 11f, Progress));
				scale = 1f + pulse * 0.04f;
				color.a *= 0.85f + Mathf.Abs(pulse) * 0.15f;
			}
			else if (Time.time < _readyAgainAt)
			{
				color.a *= 0.45f;
			}

			_zoneRenderer.color = color;
			_zoneRenderer.transform.localScale = Vector3.one * (Radius * 2f * scale);
		}

		private void OnDrawGizmosSelected()
		{
			Gizmos.color = new Color(0.6f, 0.9f, 0.5f, 0.6f);
			Gizmos.DrawWireSphere(transform.position, Radius);
		}
	}
}
