using MoreMountains.TopDownEngine;
using UnityEngine;

namespace Slickline
{
	/// <summary>
	/// Slick ability - healing in oil. `DESIGN.md` gives the Slick three things in oil: hide,
	/// heal, kill better. SlickConcealment is the hiding; this is the healing.
	///
	/// Its own component for the same reason concealment is: SlickOil owns the tank economy and
	/// movement feel, and a heal rule buried in its refill code would be invisible from the
	/// outside. This one talks only to Health.
	///
	/// Three gates keep it honest:
	/// - it only runs in oil, so the heal is one more reason the Slick's territory matters and
	///   one more reason the Hunter should burn it;
	/// - it stops for a few seconds after taking damage, so it cannot out-heal a weapon that is
	///   actually connecting - it recovers between fights, never during one;
	/// - only part of each wound ever heals back. The rest is permanent, so every fight the
	///   Hunter wins on points genuinely shrinks the monster - it can reset a fight, never
	///   the whole hunt.
	/// </summary>
	public class SlickRegen : CharacterAbility
	{
		[Header("Regeneration")]
		[Tooltip("HP per second while in oil and out of combat. High enough that letting a wounded Slick slip back into its slick undoes real progress - killing the monster means pressing the advantage, not trading pot-shots.")]
		public float HealPerSecond = 9f;

		[Tooltip("Seconds after taking damage before healing resumes. The anti-facetank gate.")]
		public float DelayAfterDamage = 3f;

		[Tooltip("Fraction of each wound that can regenerate. The rest is permanent damage: at 0.6, a 50 HP hit leaves 20 HP gone for good however long the Slick soaks, so chip damage accumulates across the round and the hunt actually converges.")]
		[Range(0f, 1f)] public float RegenerableFraction = 0.6f;

		[Tooltip("Seconds between the little green pulses shown while healing.")]
		public float PulseInterval = 0.55f;

		/// <summary>True while HP is actually climbing. The HUD and the self-test read it.</summary>
		public bool IsHealing { get; private set; }

		/// <summary>Highest HP regeneration can currently reach. Falls with every wound taken.</summary>
		public float HealCeiling { get; private set; }

		private SlickOil _oil;
		private float _blockedUntil;
		private float _lastHealth;
		private float _nextPulseTime;
		private bool _everDamaged;

		protected override void Initialization()
		{
			base.Initialization();
			_oil = GetComponent<SlickOil>();
			_lastHealth = _health != null ? _health.CurrentHealth : 0f;
			HealCeiling = _health != null ? _health.MaximumHealth : 0f;
		}

		public override void ProcessAbility()
		{
			base.ProcessAbility();

			if (_health == null || _oil == null)
			{
				IsHealing = false;
				return;
			}

			// Until the first wound, the ceiling simply tracks the maximum - which may still be
			// moving, because RoundManager scales the Slick's pool by Hunter count during startup.
			if (!_everDamaged)
			{
				HealCeiling = _health.MaximumHealth;
			}

			// Damage detection by polling, the same way SlicklinePlayer's hit flash does: the
			// engine's Health does not raise OnHit for every damage path, and a heal that only
			// pauses for *some* weapons is a balance bug nobody would ever trace.
			float current = _health.CurrentHealth;
			if (current < _lastHealth - 0.01f)
			{
				_blockedUntil = Time.time + DelayAfterDamage;

				// Part of every wound is permanent: the ceiling drops by the unregenerable share
				// of the damage, and never below where the Slick actually stands.
				float damage = _lastHealth - current;
				_everDamaged = true;
				HealCeiling = Mathf.Max(current, HealCeiling - damage * (1f - RegenerableFraction));
			}
			_lastHealth = current;

			bool wants = _oil.IsOnOil
			             && Time.time >= _blockedUntil
			             && current > 0f
			             && current < HealCeiling;

			IsHealing = wants;
			if (!wants)
			{
				return;
			}

			float heal = Mathf.Min(HealPerSecond * Time.deltaTime, HealCeiling - current);
			_health.ReceiveHealth(heal, gameObject);
			_lastHealth = _health.CurrentHealth;

			if (Time.time >= _nextPulseTime)
			{
				_nextPulseTime = Time.time + PulseInterval;
				EffectRing.Spawn(transform.position, 0.55f, 0.15f, 0.45f,
					new Color(0.5f, 1f, 0.65f, 0.4f), 0.25f, -35);
			}
		}
	}
}
