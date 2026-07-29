using System.Collections.Generic;
using UnityEngine;

namespace Slickline
{
	/// <summary>
	/// The arena's surfaces - drawn concrete, riveted plate, hazard paint, soot, light pools and the
	/// oil shader's flow field - generated once at load and cached.
	///
	/// Why generated and not painted: the same reason <see cref="SlicklineShapes"/> gives for its
	/// primitives. Every surface stays in version control as readable code a second developer can
	/// retune, there are no binary assets or meta-file dependencies, and the whole look is one
	/// palette file away from being re-art-directed.
	///
	/// The style is hand-inked: tone quantised into flat plates keyed to the slab grid, shading laid
	/// in as cross-hatch, joints and seams drawn as wobbled ink lines, paper tooth over everything.
	/// <see cref="SlicklineInk"/> holds those primitives and documents the three ways this is easy
	/// to get wrong (arbitrary hatch angles, crossing hatch everywhere, and modulo-based world
	/// strokes).
	///
	/// **Swapping in real art later.** Every surface checks
	/// `Assets/Slickline/Resources/SlicklineArt/&lt;name&gt;` for a sprite of the same name first and
	/// uses it if one exists. Drop in `Asphalt.png`, `Steel.png` or `Hazard.png` imported as a Sprite
	/// with wrap mode Repeat and the generated version is bypassed with no code change. The names are
	/// the constants below. Tiling surfaces are drawn through <see cref="TiledSurface"/>, which sizes
	/// by world units rather than transform scale, so a replacement at any resolution keeps its texel
	/// density. Going hand-drawn makes this seam more useful, not less: a real inked tile drops
	/// straight in.
	///
	/// **Cost.** Roughly 200k pixels across all surfaces, once per scene load, each pixel a handful
	/// of fBm evaluations. Drawing costs more than the smooth version did - hatch and wobbled lines
	/// each add noise samples - so resolutions stay modest: this runs on the main thread, and detail
	/// finer than a stroke width is invisible at a 28-unit-wide camera anyway.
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
		private const int HazardResolution = 128;    // 64 px per world unit; the bands are fine
		private const int GrimeResolution = 160;
		private const int FlowResolution = 128;

		/// <summary>Concrete slab size, in world units. Also the steel panel size.</summary>
		private const float SlabUnits = 4f;

		private static readonly Dictionary<string, Sprite> Cache = new Dictionary<string, Sprite>();
		private static Texture2D _flowTexture;

		#region Surfaces

		/// <summary>
		/// Drawn concrete: flat slab tone, ink expansion joints, hatched grime, stippled pitting,
		/// hairline cracks and rust runs. Tiles seamlessly; meant to be drawn tiled, not stretched.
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

					// Base tone is driven per *slab*, with noise only breaking up the band edges.
					//
					// Quantising a low-frequency noise field instead - the obvious way to get flat
					// drawn tone - produces large flat blobs with hard edges, and the floor reads as
					// camouflage: the eye takes the soft blotch for the subject and ignores the line
					// work on top of it. Keying tone to the slab grid makes the flatness
					// architectural, so quantising it says "poured concrete" instead.
					int slabU = Mathf.FloorToInt(u * units / SlabUnits);
					int slabV = Mathf.FloorToInt(v * units / SlabUnits);
					float slab = SlicklineNoise.Hash(slabU, slabV, 3301);
					float detail = SlicklineNoise.Fbm(u, v, 6, 4, 11);
					Color c = Color.Lerp(SlicklinePalette.ConcreteDark, SlicklinePalette.ConcreteLight,
						SlicklineInk.Posterize(
							SlicklineNoise.Step(0.18f, 0.84f, slab * 0.62f + detail * 0.38f),
							SlicklinePalette.ToneSteps));

					// Grime and old spills, hatched rather than smoothly darkened. Patches are kept
					// small and the threshold tight - broad low-frequency patches of hatch stop
					// reading as shading and start reading as camouflage splotches too.
					float dirt = SlicklineNoise.Fbm(u, v, 7, 4, 233);
					float dark = SlicklineNoise.Step(0.58f, 0.90f, dirt);
					if (dark > 0.02f)
					{
						float h = SlicklineInk.Hatch(u, v, SlicklineInk.Direction.DiagonalUp,
							SlicklinePalette.HatchStrokes, 401);
						// Cross-hatch only in the darkest patches, never everywhere.
						if (dark > 0.62f)
						{
							h = Mathf.Max(h, SlicklineInk.Hatch(u, v,
								SlicklineInk.Direction.DiagonalDown, SlicklinePalette.HatchStrokes, 409));
						}
						c = Color.Lerp(c, SlicklinePalette.Ink,
							h * dark * SlicklinePalette.HatchAmount * 0.75f);
					}

					// Pitting, as stipple marks.
					float pit = SlicklineNoise.Fbm(u, v, 30, 2, 151);
					c = Color.Lerp(c, SlicklinePalette.Ink,
						SlicklineNoise.Step(0.78f, 0.95f, pit) * 0.45f * SlicklinePalette.HatchAmount);

					// Rust weeping downward, hatched along the direction of the run.
					float rust = SlicklineNoise.Fbm(u, v, 2, 9, 4, 907);
					float rustAmount = SlicklineNoise.Step(0.72f, 0.95f, rust);
					if (rustAmount > 0.02f)
					{
						float along = SlicklineInk.Hatch(u, v, SlicklineInk.Direction.Vertical, 30, 911,
							weight: 0.30f);
						c = Color.Lerp(c, SlicklinePalette.ConcreteRust,
							rustAmount * (0.35f + 0.45f * along));
					}

					// Expansion joints, hand-ruled: the coordinates are warped so the line wavers,
					// and its weight varies along it so it thickens, thins and breaks.
					SlicklineInk.Warp(u, v, 0.02f, 61, out float ju, out float jv);
					float jointDistance = Mathf.Min(
						SlicklineNoise.DistanceToGrid(ju * units, SlabUnits),
						SlicklineNoise.DistanceToGrid(jv * units, SlabUnits));
					float ragged = SlicklineNoise.Fbm(u, v, 12, 3, 41);
					c = Color.Lerp(c, SlicklinePalette.Ink,
						SlicklineInk.Line(jointDistance, SlicklinePalette.LineWidth * 1.7f, ragged)
						* 0.85f);

					// Cracks: the thin band where fBm crosses its midpoint, masked to a minority of
					// the slab so the ridge field never closes into loops.
					float ridge = Mathf.Abs(SlicklineNoise.Fbm(u, v, 7, 4, 5501) - 0.5f);
					float crackMask = SlicklineNoise.Step(0.50f, 0.68f,
						SlicklineNoise.Fbm(u, v, 3, 3, 6607));
					c = Color.Lerp(c, SlicklinePalette.Ink,
						(1f - SlicklineNoise.Step(0.004f, 0.016f, ridge)) * crackMask * 0.70f);

					c = SlicklineInk.ApplyPaper(c, u, v);
					c.a = 1f;
					pixels[y * res + x] = c;
				}
			}

			return Finish(pixels, res, units, TextureWrapMode.Repeat, FilterMode.Bilinear, AsphaltName);
		}

		/// <summary>
		/// Drawn steel plate: flat tone, light vertical grain strokes, hatched rust blooms, ink
		/// panel seams and outlined rivets on a one-unit grid. Tiles seamlessly.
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

					float brush = SlicklineNoise.Fbm(u, v, 12, 2, 3, 5);
					Color c = Color.Lerp(SlicklinePalette.SteelDark, SlicklinePalette.SteelLight,
						SlicklineInk.Posterize(SlicklineNoise.Step(0.26f, 0.78f, brush),
							SlicklinePalette.ToneSteps));

					// Grain as vertical strokes, kept deliberately light: at full strength the
					// strokes plus the rust blooms make a steel bar read as a wooden plank.
					c = Color.Lerp(c, SlicklinePalette.Ink,
						SlicklineInk.Hatch(u, v, SlicklineInk.Direction.Vertical,
							SlicklinePalette.HatchStrokes + 8, 313, weight: 0.22f)
						* 0.16f * SlicklinePalette.HatchAmount);

					// Rust: a hatched patch with a stippled core, so it reads as drawn corrosion.
					float rust = SlicklineNoise.Fbm(u, v, 3, 5, 617);
					float bloom = SlicklineNoise.Step(0.58f, 0.80f, rust);
					if (bloom > 0.02f)
					{
						c = Color.Lerp(c, SlicklinePalette.SteelRust, bloom * 0.72f);
						c = Color.Lerp(c, SlicklinePalette.Ink,
							SlicklineNoise.Step(0.74f, 0.92f, rust)
							* SlicklineInk.Hatch(u, v, SlicklineInk.Direction.DiagonalDown, 30, 631)
							* 0.55f);
					}

					// Panel seams and rivets, both hand-ruled.
					SlicklineInk.Warp(u, v, 0.018f, 71, out float su, out float sv);
					float seamDistance = Mathf.Min(
						SlicklineNoise.DistanceToGrid(su * units, SlabUnits),
						SlicklineNoise.DistanceToGrid(sv * units, SlabUnits));
					float ragged = SlicklineNoise.Fbm(u, v, 14, 3, 73);
					c = Color.Lerp(c, SlicklinePalette.Ink,
						SlicklineInk.Line(seamDistance, SlicklinePalette.LineWidth * 1.5f, ragged));

					// Rivets: a drawn circle with a light centre, not a shaded dome. Larger than the
					// shaded version needed to be - a drawn rivet has to survive being a few pixels
					// across, and rivets are what say "plate" once the grain is dialled back.
					float rivetU = (su * units) - Mathf.Floor(su * units) - 0.5f;
					float rivetV = (sv * units) - Mathf.Floor(sv * units) - 0.5f;
					float rivetDistance = Mathf.Sqrt(rivetU * rivetU + rivetV * rivetV);
					c = Color.Lerp(c, SlicklinePalette.Ink,
						SlicklineNoise.Step(0.170f, 0.135f, rivetDistance) * 0.95f);
					c = Color.Lerp(c, SlicklinePalette.SteelLight,
						SlicklineNoise.Step(0.128f, 0.075f, rivetDistance) * 0.85f);

					c = SlicklineInk.ApplyPaper(c, u, v);
					c.a = 1f;
					pixels[y * res + x] = c;
				}
			}

			return Finish(pixels, res, units, TextureWrapMode.Repeat, FilterMode.Bilinear, SteelName);
		}

		/// <summary>
		/// Hand-painted caution stripes: the bands waver, the paint is scuffed, and the alpha channel
		/// carries the wear so the plate underneath shows through where it has gone. Tiles seamlessly.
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

					// Warped before banding, so the stripes were painted by hand rather than masked.
					// (u + v) shifts by a whole number of bands at the tile edge, so it still wraps.
					SlicklineInk.Warp(u, v, 0.035f, 131, out float wu, out float wv);
					float band = (wu + wv) * 4f;
					band -= Mathf.Floor(band);
					Color c = band < 0.5f ? SlicklinePalette.HazardYellow : SlicklinePalette.Ink;

					float wear = SlicklineNoise.Fbm(u, v, 6, 4, 1201);
					c = Color.Lerp(c, SlicklinePalette.Paper,
						SlicklineNoise.Step(0.58f, 0.88f, wear) * 0.45f);
					c = Color.Lerp(c, SlicklinePalette.Ink,
						SlicklineInk.Hatch(u, v, SlicklineInk.Direction.DiagonalDown, 26, 1207,
							weight: 0.28f) * 0.30f * SlicklinePalette.HatchAmount);

					float alpha = 1f - SlicklineNoise.Step(0.76f, 0.96f, wear) * 0.55f;

					c = SlicklineInk.ApplyPaper(c, u, v, 0.5f);
					c.a = alpha;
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
		/// This is what stops a tiled floor from reading as a tiled floor. The tile repeats every 8
		/// units; this does not repeat at all, so its large-scale variation breaks the stamp up and
		/// gives the arena landmarks two players can refer to.
		///
		/// Deliberately a smooth wash rather than hatched, unlike every other surface here. It is
		/// authored at roughly 3.6 px per world unit so it can cover the arena without a
		/// quarter-million-pixel generation cost, and a stroke at that scale would be two pixels
		/// wide and alias into noise. A flat wash over line work is honest to the style anyway - it
		/// is what a wash is for - and it is kept weak so the drawn floor stays the subject.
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

					float soot = SlicklineNoise.Step(0.56f, 0.90f,
						SlicklineNoise.Fbm(u, v, 4, 4, 2207));
					float lamp = SlicklineNoise.Step(0.62f, 0.95f,
						SlicklineNoise.Fbm(u, v, 2, 3, 3803));

					float darkAlpha = soot * 0.22f;
					float lightAlpha = lamp * 0.15f;
					float total = darkAlpha + lightAlpha;

					// Both layers live in one sprite so a single alpha-blended draw can darken and
					// brighten. An additive pass for the lights would need a second material.
					Color c = total > 0.0001f
						? Color.Lerp(SlicklinePalette.Ink, SlicklinePalette.WorkLight,
							lightAlpha / total)
						: SlicklinePalette.Ink;
					c.a = Mathf.Clamp01(total);

					pixels[y * res + x] = c;
				}
			}

			// pixelsPerUnit set so the sprite is exactly worldSize across: this one is stretched over
			// the arena, not tiled.
			return Finish(pixels, res, worldSize, TextureWrapMode.Clamp, FilterMode.Bilinear, key);
		}

		#endregion

		#region Lighting helpers

		/// <summary>
		/// A soft radial falloff, white with a squared alpha ramp. Used for light pools under beacons
		/// and the truck, where a hard-edged disc would read as a decal.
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
		/// Edge-of-frame falloff, transparent in the middle and opaque at the corners. Stretched over
		/// the camera view by <see cref="ArenaAtmosphere"/>; stretching a square ramp to a non-square
		/// view turns the circle into the ellipse the framing wants.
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
					float a = SlicklineNoise.Step(0.72f, 1.42f, d);
					pixels[y * resolution + x] = new Color(tint.r, tint.g, tint.b, a);
				}
			}

			return Finish(pixels, resolution, 1f, TextureWrapMode.Clamp, FilterMode.Bilinear, key);
		}

		#endregion

		#region Oil flow field

		/// <summary>
		/// The noise field the oil shader draws with: R coarse and G fine, used to warp the sheen
		/// strokes so they waver, and B a slow field that masks where the sheen appears at all.
		/// Repeats, because the shader samples it far outside 0-1.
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
		/// Order matters: the cache is checked first so the Resources probe happens once per surface
		/// per session rather than on every call. Surfaces are re-requested whenever a TiledSurface
		/// applies itself - including from OnValidate while someone drags a value in the inspector -
		/// and a failed Resources.Load on each of those is pure waste. An override found here is
		/// cached under the same key, so it is only loaded once too.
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
