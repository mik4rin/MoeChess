using System;
using System.Collections.Generic;
using Godot;

public enum SimulationMode
{
	None,
	DummyTest,
	PvpTest
}

// Runs battle simulation modes (Dummy Test and PVP Test).
public partial class CombatSimulationController : Node
{
    public override void _Input(InputEvent @event)
    {
        if (LoadingScreen.IsLoading || GetViewport()?.GuiGetFocusOwner() is LineEdit or TextEdit
            || DebugSpawnController.Instance?.IsChatOpen == true || MoeChess.UI.PauseMenu.Instance?.IsOpen == true
            || MoeChess.UI.GraphicsSettingsUI.Instance?.IsOpen == true || IsStageNetworkClient()) return;
        if (@event is not InputEventKey key || !key.Pressed || key.Echo || key.Keycode != Key.S || !key.CtrlPressed || key.AltPressed) return;
        if (key.ShiftPressed) SkipOngoingRoundTimer();
        else
        {
            if (MoeChess.Shards.ShardService.Instance is { } service && service.TryTriggerDebugShardSelection(out int num, out var tier))
                GameChatLog.Log($"[DEBUG] Triggered Shard Selection #{num} ({MoeChess.Shards.ShardCatalog.GetTierDisplayName(tier)}).");
            else GameChatLog.Log("[DEBUG] Cannot trigger Shard Selection (active offer or 3/3 Shards filled).");
        }
        GetViewport()?.SetInputAsHandled();
    }

	public static CombatSimulationController Instance { get; private set; }

	private CanvasLayer _canvasLayer;
	private HBoxContainer _buttonContainer;
	private Button _dummyButton;
	private Button _simulateButton; // Kept as _simulateButton for backward compatibility
	private Node _playerHexField;
	private Node _enemyHexField;
	private Node _playerBench;

	private bool _isSimulating = false;
	private SimulationMode _currentMode = SimulationMode.None;
	private float _countdownTimer = 0f;
	private float _combatTimer = 0f;
	public const float SimulationTickInterval = CombatTuning.SimulationTickInterval;
	private float _combatTickAccumulator = 0f;
	private bool _isCombatPhase = false;
	private bool _isPostCombatPhase = false;
	private float _postCombatTimer = 0f;
	private float _countdownSyncTimer = 0f;
	private DummyUnit _dummyUnit = null;
	private readonly List<DummyUnit> _dummyUnits = new();
	private static readonly Comparison<UnitBase> _readingOrderComparison = UnitCombatAI.CompareUnitsByGridReadingOrder;
	private readonly List<UnitBase> _deterministicUnits = new();
	private float _sortTimer = 0f;
	private int _lastActiveUnitCount = -1;
	private int _lastButtonSecond = -1;
	private Vector2 _lastButtonVpSize = Vector2.Zero;

	public bool IsSimulating => _isSimulating;
	public bool IsCombatPhase => _isCombatPhase;
	public bool IsPostCombatPhase => _isPostCombatPhase;
	public SimulationMode CurrentMode => _currentMode;
	public bool IsCombatLocked => IsStageLoopActive ? AreStageFieldsLocked
		: _isSimulating && (_isCombatPhase || _isPostCombatPhase || _currentMode != SimulationMode.DummyTest);
	public float CombatTimer => _combatTimer;

	public static long CurrentTick { get; private set; } = 0;
	public void SetCombatPhaseForTesting(bool isCombat)
	{
		_isCombatPhase = isCombat;
		_isPostCombatPhase = false;
		_isSimulating = isCombat;
		_combatTimer = isCombat ? 45.0f : 0f;
		SetProcess(_isSimulating);
	}
	public void SetSimulatingForTesting(bool isSim) { _isSimulating = isSim; SetProcess(_isSimulating); }

	private bool _viewportResizeConnected;

	public override void _EnterTree()
	{
		base._EnterTree();
		Instance = this;
	}

	public override void _ExitTree()
	{
		if (_viewportResizeConnected)
		{
			var vp = GetViewport();
			if (vp != null) vp.SizeChanged -= UpdatePosition;
			_viewportResizeConnected = false;
		}
		CombatEvents.ClearAll();
		FloatingCombatText.Reset();
		CombatProjectile.ReleaseShared();
		UnitReadabilityManager.ReleaseShared();
		StarGlowShared.Reset();
		VFX.ClearPool();
		PathLearningDatabase.Instance.SaveDatabase();
		if (Instance == this) Instance = null;
		base._ExitTree();
	}

	public override void _Ready()
	{
		// Step simulation before frame-driven unit and VFX presentation.
		ProcessPriority = -20;
		FindHexFields();
		BuildUI();
		CombatDebugPathDrawer.EnsureInstance(this);
		var vp = GetViewport();
		if (vp != null && !_viewportResizeConnected)
		{
			vp.SizeChanged += UpdatePosition;
			_viewportResizeConnected = true;
		}
		UpdatePosition();
		SetProcess(_isSimulating);
	}

	private void FindHexFields()
	{
		if (PlayerManager.Instance != null)
		{
			var b1 = PlayerManager.Instance.GetBoard(1);
			if (b1 != null)
			{
				_playerHexField = b1.PlayerHexField;
				_enemyHexField = b1.EnemyHexField;
				_playerBench = b1.PlayerBench;
				return;
			}
		}

		var root = GetTree().CurrentScene ?? GetParent();
		if (root != null)
		{
			_playerHexField = root.FindChild("PlayerHexField", true, false);
			_enemyHexField = root.FindChild("EnemyHexField", true, false);
			_playerBench = root.FindChild("PlayerBench", true, false);
		}
	}

	private void BuildUI()
	{
		_canvasLayer = new CanvasLayer { Layer = 9, Name = "CombatSimLayer" };
		AddChild(_canvasLayer);

		_buttonContainer = new HBoxContainer
		{
			Name = "SimulateButtonsContainer",
			MouseFilter = Control.MouseFilterEnum.Ignore
		};
		_buttonContainer.AddThemeConstantOverride("separation", 8);

		var normalStyle = new StyleBoxFlat
		{
			BgColor = new Color(0.08f, 0.12f, 0.18f, 0.92f),
			BorderColor = new Color(0.85f, 0.65f, 0.25f, 0.90f),
			BorderWidthLeft = 2,
			BorderWidthTop = 2,
			BorderWidthRight = 2,
			BorderWidthBottom = 2,
			CornerRadiusTopLeft = 0,
			CornerRadiusTopRight = 0,
			CornerRadiusBottomLeft = 0,
			CornerRadiusBottomRight = 0,
			ContentMarginLeft = 13,
			ContentMarginRight = 13
		};
		var hoverStyle = (StyleBoxFlat)normalStyle.Duplicate();
		hoverStyle.BgColor = new Color(0.14f, 0.20f, 0.28f, 0.95f);
		hoverStyle.BorderColor = new Color(1.0f, 0.85f, 0.35f, 1.0f);

		var pressedStyle = (StyleBoxFlat)normalStyle.Duplicate();
		pressedStyle.BgColor = new Color(0.05f, 0.08f, 0.12f, 0.95f);

		// 1. Dummy Test Button
		_dummyButton = new Button
		{
			Name = "DummyTestButton",
			Text = "[DUMMY TEST]",
			CustomMinimumSize = new Vector2(164, 45),
			FocusMode = Control.FocusModeEnum.None,
			MouseFilter = Control.MouseFilterEnum.Stop
		};
		_dummyButton.AddThemeFontSizeOverride("font_size", 15);
		_dummyButton.AddThemeStyleboxOverride("normal", normalStyle);
		_dummyButton.AddThemeStyleboxOverride("hover", hoverStyle);
		_dummyButton.AddThemeStyleboxOverride("pressed", pressedStyle);
		_dummyButton.AddThemeColorOverride("font_color", new Color(0.95f, 0.95f, 0.95f));
		_dummyButton.Pressed += OnDummyButtonPressed;

		// 2. PVP Test Button (kept as _simulateButton for backward compatibility)
		_simulateButton = new Button
		{
			Name = "PvpTestButton",
			Text = "[PVP TEST]",
			CustomMinimumSize = new Vector2(164, 45),
			FocusMode = Control.FocusModeEnum.None,
			MouseFilter = Control.MouseFilterEnum.Stop
		};
		_simulateButton.AddThemeFontSizeOverride("font_size", 15);
		_simulateButton.AddThemeStyleboxOverride("normal", normalStyle);
		_simulateButton.AddThemeStyleboxOverride("hover", hoverStyle);
		_simulateButton.AddThemeStyleboxOverride("pressed", pressedStyle);
		_simulateButton.AddThemeColorOverride("font_color", new Color(0.95f, 0.95f, 0.95f));
		_simulateButton.Pressed += OnPvpButtonPressed;

		_buttonContainer.AddChild(_dummyButton);
		_buttonContainer.AddChild(_simulateButton);
		_canvasLayer.AddChild(_buttonContainer);
		BuildStageControls(normalStyle, hoverStyle, pressedStyle);

		UpdatePosition();
	}

	public void UpdatePosition()
	{
		if (_buttonContainer == null) return;
		var vpSize = GetViewport()?.GetVisibleRect().Size ?? new Vector2(1920, 1080);
		if (vpSize == _lastButtonVpSize) return;
		_lastButtonVpSize = vpSize;
		// Bottom-left with 25px padding
		_buttonContainer.Position = new Vector2(25, vpSize.Y - 70);
	}

	private void OnDummyButtonPressed()
	{
		if (_isSimulating)
		{
			EndSimulation();
			return;
		}
		StartDummySimulation();
	}

	private void OnPvpButtonPressed()
	{
		if (_isSimulating)
		{
			if (MoeChess.Network.NetworkManager.Instance != null && MoeChess.Network.NetworkManager.Instance.IsConnectedToGame && !MoeChess.Network.NetworkManager.Instance.IsHost)
			{
				MoeChess.Network.NetworkManager.Instance.RequestCancelCombat();
				return;
			}
			EndSimulation();
			return;
		}

		if (MoeChess.Network.NetworkManager.Instance != null && MoeChess.Network.NetworkManager.Instance.IsConnectedToGame && !MoeChess.Network.NetworkManager.Instance.IsHost)
		{
			MoeChess.Network.NetworkManager.Instance.RequestStartPvpCombat();
			return;
		}

		StartPvpSimulation();
	}

	private void OnSimulateButtonPressed() => OnPvpButtonPressed();

	// Dummy Test: spawns a 100k HP dummy and starts combat after 5s.
	public void StartDummySimulation()
	{
		if (_isSimulating) return;
		FindHexFields();

		_isSimulating = true;
		SetProcess(true);
		_isCombatPhase = false;
		_isPostCombatPhase = false;
		_currentMode = SimulationMode.DummyTest;
		_countdownTimer = 2;  // preparation
		_combatTimer = 60;    // combat
		_postCombatTimer = 2; // after combat

		ClearAllDummyUnits();

		UnitDragController.Instance?.CancelDrag();
		PlayerManager.Instance?.CheckAndDeployBenchUnitsToHexAllPlayers();
		PlayerManager.Instance?.SyncPlayer1DataFromBoard();
		PlayerManager.Instance?.TakeAllBoardSnapshots();

		int totalDummiesSpawned = 0;
		var sceneRoot = GetTree()?.CurrentScene ?? GetParent();
		var allUnits = new List<UnitBase>();
		UnitBase.FindUnitsInTree(sceneRoot, allUnits);

		if (PlayerManager.Instance != null)
		{
			foreach (var kvp in PlayerManager.Instance.GetAllBoards())
			{
				var board = kvp.Value;
				if (board == null || board.EnemyHexField == null) continue;

				board.ClearVisitingUnits();
				var randomHexes = GetRandomFreeHexes(board.EnemyHexField, allUnits, 9);
				foreach (var hex in randomHexes)
				{
					var dummy = board.SpawnDummyUnit(hex, 100000, clearVisitingUnits: false);
					if (dummy == null) continue;

					_dummyUnits.Add(dummy);
					allUnits.Add(dummy);
					totalDummiesSpawned++;
				}
			}
		}
		else
		{
			var randomHexes = GetRandomFreeHexes(_enemyHexField, allUnits, 9);
			foreach (var hex in randomHexes)
			{
				SpawnDummyUnit(hex);
				totalDummiesSpawned++;
			}
		}

		GameChatLog.Log($"[DUMMY] {totalDummiesSpawned} targets spawned (5s)");
		UpdateButtonText();
	}

	private List<Vector2I> GetRandomFreeHexes(Node hexField, List<UnitBase> allUnits, int maxCount)
	{
		var availableHexes = GetAllFreeHexes(hexField, allUnits);
		for (int i = availableHexes.Count - 1; i > 0; i--)
		{
			int j = (int)(GD.Randi() % (uint)(i + 1));
			(availableHexes[i], availableHexes[j]) = (availableHexes[j], availableHexes[i]);
		}

		if (availableHexes.Count > maxCount)
		{
			availableHexes.RemoveRange(maxCount, availableHexes.Count - maxCount);
		}

		return availableHexes;
	}

	public void ClearAllDummyUnits()
	{
		for (int i = _dummyUnits.Count - 1; i >= 0; i--)
		{
			var d = _dummyUnits[i];
			if (d != null && GodotObject.IsInstanceValid(d))
			{
				d.CombatAI?.StopCombat();
				HexBattleGrid.Instance?.RemoveUnit(d, d.BoardId);
				if (d.HexCoord.X >= 0 && d.HexCoord.Y >= 0)
				{
					_enemyHexField?.Call("unplace_unit", d.HexCoord.X, d.HexCoord.Y);
					var board = PlayerManager.Instance?.GetBoard(d.BoardId);
					board?.EnemyHexField?.Call("unplace_unit", d.HexCoord.X, d.HexCoord.Y);
				}
				d.QueueFree();
			}
		}
		_dummyUnits.Clear();

		if (_dummyUnit != null && GodotObject.IsInstanceValid(_dummyUnit))
		{
			_dummyUnit.CombatAI?.StopCombat();
			HexBattleGrid.Instance?.RemoveUnit(_dummyUnit, _dummyUnit.BoardId);
			if (_dummyUnit.HexCoord.X >= 0 && _dummyUnit.HexCoord.Y >= 0)
			{
				_enemyHexField?.Call("unplace_unit", _dummyUnit.HexCoord.X, _dummyUnit.HexCoord.Y);
			}
			_dummyUnit.QueueFree();
			_dummyUnit = null;
		}
	}

	private void SpawnDummyUnit(Vector2I hex)
	{
		if (_enemyHexField == null) return;

		DummyUnit dummy = null;
		var scene = MoeChess.Common.ResourceCache.GetScene("res://scenes/units/unit_dummy.tscn");
		if (scene != null) dummy = scene.Instantiate<DummyUnit>();
		if (dummy == null)
		{
			dummy = new DummyUnit();
		}

		dummy.UnitName = "Target Dummy";
		dummy.Cost = 0;
		dummy.OwningPlayerNumber = 0;
		dummy.OwningPlayerName = "Enemy";
		dummy.IsEnemyUnit = true;
		dummy.BoardId = 1;

		var board1 = PlayerManager.Instance?.GetBoard(1);
		if (board1?.UnitsContainer != null) board1.UnitsContainer.AddChild(dummy);
		else GetParent().AddChild(dummy);

		_enemyHexField.Call("place_unit", hex.X, hex.Y, dummy);
		dummy.HexCoord = hex;
		dummy.CurrentState = UnitState.OnField;
		dummy.SetFacingSouth();
		dummy.ConfigureDummyStats(100000);

		_dummyUnit = dummy;
		_dummyUnits.Add(dummy);
	}

	// PVP Test: 8-player mirrored combat (5s prep, 45s fight, 10s post).
	public void StartPvpSimulation()
	{
		if (_isSimulating) return;
		FindHexFields();

		ClearAllDummyUnits();

		_isSimulating = true;
		SetProcess(true);
		_isCombatPhase = false;
		_isPostCombatPhase = false;
		_currentMode = SimulationMode.PvpTest;
		_countdownTimer = 5.0f;  // 5 secs preparation
		_combatTimer = 45.0f;    // 45 secs combat
		_postCombatTimer = 5.0f; // 5 secs after combat

		if (PlayerManager.Instance != null)
		{
			PlayerManager.Instance.StartCombatRound();
			int oppId = PlayerManager.Instance.GetOpponentIdForPlayer(PlayerManager.Instance.CurrentScoutedPlayerId);
			var opp = PlayerManager.Instance.GetPlayer(oppId);
			var cur = PlayerManager.Instance.CurrentScoutedPlayer;
			GameChatLog.PvpRound(PlayerManager.Instance.CurrentRound, cur?.Name ?? "Player", opp?.Name ?? "Enemy", 5.0f);
		}
		else
		{
			int targetCount = (int)(GD.Randi() % 5) + 2;
			int playerCount = EnsurePlayerUnitsAndCount(targetCount);
			SpawnEqualEnemies(playerCount);
			GameChatLog.Log($"[PVP TEST] {playerCount}v{playerCount} (5s)");
		}

		UpdateButtonText();
	}

	public void StartSimulation() => StartPvpSimulation();

	private bool IsHexOccupied(Node hexField, int r, int c, List<UnitBase> allUnits)
	{
		if (hexField == null) return true;
		var occ = hexField.Call("get_unit_at_hex", r, c).AsGodotObject() as UnitBase;
		if (occ != null && GodotObject.IsInstanceValid(occ) && !occ.Stats.IsDead && !occ.IsQueuedForDeletion())
		{
			return true;
		}

		Vector3 hexWorldPos = (Vector3)hexField.Call("get_hex_global_position", r, c);
		if (allUnits != null)
		{
			foreach (var u in allUnits)
			{
				if (u == null || !GodotObject.IsInstanceValid(u) || u.Stats.IsDead || u.IsQueuedForDeletion()) continue;
				if (u.CurrentState == UnitState.Dragging) continue;

				float dSq = (new Vector2(u.GlobalPosition.X - hexWorldPos.X, u.GlobalPosition.Z - hexWorldPos.Z)).LengthSquared();
				if (dSq < 1.35f * 1.35f)
				{
					return true;
				}
			}
		}

		return false;
	}

	private List<Vector2I> GetAllFreeHexes(Node hexField, List<UnitBase> allUnits)
	{
		var freeHexes = new List<Vector2I>();
		if (hexField == null) return freeHexes;

		for (int r = 0; r < 4; r++)
		{
			for (int c = 0; c < 9; c++)
			{
				if (!IsHexOccupied(hexField, r, c, allUnits))
				{
					freeHexes.Add(new Vector2I(r, c));
				}
			}
		}
		return freeHexes;
	}

	private void SpawnEqualEnemies(int targetCount)
	{
		if (_enemyHexField == null) return;

		var sceneRoot = GetTree()?.CurrentScene ?? GetParent();
		var allUnits = new List<UnitBase>();
		UnitBase.FindUnitsInTree(sceneRoot, allUnits);

		var availableHexes = GetAllFreeHexes(_enemyHexField, allUnits);
		int currentCount = 0;

		for (int r = 0; r < 4; r++)
		{
			for (int c = 0; c < 9; c++)
			{
				var occ = _enemyHexField.Call("get_unit_at_hex", r, c).AsGodotObject() as UnitBase;
				if (occ != null && GodotObject.IsInstanceValid(occ) && !occ.Stats.IsDead && occ.IsEnemyUnit)
				{
					currentCount++;
				}
			}
		}

		// Shuffle available hexes
		for (int i = availableHexes.Count - 1; i > 0; i--)
		{
			int j = (int)(GD.Randi() % (uint)(i + 1));
			(availableHexes[i], availableHexes[j]) = (availableHexes[j], availableHexes[i]);
		}

		int toSpawn = Mathf.Max(0, targetCount - currentCount);
		toSpawn = Mathf.Min(toSpawn, availableHexes.Count);
		int[] unitIds = GetPlayableUnitIds();

		for (int i = 0; i < toSpawn; i++)
		{
			int unitId = unitIds[GD.Randi() % (uint)unitIds.Length];
			var data = GameDatabase.GetUnitById(unitId);
			if (data == null || string.IsNullOrEmpty(data.ScenePath)) continue;

			var scene = MoeChess.Common.ResourceCache.GetScene(data.ScenePath);
			if (scene == null) continue;

			var unit = scene.Instantiate<UnitBase>();
			if (unit == null) continue;

			unit.UnitName = data.Name;
			unit.Cost = data.Cost;
			unit.OwningPlayerNumber = 2;
			unit.OwningPlayerName = "Enemy";
			unit.IsEnemyUnit = true;
			unit.BoardId = 1;

			var board1 = PlayerManager.Instance?.GetBoard(1);
			if (board1?.UnitsContainer != null) board1.UnitsContainer.AddChild(unit);
			else GetParent().AddChild(unit);

			var hex = availableHexes[i];
			_enemyHexField.Call("place_unit", hex.X, hex.Y, unit);
			unit.HexCoord = hex;
			unit.CurrentState = UnitState.OnField;
			unit.SetFacingSouth();
			unit.ApplyDatabaseStats(1);
			allUnits.Add(unit);

			if (unit.HealthBar3D != null)
			{
				unit.HealthBar3D.UpdateBars();
			}
		}
	}

	private int EnsurePlayerUnitsAndCount(int targetCount)
	{
		if (_playerHexField == null) return 0;

		var sceneRoot = GetTree()?.CurrentScene ?? GetParent();
		var allUnits = new List<UnitBase>();
		UnitBase.FindUnitsInTree(sceneRoot, allUnits);

		var availableHexes = GetAllFreeHexes(_playerHexField, allUnits);
		int currentCount = 0;

		for (int r = 0; r < 4; r++)
		{
			for (int c = 0; c < 9; c++)
			{
				var u = _playerHexField.Call("get_unit_at_hex", r, c).AsGodotObject() as UnitBase;
				if (u != null && GodotObject.IsInstanceValid(u) && !u.Stats.IsDead && !u.IsEnemyUnit)
				{
					currentCount++;
				}
			}
		}

		// Move bench units left-to-right onto hexes without spawning new ones.
		if (_playerBench != null && currentCount < targetCount)
		{
			for (int slot = 0; slot < 10; slot++)
			{
				if (currentCount >= targetCount) break;
				var unit = _playerBench.Call("get_unit_at_slot", slot).AsGodotObject() as UnitBase;
				if (unit == null || !GodotObject.IsInstanceValid(unit) || unit.IsQueuedForDeletion() || unit.Stats.IsDead) continue;
				if (unit.IsEnemyUnit) continue;

				if (availableHexes.Count == 0) break;
				var hex = availableHexes[0];
				availableHexes.RemoveAt(0);

				_playerBench.Call("unbench_unit", slot);
				_playerHexField.Call("place_unit", hex.X, hex.Y, unit);
				unit.BenchSlotIndex = -1;
				unit.HexCoord = hex;
				unit.CurrentState = UnitState.OnField;
				unit.SetFacingNorth();
				unit.RestingPosition = unit.GlobalPosition;
				if (unit.HealthBar3D != null)
				{
					unit.HealthBar3D.UpdatePosition();
					unit.HealthBar3D.UpdateBars();
				}
				allUnits.Add(unit);
				currentCount++;
			}
		}

		return currentCount;
	}

	private static int[] GetPlayableUnitIds()
	{
		var list = new List<int>();
		foreach (var u in GameDatabase.UnitsById.Values)
		{
			if (u.Cost > 0 && !string.IsNullOrEmpty(u.ScenePath))
				list.Add(u.Id);
		}
		return list.Count > 0 ? list.ToArray() : new int[] { 1, 2, 3, 4, 5 };
	}

	private UnitBase SpawnPlayerFieldUnit(int unitId, int r, int c)
	{
		var data = GameDatabase.GetUnitById(unitId);
		if (data == null || string.IsNullOrEmpty(data.ScenePath)) return null;

		var scene = MoeChess.Common.ResourceCache.GetScene(data.ScenePath);
		if (scene == null) return null;

		var unit = scene.Instantiate<UnitBase>();
		if (unit == null) return null;

		unit.UnitName = data.Name;
		unit.Cost = data.Cost;
		unit.OwningPlayerNumber = 1;
		unit.OwningPlayerName = "Player 1";
		unit.IsEnemyUnit = false;
		unit.BoardId = 1;

		var board1 = PlayerManager.Instance?.GetBoard(1);
		if (board1?.UnitsContainer != null) board1.UnitsContainer.AddChild(unit);
		else GetParent().AddChild(unit);

		_playerHexField.Call("place_unit", r, c, unit);
		unit.HexCoord = new Vector2I(r, c);
		unit.CurrentState = UnitState.OnField;
		unit.SetFacingNorth();
		unit.ApplyDatabaseStats(1);

		if (unit.HealthBar3D != null)
		{
			unit.HealthBar3D.UpdateBars();
		}
		return unit;
	}

	public override void _Process(double delta)
	{
		if (!_isSimulating)
		{
			SetProcess(false);
			return;
		}

		float dt = (float)delta;
		bool isNetworkClient = MoeChess.Network.NetworkManager.Instance != null 
			&& MoeChess.Network.NetworkManager.Instance.IsConnectedToGame 
			&& !MoeChess.Network.NetworkManager.Instance.IsHost;

		bool isNetworkHost = MoeChess.Network.NetworkManager.Instance != null 
			&& MoeChess.Network.NetworkManager.Instance.IsConnectedToGame 
			&& MoeChess.Network.NetworkManager.Instance.IsHost;

		if (ProcessStagePlanning(dt, isNetworkClient)) return;
		if (_stagePhase == MoeChess.Combat.MatchRoundPhase.Results)
		{
			ProcessStageResults(dt, isNetworkClient);
			return;
		}

		// Phase 1: 5s countdown
		if (!_isCombatPhase && !_isPostCombatPhase)
		{
			_countdownTimer -= dt;
			if (IsStageLoopActive)
			{
				PlayerManager.Instance.CombatCountdownTimer = Mathf.Max(0f, _countdownTimer);
				RefreshStageStatus();
			}
			TryUpdateButtonText();

			if (isNetworkHost)
			{
				_countdownSyncTimer += dt;
				if (_countdownSyncTimer >= 0.25f)
				{
					_countdownSyncTimer = 0f;
					MoeChess.Network.NetworkManager.Instance?.BroadcastCombatCountdown(_countdownTimer);
				}
			}

			if (_countdownTimer <= 0f)
			{
				if (!isNetworkClient)
				{
					StartCombatPhase();
				}
				else
				{
					_countdownTimer = 0f;
				}
			}
		}
		// Phase 2: Active combat
		else if (_isCombatPhase)
		{
			if (!IsStageLoopActive) _combatTimer -= dt;
			bool ranCombatTick = false;

			// 1. Fixed 30 Hz authoritative simulation ticks
			const int MaxTicksPerFrame = 2;
			_combatTickAccumulator += dt;
			if (_combatTickAccumulator > SimulationTickInterval * MaxTicksPerFrame)
				_combatTickAccumulator = SimulationTickInterval * MaxTicksPerFrame;

			int ticksThisFrame = 0;
			while (_isCombatPhase && _combatTickAccumulator >= SimulationTickInterval && ticksThisFrame < MaxTicksPerFrame)
			{
				RunDeterministicCombatTick(SimulationTickInterval);
				ranCombatTick = true;
				_combatTickAccumulator -= SimulationTickInterval;
				ticksThisFrame++;
			}
			if (ranCombatTick)
			{
				TryUpdateButtonText();
				if (IsStageLoopActive) RefreshStageStatus();
			}
			if (!_isCombatPhase) return;

			// 2. Sub-tick visual interpolation at monitor frame rate
			float interpAlpha = Mathf.Clamp(_combatTickAccumulator / SimulationTickInterval, 0f, 1f);
			VfxSimulationManager.InterpolationAlpha = interpAlpha;
			RunUnitMovementFrame(dt, interpAlpha);

			if (!IsStageLoopActive && !isNetworkClient)
			{
				if ((ranCombatTick && CheckNaturalCombatEnd()) || _combatTimer <= 0f)
				{
					EndCombatToPostCombatPhase();
				}
			}
		}
		// Phase 3: 5s Post-combat countdown (visitors return home after 5s)
		else if (_isPostCombatPhase)
		{
			_postCombatTimer -= dt;
			TryUpdateButtonText();

			if (!isNetworkClient)
			{
				if (_postCombatTimer <= 0f)
				{
					FinishPostCombatPhase();
				}
			}
		}
	}

	public void RunUnitMovementFrame(float dt, float interpAlpha = 0f)
	{
		int viewedBoard = PovRenderOptimizer.ViewedBoardId;
		var boardUnits = UnitBase.GetUnitsForBoard(viewedBoard);
		for (int i = 0; i < boardUnits.Count; i++)
		{
			var u = boardUnits[i];
			if (u != null && GodotObject.IsInstanceValid(u) && !u.IsQueuedForDeletion()
				&& u.CurrentState == UnitState.OnField && u.CombatAI != null && u.CombatAI.IsCombatActive)
			{
				u.CombatAI.ProcessMovementFrame(dt, interpAlpha);
			}
		}
	}

	public void RunDeterministicCombatTick(float dt)
	{
		CurrentTick++;
		_deterministicUnits.Clear();
		var all = UnitBase.AllUnits;
		for (int i = 0; i < all.Count; i++)
		{
			var u = all[i];
			if (u != null && GodotObject.IsInstanceValid(u) && !u.IsQueuedForDeletion()
				&& u.CurrentState == UnitState.OnField && u.CombatAI != null
				&& (u.CombatAI.IsCombatActive || (IsStageLoopActive && !u.Stats.IsDead)))
			{
				_deterministicUnits.Add(u);
			}
		}

		// Deterministic sort every tick guarantees reproducible AI execution order
		_deterministicUnits.Sort(_readingOrderComparison);

		for (int i = 0; i < _deterministicUnits.Count; i++)
		{
			var u = _deterministicUnits[i];
			if (u != null && GodotObject.IsInstanceValid(u) && !u.IsQueuedForDeletion())
			{
				u.StepDeterministicBuffsAndStatuses(dt);
				if (u.CombatAI.IsCombatActive) u.ItemEffects?.OnTick(dt);
			}
		}

		for (int i = 0; i < _deterministicUnits.Count; i++)
		{
			var u = _deterministicUnits[i];
			if (u != null && GodotObject.IsInstanceValid(u) && !u.IsQueuedForDeletion() && u.CombatAI.IsCombatActive)
			{
				u.CombatAI?.RunCombatTick(dt);
			}
		}

		MoeChess.Combat.Determinism.CombatTickScheduler.Tick(CurrentTick, dt);
		CombatProjectile.TickAll(CurrentTick);
		VfxSimulationManager.RunSimulationTick(dt);
		SynergyEffects.OnCombatTick(dt);
		MoeChess.Shards.ShardService.Instance?.OnCombatTick(dt);

		if (CurrentTick % 30 == 0 && MoeChess.Network.NetworkManager.Instance?.IsConnectedToGame == true)
		{
			ulong hash = MoeChess.Combat.Determinism.CombatHash.Compute(CurrentTick, _deterministicUnits);
			MoeChess.Network.NetworkManager.Instance?.ReportCombatHash(CurrentTick, hash);
		}
		if (IsStageLoopActive) EvaluateStageCombatTick();
	}

	private bool CheckNaturalCombatEnd()
	{
		if (_currentMode == SimulationMode.DummyTest)
		{
			bool anyDummyAlive = false;
			foreach (var d in _dummyUnits)
			{
				if (d != null && GodotObject.IsInstanceValid(d) && !d.Stats.IsDead && d.Stats.health_current > 0)
				{
					anyDummyAlive = true;
					break;
				}
			}
			if (!anyDummyAlive) return true;

			bool anyPlayerAlive = false;
			var all = UnitBase.AllUnits;
			for (int i = 0; i < all.Count; i++)
			{
				var u = all[i];
				if (u != null && GodotObject.IsInstanceValid(u) && !u.IsQueuedForDeletion()
					&& u.CurrentState == UnitState.OnField && !u.Stats.IsDead && u.Stats.health_current > 0 && !u.IsEnemyUnit)
				{
					anyPlayerAlive = true;
					break;
				}
			}
			return !anyPlayerAlive;
		}

		if (PlayerManager.Instance != null && _currentMode == SimulationMode.PvpTest)
		{
			bool anyBoardFighting = false;
			foreach (var b in PlayerManager.Instance.GetAllBoards().Keys)
			{
				int homeAlive = 0;
				int enemyAlive = 0;
				var bUnits = OptimizationConfig.Enabled ? UnitBase.GetUnitsForBoard(b) : (IReadOnlyList<UnitBase>)UnitBase.AllUnits;
				for (int i = 0; i < bUnits.Count; i++)
				{
					var u = bUnits[i];
					if (u != null && GodotObject.IsInstanceValid(u) && !u.IsQueuedForDeletion() && !u.Stats.IsDead && u.Stats.health_current > 0 && u.CurrentState == UnitState.OnField && (OptimizationConfig.Enabled || u.BoardId == b))
					{
						if (u.IsEnemyUnit) enemyAlive++;
						else homeAlive++;
					}
				}
				if (homeAlive > 0 && enemyAlive > 0)
				{
					anyBoardFighting = true;
					break;
				}
			}
			return !anyBoardFighting;
		}

		var fieldUnits = GetAllFieldUnits();
		int alivePlayer = 0;
		int aliveEnemy = 0;
		foreach (var u in fieldUnits)
		{
			if (u != null && GodotObject.IsInstanceValid(u) && !u.IsQueuedForDeletion() && !u.Stats.IsDead && u.Stats.health_current > 0)
			{
				if (u.IsEnemyUnit) aliveEnemy++;
				else alivePlayer++;
			}
		}
		return alivePlayer == 0 || aliveEnemy == 0;
	}

	private void AssignDeterministicNetworkInstanceIds()
	{
		var fieldUnits = new List<UnitBase>();
		var all = UnitBase.AllUnits;
		for (int i = 0; i < all.Count; i++)
		{
			var u = all[i];
			if (u != null && GodotObject.IsInstanceValid(u) && !u.IsQueuedForDeletion() && u.CurrentState == UnitState.OnField)
			{
				fieldUnits.Add(u);
			}
		}

		fieldUnits.Sort((a, b) =>
		{
			int c = a.BoardId.CompareTo(b.BoardId);
			if (c != 0) return c;
			c = a.OwningPlayerNumber.CompareTo(b.OwningPlayerNumber);
			if (c != 0) return c;
			c = a.IsEnemyUnit.CompareTo(b.IsEnemyUnit);
			if (c != 0) return c;
			c = a.HexCoord.X.CompareTo(b.HexCoord.X);
			if (c != 0) return c;
			c = a.HexCoord.Y.CompareTo(b.HexCoord.Y);
			if (c != 0) return c;
			return string.CompareOrdinal(a.UnitName, b.UnitName);
		});

		for (int i = 0; i < fieldUnits.Count; i++)
		{
			fieldUnits[i].NetworkInstanceId = i + 1;
		}
	}

	private void StartCombatPhase()
	{
		UnitDragController.Instance?.CancelDrag();
		CurrentTick = 0;
		MoeChess.Combat.Determinism.CombatTickScheduler.ResetForNewCombat();
		AssignDeterministicNetworkInstanceIds();
		_combatTickAccumulator = 0f;
		// Pathing log: time base + marker for the new combat
		CombatPathLogger.OnCombatStart();
		_isCombatPhase = true;
		_isPostCombatPhase = false;
		_combatTimer = IsStageLoopActive ? MoeChess.Combat.StageRoundRules.CombatDurationSeconds : 45.0f;
		if (IsStageLoopActive)
			SetStagePhase(MoeChess.Combat.MatchRoundPhase.Combat);

		// Lock traits and origins of all players during combat
		if (!IsStageLoopActive)
			SynergyManager.LockCombatSynergies();

		if (PlayerManager.Instance != null && _currentMode == SimulationMode.PvpTest)
		{
			PlayerManager.Instance.StartActiveCombat();
		}
		else if (PlayerManager.Instance != null && _currentMode == SimulationMode.DummyTest)
		{
			foreach (var b in PlayerManager.Instance.GetAllBoards().Keys)
			{
				if (HexBattleGrid.Instance != null)
				{
					HexBattleGrid.Instance.ClearGrid(b);
				}

				var board = PlayerManager.Instance.GetBoard(b);
				if (board == null) continue;

				var allUnits = UnitBase.AllUnits;
				for (int i = 0; i < allUnits.Count; i++)
				{
					var u = allUnits[i];
					if (u != null && GodotObject.IsInstanceValid(u) && !u.Stats.IsDead && u.CurrentState == UnitState.OnField && u.BoardId == b)
					{
						u.CombatAI?.StartCombat();
						u.HealthBar3D?.UpdateBars();
					}
				}

				UnitCombatAI.DispatchInitialCombatPlanning(b);
			}
		}
		else
		{
			// Initialize HexBattleGrid with all units currently on hexes
			if (HexBattleGrid.Instance != null)
			{
				HexBattleGrid.Instance.ClearGrid();
			}

			var fieldUnits = GetAllFieldUnits();
			foreach (var unit in fieldUnits)
			{
				if (unit != null && GodotObject.IsInstanceValid(unit) && !unit.Stats.IsDead)
				{
					unit.CombatAI?.StartCombat();
					unit.HealthBar3D?.UpdateBars();
				}
			}

			UnitCombatAI.DispatchInitialCombatPlanning(1);
		}

		string modeDesc = _currentMode == SimulationMode.DummyTest ? "Dummy Test" : "PVP";
		GameChatLog.BattleStarted();
		UpdateButtonText();
	}

	public void EndCombatToPostCombatPhase()
	{
		_isCombatPhase = false;
		_isPostCombatPhase = true;
		_postCombatTimer = 5.0f; // 5 secs after combat!
		MoeChess.Combat.Determinism.CombatTickScheduler.Clear();

		// Stop AI
		Godot.Collections.Array<UnitBase> fieldUnits;
		{
			fieldUnits = GetAllFieldUnits();
		}
		{
			foreach (var u in fieldUnits)
			{
				if (u != null && GodotObject.IsInstanceValid(u))
				{
					u.CombatAI?.StopCombat();
				}
			}
		}

		VFX.FinishCombatVfx(GetTree());

		if (PlayerManager.Instance != null && _currentMode == SimulationMode.PvpTest)
		{
			PlayerManager.Instance.StartPostCombatPhase();
		}
		else if (PlayerManager.Instance != null && _currentMode == SimulationMode.DummyTest)
		{
			SynergyUI.Instance?.UpdateSynergies();
		}

		string modeDesc = _currentMode == SimulationMode.DummyTest ? "Dummy Test" : "PVP";
		GameChatLog.BattleFinished();
		UpdateButtonText();
	}

	public void FinishPostCombatPhase()
	{
		_isPostCombatPhase = false;
		_isCombatPhase = false;
		_isSimulating = false;
		SetProcess(false);
		var endedMode = _currentMode;
		_currentMode = SimulationMode.None;

		SynergyManager.UnlockCombatSynergies();

		MoeChess.Combat.Determinism.CombatTickScheduler.Clear();
		ClearAllDummyUnits();
		VFX.ClearAll(GetTree());
		CombatProjectile.ClearAll();
		PathLearningDatabase.Instance.SaveDatabaseAsync();

		if (PlayerManager.Instance != null)
		{
			if (endedMode == SimulationMode.PvpTest && !PlayerManager.Instance.IsGameOver)
			{
				PlayerManager.Instance.EndCombatRound();
				MoeChess.Network.NetworkManager.Instance?.BroadcastCombatRoundFinished(PlayerManager.Instance.CurrentRound);
			}
			else
			{
				PlayerManager.Instance.ResetAllPlayersAndBoards();
			}
		}
		else
		{
			EndSimulationCleanup();
		}

		GameChatLog.RoundComplete();
		UpdateButtonText();
	}

	public void EndSimulation()
	{
		if (IsStageLoopActive) return;
		_isPostCombatPhase = false;
		_isCombatPhase = false;
		_isSimulating = false;
		SetProcess(false);
		_currentMode = SimulationMode.None;

		SynergyManager.UnlockCombatSynergies();

		MoeChess.Combat.Determinism.CombatTickScheduler.Clear();
		ClearAllDummyUnits();
		VFX.ClearAll(GetTree());

		if (PlayerManager.Instance != null)
		{
			PlayerManager.Instance.ResetAllPlayersAndBoards();
		}
		else
		{
			EndSimulationCleanup();
		}

		MoeChess.Network.NetworkManager.Instance?.BroadcastCombatCancel();

		GameChatLog.Log("[COMBAT] Battle cancelled");
		UpdateButtonText();
	}

	public void StartPvpSimulationFromNetwork(int roundNumber, float countdown = 5.0f, bool autoDeploy = true)
	{
		FindHexFields();
		ClearAllDummyUnits();

		_isSimulating = true;
		SetProcess(true);
		_isCombatPhase = false;
		_isPostCombatPhase = false;
		_currentMode = SimulationMode.PvpTest;
		_countdownTimer = countdown;
		_combatTimer = 45.0f;
		_postCombatTimer = 5.0f;
		if (IsStageLoopActive)
			SetStagePhase(MoeChess.Combat.MatchRoundPhase.Transition, combine: false);

		if (PlayerManager.Instance != null)
		{
			PlayerManager.Instance.CurrentRound = roundNumber;
			PlayerManager.Instance.StartCombatRound(autoDeploy);
			int oppId = PlayerManager.Instance.GetOpponentIdForPlayer(PlayerManager.Instance.CurrentScoutedPlayerId);
			var opp = PlayerManager.Instance.GetPlayer(oppId);
			var cur = PlayerManager.Instance.CurrentScoutedPlayer;
			GameChatLog.PvpRound(PlayerManager.Instance.CurrentRound, cur?.Name ?? "Player", opp?.Name ?? "Enemy", countdown);
		}

		UpdateButtonText();
	}

	public void SyncCountdownFromNetwork(float timeLeft)
	{
		if (!_isSimulating || _isCombatPhase || _isPostCombatPhase) return;
		_countdownTimer = timeLeft;
		UpdateButtonText();
	}

	public void StartCombatPhaseFromNetwork(float combatTimer = 45.0f, long currentTick = 0)
	{
		if (!_isSimulating)
		{
			_isSimulating = true;
			_currentMode = SimulationMode.PvpTest;
		}
		SetProcess(true);

		_isCombatPhase = true;
		_isPostCombatPhase = false;
		_countdownTimer = 0f;
		_combatTimer = IsStageLoopActive
			? MoeChess.Combat.StageRoundRules.CombatDurationSeconds
			: combatTimer > 0f ? combatTimer : 45.0f;
		if (IsStageLoopActive)
			SetStagePhase(MoeChess.Combat.MatchRoundPhase.Combat, combine: false);
		CurrentTick = 0;
		_combatTickAccumulator = 0f;
		MoeChess.Combat.Determinism.CombatTickScheduler.ResetForNewCombat();
		AssignDeterministicNetworkInstanceIds();

		if (!IsStageLoopActive) SynergyManager.LockCombatSynergies();

		if (PlayerManager.Instance != null)
		{
			PlayerManager.Instance.StartActiveCombat();
		}
		UpdateButtonText();

		if (currentTick > 0)
		{
			long ticksToRun = Math.Min(currentTick, 1800);
			for (long t = 0; t < ticksToRun; t++)
			{
				RunDeterministicCombatTick(SimulationTickInterval);
			}
		}
	}

	public void EndCombatFromNetwork()
	{
		if (!_isSimulating) return;

		_isCombatPhase = false;
		_isPostCombatPhase = true;
		_postCombatTimer = 5.0f;

		MoeChess.Combat.Determinism.CombatTickScheduler.Clear();
		VFX.FinishCombatVfx(GetTree());
		SynergyManager.UnlockCombatSynergies();

		if (PlayerManager.Instance != null)
		{
			PlayerManager.Instance.StartPostCombatPhase();
		}
		UpdateButtonText();
	}

	public void FinishPostCombatPhaseFromNetwork(int nextRound)
	{
		_isPostCombatPhase = false;
		_isCombatPhase = false;
		_isSimulating = false;
		SetProcess(false);
		_currentMode = SimulationMode.None;

		SynergyManager.UnlockCombatSynergies();
		MoeChess.Combat.Determinism.CombatTickScheduler.Clear();
		ClearAllDummyUnits();
		VFX.ClearAll(GetTree());
		CombatProjectile.ClearAll();

		if (PlayerManager.Instance != null)
		{
			PlayerManager.Instance.CurrentRound = nextRound - 1;
			PlayerManager.Instance.EndCombatRound();
		}
		UpdateButtonText();
	}

	public void EndSimulationFromNetwork()
	{
		_isPostCombatPhase = false;
		_isCombatPhase = false;
		_isSimulating = false;
		SetProcess(false);
		_currentMode = SimulationMode.None;

		SynergyManager.UnlockCombatSynergies();
		MoeChess.Combat.Determinism.CombatTickScheduler.Clear();
		ClearAllDummyUnits();
		VFX.ClearAll(GetTree());

		if (PlayerManager.Instance != null)
		{
			PlayerManager.Instance.ResetAllPlayersAndBoards();
		}
		UpdateButtonText();
	}

	private void EndSimulationCleanup()
	{
		var endedMode = _currentMode;
		VFX.ClearAll(GetTree());
		CombatProjectile.ClearAll();
		var sceneRoot = GetTree()?.CurrentScene ?? GetParent();
		var allUnits = UnitBase.AllUnits;
		if (allUnits.Count == 0 && sceneRoot != null)
		{
			var fallbackList = new List<UnitBase>();
			UnitBase.FindUnitsInTree(sceneRoot, fallbackList);
			allUnits = fallbackList;
		}

		// 1. Process all fielded units: remove dead units, restore alive units
		foreach (var unit in allUnits)
		{
			if (unit == null || !GodotObject.IsInstanceValid(unit)) continue;
			if (unit.CurrentState != UnitState.OnField) continue;

			if (unit.Stats.IsDead || unit.Stats.health_current <= 0f)
			{
				unit.CombatAI?.StopCombat();
				HexBattleGrid.Instance?.RemoveUnit(unit);
				unit.QueueFree();
			}
			else
			{
				unit.CombatAI?.StopCombat();
				unit.Stats.health_current = unit.Stats.health_total;
				unit.Stats.mana_current = unit.Stats.mana_starting;
				unit.HealthBar3D?.UpdateBars();
				if (unit.Collider != null) unit.Collider.Disabled = false;
				unit.PlayStand();
				if (unit.IsEnemyUnit) unit.SetFacingSouth();
				else unit.SetFacingNorth();
				unit.RestingPosition = unit.GlobalPosition;
			}
		}

		// 2. Re-sync hex field occupancy for surviving units (strictly no overlapping)
		ClearHexFieldOccupants(_playerHexField);
		ClearHexFieldOccupants(_enemyHexField);
		HexBattleGrid.Instance?.ClearGrid();

		var claimedPlayerHexes = new HashSet<Vector2I>();
		var claimedEnemyHexes = new HashSet<Vector2I>();

		foreach (var unit in allUnits)
		{
			if (unit == null || !GodotObject.IsInstanceValid(unit) || unit.IsQueuedForDeletion()) continue;
			if (unit.CurrentState != UnitState.OnField || unit.Stats.IsDead || unit.Stats.health_current <= 0f) continue;

			Node field = unit.IsEnemyUnit ? _enemyHexField : _playerHexField;
			var claimed = unit.IsEnemyUnit ? claimedEnemyHexes : claimedPlayerHexes;

			if (field != null)
			{
				var hex = FindClosestFreeHex(field, unit.GlobalPosition, claimed);
				if (hex.X >= 0)
				{
					claimed.Add(hex);
					field.Call("place_unit", hex.X, hex.Y, unit);
					unit.HexCoord = hex;
					Vector3 hexWorldPos = (Vector3)field.Call("get_hex_global_position", hex.X, hex.Y);
					unit.GlobalPosition = hexWorldPos;
					unit.RestingPosition = hexWorldPos;
				}
			}
		}

		// 3. Post-battle star-up check for all players
		UnitLevelManager.CheckAndCombineAllPlayers(sceneRoot);
		SynergyUI.Instance?.UpdateSynergies();

		// 4. Calculate round damage and update player health/streaks
		if (endedMode == SimulationMode.PvpTest && PlayerManager.Instance != null)
		{
			int playerSurviving = 0;
			int enemySurviving = 0;
			foreach (var u in allUnits)
			{
				if (u != null && GodotObject.IsInstanceValid(u) && !u.IsQueuedForDeletion() && !u.Stats.IsDead && u.CurrentState == UnitState.OnField)
				{
					if (u.IsEnemyUnit) enemySurviving++;
					else playerSurviving++;
				}
			}

			if (playerSurviving > 0 && enemySurviving == 0)
			{
				int dmg = 2 + playerSurviving * 2;
				PlayerManager.Instance.ApplyRoundDamage(2, dmg);
				PlayerManager.Instance.UpdatePlayerStreak(1, won: true);
				GameChatLog.Victory(dmg, "Gwen");
			}
			else if (enemySurviving > 0 && playerSurviving == 0)
			{
				int dmg = 2 + enemySurviving * 2;
				PlayerManager.Instance.ApplyRoundDamage(1, dmg);
				PlayerManager.Instance.UpdatePlayerStreak(2, won: true);
				GameChatLog.Defeat(dmg);
			}
		}

		string modeDesc = endedMode == SimulationMode.DummyTest ? "Dummy Test" : "PVP";
		GameChatLog.Log($"[COMBAT] {modeDesc} Ended");
		UpdateButtonText();
	}

	private void TryUpdateButtonText()
	{
		int currentSec = -1;
		if (_isPostCombatPhase) currentSec = Mathf.CeilToInt(_postCombatTimer);
		else if (!_isCombatPhase) currentSec = Mathf.CeilToInt(_countdownTimer);
		else currentSec = Mathf.CeilToInt(_combatTimer);

		if (currentSec != _lastButtonSecond)
		{
			_lastButtonSecond = currentSec;
			UpdateButtonText();
		}
	}

	private void UpdateButtonText()
	{
		if (_dummyButton == null || _simulateButton == null) return;
		RefreshStageStatus();
		if (IsStageLoopActive)
		{
			_dummyButton.Text = "[DUMMY TEST]";
			_simulateButton.Text = "[PVP TEST]";
			return;
		}

		if (!_isSimulating)
		{
			_dummyButton.Text = "[DUMMY TEST]";
			_simulateButton.Text = "[PVP TEST]";
		}
		else if (_currentMode == SimulationMode.DummyTest)
		{
			if (_isPostCombatPhase)
			{
				_dummyButton.Text = $"Resetting in {Mathf.CeilToInt(_postCombatTimer)}s...";
				_simulateButton.Text = "[CANCEL]";
			}
			else if (!_isCombatPhase)
			{
				_dummyButton.Text = $"Dummy in {Mathf.CeilToInt(_countdownTimer)}s...";
				_simulateButton.Text = "[CANCEL]";
			}
			else
			{
				_dummyButton.Text = $"[STOP DUMMY] ({Mathf.CeilToInt(_combatTimer)}s)";
				_simulateButton.Text = "[STOP]";
			}
		}
		else if (_currentMode == SimulationMode.PvpTest)
		{
			if (_isPostCombatPhase)
			{
				_dummyButton.Text = "[CANCEL]";
				_simulateButton.Text = $"Resetting in {Mathf.CeilToInt(_postCombatTimer)}s...";
			}
			else if (!_isCombatPhase)
			{
				_dummyButton.Text = "[CANCEL]";
				_simulateButton.Text = $"Battle in {Mathf.CeilToInt(_countdownTimer)}s...";
			}
			else
			{
				_dummyButton.Text = "[STOP]";
				_simulateButton.Text = $"[STOP BATTLE] ({Mathf.CeilToInt(_combatTimer)}s)";
			}
		}
	}

	private Vector2I FindClosestFreeHex(Node hexField, Vector3 worldPos, HashSet<Vector2I> claimed)
	{
		if (hexField == null) return new Vector2I(-1, -1);
		Vector2I bestHex = new Vector2I(-1, -1);
		float bestDistSq = float.MaxValue;

		for (int r = 0; r < 4; r++)
		{
			for (int c = 0; c < 9; c++)
			{
				var coord = new Vector2I(r, c);
				if (claimed != null && claimed.Contains(coord)) continue;

				var occ = hexField.Call("get_unit_at_hex", r, c).AsGodotObject() as UnitBase;
				if (occ != null && GodotObject.IsInstanceValid(occ) && !occ.Stats.IsDead && !occ.IsQueuedForDeletion())
					continue;

				Vector3 hexPos = (Vector3)hexField.Call("get_hex_global_position", r, c);
				float distSq = (new Vector2(hexPos.X - worldPos.X, hexPos.Z - worldPos.Z)).LengthSquared();
				if (distSq < bestDistSq)
				{
					bestDistSq = distSq;
					bestHex = coord;
				}
			}
		}
		return bestHex;
	}

	public Godot.Collections.Array<UnitBase> GetAllFieldUnits()
	{
		var allUnits = UnitBase.AllUnits;
		if (allUnits.Count == 0)
		{
			var sceneRoot = GetTree()?.CurrentScene ?? GetParent();
			var fallbackList = new List<UnitBase>();
			UnitBase.FindUnitsInTree(sceneRoot, fallbackList);
			allUnits = fallbackList;
		}

		var fieldUnits = new Godot.Collections.Array<UnitBase>();
		foreach (var u in allUnits)
		{
			if (u != null && GodotObject.IsInstanceValid(u) && !u.Stats.IsDead && !u.IsQueuedForDeletion() && u.CurrentState == UnitState.OnField)
			{
				fieldUnits.Add(u);
			}
		}
		return fieldUnits;
	}



	private void ClearHexFieldOccupants(Node hexField)
	{
		if (hexField == null) return;
		for (int r = 0; r < 4; r++)
		{
			for (int c = 0; c < 9; c++)
			{
				hexField.Call("unplace_unit", r, c);
			}
		}
	}

}
