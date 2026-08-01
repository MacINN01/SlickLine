using MoreMountains.TopDownEngine;
using UnityEngine;

namespace Slickline
{
	/// <summary>
	/// The Hunter's line of sight: a wall-clipped cone that follows the aim direction, drawn
	/// faintly so both players can read exactly what the Hunter can and cannot see. Built on the
	/// engine's MMConeOfVision2D, whose target scan (angle test + obstacle raycast) provides the
	/// CanSee answer that SlickCamouflage uses to decide whether a submerged Slick is spotted.
	///
	/// Attached at runtime by SlicklinePlayer rather than saved in the scene, the same way the
	/// weapon builds its own visuals - the already-built Arena.unity picks it up without being
	/// regenerated.
	/// </summary>
	public class HunterVision : MonoBehaviour
	{
		[Header("Cone")]
		[Tooltip("How far the Hunter can see, in world units.")]
		public float VisionRadius = 9f;

		[Tooltip("Full angle of the vision cone, in degrees.")]
		public float VisionAngle = 84f;

		[Tooltip("Seconds between visibility scans. The scan is an overlap plus one raycast per candidate, so this can be short.")]
		public float ScanInterval = 0.15f;

		[Header("Look")]
		[Tooltip("Kept very faint: the cone is a readout, not a spotlight. Both players see it, which is the point - the Slick plays around it.")]
		public Color ConeColor = new Color(1f, 1f, 1f, 0.05f);

		[Tooltip("Above the oil layer (-50), below everything that moves.")]
		public int SortingOrder = -40;

		private WallClippedCone _coneMesh;
		private HunterWeapon _weapon;
		private SlicklinePlayer _player;

		private void Awake()
		{
			_weapon = GetComponent<HunterWeapon>();
			_player = GetComponent<SlicklinePlayer>();

			_coneMesh = WallClippedCone.Create(transform, LayerManager.ObstaclesLayerMask, SortingOrder, 0.6f);
			// Create() leaves scanning off; the vision cone is the one place it is wanted. These
			// are plain field writes - the component's Awake has not run yet, the object is inactive.
			_coneMesh.Cone.ShouldScanForTargets = true;
			_coneMesh.Cone.TargetMask = LayerManager.PlayerLayerMask;
			_coneMesh.Cone.ScanFrequencyInSeconds = ScanInterval;
		}

		private void Update()
		{
			// A dead Hunter sees nothing - the model is disabled on death but this child isn't.
			if (_player != null && !_player.IsAlive)
			{
				_coneMesh.Hide();
				return;
			}

			Vector2 aim = _weapon != null ? _weapon.AimDirection : Vector2.right;
			_coneMesh.Show(VisionRadius, VisionAngle, aim, ConeColor);
		}

		/// <summary>
		/// True if the target sits inside the cone with an unobstructed line to the Hunter, as of
		/// the last scan. The scan also lists the Hunter itself (distance zero passes every test),
		/// which is harmless for a lookup by transform.
		/// </summary>
		public bool CanSee(Transform target)
		{
			return _coneMesh != null && _coneMesh.Cone.VisibleTargets.Contains(target);
		}
	}
}
