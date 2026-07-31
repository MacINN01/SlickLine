using System.Collections.Generic;
using UnityEngine;

namespace Slickline
{
	/// <summary>
	/// The game's entire sound stack: every clip is synthesised in code on first use and cached,
	/// so the project ships zero audio assets and a fresh clone can never be missing a file.
	///
	/// Everything is 2D (no spatial blend): both players share one screen, so panning a sound to
	/// a world position would pan it away from the player it belongs to as often as towards them.
	/// Loudness carries the information instead - weapons are quiet because they fire constantly,
	/// round events are loud because they happen once.
	///
	/// One-shots go through a small round-robin source pool. Continuous sounds (the flamethrower)
	/// use <see cref="MaintainLoop"/>: callers ping it every frame they want the loop alive and it
	/// stops itself the moment the pings stop, which means a weapon can never leave its loop
	/// playing after the trigger is released, dies, or the round ends.
	/// </summary>
	public class SlicklineAudio : MonoBehaviour
	{
		private const int SampleRate = 22050;
		private const int PoolSize = 8;

		[Tooltip("Master volume for every synthesised sound. Kept low - two players share one room.")]
		[Range(0f, 1f)] public float MasterVolume = 0.5f;

		private static SlicklineAudio _instance;

		private readonly Dictionary<string, AudioClip> _clips = new Dictionary<string, AudioClip>(16);
		private AudioSource[] _pool;
		private int _nextSource;

		private class Loop
		{
			public AudioSource Source;
			public float KeepAliveUntil;
		}

		private readonly Dictionary<string, Loop> _loops = new Dictionary<string, Loop>(2);

		/// <summary>Created on first sound rather than by the scene builder, so no scene wiring.</summary>
		private static SlicklineAudio Instance
		{
			get
			{
				if (_instance == null)
				{
					GameObject go = new GameObject("SlicklineAudio");
					_instance = go.AddComponent<SlicklineAudio>();
				}
				return _instance;
			}
		}

		private void Awake()
		{
			_instance = this;
			_pool = new AudioSource[PoolSize];
			for (int i = 0; i < PoolSize; i++)
			{
				_pool[i] = gameObject.AddComponent<AudioSource>();
				_pool[i].playOnAwake = false;
				_pool[i].spatialBlend = 0f;
			}
		}

		private void Update()
		{
			// Loops die by starvation: anything still wanted was pinged this frame.
			foreach (KeyValuePair<string, Loop> pair in _loops)
			{
				Loop loop = pair.Value;
				if (loop.Source.isPlaying && Time.unscaledTime > loop.KeepAliveUntil)
				{
					loop.Source.Stop();
				}
			}
		}

		#region Public API

		/// <summary>Fire-and-forget one-shot. Unknown names are a silent no-op, never an error.</summary>
		public static void Play(string name, float volume = 1f, float pitch = 1f)
		{
			SlicklineAudio audio = Instance;
			AudioClip clip = audio.GetClip(name);
			if (clip == null)
			{
				return;
			}

			AudioSource source = audio._pool[audio._nextSource];
			audio._nextSource = (audio._nextSource + 1) % PoolSize;
			source.pitch = pitch;
			source.PlayOneShot(clip, Mathf.Clamp01(volume) * audio.MasterVolume);
		}

		/// <summary>One-shot with a little random pitch, so rapid fire doesn't sound stamped.</summary>
		public static void PlayVaried(string name, float volume = 1f)
		{
			Play(name, volume, Random.Range(0.94f, 1.06f));
		}

		/// <summary>
		/// Keeps a looping sound alive for the next tenth of a second. Call it every frame the loop
		/// should be audible; stop calling and it stops itself.
		/// </summary>
		public static void MaintainLoop(string name, float volume = 1f)
		{
			SlicklineAudio audio = Instance;

			if (!audio._loops.TryGetValue(name, out Loop loop))
			{
				AudioClip clip = audio.GetClip(name);
				if (clip == null)
				{
					return;
				}

				AudioSource source = audio.gameObject.AddComponent<AudioSource>();
				source.playOnAwake = false;
				source.spatialBlend = 0f;
				source.loop = true;
				source.clip = clip;

				loop = new Loop { Source = source };
				audio._loops[name] = loop;
			}

			loop.KeepAliveUntil = Time.unscaledTime + 0.1f;
			loop.Source.volume = Mathf.Clamp01(volume) * audio.MasterVolume;

			if (!loop.Source.isPlaying)
			{
				loop.Source.Play();
			}
		}

		/// <summary>Clips generated so far - the self-test logs it as proof the synth ran.</summary>
		public static int GeneratedClipCount => _instance == null ? 0 : _instance._clips.Count;

		#endregion

		#region Synthesis

		private AudioClip GetClip(string name)
		{
			if (_clips.TryGetValue(name, out AudioClip cached))
			{
				return cached;
			}

			float[] samples = Synthesise(name);
			if (samples == null)
			{
				_clips[name] = null;
				return null;
			}

			AudioClip clip = AudioClip.Create(name, samples.Length, 1, SampleRate, false);
			clip.SetData(samples, 0);
			_clips[name] = clip;
			return clip;
		}

		/// <summary>
		/// The sound catalogue. Each entry is a few lines of additive synthesis: sines for tone,
		/// filtered noise for air and impact, exponential envelopes so nothing ends with a click.
		/// </summary>
		private static float[] Synthesise(string name)
		{
			switch (name)
			{
				// Weapons
				case "flame_loop": return FlameLoop();
				case "shot_scatter": return ScatterShot();
				case "shot_harpoon": return HarpoonShot();

				// Feedback
				case "hit": return Hit();
				case "death": return Death();
				case "refill": return Chirp(300f, 620f, 0.16f, 0.5f);
				case "ui_click": return Click();

				// Abilities
				case "burst": return Whoosh(0.45f, 90f);
				case "charge": return Charge();
				case "sensor": return SonarPing();
				case "dragline_set": return Click(0.6f, 480f);
				case "dragline_hit": return DraglineSnap();
				case "pull": return PullGrab();
				case "burner": return Whoosh(0.8f, 60f, crackle: true);
				case "burner_loop": return BurnerLoop();

				// Round events
				case "beacon_done": return Arpeggio(new[] { 440f, 554.4f, 659.3f }, 0.9f);
				case "win_hunters": return Arpeggio(new[] { 392f, 493.9f, 587.3f, 784f }, 1.3f);
				case "win_slicks": return Arpeggio(new[] { 311.1f, 370f, 466.2f, 622.3f }, 1.3f);

				default: return null;
			}
		}

		private static float[] NewBuffer(float seconds, out int count)
		{
			count = Mathf.CeilToInt(seconds * SampleRate);
			return new float[count];
		}

		/// <summary>Roaring air: brown noise with a slow amplitude wobble, ends where it starts so it loops clean.</summary>
		private static float[] FlameLoop()
		{
			float[] buffer = NewBuffer(0.7f, out int count);
			System.Random random = new System.Random(1);
			float brown = 0f;
			for (int i = 0; i < count; i++)
			{
				float t = i / (float)SampleRate;
				brown += ((float)random.NextDouble() * 2f - 1f) * 0.12f;
				brown *= 0.985f;
				float wobble = 0.75f + 0.25f * Mathf.Sin(t * 37f) * Mathf.Sin(t * 13f);
				// Crossfade the last tenth into the first so the loop point is inaudible.
				float loopFade = Mathf.Clamp01((count - i) / (SampleRate * 0.1f));
				buffer[i] = brown * wobble * 0.8f * Mathf.Min(1f, loopFade + 0.6f);
			}
			return buffer;
		}

		/// <summary>
		/// A drum burning on its own: the same brown-noise fire as the flamethrower, but slower,
		/// darker and with the odd pop of oil catching.
		///
		/// It gets its own entry rather than sharing `flame_loop` because MaintainLoop keys one
		/// AudioSource per clip name and the last caller of the frame sets its volume - a burner
		/// standing in the corner at 0.22 would have been ducking a flamethrower firing at full.
		/// </summary>
		private static float[] BurnerLoop()
		{
			float[] buffer = NewBuffer(1.1f, out int count);
			System.Random random = new System.Random(7);
			float brown = 0f;
			float pop = 0f;
			for (int i = 0; i < count; i++)
			{
				float t = i / (float)SampleRate;
				brown += ((float)random.NextDouble() * 2f - 1f) * 0.09f;
				// Heavier lowpass than the flamethrower's - a contained fire, not a jet of one.
				brown *= 0.991f;
				float wobble = 0.7f + 0.3f * Mathf.Sin(t * 9f) * Mathf.Sin(t * 4.3f);
				// Oil catching: a sparse decaying tick, seeded off the same generator so the loop is
				// deterministic and identical every run.
				if (random.NextDouble() < 0.00025) { pop = 0.8f; }
				pop *= 0.9992f;
				float loopFade = Mathf.Clamp01((count - i) / (SampleRate * 0.15f));
				buffer[i] = (brown * wobble * 0.7f + pop * ((float)random.NextDouble() - 0.5f) * 0.5f)
				            * Mathf.Min(1f, loopFade + 0.6f);
			}
			return buffer;
		}

		private static float[] ScatterShot()
		{
			float[] buffer = NewBuffer(0.18f, out int count);
			System.Random random = new System.Random(2);
			for (int i = 0; i < count; i++)
			{
				float t = i / (float)SampleRate;
				float envelope = Mathf.Exp(-t * 34f);
				float noise = ((float)random.NextDouble() * 2f - 1f);
				float thump = Mathf.Sin(2f * Mathf.PI * 130f * t) * Mathf.Exp(-t * 20f);
				buffer[i] = (noise * 0.55f * envelope + thump * 0.6f) * 0.9f;
			}
			return buffer;
		}

		private static float[] HarpoonShot()
		{
			float[] buffer = NewBuffer(0.3f, out int count);
			System.Random random = new System.Random(3);
			for (int i = 0; i < count; i++)
			{
				float t = i / (float)SampleRate;
				// Metallic release: two detuned partials, plus a short zip of noise leaving the rail.
				float tone = Mathf.Sin(2f * Mathf.PI * 220f * t) + 0.6f * Mathf.Sin(2f * Mathf.PI * 331f * t);
				float zip = ((float)random.NextDouble() * 2f - 1f) * Mathf.Exp(-t * 55f);
				buffer[i] = (tone * 0.35f * Mathf.Exp(-t * 16f) + zip * 0.4f) * 0.9f;
			}
			return buffer;
		}

		private static float[] Hit()
		{
			float[] buffer = NewBuffer(0.1f, out int count);
			System.Random random = new System.Random(4);
			for (int i = 0; i < count; i++)
			{
				float t = i / (float)SampleRate;
				float envelope = Mathf.Exp(-t * 48f);
				buffer[i] = (Mathf.Sin(2f * Mathf.PI * 310f * t) * 0.5f +
				             ((float)random.NextDouble() * 2f - 1f) * 0.3f) * envelope;
			}
			return buffer;
		}

		private static float[] Death()
		{
			float[] buffer = NewBuffer(0.7f, out int count);
			for (int i = 0; i < count; i++)
			{
				float t = i / (float)SampleRate;
				float progress = t / 0.7f;
				float frequency = Mathf.Lerp(390f, 70f, progress * progress);
				buffer[i] = Mathf.Sin(2f * Mathf.PI * frequency * t) * (1f - progress) * 0.7f;
			}
			return buffer;
		}

		private static float[] Click(float volume = 1f, float frequency = 1150f)
		{
			float[] buffer = NewBuffer(0.05f, out int count);
			for (int i = 0; i < count; i++)
			{
				float t = i / (float)SampleRate;
				buffer[i] = Mathf.Sin(2f * Mathf.PI * frequency * t) * Mathf.Exp(-t * 90f) * 0.6f * volume;
			}
			return buffer;
		}

		private static float[] Chirp(float from, float to, float seconds, float volume)
		{
			float[] buffer = NewBuffer(seconds, out int count);
			for (int i = 0; i < count; i++)
			{
				float t = i / (float)SampleRate;
				float progress = t / seconds;
				float frequency = Mathf.Lerp(from, to, progress);
				buffer[i] = Mathf.Sin(2f * Mathf.PI * frequency * t) * Mathf.Sin(progress * Mathf.PI) * volume;
			}
			return buffer;
		}

		/// <summary>A swell of air. `crackle` adds sputtering pops for the Oil Burner's ignition.</summary>
		private static float[] Whoosh(float seconds, float bassFrequency, bool crackle = false)
		{
			float[] buffer = NewBuffer(seconds, out int count);
			System.Random random = new System.Random(5);
			float brown = 0f;
			for (int i = 0; i < count; i++)
			{
				float t = i / (float)SampleRate;
				float progress = t / seconds;
				// Swells in fast, tails out slow.
				float envelope = Mathf.Sin(Mathf.Clamp01(progress * 1.15f) * Mathf.PI);
				brown += ((float)random.NextDouble() * 2f - 1f) * 0.14f;
				brown *= 0.982f;
				float bass = Mathf.Sin(2f * Mathf.PI * bassFrequency * t) * 0.4f;
				float pop = 0f;
				if (crackle && random.NextDouble() < 0.004)
				{
					pop = ((float)random.NextDouble() * 2f - 1f) * 0.8f;
				}
				buffer[i] = (brown * 0.9f + bass + pop) * envelope * 0.85f;
			}
			return buffer;
		}

		private static float[] Charge()
		{
			float[] buffer = NewBuffer(0.5f, out int count);
			System.Random random = new System.Random(6);
			for (int i = 0; i < count; i++)
			{
				float t = i / (float)SampleRate;
				float progress = t / 0.5f;
				float frequency = Mathf.Lerp(110f, 480f, progress * progress);
				float noise = ((float)random.NextDouble() * 2f - 1f) * 0.25f * progress;
				buffer[i] = (Mathf.Sin(2f * Mathf.PI * frequency * t) * 0.5f + noise) * Mathf.Sin(progress * Mathf.PI);
			}
			return buffer;
		}

		private static float[] SonarPing()
		{
			float[] buffer = NewBuffer(0.55f, out int count);
			for (int i = 0; i < count; i++)
			{
				float t = i / (float)SampleRate;
				// Two pings, the second quieter - a sweep and its echo.
				float first = Mathf.Sin(2f * Mathf.PI * 880f * t) * Mathf.Exp(-t * 14f);
				float second = t > 0.22f
					? Mathf.Sin(2f * Mathf.PI * 880f * (t - 0.22f)) * Mathf.Exp(-(t - 0.22f) * 14f) * 0.4f
					: 0f;
				buffer[i] = (first + second) * 0.55f;
			}
			return buffer;
		}

		/// <summary>
		/// The Slick's leash landing: the Charge riser played backwards in spirit - a tone falling
		/// as the line takes hold, with a wet noise floor. Descending on purpose, so the two grab
		/// sounds in the game point opposite ways: the Dragline's snap is the Hunter catching the
		/// monster, this is the monster catching the Hunter.
		/// </summary>
		private static float[] PullGrab()
		{
			float[] buffer = NewBuffer(0.45f, out int count);
			System.Random random = new System.Random(9);
			for (int i = 0; i < count; i++)
			{
				float t = i / (float)SampleRate;
				float progress = t / 0.45f;
				float frequency = Mathf.Lerp(460f, 130f, progress * progress);
				float noise = ((float)random.NextDouble() * 2f - 1f) * 0.2f * (1f - progress);
				buffer[i] = (Mathf.Sin(2f * Mathf.PI * frequency * t) * 0.55f + noise)
					* Mathf.Sin(progress * Mathf.PI);
			}
			return buffer;
		}

		private static float[] DraglineSnap()
		{
			float[] buffer = NewBuffer(0.32f, out int count);
			System.Random random = new System.Random(7);
			for (int i = 0; i < count; i++)
			{
				float t = i / (float)SampleRate;
				// The snap itself, then a short metallic rattle as the leash takes the strain.
				float snap = ((float)random.NextDouble() * 2f - 1f) * Mathf.Exp(-t * 70f);
				float rattle = Mathf.Sin(2f * Mathf.PI * 640f * t) * Mathf.Sin(t * 90f) * Mathf.Exp(-t * 9f) * 0.4f;
				buffer[i] = (snap * 0.7f + rattle) * 0.9f;
			}
			return buffer;
		}

		/// <summary>Notes struck in sequence and left ringing together. The game's only "music".</summary>
		private static float[] Arpeggio(float[] frequencies, float seconds)
		{
			float[] buffer = NewBuffer(seconds, out int count);
			float step = seconds * 0.55f / frequencies.Length;
			for (int n = 0; n < frequencies.Length; n++)
			{
				float start = n * step;
				int startSample = Mathf.FloorToInt(start * SampleRate);
				for (int i = startSample; i < count; i++)
				{
					float t = i / (float)SampleRate - start;
					buffer[i] += Mathf.Sin(2f * Mathf.PI * frequencies[n] * t) * Mathf.Exp(-t * 3.2f) * 0.28f;
				}
			}
			return buffer;
		}

		#endregion
	}
}
