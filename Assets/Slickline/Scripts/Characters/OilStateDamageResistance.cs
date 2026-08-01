using MoreMountains.TopDownEngine;
using UnityEngine;

namespace Slickline
{
	/// <summary>
	/// A damage resistance whose multiplier depends on whether the character carrying it is standing
	/// in oil at the moment it is hit.
	///
	/// The engine's DamageResistance is static by design - a suit of armour is a suit of armour.
	/// Here the thing that decides how much a hit hurts is the ground under the *target*, which the
	/// target is the only object in a position to answer. Overriding ProcessDamage rather than
	/// polling the oil field every frame keeps the answer exact at the instant of the hit, and costs
	/// one array lookup per damage event instead of one per frame.
	/// </summary>
	public class OilStateDamageResistance : DamageResistance
	{
		[Header("Oil state")]
		[Tooltip("Damage multiplier while this character is standing in oil.")]
		public float MultiplierWhenOiled = 1f;

		[Tooltip("Damage multiplier while this character is on dry ground.")]
		public float MultiplierWhenDry = 1f;

		public override float ProcessDamage(float damage, DamageType type, bool damageApplied)
		{
			OilField field = OilField.Instance;
			bool oiled = field != null && field.IsOiled(transform.position);
			DamageMultiplier = oiled ? MultiplierWhenOiled : MultiplierWhenDry;

			return base.ProcessDamage(damage, type, damageApplied);
		}
	}
}
