using System;
using System.Collections.Generic;
using System.Linq;
using Godot;
using MoeChess.Players;

public partial class PlayerManager : Node
{
	[Signal] public delegate void PlayerScoutedEventHandler(int playerId, string playerName);
	[Signal] public delegate void PlayersUpdatedEventHandler();
	[Signal] public delegate void PlayerDamagedEventHandler(int playerId, int damageTaken, int remainingHp);
	[Signal] public delegate void RoundMatchesUpdatedEventHandler(int roundNumber);
	[Signal] public delegate void CombatPhaseChangedEventHandler(string phaseName);
	[Signal] public delegate void MatchEndedEventHandler(int winnerPlayerId);
	[Signal] public delegate void PlayerInventoryUpdatedEventHandler(int playerId);
	[Signal] public delegate void PlayerShardsUpdatedEventHandler(int playerId);
	public void NotifyPlayerShardsUpdated(int playerId) => EmitSignal(SignalName.PlayerShardsUpdated, playerId);

	public static PlayerManager Instance { get; private set; }
	public bool IsGameOver { get; private set; } = false;
	public int MatchWinnerId { get; private set; } = 0;

	public static int MaxPlayers => Instance?._players.Count > 0 ? Instance._players.Count : 8;
	public int PlayerCount => _players.Count;
	public int LocalPlayerId { get; set; } = 1;
	public int CurrentScoutedPlayerId { get; private set; } = 1;
	public bool IsScoutingOtherPlayer => CurrentScoutedPlayerId != LocalPlayerId;

	// Overworld Layout: 3x3 layout with center empty (matching user img1)
	public static readonly float SpacingX = 180.0f;
	public static readonly float SpacingZ = 180.0f;

	// Round & Matchmaking State
	public int CurrentRound { get; set; } = 1;
	public List<CombatMatch> CurrentMatches { get; set; } = new();
	public bool IsInCombatRound { get; set; } = false;
	public bool IsCombatActive { get; set; } = false;
	public bool IsPostCombatPhase { get; set; } = false;
	public float CombatCountdownTimer { get; set; } = 0f;
	public float PostCombatTimer { get; set; } = 0f;
	public bool AreEnemiesDecided { get; set; } = false;

	// Blocks SyncPlayerDataFromBoard while applying remote board updates.
	public bool SuppressBoardDataSync { get; set; } = false;

	private readonly Dictionary<int, PlayerData> _players = new();
	private readonly Dictionary<int, PlayerBoard> _boards = new();
	private readonly Dictionary<(int owner, Vector2I home), VisitorTransfer> _visitorTransfers = new();
	private readonly record struct VisitorTransfer(UnitBase Unit, PlayerBoard Host, PlayerBoard Home, string Name, int Star);

	internal void RecordVisitorTransfer(UnitBase unit, PlayerBoard home, PlayerBoard host, int owner, Vector2I coord)
	{
		if (CombatSimulationController.Instance?.IsStageLoopActive == true || unit.IsSummonedUnit
			|| unit.IsEnemyUnit || unit.OwningPlayerNumber != owner || unit.CurrentState != UnitState.OnField || unit.BenchSlotIndex >= 0
			|| coord.X < 0 || coord.X >= 4 || coord.Y < 0 || coord.Y >= 9 || home.PlayerHexField == null
			|| unit.GetParent() != home.UnitsContainer || unit.Stats == null
			|| home.PlayerHexField.Call("get_unit_at_hex", coord.X, coord.Y).AsGodotObject() != unit) return;
		var match = CurrentMatches.FirstOrDefault(m => m.HostPlayerId == host.BoardId && m.VisitorPlayerId == owner && !m.IsGhostMatch);
		if (match == null) return;
		_visitorTransfers.TryAdd((owner, coord), new VisitorTransfer(unit, host, home, unit.UnitName, unit.Stats.star_lv));
	}
	private bool _coalescePlayerDataChanges;
	private bool _playersUpdatedPending;
	private readonly HashSet<int> _pendingPlayerDataChanged = new();
	private Vector2 _savedAvatarScreenOffset = new Vector2(-12.0f, 8.5f);
	private Vector3 _savedAvatarLocalOffset = new Vector3(-12.0f, 0f, 8.5f);

	// Board Scene References
	private Node _playerHexField;
	private Node _enemyHexField;
	private Node _playerBench;
	private Node _enemyBench;
	private Node3D _boardFloor;
	private Node3D _boundaryWalls;
	private int _avatarCurrentBoardId = -1;
	private Node3D _playerAvatar; // Local player avatar (Paimon / Player 1 / Gwen / etc.)
	private string _currentAvatarScenePath = "";
	private Node3D _staticPlayer2; // Legacy Player2 in arena.tscn

	// Ground Positions for Player Models (local to board)
	public static readonly Vector3 HostModelPosition = new Vector3(-12.0f, 0f, 8.5f); // Bottom-left of board
	public static readonly Vector3 VisitorModelPosition = new Vector3(12.0f, 0f, -8.5f); // Top-right (enemy side)

	public PlayerData CurrentScoutedPlayer => GetPlayer(CurrentScoutedPlayerId);
	public PlayerData LocalPlayer => GetPlayer(LocalPlayerId);
	public Node3D LocalPlayerAvatar => _playerAvatar;
	public AnimationPlayer LocalPlayerAnimPlayer { get; private set; }

	public Node ActivePlayerHexField => GetBoard(CurrentScoutedPlayerId)?.PlayerHexField ?? _playerHexField;
	public Node ActiveEnemyHexField => GetBoard(CurrentScoutedPlayerId)?.EnemyHexField ?? _enemyHexField;

	public static Vector3 GetBoardCenter(int playerId)
	{
		// 3x3 board ring (empty center): P1-P3 top, P4/P5 mid, P6-P8 bottom
		return playerId switch
		{
			1 => new Vector3(-SpacingX, 0f, -SpacingZ), // Top-Left (P1 - You)
			2 => new Vector3(0f, 0f, -SpacingZ),        // Top-Center (P2)
			3 => new Vector3(SpacingX, 0f, -SpacingZ),  // Top-Right (P3)
			4 => new Vector3(-SpacingX, 0f, 0f),        // Mid-Left (P4)
			5 => new Vector3(SpacingX, 0f, 0f),         // Mid-Right (P5)
			6 => new Vector3(-SpacingX, 0f, SpacingZ),  // Bottom-Left (P6)
			7 => new Vector3(0f, 0f, SpacingZ),         // Bottom-Center (P7)
			8 => new Vector3(SpacingX, 0f, SpacingZ),   // Bottom-Right (P8)
			_ => new Vector3((((playerId - 1) % 5) - 2) * SpacingX, 0f, (((playerId - 1) / 5) - 1) * SpacingZ)
		};
	}

	public override void _EnterTree()
	{
		base._EnterTree();
		Instance = this;
		InitializePlayers();
		AddChild(new ItemAnvilService());
		AddChild(new MoeChess.Shards.ShardService { Name = "ShardService" });
		GenerateRoundMatches(CurrentRound);
	}



	public override void _Ready()
	{
		base._Ready();
		FindBoardReferences();

		if (_staticPlayer2 != null && GodotObject.IsInstanceValid(_staticPlayer2))
		{
			_staticPlayer2.Visible = false;
			_staticPlayer2.ProcessMode = ProcessModeEnum.Disabled;
		}

		CheckCommandLinePlayer();
		InitializePhysicalBoards();
		AddChild(new NeutralItemLoot { Name = "NeutralItemLoot" });
		AddChild(new ItemInventoryUI { Name = "ItemInventoryUI" });
		AddChild(new MoeChess.Shards.ShardUI { Name = "ShardUI" });
		CombatDebugPathDrawer.EnsureInstance(this);

		if (MoeChess.Network.NetworkManager.Instance == null)
		{
			var netMgr = new MoeChess.Network.NetworkManager { Name = "NetworkManager" };
			AddChild(netMgr);
		}
	}

	public override void _ExitTree()
	{
		_visitorTransfers.Clear();
		if (Instance == this) Instance = null;
		base._ExitTree();
	}

	// Marks disconnected player AFK; existing units keep fighting.
	public void HandlePlayerDisconnected(int playerId)
	{
		var p = GetPlayer(playerId);
		if (p == null || p.State == PlayerLifecycleState.Eliminated) return;

		p.IsDisconnected = true;
		p.IsAfk = true;
		p.IsHuman = false;

		EmitPlayersUpdated();
		MoeChess.Network.NetworkManager.Instance?.BroadcastPlayerStats(playerId, force: true);
	}

	// Marks a new or returning peer as a human player.
	public void HandleHumanPlayerConnected(int playerId)
	{
		var p = GetPlayer(playerId);
		if (p == null) return;

		p.IsDisconnected = false;
		p.IsAfk = false;
		p.IsHuman = true;

		EmitPlayersUpdated();
		MoeChess.Network.NetworkManager.Instance?.BroadcastPlayerStats(playerId, force: true);
	}

	private void FindBoardReferences()
	{
		var root = GetTree()?.CurrentScene ?? GetParent();
		if (root == null) return;

		_playerHexField = root.FindChild("PlayerHexField", true, false);
		_enemyHexField = root.FindChild("EnemyHexField", true, false);
		_playerBench = root.FindChild("PlayerBench", true, false);
		_enemyBench = root.FindChild("EnemyBench", true, false);
		_boardFloor = root.FindChild("BoardFloor", true, false) as Node3D;
		_boundaryWalls = root.FindChild("BoundaryWalls", true, false) as Node3D;
		_playerAvatar = root.FindChild("Player", true, false) as Node3D;
		if (_playerAvatar != null && GodotObject.IsInstanceValid(_playerAvatar))
		{
			_currentAvatarScenePath = "res://scenes/player_paimon.tscn";
			LocalPlayerAnimPlayer = _playerAvatar.FindChild("AnimationPlayer", true, false) as AnimationPlayer;
			if (_playerAvatar is CollisionObject3D avatarCol)
			{
				avatarCol.CollisionLayer = 1;
				avatarCol.CollisionMask = 129; // Layer 1 (BoardFloor) | Layer 8 (board obstacles & walkable elevation)
			}
			ShadowLightingManager.ApplyToAvatar(_playerAvatar, true);
		}
		_staticPlayer2 = root.FindChild("Player2", true, false) as Node3D;
	}

	private void CheckCommandLinePlayer()
	{
		string[] args = OS.GetCmdlineUserArgs();
		if (args == null || args.Length == 0) args = OS.GetCmdlineArgs();
		if (args != null)
		{
			foreach (var arg in args)
			{
				if (arg.StartsWith("--player=", StringComparison.OrdinalIgnoreCase) && int.TryParse(arg.Substring("--player=".Length), out int p))
				{
					if (_players.ContainsKey(p) || p >= 1)
					{
						LocalPlayerId = p;
						CurrentScoutedPlayerId = p;
						foreach (var kvp in _players) kvp.Value.IsHuman = (kvp.Key == p);
					}
					break;
				}
				else if (arg.StartsWith("-player=", StringComparison.OrdinalIgnoreCase) && int.TryParse(arg.Substring("-player=".Length), out int p2))
				{
					if (_players.ContainsKey(p2) || p2 >= 1)
					{
						LocalPlayerId = p2;
						CurrentScoutedPlayerId = p2;
						foreach (var kvp in _players) kvp.Value.IsHuman = (kvp.Key == p2);
					}
					break;
				}
			}
		}
	}

	public void EnsureLocalPlayerAvatar(int playerId)
	{
		var p = GetPlayer(playerId);
		string targetScenePath = MoeChess.Common.ResourceCache.IsResourcePath(p?.AvatarScenePath)
			? p.AvatarScenePath
			: "res://scenes/player_paimon.tscn";

		if (targetScenePath.Contains("units/") || targetScenePath.Contains("unit_"))
		{
			targetScenePath = "res://scenes/player_paimon.tscn";
		}

		if (_currentAvatarScenePath == targetScenePath && _playerAvatar != null && GodotObject.IsInstanceValid(_playerAvatar))
		{
			_playerAvatar.Set("controllable", true);
			_playerAvatar.Set("player_number", playerId);
			_playerAvatar.Set("model_rotation_degrees", p?.AvatarRotation ?? Vector3.Zero);
			return;
		}

		var packed = MoeChess.Common.ResourceCache.GetScene(targetScenePath);
		if (packed == null)
		{
			GD.PrintErr($"[PlayerManager] Failed to load avatar scene: {targetScenePath}");
			return;
		}

		Node parent = null;
		Vector3 targetPos = GetBoardCenter(playerId) + HostModelPosition;
		Vector3 targetRot = Vector3.Zero;

		if (_playerAvatar != null && GodotObject.IsInstanceValid(_playerAvatar))
		{
			parent = _playerAvatar.GetParent();
			targetPos = _playerAvatar.IsInsideTree() ? _playerAvatar.GlobalPosition : _playerAvatar.Position;
			targetRot = _playerAvatar.Rotation;

			_playerAvatar.QueueFree();
			_playerAvatar = null;
		}

		if (parent == null)
		{
			parent = GetTree()?.CurrentScene ?? GetParent();
		}

		var newAvatar = packed.Instantiate<Node3D>();
		if (newAvatar != null)
		{
			newAvatar.Name = "Player";
			newAvatar.Position = targetPos;
			newAvatar.Rotation = targetRot;
			newAvatar.Set("controllable", true);
			newAvatar.Set("player_number", playerId);

			var avatarDef = PlayerAvatarRegistry.GetByScene(targetScenePath);
			if (avatarDef != null)
			{
				PlayerAvatarRegistry.ApplyToAvatar(newAvatar, avatarDef);
			}

			if (p != null && p.ModelScale > 0.001f) newAvatar.Set("model_scale", p.ModelScale);
			newAvatar.Set("model_rotation_degrees", p?.AvatarRotation ?? Vector3.Zero);

			if (newAvatar is CollisionObject3D co)
			{
				co.CollisionLayer = 1;
				co.CollisionMask = 129; // Layer 1 (BoardFloor) | Layer 8 (board obstacles & walkable elevation)
			}

			newAvatar.Set("target_position", targetPos);
			newAvatar.Set("velocity", Vector3.Zero);
			newAvatar.Set("is_moving", false);

			parent?.CallDeferred(Node.MethodName.AddChild, newAvatar);
			ShadowLightingManager.ApplyToAvatar(newAvatar, GetActiveBoardForScouting(playerId) == PovRenderOptimizer.ResolveCurrentViewedBoardId());

			_playerAvatar = newAvatar;
			_currentAvatarScenePath = targetScenePath;
			LocalPlayerAnimPlayer = newAvatar.FindChild("AnimationPlayer", true, false) as AnimationPlayer;
			GD.Print($"[PlayerManager] Swapped local avatar for Player {playerId} ({p?.Name}) to {targetScenePath}");
		}
	}

	// Apply avatar model scale for local player at runtime
	public void SetLocalAvatarScale(float scale)
	{
		if (LocalPlayer != null) LocalPlayer.ModelScale = scale;
		if (_playerAvatar != null && GodotObject.IsInstanceValid(_playerAvatar))
			_playerAvatar.Set("model_scale", scale);
	}

	public void InitializePlayers()
	{
		foreach (var p in _players.Values) p.Changed -= OnPlayerDataChanged;
		_players.Clear();
		var defaults = PlayerData.CreateDefaultRoster();
		foreach (var p in defaults)
		{
			ItemInventory.SeedStarterItems(p);
			ItemAnvilDefinition.Seed(p);
			RegisterPlayer(p);
		}
	}

	// Register player dynamically with reactive listener
	public void RegisterPlayer(PlayerData player)
	{
		if (player == null) return;
		if (_players.TryGetValue(player.Id, out var existing)) existing.Changed -= OnPlayerDataChanged;
		_players[player.Id] = player;
		player.Changed += OnPlayerDataChanged;
		EmitPlayersUpdated();
	}

	// Unregister player dynamically
	public void UnregisterPlayer(int playerId)
	{
		if (_players.TryGetValue(playerId, out var p))
		{
			p.Changed -= OnPlayerDataChanged;
			_players.Remove(playerId);
		}
		if (_boards.TryGetValue(playerId, out var board))
		{
			board.QueueFree();
			_boards.Remove(playerId);
		}
		EmitPlayersUpdated();
	}

	// Auto-update visual avatars, boards, and UI when player data properties mutate
	private void OnPlayerDataChanged(PlayerData player, string prop)
	{
		if (player == null) return;
		if (prop == nameof(PlayerData.AvatarRotation))
		{
			if (player.Id == LocalPlayerId && _playerAvatar != null && GodotObject.IsInstanceValid(_playerAvatar))
				_playerAvatar.Set("model_rotation_degrees", player.AvatarRotation);
			if (_boards.TryGetValue(player.Id, out var homeBoard))
				homeBoard.ApplyModelRotation(player.AvatarRotation, isVisitor: false);
			if (IsInCombatRound)
			{
				foreach (var match in CurrentMatches)
				{
					if (match.VisitorPlayerId == player.Id && _boards.TryGetValue(match.HostPlayerId, out var visitedBoard))
						visitedBoard.ApplyModelRotation(player.AvatarRotation, isVisitor: true);
				}
			}
		}
		if (_coalescePlayerDataChanges)
		{
			_pendingPlayerDataChanged.Add(player.Id);
			return;
		}
		if (prop == nameof(PlayerData.ItemInventory))
		{
			EmitSignal(SignalName.PlayerInventoryUpdated, player.Id);
			return;
		}
		if (prop == nameof(PlayerData.AvatarScenePath))
		{
			if (player.Id == LocalPlayerId) EnsureLocalPlayerAvatar(player.Id);
			if (_boards.TryGetValue(player.Id, out var b))
				b.UpdateModels(IsInCombatRound, player, GetVisitorForBoard(player.Id), _playerAvatar);
		}
		else if (prop == nameof(PlayerData.BoardScenePath))
		{
			ApplyBoardSceneChange(player);
		}
		else if (prop == nameof(PlayerData.ModelScale))
		{
			if (player.Id == LocalPlayerId && _playerAvatar != null && GodotObject.IsInstanceValid(_playerAvatar))
				_playerAvatar.Set("model_scale", player.ModelScale);
			if (_boards.TryGetValue(player.Id, out var b) && b.HostModelNode != null && GodotObject.IsInstanceValid(b.HostModelNode))
				b.HostModelNode.Set("model_scale", player.ModelScale);
		}
		if (prop == nameof(PlayerData.Health) && player.Health <= 0 && player.State != PlayerLifecycleState.Eliminated)
		{
			player.State = PlayerLifecycleState.Eliminated;
		}
		if (_boards.TryGetValue(player.Id, out var board)) board.UpdateBoardLabel(player);
		if (prop == nameof(PlayerData.Gold))
		{
			RefreshGoldInterestForPlayer(player.Id);
		}
		EmitPlayersUpdated();
	}

	private void RefreshGoldInterestForPlayer(int playerId)
	{
		if (_boards.TryGetValue(playerId, out var ownBoard))
		{
			var host = GetPlayer(playerId);
			var visitor = IsInCombatRound ? GetVisitorForBoard(playerId) : null;
			ownBoard.UpdateGoldInterest(host, visitor);
		}
		if (IsInCombatRound)
		{
			// Update any host board where this player is visiting (including ghost matches)
			for (int i = 0; i < CurrentMatches.Count; i++)
			{
				var match = CurrentMatches[i];
				if (match.VisitorPlayerId == playerId && _boards.TryGetValue(match.HostPlayerId, out var hostBoard))
				{
					hostBoard.UpdateGoldInterest(GetPlayer(match.HostPlayerId), GetPlayer(match.VisitorPlayerId));
				}
			}
		}
	}

	public void RefreshAllBoardGoldInterest()
	{
		foreach (var kvp in _boards)
		{
			var host = GetPlayer(kvp.Key);
			var visitor = IsInCombatRound ? GetVisitorForBoard(kvp.Key) : null;
			kvp.Value.UpdateGoldInterest(host, visitor);
		}
	}

	public void EmitPlayersUpdated()
	{
		if (_coalescePlayerDataChanges)
		{
			_playersUpdatedPending = true;
			return;
		}
		if (_playersUpdatedPending) return;
		_playersUpdatedPending = true;
		Callable.From(FlushDeferredPlayersUpdated).CallDeferred();
	}

	private void FlushDeferredPlayersUpdated()
	{
		if (!_playersUpdatedPending) return;
		_playersUpdatedPending = false;
		if (GodotObject.IsInstanceValid(this))
		{
			EmitSignal(SignalName.PlayersUpdated);
		}
	}

	private void FlushPlayerDataChanges()
	{
		if (_pendingPlayerDataChanged.Count > 0)
		{
			foreach (var id in _pendingPlayerDataChanged)
			{
				var p = GetPlayer(id);
				if (p == null) continue;
				if (_boards.TryGetValue(id, out var board)) board.UpdateBoardLabel(p);
				RefreshGoldInterestForPlayer(id);
			}
			_pendingPlayerDataChanged.Clear();
			_playersUpdatedPending = true;
		}
		if (_playersUpdatedPending)
		{
			_playersUpdatedPending = false;
			EmitSignal(SignalName.PlayersUpdated);
		}
	}

	public PlayerData GetVisitorForBoard(int hostBoardId)
	{
		var match = CurrentMatches.FirstOrDefault(m => m.HostPlayerId == hostBoardId);
		return match != null ? GetPlayer(match.VisitorPlayerId) : null;
	}

	public void InitializePhysicalBoards()
	{
		var sceneRoot = GetTree()?.CurrentScene ?? GetParent();
		if (sceneRoot == null) return;

		var boardsContainer = sceneRoot.FindChild("BoardsContainer", true, false) as Node3D;
		if (boardsContainer == null)
		{
			boardsContainer = new Node3D { Name = "BoardsContainer" };
			sceneRoot.AddChild(boardsContainer);
		}
		else
		{
			foreach (Node child in boardsContainer.GetChildren())
			{
				boardsContainer.RemoveChild(child);
				child.QueueFree();
			}
		}

		_boards.Clear();

		// Remove legacy single-board arena nodes at center
		if (_boardFloor != null && GodotObject.IsInstanceValid(_boardFloor))
		{
			_boardFloor.ProcessMode = ProcessModeEnum.Disabled;
			_boardFloor.Visible = false;
			foreach (var col in _boardFloor.FindChildren("*", "CollisionShape3D", recursive: true, owned: false))
				if (col is CollisionShape3D cs) cs.Disabled = true;
			_boardFloor.QueueFree();
			_boardFloor = null;
		}
		if (_boundaryWalls != null && GodotObject.IsInstanceValid(_boundaryWalls))
		{
			_boundaryWalls.ProcessMode = ProcessModeEnum.Disabled;
			_boundaryWalls.Visible = false;
			foreach (var col in _boundaryWalls.FindChildren("*", "CollisionShape3D", recursive: true, owned: false))
				if (col is CollisionShape3D cs) cs.Disabled = true;
			_boundaryWalls.QueueFree();
			_boundaryWalls = null;
		}
		if (_playerHexField is Node phNode && GodotObject.IsInstanceValid(phNode))
		{
			phNode.ProcessMode = ProcessModeEnum.Disabled;
			if (phNode is Node3D ph3d) ph3d.Visible = false;
		}
		if (_enemyHexField is Node ehNode && GodotObject.IsInstanceValid(ehNode))
		{
			ehNode.ProcessMode = ProcessModeEnum.Disabled;
			if (ehNode is Node3D eh3d) eh3d.Visible = false;
		}
		if (_playerBench is Node pbNode && GodotObject.IsInstanceValid(pbNode))
		{
			pbNode.ProcessMode = ProcessModeEnum.Disabled;
			if (pbNode is Node3D pb3d) pb3d.Visible = false;
		}
		if (_enemyBench is Node ebNode && GodotObject.IsInstanceValid(ebNode))
		{
			ebNode.ProcessMode = ProcessModeEnum.Disabled;
			if (ebNode is Node3D eb3d) eb3d.Visible = false;
		}

		// Create physical boards in the overworld dynamically for all players
		foreach (var p in _players.Values)
		{
			Vector3 center = GetBoardCenter(p.Id);
			var board = PlayerBoard.Create(p.Id, p.Id, center, p.BoardScenePath);
			boardsContainer.AddChild(board);
			_boards[p.Id] = board;
		}

		// Reassign convenience references to local player's board
		int localBoardId = LocalPlayerId;
		if (_boards.TryGetValue(localBoardId, out var bLocal))
		{
			_playerHexField = bLocal.PlayerHexField;
			_enemyHexField = bLocal.EnemyHexField;
			_playerBench = bLocal.PlayerBench;
			_enemyBench = bLocal.EnemyBench;
			_boardFloor = bLocal.BoardFloor;
			_boundaryWalls = bLocal.BoundaryWalls;

			if (UnitDragController.Instance != null)
			{
				UnitDragController.Instance.SetBoardReferences(bLocal.PlayerBench, bLocal.PlayerHexField, bLocal.EnemyHexField);
			}
		}

		// Ensure local player avatar matches LocalPlayerId before updating board models
		EnsureLocalPlayerAvatar(LocalPlayerId);

		// 3. Deploy home units on all boards
		foreach (var kvp in _boards)
		{
			var p = GetPlayer(kvp.Key);
			if (p != null)
			{
				kvp.Value.DeployHomeUnits(p);
				kvp.Value.UpdateModels(false, p, null, _playerAvatar);
				kvp.Value.UpdateGoldInterest(p, null);
			}
		}

		// Position local player avatar at local board
		Vector3 bCenter = GetBoardCenter(LocalPlayerId);
		if (_playerAvatar != null && GodotObject.IsInstanceValid(_playerAvatar))
		{
			if (_playerAvatar.IsInsideTree()) _playerAvatar.GlobalPosition = bCenter + HostModelPosition;
			else _playerAvatar.Position = bCenter + HostModelPosition;
			if (_playerAvatar.HasMethod("stop_movement")) _playerAvatar.Call("stop_movement");
			_playerAvatar.Set("target_position", bCenter + HostModelPosition);
			_avatarCurrentBoardId = LocalPlayerId;
		}

		// Focus camera immediately on local board
		FocusCameraOnBoard(LocalPlayerId, 0f, immediate: true);
		CurrentScoutedPlayerId = LocalPlayerId;
		UpdateBoardVisibility();
		SynergyUI.Instance?.UpdateSynergies();
		TakeAllBoardSnapshots();
		EmitPlayersUpdated();
	}

	public void SetLocalPlayer(int playerId)
	{
		if (!_players.ContainsKey(playerId)) return;
		LocalPlayerId = playerId;

		// 1. Update IsHuman flags
		foreach (var kvp in _players)
		{
			kvp.Value.IsHuman = (kvp.Key == playerId);
		}

		// 2. Re-point board convenience references to the local player's board
		if (_boards.TryGetValue(playerId, out var localBoard))
		{
			_playerHexField = localBoard.PlayerHexField;
			_enemyHexField = localBoard.EnemyHexField;
			_playerBench = localBoard.PlayerBench;
			_enemyBench = localBoard.EnemyBench;
			_boardFloor = localBoard.BoardFloor;
			_boundaryWalls = localBoard.BoundaryWalls;

			if (UnitDragController.Instance != null)
			{
				UnitDragController.Instance.SetBoardReferences(
					localBoard.PlayerBench,
					localBoard.PlayerHexField,
					localBoard.EnemyHexField
				);
			}
		}

		// 3. Ensure local player avatar matches the assigned player's avatar
		EnsureLocalPlayerAvatar(playerId);

		// Move local player avatar to local board
		Vector3 localCenter = GetBoardCenter(playerId);
		if (_playerAvatar != null && GodotObject.IsInstanceValid(_playerAvatar) && _playerAvatar.IsInsideTree())
		{
			_playerAvatar.GlobalPosition = localCenter + HostModelPosition;
			if (_playerAvatar.HasMethod("stop_movement")) _playerAvatar.Call("stop_movement");
			_playerAvatar.Set("target_position", localCenter + HostModelPosition);
			_avatarCurrentBoardId = LocalPlayerId;
		}

		// 4. Update models on all boards
		foreach (var kvp in _boards)
		{
			var p = GetPlayer(kvp.Key);
			if (p != null)
			{
				kvp.Value.UpdateModels(IsInCombatRound, p, null, _playerAvatar);
			}
		}

		// 5. Focus camera and scout local board
		ScoutPlayer(playerId, immediate: true);
		SynergyUI.Instance?.UpdateSynergies();

		foreach (var u in UnitBase.AllUnits)
		{
			if (u != null && GodotObject.IsInstanceValid(u) && u.HealthBar3D != null)
			{
				u.HealthBar3D.UpdateBars();
			}
		}

		EmitPlayersUpdated();
	}

	public PlayerBoard GetBoard(int boardId)
	{
		return _boards.TryGetValue(boardId, out var b) ? b : null;
	}

	public IReadOnlyDictionary<int, PlayerBoard> GetAllBoards() => _boards;

	public PlayerData GetPlayer(int id)
	{
		return _players.TryGetValue(id, out var p) ? p : null;
	}

	public int GetPlayerGold(int playerId) => GetPlayer(playerId)?.Gold ?? 0;
	public int GetPlayerGoldInterest(int playerId) => GetPlayer(playerId)?.GoldInterest ?? 0;

	public void SetPlayerGold(int playerId, int gold)
	{
		var p = GetPlayer(playerId);
		if (p != null) p.Gold = Mathf.Max(0, gold);
	}

	public string GetPlayerBoardScenePath(int playerId) => GetPlayer(playerId)?.BoardScenePath ?? "";

	public bool SetPlayerBoard(int playerId, string boardScenePath)
	{
		var p = GetPlayer(playerId);
		if (p == null) return false;
		string normalized = (boardScenePath ?? "").Trim();
		if (string.Equals(p.BoardScenePath ?? "", normalized, StringComparison.OrdinalIgnoreCase))
			return true;
		p.BoardScenePath = normalized;
		return true;
	}

	private void ApplyBoardSceneChange(PlayerData player)
	{
		if (player == null || !_boards.TryGetValue(player.Id, out var board)) return;
		if (!board.ApplyBoardScene(player.BoardScenePath)) return;

		if (player.Id == LocalPlayerId)
		{
			_boardFloor = board.BoardFloor;
			_boundaryWalls = board.BoundaryWalls;
		}

		var visitor = IsInCombatRound ? GetVisitorForBoard(player.Id) : null;
		board.UpdateGoldInterest(player, visitor);

		// Clamp local avatar within bounds after swapping boards
		int activeBoardId = GetActiveBoardForScouting(CurrentScoutedPlayerId);
		if (activeBoardId == player.Id && _playerAvatar != null && GodotObject.IsInstanceValid(_playerAvatar) && _playerAvatar.IsInsideTree())
		{
			Vector3 center = GetBoardCenter(player.Id);
			Vector3 rel = _playerAvatar.GlobalPosition - center;
			float cx = Mathf.Clamp(rel.X, board.WalkBoundsMin.X, board.WalkBoundsMax.X);
			float cz = Mathf.Clamp(rel.Z, board.WalkBoundsMin.Y, board.WalkBoundsMax.Y);
			bool movedOutOfElevation = Mathf.Abs(cx - rel.X) > 0.05f || Mathf.Abs(cz - rel.Z) > 0.05f || rel.Y > 0.05f;
			if (movedOutOfElevation)
			{
				Vector3 safePos = new Vector3(center.X + cx, 0.05f, center.Z + cz);
				_playerAvatar.GlobalPosition = safePos;
				_playerAvatar.Set("target_position", safePos);
				if (_playerAvatar.HasMethod("stop_movement")) _playerAvatar.Call("stop_movement");
			}
		}

		if (activeBoardId == player.Id)
		{
			ApplyCameraZoomLimitsForBoard(player.Id, immediate: false);
			UpdateBoardVisibility();
		}

		var shadowMode = MoeChess.Settings.SettingsManager.Instance?.Current?.ShadowMode
			?? MoeChess.Settings.ShadowModeSetting.Dynamic;
		ShadowLightingManager.ApplyToSceneTree(GetTree(), shadowMode);
	}

	private void ApplyCameraZoomLimitsForBoard(int boardId, bool immediate)
	{
		var root = GetTree()?.CurrentScene ?? GetParent();
		var cam = root?.GetNodeOrNull<Camera3D>("Camera3D") ?? root?.FindChild("Camera3D", true, false) as Camera3D;
		if (cam == null) return;

		var board = GetBoard(boardId);
		float defaultZoom = board?.DefaultZoomDistance ?? PlayerBoard.DefaultCameraZoomDistance;
		float maxZoom = board?.MaxZoomDistance ?? PlayerBoard.DefaultCameraZoomDistance;
		if (cam.HasMethod("set_board_zoom_limits"))
		{
			cam.Call("set_board_zoom_limits", defaultZoom, maxZoom, immediate);
		}
		else
		{
			cam.Set("default_zoom_distance", defaultZoom);
			cam.Set("max_zoom_distance", maxZoom);
		}
	}

	public List<PlayerData> GetAllPlayers()
	{
		return _players.Values.OrderBy(p => p.Id).ToList();
	}

	public List<PlayerData> GetRankedPlayers()
	{
		return _players.Values
			.OrderByDescending(p => p.IsAlive)
			.ThenByDescending(p => p.Health)
			.ThenByDescending(p => p.Streak)
			.ThenBy(p => p.Id)
			.ToList();
	}

	private readonly Dictionary<int, CombatMatch> _matchByPlayerFast = new();

	public void RebuildMatchFastLookup()
	{
		_matchByPlayerFast.Clear();
		foreach (var m in CurrentMatches)
		{
			_matchByPlayerFast[m.HostPlayerId] = m;
			if (!m.IsGhostMatch) _matchByPlayerFast[m.VisitorPlayerId] = m;
		}
	}

	// Round Matchmaking & Alternating Visiting System
	public void GenerateRoundMatches(int round)
	{
		_visitorTransfers.Clear();
		CurrentMatches.Clear();
		_matchByPlayerFast.Clear();

		bool isOddRound = (round % 2 != 0);

		// 1. Get all alive players
		var alive = _players.Values
			.Where(p => p.IsAlive)
			.OrderBy(p => p.Id)
			.Select(p => p.Id)
			.ToList();

		if (alive.Count < 2)
		{
			if (alive.Count == 1)
			{
				int winnerId = alive[0];
				var soloMatch = new CombatMatch
				{
					MatchId = 1,
					HostPlayerId = winnerId,
					VisitorPlayerId = winnerId,
					IsFinished = true
				};
				CurrentMatches.Add(soloMatch);
				_matchByPlayerFast[winnerId] = soloMatch;
			}
			EmitSignal(SignalName.RoundMatchesUpdated, round);
			EmitPlayersUpdated();
			CheckGameOver();
			return;
		}

		var stage = CombatSimulationController.Instance;
		if (stage?.IsStageLoopActive == true && !stage.StageRound.IncludesPvp)
		{
			if (stage.StageRound.NeutralEnemyCount > 0) GenerateStageNeutralMatches(alive);
		}
		else if (alive.Count % 2 == 0)
		{
			// Even number of alive players: rotate list based on round for varied matchups
			int shift = (round - 1) % alive.Count;
			var rotated = new List<int>(alive);
			for (int s = 0; s < shift; s++)
			{
				int first = rotated[0];
				rotated.RemoveAt(0);
				rotated.Add(first);
			}

			for (int i = 0; i < rotated.Count; i += 2)
			{
				int pA = rotated[i];
				int pB = rotated[i + 1];
				int host = isOddRound ? pA : pB;
				int visitor = isOddRound ? pB : pA;

				var match = new CombatMatch
				{
					MatchId = (i / 2) + 1,
					HostPlayerId = host,
					VisitorPlayerId = visitor
				};
				CurrentMatches.Add(match);
				_matchByPlayerFast[host] = match;
				_matchByPlayerFast[visitor] = match;
			}
		}
		else
		{
			// Odd number of alive players:
			int shift = (round - 1) % alive.Count;
			var rotated = new List<int>(alive);
			for (int s = 0; s < shift; s++)
			{
				int first = rotated[0];
				rotated.RemoveAt(0);
				rotated.Add(first);
			}

			int matchIndex = 1;
			for (int i = 0; i < rotated.Count - 1; i += 2)
			{
				int pA = rotated[i];
				int pB = rotated[i + 1];
				int host = isOddRound ? pA : pB;
				int visitor = isOddRound ? pB : pA;

				var match = new CombatMatch
				{
					MatchId = matchIndex++,
					HostPlayerId = host,
					VisitorPlayerId = visitor
				};
				CurrentMatches.Add(match);
				_matchByPlayerFast[host] = match;
				_matchByPlayerFast[visitor] = match;
			}

			// Odd player hosts a match against a ghost copy of another alive player
			int oddHost = rotated[rotated.Count - 1];
			int ghostVisitor = rotated[0];

			var ghostMatch = new CombatMatch
			{
				MatchId = matchIndex,
				HostPlayerId = oddHost,
				VisitorPlayerId = ghostVisitor,
				IsGhostMatch = true
			};
			CurrentMatches.Add(ghostMatch);
			_matchByPlayerFast[oddHost] = ghostMatch;
		}

		MoeChess.Network.NetworkManager.Instance?.InvalidatePlayerStatsCache();
		MoeChess.Network.NetworkManager.Instance?.MarkAllPlayerBoardsDirty();

		EmitSignal(SignalName.RoundMatchesUpdated, round);
		EmitPlayersUpdated();
	}

	public CombatMatch GetMatchForPlayer(int playerId)
	{
		if (OptimizationConfig.Enabled && _matchByPlayerFast.TryGetValue(playerId, out var match))
			return match;
		return CurrentMatches.FirstOrDefault(m => m.HasPlayer(playerId));
	}

	public int GetOpponentIdForPlayer(int playerId)
	{
		var match = GetMatchForPlayer(playerId);
		if (match != null) return match.GetOpponent(playerId);
		return playerId % 2 == 1 ? playerId + 1 : playerId - 1;
	}

	public bool IsPlayerVisitorInMatch(int playerId)
	{
		var match = GetMatchForPlayer(playerId);
		return match != null && match.IsVisitor(playerId);
	}

	// Combat Lifecycle Methods (5s Countdown, Concurrent Combat, 10s Post-Combat)
	public void SyncPlayerDataFromBoard(int playerId, bool syncField = true)
	{
		if (SuppressBoardDataSync) return;
		var p = GetPlayer(playerId);
		var b = GetBoard(playerId);
		if (p == null || b == null) return;

		// 1. Sync field units ONLY outside active combat, post-combat, or visiting
		bool canSyncField = syncField && !IsCombatActive && !IsPostCombatPhase
			&& !(IsInCombatRound && (IsPlayerVisitorInMatch(playerId) || CombatSimulationController.Instance?.IsStageLoopActive == true));
		if (canSyncField && b.PlayerHexField != null)
		{
			var newDeployed = new List<UnitPlacementData>();
			for (int r = 0; r < 4; r++)
			{
				for (int c = 0; c < 9; c++)
				{
					var u = b.PlayerHexField.Call("get_unit_at_hex", r, c).AsGodotObject() as UnitBase;
					if (u != null && GodotObject.IsInstanceValid(u) && !u.IsSpawnedUnit && !u.IsQueuedForDeletion() && !u.Stats.IsDead && !u.IsEnemyUnit && (playerId <= 0 || u.OwningPlayerNumber == playerId))
					{
						var uData = new UnitPlacementData
						{
							UnitId = GameDatabase.GetUnit(u.UnitName)?.Id ?? 1,
							UnitName = u.UnitName,
							StarLevel = u.Stats.star_lv,
							HexRow = r,
							HexCol = c
						};
						if (u.Stats.items != null)
						{
							for (int i = 0; i < u.Stats.items.Length; i++)
							{
								if (u.Stats.items[i] > 0)
									uData.Items.Add(u.Stats.items[i]);
							}
						}
						if (u.PermanentStatBonuses != null)
						{
							foreach (var kvp in u.PermanentStatBonuses)
								uData.PermanentBonuses[kvp.Key] = kvp.Value;
						}
						if (u.PermanentStatuses != null)
						{
							foreach (var st in u.PermanentStatuses)
								uData.PermanentStatuses.Add(st);
						}
						if (u.PersistentStacks != null)
						{
							foreach (var kvp in u.PersistentStacks)
								uData.PersistentStacks[kvp.Key] = kvp.Value;
						}
						foreach (var source in u.KeyedPermanentStatBonuses)
							uData.KeyedPermanentBonuses[source.Key] = new Dictionary<string, float>(source.Value, StringComparer.OrdinalIgnoreCase);
						newDeployed.Add(uData);
					}
				}
			}

			p.DeployedUnits = newDeployed;
		}

		// 2. Bench units (visitors use hostBoard.EnemyBench during combat)
		Node benchToSync = b.PlayerBench;
		bool syncingVisitorBench = false;

		if (HasDeployedVisitorBench(playerId))
		{
			var match = GetMatchForPlayer(playerId);
			if (match != null)
			{
				var hostBoard = GetBoard(match.HostPlayerId);
				if (hostBoard != null && hostBoard.EnemyBench != null)
				{
					benchToSync = hostBoard.EnemyBench;
					syncingVisitorBench = true;
				}
			}
		}

		if (benchToSync != null)
		{
			var newBench = new List<UnitPlacementData>();
			var seenSlots = new HashSet<int>();
			for (int s = 0; s < 10; s++)
			{
				var u = benchToSync.Call("get_unit_at_slot", s).AsGodotObject() as UnitBase;
				if (u != null && GodotObject.IsInstanceValid(u) && !u.IsSpawnedUnit && !u.IsQueuedForDeletion() && !u.Stats.IsDead
					&& (syncingVisitorBench || !u.IsEnemyUnit)
					&& (playerId <= 0 || u.OwningPlayerNumber == playerId))
				{
					if (seenSlots.Add(s))
					{
						var bData = new UnitPlacementData
						{
							UnitId = GameDatabase.GetUnit(u.UnitName)?.Id ?? 1,
							UnitName = u.UnitName,
							StarLevel = u.Stats.star_lv,
							BenchSlot = s
						};
						if (u.Stats.items != null)
						{
							for (int i = 0; i < u.Stats.items.Length; i++)
							{
								if (u.Stats.items[i] > 0)
									bData.Items.Add(u.Stats.items[i]);
							}
						}
						if (u.PermanentStatBonuses != null)
						{
							foreach (var kvp in u.PermanentStatBonuses)
								bData.PermanentBonuses[kvp.Key] = kvp.Value;
						}
						if (u.PermanentStatuses != null)
						{
							foreach (var st in u.PermanentStatuses)
								bData.PermanentStatuses.Add(st);
						}
						if (u.PersistentStacks != null)
						{
							foreach (var kvp in u.PersistentStacks)
								bData.PersistentStacks[kvp.Key] = kvp.Value;
						}
						foreach (var source in u.KeyedPermanentStatBonuses)
						bData.KeyedPermanentBonuses[source.Key] = new Dictionary<string, float>(source.Value, StringComparer.OrdinalIgnoreCase);
						newBench.Add(bData);
					}
				}
			}

			if (!syncingVisitorBench || newBench.Count > 0 || p.BenchUnits.Count == 0
				|| CombatSimulationController.Instance?.IsStageLoopActive == true)
			{
				p.BenchUnits = newBench;
			}
		}

		MoeChess.Network.NetworkManager.Instance?.MarkPlayerBoardDirty(playerId);
	}

	public void SyncPlayer1DataFromBoard() => SyncPlayerDataFromBoard(1);

	// Auto-deploys bench units (left to right) up to the player's level cap.
	public void CheckAndDeployBenchUnitsToHex(int playerId)
	{
		if (IsCombatActive) return;
		var player = GetPlayer(playerId);
		var board = GetBoard(playerId);
		if (player == null || IsSpectatingOnly(playerId) || board == null || board.PlayerHexField == null || board.PlayerBench == null) return;

		int playerLvl = player.MaxFieldUnits;
		if (playerLvl <= 0) playerLvl = 1;

		// 1. Count valid home units currently placed on PlayerHexField
		int fieldedCount = 0;
		for (int r = 0; r < 4; r++)
		{
			for (int c = 0; c < 9; c++)
			{
				var u = board.PlayerHexField.Call("get_unit_at_hex", r, c).AsGodotObject() as UnitBase;
				if (u != null && GodotObject.IsInstanceValid(u) && !u.IsSpawnedUnit && !u.IsQueuedForDeletion() && !u.Stats.IsDead && !u.IsEnemyUnit && (playerId <= 0 || u.OwningPlayerNumber == playerId))
				{
					fieldedCount++;
				}
			}
		}

		// 2. Fill empty hexes from bench slots 0..9 up to player level
		if (fieldedCount < playerLvl)
		{
			for (int slot = 0; slot < 10; slot++)
			{
				if (fieldedCount >= playerLvl) break;

				var unit = board.PlayerBench.Call("get_unit_at_slot", slot).AsGodotObject() as UnitBase;
				if (unit == null || !GodotObject.IsInstanceValid(unit) || unit.IsQueuedForDeletion() || unit.Stats.IsDead || ItemAnvilDefinition.IsAnvil(unit)) continue;
				if (unit.IsEnemyUnit || (unit.OwningPlayerNumber != playerId && playerId > 0)) continue;

				// Find first free hex (scanning back row 3 towards front row 0)
				Vector2I freeHex = new Vector2I(-1, -1);
				for (int r = 3; r >= 0; r--)
				{
					for (int c = 0; c < 9; c++)
					{
						var occ = board.PlayerHexField.Call("get_unit_at_hex", r, c).AsGodotObject() as UnitBase;
						if (occ == null || !GodotObject.IsInstanceValid(occ) || occ.IsQueuedForDeletion() || occ.Stats.IsDead)
						{
							freeHex = new Vector2I(r, c);
							break;
						}
					}
					if (freeHex.X >= 0) break;
				}

				if (freeHex.X < 0) break; // All hexes occupied

				// Try placing unit on the hex
				bool placed = (bool)board.PlayerHexField.Call("place_unit", freeHex.X, freeHex.Y, unit);
				if (!placed)
				{
					for (int r = 3; r >= 0; r--)
					{
						for (int c = 0; c < 9; c++)
						{
							if ((bool)board.PlayerHexField.Call("place_unit", r, c, unit))
							{
								freeHex = new Vector2I(r, c);
								placed = true;
								break;
							}
						}
						if (placed) break;
					}
				}

				if (!placed) continue; // Keep on bench if could not place

				// Only unbench after successful placement on hex
				board.PlayerBench.Call("unbench_unit", slot);
				unit.CancelSnapTween();
				var hexWorldPos = (Vector3)board.PlayerHexField.Call("get_hex_global_position", freeHex.X, freeHex.Y);
				unit.GlobalPosition = hexWorldPos;
				unit.BenchSlotIndex = -1;
				unit.HexCoord = freeHex;
				unit.CurrentState = UnitState.OnField;
				unit.SetFacingNorth();
				unit.RestingPosition = hexWorldPos;
				if (unit.CombatAI != null)
				{
					unit.CombatAI.CurrentGridCoord = new Vector2I(-1, -1);
					unit.CombatAI.ClearCachedPath();
				}
				if (unit.HealthBar3D != null)
				{
					unit.HealthBar3D.UpdatePosition();
					unit.HealthBar3D.UpdateBars();
				}

				// Synchronize player data list directly
				var bData = player.BenchUnits.Find(b => b.BenchSlot == slot);
				if (bData != null)
				{
					player.BenchUnits.Remove(bData);
					bData.BenchSlot = -1;
					bData.HexRow = freeHex.X;
					bData.HexCol = freeHex.Y;
					player.DeployedUnits.Add(bData);
				}
				else
				{
					player.DeployedUnits.Add(new UnitPlacementData
					{
						UnitId = GameDatabase.GetUnit(unit.UnitName)?.Id ?? 1,
						UnitName = unit.UnitName,
						StarLevel = unit.Stats.star_lv,
						HexRow = freeHex.X,
						HexCol = freeHex.Y
					});
				}

				fieldedCount++;
			}

			SyncPlayerDataFromBoard(playerId);
			player.CreateBoardSnapshot();
		}
	}

	public void CheckAndDeployBenchUnitsToHexAllPlayers()
	{
		foreach (var player in _players.Values)
		{
			if (player.IsAlive)
			{
				CheckAndDeployBenchUnitsToHex(player.Id);
			}
		}
	}

	public void TakeFieldSnapshot(int playerId)
	{
		if (IsCombatActive) return;
		var p = GetPlayer(playerId);
		if (p == null || !p.IsAlive) return;
		SyncPlayerDataFromBoard(playerId, syncField: true);
		p.CreateFieldSnapshot();
	}

	public void TakeBenchSnapshot(int playerId)
	{
		var p = GetPlayer(playerId);
		if (p == null || !p.IsAlive) return;
		SyncPlayerDataFromBoard(playerId, syncField: false);
		p.CreateBenchSnapshot();
	}

	public void TakeBoardSnapshot(int playerId)
	{
		var p = GetPlayer(playerId);
		if (p == null || !p.IsAlive) return;
		bool canSyncField = !IsCombatActive && !IsPostCombatPhase
			&& !(IsInCombatRound && CombatSimulationController.Instance?.IsStageLoopActive == true);
		SyncPlayerDataFromBoard(playerId, syncField: canSyncField);
		if (canSyncField)
		{
			p.CreateFieldSnapshot();
		}
		p.CreateBenchSnapshot();
		if (canSyncField) CaptureUnitItemPlacementReferences(playerId);
	}

	public void TakeAllBoardSnapshots()
	{
		bool canSyncField = !IsCombatActive && !IsPostCombatPhase
			&& !(IsInCombatRound && CombatSimulationController.Instance?.IsStageLoopActive == true);
		foreach (var p in _players.Values)
		{
			if (!p.IsAlive) continue;
			SyncPlayerDataFromBoard(p.Id, syncField: canSyncField);
			if (canSyncField)
			{
				p.CreateFieldSnapshot();
			}
			p.CreateBenchSnapshot();
			if (canSyncField) CaptureUnitItemPlacementReferences(p.Id);
		}
		MoeChess.Network.NetworkManager.Instance?.MarkAllPlayerBoardsDirty();
	}

	public void TakeAllFieldSnapshots()
	{
		if (IsCombatActive) return;
		foreach (var p in _players.Values)
		{
			if (!p.IsAlive) continue;
			SyncPlayerDataFromBoard(p.Id, syncField: true);
			p.CreateFieldSnapshot();
		}
	}

	public void TakeAllBenchSnapshots()
	{
		foreach (var p in _players.Values)
		{
			if (!p.IsAlive) continue;
			SyncPlayerDataFromBoard(p.Id, syncField: false);
			p.CreateBenchSnapshot();
		}
	}

	// Remove units summoned during combat so they never persist into the next round
	private void RemoveSummonedUnits()
	{
		{
			var summoned = UnitBase.AllUnits.ToArray();
			foreach (var u in summoned)
			{
				if (u == null || !GodotObject.IsInstanceValid(u) || u.IsQueuedForDeletion() || !u.IsSummonedUnit) continue;

				u.CombatAI?.StopCombat();
				HexBattleGrid.Instance?.RemoveUnit(u, u.BoardId);

				// Free the hex it occupies (home or enemy side) so respawned units can take it
				{
					var board = GetBoard(u.BoardId);
					if (board != null)
					{
						var field = u.IsEnemyUnit ? board.EnemyHexField : board.PlayerHexField;
						if (field != null)
						{
							for (int r = 0; r < 4; r++)
							{
								for (int c = 0; c < 9; c++)
								{
									if (field.Call("get_unit_at_hex", r, c).AsGodotObject() == u)
									{
										field.Call("unplace_unit", r, c);
									}
								}
							}
						}
					}
				}

				{
					u.GetParent()?.RemoveChild(u);
					u.QueueFree();
				}
			}
		}
	}

	private void ReturnVisitingFieldUnitsToHomeBoards()
	{
		try
		{
			foreach (var owner in _players.Values)
			{
				if (!owner.IsAlive || owner.DeployedUnits == null) continue;
				var home = GetBoard(owner.Id);
				if (home?.UnitsContainer == null || home.PlayerHexField == null) continue;
				ulong consumed = 0;
				foreach (var data in owner.DeployedUnits)
				{
					if (data == null || data.HexRow < 0 || data.HexRow >= 4 || data.HexCol < 0 || data.HexCol >= 9) continue;
					ulong slot = 1UL << (data.HexRow * 9 + data.HexCol);
					if ((consumed & slot) != 0) continue;
					consumed |= slot;
					var coord = new Vector2I(data.HexRow, data.HexCol);
					if (!_visitorTransfers.TryGetValue((owner.Id, coord), out var transfer) || transfer.Home != home) continue;
					var unit = transfer.Unit;
					var host = transfer.Host;
					if (!GodotObject.IsInstanceValid(unit) || unit.IsQueuedForDeletion() || unit.IsSummonedUnit || unit.Stats == null
						|| !GodotObject.IsInstanceValid(host) || host.UnitsContainer == null || host.EnemyHexField == null
						|| unit.GetParent() != host.UnitsContainer || unit.BoardId != host.BoardId || !unit.IsEnemyUnit
						|| unit.OwningPlayerNumber != owner.Id || unit.CurrentState == UnitState.Benched || unit.BenchSlotIndex >= 0
						|| unit.UnitName != transfer.Name || unit.Stats.star_lv != transfer.Star || data.StarLevel != transfer.Star
						|| (data.UnitName != unit.UnitName && data.UnitId != (GameDatabase.GetUnit(unit.UnitName)?.Id ?? -1))) continue;
					if (home.PlayerHexField.Call("get_unit_at_hex", coord.X, coord.Y).AsGodotObject() != null) continue;
					var combatCoord = unit.HexCoord;
					if (combatCoord.X < 0 || combatCoord.X >= 4 || combatCoord.Y < 0 || combatCoord.Y >= 9
						|| host.EnemyHexField.Call("get_unit_at_hex", combatCoord.X, combatCoord.Y).AsGodotObject() != unit) continue;

					host.EnemyHexField.Call("unplace_unit", combatCoord.X, combatCoord.Y);
					unit.HexCoord = new Vector2I(-1, -1);
					host.UnitsContainer.RemoveChild(unit);
					unit.IsEnemyUnit = false;
					unit.BoardId = home.BoardId;
					unit.OwningPlayerNumber = owner.Id;
					unit.OwningPlayerName = owner.Name;
					home.UnitsContainer.AddChild(unit);
					if ((bool)home.PlayerHexField.Call("place_unit", coord.X, coord.Y, unit))
					{
						unit.HexCoord = coord;
						unit.CurrentState = UnitState.OnField;
					}
					else
					{
						home.UnitsContainer.RemoveChild(unit);
						unit.IsEnemyUnit = true;
						unit.BoardId = host.BoardId;
						host.UnitsContainer.AddChild(unit);
						host.EnemyHexField.Call("place_unit", combatCoord.X, combatCoord.Y, unit);
						unit.HexCoord = combatCoord;
					}
				}
			}
		}
		finally { _visitorTransfers.Clear(); }
	}

	public void RestoreAllBoardsFromSnapshot()
	{
		{
			SaveCurrentAvatarScreenOffset();
		}

		// Cancel active drag before restoring snapshots
		if (UnitDragController.Instance != null && UnitDragController.Instance.IsDragging)
		{
			UnitDragController.Instance.CancelDrag();
		}

		// Sync live bench units for alive players before clearing combat
		{
			foreach (var p in _players.Values)
			{
				if (p.IsAlive)
				{
					SyncPlayerDataFromBoard(p.Id, syncField: false);
					p.CreateBenchSnapshot();
				}
			}
		}

		IsInCombatRound = false;
		IsCombatActive = false;
		IsPostCombatPhase = false;
		AreEnemiesDecided = false;

		// Remove summoned units from the previous combat before respawning units
		{
			RemoveSummonedUnits();
		}
		{
			UnitBase.ResetAllRoundDamage();
		}

		{
			foreach (var p in _players.Values)
			{
				if (p.IsAlive)
				{
					p.State = PlayerLifecycleState.Planning;
					p.RestoreBoardSnapshot();
				}
				else
				{
					p.State = PlayerLifecycleState.Eliminated;
					p.DeployedUnits.Clear();
					p.BenchUnits.Clear();
					p.SnapshotDeployedUnits?.Clear();
					p.SnapshotBenchUnits?.Clear();
				}
			}
		}

		// Stop AI on all units
		{
			var allUnits = UnitBase.AllUnits;
			for (int i = 0; i < allUnits.Count; i++)
			{
				var u = allUnits[i];
				if (u != null && GodotObject.IsInstanceValid(u))
				{
					u.CombatAI?.StopCombat();
				}
			}
		}

		// Clear HexBattleGrid reservations and occupancy
		{
			HexBattleGrid.Instance?.ClearGrid();
		}

		if (CombatSimulationController.Instance?.IsStageLoopActive == true)
		{
			ClearStageFieldSnapshots();
			_visitorTransfers.Clear();
		}
		else
		{
			ReturnVisitingFieldUnitsToHomeBoards();
		}

		// Clear visitors from all boards
		{
			foreach (var board in _boards.Values)
			{
				board.ClearVisitingUnits();
				board.ClearVisitorModel();
			}
		}

		// Re-deploy alive home boards from snapshot and clear eliminated ones.
		{
			foreach (var kvp in _boards)
			{
				var p = GetPlayer(kvp.Key);
				var board = kvp.Value;
				if (p != null)
				{
					if (p.IsAlive)
					{
						board.DeployHomeUnits(p);
						board.UpdateModels(false, p, null, _playerAvatar);
						board.UpdateGoldInterest(p, null);
						if (board.EnemyHexField is Node3D eh) eh.Visible = false;
					}
					else
					{
						board.ClearHomeUnits();
						board.ClearVisitingUnits();
						board.ClearHostModel();
						board.ClearVisitorModel();
						board.UpdateGoldInterest(null, null);
						board.UpdateBoardLabel(p);
						if (board.EnemyHexField is Node3D eh) eh.Visible = false;
					}
				}
			}
		}

		{
			UpdateCameraForCurrentPOV(immediate: true);
			MoveAvatarToScoutedBoard(CurrentScoutedPlayerId, forceReset: _avatarCurrentBoardId != LocalPlayerId && CurrentScoutedPlayerId == LocalPlayerId);
		}

		// Combine check immediately after recovering snapshots and deploying home units
		{
			UnitLevelManager.CheckAndCombineAllPlayers(GetTree().CurrentScene ?? (Node)GetTree().Root);
		}
		{
			TakeAllBoardSnapshots();
			foreach (var p in _players.Values)
				if (p.IsAlive) GameActions.EnforceTeamSizeCap(p.Id);
		}

		{
			SynergyManager.MarkDirty();
			SynergyUI.Instance?.UpdateSynergies();
		}
		{
			EmitSignal(SignalName.CombatPhaseChanged, "Preparation");
			EmitPlayersUpdated();
		}
	}

	public void StartCombatRound(bool autoDeploy = true)
	{
		_visitorTransfers.Clear();
		var sim = CombatSimulationController.Instance;
		bool staged = sim?.IsStageLoopActive == true;
		SaveCurrentAvatarScreenOffset();
		if (staged) IsInCombatRound = false;
		IsCombatActive = false;
		IsPostCombatPhase = false;
		CombatCountdownTimer = 5.0f;
		AreEnemiesDecided = true;
		UnitBase.ResetAllRoundDamage();

		// Cancel any active drag so unit returns to bench/hex before snapshot
		if (UnitDragController.Instance != null && UnitDragController.Instance.IsDragging)
		{
			UnitDragController.Instance.CancelDrag();
		}

		// 1. Auto-deploy bench units up to level cap for all players
		{
			if (autoDeploy) CheckAndDeployBenchUnitsToHexAllPlayers();
		}

		// 2. Sync Local Player's live board units
		{
			SyncPlayerDataFromBoard(LocalPlayerId);
		}

		// 3. Capture authoritative round preparation snapshot of all players
		{
			TakeAllBoardSnapshots();
		}

		if (staged && autoDeploy && MoeChess.Network.NetworkManager.Instance is { IsHost: true } network)
		{
			foreach (var player in _players.Values)
			{
				if (player.IsAlive) network.BroadcastPlayerBoard(player.Id, force: true);
			}
		}

		IsInCombatRound = true;

		foreach (var p in _players.Values)
		{
			if (p.IsAlive)
			{
				bool isVisitor = IsPlayerVisitorInMatch(p.Id);
				p.State = isVisitor ? PlayerLifecycleState.Visiting : PlayerLifecycleState.Combat;
			}
		}

		// 2. Move visitor units and avatars onto their assigned host boards.
		{
			foreach (var match in CurrentMatches)
			{
				var hostBoard = GetBoard(match.HostPlayerId);
				var visitorBoard = GetBoard(match.VisitorPlayerId);
				var host = GetPlayer(match.HostPlayerId);
				var visitor = GetPlayer(match.VisitorPlayerId);

				if (host == null || !host.IsAlive) continue;

				if (staged && sim.StageRound.NeutralEnemyCount > 0)
				{
					if (hostBoard != null) DeployStageNeutralEnemies(hostBoard, sim.StageRound.NeutralEnemyCount);
					continue;
				}

				// Clear visitor board field/models (skip for ghost matches)
				if (visitorBoard != null && !match.IsGhostMatch && visitor != null && visitor.IsAlive)
				{
					// Field units are moved to the host board by DeployVisitingUnits below.
					visitorBoard.ClearVisitingUnits();
					visitorBoard.ClearHostModel();
					visitorBoard.ClearVisitorModel();
					visitorBoard.UpdateGoldInterest(visitor, null);
					if (visitorBoard.EnemyHexField is Node3D eh) eh.Visible = false;
				}

				// On Host Board: Host stays home, Visitor arrives on top hexes
				if (hostBoard != null && visitor != null && (visitor.IsAlive || match.IsGhostMatch))
				{
					hostBoard.DeployVisitingUnits(visitor, !match.IsGhostMatch, visitorBoard);
					var avatarToPlace = (host.Id == LocalPlayerId || (!match.IsGhostMatch && visitor.Id == LocalPlayerId)) ? _playerAvatar : null;
					hostBoard.UpdateModels(true, host, match.IsGhostMatch ? null : visitor, avatarToPlace);
					hostBoard.UpdateGoldInterest(host, visitor);
				}
			}
		}

		if (staged)
		{
			CaptureStageFieldSnapshots();
			SynergyManager.LockCombatSynergies(applyEffects: false);

		}

		// Snap camera to viewed board and place local avatar
		UpdateCameraForCurrentPOV(immediate: true);
		bool localIsVisiting = IsPlayerVisitorInMatch(LocalPlayerId) && GetActiveBoardForScouting(LocalPlayerId) != LocalPlayerId;
        if (staged && localIsVisiting)
        {
            if (CurrentScoutedPlayerId != LocalPlayerId)
            {
                CurrentScoutedPlayerId = LocalPlayerId;
                RefreshHealthBarColors();
                EmitSignal(SignalName.PlayerScouted, LocalPlayerId, GetPlayer(LocalPlayerId)?.Name ?? $"Player {LocalPlayerId}");
            }
            UpdateCameraForCurrentPOV(immediate: true);
            MoveAvatarToScoutedBoard(LocalPlayerId, forceReset: true);
        }
        else if (localIsVisiting && CurrentScoutedPlayerId == LocalPlayerId)
            MoveAvatarToScoutedBoard(LocalPlayerId, forceReset: true);
        else
            MoveAvatarToScoutedBoard(CurrentScoutedPlayerId, forceReset: false);

		{
			EmitSignal(SignalName.CombatPhaseChanged, "Countdown");
			EmitPlayersUpdated();
		}

		MoeChess.Network.NetworkManager.Instance?.BroadcastCombatStart(CurrentRound);
	}

	public void StartActiveCombat()
	{
		// Pathing log: time base + marker for the new combat
		CombatPathLogger.OnCombatStart();
		IsCombatActive = true;
		IsPostCombatPhase = false;

		// Lock traits and origins of all players during combat
		if (CombatSimulationController.Instance?.IsStageLoopActive == true || !SynergyManager.IsCombatLocked)
			SynergyManager.LockCombatSynergies();

		var simulation = CombatSimulationController.Instance;
		float neutralHealth = simulation?.IsOpeningStage == true ? simulation.StageRound.NeutralStartingHealthFraction : 1f;

		// Start combat AI on all boards concurrently and independently
		foreach (var b in _boards.Keys)
		{
			if (HexBattleGrid.Instance != null)
			{
				HexBattleGrid.Instance.ClearGrid(b);
			}

			var board = GetBoard(b);
			if (board == null) continue;

			// Engage CombatAI for all field units on this board
			var boardUnits = UnitBase.GetUnitsForBoard(b);
			var units = boardUnits.Count > 0 ? boardUnits : UnitBase.AllUnits;
			for (int i = 0; i < units.Count; i++)
			{
				var u = units[i];
				if (u != null && GodotObject.IsInstanceValid(u) && !u.Stats.IsDead && u.CurrentState == UnitState.OnField && u.HexCoord.X >= 0 && u.BoardId == b)
				{
					if (neutralHealth < 1f && u.IsEnemyUnit && u.OwningPlayerNumber == GetStageNeutralOwnerId(b))
						u.Stats.health_current = Mathf.Max(1, Mathf.RoundToInt(u.Stats.health_total * neutralHealth));
					u.CombatAI?.StartCombat();
					u.HealthBar3D?.UpdateBars();
				}
			}

			// Dispatch initial combat planning for all units on board b
			UnitCombatAI.DispatchInitialCombatPlanning(b);
		}


		foreach (var p in _players.Values)
		{
			if (p.IsAlive) p.State = PlayerLifecycleState.Combat;
		}

		EmitSignal(SignalName.CombatPhaseChanged, "ActiveCombat");
		MoeChess.Network.NetworkManager.Instance?.BroadcastActiveCombat();
	}

	public void StartPostCombatPhase()
	{
		IsCombatActive = false;
		IsPostCombatPhase = true;
		PostCombatTimer = 5.0f; // 5 seconds post-combat phase

		// Unlock traits and origins once combat is done
		{
			SynergyManager.UnlockCombatSynergies();
		}

		foreach (var p in _players.Values)
		{
			if (p.IsAlive) p.State = PlayerLifecycleState.PostCombat;
		}

		// Stop AI on all units across all boards
		{
			var allUnits = UnitBase.AllUnits;
			for (int i = 0; i < allUnits.Count; i++)
			{
				var u = allUnits[i];
				if (u != null && GodotObject.IsInstanceValid(u))
				{
					u.CombatAI?.StopCombat();
				}
			}
		}

		// Resolve combat results across all match pairs
		ResolveAllCombatResults();

		IsPostCombatPhase = true;
		{
			EmitSignal(SignalName.CombatPhaseChanged, "PostCombat");
			EmitPlayersUpdated();
		}
	}

	public void EndCombatRound()
	{
		SynergyManager.UnlockCombatSynergies();
		ResetAllPlayersAndBoards();
		CurrentRound++;
		GenerateRoundMatches(CurrentRound);
	}

	public void ResetAllPlayersAndBoards()
	{
		SynergyManager.UnlockCombatSynergies();
		RestoreAllBoardsFromSnapshot();

		MoeChess.Network.NetworkManager.Instance?.BroadcastCombatEnd();
	}

	public void ResolveAllCombatResults()
	{
		_coalescePlayerDataChanges = true;
		_playersUpdatedPending = false;
		_pendingPlayerDataChanged.Clear();
		foreach (var match in CurrentMatches)
		{
			if (match.IsFinished) continue;
			int hostId = match.HostPlayerId;
			int visitorId = match.VisitorPlayerId;
			var hostBoard = GetBoard(hostId);
			if (hostBoard == null) continue;

			int hostAlive = 0;
			int visitorAlive = 0;

			{
				var allUnits = UnitBase.AllUnits;
				for (int i = 0; i < allUnits.Count; i++)
				{
					var u = allUnits[i];
					if (u != null && GodotObject.IsInstanceValid(u) && !u.IsQueuedForDeletion() && !u.Stats.IsDead && u.Stats.health_current > 0 && u.BoardId == hostId && u.CurrentState == UnitState.OnField)
					{
						if (!u.IsEnemyUnit && u.OwningPlayerNumber == hostId) hostAlive++;
						else if (u.IsEnemyUnit) visitorAlive++;
					}
				}
			}

			if (match.IsGhostMatch)
			{
				if (hostAlive > 0 && visitorAlive == 0)
				{
					UpdatePlayerStreak(hostId, won: true);
					var hPlayer = GetPlayer(hostId);
					hPlayer?.ApplyRoundIncome(true);
					hPlayer?.ApplyRoundXp();
					MoeChess.Network.NetworkManager.Instance?.BroadcastPlayerStats(hostId);
					match.WinnerPlayerId = hostId;
					match.DamageDealt = 0;
					match.IsFinished = true;
				}
				else if (visitorAlive > 0 && hostAlive == 0)
				{
					int dmg = 2 + visitorAlive * 2;
					ApplyRoundDamage(hostId, dmg);
					UpdatePlayerStreak(hostId, won: false);
					var hPlayer = GetPlayer(hostId);
					hPlayer?.ApplyRoundIncome(false);
					hPlayer?.ApplyRoundXp();
					MoeChess.Network.NetworkManager.Instance?.BroadcastPlayerStats(hostId);
					match.WinnerPlayerId = visitorId;
					match.DamageDealt = dmg;
					match.IsFinished = true;
				}
				else
				{
					var hPlayer = GetPlayer(hostId);
					if (hPlayer != null)
					{
						hPlayer.Streak = 0;
						hPlayer.ApplyRoundIncome(false);
						hPlayer.ApplyRoundXp();
					}
					MoeChess.Network.NetworkManager.Instance?.BroadcastPlayerStats(hostId);
					match.WinnerPlayerId = 0;
					match.DamageDealt = 0;
					match.IsFinished = true;
				}
				continue;
			}

			if (hostAlive > 0 && visitorAlive == 0)
			{
				int dmg = 2 + hostAlive * 2;
				ApplyRoundDamage(visitorId, dmg);
				UpdatePlayerStreak(hostId, won: true);
				UpdatePlayerStreak(visitorId, won: false);
				var hPlayer = GetPlayer(hostId);
				var vPlayer = GetPlayer(visitorId);
				hPlayer?.ApplyRoundIncome(true);
				vPlayer?.ApplyRoundIncome(false);
				hPlayer?.ApplyRoundXp();
				vPlayer?.ApplyRoundXp();
				MoeChess.Network.NetworkManager.Instance?.BroadcastPlayerStats(hostId);
				MoeChess.Network.NetworkManager.Instance?.BroadcastPlayerStats(visitorId);
				match.WinnerPlayerId = hostId;
				match.DamageDealt = dmg;
				match.IsFinished = true;
			}
			else if (visitorAlive > 0 && hostAlive == 0)
			{
				int dmg = 2 + visitorAlive * 2;
				ApplyRoundDamage(hostId, dmg);
				UpdatePlayerStreak(visitorId, won: true);
				UpdatePlayerStreak(hostId, won: false);
				var hPlayer = GetPlayer(hostId);
				var vPlayer = GetPlayer(visitorId);
				vPlayer?.ApplyRoundIncome(true);
				hPlayer?.ApplyRoundIncome(false);
				vPlayer?.ApplyRoundXp();
				hPlayer?.ApplyRoundXp();
				MoeChess.Network.NetworkManager.Instance?.BroadcastPlayerStats(hostId);
				MoeChess.Network.NetworkManager.Instance?.BroadcastPlayerStats(visitorId);
				match.WinnerPlayerId = visitorId;
				match.DamageDealt = dmg;
				match.IsFinished = true;
			}
			else
			{
				// Draw/timeout: reset streaks and grant base round income + XP
				var hPlayer = GetPlayer(hostId);
				var vPlayer = GetPlayer(visitorId);
				if (hPlayer != null)
				{
					hPlayer.Streak = 0;
					hPlayer.ApplyRoundIncome(false);
					hPlayer.ApplyRoundXp();
				}
				if (vPlayer != null)
				{
					vPlayer.Streak = 0;
					vPlayer.ApplyRoundIncome(false);
					vPlayer.ApplyRoundXp();
				}
				MoeChess.Network.NetworkManager.Instance?.BroadcastPlayerStats(hostId);
				MoeChess.Network.NetworkManager.Instance?.BroadcastPlayerStats(visitorId);
				match.WinnerPlayerId = 0;
				match.DamageDealt = 0;
				match.IsFinished = true;
			}
		}
		_coalescePlayerDataChanges = false;
		FlushPlayerDataChanges();
	}

	// Scouting Logic: Multi-board navigation & POV Guarantee
	public bool ScoutPlayer(int targetPlayerId, bool immediate = true)
	{
		if (!_players.ContainsKey(targetPlayerId)) return false;
		if (targetPlayerId == CurrentScoutedPlayerId)
		{
			UpdateCameraForCurrentPOV(immediate);
			MoveAvatarToScoutedBoard(targetPlayerId);
			return true;
		}


		if (_playerAvatar == null || !GodotObject.IsInstanceValid(_playerAvatar))
		{
			FindBoardReferences();
		}

		// Save only when leaving the board the avatar actually occupies.
        int targetBoard = GetActiveBoardForScouting(targetPlayerId);
        if (targetBoard != _avatarCurrentBoardId && _avatarCurrentBoardId == GetActiveBoardForScouting(CurrentScoutedPlayerId))
            SaveCurrentAvatarScreenOffset();

		CurrentScoutedPlayerId = targetPlayerId;
		var targetPlayer = GetPlayer(targetPlayerId);

		// Navigate camera to target player's board (snap immediately by default)
		UpdateCameraForCurrentPOV(immediate);

		// Teleport local avatar to scouted board using saved offset
		MoveAvatarToScoutedBoard(targetPlayerId);

		RefreshHealthBarColors();
		EmitSignal(SignalName.PlayerScouted, targetPlayerId, targetPlayer?.Name ?? $"Player {targetPlayerId}");
		return true;
	}

	public void RefreshHealthBarColors()
	{
		var units = UnitBase.GetUnitsForBoard(GetActiveBoardForScouting(CurrentScoutedPlayerId));
		for (int i = 0; i < units.Count; i++)
		{
			var u = units[i];
			if (u != null && GodotObject.IsInstanceValid(u) && !u.Stats.IsDead)
			{
				u.HealthBar3D?.UpdateBars();
			}
		}
	}

	public void ScoutNext(bool immediate = true)
	{
		var sorted = _players.Keys.OrderBy(k => k).ToList();
		if (sorted.Count == 0) return;
		int idx = sorted.IndexOf(CurrentScoutedPlayerId);
		for (int i = 1; i <= sorted.Count; i++)
		{
			int nextId = sorted[(idx + i) % sorted.Count];
			var p = GetPlayer(nextId);
			if (p != null && p.IsAlive)
			{
				ScoutPlayer(nextId, immediate);
				return;
			}
		}
		ScoutPlayer(sorted[(idx + 1) % sorted.Count], immediate);
	}

	public void ScoutPrevious(bool immediate = true)
	{
		var sorted = _players.Keys.OrderBy(k => k).ToList();
		if (sorted.Count == 0) return;
		int idx = sorted.IndexOf(CurrentScoutedPlayerId);
		for (int i = 1; i <= sorted.Count; i++)
		{
			int prevId = sorted[(idx - i + sorted.Count * 10) % sorted.Count];
			var p = GetPlayer(prevId);
			if (p != null && p.IsAlive)
			{
				ScoutPlayer(prevId, immediate);
				return;
			}
		}
		ScoutPlayer(sorted[(idx - 1 + sorted.Count) % sorted.Count], immediate);
	}

	public void ReturnHome(bool immediate = true)
	{
		ScoutPlayer(LocalPlayerId, immediate);
	}

	public int GetActiveBoardForScouting(int targetPlayerId)
	{
		if (CombatSimulationController.Instance != null && CombatSimulationController.Instance.CurrentMode == SimulationMode.DummyTest)
			return targetPlayerId;

		if (IsInCombatRound || IsCombatActive)
		{
			var match = GetMatchForPlayer(targetPlayerId);
			if (match != null)
			{
				return match.HostPlayerId;
			}
		}

		return targetPlayerId;
	}

	public float GetYawForPlayerScouting(int targetPlayerId)
	{
		if (CombatSimulationController.Instance != null && CombatSimulationController.Instance.CurrentMode == SimulationMode.DummyTest)
			return 0f;

		if (IsInCombatRound || IsCombatActive)
		{
			var match = GetMatchForPlayer(targetPlayerId);
			if (match != null)
			{
				return (targetPlayerId == match.VisitorPlayerId) ? 180f : 0f;
			}
		}

		return 0f;
	}

	private void SaveCurrentAvatarScreenOffset()
	{
		if (_playerAvatar == null || !GodotObject.IsInstanceValid(_playerAvatar) || !_playerAvatar.IsInsideTree()) return;

		int activeBoardId = GetActiveBoardForScouting(CurrentScoutedPlayerId);
		float activeYaw = GetYawForPlayerScouting(CurrentScoutedPlayerId);
		Vector3 boardCenter = GetBoardCenter(activeBoardId);

		float localX = _playerAvatar.GlobalPosition.X - boardCenter.X;
		float localZ = _playerAvatar.GlobalPosition.Z - boardCenter.Z;

		localX = Mathf.Clamp(localX, -14.0f, 14.0f);
		localZ = Mathf.Clamp(localZ, -12.0f, 12.0f);

		float screenX = (activeYaw > 90f) ? -localX : localX;
		float screenZ = (activeYaw > 90f) ? -localZ : localZ;

		_savedAvatarScreenOffset = new Vector2(screenX, screenZ);
	}

	private void UpdateCameraForCurrentPOV(bool immediate = true)
	{
		int targetBoardId = GetActiveBoardForScouting(CurrentScoutedPlayerId);
		float targetYaw = GetYawForPlayerScouting(CurrentScoutedPlayerId);
		FocusCameraOnBoard(targetBoardId, targetYaw, immediate);
		UpdateBoardVisibility();
	}

	public void UpdateBoardVisibility()
	{
		int activeBoardId = GetActiveBoardForScouting(CurrentScoutedPlayerId);
		PovRenderOptimizer.NotifyViewedBoardChanged(activeBoardId);
		var activeBoard = GetBoard(activeBoardId);
		if (activeBoard != null)
		{
			var host = GetPlayer(activeBoardId);
			var visitor = IsInCombatRound ? GetVisitorForBoard(activeBoardId) : null;
			activeBoard.UpdateGoldInterest(host, visitor);
		}
		var sceneRoot = GetTree()?.CurrentScene ?? GetParent();
		ArenaLightingController.ApplyBoardAtmosphere(sceneRoot, activeBoard, MoeChess.Settings.SettingsManager.Instance?.Current);
	}

    private void ResetAvatarToBoard(int targetBoardId, float targetYaw)
    {
        if (_playerAvatar == null || !GodotObject.IsInstanceValid(_playerAvatar)) FindBoardReferences();
        if (_playerAvatar == null || !GodotObject.IsInstanceValid(_playerAvatar) || !_playerAvatar.IsInsideTree()) return;
        Vector3 offset = targetYaw > 90f ? new Vector3(-HostModelPosition.X, 0f, -HostModelPosition.Z) : HostModelPosition;
        _playerAvatar.GlobalPosition = GetBoardCenter(targetBoardId) + offset;
        if (_playerAvatar.HasMethod("stop_movement")) _playerAvatar.Call("stop_movement");
        _playerAvatar.Set("target_position", _playerAvatar.GlobalPosition);
        _avatarCurrentBoardId = targetBoardId;
        _savedAvatarScreenOffset = new Vector2(HostModelPosition.X, HostModelPosition.Z);
    }

	private void MoveAvatarToScoutedBoard(int targetPlayerId, bool forceReset = false)
	{
		if (_playerAvatar == null || !GodotObject.IsInstanceValid(_playerAvatar))
		{
			FindBoardReferences();
		}
		if (_playerAvatar == null || !GodotObject.IsInstanceValid(_playerAvatar) || !_playerAvatar.IsInsideTree()) return;

		int activeBoardId = GetActiveBoardForScouting(targetPlayerId);
		float targetYaw = GetYawForPlayerScouting(targetPlayerId);
		if (!forceReset && _avatarCurrentBoardId == activeBoardId) return;
        if (forceReset)
        {
            ResetAvatarToBoard(activeBoardId, targetYaw);
            return;
        }
        Vector3 targetBoardCenter = GetBoardCenter(activeBoardId);

		float targetLocalX = (targetYaw > 90f) ? -_savedAvatarScreenOffset.X : _savedAvatarScreenOffset.X;
		float targetLocalZ = (targetYaw > 90f) ? -_savedAvatarScreenOffset.Y : _savedAvatarScreenOffset.Y;

		var visitPos = new Vector3(
			targetBoardCenter.X + targetLocalX,
			0f,
			targetBoardCenter.Z + targetLocalZ
		);

		_playerAvatar.GlobalPosition = visitPos;
		if (_playerAvatar.HasMethod("stop_movement")) _playerAvatar.Call("stop_movement");
		_playerAvatar.Set("target_position", visitPos);
        _avatarCurrentBoardId = activeBoardId;
	}

	public void FocusCameraOnBoard(int boardId, float yaw = 0f, bool immediate = false)
	{
		var root = GetTree()?.CurrentScene ?? GetParent();
		var cam = root?.GetNodeOrNull<Camera3D>("Camera3D") ?? root?.FindChild("Camera3D", true, false) as Camera3D;
		if (cam == null) return;

		var board = GetBoard(boardId);
		float defaultZoom = board?.DefaultZoomDistance ?? PlayerBoard.DefaultCameraZoomDistance;
		float maxZoom = board?.MaxZoomDistance ?? PlayerBoard.DefaultCameraZoomDistance;
		if (cam.HasMethod("set_board_zoom_limits"))
		{
			cam.Call("set_board_zoom_limits", defaultZoom, maxZoom, immediate);
		}
		else
		{
			cam.Set("default_zoom_distance", defaultZoom);
			cam.Set("max_zoom_distance", maxZoom);
		}

		Vector3 center = GetBoardCenter(boardId);
		if (immediate && cam.HasMethod("set_board_center_immediate"))
		{
			cam.Call("set_board_center_immediate", center, yaw);
		}
		else if (cam.HasMethod("focus_board"))
		{
			cam.Call("focus_board", center, yaw);
		}
		else
		{
			float zOffset = Mathf.Abs(yaw - 180f) < 1f ? -9.0f : 9.0f;
			cam.Set("board_center", center + new Vector3(0f, 4.5f, zOffset));
			cam.Set("yaw_degrees", yaw);
		}
	}

	// Compatibility & Player State Helpers
	public void RenderBoardForPlayer(int playerId)
	{
		var board = GetBoard(playerId);
		var player = GetPlayer(playerId);
		if (board != null && player != null)
		{
			board.DeployHomeUnits(player);
			var match = GetMatchForPlayer(playerId);
			if (IsInCombatRound && match != null && match.HostPlayerId == playerId)
			{
				var visitor = GetPlayer(match.VisitorPlayerId);
				board.DeployVisitingUnits(visitor);
				board.UpdateModels(true, player, visitor, _playerAvatar);
				board.UpdateGoldInterest(player, visitor);
			}
			else
			{
				board.UpdateModels(false, player, null, _playerAvatar);
				board.UpdateGoldInterest(player, null);
			}
		}
	}

	public void CheckGameOver()
	{
		if (IsGameOver || _resolvingStageResults) return;
		var alive = _players.Values.Where(p => p.IsAlive).ToList();
		if (alive.Count <= 1 && _players.Count >= 2)
		{
			IsGameOver = true;
			MatchWinnerId = alive.Count == 1 ? alive[0].Id : 0;
			GD.Print($"[PlayerManager] GAME OVER! Winner: Player {MatchWinnerId}");
			EmitPlayersUpdated();
			EmitSignal(SignalName.MatchEnded, MatchWinnerId);
			MoeChess.Network.NetworkManager.Instance?.BroadcastGameOver(MatchWinnerId);
		}
	}

	public void SetGameOverFromNetwork(int winnerPlayerId)
	{
		IsGameOver = true;
		MatchWinnerId = winnerPlayerId;
		GD.Print($"[PlayerManager] GAME OVER received from network! Winner: Player {winnerPlayerId}");
		EmitPlayersUpdated();
		EmitSignal(SignalName.MatchEnded, winnerPlayerId);
	}

	public void ResetGameOverState()
	{
		IsGameOver = false;
		MatchWinnerId = 0;
	}

	public void ApplyRoundDamage(int playerId, int damage)
	{
		var player = GetPlayer(playerId);
		if (player == null || !player.IsAlive) return;

		player.TakeDamage(damage);
		if (player.Health <= 0)
		{
			player.Health = 0;
			player.State = PlayerLifecycleState.Eliminated;
		}

		EmitSignal(SignalName.PlayerDamaged, playerId, damage, player.Health);
		EmitPlayersUpdated();
		GetBoard(playerId)?.UpdateBoardLabel(player);

		if (!player.IsAlive)
		{
			for (int row = 0; row < 4; row++)
				for (int col = 0; col < 9; col++) _visitorTransfers.Remove((playerId, new Vector2I(row, col)));
			GD.Print($"[PlayerManager] Player {player.Name} has been ELIMINATED!");
			var net = MoeChess.Network.NetworkManager.Instance;
			if (net != null)
			{
				foreach (var u in player.DeployedUnits)
					net.ReturnUnitToPool(u.UnitName, u.StarLevel);
				foreach (var u in player.BenchUnits)
					net.ReturnUnitToPool(u.UnitName, u.StarLevel);
			}
			player.DeployedUnits.Clear();
			player.BenchUnits.Clear();
			if (!_resolvingStageResults)
			{
				var elimBoard = GetBoard(playerId);
				elimBoard?.ClearAllUnits();
				elimBoard?.UpdateGoldInterest(null, null);

				var visitedMatch = CurrentMatches.FirstOrDefault(m => m.IsVisitor(playerId));
				if (visitedMatch != null)
					GetBoard(visitedMatch.HostPlayerId)?.ClearVisitingUnits();
			}
		}
		else
		{
			GD.Print($"[PlayerManager] Player {player.Name} took {damage} damage! Remaining HP: {player.Health}");
		}

		MoeChess.Network.NetworkManager.Instance?.BroadcastPlayerStats(playerId);
		CheckGameOver();
	}

	public void UpdatePlayerStreak(int playerId, bool won)
	{
		var player = GetPlayer(playerId);
		if (player == null) return;

		if (won)
		{
			player.Streak = player.Streak >= 0 ? player.Streak + 1 : 1;
		}
		else
		{
			player.Streak = player.Streak <= 0 ? player.Streak - 1 : -1;
		}

		{
			EmitPlayersUpdated();
		}
		MoeChess.Network.NetworkManager.Instance?.BroadcastPlayerStats(playerId);
	}

	public Node3D GetActiveModelForPlayer(int playerId)
	{
		if (playerId == LocalPlayerId)
		{
			return _playerAvatar;
		}

		// If in combat round, check if this player is visiting another board
		if (IsInCombatRound || IsCombatActive)
		{
			var match = CurrentMatches.FirstOrDefault(m => m.VisitorPlayerId == playerId);
			if (match != null && _boards.TryGetValue(match.HostPlayerId, out var hostBoard))
			{
				if (hostBoard.VisitorModelNode != null && GodotObject.IsInstanceValid(hostBoard.VisitorModelNode))
				{
					return hostBoard.VisitorModelNode;
				}
			}
		}

		// Otherwise, check player's home board
		if (_boards.TryGetValue(playerId, out var board))
		{
			if (board.HostModelNode != null && GodotObject.IsInstanceValid(board.HostModelNode))
			{
				return board.HostModelNode;
			}
		}

		return null;
	}

	private readonly Dictionary<int, Tween> _remoteAvatarTweens = new();

	public void ApplyRemoteAvatarState(int playerId, Vector3 globalPos, float rotationY, string animName, bool isMoving)
	{
		if (playerId == LocalPlayerId) return;

		var model = GetActiveModelForPlayer(playerId);
		if (model == null || !GodotObject.IsInstanceValid(model)) return;

		if (_remoteAvatarTweens.TryGetValue(playerId, out var oldTween) && GodotObject.IsInstanceValid(oldTween))
		{
			oldTween.Kill();
		}

		float distSq = (model.GlobalPosition - globalPos).LengthSquared();
		bool visibleBoard = model.IsVisibleInTree();
		if (distSq > 9.0f || !visibleBoard)
		{
			model.GlobalPosition = globalPos;
			model.GlobalRotation = new Vector3(0f, rotationY, 0f);
		}
		else
		{
			// Smoothly bridge 30 Hz network updates at monitor FPS on viewed boards.
			float startYaw = model.GlobalRotation.Y;
			float targetYaw = startYaw + Mathf.AngleDifference(startYaw, rotationY);
			var tween = model.CreateTween();
			tween.SetParallel(true);
			tween.TweenProperty(model, "global_position", globalPos, 0.045f);
			tween.TweenProperty(model, "global_rotation", new Vector3(0f, targetYaw, 0f), 0.045f);
			_remoteAvatarTweens[playerId] = tween;
		}

		var animPlayer = model.FindChild("AnimationPlayer", true, false) as AnimationPlayer;
		if (animPlayer != null)
		{
			if (!string.IsNullOrEmpty(animName) && animPlayer.HasAnimation(animName))
			{
				if (animPlayer.CurrentAnimation != animName || !animPlayer.IsPlaying())
				{
					animPlayer.Play(animName, 0.15f);
				}
			}
			else if (isMoving)
			{
				string walkAnim = FindAnim(animPlayer, new[] { "walk_normal", "Walk", "walk" });
				if (!string.IsNullOrEmpty(walkAnim) && (animPlayer.CurrentAnimation != walkAnim || !animPlayer.IsPlaying()))
				{
					animPlayer.Play(walkAnim, 0.2f);
				}
			}
			else
			{
				string idleAnim = FindAnim(animPlayer, new[] { "stand_normal", "Stand", "stand", "idle" });
				if (!string.IsNullOrEmpty(idleAnim) && (animPlayer.CurrentAnimation != idleAnim || !animPlayer.IsPlaying()))
				{
					animPlayer.Play(idleAnim, 0.25f);
				}
				else if (string.IsNullOrEmpty(idleAnim) && animPlayer.IsPlaying())
				{
					string currentAnim = animPlayer.CurrentAnimation.ToString().Replace("_", "").Replace("-", "").Replace(" ", "");
					if ((currentAnim.StartsWith("walk", StringComparison.OrdinalIgnoreCase) &&
						!currentAnim.StartsWith("walkstop", StringComparison.OrdinalIgnoreCase)) ||
						currentAnim.StartsWith("run", StringComparison.OrdinalIgnoreCase))
					{
						animPlayer.Stop();
					}
				}
			}
		}
	}

	private static string FindAnim(AnimationPlayer animPlayer, string[] candidates)
	{
		if (animPlayer == null) return "";
		foreach (var c in candidates)
		{
			if (animPlayer.HasAnimation(c)) return c;
		}
		return "";
	}

	public void ScoutToFirstAlivePlayer()
	{
		var firstAlive = _players.Values.FirstOrDefault(p => p.IsAlive && p.Id != LocalPlayerId);
		if (firstAlive != null)
		{
			ScoutPlayer(firstAlive.Id, immediate: true);
		}
	}

	public bool IsSpectatingOnly(int playerId) => !IsGameOver && GetPlayer(playerId) is { IsAlive: false };

	internal void InitializeStageMatch()
	{
		UnitDragController.Instance?.CancelDrag();
		NeutralItemLoot.Instance?.Clear();
		ItemAnvilService.Instance?.Clear();
		MoeChess.Shards.ShardService.Instance?.Clear();
		CurrentRound = 1;
		IsGameOver = false;
		MatchWinnerId = 0;

		MoeChess.Network.NetworkManager.Instance?.ResetSharedUnitPool();

		foreach (var p in _players.Values)
		{
			p.MaxHealth = 100;
			p.Health = 100;
			p.Gold = 25;
			p.Level = 1;
			p.CurrentXp = 0;
			p.Streak = 0;
			p.State = PlayerLifecycleState.Planning;
			p.ShopLocked = false;
			p.ShopOffers = Array.Empty<string>();
			p.ShopBought = Array.Empty<bool>();
			ItemInventory.SeedStarterItems(p);
			p.Shards.Clear();
			p.PersistentCounters.Clear();
			p.PersistentProperties.Clear();
			p.ResetRoundCounters();
			p.DeployedUnits.Clear();
			p.BenchUnits.Clear();
			ItemAnvilDefinition.Seed(p);
			p.SnapshotDeployedUnits = null;
			p.SnapshotBenchUnits = null;
			var b = GetBoard(p.Id);
			if (b != null)
			{
				b.ClearAllUnits();
				b.DeployHomeUnits(p);
				b.UpdateModels(false, p, null, _playerAvatar);
				b.UpdateBoardLabel(p);
				b.UpdateGoldInterest(p, null);
			}
		}

		ReturnHome(immediate: true);
        ResetAvatarToBoard(LocalPlayerId, 0f);
		EmitPlayersUpdated();
	}
}
