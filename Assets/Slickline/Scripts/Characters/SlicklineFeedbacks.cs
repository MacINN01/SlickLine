using MoreMountains.Feedbacks;
using MoreMountains.Tools;
using MoreMountains.TopDownEngine;
using UnityEngine;

namespace Slickline
{
	/// <summary>
	/// Fills the Health component's feedback slot, which shipped empty.
	///
	/// Only the death slot is filled, and only with a freeze frame. Per-hit feedback already exists
	/// and is hand-rolled - SlicklinePlayer flashes and punches the role disc, every damage source
	/// spawns its own ring and calls ArenaCamera.Shake - so binding a second copy of that to
	/// DamageMMFeedbacks would give the same effect two owners. A freeze frame is the one thing the
	/// engine offers here that the game does not already do, and it needs no art: an elimination
	/// ends the round, and stopping time for a few frames punctuates it.
	///
	/// Feedbacks are built in code, like the HUD and the arena, so a regenerated scene carries them
	/// without anything to re-bind by hand. When real art arrives, particles and sound are extra
	/// entries on this same MMF_Player rather than a new system.
	/// </summary>
	public static class SlicklineFeedbacks
	{
		/// <summary>Seconds of frozen time when a character dies. Short on purpose: this is a beat, not a pause.</summary>
		public const float DeathFreezeFrameDuration = 0.06f;

		public static void Install(GameObject characterObject, Health health)
		{
			if (characterObject == null || health == null || health.DeathMMFeedbacks != null)
			{
				return;
			}

			// MMTimeManager is what actually listens for freeze frame events; without one in the
			// scene the feedback plays and nothing happens. MMSingleton creates it on first access.
			if (!MMTimeManager.HasInstance)
			{
				_ = MMTimeManager.Instance;
			}

			GameObject holder = new GameObject("DeathFeedbacks");
			holder.transform.SetParent(characterObject.transform, false);

			MMF_Player feedbacks = holder.AddComponent<MMF_Player>();
			if (feedbacks.AddFeedback(typeof(MMF_FreezeFrame)) is MMF_FreezeFrame freeze)
			{
				freeze.FreezeFrameDuration = DeathFreezeFrameDuration;
			}

			// AutoInitialization is on by default, so a player built after Health has already
			// initialized still sets itself up the first time it is played.
			health.DeathMMFeedbacks = feedbacks;
		}
	}
}
