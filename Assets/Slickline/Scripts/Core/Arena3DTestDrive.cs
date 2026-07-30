using System.Collections.Generic;
using MoreMountains.TopDownEngine;
using UnityEngine;

namespace Slickline
{
	/// <summary>
	/// Editor test aid for the 3D arena: drives both players through a scripted loop so a
	/// screenshot series can prove movement, orientation and wall collision without hands on
	/// the keyboard. Never placed in a scene - it is added at runtime by the verification pass
	/// and destroys itself when the pattern completes.
	/// </summary>
	public class Arena3DTestDrive : MonoBehaviour
	{
		public float SegmentSeconds = 1.6f;

		private readonly List<CharacterMovement> _movers = new List<CharacterMovement>();
		private float _clock;

		// One heading per segment, per player: Hunter first, Slick second. The final Hunter leg
		// runs it into the truck-lane wall on purpose - the screenshot shows it stopped there.
		private static readonly Vector2[][] Legs =
		{
			new[] { new Vector2(1f, 0f), new Vector2(-1f, 0.4f) },
			new[] { new Vector2(0f, 1f), new Vector2(-1f, -0.6f) },
			new[] { new Vector2(1f, 0.5f), new Vector2(0f, -1f) },
			new[] { new Vector2(1f, 0f), new Vector2(1f, 0f) }
		};

		private void Start()
		{
#if UNITY_2023_1_OR_NEWER
			Character[] all = Object.FindObjectsByType<Character>(FindObjectsSortMode.None);
#else
			Character[] all = Object.FindObjectsOfType<Character>();
#endif
			System.Array.Sort(all, (a, b) => string.CompareOrdinal(a.PlayerID, b.PlayerID));
			for (int i = 0; i < all.Length; i++)
			{
				CharacterMovement movement = all[i].GetComponent<CharacterMovement>();
				if (movement != null)
				{
					_movers.Add(movement);
					movement.ScriptDrivenInput = true;
				}
			}
		}

		private void Update()
		{
			_clock += Time.deltaTime;
			int leg = Mathf.FloorToInt(_clock / SegmentSeconds);

			if (leg >= Legs.Length)
			{
				for (int i = 0; i < _movers.Count; i++)
				{
					_movers[i].SetMovement(Vector2.zero);
					_movers[i].ScriptDrivenInput = false;
				}
				Destroy(gameObject);
				return;
			}

			for (int i = 0; i < _movers.Count && i < Legs[leg].Length; i++)
			{
				_movers[i].SetMovement(Legs[leg][i]);
			}
		}
	}
}
