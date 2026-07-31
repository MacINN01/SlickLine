using System.Collections.Generic;
using UnityEngine;

namespace Slickline
{
	/// <summary>
	/// A coarse walkability grid over the arena, plus a breadth-first flow field rooted at whoever
	/// is asking.
	///
	/// The bot used to steer on whiskers alone, which is fine in a field and useless in a depot.
	/// Every goal on the far side of a wall became milling in a corner until the no-progress timer
	/// gave up on it, and once the far beacons were all shelved the bot settled into its own oil
	/// and never left - it claimed the one beacon it could see and then camped. Whiskers cannot
	/// find a doorway two rooms away; a grid can.
	///
	/// One bake at startup - a circle overlap per cell at the character's own radius, so "open"
	/// means the body actually fits, not merely that the centre point is empty - and one flood
	/// whenever the asker steps into a new cell. At one cell per world unit the depot is 88x88, so
	/// a full flood is a few thousand int writes: cheaper per second than the physics casts the
	/// whiskers already fire every frame.
	///
	/// The field is rooted at the SOURCE rather than the goal, which lets a single flood answer all
	/// three questions the bot actually has - can I reach that beacon, how far is it by road rather
	/// than by ruler, and which way is the first step. The last one comes from walking down the
	/// gradient backwards from the goal.
	/// </summary>
	public class ArenaNav
	{
		/// <summary>World units per nav cell. The depot's narrowest doorway is 4 units wide.</summary>
		public const float CellSize = 1f;

		private const int Unreachable = -1;

		/// <summary>Rings searched outward when a queried point lands inside a wall.</summary>
		private const int OpenSearchRadius = 3;

		private readonly int _width;
		private readonly int _height;
		private readonly Vector2 _origin;
		private readonly bool[] _open;
		private readonly int[] _distance;

		// BFS visits every cell at most once, so a plain array used as a queue is enough - no ring
		// buffer, no Queue<int> allocation per flood.
		private readonly int[] _queue;

		private int _fieldSource = -1;
		private bool _hasField;

		/// <summary>Open cells in the bake. Zero means the bake found nothing but wall - a broken mask.</summary>
		public int OpenCellCount { get; private set; }

		/// <summary>
		/// Bakes a grid covering the oil field, which is authored to cover the whole playfield.
		/// Returns null when there is no oil field to take bounds from, which is the caller's cue
		/// to fall back to whisker steering rather than to fail.
		/// </summary>
		public static ArenaNav Build(float bodyRadius, LayerMask obstacleMask)
		{
			OilField field = OilField.Instance;
			if (field == null)
			{
				return null;
			}

			return new ArenaNav(field.transform.position, field.ArenaSize, bodyRadius, obstacleMask);
		}

		private ArenaNav(Vector2 centre, Vector2 size, float bodyRadius, LayerMask obstacleMask)
		{
			_width = Mathf.Max(1, Mathf.RoundToInt(size.x / CellSize));
			_height = Mathf.Max(1, Mathf.RoundToInt(size.y / CellSize));
			_origin = centre - size * 0.5f;

			int count = _width * _height;
			_open = new bool[count];
			_distance = new int[count];
			_queue = new int[count];

			// Triggers excluded: pickups, beacon rings and the truck's resupply zone are all
			// triggers, and none of them stop a character.
			ContactFilter2D filter = new ContactFilter2D { useTriggers = false };
			filter.SetLayerMask(obstacleMask);
			List<Collider2D> hits = new List<Collider2D>(4);

			for (int y = 0; y < _height; y++)
			{
				int row = y * _width;
				for (int x = 0; x < _width; x++)
				{
					bool clear = Physics2D.OverlapCircle(CellCentre(x, y), bodyRadius, filter, hits) == 0;
					_open[row + x] = clear;
					if (clear)
					{
						OpenCellCount++;
					}
				}
			}
		}

		#region Queries

		/// <summary>
		/// The point to steer at on the way from `from` to `to`: the cell roughly `lookaheadCells`
		/// steps along the route, so the bot aims at the doorway it is heading for instead of at
		/// the wall the goal happens to sit behind. Goals nearer than the lookahead return the goal
		/// itself. False means no route exists - the caller should pick a different goal rather
		/// than push into geometry.
		/// </summary>
		public bool TryGetWaypoint(Vector2 from, Vector2 to, int lookaheadCells, out Vector2 waypoint)
		{
			waypoint = to;
			if (!TryGetGoalIndex(from, to, out int goal))
			{
				return false;
			}

			int cursor = goal;
			// The walk is strictly downhill, so the distance itself bounds the number of steps.
			int guard = _distance[goal] + 1;
			while (_distance[cursor] > lookaheadCells && guard-- > 0)
			{
				int step = LowerNeighbour(cursor);
				if (step < 0)
				{
					break;
				}
				cursor = step;
			}

			waypoint = CellCentre(cursor % _width, cursor / _width);
			return true;
		}

		/// <summary>
		/// Route length in world units, which is the only distance worth ranking goals by in a
		/// building: the beacon eight units away through two walls is further than the one twenty
		/// units away down a corridor.
		/// </summary>
		public bool TryGetPathDistance(Vector2 from, Vector2 to, out float distance)
		{
			distance = float.MaxValue;
			if (!TryGetGoalIndex(from, to, out int goal))
			{
				return false;
			}

			distance = _distance[goal] * CellSize;
			return true;
		}

		/// <summary>Floods from `from` if needed, then resolves `to` to a reachable open cell.</summary>
		private bool TryGetGoalIndex(Vector2 from, Vector2 to, out int goal)
		{
			goal = -1;
			if (!EnsureField(from))
			{
				return false;
			}

			if (!TryGetIndex(to, out int index))
			{
				return false;
			}
			if (!_open[index] && !TryFindOpenNear(index, out index))
			{
				return false;
			}
			if (_distance[index] == Unreachable)
			{
				return false;
			}

			goal = index;
			return true;
		}

		#endregion

		#region Flood

		private bool EnsureField(Vector2 from)
		{
			if (!TryGetIndex(from, out int source))
			{
				return false;
			}

			// A character wedged against a wall can round into a blocked cell. Flooding from one
			// would return an empty field and read as "nothing is reachable", so step off it first.
			if (!_open[source] && !TryFindOpenNear(source, out source))
			{
				return false;
			}

			if (_hasField && _fieldSource == source)
			{
				return true;
			}

			Flood(source);
			return true;
		}

		private void Flood(int source)
		{
			for (int i = 0; i < _distance.Length; i++)
			{
				_distance[i] = Unreachable;
			}

			_distance[source] = 0;
			_queue[0] = source;
			int head = 0;
			int tail = 1;

			while (head < tail)
			{
				int index = _queue[head++];
				int x = index % _width;
				int y = index / _width;
				int next = _distance[index] + 1;

				for (int dy = -1; dy <= 1; dy++)
				{
					int ny = y + dy;
					if (ny < 0 || ny >= _height)
					{
						continue;
					}

					for (int dx = -1; dx <= 1; dx++)
					{
						int nx = x + dx;
						if ((dx == 0 && dy == 0) || nx < 0 || nx >= _width)
						{
							continue;
						}

						int neighbour = ny * _width + nx;
						if (!_open[neighbour] || _distance[neighbour] != Unreachable)
						{
							continue;
						}

						// No corner cutting: a diagonal step needs both of its orthogonal halves
						// open, or the route squeezes the character through a wall junction it
						// physically cannot pass, and the bot grinds on the corner instead.
						if (dx != 0 && dy != 0
						    && (!_open[y * _width + nx] || !_open[ny * _width + x]))
						{
							continue;
						}

						_distance[neighbour] = next;
						_queue[tail++] = neighbour;
					}
				}
			}

			_fieldSource = source;
			_hasField = true;
		}

		/// <summary>Any neighbour one step closer to the source. Uniform cost, so the first is fine.</summary>
		private int LowerNeighbour(int index)
		{
			int x = index % _width;
			int y = index / _width;
			int target = _distance[index] - 1;

			for (int dy = -1; dy <= 1; dy++)
			{
				int ny = y + dy;
				if (ny < 0 || ny >= _height)
				{
					continue;
				}

				for (int dx = -1; dx <= 1; dx++)
				{
					int nx = x + dx;
					if ((dx == 0 && dy == 0) || nx < 0 || nx >= _width)
					{
						continue;
					}

					int neighbour = ny * _width + nx;
					if (_distance[neighbour] == target)
					{
						return neighbour;
					}
				}
			}

			return -1;
		}

		#endregion

		#region Coordinates

		private bool TryGetIndex(Vector2 worldPosition, out int index)
		{
			Vector2 local = worldPosition - _origin;
			int x = Mathf.FloorToInt(local.x / CellSize);
			int y = Mathf.FloorToInt(local.y / CellSize);
			if (x < 0 || y < 0 || x >= _width || y >= _height)
			{
				index = -1;
				return false;
			}

			index = y * _width + x;
			return true;
		}

		private Vector2 CellCentre(int x, int y)
		{
			return _origin + new Vector2((x + 0.5f) * CellSize, (y + 0.5f) * CellSize);
		}

		/// <summary>Nearest open cell in a small square spiral. Used to unstick queries, not to path.</summary>
		private bool TryFindOpenNear(int index, out int open)
		{
			int x = index % _width;
			int y = index / _width;

			for (int radius = 1; radius <= OpenSearchRadius; radius++)
			{
				for (int dy = -radius; dy <= radius; dy++)
				{
					int ny = y + dy;
					if (ny < 0 || ny >= _height)
					{
						continue;
					}

					for (int dx = -radius; dx <= radius; dx++)
					{
						// Ring only: the inner square was covered by the previous radius.
						if (Mathf.Abs(dx) != radius && Mathf.Abs(dy) != radius)
						{
							continue;
						}

						int nx = x + dx;
						if (nx < 0 || nx >= _width)
						{
							continue;
						}

						int candidate = ny * _width + nx;
						if (_open[candidate])
						{
							open = candidate;
							return true;
						}
					}
				}
			}

			open = index;
			return false;
		}

		#endregion
	}
}
