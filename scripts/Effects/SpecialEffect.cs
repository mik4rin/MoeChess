using System;
using System.Collections.Generic;
using Godot;

public enum EffectBasisMode
{
	AimAtTarget,  // Aims Basis toward FaceTargetNode (spells, beams, projectiles)
	HostMatching, // Matches TargetNode Basis and rotation (shields, buffs)
	WorldFixed    // Maintains world orientation (e.g. ground decals, static fields)
}

public enum VfxUnitRole
{
	None,
	Source,
	Target,
	Affected
}

public abstract partial class SpecialEffect : Node3D
{
	public SpecialEffect()
	{
		Visible = false;
	}
	[Export]
	public float Duration
	{
		get => _duration;
		set
		{
			_duration = value;
			if (!_isResetting && !IsPooled && IsInsideTree()) ApplyAnimationDurationAndLoop();
		}
	}
	private float _duration = 1.5f;

	[Export] public bool NoDuration { get; set; } = false;
	[Export] public string VfxId { get; set; } = "";
	[Export] public bool Mui { get; set; } = false;
	[Export] public bool FollowTarget { get; set; } = true;
	[Export] public bool AttachToBone { get; set; } = false;
	[Export] public bool EndOnTargetDeath { get; set; } = true;
	[Export] public Vector3 Offset { get; set; } = Vector3.Zero;
	public VfxSpawnOffset? SpawnOffsetConfig { get; set; } = null;
	[Export] public bool AutoFreeOnEnd { get; set; } = true;

	// Optional child VFX that follows this effect.
	public string TrailVfx { get; set; } = "";
	public Vector3 TrailVfxScale { get; set; } = Vector3.One;
	public Color TrailVfxColor { get; set; } = default;
	public StarTrailProfile TrailVfxProfile { get; set; }
	private bool _childEnteredConnected;
	private bool _isResetting;
	private bool _hasCollectedOnce;
	private bool _suppressChildEntered;



	private Node3D _trailVfxNode;

	[Export]
	public bool LoopAnimation
	{
		get => _loopAnimation;
		set
		{
			_loopAnimation = value;
			if (!_isResetting && !IsPooled && IsInsideTree()) ApplyAnimationDurationAndLoop();
		}
	}
	private bool _loopAnimation = true;

	[Export] public bool ExtendAnimationToDuration { get; set; } = true;

	[Export]
	public float AnimationSpeed
	{
		get => _animSpd;
		set
		{
			_animSpd = value <= 0.001f ? 1.0f : value;
			if (!_isResetting && !IsPooled && IsInsideTree()) ApplyAnimationDurationAndLoop();
		}
	}
	private float _animSpd = 1.0f;

	[Export]
	public virtual float ProjectileSpeed
	{
		get => _projectileSpeed;
		set => _projectileSpeed = value;
	}
	protected float _projectileSpeed = 0f;

	public SpecialEffect SetAnimationSpeed(float speed)
	{
		AnimationSpeed = speed;
		return this;
	}

	public SpecialEffect SetProjectileSpeed(float speed)
	{
		ProjectileSpeed = speed;
		return this;
	}

	[ExportGroup("Layer Order")]
	[Export]
	public int LayerOrder
	{
		get => _layerOrder;
		set => SetLayerOrder(value);
	}
	protected int _layerOrder = 0;

	public SpecialEffect SetLayerOrder(int order)
	{
		_layerOrder = order;
		if (IsInsideTree())
		{
			ApplyLayerOrder(this, order);
		}
		return this;
	}

	public SpecialEffect SetLayerOrder(float order) => SetLayerOrder(Mathf.RoundToInt(order));

	// False turns projectile effects into skillshots.
	[Export] public bool TargetLocked { get; set; } = true;
	public Node3D TargetNode { get; set; }
	public Node3D FaceTargetNode { get; set; }
	[Export] public string AttachmentName { get; set; } = "";
	[Export] public EffectBasisMode BasisMode { get; set; } = EffectBasisMode.AimAtTarget;
	[Export] public bool RotateWithUnit { get; set; } = false;
	public Action OnFinished { get; set; }
	public bool IsFinished => _isEnding;

	// Unified 3D hitbox and hit events shared across all VFX types
	private Action<Node3D> _hitTarget;
	private Action<UnitBase, UnitBase> _hitUnit;

	public event Action<Node3D> HitTarget
	{
		add
		{
			_hitTarget += value;
			OnHitListenerAdded();
		}
		remove => _hitTarget -= value;
	}

	public event Action<UnitBase, UnitBase> HitUnit
	{
		add
		{
			_hitUnit += value;
			OnHitListenerAdded();
		}
		remove => _hitUnit -= value;
	}

	protected bool HasHitListeners => _hitTarget != null || _hitUnit != null;
	protected virtual bool HandlesOwnHitDetection => false;
	protected virtual bool HasGameplayTickLogic => HasHitListeners || HandlesOwnHitDetection || OnFinished != null;
	internal bool HoldRoundAura => this is SceneEffect && !HasGameplayTickLogic;

	// Optional explicit hitbox override from VfxOptions.
	public VfxHitbox? CustomHitbox { get; set; } = null;

	// Auto-measured local-space hitbox from VFX meshes.
	public VfxHitbox ResolvedBaseHitbox { get; set; } = default;

	// Cooldown between repeat hits on the same unit (0 = once per VFX).
	public float HitInterval { get; set; } = 0f;

	// True = enemies only, false = allies only, null = any unit.
	public bool? HitRequireEnemy { get; set; } = true;

	private readonly Dictionary<ulong, float> _overlapHitTimes = new();
	private readonly List<UnitBase> _overlapUnits = new(16);
	private bool _resolvingSimulationTransform;
	private bool _hasLastWorldBox;
	private VfxWorldBox _lastWorldBox;

	internal const string DebugHitboxNodeName = "__VfxDebugHitbox";
	private static readonly StringName DebugHitboxName = DebugHitboxNodeName, ParticleSpeedKey = "speed";
	internal static bool IsDebugHitboxNode(Node node) => node is MeshInstance3D && node.Name == DebugHitboxName;

	private MeshInstance3D _debugHitboxMesh;
	protected bool _debugMeshVisible;
	private static ArrayMesh _sharedDebugWireCube;
	private static StandardMaterial3D _sharedDebugWireMat;

	private void OnHitListenerAdded()
	{
		if (!IsInsideTree() || _isEnding) return;

		if (!HandlesOwnHitDetection)
		{
			VfxSimulationManager.RegisterOverlap(this);
		}

		if (!VfxSimulationManager.IsSimulationActive || HandlesOwnHitDetection)
		{
			SetProcess(true);
		}
	}

	internal bool AdvanceOverlapSimulation()
	{
		if (HandlesOwnHitDetection || !HasHitListeners || _isEnding || !IsInsideTree())
		{
			return false;
		}
		_resolvingSimulationTransform = true;
		try
		{
			UpdateBasis();
			CheckBoundingBoxOverlapHits();
		}
		finally { _resolvingSimulationTransform = false; }
		return true;
	}

	public override void _EnterTree()
	{
		base._EnterTree();
		VfxSimulationManager.RegisterLifecycle(this);
		if (!HandlesOwnHitDetection && HasHitListeners && !_isEnding)
		{
			VfxSimulationManager.RegisterOverlap(this);
		}
		PovRenderOptimizer.RegisterEffect(this);
	}

	public override void _ExitTree()
	{
		PovRenderOptimizer.UnregisterEffect(this);
		VfxSimulationManager.UnregisterLifecycle(this);
		VfxSimulationManager.UnregisterOverlap(this);
		base._ExitTree();
	}

	protected void ClearHitListeners()
	{
		_hitTarget = null;
		_hitUnit = null;
	}

	protected void EmitHitEvents(Node3D target)
	{
		if (!IsValidAliveTarget(target)) return;
		_hitTarget?.Invoke(target);
		if (target is UnitBase hitUnit)
		{
			_hitUnit?.Invoke(hitUnit, ValidAttacker);
		}
	}

	public virtual VfxHitbox GetBaseHitbox() =>
		CustomHitbox ?? (ResolvedBaseHitbox.IsValid ? ResolvedBaseHitbox : VfxHitbox.Default);

	public virtual VfxHitbox GetEffectiveHitbox()
	{
		VfxHitbox baseBox = GetBaseHitbox();
		Vector3 effScale = GetEffectiveHitboxScale();
		return baseBox.Scaled(effScale);
	}

	protected Vector3 GetEffectiveHitboxScale()
	{
		Vector3 effScale = BaseScale == Vector3.Zero ? Vector3.One : BaseScale;
		if (ScaleOnUnit)
		{
			effScale *= GetEffectiveUnitScaleMultiplier();
		}
		return effScale;
	}

	public virtual VfxWorldBox GetWorldHitbox()
	{
		Vector3 pos = IsInsideTree() ? GlobalPosition : Position;
		if (VfxSimulationManager.IsSimulationActive && FollowTarget && TargetNode is UnitBase host && GodotObject.IsInstanceValid(host) && host.IsInsideTree())
			{
			bool attached = !string.IsNullOrEmpty(AttachmentName) && AttachmentName != "origin" && AttachmentName != "ground" && AttachmentName != "root";
			pos = (attached ? host.GetAttachmentWorldPosition(AttachmentName) + host.GlobalPosition - host.GetVisualWorldPosition() : host.GlobalPosition) + GetEffectiveOffset(out _);
		}
		Basis basis = IsInsideTree() ? GlobalTransform.Basis : Transform.Basis;
		return GetBaseHitbox().ToWorldBox(pos, basis, GetEffectiveHitboxScale());
	}

	public VfxWorldBox GetWorldHitboxAt(Vector3 worldPos, Basis orientation) =>
		GetBaseHitbox().ToWorldBox(worldPos, orientation, GetEffectiveHitboxScale());

	protected Basis ComputeFacingOrientation(Vector3 forwardDir)
	{
		Vector3 fwd = forwardDir.LengthSquared() > 0.0001f ? forwardDir.Normalized() : Vector3.Forward;
		Vector3 up = Mathf.Abs(fwd.Dot(Vector3.Up)) > 0.99f ? Vector3.Forward : Vector3.Up;
		Basis basis = Basis.LookingAt(fwd, up);
		if (HasExplicitRotation || _vfxRotation.LengthSquared() > 0.0001f)
		{
			Vector3 rotRad = new Vector3(
				Mathf.DegToRad(_vfxRotation.X),
				Mathf.DegToRad(_vfxRotation.Y),
				Mathf.DegToRad(_vfxRotation.Z));
			basis = basis * Basis.FromEuler(rotRad, EulerOrder.Yxz);
		}
		return basis;
	}

	protected void CheckBoundingBoxOverlapHits()
	{
		if (HandlesOwnHitDetection || !HasHitListeners || _isEnding || !IsInsideTree()) return;

		VfxWorldBox currentBox = GetWorldHitbox();
		int boardId = SourceUnit?.BoardId > 0 ? SourceUnit.BoardId : (TargetUnit?.BoardId > 0 ? TargetUnit.BoardId : 1);

		if (_hasLastWorldBox)
		{
			VfxCollision.FindUnitsInSweptObb(_lastWorldBox, currentBox, boardId, HitRequireEnemy, SourceUnit, _overlapUnits);
		}
		else
		{
			VfxCollision.FindUnitsInObb(currentBox, boardId, HitRequireEnemy, SourceUnit, _overlapUnits);
		}

		_lastWorldBox = currentBox;
		_hasLastWorldBox = true;

		for (int i = 0; i < _overlapUnits.Count; i++)
		{
			var u = _overlapUnits[i];
			if (!IsValidAliveTarget(u)) continue;

			ulong uid = u.GetInstanceId();
			if (_overlapHitTimes.TryGetValue(uid, out float lastHitTime))
			{
				if (HitInterval <= 0.001f || (_elapsed - lastHitTime) < HitInterval)
				{
					continue;
				}
			}

			_overlapHitTimes[uid] = _elapsed;
			EmitHitEvents(u);
		}
	}

	public void RefreshDebugHitboxVisual()
	{
		if (VfxCollision.DebugDrawHitboxes && IsInsideTree() && !_isEnding)
		{
			SetProcess(true);
		}
		UpdateDebugHitboxVisual();
	}

	protected void UpdateDebugHitboxVisual()
	{
		if (!VfxCollision.DebugDrawHitboxes || _isEnding || !IsInsideTree())
		{
			if (_debugHitboxMesh != null && GodotObject.IsInstanceValid(_debugHitboxMesh))
			{
				_debugHitboxMesh.Visible = false;
			}
			_debugMeshVisible = false;
			return;
		}

		if (_debugHitboxMesh == null || !GodotObject.IsInstanceValid(_debugHitboxMesh))
		{
			EnsureSharedDebugWireCube();
			_debugHitboxMesh = new MeshInstance3D
			{
				Name = "__VfxDebugHitbox",
				Mesh = _sharedDebugWireCube,
				MaterialOverride = _sharedDebugWireMat,
				CastShadow = GeometryInstance3D.ShadowCastingSetting.Off,
				TopLevel = true
			};
			AddChild(_debugHitboxMesh);
		}

		_debugHitboxMesh.GlobalTransform = GetWorldHitbox().ToDebugTransform();
		_debugHitboxMesh.Visible = true;
		_debugMeshVisible = true;
	}

	private static void EnsureSharedDebugWireCube()
	{
		if (_sharedDebugWireCube != null && _sharedDebugWireMat != null) return;

		var verts = new Vector3[]
		{
			// Bottom face
			new(-1,-1,-1), new( 1,-1,-1),
			new( 1,-1,-1), new( 1,-1, 1),
			new( 1,-1, 1), new(-1,-1, 1),
			new(-1,-1, 1), new(-1,-1,-1),
			// Top face
			new(-1, 1,-1), new( 1, 1,-1),
			new( 1, 1,-1), new( 1, 1, 1),
			new( 1, 1, 1), new(-1, 1, 1),
			new(-1, 1, 1), new(-1, 1,-1),
			// Vertical edges
			new(-1,-1,-1), new(-1, 1,-1),
			new( 1,-1,-1), new( 1, 1,-1),
			new( 1,-1, 1), new( 1, 1, 1),
			new(-1,-1, 1), new(-1, 1, 1)
		};

		var arrays = new Godot.Collections.Array();
		arrays.Resize((int)Mesh.ArrayType.Max);
		arrays[(int)Mesh.ArrayType.Vertex] = verts;

		_sharedDebugWireCube = new ArrayMesh();
		_sharedDebugWireCube.AddSurfaceFromArrays(Mesh.PrimitiveType.Lines, arrays);

		_sharedDebugWireMat = new StandardMaterial3D
		{
			ShadingMode = BaseMaterial3D.ShadingModeEnum.Unshaded,
			DisableFog = true,
			DisableAmbientLight = true,
			AlbedoColor = new Color(0.1f, 1.0f, 0.25f, 1.0f),
			NoDepthTest = false,
			RenderPriority = 127,
			CullMode = BaseMaterial3D.CullModeEnum.Disabled
		};
	}

	public virtual void Retarget(Node3D newTarget, Node3D newFaceTarget = null)
	{
		if (newTarget != null)
		{
			TargetNode = newTarget;
		}
		if (newFaceTarget != null)
		{
			FaceTargetNode = newFaceTarget;
		}
		else if (newTarget != null && BasisMode == EffectBasisMode.AimAtTarget)
		{
			FaceTargetNode = newTarget;
		}
		UpdateEffect(0f);
	}

	// Transitions & 3D Scale
	[Export] public Vector3 BaseScale { get; set; } = Vector3.One;

	public new virtual void SetScale(Vector3 scale)
	{
		BaseScale = (scale == Vector3.Zero) ? Vector3.One : scale;
		if (IsInsideTree())
		{
			ApplyTransition(CalculateTransitionFactor());
		}
		else
		{
			Scale = BaseScale;
		}
	}

	public void SetScale(float x, float y, float z)
	{
		SetScale(new Vector3(x, y, z));
	}

	public virtual void ApplyColor(Color color)
	{
	}

	public void ConfigureSubVfx()
	{
		if (_trailVfxNode != null && GodotObject.IsInstanceValid(_trailVfxNode))
		{
			return;
		}

		if (!IsInsideTree() || string.IsNullOrWhiteSpace(TrailVfx))
		{
			return;
		}

		_trailVfxNode = VFX.AttachVfxToNode(
			this,
			TrailVfx,
			TrailVfxScale,
			TrailVfxColor,
			TrailVfxProfile,
			_layerOrder
		);
	}

	[ExportGroup("Rotation (X, Y, Z)")]
	[Export]
	public Vector3 VfxRotation
	{
		get => _vfxRotation;
		set => SetVFXRotation(value);
	}
	private Vector3 _vfxRotation = Vector3.Zero;

	public bool HasExplicitRotation { get; protected set; } = false;

	public virtual void SetVFXRotation(Vector3 rot)
	{
		_vfxRotation = rot;
		HasExplicitRotation = rot.LengthSquared() > 0.0001f;
		_rotationInitialized = false;
		UpdateBasis();
	}

	public void SetVFXRotation(float x, float y, float z)
	{
		SetVFXRotation(new Vector3(x, y, z));
	}

	[ExportGroup("Facing Direction")]
	[Export]
	public Vector3 FacingDirection
	{
		get => _facingDirection;
		set => SetFacingDirection(value);
	}
	private Vector3 _facingDirection = Vector3.Zero;

	[Export] public Node3D SourceNode { get; set; }
	[Export] public Vector3 SourcePos { get; set; } = Vector3.Zero;
	[Export] public Vector3 TargetPos { get; set; } = Vector3.Zero;

	public bool HasExplicitFacingDirection { get; protected set; } = false;

	public virtual void SetFacingDirection(Vector3 dir)
	{
		_facingDirection = dir;
		HasExplicitFacingDirection = dir.LengthSquared() > 0.0001f;
		UpdateBasis();
	}

	public void SetFacingDirection(float x, float y, float z)
	{
		SetFacingDirection(new Vector3(x, y, z));
	}

	public void ApplyFacingDirection(Vector3 dir)
	{
		if (dir.LengthSquared() <= 0.0001f) return;
		Vector3 normalizedDir = dir.Normalized();
		Vector3 up = Mathf.Abs(normalizedDir.Dot(Vector3.Up)) > 0.99f ? Vector3.Forward : Vector3.Up;
		Basis baseBasis = Basis.LookingAt(normalizedDir, up);

		if (HasExplicitRotation || _vfxRotation.LengthSquared() > 0.0001f)
		{
			Vector3 rotRad = new Vector3(
				Mathf.DegToRad(_vfxRotation.X),
				Mathf.DegToRad(_vfxRotation.Y),
				Mathf.DegToRad(_vfxRotation.Z)
			);
			baseBasis = baseBasis * Basis.FromEuler(rotRad, EulerOrder.Yxz);
		}

		Vector3 currentScale = ScaleOnUnit ? BaseScale * GetEffectiveUnitScaleMultiplier() : BaseScale;
		if (_hasScaleTransition)
		{
			float factor = _lastTransitionFactor > 0f ? _lastTransitionFactor : CalculateTransitionFactor();
			currentScale *= Mathf.Max(0.001f, factor);
		}
		if (currentScale != Vector3.Zero)
		{
			baseBasis = baseBasis.ScaledLocal(currentScale);
		}

		if (IsInsideTree())
		{
			GlobalBasis = baseBasis;
		}
		else
		{
			Basis = baseBasis;
		}
	}

	[ExportGroup("Scale On Unit")]
	[Export]
	public bool ScaleOnUnit
	{
		get => _scaleOnUnit;
		set
		{
			_scaleOnUnit = value;
			if (IsInsideTree()) ApplyScaleUpdate();
		}
	}
	private bool _scaleOnUnit = false;

	[Export]
	public VfxUnitRole ScaleUnitRole
	{
		get => _scaleUnitRole;
		set
		{
			_scaleUnitRole = value;
			if (IsInsideTree() && _scaleOnUnit) ApplyScaleUpdate();
		}
	}
	private VfxUnitRole _scaleUnitRole = VfxUnitRole.Target;

	public UnitBase SourceUnit { get; set; }
	public UnitBase TargetUnit { get; set; }
	public UnitBase AffectedUnit { get; set; }
	public UnitBase ScaleUnit { get; set; }

	// True when target is valid and (if UnitBase) alive.
	public static bool IsValidAliveTarget(Node3D target)
	{
		if (target == null || !GodotObject.IsInstanceValid(target) || target.IsQueuedForDeletion())
		{
			return false;
		}

		if (target is UnitBase unit)
		{
			return unit.Stats != null && !unit.Stats.IsDead;
		}

		return true;
	}

	// Returns caster if valid and alive; otherwise null.
	public static UnitBase ResolveValidAttacker(UnitBase caster)
	{
		if (caster == null || !GodotObject.IsInstanceValid(caster) || caster.IsQueuedForDeletion() || caster.Stats == null || caster.Stats.IsDead)
		{
			return null;
		}
		return caster;
	}

	// Resolved attacker from SourceUnit (null if invalid or dead).
	public UnitBase ValidAttacker => ResolveValidAttacker(SourceUnit);

	public UnitBase GetUnitToScaleOn()
	{
		if (ScaleUnit != null && GodotObject.IsInstanceValid(ScaleUnit) && !ScaleUnit.IsQueuedForDeletion())
		{
			return ScaleUnit;
		}

		UnitBase candidate = ScaleUnitRole switch
		{
			VfxUnitRole.Source => SourceUnit ?? (FaceTargetNode as UnitBase),
			VfxUnitRole.Target => TargetUnit ?? (TargetNode as UnitBase),
			VfxUnitRole.Affected => AffectedUnit ?? TargetUnit ?? (TargetNode as UnitBase),
			_ => TargetUnit ?? SourceUnit ?? (TargetNode as UnitBase)
		};

		if (candidate != null && GodotObject.IsInstanceValid(candidate) && !candidate.IsQueuedForDeletion())
		{
			return candidate;
		}

		if (TargetNode is UnitBase u && GodotObject.IsInstanceValid(u) && !u.IsQueuedForDeletion()) return u;
		if (FaceTargetNode is UnitBase fu && GodotObject.IsInstanceValid(fu) && !fu.IsQueuedForDeletion()) return fu;
		return null;
	}

	public Vector3 GetEffectiveUnitScaleMultiplier()
	{
		if (!ScaleOnUnit) return Vector3.One;

		var unit = GetUnitToScaleOn();
		if (unit == null || !GodotObject.IsInstanceValid(unit) || unit.IsQueuedForDeletion()) return Vector3.One;

		float mult = unit.GetUnitScale();
		Vector3 uScale = unit.Scale;
		if (uScale.X > 0.001f && uScale.Y > 0.001f && uScale.Z > 0.001f && (Mathf.Abs(uScale.X - uScale.Y) > 0.01f || Mathf.Abs(uScale.Y - uScale.Z) > 0.01f))
		{
			return uScale * (mult / uScale.Y);
		}
		return Vector3.One * mult;
	}

	public virtual void ApplyScaleUpdate()
	{
		float factor = CalculateTransitionFactor();
		ApplyTransition(factor);
	}

	public SpecialEffect SetScaleOnUnit(bool enable, UnitBase unit = null)
	{
		_scaleOnUnit = enable;
		if (unit != null)
		{
			ScaleUnit = unit;
		}
		ApplyScaleUpdate();
		return this;
	}

	public SpecialEffect SetScaleOnUnit(bool enable, VfxUnitRole role)
	{
		_scaleOnUnit = enable;
		_scaleUnitRole = role;
		ApplyScaleUpdate();
		return this;
	}

	public SpecialEffect SetScaleOnUnit(UnitBase unit) => SetScaleOnUnit(true, unit);

	public SpecialEffect SetScaleOnUnit(VfxUnitRole role) => SetScaleOnUnit(true, role);

	public SpecialEffect SetScaleOnUnit(string roleName) => SetScaleOnUnit(true, ParseUnitRole(roleName));

	public SpecialEffect SetScaleOnUnit(bool enable, string roleName) => SetScaleOnUnit(enable, ParseUnitRole(roleName));

	public static VfxUnitRole ParseUnitRole(string role)
	{
		if (string.IsNullOrWhiteSpace(role)) return VfxUnitRole.Target;
		string r = role.Trim().ToLowerInvariant();
		if (r.Contains("source") || r.Contains("caster")) return VfxUnitRole.Source;
		if (r.Contains("affect")) return VfxUnitRole.Affected;
		return VfxUnitRole.Target;
	}

	[Export]
	public string TransitionType
	{
		get => _transitionType;
		set
		{
			_transitionType = value;
			UpdateTransitionFlags();
		}
	}
	private string _transitionType = "fade_scale";
	private bool _hasScaleTransition = true;
	private bool _hasFadeTransition = true;
	protected bool _isNoneTransition = false;
	private float _lastTransitionFactor = -1f;
	private Vector3 _lastFacingSourcePos;
	private Vector3 _lastFacingTargetPos;
	private bool _facingInitialized;
	private bool _rotationInitialized;

	private void UpdateTransitionFlags()
	{
		if (string.IsNullOrEmpty(_transitionType) || _transitionType.Equals("none", StringComparison.OrdinalIgnoreCase))
		{
			_hasScaleTransition = false;
			_hasFadeTransition = false;
			_isNoneTransition = true;
		}
		else
		{
			string tt = _transitionType.ToLowerInvariant();
			_hasScaleTransition = tt.Contains("scale");
			_hasFadeTransition = tt.Contains("fade");
			_isNoneTransition = !_hasScaleTransition && !_hasFadeTransition;
		}
	}

	protected readonly List<GeometryInstance3D> _cachedGeometries = new();
	private readonly List<float> _cachedFullLodBiases = new();
	private readonly List<GpuParticles3D> _cachedGpuParticles = new();
	private readonly List<CpuParticles3D> _cachedCpuParticles = new();
	private readonly List<AnimationPlayer> _cachedAnimPlayers = new();
	private readonly List<Light3D> _cachedLights = new();
	private readonly List<bool> _cachedLightDefaultVisible = new();
	private readonly List<Node> _cachedSpeedNodes = new();
	private static readonly List<AnimationPlayer> _scratchAnimPlayers = new();

	public PovVisibilityTier CurrentPovTier { get; private set; } = PovVisibilityTier.Full;
	public float CurrentVisualAlpha => _isNoneTransition
		? 1.0f
		: (_lastTransitionFactor >= 0f ? _lastTransitionFactor : CalculateTransitionFactor());
	protected float _povTickAccum = 0f;
	private int _cachedBoardId = -1;
	internal int PreviewBoardId { get; set; }
	private bool _povTierApplied;

	private void CollectGeometries(Node node)
	{
		if (node == null || !GodotObject.IsInstanceValid(node) || IsDebugHitboxNode(node)) return;
		if (node.GetScript().VariantType != Variant.Type.Nil)
		{
			var speedVariant = node.Get(ParticleSpeedKey);
			if ((speedVariant.VariantType == Variant.Type.Float || speedVariant.VariantType == Variant.Type.Int)
				&& !_cachedSpeedNodes.Contains(node))
			{
				_cachedSpeedNodes.Add(node);
			}
		}
		if (node is GeometryInstance3D geom && !_cachedGeometries.Contains(geom))
		{
			geom.CastShadow = GeometryInstance3D.ShadowCastingSetting.Off;
			_cachedGeometries.Add(geom);
			_cachedFullLodBiases.Add(geom.LodBias);
		}
		if (node is GpuParticles3D gpu && !_cachedGpuParticles.Contains(gpu))
		{
			_cachedGpuParticles.Add(gpu);
			ConfigureParticleCadence(gpu);
		}
		else if (node is CpuParticles3D cpu && !_cachedCpuParticles.Contains(cpu))
		{
			_cachedCpuParticles.Add(cpu);
			ConfigureParticleCadence(cpu);
		}
		else if (node is AnimationPlayer ap && !_cachedAnimPlayers.Contains(ap))
		{
			_cachedAnimPlayers.Add(ap);
			if (ap.CallbackModeProcess == AnimationMixer.AnimationCallbackModeProcess.Physics)
				ap.CallbackModeProcess = AnimationMixer.AnimationCallbackModeProcess.Idle;
		}
		else if (node is Light3D light && !_cachedLights.Contains(light))
		{
			light.ShadowEnabled = false;
			_cachedLights.Add(light);
			_cachedLightDefaultVisible.Add(light.Visible);
		}
		int count = node.GetChildCount();
		for (int i = 0; i < count; i++)
		{
			CollectGeometries(node.GetChild(i));
		}
	}

	internal static void ConfigureParticleCadence(Node node)
	{
		if (node is GpuParticles3D gpu && !gpu.TrailEnabled)
		{
			if (gpu.FixedFps != 0) gpu.FixedFps = 0;
			gpu.Interpolate = true;
			gpu.FractDelta = true;
		}
		else if (node is CpuParticles3D cpu && cpu.FixedFps != 0) cpu.FixedFps = 0;
	}

	public int ResolveBoardId()
	{
		if (PreviewBoardId > 0) return PreviewBoardId;
		if (SourceUnit != null && GodotObject.IsInstanceValid(SourceUnit) && SourceUnit.BoardId > 0)
		{
			_cachedBoardId = SourceUnit.BoardId;
			return _cachedBoardId;
		}
		if (TargetUnit != null && GodotObject.IsInstanceValid(TargetUnit) && TargetUnit.BoardId > 0)
		{
			_cachedBoardId = TargetUnit.BoardId;
			return _cachedBoardId;
		}
		if (AffectedUnit != null && GodotObject.IsInstanceValid(AffectedUnit) && AffectedUnit.BoardId > 0)
		{
			_cachedBoardId = AffectedUnit.BoardId;
			return _cachedBoardId;
		}
		if (_cachedBoardId > 0) return _cachedBoardId;

		int fromTree = PovRenderOptimizer.ResolveBoardIdFromHierarchy(this);
		if (fromTree > 0)
		{
			_cachedBoardId = fromTree;
			return _cachedBoardId;
		}
		if (IsInsideTree())
		{
			_cachedBoardId = PovRenderOptimizer.ResolveNearestBoardId(GlobalPosition);
			return _cachedBoardId;
		}
		return 1;
	}

	public void RefreshFullLodBiasCache()
	{
		_cachedFullLodBiases.Clear();
		for (int i = 0; i < _cachedGeometries.Count; i++)
		{
			var g = _cachedGeometries[i];
			_cachedFullLodBiases.Add(g != null && GodotObject.IsInstanceValid(g) ? g.LodBias : 1.0f);
		}
	}

	public void SyncPovVisibility()
	{
		if (IsPooled || _isEnding) return;
		int boardId = ResolveBoardId();
		Camera3D cam = IsInsideTree() ? GetViewport()?.GetCamera3D() : null;
		Vector3 pos = IsInsideTree() ? GlobalPosition : Position;
		PovVisibilityTier tier = PovRenderOptimizer.EvaluateTier(boardId, pos, 5.5f, cam);
		ApplyPovTier(tier, force: true);
	}

	public void ApplyPovTier(PovVisibilityTier tier, bool force = false)
	{
		if (IsPooled) return;
		if (PreviewBoardId > 0) tier = PovVisibilityTier.Full;
		if (!force && _povTierApplied && CurrentPovTier == tier) return;
		_povTierApplied = true;
		CurrentPovTier = tier;

		bool culled = tier == PovVisibilityTier.Culled;
		bool full = tier == PovVisibilityTier.Full;

		// Lazily build visuals when an off-board effect becomes visible.
		if (!culled)
		{
			EnsureVisualsBuilt();
			if (_trailVfxNode == null && !string.IsNullOrWhiteSpace(TrailVfx) && IsInsideTree())
			{
				ConfigureSubVfx();
			}
		}

		Visible = !culled;

		for (int i = 0; i < _cachedGeometries.Count; i++)
		{
			var g = _cachedGeometries[i];
			if (g == null || !GodotObject.IsInstanceValid(g)) continue;
			g.LodBias = full
				? (i < _cachedFullLodBiases.Count ? _cachedFullLodBiases[i] : 1.0f)
				: (culled ? PovRenderOptimizer.CulledLodBias : PovRenderOptimizer.ReducedLodBias);
		}

		for (int i = 0; i < _cachedGpuParticles.Count; i++)
		{
			var gpu = _cachedGpuParticles[i];
			if (gpu == null || !GodotObject.IsInstanceValid(gpu)) continue;
			if (culled)
			{
				gpu.AmountRatio = 0f;
				gpu.ProcessMode = ProcessModeEnum.Disabled;
			}
			else
			{
				gpu.ProcessMode = ProcessModeEnum.Inherit;
				gpu.AmountRatio = full ? 1.0f : 0.25f;
			}
		}

		for (int i = 0; i < _cachedCpuParticles.Count; i++)
		{
			var cpu = _cachedCpuParticles[i];
			if (cpu == null || !GodotObject.IsInstanceValid(cpu)) continue;
			if (culled)
			{
				cpu.ProcessMode = ProcessModeEnum.Disabled;
			}
			else
			{
				cpu.ProcessMode = ProcessModeEnum.Inherit;
			}
		}

		for (int i = 0; i < _cachedAnimPlayers.Count; i++)
		{
			var ap = _cachedAnimPlayers[i];
			if (ap == null || !GodotObject.IsInstanceValid(ap)) continue;
			ap.ProcessMode = culled ? ProcessModeEnum.Disabled : ProcessModeEnum.Inherit;
		}

		for (int i = 0; i < _cachedLights.Count; i++)
		{
			var light = _cachedLights[i];
			if (light == null || !GodotObject.IsInstanceValid(light)) continue;
			bool defaultVis = i < _cachedLightDefaultVisible.Count && _cachedLightDefaultVisible[i];
			light.Visible = full && defaultVis;
		}

		// Skip _Process for purely visual effects while culled off-board.
		if (!_isEnding && !HasGameplayTickLogic && !_stationaryProcessDisabled)
		{
			SetProcess(!culled);
		}

		OnPovTierApplied(tier);
	}

	protected virtual void EnsureVisualsBuilt()
	{
	}

	protected virtual void OnPovTierApplied(PovVisibilityTier tier)
	{
	}

	[Export] public float TransitionDuration { get; set; } = 0.25f;

	protected float _elapsed = 0f;
	protected virtual bool UsesFixedSimulationClock => HasGameplayTickLogic || (EndOnTargetDeath && TargetNode is UnitBase);
	private bool UsesCombatLifecycle => UsesFixedSimulationClock && VfxSimulationManager.IsSimulationActive;

	internal void AdvanceLifecycleSimulation(float dt)
	{
		if (!UsesFixedSimulationClock || _isEnding || IsPooled || !IsInsideTree()) return;
		_elapsed += dt;
		CheckTargetDeath();
	}

	internal void CompleteLifecycleSimulation()
	{
		if (!UsesFixedSimulationClock || IsPooled || !IsInsideTree()) return;
		if (!_isEnding && !NoDuration && Duration > 0f && _elapsed >= Duration) EndEffect();
	}

	private void CheckTargetDeath()
	{
		if (TargetNode is not UnitBase unit || !GodotObject.IsInstanceValid(unit) || unit.IsQueuedForDeletion() || unit.Stats?.IsDead != true) return;
		FollowTarget = false;
		if (EndOnTargetDeath && NoDuration && this is not ProjectileEffect && !_isEnding) EndEffect(immediate: false);
	}
	protected float VisualElapsed => UsesFixedSimulationClock && VfxSimulationManager.IsSimulationActive
		? _elapsed + VfxSimulationManager.InterpolationAlpha * CombatTuning.SimulationTickInterval
		: _elapsed;
	protected bool _isEnding = false;
	private bool _stationaryProcessDisabled = false;
	internal bool IsPooled { get; private set; }
	internal void SetPooled(bool pooled) => IsPooled = pooled;

	private void PruneInvalidCachedNodes()
	{
		for (int i = _cachedGeometries.Count - 1; i >= 0; i--)
		{
			var g = _cachedGeometries[i];
			if (g == null || !GodotObject.IsInstanceValid(g))
			{
				_cachedGeometries.RemoveAt(i);
				if (i < _cachedFullLodBiases.Count) _cachedFullLodBiases.RemoveAt(i);
			}
		}
		for (int i = _cachedGpuParticles.Count - 1; i >= 0; i--)
		{
			var gpu = _cachedGpuParticles[i];
			if (gpu == null || !GodotObject.IsInstanceValid(gpu)) _cachedGpuParticles.RemoveAt(i);
		}
		for (int i = _cachedCpuParticles.Count - 1; i >= 0; i--)
		{
			var cpu = _cachedCpuParticles[i];
			if (cpu == null || !GodotObject.IsInstanceValid(cpu)) _cachedCpuParticles.RemoveAt(i);
		}
		for (int i = _cachedAnimPlayers.Count - 1; i >= 0; i--)
		{
			var ap = _cachedAnimPlayers[i];
			if (ap == null || !GodotObject.IsInstanceValid(ap)) _cachedAnimPlayers.RemoveAt(i);
		}
		for (int i = _cachedLights.Count - 1; i >= 0; i--)
		{
			var light = _cachedLights[i];
			if (light == null || !GodotObject.IsInstanceValid(light))
			{
				_cachedLights.RemoveAt(i);
				if (i < _cachedLightDefaultVisible.Count) _cachedLightDefaultVisible.RemoveAt(i);
			}
		}
		for (int i = _cachedSpeedNodes.Count - 1; i >= 0; i--)
		{
			var sn = _cachedSpeedNodes[i];
			if (sn == null || !GodotObject.IsInstanceValid(sn)) _cachedSpeedNodes.RemoveAt(i);
		}
	}

	public override void _Ready()
	{
		AddToGroup("active_vfx");

		UpdateTransitionFlags();

		if (ScaleOnUnit)
		{
			ApplyScaleUpdate();
		}
		else if (BaseScale != Vector3.Zero)
		{
			Scale = BaseScale;
		}

		if (!_childEnteredConnected)
		{
			ChildEnteredTree += OnChildEntered;
			_childEnteredConnected = true;
		}
		if (!_hasCollectedOnce)
		{
			CollectGeometries(this);
			MaterialQualityManager.ApplyToNode(this, MaterialQualityManager.GetCurrentQuality(), isCharacter: false);
			RefreshFullLodBiasCache();
			_hasCollectedOnce = true;
		}
		else
		{
			PruneInvalidCachedNodes();
		}
		ApplyAnimationDurationAndLoop(this);

		SyncBoneAttachmentTransform();
		UpdateEffect(0f);
		ApplyTransition(CalculateTransitionFactor());

		if (_layerOrder != 0)
		{
			ApplyLayerOrder(this, _layerOrder);
		}

		if (!CustomHitbox.HasValue && !ResolvedBaseHitbox.IsValid && VfxHitbox.TryMeasureRuntimeNode(this, out VfxHitbox measured))
		{
			ResolvedBaseHitbox = measured;
		}

		if (PovRenderOptimizer.IsBoardViewed(ResolveBoardId()))
		{
			ConfigureSubVfx();
		}
		UpdateDebugHitboxVisual();
		SyncPovVisibility();
	}

	private void OnChildEntered(Node child)
	{
		if (_suppressChildEntered || IsDebugHitboxNode(child) || IsPooled) return;
		CollectGeometries(child);
		MaterialQualityManager.ApplyToNode(child, MaterialQualityManager.GetCurrentQuality(), isCharacter: false);
		RefreshFullLodBiasCache();
		ApplyAnimationDurationAndLoop(child);
		if (!_isNoneTransition)
		{
			float factor = CalculateTransitionFactor();
			if (_hasFadeTransition)
			{
				SetGeometryTransparency(child, 1.0f - factor);
			}
		}
		if (_layerOrder != 0)
		{
			ApplyLayerOrder(child, _layerOrder);
		}
		if (_povTierApplied && CurrentPovTier != PovVisibilityTier.Full)
			ApplyPovTier(CurrentPovTier, force: true);
	}

	public override void _Process(double delta)
	{
		float dt = (float)delta;
		bool holdingAura = HoldRoundAura && CombatSimulationController.Instance?.StagePhase == MoeChess.Combat.MatchRoundPhase.Results;
		if (!holdingAura && !UsesCombatLifecycle) _elapsed += dt;

		// Throttle purely visual effects only; gameplay effects stay synced.
		bool canThrottleVisual = CurrentPovTier == PovVisibilityTier.Culled && !HasGameplayTickLogic;
		if (canThrottleVisual)
		{
			if (!UsesCombatLifecycle && !NoDuration && Duration > 0f && _elapsed >= Duration && !_isEnding)
			{
				EndEffect();
				return;
			}

			float interval = PovRenderOptimizer.CulledTickInterval;
			_povTickAccum += dt;
			if (_povTickAccum < interval)
			{
				return;
			}
			dt = _povTickAccum;
			_povTickAccum = 0f;
		}
		else
		{
			_povTickAccum = 0f;
		}

		UpdateEffect(dt);
		if (!VfxSimulationManager.IsSimulationActive)
		{
			CheckBoundingBoxOverlapHits();
		}
		if (CurrentPovTier != PovVisibilityTier.Culled && (VfxCollision.DebugDrawHitboxes || _debugMeshVisible))
		{
			UpdateDebugHitboxVisual();
		}

		if (CurrentPovTier != PovVisibilityTier.Culled && !_isNoneTransition)
		{
			float factor = CalculateTransitionFactor();
			ApplyTransition(factor);
		}

		if (!UsesCombatLifecycle && !NoDuration && Duration > 0f && _elapsed >= Duration && !_isEnding)
		{
			EndEffect();
		}
	}

	private int _lifecycleGeneration;

	protected void NotifyFinishedEarly()
	{
		var cb = OnFinished;
		OnFinished = null;
		cb?.Invoke();
	}

	// Disables _Process on stationary visual effects to avoid C# interop.
	public void OptimizeStationaryProcess()
	{
		if (AttachToBone || !IsInsideTree()) return;
		if (HasGameplayTickLogic || VfxCollision.DebugDrawHitboxes) return;
		if (TargetNode == null && FaceTargetNode == null && _isNoneTransition && !NoDuration && Duration > 0f)
		{
			var tree = GetTree();
			if (tree == null) return;

			int gen = _lifecycleGeneration;
			_stationaryProcessDisabled = true;
			SetProcess(false);
			tree.CreateTimer(Duration).Connect(SceneTreeTimer.SignalName.Timeout, Callable.From(() =>
			{
				if (GodotObject.IsInstanceValid(this) && !_isEnding && _lifecycleGeneration == gen)
				{
					EndEffect();
				}
			}));
		}
	}

	protected Vector3 GetEffectiveOffset(out Vector3? autoOrientFacing)
	{
		autoOrientFacing = null;
		if (!SpawnOffsetConfig.HasValue)
		{
			return Offset;
		}

		Node3D anchor = TargetNode ?? SourceNode ?? SourceUnit;
		SpawnOffsetConfig.Value.Resolve(anchor, out Vector3 relOffset, out Vector3 relFacing);
		if (SpawnOffsetConfig.Value.AutoOrient)
		{
			autoOrientFacing = relFacing;
		}
		return Offset + relOffset;
	}

	protected void SyncBoneAttachmentTransform()
	{
		if (!AttachToBone || !FollowTarget || TargetNode is not UnitBase unit
			|| !GodotObject.IsInstanceValid(unit) || !unit.IsInsideTree() || !IsInsideTree()) return;

		string attachment = string.IsNullOrEmpty(AttachmentName) || AttachmentName == "origin" ? "weapon" : AttachmentName;
		Transform3D boneXf = unit.GetAttachmentWorldTransform(attachment);
		Basis boneBasis = boneXf.Basis.Orthonormalized();
		Basis localRot = Basis.FromEuler(new Vector3(
			Mathf.DegToRad(VfxRotation.X), Mathf.DegToRad(VfxRotation.Y), Mathf.DegToRad(VfxRotation.Z)));
		Vector3 scale = Scale == Vector3.Zero ? BaseScale : Scale;
		GlobalTransform = new Transform3D((boneBasis * localRot).Scaled(scale), boneXf.Origin + GetEffectiveOffset(out _));
	}

	protected virtual void UpdateEffect(float dt)
	{
		if (TargetNode != null && GodotObject.IsInstanceValid(TargetNode) && !TargetNode.IsQueuedForDeletion())
		{
			if (TargetNode is UnitBase deadUnit && deadUnit.Stats != null && deadUnit.Stats.IsDead)
			{
				if (!UsesCombatLifecycle) FollowTarget = false;
				if (EndOnTargetDeath && NoDuration && this is not ProjectileEffect)
				{
					if (!_isEnding)
					{
						EndEffect(immediate: false);
					}
					return;
				}
			}

			if (AttachToBone && TargetNode is UnitBase)
			{
				SyncBoneAttachmentTransform();
				return;
			}

			bool shouldUpdatePos = FollowTarget || (!string.IsNullOrEmpty(AttachmentName) && _elapsed == 0f);
			if (shouldUpdatePos && IsInsideTree())
			{
				Vector3 effOffset = GetEffectiveOffset(out _);
				Vector3 targetWorldPos;
				if (!string.IsNullOrEmpty(AttachmentName) && AttachmentName != "origin" && AttachmentName != "ground" && AttachmentName != "root" && TargetNode is UnitBase u)
				{
					targetWorldPos = u.GetAttachmentWorldPosition(AttachmentName) + effOffset;
				}
				else if (TargetNode is UnitBase targetUnit && TargetNode.IsInsideTree())
				{
					targetWorldPos = targetUnit.GetVisualWorldPosition() + effOffset;
				}
				else if (TargetNode != null && TargetNode.IsInsideTree())
				{
					targetWorldPos = TargetNode.GlobalPosition + effOffset;
				}
				else
				{
					targetWorldPos = (TargetNode != null && !TargetNode.IsInsideTree()) ? TargetNode.Position + effOffset : (IsInsideTree() ? GlobalPosition : Position);
				}

				// Don't warp to (0, 0, 0) if attachment failed and TargetNode is elsewhere
				if (targetWorldPos.LengthSquared() > 0.001f || (TargetNode != null && TargetNode.IsInsideTree() && TargetNode.GlobalPosition.LengthSquared() < 0.001f))
				{
					if (IsInsideTree())
					{
						GlobalPosition = targetWorldPos;
					}
					else
					{
						Position = targetWorldPos;
					}
				}
			}
		}

		UpdateBasis();
	}

	public virtual void SnapToAttachment()
	{
		if (!IsInsideTree()) return;
		if (AttachToBone && TargetNode is UnitBase)
		{
			SyncBoneAttachmentTransform();
			return;
		}

		if (TargetNode != null && GodotObject.IsInstanceValid(TargetNode) && !TargetNode.IsQueuedForDeletion())
		{
			Vector3 effOffset = GetEffectiveOffset(out _);
			Vector3 targetWorldPos;
			string att = AttachmentName;
			bool useAttachment = !string.IsNullOrEmpty(att) && att != "origin" && att != "ground" && att != "root";
			if (useAttachment && TargetNode is UnitBase u)
			{
				targetWorldPos = u.GetAttachmentWorldPosition(att) + effOffset;
			}
			else if (TargetNode is UnitBase targetUnit && TargetNode.IsInsideTree())
			{
				targetWorldPos = targetUnit.GetVisualWorldPosition() + effOffset;
			}
			else if (TargetNode.IsInsideTree())
			{
				targetWorldPos = TargetNode.GlobalPosition + effOffset;
			}
			else
			{
				targetWorldPos = TargetNode.Position + effOffset;
			}

			if (targetWorldPos.LengthSquared() > 0.001f || (TargetNode.IsInsideTree() && TargetNode.GlobalPosition.LengthSquared() < 0.001f))
			{
				GlobalPosition = targetWorldPos;
			}
		}

		UpdateBasis();
	}

	protected virtual void UpdateBasis()
	{
		if (!IsInsideTree() || (AttachToBone && TargetNode is UnitBase)) return;

		if (BasisMode == EffectBasisMode.WorldFixed)
		{
			if (HasExplicitRotation && !_rotationInitialized)
			{
				if (IsInsideTree())
				{
					GlobalRotation = new Vector3(
						Mathf.DegToRad(_vfxRotation.X),
						Mathf.DegToRad(_vfxRotation.Y),
						Mathf.DegToRad(_vfxRotation.Z)
					);
				}
				else
				{
					RotationDegrees = _vfxRotation;
				}
				_rotationInitialized = true;
			}
			return;
		}

		if (BasisMode == EffectBasisMode.HostMatching)
		{
			if (!RotateWithUnit)
			{
				if (HasExplicitRotation && !_rotationInitialized)
				{
					if (IsInsideTree())
					{
						GlobalRotation = new Vector3(
							Mathf.DegToRad(_vfxRotation.X),
							Mathf.DegToRad(_vfxRotation.Y),
							Mathf.DegToRad(_vfxRotation.Z)
						);
					}
					else
					{
						RotationDegrees = _vfxRotation;
					}
					_rotationInitialized = true;
				}
				return;
			}

			if (TargetNode != null && GodotObject.IsInstanceValid(TargetNode) && !TargetNode.IsQueuedForDeletion() && TargetNode.IsInsideTree())
			{
				Basis hostBasis = TargetNode.GlobalTransform.Basis;
				if (HasExplicitRotation && _vfxRotation.LengthSquared() > 0.0001f)
				{
					Vector3 rotRad = new Vector3(
						Mathf.DegToRad(_vfxRotation.X),
						Mathf.DegToRad(_vfxRotation.Y),
						Mathf.DegToRad(_vfxRotation.Z)
					);
					hostBasis = hostBasis * Basis.FromEuler(rotRad, EulerOrder.Yxz);
				}
				GlobalBasis = hostBasis;
			}
			return;
		}

		// EffectBasisMode.AimAtTarget (default)
		ApplyDefaultTargetFacing();
	}

	private Vector3 ResolveFacingAttachment(UnitBase unit)
	{
		Vector3 position = unit.GetAttachmentWorldPosition("chest");
		if (_resolvingSimulationTransform && unit.IsInsideTree()) position += unit.GlobalPosition - unit.GetVisualWorldPosition();
		return position;
	}

	protected virtual void ApplyDefaultTargetFacing()
	{
		if (!FollowTarget && _elapsed > 0.01f) return;

		// Auto-orient facing from SpawnOffset when following anchor unit
		if (SpawnOffsetConfig.HasValue && SpawnOffsetConfig.Value.AutoOrient && !HasExplicitFacingDirection)
		{
			GetEffectiveOffset(out Vector3? autoFacing);
			if (autoFacing.HasValue && autoFacing.Value.LengthSquared() > 0.0001f)
			{
				ApplyFacingDirection(autoFacing.Value);
				_facingInitialized = true;
				return;
			}
		}

		if (HasExplicitFacingDirection && _facingInitialized) return;

		Vector3 facingVector = Vector3.Zero;

		if (HasExplicitFacingDirection && _facingDirection.LengthSquared() > 0.0001f)
		{
			facingVector = _facingDirection;
			_facingInitialized = true;
		}
		else
		{
			// Compute 3D facing direction from source to target
			Vector3 sourcePos = Vector3.Zero;
			bool hasSourcePos = false;

			if (SourceUnit != null && GodotObject.IsInstanceValid(SourceUnit) && !SourceUnit.IsQueuedForDeletion())
			{
				sourcePos = ResolveFacingAttachment(SourceUnit);
				hasSourcePos = true;
			}
			else if (SourceNode != null && GodotObject.IsInstanceValid(SourceNode) && !SourceNode.IsQueuedForDeletion())
			{
				sourcePos = SourceNode is UnitBase u
					? ResolveFacingAttachment(u)
					: (SourceNode.IsInsideTree() ? SourceNode.GlobalPosition : SourceNode.Position);
				hasSourcePos = true;
			}
			else if (SourcePos != Vector3.Zero)
			{
				sourcePos = SourcePos;
				hasSourcePos = true;
			}

			Vector3 targetWorldPos = Vector3.Zero;
			bool hasTargetPos = false;

			if (FaceTargetNode != null && GodotObject.IsInstanceValid(FaceTargetNode) && !FaceTargetNode.IsQueuedForDeletion())
			{
				targetWorldPos = FaceTargetNode is UnitBase u
					? ResolveFacingAttachment(u)
					: (FaceTargetNode.IsInsideTree() ? FaceTargetNode.GlobalPosition : FaceTargetNode.Position);
				hasTargetPos = true;
			}
			else if (TargetNode != null && GodotObject.IsInstanceValid(TargetNode) && !TargetNode.IsQueuedForDeletion())
			{
				targetWorldPos = TargetNode is UnitBase u
					? ResolveFacingAttachment(u)
					: (TargetNode.IsInsideTree() ? TargetNode.GlobalPosition : TargetNode.Position);
				hasTargetPos = true;
			}
			else if (TargetUnit != null && GodotObject.IsInstanceValid(TargetUnit) && !TargetUnit.IsQueuedForDeletion())
			{
				targetWorldPos = ResolveFacingAttachment(TargetUnit);
				hasTargetPos = true;
			}
			else if (TargetPos != Vector3.Zero)
			{
				targetWorldPos = TargetPos;
				hasTargetPos = true;
			}
			else if (SourceUnit?.CombatAI?.CurrentTarget != null)
			{
				var aiTarget = SourceUnit.CombatAI.CurrentTarget;
				if (GodotObject.IsInstanceValid(aiTarget) && !aiTarget.IsQueuedForDeletion())
				{
					targetWorldPos = ResolveFacingAttachment(aiTarget);
					hasTargetPos = true;
				}
			}

			if (_facingInitialized && hasSourcePos && hasTargetPos)
			{
				if ((sourcePos - _lastFacingSourcePos).LengthSquared() < 0.0025f &&
				    (targetWorldPos - _lastFacingTargetPos).LengthSquared() < 0.0025f)
				{
					return;
				}
			}
			_lastFacingSourcePos = sourcePos;
			_lastFacingTargetPos = targetWorldPos;
			_facingInitialized = true;

			// Resolve facing vector from source, target, or effect position
			Vector3 myPos = IsInsideTree() ? GlobalPosition : Position;
			if (hasSourcePos && hasTargetPos && (targetWorldPos - sourcePos).LengthSquared() > 0.0001f)
			{
				facingVector = targetWorldPos - sourcePos;
			}
			else if (hasTargetPos && (targetWorldPos - myPos).LengthSquared() > 0.0001f)
			{
				facingVector = targetWorldPos - myPos;
			}
			else if (hasSourcePos && (myPos - sourcePos).LengthSquared() > 0.0001f)
			{
				facingVector = myPos - sourcePos;
			}
			else if (RotateWithUnit && hasSourcePos && SourceUnit != null && SourceUnit.IsInsideTree())
			{
				facingVector = -SourceUnit.GlobalTransform.Basis.Z;
			}
			else if (RotateWithUnit && hasTargetPos && TargetNode != null && TargetNode.IsInsideTree())
			{
				facingVector = -TargetNode.GlobalTransform.Basis.Z;
			}
		}

		if (facingVector.LengthSquared() <= 0.0001f)
		{
			if (RotateWithUnit && TargetNode != null && GodotObject.IsInstanceValid(TargetNode) && !TargetNode.IsQueuedForDeletion())
			{
				if (IsInsideTree() && TargetNode.IsInsideTree())
				{
					GlobalRotation = TargetNode.GlobalRotation;
				}
				else
				{
					Rotation = TargetNode.Rotation;
				}
			}
			else if (HasExplicitRotation && !_rotationInitialized)
			{
				if (IsInsideTree())
				{
					GlobalRotation = new Vector3(
						Mathf.DegToRad(_vfxRotation.X),
						Mathf.DegToRad(_vfxRotation.Y),
						Mathf.DegToRad(_vfxRotation.Z)
					);
				}
				else
				{
					RotationDegrees = _vfxRotation;
				}
				_rotationInitialized = true;
			}
			return;
		}

		Vector3 forward = facingVector.Normalized();
		Vector3 up = Mathf.Abs(forward.Dot(Vector3.Up)) > 0.99f ? Vector3.Forward : Vector3.Up;
		Basis baseBasis = Basis.LookingAt(forward, up);

		// VFXrotation applied as an offset that works with facing direction
		if (HasExplicitRotation || _vfxRotation.LengthSquared() > 0.0001f)
		{
			Vector3 rotRad = new Vector3(
				Mathf.DegToRad(_vfxRotation.X),
				Mathf.DegToRad(_vfxRotation.Y),
				Mathf.DegToRad(_vfxRotation.Z)
			);
			baseBasis = baseBasis * Basis.FromEuler(rotRad, EulerOrder.Yxz);
		}

		Vector3 currentScale = ScaleOnUnit ? BaseScale * GetEffectiveUnitScaleMultiplier() : BaseScale;
		if (_hasScaleTransition)
		{
			float factor = _lastTransitionFactor > 0f ? _lastTransitionFactor : CalculateTransitionFactor();
			currentScale *= Mathf.Max(0.001f, factor);
		}
		if (currentScale != Vector3.Zero)
		{
			baseBasis = baseBasis.ScaledLocal(currentScale);
		}

		if (IsInsideTree())
		{
			GlobalBasis = baseBasis;
		}
		else
		{
			Basis = baseBasis;
		}
	}

	protected float CalculateTransitionFactor()
	{
		if (_isNoneTransition)
		{
			return 1.0f;
		}

		float transDur = Mathf.Max(0.01f, TransitionDuration);
		if (ProjectileSpeed > 0.001f && Duration > 0.05f)
		{
			float speedRatio = ProjectileSpeed / 18.0f;
			if (speedRatio > 0.01f) transDur /= speedRatio;
		}
		float maxTrans = Duration > 0.05f ? Duration * 0.45f : transDur;
		transDur = Mathf.Min(transDur, maxTrans);

		float visElapsed = VisualElapsed;
		float inFactor = transDur > 0f ? Mathf.Clamp(visElapsed / transDur, 0f, 1f) : 1f;
		float outFactor = (!NoDuration && Duration > 0f && transDur > 0f)
			? Mathf.Clamp((Duration - visElapsed) / transDur, 0f, 1f)
			: 1.0f;
		float factor = Mathf.Min(inFactor, outFactor);

		// Smoothstep curve for organic transition
		return factor * factor * (3f - 2f * factor);
	}

	protected virtual void ApplyTransition(float factor)
	{
		if (_isNoneTransition) return;

		// Skip microscopic delta updates to save CPU
		if (Mathf.Abs(factor - _lastTransitionFactor) < 0.003f) return;
		_lastTransitionFactor = factor;

		Vector3 effectiveScale = ScaleOnUnit ? BaseScale * GetEffectiveUnitScaleMultiplier() : BaseScale;

		if (_hasScaleTransition)
		{
			Scale = effectiveScale * Mathf.Max(0.001f, factor);
		}

		if (_hasFadeTransition)
		{
			if (_cachedGeometries.Count == 0)
			{
				CollectGeometries(this);
			}
			float transparency = 1.0f - factor;
			for (int i = 0; i < _cachedGeometries.Count; i++)
			{
				var g = _cachedGeometries[i];
				if (g != null && GodotObject.IsInstanceValid(g))
				{
					if (Mathf.Abs(g.Transparency - transparency) > 0.005f)
					{
						g.Transparency = transparency;
					}
				}
			}
		}
	}

	protected static void SetGeometryTransparency(Node node, float transparency)
	{
		if (node == null || IsDebugHitboxNode(node)) return;
		if (node is GeometryInstance3D geom)
		{
			geom.Transparency = transparency;
		}
		int count = node.GetChildCount();
		for (int i = 0; i < count; i++)
		{
			SetGeometryTransparency(node.GetChild(i), transparency);
		}
	}

	public virtual void ApplyAnimationDurationAndLoop(Node rootNode = null)
	{
		float speedMultiplier = AnimationSpeed <= 0.001f ? 1.0f : AnimationSpeed;
		bool useCached = (rootNode == null || ReferenceEquals(rootNode, this)) && _hasCollectedOnce;

		List<AnimationPlayer> players;
		if (useCached)
		{
			for (int i = 0; i < _cachedSpeedNodes.Count; i++)
			{
				var sn = _cachedSpeedNodes[i];
				if (sn != null && GodotObject.IsInstanceValid(sn))
				{
					sn.Set(ParticleSpeedKey, speedMultiplier);
				}
			}
			for (int i = 0; i < _cachedGpuParticles.Count; i++)
			{
				var gpu = _cachedGpuParticles[i];
				if (gpu != null && GodotObject.IsInstanceValid(gpu))
				{
					gpu.SpeedScale = speedMultiplier;
				}
			}
			for (int i = 0; i < _cachedCpuParticles.Count; i++)
			{
				var cpu = _cachedCpuParticles[i];
				if (cpu != null && GodotObject.IsInstanceValid(cpu))
				{
					cpu.SpeedScale = speedMultiplier;
				}
			}
			players = _cachedAnimPlayers;
		}
		else
		{
			Node targetRoot = rootNode ?? this;
			ApplyParticleSpeedScale(targetRoot, speedMultiplier);
			_scratchAnimPlayers.Clear();
			CollectAnimationPlayers(targetRoot, _scratchAnimPlayers);
			players = _scratchAnimPlayers;
		}

		if (players.Count == 0)
		{
			if (!useCached) _scratchAnimPlayers.Clear();
			return;
		}

		float targetDuration = (NoDuration || Duration <= 0.01f) ? 0f : Duration;

		for (int i = 0; i < players.Count; i++)
		{
			var ap = players[i];
			if (ap == null || !GodotObject.IsInstanceValid(ap)) continue;

			var animList = ap.GetAnimationList();
			if (animList == null || animList.Length == 0) continue;

			// 1. Configure loop mode on all animations in this player
			foreach (var name in animList)
			{
				var anim = ap.GetAnimation(name);
				if (anim != null)
				{
					var loopMode = LoopAnimation ? Animation.LoopModeEnum.Linear : Animation.LoopModeEnum.None;
					if (anim.LoopMode != loopMode) anim.LoopMode = loopMode;
				}
			}

			// 2. Identify active or best animation to play
			string playAnim = ap.CurrentAnimation;
			if (string.IsNullOrEmpty(playAnim) || !ap.IsPlaying())
			{
				if (ap.HasAnimation("Stand")) playAnim = "Stand";
				else if (ap.HasAnimation("stand")) playAnim = "stand";
				else if (ap.HasAnimation("idle")) playAnim = "idle";
				else if (ap.HasAnimation("play")) playAnim = "play";
				else if (ap.HasAnimation("slash")) playAnim = "slash";
				else playAnim = animList[0];
			}

			// 3. Stretch animation so one cycle matches targetDuration
			var activeAnim = ap.GetAnimation(playAnim);
			if (activeAnim != null && ExtendAnimationToDuration && targetDuration > 0.01f)
			{
				float animLen = (float)activeAnim.Length;
				if (animLen > 0.01f)
				{
					// Match one animation cycle to targetDuration
					float baseSpeed = animLen / targetDuration;
					ap.SpeedScale = baseSpeed * speedMultiplier;
				}
				else
				{
					ap.SpeedScale = speedMultiplier;
				}
			}
			else
			{
				ap.SpeedScale = speedMultiplier;
			}

			// 4. Ensure playback starts on loop
			if (!string.IsNullOrEmpty(playAnim) && !ap.IsPlaying())
			{
				ap.Play(playAnim);
			}
		}

		if (!useCached)
		{
			_scratchAnimPlayers.Clear();
		}
	}

	protected static void CollectAnimationPlayers(Node node, List<AnimationPlayer> list)
	{
		if (node == null || !GodotObject.IsInstanceValid(node)) return;
		if (node is AnimationPlayer ap && !list.Contains(ap))
		{
			list.Add(ap);
		}
		int count = node.GetChildCount();
		for (int i = 0; i < count; i++)
		{
			CollectAnimationPlayers(node.GetChild(i), list);
		}
	}

	protected static void ApplyParticleSpeedScale(Node node, float speedScale)
	{
		if (node == null || !GodotObject.IsInstanceValid(node)) return;

		// Set custom speed property on controller scripts if present
		if (node.GetScript().VariantType != Variant.Type.Nil)
		{
			var speedVariant = node.Get(ParticleSpeedKey);
			if (speedVariant.VariantType == Variant.Type.Float || speedVariant.VariantType == Variant.Type.Int)
			{
				node.Set(ParticleSpeedKey, speedScale);
			}
		}

		if (node is GpuParticles3D gpu)
		{
			gpu.SpeedScale = speedScale;
		}
		else if (node is CpuParticles3D cpu)
		{
			cpu.SpeedScale = speedScale;
		}
		int count = node.GetChildCount();
		for (int i = 0; i < count; i++)
		{
			ApplyParticleSpeedScale(node.GetChild(i), speedScale);
		}
	}

	private static void ApplyLayerOrderToMaterial(Material mat, int order, int clampedPriority)
	{
		// No-op: avoid mutating shared materials; SortingOffset handles order.
	}

	private static void ApplyLayerOrderToMeshMaterials(Mesh mesh, int order, int priority)
	{
		// NO-OP: Avoid modifying shared mesh asset materials.
	}

	public static void ApplyLayerOrder(Node node, int order)
	{
		if (node == null || !GodotObject.IsInstanceValid(node) || IsDebugHitboxNode(node)) return;
		if (node is UnitBase) return;

		if (node is VisualInstance3D vi)
		{
			vi.SortingOffset = order * 1.0f;
		}

		int clampedPriority = Mathf.Clamp(order, -128, 127);

		if (node is SpriteBase3D sprite)
		{
			sprite.RenderPriority = clampedPriority;
			sprite.NoDepthTest = order > 0;
		}

		if (node is GeometryInstance3D geom)
		{
			if (geom.MaterialOverride != null)
			{
				ApplyLayerOrderToMaterial(geom.MaterialOverride, order, clampedPriority);
			}
			if (geom.MaterialOverlay != null)
			{
				ApplyLayerOrderToMaterial(geom.MaterialOverlay, order, clampedPriority);
			}
		}

		if (node is MeshInstance3D mi && mi.Mesh != null)
		{
			for (int i = 0; i < mi.Mesh.GetSurfaceCount(); i++)
			{
				var mat = mi.GetSurfaceOverrideMaterial(i) ?? mi.Mesh.SurfaceGetMaterial(i);
				if (mat != null)
				{
					ApplyLayerOrderToMaterial(mat, order, clampedPriority);
				}
			}
			if (mi.Mesh is PrimitiveMesh pm && pm.Material != null)
			{
				ApplyLayerOrderToMaterial(pm.Material, order, clampedPriority);
			}
		}
		else if (node is GpuParticles3D gpu)
		{
			// Only access DrawPass1 to avoid out-of-bounds errors on 1-pass effects.
			if (gpu.DrawPasses > 0)
			{
				ApplyLayerOrderToMeshMaterials(gpu.DrawPass1, order, clampedPriority);
			}
		}
		else if (node is CpuParticles3D cpu)
		{
			ApplyLayerOrderToMeshMaterials(cpu.Mesh, order, clampedPriority);
		}

		int count = node.GetChildCount();
		for (int i = 0; i < count; i++)
		{
			ApplyLayerOrder(node.GetChild(i), order);
		}
	}

	public virtual void ResetForReuse()
	{
		_isResetting = true;
		try
		{
			_elapsed = 0f;
			_isEnding = false;
			_lastTransitionFactor = -1f;
			_facingInitialized = false;
			_rotationInitialized = false;
			_lastFacingSourcePos = Vector3.Zero;
			_lastFacingTargetPos = Vector3.Zero;
			_vfxRotation = Vector3.Zero;
			_facingDirection = Vector3.Zero;
			_layerOrder = 0;
			_scaleOnUnit = false;
			_scaleUnitRole = VfxUnitRole.Target;
			HasExplicitFacingDirection = false;
			HasExplicitRotation = false;

			Duration = 1.5f;
			NoDuration = false;
			VfxId = "";
			Mui = false;
			FollowTarget = true;
			AttachToBone = false;
			EndOnTargetDeath = true;
			AutoFreeOnEnd = true;
			LoopAnimation = true;
			ExtendAnimationToDuration = true;
			AnimationSpeed = 1f;
			ProjectileSpeed = 0f;
			TransitionType = "fade_scale";
			TransitionDuration = 0.25f;
			TargetLocked = true;
			AttachmentName = "";
			BasisMode = EffectBasisMode.AimAtTarget;
			RotateWithUnit = false;
			BaseScale = Vector3.One;

			Offset = Vector3.Zero;
			SpawnOffsetConfig = null;
			bool customHitboxUsed = CustomHitbox.HasValue;
			CustomHitbox = null;
			if (!_hasCollectedOnce || customHitboxUsed)
			{
				ResolvedBaseHitbox = default;
			}
			HitInterval = 0f;
			HitRequireEnemy = true;
			ClearHitListeners();
			_overlapHitTimes.Clear();
			_overlapUnits.Clear();
			_hasLastWorldBox = false;
			if (_debugHitboxMesh != null && GodotObject.IsInstanceValid(_debugHitboxMesh))
			{
				_debugHitboxMesh.Visible = false;
			}
			_debugMeshVisible = false;
			VfxSimulationManager.UnregisterOverlap(this);
			TargetNode = null;
			FaceTargetNode = null;
			SourceNode = null;
			SourcePos = Vector3.Zero;
			TargetPos = Vector3.Zero;
			SourceUnit = null;
			TargetUnit = null;
			AffectedUnit = null;
			ScaleUnit = null;
			OnFinished = null;
			_lifecycleGeneration++;
			_stationaryProcessDisabled = false;
			TrailVfx = "";
			TrailVfxScale = Vector3.One;
			TrailVfxColor = default;
			TrailVfxProfile = null;

			if (_trailVfxNode != null && GodotObject.IsInstanceValid(_trailVfxNode))
			{
				_trailVfxNode.QueueFree();
			}
			_trailVfxNode = null;

			SetScale(Vector3.One);
			RotationDegrees = Vector3.Zero;
			Visible = false;
			SetProcess(true);
			if (_childEnteredConnected)
			{
				ChildEnteredTree -= OnChildEntered;
				_childEnteredConnected = false;
			}
			RequestReady();
			ApplyLayerOrder(this, 0);

			if (_hasCollectedOnce)
			{
				PruneInvalidCachedNodes();
			}
			else
			{
				_cachedGeometries.Clear();
				_cachedFullLodBiases.Clear();
				_cachedGpuParticles.Clear();
				_cachedCpuParticles.Clear();
				_cachedAnimPlayers.Clear();
				_cachedLights.Clear();
				_cachedLightDefaultVisible.Clear();
				_cachedSpeedNodes.Clear();
				CollectGeometries(this);
			}

			// Restore any POV-culled children before returning/reusing from pool
			for (int i = 0; i < _cachedGpuParticles.Count; i++)
			{
				var gpu = _cachedGpuParticles[i];
				gpu.ProcessMode = ProcessModeEnum.Inherit;
				gpu.AmountRatio = 1.0f;
			}
			for (int i = 0; i < _cachedCpuParticles.Count; i++)
			{
				_cachedCpuParticles[i].ProcessMode = ProcessModeEnum.Inherit;
			}
			for (int i = 0; i < _cachedAnimPlayers.Count; i++)
			{
				_cachedAnimPlayers[i].ProcessMode = ProcessModeEnum.Inherit;
			}
			for (int i = 0; i < _cachedLights.Count; i++)
			{
				_cachedLights[i].Visible = i < _cachedLightDefaultVisible.Count && _cachedLightDefaultVisible[i];
			}

			CurrentPovTier = PovVisibilityTier.Full;
			_povTierApplied = false;
			_povTickAccum = 0f;
			_cachedBoardId = -1;

			for (int i = 0; i < _cachedGeometries.Count; i++)
			{
				_cachedGeometries[i].Transparency = 0.0f;
			}

			UpdateTransitionFlags();
		}
		finally
		{
			_isResetting = false;
		}
	}

	public virtual string GetPoolKey() => "";

	protected static void ReplaySceneChild(Node node)
	{
		if (node == null || !GodotObject.IsInstanceValid(node) || IsDebugHitboxNode(node)) return;

		if (node is Node3D n3d)
		{
			n3d.Visible = true;
		}

		if (node is GeometryInstance3D geom)
		{
			geom.Transparency = 0.0f;
		}

		if (node.HasMethod("clear"))
		{
			node.Call("clear");
			if (node.HasMethod("start"))
			{
				node.Call("start");
				return;
			}
		}

		if (node.HasMethod("replay"))
		{
			node.Call("replay");
			return;
		}

		if (node.HasMethod("play") && node is not AnimationPlayer && node is not AudioStreamPlayer && node is not AudioStreamPlayer2D && node is not AudioStreamPlayer3D)
		{
			node.Call("play");
			return;
		}

		if (node.HasMethod("restart"))
		{
			node.Call("restart");
			return;
		}

		if (node is AnimationPlayer ap)
		{
			string animName = !string.IsNullOrEmpty(ap.Autoplay) && ap.HasAnimation(ap.Autoplay)
				? ap.Autoplay
				: (!string.IsNullOrEmpty(ap.AssignedAnimation) && ap.HasAnimation(ap.AssignedAnimation)
					? ap.AssignedAnimation
					: null);
			if (string.IsNullOrEmpty(animName))
			{
				var anims = ap.GetAnimationList();
				if (anims.Length > 0) animName = anims[0];
			}
			if (!string.IsNullOrEmpty(animName))
			{
				ap.Stop();
				ap.Play(animName);
				ap.Seek(0.0, true);
			}
			return;
		}

		if (node is GpuParticles3D gpu)
		{
			gpu.Restart();
			gpu.Emitting = true;
			return;
		}
		else if (node is CpuParticles3D cpu)
		{
			cpu.Restart();
			cpu.Emitting = true;
			return;
		}

		int count = node.GetChildCount();
		for (int i = 0; i < count; i++) ReplaySceneChild(node.GetChild(i));
	}

	// Smoothly fades out transparency (and scale) before releasing the VFX.
	public virtual void FadeOut(float fadeDuration = 0.25f)
	{
		if (_isEnding) return;
		_isEnding = true;
		SetProcess(false);
		SetPhysicsProcess(false);
		OnFinished?.Invoke();
		OnFinished = null;

		LoopAnimation = false;
		StopAndCalculateRemainingTime(this);

		if (!AutoFreeOnEnd) return;
		if (!IsInsideTree() || CurrentPovTier == PovVisibilityTier.Culled)
		{
			VFX.ReleaseEffect(this);
			return;
		}

		float duration = Mathf.Max(0.01f, fadeDuration);
		_hasFadeTransition = true;
		_isNoneTransition = false;

		if (_cachedGeometries.Count == 0)
		{
			CollectGeometries(this);
		}

		float currentFactor = _lastTransitionFactor > 0.02f ? _lastTransitionFactor : 1.0f;

		var tween = CreateTween();
		if (tween != null && tween.IsValid())
		{
			tween.TweenMethod(Callable.From<float>(f => ApplyTransition(f)), currentFactor, 0.0f, duration);
			tween.TweenCallback(Callable.From(() => VFX.ReleaseEffect(this)));
		}
		else
		{
			VFX.ReleaseEffect(this);
		}
	}

	public void Despawn(float fadeDuration = 0.25f) => FadeOut(fadeDuration);
	public void FadeOutAndDespawn(float fadeDuration = 0.25f) => FadeOut(fadeDuration);
	public void FadeOutAndFree(float fadeDuration = 0.25f) => FadeOut(fadeDuration);
	public void PreventInstantDespawn(float fadeDuration = 0.25f) => FadeOut(fadeDuration);

	public virtual void EndEffect(bool immediate = false)
	{
		if (_isEnding) return;
		VfxSimulationManager.UnregisterOverlap(this);
		if (_debugMeshVisible && _debugHitboxMesh != null && GodotObject.IsInstanceValid(_debugHitboxMesh))
		{
			_debugHitboxMesh.Visible = false;
			_debugMeshVisible = false;
		}

		if (immediate || !AutoFreeOnEnd)
		{
			if (!immediate) StopAndCalculateRemainingTime(this);
			_isEnding = true;
			SetProcess(false);
			SetPhysicsProcess(false);
			OnFinished?.Invoke();
			OnFinished = null;
			if (AutoFreeOnEnd)
			{
				VFX.ReleaseEffect(this);
			}
			return;
		}

		// Release directly if natural duration already faded alpha to 0
		if (!NoDuration && Duration > 0f && _elapsed >= Duration - 0.05f && _lastTransitionFactor >= 0f && _lastTransitionFactor <= 0.02f)
		{
			StopAndCalculateRemainingTime(this);
			_isEnding = true;
			SetProcess(false);
			SetPhysicsProcess(false);
			OnFinished?.Invoke();
			OnFinished = null;
			VFX.ReleaseEffect(this);
			return;
		}

		float transDur = TransitionDuration > 0.01f ? TransitionDuration : 0.25f;
		FadeOut(transDur);
	}

	private static float StopAndCalculateRemainingTime(Node node)
	{
		if (node == null || !GodotObject.IsInstanceValid(node)) return 0f;

		float maxRemaining = 0f;

		// 1. If node has custom stop(), invoke it
		if (node.HasMethod("stop"))
		{
			node.Call("stop");
			if (node.HasMethod("duration"))
			{
				var durVar = node.Call("duration");
				if (durVar.VariantType == Variant.Type.Float || durVar.VariantType == Variant.Type.Int)
				{
					maxRemaining = Mathf.Max(maxRemaining, (float)durVar);
				}
			}
		}

		// 2. AnimationPlayers: stop looping and measure remaining time
		if (node is AnimationPlayer ap && ap.IsPlaying())
		{
			string currentAnim = ap.CurrentAnimation;
			if (!string.IsNullOrEmpty(currentAnim) && ap.HasAnimation(currentAnim))
			{
				var anim = ap.GetAnimation(currentAnim);
				if (anim != null)
				{
					if (anim.LoopMode != Animation.LoopModeEnum.None) anim.LoopMode = Animation.LoopModeEnum.None;
					float len = (float)anim.Length;
					float pos = (float)ap.CurrentAnimationPosition;
					float speed = Mathf.Max(0.001f, MathF.Abs(ap.SpeedScale));
					float remaining = Mathf.Max(0f, len - pos) / speed;
					maxRemaining = Mathf.Max(maxRemaining, remaining);
				}
			}
		}

		// 3. Particles: stop emitting and let active particles finish
		if (node is GpuParticles3D gpu)
		{
			gpu.Emitting = false;
			maxRemaining = Mathf.Max(maxRemaining, (float)gpu.Lifetime);
		}
		else if (node is CpuParticles3D cpu)
		{
			cpu.Emitting = false;
			maxRemaining = Mathf.Max(maxRemaining, (float)cpu.Lifetime);
		}

		// 4. Recurse through children
		int count = node.GetChildCount();
		for (int i = 0; i < count; i++)
		{
			float childRemaining = StopAndCalculateRemainingTime(node.GetChild(i));
			maxRemaining = Mathf.Max(maxRemaining, childRemaining);
		}

		return maxRemaining;
	}
}

