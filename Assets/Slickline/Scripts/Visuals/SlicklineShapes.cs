using System.Collections.Generic;
using UnityEngine;

namespace Slickline
{
	/// <summary>
	/// Procedural sprites (filled discs, rings, squares) generated once and cached.
	///
	/// The brief rules out art, and hunting for placeholder PNGs would leave the project with
	/// meta-file dependencies a second developer can't regenerate. Generating a handful of small
	/// textures at load costs nothing and keeps every visual in the repo as code.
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

		/// <summary>
		/// A disc with a soft radial falloff, for particles and shadows. A hard-edged disc makes
		/// every particle read as a coin; the quadratic falloff here lets overlapping additive
		/// puffs merge into one volume.
		/// </summary>
		public static Sprite SoftDisc(int resolution = 64)
		{
			string key = "softdisc_" + resolution;
			if (Cache.TryGetValue(key, out Sprite cached) && cached != null)
			{
				return cached;
			}

			Texture2D texture = NewTexture(resolution);
			Color32[] pixels = new Color32[resolution * resolution];
			float center = (resolution - 1) * 0.5f;

			for (int y = 0; y < resolution; y++)
			{
				for (int x = 0; x < resolution; x++)
				{
					float distance = Mathf.Sqrt((x - center) * (x - center) + (y - center) * (y - center));
					float t = Mathf.Clamp01(1f - distance / center);
					byte alpha = (byte)(t * t * 255f);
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
		/// A flat floor panel with grid lines, one texel-cell per world unit. Gives the arena a
		/// sense of scale and speed without needing a texture asset.
		/// </summary>
		public static Sprite GridPanel(int cells, int pixelsPerCell, Color background, Color line)
		{
			string key = "grid_" + cells + "_" + pixelsPerCell;
			if (Cache.TryGetValue(key, out Sprite cached) && cached != null)
			{
				return cached;
			}

			int resolution = cells * pixelsPerCell;
			Texture2D texture = NewTexture(resolution);
			texture.filterMode = FilterMode.Point;
			Color32[] pixels = new Color32[resolution * resolution];

			Color32 backgroundColor = background;
			Color32 lineColor = line;

			for (int y = 0; y < resolution; y++)
			{
				bool lineRow = y % pixelsPerCell == 0;
				for (int x = 0; x < resolution; x++)
				{
					bool lineColumn = x % pixelsPerCell == 0;
					pixels[y * resolution + x] = (lineRow || lineColumn) ? lineColor : backgroundColor;
				}
			}

			texture.SetPixels32(pixels);
			texture.Apply(false);

			// pixelsPerUnit = pixelsPerCell so one grid cell is exactly one world unit.
			Sprite sprite = Sprite.Create(texture, new Rect(0, 0, resolution, resolution),
				new Vector2(0.5f, 0.5f), pixelsPerCell, 0, SpriteMeshType.FullRect);
			sprite.name = key;
			sprite.hideFlags = HideFlags.DontSave;

			Cache[key] = sprite;
			return sprite;
		}

		/// <summary>
		/// A horizontal alpha ramp: opaque white at the left edge, transparent at the right. Used
		/// for the HUD's screen-edge glow, which flashes on the side of the player being hit -
		/// mirroring it for the right-hand player is a negative X scale rather than a second sprite.
		/// </summary>
		public static Sprite EdgeGradient(int resolution = 64)
		{
			string key = "edge_" + resolution;
			if (Cache.TryGetValue(key, out Sprite cached) && cached != null)
			{
				return cached;
			}

			Texture2D texture = NewTexture(resolution);
			Color32[] pixels = new Color32[resolution * resolution];

			for (int x = 0; x < resolution; x++)
			{
				float fade = Mathf.Clamp01(1f - x / (float)(resolution - 1));
				// Squared, so the glow hugs the edge instead of washing across the play area.
				byte alpha = (byte)(fade * fade * 255f);
				for (int y = 0; y < resolution; y++)
				{
					pixels[y * resolution + x] = new Color32(255, 255, 255, alpha);
				}
			}

			return Finish(texture, pixels, resolution, key);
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
