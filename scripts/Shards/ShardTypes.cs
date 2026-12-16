using System;
using System.Collections.Generic;
using System.Text.Json.Serialization;

namespace MoeChess.Shards;

public enum ShardTier { Crystal = 0, Meteorite = 1, Ethereal = 2, Divine = 3 }

public sealed class ShardDefinition
{
    public string Id { get; init; } = "";
    public string FamilyId { get; init; } = "";
    public string Name { get; init; } = "";
    public ShardTier Tier { get; init; }
    public string Description { get; init; } = "";
    public string IconSvgPath { get; init; } = "";
    public string IconAccentHex { get; init; } = "#ffffff";
    public Func<ShardEffect> CreateEffect { get; init; }
}

public sealed class ShardInstance
{
    public string ShardId { get; set; } = "";
    public Dictionary<string, float> TrackedStats { get; set; } = new(StringComparer.OrdinalIgnoreCase);
    [JsonIgnore] public ShardDefinition Definition => ShardCatalog.Get(ShardId);
    [JsonIgnore] private ShardEffect _effect;
    [JsonIgnore] public ShardEffect Effect => _effect ??= Definition?.CreateEffect?.Invoke();
    public float GetStat(string key) => !string.IsNullOrEmpty(key) && TrackedStats.TryGetValue(key, out float v) ? v : 0f;
    public float AddStat(string key, float delta) => TrackedStats[key] = GetStat(key) + delta;
    public string FormatTrackedStats() => Effect?.FormatTrackedStats(this) ?? "";
}

public sealed class ShardSyncData
{
    public string ShardId { get; set; } = "";
    public Dictionary<string, float> TrackedStats { get; set; } = new(StringComparer.OrdinalIgnoreCase);
    public static ShardSyncData FromInstance(ShardInstance inst) => new()
    {
        ShardId = inst.ShardId, TrackedStats = new(inst.TrackedStats, StringComparer.OrdinalIgnoreCase)
    };
    public ShardInstance ToInstance() => new()
    {
        ShardId = ShardId, TrackedStats = new(TrackedStats, StringComparer.OrdinalIgnoreCase)
    };
}

public sealed class ShardOffer
{
    public ShardTier Tier { get; set; }
    public int Owner { get; set; }
    public string Token { get; set; } = "";
    public int Stage { get; set; }
    public int Round { get; set; }
    public string[] Choices { get; set; } = Array.Empty<string>();
    public int[] RerollsRemaining { get; set; } = Array.Empty<int>();
    public double TotalSeconds { get; set; }
    public double RemainingSeconds { get; set; }
    internal ulong Deadline { get; set; }
}
