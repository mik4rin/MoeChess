using Godot;

// Facing-relative spawn offset and orientation for VfxOptions.
public readonly struct VfxSpawnOffset
{
	public Node3D Anchor { get; init; }
	public float Distance { get; init; }
	public float AngleOffsetDeg { get; init; }
	public float HeightOffset { get; init; }
	public Vector3 LocalOffset { get; init; }
	public bool AutoOrient { get; init; }
	public bool KeepLevel { get; init; }

	// Shorthand: float distance spawns forward along anchor facing.
	public static implicit operator VfxSpawnOffset(float distance) => Forward(distance);

	// Spawns at distance along unit facing with optional yaw and height.
	public static VfxSpawnOffset From(
		Node3D unit,
		float distance,
		float angleOffsetDeg = 0f,
		float heightOffset = 0f,
		bool autoOrient = true,
		bool keepLevel = true) => new()
	{
		Anchor = unit,
		Distance = distance,
		AngleOffsetDeg = angleOffsetDeg,
		HeightOffset = heightOffset,
		AutoOrient = autoOrient,
		KeepLevel = keepLevel
	};

	// Spawns hexes hexes away from unit along its facing direction.
	public static VfxSpawnOffset FromHexes(
		Node3D unit,
		float hexes,
		float angleOffsetDeg = 0f,
		float heightOffset = 0f,
		bool autoOrient = true,
		bool keepLevel = true) =>
		From(unit, hexes * VfxTargetPoint.HexWorldPitch, angleOffsetDeg, heightOffset, autoOrient, keepLevel);

	// Spawns distance forward along the anchor unit's facing direction.
	public static VfxSpawnOffset Forward(
		float distance,
		float angleOffsetDeg = 0f,
		float heightOffset = 0f,
		bool autoOrient = true,
		bool keepLevel = true) =>
		From(null, distance, angleOffsetDeg, heightOffset, autoOrient, keepLevel);

	// Spawns hexes forward along the anchor unit's facing direction.
	public static VfxSpawnOffset ForwardHexes(
		float hexes,
		float angleOffsetDeg = 0f,
		float heightOffset = 0f,
		bool autoOrient = true,
		bool keepLevel = true) =>
		FromHexes(null, hexes, angleOffsetDeg, heightOffset, autoOrient, keepLevel);

	// Spawns at a local (forward, right, up) offset from unit facing.
	public static VfxSpawnOffset Local(
		Node3D unit,
		float forwardOffset = 0f,
		float rightOffset = 0f,
		float upOffset = 0f,
		float angleOffsetDeg = 0f,
		bool autoOrient = true,
		bool keepLevel = true) => new()
	{
		Anchor = unit,
		AngleOffsetDeg = angleOffsetDeg,
		LocalOffset = new Vector3(rightOffset, upOffset, forwardOffset),
		AutoOrient = autoOrient,
		KeepLevel = keepLevel
	};

	// Resolves world offset and facing direction relative to anchor.
	public void Resolve(Node3D fallbackAnchor, out Vector3 worldOffset, out Vector3 facingDirection)
	{
		Node3D anchor = (Anchor != null && GodotObject.IsInstanceValid(Anchor)) ? Anchor : fallbackAnchor;
		Vector3 baseForward = GetUnitForward(anchor, KeepLevel);
		Vector3 dir = RotateYaw(baseForward, AngleOffsetDeg);

		Vector3 right = dir.Cross(Vector3.Up);
		right = right.LengthSquared() > 0.0001f ? right.Normalized() : Vector3.Right;

		worldOffset = dir * (Distance + LocalOffset.Z)
			+ right * LocalOffset.X
			+ Vector3.Up * (HeightOffset + LocalOffset.Y);
		facingDirection = dir;
	}

	// Returns world forward (+X for UnitBase models, -Z for generic Node3D).
	public static Vector3 GetUnitForward(Node3D node, bool keepLevel = true)
	{
		if (node != null && GodotObject.IsInstanceValid(node))
		{
			Basis basis = node.IsInsideTree() ? node.GlobalTransform.Basis : node.Transform.Basis;
			Vector3 fwd = node is UnitBase ? basis.X : -basis.Z;
			if (keepLevel) fwd.Y = 0f;
			if (fwd.LengthSquared() > 0.0001f) return fwd.Normalized();
		}
		return Vector3.Forward;
	}

	private static Vector3 RotateYaw(Vector3 dir, float angleOffsetDeg)
	{
		if (Mathf.Abs(angleOffsetDeg) <= 0.0001f) return dir;
		return dir.Rotated(Vector3.Up, Mathf.DegToRad(angleOffsetDeg));
	}
}
