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
			saved.PermanentBonuses = live.PermanentBonuses;
			saved.KeyedPermanentBonuses = live.KeyedPermanentBonuses;
			saved.PermanentStatuses = live.PermanentStatuses;
		}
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
		}
		else
		{
			UpdateCameraForCurrentPOV(immediate: true);
			MoveAvatarToScoutedBoard(CurrentScoutedPlayerId);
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
				bool homeWon = home > 0 && visitor == 0;
				bool visitorWon = visitor > 0 && home == 0;
				match.WinnerPlayerId = homeWon ? match.HostPlayerId : visitorWon ? match.VisitorPlayerId : 0;
				bool realVisitor = match.VisitorPlayerId > 0 && !match.IsGhostMatch;
				int baseDamage = round.Stage * 2;
				int homeDamage = visitorWon && round.IncludesPvp ? baseDamage + visitor * 2 : 0;
				int visitorDamage = homeWon && realVisitor && round.IncludesPvp ? baseDamage + home * 2 : 0;
				match.DamageDealt = homeDamage + visitorDamage;
				match.IsFinished = true;
				ApplyStageResult(match.HostPlayerId, homeWon, homeDamage, round.IncludesPvp);
				if (realVisitor) ApplyStageResult(match.VisitorPlayerId, visitorWon, visitorDamage, round.IncludesPvp);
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
		if (player.DeployedUnits.Count >= player.Level) return;

		var scene = GetTree().CurrentScene ?? GetTree().Root;
		while (player.DeployedUnits.Count < player.Level)
		{
			int missing = player.Level - player.DeployedUnits.Count;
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
