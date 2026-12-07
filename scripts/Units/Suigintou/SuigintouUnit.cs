using System;
using System.Collections.Generic;
using Godot;

public partial class SuigintouUnit : ChampionUnit
{
	public override int AbilityId => SuigintouAbility.AbilityId;

	protected override void InitializeUnit()
	{
		UnitName = "Suigintou";
		IconPath = "res://assets/icons/suigintou.jpg";
		if (!ExcludedOutlineMeshes.Contains("3")) ExcludedOutlineMeshes.Add("3");
		if (!ExcludedOutlineMeshes.Contains("3_003")) ExcludedOutlineMeshes.Add("3_003");
		FixMaterials();
		base.InitializeUnit();
	}

	public override void _Ready()
	{
		base._Ready();
		FixMaterials();
	}

	private bool _materialsFixed = false;

	private void FixMaterials()
	{
		if (_materialsFixed) return;
		var visual = VisualModel ?? GetNodeOrNull<Node3D>("VisualModel");
		if (visual != null)
		{
			UnitMeshOptimizer.ApplySuigintouMaterialFixes(visual);
			_materialsFixed = true;
		}
	}

	public override void OnAbilityCast(TriggerContext ctx)
	{
		base.OnAbilityCast(ctx);

		int featherCount = ByStar(3, 4, 6);

		float damagePerFeather = UnitAbilities.GetDefinition(AbilityId)?.CalculateDamage(this) ?? 0f;

		LaunchMissileVolley(
			ctx,
			missileCount: featherCount,
			damagePerMissile: damagePerFeather,
			projectileSfx: "slash",
			impactSfx: "slash",
			speed: 22.0f,
			arcHeight: 1.2f,
			initialDelay: 0.35f,
			interval: 0.12f,
			damageType: DamageType.Magical,
			projectileColor: new Color("#1a0033"),
			impactColor: new Color("#3b0066"),
			startAttachment: "chest",
			targetAttachment: "chest",
			impactAttachment: "chest",
			layerOrder: 15,
			impactLayerOrder: 20
		);
	}
}

public class SuigintouDefinition : UnitDefinition
{
	public SuigintouDefinition()
	{
		Id = 6;
		Name = "Suigintou";
		ScenePath = "res://scenes/units/unit_suigintou.tscn";
		IconPath = "res://assets/icons/suigintou.jpg";
		Role = "Caster";
		Origins = new[] { "Darkness" };
		Traits = new[] { "Fatalist" };
		Cost = 3;
		attack_type = "range";
		range = 3;
		AbilityId = SuigintouAbility.AbilityId;
		damage_point_ratio = 0.35f;
		projectile_speed = 20.0f;
		sfx_projectile = "slash";

		ModelScale = 0.0025f;

		Animations = new UnitAnimations
		{
			Stand = "Stand",
			Walk = "walk",
			Attacks = new[] { "attack 1", "attack 2", "attack 3" },
			Cast = "spell 1",
			Death = "death",
			Win = "Stand 2"
		};

		SetStar(1, manaMax: 80, manaStart: 25, aspeed: 0.70f);
		SetStar(2, manaMax: 80, manaStart: 25, aspeed: 0.70f);
		SetStar(3, manaMax: 80, manaStart: 25, aspeed: 0.70f);

		Ability = new SuigintouAbility();
	}
}

public class SuigintouAbility : UnitAbilityDefinition
{
	public const int AbilityId = 106;

	public float GetAP(UnitBase unit) => unit?.Stats?.ap ?? 0f;

	public override string FormatDescription(string template = null, UnitBase unit = null)
	{
		string formatted = base.FormatDescription(template, unit);

		int count = UnitBase.GetLevel(unit) switch
		{
			2 => 4,
			3 => 6,
			_ => 3
		};

		int dmgBase = UnitBase.GetLevel(unit) switch
		{
			2 => 90,
			3 => 140,
			_ => 60
		};

		int apBonus = UnitBase.GetLevel(unit) switch
		{
			2 => (int)(0.60f * GetAP(unit)),
			3 => (int)(0.80f * GetAP(unit)),
			_ => (int)(0.40f * GetAP(unit))
		};

		return formatted
			.Replace("{feather_count}", $"[color=#b388ff]{count}[/color]")
			.Replace("{damage_per_feather}", $"[color=#b388ff]{dmgBase + apBonus}[/color]")
			.Replace("{base_dmg}", $"[color=#b388ff]60/90/140[/color]")
			.Replace("{ap_ratio}", $"[color=#b388ff]40/60/80%[/color]");
	}

	public override float CalculateDamage(UnitBase caster)
	{
		int star = UnitBase.GetLevel(caster);

		float baseDmg = star switch
		{
			2 => 90f,
			3 => 140f,
			_ => 60f
		};

		float apRatio = star switch
		{
			2 => 0.60f,
			3 => 0.80f,
			_ => 0.40f
		};

		float apBonus = (caster?.Stats?.ap ?? 0f) * apRatio;
		float total = baseDmg + apBonus;
		return total * (caster?.Stats?.dmg_multiplier ?? 1.0f);
	}

	public SuigintouAbility()
	{
		Id = AbilityId;
		Name = "Black Feathers";
		Description = "Suigintou launches a barrage of {feather_count} black feather darts, each dealing {damage_per_feather} {damage_type} upon impact.\n\nBase Damage per Feather: {base_dmg}\nAP Ratio: {ap_ratio} of Ability Power";
		TargetType = "targeted";
		CanCrit = false;
		Range = 4.0f;
		CastTime = 0.6f;
		IsDamagingAbility = false;
		DamageType = DamageType.Magical;
		BaseDamage = 60;
		ScaleBaseDamageWithStar = false;
		TargetLimit = 1;

		Icon = "suigintou_penn_yumao.png";
		ImpactDelay = 0.35f;
		ImpactTrigger = "projectile_hit";
	}
}
