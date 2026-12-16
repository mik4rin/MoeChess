using System;
using System.Collections.Generic;
using System.Linq;
using Godot;
using MoeChess.Combat;
using MoeChess.Network;
using MoeChess.Players;

public partial class PlayerManager
{
	private readonly Dictionary<UnitBase, UnitPlacementData> _stageFieldSnapshots = new();
	private readonly Dictionary<UnitBase, UnitPlacementData> _unitItemSnapshots = new();
	private bool _resolvingStageResults;

	public bool HasDeployedVisitorBench(int playerId) => IsPlayerVisitorInMatch(playerId)
		&& (IsInCombatRound || (CombatSimulationController.Instance?.IsStageLoopActive != true
			&& (IsCombatActive || IsPostCombatPhase)));

	private void GenerateStageNeutralMatches(List<int> alive)
	{
		foreach (int playerId in alive)
		{
			var match = new CombatMatch { MatchId = CurrentMatches.Count + 1, HostPlayerId = playerId };
			CurrentMatches.Add(match);
			_matchByPlayerFast[playerId] = match;
		}
	}

	internal static int GetStageNeutralOwnerId(int boardId) => 100 + boardId;

	public void DeployStageNeutralEnemies(PlayerBoard board, int count)
	{
		var neutral = new PlayerData { Id = GetStageNeutralOwnerId(board.BoardId), Name = "Neutral Enemies" };
		var units = new[] { "Ruti", "Illyasviel", "Frieren" };
		for (int i = 0; i < count; i++)
		{
			var unit = GameDatabase.GetUnit(units[i % units.Length]);
			if (unit == null) continue;
			neutral.DeployedUnits.Add(new UnitPlacementData
			{
				UnitId = unit.Id,
				UnitName = unit.Name,
				StarLevel = 1,
				HexRow = i % 2,
				HexCol = 4 + (i == 0 ? 0 : (i % 2 == 0 ? 1 : -1) * ((i + 1) / 2))
			});
		}
		board.DeployVisitingUnits(neutral);
	}

	public void CaptureStageFieldSnapshots()
	{
		_stageFieldSnapshots.Clear();
		foreach (var match in CurrentMatches)
		{
			var board = GetBoard(match.HostPlayerId);
			if (board == null) continue;
			CaptureStageSideSnapshots(GetPlayer(match.HostPlayerId), board.PlayerHexField, visiting: false);
			if (!match.IsGhostMatch)
				CaptureStageSideSnapshots(GetPlayer(match.VisitorPlayerId), board.EnemyHexField, visiting: true);
		}
	}

	public void CaptureUnitItemPlacementReferences(int playerId)
	{
		foreach (var unit in _unitItemSnapshots.Keys.Where(unit => !GodotObject.IsInstanceValid(unit) || unit.OwningPlayerNumber == playerId).ToArray())
			_unitItemSnapshots.Remove(unit);
		var player = GetPlayer(playerId);
		var board = GetBoard(playerId);
		if (player == null || board == null) return;
		foreach (var saved in player.SnapshotDeployedUnits ?? new())
		{
			var unit = board.PlayerHexField?.Call("get_unit_at_hex", saved.HexRow, saved.HexCol).AsGodotObject() as UnitBase;
			if (unit?.OwningPlayerNumber == playerId) _unitItemSnapshots[unit] = saved;
		}
		foreach (var saved in player.SnapshotBenchUnits ?? new())
		{
			var unit = board.PlayerBench?.Call("get_unit_at_slot", saved.BenchSlot).AsGodotObject() as UnitBase;
			if (unit?.OwningPlayerNumber == playerId) _unitItemSnapshots[unit] = saved;
		}
	}

	private void CaptureStageSideSnapshots(PlayerData player, Node field, bool visiting)
	{
		if (field == null || player?.SnapshotDeployedUnits == null) return;
		foreach (var saved in player.SnapshotDeployedUnits)
		{
			int column = visiting ? 8 - saved.HexCol : saved.HexCol;
			var unit = field.Call("get_unit_at_hex", saved.HexRow, column).AsGodotObject() as UnitBase;
			if (unit != null && unit.OwningPlayerNumber == player.Id)
				_stageFieldSnapshots[unit] = saved;
		}
	}

	public void SaveStageUnitProgression()
	{
		foreach (var (unit, saved) in _stageFieldSnapshots)
		{
			if (!GodotObject.IsInstanceValid(unit)) continue;
			var live = GameActions.ExtractPlacementDataFromUnit(unit);
			saved.PersistentStacks = live.PersistentStacks;
			saved.Items = live.Items;
			saved.PermanentBonuses = live.PermanentBonuses;
			saved.KeyedPermanentBonuses = live.KeyedPermanentBonuses;
			saved.PermanentStatuses = live.PermanentStatuses;
		}
	}

	public bool CommitUnitItems(UnitBase unit)
	{
		if (!GodotObject.IsInstanceValid(unit)) return false;
		var items = unit.Stats.items.Where(id => id > 0).ToList();
		var player = GetPlayer(unit.OwningPlayerNumber);
		if (player == null) return false;
		if (unit.CurrentState == UnitState.Benched && unit.BenchSlotIndex >= 0)
		{
			int slot = unit.BenchSlotIndex;
			var benchSnap = FindPlacement(player.SnapshotBenchUnits, d => d.BenchSlot == slot) ?? FindUniquePlacement(player.SnapshotBenchUnits);
			var liveBenchEntry = FindPlacement(player.BenchUnits, d => d.BenchSlot == slot) ?? FindUniquePlacement(player.BenchUnits);
			if (_unitItemSnapshots.TryGetValue(unit, out var stableBenchSaved) && stableBenchSaved.BenchSlot >= 0)
			{
				stableBenchSaved.BenchSlot = slot;
				stableBenchSaved.Items = new List<int>(items);
			}
			if (benchSnap != null) benchSnap.Items = new List<int>(items);
			if (liveBenchEntry != null) liveBenchEntry.Items = new List<int>(items);
			SyncBenchItemMirror(player.Id, unit, slot, items);
			return benchSnap != null;
		}
		if (_stageFieldSnapshots.TryGetValue(unit, out var stageSaved))
		{
			stageSaved.Items = new List<int>(items);
			var home = FindPlacement(player.SnapshotDeployedUnits, d => d.HexRow == stageSaved.HexRow && d.HexCol == stageSaved.HexCol);
			if (home != null) home.Items = new List<int>(items);
			var liveHome = FindPlacement(player.DeployedUnits, d => d.HexRow == stageSaved.HexRow && d.HexCol == stageSaved.HexCol);
			if (liveHome != null) liveHome.Items = new List<int>(items);
			return true;
		}
		if (_unitItemSnapshots.TryGetValue(unit, out var stableSaved))
		{
			stableSaved.Items = new List<int>(items);
			if (stableSaved.BenchSlot < 0)
			{
				var snapDeployed = FindPlacement(player.SnapshotDeployedUnits, d => d.HexRow == stableSaved.HexRow && d.HexCol == stableSaved.HexCol);
				if (snapDeployed != null) snapDeployed.Items = new List<int>(items);
			}
			var currentList = stableSaved.BenchSlot >= 0 ? player.BenchUnits : player.DeployedUnits;
			var current = currentList.FirstOrDefault(d => d.UnitName == stableSaved.UnitName && d.StarLevel == stableSaved.StarLevel
				&& (stableSaved.BenchSlot >= 0 ? d.BenchSlot == stableSaved.BenchSlot : d.HexRow == stableSaved.HexRow && d.HexCol == stableSaved.HexCol));
			if (current != null) current.Items = new List<int>(items);
			if (stableSaved.BenchSlot >= 0) SyncBenchItemMirror(player.Id, unit, stableSaved.BenchSlot, items);
			return true;
		}
		var deployed = FindPlacement(player.SnapshotDeployedUnits, d => d.HexRow == unit.HexCoord.X && d.HexCol == unit.HexCoord.Y);
		var liveDeployed = FindPlacement(player.DeployedUnits, d => d.HexRow == unit.HexCoord.X && d.HexCol == unit.HexCoord.Y);
		var bench = FindPlacement(player.SnapshotBenchUnits, d => d.BenchSlot == unit.BenchSlotIndex);
		var liveBench = FindPlacement(player.BenchUnits, d => d.BenchSlot == unit.BenchSlotIndex);
		if (unit.CurrentState == UnitState.OnField && deployed == null && liveDeployed == null)
		{
			deployed = FindUniquePlacement(player.SnapshotDeployedUnits);
			liveDeployed = FindUniquePlacement(player.DeployedUnits);
		}
		else if (unit.CurrentState == UnitState.Benched && bench == null && liveBench == null)
		{
			bench = FindUniquePlacement(player.SnapshotBenchUnits);
			liveBench = FindUniquePlacement(player.BenchUnits);
		}
		if (deployed != null) deployed.Items = new List<int>(items);
		if (liveDeployed != null) liveDeployed.Items = new List<int>(items);
		if (bench != null) bench.Items = new List<int>(items);
		if (liveBench != null) liveBench.Items = new List<int>(items);
		if (unit.CurrentState == UnitState.Benched && unit.BenchSlotIndex >= 0)
			SyncBenchItemMirror(player.Id, unit, unit.BenchSlotIndex, items);
		bool updatedSnapshot = (unit.CurrentState == UnitState.OnField && deployed != null) || (unit.CurrentState == UnitState.Benched && bench != null);
		return updatedSnapshot;

		void SyncBenchItemMirror(int ownerId, UnitBase edited, int slot, List<int> syncedItems)
		{
			var homeUnit = GetBoard(ownerId)?.PlayerBench?.Call("get_unit_at_slot", slot).AsGodotObject() as UnitBase;
			if (homeUnit != null && homeUnit != edited && GodotObject.IsInstanceValid(homeUnit) && homeUnit.OwningPlayerNumber == ownerId)
				homeUnit.Stats.SetEquippedItems(syncedItems);
			if (HasDeployedVisitorBench(ownerId))
			{
				var hostBoard = GetBoard(GetMatchForPlayer(ownerId)?.HostPlayerId ?? 0);
				var visitorUnit = hostBoard?.EnemyBench?.Call("get_unit_at_slot", slot).AsGodotObject() as UnitBase;
				if (visitorUnit != null && visitorUnit != edited && GodotObject.IsInstanceValid(visitorUnit) && visitorUnit.OwningPlayerNumber == ownerId)
					visitorUnit.Stats.SetEquippedItems(syncedItems);
			}
		}

		UnitPlacementData FindPlacement(List<UnitPlacementData> list, Func<UnitPlacementData, bool> locationMatch) =>
			list?.FirstOrDefault(d => d.UnitName == unit.UnitName && d.StarLevel == unit.Stats.star_lv && locationMatch(d));
		UnitPlacementData FindUniquePlacement(List<UnitPlacementData> list)
		{
			var matches = list?.Where(d => d.UnitName == unit.UnitName && d.StarLevel == unit.Stats.star_lv).Take(2).ToArray();
			return matches?.Length == 1 ? matches[0] : null;
		}
	}

	public bool TryGetUnitItemAddress(UnitBase unit, out Vector2I hex, out int benchSlot)
	{
		hex = new Vector2I(-1, -1);
		benchSlot = -1;
		if (!GodotObject.IsInstanceValid(unit) || unit.IsQueuedForDeletion()) return false;
		if (unit.CurrentState == UnitState.Benched && unit.BenchSlotIndex >= 0)
		{
			benchSlot = unit.BenchSlotIndex;
			return true;
		}
		if (_stageFieldSnapshots.TryGetValue(unit, out var saved))
		{
			hex = new Vector2I(saved.HexRow, saved.HexCol);
			return true;
		}
		if (_unitItemSnapshots.TryGetValue(unit, out saved) && saved.BenchSlot < 0)
		{
			hex = new Vector2I(saved.HexRow, saved.HexCol);
			return true;
		}
		if (unit.CurrentState == UnitState.OnField && unit.HexCoord.X >= 0 && unit.HexCoord.Y >= 0)
		{
			hex = unit.HexCoord;
			return true;
		}
		return false;
	}

	public UnitBase ResolveUnitItemAddress(int owner, Vector2I hex, int benchSlot)
	{
		if (benchSlot < 0)
		{
			foreach (var (unit, saved) in _stageFieldSnapshots)
				if (GodotObject.IsInstanceValid(unit) && !unit.IsQueuedForDeletion() && unit.OwningPlayerNumber == owner
					&& saved.HexRow == hex.X && saved.HexCol == hex.Y) return unit;
			foreach (var (unit, saved) in _unitItemSnapshots)
				if (GodotObject.IsInstanceValid(unit) && !unit.IsQueuedForDeletion() && unit.OwningPlayerNumber == owner
					&& saved.HexRow == hex.X && saved.HexCol == hex.Y) return unit;
			if (IsInCombatRound)
			{
				var match = GetMatchForPlayer(owner);
				var board = match != null ? GetBoard(match.HostPlayerId) : GetBoard(owner);
				bool visitor = match != null && match.VisitorPlayerId == owner;
				var field = visitor ? board?.EnemyHexField : board?.PlayerHexField;
				int column = visitor ? 8 - hex.Y : hex.Y;
				var live = field?.Call("get_unit_at_hex", hex.X, column).AsGodotObject() as UnitBase;
				if (live?.OwningPlayerNumber == owner) return live;
			}
			return null;
		}
		return null;
	}

	public void ReturnStageVisitorsHome()
	{
		if (!IsInCombatRound) return;
		bool localReturning = IsPlayerVisitorInMatch(LocalPlayerId) && GetPlayer(LocalPlayerId)?.IsAlive == true;
		UnitDragController.Instance?.CancelDrag();
		foreach (var match in CurrentMatches)
		{
			if (match.IsGhostMatch || match.VisitorPlayerId <= 0) continue;
			var host = GetBoard(match.HostPlayerId);
			var home = GetBoard(match.VisitorPlayerId);
			var visitor = GetPlayer(match.VisitorPlayerId);
			if (host == null || home == null || visitor?.IsAlive != true) continue;

			foreach (var (unit, saved) in _stageFieldSnapshots)
			{
				if (!GodotObject.IsInstanceValid(unit) || unit.IsQueuedForDeletion()
					|| unit.BoardId != host.BoardId || unit.OwningPlayerNumber != visitor.Id) continue;
				host.EnemyHexField.Call("unplace_unit", saved.HexRow, 8 - saved.HexCol);
				unit.ReparentForStage(home.UnitsContainer);
				unit.BoardId = home.BoardId;
				unit.IsEnemyUnit = false;
				unit.HexCoord = new Vector2I(saved.HexRow, saved.HexCol);
				home.PlayerHexField.Call("place_unit", saved.HexRow, saved.HexCol, unit);
				unit.RestingPosition = unit.GlobalPosition;
				unit.SetFacingNorth();
			}
			home.MoveStageBench(host.EnemyBench, home.PlayerBench, visitor.Id, visiting: false);
			host.ClearVisitorModel();
			host.UpdateModels(false, GetPlayer(match.HostPlayerId), null, _playerAvatar);
			home.UpdateModels(false, visitor, null, _playerAvatar);
			host.UpdateGoldInterest(GetPlayer(match.HostPlayerId), null);
			home.UpdateGoldInterest(visitor, null);
		}
		IsInCombatRound = false;
		if (localReturning)
		{
			ReturnHome(immediate: true);
            MoveAvatarToScoutedBoard(LocalPlayerId, forceReset: true);
		}
		else
		{
			UpdateCameraForCurrentPOV(immediate: true);
			MoveAvatarToScoutedBoard(CurrentScoutedPlayerId, forceReset: false);
		}
	}

	public void ClearStageFieldSnapshots() => _stageFieldSnapshots.Clear();

	public static bool IsLivingStageUnit(UnitBase unit) =>
		GodotObject.IsInstanceValid(unit) && !unit.IsQueuedForDeletion()
			&& unit.CurrentState == UnitState.OnField && !unit.Stats.IsDead;

	public (int Home, int Visitor) GetLivingStageSides(int boardId)
	{
		int home = 0;
		int visitor = 0;
		var units = UnitBase.GetUnitsForBoard(boardId);
		for (int i = 0; i < units.Count; i++)
		{
			if (!IsLivingStageUnit(units[i])) continue;
			if (units[i].IsEnemyUnit) visitor++;
			else home++;
		}
		return (home, visitor);
	}

	public void ResolveStageCombatResults(MoeChess.Combat.MatchRoundDefinition round)
	{
		_resolvingStageResults = true;
		_coalescePlayerDataChanges = true;
		try
		{
			foreach (var match in CurrentMatches)
			{
				if (match.IsFinished) continue;
				var (home, visitor) = GetLivingStageSides(match.HostPlayerId);
				var outcome = StageOutcomeEvaluator.EvaluateMatch(new BoardSideTally(home, visitor),
					match.HostPlayerId, match.VisitorPlayerId, match.IsGhostMatch, round.Stage, round.IncludesPvp);
				match.WinnerPlayerId = outcome.WinnerPlayerId;
				bool realVisitor = match.VisitorPlayerId > 0 && !match.IsGhostMatch;
				match.DamageDealt = outcome.HomeDamage + outcome.VisitorDamage;
				match.IsFinished = true;
				ApplyStageResult(match.HostPlayerId, outcome.HomeWon, outcome.HomeDamage, round.IncludesPvp);
				if (realVisitor) ApplyStageResult(match.VisitorPlayerId, outcome.VisitorWon, outcome.VisitorDamage, round.IncludesPvp);
			}
		}
		finally
		{
			_coalescePlayerDataChanges = false;
			_resolvingStageResults = false;
			FlushPlayerDataChanges();
		}
	}

	private void ApplyStageResult(int playerId, bool won, int damage, bool affectsStreak)
	{
		var player = GetPlayer(playerId);
		if (player == null || !player.IsAlive) return;
		if (affectsStreak)
		{
			if (won || damage > 0) UpdatePlayerStreak(playerId, won);
			else player.Streak = 0;
		}
		if (won) player.Gold += MoeChess.Combat.StageRoundRules.WinnerGoldBonus;
		if (damage > 0) ApplyRoundDamage(playerId, damage);
		NetworkManager.Instance?.BroadcastPlayerStats(playerId);
	}

	internal void PrepareStageRound(MatchRoundDefinition round, bool awardEconomy, bool awardGold)
	{
		bool opening = round.Phase == MatchStagePhase.Opening;
		var openingUnit = opening ? RollSharedOpeningUnit() : null;
		foreach (var player in _players.Values)
		{
			if (!player.IsAlive) continue;
			bool isComputer = player.Id != LocalPlayerId && !player.IsHuman && !player.IsDisconnected;
			if (round.Round == 1 && isComputer) player.AddXp(Random.Shared.Next(4, 9) * 2);
			if (awardEconomy)
			{
				if (awardGold)
				{
					var income = player.CalculateRoundIncome(wonRound: false);
					player.Gold += income.baseIncome + income.interest;
				}
				player.AddXp(MoeChess.Combat.StageRoundRules.RoundExperience);
				player.ResetRoundCounters();
			}

			if (openingUnit != null) GrantOpeningUnit(player, openingUnit);
			if (!opening && isComputer) FillComputerField(player);
			if (!awardEconomy && openingUnit == null) continue;
			GameplayEvents.EmitBoardStateChanged(player.Id);
			TakeBoardSnapshot(player.Id);
			if (awardEconomy) NetworkManager.Instance?.BroadcastPlayerStats(player.Id);
		}
	}

	private UnitData RollSharedOpeningUnit()
	{
		var candidates = UnitRegistry.GetAll().Where(unit => unit.Cost is 1 or 2 && !string.IsNullOrEmpty(unit.ScenePath)).ToList();
		int playerCount = _players.Values.Count(player => player.IsAlive);
		var network = NetworkManager.Instance;
		while (candidates.Count > 0)
		{
			int index = Random.Shared.Next(candidates.Count);
			var unit = candidates[index];
			if (network == null || network.TryTakeShopCopies(unit.Name, playerCount)) return unit;
			candidates.RemoveAt(index);
		}
		return null;
	}

	private void GrantOpeningUnit(PlayerData player, UnitData unit)
	{
		var board = GetBoard(player.Id);
		int slot = board?.PlayerBench?.Call("find_empty_slot").AsInt32() ?? -1;
		if (slot < 0)
		{
			if (NetworkManager.Instance is { IsHost: true } network) network.ReturnUnitToPool(unit.Name);
			return;
		}

		SyncPlayerDataFromBoard(player.Id);
		player.Bench(unit.Id, unit.Name, 1, slot);
		board.DeployHomeUnits(player);
		SynergyManager.MarkDirty(player.Id);
	}

	private void FillComputerField(PlayerData player)
	{
		var board = GetBoard(player.Id);
		if (board?.PlayerHexField == null) return;

		SyncPlayerDataFromBoard(player.Id);
		if (player.DeployedUnits.Count >= player.MaxFieldUnits) return;

		var scene = GetTree().CurrentScene ?? GetTree().Root;
		while (player.DeployedUnits.Count < player.MaxFieldUnits)
		{
			int missing = player.MaxFieldUnits - player.DeployedUnits.Count;
			player.DeployRandom(Random.Shared, missing, missing);
			board.DeployHomeUnits(player);
			// A successful upgrade resyncs the board and can free more field slots.
			if (!UnitLevelManager.CheckAndCombine(scene, player.Id)) break;
		}
		SynergyManager.MarkDirty(player.Id);
	}

	public void ShowStageResults(float time)
	{
		IsCombatActive = false;
		IsPostCombatPhase = true;
		PostCombatTimer = time;
		foreach (var player in _players.Values)
		{
			if (player.IsAlive) player.State = PlayerLifecycleState.PostCombat;
		}
		EmitSignal(SignalName.CombatPhaseChanged, "PostCombat");
		EmitPlayersUpdated();
	}

	public void ShowStagePlanning()
	{
		IsInCombatRound = false;
		IsCombatActive = false;
		IsPostCombatPhase = false;
		AreEnemiesDecided = false;
		foreach (var player in _players.Values)
		{
			if (player.IsAlive) player.State = PlayerLifecycleState.Planning;
		}
		EmitSignal(SignalName.CombatPhaseChanged, "Preparation");
		EmitPlayersUpdated();
	}
}
