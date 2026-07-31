using UnityEngine;
using UnityEngine.Rendering.Universal;

namespace Slickline
{
	/// <summary>
	/// Animates a Light2D's intensity so the depot's lamps read as real, slightly tired hardware
	/// instead of a painted-on glow.
	///
	/// Two modes, one component:
	///
	/// - healthy: a barely-there idle waver. Same two-sine trick as the burner flame
	///   (OilBurnerDevice) - two unrelated frequencies so the movement never settles into a
	///   visible beat. Amplitude stays under ten percent: the point is "electricity is alive",
	///   not "disco".
	/// - broken: a brownout state machine - dim, sputter, dark, surge, back to dim - with every
	///   duration rolled from a per-lamp RNG. One lamp on the map runs broken so somewhere is
	///   always half-dark and untrustworthy. Sputter bursts are kept short (under two-thirds of
	///   a second) and the machine always passes through a steady phase between them, so it can
	///   never sustain a fast strobe.
	///
	/// The seed is set by the scene builder from the lamp index, so every rebuild produces the
	/// same lamp personalities and a capture run stays comparable to the last one.
	/// </summary>
	public class LampFlicker : MonoBehaviour
	{
		[Tooltip("Steady-state intensity this lamp flickers around. Zero means: read it off the Light2D on Awake.")]
		public float BaseIntensity = 0f;

		[Tooltip("Healthy lamps waver; broken lamps run the brownout state machine (dim / sputter / dark / surge).")]
		public bool Broken = false;

		[Tooltip("Per-lamp RNG seed, set by the scene builder from the lamp index so rebuilds are reproducible.")]
		public int Seed = 0;

		[Tooltip("Optional fixture sprite under the lamp. A broken lamp dims it in step with the light, so the source and the pool never disagree.")]
		public SpriteRenderer Fixture;

		// Idle waver: frequency of the primary sine. The secondary runs at 2.45x, same as the
		// burner flame, for the same reason - the pair never lines up into a pulse.
		private const float WaverRate = 5.2f;

		private enum Phase { Dim, Sputter, Dark, Surge }

		private Light2D _light;
		private System.Random _rng;
		private Color _fixtureColor;
		private float _phaseOffset;

		private Phase _phase = Phase.Dim;
		private float _phaseTimeLeft;
		// Where the brownout level is and where it is heading; levels move, they do not snap,
		// except inside a sputter where snapping is the point.
		private float _level = 0.45f;
		private float _levelTarget = 0.45f;

		private void Awake()
		{
			_light = GetComponent<Light2D>();
			if (_light == null)
			{
				enabled = false;
				return;
			}
			if (BaseIntensity <= 0f)
			{
				BaseIntensity = _light.intensity;
			}
			if (Fixture != null)
			{
				_fixtureColor = Fixture.color;
			}
			_rng = new System.Random(Seed * 7919 + 12345);
			// Spread the healthy waver across lamps so the room set never breathes in unison.
			_phaseOffset = Seed * 2.399f;
			if (Broken)
			{
				EnterPhase(Phase.Dim);
			}
		}

		private void Update()
		{
			float intensity;
			if (Broken)
			{
				intensity = BaseIntensity * TickBrokenLevel();
				if (Fixture != null)
				{
					// The fixture is unlit sprite, so it has to fake its own dimming. Floor at
					// 15% rather than 0: a dead-black fixture reads as a deleted object, not a
					// dark lamp.
					float glow = Mathf.Max(0.15f, _level);
					Fixture.color = new Color(
						_fixtureColor.r * glow, _fixtureColor.g * glow,
						_fixtureColor.b * glow, _fixtureColor.a);
				}
			}
			else
			{
				float t = Time.time;
				intensity = BaseIntensity * (0.93f
					+ 0.05f * Mathf.Sin(t * WaverRate + _phaseOffset)
					+ 0.03f * Mathf.Sin(t * WaverRate * 2.45f + _phaseOffset * 1.7f));
			}
			_light.intensity = intensity;
		}

		private float TickBrokenLevel()
		{
			_phaseTimeLeft -= Time.deltaTime;
			if (_phaseTimeLeft <= 0f)
			{
				EnterPhase(NextPhase());
			}

			if (_phase == Phase.Sputter)
			{
				// Hard on/off chatter, resampled every frame. Short-lived by construction: the
				// phase duration is rolled at 0.25-0.6s and the machine exits to a steady phase.
				_level = _rng.NextDouble() < 0.5 ? 0.05f : 0.7f + 0.3f * (float)_rng.NextDouble();
			}
			else
			{
				// Steady phases slide toward their target instead of snapping, so a surge decays
				// like a filament and a brownout sags rather than steps.
				_level = Mathf.MoveTowards(_level, _levelTarget, Time.deltaTime * 2.2f);
			}
			return _level;
		}

		private Phase NextPhase()
		{
			switch (_phase)
			{
				case Phase.Dim:
					// Mostly keep limping along; sometimes cut out, rarely flare.
					double roll = _rng.NextDouble();
					if (roll < 0.45) return Phase.Sputter;
					if (roll < 0.80) return Phase.Dark;
					return Phase.Surge;
				case Phase.Sputter:
					return _rng.NextDouble() < 0.5 ? Phase.Dark : Phase.Dim;
				case Phase.Dark:
					return _rng.NextDouble() < 0.3 ? Phase.Surge : Phase.Dim;
				default: // Surge burns back down to the limp.
					return Phase.Dim;
			}
		}

		private void EnterPhase(Phase phase)
		{
			_phase = phase;
			switch (phase)
			{
				case Phase.Dim:
					_levelTarget = 0.45f;
					_phaseTimeLeft = Range(1.2f, 3.5f);
					break;
				case Phase.Sputter:
					_phaseTimeLeft = Range(0.25f, 0.6f);
					// The failing ballast is audible when it chatters. Quiet - it is one lamp in a
					// large room - and pitch off the lamp's own RNG so runs stay reproducible.
					SlicklineAudio.Play("lamp_buzz", 0.15f, 0.95f + 0.1f * (float)_rng.NextDouble());
					break;
				case Phase.Dark:
					_levelTarget = 0.04f;
					_phaseTimeLeft = Range(0.3f, 1.4f);
					break;
				case Phase.Surge:
					// Hot enough to read from across the map, not just from inside the corridor.
					_level = 1.3f;
					_levelTarget = 0.45f;
					_phaseTimeLeft = Range(0.35f, 0.7f);
					break;
			}
		}

		private float Range(float min, float max)
		{
			return min + (max - min) * (float)_rng.NextDouble();
		}
	}
}
