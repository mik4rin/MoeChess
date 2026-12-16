using Godot;
using System;
using System.Collections.Generic;
using System.Text.Json.Serialization;

public class UnitStarStats
{
	public int health_max { get; set; } = 600;
	public int mana_max { get; set; } = 100;
	public int mana_starting { get; set; } = 0;
	public int atk_dmg { get; set; } = 50;
	public int ap { get; set; } = 0;
	public int armor { get; set; } = 30;
	public int magicres { get; set; } = 30;
	public float atk_spd { get; set; } = 0.70f;
	public float crit_ch { get; set; } = 0.25f;
	public float crit_dmg { get; set; } = 1.50f;
}

public class UnitAnimations
{
	[JsonPropertyName("stand")] public string Stand { get; set; } = "Stand";
	[JsonPropertyName("walk")] public string Walk { get; set; } = "Walk";
	[JsonPropertyName("attacks")] public string[] Attacks { get; set; } = new string[] { "Attack - 1" };
	[JsonPropertyName("cast")] public string Cast { get; set; } = "Spell - 1";
	[JsonPropertyName("death")] public string Death { get; set; } = "Death";
	[JsonPropertyName("win")] public string Win { get; set; } = "Stand - 2";
}

public class UnitData
{
	[JsonPropertyName("id")] public int Id { get; set; }
	[JsonPropertyName("name")] public string Name { get; set; } = "";
	[JsonPropertyName("scene_path")] public string ScenePath { get; set; } = "";
	[JsonPropertyName("icon_path")] public string IconPath { get; set; } = "";
	[JsonPropertyName("role")] public string Role { get; set; } = "Fighter";
	[JsonPropertyName("origin")] public string[] Origins { get; set; } = Array.Empty<string>();
	[JsonPropertyName("trait")] public string[] Traits { get; set; } = Array.Empty<string>();

	[JsonIgnore]
	public string[] OriginIds => _originIds ??= SynergyTable.NormalizeIds(Origins);
	private string[] _originIds;

	[JsonIgnore]
	public string[] TraitIds => _traitIds ??= SynergyTable.NormalizeIds(Traits);
	private string[] _traitIds;

	[JsonIgnore]
	public bool HasAnySynergies => (OriginIds != null && OriginIds.Length > 0) || (TraitIds != null && TraitIds.Length > 0);
	[JsonPropertyName("cost")] public int Cost { get; set; } = 1;
	[JsonPropertyName("model_scale")] public float ModelScale { get; set; } = 0f;
	public string attack_type { get; set; } = "melee";
	public int range { get; set; } = 1;
	public float ms { get; set; } = 5.0f;
	public float cast_time { get; set; } = 0.5f;
	public int mana_gain_per_atk { get; set; } = CombatTuning.DefaultManaGainPerAttack;
	[JsonPropertyName("ability")] public int AbilityId { get; set; } = 0;
	public bool can_cast_without_target { get; set; } = false;
	public float damage_point_ratio { get; set; } = CombatTuning.DefaultDamagePointRatio;
	public float damage_point { get; set; } = 0.0f;
	public float projectile_speed { get; set; } = 18.0f;

	// VFX Names
	public string vfx_attack { get; set; } = "";
	public string vfx_projectile { get; set; } = "";
	public string vfx_hit { get; set; } = "";
	public float scale_vfx { get; set; } = 1.0f;

	// Attachment Points
	public string attach_source { get; set; } = "weapon";
	public string attach_target { get; set; } = "chest";


	[JsonPropertyName("anims")] public UnitAnimations Animations { get; set; } = new();
	[JsonPropertyName("stars")] public Dictionary<string, UnitStarStats> Stars { get; set; } = new();

	public UnitStarStats GetStarStats(int starLevel)
	{
		string key = starLevel.ToString();
		if (Stars.TryGetValue(key, out var s)) return s;
		if (Stars.TryGetValue("1", out var s1)) return s1;
		return new UnitStarStats();
	}
}


public class UnitDefinition : UnitData
{
	public UnitAbilityDefinition Ability { get; set; }

	// Mana, attack speed, and crit are per-unit; Target Dummy sets HP/AP.

	public UnitDefinition SetStar(int star, int manaMax, int manaStart, float aspeed,
		int hp = 0, int ad = 0, int ap = 0, int armor = 0, int mr = 0,
		float critCh = 0.25f, float critDmg = 1.50f)
	{
		Stars[star.ToString()] = new UnitStarStats
		{
			health_max = hp,
			mana_max = manaMax,
			mana_starting = manaStart,
			atk_dmg = ad,
			ap = ap,
			armor = armor,
			magicres = mr,
			atk_spd = aspeed,
			crit_ch = critCh,
			crit_dmg = critDmg
		};
		return this;
	}
}

public static class UnitRegistry
{
	private static readonly Dictionary<string, UnitData> _definitions = new(StringComparer.OrdinalIgnoreCase);
	private static readonly Dictionary<int, UnitData> _definitionsById = new();

	private static bool _discovered = false;

	static UnitRegistry()
	{
		AutoDiscoverUnits();
	}

	public static void AutoDiscoverUnits()
	{
		if (_discovered) return;
		_discovered = true;
		try
		{
			var baseType = typeof(UnitDefinition);
			var types = typeof(UnitRegistry).Assembly.GetTypes();
			foreach (var t in types)
			{
				if (t != baseType && baseType.IsAssignableFrom(t) && !t.IsAbstract && t.GetConstructor(Type.EmptyTypes) != null)
				{
					if (Activator.CreateInstance(t) is UnitDefinition def && def.Id > 0 && !string.IsNullOrEmpty(def.Name))
					{
						Register(def);
					}
				}
			}
		}
		catch (Exception ex)
		{
			GD.PrintErr($"[UnitRegistry] Auto-discovery note: {ex.Message}");
		}
	}

	public static void Register(UnitData def)
	{
		if (def == null) return;
		if (!string.IsNullOrEmpty(def.Name)) _definitions[def.Name] = def;
		if (def.Id > 0) _definitionsById[def.Id] = def;

		// Alias short class name (e.g. "IllyasvielDefinition" -> "Illyasviel")
		string className = def.GetType().Name;
		if (className.EndsWith("Definition", StringComparison.OrdinalIgnoreCase))
		{
			string shortName = className.Substring(0, className.Length - "Definition".Length);
			if (!string.IsNullOrEmpty(shortName) && !_definitions.ContainsKey(shortName))
			{
				_definitions[shortName] = def;
			}
		}

		// Alias first word of multi-word names (e.g. "Illyasviel")
		if (!string.IsNullOrEmpty(def.Name) && def.Name.Contains(' '))
		{
			string firstWord = def.Name.Split(' ', StringSplitOptions.RemoveEmptyEntries)[0];
			if (!string.IsNullOrEmpty(firstWord) && !_definitions.ContainsKey(firstWord))
			{
				_definitions[firstWord] = def;
			}
		}

		if (def is UnitDefinition unitDef && unitDef.Ability != null)
		{
			if (unitDef.AbilityId <= 0 && unitDef.Ability.Id > 0)
				unitDef.AbilityId = unitDef.Ability.Id;
			else if (unitDef.Ability.Id <= 0 && unitDef.AbilityId > 0)
				unitDef.Ability.Id = unitDef.AbilityId;

			UnitAbilities.Register(unitDef.Ability);
		}
	}

	public static UnitData Get(string name)
	{
		if (string.IsNullOrEmpty(name)) return null;
		if (_definitions.TryGetValue(name, out var d)) return d;

		// Fallback: prefix or contains match
		foreach (var (k, v) in _definitions)
		{
			if (k.StartsWith(name, StringComparison.OrdinalIgnoreCase) ||
			    name.StartsWith(k, StringComparison.OrdinalIgnoreCase))
			{
				return v;
			}
		}
		return null;
	}

	public static UnitData GetById(int id) => _definitionsById.TryGetValue(id, out var d) ? d : null;

	public static IEnumerable<UnitData> GetAll()
	{
		AutoDiscoverUnits();
		var seen = new HashSet<int>();
		var result = new List<UnitData>();
		foreach (var def in _definitionsById.Values)
		{
			if (def != null && def.Id > 0 && seen.Add(def.Id))
			{
				result.Add(def);
			}
		}
		foreach (var def in _definitions.Values)
		{
			if (def != null && (def.Id <= 0 || !seen.Contains(def.Id)))
			{
				if (def.Id > 0) seen.Add(def.Id);
				result.Add(def);
			}
		}
		return result;
	}

	public static void ApplyUnitDefinitions(Dictionary<string, UnitData> units, Dictionary<int, UnitData> unitsById)
	{
		AutoDiscoverUnits();
		foreach (var (name, def) in _definitions)
		{
			units[name] = def;
		}
		foreach (var (id, def) in _definitionsById)
		{
			unitsById[id] = def;
		}
	}
}
