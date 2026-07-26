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

		private string _outputDirectory;
		private SlicklinePlayer _hunter;
		private SlicklinePlayer _slick;
		private CharacterMovement _hunterMovement;
		private CharacterMovement _slickMovement;
		private HunterWeapon _weapon;
		private int _shotIndex;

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

			yield return Phase_SpeedComparison();
			yield return Phase_OilTrail();
			yield return Phase_Burst();
			yield return Phase_Charge();
			yield return Phase_MotionSensor();
			yield return Phase_Flamethrower();
			yield return Phase_AmmoTruck();
			yield return Phase_OilStress();
			yield return Phase_Beacon();
			yield return Phase_Elimination();

			Log("CAPTURE COMPLETE");
			yield return new WaitForSeconds(0.5f);
			Quit(0);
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

			// Hunter, for comparison.
			_hunter.transform.position = new Vector3(-14f, laneY - 2f, 0f);
			float hunterSpeed = 0f;
			yield return MeasureSpeed(hunterController, Vector2.right, 1.6f, value => hunterSpeed = value,
				useHunter: true);

			oil.MinimumSpeedToDeposit = originalThreshold;
			OilField.Instance.RemoveOil(new Vector2(0f, laneY), 30f);

			float difference = drySpeed > 0f ? (oilSpeed - drySpeed) / drySpeed * 100f : 0f;
			Log($"SPEED: slick dry {drySpeed:F2} u/s | slick on oil {oilSpeed:F2} u/s | " +
			    $"difference {difference:F0}% (brief requires >=30%) | hunter {hunterSpeed:F2} u/s");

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

			Log($"motion sensor: charges {chargesBefore} -> {sensor.ChargesRemaining}, " +
			    $"ready before={readyBefore} after={sensor.IsReady} (single use per round)");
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

		private IEnumerator Phase_Burst()
		{
			SlickBurst burst = _slick.GetComponent<SlickBurst>();
			if (burst == null)
			{
				yield break;
			}

			// Park the Hunter next to the Slick so the slow actually lands on someone.
			_hunter.transform.position = _slick.transform.position + new Vector3(2.5f, 0f, 0f);
			yield return null;

			int before = OilField.Instance.OilCellCount;
			burst.UseAbility();
			yield return new WaitForSeconds(0.25f);

			SlowEffect slow = _hunter.GetComponent<SlowEffect>();
			Log($"burst: +{OilField.Instance.OilCellCount - before} oil cells, " +
			    $"hunter slowed={slow != null && slow.IsSlowed} for {slow?.SecondsRemaining:F1}s, " +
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

			float hunterHealthBefore = _hunter.Health.CurrentHealth;

			// Put the Hunter in the Charge's path, standing on the oil the Burst just laid.
			Vector3 slickPosition = _slick.transform.position;
			_hunter.transform.position = slickPosition + new Vector3(3.5f, 0f, 0f);
			_slickMovement.SetMovement(Vector2.right);
			yield return null;

			// Sampled before the charge: after it, knockback has already moved the Hunter, so
			// checking then would report the wrong ground.
			bool hunterOnOil = OilField.Instance.IsOiled(_hunter.transform.position);

			charge.UseAbility();
			yield return new WaitForSeconds(0.45f);
			_slickMovement.SetMovement(Vector2.zero);
			Log($"charge: hunter hp {hunterHealthBefore:F0} -> {_hunter.Health.CurrentHealth:F0} " +
			    $"(hunter standing on oil: {hunterOnOil}), cooldown {charge.CooldownRemaining:F1}s of {charge.Cooldown}s");

			yield return Shot("charge");
		}

		private IEnumerator Phase_Flamethrower()
		{
			if (_weapon == null)
			{
				yield break;
			}

			// Have the Slick lay a fresh patch first, so there is definitely oil to burn.
			float laying = 0f;
			while (laying < 1.2f)
			{
				_slickMovement.SetMovement(Vector2.right);
				laying += Time.deltaTime;
				yield return null;
			}
			_slickMovement.SetMovement(Vector2.zero);

			// Then stand the Hunter off to one side and spray down the lane.
			_hunter.transform.position = _slick.transform.position + new Vector3(-4f, 0f, 0f);
			yield return null;

			int ammoBefore = _weapon.CurrentAmmo;
			int cellsBefore = OilField.Instance.OilCellCount;
			float healthBefore = _slick.Health.CurrentHealth;
			bool shotTaken = false;

			float elapsed = 0f;
			while (elapsed < 1.6f)
			{
				// The harness can't press a mouse button, so it aims and pulls the trigger through
				// the weapon's own public API - same code path the player drives.
				_weapon.SetAimDirection(_slick.Position - (Vector2)_hunter.transform.position);
				_weapon.Fire();

				if (!shotTaken && elapsed > 0.6f)
				{
					shotTaken = true;
					yield return Shot("flamethrower");
				}

				elapsed += Time.deltaTime;
				yield return null;
			}

			Log($"flamethrower: burned {cellsBefore - OilField.Instance.OilCellCount} oil cells, " +
			    $"ammo {ammoBefore} -> {_weapon.CurrentAmmo} (state {_weapon.State}), " +
			    $"slick hp {healthBefore:F0} -> {_slick.Health.CurrentHealth:F0}");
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
			_slick.transform.position = beacon.transform.position + new Vector3(14f, 0f, 0f);
			yield return new WaitForSeconds(2f);
			float progressAlone = beacon.ActivationProgress;

			// 2. Slick walks in: progress must halt, not reset.
			_slick.transform.position = beacon.transform.position + new Vector3(1f, 0f, 0f);
			yield return new WaitForSeconds(1f);
			float progressContested = beacon.ActivationProgress;

			yield return Shot("beacon_contested");

			// 3. Slick leaves, Hunter finishes the channel.
			_slick.transform.position = beacon.transform.position + new Vector3(16f, 0f, 0f);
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

		#endregion

		#region Helpers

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
