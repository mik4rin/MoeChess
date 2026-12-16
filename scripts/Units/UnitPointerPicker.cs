using System;
using Godot;

public static class UnitPointerPicker
{
    public static UnitBase ResolveUnitFromCollider(GodotObject collider)
    {
        if (collider is UnitBase direct) return direct;
        if (collider is Node node)
        {
            var current = node;
            while (current != null)
            {
                if (current is UnitBase u) return u;
                current = current.GetParent();
            }
        }
        return null;
    }

    public static UnitBase RaycastUnit(World3D world, Vector3 origin, Vector3 normal, float maxDistance, uint collisionMask)
    {
        if (world == null) return null;
        var query = PhysicsRayQueryParameters3D.Create(origin, origin + normal * maxDistance);
        query.CollideWithBodies = true;
        query.CollideWithAreas = true;
        query.CollisionMask = collisionMask;
        var hit = world.DirectSpaceState.IntersectRay(query);
        return hit.Count > 0 ? ResolveUnitFromCollider(hit["collider"].AsGodotObject()) : null;
    }

    public static UnitBase FindUnitUnderRay(
        Vector3 rayOrigin,
        Vector3 rayNormal,
        float interactionRadius,
        UnitBase excludedUnit,
        Func<UnitBase, bool> filter)
    {
        if (Mathf.Abs(rayNormal.Y) < 0.00001f) return null;

        var candidates = UnitBase.GetUnitsForBoard(PovRenderOptimizer.ViewedBoardId);
        if (candidates.Count == 0) candidates = UnitBase.AllUnits;

        UnitBase nearby = null;
        float nearest = interactionRadius * interactionRadius;
        UnitBase bestUnit = null;
        float bestT = float.MaxValue;
        float bestDistSqXZ = float.MaxValue;
        float lenSqXZ = rayNormal.X * rayNormal.X + rayNormal.Z * rayNormal.Z;

        for (int i = 0; i < candidates.Count; i++)
        {
            var unit = candidates[i];
            if (unit == excludedUnit || !GodotObject.IsInstanceValid(unit) || unit.Stats == null || unit.Stats.IsDead) continue;
            if (filter != null && !filter(unit)) continue;
            if (!unit.IsVisibleInTree()) continue;

            Vector3 basePos = unit.GlobalPosition;
            float floorT = (basePos.Y - rayOrigin.Y) / rayNormal.Y;
            float distance = basePos.DistanceSquaredTo(rayOrigin + rayNormal * floorT);
            if (floorT > 0f && distance <= nearest)
            {
                nearest = distance;
                nearby = unit;
            }
            if (lenSqXZ < 1e-6f) continue;

            float radius = Mathf.Max(0.9f, unit.CollisionRadius * 1.6f);
            float dx = basePos.X - rayOrigin.X;
            float dz = basePos.Z - rayOrigin.Z;
            float t = (dx * rayNormal.X + dz * rayNormal.Z) / lenSqXZ;
            if (t <= 0f || t >= 200f) continue;

            Vector3 point = rayOrigin + rayNormal * t;
            float distSqXZ = (point.X - basePos.X) * (point.X - basePos.X) + (point.Z - basePos.Z) * (point.Z - basePos.Z);
            if (distSqXZ > radius * radius) continue;

            float relY = point.Y - basePos.Y;
            if (relY < -0.3f) continue;

            // Only query native head height after cheap XZ and base-Y checks pass.
            float headHeight = unit.GetHeadHeight();
            float height = Mathf.Max(1.8f, headHeight > 0.1f ? headHeight * 1.3f : 2.2f);
            if (relY <= height + 0.4f)
            {
                if (t < bestT - 0.5f || (Mathf.Abs(t - bestT) <= 0.5f && distSqXZ < bestDistSqXZ))
                {
                    bestT = t;
                    bestDistSqXZ = distSqXZ;
                    bestUnit = unit;
                }
            }
        }
        return bestUnit ?? nearby;
    }
}
