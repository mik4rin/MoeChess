// Central combat tuning values (identical to the literals they replace).
public static class CombatTuning
{
	// Combat loop cadence & global simulation tick rate
	public const float SimulationTickRate = 30.0f;
	public const float DecisionTickInterval = 1.0f / SimulationTickRate; // 30 FPS (33.33ms) for unit decision tick rate
	public const float SimulationTickInterval = DecisionTickInterval;
	public const float SlowTickInterval = 0.35f;
	public const float StepDuration = 0.35f;

	// Retargeting / repathing
	public const int UnreachableRetargetChecks = 3; // retries needed before re-targeting ("cannot reach within 3 retries")
	public const int IdleTicksPerRetry = 3;         // a retry registers only after 3 consecutive idle slow ticks
	public const float RepathCooldownBlocked = 0.5f;
	public const float RepathCooldownAllyMoving = 0.15f;

	// Initial dispatch spreading
	public const int InitialTargetSlack = 3;    // initial picks may be up to 3 hexes farther than the nearest enemy
	public const int CongestionDetourSteps = 3; // extra detour steps marking a target congested

	// Hex pathfinding (A*)
	public const float PathStepCost = 1.0f;
	public const float PathAllySurcharge = 1.0f;
	public const float PathHeuristicTieBreak = 1.001f;
	public const float PathDetourFlatBonus = 5.0f;
	public const float PathDetourMultiplier = 2.2f;

	// Attack timing
	public const float AttackSpeedFloor = 0.20f;
	public const float AttackSpeedCap = 25.00f;
	public const float ChillAttackSpeedMultiplier = 0.70f;
	public const float DefaultWindupPercent = 0.3f;
	public const float DefaultDamagePointRatio = 0.35f;
	public const float MinDamagePointRatio = 0.05f;
	public const float MaxDamagePointRatio = 0.95f;
	public const float DefaultCastDuration = 0.8f;

	// Movement / projectiles
	public const float MinMoveSpeed = 1.0f;
	public const float UniformMoveSpeed = 5.0f; // Single movement speed for every unit (design: constant MS)
	public const float HexWidth = 1.732f;
	public const float DefaultProjectileSpeed = 18.0f;

	// Mana
	public const int DefaultManaGainPerAttack = 10;

	// Death visuals
	public const float DeathFadeDelay = 0.65f; // Delay in seconds after death animation starts before fade triggers
	public const float DeathFadeDuration = 1.5f; // head-to-feet dissolve time in seconds
}


// Global toggle for baseline vs optimized regression testing.
public static class OptimizationConfig
{
	// True enables runtime optimizations; false runs baseline paths.
	public static bool Enabled { get; set; } = true;
}
