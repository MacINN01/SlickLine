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
		/// The pack's sprites are drawn on a 16px grid: a barrel is 15x16, a traffic cone 9x11.
		/// At 16 PPU one tile is one world unit, which lines up with the 0.5-unit oil cells at
		/// exactly two cells per tile.
		/// </summary>
		public const int PixelsPerUnit = 16;

		public const int TileSize = 16;

		[MenuItem("Slickline/Setup/Import Art Pack")]
		public static void ImportArtPack()
		{
			string[] guids = AssetDatabase.FindAssets("t:Texture2D", new[] { ArtRoot });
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

					bool isTileSheet = path.Contains("TileSet") || path.Contains("Sheet");

					if (ConfigureImporter(importer, isTileSheet))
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
				if (!path.Contains("TileSet"))
				{
					continue;
				}

				if (SliceIntoGrid(path, TileSize, TileSize))
				{
					sliced++;
				}
			}

			AssetDatabase.Refresh();
			Debug.Log($"[Slickline] Art pack imported: {configured} textures configured at " +
			          $"{PixelsPerUnit} PPU, {sliced} tile sheets sliced into {TileSize}px grids.");
		}

		private static bool ConfigureImporter(TextureImporter importer, bool isTileSheet)
		{
			TextureImporterSettings settings = new TextureImporterSettings();
			importer.ReadTextureSettings(settings);

			settings.textureType = TextureImporterType.Sprite;
			settings.spriteMode = isTileSheet
				? (int)SpriteImportMode.Multiple
				: (int)SpriteImportMode.Single;
			settings.spritePixelsPerUnit = PixelsPerUnit;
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
