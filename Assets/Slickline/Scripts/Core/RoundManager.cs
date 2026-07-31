using System;
using System.Collections.Generic;
using MoreMountains.TopDownEngine;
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
	/// Win conditions are evaluated in reaction to three events: a player being eliminated, a
	/// beacon finishing activation, and the round clock reaching zero - which is the Slick's
	/// "survives until the round ends" win.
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

		[Header("Headstart")]
		[Tooltip("Seconds the Hunters stay frozen at round start while the Slick claims ground. The early game is supposed to be the monster's - without this the Hunter walks into an unclaimed arena and the power curve never happens. The round clock waits for it.")]
		public float SlickHeadstartSeconds = 10f;

		public RoundState State { get; private set; } = RoundState.Playing;

		/// <summary>Seconds left before the Hunters are released. 0 once the hunt is on.</summary>
		public float HeadstartRemaining { get; private set; }

		/// <summary>True while the Slick roams and the Hunters are still frozen.</summary>
		public bool InHeadstart => State == RoundState.Playing && HeadstartRemaining > 0f;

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
			HeadstartRemaining = SlickHeadstartSeconds;
		}

		private void Update()
		{
			if (State != RoundState.Playing || TimeRemaining <= 0f)
			{
				return;
			}

			// The headstart runs on scaled time, so the loadout screen (which holds timeScale at 0)
			// naturally delays it: the countdown only moves once play has actually begun.
			if (HeadstartRemaining > 0f)
			{
				HoldHunters(true);
				HeadstartRemaining = Mathf.Max(0f, HeadstartRemaining - Time.deltaTime);
				if (HeadstartRemaining <= 0f)
				{
					HoldHunters(false);
				}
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
		/// Freezes or releases every living Hunter. Reasserted each frame during the headstart
		/// rather than set once, because the loadout screen unfreezes everyone when it closes and
		/// the two systems have no ordering contract.
		/// </summary>
		private void HoldHunters(bool held)
		{
			for (int i = 0; i < _players.Count; i++)
			{
				SlicklinePlayer hunter = _players[i];
				if (hunter.Role != PlayerRole.Hunter || !hunter.IsAlive || hunter.Character == null)
				{
					continue;
				}

				CharacterStates.CharacterConditions condition =
					hunter.Character.ConditionState.CurrentState;
				if (held && condition == CharacterStates.CharacterConditions.Normal)
				{
					hunter.Character.Freeze();
				}
				else if (!held && condition == CharacterStates.CharacterConditions.Frozen)
				{
					hunter.Character.UnFreeze();
				}
			}
		}

		/// <summary>
		/// Overrides the clock. Used by the capture harness, which parks it far out of the way for
		/// most of a run and then winds it down deliberately to exercise the expiry path.
		/// </summary>
		public void SetTimeRemaining(float seconds)
		{
			TimeRemaining = Mathf.Max(0f, seconds);

			// The harness owns the clock; a ten-second freeze at the top of every scripted run
			// would break each scenario's assumption that both characters answer immediately.
			SkipHeadstart();
		}

		/// <summary>Ends the headstart early, releasing the Hunters. The capture harness's escape hatch.</summary>
		public void SkipHeadstart()
		{
			if (HeadstartRemaining > 0f)
			{
				HeadstartRemaining = 0f;
				HoldHunters(false);
			}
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
