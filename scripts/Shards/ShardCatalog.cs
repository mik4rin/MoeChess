using System;
using System.Collections.Generic;
using System.Linq;
using Godot;

namespace MoeChess.Shards;

public static class ShardCatalog
{
    private static readonly ShardDefinition[] Table = CreateTable();

    private static ShardDefinition[] CreateTable()
    {
        var definitions = new List<ShardDefinition>(24);
        AddFamily("aegis", "Aegis", "M32 13 L46 19 L44 36 L32 49 L20 36 L18 19 Z M32 19 L25 29 L32 40 L39 29 Z",
            ("Combat start: your units gain a 140 Health shield for 8s and +10 Armor and Magic Resist for the rest of combat.", () => new CrystallineAegisEffect(140f, 10f)),
            ("Combat start: your units gain a 220 Health shield for 8s and +16 Armor and Magic Resist for the rest of combat.", () => new CrystallineAegisEffect(220f, 16f)),
            ("Combat start: your units gain a 320 Health shield for 8s and +24 Armor and Magic Resist for the rest of combat.", () => new CrystallineAegisEffect(320f, 24f)),
            ("Combat start: your units gain a 460 Health shield for 8s and +35 Armor and Magic Resist for the rest of combat.", () => new CrystallineAegisEffect(460f, 35f)));
        AddFamily("windfall", "Windfall", "M23 19 L41 19 L48 30 L32 46 L16 30 Z M23 19 L26 30 L32 46 L38 30 L41 19 M16 30 L48 30",
            ("Immediately gain 6 Gold and +1 Gold at the start of every planning round.", () => new CrystalWindfallEffect(6, 1)),
            ("Immediately gain 10 Gold and +2 Gold at the start of every planning round.", () => new CrystalWindfallEffect(10, 2)),
            ("Immediately gain 15 Gold and +3 Gold at the start of every planning round.", () => new CrystalWindfallEffect(15, 3)),
            ("Immediately gain 22 Gold and +5 Gold at the start of every planning round.", () => new CrystalWindfallEffect(22, 5)));
        AddFamily("surge", "Surge", "M47 14 L40 33 L45 31 L35 46 L23 48 L16 40 L18 29 L33 19 L30 27 Z M24 31 L20 38 L26 44 L33 39 L32 32 Z",
            ("Every 4s in combat, your living units gain +4 Attack Damage and Ability Power and +4% Attack Speed.", () => new MeteoriteSurgeEffect(4f, 0.04f)),
            ("Every 4s in combat, your living units gain +7 Attack Damage and Ability Power and +7% Attack Speed.", () => new MeteoriteSurgeEffect(7f, 0.07f)),
            ("Every 4s in combat, your living units gain +11 Attack Damage and Ability Power and +10% Attack Speed.", () => new MeteoriteSurgeEffect(11f, 0.1f)),
            ("Every 4s in combat, your living units gain +16 Attack Damage and Ability Power and +14% Attack Speed.", () => new MeteoriteSurgeEffect(16f, 0.14f)));
        AddFamily("forge", "Forge", "M15 31 L48 31 L41 38 L35 38 L35 43 L43 47 L21 47 L29 43 L29 38 L22 38 Z M25 16 L34 14 L43 23 L36 30 L31 25 L22 34 L18 30 L28 21 Z",
            ("Immediately gain 1 random Tier-1 Item and 4 XP. Your units heal 10% max Health on kill.", () => new MeteoriteForgeEffect(1, 4, 0.1f)),
            ("Immediately gain 1 random Tier-1 Item and 8 XP. Your units heal 16% max Health on kill.", () => new MeteoriteForgeEffect(1, 8, 0.16f)),
            ("Immediately gain 2 random Tier-1 Items and 12 XP. Your units heal 22% max Health on kill.", () => new MeteoriteForgeEffect(2, 12, 0.22f)),
            ("Immediately gain 2 random Tier-1 Items and 18 XP. Your units heal 30% max Health on kill.", () => new MeteoriteForgeEffect(2, 18, 0.3f)));
        AddFamily("conduit", "Conduit", "M32 12 L37 26 L51 32 L37 38 L32 52 L27 38 L13 32 L27 26 Z M32 24 L24 32 L32 40 L40 32 Z",
            ("On ability cast, your units restore 10 Mana and deal 30 bonus magic damage to their target.", () => new EtherealConduitEffect(10, 30)),
            ("On ability cast, your units restore 15 Mana and deal 50 bonus magic damage to their target.", () => new EtherealConduitEffect(15, 50)),
            ("On ability cast, your units restore 20 Mana and deal 75 bonus magic damage to their target.", () => new EtherealConduitEffect(20, 75)),
            ("On ability cast, your units restore 28 Mana and deal 110 bonus magic damage to their target.", () => new EtherealConduitEffect(28, 110)));
        AddFamily("ascension", "Ascension", "M20 24 L26 29 L32 16 L38 29 L44 24 L41 40 L23 40 Z M23 44 L41 44 L41 48 L23 48 Z M18 29 L9 22 L13 37 L21 40 Z M46 29 L55 22 L51 37 L43 40 Z",
            ("After 10s of combat, surviving units heal 15% max Health and gain +15% Damage and +15% Attack Speed.", () => new DivineAscensionEffect(0.15f, 0.15f, 0.15f)),
            ("After 10s of combat, surviving units heal 20% max Health and gain +24% Damage and +20% Attack Speed.", () => new DivineAscensionEffect(0.2f, 0.24f, 0.2f)),
            ("After 10s of combat, surviving units heal 28% max Health and gain +35% Damage and +28% Attack Speed.", () => new DivineAscensionEffect(0.28f, 0.35f, 0.28f)),
            ("After 10s of combat, surviving units heal 35% max Health and gain +48% Damage and +36% Attack Speed.", () => new DivineAscensionEffect(0.35f, 0.48f, 0.36f)));
        return definitions.ToArray();

        void AddFamily(string family, string name, string iconPath, params (string Description, Func<ShardEffect> Effect)[] tiers)
        {
            for (int i = 0; i < tiers.Length; i++)
            {
                var tier = (ShardTier)i;
                definitions.Add(new ShardDefinition
                {
                    Id = $"{tier.ToString().ToLowerInvariant()}_{family}", FamilyId = family,
                    Name = $"{tier} {name}", Tier = tier, Description = tiers[i].Description,
                    IconSvgPath = iconPath, IconAccentHex = GetTierHex(tier), CreateEffect = tiers[i].Effect
                });
            }
        }
    }
    public static IReadOnlyList<ShardDefinition> Ordered => Table;
    public static IReadOnlyDictionary<string, ShardDefinition> All { get; } = Table.ToDictionary(d => d.Id, StringComparer.OrdinalIgnoreCase);
    public static IReadOnlyDictionary<ShardTier, IReadOnlyList<ShardDefinition>> ByTier { get; } = Table.GroupBy(d => d.Tier).ToDictionary(g => g.Key, g => (IReadOnlyList<ShardDefinition>)g.ToArray());
    private static readonly Dictionary<string, Texture2D> Icons = new(StringComparer.OrdinalIgnoreCase);
    public static ShardDefinition Get(string id) => id != null && All.TryGetValue(id, out var def) ? def : null;
    public static string GetTierDisplayName(ShardTier tier) => tier switch
    {
        ShardTier.Crystal => "Crystal Shard", ShardTier.Meteorite => "Meteorite Shard",
        ShardTier.Ethereal => "Ethereal Shard", ShardTier.Divine => "Divine Shard", _ => ""
    };
    public static string GetTierHex(ShardTier tier) => tier switch
    {
        ShardTier.Crystal => "#7fd8ff", ShardTier.Meteorite => "#e8a44c",
        ShardTier.Ethereal => "#c58bff", ShardTier.Divine => "#ffe066", _ => "#ffffff"
    };
    public static Color GetTierColor(ShardTier tier) => Color.FromHtml(GetTierHex(tier));
    public static Texture2D GetIcon(string shardId)
    {
        var def = Get(shardId);
        if (def == null) return null;
        if (Icons.TryGetValue(shardId, out var icon)) return icon;
        string tier = GetTierHex(def.Tier);
        using var image = new Image();
        image.LoadSvgFromString($"""
            <svg xmlns="http://www.w3.org/2000/svg" width="64" height="64" viewBox="0 0 64 64">
            <defs><linearGradient id="bg" x2="0" y2="1"><stop stop-color="#283144"/><stop offset="1" stop-color="#090c16"/></linearGradient></defs>
            <path d="M32 4 L61 33 L32 62 L3 33 Z" fill="#000000" opacity="0.7"/>
            <path d="M32 2 L61 31 L32 60 L3 31 Z" fill="url(#bg)" stroke="{tier}" stroke-width="2"/>
            <path d="M32 7 L56 31 L32 55 L8 31 Z" fill="none" stroke="{tier}" opacity="0.25"/>
            <path d="{def.IconSvgPath}" transform="translate(0 2)" fill="#000000" stroke="#000000" stroke-width="3" opacity="0.65"/>
            <path d="{def.IconSvgPath}" fill="{def.IconAccentHex}" stroke="#f4f8ff" stroke-width="1.2" stroke-linejoin="round"/>
            </svg>
            """);
        icon = ImageTexture.CreateFromImage(image);
        Icons[shardId] = icon;
        return icon;
    }
    private static Texture2D _alignmentIcon;
    public static Texture2D GetAlignmentIcon()
    {
        if (_alignmentIcon != null) return _alignmentIcon;
        using var image = new Image();
        image.LoadSvgFromString("""
            <svg xmlns="http://www.w3.org/2000/svg" width="64" height="64" viewBox="0 0 64 64">
            <defs><linearGradient id="bg" x2="0" y2="1"><stop stop-color="#252439"/><stop offset="1" stop-color="#090c16"/></linearGradient></defs>
            <rect x="1" y="1" width="62" height="62" fill="url(#bg)" stroke="#675a3c"/>
            <path d="M32 8 L55 32 L32 56 L9 32 Z M18 18 L46 46 M46 18 L18 46" fill="none" stroke="#87774e"/>
            <path d="M32 16 L36 28 L48 32 L36 36 L32 48 L28 36 L16 32 L28 28 Z" fill="#a08c59" stroke="#c2ad79"/>
            <path d="M32 25 L39 32 L32 39 L25 32 Z" fill="#60547c"/>
            <g fill="#b3a073"><circle cx="18" cy="18" r="2"/><circle cx="46" cy="18" r="2"/><circle cx="18" cy="46" r="2"/><circle cx="46" cy="46" r="2"/></g>
            </svg>
            """);
        return _alignmentIcon = ImageTexture.CreateFromImage(image);
    }
    public static void PrewarmIcons() { foreach (var def in Table) GetIcon(def.Id); }
}
