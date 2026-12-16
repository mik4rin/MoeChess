using System;
using System.Collections.Generic;
using Godot;

public enum UnitState
{
	Benched,
	OnField,
	Dragging
}

// Extend UnitBase in a separate file for new unit behavior.

// Optional field placement settings for a unit spawned by another unit.
public sealed class UnitSpawnOptions
{
    // Local field hex as (row, column). Takes precedence over Position.
    public Vector2I? Hex { get; set; }

    // World position for nearest free hex, or exact if AllowOccupiedHex.
    public Vector3? Position { get; set; }

    // Allow spawning on an occupied hex without claiming occupancy.
    public bool AllowOccupiedHex { get; set; }

    // Vertical offset applied after resolving the field hex or position.
    public float HeightOffset { get; set; }
}

public abstract partial class UnitBase : CharacterBody3D
{
	[Signal] public delegate void UnitInspectedEventHandler(UnitBase unit);

	internal bool LastHitHadShield { get; private set; }
	private static long _nextDeployOrder;
	internal long LastDeployedOrder { get; set; }
	internal void MarkFieldDeployed() => LastDeployedOrder = ++_nextDeployOrder;

	// Unit Properties (Modifiable at runtime & in Inspector)
	[ExportGroup("Unit Identity")]
	[Export] public string UnitName { get; set; } = "BaseUnit";

    // True for SpawnUnit summons excluded from board snapshots.
    public bool IsSpawnedUnit { get; private set; }

    // Whether players and other units may select or target this unit.
    public bool IsInteractable { get; internal set; } = true;

    // Remove this spawned unit when the current combat ends.
    public bool RemoveSpawnedUnitAfterCombat { get; private set; }

    private Timer _spawnLifetimeTimer;
    private int _spawnLifetimeHandle;
	[Export] public string IconPath { get; set; } = "";
	[Export] public int Cost { get; set; } = 1;
	private bool _isEnemyUnit = false;
	[Export]
	public bool IsEnemyUnit
	{
		get => _isEnemyUnit;
		set
		{
			if (_isEnemyUnit == value) return;
			_isEnemyUnit = value;
			if (IsInsideTree() && CachedMeshInstances.Count > 0)
			{
				UnitReadabilityManager.ApplyToUnit(this);
			}
		}
	}
	[Export] public string OwningPlayerName { get; set; } = "";
	private int _owningPlayerNumber = 1;
	[Export]
	public int OwningPlayerNumber
	{
		get => _owningPlayerNumber;
		set
		{
			if (_owningPlayerNumber == value) return;
			if (IsInsideTree()) UnregisterOwnerUnit(_owningPlayerNumber, this);
			_owningPlayerNumber = value;
			if (IsInsideTree()) RegisterOwnerUnit(_owningPlayerNumber, this);
			if (IsInsideTree() && CachedMeshInstances.Count > 0)
			{
				UnitReadabilityManager.ApplyToUnit(this);
			}
		}
	}
	[Export] public int NetworkInstanceId { get; set; } = 0;
	private int _spawnCount = 1;

	
	// Calculates the selling price of a unit based on its base cost and star level

	public int GetSellPrice() => CalculateSellPrice(Cost, Stats?.star_lv ?? 1);

	public static int CalculateSellPrice(int baseCost, int starLevel)
	{
		if (baseCost <= 0) return 0;
		return starLevel switch
		{
			3 => baseCost * UnitLevelManager.CopiesPerUpgrade * UnitLevelManager.CopiesPerUpgrade,
			2 => baseCost * UnitLevelManager.CopiesPerUpgrade,
			_ => baseCost
		};
	}
	private int _boardId = 1;
	[Export]
	public int BoardId
	{
		get => _boardId;
		set
		{
			if (_boardId != value)
			{
				if (_boardId > 0) UnregisterBoardUnit(_boardId, this);
				_boardId = value;
				if (_boardId > 0) RegisterBoardUnit(_boardId, this);
				if (IsInsideTree())
				{
					ApplyPovTier(PovRenderOptimizer.IsBoardViewed(_boardId) ? PovVisibilityTier.Full : PovVisibilityTier.Culled);
				}
			}
		}
	}

	internal bool IsChangingBoardParent { get; private set; }

	internal void ReparentForStage(Node parent)
	{
		if (GetParent() == parent) return;
		IsChangingBoardParent = true;
		try { Reparent(parent); }
		finally { IsChangingBoardParent = false; }
	}

	public string GetOwnerDescription()
	{
		if (IsEnemyUnit) return string.IsNullOrEmpty(OwningPlayerName) ? "Opponent / Enemy" : $"Opponent / Enemy ({OwningPlayerName})";
		if (!string.IsNullOrEmpty(OwningPlayerName)) return OwningPlayerName;
		return $"Player {OwningPlayerNumber} (Controlling Player)";
	}

	public float GetStat(string statName) => Stats.GetStat(statName);
	[ExportGroup("Ability")]
	public AbilityData Ability { get; set; } = new AbilityData();

	[ExportGroup("Ability Cast Time")]
	protected float _originalCastTime = -1f;

	[Export]
	public float CastTime
	{
		get => Ability != null && Ability.CastTime > 0.05f ? Ability.CastTime : (Stats?.cast_time ?? 0.5f);
		set => SetCastTime(value);
	}

	public virtual void SetCastTime(float castTime)
	{
		if (_originalCastTime < 0f)
		{
			_originalCastTime = Ability != null && Ability.CastTime > 0.05f ? Ability.CastTime : (Stats?.cast_time ?? 0.5f);
		}
		if (Stats != null) Stats.cast_time = castTime;
		if (Ability != null) Ability.CastTime = castTime;
	}

	public virtual void ResetCastTime()
	{
		if (_originalCastTime >= 0f)
		{
			if (Stats != null) Stats.cast_time = _originalCastTime;
			if (Ability != null) Ability.CastTime = _originalCastTime;
			_originalCastTime = -1f;
		}
	}
	public void SetStat(string statName, float value)
	{
		Stats.SetStat(statName, value);
		HealthBar3D?.UpdateBars();
	}
	public void ModifyStat(string statName, float delta)
	{
		Stats.ModifyStat(statName, delta);
		HealthBar3D?.UpdateBars();
	}

	[ExportGroup("Model & Scale")]
	private float _modelScale = 1.75f;

	[Export]
	public float ModelScale
	{
		get => _modelScale;
		set
		{
			_modelScale = value;
			UpdateDimensions();
		}
	}

	[ExportGroup("Collision Shape")]
	private float _collisionRadius = 0.4f;

	[Export]
	public float CollisionRadius
	{
		get => _collisionRadius;
		set
		{
			_collisionRadius = value;
			UpdateDimensions();
		}
	}

	private float _collisionHeight = 1.6f;

	[Export]
	public float CollisionHeight
	{
		get => _collisionHeight;
		set
		{
			_collisionHeight = value;
			UpdateDimensions();
		}
	}

	[ExportGroup("Facing Angles (Degrees)")]
	private float _benchFacingDegrees = -90f;

	[Export]
	public float BenchFacingDegrees
	{
		get => _benchFacingDegrees;
		set
		{
			_benchFacingDegrees = value;
			if (CurrentState == UnitState.Benched)
				SetFacingBench();
		}
	}

	private float _fieldFacingDegrees = 90f;

	[Export]
	public float FieldFacingDegrees
	{
		get => _fieldFacingDegrees;
		set
		{
			_fieldFacingDegrees = value;
			if (CurrentState == UnitState.OnField)
				SetFacingField();
		}
	}

	[ExportGroup("Drag & Snapping")]

	[Export] public float DragHeightOffset { get; set; } = 0.65f;

	[Export] public float SnapDuration { get; set; } = 0.22f;

	[ExportGroup("Outline & Highlight")]
	private bool _enableOutline = true;

	[Export]
	public bool EnableOutline
	{
		get => _enableOutline;
		set
		{
			_enableOutline = value;
			UpdateOutline();
		}
	}

	private Color _outlineColor = new Color(0.03f, 0.03f, 0.04f, 1.0f);

	[Export]
	public Color OutlineColor
	{
		get => _outlineColor;
		set
		{
			_outlineColor = value;
			UpdateOutline();
		}
	}

	private float _outlineThickness = 0.012f;

	[Export]
	public float OutlineThickness
	{
		get => _outlineThickness;
		set
		{
			_outlineThickness = value;
			UpdateOutline();
		}
	}

	private float _outlineDepthThreshold = 0.015f;

	[Export]
	public float OutlineDepthThreshold
	{
		get => _outlineDepthThreshold;
		set
		{
			_outlineDepthThreshold = value;
			UpdateOutline();
		}
	}


	[Export] public Godot.Collections.Array<string> ExcludedOutlineMeshes { get; set; } = new();

	[ExportGroup("Animation")]
	[Export] public float DefaultBlendTime { get; set; } = 0.2f;
	private bool _isPlayingStopAnim = false;

	public UnitStats Stats { get; protected set; } = new UnitStats();
	private UnitState _currentState = UnitState.Benched;
	public UnitState CurrentState
	{
		get => _currentState;
		set
		{
			if (_currentState != value)
			{
				_currentState = value;
				HealthBar3D?.UpdateBars();
				SetPhysicsProcess(false);

				// Benched units stay idle with AI and per-frame processing disabled.
				if (_currentState == UnitState.Benched)
				{
					PlayStand(true);
					if (CombatAI != null)
					{
						CombatAI.IsCombatActive = false;
						CombatAI.ClearCachedPath();
						CombatAI.CurrentTarget = null;
						CombatAI.ResetAttackTimer();
						CombatAI.AIState = CombatAIState.Idle;
						CombatAI.SetProcess(false);
					}
					SetProcess(false);
					SetPhysicsProcess(false);
				}
				else if (_currentState == UnitState.OnField)
				{
					// CombatAI runs via schedulers; keep per-node _Process disabled.
					CombatAI?.SetProcess(false);
					RefreshBuffProcessState();
				}
			}
		}
	}

	public void OnRevived()
	{
		Stats.health_current = Mathf.Max(1, Stats.health_total);
		SetPhysicsProcess(false);
		CombatAI?.SetProcess(false);
	}

	public void OnSummoned(bool inCombat)
	{
		IsSummonedUnit = true;
		if (CombatAI != null)
		{
			CombatAI.IsCombatActive = inCombat;
			CombatAI.SetProcess(false);
		}
		SetPhysicsProcess(false);
	}

	public void OnCharmed()
	{
		SetPhysicsProcess(false);
		CombatAI?.SetProcess(false);
	}
	public int BenchSlotIndex { get; set; } = -1;
	public Vector2I HexCoord { get; set; } = new Vector2I(-1, -1);
	public Vector3 RestingPosition { get; set; } = Vector3.Zero;
	public bool IsBeingDragged { get; set; } = false;
	public bool IsSummonedUnit { get; set; } = false;
	public bool IsOutlineVisible => _isOutlineActive;
	public bool IsDead => Stats?.IsDead ?? true;
	public bool IsAlive => Stats != null && !Stats.IsDead;
	public UnitBase Taunter { get; set; } = null;

	// References
	public Node3D VisualModel { get; protected set; }
	public Node3D VisualRoot { get; private set; }
	public AnimationPlayer AnimPlayer { get; protected set; }
	private Node.ProcessModeEnum _defaultAnimationProcessMode = Node.ProcessModeEnum.Inherit;
	private bool _animationProcessingEnabled = true;
	public PovVisibilityTier CurrentPovTier { get; private set; } = PovVisibilityTier.Full;
	public float DissolveProgress { get; set; } = 0f;
	private Vector2 _liveShadowFootprint = new Vector2(0.75f, 0.75f);
	private bool _shadowFootprintDirty = true;
	private readonly List<GeometryInstance3D.ShadowCastingSetting> _meshOriginalShadows = new();
	private readonly List<float> _meshFullLodBiases = new();

	public void InvalidateShadowFootprint() => _shadowFootprintDirty = true;

	public Vector2 GetLiveShadowFootprint()
	{
		if (_shadowFootprintDirty)
		{
			_shadowFootprintDirty = false;
			if (VisualModel != null && GodotObject.IsInstanceValid(VisualModel))
			{
				_liveShadowFootprint = ShadowLightingManager.ComputeLiveFootprintRadius(VisualModel, 0.48f, 2.8f);
			}
			else
			{
				float r = Mathf.Clamp(_collisionRadius * _modelScale * 1.4f, 0.48f, 2.4f);
				_liveShadowFootprint = new Vector2(r, r);
			}
		}
		return _liveShadowFootprint;
	}
	public CollisionShape3D Collider { get; protected set; }
	public UnitHealthBar3D HealthBar3D { get; protected set; }
	public UnitCombatAI CombatAI { get; protected set; }
	public AbilityInstance CurrentAbilityInstance => CombatAI?.CurrentAbilityInstance;
	public string CurrentScenePath { get; protected set; } = "";
	public string OriginalScenePath { get; protected set; } = "";
	protected UnitAnimations _originalAnimations = null;
	protected float _baseMeshHeight = 0f;

	public float GetBaseMeshHeight()
	{
		if (_baseMeshHeight > 0.05f) return _baseMeshHeight;

		if (VisualModel == null)
		{
			VisualModel = GetNodeOrNull<Node3D>("VisualModel");
		}

		if (VisualModel != null)
		{
			float maxY = 0f;
			var meshes = new System.Collections.Generic.List<MeshInstance3D>();
			FindMeshInstances(VisualModel, meshes);
			foreach (var m in meshes)
			{
				if (m == null || m.Mesh == null) continue;
				var aabb = m.GetAabb();
				Transform3D relTrans = Transform3D.Identity;
				Node curr = m;
				while (curr != null && curr != VisualModel)
				{
					if (curr is Node3D n3d)
						relTrans = n3d.Transform * relTrans;
					curr = curr.GetParent();
				}
				float top = (relTrans * (aabb.Position + new Vector3(aabb.Size.X * 0.5f, aabb.Size.Y, aabb.Size.Z * 0.5f))).Y;
				if (top > maxY) maxY = top;
			}
			if (maxY > 0.3f)
			{
				_baseMeshHeight = maxY;
				return _baseMeshHeight;
			}
		}

		return _collisionHeight > 0.1f ? _collisionHeight : 1.6f;
	}

	public float GetHeadHeight() => GetBaseMeshHeight() * _modelScale;

	
	// Effective visual scale multiplier normalized to 1.0 for 1-star units.
	
	public virtual float GetUnitScale()
	{
		float nodeScale = Scale.Y > 0.001f ? Scale.Y : 1.0f;
		var unitData = UnitRegistry.Get(UnitName);
		float baseModelScale = (unitData != null && unitData.ModelScale > 0.0001f)
			? unitData.ModelScale
			: 1.75f;
		float modelRatio = _modelScale > 0.0001f ? (_modelScale / baseModelScale) : 1.0f;
		return nodeScale * modelRatio;
	}

	protected Skeleton3D _cachedSkeleton;
	private Skeleton3D _boneNamesSkeleton;
	private string[] _boneNames;
	private ulong _boneNamesVersion;
	private readonly Dictionary<string, string> _normalizedAttachmentNames = new(StringComparer.Ordinal);
	protected bool _skeletonSearched;
	protected readonly Dictionary<string, Node3D> _attachmentCache = new(StringComparer.OrdinalIgnoreCase);
	protected readonly HashSet<string> _negativeAttachmentCache = new(StringComparer.OrdinalIgnoreCase);
	protected readonly Dictionary<string, int> _boneIndexCache = new(StringComparer.OrdinalIgnoreCase);
	private ulong _boneCacheFrame = ulong.MaxValue;
	private Transform3D _boneCacheTransform;
	private readonly Dictionary<int, Vector3> _frameBonePosCache = new();

	public void InvalidateAttachmentCache()
	{
		_cachedSkeleton = null;
		_skeletonSearched = false;
		_attachmentCache.Clear();
		_negativeAttachmentCache.Clear();
		_boneIndexCache.Clear();
		_boneNamesSkeleton = null;
		_boneNames = null;
		_boneCacheFrame = ulong.MaxValue;
		_frameBonePosCache.Clear();
	}

	public Vector3 GetAttachmentWorldPosition(string attachmentName)
	{
		if (!IsInsideTree()) return Position;
		string request = attachmentName ?? "origin";
		if (!_normalizedAttachmentNames.TryGetValue(request, out string name))
			_normalizedAttachmentNames[request] = name = request.ToLowerInvariant().Trim();
		if (name == "origin" || name == "feet" || name == "foot" || name == "ground" || name == "root")
			return GetVisualWorldPosition();

		if (!OptimizationConfig.Enabled || (_cachedSkeleton != null && !GodotObject.IsInstanceValid(_cachedSkeleton)))
			InvalidateAttachmentCache();

		if (!_skeletonSearched && (_cachedSkeleton == null || !GodotObject.IsInstanceValid(_cachedSkeleton)))
		{
			_cachedSkeleton = FindFirstSkeleton(this);
			_skeletonSearched = true;
		}

		var skel = _cachedSkeleton;
		if (skel != null)
		{
			ulong version = skel.GetVersion();
			if (_boneNamesSkeleton != skel || _boneNamesVersion != version || (_boneNames != null && _boneNames.Length != skel.GetBoneCount()))
			{
				_attachmentCache.Clear();
				_negativeAttachmentCache.Clear();
				_boneNamesSkeleton = skel;
				_boneNamesVersion = version;
				_boneNames = null;
				_boneIndexCache.Clear();
				_boneCacheFrame = ulong.MaxValue;
				_frameBonePosCache.Clear();
			}
			if (!_boneIndexCache.TryGetValue(name, out int boneIdx))
			{
				boneIdx = -1;
				int boneCount = skel.GetBoneCount();
				if (_boneNames == null || _boneNames.Length != boneCount)
				{
					_boneNames = new string[boneCount];
					_boneIndexCache.Clear();
				}

				string[] aliases = GetAttachmentAliases(name);
				int bestAlias = aliases.Length;
				for (int i = 0; i < boneCount; i++)
				{
					string bname = _boneNames[i] ??= skel.GetBoneName(i).ToLowerInvariant();
					if (bname == name) { boneIdx = i; break; }
					for (int aliasIndex = 0; aliasIndex < bestAlias; aliasIndex++)
					{
						string alias = aliases[aliasIndex];
						if (alias == "head" && bname.Contains("overhead")) continue;
						if (!bname.Contains(alias)) continue;
						bestAlias = aliasIndex;
						boneIdx = i;
						break;
					}
				}
				_boneIndexCache[name] = boneIdx;
			}

			if (boneIdx >= 0 && skel.IsInsideTree())
			{
				ulong frame = Engine.GetProcessFrames();
				Transform3D skelTransform = skel.GlobalTransform;
				if (_boneCacheFrame != frame || _boneCacheTransform != skelTransform)
				{
					_boneCacheFrame = frame;
					_boneCacheTransform = skelTransform;
					_frameBonePosCache.Clear();
				}
				if (!_frameBonePosCache.TryGetValue(boneIdx, out Vector3 worldPos))
				{
					worldPos = skelTransform * skel.GetBoneGlobalPose(boneIdx).Origin;
					_frameBonePosCache[boneIdx] = worldPos;
				}
				return worldPos;
			}
		}

		if (_attachmentCache.TryGetValue(attachmentName, out var childNode))
		{
			if (childNode != null && GodotObject.IsInstanceValid(childNode) && childNode.IsInsideTree())
				return childNode.GlobalPosition;
		}
		else if (!_negativeAttachmentCache.Contains(attachmentName))
		{
			childNode = this.FindChild(attachmentName, true, false) as Node3D;
			if (childNode == null)
			{
				string[] aliases = GetAttachmentAliases(name);
				foreach (var alias in aliases)
				{
					childNode = FindChildFuzzy(this, alias);
					if (childNode != null) break;
				}
			}

			if (childNode != null && childNode.IsInsideTree())
			{
				_attachmentCache[attachmentName] = childNode;
				return childNode.GlobalPosition;
			}

			_negativeAttachmentCache.Add(attachmentName);
		}

		float h = GetHeadHeight();
		return name switch
		{
			"weapon_tip" or "staff_tip" or "tip" => GlobalPosition + Vector3.Up * (h * 0.7f) + GlobalTransform.Basis.Z * (-0.5f * _modelScale),
			"weapon" or "hand_right" or "hand" => GlobalPosition + Vector3.Up * (h * 0.55f) + GlobalTransform.Basis.Z * (-0.3f * _modelScale),
			"hand_left" or "hand_l" => GlobalPosition + Vector3.Up * (h * 0.55f) + GlobalTransform.Basis.X * (-0.3f * _modelScale),
			"foot_left" or "foot_l" => GlobalPosition + GlobalTransform.Basis.X * (-0.2f * _modelScale),
			"foot_right" or "foot_r" => GlobalPosition + GlobalTransform.Basis.X * (0.2f * _modelScale),
			"chest" or "body" => GlobalPosition + Vector3.Up * (h * 0.55f),
			"head" or "face" => GlobalPosition + Vector3.Up * (h * 0.88f),
			"overhead" => GlobalPosition + Vector3.Up * (h + 0.25f * _modelScale),
			_ => GlobalPosition + Vector3.Up * (h * 0.5f)
		};
	}

	public Transform3D GetAttachmentWorldTransform(string attachmentName)
	{
		string request = attachmentName ?? "origin";
		Vector3 position = GetAttachmentWorldPosition(request);
		if (IsInsideTree() && _normalizedAttachmentNames.TryGetValue(request, out string name)
			&& name is not ("origin" or "feet" or "foot" or "ground" or "root"))
		{
			var skel = _cachedSkeleton;
			if (_boneIndexCache.TryGetValue(name, out int boneIdx) && boneIdx >= 0
				&& skel != null && skel.IsInsideTree())
				return skel.GlobalTransform * skel.GetBoneGlobalPose(boneIdx);

			if (_attachmentCache.TryGetValue(request, out var childNode) && childNode != null
				&& GodotObject.IsInstanceValid(childNode) && childNode.IsInsideTree())
				return childNode.GlobalTransform;
		}

		return new Transform3D(IsInsideTree() ? GlobalTransform.Basis : Transform.Basis, position);
	}

	protected static Skeleton3D FindFirstSkeleton(Node node)
	{
		if (node == null) return null;
		if (node is Skeleton3D skel) return skel;
		int count = node.GetChildCount();
		for (int i = 0; i < count; i++)
		{
			var found = FindFirstSkeleton(node.GetChild(i));
			if (found != null) return found;
		}
		return null;
	}

	private static Node3D FindChildFuzzy(Node parent, string search)
	{
		if (parent == null) return null;
		int count = parent.GetChildCount();
		for (int i = 0; i < count; i++)
		{
			Node child = parent.GetChild(i);
			if (child is Node3D n3d)
			{
				string cname = child.Name.ToString().ToLowerInvariant();
				if (search == "head" && cname.Contains("overhead")) { }
				else if (cname.Contains(search)) return n3d;
			}
			var nested = FindChildFuzzy(child, search);
			if (nested != null) return nested;
		}
		return null;
	}

	private static readonly string[] AttachmentAliases0 = { "bone071", "bone070", "bone069", "weapon_tip", "staff_tip", "tip", "hand right ref", "weapon ref", "bip001 r hand", "bip01 r hand" };
	private static readonly string[] AttachmentAliases1 = { "hand right ref", "weapon ref", "bip001 r hand", "bip01 r hand", "hand right", "r hand", "hand.r" };
	private static readonly string[] AttachmentAliases2 = { "chest ref", "chest", "bip001 spine2", "bip01 spine2", "bip001 spine1", "bip01 spine1", "spine2", "spine1" };
	private static readonly string[] AttachmentAliases3 = { "head ref", "bip001 head", "bip01 head", "head" };
	private static readonly string[] AttachmentAliases4 = { "overhead ref", "overhead" };
	private static readonly string[] AttachmentAliases5 = { "hand left ref", "bip001 l hand", "bip01 l hand", "hand left", "l hand", "hand.l" };
	private static readonly string[] AttachmentAliases6 = { "foot left ref", "bip001 l foot", "bip01 l foot", "foot left", "l foot", "foot.l" };
	private static readonly string[] AttachmentAliases7 = { "foot right ref", "bip001 r foot", "bip01 r foot", "foot right", "r foot", "foot.r" };
	private static string[] GetAttachmentAliases(string name) => name switch
	{
		"weapon_tip" or "staff_tip" or "wand_tip" or "tip" => AttachmentAliases0,
		"weapon" or "hand_right" or "hand_r" or "r_hand" or "hand" => AttachmentAliases1,
		"chest" or "body" or "torso" or "center" => AttachmentAliases2,
		"head" or "face" => AttachmentAliases3,
		"overhead" => AttachmentAliases4,
		"hand_left" or "hand_l" or "l_hand" => AttachmentAliases5,
		"foot_left" or "foot_l" or "l_foot" => AttachmentAliases6,
		"foot_right" or "foot_r" or "r_foot" => AttachmentAliases7,
		_ => new[] { name }
	};

	protected Tween _snapTween;
	protected bool _isOutlineActive = false;
	protected bool _isHovered = false;
	protected ShaderMaterial _outlineMaterial;
	protected static Shader _silhouetteShader;
	protected MeshInstance3D _outsideMeshInstance;
	public MeshInstance3D OutsideMeshInstance
	{
		get
		{
			if (_outsideMeshInstance == null || !GodotObject.IsInstanceValid(_outsideMeshInstance))
			{
				CacheMeshInstances();
			}
			return _outsideMeshInstance;
		}
	}
	protected System.Collections.Generic.List<MeshInstance3D> _cachedMeshInstances = new();
	public IReadOnlyList<MeshInstance3D> CachedMeshInstances
	{
		get
		{
			if (_cachedMeshInstances.Count == 0)
			{
				CacheMeshInstances();
			}
			return _cachedMeshInstances;
		}
	}

	public static readonly List<UnitBase> AllUnits = new();
	private static readonly Dictionary<int, List<UnitBase>> _boardUnits = new();
	private static readonly Dictionary<int, ulong> _boardPrunedFrame = new();
	private static readonly Dictionary<int, List<UnitBase>> _ownerUnits = new();
	private static readonly Dictionary<int, ulong> _ownerPrunedFrame = new();

	private static void RegisterOwnerUnit(int ownerId, UnitBase unit)
	{
		if (ownerId <= 0 || unit == null) return;
		if (!_ownerUnits.TryGetValue(ownerId, out var list))
		{
			list = new List<UnitBase>();
			_ownerUnits[ownerId] = list;
		}
		if (!list.Contains(unit)) list.Add(unit);
	}

	private static void UnregisterOwnerUnit(int ownerId, UnitBase unit)
	{
		if (ownerId > 0 && unit != null && _ownerUnits.TryGetValue(ownerId, out var list))
			list.Remove(unit);
	}

	private static void RegisterBoardUnit(int boardId, UnitBase unit)
	{
		if (unit == null) return;
		if (boardId <= 0) boardId = 1;
		if (!_boardUnits.TryGetValue(boardId, out var list))
		{
			list = new List<UnitBase>();
			_boardUnits[boardId] = list;
		}
		if (!list.Contains(unit)) list.Add(unit);
	}

	private static void UnregisterBoardUnit(int boardId, UnitBase unit)
	{
		if (unit == null) return;
		if (boardId <= 0) boardId = 1;
		if (_boardUnits.TryGetValue(boardId, out var list))
		{
			list.Remove(unit);
		}
	}

	public static IReadOnlyList<UnitBase> GetUnitsForBoard(int boardId)
	{
		if (boardId <= 0) boardId = 1;
		if (_boardUnits.TryGetValue(boardId, out var list))
		{
			ulong currentFrame = Engine.GetProcessFrames();
			if (!_boardPrunedFrame.TryGetValue(boardId, out ulong lastFrame) || lastFrame != currentFrame)
			{
				_boardPrunedFrame[boardId] = currentFrame;
				for (int i = list.Count - 1; i >= 0; i--)
				{
					var u = list[i];
					if (u == null || !GodotObject.IsInstanceValid(u) || u.IsQueuedForDeletion())
					{
						list.RemoveAt(i);
					}
				}
			}
			return list;
		}
		return Array.Empty<UnitBase>();
	}

	public static void UnregisterUnit(UnitBase unit)
	{
		if (unit == null) return;
		AllUnits.Remove(unit);
		if (unit.BoardId > 0) UnregisterBoardUnit(unit.BoardId, unit);
		if (unit._owningPlayerNumber > 0) UnregisterOwnerUnit(unit._owningPlayerNumber, unit);
	}

	public static IReadOnlyList<UnitBase> GetUnitsForOwner(int ownerId)
	{
		if (ownerId <= 0 || !_ownerUnits.TryGetValue(ownerId, out var list)) return Array.Empty<UnitBase>();
		ulong currentFrame = Engine.GetProcessFrames();
		if (!_ownerPrunedFrame.TryGetValue(ownerId, out ulong lastFrame) || lastFrame != currentFrame)
		{
			_ownerPrunedFrame[ownerId] = currentFrame;
			for (int i = list.Count - 1; i >= 0; i--)
			{
				var u = list[i];
				if (u == null || !GodotObject.IsInstanceValid(u) || u.IsQueuedForDeletion() || u._owningPlayerNumber != ownerId)
					list.RemoveAt(i);
			}
		}
		return list;
	}

	public static UnitBase FindBenchedUnit(int ownerId, int benchSlot, bool preferEnemyUnit)
	{
		if (ownerId <= 0 || benchSlot < 0) return null;
		UnitBase match = null;
		var owned = GetUnitsForOwner(ownerId);
		for (int i = 0; i < owned.Count; i++)
		{
			var u = owned[i];
			if (u.CurrentState == UnitState.Benched && u.BenchSlotIndex == benchSlot)
			{
				match = u;
				if (u.IsEnemyUnit == preferEnemyUnit) return match;
			}
		}
		return match;
	}

	public static UnitBase FindFieldUnit(int ownerId, Vector2I hex)
	{
		if (ownerId <= 0 || hex.X < 0 || hex.Y < 0) return null;
		var owned = GetUnitsForOwner(ownerId);
		for (int i = 0; i < owned.Count; i++)
		{
			var u = owned[i];
			if (u.CurrentState == UnitState.OnField && u.HexCoord == hex) return u;
		}
		return null;
	}

	public static void FindUnitsInTree(Node node, List<UnitBase> list)
	{
		if (list == null) return;
		for (int i = AllUnits.Count - 1; i >= 0; i--)
		{
			var u = AllUnits[i];
			if (u == null || !GodotObject.IsInstanceValid(u) || u.IsQueuedForDeletion())
			{
				AllUnits.RemoveAt(i);
				continue;
			}
			list.Add(u);
		}
	}

	public ItemEffectEngine ItemEffects { get; private set; }

	public override void _EnterTree()
	{
		base._EnterTree();
		RegisterOwnerUnit(_owningPlayerNumber, this);
		ItemEffects ??= new ItemEffectEngine(this);
		Stats.EquipmentChanged += ItemEffects.Reconcile;
		Stats.EquipmentChanged += OnEquipmentChanged;
		ItemEffects.Reconcile();
		if (!AllUnits.Contains(this))
		{
			AllUnits.Add(this);
		}
		if (BoardId > 0)
		{
			RegisterBoardUnit(BoardId, this);
		}
	}

	public override void _ExitTree()
	{
		if (ItemEffects != null) Stats.EquipmentChanged -= ItemEffects.Reconcile;
		Stats.EquipmentChanged -= OnEquipmentChanged;
		ScreenSilhouetteOutline.ClearTarget(this);
		UnitDeathFade.CleanupForUnit(this);
		MoeChess.Combat.Determinism.CombatTickScheduler.CancelForOwner(this);
		ClearPeriodicTimers();
		UnitVisualAnimationScheduler.Unregister(this);
		base._ExitTree();
		AllUnits.Remove(this);
		UnregisterOwnerUnit(_owningPlayerNumber, this);
		if (BoardId > 0)
		{
			UnregisterBoardUnit(BoardId, this);
		}
		UnitDragController.Instance?.NotifyUnitFreed(this);
	}

	public UnitBase()
	{
		Stats.Revived += OnStatsRevived;
		Stats.StatusChanged += OnStatsStatusChanged;
	}

	private void OnStatsStatusChanged()
	{
		HealthBar3D?.UpdateBars();
		RefreshBuffProcessState();
	}

	private bool HasFiniteTimedEntries()
	{
		for (int i = 0; i < _tempBuffs.Count; i++)
		{
			if (!float.IsInfinity(_tempBuffs[i].Duration)) return true;
		}
		for (int i = 0; i < _activeBuffs.Count; i++)
		{
			if (!float.IsInfinity(_activeBuffs[i].Duration)) return true;
		}
		if (Stats != null)
		{
			var statuses = Stats.ActiveStatuses;
			for (int i = 0; i < statuses.Count; i++)
			{
				if (!float.IsInfinity(statuses[i].Duration)) return true;
			}
		}
		return false;
	}

	private void RefreshBuffProcessState()
	{
		// CombatSimulationController steps buffs at 30 Hz during combat.
		if (MoeChess.Combat.Determinism.CombatTickScheduler.IsSimulationActive)
		{
			SetProcess(false);
			return;
		}
		bool shouldProcess = _currentState == UnitState.OnField
			&& Stats != null
			&& !Stats.IsDead
			&& HasFiniteTimedEntries();
		SetProcess(shouldProcess);
	}

	private Vector3 _visualRootRestPosition = Vector3.Zero;
	private Vector3 _visualRootRestRotation = Vector3.Zero;
	public Vector3 VisualRootRestPosition => _visualRootRestPosition;
	public Vector3 VisualRootRestRotation => _visualRootRestRotation;

	// Returns interpolated visual world position; GlobalPosition stays 30 Hz.
	public Vector3 GetVisualWorldPosition()
	{
		if (!IsInsideTree()) return Position;
		if (VisualRoot != null && GodotObject.IsInstanceValid(VisualRoot) && VisualRoot.IsInsideTree())
		{
			return GlobalPosition + (VisualRoot.GlobalPosition - (GlobalTransform * _visualRootRestPosition));
		}
		return GlobalPosition;
	}

	public void ResetVisualRootOffset()
	{
		if (VisualRoot != null && GodotObject.IsInstanceValid(VisualRoot))
		{
			VisualRoot.Position = _visualRootRestPosition;
			VisualRoot.Rotation = _visualRootRestRotation;
		}
	}

	private void EnsureVisualRoot()
	{
		if (VisualModel == null || !GodotObject.IsInstanceValid(VisualModel))
		{
			VisualModel = new Node3D { Name = "VisualModel" };
			AddChild(VisualModel);
		}
		VisualRoot = VisualModel;
		_visualRootRestPosition = VisualRoot.Position;
		_visualRootRestRotation = VisualRoot.Rotation;
	}

	public override void _Ready()
	{
		base._Ready();
		VisualModel = GetNodeOrNull<Node3D>("VisualModel");
		EnsureVisualRoot();
		Collider = GetNodeOrNull<CollisionShape3D>("CollisionShape3D");
		AnimPlayer = this.FindChild("AnimationPlayer", true, false) as AnimationPlayer;
		if (AnimPlayer != null)
		{
			_defaultAnimationProcessMode = AnimPlayer.ProcessMode;
			if (AnimPlayer.CallbackModeProcess == AnimationMixer.AnimationCallbackModeProcess.Physics)
				AnimPlayer.CallbackModeProcess = AnimationMixer.AnimationCallbackModeProcess.Idle;
			AnimPlayer.PlaybackDefaultBlendTime = DefaultBlendTime;
			AnimPlayer.AnimationFinished += OnAnimationFinished;
		}
		UnitVisualAnimationScheduler.Register(this);
		_cachedSkeleton = FindFirstSkeleton(this);
		_cachedSkeleton?.ResetBonePoses();

		if (VisualModel != null && VisualModel.Scale.X > 0.0001f && !Mathf.IsEqualApprox(VisualModel.Scale.X, 1.0f))
		{
			_modelScale = VisualModel.Scale.X;
		}
		UpdateDimensions();

		Stats.Reset();
		InitializeUnit();

		// Cache visual meshes and configure outline
		CacheMeshInstances();
		UpdateOutline();
		UpdateLayerSorting();

		// Set unit collision layer (Layer 3 = 4) and floor/unit mask (5).
		if (CollisionLayer == 1 || CollisionLayer == 0)
		{
			CollisionLayer = 4;
		}
		if (CollisionMask == 1 || CollisionMask == 0)
		{
			CollisionMask = 5;
		}

		// Ensure units are pickable by raycasts
		InputRayPickable = IsInteractable;
		MouseEntered += OnUnitMouseEnter;
		MouseExited += OnUnitMouseExit;

		PlayStand();
		RefreshBuffProcessState();
		// 3D Health and Mana Bar for fielded units
		HealthBar3D = new UnitHealthBar3D { Name = "UnitHealthBar3D" };
		AddChild(HealthBar3D);

		// Combat AI component
		CombatAI = new UnitCombatAI { Name = "UnitCombatAI" };
		AddChild(CombatAI);

		SetPhysicsProcess(_currentState != UnitState.Benched && _currentState != UnitState.OnField);

		int viewedBoard = PovRenderOptimizer.ResolveCurrentViewedBoardId();
		ApplyPovTier(BoardId == viewedBoard || BoardId <= 0 ? PovVisibilityTier.Full : PovVisibilityTier.Culled, force: true);
	}

	public void SetMultiRateLod(bool isViewed)
	{
		ApplyPovTier(isViewed ? PovVisibilityTier.Full : PovVisibilityTier.Culled);
	}

	public void RefreshFullLodBiasCache()
	{
		_meshFullLodBiases.Clear();
		for (int i = 0; i < _cachedMeshInstances.Count; i++)
		{
			var mesh = _cachedMeshInstances[i];
			_meshFullLodBiases.Add(mesh != null && GodotObject.IsInstanceValid(mesh) ? mesh.LodBias : 1.0f);
		}
	}

	public void ApplyPovTier(PovVisibilityTier tier, bool force = false)
	{
		if (IsBeingDragged) tier = PovVisibilityTier.Full;
		if (!force && CurrentPovTier == tier) return;
		CurrentPovTier = tier;

		bool fullRender = tier == PovVisibilityTier.Full;

		// 1. Per-instance model LOD and shadow mode policy
		int meshCount = _cachedMeshInstances.Count;
		for (int i = 0; i < meshCount; i++)
		{
			var mesh = _cachedMeshInstances[i];
			if (mesh == null || !GodotObject.IsInstanceValid(mesh)) continue;

			if (fullRender)
			{
				if (i < _meshFullLodBiases.Count) mesh.LodBias = _meshFullLodBiases[i];
			}
			else
			{
				mesh.LodBias = tier == PovVisibilityTier.Reduced
					? PovRenderOptimizer.ReducedLodBias
					: PovRenderOptimizer.CulledLodBias;
			}
		}
		ShadowLightingManager.ApplyToUnit(this);

		// 2. Skeletal animation evaluation
		if (AnimPlayer != null && GodotObject.IsInstanceValid(AnimPlayer))
		{
			if (!fullRender)
			{
				if (AnimPlayer.ProcessMode != Node.ProcessModeEnum.Disabled)
				{
					AnimPlayer.ProcessMode = Node.ProcessModeEnum.Disabled;
				}
				_animationProcessingEnabled = false;
			}
			else
			{
				bool wasDisabled = !_animationProcessingEnabled || AnimPlayer.ProcessMode == Node.ProcessModeEnum.Disabled;
				AnimPlayer.ProcessMode = _defaultAnimationProcessMode;
				_animationProcessingEnabled = true;

				if (wasDisabled && !AnimPlayer.IsPlaying())
				{
					string animName = AnimPlayer.CurrentAnimation.ToString().ToLowerInvariant();
					if (string.IsNullOrEmpty(animName))
					{
						PlayStand(true);
					}
					else if (animName.Contains("stand") || animName.Contains("idle") ||
						animName.Contains("walk") || animName.Contains("run"))
					{
						AnimPlayer.Play(AnimPlayer.CurrentAnimation);
					}
				}
			}
		}

		// 3. Health bar tick throttling
		HealthBar3D?.ApplyPovTier(tier);
	}

	public virtual void CacheMeshInstances()
	{
		_cachedMeshInstances.Clear();
		_meshOriginalShadows.Clear();
		_meshFullLodBiases.Clear();
		_outsideMeshInstance = null;
		_shadowFootprintDirty = true;
		if (VisualModel == null)
		{
			VisualModel = GetNodeOrNull<Node3D>("VisualModel");
		}
		if (VisualModel != null)
		{
			FindMeshInstances(VisualModel, _cachedMeshInstances);
			for (int i = 0; i < _cachedMeshInstances.Count; i++)
			{
				MeshInstance3D meshInstance = _cachedMeshInstances[i];
				if (meshInstance?.Mesh != null)
				{
					meshInstance.Mesh = UnitMeshOptimizer.Optimize(meshInstance.Mesh);
				}
			}

			_outsideMeshInstance = UnitOutlineManager.FindOutsideMesh(_cachedMeshInstances, ExcludedOutlineMeshes);

			MaterialQualityManager.ApplyToNode(VisualModel, MaterialQualityManager.GetCurrentQuality(), isCharacter: true);
			ShadowLightingManager.ApplyToUnit(this);
			UnitReadabilityManager.ApplyToUnit(this);

			for (int i = 0; i < _cachedMeshInstances.Count; i++)
			{
				var mesh = _cachedMeshInstances[i];
				_meshOriginalShadows.Add(mesh != null && ShadowLightingManager.IsStructuralCharacterMesh(mesh)
					? GeometryInstance3D.ShadowCastingSetting.On
					: GeometryInstance3D.ShadowCastingSetting.Off);
				_meshFullLodBiases.Add(mesh != null ? mesh.LodBias : 1.0f);
			}
		}
	}

	// Applies POV tier to gate animation detail without affecting movement.
	internal void UpdateAnimationProcessing(Camera3D camera)
	{
		int viewed = PovRenderOptimizer.ResolveCurrentViewedBoardId();
		PovVisibilityTier tier = IsBeingDragged
			? PovVisibilityTier.Full
			: ((BoardId > 0 && BoardId != viewed)
				? PovVisibilityTier.Culled
				: PovRenderOptimizer.EvaluateTier(BoardId, IsInsideTree() ? GlobalPosition : Position, Mathf.Max(1.8f, CollisionRadius * ModelScale * 2.5f), camera));
		ApplyPovTier(tier);
	}

	
	// Swaps the 3D visual model at runtime while preserving combat state.
	
	public virtual bool SwitchVisualModel(string newScenePath)
	{
		if (string.IsNullOrEmpty(newScenePath)) return false;

		var packed = MoeChess.Common.ResourceCache.GetScene(newScenePath);
		if (packed == null)
		{
			GD.PrintErr($"[UnitBase] SwitchVisualModel: Failed to load scene '{newScenePath}'");
			return false;
		}

		var tempInstance = packed.Instantiate();
		if (tempInstance == null) return false;

		if (VisualModel == null)
		{
			VisualModel = GetNodeOrNull<Node3D>("VisualModel");
			if (VisualModel == null)
			{
				VisualModel = new Node3D { Name = "VisualModel" };
				AddChild(VisualModel);
			}
		}

		// Track original scene path if not set
		if (string.IsNullOrEmpty(OriginalScenePath))
		{
			var def = GameDatabase.GetUnit(UnitName);
			OriginalScenePath = def?.ScenePath ?? "";
		}

		// Detach old AnimationPlayer listener
		if (AnimPlayer != null && GodotObject.IsInstanceValid(AnimPlayer))
		{
			AnimPlayer.AnimationFinished -= OnAnimationFinished;
		}

		// Cancel any active death fade before replacing VisualModel children
		bool wasOutlined = _isOutlineActive;
		ScreenSilhouetteOutline.ClearTarget(this);
		UnitDeathFade.CleanupForUnit(this);
		DissolveProgress = 0f;

		// Remove and free previous visual children
		foreach (Node child in VisualModel.GetChildren())
		{
			child.QueueFree();
			VisualModel.RemoveChild(child);
		}

		// Extract VisualModel children when loading a full unit scene.
		var tempVm = tempInstance.GetNodeOrNull<Node3D>("VisualModel");
		if (tempVm != null && tempVm.GetChildCount() > 0)
		{
			var children = new List<Node>();
			foreach (Node child in tempVm.GetChildren())
			{
				children.Add(child);
			}
			foreach (Node child in children)
			{
				tempVm.RemoveChild(child);
				ClearNodeOwnerRecursive(child);
				VisualModel.AddChild(child);
			}
			tempInstance.QueueFree();
		}
		else if (tempInstance is Node3D n3d)
		{
			ClearNodeOwnerRecursive(n3d);
			VisualModel.AddChild(n3d);
		}
		else
		{
			tempInstance.QueueFree();
			return false;
		}

		CurrentScenePath = newScenePath;

		// Re-bind AnimationPlayer
		AnimPlayer = this.FindChild("AnimationPlayer", true, false) as AnimationPlayer;
		if (AnimPlayer != null)
		{
			if (AnimPlayer.CallbackModeProcess == AnimationMixer.AnimationCallbackModeProcess.Physics)
				AnimPlayer.CallbackModeProcess = AnimationMixer.AnimationCallbackModeProcess.Idle;
			AnimPlayer.PlaybackDefaultBlendTime = DefaultBlendTime;
			AnimPlayer.AnimationFinished += OnAnimationFinished;
		}

		// Re-cache skeleton, meshes, outline, and layer sorting
		InvalidateAttachmentCache();
		_cachedSkeleton = FindFirstSkeleton(this);
		_cachedSkeleton?.ResetBonePoses();
		_outsideMeshInstance = null;
		CacheMeshInstances();
		UpdateDimensions();
		_isOutlineActive = wasOutlined;
		UpdateOutline();
		UpdateLayerSorting();
		ShadowLightingManager.ApplyToUnit(this);

		// Play standard stand animation
		PlayStand();
		return true;
	}

	
	// Switches visual model and overrides unit animations in one call.
	
	public virtual bool SwitchVisualModel(string newScenePath, UnitAnimations customAnims)
	{
		bool success = SwitchVisualModel(newScenePath);
		if (success && customAnims != null)
		{
			SetAnimations(customAnims);
			PlayStand();
		}
		return success;
	}

	
	// Swaps visual model and updates selected animations via callback.
	
	public virtual bool SwitchVisualModel(string newScenePath, Action<UnitAnimations> configureAnims)
	{
		bool success = SwitchVisualModel(newScenePath);
		if (success && configureAnims != null)
		{
			var anims = GetAnimations();
			configureAnims(anims);
			SetAnimations(anims);
			PlayStand();
		}
		return success;
	}

	
	// Swaps visual model and overrides non-null animation names.
	
	public virtual bool SwitchVisualModel(string newScenePath, string stand = null, string walk = null, string[] attacks = null, string cast = null, string death = null, string win = null)
	{
		bool success = SwitchVisualModel(newScenePath);
		if (success)
		{
			SetAnimations(stand, walk, attacks, cast, death, win);
			PlayStand();
		}
		return success;
	}

	
	// Returns a copy of the unit's current animation configuration.
	
	public virtual UnitAnimations GetAnimations()
	{
		return new UnitAnimations
		{
			Stand = StandAnimName,
			Walk = WalkAnimName,
			Attacks = AttackAnimNames != null ? new List<string>(AttackAnimNames).ToArray() : Array.Empty<string>(),
			Cast = CastAnimName,
			Death = DeathAnimName,
			Win = WinAnimName
		};
	}

	
	// Overrides unit animation names via callback.
	
	public virtual void SetAnimations(Action<UnitAnimations> configureAnims)
	{
		if (configureAnims == null) return;
		var anims = GetAnimations();
		configureAnims(anims);
		SetAnimations(anims);
	}

	
	// Overrides non-null animation names and caches originals for reset.
	
	public virtual void SetAnimations(string stand = null, string walk = null, string[] attacks = null, string cast = null, string death = null, string win = null)
	{
		if (_originalAnimations == null)
		{
			_originalAnimations = new UnitAnimations
			{
				Stand = StandAnimName,
				Walk = WalkAnimName,
				Attacks = AttackAnimNames != null ? new List<string>(AttackAnimNames).ToArray() : Array.Empty<string>(),
				Cast = CastAnimName,
				Death = DeathAnimName,
				Win = WinAnimName
			};
		}

		if (!string.IsNullOrEmpty(stand)) StandAnimName = stand;
		if (!string.IsNullOrEmpty(walk)) WalkAnimName = walk;
		if (!string.IsNullOrEmpty(cast)) CastAnimName = cast;
		if (!string.IsNullOrEmpty(death)) DeathAnimName = death;
		if (!string.IsNullOrEmpty(win)) WinAnimName = win;

		if (attacks != null && attacks.Length > 0)
		{
			AttackAnimNames.Clear();
			foreach (var atk in attacks)
			{
				if (!string.IsNullOrEmpty(atk)) AttackAnimNames.Add(atk);
			}
		}
	}

	
	// Dynamically overrides unit animation names using a UnitAnimations object.
	
	public virtual void SetAnimations(UnitAnimations anims)
	{
		if (anims == null) return;
		SetAnimations(anims.Stand, anims.Walk, anims.Attacks, anims.Cast, anims.Death, anims.Win);
	}

	
	// Restores original animation names cached before overrides.
	
	public virtual void ResetAnimations()
	{
		if (_originalAnimations != null)
		{
			StandAnimName = _originalAnimations.Stand;
			WalkAnimName = _originalAnimations.Walk;
			CastAnimName = _originalAnimations.Cast;
			DeathAnimName = _originalAnimations.Death;
			WinAnimName = _originalAnimations.Win;
			AttackAnimNames.Clear();
			if (_originalAnimations.Attacks != null)
			{
				foreach (var atk in _originalAnimations.Attacks)
					AttackAnimNames.Add(atk);
			}
			_originalAnimations = null;
		}
		else
		{
			var data = GameDatabase.GetUnit(UnitName) ?? UnitRegistry.Get(UnitName);
			if (data?.Animations != null)
			{
				StandAnimName = data.Animations.Stand;
				WalkAnimName = data.Animations.Walk;
				CastAnimName = data.Animations.Cast;
				DeathAnimName = data.Animations.Death;
				WinAnimName = data.Animations.Win;
				AttackAnimNames.Clear();
				if (data.Animations.Attacks != null)
				{
					foreach (var atk in data.Animations.Attacks)
						AttackAnimNames.Add(atk);
				}
			}
		}
	}

	
	// Recursively clears Node.Owner to avoid re-parenting warnings.
	
	protected static void ClearNodeOwnerRecursive(Node node)
	{
		if (node == null) return;
		node.Owner = null;
		int count = node.GetChildCount();
		for (int i = 0; i < count; i++)
		{
			ClearNodeOwnerRecursive(node.GetChild(i));
		}
	}

	
	// Reverts visual model to OriginalScenePath and resets original animations.
	
	public virtual void ResetVisualModel()
	{
		if (!string.IsNullOrEmpty(OriginalScenePath) && CurrentScenePath != OriginalScenePath)
		{
			SwitchVisualModel(OriginalScenePath);
		}
		ResetAnimations();
		ResetAnimationToStand();
	}

	
	// Kept for compatibility; standard 3D depth handles layering.
	
	public virtual void SetTransparencyEffect(bool enabled)
	{
		// No-op: standard 3D depth testing handles layering cleanly.
	}

	[ExportGroup("Layer Order")]
	[Export]
	public int LayerOrder
	{
		get => _layerOrder;
		set => SetLayerOrder(value);
	}
	protected int _layerOrder = 0;

	public int layer_order { get => LayerOrder; set => LayerOrder = value; }
	public int layerOrder { get => LayerOrder; set => LayerOrder = value; }
	public int z_order { get => LayerOrder; set => LayerOrder = value; }
	public int zOrder { get => LayerOrder; set => LayerOrder = value; }

	public virtual void SetLayerOrder(int order)
	{
		_layerOrder = order;
		UpdateLayerSorting();
	}

	protected bool _isHeld = false;

	
	// Raises sorting priority while held so this unit renders on top.
	
	public virtual void SetHeldLayerPriority(bool isHeld)
	{
		_isHeld = isHeld;
		UpdateLayerSorting();
	}

	public virtual void UpdateLayerSorting()
	{
		if (_cachedMeshInstances.Count == 0 && VisualModel != null)
		{
			CacheMeshInstances();
		}
		// Per-instance SortingOffset elevates held units without material edits.
		float offset = _layerOrder * 1.0f + (_isHeld ? 2.0f : 0.0f);

		for (int i = 0; i < _cachedMeshInstances.Count; i++)
		{
			var mesh = _cachedMeshInstances[i];
			if (mesh == null || !GodotObject.IsInstanceValid(mesh)) continue;
			mesh.SortingOffset = offset;
		}
	}

	public virtual void SetVisualLayers(uint layers)
	{
		if (_cachedMeshInstances.Count == 0 && VisualModel != null)
		{
			CacheMeshInstances();
		}
		uint effective = ScreenSilhouetteOutline.IsTarget(this)
			? (layers | ScreenSilhouetteOutline.SilhouetteLayerBit)
			: layers;
		for (int i = 0; i < _cachedMeshInstances.Count; i++)
		{
			var mesh = _cachedMeshInstances[i];
			if (mesh != null && GodotObject.IsInstanceValid(mesh))
			{
				mesh.Layers = effective;
			}
		}
	}


	private void FindMeshInstances(Node node, System.Collections.Generic.List<MeshInstance3D> list)
	{
		if (node is MeshInstance3D mesh)
		{
			list.Add(mesh);
		}
		int count = node.GetChildCount();
		for (int i = 0; i < count; i++)
		{
			FindMeshInstances(node.GetChild(i), list);
		}
	}

	protected virtual bool ShouldIncludeMeshInOutline(MeshInstance3D mesh)
	{
		return mesh != null && mesh == _outsideMeshInstance;
	}

	public Color GetStarOutlineColor()
	{
		int star = Stats != null ? Mathf.Clamp(Stats.star_lv, 1, 3) : 1;
		return star switch
		{
			1 => new Color(0.82f, 0.50f, 0.22f, 1.0f), // Crisp Bronze
			2 => new Color(0.86f, 0.91f, 0.98f, 1.0f), // Crisp Silver
			3 => new Color(1.00f, 0.84f, 0.18f, 1.0f), // Crisp Gold
			_ => new Color(0.82f, 0.50f, 0.22f, 1.0f)
		};
	}

	public virtual void UpdateOutlineStyle()
	{
		// Non-HDR star color for the outer silhouette outline.
		_outlineColor = GetStarOutlineColor();
	}

	public virtual void UpdateOutline()
	{
		UpdateOutlineStyle();
		ApplyOutlineMaterial(_isOutlineActive && _enableOutline);
	}

	public virtual void SetOutlineVisible(bool visible)
	{
		_isOutlineActive = visible && _enableOutline;
		if (_isOutlineActive)
		{
			UpdateOutlineStyle();
		}
		ApplyOutlineMaterial(_isOutlineActive);
	}

	protected virtual void ApplyOutlineMaterial(bool active)
	{
		if (_cachedMeshInstances.Count == 0 && VisualModel != null)
		{
			CacheMeshInstances();
		}

		if (active && _enableOutline && IsInsideTree())
		{
			float widthPx = IsBeingDragged ? 0.62f : 0.46f;
			ScreenSilhouetteOutline.SetTarget(this, _outlineColor, widthPx, IsBeingDragged);
		}
		else
		{
			ScreenSilhouetteOutline.ClearTarget(this);
		}
	}

	private void OnUnitMouseEnter()
	{
		if (!IsInteractable) return;
		int localId = UnitDragController.Instance?.LocalPlayerId ?? PlayerManager.Instance?.LocalPlayerId ?? 1;
		if (!ItemAnvilDefinition.CanInteract(this, localId)) return;
		if (UnitDragController.Instance != null && UnitDragController.Instance.IsDragging) return;
		if (ItemInventoryUI.Instance?.SuppressUnitHover == true) return;
		_isHovered = true;
		SetOutlineVisible(true);
	}

	private void OnUnitMouseExit()
	{
		_isHovered = false;
		if (!IsBeingDragged && UnitDragController.Instance?.HoveredUnit != this)
		{
			SetOutlineVisible(false);
		}
	}

	public virtual void UpdateDimensions()
	{
		if (VisualModel == null)
			VisualModel = GetNodeOrNull<Node3D>("VisualModel");
		if (Collider == null)
			Collider = GetNodeOrNull<CollisionShape3D>("CollisionShape3D");

		bool dimensionsChanged = false;
		if (VisualModel != null && VisualModel.Scale != Vector3.One * _modelScale)
		{
			VisualModel.Scale = Vector3.One * _modelScale;
			dimensionsChanged = true;
		}
		if (Collider != null && Collider.Shape is CapsuleShape3D capsule)
		{
			if (!capsule.ResourceLocalToScene)
			{
				capsule = (CapsuleShape3D)capsule.Duplicate();
				capsule.ResourceLocalToScene = true;
				Collider.Shape = capsule;
			}
			float colliderScale = _modelScale >= 0.2f ? _modelScale : 1.0f;
			float r = Mathf.Max(0.15f, _collisionRadius * colliderScale);
			float h = Mathf.Max(r * 2.01f, _collisionHeight * colliderScale);
			if (h > capsule.Height)
			{
				if (capsule.Height != h) { capsule.Height = h; dimensionsChanged = true; }
				if (capsule.Radius != r) { capsule.Radius = r; dimensionsChanged = true; }
			}
			else
			{
				if (capsule.Radius != r) { capsule.Radius = r; dimensionsChanged = true; }
				if (capsule.Height != h) { capsule.Height = h; dimensionsChanged = true; }
			}
			Vector3 colliderPosition = new Vector3(0, h * 0.5f, 0);
			if (Collider.Position != colliderPosition)
			{
				Collider.Position = colliderPosition;
				dimensionsChanged = true;
			}
		}
		if (dimensionsChanged) _shadowFootprintDirty = true;
		HealthBar3D?.UpdatePosition();
	}

	public void ApplyModelScale() => UpdateDimensions();

	protected abstract void InitializeUnit();

	public override void _PhysicsProcess(double delta)
	{
		if (CombatAI != null && CombatAI.IsCombatActive) return;
		if (IsBeingDragged || (_snapTween != null && _snapTween.IsValid())) return;
		if (Collider != null && Collider.Disabled) return;

		// Resting benched/field units stay locked to their grid slots.
		if (CurrentState == UnitState.Benched || CurrentState == UnitState.OnField)
		{
			return;
		}

		// Apply gravity so unassigned units land on floor
		if (!IsOnFloor())
			Velocity = new Vector3(Velocity.X, Velocity.Y - 9.8f * (float)delta, Velocity.Z);
		else
			Velocity = Vector3.Zero;

		MoveAndSlide(); // resolves collision pushback against other units
	}

	public virtual void OnPickedUp()
	{
		IsBeingDragged = true;
		CurrentState = UnitState.Dragging;
		ApplyPovTier(PovVisibilityTier.Full);
		SetOutlineVisible(true);
		SetHeldLayerPriority(true);
		if (_snapTween != null && _snapTween.IsValid())
		{
			_snapTween.Kill();
		}
		// Ghost during drag — no collision pushback on standing units
		if (Collider != null) Collider.Disabled = true;
	}

	public virtual void OnDragging(Vector3 cursorWorldPos)
	{
		// Position unit directly at cursor point (held from origin / bottom center)
		GlobalPosition = cursorWorldPos;
	}

    // Returns this unit's world-space position.
    public new Vector3 GetPosition() => GlobalPosition;

    // Moves a fielded unit to a world point and syncs hex occupancy.
    public bool SetPosition(float x, float y, float z) => SetPositionFromWorld(new Vector3(x, y, z));

    private bool SetPositionFromWorld(Vector3 position)
    {
        if (CurrentState != UnitState.OnField)
        {
            GlobalPosition = position;
            return true;
        }

        var field = GetSpawnHexField();
        if (field == null) return false;
        var hex = (Vector2I)field.Call("get_closest_hex", position);
        return SetPositionOnField(hex, position);
    }

    // Moves this unit to a local field hex (row, column).
    public bool SetPosition(Vector2I hex, float heightOffset = 0f)
    {
        if (CurrentState != UnitState.OnField) return false;
        var field = GetSpawnHexField();
        if (field == null || !IsValidSpawnHex(hex)) return false;
        var target = (Vector3)field.Call("get_hex_global_position", hex.X, hex.Y);
        target.Y += heightOffset;
        return SetPositionOnField(hex, target);
    }

    // Spawns a unit (default DummyUnit) near this unit or at options target.
    public UnitBase SpawnUnit(
        string unitName = "DummyUnit",
        int playerOwner = 0,
        float lifeDuration = 0f,
        bool removeAfterCombat = false,
        bool untargetable = false,
        UnitSpawnOptions options = null,
        bool interactable = true)
    {
        var manager = PlayerManager.Instance;
        int ownerId = playerOwner > 0 ? playerOwner : OwningPlayerNumber;
        var board = manager?.GetBoard(BoardId);
        if (manager == null || board?.UnitsContainer == null || ownerId <= 0) return null;

        bool useInvisibleUnit = string.IsNullOrWhiteSpace(unitName);
        bool useDummyUnit = useInvisibleUnit
            || string.Equals(unitName, "DummyUnit", StringComparison.OrdinalIgnoreCase)
            || string.Equals(unitName, "Target Dummy", StringComparison.OrdinalIgnoreCase);
        var definition = useDummyUnit ? null : GameDatabase.GetUnit(unitName);
        var scene = useDummyUnit
            ? MoeChess.Common.ResourceCache.GetScene("res://scenes/units/unit_dummy.tscn")
            : definition != null
                ? MoeChess.Common.ResourceCache.GetScene(definition.ScenePath)
                : null;

        UnitBase spawned = useDummyUnit
            ? scene?.Instantiate<DummyUnit>()
            : scene?.Instantiate<UnitBase>();
        if (spawned == null) return null;

        bool isEnemy = ownerId != board.OwnerPlayerId;
        var field = isEnemy ? board.EnemyHexField : board.PlayerHexField;
        if (field == null)
        {
            spawned.Free();
            return null;
        }

        bool allowOccupiedHex = options?.AllowOccupiedHex ?? false;
        Vector3 desiredPosition = options?.Position ?? GlobalPosition;
        Vector2I hex = options?.Hex
            ?? (allowOccupiedHex
                ? (Vector2I)field.Call("get_closest_hex", desiredPosition)
                : FindClosestFreeSpawnHex(field, desiredPosition));
        if (!IsValidSpawnHex(hex))
        {
            spawned.Free();
            return null;
        }

        bool isHexFree = IsSpawnHexFree(field, hex);
        if (!isHexFree && !allowOccupiedHex)
        {
            spawned.Free();
            return null;
        }

        spawned.UnitName = useDummyUnit ? "Target Dummy" : definition.Name;
        if (useDummyUnit)
            spawned.Cost = 0;
        spawned.OwningPlayerNumber = ownerId;
        spawned.IsEnemyUnit = isEnemy;
        spawned.BoardId = BoardId;
        spawned.HexCoord = hex;
        spawned.CurrentState = UnitState.OnField;
        spawned.NetworkInstanceId = (NetworkInstanceId > 0 ? NetworkInstanceId * 100 : 10000) + (_spawnCount++);
        spawned.IsSpawnedUnit = true;
        spawned.IsInteractable = interactable;
        spawned.RemoveSpawnedUnitAfterCombat = removeAfterCombat;
        spawned.Visible = !useInvisibleUnit;

        Vector3 target = allowOccupiedHex && options?.Position is Vector3 requestedPosition && options?.Hex == null
            ? requestedPosition
            : (Vector3)field.Call("get_hex_global_position", hex.X, hex.Y);
        target.Y += options?.HeightOffset ?? 0f;

        board.UnitsContainer.AddChild(spawned);
        if (allowOccupiedHex)
        {
            spawned.GlobalPosition = target;
        }
        else
        {
            field.Call("place_unit", hex.X, hex.Y, spawned);
        }

        spawned.OnDropped(target, false);
        spawned.RestingPosition = target;

        if (!allowOccupiedHex)
        {
            var gridCoord = HexBattleGrid.Instance?.WorldToGrid(target, BoardId) ?? new Vector2I(-1, -1);
            if (gridCoord.X >= 0)
                HexBattleGrid.Instance?.SetUnitAt(gridCoord, spawned, BoardId);
        }

        if (untargetable)
            spawned.AddPermanentStatus("untargetable");

        if (lifeDuration > 0f)
        {
            if (MoeChess.Combat.Determinism.CombatTickScheduler.IsSimulationActive)
            {
                spawned._spawnLifetimeHandle = MoeChess.Combat.Determinism.CombatTickScheduler.ScheduleDelay(
                    lifeDuration,
                    spawned.RemoveSpawnedUnit,
                    owner: spawned,
                    requireOwnerAlive: false,
                    requireOwnerValid: true);
            }
            else
            {
                spawned._spawnLifetimeTimer = new Timer
                {
                    Name = "SpawnLifetimeTimer",
                    OneShot = true,
                    WaitTime = lifeDuration
                };
                spawned.AddChild(spawned._spawnLifetimeTimer);
                spawned._spawnLifetimeTimer.Timeout += spawned.RemoveSpawnedUnit;
                spawned._spawnLifetimeTimer.Start();
            }
        }

        if (manager.IsCombatActive && !allowOccupiedHex)
            spawned.CombatAI?.StartCombat();

        return spawned;
    }

    private Node GetSpawnHexField()
    {
        var board = PlayerManager.Instance?.GetBoard(BoardId);
        return board == null ? null : (IsEnemyUnit ? board.EnemyHexField : board.PlayerHexField);
    }

    private static bool IsValidSpawnHex(Vector2I hex) =>
        hex.X >= 0 && hex.X < 4 && hex.Y >= 0 && hex.Y < 9;

    private static bool IsSpawnHexFree(Node field, Vector2I hex)
    {
        var occupant = field.Call("get_unit_at_hex", hex.X, hex.Y).AsGodotObject() as UnitBase;
        return occupant == null || occupant.Stats.IsDead || occupant.IsQueuedForDeletion();
    }

    private static Vector2I FindClosestFreeSpawnHex(Node field, Vector3 desiredPosition)
    {
        Vector2I bestHex = new(-1, -1);
        float bestDistance = float.MaxValue;
        for (int row = 0; row < 4; row++)
        {
            for (int column = 0; column < 9; column++)
            {
                var hex = new Vector2I(row, column);
                if (!IsSpawnHexFree(field, hex)) continue;
                var worldPosition = (Vector3)field.Call("get_hex_global_position", row, column);
                float distance = worldPosition.DistanceSquaredTo(desiredPosition);
                if (distance < bestDistance)
                {
                    bestDistance = distance;
                    bestHex = hex;
                }
            }
        }
        return bestHex;
    }

    private bool SetPositionOnField(Vector2I hex, Vector3 worldPosition)
    {
        if (!IsValidSpawnHex(hex)) return false;
        var field = GetSpawnHexField();
        if (field == null || !IsSpawnHexFree(field, hex) && hex != HexCoord) return false;

        var oldHex = HexCoord;
        if (IsValidSpawnHex(oldHex))
        {
            var occupant = field.Call("get_unit_at_hex", oldHex.X, oldHex.Y).AsGodotObject() as UnitBase;
            if (occupant == this)
                field.Call("unplace_unit", oldHex.X, oldHex.Y);
        }

        field.Call("place_unit", hex.X, hex.Y, this);
        HexCoord = hex;
        GlobalPosition = worldPosition;
        RestingPosition = worldPosition;

        var grid = HexBattleGrid.Instance;
        if (grid != null)
        {
            grid.RemoveUnit(this, BoardId);
            var gridCoord = grid.WorldToGrid(worldPosition, BoardId);
            if (gridCoord.X >= 0)
            {
                grid.SetUnitAt(gridCoord, this, BoardId);
                if (CombatAI?.IsCombatActive == true)
                    CombatAI.CurrentGridCoord = gridCoord;
            }
        }

        ResetVisualRootOffset();
        CombatAI?.ResetVisualInterpolation();
        CombatAI?.ClearCachedPath();
        return true;
    }

    internal void RemoveSpawnedUnit()
    {
        if (!IsSpawnedUnit || IsQueuedForDeletion()) return;
        if (_spawnLifetimeHandle > 0)
        {
            MoeChess.Combat.Determinism.CombatTickScheduler.Cancel(_spawnLifetimeHandle);
            _spawnLifetimeHandle = 0;
        }
        var field = GetSpawnHexField();
        if (field != null && IsValidSpawnHex(HexCoord))
        {
            var occupant = field.Call("get_unit_at_hex", HexCoord.X, HexCoord.Y).AsGodotObject() as UnitBase;
            if (occupant == this)
                field.Call("unplace_unit", HexCoord.X, HexCoord.Y);
        }
        HexBattleGrid.Instance?.RemoveUnit(this, BoardId);
        RemoveSpawnedUnitAfterCombat = false;
        if (CombatAI?.IsCombatActive == true)
            CombatAI.StopCombat();
        QueueFree();
    }

	public virtual void OnDropped(Vector3 targetPos, bool isBench, int benchSlot = -1)
	{
		IsBeingDragged = false;
		SetHeldLayerPriority(false);
		SetVisualLayers(1u);
		// Enable collider immediately on drop so unit can be clicked/held without delay
		if (Collider != null)
		{
			Collider.Disabled = false;
		}

		if (_isHovered)
		{
			UpdateOutlineStyle();
		}
		else
		{
			SetOutlineVisible(false);
		}
		// Re-apply outline now that dragging has ended.
		ApplyOutlineMaterial(_isOutlineActive && _enableOutline);

		if (isBench)
		{
			CurrentState = UnitState.Benched;
			BenchSlotIndex = benchSlot;
			HexCoord = new Vector2I(-1, -1);
			if (IsEnemyUnit)
				SetFacingNorth();
			else
				SetFacingSouth(); // "units must always face south when benched"
		}
		else
		{
			CurrentState = UnitState.OnField;
			MarkFieldDeployed();
			BenchSlotIndex = -1;
			if (IsEnemyUnit)
				SetFacingSouth(); // enemy fielded units face south toward player
			else
				SetFacingNorth(); // player fielded units face north toward opponent
		}

		SynergyManager.OnUnitFieldStateChanged(this);

		if (CombatAI != null)
		{
			CombatAI.CurrentGridCoord = new Vector2I(-1, -1);
			CombatAI.ClearCachedPath();
		}

		HealthBar3D?.UpdatePosition();
		HealthBar3D?.UpdateBars();
		SnapTo(targetPos, SnapDuration);

		if (OwningPlayerNumber > 0)
		{
			GameActions.NotifyBoardStateChanged(OwningPlayerNumber);
		}
	}

	
	// Stops placement tween before another system moves the unit.
	public void CancelSnapTween()
	{
		if (_snapTween != null && _snapTween.IsValid())
		{
			_snapTween.Kill();
		}

		_snapTween = null;
	}

	public virtual void SnapTo(Vector3 targetPos, float duration = -1f)
	{
		float dur = duration > 0f ? duration : SnapDuration;
		RestingPosition = targetPos;
		Velocity = Vector3.Zero;
		if (_snapTween != null && _snapTween.IsValid())
		{
			_snapTween.Kill();
		}

		if (Collider != null && !IsBeingDragged)
		{
			Collider.Disabled = false;
		}

		_snapTween = CreateTween();
		_snapTween.SetParallel(false);
		_snapTween.TweenProperty(this, "global_position", targetPos, dur)
			.SetTrans(Tween.TransitionType.Cubic)
			.SetEase(Tween.EaseType.Out);

		_snapTween.TweenCallback(Callable.From(() =>
		{
			GlobalPosition = targetPos;
			Velocity = Vector3.Zero;
			if (Collider != null && !IsBeingDragged)
			{
				Collider.Disabled = false;
			}
		}));
	}


	public virtual void SetFacingSouth()
	{
		// South is down towards the screen/player (+Z)
		Rotation = new Vector3(0f, Mathf.DegToRad(BenchFacingDegrees), 0f);
	}

	public virtual void SetFacingNorth()
	{
		// North is up towards opponent (-Z)
		Rotation = new Vector3(0f, Mathf.DegToRad(FieldFacingDegrees), 0f);
	}

	public void SetFacingBench() => SetFacingSouth();
	public void SetFacingField() => SetFacingNorth();

	[ExportGroup("Required Unit Animations")]
	[Export] public string StandAnimName { get; set; } = "Stand";
	[Export] public string WalkAnimName { get; set; } = "Walk";
	[Export] public Godot.Collections.Array<string> AttackAnimNames { get; set; } = new();
	[Export] public string CastAnimName { get; set; } = "Spell - 1";
	[Export] public string DeathAnimName { get; set; } = "Death";
	[Export] public string WinAnimName { get; set; } = "Stand - 2";

	public string AttackAnimName
	{
		get => AttackAnimNames.Count > 0 ? AttackAnimNames[0] : "Attack - 1";
		set
		{
			if (AttackAnimNames.Count == 0) AttackAnimNames.Add(value);
			else AttackAnimNames[0] = value;
		}
	}

	private int _attackVariantIndex = 0;
	private bool _pendingStandAfterAnim;

	public virtual void PlayStand() => PlayStand(true);
	public virtual void PlayStand(bool loop)
	{
		if (CurrentState == UnitState.OnField && CombatAI?.IsCombatActive == true && AnimPlayer != null && AnimPlayer.IsPlaying())
		{
			string current = AnimPlayer.CurrentAnimation;
			var anim = AnimPlayer.HasAnimation(current) ? AnimPlayer.GetAnimation(current) : null;
			if (anim != null && anim.LoopMode == Animation.LoopModeEnum.None
				&& current != StandAnimName && current != WalkAnimName
				&& current != "stand" && current != "stand_normal" && current != "idle" && current != "Stand"
				&& current != "walk" && current != "walk_normal" && current != "run" && current != "Walk" && current != "Run")
			{
				_pendingStandAfterAnim = true;
				return;
			}
		}

		_isPlayingStopAnim = false;
		PlayAnimationWithFallbacks(StandAnimName, loop, 1.0f, false, 0.25, "stand", "stand_normal", "idle", "Stand");
	}

	public virtual void PlayWalk() => PlayWalk(true);
	public virtual void PlayWalk(bool loop)
	{
		_pendingStandAfterAnim = false;
		_isPlayingStopAnim = false;
		PlayAnimationWithFallbacks(WalkAnimName, loop, 1.0f, false, 0.2, "walk", "walk_normal", "run", "Walk", "Run");
	}

	public virtual void PlayWalkStop()
	{
		if (AnimPlayer != null)
		{
			string stopAnim = null;
			if (AnimPlayer.HasAnimation("walk_stop")) stopAnim = "walk_stop";
			else if (AnimPlayer.HasAnimation("10")) stopAnim = "10";

			if (stopAnim != null)
			{
				_isPlayingStopAnim = true;
				PlayAnimation(stopAnim, false, 1.0f, true, DefaultBlendTime);
				return;
			}
		}
		_isPlayingStopAnim = false;
		PlayStand(true);
	}

	protected virtual void OnAnimationFinished(StringName animName)
	{
		if (_pendingStandAfterAnim && !Stats.IsDead)
		{
			_pendingStandAfterAnim = false;
			PlayStand(true);
		}
		string nameStr = animName.ToString();
		if (_isPlayingStopAnim || nameStr == "walk_stop" || nameStr == "10")
		{
			_isPlayingStopAnim = false;
			PlayStand(true);
		}
	}

	private void ResetAnimationToStand()
	{
		_pendingStandAfterAnim = false;
		_isPlayingStopAnim = false;
		if (AnimPlayer != null && GodotObject.IsInstanceValid(AnimPlayer))
		{
			AnimPlayer.Stop();
		}
		PlayStand(true);
	}

	public virtual void PlayAttack() => PlayAttack(-1, false, 1.0f);
	public virtual void PlayAttack(bool loop) => PlayAttack(-1, loop, 1.0f);
	public virtual void PlayAttack(int variantIndex) => PlayAttack(variantIndex, false, 1.0f);
	public virtual void PlayAttack(int variantIndex, bool loop) => PlayAttack(variantIndex, loop, 1.0f);
	public virtual void PlayAttack(int variantIndex, bool loop, float speedScale)
	{
		_pendingStandAfterAnim = false;
		string targetAnim = null;
		if (AttackAnimNames != null && AttackAnimNames.Count > 0)
		{
			if (variantIndex >= 0 && variantIndex < AttackAnimNames.Count)
			{
				targetAnim = AttackAnimNames[variantIndex];
			}
			else
			{
				int randIdx = NetworkInstanceId > 0
					? MoeChess.Combat.Determinism.CombatRng.RandRange((ulong)NetworkInstanceId, 1, (ulong)CombatSimulationController.CurrentTick, 0, AttackAnimNames.Count)
					: (int)(GD.Randi() % (uint)AttackAnimNames.Count);
				targetAnim = AttackAnimNames[randIdx];
			}
		}

		if (string.IsNullOrEmpty(targetAnim))
		{
			targetAnim = AttackAnimName;
		}

		PlayAnimationWithFallbacks(targetAnim, loop, speedScale, true, "attack", "Attack", "Attack - 1", "Attack - 2");
	}

	public virtual void PlayCast() => PlayCast(false);
	public virtual void PlayCast(bool loop)
	{
		_pendingStandAfterAnim = false;
		PlayAnimationWithFallbacks(CastAnimName, loop, 1.0f, true, "cast", "spell", "Spell", "Spell - 1", "Spell - 2", "Spell - 3");
	}

	public virtual void PlayDeath() => PlayDeath(false);
	public virtual void PlayDeath(bool loop)
	{
		_pendingStandAfterAnim = false;
		PlayAnimationWithFallbacks(DeathAnimName, loop, 1.0f, true, "death", "Death", "Death - 1", "Death - 2", "Die", "die");
	}

	public virtual void PlayWin() => PlayWin(true);
	public virtual void PlayWin(bool loop)
	{
		_pendingStandAfterAnim = false;
		PlayAnimationWithFallbacks(WinAnimName, loop, 1.0f, false, "win", "victory", "Victory", "Stand - 2");
	}

	public void PlayIdle() => PlayStand();

	public virtual bool PlayAnimationWithFallbacks(string preferred, bool loop = true, params string[] fallbacks)
	{
		return PlayAnimationWithFallbacks(preferred, loop, 1.0f, false, DefaultBlendTime, fallbacks);
	}

	public virtual bool PlayAnimationWithFallbacks(string preferred, bool loop, float customSpeed, params string[] fallbacks)
	{
		return PlayAnimationWithFallbacks(preferred, loop, customSpeed, false, DefaultBlendTime, fallbacks);
	}

	public virtual bool PlayAnimationWithFallbacks(string preferred, bool loop, float customSpeed, bool forceRestart, params string[] fallbacks)
	{
		return PlayAnimationWithFallbacks(preferred, loop, customSpeed, forceRestart, DefaultBlendTime, fallbacks);
	}

	public virtual bool PlayAnimationWithFallbacks(string preferred, bool loop, float customSpeed, bool forceRestart, double customBlend, params string[] fallbacks)
	{
		if (AnimPlayer == null) return false;

		string animationName = FindAnimationName(preferred);
		if (animationName == null)
		{
			foreach (var fb in fallbacks)
			{
				animationName = FindAnimationName(fb);
				if (animationName != null) break;
			}
		}

		if (animationName == null) return false;
		PlayAnimation(animationName, loop, customSpeed, forceRestart, customBlend);
		return true;
	}

	private string FindAnimationName(string candidate)
	{
		if (AnimPlayer == null || string.IsNullOrEmpty(candidate)) return null;
		if (AnimPlayer.HasAnimation(candidate)) return candidate;

		foreach (StringName available in AnimPlayer.GetAnimationList())
		{
			if (string.Equals(available.ToString(), candidate, StringComparison.OrdinalIgnoreCase))
			{
				return available.ToString();
			}
		}

		return null;
	}

	public virtual void ApplyDatabaseStats(int starLevel = 1)
	{
		Stats.RemoveItemBonuses();
		Stats.dmg_multiplier = 1f;
		var data = GameDatabase.GetUnit(UnitName) ?? UnitRegistry.Get(UnitName);
		if (data != null)
		{
			Cost = data.Cost;
			if (string.IsNullOrEmpty(IconPath) && !string.IsNullOrEmpty(data.IconPath))
			{
				IconPath = data.IconPath;
			}
			Stats.unit_role = !string.IsNullOrEmpty(data.Role) ? data.Role : "Fighter";
			Stats.unit_origins = data.Origins;
			Stats.unit_traits = data.Traits;

			StandAnimName = data.Animations.Stand;
			WalkAnimName = data.Animations.Walk;
			CastAnimName = data.Animations.Cast;
			DeathAnimName = data.Animations.Death;
			WinAnimName = data.Animations.Win;

			AttackAnimNames.Clear();
			if (data.Animations.Attacks != null)
			{
				foreach (var atk in data.Animations.Attacks)
				{
					AttackAnimNames.Add(atk);
				}
			}

			var s = data.GetStarStats(starLevel);
			Stats.star_lv = starLevel;
			Stats.health_max = s.health_max;
			Stats.health_current = s.health_max;
			Stats.mana_max = s.mana_max;
			Stats.mana_current = s.mana_starting;
			Stats.mana_starting = s.mana_starting;
			Stats.atk_dmg = s.atk_dmg;
			Stats.ap = s.ap;
			Stats.armor = s.armor;
			Stats.magicres = s.magicres;
			Stats.atk_spd = s.atk_spd;
			Stats.crit_ch = s.crit_ch;
			Stats.crit_dmg = s.crit_dmg;
			Stats.range = data.range;
			Stats.attack_type = data.attack_type;
			Stats.ability = data.AbilityId;
			var abiTpl = GameDatabase.GetAbility(data.AbilityId);
			Ability = abiTpl != null ? abiTpl.Clone() : new AbilityData { Id = data.AbilityId };
			Stats.cast_time = Ability?.CastTime ?? (data.cast_time > 0.05f ? data.cast_time : 0.5f);
			Stats.can_cast_without_target = data.can_cast_without_target;
			Stats.ms = data.ms;
			Stats.mana_gain_per_atk = data.mana_gain_per_atk;

			// Role tables override stats for Cost >= 1 units (Cost 0 keeps SetStar).
			if (data.Cost >= 1)
			{
				int starIdx = Mathf.Clamp(starLevel, 1, 3) - 1;
				Stats.health_max = RoleStatTable.BaseHealth(data.Role, data.Cost)
					+ RoleStatTable.AdditionalHealth(data.Role, starLevel);
				Stats.health_current = Stats.health_max;
				Stats.atk_dmg = RoleStatTable.AttackDamage(data.Role, starIdx);
				Stats.ap = RoleStatTable.Ap(data.Role, starIdx);
				Stats.armor = RoleStatTable.Armor(data.Role, starIdx);
				Stats.magicres = RoleStatTable.MagicResist(data.Role, starIdx);
				Stats.mana_gain_per_atk = RoleStatTable.ManaGainPerAttack(data.Role);
				// Uniform movement speed across all Cost >= 1 units.
				Stats.ms = CombatTuning.UniformMoveSpeed;
			}
			Stats.damage_point_ratio = data.damage_point_ratio > 0.001f ? data.damage_point_ratio : CombatTuning.DefaultDamagePointRatio;
			Stats.damage_point = data.damage_point;
			if (data.projectile_speed > 0.001f) Stats.projectile_speed = data.projectile_speed;
			Stats.vfx_attack = data.vfx_attack ?? "";
			Stats.vfx_projectile = data.vfx_projectile ?? "";
			Stats.vfx_hit = data.vfx_hit ?? "";
			Stats.scale_vfx = data.scale_vfx > 0.01f ? data.scale_vfx : 1.0f;
			Stats.attach_source = !string.IsNullOrEmpty(data.attach_source) ? data.attach_source : "weapon";
			Stats.attach_target = !string.IsNullOrEmpty(data.attach_target) ? data.attach_target : "chest";


			// Reset temporary buffs on stat reload
			ClearTempBuffs(false);

			float baseScale = data.ModelScale > 0.0001f ? data.ModelScale : (VisualModel != null && VisualModel.Scale.X > 0.0001f ? VisualModel.Scale.X : 1.75f);
			ModelScale = baseScale * (1.0f + (starLevel - 1) * 0.12f);

			if (string.IsNullOrEmpty(OriginalScenePath) && !string.IsNullOrEmpty(data.ScenePath))
			{
				OriginalScenePath = data.ScenePath;
				CurrentScenePath = data.ScenePath;
			}
		}
		else
		{
			Stats.star_lv = starLevel;
			ModelScale = 1.75f + (starLevel - 1) * 0.4f;
		}

		// Reapply permanent bonuses on star / stat update
		ApplyPermanentBonuses();

		// Reapply equipped items so item stats are never lost on star-up
		Stats?.ReapplyEquippedItems();
		ItemEffects?.Reconcile();

		// Update health_current to match total health with permanent and item bonuses
		if (Stats != null)
		{
			Stats.health_current = Stats.health_total;
			Stats.mana_current = Mathf.Clamp(Stats.mana_starting, 0, Stats.mana_total);
		}
	}

	public virtual void SetStarLevel(int starLevel)
	{
		ApplyDatabaseStats(starLevel);
		HealthBar3D?.UpdateBars();
		if (_isOutlineActive)
		{
			UpdateOutline();
		}
	}

	public bool GetEquipmentTarget(out Vector2I hex, out int benchSlot)
	{
		hex = CurrentState == UnitState.OnField ? HexCoord : new Vector2I(-1, -1);
		benchSlot = CurrentState == UnitState.Benched ? BenchSlotIndex : -1;
		return benchSlot >= 0 || (hex.X >= 0 && hex.Y >= 0);
	}

	public virtual int GetStarLevel() => Stats?.star_lv ?? 1;

	public static int GetLevel(UnitBase unit) => unit?.GetStarLevel() ?? 1;
	public int Level => GetStarLevel();

	public float AP => Stats?.ap ?? 0f;
	public float AD => Stats?.atk_dmg ?? 0f;
	public float AS => Stats?.atk_spd ?? 0f;

	public T ByStar<T>(T star1, T star2, T star3) => Level switch { 2 => star2, >= 3 => star3, _ => star1 };
	public static T ByStar<T>(int star, T star1, T star2, T star3) => star switch { 2 => star2, >= 3 => star3, _ => star1 };

	public bool CanBeTargeted => CombatAI != null ? CombatAI.CanUnitBeTargeted(this) : (Stats != null && !Stats.IsDead && Stats.CanBeTargeted && IsInteractable && CurrentState == UnitState.OnField);

	public bool IsEnemyTo(UnitBase other)
	{
		if (other == null || other == this) return false;
		if (CombatAI != null) return CombatAI.IsEnemyToUnit(other);
		if (other.BoardId != BoardId && other.BoardId != 0 && BoardId != 0) return false;
		return (other.IsEnemyUnit != IsEnemyUnit) || (other.OwningPlayerNumber != OwningPlayerNumber && other.OwningPlayerNumber > 0 && OwningPlayerNumber > 0);
	}

	public List<UnitBase> FindTargets(int count, bool enemiesOnly = true, bool aliveOnly = true, float maxDistance = 0f)
	{
		var list = new List<UnitBase>();
		if (count <= 0) return list;

		var candidates = GetUnitsForBoard(BoardId);
		for (int i = 0; i < candidates.Count; i++)
		{
			var u = candidates[i];
			if (u == null || !GodotObject.IsInstanceValid(u) || u.IsQueuedForDeletion() || u == this) continue;
			if (aliveOnly && (u.IsDead || u.CurrentState != UnitState.OnField)) continue;
			if (enemiesOnly && (!IsEnemyTo(u) || !u.CanBeTargeted)) continue;
			if (maxDistance > 0.001f && GlobalPosition.DistanceTo(u.GlobalPosition) > maxDistance) continue;
			list.Add(u);
		}

		if (list.Count > 1)
		{
			Vector3 myPos = GlobalPosition;
			list.Sort((a, b) => myPos.DistanceSquaredTo(a.GlobalPosition).CompareTo(myPos.DistanceSquaredTo(b.GlobalPosition)));
		}

		if (list.Count > count)
		{
			list.RemoveRange(count, list.Count - count);
		}
		return list;
	}

	public UnitBase FindRandomAlly(bool includeSelf = false)
	{
		var eligible = new List<UnitBase>();
		var candidates = GetUnitsForBoard(BoardId);
		for (int i = 0; i < candidates.Count; i++)
		{
			var u = candidates[i];
			if (u != null && GodotObject.IsInstanceValid(u) && !u.IsDead && u.CurrentState == UnitState.OnField && !IsEnemyTo(u) && u.IsInteractable && !u.IsSpawnedUnit && (includeSelf || u != this))
			{
				eligible.Add(u);
			}
		}
		if (eligible.Count == 0) return null;
		eligible.Sort((a, b) =>
		{
			int cmp = a.NetworkInstanceId.CompareTo(b.NetworkInstanceId);
			if (cmp != 0) return cmp;
			cmp = a.HexCoord.X.CompareTo(b.HexCoord.X);
			return cmp != 0 ? cmp : a.HexCoord.Y.CompareTo(b.HexCoord.Y);
		});
		int idx = MoeChess.Combat.Determinism.CombatRng.RandRange(
			(ulong)(NetworkInstanceId > 0 ? NetworkInstanceId : BoardId),
			0x414C4C59UL,
			(ulong)CombatSimulationController.CurrentTick,
			0,
			eligible.Count);
		return eligible[idx];
	}

	[Export] public bool IsStrongestUnit { get; set; } = false;
	public virtual bool RequiresStrongestUnit => false;


	public virtual bool IsStrongestOnField()
	{
		if (IsStrongestUnit) return true;
		var strongest = GetStrongestVersionInPlayerBoard();
		return ReferenceEquals(strongest, this);
	}


	public static int CompareUnitStrength(UnitBase a, UnitBase b)
	{
		if (ReferenceEquals(a, b)) return 0;
		if (a == null) return -1;
		if (b == null) return 1;

		// 1. Star level
		int starA = a.GetStarLevel();
		int starB = b.GetStarLevel();
		if (starA != starB) return starA.CompareTo(starB);

		// 2. Equipped items count
		int itemsA = a.Stats?.GetEquippedItemCount() ?? 0;
		int itemsB = b.Stats?.GetEquippedItemCount() ?? 0;
		if (itemsA != itemsB) return itemsA.CompareTo(itemsB);

		// 3. Stat totals (AD + AP + Max HP)
		float statsA = (a.Stats?.atk_dmg ?? 0) + (a.Stats?.ap ?? 0) + (a.Stats?.health_total ?? 0);
		float statsB = (b.Stats?.atk_dmg ?? 0) + (b.Stats?.ap ?? 0) + (b.Stats?.health_total ?? 0);
		int statsComp = statsA.CompareTo(statsB);
		if (statsComp != 0) return statsComp;

		// 4. Deterministic tie breaker: NetworkId, HexCoord, then InstanceId
		if (a.NetworkInstanceId != b.NetworkInstanceId && a.NetworkInstanceId > 0 && b.NetworkInstanceId > 0)
		{
			return b.NetworkInstanceId.CompareTo(a.NetworkInstanceId);
		}
		if (a.HexCoord.X != b.HexCoord.X) return b.HexCoord.X.CompareTo(a.HexCoord.X);
		if (a.HexCoord.Y != b.HexCoord.Y) return b.HexCoord.Y.CompareTo(a.HexCoord.Y);
		return b.GetInstanceId().CompareTo(a.GetInstanceId());
	}

	public UnitBase GetStrongestVersionInPlayerBoard()
	{
		UnitBase strongest = null;

		int bId = BoardId > 0 ? BoardId : (OwningPlayerNumber > 0 ? OwningPlayerNumber : 1);
		var boardUnits = GetUnitsForBoard(bId);
		for (int i = 0; i < boardUnits.Count; i++)
		{
			var unit = boardUnits[i];
			if (unit == null || !GodotObject.IsInstanceValid(unit) || unit.IsQueuedForDeletion() ||
				unit.CurrentState != UnitState.OnField ||
				unit.Stats == null || unit.Stats.IsDead || unit.Stats.health_current <= 0 ||
				unit.UnitName != UnitName)
				continue;

			if (bId > 0 && unit.BoardId > 0 && unit.BoardId != bId) continue;
			if (OwningPlayerNumber > 0 && unit.OwningPlayerNumber > 0 && unit.OwningPlayerNumber != OwningPlayerNumber) continue;

			if (strongest == null || CompareUnitStrength(unit, strongest) > 0)
			{
				strongest = unit;
			}
		}
		return strongest ?? (CurrentState == UnitState.OnField ? this : null);
	}

	private static readonly Dictionary<string, List<UnitBase>> _strongestGroupScratch = new(StringComparer.OrdinalIgnoreCase);
	private static readonly Stack<List<UnitBase>> _strongestListPool = new();
	private static readonly Comparison<UnitBase> _descendingStrengthComparison = (a, b) => CompareUnitStrength(b, a);

	public static void UpdateStrongestUnitsForPlayer(int boardId, int playerId, string unitName = null)
	{
		if (boardId <= 0 && playerId <= 0) return;
		int bId = boardId > 0 ? boardId : playerId;
		var boardUnits = GetUnitsForBoard(bId);
		_strongestGroupScratch.Clear();

		try
		{
			for (int i = 0; i < boardUnits.Count; i++)
			{
				var u = boardUnits[i];
				if (u == null || !GodotObject.IsInstanceValid(u) || u.IsQueuedForDeletion()) continue;
				if (u.BoardId != bId || (playerId > 0 && u.OwningPlayerNumber != playerId)) continue;
				if (u.CurrentState != UnitState.OnField || u.Stats == null || u.Stats.IsDead || u.Stats.health_current <= 0)
				{
					if (u.IsStrongestUnit)
					{
						u.IsStrongestUnit = false;
					}
					continue;
				}
				if (!string.IsNullOrEmpty(unitName) && !string.Equals(u.UnitName, unitName, StringComparison.OrdinalIgnoreCase))
					continue;

				if (!_strongestGroupScratch.TryGetValue(u.UnitName, out var list))
				{
					list = _strongestListPool.Count > 0 ? _strongestListPool.Pop() : new List<UnitBase>();
					list.Clear();
					_strongestGroupScratch[u.UnitName] = list;
				}
				list.Add(u);
			}

			foreach (var (_, list) in _strongestGroupScratch)
			{
				list.Sort(_descendingStrengthComparison); // Descending strength
				for (int i = 0; i < list.Count; i++)
				{
					bool isStrongest = (i == 0);
					var u = list[i];
					u.IsStrongestUnit = isStrongest;
				}
			}
		}
		finally
		{
			foreach (var (_, list) in _strongestGroupScratch)
			{
				list.Clear();
				_strongestListPool.Push(list);
			}
			_strongestGroupScratch.Clear();
		}
	}

	// Generic Unit Stacks (Persistent across rounds vs Round-scoped)
	public Dictionary<string, float> PersistentStacks { get; } = new(StringComparer.OrdinalIgnoreCase);
	public Dictionary<string, float> RoundStacks { get; } = new(StringComparer.OrdinalIgnoreCase);

	public float GetStack(string key, bool persistent = false)
	{
		if (string.IsNullOrEmpty(key)) return 0f;
		var dict = persistent ? PersistentStacks : RoundStacks;
		return dict.TryGetValue(key, out float val) ? val : 0f;
	}

	public void AddStack(string key, float amount = 1f, bool persistent = false)
	{
		if (string.IsNullOrEmpty(key)) return;
		var dict = persistent ? PersistentStacks : RoundStacks;
		dict[key] = (dict.TryGetValue(key, out float val) ? val : 0f) + amount;
	}

	public void SetStack(string key, float amount, bool persistent = false)
	{
		if (string.IsNullOrEmpty(key)) return;
		var dict = persistent ? PersistentStacks : RoundStacks;
		dict[key] = amount;
	}

	public bool RemoveStack(string key, float amount = 1f, bool persistent = false)
	{
		if (string.IsNullOrEmpty(key)) return false;
		var dict = persistent ? PersistentStacks : RoundStacks;
		if (!dict.TryGetValue(key, out float val)) return false;
		float newVal = val - amount;
		if (newVal <= 0f) dict.Remove(key);
		else dict[key] = newVal;
		return true;
	}

	public void ClearStacks(bool persistent = false)
	{
		if (persistent) PersistentStacks.Clear();
		else RoundStacks.Clear();
	}

	// Permanent Bonuses & Statuses (Persisted across round resets)
	public Dictionary<string, float> PermanentStatBonuses { get; set; } = new();
	public Dictionary<string, Dictionary<string, float>> KeyedPermanentStatBonuses { get; } = new(StringComparer.OrdinalIgnoreCase);
	public List<string> PermanentStatuses { get; set; } = new();

	public void AddPermanentStatBonus(string statName, float amount)
	{
		if (string.IsNullOrEmpty(statName) || Math.Abs(amount) < 0.0001f) return;
		string key = statName.ToLowerInvariant().Replace("_", "");
		if (PermanentStatBonuses.ContainsKey(key)) PermanentStatBonuses[key] += amount;
		else PermanentStatBonuses[key] = amount;

		Stats?.ModifyStat(key, amount);
	}

	public void SetPermanentStatBonus(string statName, float amount)
	{
		if (string.IsNullOrEmpty(statName)) return;
		string key = statName.ToLowerInvariant().Replace("_", "");
		PermanentStatBonuses.TryGetValue(key, out float previousAmount);
		float delta = amount - previousAmount;
		PermanentStatBonuses[key] = amount;
		Stats?.ModifyStat(key, delta);
	}

public float GetKeyedPermanentStatBonus(string sourceKey, string statName)
{
	if (string.IsNullOrWhiteSpace(sourceKey) || string.IsNullOrWhiteSpace(statName)) return 0f;
	string statKey = statName.ToLowerInvariant().Replace("_", "");
	return KeyedPermanentStatBonuses.TryGetValue(sourceKey, out var sourceBonuses) &&
		sourceBonuses.TryGetValue(statKey, out float amount)
		? amount
		: 0f;
}

public void AddKeyedPermanentStatBonus(string sourceKey, string statName, float amount)
{
	SetKeyedPermanentStatBonus(
		sourceKey,
		statName,
		GetKeyedPermanentStatBonus(sourceKey, statName) + amount);
}

public void SetKeyedPermanentStatBonus(string sourceKey, string statName, float amount)
{
	if (string.IsNullOrWhiteSpace(sourceKey) || string.IsNullOrWhiteSpace(statName)) return;
	string statKey = statName.ToLowerInvariant().Replace("_", "");
	KeyedPermanentStatBonuses.TryGetValue(sourceKey, out var sourceBonuses);
	float previousAmount = 0f;
	if (sourceBonuses != null)
		sourceBonuses.TryGetValue(statKey, out previousAmount);

	float delta = amount - previousAmount;
	if (Math.Abs(delta) < 0.0001f) return;

	if (Math.Abs(amount) < 0.0001f)
	{
		if (sourceBonuses != null)
		{
			sourceBonuses.Remove(statKey);
			if (sourceBonuses.Count == 0) KeyedPermanentStatBonuses.Remove(sourceKey);
		}
	}
	else
	{
		if (sourceBonuses == null)
		{
			sourceBonuses = new Dictionary<string, float>(StringComparer.OrdinalIgnoreCase);
			KeyedPermanentStatBonuses[sourceKey] = sourceBonuses;
		}
		sourceBonuses[statKey] = amount;
	}

	Stats?.ModifyStat(statKey, delta);
	if (statKey == "healthmax" && Stats != null)
		Stats.health_current = Mathf.Min(Stats.health_current, Stats.health_total);
	HealthBar3D?.UpdateBars();
}

	public void AddPermanentStatus(string statusName)
	{
		if (string.IsNullOrEmpty(statusName)) return;
		string key = statusName.ToLowerInvariant();
		if (!PermanentStatuses.Contains(key)) PermanentStatuses.Add(key);
		Stats?.AddStatus(key, float.PositiveInfinity);
	}

	public void ApplyPermanentBonuses()
{
	if (Stats == null) return;
	foreach (var kvp in PermanentStatBonuses)
	{
		Stats.ModifyStat(kvp.Key, kvp.Value);
	}
	foreach (var sourceBonuses in KeyedPermanentStatBonuses.Values)
	{
		foreach (var kvp in sourceBonuses)
		{
			Stats.ModifyStat(kvp.Key, kvp.Value);
		}
	}
	foreach (var st in PermanentStatuses)
	{
		Stats.AddStatus(st, float.PositiveInfinity);
	}
}

	public void ResetToOriginalStats()
	{
		ClearTempBuffs(true);
		ResetVisualModel();
		ResetCastTime();
		ResetRoundDamage();
		if (Stats != null)
		{
			Stats.health_current = Stats.health_total;
			Stats.mana_current = Stats.mana_starting;
			foreach (var st in PermanentStatuses)
			{
				Stats.AddStatus(st, float.PositiveInfinity);
			}
		}
		HealthBar3D?.UpdateBars();
	}

	private class TempBuff
	{
		public Action<float> Apply { get; }
		public float Amount { get; }
		public float Duration { get; set; }

		public TempBuff(Action<float> apply, float amount, float duration)
		{
			Apply = apply;
			Amount = amount;
			Duration = duration;
			Apply(Amount);
		}

		public void Revert() => Apply(-Amount);
	}

	public class AbilityBuff
	{
		public string Name { get; set; } = "";
		public int AbilityId { get; set; } = 0;
		public float Duration { get; set; } = 0f;
		public float TotalDuration { get; set; } = 0f;
	}

	private readonly List<TempBuff> _tempBuffs = new();
	private readonly List<AbilityBuff> _activeBuffs = new();
	public IReadOnlyList<AbilityBuff> ActiveBuffs => _activeBuffs;
	public IReadOnlyList<StatusEffect> ActiveStatuses => Stats?.ActiveStatuses ?? (IReadOnlyList<StatusEffect>)System.Array.Empty<StatusEffect>();

	public void AddTempStatModifier(Action<float> applyDelta, float amount, float duration)
	{
		if (Math.Abs(amount) < 0.0001f || Stats == null) return;
		float dur = duration > 0f ? duration : float.PositiveInfinity;
		_tempBuffs.Add(new TempBuff(applyDelta, amount, dur));
		if (!float.IsInfinity(dur)) RefreshBuffProcessState();
	}

	public void ClearTempBuffs(bool revert = true)
	{
		if (revert)
		{
			for (int i = _tempBuffs.Count - 1; i >= 0; i--)
				_tempBuffs[i].Revert();
		}
		_tempBuffs.Clear();
		_activeBuffs.Clear();
		_activeShields.Clear();
		_critRollSequence = 0;
		_abilityCritOverrideGeneration++;
		if (Stats != null)
		{
			Stats.ClearStatuses();
			Stats.ClearAbilityCritSources();
			Stats.shield_current = 0f;
		}
		RoundStacks.Clear();
		SetProcess(false);
		ItemEffects?.RefreshBuffs();
		HealthBar3D?.UpdateBars();
	}

	private int _setTargetLimitBonus;
	private int _setTargetLimitBonusGeneration;

	public void AddTargetLimitBonus(int amount, float duration = 0f)
	{
		Stats.bonus_target_limit += amount;

		if (duration > 0f)
		{
			if (MoeChess.Combat.Determinism.CombatTickScheduler.IsSimulationActive)
			{
				MoeChess.Combat.Determinism.CombatTickScheduler.ScheduleDelay(
					duration,
					() => Stats.bonus_target_limit -= amount,
					owner: this,
					requireOwnerAlive: false,
					requireOwnerValid: true);
				return;
			}
			GetTree().CreateTimer(duration).Timeout += () =>
			{
				if (GodotObject.IsInstanceValid(this))
					Stats.bonus_target_limit -= amount;
			};
		}
	}

	public void SetTargetLimitBonus(int amount, float duration = 0f)
	{
		if (Stats == null) return;

		Stats.bonus_target_limit += amount - _setTargetLimitBonus;
		_setTargetLimitBonus = amount;
		int generation = ++_setTargetLimitBonusGeneration;

		if (duration > 0f)
		{
			if (MoeChess.Combat.Determinism.CombatTickScheduler.IsSimulationActive)
			{
				MoeChess.Combat.Determinism.CombatTickScheduler.ScheduleDelay(
					duration,
					() =>
					{
						if (generation == _setTargetLimitBonusGeneration)
							SetTargetLimitBonus(0);
					},
					owner: this,
					requireOwnerAlive: false,
					requireOwnerValid: true);
				return;
			}
			GetTree().CreateTimer(duration).Timeout += () =>
			{
				if (GodotObject.IsInstanceValid(this) && generation == _setTargetLimitBonusGeneration)
					SetTargetLimitBonus(0);
			};
		}
	}

	public virtual void ApplyTemporaryResistanceBuff(int bonusArmor, int bonusMagicRes, float duration)
	{
		if (bonusArmor != 0) AddTempStat("armor", bonusArmor, duration);
		if (bonusMagicRes != 0) AddTempStat("magicres", bonusMagicRes, duration);
	}

	internal void StepDeterministicBuffsAndStatuses(float dt)
	{
		if (_currentState != UnitState.OnField || Stats == null || Stats.IsDead) return;
		if (!HasFiniteTimedEntries()) return;

		for (int i = _tempBuffs.Count - 1; i >= 0; i--)
		{
			var buff = _tempBuffs[i];
			if (float.IsInfinity(buff.Duration)) continue;
			buff.Duration -= dt;
			if (buff.Duration <= 0f)
			{
				buff.Revert();
				_tempBuffs.RemoveAt(i);
			}
		}

		for (int i = _activeBuffs.Count - 1; i >= 0; i--)
		{
			var buff = _activeBuffs[i];
			if (float.IsInfinity(buff.Duration)) continue;
			buff.Duration -= dt;
			if (buff.Duration <= 0f)
			{
				string statusName = ResolveReservedStatusName(buff.Name);
				if (statusName != null) Stats?.RemoveStatus(statusName);
				_activeBuffs.RemoveAt(i);
			}
		}

		Stats?.Tick(dt);
	}

	public override void _Process(double delta)
	{
		base._Process(delta);
		if (MoeChess.Combat.Determinism.CombatTickScheduler.IsSimulationActive)
		{
			SetProcess(false);
			return;
		}
		if (_currentState != UnitState.OnField || Stats == null || Stats.IsDead || !HasFiniteTimedEntries())
		{
			SetProcess(false);
			return;
		}

		StepDeterministicBuffsAndStatuses((float)delta);

		if (!HasFiniteTimedEntries())
		{
			SetProcess(false);
		}
	}

	private readonly Dictionary<UnitBase, double> _recentDamageSources = new();
	private bool _takedownsAttributed;
	public int Kills { get; private set; }
	public int Assists { get; private set; }
	public int Takedowns => Kills + Assists;
	[ThreadStatic] private static int _damageRecursionDepth = 0;
	private const int MaxDamageRecursionDepth = 10;

	public float RoundMagicDamageDealt { get; set; } = 0f;
	public float RoundPhysicalDamageDealt { get; set; } = 0f;
	public float RoundTrueDamageDealt { get; set; } = 0f;

	public void RecordDamageDealt(DamageType type, float amount)
	{
		if (amount <= 0f) return;
		if (type == DamageType.Magical)
		{
			RoundMagicDamageDealt += amount;
		}
		else if (type == DamageType.Physical)
		{
			RoundPhysicalDamageDealt += amount;
		}
		else if (type == DamageType.TrueDamage)
		{
			RoundTrueDamageDealt += amount;
		}
	}

	public void ResetRoundDamage()
	{
		ItemEffects?.ResetRound();
		RoundMagicDamageDealt = 0f;
		RoundPhysicalDamageDealt = 0f;
		RoundTrueDamageDealt = 0f;
	}

	public static void ResetAllRoundDamage()
	{
		var units = AllUnits;
		for (int i = 0; i < units.Count; i++)
		{
			var u = units[i];
			if (u != null && GodotObject.IsInstanceValid(u))
			{
				u.ResetRoundDamage();
			}
		}
	}

	private uint _critRollSequence = 0;
	private int _abilityCritOverrideGeneration = 0;

	// True if abilities can currently crit (attacks always roll crit_ch).
	public bool CanAbilityCrit => Stats?.can_ability_crit ?? false;

	// Toggles ability crit override, optionally reverting after duration.
	public void SetAbilityCanCrit(bool enabled, float duration = 0f)
	{
		if (Stats == null) return;
		Stats.SetAbilityCanCrit(enabled);
		int gen = ++_abilityCritOverrideGeneration;
		if (duration > 0f)
		{
			AddDelayedAction(duration, () =>
			{
				if (GodotObject.IsInstanceValid(this) && Stats != null && _abilityCritOverrideGeneration == gen)
					Stats.ClearAbilityCanCritOverride();
			});
		}
	}

	// Grants keyed ability crit so multiple sources stack cleanly.
	public void GrantAbilityCrit(string sourceKey, float duration = 0f)
	{
		if (Stats == null || string.IsNullOrWhiteSpace(sourceKey)) return;
		Stats.AddAbilityCritSource(sourceKey);
		if (duration > 0f)
		{
			AddDelayedAction(duration, () =>
			{
				if (GodotObject.IsInstanceValid(this) && Stats != null)
					Stats.RemoveAbilityCritSource(sourceKey);
			});
		}
	}

	// Removes a previously granted keyed ability critical strike source.
	public void RevokeAbilityCrit(string sourceKey)
	{
		if (Stats == null || string.IsNullOrWhiteSpace(sourceKey)) return;
		Stats.RemoveAbilityCritSource(sourceKey);
	}

	private static bool RollCriticalStrike(UnitBase unitSource, DamageSource damageSource)
	{
		if (unitSource == null || !GodotObject.IsInstanceValid(unitSource) || unitSource.Stats == null)
			return false;

		if (unitSource.Stats.crit_ch <= 0f)
			return false;

		bool canCrit = damageSource switch
		{
			DamageSource.Attack => true,
			DamageSource.Ability => unitSource.CanAbilityCrit,
			_ => false
		};

		if (!canCrit)
			return false;

		ulong critStream = (ulong)(unitSource.NetworkInstanceId > 0
			? unitSource.NetworkInstanceId
			: (int)(unitSource.GetInstanceId() & 0x7FFFFFFF));
		ulong domain = damageSource == DamageSource.Attack ? 2UL : 4UL;
		ulong seq = ((ulong)CombatSimulationController.CurrentTick << 16) ^ (ulong)(++unitSource._critRollSequence & 0xFFFF);
		return MoeChess.Combat.Determinism.CombatRng.Randf(critStream, domain, seq) < unitSource.Stats.crit_ch;
	}

	public virtual float TakeDamage(
		float rawDamage = 0f,
		DamageType damageType = DamageType.Physical,
		UnitBase unitSource = null,
		bool? isCrit = null,
		DamageSource damageSource = DamageSource.Attack)
	{
		if (CurrentState != UnitState.OnField || Stats == null || Stats.IsDead) return 0f;
		if (_damageRecursionDepth >= MaxDamageRecursionDepth)
		{
			GD.PushWarning($"[Combat] Infinite damage loop prevented (depth: {_damageRecursionDepth}) between {unitSource?.UnitName} and {UnitName}.");
			return 0f;
		}

		_damageRecursionDepth++;
		try
		{
			float finalDamage = rawDamage;
			DamageType finalType = damageType;
			bool finalCrit;

			if (isCrit.HasValue)
			{
				finalCrit = isCrit.Value;
			}
			else
			{
				finalCrit = RollCriticalStrike(unitSource, damageSource);
				if (finalCrit && unitSource?.Stats != null)
				{
					float critMult = unitSource.Stats.EffectiveCritDamage;
					finalDamage *= critMult;
				}
			}

			if (unitSource != null && GodotObject.IsInstanceValid(unitSource))
			{
				var preCtx = new TriggerContext(unitSource, this, unitSource)
				{
					Damage = finalDamage,
					DamageType = finalType,
					DamageSource = damageSource,
					IsCrit = finalCrit,
					IsPostDamage = false
				};
				unitSource.OnBeforeDamageDealt(preCtx, finalType);
				if (preCtx.IsDamageReplaced)
				{
					finalDamage = preCtx.Damage;
					finalType = preCtx.DamageType;
					finalCrit = preCtx.IsCrit;
				}
			}

			var defCtx = new TriggerContext(this, unitSource, unitSource)
			{
				Damage = finalDamage,
				DamageType = finalType,
				DamageSource = damageSource,
				IsCrit = finalCrit,
				IsPostDamage = false
			};
			OnBeforeDamageTaken(defCtx, finalType);
			if (defCtx.IsDamageReplaced)
			{
				finalDamage = defCtx.Damage;
				finalType = defCtx.DamageType;
				finalCrit = defCtx.IsCrit;
			}

			float effectiveDamage = Stats.GetMitigatedDamage(finalDamage, finalType);

			if (effectiveDamage >= (Stats.health_current + Stats.shield_current) && Stats.health_current > 0)
			{
				OnFatalDamage(defCtx);
				if (defCtx.IsDamageReplaced)
				{
					finalDamage = defCtx.Damage;
					finalType = defCtx.DamageType;
					finalCrit = defCtx.IsCrit;
				}
			}

			float preShield = Stats.shield_current;
			float dealt = Stats.TakeDamage(finalDamage, finalType);
			float absorbed = preShield - Stats.shield_current;
			if (absorbed > 0f) AbsorbShieldDamage(absorbed);
			if (dealt > 0f && unitSource != null && GodotObject.IsInstanceValid(unitSource))
			{
				_recentDamageSources[unitSource] = MoeChess.Combat.Determinism.CombatTickScheduler.GetDeterministicTimeSeconds();
				if (unitSource.Stats != null && unitSource.Stats.omnivamp > 0f)
				{
					int vampHeal = (int)Math.Round(dealt * unitSource.Stats.omnivamp);
					if (vampHeal > 0) unitSource.Heal(vampHeal);
				}
			}
			HealthBar3D?.UpdateBars();
			unitSource?.RecordDamageDealt(finalType, dealt);
			bool previousHadShield = LastHitHadShield;
			LastHitHadShield = preShield > 0f;
			try { CombatEvents.EmitDamageDealt(unitSource, this, finalType, dealt, finalCrit, damageSource); }
			finally { LastHitHadShield = previousHadShield; }
			if (Stats.IsDead && !_takedownsAttributed)
			{
				_takedownsAttributed = true;
				AttributeTakedowns(unitSource);
				OnUnitDied();
			}
			return dealt;
		}
		finally
		{
			_damageRecursionDepth--;
		}
	}

	private Tween _deathWaitTween;
	private bool _deathFadeStarted;

	public virtual void OnUnitDied()
	{
		if (Stats == null || !Stats.IsDead) return;
		SetProcess(false);

		if (IsStrongestUnit)
		{
			IsStrongestUnit = false;
		}
		int bId = BoardId > 0 ? BoardId : OwningPlayerNumber;
		UpdateStrongestUnitsForPlayer(bId, OwningPlayerNumber, UnitName);

		// Detach child VFXs so they survive unit death and finish their animations
		if (IsInsideTree() && GetParent() is Node parentNode && GodotObject.IsInstanceValid(parentNode) && parentNode.IsInsideTree())
		{
			for (int i = GetChildCount() - 1; i >= 0; i--)
			{
				var child = GetChild(i);
				if (child is SpecialEffect vfxChild && !vfxChild.IsQueuedForDeletion() && vfxChild.IsInsideTree())
				{
					vfxChild.FollowTarget = false;
					vfxChild.Reparent(parentNode, keepGlobalTransform: true);
					vfxChild.EndEffect(immediate: false);
				}
			}
		}

		NeutralItemLoot.Instance?.OnNeutralDefeated(this);
		VFX.OnUnitDied(this);

		// 1. Immediately halt combat AI and release grid reservations
		if (CombatAI != null)
		{
			if (CombatAI.AIState != CombatAIState.Dead)
			{
				CombatAI.HandleDeath();
			}
		}
		else
		{
			CombatEvents.EmitUnitDeath(this);
			PlayDeath(false);
			if (Collider != null) Collider.Disabled = true;
			StartDeathSequence();
		}
	}

	public virtual string ResolveDeathAnimationName()
	{
		if (AnimPlayer == null) return null;
		string anim = FindAnimationName(DeathAnimName);
		if (anim != null) return anim;

		string[] fallbacks = { "death", "Death", "Death - 1", "Death - 2", "Die", "die" };
		foreach (var fb in fallbacks)
		{
			anim = FindAnimationName(fb);
			if (anim != null) return anim;
		}
		return null;
	}

	public virtual float GetDeathAnimationDuration()
	{
		string deathAnim = ResolveDeathAnimationName();
		if (!string.IsNullOrEmpty(deathAnim) && AnimPlayer != null && AnimPlayer.HasAnimation(deathAnim))
		{
			float len = (float)AnimPlayer.GetAnimation(deathAnim).Length;
			float speed = MathF.Abs(AnimPlayer.SpeedScale);
			return speed > 0.001f ? len / speed : len;
		}
		return 0f;
	}

	public void StartDeathSequence(float delay = CombatTuning.DeathFadeDelay)
	{
		if (_deathFadeStarted || _deathWaitTween != null || Stats == null || !Stats.IsDead) return;

		if (delay > 0.001f)
		{
			_deathWaitTween = CreateTween();
			_deathWaitTween.TweenInterval(delay);
			_deathWaitTween.TweenCallback(Callable.From(() =>
			{
				_deathWaitTween = null;
				if (GodotObject.IsInstanceValid(this) && Stats != null && Stats.IsDead)
				{
					StartDeathFade();
				}
			}));
		}
		else
		{
			StartDeathFade();
		}
	}

	public void StartDeathFade()
	{
		if (_deathFadeStarted || Stats == null || !Stats.IsDead) return;
		_deathFadeStarted = true;
		_deathWaitTween?.Kill();
		_deathWaitTween = null;
		UnitDeathFade.Start(this);
	}

	public void CancelDeathSequence()
	{
		_deathFadeStarted = false;
		_deathWaitTween?.Kill();
		_deathWaitTween = null;
	}

	// Reverts death dissolve on round reset so units can fade again.
	public void ResetDeathFade() => OnStatsRevived();

	private void OnStatsRevived()
	{
		if (!GodotObject.IsInstanceValid(this)) return;
		_takedownsAttributed = false;
		_recentDamageSources.Clear();
		CancelDeathSequence();
		UnitDeathFade.Revert(this);
		ResetAnimationToStand();
		UpdateLayerSorting();
	}

	
	// Deals secondary damage tagged DamageSource.Proc to prevent loops.
	
	public virtual float DealProcDamage(UnitBase target, float amount, DamageType type = DamageType.Physical, bool isCrit = false)
	{
		if (target == null || !GodotObject.IsInstanceValid(target)) return 0f;
		return target.TakeDamage(amount, type, this, isCrit, DamageSource.Proc);
	}

	
	// Replaces incoming damage without stacking on top of original hit.
	
	public virtual float ReplaceDamage(UnitBase target, float amount, DamageType type = DamageType.Physical, bool isCrit = false, float originalDamage = 0f)
	{
		if (target == null || !GodotObject.IsInstanceValid(target)) return 0f;

		// Revert original damage if already applied to prevent additive damage stacking
		if (originalDamage > 0f && target.Stats != null && !target.Stats.IsDead)
		{
			target.Stats.health_current = Mathf.Min(target.Stats.health_total, target.Stats.health_current + Mathf.RoundToInt(originalDamage));
			target.HealthBar3D?.UpdateBars();
		}

		return target.TakeDamage(amount, type, this, isCrit, DamageSource.Proc);
	}

	public virtual float ReplaceIncomingDamage(UnitBase target, float amount, DamageType type = DamageType.Physical, bool isCrit = false, float originalDamage = 0f) =>
		ReplaceDamage(target, amount, type, isCrit, originalDamage);

	public virtual void ReloadFromDatabase()
	{
		ApplyDatabaseStats(Stats.star_lv);
	}

	// Trigger Sleep / Cooldown Lockout System 
	private readonly Dictionary<string, double> _triggerSleepMap = new(StringComparer.OrdinalIgnoreCase);

	private static string CleanTriggerKey(string key)
	{
		if (string.IsNullOrEmpty(key)) return key;
		// Extract enclosing method name from compiler-generated lambda keys.
		if (key.StartsWith("<"))
		{
			int endIdx = key.IndexOf('>');
			if (endIdx > 1)
			{
				return key.Substring(1, endIdx - 1);
			}
		}
		return key;
	}

	
	// True if trigger key (default caller name) is on sleep cooldown.
	
	public bool IsTriggerSleeping([System.Runtime.CompilerServices.CallerMemberName] string key = "")
	{
		key = CleanTriggerKey(key);
		if (string.IsNullOrEmpty(key)) return false;
		return _triggerSleepMap.TryGetValue(key, out double wakeTime)
			&& MoeChess.Combat.Determinism.CombatTickScheduler.GetDeterministicTimeSeconds() < wakeTime;
	}

	
	// Puts trigger key (default caller name) on non-blocking cooldown.
	
	public void TriggerSleep(float seconds, [System.Runtime.CompilerServices.CallerMemberName] string key = "")
	{
		key = CleanTriggerKey(key);
		if (string.IsNullOrEmpty(key) || seconds <= 0f) return;
		_triggerSleepMap[key] = MoeChess.Combat.Determinism.CombatTickScheduler.GetDeterministicTimeSeconds() + seconds;
	}

	
	// Manually resets / clears a trigger sleep lockout early.
	
	public void ResetTriggerSleep([System.Runtime.CompilerServices.CallerMemberName] string key = "")
	{
		key = CleanTriggerKey(key);
		if (!string.IsNullOrEmpty(key)) _triggerSleepMap.Remove(key);
	}

	
	// Clears all active trigger sleep lockouts on this unit.
	
	public void ClearTriggerSleeps()
	{
		_triggerSleepMap.Clear();
	}

	public bool RemoveVfx(string id, bool immediate = false) => VFX.RemoveVfx(id, immediate);
	public bool HasVfx(string id) => VFX.HasVfx(id);

	
	// Launches a per-target missile volley using built-in or .tscn VFX.
	
	public void LaunchMissileVolley(TriggerContext ctx, MissileVolleyConfig config)
	{
		CombatVolley.Launch(this, ctx, config);
	}

	
	// Direct-argument overload for LaunchMissileVolley.
	
	public void LaunchMissileVolley(
		TriggerContext ctx,
		int missileCount,
		float damagePerMissile,
		string projectileVfx = "",
		string impactVfx = "",
		float speed = 20.0f,
		float arcHeight = 1.0f,
		float initialDelay = 0.3f,
		float interval = 0.15f,
		DamageType damageType = DamageType.Magical,
		Color projectileColor = default,
		Color impactColor = default,
		string startAttachment = "weapon",
		string targetAttachment = "chest",
		string impactAttachment = "chest",
		int layerOrder = 10,
		int impactLayerOrder = 10,
		VolleyTargetMode targetMode = VolleyTargetMode.SeparatePerTarget,
		Action<UnitBase, ProjectileEffect> onHit = null,
		Action<Node3D> configureScene = null,
		bool targetLocked = true,
		Vector3 projectileScale = default,
		Vector3 impactScale = default,
		string trailVfx = "",
		Vector3 trailVfxScale = default,
		Color trailVfxColor = default,
		StarTrailProfile trailVfxProfile = null,
		StarExplodeProfile impactVfxProfile = null,
		StarRayProfile starRayProfile = null,
		Color rayColor = default,
		float rayScale = 0f)
	{
		CombatVolley.Launch(this, ctx, new MissileVolleyConfig
		{
			MissileCount = missileCount,
			DamagePerMissile = damagePerMissile,
			ProjectileVfx = projectileVfx,
			ImpactVfx = impactVfx,
			Speed = speed,
			ArcHeight = arcHeight,
			InitialDelay = initialDelay,
			Interval = interval,
			DamageType = damageType,
			ProjectileColor = projectileColor,
			ImpactColor = impactColor,
			ProjectileScale = projectileScale == Vector3.Zero ? Vector3.One : projectileScale,
			ImpactScale = impactScale == Vector3.Zero ? Vector3.One : impactScale,
			TrailVfx = trailVfx,
			TrailVfxScale = trailVfxScale == Vector3.Zero ? Vector3.One : trailVfxScale,
			TrailVfxColor = trailVfxColor,
			TrailVfxProfile = trailVfxProfile,
			ImpactVfxProfile = impactVfxProfile,
			StarRayProfile = starRayProfile,
			RayColor = rayColor,
			RayScale = rayScale,
			StartAttachment = startAttachment,
			TargetAttachment = targetAttachment,
			ImpactAttachment = impactAttachment,
			LayerOrder = layerOrder,
			ImpactLayerOrder = impactLayerOrder,
			TargetMode = targetMode,
			OnHit = onHit,
			ConfigureScene = configureScene,
			TargetLocked = targetLocked
		});
	}

	
	// Runs an action for each living target in TriggerContext.
	
	public void ForEachAbilityTarget(TriggerContext ctx, Action<UnitBase> targetAction)
	{
		CombatVolley.ForEachTarget(this, ctx, targetAction);
	}

	
	// Returns distinct living targets from TriggerContext.
	
	public List<UnitBase> GetAbilityTargets(TriggerContext ctx)
	{
		return CombatVolley.ResolveTargets(this, ctx);
	}

	public Godot.Collections.Array<UnitBase> GetAbilityTargetsArray(TriggerContext ctx)
	{
		var list = GetAbilityTargets(ctx);
		var arr = new Godot.Collections.Array<UnitBase>();
		for (int i = 0; i < list.Count; i++) arr.Add(list[i]);
		return arr;
	}

	// WC3 Trigger Actions & Condition Helpers
	public bool HasStatus(string status) => Stats?.HasStatus(status) ?? false;

	public void AddTempStat(string statName, float amount, float duration)
	{
		if (string.IsNullOrEmpty(statName) || Stats == null) return;
		switch (statName.ToLowerInvariant().Replace("_", ""))
		{
			case "healthmax": case "maxhealth": case "hp": case "maxhp": case "health":
				AddTempStatModifier(d => {
					int delta = (int)Math.Round(d);
					Stats.health_max += delta;
					if (delta > 0) Stats.health_current += delta;
					else Stats.health_current = Math.Min(Stats.health_total, Stats.health_current);
					HealthBar3D?.UpdateBars();
				}, amount, duration);
				break;
			case "manamax": case "maxmana": case "mp": case "maxmp": case "mana": case "manatotal":
				AddTempStatModifier(d => {
					int delta = (int)Math.Round(d);
					Stats.mana_max = Math.Max(0, Stats.mana_max + delta);
					Stats.mana_current = Math.Clamp(Stats.mana_current, 0, Stats.mana_total);
					HealthBar3D?.UpdateBars();
				}, amount, duration);
				break;
			case "manastarting": case "startingmana": case "startmana":
				AddTempStatModifier(d => {
					int delta = (int)Math.Round(d);
					Stats.mana_starting = Math.Max(0, Stats.mana_starting + delta);
				}, amount, duration);
				break;
			case "manacurrent": case "currentmana": case "currentmp":
				AddTempStatModifier(d => {
					int delta = (int)Math.Round(d);
					Stats.mana_current = Math.Clamp(Stats.mana_current + delta, 0, Stats.mana_total);
					HealthBar3D?.UpdateBars();
				}, amount, duration);
				break;
			case "atkdmg": case "attackdmg":
			case "attackdamage":
			case "ad":
				AddTempStatModifier(d => Stats.atk_dmg += (int)Math.Round(d), amount, duration);
				break;
			case "abilitypower":
			case "ap":
				AddTempStatModifier(d => Stats.ap += (int)Math.Round(d), amount, duration);
				break;
			case "armor":
				AddTempStatModifier(d => Stats.armor += (int)Math.Round(d), amount, duration);
				break;
			case "magicres": case "magicresist":
			case "mr":
				AddTempStatModifier(d => Stats.magicres += (int)Math.Round(d), amount, duration);
				break;
			case "atkspd": case "attackspeed":
			case "as":
				AddTempStatModifier(d => Stats.atk_spd += d, amount, duration);
				break;
			case "atkspdbonus": case "bonusattackspeed": case "bonusas":
				AddTempStatModifier(d => Stats.atk_spd_bonus += d, amount, duration);
				break;
			case "movespeed":
			case "ms":
				AddTempStatModifier(d => Stats.ms += d, amount, duration);
				break;
			case "critch": case "critchance": case "critrate":
				AddTempStatModifier(d => Stats.crit_ch += d, amount, duration);
				break;
			case "critdmg": case "critdamage":
				AddTempStatModifier(d => Stats.crit_dmg += d, amount, duration);
				break;
			case "casttime": case "castduration": case "channeltime":
				AddTempStatModifier(d => {
					if (Stats != null) Stats.cast_time = Mathf.Max(0.05f, Stats.cast_time + d);
					if (Ability != null) Ability.CastTime = Mathf.Max(0.05f, Ability.CastTime + d);
				}, amount, duration);
				break;
			default:
				if (Stats != null)
				{
					AddTempStatModifier(d => Stats.ModifyStat(statName, d), amount, duration);
				}
				else
				{
					GD.PrintErr($"[UnitBase] Unknown statName in AddTempStat: {statName}");
				}
				break;
		}
	}

	private sealed class ActiveShield
	{
		public float Remaining;
	}
	private readonly List<ActiveShield> _activeShields = new();

	private void AbsorbShieldDamage(float absorbedDamage)
	{
		float remaining = absorbedDamage;
		for (int i = 0; i < _activeShields.Count && remaining > 0f; i++)
		{
			float sub = Math.Min(_activeShields[i].Remaining, remaining);
			_activeShields[i].Remaining -= sub;
			remaining -= sub;
		}
	}

	public void AddShield(float amount, float duration = -1f)
	{
		if (Stats == null || Stats.IsDead || amount <= 0f) return;
		var shield = new ActiveShield { Remaining = amount };
		_activeShields.Add(shield);
		Stats.shield_current += amount;
		HealthBar3D?.UpdateBars();

		if (duration > 0f)
		{
			AddDelayedAction(duration, () => {
				if (_activeShields.Remove(shield))
				{
					if (Stats != null)
					{
						Stats.shield_current = Mathf.Max(0f, Stats.shield_current - shield.Remaining);
						HealthBar3D?.UpdateBars();
					}
				}
			});
		}
	}

	public void AddTempStatus(string statusName, float duration)
	{
		AddTempStatus(statusName, duration, this, 0);
	}

	public void AddTempStatus(string statusName, float duration, UnitBase target)
	{
		AddTempStatus(statusName, duration, target, 0);
	}

	public void AddTempStatus(string statusName, float duration, UnitBase target, int abilityId = 0)
	{
		var dest = target ?? this;
		if (dest == null || !GodotObject.IsInstanceValid(dest) || string.IsNullOrEmpty(statusName) || duration <= 0f) return;
		dest.AddAbilityBuff(statusName, duration, abilityId);
	}

	public void AddTempStatusToUnits(string statusName, float duration, IEnumerable<UnitBase> targets, int abilityId = 0)
	{
		if (targets == null) return;
		foreach (var u in targets)
		{
			AddTempStatus(statusName, duration, u, abilityId);
		}
	}

	public void RemoveTempStatus(string statusName, UnitBase target = null)
	{
		var dest = target ?? this;
		dest?.RemoveAbilityBuff(statusName);
	}

	public void Heal(int amount)
	{
		if (Stats == null || Stats.IsDead || amount <= 0) return;
		Stats.Heal(amount);
		HealthBar3D?.UpdateBars();
	}

	public void RestoreMana(int amount)
	{
		if (Stats == null || Stats.IsDead || amount <= 0) return;
		Stats.GainMana(amount);
		HealthBar3D?.UpdateBars();
	}

	
	// Schedules a non-blocking delayed action on this unit.
	
	public void AddDelayedAction(float delaySeconds, Action action)
	{
		if (action == null) return;
		if (delaySeconds <= 0f)
		{
			action();
			return;
		}
		if (MoeChess.Combat.Determinism.CombatTickScheduler.IsSimulationActive)
		{
			MoeChess.Combat.Determinism.CombatTickScheduler.ScheduleDelay(
				delaySeconds,
				action,
				owner: this,
				requireOwnerAlive: true);
			return;
		}
		var tree = GetTree();
		if (tree == null)
		{
			action();
			return;
		}
		tree.CreateTimer(delaySeconds).Timeout += () =>
		{
			if (GodotObject.IsInstanceValid(this) && !IsQueuedForDeletion() && Stats != null && !Stats.IsDead)
			{
				action();
			}
		};
	}

	public void AddDelayedCallable(float delaySeconds, Callable callable)
	{
		AddDelayedAction(delaySeconds, () => {
			if (callable.Target != null || callable.Delegate != null)
				callable.Call();
		});
	}

	public void AddBuff(string buffName, float duration, Action onExpire = null)
	{
		AddAbilityBuff(buffName, duration, 0);
		if (onExpire != null)
		{
			AddDelayedAction(duration, onExpire);
		}
	}

	public void RemoveBuff(string buffName) => RemoveAbilityBuff(buffName);

	public void AddTempBuff(string buffName, float duration)
	{
		AddTempBuff(buffName, duration, this, this, 0);
	}

	public void AddTempBuff(string buffName, float duration, UnitBase target)
	{
		AddTempBuff(buffName, duration, target, this, 0);
	}

	public void AddTempBuff(string buffName, float duration, UnitBase target, UnitBase source, int abilityId = 0)
	{
		var dest = target ?? this;
		if (dest == null || !GodotObject.IsInstanceValid(dest) || string.IsNullOrEmpty(buffName) || duration <= 0f) return;
		dest.AddAbilityBuff(buffName, duration, abilityId);
	}

	
	// Applies a timed buff across multiple target units.
	
	public void AddTempBuffToUnits(string buffName, float duration, IEnumerable<UnitBase> targets, UnitBase source = null, int abilityId = 0)
	{
		if (targets == null) return;
		foreach (var u in targets)
		{
			AddTempBuff(buffName, duration, u, source, abilityId);
		}
	}

	public void RemoveTempBuff(string buffName, UnitBase target = null)
	{
		var dest = target ?? this;
		dest?.RemoveAbilityBuff(buffName);
	}

	public static string ResolveReservedStatusName(string name)
	{
		if (string.IsNullOrEmpty(name)) return null;
		string key = name.ToLowerInvariant().Trim();
		return key switch
		{
			"reave" or "reaved" => "reaved",
			"stun" or "stunned" => "stunned",
			"stasis" => "stasis",
			"invulnerable" or "invulnerability" => "invulnerable",
			"chill" or "chilled" => "chilled",
			"silence" or "silenced" => "silenced",
			"disarm" or "disarmed" => "disarmed",
			_ => null
		};
	}

	public void AddAbilityBuff(string buffName, float duration, int abilityId = 0)
	{
		if (string.IsNullOrEmpty(buffName) || duration <= 0f) return;

		string statusName = ResolveReservedStatusName(buffName);
		if (statusName != null)
		{
			Stats?.AddStatus(statusName, duration, abilityId);
		}

		var existing = _activeBuffs.Find(b => string.Equals(b.Name, buffName, StringComparison.OrdinalIgnoreCase)
			|| (abilityId > 0 && b.AbilityId == abilityId));
		if (existing != null)
		{
			existing.Duration = Mathf.Max(existing.Duration, duration);
			existing.TotalDuration = Mathf.Max(existing.TotalDuration, duration);
			if (abilityId > 0) existing.AbilityId = abilityId;
			RefreshBuffProcessState();
			return;
		}
		_activeBuffs.Add(new AbilityBuff
		{
			Name = buffName,
			AbilityId = abilityId,
			Duration = duration,
			TotalDuration = duration
		});
		RefreshBuffProcessState();
	}

	public void RemoveAbilityBuff(string buffName)
	{
		if (string.IsNullOrEmpty(buffName)) return;
		string statusName = ResolveReservedStatusName(buffName);
		if (statusName != null)
		{
			Stats?.RemoveStatus(statusName);
		}
		_activeBuffs.RemoveAll(b => string.Equals(b.Name, buffName, StringComparison.OrdinalIgnoreCase));
	}

	public void RemoveAbilityBuff(int abilityId)
	{
		if (abilityId <= 0) return;
		for (int i = _activeBuffs.Count - 1; i >= 0; i--)
		{
			if (_activeBuffs[i].AbilityId == abilityId)
			{
				string statusName = ResolveReservedStatusName(_activeBuffs[i].Name);
				if (statusName != null) Stats?.RemoveStatus(statusName);
				_activeBuffs.RemoveAt(i);
			}
		}
	}

	public void ClearAbilityBuffs()
	{
		for (int i = 0; i < _activeBuffs.Count; i++)
		{
			string statusName = ResolveReservedStatusName(_activeBuffs[i].Name);
			if (statusName != null) Stats?.RemoveStatus(statusName);
		}
		_activeBuffs.Clear();
		ItemEffects?.RefreshBuffs();
	}

	
	// Checks if a specific buff or status effect is currently active on this unit.
	
	public bool HasBuff(string buffName)
	{
		if (string.IsNullOrEmpty(buffName)) return false;
		string statusName = ResolveReservedStatusName(buffName);
		if (statusName != null && HasStatus(statusName)) return true;
		if (HasStatus(buffName)) return true;
		return _activeBuffs.Exists(b => string.Equals(b.Name, buffName, StringComparison.OrdinalIgnoreCase));
	}

	
	// True if the ability is currently casting or has an active buff.
	
	public bool HasAbilityActive(int abilityId)
	{
		if (abilityId <= 0) return false;
		if (IsCasting && ((Ability != null && Ability.Id == abilityId) || (Stats != null && Stats.ability == abilityId))) return true;
		return _activeBuffs.Exists(b => b.AbilityId == abilityId);
	}

	public bool HasAbilityActive(string abilityName)
	{
		if (string.IsNullOrEmpty(abilityName)) return false;
		if (IsCasting && Ability != null && string.Equals(Ability.Name, abilityName, StringComparison.OrdinalIgnoreCase)) return true;
		return _activeBuffs.Exists(b => string.Equals(b.Name, abilityName, StringComparison.OrdinalIgnoreCase));
	}

	
	// True if this unit's primary ability is casting or buffed.
	
	public bool HasAbilityActive()
	{
		if (IsCasting) return true;
		int abiId = Ability?.Id ?? Stats?.ability ?? 0;
		if (abiId > 0 && HasAbilityActive(abiId)) return true;
		if (Ability != null && HasAbilityActive(Ability.Name)) return true;
		return false;
	}

	
	// True if this unit is currently channeling / casting an ability.
	
	public bool IsCasting => CombatAI != null && CombatAI.AIState == CombatAIState.Casting;

	private void OnEquipmentChanged()
	{
		if (CurrentState == UnitState.OnField) SynergyManager.OnUnitEquipmentChanged(this);
	}

	public bool HasAnySynergies
	{
		get
		{
			if (Stats.unit_origins != null)
			{
				foreach (var o in Stats.unit_origins)
				{
					if (SynergyTable.HasSynergy(o)) return true;
				}
			}
			if (Stats.unit_traits != null)
			{
				foreach (var t in Stats.unit_traits)
				{
					if (SynergyTable.HasSynergy(t)) return true;
				}
			}
			foreach (int id in Stats.items)
				if (!string.IsNullOrWhiteSpace(GameDatabase.GetItem(id)?.GrantsSynergy)) return true;
			return false;
		}
	}

	public int EffectivePlayerNumber => OwningPlayerNumber > 0 ? OwningPlayerNumber : (PlayerManager.Instance?.LocalPlayerId ?? 1);
	public bool HasSynergy(string name) => SynergyManager.HasSynergy(EffectivePlayerNumber, name);
	public int GetSynergyTier(string name) => SynergyManager.GetTier(EffectivePlayerNumber, name);
	public SynergyDefinition GetSynergyDefinition(string name) => SynergyTable.Get(name);
	public IReadOnlyList<string> GetActiveOrigins() => SynergyManager.GetActiveOrigins(EffectivePlayerNumber);
	public IReadOnlyList<string> GetActiveTraits() => SynergyManager.GetActiveTraits(EffectivePlayerNumber);

	// REUSABLE PERIODIC TICKER API (WC3 Interval Timer / Primordial Timer)
	private readonly List<Timer> _activePeriodicTimers = new();
	private readonly List<int> _activePeriodicHandles = new();

	public Timer AddPeriodicAction(float interval, Action action, bool stopOnDeath = true)
	{
		if (interval <= 0f || action == null) return null;
		if (MoeChess.Combat.Determinism.CombatTickScheduler.IsSimulationActive)
		{
			int handle = MoeChess.Combat.Determinism.CombatTickScheduler.SchedulePeriodic(
				interval,
				action,
				owner: this,
				requireOwnerAlive: stopOnDeath);
			if (handle > 0) _activePeriodicHandles.Add(handle);
			return null;
		}

		var timer = new Timer
		{
			WaitTime = interval,
			OneShot = false
		};
		AddChild(timer);
		_activePeriodicTimers.Add(timer);

		timer.Timeout += () =>
		{
			if (stopOnDeath && (Stats == null || Stats.IsDead || CurrentState != UnitState.OnField))
			{
				StopPeriodicTimer(timer);
				return;
			}
			action();
		};
		timer.Start();
		return timer;
	}

	public void StopPeriodicTimer(Timer timer)
	{
		if (timer == null) return;
		_activePeriodicTimers.Remove(timer);
		if (GodotObject.IsInstanceValid(timer))
		{
			timer.Stop();
			timer.QueueFree();
		}
	}

	public void ClearPeriodicTimers()
	{
		for (int i = 0; i < _activePeriodicHandles.Count; i++)
		{
			MoeChess.Combat.Determinism.CombatTickScheduler.Cancel(_activePeriodicHandles[i]);
		}
		_activePeriodicHandles.Clear();

		for (int i = _activePeriodicTimers.Count - 1; i >= 0; i--)
		{
			var t = _activePeriodicTimers[i];
			if (t != null && GodotObject.IsInstanceValid(t))
			{
				t.Stop();
				t.QueueFree();
			}
		}
		_activePeriodicTimers.Clear();
	}

	// VISUAL CHANGER API (WC3 SetUnitScale, SetUnitTimeScale, SetUnitVertexColor)
	private float _originalBaseModelScale = -1f;
	private StandardMaterial3D _tintOverlayMaterial;

	public void SetVisualScaleMultiplier(float multiplier, float duration = 0f)
	{
		if (_originalBaseModelScale < 0f) _originalBaseModelScale = ModelScale;
		ModelScale = _originalBaseModelScale * Mathf.Max(0.05f, multiplier);
		if (duration > 0f)
		{
			AddDelayedAction(duration, ResetVisualScale);
		}
	}

	public void ResetVisualScale()
	{
		if (_originalBaseModelScale > 0f)
		{
			ModelScale = _originalBaseModelScale;
			_originalBaseModelScale = -1f;
		}
	}

	public void SetAnimationSpeed(float speed, float duration = 0f)
	{
		if (AnimPlayer != null)
		{
			AnimPlayer.SpeedScale = Mathf.Max(0.01f, speed);
			if (duration > 0f)
			{
				AddDelayedAction(duration, ResetAnimationSpeed);
			}
		}
	}

	public void ResetAnimationSpeed()
	{
		if (AnimPlayer != null)
			AnimPlayer.SpeedScale = 1.0f;
	}

	public void SetUnitVertexColor(Color color, float duration = 0f)
	{
		if (_cachedMeshInstances.Count == 0 && VisualModel != null)
			CacheMeshInstances();

		if (_tintOverlayMaterial == null)
			_tintOverlayMaterial = new StandardMaterial3D
			{
				ShadingMode = BaseMaterial3D.ShadingModeEnum.Unshaded,
				BlendMode = BaseMaterial3D.BlendModeEnum.Mix,
				Transparency = BaseMaterial3D.TransparencyEnum.Alpha
			};

		_tintOverlayMaterial.AlbedoColor = new Color(color.R, color.G, color.B, 0.45f * color.A);

		for (int i = 0; i < _cachedMeshInstances.Count; i++)
		{
			var mesh = _cachedMeshInstances[i];
			if (mesh != null && GodotObject.IsInstanceValid(mesh))
			{
				mesh.MaterialOverlay = color.A > 0.001f ? _tintOverlayMaterial : null;
				mesh.Transparency = Mathf.Clamp(1.0f - color.A, 0f, 1f);
			}
		}

		if (duration > 0f)
		{
			AddDelayedAction(duration, ResetUnitVertexColor);
		}
	}

	public void ResetUnitVertexColor()
	{
		for (int i = 0; i < _cachedMeshInstances.Count; i++)
		{
			var mesh = _cachedMeshInstances[i];
			if (mesh != null && GodotObject.IsInstanceValid(mesh))
			{
				mesh.MaterialOverlay = null;
				mesh.Transparency = 0f;
			}
		}

		if (_isOutlineActive && _enableOutline)
		{
			ApplyOutlineMaterial(true);
		}
	}

	// UNIT DISPLACEMENT API (WC3 Polar Projection / Slide / Knockback / Toss)
	private Tween _displacementTween;

	public bool DisplaceToHex(Vector2I targetHex, float duration = 0.25f, float arcHeight = 0f, Action onComplete = null)
	{
		if (!HexMath.IsInBounds(targetHex)) return false;
		int bid = BoardId > 0 ? BoardId : OwningPlayerNumber;

		if (CombatAI != null)
		{
			CombatAI.ClearCachedPath();
		}

		if (HexBattleGrid.Instance != null)
		{
			HexBattleGrid.Instance.RemoveUnit(this, bid);
			HexBattleGrid.Instance.SetUnitAt(targetHex, this, bid);
		}

		Vector3 targetPos = HexBattleGrid.Instance != null ? HexBattleGrid.Instance.GridToWorld(targetHex, bid) : GlobalPosition;
		Vector3 startPos = GlobalPosition;

		// Commit logical hex/world position immediately for determinism.
		HexCoord = targetHex;
		GlobalPosition = targetPos;
		if (CombatAI != null)
		{
			CombatAI.CurrentGridCoord = targetHex;
		}

		if (_displacementTween != null && GodotObject.IsInstanceValid(_displacementTween))
		{
			_displacementTween.Kill();
		}

		bool inSim = MoeChess.Combat.Determinism.CombatTickScheduler.IsSimulationActive;
		if (inSim && onComplete != null)
		{
			MoeChess.Combat.Determinism.CombatTickScheduler.ScheduleDelay(
				duration,
				onComplete,
				owner: this,
				requireOwnerAlive: false,
				requireOwnerValid: true);
		}

		// Tween VisualRoot only on viewed units; skip on culled boards.
		if (CurrentPovTier != PovVisibilityTier.Culled && VisualRoot != null && GodotObject.IsInstanceValid(VisualRoot) && duration > 0.01f)
		{
			Vector3 worldDelta = startPos - targetPos;
			Vector3 restOffsetWorld = GlobalBasis * _visualRootRestPosition;
			VisualRoot.GlobalPosition = startPos + restOffsetWorld;
			_displacementTween = CreateTween();
			_displacementTween.TweenMethod(Callable.From<float>(t =>
			{
				if (!GodotObject.IsInstanceValid(this) || VisualRoot == null || !GodotObject.IsInstanceValid(VisualRoot)) return;
				Vector3 cur = targetPos + worldDelta * (1.0f - t) + (GlobalBasis * _visualRootRestPosition);
				if (arcHeight > 0.01f)
				{
					cur.Y += 4.0f * arcHeight * t * (1.0f - t);
				}
				VisualRoot.GlobalPosition = cur;
			}), 0f, 1f, duration).SetEase(Tween.EaseType.Out).SetTrans(Tween.TransitionType.Quad);

			_displacementTween.TweenCallback(Callable.From(() =>
			{
				if (!GodotObject.IsInstanceValid(this)) return;
				ResetVisualRootOffset();
				if (!inSim) onComplete?.Invoke();
			}));
		}
		else
		{
			ResetVisualRootOffset();
			if (!inSim) onComplete?.Invoke();
		}

		return true;
	}

	// SPATIAL UNIT QUERIES (WC3 GroupEnumUnitsInRange & Geometry Filters)
	public List<UnitBase> GetUnitsInHexRange(int hexRange, Predicate<UnitBase> filter = null, bool includeSelf = false)
	{
		var result = new List<UnitBase>();
		if (HexCoord.X < 0) return result;
		var allUnits = GetUnitsForBoard(BoardId);
		for (int i = 0; i < allUnits.Count; i++)
		{
			var u = allUnits[i];
			if (u == null || !GodotObject.IsInstanceValid(u) || u.IsQueuedForDeletion()) continue;
			if (!includeSelf && u == this) continue;
			if (u.Stats == null || u.Stats.IsDead || u.CurrentState != UnitState.OnField) continue;
			if (u.HexCoord.X < 0) continue;

			if (HexBattleGrid.HexDistance(HexCoord, u.HexCoord) <= hexRange)
			{
				if (filter == null || filter(u))
				{
					result.Add(u);
				}
			}
		}
		return result;
	}

	public List<UnitBase> GetUnitsInRadius(float radius, Predicate<UnitBase> filter = null, bool includeSelf = false)
	{
		var result = new List<UnitBase>();
		var allUnits = GetUnitsForBoard(BoardId);
		float rSq = radius * radius;
		for (int i = 0; i < allUnits.Count; i++)
		{
			var u = allUnits[i];
			if (u == null || !GodotObject.IsInstanceValid(u) || u.IsQueuedForDeletion()) continue;
			if (!includeSelf && u == this) continue;
			if (u.Stats == null || u.Stats.IsDead || u.CurrentState != UnitState.OnField) continue;

			if (GlobalPosition.DistanceSquaredTo(u.GlobalPosition) <= rSq)
			{
				if (filter == null || filter(u))
				{
					result.Add(u);
				}
			}
		}
		return result;
	}

	public List<UnitBase> GetUnitsInCone(float range, float angleDegrees, Predicate<UnitBase> filter = null, Vector3? forwardDir = null)
	{
		var result = new List<UnitBase>();
		Vector3 forward = forwardDir ?? -GlobalTransform.Basis.Z;
		forward.Y = 0f;
		if (forward.LengthSquared() < 0.001f) forward = Vector3.Forward;
		forward = forward.Normalized();

		float halfAngleRad = Mathf.DegToRad(angleDegrees * 0.5f);
		float cosThreshold = Mathf.Cos(halfAngleRad);
		float rSq = range * range;

		var allUnits = GetUnitsForBoard(BoardId);
		for (int i = 0; i < allUnits.Count; i++)
		{
			var u = allUnits[i];
			if (u == null || !GodotObject.IsInstanceValid(u) || u.IsQueuedForDeletion() || u == this) continue;
			if (u.Stats == null || u.Stats.IsDead || u.CurrentState != UnitState.OnField) continue;

			Vector3 toTarget = u.GlobalPosition - GlobalPosition;
			toTarget.Y = 0f;
			if (toTarget.LengthSquared() > rSq) continue;

			if (toTarget.LengthSquared() > 0.001f)
			{
				float dot = forward.Dot(toTarget.Normalized());
				if (dot < cosThreshold) continue;
			}

			if (filter == null || filter(u))
			{
				result.Add(u);
			}
		}
		return result;
	}

	public List<UnitBase> GetUnitsInLine(Vector3 targetPoint, float width, Predicate<UnitBase> filter = null)
	{
		var result = new List<UnitBase>();
		Vector3 start = GlobalPosition;
		Vector3 end = targetPoint;
		start.Y = 0f;
		end.Y = 0f;
		Vector3 line = end - start;
		float lineLenSq = line.LengthSquared();
		if (lineLenSq < 0.001f) return result;

		float halfWidth = width * 0.5f;
		var allUnits = GetUnitsForBoard(BoardId);
		for (int i = 0; i < allUnits.Count; i++)
		{
			var u = allUnits[i];
			if (u == null || !GodotObject.IsInstanceValid(u) || u.IsQueuedForDeletion() || u == this) continue;
			if (u.Stats == null || u.Stats.IsDead || u.CurrentState != UnitState.OnField) continue;

			Vector3 pt = u.GlobalPosition;
			pt.Y = 0f;
			float t = Mathf.Clamp((pt - start).Dot(line) / lineLenSq, 0f, 1f);
			Vector3 proj = start + line * t;
			if (pt.DistanceTo(proj) <= halfWidth)
			{
				if (filter == null || filter(u))
				{
					result.Add(u);
				}
			}
		}
		return result;
	}

	// Trigger Event Hooks
	public virtual void OnBeforeDamageTaken(TriggerContext ctx) {}
	public virtual void OnBeforeDamageTaken(TriggerContext ctx, DamageType damageType) => OnBeforeDamageTaken(ctx);
	public virtual void OnFatalDamage(TriggerContext ctx) {}
	public virtual void OnAbilityCast(TriggerContext ctx) {}
	public virtual void OnAbilityCastFinished(TriggerContext ctx) {}
	public virtual void OnBeforeDamageDealt(TriggerContext ctx) {}
	public virtual void OnBeforeDamageDealt(TriggerContext ctx, DamageType damageType) => OnBeforeDamageDealt(ctx);
	public virtual void OnDamageDealt(TriggerContext ctx) {}
	public virtual void OnDamageDealt(TriggerContext ctx, DamageType damageType) => OnDamageDealt(ctx);
	public virtual void OnDamageTaken(TriggerContext ctx) {}
	public virtual void OnDamageTaken(TriggerContext ctx, DamageType damageType) => OnDamageTaken(ctx);
	private void AttributeTakedowns(UnitBase killer)
	{
		double now = MoeChess.Combat.Determinism.CombatTickScheduler.GetDeterministicTimeSeconds();
		if (killer != null && GodotObject.IsInstanceValid(killer))
		{
			killer.Kills++;
			killer.OnTakedown(this, true);
			CombatEvents.EmitTakedown(killer, this, true);
		}

		foreach (var (damager, lastHitTime) in _recentDamageSources)
		{
			if (!GodotObject.IsInstanceValid(damager) || ReferenceEquals(damager, killer) ||
				now - lastHitTime > 7.0 || damager.IsEnemyUnit == IsEnemyUnit)
				continue;

			damager.Assists++;
			damager.OnTakedown(this, false);
			CombatEvents.EmitTakedown(damager, this, false);
		}
		_recentDamageSources.Clear();
	}

	public void ResetTakedownRecords()
	{
		Kills = 0;
		Assists = 0;
		_takedownsAttributed = false;
		_recentDamageSources.Clear();
	}

	public virtual void OnTakedown(UnitBase victim, bool isKill) {}

	public virtual void OnDeath(TriggerContext ctx) {}
	public virtual void OnCombatStart(TriggerContext ctx)
	{
		ClearTriggerSleeps();
		int bId = BoardId > 0 ? BoardId : OwningPlayerNumber;
		UpdateStrongestUnitsForPlayer(bId, OwningPlayerNumber, UnitName);
	}

	public virtual void OnCombatEnd(TriggerContext ctx)
	{
		ClearTriggerSleeps();
		ClearPeriodicTimers();
		ResetVisualScale();
		ResetAnimationSpeed();
		ResetUnitVertexColor();
		int bId = BoardId > 0 ? BoardId : OwningPlayerNumber;
		UpdateStrongestUnitsForPlayer(bId, OwningPlayerNumber, UnitName);
	}
	public virtual void OnCombatEnd() => OnCombatEnd(new TriggerContext(this));
	public TriggerContext CreateTriggerContext(UnitBase target = null) => new TriggerContext(this, target ?? this, this);

	// Unit Inspection API
	public virtual Godot.Collections.Dictionary GetInspectionDetails()
	{
		var dict = new Godot.Collections.Dictionary();
		dict["name"] = UnitName;
		dict["owner"] = GetOwnerDescription();
		dict["owner_number"] = OwningPlayerNumber;
		dict["owning_player_number"] = OwningPlayerNumber;
		dict["star_lv"] = Stats.star_lv;
		dict["cost"] = Cost;
		dict["role"] = Stats.unit_role;
		dict["origins"] = new Godot.Collections.Array<string>(Stats.unit_origins);
		dict["traits"] = new Godot.Collections.Array<string>(Stats.unit_traits);
		dict["health_current"] = Stats.health_current;
		dict["health_total"] = Stats.health_total;
		dict["health_bonus"] = Stats.health_gained_bonus;
		dict["mana_current"] = Stats.mana_current;
		dict["mana_total"] = Stats.mana_total;
		dict["mana_starting"] = Stats.mana_starting;
		dict["atk_dmg"] = Stats.atk_dmg;
		dict["ap"] = Stats.ap;
		dict["armor"] = Stats.armor;
		dict["magicres"] = Stats.magicres;
		dict["atk_spd"] = Stats.atk_spd;
		dict["effective_as"] = Stats.GetEffectiveAttackSpeed();
		dict["crit_ch"] = Stats.crit_ch;
		dict["crit_dmg"] = Stats.crit_dmg;
		dict["range"] = Stats.range;
		dict["ms"] = Stats.ms;
		dict["cast_time"] = Stats.cast_time;
		dict["can_ability_crit"] = Stats.can_ability_crit;
		dict["dmg_multiplier"] = Stats.dmg_multiplier;
		dict["ability_id"] = Stats.ability;
		dict["ability_name"] = Ability?.Name ?? "";
		dict["ability_desc"] = Ability?.Description ?? "";
		dict["ability_icon"] = Ability?.Icon ?? "";
		dict["items"] = new Godot.Collections.Array<int>(Stats.items);
		dict["status"] = new Godot.Collections.Array<string>(Stats.status);
		var buffsArr = new Godot.Collections.Array<string>();
		for (int i = 0; i < _activeBuffs.Count; i++)
			buffsArr.Add(_activeBuffs[i].Name);
		dict["buffs"] = buffsArr;
		return dict;
	}

	public virtual string GetFormattedStatsSummary()
	{
		string ownerStr = GetOwnerDescription();
		string originStr = Stats.unit_origins.Length > 0 ? string.Join(", ", Stats.unit_origins) : "None";
		string traitStr = Stats.unit_traits.Length > 0 ? string.Join(", ", Stats.unit_traits) : "None";
		var activeStatuses = Stats?.ActiveStatuses;
		string statusBulletStr = activeStatuses != null && activeStatuses.Count > 0
			? string.Join("\n", System.Linq.Enumerable.Select(activeStatuses, s => float.IsPositiveInfinity(s.Duration) ? $"- {s.Name}" : $"- {s.Name} ({Mathf.Max(0f, s.Duration):F2})"))
			: "- None";
		string buffBulletStr = _activeBuffs.Count > 0
			? string.Join("\n", System.Linq.Enumerable.Select(_activeBuffs, b => float.IsPositiveInfinity(b.Duration) ? $"- {b.Name}" : $"- {b.Name} ({Mathf.Max(0f, b.Duration):F2})"))
			: "- None";
		var abi = Ability ?? GameDatabase.GetAbility(Stats.ability);
		string abiStr = abi != null ? $"{abi.Name} - {abi.Description}" : $"Ability ID {Stats.ability}";

		return $"========================================\n" +
			   $"[UNIT INSPECTION] {UnitName} (★{Stats.star_lv} | Cost: {Cost})\n" +
			   $"----------------------------------------\n" +
			   $"Owning Player : {ownerStr}\n" +
			   $"Role          : {Stats.unit_role}\n" +
			   $"Origin(s)     : [{originStr}]\n" +
			   $"Trait(s)      : [{traitStr}]\n" +
			   $"Health        : {Stats.health_current} / {Stats.health_total} (Bonus: +{Stats.health_gained_bonus})\n" +
			   $"Mana          : {Stats.mana_current} / {Stats.mana_total} (Start: {Stats.mana_starting})\n" +
			   $"Attack Damage : {Stats.atk_dmg}\n" +
			   $"Ability Power : {Stats.ap}\n" +
			   $"Armor         : {Stats.armor} ({Mathf.RoundToInt((1f - UnitStats.GetArmorMultiplier(Stats.armor)) * 100f)}% Phys. Reduction)\n" +
			   $"Magic Resist  : {Stats.magicres} ({Mathf.RoundToInt((1f - UnitStats.GetMagicResMultiplier(Stats.magicres)) * 100f)}% Magic Reduction)\n" +
			   $"Attack Speed  : {Stats.atk_spd:F2} (Period: {Stats.GetAttackPeriod():F2}s | Windup: {Stats.GetAttackWindupTime():F2}s | Downtime: {Stats.GetAttackDowntime():F2}s)\n" +
			   $"Critical      : {Stats.crit_ch * 100:F0}% Chance | x{Stats.crit_dmg:F2} Damage\n" +
			   $"Attack Range  : {Stats.range} Hex(es)\n" +
			   $"Move Speed    : {Stats.ms:F1}\n" +
			   $"Ability       : {abiStr}\n\n" +
			   $"Status:\n{statusBulletStr}\n\n" +
			   $"Buffs:\n{buffBulletStr}\n" +
			   $"========================================";
	}

	public virtual void Inspect()
	{
		GD.Print(GetFormattedStatsSummary());
		EmitSignal(SignalName.UnitInspected, this);
	}

	public virtual void PlayAnimation(string animName, bool loop = true, float customSpeed = 1.0f)
	{
		PlayAnimation(animName, loop, customSpeed, false, DefaultBlendTime);
	}

	public virtual void PlayAnimation(string animName, bool loop, float customSpeed, bool forceRestart)
	{
		PlayAnimation(animName, loop, customSpeed, forceRestart, DefaultBlendTime);
	}

	public virtual void PlayAnimation(string animName, bool loop, float customSpeed, bool forceRestart, double customBlend)
	{
		if (AnimPlayer != null && AnimPlayer.HasAnimation(animName))
		{
			var anim = AnimPlayer.GetAnimation(animName);
			var loopMode = loop ? Animation.LoopModeEnum.Linear : Animation.LoopModeEnum.None;
			if (anim.LoopMode != loopMode) anim.LoopMode = loopMode;
			if (!forceRestart && AnimPlayer.CurrentAnimation == animName && AnimPlayer.IsPlaying())
			{
				return;
			}
			AnimPlayer.SpeedScale = 1.0f;
			double blend = customBlend >= 0.0 ? customBlend : DefaultBlendTime;
			AnimPlayer.Play(animName, customBlend: blend, customSpeed: customSpeed);
		}
	}

	private readonly Dictionary<string, float> _cachedAnimLengths = new();
	public virtual float GetAnimationLength(string animName)
	{
		if (string.IsNullOrEmpty(animName) || AnimPlayer == null) return 1.0f;
		if (_cachedAnimLengths.TryGetValue(animName, out float len)) return len;
		if (AnimPlayer.HasAnimation(animName))
		{
			len = (float)AnimPlayer.GetAnimation(animName).Length;
			_cachedAnimLengths[animName] = len;
			return len;
		}
		return 1.0f;
	}
}
