using UnityEngine;

namespace Slickline
{
	/// <summary>
	/// Time-scale feedback: hit stop and slow motion.
	///
	/// Hit stop is the cheapest weight a hit can be given - the game freezes for a few frames on
	/// impact, so a Charge that connects lands differently from one that whiffs even before the
	/// health bar moves. Slow motion is used once, on the round ending, so the last elimination
	/// reads before the end screen covers it.
	///
	/// Everything here runs on unscaled time and there is exactly one owner of Time.timeScale, so
	/// a hit stop that arrives during slow motion resolves to one value rather than two systems
	/// fighting over the clock. The component creates itself on first use: no scene wiring, and a
	/// scene without it (the self-test's, for instance) simply runs at normal speed.
	/// </summary>
	public class Juice : MonoBehaviour
	{
		/// <summary>Set false by the capture harness so screenshots are taken at a steady clock.</summary>
		public static bool Enabled = true;

		private static Juice _instance;

		private float _hitStopUntil;
		private float _hitStopScale = 1f;

		private float _slowMotionUntil;
		private float _slowMotionScale = 1f;
		private float _slowMotionBlendIn;
		private float _slowMotionStarted;

		private float _baseFixedDeltaTime = 0.02f;

		/// <summary>
		/// Freezes the game for a moment. Requests do not stack: the longest and deepest one wins,
		/// so a Burst landing on two Hunters in the same frame is one freeze, not two in a row.
		/// </summary>
		public static void HitStop(float seconds, float scale = 0.05f)
		{
			if (!Enabled || seconds <= 0f)
			{
				return;
			}

			Juice juice = Resolve();
			if (juice == null)
			{
				return;
			}

			juice._hitStopUntil = Mathf.Max(juice._hitStopUntil, Time.unscaledTime + seconds);
			juice._hitStopScale = Mathf.Min(juice._hitStopScale, Mathf.Clamp(scale, 0.01f, 1f));
		}

		/// <summary>
		/// Ramps the clock down to <paramref name="scale"/> and holds it there for
		/// <paramref name="duration"/> seconds of real time, then releases back to normal speed.
		/// </summary>
		public static void SlowMotion(float scale, float duration, float blendIn = 0.15f)
		{
			if (!Enabled || duration <= 0f)
			{
				return;
			}

			Juice juice = Resolve();
			if (juice == null)
			{
				return;
			}

			juice._slowMotionScale = Mathf.Clamp(scale, 0.05f, 1f);
			juice._slowMotionStarted = Time.unscaledTime;
			juice._slowMotionBlendIn = Mathf.Max(0.01f, blendIn);
			juice._slowMotionUntil = Time.unscaledTime + duration;
		}

		/// <summary>Drops every effect and puts the clock back to 1. Used when a round restarts.</summary>
		public static void ResetTime()
		{
			if (_instance != null)
			{
				_instance._hitStopUntil = 0f;
				_instance._slowMotionUntil = 0f;
				_instance._hitStopScale = 1f;
			}

			Time.timeScale = 1f;
			Time.fixedDeltaTime = _instance != null ? _instance._baseFixedDeltaTime : 0.02f;
		}

		private static Juice Resolve()
		{
			if (_instance != null)
			{
				return _instance;
			}

			if (!Application.isPlaying)
			{
				return null;
			}

			_instance = FindObjectOfType<Juice>();
			if (_instance == null)
			{
				GameObject go = new GameObject("Juice");
				go.hideFlags = HideFlags.DontSave;
				_instance = go.AddComponent<Juice>();
			}

			return _instance;
		}

		private void Awake()
		{
			_instance = this;
			_baseFixedDeltaTime = Time.fixedDeltaTime;
		}

		private void OnDestroy()
		{
			if (_instance == this)
			{
				_instance = null;
				// Never leave a scene reload running at 5% speed because a hit landed on the frame
				// the round ended.
				Time.timeScale = 1f;
				Time.fixedDeltaTime = _baseFixedDeltaTime;
			}
		}

		private void Update()
		{
			float now = Time.unscaledTime;
			float scale = 1f;

			if (now < _slowMotionUntil)
			{
				float blend = Mathf.Clamp01((now - _slowMotionStarted) / _slowMotionBlendIn);
				scale = Mathf.Lerp(1f, _slowMotionScale, blend);
			}

			if (now < _hitStopUntil)
			{
				scale = Mathf.Min(scale, _hitStopScale);
			}
			else
			{
				_hitStopScale = 1f;
			}

			Time.timeScale = scale;
			// Physics steps have to shrink with the clock or a freeze turns into a stutter of
			// oversized fixed updates when it releases.
			Time.fixedDeltaTime = _baseFixedDeltaTime * Mathf.Max(0.02f, scale);
		}
	}
}
