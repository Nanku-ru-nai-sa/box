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

    private const int SupportedSkinCount = 3;

    /// <summary>
    /// Returns the race-specific numbered texture path. Human textures live
    /// beside the Player model; other race textures live beside their NPC models.
    /// </summary>
    public static string GetSkinTexturePathForRace(string race, int skin)
    {
        string normalizedRace = NormalizeRace(race);
        string fileName = $"{normalizedRace.ToLowerInvariant()}_{skin}.png";

        return normalizedRace.Equals("Human", System.StringComparison.OrdinalIgnoreCase)
            ? $"res://Assets/Models/Player/{fileName}"
            : $"res://Assets/Models/Npc/{fileName}";
    }

    public static int[] GetAvailableSkinsForRace(string race)
    {
        var available = new System.Collections.Generic.List<int>();
        for (int skin = 0; skin < SupportedSkinCount; skin++)
        {
            if (ResourceLoader.Exists(GetSkinTexturePathForRace(race, skin)))
                available.Add(skin);
        }

        // Keep legacy/model-embedded appearances usable if no numbered PNG has
        // been supplied yet. The creator will still display the default 0 option.
        if (available.Count == 0)
            available.Add(0);

        return available.ToArray();
    }

    public static bool IsSkinAvailableForRace(string race, int skin)
    {
        return skin >= 0 &&
               skin < SupportedSkinCount &&
               ResourceLoader.Exists(GetSkinTexturePathForRace(race, skin));
    }

    public static int GetAvailableSkinOrDefault(string race, int requestedSkin)
    {
        if (IsSkinAvailableForRace(race, requestedSkin))
            return requestedSkin;

        if (IsSkinAvailableForRace(race, 0))
            return 0;

        int[] available = GetAvailableSkinsForRace(race);
        return available.Length > 0 ? available[0] : 0;
    }

    private static string NormalizeRace(string race)
    {
        switch ((race ?? "Human").Trim().ToLowerInvariant())
        {
            case "cat":
                return "Cat";
            case "bunny":
                return "Bunny";
            case "bear":
                return "Bear";
            default:
                return "Human";
        }
    }

    /// <summary>
    /// Replaces the imported model's single shared race-atlas texture while
    /// retaining each mesh's existing UVs, material settings, and pixel filtering.
    /// </summary>
    public static bool ApplySkin(Node root, string race, int skin)
    {
        if (root == null || !GodotObject.IsInstanceValid(root))
            return false;

        int safeSkin = GetAvailableSkinOrDefault(race, skin);
        string texturePath = GetSkinTexturePathForRace(race, safeSkin);
        Texture2D skinTexture = GD.Load<Texture2D>(texturePath);
        if (skinTexture == null)
        {
            GD.PrintErr($"[PlayerModelAppearance] Could not load skin texture '{texturePath}'.");
            return false;
        }

        int updatedMeshes = 0;
        if (root is MeshInstance3D rootMesh && ApplySkinToMesh(rootMesh, skinTexture))
            updatedMeshes++;

        foreach (Node node in root.FindChildren("*", "MeshInstance3D", true, false))
        {
            if (node is MeshInstance3D mesh &&
                ApplySkinToMesh(mesh, skinTexture))
                updatedMeshes++;
        }

        if (updatedMeshes == 0)
        {
            GD.PrintErr(
                $"[PlayerModelAppearance] No textured mesh surfaces found for race '{race}'.");
            return false;
        }

        return true;
    }

    private static bool ApplySkinToMesh(MeshInstance3D mesh, Texture2D skinTexture)
    {
        if (mesh == null || !GodotObject.IsInstanceValid(mesh))
            return false;

        bool changed = false;

        if (mesh.MaterialOverride is StandardMaterial3D overrideMaterial &&
            overrideMaterial.AlbedoTexture != null)
        {
            var skinnedOverride = (StandardMaterial3D)overrideMaterial.Duplicate();
            skinnedOverride.AlbedoTexture = skinTexture;
            skinnedOverride.TextureFilter = BaseMaterial3D.TextureFilterEnum.Nearest;
            mesh.MaterialOverride = skinnedOverride;
            changed = true;
        }

        if (mesh.Mesh == null)
            return changed;

        for (int surface = 0; surface < mesh.Mesh.GetSurfaceCount(); surface++)
        {
            if (mesh.GetActiveMaterial(surface) is not StandardMaterial3D source ||
                source.AlbedoTexture == null)
                continue;

            var skinnedMaterial = (StandardMaterial3D)source.Duplicate();
            skinnedMaterial.AlbedoTexture = skinTexture;
            skinnedMaterial.TextureFilter = BaseMaterial3D.TextureFilterEnum.Nearest;
            mesh.SetSurfaceOverrideMaterial(surface, skinnedMaterial);
            changed = true;
        }

        return changed;
    }

    /// <summary>
    /// Normalizes a race model's visual height to the Bunny model. This keeps
    /// Human, Cat, Bear, and Bunny characters the same world-space size without
    /// changing their mesh proportions or animation hierarchy.
    /// </summary>
    public static void MatchBunnySize(Node3D model)
    {
        if (model == null || !GodotObject.IsInstanceValid(model))
            return;

        PackedScene bunnyScene = GD.Load<PackedScene>(GetModelPathForRace("Bunny"));
        if (bunnyScene == null)
            return;

        Node3D bunnyModel = bunnyScene.Instantiate<Node3D>();
        if (bunnyModel == null)
            return;

        float bunnyHeight = GetVisualHeight(bunnyModel) * Mathf.Abs(bunnyModel.Scale.Y);
        float modelHeight = GetVisualHeight(model) * Mathf.Abs(model.Scale.Y);
        bunnyModel.Free();

        if (bunnyHeight <= 0.001f || modelHeight <= 0.001f)
            return;

        float uniformScale = bunnyHeight / modelHeight;
        model.Scale *= uniformScale;
    }

    private static float GetVisualHeight(Node3D model)
    {
        float minY = float.PositiveInfinity;
        float maxY = float.NegativeInfinity;

        foreach (Node node in model.FindChildren("*", "MeshInstance3D", true, false))
        {
            if (node is not MeshInstance3D mesh || mesh.Mesh == null)
                continue;

            Transform3D meshToModel = Transform3D.Identity;
            Node current = mesh;
            while (current != null && current != model)
            {
                if (current is Node3D node3D)
                    meshToModel = node3D.Transform * meshToModel;
                current = current.GetParent();
            }

            Aabb bounds = mesh.GetAabb();
            for (int corner = 0; corner < 8; corner++)
            {
                Vector3 localCorner = bounds.Position + new Vector3(
                    (corner & 1) == 0 ? 0f : bounds.Size.X,
                    (corner & 2) == 0 ? 0f : bounds.Size.Y,
                    (corner & 4) == 0 ? 0f : bounds.Size.Z);
                float y = (meshToModel * localCorner).Y;
                minY = Mathf.Min(minY, y);
                maxY = Mathf.Max(maxY, y);
            }
        }

        return maxY - minY;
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
