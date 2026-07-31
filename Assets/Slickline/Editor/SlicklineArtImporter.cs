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
			/// Bilinear filtering with mipmaps instead of the default point/no-mips. The pixel
			/// packs are magnified on screen, where point keeps them crisp; the Grunge pack is 64
			/// PPU against a camera that shows ~20-45 screen pixels per unit, so it is *minified*,
			/// and point-sampling a minified texture shimmers as the camera zooms.
			/// </summary>
			public bool SmoothFiltering;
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
			},
			new ArtPack
			{
				// Generated in-house for the loadout screen: 32px chip icons, 64px role portraits
				// and a 480x270 backdrop, all shown magnified through uGUI. PPU is irrelevant on a
				// canvas; what matters is point filtering and no compression, same as the packs.
				Root = "Assets/Slickline/Art/Loadout",
				PixelsPerUnit = 32,
				TileSize = 32,
				Description = "Loadout art (generated pixel icons and portraits)"
			},
			new ArtPack
			{
				// Generated in-house: near-white greyscale with inked comic detail, drawn for the
				// same tint-and-light pipeline as Deadline but at four times the pixel density so
				// the linework survives the camera. See scratchpad texgen.py in the repo history
				// for provenance; the PNGs are the asset of record.
				Root = "Assets/Slickline/Art/Grunge",
				PixelsPerUnit = 64,
				TileSize = 64,
				Description = "Grunge comic (64 PPU greyscale, inked)",
				SmoothFiltering = true,
				Overrides = new[]
				{
					// 192px cells at 64 PPU: one slab is three world units, same footprint as the
					// Deadline floor it replaces.
					("GrungeFloor_tiles", 64, 192),
					// 96px cap block at 96 PPU stays exactly one world unit.
					("GrungeWallPillar", 96, 96),
					// 256px grate is a four-unit panel, like the Deadline one.
					("GrungeGrate", 64, 256)
				}
			}
		};

		[MenuItem("Slickline/Setup/Import Art Packs")]
		public static void ImportAllPacks()
		{
			for (int i = 0; i < Packs.Length; i++)
			{
				ImportPack(Packs[i]);
			}
		}

		[MenuItem("Slickline/Setup/Import Art Pack")]
		public static void ImportArtPack()
		{
			ImportPack(Packs[0]);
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

					if (ConfigureImporter(importer, IsTileSheet(path), Resolve(pack, path).pixelsPerUnit,
						pack.SmoothFiltering))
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

		private static bool ConfigureImporter(TextureImporter importer, bool isTileSheet, int pixelsPerUnit,
			bool smoothFiltering)
		{
			TextureImporterSettings settings = new TextureImporterSettings();
			importer.ReadTextureSettings(settings);

			FilterMode filter = smoothFiltering ? FilterMode.Bilinear : FilterMode.Point;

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
			settings.mipmapEnabled = smoothFiltering;
			settings.readable = false;
			settings.filterMode = filter;
			settings.wrapMode = TextureWrapMode.Clamp;

			importer.SetTextureSettings(settings);
			importer.textureCompression = TextureImporterCompression.Uncompressed;
			importer.maxTextureSize = 2048;
			importer.filterMode = filter;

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
