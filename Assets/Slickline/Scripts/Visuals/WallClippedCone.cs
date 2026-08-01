using MoreMountains.Tools;
using UnityEngine;

namespace Slickline
{
	/// <summary>
	/// A cone mesh that stops at walls, built on the engine's MMConeOfVision2D raycast fan.
	///
	/// The flame cones used to be flat sprites scaled to the weapon's range, which meant they
	/// drew straight through walls and promised damage the raycasts would never deliver. The
	/// vision component already knows how to sweep a fan of raycasts against the Obstacles layer
	/// and triangulate the visible area, so this wraps it with a renderer and a per-frame
	/// Show/Hide API and lets the mesh tell the truth instead.
	/// </summary>
	public class WallClippedCone : MonoBehaviour
	{
		/// <summary>The underlying vision component, exposed so HunterVision can enable target scanning on it.</summary>
		public MMConeOfVision2D Cone { get; private set; }

		private MeshRenderer _renderer;
		private Material _material;

		/// <summary>
		/// Builds a hidden cone under `parent`. The GameObject starts inactive so that
		/// MMConeOfVision2D's Awake (which needs its mesh filter assigned) runs on first Show
		/// rather than during AddComponent.
		/// </summary>
		public static WallClippedCone Create(Transform parent, LayerMask obstacles, int sortingOrder, float meshDensity)
		{
			GameObject go = new GameObject("WallClippedCone");
			go.SetActive(false);
			go.transform.SetParent(parent, false);

			MeshFilter filter = go.AddComponent<MeshFilter>();
			MeshRenderer renderer = go.AddComponent<MeshRenderer>();
			Material material = new Material(Shader.Find("Sprites/Default"));
			renderer.sharedMaterial = material;
			renderer.sortingOrder = sortingOrder;
			renderer.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
			renderer.receiveShadows = false;

			MMConeOfVision2D cone = go.AddComponent<MMConeOfVision2D>();
			cone.ObstacleMask = obstacles;
			cone.ShouldScanForTargets = false;
			cone.ShouldDrawMesh = true;
			cone.MeshDensity = meshDensity;
			cone.VisionMeshFilter = filter;

			WallClippedCone result = go.AddComponent<WallClippedCone>();
			result.Cone = cone;
			result._renderer = renderer;
			result._material = material;
			return result;
		}

		/// <summary>
		/// Points the cone and makes it visible this frame. Radius and angle are safe to change
		/// every call - the mesh is rebuilt each LateUpdate anyway.
		/// </summary>
		public void Show(float radius, float fullAngleDegrees, Vector2 direction, Color color)
		{
			Cone.VisionRadius = radius;
			Cone.VisionAngle = fullAngleDegrees;
			float angle = Mathf.Atan2(direction.y, direction.x) * Mathf.Rad2Deg;
			Cone.SetDirectionAndAngles(direction, new Vector3(0f, angle, 0f));
			_material.color = color;

			if (!gameObject.activeSelf)
			{
				gameObject.SetActive(true);
			}
		}

		public void Hide()
		{
			if (gameObject.activeSelf)
			{
				gameObject.SetActive(false);
			}
		}

		private void OnDestroy()
		{
			if (_material != null)
			{
				Destroy(_material);
			}
		}
	}
}
