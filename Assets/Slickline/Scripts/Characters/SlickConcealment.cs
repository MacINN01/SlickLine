using UnityEngine;

namespace Slickline
{
	/// <summary>
	/// The Slick fades into its own oil.
	///
	/// `DESIGN.md`: "In oil the Slick can hide, heal, and kill more effectively." Hiding is the half
	/// that gives the Hunter's Motion Sensor a job — before this, the sensor revealed a Slick that
	/// was never hidden in the first place, which made the gadget slot on the loadout screen a
	/// choice between a trap and a shrug.
	///
	/// Deliberately a separate component rather than more of `SlickOil`. Two reasons. It has to run
	/// in `LateUpdate` (see below), and it is the kind of thing worth being able to switch off in
	/// one place while tuning the oil economy, which is what `SlickOil` is actually about.
	///
	/// **Why LateUpdate, and why alpha only.** Two other systems already write these renderers'
	/// colours every frame: `SlowEffect` tints the model toward blue while slowed, and
	/// `SlicklinePlayer` flashes the role disc white on a hit. If this component wrote a colour it
	/// would fight both, and whichever ran last would win at random. Instead it runs after them and
	/// scales only the alpha of whatever colour they left behind, so a Slick that is slowed, hit and
	/// submerged shows all three at once.
	/// </summary>
	public class SlickConcealment : MonoBehaviour
	{
		[Header("Concealment")]
		[Tooltip("How hidden the Slick gets while submerged. 0 is invisible; a little above that keeps a smear on the oil, which is fairer than a Slick that is genuinely not on screen.")]
		[Range(0f, 1f)] public float HiddenAlpha = 0.06f;

		[Tooltip("Seconds to fade down once the Slick is on oil. Slow enough that crossing a puddle mid-chase does not blink the Slick out of the Hunter's tracking.")]
		public float FadeInDuration = 0.7f;

		[Tooltip("Seconds to fade back up on leaving oil. Fast, because reappearing late reads as a bug.")]
		public float FadeOutDuration = 0.15f;

		[Header("Reveals")]
		[Tooltip("Seconds the Slick is forced visible after using an ability. Attacking from total concealment with no tell is not a fight, it's an ambush the Hunter cannot learn from.")]
		public float RevealAfterAbility = 1.1f;

		/// <summary>0 = fully visible, 1 = as hidden as HiddenAlpha allows. Read by the self-test.</summary>
		public float Concealment01 { get; private set; }

		/// <summary>The alpha actually being applied. The self-test asserts on this.</summary>
		public float CurrentAlpha { get; private set; } = 1f;

		/// <summary>True while something is holding the Slick visible in spite of the oil.</summary>
		public bool IsRevealed => Time.time < _revealedUntil;

		private SlickOil _oil;
		private SpriteRenderer[] _renderers;
		private float[] _baseAlpha;
		private float _revealedUntil;

		private void Awake()
		{
			_oil = GetComponent<SlickOil>();
			// Every renderer under the character: the model sprite and the role disc. Collected once
			// rather than found by name, so adding a hat to the Slick later doesn't leave it floating
			// in mid-air over a hidden body.
			_renderers = GetComponentsInChildren<SpriteRenderer>(true);

			// Each renderer's own opacity, captured before anything fades it. Concealment is applied
			// as a *fraction of this* every frame rather than multiplied into the current colour:
			// the other systems only write their colours when something changes, not every frame, so
			// a running multiply would compound and quietly fade the Slick to nothing over a second.
			_baseAlpha = new float[_renderers.Length];
			for (int i = 0; i < _renderers.Length; i++)
			{
				_baseAlpha[i] = _renderers[i] != null ? _renderers[i].color.a : 1f;
			}
		}

		/// <summary>
		/// Forces the Slick visible for a while. Called by the Motion Sensor — which is the entire
		/// point of the sensor — and by the Slick's own abilities, so an attack costs it cover.
		/// </summary>
		public void Reveal(float duration)
		{
			_revealedUntil = Mathf.Max(_revealedUntil, Time.time + duration);
		}

		/// <summary>
		/// The cost of attacking from cover. Called for every ability the Slick uses, so a Burst or
		/// a Charge out of a hidden position gives the Hunter a moment to see what hit it.
		/// </summary>
		public void RevealForAbility()
		{
			Reveal(RevealAfterAbility);
		}

		private void LateUpdate()
		{
			// Swim mode rather than raw oil contact, so hiding, healing and Pull all share one
			// definition of "submerged". The swim delay replaces most of what FadeInDuration was
			// doing alone: crossing a puddle mid-chase still does not blink the Slick out.
			bool submerged = _oil != null && _oil.IsSwimming && !IsRevealed;

			float target = submerged ? 1f : 0f;
			float duration = submerged ? FadeInDuration : FadeOutDuration;
			Concealment01 = duration <= 0f
				? target
				: Mathf.MoveTowards(Concealment01, target, Time.deltaTime / duration);

			CurrentAlpha = Mathf.Lerp(1f, HiddenAlpha, Concealment01);

			if (_renderers == null)
			{
				return;
			}

			for (int i = 0; i < _renderers.Length; i++)
			{
				SpriteRenderer renderer = _renderers[i];
				if (renderer == null)
				{
					continue;
				}

				// Hue is left exactly as the slow tint or the hit flash left it; only opacity is
				// this component's business.
				Color color = renderer.color;
				color.a = _baseAlpha[i] * CurrentAlpha;
				renderer.color = color;
			}
		}
	}
}
