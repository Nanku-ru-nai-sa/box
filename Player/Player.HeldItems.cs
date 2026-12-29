using Godot;
using System;
using System.Collections.Generic;
using System.IO;
using System.Text.Json;

/// <summary>
/// Builds the selected hotbar item as a small 3D object attached to the
/// lower right arm. Blocks use the same 4x4-pixel cropped cube as world drops.
/// Other items use their complete inventory/item texture on a thin 3D prism.
/// </summary>
public partial class Player : CharacterBody3D
{
    private const string HeldItemTextureRoot = "res://Assets/Textures/Items";
    private const int HeldDropPixels = 4;
    private const int HeldBlockPixels = 2;
    private const float PixelWorldSize = 1f / 16f;
    // Standard held items retain their original scale. Only authored custom
    // models are reduced at the final MeshInstance transform.
    private const float HeldItemScale = 1f;

    private Transform3D _gunRestTransform;
    private Node3D _heldItemRoot;
    private MeshInstance3D _heldItemMesh;
    private string _heldVisualItemId = "";
    private float _heldItemAnchorY = 0f;
    private float _heldItemFrontZ = -0.08f;

    private void EnsureHeldItemRoot()
    {
        // Attach to the animated lower right arm, not the hand tip. This lets
        // the item sit just above the bottom edge of the forearm and follow
        // elbow movement naturally.
        Node3D forearmPivot = _rightForearmParts.Count > 0
            ? _rightForearmParts[0].Node
            : null;

        if (forearmPivot == null || !GodotObject.IsInstanceValid(forearmPivot))
            return;

        if (_heldItemRoot != null && GodotObject.IsInstanceValid(_heldItemRoot))
        {
            if (_heldItemRoot.GetParent() != forearmPivot)
                _heldItemRoot.Reparent(forearmPivot, false);
            return;
        }

        _heldItemRoot = new Node3D { Name = "HeldItemRoot" };
        forearmPivot.AddChild(_heldItemRoot);
        PositionHeldItemAtForearmBottom(forearmPivot);
    }

    private void PositionHeldItemAtForearmBottom(Node3D forearmPivot)
    {
        // Find the visible lower-arm mesh bounds in the forearm pivot's local
        // space, then anchor the held object one texture pixel above its base.
        bool found = false;
        Vector3 min = new Vector3(float.MaxValue, float.MaxValue, float.MaxValue);
        Vector3 max = new Vector3(float.MinValue, float.MinValue, float.MinValue);

        // Anchor from the actual hand mesh, not the full forearm. Using the
        // forearm's lowest bound can put small plant sprites visually halfway
        // up the arm when the imported hand mesh has a different origin.
        if (_rightHand != null && GodotObject.IsInstanceValid(_rightHand))
            CollectHeldArmBounds(_rightHand, forearmPivot, ref found, ref min, ref max);
        else
            CollectHeldArmBounds(forearmPivot, forearmPivot, ref found, ref min, ref max);

        float bottomY = found ? min.Y : -0.18f;
        float frontZ = found ? min.Z - PixelWorldSize : -0.08f;

        _heldItemAnchorY = bottomY + PixelWorldSize;
        _heldItemFrontZ = frontZ;
        // Always derive the hand position from the arm anchor. Never add
        // offsets to the previous item's position, or item switches drift.
        _heldItemRoot.Position = new Vector3(
            -PixelWorldSize * 1.5f,
            _heldItemAnchorY,
            _heldItemFrontZ
        );
        _heldItemRoot.Rotation = Vector3.Zero;
    }

    private void CollectHeldArmBounds(
        Node current,
        Node3D localSpace,
        ref bool found,
        ref Vector3 min,
        ref Vector3 max)
    {
        if (current is MeshInstance3D meshInstance && meshInstance.Mesh != null)
        {
            Aabb aabb = meshInstance.GetAabb();
            for (int i = 0; i < 8; i++)
            {
                Vector3 corner = new Vector3(
                    (i & 1) == 0 ? aabb.Position.X : aabb.End.X,
                    (i & 2) == 0 ? aabb.Position.Y : aabb.End.Y,
                    (i & 4) == 0 ? aabb.Position.Z : aabb.End.Z
                );
                Vector3 point = localSpace.ToLocal(meshInstance.ToGlobal(corner));
                min = new Vector3(
                    Mathf.Min(min.X, point.X),
                    Mathf.Min(min.Y, point.Y),
                    Mathf.Min(min.Z, point.Z));
                max = new Vector3(
                    Mathf.Max(max.X, point.X),
                    Mathf.Max(max.Y, point.Y),
                    Mathf.Max(max.Z, point.Z));
                found = true;
            }
        }

        foreach (Node child in current.GetChildren())
            CollectHeldArmBounds(child, localSpace, ref found, ref min, ref max);
    }

    private void UpdateHeldItemVisual()
    {
        EnsureHeldItemRoot();
        if (_heldItemRoot == null)
            return;

        InventorySlot slot = _inventory?.Slots != null &&
            MainInvSize + _selectedSlot < _inventory.Slots.Length
                ? _inventory.Slots[MainInvSize + _selectedSlot]
                : null;

        string itemId = slot == null || slot.IsEmpty ? "" : slot.ItemId;
        if (itemId == _heldVisualItemId &&
            _heldItemMesh != null &&
            GodotObject.IsInstanceValid(_heldItemMesh))
            return;

        _heldVisualItemId = itemId;

        // Reset to the same hand anchor every time the selected item changes.
        _heldItemRoot.Position = new Vector3(
            -PixelWorldSize * 1.5f,
            _heldItemAnchorY,
            _heldItemFrontZ
        );
        _heldItemRoot.Rotation = Vector3.Zero;

        foreach (Node child in _heldItemRoot.GetChildren())
        {
            _heldItemRoot.RemoveChild(child);
            child.QueueFree();
        }
        _heldItemMesh = null;

        if (string.IsNullOrEmpty(itemId))
            return;

        ItemResource item = ItemRegistry.Instance?.GetItem(itemId);
        if (item == null)
            return;

        BlockResource heldBlock = !string.IsNullOrEmpty(item.PlacesBlockId)
            ? BlockRegistry.Instance?.GetBlock(item.PlacesBlockId)
            : null;

        // Cross plants (including all saplings), flat plants and thin ground
        // items use their regular inventory sprite in the hand, never their
        // planted/world block model.
        bool isBeefaloGrass = string.Equals(
            itemId, "beefalo_grass", StringComparison.OrdinalIgnoreCase);
        bool isPlantItem = isBeefaloGrass || (heldBlock != null &&
            (heldBlock.IsCross || heldBlock.IsFlatGround || heldBlock.IsThinItem));
        // The door's hand-held appearance should be its dedicated
        // inventory artwork, not the oversized two-block world model.
        bool isInventorySpriteItem = itemId == "oak_door";
        bool isKindling = CampfireUtils.IsKindlingBlockId(
            !string.IsNullOrEmpty(item.PlacesBlockId) ? item.PlacesBlockId : itemId);
        bool isTorch = string.Equals(itemId, "torch", StringComparison.OrdinalIgnoreCase) ||
                       string.Equals(item.PlacesBlockId, "torch", StringComparison.OrdinalIgnoreCase);
        bool isLogBlock = heldBlock?.IsAxisOrientedLog == true;
        bool isLadder = string.Equals(
            heldBlock?.BlockId, "ladder", StringComparison.OrdinalIgnoreCase);
        bool shrinkHeldQuarter = isKindling || isLogBlock || isLadder;
        bool isBlock = heldBlock != null && !isPlantItem && !isInventorySpriteItem;
        bool isFullHeldBlock = isBlock && heldBlock.IsSolid && !heldBlock.IsCustomShape;

        Texture2D texture = null;
        Mesh mesh = null;
        float objectHeight = 0f;
        bool isCustomShapeHeld = false;
        bool usesAuthoredModel = false;

        if (itemId == "pistol" || itemId == "smg")
        {
            texture = item.Icon;
            mesh = BuildHeldCustomModelMesh($"res://Assets/Models/Custom/guns/{itemId}.json", out objectHeight);
            usesAuthoredModel = mesh != null;
            _heldItemRoot.Position = new Vector3(0f, _heldItemAnchorY - 2f * PixelWorldSize, _heldItemFrontZ);
        }
        else if (heldBlock?.IsFence == true)
        {
            texture = heldBlock.TextureSide ?? heldBlock.TextureTop;
            mesh = BuildHeldFenceMesh();
            objectHeight = 1f;
            isCustomShapeHeld = true;
            _heldItemRoot.Position = new Vector3(0f,
                _heldItemAnchorY - 6f * PixelWorldSize, _heldItemFrontZ);
        }
        else if (isBlock)
        {
            BlockResource block = heldBlock;
            Texture2D source = block?.TextureSide ?? block?.TextureTop ?? GetItemIcon(itemId);
            bool useCustomShape = block != null && block.IsCustomShape;
            isCustomShapeHeld = useCustomShape || isKindling;

            // World custom shapes crop the side texture to the model's actual
            // width (2/4/8 pixels) instead of stretching the whole 16px face.
            // Recreate that same centre crop for the held version.
            if (isKindling)
            {
                texture = BuildHeldKindlingTexture(block);
                mesh = BuildHeldKindlingMesh();
                objectHeight = 8f * PixelWorldSize;
                // Match main's held kindling grip: anchor it eight pixels
                // below the hand reference without adding forward drift.
                _heldItemRoot.Position = new Vector3(
                    0f,
                    _heldItemAnchorY - PixelWorldSize * 7f,
                    _heldItemFrontZ);
            }
            else if (useCustomShape)
            {
                if (!string.IsNullOrWhiteSpace(block.CustomModelPath))
                {
                    // The placed ladder is pixel-extruded from its actual
                    // alpha mask; use the same per-pixel prisms in the hand.
                    // Other JSON custom models reuse their authored cuboids
                    // and per-face UVs, including all perk vending machines.
                    texture = source;
                    if (string.Equals(block.BlockId, "ladder", StringComparison.OrdinalIgnoreCase))
                    {
                        mesh = BuildHeldLadderMesh(source);
                        objectHeight = 1f;
                    }
                    else
                    {
                        bool isPerkMachine =
                            string.Equals(block.BlockId, "juggernog", StringComparison.OrdinalIgnoreCase) ||
                            block.BlockId.EndsWith("_machine", StringComparison.OrdinalIgnoreCase);
                        mesh = BuildHeldCustomModelMesh(
                            block.CustomModelPath, out objectHeight, isPerkMachine);
                    }

                    usesAuthoredModel = mesh != null;
                }
                else if (block.CustomShapeUseExplicitUVs)
                {
                    Vector4 sideUv = block.CustomShapeSideUV;
                    texture = CropHeldTextureRegion(
                        source, sideUv.X, sideUv.Y, sideUv.Z, sideUv.W);
                }
                else
                {
                    int cropWidth = block.CustomShapeUseFullSideTexture
                        ? (source?.GetWidth() ?? 16)
                        : Mathf.Clamp(
                            Mathf.RoundToInt(Mathf.Min(block.CustomShapeSize.X, block.CustomShapeSize.Z) * 16f),
                            1, 16);
                    int cropHeight = Mathf.Clamp(
                        Mathf.RoundToInt(block.CustomShapeSize.Y * 16f),
                        1, 16);
                    // Match world UVs: horizontal centre crop, with the
                    // first model-height rows retained for vertical cropping.
                    texture = CropHeldTextureRegion(
                        source, 0.5f - cropWidth / 32f, 0f,
                        0.5f + cropWidth / 32f, cropHeight / 16f);
                }
            }
            else
            {
                texture = CropHeldTextureCenter(source, HeldBlockPixels, HeldBlockPixels);
            }

            if (!isKindling)
            {
                Vector3 heldSize = useCustomShape
                    ? block.CustomShapeSize
                    : new Vector3(HeldBlockPixels, HeldBlockPixels, HeldBlockPixels) * PixelWorldSize;

                // Reuse the block's registered dimensions so narrow bamboo,
                // twig, tiny-log and small-log models keep their real silhouette
                // in the player's hand instead of becoming generic 2px cubes.
                if (!usesAuthoredModel)
                {
                    mesh = BuildHeldBlockMesh(heldSize);
                    objectHeight = heldSize.Y;
                }
                else
                {
                    objectHeight = Mathf.Max(objectHeight, 0.001f);
                }
                // Custom block models sit eight pixels farther down the lower
                // arm so they are gripped at the hand instead of floating near
                // the elbow. Standard 2px blocks keep their established offset.
                // Legacy custom shapes keep main's eight-pixel grip offset.
                // Newly authored models retain their specific grip correction.
                float customShapeHandLowering = usesAuthoredModel
                    ? (isLadder ? 10f : 4f)
                    : 8f;
                float customShapeHandForwardOffset = usesAuthoredModel
                    ? (isLadder ? 1f : 2f)
                    : 0f;
                _heldItemRoot.Position = new Vector3(
                    useCustomShape ? 0f : _heldItemRoot.Position.X,
                    _heldItemAnchorY - PixelWorldSize *
                        (useCustomShape ? customShapeHandLowering : 0.5f),
                    _heldItemFrontZ + PixelWorldSize * customShapeHandForwardOffset);
            }
        }
        else
        {
            // Lower ordinary tools/items three additional pixels so the
            // model reaches the very end of the hand, and move it one pixel
            // farther forward, away from the forearm/body.
            // Shift ordinary held items 1.5 pixels to the player's right.
            // Keep their existing forward depth and vertical placement.
            // Restore main's held-tool/item position. Torch keeps its
            // dedicated correction so its newer upright hand model is preserved.
            bool isToolItem = !string.IsNullOrWhiteSpace(item.ToolType);
            float itemVerticalOffset = isTorch ? 3f : (isToolItem ? 9f : 7f);
            float itemForwardOffset = isTorch
                ? (isPlantItem ? 1f : -2f)
                : (isPlantItem ? 5f : 1f);
            _heldItemRoot.Position = new Vector3(
                0f,
                _heldItemAnchorY - PixelWorldSize * itemVerticalOffset,
                _heldItemFrontZ - PixelWorldSize * itemForwardOffset
            );

            texture = isInventorySpriteItem
                ? (item.Icon ?? GetItemIcon(itemId))
                : FindHeldItemTexture(itemId) ?? GetItemIcon(itemId);
            if (texture == null)
                return;

            // Keep the full 16x16 item image on a thin one-pixel-deep prism.
            // Its front and back faces show the full icon; transparent pixels
            // are alpha-scissored so the silhouette stays pixel-art sharp.
            // One source-art pixel equals one world pixel (1/16 block).
            // A 16x16 icon therefore becomes a true 16x16x1-pixel model,
            // rather than the previous 8x8x1-pixel, squashed version.
            float width = texture.GetWidth() * PixelWorldSize;
            float height = texture.GetHeight() * PixelWorldSize;
            float depth = PixelWorldSize;
            mesh = BuildHeldVoxelSprite(texture, width, height, depth);
            objectHeight = height;
        }

        if (texture == null || mesh == null)
            return;

        var material = new StandardMaterial3D
        {
            AlbedoTexture = texture,
            TextureFilter = BaseMaterial3D.TextureFilterEnum.Nearest,
            Transparency = BaseMaterial3D.TransparencyEnum.AlphaScissor,
            AlphaScissorThreshold = 0.5f,
            Roughness = 1f,
            CullMode = BaseMaterial3D.CullModeEnum.Disabled
        };

        _heldItemMesh = new MeshInstance3D
        {
            Name = isBlock ? "HeldBlockModel" : "HeldItemModel",
            Mesh = mesh,
            MaterialOverride = material,
            Position = isFullHeldBlock
                ? new Vector3(0f, 0.0625f, 0f)
                : itemId == "death_cross"
                    ? item.HeldModelPosition
                : !isBlock && usesAuthoredModel &&
                  (itemId == "pistol" || itemId == "smg")
                    ? item.HeldModelPosition
                    : new Vector3(0f, objectHeight * 0.5f, 0f),
            Scale = isFullHeldBlock
                ? new Vector3(1f, 1f, 1f)
                : itemId == "death_cross"
                    ? item.HeldModelScale
                    : Vector3.One * HeldItemScale * (shrinkHeldQuarter ? 0.25f : 1f),
            // Turn the extruded pixel-art item inward by 90 degrees so its
            // narrow side faces the camera, like a held Minecraft tool,
            // rather than presenting the broad face like food.
            // Turn the item inward 90 degrees, then flip its pixel art 180 degrees
            // so the icon is upright from the player's first-person view.
            // Pitch the held object 45 degrees upward/back toward the player.
            // Keep the block's existing held angle. Restore only the ordinary
            // item PNG to its earlier upright, inward-facing orientation.
            RotationDegrees = isFullHeldBlock
                ? new Vector3(-5.0496f, 0f, 0f)
                : itemId == "death_cross"
                    ? item.HeldModelRotationDegrees
                : !isBlock && usesAuthoredModel
                    ? item.HeldModelRotationDegrees
                    : isTorch || isLogBlock
                ? new Vector3(90f, 90f, 270f)
                : isKindling
                    ? new Vector3(-90f, 90f, 90f)
                : isCustomShapeHeld
                    ? new Vector3(-90f, 90f, 45f)
                : isBlock
                    ? new Vector3(45f, 0f, 0f)
                    : isPlantItem
                        ? new Vector3(0f, 270f, 450f)
                        : new Vector3(0f, 270f, 405f)
        };
        _heldItemRoot.AddChild(_heldItemMesh);
        // Full-cube blocks use the shared authored hand pose consistently;
        // a stale per-item tuner entry must not override this standard pose.
        if (!isFullHeldBlock &&
            _tunerTransforms.TryGetValue(itemId, out Transform3D tunedTransform))
            _heldItemMesh.Transform = tunedTransform;
        _gunRestTransform = _heldItemMesh.Transform;
    }

    private void AimHeldGunAtCrosshair()
    {
        if (_tunerMode != 0 ||
            _heldItemMesh == null || !GodotObject.IsInstanceValid(_heldItemMesh) ||
            _heldItemRoot == null ||
            (_heldVisualItemId != "pistol" && _heldVisualItemId != "smg"))
            return;

        Transform3D rest = _gunRestTransform;
        if (_isReloadingGun && _cameraMode == 0)
        {
            float progress = _gunReloadDuration <= 0f ? 1f :
                Mathf.Clamp(_gunReloadElapsed / _gunReloadDuration, 0f, 1f);
            float bump = Mathf.Sin(progress * Mathf.Pi);
            rest.Basis = rest.Basis.Rotated(Vector3.Forward, Mathf.DegToRad(76f * bump));
            rest.Origin += new Vector3(-0.045f * bump, -0.018f * bump, 0.012f * bump);
            _heldItemMesh.Transform = rest;
            return;
        }

        if (_cameraMode == 0 && _playerCamera?.GetCamera() is Camera3D camera)
        {
            Vector2 center = GetViewport().GetVisibleRect().Size * 0.5f;
            Vector3 rayOrigin = camera.ProjectRayOrigin(center);
            Vector3 rayDirection = camera.ProjectRayNormal(center);
            Vector3 target = rayOrigin + rayDirection * 32f;
            Vector3 localTarget = _heldItemRoot.ToLocal(target);
            Vector3 desired = (localTarget - rest.Origin).Normalized();
            Vector3 forward = (rest.Basis * Vector3.Forward).Normalized();
            if (!desired.IsZeroApprox() && !forward.IsZeroApprox())
            {
                Quaternion correction = new Quaternion(forward, desired);
                rest.Basis = new Basis(correction) * rest.Basis;
            }
        }

        // Compose offsets from the saved rest pose every frame. A new shot
        // resets the recoil envelope instead of stacking another tween.
        rest.Origin += _gunRecoilPositionOffset;
        rest.Basis = rest.Basis.Rotated(Vector3.Right, Mathf.DegToRad(_gunRecoilRotationOffset.X));
        rest.Basis = rest.Basis.Rotated(Vector3.Up, Mathf.DegToRad(_gunRecoilRotationOffset.Y));
        rest.Basis = rest.Basis.Rotated(Vector3.Forward, Mathf.DegToRad(_gunRecoilRotationOffset.Z));
        _heldItemMesh.Transform = rest;
    }

    private enum HeldModelFace
    {
        Top, Bottom, North, South, East, West
    }

    // Mirrors the placed ladder renderer: each opaque texture pixel becomes
    // a one-pixel-deep prism, with only exposed edge faces emitted.
    private Mesh BuildHeldLadderMesh(Texture2D texture)
    {
        if (texture == null)
            return null;

        Image image = texture.GetImage();
        if (image == null || image.IsEmpty())
            return null;
        image.Convert(Image.Format.Rgba8);
        if (image.GetWidth() < 16 || image.GetHeight() < 16)
            return null;

        bool[,] opaque = new bool[16, 16];
        bool hasPixels = false;
        for (int py = 0; py < 16; py++)
        for (int px = 0; px < 16; px++)
        {
            opaque[px, py] = image.GetPixel(px, py).A > 0.1f;
            hasPixels |= opaque[px, py];
        }
        if (!hasPixels)
            return null;

        const float pixel = 1f / 16f;
        const float depth = 1f / 16f;
        float z0 = 1f - depth - 0.5f;

        var st = new SurfaceTool();
        st.Begin(Mesh.PrimitiveType.Triangles);

        for (int py = 0; py < 16; py++)
        for (int px = 0; px < 16; px++)
        {
            if (!opaque[px, py])
                continue;

            float x0 = px * pixel - 0.5f;
            float y0 = 1f - (py + 1) * pixel - 0.5f;
            Vector4 pixelUv = new(px, py, px + 1, py + 1);

            void AddPixelFace(HeldModelFace face)
            {
                Vector3[] vertices = GetHeldModelFaceVertices(
                    x0, y0, z0, pixel, pixel, depth, face);
                AddHeldModelQuad(st, vertices, pixelUv, 0);
            }

            // Both broad faces are always visible. Side faces are emitted
            // only around transparent pixels, matching the world mesh.
            AddPixelFace(HeldModelFace.North);
            AddPixelFace(HeldModelFace.South);

            if (py == 0 || !opaque[px, py - 1])
                AddPixelFace(HeldModelFace.Top);
            if (py == 15 || !opaque[px, py + 1])
                AddPixelFace(HeldModelFace.Bottom);
            if (px == 0 || !opaque[px - 1, py])
                AddPixelFace(HeldModelFace.West);
            if (px == 15 || !opaque[px + 1, py])
                AddPixelFace(HeldModelFace.East);
        }

        st.GenerateNormals();
        return st.Commit();
    }

    // Reads the same Blockbench cuboids and face UVs used by Chunk.cs.
    // Model coordinates are centered around the hand item's origin so the
    // regular held-item transform can shrink the entire model uniformly.
    private Mesh BuildHeldCustomModelMesh(
        string modelPath, out float modelHeight, bool reverseEastWestFaces = false)
    {
        modelHeight = 0f;
        if (string.IsNullOrWhiteSpace(modelPath) ||
            !Godot.FileAccess.FileExists(modelPath))
            return null;

        try
        {
            using var file = Godot.FileAccess.Open(
                modelPath, Godot.FileAccess.ModeFlags.Read);
            if (file == null)
                return null;

            using JsonDocument document = JsonDocument.Parse(file.GetAsText());
            if (!document.RootElement.TryGetProperty("elements", out JsonElement array) ||
                array.ValueKind != JsonValueKind.Array)
                return null;

            var elements = new List<(Vector3 From, Vector3 To, JsonElement Faces)>();
            float minY = float.MaxValue;
            float maxY = float.MinValue;

            foreach (JsonElement element in array.EnumerateArray())
            {
                if (!element.TryGetProperty("from", out JsonElement from) ||
                    !element.TryGetProperty("to", out JsonElement to) ||
                    from.ValueKind != JsonValueKind.Array ||
                    to.ValueKind != JsonValueKind.Array ||
                    from.GetArrayLength() < 3 ||
                    to.GetArrayLength() < 3 ||
                    !element.TryGetProperty("faces", out JsonElement faces) ||
                    faces.ValueKind != JsonValueKind.Object)
                    continue;

                Vector3 fromVector = new(
                    from[0].GetSingle(), from[1].GetSingle(), from[2].GetSingle());
                Vector3 toVector = new(
                    to[0].GetSingle(), to[1].GetSingle(), to[2].GetSingle());

                minY = Mathf.Min(minY, fromVector.Y);
                maxY = Mathf.Max(maxY, toVector.Y);
                elements.Add((fromVector, toVector, faces));
            }

            if (elements.Count == 0 || maxY <= minY)
                return null;

            modelHeight = (maxY - minY) / 16f;
            float verticalCenter = (maxY + minY) * 0.5f;

            var st = new SurfaceTool();
            st.Begin(Mesh.PrimitiveType.Triangles);

            foreach (var element in elements)
            {
                float x0 = element.From.X / 16f - 0.5f;
                float y0 = (element.From.Y - verticalCenter) / 16f;
                float z0 = element.From.Z / 16f - 0.5f;
                float sx = (element.To.X - element.From.X) / 16f;
                float sy = (element.To.Y - element.From.Y) / 16f;
                float sz = (element.To.Z - element.From.Z) / 16f;

                foreach (JsonProperty faceProperty in element.Faces.EnumerateObject())
                {
                    HeldModelFace direction;
                    switch (faceProperty.Name.ToLowerInvariant())
                    {
                        case "up": direction = HeldModelFace.Top; break;
                        case "down": direction = HeldModelFace.Bottom; break;
                        case "north": direction = HeldModelFace.North; break;
                        case "south": direction = HeldModelFace.South; break;
                        case "east": direction = HeldModelFace.East; break;
                        case "west": direction = HeldModelFace.West; break;
                        default: continue;
                    }

                    if (reverseEastWestFaces)
                    {
                        direction = direction switch
                        {
                            HeldModelFace.East => HeldModelFace.West,
                            HeldModelFace.West => HeldModelFace.East,
                            _ => direction
                        };
                    }

                    JsonElement faceData = faceProperty.Value;
                    if (!faceData.TryGetProperty("uv", out JsonElement uv) ||
                        uv.ValueKind != JsonValueKind.Array ||
                        uv.GetArrayLength() < 4)
                        continue;

                    Vector4 pixelUv = new(
                        uv[0].GetSingle(), uv[1].GetSingle(),
                        uv[2].GetSingle(), uv[3].GetSingle());
                    int rotation = faceData.TryGetProperty("rotation", out JsonElement rotationElement)
                        ? rotationElement.GetInt32()
                        : 0;

                    Vector3[] vertices = GetHeldModelFaceVertices(
                        x0, y0, z0, sx, sy, sz, direction);
                    AddHeldModelQuad(st, vertices, pixelUv, rotation);
                }
            }

            st.GenerateNormals();
            return st.Commit();
        }
        catch (Exception e)
        {
            GD.PrintErr($"[Player] Could not build held custom model '{modelPath}': {e.Message}");
            modelHeight = 0f;
            return null;
        }
    }

    private static Vector3[] GetHeldModelFaceVertices(
        float x, float y, float z,
        float width, float height, float depth,
        HeldModelFace face)
    {
        float x2 = x + width;
        float y2 = y + height;
        float z2 = z + depth;

        return face switch
        {
            HeldModelFace.Top => new Vector3[]
            {
                new(x, y2, z), new(x2, y2, z),
                new(x2, y2, z2), new(x, y2, z2)
            },
            HeldModelFace.Bottom => new Vector3[]
            {
                new(x, y, z2), new(x2, y, z2),
                new(x2, y, z), new(x, y, z)
            },
            HeldModelFace.North => new Vector3[]
            {
                new(x, y, z), new(x2, y, z),
                new(x2, y2, z), new(x, y2, z)
            },
            HeldModelFace.South => new Vector3[]
            {
                new(x2, y, z2), new(x, y, z2),
                new(x, y2, z2), new(x2, y2, z2)
            },
            HeldModelFace.East => new Vector3[]
            {
                new(x2, y, z), new(x2, y, z2),
                new(x2, y2, z2), new(x2, y2, z)
            },
            HeldModelFace.West => new Vector3[]
            {
                new(x, y, z2), new(x, y, z),
                new(x, y2, z), new(x, y2, z2)
            },
            _ => new Vector3[4]
        };
    }

    private static void AddHeldModelQuad(
        SurfaceTool surface,
        Vector3[] vertices,
        Vector4 pixelUv,
        int rotationDegrees)
    {
        float u1 = pixelUv.X / 16f;
        float u2 = pixelUv.Z / 16f;
        float v1 = pixelUv.Y / 16f;
        float v2 = pixelUv.W / 16f;

        float uMin = Mathf.Min(u1, u2);
        float uMax = Mathf.Max(u1, u2);
        float vMin = Mathf.Min(v1, v2);
        float vMax = Mathf.Max(v1, v2);

        Vector2[] uvs =
        {
            new(uMin, vMax),
            new(uMax, vMax),
            new(uMax, vMin),
            new(uMin, vMin)
        };

        if (u2 < u1)
            for (int i = 0; i < uvs.Length; i++)
                uvs[i].X = uMin + uMax - uvs[i].X;
        if (v2 < v1)
            for (int i = 0; i < uvs.Length; i++)
                uvs[i].Y = vMin + vMax - uvs[i].Y;

        int turns = ((rotationDegrees / 90) % 4 + 4) % 4;
        if (turns > 0)
        {
            Vector2[] originalUvs = (Vector2[])uvs.Clone();
            for (int i = 0; i < uvs.Length; i++)
                uvs[i] = originalUvs[(i + turns) % 4];
        }

        surface.SetUV(uvs[0]); surface.AddVertex(vertices[0]);
        surface.SetUV(uvs[1]); surface.AddVertex(vertices[1]);
        surface.SetUV(uvs[2]); surface.AddVertex(vertices[2]);
        surface.SetUV(uvs[0]); surface.AddVertex(vertices[0]);
        surface.SetUV(uvs[2]); surface.AddVertex(vertices[2]);
        surface.SetUV(uvs[3]); surface.AddVertex(vertices[3]);
    }

    private Texture2D FindHeldItemTexture(string itemId)
    {
        string bambooPath = $"{HeldItemTextureRoot}/stick/{itemId}.png";
        if ((itemId == "bamboo" || itemId == "bamboo_stick" || itemId == "big_bamboo") &&
            ResourceLoader.Exists(bambooPath))
            return ResourceLoader.Load<Texture2D>(bambooPath);

        string found = FindHeldItemTextureRecursive(HeldItemTextureRoot, itemId);
        if (!string.IsNullOrEmpty(found))
            return ResourceLoader.Load<Texture2D>(found);

        string celestial = $"res://Assets/Textures/Celestial/{itemId}.png";
        return ResourceLoader.Exists(celestial)
            ? ResourceLoader.Load<Texture2D>(celestial)
            : null;
    }

    private string FindHeldItemTextureRecursive(string folder, string itemId)
    {
        DirAccess dir = DirAccess.Open(folder);
        if (dir == null)
            return "";

        foreach (string file in dir.GetFiles())
        {
            if (!file.EndsWith(".png", StringComparison.OrdinalIgnoreCase))
                continue;
            if (!string.Equals(Path.GetFileNameWithoutExtension(file), itemId,
                    StringComparison.OrdinalIgnoreCase))
                continue;

            string path = $"{folder}/{file}";
            if (ResourceLoader.Exists(path))
                return path;
        }

        foreach (string child in dir.GetDirectories())
        {
            string result = FindHeldItemTextureRecursive($"{folder}/{child}", itemId);
            if (!string.IsNullOrEmpty(result))
                return result;
        }

        return "";
    }

    private Texture2D CropHeldTextureCenter(Texture2D source, int pixels)
    {
        return CropHeldTextureCenter(source, pixels, pixels);
    }

    private Texture2D CropHeldTextureCenter(Texture2D source, int widthPixels, int heightPixels)
    {
        if (source == null)
            return null;

        Image image = source.GetImage();
        image.Convert(Image.Format.Rgba8);
        int width = Mathf.Min(widthPixels, image.GetWidth());
        int height = Mathf.Min(heightPixels, image.GetHeight());
        int x = Mathf.Max(0, (image.GetWidth() - width) / 2);
        int y = Mathf.Max(0, (image.GetHeight() - height) / 2);
        Image cropped = image.GetRegion(new Rect2I(x, y, width, height));
        return ImageTexture.CreateFromImage(cropped);
    }

    private Texture2D CropHeldTextureRegion(
        Texture2D source, float uMin, float vMin, float uMax, float vMax)
    {
        if (source == null)
            return null;

        Image image = source.GetImage();
        image.Convert(Image.Format.Rgba8);

        int x = Mathf.Clamp(Mathf.RoundToInt(uMin * image.GetWidth()), 0, image.GetWidth() - 1);
        int y = Mathf.Clamp(Mathf.RoundToInt(vMin * image.GetHeight()), 0, image.GetHeight() - 1);
        int right = Mathf.Clamp(Mathf.RoundToInt(uMax * image.GetWidth()), x + 1, image.GetWidth());
        int bottom = Mathf.Clamp(Mathf.RoundToInt(vMax * image.GetHeight()), y + 1, image.GetHeight());

        return ImageTexture.CreateFromImage(
            image.GetRegion(new Rect2I(x, y, right - x, bottom - y)));
    }

    private Texture2D BuildHeldKindlingTexture(BlockResource block)
    {
        Texture2D sideTexture = block?.TextureSide ?? block?.TextureTop;
        Texture2D endTexture = block?.TextureTop ?? sideTexture;
        if (sideTexture == null)
            return null;

        Image combined = sideTexture.GetImage();
        if (combined == null || combined.IsEmpty())
            return sideTexture;
        combined.Convert(Image.Format.Rgba8);

        if (endTexture != null)
        {
            Image endImage = endTexture.GetImage();
            if (endImage != null && !endImage.IsEmpty())
            {
                endImage.Convert(Image.Format.Rgba8);

                // The placed pile uses the centre 4x4 texel patch for each
                // end-grain face. Copy that patch from the block's top texture
                // into the side texture so the single held material can show
                // both bark and the correct cut-log ends.
                int sidePatch = Mathf.Max(1,
                    Mathf.RoundToInt(Mathf.Min(combined.GetWidth(), combined.GetHeight()) * 0.25f));
                int endPatch = Mathf.Max(1,
                    Mathf.RoundToInt(Mathf.Min(endImage.GetWidth(), endImage.GetHeight()) * 0.25f));
                int sideX = (combined.GetWidth() - sidePatch) / 2;
                int sideY = (combined.GetHeight() - sidePatch) / 2;
                int endX = (endImage.GetWidth() - endPatch) / 2;
                int endY = (endImage.GetHeight() - endPatch) / 2;

                for (int y = 0; y < sidePatch; y++)
                for (int x = 0; x < sidePatch; x++)
                {
                    int sampleX = endX + Mathf.Clamp(
                        Mathf.RoundToInt((float)x / Mathf.Max(1, sidePatch - 1) *
                            (endPatch - 1)), 0, endPatch - 1);
                    int sampleY = endY + Mathf.Clamp(
                        Mathf.RoundToInt((float)y / Mathf.Max(1, sidePatch - 1) *
                            (endPatch - 1)), 0, endPatch - 1);
                    combined.SetPixel(
                        sideX + x, sideY + y,
                        endImage.GetPixel(sampleX, sampleY));
                }
            }
        }

        return ImageTexture.CreateFromImage(combined);
    }

    private Mesh BuildHeldKindlingMesh()
    {
        var st = new SurfaceTool();
        st.Begin(Mesh.PrimitiveType.Triangles);

        // Four 4x4x16-pixel logs arranged as a small crossed pile.
        AddHeldKindlingLog(st, -0.4375f, -0.25f, -0.5f, -0.1875f, 0f, 0.5f);
        AddHeldKindlingLog(st, 0.1875f, -0.25f, -0.5f, 0.4375f, 0f, 0.5f);
        AddHeldKindlingLog(st, -0.5f, 0f, -0.4375f, 0.5f, 0.25f, -0.1875f);
        AddHeldKindlingLog(st, -0.5f, 0f, 0.1875f, 0.5f, 0.25f, 0.4375f);
        return st.Commit();
    }

    private void AddHeldKindlingLog(
        SurfaceTool st,
        float x0, float y0, float z0,
        float x1, float y1, float z1)
    {
        Vector3 size = new(x1 - x0, y1 - y0, z1 - z0);
        Vector3 center = new((x0 + x1) * 0.5f,
            (y0 + y1) * 0.5f, (z0 + z1) * 0.5f);

        // Match oakpile.json's UV atlas: the long bark strip occupies the
        // first four texture rows and the square end grain is the 4x4 patch
        // directly beneath it. Rotate the top-face strip with each log axis.
        Vector4 barkUv = new(0f, 6f / 16f, 1f, 10f / 16f);
        Vector4 endUv = new(6f / 16f, 6f / 16f, 10f / 16f, 10f / 16f);
        bool runsAlongZ = size.Z >= size.X;

        if (runsAlongZ)
        {
            AddHeldFaceUv(st, new Vector3(x1, center.Y, center.Z), Vector3.Right,
                Vector3.Back, Vector3.Up, size.Z, size.Y, barkUv);
            AddHeldFaceUv(st, new Vector3(x0, center.Y, center.Z), Vector3.Left,
                Vector3.Forward, Vector3.Up, size.Z, size.Y, barkUv);
            AddHeldFaceUv(st, new Vector3(center.X, y1, center.Z), Vector3.Up,
                Vector3.Right, Vector3.Back, size.X, size.Z, barkUv, 1);
            AddHeldFaceUv(st, new Vector3(center.X, y0, center.Z), Vector3.Down,
                Vector3.Right, Vector3.Forward, size.X, size.Z, barkUv, 1);
            AddHeldFaceUv(st, new Vector3(center.X, center.Y, z1), Vector3.Back,
                Vector3.Right, Vector3.Up, size.X, size.Y, endUv);
            AddHeldFaceUv(st, new Vector3(center.X, center.Y, z0), Vector3.Forward,
                Vector3.Left, Vector3.Up, size.X, size.Y, endUv);
        }
        else
        {
            AddHeldFaceUv(st, new Vector3(x1, center.Y, center.Z), Vector3.Right,
                Vector3.Back, Vector3.Up, size.Z, size.Y, endUv);
            AddHeldFaceUv(st, new Vector3(x0, center.Y, center.Z), Vector3.Left,
                Vector3.Forward, Vector3.Up, size.Z, size.Y, endUv);
            AddHeldFaceUv(st, new Vector3(center.X, y1, center.Z), Vector3.Up,
                Vector3.Right, Vector3.Back, size.X, size.Z, barkUv, 2);
            AddHeldFaceUv(st, new Vector3(center.X, y0, center.Z), Vector3.Down,
                Vector3.Right, Vector3.Forward, size.X, size.Z, barkUv, 2);
            AddHeldFaceUv(st, new Vector3(center.X, center.Y, z1), Vector3.Back,
                Vector3.Right, Vector3.Up, size.X, size.Y, barkUv);
            AddHeldFaceUv(st, new Vector3(center.X, center.Y, z0), Vector3.Forward,
                Vector3.Left, Vector3.Up, size.X, size.Y, barkUv);
        }
    }

    private void AddHeldFaceUv(
        SurfaceTool st,
        Vector3 center,
        Vector3 normal,
        Vector3 right,
        Vector3 up,
        float width,
        float height,
        Vector4 uvRect,
        int quarterTurns = 0)
    {
        Vector3 r = right * (width * 0.5f);
        Vector3 u = up * (height * 0.5f);
        Vector3 p0 = center - r - u;
        Vector3 p1 = center + r - u;
        Vector3 p2 = center + r + u;
        Vector3 p3 = center - r + u;

        float uMin = uvRect.X;
        float vMin = uvRect.Y;
        float uMax = uvRect.Z;
        float vMax = uvRect.W;

        Vector2 uv0, uv1, uv2, uv3;
        switch (quarterTurns % 4)
        {
            case 1:
                uv0 = new Vector2(uMin, vMin);
                uv1 = new Vector2(uMin, vMax);
                uv2 = new Vector2(uMax, vMax);
                uv3 = new Vector2(uMax, vMin);
                break;
            case 2:
                uv0 = new Vector2(uMax, vMin);
                uv1 = new Vector2(uMin, vMin);
                uv2 = new Vector2(uMin, vMax);
                uv3 = new Vector2(uMax, vMax);
                break;
            default:
                uv0 = new Vector2(uMin, vMax);
                uv1 = new Vector2(uMax, vMax);
                uv2 = new Vector2(uMax, vMin);
                uv3 = new Vector2(uMin, vMin);
                break;
        }

        st.SetNormal(normal); st.SetUV(uv0); st.AddVertex(p0);
        st.SetNormal(normal); st.SetUV(uv2); st.AddVertex(p2);
        st.SetNormal(normal); st.SetUV(uv1); st.AddVertex(p1);
        st.SetNormal(normal); st.SetUV(uv0); st.AddVertex(p0);
        st.SetNormal(normal); st.SetUV(uv3); st.AddVertex(p3);
        st.SetNormal(normal); st.SetUV(uv2); st.AddVertex(p2);
    }

    private Mesh BuildHeldFenceMesh()
    {
        var st = new SurfaceTool();
        st.Begin(Mesh.PrimitiveType.Triangles);
        void Box(float x0, float y0, float z0, float x1, float y1, float z1)
        {
            float p = PixelWorldSize;
            Vector3 a = new((x0 - 8f) * p, (y0 - 8f) * p, (z0 - 8f) * p);
            Vector3 b = new((x1 - 8f) * p, (y1 - 8f) * p, (z1 - 8f) * p);
            Vector3 c = (a + b) * 0.5f;
            float w = b.X-a.X, h = b.Y-a.Y, d = b.Z-a.Z;
            Vector4 uv(float u, float v) => new(0f, 0f, u/16f, v/16f);
            AddHeldFaceUv(st, new(b.X,c.Y,c.Z), Vector3.Right, Vector3.Back, Vector3.Up, d,h,uv(z1-z0,y1-y0));
            AddHeldFaceUv(st, new(a.X,c.Y,c.Z), Vector3.Left, Vector3.Forward, Vector3.Up, d,h,uv(z1-z0,y1-y0));
            AddHeldFaceUv(st, new(c.X,b.Y,c.Z), Vector3.Up, Vector3.Right, Vector3.Back, w,d,uv(x1-x0,z1-z0));
            AddHeldFaceUv(st, new(c.X,a.Y,c.Z), Vector3.Down, Vector3.Right, Vector3.Forward, w,d,uv(x1-x0,z1-z0));
            AddHeldFaceUv(st, new(c.X,c.Y,b.Z), Vector3.Back, Vector3.Right, Vector3.Up, w,h,uv(x1-x0,y1-y0));
            AddHeldFaceUv(st, new(c.X,c.Y,a.Z), Vector3.Forward, Vector3.Left, Vector3.Up, w,h,uv(x1-x0,y1-y0));
        }
        Box(6,0,6,10,16,10);
        foreach (float y in new[] { 6f, 12f })
        {
            Box(0,y,7,6,y+3,9);
            Box(10,y,7,16,y+3,9);
            Box(7,y,0,9,y+3,6);
            Box(7,y,10,9,y+3,16);
        }
        return st.Commit();
    }

    private Mesh BuildHeldBlockMesh(Vector3 size)
    {
        var st = new SurfaceTool();
        st.Begin(Mesh.PrimitiveType.Triangles);

        Vector3 half = size * 0.5f;

        AddHeldFace(st, new Vector3(half.X, 0, 0), Vector3.Right,
            Vector3.Back, Vector3.Up, size.Z, size.Y);
        AddHeldFace(st, new Vector3(-half.X, 0, 0), Vector3.Left,
            Vector3.Forward, Vector3.Up, size.Z, size.Y);
        AddHeldFace(st, new Vector3(0, half.Y, 0), Vector3.Up,
            Vector3.Right, Vector3.Back, size.X, size.Z);
        AddHeldFace(st, new Vector3(0, -half.Y, 0), Vector3.Down,
            Vector3.Right, Vector3.Forward, size.X, size.Z);
        AddHeldFace(st, new Vector3(0, 0, half.Z), Vector3.Back,
            Vector3.Right, Vector3.Up, size.X, size.Y);
        AddHeldFace(st, new Vector3(0, 0, -half.Z), Vector3.Forward,
            Vector3.Left, Vector3.Up, size.X, size.Y);

        return st.Commit();
    }

    // Build the item as an actual extruded pixel-art model. Every opaque
    // source pixel becomes a tiny voxel, and only exposed faces are emitted.
    // This keeps the silhouette and side pixels crisp instead of stretching
    // one centre colour across the entire edge of a flat rectangle.
    private Mesh BuildHeldVoxelSprite(Texture2D texture, float width, float height, float depth)
    {
        if (texture == null)
            return null;

        Image image = texture.GetImage();
        if (image == null || image.IsEmpty())
            return null;
        image.Convert(Image.Format.Rgba8);

        int imageWidth = image.GetWidth();
        int imageHeight = image.GetHeight();
        float pixelWidth = width / imageWidth;
        float pixelHeight = height / imageHeight;
        float pixelDepth = Mathf.Max(depth, Mathf.Min(pixelWidth, pixelHeight));
        float leftEdge = -width * 0.5f;
        float topEdge = height * 0.5f;
        float frontZ = -pixelDepth * 0.5f;
        float backZ = pixelDepth * 0.5f;

        var st = new SurfaceTool();
        st.Begin(Mesh.PrimitiveType.Triangles);

        for (int py = 0; py < imageHeight; py++)
        {
            for (int px = 0; px < imageWidth; px++)
            {
                Color pixel = image.GetPixel(px, py);
                if (pixel.A < 0.5f)
                    continue;

                float x0 = leftEdge + px * pixelWidth;
                float x1 = x0 + pixelWidth;
                float y1 = topEdge - py * pixelHeight;
                float y0 = y1 - pixelHeight;
                Vector2 uv = new Vector2(
                    (px + 0.5f) / imageWidth,
                    (py + 0.5f) / imageHeight);

                // Front and back faces are emitted for every opaque pixel.
                AddHeldPixelQuad(st,
                    new Vector3(x0, y0, frontZ),
                    new Vector3(x1, y0, frontZ),
                    new Vector3(x1, y1, frontZ),
                    new Vector3(x0, y1, frontZ),
                    Vector3.Forward, uv);
                AddHeldPixelQuad(st,
                    new Vector3(x1, y0, backZ),
                    new Vector3(x0, y0, backZ),
                    new Vector3(x0, y1, backZ),
                    new Vector3(x1, y1, backZ),
                    Vector3.Back, uv);

                // Emit side faces only where this pixel borders transparency
                // or the edge of the source image.
                if (px == 0 || image.GetPixel(px - 1, py).A < 0.5f)
                    AddHeldPixelQuad(st,
                        new Vector3(x0, y0, backZ), new Vector3(x0, y0, frontZ),
                        new Vector3(x0, y1, frontZ), new Vector3(x0, y1, backZ),
                        Vector3.Left, uv);
                if (px == imageWidth - 1 || image.GetPixel(px + 1, py).A < 0.5f)
                    AddHeldPixelQuad(st,
                        new Vector3(x1, y0, frontZ), new Vector3(x1, y0, backZ),
                        new Vector3(x1, y1, backZ), new Vector3(x1, y1, frontZ),
                        Vector3.Right, uv);
                if (py == 0 || image.GetPixel(px, py - 1).A < 0.5f)
                    AddHeldPixelQuad(st,
                        new Vector3(x0, y1, frontZ), new Vector3(x1, y1, frontZ),
                        new Vector3(x1, y1, backZ), new Vector3(x0, y1, backZ),
                        Vector3.Up, uv);
                if (py == imageHeight - 1 || image.GetPixel(px, py + 1).A < 0.5f)
                    AddHeldPixelQuad(st,
                        new Vector3(x0, y0, backZ), new Vector3(x1, y0, backZ),
                        new Vector3(x1, y0, frontZ), new Vector3(x0, y0, frontZ),
                        Vector3.Down, uv);
            }
        }

        return st.Commit();
    }

    private void AddHeldPixelQuad(
        SurfaceTool st, Vector3 a, Vector3 b, Vector3 c, Vector3 d,
        Vector3 normal, Vector2 uv)
    {
        st.SetNormal(normal); st.SetUV(uv); st.AddVertex(a);
        st.SetNormal(normal); st.SetUV(uv); st.AddVertex(c);
        st.SetNormal(normal); st.SetUV(uv); st.AddVertex(b);
        st.SetNormal(normal); st.SetUV(uv); st.AddVertex(a);
        st.SetNormal(normal); st.SetUV(uv); st.AddVertex(d);
        st.SetNormal(normal); st.SetUV(uv); st.AddVertex(c);
    }

    private void AddHeldSideQuad(
        SurfaceTool st, Vector3 a, Vector3 b, Vector3 c, Vector3 d, Vector3 normal)
    {
        Vector2 centerUv = new Vector2(0.5f, 0.5f);
        st.SetNormal(normal); st.SetUV(centerUv); st.AddVertex(a);
        st.SetNormal(normal); st.SetUV(centerUv); st.AddVertex(c);
        st.SetNormal(normal); st.SetUV(centerUv); st.AddVertex(b);
        st.SetNormal(normal); st.SetUV(centerUv); st.AddVertex(a);
        st.SetNormal(normal); st.SetUV(centerUv); st.AddVertex(d);
        st.SetNormal(normal); st.SetUV(centerUv); st.AddVertex(c);
    }

    private void AddHeldQuad(
        SurfaceTool st, Vector3 a, Vector3 b, Vector3 c, Vector3 d, Vector3 normal)
    {
        st.SetNormal(normal); st.SetUV(new Vector2(0, 1)); st.AddVertex(a);
        st.SetNormal(normal); st.SetUV(new Vector2(1, 0)); st.AddVertex(c);
        st.SetNormal(normal); st.SetUV(new Vector2(1, 1)); st.AddVertex(b);
        st.SetNormal(normal); st.SetUV(new Vector2(0, 1)); st.AddVertex(a);
        st.SetNormal(normal); st.SetUV(new Vector2(0, 0)); st.AddVertex(d);
        st.SetNormal(normal); st.SetUV(new Vector2(1, 0)); st.AddVertex(c);
    }

    private void AddHeldFace(
        SurfaceTool st, Vector3 center, Vector3 normal,
        Vector3 right, Vector3 up, float width, float height)
    {
        Vector3 r = right * (width * 0.5f);
        Vector3 u = up * (height * 0.5f);
        Vector3 p0 = center - r - u;
        Vector3 p1 = center + r - u;
        Vector3 p2 = center + r + u;
        Vector3 p3 = center - r + u;

        st.SetNormal(normal); st.SetUV(new Vector2(0, 1)); st.AddVertex(p0);
        st.SetNormal(normal); st.SetUV(new Vector2(1, 0)); st.AddVertex(p2);
        st.SetNormal(normal); st.SetUV(new Vector2(1, 1)); st.AddVertex(p1);
        st.SetNormal(normal); st.SetUV(new Vector2(0, 1)); st.AddVertex(p0);
        st.SetNormal(normal); st.SetUV(new Vector2(0, 0)); st.AddVertex(p3);
        st.SetNormal(normal); st.SetUV(new Vector2(1, 0)); st.AddVertex(p2);
    }
}
