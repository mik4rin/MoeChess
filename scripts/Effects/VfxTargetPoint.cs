using Godot;

public enum VfxTargetPointMode
{
	WorldPoint,
	TowardTarget,
	PastTarget,
	CasterForward,
	AtTargetUnit,
	AtHex,
	RelativeToUnit
}

// Target point descriptor for VFX.FireSkillshot and VFX.PlayAtPoint.
public readonly struct VfxTargetPoint
{
	// Adjacent hex center-to-center pitch (matches hex_field.gd).
	public static readonly float HexWorldPitch = Mathf.Sqrt(3.0f) * 1.4355f + 0.18f;

	public VfxTargetPointMode Mode { get; init; }
	public Vector3 WorldPoint { get; init; }
	public Node3D ReferenceNode { get; init; }
	public float Distance { get; init; }
	public float AngleOffsetDeg { get; init; }
	public bool KeepLevel { get; init; }
	public string TargetAttachment { get; init; }
	public Vector3 LocalOffset { get; init; }
	public Variant HexCoord { get; init; }
	public bool IsEnemyField { get; init; }
	public int BoardId { get; init; }

	public static implicit operator VfxTargetPoint(Vector3 worldPoint) => At(worldPoint);

	// Exact world coordinate.
	public static VfxTargetPoint At(Vector3 worldPoint) => new()
	{
		Mode = VfxTargetPointMode.WorldPoint,
		WorldPoint = worldPoint
	};

	// Point distance units toward target, or caster forward if invalid.
	public static VfxTargetPoint Toward(
		Node3D target,
		float distance,
		float angleOffsetDeg = 0f,
		bool keepLevel = true,
		string targetAttachment = "chest") => new()
	{
		Mode = VfxTargetPointMode.TowardTarget,
		ReferenceNode = target,
		Distance = distance,
		AngleOffsetDeg = angleOffsetDeg,
		KeepLevel = keepLevel,
		TargetAttachment = targetAttachment
	};

	// Point hexes hexes away from the caster toward target.
	public static VfxTargetPoint TowardHexes(
		Node3D target,
		float hexes,
		float angleOffsetDeg = 0f,
		bool keepLevel = true,
		string targetAttachment = "chest") =>
		Toward(target, hexes * HexWorldPitch, angleOffsetDeg, keepLevel, targetAttachment);

	// Point extending extraDistance world units past target.
	public static VfxTargetPoint Past(
		Node3D target,
		float extraDistance,
		float angleOffsetDeg = 0f,
		bool keepLevel = true,
		string targetAttachment = "chest") => new()
	{
		Mode = VfxTargetPointMode.PastTarget,
		ReferenceNode = target,
		Distance = extraDistance,
		AngleOffsetDeg = angleOffsetDeg,
		KeepLevel = keepLevel,
		TargetAttachment = targetAttachment
	};

	// Point that travels through target and continues extraHexes hexes past them.
	public static VfxTargetPoint PastHexes(
		Node3D target,
		float extraHexes,
		float angleOffsetDeg = 0f,
		bool keepLevel = true,
		string targetAttachment = "chest") =>
		Past(target, extraHexes * HexWorldPitch, angleOffsetDeg, keepLevel, targetAttachment);

	// Point distance world units straight ahead of the caster's facing direction.
	public static VfxTargetPoint Forward(
		float distance,
		float angleOffsetDeg = 0f,
		bool keepLevel = true) => new()
	{
		Mode = VfxTargetPointMode.CasterForward,
		Distance = distance,
		AngleOffsetDeg = angleOffsetDeg,
		KeepLevel = keepLevel
	};

	// Point hexes hexes straight ahead of the caster's facing direction.
	public static VfxTargetPoint ForwardHexes(
		float hexes,
		float angleOffsetDeg = 0f,
		bool keepLevel = true) =>
		Forward(hexes * HexWorldPitch, angleOffsetDeg, keepLevel);

	// World position of a target node or unit attachment socket.
	public static VfxTargetPoint AtUnit(Node3D target, string attachment = "chest") => new()
	{
		Mode = VfxTargetPointMode.AtTargetUnit,
		ReferenceNode = target,
		TargetAttachment = attachment
	};

	// World position of a hex coordinate (Vector2I, int, or "r,c").
	public static VfxTargetPoint AtHex(Variant hex, bool isEnemyField = false, int boardId = 1) => new()
	{
		Mode = VfxTargetPointMode.AtHex,
		HexCoord = hex,
		IsEnemyField = isEnemyField,
		BoardId = boardId
	};

	// Point offset relative to a unit's facing (-Z forward, +X right, +Y up).
	public static VfxTargetPoint FromUnit(
		Node3D unit,
		float forwardOffset = 0f,
		float rightOffset = 0f,
		float upOffset = 0f) => new()
	{
		Mode = VfxTargetPointMode.RelativeToUnit,
		ReferenceNode = unit,
		LocalOffset = new Vector3(rightOffset, upOffset, -forwardOffset)
	};

	// Resolves this descriptor to a world-space Vector3 from source.
	public Vector3 Resolve(UnitBase source, string sourceAttachment = "weapon", Vector3? explicitStartPos = null)
	{
		Vector3 startPos = explicitStartPos
			?? (source != null && GodotObject.IsInstanceValid(source)
				? source.GetAttachmentWorldPosition(string.IsNullOrWhiteSpace(sourceAttachment) ? "weapon" : sourceAttachment)
				: Vector3.Zero);

		switch (Mode)
		{
			case VfxTargetPointMode.WorldPoint:
				return WorldPoint;

			case VfxTargetPointMode.AtTargetUnit:
				return ResolveNodePosition(ReferenceNode, TargetAttachment, startPos);

			case VfxTargetPointMode.AtHex:
				return VFX.ResolveHexPosition(HexCoord, IsEnemyField, BoardId > 0 ? BoardId : (source?.BoardId > 0 ? source.BoardId : 1));

			case VfxTargetPointMode.RelativeToUnit:
			{
				Node3D anchor = ReferenceNode ?? source;
				if (anchor == null || !GodotObject.IsInstanceValid(anchor)) return startPos;
				Vector3 origin = anchor.IsInsideTree() ? anchor.GlobalPosition : anchor.Position;
				Vector3 forward = VfxSpawnOffset.GetUnitForward(anchor, keepLevel: true);
				Vector3 right = forward.Cross(Vector3.Up);
				right = right.LengthSquared() > 0.0001f ? right.Normalized() : Vector3.Right;
				Vector3 up = Vector3.Up;
				return origin + right * LocalOffset.X + up * LocalOffset.Y + forward * (-LocalOffset.Z);
			}

			case VfxTargetPointMode.CasterForward:
			{
				Vector3 dir = GetFallbackForward(source, KeepLevel);
				dir = RotateYaw(dir, AngleOffsetDeg);
				return startPos + dir * Distance;
			}

			case VfxTargetPointMode.TowardTarget:
			{
				Vector3 dir = ResolveDirection(startPos, ReferenceNode, TargetAttachment, source, KeepLevel, AngleOffsetDeg);
				return startPos + dir * Distance;
			}

			case VfxTargetPointMode.PastTarget:
			{
				Vector3 dir = ResolveDirection(startPos, ReferenceNode, TargetAttachment, source, KeepLevel, AngleOffsetDeg);
				float baseDist = ResolveDistanceToTarget(startPos, ReferenceNode, TargetAttachment, source, KeepLevel);
				return startPos + dir * (baseDist + Distance);
			}

			default:
				return startPos;
		}
	}

	private static Vector3 GetNodeOrigin(Node3D node, Vector3 fallback)
	{
		if (node == null || !GodotObject.IsInstanceValid(node)) return fallback;
		return node.IsInsideTree() ? node.GlobalPosition : node.Position;
	}

	private static Vector3 ResolveNodePosition(Node3D node, string attachment, Vector3 fallback)
	{
		if (node == null || !GodotObject.IsInstanceValid(node)) return fallback;
		if (node is UnitBase unit)
		{
			return unit.GetAttachmentWorldPosition(string.IsNullOrWhiteSpace(attachment) ? "chest" : attachment);
		}
		return node.IsInsideTree() ? node.GlobalPosition : node.Position;
	}

	private static float ResolveDistanceToTarget(
		Vector3 startPos,
		Node3D target,
		string targetAttachment,
		UnitBase source,
		bool keepLevel)
	{
		if (target == null || !GodotObject.IsInstanceValid(target)) return 0f;

		Vector3 fromPos = (keepLevel && source != null && GodotObject.IsInstanceValid(source))
			? GetNodeOrigin(source, startPos)
			: startPos;
		Vector3 toPos = keepLevel
			? GetNodeOrigin(target, fromPos)
			: ResolveNodePosition(target, targetAttachment, fromPos);

		Vector3 delta = toPos - fromPos;
		if (keepLevel) delta.Y = 0f;
		return delta.Length();
	}

	private static Vector3 ResolveDirection(
		Vector3 startPos,
		Node3D target,
		string targetAttachment,
		UnitBase source,
		bool keepLevel,
		float angleOffsetDeg)
	{
		Vector3 dir = Vector3.Zero;
		if (target != null && GodotObject.IsInstanceValid(target))
		{
			// Use unit centers for level skillshots so bone offsets do not skew aim.
			Vector3 fromPos = (keepLevel && source != null && GodotObject.IsInstanceValid(source))
				? GetNodeOrigin(source, startPos)
				: startPos;
			Vector3 toPos = keepLevel
				? GetNodeOrigin(target, fromPos)
				: ResolveNodePosition(target, targetAttachment, fromPos);

			dir = toPos - fromPos;
			if (keepLevel) dir.Y = 0f;
		}

		if (dir.LengthSquared() <= 0.0001f)
		{
			dir = GetFallbackForward(source, keepLevel);
		}
		else
		{
			dir = dir.Normalized();
		}

		return RotateYaw(dir, angleOffsetDeg);
	}

	private static Vector3 GetFallbackForward(UnitBase source, bool keepLevel)
	{
		return VfxSpawnOffset.GetUnitForward(source, keepLevel);
	}

	private static Vector3 RotateYaw(Vector3 dir, float angleOffsetDeg)
	{
		if (Mathf.Abs(angleOffsetDeg) <= 0.0001f) return dir;
		return dir.Rotated(Vector3.Up, Mathf.DegToRad(angleOffsetDeg));
	}
}
