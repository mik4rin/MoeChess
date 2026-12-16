using System;
using System.Collections.Generic;
using Godot;

public partial class RutiUnit : ChampionUnit
{
	public override int AbilityId => RutiAbility.AbilityId;

	protected override void InitializeUnit()
	{
		UnitName = "Ruti";
		IconPath = "res://assets/icons/ruti.png";
		base.InitializeUnit();
	}

	private const string ResolveBuffKey = "unbreakable_resolve_buff";

	public override void OnAbilityCast(TriggerContext ctx)
	{
		base.OnAbilityCast(ctx);
		var source = ctx.SourceUnit ?? this;
		if (source == null || !GodotObject.IsInstanceValid(source) || source.IsDead) return;

		int armorBonus = ByStar(10, 20, 35);
		source.AddAbilityBuff("Unbreakable Resolve", 8f, AbilityId);
		source.AddTempStat("armor", armorBonus, 8f);
	}

	public override void OnAbilityCastFinished(TriggerContext ctx)
	{
		base.OnAbilityCastFinished(ctx);

		var source = ctx.SourceUnit ?? this;
	
		AddDelayedAction(0.35f, () => {
			VFX.PlayOnUnit(source, "shield_white", "origin", 4.0f, new VfxOptions
			{
				Offset = new Vector3(0, 0, 0.03f),
				Id = $"unbreakable_resolve_{source?.GetInstanceId() ?? 0}",
				Follow = true,
				Mui = true,
				AnimationSpeed = 1.0f
			});

			AddTempBuff(
				ResolveBuffKey,
				4.0f
			);
		});
	}

	public override void OnBeforeDamageDealt(TriggerContext ctx, DamageType damageType)
	{
		base.OnBeforeDamageDealt(ctx, damageType);

		// Apply once per attack only
		if (!ctx.IsAttack) return;

		if (HasBuff(ResolveBuffKey))
		{
			int bonusDmg = ByStar(50, 75, 125);
			ctx.ReplaceDamage(ctx.Damage + bonusDmg, ctx.DamageType, ctx.IsCrit);
		}
	}

}

public class RutiDefinition : UnitDefinition
{
	public RutiDefinition()
	{
		Id = 1;
		Name = "Ruti";
		ScenePath = "res://scenes/units/unit_ruti.tscn";
		IconPath = "res://assets/icons/ruti.png";
		Role = "Tank";
		Origins = new[] { "Hero" };
		Traits = new[] { "Knight", "Bruiser" };
		Cost = 2;
		ModelScale = 1.5f;
		attack_type = "melee";
		range = 1;
		AbilityId = RutiAbility.AbilityId;
		damage_point_ratio = 0.35f;
		projectile_speed = 18.0f;

		Animations = new UnitAnimations
		{
			Stand = "Stand",
			Walk = "Walk",
			Attacks = new[] { "Attack - 1", "Attack - 2" },
			Cast = "Spell - 2",
			Death = "Death",
			Win = "Stand - 2"
		};

		SetStar(1, manaMax: 50, manaStart: 10, aspeed: 0.5f);
		SetStar(2, manaMax: 50, manaStart: 10, aspeed: 0.5f);
		SetStar(3, manaMax: 50, manaStart: 10, aspeed: 0.5f);

		Ability = new RutiAbility();
	}
}

public class RutiAbility : UnitAbilityDefinition
{
	public const int AbilityId = 101;

	public override string FormatDescription(string template = null, UnitBase unit = null)
	{
		string formatted = base.FormatDescription(template, unit);

		int bonusDmg = UnitBase.GetLevel(unit) switch
		{
			2 => 75,
			3 => 125,
			_ => 50
		};
		string armor = unit != null ? UnitBase.ByStar(UnitBase.GetLevel(unit), 10, 20, 35).ToString() : "10/20/35";

		return formatted
			.Replace("{bonus_res}", $"[color=#ffdd44]{armor}[/color]")
			.Replace("{res_type}", "[color=#ffdd44]armor[/color]")
			.Replace("{duration}", "8")
			.Replace("{damage_type}", "[color=#ff7777]physical damage[/color]")
			.Replace("{bonus_dmg}", $"[color=#ff7777]{bonusDmg}[/color]")
			.Replace("{armor_perlvl}", $"[color=#ffdd44]10/20/35[/color]")
			.Replace("{bonusDmg_perlvl}", $"[color=#ff7777]50/75/125[/color]");
	}

	public RutiAbility()
	{
		Id = AbilityId;
		Name = "Unbreakable Resolve";
		Description = "Ruti casts a shield gaining {bonus_res} {res_type} for {duration} seconds.\n\nWhile the ability is active, Ruti's attack will deal {bonus_dmg} bonus {damage_type}.\n\nArmor Gained: {armor_perlvl}\nBonus Damage: {bonusDmg_perlvl}";
		RequiresTarget = false;
		Range = 0.0f;
		CastTime = 0.4f;
		Icon = "ruti.png";
	}
}
