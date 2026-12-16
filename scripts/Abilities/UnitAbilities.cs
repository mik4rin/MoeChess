using System;
using System.Collections.Generic;
using Godot;

public class UnitAbilityDefinition
{
	public int Id { get; set; }
	public string Name { get; set; } = "";
	public string Description { get; set; } = "";
	public string Icon { get; set; } = "";
	public float Range { get; set; } = 3.0f;
	public float CastTime { get; set; } = 0.5f;
	public bool RequiresTarget { get; set; } = true;
	public bool IsChanneling { get; set; } = false;

	public virtual string FormatDescription(string template = null, UnitBase unit = null) => string.IsNullOrEmpty(template) ? (Description ?? "") : template;
}

public static class UnitAbilities
{
	private static readonly Dictionary<int, UnitAbilityDefinition> _definitions = new();

	static UnitAbilities()
	{
		RegisterAbilities();
	}

	private static void RegisterAbilities()
	{
		AutoDiscoverAbilities();
	}

	public static void AutoDiscoverAbilities()
	{
		try
		{
			var baseType = typeof(UnitAbilityDefinition);
			var types = typeof(UnitAbilities).Assembly.GetTypes();
			foreach (var t in types)
			{
				if (t != baseType && baseType.IsAssignableFrom(t) && !t.IsAbstract && t.GetConstructor(Type.EmptyTypes) != null)
				{
					if (Activator.CreateInstance(t) is UnitAbilityDefinition def && def.Id > 0)
					{
						if (!_definitions.ContainsKey(def.Id))
						{
							Register(def);
						}
					}
				}
			}
		}
		catch (Exception ex)
		{
			GD.PrintErr($"[UnitAbilities] Auto-discovery note: {ex.Message}");
		}
	}

	public static void Register(UnitAbilityDefinition def)
	{
		_definitions[def.Id] = def;
	}

	public static bool TryGetDefinition(int id, out UnitAbilityDefinition def)
	{
		return _definitions.TryGetValue(id, out def);
	}

	public static UnitAbilityDefinition GetDefinition(int id)
	{
		return _definitions.TryGetValue(id, out var def) ? def : null;
	}

	public static void ApplyUnitAbilityDefinitions(Dictionary<int, AbilityData> abilities)
	{
		foreach (var (id, def) in _definitions)
		{
			if (!abilities.TryGetValue(id, out var data))
			{
				data = new AbilityData { Id = id };
				abilities[id] = data;
			}
			data.Name = def.Name;
			data.RequiresTarget = def.RequiresTarget;
			data.Range = def.Range;
			data.CastTime = def.CastTime;
			data.IsChanneling = def.IsChanneling;
			data.RawDescription = !string.IsNullOrEmpty(def.Description) ? def.Description : data.Description;
			data.Description = def.FormatDescription(data.RawDescription);
			if (!string.IsNullOrEmpty(def.Icon)) data.Icon = def.Icon;
		}
	}

	public static string FormatDescription(int abilityId, string template = null, UnitBase unit = null)
	{
		if (_definitions.TryGetValue(abilityId, out var def))
		{
			if (string.IsNullOrEmpty(template))
				template = def.Description;
			return def.FormatDescription(template, unit);
		}
		return template ?? "";
	}
}
