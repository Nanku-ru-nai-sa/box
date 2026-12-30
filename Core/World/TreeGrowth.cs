using Godot;
using System;
using System.Collections.Generic;
using System.Reflection;

/// <summary>
/// Handles renewable tree growth.
///
/// This is intentionally NOT a Godot Node.
/// SeasonManager calls OnDayChanged() once per in-game day.
///
/// Growth is tracked by the tree's root overlay:
///
///   Sapling
///      ↓
///   Twig + root1
///      ↓
///   Tiny Log + root2
///      ↓
///   Small Log + root3
///      ↓
///   Mature Tree + root block
///
/// A tree can advance at most one stage per in-game day.
///
/// root1/root2/root3 are overlays stored on the soil below the tree.
/// The final "root" is a normal full block.
/// </summary>
public partial class TreeGrowth
{
    // ============================================================
    // SETTINGS
    // ============================================================

    private const int WorldMaxY = 288;

    // Only chunks within this distance from the player are checked.
    private const int ChunkScanRadius = 7;

    // ============================================================
    // REFERENCES
    // ============================================================

    private readonly ChunkManager _chunkManager;

    private SeasonManager _seasonManager;

    private bool _initialized;

    // ============================================================
    // CONSTRUCTOR
    // ============================================================

    public TreeGrowth(ChunkManager chunkManager)
    {
        _chunkManager = chunkManager;

        if (_chunkManager == null)
        {
            GD.PrintErr("[TreeGrowth] ChunkManager was null.");
            return;
        }

        FindSeasonManager();

        if (_seasonManager != null)
        {
            _seasonManager.DayChanged += OnDayChanged;
            _initialized = true;

            GD.Print("[TreeGrowth] Initialized.");
        }
        else
        {
            GD.PrintErr("[TreeGrowth] Could not find SeasonManager.");
        }
    }

    // ============================================================
    // CLEANUP
    // ============================================================

    public void Dispose()
    {
        if (_seasonManager != null)
            _seasonManager.DayChanged -= OnDayChanged;

        _initialized = false;
    }

    // ============================================================
    // SEASON MANAGER
    // ============================================================

    private void FindSeasonManager()
    {
        SceneTree tree = Engine.GetMainLoop() as SceneTree;

        if (tree == null)
            return;

        _seasonManager =
            tree.Root.GetNodeOrNull<SeasonManager>("SeasonManager");

        if (_seasonManager != null)
            return;

        _seasonManager =
            tree.Root.GetNodeOrNull<SeasonManager>("/root/SeasonManager");
    }

    // ============================================================
    // DAILY GROWTH
    // ============================================================

    private void OnDayChanged(
        int newDay,
        SeasonManager.Season currentSeason)
    {
        if (!_initialized)
            return;

        if (_chunkManager == null)
            return;

        GrowLoadedTrees();
    }

    // ============================================================
    // FIND LOADED TREES
    // ============================================================

    private void GrowLoadedTrees()
    {
        SceneTree tree = Engine.GetMainLoop() as SceneTree;

        if (tree == null)
            return;

        Node3D player =
            tree.GetFirstNodeInGroup("player") as Node3D;

        if (player == null)
        {
            GD.Print(
                "[TreeGrowth] No player found; skipping daily growth."
            );

            return;
        }

        Vector3I playerChunk =
            _chunkManager.WorldToChunk(
                player.GlobalPosition
            );

        Dictionary<Vector3I, Chunk> loadedChunks =
            GetLoadedChunks();

        if (loadedChunks == null)
        {
            GD.PrintErr(
                "[TreeGrowth] Could not access loaded chunks."
            );

            return;
        }

        // ========================================================
        // FIRST:
        //
        // Find trees that existed BEFORE this growth pass.
        // ========================================================

        List<(Vector3I BasePosition, int Stage, string Species)> treesToGrow =
            new List<(Vector3I BasePosition, int Stage, string Species)>();
        List<Vector3I> bambooToGrow =
            new List<Vector3I>();

        foreach (
            KeyValuePair<Vector3I, Chunk> pair
            in loadedChunks)
        {
            Vector3I chunkPosition = pair.Key;
            Chunk chunk = pair.Value;

            if (chunk == null)
                continue;

            if (
                Mathf.Abs(
                    chunkPosition.X - playerChunk.X
                ) > ChunkScanRadius)
            {
                continue;
            }

            if (
                Mathf.Abs(
                    chunkPosition.Z - playerChunk.Z
                ) > ChunkScanRadius)
            {
                continue;
            }

            int startY =
                Mathf.Max(
                    0,
                    Chunk.HEIGHT - 32
                );

            for (
                int y = startY;
                y < Chunk.HEIGHT;
                y++)
            {
                for (int x = 0; x < Chunk.SIZE; x++)
                {
                    for (int z = 0; z < Chunk.SIZE; z++)
                    {
                        BlockState block =
                            chunk.GetBlock(
                                x,
                                y,
                                z
                            );

                        // ------------------------------------------------
                        // BAMBOO
                        // Each shoot/form advances exactly one step per day.
                        // ------------------------------------------------

                        if (IsBambooPlant(block.BlockId))
                        {
                            Vector3I bambooPosition = new Vector3I(
                                chunkPosition.X * Chunk.SIZE + x,
                                chunkPosition.Y * Chunk.HEIGHT + y,
                                chunkPosition.Z * Chunk.SIZE + z
                            );

                            // Only process the bottom block of each stalk.
                            // Upper blocks are grown from the base automatically.
                            BlockState belowBamboo = _chunkManager.GetBlockAtWorld(
                                bambooPosition + Vector3I.Down
                            );

                            if (block.BlockId == "bamboo_shoot" ||
                                !IsBambooSegment(belowBamboo.BlockId))
                            {
                                bambooToGrow.Add(bambooPosition);
                            }

                            continue;
                        }

                        // ------------------------------------------------
                        // NEW TREE
                        // ------------------------------------------------

                        if (IsTreeSapling(block.BlockId))
                        {
                            Vector3I saplingPosition =
                                new Vector3I(
                                    chunkPosition.X *
                                        Chunk.SIZE + x,

                                    chunkPosition.Y *
                                        Chunk.HEIGHT + y,

                                    chunkPosition.Z *
                                        Chunk.SIZE + z
                                );

                            treesToGrow.Add(
                                (
                                    saplingPosition,
                                    1,
                                    GetTreeSpeciesFromSapling(block.BlockId)
                                )
                            );

                            continue;
                        }

                        // ------------------------------------------------
                        // EXISTING TREE
                        //
                        // Root overlays are the authoritative
                        // growth marker.
                        // ------------------------------------------------

                        int rootStage =
                            GetRootStage(block);

                        if (rootStage <= 0)
                            continue;

                        Vector3I rootPosition =
                            new Vector3I(
                                chunkPosition.X *
                                    Chunk.SIZE + x,

                                chunkPosition.Y *
                                    Chunk.HEIGHT + y,

                                chunkPosition.Z *
                                    Chunk.SIZE + z
                            );

                        Vector3I treeBasePosition =
                            rootPosition + Vector3I.Up;

                        int treeStage =
                            rootStage + 1;

                        treesToGrow.Add(
                            (
                                treeBasePosition,
                                treeStage,
                                GetRootSpecies(block)
                            )
                        );
                    }
                }
            }
        }

        // ========================================================
        // NOW GROW.
        // ========================================================

        int treesFound =
            treesToGrow.Count;

        int treesGrown = 0;

        foreach (
            (Vector3I BasePosition, int Stage, string Species) treeData
            in treesToGrow)
        {
            if (treeData.Stage == 1)
            {
                BlockState currentBlock =
                    _chunkManager.GetBlockAtWorld(
                        treeData.BasePosition
                    );

                if (!IsTreeSapling(currentBlock.BlockId) ||
                    GetTreeSpeciesFromSapling(currentBlock.BlockId) != treeData.Species)
                    continue;
            }
            else
            {
                Vector3I rootPosition =
                    treeData.BasePosition + Vector3I.Down;

                BlockState rootBlock =
                    _chunkManager.GetBlockAtWorld(
                        rootPosition
                    );

                int currentRootStage =
                    GetRootStage(rootBlock);

                int expectedRootStage =
                    treeData.Stage - 1;

                if (currentRootStage != expectedRootStage ||
                    GetRootSpecies(rootBlock) != treeData.Species)
                    continue;
            }

            if (
                TryGrowTree(
                    treeData.BasePosition,
                    treeData.Stage,
                    treeData.Species
                ))
            {
                treesGrown++;
            }
        }

        int bambooGrown = 0;

        foreach (Vector3I bambooBasePosition in bambooToGrow)
        {
            if (TryGrowBamboo(bambooBasePosition))
                bambooGrown++;
        }

        GD.Print(
            $"[TreeGrowth] Daily growth check complete. " +
            $"Trees found: {treesFound}, " +
            $"trees grown: {treesGrown}, " +
            $"bamboo found: {bambooToGrow.Count}, " +
            $"bamboo grown: {bambooGrown}"
        );
    }

    // ============================================================
    // BAMBOO GROWTH
    // ============================================================

    private static bool IsBambooPlant(string blockId)
    {
        return blockId == "bamboo_shoot" || IsBambooSegment(blockId);
    }

    private static bool IsBambooSegment(string blockId)
    {
        return blockId == "bamboo_stick" ||
               blockId == "bamboo" ||
               blockId == "big_bamboo";
    }

    private bool TryGrowBamboo(Vector3I basePosition)
    {
        BlockState baseBlock = _chunkManager.GetBlockAtWorld(basePosition);
        if (!IsBambooPlant(baseBlock.BlockId))
            return false;

        BlockState ground = _chunkManager.GetBlockAtWorld(basePosition + Vector3I.Down);
        BlockResource groundResource = BlockRegistry.Instance?.GetBlock(ground.BlockId);

        if (groundResource == null || !groundResource.IsSolid)
            return false;

        if (!HasGrowthLight(basePosition))
            return false;

        RandomNumberGenerator rng = new RandomNumberGenerator();
        rng.Randomize();

        // The shoot becomes a complete stalk in one growth event.
        // Save its random size and height on the base block so reloads
        // and later daily growth checks keep the same result.
        int targetHeight = GetBambooTargetHeight(baseBlock);

        if (targetHeight < 3 || targetHeight > 7)
        {
            targetHeight = (int)rng.RandiRange(3, 7);

            if (baseBlock.BlockId == "bamboo_shoot")
            {
                int sizeRoll = (int)rng.RandiRange(0, 2);
                baseBlock.BlockId = sizeRoll switch
                {
                    0 => "bamboo_stick",
                    1 => "bamboo",
                    _ => "big_bamboo"
                };
            }

            baseBlock.AddFeature("bamboo:height:" + targetHeight);
            _chunkManager.SetBlockAtWorld(basePosition, baseBlock);
        }

        string segmentBlockId = baseBlock.BlockId;
        if (!IsBambooSegment(segmentBlockId))
            return false;

        // If this is an older partially-grown stalk, finish it in this
        // same growth event rather than adding only one segment per day.
        int currentHeight = 0;
        while (basePosition.Y + currentHeight < WorldMaxY)
        {
            BlockState segment = _chunkManager.GetBlockAtWorld(
                basePosition + new Vector3I(0, currentHeight, 0)
            );

            if (!IsBambooSegment(segment.BlockId))
                break;

            currentHeight++;
        }

        if (currentHeight >= targetHeight)
            return false;

        // Do not grow into another block. The saved target stays fixed,
        // so the stalk can finish later if the obstruction is removed.
        for (int y = currentHeight; y < targetHeight; y++)
        {
            Vector3I position = basePosition + new Vector3I(0, y, 0);
            if (!_chunkManager.GetBlockAtWorld(position).IsAir())
                return false;
        }

        int leafBlockCount = (int)rng.RandiRange(1, 2);
        int firstLeafY = targetHeight - leafBlockCount;

        for (int y = 0; y < targetHeight; y++)
        {
            Vector3I position = basePosition + new Vector3I(0, y, 0);
            BlockState segment;

            if (y == 0)
            {
                segment = baseBlock;
            }
            else
            {
                segment = new BlockState(segmentBlockId);
            }

            if (y >= firstLeafY)
                segment.AddFeature("bamboo:leaves");

            _chunkManager.SetBlockAtWorld(position, segment);
        }

        GD.Print(
            $"[TreeGrowth] Bamboo at {basePosition} instantly grew to " +
            $"{targetHeight} blocks ({segmentBlockId}) with " +
            $"{leafBlockCount} leafy top block(s)."
        );

        return true;
    }

    private static int GetBambooTargetHeight(BlockState baseBlock)
    {
        if (baseBlock.Features == null)
            return 0;

        foreach (string feature in baseBlock.Features)
        {
            const string prefix = "bamboo:height:";
            if (feature != null &&
                feature.StartsWith(prefix, StringComparison.Ordinal) &&
                int.TryParse(feature.Substring(prefix.Length), out int height))
            {
                return height;
            }
        }

        return 0;
    }

    // ============================================================
    // LOADED CHUNK ACCESS
    // ============================================================

    private Dictionary<Vector3I, Chunk> GetLoadedChunks()
    {
        try
        {
            FieldInfo field =
                typeof(ChunkManager).GetField(
                    "_chunks",
                    BindingFlags.Instance |
                    BindingFlags.NonPublic
                );

            if (field == null)
            {
                GD.PrintErr(
                    "[TreeGrowth] Could not find ChunkManager._chunks."
                );

                return null;
            }

            object value =
                field.GetValue(_chunkManager);

            return value as Dictionary<Vector3I, Chunk>;
        }
        catch (Exception ex)
        {
            GD.PrintErr(
                $"[TreeGrowth] Failed to access loaded chunks: {ex.Message}"
            );

            return null;
        }
    }

    // ============================================================
    // ROOT STAGE
    // ============================================================

    private int GetRootStage(BlockState block)
    {
        if (block.Features == null)
            return 0;

        foreach (string feature in block.Features)
        {
            if (feature == "root:root1" || feature == "root:oak:root1" || feature == "root:birch:root1" || feature == "root:pine:root1")
                return 1;
            if (feature == "root:root2" || feature == "root:oak:root2" || feature == "root:birch:root2" || feature == "root:pine:root2")
                return 2;
            if (feature == "root:root3" || feature == "root:oak:root3" || feature == "root:birch:root3" || feature == "root:pine:root3")
                return 3;
        }

        return 0;
    }

    private string GetRootSpecies(BlockState block)
    {
        if (block.Features == null)
            return "oak";

        foreach (string feature in block.Features)
        {
            if (feature != null && (feature.StartsWith("root:birch:", StringComparison.Ordinal) || feature == "tree:root:birch"))
                return "birch";
            if (feature != null && (feature.StartsWith("root:pine:", StringComparison.Ordinal) || feature == "tree:root:pine"))
                return "pine";
            if (feature != null && (feature.StartsWith("root:oak:", StringComparison.Ordinal) || feature == "tree:root:oak"))
                return "oak";
        }

        return "oak";
    }

    private static bool IsTreeSapling(string blockId)
    {
        return blockId is "sapling" or "birch_sapling" or "pine_sapling";
    }

    private static string GetTreeSpeciesFromSapling(string blockId)
    {
        return blockId switch
        {
            "birch_sapling" => "birch",
            "pine_sapling" => "pine",
            _ => "oak"
        };
    }

    private static string GetTreeLeavesId(string species) => species + "_leaves";
    private static string GetTreeLogId(string species) =>
        species == "birch" || species == "pine"
            ? species + "_small_log"
            : species + "_log";

    private static string GetTreeStageBlockId(string species, string stage)
    {
        return species == "oak" ? stage : species + "_" + stage;
    }

    private static string GetRootFeature(string species, int stage)
    {
        return "root:" + species + ":root" + stage;
    }

    // ============================================================
    // GROW TREE
    // ============================================================

    private bool TryGrowTree(
        Vector3I basePosition,
        int currentStage,
        string species)
    {
        if (currentStage < 1 || currentStage > 4)
            return false;

        int nextStage = currentStage + 1;
        if (nextStage != 5 &&
            !HasRoomForStage(basePosition, nextStage, species))
            return false;
        if (!HasGrowthLight(basePosition))
            return false;

        switch (nextStage)
        {
            case 2:
                GrowToTwig(basePosition, species);
                return true;
            case 3:
                GrowToTinyLog(basePosition, species);
                return true;
            case 4:
                GrowToSmallLog(basePosition, species);
                return true;
            case 5:
                if (species == "birch")
                {
                    int extraHeight = GD.RandiRange(0, 5);
                    if (!HasRoomForStage(basePosition, nextStage, species, 11 + extraHeight))
                        return false;
                    GrowToBirchMatureTree(basePosition, extraHeight);
                }
                else if (species == "pine")
                {
                    int extraHeight = GD.RandiRange(0, 4);
                    if (!HasRoomForStage(basePosition, nextStage, species, 15 + extraHeight))
                        return false;
                    GrowToPineMatureTree(basePosition, extraHeight);
                }
                else if (GD.Randf() < 0.55f)
                {
                    int trunkHeight = GD.RandiRange(6, 9);
                    if (HasRoomForStage(basePosition, nextStage, species, trunkHeight + 5))
                    {
                        GrowToLargeOakTree(basePosition, trunkHeight);
                    }
                    else if (HasRoomForStage(basePosition, nextStage, species, 8))
                    {
                        // Keep the compact mature oak available when a large
                        // canopy would collide with nearby terrain or trees.
                        GrowToMatureTree(basePosition, species);
                    }
                    else
                    {
                        return false;
                    }
                }
                else
                {
                    if (!HasRoomForStage(basePosition, nextStage, species, 8))
                        return false;
                    GrowToMatureTree(basePosition, species);
                }
                return true;
        }
        return false;
    }

    // ============================================================
    // STAGE 2
    // ============================================================

    private void GrowToTwig(Vector3I basePosition, string species)
    {
        SetTreeBlock(basePosition, GetTreeStageBlockId(species, "twig"));
        SetTreeBlock(basePosition + Vector3I.Up, GetTreeLeavesId(species));
        SetRootOverlay(basePosition + Vector3I.Down, GetRootFeature(species, 1));
    }

    private void GrowToTinyLog(Vector3I basePosition, string species)
    {
        string tinyLogId = GetTreeStageBlockId(species, "tiny_log");
        string leavesId = GetTreeLeavesId(species);

        for (int y = 0; y < 3; y++)
            SetTreeBlock(basePosition + Vector3I.Up * y, tinyLogId);

        int canopyY = basePosition.Y + 2;
        for (int x = -1; x <= 1; x++)
        {
            for (int z = -1; z <= 1; z++)
            {
                Vector3I position = new Vector3I(basePosition.X + x, canopyY, basePosition.Z + z);
                if (x == 0 && z == 0)
                    SetTreeBlock(position, tinyLogId);
                else
                    SetTreeLeafBlock(position, leavesId);
            }
        }

        int topY = basePosition.Y + 3;
        SetTreeLeafBlock(new Vector3I(basePosition.X, topY, basePosition.Z), leavesId);
        SetTreeLeafBlock(new Vector3I(basePosition.X + 1, topY, basePosition.Z), leavesId);
        SetTreeLeafBlock(new Vector3I(basePosition.X - 1, topY, basePosition.Z), leavesId);
        SetTreeLeafBlock(new Vector3I(basePosition.X, topY, basePosition.Z + 1), leavesId);
        SetTreeLeafBlock(new Vector3I(basePosition.X, topY, basePosition.Z - 1), leavesId);

        SetRootOverlay(basePosition + Vector3I.Down, GetRootFeature(species, 2));
    }

    private void GrowToSmallLog(Vector3I basePosition, string species)
    {
        string smallLogId = GetTreeStageBlockId(species, "small_log");
        string leavesId = GetTreeLeavesId(species);

        for (int y = 0; y < 4; y++)
            SetTreeBlock(basePosition + Vector3I.Up * y, smallLogId);

        if (species == "birch")
        {
            // Birch keeps a narrow 3x3 crown. Generated foliage uses
            // the bottom four chisel bits to preserve its half-height silhouette.
            for (int x = -1; x <= 1; x++)
            {
                for (int z = -1; z <= 1; z++)
                {
                    if (x == 0 && z == 0) continue;
                    SetTreeLeafBlock(new Vector3I(basePosition.X + x, basePosition.Y + 2, basePosition.Z + z), leavesId);
                    if (Mathf.Abs(x) + Mathf.Abs(z) == 1)
                        SetTreeLeafBlock(new Vector3I(basePosition.X + x, basePosition.Y + 3, basePosition.Z + z), leavesId);
                }
            }
            // Lower the birch plus crown by one block. The centre remains
            // the top trunk log; the four cardinal positions are foliage.
            Vector3I birchCap = basePosition + Vector3I.Up * 3;
            SetTreeBlock(birchCap, smallLogId);
            SetTreeLeafBlock(birchCap + Vector3I.Right, leavesId);
            SetTreeLeafBlock(birchCap + Vector3I.Left, leavesId);
            SetTreeLeafBlock(birchCap + Vector3I.Forward, leavesId);
            SetTreeLeafBlock(birchCap + Vector3I.Back, leavesId);
        }
        else if (species == "pine")
        {
            // Young pine already forms a tapered, layered cone.
            int[] radii = { 2, 1, 1, 0 };
            for (int layer = 0; layer < radii.Length; layer++)
            {
                int radius = radii[layer];
                int y = basePosition.Y + 2 + layer;
                for (int x = -radius; x <= radius; x++)
                {
                    for (int z = -radius; z <= radius; z++)
                    {
                        if (radius > 1 && Mathf.Abs(x) == radius && Mathf.Abs(z) == radius)
                            continue;
                        Vector3I position = new Vector3I(basePosition.X + x, y, basePosition.Z + z);
                        if (x == 0 && z == 0)
                            SetTreeBlock(position, smallLogId);
                        else
                            SetTreeLeafBlock(position, leavesId);
                    }
                }
            }

            // Keep one leaf block above the stage-4 pine's top log.
            SetTreeLeafBlock(basePosition + Vector3I.Up * 6, leavesId);
        }
        else
        {
            // Oak retains its established broad rounded canopy.
            for (int x = -2; x <= 2; x++)
            {
                for (int z = -2; z <= 2; z++)
                {
                    if (Mathf.Abs(x) == 2 && Mathf.Abs(z) == 2) continue;
                    Vector3I position = new Vector3I(basePosition.X + x, basePosition.Y + 2, basePosition.Z + z);
                    if (x == 0 && z == 0)
                            SetTreeBlock(position, smallLogId);
                        else
                            SetTreeLeafBlock(position, leavesId);
                }
            }

            for (int x = -1; x <= 1; x++)
            {
                for (int z = -1; z <= 1; z++)
                {
                    Vector3I position = new Vector3I(basePosition.X + x, basePosition.Y + 3, basePosition.Z + z);
                    if (x == 0 && z == 0)
                            SetTreeBlock(position, smallLogId);
                        else
                            SetTreeLeafBlock(position, leavesId);
                }
            }

            int topY = basePosition.Y + 4;
            SetTreeLeafBlock(new Vector3I(basePosition.X, topY, basePosition.Z), leavesId);
            SetTreeLeafBlock(new Vector3I(basePosition.X + 1, topY, basePosition.Z), leavesId);
            SetTreeLeafBlock(new Vector3I(basePosition.X - 1, topY, basePosition.Z), leavesId);
            SetTreeLeafBlock(new Vector3I(basePosition.X, topY, basePosition.Z + 1), leavesId);
            SetTreeLeafBlock(new Vector3I(basePosition.X, topY, basePosition.Z - 1), leavesId);
        }

        SetRootOverlay(basePosition + Vector3I.Down, GetRootFeature(species, 3));
    }

    private void GrowToMatureTree(Vector3I basePosition, string species)
    {
        string leavesId = GetTreeLeavesId(species);
        string logId = GetTreeLogId(species);

        // Clear only the leaves from this species' juvenile canopy.
        for (int y = 2; y <= 6; y++)
        {
            for (int x = -2; x <= 2; x++)
            {
                for (int z = -2; z <= 2; z++)
                {
                    Vector3I position = basePosition + new Vector3I(x, y, z);
                    BlockState block = _chunkManager.GetBlockAtWorld(position);
                    if (block.BlockId == leavesId ||
                        (species == "oak" && block.BlockId == "leaves"))
                        SetTreeBlock(position, "air");
                }
            }
        }

        int trunkHeight = GD.RandiRange(3, 5);
        for (int y = 0; y < trunkHeight; y++)
            SetTreeBlock(basePosition + Vector3I.Up * y, logId);

        int[] canopyRadii = { 2, 2, 1, 1 };
        int canopyBaseY = basePosition.Y + trunkHeight - 1;
        for (int layer = 0; layer < canopyRadii.Length; layer++)
        {
            int radius = canopyRadii[layer];
            int y = canopyBaseY + layer;
            for (int x = -radius; x <= radius; x++)
            {
                for (int z = -radius; z <= radius; z++)
                {
                    if (radius > 1 && Mathf.Abs(x) == radius && Mathf.Abs(z) == radius)
                        continue;
                    Vector3I position = new Vector3I(basePosition.X + x, y, basePosition.Z + z);
                    if (x == 0 && z == 0)
                        SetTreeBlock(position, logId);
                    else
                        SetTreeLeafBlock(position, leavesId);
                }
            }
        }

        SetTreeLeafBlock(new Vector3I(basePosition.X, basePosition.Y + trunkHeight + 2, basePosition.Z), leavesId);
        SetTreeLeafBlock(new Vector3I(basePosition.X, canopyBaseY + canopyRadii.Length, basePosition.Z), leavesId);
        SetMatureRoot(basePosition, species);
    }

    private void GrowToLargeOakTree(Vector3I basePosition, int trunkHeight)
    {
        const string logId = "oak_log";
        const string leavesId = "oak_leaves";

        // Remove the juvenile crown before building the full-sized tree.
        for (int y = 2; y <= 7; y++)
        for (int x = -3; x <= 3; x++)
        for (int z = -3; z <= 3; z++)
        {
            Vector3I position = basePosition + new Vector3I(x, y, z);
            BlockState old = _chunkManager.GetBlockAtWorld(position);
            if (old.BlockId == leavesId || old.BlockId == "leaves")
                SetTreeBlock(position, "air");
        }

        for (int y = 0; y < trunkHeight; y++)
            SetTreeBlock(basePosition + Vector3I.Up * y, logId);
        SetTreeBlock(basePosition + Vector3I.Up * trunkHeight, logId);

        int puffCount = GD.RandiRange(3, 7);
        // The upper crown puff always exists; the remaining puffs branch
        // outward to create the broken-up, fluffy big-oak silhouette.
        AddOakLeafPuff(basePosition + Vector3I.Up * (trunkHeight + 1), 2);

        int branchY = trunkHeight - 2;
        for (int puff = 1; puff < puffCount; puff++)
        {
            float angle = GD.Randf() * Mathf.Tau;
            int length = GD.RandiRange(2, 3);
            int ox = Mathf.RoundToInt(Mathf.Cos(angle) * length);
            int oz = Mathf.RoundToInt(Mathf.Sin(angle) * length);
            Vector3I offset = new(ox, 0, oz);

            int steps = Mathf.Max(Mathf.Abs(ox), Mathf.Abs(oz));
            for (int step = 1; step <= steps; step++)
            {
                int bx = Mathf.RoundToInt(ox * (float)step / steps);
                int bz = Mathf.RoundToInt(oz * (float)step / steps);
                SetTreeBlock(basePosition + new Vector3I(bx, branchY, bz), logId);
            }

            int puffY = trunkHeight + GD.RandiRange(0, 2);
            for (int branchStepY = branchY; branchStepY <= puffY; branchStepY++)
                SetTreeBlock(basePosition + new Vector3I(ox, branchStepY, oz), logId);

            AddOakLeafPuff(
                basePosition + new Vector3I(ox, puffY, oz),
                2);
        }

        SetMatureRoot(basePosition, "oak");
        GD.Print($"[TreeGrowth] Large oak at {basePosition} grew with {puffCount} canopy clusters.");
    }

    private void AddOakLeafPuff(Vector3I center, int radius)
    {
        int[] layerRadii = { radius, radius, Mathf.Max(1, radius - 1) };
        for (int layer = 0; layer < layerRadii.Length; layer++)
        {
            int r = layerRadii[layer];
            for (int x = -r; x <= r; x++)
            for (int z = -r; z <= r; z++)
            {
                if (r > 1 && Mathf.Abs(x) == r && Mathf.Abs(z) == r)
                    continue;
                SetTreeLeafBlock(center + new Vector3I(x, layer - 1, z), "oak_leaves");
            }
        }
    }

    private void GrowToBirchMatureTree(Vector3I basePosition, int extraHeight)
    {
        const string logId = "birch_small_log";
        const string leavesId = "birch_leaves";

        for (int y = 2; y <= 6; y++)
        for (int x = -3; x <= 3; x++)
        for (int z = -3; z <= 3; z++)
        {
            Vector3I position = basePosition + new Vector3I(x, y, z);
            if (_chunkManager.GetBlockAtWorld(position).BlockId == leavesId)
                SetTreeBlock(position, "air");
        }

        int trunkHeight = 8 + extraHeight;
        for (int y = 0; y < trunkHeight; y++)
            SetTreeBlock(basePosition + Vector3I.Up * y, logId);

        // Korean-inspired birch crown: high, broad, layered and slightly
        // drooping, with long branch fans instead of a tight round ball.
        int branchY = trunkHeight - 2;
        Vector2I[] directions =
        {
            new(1, 0), new(-1, 0), new(0, 1), new(0, -1),
            new(1, 1), new(-1, 1), new(1, -1), new(-1, -1)
        };
        for (int i = directions.Length - 1; i > 0; i--)
        {
            int swapIndex = GD.RandiRange(0, i);
            (directions[i], directions[swapIndex]) = (directions[swapIndex], directions[i]);
        }
        int branchCount = GD.RandiRange(5, 8);
        for (int i = 0; i < branchCount; i++)
        {
            Vector2I direction = directions[i];
            int length = GD.RandiRange(2, 3);
            int ox = direction.X * length;
            int oz = direction.Y * length;
            int steps = Mathf.Max(Mathf.Abs(ox), Mathf.Abs(oz));
            for (int step = 1; step <= steps; step++)
            {
                int bx = Mathf.RoundToInt(ox * (float)step / steps);
                int bz = Mathf.RoundToInt(oz * (float)step / steps);
                SetTreeBlock(basePosition + new Vector3I(bx, branchY, bz), logId);
            }

            Vector3I tip = basePosition + new Vector3I(ox, branchY, oz);
            AddBirchLeafPuff(tip, GD.RandiRange(1, 2));
        }

        AddBirchLeafPuff(basePosition + Vector3I.Up * (trunkHeight - 1), 2);
        AddBirchLeafPuff(basePosition + Vector3I.Up * trunkHeight, 2);
        SetTerminalRootOverlay(basePosition, "birch");
        GD.Print($"[TreeGrowth] Birch at {basePosition} grew {trunkHeight} trunk blocks with a layered crown.");
    }

    private void AddBirchLeafPuff(Vector3I center, int radius)
    {
        int[] layerRadii = { radius, radius, Mathf.Max(1, radius - 1) };
        for (int layer = 0; layer < layerRadii.Length; layer++)
        {
            int r = layerRadii[layer];
            for (int x = -r; x <= r; x++)
            for (int z = -r; z <= r; z++)
            {
                if (r > 1 && Mathf.Abs(x) == r && Mathf.Abs(z) == r)
                    continue;
                SetTreeLeafBlock(center + new Vector3I(x, layer - 1, z), "birch_leaves");
            }
        }
    }

    private void GrowToPineMatureTree(Vector3I basePosition, int extraHeight)
    {
        const string logId = "pine_small_log";
        const string leavesId = "pine_leaves";

        // Clear the full juvenile cone before extending the mature tree.
        for (int y = 1; y <= 15; y++)
        for (int x = -3; x <= 3; x++)
        for (int z = -3; z <= 3; z++)
        {
            Vector3I position = basePosition + new Vector3I(x, y, z);
            if (_chunkManager.GetBlockAtWorld(position).BlockId == leavesId)
                SetTreeBlock(position, "air");
        }

        int trunkHeight = 9 + extraHeight;
        for (int y = 0; y < trunkHeight; y++)
            SetTreeBlock(basePosition + Vector3I.Up * y, logId);

        int[] radii = { 3, 3, 2, 2, 2, 1, 1, 0 };
        int firstLayerY = trunkHeight - 3;
        for (int layer = 0; layer < radii.Length; layer++)
        {
            int radius = radii[layer];
            int y = firstLayerY + layer;
            for (int x = -radius; x <= radius; x++)
            for (int z = -radius; z <= radius; z++)
            {
                if (radius > 1 && Mathf.Abs(x) == radius && Mathf.Abs(z) == radius)
                    continue;
                Vector3I position = basePosition + new Vector3I(x, y, z);
                if (x == 0 && z == 0)
                    SetTreeBlock(position, logId);
                else
                    SetTreeLeafBlock(position, leavesId);
            }
        }

        SetTreeLeafBlock(basePosition + Vector3I.Up * (firstLayerY + radii.Length), leavesId);
        SetTerminalRootOverlay(basePosition, "pine");
        GD.Print($"[TreeGrowth] Pine at {basePosition} grew {trunkHeight} trunk blocks with a taller layered cone.");
    }

    private void SetTerminalRootOverlay(Vector3I basePosition, string species)
    {
        // Birch and pine finish with a fourth root marker. It reuses the
        // third root texture, but is deliberately not a growth stage:
        // GetRootStage ignores root4, so this tree will never be processed
        // for another daily growth update or converted into a root block.
        SetRootOverlay(basePosition + Vector3I.Down, GetRootFeature(species, 4));
    }

    private void SetMatureRoot(Vector3I basePosition, string species)
    {
        BlockState root = new BlockState("root");
        root.AddFeature("tree:root:" + species);
        _chunkManager.SetBlockAtWorldNaturalGrowth(basePosition + Vector3I.Down, root);
    }

    // ============================================================
    // ROOT OVERLAY
    // ============================================================

    private void SetRootOverlay(
        Vector3I worldPosition,
        string rootFeature)
    {
        if (
            worldPosition.Y < 0 ||
            worldPosition.Y >= WorldMaxY)
        {
            return;
        }

        BlockState soil =
            _chunkManager.GetBlockAtWorld(
                worldPosition
            );

        if (soil.IsAir())
        {
            GD.PrintErr(
                $"[TreeGrowth] Cannot place {rootFeature}: " +
                $"soil position {worldPosition} is air."
            );

            return;
        }

        // Remove any previous root stage.
        if (soil.Features != null)
        {
            string[] existingFeatures =
                (string[])soil.Features.Clone();

            foreach (string feature in existingFeatures)
            {
                if (
                    feature != null &&
                    feature.StartsWith("root:")
                )
                {
                    soil.RemoveFeature(feature);
                }
            }
        }

        // Add the new root stage.
        soil.AddFeature(rootFeature);

        // Natural growth keeps this as a world modification and
        // forces the chunk to rebuild.
        _chunkManager.SetBlockAtWorldNaturalGrowth(
            worldPosition,
            soil
        );

        GD.Print(
            $"[TreeGrowth] Placed {rootFeature} at {worldPosition}."
        );
    }

    // ============================================================
    // SPACE CHECK
    // ============================================================

    private bool HasRoomForStage(
        Vector3I basePosition,
        int targetStage,
        string species,
        int requiredHeightOverride = 0)
    {
        int requiredHeight = requiredHeightOverride > 0
            ? requiredHeightOverride
            : GetRequiredHeight(targetStage, species);
        int radius = targetStage >= 5 && species == "oak" && requiredHeight >= 11 ? 5
            : targetStage >= 5 && species == "oak" ? 2
            : targetStage >= 5 && species == "birch" ? 5
            : targetStage >= 5 && species == "pine" ? 3
            : species == "pine" && targetStage >= 4 ? 2 : 1;

        if (requiredHeight <= 0)
            return false;

        for (int y = 0; y < requiredHeight; y++)
        {
            for (int x = -radius; x <= radius; x++)
            {
                for (int z = -radius; z <= radius; z++)
                {
                    Vector3I checkPosition =
                        basePosition +
                        new Vector3I(x, y, z);

                    if (
                        checkPosition.Y < 0 ||
                        checkPosition.Y >= WorldMaxY)
                    {
                        return false;
                    }

                    BlockState block =
                        _chunkManager.GetBlockAtWorld(
                            checkPosition
                        );

                    if (
                        IsTreeGrowthSpace(
                            block.BlockId))
                    {
                        continue;
                    }

                    return false;
                }
            }
        }

        return true;
    }

    // ============================================================
    // REQUIRED HEIGHT
    // ============================================================

    private int GetRequiredHeight(int stage, string species)
    {
        if (stage == 2) return 2;
        if (stage == 3) return 4;
        if (stage == 4) return species == "pine" ? 7 : 5;
        if (stage == 5)
        {
            return species switch
            {
                "birch" => 11,
                "pine" => 15,
                _ => 9
            };
        }

        return 0;
    }

    private static bool IsTreeLeaves(string blockId)
    {
        return blockId == "leaves" ||
               blockId == "oak_leaves" ||
               blockId == "birch_leaves" ||
               blockId == "pine_leaves";
    }

    private static bool IsTreeLog(string blockId)
    {
        return blockId == "log" ||
               blockId == "oak_log" ||
               blockId == "birch_log" ||
               blockId == "pine_log" ||
               blockId is "twig" or "tiny_log" or "small_log" or
                   "birch_twig" or "birch_tiny_log" or "birch_small_log" or
                   "pine_twig" or "pine_tiny_log" or "pine_small_log";
    }

    // ============================================================
    // GROWTH SPACE
    // ============================================================

    private bool IsTreeGrowthSpace(
        string blockId)
    {
        if (string.IsNullOrEmpty(blockId))
            return true;

        return blockId switch
        {
            "air" => true,
            "leaves" => true,
            "oak_leaves" => true,
            "birch_leaves" => true,
            "pine_leaves" => true,

            "sapling" => true,
            "birch_sapling" => true,
            "pine_sapling" => true,
            "twig" => true,
            "tiny_log" => true,
            "small_log" => true,
            "birch_twig" => true,
            "birch_tiny_log" => true,
            "birch_small_log" => true,
            "pine_twig" => true,
            "pine_tiny_log" => true,
            "pine_small_log" => true,

            _ => false
        };
    }

    // ============================================================
    // LIGHT CHECK
    // ============================================================

    private bool HasGrowthLight(
        Vector3I basePosition)
    {
        // We only care whether the tree has open sky above it.
        //
        // Tree blocks themselves obviously occupy this column,
        // so we start ABOVE the current tree instead of immediately
        // treating the trunk as an obstruction.
        //
        // Leaves are also allowed because they are part of the tree
        // canopy and should not prevent future growth.

        for (
            int y = basePosition.Y + 1;
            y < WorldMaxY;
            y++)
        {
            BlockState block =
                _chunkManager.GetBlockAtWorld(
                    new Vector3I(
                        basePosition.X,
                        y,
                        basePosition.Z
                    )
                );

            if (block.IsAir())
                return true;

            if (IsTreeLeaves(block.BlockId))
                continue;

            if (
                block.BlockId == "twig" ||
                block.BlockId == "tiny_log" ||
                block.BlockId == "small_log" ||
                IsTreeLog(block.BlockId) ||
                IsBambooSegment(block.BlockId))
            {
                continue;
            }

            return false;
        }

        return true;
    }

    // Tree foliage uses the existing 2x2x2 chisel mask instead of a
    // special custom mesh. Birch and pine keep their exact lower-half
    // silhouette with only the bottom four sub-blocks enabled.
    private void SetTreeLeafBlock(Vector3I worldPosition, string blockId)
    {
        if (worldPosition.Y < 0 || worldPosition.Y >= WorldMaxY)
            return;

        byte mask = GetTreeLeafMask(blockId);

        _chunkManager.SetBlockAtWorld(
            worldPosition,
            new BlockState
            {
                BlockId = blockId,
                BitMask = mask
            }
        );
    }

    // ============================================================
    // SET TREE BLOCK
    // ============================================================

    private void SetTreeBlock(
        Vector3I worldPosition,
        string blockId)
    {
        if (
            worldPosition.Y < 0 ||
            worldPosition.Y >= WorldMaxY)
        {
            return;
        }

        _chunkManager.SetBlockAtWorld(
            worldPosition,
            new BlockState
            {
                BlockId = blockId,
                // Keep this generic tree-write path safe too: early-stage
                // sapling growth previously used it for foliage and silently
                // created full birch/pine cubes.
                BitMask = IsTreeLeafBlockId(blockId) ? GetTreeLeafMask(blockId) : (byte)0xFF
            }
        );
    }

    private static bool IsTreeLeafBlockId(string blockId)
    {
        return blockId == "birch_leaves" ||
               blockId == "pine_leaves" ||
               blockId == "oak_leaves" ||
               blockId == "leaves";
    }

    private static byte GetTreeLeafMask(string blockId)
    {
        return blockId == "birch_leaves" || blockId == "pine_leaves"
            ? (byte)0x0F
            : (byte)0xFF;
    }
}