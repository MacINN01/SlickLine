using System.Collections.Generic;
using MoreMountains.TopDownEngine;
using UnityEngine;

namespace Slickline
{
	/// <summary>
	/// Damage typing for the whole game, plus the per-character resistance rig that receives it.
	///
	/// Every damage source in Slickline now sends *typed* damage instead of a raw number: the
	/// Slick's abilities send Oil, the Hunter's weapons send Fire. The receiving character carries a
	/// DamageResistanceProcessor that decides what that type is worth against it. Nothing about the
	/// numbers changes today - both multipliers below are 1 - but it moves "how much does this hurt
	/// *me*" onto the target, which is where DESIGN.md's per-character rules live ("coats hunters in
	/// oil - spread and weaken", "low damage to the Slick").
	///
	/// The two damage types are created at runtime rather than as .asset files. The engine expects
	/// ScriptableObject assets here, and that is the better shape once a designer needs to add a
	/// third type from the Project panel; with exactly two types, both referenced only from code,
	/// an asset pair plus its GUIDs is more to keep in sync than it is worth. Swapping to assets
	/// later means changing this file and nothing else.
	/// </summary>
	public static class SlicklineDamage
	{
		/// <summary>
		/// Damage multiplier applied to Slick damage when the Hunter it hits is standing in oil.
		/// 1 = the Hunter takes the same damage wherever it stands, which is today's behaviour.
		/// Raising it is DESIGN.md's "weaken" clause: oiled ground becomes a bad place to be caught.
		///
		/// Note this **stacks on top of** Charge's own oil bonus, which stays where it is
		/// (SlickCharge.Damage 32 in oil against DryDamage 12): Charge asks the ground a second
		/// question because its ring and shake read differently on an oiled hit. Raising this knob
		/// to give Burst an oil bonus therefore also multiplies Charge's - flatten SlickCharge to a
		/// single value first if you want one place deciding it.
		/// </summary>
		public const float HunterOiledDamageMultiplier = 1f;

		/// <summary>
		/// Damage multiplier applied to Hunter weapon damage when the Slick it hits is standing in
		/// its own oil. 1 = today's behaviour. Raising it makes oil a liability under fire, which is
		/// the lever that lets the flamethrower's base damage come down (BACKLOG.md, "flamethrower
		/// is too lethal") without the weapon becoming harmless.
		/// </summary>
		public const float SlickOiledDamageMultiplier = 1f;

		private static DamageType _oil;
		private static DamageType _fire;

		/// <summary>Damage dealt by the Slick: Burst and Charge.</summary>
		public static DamageType Oil => _oil != null ? _oil : (_oil = Create("SlicklineOil"));

		/// <summary>Damage dealt by the Hunter's weapons.</summary>
		public static DamageType Fire => _fire != null ? _fire : (_fire = Create("SlicklineFire"));

		/// <summary>
		/// One-entry typed damage payload. Allocated per hit rather than cached: TypedDamage caches
		/// its rolled value per frame, so a shared instance would hand the same number to every
		/// target damaged in that frame - which is exactly what the Scatter Gun's five pellets do.
		/// </summary>
		public static List<TypedDamage> Payload(DamageType type, float amount)
		{
			TypedDamage typed = new TypedDamage
			{
				AssociatedDamageType = type,
				MinDamageCaused = amount,
				MaxDamageCaused = amount
			};

			return new List<TypedDamage>(1) { typed };
		}

		/// <summary>
		/// Builds the resistance rig for one character and binds it to that character's Health.
		/// Called from SlicklinePlayer so the rig exists on any character in any scene, without the
		/// saved scene having to carry four extra objects.
		/// </summary>
		public static void Install(GameObject characterObject, PlayerRole role, Health health)
		{
			if (characterObject == null || health == null || health.TargetDamageResistanceProcessor != null)
			{
				return;
			}

			GameObject rig = new GameObject("DamageResistances");
			rig.transform.SetParent(characterObject.transform, false);

			// One resistance per character, covering the damage type the other side deals. A type
			// with no matching resistance still lands at full value - IgnoreUnknownDamageTypes stays
			// false - so this is additive, never a silent immunity.
			OilStateDamageResistance resistance = rig.AddComponent<OilStateDamageResistance>();
			resistance.DamageTypeMode = DamageTypeModes.TypedDamage;

			if (role == PlayerRole.Hunter)
			{
				resistance.Label = "HunterVersusOil";
				resistance.TypeResistance = Oil;
				resistance.MultiplierWhenOiled = HunterOiledDamageMultiplier;
			}
			else
			{
				resistance.Label = "SlickVersusFire";
				resistance.TypeResistance = Fire;
				resistance.MultiplierWhenOiled = SlickOiledDamageMultiplier;
			}

			// Added after the resistances so the processor's auto-fill finds them on its own Awake.
			DamageResistanceProcessor processor = rig.AddComponent<DamageResistanceProcessor>();
			processor.DamageResistanceList = new List<DamageResistance> { resistance };
			processor.SortDamageResistanceList();

			health.TargetDamageResistanceProcessor = processor;
		}

		private static DamageType Create(string typeName)
		{
			DamageType type = ScriptableObject.CreateInstance<DamageType>();
			type.name = typeName;
			// Survives a scene reload (the round restart) instead of being collected with the scene.
			type.hideFlags = HideFlags.HideAndDontSave;
			return type;
		}
	}
}
