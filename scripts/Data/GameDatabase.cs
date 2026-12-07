using System;
using System.Collections.Generic;
using Godot;

public static class GameDatabase
{
	public static Dictionary<string, UnitData> Units { get; private set; } = new(StringComparer.OrdinalIgnoreCase);
	public static Dictionary<int, UnitData> UnitsById { get; private set; } = new();
	public static IReadOnlyDictionary<int, ItemData> Items => ItemCatalog.All;
	public static Dictionary<int, AbilityData> Abilities { get; private set; } = new();

	private static bool _isLoaded = false;

	static GameDatabase()
	{
		Initialize();
	}

	public static void Initialize()
	{
		if (_isLoaded) return;
		LoadUnits();
		LoadAbilities();
		FloatingCombatText.Initialize();
		_isLoaded = true;
	}

	public static UnitData GetUnit(string name)
	{
		if (!_isLoaded) Initialize();
		if (string.IsNullOrEmpty(name)) return null;
		if (Units.TryGetValue(name, out var data)) return data;

		// Fallback to UnitRegistry directly
		var regUnit = UnitRegistry.Get(name);
		if (regUnit != null) return regUnit;

		// Partial or prefix match
		foreach (var (k, v) in Units)
		{
			if (k.StartsWith(name, StringComparison.OrdinalIgnoreCase) ||
			    name.StartsWith(k, StringComparison.OrdinalIgnoreCase))
			{
				return v;
			}
		}
		return null;
	}

	public static ItemData GetItem(int id)
	{
		if (!_isLoaded) Initialize();
		return Items.TryGetValue(id, out var data) ? data : null;
	}

	public static AbilityData GetAbility(int id)
	{
		if (!_isLoaded) Initialize();
		return Abilities.TryGetValue(id, out var data) ? data : null;
	}

	public static UnitData GetUnitById(int id)
	{
		if (!_isLoaded) Initialize();
		return UnitsById.TryGetValue(id, out var data) ? data : UnitRegistry.GetById(id);
	}

	private static void LoadUnits()
	{
		// In-code unit definitions are the single source of truth
		UnitRegistry.ApplyUnitDefinitions(Units, UnitsById);
	}

	private static void LoadAbilities()
	{
		// Code-defined abilities are registered into GameDatabase
		UnitAbilities.ApplyUnitAbilityDefinitions(Abilities);
	}
}


// Role stat tables per star applied to Cost >= 1 units.

public static class RoleStatTable
{
	// Base Health columns: [cost1, cost2, cost3, cost4, cost5]
	private static readonly int[] FighterHp = { 700, 900, 1150, 1450, 1800 };
	private static readonly int[] TankHp = { 800, 1000, 1300, 1700, 2200 };
	private static readonly int[] AssassinHp = { 500, 650, 850, 1100, 1400 };
	private static readonly int[] CasterHp = { 400, 550, 750, 1000, 1300 };

	// Per-star combat stat rows: [star1, star2, star3]
	private static readonly int[] FighterAd = { 25, 50, 75 };      // 25 (+25/25)
	private static readonly int[] TankAd = { 50, 75, 100 };        // 50 (+25/25)
	private static readonly int[] AssassinAd = { 50, 75, 125 };    // 50 (+25/50)
	private static readonly int[] CasterAd = { 25, 50, 75 };       // 25 (+25/25)

	private static readonly int[] FighterAp = { 0, 25, 75 };       // 0 (+25/50)
	private static readonly int[] TankAp = { 25, 50, 75 };         // 25 (+25/25)
	private static readonly int[] AssassinAp = { 25, 50, 75 };     // 25 (+25/25)
	private static readonly int[] CasterAp = { 50, 75, 125 };      // 50 (+25/50)

	private static readonly int[] FighterRes = { 15, 20, 25 };     // 15 (+5/5)
	private static readonly int[] TankRes = { 25, 35, 50 };        // 25 (+10/15)
	private static readonly int[] AssassinRes = { 10, 15, 25 };    // 10 (+5/10)
	private static readonly int[] CasterRes = { 5, 10, 15 };       // 5 (+5/5)

	// Base health before star bonuses. Cost clamps to the 1..5 columns.
	public static int BaseHealth(string role, int cost)
	{
		int idx = Mathf.Clamp(cost, 1, 5) - 1;
		return role switch
		{
			"Tank" => TankHp[idx],
			"Assassin" => AssassinHp[idx],
			"Caster" => CasterHp[idx],
			_ => FighterHp[idx],
		};
	}

	// Bonus health granted at 2-star and 3-star by role.
	public static int AdditionalHealth(string role, int star)
	{
		return star switch
		{
			2 => role switch
			{
				"Tank" => 750,      // 450 + (150 * 2)
				"Assassin" => 500,  // 300 + (100 * 2)
				"Caster" => 350,    // 250 + (50 * 2)
				_ => 600,           // Fighter: 400 + (100 * 2)
			},
			3 => role switch
			{
				"Tank" => 1100,     // 650 + (150 * 3)
				"Assassin" => 750,  // 450 + (100 * 3)
				"Caster" => 550,    // 400 + (50 * 3)
				_ => 900,           // Fighter: 600 + (100 * 3)
			},
			_ => 0,
		};
	}

	// Attack damage per star
	public static int AttackDamage(string role, int starIdx)
	{
		var arr = role switch
		{
			"Tank" => TankAd,
			"Assassin" => AssassinAd,
			"Caster" => CasterAd,
			_ => FighterAd,
		};
		return arr[Mathf.Clamp(starIdx, 0, arr.Length - 1)];
	}

	public static int[] AttackDamage(string role)
	{
		var arr = role switch
		{
			"Tank" => TankAd,
			"Assassin" => AssassinAd,
			"Caster" => CasterAd,
			_ => FighterAd,
		};
		return (int[])arr.Clone();
	}

	// Flat AP per star
	public static int Ap(string role, int starIdx)
	{
		var arr = role switch
		{
			"Tank" => TankAp,
			"Assassin" => AssassinAp,
			"Caster" => CasterAp,
			_ => FighterAp,
		};
		return arr[Mathf.Clamp(starIdx, 0, arr.Length - 1)];
	}

	public static int[] Ap(string role)
	{
		var arr = role switch
		{
			"Tank" => TankAp,
			"Assassin" => AssassinAp,
			"Caster" => CasterAp,
			_ => FighterAp,
		};
		return (int[])arr.Clone();
	}

	// Armor per star
	public static int Armor(string role, int starIdx)
	{
		var arr = role switch
		{
			"Tank" => TankRes,
			"Assassin" => AssassinRes,
			"Caster" => CasterRes,
			_ => FighterRes,
		};
		return arr[Mathf.Clamp(starIdx, 0, arr.Length - 1)];
	}

	public static int[] Armor(string role)
	{
		var arr = role switch
		{
			"Tank" => TankRes,
			"Assassin" => AssassinRes,
			"Caster" => CasterRes,
			_ => FighterRes,
		};
		return (int[])arr.Clone();
	}

	// Magic resist per star 
	public static int MagicResist(string role, int starIdx)
	{
		var arr = role switch
		{
			"Tank" => TankRes,
			"Assassin" => AssassinRes,
			"Caster" => CasterRes,
			_ => FighterRes,
		};
		return arr[Mathf.Clamp(starIdx, 0, arr.Length - 1)];
	}

	public static int[] MagicResist(string role)
	{
		var arr = role switch
		{
			"Tank" => TankRes,
			"Assassin" => AssassinRes,
			"Caster" => CasterRes,
			_ => FighterRes,
		};
		return (int[])arr.Clone();
	}

	// Mana gained per basic attack
	public static int ManaGainPerAttack(string role)
	{
		return role switch
		{
			"Tank" => 4,
			"Assassin" => 8,
			"Caster" => 10,
			_ => 6,
		};
	}

	// Mana gained per damage taken
	public static int ManaGainOnDamageTaken(string role)
	{
		return role switch
		{
			"Tank" => 7,
			"Assassin" => 5,
			"Caster" => 1,
			_ => 3,
		};
	}
}
