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

		[Tooltip("Health fraction below which that player's screen edge glows red.")]
		[Range(0f, 1f)] public float CriticalHealth01 = 0.3f;

		[Header("Feedback")]
		[Tooltip("Seconds the trailing health bar waits before catching up to the real value.")]
		public float HealthTrailDelay = 0.35f;

		[Tooltip("Fraction of the bar the trail catches up by per second once it starts moving.")]
		public float HealthTrailSpeed = 0.7f;

		[Tooltip("Seconds a panel shakes and flashes after its player is hit.")]
		public float PanelHitDuration = 0.3f;

		private class PlayerPanel
		{
			public SlicklinePlayer Player;
			public RectTransform Root;
			public Vector2 RestPosition;
			public Image Background;
			public Image EdgeGlow;
			public Text NameLabel;
			public Image HealthFill;
			public Image HealthTrail;
			public Text HealthLabel;
			public Text PrimaryLabel;     // ammo (Hunter) or oil tank (Slick)
			public Image PrimaryFill;
			public List<AbilityChip> Chips = new List<AbilityChip>();
			public HunterWeapon Weapon;
			public SlickOil Oil;
			public OilTraction Traction;

			// Feedback state.
			public float LastHealth = -1f;
			public float HitAt = -10f;
			public float Trail01 = 1f;
		}

		private class AbilityChip
		{
			public SlicklineAbility Ability;
			public RectTransform Root;
			public Vector2 RestSize;
			public Image Background;
			public Image CooldownFill;
			public Text Label;
		}

		private readonly List<PlayerPanel> _panels = new List<PlayerPanel>();
		private Text _beaconLabel;
		private RectTransform _beaconRect;
		private float _beaconPoppedAt = -10f;
		private int _lastBeaconCount = -1;
		private Text _bannerLabel;
		private RectTransform _bannerRect;
		private float _bannerShownAt = -10f;
		private float _bannerDuration = 1.8f;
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
			BuildBanner();
			BuildPerformanceReadout();

			if (RoundManager.Instance != null)
			{
				RoundManager.Instance.OnBeaconsChanged += HandleBeaconsChanged;
			}

			ShowBanner("ROUND START", Color.white, 1.6f);
		}

		private void OnDestroy()
		{
			if (RoundManager.Instance != null)
			{
				RoundManager.Instance.OnBeaconsChanged -= HandleBeaconsChanged;
			}
		}

		private void HandleBeaconsChanged()
		{
			RoundManager round = RoundManager.Instance;
			int done = round != null ? round.ActivatedBeaconCount : 0;
			int total = round != null ? round.Beacons.Count : 0;

			_beaconPoppedAt = Time.unscaledTime;
			ShowBanner(done >= total && total > 0
					? "ALL BEACONS ACTIVATED"
					: "BEACON ACTIVATED   " + done + " / " + total,
				new Color(0.4f, 1f, 0.7f), 1.6f);
		}

		/// <summary>
		/// Centre-screen callout. One line at a time on purpose: the HUD already carries every
		/// number, so the banner is only for the two or three moments a player must not miss.
		/// </summary>
		public void ShowBanner(string message, Color color, float duration)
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
			UpdateBanner();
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
				if (_panels[i].Root != null)
				{
					Destroy(_panels[i].Root.gameObject);
				}
				// The edge glow is a sibling of the panel, not a child, so it has to be torn down
				// with it or a rebuild leaves a second glow stacked on the first.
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

			// The screen-edge glow sits behind everything, on the same side as this player's panel,
			// so a hit or a critical health bar is visible in peripheral vision while both players
			// are watching the middle of one shared screen.
			RectTransform glow = CreateRect("EdgeGlow_" + player.DisplayName, transform,
				anchor, new Vector2(anchor.x, 0f), Vector2.zero, new Vector2(320f, 0f));
			glow.anchorMin = new Vector2(anchor.x, 0f);
			glow.anchorMax = new Vector2(anchor.x, 1f);
			glow.sizeDelta = new Vector2(320f, 0f);
			panel.EdgeGlow = glow.gameObject.AddComponent<Image>();
			panel.EdgeGlow.sprite = SlicklineShapes.EdgeGradient();
			panel.EdgeGlow.raycastTarget = false;
			panel.EdgeGlow.color = new Color(player.RoleColor.r, player.RoleColor.g, player.RoleColor.b, 0f);
			// The gradient is authored fading to the right; the right-hand player's copy is mirrored.
			glow.localScale = new Vector3(leftSide ? 1f : -1f, 1f, 1f);

			RectTransform root = CreateRect("Panel_" + player.DisplayName, transform, anchor, pivot,
				new Vector2(direction * 40f, 40f), new Vector2(520f, 210f));
			panel.Root = root;
			panel.RestPosition = root.anchoredPosition;

			Image background = root.gameObject.AddComponent<Image>();
			background.sprite = SlicklineShapes.Square();
			background.color = new Color(0f, 0f, 0f, 0.45f);
			panel.Background = background;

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

			// Drawn before the fill so it sits behind it: the trail holds the health the player had
			// a moment ago and slides down to meet the bar, which is what makes the size of a hit
			// readable rather than just its result.
			RectTransform healthTrail = CreateRect("HealthTrail", healthBackground,
				new Vector2(0f, 0f), new Vector2(0f, 0f), Vector2.zero, new Vector2(480f, 34f));
			healthTrail.anchorMax = new Vector2(0f, 1f);
			healthTrail.sizeDelta = new Vector2(480f, 0f);
			panel.HealthTrail = healthTrail.gameObject.AddComponent<Image>();
			panel.HealthTrail.sprite = SlicklineShapes.Square();
			panel.HealthTrail.color = new Color(1f, 1f, 1f, 0.55f);
			panel.HealthTrail.type = Image.Type.Filled;
			panel.HealthTrail.fillMethod = Image.FillMethod.Horizontal;
			panel.HealthTrail.raycastTarget = false;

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

			AbilityChip chip = new AbilityChip
			{
				Ability = ability,
				Root = chipRoot,
				RestSize = new Vector2(158f, 56f)
			};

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
			_beaconRect = (RectTransform)_beaconLabel.transform;
		}

		private void BuildBanner()
		{
			_bannerLabel = CreateText((RectTransform)transform, "",
				new Vector2(0.5f, 0.5f), new Vector2(0.5f, 0.5f), new Vector2(0f, 210f),
				new Vector2(1200f, 90f), 56, TextAnchor.MiddleCenter, Color.white);
			_bannerRect = (RectTransform)_bannerLabel.transform;
			_bannerLabel.color = new Color(1f, 1f, 1f, 0f);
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
					UpdateHealthBar(panel, player);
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
					Color readyColor = new Color(player.RoleColor.r, player.RoleColor.g,
						player.RoleColor.b, 0.55f);

					// A chip that has just come back up flashes for half a second, so a player
					// watching the arena rather than the HUD still notices the ability return.
					if (ready && chip.Ability.ReadySince >= 0f)
					{
						float sinceReady = Time.time - chip.Ability.ReadySince;
						if (sinceReady < 0.5f)
						{
							readyColor = Color.Lerp(Color.white, readyColor, sinceReady / 0.5f);
						}
					}

					chip.CooldownFill.color = ready ? readyColor : new Color(1f, 1f, 1f, 0.2f);
					UpdateChipPop(chip);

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
		/// Health bar, trailing "chip" bar and the panel's own hit reaction, all driven off one
		/// health reading so they can never disagree with each other.
		/// </summary>
		private void UpdateHealthBar(PlayerPanel panel, SlicklinePlayer player)
		{
			float maximum = Mathf.Max(1f, player.Health.MaximumHealth);
			float current = Mathf.Max(0f, player.Health.CurrentHealth);
			float health01 = current / maximum;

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

			panel.HealthFill.fillAmount = health01;

			// The trail holds for a beat, then slides down to the bar. Healing (or a restart) snaps
			// it up instantly - a trail that lagged upward would read as damage.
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

			panel.HealthLabel.text = player.IsAlive
				? Mathf.CeilToInt(current) + " HP"
				: "ELIMINATED";

			UpdatePanelHitFeedback(panel, player, health01);
		}

		/// <summary>
		/// The panel jolts and its edge of the screen flashes when its player is hit, and keeps
		/// glowing while that player is close to death. Two players share one screen, so every
		/// warning has to say who it is about - here that is the side it appears on.
		/// </summary>
		private void UpdatePanelHitFeedback(PlayerPanel panel, SlicklinePlayer player, float health01)
		{
			float sinceHit = Time.unscaledTime - panel.HitAt;
			float hit01 = Mathf.Clamp01(1f - sinceHit / Mathf.Max(0.01f, PanelHitDuration));

			if (panel.Root != null)
			{
				// A decaying rattle, not a slide: the offset is random each frame and shrinks to
				// nothing, so the panel settles exactly back where it started.
				float amplitude = hit01 * hit01 * 14f;
				panel.Root.anchoredPosition = panel.RestPosition + (amplitude > 0.01f
					? new Vector2(Random.Range(-amplitude, amplitude), Random.Range(-amplitude, amplitude))
					: Vector2.zero);
			}

			if (panel.Background != null)
			{
				panel.Background.color = Color.Lerp(new Color(0f, 0f, 0f, 0.45f),
					new Color(0.5f, 0.05f, 0.08f, 0.65f), hit01);
			}

			if (panel.EdgeGlow == null)
			{
				return;
			}

			float alpha = hit01 * 0.35f;
			Color color = player.RoleColor;

			bool critical = player.IsAlive && health01 <= CriticalHealth01;
			if (critical)
			{
				float pulse = 0.5f + Mathf.Sin(Time.unscaledTime * 6f) * 0.5f;
				alpha = Mathf.Max(alpha, 0.12f + pulse * 0.16f);
				color = new Color(1f, 0.25f, 0.25f);
			}
			else if (!player.IsAlive)
			{
				alpha = 0f;
			}

			panel.EdgeGlow.color = new Color(color.r, color.g, color.b, alpha);
		}

		/// <summary>Scales a chip up on activation and lets it settle back over a quarter second.</summary>
		private void UpdateChipPop(AbilityChip chip)
		{
			if (chip.Root == null || chip.Ability.LastUsedTime < 0f)
			{
				return;
			}

			float sinceUse = Time.time - chip.Ability.LastUsedTime;
			float pop = sinceUse < 0.25f ? 1f - sinceUse / 0.25f : 0f;
			chip.Root.localScale = Vector3.one * (1f + pop * 0.12f);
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
				state = oil.CurrentRefillPerSecond > oil.RefillOnOilPerSecond
					? "   [SOAKING - FAST REFUEL]"
					: "   [ON OIL - REFUELLING]";
				color = new Color(0.55f, 1f, 0.75f, 0.95f);
			}
			else if (oil.IsOnOil)
			{
				state = "   [ON OIL - FULL]";
				color = new Color(0.55f, 1f, 0.75f, 0.95f);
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

			// Belt and braces: the pop is normally triggered by the round manager's event, but the
			// counter is polled anyway, so a missed event still animates rather than silently
			// ticking over.
			if (_lastBeaconCount >= 0 && done != _lastBeaconCount)
			{
				_beaconPoppedAt = Time.unscaledTime;
			}
			_lastBeaconCount = done;

			if (_beaconRect != null)
			{
				float sincePop = Time.unscaledTime - _beaconPoppedAt;
				float pop = sincePop < 0.4f ? 1f - sincePop / 0.4f : 0f;
				_beaconRect.localScale = Vector3.one * (1f + pop * pop * 0.35f);
			}
		}

		/// <summary>
		/// Banner life cycle: a fast pop in, a hold, and a fade out, all on unscaled time so the
		/// round-end slow motion doesn't leave a callout hanging on screen at a third speed.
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
				Color hidden = _bannerLabel.color;
				if (hidden.a != 0f)
				{
					hidden.a = 0f;
					_bannerLabel.color = hidden;
				}
				return;
			}

			const float riseTime = 0.18f;
			float fadeTime = Mathf.Min(0.5f, _bannerDuration * 0.4f);

			float alpha = elapsed < riseTime
				? elapsed / riseTime
				: Mathf.Clamp01((_bannerDuration - elapsed) / fadeTime);

			Color color = _bannerLabel.color;
			color.a = alpha;
			_bannerLabel.color = color;

			if (_bannerRect != null)
			{
				float scale = elapsed < riseTime
					? Mathf.Lerp(1.3f, 1f, elapsed / riseTime)
					: 1f;
				_bannerRect.localScale = Vector3.one * scale;
			}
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
