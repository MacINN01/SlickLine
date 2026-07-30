using System;
using UnityEngine;

namespace Slickline
{
	/// <summary>One-shot sounds. The enum is the whole vocabulary the game speaks.</summary>
	public enum SoundCue
	{
		None = 0,
		ScatterShot,
		/// <summary>Oil boiling off under the flame. Throttled - the cone burns cells ten times a second.</summary>
		FlameSizzle,
		WeaponEmpty,
		WeaponSwitch,
		HunterHurt,
		SlickHurt,
		Death,
		Burst,
		ChargeLaunch,
		ChargeHitOiled,
		ChargeHitDry,
		SensorPing,
		BeaconTick,
		BeaconComplete,
		BeaconBlocked,
		TruckRefill,
		OilSpray,
		HuntersWin,
		SlicksWin
	}

	/// <summary>Sustained sounds that are switched on and off rather than fired.</summary>
	public enum SoundLoop
	{
		None = 0,
		Flamethrower,
		Music
	}

	/// <summary>
	/// The game's whole audio layer: a fixed pool of AudioSources, a table of cues, and two
	/// looping channels.
	///
	/// Every clip is an asset that already ships with the TopDown Engine and is already in version
	/// control (see SlicklineSceneBuilder.AudioBank for the paths), so this adds no new binaries to
	/// the repo. Clips are assigned onto this component by the scene builder rather than loaded from
	/// Resources: a scene reference is the thing Unity actually ships in a build, and it keeps the
	/// "which sound plays for what" table next to the map layout, in one readable editor file.
	///
	/// Playback rules that matter for feel:
	/// - voices are pooled and reused, never instantiated at runtime, so a firefight allocates nothing
	/// - every cue carries its own minimum interval, because the flamethrower would otherwise ask for
	///   ten sizzles a second and turn into white noise
	/// - repeated cues pick a different clip from their list than the one they played last, which is
	///   what stops three hits in a row sounding like a stuck record
	/// - panning is derived from the position relative to the camera, so a fight on the left of a
	///   shared screen is audibly on the left
	///
	/// A missing clip, or a missing manager entirely, is a silent no-op rather than an error: the
	/// scripted capture harness and any hand-made test scene keep working without audio wired up.
	/// </summary>
	public class SlicklineAudio : MonoBehaviour
	{
		[Serializable]
		public class CueEntry
		{
			public SoundCue Cue = SoundCue.None;

			[Tooltip("Picked at random, never twice in a row. One clip is fine.")]
			public AudioClip[] Clips = Array.Empty<AudioClip>();

			[Range(0f, 2f)] public float Volume = 1f;

			[Tooltip("Random pitch range. A little spread stops repeated hits sounding mechanical.")]
			public Vector2 PitchRange = new Vector2(0.95f, 1.05f);

			[Tooltip("Shortest gap between two plays of this cue, in seconds. The one thing that keeps a held flamethrower from sounding like static.")]
			public float MinimumInterval = 0.05f;

			[NonSerialized] public float NextAllowedTime;
			[NonSerialized] public int LastClipIndex = -1;
		}

		[Serializable]
		public class LoopEntry
		{
			public SoundLoop Loop = SoundLoop.None;
			public AudioClip Clip;
			[Range(0f, 2f)] public float Volume = 0.5f;
			public float Pitch = 1f;

			[Tooltip("Seconds to reach full volume. Kept short for weapons, long for music.")]
			public float FadeInTime = 0.06f;

			[Tooltip("Seconds to fade back out once the loop is no longer wanted. A hard stop on a flamethrower clicks.")]
			public float FadeOutTime = 0.22f;

			[Tooltip("Loops that should run from the start of the round, such as music.")]
			public bool PlayOnStart;

			[NonSerialized] public AudioSource Source;
			[NonSerialized] public bool Wanted;
			[NonSerialized] public float Level;
		}

		[Header("Mix")]
		[Tooltip("Scales everything at once, so the game's loudness is one number.")]
		[Range(0f, 1f)] public float MasterVolume = 0.8f;

		[Tooltip("How far a sound is pushed left or right at the edge of the screen. 0 is mono.")]
		[Range(0f, 1f)] public float StereoWidth = 0.55f;

		[Header("Voices")]
		[Tooltip("Simultaneous one-shots. Beyond this the oldest voice is stolen.")]
		public int VoiceCount = 16;

		[Header("Banks")]
		public CueEntry[] Cues = Array.Empty<CueEntry>();
		public LoopEntry[] Loops = Array.Empty<LoopEntry>();

		private static SlicklineAudio _instance;

		private AudioSource[] _voices;
		private float[] _voiceStartTimes;
		private int _nextVoice;
		private CueEntry[] _cueByEnum;
		private LoopEntry[] _loopByEnum;
		private Camera _camera;

		#region Static API

		/// <summary>
		/// Fires a cue. Static so anything that lands a hit can make a noise without holding a
		/// reference, the same contract as ArenaCamera.Shake.
		/// </summary>
		public static void Play(SoundCue cue, Vector2 position)
		{
			SlicklineAudio audio = Resolve();
			audio?.PlayCue(cue, position);
		}

		/// <summary>Fires a cue with no position, panned centre. Used for UI and round-end stings.</summary>
		public static void Play(SoundCue cue)
		{
			SlicklineAudio audio = Resolve();
			if (audio != null)
			{
				audio.PlayCue(cue, audio.CameraCentre());
			}
		}

		/// <summary>
		/// Switches a looping channel on or off. Safe to call every frame - the loop only fades
		/// when the wanted state actually changes.
		/// </summary>
		public static void SetLoop(SoundLoop loop, bool active)
		{
			SlicklineAudio audio = Resolve();
			audio?.SetLoopInternal(loop, active);
		}

		private static SlicklineAudio Resolve()
		{
			if (_instance == null)
			{
				_instance = FindObjectOfType<SlicklineAudio>();
			}
			return _instance;
		}

		#endregion

		private void Awake()
		{
			_instance = this;
			_camera = Camera.main;

			BuildLookups();
			BuildVoices();
			BuildLoops();
		}

		private void OnDestroy()
		{
			if (_instance == this)
			{
				_instance = null;
			}
		}

		private void BuildLookups()
		{
			// Indexed by the enum rather than hashed: a cue lookup happens on every hit, and the
			// enum is a dense range that an array covers exactly.
			_cueByEnum = new CueEntry[Enum.GetValues(typeof(SoundCue)).Length];
			for (int i = 0; i < Cues.Length; i++)
			{
				CueEntry entry = Cues[i];
				if (entry != null && (int)entry.Cue < _cueByEnum.Length)
				{
					_cueByEnum[(int)entry.Cue] = entry;
				}
			}

			_loopByEnum = new LoopEntry[Enum.GetValues(typeof(SoundLoop)).Length];
			for (int i = 0; i < Loops.Length; i++)
			{
				LoopEntry entry = Loops[i];
				if (entry != null && (int)entry.Loop < _loopByEnum.Length)
				{
					_loopByEnum[(int)entry.Loop] = entry;
				}
			}
		}

		private void BuildVoices()
		{
			int count = Mathf.Max(1, VoiceCount);
			_voices = new AudioSource[count];
			_voiceStartTimes = new float[count];

			for (int i = 0; i < count; i++)
			{
				GameObject voice = new GameObject("Voice_" + i);
				voice.transform.SetParent(transform, false);

				AudioSource source = voice.AddComponent<AudioSource>();
				// Flat 2D playback: the camera frames the entire arena at all times, so distance
				// attenuation would only ever make the far player quieter for no gameplay reason.
				// Panning still carries the direction (see Pan below).
				source.spatialBlend = 0f;
				source.playOnAwake = false;
				source.loop = false;
				_voices[i] = source;
			}
		}

		private void BuildLoops()
		{
			for (int i = 0; i < Loops.Length; i++)
			{
				LoopEntry entry = Loops[i];
				if (entry == null || entry.Clip == null)
				{
					continue;
				}

				GameObject channel = new GameObject("Loop_" + entry.Loop);
				channel.transform.SetParent(transform, false);

				AudioSource source = channel.AddComponent<AudioSource>();
				source.clip = entry.Clip;
				source.loop = true;
				source.playOnAwake = false;
				source.spatialBlend = 0f;
				source.pitch = entry.Pitch;
				source.volume = 0f;
				entry.Source = source;
				entry.Level = 0f;
				entry.Wanted = entry.PlayOnStart;

				if (entry.PlayOnStart)
				{
					source.Play();
				}
			}
		}

		private void Update()
		{
			// The only per-frame work: fading whichever loops are in flight.
			for (int i = 0; i < Loops.Length; i++)
			{
				UpdateLoop(Loops[i]);
			}
		}

		private void UpdateLoop(LoopEntry entry)
		{
			if (entry == null || entry.Source == null)
			{
				return;
			}

			float target = entry.Wanted ? 1f : 0f;
			if (Mathf.Approximately(entry.Level, target))
			{
				return;
			}

			float fadeTime = entry.Wanted ? entry.FadeInTime : entry.FadeOutTime;
			float step = fadeTime <= 0f ? 1f : Time.deltaTime / fadeTime;
			entry.Level = Mathf.MoveTowards(entry.Level, target, step);
			entry.Source.volume = entry.Level * entry.Volume * MasterVolume;

			if (entry.Level <= 0f && entry.Source.isPlaying)
			{
				entry.Source.Stop();
			}
		}

		private void SetLoopInternal(SoundLoop loop, bool active)
		{
			if (_loopByEnum == null || (int)loop >= _loopByEnum.Length)
			{
				return;
			}

			LoopEntry entry = _loopByEnum[(int)loop];
			if (entry == null || entry.Source == null || entry.Wanted == active)
			{
				return;
			}

			entry.Wanted = active;
			if (active && !entry.Source.isPlaying)
			{
				entry.Source.Play();
			}
		}

		private void PlayCue(SoundCue cue, Vector2 position)
		{
			if (_cueByEnum == null || (int)cue >= _cueByEnum.Length)
			{
				return;
			}

			CueEntry entry = _cueByEnum[(int)cue];
			if (entry == null || entry.Clips == null || entry.Clips.Length == 0)
			{
				return;
			}
			if (Time.time < entry.NextAllowedTime)
			{
				return;
			}

			AudioClip clip = PickClip(entry);
			if (clip == null)
			{
				return;
			}

			entry.NextAllowedTime = Time.time + entry.MinimumInterval;

			AudioSource source = TakeVoice();
			source.clip = clip;
			source.volume = entry.Volume * MasterVolume;
			source.pitch = UnityEngine.Random.Range(entry.PitchRange.x, entry.PitchRange.y);
			source.panStereo = Pan(position);
			source.Play();
		}

		/// <summary>Never the same clip twice running, which is what a list of variants is for.</summary>
		private static AudioClip PickClip(CueEntry entry)
		{
			if (entry.Clips.Length == 1)
			{
				return entry.Clips[0];
			}

			int index = UnityEngine.Random.Range(0, entry.Clips.Length);
			if (index == entry.LastClipIndex)
			{
				index = (index + 1) % entry.Clips.Length;
			}

			entry.LastClipIndex = index;
			return entry.Clips[index];
		}

		/// <summary>
		/// A free voice, or the oldest one if every voice is busy. Stealing the oldest is the right
		/// trade for this game: the newest sound is always the one the player is reacting to.
		/// </summary>
		private AudioSource TakeVoice()
		{
			for (int i = 0; i < _voices.Length; i++)
			{
				int index = (_nextVoice + i) % _voices.Length;
				if (!_voices[index].isPlaying)
				{
					_nextVoice = (index + 1) % _voices.Length;
					_voiceStartTimes[index] = Time.time;
					return _voices[index];
				}
			}

			int oldest = 0;
			for (int i = 1; i < _voices.Length; i++)
			{
				if (_voiceStartTimes[i] < _voiceStartTimes[oldest])
				{
					oldest = i;
				}
			}

			_voiceStartTimes[oldest] = Time.time;
			return _voices[oldest];
		}

		/// <summary>
		/// Stereo position from world position: -1 at the left edge of the view, +1 at the right.
		/// On a shared screen this is the only spatial cue that carries any information.
		/// </summary>
		private float Pan(Vector2 position)
		{
			if (_camera == null)
			{
				_camera = Camera.main;
				if (_camera == null)
				{
					return 0f;
				}
			}

			float halfWidth = _camera.orthographicSize * _camera.aspect;
			if (halfWidth <= 0.01f)
			{
				return 0f;
			}

			float offset = (position.x - _camera.transform.position.x) / halfWidth;
			return Mathf.Clamp(offset, -1f, 1f) * StereoWidth;
		}

		private Vector2 CameraCentre()
		{
			if (_camera == null)
			{
				_camera = Camera.main;
			}
			return _camera != null ? (Vector2)_camera.transform.position : Vector2.zero;
		}
	}
}
