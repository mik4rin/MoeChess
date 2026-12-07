using System;
using System.Collections.Generic;
using Godot;

// Configuration for launching multi-projectile volleys.
public class VolleyConfig
{
	public int MissileCount { get; set; } = 1;
	public float Interval { get; set; } = 0.12f;
	public float Speed { get; set; } = 18.0f;
	public float ArcHeight { get; set; } = 0.0f;
	public string StartAttachment { get; set; } = "weapon";
	public string TargetAttachment { get; set; } = "chest";
	// True divides MissileCount across targets; false fires full count each.
	public bool SpreadEvenly { get; set; } = false;
	public float TargetStaggerDelay { get; set; } = 0.04f;
	public Color Color { get; set; } = default;
	public Vector3 Scale { get; set; } = Vector3.One;
	public SfxHitbox? Hitbox { get; set; }
	public float? HitRadius { get; set; }
	public float? HitWidth { get; set; }
	public float? HitHexWidth { get; set; }
	public Action<UnitBase, ProjectileEffect> OnHit { get; set; }
	public Action<Node3D> ConfigureScene { get; set; }
}

// Unified static entry point for visual effects, projectiles, and beams.
[GlobalClass]
public partial class SFX : GodotObject
{
	// Toggles green 3D wireframe boxes around active SFX hitboxes.
	public static bool DebugDrawHitboxes
	{
		get => SfxCollision.DebugDrawHitboxes;
		set => SfxCollision.DebugDrawHitboxes = value;
	}

	// 1. Unit to Unit: Homing projectile (GDScript overload).
	public static ProjectileEffect FireProjectile(UnitBase source, UnitBase target, string sfx) =>
		FireProjectile(source, target, sfx, null);

	// 1. Unit to Unit: Homing projectile with custom options.
	public static ProjectileEffect FireProjectile(
		UnitBase source,
		UnitBase target,
		string sfx,
		SfxOptions options)
	{
		if (source == null || !GodotObject.IsInstanceValid(source)) return null;
		if (target == null || !GodotObject.IsInstanceValid(target)) return null;
		if (string.IsNullOrWhiteSpace(sfx)) return null;

		var baseOpts = options ?? new SfxOptions();
		string startAtt = baseOpts.SourceAttachment ?? "weapon";
		string targetAtt = baseOpts.TargetAttachment ?? "chest";

		var opts = baseOpts with
		{
			Sfx = sfx,
			Source = source,
			Target = target,
			TargetLocked = true,
			SourceAttachment = startAtt,
			TargetAttachment = targetAtt,
			StartPosition = baseOpts.StartPosition ?? source.GetAttachmentWorldPosition(startAtt),
			TargetPosition = baseOpts.TargetPosition ?? target.GetAttachmentWorldPosition(targetAtt),
			Parent = baseOpts.Parent ?? source.GetParent()
		};

		return SpawnProjectile(opts);
	}

	// 1b. Multi-unit volley supporting spread or per-target firing.
	public static void FireVolley(
		UnitBase source,
		IReadOnlyList<UnitBase> targets,
		string sfx,
		VolleyConfig config = null)
	{
		if (source == null || !GodotObject.IsInstanceValid(source)) return;
		if (targets == null || targets.Count == 0) return;
		if (string.IsNullOrWhiteSpace(sfx)) return;

		var cfg = config ?? new VolleyConfig();
		int validTargetCount = 0;
		for (int i = 0; i < targets.Count; i++)
		{
			var t = targets[i];
			if (t != null && GodotObject.IsInstanceValid(t) && !t.Stats.IsDead)
			{
				validTargetCount++;
			}
		}
		if (validTargetCount == 0) return;

		SceneTree tree = source.GetTree();
		if (tree == null) return;

		if (cfg.SpreadEvenly)
		{
			// Divide total MissileCount across the targets
			int totalMissiles = Mathf.Max(1, cfg.MissileCount);
			int targetIdx = 0;
			for (int m = 0; m < totalMissiles; m++)
			{
				// Find next alive target
				UnitBase target = null;
				for (int search = 0; search < targets.Count; search++)
				{
					var candidate = targets[(targetIdx + search) % targets.Count];
					if (candidate != null && GodotObject.IsInstanceValid(candidate) && !candidate.Stats.IsDead)
					{
						target = candidate;
						targetIdx = (targetIdx + search + 1) % targets.Count;
						break;
					}
				}

				if (target == null) break;

				float launchDelay = m * cfg.Interval;
				UnitBase launchTarget = target;
				int missileIndex = m;

				if (launchDelay <= 0.001f)
				{
					SpawnVolleyMissile(source, launchTarget, sfx, cfg, missileIndex);
				}
				else if (MoeChess.Combat.Determinism.CombatTickScheduler.IsSimulationActive)
				{
					MoeChess.Combat.Determinism.CombatTickScheduler.ScheduleDelay(
						launchDelay,
						() =>
						{
							if (GodotObject.IsInstanceValid(launchTarget) && !launchTarget.Stats.IsDead)
							{
								SpawnVolleyMissile(source, launchTarget, sfx, cfg, missileIndex);
							}
						},
						owner: source,
						requireOwnerAlive: true);
				}
				else
				{
					tree.CreateTimer(launchDelay).Connect(SceneTreeTimer.SignalName.Timeout, Callable.From(() =>
					{
						if (GodotObject.IsInstanceValid(source) && !source.Stats.IsDead
							&& GodotObject.IsInstanceValid(launchTarget) && !launchTarget.Stats.IsDead)
						{
							SpawnVolleyMissile(source, launchTarget, sfx, cfg, missileIndex);
						}
					}));
				}
			}
		}
		else
		{
			// Each target gets full MissileCount missiles
			int activeTargetIndex = 0;
			for (int t = 0; t < targets.Count; t++)
			{
				var target = targets[t];
				if (target == null || !GodotObject.IsInstanceValid(target) || target.Stats.IsDead) continue;

				float targetDelay = activeTargetIndex * cfg.TargetStaggerDelay;
				activeTargetIndex++;

				for (int m = 0; m < cfg.MissileCount; m++)
				{
					float launchDelay = targetDelay + m * cfg.Interval;
					UnitBase launchTarget = target;
					int missileIndex = m;

					if (launchDelay <= 0.001f)
					{
						SpawnVolleyMissile(source, launchTarget, sfx, cfg, missileIndex);
					}
					else if (MoeChess.Combat.Determinism.CombatTickScheduler.IsSimulationActive)
					{
						MoeChess.Combat.Determinism.CombatTickScheduler.ScheduleDelay(
							launchDelay,
							() =>
							{
								if (GodotObject.IsInstanceValid(launchTarget) && !launchTarget.Stats.IsDead)
								{
									SpawnVolleyMissile(source, launchTarget, sfx, cfg, missileIndex);
								}
							},
							owner: source,
							requireOwnerAlive: true);
					}
					else
					{
						tree.CreateTimer(launchDelay).Connect(SceneTreeTimer.SignalName.Timeout, Callable.From(() =>
						{
							if (GodotObject.IsInstanceValid(source) && !source.Stats.IsDead
								&& GodotObject.IsInstanceValid(launchTarget) && !launchTarget.Stats.IsDead)
							{
								SpawnVolleyMissile(source, launchTarget, sfx, cfg, missileIndex);
							}
						}));
					}
				}
			}
		}
	}

	private static void SpawnVolleyMissile(
		UnitBase source,
		UnitBase target,
		string sfx,
		VolleyConfig config,
		int missileIndex)
	{
		var opts = new SfxOptions
		{
			Sfx = sfx,
			Source = source,
			Target = target,
			TargetLocked = true,
			SourceAttachment = config.StartAttachment,
			TargetAttachment = config.TargetAttachment,
			ProjectileSpeed = config.Speed,
			ArcHeight = config.ArcHeight,
			Parent = source.GetParent(),
			Color = config.Color != default ? config.Color : null,
			Scale = config.Scale,
			Hitbox = config.Hitbox,
			HitRadius = config.HitRadius,
			HitWidth = config.HitWidth,
			HitHexWidth = config.HitHexWidth,
			ConfigureScene = config.ConfigureScene
		};

		var proj = SpawnProjectile(opts);
		if (proj != null && config.OnHit != null)
		{
			proj.HitUnit += (hitUnit, _) => config.OnHit(hitUnit, proj);
		}
	}

	// 2. Unit to Point (AoE / Skillshot): GDScript-friendly overload.
	public static ProjectileEffect FireSkillshot(UnitBase source, Vector3 targetPoint, string sfx) =>
		FireSkillshot(source, targetPoint, sfx, null);

	// 2. Unit to Point: Piercing skillshot (point-blank bursts instantly).
	public static ProjectileEffect FireSkillshot(
		UnitBase source,
		Vector3 targetPoint,
		string sfx,
		SfxOptions options)
	{
		if (source == null || !GodotObject.IsInstanceValid(source)) return null;
		if (string.IsNullOrWhiteSpace(sfx)) return null;

		var baseOpts = options ?? new SfxOptions();
		string startAtt = baseOpts.SourceAttachment ?? "chest";
		Vector3 startPos = ResolveSkillshotStartPosition(source, baseOpts, startAtt);
		Vector3? autoFacing = baseOpts.FacingDirection;

		// Offset launch point only so skillshot still ends at targetPoint.
		if (baseOpts.SpawnOffset.HasValue)
		{
			baseOpts.SpawnOffset.Value.Resolve(source, out Vector3 relOffset, out Vector3 relFacing);
			startPos += relOffset;
			if (baseOpts.SpawnOffset.Value.AutoOrient && !autoFacing.HasValue)
			{
				autoFacing = relFacing;
			}
		}

		// Check for point-blank / self-cast (start == targetPoint)
		if ((targetPoint - startPos).LengthSquared() <= 0.0001f)
		{
			// Immediate Point AoE: spawn impact directly at point
			var impactEffect = PlayAtPoint(targetPoint, sfx, baseOpts.Duration ?? 0.5f, baseOpts with
			{
				SpawnOffset = null,
				FacingDirection = autoFacing
			});
			return null;
		}

		var opts = baseOpts with
		{
			Sfx = sfx,
			Source = source,
			Target = null,
			TargetLocked = false,
			SourceAttachment = startAtt,
			StartPosition = startPos,
			TargetPosition = targetPoint,
			FacingDirection = autoFacing,
			SpawnOffset = null,
			Parent = baseOpts.Parent ?? source.GetParent()
		};

		return SpawnProjectile(opts);
	}

	// 2b. Unit to SfxTargetPoint: Resolves declarative aim before firing.
	public static ProjectileEffect FireSkillshot(
		UnitBase source,
		SfxTargetPoint targetPoint,
		string sfx,
		SfxOptions options = null)
	{
		if (source == null || !GodotObject.IsInstanceValid(source)) return null;
		if (string.IsNullOrWhiteSpace(sfx)) return null;

		var baseOpts = options ?? new SfxOptions();
		string startAtt = baseOpts.SourceAttachment ?? "chest";
		Vector3 startPos = ResolveSkillshotStartPosition(source, baseOpts, startAtt);
		Vector3 resolvedPoint = targetPoint.Resolve(source, startAtt, startPos);

		return FireSkillshot(source, resolvedPoint, sfx, baseOpts with
		{
			SourceAttachment = startAtt,
			StartPosition = startPos
		});
	}

	// Resolves skillshot origin centered on caster X/Z at chest height.
	private static Vector3 ResolveSkillshotStartPosition(UnitBase source, SfxOptions options, string startAtt)
	{
		if (options.StartPosition.HasValue)
		{
			return options.StartPosition.Value;
		}

		if (!string.IsNullOrWhiteSpace(options.SourceAttachment))
		{
			return source.GetAttachmentWorldPosition(startAtt);
		}

		Vector3 origin = source.IsInsideTree() ? source.GlobalPosition : source.Position;
		float launchY = source.GetAttachmentWorldPosition("chest").Y;
		return new Vector3(origin.X, launchY, origin.Z);
	}

	// TARGET POINT HELPERS (No manual vector math per ability)

	public static Vector3 PointToward(
		UnitBase source,
		Node3D target,
		float distance,
		float angleOffsetDeg = 0f,
		bool keepLevel = true,
		string sourceAttachment = "weapon",
		string targetAttachment = "chest") =>
		SfxTargetPoint.Toward(target, distance, angleOffsetDeg, keepLevel, targetAttachment)
			.Resolve(source, sourceAttachment);

	public static Vector3 PointTowardHexes(
		UnitBase source,
		Node3D target,
		float hexes,
		float angleOffsetDeg = 0f,
		bool keepLevel = true,
		string sourceAttachment = "weapon",
		string targetAttachment = "chest") =>
		SfxTargetPoint.TowardHexes(target, hexes, angleOffsetDeg, keepLevel, targetAttachment)
			.Resolve(source, sourceAttachment);

	public static Vector3 PointPast(
		UnitBase source,
		Node3D target,
		float extraDistance,
		float angleOffsetDeg = 0f,
		bool keepLevel = true,
		string sourceAttachment = "weapon",
		string targetAttachment = "chest") =>
		SfxTargetPoint.Past(target, extraDistance, angleOffsetDeg, keepLevel, targetAttachment)
			.Resolve(source, sourceAttachment);

	public static Vector3 PointPastHexes(
		UnitBase source,
		Node3D target,
		float extraHexes,
		float angleOffsetDeg = 0f,
		bool keepLevel = true,
		string sourceAttachment = "weapon",
		string targetAttachment = "chest") =>
		SfxTargetPoint.PastHexes(target, extraHexes, angleOffsetDeg, keepLevel, targetAttachment)
			.Resolve(source, sourceAttachment);

	public static Vector3 PointForward(
		UnitBase source,
		float distance,
		float angleOffsetDeg = 0f,
		bool keepLevel = true,
		string sourceAttachment = "weapon") =>
		SfxTargetPoint.Forward(distance, angleOffsetDeg, keepLevel)
			.Resolve(source, sourceAttachment);

	public static Vector3 PointForwardHexes(
		UnitBase source,
		float hexes,
		float angleOffsetDeg = 0f,
		bool keepLevel = true,
		string sourceAttachment = "weapon") =>
		SfxTargetPoint.ForwardHexes(hexes, angleOffsetDeg, keepLevel)
			.Resolve(source, sourceAttachment);

	public static Vector3 PointFromUnit(
		Node3D unit,
		float forwardOffset = 0f,
		float rightOffset = 0f,
		float upOffset = 0f) =>
		SfxTargetPoint.FromUnit(unit, forwardOffset, rightOffset, upOffset)
			.Resolve(unit as UnitBase);

	// SPAWN OFFSET HELPERS (Facing-relative spawn offset + auto-orient)

	public static SfxSpawnOffset SpawnOffset(
		Node3D unit,
		float distance,
		float angleOffsetDeg = 0f,
		float heightOffset = 0f,
		bool autoOrient = true) =>
		SfxSpawnOffset.From(unit, distance, angleOffsetDeg, heightOffset, autoOrient);

	public static SfxSpawnOffset SpawnOffset(
		float distance,
		float angleOffsetDeg = 0f,
		float heightOffset = 0f,
		bool autoOrient = true) =>
		SfxSpawnOffset.Forward(distance, angleOffsetDeg, heightOffset, autoOrient);

	public static SfxSpawnOffset SpawnOffsetHexes(
		Node3D unit,
		float hexes,
		float angleOffsetDeg = 0f,
		float heightOffset = 0f,
		bool autoOrient = true) =>
		SfxSpawnOffset.FromHexes(unit, hexes, angleOffsetDeg, heightOffset, autoOrient);

	public static SfxSpawnOffset SpawnOffsetLocal(
		Node3D unit,
		float forwardOffset = 0f,
		float rightOffset = 0f,
		float upOffset = 0f,
		float angleOffsetDeg = 0f,
		bool autoOrient = true) =>
		SfxSpawnOffset.Local(unit, forwardOffset, rightOffset, upOffset, angleOffsetDeg, autoOrient);

	// 3. On-Unit: Spawns an attached effect with SfxOptions.
	public static SpecialEffect PlayOnUnit(
		UnitBase unit,
		string sfx,
		SfxOptions options) => PlayOnUnit(unit, sfx, options?.Attachment ?? "chest", options?.Duration ?? 1.0f, options?.RotateWithUnit ?? false, options);

	// 3. On-Unit: Spawns an attached effect (GDScript overload).
	public static SpecialEffect PlayOnUnit(
		UnitBase unit,
		string sfx,
		string attachment = "chest",
		float duration = 1.0f) => PlayOnUnit(unit, sfx, attachment, duration, false, null);

	public static SpecialEffect PlayOnUnit(
		UnitBase unit,
		string sfx,
		string attachment,
		float duration,
		SfxOptions options) => PlayOnUnit(unit, sfx, attachment, duration, options?.RotateWithUnit ?? false, options);

	// 3. On-Unit: Spawns an effect attached to a unit (auras, buffs).
	public static SpecialEffect PlayOnUnit(
		UnitBase unit,
		string sfx,
		string attachment,
		float duration,
		bool rotateWithUnit,
		SfxOptions options = null)
	{
		if (unit == null || !GodotObject.IsInstanceValid(unit)) return null;
		if (string.IsNullOrWhiteSpace(sfx)) return null;

		var baseOpts = options ?? new SfxOptions();
		string effAttachment = !string.IsNullOrWhiteSpace(baseOpts.Attachment) && baseOpts.Attachment != "chest" ? baseOpts.Attachment : attachment;
		float effDuration = baseOpts.Duration.HasValue ? baseOpts.Duration.Value : duration;
		bool effRotate = rotateWithUnit || baseOpts.RotateWithUnit;

		var opts = baseOpts with
		{
			Route = baseOpts.Route != SfxRoute.Auto ? baseOpts.Route : SfxRoute.Unit,
			Source = unit,
			Target = unit,
			Sfx = sfx,
			Attachment = effAttachment,
			Duration = effDuration,
			RotateWithUnit = effRotate,
			Parent = baseOpts.Parent ?? unit.GetParent()
		};

		return SpawnSfx(opts);
	}

	// 3b. On-Point: Spawns a world-space effect with SfxOptions.
	public static SpecialEffect PlayAtPoint(
		Vector3 point,
		string sfx,
		SfxOptions options) => PlayAtPoint(point, sfx, options?.Duration ?? 1.0f, options);

	// 3b. On-Point: Spawns a world-space effect (GDScript overload).
	public static SpecialEffect PlayAtPoint(
		Vector3 point,
		string sfx,
		float duration = 1.0f) => PlayAtPoint(point, sfx, duration, null);

	// 3b. On-Point: Spawns a stationary world-space visual effect.
	public static SpecialEffect PlayAtPoint(
		Vector3 point,
		string sfx,
		float duration,
		SfxOptions options)
	{
		if (string.IsNullOrWhiteSpace(sfx)) return null;

		var baseOpts = options ?? new SfxOptions();
		float effDuration = baseOpts.Duration.HasValue ? baseOpts.Duration.Value : duration;

		var opts = baseOpts with
		{
			Route = baseOpts.Route != SfxRoute.Auto ? baseOpts.Route : SfxRoute.World,
			Position = point,
			Sfx = sfx,
			Duration = effDuration
		};

		var effect = SpawnSfx(opts);
		effect?.OptimizeStationaryProcess();
		return effect;
	}

	// 3c. On-TargetPoint: Spawns effect at a resolved SfxTargetPoint.
	public static SpecialEffect PlayAtPoint(
		UnitBase source,
		SfxTargetPoint targetPoint,
		string sfx,
		SfxOptions options) => PlayAtPoint(source, targetPoint, sfx, options?.Duration ?? 1.0f, options);

	public static SpecialEffect PlayAtPoint(
		UnitBase source,
		SfxTargetPoint targetPoint,
		string sfx,
		float duration = 1.0f,
		SfxOptions options = null)
	{
		if (string.IsNullOrWhiteSpace(sfx)) return null;
		var baseOpts = options ?? new SfxOptions();
		string startAtt = baseOpts.SourceAttachment ?? "origin";
		Vector3 resolvedPoint = targetPoint.Resolve(source, startAtt, baseOpts.StartPosition);
		var opts = baseOpts with
		{
			Source = baseOpts.Source ?? source,
			Parent = baseOpts.Parent ?? source?.GetParent()
		};
		return PlayAtPoint(resolvedPoint, sfx, duration, opts);
	}

	// 4. Beam: Continuous beam from source to target with SfxOptions.
	public static BeamEffect3D FireBeam(
		Node3D source,
		Node3D target,
		string sfx,
		SfxOptions options) => FireBeam(source, target, sfx, options?.Duration ?? 0.6f, options);

	// 4. Beam: Continuous beam from source to target (GDScript overload).
	public static BeamEffect3D FireBeam(
		Node3D source,
		Node3D target,
		string sfx,
		float duration = 0.6f) => FireBeam(source, target, sfx, duration, null);

	// 4. Beam: Continuous visual beam connecting source to target.
	public static BeamEffect3D FireBeam(
		Node3D source,
		Node3D target,
		string sfx,
		float duration,
		SfxOptions options)
	{
		if (source == null || !GodotObject.IsInstanceValid(source)) return null;
		if (target == null || !GodotObject.IsInstanceValid(target)) return null;
		if (string.IsNullOrWhiteSpace(sfx)) return null;

		var baseOpts = options ?? new SfxOptions();
		float effDuration = baseOpts.Duration.HasValue ? baseOpts.Duration.Value : duration;

		var opts = baseOpts with
		{
			Source = source,
			Target = target,
			Sfx = sfx,
			Duration = effDuration,
			Parent = baseOpts.Parent ?? source.GetParent()
		};

		var beam = SpawnBeam(opts);
		if (beam != null && source is UnitBase unit && unit.CurrentAbilityInstance != null && unit.CurrentAbilityInstance.Ability?.IsPeriodicOrChanneling == true)
		{
			unit.CurrentAbilityInstance.RegisterActiveEffect(beam);
		}
		return beam;
	}

	// SFX CORE SYSTEM & POOLING

	// Ergonomic convenience aliases unifying SFX and SFXSystem
	public static SpecialEffect Spawn(SfxOptions options) => SpawnSfx(options);
	public static bool Remove(string id, bool immediate = false) => RemoveSfx(id, immediate);
	public static bool Has(string id) => HasSfx(id);
	public static void Release(SpecialEffect effect) => ReleaseEffect(effect);

	public static void FadeOut(Node node, float duration = 0.25f)
	{
		if (node == null || !GodotObject.IsInstanceValid(node) || node.IsQueuedForDeletion()) return;
		if (node is SpecialEffect sfx)
		{
			sfx.FadeOut(duration);
			return;
		}
		if (node is Node3D n3d)
		{
			FadeOutGenericNode(n3d, duration);
			return;
		}
		node.QueueFree();
	}

	public static void Despawn(Node node, float duration = 0.25f) => FadeOut(node, duration);
	public static void FadeOutAndDespawn(Node node, float duration = 0.25f) => FadeOut(node, duration);

	private static void FadeOutGenericNode(Node3D node, float duration)
	{
		var geoms = new List<GeometryInstance3D>();
		CollectGenericGeometries(node, geoms);

		if (geoms.Count == 0 || duration <= 0.01f)
		{
			node.QueueFree();
			return;
		}

		var tween = node.CreateTween();
		if (tween != null && tween.IsValid())
		{
			tween.TweenMethod(Callable.From<float>(factor =>
			{
				float transparency = 1.0f - factor;
				for (int i = 0; i < geoms.Count; i++)
				{
					var g = geoms[i];
					if (g != null && GodotObject.IsInstanceValid(g))
					{
						g.Transparency = transparency;
					}
				}
			}), 1.0f, 0.0f, duration);
			tween.TweenCallback(Callable.From(() =>
			{
				if (GodotObject.IsInstanceValid(node) && !node.IsQueuedForDeletion())
				{
					node.QueueFree();
				}
			}));
		}
		else
		{
			node.QueueFree();
		}
	}

	private static void CollectGenericGeometries(Node node, List<GeometryInstance3D> list)
	{
		if (node == null || !GodotObject.IsInstanceValid(node)) return;
		if (node is GeometryInstance3D geom && !list.Contains(geom))
		{
			list.Add(geom);
		}
		if (node is GpuParticles3D gpu)
		{
			gpu.Emitting = false;
		}
		else if (node is CpuParticles3D cpu)
		{
			cpu.Emitting = false;
		}
		int count = node.GetChildCount();
		for (int i = 0; i < count; i++)
		{
			CollectGenericGeometries(node.GetChild(i), list);
		}
	}

	private static readonly Dictionary<string, PackedScene> _sceneCache = new(StringComparer.OrdinalIgnoreCase);
	private static readonly HashSet<string> _negativeSceneCache = new(StringComparer.OrdinalIgnoreCase);

	private static readonly Dictionary<string, List<SpecialEffect>> _activeSfxById = new(StringComparer.OrdinalIgnoreCase);
	private static int _sfxIdCounter = 0;

	public static string GenerateSfxId(string prefix = "sfx") => $"{prefix}_{++_sfxIdCounter}";

	private static readonly Dictionary<string, Stack<SpecialEffect>> _effectPool = new();

	public static T Acquire<T>(string poolKey = "") where T : SpecialEffect, new()
	{
		if (!OptimizationConfig.Enabled)
		{
			return new T();
		}

		string key = typeof(T).FullName + ":" + (poolKey ?? "");
		SpecialEffect effect = null;
		if (_effectPool.TryGetValue(key, out var stack))
		{
			while (stack.Count > 0)
			{
				var candidate = stack.Pop();
				if (candidate != null && GodotObject.IsInstanceValid(candidate) && !candidate.IsQueuedForDeletion())
				{
					effect = candidate;
					break;
				}
			}
		}
		if (effect == null)
		{
			effect = new T();
		}
		effect.SetPooled(false);
		effect.ResetForReuse();
		return (T)effect;
	}

	public static void ReleaseEffect(SpecialEffect effect)
	{
		if (effect == null || !GodotObject.IsInstanceValid(effect) || effect.IsQueuedForDeletion() || effect.IsPooled)
		{
			return;
		}

		UnregisterActiveSfx(effect);
		effect.OnFinished = null;
		RemoveFromActiveGroup(effect);

		if (!IsPoolable(effect))
		{
			effect.SetPooled(true);
			effect.QueueFree();
			return;
		}

		Node parent = effect.GetParent();
		if (parent != null && GodotObject.IsInstanceValid(parent))
		{
			parent.RemoveChild(effect);
		}
		effect.Visible = false;
		effect.SetProcess(false);
		effect.SetPooled(true);

		string key = effect.GetType().FullName + ":" + (effect.GetPoolKey() ?? "");
		if (!_effectPool.TryGetValue(key, out var stack))
		{
			stack = new Stack<SpecialEffect>();
			_effectPool[key] = stack;
		}
		stack.Push(effect);
	}

	private static void RemoveFromActiveGroup(Node node)
	{
		if (node == null || !GodotObject.IsInstanceValid(node)) return;
		node.RemoveFromGroup("active_sfx");
		foreach (Node child in node.GetChildren())
		{
			RemoveFromActiveGroup(child);
		}
	}

	private static bool IsPoolable(SpecialEffect effect)
	{
		if (!OptimizationConfig.Enabled) return false;
		if (effect is SceneBeamEffect) return false;
		return effect is ProjectileEffect
			|| effect is SceneProjectileEffect
			|| effect is SunCrownSphereEffect
			|| effect is SunCrownSphereEffect
			|| effect is PlasmaImpactEffect
			|| effect is BeamEffect3D
			|| effect is OrbitalEffect
			|| effect is ImpactEffect
			|| effect is AuraEffect;
	}

	public static void ClearPool()
	{
		foreach (var stack in _effectPool.Values)
		{
			while (stack.Count > 0)
			{
				var effect = stack.Pop();
				if (effect != null && GodotObject.IsInstanceValid(effect) && !effect.IsQueuedForDeletion())
				{
					effect.Free();
				}
			}
		}
		_effectPool.Clear();

		foreach (var effect in _prewarmPending)
		{
			if (effect != null && GodotObject.IsInstanceValid(effect))
			{
				effect.Free();
			}
		}
		_prewarmPending.Clear();
	}

	private static readonly List<SpecialEffect> _prewarmPending = new();

	public static void PrewarmPool(Node3D container)
	{
		if (container == null || !OptimizationConfig.Enabled) return;
		Prewarm<ProjectileEffect>(container, 3);
		Prewarm<SunCrownSphereEffect>(container, 3);
		Prewarm<PlasmaImpactEffect>(container, 3);
		Prewarm<BeamEffect3D>(container, 2, e => e.Variant = "blue");
		Prewarm<BeamEffect3D>(container, 2, e => e.Variant = "violet");
		Prewarm<OrbitalEffect>(container, 2, e => e.ElementCount = 3);
		Prewarm<ImpactEffect>(container, 4, e => e.ImpactType = "slash");
		Prewarm<ImpactEffect>(container, 2, e => e.ImpactType = "spark");
		Prewarm<AuraEffect>(container, 2);
		Prewarm<AuraEffect>(container, 2, e => e.CustomScenePath = "res://scenes/effects/shield_white.tscn");
		Prewarm<AuraEffect>(container, 2, e => e.CustomScenePath = "res://scenes/effects/circle_geometric.tscn");
	}

	private static void Prewarm<T>(Node3D container, int count, Action<T> configure = null) where T : SpecialEffect, new()
	{
		for (int i = 0; i < count; i++)
		{
			var effect = new T();
			configure?.Invoke(effect);
			container.AddChild(effect);
			ForceGpuWarmupState(effect, allowParticleMutation: false);
			_prewarmPending.Add(effect);
		}
	}

	public static void FinalizePrewarm()
	{
		foreach (var effect in _prewarmPending)
		{
			if (effect != null && GodotObject.IsInstanceValid(effect) && effect.GetParent() != null)
			{
				ResetCullMarginRecursive(effect);
				ReleaseEffect(effect);
			}
		}
		_prewarmPending.Clear();
	}

	// Forces prewarmed visuals active so GPU PSOs compile during load.
	public static void ForceGpuWarmupState(Node root, bool allowParticleMutation = true)
	{
		if (root == null || !GodotObject.IsInstanceValid(root)) return;
		MaterialQualityManager.ApplyToNode(root, MaterialQualityManager.GetCurrentQuality(), isCharacter: false);
		ForceGpuWarmupRecursive(root, allowParticleMutation);
	}

	private static void ForceGpuWarmupRecursive(Node node, bool allowParticleMutation)
	{
		if (node is Node3D n3d)
		{
			n3d.Visible = true;
		}
		if (node is GeometryInstance3D geom)
		{
			geom.ExtraCullMargin = 100f;
			geom.Transparency = 0f;
		}
		if (node is GpuParticles3D gpu)
		{
			gpu.ProcessMode = Node.ProcessModeEnum.Inherit;
			gpu.AmountRatio = 1.0f;
			if (allowParticleMutation) gpu.OneShot = false;
			gpu.Emitting = true;
			gpu.Restart();
		}
		else if (node is CpuParticles3D cpu)
		{
			cpu.ProcessMode = Node.ProcessModeEnum.Inherit;
			if (allowParticleMutation) cpu.OneShot = false;
			cpu.Emitting = true;
			cpu.Restart();
		}
		else if (node is AnimationPlayer anim)
		{
			anim.ProcessMode = Node.ProcessModeEnum.Inherit;
			string[] names = anim.GetAnimationList();
			for (int i = 0; i < names.Length; i++)
			{
				if (!string.Equals(names[i], "RESET", StringComparison.OrdinalIgnoreCase))
				{
					anim.Play(names[i]);
					anim.Seek(0.15, true);
					break;
				}
			}
		}

		int count = node.GetChildCount();
		for (int i = 0; i < count; i++)
		{
			ForceGpuWarmupRecursive(node.GetChild(i), allowParticleMutation);
		}
	}

	private static void ResetCullMarginRecursive(Node node)
	{
		if (node is GeometryInstance3D geom)
		{
			geom.ExtraCullMargin = 0f;
		}
		int count = node.GetChildCount();
		for (int i = 0; i < count; i++)
		{
			ResetCullMarginRecursive(node.GetChild(i));
		}
	}

	private static SpecialEffect SpawnUnitCore(
		Node3D unit,
		string sfx,
		string attachment = "chest",
		float duration = 1.0f,
		Vector3 xyz_offset = default,
		Vector3 xyz_rotation = default,
		bool no_duration = false,
		string id = null,
		bool follow = true,
		bool mui = false,
		float anim_spd = 1.0f,
		bool loop = true,
		Vector3 scale = default,
		string transitionType = "fade_scale",
		float transitionDuration = 0.25f,
		Node3D target = null,
		Color color = default,
		Node parent = null,
		bool scaleOnUnit = false,
		SfxUnitRole scaleRole = SfxUnitRole.Target,
		UnitBase scaleUnit = null,
		Vector3 facingDirection = default,
		Vector3 facing = default,
		float animation_speed = 0f,
		float animationSpeed = 0f,
		float projectile_speed = 0f,
		float projectileSpeed = 0f,
		int layer_order = 0,
		int layerOrder = 0,
		string targetAttachment = "chest",
		bool rotateWithUnit = false,
		bool rotate_with_unit = false,
		Action<Node3D> configureScene = null)
	{
		if (unit == null || !GodotObject.IsInstanceValid(unit) || string.IsNullOrWhiteSpace(sfx)) return null;

		bool effRotateWithUnit = rotateWithUnit || rotate_with_unit;
		Vector3 effFacing = (facingDirection != Vector3.Zero) ? facingDirection : facing;
		Vector3 effScale = (scale == Vector3.Zero) ? Vector3.One : scale;
		string attachPoint = string.IsNullOrWhiteSpace(attachment) ? "chest" : attachment.Trim();
		float effDuration = no_duration ? 0f : duration;
		float effAnimSpeed = (animation_speed > 0f) ? animation_speed : ((animationSpeed > 0f) ? animationSpeed : anim_spd);
		float effProjSpeed = (projectile_speed > 0f) ? projectile_speed : projectileSpeed;
		int effLayerOrder = (layer_order != 0) ? layer_order : layerOrder;

		Vector3 initialPos = (unit is UnitBase u && !string.IsNullOrEmpty(attachPoint))
			? u.GetAttachmentWorldPosition(attachPoint) + xyz_offset
			: ((unit != null && unit.IsInsideTree() ? unit.GlobalPosition : (unit?.Position ?? Vector3.Zero)) + xyz_offset);

		var effect = SpawnAttachedCore(sfx, unit, target ?? unit, effDuration, parent, attachPoint, targetAttachment, effScale, transitionType, transitionDuration, scaleOnUnit, scaleRole, scaleUnit, facingDirection: effFacing, animation_speed: effAnimSpeed, projectile_speed: effProjSpeed, layer_order: effLayerOrder, initialWorldPos: initialPos, rotateWithUnit: effRotateWithUnit, configureScene: configureScene);
		if (effect == null) return null;

		effect.RotateWithUnit = effRotateWithUnit;

		if (effect is ProjectileEffect projectile)
		{
			projectile.TargetAttachmentName = string.IsNullOrWhiteSpace(targetAttachment) ? "" : targetAttachment.Trim();
		}
		else
		{
			effect.TargetNode = unit;
			effect.AttachmentName = attachPoint;
		}

		effect.SourceUnit = unit as UnitBase;
		effect.TargetUnit = (target as UnitBase) ?? (unit as UnitBase);
		if (target != null && target != unit) effect.FaceTargetNode = target;
		if (effFacing != Vector3.Zero) effect.SetFacingDirection(effFacing);
		if (scaleUnit != null) effect.ScaleUnit = scaleUnit;
		if (scaleOnUnit) effect.SetScaleOnUnit(true, scaleRole);

		effect.Offset = xyz_offset;
		effect.NoDuration = no_duration;
		effect.FollowTarget = follow;
		effect.LoopAnimation = loop;
		effect.Mui = mui;
		if (!follow && xyz_offset != Vector3.Zero && effect is not ProjectileEffect)
		{
			if (effect.IsInsideTree()) effect.GlobalPosition += xyz_offset;
			else effect.Position += xyz_offset;
		}
		effect.AnimationSpeed = effAnimSpeed;
		if (effProjSpeed > 0.001f) effect.ProjectileSpeed = effProjSpeed;
		if (effLayerOrder != 0) effect.SetLayerOrder(effLayerOrder);
		if (no_duration) effect.Duration = 0f;
		effect.ApplyAnimationDurationAndLoop();

		if (color != default)
		{
			if (effect is AuraEffect aura) aura.AuraColor = color;
			else if (effect is OrbitalEffect orb) orb.ElementColor = color;
			else if (effect is ProjectileEffect proj) proj.VisualColor = color;
		}

		if (xyz_rotation != Vector3.Zero)
		{
			effect.BasisMode = EffectBasisMode.WorldFixed;
			effect.SetSFXRotation(xyz_rotation);
		}
		else if (!effRotateWithUnit && (target == null || target == unit))
		{
			effect.BasisMode = EffectBasisMode.WorldFixed;
		}

		string sfxId = string.IsNullOrWhiteSpace(id) ? GenerateSfxId(sfx) : id.Trim();
		RegisterActiveSfx(sfxId, effect, mui);

		if (effect.IsInsideTree() && effect is not BeamEffect3D)
		{
			effect.SnapToAttachment();
			effect.ForceUpdateTransform();
		}
		effect.SyncPovVisibility();
		return effect;
	}

	private static SpecialEffect SpawnHexCore(
		Variant hex,
		string sfx,
		float duration = 1.0f,
		Vector3 xyz_offset = default,
		Vector3 xyz_rotation = default,
		bool no_duration = false,
		string id = null,
		bool follow = false,
		bool mui = false,
		float anim_spd = 1.0f,
		bool loop = true,
		Vector3 scale = default,
		string transitionType = "fade_scale",
		float transitionDuration = 0.25f,
		Color color = default,
		bool isEnemyField = false,
		Node parent = null,
		int layer_order = 0,
		int layerOrder = 0,
		Action<Node3D> configureScene = null)
	{
		if (string.IsNullOrWhiteSpace(sfx)) return null;

		Vector3 hexWorldPos = ResolveHexPosition(hex, isEnemyField);
		float effDuration = no_duration ? 0f : duration;
		Vector3 effScale = (scale == Vector3.Zero) ? Vector3.One : scale;
		int effLayerOrder = (layer_order != 0) ? layer_order : layerOrder;

		Vector3 targetWorldPos = hexWorldPos + xyz_offset;
		var effect = SpawnAttachedCore(sfx, null, null, effDuration, parent, "origin", "chest", effScale, transitionType, transitionDuration, layer_order: effLayerOrder, initialWorldPos: targetWorldPos, configureScene: configureScene);
		if (effect == null) return null;

		if (effect.IsInsideTree())
		{
			effect.GlobalPosition = targetWorldPos;
			effect.ForceUpdateTransform();
		}
		else
		{
			effect.Position = targetWorldPos;
		}

		effect.NoDuration = no_duration;
		effect.FollowTarget = follow;
		effect.LoopAnimation = loop;
		effect.Mui = mui;
		effect.AnimationSpeed = anim_spd;
		if (effLayerOrder != 0) effect.SetLayerOrder(effLayerOrder);
		if (no_duration) effect.Duration = 0f;
		effect.ApplyAnimationDurationAndLoop();

		if (color != default)
		{
			if (effect is AuraEffect aura) aura.AuraColor = color;
			else if (effect is OrbitalEffect orb) orb.ElementColor = color;
			else if (effect is ProjectileEffect proj) proj.VisualColor = color;
		}

		if (xyz_rotation != Vector3.Zero)
		{
			effect.BasisMode = EffectBasisMode.WorldFixed;
			effect.RotationDegrees = xyz_rotation;
		}

		string sfxId = string.IsNullOrWhiteSpace(id) ? GenerateSfxId(sfx) : id.Trim();
		RegisterActiveSfx(sfxId, effect, mui);

		if (effect.IsInsideTree())
		{
			effect.ForceUpdateTransform();
		}
		effect.SyncPovVisibility();
		return effect;
	}

	private static SpecialEffect SpawnWorldCore(
		Vector3 worldPos,
		string sfx,
		float duration = 1.0f,
		Vector3 xyz_offset = default,
		Vector3 xyz_rotation = default,
		bool no_duration = false,
		string id = null,
		Vector3 scale = default,
		string transitionType = "fade_scale",
		float transitionDuration = 0.25f,
		Color color = default,
		bool follow = false,
		bool loop = true,
		Node parent = null,
		bool mui = false,
		float anim_spd = 1.0f,
		int layer_order = 0,
		int layerOrder = 0,
		Action<Node3D> configureScene = null)
	{
		return SpawnHexCore(
			hex: worldPos,
			sfx: sfx,
			duration: duration,
			xyz_offset: xyz_offset,
			xyz_rotation: xyz_rotation,
			no_duration: no_duration,
			id: id,
			follow: follow,
			mui: mui,
			anim_spd: anim_spd,
			loop: loop,
			scale: scale,
			transitionType: transitionType,
			transitionDuration: transitionDuration,
			color: color,
			isEnemyField: false,
			parent: parent,
			layer_order: layer_order,
			configureScene: configureScene);
	}

	public static bool RemoveSfx(string id, bool immediate = false)
	{
		if (string.IsNullOrWhiteSpace(id)) return false;
		string key = id.Trim();
		if (_activeSfxById.TryGetValue(key, out var list))
		{
			_activeSfxById.Remove(key);
			bool anyRemoved = false;
			var items = list.ToArray();
			foreach (var sfx in items)
			{
				if (GodotObject.IsInstanceValid(sfx) && !sfx.IsQueuedForDeletion())
				{
					sfx.EndEffect(immediate);
					anyRemoved = true;
				}
			}
			return anyRemoved;
		}
		return false;
	}

	public static bool HasSfx(string id) =>
		!string.IsNullOrWhiteSpace(id) && _activeSfxById.TryGetValue(id.Trim(), out var list) && list.Exists(sfx => GodotObject.IsInstanceValid(sfx) && !sfx.IsQueuedForDeletion() && !sfx.IsFinished);

	public static SpecialEffect GetSfx(string id)
	{
		if (string.IsNullOrWhiteSpace(id)) return null;
		if (_activeSfxById.TryGetValue(id.Trim(), out var list))
		{
			return list.Find(sfx => GodotObject.IsInstanceValid(sfx) && !sfx.IsQueuedForDeletion() && !sfx.IsFinished);
		}
		return null;
	}

	public static List<SpecialEffect> GetAllSfx(string id)
	{
		if (string.IsNullOrWhiteSpace(id)) return new List<SpecialEffect>();
		if (_activeSfxById.TryGetValue(id.Trim(), out var list))
		{
			return list.FindAll(sfx => GodotObject.IsInstanceValid(sfx) && !sfx.IsQueuedForDeletion() && !sfx.IsFinished);
		}
		return new List<SpecialEffect>();
	}

	public static void ClearAllSfx(bool immediate = false)
	{
		SfxSimulationManager.Clear();
		var allEffects = new List<SpecialEffect>();
		foreach (var list in _activeSfxById.Values)
		{
			allEffects.AddRange(list);
		}
		_activeSfxById.Clear();
		for (int i = 0; i < allEffects.Count; i++)
		{
			var sfx = allEffects[i];
			if (sfx != null && GodotObject.IsInstanceValid(sfx) && !sfx.IsQueuedForDeletion())
			{
				sfx.EndEffect(immediate);
			}
		}
	}

	public static void OnUnitDied(UnitBase unit)
	{
		if (unit == null || !GodotObject.IsInstanceValid(unit)) return;

		string unitIdPrefix = $"_{unit.GetInstanceId()}";
		var toEnd = new List<SpecialEffect>();
		foreach (var kvp in _activeSfxById)
		{
			if (kvp.Key.Contains(unitIdPrefix))
			{
				toEnd.AddRange(kvp.Value);
			}
		}

		for (int i = 0; i < toEnd.Count; i++)
		{
			var sfx = toEnd[i];
			if (sfx != null && GodotObject.IsInstanceValid(sfx) && !sfx.IsQueuedForDeletion())
			{
				if (sfx is ProjectileEffect proj)
				{
					if (proj.TargetNode == unit) proj.TargetNode = null;
					continue;
				}
				sfx.FollowTarget = false;
				sfx.EndEffect(immediate: false);
			}
		}

		if (Engine.GetMainLoop() is SceneTree tree)
		{
			var nodes = tree.GetNodesInGroup("active_sfx");
			var groupSfx = new List<SpecialEffect>();
			for (int i = 0; i < nodes.Count; i++)
			{
				if (nodes[i] is SpecialEffect sfx && GodotObject.IsInstanceValid(sfx) && !sfx.IsQueuedForDeletion())
				{
					if (sfx is ProjectileEffect proj)
					{
						if (proj.TargetNode == unit) proj.TargetNode = null;
						continue;
					}
					if (sfx.TargetNode == unit || sfx.TargetUnit == unit || sfx.SourceUnit == unit)
					{
						groupSfx.Add(sfx);
					}
				}
			}

			for (int i = 0; i < groupSfx.Count; i++)
			{
				var sfx = groupSfx[i];
				if (sfx != null && GodotObject.IsInstanceValid(sfx) && !sfx.IsQueuedForDeletion())
				{
					sfx.FollowTarget = false;
					sfx.EndEffect(immediate: false);
				}
			}
		}
	}

	private static void RegisterActiveSfx(string id, SpecialEffect effect, bool mui = false)
	{
		if (string.IsNullOrWhiteSpace(id) || effect == null) return;
		string key = id.Trim();
		effect.SfxId = key;
		effect.Mui = mui;

		if (!_activeSfxById.TryGetValue(key, out var list))
		{
			list = new List<SpecialEffect>();
			_activeSfxById[key] = list;
		}

		if (!mui)
		{
			// Non-MUI: retire previous effects with this ID.
			var existingItems = list.ToArray();
			foreach (var existing in existingItems)
			{
				if (GodotObject.IsInstanceValid(existing) && existing != effect && !existing.IsQueuedForDeletion())
				{
					existing.EndEffect();
				}
			}
			list.Clear();
			_activeSfxById[key] = list;
		}

		if (!list.Contains(effect))
		{
			list.Add(effect);
		}

		// Assign (not +=) so pooled instances do not accumulate removal delegates.
		effect.OnFinished = () => UnregisterActiveSfx(effect);
	}

	private static void UnregisterActiveSfx(SpecialEffect effect)
	{
		if (effect == null || string.IsNullOrWhiteSpace(effect.SfxId)) return;
		string key = effect.SfxId.Trim();
		if (!_activeSfxById.TryGetValue(key, out var list)) return;
		list.Remove(effect);
		if (list.Count == 0)
		{
			_activeSfxById.Remove(key);
		}
	}

	public static Vector3 ResolveHexPosition(Variant hex, bool isEnemyField = false, int boardId = 1)
	{
		if (hex.VariantType == Variant.Type.Vector3) return hex.AsVector3();

		int r = 0, c = 0;
		if (hex.VariantType == Variant.Type.Vector2I)
		{
			var v2 = hex.AsVector2I();
			r = v2.X;
			c = v2.Y;
		}
		else if (hex.VariantType == Variant.Type.Int)
		{
			int idx = hex.AsInt32();
			r = idx / 9;
			c = idx % 9;
		}
		else if (hex.VariantType == Variant.Type.Float)
		{
			int fi = (int)hex.AsDouble();
			r = fi / 9;
			c = fi % 9;
		}
		else if (hex.VariantType == Variant.Type.String)
		{
			string str = hex.AsString();
			var parts = str.Split(new[] { ',', ' ', ':', '_' }, StringSplitOptions.RemoveEmptyEntries);
			if (parts.Length >= 2 && int.TryParse(parts[0], out int pr) && int.TryParse(parts[1], out int pc))
			{
				r = pr; c = pc;
			}
			else if (int.TryParse(str, out int pidx))
			{
				r = pidx / 9; c = pidx % 9;
			}
		}

		// 1. Try querying board in PlayerManager
		if (boardId > 0 && PlayerManager.Instance != null)
		{
			var board = PlayerManager.Instance.GetBoard(boardId);
			if (board != null)
			{
				var field = isEnemyField ? board.EnemyHexField : board.PlayerHexField;
				if (field != null && field.HasMethod("get_hex_global_position"))
				{
					return (Vector3)field.Call("get_hex_global_position", r, c);
				}
			}
		}

		// 2. Try querying active HexField in scene tree
		if (Engine.GetMainLoop() is SceneTree tree && tree.CurrentScene != null)
		{
			string fieldName = isEnemyField ? "EnemyHexField" : "PlayerHexField";
			var hexField = tree.CurrentScene.FindChild(fieldName, true, false);
			if (hexField != null && hexField.HasMethod("get_hex_global_position"))
			{
				return (Vector3)hexField.Call("get_hex_global_position", r, c);
			}
		}

		// 3. Pointy-topped hex formula fallback (matches hex_field.gd)
		float hexRadius = 1.4355f;
		float hexGap = 0.18f;
		float colPitch = Mathf.Sqrt(3.0f) * hexRadius + hexGap;
		float rowPitch = colPitch * (Mathf.Sqrt(3.0f) / 2.0f);
		int staggerStep = (r + (isEnemyField ? 1 : 0)) % 2;
		float rowOffsetX = staggerStep * (colPitch * 0.5f);
		float baseRowSpan = (9 - 1) * colPitch;
		float startX = -baseRowSpan * 0.5f - (colPitch * 0.25f);
		float x = startX + c * colPitch + rowOffsetX;
		float totalRowSpan = (4 - 1) * rowPitch;
		float z = isEnemyField ? (totalRowSpan * 0.5f - r * rowPitch) : (-totalRowSpan * 0.5f + r * rowPitch);
		return new Vector3(x, 0.01f, z);
	}

	private static ProjectileEffect SpawnProjectileCore(
		Vector3 startPos,
		Vector3 targetPos,
		string sfx = "proj",
		float speed = 18.0f,
		float arcHeight = 0.0f,
		Node parent = null,
		Node3D targetNode = null,
		Color color = default,
		Vector3 scale = default,
		float scaleX = 0f,
		float scaleY = 0f,
		float scaleZ = 0f,
		bool scaleOnUnit = false,
		SfxUnitRole scaleRole = SfxUnitRole.Target,
		UnitBase scaleUnit = null,
		string transitionType = "fade",
		float transitionDuration = 0.25f,
		Vector3 SFXrotation = default,
		Vector3 rotation = default,
		float rotationX = 0f,
		float rotationY = 0f,
		float rotationZ = 0f,
		Vector3 facingDirection = default,
		Vector3 facing = default,
		float facingX = 0f,
		float facingY = 0f,
		float facingZ = 0f,
		Node3D source = null,
		Node3D sourceNode = null,
		float projectile_speed = 0f,
		float projectileSpeed = 0f,
		float animation_speed = 0f,
		float animationSpeed = 0f,
		float anim_spd = 0f,
		int layer_order = 0,
		int layerOrder = 0,
		float arc_height = 0f,
		float arc = 0f,
		Action<Node3D> configureScene = null,
		bool targetLocked = true,
		string targetAttachment = null,
		string trailSfx = null,
		Vector3 trailSfxScale = default,
		Color trailSfxColor = default,
		StarTrailProfile trailSfxProfile = null,
		StarRayProfile rays = null,
		Color rayColor = default,
		float rayScale = 0f)
	{
		Vector3 effScale = (scale != Vector3.Zero)
			? scale
			: ((scaleX != 0f || scaleY != 0f || scaleZ != 0f)
				? new Vector3(scaleX == 0f ? 1f : scaleX, scaleY == 0f ? 1f : scaleY, scaleZ == 0f ? 1f : scaleZ)
				: Vector3.One);

		Vector3 effRotation = (SFXrotation != Vector3.Zero)
			? SFXrotation
			: ((rotation != Vector3.Zero)
				? rotation
				: new Vector3(rotationX, rotationY, rotationZ));

		Vector3 effFacing = (facingDirection != Vector3.Zero)
			? facingDirection
			: ((facing != Vector3.Zero)
				? facing
				: new Vector3(facingX, facingY, facingZ));

		string name = sfx?.ToLowerInvariant()?.Trim() ?? "proj";
		float effProjSpeed = (projectile_speed > 0f) ? projectile_speed : ((projectileSpeed > 0f) ? projectileSpeed : speed);
		float effAnimSpeed = (animation_speed > 0f) ? animation_speed : ((animationSpeed > 0f) ? animationSpeed : (anim_spd > 0f ? anim_spd : 0f));
		float effArcHeight = (arcHeight > 0f) ? arcHeight : ((arc_height > 0f) ? arc_height : arc);
		int effLayerOrder = (layer_order != 0) ? layer_order : layerOrder;
		Action<Node3D> effConfigureScene = configureScene;
		if (rays != null || rayColor != default || rayScale > 0.001f)
		{
			effConfigureScene = node =>
			{
				configureScene?.Invoke(node);
				ApplyStarRayConfig(node, rays, rayColor, rayScale);
			};
		}

		object attachContext = parent ?? targetNode?.GetParent() ?? source?.GetParent();
		string resolvedScenePath = TryResolveCustomScene(sfx, out string customScenePath) ? customScenePath : "";

		// Always use the real effect class; visuals build lazily when viewed.
		ProjectileEffect proj;
		if (name.Contains("sun_crown") || name.Contains("crown_sphere") || name.Contains("suncrown"))
		{
			proj = Acquire<SunCrownSphereEffect>();
		}
		else if (!string.IsNullOrEmpty(resolvedScenePath))
		{
			var sceneProj = Acquire<SceneProjectileEffect>(resolvedScenePath);
			sceneProj.ScenePath = resolvedScenePath;
			sceneProj.SceneConfigurator = effConfigureScene;
			proj = sceneProj;
		}
		else
		{
			proj = Acquire<ProjectileEffect>();
		}

		// Derive cached 3D bounding-box hitbox from the scene
		proj.ResolvedBaseHitbox = SfxHitbox.ResolveForScene(resolvedScenePath, name);

		proj.TrailSfx = trailSfx ?? "";
		proj.TrailSfxScale = trailSfxScale == Vector3.Zero ? Vector3.One : trailSfxScale;
		proj.TrailSfxColor = trailSfxColor;
		proj.TrailSfxProfile = trailSfxProfile;

		proj.StartPos = startPos;
		proj.TargetPos = targetPos;
		proj.Speed = effProjSpeed;
		proj.ProjectileSpeed = effProjSpeed;
		proj.ArcHeight = effArcHeight;
		proj.TargetNode = targetNode;
		proj.FaceTargetNode = targetNode;
		proj.TargetUnit = targetNode as UnitBase;
		proj.TargetLocked = targetLocked;
		proj.TargetAttachmentName = string.IsNullOrWhiteSpace(targetAttachment) ? "" : targetAttachment.Trim();
		if (source != null || sourceNode != null)
		{
			proj.SourceUnit = (source ?? sourceNode) as UnitBase;
		}
		proj.Duration = 4.0f;
		proj.BaseScale = effScale;
		proj.TransitionType = transitionType;
		proj.TransitionDuration = transitionDuration;

		if (effRotation != Vector3.Zero) proj.SetSFXRotation(effRotation);
		if (effFacing != Vector3.Zero) proj.SetFacingDirection(effFacing);
		if (effAnimSpeed > 0.001f) proj.AnimationSpeed = effAnimSpeed;
		if (effLayerOrder != 0) proj.SetLayerOrder(effLayerOrder);
		if (scaleUnit != null) proj.ScaleUnit = scaleUnit;
		if (scaleOnUnit) proj.SetScaleOnUnit(true, scaleRole);
		if (color != default)
		{
			proj.VisualColor = color;
			if (proj is SceneProjectileEffect sceneProj)
			{
				sceneProj.OverrideColor = color;
			}
		}

		SetInitialTransform(proj, startPos, attachContext);
		if (!AttachToScene(proj, attachContext, allowUnscouted: true))
		{
			ReleaseEffect(proj);
			return null;
		}
		if (proj.IsInsideTree()) proj.GlobalPosition = startPos;
		else proj.Position = startPos;
		proj.SyncPovVisibility();
		return proj;
	}

	private static string[] _dynamicSceneFolders;

	private static string[] GetCustomSceneFolders()
	{
		if (_dynamicSceneFolders != null) return _dynamicSceneFolders;
		var folders = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
		foreach (string dir in MoeChess.Common.DynamicAssetCatalog.DiscoverSubfolders("res://scenes/effects/"))
			folders.Add(dir);
		foreach (string dir in MoeChess.Common.DynamicAssetCatalog.DiscoverSubfolders("res://assets/effects/"))
			folders.Add(dir);
		var arr = new string[folders.Count];
		folders.CopyTo(arr);
		Array.Sort(arr, StringComparer.OrdinalIgnoreCase);
		_dynamicSceneFolders = arr;
		return _dynamicSceneFolders;
	}

	private static readonly System.Collections.Concurrent.ConcurrentDictionary<string, string> _customSceneCache = new();

	public static bool TryResolveCustomScene(string sfx, out string scenePath)
	{
		scenePath = null;
		if (string.IsNullOrWhiteSpace(sfx))
		{
			return false;
		}

		string candidate = sfx.Trim();
		if (_customSceneCache.TryGetValue(candidate, out string cached))
		{
			if (string.IsNullOrEmpty(cached)) return false;
			scenePath = cached;
			return true;
		}

		if (candidate.StartsWith("res://"))
		{
			if (candidate.EndsWith(".tscn") && ResourceLoader.Exists(candidate))
			{
				scenePath = candidate;
				_customSceneCache[candidate] = candidate;
				return true;
			}
			_customSceneCache[candidate] = string.Empty;
			return false;
		}

		string baseName = candidate.EndsWith(".tscn") ? candidate : $"{candidate}.tscn";

		foreach (string folder in GetCustomSceneFolders())
		{
			string testPath = $"{folder}{baseName}";
			if (ResourceLoader.Exists(testPath))
			{
				scenePath = testPath;
				_customSceneCache[candidate] = testPath;
				return true;
			}

			string cleanName = candidate.EndsWith(".tscn") ? candidate.Substring(0, candidate.Length - 5) : candidate;
			string subfolderPath = $"{folder}{cleanName}/{cleanName}.tscn";
			if (ResourceLoader.Exists(subfolderPath))
			{
				scenePath = subfolderPath;
				_customSceneCache[candidate] = subfolderPath;
				return true;
			}
		}

		_customSceneCache[candidate] = string.Empty;
		return false;
	}

	private static void ApplyStarRayConfig(Node3D node, StarRayProfile rays, Color color, float scale)
	{
		if (node is not StarGlowEffect star)
		{
			return;
		}

		if (rays != null)
		{
			star.ApplyRays(rays);
		}

		if (color != default)
		{
			star.SetRayColor(color);
		}

		if (scale > 0.001f)
		{
			star.SetRayScale(scale);
		}
	}

	public static Node3D AttachSfxToNode(
		Node3D host,
		string sfx,
		Vector3 scale = default,
		Color color = default,
		StarTrailProfile profile = null,
		int layerOrder = 0)
	{
		if (host == null || !GodotObject.IsInstanceValid(host) || string.IsNullOrWhiteSpace(sfx))
		{
			return null;
		}

		if (!TryResolveCustomScene(sfx, out string scenePath))
		{
			return null;
		}

		PackedScene scene = LoadCachedScene(scenePath);
		if (scene == null)
		{
			return null;
		}
		Node3D child = scene?.Instantiate<Node3D>();
		if (child == null)
		{
			return null;
		}

		if (child is SpecialEffect effect)
		{
			effect.NoDuration = true;
			effect.AutoFreeOnEnd = false;
			effect.LoopAnimation = true;
			effect.BaseScale = scale == Vector3.Zero ? Vector3.One : scale;
			if (profile != null && effect is StarTrailEffect trail)
			{
				trail.Configure(profile);
			}
			if (color != default)
			{
				effect.ApplyColor(color);
			}
			if (layerOrder != 0)
			{
				effect.SetLayerOrder(layerOrder);
			}
		}
		else if (scale != Vector3.Zero)
		{
			child.Scale = scale;
		}

		host.AddChild(child);
		child.Visible = true;
		return child;
	}

	private static BeamEffect3D SpawnBeamCore(
		Node3D source,
		Node3D target,
		float duration = 0.6f,
		Node parent = null,
		string sourceAttachment = "weapon",
		string targetAttachment = "chest",
		Vector3 scale = default,
		string transitionType = "fade",
		float transitionDuration = 0.25f,
		bool scaleOnUnit = false,
		SfxUnitRole scaleRole = SfxUnitRole.Target,
		UnitBase scaleUnit = null,
		Vector3 facingDirection = default,
		Vector3 facing = default,
		float projectile_speed = 0f,
		float projectileSpeed = 0f,
		float speed = 0f,
		float animation_speed = 0f,
		float animationSpeed = 0f,
		int layer_order = 0,
		int layerOrder = 0,
		string sfx = null,
		Action<Node3D> configureScene = null,
		Vector3 offset = default)
	{
		Vector3 effFacing = (facingDirection != Vector3.Zero) ? facingDirection : facing;
		float effProjSpeed = (projectile_speed > 0f) ? projectile_speed : ((projectileSpeed > 0f) ? projectileSpeed : (speed > 0f ? speed : 0f));
		float effAnimSpeed = (animation_speed > 0f) ? animation_speed : animationSpeed;
		int effLayerOrder = (layer_order != 0) ? layer_order : layerOrder;

		object attachContext = parent ?? source?.GetParent() ?? target?.GetParent();
		string resolvedBeamScene = TryResolveCustomScene(sfx, out string customBeamScene) ? customBeamScene : "";

		// Always use the real beam class; visuals build lazily when viewed.
		BeamEffect3D beam;
		if (!string.IsNullOrEmpty(resolvedBeamScene))
		{
			beam = new SceneBeamEffect
			{
				ScenePath = resolvedBeamScene,
				SceneConfigurator = configureScene
			};
		}
		else
		{
			beam = Acquire<BeamEffect3D>("beam");
			beam.Variant = "beam";
		}

		beam.SourceNode = source;
		beam.TargetNode = target;
		beam.SourceUnit = source as UnitBase;
		beam.TargetUnit = target as UnitBase;
		beam.SourceAttachment = sourceAttachment;
		beam.TargetAttachment = targetAttachment;
		beam.BeamScale3D = (scale == Vector3.Zero) ? Vector3.One : scale;
		beam.BaseScale = (scale == Vector3.Zero) ? Vector3.One : scale;
		beam.ResolvedBaseHitbox = SfxHitbox.ResolveForBeam(resolvedBeamScene, beam.BeamScale3D);
		beam.Duration = duration;
		beam.TransitionType = transitionType;
		beam.TransitionDuration = transitionDuration;
		if (effFacing != Vector3.Zero) beam.SetFacingDirection(effFacing);
		if (effProjSpeed > 0.001f)
		{
			beam.BeamSpeed = effProjSpeed;
			beam.ProjectileSpeed = effProjSpeed;
		}
		if (effAnimSpeed > 0.001f) beam.AnimationSpeed = effAnimSpeed;
		if (effLayerOrder != 0) beam.SetLayerOrder(effLayerOrder);
		if (scaleUnit != null) beam.ScaleUnit = scaleUnit;
		if (scaleOnUnit) beam.SetScaleOnUnit(true, scaleRole);

		if (source is UnitBase srcU) beam.SourcePos = srcU.GetAttachmentWorldPosition(sourceAttachment);
		else if (source != null) beam.SourcePos = (source.IsInsideTree() ? source.GlobalPosition : source.Position) + new Vector3(0, 1.0f, 0);

		if (target is UnitBase tgtU) beam.TargetPos = tgtU.GetAttachmentWorldPosition(targetAttachment);
		else if (target != null) beam.TargetPos = (target.IsInsideTree() ? target.GlobalPosition : target.Position) + new Vector3(0, 1.0f, 0);

		if (offset != Vector3.Zero)
		{
			beam.Offset = offset;
			beam.TargetPos += offset;
		}

		// Prevent point-blank attachments from inverting beam direction
		Vector3 beamDelta = beam.TargetPos - beam.SourcePos;
		if (beamDelta.Length() < 0.5f)
		{
			Vector3 fallbackDir = source != null && source.IsInsideTree()
				? -source.GlobalTransform.Basis.Z
				: Vector3.Forward;
			Vector3 dir = beamDelta.LengthSquared() > 0.001f ? beamDelta.Normalized() : fallbackDir;
			if (dir.LengthSquared() < 0.001f) dir = Vector3.Forward;
			beam.TargetPos = beam.SourcePos + dir * 0.5f;
		}

		SetInitialTransform(beam, beam.SourcePos, attachContext);
		if (!AttachToScene(beam, attachContext, allowUnscouted: true))
		{
			if (beam is SceneBeamEffect) beam.QueueFree();
			else ReleaseEffect(beam);
			return null;
		}
		if (beam.SourcePos != Vector3.Zero && beam.IsInsideTree()) beam.GlobalPosition = beam.SourcePos;
		if (beam is SceneBeamEffect sbe) sbe.UpdateBeamAim();
		beam.SyncPovVisibility();
		return beam;
	}

	private static OrbitalEffect SpawnOrbitalCore(
		Node3D center,
		int count = 3,
		float radius = 1.1f,
		float duration = 2.0f,
		Color color = default,
		Node parent = null,
		Vector3 scale = default,
		string transitionType = "fade_scale",
		float transitionDuration = 0.25f,
		bool scaleOnUnit = false,
		SfxUnitRole scaleRole = SfxUnitRole.Target,
		UnitBase scaleUnit = null,
		float animation_speed = 0f,
		float animationSpeed = 0f,
		int layer_order = 0,
		int layerOrder = 0)
	{
		float effAnimSpeed = (animation_speed > 0f) ? animation_speed : animationSpeed;
		int effLayerOrder = (layer_order != 0) ? layer_order : layerOrder;
		var orb = Acquire<OrbitalEffect>(count.ToString());
		orb.TargetNode = center;
		orb.TargetUnit = center as UnitBase;
		orb.BasisMode = EffectBasisMode.WorldFixed;
		orb.RotateWithUnit = false;
		orb.ElementCount = count;
		orb.Radius = radius;
		orb.Duration = duration;
		orb.BaseScale = (scale == Vector3.Zero) ? Vector3.One : scale;
		orb.TransitionType = transitionType;
		orb.TransitionDuration = transitionDuration;
		if (effAnimSpeed > 0.001f) orb.AnimationSpeed = effAnimSpeed;
		if (effLayerOrder != 0) orb.SetLayerOrder(effLayerOrder);
		if (scaleUnit != null) orb.ScaleUnit = scaleUnit;
		if (scaleOnUnit) orb.SetScaleOnUnit(true, scaleRole);
		if (color != default) orb.ElementColor = color;

		Vector3 centerPos = center is UnitBase cU ? cU.GetAttachmentWorldPosition("chest") : (center != null ? (center.IsInsideTree() ? center.GlobalPosition : center.Position) : Vector3.Zero);
		object attachContext = parent ?? center?.GetParent();
		SetInitialTransform(orb, centerPos, attachContext);
		if (!AttachToScene(orb, attachContext))
		{
			ReleaseEffect(orb);
			return null;
		}
		if (centerPos != Vector3.Zero && orb.IsInsideTree()) orb.GlobalPosition = centerPos;
		orb.SyncPovVisibility();
		return orb;
	}

	private static AuraEffect SpawnAuraCore(
		Node3D target,
		float radius = 1.2f,
		float duration = 3.0f,
		Color color = default,
		Node parent = null,
		Vector3 scale = default,
		string transitionType = "fade_scale",
		float transitionDuration = 0.25f,
		bool scaleOnUnit = false,
		SfxUnitRole scaleRole = SfxUnitRole.Target,
		UnitBase scaleUnit = null,
		float animation_speed = 0f,
		float animationSpeed = 0f,
		int layer_order = 0,
		int layerOrder = 0)
	{
		float effAnimSpeed = (animation_speed > 0f) ? animation_speed : animationSpeed;
		int effLayerOrder = (layer_order != 0) ? layer_order : layerOrder;
		var aura = Acquire<AuraEffect>("procedural");
		aura.CustomScenePath = "";
		aura.TargetNode = target;
		aura.TargetUnit = target as UnitBase;
		aura.BasisMode = EffectBasisMode.WorldFixed;
		aura.RotateWithUnit = false;
		aura.Radius = radius;
		aura.Duration = duration;
		aura.BaseScale = (scale == Vector3.Zero) ? Vector3.One : scale;
		aura.TransitionType = transitionType;
		aura.TransitionDuration = transitionDuration;
		if (effAnimSpeed > 0.001f) aura.AnimationSpeed = effAnimSpeed;
		if (effLayerOrder != 0) aura.SetLayerOrder(effLayerOrder);
		if (scaleUnit != null) aura.ScaleUnit = scaleUnit;
		if (scaleOnUnit) aura.SetScaleOnUnit(true, scaleRole);
		if (color != default) aura.AuraColor = color;

		Vector3 auraPos = target is UnitBase tU ? tU.GetAttachmentWorldPosition("origin") : (target != null ? (target.IsInsideTree() ? target.GlobalPosition : target.Position) : Vector3.Zero);
		object attachContext = parent ?? target?.GetParent();
		SetInitialTransform(aura, auraPos, attachContext);
		if (!AttachToScene(aura, attachContext))
		{
			ReleaseEffect(aura);
			return null;
		}
		if (auraPos != Vector3.Zero && aura.IsInsideTree()) aura.GlobalPosition = auraPos;
		aura.SyncPovVisibility();
		return aura;
	}

	private static SpecialEffect SpawnImpactCore(
		Vector3 position,
		string sfx = "slash",
		Node parent = null,
		Node3D targetNode = null,
		Color color = default,
		Vector3 scale = default,
		float scaleX = 0f,
		float scaleY = 0f,
		float scaleZ = 0f,
		bool scaleOnUnit = false,
		SfxUnitRole scaleRole = SfxUnitRole.Target,
		UnitBase scaleUnit = null,
		string transitionType = "fade_scale",
		float transitionDuration = 0.25f,
		string type = null,
		Vector3 SFXrotation = default,
		Vector3 rotation = default,
		float rotationX = 0f,
		float rotationY = 0f,
		float rotationZ = 0f,
		Vector3 facingDirection = default,
		Vector3 facing = default,
		float facingX = 0f,
		float facingY = 0f,
		float facingZ = 0f,
		Node3D source = null,
		Node3D sourceNode = null,
		float animation_speed = 0f,
		float animationSpeed = 0f,
		float projectile_speed = 0f,
		float projectileSpeed = 0f,
		int layer_order = 0,
		int layerOrder = 0,
		Action<Node3D> configureScene = null,
		string trailSfx = null,
		Vector3 trailSfxScale = default,
		Color trailSfxColor = default,
		StarTrailProfile trailSfxProfile = null,
		StarExplodeProfile impactSfxProfile = null,
		StarRayProfile rays = null,
		Color rayColor = default,
		float rayScale = 0f,
		string attachment = null)
	{
		string effName = !string.IsNullOrWhiteSpace(type) ? type : sfx;
		string name = effName?.ToLowerInvariant()?.Trim() ?? "slash";
		float effAnimSpeed = (animation_speed > 0f) ? animation_speed : animationSpeed;
		float effProjSpeed = (projectile_speed > 0f) ? projectile_speed : projectileSpeed;
		int effLayerOrder = (layer_order != 0) ? layer_order : layerOrder;
		Action<Node3D> effConfigureScene = configureScene;
		if (rays != null || rayColor != default || rayScale > 0.001f)
		{
			effConfigureScene = node =>
			{
				configureScene?.Invoke(node);
				ApplyStarRayConfig(node, rays, rayColor, rayScale);
			};
		}

		Vector3 effScale = (scale != Vector3.Zero)
			? scale
			: ((scaleX != 0f || scaleY != 0f || scaleZ != 0f)
				? new Vector3(scaleX == 0f ? 1f : scaleX, scaleY == 0f ? 1f : scaleY, scaleZ == 0f ? 1f : scaleZ)
				: Vector3.One);

		Vector3 effRotation = (SFXrotation != Vector3.Zero)
			? SFXrotation
			: ((rotation != Vector3.Zero)
				? rotation
				: new Vector3(rotationX, rotationY, rotationZ));

		Vector3 effFacing = (facingDirection != Vector3.Zero)
			? facingDirection
			: ((facing != Vector3.Zero)
				? facing
				: new Vector3(facingX, facingY, facingZ));

		SpecialEffect impact = null;
		bool customScene = false;

		if (name.Contains("plasma"))
		{
			var plm = Acquire<PlasmaImpactEffect>();
			if (color != default) plm.VisualColor = color;
			impact = plm;
		}
		else if (TryResolveCustomScene(effName, out string customScenePath))
		{
			PackedScene scene = LoadCachedScene(customScenePath);
			if (scene != null)
			{
				var inst = scene.Instantiate();
				if (inst is SpecialEffect spEff)
				{
					impact = spEff;
					customScene = true;
				}
				else if (inst is Node3D n3d)
				{
					n3d.QueueFree();
					var aura = Acquire<AuraEffect>(customScenePath);
					aura.CustomScenePath = customScenePath;
					aura.SceneConfigurator = effConfigureScene;
					aura.Duration = 0.5f;
					aura.BaseScale = effScale;
					aura.TransitionType = transitionType;
					aura.TransitionDuration = transitionDuration;
					aura.BasisMode = EffectBasisMode.WorldFixed;
					impact = aura;
					customScene = true;
				}
			}
		}

		if (impact == null)
		{
			string impType = name.Contains("spark") ? "spark" : "slash";
			var ie = Acquire<ImpactEffect>(impType);
			ie.ImpactType = impType;
			impact = ie;
		}

		impact.TargetNode = targetNode;
		impact.FaceTargetNode = targetNode;
		impact.TargetUnit = targetNode as UnitBase;
		if (source != null || sourceNode != null)
		{
			impact.SourceUnit = (source ?? sourceNode) as UnitBase;
		}
		impact.BaseScale = effScale;
		impact.TransitionType = transitionType;
		impact.TransitionDuration = transitionDuration;
		impact.FollowTarget = false;
		impact.BasisMode = EffectBasisMode.WorldFixed;

		if (effRotation != Vector3.Zero) impact.SetSFXRotation(effRotation);
		if (effFacing != Vector3.Zero) impact.SetFacingDirection(effFacing);
		if (effAnimSpeed > 0.001f) impact.AnimationSpeed = effAnimSpeed;
		if (effProjSpeed > 0.001f) impact.ProjectileSpeed = effProjSpeed;
		if (effLayerOrder != 0) impact.SetLayerOrder(effLayerOrder);
		if (scaleUnit != null) impact.ScaleUnit = scaleUnit;
		if (scaleOnUnit) impact.SetScaleOnUnit(true, scaleRole);

		impact.TrailSfx = trailSfx ?? "";
		impact.TrailSfxScale = trailSfxScale == Vector3.Zero ? Vector3.One : trailSfxScale;
		impact.TrailSfxColor = trailSfxColor;
		impact.TrailSfxProfile = trailSfxProfile;

		if (customScene)
		{
			effConfigureScene?.Invoke(impact);

			if (impactSfxProfile != null && impact is StarExplodeEffect explode)
			{
				explode.Configure(impactSfxProfile);
			}

			if (color != default)
			{
				impact.ApplyColor(color);
			}

			impact.AutoFreeOnEnd = true;
			// Self-terminating impacts use NoDuration; AuraEffect needs Duration.
			if (impact is not AuraEffect)
			{
				impact.NoDuration = true;
			}
			impact.EndOnTargetDeath = false;
			impact.TransitionType = transitionType;
			impact.TransitionDuration = transitionDuration;
		}

		if (!string.IsNullOrWhiteSpace(attachment))
		{
			impact.AttachmentName = attachment.Trim();
		}

		Node targetParent = parent ?? targetNode?.GetParent() ?? source?.GetParent();
		SetInitialTransform(impact, position, targetParent);
		if (!AttachToScene(impact, targetParent))
		{
			ReleaseEffect(impact);
			return null;
		}
		if (impact.IsInsideTree())
		{
			impact.GlobalPosition = position;
			impact.ForceUpdateTransform();
		}
		if (impact is StarExplodeEffect starExplode)
		{
			starExplode.Trigger();
			impact.SyncPovVisibility();
		}
		else
		{
			impact.SyncPovVisibility();
		}

		return impact;
	}

	private static SpecialEffect SpawnAttachedCore(
		string sfxName,
		Node3D source,
		Node3D target,
		float duration = 1.0f,
		Node parent = null,
		string sourceAttachment = "weapon",
		string targetAttachment = "chest",
		Vector3 scale = default,
		string transitionType = "fade_scale",
		float transitionDuration = 0.25f,
		bool scaleOnUnit = false,
		SfxUnitRole scaleRole = SfxUnitRole.Target,
		UnitBase scaleUnit = null,
		Vector3 SFXrotation = default,
		Vector3 rotation = default,
		float rotationX = 0f,
		float rotationY = 0f,
		float rotationZ = 0f,
		Vector3 facingDirection = default,
		Vector3 facing = default,
		float animation_speed = 0f,
		float animationSpeed = 0f,
		float anim_spd = 0f,
		float projectile_speed = 0f,
		float projectileSpeed = 0f,
		float speed = 0f,
		int layer_order = 0,
		int layerOrder = 0,
		float arcHeight = 0f,
		float arc_height = 0f,
		float arc = 0f,
		bool targetLocked = true,
		string trailSfx = null,
		Vector3 trailSfxScale = default,
		Color trailSfxColor = default,
		StarTrailProfile trailSfxProfile = null,
		StarExplodeProfile impactSfxProfile = null,
		StarRayProfile rays = null,
		Color rayColor = default,
		float rayScale = 0f,
		Vector3? initialWorldPos = null,
		bool rotateWithUnit = false,
		bool rotate_with_unit = false,
		Action<Node3D> configureScene = null)
	{
		if (string.IsNullOrWhiteSpace(sfxName)) return null;

		bool effRotateWithUnit = rotateWithUnit || rotate_with_unit;
		string name = sfxName.ToLowerInvariant().Trim();
		Vector3 effScale = (scale == Vector3.Zero) ? Vector3.One : scale;
		Vector3 effRotation = (SFXrotation != Vector3.Zero)
			? SFXrotation
			: ((rotation != Vector3.Zero)
				? rotation
				: new Vector3(rotationX, rotationY, rotationZ));
		Vector3 effFacing = (facingDirection != Vector3.Zero) ? facingDirection : facing;
		float effProjSpeed = (projectile_speed > 0f) ? projectile_speed : ((projectileSpeed > 0f) ? projectileSpeed : (speed > 0f ? speed : 0f));
		float effAnimSpeed = (animation_speed > 0f) ? animation_speed : ((animationSpeed > 0f) ? animationSpeed : (anim_spd > 0f ? anim_spd : 0f));
		float effArcHeight = (arcHeight > 0f) ? arcHeight : ((arc_height > 0f) ? arc_height : arc);
		int effLayerOrder = (layer_order != 0) ? layer_order : layerOrder;
		SpecialEffect effect = null;

		if (name.Contains("beam"))
		{
			string beamTrans = transitionType == "fade_scale" ? "fade" : transitionType;
			effect = SpawnBeamCore(source, target, duration, parent, sourceAttachment, targetAttachment, effScale, beamTrans, transitionDuration, scaleOnUnit, scaleRole, scaleUnit, facingDirection: effFacing, projectile_speed: effProjSpeed, animation_speed: effAnimSpeed, layer_order: effLayerOrder, sfx: name, configureScene: configureScene);
		}
		else if (name.Contains("orbital"))
		{
			Color c = name.Contains("dark") ? new Color(0.7f, 0.1f, 0.9f) : new Color(0.4f, 0.8f, 1.0f);
			effect = SpawnOrbitalCore(source ?? target, 3, 1.2f, duration, c, parent, effScale, transitionType, transitionDuration, scaleOnUnit, scaleRole, scaleUnit, animation_speed: effAnimSpeed, layer_order: effLayerOrder);
		}
		else if (name.Contains("circle") || name.Contains("geometric"))
		{
			Vector3 originPos = initialWorldPos ?? (source is UnitBase sU ? sU.GetAttachmentWorldPosition(sourceAttachment) : (source != null ? (source.IsInsideTree() ? source.GlobalPosition : source.Position) : (target != null ? (target.IsInsideTree() ? target.GlobalPosition : target.Position) : Vector3.Zero)));
			const string circleScene = "res://scenes/effects/circle_geometric.tscn";
			var aura = Acquire<AuraEffect>(circleScene);
			aura.CustomScenePath = circleScene;
			aura.SceneConfigurator = configureScene;
			aura.TargetNode = source ?? target;
			aura.TargetUnit = (source as UnitBase) ?? (target as UnitBase);
			bool hasDistinctAimTarget = target != null && target != source;
			aura.FaceTargetNode = hasDistinctAimTarget ? target : null;
			aura.AttachmentName = sourceAttachment;
			aura.Duration = duration;
			aura.BaseScale = effScale;
			aura.TransitionType = transitionType;
			aura.TransitionDuration = transitionDuration;
			aura.BasisMode = hasDistinctAimTarget
				? EffectBasisMode.AimAtTarget
				: (effRotateWithUnit ? EffectBasisMode.HostMatching : EffectBasisMode.WorldFixed);
			aura.RotateWithUnit = effRotateWithUnit;
			if (effRotation != Vector3.Zero) aura.SetSFXRotation(effRotation);
			if (effAnimSpeed > 0.001f) aura.AnimationSpeed = effAnimSpeed;
			if (effLayerOrder != 0) aura.SetLayerOrder(effLayerOrder);
			object attachContext = parent ?? source?.GetParent() ?? target?.GetParent();
			SetInitialTransform(aura, originPos, attachContext);
			if (!AttachToScene(aura, attachContext))
			{
				ReleaseEffect(aura);
				return null;
			}
			if (aura.IsInsideTree()) aura.GlobalPosition = originPos;
			if (target != null)
			{
				Vector3 targetPos = target is UnitBase tU ? tU.GetAttachmentWorldPosition(targetAttachment) : (target.IsInsideTree() ? target.GlobalPosition : target.Position);
				Vector3 lookDir = targetPos - originPos;
				if (lookDir.LengthSquared() > 0.0001f)
				{
					aura.ApplyFacingDirection(lookDir);
				}
			}
			if (aura.IsInsideTree())
			{
				aura.SnapToAttachment();
				aura.ForceUpdateTransform();
			}
			effect = aura;
		}
		else
		{
			// Check scene cache first to prevent repeated disk I/O
			PackedScene cachedScene = null;
			if (TryResolveCustomScene(name, out string directScene))
			{
				cachedScene = LoadCachedScene(directScene);
			}
			else
			{
				_negativeSceneCache.Add(name);
			}

			if (cachedScene != null)
			{
				Node3D primaryNode = source ?? target;
				bool hasDistinctAimTarget = target != null && target != source && target != primaryNode;
				EffectBasisMode bMode = (name.Contains("shield") || name.Contains("buff"))
					? EffectBasisMode.HostMatching
					: (hasDistinctAimTarget ? EffectBasisMode.AimAtTarget : (effRotateWithUnit ? EffectBasisMode.HostMatching : EffectBasisMode.WorldFixed));

				string effectiveAttachment = !string.IsNullOrEmpty(sourceAttachment) && sourceAttachment != "chest"
					? sourceAttachment
					: targetAttachment;
				Vector3 originPos = initialWorldPos ?? (primaryNode is UnitBase pU ? pU.GetAttachmentWorldPosition(effectiveAttachment) : (primaryNode != null ? (primaryNode.IsInsideTree() ? primaryNode.GlobalPosition : primaryNode.Position) : Vector3.Zero));
				var aura = Acquire<AuraEffect>(cachedScene.ResourcePath);
				aura.CustomScenePath = cachedScene.ResourcePath;
				aura.SceneConfigurator = configureScene;
				aura.TargetNode = primaryNode;
				aura.TargetUnit = primaryNode as UnitBase;
				aura.FaceTargetNode = (bMode == EffectBasisMode.HostMatching || !hasDistinctAimTarget) ? null : target;
				aura.AttachmentName = effectiveAttachment;
				aura.Duration = duration;
				aura.BaseScale = effScale;
				aura.TransitionType = transitionType;
				aura.TransitionDuration = transitionDuration;
				aura.BasisMode = bMode;
				aura.RotateWithUnit = effRotateWithUnit;
				if (effRotation != Vector3.Zero) aura.SetSFXRotation(effRotation);
				if (effAnimSpeed > 0.001f) aura.AnimationSpeed = effAnimSpeed;
				if (effLayerOrder != 0) aura.SetLayerOrder(effLayerOrder);
				object attachContext = parent ?? source?.GetParent() ?? target?.GetParent();
				SetInitialTransform(aura, originPos, attachContext);
				if (!AttachToScene(aura, attachContext))
				{
					ReleaseEffect(aura);
					return null;
				}
				if (aura.IsInsideTree()) aura.GlobalPosition = originPos;
				if (bMode == EffectBasisMode.HostMatching && primaryNode != null)
				{
					if (effRotateWithUnit && primaryNode.IsInsideTree() && aura.IsInsideTree())
					{
						aura.GlobalRotation = primaryNode.GlobalRotation;
					}
				}
				else if (bMode == EffectBasisMode.AimAtTarget && target != null)
				{
					Vector3 targetPos = target is UnitBase tU ? tU.GetAttachmentWorldPosition(targetAttachment) : (target.IsInsideTree() ? target.GlobalPosition : target.Position);
					Vector3 lookDir = targetPos - originPos;
					if (lookDir.LengthSquared() > 0.0001f)
					{
						aura.ApplyFacingDirection(lookDir);
					}
				}
				if (aura.IsInsideTree())
				{
					aura.SnapToAttachment();
					aura.ForceUpdateTransform();
				}
				effect = aura;
			}
			else if (name.Contains("aura"))
			{
				Color c = name.Contains("frost") ? new Color(0.3f, 0.7f, 1.0f) : new Color(0.9f, 0.4f, 1.0f);
				effect = SpawnAuraCore(source ?? target, 1.3f, duration, c, parent, effScale, transitionType, transitionDuration, scaleOnUnit, scaleRole, scaleUnit, animation_speed: effAnimSpeed, layer_order: effLayerOrder);
			}
			else if (name.Contains("sun_crown") || name.Contains("crown_sphere") || name.Contains("suncrown"))
			{
				Vector3 start = source is UnitBase sU ? sU.GetAttachmentWorldPosition(sourceAttachment) : (source != null ? (source.IsInsideTree() ? source.GlobalPosition : source.Position) + Vector3.Up : Vector3.Zero);
				Vector3 end = target is UnitBase tU ? tU.GetAttachmentWorldPosition(targetAttachment) : (target != null ? (target.IsInsideTree() ? target.GlobalPosition : target.Position) + Vector3.Up : start + Vector3.Forward);
				effect = SpawnProjectileCore(start, end, "sun_crown", effProjSpeed > 0.001f ? effProjSpeed : 18.0f, effArcHeight, parent, target, default, effScale, 0f, 0f, 0f, scaleOnUnit, scaleRole, scaleUnit, transitionType, transitionDuration, SFXrotation: effRotation, facingDirection: effFacing, source: source, projectile_speed: effProjSpeed, animation_speed: effAnimSpeed, layer_order: effLayerOrder, targetLocked: targetLocked, targetAttachment: targetAttachment, trailSfx: trailSfx, trailSfxScale: trailSfxScale, trailSfxColor: trailSfxColor, trailSfxProfile: trailSfxProfile, rays: rays, rayColor: rayColor, rayScale: rayScale);
			}
			else if (name.Contains("plasma"))
			{
				Vector3 pPos = target is UnitBase plmUnit
					? plmUnit.GetAttachmentWorldPosition(targetAttachment)
					: (target != null ? (target.IsInsideTree() ? target.GlobalPosition : target.Position) + Vector3.Up : (source != null ? (source.IsInsideTree() ? source.GlobalPosition : source.Position) + Vector3.Up : Vector3.Zero));
				effect = SpawnImpactCore(pPos, "plasma", parent, target, default, effScale, 0f, 0f, 0f, scaleOnUnit, scaleRole, scaleUnit, transitionType, transitionDuration, SFXrotation: effRotation, facingDirection: effFacing, source: source, animation_speed: effAnimSpeed, projectile_speed: effProjSpeed, layer_order: effLayerOrder, trailSfx: trailSfx, trailSfxScale: trailSfxScale, trailSfxColor: trailSfxColor, trailSfxProfile: trailSfxProfile, impactSfxProfile: impactSfxProfile, rays: rays, rayColor: rayColor, rayScale: rayScale, attachment: targetAttachment);
			}
			else if (name.Contains("proj"))
			{
				Vector3 start = source is UnitBase sU ? sU.GetAttachmentWorldPosition(sourceAttachment) : (source != null ? (source.IsInsideTree() ? source.GlobalPosition : source.Position) + Vector3.Up : Vector3.Zero);
				Vector3 end = target is UnitBase tU ? tU.GetAttachmentWorldPosition(targetAttachment) : (target != null ? (target.IsInsideTree() ? target.GlobalPosition : target.Position) + Vector3.Up : start + Vector3.Forward);
				effect = SpawnProjectileCore(start, end, name, effProjSpeed > 0.001f ? effProjSpeed : 18.0f, effArcHeight, parent, target, default, effScale, 0f, 0f, 0f, scaleOnUnit, scaleRole, scaleUnit, transitionType, transitionDuration, SFXrotation: effRotation, facingDirection: effFacing, source: source, projectile_speed: effProjSpeed, animation_speed: effAnimSpeed, layer_order: effLayerOrder, targetLocked: targetLocked, targetAttachment: targetAttachment, trailSfx: trailSfx, trailSfxScale: trailSfxScale, trailSfxColor: trailSfxColor, trailSfxProfile: trailSfxProfile, rays: rays, rayColor: rayColor, rayScale: rayScale);
			}
			else
			{
				// Impact / Slash / Spark
				string effectiveAttachment = !string.IsNullOrEmpty(sourceAttachment) && sourceAttachment != "chest"
					? sourceAttachment
					: targetAttachment;
				Vector3 pos = initialWorldPos ?? (target is UnitBase tgtUnit
					? tgtUnit.GetAttachmentWorldPosition(effectiveAttachment)
					: (target != null ? (target.IsInsideTree() ? target.GlobalPosition : target.Position) + Vector3.Up : (source != null ? (source.IsInsideTree() ? source.GlobalPosition : source.Position) + Vector3.Up : Vector3.Zero)));

				string impType = name.Contains("spark") ? "spark" : "slash";
				var impact = SpawnImpactCore(pos, impType, parent, target, default, effScale, 0f, 0f, 0f, scaleOnUnit, scaleRole, scaleUnit, transitionType, transitionDuration, SFXrotation: effRotation, facingDirection: effFacing, source: source, animation_speed: effAnimSpeed, projectile_speed: effProjSpeed, layer_order: effLayerOrder, configureScene: configureScene, trailSfx: trailSfx, trailSfxScale: trailSfxScale, trailSfxColor: trailSfxColor, trailSfxProfile: trailSfxProfile, impactSfxProfile: impactSfxProfile, rays: rays, rayColor: rayColor, rayScale: rayScale, attachment: effectiveAttachment);
				if (impact != null && effFacing == Vector3.Zero && effRotation == Vector3.Zero && source != null)
				{
					Vector3 srcPos = source.IsInsideTree() ? source.GlobalPosition : source.Position;
					Vector3 lookDir = srcPos - pos;
					lookDir.Y = 0f;
					if (lookDir.LengthSquared() > 0.001f)
					{
						impact.ApplyFacingDirection(lookDir);
					}
				}
				effect = impact;
			}
		}

		if (effect != null)
		{
			effect.TargetLocked = targetLocked;
			effect.TrailSfx = trailSfx ?? "";
			effect.TrailSfxScale = trailSfxScale == Vector3.Zero ? Vector3.One : trailSfxScale;
			effect.TrailSfxColor = trailSfxColor;
			effect.TrailSfxProfile = trailSfxProfile;
			effect.ConfigureSubSfx();
			if (effFacing != Vector3.Zero) effect.SetFacingDirection(effFacing);
			if (effRotation != Vector3.Zero) effect.SetSFXRotation(effRotation);
			if (source is UnitBase srcUnit) effect.SourceUnit = srcUnit;
			if (target is UnitBase tgtUnit) effect.TargetUnit = tgtUnit;
			bool hasDistinctAimTarget = target != null && target != source && target != effect.TargetNode;
			if (hasDistinctAimTarget && effect.FaceTargetNode == null && effect.BasisMode != EffectBasisMode.HostMatching) effect.FaceTargetNode = target;
			if (scaleUnit != null) effect.ScaleUnit = scaleUnit;
			if (scaleOnUnit) effect.SetScaleOnUnit(true, scaleRole);
			if (effAnimSpeed > 0.001f) effect.AnimationSpeed = effAnimSpeed;
			if (effProjSpeed > 0.001f) effect.ProjectileSpeed = effProjSpeed;
			if (effLayerOrder != 0) effect.SetLayerOrder(effLayerOrder);
			effect.RotateWithUnit = effRotateWithUnit;
			effect.SyncPovVisibility();
		}

		return effect;
	}

	// Gracefully ends combat VFX; projectiles finish flight, loops fade.
	public static void FinishCombatSfx(SceneTree tree, bool holdRoundAuras = false)
	{
		if (tree == null) return;

		var registered = new List<SpecialEffect>();
		foreach (var list in _activeSfxById.Values)
		{
			registered.AddRange(list);
		}
		_activeSfxById.Clear();

		for (int i = 0; i < registered.Count; i++)
		{
			var sfx = registered[i];
			if (sfx != null && GodotObject.IsInstanceValid(sfx) && !sfx.IsQueuedForDeletion() && !sfx.IsFinished)
			{
				if (holdRoundAuras && sfx.HoldRoundAura) continue;
				if (sfx is ProjectileEffect proj)
				{
					proj.TargetNode = null;
					if (holdRoundAuras) proj.EndEffect(immediate: false);
				}
				else
				{
					sfx.FollowTarget = false;
					sfx.EndEffect(immediate: false);
				}
			}
		}

		var nodes = tree.GetNodesInGroup("active_sfx");
		for (int i = 0; i < nodes.Count; i++)
		{
			var node = nodes[i];
			if (node == null || !GodotObject.IsInstanceValid(node) || node.IsQueuedForDeletion()) continue;
			if (holdRoundAuras && node is SpecialEffect { HoldRoundAura: true }) continue;

			if (node is ProjectileEffect proj)
			{
				if (!proj.IsFinished)
				{
					proj.TargetNode = null;
					if (holdRoundAuras) proj.EndEffect(immediate: false);
				}
			}
			else if (node is SpecialEffect sfx)
			{
				if (!sfx.IsFinished)
				{
					sfx.FollowTarget = false;
					sfx.EndEffect(immediate: false);
				}
			}
		}
	}

	public static void ClearAll(SceneTree tree)
	{
		ClearAllSfx(true);
		SfxSimulationManager.Clear();

		if (tree == null) return;

		var nodes = tree.GetNodesInGroup("active_sfx");
		foreach (Node n in nodes)
		{
			if (n == null || !GodotObject.IsInstanceValid(n) || n.IsQueuedForDeletion()) continue;

			if (n is SpecialEffect sfx)
			{
				sfx.EndEffect(true);
			}
			else
			{
				n.QueueFree();
			}
		}

		if (tree.CurrentScene != null && GodotObject.IsInstanceValid(tree.CurrentScene))
		{
			ClearAllSfxRecursive(tree.CurrentScene);
		}
	}

	private static void ClearAllSfxRecursive(Node node)
	{
		if (node == null || !GodotObject.IsInstanceValid(node)) return;

		for (int i = node.GetChildCount() - 1; i >= 0; i--)
		{
			var child = node.GetChild(i);
			if (child is SpecialEffect sfx)
			{
				sfx.EndEffect(true);
			}
			else if (child is CombatProjectile proj)
			{
				proj.QueueFree();
			}
			else if (child.GetChildCount() > 0)
			{
				ClearAllSfxRecursive(child);
			}
		}
	}

	private static int GetBoardIdFromContext(object obj)
	{
		if (obj is UnitBase ub && ub.BoardId > 0) return ub.BoardId;
		if (obj is MoeChess.Players.PlayerBoard pb && pb.BoardId > 0) return pb.BoardId;
		if (obj is Node n && GodotObject.IsInstanceValid(n))
		{
			Node curr = n;
			while (curr != null)
			{
				if (curr is MoeChess.Players.PlayerBoard b && b.BoardId > 0)
					return b.BoardId;
				if (curr is UnitBase u && u.BoardId > 0)
					return u.BoardId;
				curr = curr.GetParent();
			}
		}
		return -1;
	}

	private static bool IsUnscoutedBoardEffect(Node3D source, Node3D target, object context = null)
	{
		var pm = PlayerManager.Instance;
		if (pm == null) return false;

		int bId = GetBoardIdFromContext(source);
		if (bId <= 0) bId = GetBoardIdFromContext(target);
		if (bId <= 0) bId = GetBoardIdFromContext(context);

		if (bId > 0)
		{
			int activeBoardId = pm.GetActiveBoardForScouting(pm.CurrentScoutedPlayerId);
			if (bId != activeBoardId)
			{
				return true;
			}
		}
		return false;
	}

	private static void SetInitialTransform(Node3D node, Vector3 worldPos, object context)
	{
		if (node == null) return;
		node.Visible = false;

		if (context is Node3D p3d && GodotObject.IsInstanceValid(p3d) && p3d.IsInsideTree())
		{
			node.Position = p3d.ToLocal(worldPos);
		}
		else
		{
			node.Position = worldPos;
		}
	}

	private static bool AttachToScene(Node node, object context, bool allowUnscouted = false)
	{
		if (node == null) return false;

		if (!allowUnscouted)
		{
			int bId = GetBoardIdFromContext(context);
			if (bId > 0 && PlayerManager.Instance != null)
			{
				int activeBoardId = PlayerManager.Instance.GetActiveBoardForScouting(PlayerManager.Instance.CurrentScoutedPlayerId);
				if (bId != activeBoardId)
				{
					if (node is SpecialEffect effect)
					{
						ReleaseEffect(effect);
					}
					else
					{
						node.QueueFree();
					}
					return false;
				}
			}
		}

		if (node is CanvasItem ci) ci.Visible = false;
		else if (node is Node3D n3d) n3d.Visible = false;

		if (context is Node n && GodotObject.IsInstanceValid(n))
		{
			if (n.IsInsideTree())
			{
				n.AddChild(node);
				return true;
			}
		}

		if (Engine.GetMainLoop() is SceneTree tree)
		{
			if (tree.CurrentScene != null)
			{
				tree.CurrentScene.AddChild(node);
				return true;
			}
			if (tree.Root != null)
			{
				tree.Root.AddChild(node);
				return true;
			}
		}

		return false;
	}

	// SFX OPTIONS ROUTING & SPAWNING

	public static SpecialEffect SpawnSfx(SfxOptions options)
	{
		if (options == null || string.IsNullOrWhiteSpace(options.Sfx)) return null;

		SfxRoute route = options.Route;
		if (route == SfxRoute.Auto)
		{
			string name = options.Sfx.ToLowerInvariant().Trim();
			if (IsProjectileName(name)) return SpawnProjectile(options);
			if (name.Contains("beam")) return SpawnBeam(options);
			if (IsUnscoutedBoardEffect(options.Source, options.Target, options.Parent))
			{
				return null;
			}
			route = ResolveRoute(options, name);
		}
		else if (IsUnscoutedBoardEffect(options.Source, options.Target, options.Parent))
		{
			return null;
		}

		if ((route == SfxRoute.Aura || route == SfxRoute.Orbital)
			&& options.Source == null
			&& options.Target == null)
		{
			if (options.Hex != null) route = SfxRoute.Hex;
			else if (options.Position != null) route = SfxRoute.World;
		}

		return route switch
		{
			SfxRoute.Unit => SpawnUnit(options),
			SfxRoute.Hex => SpawnHex(options),
			SfxRoute.World => SpawnWorld(options),
			SfxRoute.Impact => SpawnImpactRoute(options),
			SfxRoute.Aura => SpawnAuraRoute(options),
			SfxRoute.Orbital => SpawnOrbitalRoute(options),
			_ => null
		};
	}

	public static ProjectileEffect SpawnProjectile(SfxOptions options)
	{
		if (options == null || string.IsNullOrWhiteSpace(options.Sfx)) return null;

		string targetAttachment = options.TargetAttachment;
		if (string.IsNullOrWhiteSpace(targetAttachment) && options.Target is UnitBase && !options.TargetPosition.HasValue)
		{
			targetAttachment = "chest";
		}

		Vector3? startOpt = options.StartPosition
			?? ResolveAttachment(options.Source, options.SourceAttachment ?? "weapon")
			?? (options.Source != null ? (Vector3?)(options.Source.IsInsideTree() ? options.Source.GlobalPosition + Vector3.Up : options.Source.Position + Vector3.Up) : null)
			?? options.Position;
		Vector3 start = startOpt ?? Vector3.Zero;

		Vector3? endOpt = options.TargetPosition
			?? ResolveAttachment(options.Target, targetAttachment ?? "chest")
			?? (options.Target != null ? (Vector3?)(options.Target.IsInsideTree() ? options.Target.GlobalPosition + Vector3.Up : options.Target.Position + Vector3.Up) : null)
			?? options.Position;
		Vector3 end = endOpt ?? (start + Vector3.Forward);

		Vector3? effFacing = options.FacingDirection;
		SfxOptions postOptions = options;
		if (options.SpawnOffset.HasValue)
		{
			options.SpawnOffset.Value.Resolve(options.Source ?? options.Target, out Vector3 relOffset, out Vector3 relFacing);
			start += relOffset;
			if (options.SpawnOffset.Value.AutoOrient && !effFacing.HasValue)
			{
				effFacing = relFacing;
			}
			postOptions = options with { SpawnOffset = null, FacingDirection = effFacing };
		}

		var effect = SpawnProjectileCore(
			startPos: start,
			targetPos: end,
			sfx: options.Sfx,
			speed: options.ProjectileSpeed ?? 18.0f,
			arcHeight: options.ArcHeight ?? 0.0f,
			parent: options.Parent,
			targetNode: options.Target,
			color: options.Color ?? default,
			scale: options.Scale ?? Vector3.One,
			scaleOnUnit: options.ScaleOnUnit ?? false,
			scaleRole: options.ScaleRole,
			scaleUnit: options.ScaleUnit,
			transitionType: options.TransitionType ?? "fade",
			transitionDuration: options.TransitionDuration ?? 0.25f,
			SFXrotation: options.SfxRotation ?? Vector3.Zero,
			facingDirection: effFacing ?? Vector3.Zero,
			source: options.Source,
			projectile_speed: options.ProjectileSpeed ?? 0f,
			animation_speed: options.AnimationSpeed ?? 0f,
			layer_order: options.LayerOrder ?? 0,
			configureScene: options.ConfigureScene,
			targetLocked: options.TargetLocked ?? true,
			targetAttachment: targetAttachment,
			trailSfx: options.TrailSfx,
			trailSfxScale: options.TrailSfxScale ?? Vector3.One,
			trailSfxColor: options.TrailSfxColor ?? default,
			trailSfxProfile: options.TrailSfxProfile,
			rays: options.RayProfile,
			rayColor: options.RayColor ?? default,
			rayScale: options.RayScale ?? 0f);

		return (ProjectileEffect)ApplyPostSpawn(effect, postOptions, true);
	}

	public static BeamEffect3D SpawnBeam(SfxOptions options)
	{
		if (options == null || string.IsNullOrWhiteSpace(options.Sfx)) return null;

		Node3D source = options.Source ?? options.Target;
		Node3D target = options.Target ?? options.Source;
		if (source == null || target == null) return null;

		var effect = SpawnBeamCore(
			source: source,
			target: target,
			duration: options.Duration ?? 0.6f,
			sfx: options.Sfx,
			configureScene: options.ConfigureScene,
			parent: options.Parent,
			sourceAttachment: options.SourceAttachment ?? "weapon",
			targetAttachment: options.TargetAttachment ?? "chest",
			scale: options.Scale ?? Vector3.One,
			transitionType: options.TransitionType ?? "fade",
			transitionDuration: options.TransitionDuration ?? 0.25f,
			scaleOnUnit: options.ScaleOnUnit ?? false,
			scaleRole: options.ScaleRole,
			scaleUnit: options.ScaleUnit,
			facingDirection: options.FacingDirection ?? Vector3.Zero,
			projectile_speed: options.ProjectileSpeed ?? 0f,
			animation_speed: options.AnimationSpeed ?? 0f,
			layer_order: options.LayerOrder ?? 0,
			offset: options.Offset ?? Vector3.Zero);

		SfxOptions postOptions = options;
		if (effect != null && options.SpawnOffset.HasValue)
		{
			options.SpawnOffset.Value.Resolve(source, out Vector3 relOffset, out _);
			effect.SourcePos += relOffset;
			postOptions = options with { SpawnOffset = null };
		}

		return (BeamEffect3D)ApplyPostSpawn(effect, postOptions, true);
	}

	private static bool IsBurstOrImpactSfxName(string sfx)
	{
		if (string.IsNullOrWhiteSpace(sfx)) return false;
		string n = sfx.ToLowerInvariant();
		return n.Contains("impact") || n.Contains("hit") || n.Contains("burst")
			|| n.Contains("strike") || n.Contains("explosion") || n.Contains("slash")
			|| n.Contains("spark") || n.Contains("nova");
	}

	private static SpecialEffect SpawnUnit(SfxOptions options)
	{
		Node3D anchor = options.Source ?? options.Target;
		if (anchor == null) return null;

		bool isBurst = IsBurstOrImpactSfxName(options.Sfx);
		string effTransition = options.TransitionType ?? (isBurst ? "none" : "fade_scale");

		var effect = SpawnUnitCore(
			anchor,
			options.Sfx,
			options.Attachment ?? "chest",
			options.Duration ?? 1.0f,
			options.Offset ?? Vector3.Zero,
			options.SfxRotation ?? Vector3.Zero,
			options.NoDuration ?? false,
			options.Id,
			options.Follow ?? !isBurst,
			options.Mui ?? false,
			options.AnimationSpeed ?? 1.0f,
			options.Loop ?? !isBurst,
			options.Scale ?? Vector3.One,
			effTransition,
			options.TransitionDuration ?? 0.25f,
			options.Target,
			options.Color ?? default,
			options.Parent,
			options.ScaleOnUnit ?? false,
			options.ScaleRole,
			options.ScaleUnit,
			options.FacingDirection ?? Vector3.Zero,
			animation_speed: 0f,
			projectile_speed: options.ProjectileSpeed ?? 0f,
			layer_order: options.LayerOrder ?? 0,
			targetAttachment: options.TargetAttachment ?? "chest",
			rotateWithUnit: options.RotateWithUnit,
			configureScene: options.ConfigureScene);

		if (effect != null && isBurst)
		{
			effect.EndOnTargetDeath = false;
		}

		return ApplyPostSpawn(effect, options, false);
	}

	private static SpecialEffect SpawnHex(SfxOptions options)
	{
		if (options.Hex == null) return null;

		Vector3 effOffset = options.Offset ?? Vector3.Zero;
		SfxOptions postOptions = options;
		if (options.SpawnOffset.HasValue)
		{
			options.SpawnOffset.Value.Resolve(options.Source ?? options.Target, out Vector3 relOffset, out Vector3 relFacing);
			effOffset += relOffset;
			postOptions = options with
			{
				SpawnOffset = null,
				FacingDirection = options.FacingDirection ?? (options.SpawnOffset.Value.AutoOrient ? relFacing : null)
			};
		}

		var effect = SpawnHexCore(
			options.Hex.Value,
			options.Sfx,
			options.Duration ?? 1.0f,
			effOffset,
			options.SfxRotation ?? Vector3.Zero,
			options.NoDuration ?? false,
			options.Id,
			options.Follow ?? false,
			options.Mui ?? false,
			options.AnimationSpeed ?? 1.0f,
			options.Loop ?? true,
			options.Scale ?? Vector3.One,
			options.TransitionType ?? "fade_scale",
			options.TransitionDuration ?? 0.25f,
			options.Color ?? default,
			options.IsEnemyField ?? false,
			options.Parent,
			options.LayerOrder ?? 0,
			configureScene: options.ConfigureScene);

		return ApplyPostSpawn(effect, postOptions, false);
	}

	private static SpecialEffect SpawnWorld(SfxOptions options)
	{
		if (options.Position == null) return null;

		Vector3 effOffset = options.Offset ?? Vector3.Zero;
		SfxOptions postOptions = options;
		if (options.SpawnOffset.HasValue)
		{
			options.SpawnOffset.Value.Resolve(options.Source ?? options.Target, out Vector3 relOffset, out Vector3 relFacing);
			effOffset += relOffset;
			postOptions = options with
			{
				SpawnOffset = null,
				FacingDirection = options.FacingDirection ?? (options.SpawnOffset.Value.AutoOrient ? relFacing : null)
			};
		}

		bool isBurst = IsBurstOrImpactSfxName(options.Sfx);
		var effect = SpawnWorldCore(
			options.Position.Value,
			options.Sfx,
			options.Duration ?? 1.0f,
			effOffset,
			options.SfxRotation ?? Vector3.Zero,
			options.NoDuration ?? false,
			options.Id,
			options.Scale ?? Vector3.One,
			options.TransitionType ?? (isBurst ? "none" : "fade_scale"),
			options.TransitionDuration ?? 0.25f,
			options.Color ?? default,
			options.Follow ?? false,
			options.Loop ?? !isBurst,
			options.Parent,
			options.Mui ?? false,
			options.AnimationSpeed ?? 1.0f,
			options.LayerOrder ?? 0,
			configureScene: options.ConfigureScene);

		if (effect != null && isBurst)
		{
			effect.EndOnTargetDeath = false;
		}

		return ApplyPostSpawn(effect, postOptions, false);
	}

	private static SpecialEffect SpawnImpactRoute(SfxOptions options)
	{
		Vector3? position = options.Position;
		if (position == null && options.Target != null)
		{
			string att = options.Attachment ?? options.TargetAttachment ?? "chest";
			position = ResolveAttachment(options.Target, att)
				?? (options.Target.IsInsideTree() ? options.Target.GlobalPosition : options.Target.Position) + Vector3.Up;
		}
		if (position == null && options.Source != null)
		{
			position = (options.Source.IsInsideTree() ? options.Source.GlobalPosition : options.Source.Position) + Vector3.Up;
		}
		if (position == null) return null;

		Vector3 spawnOffsetVec = Vector3.Zero;
		Vector3? autoFacing = options.FacingDirection;
		SfxOptions postOptions = options;
		if (options.SpawnOffset.HasValue && options.Target == null)
		{
			options.SpawnOffset.Value.Resolve(options.Source, out spawnOffsetVec, out Vector3 relFacing);
			if (options.SpawnOffset.Value.AutoOrient && !autoFacing.HasValue)
			{
				autoFacing = relFacing;
			}
			postOptions = options with { SpawnOffset = null, FacingDirection = autoFacing };
		}

		bool isBurst = IsBurstOrImpactSfxName(options.Sfx);
		var effect = SpawnImpactCore(
			position: position.Value + (options.Offset ?? Vector3.Zero) + spawnOffsetVec,
			sfx: options.Sfx,
			parent: options.Parent,
			targetNode: options.Target,
			color: options.Color ?? default,
			scale: options.Scale ?? Vector3.One,
			scaleOnUnit: options.ScaleOnUnit ?? false,
			scaleRole: options.ScaleRole,
			scaleUnit: options.ScaleUnit,
			transitionType: options.TransitionType ?? (isBurst ? "none" : "fade_scale"),
			transitionDuration: options.TransitionDuration ?? 0.25f,
			type: options.ImpactType,
			SFXrotation: options.SfxRotation ?? Vector3.Zero,
			facingDirection: autoFacing ?? Vector3.Zero,
			source: options.Source,
			animation_speed: options.AnimationSpeed ?? 0f,
			projectile_speed: options.ProjectileSpeed ?? 0f,
			layer_order: options.LayerOrder ?? 0,
			configureScene: options.ConfigureScene,
			trailSfx: options.TrailSfx,
			trailSfxScale: options.TrailSfxScale ?? Vector3.One,
			trailSfxColor: options.TrailSfxColor ?? default,
			trailSfxProfile: options.TrailSfxProfile,
			impactSfxProfile: options.ImpactProfile,
			rays: options.RayProfile,
			rayColor: options.RayColor ?? default,
			rayScale: options.RayScale ?? 0f,
			attachment: options.Attachment ?? options.TargetAttachment);

		if (effect != null && options.Offset.HasValue)
		{
			effect.Offset = options.Offset.Value;
			if (!string.IsNullOrEmpty(effect.AttachmentName)) ApplyAnchorPosition(effect);
		}
		return ApplyPostSpawn(effect, postOptions, true);
	}

	private static SpecialEffect SpawnAuraRoute(SfxOptions options)
	{
		Node3D anchor = options.Source ?? options.Target;
		if (anchor == null) return null;

		if (TryResolveCustomScene(options.Sfx, out string scenePath))
		{
			PackedScene scene = LoadCachedScene(scenePath);
			if (scene == null) return null;
			string poolKey = scene.ResourcePath;
			var aura = Acquire<AuraEffect>(poolKey);
			aura.CustomScenePath = poolKey;
			aura.SceneConfigurator = options.ConfigureScene;
			aura.TargetNode = anchor;
			aura.TargetUnit = anchor as UnitBase;
			if (options.Target != null && options.Target != anchor) aura.FaceTargetNode = options.Target;
			aura.Radius = options.AuraRadius ?? 1.2f;
			aura.Duration = options.Duration ?? 3.0f;
			aura.BaseScale = options.Scale ?? Vector3.One;
			aura.TransitionType = options.TransitionType ?? "fade_scale";
			aura.TransitionDuration = options.TransitionDuration ?? 0.25f;
			aura.AttachmentName = options.Attachment ?? "";
			aura.Offset = options.Offset ?? Vector3.Zero;
			if (options.Follow.HasValue) aura.FollowTarget = options.Follow.Value;
			if (options.Color.HasValue) aura.AuraColor = options.Color.Value;
			if (options.AnimationSpeed.HasValue) aura.AnimationSpeed = options.AnimationSpeed.Value;
			if (options.LayerOrder.HasValue) aura.SetLayerOrder(options.LayerOrder.Value);
			if (options.ScaleUnit != null) aura.ScaleUnit = options.ScaleUnit;
			if (options.ScaleOnUnit == true) aura.SetScaleOnUnit(true, options.ScaleRole);

			string att = aura.AttachmentName;
			bool useAttachment = !string.IsNullOrEmpty(att) && att != "origin" && att != "ground" && att != "root";
			Vector3 initialPos = (useAttachment && anchor is UnitBase u)
				? u.GetAttachmentWorldPosition(att) + aura.Offset
				: (options.Position ?? ((anchor.IsInsideTree() ? anchor.GlobalPosition : anchor.Position) + aura.Offset));

			object attachContext = options.Parent ?? anchor.GetParent();
			SetInitialTransform(aura, initialPos, attachContext);
			if (!AttachToScene(aura, attachContext))
			{
				ReleaseEffect(aura);
				return null;
			}
			if (aura.IsInsideTree()) aura.GlobalPosition = initialPos;
			if (aura.IsInsideTree()) aura.SnapToAttachment();

			return ApplyPostSpawn(aura, options, true);
		}

		var effect = SpawnAuraCore(
			anchor,
			options.AuraRadius ?? 1.2f,
			options.Duration ?? 3.0f,
			options.Color ?? default,
			options.Parent,
			options.Scale ?? Vector3.One,
			options.TransitionType ?? "fade_scale",
			options.TransitionDuration ?? 0.25f,
			options.ScaleOnUnit ?? false,
			options.ScaleRole,
			options.ScaleUnit,
			options.AnimationSpeed ?? 0f,
			options.LayerOrder ?? 0);

		if (effect != null)
		{
			if (!string.IsNullOrEmpty(options.Attachment)) effect.AttachmentName = options.Attachment;
			if (options.Offset.HasValue) effect.Offset = options.Offset.Value;
			ApplyAnchorPosition(effect);
		}

		return ApplyPostSpawn(effect, options, true);
	}

	private static SpecialEffect SpawnOrbitalRoute(SfxOptions options)
	{
		Node3D anchor = options.Source ?? options.Target;
		if (anchor == null) return null;

		var effect = SpawnOrbitalCore(
			anchor,
			options.ElementCount ?? 3,
			options.OrbitalRadius ?? 1.1f,
			options.Duration ?? 2.0f,
			options.Color ?? default,
			options.Parent,
			options.Scale ?? Vector3.One,
			options.TransitionType ?? "fade_scale",
			options.TransitionDuration ?? 0.25f,
			options.ScaleOnUnit ?? false,
			options.ScaleRole,
			options.ScaleUnit,
			options.AnimationSpeed ?? 0f,
			options.LayerOrder ?? 0);

		if (effect != null)
		{
			if (!string.IsNullOrEmpty(options.Attachment)) effect.AttachmentName = options.Attachment;
			if (options.Offset.HasValue) effect.Offset = options.Offset.Value;
			ApplyAnchorPosition(effect);
		}

		return ApplyPostSpawn(effect, options, true);
	}

	private static void ApplyAnchorPosition(SpecialEffect effect)
	{
		Node3D target = effect?.TargetNode;
		if (target == null || !GodotObject.IsInstanceValid(target)) return;

		string attachment = effect.AttachmentName;
		bool useAttachment = !string.IsNullOrEmpty(attachment)
			&& attachment != "origin"
			&& attachment != "ground"
			&& attachment != "root";

		Vector3 basePosition = useAttachment && target is UnitBase unit
			? unit.GetAttachmentWorldPosition(attachment)
			: (target.IsInsideTree() ? target.GlobalPosition : target.Position);
		if (effect.IsInsideTree()) effect.GlobalPosition = basePosition + effect.Offset;
		else effect.Position = basePosition + effect.Offset;
	}

	private static void ApplyOptionsHitbox(SpecialEffect effect, SfxOptions options)
	{
		if (effect == null || options == null) return;

		// Resolve cached local bounding-box hitbox for non-projectile SFX
		if (!effect.ResolvedBaseHitbox.IsValid && !string.IsNullOrWhiteSpace(options.Sfx))
		{
			string scenePath = TryResolveCustomScene(options.Sfx, out string resolved) ? resolved : "";
			if (!string.IsNullOrEmpty(scenePath))
			{
				effect.ResolvedBaseHitbox = SfxHitbox.ResolveForScene(scenePath, options.Sfx);
			}
			else if (effect is AuraEffect aura)
			{
				float r = Mathf.Max(0.45f, aura.Radius);
				effect.ResolvedBaseHitbox = SfxHitbox.Box(r * 2f, 1.4f, r * 2f, scaleWithSfx: true);
			}
			else if (effect is OrbitalEffect orbital)
			{
				float r = Mathf.Max(0.45f, orbital.Radius);
				effect.ResolvedBaseHitbox = SfxHitbox.Box(r * 2f, 1.4f, r * 2f, scaleWithSfx: true);
			}
			else
			{
				effect.ResolvedBaseHitbox = SfxHitbox.ResolveForScene("", options.Sfx);
			}
		}

		SfxHitbox? custom = options.Hitbox;
		if (!custom.HasValue && options.HitHexWidth.HasValue)
		{
			custom = SfxHitbox.Hexes(options.HitHexWidth.Value);
		}
		else if (!custom.HasValue && options.HitWidth.HasValue)
		{
			custom = SfxHitbox.Width(options.HitWidth.Value);
		}
		else if (!custom.HasValue && options.HitRadius.HasValue)
		{
			custom = SfxHitbox.Sphere(options.HitRadius.Value);
		}

		if (custom.HasValue)
		{
			effect.CustomHitbox = custom;
		}
		if (options.HitInterval.HasValue)
		{
			effect.HitInterval = Mathf.Max(0f, options.HitInterval.Value);
		}
		if (options.HitRequireEnemy.HasValue)
		{
			effect.HitRequireEnemy = options.HitRequireEnemy.Value;
		}
	}

	private static SpecialEffect ApplyPostSpawn(SpecialEffect effect, SfxOptions options, bool register)
	{
		if (effect == null) return null;

		if (options.SourceUnit != null) effect.SourceUnit = options.SourceUnit;
		if (options.SpawnOffset.HasValue && effect is not ProjectileEffect && effect is not BeamEffect3D)
		{
			effect.SpawnOffsetConfig = options.SpawnOffset;
		}
		if (options.TargetLocked.HasValue) effect.TargetLocked = options.TargetLocked.Value;
		if (options.Follow.HasValue) effect.FollowTarget = options.Follow.Value;
		if (options.NoDuration.HasValue)
		{
			effect.NoDuration = options.NoDuration.Value;
			if (effect.NoDuration) effect.Duration = 0f;
		}
		if (options.Loop.HasValue) effect.LoopAnimation = options.Loop.Value;
		effect.TrailSfx = options.TrailSfx ?? "";
		effect.TrailSfxScale = options.TrailSfxScale ?? Vector3.One;
		effect.TrailSfxColor = options.TrailSfxColor ?? default;
		effect.TrailSfxProfile = options.TrailSfxProfile;
		effect.ConfigureSubSfx();

		if (options.AnimationSpeed.HasValue)
		{
			effect.AnimationSpeed = options.AnimationSpeed.Value;
			effect.ApplyAnimationDurationAndLoop();
		}
		if (options.ProjectileSpeed.HasValue) effect.ProjectileSpeed = options.ProjectileSpeed.Value;
		if (options.LayerOrder.HasValue) effect.SetLayerOrder(options.LayerOrder.Value);
		if (options.Color.HasValue) effect.ApplyColor(options.Color.Value);
		if (options.Target != null && effect.FaceTargetNode == null) effect.FaceTargetNode = options.Target;
		if (options.FacingDirection.HasValue)
		{
			effect.SetFacingDirection(options.FacingDirection.Value);
			effect.ApplyFacingDirection(options.FacingDirection.Value);
		}
		if (options.SfxRotation.HasValue) effect.SetSFXRotation(options.SfxRotation.Value);
		ApplyOptionsHitbox(effect, options);
		effect.RotateWithUnit = options.RotateWithUnit;
		if (options.BasisMode.HasValue) effect.BasisMode = options.BasisMode.Value;

		if (options.ConfigureScene != null)
		{
			if (effect is SceneBeamEffect || effect is SceneProjectileEffect)
			{
				// Already configured on _customVisual in _Ready
			}
			else if (effect is AuraEffect aura)
			{
				if (string.IsNullOrEmpty(aura.CustomScenePath))
				{
					options.ConfigureScene(aura);
				}
			}
			else
			{
				options.ConfigureScene(effect);
			}
		}

		if (effect.IsInsideTree() && effect is not BeamEffect3D)
		{
			effect.SnapToAttachment();
			effect.ForceUpdateTransform();
		}
		if (effect is StarExplodeEffect explode)
		{
			explode.Trigger();
			effect.SyncPovVisibility();
		}
		else
		{
			effect.SyncPovVisibility();
		}

		// Sync debug wireframe box after transform and hitbox finalize
		if (SfxCollision.DebugDrawHitboxes)
		{
			effect.RefreshDebugHitboxVisual();
		}

		if (register && !string.IsNullOrWhiteSpace(options.Id))
		{
			RegisterActiveSfx(options.Id.Trim(), effect, options.Mui ?? false);
		}

		return effect;
	}

	private static SfxRoute ResolveRoute(SfxOptions options, string name)
	{
		if (name.Contains("orbital")) return SfxRoute.Orbital;
		if (name.Contains("circle") || name.Contains("geometric") || name.Contains("shield") || name.Contains("buff") || name.Contains("aura"))
		{
			return SfxRoute.Aura;
		}
		if (name.Contains("plasma") || name.Contains("impact") || name.Contains("slash") || name.Contains("spark") || name.Contains("hit"))
		{
			return SfxRoute.Impact;
		}
		if (options.Target != null || options.Source != null) return SfxRoute.Unit;
		if (options.Position != null) return SfxRoute.World;
		return SfxRoute.Auto;
	}

	private static bool IsProjectileName(string name) =>
		name.Contains("proj") || name.Contains("sun_crown") || name.Contains("crown_sphere") || name.Contains("suncrown") || name.Contains("missile");

	private static Vector3? ResolveAttachment(Node3D node, string attachment)
	{
		if (node is UnitBase unit) return unit.GetAttachmentWorldPosition(attachment);
		return null;
	}

	internal static PackedScene LoadCachedScene(string path)
	{
		if (string.IsNullOrWhiteSpace(path) || _negativeSceneCache.Contains(path)) return null;
		if (_sceneCache.TryGetValue(path, out PackedScene cached)) return cached;

		PackedScene scene = ResourceLoader.Load<PackedScene>(path);
		if (scene == null)
		{
			_negativeSceneCache.Add(path);
		}
		else
		{
			_sceneCache[path] = scene;
		}
		return scene;
	}

	// Deduped effect scene paths prewarmed during loading to avoid hitches.
	public static string[] GetEffectScenePaths()
	{
		if (!OptimizationConfig.Enabled) return Array.Empty<string>();
		var paths = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
		foreach (string folder in GetCustomSceneFolders())
		{
			MoeChess.Common.DynamicAssetCatalog.ScanDirectory(folder, p =>
			{
				if (p.EndsWith(".tscn", StringComparison.OrdinalIgnoreCase))
				{
					paths.Add(p);
				}
			});
		}
		var result = new List<string>(paths);
		result.Sort(StringComparer.OrdinalIgnoreCase);
		return result.ToArray();
	}

	// Instantiates and warms one effect scene to precompile GPU shaders.
	public static Node WarmEffectScene(Node3D container, string path)
	{
		if (container == null || !GodotObject.IsInstanceValid(container) || string.IsNullOrWhiteSpace(path))
		{
			return null;
		}
		try
		{
			if (LoadCachedScene(path) is not PackedScene scene) return null;
			var inst = scene.Instantiate();
			if (inst is Node node)
			{
				container.AddChild(node);
				ForceGpuWarmupState(node, allowParticleMutation: true);
				return node;
			}
			(inst as GodotObject)?.Free();
		}
		catch (Exception ex)
		{
			GD.PushWarning($"SFX warm-up failed for {path}: {ex.Message}");
		}
		return null;
	}

	private static void CollectScenePaths(string dirPath, HashSet<string> outPaths)
	{
		if (string.IsNullOrWhiteSpace(dirPath)) return;
		var dir = DirAccess.Open(dirPath);
		if (dir == null) return;

		dir.ListDirBegin();
		string name = dir.GetNext();
		while (!string.IsNullOrEmpty(name))
		{
			string path = $"{dirPath}{name}";
			if (dir.DirExists(name))
			{
				CollectScenePaths($"{path}/", outPaths);
			}
			else if (name.EndsWith(".tscn") && ResourceLoader.Exists(path))
			{
				outPaths.Add(path);
			}
			name = dir.GetNext();
		}
		dir.ListDirEnd();
	}
}

// Compatibility alias for SFX.
public partial class SFXSystem : SFX
{
}
