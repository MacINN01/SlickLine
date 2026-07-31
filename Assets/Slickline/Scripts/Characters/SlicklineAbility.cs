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

		/// <summary>Seconds left before the ability is usable. 0 when ready.</summary>
		public float CooldownRemaining { get; protected set; }

		/// <summary>0 while cooling down, 1 when ready. Drives the HUD radial fill.</summary>
		public float CooldownProgress => Cooldown <= 0f ? 1f : 1f - Mathf.Clamp01(CooldownRemaining / Cooldown);

		/// <summary>-1 when the ability has unlimited uses.</summary>
		public int ChargesRemaining { get; protected set; } = -1;

		public bool IsReady => CooldownRemaining <= 0f && ChargesRemaining != 0 && AbilityAuthorized;

		/// <summary>
		/// Time.time of the last activation, -1 if the ability has never fired. The HUD uses it to
		/// pop the chip on use; nothing about the ability itself depends on it.
		/// </summary>
		public float LastUsedTime { get; protected set; } = -1f;

		/// <summary>
		/// Time.time at which the cooldown last ran out, -1 if it never has. Lets the HUD flash the
		/// chip when an ability comes back up without having to diff the state itself.
		/// </summary>
		public float ReadySince { get; protected set; } = -1f;

		protected SlicklinePlayer _player;

		protected override void Initialization()
		{
			base.Initialization();
			_player = GetComponent<SlicklinePlayer>();
			ChargesRemaining = MaximumCharges;
			CooldownRemaining = 0f;
		}

		protected override void HandleInput()
		{
			if (_inputManager == null)
			{
				return;
			}

			if (ButtonWasPressedThisFrame() && IsReady)
			{
				UseAbility();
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
