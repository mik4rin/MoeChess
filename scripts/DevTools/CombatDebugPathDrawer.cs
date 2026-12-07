using System.Text;
using System.Globalization;
using System;
using System.Collections.Generic;
using Godot;
using MoeChess.Settings;

// Debug renderer for unit movement paths and target rays (F6 toggles).
public partial class CombatDebugPathDrawer : Node3D
{
	public static CombatDebugPathDrawer Instance { get; private set; }
	public static bool Enabled { get; set; } = false;

	private MeshInstance3D _meshInstance;
	private ImmediateMesh _immediateMesh;
	private StandardMaterial3D _lineMaterial;

	// Vibrant, high-contrast palette so each unit gets a distinct color
	private static readonly Color[] UnitPalette = new Color[]
	{
		new Color(0.00f, 0.90f, 1.00f, 0.95f), // 0: Neon Cyan
		new Color(1.00f, 0.85f, 0.00f, 0.95f), // 1: Bright Yellow
		new Color(1.00f, 0.20f, 0.75f, 0.95f), // 2: Hot Pink / Magenta
		new Color(0.20f, 1.00f, 0.25f, 0.95f), // 3: Lime Green
		new Color(1.00f, 0.50f, 0.00f, 0.95f), // 4: Bright Orange
		new Color(0.70f, 0.35f, 1.00f, 0.95f), // 5: Electric Purple
		new Color(0.25f, 0.65f, 1.00f, 0.95f), // 6: Deep Sky Blue
		new Color(1.00f, 0.30f, 0.30f, 0.95f), // 7: Bright Coral / Red
		new Color(0.10f, 1.00f, 0.80f, 0.95f), // 8: Mint / Aqua
		new Color(1.00f, 0.95f, 0.40f, 0.95f), // 9: Warm Gold
	};

	public static Color GetUnitColor(int unitIndex)
	{
		if (unitIndex >= 0 && unitIndex < UnitPalette.Length)
			return UnitPalette[unitIndex];
		float hue = (unitIndex * 0.618033988749895f) % 1.0f;
		return Color.FromHsv(hue, 0.9f, 1.0f, 0.95f);
	}

	public static void EnsureInstance(Node caller)
	{
		if (DisplayServer.GetName() == "headless") return;
		if (Instance != null && GodotObject.IsInstanceValid(Instance)) return;
		if (Engine.IsEditorHint()) return;

		var sceneRoot = caller.GetTree()?.CurrentScene ?? caller;
		if (sceneRoot == null) return;

		var drawer = new CombatDebugPathDrawer();
		drawer.Name = "CombatDebugPathDrawer";
		sceneRoot.CallDeferred("add_child", drawer);
	}

	public override void _EnterTree()
	{
		base._EnterTree();
		Instance = this;
		TopLevel = true;
		GlobalPosition = Vector3.Zero;
		GlobalRotation = Vector3.Zero;
	}

	public override void _Ready()
	{
		// Sync visibility with the saved graphics setting
		if (SettingsManager.Instance?.Current != null)
		{
			Enabled = SettingsManager.Instance.Current.ShowCombatPathLines;
		}

		if (DisplayServer.GetName() == "headless")
		{
			SetProcess(false);
			SetProcessInput(false);
			return;
		}

		_immediateMesh = new ImmediateMesh();
		_lineMaterial = new StandardMaterial3D
		{
			ShadingMode = BaseMaterial3D.ShadingModeEnum.Unshaded,
			VertexColorUseAsAlbedo = true,
			Transparency = BaseMaterial3D.TransparencyEnum.Alpha,
			CullMode = BaseMaterial3D.CullModeEnum.Disabled,
			NoDepthTest = false
		};

		_meshInstance = new MeshInstance3D
		{
			Name = "DebugLineMesh",
			Mesh = _immediateMesh,
			CastShadow = GeometryInstance3D.ShadowCastingSetting.Off
		};
		AddChild(_meshInstance);
		SetProcess(Enabled);
		if (!Enabled) _meshInstance.Visible = false;

		GD.Print("[CombatDebugPathDrawer] Visual path & target lines initialized. Toggle with F6 (paths) / F7 (SFX hitboxes).");
	}

	public override void _Input(InputEvent @event)
	{
		if (LoadingScreen.IsLoading) return;
		if (@event is InputEventKey key && key.Pressed && !key.Echo)
		{
			if (DebugSpawnController.Instance != null && DebugSpawnController.Instance.IsChatOpen) return;
			if (GetViewport()?.GuiGetFocusOwner() is LineEdit or TextEdit) return;
			if (key.Keycode == Key.F6)
			{
				Toggle();
				GD.Print($"[CombatDebugPathDrawer] Visual path & target lines: {(Enabled ? "ENABLED" : "DISABLED")}");
				GameChatLog.Log($"[LINES] Visual combat lines: {(Enabled ? "ON" : "OFF")}");
				GetViewport()?.SetInputAsHandled();
			}
			else if (key.Keycode == Key.F7)
			{
				SfxCollision.DebugDrawHitboxes = !SfxCollision.DebugDrawHitboxes;
				var activeSfx = GetTree()?.GetNodesInGroup("active_sfx");
				if (activeSfx != null)
				{
					for (int i = 0; i < activeSfx.Count; i++)
					{
						if (activeSfx[i] is SpecialEffect sfx && GodotObject.IsInstanceValid(sfx))
						{
							sfx.RefreshDebugHitboxVisual();
						}
					}
				}
				GD.Print($"[SFX] Visual SFX hitboxes: {(SfxCollision.DebugDrawHitboxes ? "ENABLED" : "DISABLED")}");
				GameChatLog.Log($"[HITBOX] Visual SFX hitboxes: {(SfxCollision.DebugDrawHitboxes ? "ON" : "OFF")}");
				GetViewport()?.SetInputAsHandled();
			}
		}
	}

	// Toggles visibility and saves the state to graphics settings.
	public static void Toggle()
	{
		Enabled = !Enabled;
		if (Instance != null && GodotObject.IsInstanceValid(Instance))
		{
			Instance.SetProcess(Enabled && DisplayServer.GetName() != "headless");
			if (!Enabled && Instance._meshInstance != null)
			{
				Instance._meshInstance.Visible = false;
			}
		}
		if (SettingsManager.Instance?.Current != null)
		{
			SettingsManager.Instance.Current.ShowCombatPathLines = Enabled;
			SettingsManager.Instance.SaveSettings();
		}
	}

	private readonly Dictionary<UnitBase, UnitBase> _previewTargetsCache = new();
	private float _prepRedrawAccum = 0.25f;

	public override void _Process(double delta)
	{
		if (_immediateMesh == null) return;

		if (!Enabled || DisplayServer.GetName() == "headless")
		{
			if (_meshInstance != null) _meshInstance.Visible = false;
			SetProcess(false);
			return;
		}

		// Redraw Prep previews at 5 Hz and active combat every frame.
		bool combatActive = CombatSimulationController.Instance != null && CombatSimulationController.Instance.IsCombatPhase;
		if (!combatActive)
		{
			_prepRedrawAccum += (float)delta;
			if (_prepRedrawAccum < 0.20f) return;
			_prepRedrawAccum = 0f;
		}
		else
		{
			_prepRedrawAccum = 0.25f;
		}

		_meshInstance.Visible = true;
		_immediateMesh.ClearSurfaces();

		// 1. Gather player-owned units
		var playerUnits = GetPlayerOwnedUnits();
		if (playerUnits.Count == 0) return;

		// Compute preview targets for units not yet in active combat
		var previewTargets = _previewTargetsCache;
		previewTargets.Clear();
		for (int i = 0; i < playerUnits.Count; i++)
		{
			var u = playerUnits[i];
			var ai = u.CombatAI;
			if (ai == null) continue;
			if (ai.IsCombatActive && ai.CurrentTarget != null && GodotObject.IsInstanceValid(ai.CurrentTarget) && !ai.CurrentTarget.Stats.IsDead)
			{
				previewTargets[u] = ai.CurrentTarget;
			}
			else
			{
				var t = ai.FindTftTarget(ai.GetGridCoord());
				if (t != null)
				{
					previewTargets[u] = t;
				}
			}
		}

		// 2. Begin line rendering surface
		_immediateMesh.SurfaceBegin(Mesh.PrimitiveType.Lines, _lineMaterial);

		for (int i = 0; i < playerUnits.Count; i++)
		{
			var unit = playerUnits[i];
			var color = GetUnitColor(i);
			previewTargets.TryGetValue(unit, out var pTarget);
			DrawUnitDebugLines(unit, color, pTarget);
		}

		_immediateMesh.SurfaceEnd();
	}

	private List<UnitBase> GetPlayerOwnedUnits()
	{
		var result = new List<UnitBase>();
		var all = UnitBase.AllUnits;
		if (all == null) return result;

		int localPlayerId = PlayerManager.Instance?.LocalPlayerId ?? 1;
		int viewedPlayerId = PlayerManager.Instance?.CurrentScoutedPlayerId ?? localPlayerId;
		int activeBoardId = PlayerManager.Instance?.GetActiveBoardForScouting(viewedPlayerId) ?? viewedPlayerId;
		bool isVisitor = PlayerManager.Instance != null && PlayerManager.Instance.IsPlayerVisitorInMatch(viewedPlayerId);

		for (int i = 0; i < all.Count; i++)
		{
			var u = all[i];
			if (u == null || !GodotObject.IsInstanceValid(u) || u.IsQueuedForDeletion() || u.Stats.IsDead)
				continue;
			if (u.CurrentState != UnitState.OnField)
				continue;

			if (PlayerManager.Instance != null && u.BoardId != activeBoardId)
				continue;

			// Match viewed player (visiting units have IsEnemyUnit = true)
			bool isOwned = (PlayerManager.Instance == null && !u.IsEnemyUnit)
				|| (u.OwningPlayerNumber == viewedPlayerId && (!u.IsEnemyUnit || isVisitor));
			if (isOwned)
			{
				result.Add(u);
			}
		}

		// Sort deterministically in grid reading order
		result.Sort(UnitCombatAI.CompareUnitsByGridReadingOrder);
		return result;
	}

	private void DrawUnitDebugLines(UnitBase unit, Color color, UnitBase previewTarget = null)
	{
		var ai = unit.CombatAI;
		if (ai == null) return;

		Vector3 uPos = unit.GlobalPosition;
		float groundY = uPos.Y + 0.18f;
		float chestY = uPos.Y + 0.65f;

		// A. Foot Ring at the unit's base: shows which unit owns this color
		AddRing(new Vector3(uPos.X, groundY, uPos.Z), 0.45f, color, 12);

		// Resolve Target
		UnitBase target = ai.CurrentTarget;
		if ((target == null || !GodotObject.IsInstanceValid(target) || target.Stats.IsDead) && !ai.IsCombatActive)
		{
			// Preview target before combat starts if enemies are on the board
			target = previewTarget ?? ai.FindTftTarget(ai.GetGridCoord());
		}

		// B. Target Line & Target Marker
		if (target != null && GodotObject.IsInstanceValid(target) && !target.Stats.IsDead)
		{
			Vector3 tPos = target.GlobalPosition;
			float tChestY = tPos.Y + 0.65f;
			float tGroundY = tPos.Y + 0.12f;

			// Target Ray from unit chest to target chest
			AddThickLine(
				new Vector3(uPos.X, chestY, uPos.Z),
				new Vector3(tPos.X, tChestY, tPos.Z),
				color,
				0.025f
			);

			// Target Indicator at enemy's feet (diamond + ring)
			AddRing(new Vector3(tPos.X, tGroundY, tPos.Z), 0.52f, color, 12);
			AddDiamond(new Vector3(tPos.X, tGroundY, tPos.Z), 0.35f, color);
		}

		// C. Movement Path / Direction Line
		var pathPoints = new List<Vector3>();
		pathPoints.Add(new Vector3(uPos.X, groundY, uPos.Z));

		if (ai.IsMovingStep)
		{
			pathPoints.Add(new Vector3(ai.StepTargetPos.X, groundY, ai.StepTargetPos.Z));
		}

		var cachedPath = ai.CachedPath;
		if (cachedPath != null && cachedPath.Count > 0 && (target == null || !ai.IsEnemyInAttackRange(target)))
		{
			for (int p = ai.PathIndex; p < cachedPath.Count; p++)
			{
				Vector2I hex = cachedPath[p];
				Vector3 worldPos = HexBattleGrid.Instance != null
					? HexBattleGrid.Instance.GridToWorld(hex, unit.BoardId)
					: uPos;
				pathPoints.Add(new Vector3(worldPos.X, groundY, worldPos.Z));
			}
		}

		if (pathPoints.Count == 1)
		{
			// Unit has no cached path and is not stepping
			if (target != null && GodotObject.IsInstanceValid(target))
			{
				if (!ai.IsEnemyInAttackRange(target))
				{
					// Direction towards target (1.5m preview arrow)
					Vector3 dir = (target.GlobalPosition - uPos);
					dir.Y = 0;
					if (dir.LengthSquared() > 0.05f)
					{
						pathPoints.Add(new Vector3(uPos.X, groundY, uPos.Z) + dir.Normalized() * 1.5f);
					}
				}
			}
		}

		// Draw path segments
		for (int s = 0; s < pathPoints.Count - 1; s++)
		{
			Vector3 pA = pathPoints[s];
			Vector3 pB = pathPoints[s + 1];
			AddThickLine(pA, pB, color, 0.035f);

			// Intermediate waypoint marker
			if (s > 0)
			{
				AddDiamond(pA, 0.12f, color);
			}
		}

		// Final path destination marker
		if (pathPoints.Count > 1)
		{
			Vector3 dest = pathPoints[pathPoints.Count - 1];
			AddRing(dest, 0.32f, color, 8);
		}
	}

	private void AddLine(Vector3 start, Vector3 end, Color color)
	{
		_immediateMesh.SurfaceSetColor(color);
		_immediateMesh.SurfaceAddVertex(start);
		_immediateMesh.SurfaceSetColor(color);
		_immediateMesh.SurfaceAddVertex(end);
	}

	private void AddThickLine(Vector3 start, Vector3 end, Color color, float width = 0.035f)
	{
		AddLine(start, end, color);

		Vector3 delta = end - start;
		delta.Y = 0;
		if (delta.LengthSquared() < 0.001f) return;

		Vector3 dir = delta.Normalized();
		Vector3 perp = new Vector3(-dir.Z, 0, dir.X) * width;

		AddLine(start + perp, end + perp, color);
		AddLine(start - perp, end - perp, color);
	}

	private void AddRing(Vector3 center, float radius, Color color, int segments = 12)
	{
		float step = Mathf.Tau / segments;
		for (int i = 0; i < segments; i++)
		{
			float a1 = i * step;
			float a2 = (i + 1) * step;
			Vector3 p1 = center + new Vector3(Mathf.Cos(a1) * radius, 0, Mathf.Sin(a1) * radius);
			Vector3 p2 = center + new Vector3(Mathf.Cos(a2) * radius, 0, Mathf.Sin(a2) * radius);
			AddLine(p1, p2, color);
		}
	}

	private void AddDiamond(Vector3 center, float size, Color color)
	{
		Vector3 north = center + new Vector3(0, 0, -size);
		Vector3 east = center + new Vector3(size, 0, 0);
		Vector3 south = center + new Vector3(0, 0, size);
		Vector3 west = center + new Vector3(-size, 0, 0);

		AddLine(north, east, color);
		AddLine(east, south, color);
		AddLine(south, west, color);
		AddLine(west, north, color);
	}

	public override void _ExitTree()
	{
		if (Instance == this) Instance = null;
		_meshInstance?.QueueFree();
		base._ExitTree();
	}
}


// Logs combat pathing events (PATH/STEP/ARRIVE/WAIT/STUCK/HALT).
public static class CombatPathLogger
{
	public enum Scope
	{
		MyCombat, // every unit on the board(s) where the local player fights (both teams)
		MyUnits,  // only units owned by the local player
		All       // every unit on every board
	}

	public static bool Enabled = false;
	public static Scope LogScope = Scope.MyCombat;

	private const string LogFilePath = "res://logs/combat_pathing.log";
	private static readonly Dictionary<ulong, string> _waitState = new();

	private static FileAccess _file;
	private static bool _openFailed;
	private static ulong _combatStartMs;

	// Call when a combat starts: resets the time base and writes a marker line.
	public static void OnCombatStart()
	{
		if (!Enabled) return;
		ulong now = Time.GetTicksMsec();
		if (_combatStartMs != 0 && now - _combatStartMs < 250) return; // same combat reported by several start paths
		_combatStartMs = now;
		_waitState.Clear();

		var file = EnsureFile();
		if (file == null) return;
		string round = PlayerManager.Instance != null ? $" | round={PlayerManager.Instance.CurrentRound}" : "";
		file.StoreLine($"===== Combat start {Time.GetDatetimeStringFromSystem(false, true)}{round} =====");
		file.Flush();
	}

	public static void LogPath(UnitBase unit, Vector2I fromHex, Vector2I goalHex, UnitBase target, IReadOnlyList<Vector2I> path, int attackRange, string reason)
	{
		if (!ShouldLog(unit)) return;
		_waitState.Remove(unit.GetInstanceId());

		var via = new StringBuilder();
		for (int i = 0; i < path.Count; i++)
		{
			via.Append($"({path[i].X},{path[i].Y})");
		}
		if (via.Length == 0) via.Append("none");

		Write($"PATH | {UnitTag(unit)} @({fromHex.X},{fromHex.Y}) | goal=({goalHex.X},{goalHex.Y}) range={attackRange} reason={reason} | tgt={DescribeTarget(target)} | len={path.Count} via={via}");
	}

	public static void LogStep(UnitBase unit, Vector2I fromHex, Vector2I toHex, UnitBase target, int stepIndex, int stepCount)
	{
		if (!ShouldLog(unit)) return;
		_waitState.Remove(unit.GetInstanceId());

		Write($"STEP | {UnitTag(unit)} | ({fromHex.X},{fromHex.Y})->({toHex.X},{toHex.Y}) pathIdx={Mathf.Max(0, stepIndex)}/{Mathf.Max(0, stepCount)} tgtDist={DistanceToTarget(fromHex, target)}>{DistanceToTarget(toHex, target)} | tgt={DescribeTarget(target)}");
	}

	public static void LogArrive(UnitBase unit, Vector2I hex, UnitBase target)
	{
		if (!ShouldLog(unit)) return;
		_waitState.Remove(unit.GetInstanceId());

		Write($"ARRIVE | {UnitTag(unit)} @({hex.X},{hex.Y}) | path-complete tgtDist={DistanceToTarget(hex, target)} | tgt={DescribeTarget(target)}");
	}

	public static void LogWait(UnitBase unit, Vector2I hex, UnitBase target, string reason, float cooldown)
	{
		if (!ShouldLog(unit)) return;
		ulong id = unit.GetInstanceId();
		if (_waitState.TryGetValue(id, out string prev) && prev == reason) return; // already waiting for the same reason
		_waitState[id] = reason;

		Write($"WAIT | {UnitTag(unit)} @({hex.X},{hex.Y}) | reason={reason} cooldown={Num(cooldown)}s | tgt={DescribeTarget(target)}");
	}

	public static void LogStuck(UnitBase unit, Vector2I hex, UnitBase oldTarget, UnitBase newTarget, string reason = "unreachable")
	{
		if (!ShouldLog(unit)) return;
		ulong id = unit.GetInstanceId();
		// Deduplicate consecutive identical unresolved retarget logs
		string key = $"stuck|{reason}|{(oldTarget != null ? oldTarget.GetInstanceId() : 0)}|{(newTarget != null ? newTarget.GetInstanceId() : 0)}";
		if (_waitState.TryGetValue(id, out string prev) && prev == key) return;
		_waitState[id] = key;

		string alt = newTarget != null ? DescribeTarget(newTarget) : "none";
		Write($"STUCK | {UnitTag(unit)} @({hex.X},{hex.Y}) | reason={reason} | was={DescribeTarget(oldTarget)} -> alt={alt}");
	}

	public static void LogHalt(UnitBase unit, Vector2I hex, UnitBase target, string reason)
	{
		if (!ShouldLog(unit)) return;
		_waitState.Remove(unit.GetInstanceId());

		Write($"HALT | {UnitTag(unit)} @({hex.X},{hex.Y}) | reason={reason} | tgt={DescribeTarget(target)}");
	}

	private static bool ShouldLog(UnitBase unit)
	{
		if (!Enabled || _openFailed || unit == null || !GodotObject.IsInstanceValid(unit)) return false;

		int localPlayerId = PlayerManager.Instance?.LocalPlayerId ?? 1;
		switch (LogScope)
		{
			case Scope.MyUnits:
				return unit.OwningPlayerNumber == localPlayerId;
			case Scope.MyCombat:
				// Log both teams if the local player has any unit on this board.
				var boardUnits = UnitBase.GetUnitsForBoard(unit.BoardId);
				for (int i = 0; i < boardUnits.Count; i++)
				{
					var u = boardUnits[i];
					if (u != null && u.OwningPlayerNumber == localPlayerId) return true;
				}
				return false;
			default:
				return true;
		}
	}

	private static string UnitTag(UnitBase unit) => $"{unit.UnitName} owner={unit.OwningPlayerNumber} board={unit.BoardId}";

	private static string DistanceToTarget(Vector2I fromHex, UnitBase target)
	{
		Vector2I tHex = TargetHex(target);
		if (tHex.X < 0) return "-";
		return HexBattleGrid.HexDistance(fromHex, tHex).ToString(CultureInfo.InvariantCulture);
	}

	// Target's in-flight destination hex if moving, else current hex.
	private static Vector2I TargetHex(UnitBase target)
	{
		if (target == null || !GodotObject.IsInstanceValid(target)) return new Vector2I(-1, -1);
		var ai = target.CombatAI;
		if (ai == null) return new Vector2I(-1, -1);
		return ai.IsMovingStep && ai.StepTargetCoord.X >= 0 ? ai.StepTargetCoord : ai.CurrentGridCoord;
	}

	private static string DescribeTarget(UnitBase target)
	{
		if (target == null || !GodotObject.IsInstanceValid(target)) return "none";
		Vector2I hex = TargetHex(target);
		var pos = target.GlobalPosition;
		return $"{target.UnitName} @hex({hex.X},{hex.Y}) world({Num(pos.X)},{Num(pos.Y)},{Num(pos.Z)})";
	}

	private static void Write(string line)
	{
		var file = EnsureFile();
		if (file == null) return;
		file.StoreLine($"[t={Num(ElapsedSec())}s] {line}");
		file.Flush();
	}

	// Seconds elapsed since combat start (or first logged event).
	private static double ElapsedSec()
	{
		ulong now = Time.GetTicksMsec();
		if (_combatStartMs == 0) _combatStartMs = now;
		return (now - _combatStartMs) / 1000.0;
	}

	private static string Num(double value) => value.ToString("0.00", CultureInfo.InvariantCulture);

	private static FileAccess EnsureFile()
	{
		if (_file != null) return _file;

		DirAccess.MakeDirRecursiveAbsolute("res://logs");

		bool exists = FileAccess.FileExists(LogFilePath);
		_file = FileAccess.Open(LogFilePath, exists ? FileAccess.ModeFlags.ReadWrite : FileAccess.ModeFlags.Write);
		if (_file == null)
		{
			GD.PrintErr($"[CombatPathLogger] Could not open {LogFilePath} ({FileAccess.GetOpenError()}). Pathing log disabled.");
			_openFailed = true;
			return null;
		}

		if (exists) _file.SeekEnd(0);
		_file.Flush();
		return _file;
	}
}
