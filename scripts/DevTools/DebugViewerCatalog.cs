using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using Godot;
using MoeChess.Common;

namespace MoeChess.DevTools;

public enum ViewerEntryKind { VfxScene, VfxProcedural, UnitScene, AvatarScene }

public sealed record ViewerEntry(string Name, string Category, string ResourcePath,
    ViewerEntryKind Kind, Func<Node3D> ProceduralFactory = null);

public static class DebugViewerCatalog
{
    private const string EffectAssets = "res://assets/effects/";
    private const string DebugScenes = "res://scenes/debug/";

    public static List<ViewerEntry> BuildVfxCatalog()
    {
        var entries = new List<ViewerEntry>();
        ScanScenes("res://scenes/effects/", path =>
            entries.Add(new(FormatDisplayName(path), "scenes/effects", path, ViewerEntryKind.VfxScene)));
        ScanScenes(EffectAssets, path =>
        {
            string relative = path[EffectAssets.Length..];
            int separator = relative.IndexOf('/');
            string category = separator < 0 ? "assets/effects" : relative[..separator];
            entries.Add(new(FormatDisplayName(path), category, path, ViewerEntryKind.VfxScene));
        });

        void Add(string name, Func<Node3D> factory) =>
            entries.Add(new(name, "procedural", $"procedural://{name}", ViewerEntryKind.VfxProcedural, factory));

        Add("BeamEffect3D (Procedural)", () => new BeamEffect3D { Variant = "beam", NoDuration = true, AutoFreeOnEnd = false });
        Add("ProjectileEffect (Procedural)", () => new ProjectileEffect { ProjectileSpeed = 8f, AutoFreeOnEnd = false });
        Add("ImpactEffect (Slash)", () => new ImpactEffect { ImpactType = "slash", NoDuration = true, AutoFreeOnEnd = false });
        Add("StarExplodeEffect", () => new StarExplodeEffect { Duration = 1.5f, AutoFreeOnEnd = false });
        Add("StarGlowEffect", () => new StarGlowEffect { NoDuration = true, AutoFreeOnEnd = false });
        Add("StarTrailEffect", () => new StarTrailEffect { NoDuration = true, AutoFreeOnEnd = false });

        return entries.DistinctBy(entry => entry.ResourcePath, StringComparer.OrdinalIgnoreCase)
            .OrderBy(entry => entry.Category, StringComparer.OrdinalIgnoreCase)
            .ThenBy(entry => entry.Name, StringComparer.OrdinalIgnoreCase).ToList();
    }

    public static List<ViewerEntry> BuildUnitCatalog()
    {
        var entries = new List<ViewerEntry>();
        GameDatabase.Initialize();
        foreach (var unit in UnitRegistry.GetAll())
        {
            if (string.IsNullOrWhiteSpace(unit.ScenePath) || !ResourceCache.Exists(unit.ScenePath))
                continue;
            string category = unit.Id == ItemAnvilDefinition.DefinitionId || unit.Cost <= 0 ? "Utility" : "Units";
            entries.Add(new(unit.Name, category, unit.ScenePath, ViewerEntryKind.UnitScene));
        }

        ScanScenes("res://scenes/units/", path =>
        {
            string name = Path.GetFileName(path);
            string category = name.Contains("dummy", StringComparison.OrdinalIgnoreCase)
                || name.Contains("anvil", StringComparison.OrdinalIgnoreCase) ? "Utility" : "Units";
            entries.Add(new(FormatDisplayName(path), category, path, ViewerEntryKind.UnitScene));
        });
        ScanScenes("res://assets/characters/", path =>
        {
            bool avatar = IsAvatar(path);
            entries.Add(new(FormatDisplayName(path), avatar ? "Avatars" : "Units", path,
                avatar ? ViewerEntryKind.AvatarScene : ViewerEntryKind.UnitScene));
        });
        ScanScenes("res://scenes/", path =>
        {
            if (!path.StartsWith(DebugScenes, StringComparison.OrdinalIgnoreCase) && IsAvatar(path))
                entries.Add(new(FormatDisplayName(path), "Avatars", path, ViewerEntryKind.AvatarScene));
        });

        return entries.DistinctBy(entry => entry.ResourcePath, StringComparer.OrdinalIgnoreCase)
            .OrderBy(entry => entry.Category switch { "Units" => 0, "Avatars" => 1, _ => 2 })
            .ThenBy(entry => entry.Name, StringComparer.OrdinalIgnoreCase).ToList();
    }

    public static string FormatDisplayName(string path)
    {
        string name = Path.GetFileNameWithoutExtension(path);
        if (IsAvatar(path))
            name = name[7..];
        else if (name.StartsWith("unit_", StringComparison.OrdinalIgnoreCase))
            name = name[5..];
        return CultureInfo.InvariantCulture.TextInfo.ToTitleCase(name.Replace('_', ' ').ToLowerInvariant());
    }

    private static bool IsAvatar(string path) =>
        Path.GetFileName(path).StartsWith("player_", StringComparison.OrdinalIgnoreCase);

    private static void ScanScenes(string root, Action<string> add) =>
        DynamicAssetCatalog.ScanDirectory(root, path =>
        {
            if (path.EndsWith(".tscn", StringComparison.OrdinalIgnoreCase))
                add(path);
        });
}
