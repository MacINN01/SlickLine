using System.Collections.Generic;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.UI;

namespace Slickline
{
	/// <summary>
	/// The pre-round loadout screen: the Hunter picks two weapon slots and a gadget, then starts.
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
	/// </summary>
	public class LoadoutScreen : MonoBehaviour
	{
		private enum Row
		{
			Weapon,
			Gadget,
			/// <summary>Who drives the Slick: the second player, or the bot.</summary>
			Opponent,
			/// <summary>Who drives the Hunter: the first player, or the bot.</summary>
			HunterControl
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

		public static LoadoutScreen Instance { get; private set; }

		public bool IsOpen { get; private set; }

		private class Chip
		{
			public Button Button;
			public Image Image;
			public Image Check;
			public Text Label;
			public Row Row;
			public int Value;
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
		private GameObject _root;
		private Font _font;
		private Text _primaryStat;
		private Text _gadgetStat;
		private Text _opponentStat;
		private Text _hunterControlStat;
		private Text _summary;
		private HunterWeapon _weapon;
		private SlicklinePlayer _hunter;
		private Button _startButton;
		private bool _hasOpenedOnce;

		/// <summary>The start button, so the self-test can hit-test a real, clickable target.</summary>
		public Button StartButton => _startButton;

		private void Awake()
		{
			Instance = this;

			_font = Resources.GetBuiltinResource<Font>("LegacyRuntime.ttf");
			if (_font == null)
			{
				_font = Resources.GetBuiltinResource<Font>("Arial.ttf");
			}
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

			// Unscaled, because the screen holds the game at timeScale 0 while it is up.
			if (IsOpen && Input.GetKeyDown(StartKey))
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
			ShowHUD(false);

			// Frozen twice over on purpose: timeScale stops the world (oil creep, beacon channels,
			// cooldowns), and Freeze stops the characters answering input, so a player mashing keys
			// during the pick cannot spend an ability the moment the round starts.
			Time.timeScale = 0f;
			FreezePlayers(true);

			Refresh();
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
		/// Hands each side to its bot when BOT was picked for it. Runs on the applying close,
		/// before the HUD rebuild, so the rebuilt panels already carry the bots' names and hints.
		/// Restart reloads the scene and reopens this screen, so the choices re-apply themselves
		/// every round. Both rows on BOT is allowed - the round runs itself and the camera falls
		/// back to group framing, which makes a perfectly good demo reel.
		/// </summary>
		private void ApplyOpponentMode()
		{
			if (!MatchMode.SoloVsBot && !MatchMode.HunterIsBot)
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
				if (player == null)
				{
					continue;
				}

				if (MatchMode.SoloVsBot && player.Role == PlayerRole.Slick)
				{
					SlickAI.Activate(player);
				}
				else if (MatchMode.HunterIsBot && player.Role == PlayerRole.Hunter)
				{
					HunterAI.Activate(player);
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

				case Row.HunterControl:
					MatchMode.HunterIsBot = value == 1;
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

				if (chip.Check != null)
				{
					chip.Check.enabled = selected;
					chip.Check.color = Color.white;
				}
			}

			_primaryStat.text = DescribeWeapon(HunterLoadout.Weapon);
			_gadgetStat.text = DescribeGadget(HunterLoadout.Gadget);
			if (_opponentStat != null)
			{
				_opponentStat.text = MatchMode.SoloVsBot
					? "THE BOT DRIVES THE SLICK - PLAY THE HUNTER SOLO"
					: "SECOND PLAYER   |   ARROWS TO MOVE   |   RIGHT-SIDE KEYS";
			}
			if (_hunterControlStat != null)
			{
				_hunterControlStat.text = MatchMode.HunterIsBot
					? "THE BOT DRIVES THE HUNTER, USING THE KIT ABOVE - PLAY THE SLICK SOLO"
					: "PLAYER 1   |   WASD TO MOVE   |   MOUSE TO AIM AND FIRE";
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
				case Row.HunterControl: return (MatchMode.HunterIsBot ? 1 : 0) == chip.Value;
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
				: "NO OIL DAMAGE";

			return "RANGE " + mode.Range.ToString("F1") + "m   |   " + damage +
			       "   |   AMMO " + mode.AmmoCapacity + "   |   " + oil;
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

			Image background = _root.AddComponent<Image>();
			background.sprite = SlicklineShapes.Square();
			// Fully opaque. At 0.95 the arena and the HUD bled through just enough to read as
			// smudges behind the text - in particular the HUD's own role panels sat directly under
			// the start button, showing a kit that was about to change.
			background.color = new Color(0.03f, 0.035f, 0.06f, 1f);

			Text title = CreateText(rootRect, "LOADOUT", 76, new Vector2(0f, 400f), new Vector2(900f, 100f));
			title.color = new Color(1f, 1f, 1f, 0.95f);

			Text subtitle = CreateText(rootRect, "PICK YOUR KIT, THEN START THE ROUND", 26,
				new Vector2(0f, 336f), new Vector2(1100f, 40f));
			subtitle.color = new Color(1f, 1f, 1f, 0.45f);

			BuildHunterColumn(rootRect);
			BuildSlickColumn(rootRect);

			// Threaded between the columns, which end at -310, and the start button below it. Both
			// neighbours have been in its way once: at -318 it clipped the columns, at -348 it ran
			// under the top edge of the button.
			_summary = CreateText(rootRect, "", 30, new Vector2(0f, -340f), new Vector2(1400f, 44f));
			_summary.color = new Color(1f, 1f, 1f, 0.75f);

			BuildStartButton(rootRect);
		}

		private void BuildHunterColumn(RectTransform parent)
		{
			RectTransform column = CreateColumn(parent, -460f, "HUNTER", HunterColor);

			CreateLabel(column, "WEAPON", -100f);
			BuildWeaponChips(column, -150f);
			_primaryStat = CreateStat(column, -206f);

			CreateLabel(column, "GADGET", -266f);
			BuildChip(column, Row.Gadget, (int)HunterLoadout.GadgetKind.MotionSensor,
				"MOTION SENSOR", 0, -316f);
			BuildChip(column, Row.Gadget, (int)HunterLoadout.GadgetKind.Dragline,
				"DRAGLINE", 1, -316f);
			BuildChip(column, Row.Gadget, (int)HunterLoadout.GadgetKind.OilBurner,
				"OIL BURNER", 2, -316f);
			_gadgetStat = CreateStat(column, -372f);

			// The Hunter's driver, mirroring the Slick column's CONTROL row. This is the chip that
			// makes the game playable solo as the monster: the bot takes the kit picked above.
			CreateLabel(column, "CONTROL", -426f);
			BuildChip(column, Row.HunterControl, 0, "PLAYER 1", 0, -476f);
			BuildChip(column, Row.HunterControl, 1, "BOT", 1, -476f);
			_hunterControlStat = CreateStat(column, -532f);
		}

		private void BuildWeaponChips(RectTransform column, float y)
		{
			int count = _weapon != null ? _weapon.Modes.Length : 0;
			for (int i = 0; i < count; i++)
			{
				BuildChip(column, Row.Weapon, i, _weapon.Modes[i].Name, i, y);
			}
		}

		/// <summary>
		/// The Slick's side of the screen. It has no picks - the doc gives it three unlimited
		/// abilities on cooldowns - so this column exists to say so plainly rather than to imply
		/// the second player forgot to choose something.
		/// </summary>
		private void BuildSlickColumn(RectTransform parent)
		{
			RectTransform column = CreateColumn(parent, 460f, "SLICK", SlickColor);

			// The Slick's one real choice: who drives it. The bot option is what turns the game
			// playable with a single person at the keyboard.
			CreateLabel(column, "CONTROL", -100f);
			BuildChip(column, Row.Opponent, 0, "PLAYER 2", 0, -150f);
			BuildChip(column, Row.Opponent, 1, "BOT", 1, -150f);
			_opponentStat = CreateStat(column, -206f);

			CreateLabel(column, "FIXED KIT", -286f);

			Text burst = CreateStat(column, -336f);
			burst.text = "BURST   |   RIGHT CTRL   |   5s   |   OIL BLAST THAT COATS AND SLOWS";

			Text charge = CreateStat(column, -378f);
			charge.text = "CHARGE   |   RIGHT SHIFT   |   10s   |   DASHES, LAYS OIL, HITS HARD IN OIL";

			Text pull = CreateStat(column, -420f);
			pull.text = "PULL   |   ENTER   |   16s   |   LEASH A HUNTER AND REEL - SWIM MODE ONLY";

			Text oil = CreateStat(column, -462f);
			oil.text = "OIL TANK   |   REFILLS ONLY WHILE PARKED IN YOUR OWN OIL";
		}

		private RectTransform CreateColumn(RectTransform parent, float x, string header, Color color)
		{
			RectTransform column = new GameObject("Column_" + header, typeof(RectTransform))
				.GetComponent<RectTransform>();
			column.SetParent(parent, false);
			column.anchorMin = new Vector2(0.5f, 0.5f);
			column.anchorMax = new Vector2(0.5f, 0.5f);
			column.pivot = new Vector2(0.5f, 1f);
			column.anchoredPosition = new Vector2(x, 250f);
			column.sizeDelta = new Vector2(840f, 560f);

			Image panel = column.gameObject.AddComponent<Image>();
			ApplySlicedSprite(panel, PanelSprite);
			// Full strength: the panel art is the frame, and fading it to 5% white was what made
			// the last pass read as a grey rectangle with a hint of a border.
			panel.color = PanelSprite != null ? Color.white : new Color(1f, 1f, 1f, 0.05f);
			panel.raycastTarget = false;

			Text label = CreateText(column, header, 44, new Vector2(0f, -38f), new Vector2(800f, 60f));
			label.color = color;

			return column;
		}

		// Column-local x of the left edge everything in a column lines up against. Text rects are
		// centre-pivoted, so a left-aligned row has to be offset by half its own width to land there.
		private const float ColumnLeft = -380f;

		private Text CreateLabel(RectTransform column, string text, float y)
		{
			const float width = 500f;
			Text label = CreateText(column, text, 24,
				new Vector2(ColumnLeft + width * 0.5f, y), new Vector2(width, 34f));
			label.alignment = TextAnchor.MiddleLeft;
			label.color = new Color(1f, 1f, 1f, 0.4f);
			return label;
		}

		private Text CreateStat(RectTransform column, float y)
		{
			const float width = 760f;
			Text stat = CreateText(column, "", 20,
				new Vector2(ColumnLeft + width * 0.5f, y), new Vector2(width, 32f));
			stat.alignment = TextAnchor.MiddleLeft;
			stat.color = new Color(1f, 1f, 1f, 0.55f);
			return stat;
		}

		private void BuildChip(RectTransform column, Row row, int value, string text, int slot, float y)
		{
			const float width = 252f;
			const float gap = 14f;

			GameObject go = new GameObject("Chip_" + row + "_" + text, typeof(RectTransform));
			RectTransform rect = (RectTransform)go.transform;
			rect.SetParent(column, false);
			rect.anchorMin = new Vector2(0.5f, 1f);
			rect.anchorMax = new Vector2(0.5f, 1f);
			rect.pivot = new Vector2(0f, 0.5f);
			rect.anchoredPosition = new Vector2(ColumnLeft + slot * (width + gap), y);
			rect.sizeDelta = new Vector2(width, 54f);

			Chip chip = new Chip { Row = row, Value = value };

			chip.Image = go.AddComponent<Image>();
			ApplySlicedSprite(chip.Image, ChipSprite);
			chip.Button = go.AddComponent<Button>();
			chip.Button.targetGraphic = chip.Image;

			if (CheckIcon != null)
			{
				GameObject check = new GameObject("Check", typeof(RectTransform));
				RectTransform checkRect = (RectTransform)check.transform;
				checkRect.SetParent(rect, false);
				checkRect.anchorMin = new Vector2(0f, 0.5f);
				checkRect.anchorMax = new Vector2(0f, 0.5f);
				checkRect.pivot = new Vector2(0.5f, 0.5f);
				checkRect.anchoredPosition = new Vector2(18f, 0f);
				checkRect.sizeDelta = new Vector2(20f, 20f);
				chip.Check = check.AddComponent<Image>();
				chip.Check.sprite = CheckIcon;
				chip.Check.raycastTarget = false;
			}
			// Captured per chip so the listener keeps its own row/value rather than the loop's last.
			Row capturedRow = row;
			int capturedValue = value;
			chip.Button.onClick.AddListener(() =>
			{
				SlicklineAudio.Play("ui_click", 0.6f);
				Select(capturedRow, capturedValue);
			});

			// Inset to the right of the tick rather than centred on the whole chip: centred, a wide
			// label like FLAMETHROWER grew left until it ran into the check mark.
			chip.Label = CreateText(rect, text, 24, new Vector2(16f, 0f), new Vector2(width - 52f, 44f));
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
			rect.anchoredPosition = new Vector2(0f, -424f);
			rect.sizeDelta = new Vector2(420f, 92f);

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

			Text label = CreateText(rect, "START ROUND", 36, new Vector2(0f, 2f), new Vector2(400f, 70f));
			// Dark on the pale button face. Cream-on-tan was the first attempt and the label almost
			// disappeared into the art.
			label.color = new Color(0.16f, 0.11f, 0.09f);
			label.raycastTarget = false;

			Text hint = CreateText(parent, "or press ENTER", 22, new Vector2(0f, -492f), new Vector2(600f, 36f));
			hint.color = new Color(1f, 1f, 1f, 0.4f);
		}

		private Text CreateText(RectTransform parent, string content, int fontSize,
			Vector2 anchoredPosition, Vector2 size)
		{
			GameObject go = new GameObject("Text_" + content, typeof(RectTransform));
			RectTransform rect = (RectTransform)go.transform;
			rect.SetParent(parent, false);
			rect.anchorMin = parent.pivot.y >= 1f ? new Vector2(0.5f, 1f) : new Vector2(0.5f, 0.5f);
			rect.anchorMax = rect.anchorMin;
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
