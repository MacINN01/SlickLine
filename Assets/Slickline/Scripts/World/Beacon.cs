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

		public bool IsActivated { get; private set; }

		/// <summary>0-1 channel progress. Never decreases.</summary>
		public float ActivationProgress { get; private set; }

		/// <summary>The Hunter currently channelling, or null if nobody is (or a Slick is present).</summary>
		public SlicklinePlayer CurrentActivator { get; private set; }

		/// <summary>True when a Slick is standing in the radius, for HUD/feedback.</summary>
		public bool IsContested { get; private set; }

		[Tooltip("Seconds between the specks drawn in while a Hunter is channelling.")]
		public float ChannelSparkInterval = 0.18f;

		private SpriteRenderer _fillRenderer;
		private SpriteRenderer _ringRenderer;
		private float _nextSparkTime;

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

			if (CurrentActivator != null)
			{
				ActivationProgress += Time.deltaTime / Mathf.Max(0.01f, ActivationTime);
				SpawnChannelSparks();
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
		/// Specks flicked off the rim while a Hunter channels, faster as the beacon fills. Gives the
		/// eight-second channel something to watch besides a slowly growing disc, and doubles as the
		/// warning a nearby Slick needs - the rate is the progress.
		/// </summary>
		private void SpawnChannelSparks()
		{
			if (Time.time < _nextSparkTime)
			{
				return;
			}

			_nextSparkTime = Time.time + Mathf.Lerp(ChannelSparkInterval, ChannelSparkInterval * 0.35f,
				ActivationProgress);

			float angle = Random.Range(0f, Mathf.PI * 2f);
			Vector2 rim = (Vector2)transform.position +
			              new Vector2(Mathf.Cos(angle), Mathf.Sin(angle)) * Radius;
			Vector2 inward = ((Vector2)transform.position - rim).normalized;

			ImpactBurst.Spawn(rim, inward, 2, 2.2f, 0.12f,
				Color.Lerp(ChannellingColor, Color.white, ActivationProgress), 0.5f, 22f, -18);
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
			ImpactBurst.Spawn(transform.position, Vector2.zero, 24, Radius * 2f, 0.2f,
				ActivatedColor, 0.9f);

			ArenaCamera.Shake(0.5f, 0.45f);
			// Pulls out rather than in: a beacon completing is map information, so the frame it
			// lands on should show more of the map, not less.
			ArenaCamera.Punch(0.8f);
			Juice.HitStop(0.07f, 0.08f);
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
				// A channel that is nearly done beats almost as fast as a contested one, so the
				// last second of an eight-second capture is visible from across the arena.
				float rate = IsContested ? 9f : Mathf.Lerp(3.5f, 8f, ActivationProgress);
				pulse = 1f + Mathf.Sin(Time.time * rate) * Mathf.Lerp(0.05f, 0.09f, ActivationProgress);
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
