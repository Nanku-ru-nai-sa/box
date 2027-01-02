using System;
using System.Collections.Generic;
using Godot;
public partial class Player : CharacterBody3D
{
    // Temporary creative-only block-state copies, indexed by hotbar slot.
    // These preserve bit masks, rotation, ore/door features and liquid state.
    private readonly Dictionary<int, BlockState> _creativePickedBlockStates = new();
    private readonly Dictionary<int, List<InventorySlot>> _creativePickedContainerContents = new();

    // =========================================================================
    // BLOCK OUTLINE
    // =========================================================================

    private string _blockOutlineShapeKey = "";

    private static bool IsLadderBlockId(string blockId)
    {
        return !string.IsNullOrEmpty(blockId) &&
               blockId.EndsWith("_ladder", StringComparison.Ordinal);
    }
    private CanvasLayer _deathCrossHoverLayer;
    private PanelContainer _deathCrossHoverPanel;
    private Label _deathCrossHoverLabel;

    private void UpdateDeathCrossHover()
    {
        if (_rayCast == null || !_rayCast.IsColliding())
        {
            if (_deathCrossHoverPanel != null)
                _deathCrossHoverPanel.Visible = false;
            return;
        }

        Node collider = _rayCast.GetCollider() as Node;
        if (collider == null || !collider.HasMeta("chunk"))
        {
            if (_deathCrossHoverPanel != null)
                _deathCrossHoverPanel.Visible = false;
            return;
        }

        Chunk chunk = collider.GetMeta("chunk").AsGodotObject() as Chunk;
        if (chunk == null)
        {
            if (_deathCrossHoverPanel != null)
                _deathCrossHoverPanel.Visible = false;
            return;
        }

        Vector3 inside = _rayCast.GetCollisionPoint() -
            _rayCast.GetCollisionNormal() * 0.001f;
        Vector3 local = inside - chunk.GlobalPosition;
        Vector3I cell = new(
            Mathf.FloorToInt(local.X),
            Mathf.FloorToInt(local.Y),
            Mathf.FloorToInt(local.Z));
        BlockState block = chunk.GetBlock(cell.X, cell.Y, cell.Z);
        if (block.BlockId != "death_cross")
        {
            if (_deathCrossHoverPanel != null)
                _deathCrossHoverPanel.Visible = false;
            return;
        }

        EnsureDeathCrossHoverUi();
        string name = GetDeathCrossDetail(block, "death:name:", "Unknown");
        string cause = GetDeathCrossDetail(block, "death:cause:", "Unknown cause");
        string coordinates = GetDeathCrossDetail(block, "death:coordinates:", "Unknown coordinates");
        _deathCrossHoverLabel.Text =
            string.Join("\n", "DEATH MARKER", name, "Cause: " + cause, coordinates);
        _deathCrossHoverPanel.Visible = true;

        Vector2 viewportSize = GetViewport().GetVisibleRect().Size;
        Vector2 panelSize = _deathCrossHoverPanel.GetCombinedMinimumSize();
        _deathCrossHoverPanel.Position = new Vector2(
            Mathf.Clamp(viewportSize.X * 0.5f + 18f, 8f, Mathf.Max(8f, viewportSize.X - panelSize.X - 8f)),
            Mathf.Clamp(viewportSize.Y * 0.5f + 18f, 8f, Mathf.Max(8f, viewportSize.Y - panelSize.Y - 8f)));
    }

    private void EnsureDeathCrossHoverUi()
    {
        if (_deathCrossHoverPanel != null && IsInstanceValid(_deathCrossHoverPanel))
            return;

        _deathCrossHoverLayer = new CanvasLayer { Layer = 85 };
        GetTree().Root.AddChild(_deathCrossHoverLayer);

        _deathCrossHoverPanel = new PanelContainer { Visible = false };
        var style = new StyleBoxFlat
        {
            BgColor = new Color(0.035f, 0.045f, 0.055f, 0.96f),
            BorderColor = new Color(0.72f, 0.72f, 0.72f, 1f),
            BorderWidthTop = 2,
            BorderWidthBottom = 2,
            BorderWidthLeft = 2,
            BorderWidthRight = 2
        };
        _deathCrossHoverPanel.AddThemeStyleboxOverride("panel", style);
        _deathCrossHoverLayer.AddChild(_deathCrossHoverPanel);

        var margin = new MarginContainer();
        margin.AddThemeConstantOverride("margin_left", 8);
        margin.AddThemeConstantOverride("margin_right", 8);
        margin.AddThemeConstantOverride("margin_top", 6);
        margin.AddThemeConstantOverride("margin_bottom", 6);
        _deathCrossHoverPanel.AddChild(margin);

        _deathCrossHoverLabel = new Label
        {
            AutowrapMode = TextServer.AutowrapMode.WordSmart,
            CustomMinimumSize = new Vector2(240f, 0f)
        };
        margin.AddChild(_deathCrossHoverLabel);
    }

    private static string GetDeathCrossDetail(BlockState block, string prefix, string fallback)
    {
        if (block.Features == null)
            return fallback;

        foreach (string feature in block.Features)
        {
            if (feature != null && feature.StartsWith(prefix, StringComparison.Ordinal))
                return feature.Substring(prefix.Length);
        }

        return fallback;
    }


    private void UpdateBlockOutline()
    {
        if (_rayCast == null || !_rayCast.IsColliding())
        {
            _blockOutline.Visible = false;
            return;
        }

        Node collider = _rayCast.GetCollider() as Node;
        if (collider == null || !collider.HasMeta("chunk"))
        {
            _blockOutline.Visible = false;
            return;
        }

        Chunk chunk = collider.GetMeta("chunk").AsGodotObject() as Chunk;
        if (chunk == null)
        {
            _blockOutline.Visible = false;
            return;
        }

        // Use a tiny inward offset, not half a block. Custom shapes such as
        // doors are thin, so a 0.5 offset can select the neighboring cell.
        Vector3 inside = _rayCast.GetCollisionPoint() -
            _rayCast.GetCollisionNormal() * 0.001f;
        Vector3 local = inside - chunk.GlobalPosition;
        Vector3I cell = new(
            Mathf.FloorToInt(local.X),
            Mathf.FloorToInt(local.Y),
            Mathf.FloorToInt(local.Z));
        BlockState block =
            cell.X >= 0 && cell.X < Chunk.SIZE &&
            cell.Y >= 0 && cell.Y < Chunk.HEIGHT &&
            cell.Z >= 0 && cell.Z < Chunk.SIZE
                ? chunk.GetBlock(cell.X, cell.Y, cell.Z)
                : BlockState.Air;
        if (TryFindItemDisplayAtPoint(
                chunk,
                _rayCast.GetCollisionPoint() - chunk.GlobalPosition,
                out Vector3I displayCell,
                out BlockState displayBlock))
        {
            cell = displayCell;
            block = displayBlock;
        }
        if (block.IsAir())
        {
            _blockOutline.Visible = false;
            return;
        }

        BlockResource resource = BlockRegistry.Instance?.GetBlock(block.BlockId);
        Vector3 min = Vector3.Zero;
        Vector3 max = Vector3.One;

        if (block.BlockId == "item_display")
        {
            int planePixels = 1;
            if (block.Features != null)
            {
                foreach (string feature in block.Features)
                {
                    const string prefix = "display:plane_pixels:";
                    if (!string.IsNullOrEmpty(feature) &&
                        feature.StartsWith(prefix, StringComparison.Ordinal) &&
                        int.TryParse(feature.Substring(prefix.Length), out int parsedPixels))
                    {
                        planePixels = parsedPixels;
                        break;
                    }
                }
            }

            const float inset = 0.125f;
            float plane = planePixels / 16f;
            switch (block.Rotation)
            {
                case 0: min = new Vector3(inset, plane, inset); max = new Vector3(1f - inset, plane + 0.001f, 1f - inset); break;
                case 1: min = new Vector3(inset, plane - 0.001f, inset); max = new Vector3(1f - inset, plane, 1f - inset); break;
                case 2: min = new Vector3(inset, inset, plane - 0.001f); max = new Vector3(1f - inset, 1f - inset, plane); break;
                case 3: min = new Vector3(inset, inset, plane); max = new Vector3(1f - inset, 1f - inset, plane + 0.001f); break;
                case 4: min = new Vector3(plane - 0.001f, inset, inset); max = new Vector3(plane, 1f - inset, 1f - inset); break;
                default: min = new Vector3(plane, inset, inset); max = new Vector3(plane + 0.001f, 1f - inset, 1f - inset); break;
            }
        }
        else if ((block.BlockId == "sand" || block.BlockId == "gravel" || block.BlockId == "snow") &&
            block.LayerHeight > 0 && block.LayerHeight < 16)
        {
            max.Y = block.LayerHeight / 16f;
        }
        else if (block.BlockId == "slab" ||
                 block.BlockId == "grass_slab" ||
                 block.BlockId == "grass_block" ||
                 block.BlockId == "sand")
        {
            switch (block.BitMask)
            {
                case 0x0F: max.Y = 0.5f; break;
                case 0xF0: min.Y = 0.5f; break;
                case 0x55: max.X = 0.5f; break;
                case 0xAA: min.X = 0.5f; break;
                case 0x33: max.Z = 0.5f; break;
                case 0xCC: min.Z = 0.5f; break;
            }
        }

        if (resource != null && resource.IsCustomShape && block.BlockId != "slab" && block.BlockId != "grass_slab" &&
            !(block.LayerHeight > 0 && block.LayerHeight < 16 &&
              (block.BlockId == "sand" || block.BlockId == "gravel" || block.BlockId == "snow")))
        {
            Vector3 size = resource.CustomShapeSize;
            float width = Mathf.Clamp(size.X, 0.001f, 1f);
            float height = Mathf.Clamp(size.Y, 0.001f, 1f);
            float depth = Mathf.Clamp(size.Z, 0.001f, 1f);

            if ((block.BlockId == "oak_door" || block.BlockId == "barricade") &&
                (block.Rotation & 1) != 0)
                (width, depth) = (depth, width);

            if (resource.IsAxisOrientedLog)
            {
                int axis = block.Rotation % 3;
                if (axis == 1)
                    (width, height) = (height, width);
                else if (axis == 2)
                    (height, depth) = (depth, height);
            }

            float x = (1f - width) * 0.5f;
            float y = resource.IsAxisOrientedLog ? (1f - height) * 0.5f : 0f;
            float z = (1f - depth) * 0.5f;

            if (block.BlockId == "oak_door")
            {
                bool hingeLeft = !block.HasFeature("door:hinge:right");
                bool open = block.HasFeature("door:open");
                string facing = block.HasFeature("door:facing:east") ? "east" :
                    block.HasFeature("door:facing:south") ? "south" :
                    block.HasFeature("door:facing:west") ? "west" : "north";
                const float thickness = 3f / 16f;

                if (!open)
                {
                    if (facing == "north") z = 1f - thickness;
                    else if (facing == "south") z = 0f;
                    else if (facing == "east") { x = 0f; z = 0f; }
                    else { x = 1f - thickness; z = 0f; }
                }
                else if (facing == "north")
                {
                    width = thickness; depth = 1f;
                    x = hingeLeft ? 0f : 1f - thickness; z = 0f;
                }
                else if (facing == "south")
                {
                    width = thickness; depth = 1f;
                    x = hingeLeft ? 1f - thickness : 0f; z = 0f;
                }
                else if (facing == "east")
                {
                    width = 1f; depth = thickness;
                    x = 0f; z = hingeLeft ? 0f : 1f - thickness;
                }
                else
                {
                    width = 1f; depth = thickness;
                    x = 0f; z = hingeLeft ? 1f - thickness : 0f;
                }
            }
            else if (block.BlockId == "barricade")
            {
                string facing = BarricadeUtils.GetFacing(block);
                const float thickness = 3f / 16f;

                if (facing == "north") z = 1f - thickness;
                else if (facing == "south") z = 0f;
                else if (facing == "east") { x = 0f; z = 0f; }
                else { x = 1f - thickness; z = 0f; }
            }
            else if (IsLadderBlockId(block.BlockId))
            {
                // Match the actual one-pixel panel position after the same
                // quarter-turn used by the custom-model renderer.
                const float thickness = 1f / 16f;
                switch (block.Rotation % 4)
                {
                    case 0: width = 1f; depth = thickness; x = 0f; z = 1f - thickness; break;
                    case 1: width = thickness; depth = 1f; x = 0f; z = 0f; break;
                    case 2: width = 1f; depth = thickness; x = 0f; z = 0f; break;
                    default: width = thickness; depth = 1f; x = 1f - thickness; z = 0f; break;
                }
            }

            min = new Vector3(x, y, z);
            max = min + new Vector3(width, height, depth);
        }

        string shapeKey = $"{block.BlockId}:{min}:{max}:{block.BitMask}:{block.LayerHeight}:{block.Rotation}:{string.Join(",", block.Features ?? Array.Empty<string>())}";
        bool useVoxelMaskOutline = block.BitMask != 0xFF &&
            (resource == null || !resource.IsCustomShape);
        if (_blockOutlineShapeKey != shapeKey)
        {
            _blockOutlineShapeKey = shapeKey;
            if (useVoxelMaskOutline)
            {
                _blockOutline.Mesh = BuildVoxelMaskOutline(block.BitMask);
            }
            else
            {
                var st = new SurfaceTool();
                st.Begin(Mesh.PrimitiveType.Lines);
                Vector3[] corners =
                {
                    new(min.X,min.Y,min.Z), new(max.X,min.Y,min.Z),
                    new(max.X,min.Y,max.Z), new(min.X,min.Y,max.Z),
                    new(min.X,max.Y,min.Z), new(max.X,max.Y,min.Z),
                    new(max.X,max.Y,max.Z), new(min.X,max.Y,max.Z)
                };
                int[][] edges =
                {
                    new[]{0,1}, new[]{1,2}, new[]{2,3}, new[]{3,0},
                    new[]{4,5}, new[]{5,6}, new[]{6,7}, new[]{7,4},
                    new[]{0,4}, new[]{1,5}, new[]{2,6}, new[]{3,7}
                };
                foreach (int[] edge in edges)
                {
                    st.AddVertex(corners[edge[0]]);
                    st.AddVertex(corners[edge[1]]);
                }
                _blockOutline.Mesh = st.Commit();
            }
        }

        _blockOutline.GlobalPosition = chunk.GlobalPosition +
            new Vector3(cell.X, cell.Y, cell.Z);
        _blockOutline.Visible = true;
    }

    private Mesh BuildVoxelMaskOutline(byte mask)
    {
        var faceEdges = new Dictionary<string, (Vector3I A, Vector3I B, int Count)>();

        bool Occupied(int x, int y, int z)
        {
            if (x < 0 || x > 1 || y < 0 || y > 1 || z < 0 || z > 1)
                return false;
            int bit = x + z * 2 + y * 4;
            return (mask & (1 << bit)) != 0;
        }

        void AddFace(int axis, int plane, Vector3I[] corners)
        {
            for (int i = 0; i < 4; i++)
            {
                Vector3I a = corners[i];
                Vector3I b = corners[(i + 1) % 4];
                string pa = $"{a.X},{a.Y},{a.Z}";
                string pb = $"{b.X},{b.Y},{b.Z}";
                string edge = string.CompareOrdinal(pa, pb) < 0
                    ? $"{axis}:{plane}:{pa}:{pb}"
                    : $"{axis}:{plane}:{pb}:{pa}";
                if (faceEdges.TryGetValue(edge, out var existing))
                    faceEdges[edge] = (existing.A, existing.B, existing.Count + 1);
                else
                    faceEdges[edge] = (a, b, 1);
            }
        }

        for (int bit = 0; bit < 8; bit++)
        {
            if ((mask & (1 << bit)) == 0)
                continue;
            int x = bit & 1;
            int z = (bit >> 1) & 1;
            int y = (bit >> 2) & 1;

            if (!Occupied(x - 1, y, z))
                AddFace(0, x, new[] { new Vector3I(x,y,z), new Vector3I(x,y+1,z), new Vector3I(x,y+1,z+1), new Vector3I(x,y,z+1) });
            if (!Occupied(x + 1, y, z))
                AddFace(0, x + 1, new[] { new Vector3I(x+1,y,z+1), new Vector3I(x+1,y+1,z+1), new Vector3I(x+1,y+1,z), new Vector3I(x+1,y,z) });
            if (!Occupied(x, y - 1, z))
                AddFace(1, y, new[] { new Vector3I(x,y,z), new Vector3I(x+1,y,z), new Vector3I(x+1,y,z+1), new Vector3I(x,y,z+1) });
            if (!Occupied(x, y + 1, z))
                AddFace(1, y + 1, new[] { new Vector3I(x,y+1,z+1), new Vector3I(x+1,y+1,z+1), new Vector3I(x+1,y+1,z), new Vector3I(x,y+1,z) });
            if (!Occupied(x, y, z - 1))
                AddFace(2, z, new[] { new Vector3I(x+1,y,z), new Vector3I(x,y,z), new Vector3I(x,y+1,z), new Vector3I(x+1,y+1,z) });
            if (!Occupied(x, y, z + 1))
                AddFace(2, z + 1, new[] { new Vector3I(x,y,z+1), new Vector3I(x+1,y,z+1), new Vector3I(x+1,y+1,z+1), new Vector3I(x,y+1,z+1) });
        }

        var st = new SurfaceTool();
        st.Begin(Mesh.PrimitiveType.Lines);
        var emittedEdges = new HashSet<string>();
        foreach (var entry in faceEdges.Values)
        {
            if (entry.Count != 1)
                continue;
            Vector3I a = entry.A;
            Vector3I b = entry.B;
            string pa = $"{a.X},{a.Y},{a.Z}";
            string pb = $"{b.X},{b.Y},{b.Z}";
            string key = string.CompareOrdinal(pa, pb) < 0 ? $"{pa}:{pb}" : $"{pb}:{pa}";
            if (!emittedEdges.Add(key))
                continue;
            st.AddVertex(new Vector3(a.X * 0.5f, a.Y * 0.5f, a.Z * 0.5f));
            st.AddVertex(new Vector3(b.X * 0.5f, b.Y * 0.5f, b.Z * 0.5f));
        }
        return st.Commit();
    }

    private bool IsPlayerTouchingWeb()
    {
        ChunkManager world = ChunkManager.Instance;
        if (world == null)
            return false;

        // Sample the full player body volume, not just three points. Webs are
        // non-solid cross planes, so relying on physics overlap misses them.
        float bodyHeight = _isCrawling ? 0.8f : (_isCrouching ? 1.35f : 1.85f);
        const float halfWidth = 0.34f;
        const float horizontalStep = 0.17f;
        const float verticalStep = 0.20f;

        for (float height = 0.08f; height <= bodyHeight; height += verticalStep)
        for (float offsetX = -halfWidth; offsetX <= halfWidth + 0.001f; offsetX += horizontalStep)
        for (float offsetZ = -halfWidth; offsetZ <= halfWidth + 0.001f; offsetZ += horizontalStep)
        {
            Vector3 sample = GlobalPosition + new Vector3(offsetX, height, offsetZ);
            Vector3I cell = new(
                Mathf.FloorToInt(sample.X),
                Mathf.FloorToInt(sample.Y),
                Mathf.FloorToInt(sample.Z));
            if (world.GetBlockAtWorld(cell).BlockId == "web")
                return true;
        }

        return false;
    }



    // =========================================================================
    // BLOCK DROPS
    // =========================================================================

    private (string ItemId, int Count) GetDrop(string blockId, string heldItemId = "")
    {
        // Hammer has a refining drop table, but still uses the normal mining flow.
        // Stone keeps its existing rock drop; rock -> gravel -> sand -> dust.
        if (ToolDefinition.GetToolType(heldItemId) == ToolDefinition.ToolType.Hammer)
        {
            if (blockId is "rock" or "soft_rock" or "denser_rock" or "deep_rock")
                return ("gravel", 1);
            if (blockId == "gravel") return ("sand", 1);
            if (blockId == "sand") return ("dust", 1);
            if (blockId is "oak_log" or "birch_log" or "pine_log")
                return (blockId.Replace("_log", "_planks"), 4);
        }

        if (BlockDropManager.Instance != null &&
            BlockDropManager.Instance.TryRollDrop(
                blockId,
                _dropRng,
                out string customId,
                out int customCount))
        {
            return (customId, customCount);
        }

        if (blockId == "root")
            return ("root", 4);

        if (blockId.StartsWith("farmland_"))
            return (blockId.Substring("farmland_".Length), 1);

        if (blockId == "grass_block")
            return ("dirt", 1);

        // Mineable stone blocks drop their portable rock counterpart.
        // The kiln can recook these rocks back into their matching stone.
        if (blockId == "stone")
            return ("rock", 1);
        if (blockId == "soft_stone")
            return ("soft_rock", 1);
        if (blockId == "denser_stone")
            return ("denser_rock", 1);
        if (blockId == "deep_stone")
            return ("deep_rock", 1);

        if (blockId == "wet_sand1" ||
            blockId == "wet_sand2")
        {
            return ("wet_sand2", 1);
        }

        return (blockId, 1);
    }

    // =========================================================================
    // LEAF AND BAMBOO BONUS DROPS
    // =========================================================================

    private void GiveOrSpawnBonusDrop(
        string itemId,
        int count,
        Vector3 dropPosition,
        bool toInventory)
    {
        if (string.IsNullOrEmpty(itemId) || count <= 0)
            return;

        if (toInventory)
            AddItemToInventory(itemId, count);
        else
            SpawnItemDrop(itemId, count, dropPosition);
    }

    private static bool IsTreeLeavesBlock(string blockId)
    {
        return blockId is "leaves" or "oak_leaves" or "birch_leaves" or "pine_leaves";
    }

    private void RollLeafDrops(string blockId, Vector3 dropPosition, bool toInventory)
    {
        if (blockId is "leaves" or "oak_leaves")
        {
            var manager = BlockDropManager.Instance;
            if (manager == null)
            {
                GD.PrintErr("[Player] BlockDropManager unavailable for leaf drops.");
                return;
            }

            foreach (var drop in manager.RollAllDrops("leaves", _dropRng))
                GiveOrSpawnBonusDrop(drop.ItemId, drop.Count, dropPosition, toInventory);
            return;
        }

        // Species-specific seed and cone drops. Seeds plant their matching
        // sapling blocks; pinecones remain an additional pine-only resource.
        if (blockId == "birch_leaves")
        {
            if (_dropRng.Randf() < 0.05f)
                GiveOrSpawnBonusDrop("birch_seed", 1, dropPosition, toInventory);
        }
        else if (blockId == "pine_leaves")
        {
            if (_dropRng.Randf() < 0.05f)
                GiveOrSpawnBonusDrop("pine_sapling", 1, dropPosition, toInventory);
            if (_dropRng.Randf() < 0.12f)
                GiveOrSpawnBonusDrop("pinecone", 1, dropPosition, toInventory);
            if (_dropRng.Randf() < 0.02f)
                GiveOrSpawnBonusDrop("big_pinecone", 1, dropPosition, toInventory);
        }
    }

    private void RollBambooLeafBonus(
        BlockState block,
        Vector3 dropPosition,
        bool toInventory)
    {
        if (block.Features == null ||
            !block.HasFeature("bamboo:leaves"))
            return;

        if (_dropRng.Randf() < 0.5f)
            GiveOrSpawnBonusDrop("bamboo_shoot", 1, dropPosition, toInventory);
    }


    // =========================================================================
    // BREAK BLOCK
    // =========================================================================

    // Right-click either half to toggle the entire door.
    private bool TryToggleDoorAtCrosshair()
    {
        if (_rayCast == null || !_rayCast.IsColliding())
            return false;

        Node collider = _rayCast.GetCollider() as Node;
        if (collider == null || !collider.HasMeta("chunk"))
            return false;

        Chunk hitChunk = collider.GetMeta("chunk").AsGodotObject() as Chunk;
        ChunkManager cm = hitChunk?.GetParent() as ChunkManager;
        if (cm == null)
            return false;

        // Door panels are only 3 pixels thick. A half-block offset can
        // jump across the panel and resolve the wrong world cell.
        Vector3 hit = _rayCast.GetCollisionPoint() -
            _rayCast.GetCollisionNormal() * 0.001f;
        Vector3I pos = new Vector3I(
            Mathf.FloorToInt(hit.X),
            Mathf.FloorToInt(hit.Y),
            Mathf.FloorToInt(hit.Z));

        BlockState door = cm.GetBlockAtWorld(pos);
        if (door.BlockId != "oak_door")
            return false;

        Vector3I bottomPos = door.HasFeature("door:upper") ? pos + Vector3I.Down : pos;
        Vector3I topPos = bottomPos + Vector3I.Up;
        BlockState lower = cm.GetBlockAtWorld(bottomPos);
        BlockState upper = cm.GetBlockAtWorld(topPos);
        if (lower.BlockId != "oak_door" || upper.BlockId != "oak_door")
            return true;

        bool opening = !lower.HasFeature("door:open");

        // A traditional double door is two adjacent panels in the same
        // wall, both facing the same direction. Pair by checking the cells
        // to the left and right of this door (relative to its facing).
        string facing = lower.HasFeature("door:facing:east") ? "east" :
            lower.HasFeature("door:facing:south") ? "south" :
            lower.HasFeature("door:facing:west") ? "west" : "north";
        Vector3I leftOffset = facing switch
        {
            "north" => new Vector3I(-1, 0, 0),
            "south" => new Vector3I(1, 0, 0),
            "east" => new Vector3I(0, 0, -1),
            _ => new Vector3I(0, 0, 1)
        };
        Vector3I rightOffset = -leftOffset;

        Vector3I pairedBottomPos = bottomPos + leftOffset;
        BlockState pairedLower = cm.GetBlockAtWorld(pairedBottomPos);
        if (pairedLower.BlockId != "oak_door" ||
            !pairedLower.HasFeature($"door:facing:{facing}") ||
            pairedLower.HasFeature("door:upper"))
        {
            pairedBottomPos = bottomPos + rightOffset;
            pairedLower = cm.GetBlockAtWorld(pairedBottomPos);
        }

        Vector3I pairedTopPos = pairedBottomPos + Vector3I.Up;
        BlockState pairedUpper = cm.GetBlockAtWorld(pairedTopPos);
        bool partnerIsLeft = pairedBottomPos == bottomPos + leftOffset;
        bool hasSideBySidePartner =
            pairedLower.BlockId == "oak_door" &&
            pairedUpper.BlockId == "oak_door" &&
            pairedLower.HasFeature($"door:facing:{facing}") &&
            pairedUpper.HasFeature($"door:facing:{facing}") &&
            !pairedLower.HasFeature("door:upper");

        void SetDoorOpenState(ref BlockState doorLower, ref BlockState doorUpper)
        {
            if (opening)
            {
                doorLower.AddFeature("door:open");
                doorUpper.AddFeature("door:open");
            }
            else
            {
                doorLower.RemoveFeature("door:open");
                doorUpper.RemoveFeature("door:open");
            }
        }

        if (hasSideBySidePartner)
        {
            // The hinges belong on the two outside edges so the panels
            // swing away from the middle when opened.
            void SetHinge(ref BlockState doorLower, ref BlockState doorUpper, bool hingeLeft)
            {
                doorLower.RemoveFeature("door:hinge:left");
                doorLower.RemoveFeature("door:hinge:right");
                doorUpper.RemoveFeature("door:hinge:left");
                doorUpper.RemoveFeature("door:hinge:right");
                string feature = hingeLeft ? "door:hinge:left" : "door:hinge:right";
                doorLower.AddFeature(feature);
                doorUpper.AddFeature(feature);
            }

            SetHinge(ref lower, ref upper, !partnerIsLeft);
            SetHinge(ref pairedLower, ref pairedUpper, partnerIsLeft);
        }

        SetDoorOpenState(ref lower, ref upper);
        cm.SetBlockAtWorld(bottomPos, lower);
        cm.SetBlockAtWorld(topPos, upper);

        if (hasSideBySidePartner)
        {
            SetDoorOpenState(ref pairedLower, ref pairedUpper);
            cm.SetBlockAtWorld(pairedBottomPos, pairedLower);
            cm.SetBlockAtWorld(pairedTopPos, pairedUpper);
        }

        return true;
    }

    private static int CountDoorSideSolids(ChunkManager cm, Vector3I sidePosition)
    {
        int count = 0;
        for (int y = 0; y <= 1; y++)
        {
            BlockState adjacent = cm.GetBlockAtWorld(sidePosition + new Vector3I(0, y, 0));
            if (adjacent.IsAir())
                continue;

            BlockResource resource = BlockRegistry.Instance?.GetBlock(adjacent.BlockId);
            if (resource == null || resource.IsSolid)
                count++;
        }
        return count;
    }

    // Breaking either half of a door also removes its matching half.
    private static void RemoveDoorPartner(Vector3I brokenPosition, BlockState brokenBlock)
    {
        bool isDoor = brokenBlock.BlockId == "oak_door";
        bool isBarricade = BarricadeUtils.IsBarricade(brokenBlock);
        if (!isDoor && !isBarricade)
            return;

        ChunkManager cm = ChunkManager.Instance;
        if (cm == null)
            return;

        bool upper = isBarricade
            ? BarricadeUtils.IsUpperHalf(brokenBlock)
            : brokenBlock.HasFeature("door:upper");
        Vector3I partnerPosition = brokenPosition +
            (upper ? Vector3I.Down : Vector3I.Up);
        BlockState partner = cm.GetBlockAtWorld(partnerPosition);
        if (partner.BlockId == brokenBlock.BlockId)
            cm.SetBlockAtWorld(partnerPosition, BlockState.Air);
    }

    // Bamboo is a continuous stalk: removing one segment makes every
    // bamboo segment directly above it fall as well.
    private static bool IsBambooSegment(string blockId)
    {
        return blockId is "bamboo_stick" or "bamboo" or "big_bamboo";
    }

    private void BreakBambooAbove(Vector3I brokenWorldPosition, bool creative)
    {
        ChunkManager chunkManager = ChunkManager.Instance;
        if (chunkManager == null)
            return;

        Vector3 dropPosition = new Vector3(
            brokenWorldPosition.X + 0.5f,
            brokenWorldPosition.Y + 0.5f,
            brokenWorldPosition.Z + 0.5f
        );

        Vector3I abovePosition = brokenWorldPosition + Vector3I.Up;

        for (int i = 0; i < 256; i++)
        {
            BlockState above = chunkManager.GetBlockAtWorld(abovePosition);
            if (above.IsAir() || !IsBambooSegment(above.BlockId))
                break;

            RollBambooLeafBonus(above, dropPosition, creative);

            var (dropId, dropCount) = GetDrop(above.BlockId);
            if (!string.IsNullOrEmpty(dropId) && dropCount > 0)
            {
                if (creative)
                    AddItemToInventory(dropId, dropCount);
                else
                    SpawnItemDrop(dropId, dropCount, dropPosition);
            }

            chunkManager.SetBlockAtWorld(abovePosition, BlockState.Air);
            _worldStats?.RecordBlockBroken();
            abovePosition += Vector3I.Up;
        }
    }

    private void TryBreakBlock()
    {
        // Every mining attempt gets a short forward/downward arm swing.
        _breakSwingTimer = BreakSwingDuration;

        if (!_rayCast.IsColliding())
        {
            ResetBreak();
            return;
        }

        var gm = GameModeManager.Instance;
        var col = _rayCast.GetCollider() as Node;

        // Item displays are simple item frames: one hit returns the exact
        // displayed item immediately, even in locked Story mode.
        if (TryBreakPlacedItemDisplayAtCrosshair())
        {
            ResetBreak();
            return;
        }

        // Story mode keeps ordinary block damage locked, but permits gravel
        // to be mined with a shovel as requested.
        if (gm != null && gm.IsStory && !IsStoryShovelGravelTarget())
        {
            ResetBreak();
            return;
        }

        // ---------------------------------------------------------
        // MELON
        // ---------------------------------------------------------

        if (col is Melon melon)
        {
            melon.Break(_inventory);
            ResetBreak();
            return;
        }

        // ---------------------------------------------------------
        // SUN / MOON
        // ---------------------------------------------------------

        if (col != null &&
            (col.Name == "SunCollision" ||
             col.Name == "MoonCollision"))
        {
            string celestialId =
                col.Name == "SunCollision"
                    ? "sun"
                    : "moon";

            if (_breakTargetBlockId != celestialId)
            {
                _breakOverlay?.ResetTarget();

                _breakHitCount = 0;
                _breakTargetBlockId = celestialId;

                _breakMiningPower = 1;
            }

            _breakHitCount++;

            Vector3 celestialPosition =
                ((Node3D)col).GlobalPosition;

            Vector3I animationPosition =
                new Vector3I(
                    Mathf.FloorToInt(celestialPosition.X),
                    Mathf.FloorToInt(celestialPosition.Y),
                    Mathf.FloorToInt(celestialPosition.Z)
                );

            float celestialSize =
                celestialId == "sun"
                    ? 16f
                    : 10f;

            _breakOverlay?.SetCelestialMode(
                celestialPosition,
                new Vector3(
                    celestialSize,
                    celestialSize,
                    celestialSize
                ),
                new Vector3(
                    0f,
                    Mathf.Pi / 4f,
                    0f
                )
            );

            bool celestialShouldBreak =
                _breakOverlay?.UpdateBreak(
                    animationPosition,
                    _breakHitCount,
                    _breakMiningPower
                )
                ??
                (
                    _breakHitCount *
                    _breakMiningPower >=
                    BlockBreakOverlay.TotalStages
                );

            if (celestialShouldBreak)
            {
                GD.Print(
                    $"[Player] BROKE CELESTIAL BODY: {celestialId}"
                );

                var dayNight =
                    GetTree().GetFirstNodeInGroup(
                        "day_night_cycle"
                    );

                if (dayNight is DayNightCycle cycle)
                {
                    cycle.BreakCelestialBody(
                        celestialId
                    );

                    // ---------------------------------------------------------
                    // CELESTIAL DROP
                    // ---------------------------------------------------------

                    string defaultDropItem =
                        celestialId == "sun"
                            ? "sun_shard"
                            : "moon_shard";

                    int dropCount = 1;
                    string dropItem = defaultDropItem;

                    var dropManager =
                        BlockDropManager.Instance;

                    if (dropManager != null)
                    {
                        var rng =
                            new RandomNumberGenerator();

                        rng.Randomize();

                        if (dropManager.TryRollDrop(
                            celestialId,
                            rng,
                            out string jsonDropItem,
                            out int jsonDropCount))
                        {
                            dropItem = jsonDropItem;
                            dropCount = jsonDropCount;

                            GD.Print(
                                $"[Player] Celestial JSON drop: " +
                                $"{dropCount}x {dropItem}"
                            );
                        }
                        else
                        {
                            dropCount = 0;

                            GD.Print(
                                $"[Player] Celestial drop roll failed: " +
                                $"{celestialId}"
                            );
                        }
                    }
                    else
                    {
                        dropCount = 1;

                        GD.PrintErr(
                            "[Player] BlockDropManager unavailable. " +
                            $"Using fallback drop: 1x {dropItem}"
                        );
                    }

                    if (dropCount > 0)
                    {
                        Vector3 dropPosition =
                            ((Node3D)col).GlobalPosition;

                        SpawnItemDrop(
                            dropItem,
                            dropCount,
                            dropPosition
                        );
                    }
                }

                ResetBreak();
            }

            return;
        }

        // ---------------------------------------------------------
        // MOB
        // ---------------------------------------------------------

        if (col is Mob mob)
        {
            string mobHeldItemId = _inventory.Slots[MainInvSize + _selectedSlot].IsEmpty
                ? "" : _inventory.Slots[MainInvSize + _selectedSlot].ItemId;
            bool wasAlive = mob.Health > 0f;
            if (wasAlive)
            {
                mob.TakeDamage(
                    ToolDefinition.GetCombatDamage(mobHeldItemId),
                    GlobalPosition,
                    this
                );

                ToolDefinition.ToolType heldType = ToolDefinition.GetToolType(mobHeldItemId);
                if (HasPerk("perk_widows_wine") &&
                    (heldType is ToolDefinition.ToolType.Sword or
                        ToolDefinition.ToolType.Dagger or ToolDefinition.ToolType.Club))
                    TriggerWidowsWineWave();

                // All hand-held weapons lose durability on a successful hit.
                if (heldType is ToolDefinition.ToolType.Sword or
                    ToolDefinition.ToolType.Dagger or ToolDefinition.ToolType.Club)
                    DamageHeldToolDurability(1);
            }

            ResetBreak();
            return;
        }

        // ---------------------------------------------------------
        // CHUNK
        // ---------------------------------------------------------

        if (col == null ||
            !col.HasMeta("chunk"))
        {
            ResetBreak();
            return;
        }

        Chunk chunk =
            (Chunk)col.GetMeta("chunk").AsGodotObject();

        Vector3 tPos =
            _rayCast.GetCollisionPoint()
            - _rayCast.GetCollisionNormal() * 0.5f;

        Vector3 lPos =
            tPos - chunk.GlobalPosition;

        int bx = Mathf.FloorToInt(lPos.X);
        int by = Mathf.FloorToInt(lPos.Y);
        int bz = Mathf.FloorToInt(lPos.Z);

        // ---------------------------------------------------------
        // GET TARGET BLOCK
        // ---------------------------------------------------------

        BlockState b =
            chunk.GetBlock(
                bx,
                by,
                bz
            );

        if (b.IsAir())
        {
            ResetBreak();
            return;
        }

        InventorySlot selectedSlot = _inventory.Slots[MainInvSize + _selectedSlot];
        string heldItemId = selectedSlot.IsEmpty ? "" : selectedSlot.ItemId;
        ItemResource heldItemResource =
            string.IsNullOrEmpty(heldItemId)
                ? null
                : ItemRegistry.Instance?.GetItem(heldItemId);

        // Stone-family blocks cannot be mined by hand or with unrelated
        // tools in Survival. The hammer is explicitly accepted as an
        // effective pickaxe by ToolDefinition. Creative remains unrestricted.
        bool isStoneFamilyBlock = b.BlockId is
            "stone" or "soft_stone" or "denser_stone" or "deep_stone" or
            "rock" or "soft_rock" or "denser_rock" or "deep_rock";

        if ((gm == null || !gm.IsCreate) &&
            isStoneFamilyBlock &&
            !ToolDefinition.IsEffectiveTool(
                ToolDefinition.GetToolType(heldItemId),
                ToolDefinition.ToolType.Pickaxe))
        {
            ResetBreak();
            return;
        }

        // A held chisel removes exactly the 2x2x2 sub-block under the
        // crosshair. The remaining bit mask is written through Chunk.SetBlock,
        // so normal chunk persistence saves the sculpted state.

        if (heldItemResource != null && heldItemResource.IsChisel)
        {
            BlockResource targetResource =
                BlockRegistry.Instance?.GetBlock(b.BlockId);

            if (targetResource != null && targetResource.CanChisel &&
                !( (b.BlockId == "sand" || b.BlockId == "gravel" || b.BlockId == "snow") &&
                   b.LayerHeight > 0 && b.LayerHeight < 16))
            {
                Vector3 hitInsideBlock =
                    _rayCast.GetCollisionPoint()
                    - _rayCast.GetCollisionNormal() * 0.001f
                    - chunk.GlobalPosition
                    - new Vector3(bx, by, bz);

                int halfX = hitInsideBlock.X >= 0.5f ? 1 : 0;
                int halfY = hitInsideBlock.Y >= 0.5f ? 1 : 0;
                int halfZ = hitInsideBlock.Z >= 0.5f ? 1 : 0;
                int bitIndex = halfX + (halfZ * 2) + (halfY * 4);

                if (b.IsBitActive(bitIndex))
                {
                    b.SetBit(bitIndex, false);
                    if (b.BitMask == 0)
                    {
                        Vector3 chiselDropPosition =
                            chunk.GlobalPosition +
                            new Vector3(bx + 0.5f, by + 0.5f, bz + 0.5f);

                        if (IsTreeLeavesBlock(b.BlockId))
                        {
                            RollLeafDrops(b.BlockId, chiselDropPosition, false);
                        }
                        else
                        {
                            var (chiselDropId, chiselDropCount) = GetDrop(b.BlockId);
                            if (!string.IsNullOrEmpty(chiselDropId) && chiselDropCount > 0)
                                SpawnItemDrop(chiselDropId, chiselDropCount, chiselDropPosition);
                        }

                        RollBambooLeafBonus(b, chiselDropPosition, false);
                        chunk.SetBlock(bx, by, bz, BlockState.Air);
                    }
                    else
                    {
                        chunk.SetBlock(bx, by, bz, b);
                    }

                    _breakOverlay?.ResetTarget();
                    _breakHitCount = 0;
                    _breakTargetBlockId = b.BlockId;
                    DamageHeldToolDurability(1);
                }

                ResetBreak();
                return;
            }
        }

        // Crops are harvested directly instead of using normal block mining.
        Vector3I cropWorldPosition = new Vector3I(
            chunk.ChunkPosition.X * Chunk.SIZE + bx,
            chunk.ChunkPosition.Y * Chunk.HEIGHT + by,
            chunk.ChunkPosition.Z * Chunk.SIZE + bz
        );

        if (CropManager.Instance != null &&
            CropManager.Instance.TryHarvest(
                cropWorldPosition,
                out string cropDrop,
                out int cropCount,
                out string cropBonusDrop,
                out int cropBonusCount))
        {
            Vector3 cropDropPosition = chunk.GlobalPosition +
                new Vector3(bx + 0.5f, by + 0.5f, bz + 0.5f);

            SpawnItemDrop(cropDrop, cropCount, cropDropPosition);
            if (!string.IsNullOrEmpty(cropBonusDrop) && cropBonusCount > 0)
                SpawnItemDrop(cropBonusDrop, cropBonusCount, cropDropPosition + Vector3.Up * 0.15f);
            ResetBreak();
            return;
        }

        // =========================================================
        // INSTANT-BREAK NON-CROP PLANTS AND GROUND ITEMS
        // =========================================================

        BlockResource plantResource =
            BlockRegistry.Instance?.GetBlock(b.BlockId);

        if (plantResource != null &&
            (plantResource.IsCross || plantResource.IsFlatGround))
        {
            var (plantDrop, plantCount) = GetDrop(b.BlockId);

            if (!string.IsNullOrEmpty(plantDrop) && plantCount > 0)
            {
                if (gm != null && gm.IsCreate)
                {
                    AddItemToInventory(plantDrop, plantCount);
                }
                else
                {
                    Vector3 plantDropPosition =
                        chunk.GlobalPosition +
                        new Vector3(bx + 0.5f, by + 0.5f, bz + 0.5f);

                    SpawnItemDrop(plantDrop, plantCount, plantDropPosition);
                }
            }

            chunk.SetBlock(bx, by, bz, BlockState.Air);
            _worldStats?.RecordBlockBroken();
            if (gm == null || !gm.IsCreate)
                DamageHeldToolDurability(GetBlockToolDurabilityCost(heldItemId, b.BlockId));
            ResetBreak();
            return;
        }

        // ---------------------------------------------------------
        // BEDROCK
        // ---------------------------------------------------------

        if (b.BlockId == "bedrock" &&
            gm != null &&
            gm.IsSurvival)
        {
            ResetBreak();
            return;
        }

        // ---------------------------------------------------------
        // BOMB
        // ---------------------------------------------------------

        if (b.BlockId == "bomb")
        {
            Vector3I bombWorldPosition =
                new Vector3I(
                    Mathf.FloorToInt(
                        chunk.GlobalPosition.X
                    ) + bx,

                    Mathf.FloorToInt(
                        chunk.GlobalPosition.Y
                    ) + by,

                    Mathf.FloorToInt(
                        chunk.GlobalPosition.Z
                    ) + bz
                );

            chunk.SetBlock(
                bx,
                by,
                bz,
                BlockState.Air
            );

            // Mining the block behaves like normal block breaking: it drops
            // an ordinary bomb item. Like any bomb item left on the ground,
            // it will arm itself after it settles.
            Vector3 bombDropPosition = new Vector3(
                bombWorldPosition.X + 0.5f,
                bombWorldPosition.Y + 0.5f,
                bombWorldPosition.Z + 0.5f);
            SpawnItemDrop("bomb", 1, bombDropPosition);

            ResetBreak();
            return;
        }

        // ---------------------------------------------------------
        // CREATIVE
        // ---------------------------------------------------------

        if (gm != null && gm.IsCreate)
        {
            Vector3 creativeDropPosition =
                chunk.GlobalPosition +
                new Vector3(bx + 0.5f, by + 0.5f, bz + 0.5f);

            if (b.BlockId == "death_cross")
            {
                string quote = ((char)34).ToString();
                string crossName = "Cross " + quote +
                    GetDeathCrossDetail(b, "death:name:", "Unknown") + quote + " " + quote +
                    GetDeathCrossDetail(b, "death:cause:", "Unknown cause") + quote + " " + quote +
                    GetDeathCrossDetail(b, "death:coordinates:", "Unknown coordinates") + quote;
                int remainingCrosses = AddItemToInventory("death_cross", 1, null, crossName);
                if (remainingCrosses > 0)
                    SpawnItemDrop("death_cross", remainingCrosses, creativeDropPosition, customName: crossName);
            }
            else if (IsTreeLeavesBlock(b.BlockId))
            {
                // Leaves never drop themselves; each species rolls its own rewards.
                RollLeafDrops(b.BlockId, creativeDropPosition, true);
            }
            else
            {
                var (dropIdC, dropCountC) = GetDrop(b.BlockId);

                if (!string.IsNullOrEmpty(dropIdC) &&
                    dropCountC > 0 &&
                    dropIdC is not ("rose" or "dandelion" or "clover"))
                {
                    AddItemToInventory(dropIdC, dropCountC);
                }
            }

            RollBambooLeafBonus(b, creativeDropPosition, true);

            var overlayC =
    OverlayRegistry.Instance?
        .GetOverlayFromBlockState(b);

if (overlayC != null &&
    !string.IsNullOrEmpty(overlayC.ItemId))
{
    AddItemToInventory(
        overlayC.ItemId,
        Mathf.Max(1, overlayC.DropCount)
    );
}
Vector3I brokenWorldPosition = new Vector3I(
    Mathf.FloorToInt(chunk.GlobalPosition.X) + bx,
    Mathf.FloorToInt(chunk.GlobalPosition.Y) + by,
    Mathf.FloorToInt(chunk.GlobalPosition.Z) + bz);

if (IsBambooSegment(b.BlockId))
{
    BreakBambooAbove(brokenWorldPosition, true);
}

if (b.BlockId == "kiln")
{
    DropKilnContents(brokenWorldPosition);
}
else if (b.BlockId is "crate" or "barrel" or "mysterybox")
{
    DropContainerContents(brokenWorldPosition, b.BlockId);
}
            RemoveDoorPartner(brokenWorldPosition, b);
            chunk.SetBlock(
                bx,
                by,
                bz,
                BlockState.Air
            );
            _worldStats?.RecordBlockBroken();

            ResetBreak();
            return;
        }

        // ---------------------------------------------------------
        // NORMAL BREAKING / MINING
        // ---------------------------------------------------------

        var blockWorldPos =
            new Vector3I(
                Mathf.FloorToInt(tPos.X),
                Mathf.FloorToInt(tPos.Y),
                Mathf.FloorToInt(tPos.Z)
            );

        // Silk Touch can collect the transient fire state as an item rather
        // than simply erasing it. Other tools retain the normal fire behavior.
        bool silkTouchCanCollect = heldItemResource != null &&
            heldItemResource.GetToolTraitMagnitude("silk") > 0f &&
            b.BlockId is not ("oak_door" or "barricade" or "kiln" or "crate" or "barrel");

        if (b.BlockId == "fire")
        {
            if (silkTouchCanCollect)
            {
                string silkFireId = SilkBlockItem.CreateItemId(b);
                if (!string.IsNullOrEmpty(silkFireId))
                    SpawnItemDrop(silkFireId, 1,
                        chunk.GlobalPosition + new Vector3(bx + 0.5f, by + 0.5f, bz + 0.5f));
                DamageHeldToolDurability(1);
            }

            chunk.SetBlock(bx, by, bz, BlockState.Air);
            _worldStats?.RecordBlockBroken();
            ResetBreak();
            return;
        }

        if (blockWorldPos != _breakTargetBlock ||
            b.BlockId != _breakTargetBlockId)
        {
            _breakOverlay?.ResetTarget();

            _breakHitCount = 0;

            _breakTargetBlock =
                blockWorldPos;

            _breakTargetBlockId =
                b.BlockId;

            _breakMiningPower =
                ToolDefinition.GetEffectiveMiningPower(
                    b.BlockId,
                    heldItemId
                );
        }

        _breakHitCount++;

        bool shouldBreak =
            _breakOverlay?.UpdateBreak(
                blockWorldPos,
                _breakHitCount,
                _breakMiningPower,
                BlockRegistry.Instance?.GetBlock(b.BlockId)
            )
            ??
            (
                _breakHitCount *
                _breakMiningPower >=
                BlockBreakOverlay.TotalStages
            );

        if (shouldBreak)
        {
            string silkDropId = silkTouchCanCollect
                ? SilkBlockItem.CreateItemId(b)
                : "";
            var (drop, dropCount) = silkTouchCanCollect
                ? (silkDropId, string.IsNullOrEmpty(silkDropId) ? 0 : 1)
                : IsTreeLeavesBlock(b.BlockId)
                    ? ((string)null, 0)
                    : GetDrop(b.BlockId, heldItemId);

            Vector3 dropWorldPos =
                chunk.GlobalPosition +
                new Vector3(
                    bx + 0.5f,
                    by + 0.5f,
                    bz + 0.5f
                );

            if (b.BlockId == "death_cross")
            {
                string quote = ((char)34).ToString();
                string crossName = "Cross " + quote +
                    GetDeathCrossDetail(b, "death:name:", "Unknown") + quote + " " + quote +
                    GetDeathCrossDetail(b, "death:cause:", "Unknown cause") + quote + " " + quote +
                    GetDeathCrossDetail(b, "death:coordinates:", "Unknown coordinates") + quote;
                int remainingCrosses = AddItemToInventory("death_cross", 1, null, crossName);
                if (remainingCrosses > 0)
                    SpawnItemDrop("death_cross", remainingCrosses, dropWorldPos, customName: crossName);
            }
            else if (b.BlockId == "item_display")
            {
                string displayedItemId = GetPlacedDisplayItemId(b);
                if (!string.IsNullOrEmpty(displayedItemId))
                {
                    int remaining = AddItemToInventory(displayedItemId, 1);
                    if (remaining > 0)
                        SpawnItemDrop(displayedItemId, remaining, dropWorldPos);
                }
            }
            else if (silkTouchCanCollect)
            {
                if (!string.IsNullOrEmpty(drop) && dropCount > 0)
                    SpawnItemDrop(drop, dropCount, dropWorldPos);
            }
            else if (IsTreeLeavesBlock(b.BlockId))
            {
                // Leaves never drop themselves; each species rolls its own rewards.
                RollLeafDrops(b.BlockId, dropWorldPos, false);
            }
            else if (!string.IsNullOrEmpty(drop) &&
                     dropCount > 0 &&
                     drop is not ("rose" or "dandelion" or "clover"))
            {
                SpawnItemDrop(drop, dropCount, dropWorldPos);
            }

            if (!silkTouchCanCollect)
            {
                RollBambooLeafBonus(b, dropWorldPos, false);

                var overlay =
                    OverlayRegistry.Instance?.GetOverlayFromBlockState(b);

                if (overlay != null && !string.IsNullOrEmpty(overlay.ItemId))
                {
                    SpawnItemDrop(
                        overlay.ItemId,
                        Mathf.Max(1, overlay.DropCount),
                        dropWorldPos
                    );
                }
            }
Vector3I brokenWorldPosition = new Vector3I(
    Mathf.FloorToInt(chunk.GlobalPosition.X) + bx,
    Mathf.FloorToInt(chunk.GlobalPosition.Y) + by,
    Mathf.FloorToInt(chunk.GlobalPosition.Z) + bz);

if (!silkTouchCanCollect && IsBambooSegment(b.BlockId))
{
    BreakBambooAbove(brokenWorldPosition, false);
}

if (!silkTouchCanCollect && b.BlockId == "kiln")
{
    DropKilnContents(brokenWorldPosition);
}
else if (!silkTouchCanCollect &&
         (b.BlockId is "crate" or "barrel" or "mysterybox"))
{
    DropContainerContents(brokenWorldPosition, b.BlockId);
}
            if (!silkTouchCanCollect)
                RemoveDoorPartner(brokenWorldPosition, b);
            chunk.SetBlock(
                bx,
                by,
                bz,
                BlockState.Air
            );
            _worldStats?.RecordBlockBroken();

            DamageHeldToolDurability(
                GetBlockToolDurabilityCost(heldItemId, b.BlockId));

            ResetBreak();
        }
    }

    // =========================================================================
    // BOMB
    // =========================================================================

    public bool TryDetonateBombAtCrosshair()
    {
        if (_rayCast == null || !_rayCast.IsColliding())
            return false;

        Node collider = _rayCast.GetCollider() as Node;
        if (collider == null || !collider.HasMeta("chunk"))
            return false;

        Chunk chunk = collider.GetMeta("chunk").AsGodotObject() as Chunk;
        if (chunk == null)
            return false;

        Vector3 blockPoint = _rayCast.GetCollisionPoint()
            - _rayCast.GetCollisionNormal() * 0.5f
            - chunk.GlobalPosition;

        int bx = Mathf.FloorToInt(blockPoint.X);
        int by = Mathf.FloorToInt(blockPoint.Y);
        int bz = Mathf.FloorToInt(blockPoint.Z);
        BlockState target = chunk.GetBlock(bx, by, bz);
        if (target.BlockId != "bomb")
            return false;

        Vector3I worldPosition = new Vector3I(
            chunk.ChunkPosition.X * Chunk.SIZE + bx,
            chunk.ChunkPosition.Y * Chunk.HEIGHT + by,
            chunk.ChunkPosition.Z * Chunk.SIZE + bz);

        // Right-click primes the placed block in place. It remains a full
        // block-sized visual entity while flashing, then explodes.
        ChunkManager.Instance?.SetBlockAtWorld(worldPosition, BlockState.Air);
        var primedBomb = new PrimedBomb();
        GetTree().CurrentScene.AddChild(primedBomb);
        primedBomb.GlobalPosition = new Vector3(
            worldPosition.X + 0.5f,
            worldPosition.Y + 0.5f,
            worldPosition.Z + 0.5f);
        ResetBreak();
        return true;
    }

    // Explosion destruction uses the same drop tables as normal mining.
    // This keeps ore/stone conversion and custom JSON drops consistent.
    public void SpawnExplosionBlockDrop(BlockState block, Vector3 dropPosition)
    {
        if (block.IsAir() || block.BlockId == "bedrock")
            return;

        if (IsTreeLeavesBlock(block.BlockId))
        {
            RollLeafDrops(block.BlockId, dropPosition, false);
            return;
        }

        var (dropId, dropCount) = GetDrop(block.BlockId);
        if (!string.IsNullOrEmpty(dropId) && dropCount > 0 &&
            dropId is not ("rose" or "dandelion" or "clover"))
            SpawnItemDrop(dropId, dropCount, dropPosition);

        RollBambooLeafBonus(block, dropPosition, false);

        var overlay = OverlayRegistry.Instance?.GetOverlayFromBlockState(block);
        if (overlay != null && !string.IsNullOrEmpty(overlay.ItemId))
            SpawnItemDrop(overlay.ItemId, Mathf.Max(1, overlay.DropCount), dropPosition);
    }

    private void ExplodeBomb(Vector3I center, int radius = 3)
    {
        ChunkManager.Instance?.ExplodeAtWorld(center, radius, 12f);
    }

    // =========================================================================
    // TOOL DURABILITY
    // =========================================================================

    private void DamageHeldToolDurability(int amount = 1)
    {
        if (_inventory?.Slots == null)
            return;

        var slot = _inventory.Slots[MainInvSize + _selectedSlot];
        if (slot == null || slot.IsEmpty)
            return;

        var item = ItemRegistry.Instance?.GetItem(slot.ItemId);
        if (item == null || !item.HasDurability)
            return;

        float unbreakingChance = item.GetToolTraitMagnitude("unbreaking");
        if (unbreakingChance > 0f && _dropRng.Randf() < Mathf.Clamp(unbreakingChance, 0f, 1f))
            return;

        slot.CurrentDurability -= Mathf.Max(1, amount);
        if (slot.CurrentDurability <= 0)
            slot.Clear();

        FireChanged();
        RefreshAllSlotVisuals();
    }

    // Correctly used tools lose one durability; a tool used on the wrong
    // block loses two. Hand mining does not consume tool durability.
    private int GetBlockToolDurabilityCost(string heldItemId, string blockId)
    {
        var item = ItemRegistry.Instance?.GetItem(heldItemId);
        if (item == null || !item.HasDurability)
            return 0;

        BlockResource target = BlockRegistry.Instance?.GetBlock(blockId);
        if (item.IsChisel)
            return target != null && target.CanChisel ? 1 : 2;

        ToolDefinition.ToolType heldTool = ToolDefinition.GetToolType(heldItemId);
        if (heldTool == ToolDefinition.ToolType.Hand)
            return 2;

        ToolDefinition.ToolType requiredTool = ToolDefinition.GetRequiredTool(blockId);
        return ToolDefinition.IsEffectiveTool(heldTool, requiredTool) ? 1 : 2;
    }

    // =========================================================================
    // BREAK STATE
    // =========================================================================

    private void ResetBreak()
    {
        _breakOverlay?.HideOverlay();

        _breakHitCount = 0;

        _breakTargetBlock =
            new Vector3I(
                int.MinValue,
                0,
                0
            );

        _breakTargetBlockId = "";
    }

    private void SyncBreakOverlayPosition()
    {
        if (!_rayCast.IsColliding())
            return;

        var col =
            _rayCast.GetCollider() as Node;

        if (col == null ||
            !col.HasMeta("chunk"))
        {
            return;
        }

        Vector3 tPos =
            _rayCast.GetCollisionPoint()
            - _rayCast.GetCollisionNormal() * 0.5f;

        _breakOverlay?.SyncPosition(
            new Vector3I(
                Mathf.FloorToInt(tPos.X),
                Mathf.FloorToInt(tPos.Y),
                Mathf.FloorToInt(tPos.Z)
            )
        );
    }

    private bool IsStoryShovelGravelTarget()
    {
        if (_rayCast == null || !_rayCast.IsColliding() || _inventory?.Slots == null)
            return false;
        InventorySlot selected = _inventory.Slots[MainInvSize + _selectedSlot];
        if (selected == null || selected.IsEmpty ||
            ToolDefinition.GetToolType(selected.ItemId) != ToolDefinition.ToolType.Shovel)
            return false;

        Node collider = _rayCast.GetCollider() as Node;
        if (collider == null || !collider.HasMeta("chunk"))
            return false;
        Chunk chunk = collider.GetMeta("chunk").AsGodotObject() as Chunk;
        if (chunk == null)
            return false;

        Vector3 inside = _rayCast.GetCollisionPoint() -
            _rayCast.GetCollisionNormal() * 0.001f;
        Vector3 local = inside - chunk.GlobalPosition;
        Vector3I cell = new(
            Mathf.FloorToInt(local.X),
            Mathf.FloorToInt(local.Y),
            Mathf.FloorToInt(local.Z));
        return chunk.GetBlock(cell.X, cell.Y, cell.Z).BlockId == "gravel";
    }

    private bool TryBreakPlacedItemDisplayAtCrosshair()
    {
        if (_rayCast == null || !_rayCast.IsColliding())
            return false;
        Node collider = _rayCast.GetCollider() as Node;
        if (collider == null || !collider.HasMeta("chunk"))
            return false;
        Chunk chunk = collider.GetMeta("chunk").AsGodotObject() as Chunk;
        if (chunk == null)
            return false;

        Vector3 local = _rayCast.GetCollisionPoint() - chunk.GlobalPosition;
        if (!TryFindItemDisplayAtPoint(chunk, local, out Vector3I cell, out BlockState block))
            return false;

        Vector3I world = new(
            chunk.ChunkPosition.X * Chunk.SIZE + cell.X,
            chunk.ChunkPosition.Y * Chunk.HEIGHT + cell.Y,
            chunk.ChunkPosition.Z * Chunk.SIZE + cell.Z);
        string itemId = GetPlacedDisplayItemId(block);
        int? durability = TryGetPlacedDisplayInt(block, "display:durability:", out int storedDurability)
            ? storedDurability : null;
        int ammo = TryGetPlacedDisplayInt(block, "display:ammo:", out int storedAmmo)
            ? storedAmmo : 0;
        string customName = GetPlacedDisplayString(block, "display:name:");
        ChunkManager.Instance?.SetBlockAtWorld(world, BlockState.Air);
        if (!string.IsNullOrEmpty(itemId))
        {
            int remaining = AddItemToInventory(itemId, 1, durability, customName, ammo);
            if (remaining > 0)
            {
                var pickup = new ItemPickup
                {
                    ItemId = itemId,
                    Count = remaining,
                    CurrentDurability = durability ?? 0,
                    CustomName = customName,
                    AmmoInMagazine = ammo,
                    TossVelocity = Vector3.Up * 1.2f
                };
                Node parent = GetTree().CurrentScene ?? GetTree().Root;
                parent.AddChild(pickup);
                pickup.GlobalPosition = new Vector3(world.X + 0.5f, world.Y + 0.1f, world.Z + 0.5f);
            }
        }
        _worldStats?.RecordBlockBroken();
        ShowFeedback("Picked up " +
            (ItemRegistry.Instance?.GetItem(itemId)?.DisplayName ?? itemId));
        return true;
    }

    private bool TryFindItemDisplayAtPoint(
        Chunk chunk,
        Vector3 localPoint,
        out Vector3I foundCell,
        out BlockState foundBlock)
    {
        foundCell = default;
        foundBlock = BlockState.Air;
        Vector3I baseCell = new(
            Mathf.FloorToInt(localPoint.X),
            Mathf.FloorToInt(localPoint.Y),
            Mathf.FloorToInt(localPoint.Z));

        const float inset = 0.125f;
        const float tolerance = 0.05f;
        for (int dx = -1; dx <= 1; dx++)
        for (int dy = -1; dy <= 1; dy++)
        for (int dz = -1; dz <= 1; dz++)
        {
            Vector3I candidate = baseCell + new Vector3I(dx, dy, dz);
            if (candidate.X < 0 || candidate.X >= Chunk.SIZE ||
                candidate.Y < 0 || candidate.Y >= Chunk.HEIGHT ||
                candidate.Z < 0 || candidate.Z >= Chunk.SIZE)
                continue;

            BlockState block = chunk.GetBlock(candidate.X, candidate.Y, candidate.Z);
            if (block.BlockId != "item_display")
                continue;

            int planePixels = TryGetPlacedDisplayInt(block, "display:plane_pixels:", out int parsed)
                ? parsed : 1;
            float plane = candidate.Y + planePixels / 16f;
            bool onPlane;
            switch (block.Rotation)
            {
                case 0:
                case 1:
                    onPlane = Mathf.Abs(localPoint.Y - plane) <= tolerance &&
                        localPoint.X >= candidate.X + inset - tolerance &&
                        localPoint.X <= candidate.X + 1f - inset + tolerance &&
                        localPoint.Z >= candidate.Z + inset - tolerance &&
                        localPoint.Z <= candidate.Z + 1f - inset + tolerance;
                    break;
                case 2:
                case 3:
                    plane = candidate.Z + planePixels / 16f;
                    onPlane = Mathf.Abs(localPoint.Z - plane) <= tolerance &&
                        localPoint.X >= candidate.X + inset - tolerance &&
                        localPoint.X <= candidate.X + 1f - inset + tolerance &&
                        localPoint.Y >= candidate.Y + inset - tolerance &&
                        localPoint.Y <= candidate.Y + 1f - inset + tolerance;
                    break;
                default:
                    plane = candidate.X + planePixels / 16f;
                    onPlane = Mathf.Abs(localPoint.X - plane) <= tolerance &&
                        localPoint.Y >= candidate.Y + inset - tolerance &&
                        localPoint.Y <= candidate.Y + 1f - inset + tolerance &&
                        localPoint.Z >= candidate.Z + inset - tolerance &&
                        localPoint.Z <= candidate.Z + 1f - inset + tolerance;
                    break;
            }

            if (!onPlane)
                continue;
            foundCell = candidate;
            foundBlock = block;
            return true;
        }
        return false;
    }

    private static bool TryGetPlacedDisplayInt(BlockState block, string prefix, out int value)
    {
        value = 0;
        if (block.Features == null)
            return false;
        foreach (string feature in block.Features)
        {
            if (!string.IsNullOrEmpty(feature) &&
                feature.StartsWith(prefix, StringComparison.Ordinal) &&
                int.TryParse(feature.Substring(prefix.Length), out value))
                return true;
        }
        return false;
    }

    private static string GetPlacedDisplayString(BlockState block, string prefix)
    {
        if (block.Features == null)
            return "";
        foreach (string feature in block.Features)
        {
            if (!string.IsNullOrEmpty(feature) &&
                feature.StartsWith(prefix, StringComparison.Ordinal))
                return Uri.UnescapeDataString(feature.Substring(prefix.Length));
        }
        return "";
    }

    private static string GetPlacedDisplayItemId(BlockState block)
    {
        if (block.Features == null)
            return "";
        foreach (string feature in block.Features)
        {
            const string prefix = "display:item:";
            if (!string.IsNullOrEmpty(feature) &&
                feature.StartsWith(prefix, StringComparison.Ordinal))
                return feature.Substring(prefix.Length);
        }
        return "";
    }

    private bool TryPlaceHeldItemDisplay()
    {
        if (_rayCast == null || !_rayCast.IsColliding() ||
            _inventory?.Slots == null || IsMounted)
            return false;

        int selectedIndex = MainInvSize + _selectedSlot;
        if (selectedIndex < 0 || selectedIndex >= _inventory.Slots.Length)
            return false;
        InventorySlot selected = _inventory.Slots[selectedIndex];
        if (selected == null || selected.IsEmpty)
            return false;

        Node collider = _rayCast.GetCollider() as Node;
        if (collider == null || !collider.HasMeta("chunk"))
            return false;
        Chunk chunk = collider.GetMeta("chunk").AsGodotObject() as Chunk;
        if (chunk == null)
            return false;

        Vector3 normal = _rayCast.GetCollisionNormal();
        Vector3 hitPoint = _rayCast.GetCollisionPoint();
        // Nudge into the neighboring cell so custom shapes whose face lies
        // inside a block still place on the correct side at exact boundaries.
        Vector3 targetPoint = hitPoint + normal * 0.951f;
        Vector3I targetCell = new(
            Mathf.FloorToInt(targetPoint.X),
            Mathf.FloorToInt(targetPoint.Y),
            Mathf.FloorToInt(targetPoint.Z));

        ChunkManager manager = ChunkManager.Instance;
        if (manager == null || !manager.GetBlockAtWorld(targetCell).IsAir() ||
            IsActorOccupyingBlockCell(targetCell))
            return false;

        byte face = normal.Y > 0.5f ? (byte)0
            : normal.Y < -0.5f ? (byte)1
            : normal.Z < -0.5f ? (byte)2
            : normal.Z > 0.5f ? (byte)3
            : normal.X > 0.5f ? (byte)4
            : (byte)5;

        string itemId = selected.ItemId;
        float supportPlane = face switch
        {
            0 => hitPoint.Y + 1f / 16f,
            1 => hitPoint.Y - 1f / 16f,
            2 => hitPoint.Z - 1f / 16f,
            3 => hitPoint.Z + 1f / 16f,
            4 => hitPoint.X + 1f / 16f,
            _ => hitPoint.X - 1f / 16f
        };
        int targetAxis = face switch
        {
            0 or 1 => targetCell.Y,
            2 or 3 => targetCell.Z,
            _ => targetCell.X
        };
        int planePixels = Mathf.RoundToInt((supportPlane - targetAxis) * 16f);

        var displayFeatures = new List<string>
        {
            "display:item:" + itemId,
            "display:plane_pixels:" + planePixels.ToString()
        };
        if (selected.CurrentDurability > 0)
            displayFeatures.Add("display:durability:" + selected.CurrentDurability);
        if (selected.AmmoInMagazine > 0)
            displayFeatures.Add("display:ammo:" + selected.AmmoInMagazine);
        if (!string.IsNullOrEmpty(selected.CustomName))
            displayFeatures.Add("display:name:" + Uri.EscapeDataString(selected.CustomName));

        manager.SetBlockAtWorld(targetCell, new BlockState
        {
            BlockId = "item_display",
            BitMask = 0xFF,
            Rotation = face,
            LayerHeight = 16,
            Features = displayFeatures.ToArray()
        });

        selected.Count--;
        if (selected.Count <= 0)
            selected.Clear();
        FireChanged();

        string displayName = ItemRegistry.Instance?.GetItem(itemId)?.DisplayName ?? itemId;
        ShowFeedback("Placed " + displayName);
        return true;
    }

    // Shovel right-click converts grass or dirt into a path surface.
    private bool TryCreatePathAtCrosshair()
    {
        if (_rayCast == null || !_rayCast.IsColliding()) return false;
        InventorySlot selected = _inventory.Slots[MainInvSize + _selectedSlot];
        if (selected.IsEmpty || ToolDefinition.GetToolType(selected.ItemId) != ToolDefinition.ToolType.Shovel)
            return false;

        Node collider = _rayCast.GetCollider() as Node;
        if (collider == null || !collider.HasMeta("chunk")) return false;
        Chunk chunk = collider.GetMeta("chunk").AsGodotObject() as Chunk;
        if (chunk == null) return false;
        Vector3 hit = _rayCast.GetCollisionPoint() - _rayCast.GetCollisionNormal() * 0.001f;
        Vector3 local = hit - chunk.GlobalPosition;
        Vector3I cell = new(Mathf.FloorToInt(local.X), Mathf.FloorToInt(local.Y), Mathf.FloorToInt(local.Z));
        BlockState target = chunk.GetBlock(cell.X, cell.Y, cell.Z);
        Vector3I world = new(
            chunk.ChunkPosition.X * Chunk.SIZE + cell.X,
            chunk.ChunkPosition.Y * Chunk.HEIGHT + cell.Y,
            chunk.ChunkPosition.Z * Chunk.SIZE + cell.Z);
        ChunkManager manager = ChunkManager.Instance;
        if (manager == null) return false;

        // A shovel right-click on a burning wood pile puts the flames out.
        if (CampfireUtils.IsKindling(target) && CampfireUtils.IsLit(target))
        {
            CampfireUtils.SetLit(ref target, false);
            manager.SetBlockAtWorld(world, target);
            manager.SaveCampfireBlockState(world);
            DamageHeldToolDurability(1);
            ShowFeedback("Campfire extinguished");
            return true;
        }

        // Sand, gravel and snow are true 16-pixel ground layers. A shovel
        // removes exactly one pixel per right-click; the final pixel drops
        // the original block item. Chiseled shapes are deliberately excluded.
        bool layerable = target.BlockId == "sand" ||
                         target.BlockId == "gravel" ||
                         target.BlockId == "snow";
        if (layerable)
        {
            if (target.BitMask != 0xFF)
                return false;

            int currentHeight = target.LayerHeight == 0 ? 16 : target.LayerHeight;
            if (currentHeight <= 1)
            {
                var (dropId, dropCount) = GetDrop(target.BlockId);
                manager.SetBlockAtWorld(world, BlockState.Air);
                if (!string.IsNullOrEmpty(dropId) && dropCount > 0)
                    SpawnItemDrop(dropId, dropCount,
                        new Vector3(world.X + 0.5f, world.Y + 0.1f, world.Z + 0.5f));
            }
            else
            {
                target.LayerHeight = (byte)(currentHeight - 1);
                manager.SetBlockAtWorld(world, target);
            }

            DamageHeldToolDurability(1);
            return true;
        }

        if (target.BlockId != "grass_block" && target.BlockId != "dirt") return false;
        manager.SetBlockAtWorld(world, new BlockState("path"));
        DamageHeldToolDurability();
        return true;
    }

    // =========================================================================
    // OAK LOG PILE
    // =========================================================================

    private static int GetOakLogPileCount(BlockState state)
        => CampfireUtils.GetLogCount(state);

    private static void SetOakLogPileCount(ref BlockState state, int count)
        => CampfireUtils.SetLogCount(ref state, count);

    // Place one cookable item into the first available campfire position.
    // Each slot and its timer are saved directly on the wood-pile block.
    private bool TryPlaceCampfireFoodAtCrosshair()
    {
        if (_rayCast == null || !_rayCast.IsColliding() || _inventory?.Slots == null)
            return false;

        InventorySlot hand = _inventory.Slots[MainInvSize + _selectedSlot];
        if (hand == null || hand.IsEmpty || RecipeManager.Instance == null ||
            !RecipeManager.Instance.TryGetCampfireCookingRecipe(hand.ItemId, out _, out _))
            return false;

        Node collider = _rayCast.GetCollider() as Node;
        if (collider == null || !collider.HasMeta("chunk"))
            return false;

        Chunk chunk = collider.GetMeta("chunk").AsGodotObject() as Chunk;
        ChunkManager manager = ChunkManager.Instance;
        if (chunk == null || manager == null)
            return false;

        Vector3 inside = _rayCast.GetCollisionPoint() -
            _rayCast.GetCollisionNormal() * 0.001f;
        Vector3 local = inside - chunk.GlobalPosition;
        Vector3I cell = new(
            Mathf.FloorToInt(local.X),
            Mathf.FloorToInt(local.Y),
            Mathf.FloorToInt(local.Z));
        Vector3I world = new(
            chunk.ChunkPosition.X * Chunk.SIZE + cell.X,
            chunk.ChunkPosition.Y * Chunk.HEIGHT + cell.Y,
            chunk.ChunkPosition.Z * Chunk.SIZE + cell.Z);

        BlockState pile = manager.GetBlockAtWorld(world);
        if (!CampfireUtils.IsKindling(pile))
            return false;

        int freeSlot = -1;
        int pileCount = GetOakLogPileCount(pile);
        for (int i = 0; i < 4; i++)
        {
            if (ChunkManager.GetCampfireSlotTopPixels(i, pileCount) <= 0)
                continue;

            string prefix = $"campfire:slot{i}=";
            bool occupied = false;
            if (pile.Features != null)
                foreach (string feature in pile.Features)
                    if (feature != null && feature.StartsWith(prefix, StringComparison.Ordinal))
                    {
                        occupied = true;
                        break;
                    }
            if (!occupied)
            {
                freeSlot = i;
                break;
            }
        }

        if (freeSlot < 0)
        {
            ShowFeedback("No open cooking spots");
            return true;
        }

        pile.AddFeature($"campfire:slot{freeSlot}={hand.ItemId}");
        pile.AddFeature($"campfire:time{freeSlot}=0");
        manager.SetBlockAtWorld(world, pile);

        hand.Count--;
        if (hand.Count <= 0)
            hand.Clear();
        FireChanged();
        RefreshAllSlotVisuals();
        ShowFeedback("Placed on the campfire");
        return true;
    }

    // Fire starters light a wood pile as a non-spreading campfire. Used
    // anywhere else, they place an ordinary fire block in the adjacent air cell.
    private bool TryIgniteOakLogPileAtCrosshair()
    {
        if (_rayCast == null || !_rayCast.IsColliding() || _inventory?.Slots == null)
            return false;

        InventorySlot hand = _inventory.Slots[MainInvSize + _selectedSlot];
        if (hand == null || hand.IsEmpty)
            return false;

        ItemResource heldItem = ItemRegistry.Instance?.GetItem(hand.ItemId);
        if (heldItem == null || !heldItem.CanIgnite)
            return false;

        Node collider = _rayCast.GetCollider() as Node;
        if (collider == null || !collider.HasMeta("chunk"))
            return false;

        Chunk chunk = collider.GetMeta("chunk").AsGodotObject() as Chunk;
        ChunkManager manager = ChunkManager.Instance;
        if (chunk == null || manager == null)
            return false;

        Vector3 inside = _rayCast.GetCollisionPoint() -
            _rayCast.GetCollisionNormal() * 0.001f;
        Vector3 local = inside - chunk.GlobalPosition;
        Vector3I cell = new(
            Mathf.FloorToInt(local.X),
            Mathf.FloorToInt(local.Y),
            Mathf.FloorToInt(local.Z));
        Vector3I world = new(
            chunk.ChunkPosition.X * Chunk.SIZE + cell.X,
            chunk.ChunkPosition.Y * Chunk.HEIGHT + cell.Y,
            chunk.ChunkPosition.Z * Chunk.SIZE + cell.Z);

        BlockState target = manager.GetBlockAtWorld(world);
        if (CampfireUtils.IsKindling(target))
        {
            if (CampfireUtils.IsLit(target))
            {
                ShowFeedback("This wood pile is already burning");
                return true;
            }

            CampfireUtils.SetLit(ref target, true);
            manager.SetBlockAtWorld(world, target);
            bool respawnSaved = manager.SaveCampfireRespawn(world);
            if (GameModeManager.Instance?.IsCreate != true)
                DamageHeldToolDurability(1);
            ShowFeedback(respawnSaved ? "Campfire lit! Respawn set" : "Campfire lit!");
            return true;
        }

        // The fire item also works on ordinary blocks. Place the flame in
        // the cell immediately outside the face that was clicked.
        Vector3 normal = _rayCast.GetCollisionNormal();
        Vector3I face = new(
            Mathf.RoundToInt(normal.X),
            Mathf.RoundToInt(normal.Y),
            Mathf.RoundToInt(normal.Z));
        if (face == Vector3I.Zero)
            face = Vector3I.Up;

        Vector3I firePosition = world + face;
        BlockState destination = manager.GetBlockAtWorld(firePosition);
        if (destination.BlockId == "fire")
        {
            ShowFeedback("Already burning");
            return true;
        }
        if (!destination.IsAir())
            return false;

        var fire = new BlockState("fire");
        BlockResource targetResource = BlockRegistry.Instance?.GetBlock(target.BlockId);
        if (targetResource != null && targetResource.IsFlammable &&
            !(CampfireUtils.IsKindling(target) && CampfireUtils.IsLit(target)))
        {
            fire.AddFeature($"fire:burn={world.X},{world.Y},{world.Z}");
        }

        manager.SetBlockAtWorld(firePosition, fire);
        if (manager.GetBlockAtWorld(firePosition).BlockId != "fire")
            return false;
        if (GameModeManager.Instance?.IsCreate != true)
            DamageHeldToolDurability(1);
        ShowFeedback("Fire started!");
        return true;
    }

    // Sneak-right-click adds one log to a pile; an empty hand removes one.
    // All oak log sizes add one cuboid, while removal always yields Oak Tiny Log.
    private bool TryInteractOakLogPile()
    {
        if (_rayCast == null || !_rayCast.IsColliding() ||
            !(Input.IsActionPressed("crouch") || _toggleSneakActive))
            return false;

        Node collider = _rayCast.GetCollider() as Node;
        if (collider == null || !collider.HasMeta("chunk"))
            return false;

        Chunk chunk = collider.GetMeta("chunk").AsGodotObject() as Chunk;
        ChunkManager manager = chunk?.GetParent() as ChunkManager;
        if (chunk == null || manager == null)
            return false;

        Vector3 inside = _rayCast.GetCollisionPoint() -
            _rayCast.GetCollisionNormal() * 0.001f;
        Vector3 local = inside - chunk.GlobalPosition;
        Vector3I cell = new(
            Mathf.FloorToInt(local.X),
            Mathf.FloorToInt(local.Y),
            Mathf.FloorToInt(local.Z));

        Vector3I world = new(
            chunk.ChunkPosition.X * Chunk.SIZE + cell.X,
            chunk.ChunkPosition.Y * Chunk.HEIGHT + cell.Y,
            chunk.ChunkPosition.Z * Chunk.SIZE + cell.Z);

        BlockState pile = manager.GetBlockAtWorld(world);
        if (!CampfireUtils.IsKindling(pile))
            return false;

        InventorySlot hand = _inventory.Slots[MainInvSize + _selectedSlot];
        int count = GetOakLogPileCount(pile);

        if (hand.IsEmpty)
        {
            if (count <= 0)
                return true;

            string tinyLogId = CampfireUtils.GetTinyLogItemId(pile.BlockId);
            if (AddItemToInventory(tinyLogId, 1) > 0)
            {
                ShowFeedback($"No inventory space for a {tinyLogId.Replace('_', ' ')}");
                return true;
            }

            count--;
            if (count == 0)
                manager.SetBlockAtWorld(world, BlockState.Air);
            else
            {
                SetOakLogPileCount(ref pile, count);
                manager.SetBlockAtWorld(world, pile);
            }

            ShowFeedback($"Removed 1 {CampfireUtils.GetSpecies(pile.BlockId)} tiny log");
            return true;
        }

        bool isMatchingKindlingLog =
            CampfireUtils.IsLogItemForKindling(hand.ItemId, pile.BlockId);

        if (!isMatchingKindlingLog)
            return true;

        if (count >= 8)
        {
            ShowFeedback($"{CampfireUtils.GetSpecies(pile.BlockId)} Kindling is full");
            return true;
        }

        bool consumeLog = GameModeManager.Instance?.IsCreate != true;
        if (consumeLog)
        {
            if (hand.Count <= 0)
                return true;

            hand.Count--;
            if (hand.Count <= 0)
                hand.Clear();

            FireChanged();
        }

        count++;
        SetOakLogPileCount(ref pile, count);
        manager.SetBlockAtWorld(world, pile);
        ShowFeedback($"{CampfireUtils.GetSpecies(pile.BlockId)} Kindling: {count}/8");
        return true;
    }

    // =========================================================================
    // BUILDER'S WAND
    // =========================================================================

    private void DamageEarthStaffDurability()
    {
        if (_inventory?.Slots == null)
            return;

        int slotIndex = MainInvSize + _selectedSlot;
        if (slotIndex < 0 || slotIndex >= _inventory.Slots.Length)
            return;

        InventorySlot slot = _inventory.Slots[slotIndex];
        if (slot == null || slot.IsEmpty || slot.ItemId != "earth_staff")
            return;

        // Older saves may already contain an Earth Staff from before it
        // gained durability. Treat that legacy zero as a fresh full staff.
        if (slot.CurrentDurability <= 0)
            slot.CurrentDurability =
                ItemRegistry.Instance?.GetItem("earth_staff")?.MaxDurability ?? 200;

        DamageHeldToolDurability(1);
    }

    private bool IsBuilderWandSelected()
    {
        if (_selectedBlockId == "wand" || _selectedBlockId == "earth_staff")
            return true;

        string toolType = ItemRegistry.Instance?.GetItem(_selectedBlockId)?.ToolType ?? "";
        return string.Equals(toolType, "Wand", StringComparison.OrdinalIgnoreCase);
    }

    // Extends the clicked block's connected face by one layer. The source
    // blocks are sampled in the plane of the clicked face, and each matching
    // source state is copied one cell outward along the face normal.
    private void UseBuildersWand()
    {
        _placeSwingTimer = PlaceSwingDuration;

        GameModeManager gameMode = GameModeManager.Instance;
        if (gameMode != null && gameMode.IsStory)
            return;

        if (_rayCast == null || !_rayCast.IsColliding())
            return;

        Node collider = _rayCast.GetCollider() as Node;
        if (collider == null || !collider.HasMeta("chunk"))
            return;

        Chunk hitChunk = collider.GetMeta("chunk").AsGodotObject() as Chunk;
        ChunkManager chunkManager = hitChunk?.GetParent() as ChunkManager;
        if (chunkManager == null)
            return;

        Vector3 hitNormal = _rayCast.GetCollisionNormal();
        Vector3 insideHit = _rayCast.GetCollisionPoint() - hitNormal * 0.001f;
        Vector3I clickedPosition = new(
            Mathf.FloorToInt(insideHit.X),
            Mathf.FloorToInt(insideHit.Y),
            Mathf.FloorToInt(insideHit.Z));

        BlockState clickedState = chunkManager.GetBlockAtWorld(clickedPosition);
        if (clickedState.IsAir())
            return;

        BlockResource clickedResource =
            BlockRegistry.Instance?.GetBlock(clickedState.BlockId);

        // The first version is for solid buildable blocks. Liquids, plants,
        // and multi-cell doors need different placement rules.
        if (clickedResource == null ||
            !clickedResource.IsSolid ||
            clickedResource.IsLiquid ||
            clickedState.BlockId == "oak_door")
        {
            ShowFeedback("Wand needs a solid block face");
            return;
        }

        Vector3I faceNormal = GetWandFaceNormal(hitNormal);
        if (faceNormal == Vector3I.Zero)
            return;

        bool consumeBlocks = gameMode == null || !gameMode.IsCreate;
        int availableBlocks = consumeBlocks
            ? _inventory.GetItemCount(clickedState.BlockId)
            : int.MaxValue;

        if (availableBlocks <= 0)
        {
            ShowFeedback("No matching blocks in inventory");
            return;
        }

        // The two axes that lie within the clicked face. Flood-fill only in
        // these directions, so the wand builds one planar layer rather than
        // spreading into the wall or floor's depth.
        Vector3I planeAxisA;
        Vector3I planeAxisB;
        if (faceNormal.X != 0)
        {
            planeAxisA = Vector3I.Up;
            planeAxisB = new Vector3I(0, 0, 1);
        }
        else if (faceNormal.Y != 0)
        {
            planeAxisA = new Vector3I(1, 0, 0);
            planeAxisB = new Vector3I(0, 0, 1);
        }
        else
        {
            planeAxisA = new Vector3I(1, 0, 0);
            planeAxisB = Vector3I.Up;
        }

        Vector3I[] planeDirections =
        {
            planeAxisA, -planeAxisA, planeAxisB, -planeAxisB
        };

        var pending = new Queue<Vector3I>();
        var visited = new HashSet<Vector3I>();
        var placements = new List<(Vector3I Position, BlockState State)>();

        pending.Enqueue(clickedPosition);

        // Bound a pathological scan across enormous uninterrupted surfaces,
        // while allowing ordinary inventory stacks and large builds to work.
        int maxVisited = consumeBlocks
            ? (int)Math.Min(65536L, Math.Max(256L, (long)availableBlocks * 16L))
            : 65536;

        while (pending.Count > 0 &&
               visited.Count < maxVisited &&
               placements.Count < availableBlocks)
        {
            Vector3I sourcePosition = pending.Dequeue();
            if (!visited.Add(sourcePosition))
                continue;

            BlockState sourceState = chunkManager.GetBlockAtWorld(sourcePosition);
            if (sourceState.IsAir() ||
                sourceState.BlockId != clickedState.BlockId)
                continue;

            Vector3I destination = sourcePosition + faceNormal;

            // Never create blocks in unloaded chunks, replace existing blocks,
            // or place a block inside the player's immediate space.
            if (chunkManager.IsWorldPositionLoaded(destination) &&
                chunkManager.GetBlockAtWorld(destination).IsAir() &&
                !IsActorOccupyingBlockCell(destination))
            {
                Vector3 destinationCenter = new(
                    destination.X + 0.5f,
                    destination.Y + 0.5f,
                    destination.Z + 0.5f);

                if (destinationCenter.DistanceTo(GlobalPosition) >= 0.9f)
                {
                    if (sourceState.Features != null)
                        sourceState.Features = (string[])sourceState.Features.Clone();

                    placements.Add((destination, sourceState));
                }
            }

            foreach (Vector3I direction in planeDirections)
            {
                Vector3I neighbor = sourcePosition + direction;
                if (visited.Contains(neighbor))
                    continue;

                BlockState neighborState = chunkManager.GetBlockAtWorld(neighbor);
                if (!neighborState.IsAir() &&
                    neighborState.BlockId == clickedState.BlockId)
                {
                    pending.Enqueue(neighbor);
                }
            }
        }

        if (placements.Count == 0)
        {
            ShowFeedback("No open space on that face");
            return;
        }

        int placedCount = 0;
        foreach (var placement in placements)
        {
            // Recheck the destination in case another system changed it
            // during the operation.
            if (!chunkManager.GetBlockAtWorld(placement.Position).IsAir() ||
                IsActorOccupyingBlockCell(placement.Position))
                continue;

            chunkManager.SetBlockAtWorld(placement.Position, placement.State);
            _worldStats?.RecordBlockPlaced();
                GrantExperience(1);
            placedCount++;
        }

        if (consumeBlocks && placedCount > 0)
        {
            _inventory.RemoveItem(clickedState.BlockId, placedCount);
            if (_selectedBlockId == "earth_staff")
                DamageEarthStaffDurability();
        }

        if (placedCount > 0)
        {
            string blockName = clickedResource.DisplayName;
            ShowFeedback($"Wand placed {placedCount} {blockName}");
        }
    }

    private static Vector3I GetWandFaceNormal(Vector3 normal)
    {
        if (normal.LengthSquared() < 0.0001f)
            return Vector3I.Zero;

        float x = Mathf.Abs(normal.X);
        float y = Mathf.Abs(normal.Y);
        float z = Mathf.Abs(normal.Z);

        if (x >= y && x >= z)
            return new Vector3I(normal.X >= 0f ? 1 : -1, 0, 0);

        if (y >= x && y >= z)
            return new Vector3I(0, normal.Y >= 0f ? 1 : -1, 0);

        return new Vector3I(0, 0, normal.Z >= 0f ? 1 : -1);
    }

    // =========================================================================
    // PLACE BLOCK
    // =========================================================================

    private bool IsActorOccupyingBlockCell(Vector3I cell)
    {
        PhysicsDirectSpaceState3D space = GetWorld3D()?.DirectSpaceState;
        if (space == null)
            return false;

        var probe = new BoxShape3D
        {
            Size = new Vector3(0.98f, 0.98f, 0.98f)
        };
        var query = new PhysicsShapeQueryParameters3D
        {
            Shape = probe,
            Transform = new Transform3D(
                Basis.Identity,
                new Vector3(cell.X + 0.5f, cell.Y + 0.5f, cell.Z + 0.5f)),
            CollisionMask = uint.MaxValue,
            CollideWithBodies = true,
            CollideWithAreas = false,
            Margin = 0f
        };

        foreach (Godot.Collections.Dictionary hit in space.IntersectShape(query, 32))
        {
            Node collider = hit["collider"].AsGodotObject() as Node;
            while (collider != null)
            {
                if (collider.IsInGroup("player") || collider.IsInGroup("mobs"))
                    return true;
                collider = collider.GetParent();
            }
        }

        return false;
    }

    private void TryPlaceBlock()
    {
        if (IsBuilderWandSelected())
        {
            UseBuildersWand();
            return;
        }

        // Restore the quick arm thrust used when attempting to place a block.
        _placeSwingTimer = PlaceSwingDuration;

        if (!_rayCast.IsColliding() || string.IsNullOrEmpty(_selectedBlockId))
            return;

        var gm = GameModeManager.Instance;
        if (gm != null && gm.IsStory)
            return;

        if (TryPlaceWallChalkAtCrosshair())
            return;

        bool consume = gm == null || !gm.IsCreate;

        var col = _rayCast.GetCollider() as Node;
        if (col == null || !col.HasMeta("chunk"))
            return;

        Chunk hitChunk = (Chunk)col.GetMeta("chunk").AsGodotObject();
        if (hitChunk == null) return;

        Vector3 hitPosition = _rayCast.GetCollisionPoint()
            - _rayCast.GetCollisionNormal() * 0.5f;

        Vector3I hitBlockPosition = new Vector3I(
            Mathf.FloorToInt(hitPosition.X),
            Mathf.FloorToInt(hitPosition.Y),
            Mathf.FloorToInt(hitPosition.Z)
        );

        var cm = hitChunk.GetParent() as ChunkManager;
        if (cm == null) return;

        // Any crafted or basic scythe can till soil.
        string selectedToolType = ItemRegistry.Instance?.GetItem(_selectedBlockId)?.ToolType ?? "";
        if (_selectedBlockId == "scythe" || _selectedBlockId == "hoe" ||
            string.Equals(selectedToolType, "Scythe", StringComparison.OrdinalIgnoreCase))
        {
            if (CropManager.Instance != null &&
                CropManager.Instance.TryUseScythe(hitBlockPosition))
                ShowFeedback("Soil tilled");
            return;
        }

        bool hasSilkBlockState = SilkBlockItem.TryDecode(
            _selectedBlockId, out BlockState silkBlockState);

        // Tree seeds place the matching sapling block while keeping the
        // inventory item name separate from the planted world block.
        string placementBlockId = hasSilkBlockState
            ? silkBlockState.BlockId
            : _selectedBlockId switch
            {
                "acorn" => "sapling",
                "birch_seed" => "birch_sapling",
                _ => _selectedBlockId
            };

        string coalOreFeature = null;
        if (_selectedBlockId.StartsWith("coal_ore_", StringComparison.Ordinal) &&
            int.TryParse(_selectedBlockId.Substring("coal_ore_".Length), out int coalLevel) &&
            coalLevel >= 1 && coalLevel <= 4)
        {
            int coalMask = OverlayRegistry.GetCoalMaskForLevel(coalLevel);
            coalOreFeature = OverlayRegistry.GetCoalMaskFeature(coalMask);
            placementBlockId = "stone";
        }

        string copperOreFeature = null;
        if (_selectedBlockId.StartsWith("copper_ore_", StringComparison.Ordinal) &&
            int.TryParse(_selectedBlockId.Substring("copper_ore_".Length), out int copperLevel) &&
            copperLevel >= 1 && copperLevel <= 4)
        {
            int copperMask = OverlayRegistry.GetCopperMaskForLevel(copperLevel);
            copperOreFeature = OverlayRegistry.GetCopperMaskFeature(copperMask);
            placementBlockId = "stone";
        }

        // Seeds: plant on the farmland block being targeted.
        if (_selectedBlockId is "wheat_seed" or "corn_seed" or "tomato_seed")
        {
            if (IsActorOccupyingBlockCell(hitBlockPosition + Vector3I.Up))
                return;

            if (CropManager.Instance != null &&
                CropManager.Instance.TryPlant(_selectedBlockId, hitBlockPosition))
            {
                _worldStats?.RecordBlockPlaced();
                GrantExperience(1);
                if (consume)
                    _inventory.RemoveItem(_selectedBlockId, 1);
            }
            else
            {
                ShowFeedback("Seeds need empty space above tilled soil");
            }
            return;
        }

        if (consume && !_inventory.HasItem(_selectedBlockId, 1))
            return;

        if (!BlockRegistry.Instance.BlockExists(placementBlockId))
        {
            ShowFeedback($"{_selectedBlockId} can't be placed");
            return;
        }

        if (TryPlaceChiseledShape(placementBlockId, cm, consume))
            return;

        Vector3 worldTarget = _rayCast.GetCollisionPoint()
            + _rayCast.GetCollisionNormal() * 0.5f;

        Vector3I placementCell = new(
            Mathf.FloorToInt(worldTarget.X),
            Mathf.FloorToInt(worldTarget.Y),
            Mathf.FloorToInt(worldTarget.Z));

        if (IsActorOccupyingBlockCell(placementCell))
            return;

        Vector3 center = new(
            placementCell.X + 0.5f,
            placementCell.Y + 0.5f,
            placementCell.Z + 0.5f
        );

        if (center.DistanceTo(GlobalPosition) < 0.9f)
            return;

        // Ladders attach to the side of a supporting block. Rotation stores
        // the outward direction from the support toward the ladder/player:
        // 0 = north (-Z), 1 = east (+X), 2 = south (+Z), 3 = west (-X).
        if (IsLadderBlockId(placementBlockId))
        {
            Vector3I faceNormal = GetWandFaceNormal(_rayCast.GetCollisionNormal());
            if (faceNormal.Y != 0 || faceNormal == Vector3I.Zero)
            {
                ShowFeedback("Ladders must be placed on a wall");
                return;
            }

            BlockState supportState = cm.GetBlockAtWorld(hitBlockPosition);
            BlockResource supportResource = BlockRegistry.Instance?.GetBlock(supportState.BlockId);
            if (supportState.IsAir() || supportResource == null ||
                !supportResource.IsSolid || supportResource.IsLiquid)
            {
                ShowFeedback("Ladders need a solid supporting block");
                return;
            }

            Vector3I ladderPosition = hitBlockPosition + faceNormal;
            if (!cm.GetBlockAtWorld(ladderPosition).IsAir() ||
                IsActorOccupyingBlockCell(ladderPosition))
            {
                ShowFeedback("That space is occupied");
                return;
            }

            Vector3 ladderCenter = new(
                ladderPosition.X + 0.5f,
                ladderPosition.Y + 0.5f,
                ladderPosition.Z + 0.5f);
            if (ladderCenter.DistanceTo(GlobalPosition) < 0.9f)
                return;

            // The model's thin panel occupies the face toward its support.
            // This rotation leaves its broad climbing surface facing the player.
            byte ladderRotation =
                faceNormal.Z < 0 ? (byte)0 :
                faceNormal.X > 0 ? (byte)1 :
                faceNormal.Z > 0 ? (byte)2 : (byte)3;

            cm.SetBlockAtWorld(ladderPosition, new BlockState
            {
                BlockId = placementBlockId,
                BitMask = 0xFF,
                Rotation = ladderRotation,
                Features = Array.Empty<string>()
            });

            _worldStats?.RecordBlockPlaced();
                GrantExperience(1);
            if (consume)
                _inventory.RemoveItem(_selectedBlockId, 1);
            return;
        }

        // A barricade uses the same two-cell, thin-panel placement as a door.
        // Its plank count is saved on both halves so damage persists.
        if (placementBlockId == "barricade")
        {
            Vector3I barricadeBottom = new(
                Mathf.FloorToInt(worldTarget.X),
                Mathf.FloorToInt(worldTarget.Y),
                Mathf.FloorToInt(worldTarget.Z));
            Vector3I barricadeTop = barricadeBottom + Vector3I.Up;

            if (!cm.GetBlockAtWorld(barricadeBottom).IsAir() ||
                !cm.GetBlockAtWorld(barricadeTop).IsAir() ||
                IsActorOccupyingBlockCell(barricadeBottom) ||
                IsActorOccupyingBlockCell(barricadeTop))
            {
                ShowFeedback("Barricade needs two empty blocks");
                return;
            }

            Vector3 topCenter = new(
                barricadeTop.X + 0.5f,
                barricadeTop.Y + 0.5f,
                barricadeTop.Z + 0.5f);
            if (center.DistanceTo(GlobalPosition) < 0.9f ||
                topCenter.DistanceTo(GlobalPosition) < 0.9f)
                return;

            Vector3 facingVector = -GlobalTransform.Basis.Z;
            facingVector.Y = 0f;
            facingVector = facingVector.LengthSquared() > 0.0001f
                ? facingVector.Normalized()
                : Vector3.Forward;

            string facing;
            byte barricadeRotation;
            if (Mathf.Abs(facingVector.X) > Mathf.Abs(facingVector.Z))
            {
                facing = facingVector.X >= 0f ? "east" : "west";
                barricadeRotation = 1;
            }
            else
            {
                facing = facingVector.Z >= 0f ? "south" : "north";
                barricadeRotation = 0;
            }

            cm.SetBlockAtWorld(
                barricadeBottom,
                BarricadeUtils.CreatePartState(
                    barricadeRotation, facing, BarricadeUtils.MaxPlanks, false));
            cm.SetBlockAtWorld(
                barricadeTop,
                BarricadeUtils.CreatePartState(
                    barricadeRotation, facing, BarricadeUtils.MaxPlanks, true));

            _worldStats?.RecordBlockPlaced();
            _worldStats?.RecordBlockPlaced();
            GrantExperience(2);
            if (consume)
                _inventory.RemoveItem(_selectedBlockId, 1);
            return;
        }

        // Doors occupy two vertical cells and use one inventory item.
        // The upper half is tagged so the mesh uses the matching 16px of
        // the 16x32 door texture.
        if (placementBlockId == "oak_door")
        {
            Vector3I doorBottom = new Vector3I(
                Mathf.FloorToInt(worldTarget.X),
                Mathf.FloorToInt(worldTarget.Y),
                Mathf.FloorToInt(worldTarget.Z));
            Vector3I doorTop = doorBottom + Vector3I.Up;

            if (!cm.GetBlockAtWorld(doorBottom).IsAir() ||
                !cm.GetBlockAtWorld(doorTop).IsAir() ||
                IsActorOccupyingBlockCell(doorBottom) ||
                IsActorOccupyingBlockCell(doorTop))
            {
                ShowFeedback("Door needs two empty blocks");
                return;
            }

            Vector3 topCenter = new Vector3(
                doorTop.X + 0.5f, doorTop.Y + 0.5f, doorTop.Z + 0.5f);
            if (center.DistanceTo(GlobalPosition) < 0.9f ||
                topCenter.DistanceTo(GlobalPosition) < 0.9f)
                return;

            // Minecraft-style placement: the door faces the direction
            // the player is looking. Its 3px panel is placed against the
            // near edge of the cell (6.5px from center).
            Vector3 facingVector = -GlobalTransform.Basis.Z;
            facingVector.Y = 0f;
            facingVector = facingVector.Normalized();

            string facing;
            byte doorRotation;
            if (Mathf.Abs(facingVector.X) > Mathf.Abs(facingVector.Z))
            {
                facing = facingVector.X >= 0f ? "east" : "west";
                doorRotation = 1;
            }
            else
            {
                facing = facingVector.Z >= 0f ? "south" : "north";
                doorRotation = 0;
            }

            Vector3I leftOffset = facing switch
            {
                "north" => new Vector3I(-1, 0, 0),
                "south" => new Vector3I(1, 0, 0),
                "east" => new Vector3I(0, 0, -1),
                _ => new Vector3I(0, 0, 1)
            };
            Vector3I rightOffset = -leftOffset;

            // Match Minecraft's double-door rule first: when a same-facing
            // door sits beside this one with its handle toward us, use the
            // opposite hinge so the two handles meet in the middle.
            BlockState leftDoorNeighbor = cm.GetBlockAtWorld(doorBottom + leftOffset);
            BlockState rightDoorNeighbor = cm.GetBlockAtWorld(doorBottom + rightOffset);
            bool leftNeighborMatches = leftDoorNeighbor.BlockId == "oak_door" &&
                leftDoorNeighbor.HasFeature($"door:facing:{facing}") &&
                !leftDoorNeighbor.HasFeature("door:hinge:right");
            bool rightNeighborMatches = rightDoorNeighbor.BlockId == "oak_door" &&
                rightDoorNeighbor.HasFeature($"door:facing:{facing}") &&
                rightDoorNeighbor.HasFeature("door:hinge:right");

            int leftSolids = CountDoorSideSolids(cm, doorBottom + leftOffset);
            int rightSolids = CountDoorSideSolids(cm, doorBottom + rightOffset);
            bool hingeLeft;
            if (leftNeighborMatches)
                hingeLeft = false;
            else if (rightNeighborMatches)
                hingeLeft = true;
            else if (leftSolids != rightSolids)
                hingeLeft = leftSolids > rightSolids;
            else
            {
                Vector3 toPlayer = GlobalPosition - center;
                float playerOnLeft = toPlayer.X * leftOffset.X + toPlayer.Z * leftOffset.Z;
                hingeLeft = playerOnLeft >= 0f;
            }

            string facingFeature = $"door:facing:{facing}";
            string hingeFeature = hingeLeft ? "door:hinge:left" : "door:hinge:right";

            BlockState lowerDoor = new BlockState
            {
                BlockId = "oak_door",
                BitMask = 0xFF,
                Rotation = doorRotation,
                Features = new[] { facingFeature, hingeFeature }
            };
            BlockState upperDoor = new BlockState
            {
                BlockId = "oak_door",
                BitMask = 0xFF,
                Rotation = doorRotation,
                Features = new[] { facingFeature, hingeFeature, "door:upper" }
            };

            cm.SetBlockAtWorld(doorBottom, lowerDoor);
            cm.SetBlockAtWorld(doorTop, upperDoor);
            _worldStats?.RecordBlockPlaced();
                GrantExperience(1);
            if (consume)
                _inventory.RemoveItem(_selectedBlockId, 1);
            return;
        }

        Vector3I targetCell = new Vector3I(
            Mathf.FloorToInt(worldTarget.X),
            Mathf.FloorToInt(worldTarget.Y),
            Mathf.FloorToInt(worldTarget.Z));
        Chunk targetChunk = cm.GetOrCreateChunkForEditAtWorld(targetCell);
        if (targetChunk == null) return;

        Vector3 localPosition = worldTarget - targetChunk.GlobalPosition;
        BlockResource placedResource = BlockRegistry.Instance.GetBlock(placementBlockId);

        // Clover is a true ground plant in every mode: it must always sit
        // directly above a dirt block. Other cross plants keep the survival
        // dirt/grass/soil rule and the existing Create-mode freedom.
        bool isClover = placedResource?.BlockId == "clover";
        if (isClover || (consume && placedResource != null && placedResource.IsCross))
        {
            Vector3I plantCell = new Vector3I(
                Mathf.FloorToInt(worldTarget.X),
                Mathf.FloorToInt(worldTarget.Y),
                Mathf.FloorToInt(worldTarget.Z)
            );
            Vector3I groundCell = plantCell + new Vector3I(0, -1, 0);
            Vector3 groundWorld = new Vector3(
                groundCell.X, groundCell.Y, groundCell.Z
            );

            Chunk groundChunk = cm.GetOrCreateChunkForEditAtWorld(groundCell);
            if (groundChunk == null)
            {
                if (isClover)
                    ShowFeedback("Clover can only be planted on plantable ground.");
                return;
            }

            Vector3 groundLocal = groundWorld - groundChunk.GlobalPosition;
            BlockState groundBlock = groundChunk.GetBlock(
                Mathf.FloorToInt(groundLocal.X),
                Mathf.FloorToInt(groundLocal.Y),
                Mathf.FloorToInt(groundLocal.Z)
            );

            bool validGround =
                CropManager.Instance?.IsPlantableGround(groundBlock.BlockId) == true;
            if (!validGround)
            {
                ShowFeedback(isClover
                    ? "Clover can only be planted on plantable ground."
                    : "Plants can only be placed on plantable ground.");
                return;
            }
        }

        byte placementRotation = 0;

        if (placedResource != null && placedResource.IsAxisOrientedLog)
        {
            // Align the log's end-grain axis with the face normal, just like
            // Minecraft logs: floor/ceiling placements are vertical, wall
            // placements point their cut ends toward the player.
            Vector3 normal = _rayCast.GetCollisionNormal();
            float absX = Mathf.Abs(normal.X);
            float absY = Mathf.Abs(normal.Y);
            float absZ = Mathf.Abs(normal.Z);

            if (absY >= absX && absY >= absZ)
                placementRotation = 0; // Y axis
            else if (absX >= absZ)
                placementRotation = 1; // X axis
            else
                placementRotation = 2; // Z axis
        }
        else if (CampfireUtils.IsKindlingBlockId(placementBlockId) ||
                 (placedResource != null &&
                  (placedResource.TextureFront != null ||
                   (placedResource.CanRotate &&
                    !string.IsNullOrWhiteSpace(placedResource.CustomModelPath)))))
        {
            Vector3 towardPlayer = GlobalTransform.Basis.Z;
            if (Mathf.Abs(towardPlayer.X) > Mathf.Abs(towardPlayer.Z))
                placementRotation = towardPlayer.X >= 0f ? (byte)1 : (byte)3;
            else
                placementRotation = towardPlayer.Z >= 0f ? (byte)2 : (byte)0;
        }

        BlockState placedBlock = new BlockState
        {
            BlockId = placementBlockId,
            BitMask = 0xFF,
            Rotation = placementRotation,
            Features = CampfireUtils.IsKindlingBlockId(placementBlockId)
                ? new[] { CampfireUtils.LogCountPrefix + "4" }
                : !string.IsNullOrEmpty(coalOreFeature)
                    ? new[] { coalOreFeature }
                    : !string.IsNullOrEmpty(copperOreFeature)
                        ? new[] { copperOreFeature }
                        : Array.Empty<string>()
        };

        if (hasSilkBlockState)
        {
            placedBlock = silkBlockState;
            placedBlock.Features = silkBlockState.Features == null
                ? Array.Empty<string>()
                : (string[])silkBlockState.Features.Clone();
        }

        int creativeCopySlot = _selectedSlot;

        // Initialize the struct before the conditional TryGetValue call.
        // The lookup can be skipped when a silk-touch state is being placed,
        // so declaring the out variable inside the short-circuit expression
        // leaves it potentially unassigned when used below.
        BlockState copiedState = BlockState.Air;
        bool hasStoredCreativeState =
            !hasSilkBlockState &&
            _creativePickedBlockStates.TryGetValue(creativeCopySlot, out copiedState);

        bool hasCreativeStateCopy =
            hasStoredCreativeState &&
            copiedState.BlockId == placementBlockId &&
            GameModeManager.Instance?.IsCreate == true;

        if (hasCreativeStateCopy)
        {
            placedBlock = copiedState;
            placedBlock.BlockId = placementBlockId;
            placedBlock.Features = copiedState.Features == null
                ? Array.Empty<string>()
                : (string[])copiedState.Features.Clone();
        }

        if (!hasCreativeStateCopy && !hasSilkBlockState && placedResource != null && placedResource.IsLiquid)
        {
            placedBlock.LiquidLevel = 16;
            placedBlock.LiquidSource =
                placementBlockId == "water" || placedResource.IsLiquidSource;
        }

        targetChunk.SetBlock(
            Mathf.FloorToInt(localPosition.X),
            Mathf.FloorToInt(localPosition.Y),
            Mathf.FloorToInt(localPosition.Z),
            placedBlock
        );

        if (hasCreativeStateCopy &&
            _creativePickedContainerContents.TryGetValue(creativeCopySlot, out List<InventorySlot> copiedContents))
        {
            Vector3I placedWorldPosition = new(
                Mathf.FloorToInt(worldTarget.X),
                Mathf.FloorToInt(worldTarget.Y),
                Mathf.FloorToInt(worldTarget.Z));
            ContainerManager.Instance?.SetContainerContents(
                placedWorldPosition, placementBlockId, copiedContents);
        }

        _worldStats?.RecordBlockPlaced();
                GrantExperience(1);

        if (consume)
            _inventory.RemoveItem(_selectedBlockId, 1);
    }

    // =========================================================================
    // PICK BLOCK
    // =========================================================================

    private static List<InventorySlot> CloneInventorySlots(List<InventorySlot> source)
    {
        var copy = new List<InventorySlot>();
        if (source == null)
            return copy;

        foreach (InventorySlot slot in source)
        {
            copy.Add(slot == null ? new InventorySlot() : new InventorySlot
            {
                ItemId = slot.ItemId,
                Count = slot.Count,
                CurrentDurability = slot.CurrentDurability,
                CustomName = slot.CustomName,
                AmmoInMagazine = slot.AmmoInMagazine
            });
        }

        return copy;
    }

    private void PickBlock(bool copyBlockState = false)
    {
        // Don't pick through UI.
        if (_inventoryOpen ||
            _chatOpen ||
            _creativeMenuOpen)
        {
            return;
        }

        if (_inventory == null ||
            _inventory.Slots == null)
        {
            return;
        }

        // Must be looking at an actual chunk block.
        if (!_rayCast.IsColliding())
            return;

        var col =
            _rayCast.GetCollider() as Node;

        if (col == null ||
            !col.HasMeta("chunk"))
        {
            return;
        }

        Chunk chunk =
            (Chunk)col.GetMeta(
                "chunk"
            ).AsGodotObject();

        if (chunk == null)
            return;

        // Find the block we're looking at.
        Vector3 targetPos =
            _rayCast.GetCollisionPoint()
            - _rayCast.GetCollisionNormal() * 0.5f;

        Vector3 localPos =
            targetPos - chunk.GlobalPosition;

        int bx =
            Mathf.FloorToInt(localPos.X);

        int by =
            Mathf.FloorToInt(localPos.Y);

        int bz =
            Mathf.FloorToInt(localPos.Z);

        BlockState block =
            chunk.GetBlock(
                bx,
                by,
                bz
            );

        if (block.IsAir())
            return;

        string blockId =
            block.BlockId;

        if (string.IsNullOrEmpty(blockId))
            return;

        if (copyBlockState)
        {
            // State-copy is intentionally a Create-mode testing tool.
            if (GameModeManager.Instance?.IsCreate != true ||
                BlockRegistry.Instance?.BlockExists(blockId) != true)
                return;

            int hotbarIndex = MainInvSize + _selectedSlot;
            InventorySlot destination = _inventory.Slots[hotbarIndex];
            destination.ItemId = blockId;
            destination.Count = 1;
            destination.CurrentDurability = 0;
            destination.CustomName = "";

            _creativePickedBlockStates[_selectedSlot] = new BlockState
            {
                BlockId = block.BlockId,
                BitMask = block.BitMask,
                Rotation = block.Rotation,
                Features = block.Features == null
                    ? Array.Empty<string>()
                    : (string[])block.Features.Clone(),
                LiquidLevel = block.LiquidLevel,
                LiquidFalling = block.LiquidFalling,
                LiquidSource = block.LiquidSource
            };

            _creativePickedContainerContents.Remove(_selectedSlot);
            Vector3I sourceWorldPosition = new(
                Mathf.FloorToInt(targetPos.X),
                Mathf.FloorToInt(targetPos.Y),
                Mathf.FloorToInt(targetPos.Z));

            ContainerManager containers = ContainerManager.Instance;
            if (containers != null && blockId == ContainerManager.CrateBlockId)
                _creativePickedContainerContents[_selectedSlot] =
                    CloneInventorySlots(containers.GetCrateSlots(sourceWorldPosition));
            else if (containers != null && blockId == ContainerManager.BarrelBlockId)
                _creativePickedContainerContents[_selectedSlot] =
                    CloneInventorySlots(containers.GetBarrelSlots(sourceWorldPosition));
            else if (containers != null && blockId == ContainerManager.MysteryBoxBlockId)
                _creativePickedContainerContents[_selectedSlot] =
                    CloneInventorySlots(containers.GetMysteryBoxSlots(sourceWorldPosition));

            SelectHotbarSlot(_selectedSlot);
            FireChanged();
            RefreshAllSlotVisuals();
            ShowFeedback($"Copied {blockId} with its state");
            return;
        }

        // ---------------------------------------------------------
        // FIRST: HOTBAR
        // ---------------------------------------------------------

        for (int i = 0; i < HotbarSize; i++)
        {
            int inventoryIndex =
                MainInvSize + i;

            var slot =
                _inventory.Slots[
                    inventoryIndex
                ];

            if (slot != null &&
                !slot.IsEmpty &&
                slot.ItemId == blockId)
            {
                SelectHotbarSlot(i);
                RefreshAllSlotVisuals();
                return;
            }
        }

        // ---------------------------------------------------------
        // SECOND: MAIN INVENTORY
        // ---------------------------------------------------------

        for (int i = 0; i < MainInvSize; i++)
        {
            var slot =
                _inventory.Slots[i];

            if (slot == null ||
                slot.IsEmpty ||
                slot.ItemId != blockId)
            {
                continue;
            }

            int hotbarIndex =
                MainInvSize + _selectedSlot;

            var hotbarSlot =
                _inventory.Slots[
                    hotbarIndex
                ];

            (
                hotbarSlot.ItemId,
                slot.ItemId
            ) =
            (
                slot.ItemId,
                hotbarSlot.ItemId
            );

            (
                hotbarSlot.Count,
                slot.Count
            ) =
            (
                slot.Count,
                hotbarSlot.Count
            );

            (
                hotbarSlot.CurrentDurability,
                slot.CurrentDurability
            ) =
            (
                slot.CurrentDurability,
                hotbarSlot.CurrentDurability
            );

            SelectHotbarSlot(
                _selectedSlot
            );

            FireChanged();
            RefreshAllSlotVisuals();

            return;
        }

        // ---------------------------------------------------------
        // CREATE MODE
        // ---------------------------------------------------------

        var gm =
            GameModeManager.Instance;

        if (gm != null && gm.IsCreate)
        {
            if (!BlockRegistry.Instance.BlockExists(
                blockId))
            {
                return;
            }

            int hotbarIndex =
                MainInvSize + _selectedSlot;

            var hotbarSlot =
                _inventory.Slots[
                    hotbarIndex
                ];

            hotbarSlot.ItemId =
                blockId;

            hotbarSlot.Count =
                _inventory.MaxStackSize;

            SelectHotbarSlot(
                _selectedSlot
            );

            FireChanged();
            RefreshAllSlotVisuals();
        }
    }
}