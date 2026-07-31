using System.Collections.Generic;
using UnityEngine;

namespace Slickline
{
	/// <summary>
	/// One room a beacon can stand in.
	///
	/// The name is data rather than array order because the layout gets discussed by room ("A2 and
	/// both B rooms"), and because the leading letter is what groups the rooms for the spread rule
	/// in <see cref="BeaconSpawner"/>. Positions are world space, already through the builder's
	/// map scale.
	/// </summary>
	[System.Serializable]
	public class BeaconSpawnSlot
	{
		[Tooltip("Room name. The leading letter is the group: A1/A2/A3 north and west, B1/B2 south.")]
		public string Label = "A1";

		public Vector2 Position;

		/// <summary>Leading letter of the label, uppercased. Empty for an unlabelled slot.</summary>
		public string Group =>
			string.IsNullOrEmpty(Label) ? string.Empty : Label.Substring(0, 1).ToUpperInvariant();
	}

	/// <summary>
	/// Deals the three beacons out across the depot's rooms at the start of every round, so the
	/// same map never opens from the same board twice.
	///
	/// Rooms rather than free random points: this arena is a floor plan, and a beacon dropped at an
	/// arbitrary coordinate lands inside the wedge, behind the centre room's sill or on top of a
	/// crate. Its 3.5 m capture ring also has to sit in open floor to be walked into and contested
	/// at all. Five hand-placed room anchors keep every draw playable.
	///
	/// The spread rule is why the letters are groups: a plain three-of-five draw can legally return
	/// A1+A2+A3 and put every objective in the northern half, which hands the round to whoever
	/// starts up there. <see cref="MinimumPerGroup"/> makes each group contribute before the draw
	/// is filled out, leaving nine boards that all straddle the building.
	///
	/// Placement happens in Awake - before Beacon.Start registers with the round manager, and long
	/// before any Update reads a position - so the HUD, the Slick AI and the oil seal never see the
	/// spot the scene was saved with. The lighting rig parks an amber glow and a rotating hazard
	/// cone on each beacon from a separate hierarchy; those are named by index and moved along with
	/// the beacon they belong to, or the room would light up where nothing is.
	/// </summary>
	[DisallowMultipleComponent]
	public class BeaconSpawner : MonoBehaviour
	{
		[Header("Rooms")]
		[Tooltip("Every room a beacon may occupy, in world space. More rooms than beacons is the point.")]
		public BeaconSpawnSlot[] Slots =
		{
			new BeaconSpawnSlot { Label = "A1", Position = new Vector2(11f, 22f) },
			new BeaconSpawnSlot { Label = "A2", Position = new Vector2(-9.4f, 10.8f) },
			new BeaconSpawnSlot { Label = "A3", Position = new Vector2(-35f, 1f) },
			new BeaconSpawnSlot { Label = "B1", Position = new Vector2(4f, -23f) },
			new BeaconSpawnSlot { Label = "B2", Position = new Vector2(20f, -23f) }
		};

		[Header("Selection")]
		[Tooltip("Off parks the beacons in authored room order - useful when comparing two runs.")]
		public bool Randomize = true;

		[Tooltip("Rooms each group must contribute before the rest of the draw is filled in. " +
		         "1 guarantees the objectives are never all in one half of the building.")]
		public int MinimumPerGroup = 1;

		[Tooltip("-1 draws a fresh layout every round. Any other value reproduces one exactly.")]
		public int Seed = -1;

		[Header("Dressing")]
		[Tooltip("Lighting-rig objects named <prefix><index>, matched to the beacon of the same " +
		         "index and moved with it. The scene builder names them in the same loop.")]
		public string[] AttachmentPrefixes = { "BeaconGlow_", "BeaconSweep_" };

		[Header("Editor")]
		[Tooltip("Radius the room gizmos are drawn at. Match the beacons' capture radius.")]
		public float GizmoRadius = 3.5f;

		/// <summary>Rooms used this round, in the order beacons were assigned to them.</summary>
		public IReadOnlyList<string> Layout => _layout;

		/// <summary>The seed the layout was drawn with, so a run can be reproduced from its log.</summary>
		public int LastSeed { get; private set; }

		private readonly List<string> _layout = new List<string>();

		private void Awake()
		{
			PlaceBeacons();
		}

		private void PlaceBeacons()
		{
			_layout.Clear();

			Beacon[] beacons = CollectBeacons();
			if (beacons.Length == 0 || Slots == null || Slots.Length == 0)
			{
				return;
			}

			List<int> chosen = ChooseSlots(Mathf.Min(beacons.Length, Slots.Length));

			for (int i = 0; i < chosen.Count; i++)
			{
				BeaconSpawnSlot slot = Slots[chosen[i]];
				MoveTo(beacons[i].transform, slot.Position);
				MoveAttachments(i, slot.Position);
				_layout.Add(slot.Label);
			}

			// More beacons than rooms is a mis-set-up scene, not a crash: the extras keep the
			// positions the scene was saved with, and the log says so.
			if (beacons.Length > chosen.Count)
			{
				Debug.LogWarning($"[BeaconSpawner] {beacons.Length} beacons but only {Slots.Length} " +
				                 "rooms - the extras stayed where the scene put them.");
			}

			Debug.Log($"[BeaconSpawner] layout {string.Join(", ", _layout)} (seed {LastSeed})");
		}

		/// <summary>
		/// Beacons parented under this object, in hierarchy order. Falls back to a scene-wide
		/// search - sorted by name, because FindObjectsOfType's order is not defined - so the
		/// component still works if it is hung off the managers instead of the beacon root.
		/// </summary>
		private Beacon[] CollectBeacons()
		{
			Beacon[] children = GetComponentsInChildren<Beacon>(true);
			if (children.Length > 0)
			{
				return children;
			}

			Beacon[] all = FindObjectsOfType<Beacon>(true);
			System.Array.Sort(all, (a, b) => string.CompareOrdinal(a.name, b.name));
			return all;
		}

		/// <summary>
		/// The glow and the hazard sweep live under the lighting rig rather than under the beacon,
		/// so they have to be dragged along by hand. Index, not distance: the builder creates
		/// BeaconGlow_i and BeaconSweep_i in the same loop that creates Beacon_(i+1), and a missing
		/// one is fine - a scene without the lighting rig still plays.
		/// </summary>
		private void MoveAttachments(int index, Vector2 position)
		{
			if (AttachmentPrefixes == null)
			{
				return;
			}

			for (int i = 0; i < AttachmentPrefixes.Length; i++)
			{
				GameObject attachment = GameObject.Find(AttachmentPrefixes[i] + index);
				if (attachment != null)
				{
					MoveTo(attachment.transform, position);
				}
			}
		}

		/// <summary>Moves in the XY plane only: the tilted camera reads Z as height.</summary>
		private static void MoveTo(Transform target, Vector2 position)
		{
			target.position = new Vector3(position.x, position.y, target.position.z);
		}

		private List<int> ChooseSlots(int count)
		{
			List<int> order = new List<int>(Slots.Length);
			for (int i = 0; i < Slots.Length; i++)
			{
				order.Add(i);
			}

			if (!Randomize)
			{
				LastSeed = Seed;
				return order.GetRange(0, count);
			}

			LastSeed = Seed >= 0 ? Seed : System.DateTime.Now.Ticks.GetHashCode();
			Shuffle(order, new System.Random(LastSeed));

			if (MinimumPerGroup <= 0)
			{
				return order.GetRange(0, count);
			}

			// Pass one hands every group its quota, walking the already-shuffled order so which
			// room represents a group stays random. Pass two fills the remainder.
			List<int> chosen = new List<int>(count);
			Dictionary<string, int> takenPerGroup = new Dictionary<string, int>();

			for (int i = 0; i < order.Count && chosen.Count < count; i++)
			{
				string group = Slots[order[i]].Group;
				takenPerGroup.TryGetValue(group, out int taken);
				if (taken >= MinimumPerGroup)
				{
					continue;
				}

				takenPerGroup[group] = taken + 1;
				chosen.Add(order[i]);
			}

			for (int i = 0; i < order.Count && chosen.Count < count; i++)
			{
				if (!chosen.Contains(order[i]))
				{
					chosen.Add(order[i]);
				}
			}

			return chosen;
		}

		private static void Shuffle(List<int> values, System.Random random)
		{
			for (int i = values.Count - 1; i > 0; i--)
			{
				int j = random.Next(i + 1);
				(values[i], values[j]) = (values[j], values[i]);
			}
		}

		private void OnDrawGizmos()
		{
			if (Slots == null)
			{
				return;
			}

			// Drawn unselected: the whole point of the room table is seeing every possible board at
			// a glance while moving walls around.
			for (int i = 0; i < Slots.Length; i++)
			{
				BeaconSpawnSlot slot = Slots[i];
				Gizmos.color = slot.Group == "A"
					? new Color(0.55f, 0.78f, 0.95f, 0.35f)
					: new Color(0.95f, 0.72f, 0.35f, 0.35f);
				Gizmos.DrawWireSphere(slot.Position, GizmoRadius);
			}
		}
	}
}
