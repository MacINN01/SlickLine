using UnityEngine;

namespace Slickline
{
	/// <summary>
	/// The Harpoon's yank: drags whatever it hit a fixed distance towards the shooter.
	///
	/// A distance, not a force. The first version pushed with `TopDownController.Impact` and moved
	/// the Slick five centimetres — the impulse decays within a few frames and the character's own
	/// deceleration eats what's left, which on dry ground is nearly all of it. "Pulls the Slick out
	/// of its oil" is a promise about where the Slick ends up, so the ability states the distance
	/// and delivers it.
	///
	/// Moved on the physics clock, writing `Rigidbody2D.position`, for the same reason the Dragline's
	/// tether has to: `TopDownController2D.FixedUpdate` recomputes its move from the rigidbody every
	/// step and calls `MovePosition` itself, so anything queued from `Update` is simply overwritten.
	///
	/// Unlike the tether, this one travels a long way, so it cannot ignore walls — the destination is
	/// raycast first and clipped short of anything solid. Without that, a harpoon fired across a
	/// corridor would post the Slick straight through it.
	/// </summary>
	public class HarpoonPull : MonoBehaviour
	{
		private Rigidbody2D _body;
		private Vector2 _from;
		private Vector2 _to;
		private float _elapsed;
		private float _duration;

		/// <summary>Distance this pull will actually cover, after wall clipping. Read by the self-test.</summary>
		public float PlannedDistance { get; private set; }

		public static HarpoonPull Apply(SlicklinePlayer target, Vector2 direction, float distance,
			float duration, LayerMask blockingLayers)
		{
			if (target == null || distance <= 0f)
			{
				return null;
			}

			Vector2 from = target.Position;
			float travel = distance;

			// Stop short of a wall rather than through it. The 0.5 leaves roughly a character
			// radius of clearance so the Slick lands beside the wall, not embedded in it.
			RaycastHit2D hit = Physics2D.Raycast(from, direction, distance, blockingLayers);
			if (hit.collider != null)
			{
				travel = Mathf.Max(0f, hit.distance - 0.5f);
			}

			HarpoonPull pull = target.GetComponent<HarpoonPull>();
			if (pull == null)
			{
				pull = target.gameObject.AddComponent<HarpoonPull>();
			}

			// A Slick being dragged is not driving, so it lays no trail on the way. Otherwise the
			// pull hauls the puddle along with it and lands the Slick right back in oil, which is
			// the opposite of what the weapon is for.
			// It also has to stay suppressed for a beat *after* the pull ends. The yank moves the
			// rigidbody directly, so the controller derives a large speed from the position delta -
			// and that reading outlives the pull by a few frames. Cutting the suppression at the
			// end of the travel let the Slick stamp oil onto its landing spot the moment it
			// resumed, and the self-test still read "in oil True -> True": pulled out of the
			// puddle, and instantly standing in a new one.
			SlickOil oil = target.GetComponent<SlickOil>();
			if (oil != null)
			{
				oil.SuppressDepositUntil = Time.time + duration + 0.6f;
			}

			pull._body = target.GetComponent<Rigidbody2D>();
			pull._from = from;
			pull._to = from + direction.normalized * travel;
			pull._elapsed = 0f;
			pull._duration = Mathf.Max(0.02f, duration);
			pull.PlannedDistance = travel;

			return pull;
		}

		private void FixedUpdate()
		{
			_elapsed += Time.fixedDeltaTime;
			float t = Mathf.Clamp01(_elapsed / _duration);

			// Eased out: fast off the mark and settling at the end, so it reads as being hauled in
			// rather than sliding on a rail.
			Vector2 next = Vector2.Lerp(_from, _to, 1f - (1f - t) * (1f - t));

			if (_body != null)
			{
				_body.position = next;
			}
			else
			{
				transform.position = new Vector3(next.x, next.y, transform.position.z);
			}

			if (t >= 1f)
			{
				Destroy(this);
			}
		}
	}
}
