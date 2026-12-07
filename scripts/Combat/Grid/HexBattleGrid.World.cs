using System;
using System.Collections.Generic;
using Godot;

public partial class HexBattleGrid
{
	private (Node pField, Node eField) GetHexFieldsForBoard(int boardId)
	{
		int bid = boardId > 0 ? boardId : 1;
		if (_boardHexFieldsCache.TryGetValue(bid, out var cached) && cached.pField != null && GodotObject.IsInstanceValid(cached.pField) && cached.eField != null && GodotObject.IsInstanceValid(cached.eField))
		{
			return cached;
		}

		Node pField = null;
		Node eField = null;

		if (bid > 0 && PlayerManager.Instance != null)
		{
			var board = PlayerManager.Instance.GetBoard(bid);
			if (board != null)
			{
				pField = board.PlayerHexField;
				eField = board.EnemyHexField;
			}
		}

		if (pField == null || eField == null)
		{
			if (_playerHexField == null || _enemyHexField == null || !GodotObject.IsInstanceValid(_playerHexField) || !GodotObject.IsInstanceValid(_enemyHexField))
			{
				FindHexFields();
			}
			pField = _playerHexField;
			eField = _enemyHexField;
		}

		var result = (pField, eField);
		if (pField != null && eField != null)
		{
			_boardHexFieldsCache[bid] = result;
		}
		return result;
	}

	public Vector2I WorldToGrid(Vector3 worldPos, int boardId = 0)
	{
		int bid = boardId > 0 ? boardId : 1;
		var (pField, eField) = GetHexFieldsForBoard(bid);

		// Cached midpoint between player hex field and enemy hex field
		if (!_boardMidZCache.TryGetValue(bid, out float midZ))
		{
			if (pField is Node3D pNode && eField is Node3D eNode)
			{
				midZ = (pNode.GlobalPosition.Z + eNode.GlobalPosition.Z) * 0.5f;
				_boardMidZCache[bid] = midZ;
			}
		}

		// Positive Z from midpoint is Player (South); negative is Enemy (North)
		if (worldPos.Z >= midZ)
		{
			if (pField != null)
			{
				var localHex = (Vector2I)pField.Call("get_closest_hex", worldPos);
				if (localHex.X >= 0) return new Vector2I(localHex.X + 4, localHex.Y);
			}
		}
		else
		{
			if (eField != null)
			{
				var localHex = (Vector2I)eField.Call("get_closest_hex", worldPos);
				if (localHex.X >= 0) return new Vector2I(3 - localHex.X, localHex.Y);
			}
		}

		return new Vector2I(-1, -1);
	}

	public Vector3 GridToWorld(Vector2I coord, int boardId = 1)
	{
		if (!IsInBounds(coord)) return Vector3.Zero;
		int bid = boardId > 0 ? boardId : 1;
		int idx = coord.X * TotalCols + coord.Y;

		// 1. Fast L1 cache lookup
		if (_boardWorldGridCache.TryGetValue(bid, out var posArray))
		{
			return posArray[idx];
		}

		// 2. Pre-populate all 72 tile positions for this board on cold miss
		var (pField, eField) = GetHexFieldsForBoard(bid);
		if (pField != null && eField != null)
		{
			posArray = new Vector3[TotalRows * TotalCols];
			for (int r = 0; r < TotalRows; r++)
			{
				for (int c = 0; c < TotalCols; c++)
				{
					int i = r * TotalCols + c;
					if (r >= 4)
					{
						posArray[i] = (Vector3)pField.Call("get_hex_global_position", r - 4, c);
					}
					else
					{
						posArray[i] = (Vector3)eField.Call("get_hex_global_position", 3 - r, c);
					}
				}
			}
			_boardWorldGridCache[bid] = posArray;
			return posArray[idx];
		}

		// 3. Fallback before fields are initialized
		if (coord.X >= 4)
		{
			int pRow = coord.X - 4;
			int pCol = coord.Y;
			if (pField != null) return (Vector3)pField.Call("get_hex_global_position", pRow, pCol);
		}
		else
		{
			int eRow = 3 - coord.X;
			int eCol = coord.Y;
			if (eField != null) return (Vector3)eField.Call("get_hex_global_position", eRow, eCol);
		}

		return Vector3.Zero;
	}
}


// Static hex math: bounds, precomputed distances, and neighbor rings.
public static class HexMath
{
	public const int TotalRows = 8;
	public const int TotalCols = 9;

	internal static readonly byte[,] _distMatrix = new byte[TotalRows * TotalCols, TotalRows * TotalCols];
	internal static readonly List<Vector2I>[] _cachedNeighborsNorth = new List<Vector2I>[TotalRows * TotalCols];
	internal static readonly List<Vector2I>[] _cachedNeighborsSouth = new List<Vector2I>[TotalRows * TotalCols];

	static HexMath()
	{
		// Precompute 72x72 all-pairs distance matrix for true O(1) single-cycle lookups
		for (int r1 = 0; r1 < TotalRows; r1++)
		{
			for (int c1 = 0; c1 < TotalCols; c1++)
			{
				int idx1 = r1 * TotalCols + c1;
				_cachedNeighborsNorth[idx1] = ComputeNeighbors(new Vector2I(r1, c1), true);
				_cachedNeighborsSouth[idx1] = ComputeNeighbors(new Vector2I(r1, c1), false);

				int q1 = c1 - (r1 - (r1 & 1)) / 2;
				int s1 = -q1 - r1;

				for (int r2 = 0; r2 < TotalRows; r2++)
				{
					for (int c2 = 0; c2 < TotalCols; c2++)
					{
						int idx2 = r2 * TotalCols + c2;
						int q2 = c2 - (r2 - (r2 & 1)) / 2;
						int s2 = -q2 - r2;
						int dist = (Math.Abs(q1 - q2) + Math.Abs(r1 - r2) + Math.Abs(s1 - s2)) / 2;
						_distMatrix[idx1, idx2] = (byte)Math.Min(255, dist);
					}
				}
			}
		}
	}

	public static bool IsInBounds(Vector2I coord)
	{
		return coord.X >= 0 && coord.X < TotalRows && coord.Y >= 0 && coord.Y < TotalCols;
	}

	public static int HexDistance(Vector2I a, Vector2I b)
	{
		if (a.X >= 0 && a.X < TotalRows && a.Y >= 0 && a.Y < TotalCols &&
		    b.X >= 0 && b.X < TotalRows && b.Y >= 0 && b.Y < TotalCols)
		{
			return _distMatrix[a.X * TotalCols + a.Y, b.X * TotalCols + b.Y];
		}

		// Fallback for out-of-bounds coordinates
		int q1 = a.Y - (a.X - (a.X & 1)) / 2;
		int r1 = a.X;
		int s1 = -q1 - r1;

		int q2 = b.Y - (b.X - (b.X & 1)) / 2;
		int r2 = b.X;
		int s2 = -q2 - r2;

		return (Math.Abs(q1 - q2) + Math.Abs(r1 - r2) + Math.Abs(s1 - s2)) / 2;
	}

	private static List<Vector2I> ComputeNeighbors(Vector2I hex, bool facingNorth)
	{
		var list = new List<Vector2I>(6);
		int r = hex.X;
		int c = hex.Y;
		bool isOdd = (r % 2 != 0);

		if (facingNorth)
		{
			list.Add(new Vector2I(r - 1, isOdd ? c : c - 1)); // NW
			list.Add(new Vector2I(r, c - 1));                 // W
			list.Add(new Vector2I(r + 1, isOdd ? c : c - 1)); // SW
			list.Add(new Vector2I(r + 1, isOdd ? c + 1 : c)); // SE
			list.Add(new Vector2I(r, c + 1));                 // E
			list.Add(new Vector2I(r - 1, isOdd ? c + 1 : c)); // NE
		}
		else
		{
			list.Add(new Vector2I(r + 1, isOdd ? c + 1 : c)); // SE
			list.Add(new Vector2I(r, c + 1));                 // E
			list.Add(new Vector2I(r - 1, isOdd ? c + 1 : c)); // NE
			list.Add(new Vector2I(r - 1, isOdd ? c : c - 1)); // NW
			list.Add(new Vector2I(r, c - 1));                 // W
			list.Add(new Vector2I(r + 1, isOdd ? c : c - 1)); // SW
		}

		var result = new List<Vector2I>(6);
		foreach (var n in list)
		{
			if (n.X >= 0 && n.X < TotalRows && n.Y >= 0 && n.Y < TotalCols)
			{
				result.Add(n);
			}
		}
		return result;
	}

	// Returns adjacent hexes CCW starting from facing direction.
	public static List<Vector2I> GetNeighborsCounterClockwiseList(Vector2I hex, bool facingNorth)
	{
		if (hex.X < 0 || hex.X >= TotalRows || hex.Y < 0 || hex.Y >= TotalCols)
		{
			return new List<Vector2I>();
		}
		int idx = hex.X * TotalCols + hex.Y;
		return facingNorth ? _cachedNeighborsNorth[idx] : _cachedNeighborsSouth[idx];
	}
}
