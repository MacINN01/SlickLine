using System.Collections.Generic;
using UnityEngine;

namespace Slickline
{
	/// <summary>
	/// Hunter ability - Motion Sensor.
	/// One use per round. Drops a ping on every living Slick for a couple of seconds.
	///
	/// The markers track their target for the duration rather than freezing at the position the
	/// Slick held at activation. A frozen snapshot reads as a bug the moment the Slick moves, and
	/// "reveal for 2 seconds" is the intent either way.
	/// </summary>
	public class HunterMotionSensor : SlicklineAbility
	{
		[Header("Motion sensor")]
		[Tooltip("How long the pings stay on screen.")]
		public float RevealDuration = 2f;

		public Color PingColor = new Color(0.4f, 1f, 0.75f, 0.95f);

		public float PingRadius = 1.1f;

		private readonly List<Transform> _pings = new List<Transform>(4);
		private readonly List<SlicklinePlayer> _pingTargets = new List<SlicklinePlayer>(4);
		private float _revealEndsAt;

		protected override void Initialization()
		{
			base.Initialization();

			AbilityLabel = "SENSOR";
			if (string.IsNullOrEmpty(InputHint))
			{
				InputHint = "Q";
			}
			// Single use per round, regardless of what the inspector says about cooldown.
			MaximumCharges = 1;
			ChargesRemaining = 1;
		}

		protected override void OnAbilityUsed()
		{
			RoundManager round = RoundManager.Instance;
			if (round == null)
			{
				return;
			}

			ClearPings();
			_revealEndsAt = Time.time + RevealDuration;

			for (int i = 0; i < round.PlayerCount; i++)
			{
				SlicklinePlayer target = round.GetPlayer(i);
				if (target == null || !target.IsAlive || target.Role != PlayerRole.Slick)
				{
					continue;
				}

				// The half of the gadget that matters. A ping ring drawn over a Slick that is faded
				// to 6% alpha in its own oil marks a spot with nothing visible on it - which is what
				// this did for as long as concealment has existed: rings, no reveal. The sensor is
				// the designed counter to hiding, so it strips the concealment for as long as the
				// ping lasts.
				target.GetComponent<SlickConcealment>()?.Reveal(RevealDuration);

				GameObject ping = new GameObject("MotionPing");
				SpriteRenderer renderer = ping.AddComponent<SpriteRenderer>();
				renderer.sprite = SlicklineShapes.Ring(64, 0.22f);
				renderer.color = PingColor;
				renderer.sortingOrder = 30;
				ping.transform.localScale = Vector3.one * (PingRadius * 2f);
				ping.transform.position = target.Position;

				_pings.Add(ping.transform);
				_pingTargets.Add(target);
			}
		}

		public override void ProcessAbility()
		{
			base.ProcessAbility();

			if (_pings.Count == 0)
			{
				return;
			}

			if (Time.time >= _revealEndsAt)
			{
				ClearPings();
				return;
			}

			// Pulse so the ping reads as an active sweep rather than a static circle.
			float pulse = 0.85f + 0.25f * Mathf.Sin(Time.time * 12f);

			for (int i = 0; i < _pings.Count; i++)
			{
				if (_pings[i] == null || _pingTargets[i] == null)
				{
					continue;
				}
				_pings[i].position = _pingTargets[i].Position;
				_pings[i].localScale = Vector3.one * (PingRadius * 2f * pulse);
			}
		}

		private void ClearPings()
		{
			for (int i = 0; i < _pings.Count; i++)
			{
				if (_pings[i] != null)
				{
					Destroy(_pings[i].gameObject);
				}
			}
			_pings.Clear();
			_pingTargets.Clear();
		}

		private void OnDestroy()
		{
			ClearPings();
		}
	}
}
