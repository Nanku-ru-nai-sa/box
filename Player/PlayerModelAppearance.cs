using Godot;

/// <summary>
/// Applies the game's matte, non-metallic finish to imported player-model
/// materials without changing the source texture or other imported assets.
/// </summary>
public static class PlayerModelAppearance
{
    public static void ApplyMatte(Node root)
    {
        if (root == null)
            return;

        if (root is MeshInstance3D rootMesh)
            ApplyMatteToMesh(rootMesh);

        foreach (Node node in root.FindChildren("*", "MeshInstance3D", true, false))
        {
            if (node is MeshInstance3D mesh)
                ApplyMatteToMesh(mesh);
        }
    }

    private static void ApplyMatteToMesh(MeshInstance3D mesh)
    {
        if (mesh.MaterialOverride is StandardMaterial3D overrideMaterial)
        {
            var matteOverride = (StandardMaterial3D)overrideMaterial.Duplicate();
            SetMatteProperties(matteOverride);
            mesh.MaterialOverride = matteOverride;
        }

        if (mesh.Mesh == null)
            return;

        for (int surface = 0; surface < mesh.Mesh.GetSurfaceCount(); surface++)
        {
            if (mesh.GetActiveMaterial(surface) is not StandardMaterial3D source)
                continue;

            var matteMaterial = (StandardMaterial3D)source.Duplicate();
            SetMatteProperties(matteMaterial);
            mesh.SetSurfaceOverrideMaterial(surface, matteMaterial);
        }
    }

    private static void SetMatteProperties(StandardMaterial3D material)
    {
        // Keep the imported pixel texture intact while removing both the
        // direct-light specular highlight and environment reflection response.
        material.Metallic = 0f;
        material.Roughness = 1f;
        material.SpecularMode = BaseMaterial3D.SpecularModeEnum.Disabled;
        material.MetallicSpecular = 0f;
    }
}
