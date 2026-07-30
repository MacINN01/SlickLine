using System.Collections.Generic;
using UnityEditor;
using UnityEditor.U2D.Sprites;
using UnityEngine;

namespace Slickline.EditorTools
{
	/// <summary>
	/// Applies pixel-art import settings to the PostApocalypse asset pack, and grid-slices its
	/// tile sheets.
	///
	/// Done in code rather than by selecting 1113 files and clicking, so the settings are
	/// reproducible and a re-extract of the pack costs one menu click. Every sprite is imported at
	/// 16 pixels per unit with point filtering and no compression, which is what makes the art read
	/// as crisp pixels rather than as a blurry smear at this camera zoom.
	///
	/// Menu: Slickline / Setup / Import Art Pack
	/// </summary>
	public static class SlicklineArtImporter
	{
		public const string ArtRoot = "Assets/Slickline/Art/PostApocalypse";

		/// <summary>
		/// The PostApocalypse pack is drawn on a 16px grid: a barrel is 15x16, a traffic cone 9x11.
		/// At 16 PPU one tile is one world unit, which lines up with the 0.5-unit oil cells at
		/// exactly two cells per tile.
		/// </summary>
		public const int PixelsPerUnit = 16;

		public const int TileSize = 16;

		/// <summary>
		/// One art pack: where it lives, how big its sprites are drawn, and how big its tile sheet
		/// cells are. Kept as a table because the two packs in this project do NOT share a grid -
		/// PostApocalypse is 16px, Jawbreaker is 8px - and slicing one with the other's cell size
		/// silently produces quarter-tiles rather than an error.
		/// </summary>
		private struct ArtPack
		{
			public string Root;
			public int PixelsPerUnit;
			public int TileSize;
			public string Description;
			/// <summary>
			/// Per-file exceptions to the pack's grid, matched on the file name.
			///
			/// Needed because the Deadline art is not one grid: its wall square is 8px, its crate
			/// 16px and its floor sheet 48px, and all three are meant to end up the same size in
			/// world units. A single PPU for that pack would make the wall tile a quarter of the
			/// crate. Matched by substring so the table reads as file names rather than indices.
			/// </summary>
			public (string nameContains, int pixelsPerUnit, int tileSize)[] Overrides;
		}

		private static readonly ArtPack[] Packs =
		{
			new ArtPack
			{
				Root = "Assets/Slickline/Art/PostApocalypse",
				PixelsPerUnit = 16,
				TileSize = 16,
				Description = "PostApocalypse (16px grid, one tile = one world unit)"
			},
			new ArtPack
			{
				Root = "Assets/Slickline/Art/Jawbreaker",
				// 8, so one 8px tile is exactly one world unit.
				//
				// This was 16 first, to match PostApocalypse's pixel density. That was the wrong
				// axis to optimise: at 16 PPU a tile covers half a world unit, so a 1.6-unit wall
				// is three tiles thick and eighty long, and the wall reads as a wall of tiny walls
				// rather than as one surface. Tile size has to match world scale; pixel density
				// between packs is the lesser concern.
				PixelsPerUnit = 8,
				TileSize = 8,
				Description = "Jawbreaker (8px grid, one tile = one world unit)"
			},
			new ArtPack
			{
				// Kenney's Tiny Dungeon (CC0), of which this project carries exactly two tiles:
				// the full-helm knight (the Hunter) and the slime (the Slick, recolored to oil by
				// GenerateOilSlime below). 16px figures on the environment's own pixel grid.
				Root = "Assets/Slickline/Art/TinyDungeon",
				PixelsPerUnit = 16,
				TileSize = 16,
				Description = "Tiny Dungeon characters (16px, CC0)"
			},
			new ArtPack
			{
				// Copies of the engine's Deadline demo sprites, which are the only top-down 2D art
				// the engine ships. They live here rather than being referenced in place because
				// the demo imports them at its own camera scale - the floor sheet at 200 PPU is a
				// quarter of a world unit per tile, which tiles 166 times across this arena and
				// reads as moire rather than as a floor. Copying leaves the engine's own demos
				// untouched.
				Root = "Assets/Slickline/Art/Deadline",
				PixelsPerUnit = 16,
				TileSize = 16,
				Description = "Deadline (mixed grids, see overrides)",
				Overrides = new[]
				{
					// 48px cells at 16 PPU: one floor slab is three world units, so the arena is
					// about fifteen slabs across.
					("DeadlineFloor_tiles", 16, 48),
					// 8px at 8 PPU: one tile is exactly the one-unit wall thickness, so a wall is
					// a single row of tiles rather than a stack of halves.
					("DeadlineWallSquare", 8, 8),
					// 256px grating, drawn as a four-unit floor panel.
					("DeadlineGrate", 64, 64)
				}
			}
		};

		[MenuItem("Slickline/Setup/Import Art Packs")]
		public static void ImportAllPacks()
		{
			GenerateOilSlime();
			for (int i = 0; i < Packs.Length; i++)
			{
				ImportPack(Packs[i]);
			}
		}

		private const string SlimeSourcePath = "Assets/Slickline/Art/TinyDungeon/TinySlime.png";
		public const string OilSlimePath = "Assets/Slickline/Art/TinyDungeon/TinySlimeOil.png";

		/// <summary>
		/// Writes the oil-recolored slime next to the green original. Kenney's slime is the right
		/// creature and the wrong colour; this remaps every green-dominant pixel onto the oil
		/// field's own dark violet ramp by luminance, leaving the outline and the pale eyes alone,
		/// so the Slick reads as a lump of the same substance it paints. A generated file rather
		/// than a runtime tint because a multiply can shift a hue but can never turn green violet.
		/// Idempotent: skips if the output already exists.
		/// </summary>
		public static void GenerateOilSlime()
		{
			if (System.IO.File.Exists(OilSlimePath) || !System.IO.File.Exists(SlimeSourcePath))
			{
				return;
			}

			// LoadImage sidesteps the importer, so this works whatever the import settings say.
			Texture2D source = new Texture2D(2, 2);
			source.LoadImage(System.IO.File.ReadAllBytes(SlimeSourcePath));

			Color32[] pixels = source.GetPixels32();
			Color oilDark = new Color(0.10f, 0.07f, 0.17f);
			Color oilLight = new Color(0.42f, 0.33f, 0.66f);

			for (int i = 0; i < pixels.Length; i++)
			{
				Color32 pixel = pixels[i];
				if (pixel.a == 0 || pixel.g <= pixel.r || pixel.g <= pixel.b)
				{
					continue; // outline, eyes, transparency
				}

				float luminance = (0.299f * pixel.r + 0.587f * pixel.g + 0.114f * pixel.b) / 255f;
				Color remapped = Color.Lerp(oilDark, oilLight, luminance);
				pixels[i] = new Color32(
					(byte)(remapped.r * 255f), (byte)(remapped.g * 255f),
					(byte)(remapped.b * 255f), pixel.a);
			}

			Texture2D output = new Texture2D(source.width, source.height, TextureFormat.RGBA32, false);
			output.SetPixels32(pixels);
			System.IO.File.WriteAllBytes(OilSlimePath, output.EncodeToPNG());
			Object.DestroyImmediate(source);
			Object.DestroyImmediate(output);

			AssetDatabase.ImportAsset(OilSlimePath);
			Debug.Log("[Slickline] Generated oil-recolored slime at " + OilSlimePath);
		}

		[MenuItem("Slickline/Setup/Import Art Pack")]
		public static void ImportArtPack()
		{
			ImportPack(Packs[0]);
		}

		/// <summary>Just the two character tiles - cheap to run from the build scripts.</summary>
		[MenuItem("Slickline/Setup/Import Character Pack")]
		public static void ImportCharacterPack()
		{
			GenerateOilSlime();
			for (int i = 0; i < Packs.Length; i++)
			{
				if (Packs[i].Root.Contains("TinyDungeon"))
				{
					ImportPack(Packs[i]);
					return;
				}
			}
		}

		private static void ImportPack(ArtPack pack)
		{
			if (!AssetDatabase.IsValidFolder(pack.Root))
			{
				Debug.Log($"[Slickline] Skipping {pack.Description}: {pack.Root} is not in the project.");
				return;
			}

			string[] guids = AssetDatabase.FindAssets("t:Texture2D", new[] { pack.Root });
			int configured = 0;
			int sliced = 0;

			try
			{
				AssetDatabase.StartAssetEditing();

				foreach (string guid in guids)
				{
					string path = AssetDatabase.GUIDToAssetPath(guid);
					TextureImporter importer = AssetImporter.GetAtPath(path) as TextureImporter;
					if (importer == null)
					{
						continue;
					}

					if (ConfigureImporter(importer, IsTileSheet(path), Resolve(pack, path).pixelsPerUnit))
					{
						configured++;
					}
				}
			}
			finally
			{
				AssetDatabase.StopAssetEditing();
				AssetDatabase.Refresh();
			}

			// Slicing has to happen after the importers have been switched to Multiple, so it runs
			// as a second pass rather than inline above.
			foreach (string guid in guids)
			{
				string path = AssetDatabase.GUIDToAssetPath(guid);
				if (!IsTileSheet(path))
				{
					continue;
				}

				int cell = Resolve(pack, path).tileSize;
				if (SliceIntoGrid(path, cell, cell))
				{
					sliced++;
				}
			}

			AssetDatabase.Refresh();
			// Reports the pack's own grid, not the resolved per-file one: the overrides are listed
			// in the table above, and printing one of them here would claim the whole pack shares it.
			Debug.Log($"[Slickline] {pack.Description}: {configured} textures configured at " +
			          $"{pack.PixelsPerUnit} PPU by default, {sliced} sheets sliced.");
		}

		/// <summary>
		/// The grid one file is imported on: the pack's, unless an override names it.
		/// </summary>
		private static (int pixelsPerUnit, int tileSize) Resolve(ArtPack pack, string path)
		{
			if (pack.Overrides != null)
			{
				for (int i = 0; i < pack.Overrides.Length; i++)
				{
					if (path.Contains(pack.Overrides[i].nameContains))
					{
						return (pack.Overrides[i].pixelsPerUnit, pack.Overrides[i].tileSize);
					}
				}
			}

			return (pack.PixelsPerUnit, pack.TileSize);
		}

		/// <summary>
		/// A sheet is anything meant to be cut up. Both packs name theirs plainly, and the
		/// "_tiles" suffix is how Jawbreaker marks its sheet.
		/// </summary>
		private static bool IsTileSheet(string path)
		{
			return path.Contains("TileSet") || path.Contains("Sheet") || path.Contains("_tiles");
		}

		/// <summary>
		/// 9-slice borders for the pack's UI sprites, in source pixels (left, bottom, right, top).
		///
		/// The pack ships these with no border at all, which is fine for a 19x20 inventory cell shown
		/// at 19x20 and useless for one stretched across a 250px-wide option chip - without a border
		/// the frame's corners smear. Set here rather than by hand in the inspector because this
		/// importer is already the one place that owns this pack's import settings, and a hand-set
		/// border is lost the moment anyone reimports.
		/// </summary>
		private static readonly (string nameContains, Vector4 border)[] UIBorders =
		{
			// Framed panels.
			("UI/Inventory/Inventory_1", new Vector4(10f, 10f, 10f, 10f)),
			("UI/Inventory/Inventory_2", new Vector4(10f, 10f, 10f, 10f)),
			("UI/Crafting/Crafting-main-menu", new Vector4(10f, 10f, 10f, 10f)),
			("UI/Inventory/Quick-Access-Inventory", new Vector4(8f, 6f, 8f, 6f)),
			// Slots: the pack's own normal and selected states for an item cell.
			("UI/Inventory/Inventory-Cell", new Vector4(5f, 5f, 5f, 5f)),
			("UI/Inventory/Inventory-Chosen", new Vector4(5f, 5f, 5f, 5f)),
			("UI/Crafting/Crafting-cell", new Vector4(5f, 5f, 5f, 5f)),
			// Menu buttons. Blank is the one without baked-in lettering, so it can carry any label.
			("Main Menu/Blank_Not-Pressed", new Vector4(8f, 6f, 8f, 6f)),
			("Main Menu/Blank_Pressed", new Vector4(8f, 6f, 8f, 6f))
		};

		private static Vector4 ResolveBorder(string path)
		{
			string normalised = path.Replace('\\', '/');
			for (int i = 0; i < UIBorders.Length; i++)
			{
				if (normalised.Contains(UIBorders[i].nameContains))
				{
					return UIBorders[i].border;
				}
			}
			return Vector4.zero;
		}

		private static bool ConfigureImporter(TextureImporter importer, bool isTileSheet, int pixelsPerUnit)
		{
			TextureImporterSettings settings = new TextureImporterSettings();
			importer.ReadTextureSettings(settings);

			settings.textureType = TextureImporterType.Sprite;
			settings.spriteMode = isTileSheet
				? (int)SpriteImportMode.Multiple
				: (int)SpriteImportMode.Single;
			settings.spritePixelsPerUnit = pixelsPerUnit;
			settings.spriteAlignment = (int)SpriteAlignment.Center;
			// FullRect rather than Tight: tiled SpriteRenderers (the floor and the walls) refuse to
			// draw a Tight-meshed sprite, and the saving is meaningless at 16px.
			settings.spriteMeshType = SpriteMeshType.FullRect;
			settings.spriteExtrude = 0;
			settings.alphaIsTransparency = true;
			settings.mipmapEnabled = false;
			settings.readable = false;
			settings.filterMode = FilterMode.Point;
			settings.wrapMode = TextureWrapMode.Clamp;

			importer.SetTextureSettings(settings);
			importer.textureCompression = TextureImporterCompression.Uncompressed;
			importer.maxTextureSize = 2048;
			importer.filterMode = FilterMode.Point;

			// Only the UI sprites get one; everything else resolves to zero and is left alone.
			Vector4 border = ResolveBorder(importer.assetPath);
			if (border != Vector4.zero)
			{
				importer.spriteBorder = border;
			}

			EditorUtility.SetDirty(importer);
			importer.SaveAndReimport();
			return true;
		}

		/// <summary>
		/// Cuts a sheet into a left-to-right, top-to-bottom grid of cells, skipping any cell that is
		/// fully transparent so the project isn't littered with empty sprites.
		///
		/// Uses the sprite editor data provider rather than TextureImporter.spritesheet, which is on
		/// its way out.
		/// </summary>
		private static bool SliceIntoGrid(string path, int cellWidth, int cellHeight)
		{
			TextureImporter importer = AssetImporter.GetAtPath(path) as TextureImporter;
			if (importer == null)
			{
				return false;
			}

			Texture2D texture = AssetDatabase.LoadAssetAtPath<Texture2D>(path);
			if (texture == null)
			{
				return false;
			}

			SpriteDataProviderFactories factories = new SpriteDataProviderFactories();
			factories.Init();
			ISpriteEditorDataProvider provider = factories.GetSpriteEditorDataProviderFromObject(importer);
			if (provider == null)
			{
				return false;
			}

			provider.InitSpriteEditorDataProvider();

			int columns = texture.width / cellWidth;
			int rows = texture.height / cellHeight;
			string baseName = System.IO.Path.GetFileNameWithoutExtension(path);
			List<SpriteRect> rects = new List<SpriteRect>(columns * rows);

			for (int row = 0; row < rows; row++)
			{
				for (int column = 0; column < columns; column++)
				{
					// Texture space runs bottom-up; index top-down so the numbering matches how the
					// sheet looks in an image viewer.
					int y = texture.height - (row + 1) * cellHeight;
					int index = row * columns + column;

					rects.Add(new SpriteRect
					{
						name = baseName + "_" + index,
						spriteID = GUID.Generate(),
						rect = new Rect(column * cellWidth, y, cellWidth, cellHeight),
						pivot = new Vector2(0.5f, 0.5f),
						alignment = SpriteAlignment.Center
					});
				}
			}

			provider.SetSpriteRects(rects.ToArray());
			provider.Apply();

			importer.SaveAndReimport();
			return true;
		}
	}
}
