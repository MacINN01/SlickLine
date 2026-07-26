using MoreMountains.TopDownEngine;
using UnityEngine;

namespace Slickline
{
	/// <summary>
	/// A temporary movement slow with a visible tint, sitting on every character from the start so
	/// nothing has to be added at runtime mid-fight.
	///
	/// Uses the engine's ContextSpeedStack rather than MovementSpeedMultiplier, because the Slick's
	/// terrain speed already owns that multiplier - the two channels multiply instead of fighting.
	/// </summary>
	public class SlowEffect : MonoBehaviour
	{
		[Tooltip("Colour the character's sprite is tinted towards while slowed, so the effect is visible.")]
		public Color SlowTint = new Color(0.45f, 0.7f, 1f);

		[Tooltip("How strongly to blend towards the tint colour.")]
		[Range(0f, 1f)] public float TintStrength = 0.75f;

		public bool IsSlowed { get; private set; }
		public float SecondsRemaining { get; private set; }

		private CharacterMovement _movement;
		private SpriteRenderer _renderer;
		private Color _baseColor = Color.white;
		private bool _multiplierPushed;

		private void Awake()
		{
			Character character = GetComponent<Character>();
			_movement = character != null ? character.FindAbility<CharacterMovement>() : null;
			_renderer = GetComponentInChildren<SpriteRenderer>();
			if (_renderer != null)
			{
				_baseColor = _renderer.color;
			}
		}

		/// <summary>Applies (or refreshes) a slow. Re-applying never stacks the multiplier.</summary>
		public void ApplySlow(float multiplier, float duration)
		{
			if (_movement == null)
			{
				return;
			}

			SecondsRemaining = Mathf.Max(SecondsRemaining, duration);

			if (!_multiplierPushed)
			{
				_movement.SetContextSpeedMultiplier(multiplier);
				_multiplierPushed = true;
			}

			IsSlowed = true;
			ApplyTint();
		}

		private void Update()
		{
			if (!IsSlowed)
			{
				return;
			}

			SecondsRemaining -= Time.deltaTime;
			if (SecondsRemaining <= 0f)
			{
				Clear();
			}
		}

		public void Clear()
		{
			if (_multiplierPushed && _movement != null)
			{
				_movement.ResetContextSpeedMultiplier();
				_multiplierPushed = false;
			}

			IsSlowed = false;
			SecondsRemaining = 0f;
			ApplyTint();
		}

		private void ApplyTint()
		{
			if (_renderer == null)
			{
				return;
			}

			_renderer.color = IsSlowed
				? Color.Lerp(_baseColor, SlowTint, TintStrength)
				: _baseColor;
		}
	}
}
