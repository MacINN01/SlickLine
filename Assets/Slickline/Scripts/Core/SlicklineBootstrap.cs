using UnityEngine;

namespace Slickline
{
	/// <summary>
	/// Runtime settings that have to be applied in code rather than in Project Settings:
	/// frame rate target and vsync. Sits on the Managers object.
	/// </summary>
	public class SlicklineBootstrap : MonoBehaviour
	{
		[Tooltip("60 is the target the brief asks for. Set to -1 to run uncapped for profiling.")]
		public int TargetFrameRate = 60;

		private void Awake()
		{
			// vsync would override targetFrameRate, so it has to go first.
			QualitySettings.vSyncCount = 0;
			Application.targetFrameRate = TargetFrameRate;
		}
	}
}
