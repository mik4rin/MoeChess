using System;
using Godot;

public partial class BeamEffect3D : SpecialEffect
{
	[Export] public string SourceAttachment { get; set; } = "weapon";
	[Export] public Vector3 SourceOffset { get; set; } = Vector3.Zero;

	[Export] public string TargetAttachment { get; set; } = "chest";
	[Export] public Vector3 BeamScale3D { get; set; } = Vector3.One;
	[Export] public float BeamScale { get => BeamScale3D.Y; set => BeamScale3D = new Vector3(1.0f, value, value); }
	[Export] public string Variant { get; set; } = "blue"; // "blue" or "violet"
	public bool IsHeadlessProxy { get; set; } = false;
	protected override bool HandlesOwnHitDetection => true;
	protected override bool UsesFixedSimulationClock => true;

	public override VfxWorldBox GetWorldHitbox()
	{
		Vector3 delta = TargetPos - SourcePos;
		float len = delta.Length();
		Vector3 mid = (SourcePos + TargetPos) * 0.5f;
		Vector3 fwd = len > 0.001f ? delta / len : Vector3.Forward;
		Vector3 up = Mathf.Abs(fwd.Dot(Vector3.Up)) > 0.99f ? Vector3.Forward : Vector3.Up;
		Basis basis = Basis.LookingAt(fwd, up);
		VfxHitbox eff = GetEffectiveHitbox();
		float radius = Mathf.Max(eff.HalfWidth, eff.HalfHeight);
		return new VfxWorldBox
		{
			Center = mid,
			AxisX = basis.X.Normalized(),
			AxisY = basis.Y.Normalized(),
			AxisZ = basis.Z.Normalized(),
			HalfExtents = new Vector3(radius, radius, Mathf.Max(0.25f, len * 0.5f))
		};
	}

	private static QuadMesh _headless2DBeamMesh;
	private static StandardMaterial3D _headless2DBeamMat;
	private MeshInstance3D _headlessQuad;
	[Export]
	public override float ProjectileSpeed
	{
		get => _projectileSpeed > 0.001f ? _projectileSpeed : BeamSpeed;
		set
		{
			_projectileSpeed = value;
			_beamSpeed = value;
		}
	}

	[Export]
	public float BeamSpeed
	{
		get => _beamSpeed;
		set
		{
			_beamSpeed = value;
			_projectileSpeed = value;
		}
	}
	private float _beamSpeed = 35.0f; // Fast projectile speed in meters/second

	protected virtual void InvokeHitTarget(Node3D target) => EmitHitEvents(target);
	private bool _hasHitTarget = false;

	public override void SnapToAttachment()
	{
		if (!IsInsideTree()) return;
		if (SourceNode != null && GodotObject.IsInstanceValid(SourceNode) && !SourceNode.IsQueuedForDeletion())
		{
			string att = SourceAttachment;
			bool useAttachment = !string.IsNullOrEmpty(att) && att != "origin" && att != "ground" && att != "root";
			SourcePos = useAttachment && SourceNode is UnitBase u
				? u.GetAttachmentWorldPosition(att) + SourceOffset
				: (SourceNode.IsInsideTree() ? SourceNode.GlobalPosition : SourceNode.Position) + SourceOffset;
			GlobalPosition = SourcePos;
		}
		if (TargetNode != null && GodotObject.IsInstanceValid(TargetNode) && !TargetNode.IsQueuedForDeletion())
		{
			string att = TargetAttachment;
			bool useAttachment = !string.IsNullOrEmpty(att) && att != "origin" && att != "ground" && att != "root";
			TargetPos = useAttachment && TargetNode is UnitBase u
				? u.GetAttachmentWorldPosition(att) + Offset
				: (TargetNode.IsInsideTree() ? TargetNode.GlobalPosition : TargetNode.Position) + Offset;
		}
	}

	private MeshInstance3D _beamInstance;
	private ArrayMesh _beamMesh;
	private ShaderMaterial _shaderMaterial;

	private const int RadialSegments = 16;
	private const int Rings = 6;
	private static readonly int TotalVerts = Rings * (RadialSegments + 1);

	private static readonly float[] StaticRingR = new float[Rings]
	{
		0.0f,
		0.866f,
		1.0f,
		1.0f,
		0.866f,
		0.0f
	};

	private static readonly float[] StaticRingU = new float[Rings]
	{
		0.0f,
		0.10f,
		0.22f,
		0.78f,
		0.90f,
		1.0f
	};

	private static Vector3[] _staticNormals;
	private static Vector2[] _staticUvs;
	private static int[] _staticIndices;
	private static Material _cachedBeamMat;

	private static ArrayMesh _capsuleMesh;

	public override string GetPoolKey() => IsHeadlessProxy ? "headless_2d" : Variant;

	public override void ResetForReuse()
	{
		base.ResetForReuse();
		IsHeadlessProxy = false;
		Visible = false;
		_hasHitTarget = false;
		_isHoldScheduled = false;
		CancelPendingFinish();
		SourceOffset = Vector3.Zero;
		TransitionType = "fade";
		TransitionDuration = 0.25f;
		if (_shaderMaterial != null)
		{
			_shaderMaterial.SetShaderParameter("alpha_mult", 1.0f);
			_shaderMaterial.SetShaderParameter("color_tint", Colors.White);
		}
		if (_beamInstance != null && GodotObject.IsInstanceValid(_beamInstance))
		{
			_beamInstance.Visible = false;
		}
		if (_headlessQuad != null && GodotObject.IsInstanceValid(_headlessQuad))
		{
			_headlessQuad.Visible = false;
		}
	}

	public override void ApplyColor(Color color)
	{
		if (_shaderMaterial != null)
			_shaderMaterial.SetShaderParameter("color_tint", color);
	}

	public override void _Ready()
	{
		Visible = false;
		base._Ready();
		Duration = Duration > 0.05f ? Duration : 0.6f;

		if (PovRenderOptimizer.IsBoardViewed(ResolveBoardId()))
		{
			EnsureVisualsBuilt();
		}
	}

	protected override void EnsureVisualsBuilt()
	{
		if (this is SceneBeamEffect) return;
		EnsureStaticGeometry();
		if (_beamMesh == null || _beamInstance == null || !GodotObject.IsInstanceValid(_beamInstance))
		{
			CreateBeamMeshInstance();
		}
		UpdateBeamTransform();
	}

	private void EnsureHeadless2DVisual()
	{
		if (_headlessQuad != null && GodotObject.IsInstanceValid(_headlessQuad))
		{
			_headlessQuad.Visible = false;
			return;
		}

		_headless2DBeamMesh ??= new QuadMesh { Size = new Vector2(0.18f, 1.0f) };
		_headless2DBeamMat ??= new StandardMaterial3D
		{
			ShadingMode = BaseMaterial3D.ShadingModeEnum.Unshaded,
			CullMode = BaseMaterial3D.CullModeEnum.Disabled,
			AlbedoColor = new Color(0.65f, 0.85f, 1.0f, 1.0f)
		};

		_headlessQuad = new MeshInstance3D
		{
			Mesh = _headless2DBeamMesh,
			MaterialOverride = _headless2DBeamMat,
			CastShadow = GeometryInstance3D.ShadowCastingSetting.Off,
			RotationDegrees = new Vector3(-90f, 0f, 0f),
			Visible = false
		};
		AddChild(_headlessQuad);
	}

	public override void _EnterTree()
	{
		base._EnterTree();
		VfxSimulationManager.RegisterBeam(this);
	}

	public override void _ExitTree()
	{
		VfxSimulationManager.UnregisterBeam(this);
		base._ExitTree();
	}

	// Advances beam hit and lifetime at 30 Hz for deterministic sync.
	public virtual void AdvanceBeamSimulation(float dt)
	{
		if (_isEnding || IsFinished) return;
		_elapsed += dt;

		Vector3 logicalSrc = SourceNode is UnitBase sU && GodotObject.IsInstanceValid(sU) && !sU.IsQueuedForDeletion() && !sU.IsDead
			? LogicalAttachment(sU, SourceAttachment) + SourceOffset
			: SourcePos;
		Vector3 logicalTgt = TargetNode is UnitBase tU && GodotObject.IsInstanceValid(tU) && !tU.IsQueuedForDeletion() && !tU.IsDead
			? LogicalAttachment(tU, TargetAttachment) + Offset
			: TargetPos;

		float dist = Mathf.Max(0.5f, (logicalTgt - logicalSrc).Length());
		float speed = ProjectileSpeed > 0.001f ? ProjectileSpeed : (BeamSpeed > 0.001f ? BeamSpeed : 35.0f);
		float travelTime = Mathf.Max(0.001f, dist / speed);
		ResolveTailStart(travelTime, updateDuration: true);

		if (!_hasHitTarget && _elapsed >= travelTime)
		{
			_hasHitTarget = true;
			InvokeHitTarget(TargetNode);
		}

		if (!NoDuration && Duration > 0f && _elapsed >= Duration && !_isEnding)
		{
			EndEffect(immediate: false);
		}
	}

	protected override void OnPovTierApplied(PovVisibilityTier tier)
	{
		if (VfxSimulationManager.IsSimulationActive && !_isEnding && !IsPooled)
		{
			SetProcess(tier != PovVisibilityTier.Culled);
		}
	}

	public override void _Process(double delta)
	{
		if (HasPendingFinish)
		{
			if (!VfxSimulationManager.IsSimulationActive) AdvancePendingFinish((float)delta);
			if (!_isEnding && CurrentPovTier != PovVisibilityTier.Culled)
			{
				UpdateEffect((float)delta);
				if (!_isNoneTransition) ApplyTransition(CalculateTransitionFactor());
			}
			return;
		}
		if (VfxSimulationManager.IsSimulationActive)
		{
			if (CurrentPovTier == PovVisibilityTier.Culled)
			{
				SetProcess(false);
				return;
			}
			float dt = (float)delta;
			UpdateEffect(dt);
			if (!_isNoneTransition)
			{
				ApplyTransition(CalculateTransitionFactor());
			}
			return;
		}
		base._Process(delta);
	}

	protected override void UpdateEffect(float dt)
	{
		UpdateBeamTransform();
	}

	public override void Retarget(Node3D newTarget, Node3D newFaceTarget = null)
	{
		base.Retarget(newTarget, newFaceTarget);
		UpdateBeamTransform();
	}

	private static void EnsureStaticGeometry()
	{
		if (_staticIndices != null) return;

		int numQuads = (Rings - 1) * RadialSegments;
		_staticIndices = new int[numQuads * 6];
		int idx = 0;

		for (int r = 0; r < Rings - 1; r++)
		{
			for (int s = 0; s < RadialSegments; s++)
			{
				int i00 = r * (RadialSegments + 1) + s;
				int i01 = r * (RadialSegments + 1) + (s + 1);
				int i10 = (r + 1) * (RadialSegments + 1) + s;
				int i11 = (r + 1) * (RadialSegments + 1) + (s + 1);

				// Counter-clockwise outward winding
				_staticIndices[idx++] = i00;
				_staticIndices[idx++] = i10;
				_staticIndices[idx++] = i01;

				_staticIndices[idx++] = i01;
				_staticIndices[idx++] = i10;
				_staticIndices[idx++] = i11;
			}
		}

		_staticNormals = new Vector3[TotalVerts];
		_staticUvs = new Vector2[TotalVerts];

		int vIdx = 0;
		for (int r = 0; r < Rings; r++)
		{
			float u = StaticRingU[r];
			for (int s = 0; s <= RadialSegments; s++)
			{
				float theta = (s == RadialSegments) ? 0f : (Mathf.Tau * s / RadialSegments);
				float cosT = Mathf.Cos(theta);
				float sinT = Mathf.Sin(theta);

				Vector3 n;
				if (r == 0) n = new Vector3(0, 0, 1);
				else if (r == Rings - 1) n = new Vector3(0, 0, -1);
				else if (r == 1) n = new Vector3(cosT * 0.866f, sinT * 0.866f, 0.5f).Normalized();
				else if (r == 4) n = new Vector3(cosT * 0.866f, sinT * 0.866f, -0.5f).Normalized();
				else n = new Vector3(cosT, sinT, 0f).Normalized();

				_staticNormals[vIdx] = n;
				_staticUvs[vIdx] = new Vector2(u, 0.5f);
				vIdx++;
			}
		}
	}

	private void CreateBeamMeshInstance()
	{
		Material baseMat = _cachedBeamMat;

		if (baseMat == null)
		{
			const string matPath = "res://assets/effects/beam/mat_beam.tres";

			if (ResourceLoader.Exists(matPath))
			{
				baseMat = GD.Load<Material>(matPath);
				_cachedBeamMat = baseMat;
			}
		}

		if (baseMat is ShaderMaterial sm)
		{
			_shaderMaterial = (ShaderMaterial)sm.Duplicate();
		}

		if (_capsuleMesh == null)
		{
			var vertices = new Vector3[TotalVerts];
			int index = 0;
			for (int ring = 0; ring < Rings; ring++)
				for (int segment = 0; segment <= RadialSegments; segment++)
				{
					float angle = segment == RadialSegments ? 0f : Mathf.Tau * segment / RadialSegments;
					vertices[index++] = new Vector3(Mathf.Cos(angle) * StaticRingR[ring], Mathf.Sin(angle) * StaticRingR[ring], -StaticRingU[ring]);
				}
			var arrays = new Godot.Collections.Array();
			arrays.Resize((int)Mesh.ArrayType.Max);
			arrays[(int)Mesh.ArrayType.Vertex] = vertices;
			arrays[(int)Mesh.ArrayType.Normal] = _staticNormals;
			arrays[(int)Mesh.ArrayType.TexUV] = _staticUvs;
			arrays[(int)Mesh.ArrayType.Index] = _staticIndices;
			_capsuleMesh = new ArrayMesh();
			_capsuleMesh.AddSurfaceFromArrays(Mesh.PrimitiveType.Triangles, arrays);
		}
		_beamMesh = _capsuleMesh;
		_shaderMaterial?.SetShaderParameter("procedural_capsule", true);
		_beamInstance = new MeshInstance3D
		{
			Mesh = _beamMesh,
			MaterialOverride = _shaderMaterial,
			CastShadow = GeometryInstance3D.ShadowCastingSetting.Off
		};
		AddChild(_beamInstance);
		if (_layerOrder != 0)
		{
			ApplyLayerOrder(_beamInstance, _layerOrder);
		}

	}

	private void UpdateBeamTransform()
	{
		// 1. Resolve World Positions
		if (SourceNode is UnitBase srcUnit && GodotObject.IsInstanceValid(srcUnit) && !srcUnit.IsQueuedForDeletion() && !srcUnit.IsDead)
		{
			SourcePos = srcUnit.GetAttachmentWorldPosition(SourceAttachment) + SourceOffset;
		}
		else if (SourceNode is not UnitBase && SourceNode != null && GodotObject.IsInstanceValid(SourceNode) && !SourceNode.IsQueuedForDeletion())
		{
			SourcePos = (SourceNode.IsInsideTree() ? SourceNode.GlobalPosition : SourceNode.Position) + SourceOffset;
		}

		if (TargetNode is UnitBase tgtUnit && GodotObject.IsInstanceValid(tgtUnit) && !tgtUnit.IsQueuedForDeletion() && !tgtUnit.IsDead)
		{
			TargetPos = tgtUnit.GetAttachmentWorldPosition(TargetAttachment) + Offset;
		}
		else if (TargetNode is not UnitBase && TargetNode != null && GodotObject.IsInstanceValid(TargetNode) && !TargetNode.IsQueuedForDeletion())
		{
			TargetPos = (TargetNode.IsInsideTree() ? TargetNode.GlobalPosition : TargetNode.Position) + Offset;
		}

		Vector3 delta = TargetPos - SourcePos;
		float totalDist = delta.Length();
		if (totalDist < 0.5f)
		{
			Vector3 fallbackDir = SourceNode != null && SourceNode.IsInsideTree()
				? -SourceNode.GlobalTransform.Basis.Z
				: Vector3.Forward;
			Vector3 dir = totalDist > 0.001f ? delta / totalDist : fallbackDir;
			if (dir.LengthSquared() < 0.001f) dir = Vector3.Forward;
			delta = dir * 0.5f;
			TargetPos = SourcePos + delta;
			totalDist = 0.5f;
		}

		// Position root at SourcePos and orient toward TargetPos (-Z forward)
		if (IsInsideTree())
		{
			GlobalPosition = SourcePos;
		}
		else
		{
			Position = SourcePos;
		}
		Vector3 beamDir = HasExplicitFacingDirection ? FacingDirection : delta;
		if (beamDir.LengthSquared() > 0.0001f)
		{
			ApplyFacingDirection(beamDir);
		}

		float speed = ProjectileSpeed > 0.001f ? ProjectileSpeed : (BeamSpeed > 0.001f ? BeamSpeed : 35.0f);
		float travelTime = Mathf.Max(0.001f, totalDist / speed);

		float headTravelTime = travelTime;
		float tailTravelTime = travelTime;

		float tailStartTime = ResolveTailStart(travelTime, updateDuration: !VfxSimulationManager.IsSimulationActive);

		float pHead = 0f;
		float pTail = 0f;
		float visElapsed = VisualElapsed;

		if (visElapsed < headTravelTime)
		{
			// Phase 1 (Opening): Head travels from source to target smoothly at monitor FPS
			pHead = Mathf.Clamp(visElapsed * speed, 0f, totalDist);
			pTail = 0f;
		}
		else if (visElapsed < tailStartTime)
		{
			// Phase 2 (Hold): Beam holds full connection
			pHead = totalDist;
			pTail = 0f;
			if (!VfxSimulationManager.IsSimulationActive && !_hasHitTarget)
			{
				_hasHitTarget = true;
				InvokeHitTarget(TargetNode);
			}
		}
		else if (visElapsed < tailStartTime + tailTravelTime)
		{
			// Phase 3 (Closing): Tail travels from source to target smoothly at monitor FPS
			pHead = totalDist;
			pTail = Mathf.Clamp((visElapsed - tailStartTime) * speed, 0f, totalDist);
			if (!VfxSimulationManager.IsSimulationActive && !_hasHitTarget)
			{
				_hasHitTarget = true;
				InvokeHitTarget(TargetNode);
			}
		}
		else
		{
			// Phase 4 (Finished): Tail reached target at projectile speed
			pHead = totalDist;
			pTail = totalDist;
			if (!VfxSimulationManager.IsSimulationActive)
			{
				if (!_hasHitTarget)
				{
					_hasHitTarget = true;
					InvokeHitTarget(TargetNode);
				}
				EndEffect();
			}
			return;
		}

		float currentLength = pHead - pTail;
		if (currentLength < 0.02f)
		{
			if (_beamInstance != null) _beamInstance.Visible = false;
			if (_headlessQuad != null) _headlessQuad.Visible = false;
			return;
		}

		if (CurrentPovTier == PovVisibilityTier.Culled)
		{
			return;
		}

		Visible = true;
		if (IsHeadlessProxy)
		{
			if (_headlessQuad != null && GodotObject.IsInstanceValid(_headlessQuad))
			{
				_headlessQuad.Visible = true;
				_headlessQuad.Position = new Vector3(0f, 0f, -(pTail + currentLength * 0.5f));
				_headlessQuad.Scale = new Vector3(Mathf.Max(0.25f, BeamScale3D.Y), currentLength, 1f);
			}
			return;
		}

		if (_beamInstance != null) _beamInstance.Visible = true;

		// Update the reusable capsule through per-effect shader parameters.
		UpdateCapsuleGeometry(pTail, pHead, currentLength);
	}

	private void UpdateCapsuleGeometry(float pTail, float pHead, float length)
	{
		if (_beamInstance == null || _shaderMaterial == null) return;
		float radiusX = 0.16f * Mathf.Max(0.05f, BeamScale3D.Y);
		float radiusY = 0.16f * Mathf.Max(0.05f, BeamScale3D.Z);
		// Radius can change independently of head/tail during an effect.
		_shaderMaterial.SetShaderParameter("beam_geometry", new Vector4(pTail, pHead, radiusX, radiusY));
		_beamInstance.CustomAabb = new Aabb(new Vector3(-radiusX, -radiusY, -pHead), new Vector3(radiusX * 2f, radiusY * 2f, length));
	}

	protected override void ApplyTransition(float factor)
	{
		// Keep beam scale; alpha transition only.
		if (_shaderMaterial != null)
		{
			_shaderMaterial.SetShaderParameter("alpha_mult", factor);
		}
	}

	private bool _isHoldScheduled = false;
	private float _finishDelay;
	private System.Action _delayedFinish;
	internal bool HasPendingFinish => _delayedFinish != null;

	protected void CancelPendingFinish()
	{
		_delayedFinish = null;
		_finishDelay = 0f;
	}

	protected void DelayFinish(float seconds, System.Action callback)
	{
		_finishDelay = seconds;
		_delayedFinish = callback;
		SetProcess(true);
		VfxSimulationManager.RegisterBeam(this);
	}

	internal bool AdvancePendingFinish(float dt)
	{
		if (_delayedFinish == null) return false;
		_finishDelay -= dt;
		if (_finishDelay <= 0f)
		{
			var callback = _delayedFinish;
			_delayedFinish = null;
			callback();
		}
		return true;
	}

	protected static Vector3 LogicalAttachment(UnitBase unit, string attachment) =>
		unit.GetAttachmentWorldPosition(attachment) + (unit.IsInsideTree() ? unit.GlobalPosition - unit.GetVisualWorldPosition() : Vector3.Zero);

	private float ResolveTailStart(float travelTime, bool updateDuration)
	{
		if (PreviewBoardId > 0 && NoDuration) return float.PositiveInfinity;
		if (Duration > travelTime * 2f) return Duration - travelTime;
		float tailStart = travelTime + Mathf.Max(0.05f, Duration > 0.05f ? Duration * 0.15f : 0.05f);
		if (updateDuration) Duration = tailStart + travelTime;
		return tailStart;
	}

	public override void EndEffect(bool immediate = false)
	{
		if (immediate) { CancelPendingFinish(); _isHoldScheduled = false; }
		if (_isEnding || _isHoldScheduled) return;
		VfxSimulationManager.UnregisterBeam(this);
		if (IsHeadlessProxy)
		{
			if (!immediate && !_hasHitTarget)
			{
				_hasHitTarget = true;
				InvokeHitTarget(TargetNode);
			}
			base.EndEffect(immediate: true);
			return;
		}
		if (!immediate && _elapsed < 0.22f && IsInsideTree())
		{
			_isHoldScheduled = true;
			float remaining = 0.22f - _elapsed;
			DelayFinish(remaining, () =>
			{
				_isHoldScheduled = false;
				if (GodotObject.IsInstanceValid(this) && !_isEnding) base.EndEffect(immediate: false);
			});
			return;
		}
		base.EndEffect(immediate);
	}
}
