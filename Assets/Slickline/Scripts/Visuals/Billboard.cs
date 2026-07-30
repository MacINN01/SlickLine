using UnityEngine;

namespace Slickline
{
	/// <summary>
	/// Stands a sprite up so it faces the tilted camera instead of lying on the ground.
	///
	/// Without this every sprite is flat in the Z=0 plane, so a tilted camera foreshortens the
	/// characters exactly as hard as it foreshortens the floor and they read as decals painted on
	/// it. Matching the camera's rotation is what makes them read as standing.
	///
	/// Put this on a pivot at the character's feet and hang the sprite off it at +Y half its height:
	/// rotating the pivot then lifts the sprite up out of the ground rather than sinking half of it
	/// below the floor.
	///
	/// Rotation is world-space, so a billboard is immune to whatever its parent is doing - which
	/// matters because characters are parented to objects the engine rotates.
	/// </summary>
	[ExecuteAlways]
	public class Billboard : MonoBehaviour
	{
		[Tooltip("Also keep the sprite's yaw fixed, so a rotating parent can't spin it edge-on.")]
		public bool IgnoreParentRotation = true;

		private void LateUpdate()
		{
			Apply();
		}

		private void OnEnable()
		{
			Apply();
		}

		private void Apply()
		{
			if (IgnoreParentRotation)
			{
				transform.rotation = ArenaTilt.BillboardRotation;
			}
			else
			{
				transform.localRotation = ArenaTilt.BillboardRotation;
			}
		}
	}
}
