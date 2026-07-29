using UnityEngine;

namespace Slickline
{
	/// <summary>
	/// The drawing vocabulary the arena's look is built from: wobbled ink lines, cross-hatch,
	/// quantised tone and paper tooth. <see cref="SlicklineNoise"/> is the maths; this is the pen.
	///
	/// Three things here were arrived at the hard way, and all three are easy to get wrong again:
	///
	/// 1. **Hatch directions are restricted.** Only the two diagonals and the two axes survive tile
	///    wrapping, because those are the combinations where stepping one tile over shifts the
	///    stroke phase by a whole number of strokes. An arbitrary angle leaves a seam.
	///
	/// 2. **Never cross two hatch directions everywhere.** Two directions at fixed spacing *is* a
	///    grid, however hard the strokes wobble, and the surface reads as wire mesh rather than
	///    shading. Cross-hatch belongs only in the darkest patches, masked so the two layers rarely
	///    coincide.
	///
	/// 3. **World-space strokes must not be built on a modulo.** Hatching `wx / 6f % 1f` puts a hard
	///    discontinuity every 6 world units. <see cref="WorldHatch"/> drives everything through
	///    noise of scaled world coordinates instead, which is periodic *and* continuous, so there is
	///    no boundary to cross.
	/// </summary>
	public static class SlicklineInk
	{
		/// <summary>The four stroke directions that survive tile wrapping.</summary>
		public enum Direction
		{
			DiagonalUp,
			DiagonalDown,
			Horizontal,
			Vertical
		}

		/// <summary>
		/// Nudges UV by low-frequency noise, so nothing drawn on the result runs truly straight.
		/// Tiles, because the offset is itself periodic.
		/// </summary>
		public static void Warp(float u, float v, float amount, int seed, out float warpedU,
			out float warpedV)
		{
			warpedU = u + (SlicklineNoise.Fbm(u, v, 5, 3, seed) - 0.5f) * amount;
			warpedV = v + (SlicklineNoise.Fbm(u, v, 5, 3, seed + 77) - 0.5f) * amount;
		}

		/// <summary>
		/// 1 on a pen stroke, 0 between, for a repeating tile. `strokes` is the number of strokes
		/// across the tile, which is what keeps it wrapping.
		/// </summary>
		public static float Hatch(float u, float v, Direction direction, int strokes, int seed,
			float wobble = 0.05f, float weight = 0.34f, float vary = 0.55f)
		{
			Warp(u, v, wobble, seed, out float wu, out float wv);

			float t;
			switch (direction)
			{
				case Direction.DiagonalUp: t = (wu + wv) * strokes; break;
				case Direction.DiagonalDown: t = (wu - wv) * strokes; break;
				case Direction.Horizontal: t = wv * strokes; break;
				default: t = wu * strokes; break;
			}

			return Stroke(t, weight * (0.45f + vary * SlicklineNoise.Fbm(u, v, 7, 3, seed + 5)));
		}

		/// <summary>
		/// Pen strokes in world space, for surfaces that are not a repeating tile - the oil layer,
		/// and the arena-wide grime. `spacing` is in world units.
		/// </summary>
		public static float WorldHatch(float worldX, float worldY, bool diagonalUp, float spacing,
			int seed, float wobble = 0.7f, float weight = 0.32f)
		{
			float u = (worldX + 50f) / 17f;
			float v = (worldY + 50f) / 17f;
			float nx = SlicklineNoise.Fbm(u, v, 8, 3, seed);
			float ny = SlicklineNoise.Fbm(u, v, 8, 3, seed + 31);

			float px = worldX + (nx - 0.5f) * wobble;
			float py = worldY + (ny - 0.5f) * wobble;
			float t = (diagonalUp ? px + py : px - py) / Mathf.Max(0.01f, spacing);

			float vary = SlicklineNoise.Fbm((worldX + 9f) / 6f, (worldY + 9f) / 6f, 7, 2, seed + 5);
			return Stroke(t, weight * (0.40f + 0.60f * vary));
		}

		/// <summary>
		/// A drawn line at `distance` from its centre. `ragged` (0-1) varies the weight along it, so
		/// the line thickens, thins and breaks the way a ruled pen line does.
		/// </summary>
		public static float Line(float distance, float width, float ragged)
		{
			return SlicklineNoise.Step(width, width * 0.15f, distance) * (0.55f + 0.45f * ragged);
		}

		/// <summary>
		/// Quantises 0-1 tone into flat steps. 1 step is a no-op.
		///
		/// Only ever apply this to something whose *shape* you want to see - the concrete slab grid,
		/// oil depth. Quantising a low-frequency noise field produces large flat blobs with hard
		/// edges and the surface reads as camouflage, with the eye taking the blotch for the subject
		/// and ignoring the line work drawn on top of it.
		/// </summary>
		public static float Posterize(float t, int steps)
		{
			if (steps <= 1)
			{
				return t;
			}

			return Mathf.Min(1f, Mathf.Floor(Mathf.Clamp01(t) * steps) / (steps - 1f));
		}

		/// <summary>Toothy paper: fine tooth plus sparse fibre flecks.</summary>
		public static float Paper(float u, float v, float scale = 1f)
		{
			int fine = Mathf.Max(2, Mathf.RoundToInt(40f * scale));
			int coarse = Mathf.Max(2, Mathf.RoundToInt(6f * scale));
			float tooth = SlicklineNoise.Fbm(u, v, fine, 2, 9001);
			float fibre = SlicklineNoise.Fbm(u, v, coarse, fine, 2, 9101);
			return tooth * 0.75f + SlicklineNoise.Step(0.72f, 0.95f, fibre) * 0.25f;
		}

		/// <summary>
		/// Lays paper tooth over a colour. Lifts and drops the value rather than only tinting it,
		/// so it reads as the surface being drawn on rather than as a wash of colour.
		/// </summary>
		public static Color ApplyPaper(Color c, float u, float v, float scale = 1f)
		{
			float strength = SlicklinePalette.PaperStrength;
			if (strength <= 0f)
			{
				return c;
			}

			float p = Paper(u, v, scale);
			Color tooth = SlicklinePalette.Paper;
			c = Color.Lerp(c, tooth, SlicklineNoise.Step(0.55f, 0.95f, p) * strength * 0.7f);
			return Color.Lerp(c, tooth * 0.72f, SlicklineNoise.Step(0.45f, 0.10f, p) * strength * 0.5f);
		}

		/// <summary>Shared stroke profile: `t` is the stroke coordinate, `weight` its half-width.</summary>
		private static float Stroke(float t, float weight)
		{
			float f = t - Mathf.Floor(t);
			// 0 at the centre of a stroke, 1 midway between two.
			float d = Mathf.Min(f, 1f - f) * 2f;
			return SlicklineNoise.Step(weight, weight * 0.25f, d);
		}
	}
}
