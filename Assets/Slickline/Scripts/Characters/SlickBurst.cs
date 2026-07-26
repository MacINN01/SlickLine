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

		[Header("Slow applied to Hunters in range")]
		[Range(0.05f, 1f)] public float SlowMultiplier = 0.5f;

		public float SlowDuration = 2.5f;

		[Header("Feedback")]
		public Color RingColor = new Color(0.55f, 0.35f, 0.95f, 0.9f);

		private SlickOil _oil;

		protected override void Initialization()
		{
			base.Initialization();
			_oil = GetComponent<SlickOil>();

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
				field.AddOil(origin, Radius);
			}

			_oil?.SpendTank(TankCost);
			SlowHuntersInRange(origin);

			EffectRing.Spawn(origin, 0.5f, Radius, 0.45f, RingColor);
		}

		private void SlowHuntersInRange(Vector2 origin)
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

				if ((player.Position - origin).sqrMagnitude > radiusSquared)
				{
					continue;
				}

				SlowEffect slow = player.GetComponent<SlowEffect>();
				slow?.ApplySlow(SlowMultiplier, SlowDuration);
			}
		}
	}
}
