using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.RegularExpressions;
using Godot;

public static class SynergyTable
{
	public static class Values
	{
		// 1. Hero
		public static readonly float[] Hero_BonusStat_1 = { 0.25f, 0.30f, 0.35f, 0.40f };
		public const string Hero_BonusStat_1_String = "25/30/35/40%";
		public static readonly float[] Hero_BonusEffect_1 = { 0.08f, 0.10f, 0.12f, 0.15f };
		public const string Hero_BonusEffect_1_String = "8/10/12/15%";

		// 2. Wild
		public const float Wild_BonusEffect_1 = 10f;
		public const string Wild_BonusEffect_1_String = "10";
		public static readonly float[] Wild_BonusEffect_2 = { 5f, 8f, 10f };
		public const string Wild_BonusEffect_2_String = "5/8/10";
		public static readonly float[] Wild_BonusStat_1 = { 20f, 35f, 50f };
		public const string Wild_BonusStat_1_String = "20/35/50";
		public static readonly float[] Wild_BonusStat_2 = { 25f, 40f, 60f };
		public const string Wild_BonusStat_2_String = "25/40/60";
		public static readonly float[] Wild_BonusStat_3 = { 0.25f, 0.45f, 0.70f };
		public const string Wild_BonusStat_3_String = "25/45/70%";
		public static readonly float[] Wild_BonusStat_4 = { 0.20f, 0.35f, 0.50f };
		public const string Wild_BonusStat_4_String = "20/35/50%";

		// 3. Master
		public static readonly float[] Master_BonusStat_1 = { 0.10f, 0.20f, 0.30f };
		public const string Master_BonusStat_1_String = "10/20/30%";

		// 4. Holy Grail
		public static readonly float[] HolyGrail_BonusStat_1 = { 0.10f, 0.15f, 0.20f };
		public const string HolyGrail_BonusStat_1_String = "10/15/20%";

		// 5. Spirit
		public static readonly float[] Spirit_BonusStat_1 = { 0.05f, 0.08f, 0.10f };
		public const string Spirit_BonusStat_1_String = "5/8/10%";

		// 6. Darkness
		public static readonly float[] Darkness_BonusEffect_1 = { 150f, 300f };
		public const string Darkness_BonusEffect_1_String = "150/300";
		public static readonly float[] Darkness_BonusEffect_2 = { 1.0f, 2.0f };
		public const string Darkness_BonusEffect_2_String = "1.0/2.0";

		// 7. Primordial
		public const float Primordial_BonusStat_1 = 75f;
		public const string Primordial_BonusStat_1_String = "75";
		public const float Primordial_BonusStat_2 = 10f;
		public const string Primordial_BonusStat_2_String = "10";

		// 8. Esper
		public const float Esper_BonusStat_1 = 0.03f;
		public const string Esper_BonusStat_1_String = "3%";

		// 9. Knight
		public static readonly float[] Knight_BonusStat_1 = { 25f, 50f, 90f };
		public const string Knight_BonusStat_1_String = "25/50/90";

		// 10. Mage
		public static readonly float[] Mage_BonusStat_1 = { 4f, 8f, 15f };
		public const string Mage_BonusStat_1_String = "4/8/15";

		// 11. Bruiser
		public static readonly float[] Bruiser_BonusStat_1 = { 200f, 450f, 800f };
		public const string Bruiser_BonusStat_1_String = "200/450/800";
		public static readonly float[] Bruiser_BonusStat_2 = { 15f, 30f, 50f };
		public const string Bruiser_BonusStat_2_String = "15/30/50";

		// 12. Fatalist
		public static readonly float[] Fatalist_BonusStat_1 = { 0.15f, 0.30f, 0.55f };
		public const string Fatalist_BonusStat_1_String = "15/30/55%";
	}

	private static readonly Regex SlashValueRegex = new(@"\b[\d\.]+(?:%|s)?(?:/[\d\.]+(?:%|s)?)+\b", RegexOptions.Compiled);
	private static readonly Regex BbCodeTagRegex = new(@"\[/?b\]", RegexOptions.IgnoreCase | RegexOptions.Compiled);

	public delegate void DynamicTokenResolver(int playerNumber, Dictionary<string, string> variables);
	private static readonly Dictionary<string, DynamicTokenResolver> _dynamicTokenResolvers = new(StringComparer.OrdinalIgnoreCase);

	public static void RegisterDynamicTokens(string synergyId, DynamicTokenResolver resolver)
	{
		if (!string.IsNullOrWhiteSpace(synergyId) && resolver != null)
		{
			_dynamicTokenResolvers[NormalizeId(synergyId)] = resolver;
		}
	}

	public static string StripBbCodeBold(string text) =>
		string.IsNullOrEmpty(text) ? "" : BbCodeTagRegex.Replace(text, "");

	private static readonly Dictionary<(int PlayerNumber, string SynergyId), (string Description, Dictionary<string, string> Variables)> _playerOverrides = new();
	private static readonly Dictionary<string, SynergyDefinition> _byName = new(StringComparer.OrdinalIgnoreCase);
	private static readonly List<SynergyDefinition> _origins = new();
	private static readonly List<SynergyDefinition> _traits = new();
	private static readonly List<SynergyDefinition> _all = new();
	private static bool _initialized = false;

	public static IReadOnlyList<SynergyDefinition> Origins
	{
		get { EnsureInitialized(); return _origins; }
	}

	public static IReadOnlyList<SynergyDefinition> Traits
	{
		get { EnsureInitialized(); return _traits; }
	}

	public static IReadOnlyList<SynergyDefinition> All
	{
		get { EnsureInitialized(); return _all; }
	}

	public static SynergyDefinition Get(string idOrName)
	{
		EnsureInitialized();
		if (string.IsNullOrWhiteSpace(idOrName)) return null;
		string norm = NormalizeId(idOrName);
		return _byName.TryGetValue(norm, out var def) ? def : (_byName.TryGetValue(idOrName, out def) ? def : null);
	}

	public static bool UpdateDescriptionAndVariables(
		int playerNumber,
		string idOrName,
		string description,
		Dictionary<string, string> variables)
	{
		var definition = Get(idOrName);
		if (playerNumber <= 0 || definition == null) return false;

		_playerOverrides[(playerNumber, definition.Id)] = (
			description ?? "",
			variables != null
				? new Dictionary<string, string>(variables, StringComparer.OrdinalIgnoreCase)
				: new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase));
		return true;
	}

	public static string FormatDescriptionForPlayer(int playerNumber, string idOrName, int activeTier = 0)
	{
		var definition = Get(idOrName);
		if (definition == null) return "";

		string desc = definition.Description;
		Dictionary<string, string> vars;

		if (_playerOverrides.TryGetValue((playerNumber, definition.Id), out var playerOverride))
		{
			desc = string.IsNullOrEmpty(playerOverride.Description) ? definition.Description : playerOverride.Description;
			vars = new Dictionary<string, string>(playerOverride.Variables, StringComparer.OrdinalIgnoreCase);
		}
		else
		{
			vars = new Dictionary<string, string>(definition.Variables, StringComparer.OrdinalIgnoreCase);
		}

		if (_dynamicTokenResolvers.TryGetValue(definition.Id, out var resolver))
		{
			int targetId = playerNumber > 0 ? playerNumber : (PlayerManager.Instance?.CurrentScoutedPlayerId ?? 1);
			resolver(targetId, vars);
		}

		return SynergyDefinition.Format(desc, vars, activeTier);
	}

	public static bool HasSynergy(string idOrName)
	{
		EnsureInitialized();
		if (string.IsNullOrWhiteSpace(idOrName)) return false;
		string norm = NormalizeId(idOrName);
		return _byName.ContainsKey(norm) || _byName.ContainsKey(idOrName);
	}

	public static string NormalizeId(string raw)
	{
		if (string.IsNullOrWhiteSpace(raw)) return "";
		string trimmed = raw.Trim();
		if (trimmed == "-" || trimmed.Equals("none", StringComparison.OrdinalIgnoreCase)) return "";
		return trimmed.ToLowerInvariant().Replace(" ", "_");
	}

	public static string[] NormalizeIds(IEnumerable<string> rawList)
	{
		if (rawList == null) return Array.Empty<string>();
		var list = new List<string>();
		foreach (var r in rawList)
		{
			string id = NormalizeId(r);
			if (!string.IsNullOrEmpty(id) && HasSynergy(id) && !list.Contains(id))
			{
				list.Add(id);
			}
		}
		return list.ToArray();
	}

	private static void EnsureInitialized()
	{
		if (_initialized) return;
		_initialized = true;

		_byName.Clear();
		_origins.Clear();
		_traits.Clear();
		_all.Clear();

		RegisterDynamicTokens("esper", (targetId, vars) =>
		{
			int takedowns = (int)UnitStackManager.GetStackForPlayer(targetId, "esper_takedowns");
			float trueDmgBonus = MisakaUnit.GetBonusTrueDmgRate(takedowns);
			vars["takedowns"] = takedowns.ToString();
			vars["trueDmg"] = ((int)(trueDmgBonus * 100)).ToString();
		});

		RegisterDefinitions();
		RefreshDynamicUnits();
	}

    public static List<UnitData> GetUnitsForSynergy(string synergyId)
    {
        EnsureInitialized();
        string id = NormalizeId(synergyId);
        if (string.IsNullOrEmpty(id)) return new List<UnitData>();
        return UnitRegistry.GetAll().Concat(GameDatabase.Units.Values)
            .Where(unit => unit != null && !string.IsNullOrEmpty(unit.Name) && unit.Cost > 0 && unit.Id != ItemAnvilDefinition.DefinitionId)
            .DistinctBy(unit => unit.Name, StringComparer.OrdinalIgnoreCase)
            .Where(unit => (unit.Origins?.Any(tag => NormalizeId(tag) == id) ?? false)
                || (unit.Traits?.Any(tag => NormalizeId(tag) == id) ?? false))
            .OrderBy(unit => unit.Cost).ThenBy(unit => unit.Name, StringComparer.OrdinalIgnoreCase).ToList();
    }

    public static void RefreshDynamicUnits()
    {
        EnsureInitialized();
        foreach (var def in _all)
            def.Units = GetUnitsForSynergy(def.Id).Select(unit => unit.Name).ToArray();
    }

	private static void Register(SynergyDefinition def)
	{
		if (string.IsNullOrEmpty(def.Id)) return;
		if (_byName.ContainsKey(def.Id) || _byName.ContainsKey(def.Name)) return;

		_all.Add(def);
		_byName[def.Id] = def;
		_byName[def.Name] = def;

		if (def.Type == SynergyType.Origin)
			_origins.Add(def);
		else
			_traits.Add(def);
	}

	public static string ColorizeSlashValues(string text, int activeTier)
	{
		if (string.IsNullOrEmpty(text) || !text.Contains('/')) return text;

		return SlashValueRegex.Replace(text, match =>
		{
			string[] parts = match.Value.Split('/');
			if (parts.Length <= 1) return match.Value;

			int targetIdx = activeTier - 1; // 1-based activeTier to 0-based index
			for (int i = 0; i < parts.Length; i++)
			{
				if (i == targetIdx)
				{
					parts[i] = $"[b]{parts[i]}[/b]";
				}
			}
			return string.Join("/", parts);
		});
	}

	public static float ParseTierValue(string raw, int tier)
	{
		if (tier <= 0 || string.IsNullOrWhiteSpace(raw)) return 0f;
		string clean = raw.Replace("%", "").Trim();
		if (clean.Contains('/'))
		{
			var parts = clean.Split('/');
			int idx = Mathf.Clamp(tier - 1, 0, parts.Length - 1);
			if (float.TryParse(parts[idx], System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out float val))
			{
				return raw.Contains('%') ? val / 100f : val;
			}
		}
		else
		{
			if (float.TryParse(clean, System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out float val))
			{
				return raw.Contains('%') ? val / 100f : val;
			}
		}
		return 0f;
	}

	public static string ColorizeTierValues(string effectText, int tierIndex, int activeTier)
	{
		if (string.IsNullOrEmpty(effectText) || !effectText.Contains('/')) return effectText ?? "";

		return SlashValueRegex.Replace(effectText, match =>
		{
			string[] parts = match.Value.Split('/');
			if (parts.Length <= 1) return match.Value;

			int highlightIdx = tierIndex;
			string colorCode = (activeTier == tierIndex + 1) ? "#33D959" : "#FFE059";

			for (int i = 0; i < parts.Length; i++)
			{
				if (i == highlightIdx)
				{
					parts[i] = $"[color={colorCode}]{parts[i]}[/color]";
				}
			}
			return string.Join("/", parts);
		});
	}

	private static void PopulateTiersFromBreakpoints(SynergyDefinition def, params string[] tierEffects)
	{
		def.Tiers.Clear();
		if (def.Breakpoints == null) return;

		for (int i = 0; i < def.Breakpoints.Length; i++)
		{
			string eff = (tierEffects != null && i < tierEffects.Length) 
				? tierEffects[i] 
				: (tierEffects != null && tierEffects.Length > 0 ? tierEffects[0] : "");

			def.Tiers.Add(new SynergyTier
			{
				Count = def.Breakpoints[i],
				Effect = eff
			});
		}
	}

	public static SynergyDefinition RegisterSynergy(
		string id,
		string name,
		string type,
		string description,
		int[] breakpoints,
		string icon,
		Dictionary<string, string> variables = null,
		bool showBreakpointsInTooltip = true,
		params string[] tierEffects)
	{
		var def = new SynergyDefinition
		{
			Id = id,
			Name = name,
			TypeString = type,
			Description = description,
			Breakpoints = breakpoints,
			ShowBreakpointsInTooltip = showBreakpointsInTooltip,
			Icon = icon,
			Variables = variables ?? new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
		};
		if (tierEffects != null && tierEffects.Length > 0)
		{
			PopulateTiersFromBreakpoints(def, tierEffects);
		}
		Register(def);
		return def;
	}

	private static void RegisterDefinitions()
	{
		// 1. Hero
		RegisterSynergy("hero", "Hero", "Origin",
			"Heroes gain {unitBonusStat_value_1} bonus {unitBonusStat_type_1} and {unitBonusStat_type_2}. If a hero died, restores {unitBonusEffect_value_1} {unitBonusEffect_type_1}.",
			new[] { 2, 4, 6, 8 }, "HER",
			new()
			{
				{ "unitBonusStat_value_1", Values.Hero_BonusStat_1_String },
				{ "unitBonusStat_type_1", "Attack Damage" },
				{ "unitBonusStat_type_2", "Ability Power" },
				{ "unitBonusEffect_value_1", Values.Hero_BonusEffect_1_String },
				{ "unitBonusEffect_type_1", "max health" }
			},
			true,
			"Gain 25% bonus AD & AP; restore 8% max HP on ally death.",
			"Gain 30% bonus AD & AP; restore 10% max HP on ally death.",
			"Gain 35% bonus AD & AP; restore 12% max HP on ally death.",
			"Gain 40% bonus AD & AP; restore 15% max HP on ally death."
		);

		// 2. Wild
		RegisterSynergy("wild", "Wild", "Origin",
			"Wild units gain a random buff every {unitBonusEffect_value_1}{unitBonusEffect_type_1} for {unitBonusEffect_value_2} {unitBonusEffect_type_2}.\n\nBonus options:\n- Attack Damage & AP: {unitBonusStat_value_1}\n- Armor & MR: {unitBonusStat_value_2}\n- Attack Speed: {unitBonusStat_value_3}\n- Critical Chance: {unitBonusStat_value_4}",
			new[] { 1, 2, 3 }, "WLD",
			new()
			{
				{ "unitBonusEffect_value_1", Values.Wild_BonusEffect_1_String },
				{ "unitBonusEffect_type_1", "s" },
				{ "unitBonusEffect_value_2", Values.Wild_BonusEffect_2_String },
				{ "unitBonusEffect_type_2", "seconds" },
				{ "unitBonusStat_value_1", Values.Wild_BonusStat_1_String },
				{ "unitBonusStat_value_2", Values.Wild_BonusStat_2_String },
				{ "unitBonusStat_value_3", Values.Wild_BonusStat_3_String },
				{ "unitBonusStat_value_4", Values.Wild_BonusStat_4_String }
			},
			true,
			"Buff lasts 5s (20 AD/AP, 25 Armor/MR, 25% AS, 20% Crit).",
			"Buff lasts 8s (35 AD/AP, 40 Armor/MR, 45% AS, 35% Crit).",
			"Buff lasts 10s (50 AD/AP, 60 Armor/MR, 70% AS, 50% Crit)."
		);

		// 3. Master
		RegisterSynergy("master", "Master", "Origin",
			"At round start, masters pick the weakest ally as disciple. Each ability cast grants {unitBonusStat_value_1} {unitBonusStat_type_1} and {unitBonusStat_type_2} to the disciple until combat ends.",
			new[] { 1, 2, 3 }, "MST",
			new()
			{
				{ "unitBonusStat_value_1", Values.Master_BonusStat_1_String },
				{ "unitBonusStat_type_1", "Attack Damage" },
				{ "unitBonusStat_type_2", "Ability Power" }
			},
			true,
			"Grants 10% Attack Damage and Ability Power to disciple.",
			"Grants 20% Attack Damage and Ability Power to disciple.",
			"Grants 30% Attack Damage and Ability Power to disciple."
		);

		// 4. Holy Grail
		RegisterSynergy("holy_grail", "Holy Grail", "Origin",
			"Holy Grail units deal {unitBonusStat_value_1} bonus damage for each dead enemy unit.",
			new[] { 3, 6, 9 }, "HGL",
			new()
			{
				{ "unitBonusStat_value_1", Values.HolyGrail_BonusStat_1_String }
			},
			true,
			"Deal 10% bonus damage per dead enemy unit.",
			"Deal 15% bonus damage per dead enemy unit.",
			"Deal 20% bonus damage per dead enemy unit."
		);

		// 5. Spirit
		RegisterSynergy("spirit", "Spirit", "Origin",
			"Spirits gain {unitBonusStat_value_1} bonus stats for each dead allied unit, increased if the single remaining unit is a spirit.",
			new[] { 3, 6, 9 }, "SPT",
			new()
			{
				{ "unitBonusStat_value_1", Values.Spirit_BonusStat_1_String }
			},
			true,
			"Gain 5% bonus stats per dead ally.",
			"Gain 8% bonus stats per dead ally.",
			"Gain 10% bonus stats per dead ally."
		);

		// 6. Darkness
		RegisterSynergy("darkness", "Darkness", "Origin",
			"Ability damage applies Shock. Reaching 5 stacks deals {unitBonusEffect_value_1} {unitBonusEffect_type_1} and stuns for {unitBonusEffect_value_2} {unitBonusEffect_type_2}.",
			new[] { 1, 4 }, "DRK",
			new()
			{
				{ "unitBonusEffect_value_1", Values.Darkness_BonusEffect_1_String },
				{ "unitBonusEffect_type_1", "true damage" },
				{ "unitBonusEffect_value_2", Values.Darkness_BonusEffect_2_String },
				{ "unitBonusEffect_type_2", "seconds" }
			},
			true,
			"Deals 150 true damage and stuns for 1.0 second.",
			"Deals 300 true damage and stuns for 2.0 seconds."
		);

		// 7. Primordial
		RegisterSynergy("primordial", "Primordial", "Origin",
			"The strongest Takamiya Mio on board [color=#FF462E]sacrifices[/color] a random allied unit every 8 seconds to permanently stack her [color=#77c4ff]Ability Power[/color] by 3. For each sacrificed ally, she reduces her max mana by 5 until the end of combat.\n\nIf the strongest Takamiya Mio dies, this effect will be halted.",
			new[] { 1 }, "PRM",
			new()
			{
				{ "unitBonusStat_value_1", Values.Primordial_BonusStat_1_String },
				{ "unitBonusStat_type_1", "max health" },
				{ "unitBonusStat_value_2", Values.Primordial_BonusStat_2_String },
				{ "unitBonusStat_type_2", "max mana" }
			},
			showBreakpointsInTooltip: false
		);

		// 8. Esper
		RegisterSynergy("esper", "Esper", "Origin",
			"Every 5 takedowns of your strongest Misaka will increase her ability target limit by 1 (max 5).\n\nAt max limit, she deals {unitBonusStat_value_1} bonus {unitBonusStat_type_1} for each succeeding takedown.\n\nTakedowns: {takedowns}\nBonus True Damage: {trueDmg}%",
			new[] { 1 }, "ESP",
			new()
			{
				{ "unitBonusStat_value_1", Values.Esper_BonusStat_1_String },
				{ "unitBonusStat_type_1", "true damage" },
				{ "takedowns", "0" },
				{ "trueDmg", "0" }
			},
			showBreakpointsInTooltip: false
		);

		// 9. Knight
		RegisterSynergy("knight", "Knight", "Trait",
			"Knights gain {unitBonusStat_value_1} bonus {unitBonusStat_type_1}.",
			new[] { 2, 4, 6 }, "KNT",
			new()
			{
				{ "unitBonusStat_value_1", Values.Knight_BonusStat_1_String },
				{ "unitBonusStat_type_1", "Armor" }
			},
			true,
			"Knights gain 25 bonus Armor.",
			"Knights gain 50 bonus Armor.",
			"Knights gain 90 bonus Armor."
		);

		// 10. Mage
		RegisterSynergy("mage", "Mage", "Trait",
			"Mages restore {unitBonusStat_value_1} {unitBonusStat_type_1} every 3 seconds.",
			new[] { 2, 4, 6 }, "MAG",
			new()
			{
				{ "unitBonusStat_value_1", Values.Mage_BonusStat_1_String },
				{ "unitBonusStat_type_1", "Mana" }
			},
			true,
			"Mages restore 4 Mana every 3 seconds.",
			"Mages restore 8 Mana every 3 seconds.",
			"Mages restore 15 Mana every 3 seconds."
		);

		// 11. Bruiser
		RegisterSynergy("bruiser", "Bruiser", "Trait",
			"Bruisers gain {unitBonusStat_value_1} bonus {unitBonusStat_type_1} and {unitBonusStat_value_2} {unitBonusStat_type_2}. Increased by [color=#77c4ff]50%[/color] if health is below 30%.",
			new[] { 2, 4, 6 }, "BRS",
			new()
			{
				{ "unitBonusStat_value_1", Values.Bruiser_BonusStat_1_String },
				{ "unitBonusStat_type_1", "Health" },
				{ "unitBonusStat_value_2", Values.Bruiser_BonusStat_2_String },
				{ "unitBonusStat_type_2", "Attack Damage" }
			},
			true,
			"Gain 200 Health and 15 AD.",
			"Gain 450 Health and 30 AD.",
			"Gain 800 Health and 50 AD."
		);

		// 12. Fatalist
		RegisterSynergy("fatalist", "Fatalist", "Trait",
			"Dealing critical damage to an enemy deals {unitBonusStat_value_1} bonus {unitBonusStat_type_1}.",
			new[] { 2, 4, 6 }, "FAT",
			new()
			{
				{ "unitBonusStat_value_1", Values.Fatalist_BonusStat_1_String },
				{ "unitBonusStat_type_1", "Critical Damage" }
			},
			true,
			"Critical hits deal 15% bonus Critical Damage.",
			"Critical hits deal 30% bonus Critical Damage.",
			"Critical hits deal 55% bonus Critical Damage."
		);
	}
}

public enum SynergyType
{
	Origin,
	Trait
}

public class SynergyTier
{
	public int Count { get; set; }
	public string Effect { get; set; } = "";

	public string FormatEffect(int tierIndex, int activeTier)
	{
		if (string.IsNullOrEmpty(Effect)) return "";
		return SynergyTable.ColorizeTierValues(Effect, tierIndex, activeTier);
	}
}

public class SynergyDefinition
{
	public string Id { get; set; } = "";
	public string Name { get; set; } = "";
	public string TypeString { get; set; } = "Origin";
	public string Description { get; set; } = "";
	public int[] Breakpoints { get; set; } = Array.Empty<int>();
	public bool ShowBreakpointsInTooltip { get; set; } = true;
	public string[] Units { get; set; } = Array.Empty<string>();
	public string Icon { get; set; } = "★";
	public string IconPath { get; set; } = "";
	public List<SynergyTier> Tiers { get; set; } = new();
	public Dictionary<string, string> Variables { get; set; } = new(StringComparer.OrdinalIgnoreCase);

	public SynergyType Type => TypeString.Equals("Trait", StringComparison.OrdinalIgnoreCase)
		? SynergyType.Trait
		: SynergyType.Origin;

	private string _breakpointsText;
	public string BreakpointsText => _breakpointsText ??= (Breakpoints != null && Breakpoints.Length > 0 ? string.Join(" > ", Breakpoints) : "");

	public int GetActiveTier(int count)
	{
		if (Breakpoints == null) return 0;
		int tier = 0;
		for (int i = 0; i < Breakpoints.Length; i++)
		{
			if (count >= Breakpoints[i]) tier = i + 1;
		}
		return tier;
	}

	public int GetNextBreakpoint(int count)
	{
		if (Breakpoints == null) return 0;
		for (int i = 0; i < Breakpoints.Length; i++)
		{
			if (count < Breakpoints[i]) return Breakpoints[i];
		}
		return 0;
	}

	public string FormatDescription(int activeTier = 0) => Format(Description, Variables, activeTier);

	public static string Format(string description, IDictionary<string, string> variables, int activeTier = 0)
	{
		if (string.IsNullOrEmpty(description)) return "";
		string result = SynergyTable.StripBbCodeBold(description);
		if (variables != null && variables.Count > 0)
		{
			foreach (var kvp in variables)
			{
				string val = kvp.Value;
				if (val != null && val.Contains('/')) val = SynergyTable.ColorizeSlashValues(val, activeTier);
				result = result.Replace($"{{{kvp.Key}}}", val);
			}
		}
		return result;
	}

	public string FormatTierEffect(int tierIndex, int activeTier)
	{
		if (Tiers != null && tierIndex >= 0 && tierIndex < Tiers.Count)
			return Tiers[tierIndex].FormatEffect(tierIndex, activeTier);
		return "";
	}

	public float GetBonusStatValue(int statIndex = 1, int tier = 1)
	{
		string key = $"unitBonusStat_value_{statIndex}";
		if (Variables != null && Variables.TryGetValue(key, out var raw))
			return SynergyTable.ParseTierValue(raw, tier);
		return 0f;
	}

	public float GetBonusEffectValue(int effectIndex = 1, int tier = 1)
	{
		string key = $"unitBonusEffect_value_{effectIndex}";
		if (Variables != null && Variables.TryGetValue(key, out var raw))
			return SynergyTable.ParseTierValue(raw, tier);
		return 0f;
	}
}
