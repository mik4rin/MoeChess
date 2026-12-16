using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.Json.Serialization;
using Godot;

public static class ItemCatalog
{
	private static readonly int[] CarryRecommended = { 1108, 1107, 1707 };
	private static readonly int[] AssassinRecommended = { 1108, 1708, 1104 };
	private static readonly int[] MageRecommended = { 1208, 1202, 1606 };
	private static readonly int[] TankRecommended = { 1305, 1304, 1505 };
	private static readonly int[] FighterRecommended = { 1104, 1105, 1307 };
	private static readonly int[] SupportRecommended = { 1406, 1506, 1205 };

	public static IReadOnlyList<int> GetRecommendedItems(string role) => (role ?? "").Trim().ToLowerInvariant() switch
	{
		"carry" or "marksman" => CarryRecommended,
		"assassin" => AssassinRecommended,
		"mage" or "caster" => MageRecommended,
		"tank" => TankRecommended,
		"support" => SupportRecommended,
		_ => FighterRecommended
	};

	private static readonly ItemData[] BasicItems =
	{
		Item(1, "Machete", "+15 Attack Damage", atkDmg: 15),
		Item(2, "Black Magic Scepter", "+15 Ability Power", ap: 15),
		Item(3, "Chain Vest", "+20 Armor", armor: 20),
		Item(4, "Negatron Cloak", "+20 Magic Resistance", magicRes: 20),
		Item(5, "Giant's Belt", "+150 Health", health: 150),
		Item(6, "Sapphire", "+15 Starting Mana", manaStarting: 15),
		Item(7, "Deceitful Shaft", "+15% Attack Speed", atkSpd: 0.15f),
		Item(8, "Sparring Gloves", "+20% Critical Chance", critCh: 0.2f),
		Item(9, "Gear", "Does not grant stats on its own. Combine with another Tier-1 item to forge a Synergy Emblem, or with another Gear for +1 Maximum Team Size."),
	};
	public static int Tier1Count => BasicItems.Length;
	public static int TotalTier2Combinations => Tier1Count * (Tier1Count + 1) / 2;
	private static readonly ItemData[] ItemTable = BuildItemTable();
	private static readonly Dictionary<(int, int), ItemData> RecipeLookup = BuildRecipeLookup();

	private static Dictionary<(int, int), ItemData> BuildRecipeLookup()
	{
		var map = new Dictionary<(int, int), ItemData>();
		foreach (var item in ItemTable)
			if (item.Tier == 2)
				map[(Math.Min(item.IngredientA, item.IngredientB), Math.Max(item.IngredientA, item.IngredientB))] = item;
		return map;
	}

	private static ItemData[] BuildItemTable()
	{
		var definitions = new Dictionary<(int, int), ItemData>
		{
			[(1, 1)] = Item(1101, "Bloodied Axe", "Takedowns grant +6 Attack Damage for the rest of combat.", atkDmg: 45, dmgMultiplier: 0.08f, passiveKey: "ad_takedown"),
			[(1, 2)] = Item(1102, "Moon Blade", "Casting an ability grants +15 Attack Damage and +15 Ability Power for 5s.", atkDmg: 20, ap: 25, passiveKey: "hybrid_strike"),
			[(1, 3)] = Item(1103, "Vanguard Sabre", "Once per combat below 50% Health, gain a 250 Health shield and +15% Attack Speed.", atkDmg: 20, armor: 25, passiveKey: "low_hp_shield_ad"),
			[(1, 4)] = Item(1104, "Blazing Ring of Hatred", "Gain 18% Omnivamp. Once per combat below 40% Health, gain a 200 Health shield.", atkDmg: 20, magicRes: 25, passiveKey: "blood_vamp"),
			[(1, 5)] = Item(1105, "Titan's Cleaver", "Basic attacks deal bonus physical damage equal to 4% of the target's max Health.", atkDmg: 20, health: 220, passiveKey: "hp_execute"),
			[(1, 6)] = Item(1106, "Lunar Spear", "Basic attacks restore +5 bonus Mana.", atkDmg: 20, manaStarting: 20, passiveKey: "mana_on_attack"),
			[(1, 7)] = Item(1107, "Light Striker", "Deal +20% bonus damage against enemies with over 1800 max Health.", atkDmg: 20, atkSpd: 0.20f, passiveKey: "giant_hunter"),
			[(1, 8)] = Item(1108, "Phoenix Edge", "Abilities can critically strike.", atkDmg: 35, critCh: 0.35f, dmgMultiplier: 0.1f, canAbilityCrit: true, unique: true, passiveKey: "ability_crit"),
			[(1, 9)] = Item(1109, "Hero Emblem", "The holder gains the Hero Origin.", atkDmg: 15, unique: true, grantsSynergy: "hero"),
			[(2, 2)] = Item(1202, "Fatal Cataclysm", "Casting an ability grants +8 Ability Power for the rest of combat.", ap: 55, dmgMultiplier: 0.10f, passiveKey: "ap_surge"),
			[(2, 3)] = Item(1203, "Frost Queen's Crown", "Casting an ability grants a 160 Health shield for 4s.", ap: 25, armor: 25, passiveKey: "cast_shield"),
			[(2, 4)] = Item(1204, "Abyssal Core", "Ability damage reduces the target's Magic Resist by 25% for 4s.", ap: 25, magicRes: 25, passiveKey: "mr_shred"),
			[(2, 5)] = Item(1205, "Ember Codex", "Ability hits scorch the target for 30 bonus magic damage.", ap: 25, health: 200, passiveKey: "spell_burn"),
			[(2, 6)] = Item(1206, "Concentrated Vindication", "Gain +10 Ability Power every 4 seconds in combat.", ap: 25, manaStarting: 20, passiveKey: "ramp_ap_tick"),
			[(2, 7)] = Item(1207, "Arc Spark", "Static Charge: every third successful basic attack hit against a living enemy deals 20 bonus magic damage. Duplicate Static Charge effects do not stack.", ap: 15, atkSpd: 0.15f, unique: true, passiveKey: "static_charge"),
			[(2, 8)] = Item(1208, "Starlight Gauntlet", "Abilities can critically strike.", ap: 35, critCh: 0.35f, canAbilityCrit: true, unique: true, passiveKey: "ability_crit"),
			[(2, 9)] = Item(1209, "Darkness Emblem", "The holder gains the Darkness Origin.", ap: 15, unique: true, grantsSynergy: "darkness"),
			[(3, 3)] = Item(1303, "Iron Temple", "When hit by a basic attack, reflect 25 magic damage back to the attacker.", armor: 55, health: 100, passiveKey: "thorns_reflect"),
			[(3, 4)] = Item(1304, "Dragonic Armor", "Taking damage grants +3 Armor and +3 Magic Resist for the rest of combat (up to 15 stacks).", armor: 35, magicRes: 35, passiveKey: "fortify_hit"),
			[(3, 5)] = Item(1305, "Sunfire Bulwark", "Every 2s, burn the nearest enemy within 2 hexes for 35 magic damage.", armor: 30, health: 250, unique: true, passiveKey: "aura_burn"),
			[(3, 6)] = Item(1306, "Bastion Vow", "Combat start: gain a 240 Health shield and +15 Armor for 6s.", armor: 25, manaStarting: 25, passiveKey: "mana_start_shield"),
			[(3, 7)] = Item(1307, "Juggernaut Mail", "Attacking or taking damage grants +2 Attack Damage and +2 Ability Power (up to 25 stacks).", armor: 25, atkSpd: 0.20f, passiveKey: "titan_ramp"),
			[(3, 8)] = Item(1308, "Duelist Guard", "Landing a critical strike grants a 75 Health shield for 3s.", armor: 25, critCh: 0.25f, passiveKey: "crit_shield"),
			[(3, 9)] = Item(1309, "Knight Emblem", "The holder gains the Knight Trait.", armor: 20, unique: true, grantsSynergy: "knight"),
			[(4, 4)] = Item(1404, "Dark Sphere of Resolve", "Restore 3.5% max Health every 2 seconds in combat.", magicRes: 60, health: 120, passiveKey: "regen_tick"),
			[(4, 5)] = Item(1405, "Frostveil Shroud", "Enemies that hit the holder with attacks are Chilled for 2.5s.", magicRes: 30, health: 250, passiveKey: "chill_attacker"),
			[(4, 6)] = Item(1406, "Chalice of Flow", "Restore +6 Mana every 2 seconds in combat.", magicRes: 25, manaStarting: 25, passiveKey: "mana_tick"),
			[(4, 7)] = Item(1407, "Stormpiercer", "Basic attacks reduce the target's Armor by 20% for 4s.", magicRes: 25, atkSpd: 0.25f, passiveKey: "armor_shred"),
			[(4, 8)] = Item(1408, "Jaden Elusiveness", "Combat start: immune to crowd control and gain +10% Attack Speed for 10s.", magicRes: 25, critCh: 0.25f, atkSpd: 0.15f, unique: true, passiveKey: "cc_immune_start"),
			[(4, 9)] = Item(1409, "Spirit Emblem", "The holder gains the Spirit Origin.", magicRes: 20, unique: true, grantsSynergy: "spirit"),
			[(5, 5)] = Item(1505, "Heart of Giants", "Combat start: gain +10% bonus max Health.", health: 450, passiveKey: "hp_percent_start"),
			[(5, 6)] = Item(1506, "Lifespring Orb", "Casting an ability heals the holder for 10% of max Health.", health: 220, manaStarting: 25, passiveKey: "cast_heal"),
			[(5, 7)] = Item(1507, "Tempest Harpoon", "Basic attacks grant +5% Attack Speed for the rest of combat (up to 25 stacks).", health: 200, atkSpd: 0.25f, passiveKey: "as_on_hit"),
			[(5, 8)] = Item(1508, "Breaker's Buckler", "Hitting a shielded enemy deals +25 bonus true damage.", health: 220, critCh: 0.25f, dmgMultiplier: 0.10f, passiveKey: "shield_breaker"),
			[(5, 9)] = Item(1509, "Bruiser Emblem", "The holder gains the Bruiser Trait.", health: 150, unique: true, grantsSynergy: "bruiser"),
			[(6, 6)] = Item(1606, "Seraph's Crest", "After casting an ability, restore +15 Mana.", manaStarting: 40, ap: 15, passiveKey: "mana_refund_cast"),
			[(6, 7)] = Item(1607, "Voltaic Shiv", "Every 3rd basic attack arcs 30 magic damage to up to 2 enemies.", manaStarting: 20, atkSpd: 0.25f, ap: 15, passiveKey: "chain_spark"),
			[(6, 8)] = Item(1608, "Ring of Rebellion", "Combat start: gain 15% Omnivamp and +12% Damage.", manaStarting: 20, critCh: 0.25f, atkDmg: 15, ap: 15, passiveKey: "fortune_vamp"),
			[(6, 9)] = Item(1609, "Mage Emblem", "The holder gains the Mage Trait.", manaStarting: 15, unique: true, grantsSynergy: "mage"),
			[(7, 7)] = Item(1707, "Galebow", "Basic attacks grant +6% Attack Speed for the rest of combat (up to 30 stacks).", atkSpd: 0.45f, passiveKey: "rapid_ramp"),
			[(7, 8)] = Item(1708, "Thrilling Sniper", "Critical strikes reduce the target's Armor by 25% for 4s.", atkSpd: 0.25f, critCh: 0.30f, atkDmg: 10, passiveKey: "crit_shred"),
			[(7, 9)] = Item(1709, "Wild Emblem", "The holder gains the Wild Origin.", atkSpd: 0.15f, unique: true, grantsSynergy: "wild"),
			[(8, 8)] = Item(1808, "Trickster's Gloves", "Combat start: gain +15% Damage and +20% Critical Chance for 8s.", critCh: 0.35f, atkSpd: 0.15f, atkDmg: 15, ap: 15, passiveKey: "trickster_surge"),
			[(8, 9)] = Item(1809, "Fatalist Emblem", "The holder gains the Fatalist Trait.", critCh: 0.20f, unique: true, grantsSynergy: "fatalist"),
			[(9, 9)] = Item(1909, "Sovereign Gear", "Grants +1 Maximum Team Size while owned or equipped.", teamSizeBonus: 1),
		};
		var items = new List<ItemData>(BasicItems);
		for (int i = 0; i < BasicItems.Length; i++)
		{
			for (int j = i; j < BasicItems.Length; j++)
			{
				int a = BasicItems[i].Id;
				int b = BasicItems[j].Id;
				var item = definitions[(a, b)];
				item.Id = 1000 + a * 100 + b;
				item.Tier = 2;
				item.IngredientA = a;
				item.IngredientB = b;
				items.Add(item);
			}
		}
		items.Add(Item(46, "Dismisser", "Remove every equipped item from a unit.", tier: 0, toolKind: ItemToolKind.Dismisser));
		items.Add(Item(47, "Deconstructor", "Break down every equipped tier 2 item into its ingredients. Consumes one charge.", tier: 0, toolKind: ItemToolKind.Deconstructor));
		items.Add(Item(48, "Reconstructor", "Reroll each equipped item into a different item of the same tier and return the results to your inventory.", tier: 0, toolKind: ItemToolKind.Reconstructor));
		return items.ToArray();
	}

	private static ItemData Item(int id, string name, string desc,
		int atkDmg = 0, int ap = 0, int armor = 0, int magicRes = 0, int health = 0,
		int manaStarting = 0, float atkSpd = 0f, float critCh = 0f, float dmgMultiplier = 0f, bool canAbilityCrit = false,
		int tier = 1, int ingredientA = 0, int ingredientB = 0, ItemToolKind toolKind = ItemToolKind.None, bool unique = false, string passiveKey = "", string activeKey = "", string grantsSynergy = "", int teamSizeBonus = 0)
	{
		return new ItemData
		{
			Id = id,
			Name = name,
			Description = desc,
			atk_dmg = atkDmg,
			ap = ap,
			armor = armor,
			magicres = magicRes,
			health = health,
			mana_starting = manaStarting,
			atk_spd = atkSpd,
			crit_ch = critCh,
			dmg_multiplier = dmgMultiplier,
			can_ability_crit = canAbilityCrit,
			Tier = tier,
			IngredientA = ingredientA,
			IngredientB = ingredientB,
			ToolKind = toolKind,
			Unique = unique,
			PassiveKey = passiveKey,
			ActiveKey = activeKey,
			GrantsSynergy = grantsSynergy,
			TeamSizeBonus = teamSizeBonus
		};
	}
	public static IReadOnlyDictionary<int, ItemData> All { get; } = ItemTable.ToDictionary(item => item.Id);
	public static IReadOnlyList<int> BasicItemIds { get; } = BasicItems.Select(item => item.Id).ToArray();
	public static IReadOnlyList<int> GetEquipmentIds(int tier) => Query(item => item.Tier == tier).Select(item => item.Id).ToArray();
	public static ItemData GetRecipe(int first, int second)
	{
		return RecipeLookup.TryGetValue((Math.Min(first, second), Math.Max(first, second)), out var recipe) ? recipe : null;
	}
	public static IEnumerable<ItemData> Query(Func<ItemData, bool> predicate) =>
		ItemTable.Where(item => item.ToolKind == ItemToolKind.None && (predicate == null || predicate(item)));
	public static bool HasUniqueEffect(ItemData item) => item != null
		&& (item.Unique || !string.IsNullOrWhiteSpace(item.PassiveKey) || !string.IsNullOrWhiteSpace(item.ActiveKey)
			|| !string.IsNullOrWhiteSpace(item.GrantsSynergy) || item.TeamSizeBonus > 0 || (item.Tier == 1 && item.Id == 9));

	public static IReadOnlyList<(string Text, string ColorHex)> GetStatLines(ItemData item)
	{
		if (item == null) return Array.Empty<(string, string)>();
		var lines = new List<(string, string)>();
		if (item.atk_dmg > 0) lines.Add(($"+{item.atk_dmg} Attack Damage", "ff7777"));
		if (item.ap > 0) lines.Add(($"+{item.ap} Ability Power", "77c4ff"));
		if (item.armor > 0) lines.Add(($"+{item.armor} Armor", "ffdd44"));
		if (item.magicres > 0) lines.Add(($"+{item.magicres} Magic Resist", "55ffff"));
		if (item.health > 0) lines.Add(($"+{item.health} Health", "33D959"));
		if (item.mana_starting > 0) lines.Add(($"+{item.mana_starting} Starting Mana", "77c4ff"));
		if (item.atk_spd > 0) lines.Add(($"+{item.atk_spd:P0} Attack Speed", "97b9d2"));
		if (item.crit_ch > 0) lines.Add(($"+{item.crit_ch:P0} Critical Chance", "ffffff"));
		if (item.dmg_multiplier > 0) lines.Add(($"+{item.dmg_multiplier:P0} Damage", "ff7777"));
		if (item.TeamSizeBonus > 0) lines.Add(($"+{item.TeamSizeBonus} Max Team Size", "ffe066"));
		if (!string.IsNullOrWhiteSpace(item.GrantsSynergy))
		{
			string label = SynergyTable.Get(item.GrantsSynergy)?.Name ?? item.GrantsSynergy;
			lines.Add(($"+1 {label}", "ffe066"));
		}
		return lines;
	}

	private static readonly Dictionary<int, Texture2D> Icons = new();

	public static void PrewarmIcons()
	{
		foreach (int id in All.Keys) GetIcon(id);
	}
	private static readonly (string Color, string Shape)[] Artwork =
	{
		("#fca466", "M19 44 34 29 31 26 45 12 54 10 52 19 38 33 35 30 21 46 27 52 22 56 8 42 12 38Z"),
		("#f49bfc", "M15 49 36 28 31 23 44 9 55 13 55 23 42 38 37 33 18 53Z M14 16 17 22 23 25 17 28 14 34 11 28 5 25 11 22Z"),
		("#89c5fc", "M32 8 53 17 50 39 42 50 32 56 22 50 14 39 11 17Z M31 16 29 34 34 34 36 18Z"),
		("#9becb9", "M30 10 40 12 48 19 52 27 47 48 55 52 54 57H10V52L17 48 12 27 16 19 24 12Z M22 23 24 34 40 34 42 23Z"),
		("#ff8488", "M32 55 10 34C-1 15 20 5 32 22 44 5 65 15 54 34Z"),
		("#69dcff", "M32 8C39 22 51 31 51 41A19 19 0 0 1 13 41C13 31 25 22 32 8Z M27 32C19 38 18 47 27 49Z"),
		("#e4cb79", "M7 14C47 11 56 39 14 56L27 35 7 14Z M17 18 37 36 22 47 44 34Z"),
		("#ffb198", "M16 36 12 25 17 21 22 28 20 17 25 14 29 26 28 12 34 12 37 26 39 15 45 17 45 30 51 24 55 28 49 45 41 53 24 54Z"),
		("#fdea91", "M52.33 23.58 L53.52 27.43 L59.39 26.18 L59.39 37.82 L53.52 36.57 L52.33 40.42 L50.45 43.98 L55.48 47.25 L47.25 55.48 L43.98 50.45 L40.42 52.33 L36.57 53.52 L37.82 59.39 L26.18 59.39 L27.43 53.52 L23.58 52.33 L20.02 50.45 L16.75 55.48 L8.52 47.25 L13.55 43.98 L11.67 40.42 L10.48 36.57 L4.61 37.82 L4.61 26.18 L10.48 27.43 L11.67 23.58 L13.55 20.02 L8.52 16.75 L16.75 8.52 L20.02 13.55 L23.58 11.67 L27.43 10.48 L26.18 4.61 L37.82 4.61 L36.57 10.48 L40.42 11.67 L43.98 13.55 L47.25 8.52 L55.48 16.75 L50.45 20.02Z M42 32 A10 10 0 1 0 22 32 A10 10 0 1 0 42 32Z"),
		("#f7d56a", "M32 7 52 17 49 42 32 57 15 42 12 17Z M22 20H42V25H22ZM22 30H42V35H22ZM22 40H42V45H22Z"),
		("#6fdbff", "M32 7 54 20 45 30 52 40 37 57 10 43 23 32 14 24Z M27 17 20 24 29 30 21 41 36 48 42 39 34 31 44 22Z"),
		("#ff79ad", "M32 7 56 32 32 57 8 32Z M29 15 29 29 17 29 17 35 29 35 29 49 35 49 35 35 47 35 47 29 35 29 35 15Z")
	};

	public static Texture2D GetIcon(int itemId)
	{
		if (Icons.TryGetValue(itemId, out var icon)) return icon;
		if (!All.TryGetValue(itemId, out var data)) return null;
		int artId = data.ToolKind != ItemToolKind.None ? 9 + (int)data.ToolKind
			: data.Tier == 2 ? data.IngredientA : itemId;
		var (color, shape) = Artwork[Math.Clamp(artId - 1, 0, Artwork.Length - 1)];
		string outline = data?.Tier == 2 ? "#f5d66f" : color;
		string secondShape = data.Tier == 2 && data.IngredientB > 0 ? Artwork[data.IngredientB - 1].Shape : "";
		string secondColor = data.Tier == 2 && data.IngredientB > 0 ? Artwork[data.IngredientB - 1].Color : "#ffffff";
		string ingredientMark = data.Tier == 2
			? $"<rect x=\"43\" y=\"40\" width=\"18\" height=\"18\" rx=\"0\" fill=\"#171a24\" stroke=\"#f5d66f\"/><path d=\"{secondShape}\" transform=\"translate(44 40) scale(0.27)\" fill=\"{secondColor}\" stroke=\"#fff2bf\" stroke-width=\"2\"/>"
			: "";
		using var image = new Image();
		image.LoadSvgFromString($"""
			<svg xmlns="http://www.w3.org/2000/svg" width="64" height="64" viewBox="0 0 64 64">
				<defs><linearGradient id="tile" x2="0" y2="1">
					<stop stop-color="#343955"/><stop offset="1" stop-color="#131725"/>
				</linearGradient></defs>
				<rect x="1" y="1" width="62" height="62" rx="0" fill="url(#tile)" stroke="{outline}" stroke-width="2"/>
				<path d="{shape}" transform="translate(0 3)" fill="#090b14" stroke="#090b14" stroke-width="4" stroke-linejoin="round"/>
				<path d="{shape}" fill="{color}" fill-rule="evenodd" stroke="#fcf5dd" stroke-width="1.5" stroke-linejoin="round"/>
				{ingredientMark}
			</svg>
			""");
		icon = ImageTexture.CreateFromImage(image);
		Icons[itemId] = icon;
		return icon;
	}
}

public class ItemData
{
	[JsonPropertyName("id")] public int Id { get; set; }
	[JsonPropertyName("name")] public string Name { get; set; } = "";
	[JsonPropertyName("desc")] public string Description { get; set; } = "";
	public int Tier { get; set; } = 1;
	public int IngredientA { get; set; }
	public int IngredientB { get; set; }
	public ItemToolKind ToolKind { get; set; }
	public bool Unique { get; set; }
	public string PassiveKey { get; set; } = "";
	public string ActiveKey { get; set; } = "";
	public string GrantsSynergy { get; set; } = "";
	public int TeamSizeBonus { get; set; } = 0;
	public int atk_dmg { get; set; } = 0;
	public int ap { get; set; } = 0;
	public int armor { get; set; } = 0;
	public int magicres { get; set; } = 0;
	public int health { get; set; } = 0;
	public int mana_starting { get; set; } = 0;
	public float atk_spd { get; set; } = 0f;
	public float crit_ch { get; set; } = 0f;
	public float dmg_multiplier { get; set; } = 0f;
	public bool can_ability_crit { get; set; } = false;
}

public enum ItemToolKind { None, Dismisser, Deconstructor, Reconstructor }
