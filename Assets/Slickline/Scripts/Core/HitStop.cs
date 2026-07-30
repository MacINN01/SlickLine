using System.Collections;
using UnityEngine;

namespace Slickline
{
	/// <summary>
	/// Frame-freeze on impact: drops Time.timeScale to near zero for a few tens of milliseconds,
	/// then restores it. The single cheapest way to make a hit feel like it connected.
	///
	/// Static entry point for the same reason ArenaCamera.Shake is one - anything that lands a
	/// hit can ask without holding a reference, and it degrades to a no-op in headless tests.
	/// Overlapping requests extend the freeze rather than stacking or fighting: five scatter
	/// pellets landing on one frame is still one hitstop.
	///
	/// Restores only if the timescale is still the one it set, so it can never stomp the
	/// engine's pause (which sets timescale to 0 through GameManager).
	/// </summary>
	public static class HitStop
	{
		private const float StoppedTimeScale = 0.05f;

		private static HitStopRunner _runner;
		private static float _resumeAtRealtime;
		private static bool _active;

		/// <param name="duration">Real-time seconds the freeze lasts. 0.03-0.05 for small hits, up to ~0.1 for a payoff hit.</param>
		public static void Do(float duration)
		{
			if (duration <= 0f || !Application.isPlaying)
			{
				return;
			}

			_resumeAtRealtime = Mathf.Max(_resumeAtRealtime, Time.realtimeSinceStartup + duration);

			if (_active)
			{
				return;
			}

			if (_runner == null)
			{
				GameObject go = new GameObject("HitStop") { hideFlags = HideFlags.HideAndDontSave };
				Object.DontDestroyOnLoad(go);
				_runner = go.AddComponent<HitStopRunner>();
			}

			// Never freeze on top of a pause or another system's slow-motion.
			if (Time.timeScale < 0.99f)
			{
				return;
			}

			_active = true;
			Time.timeScale = StoppedTimeScale;
			_runner.StartCoroutine(RestoreWhenDone());
		}

		private static IEnumerator RestoreWhenDone()
		{
			while (Time.realtimeSinceStartup < _resumeAtRealtime)
			{
				yield return null;
			}

			if (Mathf.Approximately(Time.timeScale, StoppedTimeScale))
			{
				Time.timeScale = 1f;
			}
			_active = false;
		}

		private class HitStopRunner : MonoBehaviour
		{
		}
	}
}
