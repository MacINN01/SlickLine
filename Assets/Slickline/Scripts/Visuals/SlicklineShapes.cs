using System.Collections.Generic;
using UnityEngine;

namespace Slickline
{
	/// <summary>
	/// Procedural primitives (filled discs, rings, squares, cones, arrows) generated once and cached.
	///
	/// Hunting for placeholder PNGs would leave the project with meta-file dependencies a second
	/// developer can't regenerate. Generating a handful of small textures at load costs nothing and
	/// keeps every visual in the repo as code.
	///
	/// Shapes only. The arena's *surfaces* - concrete, steel, hazard paint, oil - live in
	/// <see cref="SlicklineTextures"/>, which is the same idea with grime on top.
	/// </summary>
	public static class SlicklineShapes
	{
		private static readonly Dictionary<string, Sprite> Cache = new Dictionary<string, Sprite>();

		/// <summary>A filled white disc, 1 world unit across at the default pixels-per-unit.</summary>
		public static Sprite Disc(int resolution = 64)
		{
			return Ring(resolution, 1f);
		}

		/// <summary>
		/// A white ring. thickness01 is the fraction of the radius the ring occupies:
		/// 1 gives a filled disc, 0.1 gives a thin outline.
		/// </summary>
		public static Sprite Ring(int resolution = 64, float thickness01 = 0.12f)
		{
			string key = "ring_" + resolution + "_" + thickness01.ToString("F2");
			if (Cache.TryGetValue(key, out Sprite cached) && cached != null)
			{
				return cached;
			}

			Texture2D texture = NewTexture(resolution);
			Color32[] pixels = new Color32[resolution * resolution];
			float center = (resolution - 1) * 0.5f;
			float outerRadius = center;
			float innerRadius = outerRadius * (1f - Mathf.Clamp01(thickness01));

			for (int y = 0; y < resolution; y++)
			{
				for (int x = 0; x < resolution; x++)
				{
					float distance = Mathf.Sqrt((x - center) * (x - center) + (y - center) * (y - center));
					// One-pixel soft edge on both sides keeps the shapes from looking jagged.
					float outer = Mathf.Clamp01(outerRadius - distance);
					float inner = Mathf.Clamp01(distance - innerRadius);
					byte alpha = (byte)(Mathf.Clamp01(Mathf.Min(outer, inner)) * 255f);
					pixels[y * resolution + x] = new Color32(255, 255, 255, alpha);
				}
			}

			return Finish(texture, pixels, resolution, key);
		}

		/// <summary>A plain white square, used for walls, floors, health bars and the truck.</summary>
		public static Sprite Square()
		{
			const string key = "square";
			if (Cache.TryGetValue(key, out Sprite cached) && cached != null)
			{
				return cached;
			}

			const int resolution = 8;
			Texture2D texture = NewTexture(resolution);
			Color32[] pixels = new Color32[resolution * resolution];
			for (int i = 0; i < pixels.Length; i++)
			{
				pixels[i] = new Color32(255, 255, 255, 255);
			}

			return Finish(texture, pixels, resolution, key);
		}

		/// <summary>
		/// A hand-drawn circle: the radius wavers, the line weight varies around it, and it thins to
		/// nothing here and there the way a pen circle does. Used for every ring in the game - the
		/// Burst shockwave, the Charge flash, the Motion Sensor ping and the beacon perimeter.
		///
		/// The drawn circle is made to span exactly one world unit even though the texture is padded
		/// out beyond it. Insetting the circle to leave room for the wobble and then leaving
		/// pixelsPerUnit at the resolution would make every ring a few percent smaller than asked
		/// for, and the beacon ring is the visual statement of an actual gameplay radius.
		/// </summary>
		public static Sprite InkRing(int resolution = 96, float thickness01 = 0.10f,
			float wobble = 0.03f, int seed = 17)
		{
			string key = "inkring_" + resolution + "_" + thickness01.ToString("F2") + "_"
				+ wobble.ToString("F3") + "_" + seed;
			if (Cache.TryGetValue(key, out Sprite cached) && cached != null)
			{
				return cached;
			}

			Texture2D texture = NewTexture(resolution);
			Color32[] pixels = new Color32[resolution * resolution];
			float center = (resolution - 1) * 0.5f;

			// Leave room for the wobble and the fattest part of the line to stay inside the texture.
			float maxHalfWidth = center * thickness01 * 0.5f * 1.45f;
			float radius = center * (1f - wobble) - maxHalfWidth;

			for (int y = 0; y < resolution; y++)
			{
				for (int x = 0; x < resolution; x++)
				{
					float dx = x - center;
					float dy = y - center;
					float distance = Mathf.Sqrt(dx * dx + dy * dy);

					// Sampling noise at (cos, sin) makes it continuous all the way round, with no
					// seam where the angle wraps.
					float angle = Mathf.Atan2(dy, dx);
					float nx = Mathf.Cos(angle) * 0.5f + 0.5f;
					float ny = Mathf.Sin(angle) * 0.5f + 0.5f;

					float waver = (SlicklineNoise.Fbm(nx, ny, 4, 3, seed) - 0.5f) * wobble * center;
					float vary = SlicklineNoise.Fbm(nx, ny, 7, 2, seed + 11);
					float halfWidth = center * thickness01 * 0.5f * (0.55f + 0.90f * vary);

					float d = Mathf.Abs(distance - (radius + waver));
					// The extra vary term lets the stroke fade out entirely in places.
					float alpha = SlicklineNoise.Step(halfWidth, halfWidth * 0.2f, d)
						* (0.55f + 0.45f * vary);

					pixels[y * resolution + x] = new Color32(255, 255, 255, (byte)(alpha * 255f));
				}
			}

			texture.SetPixels32(pixels);
			texture.Apply(false);

			// pixelsPerUnit set from the drawn diameter, not the texture size, so scaling by the
			// wanted diameter gives exactly that.
			Sprite sprite = Sprite.Create(texture, new Rect(0, 0, resolution, resolution),
				new Vector2(0.5f, 0.5f), radius * 2f, 0, SpriteMeshType.FullRect);
			sprite.name = key;
			sprite.hideFlags = HideFlags.DontSave;

			Cache[key] = sprite;
			return sprite;
		}

		/// <summary>
		/// A drawn cone: a wavering contour down both edges, stroked inside, fading toward the tip.
		/// Point at the left edge widening to full height at the right, pivot on that point, so
		/// scaling by (range, width) anchors it at the flamethrower's nozzle.
		/// </summary>
		public static Sprite InkCone(int resolution = 96, int seed = 29)
		{
			string key = "inkcone_" + resolution + "_" + seed;
			if (Cache.TryGetValue(key, out Sprite cached) && cached != null)
			{
				return cached;
			}

			Texture2D texture = NewTexture(resolution);
			Color32[] pixels = new Color32[resolution * resolution];
			float half = (resolution - 1) * 0.5f;
			float lineWidth = resolution * 0.030f;

			for (int y = 0; y < resolution; y++)
			{
				float v = y / (float)resolution;
				for (int x = 0; x < resolution; x++)
				{
					float u = x / (float)resolution;
					float along = x / (float)(resolution - 1);      // 0 at the nozzle, 1 at the tip

					// Edge of the cone, wavering along its length.
					float edge = half * along;
					edge += (SlicklineNoise.Fbm(u, v, 6, 3, seed) - 0.5f) * resolution * 0.045f;
					edge = Mathf.Max(0f, edge);

					float fromAxis = Mathf.Abs(y - half);
					// Flame dissipates, so everything weakens toward the tip.
					float falloff = 1f - along * 0.55f;

					// Contour down both edges, heavier than anything inside it.
					float contour = SlicklineNoise.Step(lineWidth, lineWidth * 0.25f,
						Mathf.Abs(fromAxis - edge));

					// Interior: strokes running along the cone rather than a solid fill.
					float inside = SlicklineNoise.Step(0f, resolution * 0.02f, edge - fromAxis);
					float strokes = SlicklineInk.Hatch(u, v, SlicklineInk.Direction.Horizontal, 14,
						seed + 5, wobble: 0.06f, weight: 0.34f);
					float interior = inside * (0.30f + 0.55f * strokes);

					float alpha = Mathf.Clamp01(Mathf.Max(contour * 0.95f, interior)) * falloff;
					pixels[y * resolution + x] = new Color32(255, 255, 255, (byte)(alpha * 255f));
				}
			}

			texture.SetPixels32(pixels);
			texture.Apply(false);

			Sprite sprite = Sprite.Create(texture, new Rect(0, 0, resolution, resolution),
				new Vector2(0f, 0.5f), resolution, 0, SpriteMeshType.FullRect);
			sprite.name = key;
			sprite.hideFlags = HideFlags.DontSave;

			Cache[key] = sprite;
			return sprite;
		}

		/// <summary>An arrow/triangle pointing +X, used as the Hunter's aim indicator.</summary>
		public static Sprite Arrow(int resolution = 32)
		{
			string key = "arrow_" + resolution;
			if (Cache.TryGetValue(key, out Sprite cached) && cached != null)
			{
				return cached;
			}

			Texture2D texture = NewTexture(resolution);
			Color32[] pixels = new Color32[resolution * resolution];
			float half = (resolution - 1) * 0.5f;

			for (int y = 0; y < resolution; y++)
			{
				for (int x = 0; x < resolution; x++)
				{
					// Triangle: full width at x=0, tapering to a point at x=resolution-1.
					float allowed = half * (1f - x / (float)(resolution - 1));
					byte alpha = Mathf.Abs(y - half) <= allowed ? (byte)255 : (byte)0;
					pixels[y * resolution + x] = new Color32(255, 255, 255, alpha);
				}
			}

			return Finish(texture, pixels, resolution, key);
		}

		/// <summary>
		/// A cone: a point at the left edge widening to full height at the right edge, with its
		/// pivot on that point. Scaling it by (range, width) gives a flamethrower cone anchored at
		/// the nozzle. halfAngleDegrees only affects the generated shape's proportions.
		/// </summary>
		public static Sprite Cone(int resolution = 64)
		{
			string key = "cone_" + resolution;
			if (Cache.TryGetValue(key, out Sprite cached) && cached != null)
			{
				return cached;
			}

			Texture2D texture = NewTexture(resolution);
			Color32[] pixels = new Color32[resolution * resolution];
			float half = (resolution - 1) * 0.5f;

			for (int y = 0; y < resolution; y++)
			{
				for (int x = 0; x < resolution; x++)
				{
					float allowed = half * (x / (float)(resolution - 1));
					float distanceFromAxis = Mathf.Abs(y - half);
					// Soft edges sideways, and fade out towards the tip so the flame looks like
					// it dissipates instead of ending in a hard line.
					float edge = Mathf.Clamp01(allowed - distanceFromAxis);
					float falloff = 1f - (x / (float)(resolution - 1)) * 0.55f;
					pixels[y * resolution + x] = new Color32(255, 255, 255, (byte)(edge * falloff * 255f));
				}
			}

			texture.SetPixels32(pixels);
			texture.Apply(false);

			Sprite sprite = Sprite.Create(texture, new Rect(0, 0, resolution, resolution),
				new Vector2(0f, 0.5f), resolution, 0, SpriteMeshType.FullRect);
			sprite.name = key;
			sprite.hideFlags = HideFlags.DontSave;

			Cache[key] = sprite;
			return sprite;
		}

		private static Texture2D NewTexture(int resolution)
		{
			return new Texture2D(resolution, resolution, TextureFormat.RGBA32, false)
			{
				filterMode = FilterMode.Bilinear,
				wrapMode = TextureWrapMode.Clamp,
				hideFlags = HideFlags.DontSave
			};
		}

		private static Sprite Finish(Texture2D texture, Color32[] pixels, int resolution, string key)
		{
			texture.SetPixels32(pixels);
			texture.Apply(false);

			Sprite sprite = Sprite.Create(texture, new Rect(0, 0, resolution, resolution),
				new Vector2(0.5f, 0.5f), resolution, 0, SpriteMeshType.FullRect);
			sprite.name = key;
			sprite.hideFlags = HideFlags.DontSave;

			Cache[key] = sprite;
			return sprite;
		}
	}
}
