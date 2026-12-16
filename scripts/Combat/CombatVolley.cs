using System;
using System.Collections.Generic;
using Godot;

public enum VolleyTargetMode
{
	// Each target gets a full independent volley and impacts (default).
	SeparatePerTarget,

	// Fires all missiles at primary; retargets pool only if it dies.
	FocusPrimary,

	// Splits MissileCount evenly across all targeted enemies.
	SpreadEvenly
}

public class MissileVolleyConfig
{
	// Number of missiles fired at each targeted enemy (in SeparatePerTarget mode).
	public int MissileCount { get; set; } = 3;

	public float DamagePerMissile { get; set; } = 0f;
	public DamageType DamageType { get; set; } = DamageType.Magical;
	public DamageSource DamageSource { get; set; } = DamageSource.Ability;

	public string ProjectileVfx { get; set; } = "sun_crown";
	public string ImpactVfx { get; set; } = "plasma";
	public Color ProjectileColor { get; set; } = default;
	public Color ImpactColor { get; set; } = default;
	public Vector3 ProjectileScale { get; set; } = Vector3.One;
	public Vector3 ImpactScale { get; set; } = Vector3.One;

	public VfxHitbox? Hitbox { get; set; }
	public float? HitRadius { get; set; }
	public float? HitWidth { get; set; }
	public float? HitHexWidth { get; set; }

	public StarRayProfile StarRayProfile { get; set; }
	public Color RayColor { get; set; } = default;
	public float RayScale { get; set; } = 0f;

	public string TrailVfx { get; set; } = "";
	public Vector3 TrailVfxScale { get; set; } = Vector3.One;
	public Color TrailVfxColor { get; set; } = default;
	public StarTrailProfile TrailVfxProfile { get; set; }

	public StarExplodeProfile ImpactVfxProfile { get; set; }

	public float Speed { get; set; } = 20.0f;
	public float ArcHeight { get; set; } = 2.0f;
	public float InitialDelay { get; set; } = 0.3f;
	public float Interval { get; set; } = 0.15f;

	// Per-target stagger delay in SeparatePerTarget mode (0 for sync).
	public float TargetStaggerDelay { get; set; } = 0.04f;

	// True: homing single-target; false: straight piercing skillshot.
	public bool TargetLocked { get; set; } = true;

	public string StartAttachment { get; set; } = "weapon";
	public string TargetAttachment { get; set; } = "head";
	public string ImpactAttachment { get; set; } = "chest";

	public int LayerOrder { get; set; } = 15;
	public int ImpactLayerOrder { get; set; } = 20;

	// Defaults to SeparatePerTarget (full volley per enemy).
	public VolleyTargetMode TargetMode { get; set; } = VolleyTargetMode.SeparatePerTarget;

	// Optional custom callback invoked when each missile hits its target.
	public Action<UnitBase, ProjectileEffect> OnHit { get; set; }

	// Optional hook to customize projectile/impact scenes before entry.
	public Action<Node3D> ConfigureScene { get; set; }
}

// Multi-target missile volley helper for champion abilities.
public static class CombatVolley
{
	// Launches configured missile volleys against resolved targets.
	public static void Launch(UnitBase caster, TriggerContext ctx, MissileVolleyConfig config)
	{
		if (caster == null || !GodotObject.IsInstanceValid(caster) || caster.IsDead) return;
		config ??= new MissileVolleyConfig();

		// 1. Resolve Target Pool from TriggerContext (Primary Target + AffectedUnits)
		var targets = ResolveTargets(caster, ctx);
		if (targets.Count == 0) return;

		// 2. Schedule Volleys after InitialDelay
		caster.AddDelayedAction(config.InitialDelay, () =>
		{
			if (caster == null || !GodotObject.IsInstanceValid(caster) || caster.IsDead) return;

			if (config.TargetMode == VolleyTargetMode.SeparatePerTarget)
			{
				// Spawn an independent projectile stream per targeted enemy
				for (int t = 0; t < targets.Count; t++)
				{
					var targetUnit = targets[t];
					float targetStagger = t * config.TargetStaggerDelay;

					for (int m = 0; m < config.MissileCount; m++)
					{
						int missileIdx = m;
						float delay = targetStagger + missileIdx * config.Interval;

						caster.AddDelayedAction(delay, () =>
						{
							if (caster == null || !GodotObject.IsInstanceValid(caster) || caster.IsDead) return;

							// Dedicated target for this enemy stream; retargets if this enemy died
							UnitBase tgt = (targetUnit != null && GodotObject.IsInstanceValid(targetUnit) && !targetUnit.IsDead)
								? targetUnit
								: GetLivingTarget(targets, missileIdx, caster, VolleyTargetMode.SeparatePerTarget);

							if (tgt == null) return;
							FireSingleMissile(caster, tgt, config, missileIdx);
						});
					}
				}
			}
			else if (config.TargetMode == VolleyTargetMode.FocusPrimary)
			{
				for (int i = 0; i < config.MissileCount; i++)
				{
					int missileIndex = i;
					float delay = missileIndex * config.Interval;

					caster.AddDelayedAction(delay, () =>
					{
						if (caster == null || !GodotObject.IsInstanceValid(caster) || caster.IsDead) return;
						var target = GetLivingTarget(targets, missileIndex, caster, VolleyTargetMode.FocusPrimary);
						if (target == null) return;
						FireSingleMissile(caster, target, config, missileIndex);
					});
				}
			}
			else if (config.TargetMode == VolleyTargetMode.SpreadEvenly)
			{
				for (int i = 0; i < config.MissileCount; i++)
				{
					int missileIndex = i;
					float delay = missileIndex * config.Interval;

					caster.AddDelayedAction(delay, () =>
					{
						if (caster == null || !GodotObject.IsInstanceValid(caster) || caster.IsDead) return;
						var target = GetLivingTarget(targets, missileIndex, caster, VolleyTargetMode.SpreadEvenly);
						if (target == null) return;
						FireSingleMissile(caster, target, config, missileIndex);
					});
				}
			}
		});
	}

	// Resolves distinct living targets from TriggerContext.
	public static List<UnitBase> ResolveTargets(UnitBase caster, TriggerContext ctx)
	{
		var targets = new List<UnitBase>();
		var seenIds = new HashSet<ulong>();
		if (ctx != null)
		{
			if (ctx.TargetUnit != null && GodotObject.IsInstanceValid(ctx.TargetUnit) && !ctx.TargetUnit.IsDead && (caster == null || (ctx.TargetUnit.BoardId == caster.BoardId && caster.IsEnemyTo(ctx.TargetUnit))) && seenIds.Add(ctx.TargetUnit.GetInstanceId()))
			{
				targets.Add(ctx.TargetUnit);
			}
			if (ctx.AffectedUnits != null)
			{
				foreach (var u in ctx.AffectedUnits)
				{
					if (u != null && GodotObject.IsInstanceValid(u) && !u.IsDead && (caster == null || (u.BoardId == caster.BoardId && caster.IsEnemyTo(u))) && seenIds.Add(u.GetInstanceId()))
						targets.Add(u);
				}
			}
		}

		if (targets.Count == 0 && caster != null)
		{
			var fallback = caster.CombatAI?.FindNearestEnemy();
			if (fallback != null && GodotObject.IsInstanceValid(fallback) && !fallback.IsDead && seenIds.Add(fallback.GetInstanceId()))
				targets.Add(fallback);
		}

		return targets;
	}

	// Executes an action separately on each targeted enemy in the ability context.
	public static void ForEachTarget(UnitBase caster, TriggerContext ctx, Action<UnitBase> targetAction)
	{
		if (caster == null || !GodotObject.IsInstanceValid(caster) || caster.IsDead || targetAction == null) return;
		var targets = ResolveTargets(caster, ctx);
		for (int i = 0; i < targets.Count; i++)
		{
			var t = targets[i];
			if (t != null && GodotObject.IsInstanceValid(t) && !t.IsDead)
			{
				targetAction(t);
			}
		}
	}

	private static void FireSingleMissile(UnitBase caster, UnitBase target, MissileVolleyConfig config, int missileIndex)
	{
		string impactVfx = config.ImpactVfx;
		bool hasImpactVfx = !string.IsNullOrWhiteSpace(impactVfx);
		Node arenaParent = caster?.GetParent() ?? target?.GetParent();

		var proj = VFX.SpawnProjectile(new VfxOptions
		{
			Vfx = config.ProjectileVfx,
			Source = caster,
			Target = target,
			StartPosition = caster.GetAttachmentWorldPosition(config.StartAttachment),
			TargetPosition = target.GetAttachmentWorldPosition(config.TargetAttachment),
			ProjectileSpeed = config.Speed,
			ArcHeight = config.ArcHeight,
			Parent = arenaParent,
			Color = config.ProjectileColor != default ? config.ProjectileColor : null,
			Scale = config.ProjectileScale,
			Hitbox = config.Hitbox,
			HitRadius = config.HitRadius,
			HitWidth = config.HitWidth,
			HitHexWidth = config.HitHexWidth,
			LayerOrder = config.LayerOrder,
			ConfigureScene = config.ConfigureScene,
			TargetLocked = config.TargetLocked,
			TargetAttachment = config.TargetAttachment,
			TrailVfx = config.TrailVfx,
			TrailVfxScale = config.TrailVfxScale,
			TrailVfxColor = config.TrailVfxColor != default ? config.TrailVfxColor : null,
			TrailVfxProfile = config.TrailVfxProfile,
			RayProfile = config.StarRayProfile,
			RayColor = config.RayColor != default ? config.RayColor : null,
			RayScale = config.RayScale
		});

		if (proj == null) return;

		proj.HitUnit += (hitUnit, attacker) =>
		{
			if (hasImpactVfx)
			{
				VFX.SpawnVfx(new VfxOptions
				{
					Route = VfxRoute.Impact,
					Vfx = impactVfx,
					Position = hitUnit.GetAttachmentWorldPosition(config.ImpactAttachment),
					Color = config.ImpactColor != default ? config.ImpactColor : null,
					Scale = config.ImpactScale,
					Parent = arenaParent ?? hitUnit.GetParent(),
					Target = hitUnit,
					Source = GodotObject.IsInstanceValid(caster) ? caster : null,
					ScaleOnUnit = true,
					ScaleRole = VfxUnitRole.Target,
					LayerOrder = config.ImpactLayerOrder > 0 ? config.ImpactLayerOrder : config.LayerOrder + 5,
					ConfigureScene = config.ConfigureScene,
					ImpactProfile = config.ImpactVfxProfile,
					RayProfile = config.StarRayProfile,
					RayColor = config.RayColor != default ? config.RayColor : null,
					RayScale = config.RayScale,
					TargetAttachment = config.ImpactAttachment
				});
			}

			if (config.DamagePerMissile > 0.001f)
			{
				hitUnit.TakeDamage(config.DamagePerMissile, config.DamageType, unitSource: attacker, damageSource: config.DamageSource);
			}

			config.OnHit?.Invoke(hitUnit, proj);
		};
	}

	private static UnitBase GetLivingTarget(List<UnitBase> targets, int index, UnitBase caster, VolleyTargetMode mode)
	{
		targets.RemoveAll(t => t == null || !GodotObject.IsInstanceValid(t) || t.IsDead || (caster != null && (t.BoardId != caster.BoardId || !caster.IsEnemyTo(t))));

		if (targets.Count > 0)
		{
			if (mode == VolleyTargetMode.FocusPrimary)
			{
				return targets[0];
			}
			return targets[index % targets.Count];
		}

		var nearest = caster.CombatAI?.FindNearestEnemy();
		if (nearest != null && !nearest.IsDead)
		{
			targets.Add(nearest);
			return nearest;
		}

		return null;
	}
}
