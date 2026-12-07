using System;
using Godot;

public enum SfxRoute
{
	Auto,
	Unit,
	Hex,
	World,
	Impact,
	Aura,
	Orbital
}

public sealed record SfxOptions
{
	public string Sfx { get; init; } = "";
	public SfxRoute Route { get; init; } = SfxRoute.Auto;

	public Node3D Source { get; init; }
	public Node3D Target { get; init; }
	public Node Parent { get; init; }

	public Variant? Hex { get; init; }
	public bool? IsEnemyField { get; init; }

	public Vector3? Position { get; init; }
	public Vector3? StartPosition { get; init; }
	public Vector3? TargetPosition { get; init; }
	public Vector3? Scale { get; init; }
	public Vector3? SfxRotation { get; init; }
	public Vector3? FacingDirection { get; init; }
	public Vector3? Offset { get; init; }
	public SfxSpawnOffset? SpawnOffset { get; init; }
	public Vector3? TrailSfxScale { get; init; }

	public Color? Color { get; init; }
	public Color? TrailSfxColor { get; init; }
	public Color? RayColor { get; init; }

	public float? Duration { get; init; }
	public float? AnimationSpeed { get; init; }
	public float? ProjectileSpeed { get; init; }
	public float? ArcHeight { get; init; }
	public float? TransitionDuration { get; init; }
	public float? AuraRadius { get; init; }
	public float? OrbitalRadius { get; init; }
	public float? RayScale { get; init; }

	// Explicit collision hitbox override (auto-derived when null).
	public SfxHitbox? Hitbox { get; init; }
	// Shorthand spherical collision radius override (scales with SfxOptions.Scale).
	public float? HitRadius { get; init; }
	// Horizontal collision width in world units (scales with Scale).
	public float? HitWidth { get; init; }
	// Horizontal collision width in hex units (scales with Scale).
	public float? HitHexWidth { get; init; }
	// Seconds between repeat hits on one unit (0 = once per lifetime).
	public float? HitInterval { get; init; }
	// Overlap filter: true = enemies, false = allies, null = any unit.
	public bool? HitRequireEnemy { get; init; }

	public int? LayerOrder { get; init; }
	public int? ElementCount { get; init; }

	public bool? Follow { get; init; }
	public bool? NoDuration { get; init; }
	public bool? Loop { get; init; }
	public bool? TargetLocked { get; init; }
	public bool? Mui { get; init; }
	public bool? ScaleOnUnit { get; init; }
	public bool RotateWithUnit { get; init; } = false;
	public EffectBasisMode? BasisMode { get; init; }

	public string Attachment { get; init; }
	public string SourceAttachment { get; init; }
	public string TargetAttachment { get; init; }
	public string TransitionType { get; init; }
	public string Id { get; init; }
	public string Variant { get; init; }
	public string TrailSfx { get; init; }
	public string ImpactType { get; init; }

	public UnitBase SourceUnit { get; init; }
	public UnitBase ScaleUnit { get; init; }
	public SfxUnitRole ScaleRole { get; init; } = SfxUnitRole.Target;

	public StarTrailProfile TrailSfxProfile { get; init; }
	public StarExplodeProfile ImpactProfile { get; init; }
	public StarRayProfile RayProfile { get; init; }

	public Action<Node3D> ConfigureScene { get; init; }
}
