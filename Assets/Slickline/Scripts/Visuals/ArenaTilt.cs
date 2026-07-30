using UnityEngine;

namespace Slickline
{
	/// <summary>
	/// The one place the camera's tilt angle lives, plus the maths everything else needs to agree
	/// with it.
	///
	/// The arena is a 2D game viewed through a tilted perspective camera - the Brawl Stars trick.
	/// Gameplay is untouched by this: every collider, the oil grid and all movement stay in the Z=0
	/// plane exactly as before. Only three things change. The camera pitches back, sprites that
	/// should stand up are counter-rotated to face it, and walls gain faces so they read as boxes.
	///
	/// **Height goes along -Z.** The camera sits at negative Z looking toward +Z, so -Z is "up out
	/// of the ground" in this project. A wall of height h occupies z from 0 down to -h.
	///
	/// Kept as a static rather than a component because the camera, every billboard and the scene
	/// builder all need the same number, and threading a reference through them buys nothing. The
	/// authoritative value is <see cref="ArenaCamera.TiltDegrees"/>, which writes it here on Awake;
	/// billboards read it every frame, so a one-frame disagreement at startup is the worst case.
	/// </summary>
	public static class ArenaTilt
	{
		/// <summary>Default pitch, in degrees off straight-down. 0 is the old flat top-down view.</summary>
		public const float DefaultDegrees = 40f;

		/// <summary>
		/// Sorting order shared by everything that stands upright - wall faces, characters, props.
		///
		/// They have to share one order for depth to work at all: the camera sorts transparent
		/// sprites along the Y axis (see <see cref="ArenaCamera"/>), and that only breaks ties
		/// *within* a sorting order. Give a character a higher order than a wall and it draws
		/// through the wall no matter where it is standing.
		/// </summary>
		public const int UprightSortingOrder = 10;

		private static float _degrees = DefaultDegrees;

		/// <summary>Camera pitch, in degrees off straight-down.</summary>
		public static float Degrees
		{
			get { return _degrees; }
			set { _degrees = Mathf.Clamp(value, 0f, 75f); }
		}

		/// <summary>
		/// Rotation for the camera. Forward comes out as (0, sin, cos) - toward +Y across the ground
		/// and into the screen - which puts the near edge of the arena at the bottom of the frame.
		/// The negative angle is not a mistake: a positive X rotation in Unity pitches the nose
		/// toward -Y, which would look at the arena from the far side and invert the perspective.
		/// </summary>
		public static Quaternion CameraRotation
		{
			get { return Quaternion.Euler(-_degrees, 0f, 0f); }
		}

		/// <summary>
		/// Rotation that makes a sprite stand up facing the camera. Identical to the camera's own
		/// rotation, which is what "parallel to the image plane" means.
		/// </summary>
		public static Quaternion BillboardRotation
		{
			get { return CameraRotation; }
		}

		/// <summary>Unit vector from the arena toward the camera.</summary>
		public static Vector3 ToCamera
		{
			get
			{
				float t = _degrees * Mathf.Deg2Rad;
				return new Vector3(0f, -Mathf.Sin(t), -Mathf.Cos(t));
			}
		}

		/// <summary>
		/// Where a screen point lands on the Z=0 gameplay plane.
		///
		/// This replaces <c>Camera.ScreenToWorldPoint</c>, which is meaningless for aiming through a
		/// perspective camera: it returns a point at whatever depth you pass in, not the point on
		/// the ground the player is pointing at. Works for an orthographic camera too, so it is the
		/// right call regardless of tilt.
		/// </summary>
		public static bool TryGroundPoint(Camera camera, Vector3 screenPosition, out Vector2 ground)
		{
			ground = Vector2.zero;
			if (camera == null)
			{
				return false;
			}

			Ray ray = camera.ScreenPointToRay(screenPosition);
			// A ray parallel to the ground never meets it. Only reachable if the tilt is pushed to
			// a near-horizontal camera, but the guard costs nothing.
			if (Mathf.Abs(ray.direction.z) < 1e-5f)
			{
				return false;
			}

			float distance = -ray.origin.z / ray.direction.z;
			if (distance <= 0f)
			{
				return false;
			}

			Vector3 point = ray.origin + ray.direction * distance;
			ground = new Vector2(point.x, point.y);
			return true;
		}

		/// <summary>
		/// Rotation for a wall face whose outward normal is `normal`. Sprites face their local -Z,
		/// so the face is turned to look away from the viewer and its local up is pointed along -Z,
		/// which is the arena's "up".
		/// </summary>
		public static Quaternion FaceRotation(Vector3 normal)
		{
			// Top faces lie in the ground plane and keep the identity rotation, where "up the
			// screen" is +Y rather than out of the ground.
			if (Mathf.Abs(normal.z) > 0.5f)
			{
				return Quaternion.identity;
			}

			return Quaternion.LookRotation(-normal, new Vector3(0f, 0f, -1f));
		}
	}
}
