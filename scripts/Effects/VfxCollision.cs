using System;
using System.Collections.Generic;
using Godot;

// Zero-allocation 3D collision utility for VFX, projectiles, and AoE.
[GlobalClass]
public partial class VfxCollision : GodotObject
{
	private static bool _debugDrawHitboxes = false;

	// Draws wireframe bounding boxes for active VFX hitboxes when true.
	public static bool DebugDrawHitboxes
	{
		get => _debugDrawHitboxes;
		set
		{
			if (_debugDrawHitboxes == value) return;
			_debugDrawHitboxes = value;
			DebugDrawHitboxesChanged?.Invoke(value);
		}
	}

	public static event Action<bool> DebugDrawHitboxesChanged;

	private static IReadOnlyList<UnitBase> GetCandidateUnits(int boardId) =>
		boardId > 0 ? UnitBase.GetUnitsForBoard(boardId) : UnitBase.AllUnits;

	// Tests if a world-space OBB overlaps a unit's collision capsule.
	public static bool CheckObbHitsUnit(VfxWorldBox box, UnitBase unit)
	{
		if (unit == null || !GodotObject.IsInstanceValid(unit) || unit.IsQueuedForDeletion()) return false;
		if (unit.Stats == null || unit.Stats.IsDead || !unit.IsInteractable || !unit.Stats.CanBeTargeted) return false;

		GetUnitCapsule(unit, 0f, out Vector3 feet, out Vector3 head, out float unitRadius);

		// Transform unit capsule segment [feet, head] into the OBB's local space
		Vector3 relFeet = feet - box.Center;
		Vector3 relHead = head - box.Center;
		Vector3 localA = new Vector3(relFeet.Dot(box.AxisX), relFeet.Dot(box.AxisY), relFeet.Dot(box.AxisZ));
		Vector3 localB = new Vector3(relHead.Dot(box.AxisX), relHead.Dot(box.AxisY), relHead.Dot(box.AxisZ));

		float distSq = DistanceSquaredSegmentToAabb(localA, localB, box.HalfExtents);
		return distSq <= unitRadius * unitRadius;
	}

	// Tests if a swept OBB from fromBox to toBox hits a unit capsule.
	public static bool CheckSweptObbHitsUnit(VfxWorldBox fromBox, VfxWorldBox toBox, UnitBase unit)
	{
		if (unit == null || !GodotObject.IsInstanceValid(unit) || unit.IsQueuedForDeletion()) return false;
		if (unit.Stats == null || unit.Stats.IsDead || !unit.IsInteractable || !unit.Stats.CanBeTargeted) return false;

		Vector3 delta = toBox.Center - fromBox.Center;
		float deltaLenSq = delta.LengthSquared();
		if (deltaLenSq <= 0.0001f)
		{
			return CheckObbHitsUnit(toBox, unit);
		}

		// Exact single-OBB sweep when motion aligns with the OBB's Z axis
		float deltaLen = Mathf.Sqrt(deltaLenSq);
		Vector3 deltaDir = delta / deltaLen;
		if (Mathf.Abs(deltaDir.Dot(toBox.AxisZ)) > 0.995f)
		{
			var swept = new VfxWorldBox
			{
				Center = (fromBox.Center + toBox.Center) * 0.5f,
				AxisX = toBox.AxisX,
				AxisY = toBox.AxisY,
				AxisZ = toBox.AxisZ,
				HalfExtents = new Vector3(
					toBox.HalfExtents.X,
					toBox.HalfExtents.Y,
					toBox.HalfExtents.Z + deltaLen * 0.5f)
			};
			return CheckObbHitsUnit(swept, unit);
		}

		// General oblique motion: test endpoints + closest point along sweep path
		if (CheckObbHitsUnit(toBox, unit) || CheckObbHitsUnit(fromBox, unit))
		{
			return true;
		}

		GetUnitCapsule(unit, 0f, out Vector3 feet, out Vector3 head, out _);
		Vector3 unitMid = (feet + head) * 0.5f;
		float t = Mathf.Clamp((unitMid - fromBox.Center).Dot(delta) / deltaLenSq, 0f, 1f);
		var midBox = new VfxWorldBox
		{
			Center = fromBox.Center + delta * t,
			AxisX = toBox.AxisX,
			AxisY = toBox.AxisY,
			AxisZ = toBox.AxisZ,
			HalfExtents = toBox.HalfExtents
		};
		return CheckObbHitsUnit(midBox, unit);
	}

	// Finds all valid on-field units overlapping an exact 3D oriented bounding box.
	public static List<UnitBase> FindUnitsInObb(
		VfxWorldBox box,
		int boardId = 1,
		bool? requireEnemy = null,
		UnitBase source = null,
		List<UnitBase> results = null)
	{
		results ??= new List<UnitBase>(16);
		results.Clear();

		var allUnits = GetCandidateUnits(boardId);
		for (int i = 0; i < allUnits.Count; i++)
		{
			var u = allUnits[i];
			if (!IsValidCombatUnit(u, boardId, requireEnemy, source)) continue;
			if (CheckObbHitsUnit(box, u))
			{
				results.Add(u);
			}
		}

		return results;
	}

	// Finds on-field units hit by a swept 3D OBB (reuses results list).
	public static List<UnitBase> FindUnitsInSweptObb(
		VfxWorldBox fromBox,
		VfxWorldBox toBox,
		int boardId = 1,
		bool? requireEnemy = null,
		UnitBase source = null,
		List<UnitBase> results = null)
	{
		results ??= new List<UnitBase>(16);
		results.Clear();

		var allUnits = GetCandidateUnits(boardId);
		for (int i = 0; i < allUnits.Count; i++)
		{
			var u = allUnits[i];
			if (!IsValidCombatUnit(u, boardId, requireEnemy, source)) continue;
			if (CheckSweptObbHitsUnit(fromBox, toBox, u))
			{
				results.Add(u);
			}
		}

		return results;
	}

	private static float DistanceSquaredPointToAabb(Vector3 p, Vector3 halfExtents)
	{
		float dx = Mathf.Max(0f, Mathf.Abs(p.X) - halfExtents.X);
		float dy = Mathf.Max(0f, Mathf.Abs(p.Y) - halfExtents.Y);
		float dz = Mathf.Max(0f, Mathf.Abs(p.Z) - halfExtents.Z);
		return dx * dx + dy * dy + dz * dz;
	}

	// Minimum squared distance from segment [a, b] to AABB [-half, +half].
	private static float DistanceSquaredSegmentToAabb(Vector3 a, Vector3 b, Vector3 half)
	{
		Vector3 d = b - a;
		float bestSq = Mathf.Min(DistanceSquaredPointToAabb(a, half), DistanceSquaredPointToAabb(b, half));
		if (bestSq <= 0.000001f) return 0f;

		// Test exact axis slab crossings so thin boxes are never missed
		TestSlabCrossing(a, d, half, a.X, d.X, half.X, ref bestSq);
		TestSlabCrossing(a, d, half, a.Y, d.Y, half.Y, ref bestSq);
		TestSlabCrossing(a, d, half, a.Z, d.Z, half.Z, ref bestSq);
		if (bestSq <= 0.000001f) return 0f;

		// Refine minimum via 5-step ternary search on convex f(t)
		float lo = 0f, hi = 1f;
		for (int iter = 0; iter < 5; iter++)
		{
			float t1 = lo + (hi - lo) * 0.3333333f;
			float t2 = hi - (hi - lo) * 0.3333333f;
			float f1 = DistanceSquaredPointToAabb(a + d * t1, half);
			float f2 = DistanceSquaredPointToAabb(a + d * t2, half);
			if (f1 < bestSq) bestSq = f1;
			if (f2 < bestSq) bestSq = f2;
			if (bestSq <= 0.000001f) return 0f;
			if (f1 < f2) hi = t2;
			else lo = t1;
		}
		float midSq = DistanceSquaredPointToAabb(a + d * ((lo + hi) * 0.5f), half);
		return Mathf.Min(bestSq, midSq);
	}

	private static void TestSlabCrossing(Vector3 a, Vector3 d, Vector3 half, float aAxis, float dAxis, float hAxis, ref float bestSq)
	{
		if (Mathf.Abs(dAxis) <= 0.000001f) return;

		float tNeg = (-hAxis - aAxis) / dAxis;
		if (tNeg > 0f && tNeg < 1f)
		{
			float sq = DistanceSquaredPointToAabb(a + d * tNeg, half);
			if (sq < bestSq) bestSq = sq;
		}

		float tPos = (hAxis - aAxis) / dAxis;
		if (tPos > 0f && tPos < 1f)
		{
			float sq = DistanceSquaredPointToAabb(a + d * tPos, half);
			if (sq < bestSq) bestSq = sq;
		}
	}

	// Tests if a 3D segment intersects a unit's collision capsule.
	public static bool CheckSegmentHitsUnit(Vector3 from, Vector3 to, UnitBase unit, float hitRadius = 0.25f)
	{
		if (unit == null || !GodotObject.IsInstanceValid(unit) || unit.IsQueuedForDeletion()) return false;
		if (unit.Stats == null || unit.Stats.IsDead || !unit.IsInteractable || !unit.Stats.CanBeTargeted) return false;

		GetUnitCapsule(unit, hitRadius, out Vector3 feet, out Vector3 head, out float radius);
		return DistanceSegmentToSegment(from, to, feet, head) <= radius;
	}

	// Tests if a swept oriented VFX hitbox intersects a unit capsule.
	public static bool CheckSweptBoxHitsUnit(Vector3 from, Vector3 to, Vector3 travelDir, VfxHitbox hitbox, UnitBase unit)
	{
		if (unit == null || !GodotObject.IsInstanceValid(unit) || unit.IsQueuedForDeletion()) return false;
		if (unit.Stats == null || unit.Stats.IsDead || !unit.IsInteractable || !unit.Stats.CanBeTargeted) return false;

		GetUnitCapsule(unit, 0f, out Vector3 feet, out Vector3 head, out float unitRadius);

		Vector3 step = to - from;
		float stepLen = step.Length();

		// Build horizontal forward/right axes for the projectile sweep
		Vector3 fwd = travelDir.LengthSquared() > 0.0001f ? travelDir : step;
		Vector3 horizFwd = new Vector3(fwd.X, 0f, fwd.Z);
		if (horizFwd.LengthSquared() <= 0.0001f)
		{
			horizFwd = Vector3.Forward;
		}
		else
		{
			horizFwd = horizFwd.Normalized();
		}

		Vector3 right = horizFwd.Cross(Vector3.Up);
		right = right.LengthSquared() > 0.0001f ? right.Normalized() : Vector3.Right;

		// Project unit horizontal center onto the swept horizontal line
		Vector3 relUnit = feet - from;
		float horizStepLen = stepLen > 0.0001f ? Mathf.Max(0f, step.Dot(horizFwd)) : 0f;
		float along = relUnit.X * horizFwd.X + relUnit.Z * horizFwd.Z;
		float clampedAlong = Mathf.Clamp(along, 0f, horizStepLen);

		// Axial distance outside [0 - HalfLength, horizStepLen + HalfLength]
		float axialOver = 0f;
		if (along < -hitbox.HalfLength) axialOver = -hitbox.HalfLength - along;
		else if (along > horizStepLen + hitbox.HalfLength) axialOver = along - (horizStepLen + hitbox.HalfLength);

		// Lateral distance outside [-HalfWidth, +HalfWidth]
		float lateral = Mathf.Abs(relUnit.X * right.X + relUnit.Z * right.Z);
		float lateralOver = Mathf.Max(0f, lateral - hitbox.HalfWidth);

		// Vertical gap between projectile span and unit capsule [feet, head]
		float t = horizStepLen > 0.0001f ? Mathf.Clamp(clampedAlong / horizStepLen, 0f, 1f) : 0f;
		float projY = Mathf.Lerp(from.Y, to.Y, t);
		float projMinY = projY - hitbox.HalfHeight;
		float projMaxY = projY + hitbox.HalfHeight;

		float vertOver = 0f;
		if (head.Y < projMinY) vertOver = projMinY - head.Y;
		else if (feet.Y > projMaxY) vertOver = feet.Y - projMaxY;

		float distSq = axialOver * axialOver + lateralOver * lateralOver + vertOver * vertOver;
		return distSq <= unitRadius * unitRadius;
	}

	// Tests if a 3D world point hits a unit's collision capsule.
	public static bool CheckPointHitsUnit(Vector3 point, UnitBase unit, float hitRadius = 0.25f)
	{
		if (unit == null || !GodotObject.IsInstanceValid(unit) || unit.IsQueuedForDeletion()) return false;
		if (unit.Stats == null || unit.Stats.IsDead || !unit.IsInteractable || !unit.Stats.CanBeTargeted) return false;

		GetUnitCapsule(unit, hitRadius, out Vector3 feet, out Vector3 head, out float radius);
		return DistancePointToSegment(point, feet, head) <= radius;
	}

	// Finds on-field units within an AoE radius (GDScript wrapper).
	public static Godot.Collections.Array<UnitBase> FindUnitsInRadius(Vector3 center, float radius, int boardId = 1)
	{
		var godotArr = new Godot.Collections.Array<UnitBase>();
		var list = FindUnitsInRadius(center, radius, boardId, null, null);
		for (int i = 0; i < list.Count; i++) godotArr.Add(list[i]);
		return godotArr;
	}

	// Finds on-field units within an AoE radius (reusable C# list).
	public static List<UnitBase> FindUnitsInRadius(
		Vector3 center,
		float radius,
		int boardId,
		bool? requireEnemy,
		UnitBase source,
		List<UnitBase> results = null)
	{
		results ??= new List<UnitBase>(16);
		results.Clear();

		var allUnits = GetCandidateUnits(boardId);
		for (int i = 0; i < allUnits.Count; i++)
		{
			var u = allUnits[i];
			if (!IsValidCombatUnit(u, boardId, requireEnemy, source)) continue;

			// Planar distance check first for speed
			float dx = u.GlobalPosition.X - center.X;
			float dz = u.GlobalPosition.Z - center.Z;
			float distSq = dx * dx + dz * dz;

			GetUnitCapsule(u, 0f, out Vector3 feet, out Vector3 head, out float capRadius);
			float effR = radius + capRadius;
			if (distSq <= effR * effR)
			{
				if (CheckPointHitsUnit(center, u, radius))
				{
					results.Add(u);
				}
			}
		}

		return results;
	}

	// Finds on-field units intersecting a swept 3D segment.
	public static List<UnitBase> FindUnitsInSegment(
		Vector3 from,
		Vector3 to,
		float radius = 0.25f,
		int boardId = 1,
		bool? requireEnemy = null,
		UnitBase source = null,
		List<UnitBase> results = null)
	{
		results ??= new List<UnitBase>(16);
		results.Clear();

		var allUnits = GetCandidateUnits(boardId);
		for (int i = 0; i < allUnits.Count; i++)
		{
			var u = allUnits[i];
			if (!IsValidCombatUnit(u, boardId, requireEnemy, source)) continue;

			if (CheckSegmentHitsUnit(from, to, u, radius))
			{
				results.Add(u);
			}
		}

		return results;
	}

	// Finds on-field units hit by a swept VFX hitbox (reuses results).
	public static List<UnitBase> FindUnitsInSweptBox(
		Vector3 from,
		Vector3 to,
		Vector3 travelDir,
		VfxHitbox hitbox,
		int boardId = 1,
		bool? requireEnemy = null,
		UnitBase source = null,
		List<UnitBase> results = null)
	{
		results ??= new List<UnitBase>(16);
		results.Clear();

		var allUnits = GetCandidateUnits(boardId);
		for (int i = 0; i < allUnits.Count; i++)
		{
			var u = allUnits[i];
			if (!IsValidCombatUnit(u, boardId, requireEnemy, source)) continue;

			if (CheckSweptBoxHitsUnit(from, to, travelDir, hitbox, u))
			{
				results.Add(u);
			}
		}

		return results;
	}

	// Finds all valid on-field units within a forward cone/arc (cleaves, breaths).
	public static List<UnitBase> FindUnitsInCone(
		Vector3 origin,
		Vector3 forward,
		float angleDegrees,
		float range,
		int boardId = 1,
		bool? requireEnemy = null,
		UnitBase source = null,
		List<UnitBase> results = null)
	{
		results ??= new List<UnitBase>(16);
		results.Clear();

		forward.Y = 0f;
		if (forward.LengthSquared() < 0.0001f) forward = Vector3.Forward;
		else forward = forward.Normalized();

		float halfAngleCos = Mathf.Cos(Mathf.DegToRad(angleDegrees * 0.5f));
		float rangeSq = range * range;

		var allUnits = GetCandidateUnits(boardId);
		for (int i = 0; i < allUnits.Count; i++)
		{
			var u = allUnits[i];
			if (!IsValidCombatUnit(u, boardId, requireEnemy, source)) continue;

			Vector3 toUnit = u.GlobalPosition - origin;
			toUnit.Y = 0f;
			float distSq = toUnit.LengthSquared();
			if (distSq > rangeSq) continue;

			if (distSq < 0.001f)
			{
				results.Add(u);
				continue;
			}

			Vector3 dir = toUnit.Normalized();
			if (forward.Dot(dir) >= halfAngleCos)
			{
				results.Add(u);
			}
		}

		return results;
	}

	private static bool IsValidCombatUnit(UnitBase u, int boardId, bool? requireEnemy, UnitBase source)
	{
		if (u == null || !GodotObject.IsInstanceValid(u) || u.IsQueuedForDeletion()) return false;
		if (u.Stats == null || u.Stats.IsDead || !u.IsInteractable || !u.Stats.CanBeTargeted) return false;
		if (u.CurrentState != UnitState.OnField) return false;

		if (boardId > 0 && u.BoardId > 0 && u.BoardId != boardId) return false;

		if (source != null && requireEnemy.HasValue)
		{
			if (requireEnemy.Value && (u == source || u.IsEnemyUnit == source.IsEnemyUnit)) return false;
			if (!requireEnemy.Value && (u != source && u.IsEnemyUnit != source.IsEnemyUnit)) return false;
		}

		return true;
	}

	private static void GetUnitCapsule(UnitBase unit, float hitRadius, out Vector3 feet, out Vector3 head, out float radius)
	{
		float scale = Mathf.Max(0.01f, unit.GetUnitScale());
		radius = Mathf.Max(0.05f, unit.CollisionRadius * scale) + Mathf.Max(0.01f, hitRadius);
		float height = unit.CollisionHeight * scale;
		if (height <= 0.01f)
		{
			height = Mathf.Max(0.5f, unit.GetHeadHeight());
		}

		feet = unit.GlobalPosition;
		head = feet + Vector3.Up * height;
	}

	public static float DistancePointToSegment(Vector3 point, Vector3 a, Vector3 b)
	{
		Vector3 ab = b - a;
		float lengthSq = ab.LengthSquared();
		if (lengthSq <= 0.000001f) return point.DistanceTo(a);
		float t = Mathf.Clamp((point - a).Dot(ab) / lengthSq, 0f, 1f);
		return point.DistanceTo(a + ab * t);
	}

	public static float DistanceSegmentToSegment(Vector3 p1, Vector3 q1, Vector3 p2, Vector3 q2)
	{
		Vector3 d1 = q1 - p1;
		Vector3 d2 = q2 - p2;
		Vector3 r = p1 - p2;
		float a = d1.LengthSquared();
		float e = d2.LengthSquared();
		float f = d2.Dot(r);

		if (a <= 0.000001f && e <= 0.000001f)
		{
			return (p1 - p2).Length();
		}
		if (a <= 0.000001f)
		{
			float tClamped = Mathf.Clamp(f / e, 0f, 1f);
			return (p1 - (p2 + d2 * tClamped)).Length();
		}
		if (e <= 0.000001f)
		{
			float c = d1.Dot(r);
			float sClamped = Mathf.Clamp(-c / a, 0f, 1f);
			return ((p1 + d1 * sClamped) - p2).Length();
		}

		float c1 = d1.Dot(r);
		float b1 = d1.Dot(d2);
		float denom = a * e - b1 * b1;

		float s = (denom > 0.000001f) ? Mathf.Clamp((b1 * f - c1 * e) / denom, 0f, 1f) : 0f;
		float t = (b1 * s + f) / e;

		if (t < 0f)
		{
			t = 0f;
			s = Mathf.Clamp(-c1 / a, 0f, 1f);
		}
		else if (t > 1f)
		{
			t = 1f;
			s = Mathf.Clamp((b1 - c1) / a, 0f, 1f);
		}

		Vector3 closest1 = p1 + d1 * s;
		Vector3 closest2 = p2 + d2 * t;
		return (closest1 - closest2).Length();
	}
}
