using System.Linq;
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

		VFX.PlayOnUnit(caster, "slash_steel", "weapon", 0.8f);

		AddDelayedAction(0.3f, () =>
		{
			var hitTarget = target;
			if (hitTarget == null || !GodotObject.IsInstanceValid(hitTarget) || hitTarget.IsQueuedForDeletion()
				|| hitTarget.IsDead || hitTarget.CurrentState != UnitState.OnField || !caster.IsEnemyTo(hitTarget))
			{
				hitTarget = caster.FindTargets(1, enemiesOnly: true, maxDistance: 2.5f * 2.85f).FirstOrDefault();
			}

			if (hitTarget == null) return;
			VFX.PlayOnUnit(hitTarget, "slash", "chest", 1.0f);
			DealAbilityDamage(hitTarget, SetsunaAbility.CalculateDamage(caster), DamageType.Physical);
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

	public static float CalculateDamage(UnitBase caster)
	{
		int star = UnitBase.GetLevel(caster);
		float baseDmg = 150f * star + (caster?.AP ?? 0f);
		float adBonus = (caster?.AD ?? 0f) * star;
		return (baseDmg + adBonus) * (caster?.Stats?.dmg_multiplier ?? 1f);
	}

	public override string FormatDescription(string template = null, UnitBase unit = null)
	{
		string damage = unit != null ? $"({Mathf.RoundToInt(CalculateDamage(unit))})" : "(150/300/450)";
		return base.FormatDescription(template, unit)
			.Replace("{damage}", $"[color=#ff7777]{damage}[/color]")
			.Replace("{damage_type}", "[color=#ff7777]physical damage[/color]");
	}

	public SetsunaAbility()
	{
		Id = AbilityId;
		Name = "Crescent Slash";
		Description = "Slashes target in a swift arc dealing {damage} {damage_type} that can critically strike.";
		RequiresTarget = true;
		Range = 2.5f;
		CastTime = 0.8f;
		Icon = "setsuna.png";
	}
}
