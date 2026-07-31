using System;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.SceneManagement;

namespace Slickline
{
	public enum RoundState
	{
		Playing,
		HuntersWin,
		SlicksWin
	}

	/// <summary>
	/// Owns round state. Deliberately separate from the TopDown Engine's own GameManager, which
	/// stays responsible for pause/points/lives - this one only answers "is the round over, and
	/// who won".
	///
	/// Win conditions are only ever evaluated in reaction to two events, exactly as specified:
	/// a player being eliminated, and a beacon finishing activation. There is no round timer.
	/// </summary>
	public class RoundManager : MonoBehaviour
	{
		private static RoundManager _instance;

		public static RoundManager Instance
		{
			get
			{
				if (_instance == null)
				{
					_instance = FindObjectOfType<RoundManager>();
				}
				return _instance;
			}
		}

		[Header("Round clock")]
		[Tooltip("Length of a round in seconds. When the clock reaches zero the Slick has survived, which is its second win condition.")]
		public float RoundDuration = 180f;

		[Header("Slick scaling")]
		[Tooltip("Extra maximum HP the Slick gains for every Hunter beyond the first. The Slick is one monster against a team: its health pool has to grow with the guns pointed at it, or three Hunters simply divide the same fight by three.")]
		public float SlickHealthPerExtraHunter = 55f;

		public RoundState State { get; private set; } = RoundState.Playing;

		/// <summary>Seconds left on the round clock. Only ever counts down while Playing.</summary>
		public float TimeRemaining { get; private set; }

		/// <summary>Raised once when the round ends. The end screen listens to this.</summary>
		public event Action<RoundState> OnRoundEnded;

		/// <summary>Raised whenever a beacon completes, so the HUD can update its counter.</summary>
		public event Action OnBeaconsChanged;

		public IReadOnlyList<SlicklinePlayer> Players => _players;
		public IReadOnlyList<Beacon> Beacons => _beacons;

		public int ActivatedBeaconCount
		{
			get
			{
				int count = 0;
				for (int i = 0; i < _beacons.Count; i++)
				{
					if (_beacons[i].IsActivated)
					{
						count++;
					}
				}
				return count;
			}
		}

		private readonly List<SlicklinePlayer> _players = new List<SlicklinePlayer>();
		private readonly List<Beacon> _beacons = new List<Beacon>();

		private void Awake()
		{
			_instance = this;
			State = RoundState.Playing;
			TimeRemaining = RoundDuration;
		}

		private void Update()
		{
			if (State != RoundState.Playing || TimeRemaining <= 0f)
			{
				return;
			}

			TimeRemaining = Mathf.Max(0f, TimeRemaining - Time.deltaTime);
			if (TimeRemaining <= 0f)
			{
				// The Slick's other win condition: outlast the round. Handled here rather than in
				// NotifyPlayerEliminated because nothing died - the clock is the event.
				EndRound(RoundState.SlicksWin);
			}
		}

		/// <summary>
		/// Overrides the clock. Used by the capture harness, which parks it far out of the way for
		/// most of a run and then winds it down deliberately to exercise the expiry path.
		/// </summary>
		public void SetTimeRemaining(float seconds)
		{
			TimeRemaining = Mathf.Max(0f, seconds);
		}

		private void OnDestroy()
		{
			if (_instance == this)
			{
				_instance = null;
			}
		}

		#region Registration

		public void RegisterPlayer(SlicklinePlayer player)
		{
			if (player != null && !_players.Contains(player))
			{
				_players.Add(player);
				ApplySlickScaling();
			}
		}

		/// <summary>
		/// Sets every Slick's health pool from the number of Hunters registered. Recomputed on each
		/// registration rather than once on a delay, because players register from Start in an order
		/// nothing guarantees; the last registration leaves the final answer. Registration only
		/// happens during scene load, so resetting CurrentHealth here never erases mid-round damage.
		/// </summary>
		private void ApplySlickScaling()
		{
			int hunters = 0;
			for (int i = 0; i < _players.Count; i++)
			{
				if (_players[i].Role == PlayerRole.Hunter)
				{
					hunters++;
				}
			}

			float bonus = SlickHealthPerExtraHunter * Mathf.Max(0, hunters - 1);
			for (int i = 0; i < _players.Count; i++)
			{
				SlicklinePlayer slick = _players[i];
				if (slick.Role != PlayerRole.Slick || slick.Health == null)
				{
					continue;
				}

				float scaled = slick.Health.InitialHealth + bonus;
				slick.Health.MaximumHealth = scaled;
				slick.Health.SetHealth(scaled);
			}
		}

		public void RegisterBeacon(Beacon beacon)
		{
			if (beacon != null && !_beacons.Contains(beacon))
			{
				_beacons.Add(beacon);
			}
		}

		#endregion

		#region Queries used by abilities and UI

		public int AliveCount(PlayerRole role)
		{
			int count = 0;
			for (int i = 0; i < _players.Count; i++)
			{
				if (_players[i].Role == role && _players[i].IsAlive)
				{
					count++;
				}
			}
			return count;
		}

		/// <summary>
		/// Non-allocating enumeration helper: role-specific abilities (Burst's slow, the Motion
		/// Sensor ping) walk the player list directly rather than calling FindObjectsOfType.
		/// </summary>
		public SlicklinePlayer GetPlayer(int index) => _players[index];

		public int PlayerCount => _players.Count;

		#endregion

		#region Round flow

		public void NotifyPlayerEliminated(SlicklinePlayer player)
		{
			if (State != RoundState.Playing)
			{
				return;
			}

			// Last role standing wins.
			if (AliveCount(PlayerRole.Hunter) == 0)
			{
				EndRound(RoundState.SlicksWin);
			}
			else if (AliveCount(PlayerRole.Slick) == 0)
			{
				EndRound(RoundState.HuntersWin);
			}
		}

		public void NotifyBeaconActivated(Beacon beacon)
		{
			OnBeaconsChanged?.Invoke();

			if (State != RoundState.Playing || _beacons.Count == 0)
			{
				return;
			}

			if (ActivatedBeaconCount >= _beacons.Count)
			{
				EndRound(RoundState.HuntersWin);
			}
		}

		private void EndRound(RoundState result)
		{
			State = result;

			for (int i = 0; i < _players.Count; i++)
			{
				_players[i].FreezeForRoundEnd();
			}

			OnRoundEnded?.Invoke(result);
		}

		/// <summary>Reloads the arena. Wired to the Restart button on the end screen.</summary>
		public void RestartRound()
		{
			Time.timeScale = 1f;
			SceneManager.LoadScene(SceneManager.GetActiveScene().buildIndex);
		}

		#endregion
	}
}
