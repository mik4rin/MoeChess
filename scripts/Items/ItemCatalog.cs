using System.Collections.Generic;
using System.Linq;
using System.Text.Json.Serialization;
using Godot;

public static class ItemCatalog
{
	private static readonly ItemData[] ItemTable =
	{
		Item(1, "B.F. Sword", "+15 Attack Damage", atkDmg: 15),
		Item(2, "Needlessly Large Rod", "+15 Ability Power", ap: 15),
		Item(3, "Chain Vest", "+20 Armor", armor: 20),
		Item(4, "Negatron Cloak", "+20 Magic Resistance", magicRes: 20),
		Item(5, "Giant's Belt", "+150 Health", health: 150),
		Item(6, "Tear of the Goddess", "+15 Starting Mana", manaStarting: 15),
		Item(7, "Recurve Bow", "+15% Attack Speed", atkSpd: 0.15f),
		Item(8, "Sparring Gloves", "+20% Critical Chance", critCh: 0.2f),
		Item(9, "Infinity Edge", "+35 Attack Damage, +35% crit chance, +10% damage. Abilities can crit.", atkDmg: 35, critCh: 0.35f, dmgMultiplier: 0.1f, canAbilityCrit: true),
	};

	private static ItemData Item(int id, string name, string desc,
		int atkDmg = 0, int ap = 0, int armor = 0, int magicRes = 0, int health = 0,
		int manaStarting = 0, float atkSpd = 0f, float critCh = 0f, float dmgMultiplier = 0f, bool canAbilityCrit = false)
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
			can_ability_crit = canAbilityCrit
		};
	}
	public static IReadOnlyDictionary<int, ItemData> All { get; } = ItemTable.ToDictionary(item => item.Id);
	public static IReadOnlyList<int> BasicItemIds { get; } = ItemTable.Where(item => item.Id < 9).Select(item => item.Id).ToArray();

	private static readonly Dictionary<int, Texture2D> Icons = new();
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
		("#fdea91", "M20 43 46 10 53 9 52 16 34 44 38 49 34 52 26 47 17 56 11 50 20 41 14 36 18 32Z M11 11 14 17 20 20 14 23 11 29 8 23 2 20 8 17Z")
	};

	public static Texture2D GetIcon(int itemId)
	{
		if (Icons.TryGetValue(itemId, out var icon)) return icon;
		if (itemId < 1 || itemId > Artwork.Length) return null;
		var (color, shape) = Artwork[itemId - 1];
		using var image = new Image();
		image.LoadSvgFromString($"""
			<svg xmlns="http://www.w3.org/2000/svg" width="64" height="64" viewBox="0 0 64 64">
				<defs><linearGradient id="tile" x2="0" y2="1">
					<stop stop-color="#343955"/><stop offset="1" stop-color="#131725"/>
				</linearGradient></defs>
				<rect x="1" y="1" width="62" height="62" rx="9" fill="url(#tile)" stroke="{color}" stroke-width="2"/>
				<path d="{shape}" transform="translate(0 3)" fill="#090b14" stroke="#090b14" stroke-width="4" stroke-linejoin="round"/>
				<path d="{shape}" fill="{color}" fill-rule="evenodd" stroke="#fcf5dd" stroke-width="1.5" stroke-linejoin="round"/>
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
