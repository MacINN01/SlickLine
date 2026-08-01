using UnityEngine;

namespace Slickline
{
	/// <summary>
	/// The Slick's oil camouflage: while on its own slick the sprite and role disc fade toward
	/// the oil colour, so a parked Slick is genuinely hard to pick out of a big slick. Three
	/// things break the camouflage: the Hunter's vision cone getting line of sight (HunterVision),
	/// the Motion Sensor reveal, and taking a hit.
	///
	/// On a shared screen both players see the fade, which is the point - the counterplay is
	/// spatial, not informational. The Hunter turns to look; the Slick stays out of the cone.
	///
	/// Attached at runtime by SlicklinePlayer, like HunterVision, so the saved scene needs no
	/// regeneration.
	/// </summary>
	public class SlickCamouflage : MonoBehaviour
	{
		[Header("Opacity")]
		[Tooltip("Alpha while submerged and out of the Hunter's sight. Not zero: on a shared screen an invisible player is unplayable for both sides.")]
		[Range(0f, 1f)] public float HiddenAlpha = 0.3f;

		[Tooltip("Alpha while submerged but inside the Hunter's vision cone - spotted, mostly visible.")]
		[Range(0f, 1f)] public float SpottedAlpha = 0.85f;

		[Tooltip("How far the sprite tints toward the oil colour at full camouflage.")]
		[Range(0f, 1f)] public float OilTintStrength = 0.55f;

		[Tooltip("Alpha units per second the fade moves at. Slow enough to read as sinking in, fast enough that surfacing isn't laggy.")]
		public float FadeSpeed = 2.5f;

		[Header("Reveals")]
		[Tooltip("Seconds of forced visibility after taking damage, so a landed hit always shows what it hit.")]
		public float RevealAfterHit = 1.2f;

		private SlicklinePlayer _player;
		private SlickOil _oil;
		private SpriteRenderer _model;
		private SpriteRenderer _disc;
		private Color _discBaseColor;
		private HunterVision _hunterVision;
		private HunterMotionSensor _sensor;
		private bool _lookedForHunter;
		private float _alpha = 1f;
		private float _revealedUntil;
		private float _lastHealth;

		private void Awake()
		{
			_player = GetComponent<SlicklinePlayer>();
			_oil = GetComponent<SlickOil>();

			Transform model = transform.Find("Model");
			_model = model != null ? model.GetComponent<SpriteRenderer>() : null;

			Transform disc = transform.Find("Base");
			_disc = disc != null ? disc.GetComponent<SpriteRenderer>() : null;
			if (_disc != null)
			{
				_discBaseColor = _disc.color;
			}
		}

		private void Update()
		{
			FindHunterOnce();
			TrackDamage();

			float target = TargetAlpha();
			_alpha = Mathf.MoveTowards(_alpha, target, FadeSpeed * Time.deltaTime);
			Apply();
		}

		/// <summary>
		/// The Hunter is looked up once through the round manager rather than serialized: this
		/// component is added at runtime and registration order between the two players isn't
		/// guaranteed on the first frame.
		/// </summary>
		private void FindHunterOnce()
		{
			if (_lookedForHunter)
			{
				return;
			}

			RoundManager round = RoundManager.Instance;
			if (round == null || round.PlayerCount == 0)
			{
				return;
			}

			for (int i = 0; i < round.PlayerCount; i++)
			{
				SlicklinePlayer other = round.GetPlayer(i);
				if (other != null && other.Role == PlayerRole.Hunter)
				{
					_hunterVision = other.GetComponent<HunterVision>();
					_sensor = other.GetComponent<HunterMotionSensor>();
					break;
				}
			}
			_lookedForHunter = true;
		}

		private void TrackDamage()
		{
			if (_player == null || _player.Health == null)
			{
				return;
			}

			float current = _player.Health.CurrentHealth;
			if (current < _lastHealth - 0.01f)
			{
				_revealedUntil = Time.time + RevealAfterHit;
			}
			_lastHealth = current;
		}

		private float TargetAlpha()
		{
			bool submerged = _oil != null && _oil.IsOnOil;
			if (!submerged)
			{
				return 1f;
			}
			if (Time.time < _revealedUntil || (_sensor != null && _sensor.RevealActive))
			{
				return 1f;
			}
			if (_hunterVision != null && _hunterVision.CanSee(transform))
			{
				return SpottedAlpha;
			}
			return HiddenAlpha;
		}

		private void Apply()
		{
			// hide01 is 0 fully visible, 1 fully camouflaged; drives the tint alongside the alpha.
			float hide01 = Mathf.InverseLerp(1f, HiddenAlpha, _alpha);

			if (_model != null)
			{
				Color oil = OilField.Instance != null ? OilField.Instance.OilColor : Color.black;
				Color color = Color.Lerp(Color.white, oil, hide01 * OilTintStrength);
				color.a = _alpha;
				_model.color = color;
			}

			// The hit flash owns the disc colour while it runs - and a hit forces a reveal anyway,
			// so the two never visibly fight.
			if (_disc != null && _player != null && !_player.IsHitFlashing)
			{
				Color color = _discBaseColor;
				color.a = _discBaseColor.a * _alpha;
				_disc.color = color;
			}
		}
	}
}
