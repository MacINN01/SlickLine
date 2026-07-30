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

		public RoundState State { get; private set; } = RoundState.Playing;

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

			// Music stops with the round, so the sting lands in silence rather than over a loop.
			SlicklineAudio.SetLoop(SoundLoop.Music, false);
			SlicklineAudio.SetLoop(SoundLoop.Flamethrower, false);
			SlicklineAudio.Play(result == RoundState.HuntersWin ? SoundCue.HuntersWin : SoundCue.SlicksWin);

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
