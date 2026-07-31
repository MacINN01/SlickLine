using UnityEngine;

namespace Slickline
{
	/// <summary>
	/// The depot's idle life: everything that happens when neither player is doing anything.
	/// Spawned at runtime by <see cref="SlicklineBootstrap"/> - like SlicklineAudio, it exists so
	/// the scene carries no wiring and a rebuilt arena gets its atmosphere for free.
	///
	/// Three strands, all driven off state the game already tracks:
	///
	/// - **Air.** Dust motes and a thin drifting haze over the whole arena, built from the shared
	///   particle factory. Constant and independent of play - the room is dusty whether or not
	///   anyone is fighting in it.
	/// - **The slick.** Bubbles surface on random oiled cells, visually and (sparsely) audibly,
	///   and a gurgling loop whose volume follows <see cref="OilField.OilCellCount"/> - the more
	///   of the floor the Slick owns, the more the room sounds like something alive. Zero oil is
	///   genuinely silent, which is itself information.
	/// - **Dread.** A constant industrial bed (hum + wind), distant one-shot creaks and drips on a
	///   long random timer, a beating drone that fades in over the round's last thirty seconds
	///   (matching the HUD clock going red), and a heartbeat that rises as either player drops
	///   below a third of their health. Everything but the bed stops when the round ends: the
	///   round-end scene is meant to feel like the pressure coming off.
	///
	/// All sound goes through SlicklineAudio's loop starvation, so nothing here can leave audio
	/// running after a restart. All randomness that shapes the *feel* (bubble placement, one-shot
	/// choice) uses UnityEngine.Random - unlike the lamps, nothing downstream needs it
	/// reproducible.
	/// </summary>
	public class ArenaAmbience : MonoBehaviour
	{
		[Header("Volumes")]
		[Tooltip("The always-on industrial bed. Quiet by design - it should disappear until you listen for it.")]
		[Range(0f, 1f)] public float BedVolume = 0.20f;

		[Tooltip("Oil gurgle at full coverage. Scales down linearly with live oil cells.")]
		[Range(0f, 1f)] public float OilVolumeMax = 0.28f;

		[Tooltip("The endgame drone at zero seconds remaining. Fades in over the last 30 s.")]
		[Range(0f, 1f)] public float TensionVolumeMax = 0.32f;

		[Tooltip("Heartbeat when a player is at death's door. Fades in below 35% health.")]
		[Range(0f, 1f)] public float HeartbeatVolumeMax = 0.40f;

		[Header("Timing")]
		[Tooltip("Seconds between distant depot one-shots (creaks, drips, clanks), rolled uniformly.")]
		public Vector2 DepotSoundInterval = new Vector2(9f, 24f);

		[Tooltip("Oil cell count treated as 'full coverage' for the gurgle and bubble rates.")]
		public int OilCellsForFullEffect = 2500;

		private const float TensionWindowSeconds = 30f;
		private const float HeartbeatBelowFraction = 0.35f;

		private ParticleSystem _dust;
		private ParticleSystem _haze;
		private ParticleSystem _bubbles;

		private float _depotSoundTimer;
		private float _bubbleTimer;

		private void Start()
		{
			// Start, not Awake: OilField and RoundManager register themselves during Awake, and
			// the particle bounds below want the field's final size.
			BuildAirParticles();
			BuildBubbleParticles();
			_depotSoundTimer = Random.Range(DepotSoundInterval.x, DepotSoundInterval.y);
		}

		private void Update()
		{
			float coverage = OilCoverage01();

			TickLoops(coverage);
			TickDepotSounds();
			TickBubbles(coverage);
		}

		#region Audio

		private void TickLoops(float coverage)
		{
			// The bed survives the round ending - an empty depot still hums.
			SlicklineAudio.MaintainLoop("ambience_bed", BedVolume);

			RoundManager round = RoundManager.Instance;
			bool playing = round != null && round.State == RoundState.Playing;
			if (!playing)
			{
				return;
			}

			if (coverage > 0.01f)
			{
				SlicklineAudio.MaintainLoop("oil_loop", coverage * OilVolumeMax);
			}

			if (round.TimeRemaining <= TensionWindowSeconds)
			{
				float ramp = 1f - Mathf.Clamp01(round.TimeRemaining / TensionWindowSeconds);
				SlicklineAudio.MaintainLoop("tension_loop", ramp * TensionVolumeMax);
			}

			float worstHealth = WorstHealthFraction(round);
			if (worstHealth < HeartbeatBelowFraction)
			{
				float ramp = 1f - worstHealth / HeartbeatBelowFraction;
				SlicklineAudio.MaintainLoop("heartbeat", ramp * HeartbeatVolumeMax);
			}
		}

		/// <summary>Lowest health fraction among living players - whoever is closest to dying sets the pulse.</summary>
		private static float WorstHealthFraction(RoundManager round)
		{
			float worst = 1f;
			for (int i = 0; i < round.PlayerCount; i++)
			{
				SlicklinePlayer player = round.GetPlayer(i);
				if (player == null || !player.IsAlive || player.Health == null
					|| player.Health.MaximumHealth <= 0f)
				{
					continue;
				}
				worst = Mathf.Min(worst, player.Health.CurrentHealth / player.Health.MaximumHealth);
			}
			return worst;
		}

		private void TickDepotSounds()
		{
			_depotSoundTimer -= Time.deltaTime;
			if (_depotSoundTimer > 0f)
			{
				return;
			}
			_depotSoundTimer = Random.Range(DepotSoundInterval.x, DepotSoundInterval.y);

			// Creaks are the depot's default voice; drips and clanks are rarer punctuation.
			float roll = Random.value;
			string name = roll < 0.5f ? "creak" : roll < 0.8f ? "drip" : "clank_distant";
			SlicklineAudio.PlayVaried(name, Random.Range(0.10f, 0.20f));
		}

		#endregion

		#region Particles

		private void BuildAirParticles()
		{
			Vector2 center = ArenaCenter(out Vector2 size);

			// Dust: pinpricks catching the light, drifting on a slow wind.
			_dust = SlicklineParticles.CreateSystem("AmbienceDust", transform,
				SlicklineParticles.AdditiveMaterial(), 15, 160);
			ConfigureDrifter(_dust, center, size,
				rate: 9f, lifetime: new Vector2(7f, 14f), sizeRange: new Vector2(0.05f, 0.14f),
				color: new Color(1f, 0.92f, 0.75f), alphaRange: new Vector2(0.08f, 0.20f),
				noiseStrength: 0.22f);

			// Haze: a few huge, nearly invisible smudges. Together they read as air, not sprites.
			_haze = SlicklineParticles.CreateSystem("AmbienceHaze", transform,
				SlicklineParticles.AlphaMaterial(), 20, 32);
			ConfigureDrifter(_haze, center, size,
				rate: 1.2f, lifetime: new Vector2(12f, 22f), sizeRange: new Vector2(4f, 8f),
				color: new Color(0.05f, 0.06f, 0.09f), alphaRange: new Vector2(0.04f, 0.08f),
				noiseStrength: 0.12f);
		}

		/// <summary>The shared shape of both air layers: born anywhere over the arena, drifting east on a noisy breeze.</summary>
		private static void ConfigureDrifter(ParticleSystem system, Vector2 center, Vector2 size,
			float rate, Vector2 lifetime, Vector2 sizeRange, Color color, Vector2 alphaRange,
			float noiseStrength)
		{
			system.Stop(true, ParticleSystemStopBehavior.StopEmittingAndClear);

			ParticleSystem.MainModule main = system.main;
			main.startLifetime = new ParticleSystem.MinMaxCurve(lifetime.x, lifetime.y);
			main.startSize = new ParticleSystem.MinMaxCurve(sizeRange.x, sizeRange.y);
			main.startSpeed = 0f;
			main.startColor = new ParticleSystem.MinMaxGradient(
				new Color(color.r, color.g, color.b, alphaRange.x),
				new Color(color.r, color.g, color.b, alphaRange.y));
			// Prewarm so the first frame of a round already has air in it, rather than dust
			// visibly "starting up" after every restart.
			main.prewarm = true;

			ParticleSystem.EmissionModule emission = system.emission;
			emission.enabled = true;
			emission.rateOverTime = rate;

			ParticleSystem.ShapeModule shape = system.shape;
			shape.enabled = true;
			shape.shapeType = ParticleSystemShapeType.Box;
			shape.position = center;
			shape.scale = new Vector3(size.x, size.y, 0f);

			// The breeze: a steady easterly plus per-particle wander. Velocity, not force, so the
			// motes glide instead of accelerating.
			ParticleSystem.VelocityOverLifetimeModule velocity = system.velocityOverLifetime;
			velocity.enabled = true;
			velocity.space = ParticleSystemSimulationSpace.World;
			velocity.x = new ParticleSystem.MinMaxCurve(0.08f, 0.2f);
			velocity.y = new ParticleSystem.MinMaxCurve(-0.06f, 0.06f);
			// Unity requires all three axes to share a curve mode; a defaulted z (plain constant)
			// next to the two-constant x/y throws every frame the system simulates.
			velocity.z = new ParticleSystem.MinMaxCurve(0f, 0f);

			ParticleSystem.NoiseModule noise = system.noise;
			noise.enabled = true;
			noise.strength = noiseStrength;
			noise.frequency = 0.08f;
			noise.scrollSpeed = 0.04f;

			// Fade in and out over the lifetime, so nothing pops into or out of existence.
			ParticleSystem.ColorOverLifetimeModule colorOverLifetime = system.colorOverLifetime;
			colorOverLifetime.enabled = true;
			Gradient gradient = new Gradient();
			gradient.SetKeys(
				new[] { new GradientColorKey(Color.white, 0f), new GradientColorKey(Color.white, 1f) },
				new[]
				{
					new GradientAlphaKey(0f, 0f),
					new GradientAlphaKey(1f, 0.2f),
					new GradientAlphaKey(1f, 0.75f),
					new GradientAlphaKey(0f, 1f)
				});
			colorOverLifetime.color = new ParticleSystem.MinMaxGradient(gradient);

			system.Play();
		}

		private void BuildBubbleParticles()
		{
			// Just above the oil layer (-50), below every prop and character.
			_bubbles = SlicklineParticles.CreateSystem("OilBubbles", transform,
				SlicklineParticles.AlphaMaterial(), -45, 64);

			ParticleSystem.MainModule main = _bubbles.main;
			main.startLifetime = new ParticleSystem.MinMaxCurve(0.4f, 0.7f);
			main.startSize = new ParticleSystem.MinMaxCurve(0.08f, 0.2f);
			main.startSpeed = 0f;

			ParticleSystem.ColorOverLifetimeModule colorOverLifetime = _bubbles.colorOverLifetime;
			colorOverLifetime.enabled = true;
			// A shade lighter than the oil it sits on - a highlight on the surface tension - dying
			// back into nothing as the bubble breaks.
			colorOverLifetime.color = SlicklineParticles.FadeGradient(
				new Color(0.22f, 0.19f, 0.30f), new Color(0.13f, 0.11f, 0.19f), 0.55f, 0.4f);

			ParticleSystem.SizeOverLifetimeModule sizeOverLifetime = _bubbles.sizeOverLifetime;
			sizeOverLifetime.enabled = true;
			// Swell, then burst: grows to full size and collapses in the last fifth of its life.
			AnimationCurve swell = new AnimationCurve(
				new Keyframe(0f, 0.3f), new Keyframe(0.8f, 1f), new Keyframe(1f, 0.1f));
			sizeOverLifetime.size = new ParticleSystem.MinMaxCurve(1f, swell);
		}

		private void TickBubbles(float coverage)
		{
			if (coverage <= 0f || _bubbles == null)
			{
				return;
			}

			_bubbleTimer -= Time.deltaTime;
			if (_bubbleTimer > 0f)
			{
				return;
			}
			// More slick, faster simmer: 1.2 s between bubbles at a puddle, 0.15 s at full spread.
			_bubbleTimer = Mathf.Lerp(1.2f, 0.15f, coverage);

			if (!TryFindOiledCell(out Vector2 position))
			{
				return;
			}

			ParticleSystem.EmitParams emit = new ParticleSystem.EmitParams
			{
				position = new Vector3(position.x, position.y, 0f)
			};
			_bubbles.Emit(emit, Random.Range(1, 3));

			// Only some bubbles are audible, and barely: the slick simmers, it does not boil.
			if (Random.value < 0.3f)
			{
				SlicklineAudio.PlayVaried("oil_bubble", 0.05f + coverage * 0.13f);
			}
		}

		/// <summary>
		/// Rejection-samples the grid for an oiled cell. With any real slick on the map a handful
		/// of tries is plenty; when oil is scarce, failing quietly just means no bubble this tick,
		/// which is the right look for a scarce slick anyway.
		/// </summary>
		private static bool TryFindOiledCell(out Vector2 position)
		{
			OilField field = OilField.Instance;
			if (field != null && field.Width > 0)
			{
				for (int attempt = 0; attempt < 10; attempt++)
				{
					Vector2 candidate = field.CellCenter(
						Random.Range(0, field.Width), Random.Range(0, field.Height));
					if (field.IsOiled(candidate))
					{
						position = candidate;
						return true;
					}
				}
			}
			position = default;
			return false;
		}

		#endregion

		private float OilCoverage01()
		{
			OilField field = OilField.Instance;
			if (field == null || OilCellsForFullEffect <= 0)
			{
				return 0f;
			}
			return Mathf.Clamp01(field.OilCellCount / (float)OilCellsForFullEffect);
		}

		private Vector2 ArenaCenter(out Vector2 size)
		{
			OilField field = OilField.Instance;
			if (field == null)
			{
				size = new Vector2(44f, 44f);
				return Vector2.zero;
			}
			size = field.ArenaSize;
			// The grid's origin is its bottom-left corner; the centre cell's position is the
			// closest public thing to the arena's true middle.
			return field.CellCenter(field.Width / 2, field.Height / 2);
		}
	}
}
