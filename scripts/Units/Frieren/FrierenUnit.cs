using System;
using System.Collections.Generic;
using Godot;

public partial class FrierenUnit : ChampionUnit
{
	public override int AbilityId => FrierenAbility.AbilityId;

	protected override void InitializeUnit()
	{
		UnitName = "Frieren";
		IconPath = "res://assets/icons/frieren.jpeg";
		base.InitializeUnit();
	}

	public override void OnAbilityCast(TriggerContext ctx)
	{
		base.OnAbilityCast(ctx);

		var caster = ctx.SourceUnit ?? this;
		var target = ctx.TargetUnit;
		if (target == null) return;

		SFX.PlayOnUnit(caster, "circle_geometric", "weapon_tip", 1.2f, new SfxOptions
		{
			Route = SfxRoute.Aura,
			FacingDirection = (target.GlobalPosition - caster.GlobalPosition).Normalized(),
			Scale = new Vector3(0.75f, 0.75f, 0.75f)
		});

		float baseDamage = UnitAbilities.GetDefinition(AbilityId)?.CalculateDamage(caster) ?? 0f;
		float bonusApDamage = caster.AP * 0.75f;

		FireBeamStrike(
			target: target,
			sfx: "beam",
			delay: 0.45f,
			duration: 0.7f,
			sourceAttachment: "weapon_tip",
			targetAttachment: "chest",
			projectileSpeed: 80.0f,
			onHit: hitUnit =>
			{
				bool isHighHp = hitUnit.Stats != null && hitUnit.Stats.health_current >= (hitUnit.Stats.health_max * 0.50f);
				float totalDamage = isHighHp ? (baseDamage + bonusApDamage) : baseDamage;

				DealAbilityDamage(hitUnit, totalDamage, DamageType.Magical);
			}
		);
	}

}

public class FrierenDefinition : UnitDefinition
{
	public FrierenDefinition()
	{
		Id = 4;
		Name = "Frieren";
		ScenePath = "res://scenes/units/unit_frieren.tscn";
		IconPath = "res://assets/icons/frieren.jpeg";
		Role = "Caster";
		Origins = new[] { "Hero", "Master" };
		Traits = new[] { "Mage" };
		Cost = 2;
		ModelScale = 1.45f;
		attack_type = "range";
		range = 4;
		AbilityId = FrierenAbility.AbilityId;
		damage_point_ratio = 0.35f;
		projectile_speed = 18.0f;
		sfx_projectile = "proj_magic_sphere";

		Animations = new UnitAnimations
		{
			Stand = "Stand",
			Walk = "Walk",
			Attacks = new[] { "Attack - 1", "Attack - 2", "Attack - 3" },
			Cast = "Spell One",
			Death = "Death",
			Win = "Stand Victory"
		};

		SetStar(1, manaMax: 70, manaStart: 20, aspeed: 0.6f);
		SetStar(2, manaMax: 70, manaStart: 20, aspeed: 0.6f);
		SetStar(3, manaMax: 70, manaStart: 20, aspeed: 0.6f);

		Ability = new FrierenAbility();
	}
}

public class FrierenAbility : UnitAbilityDefinition
{
	public const int AbilityId = 104;

	public override string FormatDescription(string template = null, UnitBase unit = null)
	{
		string formatted = base.FormatDescription(template, unit);

		// Get live AP and calculate bonus
		float ap = unit?.AP ?? 0f;
		float bonusDmgRatio = 0.75f;
		int bonusDmg = (int)(ap * bonusDmgRatio);

		int star = UnitBase.GetLevel(unit);

		float baseDmg = UnitBase.ByStar(star, 200f, 250f, 350f);
		float apRatio = UnitBase.ByStar(star, 1f, 1.25f, 1.5f);

		// Replace {bonus_ap_dmg} and {bonus_damage_type}
		return formatted
			.Replace("{base_damage}", $"[color=#77c4ff]{(int)baseDmg}[/color]")
			.Replace("{apScale}", $"[color=#77c4ff]{apRatio * ap}[/color]")
			.Replace("{bonus_ap_dmg}", $"[color=#77c4ff]{bonusDmg}[/color]")
			.Replace("{base_dmg}", $"[color=#77c4ff]200/250/350[/color]")
			.Replace("{ap_ratio}", $"[color=#77c4ff]100/125/150%[/color]")
			.Replace("{bonus_dmg_ratio}", $"[color=#77c4ff]{bonusDmgRatio * 100}%[/color]");
	}

	public override float CalculateDamage(UnitBase caster)
	{
		int star = UnitBase.GetLevel(caster);

		float baseDmg = star switch
		{
			2 => 250f,
			3 => 350f,
			_ => 200f
		};

		float apRatio = star switch
		{
			2 => 1.25f,
			3 => 1.5f,
			_ => 1f
		};

		float apBonus = (caster?.Stats?.ap ?? 0f) * apRatio;

		float total = baseDmg + apBonus;
		return total * (caster?.Stats?.dmg_multiplier ?? 1.0f);
	}

	public FrierenAbility()
	{
		Id = AbilityId;
		Name = "Zoltraak";
		Description = "Frieren fires a beam to her target dealing {base_damage} + {apScale} {damage_type}.\n\nIf target's current HP is greater than 50%, Frieren deals {bonus_ap_dmg} bonus damage.\n\nBase Damage: {base_dmg}\nAP Ratio: {ap_ratio} of Ability Power\nBonus Damage: {bonus_dmg_ratio} of Ability Power";
		TargetType = "targeted";
		CanCrit = false;
		Range = 4.0f;
		CastTime = 1.2f;
		IsDamagingAbility = false;
		DamageType = DamageType.Magical;
		TargetLimit = 1;
		
		// SFX Configuration
		Icon = "frieren.jpeg";
		ImpactDelay = 0.55f;
		ImpactTrigger = "projectile_hit";
	}
}
