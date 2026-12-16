using System;
using System.Collections.Generic;
using Godot;

// Oriented 3D world-space bounding box for an VFX model.
public readonly struct VfxWorldBox
{
	public Vector3 Center { get; init; }
	public Vector3 AxisX { get; init; }
	public Vector3 AxisY { get; init; }
	public Vector3 AxisZ { get; init; }
	public Vector3 HalfExtents { get; init; }

	public float MaxRadius => HalfExtents.Length();

	public Transform3D ToDebugTransform()
	{
		Basis basis = new Basis(
			AxisX * Mathf.Max(0.01f, HalfExtents.X),
			AxisY * Mathf.Max(0.01f, HalfExtents.Y),
			AxisZ * Mathf.Max(0.01f, HalfExtents.Z));
		return new Transform3D(basis, Center);
	}
}

// Analytic 3D hitbox measuring and caching local VFX scene AABBs.
public readonly struct VfxHitbox
{
	public const float DefaultProjectileRadius = 0.45f;
	public const float DefaultMinHalfWidth = 0.45f;
	public const float DefaultMinHalfHeight = 0.50f;
	public const float DefaultMinHalfLength = 0.35f;
	private const float AutoMeasureMaxHalfExtent = 6.0f;

	// Local-space box center offset relative to the VFX origin.
	public Vector3 LocalCenter { get; init; }

	// Local X half-extent (width / 2).
	public float HalfWidth { get; init; }

	// Local Y half-extent (height / 2).
	public float HalfHeight { get; init; }

	// Local Z half-extent (length / 2).
	public float HalfLength { get; init; }

	// Whether dimensions and local center scale with the VFX's effective XYZ scale.
	public bool ScaleWithVfx { get; init; }

	public bool IsValid => HalfWidth > 0.001f || HalfHeight > 0.001f || HalfLength > 0.001f;
	public Vector3 HalfExtents => new Vector3(HalfWidth, HalfHeight, HalfLength);
	public float MaxHorizontalRadius => Mathf.Max(HalfWidth, HalfLength);

	public static VfxHitbox Default => Sphere(DefaultProjectileRadius, scaleWithVfx: true);

	public static VfxHitbox Sphere(float radius, bool scaleWithVfx = true, Vector3 localCenter = default)
	{
		float r = Mathf.Max(0.05f, radius);
		return new VfxHitbox
		{
			LocalCenter = localCenter,
			HalfWidth = r,
			HalfHeight = r,
			HalfLength = r,
			ScaleWithVfx = scaleWithVfx
		};
	}

	public static VfxHitbox Box(float width, float height, float length = 0f, bool scaleWithVfx = true, Vector3 localCenter = default)
	{
		float hw = Mathf.Max(0.05f, width * 0.5f);
		float hh = Mathf.Max(0.05f, height * 0.5f);
		float hl = Mathf.Max(0.05f, (length > 0.001f ? length : width) * 0.5f);
		return new VfxHitbox
		{
			LocalCenter = localCenter,
			HalfWidth = hw,
			HalfHeight = hh,
			HalfLength = hl,
			ScaleWithVfx = scaleWithVfx
		};
	}

	public static VfxHitbox Width(float width, float height = 1.6f, float length = 0f, bool scaleWithVfx = true) =>
		Box(width, height, length > 0.001f ? length : width * 0.5f, scaleWithVfx);

	// Creates a hitbox whose width spans hexWidth board hexes.
	public static VfxHitbox Hexes(float hexWidth, float height = 1.8f, float hexLength = 0f, bool scaleWithVfx = true)
	{
		float w = Mathf.Max(0.1f, hexWidth) * VfxTargetPoint.HexWorldPitch;
		float l = hexLength > 0.001f ? hexLength * VfxTargetPoint.HexWorldPitch : Mathf.Min(w * 0.5f, VfxTargetPoint.HexWorldPitch * 0.5f);
		return Box(w, height, l, scaleWithVfx);
	}

	public static VfxHitbox FromAabb(Aabb aabb, bool fromCollisionShape = false, bool scaleWithVfx = true)
	{
		Vector3 half = aabb.Size * 0.5f;
		Vector3 center = aabb.Position + half;

		if (fromCollisionShape)
		{
			return new VfxHitbox
			{
				LocalCenter = center,
				HalfWidth = Mathf.Max(0.05f, half.X),
				HalfHeight = Mathf.Max(0.05f, half.Y),
				HalfLength = Mathf.Max(0.05f, half.Z),
				ScaleWithVfx = scaleWithVfx
			};
		}

		// Give thin/flat meshes minimum collision thickness on collapsed axes.
		float floorX = Mathf.Max(DefaultMinHalfWidth, Mathf.Min(half.Y, half.Z) * 0.45f);
		float floorY = Mathf.Max(DefaultMinHalfHeight, Mathf.Min(half.X, half.Z) * 0.45f);
		float floorZ = Mathf.Max(DefaultMinHalfLength, Mathf.Min(half.X, half.Y) * 0.45f);

		return new VfxHitbox
		{
			LocalCenter = center,
			HalfWidth = Mathf.Min(Mathf.Max(half.X, floorX), AutoMeasureMaxHalfExtent),
			HalfHeight = Mathf.Min(Mathf.Max(half.Y, floorY), AutoMeasureMaxHalfExtent),
			HalfLength = Mathf.Min(Mathf.Max(half.Z, floorZ), AutoMeasureMaxHalfExtent),
			ScaleWithVfx = scaleWithVfx
		};
	}

	// Returns this hitbox scaled by the VFX's 3D scale if enabled.
	public VfxHitbox Scaled(Vector3 scale)
	{
		if (!ScaleWithVfx) return this;
		float sx = Mathf.Max(0.05f, Mathf.Abs(scale.X));
		float sy = Mathf.Max(0.05f, Mathf.Abs(scale.Y));
		float sz = Mathf.Max(0.05f, Mathf.Abs(scale.Z));
		return new VfxHitbox
		{
			LocalCenter = new Vector3(LocalCenter.X * sx, LocalCenter.Y * sy, LocalCenter.Z * sz),
			HalfWidth = HalfWidth * sx,
			HalfHeight = HalfHeight * sy,
			HalfLength = HalfLength * sz,
			ScaleWithVfx = false
		};
	}

	public VfxHitbox WithMinRadius(float minRadius)
	{
		if (minRadius <= 0.001f) return this;
		return new VfxHitbox
		{
			LocalCenter = LocalCenter,
			HalfWidth = Mathf.Max(HalfWidth, minRadius),
			HalfHeight = Mathf.Max(HalfHeight, minRadius),
			HalfLength = Mathf.Max(HalfLength, minRadius),
			ScaleWithVfx = ScaleWithVfx
		};
	}

	// Builds the world-space OBB from position, orientation, and scale.
	public VfxWorldBox ToWorldBox(Vector3 worldPos, Basis orientation, Vector3 scale)
	{
		Vector3 ax = orientation.X;
		Vector3 ay = orientation.Y;
		Vector3 az = orientation.Z;

		ax = ax.LengthSquared() > 0.000001f ? ax.Normalized() : Vector3.Right;
		ay = ay.LengthSquared() > 0.000001f ? ay.Normalized() : Vector3.Up;
		az = az.LengthSquared() > 0.000001f ? az.Normalized() : Vector3.Back;

		VfxHitbox eff = Scaled(scale);
		Vector3 worldCenter = worldPos
			+ ax * eff.LocalCenter.X
			+ ay * eff.LocalCenter.Y
			+ az * eff.LocalCenter.Z;

		return new VfxWorldBox
		{
			Center = worldCenter,
			AxisX = ax,
			AxisY = ay,
			AxisZ = az,
			HalfExtents = eff.HalfExtents
		};
	}

	// CACHED PER-SCENE AUTO-MEASUREMENT

	private readonly struct SceneBoundsEntry
	{
		public bool HasBounds { get; init; }
		public bool FromCollisionShape { get; init; }
		public Aabb Bounds { get; init; }
	}

	private static readonly Dictionary<string, SceneBoundsEntry> _sceneBoundsCache = new(StringComparer.OrdinalIgnoreCase);

	// Resolves the unscaled local hitbox for an VFX scene or built-in name.
	public static VfxHitbox ResolveForScene(string scenePath, string vfxName)
	{
		if (!string.IsNullOrWhiteSpace(scenePath))
		{
			SceneBoundsEntry entry = GetOrMeasureSceneBounds(scenePath);
			if (entry.HasBounds)
			{
				return FromAabb(entry.Bounds, entry.FromCollisionShape, scaleWithVfx: true);
			}
		}

		string key = vfxName?.ToLowerInvariant()?.Trim() ?? "";
		if (key.Contains("sun_crown") || key.Contains("crown_sphere") || key.Contains("suncrown"))
		{
			return Sphere(0.55f, scaleWithVfx: true);
		}
		if (key.Contains("slash"))
		{
			return Box(1.8f, 1.2f, 1.4f, scaleWithVfx: true);
		}
		if (key.Contains("explode") || key.Contains("burst") || key.Contains("nova"))
		{
			return Sphere(1.2f, scaleWithVfx: true);
		}
		return Default;
	}

	public static VfxHitbox ResolveForBeam(string scenePath, Vector3 beamScale3D)
	{
		if (!string.IsNullOrWhiteSpace(scenePath))
		{
			SceneBoundsEntry entry = GetOrMeasureSceneBounds(scenePath);
			if (entry.HasBounds)
			{
				return FromAabb(entry.Bounds, entry.FromCollisionShape, scaleWithVfx: true);
			}
		}

		float maxScale = Mathf.Max(0.25f, Mathf.Max(Mathf.Abs(beamScale3D.Y), Mathf.Abs(beamScale3D.Z)));
		return Sphere(Mathf.Max(DefaultMinHalfWidth, 0.35f * maxScale), scaleWithVfx: false);
	}

	// Measures local AABB of an instantiated procedural VFX node.
	public static bool TryMeasureRuntimeNode(Node3D root, out VfxHitbox hitbox)
	{
		hitbox = Default;
		if (root == null || !GodotObject.IsInstanceValid(root)) return false;

		bool hasCollision = false;
		Aabb collisionBounds = default;
		CollectCollisionShapeBounds(root, Transform3D.Identity, isRoot: true, ref hasCollision, ref collisionBounds);
		if (hasCollision)
		{
			hitbox = FromAabb(collisionBounds, fromCollisionShape: true, scaleWithVfx: true);
			return true;
		}

		bool hasMesh = false;
		Aabb meshBounds = default;
		CollectMeshBounds(root, Transform3D.Identity, isRoot: true, ref hasMesh, ref meshBounds);
		if (hasMesh)
		{
			hitbox = FromAabb(meshBounds, fromCollisionShape: false, scaleWithVfx: true);
			return true;
		}

		bool hasParticles = false;
		Aabb particleBounds = default;
		CollectParticleBounds(root, Transform3D.Identity, isRoot: true, ref hasParticles, ref particleBounds);
		if (hasParticles)
		{
			hitbox = FromAabb(particleBounds, fromCollisionShape: false, scaleWithVfx: true);
			return true;
		}

		return false;
	}

	public static void CacheBoundsFromNode(string scenePath, Node root)
	{
		if (string.IsNullOrWhiteSpace(scenePath) || root == null || !GodotObject.IsInstanceValid(root)) return;
		if (_sceneBoundsCache.ContainsKey(scenePath)) return;
		_sceneBoundsCache[scenePath] = MeasureNodeBounds(root);
	}

	private static SceneBoundsEntry GetOrMeasureSceneBounds(string scenePath)
	{
		if (_sceneBoundsCache.TryGetValue(scenePath, out SceneBoundsEntry cached))
		{
			return cached;
		}

		SceneBoundsEntry measured = MeasureSceneBounds(scenePath);
		_sceneBoundsCache[scenePath] = measured;
		return measured;
	}

	private static SceneBoundsEntry MeasureSceneBounds(string scenePath)
	{
		if (!MoeChess.Common.ResourceCache.Exists(scenePath))
		{
			return default;
		}

		PackedScene scene = VFX.LoadCachedScene(scenePath);
		if (scene == null) return default;

		Node root = null;
		try
		{
			root = scene.Instantiate();
			if (root == null) return default;
			return MeasureNodeBounds(root);
		}
		catch (Exception ex)
		{
			GD.PushWarning($"[VfxHitbox] Failed to measure bounds for '{scenePath}': {ex.Message}");
		}
		finally
		{
			if (root != null && GodotObject.IsInstanceValid(root))
			{
				root.Free();
			}
		}

		return default;
	}

	private static SceneBoundsEntry MeasureNodeBounds(Node root)
	{
		// Priority 1: Designer-authored CollisionShape3D nodes inside the VFX .tscn
		bool hasCollision = false;
		Aabb collisionBounds = default;
		CollectCollisionShapeBounds(root, Transform3D.Identity, isRoot: true, ref hasCollision, ref collisionBounds);
		if (hasCollision)
		{
			return new SceneBoundsEntry
			{
				HasBounds = true,
				FromCollisionShape = true,
				Bounds = collisionBounds
			};
		}

		// Priority 2: Non-billboard MeshInstance3D visual AABBs
		bool hasMesh = false;
		Aabb meshBounds = default;
		CollectMeshBounds(root, Transform3D.Identity, isRoot: true, ref hasMesh, ref meshBounds);
		if (hasMesh)
		{
			return new SceneBoundsEntry
			{
				HasBounds = true,
				FromCollisionShape = false,
				Bounds = meshBounds
			};
		}

		// Priority 3: Particle emitter box/sphere fallback
		bool hasParticles = false;
		Aabb particleBounds = default;
		CollectParticleBounds(root, Transform3D.Identity, isRoot: true, ref hasParticles, ref particleBounds);
		if (hasParticles)
		{
			return new SceneBoundsEntry
			{
				HasBounds = true,
				FromCollisionShape = false,
				Bounds = particleBounds
			};
		}

		return default;
	}

	private static void CollectCollisionShapeBounds(Node node, Transform3D parentXform, bool isRoot, ref bool hasBounds, ref Aabb merged)
	{
		if (node.Name == "__VfxDebugHitbox") return;
		Transform3D xform = (!isRoot && node is Node3D n3d) ? parentXform * n3d.Transform : parentXform;

		if (node is CollisionShape3D col && col.Shape != null && !col.Disabled)
		{
			if (TryGetShapeLocalAabb(col.Shape, out Aabb localAabb))
			{
				MergeTransformedAabb(xform, localAabb, ref hasBounds, ref merged);
			}
		}

		int childCount = node.GetChildCount();
		for (int i = 0; i < childCount; i++)
		{
			CollectCollisionShapeBounds(node.GetChild(i), xform, isRoot: false, ref hasBounds, ref merged);
		}
	}

	private static void CollectMeshBounds(Node node, Transform3D parentXform, bool isRoot, ref bool hasBounds, ref Aabb merged)
	{
		if (node.Name == "__VfxDebugHitbox") return;
		Transform3D xform = (!isRoot && node is Node3D n3d) ? parentXform * n3d.Transform : parentXform;

		if (node is MeshInstance3D mi && mi.Mesh != null && mi.Visible && !IsBillboardMesh(mi))
		{
			Aabb localAabb = mi.Mesh.GetAabb();
			if (localAabb.Size.LengthSquared() > 0.0001f)
			{
				MergeTransformedAabb(xform, localAabb, ref hasBounds, ref merged);
			}
		}

		int childCount = node.GetChildCount();
		for (int i = 0; i < childCount; i++)
		{
			CollectMeshBounds(node.GetChild(i), xform, isRoot: false, ref hasBounds, ref merged);
		}
	}

	private static void CollectParticleBounds(Node node, Transform3D parentXform, bool isRoot, ref bool hasBounds, ref Aabb merged)
	{
		if (node.Name == "__VfxDebugHitbox") return;
		Transform3D xform = (!isRoot && node is Node3D n3d) ? parentXform * n3d.Transform : parentXform;

		if (node is GpuParticles3D gpu && gpu.ProcessMaterial is ParticleProcessMaterial ppm)
		{
			Vector3 half = Vector3.Zero;
			if (ppm.EmissionShape == ParticleProcessMaterial.EmissionShapeEnum.Box)
			{
				half = ppm.EmissionBoxExtents;
			}
			else if (ppm.EmissionShape == ParticleProcessMaterial.EmissionShapeEnum.Sphere
				|| ppm.EmissionShape == ParticleProcessMaterial.EmissionShapeEnum.SphereSurface)
			{
				half = Vector3.One * ppm.EmissionSphereRadius;
			}

			if (half.LengthSquared() > 0.0001f)
			{
				MergeTransformedAabb(xform, new Aabb(-half, half * 2f), ref hasBounds, ref merged);
			}
		}

		int childCount = node.GetChildCount();
		for (int i = 0; i < childCount; i++)
		{
			CollectParticleBounds(node.GetChild(i), xform, isRoot: false, ref hasBounds, ref merged);
		}
	}

	private static bool TryGetShapeLocalAabb(Shape3D shape, out Aabb aabb)
	{
		switch (shape)
		{
			case BoxShape3D box:
				aabb = new Aabb(-box.Size * 0.5f, box.Size);
				return true;
			case SphereShape3D sphere:
			{
				Vector3 half = Vector3.One * sphere.Radius;
				aabb = new Aabb(-half, half * 2f);
				return true;
			}
			case CapsuleShape3D cap:
			{
				Vector3 half = new Vector3(cap.Radius, cap.Height * 0.5f, cap.Radius);
				aabb = new Aabb(-half, half * 2f);
				return true;
			}
			case CylinderShape3D cyl:
			{
				Vector3 half = new Vector3(cyl.Radius, cyl.Height * 0.5f, cyl.Radius);
				aabb = new Aabb(-half, half * 2f);
				return true;
			}
			default:
			{
				var debugMesh = shape.GetDebugMesh();
				if (debugMesh != null)
				{
					aabb = debugMesh.GetAabb();
					return aabb.Size.LengthSquared() > 0.0001f;
				}
				aabb = default;
				return false;
			}
		}
	}

	private static bool IsBillboardMesh(MeshInstance3D mi)
	{
		if (mi.MaterialOverride is BaseMaterial3D matOverride && matOverride.BillboardMode != BaseMaterial3D.BillboardModeEnum.Disabled)
		{
			return true;
		}
		if (mi.Mesh != null && mi.Mesh.GetSurfaceCount() > 0)
		{
			Material surfMat = mi.GetSurfaceOverrideMaterial(0) ?? mi.Mesh.SurfaceGetMaterial(0);
			if (surfMat is BaseMaterial3D baseMat && baseMat.BillboardMode != BaseMaterial3D.BillboardModeEnum.Disabled)
			{
				return true;
			}
		}
		return false;
	}

	private static void MergeTransformedAabb(Transform3D xform, Aabb localAabb, ref bool hasBounds, ref Aabb merged)
	{
		Aabb worldAabb = xform * localAabb;
		if (!hasBounds)
		{
			merged = worldAabb;
			hasBounds = true;
		}
		else
		{
			merged = merged.Merge(worldAabb);
		}
	}
}
