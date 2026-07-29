using UnityEngine;

namespace Slickline
{
	/// <summary>
	/// Deterministic tiling value noise. The only maths behind every generated surface in
	/// <see cref="SlicklineTextures"/>.
	///
	/// Two things matter here and neither is obvious:
	///
	/// 1. The lattice wraps. <see cref="Fbm"/> takes per-axis *cell counts*, not a frequency
	///    multiplier, and wraps the integer lattice at those counts - which is what makes a
	///    generated tile line up with itself. Scaling the UV instead (noise(u * 5, v * 0.3))
	///    moves the wrap point off the tile edge and leaves a seam every few world units.
	///
	/// 2. Anisotropy comes from unequal periods. Brushed steel and rust runs need noise that is
	///    fine on one axis and stretched on the other, so every layer names both periods.
	///
	/// Value noise rather than Perlin/simplex: it is a handful of integer ops per sample, the
	/// textures are generated once at load, and at these amplitudes the difference in character
	/// is invisible under the grime layers stacked on top.
	/// </summary>
	public static class SlicklineNoise
	{
		/// <summary>Hash of an integer lattice point to 0-1. Stable across runs and platforms.</summary>
		public static float Hash(int x, int y, int seed)
		{
			unchecked
			{
				uint n = (uint)(x * 374761393 + y * 668265263 + seed * 1274126177);
				n = (n ^ (n >> 13)) * 1274126177u;
				return (n ^ (n >> 16)) * (1f / 4294967295f);
			}
		}

		/// <summary>
		/// Value noise sampled at (x, y) on a lattice that wraps at (periodX, periodY) cells.
		/// </summary>
		public static float Value(float x, float y, int periodX, int periodY, int seed)
		{
			int x0 = Mathf.FloorToInt(x);
			int y0 = Mathf.FloorToInt(y);
			float fx = x - x0;
			float fy = y - y0;

			// Smooth the interpolant so the lattice grid doesn't show as diamonds.
			fx = fx * fx * (3f - 2f * fx);
			fy = fy * fy * (3f - 2f * fy);

			int xa = Wrap(x0, periodX);
			int xb = Wrap(x0 + 1, periodX);
			int ya = Wrap(y0, periodY);
			int yb = Wrap(y0 + 1, periodY);

			float a = Hash(xa, ya, seed);
			float b = Hash(xb, ya, seed);
			float c = Hash(xa, yb, seed);
			float d = Hash(xb, yb, seed);

			return Mathf.Lerp(Mathf.Lerp(a, b, fx), Mathf.Lerp(c, d, fx), fy);
		}

		/// <summary>
		/// Anisotropic fractal noise over UV in [0,1). periodU/periodV are lattice cell counts
		/// across the tile; both double per octave, so every octave tiles too.
		///
		/// Keep the finest octave's period below the texture resolution or the lattice lands
		/// inside a texel and the layer turns to static.
		/// </summary>
		public static float Fbm(float u, float v, int periodU, int periodV, int octaves, int seed)
		{
			float total = 0f;
			float norm = 0f;
			float amplitude = 1f;

			for (int o = 0; o < octaves; o++)
			{
				total += amplitude * Value(u * periodU, v * periodV, periodU, periodV, seed + o * 17);
				norm += amplitude;
				amplitude *= 0.5f;
				periodU *= 2;
				periodV *= 2;
			}

			return norm > 0f ? total / norm : 0f;
		}

		/// <summary>Isotropic fractal noise - the common case.</summary>
		public static float Fbm(float u, float v, int period, int octaves, int seed)
		{
			return Fbm(u, v, period, period, octaves, seed);
		}

		/// <summary>
		/// GLSL-style smoothstep: 0 below edge0, 1 above edge1, eased between. Note this is NOT
		/// Mathf.SmoothStep, which interpolates *between* its two arguments instead of remapping
		/// the third one - every threshold in the texture library needs the remap.
		/// </summary>
		public static float Step(float edge0, float edge1, float value)
		{
			if (Mathf.Approximately(edge0, edge1))
			{
				return value < edge0 ? 0f : 1f;
			}

			float t = Mathf.Clamp01((value - edge0) / (edge1 - edge0));
			return t * t * (3f - 2f * t);
		}

		/// <summary>Distance to the nearest multiple of `spacing`, in the same units as `value`.</summary>
		public static float DistanceToGrid(float value, float spacing)
		{
			float f = value / spacing;
			f -= Mathf.Floor(f);
			return Mathf.Min(f, 1f - f) * spacing;
		}

		private static int Wrap(int value, int period)
		{
			if (period <= 0)
			{
				return 0;
			}

			int wrapped = value % period;
			return wrapped < 0 ? wrapped + period : wrapped;
		}
	}
}
