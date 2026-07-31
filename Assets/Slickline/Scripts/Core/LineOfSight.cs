using UnityEngine;

namespace Slickline
{
	/// <summary>
	/// The one line-of-sight rule, shared by everything that asks "can A affect B through a wall?" -
	/// weapon damage, Burst damage and slow, beacon occupancy, truck occupancy. One raycast against
	/// the blocking layers, so every system agrees on what a wall stops.
	///
	/// Oil burning does NOT use this: the flamethrower checks per cell against the oil grid's baked
	/// Blocked cells instead (see OilField.HasLineOfSight), because a physics raycast per candidate
	/// cell per tick is exactly the kind of cost the grid exists to avoid.
	/// </summary>
	public static class LineOfSight
	{
		public static bool Blocked(Vector2 from, Vector2 to, LayerMask blockingLayers)
		{
			Vector2 delta = to - from;
			float distance = delta.magnitude;
			if (distance < 0.0001f)
			{
				return false;
			}
			return Physics2D.Raycast(from, delta / distance, distance, blockingLayers).collider != null;
		}
	}
}
