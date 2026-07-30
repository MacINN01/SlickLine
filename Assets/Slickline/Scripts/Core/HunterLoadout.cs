using System.Collections.Generic;
using UnityEngine;

namespace Slickline
{
	/// <summary>
	/// What the Hunter is taking into the round: up to two weapons out of the catalogue, and one
	/// gadget. The loadout screen writes it, the round start applies it.
	///
	/// Static on purpose. RoundManager.RestartRound reloads the scene, which throws away every
	/// component in it, and a kit you chose ten seconds ago should survive a restart - otherwise
	/// every round costs you the same three clicks. It is plain static state rather than a
	/// ScriptableObject because nothing here needs to be authored in the project window or shipped
	/// as an asset; it is three values that live as long as the process does.
	///
	/// Defaults are exactly the kit the demo had before loadouts existed: both weapons, Motion
	/// Sensor. Nobody who ignores the screen gets a different game.
	/// </summary>
	public static class HunterLoadout
	{
		public enum GadgetKind
		{
			MotionSensor,
			Dragline,
			OilBurner
		}

		/// <summary>Weapon slot value meaning "carry nothing here". Kept for the equip plumbing.</summary>
		public const int NoWeapon = -1;

		/// <summary>
		/// Catalogue index of the weapon the Hunter carries. One, not two.
		///
		/// The screen offered a primary and an optional backup at first, and it was a dominated
		/// choice: carrying both cost nothing - no weight, no ammo penalty, the truck refills
		/// everything and Tab is free - so leaving the second slot empty was never correct. `DESIGN.md`
		/// treats the three weapons as *roles* (beginner-friendly area denial, precision sniper,
		/// close-range brawler), which reads as one each. One slot with three real options is a
		/// decision; two slots with no cost was a formality.
		/// </summary>
		public static int Weapon = 0;

		public static GadgetKind Gadget = GadgetKind.MotionSensor;

		/// <summary>True once a round has started with this kit. The self-test reads it.</summary>
		public static bool Applied;

		public static void ResetToDefault()
		{
			Weapon = 0;
			Gadget = GadgetKind.MotionSensor;
			Applied = false;
		}

		/// <summary>
		/// Applies the kit to a Hunter in the scene: trims the weapons it carries and switches off
		/// the gadget it did not pick.
		///
		/// The unchosen gadget is **disabled, never destroyed**. The engine's Character caches its
		/// ability list once and walks it every frame reading `ability.enabled`; a destroyed
		/// component leaves a dead entry in that cache, and reading `enabled` off it throws. The
		/// first build of this screen did destroy it, and the self-test caught the result - 4,800
		/// NullReferenceExceptions from Character.EarlyProcessAbilities, one per frame from the
		/// moment the kit was applied to the end of the run. Disabling is what that cache expects:
		/// the engine skips the ability, and the HUD skips it for the same reason.
		/// </summary>
		public static void ApplyTo(SlicklinePlayer hunter)
		{
			if (hunter == null || hunter.Role != PlayerRole.Hunter)
			{
				return;
			}

			ApplyWeapons(hunter.GetComponent<HunterWeapon>());
			ApplyGadget(hunter);

			Applied = true;
		}

		private static void ApplyWeapons(HunterWeapon weapon)
		{
			if (weapon == null)
			{
				return;
			}

			// Still a list: HunterWeapon keeps the catalogue/carried split, which is what makes a
			// one-weapon kit possible without deleting the others from the game, and a future
			// "carry two at a cost" rule would only need a second entry here.
			List<int> carried = new List<int>(1);
			if (Weapon >= 0)
			{
				carried.Add(Weapon);
			}

			weapon.EquipOnly(carried);
		}

		private static void ApplyGadget(SlicklinePlayer hunter)
		{
			SetGadgetActive(hunter.GetComponent<HunterMotionSensor>(), Gadget == GadgetKind.MotionSensor);
			SetGadgetActive(hunter.GetComponent<HunterDragline>(), Gadget == GadgetKind.Dragline);
			SetGadgetActive(hunter.GetComponent<HunterOilBurner>(), Gadget == GadgetKind.OilBurner);
		}

		/// <summary>
		/// Both halves are set explicitly rather than only switching the loser off, so applying a
		/// kit twice in one session - which the loadout screen allows - can never leave the Hunter
		/// with nothing.
		/// </summary>
		private static void SetGadgetActive(SlicklineAbility gadget, bool active)
		{
			if (gadget == null)
			{
				return;
			}

			gadget.enabled = active;
			// enabled alone stops the engine running it. PermitAbility also flips AbilityAuthorized,
			// so anything that asks the ability whether it is usable gets the same answer.
			gadget.PermitAbility(active);
		}

		/// <summary>
		/// Human-readable kit summary, for the loadout screen's footer and the self-test log.
		/// </summary>
		public static string Describe(HunterWeapon weapon)
		{
			return WeaponName(weapon, Weapon) + "  |  " + GadgetName(Gadget);
		}

		public static string GadgetName(GadgetKind gadget)
		{
			switch (gadget)
			{
				case GadgetKind.Dragline: return "DRAGLINE";
				case GadgetKind.OilBurner: return "OIL BURNER";
				default: return "MOTION SENSOR";
			}
		}

		public static string WeaponName(HunterWeapon weapon, int index)
		{
			if (index == NoWeapon)
			{
				return "NONE";
			}
			if (weapon == null || index < 0 || index >= weapon.Modes.Length)
			{
				return "WEAPON " + index;
			}
			return weapon.Modes[index].Name;
		}
	}
}
