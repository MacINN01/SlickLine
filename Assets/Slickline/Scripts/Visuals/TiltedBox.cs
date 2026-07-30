using UnityEngine;

namespace Slickline
{
	/// <summary>
	/// Builds a raised block out of flat sprites: a top face lying in the ground plane at height,
	/// and up to three side faces standing up to meet it. What turns a wall from a painted rectangle
	/// into something with height under the tilted camera.
	///
	/// Height runs along **-Z**, because the camera sits at negative Z looking toward +Z - so a block
	/// of height h occupies z from 0 at the floor to -h at the top. See <see cref="ArenaTilt"/>.
	///
	/// Only the south, east and west faces are built. The north face can never be seen: the camera is
	/// always south of the arena looking north, so that face is turned away from it for the whole
	/// game. Building it would be three more sprites per wall drawing nothing.
	///
	/// A static builder rather than a component on purpose. The walls are created by the editor scene
	/// builder and want to be real saved objects; the truck creates itself at runtime. A component
	/// would have to be `[ExecuteAlways]` and juggle find-or-create against `HideFlags.DontSave` to
	/// serve both, which is machinery for no gain when the callers can just call this once.
	/// </summary>
	public static class TiltedBox
	{
		/// <summary>Side faces are darkened relative to the top, as one light from above.</summary>
		private const float SouthFaceShade = 0.66f;
		private const float SideFaceShade = 0.52f;

		/// <summary>
		/// Creates the faces of a block under `parent`, centred on `localCenter` of the ground
		/// footprint. Returns the root the faces were parented to.
		/// </summary>
		public static Transform Build(Transform parent, string name, Vector2 localCenter,
			Vector2 footprint, float height, Color tint, int sortingOrder,
			TiledSurface.Surface kind = TiledSurface.Surface.Steel)
		{
			GameObject root = new GameObject(name);
			root.transform.SetParent(parent, false);
			root.transform.localPosition = new Vector3(localCenter.x, localCenter.y, 0f);

			// Top face: lies in the ground plane, lifted to the top of the block.
			AddFace(root.transform, "Top", new Vector3(0f, 0f, -height), footprint,
				new Vector3(0f, 0f, -1f), tint, sortingOrder, kind);

			// South face: the one that faces the camera, and the main reason the block reads as
			// raised at all.
			AddFace(root.transform, "FaceSouth",
				new Vector3(0f, -footprint.y * 0.5f, -height * 0.5f),
				new Vector2(footprint.x, height), Vector3.down,
				Shade(tint, SouthFaceShade), sortingOrder, kind);

			// East and west. Nudged a hair south so they sort in front of the top face they share an
			// edge with, instead of tying with it and flickering.
			AddFace(root.transform, "FaceEast",
				new Vector3(footprint.x * 0.5f, -0.002f, -height * 0.5f),
				new Vector2(footprint.y, height), Vector3.right,
				Shade(tint, SideFaceShade), sortingOrder, kind);

			AddFace(root.transform, "FaceWest",
				new Vector3(-footprint.x * 0.5f, -0.002f, -height * 0.5f),
				new Vector2(footprint.y, height), Vector3.left,
				Shade(tint, SideFaceShade), sortingOrder, kind);

			return root.transform;
		}

		/// <summary>
		/// Hazard tape along one edge of a block's top face. `side` is the outward direction in the
		/// ground plane; Vector2.zero paints both long edges.
		/// </summary>
		public static void AddHazardToTop(Transform box, Vector2 footprint, float height, Vector2 side,
			int sortingOrder)
		{
			bool horizontal = footprint.x >= footprint.y;

			if (side == Vector2.zero)
			{
				AddTapeStrip(box, footprint, height, horizontal ? Vector2.up : Vector2.right,
					sortingOrder);
				AddTapeStrip(box, footprint, height, horizontal ? Vector2.down : Vector2.left,
					sortingOrder);
			}
			else
			{
				AddTapeStrip(box, footprint, height, side, sortingOrder);
			}
		}

		private static void AddTapeStrip(Transform box, Vector2 footprint, float height, Vector2 side,
			int sortingOrder)
		{
			const float stripWidth = 0.34f;

			Vector2 stripSize = Mathf.Abs(side.x) > 0f
				? new Vector2(stripWidth, footprint.y)
				: new Vector2(footprint.x, stripWidth);

			// Sits on the top face, a hair proud of it so it wins the depth tie.
			Vector3 position = new Vector3(
				side.x * (footprint.x * 0.5f - stripWidth * 0.5f),
				side.y * (footprint.y * 0.5f - stripWidth * 0.5f),
				-height - 0.002f);

			AddFace(box, "Hazard", position, stripSize, new Vector3(0f, 0f, -1f), Color.white,
				sortingOrder, TiledSurface.Surface.Hazard);
		}

		/// <summary>One face of a block, oriented so its outward normal is `normal`.</summary>
		private static void AddFace(Transform parent, string name, Vector3 localPosition,
			Vector2 size, Vector3 normal, Color tint, int sortingOrder, TiledSurface.Surface kind)
		{
			GameObject face = new GameObject(name);
			face.transform.SetParent(parent, false);
			face.transform.localPosition = localPosition;
			face.transform.localRotation = ArenaTilt.FaceRotation(normal);

			TiledSurface surface = face.AddComponent<TiledSurface>();
			surface.Kind = kind;
			// Size is in the face's own local space, which is what makes one texel the same size on
			// a top face as on a side face however the face is turned.
			surface.WorldSize = size;
			surface.Tint = tint;
			surface.SortingOrder = sortingOrder;
			surface.Apply();
		}

		/// <summary>Darkens a tint without touching its alpha - `tint * f` would fade the face.</summary>
		private static Color Shade(Color tint, float factor)
		{
			return new Color(tint.r * factor, tint.g * factor, tint.b * factor, tint.a);
		}
	}
}
