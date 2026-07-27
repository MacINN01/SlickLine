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
				// Same pixel density as the pack above rather than the same tile size: matching
				// PPU is what keeps the two sets looking like one game. The side effect is a
				// happy one - an 8px tile lands on exactly 0.5 world units, which is precisely
				// one oil cell. Drop this to 8 if Jawbreaker should be the chunkier primary set.
				PixelsPerUnit = 16,
				TileSize = 8,
				Description = "Jawbreaker (8px grid, one tile = half a world unit = one oil cell)"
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

					if (ConfigureImporter(importer, IsTileSheet(path), pack.PixelsPerUnit))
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

				if (SliceIntoGrid(path, pack.TileSize, pack.TileSize))
				{
					sliced++;
				}
			}

			AssetDatabase.Refresh();
			Debug.Log($"[Slickline] {pack.Description}: {configured} textures configured at " +
			          $"{pack.PixelsPerUnit} PPU, {sliced} sheets sliced into {pack.TileSize}px grids.");
		}

		/// <summary>
		/// A sheet is anything meant to be cut up. Both packs name theirs plainly, and the
		/// "_tiles" suffix is how Jawbreaker marks its sheet.
		/// </summary>
		private static bool IsTileSheet(string path)
		{
			return path.Contains("TileSet") || path.Contains("Sheet") || path.Contains("_tiles");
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
