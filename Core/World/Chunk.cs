using System.Text.Json;
using System;
using Godot;
using System.Collections.Generic;

public partial class Chunk : Node3D
{
    private static readonly Dictionary<Texture2D, Image> BarricadeTextureImages = new();
    private static readonly Dictionary<Texture2D, Image> LadderTextureImages = new();
    private static Texture2D _bambooLeavesTexture;

    // Chunk meshes share a small set of block textures. Reuse materials
    // across chunks instead of allocating several new materials every time
    // a chunk is generated or rebuilt.
    private static readonly Dictionary<Texture2D, StandardMaterial3D> _solidMaterialCache = new();
    private static readonly Dictionary<Texture2D, StandardMaterial3D> _transparentMaterialCache = new();
    private static readonly Dictionary<Texture2D, StandardMaterial3D> _cutoutMaterialCache = new();
    private static readonly Dictionary<Texture2D, ShaderMaterial> _animatedMaterialCache = new();
    private static readonly HashSet<Texture2D> _checkedAnimationTextures = new();
    private static readonly Dictionary<string, Texture2D[]> _blockTextureVariantCache =
        new(StringComparer.OrdinalIgnoreCase);
    private static Shader _animationShader;
    private static StandardMaterial3D _solidFallbackMaterial;
    private static StandardMaterial3D _transparentFallbackMaterial;
    private static StandardMaterial3D _cutoutFallbackMaterial;

    public const int SIZE = 16;
    public const int HEIGHT = 16;

    private BlockState[,,] _blocks = new BlockState[SIZE, HEIGHT, SIZE];

    private MeshInstance3D _meshInstance;
    private MeshInstance3D _transparentMeshInstance;
    private Node3D _itemDisplayRoot;
    private Node3D _mysteryBoxVisualRoot;
    private readonly Dictionary<Vector3I, MysteryBoxVisualState> _mysteryBoxVisuals = new();
    private StaticBody3D _collisionBody;
    private readonly List<OmniLight3D> _blockLights = new();

    // Plants are non-solid, but still need an invisible raycast target.
    private StaticBody3D _plantTargetBody;

    // Normal world collision = layer 1.
    // Plant interaction targets = layer 2.
    private const uint WorldCollisionLayer = 1;
    private const uint PlantTargetCollisionLayer = 2;

    private sealed class MysteryBoxVisualState
    {
        public Node3D Root;
        public Node3D LidPivot;
        public Node3D PrizePivot;
        public MeshInstance3D PrizeMesh;
        public string ItemId = "";
        public bool LidOpen;
        public bool PrizeRaised;
        public bool Spinning;
        public float LidAngle;
        public float PrizeHeight = -0.2f;
        public float Clock;
    }

    public Vector3I ChunkPosition { get; private set; }
    public bool IsGenerated { get; private set; } = false;

    private ChunkManager _chunkManager;
    private bool _isDirty = false;
    public bool HasPendingMeshRebuild => _isDirty && IsGenerated;
    public bool IsMeshRebuildReady => _isDirty && IsGenerated && _meshRebuildCooldown <= 0f;
    private bool _lightsDirty = true;
    private bool _collisionDirty = true;
    private Dictionary<Vector3I, BlockState> _modifiedBlocks = new();

    private float _randomTickTimer = 0f;
    // Grass spread is a background world simulation, not a per-frame
    // mechanic. A small number of samples at a slower interval prevents
    // every loaded chunk from doing hundreds of random block lookups/sec.
    // Grass spread is slow background simulation. A few attempts once per
    // second are enough; distant chunks are paused entirely by ChunkManager.
    private const float RandomTickInterval = 1.0f;
    private const int RandomTicksPerInterval = 3;
    private bool _randomTicksEnabled = false;

    private float _meshRebuildCooldown = 0f;
    private const float MeshRebuildMinInterval = 0.1f;
    private int _emptyMeshBuildRetries;
    private const int MaxEmptyMeshBuildRetries = 5;

    private enum FaceDirection
    {
        Top, Bottom, North, South, East, West
    }

    private static readonly Vector3I[] OrthogonalOffsets = new Vector3I[]
    {
        new Vector3I(1, 0, 0),
        new Vector3I(-1, 0, 0),
        new Vector3I(0, 1, 0),
        new Vector3I(0, -1, 0),
        new Vector3I(0, 0, 1),
        new Vector3I(0, 0, -1)
    };

    public override void _Ready()
    {
        _meshInstance = new MeshInstance3D();
        AddChild(_meshInstance);

        _transparentMeshInstance = new MeshInstance3D();
        AddChild(_transparentMeshInstance);

        _itemDisplayRoot = new Node3D { Name = "PlacedItemModels" };
        AddChild(_itemDisplayRoot);

        _mysteryBoxVisualRoot = new Node3D { Name = "MysteryBoxVisuals" };
        AddChild(_mysteryBoxVisualRoot);
    }

    public void SetChunkManager(ChunkManager chunkManager)
    {
        _chunkManager = chunkManager;
    }

    public void Initialize(Vector3I chunkPosition)
    {
        ChunkPosition = chunkPosition;

        // Spread background grass ticks across time instead of letting all
        // chunks fire their timer on the same frame.
        uint tickHash = unchecked(
            (uint)(chunkPosition.X * 73856093 ^
                   chunkPosition.Y * 19349663 ^
                   chunkPosition.Z * 83492791)
        );
        _randomTickTimer = (tickHash % 100u) / 1000f;

        GlobalPosition = new Vector3(
            chunkPosition.X * SIZE,
            chunkPosition.Y * HEIGHT,
            chunkPosition.Z * SIZE
        );

        _grassRng.Seed =
            (ulong)(
                chunkPosition.X * 486187739 ^
                chunkPosition.Z * 1300719893 ^
                chunkPosition.Y * 668265263
            );

        _chunkManager = GetParent() as ChunkManager;
    }

    // Guaranteed-air chunks need no voxel fill, mesh, or collision build.
    // They can still be materialized later if the player edits them.
    public void MarkGeneratedEmpty()
    {
        IsGenerated = true;
        _isDirty = false;
        _meshInstance.Mesh = null;
    }

    public void SetRandomTicksEnabled(bool enabled)
    {
        _randomTicksEnabled = enabled;
        if (!enabled)
            _randomTickTimer = 0f;
    }

    public BlockState GetBlock(int x, int y, int z)
    {
        if (!IsInBounds(x, y, z))
            return BlockState.Air;

        return _blocks[x, y, z];
    }

    public void SetBlock(int x, int y, int z, BlockState block)
    {
        BlockState previous = _blocks[x, y, z];
        if (GetBlockLightLevel(previous) != GetBlockLightLevel(block))
            _lightsDirty = true;
        if (CollisionGeometryChanged(previous, block))
            _collisionDirty = true;

        _blocks[x, y, z] = block;
        _isDirty = true;
        _modifiedBlocks[new Vector3I(x, y, z)] = block;

        // Rebuild touching neighbors before the edited chunk. On a chunk
        // edge, the neighbor must first add its newly exposed face; only then
        // may this chunk remove the broken border block from its own mesh.
        // This avoids a one-frame void seam while urgent meshes are processed.
        NotifyBoundaryMeshChanged(x, y, z);
        _chunkManager?.QueueChunkMeshRebuild(this, urgent: true);

        NotifyLiquidAt(x, y, z, block);

        TryDecayGrassBelow(x, y, z, block);
        TryApplyGravity(x, y, z, block);
    }

    private void TryDecayGrassBelow(
    int x,
    int y,
    int z,
    BlockState placedBlock)
{
    if (placedBlock.IsAir())
        return;

    BlockResource resource =
        BlockRegistry.Instance.GetBlock(placedBlock.BlockId);

    if (resource == null)
        return;

    if (resource.IsTransparent)
        return;

    if (resource.IsCross || resource.IsFlatGround)
        return;

    // Custom shapes are solid for gameplay,
    // but they are not full cubes.
    //
    // Twig, Tiny Log, and Small Log should
    // therefore leave grass underneath them.
    if (resource.IsCustomShape)
        return;

    if (!placedBlock.IsFullBlock())
        return;

    int by = y - 1;

    if (!IsInBounds(x, by, z))
        return;

    BlockState below = _blocks[x, by, z];

    if (below.BlockId != "grass_block")
        return;

    var dirtBlock = new BlockState
    {
        BlockId = "dirt",
        BitMask = 0xFF
    };

    _blocks[x, by, z] = dirtBlock;
    _modifiedBlocks[new Vector3I(x, by, z)] = dirtBlock;
    _isDirty = true;
}

    private bool IsSolidSupport(BlockState block)
    {
        if (block.IsAir())
            return false;

        if (!block.IsFullBlock())
            return false;

        BlockResource resource =
            BlockRegistry.Instance.GetBlock(block.BlockId);

        if (resource == null)
            return false;

        if (resource.IsTransparent)
            return false;

        if (resource.IsCross || resource.IsFlatGround)
            return false;

        return true;
    }

    private void TryApplyGravity(
        int x,
        int y,
        int z,
        BlockState placedBlock)
    {
        if (placedBlock.BlockId == "sand" &&
            !IsSolidSupport(GetBlockCrossChunk(x, y - 1, z)))
        {
            ApplyGravityFall(x, y, z);
            return;
        }

        if (!IsSolidSupport(placedBlock))
        {
            BlockState above =
                GetBlockCrossChunk(x, y + 1, z);

            if (above.BlockId == "sand")
                ApplyGravityFall(x, y + 1, z);
        }
    }

    private void ApplyGravityFall(int x, int y, int z)
    {
        int currentY = y;
        int safety = 0;

        while (safety++ < 512)
        {
            BlockState current =
                GetBlockCrossChunk(x, currentY, z);

            if (current.BlockId != "sand")
                break;

            int restY = currentY;

            while (true)
            {
                int worldYBelow =
                    ChunkPosition.Y * HEIGHT + (restY - 1);

                if (worldYBelow < 0)
                    break;

                if (!GetBlockCrossChunk(x, restY - 1, z).IsAir())
                    break;

                restY--;
            }

            if (restY != currentY)
            {
                var sandBlock = new BlockState
                {
                    BlockId = "sand",
                    BitMask = 0xFF
                };

                WritePersisted(x, restY, z, sandBlock);

                WritePersisted(
                    x,
                    currentY,
                    z,
                    BlockState.Air
                );
            }

            currentY++;
        }
    }

    private void WritePersisted(
        int x,
        int y,
        int z,
        BlockState block)
    {
        if (IsInBounds(x, y, z))
        {
            BlockState previous = _blocks[x, y, z];
            if (GetBlockLightLevel(previous) != GetBlockLightLevel(block))
                _lightsDirty = true;
            if (CollisionGeometryChanged(previous, block))
                _collisionDirty = true;

            _blocks[x, y, z] = block;
            _isDirty = true;
            _modifiedBlocks[new Vector3I(x, y, z)] = block;
            NotifyBoundaryMeshChanged(x, y, z);
            return;
        }

        if (_chunkManager == null)
            return;

        Vector3I worldPos = new Vector3I(
            ChunkPosition.X * SIZE + x,
            ChunkPosition.Y * HEIGHT + y,
            ChunkPosition.Z * SIZE + z
        );

        _chunkManager.SetBlockAtWorld(worldPos, block);
    }

    public void SetBlockInternal(
        int x,
        int y,
        int z,
        BlockState block)
    {
        if (IsGenerated)
        {
            BlockState previous = _blocks[x, y, z];

            if (GetBlockLightLevel(previous) != GetBlockLightLevel(block))
                _lightsDirty = true;

            if (CollisionGeometryChanged(previous, block))
                _collisionDirty = true;
        }

        _blocks[x, y, z] = block;

        // Generated ocean water is already a stable full-strength source
        // field. Enqueueing every water voxel made world startup spend a
        // long time simulating thousands of blocks that do not need to flow.
        // Springs and finite/flowing cells still enter the liquid queue.
        if (block.BlockId == "water_spring" ||
            (block.BlockId == "water" &&
             (!block.LiquidSource || block.LiquidLevel < 16)))
        {
            NotifyLiquidAt(x, y, z, block);
        }
    }

    public Dictionary<Vector3I, BlockState> GetModifications()
    {
        return _modifiedBlocks;
    }

    public void ApplyModifications(
        Dictionary<Vector3I, BlockState> mods)
    {
        foreach (var kvp in mods)
        {
            _blocks[
                kvp.Key.X,
                kvp.Key.Y,
                kvp.Key.Z
            ] = kvp.Value;
        }

        if (mods.Count > 0)
        {
            _lightsDirty = true;
            _collisionDirty = true;
        }

        _modifiedBlocks = mods;
        _isDirty = true;
    }

    private bool IsInBounds(int x, int y, int z)
    {
        return x >= 0 && x < SIZE &&
               y >= 0 && y < HEIGHT &&
               z >= 0 && z < SIZE;
    }

    public void SetBlockNaturalGrowth(
        int x,
        int y,
        int z,
        BlockState block)
    {
        if (!IsInBounds(x, y, z))
            return;

        BlockState previous = _blocks[x, y, z];
        if (GetBlockLightLevel(previous) != GetBlockLightLevel(block))
            _lightsDirty = true;
        if (CollisionGeometryChanged(previous, block))
            _collisionDirty = true;

        _blocks[x, y, z] = block;

        // Natural growth must persist just like player changes.
        _modifiedBlocks[new Vector3I(x, y, z)] = block;

        _isDirty = true;
        NotifyBoundaryMeshChanged(x, y, z);
        NotifyLiquidAt(x, y, z, block);
    }

    private void NotifyLiquidAt(int x, int y, int z, BlockState block)
    {
        if (_chunkManager == null) return;

        Vector3I worldPos = new Vector3I(
            ChunkPosition.X * SIZE + x,
            ChunkPosition.Y * HEIGHT + y,
            ChunkPosition.Z * SIZE + z
        );

        _chunkManager.NotifyLiquidChanged(worldPos);
    }

    private BlockState GetBlockCrossChunk(
        int x,
        int y,
        int z)
    {
        if (IsInBounds(x, y, z))
            return _blocks[x, y, z];

        if (_chunkManager == null)
            return BlockState.Air;

        Vector3I worldPos = new Vector3I(
            ChunkPosition.X * SIZE + x,
            ChunkPosition.Y * HEIGHT + y,
            ChunkPosition.Z * SIZE + z
        );

        return _chunkManager.GetBlockAtWorld(worldPos);
    }

    private void SetBlockCrossChunkGrowth(
        int x,
        int y,
        int z,
        BlockState block)
    {
        if (IsInBounds(x, y, z))
        {
            SetBlockNaturalGrowth(x, y, z, block);
            return;
        }

        if (_chunkManager == null)
            return;

        Vector3I worldPos = new Vector3I(
            ChunkPosition.X * SIZE + x,
            ChunkPosition.Y * HEIGHT + y,
            ChunkPosition.Z * SIZE + z
        );

        _chunkManager.SetBlockAtWorldNaturalGrowth(
            worldPos,
            block
        );
    }

    private void NotifyBoundaryMeshChanged(int x, int y, int z)
    {
        if (_chunkManager == null)
            return;

        if (x == 0 || x == SIZE - 1 ||
            y == 0 || y == HEIGHT - 1 ||
            z == 0 || z == SIZE - 1)
        {
            _chunkManager.RequestNeighborChunkMeshRebuild(
                ChunkPosition, x, y, z);
        }
    }

    public void MarkDirty()
    {
        _isDirty = true;
    }

    public void RequestRebuild(
        bool rebuildCollision = false,
        bool urgent = false)
    {
        if (rebuildCollision)
            _collisionDirty = true;
        _isDirty = true;
        _chunkManager?.QueueChunkMeshRebuild(this, urgent);
    }

    public override void _Process(double delta)
    {
        if (_meshRebuildCooldown > 0f)
            _meshRebuildCooldown -= (float)delta;

        if (_isDirty &&
            IsGenerated &&
            _meshRebuildCooldown <= 0f)
        {
            if (_chunkManager != null)
                _chunkManager.QueueChunkMeshRebuild(this);
            else
            {
                BuildMesh();
                _isDirty = false;
                _meshRebuildCooldown = MeshRebuildMinInterval;
            }
        }

        if (!IsGenerated)
            return;

        UpdateMysteryBoxVisuals((float)delta);

        if (_randomTicksEnabled)
        {
            _randomTickTimer += (float)delta;

            if (_randomTickTimer >= RandomTickInterval)
            {
                // Preserve each chunk's phase offset without trying to catch up
                // on every missed tick after a long frame.
                _randomTickTimer %= RandomTickInterval;
                RandomTick();
            }
        }
    }

    private const float FlowerOnSpreadChance = 0.12f;

    // Half the previous grass spread chance.
    private const float GrassSpreadChancePerTick = 0.25f;

    private RandomNumberGenerator _grassRng =
        new RandomNumberGenerator();

    private void RandomTick()
    {
        for (int i = 0;
             i < RandomTicksPerInterval;
             i++)
        {
            int rx = GD.RandRange(0, SIZE - 1);
            int ry = GD.RandRange(0, HEIGHT - 1);
            int rz = GD.RandRange(0, SIZE - 1);

            BlockState block =
                _blocks[rx, ry, rz];

            if (block.BlockId == "grass_block")
            {
                if (!GetBlockCrossChunk(
                        rx,
                        ry + 1,
                        rz
                    ).IsAir())
                    continue;

                if (_grassRng.Randf() >
                    GrassSpreadChancePerTick)
                    continue;

                TrySpreadFromGrass(
                    rx,
                    ry,
                    rz
                );
            }
        }
    }

    private void TrySandToWetSand1(
        int x,
        int y,
        int z)
    {
        if (HasNeighborBlock(
                x,
                y,
                z,
                "water"))
        {
            _blocks[x, y, z] =
                new BlockState
                {
                    BlockId = "wet_sand1",
                    BitMask = 0xFF
                };

            _isDirty = true;
        }
    }

    private void TryWetSand2ToWetSand1(
        int x,
        int y,
        int z)
    {
        if (HasNeighborBlock(
                x,
                y,
                z,
                "water"))
        {
            _blocks[x, y, z] =
                new BlockState
                {
                    BlockId = "wet_sand1",
                    BitMask = 0xFF
                };

            _isDirty = true;
        }
    }

    private void TryWetSand1SpreadToSand(
        int x,
        int y,
        int z)
    {
        foreach (var offset in OrthogonalOffsets)
        {
            int nx = x + offset.X;
            int ny = y + offset.Y;
            int nz = z + offset.Z;

            if (GetBlockCrossChunk(
                    nx,
                    ny,
                    nz
                ).BlockId != "sand")
                continue;

            var wetSand2 =
                new BlockState
                {
                    BlockId = "wet_sand2",
                    BitMask = 0xFF
                };

            SetBlockCrossChunkGrowth(
                nx,
                ny,
                nz,
                wetSand2
            );

            _blocks[x, y, z] = wetSand2;
            _isDirty = true;

            return;
        }
    }

    private bool HasNeighborBlock(
        int x,
        int y,
        int z,
        string blockId)
    {
        foreach (var offset in OrthogonalOffsets)
        {
            if (GetBlockCrossChunk(
                    x + offset.X,
                    y + offset.Y,
                    z + offset.Z
                ).BlockId == blockId)
                return true;
        }

        return false;
    }

    private bool TrySpreadFromGrass(
        int rx,
        int ry,
        int rz)
    {
        for (int dx = -1; dx <= 1; dx++)
        {
            for (int dy = -1; dy <= 1; dy++)
            {
                for (int dz = -1; dz <= 1; dz++)
                {
                    int nx = rx + dx;
                    int ny = ry + dy;
                    int nz = rz + dz;

                    BlockState neighbor =
                        GetBlockCrossChunk(
                            nx,
                            ny,
                            nz
                        );

                    if (neighbor.BlockId != "dirt")
                        continue;

                    if (!GetBlockCrossChunk(
                            nx,
                            ny + 1,
                            nz
                        ).IsAir())
                        continue;

                    var grassBlock =
                        new BlockState
                        {
                            BlockId = "grass_block",
                            BitMask = 0xFF
                        };

                    SetBlockCrossChunkGrowth(
                        nx,
                        ny,
                        nz,
                        grassBlock
                    );

                    if (_grassRng.Randf() <
                        FlowerOnSpreadChance)
                    {
                        float typeRoll =
                            _grassRng.Randf();

                        string decorId =
                            typeRoll < 0.34f
                                ? "rose"
                                : typeRoll < 0.67f
                                    ? "clover"
                                    : "dandelion";

                        var decorBlock =
                            new BlockState
                            {
                                BlockId = decorId,
                                BitMask = 0xFF
                            };

                        SetBlockCrossChunkGrowth(
                            nx,
                            ny + 1,
                            nz,
                            decorBlock
                        );
                    }

                    return true;
                }
            }
        }

        return false;
    }

    private static BlockResource GetCollisionResource(BlockState state)
    {
        if (state.IsAir() || string.IsNullOrEmpty(state.BlockId))
            return null;

        return BlockRegistry.Instance?.GetBlock(state.BlockId);
    }

    private static bool HasSolidCollision(BlockState state, BlockResource resource)
    {
        if (state.IsAir() || resource == null)
            return false;

        if (resource.IsLiquid || resource.IsCross || resource.IsFlatGround || resource.IsFire)
            return false;

        if (resource.IsCustomShape)
            return resource.IsSolid;

        return true;
    }

    private static bool HasPlantTarget(BlockState state, BlockResource resource)
    {
        if (state.IsAir() || resource == null)
            return false;

        return (resource.IsLiquid && resource.IsLiquidSource) ||
               resource.IsCross ||
               resource.IsFlatGround ||
               resource.IsFire ||
               (resource.IsCustomShape && !resource.IsSolid);
    }

    // Liquid level/falling changes and visual-only features do not alter
    // collision geometry. Avoid rebuilding expensive trimesh collision for
    // those updates (especially flowing water).
    private static bool CollisionGeometryChanged(BlockState previous, BlockState next)
    {
        // Oak pile count changes alter the individual log cuboids, so their
        // physical collision must be rebuilt alongside the visible model.
        if (CampfireUtils.IsKindlingBlockId(previous.BlockId) && previous.BlockId == next.BlockId)
            return GetOakLogPileCollisionCount(previous) != GetOakLogPileCollisionCount(next);

        if (previous.BlockId == "barricade" && next.BlockId == "barricade")
        {
            // Each plank stage changes the visible board geometry and its
            // physical collision, not only the final open/closed state.
            return BarricadeUtils.GetPlankCount(previous) !=
                   BarricadeUtils.GetPlankCount(next);
        }

        if (previous.BlockId == "oak_door" && next.BlockId == "oak_door")
        {
            // Door state changes alter the actual panel geometry. Keep the
            // physics mesh in sync with the visual swing, not at its old pose.
            string[] doorGeometryFeatures =
            {
                "door:open",
                "door:upper",
                "door:hinge:right",
                "door:facing:north",
                "door:facing:east",
                "door:facing:south",
                "door:facing:west"
            };

            foreach (string feature in doorGeometryFeatures)
            {
                if (previous.HasFeature(feature) != next.HasFeature(feature))
                    return true;
            }

            return false;
        }

        if (previous.BlockId == next.BlockId &&
            previous.BitMask == next.BitMask &&
            previous.Rotation == next.Rotation &&
            previous.LayerHeight == next.LayerHeight)
            return false;

        BlockResource previousResource = GetCollisionResource(previous);
        BlockResource nextResource = GetCollisionResource(next);

        bool previousSolid = HasSolidCollision(previous, previousResource);
        bool nextSolid = HasSolidCollision(next, nextResource);

        if (previousSolid != nextSolid)
            return true;

        bool previousTarget = HasPlantTarget(previous, previousResource);
        bool nextTarget = HasPlantTarget(next, nextResource);

        if (previousTarget != nextTarget)
            return true;

        if (!previousSolid && !nextSolid)
            return false;

        return previous.BlockId != next.BlockId ||
               previous.BitMask != next.BitMask ||
               previous.Rotation != next.Rotation ||
               previous.LayerHeight != next.LayerHeight;
    }

    private static int GetOakLogPileCollisionCount(BlockState state)
    {
        return CampfireUtils.GetLogCount(state);
    }

    private static int GetBlockLightLevel(BlockState state)
    {
        if (string.IsNullOrEmpty(state.BlockId) || state.IsAir())
            return 0;

        // Lit oak piles are dynamic light sources even though the base pile
        // remains an ordinary solid, unlit block resource.
        if (CampfireUtils.IsLit(state))
            return 12;

        return BlockRegistry.Instance?.GetBlock(state.BlockId)?.LightLevel ?? 0;
    }

    private static StandardMaterial3D GetCachedMaterial(
        Dictionary<Texture2D, StandardMaterial3D> cache,
        Texture2D texture,
        ref StandardMaterial3D fallback,
        BaseMaterial3D.TransparencyEnum transparency,
        bool useTransparency,
        bool cutout)
    {
        if (texture == null)
        {
            if (fallback == null)
                fallback = CreateMaterial(null, transparency, useTransparency, cutout);
            return fallback;
        }

        if (cache.TryGetValue(texture, out StandardMaterial3D existing))
            return existing;

        StandardMaterial3D material =
            CreateMaterial(texture, transparency, useTransparency, cutout);

        cache[texture] = material;
        return material;
    }

    private static StandardMaterial3D CreateMaterial(
        Texture2D texture,
        BaseMaterial3D.TransparencyEnum transparency,
        bool useTransparency,
        bool cutout)
    {
        var material = new StandardMaterial3D
        {
            TextureFilter = BaseMaterial3D.TextureFilterEnum.Nearest
        };

        if (texture != null)
            material.AlbedoTexture = texture;

        if (useTransparency)
            material.Transparency = transparency;

        if (cutout)
        {
            material.AlphaScissorThreshold = 0.1f;
            material.RenderPriority = 0;
        }

        // Torch light comes from the block LightLevel pass, not material
        // emission. This keeps the torch sprite from visibly glowing.
        return material;
    }

    private static StandardMaterial3D GetSolidMaterial(Texture2D texture)
    {
        return GetCachedMaterial(
            _solidMaterialCache,
            texture,
            ref _solidFallbackMaterial,
            BaseMaterial3D.TransparencyEnum.Disabled,
            false,
            false
        );
    }

    private static StandardMaterial3D GetTransparentMaterial(Texture2D texture)
    {
        return GetCachedMaterial(
            _transparentMaterialCache,
            texture,
            ref _transparentFallbackMaterial,
            BaseMaterial3D.TransparencyEnum.Alpha,
            true,
            false
        );
    }

    private static StandardMaterial3D GetCutoutMaterial(Texture2D texture)
    {
        return GetCachedMaterial(
            _cutoutMaterialCache,
            texture,
            ref _cutoutFallbackMaterial,
            BaseMaterial3D.TransparencyEnum.AlphaScissor,
            true,
            true
        );
    }

    // Animated textures use a vertical frame strip and a companion .mcmeta
    // file. The same renderer can animate any future block/plant texture that
    // supplies this note; no per-texture animation code is needed.
    private static ShaderMaterial GetAnimatedMaterial(Texture2D texture)
    {
        if (texture == null || string.IsNullOrEmpty(texture.ResourcePath))
            return null;

        if (_animatedMaterialCache.TryGetValue(texture, out ShaderMaterial cached))
            return cached;

        if (_checkedAnimationTextures.Contains(texture))
            return null;

        _checkedAnimationTextures.Add(texture);
        string metadataPath = texture.ResourcePath + ".mcmeta";
        if (!FileAccess.FileExists(metadataPath))
            return null;

        int frameCount = Mathf.Max(1, texture.GetHeight() / Mathf.Max(1, texture.GetWidth()));
        int frameTimeTicks = 2;

        try
        {
            using JsonDocument document = JsonDocument.Parse(FileAccess.GetFileAsString(metadataPath));
            JsonElement root = document.RootElement;
            JsonElement animation = root.TryGetProperty("animation", out JsonElement value)
                ? value
                : root;

            if (animation.TryGetProperty("frames", out JsonElement frames) &&
                frames.TryGetInt32(out int configuredFrames))
                frameCount = Mathf.Clamp(configuredFrames, 1, 256);
            else if (animation.TryGetProperty("frame_count", out frames) &&
                     frames.TryGetInt32(out configuredFrames))
                frameCount = Mathf.Clamp(configuredFrames, 1, 256);

            if (animation.TryGetProperty("frametime", out JsonElement frametime) &&
                frametime.TryGetInt32(out int configuredTime))
                frameTimeTicks = Mathf.Clamp(configuredTime, 1, 200);
        }
        catch (Exception e)
        {
            GD.PrintErr($"[Chunk] Could not read animation metadata '{metadataPath}': {e.Message}");
        }

        _animationShader ??= new Shader
        {
            Code = @"shader_type spatial;
render_mode blend_mix, cull_disabled, unshaded;

uniform sampler2D frame_texture : source_color, filter_nearest, repeat_disable;
uniform int frame_count = 6;
uniform float frame_duration = 0.1;

void fragment() {
    float safe_count = max(float(frame_count), 1.0);
    float frame_index = mod(floor(TIME / max(frame_duration, 0.001)), safe_count);
    vec2 frame_uv = UV;
    frame_uv.y = (UV.y + frame_index) / safe_count;
    vec4 frame_color = texture(frame_texture, frame_uv);
    if (frame_color.a <= 0.01) {
        discard;
    }
    ALBEDO = frame_color.rgb;
    EMISSION = frame_color.rgb * 0.35;
    ALPHA = frame_color.a;
}"
        };

        var material = new ShaderMaterial { Shader = _animationShader };
        material.SetShaderParameter("frame_texture", texture);
        material.SetShaderParameter("frame_count", frameCount);
        // Minecraft-style frametime is measured in 20 Hz game ticks.
        material.SetShaderParameter("frame_duration", frameTimeTicks / 20.0f);
        _animatedMaterialCache[texture] = material;
        GD.Print($"[Chunk] Animated texture '{texture.ResourcePath}': {frameCount} frames, {frameTimeTicks} ticks/frame.");
        return material;
    }

    public void BuildMesh()
    {
        var solidSurfaces =
            new Dictionary<Texture2D, SurfaceTool>();

        // The empty barricade frame stays visible but contributes no physical
        // collision. It is committed to the render mesh only.
        var visualOnlySurfaces =
            new Dictionary<Texture2D, SurfaceTool>();

        var transparentSurfaces =
            new Dictionary<Texture2D, SurfaceTool>();

        var cutoutSurfaces =
            new Dictionary<Texture2D, SurfaceTool>();

        // Collision meshes only need rebuilding when a block's collision
        // shape/target changed. Liquid level updates and visual overlays can
        // rebuild the render mesh without touching physics geometry.
        bool rebuildCollision = _collisionDirty;
        SurfaceTool barricadeCollisionSurface = null;
        if (rebuildCollision)
        {
            barricadeCollisionSurface = new SurfaceTool();
            barricadeCollisionSurface.Begin(Mesh.PrimitiveType.Triangles);
        }

        bool hasBarricadeCollisionGeometry = false;
        SurfaceTool plantTargetSurface = null;
        if (rebuildCollision)
        {
            plantTargetSurface = new SurfaceTool();
            plantTargetSurface.Begin(Mesh.PrimitiveType.Triangles);
        }

        bool hasPlantTargets = false;
        bool hasNonAirBlocks = false;
        bool hasItemDisplayBlocks = false;
        bool hasMysteryBoxes = false;
        var blockResourceCache = new Dictionary<string, BlockResource>();
        List<(Vector3 Position, int LightLevel)> lightSources =
            _lightsDirty ? new List<(Vector3 Position, int LightLevel)>() : null;

        for (int x = 0; x < SIZE; x++)
        {
            for (int y = 0; y < HEIGHT; y++)
            {
                for (int z = 0; z < SIZE; z++)
                {
                    BlockState block =
                        _blocks[x, y, z];

                    if (block.IsAir() || string.IsNullOrEmpty(block.BlockId))
                        continue;

                    hasNonAirBlocks = true;
                    if (block.BlockId == "item_display")
                        hasItemDisplayBlocks = true;
                    if (block.BlockId == ContainerManager.MysteryBoxBlockId)
                        hasMysteryBoxes = true;

                    if (!blockResourceCache.TryGetValue(
                            block.BlockId,
                            out BlockResource resource))
                    {
                        resource = BlockRegistry.Instance.GetBlock(block.BlockId);
                        blockResourceCache[block.BlockId] = resource;
                    }

                    if (resource == null)
                        continue;

                    if (lightSources != null && resource.LightLevel > 0)
                    {
                        lightSources.Add((
                            new Vector3(x + 0.5f, y + 0.55f, z + 0.5f),
                            resource.LightLevel
                        ));
                    }

                    // A burning oak log pile emits campfire light without
                    // changing its solid block resource or collision.
                    if (lightSources != null && CampfireUtils.IsLit(block))
                    {
                        lightSources.Add((
                            new Vector3(x + 0.5f, y + 0.55f, z + 0.5f),
                            12
                        ));
                    }

                    // Death markers are opaque decorations, not transparent
                    // geometry and not part of the solid collision mesh.
                    var surfaces = block.BlockId == "death_cross"
                        ? visualOnlySurfaces
                        : resource.IsTransparent
                            ? transparentSurfaces
                            : solidSurfaces;

                    if (block.BlockId == "item_display")
                    {
                        // The visible object is a separate MeshInstance3D
                        // built with the exact mesh factory used by held items.
                        // Keep only the invisible target geometry in this mesh.
                        if (rebuildCollision)
                        {
                            AddItemDisplayTargetBox(plantTargetSurface, block, x, y, z);
                            hasPlantTargets = true;
                        }
                    }
                    else if (resource.IsLiquid)
                    {
                        AddLiquidFaces(
                            transparentSurfaces,
                            block,
                            resource,
                            x,
                            y,
                            z
                        );

                        // Springs are selectable/breakable even though liquids
                        // themselves do not create normal solid collision.
                        if (rebuildCollision && resource.IsLiquidSource)
                        {
                            AddPlantTargetCube(
                                plantTargetSurface,
                                x,
                                y,
                                z
                            );
                            hasPlantTargets = true;
                        }
                    }
                    else if (resource.IsFire)
                    {
                        AddFireFaces(
                            cutoutSurfaces,
                            resource.TextureSide ?? resource.TextureTop,
                            x,
                            y,
                            z,
                            resource.CrossHeight
                        );

                        // Fire is non-solid but remains selectable/breakable.
                        if (rebuildCollision)
                        {
                            AddPlantTargetCube(plantTargetSurface, x, y, z);
                            hasPlantTargets = true;
                        }
                    }
                    else if (resource.IsCross)
                    {
                        // Existing visual stays exactly the same.
                        AddCrossFaces(
                            cutoutSurfaces,
                            resource,
                            x,
                            y,
                            z,
                            block.BlockId == "web" ? GetStableWebRotation(x, y, z) : Vector3.Zero,
                            block.BlockId == "web"
                        );

                        // Invisible full-block target.
                        if (rebuildCollision)
                        {
                            AddPlantTargetCube(
                                plantTargetSurface,
                                x,
                                y,
                                z
                            );

                            hasPlantTargets = true;
                        }
                    }
                    else if (resource.IsFlatGround)
                    {
                        if (resource.IsThinItem)
                        {
                            AddThinItemFaces(
                                cutoutSurfaces,
                                resource,
                                x,
                                y,
                                z
                            );
                        }
                        else
                        {
                            AddFlatGroundFace(
                                cutoutSurfaces,
                                resource,
                                x,
                                y,
                                z
                            );
                        }

                        // Invisible target so flat-ground plants/items can be clicked.
                        if (rebuildCollision)
                        {
                            AddPlantTargetCube(
                                plantTargetSurface,
                                x,
                                y,
                                z
                            );

                            hasPlantTargets = true;
                        }
                    }
                    else if (resource.IsFence)
                    {
                        Texture2D fenceTexture = resource.TextureSide ?? resource.TextureTop;
                        AddFenceFaces(surfaces, fenceTexture, x, y, z);
                        if (rebuildCollision && barricadeCollisionSurface != null)
                        {
                            AddFenceCollisionFaces(barricadeCollisionSurface, fenceTexture, x, y, z);
                            hasBarricadeCollisionGeometry = true;
                        }
                    }
                    else if (resource.IsCustomShape)
                    {
                        // Barricades are pixel-extruded boards. Alpha-scissor
                        // leaves the cracks visible; collision uses the same
                        // remaining pixels, so undead cannot pass prematurely.
                        bool openBarricade =
                            BarricadeUtils.IsBarricade(block) &&
                            BarricadeUtils.GetPlankCount(block) == 0;

                        if (BarricadeUtils.IsBarricade(block))
                        {
                            Texture2D barricadeTexture =
                                BlockRegistry.Instance?.GetBarricadeTexture(
                                    BarricadeUtils.GetTextureVariant(block));

                            bool hasBoardGeometry = AddBarricadePixelPrisms(
                                cutoutSurfaces,
                                openBarricade ? null : barricadeCollisionSurface,
                                block,
                                barricadeTexture,
                                x, y, z);

                            if (!openBarricade && rebuildCollision && hasBoardGeometry)
                                hasBarricadeCollisionGeometry = true;

                            // The open frame remains visible and targetable
                            // for repair, but stops blocking movement.
                            if (openBarricade && rebuildCollision)
                            {
                                AddPlantTargetCube(plantTargetSurface, x, y, z);
                                hasPlantTargets = true;
                            }
                        }
                        else if (block.BlockId.EndsWith("_ladder", StringComparison.Ordinal))
                        {
                            if (!AddLadderPixelPrisms(
                                    surfaces, rebuildCollision ? barricadeCollisionSurface : null,
                                    resource.TextureSide, block.Rotation, x, y, z))
                            {
                                AddCustomShapeFaces(surfaces, block, resource, x, y, z);
                            }
                            else if (rebuildCollision)
                            {
                                // Ladder pixel prisms are also the physical
                                // collider: the thin panel can be stood on at
                                // its upper edge instead of being selection-only.
                                hasBarricadeCollisionGeometry = true;
                            }
                        }
                        else
                        {
                            AddCustomShapeFaces(surfaces, block, resource, x, y, z);
                        }

                        if (block.BlockId == ContainerManager.MysteryBoxBlockId &&
                            rebuildCollision &&
                            barricadeCollisionSurface != null)
                        {
                            AddMysteryBoxCollisionFloor(
                                barricadeCollisionSurface,
                                x, y, z, block.Rotation);
                            hasBarricadeCollisionGeometry = true;
                        }

                        if (block.BlockId == ContainerManager.MysteryBoxBlockId &&
                            rebuildCollision &&
                            plantTargetSurface != null)
                        {
                            // The Mystery Box model extends beyond its owning
                            // voxel. Add a layer-2 target covering the complete
                            // visible footprint so the player can aim at its
                            // front and sides, not only the top collision floor.
                            AddMysteryBoxTargetBox(
                                plantTargetSurface, x, y, z, block.Rotation);
                            hasPlantTargets = true;
                        }

                        // Cookable items sit on four small positions over
                        // the top layer of the crossed logs.
                        if (CampfireUtils.IsKindling(block))
                            AddCampfireFoodFaces(cutoutSurfaces, block, x, y, z);

                        // A lit wood pile uses only the two crossed flame
                        // planes. The perimeter flames are reserved for a
                        // standalone fire block.
                        if (CampfireUtils.IsLit(block))
                        {
                            Texture2D campfireTexture = BlockRegistry.Instance?.GetBlock("fire")?.TextureSide;
                            AddCampfireCrossFlames(
                                cutoutSurfaces,
                                campfireTexture,
                                x,
                                y,
                                z
                            );
                        }

                        // Non-solid custom shapes (such as torches) still
                        // need a selectable target, without blocking movement.
                        if (!resource.IsSolid && rebuildCollision)
                        {
                            AddPlantTargetCube(
                                plantTargetSurface,
                                x,
                                y,
                                z
                            );
                            hasPlantTargets = true;
                        }

                        // Bamboo leaves are a crossed plant-style texture
                        // drawn over the narrow bamboo stalk in the same cell.
                        if (block.HasFeature("bamboo:leaves"))
                        {
                            _bambooLeavesTexture ??= ResourceLoader.Load<Texture2D>(
                                "res://Assets/Textures/Plants/bamboo_leaves.png"
                            );

                            if (_bambooLeavesTexture != null)
                            {
                                AddCrossTextureFaces(
                                    cutoutSurfaces,
                                    _bambooLeavesTexture,
                                    x,
                                    y,
                                    z,
                                    1f
                                );
                            }
                        }
                    }
                    else if (IsLayeredGroundBlock(block) && block.LayerHeight > 0 && block.LayerHeight < 16)
                    {
                        AddLayeredGroundFaces(surfaces, block, resource, x, y, z);
                    }
                    else if (block.IsFullBlock())
                    {
                        AddFullBlockFaces(
                            surfaces,
                            block,
                            resource,
                            x,
                            y,
                            z
                        );

                        if (block.Features != null && block.Features.Length > 0)
                        {
                            var overlay =
                                OverlayRegistry.Instance?.GetOverlayFromBlockState(block);

                            if (overlay != null)
                            {
                                AddOverlayFaces(
                                    cutoutSurfaces,
                                    overlay.OverlayTexture,
                                    resource,
                                    x,
                                    y,
                                    z
                                );
                            }
                        }
                    }
                    else
                    {
                        AddChiseledBlockFaces(
                            surfaces,
                            block,
                            resource,
                            x,
                            y,
                            z
                        );
                    }
                }
            }
        }

        var arrayMesh = new ArrayMesh();
        var solidOnlyMesh = rebuildCollision ? new ArrayMesh() : null;
        var plantTargetMesh = rebuildCollision ? new ArrayMesh() : null;

        if (rebuildCollision && hasPlantTargets)
        {
            plantTargetSurface.GenerateNormals();

            plantTargetSurface.Commit(
                plantTargetMesh
            );
        }

        foreach (var kvp in cutoutSurfaces)
        {
            kvp.Value.GenerateNormals();
            kvp.Value.Commit(arrayMesh);

            int surfIdx = arrayMesh.GetSurfaceCount() - 1;
            if (surfIdx >= 0)
                arrayMesh.SurfaceSetMaterial(
                    surfIdx,
                    GetAnimatedMaterial(kvp.Key) as Material ?? GetCutoutMaterial(kvp.Key)
                );
        }

        foreach (var kvp in solidSurfaces)
        {
            kvp.Value.GenerateNormals();
            kvp.Value.Commit(arrayMesh);
            if (rebuildCollision)
                kvp.Value.Commit(solidOnlyMesh);

            int surfIdx = arrayMesh.GetSurfaceCount() - 1;
            if (surfIdx >= 0)
                arrayMesh.SurfaceSetMaterial(
                    surfIdx,
                    GetAnimatedMaterial(kvp.Key) as Material ?? GetSolidMaterial(kvp.Key)
                );
        }

        if (rebuildCollision &&
            hasBarricadeCollisionGeometry &&
            barricadeCollisionSurface != null)
        {
            barricadeCollisionSurface.GenerateNormals();
            barricadeCollisionSurface.Commit(solidOnlyMesh);
        }

        foreach (var kvp in visualOnlySurfaces)
        {
            kvp.Value.GenerateNormals();
            kvp.Value.Commit(arrayMesh);

            int surfIdx = arrayMesh.GetSurfaceCount() - 1;
            if (surfIdx >= 0)
                arrayMesh.SurfaceSetMaterial(surfIdx, GetSolidMaterial(kvp.Key));
        }

        foreach (var kvp in transparentSurfaces)
        {
            kvp.Value.GenerateNormals();
            kvp.Value.Commit(arrayMesh);

            int surfIdx = arrayMesh.GetSurfaceCount() - 1;
            if (surfIdx >= 0)
                arrayMesh.SurfaceSetMaterial(
                    surfIdx,
                    GetAnimatedMaterial(kvp.Key) as Material ?? GetTransparentMaterial(kvp.Key)
                );
        }

        int renderSurfaceCount = arrayMesh.GetSurfaceCount();
        bool retryEmptyRenderMesh =
            renderSurfaceCount == 0 &&
            hasNonAirBlocks &&
            _emptyMeshBuildRetries < MaxEmptyMeshBuildRetries;

        if (renderSurfaceCount > 0)
        {
            _meshInstance.Mesh = arrayMesh;
            _emptyMeshBuildRetries = 0;
        }
        else if (retryEmptyRenderMesh)
        {
            // Keep the last good render mesh while textures/materials finish
            // resolving. Retry a transient empty rebuild instead of exposing
            // a temporary hole in the world during an edit.
            _emptyMeshBuildRetries++;
        }
        else
        {
            _meshInstance.Mesh = null;
            _emptyMeshBuildRetries = 0;
        }

        if (rebuildCollision)
        {
            // Rebuild both collision systems together. Calling the plant
            // target builder with an empty mesh also removes a stale target
            // after the last plant in a chunk is broken.
            CallDeferred("BuildCollision", solidOnlyMesh);
            CallDeferred("BuildPlantTargetCollision", plantTargetMesh);
            _collisionDirty = false;
        }

        if (_lightsDirty)
        {
            RebuildBlockLights(lightSources);
            _lightsDirty = false;
        }

        // Avoid a second full 16x16x16 scan on every chunk rebuild.
        // Only chunks that currently have, or previously had, item displays
        // need the separate held-model instances refreshed.
        if (hasItemDisplayBlocks || _itemDisplayRoot.GetChildCount() > 0)
            RebuildPlacedItemDisplayModels();

        if (hasMysteryBoxes || _mysteryBoxVisuals.Count > 0)
            RebuildMysteryBoxVisuals();

        IsGenerated = true;
        _isDirty = retryEmptyRenderMesh;
        _meshRebuildCooldown = MeshRebuildMinInterval;
    }

    public void SetMysteryBoxVisualState(
        Vector3I localPosition,
        bool lidOpen,
        string displayItemId,
        bool spinning,
        bool prizeRaised = true)
    {
        if (localPosition.X < 0 || localPosition.X >= SIZE ||
            localPosition.Y < 0 || localPosition.Y >= HEIGHT ||
            localPosition.Z < 0 || localPosition.Z >= SIZE)
            return;

        if (!_mysteryBoxVisuals.TryGetValue(localPosition, out MysteryBoxVisualState state))
        {
            RebuildMysteryBoxVisuals();
            if (!_mysteryBoxVisuals.TryGetValue(localPosition, out state))
                return;
        }

        state.LidOpen = lidOpen;
        state.Spinning = spinning;
        state.PrizeRaised = prizeRaised;

        string itemId = displayItemId ?? "";
        if (!string.Equals(state.ItemId, itemId, StringComparison.Ordinal))
        {
            state.ItemId = itemId;
            UpdateMysteryBoxPrizeMesh(state, itemId);
        }
    }

    private void RebuildMysteryBoxVisuals()
    {
        if (_mysteryBoxVisualRoot == null ||
            !GodotObject.IsInstanceValid(_mysteryBoxVisualRoot))
            return;

        var found = new HashSet<Vector3I>();
        for (int x = 0; x < SIZE; x++)
        for (int y = 0; y < HEIGHT; y++)
        for (int z = 0; z < SIZE; z++)
        {
            BlockState block = _blocks[x, y, z];
            if (block.BlockId != ContainerManager.MysteryBoxBlockId)
                continue;

            Vector3I local = new(x, y, z);
            found.Add(local);

            if (!_mysteryBoxVisuals.TryGetValue(local, out MysteryBoxVisualState state))
            {
                state = CreateMysteryBoxVisual(local);
                if (state != null)
                    _mysteryBoxVisuals[local] = state;
            }

            if (state?.Root != null && GodotObject.IsInstanceValid(state.Root))
            {
                state.Root.Position = new Vector3(x + 0.5f, y, z + 0.5f);
                state.Root.Rotation = new Vector3(
                    0f, -(block.Rotation % 4) * Mathf.Pi * 0.5f, 0f);
            }
        }

        var removed = new List<Vector3I>();
        foreach (var entry in _mysteryBoxVisuals)
        {
            if (!found.Contains(entry.Key))
                removed.Add(entry.Key);
        }

        foreach (Vector3I local in removed)
        {
            MysteryBoxVisualState state = _mysteryBoxVisuals[local];
            if (state?.Root != null && GodotObject.IsInstanceValid(state.Root))
                state.Root.QueueFree();
            _mysteryBoxVisuals.Remove(local);
        }
    }

    private MysteryBoxVisualState CreateMysteryBoxVisual(Vector3I localPosition)
    {
        var state = new MysteryBoxVisualState();
        state.Root = new Node3D
        {
            Name = $"MysteryBox_{localPosition.X}_{localPosition.Y}_{localPosition.Z}",
            Position = new Vector3(
                localPosition.X + 0.5f,
                localPosition.Y,
                localPosition.Z + 0.5f)
        };

        BlockResource block = BlockRegistry.Instance?.GetBlock(
            ContainerManager.MysteryBoxBlockId);
        if (block != null)
            state.Root.Rotation = new Vector3(
                0f, -(GetBlock(localPosition.X, localPosition.Y, localPosition.Z).Rotation % 4) *
                    Mathf.Pi * 0.5f, 0f);

        _mysteryBoxVisualRoot.AddChild(state.Root);

        state.LidPivot = new Node3D
        {
            Name = "AnimatedLidPivot",
            Position = new Vector3(0f, 8.5f / 16f, 0.375f)
        };

        string lidModelPath = "res://Assets/Models/Custom/mystery_lid.json";
        Mesh lidMesh = HeldItemModelBuilder.BuildCustomModelMesh(lidModelPath, out _);
        if (lidMesh != null)
        {
            var lidVisual = new MeshInstance3D
            {
                Name = "AnimatedMysteryLid",
                Mesh = lidMesh,
                Position = new Vector3(0f, 0f, -0.375f)
            };

            Texture2D texture = block?.TextureSide ?? block?.TextureTop;
            if (texture != null)
            {
                lidVisual.MaterialOverride = new StandardMaterial3D
                {
                    AlbedoTexture = texture,
                    TextureFilter = BaseMaterial3D.TextureFilterEnum.Nearest
                };
            }

            state.LidPivot.AddChild(lidVisual);
        }

        state.Root.AddChild(state.LidPivot);

        state.PrizePivot = new Node3D
        {
            Name = "MysteryPrizePivot",
            Position = new Vector3(0f, state.PrizeHeight, 0f)
        };
        state.PrizeMesh = new MeshInstance3D { Name = "MysteryPrizeModel" };
        state.PrizePivot.AddChild(state.PrizeMesh);
        state.PrizePivot.Visible = false;
        state.Root.AddChild(state.PrizePivot);

        return state;
    }

    private void UpdateMysteryBoxPrizeMesh(
        MysteryBoxVisualState state,
        string itemId)
    {
        if (state?.PrizeMesh == null || !GodotObject.IsInstanceValid(state.PrizeMesh))
            return;

        if (string.IsNullOrWhiteSpace(itemId))
        {
            state.PrizeMesh.Mesh = null;
            state.PrizeMesh.MaterialOverride = null;
            state.PrizeMesh.Scale = Vector3.One;
            state.PrizeMesh.RotationDegrees = Vector3.Zero;
            state.PrizePivot.Visible = false;
            return;
        }

        ItemResource item = ItemRegistry.Instance?.GetItem(itemId);
        BlockResource block = null;
        string placedBlockId = item?.PlacesBlockId;
        if (string.IsNullOrWhiteSpace(placedBlockId) &&
            BlockRegistry.Instance?.BlockExists(itemId) == true)
        {
            placedBlockId = itemId;
        }

        if (!string.IsNullOrWhiteSpace(placedBlockId))
            block = BlockRegistry.Instance?.GetBlock(placedBlockId);

        // Resolve non-block art through the exact same recursive texture
        // lookup used by held items (including tools stored in subfolders).
        Texture2D heldItemTexture = HeldItemModelBuilder.FindItemTexture(itemId);
        bool isSpriteBlock = block != null &&
            (block.IsCross || block.IsFlatGround || block.IsThinItem);
        Texture2D texture = isSpriteBlock
            ? (heldItemTexture ?? item?.Icon ?? block.TextureSide ?? block.TextureTop)
            : (item?.Icon ?? block?.TextureSide ?? block?.TextureTop ?? heldItemTexture);

        Mesh prizeModel = null;
        Vector3 modelScale = Vector3.One;

        // Use an authored 3D gun model whenever one exists, at the same
        // unscaled model size used by the held-item renderer.
        string gunPath = $"res://Assets/Models/Custom/guns/{itemId}.json";
        if (Godot.FileAccess.FileExists(gunPath))
        {
            prizeModel = HeldItemModelBuilder.BuildCustomModelMesh(gunPath, out _);
            // Mystery Box prizes keep the original display orientation.
            // Held-item gun rotations are only for first-person weapon models.
            state.PrizeMesh.RotationDegrees = Vector3.Zero;
        }
        else
        {
            state.PrizeMesh.RotationDegrees = Vector3.Zero;
        }

        // Authored Blockbench block/item models also keep their original
        // model-unit proportions; do not shrink them to a generic token size.
        if (prizeModel == null && block != null &&
            !string.IsNullOrWhiteSpace(block.CustomModelPath))
        {
            prizeModel = HeldItemModelBuilder.BuildCustomModelMesh(
                block.CustomModelPath, out _);
        }

        // Ordinary full block items display as a full 16-pixel cube.
        if (prizeModel == null && block != null && !isSpriteBlock &&
            !block.IsCustomShape &&
            !block.IsFence &&
            !block.IsFire)
        {
            prizeModel = HeldItemModelBuilder.BuildBlockCube(Vector3.One);
        }

        if (prizeModel != null)
        {
            state.PrizeMesh.Mesh = prizeModel;
            state.PrizeMesh.Scale = modelScale;
            state.PrizeMesh.MaterialOverride = new StandardMaterial3D
            {
                AlbedoTexture = texture,
                AlbedoColor = texture == null ? new Color(0.9f, 0.8f, 0.45f) : Colors.White,
                TextureFilter = BaseMaterial3D.TextureFilterEnum.Nearest,
                Transparency = BaseMaterial3D.TransparencyEnum.AlphaScissor,
                AlphaScissorThreshold = 0.5f,
                CullMode = BaseMaterial3D.CullModeEnum.Disabled
            };
        }
        else if (texture != null)
        {
            // Match Player.HeldItems.cs: one world unit per 16 pixels and
            // exactly one texture pixel of depth. A 16x16 icon becomes a
            // true 16x16x1-pixel prism instead of a squashed 7-8px sprite.
            float pixelSize = 1f / 16f;
            float width = texture.GetWidth() * pixelSize;
            float height = texture.GetHeight() * pixelSize;
            state.PrizeMesh.Mesh = HeldItemModelBuilder.BuildVoxelSprite(
                texture, width, height, pixelSize);
            state.PrizeMesh.Scale = Vector3.One;
            state.PrizeMesh.MaterialOverride = new StandardMaterial3D
            {
                AlbedoTexture = texture,
                TextureFilter = BaseMaterial3D.TextureFilterEnum.Nearest,
                Transparency = BaseMaterial3D.TransparencyEnum.AlphaScissor,
                AlphaScissorThreshold = 0.5f,
                CullMode = BaseMaterial3D.CullModeEnum.Disabled
            };
        }
        else
        {
            state.PrizeMesh.Mesh = HeldItemModelBuilder.BuildBlockCube(
                new Vector3(0.28f, 0.28f, 0.28f));
            state.PrizeMesh.Scale = Vector3.One;
            state.PrizeMesh.MaterialOverride = new StandardMaterial3D
            {
                AlbedoColor = new Color(0.9f, 0.8f, 0.45f),
                ShadingMode = BaseMaterial3D.ShadingModeEnum.Unshaded
            };
        }

        state.PrizePivot.Visible = state.PrizeMesh.Mesh != null;
    }

    private void UpdateMysteryBoxVisuals(float delta)
    {
        if (_mysteryBoxVisuals.Count == 0)
            return;

        foreach (MysteryBoxVisualState state in _mysteryBoxVisuals.Values)
        {
            if (state == null || state.Root == null ||
                !GodotObject.IsInstanceValid(state.Root))
                continue;

            state.Clock += delta;
            float targetLidAngle = state.LidOpen ? 1.9f : 0f;
            state.LidAngle = Mathf.MoveToward(
                state.LidAngle, targetLidAngle, delta * 2.8f);
            state.LidPivot.Rotation = new Vector3(state.LidAngle, 0f, 0f);

            float targetPrizeHeight = state.PrizeRaised ? 0.95f : -0.28f;
            float prizeSpeed = state.PrizeRaised ? 1.35f : 0.72f;
            state.PrizeHeight = Mathf.MoveToward(
                state.PrizeHeight, targetPrizeHeight, delta * prizeSpeed);

            if (state.PrizeMesh.Mesh != null)
            {
                state.PrizePivot.Visible = state.PrizeHeight > -0.12f;
                float bob = state.PrizeRaised
                    ? Mathf.Sin(state.Clock * 3.4f) * 0.035f
                    : 0f;
                state.PrizePivot.Position = new Vector3(
                    0f, state.PrizeHeight + bob, 0f);
                float spinSpeed = state.Spinning ? 2.75f : 1.0f;
                state.PrizePivot.Rotation = new Vector3(
                    0f, state.Clock * spinSpeed, 0f);
            }
        }
    }

    // Recreate dynamic point lights from blocks in this chunk.
    // LightLevel is also stored on BlockResource so future voxel-light
    // propagation can use the same source strength.
    private void RebuildBlockLights(
        List<(Vector3 Position, int LightLevel)> lightSources)
    {
        foreach (OmniLight3D oldLight in _blockLights)
        {
            if (oldLight == null || !GodotObject.IsInstanceValid(oldLight))
                continue;

            RemoveChild(oldLight);
            oldLight.QueueFree();
        }

        _blockLights.Clear();

        if (lightSources == null || lightSources.Count == 0)
            return;

        foreach (var source in lightSources)
        {
            var light = new OmniLight3D
            {
                Name = $"BlockLight_{_blockLights.Count}",
                LightColor = new Color(1.0f, 0.72f, 0.42f),
                LightEnergy = 1.35f,
                OmniRange = Mathf.Clamp(source.LightLevel * 0.65f, 2.0f, 12.0f),
                ShadowEnabled = false
            };

            AddChild(light);
            light.Position = source.Position;
            _blockLights.Add(light);
        }
    }

    // ============================================================
    // CUSTOM SHAPE BLOCKS
    // ============================================================
    //
    // Creates a centered rectangular box inside the normal
    // 1x1x1 world block.
    //
    // Example:
    // Twig = 2x16x2
    //       width  = 2/16
    //       height = 16/16
    //       depth  = 2/16
    //
    // The custom shape always starts at the bottom of the block
    // and is centered horizontally.
    //
    // All six faces are rendered. We intentionally do not use
    // normal full-block face culling here because a small custom
    // block next to a full block still has visible faces.
    // ============================================================

private sealed class CustomModelFace
{
    public Vector4 Uv;
    public int Rotation;
}

private sealed class CustomModelElement
{
    public Vector3 From;
    public Vector3 To;
    public readonly Dictionary<FaceDirection, CustomModelFace> Faces = new();
}

private static readonly Dictionary<string, List<CustomModelElement>> _customModelElementCache = new();

private static List<CustomModelElement> LoadCustomModelElements(string path)
{
    if (_customModelElementCache.TryGetValue(path, out var cached))
        return cached;

    var elements = new List<CustomModelElement>();

    if (Godot.FileAccess.FileExists(path))
    {
        try
        {
            using var file = Godot.FileAccess.Open(path, Godot.FileAccess.ModeFlags.Read);
            using var document = JsonDocument.Parse(file.GetAsText());

            if (document.RootElement.TryGetProperty("elements", out JsonElement array) &&
                array.ValueKind == JsonValueKind.Array)
            {
                foreach (JsonElement element in array.EnumerateArray())
                {
                    if (!element.TryGetProperty("from", out JsonElement from) ||
                        !element.TryGetProperty("to", out JsonElement to) ||
                        from.GetArrayLength() < 3 || to.GetArrayLength() < 3)
                        continue;

                    var parsedElement = new CustomModelElement
                    {
                        From = new Vector3(from[0].GetSingle(), from[1].GetSingle(), from[2].GetSingle()),
                        To = new Vector3(to[0].GetSingle(), to[1].GetSingle(), to[2].GetSingle())
                    };

                    // Preserve per-face pixel UV rectangles and quarter-turn rotations.
                    if (element.TryGetProperty("faces", out JsonElement faces) &&
                        faces.ValueKind == JsonValueKind.Object)
                    {
                        foreach (JsonProperty faceProperty in faces.EnumerateObject())
                        {
                            // Minecraft block-model JSON calls these faces
                            // "up" and "down"; the voxel renderer calls them Top/Bottom.
                            FaceDirection direction;
                            switch (faceProperty.Name.ToLowerInvariant())
                            {
                                case "up": direction = FaceDirection.Top; break;
                                case "down": direction = FaceDirection.Bottom; break;
                                case "north": direction = FaceDirection.North; break;
                                case "south": direction = FaceDirection.South; break;
                                case "east": direction = FaceDirection.East; break;
                                case "west": direction = FaceDirection.West; break;
                                default:
                                    if (!Enum.TryParse(faceProperty.Name, true, out direction))
                                        continue;
                                    break;
                            }

                            JsonElement faceData = faceProperty.Value;
                            if (!faceData.TryGetProperty("uv", out JsonElement uv) ||
                                uv.ValueKind != JsonValueKind.Array ||
                                uv.GetArrayLength() < 4)
                                continue;

                            parsedElement.Faces[direction] = new CustomModelFace
                            {
                                Uv = new Vector4(
                                    uv[0].GetSingle(), uv[1].GetSingle(),
                                    uv[2].GetSingle(), uv[3].GetSingle()),
                                Rotation = faceData.TryGetProperty("rotation", out JsonElement rotation)
                                    ? rotation.GetInt32()
                                    : 0
                            };
                        }
                    }

                    elements.Add(parsedElement);
                }
            }
        }
        catch (Exception e)
        {
            GD.PrintErr($"[Chunk] Could not load custom block model '{path}': {e.Message}");
        }
    }
    else
    {
        GD.PrintErr($"[Chunk] Custom block model file not found: {path}");
    }

    _customModelElementCache[path] = elements;
    return elements;
}

private void AddMysteryBoxTargetBox(
    SurfaceTool surface,
    int x,
    int y,
    int z,
    int rotation)
{
    if (surface == null)
        return;

    // Match the authored Mystery Box model footprint: 44px wide,
    // 12px deep, and 9px tall. Rotate the footprint around its owning
    // voxel in the same quarter-turn steps as the visible model.
    Vector2[] corners =
    {
        new Vector2(-14f / 16f, 2f / 16f),
        new Vector2(30f / 16f, 2f / 16f),
        new Vector2(30f / 16f, 14f / 16f),
        new Vector2(-14f / 16f, 14f / 16f)
    };

    int turns = ((rotation % 4) + 4) % 4;
    float minX = float.MaxValue;
    float maxX = float.MinValue;
    float minZ = float.MaxValue;
    float maxZ = float.MinValue;

    foreach (Vector2 corner in corners)
    {
        Vector2 point = corner;
        for (int turn = 0; turn < turns; turn++)
            point = new Vector2(1f - point.Y, point.X);

        minX = Mathf.Min(minX, point.X);
        maxX = Mathf.Max(maxX, point.X);
        minZ = Mathf.Min(minZ, point.Y);
        maxZ = Mathf.Max(maxZ, point.Y);
    }

    float bottomY = y;
    float topY = y + 9f / 16f;
    float left = x + minX;
    float right = x + maxX;
    float front = z + minZ;
    float back = z + maxZ;

    // Selection-only closed AABB. This surface is assigned to the
    // non-solid raycast target layer, not the player movement collider.
    AddQuad(surface, new[]
    {
        new Vector3(left, topY, front), new Vector3(right, topY, front),
        new Vector3(right, topY, back), new Vector3(left, topY, back)
    });
    AddQuad(surface, new[]
    {
        new Vector3(left, bottomY, back), new Vector3(right, bottomY, back),
        new Vector3(right, bottomY, front), new Vector3(left, bottomY, front)
    });
    AddQuad(surface, new[]
    {
        new Vector3(left, bottomY, front), new Vector3(right, bottomY, front),
        new Vector3(right, topY, front), new Vector3(left, topY, front)
    });
    AddQuad(surface, new[]
    {
        new Vector3(right, bottomY, back), new Vector3(left, bottomY, back),
        new Vector3(left, topY, back), new Vector3(right, topY, back)
    });
    AddQuad(surface, new[]
    {
        new Vector3(left, bottomY, back), new Vector3(left, bottomY, front),
        new Vector3(left, topY, front), new Vector3(left, topY, back)
    });
    AddQuad(surface, new[]
    {
        new Vector3(right, bottomY, front), new Vector3(right, bottomY, back),
        new Vector3(right, topY, back), new Vector3(right, topY, front)
    });
}

private static void AddMysteryBoxCollisionFloor(
    SurfaceTool surface,
    int x,
    int y,
    int z,
    int rotation)
{
    if (surface == null)
        return;

    // Collision-only floor just beneath the authored top rim. The
    // original ring texture remains visible while the recessed interior
    // still has a stable surface beneath it.
    Vector2[] corners =
    {
        new Vector2(-0.83f, 0.83f),
        new Vector2(1.83f, 0.83f),
        new Vector2(1.83f, 0.17f),
        new Vector2(-0.83f, 0.17f)
    };

    int turns = ((rotation % 4) + 4) % 4;
    for (int i = 0; i < corners.Length; i++)
    {
        Vector2 point = corners[i];
        for (int turn = 0; turn < turns; turn++)
            point = new Vector2(1f - point.Y, point.X);
        corners[i] = point;
    }

    float floorY = y + 7.92f / 16f;
    Vector3 a = new(x + corners[0].X, floorY, z + corners[0].Y);
    Vector3 b = new(x + corners[1].X, floorY, z + corners[1].Y);
    Vector3 c = new(x + corners[2].X, floorY, z + corners[2].Y);
    Vector3 d = new(x + corners[3].X, floorY, z + corners[3].Y);

    // Upward-facing winding for the two collision triangles.
    surface.AddVertex(a);
    surface.AddVertex(b);
    surface.AddVertex(c);
    surface.AddVertex(a);
    surface.AddVertex(c);
    surface.AddVertex(d);
}

private void AddCustomModelFaces(
    Dictionary<Texture2D, SurfaceTool> surfaces,
    BlockState block,
    BlockResource resource,
    int x,
    int y,
    int z)
{
    List<CustomModelElement> elements = LoadCustomModelElements(resource.CustomModelPath);

    // Oak pile cuboids are stored in pairs at each height. Sort them from
    // the lowest Y level upward so adding fills the bottom first and reducing
    // the count always removes the topmost logs first.
    List<CustomModelElement> drawElements = elements;
    int visibleElementCount = elements.Count;

    // The Mystery Box's upper cuboid is a separate rotating lid. Keep only
    // the base in the static chunk mesh; the lid is rendered by the animated
    // visual root above so it can pivot without rebuilding the chunk.
    if (resource.BlockId == ContainerManager.MysteryBoxBlockId &&
        visibleElementCount > 1)
        visibleElementCount--;

    if (CampfireUtils.IsKindling(block))
    {
        drawElements = new List<CustomModelElement>(elements);
        drawElements.Sort((a, b) =>
        {
            int byY = a.From.Y.CompareTo(b.From.Y);
            if (byY != 0) return byY;
            int byX = a.From.X.CompareTo(b.From.X);
            if (byX != 0) return byX;
            return a.From.Z.CompareTo(b.From.Z);
        });

        visibleElementCount = GetOakLogPileCollisionCount(block);
        visibleElementCount = Mathf.Clamp(visibleElementCount, 0, drawElements.Count);
    }

    for (int elementIndex = 0; elementIndex < visibleElementCount; elementIndex++)
    {
        CustomModelElement element = drawElements[elementIndex];
        float x0 = x + element.From.X / 16f;
        float y0 = y + element.From.Y / 16f;
        float z0 = z + element.From.Z / 16f;
        float x1 = x + element.To.X / 16f;
        float y1 = y + element.To.Y / 16f;
        float z1 = z + element.To.Z / 16f;

        // Kindling piles rotate in four horizontal directions around the
        // block center. This turns the crossed-log model as a whole rather
        // than putting the logs on their sides like ordinary axis logs.
        // Any rotatable custom model (including perk machines) keeps its
        // model-defined face UVs while its geometry turns to the placed facing.
        int quarterTurns =
            (CampfireUtils.IsKindling(block) || resource.CanRotate)
                ? block.Rotation % 4
                : 0;
        if (quarterTurns != 0)
        {
            Vector2[] corners =
            {
                new Vector2(x0 - x, z0 - z),
                new Vector2(x0 - x, z1 - z),
                new Vector2(x1 - x, z0 - z),
                new Vector2(x1 - x, z1 - z)
            };
            float minX = float.MaxValue, maxX = float.MinValue;
            float minZ = float.MaxValue, maxZ = float.MinValue;
            foreach (Vector2 corner in corners)
            {
                Vector2 rotated = quarterTurns switch
                {
                    1 => new Vector2(1f - corner.Y, corner.X),
                    2 => new Vector2(1f - corner.X, 1f - corner.Y),
                    _ => new Vector2(corner.Y, 1f - corner.X)
                };
                minX = Mathf.Min(minX, rotated.X);
                maxX = Mathf.Max(maxX, rotated.X);
                minZ = Mathf.Min(minZ, rotated.Y);
                maxZ = Mathf.Max(maxZ, rotated.Y);
            }
            x0 = x + minX;
            x1 = x + maxX;
            z0 = z + minZ;
            z1 = z + maxZ;
        }

        float sx = x1 - x0;
        float sy = y1 - y0;
        float sz = z1 - z0;

        bool isKindling = CampfireUtils.IsKindling(block);
        bool alongX = sx >= sy && sx >= sz;
        bool alongZ = sz >= sx && sz >= sy;

        foreach (FaceDirection sourceFace in new[]
        {
            FaceDirection.Top, FaceDirection.Bottom,
            FaceDirection.North, FaceDirection.South,
            FaceDirection.East, FaceDirection.West
        })
        {
            if (!element.Faces.TryGetValue(sourceFace, out CustomModelFace modelFace))
                continue;

            bool isPerkMachine =
                string.Equals(resource.BlockId, "juggernog", StringComparison.OrdinalIgnoreCase) ||
                resource.BlockId.EndsWith("_machine", StringComparison.OrdinalIgnoreCase);
            FaceDirection destinationFace = sourceFace;
            if (isPerkMachine)
            {
                destinationFace = destinationFace switch
                {
                    FaceDirection.East => FaceDirection.West,
                    FaceDirection.West => FaceDirection.East,
                    _ => destinationFace
                };
            }

            FaceDirection face = RotateKindlingFace(destinationFace, quarterTurns);
            Texture2D texture;
            Vector4 faceUv;
            int uvRotation;

            if (isKindling)
            {
                // Only crossed log piles use the special bark/end-grain crop.
                // Applying it to every custom model discarded perk-machine UVs.
                bool isEnd =
                    (alongX && (face == FaceDirection.East || face == FaceDirection.West)) ||
                    (alongZ && (face == FaceDirection.North || face == FaceDirection.South)) ||
                    (!alongX && !alongZ &&
                     (face == FaceDirection.Top || face == FaceDirection.Bottom));

                bool positiveEnd =
                    face == FaceDirection.Top ||
                    face == FaceDirection.South ||
                    face == FaceDirection.East;

                texture = isEnd
                    ? (positiveEnd ? resource.TextureTop : resource.TextureBottom)
                    : resource.TextureSide;

                uvRotation =
                    (modelFace.Rotation + (quarterTurns * 90) + (isEnd ? 0 : 90)) % 360;
                faceUv = isEnd
                    ? new Vector4(6f, 6f, 10f, 10f)
                    : GetCenteredLogBarkUv(sx, sy, sz, face, uvRotation);
            }
            else
            {
                // Perk machines and other Blockbench models use their own
                // authored face UV rectangles and optional face rotations.
                texture = face == FaceDirection.Top
                    ? (resource.TextureTop ?? resource.TextureSide)
                    : face == FaceDirection.Bottom
                        ? (resource.TextureBottom ?? resource.TextureSide)
                        : (resource.TextureSide ?? resource.TextureTop);

                uvRotation = modelFace.Rotation;
                faceUv = modelFace.Uv;
            }

            if (texture == null)
                continue;

            Vector3[] vertices = GetCustomShapeFaceVertices(
                x0, y0, z0, sx, sy, sz, face);

            AddCustomModelQuad(
                GetOrCreateSurface(surfaces, texture),
                vertices,
                faceUv,
                uvRotation,
                invertVerticalUv: isKindling,
                invertHorizontalUv: isPerkMachine && sourceFace == FaceDirection.North);
        }
    }
}

private static FaceDirection RotateKindlingFace(FaceDirection face, int quarterTurns)
{
    if (face == FaceDirection.Top || face == FaceDirection.Bottom)
        return face;

    int turns = ((quarterTurns % 4) + 4) % 4;
    for (int i = 0; i < turns; i++)
    {
        face = face switch
        {
            FaceDirection.North => FaceDirection.East,
            FaceDirection.East => FaceDirection.South,
            FaceDirection.South => FaceDirection.West,
            FaceDirection.West => FaceDirection.North,
            _ => face
        };
    }
    return face;
}

private static Vector4 GetCenteredLogBarkUv(
    float sx,
    float sy,
    float sz,
    FaceDirection face,
    int rotationDegrees)
{
    float faceWidth;
    float faceHeight;

    switch (face)
    {
        case FaceDirection.Top:
        case FaceDirection.Bottom:
            faceWidth = sx;
            faceHeight = sz;
            break;
        case FaceDirection.North:
        case FaceDirection.South:
            faceWidth = sx;
            faceHeight = sy;
            break;
        default: // East / West
            faceWidth = sz;
            faceHeight = sy;
            break;
    }

    // UV rotation swaps the source rectangle's width and height.
    bool quarterTurn = ((rotationDegrees / 90) & 1) != 0;
    float cropWidth = (quarterTurn ? faceHeight : faceWidth) * 16f;
    float cropHeight = (quarterTurn ? faceWidth : faceHeight) * 16f;

    cropWidth = Mathf.Clamp(cropWidth, 1f, 16f);
    cropHeight = Mathf.Clamp(cropHeight, 1f, 16f);

    float uMin = (16f - cropWidth) * 0.5f;
    float vMin = (16f - cropHeight) * 0.5f;
    return new Vector4(uMin, vMin, uMin + cropWidth, vMin + cropHeight);
}

private void AddCustomModelQuad(
    SurfaceTool surface,
    Vector3[] vertices,
    Vector4 pixelUv,
    int rotationDegrees,
    bool invertVerticalUv = false,
    bool invertHorizontalUv = false)
{
    float u1 = pixelUv.X / 16f;
    float u2 = pixelUv.Z / 16f;
    // Godot's 3D mesh UV origin is the top-left of the texture, matching
    // Minecraft/Blockbench model UV coordinates. Keep that mapping for
    // Blockbench props and vending machines. Oak log-pile bark keeps its
    // earlier orientation so this fix does not change an unrelated asset.
    float v1 = pixelUv.Y / 16f;
    float v2 = pixelUv.W / 16f;
    if (invertVerticalUv)
    {
        v1 = 1f - v1;
        v2 = 1f - v2;
    }

    float uMin = Mathf.Min(u1, u2);
    float uMax = Mathf.Max(u1, u2);
    float vMin = Mathf.Min(v1, v2);
    float vMax = Mathf.Max(v1, v2);

    Vector2[] uvs =
    {
        new Vector2(uMin, vMax),
        new Vector2(uMax, vMax),
        new Vector2(uMax, vMin),
        new Vector2(uMin, vMin)
    };

    if (u2 < u1)
        for (int i = 0; i < uvs.Length; i++)
            uvs[i].X = uMin + uMax - uvs[i].X;
    if (v2 < v1)
        for (int i = 0; i < uvs.Length; i++)
            uvs[i].Y = vMin + vMax - uvs[i].Y;

    // Minecraft model UV rotation is clockwise when viewed from outside
    // the face. Apply it to the corner assignment, never to the rectangle
    // dimensions, so 16x4 strips remain crisp and correctly cropped.
    int turns = ((rotationDegrees / 90) % 4 + 4) % 4;
    if (turns > 0)
    {
        Vector2[] originalUvs = (Vector2[])uvs.Clone();
        for (int i = 0; i < uvs.Length; i++)
            uvs[i] = originalUvs[(i + turns) % 4];
    }

    if (invertHorizontalUv)
        for (int i = 0; i < uvs.Length; i++)
            uvs[i].X = uMin + uMax - uvs[i].X;

    surface.SetUV(uvs[0]); surface.AddVertex(vertices[0]);
    surface.SetUV(uvs[1]); surface.AddVertex(vertices[1]);
    surface.SetUV(uvs[2]); surface.AddVertex(vertices[2]);
    surface.SetUV(uvs[0]); surface.AddVertex(vertices[0]);
    surface.SetUV(uvs[2]); surface.AddVertex(vertices[2]);
    surface.SetUV(uvs[3]); surface.AddVertex(vertices[3]);
}

private static void GetCampfireSlotCenter(int slot, out float centerX, out float centerZ)
{
    // Four fixed X/Z points sit over the intersections of the alternating
    // log layers. Only their height changes as the pile gains or loses logs.
    centerX = (slot % 2) == 0 ? 0.1875f : 0.8125f;
    centerZ = (slot / 2) == 0 ? 0.1875f : 0.8125f;
}

private static int GetCampfireSlotTopPixels(int slot, int pileCount)
{
    bool nearXLog = (slot % 2) == 0;
    bool nearZLog = (slot / 2) == 0;
    int topPixels = 0;

    if (pileCount >= 1 && nearXLog) topPixels = 4;
    if (pileCount >= 2) topPixels = 4;
    if (pileCount >= 3 && nearZLog) topPixels = 8;
    if (pileCount >= 4) topPixels = 8;
    if (pileCount >= 5 && nearXLog) topPixels = 12;
    if (pileCount >= 6) topPixels = 12;
    if (pileCount >= 7 && nearZLog) topPixels = 16;
    if (pileCount >= 8) topPixels = 16;

    return topPixels;
}

private void AddCampfireFoodFaces(
    Dictionary<Texture2D, SurfaceTool> surfaces,
    BlockState block,
    int x,
    int y,
    int z)
{
    int pileCount = GetOakLogPileCollisionCount(block);
    if (pileCount <= 0 || block.Features == null)
        return;

    for (int slot = 0; slot < 4; slot++)
    {
        string prefix = $"campfire:slot{slot}=";
        string itemId = "";
        foreach (string feature in block.Features)
        {
            if (feature != null && feature.StartsWith(prefix, StringComparison.Ordinal))
            {
                itemId = feature.Substring(prefix.Length);
                break;
            }
        }

        if (string.IsNullOrEmpty(itemId))
            continue;

        Texture2D icon = ItemRegistry.Instance?.GetItem(itemId)?.Icon;
        // Item icons are stored in a few different folders. Resolve the
        // actual item texture here rather than silently skipping the mesh
        // when an ItemResource has no icon assigned.
        if (icon == null)
        {
            string[] iconPaths =
            {
                $"res://Assets/Textures/Items/{itemId}.png",
                $"res://Assets/Textures/Items/stick/{itemId}.png"
            };
            foreach (string iconPath in iconPaths)
            {
                if (!ResourceLoader.Exists(iconPath))
                    continue;
                icon = ResourceLoader.Load<Texture2D>(iconPath);
                if (icon != null)
                    break;
            }
        }
        if (icon == null)
            continue;

        GetCampfireSlotCenter(slot, out float offsetX, out float offsetZ);
        float centerX = x + offsetX;
        float centerZ = z + offsetZ;
        int topPixels = GetCampfireSlotTopPixels(slot, pileCount);
        if (topPixels <= 0)
            continue;

        // Use the same per-pixel extruded sprite construction as the
        // held item, then scale the complete 16x16x1 model to 4x4x0.25
        // pixels and lay its textured face upward on the logs.
        float topY = y + topPixels / 16f + (1f / 64f) + 0.001f;
        SurfaceTool surface = GetOrCreateSurface(surfaces, icon);
        AddCampfireFoodVoxelModel(surface, icon, centerX, topY, centerZ);
    }
}

private bool AddBarricadePixelPrisms(
    Dictionary<Texture2D, SurfaceTool> surfaces,
    SurfaceTool collisionSurface,
    BlockState block,
    Texture2D texture,
    int x,
    int y,
    int z)
{
    if (texture == null)
        return false;

    if (!BarricadeTextureImages.TryGetValue(texture, out Image image) ||
        image == null || image.IsEmpty())
    {
        image = texture.GetImage();
        if (image == null || image.IsEmpty())
            return false;

        image.Convert(Image.Format.Rgba8);
        BarricadeTextureImages[texture] = image;
    }

    // Barricade artwork is a 16x32 sheet. Each block cell samples one
    // 16x16 half, at the same one-texel-per-world-pixel scale as blocks.
    if (image.GetWidth() < 16 || image.GetHeight() < 32)
        return false;

    string facing = BarricadeUtils.GetFacing(block);
    bool panelRunsAlongX = facing == "north" || facing == "south";
    int sourceY = BarricadeUtils.IsUpperHalf(block) ? 0 : 16;

    const float pixel = 1f / 16f;
    const float thickness = 3f / 16f;

    float panelX = x;
    float panelZ = z;
    if (facing == "north")
        panelZ = z + 1f - thickness;
    else if (facing == "west")
        panelX = x + 1f - thickness;

    bool[,] opaque = new bool[16, 16];
    bool hasPixels = false;
    for (int py = 0; py < 16; py++)
    for (int px = 0; px < 16; px++)
    {
        opaque[px, py] = image.GetPixel(px, sourceY + py).A > 0.1f;
        hasPixels |= opaque[px, py];
    }

    if (!hasPixels)
        return false;

    SurfaceTool renderSurface = GetOrCreateSurface(surfaces, texture);

    void AddVoxelQuad(
        Vector3[] vertices,
        float uMin,
        float uMax,
        float vMin,
        float vMax,
        bool flipU = false)
    {
        AddQuadUV(renderSurface, vertices, uMin, uMax, vMin, vMax, flipU);
        if (collisionSurface != null)
            AddQuadUV(collisionSurface, vertices, uMin, uMax, vMin, vMax, flipU);
    }

    for (int py = 0; py < 16; py++)
    {
        for (int px = 0; px < 16; px++)
        {
            if (!opaque[px, py])
                continue;

            float u0 = (float)px / image.GetWidth();
            float u1 = (float)(px + 1) / image.GetWidth();
            float v0 = (float)(sourceY + py) / image.GetHeight();
            float v1 = (float)(sourceY + py + 1) / image.GetHeight();

            float y0 = y + 1f - (py + 1) * pixel;
            float y1 = y + 1f - py * pixel;

            if (panelRunsAlongX)
            {
                float x0 = panelX + px * pixel;
                float x1 = panelX + (px + 1) * pixel;

                AddVoxelQuad(
                    GetCustomShapeFaceVertices(x0, y0, panelZ,
                        pixel, pixel, thickness, FaceDirection.North),
                    u0, u1, v0, v1, facing != "north");
                AddVoxelQuad(
                    GetCustomShapeFaceVertices(x0, y0, panelZ,
                        pixel, pixel, thickness, FaceDirection.South),
                    u0, u1, v0, v1, facing != "south");

                if (px == 0 || !opaque[px - 1, py])
                    AddVoxelQuad(
                        GetCustomShapeFaceVertices(x0, y0, panelZ,
                            pixel, pixel, thickness, FaceDirection.West),
                        u0, u1, v0, v1, true);
                if (px == 15 || !opaque[px + 1, py])
                    AddVoxelQuad(
                        GetCustomShapeFaceVertices(x0, y0, panelZ,
                            pixel, pixel, thickness, FaceDirection.East),
                        u0, u1, v0, v1, true);
                if (py == 0 || !opaque[px, py - 1])
                    AddVoxelQuad(
                        GetCustomShapeFaceVertices(x0, y0, panelZ,
                            pixel, pixel, thickness, FaceDirection.Top),
                        u0, u1, v0, v1);
                if (py == 15 || !opaque[px, py + 1])
                    AddVoxelQuad(
                        GetCustomShapeFaceVertices(x0, y0, panelZ,
                            pixel, pixel, thickness, FaceDirection.Bottom),
                        u0, u1, v0, v1);
            }
            else
            {
                float z0 = panelZ + px * pixel;
                float z1 = panelZ + (px + 1) * pixel;

                AddVoxelQuad(
                    GetCustomShapeFaceVertices(panelX, y0, z0,
                        thickness, pixel, pixel, FaceDirection.East),
                    u0, u1, v0, v1, facing != "east");
                AddVoxelQuad(
                    GetCustomShapeFaceVertices(panelX, y0, z0,
                        thickness, pixel, pixel, FaceDirection.West),
                    u0, u1, v0, v1, facing != "west");

                if (px == 0 || !opaque[px - 1, py])
                    AddVoxelQuad(
                        GetCustomShapeFaceVertices(panelX, y0, z0,
                            thickness, pixel, pixel, FaceDirection.North),
                        u0, u1, v0, v1, true);
                if (px == 15 || !opaque[px + 1, py])
                    AddVoxelQuad(
                        GetCustomShapeFaceVertices(panelX, y0, z0,
                            thickness, pixel, pixel, FaceDirection.South),
                        u0, u1, v0, v1, true);
                if (py == 0 || !opaque[px, py - 1])
                    AddVoxelQuad(
                        GetCustomShapeFaceVertices(panelX, y0, z0,
                            thickness, pixel, pixel, FaceDirection.Top),
                        u0, u1, v0, v1);
                if (py == 15 || !opaque[px, py + 1])
                    AddVoxelQuad(
                        GetCustomShapeFaceVertices(panelX, y0, z0,
                            thickness, pixel, pixel, FaceDirection.Bottom),
                        u0, u1, v0, v1);
            }
        }
    }

    return true;
}

private Vector3 RotateLadderPixelPoint(Vector3 point, int x, int z, int quarterTurns)
{
    Vector2 local = new Vector2(point.X - x, point.Z - z);
    Vector2 rotated = quarterTurns switch
    {
        1 => new Vector2(1f - local.Y, local.X),
        2 => new Vector2(1f - local.X, 1f - local.Y),
        3 => new Vector2(local.Y, 1f - local.X),
        _ => local
    };
    return new Vector3(x + rotated.X, point.Y, z + rotated.Y);
}

private bool AddLadderPixelPrisms(
    Dictionary<Texture2D, SurfaceTool> surfaces,
    SurfaceTool collisionSurface,
    Texture2D texture,
    byte rotation,
    int x,
    int y,
    int z)
{
    if (texture == null)
        return false;

    if (!LadderTextureImages.TryGetValue(texture, out Image image) ||
        image == null || image.IsEmpty())
    {
        image = texture.GetImage();
        if (image == null || image.IsEmpty())
            return false;

        image.Convert(Image.Format.Rgba8);
        LadderTextureImages[texture] = image;
    }

    if (image.GetWidth() < 16 || image.GetHeight() < 16)
        return false;

    bool[,] opaque = new bool[16, 16];
    bool hasPixels = false;
    for (int py = 0; py < 16; py++)
    for (int px = 0; px < 16; px++)
    {
        opaque[px, py] = image.GetPixel(px, py).A > 0.1f;
        hasPixels |= opaque[px, py];
    }

    if (!hasPixels)
        return false;

    SurfaceTool surface = GetOrCreateSurface(surfaces, texture);
    const float pixel = 1f / 16f;
    const float depth = 1f / 16f;
    int turns = rotation % 4;

    for (int py = 0; py < 16; py++)
    for (int px = 0; px < 16; px++)
    {
        if (!opaque[px, py])
            continue;

        float x0 = x + px * pixel;
        float y0 = y + 1f - (py + 1) * pixel;
        float z0 = z + 1f - depth;

        void AddPixelFace(FaceDirection direction)
        {
            Vector3[] vertices = GetCustomShapeFaceVertices(
                x0, y0, z0, pixel, pixel, depth, direction);

            for (int vertex = 0; vertex < vertices.Length; vertex++)
                vertices[vertex] = RotateLadderPixelPoint(
                    vertices[vertex], x, z, turns);

            // Each source pixel becomes a tiny textured prism, like the
            // extruded pixel geometry used by held tools and other props.
            Vector4 pixelUv = new Vector4(px, py, px + 1, py + 1);
            AddCustomModelQuad(surface, vertices, pixelUv, 0);
            if (collisionSurface != null)
                AddCustomModelQuad(collisionSurface, vertices, pixelUv, 0);
        }

        AddPixelFace(FaceDirection.North);
        AddPixelFace(FaceDirection.South);

        if (py == 0 || !opaque[px, py - 1])
            AddPixelFace(FaceDirection.Top);
        if (py == 15 || !opaque[px, py + 1])
            AddPixelFace(FaceDirection.Bottom);
        if (px == 0 || !opaque[px - 1, py])
            AddPixelFace(FaceDirection.West);
        if (px == 15 || !opaque[px + 1, py])
            AddPixelFace(FaceDirection.East);
    }

    return true;
}

private bool IsFenceAtWorld(int worldX, int worldY, int worldZ)
{
    ChunkManager world = ChunkManager.Instance;
    if (world == null)
        return false;
    BlockState neighbor = world.GetBlockAtWorld(new Vector3I(worldX, worldY, worldZ));
    // Unloaded neighboring chunks can return a default BlockState whose
    // BlockId is null. Treat that as empty instead of looking it up.
    if (neighbor.IsAir() || string.IsNullOrWhiteSpace(neighbor.BlockId))
        return false;

    return BlockRegistry.Instance?.GetBlock(neighbor.BlockId)?.IsFence == true;
}

private void AddFenceFaces(
    Dictionary<Texture2D, SurfaceTool> surfaces,
    Texture2D texture,
    int x, int y, int z)
{
    if (texture == null)
        return;

    SurfaceTool surface = GetOrCreateSurface(surfaces, texture);
    float cx = x + 0.5f;
    float cz = z + 0.5f;
    const float postHalf = 2f / 16f;
    AddFenceCuboid(surface, texture,
        cx - postHalf, y, cz - postHalf,
        cx + postHalf, y + 1f, cz + postHalf);

    int wx = ChunkPosition.X * SIZE + x;
    int wy = ChunkPosition.Y * HEIGHT + y;
    int wz = ChunkPosition.Z * SIZE + z;
    int[,] directions =
    {
        { -1, 0 }, { 1, 0 }, { 0, -1 }, { 0, 1 },
        { -1, -1 }, { -1, 1 }, { 1, -1 }, { 1, 1 }
    };

    for (int i = 0; i < directions.GetLength(0); i++)
    {
        int dx = directions[i, 0];
        int dz = directions[i, 1];
        if (!IsFenceAtWorld(wx + dx, wy, wz + dz))
            continue;

        float length = Mathf.Sqrt(dx * dx + dz * dz);
        float dirX = dx / length;
        float dirZ = dz / length;
        // Keep the rail start tucked in by 1px, but stop its far end
        // at the block boundary so it cannot protrude into a cross texture.
        float startDistance = -1f / 16f;
        float endDistance = 0.5f * length;
        float startX = cx + dirX * startDistance;
        float startZ = cz + dirZ * startDistance;
        float endX = cx + dirX * endDistance;
        float endZ = cz + dirZ * endDistance;

        // Both visible rails sit higher on the post, with the upper rail
        // finishing just below the one-block visible post top.
        AddFenceOrientedRail(surface, texture, startX, startZ, endX, endZ,
            y + 6f / 16f, y + 8f / 16f, 2f / 16f);
        AddFenceOrientedRail(surface, texture, startX, startZ, endX, endZ,
            y + 13f / 16f, y + 15f / 16f, 2f / 16f);
    }
}

private void AddFenceCollisionFaces(
    SurfaceTool collision,
    Texture2D texture,
    int x, int y, int z)
{
    if (texture == null)
        return;

    float cx = x + 0.5f;
    float cz = z + 0.5f;
    const float postHalf = 2f / 16f;

    // The visible post stops at one block; its invisible collision post
    // reaches 1.5 blocks, matching the intended fence obstruction height.
    AddFenceCuboid(collision, texture,
        cx - postHalf, y, cz - postHalf,
        cx + postHalf, y + 1.5f, cz + postHalf);

    int wx = ChunkPosition.X * SIZE + x;
    int wy = ChunkPosition.Y * HEIGHT + y;
    int wz = ChunkPosition.Z * SIZE + z;
    int[,] directions =
    {
        { -1, 0 }, { 1, 0 }, { 0, -1 }, { 0, 1 },
        { -1, -1 }, { -1, 1 }, { 1, -1 }, { 1, 1 }
    };

    for (int i = 0; i < directions.GetLength(0); i++)
    {
        int dx = directions[i, 0];
        int dz = directions[i, 1];
        if (!IsFenceAtWorld(wx + dx, wy, wz + dz))
            continue;

        float length = Mathf.Sqrt(dx * dx + dz * dz);
        float dirX = dx / length;
        float dirZ = dz / length;
        // Match the visible rail: 1px inset at the start, no far-end overhang.
        float startDistance = -1f / 16f;
        float endDistance = 0.5f * length;
        float startX = cx + dirX * startDistance;
        float startZ = cz + dirZ * startDistance;
        float endX = cx + dirX * endDistance;
        float endZ = cz + dirZ * endDistance;

        AddFenceOrientedRail(collision, texture, startX, startZ, endX, endZ,
            y + 6f / 16f, y + 8f / 16f, 2f / 16f);
        AddFenceOrientedRail(collision, texture, startX, startZ, endX, endZ,
            y + 13f / 16f, y + 15f / 16f, 2f / 16f);
        // Invisible upper rail reaches the 1.5-block collision height.
        AddFenceOrientedRail(collision, texture, startX, startZ, endX, endZ,
            y + 24f / 16f, y + 26f / 16f, 2f / 16f);
    }
}

private void AddFenceCuboid(
    SurfaceTool surface,
    Texture2D texture,
    float x0, float y0, float z0,
    float x1, float y1, float z1)
{
    float width = x1 - x0;
    float height = y1 - y0;
    float depth = z1 - z0;
    foreach (FaceDirection face in Enum.GetValues<FaceDirection>())
    {
        Vector3[] vertices = GetCustomShapeFaceVertices(
            x0, y0, z0, width, height, depth, face);
        Vector4 uv = face switch
        {
            FaceDirection.Top or FaceDirection.Bottom =>
                new Vector4(0f, 0f, width * 16f, depth * 16f),
            FaceDirection.East or FaceDirection.West =>
                new Vector4(0f, 0f, depth * 16f, height * 16f),
            _ => new Vector4(0f, 0f, width * 16f, height * 16f)
        };
        AddFenceDoubleSidedQuad(surface, vertices, uv);
    }
}

private void AddFenceDoubleSidedQuad(SurfaceTool surface, Vector3[] vertices, Vector4 uv)
{
    AddCustomModelQuad(surface, vertices, uv, 0);
    AddCustomModelQuad(surface,
        new[] { vertices[3], vertices[2], vertices[1], vertices[0] },
        uv, 0);
}

private void AddFenceOrientedRail(
    SurfaceTool surface,
    Texture2D texture,
    float startX, float startZ,
    float endX, float endZ,
    float bottomY, float topY,
    float width)
{
    float dx = endX - startX;
    float dz = endZ - startZ;
    float length = Mathf.Sqrt(dx * dx + dz * dz);
    if (length < 0.001f)
        return;

    float perpendicularX = -dz / length * width * 0.5f;
    float perpendicularZ = dx / length * width * 0.5f;
    Vector3 aTop = new(startX + perpendicularX, topY, startZ + perpendicularZ);
    Vector3 bTop = new(endX + perpendicularX, topY, endZ + perpendicularZ);
    Vector3 cTop = new(endX - perpendicularX, topY, endZ - perpendicularZ);
    Vector3 dTop = new(startX - perpendicularX, topY, startZ - perpendicularZ);
    Vector3 aBottom = new(aTop.X, bottomY, aTop.Z);
    Vector3 bBottom = new(bTop.X, bottomY, bTop.Z);
    Vector3 cBottom = new(cTop.X, bottomY, cTop.Z);
    Vector3 dBottom = new(dTop.X, bottomY, dTop.Z);

    float lengthPixels = length * 16f;
    float widthPixels = width * 16f;
    float heightPixels = (topY - bottomY) * 16f;
    AddFenceDoubleSidedQuad(surface, new[] { aTop, bTop, cTop, dTop },
        new Vector4(0f, 0f, lengthPixels, widthPixels));
    AddFenceDoubleSidedQuad(surface, new[] { dBottom, cBottom, bBottom, aBottom },
        new Vector4(0f, 0f, lengthPixels, widthPixels));
    AddFenceDoubleSidedQuad(surface, new[] { aTop, dTop, dBottom, aBottom },
        new Vector4(0f, 0f, widthPixels, heightPixels));
    AddFenceDoubleSidedQuad(surface, new[] { bTop, cTop, cBottom, bBottom },
        new Vector4(0f, 0f, widthPixels, heightPixels));
    AddFenceDoubleSidedQuad(surface, new[] { aTop, bTop, bBottom, aBottom },
        new Vector4(0f, 0f, lengthPixels, heightPixels));
    AddFenceDoubleSidedQuad(surface, new[] { dTop, cTop, cBottom, dBottom },
        new Vector4(0f, 0f, lengthPixels, heightPixels));
}

private void AddCustomShapeFaces(
    Dictionary<Texture2D, SurfaceTool> surfaces,
    BlockState block,
    BlockResource resource,
    int x,
    int y,
    int z)
{
    if (!string.IsNullOrWhiteSpace(resource.CustomModelPath))
    {
        AddCustomModelFaces(surfaces, block, resource, x, y, z);
        return;
    }

    Vector3 size = resource.CustomShapeSize;
    int logAxis = resource.IsAxisOrientedLog ? block.Rotation % 3 : 0;

    float width = Mathf.Clamp(size.X, 0.001f, 1.0f);
    float height = Mathf.Clamp(size.Y, 0.001f, 1.0f);
    float depth = Mathf.Clamp(size.Z, 0.001f, 1.0f);

    // Door and barricade rotation stores the facing axis:
    // even = north/south (panel spans X), odd = east/west (panel spans Z).
    bool isBarricade = block.BlockId == "barricade";
    bool isPanelShape = block.BlockId == "oak_door" || isBarricade;
    if (isPanelShape && (block.Rotation & 1) != 0)
    {
        float swap = width;
        width = depth;
        depth = swap;
    }

    if (resource.IsAxisOrientedLog && logAxis == 1)
    {
        width = size.Y;
        height = size.X;
    }
    else if (resource.IsAxisOrientedLog && logAxis == 2)
    {
        height = size.Z;
        depth = size.Y;
    }

    float shapeX = x + (1.0f - width) * 0.5f;
    float shapeY = y + (resource.IsAxisOrientedLog ? (1.0f - height) * 0.5f : 0f);
    float shapeZ = z + (1.0f - depth) * 0.5f;

    // Minecraft-style door state: facing, hinge, and open. The panel
    // keeps its original 16-pixel length and 3-pixel thickness. Instead of
    // rotating vertices beyond the cell, the open state selects the matching
    // perpendicular 3/16 x 16-pixel shape inside this same block.
    bool doorOpen = false;
    bool doorHingeLeft = true;
    string doorFacing = "north";

    if (block.BlockId == "oak_door")
    {
        doorOpen = block.HasFeature("door:open");
        doorHingeLeft = !block.HasFeature("door:hinge:right");

        if (block.HasFeature("door:facing:east")) doorFacing = "east";
        else if (block.HasFeature("door:facing:south")) doorFacing = "south";
        else if (block.HasFeature("door:facing:west")) doorFacing = "west";
    }
    else if (isBarricade)
    {
        doorFacing = BarricadeUtils.GetFacing(block);
    }

    if (isPanelShape)
    {
        const float thickness = 3f / 16f;

        if (!doorOpen)
        {
            // Original closed placement and full 16-pixel panel length.
            if (doorFacing == "north")
            {
                shapeX = x;
                shapeZ = z + 1f - thickness;
            }
            else if (doorFacing == "south")
            {
                shapeX = x;
                shapeZ = z;
            }
            else if (doorFacing == "east")
            {
                shapeX = x;
                shapeZ = z;
            }
            else // west
            {
                shapeX = x + 1f - thickness;
                shapeZ = z;
            }
        }
        else
        {
            // Minecraft-style open shape: rotate the panel onto the
            // perpendicular block edge, but keep its complete footprint
            // inside this cell. The hinge chooses which side it occupies.
            if (doorFacing == "north")
            {
                width = thickness;
                depth = 1f;
                shapeX = doorHingeLeft ? x : x + 1f - thickness;
                shapeZ = z;
            }
            else if (doorFacing == "south")
            {
                width = thickness;
                depth = 1f;
                shapeX = doorHingeLeft ? x + 1f - thickness : x;
                shapeZ = z;
            }
            else if (doorFacing == "east")
            {
                width = 1f;
                depth = thickness;
                shapeX = x;
                shapeZ = doorHingeLeft ? z : z + 1f - thickness;
            }
            else // west
            {
                width = 1f;
                depth = thickness;
                shapeX = x;
                shapeZ = doorHingeLeft ? z + 1f - thickness : z;
            }
        }
    }

    Texture2D topTexture = resource.TextureTop;
    Texture2D bottomTexture = resource.TextureBottom;
    Texture2D sideTexture = resource.TextureSide;

    if (isBarricade)
    {
        Texture2D stageTexture = BlockRegistry.Instance?.GetBarricadeTexture(
            BarricadeUtils.GetTextureVariant(block));
        if (stageTexture != null)
        {
            topTexture = stageTexture;
            bottomTexture = stageTexture;
            sideTexture = stageTexture;
        }
    }

    // ============================================================
    // TEXTURE CROPPING
    //
    // The model width/depth determines how much of the 16x16
    // texture is visible.
    //
    // 2/16 = center 2 pixels
    // 4/16 = center 4 pixels
    // 8/16 = center 8 pixels
    // 16/16 = full texture
    // ============================================================

    float cropU =
        (1.0f - width) * 0.5f;

    float cropV =
        (1.0f - depth) * 0.5f;

    float uMin =
        cropU;

    float uMax =
        1.0f - cropU;

    float vMin =
        cropV;

    float vMax =
        1.0f - cropV;

    float sideUMin =
        resource.CustomShapeUseFullSideTexture ? 0.0f : uMin;
    float sideUMax =
        resource.CustomShapeUseFullSideTexture ? 1.0f : uMax;

    // Crop the side texture vertically to match the actual model height.
    // A 12/16-high torch shows 12 real texture rows instead of squeezing
    // all 16 rows into a shorter model. Full-height shapes remain unchanged.
    // For short posts such as the torch, use the first "height"
    // fraction of the source texture. A 12/16 model therefore maps
    // exactly 12 source rows (rather than a centred strip).
    float sideVMin = 0.0f;
    float sideVMax = height;

    Vector4 topUV = resource.CustomShapeUseExplicitUVs
        ? resource.CustomShapeTopUV
        : new Vector4(uMin, vMin, uMax, vMax);
    Vector4 bottomUV = resource.CustomShapeUseExplicitUVs
        ? resource.CustomShapeBottomUV
        : new Vector4(uMin, vMin, uMax, vMax);

    // Door and barricade edges use only their three-pixel thickness strip.
    // Their 16x32 artwork is split across the two vertically stacked cells.
    if (isPanelShape)
    {
        bool upperHalf = isBarricade
            ? BarricadeUtils.IsUpperHalf(block)
            : block.HasFeature("door:upper");

        sideUMin = 0.0f;
        sideUMax = 3.0f / 16.0f;
        sideVMin = upperHalf ? 0.0f : 0.5f;
        sideVMax = upperHalf ? 0.5f : 1.0f;
        topUV = new Vector4(0f, 0f, 1f, 3f / 32f);
        bottomUV = new Vector4(0f, 29f / 32f, 1f, 1f);
    }

    if (resource.CustomShapeUseExplicitUVs)
    {
        sideUMin = resource.CustomShapeSideUV.X;
        sideUMax = resource.CustomShapeSideUV.Z;
        sideVMin = resource.CustomShapeSideUV.Y;
        sideVMax = resource.CustomShapeSideUV.W;
    }


    bool topIsEnd = !resource.IsAxisOrientedLog || logAxis == 0;
    bool bottomIsEnd = topIsEnd;
    bool northIsEnd = resource.IsAxisOrientedLog && logAxis == 2;
    bool southIsEnd = northIsEnd;
    bool eastIsEnd = resource.IsAxisOrientedLog && logAxis == 1;
    bool westIsEnd = eastIsEnd;
    const float endMin = 0.25f;
    const float endMax = 0.75f;

    void AddCustomFace(FaceDirection face, bool isEnd, bool positiveEnd)
    {
        Texture2D texture = isEnd
            ? (positiveEnd ? topTexture : bottomTexture)
            : sideTexture;
        if (texture == null)
            return;

        Vector3[] vertices = GetCustomShapeFaceVertices(
            shapeX, shapeY, shapeZ, width, height, depth, face);

        if (isEnd)
        {
            if (resource.IsAxisOrientedLog)
            {
                AddQuadUV(GetOrCreateSurface(surfaces, texture), vertices,
                    endMin, endMax, endMin, endMax);
            }
            else
            {
                Vector4 uv = positiveEnd ? topUV : bottomUV;
                // East/west doors have their 3px thickness along X and
                // their 16px length along Z. Rotate the end-face UV region
                // so the 16x3 texture strip follows the long axis instead
                // of being squeezed into the narrow edge.
                bool rotatePanelEndUv = isPanelShape &&
                    (doorFacing == "east" || doorFacing == "west");
                AddQuadUV(GetOrCreateSurface(surfaces, texture), vertices,
                    uv.X, uv.Z, uv.Y, uv.W,
                    rotateUV90: rotatePanelEndUv);
            }
        }
        else if (isPanelShape)
        {
            // The broad front/back faces use the complete panel texture.
            // Only the narrow 3-pixel thickness faces use the edge strip.
            bool broadFace =
                (depth < width &&
                    (face == FaceDirection.North || face == FaceDirection.South)) ||
                (width < depth &&
                    (face == FaceDirection.East || face == FaceDirection.West));

            if (broadFace && isBarricade)
            {
                bool frontFace = doorFacing switch
                {
                    "north" => face == FaceDirection.North,
                    "south" => face == FaceDirection.South,
                    "east" => face == FaceDirection.East,
                    "west" => face == FaceDirection.West,
                    _ => true
                };

                AddQuadUV(GetOrCreateSurface(surfaces, texture), vertices,
                    0f, 1f, sideVMin, sideVMax, !frontFace);
            }
            else if (broadFace)
            {
                // Keep the door artwork upright on both sides. The back is
                // mirrored horizontally so the hinge edge stays on the same
                // physical side when viewed from either face.
                bool hingeRight = block.HasFeature("door:hinge:right");
                bool backFace;

                if (doorOpen)
                {
                    // Once open, the broad faces rotate onto the side
                    // edges. The face on the hinge/open-block side needs
                    // the opposite horizontal artwork orientation.
                    backFace = doorFacing switch
                    {
                        "north" => face == (hingeRight ? FaceDirection.East : FaceDirection.West),
                        "south" => face == (hingeRight ? FaceDirection.West : FaceDirection.East),
                        "east"  => face == (hingeRight ? FaceDirection.South : FaceDirection.North),
                        "west"  => face == (hingeRight ? FaceDirection.North : FaceDirection.South),
                        _ => false
                    };
                }
                else
                {
                    backFace = doorFacing switch
                    {
                        "north" => face == FaceDirection.South,
                        "south" => face == FaceDirection.North,
                        "east"  => face == FaceDirection.West,
                        "west"  => face == FaceDirection.East,
                        _ => false
                    };
                }

                bool flipDoorTexture = backFace ^ hingeRight;

                // The open panel's broad faces are viewed along a
                // perpendicular axis compared with the closed panel.
                // Reverse the horizontal UV choice for both open faces;
                // keep the closed-door mapping unchanged.
                if (doorOpen)
                    flipDoorTexture = !flipDoorTexture;

                AddQuadUV(GetOrCreateSurface(surfaces, texture), vertices,
                    0f, 1f, sideVMin, sideVMax,
                    flipDoorTexture);
            }
            else
            {
                AddQuadUV(GetOrCreateSurface(surfaces, texture), vertices,
                    sideUMin, sideUMax, sideVMin, sideVMax, true);
            }
        }
        else
        {
            // Match full-block logs: rotate bark grain 90 degrees on either
            // horizontal axis so it follows the length of logs and bamboo.
            bool rotateLogBarkUv = resource.IsAxisOrientedLog && logAxis != 0;
            AddQuadUV(GetOrCreateSurface(surfaces, texture), vertices,
                sideUMin, sideUMax, sideVMin, sideVMax,
                flipU: true, rotateUV90: rotateLogBarkUv);
        }
    }

    AddCustomFace(FaceDirection.Top, topIsEnd, true);
    AddCustomFace(FaceDirection.Bottom, bottomIsEnd, false);
    AddCustomFace(FaceDirection.North, northIsEnd, false);
    AddCustomFace(FaceDirection.South, southIsEnd, true);
    AddCustomFace(FaceDirection.East, eastIsEnd, true);
    AddCustomFace(FaceDirection.West, westIsEnd, false);
}
private void AddQuadCropped(
    SurfaceTool surface,
    Vector3[] verts,
    float uvMin,
    float uvMax)
{
    Vector2[] uvs =
    {
        new Vector2(uvMin, uvMax),
        new Vector2(uvMax, uvMax),
        new Vector2(uvMax, uvMin),
        new Vector2(uvMin, uvMin)
    };

    surface.SetUV(uvs[0]);
    surface.AddVertex(verts[0]);

    surface.SetUV(uvs[1]);
    surface.AddVertex(verts[1]);

    surface.SetUV(uvs[2]);
    surface.AddVertex(verts[2]);

    surface.SetUV(uvs[0]);
    surface.AddVertex(verts[0]);

    surface.SetUV(uvs[2]);
    surface.AddVertex(verts[2]);

    surface.SetUV(uvs[3]);
    surface.AddVertex(verts[3]);
}
    private Vector3[] GetCustomShapeFaceVertices(
        float x,
        float y,
        float z,
        float width,
        float height,
        float depth,
        FaceDirection dir)
    {
        float x2 = x + width;
        float y2 = y + height;
        float z2 = z + depth;

        return dir switch
        {
            FaceDirection.Top =>
                new Vector3[]
                {
                    new Vector3(x, y2, z),
                    new Vector3(x2, y2, z),
                    new Vector3(x2, y2, z2),
                    new Vector3(x, y2, z2)
                },

            FaceDirection.Bottom =>
                new Vector3[]
                {
                    new Vector3(x, y, z2),
                    new Vector3(x2, y, z2),
                    new Vector3(x2, y, z),
                    new Vector3(x, y, z)
                },

            FaceDirection.North =>
                new Vector3[]
                {
                    new Vector3(x, y, z),
                    new Vector3(x2, y, z),
                    new Vector3(x2, y2, z),
                    new Vector3(x, y2, z)
                },

            FaceDirection.South =>
                new Vector3[]
                {
                    new Vector3(x2, y, z2),
                    new Vector3(x, y, z2),
                    new Vector3(x, y2, z2),
                    new Vector3(x2, y2, z2)
                },

            FaceDirection.East =>
                new Vector3[]
                {
                    new Vector3(x2, y, z),
                    new Vector3(x2, y, z2),
                    new Vector3(x2, y2, z2),
                    new Vector3(x2, y2, z)
                },

            FaceDirection.West =>
                new Vector3[]
                {
                    new Vector3(x, y, z2),
                    new Vector3(x, y, z),
                    new Vector3(x, y2, z),
                    new Vector3(x, y2, z2)
                },

            _ => new Vector3[4]
        };
    }

    private void AddCrossFaces(
        Dictionary<Texture2D, SurfaceTool> surfaces,
        BlockResource resource,
        int x,
        int y,
        int z,
        Vector3 rotationEuler = default,
        bool addHalfSlabPlane = false)
    {
        Texture2D tex = resource.TextureSide ?? resource.TextureTop;
        AddCrossTextureFaces(surfaces, tex, x, y, z, resource.CrossHeight, rotationEuler, addHalfSlabPlane);
    }

    // Each web gets a stable 3D orientation from its world position.
    // The three independent Euler angles let the crossed web planes tilt
    // forward/back, side-to-side, and turn around the vertical axis.
    private Vector3 GetStableWebRotation(int x, int y, int z)
    {
        int worldX = ChunkPosition.X * SIZE + x;
        int worldY = ChunkPosition.Y * HEIGHT + y;
        int worldZ = ChunkPosition.Z * SIZE + z;
        uint hash = 2166136261u;
        unchecked
        {
            hash = (hash ^ (uint)worldX) * 16777619u;
            hash = (hash ^ (uint)worldY) * 16777619u;
            hash = (hash ^ (uint)worldZ) * 16777619u;
            hash = (hash ^ 0x574542u) * 16777619u;
        }

        uint xHash = hash * 2246822519u + 3266489917u;
        uint yHash = hash * 3266489917u + 668265263u;
        uint zHash = hash * 668265263u + 2246822519u;
        const float fullTurn = Mathf.Pi * 2f;
        return new Vector3(
            (xHash / (float)uint.MaxValue) * fullTurn,
            (yHash / (float)uint.MaxValue) * fullTurn,
            (zHash / (float)uint.MaxValue) * fullTurn);
    }

    private void AddCrossTextureFaces(
        Dictionary<Texture2D, SurfaceTool> surfaces,
        Texture2D tex,
        int x,
        int y,
        int z,
        float plantHeight,
        Vector3 rotationEuler = default,
        bool addHalfSlabPlane = false)
    {
        if (tex == null)
            return;

        if (!surfaces.TryGetValue(tex, out SurfaceTool st))
        {
            st = new SurfaceTool();
            st.Begin(Mesh.PrimitiveType.Triangles);
            surfaces[tex] = st;
        }

        float topY = y + Mathf.Max(1f, plantHeight);
        float centerX = x + 0.5f;
        float centerZ = z + 0.5f;
        Basis rotation = Basis.FromEuler(rotationEuler);

        Vector3 RotatePoint(float px, float py, float pz)
        {
            Vector3 center = new(centerX, y + 0.5f, centerZ);
            Vector3 point = new(px, py, pz);
            return center + rotation * (point - center);
        }

        void AddDoubleSidedQuad(Vector3 a, Vector3 b, Vector3 c, Vector3 d)
        {
            st.SetUV(new Vector2(0, 0)); st.AddVertex(a);
            st.SetUV(new Vector2(1, 0)); st.AddVertex(b);
            st.SetUV(new Vector2(1, 1)); st.AddVertex(c);
            st.SetUV(new Vector2(0, 0)); st.AddVertex(a);
            st.SetUV(new Vector2(1, 1)); st.AddVertex(c);
            st.SetUV(new Vector2(0, 1)); st.AddVertex(d);

            st.SetUV(new Vector2(0, 0)); st.AddVertex(b);
            st.SetUV(new Vector2(1, 0)); st.AddVertex(a);
            st.SetUV(new Vector2(1, 1)); st.AddVertex(d);
            st.SetUV(new Vector2(0, 0)); st.AddVertex(b);
            st.SetUV(new Vector2(1, 1)); st.AddVertex(d);
            st.SetUV(new Vector2(0, 1)); st.AddVertex(c);
        }

        AddDoubleSidedQuad(
            RotatePoint(x, topY, z),
            RotatePoint(x + 1, topY, z + 1),
            RotatePoint(x + 1, y, z + 1),
            RotatePoint(x, y, z));

        AddDoubleSidedQuad(
            RotatePoint(x + 1, topY, z),
            RotatePoint(x, topY, z + 1),
            RotatePoint(x, y, z + 1),
            RotatePoint(x + 1, y, z));

        if (addHalfSlabPlane)
        {
            // A third horizontal web sheet sits at the top face of a half slab
            // (8px above the block bottom). It shares the exact same 3D rotation
            // as the two crossed vertical sheets.
            float halfSlabTop = y + 0.5f;
            AddDoubleSidedQuad(
                RotatePoint(x, halfSlabTop, z),
                RotatePoint(x + 1, halfSlabTop, z),
                RotatePoint(x + 1, halfSlabTop, z + 1),
                RotatePoint(x, halfSlabTop, z + 1));
        }
    }

    // Fire combines four vertical perimeter planes with the familiar crossed
    // plant planes. The animated shader preserves every PNG alpha pixel.
    private void AddFireFaces(
        Dictionary<Texture2D, SurfaceTool> surfaces,
        Texture2D texture,
        int x,
        int y,
        int z,
        float fireHeight)
    {
        if (texture == null)
            return;

        float topY = y + Mathf.Max(1f, fireHeight);
        SurfaceTool surface = GetOrCreateSurface(surfaces, texture);

        AddFireQuad(surface,
            new Vector3(x, topY, z), new Vector3(x + 1, topY, z),
            new Vector3(x + 1, y, z), new Vector3(x, y, z));
        AddFireQuad(surface,
            new Vector3(x + 1, topY, z + 1), new Vector3(x, topY, z + 1),
            new Vector3(x, y, z + 1), new Vector3(x + 1, y, z + 1));
        AddFireQuad(surface,
            new Vector3(x, topY, z + 1), new Vector3(x, topY, z),
            new Vector3(x, y, z), new Vector3(x, y, z + 1));
        AddFireQuad(surface,
            new Vector3(x + 1, topY, z), new Vector3(x + 1, topY, z + 1),
            new Vector3(x + 1, y, z + 1), new Vector3(x + 1, y, z));

        // Add the two diagonal planes on the same animated texture surface.
        AddCrossTextureFaces(surfaces, texture, x, y, z, fireHeight);
    }

    private static void AddFireQuad(
        SurfaceTool surface,
        Vector3 topLeft,
        Vector3 topRight,
        Vector3 bottomRight,
        Vector3 bottomLeft)
    {
        surface.SetUV(new Vector2(0, 0)); surface.AddVertex(topLeft);
        surface.SetUV(new Vector2(1, 0)); surface.AddVertex(topRight);
        surface.SetUV(new Vector2(1, 1)); surface.AddVertex(bottomRight);

        surface.SetUV(new Vector2(0, 0)); surface.AddVertex(topLeft);
        surface.SetUV(new Vector2(1, 1)); surface.AddVertex(bottomRight);
        surface.SetUV(new Vector2(0, 1)); surface.AddVertex(bottomLeft);
    }

    private void AddCampfireCrossFlames(
        Dictionary<Texture2D, SurfaceTool> surfaces,
        Texture2D texture,
        int x,
        int y,
        int z)
    {
        if (texture == null)
            return;

        // Keep the complete 16-pixel animation frame on each crossed
        // plane. The old 6-pixel-wide geometry compressed the full texture
        // horizontally; these are now full 16x16 planes with 1:1 proportions.
        SurfaceTool surface = GetOrCreateSurface(surfaces, texture);
        float baseY = y;
        float topY = y + 1f;

        AddFireQuad(surface,
            new Vector3(x, topY, z), new Vector3(x + 1f, topY, z + 1f),
            new Vector3(x + 1f, baseY, z + 1f), new Vector3(x, baseY, z));
        AddFireQuad(surface,
            new Vector3(x + 1f, topY, z), new Vector3(x, topY, z + 1f),
            new Vector3(x, baseY, z + 1f), new Vector3(x + 1f, baseY, z));
    }

    private static void AddCampfireFoodVoxelModel(
        SurfaceTool surface,
        Texture2D texture,
        float centerX,
        float topY,
        float centerZ)
    {
        Image image = texture.GetImage();
        if (image == null || image.IsEmpty())
            return;
        image.Convert(Image.Format.Rgba8);

        // Item icons often contain transparent padding around the actual
        // artwork. Fit the opaque artwork itself to a four-world-pixel
        // maximum dimension so it does not look undersized on the campfire.
        int minX = image.GetWidth();
        int minY = image.GetHeight();
        int maxX = -1;
        int maxY = -1;
        for (int py = 0; py < image.GetHeight(); py++)
        {
            for (int px = 0; px < image.GetWidth(); px++)
            {
                if (image.GetPixel(px, py).A < 0.5f)
                    continue;
                minX = Mathf.Min(minX, px);
                minY = Mathf.Min(minY, py);
                maxX = Mathf.Max(maxX, px);
                maxY = Mathf.Max(maxY, py);
            }
        }

        if (maxX < minX || maxY < minY)
            return;

        const float maxModelDimension = 4f / 16f;
        const float depth = 0.25f / 16f;
        int artWidth = maxX - minX + 1;
        int artHeight = maxY - minY + 1;
        float worldPixelSize = maxModelDimension / Mathf.Max(artWidth, artHeight);
        float width = artWidth * worldPixelSize;
        float height = artHeight * worldPixelSize;
        float pixelSizeX = worldPixelSize;
        float pixelSizeZ = worldPixelSize;
        float left = centerX - width * 0.5f;
        float right = left + width;
        float near = centerZ - height * 0.5f;
        float far = near + height;
        float bottom = topY - depth;

        float uMin = (float)minX / image.GetWidth();
        float uMax = (float)(maxX + 1) / image.GetWidth();
        float vMin = (float)minY / image.GetHeight();
        float vMax = (float)(maxY + 1) / image.GetHeight();

        // The cropped opaque bounds now occupy exactly four pixels along
        // their longest dimension, while retaining the icon's aspect ratio.
        surface.SetUV(new Vector2(uMin, vMin)); surface.AddVertex(new Vector3(left, topY, near));
        surface.SetUV(new Vector2(uMax, vMin)); surface.AddVertex(new Vector3(right, topY, near));
        surface.SetUV(new Vector2(uMax, vMax)); surface.AddVertex(new Vector3(right, topY, far));
        surface.SetUV(new Vector2(uMin, vMin)); surface.AddVertex(new Vector3(left, topY, near));
        surface.SetUV(new Vector2(uMax, vMax)); surface.AddVertex(new Vector3(right, topY, far));
        surface.SetUV(new Vector2(uMin, vMax)); surface.AddVertex(new Vector3(left, topY, far));

        surface.SetUV(new Vector2(uMin, vMin)); surface.AddVertex(new Vector3(left, bottom, near));
        surface.SetUV(new Vector2(uMax, vMin)); surface.AddVertex(new Vector3(right, bottom, near));
        surface.SetUV(new Vector2(uMax, vMax)); surface.AddVertex(new Vector3(right, bottom, far));
        surface.SetUV(new Vector2(uMin, vMin)); surface.AddVertex(new Vector3(left, bottom, near));
        surface.SetUV(new Vector2(uMax, vMax)); surface.AddVertex(new Vector3(right, bottom, far));
        surface.SetUV(new Vector2(uMin, vMax)); surface.AddVertex(new Vector3(left, bottom, far));

        // Extrude only the opaque silhouette edges. Side UVs sample each
        // source pixel, preserving the icon's pixel-art edges.
        for (int py = minY; py <= maxY; py++)
        {
            for (int px = minX; px <= maxX; px++)
            {
                if (image.GetPixel(px, py).A < 0.5f)
                    continue;

                float x0 = left + (px - minX) * pixelSizeX;
                float x1 = x0 + pixelSizeX;
                float z0 = near + (py - minY) * pixelSizeZ;
                float z1 = z0 + pixelSizeZ;
                Vector2 uv = new Vector2(
                    (px + 0.5f) / image.GetWidth(),
                    (py + 0.5f) / image.GetHeight());

                if (px == minX || image.GetPixel(px - 1, py).A < 0.5f)
                    AddCampfirePixelQuad(surface,
                        new Vector3(x0, topY, z0), new Vector3(x0, topY, z1),
                        new Vector3(x0, bottom, z1), new Vector3(x0, bottom, z0), uv);
                if (px == maxX || image.GetPixel(px + 1, py).A < 0.5f)
                    AddCampfirePixelQuad(surface,
                        new Vector3(x1, topY, z1), new Vector3(x1, topY, z0),
                        new Vector3(x1, bottom, z0), new Vector3(x1, bottom, z1), uv);
                if (py == minY || image.GetPixel(px, py - 1).A < 0.5f)
                    AddCampfirePixelQuad(surface,
                        new Vector3(x1, topY, z0), new Vector3(x0, topY, z0),
                        new Vector3(x0, bottom, z0), new Vector3(x1, bottom, z0), uv);
                if (py == maxY || image.GetPixel(px, py + 1).A < 0.5f)
                    AddCampfirePixelQuad(surface,
                        new Vector3(x0, topY, z1), new Vector3(x1, topY, z1),
                        new Vector3(x1, bottom, z1), new Vector3(x0, bottom, z1), uv);
            }
        }
    }

    private static void AddCampfirePixelQuad(
        SurfaceTool surface,
        Vector3 a, Vector3 b, Vector3 c, Vector3 d,
        Vector2 uv)
    {
        surface.SetUV(uv); surface.AddVertex(a);
        surface.SetUV(uv); surface.AddVertex(b);
        surface.SetUV(uv); surface.AddVertex(c);
        surface.SetUV(uv); surface.AddVertex(a);
        surface.SetUV(uv); surface.AddVertex(c);
        surface.SetUV(uv); surface.AddVertex(d);
    }

    private void AddCrossTextureFaces(
        Dictionary<Texture2D, SurfaceTool> surfaces,
        Texture2D tex,
        int x,
        int y,
        int z,
        float plantHeight)
    {
        float topY = y + Mathf.Max(1f, plantHeight);

        if (tex == null)
            return;

        if (!surfaces.TryGetValue(
                tex,
                out SurfaceTool st))
        {
            st = new SurfaceTool();

            st.Begin(
                Mesh.PrimitiveType.Triangles
            );

            surfaces[tex] = st;
        }

        // Diagonal 1
        st.SetUV(new Vector2(0, 0));
        st.AddVertex(
            new Vector3(x, topY, z)
        );

        st.SetUV(new Vector2(1, 0));
        st.AddVertex(
            new Vector3(
                x + 1,
                topY,
                z + 1
            )
        );

        st.SetUV(new Vector2(1, 1));
        st.AddVertex(
            new Vector3(
                x + 1,
                y,
                z + 1
            )
        );

        st.SetUV(new Vector2(0, 0));
        st.AddVertex(
            new Vector3(x, topY, z)
        );

        st.SetUV(new Vector2(1, 1));
        st.AddVertex(
            new Vector3(
                x + 1,
                y,
                z + 1
            )
        );

        st.SetUV(new Vector2(0, 1));
        st.AddVertex(
            new Vector3(x, y, z)
        );

        // Back side of diagonal 1
        st.SetUV(new Vector2(0, 0));
        st.AddVertex(
            new Vector3(
                x + 1,
                topY,
                z + 1
            )
        );

        st.SetUV(new Vector2(1, 0));
        st.AddVertex(
            new Vector3(x, topY, z)
        );

        st.SetUV(new Vector2(1, 1));
        st.AddVertex(
            new Vector3(x, y, z)
        );

        st.SetUV(new Vector2(0, 0));
        st.AddVertex(
            new Vector3(
                x + 1,
                topY,
                z + 1
            )
        );

        st.SetUV(new Vector2(1, 1));
        st.AddVertex(
            new Vector3(x, y, z)
        );

        st.SetUV(new Vector2(0, 1));
        st.AddVertex(
            new Vector3(
                x + 1,
                y,
                z + 1
            )
        );

        // Diagonal 2
        st.SetUV(new Vector2(0, 0));
        st.AddVertex(
            new Vector3(
                x + 1,
                topY,
                z
            )
        );

        st.SetUV(new Vector2(1, 0));
        st.AddVertex(
            new Vector3(
                x,
                topY,
                z + 1
            )
        );

        st.SetUV(new Vector2(1, 1));
        st.AddVertex(
            new Vector3(
                x,
                y,
                z + 1
            )
        );

        st.SetUV(new Vector2(0, 0));
        st.AddVertex(
            new Vector3(
                x + 1,
                topY,
                z
            )
        );

        st.SetUV(new Vector2(1, 1));
        st.AddVertex(
            new Vector3(
                x,
                y,
                z + 1
            )
        );

        st.SetUV(new Vector2(0, 1));
        st.AddVertex(
            new Vector3(
                x + 1,
                y,
                z
            )
        );

        // Back side of diagonal 2
        st.SetUV(new Vector2(0, 0));
        st.AddVertex(
            new Vector3(
                x,
                topY,
                z + 1
            )
        );

        st.SetUV(new Vector2(1, 0));
        st.AddVertex(
            new Vector3(
                x + 1,
                topY,
                z
            )
        );

        st.SetUV(new Vector2(1, 1));
        st.AddVertex(
            new Vector3(
                x + 1,
                y,
                z
            )
        );

        st.SetUV(new Vector2(0, 0));
        st.AddVertex(
            new Vector3(
                x,
                topY,
                z + 1
            )
        );

        st.SetUV(new Vector2(1, 1));
        st.AddVertex(
            new Vector3(
                x + 1,
                y,
                z
            )
        );

        st.SetUV(new Vector2(0, 1));
        st.AddVertex(
            new Vector3(
                x,
                y,
                z + 1
            )
        );
    }

    // Creates a full invisible cube around a cross plant.
    // This is NOT added to the normal collision mesh.
    // It exists only so the player's RayCast3D can select the plant.
    private void AddPlantTargetCube(
        SurfaceTool surface,
        int x,
        int y,
        int z)
    {
        AddQuad(
            surface,
            GetFaceVertices(
                x,
                y,
                z,
                FaceDirection.Top,
                1.0f
            )
        );

        AddQuad(
            surface,
            GetFaceVertices(
                x,
                y,
                z,
                FaceDirection.Bottom,
                1.0f
            )
        );

        AddQuad(
            surface,
            GetFaceVertices(
                x,
                y,
                z,
                FaceDirection.North,
                1.0f
            )
        );

        AddQuad(
            surface,
            GetFaceVertices(
                x,
                y,
                z,
                FaceDirection.South,
                1.0f
            )
        );

        AddQuad(
            surface,
            GetFaceVertices(
                x,
                y,
                z,
                FaceDirection.East,
                1.0f
            )
        );

        AddQuad(
            surface,
            GetFaceVertices(
                x,
                y,
                z,
                FaceDirection.West,
                1.0f
            )
        );
    }

    private void AddFlatGroundFace(
        Dictionary<Texture2D, SurfaceTool> surfaces,
        BlockResource resource,
        int x,
        int y,
        int z)
    {
        Texture2D tex = resource.TextureTop;

        if (tex == null)
            return;

        if (!surfaces.TryGetValue(
                tex,
                out SurfaceTool st))
        {
            st = new SurfaceTool();

            st.Begin(
                Mesh.PrimitiveType.Triangles
            );

            surfaces[tex] = st;
        }

        float flatY =
            y + 0.0625f;

        st.SetUV(new Vector2(0, 0));
        st.AddVertex(
            new Vector3(x, flatY, z)
        );

        st.SetUV(new Vector2(1, 0));
        st.AddVertex(
            new Vector3(
                x + 1,
                flatY,
                z
            )
        );

        st.SetUV(new Vector2(1, 1));
        st.AddVertex(
            new Vector3(
                x + 1,
                flatY,
                z + 1
            )
        );

        st.SetUV(new Vector2(0, 0));
        st.AddVertex(
            new Vector3(x, flatY, z)
        );

        st.SetUV(new Vector2(1, 1));
        st.AddVertex(
            new Vector3(
                x + 1,
                flatY,
                z + 1
            )
        );

        st.SetUV(new Vector2(0, 1));
        st.AddVertex(
            new Vector3(
                x,
                flatY,
                z + 1
            )
        );

        // Bottom
        st.SetUV(new Vector2(0, 0));
        st.AddVertex(
            new Vector3(
                x,
                flatY,
                z + 1
            )
        );

        st.SetUV(new Vector2(1, 0));
        st.AddVertex(
            new Vector3(
                x + 1,
                flatY,
                z + 1
            )
        );

        st.SetUV(new Vector2(1, 1));
        st.AddVertex(
            new Vector3(
                x + 1,
                flatY,
                z
            )
        );

        st.SetUV(new Vector2(0, 0));
        st.AddVertex(
            new Vector3(
                x,
                flatY,
                z + 1
            )
        );

        st.SetUV(new Vector2(1, 1));
        st.AddVertex(
            new Vector3(
                x + 1,
                flatY,
                z
            )
        );

        st.SetUV(new Vector2(0, 1));
        st.AddVertex(
            new Vector3(
                x,
                flatY,
                z
            )
        );
    }

    private const float ThinItemHeight = 0.0625f;
    private const int ThinItemGridSize = 16;

    private static readonly Dictionary<
        Texture2D,
        bool[,]
    > _thinItemAlphaCache = new();

    private bool[,] GetOrBuildAlphaMask(
        Texture2D tex)
    {
        if (_thinItemAlphaCache.TryGetValue(
                tex,
                out var cached))
            return cached;

        var mask =
            new bool[
                ThinItemGridSize,
                ThinItemGridSize
            ];

        Image img = tex.GetImage();

        if (img != null)
        {
            img.Convert(Image.Format.Rgba8);

            int w = img.GetWidth();
            int h = img.GetHeight();

            for (
                int v = 0;
                v < ThinItemGridSize;
                v++)
            {
                for (
                    int u = 0;
                    u < ThinItemGridSize;
                    u++)
                {
                    int px = Mathf.Clamp(
                        (int)(
                            (u + 0.5f)
                            / ThinItemGridSize
                            * w
                        ),
                        0,
                        w - 1
                    );

                    int py = Mathf.Clamp(
                        (int)(
                            (v + 0.5f)
                            / ThinItemGridSize
                            * h
                        ),
                        0,
                        h - 1
                    );

                    mask[u, v] =
                        img.GetPixel(
                            px,
                            py
                        ).A > 0.5f;
                }
            }
        }

        _thinItemAlphaCache[tex] =
            mask;

        return mask;
    }

    private void AddQuadWithUV(
        SurfaceTool surface,
        Vector3[] verts,
        Vector2 uv)
    {
        surface.SetUV(uv);
        surface.AddVertex(verts[0]);

        surface.SetUV(uv);
        surface.AddVertex(verts[1]);

        surface.SetUV(uv);
        surface.AddVertex(verts[2]);

        surface.SetUV(uv);
        surface.AddVertex(verts[0]);

        surface.SetUV(uv);
        surface.AddVertex(verts[2]);

        surface.SetUV(uv);
        surface.AddVertex(verts[3]);
    }

    private void AddThinItemFaces(
        Dictionary<Texture2D, SurfaceTool> surfaces,
        BlockResource resource,
        int x,
        int y,
        int z)
    {
        Texture2D tex =
            resource.TextureTop;

        if (tex == null)
            return;

        float topY =
            y + ThinItemHeight;

        SurfaceTool st =
            GetOrCreateSurface(
                surfaces,
                tex
            );

        AddQuad(
            st,
            new Vector3[]
            {
                new Vector3(x, topY, z),
                new Vector3(x + 1, topY, z),
                new Vector3(
                    x + 1,
                    topY,
                    z + 1
                ),
                new Vector3(
                    x,
                    topY,
                    z + 1
                )
            }
        );

        AddQuad(
            st,
            new Vector3[]
            {
                new Vector3(
                    x,
                    y,
                    z + 1
                ),
                new Vector3(
                    x + 1,
                    y,
                    z + 1
                ),
                new Vector3(
                    x + 1,
                    y,
                    z
                ),
                new Vector3(x, y, z)
            }
        );

        bool[,] mask =
            GetOrBuildAlphaMask(tex);

        float step =
            1f / ThinItemGridSize;

        for (
            int v = 0;
            v < ThinItemGridSize;
            v++)
        {
            for (
                int u = 0;
                u < ThinItemGridSize;
                u++)
            {
                if (!mask[u, v])
                    continue;

                float x0 =
                    x + u * step;

                float x1 =
                    x0 + step;

                float z0 =
                    z + v * step;

                float z1 =
                    z0 + step;

                Vector2 swatchUV =
                    new Vector2(
                        (u + 0.5f) * step,
                        1f -
                        (v + 0.5f) * step
                    );

                if (u == 0 ||
                    !mask[u - 1, v])
                {
                    AddQuadWithUV(
                        st,
                        new Vector3[]
                        {
                            new Vector3(
                                x0,
                                y,
                                z1
                            ),
                            new Vector3(
                                x0,
                                y,
                                z0
                            ),
                            new Vector3(
                                x0,
                                topY,
                                z0
                            ),
                            new Vector3(
                                x0,
                                topY,
                                z1
                            )
                        },
                        swatchUV
                    );
                }

                if (u ==
                    ThinItemGridSize - 1 ||
                    !mask[u + 1, v])
                {
                    AddQuadWithUV(
                        st,
                        new Vector3[]
                        {
                            new Vector3(
                                x1,
                                y,
                                z0
                            ),
                            new Vector3(
                                x1,
                                y,
                                z1
                            ),
                            new Vector3(
                                x1,
                                topY,
                                z1
                            ),
                            new Vector3(
                                x1,
                                topY,
                                z0
                            )
                        },
                        swatchUV
                    );
                }

                if (v == 0 ||
                    !mask[u, v - 1])
                {
                    AddQuadWithUV(
                        st,
                        new Vector3[]
                        {
                            new Vector3(
                                x0,
                                y,
                                z0
                            ),
                            new Vector3(
                                x1,
                                y,
                                z0
                            ),
                            new Vector3(
                                x1,
                                topY,
                                z0
                            ),
                            new Vector3(
                                x0,
                                topY,
                                z0
                            )
                        },
                        swatchUV
                    );
                }

                if (v ==
                    ThinItemGridSize - 1 ||
                    !mask[u, v + 1])
                {
                    AddQuadWithUV(
                        st,
                        new Vector3[]
                        {
                            new Vector3(
                                x1,
                                y,
                                z1
                            ),
                            new Vector3(
                                x0,
                                y,
                                z1
                            ),
                            new Vector3(
                                x0,
                                topY,
                                z1
                            ),
                            new Vector3(
                                x1,
                                topY,
                                z1
                            )
                        },
                        swatchUV
                    );
                }
            }
        }
    }

    private void BuildCollision(
        ArrayMesh mesh)
    {
        var faces = mesh?.GetFaces() ?? Array.Empty<Vector3>();

        // A chunk can become completely empty after its last custom-shape
        // block is removed. Remove the previous collider instead of leaving
        // an invisible, stale wall behind.
        if (faces.Length < 3)
        {
            if (_collisionBody != null && IsInstanceValid(_collisionBody))
                _collisionBody.QueueFree();
            _collisionBody = null;
            return;
        }

        var newCollisionBody =
            new StaticBody3D();

        newCollisionBody.CollisionLayer =
            WorldCollisionLayer;

        newCollisionBody.CollisionMask =
            WorldCollisionLayer;

        newCollisionBody.SetMeta(
            "chunk",
            this
        );

        var concave =
            new ConcavePolygonShape3D();

        concave.BackfaceCollision = true;
        concave.SetFaces(faces);

        var shape =
            new CollisionShape3D();

        shape.Shape = concave;
        newCollisionBody.AddChild(shape);

        GetParent().AddChild(
            newCollisionBody
        );

        newCollisionBody.GlobalPosition =
            GlobalPosition;

        if (_collisionBody != null &&
            IsInstanceValid(_collisionBody))
        {
            _collisionBody.QueueFree();
        }

        _collisionBody =
            newCollisionBody;
    }

    // Builds the invisible plant interaction collider.
    // Layer 2 means the player can raycast against it without
    // physically colliding with it, assuming the player body
    // only uses the normal world collision layer.
    private void BuildPlantTargetCollision(
        ArrayMesh mesh)
    {
        var faces = mesh.GetFaces();

        if (faces.Length < 3)
        {
            if (_plantTargetBody != null &&
                IsInstanceValid(_plantTargetBody))
            {
                _plantTargetBody.QueueFree();
            }

            _plantTargetBody = null;
            return;
        }

        var newPlantTargetBody =
            new StaticBody3D();

        newPlantTargetBody.CollisionLayer =
            PlantTargetCollisionLayer;

        newPlantTargetBody.CollisionMask = 0;

        newPlantTargetBody.SetMeta(
            "chunk",
            this
        );

        var concave =
            new ConcavePolygonShape3D();

        concave.BackfaceCollision = true;
        concave.SetFaces(faces);

        var shape =
            new CollisionShape3D();

        shape.Shape = concave;

        newPlantTargetBody.AddChild(
            shape
        );

        GetParent().AddChild(
            newPlantTargetBody
        );

        newPlantTargetBody.GlobalPosition =
            GlobalPosition;

        if (_plantTargetBody != null &&
            IsInstanceValid(_plantTargetBody))
        {
            _plantTargetBody.QueueFree();
        }

        _plantTargetBody =
            newPlantTargetBody;
    }

    private bool HasExposedFace(
        int x,
        int y,
        int z)
    {
        return IsAirAt(x + 1, y, z) ||
               IsAirAt(x - 1, y, z) ||
               IsAirAt(x, y + 1, z) ||
               IsAirAt(x, y - 1, z) ||
               IsAirAt(x, y, z + 1) ||
               IsAirAt(x, y, z - 1);
    }

    private bool IsAirAt(
        int x,
        int y,
        int z)
    {
        if (IsInBounds(x, y, z))
            return _blocks[x, y, z].IsAir();

        // A voxel outside this chunk belongs to the neighboring chunk. Read
        // its actual state so an exposed boundary face is drawn when a block
        // is broken across the chunk seam instead of being culled as solid.
        return GetBlockCrossChunk(x, y, z).IsAir();
    }

    private SurfaceTool GetOrCreateSurface(
        Dictionary<Texture2D, SurfaceTool> surfaces,
        Texture2D texture)
    {
        if (!surfaces.ContainsKey(texture))
        {
            var st =
                new SurfaceTool();

            st.Begin(
                Mesh.PrimitiveType.Triangles
            );

            surfaces[texture] = st;
        }

        return surfaces[texture];
    }

    // Rotation: 0 = North (-Z), 1 = East (+X), 2 = South (+Z), 3 = West (-X).
    private static Texture2D GetHorizontalFaceTexture(BlockResource resource, BlockState block, FaceDirection face)
    {
        int rotation = block.Rotation % 4;

        FaceDirection front = rotation switch
        {
            0 => FaceDirection.North,
            1 => FaceDirection.East,
            2 => FaceDirection.South,
            _ => FaceDirection.West
        };

        FaceDirection right = rotation switch
        {
            0 => FaceDirection.East,
            1 => FaceDirection.South,
            2 => FaceDirection.West,
            _ => FaceDirection.North
        };

        FaceDirection left = rotation switch
        {
            0 => FaceDirection.West,
            1 => FaceDirection.North,
            2 => FaceDirection.East,
            _ => FaceDirection.South
        };

        if (face == front)
        {
            if (block.HasFeature("kiln:lit") && resource.TextureFrontLit != null)
                return resource.TextureFrontLit;

            return resource.TextureFront ?? resource.TextureSide;
        }

        if (face == right && resource.TextureSideRight != null)
            return resource.TextureSideRight;

        if (face == left && resource.TextureSideLeft != null)
            return resource.TextureSideLeft;

        return resource.TextureSide;
    }

    private Texture2D GetBlockFaceTexture(
        BlockResource resource,
        BlockState block,
        FaceDirection face,
        int x,
        int y,
        int z)
    {
        Texture2D faceTexture;

        if (!resource.IsAxisOrientedLog)
        {
            faceTexture = face switch
            {
                FaceDirection.Top => resource.TextureTop,
                FaceDirection.Bottom => resource.TextureBottom,
                _ => GetHorizontalFaceTexture(resource, block, face)
            };
        }
        else
        {
            // Logs use a three-axis orientation: vertical, X, or Z.
            // The two end faces show end-grain; every other face shows bark.
            int axis = block.Rotation % 3;
            bool isEndFace = axis switch
            {
                0 => face == FaceDirection.Top || face == FaceDirection.Bottom,
                1 => face == FaceDirection.East || face == FaceDirection.West,
                _ => face == FaceDirection.North || face == FaceDirection.South
            };

            if (!isEndFace)
                faceTexture = resource.TextureSide;
            else
                faceTexture = face == FaceDirection.Bottom
                    ? resource.TextureBottom
                    : resource.TextureTop;
        }

        return GetBlockTextureVariant(faceTexture, block, x, y, z);
    }

    private Texture2D GetBlockTextureVariant(
        Texture2D baseTexture,
        BlockState block,
        int x,
        int y,
        int z)
    {
        if (baseTexture == null || string.IsNullOrEmpty(baseTexture.ResourcePath))
            return baseTexture;

        const string blocksRoot = "res://Assets/Textures/Blocks/";
        string basePath = baseTexture.ResourcePath;
        if (!basePath.StartsWith(blocksRoot, StringComparison.OrdinalIgnoreCase) ||
            !basePath.EndsWith(".png", StringComparison.OrdinalIgnoreCase))
            return baseTexture;

        if (!_blockTextureVariantCache.TryGetValue(basePath, out Texture2D[] variants))
        {
            var found = new List<Texture2D> { baseTexture };
            string extensionlessPath = basePath.Substring(0, basePath.Length - 4);

            // Numbered files are contiguous alternatives: base.png, base1.png,
            // base2.png, and so on. Stop at the first missing number.
            for (int variantNumber = 1; ; variantNumber++)
            {
                string variantPath = extensionlessPath + variantNumber + ".png";
                if (!ResourceLoader.Exists(variantPath))
                    break;

                Texture2D variantTexture = ResourceLoader.Load<Texture2D>(variantPath);
                if (variantTexture == null)
                    break;

                found.Add(variantTexture);
            }

            variants = found.ToArray();
            _blockTextureVariantCache[basePath] = variants;
        }

        if (variants.Length <= 1)
            return baseTexture;

        int worldX = ChunkPosition.X * SIZE + x;
        int worldY = ChunkPosition.Y * HEIGHT + y;
        int worldZ = ChunkPosition.Z * SIZE + z;

        // Stable FNV-1a hash: the same block at the same world position always
        // gets the same texture, even after a chunk is rebuilt or reloaded.
        uint hash = 2166136261u;
        unchecked
        {
            string blockId = block.BlockId ?? string.Empty;
            // Legacy generated grass slabs used a separate ID. Normalize
            // it to grass_block as well as the new material shape suffixes.
            if (blockId == "grass_slab")
                blockId = "grass_block";
            // Shape variants inherit the exact texture variant of their
            // source material at this world coordinate.
            if (blockId.EndsWith("_slab", StringComparison.Ordinal))
                blockId = blockId.Substring(0, blockId.Length - 5);
            else if (blockId.EndsWith("_steps", StringComparison.Ordinal))
                blockId = blockId.Substring(0, blockId.Length - 6);

            foreach (char character in blockId)
            {
                hash ^= char.ToLowerInvariant(character);
                hash *= 16777619u;
            }

            hash ^= (uint)worldX;
            hash *= 16777619u;
            hash ^= (uint)worldY;
            hash *= 16777619u;
            hash ^= (uint)worldZ;
            hash *= 16777619u;
        }

        int selectedVariant = (int)(hash % (uint)variants.Length);
        return variants[selectedVariant];
    }

    private static int GetLogBarkUvRotation(
        BlockResource resource,
        BlockState block,
        FaceDirection face)
    {
        if (resource == null || !resource.IsAxisOrientedLog)
            return 0;

        int axis = block.Rotation % 3;
        bool isEndFace = axis switch
        {
            0 => face == FaceDirection.Top || face == FaceDirection.Bottom,
            1 => face == FaceDirection.East || face == FaceDirection.West,
            _ => face == FaceDirection.North || face == FaceDirection.South
        };

        // End-grain stays upright. Bark is turned so its grain follows
        // the length of a horizontal log on every visible side.
        return axis != 0 && !isEndFace ? 1 : 0;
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

    private static int GetItemDisplayPlanePixels(BlockState block)
    {
        if (block.Features != null)
        {
            foreach (string feature in block.Features)
            {
                const string prefix = "display:plane_pixels:";
                if (!string.IsNullOrEmpty(feature) &&
                    feature.StartsWith(prefix, StringComparison.Ordinal) &&
                    int.TryParse(feature.Substring(prefix.Length), out int parsedPixels))
                    return parsedPixels;
            }
        }
        return 1;
    }

    private void AddItemDisplayTargetBox(
        SurfaceTool surface,
        BlockState block,
        int x, int y, int z)
    {
        // Hit geometry covers the same 16x16x1px footprint as the
        // shared held-item sprite mesh, including its full one-pixel depth.
        const float inset = 0f;
        const float halfThickness = 1f / 32f;
        float plane = GetItemDisplayPlanePixels(block) / 16f;
        Vector3 min;
        Vector3 max;

        switch (block.Rotation)
        {
            case 0:
            case 1:
                min = new Vector3(x + inset, y + plane - halfThickness, z + inset);
                max = new Vector3(x + 1f - inset, y + plane + halfThickness, z + 1f - inset);
                break;
            case 2:
            case 3:
                min = new Vector3(x + inset, y + inset, z + plane - halfThickness);
                max = new Vector3(x + 1f - inset, y + 1f - inset, z + plane + halfThickness);
                break;
            default:
                min = new Vector3(x + plane - halfThickness, y + inset, z + inset);
                max = new Vector3(x + plane + halfThickness, y + 1f - inset, z + 1f - inset);
                break;
        }

        AddQuad(surface, new[]
        {
            new Vector3(min.X, max.Y, min.Z), new Vector3(max.X, max.Y, min.Z),
            new Vector3(max.X, max.Y, max.Z), new Vector3(min.X, max.Y, max.Z)
        });
        AddQuad(surface, new[]
        {
            new Vector3(min.X, min.Y, max.Z), new Vector3(max.X, min.Y, max.Z),
            new Vector3(max.X, min.Y, min.Z), new Vector3(min.X, min.Y, min.Z)
        });
        AddQuad(surface, new[]
        {
            new Vector3(min.X, min.Y, min.Z), new Vector3(max.X, min.Y, min.Z),
            new Vector3(max.X, max.Y, min.Z), new Vector3(min.X, max.Y, min.Z)
        });
        AddQuad(surface, new[]
        {
            new Vector3(max.X, min.Y, max.Z), new Vector3(min.X, min.Y, max.Z),
            new Vector3(min.X, max.Y, max.Z), new Vector3(max.X, max.Y, max.Z)
        });
        AddQuad(surface, new[]
        {
            new Vector3(max.X, min.Y, min.Z), new Vector3(max.X, min.Y, max.Z),
            new Vector3(max.X, max.Y, max.Z), new Vector3(max.X, max.Y, min.Z)
        });
        AddQuad(surface, new[]
        {
            new Vector3(min.X, min.Y, max.Z), new Vector3(min.X, min.Y, min.Z),
            new Vector3(min.X, max.Y, min.Z), new Vector3(min.X, max.Y, max.Z)
        });
    }

    private void RebuildPlacedItemDisplayModels()
    {
        if (_itemDisplayRoot == null || !GodotObject.IsInstanceValid(_itemDisplayRoot))
            return;

        foreach (Node oldChild in _itemDisplayRoot.GetChildren())
        {
            _itemDisplayRoot.RemoveChild(oldChild);
            oldChild.QueueFree();
        }

        for (int x = 0; x < SIZE; x++)
        for (int y = 0; y < HEIGHT; y++)
        for (int z = 0; z < SIZE; z++)
        {
            BlockState state = _blocks[x, y, z];
            if (state.BlockId != "item_display")
                continue;

            string itemId = GetPlacedDisplayItemId(state);
            if (string.IsNullOrWhiteSpace(itemId))
                continue;

            ItemResource item = ItemRegistry.Instance?.GetItem(itemId);
            if (item == null)
                continue;

            bool isInventorySpriteItem =
                string.Equals(itemId, "oak_door", StringComparison.OrdinalIgnoreCase);
            bool isBeefaloGrass = string.Equals(
                itemId, "beefalo_grass", StringComparison.OrdinalIgnoreCase);

            BlockResource heldBlock = !string.IsNullOrEmpty(item.PlacesBlockId)
                ? BlockRegistry.Instance?.GetBlock(item.PlacesBlockId)
                : null;

            bool isPlantItem = isBeefaloGrass || (heldBlock != null &&
                (heldBlock.IsCross || heldBlock.IsFlatGround || heldBlock.IsThinItem));
            bool isBlock = heldBlock != null && !isPlantItem && !isInventorySpriteItem;
            bool isKindling = CampfireUtils.IsKindlingBlockId(
                !string.IsNullOrEmpty(item.PlacesBlockId) ? item.PlacesBlockId : itemId);

            Texture2D texture = null;
            Mesh mesh = null;
            const float spriteDepth = 1f / 16f;

            // Match the held-item branch order so custom silhouettes, UV
            // crops, and special models are identical between hand and world.
            if (itemId is "pistol" or "smg")
            {
                texture = item.Icon;
                string gunModel = $"res://Assets/Models/Custom/guns/{itemId}.json";
                if (Godot.FileAccess.FileExists(gunModel))
                    mesh = HeldItemModelBuilder.BuildCustomModelMesh(gunModel, out _);
            }
            else if (heldBlock?.IsFence == true)
            {
                texture = heldBlock.TextureSide ?? heldBlock.TextureTop;
                mesh = HeldItemModelBuilder.BuildFenceModel();
            }
            else if (isBlock)
            {
                BlockResource block = heldBlock;
                Texture2D source = block.TextureSide ?? block.TextureTop ?? item.Icon;
                bool useCustomShape = block.IsCustomShape;

                if (isKindling)
                {
                    texture = HeldItemModelBuilder.BuildKindlingTexture(block);
                    mesh = HeldItemModelBuilder.BuildKindlingModel();
                }
                else if (useCustomShape)
                {
                    if (!string.IsNullOrWhiteSpace(block.CustomModelPath))
                    {
                        texture = source;
                        if (string.Equals(block.BlockId, "ladder", StringComparison.OrdinalIgnoreCase))
                        {
                            mesh = HeldItemModelBuilder.BuildLadderModel(source);
                        }
                        else
                        {
                            bool isPerkMachine =
                                string.Equals(block.BlockId, "juggernog", StringComparison.OrdinalIgnoreCase) ||
                                block.BlockId.EndsWith("_machine", StringComparison.OrdinalIgnoreCase);
                            mesh = HeldItemModelBuilder.BuildCustomModelMesh(
                                block.CustomModelPath, out _, isPerkMachine);
                        }
                    }
                    else if (block.CustomShapeUseExplicitUVs)
                    {
                        Vector4 sideUv = block.CustomShapeSideUV;
                        texture = HeldItemModelBuilder.CropTextureRegion(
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
                        texture = HeldItemModelBuilder.CropTextureRegion(
                            source,
                            0.5f - cropWidth / 32f, 0f,
                            0.5f + cropWidth / 32f, cropHeight / 16f);
                    }
                }
                else
                {
                    texture = HeldItemModelBuilder.CropTextureCenter(source, 2, 2);
                }

                // This is the same fallback used by the hand renderer when
                // an authored custom model is unavailable.
                if (!isKindling && mesh == null)
                {
                    Vector3 heldSize = useCustomShape
                        ? block.CustomShapeSize
                        : new Vector3(2f, 2f, 2f) / 16f;
                    mesh = HeldItemModelBuilder.BuildBlockCube(heldSize);
                }
            }
            else
            {
                texture = isInventorySpriteItem
                    ? item.Icon ?? HeldItemModelBuilder.FindItemTexture(itemId)
                    : HeldItemModelBuilder.FindItemTexture(itemId) ?? item.Icon;
                if (texture != null)
                {
                    float width = texture.GetWidth() / 16f;
                    float height = texture.GetHeight() / 16f;
                    mesh = HeldItemModelBuilder.BuildVoxelSprite(
                        texture, width, height, spriteDepth);
                }
            }

            if (texture == null || mesh == null)
                continue;

            var material = new StandardMaterial3D
            {
                AlbedoTexture = texture,
                TextureFilter = BaseMaterial3D.TextureFilterEnum.Nearest,
                Transparency = BaseMaterial3D.TransparencyEnum.AlphaScissor,
                AlphaScissorThreshold = 0.5f,
                Roughness = 1f,
                CullMode = BaseMaterial3D.CullModeEnum.Disabled
            };

            byte face = state.Rotation;
            Vector3 normal = face switch
            {
                0 => Vector3.Up,
                1 => Vector3.Down,
                2 => Vector3.Forward,
                3 => Vector3.Back,
                4 => Vector3.Right,
                _ => Vector3.Left
            };
            Vector3 localUp = Mathf.Abs(normal.Y) > 0.5f
                ? (normal.Y > 0f ? Vector3.Back : Vector3.Forward)
                : Vector3.Up;
            Vector3 localZ = -normal;
            Vector3 localX = localUp.Cross(localZ).Normalized();
            var basis = new Basis(localX, localUp, localZ);

            float plane = Mathf.Clamp(GetItemDisplayPlanePixels(state), 0, 16) / 16f;
            Vector3 localPosition = new Vector3(x + 0.5f, y + 0.5f, z + 0.5f);
            // Align the actual frontmost mesh vertex with the one-pixel
            // stand-off plane, even for asymmetric authored/fence/ladder meshes.
            float frontZ = mesh.GetAabb().Position.Z;
            switch (face)
            {
                case 0: localPosition.Y = y + plane + frontZ; break;
                case 1: localPosition.Y = y + plane - frontZ; break;
                case 2: localPosition.Z = z + plane - frontZ; break;
                case 3: localPosition.Z = z + plane + frontZ; break;
                case 4: localPosition.X = x + plane + frontZ; break;
                default: localPosition.X = x + plane - frontZ; break;
            }

            var visual = new MeshInstance3D
            {
                Name = $"PlacedItem_{x}_{y}_{z}",
                Mesh = mesh,
                MaterialOverride = material,
                Transform = new Transform3D(basis, localPosition)
            };
            _itemDisplayRoot.AddChild(visual);
        }
    }

    private static bool IsLayeredGroundBlock(BlockState block)
    {
        return block.BlockId == "sand" || block.BlockId == "gravel" || block.BlockId == "snow";
    }

    private void AddLayeredGroundFaces(
        Dictionary<Texture2D, SurfaceTool> surfaces,
        BlockState block,
        BlockResource resource,
        int x, int y, int z)
    {
        float height = Mathf.Clamp(block.LayerHeight, 1, 15) / 16f;
        Texture2D top = GetBlockFaceTexture(resource, block, FaceDirection.Top, x, y, z);
        Texture2D side = GetBlockFaceTexture(resource, block, FaceDirection.North, x, y, z);
        AddQuad(GetOrCreateSurface(surfaces, top),
            GetCustomShapeFaceVertices(x, y, z, 1f, height, 1f, FaceDirection.Top));
        AddQuad(GetOrCreateSurface(surfaces, side),
            GetCustomShapeFaceVertices(x, y, z, 1f, height, 1f, FaceDirection.North), 0, true);
        AddQuad(GetOrCreateSurface(surfaces, side),
            GetCustomShapeFaceVertices(x, y, z, 1f, height, 1f, FaceDirection.South));
        AddQuad(GetOrCreateSurface(surfaces, side),
            GetCustomShapeFaceVertices(x, y, z, 1f, height, 1f, FaceDirection.East));
        AddQuad(GetOrCreateSurface(surfaces, side),
            GetCustomShapeFaceVertices(x, y, z, 1f, height, 1f, FaceDirection.West), 0, true);
        AddQuad(GetOrCreateSurface(surfaces, resource.TextureBottom ?? side),
            GetCustomShapeFaceVertices(x, y, z, 1f, height, 1f, FaceDirection.Bottom));
    }

    private void AddFullBlockFaces(
        Dictionary<Texture2D, SurfaceTool> surfaces,
        BlockState block,
        BlockResource resource,
        int x,
        int y,
        int z)
    {
        if (ShouldDrawFace(
                x,
                y + 1,
                z,
                resource.IsTransparent))
        {
            AddQuad(
                GetOrCreateSurface(
                    surfaces,
                    GetBlockFaceTexture(resource, block, FaceDirection.Top, x, y, z)
                ),
                GetFaceVertices(
                    x,
                    y,
                    z,
                    FaceDirection.Top,
                    1.0f
                ),
                GetLogBarkUvRotation(resource, block, FaceDirection.Top) != 0
                    ? GetLogBarkUvRotation(resource, block, FaceDirection.Top)
                    : resource.CanRotate
                        ? (block.Rotation % 4) switch
                        {
                            0 => 2,
                            1 => 1,
                            2 => 0,
                            _ => 3
                        }
                        : 0
            );
        }

        if (ShouldDrawFace(
                x,
                y - 1,
                z,
                resource.IsTransparent))
        {
            AddQuad(
                GetOrCreateSurface(
                    surfaces,
                    GetBlockFaceTexture(resource, block, FaceDirection.Bottom, x, y, z)
                ),
                GetFaceVertices(
                    x,
                    y,
                    z,
                    FaceDirection.Bottom,
                    1.0f
                ),
                GetLogBarkUvRotation(resource, block, FaceDirection.Bottom)
            );
        }

        if (ShouldDrawFace(
                x,
                y,
                z - 1,
                resource.IsTransparent))
        {
            AddQuad(
                GetOrCreateSurface(
                    surfaces,
                    GetBlockFaceTexture(resource, block, FaceDirection.North, x, y, z)
                ),
                GetFaceVertices(
                    x,
                    y,
                    z,
                    FaceDirection.North,
                    1.0f
                ),
                GetLogBarkUvRotation(resource, block, FaceDirection.North),
                true
            );
        }

        if (ShouldDrawFace(
                x,
                y,
                z + 1,
                resource.IsTransparent))
        {
            AddQuad(
                GetOrCreateSurface(
                    surfaces,
                    GetBlockFaceTexture(resource, block, FaceDirection.South, x, y, z)
                ),
                GetFaceVertices(
                    x,
                    y,
                    z,
                    FaceDirection.South,
                    1.0f
                ),
                GetLogBarkUvRotation(resource, block, FaceDirection.South),
                true
            );
        }

        if (ShouldDrawFace(
                x - 1,
                y,
                z,
                resource.IsTransparent))
        {
            AddQuad(
                GetOrCreateSurface(
                    surfaces,
                    GetBlockFaceTexture(resource, block, FaceDirection.West, x, y, z)
                ),
                GetFaceVertices(
                    x,
                    y,
                    z,
                    FaceDirection.West,
                    1.0f
                ),
                GetLogBarkUvRotation(resource, block, FaceDirection.West),
                true
            );
        }

        if (ShouldDrawFace(
                x + 1,
                y,
                z,
                resource.IsTransparent))
        {
            AddQuad(
                GetOrCreateSurface(
                    surfaces,
                    GetBlockFaceTexture(resource, block, FaceDirection.East, x, y, z)
                ),
                GetFaceVertices(
                    x,
                    y,
                    z,
                    FaceDirection.East,
                    1.0f
                ),
                GetLogBarkUvRotation(resource, block, FaceDirection.East),
                true
            );
        }
    }

    private static readonly Dictionary<
        FaceDirection,
        Vector3
    > _faceNormals = new()
    {
        {
            FaceDirection.Top,
            new Vector3(0, 1, 0)
        },
        {
            FaceDirection.Bottom,
            new Vector3(0, -1, 0)
        },
        {
            FaceDirection.North,
            new Vector3(0, 0, -1)
        },
        {
            FaceDirection.South,
            new Vector3(0, 0, 1)
        },
        {
            FaceDirection.West,
            new Vector3(-1, 0, 0)
        },
        {
            FaceDirection.East,
            new Vector3(1, 0, 0)
        }
    };

    private const float OreOverlayNudge =
        0.0015f;

    private Vector3[] NudgeVerts(
        Vector3[] verts,
        FaceDirection dir)
    {
        Vector3 offset =
            _faceNormals[dir] *
            OreOverlayNudge;

        var nudged =
            new Vector3[verts.Length];

        for (int i = 0;
             i < verts.Length;
             i++)
        {
            nudged[i] =
                verts[i] + offset;
        }

        return nudged;
    }

    private void AddOverlayFaces(
        Dictionary<Texture2D, SurfaceTool> surfaces,
        Texture2D overlayTexture,
        BlockResource resource,
        int x,
        int y,
        int z)
    {
        if (overlayTexture == null)
            return;

        if (ShouldDrawFace(
                x,
                y + 1,
                z,
                resource.IsTransparent))
        {
            AddQuad(
                GetOrCreateSurface(
                    surfaces,
                    overlayTexture
                ),
                NudgeVerts(
                    GetFaceVertices(
                        x,
                        y,
                        z,
                        FaceDirection.Top,
                        1.0f
                    ),
                    FaceDirection.Top
                )
            );
        }

        if (ShouldDrawFace(
                x,
                y - 1,
                z,
                resource.IsTransparent))
        {
            AddQuad(
                GetOrCreateSurface(
                    surfaces,
                    overlayTexture
                ),
                NudgeVerts(
                    GetFaceVertices(
                        x,
                        y,
                        z,
                        FaceDirection.Bottom,
                        1.0f
                    ),
                    FaceDirection.Bottom
                )
            );
        }

        if (ShouldDrawFace(
                x,
                y,
                z - 1,
                resource.IsTransparent))
        {
            AddQuad(
                GetOrCreateSurface(
                    surfaces,
                    overlayTexture
                ),
                NudgeVerts(
                    GetFaceVertices(
                        x,
                        y,
                        z,
                        FaceDirection.North,
                        1.0f
                    ),
                    FaceDirection.North
                ),
                0,
                true
            );
        }

        if (ShouldDrawFace(
                x,
                y,
                z + 1,
                resource.IsTransparent))
        {
            AddQuad(
                GetOrCreateSurface(
                    surfaces,
                    overlayTexture
                ),
                NudgeVerts(
                    GetFaceVertices(
                        x,
                        y,
                        z,
                        FaceDirection.South,
                        1.0f
                    ),
                    FaceDirection.South
                ),
                0,
                true
            );
        }

        if (ShouldDrawFace(
                x - 1,
                y,
                z,
                resource.IsTransparent))
        {
            AddQuad(
                GetOrCreateSurface(
                    surfaces,
                    overlayTexture
                ),
                NudgeVerts(
                    GetFaceVertices(
                        x,
                        y,
                        z,
                        FaceDirection.West,
                        1.0f
                    ),
                    FaceDirection.West
                ),
                0,
                true
            );
        }

        if (ShouldDrawFace(
                x + 1,
                y,
                z,
                resource.IsTransparent))
        {
            AddQuad(
                GetOrCreateSurface(
                    surfaces,
                    overlayTexture
                ),
                NudgeVerts(
                    GetFaceVertices(
                        x,
                        y,
                        z,
                        FaceDirection.East,
                        1.0f
                    ),
                    FaceDirection.East
                ),
                0,
                true
            );
        }
    }

    private void AddChiseledBlockFaces(
        Dictionary<Texture2D, SurfaceTool> surfaces,
        BlockState block,
        BlockResource resource,
        int x,
        int y,
        int z)
    {
        Texture2D topTexture = GetBlockTextureVariant(resource.TextureTop, block, x, y, z);
        Texture2D bottomTexture = GetBlockTextureVariant(resource.TextureBottom, block, x, y, z);
        Texture2D sideTexture = GetBlockTextureVariant(resource.TextureSide, block, x, y, z);

        Vector3I[] bitOffsets =
        new Vector3I[]
        {
            new Vector3I(0, 0, 0),
            new Vector3I(1, 0, 0),
            new Vector3I(0, 0, 1),
            new Vector3I(1, 0, 1),
            new Vector3I(0, 1, 0),
            new Vector3I(1, 1, 0),
            new Vector3I(0, 1, 1),
            new Vector3I(1, 1, 1)
        };

        for (int bit = 0;
             bit < 8;
             bit++)
        {
            if (!block.IsBitActive(bit))
                continue;

            Vector3I offset =
                bitOffsets[bit];

            float bx =
                x + offset.X * 0.5f;

            float by =
                y + offset.Y * 0.5f;

            float bz =
                z + offset.Z * 0.5f;

            float s = 0.5f;

            int topBit =
                bit + 4;

            if (topBit >= 8 ||
                !block.IsBitActive(topBit))
            {
                AddChiseledFace(
                    surfaces, topTexture, bx, by, bz, s,
                    FaceDirection.Top, x, y, z
                );
            }

            int bottomBit = bit - 4;
            if (bottomBit < 0 || !block.IsBitActive(bottomBit))
            {
                AddChiseledFace(
                    surfaces, bottomTexture, bx, by, bz, s,
                    FaceDirection.Bottom, x, y, z
                );
            }

            AddChiseledFace(surfaces, sideTexture, bx, by, bz, s,
                FaceDirection.North, x, y, z);
            AddChiseledFace(surfaces, sideTexture, bx, by, bz, s,
                FaceDirection.South, x, y, z);
            AddChiseledFace(surfaces, sideTexture, bx, by, bz, s,
                FaceDirection.West, x, y, z);
            AddChiseledFace(surfaces, sideTexture, bx, by, bz, s,
                FaceDirection.East, x, y, z);
        }
    }

    // Chiseled sub-faces sample the matching part of the original block
    // texture. A half-block therefore crops the atlas region instead of
    // stretching/repeating the complete 16x16 texture on every half.
    private void AddChiseledFace(
        Dictionary<Texture2D, SurfaceTool> surfaces,
        Texture2D texture,
        float bx, float by, float bz, float size,
        FaceDirection face,
        int blockX, int blockY, int blockZ)
    {
        Vector3[] vertices = GetFaceVertices(bx, by, bz, face, size);
        Vector2[] uvs = new Vector2[4];

        for (int i = 0; i < vertices.Length; i++)
        {
            float lx = vertices[i].X - blockX;
            float ly = vertices[i].Y - blockY;
            float lz = vertices[i].Z - blockZ;

            // Grass side faces use the upper half of the 16x16 side
            // texture for a lower chisel tier. This keeps the grass fringe
            // at the top edge of the exposed miniature face instead of
            // revealing the dirt-only bottom half of the source texture.
            string faceBlockId = blockX >= 0 && blockX < SIZE &&
                blockY >= 0 && blockY < HEIGHT && blockZ >= 0 && blockZ < SIZE
                    ? _blocks[blockX, blockY, blockZ].BlockId
                    : "";
            bool isGrassMaterial = faceBlockId == "grass_block" ||
                faceBlockId == "grass_slab" ||
                (!string.IsNullOrEmpty(faceBlockId) &&
                 faceBlockId.StartsWith("grass_block_", StringComparison.Ordinal));
            bool grassLowerTier = isGrassMaterial && blockX >= 0 && blockX < SIZE &&
                blockY >= 0 && blockY < HEIGHT && blockZ >= 0 && blockZ < SIZE &&
                _blocks[blockX, blockY, blockZ].BitMask != 0xFF &&
                ly <= 0.5001f &&
                face is FaceDirection.North or FaceDirection.South or FaceDirection.West or FaceDirection.East;

            uvs[i] = face switch
            {
                FaceDirection.Top    => new Vector2(lx, 1f - lz),
                FaceDirection.Bottom => new Vector2(lx, lz),
                FaceDirection.North  => new Vector2(1f - lx, grassLowerTier ? 0.5f - ly : 1f - ly),
                FaceDirection.South  => new Vector2(lx, grassLowerTier ? 0.5f - ly : 1f - ly),
                FaceDirection.West   => new Vector2(lz, grassLowerTier ? 0.5f - ly : 1f - ly),
                FaceDirection.East   => new Vector2(1f - lz, grassLowerTier ? 0.5f - ly : 1f - ly),
                _ => Vector2.Zero
            };
        }

        SurfaceTool surface = GetOrCreateSurface(surfaces, texture);
        surface.SetUV(uvs[0]);
        surface.AddVertex(vertices[0]);
        surface.SetUV(uvs[1]);
        surface.AddVertex(vertices[1]);
        surface.SetUV(uvs[2]);
        surface.AddVertex(vertices[2]);
        surface.SetUV(uvs[0]);
        surface.AddVertex(vertices[0]);
        surface.SetUV(uvs[2]);
        surface.AddVertex(vertices[2]);
        surface.SetUV(uvs[3]);
        surface.AddVertex(vertices[3]);
    }

    private void AddLiquidFaces(
        Dictionary<Texture2D, SurfaceTool> surfaces,
        BlockState block,
        BlockResource resource,
        int x,
        int y,
        int z)
    {
        float northWest = GetLiquidCornerHeight(x, y, z, 0, 0, resource.LiquidId);
        float northEast = GetLiquidCornerHeight(x, y, z, 1, 0, resource.LiquidId);
        float southEast = GetLiquidCornerHeight(x, y, z, 1, 1, resource.LiquidId);
        float southWest = GetLiquidCornerHeight(x, y, z, 0, 1, resource.LiquidId);

        BlockState above = GetBlockCrossChunk(x, y + 1, z);
        bool sameAbove = IsSameLiquid(above, resource.LiquidId);

        if (!sameAbove)
        {
            // Corner heights are averaged from nearby liquid cells to create
            // the sloped surface used by Minecraft-style flowing water.
            AddQuad(
                GetOrCreateSurface(surfaces, resource.TextureTop),
                new Vector3[]
                {
                    new Vector3(x,     y + northWest, z),
                    new Vector3(x + 1, y + northEast, z),
                    new Vector3(x + 1, y + southEast, z + 1),
                    new Vector3(x,     y + southWest, z + 1)
                }
            );
        }

        BlockState below = GetBlockCrossChunk(x, y - 1, z);
        if (below.IsAir())
        {
            AddQuad(
                GetOrCreateSurface(surfaces, resource.TextureBottom),
                GetCustomShapeFaceVertices(x, y, z, 1f, 1f, 1f, FaceDirection.Bottom)
            );
        }

        AddLiquidSide(FaceDirection.North, x, y, z, resource, surfaces);
        AddLiquidSide(FaceDirection.South, x, y, z, resource, surfaces);
        AddLiquidSide(FaceDirection.West, x, y, z, resource, surfaces);
        AddLiquidSide(FaceDirection.East, x, y, z, resource, surfaces);
    }

    private float GetLiquidCellHeight(int x, int y, int z, string liquidId)
    {
        BlockState cell = GetBlockCrossChunk(x, y, z);
        if (!IsSameLiquid(cell, liquidId))
            return 0f;

        if (IsSameLiquid(GetBlockCrossChunk(x, y + 1, z), liquidId))
            return 1f;

        BlockResource cellResource = BlockRegistry.Instance.GetBlock(cell.BlockId);
        if (cell.LiquidSource || (cellResource != null && cellResource.IsLiquidSource))
            return 1f;

        int level = cell.LiquidLevel <= 0 ? 8 : Mathf.Clamp(cell.LiquidLevel, 1, 8);
        return level / 8f;
    }

    private float GetLiquidCornerHeight(
        int x,
        int y,
        int z,
        int cornerX,
        int cornerZ,
        string liquidId)
    {
        int minX = cornerX == 0 ? -1 : 0;
        int minZ = cornerZ == 0 ? -1 : 0;

        float total = 0f;
        int samples = 0;

        for (int dx = minX; dx <= minX + 1; dx++)
        {
            for (int dz = minZ; dz <= minZ + 1; dz++)
            {
                float height = GetLiquidCellHeight(x + dx, y, z + dz, liquidId);
                if (height <= 0f)
                    continue;

                total += height;
                samples++;
            }
        }

        if (samples == 0)
            return GetLiquidCellHeight(x, y, z, liquidId);

        return total / samples;
    }

    private void AddLiquidSide(
        FaceDirection face,
        int x,
        int y,
        int z,
        BlockResource resource,
        Dictionary<Texture2D, SurfaceTool> surfaces)
    {
        int nx = x;
        int nz = z;

        switch (face)
        {
            case FaceDirection.North: nz--; break;
            case FaceDirection.South: nz++; break;
            case FaceDirection.West: nx--; break;
            case FaceDirection.East: nx++; break;
        }

        BlockState neighbor = GetBlockCrossChunk(nx, y, nz);
        BlockResource neighborResource = neighbor.IsAir()
            ? null
            : BlockRegistry.Instance.GetBlock(neighbor.BlockId);

        bool sameLiquid = neighborResource != null &&
            neighborResource.IsLiquid &&
            neighborResource.LiquidId == resource.LiquidId;

        if (!neighbor.IsAir() &&
            !sameLiquid &&
            neighborResource != null &&
            !neighborResource.IsTransparent &&
            !neighborResource.IsCustomShape)
            return;

        float currentA, currentB, neighborA = 0f, neighborB = 0f;

        switch (face)
        {
            case FaceDirection.North:
                currentA = GetLiquidCornerHeight(x, y, z, 0, 0, resource.LiquidId);
                currentB = GetLiquidCornerHeight(x, y, z, 1, 0, resource.LiquidId);
                if (sameLiquid)
                {
                    neighborA = GetLiquidCornerHeight(nx, y, nz, 0, 1, resource.LiquidId);
                    neighborB = GetLiquidCornerHeight(nx, y, nz, 1, 1, resource.LiquidId);
                }
                break;

            case FaceDirection.South:
                currentA = GetLiquidCornerHeight(x, y, z, 0, 1, resource.LiquidId);
                currentB = GetLiquidCornerHeight(x, y, z, 1, 1, resource.LiquidId);
                if (sameLiquid)
                {
                    neighborA = GetLiquidCornerHeight(nx, y, nz, 0, 0, resource.LiquidId);
                    neighborB = GetLiquidCornerHeight(nx, y, nz, 1, 0, resource.LiquidId);
                }
                break;

            case FaceDirection.West:
                currentA = GetLiquidCornerHeight(x, y, z, 0, 1, resource.LiquidId);
                currentB = GetLiquidCornerHeight(x, y, z, 0, 0, resource.LiquidId);
                if (sameLiquid)
                {
                    neighborA = GetLiquidCornerHeight(nx, y, nz, 1, 1, resource.LiquidId);
                    neighborB = GetLiquidCornerHeight(nx, y, nz, 1, 0, resource.LiquidId);
                }
                break;

            default: // East
                currentA = GetLiquidCornerHeight(x, y, z, 1, 0, resource.LiquidId);
                currentB = GetLiquidCornerHeight(x, y, z, 1, 1, resource.LiquidId);
                if (sameLiquid)
                {
                    neighborA = GetLiquidCornerHeight(nx, y, nz, 0, 0, resource.LiquidId);
                    neighborB = GetLiquidCornerHeight(nx, y, nz, 0, 1, resource.LiquidId);
                }
                break;
        }

        if (currentA <= neighborA + 0.001f &&
            currentB <= neighborB + 0.001f)
            return;

        Vector3[] vertices;

        switch (face)
        {
            case FaceDirection.North:
                vertices = new Vector3[]
                {
                    new Vector3(x,     y + neighborA, z),
                    new Vector3(x + 1, y + neighborB, z),
                    new Vector3(x + 1, y + currentB, z),
                    new Vector3(x,     y + currentA, z)
                };
                break;

            case FaceDirection.South:
                vertices = new Vector3[]
                {
                    new Vector3(x + 1, y + neighborB, z + 1),
                    new Vector3(x,     y + neighborA, z + 1),
                    new Vector3(x,     y + currentA, z + 1),
                    new Vector3(x + 1, y + currentB, z + 1)
                };
                break;

            case FaceDirection.West:
                vertices = new Vector3[]
                {
                    new Vector3(x, y + neighborA, z + 1),
                    new Vector3(x, y + neighborB, z),
                    new Vector3(x, y + currentB, z),
                    new Vector3(x, y + currentA, z + 1)
                };
                break;

            default: // East
                vertices = new Vector3[]
                {
                    new Vector3(x + 1, y + neighborA, z),
                    new Vector3(x + 1, y + neighborB, z + 1),
                    new Vector3(x + 1, y + currentB, z + 1),
                    new Vector3(x + 1, y + currentA, z)
                };
                break;
        }

        AddQuad(
            GetOrCreateSurface(surfaces, resource.TextureSide),
            vertices
        );
    }

    private bool IsSameLiquid(BlockState state, string liquidId)
    {
        if (state.IsAir()) return false;
        BlockResource other = BlockRegistry.Instance.GetBlock(state.BlockId);
        return other != null && other.IsLiquid && other.LiquidId == liquidId;
    }

    private bool ShouldDrawFace(
    int nx,
    int ny,
    int nz,
    bool currentIsTransparent)
{
    BlockState neighbor;
    if (!IsInBounds(nx, ny, nz))
    {
        if (_chunkManager == null)
            return true;

        Vector3I neighborWorldPosition = new Vector3I(
            ChunkPosition.X * SIZE + nx,
            ChunkPosition.Y * HEIGHT + ny,
            ChunkPosition.Z * SIZE + nz
        );

        neighbor = _chunkManager.GetBlockAtWorld(neighborWorldPosition);

        // If the adjacent chunk has not streamed in yet, keep the boundary
        // face for now; it will be culled when that neighbor is available.
        if (neighbor.IsAir())
            return true;
    }
    else
    {
        neighbor = _blocks[nx, ny, nz];
    }

    if (neighbor.IsAir())
        return true;

    BlockResource neighborResource =
        BlockRegistry.Instance.GetBlock(
            neighbor.BlockId
        );

    if (neighborResource == null)
        return true;

    if (neighborResource.IsTransparent &&
        !currentIsTransparent)
        return true;

    // A thin sand/gravel/snow layer cannot occlude the full face of
    // the neighboring cube. Keep that face so the wall behind the layer
    // remains sealed instead of exposing the world through the height gap.
    if (IsLayeredGroundBlock(neighbor) &&
        neighbor.LayerHeight > 0 && neighbor.LayerHeight < 16)
        return true;

    // Custom shapes such as Twig, Tiny Log,
    // and Small Log are solid for gameplay,
    // but they are NOT full 16x16x16 cubes.
    //
    // Therefore they must not completely hide
    // the face of the block next to them.
    if (neighborResource.IsCustomShape)
        return true;

    if (!neighbor.IsFullBlock())
        return true;

    return false;
}
    private Vector3[] GetFaceVertices(
        float x,
        float y,
        float z,
        FaceDirection dir,
        float size)
    {
        float s = size;

        return dir switch
        {
            FaceDirection.Top =>
                new Vector3[]
                {
                    new Vector3(
                        x,
                        y + s,
                        z
                    ),
                    new Vector3(
                        x + s,
                        y + s,
                        z
                    ),
                    new Vector3(
                        x + s,
                        y + s,
                        z + s
                    ),
                    new Vector3(
                        x,
                        y + s,
                        z + s
                    )
                },

            FaceDirection.Bottom =>
                new Vector3[]
                {
                    new Vector3(
                        x,
                        y,
                        z + s
                    ),
                    new Vector3(
                        x + s,
                        y,
                        z + s
                    ),
                    new Vector3(
                        x + s,
                        y,
                        z
                    ),
                    new Vector3(
                        x,
                        y,
                        z
                    )
                },

            FaceDirection.North =>
                new Vector3[]
                {
                    new Vector3(
                        x,
                        y,
                        z
                    ),
                    new Vector3(
                        x + s,
                        y,
                        z
                    ),
                    new Vector3(
                        x + s,
                        y + s,
                        z
                    ),
                    new Vector3(
                        x,
                        y + s,
                        z
                    )
                },

            FaceDirection.South =>
                new Vector3[]
                {
                    new Vector3(
                        x + s,
                        y,
                        z + s
                    ),
                    new Vector3(
                        x,
                        y,
                        z + s
                    ),
                    new Vector3(
                        x,
                        y + s,
                        z + s
                    ),
                    new Vector3(
                        x + s,
                        y + s,
                        z + s
                    )
                },

            FaceDirection.East =>
                new Vector3[]
                {
                    new Vector3(
                        x + s,
                        y,
                        z
                    ),
                    new Vector3(
                        x + s,
                        y,
                        z + s
                    ),
                    new Vector3(
                        x + s,
                        y + s,
                        z + s
                    ),
                    new Vector3(
                        x + s,
                        y + s,
                        z
                    )
                },

            FaceDirection.West =>
                new Vector3[]
                {
                    new Vector3(
                        x,
                        y,
                        z + s
                    ),
                    new Vector3(
                        x,
                        y,
                        z
                    ),
                    new Vector3(
                        x,
                        y + s,
                        z
                    ),
                    new Vector3(
                        x,
                        y + s,
                        z + s
                    )
                },

            _ => new Vector3[4]
        };
    }

    private void AddQuad(
        SurfaceTool surface,
        Vector3[] verts,
        int uvRotation = 0,
        bool flipU = false)
    {
        Vector2[] uvs =
        new Vector2[]
        {
            new Vector2(0, 1),
            new Vector2(1, 1),
            new Vector2(1, 0),
            new Vector2(0, 0)
        };

        int turns = ((uvRotation % 4) + 4) % 4;
        for (int i = 0; i < uvs.Length; i++)
        {
            for (int turn = 0; turn < turns; turn++)
                uvs[i] = new Vector2(uvs[i].Y, 1f - uvs[i].X);

            if (flipU)
                uvs[i] = new Vector2(1f - uvs[i].X, uvs[i].Y);
        }

        surface.SetUV(uvs[0]);
        surface.AddVertex(verts[0]);

        surface.SetUV(uvs[1]);
        surface.AddVertex(verts[1]);

        surface.SetUV(uvs[2]);
        surface.AddVertex(verts[2]);

        surface.SetUV(uvs[0]);
        surface.AddVertex(verts[0]);

        surface.SetUV(uvs[2]);
        surface.AddVertex(verts[2]);

        surface.SetUV(uvs[3]);
        surface.AddVertex(verts[3]);
    }
private void AddQuadUV(
    SurfaceTool surface,
    Vector3[] verts,
    float uMin,
    float uMax,
    float vMin,
    float vMax,
    bool flipU = false,
    bool flipV = false,
    bool rotateUV90 = false)
{
    Vector2[] uvs =
    {
        new Vector2(uMin, vMax),
        new Vector2(uMax, vMax),
        new Vector2(uMax, vMin),
        new Vector2(uMin, vMin)
    };

    if (rotateUV90)
    {
        float uRange = uMax - uMin;
        float vRange = vMax - vMin;
        for (int i = 0; i < uvs.Length; i++)
        {
            float normalizedU = (uvs[i].X - uMin) / uRange;
            float normalizedV = (uvs[i].Y - vMin) / vRange;
            uvs[i] = new Vector2(
                uMin + normalizedV * uRange,
                vMin + normalizedU * vRange);
        }
    }

    if (flipU || flipV)
    {
        for (int i = 0; i < uvs.Length; i++)
        {
            float u = flipU ? uMin + uMax - uvs[i].X : uvs[i].X;
            float v = flipV ? vMin + vMax - uvs[i].Y : uvs[i].Y;
            uvs[i] = new Vector2(u, v);
        }
    }

    surface.SetUV(uvs[0]);
    surface.AddVertex(verts[0]);

    surface.SetUV(uvs[1]);
    surface.AddVertex(verts[1]);

    surface.SetUV(uvs[2]);
    surface.AddVertex(verts[2]);

    surface.SetUV(uvs[0]);
    surface.AddVertex(verts[0]);

    surface.SetUV(uvs[2]);
    surface.AddVertex(verts[2]);

    surface.SetUV(uvs[3]);
    surface.AddVertex(verts[3]);
}

    public void ExplodeAtWorld(
        Vector3I center,
        int radius = 3)
    {
        if (_chunkManager == null)
        {
            GD.PrintErr(
                "[Bomb] ChunkManager reference is null."
            );

            return;
        }

        int radiusSquared =
            radius * radius;

        for (
            int x = center.X - radius;
            x <= center.X + radius;
            x++)
        {
            for (
                int y = center.Y - radius;
                y <= center.Y + radius;
                y++)
            {
                for (
                    int z = center.Z - radius;
                    z <= center.Z + radius;
                    z++)
                {
                    int dx =
                        x - center.X;

                    int dy =
                        y - center.Y;

                    int dz =
                        z - center.Z;

                    if (
                        (dx * dx) +
                        (dy * dy) +
                        (dz * dz)
                        > radiusSquared)
                    {
                        continue;
                    }

                    Vector3I worldPos =
                        new Vector3I(
                            x,
                            y,
                            z
                        );

                    BlockState block =
                        _chunkManager.GetBlockAtWorld(
                            worldPos
                        );

                    if (block.IsAir())
                        continue;

                    if (block.BlockId ==
                        "bedrock")
                        continue;

                    _chunkManager.SetBlockAtWorld(
                        worldPos,
                        BlockState.Air
                    );
                }
            }
        }
    }
}