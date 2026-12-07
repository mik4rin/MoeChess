using System;
using System.Collections.Generic;
using System.Linq;
using System.Runtime.CompilerServices;
using Godot;

public partial class MisakaUnit : ChampionUnit
{
	public override int AbilityId => MisakaAbility.AbilityId;

	protected override void InitializeUnit()
	{
		UnitName = "Misaka";
		IconPath = "res://assets/icons/misaka.png";
		if (!ExcludedOutlineMeshes.Contains("Just Another Model")) ExcludedOutlineMeshes.Add("Just Another Model");
		base.InitializeUnit();
	}

	public override bool RequiresStrongestUnit => true;

	public override bool IsStrongestOnField()
	{
		if (IsStrongestUnit) return true;
		var strongest = GetStrongestVersionInPlayerBoard();
		return strongest == null || ReferenceEquals(strongest, this);
	}

	// Esper synergy formulas (reusable helpers)
	public static int GetBonusTargetLimit(int takedowns) => Math.Min(takedowns / 5, 5);
	public static float GetBonusTrueDmgRate(int takedowns) => 0.03f * Math.Max(takedowns - 25, 0);

	public static int GetTakedownsForPlayer(int playerId)
	{
		var p = PlayerManager.Instance?.GetPlayer(playerId);
		return p?.GetCounter("esper_takedowns") ?? 0;
	}

	public override void OnCombatStart(TriggerContext ctx)
	{
		base.OnCombatStart(ctx);

		int bonus = 0;
		if (CurrentState == UnitState.OnField && GetSynergyTier("Esper") > 0 && IsStrongestOnField())
		{
			int takedowns = (int)UnitStackManager.GetStack(this, "esper_takedowns");
			bonus = GetBonusTargetLimit(takedowns);
		}

		SetTargetLimitBonus(bonus);
	}

	// Each takedown by player's strongest Misaka increases their shared counter
	public override void OnTakedown(UnitBase victim, bool isKill)
	{
		base.OnTakedown(victim, isKill);

		if (IsDead || CurrentState != UnitState.OnField) return;
		if (!IsStrongestOnField() || GetSynergyTier("Esper") <= 0) return;

		int takedowns = (int)UnitStackManager.AddStack(this, "esper_takedowns", 1);
		int bonusLimit = GetBonusTargetLimit(takedowns);
		SetTargetLimitBonus(bonusLimit, 0f);

		UpdateEsperSynergyDescription(takedowns);
	}

	private void UpdateEsperSynergyDescription(int takedowns)
	{
		float trueDmgBonus = GetBonusTrueDmgRate(takedowns);
		SynergyTable.UpdateDescriptionAndVariables(
			playerNumber: EffectivePlayerNumber,
			idOrName: "esper",
			description: "Every 5 takedowns of your strongest Misaka will increase her ability target limit by 1 (max 5).\n\nAt max limit, she deals {unitBonusStat_value_1} bonus {unitBonusStat_type_1} for each succeeding takedown.\n\nTakedowns: {takedowns}\nBonus True Damage: {trueDmg}%",
			variables: new Dictionary<string, string>
			{
				{ "unitBonusStat_value_1", SynergyTable.Values.Esper_BonusStat_1_String },
				{ "unitBonusStat_type_1", "true damage" },
				{ "takedowns", Convert.ToString(takedowns) },
				{ "trueDmg", Convert.ToString((int)(trueDmgBonus * 100)) }
			});
	}

	public override void OnAbilityCast(TriggerContext ctx)
	{
		base.OnAbilityCast(ctx);

		var caster = ctx.SourceUnit ?? this;
		if (caster == null) return;

		float ap = caster.AP;
		int star = UnitBase.GetLevel(caster);
		float currentAS = caster.AS;
		float asDelta = currentAS * MisakaAbility.ByStar(MisakaAbility.AttackSpd, star);

		if (caster.CurrentScenePath == "res://scenes/units/unit_misaka_shift.tscn")
		{
			float altModifier = MisakaAbility.ByStar(MisakaAbility.AltModifier, star);
			float totalDmg = ap * altModifier;

			AddDelayedAction(0.45f, () =>
			{
				bool isStrongestEsper = (caster is MisakaUnit mCaster ? mCaster.IsStrongestOnField() : IsStrongestOnField()) && caster.GetSynergyTier("Esper") > 0;
				int pId = caster.EffectivePlayerNumber;
				int takedowns = isStrongestEsper ? GetTakedownsForPlayer(pId) : 0;
				float trueDmgRate = isStrongestEsper ? GetBonusTrueDmgRate(takedowns) : 0f;
				int bonusLimit = isStrongestEsper ? GetBonusTargetLimit(takedowns) : 0;
				int targetLimit = Math.Max(1, 1 + bonusLimit);

				var resolvedTargets = new List<UnitBase>();
				UnitBase primary = ctx.TargetUnit ?? caster.CombatAI?.CurrentTarget;
				if (primary != null && GodotObject.IsInstanceValid(primary) && !primary.IsDead)
				{
					resolvedTargets.Add(primary);
				}

				if (isStrongestEsper && ctx.AffectedUnits != null)
				{
					foreach (var u in ctx.AffectedUnits)
					{
						if (resolvedTargets.Count >= targetLimit) break;
						if (u != null && GodotObject.IsInstanceValid(u) && !u.IsDead && u.CurrentState == UnitState.OnField && u.IsInsideTree() && !resolvedTargets.Contains(u))
						{
							resolvedTargets.Add(u);
						}
					}
				}

				if (isStrongestEsper && resolvedTargets.Count < targetLimit)
				{
					var extraCandidates = caster.FindTargets(targetLimit, enemiesOnly: true);
					foreach (var extra in extraCandidates)
					{
						if (resolvedTargets.Count >= targetLimit) break;
						if (extra != null && GodotObject.IsInstanceValid(extra) && !extra.IsDead && extra.CurrentState == UnitState.OnField && extra.IsInsideTree() && !resolvedTargets.Contains(extra))
						{
							resolvedTargets.Add(extra);
						}
					}
				}

				if (resolvedTargets.Count == 0)
				{
					var fallback = caster.CombatAI?.FindNearestEnemy();
					if (fallback != null && !fallback.IsDead && fallback.CurrentState == UnitState.OnField && fallback.IsInsideTree())
					{
						resolvedTargets.Add(fallback);
					}
				}

				foreach (var t in resolvedTargets)
				{
					if (t == null || !GodotObject.IsInstanceValid(t) || t.IsDead) continue;
					FireMisakaBeam(caster, t, totalDmg, trueDmgRate);
				}
			});	

			caster.AddTempStat("atk_spd", asDelta, 0f);
		}
		else
		{
			float baseHP = MisakaAbility.ByStar(MisakaAbility.BaseHP, star);
			int totalBonusHP = (int)Math.Round(baseHP + (2f * ap));

			AddDelayedAction(1.25f, () =>
			{
				caster.AddTempStat("health_max", totalBonusHP, 0f);
				caster.AddTempStat("atk_spd", asDelta, 0f);
				caster.SwitchVisualModel("res://scenes/units/unit_misaka_shift.tscn", cast: "spell 1");
				
				SFX.PlayAtPoint(
					caster.GetPosition(), 
					"lightning_strike",
					new SfxOptions
					{
						Source = caster,
						SourceUnit = caster,
						Parent = caster.GetParent(),
						Scale = Vector3.One * 1.75f,
						Duration = 2f,
						AnimationSpeed = 0.5f
					}
				);
				
			});
		}
	}

	private static void FireMisakaBeam(UnitBase caster, UnitBase target, float baseDmg, float trueDmgRate, bool? isCrit = null)
	{
		if (caster is ChampionUnit champion)
		{
			champion.FireBeamStrike(
				target: target,
				sfx: "lightning_arc_beam",
				delay: 0f,
				duration: 0.5f,
				sourceAttachment: "hand_right",
				targetAttachment: "chest",
				projectileSpeed: 200.0f,
				onHit: hitUnit => ApplyBeamDamage(caster, hitUnit, baseDmg, trueDmgRate, isCrit)
			);
		}
		else
		{
			ApplyBeamDamage(caster, target, baseDmg, trueDmgRate, isCrit);
		}
	}

	private static void ApplyBeamDamage(UnitBase caster, UnitBase hitUnit, float baseDmg, float trueDmgRate, bool? isCrit = null)
	{
		if (hitUnit == null || !GodotObject.IsInstanceValid(hitUnit) || hitUnit.IsDead) return;

		var unitSource = GodotObject.IsInstanceValid(caster) && !caster.IsDead ? caster : null;

		// 1. Apply primary magical damage first
		hitUnit.TakeDamage(baseDmg, DamageType.Magical, unitSource: unitSource, isCrit: isCrit, damageSource: DamageSource.Ability);

		// 2. Apply bonus true damage after dealing beam's magic damage
		if (trueDmgRate > 0f)
		{
			float trueDmg = baseDmg * trueDmgRate;
			if (GodotObject.IsInstanceValid(hitUnit) && !hitUnit.IsDead)
			{
				hitUnit.TakeDamage(trueDmg, DamageType.TrueDamage, unitSource: unitSource, isCrit: isCrit, damageSource: DamageSource.Ability);
			}
			else if (GodotObject.IsInstanceValid(hitUnit))
			{
				caster?.RecordDamageDealt(DamageType.TrueDamage, trueDmg);
				CombatEvents.EmitDamageDealt(caster, hitUnit, DamageType.TrueDamage, trueDmg, isCrit ?? false, DamageSource.Ability);
			}
		}
	}

	public override void OnDamageDealt(TriggerContext ctx)
	{
		base.OnDamageDealt(ctx);

		if (!ctx.IsAttack) return;

		SFX.PlayOnUnit(
			ctx.TargetUnit,
			"hit_lightning",
			new SfxOptions
			{
				Attachment = "chest",
				TargetAttachment = "chest",
				Duration = 1.5f,
				AnimationSpeed = 0.8f,
				LayerOrder = 255
			}
		);
	}

	public override void OnCombatEnd(TriggerContext ctx)
	{
		base.OnCombatEnd(ctx);
		ClearTempBuffs(true);
		ResetVisualModel();
	}
}

public class MisakaDefinition : UnitDefinition
{
	public MisakaDefinition()
	{
		Id = 9;
		Name = "Misaka";
		ScenePath = "res://scenes/units/unit_misaka.tscn";
		IconPath = "res://assets/icons/misaka.png";
		Role = "Assassin";
		Origins = new[] { "Esper" };
		Cost = 5;
		AbilityId = MisakaAbility.AbilityId;		
		ModelScale = 0.019f;

		// Attack
		attack_type = "ranged";
		range = 4;
		damage_point_ratio = 0.35f;
		projectile_speed = 18.0f;
		sfx_projectile = "lightning_bolt_projectile";
		attach_source = "chest";
		attach_target = "chest";
		scale_sfx = 0.85f;

		Animations = new UnitAnimations
		{
			Stand = "Stand",
			Walk = "walk",
			Attacks = new[] { "attack 1", "attack 2" },
			Cast = "spell 5",
			Death = "death",
			Win = "Stand 2"
		};

		SetStar(1, manaMax: 50, manaStart: 0, aspeed: 0.6f);
		SetStar(2, manaMax: 50, manaStart: 0, aspeed: 0.6f);
		SetStar(3, manaMax: 50, manaStart: 0, aspeed: 0.6f);

		Ability = new MisakaAbility();
	}
}

public class MisakaAbility : UnitAbilityDefinition
{
	public const int AbilityId = 109;

	// Index 0/1/2 = star 1/2/3
	public static readonly float[] BaseHP = { 350f, 500f, 10000f };
	public static readonly float[] AttackSpd = { 0.5f, 0.85f, 2f };
	public static readonly float[] AltModifier = { 7.5f, 15f, 30f };

	public static float ByStar(float[] values, int star) => values[Math.Clamp(star, 1, values.Length) - 1];
	static string PerStar(float[] values, float scale = 1f) => string.Join("/", values.Select(v => v * scale));

	public override string FormatDescription(string template = null, UnitBase unit = null)
	{
		string formatted = base.FormatDescription(template, unit);

		// Get AP
		float ap = unit?.AP ?? 0f;
		float modifier = 2;
		float bonusHPperAP = modifier * ap;
		
		int star = UnitBase.GetLevel(unit);

		float baseHP = ByStar(BaseHP, star);
		float attackSPD = ByStar(AttackSpd, star);
		float alt_modifier = ByStar(AltModifier, star);

		// Replace {bonus_ap_dmg} and {bonus_damage_type}
		return formatted
			.Replace("{bonusHP_base}", $"[color=#33D959]{baseHP}[/color]")
			.Replace("{bonusHP_APbonus}", $"[color=#33D959]{bonusHPperAP}[/color]")
			.Replace("{bonusAtkSpd}", $"[color=#77c4ff]{attackSPD * 100}%[/color]")
			.Replace("{bonusHP_perlvl}", $"[color=#33D959]{PerStar(BaseHP)}[/color]")
			.Replace("{bonusAS_perlvl}", $"[color=#77c4ff]{PerStar(AttackSpd, 100f)}%[/color]")
			.Replace("{bonusApHp_perlvl}", $"[color=#77c4ff]{modifier * 100}%[/color]")
			.Replace("{altform_dmg}", $"[color=#77c4ff]{PerStar(AltModifier, 100f)}%[/color]")
			.Replace("{altform_dmgamount}", $"[color=#77c4ff]{alt_modifier * ap}[/color]")
			.Replace("{altform_dmgType}", $"[color=#77c4ff]magical damage[/color]")
			;
	}

	public MisakaAbility()
	{
		Id = AbilityId;
		Name = "Level Shift";
		Description = "Misaka transform into her 6th level form for the rest of the combat.\n\nWhile transformed, Misaka gains {bonusHP_base} + {bonusHP_APbonus} bonus health and {bonusAtkSpd} bonus stacking attack speed. Misaka also shifts her ability into a deadlier one: Blasting an electrical energy dealing {altform_dmgamount} {altform_dmgType}.\n\nBase Health: {bonusHP_perlvl}\nBonus Health: {bonusApHp_perlvl} of Ability Power\nBonus Attack Speed: {bonusAS_perlvl}\nAlternate Form Damage: {altform_dmg} of Ability Power";
		TargetType = "targeted_aoe";
		CanCrit = false;
		CastTime = 1.25f;
		IsDamagingAbility = false;
		DamageType = DamageType.Magical;
		TargetLimit = 1;
		Range = 20;
	}
}
