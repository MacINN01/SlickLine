using System.Collections.Generic;
using UnityEngine;

namespace Slickline
{
	/// <summary>
	/// A* pathfinding for the bots, over the oil grid's baked wall cells.
	///
	/// The whisker steering both bots ship with is purely local: against the depot's concave
	/// rooms it grinds into whichever wall stands between it and a goal on the far side, at the
	/// same spot every round - a fan of feelers can round a pillar but cannot know a doorway
	/// exists ten metres to the left. SlickAI papered over the worst case with a beacon blacklist;
	/// this is the actual fix, and both bots share it.
	///
	/// The map costs nothing to build: OilField already bakes a Blocked cell into every spot a
	/// wall stands (so oil can't tunnel), which is exactly a walkability grid at half-unit
	/// resolution. Walkable cells are inflated by one cell (0.5u, about the character radius) so
	/// a path's centreline never hugs a wall the character's body can't follow.
	///
	/// Callers ask for a direction, not a path: A* runs, the path is string-pulled to the
	/// furthest node reachable in a straight line, and the answer is "walk that way". Bots keep
	/// their whisker fan on top for smoothing, and throttle calls to a few per second - the
	/// search is a few thousand cells at worst, well under a millisecond.
	/// </summary>
	public static class ArenaNav
	{
		/// <summary>Search cap: more cells than any real query touches, so a bug can't spin the frame.</summary>
		private const int MaximumExpandedCells = 20000;

		private static OilField _source;
		private static int _width;
		private static int _height;
		private static bool[] _walkable;

		// A* working state, allocated once and reused. _visitStamp versioning avoids clearing
		// the full arrays on every query.
		private static float[] _gCost;
		private static int[] _cameFrom;
		private static int[] _visitStamp;
		private static bool[] _closed;
		private static int _stamp;
		private static readonly List<int> _path = new List<int>(256);

		// Binary min-heap of open cells, keyed by f-cost.
		private static int[] _heap;
		private static float[] _heapCost;
		private static int _heapCount;

		// 8-connected neighbourhood. Diagonals must not cut corners: both orthogonal cells have
		// to be walkable before the diagonal is offered.
		private static readonly int[] StepX = { 1, -1, 0, 0, 1, 1, -1, -1 };
		private static readonly int[] StepY = { 0, 0, 1, -1, 1, -1, 1, -1 };
		private const float DiagonalCost = 1.41421356f;

		/// <summary>
		/// Direction to walk from `from` to reach `to`, routed around walls. False when there is
		/// no grid or no path - callers fall back to their straight-line steering, which is never
		/// worse than what they did before this existed.
		/// </summary>
		public static bool TryDirection(Vector2 from, Vector2 to, out Vector2 direction)
		{
			direction = default;

			if (!EnsureGrid())
			{
				return false;
			}

			if (!TrySnapToWalkable(from, out int startX, out int startY)
			    || !TrySnapToWalkable(to, out int goalX, out int goalY))
			{
				return false;
			}

			int start = startY * _width + startX;
			int goal = goalY * _width + goalX;

			if (start == goal)
			{
				// Same cell: the goal is within half a unit, no routing left to do.
				direction = to - from;
				return direction.sqrMagnitude > 0.0001f && Normalize(ref direction);
			}

			if (!Search(start, goal))
			{
				return false;
			}

			BuildPath(start, goal);

			// String pull: aim at the furthest path node visible from the start in a straight
			// walkable line, so the bot walks doorway to doorway instead of cell to cell.
			for (int i = _path.Count - 1; i >= 0; i--)
			{
				int node = _path[i];
				if (GridLineClear(startX, startY, node % _width, node / _width))
				{
					direction = _source.CellCenter(node % _width, node / _width) - from;
					return direction.sqrMagnitude > 0.0001f && Normalize(ref direction);
				}
			}

			// Start cell pressed into geometry so hard nothing is "visible": take the first step.
			int firstStep = _path[0];
			direction = _source.CellCenter(firstStep % _width, firstStep / _width) - from;
			return direction.sqrMagnitude > 0.0001f && Normalize(ref direction);
		}

		private static bool Normalize(ref Vector2 vector)
		{
			vector = vector.normalized;
			return true;
		}

		#region Grid

		/// <summary>
		/// Rebuilds the inflated walkability map when the scene (and with it the OilField) has
		/// changed. Walls never move mid-round, so this runs once per scene load.
		/// </summary>
		private static bool EnsureGrid()
		{
			OilField field = OilField.Instance;
			if (field == null)
			{
				return false;
			}
			if (field == _source && _walkable != null)
			{
				return true;
			}

			_source = field;
			_width = field.Width;
			_height = field.Height;
			int cells = _width * _height;

			if (_walkable == null || _walkable.Length != cells)
			{
				_walkable = new bool[cells];
				_gCost = new float[cells];
				_cameFrom = new int[cells];
				_visitStamp = new int[cells];
				_closed = new bool[cells];
				_heap = new int[cells];
				_heapCost = new float[cells];
				_stamp = 0;
			}

			for (int y = 0; y < _height; y++)
			{
				for (int x = 0; x < _width; x++)
				{
					// A cell is walkable for a character (not just a point) when its whole 3x3
					// neighbourhood is wall-free: one cell of inflation, about the body's radius.
					bool clear = true;
					for (int offsetY = -1; offsetY <= 1 && clear; offsetY++)
					{
						for (int offsetX = -1; offsetX <= 1 && clear; offsetX++)
						{
							clear = field.IsWalkableCell(x + offsetX, y + offsetY);
						}
					}
					_walkable[y * _width + x] = clear;
				}
			}

			return true;
		}

		/// <summary>
		/// Nearest walkable cell to a world position, searched in growing rings. A character
		/// pressed against a wall stands in a cell the inflation just declared unwalkable, and a
		/// goal can sit inside one too - snapping is what keeps both queries answerable.
		/// </summary>
		private static bool TrySnapToWalkable(Vector2 world, out int cellX, out int cellY)
		{
			if (!_source.TryGetCellCoordinates(world, out cellX, out cellY))
			{
				// Off the grid entirely: clamp onto it, then ring-search from the edge.
				cellX = Mathf.Clamp(cellX, 0, _width - 1);
				cellY = Mathf.Clamp(cellY, 0, _height - 1);
			}

			if (_walkable[cellY * _width + cellX])
			{
				return true;
			}

			for (int radius = 1; radius <= 8; radius++)
			{
				for (int offsetY = -radius; offsetY <= radius; offsetY++)
				{
					for (int offsetX = -radius; offsetX <= radius; offsetX++)
					{
						// Ring only, not the filled square already covered by smaller radii.
						if (Mathf.Max(Mathf.Abs(offsetX), Mathf.Abs(offsetY)) != radius)
						{
							continue;
						}

						int x = cellX + offsetX;
						int y = cellY + offsetY;
						if (x >= 0 && y >= 0 && x < _width && y < _height && _walkable[y * _width + x])
						{
							cellX = x;
							cellY = y;
							return true;
						}
					}
				}
			}

			return false;
		}

		/// <summary>
		/// Bresenham over the inflated grid, refusing diagonal corner cuts. "Clear" means a body
		/// can walk the straight line, which is what string pulling is allowed to assume.
		/// </summary>
		private static bool GridLineClear(int fromX, int fromY, int toX, int toY)
		{
			int deltaX = Mathf.Abs(toX - fromX);
			int deltaY = -Mathf.Abs(toY - fromY);
			int stepX = fromX < toX ? 1 : -1;
			int stepY = fromY < toY ? 1 : -1;
			int error = deltaX + deltaY;
			int x = fromX;
			int y = fromY;

			while (x != toX || y != toY)
			{
				int doubled = 2 * error;
				bool movedX = false;
				bool movedY = false;
				if (doubled >= deltaY)
				{
					error += deltaY;
					x += stepX;
					movedX = true;
				}
				if (doubled <= deltaX)
				{
					error += deltaX;
					y += stepY;
					movedY = true;
				}

				if (!_walkable[y * _width + x])
				{
					return false;
				}
				// A diagonal step must not slip between two blocked cells meeting at a corner.
				if (movedX && movedY
				    && (!_walkable[(y - stepY) * _width + x] || !_walkable[y * _width + (x - stepX)]))
				{
					return false;
				}
			}

			return true;
		}

		#endregion

		#region A*

		private static bool Search(int start, int goal)
		{
			_stamp++;
			_heapCount = 0;

			int goalX = goal % _width;
			int goalY = goal / _width;

			Visit(start, 0f, -1);
			HeapPush(start, Heuristic(start % _width, start / _width, goalX, goalY));

			int expanded = 0;
			while (_heapCount > 0 && expanded < MaximumExpandedCells)
			{
				int current = HeapPop();
				if (current == goal)
				{
					return true;
				}
				if (_closed[current])
				{
					continue;
				}
				_closed[current] = true;
				expanded++;

				int currentX = current % _width;
				int currentY = current / _width;
				float currentG = _gCost[current];

				for (int i = 0; i < 8; i++)
				{
					int x = currentX + StepX[i];
					int y = currentY + StepY[i];
					if (x < 0 || y < 0 || x >= _width || y >= _height)
					{
						continue;
					}

					int neighbour = y * _width + x;
					if (!_walkable[neighbour])
					{
						continue;
					}
					// No corner cutting: a diagonal needs both orthogonal shoulders free.
					if (i >= 4
					    && (!_walkable[currentY * _width + x] || !_walkable[y * _width + currentX]))
					{
						continue;
					}

					float g = currentG + (i >= 4 ? DiagonalCost : 1f);
					if (_visitStamp[neighbour] == _stamp && g >= _gCost[neighbour])
					{
						continue;
					}

					Visit(neighbour, g, current);
					HeapPush(neighbour, g + Heuristic(x, y, goalX, goalY));
				}
			}

			return false;
		}

		private static void Visit(int cell, float g, int from)
		{
			if (_visitStamp[cell] != _stamp)
			{
				_visitStamp[cell] = _stamp;
				_closed[cell] = false;
			}
			_gCost[cell] = g;
			_cameFrom[cell] = from;
		}

		/// <summary>Octile distance - admissible for 8-connected movement at these costs.</summary>
		private static float Heuristic(int x, int y, int goalX, int goalY)
		{
			int deltaX = Mathf.Abs(goalX - x);
			int deltaY = Mathf.Abs(goalY - y);
			int longer = Mathf.Max(deltaX, deltaY);
			int shorter = Mathf.Min(deltaX, deltaY);
			return longer + (DiagonalCost - 1f) * shorter;
		}

		private static void BuildPath(int start, int goal)
		{
			_path.Clear();
			int node = goal;
			while (node != -1 && node != start)
			{
				_path.Add(node);
				node = _cameFrom[node];
			}
			_path.Reverse();
		}

		#endregion

		#region Heap

		private static void HeapPush(int cell, float cost)
		{
			// A cell can sit in the heap more than once (each time a cheaper g is found before it
			// closes), so the heap can outgrow the cell count.
			if (_heapCount == _heap.Length)
			{
				System.Array.Resize(ref _heap, _heap.Length * 2);
				System.Array.Resize(ref _heapCost, _heapCost.Length * 2);
			}

			int index = _heapCount++;
			_heap[index] = cell;
			_heapCost[index] = cost;

			while (index > 0)
			{
				int parent = (index - 1) >> 1;
				if (_heapCost[parent] <= _heapCost[index])
				{
					break;
				}
				Swap(index, parent);
				index = parent;
			}
		}

		private static int HeapPop()
		{
			int top = _heap[0];
			_heapCount--;
			_heap[0] = _heap[_heapCount];
			_heapCost[0] = _heapCost[_heapCount];

			int index = 0;
			while (true)
			{
				int left = index * 2 + 1;
				if (left >= _heapCount)
				{
					break;
				}
				int right = left + 1;
				int smallest = right < _heapCount && _heapCost[right] < _heapCost[left] ? right : left;
				if (_heapCost[index] <= _heapCost[smallest])
				{
					break;
				}
				Swap(index, smallest);
				index = smallest;
			}

			return top;
		}

		private static void Swap(int a, int b)
		{
			(_heap[a], _heap[b]) = (_heap[b], _heap[a]);
			(_heapCost[a], _heapCost[b]) = (_heapCost[b], _heapCost[a]);
		}

		#endregion
	}
}
