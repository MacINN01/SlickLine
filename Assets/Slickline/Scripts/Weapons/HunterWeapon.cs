using System.Collections.Generic;
using MoreMountains.TopDownEngine;
using MoreMountains.Tools;
using UnityEngine;

namespace Slickline
{
	/// <summary>
	/// Aiming, firing, ammo and weapon switching for the Hunter.
	///
	/// Deviation from the suggested architecture, flagged deliberately: this does NOT subclass the
	/// TopDown Engine's Weapon/ProjectileWeapon. That pipeline is built around spawning projectiles
	/// or swinging melee hitboxes, while the flamethrower's job is to sweep a cone against a byte
	/// grid and a short list of players. Wrapping the engine's weapon state machine around that
	/// would mean fighting it in three places. Instead this is a CharacterAbility with its own
	/// four-state machine, which keeps the whole weapon readable in one file.
	/// </summary>
	public class HunterWeapon : CharacterAbility
	{
		public enum WeaponKind
		{
			/// <summary>Continuous cone: ticks while held, burns oil, damages anything in the cone.</summary>
			Cone,
			/// <summary>Semi-auto hitscan spread: one volley of pellets per press.</summary>
			Spread
		}

		public enum WeaponState
		{
			Idle,
			Firing,
			Empty
		}

		/// <summary>
		/// All tunable weapon values live here rather than as loose fields, so adding a third
		/// weapon is a new list entry instead of new code.
		/// </summary>
		[System.Serializable]
		public class WeaponMode
		{
			public string Name = "FLAMETHROWER";
			public WeaponKind Kind = WeaponKind.Cone;

			[Header("Shape")]
			public float Range = 5f;
			[Tooltip("Half-angle of the cone, in degrees. 22 gives a 44 degree spray.")]
			public float HalfAngle = 22f;

			[Header("Rate & damage")]
			[Tooltip("Seconds between damage ticks (Cone) or between shots (Spread).")]
			public float TimeBetweenUses = 0.1f;
			[Tooltip("Damage per tick (Cone) or per pellet (Spread), at point blank.")]
			public float Damage = 2.5f;
			[Tooltip("Fraction of the damage left at maximum range. 1 = no falloff. Keeps the flamethrower a close-range threat instead of a lane sweeper.")]
			[Range(0.1f, 1f)] public float DamageAtMaximumRange = 0.45f;
			[Tooltip("Fraction of the range that still deals full damage before falloff starts.")]
			[Range(0f, 1f)] public float FullDamageRange01 = 0.45f;
			[Tooltip("Pellets per shot. Spread only.")]
			public int PelletCount = 5;

			[Header("Ammo")]
			public int AmmoCapacity = 90;
			public int AmmoPerUse = 1;

			[Header("Behaviour")]
			[Tooltip("Cone weapons burn the oil they touch. Spread weapons don't.")]
			public bool BurnsOil = true;
			[Tooltip("Fraction of the weapon's range that actually burns oil. 1 means the flame clears everything it can reach - the whole point of the weapon is opening a lane, and holding it back to 0.7 made it feel like it was achieving nothing.")]
			[Range(0.2f, 1f)] public float BurnRange01 = 1f;
			[Tooltip("Fraction of the weapon's cone angle that burns oil. Just under 1 so the very edge of the visible flame is heat haze rather than a clean cut.")]
			[Range(0.2f, 1f)] public float BurnAngle01 = 0.95f;
			[Tooltip("Semi-auto weapons need the trigger released between shots.")]
			public bool SemiAuto = false;

			[Tooltip("Radius of oil scrubbed where a hitscan shot lands. 0 for none. This is how a Spread weapon gets oil damage at all - BurnsOil only ever drove the flamethrower's cone - and it is what gives the doc its 'low' (Scatter Gun) and 'medium' (Harpoon) oil destruction without a second code path.")]
			public float ImpactBurnRadius = 0f;

			[Tooltip("Metres a hitscan shot drags what it hits, towards the shooter. 0 for none. The Harpoon's signature: it takes the Slick out of the oil it is hiding and healing in. A distance rather than an impulse - a force-based version landed 5cm, because the impulse decays in a few frames and the character's own deceleration eats the rest.")]
			public float PullDistance = 0f;

			[Tooltip("Seconds the pull takes. Long enough to see, short enough that the Slick cannot simply drive out of it.")]
			public float PullDuration = 0.22f;

			[Header("Look")]
			public Color Color = new Color(1f, 0.55f, 0.15f, 0.55f);

			[HideInInspector] public int CurrentAmmo;
		}

		/// <summary>
		/// The weapon catalogue - everything that exists, not everything the Hunter is carrying.
		/// What it actually carries is the subset in <see cref="EquipOnly"/>, chosen on the loadout
		/// screen. Splitting the two is what lets a Hunter go out with one weapon instead of both
		/// without deleting the other one from the game.
		/// </summary>
		[Header("Weapons")]
		public WeaponMode[] Modes =
		{
			new WeaponMode
			{
				Name = "FLAMETHROWER", Kind = WeaponKind.Cone,
				Range = 4.2f, HalfAngle = 18f,
				TimeBetweenUses = 0.1f, Damage = 2.5f,
				DamageAtMaximumRange = 0.45f, FullDamageRange01 = 0.45f,
				AmmoCapacity = 90, AmmoPerUse = 1,
				BurnsOil = true, BurnRange01 = 1f, BurnAngle01 = 0.95f, SemiAuto = false,
				Color = new Color(1f, 0.58f, 0.18f, 0.8f)
			},
			new WeaponMode
			{
				Name = "SCATTER GUN", Kind = WeaponKind.Spread,
				Range = 6.5f, HalfAngle = 13f,
				TimeBetweenUses = 0.35f, Damage = 9f, PelletCount = 5,
				DamageAtMaximumRange = 0.55f, FullDamageRange01 = 0.35f,
				AmmoCapacity = 4, AmmoPerUse = 1,
				BurnsOil = false, SemiAuto = true,
				// "Low oil destruction efficiency", per the doc - a scrub barely wider than the
				// pellet spread lands on, not a lane.
				ImpactBurnRadius = 0.5f,
				Color = new Color(1f, 0.9f, 0.5f, 0.5f)
			},
			new WeaponMode
			{
				// The doc's precision option: bolt-action 6, long range, high damage to the Slick,
				// medium oil damage, and it pulls the Slick out of its oil.
				//
				// One pellet rather than a new WeaponKind: a harpoon is a spread of exactly one, and
				// the hitscan path already does everything else it needs. The bolt action is the
				// 1.1s between shots, not a reload state machine - the truck is still where ammo
				// comes from, same as every other weapon here.
				Name = "HARPOON GUN", Kind = WeaponKind.Spread,
				Range = 13f, HalfAngle = 0f,
				TimeBetweenUses = 1.1f, Damage = 34f, PelletCount = 1,
				// Barely any falloff: this is the weapon you are supposed to use from across the
				// arena, so punishing range would remove the reason to carry it.
				DamageAtMaximumRange = 0.85f, FullDamageRange01 = 0.7f,
				AmmoCapacity = 6, AmmoPerUse = 1,
				BurnsOil = false, SemiAuto = true,
				ImpactBurnRadius = 1.3f,
				// Far enough to matter: it clears the 1.3m patch the shot just burned, so a Slick
				// hit while submerged genuinely ends up off its own oil.
				PullDistance = 3f,
				PullDuration = 0.22f,
				Color = new Color(0.6f, 0.95f, 1f, 0.75f)
			}
		};

		[Header("Aim")]
		[Tooltip("Player 1 aims with the mouse. Player 2 (and gamepads) aim with the right stick.")]
		public bool UseMouseAim = true;

		[Header("Line of sight")]
		[Tooltip("Layers that block damage. Oil is unaffected by walls - see the known issues note.")]
		public LayerMask BlockingLayers;

		public WeaponState State { get; private set; } = WeaponState.Idle;
		public WeaponMode CurrentMode => Modes[EquippedIndexAt(_modeIndex)];
		public int CurrentAmmo => CurrentMode.CurrentAmmo;
		public int MaximumAmmo => CurrentMode.AmmoCapacity;
		public Vector2 AimDirection { get; private set; } = Vector2.right;

		/// <summary>
		/// Where the player is pointing, on the ground plane: the cursor's own ground point under
		/// mouse aim, a point one range out along the stick otherwise. The vision cone ends here, so
		/// what the player sees drawn and what the weapon will hit are the same thing.
		/// </summary>
		public Vector2 AimPoint { get; private set; }

		/// <summary>
		/// How far off centre the player is pointing, per axis, in [-1, 1].
		///
		/// Deliberately a *screen*-space quantity and not a world one, because
		/// <see cref="ArenaCamera"/> leads the view with it. A world-space lead feeds back on itself
		/// under mouse aim: moving the camera toward the cursor moves the ground point under a
		/// stationary cursor, which asks the camera to move again, and the lead runs away to its
		/// clamp. The cursor's offset from the centre of the screen does not move when the camera
		/// does, so the loop closes.
		/// </summary>
		public Vector2 AimLead01 { get; private set; }

		/// <summary>Reach of the equipped weapon, in world units. What the vision cone draws to.</summary>
		public float CurrentRange => CurrentMode.Range;

		/// <summary>Half-angle of the equipped weapon's cone in degrees. 0 is the harpoon's single line.</summary>
		public float CurrentHalfAngle => CurrentMode.HalfAngle;

		/// <summary>How many weapons the Hunter is actually carrying. 1 means Tab does nothing.</summary>
		public int EquippedCount => _equipped.Count;

		/// <summary>Carried weapon names, for the HUD and the self-test log.</summary>
		public string EquippedNames
		{
			get
			{
				string names = "";
				for (int i = 0; i < _equipped.Count; i++)
				{
					names += (i > 0 ? " + " : "") + Modes[_equipped[i]].Name;
				}
				return names;
			}
		}

		/// <summary>
		/// Running total of oil cells this weapon has burned. Counted here rather than diffed from
		/// the field's total, which now moves on its own as oil creeps.
		/// </summary>
		public int OilCellsBurned { get; private set; }

		/// <summary>Indices into Modes, in carry order. Never empty once initialised.</summary>
		private readonly List<int> _equipped = new List<int>(2);

		private int _modeIndex;
		private float _nextUseTime;
		private bool _triggerHeldSinceLastShot;
		private Camera _camera;
		private Transform _muzzle;
		private SpriteRenderer _coneRenderer;
		private SpriteRenderer _coreRenderer;
		private SpriteRenderer _aimRenderer;
		private float _coneVisibleUntil;
		private ParticleSystem _flameParticles;
		private ParticleSystem _emberParticles;

		protected override void Initialization()
		{
			base.Initialization();

			_camera = Camera.main;

			for (int i = 0; i < Modes.Length; i++)
			{
				Modes[i].CurrentAmmo = Modes[i].AmmoCapacity;
			}

			// Carrying everything is the default, so a Hunter that never sees a loadout screen -
			// the self-test harness, or the scene opened straight from the editor - behaves exactly
			// as it did before loadouts existed.
			EnsureEquipped();

			if (BlockingLayers == 0)
			{
				BlockingLayers = LayerManager.ObstaclesLayerMask;
			}

			BuildVisuals();
			UpdateState();
		}

		#region Visuals

		private void BuildVisuals()
		{
			// A pivot the cone and the aim marker hang off, rotated to the aim direction.
			GameObject muzzle = new GameObject("Muzzle");
			muzzle.transform.SetParent(transform, false);
			_muzzle = muzzle.transform;

			GameObject cone = new GameObject("FlameCone");
			cone.transform.SetParent(_muzzle, false);
			_coneRenderer = cone.AddComponent<SpriteRenderer>();
			_coneRenderer.sprite = SlicklineShapes.Cone();
			_coneRenderer.sortingOrder = 5;
			_coneRenderer.enabled = false;

			// The hot core doubles as a readout: it is exactly the part of the cone that burns oil,
			// so a player can see where the flame stops cleaning ground without reading a tooltip.
			GameObject core = new GameObject("FlameCore");
			core.transform.SetParent(_muzzle, false);
			_coreRenderer = core.AddComponent<SpriteRenderer>();
			_coreRenderer.sprite = SlicklineShapes.Cone();
			_coreRenderer.sortingOrder = 6;
			_coreRenderer.enabled = false;

			GameObject marker = new GameObject("AimMarker");
			marker.transform.SetParent(_muzzle, false);
			marker.transform.localPosition = new Vector3(1.1f, 0f, 0f);
			marker.transform.localScale = new Vector3(0.5f, 0.35f, 1f);
			_aimRenderer = marker.AddComponent<SpriteRenderer>();
			_aimRenderer.sprite = SlicklineShapes.Arrow();
			_aimRenderer.color = new Color(1f, 1f, 1f, 0.5f);
			_aimRenderer.sortingOrder = 6;

			BuildParticles();
		}

		private void BuildParticles()
		{
			// Fire puffs. Parented under the muzzle with +Z rotated onto +X: a ParticleSystem
			// cone emits along its local +Z, and the muzzle aims along +X, so this one rotation
			// makes the emission cone follow the aim for free.
			_flameParticles = SlicklineParticles.CreateSystem("FlameParticles", _muzzle,
				SlicklineParticles.AdditiveMaterial(), 12);
			_flameParticles.transform.localRotation = Quaternion.Euler(0f, 90f, 0f);

			ParticleSystem.MainModule flameMain = _flameParticles.main;
			flameMain.startLifetime = new ParticleSystem.MinMaxCurve(0.26f, 0.42f);
			flameMain.startSpeed = new ParticleSystem.MinMaxCurve(8f, 12f);
			flameMain.startSize = new ParticleSystem.MinMaxCurve(0.35f, 0.6f);
			flameMain.startRotation = new ParticleSystem.MinMaxCurve(0f, Mathf.PI * 2f);

			ParticleSystem.ShapeModule flameShape = _flameParticles.shape;
			flameShape.enabled = true;
			flameShape.shapeType = ParticleSystemShapeType.Cone;
			flameShape.radius = 0.12f;

			// White-hot at the nozzle, orange in flight, dark red as it dies - the classic ramp.
			ParticleSystem.ColorOverLifetimeModule flameColor = _flameParticles.colorOverLifetime;
			flameColor.enabled = true;
			flameColor.color = SlicklineParticles.FadeGradient(
				new Color(1f, 0.92f, 0.6f), new Color(0.9f, 0.3f, 0.08f), 0.9f, 0.55f);

			// Puffs swell as they cool, which is what makes the stream read as a volume of gas.
			ParticleSystem.SizeOverLifetimeModule flameSize = _flameParticles.sizeOverLifetime;
			flameSize.enabled = true;
			flameSize.size = new ParticleSystem.MinMaxCurve(1f,
				new AnimationCurve(new Keyframe(0f, 0.4f), new Keyframe(0.6f, 1f), new Keyframe(1f, 1.25f)));

			// Embers: burning oil spits short-lived sparks. Also reused as the scatter gun's
			// muzzle sparks - same look, different colour per emit.
			_emberParticles = SlicklineParticles.CreateSystem("EmberParticles", transform,
				SlicklineParticles.AdditiveMaterial(), 13);

			ParticleSystem.MainModule emberMain = _emberParticles.main;
			emberMain.startLifetime = new ParticleSystem.MinMaxCurve(0.25f, 0.55f);
			emberMain.startSize = new ParticleSystem.MinMaxCurve(0.08f, 0.18f);

			ParticleSystem.ColorOverLifetimeModule emberColor = _emberParticles.colorOverLifetime;
			emberColor.enabled = true;
			emberColor.color = SlicklineParticles.FadeGradient(
				new Color(1f, 0.85f, 0.4f), new Color(1f, 0.35f, 0.1f), 1f, 0.7f);
		}

		private void UpdateVisuals()
		{
			float angle = Mathf.Atan2(AimDirection.y, AimDirection.x) * Mathf.Rad2Deg;
			_muzzle.rotation = Quaternion.Euler(0f, 0f, angle);

			bool showCone = Time.time < _coneVisibleUntil;
			bool showCore = showCone && CurrentMode.BurnsOil;
			if (_coneRenderer.enabled != showCone)
			{
				_coneRenderer.enabled = showCone;
			}
			if (_coreRenderer.enabled != showCore)
			{
				_coreRenderer.enabled = showCore;
			}

			if (!showCone)
			{
				return;
			}

			WeaponMode mode = CurrentMode;
			// The cone sprite is 1x1 with its pivot on the tip, so scaling by (range, width)
			// makes it match the angles the damage code actually uses.
			float width = 2f * mode.Range * Mathf.Tan(mode.HalfAngle * Mathf.Deg2Rad);
			// Breathes a little each tick so a held trigger looks alive rather than stamped.
			float pulse = Random.Range(0.93f, 1.06f);
			_coneRenderer.transform.localScale = new Vector3(mode.Range * pulse, width * pulse, 1f);

			Color color = mode.Color;
			// Cheap flicker so a continuous beam doesn't look like a static triangle.
			color.a *= Random.Range(0.75f, 1f);
			_coneRenderer.color = color;

			if (!_coreRenderer.enabled)
			{
				return;
			}

			float coreRange = mode.Range * mode.BurnRange01;
			float coreWidth = 2f * coreRange * Mathf.Tan(mode.HalfAngle * mode.BurnAngle01 * Mathf.Deg2Rad);
			_coreRenderer.transform.localScale =
				new Vector3(coreRange * pulse, coreWidth * Random.Range(0.85f, 1.05f), 1f);

			// Whiter and much denser than the outer cone: without the contrast the two cones blend
			// into one flat brown triangle and the burn reach stops being readable.
			_coreRenderer.color = new Color(1f, 0.95f, 0.78f, 0.85f * Random.Range(0.8f, 1f));
		}

		#endregion

		#region Input & firing

		protected override void HandleInput()
		{
			if (_inputManager == null)
			{
				return;
			}

			UpdateAim();

			if (_inputManager.SwitchWeaponButton.State.CurrentState == MMInput.ButtonStates.ButtonDown)
			{
				SwitchWeapon();
			}

			MMInput.ButtonStates shoot = _inputManager.ShootButton.State.CurrentState;
			bool pressed = shoot == MMInput.ButtonStates.ButtonPressed || shoot == MMInput.ButtonStates.ButtonDown;

			if (!pressed)
			{
				_triggerHeldSinceLastShot = false;
				State = CurrentMode.CurrentAmmo > 0 ? WeaponState.Idle : WeaponState.Empty;
				return;
			}

			Fire();
		}

		/// <summary>
		/// Overrides the aim direction. Used by the scripted capture harness, which has no mouse.
		/// </summary>
		public void SetAimDirection(Vector2 direction)
		{
			if (direction.sqrMagnitude > 0.0001f)
			{
				AimDirection = direction.normalized;
			}
		}

		public override void ProcessAbility()
		{
			base.ProcessAbility();
			UpdateVisuals();
		}

		private void UpdateAim()
		{
			if (UseMouseAim && !_inputManager.IsMobile)
			{
				if (_camera == null)
				{
					_camera = Camera.main;
				}
				if (_camera != null)
				{
					// Where the cursor lands on the Z=0 gameplay plane. Not ScreenToWorldPoint: under
					// a tilted perspective camera that returns a point at a depth we never asked for,
					// which left the aim pinned regardless of where the mouse was.
					Vector2 mouse = _inputManager.MousePosition;
					if (ArenaTilt.TryGroundPoint(_camera, mouse, out Vector2 ground))
					{
						Vector2 toMouse = ground - (Vector2)transform.position;
						if (toMouse.sqrMagnitude > 0.01f)
						{
							AimDirection = toMouse.normalized;
						}
					}

					AimLead01 = ScreenLead(mouse);
					UpdateAimPoint();
					return;
				}
			}

			if (_inputManager.SecondaryMovement.sqrMagnitude > 0.05f)
			{
				AimDirection = _inputManager.SecondaryMovement.normalized;
				AimLead01 = Vector2.ClampMagnitude(_inputManager.SecondaryMovement, 1f);
			}
			else if (_inputManager.LastNonNullPrimaryMovement.sqrMagnitude > 0.05f)
			{
				// No aim stick input: point where the player is walking.
				AimDirection = _inputManager.LastNonNullPrimaryMovement.normalized;
				// Half strength: walking is a weaker statement of intent than pointing, and a full
				// lead on it makes the camera swing every time the player changes direction.
				AimLead01 = Vector2.ClampMagnitude(_inputManager.LastNonNullPrimaryMovement, 1f) * 0.5f;
			}
			else
			{
				AimLead01 = Vector2.zero;
			}

			UpdateAimPoint();
		}

		/// <summary>
		/// The cursor's offset from the centre of the screen, normalized so the screen edge is 1.
		/// Clamped to the unit circle so a cursor parked in a corner does not lead further than one
		/// parked against an edge.
		/// </summary>
		private static Vector2 ScreenLead(Vector2 screenPosition)
		{
			float halfWidth = Mathf.Max(1f, Screen.width * 0.5f);
			float halfHeight = Mathf.Max(1f, Screen.height * 0.5f);
			return Vector2.ClampMagnitude(new Vector2(
				(screenPosition.x - halfWidth) / halfWidth,
				(screenPosition.y - halfHeight) / halfHeight), 1f);
		}

		private void UpdateAimPoint()
		{
			AimPoint = (Vector2)transform.position + AimDirection * CurrentMode.Range;
		}

		/// <summary>
		/// One trigger pull. Called every frame the trigger is held; the mode's fire rate and
		/// semi-auto flag decide whether anything actually happens. Public so the capture harness
		/// exercises the same path the player does, ammo spend included.
		/// </summary>
		public void Fire()
		{
			WeaponMode mode = CurrentMode;

			if (mode.CurrentAmmo < mode.AmmoPerUse)
			{
				State = WeaponState.Empty;
				return;
			}

			if (Time.time < _nextUseTime)
			{
				return;
			}

			if (mode.SemiAuto && _triggerHeldSinceLastShot)
			{
				return;
			}

			_nextUseTime = Time.time + mode.TimeBetweenUses;
			_triggerHeldSinceLastShot = true;
			mode.CurrentAmmo -= mode.AmmoPerUse;
			State = WeaponState.Firing;

			if (mode.Kind == WeaponKind.Cone)
			{
				FireCone(mode);
			}
			else
			{
				FireSpread(mode);
			}

			if (mode.CurrentAmmo <= 0)
			{
				State = WeaponState.Empty;
			}
		}

		private void FireCone(WeaponMode mode)
		{
			Vector2 origin = transform.position;
			int burnedThisTick = 0;

			if (mode.BurnsOil && OilField.Instance != null)
			{
				// Burns the full reach of the flame, and the oil layer scorches what it takes, so a
				// sweep carves a lane that stays open for a few seconds instead of closing behind
				// the Hunter on the next creep pass.
				burnedThisTick = OilField.Instance.RemoveOilInCone(origin, AimDirection,
					mode.Range * mode.BurnRange01, mode.HalfAngle * mode.BurnAngle01);
				OilCellsBurned += burnedThisTick;
			}

			DamagePlayersInCone(origin, mode);
			_coneVisibleUntil = Time.time + mode.TimeBetweenUses * 1.6f;

			EmitFlame(mode);
			EmitBurnEmbers(origin, mode, burnedThisTick);
			SpawnMuzzleFlash(origin, mode, 0.5f);
			SlicklineAudio.MaintainLoop("flame_loop", 0.55f);
			ArenaCamera.Shake(0.045f, 0.09f);
		}

		/// <summary>One tick's worth of fire puffs, sized to the current mode's reach.</summary>
		private void EmitFlame(WeaponMode mode)
		{
			if (_flameParticles == null)
			{
				return;
			}

			// Speed x lifetime ~ range: the puffs die out right around the cone's tip, so the
			// particle stream and the damage code agree about how far the weapon reaches.
			float averageLifetime = 0.34f;
			ParticleSystem.MainModule main = _flameParticles.main;
			float speed = mode.Range / averageLifetime;
			main.startSpeed = new ParticleSystem.MinMaxCurve(speed * 0.75f, speed * 1.1f);

			ParticleSystem.ShapeModule shape = _flameParticles.shape;
			shape.angle = mode.HalfAngle * 0.8f;

			_flameParticles.Emit(6);
		}

		/// <summary>
		/// Sparks where oil is actually burning away, scaled by how much this tick destroyed.
		/// Doubles as a gameplay readout: embers mean the flame is really clearing ground, no
		/// embers over dry floor means ammo wasted. Replaces the old ring-flicker embers.
		/// </summary>
		private void EmitBurnEmbers(Vector2 origin, WeaponMode mode, int cellsBurned)
		{
			if (_emberParticles == null || cellsBurned <= 0)
			{
				return;
			}

			float burnRange = mode.Range * mode.BurnRange01;
			float burnHalfAngle = mode.HalfAngle * mode.BurnAngle01;
			int count = Mathf.Min(6, 1 + cellsBurned / 3);

			ParticleSystem.EmitParams emit = new ParticleSystem.EmitParams();
			for (int i = 0; i < count; i++)
			{
				Vector2 direction = Rotate(AimDirection, Random.Range(-burnHalfAngle, burnHalfAngle));
				emit.position = origin + direction * (burnRange * Random.Range(0.35f, 1f));
				emit.velocity = new Vector3(Random.Range(-0.8f, 0.8f), Random.Range(0.4f, 1.6f), 0f);
				_emberParticles.Emit(emit, 1);
			}
		}

		private void FireSpread(WeaponMode mode)
		{
			Vector2 origin = transform.position;

			// Hitscan: each pellet is an angled cone test of near-zero width. Cheap, and it means
			// the scatter gun and the flamethrower share one damage path.
			for (int i = 0; i < mode.PelletCount; i++)
			{
				float t = mode.PelletCount == 1 ? 0.5f : i / (float)(mode.PelletCount - 1);
				float angle = Mathf.Lerp(-mode.HalfAngle, mode.HalfAngle, t);
				Vector2 direction = Rotate(AimDirection, angle);
				DamageFirstPlayerAlongRay(origin, direction, mode);
			}

			_coneVisibleUntil = Time.time + 0.08f;

			EmitScatterSparks(origin, mode);
			SpawnMuzzleFlash(origin, mode, 1.35f);
			SlicklineAudio.PlayVaried(mode.PullDistance > 0f ? "shot_harpoon" : "shot_scatter", 0.7f);
			ArenaCamera.Shake(0.32f, 0.22f);
		}

		/// <summary>Fast, pale muzzle sparks tracing the pellet fan. Reuses the ember system.</summary>
		private void EmitScatterSparks(Vector2 origin, WeaponMode mode)
		{
			if (_emberParticles == null)
			{
				return;
			}

			ParticleSystem.EmitParams emit = new ParticleSystem.EmitParams();
			for (int i = 0; i < 10; i++)
			{
				Vector2 direction = Rotate(AimDirection, Random.Range(-mode.HalfAngle, mode.HalfAngle));
				emit.position = origin + AimDirection * 0.5f;
				emit.velocity = direction * Random.Range(7f, 14f);
				emit.startLifetime = Random.Range(0.08f, 0.2f);
				emit.startColor = new Color(1f, 0.95f, 0.7f, 1f);
				_emberParticles.Emit(emit, 1);
			}
		}

		/// <summary>
		/// A single expanding ring at the nozzle. Throttled by the weapon's own fire rate, so the
		/// flamethrower gets a steady flicker and the scatter gun gets one hard pop.
		/// </summary>
		private void SpawnMuzzleFlash(Vector2 origin, WeaponMode mode, float scale)
		{
			Vector2 nozzle = origin + AimDirection * 0.6f;
			Color color = mode.Color;
			color.a = 0.75f;
			EffectRing.Spawn(nozzle, 0.15f * scale, 0.75f * scale, 0.16f, color, 1f, 7);
		}

		#endregion

		#region Damage

		/// <summary>
		/// Damage multiplier for a hit at `distance`. Full up to FullDamageRange01 of the range,
		/// then linearly down to DamageAtMaximumRange at the tip. Both weapons use it, so "get
		/// close" is the rule rather than a flamethrower special case.
		/// </summary>
		private static float FalloffMultiplier(WeaponMode mode, float distance)
		{
			float full = mode.Range * mode.FullDamageRange01;
			if (distance <= full)
			{
				return 1f;
			}

			float span = Mathf.Max(0.01f, mode.Range - full);
			return Mathf.Lerp(1f, mode.DamageAtMaximumRange, Mathf.Clamp01((distance - full) / span));
		}

		private void DamagePlayersInCone(Vector2 origin, WeaponMode mode)
		{
			RoundManager round = RoundManager.Instance;
			if (round == null)
			{
				return;
			}

			float range = mode.Range;
			float rangeSquared = range * range;
			float cosHalfAngle = Mathf.Cos(mode.HalfAngle * Mathf.Deg2Rad);

			for (int i = 0; i < round.PlayerCount; i++)
			{
				SlicklinePlayer target = round.GetPlayer(i);
				if (!IsHostileAndAlive(target))
				{
					continue;
				}

				Vector2 toTarget = target.Position - origin;
				float distanceSquared = toTarget.sqrMagnitude;
				if (distanceSquared > rangeSquared || distanceSquared < 0.0001f)
				{
					continue;
				}
				if (Vector2.Dot(toTarget / Mathf.Sqrt(distanceSquared), AimDirection) < cosHalfAngle)
				{
					continue;
				}
				if (IsBlocked(origin, target.Position))
				{
					continue;
				}

				float damage = mode.Damage * FalloffMultiplier(mode, Mathf.Sqrt(distanceSquared));
				target.Health.Damage(damage, gameObject, 0.05f, 0f, toTarget.normalized);
			}
		}

		private void DamageFirstPlayerAlongRay(Vector2 origin, Vector2 direction, WeaponMode mode)
		{
			float range = mode.Range;

			RoundManager round = RoundManager.Instance;
			if (round == null)
			{
				return;
			}

			// The shot stops at the first wall. Damage always respected walls (the per-target
			// IsBlocked check); the impact scrub did not, so a harpoon fired into a wall used to
			// clean a patch of oil on the far side of it.
			RaycastHit2D wall = Physics2D.Raycast(origin, direction, range, BlockingLayers);
			if (wall.collider != null)
			{
				range = wall.distance;
			}

			SlicklinePlayer closest = null;
			float closestDistance = float.MaxValue;

			for (int i = 0; i < round.PlayerCount; i++)
			{
				SlicklinePlayer target = round.GetPlayer(i);
				if (!IsHostileAndAlive(target))
				{
					continue;
				}

				Vector2 toTarget = target.Position - origin;
				float along = Vector2.Dot(toTarget, direction);
				if (along <= 0f || along > range)
				{
					continue;
				}

				// Perpendicular distance from the pellet line; 0.6 is roughly a character radius.
				float perpendicular = Mathf.Abs(toTarget.x * direction.y - toTarget.y * direction.x);
				if (perpendicular > 0.6f)
				{
					continue;
				}

				if (along < closestDistance && !IsBlocked(origin, target.Position))
				{
					closest = target;
					closestDistance = along;
				}
			}

			// Where the shot ends: on whatever it hit, or at the wall, or at the end of its reach.
			// Oil is scrubbed there either way, so a missed harpoon still clears a patch of ground
			// and a hit clears the ground out from under the Slick.
			float impactDistance = closest != null ? closestDistance : range;

			// The tracer is the weapon's whole visual: a harpoon bolt is a heavy line that hangs in
			// the air for a beat, a scatter pellet a hair-thin streak gone in a frame or two.
			bool isHarpoon = mode.PullDistance > 0f;
			Color tracerColor = mode.Color;
			tracerColor.a = isHarpoon ? 0.95f : 0.55f;
			EffectLine.Spawn(origin + direction * 0.5f, origin + direction * impactDistance,
				isHarpoon ? 0.12f : 0.05f, isHarpoon ? 0.3f : 0.09f, tracerColor);

			if (closest != null)
			{
				float damage = mode.Damage * FalloffMultiplier(mode, closestDistance);
				closest.Health.Damage(damage, gameObject, 0.05f, 0f, direction);
				// Several pellets landing on one frame extend a single freeze, never stack one.
				// The harpoon hits harder, so it earns a longer beat.
				HitStop.Do(mode.PullDistance > 0f ? 0.06f : 0.035f);

				// The harpoon's whole identity: drag the Slick back towards the Hunter, out of the
				// oil it hides and heals in. Toward the shooter, so it undoes the Slick's spacing
				// rather than adding to it the way every other knockback in this game does.
				if (mode.PullDistance > 0f)
				{
					HarpoonPull.Apply(closest, -direction, mode.PullDistance, mode.PullDuration,
						BlockingLayers);
				}
			}

			if (mode.ImpactBurnRadius > 0f && OilField.Instance != null)
			{
				OilCellsBurned += OilField.Instance.RemoveOil(
					origin + direction * impactDistance, mode.ImpactBurnRadius);
			}
		}

		private bool IsHostileAndAlive(SlicklinePlayer target)
		{
			return target != null
			       && target.IsAlive
			       && target.Role != PlayerRole.Hunter
			       && target.Health != null;
		}

		private bool IsBlocked(Vector2 from, Vector2 to)
		{
			Vector2 delta = to - from;
			return Physics2D.Raycast(from, delta.normalized, delta.magnitude, BlockingLayers).collider != null;
		}

		private static Vector2 Rotate(Vector2 vector, float degrees)
		{
			float radians = degrees * Mathf.Deg2Rad;
			float sin = Mathf.Sin(radians);
			float cos = Mathf.Cos(radians);
			return new Vector2(vector.x * cos - vector.y * sin, vector.x * sin + vector.y * cos);
		}

		#endregion

		#region Ammo & mode

		/// <summary>Called by the ammo truck. Refills every weapon the Hunter carries.</summary>
		public void RefillAllAmmo()
		{
			EnsureEquipped();
			for (int i = 0; i < _equipped.Count; i++)
			{
				WeaponMode mode = Modes[_equipped[i]];
				mode.CurrentAmmo = mode.AmmoCapacity;
			}
			UpdateState();
		}

		public bool NeedsAmmo()
		{
			EnsureEquipped();
			for (int i = 0; i < _equipped.Count; i++)
			{
				WeaponMode mode = Modes[_equipped[i]];
				if (mode.CurrentAmmo < mode.AmmoCapacity)
				{
					return true;
				}
			}
			return false;
		}

		public void SwitchWeapon()
		{
			EnsureEquipped();
			if (_equipped.Count <= 1)
			{
				// Nothing to switch to. Silent rather than a buzz: a Hunter who chose one weapon
				// already knows, and the HUD stops offering Tab in that case.
				return;
			}

			_modeIndex = (_modeIndex + 1) % _equipped.Count;
			_triggerHeldSinceLastShot = true; // don't let the switch press also fire
			UpdateState();
		}

		/// <summary>
		/// Sets which catalogue entries the Hunter carries, in order. Called once by the loadout
		/// screen before the round starts. Duplicates and out-of-range indices are dropped, and an
		/// empty result falls back to the first weapon - a Hunter with no weapon at all is never a
		/// state the game should be able to reach through a menu.
		/// </summary>
		public void EquipOnly(IList<int> catalogueIndices)
		{
			_equipped.Clear();

			if (catalogueIndices != null)
			{
				for (int i = 0; i < catalogueIndices.Count; i++)
				{
					int index = catalogueIndices[i];
					if (index >= 0 && index < Modes.Length && !_equipped.Contains(index))
					{
						_equipped.Add(index);
					}
				}
			}

			if (_equipped.Count == 0 && Modes.Length > 0)
			{
				_equipped.Add(0);
			}

			// A fresh kit comes out of the armoury full, whatever the previous weapon had left.
			for (int i = 0; i < _equipped.Count; i++)
			{
				WeaponMode mode = Modes[_equipped[i]];
				mode.CurrentAmmo = mode.AmmoCapacity;
			}

			_modeIndex = 0;
			UpdateState();
		}

		private void EnsureEquipped()
		{
			if (_equipped.Count > 0)
			{
				return;
			}

			for (int i = 0; i < Modes.Length; i++)
			{
				_equipped.Add(i);
			}
		}

		/// <summary>Catalogue index for a carry slot, clamped so a shrinking kit can't index past its end.</summary>
		private int EquippedIndexAt(int slot)
		{
			EnsureEquipped();
			return _equipped[Mathf.Clamp(slot, 0, _equipped.Count - 1)];
		}

		private void UpdateState()
		{
			State = CurrentMode.CurrentAmmo > 0 ? WeaponState.Idle : WeaponState.Empty;
		}

		#endregion
	}
}
