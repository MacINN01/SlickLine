using System.Collections.Generic;
using UnityEngine;

namespace Slickline
{
	/// <summary>
	/// Hunter ability - Oil Burner. Plants an <see cref="OilBurnerDevice"/> at the Hunter's feet.
	///
	/// This was a one-shot blast wave: a single charge that scrubbed 4.5 m of oil, refilled the tank
	/// and was gone inside a second. It read as a panic button and it left nothing behind, which put
	/// it at odds with the two lines of DESIGN.md that describe it - a tank is "refilled at the truck
	/// or at oil burners", and the ability makes "a small temporary safe zone". Both of those are
	/// descriptions of a thing that keeps standing there. So the burner is now a placed object with a
	/// ninety-second life, and everything it does it does on its own; see OilBurnerDevice.
	///
	/// The ability itself is deliberately thin, the same way <see cref="HunterDragline"/> is: the burn,
	/// the resupply and the burnout keep running long after the Hunter has walked away and have nothing
	/// to do with the character that placed them.
	///
	/// Two caps, not one, because they bind at different times:
	/// - <see cref="SlicklineAbility.MaximumCharges"/> is how many the Hunter is *carrying*, and the
	///   truck refills it.
	/// - <see cref="MaximumDeployed"/> is how many can be lit *at once*, and nothing refills that but
	///   time. Without it a Hunter could shuttle to the truck and tile the map in safe zones.
	/// </summary>
	public class HunterOilBurner : SlicklineAbility
	{
		[Header("Oil burner")]
		[Tooltip("How many burners can be lit at the same time. Restocking at the truck refills what the Hunter carries; it does not raise this.")]
		public int MaximumDeployed = 2;

		[Tooltip("Seconds a placed burner stays lit. The whole cost of the gadget - the safe zone is only as good as this.")]
		public float LifetimeSeconds = 90f;

		[Header("Art")]
		[Tooltip("The drum itself. Assigned by the scene builder from the PostApocalypse pack; null falls back to a generated square.")]
		public Sprite BarrelSprite;

		/// <summary>Burners this Hunter has lit that are still burning.</summary>
		public int DeployedCount
		{
			get
			{
				Prune();
				return _deployed.Count;
			}
		}

		/// <summary>Seconds left on the burner that will go out first, or 0 if none are lit.</summary>
		public float ShortestRemaining
		{
			get
			{
				Prune();
				float shortest = 0f;
				for (int i = 0; i < _deployed.Count; i++)
				{
					if (shortest <= 0f || _deployed[i].SecondsRemaining < shortest)
					{
						shortest = _deployed[i].SecondsRemaining;
					}
				}
				return shortest;
			}
		}

		/// <summary>
		/// Oil cells burnt by every burner this Hunter has lit this round, live and expired. Read by
		/// the self-test. Kept as a running total here because the devices that did the work destroy
		/// themselves and take their counts with them.
		/// </summary>
		public int OilCellsBurned
		{
			get
			{
				Prune();
				int total = _retiredCellsBurned;
				for (int i = 0; i < _deployed.Count; i++)
				{
					total += _deployed[i].OilCellsBurned;
				}
				return total;
			}
		}

		/// <summary>Weapon refills handed out by this Hunter's live burners. Read by the self-test.</summary>
		public int RefillsGiven
		{
			get
			{
				Prune();
				int total = _retiredRefills;
				for (int i = 0; i < _deployed.Count; i++)
				{
					total += _deployed[i].RefillsGiven;
				}
				return total;
			}
		}

		/// <summary>
		/// Burn damage this Hunter's burners have done to Slicks this round, live and expired. Read by
		/// the self-test.
		/// </summary>
		public float SlickDamageDealt
		{
			get
			{
				Prune();
				float total = _retiredSlickDamage;
				for (int i = 0; i < _deployed.Count; i++)
				{
					total += _deployed[i].SlickDamageDealt;
				}
				return total;
			}
		}

		/// <summary>How many of this Hunter's burners a Slick put out rather than letting burn down.</summary>
		public int BurnersSmothered { get; private set; }

		/// <summary>
		/// The most recent burner this ability planted, or null once it is gone. Exists so the self-test
		/// can get a handle on a burner placed through the real ability path - reaching for the device
		/// with a scene search would find any burner, and placing one directly with
		/// <see cref="OilBurnerDevice.Place"/> bypasses the deployed list, which is exactly the
		/// bookkeeping that needs testing.
		/// </summary>
		public OilBurnerDevice LastPlaced { get; private set; }

		/// <summary>True while a Slick is standing in one of this Hunter's burners putting it out.</summary>
		public bool IsAnyUnderAttack
		{
			get
			{
				Prune();
				for (int i = 0; i < _deployed.Count; i++)
				{
					if (_deployed[i].IsBeingSmothered)
					{
						return true;
					}
				}
				return false;
			}
		}

		/// <summary>
		/// The deployed cap folded into the engine's readiness check, so a Hunter holding a spare
		/// burner with two already lit cannot spend the charge on nothing - the input is refused and
		/// the HUD greys the chip, which is the same answer an empty cooldown gives.
		/// </summary>
		public override bool IsReady => base.IsReady && DeployedCount < MaximumDeployed;

		/// <inheritdoc/>
		public override bool RestockableAtTruck => true;

		private readonly List<OilBurnerDevice> _deployed = new List<OilBurnerDevice>();
		private int _retiredCellsBurned;
		private int _retiredRefills;
		private float _retiredSlickDamage;

		protected override void Initialization()
		{
			base.Initialization();

			AbilityLabel = "OIL BURNER";
			if (string.IsNullOrEmpty(InputHint))
			{
				InputHint = "E";
			}

			// Two carried, two out. The scene builder sets the same numbers; these are the fallback
			// for a Hunter assembled any other way.
			MaximumCharges = 2;
			ChargesRemaining = 2;
		}

		/// <summary>
		/// The chip is the only place the deployed cap is visible, so it carries the count: a Hunter
		/// with a spare in the bag and two already lit needs to be told *why* the button is dead, and
		/// "x1" next to a greyed chip on its own says the opposite.
		///
		/// At the cap it also carries the countdown to the next free slot. Without it, a capped Hunter
		/// has no way to tell whether the wait is five seconds or a minute, and the only alternative -
		/// walking back to a burner to look at how far its flame has dropped - means leaving the fight
		/// to read a timer.
		/// </summary>
		public override void ProcessAbility()
		{
			base.ProcessAbility();

			int lit = DeployedCount;
			string wanted;
			if (lit <= 0)
			{
				wanted = "OIL BURNER";
			}
			else if (IsAnyUnderAttack)
			{
				// Outranks the countdown: a Slick standing in a burner is worth interrupting whatever
				// the Hunter is doing, and the seconds left stopped being the useful number the moment
				// something started taking them away faster than the clock does.
				wanted = "BURNER ATTACKED";
			}
			else if (lit >= MaximumDeployed)
			{
				wanted = "BURNER " + lit + "/" + MaximumDeployed + " " + Mathf.CeilToInt(ShortestRemaining) + "s";
			}
			else
			{
				wanted = "BURNER " + lit + "/" + MaximumDeployed + " OUT";
			}

			if (AbilityLabel != wanted)
			{
				AbilityLabel = wanted;
			}
		}

		protected override void OnAbilityUsed()
		{
			SlicklineAudio.Play("dragline_set", 0.6f);

			OilBurnerDevice burner = OilBurnerDevice.Place(_player, transform.position, BarrelSprite,
				LifetimeSeconds, this);
			_deployed.Add(burner);
			LastPlaced = burner;
		}

		/// <summary>
		/// Banks a burner's totals and drops it from the deployed list. Called by the burner itself as
		/// it goes out - see OilBurnerDevice.Extinguish for why it is a push and not a pull.
		/// </summary>
		internal void OnBurnerExtinguished(OilBurnerDevice burner)
		{
			if (burner == null || !_deployed.Remove(burner))
			{
				// Not ours, or already accounted for. Either way there is nothing to bank twice.
				return;
			}

			_retiredCellsBurned += burner.OilCellsBurned;
			_retiredRefills += burner.RefillsGiven;
			_retiredSlickDamage += burner.SlickDamageDealt;

			if (burner.WasSmothered)
			{
				BurnersSmothered++;
			}
		}

		/// <summary>
		/// Drops entries whose burner vanished without reporting in - a scene reload, or anything else
		/// that destroys the object outside <see cref="OilBurnerDevice.Extinguish"/>. Their totals are
		/// unrecoverable by then, which is exactly why the normal path pushes instead of waiting for
		/// this sweep. Everything expected goes through OnBurnerExtinguished.
		/// </summary>
		private void Prune()
		{
			for (int i = _deployed.Count - 1; i >= 0; i--)
			{
				if (_deployed[i] == null)
				{
					_deployed.RemoveAt(i);
				}
			}
		}
	}
}
