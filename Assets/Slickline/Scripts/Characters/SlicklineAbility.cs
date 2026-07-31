using MoreMountains.TopDownEngine;
using MoreMountains.Tools;
using UnityEngine;

namespace Slickline
{
	/// <summary>Which engine button fires an ability. Keeps bindings out of the ability code.</summary>
	public enum AbilityButton
	{
		Dash,
		SecondaryShoot,
		Interact,
		Reload,
		SwitchWeapon
	}

	/// <summary>
	/// Base class for the four role abilities (Burst, Charge, Motion Sensor, and the weapon).
	/// Extends the engine's CharacterAbility so abilities are found, initialised, input-routed and
	/// frozen by the Character exactly like the built-in ones - no parallel update loop.
	///
	/// Adds the two things the brief asks for and CharacterAbility doesn't provide:
	/// a cooldown timer and a charge count, both exposed read-only so the HUD can draw them
	/// without knowing what any specific ability does.
	/// </summary>
	public abstract class SlicklineAbility : CharacterAbility
	{
		[Header("Slickline ability")]
		[Tooltip("Short name shown on the HUD.")]
		public string AbilityLabel = "Ability";

		[Tooltip("Key hint shown on the HUD, e.g. 'Q' or 'RShift'.")]
		public string InputHint = "";

		[Tooltip("Which engine button triggers this ability.")]
		public AbilityButton Button = AbilityButton.Dash;

		[Tooltip("Seconds before the ability can be used again. 0 = no cooldown.")]
		public float Cooldown = 6f;

		[Tooltip("Uses per round. -1 = unlimited.")]
		public int MaximumCharges = -1;

		[Tooltip("A press this many seconds before the ability is ready still fires the moment it is, instead of being swallowed. 0 disables the buffer.")]
		public float InputBufferSeconds = 0.25f;

		/// <summary>Seconds left before the ability is usable. 0 when ready.</summary>
		public float CooldownRemaining { get; protected set; }

		/// <summary>0 while cooling down, 1 when ready. Drives the HUD radial fill.</summary>
		public float CooldownProgress => Cooldown <= 0f ? 1f : 1f - Mathf.Clamp01(CooldownRemaining / Cooldown);

		/// <summary>-1 when the ability has unlimited uses.</summary>
		public int ChargesRemaining { get; protected set; } = -1;

		/// <summary>
		/// Virtual so an ability can add its own gate on top of charges and cooldown - the Oil Burner
		/// refuses while it already has its maximum lit, and both the input path and the HUD ask this
		/// one question, so they cannot disagree about it.
		/// </summary>
		public virtual bool IsReady => CooldownRemaining <= 0f && ChargesRemaining != 0 && AbilityAuthorized;

		/// <summary>True when the ability has a charge limit and is not holding a full set.</summary>
		public bool NeedsCharges => MaximumCharges > 0 && ChargesRemaining < MaximumCharges;

		/// <summary>
		/// Time.time of the last activation, -1 if the ability has never fired. Feedback-only: the
		/// HUD pops the cell on use, and nothing about the ability itself depends on it.
		/// </summary>
		public float LastUsedTime { get; protected set; } = -1f;

		/// <summary>
		/// Time.time at which the cooldown last ran out, -1 if it never has. Lets the HUD flash a
		/// cell when its ability comes back up without having to diff the state itself.
		/// </summary>
		public float ReadySince { get; protected set; } = -1f;

		/// <summary>
		/// Whether the resupply truck will hand this ability's charges back. Opt-in, and false by default,
		/// because the truck asks the question generically: it looks for any enabled ability that is short
		/// of charges rather than naming gadget types, and without a flag that sweep would quietly have
		/// started restocking the Motion Sensor too - effectively unlimited pings for the price of a walk,
		/// which is a balance change nobody asked for.
		///
		/// The placeables opt in because their real cost is the deployed cap and the lifetime, neither of
		/// which the truck can shorten.
		/// </summary>
		public virtual bool RestockableAtTruck => false;

		/// <summary>
		/// Hands charges back. The resupply truck's side of the Oil Burner's carry limit: ChargesRemaining
		/// is protected because nothing outside an ability should be spending charges, but something
		/// outside one does have to be able to *refill* them.
		///
		/// Returns false when there was nothing to give, so a caller can treat a full Hunter as "no
		/// resupply needed" without asking twice.
		/// </summary>
		public bool RestockCharges(int amount)
		{
			if (amount <= 0 || !NeedsCharges)
			{
				return false;
			}

			ChargesRemaining = Mathf.Min(MaximumCharges, ChargesRemaining + amount);
			return true;
		}

		protected SlicklinePlayer _player;

		/// <summary>Time.time until which a press made while not ready is still honoured. 0 = none.</summary>
		private float _bufferedPressExpires;

		protected override void Initialization()
		{
			base.Initialization();
			_player = GetComponent<SlicklinePlayer>();
			ChargesRemaining = MaximumCharges;
			CooldownRemaining = 0f;
			_bufferedPressExpires = 0f;
		}

		protected override void HandleInput()
		{
			if (_inputManager == null)
			{
				return;
			}

			if (!ButtonWasPressedThisFrame())
			{
				return;
			}

			if (IsReady)
			{
				_bufferedPressExpires = 0f;
				UseAbility();
			}
			else if (InputBufferSeconds > 0f)
			{
				// A press on the tail of a cooldown is intent, not noise. Remember it briefly and
				// fire in ProcessAbility the frame the ability comes ready, so mashing the key half
				// a beat early does what the player meant instead of eating the input.
				_bufferedPressExpires = Time.time + InputBufferSeconds;
			}
		}

		public override void ProcessAbility()
		{
			base.ProcessAbility();

			if (CooldownRemaining > 0f)
			{
				CooldownRemaining = Mathf.Max(0f, CooldownRemaining - Time.deltaTime);
				if (CooldownRemaining <= 0f)
				{
					ReadySince = Time.time;
				}
			}

			if (_bufferedPressExpires > 0f)
			{
				if (Time.time > _bufferedPressExpires)
				{
					_bufferedPressExpires = 0f;
				}
				else if (IsReady)
				{
					_bufferedPressExpires = 0f;
					UseAbility();
				}
			}
		}

		/// <summary>
		/// Spends a charge, starts the cooldown, and runs the ability. Public so the round
		/// manager or a debug key can trigger an ability without faking input.
		/// </summary>
		public virtual void UseAbility()
		{
			if (ChargesRemaining > 0)
			{
				ChargesRemaining--;
			}

			CooldownRemaining = Cooldown;
			LastUsedTime = Time.time;

			// Using anything gives away a hidden Slick. Lives here rather than in Burst and Charge
			// separately so a future Slick ability cannot forget to pay the same price. A no-op on
			// the Hunter, which has nothing to hide.
			GetComponent<SlickConcealment>()?.RevealForAbility();

			// The Slick's two ability sounds live on the shared path for the same reason the
			// reveal does. Hunter gadgets play their own - each one sounds like what it does.
			if (this is SlickBurst)
			{
				SlicklineAudio.Play("burst", 0.8f);
			}
			else if (this is SlickCharge)
			{
				SlicklineAudio.Play("charge", 0.8f);
			}

			OnAbilityUsed();
		}

		/// <summary>The actual effect. Runs once per activation.</summary>
		protected abstract void OnAbilityUsed();

		protected virtual bool ButtonWasPressedThisFrame()
		{
			MMInput.IMButton button = ResolveButton();
			return button != null && button.State.CurrentState == MMInput.ButtonStates.ButtonDown;
		}

		protected virtual MMInput.IMButton ResolveButton()
		{
			switch (Button)
			{
				case AbilityButton.Dash: return _inputManager.DashButton;
				case AbilityButton.SecondaryShoot: return _inputManager.SecondaryShootButton;
				case AbilityButton.Interact: return _inputManager.InteractButton;
				case AbilityButton.Reload: return _inputManager.ReloadButton;
				case AbilityButton.SwitchWeapon: return _inputManager.SwitchWeaponButton;
				default: return null;
			}
		}
	}
}
