using System;
using System.Collections.Generic;
using System.Text;
using Godot;

public enum ItemEffectKind { Passive, Active }
public readonly record struct ItemEffectIdentity(int ItemId, string Key, ItemEffectKind Kind);

public sealed class ItemEffectEngine
{
	public interface IEffect
	{
		string DisplayName { get; }
		string FormatSummary(State state);
		void OnTick(State state, float dt) { }
		void OnCombatStart(State state) { }
		void OnCombatEnd(State state) { }
		void OnAbilityCast(State state, AbilityData ability, UnitBase target, List<UnitBase> affected) { }
		void OnCastFinished(State state, AbilityData ability, UnitBase target, List<UnitBase> affected) { }
		void OnDamageDealt(State state, UnitBase target, DamageType type, float amount, bool critical, DamageSource source) { }
		void OnDamageTaken(State state, UnitBase attacker, DamageType type, float amount, bool critical, DamageSource source) { }
		void OnTakedown(State state, UnitBase victim, bool isKiller) { }
	}

	public sealed class State
	{
		public ItemEffectEngine Engine { get; }
		public ItemEffectIdentity Identity { get; }
		public int SlotKey { get; }
		public string BuffName { get; }
		private int _count;
		private float _damage;
		public int Count { get => _count; internal set { if (_count != value) { _count = value; Engine.MarkTelemetryChanged(); } } }
		public int Progress { get; internal set; }
		public float Damage { get => _damage; internal set { if (MathF.Abs(_damage - value) > 0.0001f) { _damage = value; Engine.MarkTelemetryChanged(); } } }
		public float Timer { get; internal set; }
		public bool Triggered { get; internal set; }
		internal Dictionary<UnitBase, float> ShredCooldowns { get; } = new();
		internal IEffect Effect { get; }
		internal State(ItemEffectEngine engine, ItemData item, string key, ItemEffectKind kind, int slotKey, IEffect effect)
		{
			Engine = engine;
			Identity = new(item.Id, key, kind);
			SlotKey = slotKey;
			Effect = effect;
			BuffName = $"{effect.DisplayName} ({item.Name})";
		}
	}

	private sealed class AbilityCritEffect : IEffect
	{
		public string DisplayName => "Ability Critical Strikes";
		public string FormatSummary(State state) => $"{state.Count} landed ability crits";
		public void OnDamageDealt(State state, UnitBase target, DamageType type, float amount, bool critical, DamageSource source)
		{
			if (amount > 0f && critical && source is DamageSource.Ability or DamageSource.Dot) state.Count++;
		}
	}

	private sealed class StaticChargeEffect : IEffect
	{
		public string DisplayName => "Static Charge";
		public string FormatSummary(State state) => $"{state.Count} procs, {state.Damage:F1} damage";
		public void OnDamageDealt(State state, UnitBase target, DamageType type, float amount, bool critical, DamageSource source)
		{
			if (source != DamageSource.Attack || amount <= 0f || !GodotObject.IsInstanceValid(target)
				|| !state.Engine._unit.IsEnemyTo(target)) return;
			if (state.Progress < 2)
			{
				state.Progress++;
				return;
			}
			if (target.Stats.IsDead) return;
			state.Progress = 0;
			state.Count++;
			state.Engine.DealDamage(state, target, 20f, DamageType.Magical);
		}
	}


	private abstract class ItemEffect(string displayName) : IEffect
	{
		public string DisplayName { get; } = displayName;
		public virtual string FormatSummary(State state) => $"{state.Count} triggers, {state.Damage:F1} total";

		public virtual void OnTick(State state, float dt) { }
		public virtual void OnCombatStart(State state) { }
		public virtual void OnAbilityCast(State state, AbilityData ability, UnitBase target, List<UnitBase> affected) { }
		public virtual void OnCastFinished(State state, AbilityData ability, UnitBase target, List<UnitBase> affected) { }
		public virtual void OnDamageDealt(State state, UnitBase target, DamageType type, float amount, bool critical, DamageSource source) { }
		public virtual void OnDamageTaken(State state, UnitBase attacker, DamageType type, float amount, bool critical, DamageSource source) { }
		public virtual void OnTakedown(State state, UnitBase victim, bool isKiller) { }
		protected static UnitBase Holder(State state) => state.Engine._unit;
		protected static void Buff(UnitBase unit, string stat, float value, float duration = 0f)
		{
			if (!string.IsNullOrEmpty(stat) && value != 0f) unit.AddTempStat(stat, value, duration);
		}
		protected static bool Enemy(UnitBase unit, UnitBase target) => target != null && GodotObject.IsInstanceValid(target)
			&& target.BoardId == unit.BoardId && target.CurrentState == UnitState.OnField && unit.IsEnemyTo(target);
		protected static float Heal(UnitBase unit, float amount)
		{
			int before = unit.Stats.health_current;
			unit.Heal(Mathf.RoundToInt(amount));
			return unit.Stats.health_current - before;
		}
	}

	private sealed class CombatStartBuffEffect(string displayName, string statA = null, float valA = 0f,
		string statB = null, float valB = 0f, float duration = 0f, float shieldAmount = 0f,
		float shieldDuration = -1f, string statusName = null, float hpPctBonus = 0f) : ItemEffect(displayName)
	{
		public override void OnCombatStart(State state)
		{
			var unit = Holder(state);
			Buff(unit, statA, valA, duration);
			Buff(unit, statB, valB, duration);
			Buff(unit, "health", unit.Stats.health_total * hpPctBonus);
			if (shieldAmount > 0f) { unit.AddShield(shieldAmount, shieldDuration); state.Damage += shieldAmount; }
			if (statusName != null)
			{
				unit.AddTempBuff(statusName, duration);
				// Custom immunity is not a reserved AddAbilityBuff status.
				unit.Stats.AddStatus(statusName, duration);
			}
			state.Count++;
		}
	}

	private sealed class ThresholdShieldEffect(string displayName, float hpRatio, float shieldAmount,
		string bonusStat = null, float bonusAmount = 0f, float startOmnivamp = 0f) : ItemEffect(displayName)
	{
		public override void OnCombatStart(State state) => Buff(Holder(state), "omnivamp", startOmnivamp);
		private void Check(State state)
		{
			var unit = Holder(state);
			if (state.Triggered || unit.Stats.IsDead || unit.Stats.health_current >= unit.Stats.health_total * hpRatio) return;
			state.Triggered = true;
			unit.AddShield(shieldAmount);
			Buff(unit, bonusStat, bonusAmount);
			state.Damage += shieldAmount;
			state.Count = 1;
		}
		public override void OnTick(State state, float dt) => Check(state);
		public override void OnDamageTaken(State state, UnitBase attacker, DamageType type, float amount, bool critical, DamageSource source) => Check(state);
	}

	private sealed class CastTriggerEffect(string displayName, string statA = null, float valA = 0f,
		string statB = null, float valB = 0f, float duration = 0f, float shieldAmount = 0f,
		float shieldDuration = -1f, float healPct = 0f, int manaRefund = 0, bool onFinish = false) : ItemEffect(displayName)
	{
		private void Apply(State state)
		{
			var unit = Holder(state);
			if (unit.Stats.IsDead) return;
			Buff(unit, statA, valA, duration);
			Buff(unit, statB, valB, duration);
			if (shieldAmount > 0f) { unit.AddShield(shieldAmount, shieldDuration); state.Damage += shieldAmount; }
			if (healPct > 0f) state.Damage += Heal(unit, unit.Stats.health_total * healPct);
			if (manaRefund > 0) unit.RestoreMana(manaRefund);
			state.Count++;
		}
		public override void OnAbilityCast(State state, AbilityData ability, UnitBase target, List<UnitBase> affected) { if (!onFinish) Apply(state); }
		public override void OnCastFinished(State state, AbilityData ability, UnitBase target, List<UnitBase> affected) { if (onFinish) Apply(state); }
	}

	private enum StackTrigger { Attack, Damaged, AttackOrDamaged, Takedown }
	private sealed class StatStackEffect(string displayName, StackTrigger triggerKind, string statA, float valA,
		string statB = null, float valB = 0f, int maxStacks = int.MaxValue) : ItemEffect(displayName)
	{
		public override string FormatSummary(State state) => $"{state.Count} stacks";
		private void Stack(State state)
		{
			if (state.Count >= maxStacks || Holder(state).Stats.IsDead) return;
			Buff(Holder(state), statA, valA);
			Buff(Holder(state), statB, valB);
			state.Count++;
		}
		public override void OnDamageDealt(State state, UnitBase target, DamageType type, float amount, bool critical, DamageSource source)
		{
			if (source == DamageSource.Attack && amount > 0f && Enemy(Holder(state), target)
				&& triggerKind is StackTrigger.Attack or StackTrigger.AttackOrDamaged) Stack(state);
		}
		public override void OnDamageTaken(State state, UnitBase attacker, DamageType type, float amount, bool critical, DamageSource source)
		{
			if (amount > 0f && triggerKind is StackTrigger.Damaged or StackTrigger.AttackOrDamaged) Stack(state);
		}
		public override void OnTakedown(State state, UnitBase victim, bool isKiller) { if (triggerKind == StackTrigger.Takedown) Stack(state); }
	}

	private sealed class ManaOnAttackEffect(string displayName, int manaAmount) : ItemEffect(displayName)
	{
		public override void OnDamageDealt(State state, UnitBase target, DamageType type, float amount, bool critical, DamageSource source)
		{
			if (source != DamageSource.Attack || amount <= 0f || !Enemy(Holder(state), target)) return;
			Holder(state).RestoreMana(manaAmount);
			state.Count++;
		}
	}

	private enum BonusMode { TargetMaxHpPct, GiantOver1800, SpellFlat, ShieldedTarget }
	private sealed class BonusHitDamageEffect(string displayName, BonusMode mode, float value, DamageType dmgType,
		DamageSource? sourceFilter = null) : ItemEffect(displayName)
	{
		public override void OnDamageDealt(State state, UnitBase target, DamageType type, float amount, bool critical, DamageSource source)
		{
			if (amount <= 0f || (sourceFilter.HasValue && source != sourceFilter.Value)
				|| !Enemy(Holder(state), target) || target.Stats.IsDead) return;
			float bonus = mode switch
			{
				BonusMode.TargetMaxHpPct => target.Stats.health_total * value,
				BonusMode.GiantOver1800 => target.Stats.health_total > 1800 ? amount * value : 0f,
				BonusMode.SpellFlat => value,
				BonusMode.ShieldedTarget => (target.LastHitHadShield || target.Stats.shield_current > 0f) ? value : 0f,
				_ => 0f
			};
			if (bonus <= 0f) return;
			state.Count++;
			state.Engine.DealDamage(state, target, bonus, dmgType);
		}
	}

	private sealed class ShredOnHitEffect(string displayName, string statName, float fraction, float duration,
		DamageSource? sourceFilter = null, bool critOnly = false) : ItemEffect(displayName)
	{
		public override void OnTick(State state, float dt) => state.Timer += dt;
		public override void OnDamageDealt(State state, UnitBase target, DamageType type, float amount, bool critical, DamageSource source)
		{
			if (amount <= 0f || (sourceFilter.HasValue && source != sourceFilter.Value) || (critOnly && !critical)
				|| !Enemy(Holder(state), target) || target.Stats.IsDead) return;
			if (state.ShredCooldowns.TryGetValue(target, out float until) && state.Timer < until) return;
			float current = statName == "armor" ? target.Stats.armor : target.Stats.magicres;
			float delta = MathF.Min(MathF.Max(0f, current - 1f), MathF.Max(1f, current * fraction));
			if (delta <= 0f) return;
			target.AddTempStat(statName, -delta, duration);
			state.ShredCooldowns[target] = state.Timer + duration;
			state.Count++;
		}
	}

	private sealed class CritShieldEffect(string displayName, float shieldAmount, float duration) : ItemEffect(displayName)
	{
		public override void OnDamageDealt(State state, UnitBase target, DamageType type, float amount, bool critical, DamageSource source)
		{
			if (!critical || amount <= 0f || Holder(state).Stats.IsDead || !Enemy(Holder(state), target)) return;
			Holder(state).AddShield(shieldAmount, duration);
			state.Count++;
			state.Damage += shieldAmount;
		}
	}

	private sealed class ThornsReflectEffect(string displayName, float damage) : ItemEffect(displayName)
	{
		public override void OnDamageTaken(State state, UnitBase attacker, DamageType type, float amount, bool critical, DamageSource source)
		{
			if (source != DamageSource.Attack || !Enemy(Holder(state), attacker) || attacker.Stats.IsDead) return;
			state.Count++;
			state.Engine.DealDamage(state, attacker, damage, DamageType.Magical);
		}
	}

	private sealed class ChillAttackerEffect(string displayName, float duration) : ItemEffect(displayName)
	{
		public override void OnDamageTaken(State state, UnitBase attacker, DamageType type, float amount, bool critical, DamageSource source)
		{
			if (source != DamageSource.Attack || !Enemy(Holder(state), attacker) || attacker.Stats.IsDead) return;
			attacker.AddTempBuff("chilled", duration, attacker, Holder(state));
			state.Count++;
		}
	}

	private static UnitBase NearestEnemy(UnitBase unit, HashSet<UnitBase> excluded, float range = float.PositiveInfinity, UnitBase origin = null)
	{
		UnitBase nearest = null;
		float best = range * range;
		foreach (var candidate in UnitBase.GetUnitsForBoard(unit.BoardId))
		{
			if (candidate == null || !GodotObject.IsInstanceValid(candidate) || candidate.Stats.IsDead
				|| candidate.CurrentState != UnitState.OnField || !candidate.CanBeTargeted || !unit.IsEnemyTo(candidate) || (excluded?.Contains(candidate) ?? false)) continue;
			float distance = (origin ?? unit).GlobalPosition.DistanceSquaredTo(candidate.GlobalPosition);
			if (distance > best || (nearest != null && distance >= best)) continue;
			nearest = candidate;
			best = distance;
		}
		return nearest;
	}

	private enum PeriodicMode { RampAp, AuraBurn2Hex, RegenPct, ManaTick }
	private sealed class PeriodicItemEffect(string displayName, float interval, PeriodicMode mode, float value) : ItemEffect(displayName)
	{
		public override void OnTick(State state, float dt)
		{
			state.Timer += dt;
			while (state.Timer >= interval)
			{
				state.Timer -= interval;
				var unit = Holder(state);
				switch (mode)
				{
					case PeriodicMode.RampAp: Buff(unit, "ap", value); break;
					case PeriodicMode.RegenPct: state.Damage += Heal(unit, unit.Stats.health_total * value); break;
					case PeriodicMode.ManaTick: unit.RestoreMana((int)value); break;
					case PeriodicMode.AuraBurn2Hex:
						var nearest = NearestEnemy(unit, null, 5.2f);
						if (nearest == null) continue;
						state.Engine.DealDamage(state, nearest, value, DamageType.Magical);
						break;
				}
				state.Count++;
			}
		}
	}

	private sealed class ChainSparkEffect(string displayName, int hitsRequired, float damage, int maxTargets) : ItemEffect(displayName)
	{
		public override void OnDamageDealt(State state, UnitBase target, DamageType type, float amount, bool critical, DamageSource source)
		{
			var unit = Holder(state);
			if (source != DamageSource.Attack || amount <= 0f || !Enemy(unit, target)) return;
			if (state.Progress < hitsRequired - 1) { state.Progress++; return; }
			if (target.Stats.IsDead) return;
			state.Progress = 0;
			state.Count++;
			var hit = new HashSet<UnitBase> { target };
			state.Engine.DealDamage(state, target, damage, DamageType.Magical);
			for (int i = 1; i < maxTargets; i++)
			{
				var next = NearestEnemy(unit, hit, origin: target);
				if (next == null) break;
				hit.Add(next);
				state.Engine.DealDamage(state, next, damage, DamageType.Magical);
			}
		}
	}

	private static readonly Dictionary<string, IEffect> EffectRegistry = new(StringComparer.Ordinal)
	{
		["ability_crit"] = new AbilityCritEffect(),
		["static_charge"] = new StaticChargeEffect(),
		["ad_takedown"] = new StatStackEffect("Takedown Power", StackTrigger.Takedown, "atk_dmg", 6f),
		["hybrid_strike"] = new CastTriggerEffect("Hybrid Strike", "atk_dmg", 15f, "ap", 15f, duration: 5f),
		["low_hp_shield_ad"] = new ThresholdShieldEffect("Vanguard Shield", 0.5f, 250f, "atk_spd_bonus", 0.15f),
		["blood_vamp"] = new ThresholdShieldEffect("Sanguine Shield", 0.4f, 200f, startOmnivamp: 0.18f),
		["hp_execute"] = new BonusHitDamageEffect("Titan Strike", BonusMode.TargetMaxHpPct, 0.04f, DamageType.Physical, DamageSource.Attack),
		["mana_on_attack"] = new ManaOnAttackEffect("Dawn Mana", 5),
		["giant_hunter"] = new BonusHitDamageEffect("Giant Hunter", BonusMode.GiantOver1800, 0.20f, DamageType.TrueDamage),
		["ap_surge"] = new CastTriggerEffect("Archmage Power", "ap", 8f),
		["cast_shield"] = new CastTriggerEffect("Aegis Shield", shieldAmount: 160f, shieldDuration: 4f),
		["mr_shred"] = new ShredOnHitEffect("Void Shred", "magicres", 0.25f, 4f, DamageSource.Ability),
		["spell_burn"] = new BonusHitDamageEffect("Ember Scorch", BonusMode.SpellFlat, 30f, DamageType.Magical, DamageSource.Ability),
		["ramp_ap_tick"] = new PeriodicItemEffect("Astral Power", 4f, PeriodicMode.RampAp, 10f),
		["thorns_reflect"] = new ThornsReflectEffect("Ironthorns", 25f),
		["fortify_hit"] = new StatStackEffect("Fortification", StackTrigger.Damaged, "armor", 3f, "magicres", 3f, 15),
		["aura_burn"] = new PeriodicItemEffect("Sunfire Burn", 2f, PeriodicMode.AuraBurn2Hex, 35f),
		["mana_start_shield"] = new CombatStartBuffEffect("Bastion Protection", "armor", 15f, duration: 6f, shieldAmount: 240f, shieldDuration: 6f),
		["titan_ramp"] = new StatStackEffect("Juggernaut Power", StackTrigger.AttackOrDamaged, "atk_dmg", 2f, "ap", 2f, 25),
		["crit_shield"] = new CritShieldEffect("Duelist Shield", 75f, 3f),
		["regen_tick"] = new PeriodicItemEffect("Dragonscale Regeneration", 2f, PeriodicMode.RegenPct, 0.035f),
		["chill_attacker"] = new ChillAttackerEffect("Frostveil Chill", 2.5f),
		["mana_tick"] = new PeriodicItemEffect("Flow Mana", 2f, PeriodicMode.ManaTick, 6f),
		["armor_shred"] = new ShredOnHitEffect("Stormpiercer Shred", "armor", 0.20f, 4f, DamageSource.Attack),
		["cc_immune_start"] = new CombatStartBuffEffect("Quicksilver Immunity", "atk_spd_bonus", 0.10f, duration: 10f, statusName: "cc_immune"),
		["hp_percent_start"] = new CombatStartBuffEffect("Giant Vitality", hpPctBonus: 0.10f),
		["cast_heal"] = new CastTriggerEffect("Lifespring Healing", healPct: 0.10f),
		["as_on_hit"] = new StatStackEffect("Tempest Speed", StackTrigger.Attack, "atk_spd_bonus", 0.05f, maxStacks: 25),
		["shield_breaker"] = new BonusHitDamageEffect("Shield Breaker", BonusMode.ShieldedTarget, 25f, DamageType.TrueDamage),
		["mana_refund_cast"] = new CastTriggerEffect("Seraph Mana", manaRefund: 15, onFinish: true),
		["chain_spark"] = new ChainSparkEffect("Voltaic Arc", 3, 30f, 2),
		["fortune_vamp"] = new CombatStartBuffEffect("Fortune Blessing", "omnivamp", 0.15f, "dmg_multiplier", 0.12f),
		["rapid_ramp"] = new StatStackEffect("Gale Speed", StackTrigger.Attack, "atk_spd_bonus", 0.06f, maxStacks: 30),
		["crit_shred"] = new ShredOnHitEffect("Whisper Shred", "armor", 0.25f, 4f, critOnly: true),
		["trickster_surge"] = new CombatStartBuffEffect("Trickster Surge", "dmg_multiplier", 0.15f, "crit_ch", 0.20f, 8f)
	};

	public static ItemEffectIdentity? CurrentDamageIdentity { get; private set; }
	public int TelemetryRevision { get; private set; }
	internal void MarkTelemetryChanged() => TelemetryRevision++;
	private readonly StringBuilder _summaryBuilder = new();
	private readonly UnitBase _unit;
	private readonly Dictionary<(ItemEffectKind Kind, string Key, int SlotKey), State> _states = new();
	private readonly List<State> _effects = new();
	private readonly HashSet<(ItemEffectKind Kind, string Key, int SlotKey)> _equipped = new();
	private readonly List<(ItemEffectKind Kind, string Key, int SlotKey)> _removed = new();
	public ItemEffectEngine(UnitBase unit) => _unit = unit;

	public void Reconcile()
	{
		_equipped.Clear();
		var items = _unit.Stats.items;
		for (int slot = 0; slot < items.Length; slot++)
		{
			var item = GameDatabase.GetItem(items[slot]);
			if (item == null) continue;
			int slotKey = item.Unique ? 0 : slot;
			Add(item, item.PassiveKey, ItemEffectKind.Passive, slotKey);
			Add(item, item.ActiveKey, ItemEffectKind.Active, slotKey);
		}
		_removed.Clear();
		foreach (var pair in _states) if (!_equipped.Contains(pair.Key)) _removed.Add(pair.Key);
		foreach (var key in _removed)
		{
			var removedState = _states[key];
			_effects.Remove(removedState);
			_states.Remove(key);
			if (!_effects.Exists(active => active.BuffName == removedState.BuffName))
				_unit.RemoveAbilityBuff(removedState.BuffName);
		}
		if (_removed.Count > 0) MarkTelemetryChanged();
		RefreshBuffs();
	}

	private void Add(ItemData item, string key, ItemEffectKind kind, int slotKey)
	{
		if (string.IsNullOrWhiteSpace(key) || !EffectRegistry.TryGetValue(key, out var effect)) return;
		var identity = (kind, key, slotKey);
		_equipped.Add(identity);
		if (_states.ContainsKey(identity)) return;
		var state = new State(this, item, key, kind, slotKey, effect);
		_states.Add(identity, state);
		_effects.Add(state);
		MarkTelemetryChanged();
	}

	public void RefreshBuffs()
	{
		foreach (var state in _effects) _unit.AddAbilityBuff(state.BuffName, float.PositiveInfinity);
	}

	public void ResetRound()
	{
		MarkTelemetryChanged();
		foreach (var state in _effects) { state.Count = 0; state.Progress = 0; state.Damage = 0f; state.Timer = 0f; state.Triggered = false; state.ShredCooldowns.Clear(); }
	}

	public void OnTick(float dt)
	{
		if (_effects.Count == 0 || _unit == null || !GodotObject.IsInstanceValid(_unit) || _unit.Stats.IsDead) return;
		for (int i = 0; i < _effects.Count; i++) _effects[i].Effect.OnTick(_effects[i], dt);
	}

	public string GetItemSummary(int itemId, int slotIndex = -1)
	{
		bool isUnique = GameDatabase.GetItem(itemId)?.Unique == true;
		_summaryBuilder.Clear();
		if (slotIndex >= 0 && !isUnique)
		{
			for (int i = 0; i < _effects.Count; i++)
			{
				var state = _effects[i];
				if (state.Identity.ItemId == itemId && state.SlotKey == slotIndex)
				{
					if (_summaryBuilder.Length > 0) _summaryBuilder.Append("; ");
					_summaryBuilder.Append(state.Effect.FormatSummary(state));
				}
			}
		}
		if (_summaryBuilder.Length == 0)
		{
			for (int i = 0; i < _effects.Count; i++)
			{
				var state = _effects[i];
				if (state.Identity.ItemId == itemId)
				{
					if (_summaryBuilder.Length > 0) _summaryBuilder.Append("; ");
					_summaryBuilder.Append(state.Effect.FormatSummary(state));
				}
			}
		}
		return _summaryBuilder.Length > 0 ? _summaryBuilder.ToString() : "";
	}

	public void OnCombatStart()
	{
		Reconcile();
		ResetRound();
		for (int i = 0; i < _effects.Count; i++) _effects[i].Effect.OnCombatStart(_effects[i]);
	}

	public void OnCombatEnd()
	{
		for (int i = 0; i < _effects.Count; i++) _effects[i].Effect.OnCombatEnd(_effects[i]);
		RefreshBuffs();
	}

	public void OnAbilityCast(AbilityData ability, UnitBase target, List<UnitBase> affected)
	{
		if (CurrentDamageIdentity != null) return;
		for (int i = 0; i < _effects.Count; i++) _effects[i].Effect.OnAbilityCast(_effects[i], ability, target, affected);
	}

	public void OnCastFinished(AbilityData ability, UnitBase target, List<UnitBase> affected)
	{
		if (CurrentDamageIdentity != null) return;
		for (int i = 0; i < _effects.Count; i++) _effects[i].Effect.OnCastFinished(_effects[i], ability, target, affected);
	}

	public void OnDamageDealt(UnitBase target, DamageType type, float amount, bool critical, DamageSource source)
	{
		if (source == DamageSource.Item || CurrentDamageIdentity != null) return;
		for (int i = 0; i < _effects.Count; i++) _effects[i].Effect.OnDamageDealt(_effects[i], target, type, amount, critical, source);
	}

	public void OnDamageTaken(UnitBase attacker, DamageType type, float amount, bool critical, DamageSource source)
	{
		if (source == DamageSource.Item || CurrentDamageIdentity != null) return;
		for (int i = 0; i < _effects.Count; i++) _effects[i].Effect.OnDamageTaken(_effects[i], attacker, type, amount, critical, source);
	}

	public void OnTakedown(UnitBase victim, bool isKiller)
	{
		for (int i = 0; i < _effects.Count; i++) _effects[i].Effect.OnTakedown(_effects[i], victim, isKiller);
	}

	public float DealDamage(State state, UnitBase target, float amount, DamageType type)
	{
		if (amount <= 0f || CurrentDamageIdentity != null || !GodotObject.IsInstanceValid(target) || target.Stats.IsDead) return 0f;
		var previous = CurrentDamageIdentity;
		try
		{
			CurrentDamageIdentity = state.Identity;
			float dealt = target.TakeDamage(amount, type, _unit, false, DamageSource.Item);
			state.Damage += dealt;
			return dealt;
		}
		finally { CurrentDamageIdentity = previous; }
	}

	public string GetRoundSummary()
	{
		var text = new StringBuilder();
		foreach (var state in _effects)
		{
			if (text.Length > 0) text.Append('\n');
			text.Append("- ").Append(state.BuffName).Append(": ").Append(state.Effect.FormatSummary(state));
		}
		return text.ToString();
	}
}
