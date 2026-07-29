using System.Collections.Generic;
using UnityEngine;

namespace Slickline
{
	/// <summary>
	/// The arena's surfaces - damp concrete, riveted steel, hazard paint, soot, light pools and
	/// the oil shader's flow field - generated once at load and cached.
	///
	/// Why generated and not painted: the same reason <see cref="SlicklineShapes"/> gives for its
	/// primitives. Every surface stays in version control as readable code a second developer can
	/// retune, there are no binary assets or meta-file dependencies, and the whole look is one
	/// palette file away from being re-art-directed. The tradeoff is honest - this reaches
	/// "stylised grime", not photographic - so there is a seam for real art below.
	///
	/// **Swapping in real art later.** Every surface checks
	/// `Assets/Slickline/Resources/SlicklineArt/&lt;name&gt;` for a sprite of the same name first
	/// and uses it if one exists. Drop in `Asphalt.png`, `Steel.png` or `Hazard.png` imported as
	/// a Sprite with wrap mode Repeat and the generated version is bypassed with no code change.
	/// The names are the constants below. Tiling surfaces are drawn through
	/// <see cref="TiledSurface"/>, which sizes by world units rather than transform scale, so a
	/// replacement at any resolution keeps its texel density.
	///
	/// **Cost.** Roughly 200k pixels across all surfaces, each a handful of fBm evaluations, once
	/// per scene load. That is tens of milliseconds, paid at the same moment as the rest of the
	/// scene setup. Resolutions are deliberately modest for that reason: this runs on the main
	/// thread, and a 1024px asphalt tile would be a visible hitch for detail nobody sees at a
	/// 28-unit-wide camera.
	/// </summary>
	public static class SlicklineTextures
	{
		public const string AsphaltName = "Asphalt";
		public const string SteelName = "Steel";
		public const string HazardName = "Hazard";
		public const string GrimeName = "Grime";
		public const string GlowName = "Glow";
		public const string VignetteName = "Vignette";

		/// <summary>Folder under a Resources directory searched for hand-authored replacements.</summary>
		private const string ArtOverrideFolder = "SlicklineArt/";

		// World size of one tile. Slabs and panels are laid out against these, so changing one
		// changes the apparent scale of the whole arena.
		public const float AsphaltTileUnits = 8f;
		public const float SteelTileUnits = 8f;
		public const float HazardTileUnits = 2f;

		private const int AsphaltResolution = 256;   // 32 px per world unit
		private const int SteelResolution = 256;
		private const int HazardResolution = 96;     // 48 px per world unit
		private const int GrimeResolution = 160;
		private const int FlowResolution = 128;

		/// <summary>Concrete slab size, in world units. Also the steel panel size.</summary>
		private const float SlabUnits = 4f;

		private static readonly Dictionary<string, Sprite> Cache = new Dictionary<string, Sprite>();
		private static Texture2D _flowTexture;

		#region Surfaces

		/// <summary>
		/// Damp, pitted concrete with expansion joints, gravel, hairline cracks, dried spill
		/// staining and rust runs. Tiles seamlessly; meant to be drawn tiled, not stretched.
		/// </summary>
		public static Sprite Asphalt()
		{
			if (TryGet(AsphaltName, AsphaltName, out Sprite cached))
			{
				return cached;
			}

			const int res = AsphaltResolution;
			const float units = AsphaltTileUnits;
			Color32[] pixels = new Color32[res * res];

			for (int y = 0; y < res; y++)
			{
				float v = y / (float)res;
				for (int x = 0; x < res; x++)
				{
					float u = x / (float)res;

					// Broad patchiness: separate pours, old repairs, standing damp.
					float patch = SlicklineNoise.Fbm(u, v, 2, 5, 11);
					Color c = Color.Lerp(SlicklinePalette.AsphaltDark, SlicklinePalette.AsphaltLight,
						SlicklineNoise.Step(0.30f, 0.74f, patch));

					// Per-slab tone. Without this every slab is identical and the floor reads as
					// one repeating stamp however good the noise layered on top of it is.
					int slabU = Mathf.FloorToInt(u * units / SlabUnits);
					int slabV = Mathf.FloorToInt(v * units / SlabUnits);
					float tone = (SlicklineNoise.Hash(slabU, slabV, 3301) - 0.5f) * 0.055f;
					c.r += tone;
					c.g += tone;
					c.b += tone;

					// Aggregate in two passes: coherent gravel chips, then finer pitting.
					// Thresholded clumps rather than per-texel dots, because single-texel speckle
					// sparkles and crawls the moment the camera moves.
					float gravel = SlicklineNoise.Fbm(u, v, 22, 3, 71);
					c = Color.Lerp(c, SlicklinePalette.AsphaltGrit,
						SlicklineNoise.Step(0.66f, 0.86f, gravel) * 0.42f);
					c = Color.Lerp(c, SlicklinePalette.AsphaltDark,
						SlicklineNoise.Step(0.58f, 0.26f, gravel) * 0.45f);

					float pit = SlicklineNoise.Fbm(u, v, 44, 2, 151);
					c = Color.Lerp(c, SlicklinePalette.AsphaltJoint,
						SlicklineNoise.Step(0.72f, 0.94f, pit) * 0.40f);
					c = Color.Lerp(c, SlicklinePalette.AsphaltGrit,
						SlicklineNoise.Step(0.30f, 0.10f, pit) * 0.22f);

					// Hairline cracks: the thin band where fBm crosses its midpoint. Masked to a
					// minority of the slab - an unmasked ridge field closes into loops and the
					// floor turns into camouflage.
					float ridge = Mathf.Abs(SlicklineNoise.Fbm(u, v, 7, 4, 5501) - 0.5f);
					float crackMask = SlicklineNoise.Step(0.52f, 0.68f,
						SlicklineNoise.Fbm(u, v, 3, 3, 6607));
					c = Color.Lerp(c, SlicklinePalette.AsphaltJoint,
						(1f - SlicklineNoise.Step(0.006f, 0.018f, ridge)) * crackMask * 0.45f);

					// Long-dried spill staining, warm-dark and blotchy.
					float stain = SlicklineNoise.Fbm(u, v, 4, 5, 233);
					c = Color.Lerp(c, SlicklinePalette.AsphaltStain,
						SlicklineNoise.Step(0.54f, 0.82f, stain) * 0.70f);

					// Rust weeping downward from somewhere off-frame. Stretched hard on v so it
					// reads as a run, and desaturated so it never becomes orange bars.
					float rust = SlicklineNoise.Fbm(u, v, 2, 9, 4, 907);
					c = Color.Lerp(c, SlicklinePalette.AsphaltRust,
						SlicklineNoise.Step(0.74f, 0.96f, rust) * 0.34f);

					// Expansion joints. Narrow and fairly hard-edged: a soft wide joint reads as
					// grout haze rather than a cut in the slab.
					float jointDistance = Mathf.Min(
						SlicklineNoise.DistanceToGrid(u * units, SlabUnits),
						SlicklineNoise.DistanceToGrid(v * units, SlabUnits));
					float wear = SlicklineNoise.Fbm(u, v, 12, 3, 41);
					float joint = SlicklineNoise.Step(0.055f, 0.018f, jointDistance)
						* (0.55f + 0.45f * wear);
					c = Color.Lerp(c, SlicklinePalette.AsphaltJoint, joint * 0.70f);

					c.a = 1f;
					pixels[y * res + x] = c;
				}
			}

			return Finish(pixels, res, units, TextureWrapMode.Repeat, FilterMode.Bilinear, AsphaltName);
		}

		/// <summary>
		/// Rolled steel plate: vertical brush grain, panel seams, rust blooms with pitted cores,
		/// and rivets on a one-unit grid. Tiles seamlessly.
		/// </summary>
		public static Sprite Steel()
		{
			if (TryGet(SteelName, SteelName, out Sprite cached))
			{
				return cached;
			}

			const int res = SteelResolution;
			const float units = SteelTileUnits;
			Color32[] pixels = new Color32[res * res];

			for (int y = 0; y < res; y++)
			{
				float v = y / (float)res;
				for (int x = 0; x < res; x++)
				{
					float u = x / (float)res;

					// Brush grain: lattice compressed on u and stretched on v, so the grain runs
					// vertically the way rolled plate does.
					float brush = SlicklineNoise.Fbm(u, v, 16, 2, 3, 5);
					Color c = Color.Lerp(SlicklinePalette.SteelDark, SlicklinePalette.SteelLight,
						SlicklineNoise.Step(0.26f, 0.78f, brush));

					// Tool marks on top of the brush, same direction.
					float fine = SlicklineNoise.Fbm(u, v, 48, 3, 2, 313);
					c = Color.Lerp(c, SlicklinePalette.SteelLight,
						SlicklineNoise.Step(0.66f, 0.94f, fine) * 0.26f);
					c = Color.Lerp(c, SlicklinePalette.SteelDark,
						SlicklineNoise.Step(0.60f, 0.22f, fine) * 0.30f);

					// Rust: a pitted core inside a wider stain, thresholded high so it stays
					// occasional. Desaturated on purpose - saturated rust on a repeating tile
					// stops reading as corrosion and starts reading as paint stripes.
					float rust = SlicklineNoise.Fbm(u, v, 3, 5, 617);
					c = Color.Lerp(c, SlicklinePalette.SteelRust,
						SlicklineNoise.Step(0.62f, 0.80f, rust) * 0.62f);
					c = Color.Lerp(c, SlicklinePalette.SteelRustDeep,
						SlicklineNoise.Step(0.76f, 0.92f, rust) * 0.68f);

					// Panel seams.
					float seam = Mathf.Max(
						SlicklineNoise.Step(0.045f, 0.012f,
							SlicklineNoise.DistanceToGrid(u * units, SlabUnits)),
						SlicklineNoise.Step(0.045f, 0.012f,
							SlicklineNoise.DistanceToGrid(v * units, SlabUnits)));
					c = Color.Lerp(c, SlicklinePalette.SteelSeam, seam * 0.80f);

					// Rivets on a one-unit grid, lit from the top-left and shadowed opposite.
					// The directional shading is what makes them read as domes instead of dots -
					// and what makes a flat bar read as plate at all.
					float rivetU = (u * units) - Mathf.Floor(u * units) - 0.5f;
					float rivetV = (v * units) - Mathf.Floor(v * units) - 0.5f;
					float rivetDistance = Mathf.Sqrt(rivetU * rivetU + rivetV * rivetV);
					float head = SlicklineNoise.Step(0.115f, 0.075f, rivetDistance);
					if (head > 0f)
					{
						float lit = Mathf.Clamp01(0.5f + (rivetV - rivetU) * 0.7f / 0.22f);
						c = Color.Lerp(c,
							Color.Lerp(SlicklinePalette.RivetShadow, SlicklinePalette.RivetHighlight, lit),
							head * 0.85f);
					}

					c.a = 1f;
					pixels[y * res + x] = c;
				}
			}

			return Finish(pixels, res, units, TextureWrapMode.Repeat, FilterMode.Bilinear, SteelName);
		}

		/// <summary>
		/// Diagonal caution stripes, scuffed and part worn away - the alpha channel carries the
		/// wear, so this can be laid over steel and let the plate show through where the paint
		/// has gone. Tiles seamlessly.
		/// </summary>
		public static Sprite Hazard()
		{
			if (TryGet(HazardName, HazardName, out Sprite cached))
			{
				return cached;
			}

			const int res = HazardResolution;
			Color32[] pixels = new Color32[res * res];

			for (int y = 0; y < res; y++)
			{
				float v = y / (float)res;
				for (int x = 0; x < res; x++)
				{
					float u = x / (float)res;

					// (u + v) shifts by a whole number of bands at the tile edge, so the diagonal
					// wraps in both directions.
					float band = (u + v) * 4f;
					band -= Mathf.Floor(band);
					Color c = band < 0.5f ? SlicklinePalette.HazardYellow : SlicklinePalette.HazardDark;

					float wear = SlicklineNoise.Fbm(u, v, 6, 4, 1201);
					float grime = SlicklineNoise.Fbm(u, v, 24, 2, 77);
					c = Color.Lerp(c, SlicklinePalette.PaintWorn,
						SlicklineNoise.Step(0.55f, 0.85f, wear) * 0.55f);
					c = Color.Lerp(c, SlicklinePalette.PaintGrime,
						SlicklineNoise.Step(0.68f, 0.95f, grime) * 0.35f);

					c.a = 1f - SlicklineNoise.Step(0.74f, 0.95f, wear) * 0.55f;
					pixels[y * res + x] = c;
				}
			}

			return Finish(pixels, res, HazardTileUnits, TextureWrapMode.Repeat, FilterMode.Bilinear,
				HazardName);
		}

		/// <summary>
		/// One soft layer stretched across the whole arena: soot and standing damp darkening some
		/// areas, dim warm work-light pools lifting others.
		///
		/// This is what stops a tiled floor from reading as a tiled floor. The tile repeats every
		/// 8 units; this does not repeat at all, so the large-scale variation it adds breaks the
		/// stamp up and gives the arena landmarks that help two players describe where they are.
		/// </summary>
		public static Sprite Grime(float worldSize)
		{
			string key = GrimeName + "_" + worldSize.ToString("F1");
			if (TryGet(key, GrimeName, out Sprite cached))
			{
				return cached;
			}

			const int res = GrimeResolution;
			Color32[] pixels = new Color32[res * res];

			for (int y = 0; y < res; y++)
			{
				float v = y / (float)res;
				for (int x = 0; x < res; x++)
				{
					float u = x / (float)res;

					float soot = SlicklineNoise.Step(0.48f, 0.86f, SlicklineNoise.Fbm(u, v, 3, 4, 2207));
					float lamp = SlicklineNoise.Step(0.62f, 0.95f, SlicklineNoise.Fbm(u, v, 2, 3, 3803));

					float darkAlpha = soot * 0.34f;
					float lightAlpha = lamp * 0.20f;
					float total = darkAlpha + lightAlpha;

					// Both layers live in one sprite so a single alpha-blended draw can darken and
					// brighten. An additive pass for the lights would need a second material.
					Color c = total > 0.0001f
						? Color.Lerp(SlicklinePalette.ArenaGrime, SlicklinePalette.WorkLight,
							lightAlpha / total)
						: SlicklinePalette.ArenaGrime;
					c.a = Mathf.Clamp01(total);

					pixels[y * res + x] = c;
				}
			}

			// pixelsPerUnit set so the sprite is exactly worldSize across: this one is stretched
			// over the arena, not tiled.
			return Finish(pixels, res, worldSize, TextureWrapMode.Clamp, FilterMode.Bilinear, key);
		}

		#endregion

		#region Lighting helpers

		/// <summary>
		/// A soft radial falloff, white with a squared alpha ramp. Used for light pools under
		/// beacons and the truck, where a hard-edged disc would read as a decal.
		/// </summary>
		public static Sprite Glow(int resolution = 96)
		{
			string key = GlowName + "_" + resolution;
			if (TryGet(key, GlowName, out Sprite cached))
			{
				return cached;
			}

			Color32[] pixels = new Color32[resolution * resolution];
			float center = (resolution - 1) * 0.5f;

			for (int y = 0; y < resolution; y++)
			{
				for (int x = 0; x < resolution; x++)
				{
					float dx = (x - center) / center;
					float dy = (y - center) / center;
					float d = Mathf.Clamp01(Mathf.Sqrt(dx * dx + dy * dy));
					float a = (1f - d) * (1f - d);
					pixels[y * resolution + x] = new Color32(255, 255, 255, (byte)(a * 255f));
				}
			}

			return Finish(pixels, resolution, 1f, TextureWrapMode.Clamp, FilterMode.Bilinear, key);
		}

		/// <summary>
		/// Edge-of-frame falloff, transparent in the middle and opaque at the corners. Stretched
		/// over the camera view by <see cref="ArenaAtmosphere"/>; stretching a square ramp to a
		/// non-square view turns the circle into the ellipse the framing wants.
		/// </summary>
		public static Sprite Vignette(int resolution = 128)
		{
			string key = VignetteName + "_" + resolution;
			if (TryGet(key, VignetteName, out Sprite cached))
			{
				return cached;
			}

			Color32[] pixels = new Color32[resolution * resolution];
			float center = (resolution - 1) * 0.5f;
			Color tint = SlicklinePalette.Vignette;

			for (int y = 0; y < resolution; y++)
			{
				for (int x = 0; x < resolution; x++)
				{
					float dx = (x - center) / center;
					float dy = (y - center) / center;
					// 1.0 at the edge midpoints, ~1.41 in the corners.
					float d = Mathf.Sqrt(dx * dx + dy * dy);
					float a = SlicklineNoise.Step(0.70f, 1.40f, d);
					pixels[y * resolution + x] = new Color(tint.r, tint.g, tint.b, a);
				}
			}

			return Finish(pixels, resolution, 1f, TextureWrapMode.Clamp, FilterMode.Bilinear, key);
		}

		#endregion

		#region Oil flow field

		/// <summary>
		/// The three-channel noise field the oil shader scrolls for its thin-film sheen:
		/// R coarse, G fine, B a slow modulation of how shiny each patch is. Repeats, because the
		/// shader samples it far outside 0-1.
		/// </summary>
		public static Texture2D OilFlowTexture()
		{
			if (_flowTexture != null)
			{
				return _flowTexture;
			}

			const int res = FlowResolution;
			Color32[] pixels = new Color32[res * res];

			for (int y = 0; y < res; y++)
			{
				float v = y / (float)res;
				for (int x = 0; x < res; x++)
				{
					float u = x / (float)res;
					pixels[y * res + x] = new Color32(
						(byte)(SlicklineNoise.Fbm(u, v, 3, 4, 4441) * 255f),
						(byte)(SlicklineNoise.Fbm(u, v, 9, 4, 8821) * 255f),
						(byte)(SlicklineNoise.Fbm(u, v, 6, 3, 1337) * 255f),
						255);
				}
			}

			_flowTexture = new Texture2D(res, res, TextureFormat.RGBA32, false)
			{
				name = "SlicklineOilFlow",
				filterMode = FilterMode.Bilinear,
				wrapMode = TextureWrapMode.Repeat,
				hideFlags = HideFlags.DontSave
			};
			_flowTexture.SetPixels32(pixels);
			_flowTexture.Apply(false);

			return _flowTexture;
		}

		#endregion

		#region Internals

		/// <summary>
		/// Cache lookup, falling back to a hand-authored replacement from Resources.
		///
		/// Order matters: the cache is checked first so the Resources probe happens once per
		/// surface per session rather than on every call. Surfaces are re-requested whenever a
		/// TiledSurface applies itself - including from OnValidate while someone drags a value in
		/// the inspector - and a failed Resources.Load on each of those is pure waste. An override
		/// found here is cached under the same key, so it is only loaded once too.
		/// </summary>
		private static bool TryGet(string key, string overrideName, out Sprite sprite)
		{
			if (Cache.TryGetValue(key, out sprite) && sprite != null)
			{
				return true;
			}

			// Resources.Load returns null rather than throwing when the folder doesn't exist.
			sprite = Resources.Load<Sprite>(ArtOverrideFolder + overrideName);
			if (sprite != null)
			{
				Cache[key] = sprite;
				return true;
			}

			return false;
		}

		private static Sprite Finish(Color32[] pixels, int resolution, float worldUnits,
			TextureWrapMode wrapMode, FilterMode filterMode, string key)
		{
			Texture2D texture = new Texture2D(resolution, resolution, TextureFormat.RGBA32, false)
			{
				name = "Slickline" + key,
				filterMode = filterMode,
				wrapMode = wrapMode,
				hideFlags = HideFlags.DontSave
			};
			texture.SetPixels32(pixels);
			texture.Apply(false);

			// pixelsPerUnit chosen so the sprite measures exactly worldUnits across, which is what
			// lets TiledSurface size things in world units and keep texel density constant.
			float pixelsPerUnit = resolution / Mathf.Max(0.0001f, worldUnits);
			Sprite sprite = Sprite.Create(texture, new Rect(0, 0, resolution, resolution),
				new Vector2(0.5f, 0.5f), pixelsPerUnit, 0, SpriteMeshType.FullRect);
			sprite.name = key;
			sprite.hideFlags = HideFlags.DontSave;

			Cache[key] = sprite;
			return sprite;
		}

		#endregion
	}
}
