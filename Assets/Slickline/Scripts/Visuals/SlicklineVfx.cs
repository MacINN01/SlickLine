using System;
using UnityEngine;

namespace Slickline
{
	/// <summary>Particle effects the game can fire. One entry per prefab in the bank.</summary>
	public enum VfxKind
	{
		None = 0,
		/// <summary>Fireball, sparks and a ground ripple. The big one - deaths and Bursts.</summary>
		Explosion,
		/// <summary>A short shower of sparks. Beacons, resupply, Charge connecting.</summary>
		Sparks
	}

	/// <summary>
	/// Pooled particle effects, played from prefabs that already ship with the engine.
	///
	/// The rest of the game's visuals are generated shapes (see SlicklineShapes) because the brief
	/// ruled out new art. These are not new art either: DeadlineExplosion and KoalaLootExplosion are
	/// authored, version-controlled prefabs sitting in the engine's own 2D demos, and they carry the
	/// two things a procedural ring cannot - debris that scatters with weight, and smoke that hangs
	/// around after the flash. The rings stay; the particles play underneath them.
	///
	/// Everything is pooled and pre-warmed at load. A death or a Burst is exactly the moment the game
	/// can least afford an Instantiate hitch, and a particle system prefab is expensive to build:
	/// the whole point of doing it once at startup is that the frame the player is watching does no
	/// allocation at all. Prefabs are copied deactivated, so their playOnAwake systems never fire
	/// while they sit in the pool.
	/// </summary>
	public class SlicklineVfx : MonoBehaviour
	{
		[Serializable]
		public class VfxEntry
		{
			public VfxKind Kind = VfxKind.None;

			[Tooltip("Assigned by the scene builder from the engine's demo prefabs.")]
			public GameObject Prefab;

			[Tooltip("Instances kept alive. Two overlapping copies of the same effect is the realistic worst case here.")]
			public int PoolSize = 3;

			[Tooltip("Seconds before the instance is recycled. Must outlast the prefab's own particle lifetimes or effects get cut off.")]
			public float Duration = 2f;

			[Tooltip("Uniform scale applied on top of whatever the caller asks for.")]
			public float BaseScale = 1f;

			[Tooltip("Sorting order for every particle renderer in the prefab. Above the oil, below the characters.")]
			public int SortingOrder = 4;

			[NonSerialized] public GameObject[] Instances;
			[NonSerialized] public ParticleSystem[][] Systems;
			[NonSerialized] public float[] FreeAtTime;
			[NonSerialized] public int NextIndex;
		}

		[Header("Bank")]
		public VfxEntry[] Effects = Array.Empty<VfxEntry>();

		private static SlicklineVfx _instance;
		private VfxEntry[] _byKind;

		/// <summary>
		/// Plays an effect at a world position. tint recolours every particle system in the prefab;
		/// pass Color.clear to keep the prefab's authored colours, which is usually what you want for
		/// fire and what you never want for anything that has to read as a team colour.
		/// </summary>
		public static void Play(VfxKind kind, Vector2 position, float scale = 1f, Color tint = default)
		{
			SlicklineVfx vfx = Resolve();
			vfx?.PlayInternal(kind, position, scale, tint);
		}

		private static SlicklineVfx Resolve()
		{
			if (_instance == null)
			{
				_instance = FindObjectOfType<SlicklineVfx>();
			}
			return _instance;
		}

		private void Awake()
		{
			_instance = this;
			BuildPools();
		}

		private void OnDestroy()
		{
			if (_instance == this)
			{
				_instance = null;
			}
		}

		private void BuildPools()
		{
			_byKind = new VfxEntry[Enum.GetValues(typeof(VfxKind)).Length];

			for (int i = 0; i < Effects.Length; i++)
			{
				VfxEntry entry = Effects[i];
				if (entry == null || entry.Prefab == null || (int)entry.Kind >= _byKind.Length)
				{
					continue;
				}

				int size = Mathf.Max(1, entry.PoolSize);
				entry.Instances = new GameObject[size];
				entry.Systems = new ParticleSystem[size][];
				entry.FreeAtTime = new float[size];

				for (int j = 0; j < size; j++)
				{
					GameObject instance = Instantiate(entry.Prefab, transform);
					instance.name = entry.Kind + "_" + j;
					instance.SetActive(false);

					ParticleSystem[] systems = instance.GetComponentsInChildren<ParticleSystem>(true);
					for (int k = 0; k < systems.Length; k++)
					{
						// The pool re-enables these objects to play them, and a playOnAwake system
						// would then fire on its own the moment it is enabled, ignoring the delay
						// and ordering the prefab was authored with.
						ParticleSystem.MainModule main = systems[k].main;
						main.playOnAwake = false;
					}

					ParticleSystemRenderer[] renderers = instance.GetComponentsInChildren<ParticleSystemRenderer>(true);
					for (int k = 0; k < renderers.Length; k++)
					{
						renderers[k].sortingOrder = entry.SortingOrder;
					}

					entry.Instances[j] = instance;
					entry.Systems[j] = systems;
					entry.FreeAtTime[j] = 0f;
				}

				_byKind[(int)entry.Kind] = entry;
			}
		}

		private void Update()
		{
			// Recycling is a timer sweep rather than a coroutine per effect: a handful of floats
			// beats a managed object and a yield for every explosion in the round.
			for (int i = 0; i < Effects.Length; i++)
			{
				VfxEntry entry = Effects[i];
				if (entry?.Instances == null)
				{
					continue;
				}

				for (int j = 0; j < entry.Instances.Length; j++)
				{
					if (entry.FreeAtTime[j] > 0f && Time.time >= entry.FreeAtTime[j])
					{
						entry.FreeAtTime[j] = 0f;
						entry.Instances[j].SetActive(false);
					}
				}
			}
		}

		private void PlayInternal(VfxKind kind, Vector2 position, float scale, Color tint)
		{
			if (_byKind == null || (int)kind >= _byKind.Length)
			{
				return;
			}

			VfxEntry entry = _byKind[(int)kind];
			if (entry?.Instances == null)
			{
				return;
			}

			int index = TakeInstance(entry);
			GameObject instance = entry.Instances[index];

			instance.transform.position = position;
			instance.transform.localScale = Vector3.one * (entry.BaseScale * scale);
			instance.SetActive(true);

			ParticleSystem[] systems = entry.Systems[index];
			for (int i = 0; i < systems.Length; i++)
			{
				if (tint.a > 0f)
				{
					ParticleSystem.MainModule main = systems[i].main;
					main.startColor = tint;
				}

				systems[i].Clear(false);
				systems[i].Play(false);
			}

			entry.FreeAtTime[index] = Time.time + entry.Duration;
		}

		/// <summary>
		/// Round-robin, preferring instances that have finished. Stealing a playing effect is
		/// acceptable - if three explosions overlap inside two seconds, nobody is watching the first.
		/// </summary>
		private static int TakeInstance(VfxEntry entry)
		{
			for (int i = 0; i < entry.Instances.Length; i++)
			{
				int index = (entry.NextIndex + i) % entry.Instances.Length;
				if (entry.FreeAtTime[index] <= 0f)
				{
					entry.NextIndex = (index + 1) % entry.Instances.Length;
					return index;
				}
			}

			int stolen = entry.NextIndex;
			entry.NextIndex = (entry.NextIndex + 1) % entry.Instances.Length;
			return stolen;
		}
	}
}
