using System;
using System.Collections.Generic;
using Godot;

public enum DamageType
{
	Physical,
	Magical,
	TrueDamage,
	None
}

public enum DamageSource
{
	Attack,   // Basic attack (melee or ranged)
	Ability,  // Spell or ability impact
	Proc,     // Secondary proc / on-hit / delayed trigger
	Item,     // Item damage
	Dot,      // Damage over time / bleed / poison
	Reflect,  // Reflected damage
	Custom    // Custom trigger damage
}

public class StatusEffect
{
	public string Name { get; set; } = "";
	public int AbilityId { get; set; } = 0;
	public float Duration { get; set; } = 0f;
	public float TotalDuration { get; set; } = 0f;
}

public partial class UnitStats : RefCounted
{
	// Primary Stats
	public int star_lv { get; set; } = 1;

	// Classifications (Role, Origins & Traits)
	public string unit_role { get; set; } = "Fighter";
	public string[] unit_origins { get; set; } = Array.Empty<string>();
	public string[] unit_traits { get; set; } = Array.Empty<string>();

	// Health
	public int health_max { get; set; } = 0;
	private int _healthCurrent = 0;
	public int health_current
	{
		get => _healthCurrent;
		set
		{
			bool wasDead = _healthCurrent <= 0;
			_healthCurrent = value;
			if (wasDead && value > 0) Revived?.Invoke();
		}
	}
	public int health_gained_bonus { get; set; } = 0;
	public int health_total => health_max + health_gained_bonus;

	// Fires when revived from 0 HP
	public event Action Revived;

	// Mana
	public int mana_max { get; set; } = 0;
	public int mana_current { get; set; } = 0;
	public int mana_gained_bonus { get; set; } = 0;
	public int mana_starting { get; set; } = 0;
	public int mana_total => mana_max + mana_gained_bonus;

	// Offense
	public int atk_dmg { get; set; } = 0;
	public int ap { get; set; } = 0; // Flat bonus to ability damage
	public float atk_spd { get; set; } = 0.0f;
	public float crit_ch { get; set; } = 0.0f;
	public float crit_dmg { get; set; } = 1.50f;
	public float EffectiveCritDamage => (crit_dmg > 0f ? crit_dmg : 1.5f) + MathF.Max(0f, crit_ch - 1f) * 0.5f;
	public int range { get; set; } = 1;
	public int bonus_target_limit { get; set; } = 0;

	// Defense
	public int armor { get; set; } = 0;
	public int magicres { get; set; } = 0;

	public float cast_time { get; set; } = 0.5f; // Channeling duration
	public bool ability_can_crit_from_items { get; private set; } = false; // Granted by equipped items (e.g. Infinity Edge)
	public bool? ability_can_crit_override { get; set; } = null; // Explicit runtime toggle override
	private readonly HashSet<string> _abilityCritSources = new(StringComparer.OrdinalIgnoreCase);

	// Whether abilities can crit (combines base, items, sources, overrides).
	public bool can_ability_crit
	{
		get => ability_can_crit_override ?? (ability_can_crit_from_items || _abilityCritSources.Count > 0);
		set => ability_can_crit_override = value;
	}

	public void SetAbilityCanCrit(bool enabled) => ability_can_crit_override = enabled;
	public void ClearAbilityCanCritOverride() => ability_can_crit_override = null;

	public void AddAbilityCritSource(string sourceKey)
	{
		if (!string.IsNullOrWhiteSpace(sourceKey))
			_abilityCritSources.Add(sourceKey.Trim());
	}

	public void RemoveAbilityCritSource(string sourceKey)
	{
		if (!string.IsNullOrWhiteSpace(sourceKey))
			_abilityCritSources.Remove(sourceKey.Trim());
	}

	public void ClearAbilityCritSources()
	{
		_abilityCritSources.Clear();
		ability_can_crit_override = null;
	}

	private float _damageMultiplier = 1f;
	public float dmg_multiplier
	{
		get => _damageMultiplier * (1f + _itemBonuses.Damage);
		set => _damageMultiplier = value;
	}
	public float shield_current { get; set; } = 0f; // Temporary absorption shield
	public float omnivamp { get; set; } = 0f; // % damage dealt healed back
	public float damage_reduction { get; set; } = 0f; // % flat damage reduction
	public int[] items { get; } = new int[3];
	private ItemBonuses _itemBonuses;
	public int ItemAttackBonus => _itemBonuses.Attack;
	public int ItemAbilityBonus => _itemBonuses.Ability;
	public int ItemArmorBonus => _itemBonuses.Armor;
	public int ItemMagicResistBonus => _itemBonuses.MagicResist;
	public int ItemHealthBonus => _itemBonuses.Health;
	public int ItemStartingManaBonus => _itemBonuses.Mana;
	public float ItemAttackSpeedBonus => _itemBonuses.AttackSpeed;
	public float ItemCritChanceBonus => _itemBonuses.CritChance;
	public float ItemDamageBonus => _itemBonuses.Damage;
	public event Action EquipmentChanged;

	public int GetEquippedItemCount()
	{
		if (items == null) return 0;
		int count = 0;
		for (int i = 0; i < items.Length; i++)
		{
			if (items[i] > 0) count++;
		}
		return count;
	}
	public int ability { get; set; } = 0; // Ability ID
	public bool can_cast_without_target { get; set; } = false;
	public float ms { get; set; } = 5.0f; // Movement speed
	public int mana_gain_per_atk { get; set; } = CombatTuning.DefaultManaGainPerAttack;

	// Attack & Projectile stats (WC3 / LoL modding model)
	public float windup_percent { get; set; } = CombatTuning.DefaultWindupPercent; // Portion of attack timer that is windup
	public float windup_modifier { get; set; } = 1.0f; // Scales bonus AS effect on windup (1 = normal)
	public float atk_spd_bonus { get; set; } = 0.0f; // Bonus attack speed
	public float atk_spd_ratio { get; set; } = 0.0f; // Attack speed ratio (defaults to base AS if 0)
	public float atk_spd_floor { get; set; } = CombatTuning.AttackSpeedFloor; // LoL wiki floor: 0.2 attacks/sec
	public float atk_spd_cap { get; set; } = CombatTuning.AttackSpeedCap; 
	public float projectile_speed { get; set; } = CombatTuning.DefaultProjectileSpeed; // Missile / projectile flight speed
	public float attack_anim_speed_scale { get; set; } = 1.0f; // Base attack animation speed scale
	public float turn_speed { get; set; } = 12.0f; // Unit turn rate (rad/s)
	public float damage_point_ratio { get; set; } = CombatTuning.DefaultDamagePointRatio;
	public float damage_point { get; set; } = 0.0f; // Absolute impact delay in seconds (if > 0, overrides ratio)
	public string attack_type { get; set; } = "melee";
	public bool IsRanged => string.Equals(attack_type, "range", StringComparison.OrdinalIgnoreCase) || range >= 2;

	public string vfx_attack { get; set; } = "";
	public string vfx_projectile { get; set; } = "";
	public string vfx_hit { get; set; } = "";
	public float scale_vfx { get; set; } = 1.0f;
	public string attach_source { get; set; } = "weapon";
	public string attach_target { get; set; } = "chest";



	// Status collection (identical data model to AbilityBuff)
	private readonly List<StatusEffect> _activeStatuses = new();
	public IReadOnlyList<StatusEffect> ActiveStatuses => _activeStatuses;

	public string[] status
	{
		get
		{
			var arr = new string[_activeStatuses.Count];
			for (int i = 0; i < _activeStatuses.Count; i++)
				arr[i] = _activeStatuses[i].Name;
			return arr;
		}
		set
		{
			ClearStatuses();
			if (value != null)
			{
				foreach (var s in value)
				{
					if (!string.IsNullOrEmpty(s)) AddStatus(s);
				}
			}
		}
	}

	public bool IsDead => health_current <= 0;

	// WC3 Style Runtime Modding API
	public float GetStat(string statName)
	{
		return statName.ToLowerInvariant().Replace("_", "") switch
		{
			"healthmax" or "maxhealth" or "hp" or "maxhp" => health_max,
			"healthcurrent" or "currenthealth" or "currenthp" => health_current,
			"healthtotal" or "totalhealth" => health_total,
			"manamax" or "maxmana" or "mp" or "maxmp" => mana_max,
			"manacurrent" or "currentmana" or "currentmp" => mana_current,
			"manastarting" or "startingmana" => mana_starting,
			"managainperatk" or "managainperattack" or "managain" => mana_gain_per_atk,
			"atkdmg" or "attackdamage" or "damage" or "dmg" => atk_dmg,
			"ap" or "abipow" or "abilitypower" => ap,
			"atkspd" or "attackspeed" or "as" => atk_spd,
			"atkspdbonus" or "bonusattackspeed" or "bonusas" => atk_spd_bonus,
			"critch" or "critchance" or "critrate" => crit_ch,
			"critdmg" or "critdamage" => crit_dmg,
			"canabilitycrit" or "abilitycancrit" => can_ability_crit ? 1f : 0f,
			"range" or "attackrange" => range,
			"armor" => armor,
			"magicres" or "magicresist" or "mr" => magicres,
			"ms" or "movespeed" or "speed" => ms,
			"shield" or "shieldcurrent" => shield_current,
			"omnivamp" or "vamp" or "lifesteal" => omnivamp,
			"damagereduction" or "dmgreduction" or "dr" => damage_reduction,
			"dmgmultiplier" or "damagemultiplier" => dmg_multiplier,
			"casttime" => cast_time,
			"projectilespeed" => projectile_speed,
			"attackanimspeedscale" => attack_anim_speed_scale,
			"turnspeed" => turn_speed,
			"winduppercent" => windup_percent,
			"damagepoint" or "damage_point" or "impactdelay" or "impact_delay" => damage_point,
			"damagepointratio" or "damage_point_ratio" or "impactratio" or "impact_ratio" => damage_point_ratio,
			_ => 0f
		};
	}

	public void SetStat(string statName, float value)
	{
		switch (statName.ToLowerInvariant().Replace("_", ""))
		{
			case "healthmax": case "maxhealth": case "hp": case "maxhp": health_max = (int)value; break;
			case "healthcurrent": case "currenthealth": case "currenthp": health_current = (int)value; break;
			case "manamax": case "maxmana": case "mp": case "maxmp": mana_max = (int)value; break;
			case "manacurrent": case "currentmana": case "currentmp": mana_current = (int)value; break;
			case "manastarting": case "startingmana": mana_starting = (int)value; break;
			case "managainperatk": case "managainperattack": case "managain": mana_gain_per_atk = (int)value; break;
			case "atkdmg": case "attackdamage": case "damage": case "dmg": atk_dmg = (int)value; break;
			case "ap": case "abipow": case "abilitypower": ap = (int)value; break;
			case "atkspd": case "attackspeed": case "as": atk_spd = value; break;
			case "atkspdbonus": case "bonusattackspeed": case "bonusas": atk_spd_bonus = value; break;
			case "critch": case "critchance": case "critrate": crit_ch = value; break;
			case "critdmg": case "critdamage": crit_dmg = value; break;
			case "canabilitycrit": case "abilitycancrit": SetAbilityCanCrit(value > 0.5f); break;
			case "range": case "attackrange": range = (int)value; break;
			case "armor": armor = (int)value; break;
			case "magicres": case "magicresist": case "mr": magicres = (int)value; break;
			case "ms": case "movespeed": case "speed": ms = value; break;
			case "shield": case "shieldcurrent": shield_current = Mathf.Max(0f, value); break;
			case "omnivamp": case "vamp": case "lifesteal": omnivamp = Mathf.Max(0f, value); break;
			case "damagereduction": case "dmgreduction": case "dr": damage_reduction = Mathf.Clamp(value, 0f, 0.95f); break;
			case "dmgmultiplier": case "damagemultiplier": dmg_multiplier = Mathf.Max(0f, value); break;
			case "casttime": cast_time = value; break;
			case "projectilespeed": projectile_speed = value; break;
			case "attackanimspeedscale": attack_anim_speed_scale = value; break;
			case "turnspeed": turn_speed = value; break;
			case "winduppercent": windup_percent = value; break;
			case "damagepoint": case "damage_point": case "impactdelay": case "impact_delay": damage_point = value; break;
			case "damagepointratio": case "damage_point_ratio": case "impactratio": case "impact_ratio": damage_point_ratio = value; break;
		}
	}

	public void ModifyStat(string statName, float delta)
	{
		string key = statName.ToLowerInvariant().Replace("_", "");
		float current = key is "dmgmultiplier" or "damagemultiplier" ? _damageMultiplier : GetStat(key);
		SetStat(key, current + delta);
	}

	// Status Checks & Management
	public event Action StatusChanged;
	public bool IsReaved => HasStatus("reaved");

	public static string NormalizeStatusKey(string s)
	{
		if (string.IsNullOrEmpty(s)) return "";
		string key = s.ToLowerInvariant().Trim();
		return key switch
		{
			"reave" or "reaved" => "reaved",
			"stun" or "stunned" => "stunned",
			"stasis" => "stasis",
			"invulnerable" or "invulnerability" => "invulnerable",
			"chill" or "chilled" => "chilled",
			"silence" or "silenced" => "silenced",
			"disarm" or "disarmed" => "disarmed",
			_ => key
		};
	}

	public bool HasStatus(string s)
	{
		if (_activeStatuses.Count == 0 || string.IsNullOrEmpty(s)) return false;
		string key = NormalizeStatusKey(s);
		for (int i = 0; i < _activeStatuses.Count; i++)
		{
			if (string.Equals(_activeStatuses[i].Name, key, StringComparison.OrdinalIgnoreCase)) return true;
		}
		return false;
	}

	public void AddStatus(string s) => AddStatus(s, float.PositiveInfinity, 0);

	public void AddStatus(string s, float duration) => AddStatus(s, duration, 0);

	public void AddStatus(string s, float duration, int abilityId)
	{
		if (string.IsNullOrEmpty(s)) return;
		string key = NormalizeStatusKey(s);
		if (HasStatus("cc_immune") && key is "stunned" or "chilled" or "silenced" or "disarmed") return;
		var existing = _activeStatuses.Find(st => string.Equals(st.Name, key, StringComparison.OrdinalIgnoreCase));
		if (existing != null)
		{
			existing.Duration = Mathf.Max(existing.Duration, duration);
			existing.TotalDuration = Mathf.Max(existing.TotalDuration, duration);
			if (abilityId > 0) existing.AbilityId = abilityId;
			StatusChanged?.Invoke();
			return;
		}

		_activeStatuses.Add(new StatusEffect
		{
			Name = key,
			AbilityId = abilityId,
			Duration = duration,
			TotalDuration = duration
		});

		if (key == "reaved")
		{
			// Reaved increases max mana by 40%
			mana_gained_bonus += (int)(mana_max * 0.40f);
		}
		StatusChanged?.Invoke();
	}

	public void RemoveStatus(string s)
	{
		if (string.IsNullOrEmpty(s)) return;
		string key = NormalizeStatusKey(s);
		int removed = _activeStatuses.RemoveAll(st => string.Equals(st.Name, key, StringComparison.OrdinalIgnoreCase));
		if (removed > 0)
		{
			if (key == "reaved")
			{
				mana_gained_bonus = Mathf.Max(0, mana_gained_bonus - (int)(mana_max * 0.40f));
			}
			StatusChanged?.Invoke();
		}
	}

	public void ClearStatuses()
	{
		bool hadStatuses = _activeStatuses.Count > 0;
		_activeStatuses.Clear();
		mana_gained_bonus = 0;
		if (hadStatuses)
		{
			StatusChanged?.Invoke();
		}
	}

	public void Tick(float delta)
	{
		if (_activeStatuses.Count > 0)
		{
			bool changed = false;
			for (int i = _activeStatuses.Count - 1; i >= 0; i--)
			{
				var st = _activeStatuses[i];
				if (float.IsPositiveInfinity(st.Duration)) continue;

				st.Duration -= delta;
				if (st.Duration <= 0f)
				{
					string name = st.Name;
					_activeStatuses.RemoveAt(i);
					if (name == "reaved")
					{
						mana_gained_bonus = Mathf.Max(0, mana_gained_bonus - (int)(mana_max * 0.40f));
					}
					changed = true;
				}
			}
			if (changed)
			{
				StatusChanged?.Invoke();
			}
		}
	}

	// Action permission flags
	public bool CanAttack => !HasStatus("stunned") && !HasStatus("stasis");
	public bool CanCast => !HasStatus("stunned") && !HasStatus("stasis");
	public bool CanMove => !HasStatus("stunned") && !HasStatus("stasis");
	public bool CanBeTargeted => !HasStatus("stasis") && !HasStatus("invulnerable");
	public bool CanTakeDamage => !HasStatus("stasis") && !HasStatus("invulnerable");

	// Configurable Tuning Constants
	public static float ArmorFormulaBase { get; set; } = 100.0f;
	public static float MagicResFormulaBase { get; set; } = 100.0f;

	// LoL / TFT Damage Mitigation Formulas
	public static float GetArmorMultiplier(int arm)
	{
		return arm >= 0 ? ArmorFormulaBase / (ArmorFormulaBase + arm) : 2.0f - (ArmorFormulaBase / (ArmorFormulaBase - arm));
	}

	public static float GetMagicResMultiplier(int mr)
	{
		return mr >= 0 ? MagicResFormulaBase / (MagicResFormulaBase + mr) : 2.0f - (MagicResFormulaBase / (MagicResFormulaBase - mr));
	}

	// LoL Attack Speed Uptime / Downtime Formulas
	public float GetEffectiveAttackSpeed()
	{
		float baseAs = atk_spd;
		float ratio = atk_spd_ratio > 0.001f ? atk_spd_ratio : baseAs;
		float totalAs = baseAs + (ratio * atk_spd_bonus);
		if (HasStatus("chilled")) totalAs *= CombatTuning.ChillAttackSpeedMultiplier;
		float attackSpeed = Mathf.Clamp(totalAs, atk_spd_floor, atk_spd_cap);
		return CombatSimulationController.Instance?.StagePhase == MoeChess.Combat.MatchRoundPhase.Overtime
			? attackSpeed * 2f : attackSpeed;
	}

	public float GetAttackPeriod() => 1.0f / GetEffectiveAttackSpeed();

	// Windup time based on attack period and windup ratio
	public float GetAttackWindupTime()
	{
		float currentPeriod = GetAttackPeriod();
		float baseAs = Mathf.Max(atk_spd_floor, atk_spd);
		float baseWindup = windup_percent / baseAs;
		float scaledWindup = currentPeriod * windup_percent;
		return baseWindup + windup_modifier * (scaledWindup - baseWindup);
	}

	public float GetAttackDowntime() => Mathf.Max(0f, GetAttackPeriod() - GetAttackWindupTime());

	// Strike impact timing within attack cycle
	public float GetAttackImpactTime(float animDuration, float animSpeed = 1.0f)
	{
		return AttackTiming.ComputeImpactTime(animDuration, animSpeed, damage_point, damage_point_ratio, GetAttackPeriod());
	}

	// Combat Operations
	public void Reset()
	{
		health_current = health_total;
		mana_current = mana_starting;
		shield_current = 0f;
		omnivamp = 0f;
		damage_reduction = 0f;
		dmg_multiplier = 1.0f;
		ClearStatuses();
	}

	public float GetMitigatedDamage(float rawDamage, DamageType type)
	{
		float mult = 1.0f;
		if (type == DamageType.Physical) mult = GetArmorMultiplier(armor);
		else if (type == DamageType.Magical) mult = GetMagicResMultiplier(magicres);

		float mitigated = rawDamage * mult;
		if (damage_reduction > 0f)
			mitigated *= Mathf.Max(0f, 1f - damage_reduction);
		return mitigated;
	}

	public float TakeDamage(float rawDamage = 0f, DamageType damageType = DamageType.Physical)
	{
		if (!CanTakeDamage || damageType == DamageType.None) return 0f;

		float finalDamage = GetMitigatedDamage(rawDamage, damageType);
		float dealt = finalDamage;
		if (shield_current > 0f && finalDamage > 0f)
		{
			float absorbed = Mathf.Min(finalDamage, shield_current);
			shield_current -= absorbed;
			finalDamage -= absorbed;
		}

		health_current = Mathf.Max(0, health_current - (int)Mathf.Round(finalDamage));
		return dealt;
	}

	public float CalculateAttackDamage(bool isCrit)
	{
		float dmg = atk_dmg * dmg_multiplier;
		if (isCrit) dmg *= EffectiveCritDamage;
		return dmg;
	}

	public void Heal(int amount)
	{
		health_current = Mathf.Min(health_total, health_current + amount);
	}

	public void GainMana(int amount)
	{
		mana_current = Mathf.Min(mana_total, mana_current + amount);
	}

	public bool EquipItem(int itemId, int slotIndex)
	{
		if (slotIndex < 0 || slotIndex >= items.Length || GameDatabase.GetItem(itemId) == null) return false;
		items[slotIndex] = itemId;
		RefreshEquipment();
		return true;
	}

	public void SetEquippedItems(IReadOnlyList<int> itemIds)
	{
		bool changed = false;
		for (int slot = 0; slot < items.Length; slot++)
		{
			int id = itemIds != null && slot < itemIds.Count ? itemIds[slot] : 0;
			if (items[slot] == id) continue;
			items[slot] = id;
			changed = true;
		}
		if (changed) RefreshEquipment();
	}

	private void RefreshEquipment()
	{
		int previousMax = health_total;
		int previousStartingMana = mana_starting;
		RemoveItemBonuses();
		ReapplyEquippedItems();
		if (!IsDead) health_current = Mathf.Clamp(health_current + health_total - previousMax, 1, health_total);
		mana_current = Mathf.Clamp(mana_current + mana_starting - previousStartingMana, 0, mana_total);
		EquipmentChanged?.Invoke();
	}

	internal void RemoveItemBonuses() => ApplyItemBonuses(default);

	internal void ReapplyEquippedItems()
	{
		var bonuses = new ItemBonuses();
		for (int slot = 0; slot < items.Length; slot++)
		{
			int id = items[slot];
			if (id == 0) continue;
			var item = GameDatabase.GetItem(id);
			if (item != null) bonuses.Include(item);
		}
		ApplyItemBonuses(bonuses);
	}

	private void ApplyItemBonuses(ItemBonuses bonuses)
	{
		atk_dmg += bonuses.Attack - _itemBonuses.Attack;
		ap += bonuses.Ability - _itemBonuses.Ability;
		armor += bonuses.Armor - _itemBonuses.Armor;
		magicres += bonuses.MagicResist - _itemBonuses.MagicResist;
		health_gained_bonus += bonuses.Health - _itemBonuses.Health;
		mana_starting += bonuses.Mana - _itemBonuses.Mana;
		atk_spd_bonus += bonuses.AttackSpeed - _itemBonuses.AttackSpeed;
		crit_ch += bonuses.CritChance - _itemBonuses.CritChance;
		ability_can_crit_from_items = bonuses.AbilityCrit;
		_itemBonuses = bonuses;
	}
}
