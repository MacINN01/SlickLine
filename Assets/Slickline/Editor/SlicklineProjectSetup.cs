using UnityEditor;
using UnityEngine;

namespace Slickline.EditorTools
{
	/// <summary>
	/// One-shot, re-runnable project configuration.
	///
	/// Everything this project needs from Unity's global settings (layers, input axes, 2D mode,
	/// physics) is set here in code rather than by hand, so a second developer can read exactly
	/// what the project expects instead of hunting through the Project Settings window.
	///
	/// Run it from the menu: Slickline / Setup / Configure Project
	/// or from the command line: -executeMethod Slickline.EditorTools.SlicklineProjectSetup.Configure
	/// </summary>
	public static class SlicklineProjectSetup
	{
		// The TopDown Engine's LayerManager hardcodes these layer indices, so they are not optional.
		// (see TopDownEngine/Common/Scripts/Managers/LayerManager.cs)
		private static readonly (int index, string name)[] RequiredLayers =
		{
			(8, "Obstacles"),
			(9, "Ground"),
			(10, "Player"),
			(13, "Enemies"),
			(15, "Hole"),
			(16, "MovingPlatform"),
			(17, "FallingPlatform"),
			(18, "Projectile")
		};

		[MenuItem("Slickline/Setup/Configure Project")]
		public static void Configure()
		{
			ConfigureLayers();
			ConfigureInputAxes();
			ConfigureInputHandling();
			ConfigurePlayerSettings();
			Configure2DPhysics();

			AssetDatabase.SaveAssets();
			Debug.Log("[Slickline] Project configured (layers, input axes, player settings, 2D physics).");
		}

		#region Layers

		private static void ConfigureLayers()
		{
			SerializedObject tagManager = new SerializedObject(
				AssetDatabase.LoadAllAssetsAtPath("ProjectSettings/TagManager.asset")[0]);
			SerializedProperty layers = tagManager.FindProperty("layers");

			foreach ((int index, string name) in RequiredLayers)
			{
				SerializedProperty layer = layers.GetArrayElementAtIndex(index);
				if (layer.stringValue != name)
				{
					layer.stringValue = name;
				}
			}

			tagManager.ApplyModifiedPropertiesWithoutUndo();
		}

		#endregion

		#region Input

		/// <summary>
		/// Describes one entry in Unity's legacy Input Manager.
		/// The TopDown Engine's InputManager reads axes named "{PlayerID}_Horizontal" etc. and
		/// buttons named "{PlayerID}_Shoot" etc., so every entry below follows that convention.
		/// </summary>
		private struct AxisDefinition
		{
			public string Name;
			public string NegativeButton;
			public string PositiveButton;
			public string AltNegativeButton;
			public string AltPositiveButton;
			public float Gravity;
			public float Dead;
			public float Sensitivity;
			public bool Snap;
			public bool Invert;
			public int Type;    // 0 = key/mouse button, 1 = mouse movement, 2 = joystick axis
			public int Axis;    // 0-based joystick axis index
			public int JoyNum;  // 0 = all joysticks, 1 = joystick 1, ...
		}

		private static AxisDefinition KeyAxis(string name, string negative, string positive,
			string altNegative = "", string altPositive = "")
		{
			return new AxisDefinition
			{
				Name = name,
				NegativeButton = negative,
				PositiveButton = positive,
				AltNegativeButton = altNegative,
				AltPositiveButton = altPositive,
				Gravity = 1000f,
				Dead = 0.001f,
				Sensitivity = 1000f,
				Snap = true,
				Type = 0
			};
		}

		private static AxisDefinition Button(string name, string key, string altKey = "")
		{
			return new AxisDefinition
			{
				Name = name,
				PositiveButton = key,
				AltPositiveButton = altKey,
				Gravity = 1000f,
				Dead = 0.001f,
				Sensitivity = 1000f,
				Type = 0
			};
		}

		private static AxisDefinition JoyAxis(string name, int axis, int joyNum, bool invert = false)
		{
			return new AxisDefinition
			{
				Name = name,
				Dead = 0.2f,
				Sensitivity = 1f,
				Invert = invert,
				Type = 2,
				Axis = axis,
				JoyNum = joyNum
			};
		}

		private static void ConfigureInputAxes()
		{
			SerializedObject inputManager = new SerializedObject(
				AssetDatabase.LoadAllAssetsAtPath("ProjectSettings/InputManager.asset")[0]);
			SerializedProperty axes = inputManager.FindProperty("m_Axes");

			// Start from a clean slate, then rebuild every axis this project uses.
			// Unity's defaults (Fire1, Jump, ...) are unused here and only add noise.
			axes.ClearArray();

			// --- shared / engine axes -------------------------------------------------------
			AddAxis(axes, new AxisDefinition
			{
				Name = "Mouse X", Dead = 0f, Sensitivity = 0.1f, Type = 1, Axis = 0
			});
			AddAxis(axes, new AxisDefinition
			{
				Name = "Mouse Y", Dead = 0f, Sensitivity = 0.1f, Type = 1, Axis = 1
			});
			AddAxis(axes, Button("Submit", "return", "space"));
			AddAxis(axes, Button("Cancel", "escape"));

			// uGUI's StandaloneInputModule reads "Horizontal" and "Vertical" by name, every frame,
			// inside ShouldActivateModule. Wiping the axis list above removed them, and a missing
			// axis does not return zero - Input.GetAxisRaw throws. The throw happens before the
			// module can activate, so EventSystem.currentInputModule stays null forever and *no
			// uGUI button in the project is clickable*. It cost nothing visible for a long time
			// because the only button in the game was the end screen's Restart, which has an
			// "or press R" fallback sitting right next to it.
			//
			// Bound to Player 1's WASD and pad only, deliberately *not* to the arrow keys. Menus in
			// this game belong to the Hunter, who has the mouse and WASD; the arrows are the Slick's
			// movement, and binding them here would mean a Slick walking around at the end screen
			// was also driving the UI selection behind it.
			AddAxis(axes, KeyAxis("Horizontal", "a", "d"));
			AddAxis(axes, JoyAxis("Horizontal", 0, 1));
			AddAxis(axes, KeyAxis("Vertical", "s", "w"));
			AddAxis(axes, JoyAxis("Vertical", 1, 1, invert: true));

			// --- Player 1 : the Hunter (WASD + mouse aim) -----------------------------------
			AddPlayerAxes(axes, "Player1",
				left: "a", right: "d", down: "s", up: "w",
				shoot: "mouse 0", secondaryShoot: "q", dash: "left shift", interact: "e",
				reload: "r", switchWeapon: "tab", pause: "escape",
				joystick: 1);

			// --- Player 2 : the Slick (arrow keys + right-hand modifiers) -------------------
			AddPlayerAxes(axes, "Player2",
				left: "left", right: "right", down: "down", up: "up",
				shoot: "right ctrl", secondaryShoot: "right ctrl", dash: "right shift", interact: "return",
				reload: "delete", switchWeapon: "end", pause: "escape",
				joystick: 2);

			inputManager.ApplyModifiedPropertiesWithoutUndo();
		}

		private static void AddPlayerAxes(SerializedProperty axes, string playerID,
			string left, string right, string down, string up,
			string shoot, string secondaryShoot, string dash, string interact,
			string reload, string switchWeapon, string pause, int joystick)
		{
			// Movement: keyboard axes plus the matching gamepad stick.
			AddAxis(axes, KeyAxis(playerID + "_Horizontal", left, right));
			AddAxis(axes, JoyAxis(playerID + "_Horizontal", 0, joystick));
			AddAxis(axes, KeyAxis(playerID + "_Vertical", down, up));
			AddAxis(axes, JoyAxis(playerID + "_Vertical", 1, joystick, invert: true));

			// Aim stick (the Hunter also supports mouse aim, handled by WeaponAim2D).
			AddAxis(axes, JoyAxis(playerID + "_SecondaryHorizontal", 3, joystick));
			AddAxis(axes, JoyAxis(playerID + "_SecondaryVertical", 4, joystick, invert: true));

			// Analog triggers. The engine reads these as axes, not buttons.
			AddAxis(axes, JoyAxis(playerID + "_ShootAxis", 9, joystick));
			AddAxis(axes, JoyAxis(playerID + "_SecondaryShootAxis", 10, joystick));
			AddAxis(axes, JoyAxis(playerID + "_CameraRotationAxis", 3, joystick));

			// Buttons. Names must match InputManager.InitializeButtons() in the TopDown Engine.
			string joyPrefix = "joystick " + joystick + " button ";
			AddAxis(axes, Button(playerID + "_Shoot", shoot, joyPrefix + "5"));
			AddAxis(axes, Button(playerID + "_SecondaryShoot", secondaryShoot, joyPrefix + "4"));
			AddAxis(axes, Button(playerID + "_Dash", dash, joyPrefix + "0"));
			AddAxis(axes, Button(playerID + "_Interact", interact, joyPrefix + "2"));
			AddAxis(axes, Button(playerID + "_Reload", reload, joyPrefix + "3"));
			AddAxis(axes, Button(playerID + "_SwitchWeapon", switchWeapon, joyPrefix + "1"));
			AddAxis(axes, Button(playerID + "_Pause", pause, joyPrefix + "7"));
			// Unused by this game, but the engine's InputManager expects them to exist.
			AddAxis(axes, Button(playerID + "_Jump", "none"));
			AddAxis(axes, Button(playerID + "_Run", "none"));
			AddAxis(axes, Button(playerID + "_Crouch", "none"));
			AddAxis(axes, Button(playerID + "_TimeControl", "none"));
			AddAxis(axes, Button(playerID + "_SwitchCharacter", "none"));
		}

		private static void AddAxis(SerializedProperty axes, AxisDefinition definition)
		{
			axes.InsertArrayElementAtIndex(axes.arraySize);
			SerializedProperty axis = axes.GetArrayElementAtIndex(axes.arraySize - 1);

			axis.FindPropertyRelative("m_Name").stringValue = definition.Name;
			axis.FindPropertyRelative("descriptiveName").stringValue = string.Empty;
			axis.FindPropertyRelative("descriptiveNegativeName").stringValue = string.Empty;
			axis.FindPropertyRelative("negativeButton").stringValue = definition.NegativeButton ?? string.Empty;
			axis.FindPropertyRelative("positiveButton").stringValue = definition.PositiveButton ?? string.Empty;
			axis.FindPropertyRelative("altNegativeButton").stringValue = definition.AltNegativeButton ?? string.Empty;
			axis.FindPropertyRelative("altPositiveButton").stringValue = definition.AltPositiveButton ?? string.Empty;
			axis.FindPropertyRelative("gravity").floatValue = definition.Gravity;
			axis.FindPropertyRelative("dead").floatValue = definition.Dead;
			axis.FindPropertyRelative("sensitivity").floatValue = definition.Sensitivity;
			axis.FindPropertyRelative("snap").boolValue = definition.Snap;
			axis.FindPropertyRelative("invert").boolValue = definition.Invert;
			axis.FindPropertyRelative("type").intValue = definition.Type;
			axis.FindPropertyRelative("axis").intValue = definition.Axis;
			axis.FindPropertyRelative("joyNum").intValue = definition.JoyNum;
		}

		#endregion

		#region Player settings & physics

		private static void ConfigurePlayerSettings()
		{
			PlayerSettings.companyName = "Slickline";
			PlayerSettings.productName = "Slickline";
			PlayerSettings.defaultScreenWidth = 1600;
			PlayerSettings.defaultScreenHeight = 900;
			PlayerSettings.fullScreenMode = FullScreenMode.Windowed;
			PlayerSettings.runInBackground = true;
			PlayerSettings.defaultInterfaceOrientation = UIOrientation.LandscapeLeft;

			// 2D editor behaviour: new sprites/scenes default to 2D, gizmos face the camera.
			EditorSettings.defaultBehaviorMode = EditorBehaviorMode.Mode2D;

			// Uncapped by vsync so the in-game FPS counter reflects real headroom;
			// SlicklineBootstrap caps to 60 at runtime.
			QualitySettings.vSyncCount = 0;
		}

		/// <summary>
		/// Forces Active Input Handling to "Both".
		///
		/// Importing TopDown Engine v5 sets this project to the Input System package *only*, which
		/// makes every legacy UnityEngine.Input read throw at runtime - the whole game goes
		/// unresponsive while still compiling and building cleanly. This project's input stack is
		/// legacy throughout (the engine's InputManager plus the axes generated above), so the
		/// setting has to come back. "Both" rather than "Old" so the Input System package stays
		/// usable if we migrate later.
		///
		/// Codified here rather than clicked once in Player Settings because re-importing the
		/// engine silently resets it.
		/// </summary>
		private static void ConfigureInputHandling()
		{
			SerializedObject playerSettings = new SerializedObject(
				AssetDatabase.LoadAllAssetsAtPath("ProjectSettings/ProjectSettings.asset")[0]);

			// 0 = Input Manager (Old), 1 = Input System Package (New), 2 = Both
			SerializedProperty inputHandler = playerSettings.FindProperty("activeInputHandler");
			if (inputHandler != null && inputHandler.intValue != 2)
			{
				inputHandler.intValue = 2;
				playerSettings.ApplyModifiedPropertiesWithoutUndo();
				Debug.Log("[Slickline] Active Input Handling set to Both (was " +
				          inputHandler.intValue + "). An editor restart may be needed for this to apply.");
			}
		}

		private static void Configure2DPhysics()
		{
			Object physics2DSettings = AssetDatabase.LoadAllAssetsAtPath("ProjectSettings/Physics2DSettings.asset")[0];
			SerializedObject settings = new SerializedObject(physics2DSettings);

			// Top-down: no gravity, ever.
			SerializedProperty gravity = settings.FindProperty("m_Gravity");
			if (gravity != null)
			{
				gravity.vector2Value = Vector2.zero;
			}

			settings.ApplyModifiedPropertiesWithoutUndo();
		}

		#endregion
	}
}
