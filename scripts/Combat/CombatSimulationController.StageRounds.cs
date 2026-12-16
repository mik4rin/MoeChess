using System.Collections.Generic;
using Godot;
using MoeChess.Shards;
using MoeChess.Combat;
using MoeChess.Network;

public partial class CombatSimulationController
{
    public void SkipOngoingRoundTimer()
    {
        if (IsStageNetworkClient()) return;
        if (IsStageLoopActive)
        {
            switch (_stagePhase)
            {
                case MatchRoundPhase.Planning: _stagePlanningTime = 0f; break;
                case MatchRoundPhase.Transition: _countdownTimer = 0f; break;
                case MatchRoundPhase.Combat:
                case MatchRoundPhase.Overtime: StartStageResults(hasCombat: true); break;
                case MatchRoundPhase.Results: _postCombatTimer = 0f; break;
            }
            RefreshStageStatus();
            GameChatLog.Log($"[DEBUG] Skipped {_stagePhase} timer.");
        }
        else if (_isSimulating)
        {
            if (!_isCombatPhase && !_isPostCombatPhase) _countdownTimer = 0f;
            else if (_isCombatPhase) EndCombatToPostCombatPhase();
            else if (_isPostCombatPhase) _postCombatTimer = 0f;
            GameChatLog.Log("[DEBUG] Skipped ongoing simulation timer.");
        }
    }

	private const float ReturnHomeTimeRemaining = 3f;
	private MatchRoundDefinition _stageRound;
	private MatchRoundPhase _stagePhase;
	private float _stagePlanningTime;
	private bool _stageBoardsRestored;
	private Button _stageStartButton;
	private Label _stageStatusLabel;
	private int _stageStatusSecond = -1;
	private readonly Dictionary<int, BoardSideTally> _stageBoardTallies = new();

	public bool IsStageLoopActive => _stagePhase != MatchRoundPhase.Inactive;
	public bool IsStageBoardRestored => _stageBoardsRestored;
	public bool IsOpeningStage => IsStageLoopActive && _stageRound.Phase == MatchStagePhase.Opening;
	public bool AreStageFieldsLocked => IsStageLoopActive && _stagePhase != MatchRoundPhase.Planning;
	public MatchRoundDefinition StageRound => _stageRound;
	public MatchRoundPhase StagePhase => _stagePhase;
	public float StagePhaseTime => _stagePhase switch
	{
		MatchRoundPhase.Planning => _stagePlanningTime,
		MatchRoundPhase.Transition => _countdownTimer,
		MatchRoundPhase.Combat or MatchRoundPhase.Overtime => _combatTimer,
		MatchRoundPhase.Results => _postCombatTimer,
		_ => 0f
	};

	private void BuildStageControls(StyleBox normalStyle, StyleBox hoverStyle, StyleBox pressedStyle)
	{
		_stageStartButton = new Button
		{
			Name = "StageLoopStartButton",
			Text = "START STAGE 1-1",
			FocusMode = Control.FocusModeEnum.None,
			Position = new Vector2(25, 104),
			CustomMinimumSize = new Vector2(164, 45)
		};
		_stageStartButton.AddThemeStyleboxOverride("normal", normalStyle);
		_stageStartButton.AddThemeStyleboxOverride("hover", hoverStyle);
		_stageStartButton.AddThemeStyleboxOverride("pressed", pressedStyle);
		_stageStartButton.Pressed += StartStageLoop;
		_canvasLayer.AddChild(_stageStartButton);

		_stageStatusLabel = new Label
		{
			Name = "StageRoundStatus",
			HorizontalAlignment = HorizontalAlignment.Center,
			MouseFilter = Control.MouseFilterEnum.Ignore,
			OffsetTop = 58f,
			OffsetBottom = 98f,
			Visible = false
		};
		_stageStatusLabel.SetAnchorsPreset(Control.LayoutPreset.TopWide, true);
		_stageStatusLabel.AddThemeFontSizeOverride("font_size", 22);
		_stageStatusLabel.AddThemeConstantOverride("outline_size", 8);
		_canvasLayer.AddChild(_stageStatusLabel);
	}

	public void StartStageLoop()
	{
		var pm = PlayerManager.Instance;
		if (_isSimulating || pm == null || IsStageNetworkClient()) return;
		pm.InitializeStageMatch();
		BeginStagePlanning(StageRoundRules.GetRound(1, 1), awardEconomy: false);
	}

	private void BeginStagePlanning(MatchRoundDefinition round, bool awardEconomy)
	{
		bool awardGold = _stageRound.IncludesPvp || _stageRound.NeutralEnemyCount > 0;
		_stageRound = round;
		_stageBoardsRestored = false;
		_isSimulating = true;
		_currentMode = SimulationMode.PvpTest;
		_isCombatPhase = false;
		_isPostCombatPhase = false;
		_stagePlanningTime = StageRoundRules.PlanningDurationSeconds + round.PlanningTimeBonusSeconds;
		SetStagePhase(MatchRoundPhase.Planning, combine: false);
		SetProcess(true);

		var pm = PlayerManager.Instance;
		pm.ShowStagePlanning();
		pm.GenerateRoundMatches(pm.CurrentRound);
		if (!IsOpeningStage) CombineStageUnits();
		pm.PrepareStageRound(round, awardEconomy, awardGold);
		if (IsOpeningStage) CombineStageUnits();
		if (awardEconomy) ShardService.Instance?.OnPlanningRoundStarted(round);
		if (round.IncludesShardSelection) ShardService.Instance?.BeginShardSelectionRound(round);

		var network = NetworkManager.Instance;
		network?.BroadcastStagePlanning(pm.CurrentRound, round.Stage, round.Round, _stagePlanningTime);
		if (network?.IsConnectedToGame == true)
		{
			if (awardEconomy)
			{
				foreach (var player in pm.GetAllPlayers())
					network.BroadcastPlayerBoard(player.Id, force: true);
			}
			network.HostRefreshShopsForRound();
			if (awardEconomy) network.ResyncDesyncedCombatPeers();
			else network.SyncFullGameStateToAll();
		}
		else if (MoeChess.UI.ShopUI.Instance is { } shop)
		{
			if (!awardEconomy) shop.ApplyOfferingsFromData(System.Array.Empty<string>(), null, locked: false);
			if (!shop.IsLocked) shop.RerollShop(free: true);
		}
	}

	private bool ProcessStagePlanning(float dt, bool isNetworkClient)
	{
		if (_stagePhase != MatchRoundPhase.Planning) return false;
		_stagePlanningTime = Mathf.Max(0f, _stagePlanningTime - dt);
		RefreshStageStatus();
		if (isNetworkClient || _stagePlanningTime > 0f) return true;

		UnitDragController.Instance?.CancelDrag();
		ShardService.Instance?.ForceResolveAllPending();
		CombineStageUnits();
		if (!_stageRound.IncludesPvp && _stageRound.NeutralEnemyCount == 0)
		{
			StartStageResults(hasCombat: false);
			return true;
		}

		_countdownTimer = StageRoundRules.TransitionDurationSeconds;
		_countdownSyncTimer = 0f;
		SetStagePhase(MatchRoundPhase.Transition, combine: false);
		PlayerManager.Instance.StartCombatRound();
		CombineStageUnits();
		UpdateButtonText();
		return true;
	}

	private void EvaluateStageCombatTick()
	{
		var pm = PlayerManager.Instance;
		if (pm == null) return;
		_stageBoardTallies.Clear();
		bool ongoing = false;
		foreach (var match in pm.CurrentMatches)
		{
			if (!_stageBoardTallies.TryGetValue(match.HostPlayerId, out var tally))
			{
				var (home, visitor) = pm.GetLivingStageSides(match.HostPlayerId);
				tally = new BoardSideTally(home, visitor);
				_stageBoardTallies[match.HostPlayerId] = tally;
			}
			if (tally.IsOngoing)
			{
				ongoing = true;
				continue;
			}

			if (!tally.HomeWon && !tally.VisitorWon) continue;
			var units = UnitBase.GetUnitsForBoard(match.HostPlayerId);
			for (int i = 0; i < units.Count; i++)
			{
				var unit = units[i];
				if (PlayerManager.IsLivingStageUnit(unit) && unit.IsEnemyUnit == tally.VisitorWon)
					unit.CombatAI?.DeclareVictory();
			}
		}

		long combatTicks = (long)(StageRoundRules.CombatDurationSeconds * CombatTuning.SimulationTickRate);
		long overtimeTicks = (long)(StageRoundRules.CombatOvertimeDurationSeconds * CombatTuning.SimulationTickRate);
		if (ongoing && CurrentTick == combatTicks)
		{
			_combatTimer = StageRoundRules.CombatOvertimeDurationSeconds;
			SetStagePhase(MatchRoundPhase.Overtime);
			foreach (var unit in _deterministicUnits)
			{
				if (PlayerManager.IsLivingStageUnit(unit))
					unit.CombatAI?.SpeedUpCurrentAttackForOvertime();
			}
		}

		long endTick = _stagePhase == MatchRoundPhase.Overtime ? combatTicks + overtimeTicks : combatTicks;
		_combatTimer = Mathf.Max(0f, (endTick - CurrentTick) * SimulationTickInterval);
		if ((!ongoing || CurrentTick >= endTick) && !IsStageNetworkClient())
			StartStageResults(hasCombat: true);
	}

	private void StartStageResults(bool hasCombat)
	{
		_isCombatPhase = false;
		_isPostCombatPhase = true;
		_postCombatTimer = StageRoundRules.ResultsDurationSeconds;
		SetStagePhase(MatchRoundPhase.Results, combine: false);
		if (hasCombat)
		{
			PlayerManager.Instance.ResolveStageCombatResults(_stageRound);
			StopStageCombatActions();
		}
		PlayerManager.Instance.ShowStageResults(_postCombatTimer);
		CombineStageUnits();
		NetworkManager.Instance?.BroadcastStageResults(hasCombat);
	}

	private void StopStageCombatActions()
	{
		MoeChess.Combat.Determinism.CombatTickScheduler.Clear();
		CombatProjectile.ClearAll();
		VFX.FinishCombatVfx(GetTree(), holdRoundAuras: true);
		foreach (var unit in UnitBase.AllUnits)
		{
			if (GodotObject.IsInstanceValid(unit) && !unit.IsQueuedForDeletion() && unit.CurrentState == UnitState.OnField)
			{
				unit.CombatAI?.StopCombat(preserveVictory: true, finishRound: false);
				unit.SetProcess(false);
			}
		}
	}

	private void CleanupStageCombat()
	{
		VFX.FinishCombatVfx(GetTree());
		SynergyManager.UnlockCombatSynergies();
		var units = UnitBase.AllUnits;
		for (int i = 0; i < units.Count; i++)
		{
			var unit = units[i];
			if (!GodotObject.IsInstanceValid(unit) || unit.IsQueuedForDeletion() || unit.CurrentState != UnitState.OnField)
				continue;
			unit.CombatAI?.StopCombat(preserveVictory: true);
			unit.ClearTempBuffs();
			foreach (var status in unit.PermanentStatuses)
				unit.Stats.AddStatus(status, float.PositiveInfinity);
		}
	}

	private void ProcessStageResults(float dt, bool isNetworkClient)
	{
		_postCombatTimer = Mathf.Max(0f, _postCombatTimer - dt);
		var pm = PlayerManager.Instance;
		pm.PostCombatTimer = _postCombatTimer;
		if (!_stageBoardsRestored && _postCombatTimer <= ReturnHomeTimeRemaining)
		{
			_stageBoardsRestored = true;
			pm.ReturnStageVisitorsHome();
		}
		RefreshStageStatus();
		if (isNetworkClient || _postCombatTimer > 0f) return;

		FinishStageBoards();
		pm.CheckGameOver();
		if (pm.IsGameOver)
		{
			ResetStageLoop();
			NetworkManager.Instance?.BroadcastStageFinished();
			return;
		}

		pm.CurrentRound++;
		var next = StageRoundRules.GetNextRound(_stageRound.Stage, _stageRound.Round);
		BeginStagePlanning(StageRoundRules.GetRound(next.Stage, next.Round), awardEconomy: true);
	}

	public void SyncStagePlanningFromNetwork(int absoluteRound, int stage, int round, float time)
	{
		var pm = PlayerManager.Instance;
		if (IsStageLoopActive) FinishStageBoards();
		pm.CurrentRound = absoluteRound;
		pm.IsPostCombatPhase = false;
		_stageBoardsRestored = false;
		_stageRound = StageRoundRules.GetRound(stage, round);
		_stagePlanningTime = time;
		_currentMode = SimulationMode.PvpTest;
		_isSimulating = true;
		_isCombatPhase = false;
		_isPostCombatPhase = false;
		SetProcess(true);
		SetStagePhase(MatchRoundPhase.Planning, combine: false);
		pm.ShowStagePlanning();
		pm.GenerateRoundMatches(absoluteRound);
	}

	public void SyncStageResultsFromNetwork(bool hasCombat)
	{
		_isCombatPhase = false;
		_isPostCombatPhase = true;
		_postCombatTimer = StageRoundRules.ResultsDurationSeconds;
		SetStagePhase(MatchRoundPhase.Results, combine: false);
		if (hasCombat)
		{
			StopStageCombatActions();
		}
		PlayerManager.Instance.ShowStageResults(_postCombatTimer);
	}

	public void SyncStageSnapshot(int stage, int round, MatchRoundPhase phase, float time, bool boardsRestored)
	{
		if (phase == MatchRoundPhase.Inactive)
		{
			if (IsStageLoopActive) ResetStageLoop();
			return;
		}

		_stageRound = StageRoundRules.GetRound(stage, round);
		_stagePlanningTime = time;
		_countdownTimer = time;
		_combatTimer = time;
		_postCombatTimer = time;
		_stageBoardsRestored = boardsRestored;
		_isSimulating = true;
		_currentMode = SimulationMode.PvpTest;
		_isCombatPhase = phase is MatchRoundPhase.Combat or MatchRoundPhase.Overtime;
		_isPostCombatPhase = phase == MatchRoundPhase.Results;
		SetProcess(true);
		SetStagePhase(phase, combine: false);
	}

	public void ResetStageLoop()
	{
		ShardService.Instance?.Clear();
		if (IsStageLoopActive && PlayerManager.Instance is { IsInCombatRound: true } pm)
		{
			StopStageCombatActions();
			CleanupStageCombat();
			pm.ReturnStageVisitorsHome();
			pm.RestoreAllBoardsFromSnapshot();
		}
		else if (IsStageLoopActive)
		{
			FinishStageBoards();
		}
		_isSimulating = false;
		_isCombatPhase = false;
		_isPostCombatPhase = false;
		_currentMode = SimulationMode.None;
		SetStagePhase(MatchRoundPhase.Inactive, combine: false);
		MoeChess.UI.ShopUI.Instance?.RefreshEconomyState();
		SetProcess(false);
		UpdateButtonText();
	}

	private void FinishStageBoards()
	{
		var pm = PlayerManager.Instance;
		if (pm == null) return;
		if (pm.IsPostCombatPhase && _stagePhase == MatchRoundPhase.Results
			&& (_stageRound.IncludesPvp || _stageRound.NeutralEnemyCount > 0))
		{
			CleanupStageCombat();
			pm.SaveStageUnitProgression();
			pm.ReturnStageVisitorsHome();
			pm.RestoreAllBoardsFromSnapshot();
		}
		pm.IsPostCombatPhase = false;
	}

	private void SetStagePhase(MatchRoundPhase phase, bool combine = true)
	{
		bool wasCombat = _stagePhase is MatchRoundPhase.Combat or MatchRoundPhase.Overtime;
		bool isCombat = phase is MatchRoundPhase.Combat or MatchRoundPhase.Overtime;
		if (wasCombat != isCombat || phase == MatchRoundPhase.Inactive) _stageBoardTallies.Clear();
		_stagePhase = phase;
		_stageStatusSecond = -1;
		RefreshStageStatus();
		if (combine) CombineStageUnits();
	}

	private void CombineStageUnits()
	{
		if (!IsStageNetworkClient())
			UnitLevelManager.CheckAndCombineAllPlayers(GetTree().CurrentScene ?? GetTree().Root);
		MoeChess.UI.ShopUI.Instance?.RefreshEconomyState();
	}

	private void RefreshStageStatus()
	{
		if (_stageStatusLabel == null) return;
		bool active = IsStageLoopActive;
		_stageStatusLabel.Visible = active;
		_dummyButton.Disabled = active;
		_simulateButton.Disabled = active;
		_stageStartButton.Visible = !_isSimulating && !IsStageNetworkClient();
		if (!active) return;

		int second = Mathf.CeilToInt(StagePhaseTime);
		if (second == _stageStatusSecond) return;
		_stageStatusSecond = second;
		string phaseName = _stageRound.Phase switch
		{
			MatchStagePhase.Opening => "Opening Phase",
			MatchStagePhase.EarlyGame => "Early Game Phase",
			MatchStagePhase.MidGame => "Mid Game Phase",
			_ => "Late Game Phase"
		};
		string roundName = _stageRound.RoundType switch
		{
			MatchRoundType.NeutralEnemies => $"{_stageRound.NeutralEnemyCount} Neutral Enemies",
			MatchRoundType.ShardSelection => "Shard Selection + PvP",
			MatchRoundType.Carousel => "Carousel (placeholder)",
			MatchRoundType.SpecialEvent => "Special Event (placeholder)",
			_ => "PvP"
		};
		string status = _stagePhase.ToString();
		var pm = PlayerManager.Instance;
		if (_isCombatPhase && pm?.GetMatchForPlayer(pm.LocalPlayerId) is { } match)
		{
			if (!_stageBoardTallies.TryGetValue(match.HostPlayerId, out var tally))
			{
				var (home, visitor) = pm.GetLivingStageSides(match.HostPlayerId);
				tally = new BoardSideTally(home, visitor);
			}
			if (tally.IsStandby) status = $"Standby ({status})";
		}
		_stageStatusLabel.Text = $"Stage {_stageRound.Stage}-{_stageRound.Round}   {phaseName}   |   {roundName}   |   {status} {second}s";
	}

	private static bool IsStageNetworkClient() =>
		NetworkManager.Instance is { IsConnectedToGame: true, IsHost: false };
}
