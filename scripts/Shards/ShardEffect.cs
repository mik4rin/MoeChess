using System;
using System.Collections.Generic;
using Godot;
using MoeChess.Combat;
using MoeChess.Network;
using MoeChess.Players;

namespace MoeChess.Shards;

public sealed class ShardCombatContext
{
    public int PlayerId { get; }
    public PlayerData Player { get; }
    public ShardInstance Instance { get; }
    public float CombatElapsed { get; internal set; }
    public float Timer { get; set; }
    public bool Triggered { get; set; }
    private readonly List<UnitBase> _scratchUnits = new();
    public ShardCombatContext(PlayerData player, ShardInstance instance)
    {
        PlayerId = player.Id;
        Player = player;
        Instance = instance;
    }
    public IReadOnlyList<UnitBase> GetLivingTeamUnits()
    {
        _scratchUnits.Clear();
        foreach (var u in UnitBase.GetUnitsForOwner(PlayerId))
            if (u != null && GodotObject.IsInstanceValid(u) && !u.IsQueuedForDeletion() && u.CurrentState == UnitState.OnField && !u.Stats.IsDead)
                _scratchUnits.Add(u);
        return _scratchUnits;
    }
    public UnitBase FindNearestLivingEnemy(UnitBase source)
    {
        UnitBase nearest = null;
        float distance = float.MaxValue;
        foreach (var u in UnitBase.GetUnitsForBoard(source.BoardId))
        {
            if (u == null || !GodotObject.IsInstanceValid(u) || u.IsQueuedForDeletion() || u.CurrentState != UnitState.OnField || u.Stats.IsDead || !source.IsEnemyTo(u)) continue;
            float d = source.GlobalPosition.DistanceSquaredTo(u.GlobalPosition);
            if (d < distance) { nearest = u; distance = d; }
        }
        return nearest;
    }
    public void AddTrackedStat(string key, float delta)
    {
        Instance.AddStat(key, delta);
        ShardService.Instance?.MarkTelemetryChanged();
    }
    public void ResetForCombat() { CombatElapsed = 0f; Timer = 0f; Triggered = false; }
}

public abstract class ShardEffect
{
    public virtual void OnAcquired(PlayerData player, ShardInstance instance) { }
    public virtual void OnRoundStart(PlayerData player, ShardInstance instance, MatchRoundDefinition round) { }
    public virtual void OnCombatStart(ShardCombatContext ctx) { }
    public virtual void OnCombatTick(ShardCombatContext ctx, float dt) { }
    public virtual void OnCombatEnd(ShardCombatContext ctx) { }
    public virtual void OnDamageDealt(ShardCombatContext ctx, UnitBase source, UnitBase target, DamageType type, float amount, bool isCrit, DamageSource sourceKind) { }
    public virtual void OnAbilityCast(ShardCombatContext ctx, UnitBase caster, AbilityData ability, UnitBase primaryTarget, List<UnitBase> affected) { }
    public virtual void OnUnitDied(ShardCombatContext ctx, UnitBase deadUnit) { }
    public virtual void OnTakedown(ShardCombatContext ctx, UnitBase killer, UnitBase victim, bool isKiller) { }
    public virtual string FormatTrackedStats(ShardInstance instance) => "";
}

public sealed class CrystallineAegisEffect : ShardEffect
{
    private readonly float _shield;
    private readonly float _resist;
    public CrystallineAegisEffect(float shield = 180f, float resist = 12f) { _shield = shield; _resist = resist; }
    public override void OnCombatStart(ShardCombatContext ctx)
    {
        foreach (var unit in ctx.GetLivingTeamUnits())
        {
            unit.AddShield(_shield, 8f);
            unit.AddTempStat("armor", _resist, 0f);
            unit.AddTempStat("magicres", _resist, 0f);
            VFX.PlayOnUnit(unit, "shield_white", "chest", 0.9f);
            ctx.AddTrackedStat("shield_granted", _shield);
        }
    }
    public override string FormatTrackedStats(ShardInstance instance) => $"Total Shield Granted: {Mathf.RoundToInt(instance.GetStat("shield_granted"))}";
}

public sealed class CrystalWindfallEffect : ShardEffect
{
    private readonly int _instantGold;
    private readonly int _roundGold;
    public CrystalWindfallEffect(int instantGold = 8, int roundGold = 2) { _instantGold = instantGold; _roundGold = roundGold; }
    private static void AwardGold(PlayerData player, ShardInstance instance, int amount)
    {
        player.Gold += amount;
        instance.AddStat("gold_earned", amount);
        ShardService.Instance?.MarkTelemetryChanged();
        NetworkManager.Instance?.BroadcastPlayerStats(player.Id);
    }
    public override void OnAcquired(PlayerData player, ShardInstance instance) => AwardGold(player, instance, _instantGold);
    public override void OnRoundStart(PlayerData player, ShardInstance instance, MatchRoundDefinition round) => AwardGold(player, instance, _roundGold);
    public override string FormatTrackedStats(ShardInstance instance) => $"Bonus Gold Earned: {Mathf.RoundToInt(instance.GetStat("gold_earned"))}";
}

public sealed class MeteoriteSurgeEffect : ShardEffect
{
    private readonly float _adAp;
    private readonly float _atkSpdBonus;
    public MeteoriteSurgeEffect(float adAp = 6f, float atkSpdBonus = 0.06f) { _adAp = adAp; _atkSpdBonus = atkSpdBonus; }
    public override void OnCombatTick(ShardCombatContext ctx, float dt)
    {
        ctx.Timer += dt;
        while (ctx.Timer >= 4f)
        {
            ctx.Timer -= 4f;
            var units = ctx.GetLivingTeamUnits();
            if (units.Count == 0) continue;
            ctx.AddTrackedStat("surges", 1f);
            foreach (var unit in units)
            {
                unit.AddTempStat("atk_dmg", _adAp, 0f);
                unit.AddTempStat("ap", _adAp, 0f);
                unit.AddTempStat("atk_spd_bonus", _atkSpdBonus, 0f);
                VFX.PlayOnUnit(unit, "spark_burst", "chest", 0.6f);
            }
        }
    }
    public override string FormatTrackedStats(ShardInstance instance) => $"Combat Surges: {Mathf.RoundToInt(instance.GetStat("surges"))}";
}

public sealed class MeteoriteForgeEffect : ShardEffect
{
    private readonly int _itemCount;
    private readonly int _xp;
    private readonly float _killHealPct;
    public MeteoriteForgeEffect(int itemCount = 1, int xp = 6, float killHealPct = 0.15f) { _itemCount = itemCount; _xp = xp; _killHealPct = killHealPct; }
    public override void OnAcquired(PlayerData player, ShardInstance instance)
    {
        var ids = ItemCatalog.BasicItemIds;
        for (int i = 0; i < _itemCount; i++)
            player.ItemInventory.Add(ids[Random.Shared.Next(ids.Count)]);
        ItemInventory.NotifyChanged(player);
        player.AddXp(_xp);
        NetworkManager.Instance?.BroadcastPlayerStats(player.Id);
    }
    public override void OnTakedown(ShardCombatContext ctx, UnitBase killer, UnitBase victim, bool isKiller)
    {
        if (!isKiller || killer == null || !GodotObject.IsInstanceValid(killer) || killer.Stats.IsDead || killer.CurrentState != UnitState.OnField) return;
        int healAmt = Mathf.Max(1, Mathf.RoundToInt(killer.Stats.health_total * _killHealPct));
        int before = killer.Stats.health_current;
        killer.Heal(healAmt);
        int healed = killer.Stats.health_current - before;
        if (healed > 0) ctx.AddTrackedStat("kill_healing", healed);
        VFX.PlayOnUnit(killer, "star_glow", "chest", 0.7f);
    }
    public override string FormatTrackedStats(ShardInstance instance) => $"Kill Healing: {Mathf.RoundToInt(instance.GetStat("kill_healing"))} HP";
}

public sealed class EtherealConduitEffect : ShardEffect
{
    private readonly int _manaRestore;
    private readonly float _magicDamage;
    public EtherealConduitEffect(int manaRestore = 15, float magicDamage = 45f) { _manaRestore = manaRestore; _magicDamage = magicDamage; }
    public override void OnAbilityCast(ShardCombatContext ctx, UnitBase caster, AbilityData ability, UnitBase primaryTarget, List<UnitBase> affected)
    {
        if (caster == null || !GodotObject.IsInstanceValid(caster) || caster.Stats.IsDead || caster.CurrentState != UnitState.OnField) return;
        caster.RestoreMana(_manaRestore);
        ctx.AddTrackedStat("mana_restored", _manaRestore);
        var target = primaryTarget != null && GodotObject.IsInstanceValid(primaryTarget) && !primaryTarget.Stats.IsDead && primaryTarget.CurrentState == UnitState.OnField && primaryTarget.BoardId == caster.BoardId && caster.IsEnemyTo(primaryTarget)
            ? primaryTarget : ctx.FindNearestLivingEnemy(caster);
        if (target == null) return;
        float dealt = target.TakeDamage(_magicDamage, DamageType.Magical, caster, false, DamageSource.Proc);
        if (dealt > 0f) ctx.AddTrackedStat("arcane_damage", dealt);
        VFX.PlayOnUnit(target, "star_explode", "chest", 0.65f);
    }
    public override string FormatTrackedStats(ShardInstance instance) => $"Arcane Damage: {Mathf.RoundToInt(instance.GetStat("arcane_damage"))}  |  Mana Restored: {Mathf.RoundToInt(instance.GetStat("mana_restored"))}";
}

public sealed class DivineAscensionEffect : ShardEffect
{
    private readonly float _healPct;
    private readonly float _dmgBonus;
    private readonly float _atkSpdBonus;
    public DivineAscensionEffect(float healPct = 0.25f, float dmgBonus = 0.30f, float atkSpdBonus = 0.25f) { _healPct = healPct; _dmgBonus = dmgBonus; _atkSpdBonus = atkSpdBonus; }
    public override void OnCombatTick(ShardCombatContext ctx, float dt)
    {
        if (ctx.Triggered || ctx.CombatElapsed < 10f) return;
        ctx.Triggered = true;
        foreach (var unit in ctx.GetLivingTeamUnits())
        {
            int healAmt = Mathf.Max(1, Mathf.RoundToInt(unit.Stats.health_total * _healPct));
            int before = unit.Stats.health_current;
            unit.Heal(healAmt);
            int healed = unit.Stats.health_current - before;
            unit.AddTempStat("dmg_multiplier", _dmgBonus, 0f);
            unit.AddTempStat("atk_spd_bonus", _atkSpdBonus, 0f);
            VFX.PlayOnUnit(unit, "flame_column", "origin", 1.1f);
            ctx.AddTrackedStat("units_ascended", 1f);
            if (healed > 0) ctx.AddTrackedStat("ascension_healing", healed);
        }
    }
    public override string FormatTrackedStats(ShardInstance instance) => $"Units Ascended: {Mathf.RoundToInt(instance.GetStat("units_ascended"))}  |  Healing: {Mathf.RoundToInt(instance.GetStat("ascension_healing"))} HP";
}
