using System.Collections.Generic;
using MoreMountains.TopDownEngine;
using UnityEngine;

namespace Slickline
{
	/// <summary>
	/// The 3D arena camera: a tilted top-down view that frames every living player, pulling back
	/// as they separate. Hand-written for the same reason the 2D ArenaCamera is - the project
	/// carries no Cinemachine dependency for sixty lines of behaviour.
	///
	/// The camera never yaws: north on the map sketch stays up on screen, so both players share
	/// one stable frame of reference, exactly like the 2D game.
	/// </summary>
	public class ArenaCamera3D : MonoBehaviour
	{
		[Header("Framing")]
		/// Downward tilt in degrees. 90 would be the flat 2D view; lower shows walls as walls.
		public float Pitch = 58f;
		/// Distance used when both players stand on the same spot.
		public float MinimumDistance = 18f;
		/// Hard ceiling, matching the 2D camera's MaximumSize role.
		public float MaximumDistance = 40f;
		/// Fraction of the distance the focus slides south. A tilted camera shows far more
		/// ground beyond the focus than in front of it, so an unbiased midpoint pins the
		/// southern player to the bottom edge of the screen.
		public float SouthBias = 0.10f;
		/// How much of the players' separation is added to the distance.
		public float SpreadFactor = 0.75f;
		/// Extra world units of margin kept around the players.
		public float FollowSharpness = 5f;

		[Header("Arena")]
		/// Centre of the playable area, used to clamp the focus point.
		public Vector2 ArenaCentre = Vector2.zero;
		/// Size of the playable area in world units (x, z).
		public Vector2 ArenaSize = new Vector2(40f, 32f);
		/// How far past the arena edge the focus may drift, so a cornered player is not pinned
		/// to the screen edge. Same rationale as the 2D camera's overshoot.
		public float EdgeOvershoot = 4f;

		private readonly List<Character> _targets = new List<Character>();
		private Vector3 _focus;
		private float _distance;

		// --- screen shake, same contract as the 2D ArenaCamera.Shake ------------------------
		private static float _shakeStrength;
		private static float _shakeDuration;
		private float _shakeTime;

		/// <summary>Strongest request wins rather than summing, so a held weapon rattles
		/// steadily instead of climbing into an unreadable wobble.</summary>
		public static void Shake(float strength, float duration)
		{
			if (strength > _shakeStrength)
			{
				_shakeStrength = strength;
				_shakeDuration = duration;
			}
		}

		private void Start()
		{
			RefreshTargets();
			_focus = CurrentFocus();
			_distance = MinimumDistance;
			SnapToFocus(1f);
		}

		/// <summary>Players are found rather than wired, so the camera works in any scene that
		/// contains characters, including test scenes with only one.</summary>
		public void RefreshTargets()
		{
			_targets.Clear();
#if UNITY_2023_1_OR_NEWER
			Character[] all = Object.FindObjectsByType<Character>(FindObjectsSortMode.None);
#else
			Character[] all = Object.FindObjectsOfType<Character>();
#endif
			for (int i = 0; i < all.Length; i++)
			{
				if (all[i].CharacterType == Character.CharacterTypes.Player)
				{
					_targets.Add(all[i]);
				}
			}
		}

		private Vector3 CurrentFocus()
		{
			if (_targets.Count == 0)
			{
				return new Vector3(ArenaCentre.x, 0f, ArenaCentre.y);
			}

			Vector3 sum = Vector3.zero;
			int alive = 0;
			for (int i = 0; i < _targets.Count; i++)
			{
				if (_targets[i] == null || !_targets[i].gameObject.activeInHierarchy)
				{
					continue;
				}
				sum += _targets[i].transform.position;
				alive++;
			}

			if (alive == 0)
			{
				return _focus;
			}

			Vector3 focus = sum / alive;
			focus.y = 0f;

			float halfWidth = ArenaSize.x * 0.5f + EdgeOvershoot;
			float halfDepth = ArenaSize.y * 0.5f + EdgeOvershoot;
			focus.x = Mathf.Clamp(focus.x, ArenaCentre.x - halfWidth, ArenaCentre.x + halfWidth);
			focus.z = Mathf.Clamp(focus.z, ArenaCentre.y - halfDepth, ArenaCentre.y + halfDepth);
			return focus;
		}

		private float CurrentSpread()
		{
			float spread = 0f;
			for (int i = 0; i < _targets.Count; i++)
			{
				for (int j = i + 1; j < _targets.Count; j++)
				{
					if (_targets[i] == null || _targets[j] == null)
					{
						continue;
					}
					spread = Mathf.Max(spread,
						Vector3.Distance(_targets[i].transform.position, _targets[j].transform.position));
				}
			}
			return spread;
		}

		private void LateUpdate()
		{
			float blend = 1f - Mathf.Exp(-FollowSharpness * Time.deltaTime);
			SnapToFocus(blend);
		}

		private void SnapToFocus(float blend)
		{
			_focus = Vector3.Lerp(_focus, CurrentFocus(), blend);

			float wanted = Mathf.Clamp(MinimumDistance + CurrentSpread() * SpreadFactor,
				MinimumDistance, MaximumDistance);
			_distance = Mathf.Lerp(_distance, wanted, blend);

			Quaternion rotation = Quaternion.Euler(Pitch, 0f, 0f);
			Vector3 aim = _focus + Vector3.back * (_distance * SouthBias);
			Vector3 position = aim - rotation * Vector3.forward * _distance;

			// Shake displaces the camera, never the rotation: a rotating shake at this pitch
			// reads as the floor tilting.
			if (_shakeDuration > 0f)
			{
				_shakeTime += Time.deltaTime;
				if (_shakeTime >= _shakeDuration)
				{
					_shakeStrength = 0f;
					_shakeDuration = 0f;
					_shakeTime = 0f;
				}
				else
				{
					float falloff = 1f - _shakeTime / _shakeDuration;
					position += (Vector3)(Random.insideUnitCircle * _shakeStrength * falloff);
				}
			}

			transform.SetPositionAndRotation(position, rotation);
		}
	}
}
