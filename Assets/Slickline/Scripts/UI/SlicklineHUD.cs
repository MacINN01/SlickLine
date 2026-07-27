using System.Collections.Generic;
using UnityEngine;
using UnityEngine.UI;

namespace Slickline
{
	/// <summary>
	/// The whole in-game HUD, built in code on Awake: one panel per player (name, health, ammo or
	/// oil tank, ability cooldowns), a beacon counter, and a performance readout.
	///
	/// Built in code rather than authored as a prefab so the layout lives in version control as
	/// something a reviewer can read and diff. It uses uGUI Text with Unity's built-in font instead
	/// of TextMeshPro: TMP needs its Essential Resources imported into the project before any text
	/// renders, which is a silent failure waiting to happen on a fresh clone. For counters and
	/// labels the two are interchangeable.
	///
	/// The performance readout (FPS + live oil cell count) is deliberately always visible: the
	/// brief's oil acceptance criterion is a performance claim, and this makes it checkable at a
	/// glance instead of requiring the profiler.
	/// </summary>
	public class SlicklineHUD : MonoBehaviour
	{
		[Header("Layout")]
		public Vector2 ReferenceResolution = new Vector2(1920f, 1080f);

		[Header("Warnings")]
		[Tooltip("Tank level below which the Slick's bar turns red and pulses.")]
		[Range(0f, 1f)] public float LowTankWarning01 = 0.2f;

		private class PlayerPanel
		{
			public SlicklinePlayer Player;
			public Text NameLabel;
			public Image HealthFill;
			public Text HealthLabel;
			public Text PrimaryLabel;     // ammo (Hunter) or oil tank (Slick)
			public Image PrimaryFill;
			public List<AbilityChip> Chips = new List<AbilityChip>();
			public HunterWeapon Weapon;
			public SlickOil Oil;
			public OilTraction Traction;
		}

		private class AbilityChip
		{
			public SlicklineAbility Ability;
			public Image Background;
			public Image CooldownFill;
			public Text Label;
		}

		private readonly List<PlayerPanel> _panels = new List<PlayerPanel>();
		private Text _beaconLabel;
		private Text _performanceLabel;
		private Font _font;
		private Canvas _canvas;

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
			BuildBeaconCounter();
			BuildPerformanceReadout();
		}

		private void Update()
		{
			// Players register themselves in their own Start, and Unity gives no ordering
			// guarantee between them and this one, so panels are built lazily as players appear
			// rather than once in Start (which silently dropped the second player's panel).
			RoundManager round = RoundManager.Instance;
			if (round != null && _panels.Count != round.PlayerCount)
			{
				RebuildPanels();
			}

			UpdatePanels();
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
		}

		private void RebuildPanels()
		{
			RoundManager round = RoundManager.Instance;
			if (round == null)
			{
				return;
			}

			for (int i = 0; i < _panels.Count; i++)
			{
				if (_panels[i].NameLabel != null)
				{
					Destroy(_panels[i].NameLabel.transform.parent.gameObject);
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

		private PlayerPanel BuildPanel(SlicklinePlayer player, bool leftSide)
		{
			PlayerPanel panel = new PlayerPanel
			{
				Player = player,
				Weapon = player.GetComponent<HunterWeapon>(),
				Oil = player.GetComponent<SlickOil>(),
				Traction = player.GetComponent<OilTraction>()
			};

			Vector2 anchor = leftSide ? new Vector2(0f, 0f) : new Vector2(1f, 0f);
			Vector2 pivot = anchor;
			float direction = leftSide ? 1f : -1f;

			RectTransform root = CreateRect("Panel_" + player.DisplayName, transform, anchor, pivot,
				new Vector2(direction * 40f, 40f), new Vector2(520f, 210f));

			Image background = root.gameObject.AddComponent<Image>();
			background.sprite = SlicklineShapes.Square();
			background.color = new Color(0f, 0f, 0f, 0.45f);

			// Role name
			panel.NameLabel = CreateText(root, player.DisplayName.ToUpperInvariant(),
				new Vector2(0f, 1f), new Vector2(0f, 1f), new Vector2(20f, -14f),
				new Vector2(320f, 40f), 32, TextAnchor.UpperLeft, player.RoleColor);

			// Health bar
			RectTransform healthBackground = CreateRect("HealthBackground", root,
				new Vector2(0f, 1f), new Vector2(0f, 1f), new Vector2(20f, -62f), new Vector2(480f, 34f));
			Image healthBackgroundImage = healthBackground.gameObject.AddComponent<Image>();
			healthBackgroundImage.sprite = SlicklineShapes.Square();
			healthBackgroundImage.color = new Color(1f, 1f, 1f, 0.12f);

			RectTransform healthFill = CreateRect("HealthFill", healthBackground,
				new Vector2(0f, 0f), new Vector2(0f, 0f), Vector2.zero, new Vector2(480f, 34f));
			healthFill.anchorMax = new Vector2(0f, 1f);
			healthFill.sizeDelta = new Vector2(480f, 0f);
			panel.HealthFill = healthFill.gameObject.AddComponent<Image>();
			panel.HealthFill.sprite = SlicklineShapes.Square();
			panel.HealthFill.color = player.RoleColor;
			panel.HealthFill.type = Image.Type.Filled;
			panel.HealthFill.fillMethod = Image.FillMethod.Horizontal;

			panel.HealthLabel = CreateText(healthBackground, "100", new Vector2(1f, 0.5f),
				new Vector2(1f, 0.5f), new Vector2(-12f, 0f), new Vector2(160f, 30f), 24,
				TextAnchor.MiddleRight, Color.white);

			// Primary resource: ammo for the Hunter, oil tank for the Slick.
			RectTransform resourceBackground = CreateRect("ResourceBackground", root,
				new Vector2(0f, 1f), new Vector2(0f, 1f), new Vector2(20f, -104f), new Vector2(480f, 26f));
			Image resourceBackgroundImage = resourceBackground.gameObject.AddComponent<Image>();
			resourceBackgroundImage.sprite = SlicklineShapes.Square();
			resourceBackgroundImage.color = new Color(1f, 1f, 1f, 0.12f);

			RectTransform resourceFill = CreateRect("ResourceFill", resourceBackground,
				new Vector2(0f, 0f), new Vector2(0f, 0f), Vector2.zero, new Vector2(480f, 26f));
			resourceFill.anchorMax = new Vector2(0f, 1f);
			resourceFill.sizeDelta = new Vector2(480f, 0f);
			panel.PrimaryFill = resourceFill.gameObject.AddComponent<Image>();
			panel.PrimaryFill.sprite = SlicklineShapes.Square();
			panel.PrimaryFill.color = new Color(1f, 0.85f, 0.4f, 0.9f);
			panel.PrimaryFill.type = Image.Type.Filled;
			panel.PrimaryFill.fillMethod = Image.FillMethod.Horizontal;

			panel.PrimaryLabel = CreateText(resourceBackground, "", new Vector2(0f, 0.5f),
				new Vector2(0f, 0.5f), new Vector2(10f, 0f), new Vector2(460f, 24f), 20,
				TextAnchor.MiddleLeft, Color.white);

			// Ability chips, one per SlicklineAbility on the character.
			SlicklineAbility[] abilities = player.GetComponents<SlicklineAbility>();
			for (int i = 0; i < abilities.Length; i++)
			{
				panel.Chips.Add(BuildChip(root, abilities[i], i));
			}

			return panel;
		}

		private AbilityChip BuildChip(RectTransform parent, SlicklineAbility ability, int index)
		{
			RectTransform chipRoot = CreateRect("Chip_" + ability.AbilityLabel, parent,
				new Vector2(0f, 0f), new Vector2(0f, 0f),
				new Vector2(20f + index * 170f, 16f), new Vector2(158f, 56f));

			AbilityChip chip = new AbilityChip { Ability = ability };

			chip.Background = chipRoot.gameObject.AddComponent<Image>();
			chip.Background.sprite = SlicklineShapes.Square();
			chip.Background.color = new Color(1f, 1f, 1f, 0.14f);

			RectTransform fill = CreateRect("Cooldown", chipRoot, Vector2.zero, Vector2.zero,
				Vector2.zero, new Vector2(158f, 56f));
			fill.anchorMax = Vector2.one;
			fill.sizeDelta = Vector2.zero;
			chip.CooldownFill = fill.gameObject.AddComponent<Image>();
			chip.CooldownFill.sprite = SlicklineShapes.Square();
			chip.CooldownFill.color = new Color(1f, 1f, 1f, 0.35f);
			chip.CooldownFill.type = Image.Type.Filled;
			chip.CooldownFill.fillMethod = Image.FillMethod.Horizontal;

			chip.Label = CreateText(chipRoot, ability.AbilityLabel, new Vector2(0.5f, 0.5f),
				new Vector2(0.5f, 0.5f), Vector2.zero, new Vector2(154f, 52f), 20,
				TextAnchor.MiddleCenter, Color.white);

			return chip;
		}

		private void BuildBeaconCounter()
		{
			_beaconLabel = CreateText((RectTransform)transform, "BEACONS 0 / 3",
				new Vector2(0.5f, 1f), new Vector2(0.5f, 1f), new Vector2(0f, -24f),
				new Vector2(600f, 48f), 34, TextAnchor.UpperCenter, Color.white);
		}

		private void BuildPerformanceReadout()
		{
			_performanceLabel = CreateText((RectTransform)transform, "",
				new Vector2(1f, 1f), new Vector2(1f, 1f), new Vector2(-24f, -24f),
				new Vector2(420f, 60f), 22, TextAnchor.UpperRight, new Color(1f, 1f, 1f, 0.65f));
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

				// Health
				if (player.Health != null)
				{
					float maximum = Mathf.Max(1f, player.Health.MaximumHealth);
					float current = Mathf.Max(0f, player.Health.CurrentHealth);
					panel.HealthFill.fillAmount = current / maximum;
					panel.HealthLabel.text = player.IsAlive
						? Mathf.CeilToInt(current) + " HP"
						: "ELIMINATED";
				}

				// Ammo or oil tank
				if (panel.Weapon != null)
				{
					float maximum = Mathf.Max(1, panel.Weapon.MaximumAmmo);
					panel.PrimaryFill.fillAmount = panel.Weapon.CurrentAmmo / maximum;
					panel.PrimaryLabel.text = panel.Weapon.CurrentMode.Name + "   " +
					                          panel.Weapon.CurrentAmmo + " / " + panel.Weapon.MaximumAmmo +
					                          (panel.Weapon.State == HunterWeapon.WeaponState.Empty ? "   [EMPTY - FIND THE TRUCK]" : "") +
					                          (panel.Traction != null && panel.Traction.IsOnOil ? "   [IN OIL - SLIPPING]" : "");
				}
				else if (panel.Oil != null)
				{
					UpdateTankBar(panel);
				}

				// Ability chips
				for (int c = 0; c < panel.Chips.Count; c++)
				{
					AbilityChip chip = panel.Chips[c];
					if (chip.Ability == null)
					{
						continue;
					}

					chip.CooldownFill.fillAmount = chip.Ability.CooldownProgress;

					bool ready = chip.Ability.IsReady;
					chip.CooldownFill.color = ready
						? new Color(player.RoleColor.r, player.RoleColor.g, player.RoleColor.b, 0.55f)
						: new Color(1f, 1f, 1f, 0.2f);

					string charges = chip.Ability.ChargesRemaining >= 0
						? " x" + chip.Ability.ChargesRemaining
						: "";
					string cooldown = chip.Ability.CooldownRemaining > 0.05f
						? "\n" + chip.Ability.CooldownRemaining.ToString("F1") + "s"
						: "\n" + chip.Ability.InputHint;

					chip.Label.text = chip.Ability.AbilityLabel + charges + cooldown;
					chip.Label.color = ready ? Color.white : new Color(1f, 1f, 1f, 0.5f);
				}
			}
		}

		/// <summary>
		/// The tank bar carries the Slick's whole economy, so it says three things at once: how much
		/// fuel is left, whether it is currently refuelling, and - by pulsing red - when the Slick
		/// has to go find its own oil before it can paint any more.
		/// </summary>
		private void UpdateTankBar(PlayerPanel panel)
		{
			SlickOil oil = panel.Oil;
			float level = oil.TankLevel01;
			panel.PrimaryFill.fillAmount = level;

			string state;
			Color color;

			if (oil.IsRefueling && oil.IsOnOil)
			{
				state = "   [SOAKING - HOLD STILL]";
				color = new Color(0.55f, 1f, 0.75f, 0.95f);
			}
			else if (oil.IsOnOil && level >= 1f)
			{
				state = "   [ON OIL - FULL]";
				color = new Color(0.55f, 1f, 0.75f, 0.95f);
			}
			else if (oil.IsOnOil)
			{
				// The refuel only starts once the Slick has been still long enough, so the HUD has
				// to say which of the two it is waiting on - otherwise a parked Slick with a
				// stubbornly empty tank looks broken.
				state = oil.StillFor > 0f
					? "   [SETTLING " + Mathf.Max(0f, oil.StillDelayBeforeRefill - oil.StillFor).ToString("F1") + "s]"
					: "   [MOVING - NO REFUEL]";
				color = new Color(0.8f, 0.95f, 0.7f, 0.9f);
			}
			else
			{
				state = "   [DRY - NO REFUEL]";
				color = new Color(1f, 0.85f, 0.4f, 0.9f);
			}

			// Low and dry is the state the Slick has to react to, so it gets the loudest treatment.
			if (level <= LowTankWarning01 && !oil.IsOnOil)
			{
				state = "   [EMPTY - GET BACK ON OIL]";
				float pulse = 0.55f + Mathf.Abs(Mathf.Sin(Time.time * 7f)) * 0.45f;
				color = new Color(1f, 0.3f, 0.32f, pulse);
			}

			panel.PrimaryFill.color = color;
			panel.PrimaryLabel.text = "OIL TANK " + Mathf.RoundToInt(level * 100f) + "%" + state;
		}

		private void UpdateBeacons()
		{
			RoundManager round = RoundManager.Instance;
			if (round == null || _beaconLabel == null)
			{
				return;
			}

			int total = round.Beacons.Count;
			int done = round.ActivatedBeaconCount;
			_beaconLabel.text = "BEACONS  " + done + " / " + total;
			_beaconLabel.color = done >= total && total > 0 ? new Color(0.4f, 1f, 0.7f) : Color.white;
		}

		private void UpdatePerformance()
		{
			if (_performanceLabel == null)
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
			_performanceLabel.text = Mathf.RoundToInt(_fpsDisplay) + " FPS\nOIL CELLS  " + oilCells;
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
			return text;
		}

		#endregion
	}
}
