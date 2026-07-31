using System.Collections.Generic;
using UnityEngine;
using UnityEngine.UI;

namespace Slickline
{
	/// <summary>
	/// The whole in-game HUD, built in code on Awake: one floating cluster per player (name,
	/// framed health bar, framed ammo/oil bar, ability cells), beacon pips and the round clock
	/// top-centre, and a dim performance readout top-right.
	///
	/// Built in code rather than authored as a prefab so the layout lives in version control as
	/// something a reviewer can read and diff. It uses uGUI Text with Unity's built-in font instead
	/// of TextMeshPro: TMP needs its Essential Resources imported into the project before any text
	/// renders, which is a silent failure waiting to happen on a fresh clone. Every label carries
	/// an Outline so it stays readable over the arena's lit floors.
	///
	/// The bars use the PostApocalypse pack's HP and Hunger frames, which are drawn with a
	/// transparent track window: the fill is a plain quad placed *behind* the frame, sized to the
	/// window, so the frame's own pixels mask its edges. The frames are drawn at an integer
	/// multiple of their native size because they are not 9-sliced and any other scale smears the
	/// pixel art. All sprites are optional - a missing one falls back to SlicklineShapes so a fresh
	/// clone without the art pack still gets a working HUD.
	///
	/// Everything sits under a safe-area rect so the layout survives a phone notch untouched: the
	/// contract wants this demo portable to mobile, and retrofitting safe-area handling later means
	/// re-anchoring every element.
	///
	/// The performance readout (FPS + live oil cell count) stays because the brief's oil acceptance
	/// criterion is a performance claim; it is small and dim because the player is not its
	/// audience, and F3 hides it for clean captures.
	/// </summary>
	public class SlicklineHUD : MonoBehaviour
	{
		[Header("Layout")]
		public Vector2 ReferenceResolution = new Vector2(1920f, 1080f);

		[Header("Warnings")]
		[Tooltip("Tank level below which the Slick's bar turns red and the status pulses.")]
		[Range(0f, 1f)] public float LowTankWarning01 = 0.2f;

		[Tooltip("Health fraction below which that player's screen edge glows red.")]
		[Range(0f, 1f)] public float CriticalHealth01 = 0.3f;

		[Header("Hit feedback")]
		[Tooltip("Seconds the trailing health bar waits before catching up to the real value.")]
		public float HealthTrailDelay = 0.35f;

		[Tooltip("Fraction of the bar the trail catches up by per second once it starts moving.")]
		public float HealthTrailSpeed = 0.7f;

		[Tooltip("Seconds a player's cluster rattles and their screen edge flashes after they are hit.")]
		public float PanelHitDuration = 0.3f;

		[Header("Art")]
		[Tooltip("PostApocalypse HP bar frame (55x12, transparent track window). Null falls back to a plain quad.")]
		public Sprite HealthFrameSprite;

		[Tooltip("PostApocalypse Hunger bar frame (50x13), reused as the ammo/oil tank bar.")]
		public Sprite TankFrameSprite;

		[Tooltip("PostApocalypse inventory cell, 9-sliced by the art importer. One per ability.")]
		public Sprite CellSprite;

		[Tooltip("Toggles the FPS / oil-cell readout. It defaults on because the oil budget is an acceptance criterion.")]
		public KeyCode PerformanceToggleKey = KeyCode.F3;

		// The HP frame is 55x12 with its track window at x 13..53, y 4..8 (from the top). The fill
		// quad behind it uses those as normalized anchors so the window and the fill agree at any
		// scale. Measured off the source pixels; see the pixel maps in the rework notes.
		// Inset half to one source pixel from the measured window so the fill never kisses the
		// frame's bevel: the canvas scaler lands on non-integer pixel scales, and a fill flush
		// with the window edge bleeds onto the border at most view sizes.
		private const float HealthFrameScale = 6f;
		private static readonly Vector2 HealthFrameSize = new Vector2(55f, 12f) * HealthFrameScale;
		private static readonly Vector2 HealthWindowMin = new Vector2(14f / 55f, 4.5f / 12f);
		private static readonly Vector2 HealthWindowMax = new Vector2(52.7f / 55f, 7.5f / 12f);

		// Hunger frame: 50x13, window x 12..48, y rows 6..7.
		private const float TankFrameScale = 6f;
		private static readonly Vector2 TankFrameSize = new Vector2(50f, 13f) * TankFrameScale;
		private static readonly Vector2 TankWindowMin = new Vector2(13f / 50f, 5f / 13f);
		private static readonly Vector2 TankWindowMax = new Vector2(47.7f / 50f, 7f / 13f);

		private const float CellSize = 96f;
		private const float CellGap = 12f;

		private class PlayerPanel
		{
			public SlicklinePlayer Player;
			public bool LeftSide;
			public RectTransform Root;
			public Vector2 RestPosition;
			public Image EdgeGlow;
			public Image HealthTrail;
			public Text NameLabel;
			public Image HealthFill;

			// Feedback state.
			public float LastHealth = -1f;
			public float HitAt = -10f;
			public float Trail01 = 1f;
			public Text HealthLabel;
			public Text ResourceCaption;  // "FLAMETHROWER  [TAB]" or "OIL TANK"
			public Image ResourceFill;
			public Text ResourceLabel;    // "90 / 90" or "85%"
			public Text StatusLabel;      // one short word, hidden when everything is normal
			public List<AbilityCell> Cells = new List<AbilityCell>();
			public HunterWeapon Weapon;
			public SlickOil Oil;
			public OilTraction Traction;
			public SlickRegen Regen;
		}

		private class AbilityCell
		{
			public SlicklineAbility Ability;
			public RectTransform Root;
			public Image Background;
			public Color BackgroundBase;
			public Image CooldownSweep;
			public Text NameLabel;
			public Text CenterLabel;   // cooldown seconds while cooling, otherwise remaining charges
			public Text HintLabel;     // input hint, bottom of the cell
		}

		private readonly List<PlayerPanel> _panels = new List<PlayerPanel>();
		private RectTransform _safeArea;
		private Text _bannerLabel;
		private RectTransform _bannerRect;
		private float _bannerShownAt = -100f;
		private float _bannerDuration = 1.8f;
		private int _lastBeaconCount = -1;
		private bool _wasInHeadstart;
		private Text _timerLabel;
		private Text _beaconCaption;
		private readonly List<Image> _beaconPips = new List<Image>();
		private Text _performanceLabel;
		private Font _font;
		private Canvas _canvas;
		private Rect _appliedSafeArea = Rect.zero;

		private float _fpsAccumulator;
		private int _fpsFrames;
		private float _fpsDisplay;

		private void Awake()
		{
			_font = LoadBuiltinFont();
			BuildCanvas();
		}

		private void Start()
		{
			BuildTopCenter();
			BuildPerformanceReadout();
		}

		private void Update()
		{
			ApplySafeArea();

			// Players register themselves in their own Start, and Unity gives no ordering
			// guarantee between them and this one, so panels are built lazily as players appear
			// rather than once in Start (which silently dropped the second player's panel).
			RoundManager round = RoundManager.Instance;
			if (round != null && _panels.Count != round.PlayerCount)
			{
				RebuildPanels();
			}

			if (Input.GetKeyDown(PerformanceToggleKey) && _performanceLabel != null)
			{
				_performanceLabel.enabled = !_performanceLabel.enabled;
			}

			UpdatePanels();
			UpdateBeacons();
			UpdateBanner();
			UpdatePerformance();
		}

		/// <summary>
		/// Centre-screen callout. One line at a time on purpose: the HUD already carries every
		/// number, so the banner is only for the two or three moments a player must not miss.
		/// </summary>
		public void ShowBanner(string message, Color color, float duration = 1.6f)
		{
			if (_bannerLabel == null)
			{
				return;
			}

			_bannerLabel.text = message;
			_bannerLabel.color = color;
			_bannerShownAt = Time.unscaledTime;
			_bannerDuration = Mathf.Max(0.2f, duration);
		}

		/// <summary>
		/// Banner life cycle: a fast pop in, a hold, a fade out. Unscaled, so the round-end slow
		/// motion can't leave a callout hanging on screen at a third speed.
		/// </summary>
		private void UpdateBanner()
		{
			if (_bannerLabel == null)
			{
				return;
			}

			float elapsed = Time.unscaledTime - _bannerShownAt;
			if (elapsed < 0f || elapsed > _bannerDuration)
			{
				if (_bannerLabel.color.a != 0f)
				{
					Color hidden = _bannerLabel.color;
					hidden.a = 0f;
					_bannerLabel.color = hidden;
				}
				return;
			}

			const float riseTime = 0.18f;
			float fadeTime = Mathf.Min(0.5f, _bannerDuration * 0.4f);

			Color color = _bannerLabel.color;
			color.a = elapsed < riseTime
				? elapsed / riseTime
				: Mathf.Clamp01((_bannerDuration - elapsed) / fadeTime);
			_bannerLabel.color = color;

			if (_bannerRect != null)
			{
				_bannerRect.localScale = Vector3.one * (elapsed < riseTime
					? Mathf.Lerp(1.3f, 1f, elapsed / riseTime)
					: 1f);
			}
		}

		#region Construction

		private static Font LoadBuiltinFont()
		{
			// Unity 2022 renamed the built-in font; fall back for safety.
			Font font = Resources.GetBuiltinResource<Font>("LegacyRuntime.ttf");
			if (font == null)
			{
				font = Resources.GetBuiltinResource<Font>("Arial.ttf");
			}
			return font;
		}

		private void BuildCanvas()
		{
			_canvas = gameObject.GetComponent<Canvas>();
			if (_canvas == null)
			{
				_canvas = gameObject.AddComponent<Canvas>();
			}
			_canvas.renderMode = RenderMode.ScreenSpaceOverlay;

			CanvasScaler scaler = gameObject.GetComponent<CanvasScaler>();
			if (scaler == null)
			{
				scaler = gameObject.AddComponent<CanvasScaler>();
			}
			scaler.uiScaleMode = CanvasScaler.ScaleMode.ScaleWithScreenSize;
			scaler.referenceResolution = ReferenceResolution;
			scaler.matchWidthOrHeight = 0.5f;

			if (gameObject.GetComponent<GraphicRaycaster>() == null)
			{
				gameObject.AddComponent<GraphicRaycaster>();
			}

			// Everything the HUD draws hangs off this rect, whose anchors track Screen.safeArea.
			// On desktop it spans the whole canvas and changes nothing.
			_safeArea = CreateRect("SafeArea", transform, Vector2.zero, Vector2.zero, Vector2.zero, Vector2.zero);
			_safeArea.anchorMin = Vector2.zero;
			_safeArea.anchorMax = Vector2.one;
			_safeArea.offsetMin = Vector2.zero;
			_safeArea.offsetMax = Vector2.zero;
		}

		private void ApplySafeArea()
		{
			Rect safe = Screen.safeArea;
			if (safe == _appliedSafeArea || _safeArea == null || Screen.width <= 0 || Screen.height <= 0)
			{
				return;
			}
			_appliedSafeArea = safe;

			_safeArea.anchorMin = new Vector2(safe.xMin / Screen.width, safe.yMin / Screen.height);
			_safeArea.anchorMax = new Vector2(safe.xMax / Screen.width, safe.yMax / Screen.height);
			_safeArea.offsetMin = Vector2.zero;
			_safeArea.offsetMax = Vector2.zero;
		}

		/// <summary>
		/// Throws the panels away and builds them again from what the characters currently carry.
		/// Called on its own as players register, and by the loadout screen, which changes both the
		/// weapon list and the ability list after this HUD has already drawn them once.
		/// </summary>
		public void RebuildPanels()
		{
			RoundManager round = RoundManager.Instance;
			if (round == null)
			{
				return;
			}

			for (int i = 0; i < _panels.Count; i++)
			{
				if (_panels[i].Root != null)
				{
					Destroy(_panels[i].Root.gameObject);
				}
				// The edge glow is a sibling of the cluster, not a child of it, so it has to be torn
				// down alongside or a rebuild stacks a second glow on the first.
				if (_panels[i].EdgeGlow != null)
				{
					Destroy(_panels[i].EdgeGlow.gameObject);
				}
			}
			_panels.Clear();

			for (int i = 0; i < round.PlayerCount; i++)
			{
				SlicklinePlayer player = round.GetPlayer(i);
				if (player == null)
				{
					continue;
				}

				bool leftSide = player.Role == PlayerRole.Hunter;
				_panels.Add(BuildPanel(player, leftSide));
			}
		}

		/// <summary>
		/// One player's cluster: transparent (no backing panel - the arena stays visible), pinned
		/// to a bottom corner, all rows laid out bottom-up from the ability cells. The right-hand
		/// cluster is a proper mirror: bars and text grow leftward from the screen edge.
		/// </summary>
		private PlayerPanel BuildPanel(SlicklinePlayer player, bool leftSide)
		{
			PlayerPanel panel = new PlayerPanel
			{
				Player = player,
				LeftSide = leftSide,
				Weapon = player.GetComponent<HunterWeapon>(),
				Oil = player.GetComponent<SlickOil>(),
				Traction = player.GetComponent<OilTraction>(),
				Regen = player.GetComponent<SlickRegen>()
			};

			Vector2 corner = leftSide ? new Vector2(0f, 0f) : new Vector2(1f, 0f);
			float direction = leftSide ? 1f : -1f;
			TextAnchor edgeAligned = leftSide ? TextAnchor.MiddleLeft : TextAnchor.MiddleRight;

			// Screen-edge glow, behind everything and on this player's own side. Two players share
			// one screen, so every warning has to say who it is about - here that is the side it
			// appears on, which peripheral vision reads without leaving the fight.
			RectTransform glow = CreateRect("EdgeGlow_" + player.DisplayName, _safeArea,
				corner, new Vector2(corner.x, 0f), Vector2.zero, new Vector2(300f, 0f));
			glow.anchorMin = new Vector2(corner.x, 0f);
			glow.anchorMax = new Vector2(corner.x, 1f);
			glow.sizeDelta = new Vector2(300f, 0f);
			// The gradient fades to the right as authored; the right-hand player's copy is mirrored.
			glow.localScale = new Vector3(leftSide ? 1f : -1f, 1f, 1f);
			panel.EdgeGlow = glow.gameObject.AddComponent<Image>();
			panel.EdgeGlow.sprite = SlicklineShapes.EdgeGradient();
			panel.EdgeGlow.raycastTarget = false;
			panel.EdgeGlow.color = new Color(player.RoleColor.r, player.RoleColor.g, player.RoleColor.b, 0f);

			panel.Root = CreateRect("Panel_" + player.DisplayName, _safeArea, corner, corner,
				new Vector2(direction * 28f, 24f), new Vector2(560f, 360f));
			panel.RestPosition = panel.Root.anchoredPosition;

			// Rows, bottom-up. x is measured from the screen-edge side of the cluster.
			const float cellsY = 0f;
			const float statusY = CellSize + 10f;
			const float tankY = statusY + 36f;
			float captionY = tankY + TankFrameSize.y - 4f;
			float healthY = captionY + 26f;
			float nameY = healthY + HealthFrameSize.y + 2f;

			// Role name.
			panel.NameLabel = CreateText(panel.Root, player.DisplayName.ToUpperInvariant(), corner, corner,
				new Vector2(direction * 4f, nameY), new Vector2(320f, 36f), 30, edgeAligned, player.RoleColor);

			// Health bar: fill quad first (behind), frame on top, number beside.
			panel.HealthFill = BuildFramedBar(panel.Root, "Health", corner, direction,
				new Vector2(direction * 0f, healthY), HealthFrameSize, HealthFrameSprite,
				HealthWindowMin, HealthWindowMax, leftSide, player.RoleColor);
			panel.HealthTrail = BuildTrail(panel.HealthFill);

			panel.HealthLabel = CreateText(panel.Root, "100", corner, corner,
				new Vector2(direction * (HealthFrameSize.x + 14f), healthY + 14f),
				new Vector2(150f, 40f), 30, edgeAligned, Color.white);

			// Resource caption + bar. Ammo for the Hunter, oil tank for the Slick.
			panel.ResourceCaption = CreateText(panel.Root, "", corner, corner,
				new Vector2(direction * 4f, captionY), new Vector2(360f, 24f), 20, edgeAligned,
				new Color(1f, 1f, 1f, 0.75f));

			panel.ResourceFill = BuildFramedBar(panel.Root, "Resource", corner, direction,
				new Vector2(direction * 0f, tankY), TankFrameSize, TankFrameSprite,
				TankWindowMin, TankWindowMax, leftSide, new Color(1f, 0.85f, 0.4f, 0.95f));

			panel.ResourceLabel = CreateText(panel.Root, "", corner, corner,
				new Vector2(direction * (TankFrameSize.x + 14f), tankY + 18f),
				new Vector2(180f, 36f), 26, edgeAligned, Color.white);

			// Status: one short word, coloured, only there when something needs the player's eyes.
			panel.StatusLabel = CreateText(panel.Root, "", corner, corner,
				new Vector2(direction * 4f, statusY), new Vector2(420f, 32f), 26, edgeAligned, Color.white);

			// Ability cells, one per *enabled* SlicklineAbility on the character.
			//
			// The enabled check is what makes the loadout screen work: the gadget the player didn't
			// pick stays on the character and is switched off rather than removed, because the
			// engine's cached ability list cannot survive a destroyed entry. A disabled ability is
			// one the player cannot use, so it has no business holding a slot on the bar.
			SlicklineAbility[] abilities = player.GetComponents<SlicklineAbility>();
			int slot = 0;
			for (int i = 0; i < abilities.Length; i++)
			{
				if (abilities[i] == null || !abilities[i].enabled)
				{
					continue;
				}
				panel.Cells.Add(BuildCell(panel.Root, abilities[i], corner, direction, slot++, cellsY));
			}

			return panel;
		}

		/// <summary>
		/// A pack-framed bar: a filled quad sized to the frame's transparent track window, drawn
		/// behind the frame so the frame masks it. Without the frame sprite it degrades to the old
		/// look - a dim track quad with the fill on top.
		/// </summary>
		private Image BuildFramedBar(RectTransform parent, string name, Vector2 corner, float direction,
			Vector2 position, Vector2 size, Sprite frameSprite, Vector2 windowMin, Vector2 windowMax,
			bool leftSide, Color fillColor)
		{
			RectTransform barRoot = CreateRect(name, parent, corner, corner, position, size);

			// The pack frames put their icon (heart / fork) on the sprite's left end. On the
			// mirrored cluster the frame is flipped so the icon hugs the screen edge, and the
			// window anchors flip with it.
			bool flip = !leftSide;
			Vector2 min = flip ? new Vector2(1f - windowMax.x, windowMin.y) : windowMin;
			Vector2 max = flip ? new Vector2(1f - windowMin.x, windowMax.y) : windowMax;

			RectTransform fillRect = CreateRect("Fill", barRoot, Vector2.zero, Vector2.zero, Vector2.zero, Vector2.zero);
			fillRect.anchorMin = min;
			fillRect.anchorMax = max;
			fillRect.offsetMin = Vector2.zero;
			fillRect.offsetMax = Vector2.zero;
			Image fill = fillRect.gameObject.AddComponent<Image>();
			fill.sprite = SlicklineShapes.Square();
			fill.color = fillColor;
			fill.type = Image.Type.Filled;
			fill.fillMethod = Image.FillMethod.Horizontal;
			// The mirrored bar drains toward the screen edge, same as the left one.
			fill.fillOrigin = flip ? (int)Image.OriginHorizontal.Right : (int)Image.OriginHorizontal.Left;

			RectTransform frameRect = CreateRect("Frame", barRoot, Vector2.zero, Vector2.zero, Vector2.zero, Vector2.zero);
			frameRect.anchorMin = Vector2.zero;
			frameRect.anchorMax = Vector2.one;
			frameRect.offsetMin = Vector2.zero;
			frameRect.offsetMax = Vector2.zero;
			Image frame = frameRect.gameObject.AddComponent<Image>();
			if (frameSprite != null)
			{
				frame.sprite = frameSprite;
				if (flip)
				{
					// Mirror around the centre, not the default (0,0) pivot - flipping around a
					// corner pivot teleports the frame one full width to the side.
					frameRect.pivot = new Vector2(0.5f, 0.5f);
					frameRect.localScale = new Vector3(-1f, 1f, 1f);
				}
			}
			else
			{
				// Fallback: no art pack. The frame becomes a dim track behind the fill.
				frame.sprite = SlicklineShapes.Square();
				frame.color = new Color(1f, 1f, 1f, 0.12f);
				frameRect.SetAsFirstSibling();
			}

			return fill;
		}

		/// <summary>
		/// A pale bar tucked in behind a fill, in the same track. It holds the value the fill had a
		/// moment ago and then slides down to meet it, which is what makes the *size* of a hit
		/// readable rather than only its result.
		/// </summary>
		private Image BuildTrail(Image fill)
		{
			RectTransform fillRect = (RectTransform)fill.transform;

			RectTransform trailRect = CreateRect("Trail", fillRect.parent, Vector2.zero, Vector2.zero,
				Vector2.zero, Vector2.zero);
			trailRect.anchorMin = fillRect.anchorMin;
			trailRect.anchorMax = fillRect.anchorMax;
			trailRect.offsetMin = Vector2.zero;
			trailRect.offsetMax = Vector2.zero;

			Image trail = trailRect.gameObject.AddComponent<Image>();
			trail.sprite = SlicklineShapes.Square();
			trail.color = new Color(1f, 1f, 1f, 0.45f);
			trail.type = Image.Type.Filled;
			trail.fillMethod = Image.FillMethod.Horizontal;
			trail.fillOrigin = fill.fillOrigin;
			trail.raycastTarget = false;

			// Directly behind the fill, and so still in front of nothing but the track - the frame
			// is the last sibling and keeps masking both.
			trailRect.SetSiblingIndex(fillRect.GetSiblingIndex());
			return trail;
		}

		private AbilityCell BuildCell(RectTransform parent, SlicklineAbility ability, Vector2 corner,
			float direction, int index, float y)
		{
			RectTransform cellRoot = CreateRect("Cell_" + ability.AbilityLabel, parent, corner, corner,
				new Vector2(direction * index * (CellSize + CellGap), y), new Vector2(CellSize, CellSize));

			AbilityCell cell = new AbilityCell { Ability = ability, Root = cellRoot };

			cell.Background = cellRoot.gameObject.AddComponent<Image>();
			if (CellSprite != null)
			{
				cell.Background.sprite = CellSprite;
				cell.Background.type = Image.Type.Sliced;
				cell.BackgroundBase = Color.white;
			}
			else
			{
				cell.Background.sprite = SlicklineShapes.Square();
				cell.BackgroundBase = new Color(0f, 0f, 0f, 0.55f);
			}
			cell.Background.color = cell.BackgroundBase;

			// The cooldown is a dark radial sweep that unwinds clockwise as the ability comes
			// back, so "how much longer" is a glance at a shrinking pie rather than reading text.
			RectTransform sweepRect = CreateRect("Cooldown", cellRoot, Vector2.zero, Vector2.zero, Vector2.zero, Vector2.zero);
			sweepRect.anchorMin = new Vector2(0.06f, 0.06f);
			sweepRect.anchorMax = new Vector2(0.94f, 0.94f);
			sweepRect.offsetMin = Vector2.zero;
			sweepRect.offsetMax = Vector2.zero;
			cell.CooldownSweep = sweepRect.gameObject.AddComponent<Image>();
			cell.CooldownSweep.sprite = SlicklineShapes.Square();
			cell.CooldownSweep.color = new Color(0f, 0f, 0f, 0.62f);
			cell.CooldownSweep.type = Image.Type.Filled;
			cell.CooldownSweep.fillMethod = Image.FillMethod.Radial360;
			cell.CooldownSweep.fillOrigin = (int)Image.Origin360.Top;
			cell.CooldownSweep.fillClockwise = false;

			cell.NameLabel = CreateText(cellRoot, ability.AbilityLabel, new Vector2(0.5f, 1f),
				new Vector2(0.5f, 1f), new Vector2(0f, -10f), new Vector2(CellSize - 8f, 22f), 17,
				TextAnchor.UpperCenter, Color.white);

			cell.CenterLabel = CreateText(cellRoot, "", new Vector2(0.5f, 0.5f), new Vector2(0.5f, 0.5f),
				new Vector2(0f, -2f), new Vector2(CellSize, 34f), 28, TextAnchor.MiddleCenter, Color.white);

			cell.HintLabel = CreateText(cellRoot, ability.InputHint, new Vector2(0.5f, 0f),
				new Vector2(0.5f, 0f), new Vector2(0f, 8f), new Vector2(CellSize - 8f, 20f), 15,
				TextAnchor.LowerCenter, new Color(1f, 1f, 1f, 0.85f));

			return cell;
		}

		private void BuildTopCenter()
		{
			// The round clock is the shared score - the Hunter's deadline and the Slick's win
			// condition are the same number - so it gets the loudest slot on the screen.
			_timerLabel = CreateText(_safeArea, "3:00", new Vector2(0.5f, 1f), new Vector2(0.5f, 1f),
				new Vector2(0f, -18f), new Vector2(400f, 64f), 54, TextAnchor.UpperCenter, Color.white);

			_beaconCaption = CreateText(_safeArea, "BEACONS", new Vector2(0.5f, 1f), new Vector2(0.5f, 1f),
				new Vector2(0f, -86f), new Vector2(300f, 22f), 16, TextAnchor.UpperCenter,
				new Color(1f, 1f, 1f, 0.55f));

			// Pips are created lazily in UpdateBeacons once the RoundManager knows its beacon
			// count; the scene builder wires beacons after the HUD exists.

			// Sits above the middle of the arena rather than over it: the fight happens in the
			// centre of the screen, and a callout drawn across it would hide the thing it is
			// announcing.
			_bannerLabel = CreateText(_safeArea, "", new Vector2(0.5f, 0.5f), new Vector2(0.5f, 0.5f),
				new Vector2(0f, 220f), new Vector2(1200f, 90f), 52, TextAnchor.MiddleCenter,
				new Color(1f, 1f, 1f, 0f));
			_bannerRect = (RectTransform)_bannerLabel.transform;
		}

		private void BuildPerformanceReadout()
		{
			_performanceLabel = CreateText(_safeArea, "", new Vector2(1f, 1f), new Vector2(1f, 1f),
				new Vector2(-20f, -16f), new Vector2(420f, 52f), 16, TextAnchor.UpperRight,
				new Color(1f, 1f, 1f, 0.45f));
		}

		private void EnsureBeaconPips(int total)
		{
			if (_beaconPips.Count == total)
			{
				return;
			}

			for (int i = 0; i < _beaconPips.Count; i++)
			{
				if (_beaconPips[i] != null)
				{
					Destroy(_beaconPips[i].gameObject);
				}
			}
			_beaconPips.Clear();

			const float pipSize = 26f;
			const float pipGap = 14f;
			float rowWidth = total * pipSize + (total - 1) * pipGap;

			for (int i = 0; i < total; i++)
			{
				float x = -rowWidth * 0.5f + pipSize * 0.5f + i * (pipSize + pipGap);
				RectTransform pip = CreateRect("BeaconPip" + i, _safeArea, new Vector2(0.5f, 1f),
					new Vector2(0.5f, 0.5f), new Vector2(x, -122f), new Vector2(pipSize, pipSize));
				Image image = pip.gameObject.AddComponent<Image>();
				image.sprite = SlicklineShapes.Ring(64, 0.18f);
				image.color = new Color(1f, 1f, 1f, 0.45f);
				_beaconPips.Add(image);
			}
		}

		#endregion

		#region Updates

		private void UpdatePanels()
		{
			for (int i = 0; i < _panels.Count; i++)
			{
				PlayerPanel panel = _panels[i];
				SlicklinePlayer player = panel.Player;
				if (player == null)
				{
					continue;
				}

				string status = "";
				Color statusColor = Color.white;

				// Health
				if (player.Health != null)
				{
					float maximum = Mathf.Max(1f, player.Health.MaximumHealth);
					float current = Mathf.Max(0f, player.Health.CurrentHealth);
					panel.HealthFill.fillAmount = current / maximum;
					panel.HealthLabel.text = player.IsAlive ? Mathf.CeilToInt(current).ToString() : "";

					// The bar breathes green while regen is running, so a Hunter watching the
					// Slick's panel can see the oil doing its work.
					bool healing = panel.Regen != null && panel.Regen.IsHealing && player.IsAlive;
					panel.HealthFill.color = healing
						? Color.Lerp(player.RoleColor, new Color(0.45f, 1f, 0.6f),
							0.4f + 0.25f * Mathf.Sin(Time.time * 6f))
						: player.RoleColor;

					if (!player.IsAlive)
					{
						status = "ELIMINATED";
						statusColor = new Color(1f, 0.35f, 0.35f);
						panel.HealthFill.fillAmount = 0f;
					}

					UpdateHitFeedback(panel, player, panel.HealthFill.fillAmount);
				}

				// Ammo or oil tank
				if (panel.Weapon != null)
				{
					float maximum = Mathf.Max(1, panel.Weapon.MaximumAmmo);
					panel.ResourceFill.fillAmount = panel.Weapon.CurrentAmmo / maximum;
					panel.ResourceLabel.text = panel.Weapon.CurrentAmmo + " / " + panel.Weapon.MaximumAmmo;

					// The Tab hint is conditional: a Hunter who left the backup slot empty on the
					// loadout screen has nothing to switch to, and advertising a key that does
					// nothing is worse than not mentioning it.
					panel.ResourceCaption.text = panel.Weapon.CurrentMode.Name.ToUpperInvariant() +
					                             (panel.Weapon.EquippedCount > 1 ? "  [TAB]" : "");

					if (player.IsAlive)
					{
						if (panel.Weapon.State == HunterWeapon.WeaponState.Empty)
						{
							status = "FIND THE TRUCK";
							float pulse = 0.6f + Mathf.Abs(Mathf.Sin(Time.time * 5f)) * 0.4f;
							statusColor = new Color(1f, 0.4f, 0.35f, pulse);
						}
						else if (panel.Traction != null && panel.Traction.IsOnOil)
						{
							status = "SLIPPING";
							statusColor = new Color(1f, 0.85f, 0.4f);
						}
					}
				}
				else if (panel.Oil != null)
				{
					panel.ResourceCaption.text = "OIL TANK";
					if (player.IsAlive && status.Length == 0)
					{
						UpdateTankBar(panel, out status, out statusColor);
					}
					else
					{
						panel.ResourceFill.fillAmount = panel.Oil.TankLevel01;
					}
				}

				panel.StatusLabel.text = status;
				panel.StatusLabel.color = statusColor;

				// Ability cells
				for (int c = 0; c < panel.Cells.Count; c++)
				{
					AbilityCell cell = panel.Cells[c];
					if (cell.Ability == null)
					{
						continue;
					}

					bool ready = cell.Ability.IsReady && player.IsAlive;
					bool cooling = cell.Ability.CooldownRemaining > 0.05f;

					cell.CooldownSweep.fillAmount = player.IsAlive ? 1f - cell.Ability.CooldownProgress : 1f;

					// One slot in the middle: the countdown while cooling (the urgent number),
					// remaining charges otherwise. Chargeless abilities keep it empty.
					if (cooling && player.IsAlive)
					{
						cell.CenterLabel.text = cell.Ability.CooldownRemaining.ToString("F1");
						cell.CenterLabel.color = Color.white;
					}
					else if (cell.Ability.ChargesRemaining >= 0)
					{
						cell.CenterLabel.text = "x" + cell.Ability.ChargesRemaining;
						cell.CenterLabel.color = cell.Ability.ChargesRemaining == 0
							? new Color(1f, 0.4f, 0.35f)
							: new Color(1f, 0.85f, 0.4f);
					}
					else
					{
						cell.CenterLabel.text = "";
					}

					// Gadgets report their own state by rewriting AbilityLabel (the dragline's
					// SET/HIT, the burner's deployed count and the countdown to the next free
					// slot), so the name has to be re-read every frame and not just at build
					// time. Compare before assigning: Text.text setter dirties the mesh even
					// when the string is identical.
					if (cell.NameLabel.text != cell.Ability.AbilityLabel)
					{
						cell.NameLabel.text = cell.Ability.AbilityLabel;
					}

					Color background = ready
						? cell.BackgroundBase
						: cell.BackgroundBase * new Color(0.75f, 0.75f, 0.75f, 0.9f);

					// A cell that has just come back up flashes for half a second, so a player
					// watching the arena rather than the HUD still notices the ability return.
					if (ready && cell.Ability.ReadySince >= 0f)
					{
						float sinceReady = Time.time - cell.Ability.ReadySince;
						if (sinceReady < 0.5f)
						{
							background = Color.Lerp(Color.white, background, sinceReady / 0.5f);
						}
					}

					cell.Background.color = background;
					UpdateCellPop(cell);
					cell.NameLabel.color = ready ? Color.white : new Color(1f, 1f, 1f, 0.55f);
					cell.HintLabel.color = ready
						? new Color(1f, 1f, 1f, 0.85f)
						: new Color(1f, 1f, 1f, 0.4f);

				}
			}
		}

		/// <summary>Scales a cell up on activation and lets it settle back over a quarter second.</summary>
		private void UpdateCellPop(AbilityCell cell)
		{
			if (cell.Root == null || cell.Ability.LastUsedTime < 0f)
			{
				return;
			}

			float sinceUse = Time.time - cell.Ability.LastUsedTime;
			float pop = sinceUse < 0.25f ? 1f - sinceUse / 0.25f : 0f;
			cell.Root.localScale = Vector3.one * (1f + pop * 0.12f);
		}

		/// <summary>
		/// Everything the panel does about being hit: the trailing bar, a decaying jolt, and the
		/// screen-edge glow - which flashes on a hit and stays lit while the player is close to
		/// death. All driven off one health reading, so the three can never disagree.
		/// </summary>
		private void UpdateHitFeedback(PlayerPanel panel, SlicklinePlayer player, float health01)
		{
			float current = Mathf.Max(0f, player.Health.CurrentHealth);
			if (panel.LastHealth < 0f)
			{
				panel.LastHealth = current;
				panel.Trail01 = health01;
			}

			if (current < panel.LastHealth - 0.01f)
			{
				panel.HitAt = Time.unscaledTime;
			}
			panel.LastHealth = current;

			if (panel.HealthTrail != null)
			{
				// Healing (and a restart) snaps the trail up instantly: a trail that lagged *upward*
				// would read as damage the player never took.
				if (panel.Trail01 < health01)
				{
					panel.Trail01 = health01;
				}
				else if (Time.unscaledTime - panel.HitAt > HealthTrailDelay)
				{
					panel.Trail01 = Mathf.MoveTowards(panel.Trail01, health01,
						HealthTrailSpeed * Time.unscaledDeltaTime);
				}

				panel.HealthTrail.fillAmount = panel.Trail01;
			}

			float hit01 = Mathf.Clamp01(1f - (Time.unscaledTime - panel.HitAt)
				/ Mathf.Max(0.01f, PanelHitDuration));

			if (panel.Root != null)
			{
				// A rattle, not a slide: the offset is random each frame and shrinks to nothing, so
				// the cluster settles exactly where it started.
				float amplitude = hit01 * hit01 * 12f;
				panel.Root.anchoredPosition = panel.RestPosition + (amplitude > 0.01f
					? new Vector2(Random.Range(-amplitude, amplitude), Random.Range(-amplitude, amplitude))
					: Vector2.zero);
			}

			if (panel.EdgeGlow == null)
			{
				return;
			}

			float alpha = hit01 * 0.32f;
			Color color = player.RoleColor;

			if (!player.IsAlive)
			{
				alpha = 0f;
			}
			else if (health01 <= CriticalHealth01)
			{
				float pulse = 0.5f + Mathf.Sin(Time.unscaledTime * 6f) * 0.5f;
				alpha = Mathf.Max(alpha, 0.1f + pulse * 0.15f);
				color = new Color(1f, 0.25f, 0.25f);
			}

			panel.EdgeGlow.color = new Color(color.r, color.g, color.b, alpha);
		}

		/// <summary>
		/// The tank bar carries the Slick's whole economy, so the bar shows the level and the
		/// status word underneath says the one thing worth knowing: refuelling, waiting to settle,
		/// off the oil, or empty. One word each - the old bracketed sentences were unreadable in a
		/// fight.
		/// </summary>
		private void UpdateTankBar(PlayerPanel panel, out string status, out Color statusColor)
		{
			SlickOil oil = panel.Oil;
			float level = oil.TankLevel01;
			panel.ResourceFill.fillAmount = level;

			Color fillColor;
			if (oil.IsRefueling && oil.IsOnOil)
			{
				status = "SOAKING";
				fillColor = new Color(0.55f, 1f, 0.75f, 0.95f);
				statusColor = new Color(0.55f, 1f, 0.75f);
			}
			else if (oil.IsOnOil && level >= 1f)
			{
				status = "TANK FULL";
				fillColor = new Color(0.55f, 1f, 0.75f, 0.95f);
				statusColor = new Color(0.55f, 1f, 0.75f, 0.8f);
			}
			else if (oil.IsOnOil)
			{
				// The refuel only starts once the Slick has been still long enough, so the HUD has
				// to say which of the two it is waiting on - otherwise a parked Slick with a
				// stubbornly empty tank looks broken.
				status = oil.StillFor > 0f
					? "SETTLING " + Mathf.Max(0f, oil.StillDelayBeforeRefill - oil.StillFor).ToString("F1")
					: "HOLD STILL TO SOAK";
				fillColor = new Color(0.8f, 0.95f, 0.7f, 0.9f);
				statusColor = new Color(0.8f, 0.95f, 0.7f);
			}
			else
			{
				status = "";
				fillColor = new Color(1f, 0.85f, 0.4f, 0.95f);
				statusColor = Color.white;
			}

			// Low and dry is the state the Slick has to react to, so it gets the loudest treatment.
			if (level <= LowTankWarning01 && !oil.IsOnOil)
			{
				status = "EMPTY - GET TO OIL";
				float pulse = 0.55f + Mathf.Abs(Mathf.Sin(Time.time * 7f)) * 0.45f;
				statusColor = new Color(1f, 0.3f, 0.32f, pulse);
				fillColor = new Color(1f, 0.3f, 0.32f, pulse);
			}

			panel.ResourceFill.color = fillColor;
		}

		private void UpdateBeacons()
		{
			RoundManager round = RoundManager.Instance;
			if (round == null || _timerLabel == null)
			{
				return;
			}

			int total = round.Beacons.Count;
			int done = round.ActivatedBeaconCount;

			// Two moments the pips and the clock alone announce too quietly: a beacon landing, and
			// the Hunters being let off the leash.
			if (_lastBeaconCount >= 0 && done > _lastBeaconCount)
			{
				ShowBanner(done >= total ? "ALL BEACONS ACTIVATED" : "BEACON " + done + " / " + total,
					new Color(0.4f, 1f, 0.7f));
			}
			_lastBeaconCount = done;

			if (_wasInHeadstart && !round.InHeadstart && round.State == RoundState.Playing)
			{
				ShowBanner("THE HUNT IS ON", new Color(1f, 0.6f, 0.35f));
			}
			_wasInHeadstart = round.InHeadstart;

			if (total > 0)
			{
				EnsureBeaconPips(total);
				for (int i = 0; i < _beaconPips.Count; i++)
				{
					bool lit = i < done;
					_beaconPips[i].sprite = lit ? SlicklineShapes.Disc() : SlicklineShapes.Ring(64, 0.18f);
					_beaconPips[i].color = lit ? new Color(0.4f, 1f, 0.7f) : new Color(1f, 1f, 1f, 0.45f);
				}
				_beaconCaption.color = done >= total
					? new Color(0.4f, 1f, 0.7f)
					: new Color(1f, 1f, 1f, 0.55f);
			}

			// The headstart borrows the clock's slot: it is the one number both players need right
			// now, and stacking a second banner over the arena for ten seconds costs more than the
			// round timer briefly stepping aside.
			if (round.InHeadstart)
			{
				int headstart = Mathf.CeilToInt(round.HeadstartRemaining);
				_timerLabel.text = "HUNT IN 0:" + headstart.ToString("00");
				float headstartPulse = 0.7f + Mathf.Abs(Mathf.Sin(Time.time * 4f)) * 0.3f;
				_timerLabel.color = new Color(0.75f, 0.6f, 1f, headstartPulse);
				return;
			}

			int seconds = Mathf.CeilToInt(round.TimeRemaining);
			// An hour-plus value is not a real round - it is the self-test parking the clock
			// out of its own way - and "149:05" in every capture frame reads as a bug.
			_timerLabel.text = seconds > 3599 ? "" : (seconds / 60) + ":" + (seconds % 60).ToString("00");

			// The last half minute is the Slick's finish line and the Hunter's alarm.
			if (round.TimeRemaining <= 30f && round.State == RoundState.Playing)
			{
				float pulse = 0.6f + Mathf.Abs(Mathf.Sin(Time.time * 5f)) * 0.4f;
				_timerLabel.color = new Color(1f, 0.35f, 0.35f, pulse);
			}
			else
			{
				_timerLabel.color = Color.white;
			}
		}

		private void UpdatePerformance()
		{
			if (_performanceLabel == null || !_performanceLabel.enabled)
			{
				return;
			}

			_fpsAccumulator += Time.unscaledDeltaTime;
			_fpsFrames++;
			if (_fpsAccumulator >= 0.25f)
			{
				_fpsDisplay = _fpsFrames / _fpsAccumulator;
				_fpsAccumulator = 0f;
				_fpsFrames = 0;
			}

			int oilCells = OilField.Instance != null ? OilField.Instance.OilCellCount : 0;
			_performanceLabel.text = Mathf.RoundToInt(_fpsDisplay) + " FPS   OIL " + oilCells;
		}

		#endregion

		#region uGUI helpers

		private RectTransform CreateRect(string name, Transform parent, Vector2 anchorMin,
			Vector2 pivot, Vector2 anchoredPosition, Vector2 size)
		{
			GameObject go = new GameObject(name, typeof(RectTransform));
			RectTransform rect = (RectTransform)go.transform;
			rect.SetParent(parent, false);
			rect.anchorMin = anchorMin;
			rect.anchorMax = anchorMin;
			rect.pivot = pivot;
			rect.anchoredPosition = anchoredPosition;
			rect.sizeDelta = size;
			return rect;
		}

		private Text CreateText(RectTransform parent, string content, Vector2 anchor, Vector2 pivot,
			Vector2 anchoredPosition, Vector2 size, int fontSize, TextAnchor alignment, Color color)
		{
			RectTransform rect = CreateRect("Text_" + content, parent, anchor, pivot, anchoredPosition, size);
			Text text = rect.gameObject.AddComponent<Text>();
			text.font = _font;
			text.text = content;
			text.fontSize = fontSize;
			text.alignment = alignment;
			text.color = color;
			text.horizontalOverflow = HorizontalWrapMode.Overflow;
			text.verticalOverflow = VerticalWrapMode.Overflow;
			text.raycastTarget = false;

			// Every HUD label sits directly over the playfield now that the backing panels are
			// gone, so each one carries its own outline instead of relying on a dark rectangle.
			Outline outline = rect.gameObject.AddComponent<Outline>();
			outline.effectColor = new Color(0f, 0f, 0f, 0.85f);
			outline.effectDistance = new Vector2(1.5f, -1.5f);

			return text;
		}

		#endregion
	}
}
