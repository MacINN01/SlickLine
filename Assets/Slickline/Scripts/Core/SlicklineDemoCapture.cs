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
			yield return Phase_TankEconomy();
			yield return Phase_Creep();
			yield return Phase_Showcase();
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
