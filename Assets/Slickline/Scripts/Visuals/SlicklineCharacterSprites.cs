using System.Collections.Generic;
using UnityEngine;

namespace Slickline
{
	/// <summary>
	/// The two character sprites, drawn in code at load - same policy as SlicklineShapes, same
	/// reason: the project ships no art it cannot regenerate, and no asset pack in the project has
	/// a 3/4-view character that fits a night-time industrial depot (Deadline's figure is drawn
	/// from directly above, which billboards as the top of a head; Grasslands ships vikings).
	///
	/// Both are drawn onto a 96x96 canvas at 96 PPU (one world unit tall) with a dark outline,
	/// flat fills and one light band from the top-left, matching the depot's lighting direction.
	/// The Hunter is a fire-crew figure: helmet, visor, sealed suit, shoulder tank. The Slick is
	/// what it is in the fiction - a blob of the same near-black oil the field renders, with a
	/// glossy rim and two glowing eyes, so the character and the surface it hides in read as one
	/// substance.
	/// </summary>
	public static class SlicklineCharacterSprites
	{
		private const int Size = 96;

		private static readonly Dictionary<string, Sprite> Cache = new Dictionary<string, Sprite>();

		private static readonly Color32 Outline = new Color32(16, 12, 20, 255);

		#region Hunter

		public static Sprite Hunter()
		{
			if (Cache.TryGetValue("hunter", out Sprite cached) && cached != null)
			{
				return cached;
			}

			Color32[] pixels = NewCanvas();

			// Palette: suit a step deeper than the HUD's hunter orange so the role colour on the
			// base disc still reads as the brighter accent; helmet pale, visor cold and dark.
			Color32 suit = new Color32(196, 92, 40, 255);
			Color32 suitShade = new Color32(150, 66, 30, 255);
			Color32 suitLight = new Color32(228, 120, 58, 255);
			Color32 helmet = new Color32(214, 206, 184, 255);
			Color32 helmetShade = new Color32(168, 160, 138, 255);
			Color32 visor = new Color32(48, 66, 88, 255);
			Color32 visorGlint = new Color32(120, 160, 196, 255);
			Color32 tank = new Color32(126, 130, 140, 255);
			Color32 tankShade = new Color32(92, 96, 106, 255);
			Color32 boots = new Color32(52, 44, 48, 255);

			// Boots: two stubs under the suit.
			FillRect(pixels, 30, 6, 14, 10, boots);
			FillRect(pixels, 52, 6, 14, 10, boots);

			// Shoulder tank first, so the suit overlaps it: a cylinder peeking out on the right.
			FillRect(pixels, 62, 26, 16, 34, tank);
			FillRect(pixels, 70, 26, 8, 34, tankShade);
			FillRect(pixels, 64, 60, 12, 6, tankShade);   // valve cap

			// Suit body: a rounded slab from the boots to the shoulders.
			FillRoundedRect(pixels, 24, 12, 48, 46, 10, suit);
			// Shading: right third in shadow, a light band down the left.
			FillRectMasked(pixels, 52, 12, 20, 46, suitShade, suit);
			FillRectMasked(pixels, 28, 14, 8, 42, suitLight, suit);
			// Belt line and two hazard stripes so the suit reads as gear rather than a jumper.
			FillRect(pixels, 26, 28, 44, 4, suitShade);
			FillRect(pixels, 26, 33, 44, 3, new Color32(228, 190, 70, 255));

			// Helmet: a dome sitting on the shoulders.
			FillRoundedRect(pixels, 28, 54, 40, 32, 14, helmet);
			FillRectMasked(pixels, 54, 54, 14, 32, helmetShade, helmet);

			// Visor: a wide dark band across the dome, with one glint pixel-block top-left.
			FillRoundedRect(pixels, 32, 60, 32, 14, 6, visor);
			FillRect(pixels, 35, 68, 8, 4, visorGlint);

			OutlineOpaque(pixels);
			return Finish(pixels, "hunter");
		}

		#endregion

		#region Slick

		public static Sprite Slick()
		{
			if (Cache.TryGetValue("slick", out Sprite cached) && cached != null)
			{
				return cached;
			}

			Color32[] pixels = NewCanvas();

			// Same family as the oil field's colours, one step lighter so the monster still has a
			// silhouette while standing in its own slick.
			Color32 body = new Color32(38, 30, 58, 255);
			Color32 bodyDark = new Color32(24, 18, 38, 255);
			Color32 rim = new Color32(120, 96, 200, 255);
			Color32 eye = new Color32(228, 214, 255, 255);
			Color32 eyeCore = new Color32(255, 252, 255, 255);

			// Blob silhouette: a tall dome whose radius wobbles with a fixed-seed sine mix, so the
			// outline is lumpy but identical on every machine. Fatter at the base - it is a heap
			// of liquid, not a balloon.
			Vector2 centre = new Vector2(48f, 40f);
			for (int y = 0; y < Size; y++)
			{
				for (int x = 0; x < Size; x++)
				{
					Vector2 delta = new Vector2(x - centre.x, (y - centre.y) * 1.25f);
					float angle = Mathf.Atan2(delta.y, delta.x);
					float wobble = 1f
						+ 0.10f * Mathf.Sin(angle * 3f + 0.9f)
						+ 0.07f * Mathf.Sin(angle * 5f + 2.3f);
					// Wider below the waterline: blend the radius up as the row drops.
					float squat = y < centre.y ? 1f + (centre.y - y) / centre.y * 0.28f : 1f;
					float radius = 34f * wobble * squat;

					if (delta.magnitude > radius)
					{
						continue;
					}

					// Vertical shade: darker toward the base, and a lit rim on the upper-left edge.
					float edge01 = delta.magnitude / radius;
					bool lowerHalf = y < centre.y - 4f;
					Color32 fill = lowerHalf ? bodyDark : body;
					if (edge01 > 0.82f && delta.x < 4f && delta.y > -6f)
					{
						fill = rim;
					}

					pixels[y * Size + x] = fill;
				}
			}

			// Drips: hanging bumps under the base line, so the bottom edge reads as liquid.
			FillRect(pixels, 30, 6, 8, 12, bodyDark);
			FillRect(pixels, 46, 3, 7, 15, bodyDark);
			FillRect(pixels, 62, 8, 6, 10, bodyDark);

			// Gloss: one bright arc high on the left shoulder - the same "wet" cue the oil
			// shader's sheen gives the field.
			FillRect(pixels, 32, 62, 12, 5, rim);
			FillRect(pixels, 30, 58, 6, 5, rim);

			// Eyes: two uneven glowing slits. Big - the character stands about thirty screen
			// pixels tall at the usual zoom, and a subtle eye simply is not there. Bright enough
			// that bloom picks them up; the eyes are what make the blob a creature.
			FillRect(pixels, 32, 46, 14, 10, eye);
			FillRect(pixels, 52, 44, 16, 11, eye);
			FillRect(pixels, 36, 49, 6, 5, eyeCore);
			FillRect(pixels, 57, 47, 7, 6, eyeCore);

			OutlineOpaque(pixels);
			return Finish(pixels, "slick");
		}

		#endregion

		#region Drawing helpers

		private static Color32[] NewCanvas()
		{
			return new Color32[Size * Size];
		}

		private static void FillRect(Color32[] pixels, int x, int y, int width, int height, Color32 color)
		{
			int xMax = Mathf.Min(Size, x + width);
			int yMax = Mathf.Min(Size, y + height);
			for (int py = Mathf.Max(0, y); py < yMax; py++)
			{
				for (int px = Mathf.Max(0, x); px < xMax; px++)
				{
					pixels[py * Size + px] = color;
				}
			}
		}

		/// <summary>Fills the rect, but only where the canvas currently holds `over` - shading that respects a shape's silhouette.</summary>
		private static void FillRectMasked(Color32[] pixels, int x, int y, int width, int height,
			Color32 color, Color32 over)
		{
			int xMax = Mathf.Min(Size, x + width);
			int yMax = Mathf.Min(Size, y + height);
			for (int py = Mathf.Max(0, y); py < yMax; py++)
			{
				for (int px = Mathf.Max(0, x); px < xMax; px++)
				{
					int i = py * Size + px;
					if (pixels[i].r == over.r && pixels[i].g == over.g && pixels[i].b == over.b && pixels[i].a == over.a)
					{
						pixels[i] = color;
					}
				}
			}
		}

		private static void FillRoundedRect(Color32[] pixels, int x, int y, int width, int height,
			int cornerRadius, Color32 color)
		{
			for (int py = y; py < y + height; py++)
			{
				for (int px = x; px < x + width; px++)
				{
					if (px < 0 || py < 0 || px >= Size || py >= Size)
					{
						continue;
					}

					// Distance test only matters inside the corner squares.
					int cx = Mathf.Clamp(px, x + cornerRadius, x + width - 1 - cornerRadius);
					int cy = Mathf.Clamp(py, y + cornerRadius, y + height - 1 - cornerRadius);
					int dx = px - cx;
					int dy = py - cy;
					if (dx * dx + dy * dy <= cornerRadius * cornerRadius)
					{
						pixels[py * Size + px] = color;
					}
				}
			}
		}

		/// <summary>One-pixel dark outline around everything opaque. What makes flat fills read as a drawn sprite.</summary>
		private static void OutlineOpaque(Color32[] pixels)
		{
			Color32[] source = (Color32[])pixels.Clone();
			for (int y = 0; y < Size; y++)
			{
				for (int x = 0; x < Size; x++)
				{
					if (source[y * Size + x].a != 0)
					{
						continue;
					}

					bool touchesOpaque =
						(x > 0 && source[y * Size + x - 1].a != 0) ||
						(x < Size - 1 && source[y * Size + x + 1].a != 0) ||
						(y > 0 && source[(y - 1) * Size + x].a != 0) ||
						(y < Size - 1 && source[(y + 1) * Size + x].a != 0);
					if (touchesOpaque)
					{
						pixels[y * Size + x] = Outline;
					}
				}
			}
		}

		private static Sprite Finish(Color32[] pixels, string key)
		{
			Texture2D texture = new Texture2D(Size, Size, TextureFormat.RGBA32, false)
			{
				name = "character_" + key,
				// Point: these are pixel drawings, and the retro pass already embraces hard pixels.
				filterMode = FilterMode.Point,
				wrapMode = TextureWrapMode.Clamp,
				hideFlags = HideFlags.DontSave
			};
			texture.SetPixels32(pixels);
			texture.Apply(false);

			// PPU = Size, so the sprite stands exactly one world unit tall before the model scale.
			Sprite sprite = Sprite.Create(texture, new Rect(0, 0, Size, Size),
				new Vector2(0.5f, 0.5f), Size, 0, SpriteMeshType.FullRect);
			sprite.name = "character_" + key;
			sprite.hideFlags = HideFlags.DontSave;

			Cache[key] = sprite;
			return sprite;
		}

		#endregion
	}
}
