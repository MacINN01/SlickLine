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

			// Offset copy of the body as a shadow, same trick and same light direction as the
			// walls, so the truck reads as an object sitting on the floor rather than paint on it.
			GameObject shadow = new GameObject("TruckShadow");
			shadow.transform.SetParent(transform, false);
			shadow.transform.localPosition = new Vector3(0.24f, -0.28f, 0f);
			shadow.transform.localScale = new Vector3(bodySize.x + 0.6f, bodySize.y, 1f);
			shadow.AddComponent<SpriteRenderer>();
			ShapeSprite shadowShape = shadow.AddComponent<ShapeSprite>();
			shadowShape.Kind = ShapeSprite.Shape.Square;
			shadowShape.Color = new Color(SlicklinePalette.ContactShadow.r,
				SlicklinePalette.ContactShadow.g, SlicklinePalette.ContactShadow.b, 0.45f);
			shadowShape.SortingOrder = 0;

			// Ink contour, as a slightly larger quad behind the plates. One contour around the body
			// is enough - the cab sits inside it, and the silhouette is what wants outlining.
			GameObject outline = new GameObject("TruckOutline");
			outline.transform.SetParent(transform, false);
			outline.transform.localScale = new Vector3(
				bodySize.x + SlicklinePalette.OutlineUnits * 2f,
				bodySize.y + SlicklinePalette.OutlineUnits * 2f, 1f);
			outline.AddComponent<SpriteRenderer>();
			ShapeSprite outlineShape = outline.AddComponent<ShapeSprite>();
			outlineShape.Kind = ShapeSprite.Shape.Square;
			outlineShape.Color = new Color(SlicklinePalette.Ink.r, SlicklinePalette.Ink.g,
				SlicklinePalette.Ink.b, SlicklinePalette.OutlineStrength);
			outlineShape.SortingOrder = 1;

			AddPlate("TruckBody", Vector2.zero, bodySize, BodyTint, 2);

			// Lit top edge, same light direction as the walls. Worth the extra quad: the truck is
			// the Hunter's ammo lifeline and it has to be findable at a glance, and tinted steel on
			// its own sits at almost the same value as the concrete around it.
			const float bevelHeight = 0.22f;
			GameObject bevel = new GameObject("TruckBevel");
			bevel.transform.SetParent(transform, false);
			bevel.transform.localPosition = new Vector3(0f, bodySize.y * 0.5f - bevelHeight * 0.5f, 0f);
			bevel.transform.localScale = new Vector3(bodySize.x, bevelHeight, 1f);
			bevel.AddComponent<SpriteRenderer>();
			ShapeSprite bevelShape = bevel.AddComponent<ShapeSprite>();
			bevelShape.Kind = ShapeSprite.Shape.Square;
			bevelShape.Color = new Color(SlicklinePalette.WallBevel.r, SlicklinePalette.WallBevel.g,
				SlicklinePalette.WallBevel.b, 0.55f);
			bevelShape.SortingOrder = 5;

			// Hazard tape along the tailgate, the same as the arena walls carry.
			GameObject tape = new GameObject("TruckTape");
			tape.transform.SetParent(transform, false);
			tape.transform.localPosition = new Vector3(-bodySize.x * 0.5f + 0.16f, 0f, 0f);
			TiledSurface tapeSurface = tape.AddComponent<TiledSurface>();
			tapeSurface.Kind = TiledSurface.Surface.Hazard;
			tapeSurface.WorldSize = new Vector2(0.32f, bodySize.y);
			tapeSurface.SortingOrder = 3;
			tapeSurface.Apply();

			// Darker than the body, but built by hand rather than `BodyTint * 0.7f`: multiplying a
			// Color scales its alpha too, which would leave the cab 30% transparent.
			Color cabTint = new Color(BodyTint.r * 0.7f, BodyTint.g * 0.7f, BodyTint.b * 0.7f, 1f);
			AddPlate("TruckCab", new Vector2(1.3f, 0f), new Vector2(1f, 1.5f), cabTint, 4);
		}

		/// <summary>One steel panel of the truck, sized in world units so the rivets stay put.</summary>
		private void AddPlate(string name, Vector2 localPosition, Vector2 size, Color tint, int order)
		{
			GameObject go = new GameObject(name);
			go.transform.SetParent(transform, false);
			go.transform.localPosition = localPosition;

			TiledSurface surface = go.AddComponent<TiledSurface>();
			surface.Kind = TiledSurface.Surface.Steel;
			surface.WorldSize = size;
			surface.Tint = tint;
			surface.SortingOrder = order;
			surface.Apply();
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
