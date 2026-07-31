using UnityEngine;
using UnityEngine.UI;

namespace Slickline
{
	/// <summary>
	/// End-of-round screen: who won, why, and a Restart button. No main menu, per the brief.
	/// Built in code on its own canvas so it always draws over the HUD.
	/// </summary>
	public class RoundEndScreen : MonoBehaviour
	{
		[Header("Colours")]
		public Color HunterColor = new Color(1f, 0.45f, 0.2f);
		public Color SlickColor = new Color(0.55f, 0.35f, 0.95f);

		[Tooltip("Also restarts on this key, so a player without a mouse isn't stuck.")]
		public KeyCode RestartKey = KeyCode.R;

		[Header("Entrance")]
		[Tooltip("Seconds of real time the panel takes to fade in. The screen holds off for the first part of it so the last frame of the round is readable.")]
		public float FadeDuration = 0.55f;

		[Tooltip("Seconds of slow motion played over the end of the round.")]
		public float SlowMotionDuration = 1.1f;

		[Tooltip("Clock speed during that slow motion. 1 disables it.")]
		[Range(0.05f, 1f)] public float SlowMotionScale = 0.3f;

		private GameObject _root;
		private Text _headline;
		private Text _subline;
		private Font _font;
		private bool _visible;
		private CanvasGroup _group;
		private RectTransform _headlineRect;
		private float _shownAt;

		private void Awake()
		{
			_font = Resources.GetBuiltinResource<Font>("LegacyRuntime.ttf");
			if (_font == null)
			{
				_font = Resources.GetBuiltinResource<Font>("Arial.ttf");
			}

			Build();
			_root.SetActive(false);
		}

		private void Start()
		{
			if (RoundManager.Instance != null)
			{
				RoundManager.Instance.OnRoundEnded += Show;
			}
		}

		private void OnDestroy()
		{
			if (RoundManager.Instance != null)
			{
				RoundManager.Instance.OnRoundEnded -= Show;
			}
		}

		private void Update()
		{
			if (!_visible)
			{
				return;
			}

			Animate();

			if (Input.GetKeyDown(RestartKey))
			{
				Restart();
			}
		}

		/// <summary>
		/// Fades the panel up and settles the headline down onto it. Runs on unscaled time so it
		/// plays at the same speed regardless of the slow motion underneath it.
		/// </summary>
		private void Animate()
		{
			if (_group == null)
			{
				return;
			}

			float t = Mathf.Clamp01((Time.unscaledTime - _shownAt) / Mathf.Max(0.01f, FadeDuration));
			// Eased so the panel arrives quickly and then stops, instead of crossing the last 10%
			// of its fade over the last 10% of the time.
			float eased = 1f - (1f - t) * (1f - t);

			_group.alpha = eased;

			if (_headlineRect != null)
			{
				// Overshoots slightly and settles: the headline lands rather than appears.
				float scale = Mathf.LerpUnclamped(1.35f, 1f, Mathf.Min(1f, eased * 1.15f));
				_headlineRect.localScale = Vector3.one * scale;
			}
		}

		private void Show(RoundState state)
		{
			_visible = true;
			_root.SetActive(true);
			_shownAt = Time.unscaledTime;

			if (_group != null)
			{
				_group.alpha = 0f;
			}

			// The round ends on an elimination or a beacon, both of which just fired their own
			// freeze. Dropping into slow motion straight after carries that beat through the
			// couple of seconds the player spends reading the result.
			Juice.SlowMotion(SlowMotionScale, SlowMotionDuration, 0.12f);

			bool huntersWon = state == RoundState.HuntersWin;
			_headline.text = huntersWon ? "HUNTERS WIN" : "SLICKS WIN";
			_headline.color = huntersWon ? HunterColor : SlickColor;

			RoundManager round = RoundManager.Instance;
			bool allBeacons = round != null && round.Beacons.Count > 0 &&
			                  round.ActivatedBeaconCount >= round.Beacons.Count;

			_subline.text = huntersWon
				? (allBeacons ? "All beacons activated." : "Every Slick was eliminated.")
				: "Every Hunter was eliminated.";
		}

		private void Restart()
		{
			RoundManager.Instance?.RestartRound();
		}

		#region Construction

		private void Build()
		{
			Canvas canvas = gameObject.AddComponent<Canvas>();
			canvas.renderMode = RenderMode.ScreenSpaceOverlay;
			canvas.sortingOrder = 100; // above the HUD

			CanvasScaler scaler = gameObject.AddComponent<CanvasScaler>();
			scaler.uiScaleMode = CanvasScaler.ScaleMode.ScaleWithScreenSize;
			scaler.referenceResolution = new Vector2(1920f, 1080f);
			scaler.matchWidthOrHeight = 0.5f;

			gameObject.AddComponent<GraphicRaycaster>();

			_root = new GameObject("EndPanel", typeof(RectTransform));
			RectTransform rootRect = (RectTransform)_root.transform;
			rootRect.SetParent(transform, false);
			rootRect.anchorMin = Vector2.zero;
			rootRect.anchorMax = Vector2.one;
			rootRect.offsetMin = Vector2.zero;
			rootRect.offsetMax = Vector2.zero;

			Image background = _root.AddComponent<Image>();
			background.sprite = SlicklineShapes.Square();
			background.color = new Color(0.03f, 0.03f, 0.06f, 0.82f);

			_group = _root.AddComponent<CanvasGroup>();
			_group.alpha = 0f;

			_headline = CreateText(rootRect, "", 96, new Vector2(0f, 60f), new Vector2(1200f, 140f));
			_headlineRect = (RectTransform)_headline.transform;
			_subline = CreateText(rootRect, "", 34, new Vector2(0f, -30f), new Vector2(1200f, 60f));
			_subline.color = new Color(1f, 1f, 1f, 0.75f);

			BuildRestartButton(rootRect);

			Text hint = CreateText(rootRect, "or press R", 24, new Vector2(0f, -230f), new Vector2(600f, 40f));
			hint.color = new Color(1f, 1f, 1f, 0.45f);
		}

		private void BuildRestartButton(RectTransform parent)
		{
			GameObject buttonObject = new GameObject("RestartButton", typeof(RectTransform));
			RectTransform rect = (RectTransform)buttonObject.transform;
			rect.SetParent(parent, false);
			rect.anchorMin = new Vector2(0.5f, 0.5f);
			rect.anchorMax = new Vector2(0.5f, 0.5f);
			rect.pivot = new Vector2(0.5f, 0.5f);
			rect.anchoredPosition = new Vector2(0f, -150f);
			rect.sizeDelta = new Vector2(360f, 96f);

			Image image = buttonObject.AddComponent<Image>();
			image.sprite = SlicklineShapes.Square();
			image.color = new Color(1f, 1f, 1f, 0.16f);

			Button button = buttonObject.AddComponent<Button>();
			button.targetGraphic = image;
			button.onClick.AddListener(Restart);

			Text label = CreateText(rect, "RESTART", 40, Vector2.zero, new Vector2(340f, 80f));
			label.raycastTarget = false;
		}

		private Text CreateText(RectTransform parent, string content, int fontSize,
			Vector2 anchoredPosition, Vector2 size)
		{
			GameObject go = new GameObject("Text", typeof(RectTransform));
			RectTransform rect = (RectTransform)go.transform;
			rect.SetParent(parent, false);
			rect.anchorMin = new Vector2(0.5f, 0.5f);
			rect.anchorMax = new Vector2(0.5f, 0.5f);
			rect.pivot = new Vector2(0.5f, 0.5f);
			rect.anchoredPosition = anchoredPosition;
			rect.sizeDelta = size;

			Text text = go.AddComponent<Text>();
			text.font = _font;
			text.text = content;
			text.fontSize = fontSize;
			text.alignment = TextAnchor.MiddleCenter;
			text.color = Color.white;
			text.horizontalOverflow = HorizontalWrapMode.Overflow;
			text.verticalOverflow = VerticalWrapMode.Overflow;
			return text;
		}

		#endregion
	}
}
