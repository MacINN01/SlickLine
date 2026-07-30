using UnityEngine;

namespace Slickline
{
	/// <summary>
	/// Spins a hazard-beacon cone light. The Light2D cone lives on this object; rotating the
	/// transform is the whole job, and because the depot walls all carry ShadowCaster2D shapes,
	/// one rotation buys a room full of wheeling shadows for free.
	///
	/// Each beacon gets its own speed from the scene builder (all near, none equal), so the three
	/// sweeps drift in and out of sync instead of turning like one gang-driven mechanism.
	/// </summary>
	public class BeaconSweep : MonoBehaviour
	{
		[Tooltip("Sweep speed in degrees per second. The builder varies this per beacon so the sweeps never lock step.")]
		public float DegreesPerSecond = 65f;

		private void Update()
		{
			transform.Rotate(0f, 0f, DegreesPerSecond * Time.deltaTime);
		}
	}
}
