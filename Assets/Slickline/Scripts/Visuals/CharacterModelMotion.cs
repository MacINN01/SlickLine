using MoreMountains.TopDownEngine;
using UnityEngine;

namespace Slickline
{
	/// <summary>
	/// The two cheapest pieces of character life there are: the model flips to face where the
	/// character is going (or aiming, for the Hunter), and it idles with a slow vertical
	/// squash-and-stretch so it breathes instead of standing like a cardboard cutout. The Slick's
	/// wobble is bigger and faster - it is a heap of liquid, and the wobble is what sells that.
	///
	/// Flip and bob write different axes of the same localScale (X sign, Y magnitude), so the two
	/// never fight. Runs in LateUpdate to land after the engine's own model handling.
	/// </summary>
	public class CharacterModelMotion : MonoBehaviour
	{
		[Tooltip("Squash amplitude as a fraction of the base scale. 0.02 is a breath, 0.06 is a jiggle.")]
		public float BobAmplitude = 0.02f;

		[Tooltip("Bob cycles per second.")]
		public float BobFrequency = 1.6f;

		[Tooltip("Extra squash added at full speed, so running looks like effort.")]
		public float RunSquash = 0.03f;

		private Transform _model;
		private Vector3 _baseScale;
		private TopDownController _controller;
		private HunterWeapon _weapon;
		private float _facing = 1f;
		private float _phase;

		private void Start()
		{
			// Same lookup the rest of the project uses; a missing model just disables the effect.
			Transform upright = transform.Find("Upright");
			_model = upright != null ? upright.Find("Model") : transform.Find("Model");
			if (_model == null)
			{
				enabled = false;
				return;
			}

			_baseScale = _model.localScale;
			_controller = GetComponent<TopDownController>();
			_weapon = GetComponent<HunterWeapon>();

			// Desynchronise the two characters' breathing.
			_phase = Random.Range(0f, Mathf.PI * 2f);
		}

		private void LateUpdate()
		{
			float speed01 = 0f;
			float horizontal = 0f;

			if (_controller != null)
			{
				Vector3 velocity = _controller.Speed;
				speed01 = Mathf.Clamp01(new Vector2(velocity.x, velocity.y).magnitude / 6f);
				horizontal = velocity.x;
			}

			// The Hunter faces its weapon, whatever its feet are doing; everyone else faces travel.
			if (_weapon != null)
			{
				horizontal = _weapon.AimDirection.x;
			}

			if (Mathf.Abs(horizontal) > 0.15f)
			{
				_facing = Mathf.Sign(horizontal);
			}

			_phase += Time.deltaTime * (BobFrequency + speed01 * BobFrequency) * Mathf.PI * 2f;
			float squash = Mathf.Sin(_phase) * (BobAmplitude + speed01 * RunSquash);

			// Volume-ish conservation: what Y loses, X gains at half rate. Reads as goo on the
			// Slick and as gait on the Hunter.
			_model.localScale = new Vector3(
				_baseScale.x * _facing * (1f + squash * 0.5f),
				_baseScale.y * (1f - squash),
				_baseScale.z);
		}
	}
}
