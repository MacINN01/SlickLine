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
			[Tooltip("Damage per tick (Cone) or per pellet (Spread).")]
			public float Damage = 4.5f;
			[Tooltip("Pellets per shot. Spread only.")]
			public int PelletCount = 5;

			[Header("Ammo")]
			public int AmmoCapacity = 120;
			public int AmmoPerUse = 1;

			[Header("Behaviour")]
			[Tooltip("Cone weapons burn the oil they touch. Spread weapons don't.")]
			public bool BurnsOil = true;
			[Tooltip("Semi-auto weapons need the trigger released between shots.")]
			public bool SemiAuto = false;

			[Header("Look")]
			public Color Color = new Color(1f, 0.55f, 0.15f, 0.55f);

			[HideInInspector] public int CurrentAmmo;
		}

		[Header("Weapons")]
		public WeaponMode[] Modes =
		{
			new WeaponMode
			{
				Name = "FLAMETHROWER", Kind = WeaponKind.Cone,
				Range = 5f, HalfAngle = 22f,
				TimeBetweenUses = 0.1f, Damage = 4.5f,
				AmmoCapacity = 120, AmmoPerUse = 1,
				BurnsOil = true, SemiAuto = false,
				Color = new Color(1f, 0.55f, 0.15f, 0.55f)
			},
			new WeaponMode
			{
				Name = "SCATTER GUN", Kind = WeaponKind.Spread,
				Range = 6.5f, HalfAngle = 13f,
				TimeBetweenUses = 0.35f, Damage = 9f, PelletCount = 5,
				AmmoCapacity = 4, AmmoPerUse = 1,
				BurnsOil = false, SemiAuto = true,
				Color = new Color(1f, 0.9f, 0.5f, 0.5f)
			}
		};

		[Header("Aim")]
		[Tooltip("Player 1 aims with the mouse. Player 2 (and gamepads) aim with the right stick.")]
		public bool UseMouseAim = true;

		[Header("Line of sight")]
		[Tooltip("Layers that block damage. Oil is unaffected by walls - see the known issues note.")]
		public LayerMask BlockingLayers;

		public WeaponState State { get; private set; } = WeaponState.Idle;
		public WeaponMode CurrentMode => Modes[_modeIndex];
		public int CurrentAmmo => CurrentMode.CurrentAmmo;
		public int MaximumAmmo => CurrentMode.AmmoCapacity;
		public Vector2 AimDirection { get; private set; } = Vector2.right;

		private int _modeIndex;
		private float _nextUseTime;
		private bool _triggerHeldSinceLastShot;
		private Camera _camera;
		private Transform _muzzle;
		private SpriteRenderer _coneRenderer;
		private SpriteRenderer _aimRenderer;
		private float _coneVisibleUntil;

		protected override void Initialization()
		{
			base.Initialization();

			_camera = Camera.main;

			for (int i = 0; i < Modes.Length; i++)
			{
				Modes[i].CurrentAmmo = Modes[i].AmmoCapacity;
			}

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

			GameObject marker = new GameObject("AimMarker");
			marker.transform.SetParent(_muzzle, false);
			marker.transform.localPosition = new Vector3(1.1f, 0f, 0f);
			marker.transform.localScale = new Vector3(0.5f, 0.35f, 1f);
			_aimRenderer = marker.AddComponent<SpriteRenderer>();
			_aimRenderer.sprite = SlicklineShapes.Arrow();
			_aimRenderer.color = new Color(1f, 1f, 1f, 0.5f);
			_aimRenderer.sortingOrder = 6;
		}

		private void UpdateVisuals()
		{
			float angle = Mathf.Atan2(AimDirection.y, AimDirection.x) * Mathf.Rad2Deg;
			_muzzle.rotation = Quaternion.Euler(0f, 0f, angle);

			bool showCone = Time.time < _coneVisibleUntil;
			if (_coneRenderer.enabled != showCone)
			{
				_coneRenderer.enabled = showCone;
			}

			if (!showCone)
			{
				return;
			}

			WeaponMode mode = CurrentMode;
			// The cone sprite is 1x1 with its pivot on the tip, so scaling by (range, width)
			// makes it match the angles the damage code actually uses.
			float width = 2f * mode.Range * Mathf.Tan(mode.HalfAngle * Mathf.Deg2Rad);
			_coneRenderer.transform.localScale = new Vector3(mode.Range, width, 1f);

			Color color = mode.Color;
			// Cheap flicker so a continuous beam doesn't look like a static triangle.
			color.a *= Random.Range(0.75f, 1f);
			_coneRenderer.color = color;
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
					Vector3 world = _camera.ScreenToWorldPoint(_inputManager.MousePosition);
					Vector2 toMouse = (Vector2)world - (Vector2)transform.position;
					if (toMouse.sqrMagnitude > 0.01f)
					{
						AimDirection = toMouse.normalized;
					}
					return;
				}
			}

			if (_inputManager.SecondaryMovement.sqrMagnitude > 0.05f)
			{
				AimDirection = _inputManager.SecondaryMovement.normalized;
			}
			else if (_inputManager.LastNonNullPrimaryMovement.sqrMagnitude > 0.05f)
			{
				// No aim stick input: point where the player is walking.
				AimDirection = _inputManager.LastNonNullPrimaryMovement.normalized;
			}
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

			if (mode.BurnsOil && OilField.Instance != null)
			{
				OilField.Instance.RemoveOilInCone(origin, AimDirection, mode.Range, mode.HalfAngle);
			}

			DamagePlayersInCone(origin, mode.Range, mode.HalfAngle, mode.Damage);
			_coneVisibleUntil = Time.time + mode.TimeBetweenUses * 1.6f;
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
				DamageFirstPlayerAlongRay(origin, direction, mode.Range, mode.Damage);
			}

			_coneVisibleUntil = Time.time + 0.08f;
		}

		#endregion

		#region Damage

		private void DamagePlayersInCone(Vector2 origin, float range, float halfAngle, float damage)
		{
			RoundManager round = RoundManager.Instance;
			if (round == null)
			{
				return;
			}

			float rangeSquared = range * range;
			float cosHalfAngle = Mathf.Cos(halfAngle * Mathf.Deg2Rad);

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

				target.Health.Damage(damage, gameObject, 0.05f, 0f, toTarget.normalized);
			}
		}

		private void DamageFirstPlayerAlongRay(Vector2 origin, Vector2 direction, float range, float damage)
		{
			RoundManager round = RoundManager.Instance;
			if (round == null)
			{
				return;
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

			closest?.Health.Damage(damage, gameObject, 0.05f, 0f, direction);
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
			for (int i = 0; i < Modes.Length; i++)
			{
				Modes[i].CurrentAmmo = Modes[i].AmmoCapacity;
			}
			UpdateState();
		}

		public bool NeedsAmmo()
		{
			for (int i = 0; i < Modes.Length; i++)
			{
				if (Modes[i].CurrentAmmo < Modes[i].AmmoCapacity)
				{
					return true;
				}
			}
			return false;
		}

		public void SwitchWeapon()
		{
			_modeIndex = (_modeIndex + 1) % Modes.Length;
			_triggerHeldSinceLastShot = true; // don't let the switch press also fire
			UpdateState();
		}

		private void UpdateState()
		{
			State = CurrentMode.CurrentAmmo > 0 ? WeaponState.Idle : WeaponState.Empty;
		}

		#endregion
	}
}
