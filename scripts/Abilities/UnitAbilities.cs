using System;
using System.Collections.Generic;
using Godot;

public enum DamageDisplayMode
{
	Breakdown, // e.g. "... dealing (50 + 40) magic damage ..."
	Total,     // e.g. "... dealing (90) magic damage ..."
	Both       // e.g. "... dealing (50 + 40) [90] magic damage ..."
}

public enum StatScalingSource
{
	AbilityPower, // ap (flat ability damage bonus)
	AttackDamage, // atk_dmg
	AttackSpeed,  // atk_spd
	MaxHealth,    // health_total
	Armor,        // armor
	MagicResist,  // magicres
	Mana,         // mana_total
	Custom        // Custom lambda / formula
}


public class AbilityStatScaling
{
	public StatScalingSource Stat { get; set; } = StatScalingSource.AbilityPower;
	public float Ratio { get; set; } = 0f;
	public float BaseOffset { get; set; } = 0f;
	public float[] PerStarRatios { get; set; } = null;
	public Func<UnitStats, int, float> CustomCalculator { get; set; } = null;

	public AbilityStatScaling() { }

	public AbilityStatScaling(StatScalingSource stat, float ratio, float baseOffset = 0f)
	{
		Stat = stat;
		Ratio = ratio;
		BaseOffset = baseOffset;
	}

	public AbilityStatScaling(StatScalingSource stat, float[] perStarRatios)
	{
		Stat = stat;
		PerStarRatios = perStarRatios;
	}

	public virtual float GetRatio(int starLevel)
	{
		if (PerStarRatios != null && PerStarRatios.Length > 0)
		{
			int idx = Mathf.Clamp(starLevel - 1, 0, PerStarRatios.Length - 1);
			return PerStarRatios[idx];
		}
		return (Ratio * starLevel) + BaseOffset;
	}

	public virtual float CalculateBonus(UnitStats stats, int starLevel)
	{
		if (CustomCalculator != null)
			return CustomCalculator(stats, starLevel);

		if (stats == null) return 0f;

		float ratio = GetRatio(starLevel);
		float statVal = GetStatValue(stats, Stat);

		return statVal * ratio;
	}

	public static float GetStatValue(UnitStats stats, StatScalingSource source)
	{
		if (stats == null) return 0f;
		return source switch
		{
			StatScalingSource.AbilityPower => stats.ap,
			StatScalingSource.AttackDamage => stats.atk_dmg,
			StatScalingSource.AttackSpeed => stats.atk_spd,
			StatScalingSource.MaxHealth => stats.health_total,
			StatScalingSource.Armor => stats.armor,
			StatScalingSource.MagicResist => stats.magicres,
			StatScalingSource.Mana => stats.mana_total,
			_ => 0f
		};
	}
}

public class UnitAbilityDefinition
{
	public int Id { get; set; }
	public string Name { get; set; } = "";
	public string Description { get; set; } = "";
	public string TargetType { get; set; } = "targeted_unit";
	public bool CanCrit { get; set; } = false;
	public float Range { get; set; } = 3.0f;
	public float CastTime { get; set; } = 0.5f;
	public bool IsChanneling { get; set; } = false;
	public bool DealsPeriodicDamage { get; set; } = false;
	public float TickInterval { get; set; } = 0.25f;
	public float DamagePerSecond { get; set; } = 0f;
	public int TicksPerSecond { get; set; } = 0;

	public bool IsPeriodicOrChanneling =>
		IsChanneling || DealsPeriodicDamage || DamagePerSecond > 0f || TicksPerSecond > 0;

	public bool DealsOncePerCast => !IsPeriodicOrChanneling;

	public bool IsTargetedAbility =>
		!string.Equals(TargetType, "non_targeted", StringComparison.OrdinalIgnoreCase) &&
		!string.Equals(TargetType, "self", StringComparison.OrdinalIgnoreCase);

	public Action<AbilityInstance, UnitBase, UnitBase> OnTick { get; set; }

	public bool IsDamagingAbility { get; set; } = true;
	public DamageType DamageType { get; set; } = DamageType.Magical;
	public float BaseDamage { get; set; } = 0f;
	public bool ScaleBaseDamageWithStar { get; set; } = true;
	public float[] PerStarBaseDamage { get; set; } = null;
	public int TargetLimit { get; set; } = 1;
	public int[] PerStarTargetLimit { get; set; } = null;

	// Set Target Limit per Star Lv
	public virtual int GetTargetLimit(int starLevel)
	{
		if (PerStarTargetLimit != null && PerStarTargetLimit.Length > 0)
	{
		int idx = Mathf.Clamp(starLevel - 1, 0, PerStarTargetLimit.Length - 1);
		return PerStarTargetLimit[idx];
	}
	return TargetLimit;
	}

	// Display configuration
	public DamageDisplayMode DisplayMode { get; set; } = DamageDisplayMode.Breakdown;
	public bool WrapInParentheses { get; set; } = true;
	public bool ColorizeBreakdownByStat { get; set; } = false;

	// Extensible stat scalings list
	public List<AbilityStatScaling> Scalings { get; set; } = new();

	// Convenience properties for easy configuration
	public float AdRatio { get; set; } = 0f;
	public float AdBaseOffset { get; set; } = 0f;
	public float AsRatio { get; set; } = 0f;
	public float AsBaseOffset { get; set; } = 0f;
	public float HpRatio { get; set; } = 0f;
	public float HpBaseOffset { get; set; } = 0f;
	public float ArmorRatio { get; set; } = 0f;
	public float ArmorBaseOffset { get; set; } = 0f;
	public float MrRatio { get; set; } = 0f;
	public float MrBaseOffset { get; set; } = 0f;


	// Non-damaging / buff properties (e.g. Armor / MR buffs)
	public int[] ResistanceValues { get; set; } = Array.Empty<int>();
	public bool GrantsArmor { get; set; } = false;
	public bool GrantsMagicRes { get; set; } = false;
	public float Duration { get; set; } = 0f;
	public bool IsInstantaneous => Duration <= 0f;
	public bool HasDuration => Duration > 0f;
	public string BuffName { get; set; } = "";

	public virtual int GetResistanceBonus(int starLevel)
	{
		if (ResistanceValues == null || ResistanceValues.Length == 0) return 0;
		int idx = Mathf.Clamp(starLevel - 1, 0, ResistanceValues.Length - 1);
		return ResistanceValues[idx];
	}

	// Configurable temporary stat buffs for any ability
	public int[] BonusAdValues { get; set; } = Array.Empty<int>();
	public int[] BonusApValues { get; set; } = Array.Empty<int>();
	public float[] BonusAsValues { get; set; } = Array.Empty<float>();
	public float[] BonusMsValues { get; set; } = Array.Empty<float>();

	// Custom delegate for unit-specific ability execution
	public Action<AbilityInstance, UnitBase, UnitBase, List<UnitBase>> OnExecute { get; set; }

	public virtual void Execute(AbilityInstance instance, UnitBase caster, UnitBase target, List<UnitBase> affected)
	{
		if (caster != null && GodotObject.IsInstanceValid(caster) && Duration > 0f)
		{
			string bName = !string.IsNullOrEmpty(BuffName) ? BuffName : Name;
			caster.AddAbilityBuff(bName, Duration, Id);
		}

		if (OnExecute != null)
		{
			OnExecute(instance, caster, target, affected);
			return;
		}

		// Built-in handling for temporary stat buffs
		if (caster != null && GodotObject.IsInstanceValid(caster))
		{
			int star = caster.Stats?.star_lv ?? 1;
			int bonusRes = GetResistanceBonus(star);
			if (GrantsArmor && bonusRes != 0)
				caster.AddTempStat("armor", bonusRes, Duration);
			if (GrantsMagicRes && bonusRes != 0)
				caster.AddTempStat("magicres", bonusRes, Duration);
			if (BonusAdValues != null && BonusAdValues.Length > 0)
				caster.AddTempStat("atk_dmg", BonusAdValues[Mathf.Clamp(star - 1, 0, BonusAdValues.Length - 1)], Duration);
			if (BonusApValues != null && BonusApValues.Length > 0)
				caster.AddTempStat("ap", BonusApValues[Mathf.Clamp(star - 1, 0, BonusApValues.Length - 1)], Duration);
			if (BonusAsValues != null && BonusAsValues.Length > 0)
				caster.AddTempStat("atk_spd", BonusAsValues[Mathf.Clamp(star - 1, 0, BonusAsValues.Length - 1)], Duration);
			if (BonusMsValues != null && BonusMsValues.Length > 0)
				caster.AddTempStat("ms", BonusMsValues[Mathf.Clamp(star - 1, 0, BonusMsValues.Length - 1)], Duration);
		}
	}

	// Visual & Timing Configuration
	public string Icon { get; set; } = "";
	public float ImpactDelay { get; set; } = -1.0f;
	public string ImpactTrigger { get; set; } = "";
	public float ProjectileSpeed { get; set; } = 0.0f;

	// Custom formatter override if needed
	public Func<UnitAbilityDefinition, string, UnitBase, string> CustomFormatter { get; set; }

	public static int RoundDamage(float val)
	{
		return (int)Math.Round(val, MidpointRounding.AwayFromZero);
	}

	private List<AbilityStatScaling> _cachedScalings;

	public UnitAbilityDefinition AddScaling(StatScalingSource stat, float ratio, float baseOffset = 0f)
	{
		Scalings.Add(new AbilityStatScaling(stat, ratio, baseOffset));
		_cachedScalings = null;
		return this;
	}

	public UnitAbilityDefinition AddScaling(StatScalingSource stat, float[] perStarRatios)
	{
		Scalings.Add(new AbilityStatScaling(stat, perStarRatios));
		_cachedScalings = null;
		return this;
	}

	public UnitAbilityDefinition AddCustomScaling(Func<UnitStats, int, float> calculator)
	{
		Scalings.Add(new AbilityStatScaling { CustomCalculator = calculator });
		_cachedScalings = null;
		return this;
	}

	public List<AbilityStatScaling> GetAllScalings()
	{
		if (_cachedScalings != null) return _cachedScalings;

		var list = new List<AbilityStatScaling>(Scalings);

		// Include scalings configured via convenience properties if not already present
		if (!list.Exists(s => s.Stat == StatScalingSource.AttackDamage) && (AdRatio > 0.0001f || AdBaseOffset > 0.0001f))
		{
			list.Add(new AbilityStatScaling(StatScalingSource.AttackDamage, AdRatio, AdBaseOffset));
		}
		if (!list.Exists(s => s.Stat == StatScalingSource.AttackSpeed) && (AsRatio > 0.0001f || AsBaseOffset > 0.0001f))
		{
			list.Add(new AbilityStatScaling(StatScalingSource.AttackSpeed, AsRatio, AsBaseOffset));
		}
		if (!list.Exists(s => s.Stat == StatScalingSource.MaxHealth) && (HpRatio > 0.0001f || HpBaseOffset > 0.0001f))
		{
			list.Add(new AbilityStatScaling(StatScalingSource.MaxHealth, HpRatio, HpBaseOffset));
		}
		if (!list.Exists(s => s.Stat == StatScalingSource.Armor) && (ArmorRatio > 0.0001f || ArmorBaseOffset > 0.0001f))
		{
			list.Add(new AbilityStatScaling(StatScalingSource.Armor, ArmorRatio, ArmorBaseOffset));
		}
		if (!list.Exists(s => s.Stat == StatScalingSource.MagicResist) && (MrRatio > 0.0001f || MrBaseOffset > 0.0001f))
		{
			list.Add(new AbilityStatScaling(StatScalingSource.MagicResist, MrRatio, MrBaseOffset));
		}

		_cachedScalings = list;
		return _cachedScalings;
	}

	public virtual float GetBaseDamage(int starLevel)
	{
		if (PerStarBaseDamage != null && PerStarBaseDamage.Length > 0)
		{
			int idx = Mathf.Clamp(starLevel - 1, 0, PerStarBaseDamage.Length - 1);
			return PerStarBaseDamage[idx];
		}
		if (ScaleBaseDamageWithStar)
		{
			return BaseDamage * Mathf.Max(1, starLevel);
		}
		return BaseDamage;
	}

	public virtual float CalculateBonusDamage(UnitStats stats, int starLevel)
	{
		if (stats == null) return 0f;
		float bonus = 0f;
		foreach (var s in GetAllScalings())
		{
			bonus += s.CalculateBonus(stats, starLevel);
		}
		return bonus;
	}

	// Calculates total damage for this ability scaling with caster stats

	public virtual float CalculateDamage(UnitBase caster)
	{
		if (!IsDamagingAbility)
			return 0f;
		if (caster == null || caster.Stats == null)
			return BaseDamage;

		int star = Mathf.Clamp(caster.Stats.star_lv, 1, 3);
		float baseDmg = GetBaseDamage(star) + caster.Stats.ap;
		float bonusDmg = CalculateBonusDamage(caster.Stats, star);

		float total = baseDmg + bonusDmg;
		return total * caster.Stats.dmg_multiplier;
	}

	// Formats ability description with BBCode stat colors.
	
	public virtual string FormatDescription(string template = null, UnitBase unit = null)
	{
		if (string.IsNullOrEmpty(template))
			template = Description;
		if (string.IsNullOrEmpty(template)) return "";
		if (CustomFormatter != null)
			return CustomFormatter(this, template, unit);

		string result = template;

		// Damage amount & BBCode color
		string dmgVal;
		string breakdownStr = "";
		string totalStr = "";

		if (unit != null && unit.Stats != null)
		{
			int star = Mathf.Clamp(unit.Stats.star_lv, 1, 3);
			int baseVal = RoundDamage(GetBaseDamage(star) + unit.Stats.ap);
			var scalings = GetAllScalings();
			List<int> bonusVals = new();
			foreach (var s in scalings)
			{
				int b = RoundDamage(s.CalculateBonus(unit.Stats, star));
				if (b > 0 || s.Ratio > 0f || s.BaseOffset > 0f)
				{
					bonusVals.Add(b);
				}
			}

			breakdownStr = bonusVals.Count > 0
				? (WrapInParentheses ? $"({baseVal} + {string.Join(" + ", bonusVals)})" : $"{baseVal} + {string.Join(" + ", bonusVals)}")
				: (WrapInParentheses ? $"({baseVal})" : $"{baseVal}");

			int totalVal = RoundDamage(CalculateDamage(unit));
			totalStr = WrapInParentheses ? $"({totalVal})" : $"{totalVal}";

			dmgVal = DisplayMode switch
			{
				DamageDisplayMode.Breakdown => breakdownStr,
				DamageDisplayMode.Total => totalStr,
				DamageDisplayMode.Both => $"{breakdownStr} [{totalStr}]",
				_ => breakdownStr
			};
		}
		else
		{
			if (PerStarBaseDamage != null && PerStarBaseDamage.Length > 0)
			{
				string joined = string.Join("/", PerStarBaseDamage);
				dmgVal = WrapInParentheses ? $"({joined})" : joined;
			}
			else if (ScaleBaseDamageWithStar && BaseDamage > 0)
			{
				int b1 = RoundDamage(BaseDamage);
				int b2 = RoundDamage(BaseDamage * 2);
				int b3 = RoundDamage(BaseDamage * 3);
				string joined = $"{b1}/{b2}/{b3}";
				dmgVal = WrapInParentheses ? $"({joined})" : joined;
			}
			else
			{
				string val = RoundDamage(BaseDamage).ToString();
				dmgVal = WrapInParentheses ? $"({val})" : val;
			}
			breakdownStr = dmgVal;
			totalStr = dmgVal;
		}

		string coloredDmg = DamageType switch
		{
			DamageType.Physical => $"[color=#ff7777]{dmgVal}[/color]",
			DamageType.Magical => $"[color=#77c4ff]{dmgVal}[/color]",
			DamageType.TrueDamage => $"[b][color=white]{dmgVal}[/color][/b]",
			_ => dmgVal
		};

		string coloredBreakdown = DamageType switch
		{
			DamageType.Physical => $"[color=#ff7777]{breakdownStr}[/color]",
			DamageType.Magical => $"[color=#77c4ff]{breakdownStr}[/color]",
			DamageType.TrueDamage => $"[b][color=white]{breakdownStr}[/color][/b]",
			_ => breakdownStr
		};

		string coloredTotal = DamageType switch
		{
			DamageType.Physical => $"[color=#ff7777]{totalStr}[/color]",
			DamageType.Magical => $"[color=#77c4ff]{totalStr}[/color]",
			DamageType.TrueDamage => $"[b][color=white]{totalStr}[/color][/b]",
			_ => totalStr
		};

		string coloredDmgType = DamageType switch
		{
			DamageType.Physical => "[color=#ff7777]physical damage[/color]",
			DamageType.Magical => "[color=#77c4ff]magic damage[/color]",
			DamageType.TrueDamage => "[b][color=white]true damage[/color][/b]",
			DamageType.None => "",
			_ => "damage"
		};

		result = result.Replace("{damage}", coloredDmg);
		result = result.Replace("{damage_breakdown}", coloredBreakdown);
		result = result.Replace("{damage_total}", coloredTotal);
		result = result.Replace("{damage_type}", coloredDmgType);

		int targetLimitStar = (unit != null && unit.Stats != null) ? Mathf.Clamp(unit.Stats.star_lv, 1, 3) : 1;
		result = result.Replace("{target_limit}", GetTargetLimit(targetLimitStar).ToString());

		// Resistance / Buff values & BBCode colors
		string resVal;
		if (ResistanceValues != null && ResistanceValues.Length > 0)
		{
			if (unit != null && unit.Stats != null)
			{
				int star = Mathf.Clamp(unit.Stats.star_lv, 1, ResistanceValues.Length);
				resVal = ResistanceValues[star - 1].ToString();
			}
			else
			{
				resVal = string.Join("/", ResistanceValues);
			}
		}
		else
		{
			resVal = "0";
		}

		string resType = "";
		if (GrantsArmor && GrantsMagicRes)
			resType = "[color=#ffdd44]armor[/color] and [color=#55ffff]magic resistance[/color]";
		else if (GrantsArmor)
			resType = "[color=#ffdd44]armor[/color]";
		else if (GrantsMagicRes)
			resType = "[color=#55ffff]magic resistance[/color]";

		result = result.Replace("{bonus_res}", $"[color=#ffdd44]{resVal}[/color]");
		result = result.Replace("{res_type}", resType);
		result = result.Replace("{armor}", $"[color=#ffdd44]{resVal} armor[/color]");
		result = result.Replace("{mr}", $"[color=#55ffff]{resVal} magic resistance[/color]");
		result = result.Replace("{duration}", Duration > 0f ? Duration.ToString("0.#") : "5");

		return result;
	}
}

public static class UnitAbilities
{
	private static readonly Dictionary<int, UnitAbilityDefinition> _definitions = new();

	static UnitAbilities()
	{
		RegisterAbilities();
	}

	private static void RegisterAbilities()
	{
		AutoDiscoverAbilities();
	}

	public static void AutoDiscoverAbilities()
	{
		try
		{
			var baseType = typeof(UnitAbilityDefinition);
			var types = typeof(UnitAbilities).Assembly.GetTypes();
			foreach (var t in types)
			{
				if (t != baseType && baseType.IsAssignableFrom(t) && !t.IsAbstract && t.GetConstructor(Type.EmptyTypes) != null)
				{
					if (Activator.CreateInstance(t) is UnitAbilityDefinition def && def.Id > 0)
					{
						if (!_definitions.ContainsKey(def.Id))
						{
							Register(def);
						}
					}
				}
			}
		}
		catch (Exception ex)
		{
			GD.PrintErr($"[UnitAbilities] Auto-discovery note: {ex.Message}");
		}
	}

	public static void Register(UnitAbilityDefinition def)
	{
		_definitions[def.Id] = def;
	}

	public static bool TryGetDefinition(int id, out UnitAbilityDefinition def)
	{
		return _definitions.TryGetValue(id, out def);
	}

	public static UnitAbilityDefinition GetDefinition(int id)
	{
		return _definitions.TryGetValue(id, out var def) ? def : null;
	}

	public static void ApplyUnitAbilityDefinitions(Dictionary<int, AbilityData> abilities)
	{
		foreach (var (id, def) in _definitions)
		{
			if (!abilities.TryGetValue(id, out var data))
			{
				data = new AbilityData { Id = id };
				abilities[id] = data;
			}
			data.Name = def.Name;
			data.DamageType = def.DamageType;
			data.BaseDamage = (int)def.BaseDamage;
			data.TargetLimit = def.TargetLimit;
			data.IsDamagingAbility = def.IsDamagingAbility;
			data.TargetType = def.TargetType;
			data.CanCrit = def.CanCrit;
			data.Range = def.Range;
			data.CastTime = def.CastTime;
			data.IsChanneling = def.IsChanneling;
			data.DealsPeriodicDamage = def.DealsPeriodicDamage;
			data.TickInterval = def.TickInterval;
			data.DamagePerSecond = def.DamagePerSecond;
			data.TicksPerSecond = def.TicksPerSecond;
			data.RawDescription = !string.IsNullOrEmpty(def.Description) ? def.Description : data.Description;
			data.Description = def.FormatDescription(data.RawDescription);

			// Apply code-defined icon, SFX, and timeline overrides
			if (!string.IsNullOrEmpty(def.Icon)) data.Icon = def.Icon;
			if (def.ImpactDelay >= 0f) data.ImpactDelay = def.ImpactDelay;
			if (!string.IsNullOrEmpty(def.ImpactTrigger)) data.ImpactTrigger = def.ImpactTrigger;
			if (def.ProjectileSpeed > 0f) data.ProjectileSpeed = def.ProjectileSpeed;
		}
	}

	public static string FormatDescription(int abilityId, string template = null, UnitBase unit = null)
	{
		if (_definitions.TryGetValue(abilityId, out var def))
		{
			if (string.IsNullOrEmpty(template))
				template = def.Description;
			return def.FormatDescription(template, unit);
		}
		return template ?? "";
	}

	public static void Execute(int abilityId, AbilityInstance instance, UnitBase caster, UnitBase target, List<UnitBase> affected)
	{
		if (_definitions.TryGetValue(abilityId, out var def))
		{
			def.Execute(instance, caster, target, affected);
		}
	}
}
