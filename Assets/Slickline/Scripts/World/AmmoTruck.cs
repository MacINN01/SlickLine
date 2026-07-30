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
		[Tooltip("Multiplied into the steel plate the truck is drawn with, so it stays near white.")]
		public Color BodyTint = new Color(0.950f, 1.000f, 0.840f);

		public Color ZoneColor = new Color(0.6f, 0.9f, 0.5f, 0.22f);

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
			// A soft falloff rather than a flat disc: the resupply zone is a light the truck throws
			// on the floor, and a hard-edged circle reads as a decal instead.
			GameObject zone = new GameObject("ResupplyZone");
			zone.transform.SetParent(transform, false);
			_zoneRenderer = zone.AddComponent<SpriteRenderer>();
			_zoneRenderer.sprite = SlicklineTextures.Glow();
			_zoneRenderer.color = ZoneColor;
			_zoneRenderer.sortingOrder = -20;
			zone.transform.localScale = Vector3.one * (Radius * 2f);

			Vector2 bodySize = new Vector2(3.2f, 1.8f);

			// Ink contour and cast shadow, both flat on the ground under the truck.
			AddGroundQuad("TruckOutline", Vector2.zero,
				bodySize + Vector2.one * (SlicklinePalette.OutlineUnits * 2f),
				SlicklinePalette.Ink, SlicklinePalette.OutlineStrength, 1);

			AddGroundQuad("TruckShadow", new Vector2(0.34f, -0.40f),
				new Vector2(bodySize.x + 0.4f, bodySize.y),
				SlicklinePalette.ContactShadow, 0.45f, 0);

			// Trailer and cab as raised blocks, the same treatment the walls get, so the truck reads as
			// a vehicle standing on the floor rather than a rectangle painted on it. The cab is taller,
			// which is most of what makes it read as a cab at all.
			Transform trailer = TiltedBox.Build(transform, "TruckBody", Vector2.zero, bodySize, 1.5f,
				BodyTint, ArenaTilt.UprightSortingOrder);
			TiltedBox.AddHazardToTop(trailer, bodySize, 1.5f, Vector2.left,
				ArenaTilt.UprightSortingOrder);

			// Darker than the body, but built by hand rather than `BodyTint * 0.7f`: multiplying a
			// Color scales its alpha too, which would leave the cab 30% transparent.
			Color cabTint = new Color(BodyTint.r * 0.7f, BodyTint.g * 0.7f, BodyTint.b * 0.7f, 1f);
			TiltedBox.Build(transform, "TruckCab", new Vector2(1.3f, 0f), new Vector2(1f, 1.5f), 2.1f,
				cabTint, ArenaTilt.UprightSortingOrder);
		}

		/// <summary>A flat coloured quad on the floor under the truck - contour or shadow.</summary>
		private void AddGroundQuad(string name, Vector2 localPosition, Vector2 size, Color color,
			float alpha, int sortingOrder)
		{
			GameObject go = new GameObject(name);
			go.transform.SetParent(transform, false);
			go.transform.localPosition = localPosition;
			go.transform.localScale = new Vector3(size.x, size.y, 1f);

			go.AddComponent<SpriteRenderer>();
			ShapeSprite shape = go.AddComponent<ShapeSprite>();
			shape.Kind = ShapeSprite.Shape.Square;
			shape.Color = new Color(color.r, color.g, color.b, alpha);
			shape.SortingOrder = sortingOrder;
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
