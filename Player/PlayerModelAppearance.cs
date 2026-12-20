using Godot;

/// <summary>
/// Applies the game's matte, non-metallic finish to imported player-model
/// materials without changing the source texture or other imported assets.
/// </summary>
public static class PlayerModelAppearance
{
    public const string HumanModelPath = "res://Assets/Models/Player/human.gltf";

    /// <summary>
    /// Gets the lightweight player model associated with a character's saved race.
    /// Older/unknown race values safely default to Human.
    /// </summary>
    public static string GetModelPathForRace(string race)
    {
        switch ((race ?? "Human").Trim().ToLowerInvariant())
        {
            case "cat":
                return "res://Assets/Models/Npc/cat.gltf";
            case "bear":
                return "res://Assets/Models/Npc/bear.gltf";
            case "bunny":
                return "res://Assets/Models/Npc/bunny.gltf";
            default:
                return HumanModelPath;
        }
    }

    public static PackedScene LoadModelForRace(string race)
    {
        string modelPath = GetModelPathForRace(race);
        PackedScene scene = GD.Load<PackedScene>(modelPath);
        if (scene == null && modelPath != HumanModelPath)
        {
            GD.PrintErr($"[PlayerModelAppearance] Could not load race model '{modelPath}'. Falling back to Human.");
            scene = GD.Load<PackedScene>(HumanModelPath);
        }

        return scene;
    }

    /// <summary>
    /// Reparents both race ear meshes to the head-look pivot. Ear meshes may
    /// have different GLTF parents, so their centres are compared in model space.
    /// </summary>
    public static void AttachRaceEarsToHeadPivot(
        Node3D playerParts, Node3D headNode, Node3D headPivot)
    {
        if (playerParts == null || headNode == null || headPivot == null)
            return;

        // GLTF permits several nodes to share the name "mesh". Godot makes
        // those names unique during import (mesh, mesh2, ...), so checking for
        // the literal name "mesh" silently missed most Cat/Bear/Bunny ear
        // pieces. In these race models, the ears are the only MeshInstance3D
        // children of the player group that are not one of the named body,
        // limb, head, or face parts. Gather them before reparenting so moving
        // one cannot affect the search for the others.
        var corePartNames = new System.Collections.Generic.HashSet<string>(
            System.StringComparer.OrdinalIgnoreCase)
        {
            "body",
            "right leg", "lower right leg",
            "left leg", "lower left leg",
            "left arm", "left bicep", "left hand",
            "right arm", "right bicep", "right hand",
            "right eye", "right pupil",
            "left pupil", "left eye",
            "head"
        };

        var earMeshes = new System.Collections.Generic.List<MeshInstance3D>();
        foreach (Node node in playerParts.FindChildren("*", "MeshInstance3D", true, false))
        {
            if (node is not MeshInstance3D mesh || mesh == headNode)
                continue;

            string partName = mesh.Name.ToString();
            if (corePartNames.Contains(partName))
                continue;

            // Only attach actual geometry; empty helper nodes are not ears.
            if (mesh.Mesh != null)
                earMeshes.Add(mesh);
        }

        foreach (MeshInstance3D earMesh in earMeshes)
        {
            if (!GodotObject.IsInstanceValid(earMesh))
                continue;

            earMesh.Owner = null;
            earMesh.Reparent(headPivot, true);

            // Keep the ear surface just in front of the head mesh.
            // One model pixel prevents the head from hiding the ear bases.
            earMesh.GlobalPosition += headPivot.GlobalBasis * new Vector3(0f, 0f, -1f / 16f);
        }

        GD.Print($"[PlayerModelAppearance] Attached {earMeshes.Count} race ear mesh part(s) to head pivot.");
    }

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
