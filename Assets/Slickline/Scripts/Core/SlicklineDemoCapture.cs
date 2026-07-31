using System.Collections;
using System.Globalization;
using System.IO;
using MoreMountains.TopDownEngine;
using UnityEngine;

namespace Slickline
{
	/// <summary>
	/// Headless-ish verification harness. Not part of the game.
	///
	/// Launch the player with --capture and it takes over both characters, drives them through a
	/// scripted run that exercises every system in the brief (oil trail, Burst, Charge,
	/// flamethrower, beacon channel, elimination, end screen), writes a screenshot at each
	/// milestone, logs frame timings under an oil load, and quits.
	///
	/// It exists so the acceptance criteria can be checked without a human at the keyboard, and so
	/// the "200+ oil tiles above 30fps" claim is backed by numbers from an actual build rather than
	/// an assertion in a README.
	///
	/// Usage: Slickline.exe --capture --captureDir "C:\some\folder"
	/// </summary>
	public class SlicklineDemoCapture : MonoBehaviour
	{
		private const string CaptureFlag = "--capture";
		private const string DirectoryFlag = "--captureDir";

		/// <summary>Oil cells forced onto the field during the stress phase.</summary>
		private const float StressRadius = 13f;

		/// <summary>
		/// Open floor in the east hall, at least 23 m clear of every room a beacon can be dealt
		/// into. Where the Slick gets parked when a phase needs it outside every capture radius.
		/// The beacons are drawn into random rooms each round, so this cannot be an offset from
		/// wherever the beacon under test happens to have landed.
		/// </summary>
		private static readonly Vector3 SlickParkSpot = new Vector3(24f, 2f, 0f);

		private string _outputDirectory;
		private SlicklinePlayer _hunter;
		private SlicklinePlayer _slick;
		private CharacterMovement _hunterMovement;
		private CharacterMovement _slickMovement;
		private HunterWeapon _weapon;
		private int _shotIndex;
		private int _errorCount;
		private string _firstError;

		[RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.AfterSceneLoad)]
		private static void AutoStart()
		{
			string[] args = System.Environment.GetCommandLineArgs();
			string directory = null;
			bool capture = false;

			for (int i = 0; i < args.Length; i++)
			{
				if (args[i] == CaptureFlag)
				{
					capture = true;
				}
				else if (args[i] == DirectoryFlag && i + 1 < args.Length)
				{
					directory = args[i + 1];
				}
			}

			if (!capture)
			{
				return;
			}

			GameObject go = new GameObject("SlicklineDemoCapture");
			SlicklineDemoCapture harness = go.AddComponent<SlicklineDemoCapture>();
			harness._outputDirectory = string.IsNullOrEmpty(directory)
				? Path.Combine(Application.persistentDataPath, "capture")
				: directory;
			DontDestroyOnLoad(go);
		}

		/// <summary>
		/// Counts every Unity error and exception raised during the run.
		///
		/// Added after a run that "passed" every phase while throwing a NullReferenceException on
		/// every single frame for half its length - the phases only ever asserted on game values,
		/// so nothing noticed. A self-test that cannot fail on an exception storm is not a test.
		/// </summary>
		private void HandleLog(string message, string stackTrace, LogType type)
		{
			if (type != LogType.Exception && type != LogType.Error && type != LogType.Assert)
			{
				return;
			}

			_errorCount++;
			if (string.IsNullOrEmpty(_firstError))
			{
				_firstError = message;
			}
		}

		private void OnEnable()
		{
			Application.logMessageReceived += HandleLog;
		}

		private void OnDisable()
		{
			Application.logMessageReceived -= HandleLog;
		}

		private IEnumerator Start()
		{
			Directory.CreateDirectory(_outputDirectory);
			Application.targetFrameRate = -1; // uncapped, so the FPS numbers mean something

			// Give the scene a frame to register players and beacons.
			yield return null;
			yield return null;

			if (!ResolvePlayers())
			{
				Log("FAIL: could not find both players");
				Quit(1);
				yield break;
			}

			TakeControl();

			// Named pairs rather than a straight run of yields, so the guard below can say *which*
			// phase ended the round. Order is load-bearing and unchanged; see the notes inline.
			var phases = new (string Name, System.Func<IEnumerator> Run)[]
			{
				("loadout", Phase_Loadout),
				("round clock", Phase_RoundClock),
				("speed", Phase_SpeedComparison),
				("oil trail", Phase_OilTrail),
				("tank economy", Phase_TankEconomy),
				("creep", Phase_Creep),
				("showcase", Phase_Showcase),
				("burst", Phase_Burst),
				("charge", Phase_Charge),
				("pull", Phase_Pull),
				("slick hides", Phase_SlickHides),
				("regen", Phase_Regen),
				("motion sensor", Phase_MotionSensor),
				("flamethrower", Phase_Flamethrower),
				("ammo truck", Phase_AmmoTruck),
				// Fires the flamethrower, so it has to stay above the loadout phase like the others.
				("line of sight", Phase_LineOfSight),
				("harpoon", Phase_Harpoon),
				// Deliberately after every phase that fires the flamethrower: this one commits a kit
				// that drops it, and the phases above are measuring the weapon, not the menu.
				("loadout applied", Phase_LoadoutApplied),
				("dragline", Phase_Dragline),
				("oil burner", Phase_OilBurner),
				("oil stress", Phase_OilStress),
				("audio", Phase_Audio),
				("beacon", Phase_Beacon),
				("elimination", Phase_Elimination),
				("restart and clock expiry", Phase_RestartAndClockExpiry)
			};

			// Every phase but the last two expects a live round. When one ends it - by killing a
			// player it only meant to damage - the round manager freezes both characters and every
			// later phase quietly measures nothing: traps stop arming, beacons stop channelling,
			// burners stop burning, and the log fills with plausible zeros. That happened, and it
			// took reading four unrelated failures to find the one cause, so the harness now names
			// the culprit the moment it happens.
			for (int i = 0; i < phases.Length; i++)
			{
				yield return phases[i].Run();

				bool lastTwo = i >= phases.Length - 2;
				RoundManager round = RoundManager.Instance;
				if (!lastTwo && round != null && round.State != RoundState.Playing)
				{
					Log($"FAIL: the round ended ({round.State}) during the {phases[i].Name} phase. " +
					    "Every phase after this one is measuring a finished round - fix this first.");
				}
			}

			if (_errorCount == 0)
			{
				Log("ERRORS: 0 unity errors or exceptions during the whole run");
			}
			else
			{
				Log($"ERRORS: {_errorCount} unity errors/exceptions during the run (want 0). " +
				    $"First: {_firstError}");
			}

			Log("CAPTURE COMPLETE");
			yield return new WaitForSeconds(0.5f);

			// A run that threw is a failed run, whatever the phases measured.
			Quit(_errorCount == 0 ? 0 : 2);
		}

		#region Setup

		private bool ResolvePlayers()
		{
			RoundManager round = RoundManager.Instance;
			if (round == null)
			{
				return false;
			}

			for (int i = 0; i < round.PlayerCount; i++)
			{
				SlicklinePlayer player = round.GetPlayer(i);
				if (player.Role == PlayerRole.Hunter)
				{
					_hunter = player;
				}
				else
				{
					_slick = player;
				}
			}

			if (_hunter == null || _slick == null)
			{
				return false;
			}

			_hunterMovement = _hunter.Movement;
			_slickMovement = _slick.Movement;
			_weapon = _hunter.GetComponent<HunterWeapon>();

			Log($"players resolved: {_hunter.DisplayName} hp={_hunter.Health.CurrentHealth}, " +
			    $"{_slick.DisplayName} hp={_slick.Health.CurrentHealth}, beacons={round.Beacons.Count}");

			// The rooms are drawn at random, so record which board this run played: a screenshot set
			// is otherwise impossible to line up against the run that produced it.
			BeaconSpawner spawner = FindObjectOfType<BeaconSpawner>();
			if (spawner != null)
			{
				Log($"beacon rooms: {string.Join(", ", spawner.Layout)} (seed {spawner.LastSeed})");
			}

			return true;
		}

		private void TakeControl()
		{
			_hunterMovement.ScriptDrivenInput = true;
			_slickMovement.ScriptDrivenInput = true;

			// Mouse aim would overwrite the harness's aim direction every frame (the cursor sits
			// wherever the OS left it), so the weapon is switched to script-supplied aim.
			if (_weapon != null)
			{
				_weapon.UseMouseAim = false;
			}

			// The round clock would expire in the middle of this run and hand the Slick a win with
			// half the phases still to go. Parked far out of the way; Phase_RoundClock puts a real
			// value back long enough to measure it, and Phase_RestartAndClockExpiry runs it to zero.
			RoundManager.Instance?.SetTimeRemaining(9000f);
		}

		#endregion

		#region Phases

		/// <summary>
		/// Measures the Slick's steady-state speed on dry ground vs on oil, and the Hunter's for
		/// reference. The brief asks for at least a 30% difference between the Slick's two states.
		/// </summary>
		private IEnumerator Phase_SpeedComparison()
		{
			SlickOil oil = _slick.GetComponent<SlickOil>();
			TopDownController slickController = _slick.GetComponent<TopDownController>();
			TopDownController hunterController = _hunter.GetComponent<TopDownController>();

			// Stop the Slick laying oil so the "dry" measurement stays dry.
			float originalThreshold = oil.MinimumSpeedToDeposit;
			oil.MinimumSpeedToDeposit = 9999f;

			// A clear lane along the bottom of the arena, away from every wall.
			const float laneY = -18f;

			_slick.transform.position = new Vector3(-14f, laneY, 0f);
			OilField.Instance.RemoveOil(new Vector2(0f, laneY), 30f);
			yield return null;

			float drySpeed = 0f;
			yield return MeasureSpeed(slickController, Vector2.right, 1.6f, value => drySpeed = value);

			// Same lane, now pre-oiled.
			_slick.transform.position = new Vector3(-14f, laneY, 0f);
			for (float x = -16f; x <= 16f; x += 0.8f)
			{
				OilField.Instance.AddOil(new Vector2(x, laneY), 1.4f);
			}
			yield return null;

			float oilSpeed = 0f;
			yield return MeasureSpeed(slickController, Vector2.right, 1.6f, value => oilSpeed = value);

			// The Hunter reuses the exact same lane, one measurement at a time. Picking a second
			// lane risks landing inside a wall, where the speed reads normal and the result lies.
			_slick.transform.position = new Vector3(0f, laneY + 6f, 0f);
			OilField.Instance.RemoveOil(new Vector2(0f, laneY), 30f);
			_hunter.transform.position = new Vector3(-14f, laneY, 0f);
			yield return null;

			float hunterSpeed = 0f;
			yield return MeasureSpeed(hunterController, Vector2.right, 1.6f, value => hunterSpeed = value,
				useHunter: true);

			// Hunter in oil: the Slick's map control only means something if this number drops.
			for (float x = -16f; x <= 16f; x += 0.8f)
			{
				OilField.Instance.AddOil(new Vector2(x, laneY), 1.4f);
			}
			_hunter.transform.position = new Vector3(-14f, laneY, 0f);
			yield return null;

			float hunterOilSpeed = 0f;
			yield return MeasureSpeed(hunterController, Vector2.right, 1.6f, value => hunterOilSpeed = value,
				useHunter: true);

			oil.MinimumSpeedToDeposit = originalThreshold;
			OilField.Instance.RemoveOil(new Vector2(0f, laneY), 30f);

			float difference = drySpeed > 0f ? (oilSpeed - drySpeed) / drySpeed * 100f : 0f;
			float chaseGap = hunterSpeed > 0f ? (oilSpeed - hunterSpeed) / hunterSpeed * 100f : 0f;
			float hunterPenalty = hunterSpeed > 0f ? (1f - hunterOilSpeed / hunterSpeed) * 100f : 0f;
			Log($"SPEED: slick dry {drySpeed:F2} u/s | slick on oil {oilSpeed:F2} u/s | " +
			    $"difference {difference:F0}% (brief requires >=30%)");
			Log($"SPEED: hunter dry {hunterSpeed:F2} u/s | hunter on oil {hunterOilSpeed:F2} u/s " +
			    $"({hunterPenalty:F0}% slower in oil) | slick top speed is {chaseGap:F0}% over a dry hunter " +
			    $"(was +57%, catchable now)");

			yield return Shot("speed_comparison");
		}

		/// <summary>
		/// Drives a character in one direction and reports the average speed over the second half
		/// of the run, once acceleration has settled.
		/// </summary>
		private IEnumerator MeasureSpeed(TopDownController controller, Vector2 direction,
			float duration, System.Action<float> report, bool useHunter = false)
		{
			CharacterMovement movement = useHunter ? _hunterMovement : _slickMovement;
			float elapsed = 0f;
			float total = 0f;
			int samples = 0;

			while (elapsed < duration)
			{
				movement.SetMovement(direction);

				if (elapsed > duration * 0.5f)
				{
					total += controller.Speed.magnitude;
					samples++;
				}

				elapsed += Time.deltaTime;
				yield return null;
			}

			movement.SetMovement(Vector2.zero);
			report(samples > 0 ? total / samples : 0f);
		}

		/// <summary>
		/// Photographs the loadout screen without committing anything. The kit it would apply
		/// deletes one of the two gadgets, and the phases below still need both, so this one closes
		/// the screen with apply:false - the only place in the game that does.
		/// </summary>
		private IEnumerator Phase_Loadout()
		{
			LoadoutScreen screen = LoadoutScreen.Instance;
			if (screen == null)
			{
				Log("FAIL: no loadout screen in scene");
				yield break;
			}

			HunterLoadout.ResetToDefault();
			screen.Open();

			// The screen holds the game at timeScale 0, so anything scaled would wait forever here.
			yield return new WaitForSecondsRealtime(0.3f);

			yield return Shot("loadout_screen");

			yield return Phase_LoadoutIsClickable(screen);

			screen.Close(apply: false);
			Log($"loadout screen: opened at defaults ({HunterLoadout.Describe(_weapon)}), " +
			    $"closed without applying so both gadgets survive for the phases below");
		}

		/// <summary>
		/// Checks the screen can actually be *used*, not merely drawn.
		///
		/// This exists because the first version of it could not be. The project builds its input
		/// axes from scratch and had dropped the plain "Horizontal"/"Vertical" pair; uGUI's
		/// StandaloneInputModule reads them by name every frame, a missing axis throws rather than
		/// returning zero, and the throw lands inside ShouldActivateModule - so the module never
		/// activated, EventSystem.currentInputModule stayed null, and no button anywhere in the
		/// game could be clicked. Every phase still passed, because the harness only ever called
		/// Close() directly. Drawing a menu is not the same as offering one.
		///
		/// Three things are checked, in the order they fail: an input module is live, a screen-space
		/// raycast at the start button actually lands on it, and a synthesised click on a chip
		/// changes the selection.
		/// </summary>
		private IEnumerator Phase_LoadoutIsClickable(LoadoutScreen screen)
		{
			UnityEngine.EventSystems.EventSystem events = UnityEngine.EventSystems.EventSystem.current;

			if (events == null)
			{
				Log("LOADOUT INPUT: FAIL - no EventSystem in the scene, nothing is clickable");
				yield break;
			}

			// 1. Is a module live at all? This is the check that would have caught the axis bug.
			string module = events.currentInputModule == null
				? "NULL"
				: events.currentInputModule.GetType().Name;

			// 2. Does a click at the start button's own position reach the start button? Covers the
			//    canvas, the raycaster, sort order and anything drawn on top of it.
			string topHit = "nothing";
			bool startButtonReachable = false;
			UnityEngine.UI.Button start = screen.StartButton;

			if (start != null)
			{
				Vector2 screenPoint = RectTransformUtility.WorldToScreenPoint(
					null, start.transform.position);

				var pointer = new UnityEngine.EventSystems.PointerEventData(events) { position = screenPoint };
				var hits = new System.Collections.Generic.List<UnityEngine.EventSystems.RaycastResult>();
				events.RaycastAll(pointer, hits);

				if (hits.Count > 0)
				{
					topHit = hits[0].gameObject.name;
					startButtonReachable = hits[0].gameObject == start.gameObject
					                       || hits[0].gameObject.transform.IsChildOf(start.transform);
				}
			}

			// 3. Does clicking a chip actually change the kit? Exercises the button wiring itself.
			string gadgetBefore = HunterLoadout.Gadget.ToString();
			UnityEngine.UI.Button draglineChip = FindChipByName("Chip_Gadget_DRAGLINE");
			if (draglineChip != null)
			{
				UnityEngine.EventSystems.ExecuteEvents.Execute(draglineChip.gameObject,
					new UnityEngine.EventSystems.PointerEventData(events),
					UnityEngine.EventSystems.ExecuteEvents.pointerClickHandler);
			}
			yield return null;

			bool clickChangedKit = HunterLoadout.Gadget.ToString() != gadgetBefore;

			// Put the default back - this phase is a probe, not a kit choice.
			HunterLoadout.Gadget = HunterLoadout.GadgetKind.MotionSensor;
			screen.Refresh();

			Log($"LOADOUT INPUT: input module={module} (want not NULL) | raycast at the start " +
			    $"button hit '{topHit}', reaches the button={startButtonReachable} (want True) | " +
			    $"clicking the DRAGLINE chip changed the kit={clickChangedKit} (want True), " +
			    $"selected={(events.currentSelectedGameObject != null ? events.currentSelectedGameObject.name : "none")}");

			if (module == "NULL" || !startButtonReachable || !clickChangedKit)
			{
				Log("LOADOUT INPUT: FAIL - the screen is drawn but cannot be operated");
			}
		}

		private UnityEngine.UI.Button FindChipByName(string name)
		{
			UnityEngine.UI.Button[] buttons =
				Object.FindObjectsByType<UnityEngine.UI.Button>(FindObjectsSortMode.None);

			for (int i = 0; i < buttons.Length; i++)
			{
				if (buttons[i].name == name)
				{
					return buttons[i];
				}
			}
			return null;
		}

		/// <summary>
		/// Drives the screen the way a player would - change the picks, press start - and then
		/// checks the Hunter that comes out the other side is actually carrying what was chosen.
		/// A menu that sets three variables and changes nothing about the character is the failure
		/// mode worth testing for, so this asserts on the weapon list and the ability list.
		/// </summary>
		private IEnumerator Phase_LoadoutApplied()
		{
			LoadoutScreen screen = LoadoutScreen.Instance;
			if (screen == null || _weapon == null)
			{
				yield break;
			}

			int weaponsBefore = _weapon.EquippedCount;
			// Enabled, not present: the unchosen gadget stays on the character and is switched off,
			// because destroying a CharacterAbility corrupts the engine's cached ability list.
			bool sensorBefore = IsGadgetLive<HunterMotionSensor>();
			bool draglineBefore = IsGadgetLive<HunterDragline>();

			screen.Open();

			// Harpoon plus Dragline: a kit that differs from the default in both slots, so neither
			// change can pass by accident.
			int harpoon = 0;
			for (int i = 0; i < _weapon.Modes.Length; i++)
			{
				if (_weapon.Modes[i].Name == "HARPOON GUN")
				{
					harpoon = i;
				}
			}

			HunterLoadout.Weapon = harpoon;
			HunterLoadout.Gadget = HunterLoadout.GadgetKind.Dragline;
			screen.Refresh();

			yield return new WaitForSecondsRealtime(0.25f);
			yield return Shot("loadout_chosen");

			screen.Close(apply: true);

			// A frame for the destroyed component to actually leave the character, and one for the
			// HUD to redraw its chips against what's left.
			yield return null;
			yield return null;

			bool sensorAfter = IsGadgetLive<HunterMotionSensor>();
			bool draglineAfter = IsGadgetLive<HunterDragline>();

			// The harness took the mouse away from the weapon at the start of the run; a fresh kit
			// re-reads that flag, so it has to be set again after any equip.
			_weapon.UseMouseAim = false;

			Log($"LOADOUT APPLIED: carrying {weaponsBefore} -> {_weapon.EquippedCount} weapon " +
			    $"({_weapon.EquippedNames}), current = {_weapon.CurrentMode.Name} " +
			    $"{_weapon.CurrentAmmo}/{_weapon.MaximumAmmo} (want HARPOON GUN)");
			Log($"LOADOUT APPLIED: motion sensor {sensorBefore} -> {sensorAfter} (want False), " +
			    $"dragline {draglineBefore} -> {draglineAfter} (want True), " +
			    $"timeScale back to {Time.timeScale} (want 1)");

			yield return Shot("loadout_hud");
		}

		/// <summary>
		/// Whether a gadget is one the Hunter can actually use right now - on the character *and*
		/// enabled. Both halves matter: the loadout screen leaves the losing gadget in place.
		/// </summary>
		private bool IsGadgetLive<T>() where T : SlicklineAbility
		{
			T gadget = _hunter.GetComponent<T>();
			return gadget != null && gadget.enabled;
		}

		/// <summary>
		/// The Dragline, end to end: stake it, hide it under the Slick's own oil, let the Slick
		/// drive into what it cannot see, then measure whether the leash actually holds and whether
		/// pulling - rather than waiting - is what breaks it.
		/// </summary>
		private IEnumerator Phase_Dragline()
		{
			HunterDragline dragline = _hunter.GetComponent<HunterDragline>();
			OilField field = OilField.Instance;
			if (dragline == null || field == null)
			{
				Log("FAIL: no dragline on the hunter (loadout phase should have kept it)");
				yield break;
			}

			// The A1 hall, along its long east-west axis. Two earlier locations measured nothing here,
			// both for the same reason - not enough clear floor for the leash to reach its full length:
			// coming at the trap from the north ran the Slick into the interior wall at (0, -15), and the
			// southern lane at y = -18 ran out of room 2.89 m past the stake, which is *inside* the 3.20 m
			// slack radius. A tether that never goes taut cannot be measured, and the phase reported a
			// working trap as a failure. This hall is where the Oil Burner phase already drives both
			// characters around x 10..20, so it is known clear for the whole 5.2 m reach and then some.
			Vector2 spot = new Vector2(13f, 6f);
			field.RemoveOil(spot, 12f);
			// The trap goes in at the Hunter's feet, so the Hunter has to be standing on the spot
			// when it does.
			_hunter.transform.position = spot;
			_slick.transform.position = new Vector3(spot.x - 5f, spot.y, 0f);
			yield return SettleSlick();

			int chargesBefore = dragline.ChargesRemaining;
			dragline.UseAbility();
			yield return null;

			DraglineTrap trap = dragline.LastPlaced;
			if (trap == null)
			{
				Log("FAIL: dragline used but no trap was placed");
				yield break;
			}

			Vector2 stake = trap.transform.position;
			// Read now, not in the log line at the bottom: the trap destroys itself when the line
			// snaps, and reading a field off a destroyed component throws.
			float leashRadius = trap.LeashRadius;
			float maximumReach = trap.MaximumReach;
			float maximumStretch = trap.MaximumStretch;
			float maximumLeashSeconds = trap.MaximumLeashSeconds;

			// The Hunter walks off, which is the whole point of a trap: it works while you are
			// somewhere else. North of the lane, not along it - two characters share a collision
			// layer, and a Hunter parked on the approach would stop the Slick before the trap did.
			_hunter.transform.position = new Vector3(spot.x, spot.y + 6f, 0f);
			yield return new WaitForSeconds(trap.ArmDelay + 0.15f);

			bool armed = trap.IsArmed;
			bool visibleOnDryGround = !trap.IsHiddenInOil;
			yield return Shot("dragline_armed");

			// The Slick paints over it. From here the trap is invisible - and still live, which is
			// the pairing the doc is actually asking for.
			field.AddOil(stake, 2.2f);
			yield return null;
			yield return null;
			bool hiddenInOil = trap.IsHiddenInOil;
			yield return Shot("dragline_hidden");

			// Drive the Slick east along the lane into it.
			float approach = 4f;
			float closestApproach = float.MaxValue;
			while (approach > 0f && !trap.IsLeashing)
			{
				_slickMovement.SetMovement(Vector2.right);
				closestApproach = Mathf.Min(closestApproach, Vector2.Distance(_slick.Position, stake));
				approach -= Time.deltaTime;
				yield return null;
			}

			bool caught = trap.IsLeashing;
			if (!caught)
			{
				_slickMovement.SetMovement(Vector2.zero);
				// The distances are the diagnosis: a slick that never got near the stake was
				// blocked on the way, while one that passed within the trigger radius means the
				// trap itself failed to fire.
				Log($"DRAGLINE: charges {chargesBefore} -> {dragline.ChargesRemaining}, armed={armed}, " +
				    $"hidden in oil={hiddenInOil} | FAIL: not caught. Slick ended at " +
				    $"{_slick.Position}, stake at {stake}, closest approach {closestApproach:F2}m " +
				    $"against a {trap.TriggerRadius:F2}m trigger radius");
				yield return Shot("dragline_missed");
				yield break;
			}

			yield return Shot("dragline_caught");

			// Now pull, continuing east away from the stake. Straight-line flight is the fastest
			// possible escape, so this measures the floor on how long the leash holds, not the
			// average.
			_slickMovement.SetMovement(Vector2.right);
			yield return MotionStrip("dragline_struggle", 8, 0.05f);

			float held = 0f;
			float maximumDistance = 0f;
			float struggleAtBreak = 0f;
			float peakTension = 0f;
			bool photographedTaut = false;

			while (held < maximumLeashSeconds + 1f)
			{
				_slickMovement.SetMovement(Vector2.right);

				if (trap == null || !trap.IsLeashing)
				{
					break;
				}

				maximumDistance = Mathf.Max(maximumDistance, Vector2.Distance(_slick.Position, stake));
				peakTension = Mathf.Max(peakTension, trap.Tension01);
				struggleAtBreak = trap.Struggle01;

				// One full-resolution frame of the line at full stretch. The motion strip covers the pull
				// but at an eighth of the width each, which is too small to judge a rope by - and the
				// taut line is the whole thing this rework was for.
				if (!photographedTaut && trap.Tension01 > 0.9f)
				{
					photographedTaut = true;
					yield return Shot("dragline_taut");
					continue;
				}

				held += Time.deltaTime;
				yield return null;
			}

			_slickMovement.SetMovement(Vector2.zero);

			// The trap destroys itself on the break, and Unity clears the reference at the end of
			// the frame, not at the call. Checking immediately reported a leak that wasn't there.
			yield return null;
			bool trapConsumed = dragline.DeployedCount == 0;

			Log($"DRAGLINE: charges {chargesBefore} -> {dragline.ChargesRemaining} (carry 2), " +
			    $"armed after the delay={armed} (want True), " +
			    $"visible on dry ground={visibleOnDryGround} (want True), " +
			    $"hidden once oiled={hiddenInOil} (want True), caught the slick={caught}");

			// The elastic leash, which is the whole point of the rework. Two things have to be true at
			// once and they pull in opposite directions: the line must GIVE - the Slick has to get
			// meaningfully past the slack radius, or it is a pin again and there is nothing to tug - and
			// it must still BOUND, never letting go past full stretch. The old rigid version passed the
			// second trivially and failed the first by construction.
			bool lineGave = maximumDistance > leashRadius + 0.25f;
			// One physics step of tolerance on top: the tether is applied in FixedUpdate and component
			// order there is arbitrary, so the controller may carry the Slick that far before the pull
			// back lands.
			float allowedOvershoot = maximumReach + 0.2f;
			bool lineHeld = maximumDistance <= allowedOvershoot;
			Log($"DRAGLINE LEASH: slack radius {leashRadius:F2}m + {maximumStretch:F2}m stretch = " +
			    $"{maximumReach:F2}m reach | slick pulled out to {maximumDistance:F2}m: gave=" +
			    $"{lineGave} (want True - it has to stretch), held={lineHeld} (want True, <= " +
			    $"{allowedOvershoot:F2}) | peak tension {peakTension:P0} (want near 100%) | " +
			    $"broke free after {held:F2}s of pulling straight away (hard cap " +
			    $"{maximumLeashSeconds:F1}s) | struggle at break {struggleAtBreak:P0} -> " +
			    // Verdict read off the struggle counter, not off the clock. The first version inferred it
			    // from elapsed time alone and cheerfully reported "the pull broke it" for an escape that
			    // had accumulated 0% struggle and actually timed out with 0.4s to spare.
			    $"{(struggleAtBreak > 0.9f ? "THE PULL BROKE IT (correct)" : "IT TIMED OUT - the pull is supposed to be the way out")} | " +
			    $"trap cleared from the ability={trapConsumed}");

			yield return Shot("dragline_broken");

			// --- the capacity system, mirroring the Oil Burner's ------------------------------------
			// Two staked at once, then the cap has to refuse a third even with a charge in hand.
			_hunter.transform.position = (Vector3)spot + new Vector3(0f, 3f, 0f);
			yield return new WaitForSeconds(0.2f);
			dragline.UseAbility();
			_hunter.transform.position = (Vector3)spot + new Vector3(5f, 3f, 0f);
			yield return new WaitForSeconds(0.2f);
			dragline.UseAbility();
			yield return null;

			int deployedAtCap = dragline.DeployedCount;
			int chargesAtCap = dragline.ChargesRemaining;
			bool readyWhenCapped = dragline.IsReady;

			// The truck hands stakes back but must not raise the deployed cap.
			AmmoTruck truck = Object.FindObjectOfType<AmmoTruck>();
			int chargesAfterRestock = chargesAtCap;
			bool readyAfterRestock = true;
			if (truck != null)
			{
				_hunter.transform.position = truck.transform.position;
				yield return new WaitForSeconds(3.6f);
				chargesAfterRestock = dragline.ChargesRemaining;
				readyAfterRestock = dragline.IsReady;
			}

			Log($"DRAGLINE CAPACITY: staked {deployedAtCap} (want 2, cap {dragline.MaximumDeployed}), " +
			    $"charges {chargesAtCap} (want 0), IsReady={readyWhenCapped} (want False) | " +
			    $"truck restocked to {chargesAfterRestock} (want 2), IsReady={readyAfterRestock} " +
			    $"(want False - still 2 in the ground) | traps triggered this round " +
			    $"{dragline.TrapsTriggered} (want 1)");

			// Clear the staked pair so later phases are not walking into them.
			foreach (DraglineTrap leftover in
				Object.FindObjectsByType<DraglineTrap>(FindObjectsSortMode.None))
			{
				Object.Destroy(leftover.gameObject);
			}
			yield return null;

			field.RemoveOil(stake, 6f);
		}

		/// <summary>
		/// Hiding in oil, and the Motion Sensor finally having a job.
		///
		/// Three numbers matter: the Slick is opaque on dry ground, faded on oil, and forced back to
		/// opaque by the sensor while submerged. The third is the one that justifies the gadget
		/// existing at all - before concealment it revealed something already in plain sight.
		/// </summary>
		private IEnumerator Phase_SlickHides()
		{
			SlickConcealment concealment = _slick.GetComponent<SlickConcealment>();
			OilField field = OilField.Instance;
			if (concealment == null || field == null)
			{
				Log("FAIL: slick has no concealment component");
				yield break;
			}

			// Dry, open ground well clear of the trail laid earlier.
			Vector2 spot = new Vector2(-6f, -18f);
			field.RemoveOil(spot, 8f);
			_slick.transform.position = spot;
			_hunter.transform.position = (Vector3)spot + new Vector3(-5f, 0f, 0f);
			yield return SettleSlick();
			yield return new WaitForSeconds(concealment.FadeOutDuration + 0.2f);

			float dryAlpha = concealment.CurrentAlpha;
			yield return Shot("slick_visible_dry");

			// Same spot, now oiled, and given long enough to fade all the way down. The fade only
			// starts once swim mode is earned, so that delay is part of the wait.
			field.AddOil(spot, 3f);
			yield return new WaitForSeconds(_slick.GetComponent<SlickOil>().SwimEnterDelay
				+ concealment.FadeInDuration + 0.3f);

			float oiledAlpha = concealment.CurrentAlpha;
			bool onOil = _slick.GetComponent<SlickOil>().IsOnOil;
			yield return Shot("slick_hidden_in_oil");

			// The sensor, fired at a Slick that is currently invisible.
			HunterMotionSensor sensor = _hunter.GetComponent<HunterMotionSensor>();
			float revealedAlpha = -1f;
			if (sensor != null && sensor.enabled)
			{
				sensor.UseAbility();
				yield return new WaitForSeconds(0.25f);
				revealedAlpha = concealment.CurrentAlpha;
				yield return Shot("slick_revealed_by_sensor");
			}

			Log($"CONCEALMENT: alpha {dryAlpha:F2} dry -> {oiledAlpha:F2} submerged " +
			    $"(on oil={onOil}, hidden floor {concealment.HiddenAlpha:F2}) | " +
			    $"motion sensor forced it back to {revealedAlpha:F2} (want ~1.00), " +
			    $"revealed={concealment.IsRevealed}");

			// And using an ability has to give the position away, or attacking from cover is free.
			yield return new WaitForSeconds(sensor != null ? sensor.RevealDuration + 0.4f : 0.4f);
			yield return new WaitForSeconds(concealment.FadeInDuration + 0.2f);
			float hiddenAgain = concealment.CurrentAlpha;

			SlickBurst burst = _slick.GetComponent<SlickBurst>();
			float afterAbility = -1f;
			if (burst != null)
			{
				burst.UseAbility();
				// The reveal is a fade, not a snap, so sampling on the next frame measures the
				// start of it rather than the result - which is how the first run of this phase
				// reported 0.14 for something that reaches 1.00.
				yield return new WaitForSeconds(concealment.FadeOutDuration + 0.15f);
				afterAbility = concealment.CurrentAlpha;
			}

			Log($"CONCEALMENT: faded back to {hiddenAgain:F2} once the reveal expired | " +
			    $"using an ability popped it to {afterAbility:F2} for " +
			    $"{concealment.RevealAfterAbility:F1}s (attacking costs cover)");

			field.RemoveOil(spot, 8f);
			_slick.Health.ResetHealthToMaxHealth();
			_hunter.Health.ResetHealthToMaxHealth();
		}

		/// <summary>
		/// The Harpoon Gun: long reach, high damage, and the pull that drags the Slick off its oil.
		/// The pull is the part worth measuring - it is the weapon's whole reason to exist, and it
		/// is the only thing in the game that moves a character *towards* the Hunter.
		/// </summary>
		private IEnumerator Phase_Harpoon()
		{
			OilField field = OilField.Instance;
			if (_weapon == null || field == null)
			{
				yield break;
			}

			int harpoonIndex = -1;
			for (int i = 0; i < _weapon.Modes.Length; i++)
			{
				if (_weapon.Modes[i].Name == "HARPOON GUN")
				{
					harpoonIndex = i;
					break;
				}
			}

			if (harpoonIndex < 0)
			{
				Log("FAIL: no harpoon in the weapon catalogue");
				yield break;
			}

			_weapon.EquipOnly(new System.Collections.Generic.List<int> { harpoonIndex });
			_weapon.UseMouseAim = false;
			HunterWeapon.WeaponMode mode = _weapon.CurrentMode;

			// A long clear lane, and the Slick sitting in a puddle at the far end of it.
			Vector2 lane = new Vector2(-14f, -18f);
			field.RemoveOil(new Vector2(0f, -18f), 22f);
			_hunter.transform.position = lane;
			_slick.transform.position = (Vector3)lane + new Vector3(9f, 0f, 0f);
			yield return SettleSlick();

			field.AddOil(_slick.Position, 2.5f);
			yield return null;

			bool oiledBefore = field.IsOiled(_slick.Position);
			float healthBefore = _slick.Health.CurrentHealth;
			Vector2 slickBefore = _slick.Position;
			float distanceBefore = Vector2.Distance(slickBefore, _hunter.transform.position);
			int burnedBefore = _weapon.OilCellsBurned;

			_weapon.SetAimDirection(_slick.Position - (Vector2)_hunter.transform.position);
			_weapon.Fire();
			yield return Shot("harpoon");

			// The impulse needs a moment of physics to actually move the Slick.
			yield return new WaitForSeconds(0.35f);

			float damage = healthBefore - _slick.Health.CurrentHealth;
			float distanceAfter = Vector2.Distance(_slick.Position, _hunter.transform.position);
			bool oiledAfter = field.IsOiled(_slick.Position);
			int burned = _weapon.OilCellsBurned - burnedBefore;

			Log($"HARPOON: {damage:F0} damage at {distanceBefore:F1}m of {mode.Range:F0}m range " +
			    $"(falloff floor {mode.DamageAtMaximumRange:P0}), ammo {_weapon.CurrentAmmo}/{_weapon.MaximumAmmo}, " +
			    $"{mode.TimeBetweenUses:F1}s bolt cycle");
			Log($"HARPOON: pulled the slick {distanceBefore - distanceAfter:F2}m towards the hunter " +
			    $"(want ~{mode.PullDistance:F1}m) | burned {burned} oil cells at the impact point " +
			    $"(radius {mode.ImpactBurnRadius:F1}m) | slick standing in oil {oiledBefore} -> {oiledAfter}");

			yield return Shot("harpoon_pull");

			_slick.Health.ResetHealthToMaxHealth();
		}

		private IEnumerator Phase_MotionSensor()
		{
			HunterMotionSensor sensor = _hunter.GetComponent<HunterMotionSensor>();
			if (sensor == null)
			{
				yield break;
			}

			// Put some distance between them so the ping is the only way to see the Slick.
			_hunter.transform.position = new Vector3(-10f, -6f, 0f);
			_slick.transform.position = new Vector3(8f, 8f, 0f);
			yield return null;

			int chargesBefore = sensor.ChargesRemaining;
			bool readyBefore = sensor.IsReady;
			sensor.UseAbility();
			yield return new WaitForSeconds(0.4f);

			yield return Shot("motion_sensor");

			Log($"motion sensor: charges {chargesBefore} -> {sensor.ChargesRemaining} " +
			    $"of {sensor.MaximumCharges} per round (doc says 2), " +
			    $"ready before={readyBefore} after={sensor.IsReady} " +
			    $"({sensor.Cooldown:F0}s cooldown between uses)");
		}

		private IEnumerator Phase_AmmoTruck()
		{
			if (_weapon == null)
			{
				yield break;
			}

			int ammoBeforeTruck = _weapon.CurrentAmmo;

			// Drive to the truck and stand in it.
			AmmoTruck truck = FindObjectOfType<AmmoTruck>();
			if (truck == null)
			{
				Log("FAIL: no ammo truck in scene");
				yield break;
			}

			_hunter.transform.position = truck.transform.position;
			yield return new WaitForSeconds(truck.RefillTime + 0.6f);

			Log($"ammo truck: ammo {ammoBeforeTruck} -> {_weapon.CurrentAmmo} " +
			    $"of {_weapon.MaximumAmmo} after standing in the truck for {truck.RefillTime}s");

			yield return Shot("ammo_truck");
		}

		private IEnumerator Phase_OilTrail()
		{
			// Drive the Slick in a wide loop through open ground and watch the oil accumulate.
			float duration = 5f;
			float elapsed = 0f;
			float speedOnOilSamples = 0f;
			int onOilFrames = 0;

			SlickOil oil = _slick.GetComponent<SlickOil>();

			while (elapsed < duration)
			{
				float angle = elapsed * 2.2f;
				_slickMovement.SetMovement(new Vector2(Mathf.Cos(angle), Mathf.Sin(angle * 0.7f)));
				_hunterMovement.SetMovement(new Vector2(0.6f, 0.7f));

				if (oil != null && oil.IsOnOil)
				{
					onOilFrames++;
					speedOnOilSamples += _slick.GetComponent<TopDownController>().Speed.magnitude;
				}

				elapsed += Time.deltaTime;
				yield return null;
			}

			_slickMovement.SetMovement(Vector2.zero);
			_hunterMovement.SetMovement(Vector2.zero);

			int cells = OilField.Instance != null ? OilField.Instance.OilCellCount : 0;
			Log($"oil trail: {cells} cells laid in {duration}s, " +
			    $"slick was on oil for {onOilFrames} frames " +
			    $"(avg speed on oil {(onOilFrames > 0 ? speedOnOilSamples / onOilFrames : 0f):F2})");

			yield return Shot("oil_trail");
		}

		/// <summary>
		/// The tank is the Slick's economy: it must gain nothing on dry ground, gain on oil, and
		/// gain fastest parked in oil. Measured rather than asserted, because "constant regen" was
		/// exactly the bug this replaced.
		/// </summary>
		private IEnumerator Phase_TankEconomy()
		{
			SlickOil oil = _slick.GetComponent<SlickOil>();
			if (oil == null)
			{
				yield break;
			}

			// A clean, dry patch well away from the trail laid earlier. The Slick drifts on oil, so
			// it has to be allowed to stop BEFORE the ground is cleared - otherwise it slides
			// forward laying fresh oil and refuels from a patch the test thinks is dry.
			Vector2 spot = new Vector2(0f, -18f);
			_slick.transform.position = spot;
			_slickMovement.SetMovement(Vector2.zero);
			_hunterMovement.SetMovement(Vector2.zero);
			yield return SettleSlick();

			OilField.Instance.RemoveOil(_slick.Position, 6f);
			yield return null;

			// Park the tank in the middle of its range: full would hide a refuel by clamping, and
			// below StrandedThreshold01 the anti-softlock trickle legitimately pays out on dry
			// ground, which reads as a failure when it is actually the designed behaviour.
			float wantedLevel = 0.5f;
			if (oil.TankLevel01 > wantedLevel)
			{
				oil.SpendTank((oil.TankLevel01 - wantedLevel) * oil.TankCapacity);
			}
			yield return null;

			float dryBefore = oil.TankLevel01;
			bool aboveStranded = dryBefore > oil.StrandedThreshold01;
			yield return new WaitForSeconds(1f);
			float dryGain = (oil.TankLevel01 - dryBefore) * oil.TankCapacity;

			// Same spot, now oiled, but driving across it: moving must pay nothing at all.
			OilField.Instance.AddOil(_slick.Position, 6f);
			yield return null;

			// Spin up first, then measure. The Slick starts this phase parked and therefore settled,
			// so the first few frames of acceleration are still legitimately refuelling - sampling
			// from t=0 measures the tail of the previous state, not movement.
			float spinUp = 0f;
			while (spinUp < 0.4f)
			{
				_slickMovement.SetMovement(Vector2.right);
				spinUp += Time.deltaTime;
				yield return null;
			}

			float movingBefore = oil.TankLevel01;
			float moved = 0f;
			while (moved < 1f)
			{
				_slickMovement.SetMovement(Vector2.right);
				moved += Time.deltaTime;
				yield return null;
			}
			_slickMovement.SetMovement(Vector2.zero);
			float movingGain = (oil.TankLevel01 - movingBefore) * oil.TankCapacity;

			// Now hold still on the same oil: nothing should happen until the settle delay passes,
			// and then the tank should climb at the full rate.
			_slick.transform.position = spot;
			yield return null;
			float parkedBefore = oil.TankLevel01;
			yield return new WaitForSeconds(oil.StillDelayBeforeRefill * 0.5f);
			float duringDelayGain = (oil.TankLevel01 - parkedBefore) * oil.TankCapacity;

			yield return new WaitForSeconds(oil.StillDelayBeforeRefill);

			// Drop the tank well clear of full before timing the refill: at 28/s it reaches the cap
			// in well under the one-second sample, and a clamped tank under-reports the rate.
			if (oil.TankLevel01 > 0.3f)
			{
				oil.SpendTank((oil.TankLevel01 - 0.3f) * oil.TankCapacity);
			}
			yield return null;

			float settledBefore = oil.TankLevel01;
			yield return new WaitForSeconds(1f);
			float settledGain = (oil.TankLevel01 - settledBefore) * oil.TankCapacity;

			Log($"TANK: dry gain {dryGain:F1}/s (expected 0, above stranded threshold={aboveStranded}) | " +
			    $"moving over oil {movingGain:F1}/s (expected 0 or negative while laying) | " +
			    $"still but inside the {oil.StillDelayBeforeRefill:F1}s delay {duringDelayGain:F1} (expected 0) | " +
			    $"settled on oil {settledGain:F1}/s (rate {oil.RefillOnOilPerSecond:F0}), " +
			    $"refuelling={oil.IsRefueling}");

			yield return Shot("tank_refuel");
		}

		/// <summary>
		/// Passive creep: a slick left alone must grow on its own, and must not cross a wall.
		/// Both players are parked well clear so nothing else touches the field during the count.
		/// </summary>
		private IEnumerator Phase_Creep()
		{
			OilField field = OilField.Instance;
			if (field == null)
			{
				yield break;
			}

			// Park and settle both players first, then wipe: anything laid while the Slick coasts
			// to a stop would be counted as creep.
			_hunterMovement.SetMovement(Vector2.zero);
			_slick.transform.position = new Vector3(17f, 17f, 0f);
			_hunter.transform.position = new Vector3(-17f, -17f, 0f);
			yield return SettleSlick();

			field.ClearAll();

			// One blob in open ground, and one pressed against an interior wall so the wall bake
			// gets exercised too.
			field.AddOil(new Vector2(-4f, -14f), 2.5f);
			field.AddOil(new Vector2(0f, -13.2f), 2f);
			yield return null;

			int before = field.OilCellCount;
			float elapsed = 0f;
			while (elapsed < 5f)
			{
				elapsed += Time.deltaTime;
				yield return null;
			}
			int after = field.OilCellCount;

			// The wall at (0, -15) is 13 x 1.6, so anything below y = -16 means creep tunnelled.
			bool crossedWall = field.IsOiled(new Vector2(0f, -16.4f));

			// The Slick is parked far from both blobs, so if it is on oil the count is measuring
			// something other than creep and the number below can't be trusted.
			SlickOil slickOil = _slick.GetComponent<SlickOil>();
			Log($"CREEP: {before} -> {after} cells in 5s (+{after - before}, " +
			    $"{(after - before) / 5f:F1} cells/s), last pass took {field.LastCreepCellCount} cells, " +
			    $"leaked through wall={crossedWall}");
			// Both conditions have to hold or the count above is measuring something other than
			// creep: a Slick sitting in oil would be refuelling and laying, not parked.
			Log($"CREEP: measured clean - slick parked off oil=" +
			    $"{slickOil != null && !slickOil.IsOnOil}, no oil under slick=" +
			    $"{!field.IsOiled(_slick.Position)}");

			yield return Shot("oil_creep");
		}

		/// <summary>
		/// One deliberately composed frame in the open middle of the map: Slick sliding along its
		/// own ribbon throwing spray, Hunter standing in that ribbon burning it back. Every other
		/// phase teleports characters wherever a measurement needs them, which is fine for numbers
		/// and useless for judging how the game actually looks.
		/// </summary>
		private IEnumerator Phase_Showcase()
		{
			OilField field = OilField.Instance;
			if (field == null || _weapon == null)
			{
				yield break;
			}

			// The open lane between the two interior pillars, well inside the camera's reach.
			field.ClearAll();
			_slick.transform.position = new Vector3(-6f, -6f, 0f);
			_hunter.transform.position = new Vector3(-7f, -6f, 0f);
			yield return null;

			// Slick lays a ribbon across the lane.
			float elapsed = 0f;
			while (elapsed < 1.4f)
			{
				_slickMovement.SetMovement(Vector2.right);
				elapsed += Time.deltaTime;
				yield return null;
			}

			// Hunter walks onto the ribbon and burns down it while the Slick keeps sliding.
			elapsed = 0f;
			while (elapsed < 1.2f)
			{
				_slickMovement.SetMovement(new Vector2(1f, 0.35f));
				_hunterMovement.SetMovement(Vector2.right);
				_weapon.SetAimDirection(Vector2.right);
				_weapon.Fire();

				if (elapsed > 0.7f)
				{
					yield return Shot("showcase");
					break;
				}

				elapsed += Time.deltaTime;
				yield return null;
			}

			_slickMovement.SetMovement(Vector2.zero);
			_hunterMovement.SetMovement(Vector2.zero);
			yield return SettleSlick();
		}

		private IEnumerator Phase_Burst()
		{
			SlickBurst burst = _slick.GetComponent<SlickBurst>();
			if (burst == null)
			{
				yield break;
			}

			// A clear lane between the two interior pillars, so the Charge phase that follows has
			// room to run without slamming into a wall.
			_slick.transform.position = new Vector3(-4f, -8f, 0f);
			// Park the Hunter next to the Slick so the slow and the damage land on someone.
			_hunter.transform.position = _slick.transform.position + new Vector3(2.5f, 0f, 0f);
			yield return null;

			int before = OilField.Instance.OilCellCount;
			float hunterHealthBefore = _hunter.Health.CurrentHealth;
			burst.UseAbility();
			// The shockwave is three staggered rings over ~0.75s; a still shows one arbitrary
			// moment of it, so the strip is the only way to judge whether it reads as a shove.
			yield return MotionStrip("burst", 8, 0.05f);

			SlowEffect slow = _hunter.GetComponent<SlowEffect>();
			Log($"burst: +{OilField.Instance.OilCellCount - before} oil cells, " +
			    $"hunter hp {hunterHealthBefore:F0} -> {_hunter.Health.CurrentHealth:F0} " +
			    $"(2.5m from centre of a {burst.Radius}m burst), " +
			    $"slowed={slow != null && slow.IsSlowed} for {slow?.SecondsRemaining:F1}s, " +
			    $"cooldown now {burst.CooldownRemaining:F1}s of {burst.Cooldown}s");

			yield return Shot("burst");
		}

		private IEnumerator Phase_Charge()
		{
			SlickCharge charge = _slick.GetComponent<SlickCharge>();
			if (charge == null)
			{
				yield break;
			}

			// Run 1: dry ground. A Charge that connects on clean ground now costs the Hunter
			// something, where it used to be a free shove.
			Vector2 dryLane = new Vector2(-16f, -8f);
			OilField.Instance.RemoveOil(dryLane, 12f);
			_slick.transform.position = dryLane;
			_hunter.transform.position = (Vector3)dryLane + new Vector3(3.5f, 0f, 0f);
			_slickMovement.SetMovement(Vector2.right);
			yield return null;

			float dryHealthBefore = _hunter.Health.CurrentHealth;
			bool dryGroundConfirmed = !OilField.Instance.IsOiled(_hunter.transform.position);
			charge.UseAbility();
			yield return new WaitForSeconds(0.45f);
			float dryDamage = dryHealthBefore - _hunter.Health.CurrentHealth;

			// Run 2: the same charge into a Hunter standing in oil. UseAbility is called directly,
			// so the cooldown doesn't gate the second measurement.
			Vector2 oiledLane = new Vector2(-4f, -8f);
			_slick.transform.position = oiledLane;
			_hunter.transform.position = (Vector3)oiledLane + new Vector3(3.5f, 0f, 0f);
			OilField.Instance.AddOil(_hunter.transform.position, 2f);
			yield return null;

			float oiledHealthBefore = _hunter.Health.CurrentHealth;
			// Sampled before the charge: after it, knockback has already moved the Hunter, so
			// checking then would report the wrong ground.
			bool hunterOnOil = OilField.Instance.IsOiled(_hunter.transform.position);

			charge.UseAbility();
			// Frame-by-frame through the dash: this is the one ability whose feel lives entirely in
			// its motion, so it gets a contact sheet rather than a single frame.
			yield return MotionStrip("charge", 8, 0.04f);
			_slickMovement.SetMovement(Vector2.zero);
			float oiledDamage = oiledHealthBefore - _hunter.Health.CurrentHealth;

			Log($"charge: dry hit {dryDamage:F0} damage (on dry ground: {dryGroundConfirmed}) | " +
			    $"oiled hit {oiledDamage:F0} damage (hunter on oil: {hunterOnOil}) | " +
			    $"hunter hp now {_hunter.Health.CurrentHealth:F0}, " +
			    $"cooldown {charge.CooldownRemaining:F1}s of {charge.Cooldown}s");

			yield return Shot("charge");
		}

		/// <summary>
		/// The Slick's leash, and the swim gate in front of it. Four rules to prove: dry ground
		/// never grants the grab, settling into oil does, the held Hunter is genuinely reeled in
		/// and damaged, and the line lets go on the doc's four-second clock.
		/// </summary>
		private IEnumerator Phase_Pull()
		{
			SlickPull pull = _slick.GetComponent<SlickPull>();
			SlickOil oil = _slick.GetComponent<SlickOil>();
			OilField field = OilField.Instance;
			if (pull == null || oil == null || field == null)
			{
				Log("FAIL: slick has no pull component");
				yield break;
			}

			// Phase_Charge hands the Hunter over at 14 HP, and four seconds of leash is worth more
			// than that. The first run of this phase killed it - which ends the round, and every
			// phase after this one then measured a finished round and reported zeros. Damage
			// phases have to hand the next one a live Hunter.
			_hunter.Health.ResetHealthToMaxHealth();
			_slick.Health.ResetHealthToMaxHealth();

			// The same clear lane the Burst phase uses, scrubbed dry: the gate has to be measured
			// on ground that definitely is not oil.
			Vector2 lane = new Vector2(-4f, -8f);
			_slick.transform.position = lane;
			_hunter.transform.position = (Vector3)lane + new Vector3(5f, 0f, 0f);
			_hunterMovement.SetMovement(Vector2.zero);
			// Settle before scrubbing: the teleport reads as huge speed for a beat and stamps oil
			// where the Slick landed, so a scrub done first would be undone a few frames later.
			yield return SettleSlick();
			field.RemoveOil(lane, 8f);
			// Longer than SwimEnterDelay on purpose - proves time alone earns nothing dry.
			yield return new WaitForSeconds(oil.SwimEnterDelay + 0.4f);
			bool readyOnDry = pull.IsReady;
			bool swimmingOnDry = oil.IsSwimming;

			// Oil under the Slick only: the 3m puddle stops short of the Hunter 5m away, so the
			// grab is measured pulling a dry Hunter towards the slick, which is the ability's job.
			field.AddOil(lane, 3f);
			float swimWait = 0f;
			while (!oil.IsSwimming && swimWait < 3f)
			{
				swimWait += Time.deltaTime;
				yield return null;
			}
			bool readyInOil = pull.IsReady;

			float distanceBefore = Vector2.Distance(_slick.Position, _hunter.Position);
			float hunterHealthBefore = _hunter.Health.CurrentHealth;
			pull.UseAbility();
			bool grabbed = pull.IsLeashing;

			// The reel is the feel: the strip has to show the line shortening, not two stills.
			yield return MotionStrip("pull", 8, 0.1f);
			yield return new WaitForSeconds(Mathf.Max(0f, 2f - 0.8f));

			float distanceMid = Vector2.Distance(_slick.Position, _hunter.Position);
			bool stillLeashedMid = pull.IsLeashing;
			yield return Shot("pull_reeled");

			// Sit out the rest of the four seconds plus a margin, then the line must be gone.
			yield return new WaitForSeconds(pull.LeashDuration - 2f + 0.4f);
			bool releasedAfter = !pull.IsLeashing;
			float hunterDamage = hunterHealthBefore - _hunter.Health.CurrentHealth;

			// Exit is instant by design: burn the oil away and swim mode must drop the same frame
			// ProcessAbility next runs, not linger like a buff.
			field.RemoveOil(lane, 8f);
			yield return null;
			yield return null;
			bool swimmingAfterBurn = oil.IsSwimming;

			Log($"PULL: dry ready={readyOnDry} swimming={swimmingOnDry} (want False False) | " +
			    $"in oil after {swimWait:F1}s ready={readyInOil} (want True) | grabbed={grabbed}, " +
			    $"hunter {distanceBefore:F1}m -> {distanceMid:F1}m at 2s (reel {pull.ReelSpeed}m/s, " +
			    $"floor {pull.MinimumDistance}m), leashed={stillLeashedMid} (want True) | " +
			    $"released after {pull.LeashDuration}s={releasedAfter} (want True), " +
			    $"damage {hunterDamage:F1} (~{pull.DamagePerSecond}/s), " +
			    $"cooldown {pull.CooldownRemaining:F1}s of {pull.Cooldown}s | " +
			    $"swim after oil burned={swimmingAfterBurn} (want False)");

			_hunter.Health.ResetHealthToMaxHealth();
		}

		private IEnumerator Phase_Flamethrower()
		{
			if (_weapon == null)
			{
				yield break;
			}

			HunterWeapon.WeaponMode mode = _weapon.CurrentMode;

			// Have the Slick lay a fresh patch first, so there is definitely oil to burn.
			float laying = 0f;
			while (laying < 1.2f)
			{
				_slickMovement.SetMovement(Vector2.right);
				laying += Time.deltaTime;
				yield return null;
			}
			// The Slick has to stop drifting first: a Slick sliding away mid-burn walks itself into
			// the falloff band and reports the close-range number as though it were long range.
			yield return SettleSlick();

			// Point blank, where the flamethrower is supposed to be dangerous. The same patch of oil
			// is laid before each burn so the two are measured against identical ground.
			OilField.Instance.AddOil(_slick.Position, 2.5f);
			int burnedBefore = _weapon.OilCellsBurned;
			float closeDamage = 0f;
			yield return BurnFor(1.5f, 1.5f, value => closeDamage = value, takeShot: true);
			int burnedClose = _weapon.OilCellsBurned - burnedBefore;
			bool clearedClose = !OilField.Instance.IsOiled(_slick.Position);

			// At the tip of the cone. The flame now burns its full reach, so this ground has to
			// clear as well - that is the change: the weapon carves a lane rather than only
			// defending the Hunter's feet.
			OilField.Instance.AddOil(_slick.Position, 2.5f);
			burnedBefore = _weapon.OilCellsBurned;
			float farDamage = 0f;
			yield return BurnFor(mode.Range * 0.95f, 1.5f, value => farDamage = value, takeShot: false);
			int burnedFar = _weapon.OilCellsBurned - burnedBefore;
			bool clearedFar = !OilField.Instance.IsOiled(_slick.Position);
			bool scorchedFar = OilField.Instance.IsScorched(_slick.Position);

			Log($"FLAMETHROWER: {closeDamage / 1.5f:F1} dps point blank (1.5m), {farDamage / 1.5f:F1} dps at " +
			    $"{mode.Range * 0.95f:F1}m (falloff floor {mode.DamageAtMaximumRange:P0}), " +
			    $"ammo {_weapon.CurrentAmmo}/{_weapon.MaximumAmmo}, " +
			    $"time to kill a {_slick.Health.MaximumHealth:F0}hp slick: " +
			    $"{(closeDamage > 0f ? _slick.Health.MaximumHealth / (closeDamage / 1.5f) : 0f):F1}s close");
			Log($"FLAMETHROWER: burn reach {mode.Range * mode.BurnRange01:F1}m of {mode.Range:F1}m range | " +
			    $"close: {burnedClose} cells burned, cleared={clearedClose} (want True) | " +
			    $"far: {burnedFar} cells burned, cleared={clearedFar} (want True), " +
			    $"left scorched={scorchedFar} (want True)");

			yield return Phase_ScorchHoldsLane();

			// Three separate burns is more punishment than a real fight would apply back to back;
			// topped up so the phases after this one aren't running against a nearly dead Slick.
			_slick.Health.ResetHealthToMaxHealth();
		}

		/// <summary>
		/// The point of scorching: a burnt lane has to survive the creep that would otherwise close
		/// it. Floods a patch, burns a corridor through it, then checks the corridor is still open
		/// several creep passes later, that oil refuses to go down on it, and that the ground
		/// eventually recovers.
		/// </summary>
		private IEnumerator Phase_ScorchHoldsLane()
		{
			OilField field = OilField.Instance;

			// A clear patch of arena, well away from the walls and the players' last positions.
			Vector2 center = new Vector2(0f, -18f);
			_slick.transform.position = center + new Vector2(0f, 6f);
			yield return null;

			field.RemoveOil(center, 10f);
			field.AddOil(center, 5f);
			yield return null;
			int oiledBefore = field.OilCellCount;

			// Walk the Hunter through the blob while burning, so the flame actually reaches the
			// centre. Standing off at 6m and firing right never touched it - the weapon only
			// reaches 4.2m, so the earlier version of this test was measuring nothing.
			HunterWeapon.WeaponMode mode = _weapon.CurrentMode;
			float startX = center.x - mode.Range * 0.6f;
			float swept = 0f;
			const float sweepDuration = 1.6f;

			while (swept < sweepDuration)
			{
				float t = swept / sweepDuration;
				_hunter.transform.position = new Vector3(
					Mathf.Lerp(startX, center.x + mode.Range * 0.5f, t), center.y, 0f);
				_weapon.SetAimDirection(Vector2.right);
				_weapon.Fire();
				swept += Time.deltaTime;
				yield return null;
			}

			bool laneOpen = !field.IsOiled(center);
			bool laneScorched = field.IsScorched(center);
			int scorchedCells = field.ScorchedCellCount;

			// Oil must refuse to go down on burnt ground.
			field.AddOil(center, 1f);
			bool refusedOil = !field.IsOiled(center);

			yield return Shot("scorched_lane");

			// Several creep passes later the lane must still be open. This is the assertion that
			// actually matters - before scorching, creep closed it almost immediately.
			float waited = field.CreepInterval * 2f + 0.5f;
			yield return new WaitForSeconds(waited);
			bool laneStillOpen = !field.IsOiled(center);

			Log($"SCORCH: burned a lane through a {oiledBefore}-cell blob | open={laneOpen}, " +
			    $"scorched={laneScorched}, {scorchedCells} cells burnt | oil refused on burnt ground=" +
			    $"{refusedOil} | still open after {waited:F1}s of creep={laneStillOpen} (want True)");

			// And it has to heal, or the arena would fill up with permanent dead ground.
			yield return new WaitForSeconds(field.ScorchDuration + 0.6f);
			bool recovered = !field.IsScorched(center);
			field.AddOil(center, 1f);
			bool oilableAgain = field.IsOiled(center);

			Log($"SCORCH: after {field.ScorchDuration:F1}s the ground recovered={recovered}, " +
			    $"accepts oil again={oilableAgain} (both want True)");

			field.RemoveOil(center, 12f);
		}

		/// <summary>
		/// Stands the Hunter at a given distance from the Slick, holds the trigger, and reports the
		/// damage dealt. The harness can't press a mouse button, so it aims and fires through the
		/// weapon's own public API - the same code path the player drives.
		/// </summary>
		private IEnumerator BurnFor(float distance, float duration, System.Action<float> report,
			bool takeShot)
		{
			_hunter.transform.position = (Vector3)_slick.Position + new Vector3(-distance, 0f, 0f);
			yield return null;

			float healthBefore = _slick.Health.CurrentHealth;
			float elapsed = 0f;
			bool shotTaken = false;

			while (elapsed < duration)
			{
				_weapon.SetAimDirection(_slick.Position - (Vector2)_hunter.transform.position);
				_weapon.Fire();

				if (takeShot && !shotTaken && elapsed > 0.4f)
				{
					shotTaken = true;
					yield return Shot("flamethrower");
				}

				elapsed += Time.deltaTime;
				yield return null;
			}

			report(healthBefore - _slick.Health.CurrentHealth);
		}

		/// <summary>
		/// Line of sight. The scene is built at twice the sketch scale, so Wall_Centre_South sits
		/// at (-2.8, -11), 34 x 1.0 in world units; Hunter above it, Slick below, 3.2 apart -
		/// inside flamethrower range (4.2) and Burst radius (4.5), so only the wall can stop what
		/// follows. Nothing may cross it: no flame damage, no oil burned, no Burst damage or slow.
		/// Then a beacon is parked on the far side to prove presence needs sight of the beacon,
		/// not just distance.
		/// </summary>
		private IEnumerator Phase_LineOfSight()
		{
			OilField field = OilField.Instance;
			RoundManager round = RoundManager.Instance;
			if (field == null || _weapon == null || round == null)
			{
				yield break;
			}

			_hunter.transform.position = new Vector3(-2.8f, -9.4f, 0f);
			_slick.transform.position = new Vector3(-2.8f, -12.6f, 0f);
			_hunterMovement.SetMovement(Vector2.zero);
			yield return SettleSlick();

			// Clean ground on both sides, then oil only under the Slick: any cell burned from here
			// on had to be burned through the wall.
			field.RemoveOil(new Vector2(-2.8f, -11f), 10f);
			field.AddOil(_slick.Position, 1.5f);
			yield return null;

			float slickHealthBefore = _slick.Health.CurrentHealth;
			int burnedBefore = _weapon.OilCellsBurned;

			float elapsed = 0f;
			while (elapsed < 1.2f)
			{
				_weapon.SetAimDirection(_slick.Position - (Vector2)_hunter.transform.position);
				_weapon.Fire();
				elapsed += Time.deltaTime;
				yield return null;
			}

			float flameDamage = slickHealthBefore - _slick.Health.CurrentHealth;
			int burnedThroughWall = _weapon.OilCellsBurned - burnedBefore;
			bool oilSurvived = field.IsOiled(_slick.Position);

			yield return Shot("line_of_sight_flame");

			// Burst back the other way: the shockwave must not reach the Hunter either.
			SlickBurst burst = _slick.GetComponent<SlickBurst>();
			float hunterHealthBefore = _hunter.Health.CurrentHealth;
			burst?.UseAbility();
			yield return new WaitForSeconds(0.3f);

			SlowEffect slow = _hunter.GetComponent<SlowEffect>();
			float burstDamage = hunterHealthBefore - _hunter.Health.CurrentHealth;
			// (-2.8, -10.2) is on the Hunter's side, just clear of the wall, and inside the Burst
			// radius - the flood may only reach it by crossing the wall.
			bool burstOilCrossed = field.IsOiled(new Vector2(-2.8f, -10.2f));

			Log($"LOS: flame through wall - damage {flameDamage:F1} (expected 0), " +
			    $"cells burned {burnedThroughWall} (expected 0), oil behind wall survived={oilSurvived}");
			Log($"LOS: burst through wall - damage {burstDamage:F1} (expected 0), " +
			    $"hunter slowed={slow != null && slow.IsSlowed} (expected False), " +
			    $"oil crossed the wall={burstOilCrossed} (expected False)");

			// Beacon occupancy. The last beacon is borrowed and put back: Phase_Beacon drives the
			// first one, so residual progress here (progress never resets by design) affects nothing.
			if (round.Beacons.Count > 0)
			{
				Beacon beacon = (Beacon)round.Beacons[round.Beacons.Count - 1];
				Vector3 originalPosition = beacon.transform.position;
				beacon.transform.position = new Vector3(-2.8f, -12.6f, 0f);

				// The Slick contests any beacon it can see, so park it well outside the radius.
				_slick.transform.position = SlickParkSpot;
				yield return SettleSlick();

				float progressBefore = beacon.ActivationProgress;
				_hunter.transform.position = new Vector3(-2.8f, -9.8f, 0f); // 2.8m away, wall between
				yield return new WaitForSeconds(1.2f);
				float progressThroughWall = beacon.ActivationProgress - progressBefore;

				float progressAfterWall = beacon.ActivationProgress;
				_hunter.transform.position = new Vector3(-2.8f, -13.4f, 0f); // 0.8m away, clear sight
				yield return new WaitForSeconds(1.2f);
				float progressWithSight = beacon.ActivationProgress - progressAfterWall;

				Log($"LOS: beacon - progress in 1.2s at 2.8m through wall {progressThroughWall:F2} " +
				    $"(expected 0), with clear sight {progressWithSight:F2} (expected >0)");

				yield return Shot("line_of_sight_beacon");
				beacon.transform.position = originalPosition;
			}

			_slick.Health.ResetHealthToMaxHealth();
		}

		private IEnumerator Phase_OilStress()
		{
			// Flood the arena well past the brief's 200-tile bar, then measure frame times.
			OilField field = OilField.Instance;
			for (int i = 0; i < 40; i++)
			{
				float angle = i * 0.9f;
				Vector2 point = new Vector2(Mathf.Cos(angle), Mathf.Sin(angle)) * (i % 2 == 0 ? 6f : 12f);
				field.AddOil(point, 3.5f);
			}
			field.AddOil(Vector2.zero, StressRadius);

			yield return null;

			int cells = field.OilCellCount;
			float worstFrame = 0f;
			float totalTime = 0f;
			int frames = 0;

			// Keep the Slick driving so oil is being written while we measure.
			float elapsed = 0f;
			while (elapsed < 2f)
			{
				_slickMovement.SetMovement(new Vector2(Mathf.Cos(elapsed * 3f), Mathf.Sin(elapsed * 3f)));

				float frame = Time.unscaledDeltaTime;
				worstFrame = Mathf.Max(worstFrame, frame);
				totalTime += frame;
				frames++;

				elapsed += frame;
				yield return null;
			}

			_slickMovement.SetMovement(Vector2.zero);

			float averageFps = frames / totalTime;
			float worstFps = 1f / worstFrame;
			Log($"STRESS: {cells} oil cells live | avg {averageFps:F1} fps | worst frame {worstFrame * 1000f:F1} ms ({worstFps:F1} fps)");

			yield return Shot("oil_stress");
		}

		private IEnumerator Phase_Beacon()
		{
			RoundManager round = RoundManager.Instance;
			if (round.Beacons.Count == 0)
			{
				yield break;
			}

			Beacon beacon = (Beacon)round.Beacons[0];

			// 1. Hunter channels alone.
			_hunter.transform.position = beacon.transform.position;
			_slick.transform.position = SlickParkSpot;
			yield return new WaitForSeconds(2f);
			float progressAlone = beacon.ActivationProgress;

			// 2. Slick walks in: progress must halt, not reset.
			_slick.transform.position = beacon.transform.position + new Vector3(1f, 0f, 0f);
			yield return new WaitForSeconds(1f);
			float progressContested = beacon.ActivationProgress;

			yield return Shot("beacon_contested");

			// 3. Slick leaves, Hunter finishes the channel.
			_slick.transform.position = SlickParkSpot;
			float timeout = 12f;
			while (!beacon.IsActivated && timeout > 0f)
			{
				timeout -= Time.deltaTime;
				yield return null;
			}

			bool oilInsideAfter = OilField.Instance.IsOiled(beacon.transform.position);
			OilField.Instance.AddOil(beacon.transform.position, 1f);
			bool oilCanReturn = OilField.Instance.IsOiled(beacon.transform.position);

			Log($"beacon: progress after 2s alone={progressAlone:F2}, after 1s contested={progressContested:F2} " +
			    $"(halted: {Mathf.Abs(progressContested - progressAlone) < 0.02f}), " +
			    $"activated={beacon.IsActivated}, oil inside after activation={oilInsideAfter}, " +
			    $"slick can re-oil sealed ground={oilCanReturn}");

			yield return Shot("beacon_activated");
		}

		private IEnumerator Phase_Elimination()
		{
			RoundManager round = RoundManager.Instance;

			_slick.Health.Damage(9999f, _hunter.gameObject, 0f, 0f, Vector3.right);
			yield return new WaitForSeconds(0.6f);

			Log($"elimination: slick alive={_slick.IsAlive}, round state={round.State}");
			yield return Shot("round_end");
		}

		/// <summary>
		/// The round clock ticks and the HUD shows it. The clock itself was parked out of the way
		/// in TakeControl; this puts a real value on it, watches it move at wall-clock rate, then
		/// parks it again. The expiry path - zero means the Slick wins - is exercised for real at
		/// the very end of the run, where ending the round stops mattering.
		/// </summary>
		private IEnumerator Phase_RoundClock()
		{
			RoundManager round = RoundManager.Instance;
			round.SetTimeRemaining(180f);

			float before = round.TimeRemaining;
			yield return new WaitForSeconds(1.2f);
			float after = round.TimeRemaining;

			yield return Shot("round_clock");

			Log($"ROUND CLOCK: {before:F1}s -> {after:F1}s over 1.2s of play " +
			    $"(want a ~1.2s drop), round duration {round.RoundDuration:F0}s, state={round.State}");

			round.SetTimeRemaining(9000f);
		}

		/// <summary>
		/// Healing in oil: damaged Slick, parked in its own slick, comes back up - but only after
		/// the out-of-combat delay, and never while dry.
		/// </summary>
		private IEnumerator Phase_Regen()
		{
			SlickRegen regen = _slick.GetComponent<SlickRegen>();
			OilField field = OilField.Instance;
			if (regen == null || field == null)
			{
				Log("FAIL: slick has no regen component");
				yield break;
			}

			Vector2 spot = new Vector2(6f, -14f);
			_slick.transform.position = spot;
			_hunter.transform.position = (Vector3)spot + new Vector3(-8f, 0f, 0f);
			yield return SettleSlick();
			field.AddOil(spot, 2.5f);

			_slick.Health.SetHealth(50f);
			// Freshly "damaged": the poll sees 90 -> 50 and starts the out-of-combat clock.
			yield return null;
			float blockedHealth = _slick.Health.CurrentHealth;
			bool healingDuringDelay = regen.IsHealing;

			// Sit through the delay, then long enough to see real movement.
			yield return new WaitForSeconds(regen.DelayAfterDamage + 0.3f);
			float healingStartHealth = _slick.Health.CurrentHealth;
			yield return new WaitForSeconds(2f);
			float healedHealth = _slick.Health.CurrentHealth;
			bool healingInOil = regen.IsHealing;

			yield return Shot("slick_healing_in_oil");

			// Off the oil: the heal has to stop.
			field.RemoveOil(spot, 6f);
			yield return new WaitForSeconds(0.4f);
			bool healingWhenDry = regen.IsHealing;

			Log($"REGEN: {blockedHealth:F0}hp damaged, healing during {regen.DelayAfterDamage:F0}s " +
			    $"combat delay={healingDuringDelay} (want False) | then {healingStartHealth:F1} -> " +
			    $"{healedHealth:F1}hp over 2s in oil at {regen.HealPerSecond:F0}hp/s, " +
			    $"healing={healingInOil} (want True) | off oil healing={healingWhenDry} (want False)");

			_slick.Health.ResetHealthToMaxHealth();
		}

		/// <summary>
		/// The Oil Burner gadget: picked on the loadout, it plants a burner that holds a circle of
		/// ground clear, refills any Hunter that stands in it, and burns out. Runs after Phase_Dragline
		/// because committing this kit switches the Dragline off.
		///
		/// Six rules to prove, and each one is checked against real elapsed time rather than a frame
		/// count - the burn, the resupply and the lifetime are all wall-clock timers, and the harness
		/// runs at several hundred frames a second.
		///
		/// The shipping lifetime is 90 s, which no capture run can sit through, so expiry is measured
		/// on a burner deliberately built with a short one and the shipping value is logged beside it.
		/// The alternative - trusting a countdown nobody watched reach zero - is exactly the kind of
		/// thing the harness exists to stop.
		/// </summary>
		private IEnumerator Phase_OilBurner()
		{
			OilField field = OilField.Instance;
			if (field == null || _weapon == null)
			{
				yield break;
			}

			HunterLoadout.Gadget = HunterLoadout.GadgetKind.OilBurner;
			HunterLoadout.ApplyTo(_hunter);
			Object.FindObjectOfType<SlicklineHUD>()?.RebuildPanels();

			HunterOilBurner burner = _hunter.GetComponent<HunterOilBurner>();
			if (burner == null || !burner.enabled)
			{
				Log("FAIL: oil burner missing or not enabled by the loadout");
				yield break;
			}

			float shippingLifetime = burner.LifetimeSeconds;
			int carried = burner.ChargesRemaining;

			// Standing in the middle of a slick - the exact spot the gadget is for. The Slick is parked
			// well clear so its own trail cannot repaint the circle mid-measurement.
			Vector2 spot = new Vector2(10f, 6f);
			_hunter.transform.position = spot;
			_slick.transform.position = (Vector3)spot + new Vector3(14f, 10f, 0f);
			yield return null;
			field.AddOil(spot, 6f);
			yield return null;

			bool oiledUnderfoot = field.IsOiled(spot);

			// --- rule 1: planting clears the circle ------------------------------------------------
			// Read with no yield in between: Place burns its first pass synchronously, so waiting a
			// frame here would only give oil creep a chance to muddy what is being measured.
			burner.UseAbility();
			bool dryUnderfoot = !field.IsOiled(spot);
			int afterFirst = burner.DeployedCount;
			int chargesAfterFirst = burner.ChargesRemaining;

			// --- rule 2: the burn is passive - oil painted back in gets eaten with no further input -
			// Same reason for reading `repaintedWet` immediately: the burner's next pass is due within
			// 0.15 s and the harness runs at several hundred frames a second, so a yield here would
			// make the "was it wet first?" half of the check a coin flip.
			field.AddOil(spot, 2.5f);
			bool repaintedWet = field.IsOiled(spot);
			yield return new WaitForSeconds(0.5f);
			bool repaintBurned = !field.IsOiled(spot);
			int cellsBurned = burner.OilCellsBurned;

			// --- rule 3: it refills tanks like the truck -------------------------------------------
			_weapon.SetAimDirection(Vector2.right);
			_weapon.Fire();
			yield return null;
			int ammoBefore = _weapon.CurrentAmmo;
			// Two seconds of standing still plus a margin, which is the burner's RefillTime.
			yield return new WaitForSeconds(2.6f);
			int ammoAfter = _weapon.CurrentAmmo;
			int refills = burner.RefillsGiven;

			yield return Shot("oil_burner_deployed");

			// --- rule 4: two out at once, and no more ----------------------------------------------
			_hunter.transform.position = spot + new Vector2(7f, 0f);
			yield return new WaitForSeconds(0.25f);
			burner.UseAbility();
			yield return null;
			int afterSecond = burner.DeployedCount;
			int chargesAfterSecond = burner.ChargesRemaining;
			bool readyWhenCapped = burner.IsReady;

			yield return Shot("oil_burner_two_out");

			// --- rule 5: the truck hands burners back, but does not raise the deployed cap ---------
			AmmoTruck truck = Object.FindObjectOfType<AmmoTruck>();
			bool restocked = false;
			bool readyAfterRestock = true;
			// Snapshotted at the moment of the check, not read back at log time: rule 7 below plants
			// another burner, which spends a charge, and the first version of this line reported that
			// later number as though the truck had only handed back one.
			int chargesAfterRestock = burner.ChargesRemaining;
			if (truck != null)
			{
				_hunter.transform.position = truck.transform.position;
				// The truck's own RefillTime is 3 s; give it that plus a margin to land.
				yield return new WaitForSeconds(3.6f);
				chargesAfterRestock = burner.ChargesRemaining;
				restocked = chargesAfterRestock >= carried;
				readyAfterRestock = burner.IsReady;
			}

			// --- rule 6: they burn out, and that frees a slot --------------------------------------
			// A third burner built short on purpose. Placed by hand rather than through UseAbility so
			// the deployed cap - which is the thing under test above - is not in the way of testing
			// expiry.
			OilBurnerDevice shortLived = OilBurnerDevice.Place(_hunter,
				(Vector2)_hunter.transform.position + new Vector2(3f, 0f), burner.BarrelSprite, 1.5f);
			yield return new WaitForSeconds(0.3f);
			bool litBeforeExpiry = shortLived != null && shortLived.SecondsRemaining > 0f;
			yield return new WaitForSeconds(1.6f);
			bool goneAfterExpiry = shortLived == null;

			// --- rule 7: the fire burns the Slick, and the Slick can smother it out ------------------
			// One rule with two halves, so it is measured as one: park the Slick in a fresh burner and
			// watch its health fall while the burner's integrity does, then confirm the burner died by
			// smothering rather than by running out of fuel.
			//
			// Placed through UseAbility rather than OilBurnerDevice.Place, which is the whole reason
			// LastPlaced exists. A directly-placed device is never added to the ability's deployed list,
			// so the ability cannot bank its totals when it dies - the first version of this test did
			// that and reported "smotheredBySlick=0, total burn damage 0" against a burn that had
			// demonstrably just taken the Slick from 90 to 54. The mechanic was right and the test was
			// measuring a burner nothing owned.
			//
			// Clearing the two still-lit burners first, so the ability has a free slot to place into.
			foreach (OilBurnerDevice leftover in
				Object.FindObjectsByType<OilBurnerDevice>(FindObjectsSortMode.None))
			{
				Object.Destroy(leftover.gameObject);
			}
			// Two frames: Destroy lands at the end of this one, and the ability prunes on the next.
			yield return null;
			yield return null;

			Vector2 contestSpot = (Vector2)spot + new Vector2(0f, 14f);
			_hunter.transform.position = contestSpot;
			yield return new WaitForSeconds(0.3f);
			burner.UseAbility();

			OilBurnerDevice contested = burner.LastPlaced;
			if (contested == null)
			{
				Log("FAIL: oil burner ability placed nothing for the smother test");
				yield break;
			}

			// Read the tuning off the device now: it destroys itself partway through this test.
			float burnDps = contested.SlickDamagePerSecond;
			float smotherRate = contested.SmotherPerSecond;
			float contestedGrace = contested.DamageGrace;
			int deployedForContest = burner.DeployedCount;

			// The Hunter well clear, so it is not the one being measured and cannot resupply either.
			_hunter.transform.position = (Vector3)contestSpot + new Vector3(0f, 12f, 0f);
			_slick.Health.ResetHealthToMaxHealth();
			yield return null;

			// The grace window: crossing the circle faster than the fire can catch must cost nothing.
			// Measured here rather than in the editor because it needs a sub-second sample, which a
			// scripted play-mode poke over an MCP round trip cannot take.
			float brushHealthBefore = _slick.Health.CurrentHealth;
			_slick.transform.position = contested.transform.position;
			yield return new WaitForSeconds(contested.DamageGrace * 0.5f);
			_slick.transform.position = (Vector3)contested.transform.position + new Vector3(14f, 0f, 0f);
			yield return new WaitForSeconds(0.3f);
			float brushHealthAfter = _slick.Health.CurrentHealth;
			bool brushWasFree = brushHealthAfter >= brushHealthBefore - 0.01f;

			_slick.Health.ResetHealthToMaxHealth();
			yield return new WaitForSeconds(0.2f);

			float slickHealthBefore = _slick.Health.CurrentHealth;
			float integrityBefore = contested.Integrity;
			_slick.transform.position = contested.transform.position;
			// Wall-clock, not frames: the burn tick, the smother drain and the integrity regen are all
			// real-time timers, and the harness runs at several hundred frames a second.
			yield return new WaitForSeconds(1.2f);

			float slickHealthMid = _slick.Health.CurrentHealth;
			float integrityMid = contested.Integrity;
			bool smotheringSeen = contested.IsBeingSmothered;
			bool stillLitMidway = contested != null && contested.SecondsRemaining > 0f;
			// Read off the device while it is alive as well as off the ability afterwards, so a zero in
			// the banked total can be told apart from a burn that never landed.
			float deviceDamageMid = contested.SlickDamageDealt;
			bool underAttackSeenByAbility = burner.IsAnyUnderAttack;

			// Photographed mid-smother, not after. The first version took this once the burner was already
			// destroyed, which is a picture of an empty floor and a revealed Slick - nothing about the
			// mechanic is visible in it. Here the fire is still up, visibly choking, with the Slick
			// standing in it and the rim dragged towards violet.
			yield return Shot("oil_burner_smothered");

			// Let the Slick finish the job. 100 integrity at 25/s is four seconds of contact.
			yield return new WaitForSeconds(3.6f);
			bool burnerGone = contested == null;
			float slickHealthAfter = _slick.Health.CurrentHealth;
			int smotheredCount = burner.BurnersSmothered;
			float burnDamage = burner.SlickDamageDealt;

			// And the other half of the trade: walking away must NOT leave a burner permanently chipped.
			OilBurnerDevice chipped = OilBurnerDevice.Place(_hunter,
				(Vector2)_hunter.transform.position + new Vector2(0f, 6f), burner.BarrelSprite, 60f);
			_slick.transform.position = chipped.transform.position;
			yield return new WaitForSeconds(1f);
			float chippedLow = chipped.Integrity;
			_slick.transform.position = (Vector3)chipped.transform.position + new Vector3(14f, 0f, 0f);
			yield return new WaitForSeconds(3.5f);
			float chippedRecovered = chipped.Integrity;
			_slick.Health.ResetHealthToMaxHealth();

			Log($"OIL BURNER vs SLICK: placed via ability ({deployedForContest} out) | brushing through " +
			    $"for {contestedGrace * 0.5f:F2}s of a {contestedGrace:F2}s grace: {brushHealthBefore:F0} -> " +
			    $"{brushHealthAfter:F0}, free={brushWasFree} (want True) | slick health " +
			    $"{slickHealthBefore:F0} -> {slickHealthMid:F0} after 1.2s standing in it (want a drop " +
			    $"at {burnDps:F0}hp/s) | integrity {integrityBefore:F0} -> {integrityMid:F0} at " +
			    $"{smotherRate:F0}/s | smothering seen={smotheringSeen} (want True), ability sees it=" +
			    $"{underAttackSeenByAbility} (want True), still lit midway={stillLitMidway} (want True), " +
			    $"device damage so far {deviceDamageMid:F0} | after 4.8s total: burner gone={burnerGone} " +
			    $"(want True), smotheredBySlick={smotheredCount} (want 1), slick health " +
			    $"{slickHealthAfter:F0}, banked burn damage {burnDamage:F0} (want ~34: four seconds of " +
			    $"contact at {burnDps:F0}hp/s less the grace) | " +
			    $"hit-and-run: integrity {chippedLow:F0} -> {chippedRecovered:F0} after 3.5s clear " +
			    $"(want recovery, so chipping in short visits is wasted)");

			Log($"OIL BURNER (deployable): carried {carried} (want 2) | planted in oil={oiledUnderfoot} " +
			    $"-> dry underfoot={dryUnderfoot}, {afterFirst} out, {chargesAfterFirst} left | " +
			    $"passive burn: repainted wet={repaintedWet} -> burned back off={repaintBurned}, " +
			    $"{cellsBurned} cells total | resupply: ammo {ammoBefore} -> " +
			    $"{ammoAfter}/{_weapon.MaximumAmmo} (want full), {refills} refill(s) given | " +
			    $"second planted: {afterSecond} out (cap {burner.MaximumDeployed}), " +
			    $"{chargesAfterSecond} left, IsReady={readyWhenCapped} (want False) | " +
			    $"truck restocked to {chargesAfterRestock} (want 2, got it={restocked}), " +
			    $"IsReady={readyAfterRestock} (want False - still 2 out) | " +
			    $"expiry on a 1.5s burner: lit={litBeforeExpiry} -> gone={goneAfterExpiry} " +
			    $"(shipping lifetime {shippingLifetime:F0}s)");
		}

		/// <summary>
		/// The synthesised audio stack: every clip the game uses is generated in code, so this just
		/// proves the synth ran for real during the run and produced the catalogue. Silence cannot
		/// be screenshotted; the count plus zero exceptions is the testable surface.
		/// </summary>
		private IEnumerator Phase_Audio()
		{
			// Round out the catalogue with anything gameplay hasn't already played.
			SlicklineAudio.Play("ui_click", 0.01f);
			SlicklineAudio.Play("win_hunters", 0.01f);
			SlicklineAudio.Play("win_slicks", 0.01f);
			yield return null;

			Log($"AUDIO: {SlicklineAudio.GeneratedClipCount} distinct clips synthesised and played " +
			    $"this run (weapons, hits, abilities, beacons, UI)");
		}

		/// <summary>
		/// The finale, and three systems in one: RestartRound reloads the scene cleanly, the fresh
		/// round starts Playing, and then the clock is run out for real - zero must end the round
		/// as a Slick win, which is `DESIGN.md`'s "survives until the round ends".
		/// </summary>
		private IEnumerator Phase_RestartAndClockExpiry()
		{
			RoundManager.Instance.RestartRound();

			// A scene load plus every Start in it. Real time, because nothing here is guaranteed
			// about timeScale mid-reload.
			yield return new WaitForSecondsRealtime(1.2f);

			RoundManager round = RoundManager.Instance;
			if (round == null || !ResolvePlayers())
			{
				Log("FAIL: restart did not produce a playable round");
				yield break;
			}
			TakeControl();

			Log($"RESTART: scene reloaded, state={round.State} (want Playing), " +
			    $"clock={round.RoundDuration:F0}s, both players present");

			// Now the expiry. Put the Slick somewhere alive and let the clock die.
			round.SetTimeRemaining(2.2f);
			yield return new WaitForSeconds(1.2f);
			yield return Shot("round_clock_low");

			yield return new WaitForSeconds(1.6f);
			Log($"CLOCK EXPIRY: state={round.State} (want SlicksWin - the Slick survived to the " +
			    $"end of the round), slick alive={_slick.IsAlive}");
			yield return Shot("slick_wins_by_surviving");
		}

		#endregion

		#region Helpers

		/// <summary>
		/// Waits for the Slick to actually come to rest. On oil its deceleration is deliberately
		/// low, so it keeps sliding (and keeps laying oil) for the best part of a second after the
		/// input stops - long enough to corrupt any measurement taken immediately.
		/// </summary>
		private IEnumerator SettleSlick(float timeout = 1.5f)
		{
			TopDownController controller = _slick.GetComponent<TopDownController>();
			_slickMovement.SetMovement(Vector2.zero);

			// A real-time wait first, unconditionally. A teleport looks like enormous velocity to
			// the controller, which is long enough for the Slick to stamp oil where it landed - and
			// because the controller derives speed on the fixed timestep, at 300 fps that stamp can
			// land half a dozen rendered frames after the teleport. Waiting a fixed number of frames
			// is not enough; this has to be wall-clock time.
			yield return new WaitForSeconds(0.15f);

			float elapsed = 0f;
			while (elapsed < timeout)
			{
				if (controller == null || controller.Speed.magnitude < 0.2f)
				{
					yield break;
				}
				elapsed += Time.deltaTime;
				yield return null;
			}
		}

		/// <summary>
		/// Captures a run of frames and tiles them into one contact-sheet PNG, left to right, top to
		/// bottom.
		///
		/// This exists because a single screenshot cannot show motion, and motion is exactly what
		/// "feel" is made of - wind-up, easing, recovery, whether a dash reads as a lunge or a
		/// teleport. A strip of consecutive frames shows all of that in one image. No GIF encoder
		/// and no ffmpeg on this machine, and a contact sheet is arguably better anyway: every frame
		/// is visible at once and comparable side by side, rather than flashing past.
		/// </summary>
		private IEnumerator MotionStrip(string name, int frames = 8, float interval = 0.06f,
			int columns = 4, int divisor = 3)
		{
			var shots = new System.Collections.Generic.List<Color32[]>(frames);
			int tileWidth = 0;
			int tileHeight = 0;

			for (int i = 0; i < frames; i++)
			{
				yield return new WaitForEndOfFrame();

				Texture2D full = ScreenCapture.CaptureScreenshotAsTexture();
				tileWidth = full.width / divisor;
				tileHeight = full.height / divisor;

				// Nearest-neighbour downscale. Good enough to judge movement, and it avoids
				// allocating render textures every frame mid-ability.
				Color32[] source = full.GetPixels32();
				Color32[] tile = new Color32[tileWidth * tileHeight];
				for (int y = 0; y < tileHeight; y++)
				{
					int sourceRow = y * divisor * full.width;
					int targetRow = y * tileWidth;
					for (int x = 0; x < tileWidth; x++)
					{
						tile[targetRow + x] = source[sourceRow + x * divisor];
					}
				}

				shots.Add(tile);
				Destroy(full);

				if (interval > 0f)
				{
					yield return new WaitForSeconds(interval);
				}
			}

			if (shots.Count == 0 || tileWidth == 0)
			{
				yield break;
			}

			const int gutter = 2;
			int rows = Mathf.CeilToInt(shots.Count / (float)columns);
			int sheetWidth = columns * tileWidth + (columns - 1) * gutter;
			int sheetHeight = rows * tileHeight + (rows - 1) * gutter;

			Texture2D sheet = new Texture2D(sheetWidth, sheetHeight, TextureFormat.RGBA32, false);
			Color32[] background = new Color32[sheetWidth * sheetHeight];
			Color32 divider = new Color32(255, 90, 40, 255); // loud, so tile edges are unmistakable
			for (int i = 0; i < background.Length; i++)
			{
				background[i] = divider;
			}
			sheet.SetPixels32(background);

			for (int i = 0; i < shots.Count; i++)
			{
				int column = i % columns;
				// Row 0 is the top of the sheet, but texture y starts at the bottom.
				int row = rows - 1 - (i / columns);
				int originX = column * (tileWidth + gutter);
				int originY = row * (tileHeight + gutter);
				sheet.SetPixels32(originX, originY, tileWidth, tileHeight, shots[i]);
			}

			sheet.Apply(false);

			_shotIndex++;
			string file = Path.Combine(_outputDirectory,
				_shotIndex.ToString("00", CultureInfo.InvariantCulture) + "_" + name + "_motion.png");
			File.WriteAllBytes(file, sheet.EncodeToPNG());
			Destroy(sheet);

			Log($"motion strip ({shots.Count} frames, {interval * 1000f:F0}ms apart) -> {file}");
		}

		private IEnumerator Shot(string name)
		{
			_shotIndex++;
			string file = Path.Combine(_outputDirectory,
				_shotIndex.ToString("00", CultureInfo.InvariantCulture) + "_" + name + ".png");

			ScreenCapture.CaptureScreenshot(file);
			// CaptureScreenshot writes at the end of the frame; give it two to land on disk.
			yield return new WaitForEndOfFrame();
			yield return null;
			yield return null;

			Log("screenshot -> " + file);
		}

		private static void Log(string message)
		{
			Debug.Log("[CAPTURE] " + message);
		}

		private static void Quit(int code)
		{
#if UNITY_EDITOR
			UnityEditor.EditorApplication.isPlaying = false;
#else
			Application.Quit(code);
#endif
		}

		#endregion
	}
}
