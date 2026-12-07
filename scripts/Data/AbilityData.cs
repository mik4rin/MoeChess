using System;
using System.Text.Json;
using System.Text.Json.Serialization;
using Godot;

public class Vector3JsonConverter : JsonConverter<Vector3>
{
	public override Vector3 Read(ref Utf8JsonReader reader, Type typeToConvert, JsonSerializerOptions options)
	{
		if (reader.TokenType == JsonTokenType.Number)
		{
			float val = (float)reader.GetDouble();
			return new Vector3(val, val, val);
		}
		if (reader.TokenType == JsonTokenType.StartArray)
		{
			float x = 1f, y = 1f, z = 1f;
			int idx = 0;
			while (reader.Read() && reader.TokenType != JsonTokenType.EndArray)
			{
				if (reader.TokenType == JsonTokenType.Number)
				{
					float val = (float)reader.GetDouble();
					if (idx == 0) { x = val; y = val; z = val; }
					else if (idx == 1) { y = val; }
					else if (idx == 2) { z = val; }
					idx++;
				}
			}
			return new Vector3(x, y, z);
		}
		if (reader.TokenType == JsonTokenType.StartObject)
		{
			float x = 1f, y = 1f, z = 1f;
			while (reader.Read() && reader.TokenType != JsonTokenType.EndObject)
			{
				if (reader.TokenType == JsonTokenType.PropertyName)
				{
					string prop = reader.GetString()?.ToLowerInvariant();
					reader.Read();
					float val = (float)reader.GetDouble();
					if (prop == "x") x = val;
					else if (prop == "y") y = val;
					else if (prop == "z") z = val;
				}
			}
			return new Vector3(x, y, z);
		}
		return Vector3.One;
	}

	public override void Write(Utf8JsonWriter writer, Vector3 value, JsonSerializerOptions options)
	{
		writer.WriteStartArray();
		writer.WriteNumberValue(value.X);
		writer.WriteNumberValue(value.Y);
		writer.WriteNumberValue(value.Z);
		writer.WriteEndArray();
	}
}

public class AbilityData
{
	[JsonPropertyName("id")] public int Id { get; set; }
	[JsonPropertyName("icon")] public string Icon { get; set; } = "";
	[JsonPropertyName("impact_delay")] public float ImpactDelay { get; set; } = 0.25f;
	[JsonPropertyName("mana_cost")] public int ManaCost { get; set; } = 0;
	[JsonPropertyName("projectile_speed")] public float ProjectileSpeed { get; set; } = 18.0f;

	// Runtime properties populated and overridden by UnitAbilities.cs
	[JsonIgnore] public string Name { get; set; } = "";
	[JsonIgnore] public string Description { get; set; } = "";
	[JsonIgnore] public string RawDescription { get; set; } = "";
	[JsonIgnore] public string TargetType { get; set; } = "targeted_unit";
	[JsonIgnore] public bool CanCrit { get; set; } = false;
	[JsonIgnore] public float Range { get; set; } = 3.0f;
	[JsonIgnore] public float CastTime { get; set; } = 0.5f;
	[JsonIgnore] public int BaseDamage { get; set; } = 0;
	[JsonIgnore] public int TargetLimit { get; set; } = 1;
	[JsonIgnore] public bool IsDamagingAbility { get; set; } = true;
	[JsonIgnore] public bool IsChanneling { get; set; } = false;
	[JsonIgnore] public bool DealsPeriodicDamage { get; set; } = false;
	[JsonIgnore] public float TickInterval { get; set; } = 0.25f;
	[JsonIgnore] public float DamagePerSecond { get; set; } = 0f;
	[JsonIgnore] public int TicksPerSecond { get; set; } = 0;

	[JsonPropertyName("is_channeling")] public bool JsonIsChanneling { set => IsChanneling = value; }
	[JsonPropertyName("deals_periodic_damage")] public bool JsonDealsPeriodicDamage { set => DealsPeriodicDamage = value; }
	[JsonPropertyName("tick_interval")] public float? JsonTickInterval { set { if (value.HasValue) TickInterval = value.Value; } }
	[JsonPropertyName("damage_per_second")] public float? JsonDamagePerSecond { set { if (value.HasValue) DamagePerSecond = value.Value; } }
	[JsonPropertyName("ticks_per_second")] public int? JsonTicksPerSecond { set { if (value.HasValue) TicksPerSecond = value.Value; } }

	[JsonIgnore]
	public bool IsPeriodicOrChanneling =>
		IsChanneling || DealsPeriodicDamage || DamagePerSecond > 0f || TicksPerSecond > 0;

	[JsonIgnore]
	public bool DealsOncePerCast => !IsPeriodicOrChanneling;

	[JsonIgnore]
	public bool IsTargetedAbility =>
		!string.Equals(TargetType, "non_targeted", StringComparison.OrdinalIgnoreCase) &&
		!string.Equals(TargetType, "self", StringComparison.OrdinalIgnoreCase);

	// Backwards compatibility in case older JSON contains these properties
	[JsonPropertyName("name")] public string JsonName { set { if (!string.IsNullOrEmpty(value) && string.IsNullOrEmpty(Name)) Name = value; } }
	[JsonPropertyName("desc")] public string JsonDescription { set { if (!string.IsNullOrEmpty(value) && string.IsNullOrEmpty(Description)) Description = value; } }
	[JsonPropertyName("target_type")] public string JsonTargetType { set { if (!string.IsNullOrEmpty(value)) TargetType = value; } }
	[JsonPropertyName("ability_type")] public string JsonAbilityType { set { if (!string.IsNullOrEmpty(value)) TargetType = value; } }
	[JsonPropertyName("can_crit")] public bool JsonCanCrit { set => CanCrit = value; }
	[JsonPropertyName("range")] public float? JsonRange { set { if (value.HasValue) Range = value.Value; } }
	[JsonPropertyName("cast_time")] public float? JsonCastTime { set { if (value.HasValue) CastTime = value.Value; } }



	// Impact trigger: "delay", "start", "finish", or "projectile_hit"
	[JsonPropertyName("impact_trigger")] public string ImpactTrigger { get; set; } = "delay";



	[JsonIgnore]
	public DamageType DamageType { get; set; } = DamageType.Magical;

	[JsonIgnore]
	public string DamageTypeString
	{
		get => DamageType switch
		{
			DamageType.Physical => "physical",
			DamageType.TrueDamage => "true",
			DamageType.None => "none",
			_ => "magical"
		};
		set
		{
			string dt = value?.ToLowerInvariant() ?? "";
			if (dt.Contains("none")) DamageType = DamageType.None;
			else if (dt.Contains("phys")) DamageType = DamageType.Physical;
			else if (dt.Contains("true")) DamageType = DamageType.TrueDamage;
			else DamageType = DamageType.Magical;
		}
	}

	public AbilityData Clone() => (AbilityData)MemberwiseClone();
}
