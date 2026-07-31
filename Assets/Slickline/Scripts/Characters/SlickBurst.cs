using UnityEngine;

namespace Slickline
{
	/// <summary>
	/// Slick ability 1 - Burst.
	/// Detonates the oil tank outward: instantly floods a radius with oil and staggers any Hunter
	/// caught inside with a visible slow. Short cooldown, so it's the Slick's panic button and its
	/// main tool for re-oiling a beacon a Hunter is channelling.
	/// </summary>
	public class SlickBurst : SlicklineAbility
	{
		[Header("Burst")]
		[Tooltip("World radius of the oil flood.")]
		public float Radius = 4.5f;

		[Tooltip("Tank fuel spent per activation, on top of the cooldown.")]
		public float TankCost = 25f;

		[Header("Damage to Hunters in range")]
		[Tooltip("Damage at the centre of the burst. The Slick's reliable chip damage - it is the only thing it can do to a Hunter without committing to a Charge.")]
		public float Damage = 16f;

		[Tooltip("Fraction of the damage still dealt at the very edge of the radius, so standing close is punished harder than clipping the rim.")]
		[Range(0.1f, 1f)] public float DamageAtEdge = 0.4f;

		[Header("Slow applied to Hunters in range")]
		[Range(0.05f, 1f)] public float SlowMultiplier = 0.5f;

		public float SlowDuration = 2.5f;

		[Header("Line of sight")]
		[Tooltip("Layers that block the shockwave. A Hunter behind a wall takes no damage and no slow - same rule the Hunter's own weapons follow.")]
		public LayerMask BlockingLayers;

		[Header("Feedback")]
		public Color RingColor = new Color(0.55f, 0.35f, 0.95f, 0.9f);

		private SlickOil _oil;

		protected override void Initialization()
		{
			base.Initialization();
			_oil = GetComponent<SlickOil>();

			if (BlockingLayers == 0)
			{
				BlockingLayers = MoreMountains.TopDownEngine.LayerManager.ObstaclesLayerMask;
			}

			AbilityLabel = "BURST";
			if (string.IsNullOrEmpty(InputHint))
			{
				InputHint = "Q / RCtrl";
			}
		}

		protected override void OnAbilityUsed()
		{
			OilField field = OilField.Instance;
			Vector2 origin = transform.position;

			if (field != null)
			{
				// Line-of-sight paint: a Burst against a wall floods this side of it only.
				field.AddOil(origin, Radius, requireLineOfSight: true);
			}

			_oil?.SpendTank(TankCost);
			HitHuntersInRange(origin);

			// Three staggered rings instead of one: a fast bright leading edge, the main wave, and
			// a slow wide echo. Same sprite, three lifetimes - the shockwave reads as a shove.
			EffectRing.Spawn(origin, 0.5f, Radius * 0.75f, 0.22f, new Color(1f, 1f, 1f, 0.7f), 0.35f);
			EffectRing.Spawn(origin, 0.5f, Radius, 0.45f, RingColor);
			EffectRing.Spawn(origin, Radius * 0.3f, Radius * 1.25f, 0.75f,
				new Color(RingColor.r, RingColor.g, RingColor.b, 0.35f), 0.08f);

			ArenaCamera.Shake(0.4f, 0.35f);
		}

		private void HitHuntersInRange(Vector2 origin)
		{
			RoundManager round = RoundManager.Instance;
			if (round == null)
			{
				return;
			}

			float radiusSquared = Radius * Radius;

			// Walks the registered player list rather than doing a physics overlap: there are
			// only ever a handful of players, and this way the ability can't be fooled by layers.
			for (int i = 0; i < round.PlayerCount; i++)
			{
				SlicklinePlayer player = round.GetPlayer(i);
				if (player == null || !player.IsAlive || player.Role != PlayerRole.Hunter)
				{
					continue;
				}

				Vector2 toPlayer = player.Position - origin;
				if (toPlayer.sqrMagnitude > radiusSquared)
				{
					continue;
				}
				if (LineOfSight.Blocked(origin, player.Position, BlockingLayers))
				{
					continue;
				}

				SlowEffect slow = player.GetComponent<SlowEffect>();
				slow?.ApplySlow(SlowMultiplier, SlowDuration);

				if (Damage > 0f && player.Health != null)
				{
					float distance01 = Radius <= 0f ? 0f : Mathf.Clamp01(toPlayer.magnitude / Radius);
					float damage = Damage * Mathf.Lerp(1f, DamageAtEdge, distance01);
					Vector2 direction = toPlayer.sqrMagnitude > 0.0001f ? toPlayer.normalized : Vector2.right;
					player.Health.Damage(damage, gameObject, 0.15f, 0.15f, direction);
				}
			}
		}
	}
}
