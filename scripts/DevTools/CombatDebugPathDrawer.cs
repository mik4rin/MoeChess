using System.Text;
using System.Globalization;
using System;
using System.Collections.Generic;
using Godot;
using MoeChess.Settings;

// Debug renderer for unit interaction radius rings (F6 toggles).
public partial class CombatDebugPathDrawer : Node3D
{
	public static CombatDebugPathDrawer Instance { get; private set; }
	private static bool _enabled;
	public static bool Enabled
	{
		get => _enabled;
		set
		{
			_enabled = value;
			if (Instance == null || !GodotObject.IsInstanceValid(Instance)) return;
			Instance.SetProcess(value && DisplayServer.GetName() != "headless");
			if (Instance._meshInstance != null) Instance._meshInstance.Visible = value;
		}
	}

	private MultiMeshInstance3D _meshInstance;
	private MultiMesh _radiusInstances;
	private Transform3D[] _cachedTransforms = Array.Empty<Transform3D>();
	private int _visibleCount = -1;
	private StandardMaterial3D _lineMaterial;

	public static void EnsureInstance(Node caller)
	{
		if (DisplayServer.GetName() == "headless") return;
		if (Instance != null && GodotObject.IsInstanceValid(Instance)) return;
		if (Engine.IsEditorHint()) return;

		var sceneRoot = caller.GetTree()?.CurrentScene ?? caller;
		if (sceneRoot == null) return;

		var drawer = new CombatDebugPathDrawer();
		drawer.Name = "CombatDebugPathDrawer";
		Instance = drawer;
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

		const int segments = 64;
		var vertices = new Vector3[segments * 2];
		for (int i = 0; i < segments; i++)
		{
			float a = Mathf.Tau * i / segments;
			float b = Mathf.Tau * (i + 1) / segments;
			vertices[i * 2] = new Vector3(Mathf.Cos(a), 0, Mathf.Sin(a));
			vertices[i * 2 + 1] = new Vector3(Mathf.Cos(b), 0, Mathf.Sin(b));
		}
		var arrays = new Godot.Collections.Array();
		arrays.Resize((int)Mesh.ArrayType.Max);
		arrays[(int)Mesh.ArrayType.Vertex] = vertices;
		var ring = new ArrayMesh();
		ring.AddSurfaceFromArrays(Mesh.PrimitiveType.Lines, arrays);
		_radiusInstances = new MultiMesh { TransformFormat = MultiMesh.TransformFormatEnum.Transform3D, Mesh = ring };
		_lineMaterial = new StandardMaterial3D
		{
			ShadingMode = BaseMaterial3D.ShadingModeEnum.Unshaded,
			AlbedoColor = Colors.Cyan,
			Transparency = BaseMaterial3D.TransparencyEnum.Alpha,
			CullMode = BaseMaterial3D.CullModeEnum.Disabled,
			NoDepthTest = false
		};

		_meshInstance = new MultiMeshInstance3D
		{
			Name = "DebugLineMesh",
			Multimesh = _radiusInstances,
			MaterialOverride = _lineMaterial,
			CastShadow = GeometryInstance3D.ShadowCastingSetting.Off
		};
		AddChild(_meshInstance);
		SetProcess(Enabled);
		if (!Enabled) _meshInstance.Visible = false;

		GD.Print("[CombatDebugPathDrawer] Unit interaction radius initialized. Toggle with F6 (radius) / F7 (VFX hitboxes).");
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
				GD.Print($"[CombatDebugPathDrawer] Unit interaction radius: {(Enabled ? "ENABLED" : "DISABLED")}");
				GameChatLog.Log($"[RADIUS] Unit interaction radius: {(Enabled ? "ON" : "OFF")}");
				GetViewport()?.SetInputAsHandled();
			}
			else if (key.Keycode == Key.F7)
			{
				VfxCollision.DebugDrawHitboxes = !VfxCollision.DebugDrawHitboxes;
				var activeVfx = GetTree()?.GetNodesInGroup("active_vfx");
				if (activeVfx != null)
				{
					for (int i = 0; i < activeVfx.Count; i++)
					{
						if (activeVfx[i] is SpecialEffect vfx && GodotObject.IsInstanceValid(vfx))
						{
							vfx.RefreshDebugHitboxVisual();
						}
					}
				}
				GD.Print($"[VFX] Visual VFX hitboxes: {(VfxCollision.DebugDrawHitboxes ? "ENABLED" : "DISABLED")}");
				GameChatLog.Log($"[HITBOX] Visual VFX hitboxes: {(VfxCollision.DebugDrawHitboxes ? "ON" : "OFF")}");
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

	public override void _Process(double delta)
	{
		if (_radiusInstances == null) return;
		if (!Enabled)
		{
			SetProcess(false);
			return;
		}

		var viewedUnits = UnitBase.GetUnitsForBoard(PovRenderOptimizer.ResolveCurrentViewedBoardId());
		int required = viewedUnits.Count;
		if (required > _cachedTransforms.Length)
		{
			int capacity = Mathf.Max(32, _cachedTransforms.Length * 2);
			while (capacity < required) capacity *= 2;
			_cachedTransforms = new Transform3D[capacity];
			_radiusInstances.InstanceCount = capacity;
			_visibleCount = -1;
		}
		int index = 0;
		foreach (var unit in viewedUnits)
		{
			if (!GodotObject.IsInstanceValid(unit) || unit.IsQueuedForDeletion()
				|| !unit.IsVisibleInTree() || !unit.IsInteractable || unit.Stats.IsDead) continue;
			var transform = new Transform3D(Basis.FromScale(Vector3.One * UnitDragController.InteractionRadius), unit.GlobalPosition + Vector3.Up * 0.05f);
			if (index >= _visibleCount || !_cachedTransforms[index].IsEqualApprox(transform))
			{
				_cachedTransforms[index] = transform;
				_radiusInstances.SetInstanceTransform(index, transform);
			}
			index++;
		}
		if (index != _visibleCount)
		{
			_visibleCount = index;
			_radiusInstances.VisibleInstanceCount = index;
		}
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
