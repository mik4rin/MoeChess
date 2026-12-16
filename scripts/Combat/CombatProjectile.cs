using System;
using System.Collections.Generic;
using Godot;

public partial class CombatProjectile : Node3D
{
	private static readonly StringName FlyOnReadyKey = "fly_on_ready", AutostartKey = "autostart", MotionSpeedKey = "speed", VelocityKey = "velocity", TravelSpeedKey = "travel_speed", FlyingKey = "_flying";
	// CONFIGURABLE TUNING PROPERTIES
	public static float DefaultSpeed { get; set; } = CombatTuning.DefaultProjectileSpeed;
	public static float DefaultRadius { get; set; } = 0.16f;
	public static float DefaultHeight { get; set; } = 0.32f;
	public static Color DefaultColor { get; set; } = new Color(0.95f, 0.90f, 0.50f, 1.0f);
	public static float ImpactDistanceThreshold { get; set; } = 0.25f;

	private UnitBase _source;
	private UnitBase _target;
	public UnitBase Source => _source;
	public UnitBase Target => _target;
	private float _damage;
	private bool _isCrit;
	private DamageType _damageType;
	private float _speed = CombatTuning.DefaultProjectileSpeed;
	private string _sourceAttachment = "weapon";
	private string _targetAttachment = "chest";

	[Export]
	public float Speed
	{
		get => _speed;
		set => _speed = value;
	}

	[Export]
	public float ProjectileSpeed
	{
		get => _speed;
		set => _speed = value;
	}

	public float projectile_speed
	{
		get => _speed;
		set => _speed = value;
	}

	public float projectileSpeed
	{
		get => _speed;
		set => _speed = value;
	}
	private Vector3 _lastTargetPos;
	private float _initialDist = 0f;
	private bool _hasAttemptedRetarget = false;
	private bool _hasImpacted = false;
	private float _age = 0f;
	public const float MaxLifetime = 5.0f;
	public Action<CombatProjectile, UnitBase> OnImpactCallback { get; set; }

	private static readonly OrderedActiveSet<CombatProjectile> _activeProjectiles = new();
	private static readonly List<CombatProjectile> _tickBuffer = new(64);
	private static readonly Dictionary<string, Stack<CombatProjectile>> _projectilePool = new(StringComparer.OrdinalIgnoreCase);
	private long _spawnTick = 0;
	private long _impactTick = 0;
	private bool _damageApplied = false;
	private Vector3 _spawnWorldPos;
	private bool _visualInitialized = false;
	private bool _visualNeedsRestart = false;
	private string _poolKey = "";
	private bool _isPooled = false;
	private Node3D _visualRoot;
	public PovVisibilityTier CurrentPovTier { get; private set; } = PovVisibilityTier.Full;

	public int ResolveBoardId()
	{
		if (_source != null && GodotObject.IsInstanceValid(_source) && _source.BoardId > 0) return _source.BoardId;
		if (_target != null && GodotObject.IsInstanceValid(_target) && _target.BoardId > 0) return _target.BoardId;
		int fromTree = PovRenderOptimizer.ResolveBoardIdFromHierarchy(this);
		return fromTree > 0 ? fromTree : 1;
	}

	public void ApplyPovTier(PovVisibilityTier tier, bool force = false)
	{
		if (!force && CurrentPovTier == tier && (tier == PovVisibilityTier.Culled || _visualInitialized)) return;
		CurrentPovTier = tier;

		bool culled = tier == PovVisibilityTier.Culled;
		if (culled)
		{
			Visible = false;
			SetProcess(false);
			return;
		}

		if (!_visualInitialized || _visualNeedsRestart)
		{
			if (!_visualInitialized)
			{
				EnsureVisualInitialized();
			}
			long totalTicks = Math.Max(1, _impactTick - _spawnTick);
			float frac = Mathf.Clamp((float)(CombatSimulationController.CurrentTick - _spawnTick) / totalTicks, 0f, 1f);
			if (IsInsideTree())
			{
				GlobalPosition = _spawnWorldPos.Lerp(_lastTargetPos, frac);
				Vector3 toTarget = _lastTargetPos - GlobalPosition;
				if (toTarget.LengthSquared() > 0.0001f)
				{
					Vector3 dir = toTarget.Normalized();
					Vector3 up = Mathf.Abs(dir.Dot(Vector3.Up)) > 0.99f ? Vector3.Forward : Vector3.Up;
					GlobalBasis = Basis.LookingAt(dir, up);
				}
			}
			if (_visualNeedsRestart)
			{
				RefreshPooledVisual();
			}
		}
		Visible = !_hasImpacted;
		SetProcess(!_hasImpacted);
	}

	public override void _EnterTree()
	{
		base._EnterTree();
		PovRenderOptimizer.RegisterBasicProjectile(this);
	}

	public override void _ExitTree()
	{
		PovRenderOptimizer.UnregisterBasicProjectile(this);
		base._ExitTree();
	}

	public static void TickAll(long currentTick)
	{
		_activeProjectiles.CopyTo(_tickBuffer);
		try
		{
			for (int i = 0; i < _tickBuffer.Count; i++)
			{
				var p = _tickBuffer[i];
				if (p == null || !GodotObject.IsInstanceValid(p) || p.IsQueuedForDeletion())
				{
					_activeProjectiles.Remove(p);
					continue;
				}
				if (!_activeProjectiles.Contains(p)) continue;

				if (currentTick >= p._impactTick && !p._damageApplied)
				{
					p.ApplyImpactDamage();
					p._hasImpacted = true;
				}

				if (p._hasImpacted)
				{
					_activeProjectiles.Remove(p);
					if (GodotObject.IsInstanceValid(p) && !p.IsQueuedForDeletion())
					{
						ReleaseToPool(p);
					}
				}
			}
		}
		finally
		{
			_tickBuffer.Clear();
		}
	}

	// Shared rendering resources (lazily created once for all projectiles)
	private static SphereMesh _sharedSphere;
	private static ShaderMaterial _sharedOrbMaterial;
	private static ArrayMesh _sharedTrailMesh;
	private static ShaderMaterial _sharedTrailMaterial;
	private static readonly Dictionary<uint, ShaderMaterial> _orbMaterialCache = new();
	private static readonly Dictionary<uint, ShaderMaterial> _trailMaterialCache = new();

	internal static ArrayMesh GetSharedTrailRibbonMesh()
	{
		if (_sharedTrailMesh != null) return _sharedTrailMesh;

		// Crossed tapered trail ribbons behind orb (+Z trails for LookingAt)
		float halfW = 0.22f;
		float trailLen = 1.45f;
		var st = new SurfaceTool();
		st.Begin(Mesh.PrimitiveType.Triangles);

		// Horizontal ribbon (visible from overhead 52.5° camera)
		AddRibbonQuad(st,
			new Vector3(-halfW, 0f, 0f), new Vector3(halfW, 0f, 0f),
			new Vector3(halfW, 0f, trailLen), new Vector3(-halfW, 0f, trailLen));
		// Vertical ribbon (preserves volume at shallow/side angles)
		AddRibbonQuad(st,
			new Vector3(0f, -halfW, 0f), new Vector3(0f, halfW, 0f),
			new Vector3(0f, halfW, trailLen), new Vector3(0f, -halfW, trailLen));

		_sharedTrailMesh = st.Commit();
		return _sharedTrailMesh;
	}

	private static void AddRibbonQuad(SurfaceTool st, Vector3 h0, Vector3 h1, Vector3 t1, Vector3 t0)
	{
		st.SetUV(new Vector2(0f, 0f)); st.AddVertex(h0);
		st.SetUV(new Vector2(1f, 0f)); st.AddVertex(h1);
		st.SetUV(new Vector2(1f, 1f)); st.AddVertex(t1);
		st.SetUV(new Vector2(0f, 0f)); st.AddVertex(h0);
		st.SetUV(new Vector2(1f, 1f)); st.AddVertex(t1);
		st.SetUV(new Vector2(0f, 1f)); st.AddVertex(t0);
	}

	internal static ShaderMaterial CreateContrastOrbMaterial(Color tint)
	{
		uint key = tint.ToRgba32();
		if (_orbMaterialCache.TryGetValue(key, out var cached) && cached != null && GodotObject.IsInstanceValid(cached))
			return cached;

		var sh = ResourceLoader.Load<Shader>("res://shaders/projectile_contrast_orb.gdshader");
		var mat = new ShaderMaterial { Shader = sh };
		Color core = tint.Lerp(Colors.White, 0.55f);
		Color rim = new Color(tint.R * 0.22f, tint.G * 0.14f, tint.B * 0.10f, 1f);
		mat.SetShaderParameter("core_color", core);
		mat.SetShaderParameter("mid_color", tint);
		mat.SetShaderParameter("rim_color", rim);
		_orbMaterialCache[key] = mat;
		return mat;
	}

	internal static ShaderMaterial CreateContrastTrailMaterial(Color tint)
	{
		uint key = tint.ToRgba32();
		if (_trailMaterialCache.TryGetValue(key, out var cached) && cached != null && GodotObject.IsInstanceValid(cached))
			return cached;

		var sh = ResourceLoader.Load<Shader>("res://shaders/projectile_trail_ribbon.gdshader");
		var mat = new ShaderMaterial { Shader = sh };
		Color core = tint.Lerp(Colors.White, 0.40f);
		Color sheath = new Color(tint.R * 0.30f, tint.G * 0.18f, tint.B * 0.12f, 1f);
		mat.SetShaderParameter("core_color", core);
		mat.SetShaderParameter("sheath_color", sheath);
		mat.SetShaderParameter("opacity", 0.86f);
		_trailMaterialCache[key] = mat;
		return mat;
	}

	private static void StopVisualParticlesRecursive(Node node)
	{
		if (node == null || !GodotObject.IsInstanceValid(node)) return;
		if (node is GpuParticles3D gpu) gpu.Emitting = false;
		else if (node is CpuParticles3D cpu) cpu.Emitting = false;
		else if (node is AnimationPlayer anim) anim.Stop();
		if (node.HasMethod("clear_for_pool")) node.Call("clear_for_pool");

		int count = node.GetChildCount();
		for (int i = 0; i < count; i++) StopVisualParticlesRecursive(node.GetChild(i));
	}

	private static void RestartVisualParticlesRecursive(Node node)
	{
		if (node == null || !GodotObject.IsInstanceValid(node)) return;
		if (node is GpuParticles3D gpu)
		{
			gpu.Emitting = true;
			gpu.Restart();
		}
		else if (node is CpuParticles3D cpu)
		{
			cpu.Emitting = true;
			cpu.Restart();
		}
		else if (node is AnimationPlayer anim)
		{
			string animName = anim.AssignedAnimation;
			if (string.IsNullOrEmpty(animName))
			{
				string[] names = anim.GetAnimationList();
				for (int i = 0; i < names.Length; i++)
				{
					if (!string.Equals(names[i], "RESET", StringComparison.OrdinalIgnoreCase))
					{
						animName = names[i];
						break;
					}
				}
			}
			if (!string.IsNullOrEmpty(animName))
			{
				anim.Stop();
				anim.Play(animName);
			}
		}
		else if (node.HasMethod("restart"))
		{
			node.Call("restart");
		}

		int count = node.GetChildCount();
		for (int i = 0; i < count; i++) RestartVisualParticlesRecursive(node.GetChild(i));
	}

	private void RefreshPooledVisual()
	{
		_visualNeedsRestart = false;
		if (_visualRoot == null || !GodotObject.IsInstanceValid(_visualRoot)) return;
		Vector3 s = (_source?.Stats?.scale_vfx > 0.001f) ? Vector3.One * _source.Stats.scale_vfx : Vector3.One;
		_visualRoot.Scale = s;
		RestartVisualParticlesRecursive(_visualRoot);
	}

	private static void ReleaseToPool(CombatProjectile p)
	{
		if (p == null || !GodotObject.IsInstanceValid(p) || p.IsQueuedForDeletion()) return;
		if (p._isPooled) return;

		if (!OptimizationConfig.Enabled)
		{
			p.Visible = false;
			p.SetProcess(false);
			p.QueueFree();
			return;
		}

		string key = p._poolKey ?? "";
		if (!_projectilePool.TryGetValue(key, out var stack))
		{
			stack = new Stack<CombatProjectile>();
			_projectilePool[key] = stack;
		}
		if (stack.Count >= 32)
		{
			p.Visible = false;
			p.SetProcess(false);
			if (p.IsInGroup("active_vfx")) p.RemoveFromGroup("active_vfx");
			p.OnImpactCallback = null;
			p._source = null;
			p._target = null;
			if (p.IsInsideTree()) p.QueueFree();
			else p.Free();
			return;
		}

		p._isPooled = true;
		p.Visible = false;
		p.SetProcess(false);
		if (p.IsInGroup("active_vfx")) p.RemoveFromGroup("active_vfx");
		p.OnImpactCallback = null;
		p._source = null;
		p._target = null;

		StopVisualParticlesRecursive(p._visualRoot);
		p.GetParent()?.RemoveChild(p);
		stack.Push(p);
	}

	// Releases shared Godot resources for clean .NET assembly reload.
	public static void ClearAll()
	{
		_activeProjectiles.CopyTo(_tickBuffer);
		for (int i = 0; i < _tickBuffer.Count; i++)
		{
			var p = _tickBuffer[i];
			if (p != null && GodotObject.IsInstanceValid(p))
			{
				ReleaseToPool(p);
			}
		}
		_tickBuffer.Clear();
		_activeProjectiles.Clear();
	}

	public static void ClearPool()
	{
		foreach (var stack in _projectilePool.Values)
		{
			while (stack.Count > 0)
			{
				var p = stack.Pop();
				if (p != null && GodotObject.IsInstanceValid(p) && !p.IsQueuedForDeletion())
				{
					if (p.IsInsideTree()) p.QueueFree();
					else p.Free();
				}
			}
		}
		_projectilePool.Clear();
	}

	public static void ReleaseShared()
	{
		ClearAll();
		ClearPool();
		_sharedSphere = null;
		_sharedOrbMaterial = null;
		_sharedTrailMesh = null;
		_sharedTrailMaterial = null;
		_orbMaterialCache.Clear();
		_trailMaterialCache.Clear();
	}

	public static CombatProjectile Create(UnitBase source, UnitBase target, float damage, bool isCrit, DamageType damageType = DamageType.Physical, float speed = -1f)
	{
		float actualSpeed = speed > 0.01f ? speed : DefaultSpeed;
		string srcAttach = !string.IsNullOrWhiteSpace(source?.Stats?.attach_source)
			? source.Stats.attach_source
			: "weapon";
		string tgtAttach = !string.IsNullOrWhiteSpace(source?.Stats?.attach_target)
			? source.Stats.attach_target
			: "chest";

		string vfxKey = source?.Stats?.vfx_projectile ?? "";
		string poolKey = !string.IsNullOrWhiteSpace(vfxKey) && VFX.TryResolveCustomScene(vfxKey, out string resolvedPath) ? resolvedPath : "";

		CombatProjectile proj = null;
		bool fromPool = false;
		if (OptimizationConfig.Enabled && _projectilePool.TryGetValue(poolKey, out var stack))
		{
			while (stack.Count > 0)
			{
				var candidate = stack.Pop();
				if (candidate != null && GodotObject.IsInstanceValid(candidate) && !candidate.IsQueuedForDeletion())
				{
					proj = candidate;
					fromPool = true;
					break;
				}
			}
		}
		if (proj == null)
		{
			proj = new CombatProjectile { _poolKey = poolKey };
		}

		int projBoardId = source?.BoardId > 0 ? source.BoardId : (target?.BoardId > 0 ? target.BoardId : 1);
		bool isBoardViewed = PovRenderOptimizer.IsBoardViewed(projBoardId);

		// Use logical positions so animated and culled boards share travel ticks.
		Vector3 logicalStart = source != null
			? (source.IsInsideTree() ? source.GlobalPosition : source.Position)
			: Vector3.Zero;
		Vector3 logicalEnd = target != null
			? (target.IsInsideTree() ? target.GlobalPosition : target.Position)
			: logicalStart + Vector3.Forward;

		Vector3 spawnPos = isBoardViewed && source != null
			? source.GetAttachmentWorldPosition(srcAttach)
			: logicalStart + Vector3.Up * 1.0f;

		Vector3 targetPos = isBoardViewed && target != null
			? target.GetAttachmentWorldPosition(tgtAttach)
			: logicalEnd + Vector3.Up * 1.0f;

		long spawnTick = CombatSimulationController.CurrentTick;
		float initialDist = (logicalEnd - logicalStart).Length();
		int travelTicks = Math.Max(2, (int)Math.Round((initialDist / actualSpeed) * CombatTuning.SimulationTickRate));

		proj._poolKey = poolKey;
		proj._source = source;
		proj._target = target;
		proj._damage = damage;
		proj._isCrit = isCrit;
		proj._damageType = damageType;
		proj._speed = actualSpeed;
		proj._sourceAttachment = srcAttach;
		proj._targetAttachment = tgtAttach;
		proj._lastTargetPos = targetPos;
		proj._spawnWorldPos = spawnPos;
		proj._spawnTick = spawnTick;
		proj._impactTick = spawnTick + travelTicks;
		proj._initialDist = initialDist;
		proj._age = 0f;
		proj._hasAttemptedRetarget = false;
		proj._hasImpacted = false;
		proj._damageApplied = false;
		proj.OnImpactCallback = null;
		proj._isPooled = false;
		proj._visualNeedsRestart = fromPool && proj._visualInitialized;
		proj.CurrentPovTier = PovVisibilityTier.Full;

		Node parent = source?.GetParent() ?? target?.GetParent();
		proj.Visible = false;
		if (parent is Node3D p3d && p3d.IsInsideTree())
		{
			proj.Position = p3d.ToLocal(spawnPos);
		}
		else
		{
			proj.Position = spawnPos;
		}
		Vector3 initToTarget = targetPos - spawnPos;
		if (initToTarget.LengthSquared() > 0.0001f)
		{
			Vector3 dir = initToTarget.Normalized();
			Vector3 up = Mathf.Abs(dir.Dot(Vector3.Up)) > 0.99f ? Vector3.Forward : Vector3.Up;
			Basis worldBasis = Basis.LookingAt(dir, up);
			proj.Basis = (parent is Node3D parent3d && parent3d.IsInsideTree())
				? parent3d.GlobalBasis.Inverse() * worldBasis
				: worldBasis;
		}

		if (fromPool)
		{
			proj.RequestReady();
		}

		if (parent != null && GodotObject.IsInstanceValid(parent) && parent.IsInsideTree())
		{
			parent.AddChild(proj);
		}
		else if (Engine.GetMainLoop() is SceneTree tree && tree.CurrentScene != null)
		{
			tree.CurrentScene.AddChild(proj);
		}

		if (proj.IsInsideTree())
		{
			proj.GlobalPosition = spawnPos;
			Vector3 toTarget = targetPos - spawnPos;
			if (toTarget.LengthSquared() > 0.0001f)
			{
				Vector3 dir = toTarget.Normalized();
				Vector3 up = Mathf.Abs(dir.Dot(Vector3.Up)) > 0.99f ? Vector3.Forward : Vector3.Up;
				proj.GlobalBasis = Basis.LookingAt(dir, up);
			}
		}
		proj.Visible = isBoardViewed;
		_activeProjectiles.Add(proj);

		if (isBoardViewed && source != null && !string.IsNullOrEmpty(source.Stats?.vfx_attack))
		{
			Vector3 s = (source.Stats.scale_vfx > 0.001f) ? Vector3.One * source.Stats.scale_vfx : Vector3.One;
			VFX.SpawnVfx(new VfxOptions
			{
				Route = VfxRoute.Unit,
				Vfx = source.Stats.vfx_attack,
				Source = source,
				Target = target,
				Attachment = srcAttach,
				TargetAttachment = tgtAttach,
				Duration = 0.4f,
				Parent = parent,
				Scale = s
			});
		}

		return proj;
	}

	public override void _Ready()
	{
		AddToGroup("active_vfx");
		if (_initialDist <= 0.001f)
		{
			_initialDist = (_lastTargetPos - (IsInsideTree() ? GlobalPosition : Position)).Length();
		}

		bool isViewed = PovRenderOptimizer.IsBoardViewed(ResolveBoardId());
		if (isViewed)
		{
			EnsureVisualInitialized();
			ApplyPovTier(PovVisibilityTier.Full, force: true);
		}
		else
		{
			ApplyPovTier(PovVisibilityTier.Culled, force: true);
		}
	}

	private void EnsureVisualInitialized()
	{
		if (_visualInitialized) return;
		_visualInitialized = true;
		_visualNeedsRestart = false;

		string vfx = _source?.Stats?.vfx_projectile;
		Node3D customVisual = null;
		if (!string.IsNullOrWhiteSpace(vfx))
		{
			if (VFX.TryResolveCustomScene(vfx, out string scenePath))
			{
				var scene = VFX.LoadCachedScene(scenePath);
				customVisual = scene?.Instantiate<Node3D>();
			}
		}

		Vector3 s = (_source?.Stats?.scale_vfx > 0.001f) ? Vector3.One * _source.Stats.scale_vfx : Vector3.One;
		_visualRoot = new Node3D { Name = "VisualContainer", Scale = s };
		AddChild(_visualRoot);

		if (customVisual != null)
		{
			DisableIndependentMotion(customVisual);
			if (customVisual is SpecialEffect spEff)
			{
				spEff.NoDuration = true;
				spEff.AutoFreeOnEnd = false;
			}
			_visualRoot.AddChild(customVisual);
			DisableIndependentMotion(customVisual);
		}
		else
		{
			BuildDefaultVisual(_visualRoot, Vector3.One);
		}
	}

	internal static void BuildDefaultVisual(Node3D parent, Vector3 scale)
	{
		if (_sharedSphere == null)
		{
			_sharedSphere = new SphereMesh
			{
				Radius = DefaultRadius * 1.15f,
				Height = DefaultHeight * 1.15f,
				RadialSegments = 14,
				Rings = 8
			};
		}
		_sharedOrbMaterial ??= CreateContrastOrbMaterial(DefaultColor);
		_sharedTrailMaterial ??= CreateContrastTrailMaterial(DefaultColor);

		var meshInst = new MeshInstance3D
		{
			Mesh = _sharedSphere,
			MaterialOverride = _sharedOrbMaterial,
			CastShadow = GeometryInstance3D.ShadowCastingSetting.Off
		};
		var trailInst = new MeshInstance3D
		{
			Name = "MotionTrail",
			Mesh = GetSharedTrailRibbonMesh(),
			MaterialOverride = _sharedTrailMaterial,
			CastShadow = GeometryInstance3D.ShadowCastingSetting.Off
		};
		if (scale != Vector3.One)
		{
			meshInst.Scale = scale;
			trailInst.Scale = scale;
		}
		parent.AddChild(meshInst);
		parent.AddChild(trailInst);
	}

	public void Retarget(UnitBase newTarget)
	{
		_target = newTarget;
		if (_target != null && GodotObject.IsInstanceValid(_target))
		{
			_lastTargetPos = _target.GetAttachmentWorldPosition(_targetAttachment);
		}
	}

	public override void _Process(double delta)
	{
		if (_hasImpacted)
		{
			_activeProjectiles.Remove(this);
			ReleaseToPool(this);
			return;
		}

		// In deterministic sim, _Process only interpolates visuals.
		bool deterministicSim = VfxSimulationManager.IsSimulationActive;

		if (CurrentPovTier == PovVisibilityTier.Culled)
		{
			if (deterministicSim)
			{
				SetProcess(false);
				return;
			}
		}

		float dt = (float)delta;
		_age += dt;
		if (!deterministicSim && _age >= MaxLifetime)
		{
			OnImpact();
			return;
		}

		if (_target != null && GodotObject.IsInstanceValid(_target) && !_target.IsQueuedForDeletion() && !_target.Stats.IsDead && _target.CurrentState == UnitState.OnField)
		{
			_lastTargetPos = _target.GetAttachmentWorldPosition(_targetAttachment);
		}

		if (deterministicSim)
		{
			long totalTicks = Math.Max(1, _impactTick - _spawnTick);
			float progress = Mathf.Clamp(((CombatSimulationController.CurrentTick - _spawnTick) + VfxSimulationManager.InterpolationAlpha) / totalTicks, 0f, 1f);
			Vector3 nextPos = _spawnWorldPos.Lerp(_lastTargetPos, progress);
			Vector3 toTarget = _lastTargetPos - nextPos;
			if (IsInsideTree())
			{
				GlobalPosition = nextPos;
				if (toTarget.LengthSquared() > 0.0001f)
				{
					Vector3 dir = toTarget.Normalized();
					Vector3 up = Mathf.Abs(dir.Dot(Vector3.Up)) > 0.99f ? Vector3.Forward : Vector3.Up;
					GlobalBasis = Basis.LookingAt(dir, up);
				}
			}
			else
			{
				Position = nextPos;
			}
			return;
		}

		Vector3 currentPos = IsInsideTree() ? GlobalPosition : Position;
		Vector3 toTargetNonSim = _lastTargetPos - currentPos;
		float dist = toTargetNonSim.Length();

		float actualSpeed = _speed;
		if (_initialDist > 0.001f && (_initialDist / actualSpeed) < 0.08f)
		{
			actualSpeed = _initialDist / 0.08f;
		}
		float step = actualSpeed * dt;

		float targetRadius = (_target != null && GodotObject.IsInstanceValid(_target))
			? Mathf.Max(0.35f, _target.CollisionRadius * _target.GetUnitScale())
			: ImpactDistanceThreshold;

		bool passedTarget = toTargetNonSim.LengthSquared() > 0.0001f && ((toTargetNonSim - toTargetNonSim.Normalized() * step).Dot(toTargetNonSim) <= 0f);
		bool overshot = (_age >= 0.05f && (dist <= step || passedTarget || dist < targetRadius || dist < ImpactDistanceThreshold));

		if (overshot)
		{
			if (IsInsideTree()) GlobalPosition = _lastTargetPos;
			else Position = _lastTargetPos;

			OnImpact();
			return;
		}
		else
		{
			Vector3 dir = toTargetNonSim.Normalized();
			if (IsInsideTree())
			{
				GlobalPosition += dir * step;
				Vector3 up = Mathf.Abs(dir.Dot(Vector3.Up)) > 0.99f ? Vector3.Forward : Vector3.Up;
				GlobalBasis = Basis.LookingAt(dir, up);
			}
			else
			{
				Position += dir * step;
			}
		}
	}

	private static void DisableIndependentMotion(Node node)
	{
		SpecialEffect.ConfigureParticleCadence(node);
		if (node == null || !GodotObject.IsInstanceValid(node)) return;

		if (node.Get(FlyOnReadyKey).VariantType != Variant.Type.Nil)
			node.Set(FlyOnReadyKey, false);
		if (node.Get(AutostartKey).VariantType != Variant.Type.Nil)
			node.Set(AutostartKey, false);
		if (node.Get(MotionSpeedKey).VariantType != Variant.Type.Nil)
			node.Set(MotionSpeedKey, 0f);
		if (node.Get(VelocityKey).VariantType != Variant.Type.Nil)
			node.Set(VelocityKey, Vector3.Zero);
		if (node.Get(TravelSpeedKey).VariantType != Variant.Type.Nil)
			node.Set(TravelSpeedKey, 0f);
		if (node.Get(FlyingKey).VariantType != Variant.Type.Nil)
			node.Set(FlyingKey, false);

		if (node is Node3D n3d && n3d.TopLevel)
			n3d.TopLevel = false;

		int childCount = node.GetChildCount();
		for (int i = 0; i < childCount; i++) DisableIndependentMotion(node.GetChild(i));
	}

	private void ApplyImpactDamage()
	{
		if (_damageApplied) return;
		_damageApplied = true;

		bool isViewed = PovRenderOptimizer.IsBoardViewed(ResolveBoardId());
		bool targetValid = _target != null && GodotObject.IsInstanceValid(_target) && !_target.IsQueuedForDeletion() && !_target.Stats.IsDead && _target.CurrentState == UnitState.OnField;
		if (targetValid)
		{
			float dealt = _target.TakeDamage(_damage, _damageType, _source, _isCrit, DamageSource.Attack);
			if (isViewed && _source != null && !string.IsNullOrEmpty(_source.Stats.vfx_hit))
			{
				string hitAttachment = !string.IsNullOrWhiteSpace(_source.Stats.attach_target)
					? _source.Stats.attach_target
					: _targetAttachment;
				Vector3 hitScale = (_source.Stats.scale_vfx > 0.001f) ? Vector3.One * _source.Stats.scale_vfx : Vector3.One;
				VFX.SpawnVfx(new VfxOptions
				{
					Route = VfxRoute.Impact,
					Vfx = _source.Stats.vfx_hit,
					Source = _source,
					Target = _target,
					TargetAttachment = hitAttachment,
					Duration = 0.4f,
					Parent = GetParent(),
					Scale = hitScale
				});
			}

			// Attacker gains mana ONLY after damaging target
			if (dealt > 0f && _source != null && GodotObject.IsInstanceValid(_source) && !_source.IsQueuedForDeletion() && !_source.Stats.IsDead)
			{
				_source.Stats.GainMana(_source.Stats.mana_gain_per_atk);
				_source.HealthBar3D?.UpdateBars();
			}
		}
		else if (isViewed && _source != null && !string.IsNullOrEmpty(_source.Stats.vfx_hit))
		{
			Vector3 hitScale = (_source.Stats.scale_vfx > 0.001f) ? Vector3.One * _source.Stats.scale_vfx : Vector3.One;
			VFX.PlayAtPoint(_lastTargetPos, _source.Stats.vfx_hit, 0.4f, new VfxOptions
			{
				Route = VfxRoute.Impact,
				Parent = GetParent(),
				Scale = hitScale
			});
		}

		OnImpactCallback?.Invoke(this, _target);
	}

	private void OnImpact()
	{
		if (_hasImpacted) return;
		_hasImpacted = true;
		ApplyImpactDamage();
		_activeProjectiles.Remove(this);
		ReleaseToPool(this);
	}

	// Bouncing / chain missile API

	public static void LaunchBouncing(
		UnitBase source,
		UnitBase initialTarget,
		float damage,
		int maxBounces = 3,
		float bounceRadius = 4.0f,
		float damageFalloff = 0.85f,
		DamageType damageType = DamageType.Magical,
		float speed = -1f,
		Action<UnitBase, int> onBounceHit = null)
	{
		if (initialTarget == null || !GodotObject.IsInstanceValid(initialTarget)) return;
		var visited = new System.Collections.Generic.HashSet<UnitBase> { initialTarget };
		LaunchBounceStep(source, initialTarget, damage, 1, maxBounces, bounceRadius, damageFalloff, damageType, speed, visited, onBounceHit);
	}

	private static void LaunchBounceStep(
		UnitBase source,
		UnitBase currentTarget,
		float currentDamage,
		int bounceIndex,
		int maxBounces,
		float bounceRadius,
		float damageFalloff,
		DamageType damageType,
		float speed,
		System.Collections.Generic.HashSet<UnitBase> visited,
		Action<UnitBase, int> onBounceHit)
	{
		var proj = Create(source, currentTarget, currentDamage, false, damageType, speed);
		if (proj == null) return;

		proj.OnImpactCallback = (p, hitTarget) =>
		{
			if (hitTarget != null && GodotObject.IsInstanceValid(hitTarget))
			{
				onBounceHit?.Invoke(hitTarget, bounceIndex);
			}

			if (bounceIndex >= maxBounces) return;

			Vector3 bounceOrigin = hitTarget != null && GodotObject.IsInstanceValid(hitTarget)
				? (hitTarget.IsInsideTree() ? hitTarget.GlobalPosition : hitTarget.Position)
				: (p.IsInsideTree() ? p.GlobalPosition : p.Position);

			int boardId = source?.BoardId ?? (hitTarget?.BoardId ?? 1);
			var candidates = GameActions.GetUnitsInRadius(bounceOrigin, bounceRadius, boardId, u =>
				u != null && !visited.Contains(u) && source != null && GameActions.IsValidCombatTarget(source, u));

			if (candidates.Count == 0) return;

			UnitBase nextTarget = GameActions.PickUnitFromGroup(candidates, GameActions.UnitPickCriterion.ClosestTo, null, bounceOrigin);
			if (nextTarget == null) return;

			visited.Add(nextTarget);
			float nextDamage = currentDamage * damageFalloff;

			LaunchBounceStep(source, nextTarget, nextDamage, bounceIndex + 1, maxBounces, bounceRadius, damageFalloff, damageType, speed, visited, onBounceHit);
		};
	}
}
