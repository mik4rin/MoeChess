using System.Collections.Generic;
using Godot;

public partial class TohkaUnit : ChampionUnit
{
	public override int AbilityId => TohkaAbility.AbilityId;

	protected override void InitializeUnit()
	{
		UnitName = "Tohka";
		IconPath = "res://assets/icons/tohka.jpg";
		base.InitializeUnit();
	}

	public override void OnAbilityCast(TriggerContext ctx)
	{
		base.OnAbilityCast(ctx);
		var caster = ctx.SourceUnit ?? this;
		var target = ctx.TargetUnit;

		AddDelayedAction(0.4f, () =>
		{
			var hitTargets = new List<UnitBase>(2);
			if (target != null && GodotObject.IsInstanceValid(target) && !target.IsQueuedForDeletion()
				&& !target.IsDead && target.CurrentState == UnitState.OnField && caster.IsEnemyTo(target))
			{
				hitTargets.Add(target);
			}

			foreach (var candidate in caster.FindTargets(2, enemiesOnly: true, maxDistance: 3.0f * 2.85f))
			{
				if (!hitTargets.Contains(candidate))
				{
					hitTargets.Add(candidate);
				}
				if (hitTargets.Count == 2) break;
			}

			foreach (var hitTarget in hitTargets)
			{
				VFX.PlayOnUnit(hitTarget, "slash", "chest", 1.0f);
				DealAbilityDamage(hitTarget, TohkaAbility.CalculateDamage(caster), DamageType.Physical);
			}
		});
	}
}

public class TohkaDefinition : UnitDefinition
{
	public TohkaDefinition()
	{
		Id = 7;
		Name = "Tohka";
		ScenePath = "res://scenes/units/unit_tohka.tscn";
		IconPath = "res://assets/icons/tohka.jpg";
		Role = "Fighter";
		Origins = new[] { "Spirit" };
		Traits = new[] { "Bruiser" };
		Cost = 5;
		attack_type = "melee";
		range = 1;
		AbilityId = TohkaAbility.AbilityId;
		damage_point_ratio = 0.35f;
		projectile_speed = 18.0f;
		ModelScale = 0.77f;
		Animations = new UnitAnimations
		{
			Stand = "Stand",
			Walk = "Walk",
			Attacks = new[] { "Attack 1", "Attack 2", "Attack 3", "Attack 4"},
			Cast = "Spell One",
			Death = "Death",
			Win = "Spell"
		};

		SetStar(1, manaMax: 60, manaStart: 0, aspeed: 0.55f);
		SetStar(2, manaMax: 60, manaStart: 0, aspeed: 0.55f);
		SetStar(3, manaMax: 60, manaStart: 0, aspeed: 0.55f);

		Ability = new TohkaAbility();
	}
}

public class TohkaAbility : UnitAbilityDefinition
{
	public const int AbilityId = 107;

	public static float CalculateDamage(UnitBase caster)
	{
		int star = UnitBase.GetLevel(caster);
		float baseDmg = 275f * star + (caster?.AP ?? 0f);
		float adBonus = (caster?.AD ?? 0f) * (1.35f * star);
		return (baseDmg + adBonus) * (caster?.Stats?.dmg_multiplier ?? 1f);
	}

	public override string FormatDescription(string template = null, UnitBase unit = null)
	{
		string damage = unit != null ? $"({Mathf.RoundToInt(CalculateDamage(unit))})" : "(275/550/825)";
		return base.FormatDescription(template, unit)
			.Replace("{damage}", $"[color=#ff7777]{damage}[/color]")
			.Replace("{damage_type}", "[color=#ff7777]physical damage[/color]");
	}

	public TohkaAbility()
	{
		Id = AbilityId;
		Name = "Halvanhelev Wave";
		Description = "Channels spirit energy into Sandalphon, unleashing a devastating slash dealing {damage} {damage_type}.";
		RequiresTarget = true;
		Range = 1.0f;
		CastTime = 0.85f;
		Icon = "sx_msh_1.png";
	}
}
