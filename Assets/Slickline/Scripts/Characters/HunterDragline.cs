using System.Collections.Generic;
using UnityEngine;

namespace Slickline
{
	/// <summary>
	/// Hunter ability - Dragline. Stakes a <see cref="DraglineTrap"/> at the Hunter's feet.
	///
	/// The ability itself is deliberately thin. Everything that makes the trap interesting -
	/// concealment, the tether, the struggle, the ping - lives in the trap, because those rules keep
	/// running long after the Hunter has walked away and has nothing to do with the character that
	/// placed it.
	///
	/// Placed at the feet rather than thrown to the crosshair. A thrown trap would be aimed at where
	/// the Slick is now; a staked one is placed where the Hunter thinks it will come back to, which
	/// is the read the doc's "works like a fishing line" asks for.
	///
	/// Carries the same two-cap system as <see cref="HunterOilBurner"/>, and for the same reasons:
	/// - <see cref="SlicklineAbility.MaximumCharges"/> is how many stakes the Hunter has on them, and
	///   the truck hands them back.
	/// - <see cref="MaximumDeployed"/> is how many lines can be in the ground at once, and nothing
	///   refills that but a trap being broken or triggered. Without it a Hunter could shuttle to the
	///   truck and fence the whole map off.
	/// </summary>
	public class HunterDragline : SlicklineAbility
	{
		[Header("Dragline")]
		[Tooltip("How many traps can be staked at the same time. Restocking at the truck refills what the Hunter carries; it does not raise this.")]
		public int MaximumDeployed = 2;

		[Header("Art")]
		[Tooltip("Floor plate the trap sits in. Assigned by the scene builder from the Deadline pack; null falls back to a generated disc.")]
		public Sprite PlateSprite;

		[Tooltip("The stake itself. Assigned by the scene builder; null falls back to a generated square.")]
		public Sprite StakeSprite;

		/// <summary>Traps this Hunter has in the ground right now.</summary>
		public int DeployedCount
		{
			get
			{
				Prune();
				return _deployed.Count;
			}
		}

		/// <summary>True while any of this Hunter's traps is holding a Slick.</summary>
		public bool IsAnyLeashing
		{
			get
			{
				Prune();
				for (int i = 0; i < _deployed.Count; i++)
				{
					if (_deployed[i].IsLeashing)
					{
						return true;
					}
				}
				return false;
			}
		}

		/// <summary>
		/// The tightest any of this Hunter's lines is being pulled, 0-1. The Hunter's read on a Slick
		/// fighting a line it cannot see, and what the label reports while one is caught.
		/// </summary>
		public float PeakTension01
		{
			get
			{
				Prune();
				float peak = 0f;
				for (int i = 0; i < _deployed.Count; i++)
				{
					if (_deployed[i].Tension01 > peak)
					{
						peak = _deployed[i].Tension01;
					}
				}
				return peak;
			}
		}

		/// <summary>How many of this Hunter's traps have caught a Slick this round. Read by the self-test.</summary>
		public int TrapsTriggered { get; private set; }

		/// <summary>The most recent trap staked, or null once it is gone. Lets the self-test drive the real path.</summary>
		public DraglineTrap LastPlaced { get; private set; }

		/// <summary>
		/// The deployed cap folded into the engine's readiness check, so a Hunter carrying a spare stake
		/// with its maximum already in the ground cannot spend it on nothing - the input is refused and
		/// the HUD greys the chip, the same answer an empty charge count gives.
		/// </summary>
		public override bool IsReady => base.IsReady && DeployedCount < MaximumDeployed;

		/// <inheritdoc/>
		public override bool RestockableAtTruck => true;

		private readonly List<DraglineTrap> _deployed = new List<DraglineTrap>();

		protected override void Initialization()
		{
			base.Initialization();

			AbilityLabel = "DRAGLINE";
			if (string.IsNullOrEmpty(InputHint))
			{
				InputHint = "E";
			}

			// Two carried, two staked. The scene builder sets the same numbers; these are the fallback
			// for a Hunter assembled any other way.
			MaximumCharges = 2;
			ChargesRemaining = 2;
		}

		/// <summary>
		/// The chip is the only thing that still knows where a trap is once oil has swallowed it - the
		/// stake is hidden from the Hunter who placed it just as much as from the Slick, because one
		/// camera cannot show two different worlds. So the label carries the state: how many are set,
		/// and when one is holding something, how hard it is being pulled.
		/// </summary>
		public override void ProcessAbility()
		{
			base.ProcessAbility();

			int set = DeployedCount;
			string wanted;
			if (IsAnyLeashing)
			{
				// A Slick on the line outranks the count. The percentage is the Hunter's only warning
				// that the line is about to part and the window is closing.
				wanted = "DRAGLINE HIT " + Mathf.RoundToInt(PeakTension01 * 100f) + "%";
			}
			else if (set <= 0)
			{
				wanted = "DRAGLINE";
			}
			else
			{
				wanted = "DRAGLINE " + set + "/" + MaximumDeployed + " SET";
			}

			if (AbilityLabel != wanted)
			{
				AbilityLabel = wanted;
			}
		}

		protected override void OnAbilityUsed()
		{
			SlicklineAudio.Play("dragline_set", 0.7f);

			DraglineTrap trap = DraglineTrap.Place(_player, transform.position, PlateSprite, StakeSprite,
				this);
			_deployed.Add(trap);
			LastPlaced = trap;
		}

		/// <summary>
		/// Drops a trap from the deployed list as it is removed. Called by the trap itself - see
		/// DraglineTrap.Release for why this is a push and not a sweep that pulls.
		/// </summary>
		internal void OnTrapRemoved(DraglineTrap trap)
		{
			if (trap == null || !_deployed.Remove(trap))
			{
				return;
			}

			// A trap that had something on the line did its job, whether the Slick tore free or not.
			if (trap.SecondsLeashed > 0f)
			{
				TrapsTriggered++;
			}
		}

		/// <summary>
		/// Drops entries whose trap vanished without reporting in - a scene reload, or anything else that
		/// destroys the object outside Release. Everything expected goes through OnTrapRemoved.
		/// </summary>
		private void Prune()
		{
			for (int i = _deployed.Count - 1; i >= 0; i--)
			{
				if (_deployed[i] == null)
				{
					_deployed.RemoveAt(i);
				}
			}
		}
	}
}
