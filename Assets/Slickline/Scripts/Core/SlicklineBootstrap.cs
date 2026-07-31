using UnityEngine;

namespace Slickline
{
	/// <summary>
	/// Runtime settings that have to be applied in code rather than in Project Settings:
	/// frame rate target, vsync, and the Slick's visual identity. Sits on the Managers object.
	/// </summary>
	public class SlicklineBootstrap : MonoBehaviour
	{
		[Tooltip("60 is the target the brief asks for. Set to -1 to run uncapped for profiling.")]
		public int TargetFrameRate = 60;

		[Header("Slick identity")]
		[Tooltip("Multiplied into the Slick's body sprites. Both characters share one art-pack sprite, and until this existed the only difference between them on screen was the colour of the disc under their feet - in a chase game the two sides have to read at a glance. The Slick is the thing that lives in oil, so it wears it.")]
		public Color SlickBodyTint = new Color(0.5f, 0.42f, 0.62f);

		[Tooltip("The Slick is slightly bigger than the Hunter - a monster, not a second soldier.")]
		public float SlickScale = 1.12f;

		private void Awake()
		{
			// vsync would override targetFrameRate, so it has to go first.
			QualitySettings.vSyncCount = 0;
			Application.targetFrameRate = TargetFrameRate;

			DressSlick();

			// Runtime-spawned like SlicklineAudio, so the saved scene needs no wiring and every
			// rebuild gets the depot's atmosphere for free.
			if (GetComponent<ArenaAmbience>() == null)
			{
				gameObject.AddComponent<ArenaAmbience>();
			}
		}

		/// <summary>
		/// Applied here, in Awake, and not later: SlowEffect and SlickConcealment both cache the
		/// renderers' colours during their own initialisation (which runs in the Start phase, after
		/// every Awake), so a tint applied now is what they cache and restore to. Applied any later
		/// it would be silently undone the first time a slow wore off.
		/// </summary>
		private void DressSlick()
		{
			foreach (SlicklinePlayer player in FindObjectsOfType<SlicklinePlayer>())
			{
				if (player.Role != PlayerRole.Slick)
				{
					continue;
				}

				foreach (SpriteRenderer renderer in player.GetComponentsInChildren<SpriteRenderer>())
				{
					// The disc under its feet stays the role colour - that is the HUD's legend.
					if (renderer.gameObject.name == "Base")
					{
						continue;
					}

					Color color = renderer.color;
					renderer.color = new Color(color.r * SlickBodyTint.r, color.g * SlickBodyTint.g,
						color.b * SlickBodyTint.b, color.a);
				}

				player.transform.localScale = player.transform.localScale * SlickScale;
			}
		}
	}
}
