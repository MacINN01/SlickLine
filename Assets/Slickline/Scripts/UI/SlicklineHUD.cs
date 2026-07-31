using System.Collections.Generic;
using UnityEngine;
using UnityEngine.UI;

namespace Slickline
{
	/// <summary>
	/// The whole in-game HUD, built in code on Awake.
	///
	/// **The layout follows the camera.** The camera now frames the fight far tighter than it used
	/// to and refuses to keep zooming out to hold everyone, so the HUD is organised around where the
	/// player is actually looking - the middle of the screen - rather than around the corners:
	///
	/// - **Over each character**: a floating name, health bar and one-word state. Health is the
	///   number you check mid-fight, so it sits on the thing it belongs to instead of in a corner
	///   your eyes leave the fight to read. It flashes on damage, which is also the hit feedback.
	/// - **Bottom corners**: the things you *press keys for* - the equipped weapon and its ammo (or
	///   the Slick's oil tank), and one cell per ability. These are consulted between fights, so the
	///   periphery is the right place for them.
	/// - **Top centre**: the round clock and beacon pips, the shared score.
	/// - **Screen edges**: markers for anything off frame. This is the other half of capping the
	///   zoom: the camera is allowed to lose a player or an objective now, so the HUD has to say
	///   which way they went.
	/// - **Top right**: the dim FPS / oil-cell readout, F3 to hide.
	///
	/// Built in code rather than authored as a prefab so the layout lives in version control as
	/// something a reviewer can read and diff. It uses uGUI Text with Unity's built-in font instead
	/// of TextMeshPro: TMP needs its Essential Resources imported into the project before any text
	/// renders, which is a silent failure waiting to happen on a fresh clone. Every label carries an
	/// Outline so it stays readable over the arena's lit floors.
	///
	/// The corner bars use the PostApocalypse pack's HP and Hunger frames, which are drawn with a
	/// transparent track window: the fill is a plain quad placed *behind* the frame, sized to the
	/// window, so the frame's own pixels mask its edges. The frames are drawn at an integer multiple
	/// of their native size because they are not 9-sliced and any other scale smears the pixel art.
	/// All sprites are optional - a missing one falls back to SlicklineShapes so a fresh clone
	/// without the art pack still gets a working HUD.
	///
	/// Everything screen-anchored sits under a safe-area rect so the layout survives a phone notch
	/// untouched. The floating tags and edge markers deliberately do *not*: they are positioned from
	/// projected world points, and clamped against the safe area by hand.
	/// </summary>
	public class SlicklineHUD : MonoBehaviour
	{
		[Header("Layout")]
		public Vector2 ReferenceResolution = new Vector2(1920f, 1080f);

		[Header("Warnings")]
		[Tooltip("Tank level below which the Slick's bar turns red and the status pulses.")]
		[Range(0f, 1f)] public float LowTankWarning01 = 0.2f;

		[Tooltip("Health fraction below which a floating tag turns red and pulses.")]
		[Range(0f, 1f)] public float LowHealthWarning01 = 0.3f;

		[Header("Floating tags")]
		[Tooltip("Height above the character the tag floats at, in world units along the arena's -Z 'up'. Roughly a head above the billboard.")]
		public float TagHeight = 2.6f;

		[Tooltip("Seconds a tag stays flashed after its owner takes damage.")]
		public float TagFlashDuration = 0.3f;

		[Header("Edge markers")]
		[Tooltip("Draw arrows at the screen edge for players and objectives that are off frame.")]
		public bool ShowEdgeMarkers = true;

		[Tooltip("Distance from the safe-area edge the markers sit at, in canvas units.")]
		public float EdgeMargin = 64f;

		[Tooltip("Extra clearance along the top edge only. The clock and the beacon pips own that strip, and a marker parked on top of them is unreadable in both directions.")]
		public float TopEdgeMargin = 150f;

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
		private static readonly Vector2 HealthFrameNative = new Vector2(55f, 12f);
		private static readonly Vector2 HealthWindowMin = new Vector2(14f / 55f, 4.5f / 12f);
		private static readonly Vector2 HealthWindowMax = new Vector2(52.7f / 55f, 7.5f / 12f);

		// Hunger frame: 50x13, window x 12..48, y rows 6..7.
		private const float TankFrameScale = 6f;
		private static readonly Vector2 TankFrameSize = new Vector2(50f, 13f) * TankFrameScale;
		private static readonly Vector2 TankWindowMin = new Vector2(13f / 50f, 5f / 13f);
		private static readonly Vector2 TankWindowMax = new Vector2(47.7f / 50f, 7f / 13f);

		private const float CellSize = 96f;
		private const float CellGap = 12f;

		// The floating tag wears the same HP frame as the old corner bar, at half its scale - still
		// an integer multiple, so the pixel art stays crisp. 165 canvas units wide is about a
		// character and a half at the reference resolution: readable, and narrow enough that two of
		// them in the middle of the playfield do not hide the fight they are reporting on.
		private const float TagFrameScale = 3f;
		private static readonly Vector2 TagBarSize = HealthFrameNative * TagFrameScale;
		private static readonly float TagWidth = HealthFrameNative.x * TagFrameScale;

		// Name row + bar + state row, plus a little air. What one tag has to be lifted by to clear
		// another completely.
		private const float TagStackHeight = 96f;

		// The footprint of a bottom-corner cluster, as a tag has to see it: the panel's own 560x260
		// plus the margin it sits at. A tag inside this column and below this line is drawn through
		// the ammo bar and the ability cells, so it gets lifted above them.
		private const float ClusterClearWidth = 588f;
		private const float ClusterClearHeight = 292f;

		// Same idea for the clock and the beacon pips at the top of the screen.
		private const float TopCenterClearWidth = 700f;
		private const float TopCenterClearHeight = 160f;

		private class PlayerPanel
		{
			public SlicklinePlayer Player;
			public RectTransform Root;
			public Text ResourceCaption;  // "FLAMETHROWER  [TAB]" or "OIL TANK"
			public Image ResourceFill;
			public Text ResourceLabel;    // "90 / 90" or "85%"
			public Text StatusLabel;      // one short word, hidden when everything is normal
			public List<AbilityCell> Cells = new List<AbilityCell>();
			public HunterWeapon Weapon;
			public SlickOil Oil;
			public OilTraction Traction;
			public SlickRegen Regen;

			public FloatingTag Tag;
			public float LastHealth = -1f;
			public float FlashRemaining;
		}

		/// <summary>
		/// The name / health / state cluster that follows a character around the screen. Its own
		/// class because it is positioned from a projected world point every frame and shares
		/// nothing with the corner layout but the helpers that build it.
		/// </summary>
		private class FloatingTag
		{
			public RectTransform Root;
			public Text NameLabel;
			public Image BarFill;
			public Text StateLabel;
		}

		private class AbilityCell
		{
			public SlicklineAbility Ability;
			public Image Background;
			public Color BackgroundBase;
			public Image CooldownSweep;
			public Text NameLabel;
			public Text CenterLabel;   // cooldown seconds while cooling, otherwise remaining charges
			public Text HintLabel;     // input hint, bottom of the cell
		}

		/// <summary>An arrow pinned to the screen edge, pointing at something off frame.</summary>
		private class EdgeMarker
		{
			public RectTransform Root;
			public Image Arrow;
			public Text Label;
		}

		private readonly List<PlayerPanel> _panels = new List<PlayerPanel>();
		private readonly List<EdgeMarker> _markers = new List<EdgeMarker>();
		private readonly List<Vector2> _placedTags = new List<Vector2>();
		private int _markersUsed;

		private RectTransform _safeArea;
		private RectTransform _worldLayer;
		private Text _timerLabel;
		private Text _beaconCaption;
		private readonly List<Image> _beaconPips = new List<Image>();
		private Text _performanceLabel;
		private Font _font;
		private Canvas _canvas;
		private Camera _camera;
		private AmmoTruck _truck;
		private bool _truckSearched;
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
			UpdateFloatingTags();
			UpdateEdgeMarkers();
			UpdateBeacons();
			UpdatePerformance();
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

			// Anything projected from the world lives here, anchored to the canvas' bottom-left
			// corner so a screen position converts to an anchored position by one divide. It is the
			// first child, so tags and markers draw *under* the screen-anchored furniture rather
			// than sliding over the clock.
			_worldLayer = CreateRect("WorldLayer", transform, Vector2.zero, Vector2.zero, Vector2.zero, Vector2.zero);

			// Everything screen-anchored hangs off this rect, whose anchors track Screen.safeArea.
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
				if (_panels[i].Tag != null && _panels[i].Tag.Root != null)
				{
					Destroy(_panels[i].Tag.Root.gameObject);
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
		/// One player's corner cluster: transparent (no backing panel - the arena stays visible),
		/// pinned to a bottom corner, laid out bottom-up from the ability cells. Health is not here
		/// any more; it floats over the character. What is left is the kit - what is equipped, how
		/// much of it is left, and what is off cooldown.
		/// </summary>
		private PlayerPanel BuildPanel(SlicklinePlayer player, bool leftSide)
		{
			PlayerPanel panel = new PlayerPanel
			{
				Player = player,
				Weapon = player.GetComponent<HunterWeapon>(),
				Oil = player.GetComponent<SlickOil>(),
				Traction = player.GetComponent<OilTraction>(),
				Regen = player.GetComponent<SlickRegen>()
			};

			Vector2 corner = leftSide ? new Vector2(0f, 0f) : new Vector2(1f, 0f);
			float direction = leftSide ? 1f : -1f;
			TextAnchor edgeAligned = leftSide ? TextAnchor.MiddleLeft : TextAnchor.MiddleRight;

			panel.Root = CreateRect("Panel_" + player.DisplayName, _safeArea, corner, corner,
				new Vector2(direction * 28f, 24f), new Vector2(560f, 260f));

			// Rows, bottom-up. x is measured from the screen-edge side of the cluster.
			const float cellsY = 0f;
			const float statusY = CellSize + 10f;
			const float tankY = statusY + 34f;
			float captionY = tankY + TankFrameSize.y - 4f;

			// Resource caption + bar. Ammo for the Hunter, oil tank for the Slick.
			panel.ResourceCaption = CreateText(panel.Root, "", corner, corner,
				new Vector2(direction * 4f, captionY), new Vector2(360f, 26f), 22, edgeAligned,
				player.RoleColor);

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

			panel.Tag = BuildFloatingTag(player);
			return panel;
		}

		/// <summary>
		/// The cluster that follows a character: role name, a thin health bar, and one word of state
		/// under it. Kept narrow and short on purpose - two of these are on screen at once and they
		/// sit in the middle of the playfield, so anything wider starts hiding the fight it is
		/// reporting on.
		/// </summary>
		private FloatingTag BuildFloatingTag(SlicklinePlayer player)
		{
			FloatingTag tag = new FloatingTag
			{
				Root = CreateRect("Tag_" + player.DisplayName, _worldLayer, Vector2.zero,
					new Vector2(0.5f, 0f), Vector2.zero, new Vector2(TagWidth, 90f))
			};

			tag.NameLabel = CreateText(tag.Root, player.DisplayName.ToUpperInvariant(),
				new Vector2(0.5f, 1f), new Vector2(0.5f, 1f), Vector2.zero,
				new Vector2(TagWidth, 26f), 20, TextAnchor.UpperCenter, player.RoleColor);

			// Same HP frame the corner bar used to wear, at half the scale. Centred rather than
			// mirrored, so it is built with the unflipped side of the shared helper.
			tag.BarFill = BuildFramedBar(tag.Root, "Health", new Vector2(0.5f, 1f), 1f,
				new Vector2(0f, -26f), TagBarSize, HealthFrameSprite, HealthWindowMin, HealthWindowMax,
				true, player.RoleColor);

			tag.StateLabel = CreateText(tag.Root, "", new Vector2(0.5f, 1f), new Vector2(0.5f, 1f),
				new Vector2(0f, -26f - TagBarSize.y - 2f), new Vector2(TagWidth + 120f, 24f), 18,
				TextAnchor.UpperCenter, Color.white);

			return tag;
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

		private AbilityCell BuildCell(RectTransform parent, SlicklineAbility ability, Vector2 corner,
			float direction, int index, float y)
		{
			RectTransform cellRoot = CreateRect("Cell_" + ability.AbilityLabel, parent, corner, corner,
				new Vector2(direction * index * (CellSize + CellGap), y), new Vector2(CellSize, CellSize));

			AbilityCell cell = new AbilityCell { Ability = ability };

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

				if (!player.IsAlive)
				{
					status = "ELIMINATED";
					statusColor = new Color(1f, 0.35f, 0.35f);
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

					cell.Background.color = ready
						? cell.BackgroundBase
						: cell.BackgroundBase * new Color(0.75f, 0.75f, 0.75f, 0.9f);
					cell.NameLabel.color = ready ? Color.white : new Color(1f, 1f, 1f, 0.55f);
					cell.HintLabel.color = ready
						? new Color(1f, 1f, 1f, 0.85f)
						: new Color(1f, 1f, 1f, 0.4f);
				}
			}
		}

		/// <summary>
		/// Projects each tag onto its character, then pushes apart any that would overlap.
		///
		/// The separation pass is not cosmetic. Two players standing next to each other is the most
		/// common thing that happens in this game, and it is exactly when both tags land on the same
		/// few pixels - so without this the HUD is least readable precisely when there is most to
		/// read. Tags are lifted rather than shifted sideways, because a tag has to stay over the
		/// character it belongs to for the colour coding to mean anything.
		/// </summary>
		private void PlaceTags(Camera camera)
		{
			// Bottom-up, so a tag is only ever lifted over one that has already been settled.
			_placedTags.Clear();

			for (int i = 0; i < _panels.Count; i++)
			{
				FloatingTag tag = _panels[i].Tag;
				SlicklinePlayer player = _panels[i].Player;
				if (tag == null || player == null)
				{
					continue;
				}

				// -Z is up out of the ground, so the tag floats above the billboard, not behind it.
				Vector3 head = new Vector3(player.Position.x, player.Position.y, -TagHeight);
				Vector2 point = Vector2.zero;
				bool onScreen = camera != null && TryCanvasPoint(camera, head, out point);

				if (tag.Root.gameObject.activeSelf != onScreen)
				{
					tag.Root.gameObject.SetActive(onScreen);
				}
				if (!onScreen)
				{
					continue;
				}

				float scale = Mathf.Max(0.0001f, _canvas.scaleFactor);
				float canvasWidth = Screen.width / scale;
				float canvasHeight = Screen.height / scale;
				point = KeepTagClear(point, canvasWidth, canvasHeight);

				for (int placed = 0; placed < _placedTags.Count; placed++)
				{
					Vector2 other = _placedTags[placed];
					if (Mathf.Abs(point.x - other.x) < TagWidth
					    && Mathf.Abs(point.y - other.y) < TagStackHeight)
					{
						point.y = other.y + TagStackHeight;
					}
				}

				// Stacking only ever lifts, so the top limit is re-applied after it.
				point.y = Mathf.Min(point.y, TagTopLimit(point.x, canvasWidth, canvasHeight));

				_placedTags.Add(point);
				tag.Root.anchoredPosition = point;
			}
		}

		/// <summary>
		/// Keeps a tag on screen and out of the corner clusters.
		///
		/// The lift is conditional on the tag being horizontally inside a cluster's column, so a
		/// player at the bottom of the frame in the *middle* of the screen keeps their tag exactly
		/// over their head - which is the common case, and the one worth protecting. Only a player
		/// pushed into a bottom corner gets a tag that has visibly detached, and a detached tag
		/// directly above the right character still reads correctly; a tag drawn through the ammo
		/// bar does not.
		/// </summary>
		private Vector2 KeepTagClear(Vector2 point, float canvasWidth, float canvasHeight)
		{
			float halfWidth = TagWidth * 0.5f + 8f;
			point.x = Mathf.Clamp(point.x, halfWidth, Mathf.Max(halfWidth, canvasWidth - halfWidth));
			point.y = Mathf.Clamp(point.y, 8f, TagTopLimit(point.x, canvasWidth, canvasHeight));

			bool overCluster = point.x < ClusterClearWidth || point.x > canvasWidth - ClusterClearWidth;
			if (overCluster && point.y < ClusterClearHeight)
			{
				point.y = ClusterClearHeight;
			}

			return point;
		}

		/// <summary>
		/// How high a tag may go. Lower in the middle of the screen than at the sides, because the
		/// clock and the beacon pips own that strip - the same rule as the bottom corners, applied
		/// to the one other place the HUD has furniture.
		/// </summary>
		private float TagTopLimit(float x, float canvasWidth, float canvasHeight)
		{
			float limit = canvasHeight - TagStackHeight - 8f;
			if (Mathf.Abs(x - canvasWidth * 0.5f) < TopCenterClearWidth * 0.5f)
			{
				limit = Mathf.Min(limit, canvasHeight - TopCenterClearHeight - TagStackHeight);
			}
			return Mathf.Max(8f, limit);
		}

		/// <summary>
		/// Refreshes what each tag says. Health lives here, so this is also where a hit is noticed:
		/// the tag flashes white and the bar goes red under <see cref="LowHealthWarning01"/>, which
		/// puts both pieces of damage feedback in the same place as the character taking it.
		/// </summary>
		private void UpdateFloatingTags()
		{
			Camera camera = ResolveCamera();
			PlaceTags(camera);

			for (int i = 0; i < _panels.Count; i++)
			{
				PlayerPanel panel = _panels[i];
				FloatingTag tag = panel.Tag;
				if (tag == null || panel.Player == null || !tag.Root.gameObject.activeSelf)
				{
					continue;
				}

				SlicklinePlayer player = panel.Player;

				float fraction = 0f;
				if (player.Health != null)
				{
					float maximum = Mathf.Max(1f, player.Health.MaximumHealth);
					float current = Mathf.Max(0f, player.Health.CurrentHealth);
					fraction = player.IsAlive ? current / maximum : 0f;

					// Polled rather than event-driven for the same reason SlicklinePlayer polls it:
					// the engine's Health raises OnHit for some damage paths only.
					if (panel.LastHealth >= 0f && current < panel.LastHealth - 0.01f)
					{
						panel.FlashRemaining = TagFlashDuration;
					}
					panel.LastHealth = current;
				}

				panel.FlashRemaining = Mathf.Max(0f, panel.FlashRemaining - Time.deltaTime);
				float flash = TagFlashDuration <= 0f ? 0f : panel.FlashRemaining / TagFlashDuration;

				tag.BarFill.fillAmount = fraction;

				Color barColor = player.RoleColor;
				bool healing = panel.Regen != null && panel.Regen.IsHealing && player.IsAlive;
				if (healing)
				{
					// The bar breathes green while regen is running, so a Hunter watching the
					// Slick's tag can see the oil doing its work.
					barColor = Color.Lerp(player.RoleColor, new Color(0.45f, 1f, 0.6f),
						0.4f + 0.25f * Mathf.Sin(Time.time * 6f));
				}
				else if (fraction <= LowHealthWarning01 && player.IsAlive)
				{
					barColor = Color.Lerp(new Color(1f, 0.28f, 0.3f), player.RoleColor,
						0.25f + 0.25f * Mathf.Sin(Time.time * 7f));
				}
				tag.BarFill.color = Color.Lerp(barColor, Color.white, flash);

				string state = "";
				Color stateColor = Color.white;
				if (!player.IsAlive)
				{
					state = "ELIMINATED";
					stateColor = new Color(1f, 0.35f, 0.35f);
				}
				else if (panel.Oil != null && panel.Oil.IsOnOil)
				{
					state = healing ? "HEALING" : "IN OIL";
					stateColor = new Color(0.55f, 1f, 0.75f, 0.9f);
				}
				else if (panel.Traction != null && panel.Traction.IsOnOil)
				{
					state = "SLIPPING";
					stateColor = new Color(1f, 0.85f, 0.4f, 0.9f);
				}

				if (tag.StateLabel.text != state)
				{
					tag.StateLabel.text = state;
				}
				tag.StateLabel.color = stateColor;
				tag.NameLabel.color = Color.Lerp(player.RoleColor, Color.white, flash);
			}
		}

		/// <summary>
		/// Arrows at the screen edge for everything worth chasing that is currently off frame: the
		/// two players, every beacon still to be taken, and the ammo truck once the Hunter is
		/// running dry. Markers are pooled and re-tinted rather than rebuilt, because what is off
		/// screen changes several times a second.
		/// </summary>
		private void UpdateEdgeMarkers()
		{
			_markersUsed = 0;

			if (ShowEdgeMarkers)
			{
				Camera camera = ResolveCamera();
				RoundManager round = RoundManager.Instance;
				if (camera != null && round != null)
				{
					// Players hand off between the two systems rather than being drawn by both: a
					// player whose floating tag is on screen is one you can see, and an arrow
					// pointing at someone you can see is noise. The tag going away is exactly the
					// moment the arrow is needed, so the tag's own visibility is the switch.
					for (int i = 0; i < _panels.Count; i++)
					{
						SlicklinePlayer player = _panels[i].Player;
						FloatingTag tag = _panels[i].Tag;
						if (player == null || !player.IsAlive
						    || (tag != null && tag.Root.gameObject.activeSelf))
						{
							continue;
						}

						PlaceMarker(camera, player.Position, TagHeight * 0.5f, player.RoleColor,
							player.DisplayName.ToUpperInvariant());
					}

					for (int i = 0; i < round.Beacons.Count; i++)
					{
						Beacon beacon = round.Beacons[i];
						if (beacon == null || beacon.IsActivated)
						{
							continue;
						}
						// Beacons and the truck are flat on the floor, so their own ground point is
						// exactly what should be pointed at.
						PlaceMarker(camera, beacon.transform.position, 0f,
							new Color(0.55f, 0.78f, 0.95f, 0.9f), "BEACON");
					}

					PlaceTruckMarker(camera, round);
				}
			}

			// Anything the frame did not need this time is parked rather than destroyed.
			for (int i = _markersUsed; i < _markers.Count; i++)
			{
				if (_markers[i].Root.gameObject.activeSelf)
				{
					_markers[i].Root.gameObject.SetActive(false);
				}
			}
		}

		/// <summary>
		/// The truck only earns a marker once the Hunter needs it - a permanent arrow to a resupply
		/// point is furniture, and the player stops seeing furniture.
		/// </summary>
		private void PlaceTruckMarker(Camera camera, RoundManager round)
		{
			HunterWeapon weapon = null;
			for (int i = 0; i < _panels.Count && weapon == null; i++)
			{
				if (_panels[i].Weapon != null && _panels[i].Player != null && _panels[i].Player.IsAlive)
				{
					weapon = _panels[i].Weapon;
				}
			}

			if (weapon == null)
			{
				return;
			}

			float fraction = weapon.CurrentAmmo / Mathf.Max(1f, weapon.MaximumAmmo);
			if (fraction > 0.25f)
			{
				return;
			}

			AmmoTruck truck = FindTruck();
			if (truck != null)
			{
				PlaceMarker(camera, truck.transform.position, 0f,
					new Color(0.6f, 0.9f, 0.5f, 0.95f), "AMMO");
			}
		}

		/// <summary>
		/// The truck never moves and there is exactly one, so it is found once. The searched flag is
		/// the point: without it a scene with no truck runs a FindObjectOfType every frame the
		/// Hunter is low on ammo.
		/// </summary>
		private AmmoTruck FindTruck()
		{
			if (!_truckSearched)
			{
				_truck = FindObjectOfType<AmmoTruck>();
				_truckSearched = true;
			}
			return _truck;
		}

		/// <summary>
		/// Projects a world point and, if it lands outside the safe area, pins an arrow to the edge
		/// pointing at it. On-screen targets take no marker at all - the arena already shows them.
		/// </summary>
		private void PlaceMarker(Camera camera, Vector2 worldPosition, float height, Color color,
			string label)
		{
			// -Z is up out of the ground, so a positive height lifts the tested point off the floor.
			Vector3 point = new Vector3(worldPosition.x, worldPosition.y, -height);
			Vector3 screen = camera.WorldToScreenPoint(point);

			// Behind the camera the projection mirrors through the origin, so a target behind you
			// would otherwise be marked on exactly the wrong side.
			if (screen.z < 0f)
			{
				screen.x = Screen.width - screen.x;
				screen.y = Screen.height - screen.y;
			}

			Rect safe = Screen.safeArea;
			bool inside = screen.z > 0f
			              && screen.x >= safe.xMin && screen.x <= safe.xMax
			              && screen.y >= safe.yMin && screen.y <= safe.yMax;
			if (inside)
			{
				return;
			}

			float scale = Mathf.Max(0.0001f, _canvas.scaleFactor);
			Vector2 center = new Vector2(safe.center.x, safe.center.y) / scale;
			Vector2 target = new Vector2(screen.x, screen.y) / scale;

			float minX = safe.xMin / scale + EdgeMargin;
			float maxX = safe.xMax / scale - EdgeMargin;
			float minY = safe.yMin / scale + EdgeMargin;
			float maxY = safe.yMax / scale - Mathf.Max(EdgeMargin, TopEdgeMargin);
			if (minX > maxX || minY > maxY)
			{
				return;
			}

			// Walk from the centre toward the target and stop at the first edge crossed. Clamping
			// each axis on its own would slide a marker along the wrong wall for shallow angles.
			Vector2 direction = target - center;
			if (direction.sqrMagnitude < 0.0001f)
			{
				return;
			}

			float travel = float.MaxValue;
			if (Mathf.Abs(direction.x) > 0.0001f)
			{
				float bound = direction.x > 0f ? maxX : minX;
				travel = Mathf.Min(travel, (bound - center.x) / direction.x);
			}
			if (Mathf.Abs(direction.y) > 0.0001f)
			{
				float bound = direction.y > 0f ? maxY : minY;
				travel = Mathf.Min(travel, (bound - center.y) / direction.y);
			}
			if (travel <= 0f || travel == float.MaxValue)
			{
				return;
			}

			EdgeMarker marker = TakeMarker();
			marker.Root.anchoredPosition = center + direction * travel;
			marker.Arrow.color = color;
			marker.Arrow.rectTransform.localRotation =
				Quaternion.Euler(0f, 0f, Mathf.Atan2(direction.y, direction.x) * Mathf.Rad2Deg);
			marker.Label.color = new Color(color.r, color.g, color.b, 0.9f);
			if (marker.Label.text != label)
			{
				marker.Label.text = label;
			}
		}

		private EdgeMarker TakeMarker()
		{
			while (_markers.Count <= _markersUsed)
			{
				_markers.Add(BuildMarker(_markers.Count));
			}

			EdgeMarker marker = _markers[_markersUsed++];
			if (!marker.Root.gameObject.activeSelf)
			{
				marker.Root.gameObject.SetActive(true);
			}
			return marker;
		}

		private EdgeMarker BuildMarker(int index)
		{
			EdgeMarker marker = new EdgeMarker
			{
				Root = CreateRect("EdgeMarker" + index, _worldLayer, Vector2.zero,
					new Vector2(0.5f, 0.5f), Vector2.zero, new Vector2(56f, 56f))
			};

			RectTransform arrow = CreateRect("Arrow", marker.Root, new Vector2(0.5f, 0.5f),
				new Vector2(0.5f, 0.5f), Vector2.zero, new Vector2(46f, 34f));
			marker.Arrow = arrow.gameObject.AddComponent<Image>();
			marker.Arrow.sprite = SlicklineShapes.Arrow();
			marker.Arrow.raycastTarget = false;

			// Under the arrow and never rotated, so the word stays upright whichever edge the
			// marker is pinned to.
			marker.Label = CreateText(marker.Root, "", new Vector2(0.5f, 0f), new Vector2(0.5f, 1f),
				new Vector2(0f, -6f), new Vector2(220f, 22f), 16, TextAnchor.UpperCenter, Color.white);

			return marker;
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

		#region Projection helpers

		private Camera ResolveCamera()
		{
			if (_camera == null)
			{
				_camera = Camera.main;
			}
			return _camera;
		}

		/// <summary>
		/// World point to a position in this canvas' own units. The canvas is a screen-space overlay,
		/// so the conversion is the scale factor and nothing else - no RectTransformUtility call and
		/// no camera argument, both of which are only needed for camera-space canvases.
		/// </summary>
		private bool TryCanvasPoint(Camera camera, Vector3 world, out Vector2 canvasPoint)
		{
			Vector3 screen = camera.WorldToScreenPoint(world);
			canvasPoint = Vector2.zero;
			if (screen.z <= 0f)
			{
				return false;
			}

			// Strictly on screen. The edge markers take over the moment this returns false, so any
			// tolerance here is a window where a player has both a tag and an arrow - and a tag
			// clamped into view for an owner who is off screen points at the wrong place anyway.
			if (screen.x < 0f || screen.x > Screen.width
			                  || screen.y < 0f || screen.y > Screen.height)
			{
				return false;
			}

			float scale = Mathf.Max(0.0001f, _canvas.scaleFactor);
			canvasPoint = new Vector2(screen.x, screen.y) / scale;
			return true;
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
