using System.IO;
using UnityEditor;
using UnityEngine;

namespace Slickline.EditorTools
{
	/// <summary>
	/// Renders the entire SlicklineAudio catalogue to .wav files under
	/// `Assets/Slickline/Resources/Audio`, one per sound. The runtime loads these assets first
	/// and only falls back to in-memory synthesis for a name with no file — so after a bake the
	/// game ships ordinary audio assets that can be auditioned in the inspector and replaced by
	/// overwriting the file, while a deleted file degrades to the synthesised version instead of
	/// silence.
	///
	/// Re-running the bake overwrites every file, so hand-tuned replacements should be renamed
	/// into place only after deleting the catalogue entry, or simply kept out of the bake list.
	/// </summary>
	public static class SlicklineAudioBaker
	{
		private const string OutputFolder = "Assets/Slickline/Resources/Audio";

		[MenuItem("Slickline/Setup/Bake Audio Assets")]
		public static void Bake()
		{
			Directory.CreateDirectory(OutputFolder);

			int written = 0;
			foreach (string name in SlicklineAudio.CatalogueNames)
			{
				float[] samples = SlicklineAudio.Synthesise(name);
				if (samples == null)
				{
					Debug.LogWarning($"[SlicklineAudioBaker] catalogue name '{name}' rendered nothing");
					continue;
				}

				string path = $"{OutputFolder}/{name}.wav";
				WriteWav(path, samples, SlicklineAudio.SynthSampleRate);
				written++;
			}

			AssetDatabase.Refresh();
			Debug.Log($"[SlicklineAudioBaker] baked {written} clips to {OutputFolder}");
		}

		/// <summary>Minimal 16-bit mono PCM WAV writer — no dependency, nothing exotic.</summary>
		private static void WriteWav(string path, float[] samples, int sampleRate)
		{
			using (FileStream stream = new FileStream(path, FileMode.Create))
			using (BinaryWriter writer = new BinaryWriter(stream))
			{
				int dataBytes = samples.Length * 2;

				writer.Write(new[] { 'R', 'I', 'F', 'F' });
				writer.Write(36 + dataBytes);
				writer.Write(new[] { 'W', 'A', 'V', 'E' });

				writer.Write(new[] { 'f', 'm', 't', ' ' });
				writer.Write(16);              // PCM chunk size
				writer.Write((short)1);        // PCM format
				writer.Write((short)1);        // mono
				writer.Write(sampleRate);
				writer.Write(sampleRate * 2);  // byte rate
				writer.Write((short)2);        // block align
				writer.Write((short)16);       // bits per sample

				writer.Write(new[] { 'd', 'a', 't', 'a' });
				writer.Write(dataBytes);
				foreach (float sample in samples)
				{
					writer.Write((short)(Mathf.Clamp(sample, -1f, 1f) * short.MaxValue));
				}
			}
		}
	}
}
