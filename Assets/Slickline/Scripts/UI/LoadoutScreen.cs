using System.Collections.Generic;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.UI;

namespace Slickline
{
	/// <summary>
	/// The pre-round loadout screen: the Hunter picks a weapon and a gadget, then starts.
	///
	/// Built in code on its own canvas, the same way RoundEndScreen is, and for the same reason -
	/// the layout stays readable in version control instead of living in a prefab nobody can diff.
	/// It sits at sorting order 90, below the end screen's 100, because the two can never be up at
	/// once and the end screen should win if that assumption ever breaks.
	///
	/// Every option is real content that already exists. The Slick column is deliberately shown as
	/// a fixed kit rather than hidden: the doc gives the Slick three abilities on cooldowns and no
	/// choices, and a screen that quietly only serves one player invites the other to look for the
	/// controls that would have been theirs.
	///
	/// The art layer: chips carry generated pixel icons, each column opens with a role portrait,
	/// and the text runs in VT323 (body) and 8-BIT WONDER (headings) instead of the builtin font.
	/// Weapon stats are drawn twice - once as the exact line, once as three comparison bars - so
	/// a pick can be made from across the couch without reading numbers. All motion on this screen
	/// runs on unscaled time, because the screen itself holds the game at timeScale 0.
	/// </summary>
	public class LoadoutScreen : MonoBehaviour
	{
		private enum Row
		{
			Weapon,
			Gadget,
			/// <summary>Who drives the Slick: the second player, or the bot.</summary>
			Opponent
		}

		[Header("Colours")]
		public Color HunterColor = new Color(1f, 0.45f, 0.2f);
		public Color SlickColor = new Color(0.55f, 0.42f, 0.95f);

		[Tooltip("Starts the round from the keyboard, so the screen isn't mouse-only.")]
		public KeyCode StartKey = KeyCode.Return;

		[Header("Art")]
		[Tooltip("Framed panel behind each column. The PostApocalypse pack's inventory window, 9-sliced by the art importer; null falls back to a plain square.")]
		public Sprite PanelSprite;

		[Tooltip("An unselected option chip. The pack's own inventory slot.")]
		public Sprite ChipSprite;

		[Tooltip("A selected option chip. The pack ships a matching 'chosen' state for the slot, which is a far stronger read than tinting the normal one.")]
		public Sprite ChipSelectedSprite;

		[Tooltip("The start button. The pack's blank main-menu button, so it can carry its own label.")]
		public Sprite ButtonSprite;

		[Tooltip("The same button, pressed. Wired to the Button's pressed sprite state.")]
		public Sprite ButtonPressedSprite;

		[Tooltip("Tick drawn on the selected chip.")]
		public Sprite CheckIcon;

		[Tooltip("Scales the 9-slice borders down. The pack is drawn at 16 px per unit and the canvas references 100, so a raw border renders about six times its authored thickness - enough to swallow a 54px chip whole.")]
		public float BorderScale = 3f;

		[Header("Fonts")]
		[Tooltip("Body font. VT323, an OFL terminal face that reads like the pixel art it sits on. Null falls back to the builtin font.")]
		public Font PixelFont;

		[Tooltip("Heading font for the title, role names and the start button. 8-BIT WONDER, which already ships with the engine's demos.")]
		public Font TitleFont;

		[Header("Loadout art")]
		[Tooltip("Full-screen backdrop. Generated: dark asphalt, oil pools, vignette.")]
		public Sprite BackgroundSprite;

		[Tooltip("Hunter bust for the column header.")]
		public Sprite HunterPortrait;

		[Tooltip("Slick blob for the column header.")]
		public Sprite SlickPortrait;

		[Tooltip("One icon per weapon, in catalogue order: Flamethrower, Scatter Gun, Harpoon Gun.")]
		public Sprite[] WeaponIcons;

		[Tooltip("One icon per gadget, in GadgetKind order: Motion Sensor, Dragline, Oil Burner.")]
		public Sprite[] GadgetIcons;

		public Sprite Player2Icon;
		public Sprite BotIcon;
		public Sprite BurstIcon;
		public Sprite ChargeIcon;
		public Sprite OilTankIcon;

		public static LoadoutScreen Instance { get; private set; }

		public bool IsOpen { get; private set; }

		private class Chip
		{
			public Button Button;
			public Image Image;
			public Image Icon;
			public Image Check;
			public Text Label;
			public RectTransform Rect;
			public Row Row;
			public int Value;
		}

		/// <summary>A labelled comparison bar. Refresh sets Target; Update eases the fill onto it.</summary>
		private class StatBar
		{
			public Image Fill;
			public float Target;
		}

		/// <summary>
		/// Draws a pixel-art sprite as a 9-slice at a sane border thickness.
		///
		/// The pack is authored at 16 pixels per unit and the canvas references 100, so uGUI scales
		/// every border by about six before drawing it. On a 250x54 chip that turns a 5px frame into
		/// a 31px one and the two ends meet in the middle. pixelsPerUnitMultiplier divides it back
		/// down, which is the only knob that changes border thickness without touching the asset.
		/// </summary>
		private void ApplySlicedSprite(Image image, Sprite sprite)
		{
			if (sprite == null)
			{
				image.sprite = SlicklineShapes.Square();
				image.type = Image.Type.Simple;
				return;
			}

			image.sprite = sprite;
			image.type = Image.Type.Sliced;
			image.pixelsPerUnitMultiplier = Mathf.Max(0.01f, BorderScale);
		}

		private readonly List<Chip> _chips = new List<Chip>(8);
		private readonly List<StatBar> _bars = new List<StatBar>(3);
		private GameObject _root;
		private Font _font;
		private Font _titleFont;
		private Text _primaryStat;
		private Text _gadgetStat;
		private Text _opponentStat;
		private Text _summary;
		private HunterWeapon _weapon;
		private SlicklinePlayer _hunter;
		private Button _startButton;
		private bool _hasOpenedOnce;

		// Animation state. Everything here is cosmetic: base positions the slide-in returns to,
		// and timestamps the easing runs off. All timed against unscaled time.
		private CanvasGroup _fade;
		private RectTransform _titleGroup;
		private RectTransform _hunterColumn;
		private RectTransform _slickColumn;
		private RectTransform _startRect;
		private RectTransform _slickPortraitRect;
		private Vector2 _slickPortraitHome;
		private float _openedAt;
		private Chip _poppedChip;
		private float _popStartedAt;

		private const float ColumnX = 470f;
		private const float TitleY = 420f;

		/// <summary>The start button, so the self-test can hit-test a real, clickable target.</summary>
		public Button StartButton => _startButton;

		private void Awake()
		{
			Instance = this;

			Font builtin = Resources.GetBuiltinResource<Font>("LegacyRuntime.ttf");
			if (builtin == null)
			{
				builtin = Resources.GetBuiltinResource<Font>("Arial.ttf");
			}

			_font = PixelFont != null ? PixelFont : builtin;
			_titleFont = TitleFont != null ? TitleFont : _font;
		}

		private void OnDestroy()
		{
			if (Instance == this)
			{
				Instance = null;
			}
		}

		private void Update()
		{
			if (!_hasOpenedOnce)
			{
				TryOpenOnce();
				return;
			}

			if (!IsOpen)
			{
				return;
			}

			Animate();

			// Unscaled, because the screen holds the game at timeScale 0 while it is up.
			if (Input.GetKeyDown(StartKey))
			{
				Close(apply: true);
			}
		}

		/// <summary>
		/// Opens on the first frame where the Hunter has registered itself. Players register in
		/// their own Start and Unity gives no ordering guarantee against this one, so waiting for
		/// the player is more reliable than assuming it exists - the same lesson the HUD's lazy
		/// panel build already learned.
		/// </summary>
		private void TryOpenOnce()
		{
			if (!ResolveHunter())
			{
				return;
			}

			_hasOpenedOnce = true;

			// The self-test drives the game with no one at the keyboard, so a modal screen waiting
			// for a click would hang it forever. It opens the screen itself when it wants to look
			// at it (see SlicklineDemoCapture.Phase_Loadout).
			if (IsCaptureRun())
			{
				return;
			}

			Open();
		}

		private bool ResolveHunter()
		{
			RoundManager round = RoundManager.Instance;
			if (round == null)
			{
				return false;
			}

			for (int i = 0; i < round.PlayerCount; i++)
			{
				SlicklinePlayer player = round.GetPlayer(i);
				if (player != null && player.Role == PlayerRole.Hunter)
				{
					_hunter = player;
					_weapon = player.GetComponent<HunterWeapon>();
					return true;
				}
			}

			return false;
		}

		public static bool IsCaptureRun()
		{
			string[] args = System.Environment.GetCommandLineArgs();
			for (int i = 0; i < args.Length; i++)
			{
				if (args[i] == "--capture")
				{
					return true;
				}
			}
			return false;
		}

		#region Open / close

		public void Open()
		{
			if (IsOpen)
			{
				return;
			}

			if (_hunter == null)
			{
				ResolveHunter();
			}

			if (_root == null)
			{
				Build();
			}

			IsOpen = true;
			_root.SetActive(true);
			_hasOpenedOnce = true;
			_openedAt = Time.unscaledTime;

			// A chip caught mid-pop when the screen closed would reopen at its overshoot scale.
			_poppedChip = null;
			for (int i = 0; i < _chips.Count; i++)
			{
				_chips[i].Rect.localScale = Vector3.one;
			}

			ShowHUD(false);

			// Frozen twice over on purpose: timeScale stops the world (oil creep, beacon channels,
			// cooldowns), and Freeze stops the characters answering input, so a player mashing keys
			// during the pick cannot spend an ability the moment the round starts.
			Time.timeScale = 0f;
			FreezePlayers(true);

			Refresh();

			// The bars ease onto their targets; on open they should already be there rather than
			// growing out of nothing a frame after the slide-in starts.
			for (int i = 0; i < _bars.Count; i++)
			{
				_bars[i].Fill.fillAmount = _bars[i].Target;
			}

			SelectFirstChip();
		}

		/// <summary>
		/// Hands the EventSystem something to start from, which is what turns the chips into a
		/// keyboard- and gamepad-navigable menu instead of a mouse-only one: uGUI's directional
		/// navigation does nothing until something is selected. Paired with the "Horizontal" and
		/// "Vertical" axes the project setup now defines - without those the input module cannot
		/// even activate, and nothing on this screen responds to anything at all.
		/// </summary>
		private void SelectFirstChip()
		{
			EventSystem events = EventSystem.current;
			if (events == null || _chips.Count == 0)
			{
				return;
			}

			for (int i = 0; i < _chips.Count; i++)
			{
				if (_chips[i].Button.interactable)
				{
					events.SetSelectedGameObject(_chips[i].Button.gameObject);
					return;
				}
			}
		}

		/// <summary>
		/// Closes the screen. `apply` is false only for the self-test, which opens the screen to
		/// photograph it and must not commit a kit that would delete the gadget a later phase tests.
		/// </summary>
		public void Close(bool apply)
		{
			if (apply)
			{
				HunterLoadout.ApplyTo(_hunter);
				ApplyOpponentMode();

				// The HUD draws a chip per enabled ability and a name per carried weapon, and
				// applying a kit changes both. Without a rebuild the bar still advertises the
				// gadget the player just dropped.
				SlicklineHUD hud = FindObjectOfType<SlicklineHUD>();
				if (hud != null)
				{
					hud.RebuildPanels();
				}
			}

			IsOpen = false;
			if (_root != null)
			{
				_root.SetActive(false);
			}

			// Drop the selection on the way out. uGUI clears it anyway when the object is disabled,
			// but doing it explicitly means nothing is left selected for a stray Submit to activate
			// once the round is running.
			if (EventSystem.current != null)
			{
				EventSystem.current.SetSelectedGameObject(null);
			}

			ShowHUD(true);
			Time.timeScale = 1f;
			FreezePlayers(false);
		}

		/// <summary>
		/// Hands the Slick to the bot when BOT was picked. Runs on the applying close, before the
		/// HUD rebuild, so the rebuilt panel already carries the bot's name and hints. Restart
		/// reloads the scene and reopens this screen, so the choice re-applies itself every round.
		/// </summary>
		private void ApplyOpponentMode()
		{
			if (!MatchMode.SoloVsBot)
			{
				return;
			}

			RoundManager round = RoundManager.Instance;
			if (round == null)
			{
				return;
			}

			for (int i = 0; i < round.PlayerCount; i++)
			{
				SlicklinePlayer player = round.GetPlayer(i);
				if (player != null && player.Role == PlayerRole.Slick)
				{
					SlickAI.Activate(player);
				}
			}
		}

		/// <summary>
		/// Hides the in-game HUD behind this screen by switching its canvas off rather than the
		/// object: the HUD builds its panels lazily in Update, and disabling the GameObject would
		/// stop that happening while the loadout screen is up.
		/// </summary>
		private void ShowHUD(bool visible)
		{
			SlicklineHUD hud = FindObjectOfType<SlicklineHUD>();
			Canvas canvas = hud != null ? hud.GetComponent<Canvas>() : null;
			if (canvas != null)
			{
				canvas.enabled = visible;
			}
		}

		private void FreezePlayers(bool frozen)
		{
			RoundManager round = RoundManager.Instance;
			if (round == null)
			{
				return;
			}

			for (int i = 0; i < round.PlayerCount; i++)
			{
				SlicklinePlayer player = round.GetPlayer(i);
				if (player == null || player.Character == null || !player.IsAlive)
				{
					continue;
				}

				if (frozen)
				{
					player.Character.Freeze();
				}
				else
				{
					player.Character.UnFreeze();
				}
			}
		}

		#endregion

		#region Animation

		/// <summary>
		/// The screen's whole motion pass, one call per frame while open. Deliberately all
		/// fire-and-forget maths off timestamps - no tweening state to leak when the screen closes
		/// mid-animation, and nothing here can touch gameplay because gameplay is frozen.
		/// </summary>
		private void Animate()
		{
			float sinceOpen = Time.unscaledTime - _openedAt;

			// Fade + slide-in, ~a third of a second, cubic ease-out.
			float k = Mathf.Clamp01(sinceOpen / 0.35f);
			float ease = 1f - (1f - k) * (1f - k) * (1f - k);

			if (_fade != null)
			{
				_fade.alpha = Mathf.Clamp01(sinceOpen / 0.22f);
			}
			if (_hunterColumn != null)
			{
				_hunterColumn.anchoredPosition = new Vector2(-ColumnX - 70f * (1f - ease), 330f);
			}
			if (_slickColumn != null)
			{
				_slickColumn.anchoredPosition = new Vector2(ColumnX + 70f * (1f - ease), 330f);
			}
			if (_titleGroup != null)
			{
				_titleGroup.anchoredPosition = new Vector2(0f, TitleY + 26f * (1f - ease));
			}

			// The start button breathes so the "you are done here" control reads as live.
			if (_startRect != null)
			{
				float pulse = 1f + 0.02f * Mathf.Sin(Time.unscaledTime * 3.2f);
				_startRect.localScale = new Vector3(pulse, pulse, 1f);
			}

			// The Slick portrait floats. The Hunter holds still - discipline against appetite.
			if (_slickPortraitRect != null)
			{
				_slickPortraitRect.anchoredPosition =
					_slickPortraitHome + new Vector2(0f, 3.5f * Mathf.Sin(Time.unscaledTime * 1.7f));
			}

			// A clicked chip lands with a small overshoot pop.
			if (_poppedChip != null)
			{
				float pop = Mathf.Clamp01((Time.unscaledTime - _popStartedAt) / 0.14f);
				float scale = 1f + 0.1f * (1f - pop) * Mathf.Sin(pop * Mathf.PI * 0.5f + 1f);
				_poppedChip.Rect.localScale = new Vector3(scale, scale, 1f);
				if (pop >= 1f)
				{
					_poppedChip.Rect.localScale = Vector3.one;
					_poppedChip = null;
				}
			}

			// Comparison bars chase their targets instead of snapping, so switching weapons reads
			// as "this one has more of that" rather than a redraw.
			for (int i = 0; i < _bars.Count; i++)
			{
				StatBar bar = _bars[i];
				bar.Fill.fillAmount =
					Mathf.MoveTowards(bar.Fill.fillAmount, bar.Target, Time.unscaledDeltaTime * 2.8f);
			}
		}

		#endregion

		#region Selection

		private void Select(Row row, int value)
		{
			switch (row)
			{
				case Row.Weapon:
					HunterLoadout.Weapon = value;
					break;

				case Row.Gadget:
					HunterLoadout.Gadget = (HunterLoadout.GadgetKind)value;
					break;

				case Row.Opponent:
					MatchMode.SoloVsBot = value == 1;
					break;
			}

			Refresh();
		}

		public void Refresh()
		{
			for (int i = 0; i < _chips.Count; i++)
			{
				Chip chip = _chips[i];
				bool selected = IsSelected(chip);
				// Nothing is unavailable any more: with one weapon slot there is no illegal pair to
				// grey out. Kept as a flag rather than deleted because the dimmed state is still the
				// right answer the moment a rule like "carry two, second one costs ammo" appears.
				bool available = true;

				chip.Button.interactable = available;

				// The pack draws its own selected slot, so selection is a different frame rather
				// than the same frame in a different colour. That is the whole reason to use art
				// instead of tinted rectangles.
				Sprite wanted = selected && ChipSelectedSprite != null ? ChipSelectedSprite : ChipSprite;
				if (wanted != null && chip.Image.sprite != wanted)
				{
					chip.Image.sprite = wanted;
				}

				// The frames carry their own colour, so tinting is only used to say "you cannot pick
				// this" - a dim, desaturated slot - and otherwise left at white.
				chip.Image.color = available
					? (selected ? Color.white : new Color(0.82f, 0.82f, 0.86f))
					: new Color(0.45f, 0.45f, 0.5f, 0.6f);

				chip.Label.color = selected
					? new Color(1f, 0.93f, 0.78f)
					: new Color(1f, 1f, 1f, available ? 0.8f : 0.3f);

				if (chip.Icon != null)
				{
					chip.Icon.color = selected
						? Color.white
						: new Color(1f, 1f, 1f, 0.72f);
				}

				if (chip.Check != null)
				{
					chip.Check.enabled = selected;
					chip.Check.color = Color.white;
				}
			}

			_primaryStat.text = DescribeWeapon(HunterLoadout.Weapon);
			_gadgetStat.text = DescribeGadget(HunterLoadout.Gadget);
			RefreshBars(HunterLoadout.Weapon);
			if (_opponentStat != null)
			{
				_opponentStat.text = MatchMode.SoloVsBot
					? "THE BOT DRIVES THE SLICK - PLAY THE HUNTER SOLO"
					: "SECOND PLAYER   |   ARROWS TO MOVE   |   RIGHT-SIDE KEYS";
			}
			_summary.text = HunterLoadout.Describe(_weapon);
		}

		private bool IsSelected(Chip chip)
		{
			switch (chip.Row)
			{
				case Row.Weapon: return HunterLoadout.Weapon == chip.Value;
				case Row.Gadget: return (int)HunterLoadout.Gadget == chip.Value;
				case Row.Opponent: return (MatchMode.SoloVsBot ? 1 : 0) == chip.Value;
				default: return false;
			}
		}

		/// <summary>
		/// The one line that turns a pair of toggles into an editor: what the pick actually costs
		/// and does, read off the same WeaponMode the weapon fires with, so it can never drift out
		/// of date the way a hand-written blurb would.
		/// </summary>
		private string DescribeWeapon(int index)
		{
			if (index == HunterLoadout.NoWeapon)
			{
				return "SECOND SLOT EMPTY - NO WEAPON SWITCH";
			}
			if (_weapon == null || index < 0 || index >= _weapon.Modes.Length)
			{
				return "";
			}

			HunterWeapon.WeaponMode mode = _weapon.Modes[index];

			// A continuous weapon is honestly described by damage per second; a 4-round semi-auto
			// is not. The scatter gun's sustained rate reads as 129 DPS, which is true for about a
			// second and a half and then it is empty - damage per shot is the number a player
			// actually decides with.
			string damage = mode.Kind == HunterWeapon.WeaponKind.Cone
				? Mathf.RoundToInt(mode.Damage / Mathf.Max(0.01f, mode.TimeBetweenUses)) + " DPS"
				: Mathf.RoundToInt(mode.Damage * mode.PelletCount) + " PER SHOT";

			string oil = mode.BurnsOil
				? "BURNS OIL TO " + (mode.Range * mode.BurnRange01).ToString("F1") + "m"
				: (mode.ImpactBurnRadius > 0f
					? "SCRUBS " + mode.ImpactBurnRadius.ToString("F1") + "m ON HIT"
					: "NO OIL DAMAGE");

			return "RANGE " + mode.Range.ToString("F1") + "m   |   " + damage +
			       "   |   AMMO " + mode.AmmoCapacity + "   |   " + oil;
		}

		/// <summary>
		/// Targets for the three comparison bars, normalised against the catalogue so the longest
		/// reach, hardest hit and best scrub each fill their bar exactly once. Same numbers the
		/// stat line prints - range, the damage figure, oil clearing - just made comparable at a
		/// glance.
		/// </summary>
		private void RefreshBars(int index)
		{
			if (_bars.Count < 3)
			{
				return;
			}

			if (_weapon == null || index < 0 || index >= _weapon.Modes.Length)
			{
				_bars[0].Target = 0f;
				_bars[1].Target = 0f;
				_bars[2].Target = 0f;
				return;
			}

			float maxRange = 0.01f;
			float maxDamage = 0.01f;
			float maxOil = 0.01f;
			for (int i = 0; i < _weapon.Modes.Length; i++)
			{
				HunterWeapon.WeaponMode m = _weapon.Modes[i];
				maxRange = Mathf.Max(maxRange, m.Range);
				maxDamage = Mathf.Max(maxDamage, DamageFigure(m));
				maxOil = Mathf.Max(maxOil, OilFigure(m));
			}

			HunterWeapon.WeaponMode mode = _weapon.Modes[index];
			_bars[0].Target = mode.Range / maxRange;
			_bars[1].Target = DamageFigure(mode) / maxDamage;
			_bars[2].Target = OilFigure(mode) / maxOil;
		}

		/// <summary>The number the stat line prints: DPS for the cone, damage per shot for the rest.</summary>
		private static float DamageFigure(HunterWeapon.WeaponMode mode)
		{
			return mode.Kind == HunterWeapon.WeaponKind.Cone
				? mode.Damage / Mathf.Max(0.01f, mode.TimeBetweenUses)
				: mode.Damage * mode.PelletCount;
		}

		/// <summary>Metres of oil the weapon can undo: burn reach for the cone, scrub radius on hit.</summary>
		private static float OilFigure(HunterWeapon.WeaponMode mode)
		{
			return mode.BurnsOil ? mode.Range * mode.BurnRange01 : mode.ImpactBurnRadius;
		}

		/// <summary>
		/// Kept short deliberately. uGUI Text here runs with overflow rather than wrapping, so a
		/// long line is not clipped - it simply draws straight out past the column and onto the
		/// background, which is what the first pair of these did.
		/// </summary>
		private static string DescribeGadget(HunterLoadout.GadgetKind gadget)
		{
			switch (gadget)
			{
				case HunterLoadout.GadgetKind.Dragline:
					return "CARRY 2, 2 SET   |   HIDDEN IN OIL   |   THE SLICK MUST PULL FREE";
				case HunterLoadout.GadgetKind.OilBurner:
					return "CARRY 2, 2 OUT   |   90s DRY CIRCLE, BURNS THE SLICK   |   REFILLS TANKS";
				default:
					return "2 USES   |   REVEALS THE SLICK FOR 2s   |   NOTHING TO PLACE";
			}
		}

		#endregion

		#region Construction

		private void Build()
		{
			Canvas canvas = gameObject.GetComponent<Canvas>();
			if (canvas == null)
			{
				canvas = gameObject.AddComponent<Canvas>();
			}
			canvas.renderMode = RenderMode.ScreenSpaceOverlay;
			canvas.sortingOrder = 90;

			CanvasScaler scaler = gameObject.GetComponent<CanvasScaler>();
			if (scaler == null)
			{
				scaler = gameObject.AddComponent<CanvasScaler>();
			}
			scaler.uiScaleMode = CanvasScaler.ScaleMode.ScaleWithScreenSize;
			scaler.referenceResolution = new Vector2(1920f, 1080f);
			scaler.matchWidthOrHeight = 0.5f;

			if (gameObject.GetComponent<GraphicRaycaster>() == null)
			{
				gameObject.AddComponent<GraphicRaycaster>();
			}

			_root = new GameObject("LoadoutPanel", typeof(RectTransform));
			RectTransform rootRect = (RectTransform)_root.transform;
			rootRect.SetParent(transform, false);
			rootRect.anchorMin = Vector2.zero;
			rootRect.anchorMax = Vector2.one;
			rootRect.offsetMin = Vector2.zero;
			rootRect.offsetMax = Vector2.zero;

			_fade = _root.AddComponent<CanvasGroup>();

			// Fully opaque. At 0.95 the arena and the HUD bled through just enough to read as
			// smudges behind the text - in particular the HUD's own role panels sat directly under
			// the start button, showing a kit that was about to change.
			Image background = _root.AddComponent<Image>();
			if (BackgroundSprite != null)
			{
				background.sprite = BackgroundSprite;
				background.color = Color.white;
			}
			else
			{
				background.sprite = SlicklineShapes.Square();
				background.color = new Color(0.03f, 0.035f, 0.06f, 1f);
			}

			BuildTitle(rootRect);

			_hunterColumn = BuildHunterColumn(rootRect);
			_slickColumn = BuildSlickColumn(rootRect);

			// The VS sits in the gutter between the columns, where both portraits point.
			Text versus = CreateText(rootRect, "VS", 34, new Vector2(0f, 180f), new Vector2(160f, 60f),
				_titleFont);
			versus.color = new Color(1f, 1f, 1f, 0.28f);

			// Threaded between the columns, which end at -310, and the start button below it. Both
			// neighbours have been in its way once: at -318 it clipped the columns, at -348 it ran
			// under the top edge of the button.
			_summary = CreateText(rootRect, "", 32, new Vector2(0f, -352f), new Vector2(1400f, 44f));
			_summary.color = new Color(1f, 1f, 1f, 0.75f);

			BuildStartButton(rootRect);
			BuildFooter(rootRect);
		}

		private void BuildTitle(RectTransform parent)
		{
			_titleGroup = CreateRect("TitleGroup", parent, new Vector2(0f, TitleY), new Vector2(1200f, 200f));

			Text overline = CreateText(_titleGroup, "SLICKLINE", 20, new Vector2(0f, 64f),
				new Vector2(900f, 32f), _titleFont);
			overline.color = new Color(HunterColor.r, HunterColor.g, HunterColor.b, 0.75f);

			Text title = CreateText(_titleGroup, "LOADOUT", 64, new Vector2(0f, 8f),
				new Vector2(1100f, 90f), _titleFont);
			title.color = new Color(0.94f, 0.9f, 0.8f);

			Text subtitle = CreateText(_titleGroup, "PICK YOUR KIT, THEN START THE ROUND", 30,
				new Vector2(0f, -52f), new Vector2(1100f, 40f));
			subtitle.color = new Color(1f, 1f, 1f, 0.45f);
		}

		private RectTransform BuildHunterColumn(RectTransform parent)
		{
			RectTransform column = CreateColumn(parent, -ColumnX, "HUNTER",
				"BURN IT OUT BEFORE IT SPREADS", HunterPortrait, HunterColor, out _);

			CreateLabel(column, "WEAPON", -152f);
			BuildWeaponChips(column, -206f);
			_primaryStat = CreateStat(column, -262f);

			BuildStatBar(column, "RANGE", -294f);
			BuildStatBar(column, "DAMAGE", -322f);
			BuildStatBar(column, "OIL BURN", -350f);

			CreateLabel(column, "GADGET", -392f);
			BuildChip(column, Row.Gadget, (int)HunterLoadout.GadgetKind.MotionSensor,
				"MOTION SENSOR", GadgetIcon(0), 0, -446f);
			BuildChip(column, Row.Gadget, (int)HunterLoadout.GadgetKind.Dragline,
				"DRAGLINE", GadgetIcon(1), 1, -446f);
			BuildChip(column, Row.Gadget, (int)HunterLoadout.GadgetKind.OilBurner,
				"OIL BURNER", GadgetIcon(2), 2, -446f);
			_gadgetStat = CreateStat(column, -502f);

			BuildObjective(column, "LIGHT ALL 3 BEACONS - OR KILL THE SLICK", HunterColor);

			return column;
		}

		private void BuildWeaponChips(RectTransform column, float y)
		{
			int count = _weapon != null ? _weapon.Modes.Length : 0;
			for (int i = 0; i < count; i++)
			{
				Sprite icon = WeaponIcons != null && i < WeaponIcons.Length ? WeaponIcons[i] : null;
				BuildChip(column, Row.Weapon, i, _weapon.Modes[i].Name, icon, i, y);
			}
		}

		private Sprite GadgetIcon(int index)
		{
			return GadgetIcons != null && index < GadgetIcons.Length ? GadgetIcons[index] : null;
		}

		/// <summary>
		/// The Slick's side of the screen. It has no picks - the doc gives it three unlimited
		/// abilities on cooldowns - so this column exists to say so plainly rather than to imply
		/// the second player forgot to choose something.
		/// </summary>
		private RectTransform BuildSlickColumn(RectTransform parent)
		{
			RectTransform column = CreateColumn(parent, ColumnX, "SLICK",
				"SPREAD. HIDE. PICK THEM OFF.", SlickPortrait, SlickColor, out RectTransform portrait);

			// Only the Slick portrait floats: it is a puddle pretending to be a creature, and the
			// two-pixel bob is what sells that against the Hunter's parade-rest stillness.
			_slickPortraitRect = portrait;
			if (portrait != null)
			{
				_slickPortraitHome = portrait.anchoredPosition;
			}

			// The Slick's one real choice: who drives it. The bot option is what turns the game
			// playable with a single person at the keyboard.
			CreateLabel(column, "CONTROL", -152f);
			BuildChip(column, Row.Opponent, 0, "PLAYER 2", Player2Icon, 0, -206f);
			BuildChip(column, Row.Opponent, 1, "BOT", BotIcon, 1, -206f);
			_opponentStat = CreateStat(column, -262f);

			CreateLabel(column, "FIXED KIT", -308f);

			BuildKitRow(column, BurstIcon,
				"BURST   |   RIGHT CTRL   |   6s   |   OIL BLAST THAT COATS AND SLOWS", -354f);
			BuildKitRow(column, ChargeIcon,
				"CHARGE   |   RIGHT SHIFT   |   10s   |   DASHES, LAYS OIL, HITS HARD IN OIL", -404f);
			BuildKitRow(column, OilTankIcon,
				"OIL TANK   |   REFILLS ONLY WHILE PARKED IN YOUR OWN OIL", -454f);

			BuildObjective(column, "KILL EVERY HUNTER BEFORE THE BEACONS BURN YOUR OIL", SlickColor);

			return column;
		}

		/// <summary>
		/// The win condition, anchored to the bottom of the column where both layouts leave room.
		/// Same y in both columns regardless of how much sits above, so the two lines read as a
		/// matched pair across the screen.
		/// </summary>
		private void BuildObjective(RectTransform column, string text, Color color)
		{
			CreateLabel(column, "OBJECTIVE", -556f);

			const float width = 780f;
			Text line = CreateText(column, text, 24,
				new Vector2(ColumnLeft + width * 0.5f, -592f), new Vector2(width, 34f));
			line.alignment = TextAnchor.MiddleLeft;
			line.color = new Color(color.r, color.g, color.b, 0.85f);
		}

		/// <summary>One fixed-kit line: a small icon with the ability's contract beside it.</summary>
		private void BuildKitRow(RectTransform column, Sprite icon, string text, float y)
		{
			if (icon != null)
			{
				RectTransform iconRect = CreateRect("KitIcon", column,
					new Vector2(ColumnLeft + 22f, y), new Vector2(34f, 34f));
				Image image = iconRect.gameObject.AddComponent<Image>();
				image.sprite = icon;
				image.preserveAspect = true;
				image.raycastTarget = false;
			}

			const float width = 720f;
			Text stat = CreateText(column, text, 22,
				new Vector2(ColumnLeft + 48f + width * 0.5f, y), new Vector2(width, 36f));
			stat.alignment = TextAnchor.MiddleLeft;
			stat.color = new Color(1f, 1f, 1f, 0.75f);
		}

		private RectTransform CreateColumn(RectTransform parent, float x, string header,
			string tagline, Sprite portraitSprite, Color color, out RectTransform portrait)
		{
			RectTransform column = new GameObject("Column_" + header, typeof(RectTransform))
				.GetComponent<RectTransform>();
			column.SetParent(parent, false);
			column.anchorMin = new Vector2(0.5f, 0.5f);
			column.anchorMax = new Vector2(0.5f, 0.5f);
			column.pivot = new Vector2(0.5f, 1f);
			column.anchoredPosition = new Vector2(x, 330f);
			column.sizeDelta = new Vector2(850f, 650f);

			Image panel = column.gameObject.AddComponent<Image>();
			ApplySlicedSprite(panel, PanelSprite);
			// Full strength: the panel art is the frame, and fading it to 5% white was what made
			// the last pass read as a grey rectangle with a hint of a border.
			// Knocked down from full white: at full strength the panel face and the chip faces are
			// the same paper and the chips vanish into it. A darker panel keeps the frame art and
			// makes every chip and every line of white text pop against it.
			panel.color = PanelSprite != null ? new Color(0.68f, 0.67f, 0.74f) : new Color(1f, 1f, 1f, 0.05f);
			panel.raycastTarget = false;

			// Portrait in the top-left corner, name and tagline hanging off it to the right, the
			// way a fighting game presents a pick rather than the way a form presents a section.
			portrait = null;
			if (portraitSprite != null)
			{
				portrait = CreateRect("Portrait_" + header, column,
					new Vector2(ColumnLeft + 62f, -76f), new Vector2(116f, 116f));
				Image image = portrait.gameObject.AddComponent<Image>();
				image.sprite = portraitSprite;
				image.preserveAspect = true;
				image.raycastTarget = false;
			}

			float textLeft = portraitSprite != null ? ColumnLeft + 138f : ColumnLeft;

			Text label = CreateText(column, header, 30,
				new Vector2(textLeft + 250f, -52f), new Vector2(500f, 44f), _titleFont);
			label.alignment = TextAnchor.MiddleLeft;
			label.color = color;

			Text tag = CreateText(column, tagline, 22,
				new Vector2(textLeft + 250f, -92f), new Vector2(500f, 32f));
			tag.alignment = TextAnchor.MiddleLeft;
			tag.color = new Color(1f, 1f, 1f, 0.55f);

			return column;
		}

		// Column-local x of the left edge everything in a column lines up against. Text rects are
		// centre-pivoted, so a left-aligned row has to be offset by half its own width to land there.
		private const float ColumnLeft = -385f;

		private Text CreateLabel(RectTransform column, string text, float y)
		{
			const float width = 500f;
			Text label = CreateText(column, text, 24,
				new Vector2(ColumnLeft + width * 0.5f, y), new Vector2(width, 34f));
			label.alignment = TextAnchor.MiddleLeft;
			label.color = new Color(1f, 1f, 1f, 0.55f);
			return label;
		}

		private Text CreateStat(RectTransform column, float y)
		{
			const float width = 780f;
			Text stat = CreateText(column, "", 22,
				new Vector2(ColumnLeft + width * 0.5f, y), new Vector2(width, 32f));
			stat.alignment = TextAnchor.MiddleLeft;
			stat.color = new Color(1f, 1f, 1f, 0.75f);
			return stat;
		}

		/// <summary>
		/// One comparison bar: a fixed label, a dark trough, a role-coloured fill that Update eases
		/// onto its target. fillAmount rather than a scaled rect so the fill can never bleed past
		/// the trough's ends.
		/// </summary>
		private void BuildStatBar(RectTransform column, string label, float y)
		{
			Text name = CreateText(column, label, 20,
				new Vector2(ColumnLeft + 65f, y), new Vector2(130f, 26f));
			name.alignment = TextAnchor.MiddleLeft;
			name.color = new Color(1f, 1f, 1f, 0.45f);

			RectTransform trough = CreateRect("Bar_" + label, column,
				new Vector2(ColumnLeft + 150f + 155f, y), new Vector2(310f, 14f));
			Image troughImage = trough.gameObject.AddComponent<Image>();
			troughImage.sprite = SlicklineShapes.Square();
			troughImage.color = new Color(0f, 0f, 0f, 0.3f);
			troughImage.raycastTarget = false;

			RectTransform fill = CreateRect("Fill", trough, Vector2.zero, Vector2.zero);
			fill.anchorMin = Vector2.zero;
			fill.anchorMax = Vector2.one;
			fill.offsetMin = new Vector2(2f, 2f);
			fill.offsetMax = new Vector2(-2f, -2f);

			Image fillImage = fill.gameObject.AddComponent<Image>();
			fillImage.sprite = SlicklineShapes.Square();
			fillImage.color = new Color(HunterColor.r, HunterColor.g, HunterColor.b, 0.85f);
			fillImage.type = Image.Type.Filled;
			fillImage.fillMethod = Image.FillMethod.Horizontal;
			fillImage.raycastTarget = false;

			_bars.Add(new StatBar { Fill = fillImage });
		}

		private void BuildChip(RectTransform column, Row row, int value, string text, Sprite icon,
			int slot, float y)
		{
			const float width = 258f;
			const float gap = 14f;

			GameObject go = new GameObject("Chip_" + row + "_" + text, typeof(RectTransform));
			RectTransform rect = (RectTransform)go.transform;
			rect.SetParent(column, false);
			rect.anchorMin = new Vector2(0.5f, 1f);
			rect.anchorMax = new Vector2(0.5f, 1f);
			rect.pivot = new Vector2(0f, 0.5f);
			rect.anchoredPosition = new Vector2(ColumnLeft + slot * (width + gap), y);
			rect.sizeDelta = new Vector2(width, 68f);

			Chip chip = new Chip { Row = row, Value = value, Rect = rect };

			chip.Image = go.AddComponent<Image>();
			ApplySlicedSprite(chip.Image, ChipSprite);
			chip.Button = go.AddComponent<Button>();
			chip.Button.targetGraphic = chip.Image;

			float labelInset = 14f;
			if (icon != null)
			{
				RectTransform iconRect = new GameObject("Icon", typeof(RectTransform))
					.GetComponent<RectTransform>();
				iconRect.SetParent(rect, false);
				iconRect.anchorMin = new Vector2(0f, 0.5f);
				iconRect.anchorMax = new Vector2(0f, 0.5f);
				iconRect.pivot = new Vector2(0.5f, 0.5f);
				iconRect.anchoredPosition = new Vector2(36f, 0f);
				iconRect.sizeDelta = new Vector2(44f, 44f);
				chip.Icon = iconRect.gameObject.AddComponent<Image>();
				chip.Icon.sprite = icon;
				chip.Icon.preserveAspect = true;
				chip.Icon.raycastTarget = false;
				labelInset = 62f;
			}

			// The tick moved to the top-right corner when icons took the left: two glyphs stacked
			// on the same edge read as one smudge.
			if (CheckIcon != null)
			{
				GameObject check = new GameObject("Check", typeof(RectTransform));
				RectTransform checkRect = (RectTransform)check.transform;
				checkRect.SetParent(rect, false);
				checkRect.anchorMin = new Vector2(1f, 1f);
				checkRect.anchorMax = new Vector2(1f, 1f);
				checkRect.pivot = new Vector2(0.5f, 0.5f);
				checkRect.anchoredPosition = new Vector2(-16f, -16f);
				checkRect.sizeDelta = new Vector2(20f, 20f);
				chip.Check = check.AddComponent<Image>();
				chip.Check.sprite = CheckIcon;
				chip.Check.raycastTarget = false;
			}

			// Captured per chip so the listener keeps its own row/value rather than the loop's last.
			Row capturedRow = row;
			int capturedValue = value;
			Chip capturedChip = chip;
			chip.Button.onClick.AddListener(() =>
			{
				SlicklineAudio.Play("ui_click", 0.6f);
				_poppedChip = capturedChip;
				_popStartedAt = Time.unscaledTime;
				Select(capturedRow, capturedValue);
			});

			// Label fills whatever the icon left over, so a wide name shrinks its centring room
			// rather than running into the icon.
			chip.Label = CreateText(rect, text, 24, Vector2.zero, Vector2.zero);
			RectTransform labelRect = (RectTransform)chip.Label.transform;
			labelRect.anchorMin = Vector2.zero;
			labelRect.anchorMax = Vector2.one;
			labelRect.pivot = new Vector2(0.5f, 0.5f);
			labelRect.offsetMin = new Vector2(labelInset, 4f);
			labelRect.offsetMax = new Vector2(-10f, -4f);
			chip.Label.raycastTarget = false;

			_chips.Add(chip);
		}

		private void BuildStartButton(RectTransform parent)
		{
			GameObject go = new GameObject("StartButton", typeof(RectTransform));
			RectTransform rect = (RectTransform)go.transform;
			rect.SetParent(parent, false);
			rect.anchorMin = new Vector2(0.5f, 0.5f);
			rect.anchorMax = new Vector2(0.5f, 0.5f);
			rect.pivot = new Vector2(0.5f, 0.5f);
			rect.anchoredPosition = new Vector2(0f, -430f);
			rect.sizeDelta = new Vector2(460f, 96f);
			_startRect = rect;

			Image image = go.AddComponent<Image>();
			ApplySlicedSprite(image, ButtonSprite);
			image.color = ButtonSprite != null
				? Color.white
				: new Color(HunterColor.r, HunterColor.g, HunterColor.b, 0.95f);

			Button button = go.AddComponent<Button>();
			button.targetGraphic = image;
			button.onClick.AddListener(() =>
			{
				SlicklineAudio.Play("ui_click", 0.8f);
				Close(apply: true);
			});
			_startButton = button;

			// The pack ships a pressed version of the same button, so use the art's own press
			// instead of uGUI's default colour dip.
			if (ButtonPressedSprite != null)
			{
				button.transition = Selectable.Transition.SpriteSwap;
				SpriteState pressed = new SpriteState
				{
					pressedSprite = ButtonPressedSprite,
					selectedSprite = ButtonSprite,
					highlightedSprite = ButtonSprite
				};
				button.spriteState = pressed;
			}

			Text label = CreateText(rect, "START ROUND", 26, new Vector2(0f, 2f),
				new Vector2(440f, 70f), _titleFont);
			// Dark on the pale button face. Cream-on-tan was the first attempt and the label almost
			// disappeared into the art.
			label.color = new Color(0.16f, 0.11f, 0.09f);
			label.raycastTarget = false;

			Text hint = CreateText(parent, "or press ENTER", 24, new Vector2(0f, -498f), new Vector2(600f, 36f));
			hint.color = new Color(1f, 1f, 1f, 0.4f);
		}

		/// <summary>
		/// The control cheat-sheet, one line per role, sitting under its own column. On screen for
		/// the whole pick, which is the only moment both players are guaranteed to be looking at
		/// the same place and not fighting for their lives.
		/// </summary>
		private void BuildFooter(RectTransform parent)
		{
			Text hunter = CreateText(parent,
				"WASD MOVE   MOUSE AIM   LMB FIRE   TAB SWAP   Q/E GADGET", 22,
				new Vector2(-ColumnX, -516f), new Vector2(850f, 30f));
			hunter.color = new Color(HunterColor.r, HunterColor.g, HunterColor.b, 0.55f);

			Text slick = CreateText(parent,
				"ARROWS MOVE   RCTRL BURST   RSHIFT CHARGE", 22,
				new Vector2(ColumnX, -516f), new Vector2(850f, 30f));
			slick.color = new Color(SlickColor.r, SlickColor.g, SlickColor.b, 0.6f);
		}

		private RectTransform CreateRect(string name, RectTransform parent, Vector2 anchoredPosition,
			Vector2 size)
		{
			GameObject go = new GameObject(name, typeof(RectTransform));
			RectTransform rect = (RectTransform)go.transform;
			rect.SetParent(parent, false);
			rect.anchorMin = parent.pivot.y >= 1f ? new Vector2(0.5f, 1f) : new Vector2(0.5f, 0.5f);
			rect.anchorMax = rect.anchorMin;
			rect.pivot = new Vector2(0.5f, 0.5f);
			rect.anchoredPosition = anchoredPosition;
			rect.sizeDelta = size;
			return rect;
		}

		private Text CreateText(RectTransform parent, string content, int fontSize,
			Vector2 anchoredPosition, Vector2 size, Font font = null)
		{
			RectTransform rect = CreateRect("Text_" + content, parent, anchoredPosition, size);

			Text text = rect.gameObject.AddComponent<Text>();
			text.font = font != null ? font : _font;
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
