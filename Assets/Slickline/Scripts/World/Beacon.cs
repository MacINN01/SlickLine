using UnityEngine;

namespace Slickline
{
	/// <summary>
	/// A capture point the Hunters channel to win.
	///
	/// Rules, straight from the brief:
	/// - a Hunter inside the radius becomes the activator and drives progress up
	/// - a Slick inside the radius clears the activator; progress HALTS but never resets
	/// - on completion the radius is scrubbed of oil permanently (OilField seals those cells)
	/// - the round manager decides whether that was the last beacon
	///
	/// Presence is a distance check, not a trigger collider: with three beacons and two players
	/// that's six comparisons a frame, and it removes any chance of a missed OnTriggerExit
	/// leaving a stale activator behind - the exact bug trigger-based capture points always have.
	/// </summary>
	public class Beacon : MonoBehaviour
	{
		[Header("Activation")]
		[Tooltip("Seconds of uninterrupted Hunter presence needed to activate.")]
		public float ActivationTime = 8f;

		[Tooltip("Radius Hunters must stand inside, and the radius cleaned on activation.")]
		public float Radius = 3.5f;

		[Header("Look")]
		public Color IdleColor = new Color(0.55f, 0.78f, 0.95f, 0.85f);
		public Color ChannellingColor = new Color(1f, 0.82f, 0.25f, 0.95f);
		public Color ActivatedColor = new Color(0.35f, 0.98f, 0.72f, 0.95f);
		public Color BlockedColor = new Color(1f, 0.32f, 0.36f, 0.95f);

		[Header("Channel audio")]
		[Tooltip("Seconds between channel beeps at 0% progress.")]
		public float SlowTickInterval = 0.9f;

		[Tooltip("Seconds between channel beeps as the channel completes. Beeps closing up is the only warning the Slick gets that a beacon is about to fall.")]
		public float FastTickInterval = 0.22f;

		public bool IsActivated { get; private set; }

		/// <summary>0-1 channel progress. Never decreases.</summary>
		public float ActivationProgress { get; private set; }

		/// <summary>The Hunter currently channelling, or null if nobody is (or a Slick is present).</summary>
		public SlicklinePlayer CurrentActivator { get; private set; }

		/// <summary>True when a Slick is standing in the radius, for HUD/feedback.</summary>
		public bool IsContested { get; private set; }

		private SpriteRenderer _fillRenderer;
		private SpriteRenderer _ringRenderer;
		private float _nextTickTime;
		private bool _wasContested;

		private void Awake()
		{
			BuildVisuals();
		}

		private void Start()
		{
			RoundManager.Instance?.RegisterBeacon(this);
			UpdateVisuals();
		}

		private void Update()
		{
			if (IsActivated)
			{
				return;
			}

			RoundManager round = RoundManager.Instance;
			if (round == null || round.State != RoundState.Playing)
			{
				return;
			}

			EvaluateOccupants(round);

			// One beep on the frame a Slick takes the ring, not every frame it stands there: the
			// halt is an event, and the red pulse already carries the ongoing state.
			if (IsContested && !_wasContested)
			{
				SlicklineAudio.Play(SoundCue.BeaconBlocked, transform.position);
			}
			_wasContested = IsContested;

			if (CurrentActivator != null)
			{
				ActivationProgress += Time.deltaTime / Mathf.Max(0.01f, ActivationTime);
				HandleChannelTick();

				if (ActivationProgress >= 1f)
				{
					Activate();
				}
			}

			UpdateVisuals();
		}

		private void EvaluateOccupants(RoundManager round)
		{
			Vector2 center = transform.position;
			float radiusSquared = Radius * Radius;

			SlicklinePlayer hunterInside = null;
			IsContested = false;

			for (int i = 0; i < round.PlayerCount; i++)
			{
				SlicklinePlayer player = round.GetPlayer(i);
				if (player == null || !player.IsAlive)
				{
					continue;
				}
				if ((player.Position - center).sqrMagnitude > radiusSquared)
				{
					continue;
				}

				if (player.Role == PlayerRole.Slick)
				{
					IsContested = true;
				}
				else if (hunterInside == null)
				{
					hunterInside = player;
				}
			}

			// A Slick in the radius cancels the activator outright, whoever it was.
			CurrentActivator = IsContested ? null : hunterInside;
		}

		/// <summary>
		/// Beeps that close up as the channel fills. The world-space fill disc already shows
		/// progress, but only to whoever is looking at it - the accelerating beep is what tells a
		/// Slick on the far side of the arena that it is running out of time.
		/// </summary>
		private void HandleChannelTick()
		{
			if (Time.time < _nextTickTime)
			{
				return;
			}

			_nextTickTime = Time.time +
			                Mathf.Lerp(SlowTickInterval, FastTickInterval, ActivationProgress);
			SlicklineAudio.Play(SoundCue.BeaconTick, transform.position);
		}

		private void Activate()
		{
			IsActivated = true;
			ActivationProgress = 1f;
			CurrentActivator = null;

			// Permanently removes oil here and blocks future deposits (OilField's Sealed state).
			OilField.Instance?.SealArea(transform.position, Radius);

			EffectRing.Spawn(transform.position, Radius * 0.4f, Radius * 1.3f, 0.6f, ActivatedColor);
			EffectRing.Spawn(transform.position, 0.2f, Radius * 0.9f, 0.3f, new Color(1f, 1f, 1f, 0.8f), 0.4f);
			SlicklineVfx.Play(VfxKind.Sparks, transform.position, 2f, ActivatedColor);
			SlicklineAudio.Play(SoundCue.BeaconComplete, transform.position);
			ArenaCamera.Shake(0.5f, 0.45f);
			UpdateVisuals();

			RoundManager.Instance?.NotifyBeaconActivated(this);
		}

		#region Visuals

		private void BuildVisuals()
		{
			GameObject fill = new GameObject("BeaconFill");
			fill.transform.SetParent(transform, false);
			_fillRenderer = fill.AddComponent<SpriteRenderer>();
			_fillRenderer.sprite = SlicklineShapes.Disc();
			_fillRenderer.sortingOrder = -20;

			GameObject ring = new GameObject("BeaconRing");
			ring.transform.SetParent(transform, false);
			_ringRenderer = ring.AddComponent<SpriteRenderer>();
			_ringRenderer.sprite = SlicklineShapes.Ring(96, 0.10f);
			_ringRenderer.sortingOrder = -19;
			ring.transform.localScale = Vector3.one * (Radius * 2f);
		}

		private void UpdateVisuals()
		{
			Color color;
			if (IsActivated)
			{
				color = ActivatedColor;
			}
			else if (IsContested)
			{
				color = BlockedColor;
			}
			else if (CurrentActivator != null)
			{
				color = ChannellingColor;
			}
			else
			{
				color = IdleColor;
			}

			// A pulse while something is happening: slow while a Hunter channels, fast and urgent
			// while a Slick is standing in the ring blocking it.
			float pulse = 1f;
			if (!IsActivated && (CurrentActivator != null || IsContested))
			{
				float rate = IsContested ? 9f : 3.5f;
				pulse = 1f + Mathf.Sin(Time.time * rate) * 0.05f;
				color.a *= 0.75f + Mathf.Abs(Mathf.Sin(Time.time * rate)) * 0.25f;
			}

			_ringRenderer.color = color;
			_ringRenderer.transform.localScale = Vector3.one * (Radius * 2f * pulse);

			// The inner disc grows with progress: the capture bar, drawn in world space.
			float fillRadius = Radius * Mathf.Max(0.12f, ActivationProgress);
			_fillRenderer.transform.localScale = Vector3.one * (fillRadius * 2f);

			Color fillColor = color;
			fillColor.a *= 0.45f;
			_fillRenderer.color = fillColor;
		}

		#endregion

		private void OnDrawGizmosSelected()
		{
			Gizmos.color = new Color(1f, 0.85f, 0.2f, 0.6f);
			Gizmos.DrawWireSphere(transform.position, Radius);
		}
	}
}
