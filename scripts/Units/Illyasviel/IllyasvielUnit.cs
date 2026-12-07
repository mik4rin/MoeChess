using System;
using System.Collections.Generic;
using Godot;

public partial class IllyasvielUnit : ChampionUnit
{
	public override int AbilityId => IllyasvielAbility.AbilityId;

	protected override void InitializeUnit()
	{
		UnitName = "Illyasviel";
		IconPath = "res://assets/icons/illyasviel.jpg";
		base.InitializeUnit();
	}

	private static readonly StarTrailProfile DefaultTrailProfile = new()
	{
		Amount = 10,
		Spread = 0f,
		SizeRatio = 0.25f
	};

	private static readonly StarExplodeProfile DefaultExplodeProfile = new()
	{
		Amount = 8,
		Size = 0.75f,
		Speed = 3.0f,
		Lifetime = 0.8f
	};

	private static readonly StarRayProfile DefaultRayProfile = new()
	{
		Color = new Color("#ffdd44"),
		Count = 15,
		Length = 0.3f,
		GlowStrength = 0.8f,
		GlowRadius = 0.6f
	};

	public override void OnAbilityCast(TriggerContext ctx)
	{
		base.OnAbilityCast(ctx);

		int missileCount = ByStar(2, 3, 4);
		float missileDmg_Base = ByStar(50f, 100f, 175f);
		float missileDmg_apScale = ByStar(0.50f, 1.00f, 1.50f) * AP;
		float damagePerMissile = missileDmg_Base + missileDmg_apScale;

		LaunchMissileVolley(
			ctx,
			targetAttachment: "chest",
			missileCount: missileCount,
			damagePerMissile: damagePerMissile,
			projectileSfx: "star_glow",
			projectileColor: new Color("#ffdd44"),
			projectileScale: new Vector3(0.65f, 0.65f, 0.65f),
			trailSfx: "star_trail",
			trailSfxColor: new Color("#ffdd44"),
			trailSfxProfile: DefaultTrailProfile,
			impactSfx: "star_explode",
			impactColor: new Color("#ffdd44"),
			impactAttachment: "chest",
			impactSfxProfile: DefaultExplodeProfile,
			starRayProfile: DefaultRayProfile,
			speed: 18.0f,
			arcHeight: 2.0f,
			initialDelay: 0.25f,
			interval: 0.15f,
			layerOrder: 20
		);
	}
}

public class IllyasvielDefinition : UnitDefinition
{
	public IllyasvielDefinition()
	{
		Id = 3;
		Name = "Illyasviel von Einzbern";
		ScenePath = "res://scenes/units/unit_illyasviel.tscn";
		Role = "Caster";
		Origins = new[] { "Hero" };
		Traits = new[] { "Mage" };
		Cost = 1;
		ModelScale = 0.8f;
		attack_type = "range";
		range = 4;
		AbilityId = IllyasvielAbility.AbilityId;
		damage_point_ratio = 0.25f;
		projectile_speed = 18.0f;
		sfx_projectile = "proj_magic_sphere";

		Animations = new UnitAnimations
		{
			Stand = "Stand 1",
			Walk = "Walk",
			Attacks = new[] { "Attack 1", "Attack 2" },
			Cast = "Spell Seven",
			Death = "Death",
			Win = "Stand 3"
		};

		SetStar(1, manaMax: 70, manaStart: 20, aspeed: 0.75f);
		SetStar(2, manaMax: 70, manaStart: 20, aspeed: 0.75f);
		SetStar(3, manaMax: 70, manaStart: 20, aspeed: 0.75f);

		Ability = new IllyasvielAbility();
	}
}

public class IllyasvielAbility : UnitAbilityDefinition
{
	public const int AbilityId = 103;

	public override string FormatDescription(string template = null, UnitBase unit = null)
	{
		string formatted = base.FormatDescription(template, unit);

		int star = UnitBase.GetLevel(unit);
		int missileCount_Total = UnitBase.ByStar(star, 2, 3, 4);
		int missileDmg_Base = UnitBase.ByStar(star, 50, 100, 175);
		float apRatio = UnitBase.ByStar(star, 0.50f, 1.00f, 1.50f);
		int missileDmg_apScale = (int)(apRatio * (unit?.AP ?? 0f));

		return formatted
			.Replace("{missile_count}", $"[color=#77c4ff]{missileCount_Total}[/color]")
			.Replace("{main_damage}", $"[color=#77c4ff]{missileDmg_Base}[/color]")
			.Replace("{apscale}", $"[color=#77c4ff]{missileDmg_apScale}[/color]")
			.Replace("{base_dmg}", $"[color=#77c4ff]100/200/300[/color]")
			.Replace("{ap_ratio}", $"[color=#77c4ff]50/100/150%[/color]");
	}

	public override float CalculateDamage(UnitBase caster)
	{
		int star = UnitBase.GetLevel(caster);
		float baseDmg = UnitBase.ByStar(star, 50f, 100f, 175f);
		float apRatio = UnitBase.ByStar(star, 0.80f, 1.0f, 1.25f);
		float apBonus = (caster?.AP ?? 0f) * apRatio;

		float total = baseDmg + apBonus;
		return total * (caster?.Stats?.dmg_multiplier ?? 1.0f);
	}

	public IllyasvielAbility()
	{
		Id = AbilityId;
		Name = "Starburst Missile";
		Description = "Illya fires {missile_count} magic missiles to her targeted enemy, dealing {main_damage} + {apscale} {damage_type} each missile upon impact.\n\nBase Damage: {base_dmg}\nAP Ratio: {ap_ratio} of Ability Power";
		TargetType = "targeted";
		CanCrit = false;
		Range = 10;
		CastTime = 0.55f;
		IsDamagingAbility = false;
		DamageType = DamageType.Magical;
		BaseDamage = 0;
		ScaleBaseDamageWithStar = false;
		TargetLimit = 1;

		Icon = "illya_icon.png";
		ImpactDelay = 0.3f;
		ImpactTrigger = "projectile_hit";
	}
}
