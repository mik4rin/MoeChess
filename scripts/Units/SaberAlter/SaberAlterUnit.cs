using System;
using System.Collections.Generic;
using Godot;

public partial class SaberAlterUnit : ChampionUnit
{
	public override int AbilityId => SaberAlterAbility.AbilityId;

	protected override void InitializeUnit()
	{
		UnitName = "Saber";
		IconPath = "res://assets/icons/saber.jpg";
		base.InitializeUnit();
	}

	public override void OnAbilityCast(TriggerContext ctx)
	{
		base.OnAbilityCast(ctx);

		var caster = ctx.SourceUnit ?? this;
		var target = ctx.TargetUnit;
		
		if (target == null) return;

		// Delay to match animation before firing VFX
		AddDelayedAction(1.15f, () =>
		{
			if (!SpecialEffect.IsValidAliveTarget(target)) return;

			// Center wave along the exact horizontal caster -> target line
			Vector3 aimDir = target.GlobalPosition - caster.GlobalPosition;
			aimDir.Y = 0f;
			aimDir = aimDir.LengthSquared() > 0.0001f
				? aimDir.Normalized()
				: VfxSpawnOffset.GetUnitForward(caster, keepLevel: true);

			var magicwave = VFXSystem.FireSkillshot(
				source: caster,
				targetPoint: VfxTargetPoint.TowardHexes(target, 10f),
				vfx: "black_magic_wave",
				options: new VfxOptions
				{
					StartPosition = caster.GlobalPosition + aimDir * 1.25f + new Vector3(0f, 1.85f, 0f),
					ProjectileSpeed = 5f,
					VfxRotation = new Vector3(0f, 0f, 90f),
					Scale = new Vector3(1.15f, 1.0f, 1.2f),
					Hitbox = VfxHitbox.Box(width: 3.3f, height: 0.75f, length: 2.2f)
				}
			);
			if (magicwave == null) return;
			
			// Check for collision
			magicwave.HitUnit += (hitUnit, attacker) =>
			{
				// On impact VFX and dmg
				VFX.PlayOnUnit(hitUnit, "black_magic_wave_impact", new VfxOptions
				{
					Attachment = "chest",
					Scale = Vector3.One * 0.5f
				});

				hitUnit.TakeDamage(
					rawDamage: 200f * (attacker?.Stats?.dmg_multiplier ?? 1f),
					damageType: DamageType.TrueDamage,
					unitSource: attacker,
					damageSource: DamageSource.Ability
				);

			};
		});
	}
}

public class SaberAlterDefinition : UnitDefinition
{
	public SaberAlterDefinition()
	{
		Id = 5;
		Name = "Saber";
		ScenePath = "res://scenes/units/unit_saber_alter.tscn";
		IconPath = "res://assets/icons/saber.jpg";
		Role = "Fighter";
		Origins = new[] { "Holy Grail" };
		Traits = new[] { "Knight" };
		Cost = 4;
		ModelScale = 1.0f;
		attack_type = "melee";
		range = 1;
		AbilityId = SaberAlterAbility.AbilityId;
		damage_point_ratio = 0.35f;
		projectile_speed = 18.0f;

		Animations = new UnitAnimations
		{
			Stand = "Stand",
			Walk = "Walk",
			Attacks = new[] { "Attack 1", "Attack 2" },
			Cast = "Spell Two",
			Death = "Death",
			Win = "Stand 1"
		};

		SetStar(1, manaMax: 30, manaStart: 15, aspeed: 0.55f);
		SetStar(2, manaMax: 30, manaStart: 15, aspeed: 0.55f);
		SetStar(3, manaMax: 30, manaStart: 15, aspeed: 0.55f);

		Ability = new SaberAlterAbility();
	}
}

public class SaberAlterAbility : UnitAbilityDefinition
{
	public const int AbilityId = 105;

	public override string FormatDescription(string template = null, UnitBase unit = null)
	{
		int dmg = Mathf.RoundToInt(200f * (unit?.Stats?.dmg_multiplier ?? 1f));
		return base.FormatDescription(template, unit)
			.Replace("{damage}", $"[b][color=white]{dmg}[/color][/b]")
			.Replace("{damage_type}", "[b][color=white]true damage[/color][/b]");
	}

	public SaberAlterAbility()
	{
		Id = AbilityId;
		Name = "Excalibur Morgan";
		Description = "Releases an overwhelming wave of darkened holy sword energy dealing {damage} {damage_type}, devastating the front line.";
		RequiresTarget = true;
		Range = 4.0f;
		CastTime = 2f;
		Icon = "saber.jpg";
	}
}
