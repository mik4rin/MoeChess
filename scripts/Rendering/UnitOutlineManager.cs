using System;
using System.Collections.Generic;
using Godot;

// Manages hover/drag silhouette outlines for structural unit meshes.
public static class UnitOutlineManager
{
    private const string OutlineShaderPath = "res://shaders/unit_silhouette_outline.gdshader";
    private static Shader _outlineShader;

    public static Shader OutlineShader
    {
        get
        {
            if (_outlineShader == null)
            {
                _outlineShader = GD.Load<Shader>(OutlineShaderPath);
            }
            return _outlineShader;
        }
    }

    // Collects structural meshes on a unit/avatar for a unified outline.
    public static void CollectSilhouetteMeshes(
        IReadOnlyList<MeshInstance3D> meshes,
        List<MeshInstance3D> outMeshes,
        ICollection<string> exclusions = null)
    {
        outMeshes.Clear();
        if (meshes == null || meshes.Count == 0) return;

        for (int i = 0; i < meshes.Count; i++)
        {
            MeshInstance3D mesh = meshes[i];
            if (!IsEligibleSilhouetteMesh(mesh, exclusions)) continue;
            outMeshes.Add(mesh);
        }

        if (outMeshes.Count == 0)
        {
            MeshInstance3D fallback = FindOutsideMesh(meshes, exclusions);
            if (fallback != null)
            {
                outMeshes.Add(fallback);
            }
        }
    }

    public static bool IsEligibleSilhouetteMesh(MeshInstance3D mesh, ICollection<string> exclusions = null)
    {
        if (mesh == null || !GodotObject.IsInstanceValid(mesh) || mesh.Mesh == null) return false;

        string name = mesh.Name.ToString();
        if (exclusions != null && exclusions.Contains(name)) return false;

        string lowerName = name.ToLowerInvariant();
        if (lowerName == "basering" || lowerName == "clickmarker" || lowerName == "strongestunitglowcircle"
            || SpecialEffect.IsDebugHitboxNode(mesh))
        {
            return false;
        }

        if (lowerName.Contains("eye") || lowerName.Contains("face") || lowerName.Contains("brow")
            || lowerName.Contains("mouth") || lowerName.Contains("tear") || lowerName.Contains("decal")
            || lowerName.Contains("glass") || lowerName.Contains("tip")
            || lowerName.Contains("aura") || lowerName.Contains("lightning")
            || lowerName.Contains("vfx") || lowerName.Contains("fx"))
        {
            return false;
        }

        if (HasExcludedMaterial(mesh)) return false;

        Aabb aabb = mesh.GetAabb();
        Vector3 size = aabb.Size;
        float vol = aabb.Volume;

        bool isFlatDecal = (size.X < 0.04f && (size.Y > 0.2f || size.Z > 0.2f))
            || (size.Y < 0.04f && (size.X > 0.2f || size.Z > 0.2f))
            || (size.Z < 0.04f && (size.X > 0.2f || size.Y > 0.2f));

        if (isFlatDecal || vol < 0.0005f) return false;

        return true;
    }

    // Finds the primary outer body/silhouette mesh among the unit's meshes.
    public static MeshInstance3D FindOutsideMesh(IReadOnlyList<MeshInstance3D> meshes, ICollection<string> exclusions = null)
    {
        if (meshes == null || meshes.Count == 0)
        {
            return null;
        }

        if (meshes.Count == 1)
        {
            MeshInstance3D single = meshes[0];
            if (single != null && GodotObject.IsInstanceValid(single) &&
                (exclusions == null || !exclusions.Contains(single.Name.ToString())))
            {
                return single;
            }
            return null;
        }

        MeshInstance3D bestCandidate = null;
        float maxScore = -1f;

        for (int i = 0; i < meshes.Count; i++)
        {
            MeshInstance3D mesh = meshes[i];
            if (!IsEligibleSilhouetteMesh(mesh, exclusions)) continue;

            string lowerName = mesh.Name.ToString().ToLowerInvariant();
            if (lowerName.Contains("wing") || lowerName.Contains("feather")
                || lowerName.Contains("weapon") || lowerName.Contains("sword")
                || lowerName.Contains("staff") || lowerName.Contains("wand"))
            {
                continue;
            }

            float score = GetMeshScore(mesh);
            if (score > maxScore)
            {
                maxScore = score;
                bestCandidate = mesh;
            }
        }

        if (bestCandidate != null)
        {
            return bestCandidate;
        }

        MeshInstance3D fallbackMesh = null;
        float fallbackMaxScore = -1f;
        for (int i = 0; i < meshes.Count; i++)
        {
            MeshInstance3D mesh = meshes[i];
            if (mesh == null || !GodotObject.IsInstanceValid(mesh)) continue;

            float score = GetMeshScore(mesh);
            if (score > fallbackMaxScore)
            {
                fallbackMaxScore = score;
                fallbackMesh = mesh;
            }
        }

        return fallbackMesh;
    }

    private static bool HasExcludedMaterial(MeshInstance3D mesh)
    {
        if (mesh.Mesh == null) return false;
        int surfaceCount = mesh.Mesh.GetSurfaceCount();
        for (int s = 0; s < surfaceCount; s++)
        {
            Material mat = mesh.GetSurfaceOverrideMaterial(s) ?? mesh.Mesh.SurfaceGetMaterial(s);
            if (mat != null)
            {
                string matName = (mat.ResourceName ?? "").ToLowerInvariant();
                if (matName.Contains("facewing") || matName.Contains("yumao")
                    || matName.Contains("aura") || matName.Contains("lightning")
                    || matName.Contains("vfx") || matName.Contains("fx"))
                {
                    return true;
                }
                if (mat is BaseMaterial3D bm && (bm.BlendMode != BaseMaterial3D.BlendModeEnum.Mix || bm.ShadingMode == BaseMaterial3D.ShadingModeEnum.Unshaded))
                {
                    return true;
                }
            }
        }
        return false;
    }

    private static float GetMeshScore(MeshInstance3D mesh)
    {
        if (mesh == null || !GodotObject.IsInstanceValid(mesh)) return -1f;
        Aabb aabb = mesh.GetAabb();
        return aabb.Volume > 0.0001f ? aabb.Volume : aabb.Size.LengthSquared();
    }

    public static void ConfigureMaterial(ref ShaderMaterial material, Color color, float thickness, float depthThreshold)
    {
        Shader shader = OutlineShader;
        if (material == null)
        {
            material = new ShaderMaterial { Shader = shader };
        }
        else if (material.Shader == null)
        {
            material.Shader = shader;
        }

        material.SetShaderParameter("outline_color", color);
        material.SetShaderParameter("outline_thickness", thickness);
        material.SetShaderParameter("depth_threshold", depthThreshold);
    }

    public static void ApplyOutline(MeshInstance3D outsideMesh, ShaderMaterial material)
    {
        if (outsideMesh == null || !GodotObject.IsInstanceValid(outsideMesh))
        {
            return;
        }

        outsideMesh.MaterialOverlay = material;
    }

    public static void ApplyOutlineToMeshes(IReadOnlyList<MeshInstance3D> silhouetteMeshes, ShaderMaterial material)
    {
        if (silhouetteMeshes == null) return;
        for (int i = 0; i < silhouetteMeshes.Count; i++)
        {
            var mesh = silhouetteMeshes[i];
            if (mesh != null && GodotObject.IsInstanceValid(mesh))
            {
                mesh.MaterialOverlay = material;
            }
        }
    }

    public static void ClearOutline(MeshInstance3D outsideMesh)
    {
        if (outsideMesh != null && GodotObject.IsInstanceValid(outsideMesh))
        {
            outsideMesh.MaterialOverlay = null;
        }
    }

    public static void ClearOutlineFromMeshes(IReadOnlyList<MeshInstance3D> silhouetteMeshes)
    {
        if (silhouetteMeshes == null) return;
        for (int i = 0; i < silhouetteMeshes.Count; i++)
        {
            var mesh = silhouetteMeshes[i];
            if (mesh != null && GodotObject.IsInstanceValid(mesh))
            {
                mesh.MaterialOverlay = null;
            }
        }
    }
}
