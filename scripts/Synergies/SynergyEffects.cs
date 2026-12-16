using System;
using System.Collections.Generic;
using Godot;

// Combat context for synergy handlers (player, tier, unit queries).
public sealed class SynergyContext
{
	public int PlayerId { get; }
	public int BoardId { get; }
	public SynergyStatus Status { get; }
	public SynergyDefinition Definition => Status?.Definition;
	public string SynergyId { get; }
	public int ActiveTier => Status?.ActiveTier ?? 0;
	public int Count => Status?.CurrentOnHexCount ?? 0;
	public object CustomData { get; set; }

	public int ActiveBreakpoint
	{
		get
		{
			var bps = Definition?.Breakpoints;
			if (bps == null || ActiveTier <= 0 || ActiveTier > bps.Length) return 0;
			return bps[ActiveTier - 1];
		}
	}

	public IReadOnlyList<UnitBase> SynergyUnits { get; }
	public IReadOnlyList<UnitBase> TeamUnits { get; }
	public IReadOnlyList<UnitBase> EnemyUnits { get; }

	public SynergyContext(
		int playerId,
		SynergyStatus status,
		IReadOnlyList<UnitBase> synergyUnits,
		IReadOnlyList<UnitBase> teamUnits,
		IReadOnlyList<UnitBase> enemyUnits,
		int boardId = 0)
	{
		PlayerId = playerId;
		BoardId = boardId;
		Status = status;
		SynergyId = SynergyTable.NormalizeId(status?.Definition?.Id ?? "");
		SynergyUnits = synergyUnits ?? Array.Empty<UnitBase>();
		TeamUnits = teamUnits ?? Array.Empty<UnitBase>();
		EnemyUnits = enemyUnits ?? Array.Empty<UnitBase>();
	}

	// Dynamic breakpoint value queries
	public float GetStat(int index = 1) => Definition?.GetBonusStatValue(index, ActiveTier) ?? 0f;
	public float GetEffect(int index = 1) => Definition?.GetBonusEffectValue(index, ActiveTier) ?? 0f;

	// Shortcut methods with arguments targeting SynergyUnits or TeamUnits
	public void ApplySynergyStat(string statName, float amount, float duration = -1f) =>
		SynergyEffects.ApplyStat(SynergyUnits, statName, amount, duration);

	public void ApplySynergyPercentStat(string statName, float percent, float duration = -1f) =>
		SynergyEffects.ApplyPercentStat(SynergyUnits, statName, percent, duration);

	public void ApplyTeamStat(string statName, float amount, float duration = -1f) =>
		SynergyEffects.ApplyStat(TeamUnits, statName, amount, duration);

	public void ApplyTeamPercentStat(string statName, float percent, float duration = -1f) =>
		SynergyEffects.ApplyPercentStat(TeamUnits, statName, percent, duration);

	public void RestoreSynergyMana(float amount) =>
		SynergyEffects.RestoreMana(SynergyUnits, amount);

	public void HealSynergyPercentMaxHp(float percent) =>
		SynergyEffects.HealPercentMaxHp(SynergyUnits, percent);

	public void HealTeamPercentMaxHp(float percent) =>
		SynergyEffects.HealPercentMaxHp(TeamUnits, percent);

	public void ApplySynergyShield(float amount, float duration = -1f) =>
		SynergyEffects.ApplyShield(SynergyUnits, amount, duration);

	public void ApplyTeamShield(float amount, float duration = -1f) =>
		SynergyEffects.ApplyShield(TeamUnits, amount, duration);

	public void ApplySynergyDamageReduction(float percent, float duration = -1f) =>
		SynergyEffects.ApplyDamageReduction(SynergyUnits, percent, duration);

	public void ApplyTeamDamageReduction(float percent, float duration = -1f) =>
		SynergyEffects.ApplyDamageReduction(TeamUnits, percent, duration);

	public void ApplySynergyOmnivamp(float percent, float duration = -1f) =>
		SynergyEffects.ApplyOmnivamp(SynergyUnits, percent, duration);

	public void ApplyTeamOmnivamp(float percent, float duration = -1f) =>
		SynergyEffects.ApplyOmnivamp(TeamUnits, percent, duration);

	public void ApplySynergyRange(int hexes, float duration = -1f) =>
		SynergyEffects.ApplyRange(SynergyUnits, hexes, duration);

	// VFX & Visual Effect Helpers (Option #2)

	public void PlaySynergyVfx(
		string vfx,
		string attachment = "origin",
		VfxOptions options = null) =>
		PlayOnUnits(SynergyUnits, vfx, attachment, options);

	public void PlaySynergyVfx(string vfx, VfxOptions options) =>
		PlaySynergyVfx(vfx, options?.Attachment ?? "origin", options);

	public void PlayTeamVfx(
		string vfx,
		string attachment = "origin",
		VfxOptions options = null) =>
		PlayOnUnits(TeamUnits, vfx, attachment, options);

	public void PlayTeamVfx(string vfx, VfxOptions options) =>
		PlayTeamVfx(vfx, options?.Attachment ?? "origin", options);

	public void PlayOnUnits(
		IEnumerable<UnitBase> units,
		string vfx,
		string attachment = "chest",
		VfxOptions options = null)
	{
		if (units == null || string.IsNullOrWhiteSpace(vfx)) return;
		var baseOpts = options ?? new VfxOptions();
		string effAttachment = !string.IsNullOrWhiteSpace(baseOpts.Attachment) ? baseOpts.Attachment : attachment;
		var opts = baseOpts with { Attachment = effAttachment };

		foreach (var u in units)
		{
			if (u != null && GodotObject.IsInstanceValid(u) && !u.IsDead)
			{
				VFX.PlayOnUnit(u, vfx, opts);
			}
		}
	}

	public SpecialEffect PlayOnUnit(
		UnitBase unit,
		string vfx,
		VfxOptions options) => VFX.PlayOnUnit(unit, vfx, options);

	public SpecialEffect PlayOnUnit(
		UnitBase unit,
		string vfx,
		string attachment = "chest",
		VfxOptions options = null)
	{
		if (unit == null || !GodotObject.IsInstanceValid(unit)) return null;
		var baseOpts = options ?? new VfxOptions();
		string effAttachment = !string.IsNullOrWhiteSpace(baseOpts.Attachment) ? baseOpts.Attachment : attachment;
		var opts = baseOpts with { Attachment = effAttachment };
		return VFX.PlayOnUnit(unit, vfx, opts);
	}

	public void PlayOnUnit(
		string vfx,
		string attachment = "origin",
		VfxOptions options = null) => PlaySynergyVfx(vfx, attachment, options);

	public ProjectileEffect SpawnProjectile(VfxOptions options) => VFX.SpawnProjectile(options);

	public ProjectileEffect SpawnProjectile(
		Node3D source,
		Node3D target,
		string vfx,
		string sourceAttachment = "weapon",
		string targetAttachment = "chest",
		float speed = 18.0f,
		float arcHeight = 0.0f,
		Vector3? scale = null,
		Color? color = null,
		Action<Node3D> onHit = null,
		VfxOptions options = null)
	{
		if (source == null || target == null || string.IsNullOrWhiteSpace(vfx)) return null;

		var baseOpts = options ?? new VfxOptions();
		string startAtt = !string.IsNullOrWhiteSpace(baseOpts.SourceAttachment) ? baseOpts.SourceAttachment : sourceAttachment;
		string targetAtt = !string.IsNullOrWhiteSpace(baseOpts.TargetAttachment) ? baseOpts.TargetAttachment : targetAttachment;

		var opts = baseOpts with
		{
			Vfx = vfx,
			Source = source,
			Target = target,
			TargetLocked = baseOpts.TargetLocked ?? true,
			SourceAttachment = startAtt,
			TargetAttachment = targetAtt,
			ProjectileSpeed = baseOpts.ProjectileSpeed ?? speed,
			ArcHeight = baseOpts.ArcHeight ?? arcHeight,
			Scale = baseOpts.Scale ?? scale,
			Color = baseOpts.Color ?? color,
			Parent = baseOpts.Parent ?? source.GetParent() ?? target.GetParent()
		};

		var proj = VFX.SpawnProjectile(opts);
		if (proj != null && onHit != null)
		{
			proj.HitTarget += onHit;
		}
		return proj;
	}

	public ProjectileEffect FireProjectile(
		UnitBase source,
		UnitBase target,
		string vfx,
		VfxOptions options = null) => VFX.FireProjectile(source, target, vfx, options);

	public void SpawnSynergyProjectiles(
		Node3D target,
		string vfx,
		string sourceAttachment = "weapon",
		string targetAttachment = "chest",
		float speed = 18.0f,
		float arcHeight = 0.0f,
		Vector3? scale = null,
		Color? color = null,
		Action<Node3D> onHit = null,
		VfxOptions options = null)
	{
		if (target == null || string.IsNullOrWhiteSpace(vfx)) return;
		for (int i = 0; i < SynergyUnits.Count; i++)
		{
			var u = SynergyUnits[i];
			if (u != null && GodotObject.IsInstanceValid(u) && !u.IsDead)
			{
				SpawnProjectile(u, target, vfx, sourceAttachment, targetAttachment, speed, arcHeight, scale, color, onHit, options);
			}
		}
	}

	public void SpawnProjectilesToSynergy(
		Node3D source,
		string vfx,
		string sourceAttachment = "weapon",
		string targetAttachment = "chest",
		float speed = 18.0f,
		float arcHeight = 0.0f,
		Vector3? scale = null,
		Color? color = null,
		Action<Node3D> onHit = null,
		VfxOptions options = null)
	{
		if (source == null || string.IsNullOrWhiteSpace(vfx)) return;
		for (int i = 0; i < SynergyUnits.Count; i++)
		{
			var u = SynergyUnits[i];
			if (u != null && GodotObject.IsInstanceValid(u) && !u.IsDead)
			{
				SpawnProjectile(source, u, vfx, sourceAttachment, targetAttachment, speed, arcHeight, scale, color, onHit, options);
			}
		}
	}

	// Spatial & Positional Selectors
	public Vector2I GetHexCoord(UnitBase unit) => SynergyEffects.GetUnitHexCoord(unit);

	public IReadOnlyList<UnitBase> GetAdjacentAllies(UnitBase unit, int radius = 1)
	{
		if (unit == null) return Array.Empty<UnitBase>();
		var from = SynergyEffects.GetUnitHexCoord(unit);
		if (from.X < 0) return Array.Empty<UnitBase>();
		var list = new List<UnitBase>();
		for (int i = 0; i < TeamUnits.Count; i++)
		{
			var u = TeamUnits[i];
			if (u == null || u == unit || u.Stats == null || u.Stats.IsDead) continue;
			var to = SynergyEffects.GetUnitHexCoord(u);
			if (to.X >= 0 && HexBattleGrid.HexDistance(from, to) <= radius) list.Add(u);
		}
		return list;
	}

	public IReadOnlyList<UnitBase> GetUnitsInHexRadius(Vector2I centerHex, int radius)
	{
		if (centerHex.X < 0 || radius <= 0) return Array.Empty<UnitBase>();
		var list = new List<UnitBase>();
		for (int i = 0; i < TeamUnits.Count; i++)
		{
			var u = TeamUnits[i];
			if (u == null || u.Stats == null || u.Stats.IsDead) continue;
			var hex = SynergyEffects.GetUnitHexCoord(u);
			if (hex.X >= 0 && HexBattleGrid.HexDistance(centerHex, hex) <= radius) list.Add(u);
		}
		return list;
	}

	public UnitBase GetWeakestAlly()
	{
		UnitBase weakest = null;
		float minHp = float.MaxValue;
		for (int i = 0; i < TeamUnits.Count; i++)
		{
			var u = TeamUnits[i];
			if (u == null || u.Stats == null || u.Stats.IsDead) continue;
			float hp = u.Stats.health_current;
			if (weakest == null || hp < minHp || (Mathf.IsEqualApprox(hp, minHp) && u.NetworkInstanceId < weakest.NetworkInstanceId))
			{
				minHp = hp;
				weakest = u;
			}
		}
		return weakest;
	}

	public UnitBase GetStrongestSynergyUnit()
	{
		UnitBase strongest = null;
		float maxPower = -1f;
		for (int i = 0; i < SynergyUnits.Count; i++)
		{
			var u = SynergyUnits[i];
			if (u == null || u.Stats == null || u.Stats.IsDead) continue;
			float power = u.Stats.star_lv * 1000f + u.Stats.atk_dmg + u.Stats.ap;
			if (power > maxPower)
			{
				maxPower = power;
				strongest = u;
			}
		}
		return strongest;
	}

	public UnitBase GetLowestHpEnemy()
	{
		UnitBase lowest = null;
		float minHp = float.MaxValue;
		for (int i = 0; i < EnemyUnits.Count; i++)
		{
			var e = EnemyUnits[i];
			if (e == null || e.Stats == null || e.Stats.IsDead) continue;
			if (e.Stats.health_current < minHp)
			{
				minHp = e.Stats.health_current;
				lowest = e;
			}
		}
		return lowest;
	}

	public UnitBase GetHighestHpEnemy()
	{
		UnitBase highest = null;
		float maxHp = -1f;
		for (int i = 0; i < EnemyUnits.Count; i++)
		{
			var e = EnemyUnits[i];
			if (e == null || e.Stats == null || e.Stats.IsDead) continue;
			if (e.Stats.health_current > maxHp)
			{
				maxHp = e.Stats.health_current;
				highest = e;
			}
		}
		return highest;
	}

	public IReadOnlyList<UnitBase> GetFrontlineAllies()
	{
		var list = new List<UnitBase>();
		for (int i = 0; i < TeamUnits.Count; i++)
		{
			var u = TeamUnits[i];
			if (u == null || u.Stats == null || u.Stats.IsDead) continue;
			var hex = SynergyEffects.GetUnitHexCoord(u);
			if (hex.X < 0) continue;
			bool isFrontline = hex.X >= 4 ? hex.X <= 5 : hex.X >= 2;
			if (isFrontline) list.Add(u);
		}
		return list;
	}

	public IReadOnlyList<UnitBase> GetBacklineAllies()
	{
		var list = new List<UnitBase>();
		for (int i = 0; i < TeamUnits.Count; i++)
		{
			var u = TeamUnits[i];
			if (u == null || u.Stats == null || u.Stats.IsDead) continue;
			var hex = SynergyEffects.GetUnitHexCoord(u);
			if (hex.X < 0) continue;
			bool isBackline = hex.X >= 4 ? hex.X >= 6 : hex.X <= 1;
			if (isBackline) list.Add(u);
		}
		return list;
	}
}

// Engine activating dynamic breakpoint buffs for traits and origins.
public static class SynergyEffects
{
	private sealed class PeriodicTicker
	{
		public string SynergyId;
		public float Interval;
		public float Elapsed;
		public Action<SynergyContext> Handler;
		public SynergyContext Context;
		public int ErrorCount;
	}

	private static readonly Dictionary<string, List<Action<SynergyContext>>> _combatStartHandlers = new(StringComparer.OrdinalIgnoreCase);
	private static readonly Dictionary<string, List<(float interval, Action<SynergyContext> handler)>> _periodicHandlers = new(StringComparer.OrdinalIgnoreCase);
	private static readonly Dictionary<string, List<Action<SynergyContext, UnitBase>>> _allyDeathHandlers = new(StringComparer.OrdinalIgnoreCase);
	private static readonly Dictionary<string, List<Action<SynergyContext, UnitBase>>> _enemyDeathHandlers = new(StringComparer.OrdinalIgnoreCase);
	private static readonly Dictionary<string, List<Action<SynergyContext, UnitBase, UnitBase, DamageType, float, bool, DamageSource>>> _damageDealtHandlers = new(StringComparer.OrdinalIgnoreCase);
	private static readonly Dictionary<string, List<Action<SynergyContext, UnitBase, UnitBase, DamageType, float, bool, DamageSource>>> _damageTakenHandlers = new(StringComparer.OrdinalIgnoreCase);
	private static readonly Dictionary<string, List<(float threshold, string stackKey, Action<SynergyContext, UnitBase> handler)>> _healthThresholdHandlers = new(StringComparer.OrdinalIgnoreCase);
	private static readonly Dictionary<string, List<Action<SynergyContext, UnitBase, AbilityData, UnitBase, List<UnitBase>>>> _abilityCastHandlers = new(StringComparer.OrdinalIgnoreCase);
	private static readonly Dictionary<string, List<Action<SynergyContext, UnitBase, AbilityData, UnitBase, List<UnitBase>>>> _abilityCastFinishedHandlers = new(StringComparer.OrdinalIgnoreCase);
	private static readonly Dictionary<string, List<Action<SynergyContext, UnitBase, UnitBase, bool>>> _takedownHandlers = new(StringComparer.OrdinalIgnoreCase);

	private static readonly List<SynergyContext> _activeContexts = new();
	private static readonly Dictionary<int, List<SynergyContext>> _activeContextsByBoard = new();
	private static readonly List<PeriodicTicker> _activeTickers = new();
	private static bool _eventsSubscribed;
	private static bool _defaultsRegistered;

	static SynergyEffects()
	{
		EnsureDefaultsRegistered();
	}

	// DEVELOPER REGISTRATION API

	public static void RegisterCombatStart(string synergyId, Action<SynergyContext> handler)
	{
		if (string.IsNullOrEmpty(synergyId) || handler == null) return;
		string id = SynergyTable.NormalizeId(synergyId);
		if (!_combatStartHandlers.TryGetValue(id, out var list))
		{
			list = new List<Action<SynergyContext>>();
			_combatStartHandlers[id] = list;
		}
		list.Add(handler);
	}

	public static void RegisterPeriodic(string synergyId, float intervalSeconds, Action<SynergyContext> handler)
	{
		if (string.IsNullOrEmpty(synergyId) || handler == null || intervalSeconds <= 0f) return;
		string id = SynergyTable.NormalizeId(synergyId);
		if (!_periodicHandlers.TryGetValue(id, out var list))
		{
			list = new List<(float interval, Action<SynergyContext> handler)>();
			_periodicHandlers[id] = list;
		}
		list.Add((intervalSeconds, handler));
	}

	public static void RegisterOnAllyDeath(string synergyId, Action<SynergyContext, UnitBase> handler)
	{
		if (string.IsNullOrEmpty(synergyId) || handler == null) return;
		string id = SynergyTable.NormalizeId(synergyId);
		if (!_allyDeathHandlers.TryGetValue(id, out var list))
		{
			list = new List<Action<SynergyContext, UnitBase>>();
			_allyDeathHandlers[id] = list;
		}
		list.Add(handler);
	}

	public static void RegisterOnEnemyDeath(string synergyId, Action<SynergyContext, UnitBase> handler)
	{
		if (string.IsNullOrEmpty(synergyId) || handler == null) return;
		string id = SynergyTable.NormalizeId(synergyId);
		if (!_enemyDeathHandlers.TryGetValue(id, out var list))
		{
			list = new List<Action<SynergyContext, UnitBase>>();
			_enemyDeathHandlers[id] = list;
		}
		list.Add(handler);
	}

	public static void RegisterOnDamageDealt(string synergyId, Action<SynergyContext, UnitBase, UnitBase, DamageType, float, bool, DamageSource> handler)
	{
		if (string.IsNullOrEmpty(synergyId) || handler == null) return;
		string id = SynergyTable.NormalizeId(synergyId);
		if (!_damageDealtHandlers.TryGetValue(id, out var list))
		{
			list = new List<Action<SynergyContext, UnitBase, UnitBase, DamageType, float, bool, DamageSource>>();
			_damageDealtHandlers[id] = list;
		}
		list.Add(handler);
	}

	public static void RegisterOnDamageDealt(string synergyId, Action<SynergyContext, UnitBase, UnitBase, DamageType, float, bool> handler)
	{
		if (handler == null) return;
		RegisterOnDamageDealt(synergyId, (ctx, src, tgt, type, amt, crit, _) => handler(ctx, src, tgt, type, amt, crit));
	}

	public static void RegisterOnDamageTaken(string synergyId, Action<SynergyContext, UnitBase, UnitBase, DamageType, float, bool, DamageSource> handler)
	{
		if (string.IsNullOrEmpty(synergyId) || handler == null) return;
		string id = SynergyTable.NormalizeId(synergyId);
		if (!_damageTakenHandlers.TryGetValue(id, out var list))
		{
			list = new List<Action<SynergyContext, UnitBase, UnitBase, DamageType, float, bool, DamageSource>>();
			_damageTakenHandlers[id] = list;
		}
		list.Add(handler);
	}

	public static void RegisterOnDamageTaken(string synergyId, Action<SynergyContext, UnitBase, UnitBase, DamageType, float, bool> handler)
	{
		if (handler == null) return;
		RegisterOnDamageTaken(synergyId, (ctx, tgt, src, type, amt, crit, _) => handler(ctx, tgt, src, type, amt, crit));
	}

	public static void RegisterOnHealthThreshold(string synergyId, float hpPercentThreshold, Action<SynergyContext, UnitBase> handler)
	{
		if (string.IsNullOrEmpty(synergyId) || handler == null || hpPercentThreshold <= 0f) return;
		string id = SynergyTable.NormalizeId(synergyId);
		if (!_healthThresholdHandlers.TryGetValue(id, out var list))
		{
			list = new List<(float threshold, string stackKey, Action<SynergyContext, UnitBase> handler)>();
			_healthThresholdHandlers[id] = list;
		}
		string stackKey = $"{id}_thresh_{hpPercentThreshold:F2}";
		list.Add((hpPercentThreshold, stackKey, handler));
	}

	public static void RegisterOnAbilityCast(string synergyId, Action<SynergyContext, UnitBase, AbilityData, UnitBase, List<UnitBase>> handler)
	{
		if (string.IsNullOrEmpty(synergyId) || handler == null) return;
		string id = SynergyTable.NormalizeId(synergyId);
		if (!_abilityCastHandlers.TryGetValue(id, out var list))
		{
			list = new List<Action<SynergyContext, UnitBase, AbilityData, UnitBase, List<UnitBase>>>();
			_abilityCastHandlers[id] = list;
		}
		list.Add(handler);
	}

	public static void RegisterOnAbilityCastFinished(string synergyId, Action<SynergyContext, UnitBase, AbilityData, UnitBase, List<UnitBase>> handler)
	{
		if (string.IsNullOrEmpty(synergyId) || handler == null) return;
		string id = SynergyTable.NormalizeId(synergyId);
		if (!_abilityCastFinishedHandlers.TryGetValue(id, out var list))
		{
			list = new List<Action<SynergyContext, UnitBase, AbilityData, UnitBase, List<UnitBase>>>();
			_abilityCastFinishedHandlers[id] = list;
		}
		list.Add(handler);
	}

	public static void RegisterOnTakedown(string synergyId, Action<SynergyContext, UnitBase, UnitBase, bool> handler)
	{
		if (string.IsNullOrEmpty(synergyId) || handler == null) return;
		string id = SynergyTable.NormalizeId(synergyId);
		if (!_takedownHandlers.TryGetValue(id, out var list))
		{
			list = new List<Action<SynergyContext, UnitBase, UnitBase, bool>>();
			_takedownHandlers[id] = list;
		}
		list.Add(handler);
	}

	// PARAMETERIZED EFFECT FUNCTIONS WITH ARGUMENTS

	public static void ApplyStat(UnitBase unit, string statName, float amount, float duration = -1f)
	{
		if (unit == null || !GodotObject.IsInstanceValid(unit) || unit.Stats == null || unit.Stats.IsDead) return;
		unit.AddTempStat(statName, amount, duration);
	}

	public static void ApplyStat(IEnumerable<UnitBase> units, string statName, float amount, float duration = -1f)
	{
		if (units == null) return;
		foreach (var u in units) ApplyStat(u, statName, amount, duration);
	}

	public static void ApplyPercentStat(UnitBase unit, string statName, float percent, float duration = -1f)
	{
		if (unit == null || !GodotObject.IsInstanceValid(unit) || unit.Stats == null || unit.Stats.IsDead) return;
		float amount = CalculateStatPercentAmount(unit, statName, percent);
		if (Math.Abs(amount) > 0.0001f)
			unit.AddTempStat(statName, amount, duration);
	}

	public static void ApplyPercentStat(IEnumerable<UnitBase> units, string statName, float percent, float duration = -1f)
	{
		if (units == null) return;
		foreach (var u in units) ApplyPercentStat(u, statName, percent, duration);
	}

	public static void RestoreMana(UnitBase unit, float amount)
	{
		if (unit == null || !GodotObject.IsInstanceValid(unit) || unit.Stats == null || unit.Stats.IsDead || amount <= 0f) return;
		unit.RestoreMana((int)Math.Round(amount));
	}

	public static void RestoreMana(IEnumerable<UnitBase> units, float amount)
	{
		if (units == null || amount <= 0f) return;
		int mana = (int)Math.Round(amount);
		foreach (var u in units)
		{
			if (u != null && GodotObject.IsInstanceValid(u) && u.Stats != null && !u.Stats.IsDead)
				u.RestoreMana(mana);
		}
	}

	public static void HealPercentMaxHp(UnitBase unit, float percent)
	{
		if (unit == null || !GodotObject.IsInstanceValid(unit) || unit.Stats == null || unit.Stats.IsDead || percent <= 0f) return;
		int heal = (int)Math.Round(unit.Stats.health_max * percent);
		if (heal > 0) unit.Heal(heal);
	}

	public static void HealPercentMaxHp(IEnumerable<UnitBase> units, float percent)
	{
		if (units == null || percent <= 0f) return;
		foreach (var u in units) HealPercentMaxHp(u, percent);
	}

	public static void DealTrueDamage(UnitBase source, UnitBase target, float amount)
	{
		if (target == null || !GodotObject.IsInstanceValid(target) || target.Stats == null || target.Stats.IsDead || amount <= 0f) return;
		target.TakeDamage(amount, DamageType.TrueDamage, source, false, DamageSource.Proc);
	}

	public static void ApplyStun(UnitBase target, float duration)
	{
		if (target == null || !GodotObject.IsInstanceValid(target) || target.Stats == null || target.Stats.IsDead || duration <= 0f) return;
		target.AddTempStatus("stun", duration);
	}

	public static void AddStatus(UnitBase target, string status, float duration)
	{
		if (target == null || !GodotObject.IsInstanceValid(target) || target.Stats == null || target.Stats.IsDead || duration <= 0f) return;
		target.AddTempStatus(status, duration);
	}

	public static void ApplyStackingEffect(UnitBase target, string stackKey, int maxStacks, Action<UnitBase, int> onMaxStacks)
	{
		if (target == null || !GodotObject.IsInstanceValid(target) || target.Stats == null || target.Stats.IsDead || string.IsNullOrEmpty(stackKey)) return;
		int current = (int)target.RoundStacks.GetValueOrDefault(stackKey, 0f) + 1;
		if (current >= maxStacks)
		{
			target.RoundStacks[stackKey] = 0f;
			onMaxStacks?.Invoke(target, current);
		}
		else
		{
			target.RoundStacks[stackKey] = current;
		}
	}

	public static void ApplyShield(UnitBase unit, float amount, float duration = -1f)
	{
		if (unit == null || !GodotObject.IsInstanceValid(unit) || unit.Stats == null || unit.Stats.IsDead || amount <= 0f) return;
		unit.AddShield(amount, duration);
	}

	public static void ApplyShield(IEnumerable<UnitBase> units, float amount, float duration = -1f)
	{
		if (units == null || amount <= 0f) return;
		foreach (var u in units) ApplyShield(u, amount, duration);
	}

	public static void ApplyDamageReduction(UnitBase unit, float percent, float duration = -1f)
	{
		if (unit == null || !GodotObject.IsInstanceValid(unit) || unit.Stats == null || unit.Stats.IsDead || percent <= 0f) return;
		unit.AddTempStat("damagereduction", percent, duration);
	}

	public static void ApplyDamageReduction(IEnumerable<UnitBase> units, float percent, float duration = -1f)
	{
		if (units == null || percent <= 0f) return;
		foreach (var u in units) ApplyDamageReduction(u, percent, duration);
	}

	public static void ApplyOmnivamp(UnitBase unit, float percent, float duration = -1f)
	{
		if (unit == null || !GodotObject.IsInstanceValid(unit) || unit.Stats == null || unit.Stats.IsDead || percent <= 0f) return;
		unit.AddTempStat("omnivamp", percent, duration);
	}

	public static void ApplyOmnivamp(IEnumerable<UnitBase> units, float percent, float duration = -1f)
	{
		if (units == null || percent <= 0f) return;
		foreach (var u in units) ApplyOmnivamp(u, percent, duration);
	}

	public static void ApplyRange(UnitBase unit, int bonusRangeHexes, float duration = -1f)
	{
		if (unit == null || !GodotObject.IsInstanceValid(unit) || unit.Stats == null || unit.Stats.IsDead || bonusRangeHexes == 0) return;
		unit.AddTempStat("range", bonusRangeHexes, duration);
	}

	public static void ApplyRange(IEnumerable<UnitBase> units, int bonusRangeHexes, float duration = -1f)
	{
		if (units == null || bonusRangeHexes == 0) return;
		foreach (var u in units) ApplyRange(u, bonusRangeHexes, duration);
	}

	public static void AddThornsRetaliate(UnitBase unit, float reflectPercent)
	{
		if (unit == null || !GodotObject.IsInstanceValid(unit) || reflectPercent <= 0f) return;
		CombatEvents.SubscribeUnitDamageTaken(unit, (attacker, type, amount, isCrit, source) =>
		{
			if (attacker == null || !GodotObject.IsInstanceValid(attacker) || attacker.Stats == null || attacker.Stats.IsDead) return;
			float reflectDmg = amount * reflectPercent;
			if (reflectDmg > 0f)
				attacker.TakeDamage(reflectDmg, DamageType.TrueDamage, unit, false, DamageSource.Reflect);
		});
	}

	public static void AddExecute(UnitBase unit, float thresholdPercent)
	{
		if (unit == null || !GodotObject.IsInstanceValid(unit) || thresholdPercent <= 0f) return;
		CombatEvents.SubscribeUnitDamageDealt(unit, (victim, type, amount, isCrit, source) =>
		{
			if (victim == null || !GodotObject.IsInstanceValid(victim) || victim.Stats == null || victim.Stats.IsDead) return;
			float hpRatio = (float)victim.Stats.health_current / victim.Stats.health_max;
			if (hpRatio <= thresholdPercent && victim.Stats.health_current > 0)
			{
				victim.TakeDamage(victim.Stats.health_max * 2f, DamageType.TrueDamage, unit, false, DamageSource.Ability);
			}
		});
	}

	public static void AddCheatDeath(UnitBase unit, float invulnSeconds, float healPercent)
	{
		if (unit is ChampionUnit champ)
		{
			bool used = false;
			champ.RegisterTrigger(UnitEvent.FatalDamage,
				ctx => !used && ctx.TriggerUnit == champ,
				ctx =>
				{
					used = true;
					ctx.PreventFatalDamage(1f);
					if (invulnSeconds > 0f) champ.AddTempStatus("invulnerable", invulnSeconds);
					if (healPercent > 0f && champ.Stats != null)
					{
						int heal = (int)Math.Round(champ.Stats.health_max * healPercent);
						champ.Heal(heal);
					}
				});
		}
	}

	public static void AddAura(UnitBase sourceUnit, int rangeHexes, Action<UnitBase> onTick)
	{
		if (sourceUnit == null || onTick == null || rangeHexes <= 0) return;
		sourceUnit.AddPeriodicAction(1.0f, () =>
		{
			if (sourceUnit.Stats == null || sourceUnit.Stats.IsDead) return;
			var center = GetUnitHexCoord(sourceUnit);
			if (center.X < 0) return;

			var all = UnitBase.AllUnits;
			for (int i = 0; i < all.Count; i++)
			{
				var u = all[i];
				if (u == null || !GodotObject.IsInstanceValid(u) || u.CurrentState != UnitState.OnField) continue;
				if (u.Stats == null || u.Stats.IsDead || u.BoardId != sourceUnit.BoardId || u.EffectivePlayerNumber != sourceUnit.EffectivePlayerNumber) continue;
				var hex = GetUnitHexCoord(u);
				if (hex.X >= 0 && HexBattleGrid.HexDistance(center, hex) <= rangeHexes)
				{
					onTick(u);
				}
			}
		});
	}

	public static Vector2I GetUnitHexCoord(UnitBase unit)
	{
		if (unit == null) return new Vector2I(-1, -1);
		if (unit.CombatAI != null && unit.CombatAI.CurrentGridCoord.X >= 0)
			return unit.CombatAI.CurrentGridCoord;
		return HexBattleGrid.Instance != null ? HexBattleGrid.Instance.WorldToGrid(unit.GlobalPosition, unit.BoardId) : new Vector2I(-1, -1);
	}

	public static bool UnitPossessesSynergy(UnitBase unit, string synergyId)
	{
		if (unit == null || unit.Stats == null || string.IsNullOrEmpty(synergyId)) return false;
		string norm = SynergyTable.NormalizeId(synergyId);

		if (unit.Stats.unit_origins != null)
		{
			for (int i = 0; i < unit.Stats.unit_origins.Length; i++)
			{
				if (SynergyTable.NormalizeId(unit.Stats.unit_origins[i]) == norm) return true;
			}
		}

		if (unit.Stats.unit_traits != null)
		{
			for (int i = 0; i < unit.Stats.unit_traits.Length; i++)
			{
				if (SynergyTable.NormalizeId(unit.Stats.unit_traits[i]) == norm) return true;
			}
		}

		var def = SynergyTable.Get(norm);
		if (def?.Units != null)
		{
			string canonical = UnitRegistry.Get(unit.UnitName)?.Name;
			for (int i = 0; i < def.Units.Length; i++)
			{
				if (string.Equals(def.Units[i], unit.UnitName, StringComparison.OrdinalIgnoreCase) ||
				    (!string.IsNullOrEmpty(canonical) && string.Equals(def.Units[i], canonical, StringComparison.OrdinalIgnoreCase)))
					return true;
			}
		}

		foreach (int id in unit.Stats.items)
		{
			var item = GameDatabase.GetItem(id);
			if (!string.IsNullOrWhiteSpace(item?.GrantsSynergy) && SynergyTable.NormalizeId(item.GrantsSynergy) == norm) return true;
		}
		return false;
	}

	// COMBAT LIFECYCLE HOOKS

	public static void OnCombatStart(IReadOnlyDictionary<int, List<SynergyStatus>> lockedStatuses)
	{
		EnsureDefaultsRegistered();
		OnCombatEnd();

		if (lockedStatuses == null || lockedStatuses.Count == 0) return;

		if (!_eventsSubscribed)
		{
			CombatEvents.OnUnitDied += HandleUnitDeath;
			CombatEvents.OnDamageDealt += HandleDamageDealt;
			CombatEvents.OnAbilityCast += HandleAbilityCast;
			CombatEvents.OnAbilityCastFinished += HandleAbilityCastFinished;
			CombatEvents.OnTakedown += HandleTakedown;
			_eventsSubscribed = true;
		}

		var boards = new SortedDictionary<int, List<UnitBase>>();
		foreach (var unit in UnitBase.AllUnits)
		{
			if (!GodotObject.IsInstanceValid(unit) || unit.IsQueuedForDeletion()
				|| unit.CurrentState != UnitState.OnField || unit.Stats.IsDead) continue;
			int boardId = unit.BoardId;
			if (!boards.TryGetValue(boardId, out var units))
			{
				units = new List<UnitBase>();
				boards[boardId] = units;
			}
			units.Add(unit);
		}

		foreach (var (boardId, units) in boards)
		{
			var playerIds = new SortedSet<int>();
			foreach (var unit in units) playerIds.Add(unit.EffectivePlayerNumber);
			foreach (int playerId in playerIds)
			{
				if (lockedStatuses.TryGetValue(playerId, out var statuses) && statuses?.Count > 0)
					StartBoardSynergies(boardId, playerId, statuses, units);
			}
		}
	}

	private static void StartBoardSynergies(int boardId, int playerId, List<SynergyStatus> statuses, List<UnitBase> units)
	{
		var teamUnits = new List<UnitBase>();
		var enemyUnits = new List<UnitBase>();

		foreach (var unit in units)
		{
			if (unit.EffectivePlayerNumber == playerId) teamUnits.Add(unit);
			else enemyUnits.Add(unit);
		}

		{
			for (int s = 0; s < statuses.Count; s++)
			{
				var status = statuses[s];
				if (!status.IsActive || status.Definition == null) continue;

				string id = SynergyTable.NormalizeId(status.Definition.Id);
				var synUnits = new List<UnitBase>();
				for (int t = 0; t < teamUnits.Count; t++)
				{
					if (UnitPossessesSynergy(teamUnits[t], id))
						synUnits.Add(teamUnits[t]);
				}

				var ctx = new SynergyContext(playerId, status, synUnits, teamUnits, enemyUnits, boardId);
				_activeContexts.Add(ctx);
				if (!_activeContextsByBoard.TryGetValue(boardId, out var boardCtxList))
				{
					boardCtxList = new List<SynergyContext>();
					_activeContextsByBoard[boardId] = boardCtxList;
				}
				boardCtxList.Add(ctx);

				if (_combatStartHandlers.TryGetValue(id, out var starts))
				{
					for (int h = 0; h < starts.Count; h++)
					{
						try { starts[h](ctx); }
						catch (Exception ex) { GD.PrintErr($"[SynergyEffects] CombatStart error in {id}: {ex.Message}"); }
					}
				}

				if (_periodicHandlers.TryGetValue(id, out var periodics))
				{
					for (int p = 0; p < periodics.Count; p++)
					{
						var (interval, handler) = periodics[p];
						_activeTickers.Add(new PeriodicTicker
						{
							SynergyId = id,
							Interval = interval,
							Elapsed = 0f,
							Handler = handler,
							Context = ctx
						});
					}
				}
			}
		}
	}

	public static void OnCombatTick(float dt)
	{
		if (_activeTickers.Count == 0 || dt <= 0f) return;

		for (int i = 0; i < _activeTickers.Count; i++)
		{
			var ticker = _activeTickers[i];
			ticker.Elapsed += dt;
			if (ticker.Elapsed >= ticker.Interval)
			{
				ticker.Elapsed -= ticker.Interval;
				try
				{
					ticker.Handler(ticker.Context);
					ticker.ErrorCount = 0;
				}
				catch (Exception ex)
				{
					GD.PrintErr($"[SynergyEffects] Ticker error in {ticker.SynergyId}: {ex.Message}");
					if (++ticker.ErrorCount >= 3)
					{
						GD.PrintErr($"[SynergyEffects] Disabling faulty ticker for {ticker.SynergyId} after 3 consecutive errors.");
						_activeTickers.RemoveAt(i);
						i--;
					}
				}
			}
		}
	}

	public static void OnCombatEnd()
	{
		_activeContexts.Clear();
		_activeContextsByBoard.Clear();
		_activeTickers.Clear();

		if (_eventsSubscribed)
		{
			CombatEvents.OnUnitDied -= HandleUnitDeath;
			CombatEvents.OnDamageDealt -= HandleDamageDealt;
			CombatEvents.OnAbilityCast -= HandleAbilityCast;
			CombatEvents.OnAbilityCastFinished -= HandleAbilityCastFinished;
			CombatEvents.OnTakedown -= HandleTakedown;
			_eventsSubscribed = false;
		}
	}

	// INTERNAL DISPATCH & EVENT LISTENERS

	private static void HandleUnitDeath(UnitBase deadUnit)
	{
		if (deadUnit == null || _activeContexts.Count == 0) return;
		if (!_activeContextsByBoard.TryGetValue(deadUnit.BoardId, out var boardContexts) || boardContexts.Count == 0) return;

		for (int i = 0; i < boardContexts.Count; i++)
		{
			var ctx = boardContexts[i];
			string id = ctx.SynergyId;
			bool isAlly = (deadUnit.EffectivePlayerNumber == ctx.PlayerId);

			if (isAlly)
			{
				if (_allyDeathHandlers.TryGetValue(id, out var allyHandlers))
				{
					for (int h = 0; h < allyHandlers.Count; h++)
					{
						try { allyHandlers[h](ctx, deadUnit); }
						catch (Exception ex) { GD.PrintErr($"[SynergyEffects] AllyDeath error in {id}: {ex.Message}"); }
					}
				}
			}
			else
			{
				if (_enemyDeathHandlers.TryGetValue(id, out var enemyHandlers))
				{
					for (int h = 0; h < enemyHandlers.Count; h++)
					{
						try { enemyHandlers[h](ctx, deadUnit); }
						catch (Exception ex) { GD.PrintErr($"[SynergyEffects] EnemyDeath error in {id}: {ex.Message}"); }
					}
				}
			}
		}
	}

	private static void HandleDamageDealt(UnitBase source, UnitBase target, DamageType type, float amount, bool isCrit, DamageSource sourceKind)
	{
		if (_activeContexts.Count == 0) return;

		IReadOnlyList<SynergyContext> contexts;
		if (source != null && target != null && source.BoardId != target.BoardId)
		{
			contexts = _activeContexts;
		}
		else
		{
			int boardId = target?.BoardId ?? source?.BoardId ?? 0;
			if (!_activeContextsByBoard.TryGetValue(boardId, out var boardContexts) || boardContexts.Count == 0) return;
			contexts = boardContexts;
		}

		for (int i = 0; i < contexts.Count; i++)
		{
			var ctx = contexts[i];
			string id = ctx.SynergyId;

			// Attacker side
			if (source != null && source.BoardId == ctx.BoardId && source.EffectivePlayerNumber == ctx.PlayerId)
			{
				if (_damageDealtHandlers.TryGetValue(id, out var dmgDealt))
				{
					for (int h = 0; h < dmgDealt.Count; h++)
					{
						try { dmgDealt[h](ctx, source, target, type, amount, isCrit, sourceKind); }
						catch (Exception ex) { GD.PrintErr($"[SynergyEffects] DamageDealt error in {id}: {ex.Message}"); }
					}
				}
			}

			// Victim side
			if (target != null && target.BoardId == ctx.BoardId && target.EffectivePlayerNumber == ctx.PlayerId)
			{
				if (_damageTakenHandlers.TryGetValue(id, out var dmgTaken))
				{
					for (int h = 0; h < dmgTaken.Count; h++)
					{
						try { dmgTaken[h](ctx, target, source, type, amount, isCrit, sourceKind); }
						catch (Exception ex) { GD.PrintErr($"[SynergyEffects] DamageTaken error in {id}: {ex.Message}"); }
					}
				}

				// Health threshold trigger check
				if (target.Stats != null && target.Stats.health_max > 0 && _healthThresholdHandlers.TryGetValue(id, out var threshList))
				{
					float hpRatio = (float)target.Stats.health_current / target.Stats.health_max;
					for (int h = 0; h < threshList.Count; h++)
					{
						var (threshold, stackKey, handler) = threshList[h];
						if (hpRatio <= threshold)
						{
							if (!target.RoundStacks.ContainsKey(stackKey))
							{
								target.RoundStacks[stackKey] = 1f;
								try { handler(ctx, target); }
								catch (Exception ex) { GD.PrintErr($"[SynergyEffects] Threshold error in {id}: {ex.Message}"); }
							}
						}
					}
				}
			}
		}
	}

	private static void HandleAbilityCast(UnitBase source, AbilityData ability, UnitBase target, List<UnitBase> affected)
	{
		if (source == null || _activeContexts.Count == 0 || _abilityCastHandlers.Count == 0) return;
		if (!_activeContextsByBoard.TryGetValue(source.BoardId, out var boardContexts) || boardContexts.Count == 0) return;

		for (int i = 0; i < boardContexts.Count; i++)
		{
			var ctx = boardContexts[i];
			if (source.EffectivePlayerNumber != ctx.PlayerId) continue;

			string id = ctx.SynergyId;
			if (_abilityCastHandlers.TryGetValue(id, out var handlers))
			{
				for (int h = 0; h < handlers.Count; h++)
				{
					try { handlers[h](ctx, source, ability, target, affected); }
					catch (Exception ex) { GD.PrintErr($"[SynergyEffects] AbilityCast error in {id}: {ex.Message}"); }
				}
			}
		}
	}

	private static void HandleAbilityCastFinished(UnitBase source, AbilityData ability, UnitBase target, List<UnitBase> affected)
	{
		if (source == null || _activeContexts.Count == 0 || _abilityCastFinishedHandlers.Count == 0) return;
		if (!_activeContextsByBoard.TryGetValue(source.BoardId, out var boardContexts) || boardContexts.Count == 0) return;

		for (int i = 0; i < boardContexts.Count; i++)
		{
			var ctx = boardContexts[i];
			if (source.EffectivePlayerNumber != ctx.PlayerId) continue;

			string id = ctx.SynergyId;
			if (_abilityCastFinishedHandlers.TryGetValue(id, out var handlers))
			{
				for (int h = 0; h < handlers.Count; h++)
				{
					try { handlers[h](ctx, source, ability, target, affected); }
					catch (Exception ex) { GD.PrintErr($"[SynergyEffects] AbilityCastFinished error in {id}: {ex.Message}"); }
				}
			}
		}
	}

	private static void HandleTakedown(UnitBase source, UnitBase victim, bool isKiller)
	{
		if (source == null || _activeContexts.Count == 0 || _takedownHandlers.Count == 0) return;

		IReadOnlyList<SynergyContext> contexts;
		if (victim != null && source.BoardId != victim.BoardId)
		{
			contexts = _activeContexts;
		}
		else
		{
			if (!_activeContextsByBoard.TryGetValue(source.BoardId, out var boardContexts) || boardContexts.Count == 0) return;
			contexts = boardContexts;
		}

		for (int i = 0; i < contexts.Count; i++)
		{
			var ctx = contexts[i];
			if (source.BoardId != ctx.BoardId || source.EffectivePlayerNumber != ctx.PlayerId) continue;

			string id = ctx.SynergyId;
			if (_takedownHandlers.TryGetValue(id, out var handlers))
			{
				for (int h = 0; h < handlers.Count; h++)
				{
					try { handlers[h](ctx, source, victim, isKiller); }
					catch (Exception ex) { GD.PrintErr($"[SynergyEffects] Takedown error in {id}: {ex.Message}"); }
				}
			}
		}
	}

	private static float CalculateStatPercentAmount(UnitBase unit, string statName, float percent)
	{
		if (unit?.Stats == null) return 0f;
		return statName.ToLowerInvariant().Replace("_", "") switch
		{
			"ad" or "atkdmg" or "attackdamage" => unit.Stats.atk_dmg * percent,
			"ap" or "abilitypower" => (unit.Stats.ap > 0 ? unit.Stats.ap : 100f) * percent,
			"armor" => unit.Stats.armor * percent,
			"mr" or "magicres" or "magicresist" => unit.Stats.magicres * percent,
			"hp" or "health" or "maxhp" or "healthmax" => unit.Stats.health_max * percent,
			"as" or "atkspd" or "attackspeed" => percent,
			"critch" or "critchance" => percent,
			"critdmg" or "critdamage" => percent,
			"shield" or "shieldcurrent" => unit.Stats.health_max * percent,
			"omnivamp" or "vamp" or "lifesteal" => percent,
			"damagereduction" or "dr" => percent,
			"dmgmultiplier" => percent,
			_ => percent
		};
	}

	// DEFAULT BUILT-IN TRAIT & ORIGIN REGISTRATIONS

	private static void EnsureDefaultsRegistered()
	{
		if (_defaultsRegistered) return;
		_defaultsRegistered = true;

		// 1. Knight: Bonus Armor per breakpoint (25 / 50 / 90)
		RegisterCombatStart("knight", ctx =>
		{
			ctx.ApplySynergyStat("armor", ctx.GetStat(1));
		});

		// 2. Bruiser: Bonus HP/AD per tier (+50% below 30% HP)
		RegisterCombatStart("bruiser", ctx =>
		{
			ctx.ApplySynergyStat("hp", ctx.GetStat(1));
			ctx.ApplySynergyStat("ad", ctx.GetStat(2));
		});
		RegisterOnHealthThreshold("bruiser", 0.30f, (ctx, unit) =>
		{
			if (unit == null || !UnitPossessesSynergy(unit, "bruiser")) return;
			unit.AddTempStat("hp", ctx.GetStat(1) * 0.50f, -1f);
			unit.AddTempStat("ad", ctx.GetStat(2) * 0.50f, -1f);
		});

		// 3. Fatalist: Bonus Crit Damage per breakpoint (15 / 30 / 55%)
		RegisterCombatStart("fatalist", ctx =>
		{
			ctx.ApplySynergyStat("critdmg", ctx.GetStat(1));
		});

		// 4. Mage: Periodic Mana restore per breakpoint (4 / 8 / 15)
		RegisterPeriodic("mage", 3.0f, ctx =>
		{
			ctx.RestoreSynergyMana(ctx.GetStat(1));
			ctx.PlaySynergyVfx("mana_gain", "origin", new VfxOptions
			{
				Duration = 1f,
				ScaleOnUnit = true,
				RotateWithUnit = false,
				BasisMode = EffectBasisMode.WorldFixed,
				TransitionType = "none"
			});
		});

		// 5. Hero: % AD/AP at start; heal % max HP on allied Hero death
		RegisterCombatStart("hero", ctx =>
		{
			ctx.ApplySynergyPercentStat("ad", ctx.GetStat(1));
			ctx.ApplySynergyPercentStat("ap", ctx.GetStat(1));
		});
		RegisterOnAllyDeath("hero", (ctx, deadUnit) =>
		{
			if (UnitPossessesSynergy(deadUnit, "hero"))
				ctx.HealSynergyPercentMaxHp(ctx.GetEffect(1));
		});

		// 6. Holy Grail: Bonus AD and AP per dead enemy (10 / 15 / 20%)
		RegisterOnEnemyDeath("holy_grail", (ctx, _) =>
		{
			ctx.ApplySynergyPercentStat("ad", ctx.GetStat(1));
			ctx.ApplySynergyPercentStat("ap", ctx.GetStat(1));
		});

		// 7. Spirit: Bonus stats per dead ally, doubled for last Spirit
		RegisterOnAllyDeath("spirit", (ctx, _) =>
		{
			float pct = ctx.GetStat(1);
			int aliveSpirits = 0;
			for (int i = 0; i < ctx.SynergyUnits.Count; i++)
			{
				if (ctx.SynergyUnits[i]?.Stats != null && !ctx.SynergyUnits[i].Stats.IsDead)
					aliveSpirits++;
			}
			if (aliveSpirits == 1) pct *= 2f;

			ctx.ApplySynergyPercentStat("ad", pct);
			ctx.ApplySynergyPercentStat("ap", pct);
			ctx.ApplySynergyPercentStat("armor", pct);
			ctx.ApplySynergyPercentStat("mr", pct);
		});

		// 8. Wild: Random buff every 10s for dynamic duration (5 / 8 / 10s)
		RegisterPeriodic("wild", 10.0f, ctx =>
		{
			float dur = ctx.GetEffect(2);
			int opt = MoeChess.Combat.Determinism.CombatRng.RandRange(
				(ulong)Math.Max(1, ctx.PlayerId),
				0x57494C44UL,
				(ulong)CombatSimulationController.CurrentTick,
				0,
				4);
			switch (opt)
			{
				case 0:
					ctx.ApplySynergyStat("ad", ctx.GetStat(1), dur);
					ctx.ApplySynergyStat("ap", ctx.GetStat(1), dur);
					break;
				case 1:
					ctx.ApplySynergyStat("armor", ctx.GetStat(2), dur);
					ctx.ApplySynergyStat("mr", ctx.GetStat(2), dur);
					break;
				case 2:
					ctx.ApplySynergyPercentStat("as", ctx.GetStat(3), dur);
					break;
				case 3:
					ctx.ApplySynergyStat("critch", ctx.GetStat(4), dur);
					break;
			}
		});

		// 9. Darkness: Ability hits stack Shock; 5 stacks deal true dmg + stun
		RegisterOnDamageDealt("darkness", (ctx, src, target, type, amount, isCrit, sourceKind) =>
		{
			if (src == null || sourceKind != DamageSource.Ability || !UnitPossessesSynergy(src, "darkness")) return;
			ApplyStackingEffect(target, "darkness_shock", 5, (tgt, _) =>
			{
				DealTrueDamage(src, tgt, ctx.GetEffect(1));
				ApplyStun(tgt, ctx.GetEffect(2));
			});
		});

		// 10. Master: Weakest ally becomes disciple and gains % AD/AP on casts
		RegisterCombatStart("master", ctx =>
		{
			var disciple = ctx.GetWeakestAlly();
			if (disciple?.Stats != null)
			{
				float baseAd = disciple.Stats.atk_dmg;
				float baseAp = disciple.Stats.ap > 0 ? disciple.Stats.ap : 100f;
				ctx.CustomData = (disciple, baseAd, baseAp);
			}
			else
			{
				ctx.CustomData = null;
			}
		});
		RegisterOnAbilityCast("master", (ctx, caster, ability, target, affected) =>
		{
			if (caster == null || !UnitPossessesSynergy(caster, "master")) return;
			if (ctx.CustomData is (UnitBase disciple, float baseAd, float baseAp) && disciple.Stats != null && !disciple.Stats.IsDead)
			{
				float bonus = ctx.GetStat(1); // 10/20/30%
				disciple.AddTempStat("ad", baseAd * bonus, -1f);
				disciple.AddTempStat("ap", baseAp * bonus, -1f);
			}
		});
	}
}
