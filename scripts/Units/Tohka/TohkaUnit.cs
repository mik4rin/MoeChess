using System;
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
		if (target == null) return;

		AddDelayedAction(0.4f, () =>
		{
			if (target != null && GodotObject.IsInstanceValid(target) && !target.IsDead)
			{
				SFX.PlayOnUnit(target, "slash", "chest", 1.0f);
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
			Cast = "Spell Three",
			Death = "Death",
			Win = "Spell"
		};

		SetStar(1, manaMax: 60, manaStart: 15, aspeed: 0.55f);
		SetStar(2, manaMax: 60, manaStart: 15, aspeed: 0.55f);
		SetStar(3, manaMax: 60, manaStart: 15, aspeed: 0.55f);

		Ability = new TohkaAbility();
	}
}

public class TohkaAbility : UnitAbilityDefinition
{
	public const int AbilityId = 107;

	public TohkaAbility()
	{
		Id = AbilityId;
		Name = "Halvanhelev Wave";
		Description = "Channels spirit energy into Sandalphon, unleashing a devastating slash dealing {damage} {damage_type}.";
		TargetType = "targeted_aoe";
		CanCrit = true;
		Range = 3.0f;
		CastTime = 0.85f;
		IsDamagingAbility = true;
		DamageType = DamageType.Physical;
		BaseDamage = 275;
		ScaleBaseDamageWithStar = true;
		TargetLimit = 2;
		AdRatio = 1.35f;

		Icon = "sx_msh_1.png";
		ImpactDelay = 0.4f;
		ImpactTrigger = "delay";
	}
}
