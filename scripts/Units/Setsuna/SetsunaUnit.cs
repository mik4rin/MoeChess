using System;
using System.Collections.Generic;
using Godot;

public partial class SetsunaUnit : ChampionUnit
{
	public override int AbilityId => SetsunaAbility.AbilityId;

	protected override void InitializeUnit()
	{
		UnitName = "Setsuna";
		IconPath = "res://assets/icons/setsuna.png";
		base.InitializeUnit();
	}

	public override void OnAbilityCast(TriggerContext ctx)
	{
		base.OnAbilityCast(ctx);
		var caster = ctx.SourceUnit ?? this;
		var target = ctx.TargetUnit;
		if (target == null) return;

		SFX.PlayOnUnit(caster, "orbital_slash", "weapon", 0.8f, new SfxOptions
		{
			Route = SfxRoute.Orbital
		});

		AddDelayedAction(0.3f, () =>
		{
			if (target != null && GodotObject.IsInstanceValid(target) && !target.IsDead)
			{
				SFX.PlayOnUnit(target, "slash", "chest", 1.0f);
			}
		});
	}
}

public class SetsunaDefinition : UnitDefinition
{
	public SetsunaDefinition()
	{
		Id = 2;
		Name = "Setsuna";
		ScenePath = "res://scenes/units/unit_setsuna.tscn";
		IconPath = "res://assets/icons/setsuna.png";
		Role = "Assassin";
		Origins = new[] { "Wild" };
		Traits = new[] { "Fatalist" };
		Cost = 4;
		ModelScale = 1.0f;
		attack_type = "melee";
		range = 1;
		AbilityId = SetsunaAbility.AbilityId;
		damage_point_ratio = 0.35f;
		projectile_speed = 18.0f;

		Animations = new UnitAnimations
		{
			Stand = "Stand - 1",
			Walk = "Walk",
			Attacks = new[] { "Attack - 1", "Attack - 2", "Spell - 1 - 2" },
			Cast = "Spell - 1",
			Death = "Death",
			Win = "Stand - 2"
		};

		SetStar(1, manaMax: 80, manaStart: 10, aspeed: 0.65f);
		SetStar(2, manaMax: 80, manaStart: 10, aspeed: 0.65f);
		SetStar(3, manaMax: 80, manaStart: 10, aspeed: 0.65f);

		Ability = new SetsunaAbility();
	}
}

public class SetsunaAbility : UnitAbilityDefinition
{
	public const int AbilityId = 102;

	public SetsunaAbility()
	{
		Id = AbilityId;
		Name = "Crescent Slash";
		Description = "Slashes target in a swift arc dealing {damage} {damage_type} that can critically strike.";
		TargetType = "targeted_aoe";
		CanCrit = true;
		Range = 2.5f;
		CastTime = 0.8f;
		IsDamagingAbility = true;
		DamageType = DamageType.Physical;
		BaseDamage = 150;
		ScaleBaseDamageWithStar = true;
		TargetLimit = 1;
		AdRatio = 1.0f;

		// SFX Configuration
		Icon = "setsuna.png";
		ImpactDelay = 0.3f;
		ImpactTrigger = "delay";
	}
}
