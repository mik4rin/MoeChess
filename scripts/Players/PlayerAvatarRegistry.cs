using System;
using System.Collections.Generic;
using Godot;

public class PlayerAnimations
{
	public string Stand { get; set; } = "Stand";
	public string Walk { get; set; } = "Walk";
	public string WalkStop { get; set; } = "";
	public string UnitHold { get; set; } = "1";
	public string UnitDrop { get; set; } = "2";
	public string Win { get; set; } = "";
}

public class PlayerAvatarDefinition
{
	public string Name { get; set; } = "";
	public string ScenePath { get; set; } = "";
	public float ModelScale { get; set; } = 1.0f;
	public float CollisionRadius { get; set; } = 0.4f;
	public float CollisionHeight { get; set; } = 1.6f;
	public PlayerAnimations Animations { get; set; } = new();
}

public static class PlayerAvatarRegistry
{
	private static readonly Dictionary<string, PlayerAvatarDefinition> _avatars = new(StringComparer.OrdinalIgnoreCase)
	{
		["Kotori"] = new PlayerAvatarDefinition
		{
			Name = "Kotori",
			ScenePath = "res://scenes/player_kotori.tscn",
			ModelScale = 0.015f,
			Animations = new PlayerAnimations
			{
				Stand = "Stand - 1",
				Walk = "walk",
				WalkStop = "",
				UnitHold = "Stand",
				UnitDrop = "attack 2",
				Win = "Stand 2"
			}
		},
		["Ahri"] = new PlayerAvatarDefinition
		{
			Name = "Ahri",
			ScenePath = "res://scenes/player_ahri.tscn",
			ModelScale = 1.6f,
			Animations = new PlayerAnimations
			{
				Stand = "Stand",
				Walk = "Walk",
				WalkStop = "walk_stop",
				UnitHold = "unit_hold",
				UnitDrop = "unit_drop",
				Win = "attack"
			}
		},
		["Gwen"] = new PlayerAvatarDefinition
		{
			Name = "Gwen",
			ScenePath = "res://scenes/player_gwen.tscn",
			ModelScale = 1.6f,
			Animations = new PlayerAnimations
			{
				Stand = "stand 2",
				Walk = "",
				WalkStop = "",
				UnitHold = "",
				UnitDrop = "spell",
				Win = "stand"
			}
		},
		["Paimon"] = new PlayerAvatarDefinition
		{
			Name = "Paimon",
			ScenePath = "res://scenes/player_paimon.tscn",
			ModelScale = 0.8f,
			Animations = new PlayerAnimations
			{
				Stand = "Stand",
				Walk = "Walk",
				WalkStop = "",
				UnitHold = "",
				UnitDrop = "Birth",
				Win = "Spell Throw"
			}
		},
		["Odette"] = new PlayerAvatarDefinition
		{
			Name = "Odette",
			ScenePath = "res://assets/characters/player_odette/player_odette.tscn",
			ModelScale = 0.016f,
			Animations = new PlayerAnimations
			{
				Stand = "Stand",
				Walk = "Walk",
				WalkStop = "",
				UnitHold = "",
				UnitDrop = "Spell 17",
				Win = "Spell 6"
			}
		}
	};

	public static IEnumerable<PlayerAvatarDefinition> GetAll() => _avatars.Values;

	public static void Register(PlayerAvatarDefinition def)
	{
		if (def != null && !string.IsNullOrEmpty(def.Name))
		{
			_avatars[def.Name] = def;
		}
	}

	public static PlayerAvatarDefinition Get(string name) =>
		!string.IsNullOrEmpty(name) && _avatars.TryGetValue(name, out var def) ? def : null;

	public static PlayerAvatarDefinition GetByScene(string scenePath)
	{
		if (string.IsNullOrEmpty(scenePath)) return null;
		if (scenePath.EndsWith("player.tscn", StringComparison.OrdinalIgnoreCase))
			return _avatars["Ahri"];

		foreach (var def in _avatars.Values)
		{
			if (string.Equals(def.ScenePath, scenePath, StringComparison.OrdinalIgnoreCase))
				return def;
		}
		// Fallback match by substring (e.g. "kotori", "ahri", "gwen", "paimon")
		string lower = scenePath.ToLowerInvariant();
		foreach (var kvp in _avatars)
		{
			if (lower.Contains(kvp.Key.ToLowerInvariant()))
				return kvp.Value;
		}
		return null;
	}

	public static void ApplyToAvatar(Node3D avatarNode, PlayerAvatarDefinition def)
	{
		if (avatarNode == null || def == null) return;
		avatarNode.Set("model_scale", def.ModelScale);
		avatarNode.Set("anim_idle", def.Animations.Stand);
		avatarNode.Set("anim_walk", def.Animations.Walk);
		avatarNode.Set("anim_walk_stop", def.Animations.WalkStop);
		avatarNode.Set("anim_unit_hold", def.Animations.UnitHold);
		avatarNode.Set("anim_unit_drop", def.Animations.UnitDrop);
		avatarNode.Set("anim_win", def.Animations.Win);
		if (avatarNode.HasMethod("_setup_animation"))
		{
			avatarNode.Call("_setup_animation");
		}
		MaterialQualityManager.ApplyToNode(avatarNode, MaterialQualityManager.GetCurrentQuality(), isCharacter: true);
	}
}
