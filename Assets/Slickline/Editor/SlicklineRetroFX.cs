using UnityEditor;
using UnityEngine;
using UnityEngine.Rendering.Universal;

namespace Slickline.EditorTools
{
	/// <summary>
	/// Hangs the retro horror post pass off the arena's own 2D renderer.
	///
	/// It goes on <c>Slickline2DRenderer</c> and nowhere else, for the same reason the Light2D rig
	/// does: only the depot camera is routed through that renderer, so Arena3D and every TopDown
	/// Engine demo scene keep rendering exactly as before. Nothing here touches the camera, the URP
	/// asset's render scale, or a Volume - a render scale change is global and would drag Arena3D
	/// down with it, and swapping the camera to a low resolution render texture would break mouse
	/// aim, which reads the screen through <c>ScreenToWorldPoint</c>.
	///
	/// The HUD is a Screen Space - Overlay canvas, which Unity composites after the render pipeline
	/// has finished, so the grain and the pixel grid never touch it. That is on purpose: the world
	/// is a degraded 2001 signal, the readouts stay legible.
	///
	/// Idempotent, and called from SlicklineSceneBuilder.Build so a scene rebuild keeps it. The
	/// material's values are written once at creation and never stomped afterwards, so tuning the
	/// look by hand in the inspector survives a rebuild.
	///
	/// Menu: Slickline / Setup / Apply Retro Horror FX
	/// Batch: -executeMethod Slickline.EditorTools.SlicklineRetroFX.Apply
	/// </summary>
	public static class SlicklineRetroFX
	{
		public const string ShaderName = "Slickline/RetroHorrorFX";
		public const string MaterialPath = "Assets/Slickline/Materials/RetroHorrorFX.mat";
		private const string RendererAssetPath = "Assets/Slickline/Settings/Slickline2DRenderer.asset";
		private const string FeatureName = "RetroHorrorFX";

		[MenuItem("Slickline/Setup/Apply Retro Horror FX")]
		public static void Apply()
		{
			Renderer2DData rendererData = AssetDatabase.LoadAssetAtPath<Renderer2DData>(RendererAssetPath);
			if (rendererData == null)
			{
				Debug.LogWarning("[Slickline] No 2D renderer at " + RendererAssetPath +
					" - build the arena scene first, it creates one.");
				return;
			}

			Material material = EnsureMaterial();
			if (material == null)
			{
				return;
			}

			PruneFeatures(rendererData);

			RetroHorrorFeature feature = FindFeature(rendererData);
			if (feature == null)
			{
				feature = CreateFeature(rendererData);
				if (feature == null)
				{
					return;
				}
			}

			feature.PassMaterial = material;
			feature.SetActive(true);
			EditorUtility.SetDirty(feature);
			EditorUtility.SetDirty(rendererData);
			AssetDatabase.SaveAssets();
			Debug.Log("[Slickline] Retro horror FX applied to " + RendererAssetPath);
		}

		/// <summary>
		/// Flips the whole pass between clean and full strength. Handy for before/after shots, and
		/// for checking that a readability complaint is actually caused by the filter.
		/// </summary>
		[MenuItem("Slickline/Setup/Toggle Retro Horror FX")]
		public static void Toggle()
		{
			Material material = AssetDatabase.LoadAssetAtPath<Material>(MaterialPath);
			if (material == null)
			{
				Debug.LogWarning("[Slickline] No retro FX material yet - run Apply Retro Horror FX.");
				return;
			}

			float amount = material.GetFloat("_Amount") > 0.5f ? 0f : 1f;
			material.SetFloat("_Amount", amount);
			EditorUtility.SetDirty(material);
			AssetDatabase.SaveAssets();
			Debug.Log("[Slickline] Retro horror FX amount = " + amount);
		}

		private static Material EnsureMaterial()
		{
			Material material = AssetDatabase.LoadAssetAtPath<Material>(MaterialPath);
			if (material != null)
			{
				return material;
			}

			Shader shader = Shader.Find(ShaderName);
			if (shader == null)
			{
				Debug.LogWarning("[Slickline] Shader " + ShaderName + " not found - is it still compiling?");
				return null;
			}

			System.IO.Directory.CreateDirectory(System.IO.Path.GetDirectoryName(MaterialPath));
			material = new Material(shader);
			AssetDatabase.CreateAsset(material, MaterialPath);
			return material;
		}

		private static RetroHorrorFeature FindFeature(Renderer2DData rendererData)
		{
			foreach (ScriptableRendererFeature existing in rendererData.rendererFeatures)
			{
				RetroHorrorFeature retro = existing as RetroHorrorFeature;
				if (retro != null)
				{
					return retro;
				}
			}

			return null;
		}

		/// <summary>
		/// Drops entries this setup left behind on an earlier run: broken references, and the
		/// URP FullScreenPassRendererFeature the first version of this used before it turned out
		/// not to run on the 2D renderer at all. Both lists have to be edited together - the id
		/// map runs parallel to the feature list and the inspector reads them as pairs.
		/// </summary>
		private static void PruneFeatures(Renderer2DData rendererData)
		{
			SerializedObject serialized = new SerializedObject(rendererData);
			SerializedProperty features = serialized.FindProperty("m_RendererFeatures");
			SerializedProperty map = serialized.FindProperty("m_RendererFeatureMap");
			if (features == null || map == null)
			{
				return;
			}

			bool changed = false;
			for (int i = features.arraySize - 1; i >= 0; i--)
			{
				Object entry = features.GetArrayElementAtIndex(i).objectReferenceValue;
				bool stale = entry == null || (entry.name == FeatureName && !(entry is RetroHorrorFeature));
				if (!stale)
				{
					continue;
				}

				if (entry != null)
				{
					AssetDatabase.RemoveObjectFromAsset(entry);
					Object.DestroyImmediate(entry, true);
				}

				features.DeleteArrayElementAtIndex(i);
				if (i < map.arraySize)
				{
					map.DeleteArrayElementAtIndex(i);
				}
				changed = true;
			}

			if (changed)
			{
				serialized.ApplyModifiedPropertiesWithoutUndo();
				AssetDatabase.SaveAssets();
			}
		}

		/// <summary>
		/// Adds the feature as a sub-asset of the renderer. The feature list and its parallel id map
		/// are both serialized private fields, and the map has to be kept in step by hand or the
		/// inspector shows the feature as a broken entry.
		/// </summary>
		private static RetroHorrorFeature CreateFeature(Renderer2DData rendererData)
		{
			RetroHorrorFeature feature = ScriptableObject.CreateInstance<RetroHorrorFeature>();
			feature.name = FeatureName;
			feature.SetActive(true);

			AssetDatabase.AddObjectToAsset(feature, rendererData);
			AssetDatabase.SaveAssets();

			SerializedObject serialized = new SerializedObject(rendererData);
			SerializedProperty features = serialized.FindProperty("m_RendererFeatures");
			SerializedProperty map = serialized.FindProperty("m_RendererFeatureMap");
			if (features == null || map == null)
			{
				Debug.LogWarning("[Slickline] Renderer feature list not found on the 2D renderer.");
				Object.DestroyImmediate(feature, true);
				return null;
			}

			int index = features.arraySize;
			features.arraySize++;
			features.GetArrayElementAtIndex(index).objectReferenceValue = feature;

			map.arraySize++;
			if (AssetDatabase.TryGetGUIDAndLocalFileIdentifier(feature, out string _, out long localId))
			{
				map.GetArrayElementAtIndex(index).longValue = localId;
			}

			serialized.ApplyModifiedPropertiesWithoutUndo();
			return feature;
		}
	}
}
