using MoreMountains.Feedbacks;
using UnityEngine;

namespace Slickline
{
	/// <summary>
	/// Floating damage numbers, driven by the engine's own MMFloatingTextSpawner and its pooled
	/// TextMeshPro prefab (both already in the project, both already pooled by MoreMountains).
	///
	/// The interesting part is not the spawner, it is the accumulator in front of it. The
	/// flamethrower deals 2.5 damage ten times a second: one number per damage event would be an
	/// unreadable stream of 2s and would say nothing about whether the Hunter is actually winning
	/// the exchange. So damage is summed per player and flushed as a single number once the target
	/// stops taking hits for FlushDelay, or once the running total gets big enough to be worth
	/// showing on its own. A sustained burn therefore reads as "23" a moment after it lands, and a
	/// Charge crit reads as "32" immediately.
	///
	/// SlicklinePlayer owns the health polling already, so it calls Report here rather than this
	/// component subscribing to anything.
	/// </summary>
	public class DamageNumbers : MonoBehaviour
	{
		[Header("Spawner")]
		[Tooltip("Assigned by the scene builder. Without it this component does nothing at all.")]
		public MMFloatingTextSpawner Spawner;

		[Tooltip("Must match the spawner's channel.")]
		public int Channel = 0;

		[Header("Accumulation")]
		[Tooltip("Seconds a target must go without taking damage before its running total pops. The whole reason a held flamethrower shows one number instead of forty.")]
		public float FlushDelay = 0.35f;

		[Tooltip("Running total that pops immediately without waiting for the delay, so burst damage lands on the frame it happened.")]
		public float ImmediateThreshold = 12f;

		[Header("Look")]
		[Tooltip("World units above the target the number appears.")]
		public float HeightOffset = 0.9f;

		[Tooltip("Damage that maps to intensity 1. Bigger hits get a bigger, longer-lived number.")]
		public float IntensityReference = 30f;

		[Tooltip("Sorting order forced onto the pooled text renderers, so numbers draw over the characters instead of under them.")]
		public int SortingOrder = 40;

		private static DamageNumbers _instance;

		private MMChannelData _channelData;
		private bool _sortingApplied;

		/// <summary>
		/// Adds damage to a target's running total. Static for the same reason the shake and the
		/// audio are: any damage source can call it without wiring a reference.
		/// </summary>
		public static void Report(SlicklinePlayer target, float amount)
		{
			if (target == null || amount <= 0f)
			{
				return;
			}

			if (_instance == null)
			{
				_instance = FindObjectOfType<DamageNumbers>();
				if (_instance == null)
				{
					return;
				}
			}

			_instance.Accumulate(target, amount);
		}

		private void Awake()
		{
			_instance = this;
			_channelData = new MMChannelData(MMChannelModes.Int, Channel, null);
		}

		private void OnDestroy()
		{
			if (_instance == this)
			{
				_instance = null;
			}
		}

		private void Accumulate(SlicklinePlayer target, float amount)
		{
			Pending pending = target.PendingDamageNumber;
			pending.Amount += amount;
			pending.FlushAt = Time.time + FlushDelay;
			target.PendingDamageNumber = pending;

			if (pending.Amount >= ImmediateThreshold)
			{
				Flush(target);
			}
		}

		private void Update()
		{
			ApplySortingOnce();

			RoundManager round = RoundManager.Instance;
			if (round == null)
			{
				return;
			}

			for (int i = 0; i < round.PlayerCount; i++)
			{
				SlicklinePlayer player = round.GetPlayer(i);
				if (player == null)
				{
					continue;
				}

				Pending pending = player.PendingDamageNumber;
				if (pending.Amount > 0f && Time.time >= pending.FlushAt)
				{
					Flush(player);
				}
			}
		}

		private void Flush(SlicklinePlayer target)
		{
			Pending pending = target.PendingDamageNumber;
			float amount = pending.Amount;

			pending.Amount = 0f;
			pending.FlushAt = 0f;
			target.PendingDamageNumber = pending;

			if (Spawner == null || amount < 1f)
			{
				return;
			}

			Vector3 position = target.Position + Vector2.up * HeightOffset;
			float intensity = Mathf.Clamp(amount / Mathf.Max(1f, IntensityReference), 0.6f, 2f);

			// Rounded to a whole number: fractional damage is an implementation detail of the
			// flamethrower's tick rate, not something a player should be reading mid-fight.
			MMFloatingTextSpawnEvent.Trigger(_channelData, position,
				Mathf.RoundToInt(amount).ToString(), Vector3.up, intensity);
		}

		/// <summary>
		/// The engine's pool is created on the spawner's first frame, and its prefab renders at
		/// sorting order 0 - underneath every character in this scene. Rather than fork the engine's
		/// prefab, the order is stamped onto the pooled instances once they exist.
		/// </summary>
		private void ApplySortingOnce()
		{
			if (_sortingApplied || Spawner == null)
			{
				return;
			}

			// The spawner itself draws nothing, so any renderer under it is a pooled text: finding
			// none simply means the pool has not been filled yet, and this runs again next frame.
			Renderer[] renderers = Spawner.GetComponentsInChildren<Renderer>(true);
			if (renderers.Length == 0)
			{
				return;
			}

			for (int i = 0; i < renderers.Length; i++)
			{
				renderers[i].sortingOrder = SortingOrder;
			}

			_sortingApplied = true;
		}

		/// <summary>Per-player accumulator state. Lives on the player so it dies with them.</summary>
		public struct Pending
		{
			public float Amount;
			public float FlushAt;
		}
	}
}
