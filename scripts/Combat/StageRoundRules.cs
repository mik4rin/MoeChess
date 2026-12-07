using System;

namespace MoeChess.Combat
{
	public enum MatchStagePhase
	{
		Opening,
		EarlyGame,
		MidGame,
		LateGame
	}

	public enum MatchRoundType
	{
		Pvp,
		NeutralEnemies,
		AugmentSelection,
		Carousel,
		SpecialEvent
	}

	public enum MatchRoundPhase
	{
		Inactive,
		Planning,
		Transition,
		Combat,
		Overtime,
		Results
	}

	public readonly record struct MatchRoundDefinition(
		int Stage,
		int Round,
		MatchStagePhase Phase,
		MatchRoundType RoundType,
		int NeutralEnemyCount,
		bool IncludesPvp,
		int PlanningTimeBonusSeconds)
	{
		public bool IncludesAugmentSelection => IncludesPvp && RoundType == MatchRoundType.AugmentSelection;
		public bool IncludesSpecialEvent => RoundType == MatchRoundType.SpecialEvent;
		public bool IncludesCarousel => RoundType == MatchRoundType.Carousel;
		public float NeutralStartingHealthFraction => Phase == MatchStagePhase.Opening ? Round switch
		{
			1 => 0.05f,
			2 => 0.20f,
			3 => 0.35f,
			_ => 1f
		} : 1f;
	}

	public static class StageRoundRules
	{
		public const float PlanningDurationSeconds = 15f;
		public const float TransitionDurationSeconds = 5f;
		public const float CombatDurationSeconds = 30f;
		public const float CombatOvertimeDurationSeconds = 15f;
		public const float ResultsDurationSeconds = 5f;
		public const int RoundExperience = 2;
		public const int WinnerGoldBonus = 1;

		public static MatchRoundDefinition GetRound(int stage, int round)
		{
			if (stage < 1) throw new ArgumentOutOfRangeException(nameof(stage));
			if (round < 1 || round > 7) throw new ArgumentOutOfRangeException(nameof(round));

			var phase = GetStagePhase(stage);
			if (stage == 1)
			{
				if (round > 3) throw new ArgumentOutOfRangeException(nameof(round));
				return new MatchRoundDefinition(stage, round, phase, MatchRoundType.NeutralEnemies,
					round + 1, false, 0);
			}

			if (stage == 2)
			{
				return round switch
				{
					1 => Pvp(stage, round, phase, MatchRoundType.AugmentSelection, 30),
					4 => Event(stage, round, phase, MatchRoundType.Carousel, 0),
					7 => Neutral(stage, round, phase, 5),
					_ => Pvp(stage, round, phase)
				};
			}

			if (stage is 3 or 4)
			{
				return round switch
				{
					2 => Pvp(stage, round, phase, MatchRoundType.AugmentSelection, 30),
					4 => Event(stage, round, phase, MatchRoundType.SpecialEvent, 30),
					7 => Neutral(stage, round, phase, 5),
					_ => Pvp(stage, round, phase)
				};
			}

			return round == 7
				? Neutral(stage, round, phase, 5)
				: Pvp(stage, round, phase);
		}

		public static MatchStagePhase GetStagePhase(int stage)
		{
			if (stage < 1) throw new ArgumentOutOfRangeException(nameof(stage));
			return stage switch
			{
				1 => MatchStagePhase.Opening,
				2 => MatchStagePhase.EarlyGame,
				3 => MatchStagePhase.MidGame,
				_ => MatchStagePhase.LateGame
			};
		}

		public static (int Stage, int Round) GetNextRound(int stage, int round)
		{
			var current = GetRound(stage, round);
			return round == (stage == 1 ? 3 : 7) ? (stage + 1, 1) : (current.Stage, current.Round + 1);
		}

		private static MatchRoundDefinition Pvp(
			int stage,
			int round,
			MatchStagePhase phase,
			MatchRoundType type = MatchRoundType.Pvp,
			int planningBonusSeconds = 0) =>
			new(stage, round, phase, type, 0, true, planningBonusSeconds);

		private static MatchRoundDefinition Neutral(
			int stage,
			int round,
			MatchStagePhase phase,
			int enemyCount) =>
			new(stage, round, phase, MatchRoundType.NeutralEnemies, enemyCount, false, 0);

		private static MatchRoundDefinition Event(
			int stage,
			int round,
			MatchStagePhase phase,
			MatchRoundType type,
			int planningBonusSeconds) =>
			new(stage, round, phase, type, 0, false, planningBonusSeconds);
	}
}

