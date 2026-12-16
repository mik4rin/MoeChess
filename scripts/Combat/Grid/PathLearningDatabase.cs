using System;
using System.Collections.Generic;
using System.Text;
using System.Threading.Tasks;
using Godot;

// Caches learned hex-grid paths in user://path_learning_db.json.
public class PathLearningDatabase
{
	private static PathLearningDatabase _instance;
	public static PathLearningDatabase Instance => _instance ??= new PathLearningDatabase();

	private const string DatabasePath = "user://path_learning_db.json";
	private readonly Dictionary<ulong, List<Vector2I>> _learnedPaths = new();
	private readonly object _saveLock = new();
	private Task _pendingSaveTask = Task.CompletedTask;
	private bool _isDirty = false;
	private bool _isLoaded = false;

	public PathLearningDatabase()
	{
		LoadDatabase();
	}

	public static ulong ComputeSituationKey(Vector2I start, Vector2I goal, int range, int neighborMask)
	{
		uint startIdx = (uint)(start.X * HexMath.TotalCols + start.Y);
		uint goalIdx = (uint)(goal.X * HexMath.TotalCols + goal.Y);
		ulong kStart = (ulong)(startIdx & 0x7FU) << 20;
		ulong kGoal = (ulong)(goalIdx & 0x7FU) << 10;
		ulong kRange = (ulong)((uint)range & 0xFU) << 6;
		ulong kMask = (ulong)((uint)neighborMask & 0x3FU);
		return kStart | kGoal | kRange | kMask;
	}

	public static int ComputeNeighborMask(Vector2I start, int boardId, HexReservationTable table)
	{
		int startIdx = start.X * HexMath.TotalCols + start.Y;
		if (startIdx < 0 || startIdx >= HexMath.TotalRows * HexMath.TotalCols) return 0;
		var neighbors = HexMath._cachedNeighborsNorth[startIdx];
		int mask = 0;
		for (int i = 0; i < neighbors.Count; i++)
		{
			if (table != null && table.IsHexBlockedOrReserved(boardId, neighbors[i], null))
			{
				mask |= (1 << i);
			}
		}
		return mask;
	}

	public bool TryGetLearnedPath(Vector2I start, Vector2I goal, int range, int boardId, HexReservationTable table, List<Vector2I> outPath)
	{
		if (!_isLoaded) LoadDatabase();
		if (outPath == null) return false;

		int neighborMask = ComputeNeighborMask(start, boardId, table);
		ulong key = ComputeSituationKey(start, goal, range, neighborMask);

		if (_learnedPaths.TryGetValue(key, out var cached))
		{
			// Verify that every waypoint along the learned path is free
			for (int i = 1; i < cached.Count; i++)
			{
				if (table != null && table.IsHexBlockedOrReserved(boardId, cached[i], null))
				{
					return false;
				}
			}

			outPath.Clear();
			outPath.AddRange(cached);
			return true;
		}

		return false;
	}

	public void RecordLearnedPath(Vector2I start, Vector2I goal, int range, int boardId, HexReservationTable table, List<Vector2I> path)
	{
		if (path == null || path.Count < 2) return;
		// Cache only direct optimal paths, not dynamic detours
		if (path.Count - 1 > HexMath.HexDistance(start, goal)) return;
		int neighborMask = ComputeNeighborMask(start, boardId, table);
		ulong key = ComputeSituationKey(start, goal, range, neighborMask);

		if (!_learnedPaths.ContainsKey(key))
		{
			if (_learnedPaths.Count >= 5000) return;
			_learnedPaths[key] = new List<Vector2I>(path);
			_isDirty = true;
		}
	}

	public void LoadDatabase()
	{
		if (_isLoaded) return;
		_isLoaded = true;

		string path = DatabasePath;
		if (!FileAccess.FileExists(path))
		{
			path = "res://data/path_learning_db.json";
			if (!FileAccess.FileExists(path)) return;
		}

		try
		{
			using var file = FileAccess.Open(path, FileAccess.ModeFlags.Read);
			if (file == null) return;
			string json = file.GetAsText();
			if (string.IsNullOrWhiteSpace(json)) return;

			var dict = Json.ParseString(json).AsGodotDictionary();
			if (dict == null) return;

			foreach (var kvp in dict)
			{
				if (ulong.TryParse(kvp.Key.ToString(), out ulong key) && kvp.Value.VariantType == Variant.Type.Array)
				{
					var arr = kvp.Value.AsGodotArray();
					var list = new List<Vector2I>(arr.Count);
					foreach (var item in arr)
					{
						if (item.VariantType == Variant.Type.PackedInt32Array || item.VariantType == Variant.Type.Array)
						{
							var subArr = item.AsGodotArray();
							if (subArr.Count >= 2)
							{
								list.Add(new Vector2I(subArr[0].AsInt32(), subArr[1].AsInt32()));
							}
						}
					}
					if (list.Count > 0)
					{
						_learnedPaths[key] = list;
					}
				}
			}
		}
		catch (Exception ex)
		{
			GD.PrintErr($"[PathLearningDatabase] Failed to load path DB: {ex.Message}");
		}
	}

	private void WriteSnapshotToDisk(List<(ulong Key, Vector2I[] Points)> snapshot, string globalPath)
	{
		lock (_saveLock)
		{
			try
			{
				string dir = System.IO.Path.GetDirectoryName(globalPath);
				if (!string.IsNullOrEmpty(dir)) System.IO.Directory.CreateDirectory(dir);

				var sb = new StringBuilder(snapshot.Count * 48 + 4);
				sb.Append('{');
				for (int i = 0; i < snapshot.Count; i++)
				{
					if (i > 0) sb.Append(',');
					var (key, pts) = snapshot[i];
					sb.Append('"').Append(key).Append("\":[");
					for (int j = 0; j < pts.Length; j++)
					{
						if (j > 0) sb.Append(',');
						sb.Append('[').Append(pts[j].X).Append(',').Append(pts[j].Y).Append(']');
					}
					sb.Append(']');
				}
				sb.Append('}');

				string tmpPath = globalPath + ".tmp";
				System.IO.File.WriteAllText(tmpPath, sb.ToString());
				System.IO.File.Move(tmpPath, globalPath, overwrite: true);
			}
			catch (Exception ex)
			{
				GD.PrintErr($"[PathLearningDatabase] Failed to save path DB: {ex.Message}");
			}
		}
	}

	public void SaveDatabaseAsync()
	{
		if (!_isDirty) return;

		var snapshot = new List<(ulong Key, Vector2I[] Points)>(_learnedPaths.Count);
		foreach (var kvp in _learnedPaths)
		{
			snapshot.Add((kvp.Key, kvp.Value.ToArray()));
		}
		_isDirty = false;
		string globalPath = ProjectSettings.GlobalizePath(DatabasePath);

		lock (_saveLock)
		{
			var prevTask = _pendingSaveTask;
			_pendingSaveTask = Task.Run(async () =>
			{
				try { await prevTask.ConfigureAwait(false); } catch { }
				WriteSnapshotToDisk(snapshot, globalPath);
			});
		}
	}

	public void SaveDatabase()
	{
		Task pending;
		lock (_saveLock)
		{
			pending = _pendingSaveTask;
		}
		try { pending?.Wait(2000); } catch { }

		if (!_isDirty) return;

		var snapshot = new List<(ulong Key, Vector2I[] Points)>(_learnedPaths.Count);
		foreach (var kvp in _learnedPaths)
		{
			snapshot.Add((kvp.Key, kvp.Value.ToArray()));
		}
		_isDirty = false;
		string globalPath = ProjectSettings.GlobalizePath(DatabasePath);
		WriteSnapshotToDisk(snapshot, globalPath);
	}

	public void Clear()
	{
		_learnedPaths.Clear();
		_isDirty = true;
	}
}
