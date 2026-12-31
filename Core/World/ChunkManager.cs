using Godot;
using System;
using System.Collections.Generic;
using System.Globalization;
using System.Diagnostics;

public enum WorldGenType { Normal, Flat, SkyIslands, OneBlock, ChunkTest9x9 }
public enum WorldGenTheme { Normal, OnlyForest, OnlyDesert }

public partial class ChunkManager : Node3D
{
    public static ChunkManager Instance { get; private set; }
    [Export] public int RenderDistance { get; set; } = 7;
    [Export] public int VerticalRenderDistance { get; set; } = 8; // covers +/-8 chunks (+/-128 blocks) around the player - enough to see from ground level up through the sky island band (~Y230) when standing near sea level, without loading the full 18-layer world height at all times
    [Export] public int Seed { get; set; } = 777;

    // Set from the active world's save data in _Ready(), before noise is configured.
    // Defaults here only matter if you run this scene directly without going through the menu.
    public WorldGenType WorldType { get; set; } = WorldGenType.Normal;
    public WorldGenTheme WorldTheme { get; set; } = WorldGenTheme.Normal;
    private TreeGrowth _treeGrowth;
    private LiquidManager _liquidManager;
    private bool IsNormalTerrainWorld => WorldType == WorldGenType.Normal || WorldType == WorldGenType.ChunkTest9x9;

    // ---- FLAT WORLD SETTINGS ----
    [ExportGroup("Flat World")]
    // Flat world is a fixed 8-block stack: bedrock at Y0, then deep rock,
    // denser rock, normal stone, soft rock, two dirt layers, and grass at Y7.
    [Export] public int FlatGroundHeight = 7;

    // ---- ONE BLOCK WORLD SETTINGS ----
    // One Block is a single grass block at the world floor (Y0), at X0/Z0.
    // It has no bedrock; the player spawns directly above it.
    [Export] public int OneBlockHeight = 0;

    // ---- CAVE SETTINGS ----
    // How caves work: two noise fields are sampled at every underground
    // block. Where BOTH fields land close to zero at the same time, that
    // spot gets carved into air. Because it's an intersection of two wavy
    // fields instead of one, the carved-out shape comes out as winding,
    // branching tunnels instead of blobby round caverns - which is the
    // classic beta 1.7.3 "worm cave" look.
    [ExportGroup("Caves")]
    [Export] public int CaveMinY = 5;      // caves won't generate below this Y (keeps a solid floor near bedrock)
    [Export] public int CaveMaxY = 150;    // caves won't generate above this Y
    [Export] public float CaveThreshold = 0.12f; // tunnel width - higher = fatter tunnels, lower = thinner. Keep this modest for a beta-accurate look; big values start looking like open caverns instead of worm tunnels.

    public bool IsInitialLoadComplete { get; private set; } = false;
    public int InitialLoadTargetCount { get; private set; }
    public int InitialLoadedChunkCount => Mathf.Max(0, InitialLoadTargetCount - _initialChunksPending.Count);
    public int LoadedChunkCount => _chunks.Count;
    public int PendingChunkCount => Mathf.Max(0, _chunksToLoad.Count - _chunkLoadQueueIndex) + (_activeChunkGeneration != null ? 1 : 0);
    public float LastChunkLoadMilliseconds { get; private set; }
    public float AverageChunkLoadMilliseconds =>
        _chunkLoadSampleCount > 0
            ? (float)(_chunkLoadTimeTotalMilliseconds / _chunkLoadSampleCount)
            : 0f;

    private double _chunkLoadTimeTotalMilliseconds;
    private int _chunkLoadSampleCount;
[Signal] public delegate void WorldReadyEventHandler();

    private Dictionary<Vector3I, Chunk> _chunks = new();
    // Dirty neighbor meshes are rebuilt gradually instead of all six
    // neighbors rebuilding together on the frame a chunk appears.
    private readonly Queue<Chunk> _urgentChunkMeshRebuildQueue = new();
    private readonly HashSet<Chunk> _urgentChunkMeshRebuildSet = new();
    private readonly Queue<Chunk> _chunkMeshRebuildQueue = new();
    private readonly HashSet<Chunk> _chunkMeshRebuildSet = new();

    // Only active fire/campfire cells are simulated; we never scan every
    // voxel in every loaded chunk looking for them.
    private readonly HashSet<Vector3I> _activeFirePositions = new();
    private readonly HashSet<Vector3I> _activeCampfirePositions = new();
    private readonly Dictionary<Vector3I, int> _fireAges = new();
    private float _fireTickAccumulator;
    private float _campfireCookAccumulator;
    private const float FireSpreadTickSeconds = 2.25f;
    private const float CampfireCookTickSeconds = 1.0f;
    // Guaranteed-air chunks are tracked as coordinates only. This avoids
    // allocating thousands of empty Chunk nodes, voxel arrays, meshes and
    // collision bodies while exploring normal/flat/one-block worlds.
    private HashSet<Vector3I> _knownEmptyChunks = new();
    private List<Vector3I> _chunksToLoad = new();
    private HashSet<Vector3I> _chunksToLoadSet = new();
    private readonly HashSet<Vector3I> _initialChunksPending = new();
    private int _chunkLoadQueueIndex = 0;

    // Chunk voxel generation is advanced a few columns at a time. This keeps
    // the expensive noise/terrain work from monopolizing a single frame.
    private sealed class ChunkGenerationJob
    {
        public Vector3I Position;
        public Chunk Chunk;
        public IEnumerator<bool> Steps;
        public double WorkMilliseconds;
    }

    private ChunkGenerationJob _activeChunkGeneration;
    private Vector3I _lastPlayerChunk = new Vector3I(999, 999, 999);
    private Node3D _player;

    private const int ChunkTestHorizontalRadius = 4; // radius 4 = a fixed 9x9 chunk test area
    private const int InitialLoadHorizontalRadius = 2;
    private const int InitialLoadVerticalRadius = 1;
    private const int SimulationHorizontalRadius = 4;
    private const int SimulationVerticalRadius = 2;

    // How much time (in milliseconds) LoadChunk work is allowed to eat per
    // frame, instead of a flat "load N chunks" count. A flat count either
    // stutters on expensive chunks (lots of cave/ore/tree work) or wastes
    // time on cheap ones (mostly air). A time budget adapts to both and to
    // whatever machine it's running on.
    private const double ChunkMsBudgetStreaming = 6.0;   // per frame once the world is already loaded and the player is just walking around
    private const double ChunkMsBudgetInitial   = 40.0;  // per frame during the initial load screen - higher because there's a loading screen covering it anyway

    private const int WaterLevel = 100;
    private const int MaxOceanDepthBelowSeaLevel = 20; // keep deep caves dry instead of flooding them with ocean water

    // All playable world types share a 64x64 chunk torus (1024x1024 blocks).
    // Vertical world limits remain unchanged: bedrock below and the existing
    // world-height cap above. A narrow seam blend keeps terrain noise periodic
    // without changing the established terrain shape across most of the map.
    private static int WorldChunkCount = 64;
    private static int WorldBlockSize => WorldChunkCount * Chunk.SIZE;
    private static int WorldHalfBlockSize => WorldBlockSize / 2;
    private const float WorldSeamBlendWidth = 64f; // blend terrain noise over the final four chunks before each horizontal seam

    private FastNoiseLite _lowNoise = new FastNoiseLite();
    private FastNoiseLite _highNoise = new FastNoiseLite();
    private FastNoiseLite _selectorNoise = new FastNoiseLite();
    private FastNoiseLite _depthNoise = new FastNoiseLite(); // beta-style per-column heightmap ("Depth" noise) - decides how much this column's general ground level rises/dips from WaterLevel
    private FastNoiseLite _mountainAreaNoise = new FastNoiseLite(); // large, slow-moving regions that decide Alpha Mountains (normal) vs Beta Mountains (amplified) areas

    private FastNoiseLite _biomeTemp = new FastNoiseLite();
    private FastNoiseLite _biomeHumid = new FastNoiseLite();

    // Biome selection is intentionally independent from the terrain-shape
    // noise. Region noise chooses Plains/Forest/Desert; variant noise reserves
    // three future micro-biome zones inside each major biome.
    private FastNoiseLite _biomeRegionNoise = new FastNoiseLite();
    private FastNoiseLite _biomeVariantNoise = new FastNoiseLite();

    private FastNoiseLite _oreNoise = new FastNoiseLite();
    private FastNoiseLite _outcropNoise = new FastNoiseLite();
    // Broad, flattened 3D noise forms deterministic clay deposits across
    // beaches and shallow ocean floors. Horizontal sampling is deliberately
    // low-frequency so deposits can reach roughly twice vanilla Minecraft's
    // typical patch footprint.
    private FastNoiseLite _clayVeinNoise = new FastNoiseLite();
    // 3D noise creates connected, irregular gravel pockets throughout the underground rock strata.
    private FastNoiseLite _gravelVeinNoise = new FastNoiseLite();
    // Separate seeded field for coal ore pockets, rendered/dropped through the existing ore overlay system.
    private FastNoiseLite _coalVeinNoise = new FastNoiseLite();
    // Independent copper deposits use the same split-overlay system as coal.
    private FastNoiseLite _copperVeinNoise = new FastNoiseLite();
    private FastNoiseLite _cliffNoise = new FastNoiseLite();
    private FastNoiseLite _overhangNoise = new FastNoiseLite();
    private FastNoiseLite _skyIslandNoise = new FastNoiseLite();
    private FastNoiseLite _skyIslandSelector = new FastNoiseLite();

    private FastNoiseLite _caveNoiseA = new FastNoiseLite();
    private FastNoiseLite _caveNoiseB = new FastNoiseLite();
    private FastNoiseLite _caveRadiusNoise = new FastNoiseLite(); // makes tunnel width drift wider/narrower along their length, like a worm's radius changing as it burrows

    // ---- TOPSOIL (SOIL LEVELS) ----
    // How thick the dirt layer is under grass/sand before it turns to
    // stone. Real terrain doesn't have a flat slab of dirt everywhere -
    // this varies it per-column between MinTopsoilDepth and
    // MaxTopsoilDepth using slow-moving noise, the same way Minecraft's
    // classic 3-5 block dirt layer works.
    [ExportGroup("Soil")]
    [Export] public int MinTopsoilDepth = 3;
    [Export] public int MaxTopsoilDepth = 5;
    private FastNoiseLite _topsoilNoise = new FastNoiseLite();

    // ---- GEOLOGY LAYERS ("crust" bands) ----
    // Everything below the topsoil that ISN'T caught by the ore/gravel/
    // rock/dirt-patch systems (see GetUndergroundBlock) used to just fall
    // back to plain "stone" no matter how deep you dug. This splits that
    // fallback into bands instead, one per VERTICAL CHUNK ROW (16 blocks),
    // so digging down actually feels like passing through different
    // layers of earth. Bedrock (worldY 0-3) is untouched - this system
    // only ever kicks in above it.
    //
    // Layers[0] is the band just above bedrock, Layers[1] is the chunk
    // row above that, and so on going up. If the world reaches higher
    // than you've defined layers for, the topmost defined entry just
    // repeats - so you don't have to fill in every row all the way to the
    // surface, just as many as you care to differentiate.
    //
    // Each entry (see GeologyLayerDef.cs) can list 1-3 BlockIds. With 2-3,
    // that band generates as big blobby PATCHES mixing them together
    // (e.g. one band that's a mix of sand/clay/gravel), not scattered
    // per-block noise.
    //
    // BlockWeights (optional, see GeologyLayerDef.cs) lets you make a
    // layer's mix uneven instead of a straight split - e.g. {50,25,25}.
    // Left empty below for now (even split) - add weights per-layer
    // whenever you want to play with that.
    [ExportGroup("Geology Layers")]
    [Export] public Godot.Collections.Array<GeologyLayerDef> Layers = new Godot.Collections.Array<GeologyLayerDef>
    {
        new GeologyLayerDef { LayerName = "Deepstone",    BlockOptions = new string[] { "deep_stone" } },
        new GeologyLayerDef { LayerName = "Denser Stone", BlockOptions = new string[] { "denser_stone" } },
        new GeologyLayerDef { LayerName = "Stone",        BlockOptions = new string[] { "stone" } },
        new GeologyLayerDef { LayerName = "Soft Stone",   BlockOptions = new string[] { "soft_stone" } },
    };
    private FastNoiseLite _geologyPatchNoise = new FastNoiseLite(); // shared across all layers; each layer's own PatchScale + a per-layer coordinate offset keep them from all patching in lockstep

    // ---- COLUMN CACHES ----
    // GetSurfaceHeight() and GetTopsoilDepth() both scan/sample per (X,Z)
    // world column. Without caching, every vertical chunk stacked in the
    // same column (there can be 15+ of them) redoes that same work from
    // scratch. These caches remember the result per column while at least
    // one chunk in that column is loaded, and get cleaned up (via
    // _columnRefCount) once the last chunk in a column unloads, so they
    // don't grow forever as the player explores.
    private Dictionary<Vector2I, int> _surfaceHeightCache = new();
    private Dictionary<Vector2I, int> _topsoilDepthCache = new();
    private Dictionary<Vector2I, int> _columnRefCount = new();

    // Normal terrain uses several 2D noise values that are constant for
    // every Y position in a world column. Cache them once instead of
    // resampling them for every voxel in every vertical chunk.
    private struct NormalColumnNoise
    {
        public float DepthSample;
        public float MountainAreaSample;
        public float BiomeTemp;
        public float BiomeHumidity;
    }

    private Dictionary<Vector2I, NormalColumnNoise> _normalColumnNoiseCache = new();

    public override void _Ready()
    {
        Instance = this;

        // Apply the player's saved graphics preference before the first
        // chunk window is calculated. SettingsManager is an autoload.
        if (SettingsManager.Instance != null)
            RenderDistance = SettingsManager.Instance.RenderDistance;
        // Pull this world's settings from its save data before noise gets configured below.
        // Falls back to the [Export] defaults above if there's no active world (e.g. running
        // this scene directly instead of going through the main menu).
        var activeWorld = SaveManager.Instance?.LoadWorldMeta(SaveManager.Instance.ActiveWorldId);
        if (activeWorld != null)
        {
            Seed = unchecked((int)activeWorld.Seed);
            WorldType = ParseWorldType(activeWorld.Type);
            WorldTheme = ParseWorldTheme(activeWorld.Theme);
            WorldChunkCount = activeWorld.SizeChunks is 8 or 16 or 32 or 64 or 128 or 256
                ? activeWorld.SizeChunks
                : 64;
            GD.Print($"Loaded world '{activeWorld.DisplayName}' — seed {Seed}, type {WorldType}, theme {WorldTheme}, size {WorldChunkCount} chunks");
        }
        else
        {
            GD.Print("No active world found — using default Seed/WorldType.");
        }

        _lowNoise.NoiseType = FastNoiseLite.NoiseTypeEnum.Perlin;
        _lowNoise.FractalType = FastNoiseLite.FractalTypeEnum.Fbm;
        _lowNoise.FractalOctaves = 6;
        _lowNoise.FractalLacunarity = 2.0f;
        _lowNoise.FractalGain = 0.5f;
        _lowNoise.Frequency = 0.010f;
        _lowNoise.Seed = Seed;

        _highNoise.NoiseType = FastNoiseLite.NoiseTypeEnum.Perlin;
        _highNoise.FractalType = FastNoiseLite.FractalTypeEnum.Fbm;
        _highNoise.FractalOctaves = 6;
        _highNoise.FractalLacunarity = 2.3f;
        _highNoise.FractalGain = 0.55f;
        _highNoise.Frequency = 0.018f;
        _highNoise.Seed = Seed + 1;

        _cliffNoise.NoiseType = FastNoiseLite.NoiseTypeEnum.Perlin;
        _cliffNoise.Frequency = 0.025f;
        _cliffNoise.Seed = Seed + 3;

        _overhangNoise.NoiseType = FastNoiseLite.NoiseTypeEnum.Perlin;
        _overhangNoise.FractalType = FastNoiseLite.FractalTypeEnum.Fbm;
        _overhangNoise.FractalOctaves = 4; // was 3 - extra octave adds chunkier detail to match the strengthened overhangs in GetNormalDensity
        _overhangNoise.Frequency = 0.026f; // was 0.022f
        _overhangNoise.Seed = Seed + 4;

        _skyIslandNoise.NoiseType = FastNoiseLite.NoiseTypeEnum.Perlin;
        _skyIslandNoise.FractalType = FastNoiseLite.FractalTypeEnum.Fbm;
        _skyIslandNoise.FractalOctaves = 4;
        _skyIslandNoise.FractalLacunarity = 2.1f;
        _skyIslandNoise.FractalGain = 0.5f;
        _skyIslandNoise.Frequency = 0.016f;
        _skyIslandNoise.Seed = Seed + 5;

        _skyIslandSelector.NoiseType = FastNoiseLite.NoiseTypeEnum.Perlin;
        _skyIslandSelector.Frequency = 0.006f;
        _skyIslandSelector.Seed = Seed + 6;

        _selectorNoise.NoiseType = FastNoiseLite.NoiseTypeEnum.Perlin;
        _selectorNoise.FractalType = FastNoiseLite.FractalTypeEnum.Fbm;
        _selectorNoise.FractalOctaves = 2;
        _selectorNoise.Frequency = 0.008f; // was 0.002f - now sampled in 3D (beta's "Main" noise varies with Y too, not just per-column), so frequency bumped to still give reasonably-sized rocky/smooth patches instead of one giant blob per column
        _selectorNoise.Seed = Seed + 2;

        _depthNoise.NoiseType = FastNoiseLite.NoiseTypeEnum.Perlin;
        _depthNoise.FractalType = FastNoiseLite.FractalTypeEnum.Fbm;
        _depthNoise.FractalOctaves = 3;
        _depthNoise.Frequency = 0.003f; // slow - big, gentle regions of "generally higher" or "generally lower" ground, like beta's Depth noise
        _depthNoise.Seed = Seed + 7;

        _mountainAreaNoise.NoiseType = FastNoiseLite.NoiseTypeEnum.Perlin;
        _mountainAreaNoise.FractalType = FastNoiseLite.FractalTypeEnum.Fbm;
        _mountainAreaNoise.FractalOctaves = 2;
        _mountainAreaNoise.Frequency = 0.0012f; // very slow - large, sprawling regions (hundreds of blocks across) so Beta Mountains areas read as a whole distinct mountain range, not scattered patches
        _mountainAreaNoise.Seed = Seed + 27;

        _biomeTemp.NoiseType = FastNoiseLite.NoiseTypeEnum.Perlin;
        _biomeTemp.Seed = 77777;
        _biomeTemp.Frequency = 0.006f; // was 0.004f - smaller biome regions, so you hit a new one sooner instead of walking through one huge stretch

        _biomeHumid.NoiseType = FastNoiseLite.NoiseTypeEnum.Perlin;
        _biomeHumid.Seed = 88888;
        _biomeHumid.Frequency = 0.006f; // legacy climate field retained for terrain character/species selection

        _biomeRegionNoise.NoiseType = FastNoiseLite.NoiseTypeEnum.Perlin;
        _biomeRegionNoise.FractalType = FastNoiseLite.FractalTypeEnum.Fbm;
        _biomeRegionNoise.FractalOctaves = 2;
        _biomeRegionNoise.Frequency = 0.0022f;
        _biomeRegionNoise.Seed = Seed + 31;

        _biomeVariantNoise.NoiseType = FastNoiseLite.NoiseTypeEnum.Perlin;
        _biomeVariantNoise.Frequency = 0.008f;
        _biomeVariantNoise.Seed = Seed + 32;

        // NOTE: despite the name, _oreNoise is used for bedrock roughness
        // below, not ore veins - left as-is, unrelated to the ore rework.
        _oreNoise.NoiseType = FastNoiseLite.NoiseTypeEnum.Perlin;
        _oreNoise.Seed = 55555;
        _oreNoise.Frequency = 0.1f;

        _outcropNoise.NoiseType = FastNoiseLite.NoiseTypeEnum.Perlin;
        _outcropNoise.Seed = 54321;
        _outcropNoise.Frequency = 0.05f;

        _clayVeinNoise.NoiseType = FastNoiseLite.NoiseTypeEnum.Perlin;
        _clayVeinNoise.FractalType = FastNoiseLite.FractalTypeEnum.Fbm;
        _clayVeinNoise.FractalOctaves = 2;
        _clayVeinNoise.Frequency = 1.0f;
        _clayVeinNoise.Seed = Seed + 41;

        _gravelVeinNoise.NoiseType = FastNoiseLite.NoiseTypeEnum.Perlin;
        _gravelVeinNoise.FractalType = FastNoiseLite.FractalTypeEnum.Fbm;
        _gravelVeinNoise.FractalOctaves = 2;
        _gravelVeinNoise.Frequency = 1.0f;
        _gravelVeinNoise.Seed = Seed + 42;

        _coalVeinNoise.NoiseType = FastNoiseLite.NoiseTypeEnum.Perlin;
        _coalVeinNoise.FractalType = FastNoiseLite.FractalTypeEnum.Fbm;
        _coalVeinNoise.FractalOctaves = 2;
        _coalVeinNoise.Frequency = 1.0f;
        _coalVeinNoise.Seed = Seed + 43;

        _copperVeinNoise.NoiseType = FastNoiseLite.NoiseTypeEnum.Perlin;
        _copperVeinNoise.FractalType = FastNoiseLite.FractalTypeEnum.Fbm;
        _copperVeinNoise.FractalOctaves = 2;
        _copperVeinNoise.Frequency = 1.0f;
        _copperVeinNoise.Seed = Seed + 44;

        // Caves: two independent fields, medium-low frequency + a couple
        // of octaves so tunnels bend and branch instead of running dead
        // straight.
        _caveNoiseA.NoiseType = FastNoiseLite.NoiseTypeEnum.Perlin;
        _caveNoiseA.FractalType = FastNoiseLite.FractalTypeEnum.Fbm;
        _caveNoiseA.FractalOctaves = 2;
        _caveNoiseA.Frequency = 0.035f; // low-ish = tunnels wind and bend gradually rather than looking noisy/jittery
        _caveNoiseA.Seed = Seed + 10;

        _caveNoiseB.NoiseType = FastNoiseLite.NoiseTypeEnum.Perlin;
        _caveNoiseB.FractalType = FastNoiseLite.FractalTypeEnum.Fbm;
        _caveNoiseB.FractalOctaves = 2;
        _caveNoiseB.Frequency = 0.035f;
        _caveNoiseB.Seed = Seed + 11;

        // Slow-moving noise that gently widens/narrows the tunnels as they
        // travel, similar to how a real worm-carved tunnel isn't a perfectly
        // uniform tube the whole way.
        _caveRadiusNoise.NoiseType = FastNoiseLite.NoiseTypeEnum.Perlin;
        _caveRadiusNoise.Frequency = 0.01f;
        _caveRadiusNoise.Seed = Seed + 12;

        // Low frequency so the dirt layer thickness drifts gently over a
        // wide area instead of flickering block-to-block between columns.
        _topsoilNoise.NoiseType = FastNoiseLite.NoiseTypeEnum.Perlin;
        _topsoilNoise.Frequency = 0.04f;
        _topsoilNoise.Seed = Seed + 27;

        // Frequency left at 1.0 on purpose - each GeologyLayerDef's own
        // PatchScale multiplies the sampled coordinates directly (see
        // GetGeologyLayerBlockId), so this instance shouldn't also be
        // applying its own frequency on top of that.
        _geologyPatchNoise.NoiseType = FastNoiseLite.NoiseTypeEnum.Perlin;
        _geologyPatchNoise.FractalType = FastNoiseLite.FractalTypeEnum.Fbm;
        _geologyPatchNoise.FractalOctaves = 2;
        _geologyPatchNoise.Frequency = 1.0f;
        _geologyPatchNoise.Seed = Seed + 28;

        var canvasLayer = new CanvasLayer();
        GetTree().Root.CallDeferred("add_child", canvasLayer);

        // Resolve the player and restore the saved position before the
        // first chunk request. This ensures the initial playable bubble is
        // generated around the actual saved location, not a temporary origin.
        // Resolve the actual Player node, not the imported lowercase
        // "player" mesh nested inside PlayerModel. Selecting that mesh
        // makes chunk streaming follow the model instead of the character.
        _player = FindWorldPlayer();

        if (_player != null)
        {
            // Restore the saved character position before the first chunk
            // request. New worlds start directly above the generated surface
            // instead of dropping the character from a fixed Y=120.
            Vector3? savedPosition = LoadPlayerPosition();
            _player.GlobalPosition = WorldType == WorldGenType.ChunkTest9x9
                ? new Vector3(8, 120, 8)
                : savedPosition ?? GetWorldSpawnPosition();
        }

        if (_player == null)
            GD.Print("ChunkManager: No player found");
        else
            GD.Print("ChunkManager: Player found");

        GD.Print("Calling UpdateChunks...");
        _liquidManager = new LiquidManager();
        _liquidManager.SetWorld(this);
        AddChild(_liquidManager);

        UpdateChunks();

        _treeGrowth = new TreeGrowth(this);

        VoxelPathfinder.IsSolidBlock = pos =>
{
    var block = GetBlockAtWorld(pos);
    if (block.IsAir()) return false;

    // A barricade with every plank removed keeps its visible timber frame,
    // but the opening is no longer an occupied cell for voxel pathfinding.
    if (BarricadeUtils.IsBarricade(block) &&
        BarricadeUtils.GetPlankCount(block) == 0)
        return false;

    var resource = BlockRegistry.Instance.GetBlock(block.BlockId);
    return resource == null || !resource.IsLiquid;
    
};
        SetProcess(true);
    }

    private Node3D FindWorldPlayer()
    {
        // The player root joins this group in Player._Ready(). Prefer it
        // over a recursive name lookup, which can accidentally select the
        // imported model node also named "player".
        Node grouped = GetTree().GetFirstNodeInGroup("player");
        if (grouped is Node3D groupedPlayer)
            return groupedPlayer;

        Node namedPlayer = GetTree().Root.FindChild("Player", true, false);
        if (namedPlayer is Player player)
            return player;

        // Last-resort type search for scenes whose root has a custom name.
        foreach (Node node in GetTree().Root.FindChildren("*", "CharacterBody3D", true, false))
        {
            if (node is Player typedPlayer)
                return typedPlayer;
        }

        return null;
    }

    public void RefreshChunksAroundPlayer()
    {
        if (_player == null || !GodotObject.IsInstanceValid(_player))
            _player = FindWorldPlayer();

        if (_player != null)
            UpdateChunks();
    }

    public void SetRenderDistance(int distance)
    {
        int clampedDistance = Mathf.Clamp(distance, 4, 20);
        if (RenderDistance == clampedDistance)
            return;

        RenderDistance = clampedDistance;
        RefreshChunksAroundPlayer();
    }

    private WorldGenType ParseWorldType(string type) => type switch
    {
        "Flat" => WorldGenType.Flat,
        "Sky Islands" => WorldGenType.SkyIslands,
        "One Block" => WorldGenType.OneBlock,
        "Chunk Test 9x9" => WorldGenType.ChunkTest9x9,
        "Chunk Test 3x3" => WorldGenType.ChunkTest9x9, // Existing 3x3 test saves now load the expanded 9x9 area.
        _ => WorldGenType.Normal
    };

    private WorldGenTheme ParseWorldTheme(string theme) => theme switch
    {
        "Only Forest" => WorldGenTheme.OnlyForest,
        "Only Desert" => WorldGenTheme.OnlyDesert,
        _ => WorldGenTheme.Normal
    };

    public override void _Process(double delta)
    {
        _liquidManager?.ProcessLiquidTick(delta);

        if (_player == null || !GodotObject.IsInstanceValid(_player))
        {
            _player = FindWorldPlayer();
            if (_player == null) return;
        }

        WrapPlayerAndWorldScene();

        ProcessFireAndCampfireTicks((float)delta);

        // Keep the chunk window centered on the player. New chunks are
        // prioritized by distance, so the player can keep moving while the
        // outer world streams in behind them.
        Vector3I currentPlayerChunk = WorldToChunk(_player.GlobalPosition);
        if (WorldType != WorldGenType.ChunkTest9x9 && currentPlayerChunk != _lastPlayerChunk)
            UpdateChunks();

        double msBudget = IsInitialLoadComplete ? ChunkMsBudgetStreaming : ChunkMsBudgetInitial;
        var frameTimer = Stopwatch.StartNew();

        // Neighbor/edit meshes share the same frame budget as terrain
        // generation, so they cannot stack on top of a full generation slice.
        ProcessChunkMeshRebuildQueue();

        while (frameTimer.Elapsed.TotalMilliseconds < msBudget)
        {
            if (_activeChunkGeneration == null)
            {
                if (_chunkLoadQueueIndex >= _chunksToLoad.Count)
                    break;

                Vector3I nextChunkPos = _chunksToLoad[_chunkLoadQueueIndex++];
                _chunksToLoadSet.Remove(nextChunkPos);

                int chunkBottomY = nextChunkPos.Y * Chunk.HEIGHT;
                int chunkTopY = (nextChunkPos.Y + 1) * Chunk.HEIGHT;
                if (chunkBottomY >= 288 || chunkTopY <= 0 ||
                    _chunks.ContainsKey(nextChunkPos))
                {
                    _initialChunksPending.Remove(nextChunkPos);
                    continue;
                }

                BeginChunkLoad(nextChunkPos);

                // Guaranteed-empty chunks complete immediately without a
                // voxel generation job. They still count toward initial load.
                if (_activeChunkGeneration == null)
                {
                    _initialChunksPending.Remove(nextChunkPos);
                    if (!IsInitialLoadComplete &&
                        _initialChunksPending.Count == 0 &&
                        _chunks.Count > 0)
                    {
                        IsInitialLoadComplete = true;
                        EmitSignal(SignalName.WorldReady);
                        GD.Print($"World spawn area ready! Loaded {_chunks.Count} chunks; background streaming continues.");
                        break;
                    }
                    continue;
                }
            }

            ChunkGenerationJob job = _activeChunkGeneration;
            var stepTimer = Stopwatch.StartNew();
            bool hasMoreSteps = job.Steps.MoveNext();
            stepTimer.Stop();
            job.WorkMilliseconds += stepTimer.Elapsed.TotalMilliseconds;

            if (hasMoreSteps)
                continue;

            job.Steps.Dispose();
            _activeChunkGeneration = null;

            var finalizeTimer = Stopwatch.StartNew();
            CompleteChunkLoad(job.Position, job.Chunk);
            finalizeTimer.Stop();
            job.WorkMilliseconds += finalizeTimer.Elapsed.TotalMilliseconds;

            LastChunkLoadMilliseconds = (float)job.WorkMilliseconds;
            _chunkLoadTimeTotalMilliseconds += LastChunkLoadMilliseconds;
            _chunkLoadSampleCount++;

            _initialChunksPending.Remove(job.Position);

            if (!IsInitialLoadComplete &&
                _initialChunksPending.Count == 0 &&
                _chunks.Count > 0)
            {
                IsInitialLoadComplete = true;
                EmitSignal(SignalName.WorldReady);
                GD.Print($"World spawn area ready! Loaded {_chunks.Count} chunks; background streaming continues.");
                break;
            }
        }

        // Advance an index instead of removing item zero (which shifts the
        // entire remaining list every time a chunk is loaded).
        if (_chunkLoadQueueIndex >= _chunksToLoad.Count)
        {
            _chunksToLoad.Clear();
            _chunkLoadQueueIndex = 0;
            _chunksToLoadSet.Clear();
        }
    }

    // Chunk/terrain data is keyed to the active world ONLY - the world's
    // blocks are shared ground truth for anyone in that world, not
    // character-specific. Falls back to "world1" if somehow no world is
    // active (e.g. running this scene directly without going through the
    // menu) so it doesn't throw.
    private string SaveDirectory
    {
        get
        {
            string worldId = SaveManager.Instance != null && !string.IsNullOrEmpty(SaveManager.Instance.ActiveWorldId)
                ? SaveManager.Instance.ActiveWorldId
                : "world1";
            return $"user://saves/worlds/{worldId}/chunks/";
        }
    }

    // Player-specific data (inventory, position) is keyed to BOTH the
    // active world AND the active character - so the same character
    // starts fresh in a different world, and two different characters in
    // the SAME world never see each other's inventory or position.
    private string PlayerSaveDirectory
    {
        get
        {
            string worldId = SaveManager.Instance != null && !string.IsNullOrEmpty(SaveManager.Instance.ActiveWorldId)
                ? SaveManager.Instance.ActiveWorldId
                : "world1";
            string characterId = SaveManager.Instance != null && !string.IsNullOrEmpty(SaveManager.Instance.ActiveCharacterId)
                ? SaveManager.Instance.ActiveCharacterId
                : "character1";
            return $"user://saves/worlds/{worldId}/players/{characterId}/";
        }
    }

    public IEnumerable<Vector3I> GetLoadedChunkPositions()
    {
        return _chunks.Keys;
    }

    public void SaveModifiedChunks()
    {
        DirAccess.MakeDirRecursiveAbsolute(SaveDirectory);

        int savedCount = 0;
        foreach (var kvp in _chunks)
        {
            if (SaveChunkModifications(kvp.Key, kvp.Value))
                savedCount++;
        }

        GD.Print($"Saved {savedCount} modified chunks");
    }

    // Streaming can unload chunks before the player manually saves or exits.
    // Persist each modified chunk before freeing it so re-enabled streaming
    // never discards player-built changes, crops, containers, or other edits.
    private bool SaveChunkModifications(Vector3I chunkPosition, Chunk chunk)
    {
        if (chunk == null)
            return false;

        var mods = chunk.GetModifications();
        if (mods == null || mods.Count == 0)
            return false;

        DirAccess.MakeDirRecursiveAbsolute(SaveDirectory);

        string fileName =
            $"{SaveDirectory}chunk_{chunkPosition.X}_{chunkPosition.Y}_{chunkPosition.Z}.json";

        var saveData = new Godot.Collections.Dictionary();

        foreach (var mod in mods)
        {
            string key = $"{mod.Key.X},{mod.Key.Y},{mod.Key.Z}";
            var savedFeatures = new Godot.Collections.Array();

            if (mod.Value.Features != null)
            {
                foreach (string feature in mod.Value.Features)
                    savedFeatures.Add(feature);
            }

            var blockData = new Godot.Collections.Dictionary
            {
                ["id"] = mod.Value.BlockId,
                ["mask"] = (int)mod.Value.BitMask,
                ["rotation"] = (int)mod.Value.Rotation,
                ["layer_height"] = (int)mod.Value.LayerHeight,
                ["liquid_level"] = (int)mod.Value.LiquidLevel,
                ["liquid_falling"] = mod.Value.LiquidFalling,
                ["liquid_source"] = mod.Value.LiquidSource,
                ["features"] = savedFeatures
            };

            saveData[key] = blockData;
        }

        using var file = FileAccess.Open(fileName, FileAccess.ModeFlags.Write);
        if (file == null)
        {
            GD.PrintErr($"Could not save modified chunk {chunkPosition}: {fileName}");
            return false;
        }

        file.StoreString(Json.Stringify(saveData));
        return true;
    }

    public void SaveInventory(Inventory inventory)
    {
        if (inventory == null || inventory.Slots == null)
            return;

        DirAccess.MakeDirRecursiveAbsolute(PlayerSaveDirectory);

        var slots = new Godot.Collections.Array();
        foreach (var slot in inventory.Slots)
        {
            var entry = new Godot.Collections.Dictionary();
            entry["id"] = slot.IsEmpty ? "" : slot.ItemId;
            entry["count"] = slot.IsEmpty ? 0 : slot.Count;
            entry["durability"] = slot.IsEmpty ? 0 : slot.CurrentDurability;
            entry["custom_name"] = slot.IsEmpty ? "" : slot.CustomName;
            entry["ammo_in_magazine"] = slot.IsEmpty ? 0 : slot.AmmoInMagazine;
            slots.Add(entry);
        }

        string json = Json.Stringify(slots);
        using var file = FileAccess.Open(PlayerSaveDirectory + "inventory.json", FileAccess.ModeFlags.Write);
        if (file == null)
        {
            GD.PrintErr("Could not save inventory: " + PlayerSaveDirectory + "inventory.json");
            return;
        }

        file.StoreString(json);
        GD.Print("Inventory saved (including tool durability).");
    }

    public void LoadInventory(Inventory inventory)
    {
        if (inventory == null || inventory.Slots == null)
            return;

        string path = PlayerSaveDirectory + "inventory.json";
        if (!FileAccess.FileExists(path)) return;

        using var file = FileAccess.Open(path, FileAccess.ModeFlags.Read);
        if (file == null)
            return;

        string json = file.GetAsText();
        var parsed = Json.ParseString(json).AsGodotArray();

        for (int i = 0; i < parsed.Count && i < inventory.Slots.Length; i++)
        {
            var entry = parsed[i].AsGodotDictionary();
            string id = entry.ContainsKey("id") ? (string)entry["id"] : "";
            int count = entry.ContainsKey("count") ? (int)entry["count"] : 0;

            if (string.IsNullOrEmpty(id) || count <= 0)
            {
                inventory.Slots[i].Clear();
            }
            else
            {
                inventory.Slots[i].ItemId = id;
                inventory.Slots[i].Count = count;
                inventory.Slots[i].CurrentDurability =
                    entry.ContainsKey("durability") ? (int)entry["durability"] : 0;
                inventory.Slots[i].CustomName =
                    entry.ContainsKey("custom_name") ? (string)entry["custom_name"] : "";
                inventory.Slots[i].AmmoInMagazine =
                    entry.ContainsKey("ammo_in_magazine") ? (int)entry["ammo_in_magazine"] : 0;
            }
        }

        GD.Print("Inventory loaded (including saved tool durability).");
    }

    public void SavePlayerUiState(
        CraftingPanel craftingPanel,
        EquipmentPanel equipmentPanel,
        Dictionary<int, BlockState> creativeBlockStateCopies = null,
        Dictionary<int, List<InventorySlot>> creativeContainerCopies = null)
    {
        DirAccess.MakeDirRecursiveAbsolute(PlayerSaveDirectory);
        var data = new Godot.Collections.Dictionary();
        data["crafting"] = craftingPanel?.GetSaveData() ?? new Godot.Collections.Dictionary();
        data["gear"] = equipmentPanel?.GetGearSaveData() ?? new Godot.Collections.Array();

        var savedStateCopies = new Godot.Collections.Array();
        if (creativeBlockStateCopies != null)
        {
            foreach (var pair in creativeBlockStateCopies)
            {
                BlockState state = pair.Value;
                var saved = new Godot.Collections.Dictionary
                {
                    ["slot"] = pair.Key,
                    ["id"] = state.BlockId ?? "",
                    ["mask"] = (int)state.BitMask,
                    ["rotation"] = (int)state.Rotation,
                    ["liquid_level"] = (int)state.LiquidLevel,
                    ["liquid_falling"] = state.LiquidFalling,
                    ["liquid_source"] = state.LiquidSource
                };
                var features = new Godot.Collections.Array();
                if (state.Features != null)
                {
                    foreach (string feature in state.Features)
                        features.Add(feature ?? "");
                }
                saved["features"] = features;
                savedStateCopies.Add(saved);
            }
        }
        data["creative_state_copies"] = savedStateCopies;

        var savedContainerCopies = new Godot.Collections.Array();
        if (creativeContainerCopies != null)
        {
            foreach (var pair in creativeContainerCopies)
            {
                var savedCopy = new Godot.Collections.Dictionary
                {
                    ["slot"] = pair.Key
                };
                var savedSlots = new Godot.Collections.Array();
                if (pair.Value != null)
                {
                    foreach (InventorySlot slot in pair.Value)
                    {
                        var savedSlot = new Godot.Collections.Dictionary
                        {
                            ["id"] = slot == null || slot.IsEmpty ? "" : slot.ItemId,
                            ["count"] = slot == null || slot.IsEmpty ? 0 : slot.Count,
                            ["durability"] = slot == null || slot.IsEmpty ? 0 : slot.CurrentDurability,
                            ["custom_name"] = slot == null || slot.IsEmpty ? "" : slot.CustomName,
                            ["ammo_in_magazine"] = slot == null || slot.IsEmpty ? 0 : slot.AmmoInMagazine
                        };
                        savedSlots.Add(savedSlot);
                    }
                }
                savedCopy["contents"] = savedSlots;
                savedContainerCopies.Add(savedCopy);
            }
        }
        data["creative_container_copies"] = savedContainerCopies;

        string path = PlayerSaveDirectory + "inventory_ui.json";
        using var file = FileAccess.Open(path, FileAccess.ModeFlags.Write);
        if (file == null)
        {
            GD.PrintErr("Could not save crafting/equipment contents: " + path);
            return;
        }
        file.StoreString(Json.Stringify(data));
        GD.Print("Crafting, equipment, and creative block-copy data saved.");
    }

    public void LoadPlayerUiState(
        CraftingPanel craftingPanel,
        EquipmentPanel equipmentPanel,
        Dictionary<int, BlockState> creativeBlockStateCopies = null,
        Dictionary<int, List<InventorySlot>> creativeContainerCopies = null)
    {
        creativeBlockStateCopies?.Clear();
        creativeContainerCopies?.Clear();

        string path = PlayerSaveDirectory + "inventory_ui.json";
        if (!FileAccess.FileExists(path)) return;
        using var file = FileAccess.Open(path, FileAccess.ModeFlags.Read);
        if (file == null) return;

        var parsed = Json.ParseString(file.GetAsText());
        if (parsed.VariantType != Variant.Type.Dictionary) return;
        var data = parsed.AsGodotDictionary();

        if (craftingPanel != null && data.ContainsKey("crafting") &&
            data["crafting"].VariantType == Variant.Type.Dictionary)
            craftingPanel.LoadSaveData(data["crafting"].AsGodotDictionary());

        if (equipmentPanel != null && data.ContainsKey("gear") &&
            data["gear"].VariantType == Variant.Type.Array)
            equipmentPanel.LoadGearSaveData(data["gear"].AsGodotArray());

        if (creativeBlockStateCopies != null &&
            data.ContainsKey("creative_state_copies") &&
            data["creative_state_copies"].VariantType == Variant.Type.Array)
        {
            foreach (Variant value in data["creative_state_copies"].AsGodotArray())
            {
                if (value.VariantType != Variant.Type.Dictionary)
                    continue;

                var saved = value.AsGodotDictionary();
                int slot = saved.ContainsKey("slot") ? (int)saved["slot"] : -1;
                string id = saved.ContainsKey("id") ? (string)saved["id"] : "";
                if (slot < 0 || string.IsNullOrEmpty(id))
                    continue;

                string[] features = System.Array.Empty<string>();
                if (saved.ContainsKey("features") &&
                    saved["features"].VariantType == Variant.Type.Array)
                {
                    var savedFeatures = saved["features"].AsGodotArray();
                    var featureList = new List<string>();
                    foreach (Variant feature in savedFeatures)
                        featureList.Add((string)feature);
                    features = featureList.ToArray();
                }

                creativeBlockStateCopies[slot] = new BlockState
                {
                    BlockId = id,
                    BitMask = saved.ContainsKey("mask") ? (byte)(int)saved["mask"] : (byte)0xFF,
                    Rotation = saved.ContainsKey("rotation") ? (byte)(int)saved["rotation"] : (byte)0,
                    Features = features,
                    LiquidLevel = saved.ContainsKey("liquid_level") ? (byte)(int)saved["liquid_level"] : (byte)0,
                    LiquidFalling = saved.ContainsKey("liquid_falling") && (bool)saved["liquid_falling"],
                    LiquidSource = saved.ContainsKey("liquid_source") && (bool)saved["liquid_source"]
                };
            }
        }

        if (creativeContainerCopies != null &&
            data.ContainsKey("creative_container_copies") &&
            data["creative_container_copies"].VariantType == Variant.Type.Array)
        {
            foreach (Variant value in data["creative_container_copies"].AsGodotArray())
            {
                if (value.VariantType != Variant.Type.Dictionary)
                    continue;

                var savedCopy = value.AsGodotDictionary();
                int slot = savedCopy.ContainsKey("slot") ? (int)savedCopy["slot"] : -1;
                if (slot < 0 || !savedCopy.ContainsKey("contents") ||
                    savedCopy["contents"].VariantType != Variant.Type.Array)
                    continue;

                var contents = new List<InventorySlot>();
                foreach (Variant slotValue in savedCopy["contents"].AsGodotArray())
                {
                    if (slotValue.VariantType != Variant.Type.Dictionary)
                    {
                        contents.Add(new InventorySlot());
                        continue;
                    }

                    var savedSlot = slotValue.AsGodotDictionary();
                    string itemId = savedSlot.ContainsKey("id") ? (string)savedSlot["id"] : "";
                    int count = savedSlot.ContainsKey("count") ? (int)savedSlot["count"] : 0;
                    var restored = new InventorySlot();
                    if (!string.IsNullOrEmpty(itemId) && count > 0)
                    {
                        restored.ItemId = itemId;
                        restored.Count = count;
                        restored.CurrentDurability =
                            savedSlot.ContainsKey("durability") ? (int)savedSlot["durability"] : 0;
                        restored.CustomName =
                            savedSlot.ContainsKey("custom_name") ? (string)savedSlot["custom_name"] : "";
                        restored.AmmoInMagazine =
                            savedSlot.ContainsKey("ammo_in_magazine") ? (int)savedSlot["ammo_in_magazine"] : 0;
                    }
                    contents.Add(restored);
                }

                creativeContainerCopies[slot] = contents;
            }
        }

        GD.Print("Crafting, equipment, and creative block-copy data loaded.");
    }

public void SavePlayerPosition(
    Vector3 position,
    float yaw,
    float pitch)
{
    DirAccess.MakeDirRecursiveAbsolute(PlayerSaveDirectory);

    var data = new Godot.Collections.Dictionary
    {
        ["x"] = position.X,
        ["y"] = position.Y,
        ["z"] = position.Z,

        ["yaw"] = yaw,
        ["pitch"] = pitch
    };

    using var file = FileAccess.Open(
        PlayerSaveDirectory + "player.json",
        FileAccess.ModeFlags.Write
    );

    file.StoreString(Json.Stringify(data));

    GD.Print(
        $"Player saved: position={position}, " +
        $"yaw={yaw}, pitch={pitch}"
    );
}

public bool SaveCampfireRespawn(Vector3I blockPosition)
{
    DirAccess.MakeDirRecursiveAbsolute(
        ProjectSettings.GlobalizePath(PlayerSaveDirectory));
    var data = new Godot.Collections.Dictionary
    {
        ["x"] = blockPosition.X,
        ["y"] = blockPosition.Y,
        ["z"] = blockPosition.Z
    };

    using (var file = FileAccess.Open(
        PlayerSaveDirectory + "campfire_respawn.json",
        FileAccess.ModeFlags.Write))
    {
        if (file == null)
        {
            GD.PrintErr("[Campfire] Could not save the respawn checkpoint.");
            return false;
        }
        file.StoreString(Json.Stringify(data));
    }

    // Persist the actual kindling state together with its checkpoint so
    // restarting the game cannot leave a respawn marker pointing at an
    // unsaved or missing pile.
    Vector3I chunkPosition = WorldToChunk(
        new Vector3(blockPosition.X, blockPosition.Y, blockPosition.Z));
    if (!_chunks.TryGetValue(chunkPosition, out Chunk chunk) ||
        !SaveChunkModifications(chunkPosition, chunk))
    {
        ClearCampfireRespawn();
        GD.PrintErr("[Campfire] The campfire block could not be persisted.");
        return false;
    }

    return true;
}

public bool SaveCampfireBlockState(Vector3I blockPosition)
{
    Vector3I chunkPosition = WorldToChunk(
        new Vector3(blockPosition.X, blockPosition.Y, blockPosition.Z));
    return _chunks.TryGetValue(chunkPosition, out Chunk chunk) &&
           SaveChunkModifications(chunkPosition, chunk);
}

public bool TryLoadCampfireRespawn(out Vector3I blockPosition)
{
    blockPosition = Vector3I.Zero;
    string path = PlayerSaveDirectory + "campfire_respawn.json";
    if (!FileAccess.FileExists(path))
        return false;

    using var file = FileAccess.Open(path, FileAccess.ModeFlags.Read);
    if (file == null)
        return false;

    var parsed = Json.ParseString(file.GetAsText());
    if (parsed.VariantType != Variant.Type.Dictionary)
        return false;

    var data = parsed.AsGodotDictionary();
    if (!data.ContainsKey("x") || !data.ContainsKey("y") || !data.ContainsKey("z"))
        return false;

    blockPosition = new Vector3I(
        (int)data["x"], (int)data["y"], (int)data["z"]);
    return true;
}

public void ClearCampfireRespawn()
{
    string path = PlayerSaveDirectory + "campfire_respawn.json";
    if (FileAccess.FileExists(path))
        DirAccess.RemoveAbsolute(ProjectSettings.GlobalizePath(path));
}

public Vector3? LoadPlayerPosition()
{
    string path = PlayerSaveDirectory + "player.json";

    if (!FileAccess.FileExists(path))
        return null;

    using var file = FileAccess.Open(
        path,
        FileAccess.ModeFlags.Read
    );

    var parsed = Json.ParseString(file.GetAsText()).AsGodotDictionary();

    if (parsed == null)
        return null;

    return new Vector3(
        (float)parsed["x"],
        (float)parsed["y"],
        (float)parsed["z"]
    );
}

public Vector2? LoadPlayerLook()
{
    string path = PlayerSaveDirectory + "player.json";

    if (!FileAccess.FileExists(path))
        return null;

    using var file = FileAccess.Open(
        path,
        FileAccess.ModeFlags.Read
    );

    var parsed = Json.ParseString(file.GetAsText()).AsGodotDictionary();

    if (parsed == null)
        return null;

    if (!parsed.ContainsKey("yaw") || !parsed.ContainsKey("pitch"))
        return null;

    float yaw = (float)parsed["yaw"];
    float pitch = (float)parsed["pitch"];

    return new Vector2(yaw, pitch);
}

    private IEnumerable<string> GetChunkModificationPaths(Vector3I chunkPos)
    {
        if (WorldType != WorldGenType.ChunkTest9x9)
        {
            // Older worlds were not bounded, and older flat worlds used a
            // 100x100 chunk square. Check one neighboring 64-chunk image in
            // each direction so existing edits carry onto the wrapped map.
            for (int offsetX = -1; offsetX <= 1; offsetX++)
            {
                for (int offsetZ = -1; offsetZ <= 1; offsetZ++)
                {
                    if (offsetX == 0 && offsetZ == 0)
                        continue;

                    int oldX = chunkPos.X + offsetX * WorldChunkCount;
                    int oldZ = chunkPos.Z + offsetZ * WorldChunkCount;
                    yield return $"{SaveDirectory}chunk_{oldX}_{chunkPos.Y}_{oldZ}.json";
                }
            }
        }

        // Current canonical data loads last and wins if legacy coordinates
        // collide after folding onto the toroidal map.
        yield return $"{SaveDirectory}chunk_{chunkPos.X}_{chunkPos.Y}_{chunkPos.Z}.json";
    }

    private bool HasSavedChunkModifications(Vector3I chunkPos)
    {
        foreach (string path in GetChunkModificationPaths(chunkPos))
        {
            if (FileAccess.FileExists(path))
                return true;
        }

        return false;
    }

    public void LoadChunkModifications(Chunk chunk, Vector3I chunkPos)
    {
        var mods = new Dictionary<Vector3I, BlockState>();

        foreach (string fileName in GetChunkModificationPaths(chunkPos))
        {
            if (!FileAccess.FileExists(fileName))
                continue;

            using var file = FileAccess.Open(fileName, FileAccess.ModeFlags.Read);
            if (file == null)
                continue;

            string json = file.GetAsText();
            var parsed = Json.ParseString(json).AsGodotDictionary();

            foreach (var key in parsed.Keys)
            {
                string[] parts = ((string)key).Split(',');
                int x = int.Parse(parts[0]);
                int y = int.Parse(parts[1]);
                int z = int.Parse(parts[2]);

                Variant savedValue = parsed[key];
                BlockState state;

                // Backward compatibility: older world saves stored only the block ID string.
                if (savedValue.VariantType == Variant.Type.String)
                {
                    state = new BlockState((string)savedValue);

                    // Old saves had no liquid metadata, so legacy water blocks
                    // become ordinary full source blocks.
                    if (state.BlockId == "water")
                    {
                        state.LiquidLevel = 16;
                        state.LiquidSource = true;
                    }
                }
                else
                {
                    var blockData = savedValue.AsGodotDictionary();
                    string savedBlockId = blockData.ContainsKey("id") ? (string)blockData["id"] : "air";
                    bool hasLiquidLevel = blockData.ContainsKey("liquid_level");
                    bool hasLiquidSource = blockData.ContainsKey("liquid_source");

                    string[] features = System.Array.Empty<string>();
                    if (blockData.ContainsKey("features"))
                    {
                        var savedFeatures = blockData["features"].AsGodotArray();
                        var featureList = new List<string>();

                        foreach (Variant feature in savedFeatures)
                            featureList.Add((string)feature);

                        features = featureList.ToArray();
                    }

                    state = new BlockState
                    {
                        BlockId = savedBlockId,
                        BitMask = blockData.ContainsKey("mask") ? (byte)(int)blockData["mask"] : (byte)0xFF,
                        Rotation = blockData.ContainsKey("rotation") ? (byte)(int)blockData["rotation"] : (byte)0,
                        LayerHeight = blockData.ContainsKey("layer_height") ? (byte)(int)blockData["layer_height"] : (byte)0,
                        LiquidLevel = hasLiquidLevel
                            ? (byte)(int)blockData["liquid_level"]
                            : (savedBlockId == "water" ? (byte)16 : (byte)0),
                        LiquidFalling = blockData.ContainsKey("liquid_falling") && (bool)blockData["liquid_falling"],
                        LiquidSource = hasLiquidSource
                            ? (bool)blockData["liquid_source"]
                            : savedBlockId == "water",
                        Features = features
                    };
                }

                mods[new Vector3I(x, y, z)] = state;
            }
        }

        if (mods.Count > 0)
        {
            chunk.ApplyModifications(mods);
            foreach (var entry in mods)
            {
                Vector3I worldPos = new(
                    chunkPos.X * Chunk.SIZE + entry.Key.X,
                    chunkPos.Y * Chunk.HEIGHT + entry.Key.Y,
                    chunkPos.Z * Chunk.SIZE + entry.Key.Z);
                TrackFireAndCampfireState(worldPos, BlockState.Air, entry.Value);
            }
        }
    }

    private static int PositiveModulo(int value, int modulus)
    {
        int result = value % modulus;
        return result < 0 ? result + modulus : result;
    }

    private static float PositiveModulo(float value, float modulus)
    {
        float result = value % modulus;
        return result < 0f ? result + modulus : result;
    }

    private static int WrapWorldBlockCoordinate(int coordinate)
    {
        return PositiveModulo(coordinate + WorldHalfBlockSize, WorldBlockSize)
               - WorldHalfBlockSize;
    }

    private static float WrapWorldCoordinate(float coordinate)
    {
        return PositiveModulo(coordinate + WorldHalfBlockSize, WorldBlockSize)
               - WorldHalfBlockSize;
    }

    private static int WrapChunkCoordinate(int coordinate)
    {
        return PositiveModulo(coordinate + WorldChunkCount / 2, WorldChunkCount)
               - WorldChunkCount / 2;
    }

    private static int WrappedChunkDelta(int target, int center)
    {
        int delta = target - center;
        int half = WorldChunkCount / 2;
        if (delta > half) delta -= WorldChunkCount;
        else if (delta < -half) delta += WorldChunkCount;
        return delta;
    }

    private static void GetWrappedNoiseAxis(
        float coordinate,
        float coordinateScale,
        out float primary,
        out float alternate,
        out float blend)
    {
        float period = WorldBlockSize * coordinateScale;
        float half = period * 0.5f;
        primary = PositiveModulo(coordinate + half, period) - half;
        alternate = primary;
        blend = 0f;

        float seamWidth = WorldSeamBlendWidth * coordinateScale;
        float seamStart = half - seamWidth;
        if (primary > seamStart)
        {
            float t = Mathf.Clamp((primary - seamStart) / seamWidth, 0f, 1f);
            blend = t * t * (3f - 2f * t);
            alternate = primary - period;
        }
    }

    private static float GetWrappedNoise2D(
        FastNoiseLite noise,
        float worldX,
        float worldZ,
        float coordinateScale = 1f)
    {
        GetWrappedNoiseAxis(worldX, coordinateScale, out float x0, out float x1, out float tx);
        GetWrappedNoiseAxis(worldZ, coordinateScale, out float z0, out float z1, out float tz);

        float a = noise.GetNoise2D(x0, z0);
        if (tx <= 0f && tz <= 0f) return a;

        float b = tx > 0f ? noise.GetNoise2D(x1, z0) : a;
        float c = tz > 0f ? noise.GetNoise2D(x0, z1) : a;
        float d = tx > 0f && tz > 0f ? noise.GetNoise2D(x1, z1) : (tx > 0f ? b : c);
        return Mathf.Lerp(Mathf.Lerp(a, b, tx), Mathf.Lerp(c, d, tx), tz);
    }

    private static float GetWrappedNoise3D(
        FastNoiseLite noise,
        float worldX,
        float worldY,
        float worldZ,
        float coordinateScale = 1f)
    {
        GetWrappedNoiseAxis(worldX, coordinateScale, out float x0, out float x1, out float tx);
        GetWrappedNoiseAxis(worldZ, coordinateScale, out float z0, out float z1, out float tz);

        float a = noise.GetNoise3D(x0, worldY, z0);
        if (tx <= 0f && tz <= 0f) return a;

        float b = tx > 0f ? noise.GetNoise3D(x1, worldY, z0) : a;
        float c = tz > 0f ? noise.GetNoise3D(x0, worldY, z1) : a;
        float d = tx > 0f && tz > 0f ? noise.GetNoise3D(x1, worldY, z1) : (tx > 0f ? b : c);
        return Mathf.Lerp(Mathf.Lerp(a, b, tx), Mathf.Lerp(c, d, tx), tz);
    }

    private void PositionChunkForPlayer(Chunk chunk, Vector3I logicalChunkPosition)
    {
        if (chunk == null || !GodotObject.IsInstanceValid(chunk))
            return;

        bool isChunkTest = WorldType == WorldGenType.ChunkTest9x9;
        int displayChunkX = isChunkTest
            ? logicalChunkPosition.X
            : _lastPlayerChunk.X + WrappedChunkDelta(logicalChunkPosition.X, _lastPlayerChunk.X);
        int displayChunkZ = isChunkTest
            ? logicalChunkPosition.Z
            : _lastPlayerChunk.Z + WrappedChunkDelta(logicalChunkPosition.Z, _lastPlayerChunk.Z);

        chunk.Position = new Vector3(
            displayChunkX * Chunk.SIZE,
            logicalChunkPosition.Y * Chunk.HEIGHT,
            displayChunkZ * Chunk.SIZE);
    }

    private void UpdateLoadedChunkDisplayPositions()
    {
        foreach (var pair in _chunks)
            PositionChunkForPlayer(pair.Value, pair.Key);
    }

    private void WrapPlayerAndWorldScene()
    {
        if (_player == null || !GodotObject.IsInstanceValid(_player))
            return;

        Vector3 oldPosition = _player.GlobalPosition;
        Vector3 wrappedPosition = new Vector3(
            WrapWorldCoordinate(oldPosition.X),
            oldPosition.Y,
            WrapWorldCoordinate(oldPosition.Z));
        Vector3 offset = wrappedPosition - oldPosition;
        if (offset.LengthSquared() < 0.0001f)
            return;

        // Shift scene-owned entities together with the player, while keeping
        // ChunkManager at its origin. Chunk nodes are repositioned to their
        // nearest wrapped image when the streaming window updates.
        Node3D sceneRoot = GetTree().CurrentScene as Node3D;
        if (sceneRoot != null)
        {
            Vector3 managerGlobalPosition = GlobalPosition;
            sceneRoot.GlobalPosition += offset;
            GlobalPosition = managerGlobalPosition;
        }
        else
        {
            _player.GlobalPosition = wrappedPosition;
        }
    }

    // Returns a currently loaded chunk using canonical wrapped coordinates.
    // Callers can safely pass WorldToChunk() results or chunk coordinates that
    // cross the 64x64 world's horizontal seam. Unloaded chunks return null.
    public Chunk GetChunk(Vector3I chunkPosition)
    {
        if (WorldType != WorldGenType.ChunkTest9x9)
        {
            chunkPosition = new Vector3I(
                WrapChunkCoordinate(chunkPosition.X),
                chunkPosition.Y,
                WrapChunkCoordinate(chunkPosition.Z)
            );
        }

        return _chunks.TryGetValue(chunkPosition, out Chunk chunk)
            ? chunk
            : null;
    }

    public Vector3I WorldToChunk(Vector3 worldPos)
    {
        int worldX = WrapWorldBlockCoordinate(Mathf.FloorToInt(worldPos.X));
        int worldZ = WrapWorldBlockCoordinate(Mathf.FloorToInt(worldPos.Z));
        return new Vector3I(
            Mathf.FloorToInt((float)worldX / Chunk.SIZE),
            Mathf.FloorToInt(worldPos.Y / Chunk.HEIGHT),
            Mathf.FloorToInt((float)worldZ / Chunk.SIZE)
        );
    }

    private void UpdateChunks()
    {
        Vector3I playerChunk = _player != null
            ? WorldToChunk(_player.GlobalPosition)
            : Vector3I.Zero;

        bool isChunkTest = WorldType == WorldGenType.ChunkTest9x9;
        // The test slab is fixed at the world origin: it must never slide
        // with the player and accidentally generate a fourth chunk row.
        if (isChunkTest)
            playerChunk = new Vector3I(0, playerChunk.Y, 0);

        _lastPlayerChunk = playerChunk;
        int horizontalLoadRadius = isChunkTest ? ChunkTestHorizontalRadius : RenderDistance;

        // The geology test always loads all vertical slices from bedrock
        // through the terrain ceiling, independent of player height.
        int centerChunkY = Mathf.Clamp(playerChunk.Y, 0, 17);

        // Normal worlds keep the full view distance above the player so
        // distant terrain and sky features remain visible, but only keep a
        // few vertical chunk rows loaded below the player. If the player is
        // high above the surface, extend that lower range enough to include
        // the surface. Deeper cave chunks stream in as the player descends.
        int lowerChunkRadius = VerticalRenderDistance;
        if (WorldType == WorldGenType.Normal)
        {
            int surfaceY = GetSurfaceHeight(
                playerChunk.X * Chunk.SIZE + Chunk.SIZE / 2,
                playerChunk.Z * Chunk.SIZE + Chunk.SIZE / 2);
            int surfaceChunkY = Mathf.Clamp(
                Mathf.FloorToInt((float)surfaceY / Chunk.HEIGHT), 0, 17);
            lowerChunkRadius = Mathf.Clamp(
                centerChunkY - surfaceChunkY + 3,
                3,
                VerticalRenderDistance);
        }

        Vector3I loadCenterChunk = new Vector3I(
            playerChunk.X,
            centerChunkY,
            playerChunk.Z
        );

        // Keep the selected campfire's chunk loaded even after the player
        // travels beyond the render window. Respawn must validate the live
        // saved block state, not a stale snapshot from when it was selected.
        bool hasCampfireRespawn = TryLoadCampfireRespawn(out Vector3I campfireRespawnBlock);
        Vector3I campfireRespawnChunk = hasCampfireRespawn
            ? WorldToChunk(new Vector3(campfireRespawnBlock.X, campfireRespawnBlock.Y, campfireRespawnBlock.Z))
            : new Vector3I(int.MinValue, int.MinValue, int.MinValue);

        // Cancel an unfinished chunk if the player has moved well beyond
        // it. Stale generation must never delay chunks around the new area.
        if (_activeChunkGeneration != null)
        {
            Vector3I activePos = _activeChunkGeneration.Position;
            if ((isChunkTest
                    ? Mathf.Abs(activePos.X - playerChunk.X)
                    : Mathf.Abs(WrappedChunkDelta(activePos.X, playerChunk.X))) > horizontalLoadRadius + 1 ||
                (isChunkTest
                    ? Mathf.Abs(activePos.Z - playerChunk.Z)
                    : Mathf.Abs(WrappedChunkDelta(activePos.Z, playerChunk.Z))) > horizontalLoadRadius + 1 ||
                (isChunkTest
                    ? activePos.Y < 0 || activePos.Y >= 13
                    : activePos.Y < centerChunkY - lowerChunkRadius - 1 ||
                      activePos.Y > centerChunkY + VerticalRenderDistance + 1))
            {
                _activeChunkGeneration.Steps.Dispose();
                _activeChunkGeneration.Chunk.QueueFree();
                _activeChunkGeneration = null;
            }
        }

        _chunksToLoad.Clear();
        _chunksToLoadSet.Clear();
        _chunkLoadQueueIndex = 0;

        if (!IsInitialLoadComplete)
            _initialChunksPending.Clear();

        InitialLoadTargetCount = 0;

        int minY = isChunkTest ? 0 : Mathf.Max(0, centerChunkY - lowerChunkRadius);
        int maxY = isChunkTest ? 12 : Mathf.Min(17, centerChunkY + VerticalRenderDistance);

        for (int x = -horizontalLoadRadius; x <= horizontalLoadRadius; x++)
        {
            for (int z = -horizontalLoadRadius; z <= horizontalLoadRadius; z++)
            {
                int targetChunkX = isChunkTest
                    ? playerChunk.X + x
                    : WrapChunkCoordinate(playerChunk.X + x);
                int targetChunkZ = isChunkTest
                    ? playerChunk.Z + z
                    : WrapChunkCoordinate(playerChunk.Z + z);
                int horizontalDistanceSquared = x * x + z * z;
                float horizontalRadius = Mathf.Max(1, RenderDistance);
                float verticalRadius = Mathf.Max(1, VerticalRenderDistance);

                for (int y = minY; y <= maxY; y++)
                {
                    int dy = y - centerChunkY;

                    float normalizedDistance =
                        horizontalDistanceSquared / (horizontalRadius * horizontalRadius) +
                        (dy * dy) / (verticalRadius * verticalRadius);

                    if (!isChunkTest && normalizedDistance > 1f)
                        continue;

                    Vector3I chunkPos = new Vector3I(
                        targetChunkX,
                        y,
                        targetChunkZ
                    );

                    bool isInitialCore = isChunkTest ||
                        (Mathf.Abs(x) <= InitialLoadHorizontalRadius &&
                         Mathf.Abs(z) <= InitialLoadHorizontalRadius &&
                         Mathf.Abs(dy) <= InitialLoadVerticalRadius);

                    if (isInitialCore)
                        InitialLoadTargetCount++;

                    if (_chunks.ContainsKey(chunkPos) ||
                        _knownEmptyChunks.Contains(chunkPos))
                        continue;

                    if (_activeChunkGeneration != null &&
                        _activeChunkGeneration.Position == chunkPos)
                    {
                        if (!IsInitialLoadComplete && isInitialCore)
                            _initialChunksPending.Add(chunkPos);
                        continue;
                    }

                    if (_chunksToLoadSet.Add(chunkPos))
                    {
                        _chunksToLoad.Add(chunkPos);

                        if (!IsInitialLoadComplete && isInitialCore)
                            _initialChunksPending.Add(chunkPos);
                    }
                }
            }
        }

        if (hasCampfireRespawn &&
            !_chunks.ContainsKey(campfireRespawnChunk) &&
            !_knownEmptyChunks.Contains(campfireRespawnChunk) &&
            _chunksToLoadSet.Add(campfireRespawnChunk))
        {
            _chunksToLoad.Add(campfireRespawnChunk);
        }

        _knownEmptyChunks.RemoveWhere(pos =>
            (isChunkTest
                ? Mathf.Abs(pos.X - playerChunk.X)
                : Mathf.Abs(WrappedChunkDelta(pos.X, playerChunk.X))) > horizontalLoadRadius + 2 ||
            (isChunkTest
                ? Mathf.Abs(pos.Z - playerChunk.Z)
                : Mathf.Abs(WrappedChunkDelta(pos.Z, playerChunk.Z))) > horizontalLoadRadius + 2 ||
            (isChunkTest
                ? pos.Y < 0 || pos.Y >= 13
                : pos.Y < centerChunkY - lowerChunkRadius - 2 ||
                  pos.Y > centerChunkY + VerticalRenderDistance + 2));

        _chunksToLoad.Sort((a, b) =>
        {
            Vector3I da = new Vector3I(
                isChunkTest ? a.X - loadCenterChunk.X : WrappedChunkDelta(a.X, loadCenterChunk.X),
                a.Y - loadCenterChunk.Y,
                isChunkTest ? a.Z - loadCenterChunk.Z : WrappedChunkDelta(a.Z, loadCenterChunk.Z));
            Vector3I db = new Vector3I(
                isChunkTest ? b.X - loadCenterChunk.X : WrappedChunkDelta(b.X, loadCenterChunk.X),
                b.Y - loadCenterChunk.Y,
                isChunkTest ? b.Z - loadCenterChunk.Z : WrappedChunkDelta(b.Z, loadCenterChunk.Z));

            bool aIsCore =
                Mathf.Abs(da.X) <= InitialLoadHorizontalRadius &&
                Mathf.Abs(da.Z) <= InitialLoadHorizontalRadius &&
                Mathf.Abs(da.Y) <= InitialLoadVerticalRadius;
            bool bIsCore =
                Mathf.Abs(db.X) <= InitialLoadHorizontalRadius &&
                Mathf.Abs(db.Z) <= InitialLoadHorizontalRadius &&
                Mathf.Abs(db.Y) <= InitialLoadVerticalRadius;

            if (aIsCore != bIsCore)
                return aIsCore ? -1 : 1;

            float distA = da.X * da.X + da.Z * da.Z + da.Y * da.Y * 1.5f;
            float distB = db.X * db.X + db.Z * db.Z + db.Y * db.Y * 1.5f;
            return distA.CompareTo(distB);
        });

        var toUnload = new List<Vector3I>();
        float unloadHorizontalRadius = RenderDistance + 1f;
        float unloadUpperVerticalRadius = VerticalRenderDistance + 1f;
        float unloadLowerVerticalRadius = lowerChunkRadius + 1f;

        foreach (var pos in _chunks.Keys)
        {
            if (hasCampfireRespawn && pos == campfireRespawnChunk)
                continue;

            int dx = isChunkTest ? pos.X - playerChunk.X : WrappedChunkDelta(pos.X, playerChunk.X);
            int dz = isChunkTest ? pos.Z - playerChunk.Z : WrappedChunkDelta(pos.Z, playerChunk.Z);
            int dy = pos.Y - centerChunkY;

            if (isChunkTest)
            {
                if (Mathf.Abs(dx) > ChunkTestHorizontalRadius || Mathf.Abs(dz) > ChunkTestHorizontalRadius || pos.Y < 0 || pos.Y >= 13)
                    toUnload.Add(pos);
                continue;
            }

            float unloadVerticalRadius = dy < 0
                ? unloadLowerVerticalRadius
                : unloadUpperVerticalRadius;

            float normalizedDistance =
                (dx * dx + dz * dz) / (unloadHorizontalRadius * unloadHorizontalRadius) +
                (dy * dy) / (unloadVerticalRadius * unloadVerticalRadius);

            if (normalizedDistance > 1f)
                toUnload.Add(pos);
        }

        foreach (var pos in toUnload)
            UnloadChunk(pos);

        // Random block simulation is intentionally local. Distant chunks
        // remain rendered and editable, but do not spend CPU sampling grass.
        foreach (var pair in _chunks)
            pair.Value.SetRandomTicksEnabled(IsChunkWithinSimulationDistance(pair.Key));

        UpdateLoadedChunkDisplayPositions();
    }

    public void QueueChunkMeshRebuild(Chunk chunk, bool urgent = false)
    {
        if (chunk == null ||
            !GodotObject.IsInstanceValid(chunk) ||
            !chunk.HasPendingMeshRebuild)
            return;

        if (urgent)
        {
            if (_urgentChunkMeshRebuildSet.Add(chunk))
                _urgentChunkMeshRebuildQueue.Enqueue(chunk);
            return;
        }

        if (_urgentChunkMeshRebuildSet.Contains(chunk))
            return;

        if (_chunkMeshRebuildSet.Add(chunk))
            _chunkMeshRebuildQueue.Enqueue(chunk);
    }

    private void ProcessChunkMeshRebuildQueue()
    {
        // Player edits and their touching boundary neighbors are all urgent.
        // Rebuild the complete urgent batch in this frame so one chunk cannot
        // expose a missing face while its neighbor waits for the next frame.
        while (_urgentChunkMeshRebuildQueue.Count > 0)
        {
            Chunk urgent = _urgentChunkMeshRebuildQueue.Dequeue();
            _urgentChunkMeshRebuildSet.Remove(urgent);

            if (urgent == null || !GodotObject.IsInstanceValid(urgent) ||
                !urgent.HasPendingMeshRebuild)
                continue;

            urgent.BuildMesh();
        }

        // Keep background neighbor rebuilds throttled to one per frame.
        int queuedAtStart = _chunkMeshRebuildQueue.Count;
        for (int i = 0; i < queuedAtStart; i++)
        {
            Chunk chunk = _chunkMeshRebuildQueue.Dequeue();
            _chunkMeshRebuildSet.Remove(chunk);

            if (chunk == null || !GodotObject.IsInstanceValid(chunk) ||
                !chunk.HasPendingMeshRebuild ||
                _urgentChunkMeshRebuildSet.Contains(chunk))
                continue;

            if (!chunk.IsMeshRebuildReady)
            {
                QueueChunkMeshRebuild(chunk);
                continue;
            }

            chunk.BuildMesh();
            break;
        }
    }

    private void RefreshNeighborChunkMeshes(Vector3I chunkPos)
    {
        // A chunk that was previously missing exposed its boundary faces.
        // Rebuild its neighbors when this chunk appears/disappears so shared
        // underground walls are removed (or restored) correctly.
        Vector3I[] offsets =
        {
            new Vector3I(1, 0, 0),
            new Vector3I(-1, 0, 0),
            new Vector3I(0, 1, 0),
            new Vector3I(0, -1, 0),
            new Vector3I(0, 0, 1),
            new Vector3I(0, 0, -1)
        };

        foreach (Vector3I offset in offsets)
        {
            Vector3I neighborPos = chunkPos + offset;
            if (WorldType != WorldGenType.ChunkTest9x9)
                neighborPos = new Vector3I(WrapChunkCoordinate(neighborPos.X), neighborPos.Y, WrapChunkCoordinate(neighborPos.Z));

            if (_chunks.TryGetValue(neighborPos, out Chunk neighbor) &&
                neighbor != null && GodotObject.IsInstanceValid(neighbor))
            {
                neighbor.RequestRebuild(rebuildCollision: true);
            }
        }
    }

    // A block edit on a chunk boundary changes which faces the
    // neighboring chunk must draw. Mark only the touching neighbors dirty;
    // their normal mesh cooldown batches repeated edits into one rebuild.
    public void RequestNeighborChunkMeshRebuild(
        Vector3I chunkPos, int localX, int localY, int localZ)
    {
        if (localX == 0)
            RequestChunkMeshRebuild(chunkPos + new Vector3I(-1, 0, 0));
        if (localX == Chunk.SIZE - 1)
            RequestChunkMeshRebuild(chunkPos + new Vector3I(1, 0, 0));

        if (localY == 0)
            RequestChunkMeshRebuild(chunkPos + new Vector3I(0, -1, 0));
        if (localY == Chunk.HEIGHT - 1)
            RequestChunkMeshRebuild(chunkPos + new Vector3I(0, 1, 0));

        if (localZ == 0)
            RequestChunkMeshRebuild(chunkPos + new Vector3I(0, 0, -1));
        if (localZ == Chunk.SIZE - 1)
            RequestChunkMeshRebuild(chunkPos + new Vector3I(0, 0, 1));

        // Diagonal fence rails can reach across a chunk corner, so rebuild
        // the diagonal neighbor too when an edited corner cell changes.
        int diagonalX = localX == 0 ? -1 : localX == Chunk.SIZE - 1 ? 1 : 0;
        int diagonalZ = localZ == 0 ? -1 : localZ == Chunk.SIZE - 1 ? 1 : 0;
        if (diagonalX != 0 && diagonalZ != 0)
            RequestChunkMeshRebuild(chunkPos + new Vector3I(diagonalX, 0, diagonalZ));
    }

    private void RequestChunkMeshRebuild(Vector3I chunkPos)
    {
        if (WorldType != WorldGenType.ChunkTest9x9)
            chunkPos = new Vector3I(WrapChunkCoordinate(chunkPos.X), chunkPos.Y, WrapChunkCoordinate(chunkPos.Z));

        if (_chunks.TryGetValue(chunkPos, out Chunk neighbor) &&
            neighbor != null && GodotObject.IsInstanceValid(neighbor))
        {
            // Boundary edits need the neighboring exposed face ready before
            // the edited chunk removes its border block from the render mesh.
            neighbor.RequestRebuild(rebuildCollision: true, urgent: true);
        }
    }

    private bool IsChunkGuaranteedEmpty(Vector3I chunkPos)
    {
        // Normal terrain has a hard stop line at Y=208, and water ends far
        // below it, so chunk Y=13 and above are always air.
        if (WorldType == WorldGenType.ChunkTest9x9)
            return chunkPos.X < _lastPlayerChunk.X - ChunkTestHorizontalRadius || chunkPos.X > _lastPlayerChunk.X + ChunkTestHorizontalRadius ||
                   chunkPos.Z < _lastPlayerChunk.Z - ChunkTestHorizontalRadius || chunkPos.Z > _lastPlayerChunk.Z + ChunkTestHorizontalRadius ||
                   chunkPos.Y < 0 || chunkPos.Y >= 13;

        if (IsNormalTerrainWorld)
            return chunkPos.Y >= 13;

        if (WorldType == WorldGenType.Flat)
            return chunkPos.Y != Mathf.FloorToInt((float)FlatGroundHeight / Chunk.HEIGHT);

        if (WorldType == WorldGenType.OneBlock)
            return chunkPos.X != 0 ||
                   chunkPos.Z != 0 ||
                   chunkPos.Y != Mathf.FloorToInt((float)OneBlockHeight / Chunk.HEIGHT);

        // Sky-island chunks can contain terrain throughout the full height.
        return false;
    }

    private void RegisterLoadedChunk(Vector3I chunkPos)
    {
        var columnKey = new Vector2I(chunkPos.X, chunkPos.Z);
        _columnRefCount[columnKey] = _columnRefCount.GetValueOrDefault(columnKey, 0) + 1;
    }

    private Chunk CreateEmptyChunkForEdit(Vector3I chunkPos)
    {
        var chunk = new Chunk();
        chunk.SetChunkManager(this);
        AddChild(chunk);
        chunk.Initialize(chunkPos);
        PositionChunkForPlayer(chunk, chunkPos);
        chunk.MarkGeneratedEmpty();

        chunk.SetRandomTicksEnabled(IsChunkWithinSimulationDistance(chunkPos));

        _chunks[chunkPos] = chunk;
        RegisterLoadedChunk(chunkPos);
        return chunk;
    }

    private void BeginChunkLoad(Vector3I chunkPos)
    {
        if (_chunks.ContainsKey(chunkPos)) return;

        bool guaranteedEmpty = IsChunkGuaranteedEmpty(chunkPos);

        // Also recognize pre-wrap saves whose chunk coordinates were outside
        // the new [-32,31] range. Those old edge chunks fold into their wrapped
        // destination instead of silently disappearing from an existing world.
        if (guaranteedEmpty && !HasSavedChunkModifications(chunkPos))
        {
            _knownEmptyChunks.Add(chunkPos);
            return;
        }

        _knownEmptyChunks.Remove(chunkPos);

        var chunk = new Chunk();
        chunk.SetChunkManager(this);
        AddChild(chunk);
        chunk.Initialize(chunkPos);
        PositionChunkForPlayer(chunk, chunkPos);
        chunk.SetRandomTicksEnabled(IsChunkWithinSimulationDistance(chunkPos));

        if (guaranteedEmpty)
        {
            chunk.MarkGeneratedEmpty();
            CompleteChunkLoad(chunkPos, chunk);
            return;
        }

        _activeChunkGeneration = new ChunkGenerationJob
        {
            Position = chunkPos,
            Chunk = chunk,
            Steps = GenerateChunkSteps(chunk, chunkPos).GetEnumerator()
        };
    }

    private void CompleteChunkLoad(Vector3I chunkPos, Chunk chunk)
    {
        PositionChunkForPlayer(chunk, chunkPos);
        LoadChunkModifications(chunk, chunkPos);

        // Re-queue liquid blocks from saved modifications. Generated liquids
        // are queued directly by Chunk.SetBlockInternal during world generation.
        foreach (var mod in chunk.GetModifications())
        {
            BlockResource liquidResource = BlockRegistry.Instance.GetBlock(mod.Value.BlockId);
            if (liquidResource != null && liquidResource.IsLiquid)
            {
                Vector3I world = new Vector3I(
                    chunkPos.X * Chunk.SIZE + mod.Key.X,
                    chunkPos.Y * Chunk.HEIGHT + mod.Key.Y,
                    chunkPos.Z * Chunk.SIZE + mod.Key.Z
                );
                _liquidManager?.Enqueue(world);
            }
        }

        // A never-edited guaranteed-air chunk has no geometry or collision
        // to build. Saved edits still take the normal mesh/collision path.
        if (!IsChunkGuaranteedEmpty(chunkPos) || chunk.GetModifications().Count > 0)
            chunk.BuildMesh();

        _chunks[chunkPos] = chunk;
        RefreshNeighborChunkMeshes(chunkPos);
        RegisterLoadedChunk(chunkPos);
    }

    private void UnloadChunk(Vector3I chunkPos)
    {
        if (!_chunks.TryGetValue(chunkPos, out Chunk chunk)) return;

        // Never discard modified world data during distance-based unloading.
        if (chunk.GetModifications().Count > 0 &&
            !SaveChunkModifications(chunkPos, chunk))
        {
            return;
        }

        chunk.QueueFree();
        _chunks.Remove(chunkPos);
        RefreshNeighborChunkMeshes(chunkPos);

        // Drop this column's cached surface height/topsoil depth once the
        // last vertical chunk in it unloads, so the caches don't grow
        // forever as the player wanders across the map. _columnRefCount
        // is keyed by CHUNK column (chunkPos.X, chunkPos.Z) since that's
        // what's actually loaded/unloaded one chunk at a time; the height
        // and topsoil caches are keyed by individual WORLD block column,
        // so cleanup sweeps the 16x16 block columns that chunk covers.
        var columnKey = new Vector2I(chunkPos.X, chunkPos.Z);
        if (_columnRefCount.TryGetValue(columnKey, out int count))
        {
            count--;
            if (count <= 0)
            {
                _columnRefCount.Remove(columnKey);

                int baseX = chunkPos.X * Chunk.SIZE;
                int baseZ = chunkPos.Z * Chunk.SIZE;
                for (int dx = 0; dx < Chunk.SIZE; dx++)
                {
                    for (int dz = 0; dz < Chunk.SIZE; dz++)
                    {
                        var worldColKey = new Vector2I(baseX + dx, baseZ + dz);
                        _surfaceHeightCache.Remove(worldColKey);
                        _topsoilDepthCache.Remove(worldColKey);
                        _normalColumnNoiseCache.Remove(worldColKey);
                    }
                }
            }
            else
            {
                _columnRefCount[columnKey] = count;
            }
        }
    }

    private enum Biome { Plains, Forest, Jungle, Desert, Beach }
    public enum BiomeVariant { VariantA, VariantB, VariantC }

    private Biome GetBaseBiome(int worldX, int worldZ)
    {
        if (WorldTheme == WorldGenTheme.OnlyForest) return Biome.Forest;
        if (WorldTheme == WorldGenTheme.OnlyDesert) return Biome.Desert;

        // Weighted region thresholds target roughly 40% Plains, 40% Forest,
        // and 20% Desert. The low-frequency field is separate from the
        // height/density fields, so biome tuning does not reshape terrain.
        float region = GetWrappedNoise2D(_biomeRegionNoise, worldX, worldZ);
        if (region < -0.18f) return Biome.Desert;
        if (region > 0.05f)
            return GetWrappedNoise2D(_biomeVariantNoise, worldX, worldZ) > 0.55f
                ? Biome.Jungle
                : Biome.Forest;
        return Biome.Plains;
    }

    private Biome GetBiome(float temp, float humid, int surfaceY, int worldX = 0, int worldZ = 0)
    {
        if (surfaceY <= WaterLevel + 2 && surfaceY >= WaterLevel - 16)
            return Biome.Beach;

        return GetBaseBiome(worldX, worldZ);
    }

    // Used by natural mob spawning to distinguish true desert from
    // beach shoreline overlays. Giraffes use this query to spawn only in
    // desert regions, while other wildlife stays on grassy land.
    public bool IsDesertBiomeAtWorld(int worldX, int worldZ)
    {
        int surfaceY = GetSurfaceHeight(worldX, worldZ);
        float temp = GetWrappedNoise2D(_biomeTemp, worldX, worldZ);
        float humidity = GetWrappedNoise2D(_biomeHumid, worldX, worldZ);
        return GetBiome(temp, humidity, surfaceY, worldX, worldZ) == Biome.Desert;
    }

    // Returns one of three future micro-biome variants within the selected
    // major biome. Kept separate so we can add clearings, groves, dunes, etc.
    // without changing the world-scale 40/40/20 biome layout.
    public BiomeVariant GetBiomeVariantAtWorld(int worldX, int worldZ)
    {
        float variant = GetWrappedNoise2D(_biomeVariantNoise, worldX, worldZ);
        return variant < -0.22f ? BiomeVariant.VariantA
             : variant > 0.22f ? BiomeVariant.VariantC
             : BiomeVariant.VariantB;
    }

    // Returns true if this exact block should be carved into a cave.
    // baseDensity is passed in so we only carve where there's enough solid
    // rock around the point already (avoids punching paper-thin holes
    // right at the surface).
    private bool IsCave(int worldX, int worldY, int worldZ, float baseDensity)
    {
        if (worldY < CaveMinY || worldY > CaveMaxY) return false;
        if (baseDensity < 4f) return false;

        // Fade caves out as they approach CaveMinY so the very bottom of
        // the world stays solid instead of turning into swiss cheese right
        // above bedrock.
        float bottomFade = Mathf.Clamp((worldY - CaveMinY) / 10f, 0f, 1f);

        // Tunnel width drifts gently along its length instead of staying a
        // perfectly uniform tube - keeps it feeling like a burrowed worm
        // path rather than a pipe, without ever opening into a full room.
        float radiusMod = 0.65f + 0.7f * Mathf.Clamp((GetWrappedNoise3D(_caveRadiusNoise, worldX, worldY, worldZ) + 1f) * 0.5f, 0f, 1f);

        // Winding tunnels: carved where two noise fields both land near
        // zero at the same spot - this intersection is what gives the
        // snaking, branching worm-tunnel shape.
        float caveA = GetWrappedNoise3D(_caveNoiseA, worldX, worldY * 1.6f, worldZ);
        float caveB = GetWrappedNoise3D(_caveNoiseB, worldX, worldY * 1.6f, worldZ);
        float caveValue = Mathf.Abs(caveA) + Mathf.Abs(caveB);

        return caveValue < CaveThreshold * bottomFade * radiusMod;
    }

    private bool IsNaturalSpringSpot(int worldX, int worldY, int worldZ)
    {
        worldX = WrapWorldBlockCoordinate(worldX);
        worldZ = WrapWorldBlockCoordinate(worldZ);

        // Roll the extremely rare coordinate hash FIRST. This method is
        // queried for every air voxel in the underground water band, but
        // only one in 65,536 positions can ever become a spring. Checking
        // neighboring terrain noise before this roll wasted two expensive
        // density evaluations on virtually every candidate.
        unchecked
        {
            uint hash = (uint)(worldX * 73856093) ^
                        (uint)(worldY * 19349663) ^
                        (uint)(worldZ * 83492791) ^
                        (uint)Seed;

            if (hash % 65536u != 0u)
                return false;
        }

        // Springs form only inside enclosed rock pockets.
        return GetDensity(worldX, worldY + 1, worldZ) > 0f &&
               GetDensity(worldX, worldY - 1, worldZ) > 0f;
    }

    private float GetDensity(int worldX, int worldY, int worldZ)
    {
        if (WorldType != WorldGenType.ChunkTest9x9)
        {
            worldX = WrapWorldBlockCoordinate(worldX);
            worldZ = WrapWorldBlockCoordinate(worldZ);
        }

        if (WorldType == WorldGenType.Flat)
            return GetFlatDensity(worldY);

        if (WorldType == WorldGenType.SkyIslands)
            return GetSkyIslandsOnlyDensity(worldX, worldY, worldZ);

        if (WorldType == WorldGenType.OneBlock)
            return GetOneBlockDensity(worldX, worldY, worldZ);

        return GetNormalDensity(worldX, worldY, worldZ);
    }

    // Flat world: a fixed eight-block stack from bedrock (Y0) to grass (Y7).
    // The stack is level everywhere; all space above it is air.
    private float GetFlatDensity(int worldY)
    {
        return worldY >= 0 && worldY <= FlatGroundHeight ? 10f : -10f;
    }

    // One Block challenge world: exactly one grass block at world origin,
    // resting on the bottom world layer. Everything else is void.
    private float GetOneBlockDensity(int worldX, int worldY, int worldZ)
    {
        return (worldX == 0 && worldZ == 0 && worldY == OneBlockHeight) ? 10f : -10f;
    }

    // Sky Islands world: no continuous ground. Islands are generated using
    // the same shape noise as the old "occasional sky island" feature, but
    // applied across most of the world's height instead of gated behind a
    // rare selector. A solid floor near the bottom keeps you from falling
    // forever if you miss every island.
    private float GetSkyIslandsOnlyDensity(int worldX, int worldY, int worldZ)
    {
        const int worldHeightCap = 288;
        if (worldY >= worldHeightCap) return -10f;
        if (worldY <= 4) return 10f; // safety floor

        float shape = GetWrappedNoise3D(_skyIslandNoise, worldX, worldY * 0.5f, worldZ);
        // Slow vertical banding so islands cluster into rough layers instead
        // of forming one continuous mess top to bottom.
        float bandNoise = GetWrappedNoise3D(_skyIslandSelector, worldX, worldY * 0.15f, worldZ);

        float density = (shape * 50f) - Mathf.Abs(bandNoise) * 80f + 10f;

        float overhang = GetWrappedNoise3D(_overhangNoise, worldX, worldY * 1.3f, worldZ);
        float surfaceCloseness = Mathf.Clamp(1f - Mathf.Abs(density) / 40f, 0f, 1f);
        density += overhang * 20f * surfaceCloseness;

        if (IsCave(worldX, worldY, worldZ, density))
            density = -1f;

        return density;
    }

    private NormalColumnNoise GetNormalColumnNoise(int worldX, int worldZ)
    {
        worldX = WrapWorldBlockCoordinate(worldX);
        worldZ = WrapWorldBlockCoordinate(worldZ);
        Vector2I key = new Vector2I(worldX, worldZ);

        if (_normalColumnNoiseCache.TryGetValue(key, out NormalColumnNoise cached))
            return cached;

        NormalColumnNoise values = new NormalColumnNoise
        {
            DepthSample = GetWrappedNoise2D(_depthNoise, worldX, worldZ),
            MountainAreaSample = GetWrappedNoise2D(_mountainAreaNoise, worldX, worldZ),
            BiomeTemp = GetWrappedNoise2D(_biomeTemp, worldX, worldZ),
            BiomeHumidity = GetWrappedNoise2D(_biomeHumid, worldX, worldZ)
        };

        _normalColumnNoiseCache[key] = values;
        return values;
    }

    // ===== Adapted from real Minecraft Beta 1.7.3 terrain generation =====
    // Reverse-engineered structure (see the i73 project's notes on beta gen):
    //   1. A per-column "height center" (heightmap) - a slow noise that
    //      decides how far this column's general ground level sits above
    //      or below sea level. Dips (oceans/lowlands) are gentler than
    //      rises (mountains).
    //   2. "Biome chaos" - hot + humid areas get rougher, more chaotic
    //      terrain than cold/dry ones. This is the ONLY way biome
    //      influences terrain shape in beta (very different from modern MC).
    //   3. Density = blend(lower noise, upper noise, main noise) minus a
    //      falloff based on distance from the height center - and that
    //      falloff is 4x steeper BELOW the height center than above it.
    //      That asymmetry is what gives beta its calm, flat ocean floors
    //      while still allowing tall, steep mountains above ground.
    //   4. A taper near the very top of the world so peaks round off
    //      naturally instead of getting flat-topped by the height cap.
    //
    // Beta's own magic numbers (512, 20, 8.5, 13...) were tuned for its
    // own raw, un-normalized noise output, a 0-128 world, and sea at
    // Y=64 - none of that carries over directly to our -1..1 FastNoiseLite
    // output, our Y=0-288 world, or our WaterLevel of 100. So the
    // mechanism is ported faithfully, but every constant below is
    // rebuilt for our world, and pushed further ("amplify") than a
    // straight 1:1 shrink of beta's numbers would give you.
    private float GetNormalDensity(int worldX, int worldY, int worldZ)
    {
        NormalColumnNoise columnNoise = GetNormalColumnNoise(worldX, worldZ);

        // ---- 1. Height center (per-column heightmap) ----
        float depthSample = columnNoise.DepthSample; // -1..1

        // Power-curve the noise before using it: values near the middle of
        // the -1..1 range get pulled closer to 0 (flat, at water level),
        // while only the noise that's already near the extremes keeps
        // real elevation. This widens flat/playable land near water level
        // without lowering how tall the tallest hills/mountains can still
        // get at strong noise values (pow(1, x) == 1, so the max is
        // untouched either way).
        //
        // Exponent dropped 2.4 -> 1.3. At 2.4 this was too aggressive: it
        // didn't just flatten the MIDDLE of the range, it made almost
        // every value near-zero (land) EXCEPT the values already close to
        // the extreme, which stayed close to the extreme. That's a
        // bimodal split with barely anything in between - so wherever
        // water did form, it jumped straight to near-max depth instead of
        // gradually sloping down from the shoreline, which is why it was
        // showing up as deep trenches ~2 chunks down instead of normal
        // shallow lakes/coastline at the surface. 1.3 still flattens the
        // middle somewhat (bigger flat land area than doing nothing at
        // all) but leaves a real gradient in between, so dips slope down
        // gradually into shallow water before reaching real depth.
        float depthShaped = Mathf.Sign(depthSample) * Mathf.Pow(Mathf.Abs(depthSample), 1.3f);

        // Dips gentler than rises, like beta - brought back down from the
        // last change (0.75 -> 0.55) now that the gentler power curve
        // above is doing the real work of letting water actually form;
        // 0.75 combined with the old steep curve is what was making dips
        // plunge straight to nearly their max depth instead of grading in
        // gradually.
        float depth = depthShaped < 0f ? depthShaped * 0.55f : depthShaped;
        float heightCenterSwing = GetBaseBiome(worldX, worldZ) == Biome.Jungle ? 98f : 52f; // how many blocks the height center can rise/dip from the LAND baseline (below) - pushed up from beta's real ~12-below/4-above blocks for a bigger, "amplified" range

        // Land bias: a positive baseline shift so typical/flat noise
        // generates dry land instead of landing exactly at WaterLevel.
        // Lowered again (8f -> 3f) per request - the plains/beach area
        // should sit close to water level itself, not noticeably elevated
        // above it, so the transition reads as water -> beach -> flat
        // grass -> rising into hills, instead of a visible "step up" onto
        // the plains. This also naturally makes it EASIER for a spot to
        // dip below WaterLevel into a real lake/pond (less bias to
        // overcome to cross below sea level), which is what keeps lakes
        // showing through instead of the lower plains swallowing them -
        // this and the dip-strength/curve-exponent knobs above are what
        // to retune if you want more or less water later.
        const float landBiasAboveWater = 0f;
        float heightCenter = WaterLevel + landBiasAboveWater + depth * heightCenterSwing;

        // ---- Plains buffer between beach and mountains ----
        // Requested: a stretch of calm, flat, buildable land between the
        // coastline and where real mountains start, instead of hills
        // rising right up out of the sand. heightCenter itself already
        // tells us "how elevated is this column's general area" (it's
        // WaterLevel+landBias right at the coast, and rises the further
        // inland/into hill-country the depth noise says a spot is) - so
        // it doubles as a stand-in for "roughly how far this is from the
        // coast" without needing a separate distance-to-coastline pass.
        //
        // mountainFactor blends from 0 (right at the flat coastal
        // baseline - plains) to 1 (comfortably elevated - full mountains
        // allowed), and gates shapeAmplitude/cliffs/overhangs below. The
        // gate band (flatBaseline+6 to flatBaseline+20) is tuned to
        // roughly approximate the requested ~2 chunks (32 blocks) of
        // calm terrain near a typical coastline, though because this
        // rides on a noise field rather than a true measured distance,
        // it won't be an exact 32-block guarantee everywhere - some
        // stretches of coast will get a bit more buffer, some a bit
        // less. A precise, uniform distance would need a proper
        // distance-to-coast pass, which is a bigger change - this gets
        // the requested feel without that complexity.
        float flatBaseline = WaterLevel + landBiasAboveWater;
        float mountainGateStart = flatBaseline + 6f;
        float mountainGateEnd = flatBaseline + 20f;
        float mountainT = Mathf.Clamp((heightCenter - mountainGateStart) / (mountainGateEnd - mountainGateStart), 0f, 1f);
        mountainT = mountainT * mountainT * (3f - 2f * mountainT); // smoothstep
        // Plains areas still get a SMALL amount of shape variance (15%)
        // for gentle, natural-looking undulation - not perfectly
        // billiard-table flat - just nowhere near full mountain force.
        float mountainFactor = Mathf.Lerp(0.15f, 1f, mountainT);

        // ---- Alpha Mountains vs Beta Mountains areas ----
        // "Area" here instead of "biome" - a large, slow-moving region
        // selector (independent of temp/humid biome noise) that decides
        // whether a given stretch of the map is a normal Alpha Mountains
        // area or an amplified Beta Mountains area. Beta areas push real
        // mountain peaks up an extra ~2 chunks (32 blocks) higher than
        // Alpha - everything else (plains buffer, water, cliffs/overhang
        // character) is identical between the two.
        //
        // areaBonus is scaled by mountainT (not mountainFactor's 0.15
        // floor) so it ONLY affects genuine mountain zones - the plains
        // buffer next to the coast stays exactly as flat in a Beta
        // Mountains area as it does in an Alpha one; only the mountains
        // themselves get taller.
        float mountainAreaSample = columnNoise.MountainAreaSample;
        bool isBetaMountainsArea = mountainAreaSample > 0.2f;
        const float betaMountainsBonus = 40f; // Doubled the previous amplification step (32 -> 36 -> 40).
        float areaBonus = isBetaMountainsArea ? betaMountainsBonus * mountainT : 0f;
        heightCenter += areaBonus;

        // ---- 2. Biome chaos ----
        // Reuses the same temp/humid noise GetBiome() samples, so hot+wet
        // areas get chaotic, broken terrain and cold/dry areas stay calmer.
        float temp = columnNoise.BiomeTemp * 0.5f + 0.5f;
        float humid = columnNoise.BiomeHumidity * 0.5f + 0.5f;
        // STILL CAPPING, HERE'S WHY: raising the floor last time (0.5 ->
        // 1.1) helped but didn't fully fix it, because chaos was still
        // DIVIDING the height falloff rate below (calmness / chaos). Even
        // at the 1.1 floor, that's still ~27% weaker than the 1.5
        // best-case - so mountain height was still silently varying by
        // biome, just by a smaller margin than before. Anywhere not both
        // hot AND wet was still capped below full potential.
        //
        // Real fix: chaos no longer touches the height falloff rate at
        // all (that now uses a fixed best-case constant below, so every
        // biome gets full, consistent mountain-height potential). chaos
        // is kept only as a small additive roughness bonus instead - hot
        // and wet areas get a bit of extra bumpiness, but nowhere gets
        // its overall height ceiling silently reduced anymore.
        float chaos = Mathf.Clamp(1.5f - Mathf.Pow(1f - humid * temp, 4f), 1.1f, 1.5f);

        // ---- 3. Lower/upper/main blend ----
        // "Main" now varies with Y too (not just per-column), so the same
        // column can be rocky/broken at one height and smooth at another -
        // matches beta's Main noise being a real 3D field.
        float lower = GetWrappedNoise3D(_lowNoise, worldX, worldY * 0.5f, worldZ);
        float upper = GetWrappedNoise3D(_highNoise, worldX, worldY * 0.5f, worldZ);
        float main = Mathf.Clamp(GetWrappedNoise3D(_selectorNoise, worldX, worldY, worldZ) * 0.5f + 0.5f, 0f, 1f);
        float shape = Mathf.Lerp(lower, upper, main);

        // Dropped from 95f -> 75f. This noise is sampled per-block (much
        // higher frequency than the landBias/heightCenter noise above), so
        // at 95f it was punching enough small local dips through the
        // raised land baseline to still poke water/ponds through what
        // should have been solid, flat land. 75f keeps mountains/cliffs
        // punchy (still gets real amplification from the taper/cliff logic
        // below) while leaving the raised baseline actually dry in
        // typical/flat areas instead of getting undercut by local noise.
        const float shapeAmplitude = 85f; // Doubled the previous amplification step (75 -> 80 -> 85).

        float distanceAboveCenter = worldY - heightCenter;
        if (distanceAboveCenter < 0f)
            distanceAboveCenter *= 4f; // flatten below the height center - calm oceans/lowlands, steep peaks above

        const float heightStretch = 0.34f; // Doubled the previous reduction in vertical compression (0.42 -> 0.38 -> 0.34).
        float calmness = distanceAboveCenter * heightStretch;

        // Fixed 1.5 (the old best-case chaos value) instead of dividing
        // by the variable chaos - see the note above on why letting
        // biome chaos gate this was the actual bug. Every biome now gets
        // the same, full mountain-height potential.
        //
        // shape*shapeAmplitude is scaled by mountainFactor here - this is
        // what actually creates the plains buffer: near the coast
        // (mountainFactor low) the local bumpiness is heavily suppressed,
        // so terrain stays close to flatBaseline instead of the local
        // shape noise pushing it up into hills immediately.
        float density = shape * shapeAmplitude * mountainFactor - calmness / 1.5f;

        // Small roughness bonus from biome chaos instead of a height
        // gate - hot/wet areas get a bit of extra local bumpiness, cold/dry
        // areas stay calmer, but nobody's overall height ceiling changes.
        // Also gated by mountainFactor so plains stay calm regardless of
        // biome.
        density += (chaos - 1.1f) * 10f * mountainFactor;

        // Cliffs eased back a bit further (threshold 0.65 -> 0.72, push
        // 0.3 -> 0.22) for the "smooth it a bit more" pass - cliffs are
        // now noticeably rarer and gentler than a few rounds ago, but
        // still show up. Also gated by mountainFactor - no cliffs cutting
        // through the plains buffer zone right next to the beach.
        float cliff = GetWrappedNoise3D(_cliffNoise, worldX, worldY * 0.3f, worldZ);
        if (Mathf.Abs(cliff) > 0.72f)
            density += cliff * shapeAmplitude * 0.22f * mountainFactor;

        // Overhangs trimmed further (24f -> 20f) for the extra smoothness
        // pass requested here, but deliberately NOT removed or gutted -
        // these are what let terrain occasionally carve deep enough to
        // detach and float on its own (the "islands that happen to
        // overhang and break off" behavior from beta), which is exactly
        // what's meant to replace the deleted dedicated sky-island system
        // above. Gated by its own, gentler factor (floor 0.3, not 0.15)
        // than the plains buffer's shape/cliff gating - keeps a little
        // texture even in the flatter zone instead of going completely
        // dead flat there.
        float overhang = GetWrappedNoise3D(_overhangNoise, worldX, worldY, worldZ);
        float surfaceCloseness = Mathf.Clamp(1f - Mathf.Abs(density) / 70f, 0f, 1f);
        float overhangFactor = Mathf.Lerp(0.3f, 1f, mountainT);
        density += overhang * 20f * surfaceCloseness * overhangFactor;

        const int seaFloorLimit = WaterLevel - MaxOceanDepthBelowSeaLevel;
        if (worldY < seaFloorLimit)
        {
            density = Mathf.Max(density, 0.3f);
        }

        // ---- 4. Taper near the top so peaks round off instead of clipping ----
        // Hardcoded plain numbers now instead of formulas derived from
        // other constants (worldHeightCap - 10, WaterLevel + 100, etc) -
        // easier to read and retune directly without tracing through
        // subtraction chains.
        //
        // 176 = squished down 32 blocks (2 chunks) from the previous 208,
        // per request. This is where terrain generation is required to
        // stop completely - nothing solid at or above it - still well
        // clear of the true 288 world/chunk-loading cap.
        //
        // 118 is where the rounding taper starts kicking in - shifted
        // down the same 32 blocks as the stop line so the shape of the
        // rounding (58-block dome zone) stays identical, just lower.
        //
        // Both are shifted UP by areaBonus in Beta Mountains areas, so
        // those extra-tall peaks actually get the full 32 blocks of extra
        // room to round off in, instead of just running into the normal
        // Alpha Mountains ceiling early and getting flattened at the same
        // height as everywhere else.
        float terrainStopLine = 176f + areaBonus; // was 208f before the earlier squish
        float taperStart = 118f + areaBonus; // was 150f before the earlier squish
        float taperRange = terrainStopLine - taperStart;
        if (worldY > taperStart)
        {
            float t = Mathf.Clamp((worldY - taperStart) / taperRange, 0f, 1f);
            t = t * t * (3f - 2f * t); // smoothstep - gentle at first, then rounds off harder near the top
            density *= 1f - t;
            density -= 26f * t; // pushed strong so density is reliably negative (air) well before terrainStopLine
        }

        // Hard safety clamp: no matter what the noise/taper math above
        // produces, GROUND terrain is never allowed to be solid at or
        // above terrainStopLine. This is a guarantee, not just a strong
        // nudge - the taper above should already round mountains off
        // long before this point, but this makes sure a spike or clipped
        // peak poking up past the (possibly area-boosted) stop line is
        // never possible.
        //
        // NOTE: kept as a density assignment (not an early return) rather
        // than out of necessity now that the dedicated sky-island blend
        // above this point has been removed - but leaving it this way
        // costs nothing and keeps the door open if a similar high-altitude
        // feature gets added back later.
        if (worldY >= terrainStopLine)
            density = -10f;

        if (Mathf.Abs(density) < 0.3f)
            density = density > 0 ? 0.3f : -0.3f;

        // ---- CAVES ----
        // Carved AFTER the ocean-floor clamp above, so tunnels can still
        // wind underneath the ocean floor. Whether that carved-out cave
        // shows up as air or gets flooded is decided later in
        // GenerateChunk (only shallow pockets near sea level flood; deep
        // caves stay dry).
        if (IsCave(worldX, worldY, worldZ, density))
            density = -1f;

        // Dedicated floating sky-island system removed from Normal terrain
        // (it used to blend in guaranteed, large islands centered at
        // Y230 via skyIslandCenter/skyIslandAmplitude/skyIslandThickness
        // below - a completely separate noise feature, not an emergent
        // side effect). That's not how beta 1.7.3 worked - it never had
        // a dedicated floating-island generator. Occasional floating
        // terrain there was just a rare side effect of overhangs carving
        // too aggressively and detaching a piece from the main mass. The
        // overhang noise earlier in this function already does that
        // naturally on its own - sometimes producing a real floating
        // chunk when the carve goes deep enough - without a second,
        // dedicated system guaranteeing big islands every time.
        //
        // The dedicated "Sky Islands" world TYPE (chosen at world
        // creation, GetSkyIslandsOnlyDensity below) is untouched - that's
        // a deliberate, opt-in world style, different from this blended-
        // into-Normal-terrain surprise.

        // ---- HARD WORLD HEIGHT CAP ----
        // World capped at 288 (16 x 18 = 288), the nearest clean multiple of
        // Chunk.HEIGHT at or below the requested 300, so the world ends
        // exactly on a chunk boundary with no partial chunk wasted at the
        // top. Nothing - ground, overhangs, sky islands - generates above
        // this, keeping total loaded volume predictable.
        const int worldHeightCap = 288;
        if (worldY >= worldHeightCap)
            return -10f;

        return density;
    }

    private int GetSurfaceHeight(int worldX, int worldZ, int searchTop = 288, int searchBottom = 0)
    {
        if (WorldType != WorldGenType.ChunkTest9x9)
        {
            worldX = WrapWorldBlockCoordinate(worldX);
            worldZ = WrapWorldBlockCoordinate(worldZ);
        }

        bool cacheable = searchTop == 288 && searchBottom == 0;
        var key = new Vector2I(worldX, worldZ);

        if (cacheable && _surfaceHeightCache.TryGetValue(key, out int cached))
            return cached;

        // These world types have a known exact surface and do not need a
        // vertical noise scan at all.
        if (cacheable && WorldType == WorldGenType.Flat)
        {
            int flatSurface = FlatGroundHeight >= 0 && FlatGroundHeight < 288
                ? FlatGroundHeight
                : searchBottom;
            _surfaceHeightCache[key] = flatSurface;
            return flatSurface;
        }

        if (cacheable && WorldType == WorldGenType.OneBlock)
        {
            int oneBlockSurface =
                worldX == 0 && worldZ == 0 &&
                OneBlockHeight >= 0 && OneBlockHeight < 288
                    ? OneBlockHeight
                    : searchBottom;

            _surfaceHeightCache[key] = oneBlockSurface;
            return oneBlockSurface;
        }

        // Normal terrain is hard-clamped by GetNormalDensity at or below
        // 208 (176 + the maximum 32-block Beta Mountains bonus). Scanning
        // the empty 208-287 band for every world column was wasted noise
        // work. Sky-island worlds retain the full search range.
        int effectiveSearchTop = searchTop;
        if (cacheable && IsNormalTerrainWorld)
            effectiveSearchTop = 208;

        int result = searchBottom;
        for (int y = effectiveSearchTop; y >= searchBottom; y--)
        {
            if (GetDensity(worldX, y, worldZ) > 0f)
            {
                result = y;
                break;
            }
        }

        if (cacheable)
            _surfaceHeightCache[key] = result;

        return result;
    }

    // Incremental equivalent of GetSurfaceHeight for chunk generation.
    // Each density sample yields back to the streaming scheduler, keeping
    // the expensive first-time 208-block column scan from becoming one
    // uninterruptible frame spike. Negative values are progress markers;
    // the final non-negative value is the cached surface height.
    private IEnumerable<int> GetSurfaceHeightSteps(int worldX, int worldZ)
    {
        var key = new Vector2I(worldX, worldZ);
        if (_surfaceHeightCache.TryGetValue(key, out int cached))
        {
            yield return cached;
            yield break;
        }

        if (WorldType == WorldGenType.Flat)
        {
            int flatSurface = FlatGroundHeight >= 0 && FlatGroundHeight < 288
                ? FlatGroundHeight
                : 0;
            _surfaceHeightCache[key] = flatSurface;
            yield return flatSurface;
            yield break;
        }

        if (WorldType == WorldGenType.OneBlock)
        {
            int oneBlockSurface =
                worldX == 0 && worldZ == 0 &&
                OneBlockHeight >= 0 && OneBlockHeight < 288
                    ? OneBlockHeight
                    : 0;
            _surfaceHeightCache[key] = oneBlockSurface;
            yield return oneBlockSurface;
            yield break;
        }

        int searchTop = IsNormalTerrainWorld ? 208 : 288;
        int result = 0;
        for (int y = searchTop; y >= 0; y--)
        {
            if (GetDensity(worldX, y, worldZ) > 0f)
            {
                result = y;
                _surfaceHeightCache[key] = result;
                yield return result;
                yield break;
            }

            yield return -1;
        }

        _surfaceHeightCache[key] = result;
        yield return result;
    }

public Vector3 GetWorldSpawnPosition()
{
    const int spawnX = 0;
    const int spawnZ = 0;

    // GetSurfaceHeight is the generated top surface for this column.
    // Do not scan from Y=287 through GetBlockAtWorld(): unloaded vertical
    // chunks report air, which made the scan stop at bedrock in chunk Y=0
    // and place brand-new characters underground.
    int generatedSurfaceY = GetSurfaceHeight(spawnX, spawnZ);

    // If the surface chunk is already loaded, honor nearby edits to the
    // ground (or a player-built platform) without mistaking unloaded
    // vertical chunks for empty space.
    int searchTop = Mathf.Min(287, generatedSurfaceY + Chunk.HEIGHT);
    int searchBottom = Mathf.Max(0, generatedSurfaceY - Chunk.HEIGHT);
    for (int worldY = searchTop; worldY >= searchBottom; worldY--)
    {
        Vector3I worldPos = new Vector3I(spawnX, worldY, spawnZ);
        if (!_chunks.ContainsKey(WorldToChunk(worldPos)))
            continue;

        BlockState block = GetBlockAtWorld(worldPos);
        if (block.IsAir() || block.BlockId == "water")
            continue;

        return new Vector3(spawnX + 0.5f, worldY + 2.0f, spawnZ + 0.5f);
    }

    return new Vector3(
        spawnX + 0.5f,
        generatedSurfaceY + 2.0f,
        spawnZ + 0.5f
    );
}

    // Dirt/sand topsoil layer thickness for this column, in
    // [MinTopsoilDepth, MaxTopsoilDepth]. Cached per column for the same
    // reason GetSurfaceHeight is - it only needs to be resolved once no
    // matter how many vertical chunks share this column.
    private int GetTopsoilDepth(int worldX, int worldZ)
    {
        worldX = WrapWorldBlockCoordinate(worldX);
        worldZ = WrapWorldBlockCoordinate(worldZ);
        var key = new Vector2I(worldX, worldZ);
        if (_topsoilDepthCache.TryGetValue(key, out int cached))
            return cached;

        float n = (GetWrappedNoise2D(_topsoilNoise, worldX, worldZ) + 1f) * 0.5f; // remap -1..1 to 0..1
        int range = Mathf.Max(0, MaxTopsoilDepth - MinTopsoilDepth);
        int depth = MinTopsoilDepth + Mathf.RoundToInt(n * range);

        _topsoilDepthCache[key] = depth;
        return depth;
    }

    private IEnumerable<bool> GenerateChunkSteps(Chunk chunk, Vector3I chunkPos)
    {
        const int bedrockHeight = 4;
        const int waterFloor = WaterLevel - MaxOceanDepthBelowSeaLevel; // non-solid pockets below this Y stay dry air instead of flooding - this is what keeps deep caves from turning into giant underground lakes

        for (int x = 0; x < Chunk.SIZE; x++)
        {
            for (int z = 0; z < Chunk.SIZE; z++)
            {
                int worldX = chunkPos.X * Chunk.SIZE + x;
                int worldZ = chunkPos.Z * Chunk.SIZE + z;

                NormalColumnNoise columnNoise = IsNormalTerrainWorld
                    ? GetNormalColumnNoise(worldX, worldZ)
                    : default;

                float temp = IsNormalTerrainWorld
                    ? columnNoise.BiomeTemp
                    : GetWrappedNoise2D(_biomeTemp, worldX, worldZ);
                float humid = IsNormalTerrainWorld
                    ? columnNoise.BiomeHumidity
                    : GetWrappedNoise2D(_biomeHumid, worldX, worldZ);

                // Real top-of-terrain height for this column. Used below so
                // cave ceilings/walls don't get mistaken for the actual
                // ground surface and coated in dirt/grass - that mix-up was
                // why caves were coming out full of dirt.
                int trueSurfaceY = 0;
                foreach (int surfaceStep in GetSurfaceHeightSteps(worldX, worldZ))
                {
                    if (surfaceStep < 0)
                        yield return true;
                    else
                        trueSurfaceY = surfaceStep;
                }

                int topsoilDepth = GetTopsoilDepth(worldX, worldZ);

                for (int y = 0; y < Chunk.HEIGHT; y++)
                {
                    int worldY = chunkPos.Y * Chunk.HEIGHT + y;
                    float density = GetDensity(worldX, worldY, worldZ);
                    bool isSolid = density > 0f;

                    BlockState block;

                    if (WorldType == WorldGenType.Flat)
                    {
                        // Fixed, perfectly level Flat-world geology stack.
                        block = worldY switch
                        {
                            0 => new BlockState { BlockId = "bedrock", BitMask = 0xFF },
                            1 => new BlockState { BlockId = "deep_stone", BitMask = 0xFF },
                            2 => new BlockState { BlockId = "denser_stone", BitMask = 0xFF },
                            3 => new BlockState { BlockId = "stone", BitMask = 0xFF },
                            4 => new BlockState { BlockId = "soft_stone", BitMask = 0xFF },
                            5 or 6 => new BlockState { BlockId = "dirt", BitMask = 0xFF },
                            7 => new BlockState { BlockId = "grass_block", BitMask = 0xFF },
                            _ => BlockState.Air
                        };
                    }
                    else if (worldY == 0 && WorldType != WorldGenType.OneBlock)
                    {
                        // One Block worlds skip this - no bedrock anywhere,
                        // just the single floating block and void, per
                        // request.
                        block = new BlockState { BlockId = "bedrock", BitMask = 0xFF };
                    }
                    else if (worldY < bedrockHeight && WorldType != WorldGenType.Flat)
                    {
                        // Continuous bottom seal: Y0 is always bedrock.
                        // Y1-3 mix bedrock only with the lowest stone layer.
                        float bedrockNoise = GetWrappedNoise3D(_oreNoise, worldX, worldY, worldZ);
                        block = worldY == 0 || bedrockNoise > 0f
                            ? new BlockState { BlockId = "bedrock", BitMask = 0xFF }
                            : new BlockState { BlockId = "deep_stone", BitMask = 0xFF };
                    }
                    else if (!isSolid)
                    {
                        // Flat AND One Block worlds skip water entirely -
                        // the shared water-fill rule below is Y-range
                        // based and would otherwise flood the whole
                        // WaterLevel-to-waterFloor band under the single
                        // grass block(s) with water, which isn't "just a
                        // single layer of grass block" (or "a single dirt
                        // grass block" for One Block).
                        bool isSingleLayerWorld = WorldType == WorldGenType.Flat || WorldType == WorldGenType.OneBlock;

                        // Rare natural springs appear in enclosed underground cave
                        // pockets. They use the same source block as player-placed
                        // springs, so both behave identically in the liquid system.
                        bool naturalSpring =
                            IsNormalTerrainWorld &&
                            worldY >= CaveMinY &&
                            worldY < waterFloor &&
                            IsNaturalSpringSpot(worldX, worldY, worldZ);

                        if (naturalSpring)
                        {
                            block = new BlockState
                            {
                                BlockId = "water_spring",
                                BitMask = 0xFF,
                                LiquidLevel = 16,
                                LiquidSource = true
                            };
                        }
                        else
                        {
                            block = (!isSingleLayerWorld && worldY <= WaterLevel && worldY >= waterFloor)
                                ? new BlockState { BlockId = "water", BitMask = 0xFF, LiquidLevel = 16, LiquidSource = true }
                                : BlockState.Air;
                        }
                    }
                    else
                    {
                        // Only the top six blocks of the true terrain
                        // surface can become topsoil. Older code performed
                        // several extra 3D-noise samples for EVERY solid
                        // underground voxel, then rejected cave walls with
                        // this same test afterward. Skip those samples up
                        // front for the overwhelming majority of blocks.
                        bool isRealSurface = worldY >= trueSurfaceY - 6;
                        bool nearSurface = false;
                        int depthToAir = 0;

                        if (isRealSurface)
                        {
                            int depthScanRange = Mathf.Max(5, MaxTopsoilDepth);

                            // We already know this voxel is solid, so begin
                            // at the block above it instead of sampling the
                            // current voxel's density a second time.
                            for (int checkY = worldY + 1; checkY <= worldY + depthScanRange; checkY++)
                            {
                                if (GetDensity(worldX, checkY, worldZ) <= 0f)
                                {
                                    depthToAir = checkY - worldY;
                                    nearSurface = true;
                                    break;
                                }
                            }
                        }

                        if (nearSurface && depthToAir <= topsoilDepth && isRealSurface)
                        {
                            // Flat AND One Block worlds always use Plains,
                            // skipping the usual temp/humid/beach biome
                            // variation - so the single block(s) come out
                            // as uniform grass instead of patchy
                            // sand/snow/clay depending on where the biome
                            // noise happens to land that column.
                            Biome biome = (WorldType == WorldGenType.Flat || WorldType == WorldGenType.OneBlock)
                                ? Biome.Plains
                                : GetBiome(temp, humid, worldY, worldX, worldZ);

                            if (depthToAir <= 1)
                            {
                                switch (biome)
                                {
                                    case Biome.Desert:
                                        block = new BlockState { BlockId = "sand", BitMask = 0xFF };
                                        break;
                                    case Biome.Beach:
                                        // Beaches remain sand. Clay is generated
                                        // separately as larger, coherent veins below.
                                        block = new BlockState { BlockId = "sand", BitMask = 0xFF };
                                        break;
                                    default:
                                        // Flat/One Block worlds force grass
                                        // here regardless of worldY - Flat's
                                        // single layer now sits at Y=1
                                        // (right on bedrock), which is well
                                        // below WaterLevel and would
                                        // otherwise fall into the "dirt"
                                        // side of this check.
                                        bool forceGrass = WorldType == WorldGenType.Flat || WorldType == WorldGenType.OneBlock;
                                        block = (!forceGrass && worldY <= WaterLevel)
                                            ? new BlockState { BlockId = "dirt", BitMask = 0xFF }
                                            : new BlockState { BlockId = "grass_block", BitMask = 0xFF };
                                        break;
                                }
                            }
                            else
                            {
                                switch (biome)
                                {
                                    case Biome.Desert:
                                        block = new BlockState { BlockId = "sand", BitMask = 0xFF };
                                        break;
                                    case Biome.Beach:
                                        block = depthToAir <= 3
                                            ? new BlockState { BlockId = "sand", BitMask = 0xFF }
                                            : new BlockState { BlockId = "stone", BitMask = 0xFF };
                                        break;
                                    default:
                                        block = new BlockState { BlockId = "dirt", BitMask = 0xFF };
                                        break;
                                }
                            }
                        }
                        else
                        {
                            block = GetUndergroundBlock(worldX, worldY, worldZ);
                        }

                        // Gravel veins now reach into the near-surface soil so
                        // players can find flint early. Keep the actual top block
                        // intact, and exclude the entire beach column so shoreline
                        // sand never gets broken up by gravel.
                        Biome columnBiome = GetBiome(temp, humid, trueSurfaceY, worldX, worldZ);
                        if (depthToAir > 0 &&
                            columnBiome != Biome.Beach &&
                            ShouldGenerateGravelVein(worldX, worldY, worldZ, block.BlockId))
                        {
                            block = new BlockState { BlockId = "gravel", BitMask = 0xFF };
                        }

                        // Coal and copper keep their host-rock texture beneath
                        // 1-4 visible 8x8 ore pieces. Each cell receives at most
                        // one ore feature so overlays and drops remain unambiguous.
                        if (ShouldGenerateCoalPocket(worldX, worldY, worldZ, block.BlockId))
                        {
                            int coalMask = GetCoalOreMask(worldX, worldY, worldZ);
                            block.AddFeature(OverlayRegistry.GetCoalMaskFeature(coalMask));
                        }
                        else if (ShouldGenerateCopperPocket(worldX, worldY, worldZ, block.BlockId, depthToAir))
                        {
                            int copperMask = GetCopperOreMask(worldX, worldY, worldZ);
                            block.AddFeature(OverlayRegistry.GetCopperMaskFeature(copperMask));
                        }

                        // Clay forms broad, flattened veins in beach soil and
                        // submerged ocean-floor sediment. This runs after the
                        // normal surface material is chosen, so it replaces
                        // sand/dirt in-place without changing the coastline.
                        if (ShouldGenerateClayVein(
                                worldX, worldY, worldZ, trueSurfaceY,
                                depthToAir, biome: GetBiome(temp, humid, worldY, worldX, worldZ)))
                        {
                            block = new BlockState { BlockId = "clay", BitMask = 0xFF };
                        }
                    }

                    // Sand that generates directly touching water comes out
                    // as wet_sand1 immediately, instead of starting as plain
                    // "sand" and waiting for a runtime random tick to catch
                    // up (see TrySandToWetSand1 in Chunk.cs). Only sand
                    // right at the coastline gets this - sand a block or two
                    // inland (e.g. beach going down to depthToAir 2-3, or
                    // desert not near water at all) stays plain sand.
                    if (block.BlockId == "sand" && TouchesWaterAtGen(worldX, worldY, worldZ, waterFloor))
                        block = new BlockState { BlockId = "wet_sand1", BitMask = 0xFF };

                    // Sparse cave webs prefer the underside of solid cave
                    // ceilings. Their deterministic noise roll keeps the
                    // result stable across chunk reloads and world wrapping.
                    if (block.IsAir() &&
                        WorldType != WorldGenType.Flat &&
                        WorldType != WorldGenType.OneBlock &&
                        worldY >= CaveMinY && worldY <= CaveMaxY &&
                        GetDensity(worldX, worldY + 1, worldZ) > 0f &&
                        GetWrappedNoise3D(_caveRadiusNoise, worldX * 0.73f, worldY * 0.73f, worldZ * 0.73f) > 0.78f)
                    {
                        block = new BlockState { BlockId = "web", BitMask = 0xFF };
                    }

                    chunk.SetBlockInternal(x, y, z, block);
                    yield return true;
                }
            }
        }

        // Natural forests now use the tall, large tree silhouettes.
        // Generate trees first so a smoothing slab never occupies a trunk cell.
        GenerateTrees(chunk, chunkPos);
        yield return true;

        // Ease one-block grassy transitions with real half-height terrain slabs.
        GenerateTerrainSlabs(chunk, chunkPos);
        yield return true;

        if (WorldType != WorldGenType.Flat && WorldType != WorldGenType.OneBlock)
        {
            GenerateDesertBamboo(chunk, chunkPos);
            yield return true;
        }

        if (WorldType != WorldGenType.Flat && WorldType != WorldGenType.OneBlock)
        {
            SpawnDecorations(chunk, chunkPos);
            yield return true;
        }

        chunk.MarkDirty();
    }

    // Checks this position's 6 face-adjacent neighbors for water, using the
    // exact same "non-solid + within the water Y band" rule GenerateChunk
    // itself uses to decide whether a spot is water or air. This lets us
    // check "is this touching water" during generation without needing the
    // neighboring column to have actually been written to a Chunk yet -
    // GetDensity works for any world coordinate regardless of chunk state.
    private bool TouchesWaterAtGen(int worldX, int worldY, int worldZ, int waterFloor)
    {
        foreach (var offset in FaceOffsets)
        {
            int nx = worldX + offset.X;
            int ny = worldY + offset.Y;
            int nz = worldZ + offset.Z;

            if (ny > WaterLevel || ny < waterFloor) continue;
            if (GetDensity(nx, ny, nz) <= 0f) return true;
        }
        return false;
    }

    private static readonly Vector3I[] FaceOffsets = new Vector3I[]
    {
        new Vector3I(1, 0, 0), new Vector3I(-1, 0, 0),
        new Vector3I(0, 1, 0), new Vector3I(0, -1, 0),
        new Vector3I(0, 0, 1), new Vector3I(0, 0, -1)
    };

    // Clay is restricted to the upper few blocks of beach soil or the
    // exposed seabed. The horizontal noise scale yields irregular deposits
    // commonly around 8-12 blocks across (up to about 2x vanilla patches),
    // while compressed Y sampling keeps them vein-like rather than spherical.
    private bool ShouldGenerateClayVein(
        int worldX, int worldY, int worldZ, int trueSurfaceY,
        int depthToAir, Biome biome)
    {
        if (WorldType == WorldGenType.Flat || WorldType == WorldGenType.OneBlock)
            return false;

        bool beach = biome == Biome.Beach;
        bool oceanFloor = trueSurfaceY < WaterLevel;
        if (!beach && !oceanFloor)
            return false;

        if (depthToAir < 1 || depthToAir > 3 || worldY < trueSurfaceY - 2)
            return false;

        float vein = GetWrappedNoise3D(
            _clayVeinNoise,
            worldX * 0.14f,
            worldY * 0.34f,
            worldZ * 0.14f);
        return vein > 0.48f;
    }

    // Gravel forms irregular, connected pockets targeting roughly 4-20 blocks
    // from near-surface soil through the full underground rock column. The actual
    // top surface block and beach columns are protected by the generation call site.
    // Lower-frequency sampling makes deposits read as pockets instead of tiny specks.
    private bool ShouldGenerateGravelVein(int worldX, int worldY, int worldZ, string hostBlockId)
    {
        if (WorldType == WorldGenType.Flat || WorldType == WorldGenType.OneBlock)
            return false;

        if (worldY <= 3)
            return false;

        bool validHost = hostBlockId == "dirt" ||
            hostBlockId == "sand" ||
            hostBlockId == "soft_stone" ||
            hostBlockId == "stone" ||
            hostBlockId == "denser_stone" ||
            hostBlockId == "deep_stone" ||
            hostBlockId == "smooth_sandstone" ||
            hostBlockId == "sandstone";
        if (!validHost)
            return false;

        float vein = GetWrappedNoise3D(
            _gravelVeinNoise,
            worldX * 0.11f,
            worldY * 0.16f,
            worldZ * 0.11f);
        return vein > 0.38f;
    }

    // Coal pockets use the existing ore-overlay feature. Their vertical range spans
    // the full playable column, rather than being limited to a narrow mining band.
    private bool ShouldGenerateCoalPocket(int worldX, int worldY, int worldZ, string hostBlockId)
    {
        if (WorldType == WorldGenType.Flat || WorldType == WorldGenType.OneBlock || worldY <= 3)
            return false;

        bool validHost = hostBlockId == "soft_stone" ||
            hostBlockId == "stone" ||
            hostBlockId == "denser_stone" ||
            hostBlockId == "deep_stone" ||
            hostBlockId == "smooth_sandstone" ||
            hostBlockId == "sandstone";
        if (!validHost)
            return false;

        float vein = GetWrappedNoise3D(
            _coalVeinNoise,
            worldX * 0.20f,
            worldY * 0.25f,
            worldZ * 0.20f);
        return vein > 0.48f;
    }

    // Copper pockets are about twice the physical size of coal pockets by
    // sampling the same seeded 3D noise at half the coordinate frequency.
    // Underground copper keeps coal's normal threshold. Only an exposed
    // top-surface rock block uses the much stricter outcrop threshold.
    private bool ShouldGenerateCopperPocket(
        int worldX, int worldY, int worldZ, string hostBlockId, int depthToAir)
    {
        if (WorldType == WorldGenType.Flat || WorldType == WorldGenType.OneBlock || worldY <= 3)
            return false;

        bool validHost = hostBlockId == "soft_stone" ||
            hostBlockId == "stone" ||
            hostBlockId == "denser_stone" ||
            hostBlockId == "deep_stone" ||
            hostBlockId == "smooth_sandstone" ||
            hostBlockId == "sandstone";
        if (!validHost)
            return false;

        float vein = GetWrappedNoise3D(
            _copperVeinNoise,
            worldX * 0.10f,
            worldY * 0.125f,
            worldZ * 0.10f);

        // depthToAir == 1 means this rock block has air immediately above it.
        // The higher threshold makes surface copper a rare outcrop; all blocks
        // below the surface retain the regular underground copper frequency.
        float threshold = depthToAir == 1 ? 0.82f : 0.48f;
        return vein > threshold;
    }

    private int GetCopperOreMask(int worldX, int worldY, int worldZ)
    {
        uint state = unchecked((uint)(
            (worldX * 73856093) ^
            (worldY * 19349663) ^
            (worldZ * 83492791) ^
            (Seed + 7919)));
        if (state == 0)
            state = 0xC2B2AE35u;

        uint NextRandom()
        {
            state ^= state << 13;
            state ^= state >> 17;
            state ^= state << 5;
            return state;
        }

        int pieceCount = (int)(NextRandom() % 4u) + 1;
        int[] quadrants = { 0, 1, 2, 3 };
        for (int i = quadrants.Length - 1; i > 0; i--)
        {
            int j = (int)(NextRandom() % (uint)(i + 1));
            (quadrants[i], quadrants[j]) = (quadrants[j], quadrants[i]);
        }

        int mask = 0;
        for (int i = 0; i < pieceCount; i++)
            mask |= 1 << quadrants[i];

        return mask;
    }

    // Choose one to four visible coal texture quadrants deterministically.
    // The same world coordinate and seed always produce the same mask, so
    // chunk rebuilds and save/load never change the displayed pieces.
    private int GetCoalOreMask(int worldX, int worldY, int worldZ)
    {
        uint state = unchecked((uint)(
            (worldX * 73856093) ^
            (worldY * 19349663) ^
            (worldZ * 83492791) ^
            Seed));
        if (state == 0)
            state = 0xA341316Cu;

        uint NextRandom()
        {
            state ^= state << 13;
            state ^= state >> 17;
            state ^= state << 5;
            return state;
        }

        int pieceCount = (int)(NextRandom() % 4u) + 1;
        int[] quadrants = { 0, 1, 2, 3 };

        // Shuffle the four quadrant indices, then keep exactly 1-4.
        for (int i = quadrants.Length - 1; i > 0; i--)
        {
            int j = (int)(NextRandom() % (uint)(i + 1));
            (quadrants[i], quadrants[j]) = (quadrants[j], quadrants[i]);
        }

        int mask = 0;
        for (int i = 0; i < pieceCount; i++)
            mask |= 1 << quadrants[i];

        return mask;
    }

    // Underground generation is intentionally limited to the four planned
    // geology bands. Deposits and ore features can be added after the terrain
    // foundation is stable.
    private BlockState GetUndergroundBlock(int worldX, int worldY, int worldZ)
    {
        string blockId = GetGeologyLayerBlockId(worldX, worldY, worldZ);
        if (GetBaseBiome(worldX, worldZ) == Biome.Desert)
        {
            if (blockId == "soft_stone")
                blockId = "smooth_sandstone";
            else if (blockId == "stone")
                blockId = "sandstone";
        }

        return new BlockState
        {
            BlockId = blockId,
            BitMask = 0xFF
        };
    }

    // Picks which "crust" band worldY falls into (see the Geology Layers
    // export group above), then - if that band lists 2-3 BlockOptions -
    // which of those options wins at this exact spot, using big blobby
    // patches rather than per-block randomness.
    private string GetGeologyLayerBlockId(int worldX, int worldY, int worldZ)
    {
        if (Layers == null || Layers.Count == 0) return "stone";

        // Four equal 24-block bands begin immediately above bedrock.
        int layerIndex = Mathf.Clamp((worldY - 4) / 24, 0, Layers.Count - 1);
        var layer = Layers[layerIndex];
        if (layer == null || layer.BlockOptions == null || layer.BlockOptions.Length == 0)
            return "stone";

        if (layer.BlockOptions.Length == 1)
            return layer.BlockOptions[0];

        // Each layer gets its own patch pattern via a coordinate offset
        // keyed to its index, so stacked layers with the same PatchScale
        // don't all patch in exactly the same shape directly above each
        // other.
        float offset = layerIndex * 10000f;
        float n = GetWrappedNoise3D(
            _geologyPatchNoise,
            (worldX + offset) * layer.PatchScale,
            worldY * layer.PatchScale,
            (worldZ - offset) * layer.PatchScale,
            layer.PatchScale);
        float u = (n + 1f) * 0.5f; // remap roughly -1..1 to roughly 0..1

        return PickWeightedBlockOption(layer, u);
    }

    // Picks which BlockOptions entry wins, using BlockWeights as relative
    // proportions (e.g. {50,25,25}) if they're set, otherwise an even
    // split across however many options the layer has. u is expected in
    // roughly 0..1 (see caller).
    private string PickWeightedBlockOption(GeologyLayerDef layer, float u)
    {
        int count = layer.BlockOptions.Length;
        bool weightsUsable = layer.BlockWeights != null && layer.BlockWeights.Length == count;

        float total = 0f;
        if (weightsUsable)
        {
            foreach (float w in layer.BlockWeights)
                total += Mathf.Max(0f, w);
        }

        if (!weightsUsable || total <= 0f)
        {
            // Even split fallback - same behavior as before BlockWeights existed.
            int bucket = Mathf.Clamp((int)(u * count), 0, count - 1);
            return layer.BlockOptions[bucket];
        }

        float target = u * total;
        float cumulative = 0f;
        for (int i = 0; i < count; i++)
        {
            cumulative += Mathf.Max(0f, layer.BlockWeights[i]);
            if (target <= cumulative)
                return layer.BlockOptions[i];
        }
        return layer.BlockOptions[count - 1]; // float rounding safety net
    }

    private RandomNumberGenerator _decorRng = new RandomNumberGenerator();
    private RandomNumberGenerator _flintRng = new RandomNumberGenerator();

    private void SpawnDecorations(Chunk chunk, Vector3I chunkPos)
    {
        _decorRng.Seed = (ulong)(chunkPos.X * 11111111 ^ chunkPos.Z * 77777777 ^ chunkPos.Y * 33333333);
        SpawnFlintOnSand(chunk, chunkPos);

        // Flowers now spawn as small patches instead of one independent
        // roll per block. Each patch picks ONE flower type and only places
        // that type, so you get proper little rose patches / clover
        // patches instead of a random mix of species side by side. Patch
        // attempts are rare, so flower fields stay a nice find rather than
        // being everywhere.
        int patchAttempts = 2;

        for (int p = 0; p < patchAttempts; p++)
        {
            if (_decorRng.Randf() > 0.15f) continue;

            int centerX = _decorRng.RandiRange(2, Chunk.SIZE - 3);
            int centerZ = _decorRng.RandiRange(2, Chunk.SIZE - 3);

            int worldX = chunkPos.X * Chunk.SIZE + centerX;
            int worldZ = chunkPos.Z * Chunk.SIZE + centerZ;

            int surfaceY = GetSurfaceHeight(worldX, worldZ);
            int localSurfaceY = surfaceY - (chunkPos.Y * Chunk.HEIGHT);
            if (localSurfaceY < 0 || localSurfaceY >= Chunk.HEIGHT - 1) continue;
            if (surfaceY < WaterLevel) continue;

            BlockState centerSurface = chunk.GetBlock(centerX, localSurfaceY, centerZ);
            if (centerSurface.BlockId != "grass_block") continue;

            float typeRoll = _decorRng.Randf();
            string decorId = typeRoll < 0.34f ? "rose"
                : typeRoll < 0.67f ? "clover"
                : "dandelion";

            int clusterSize = _decorRng.RandiRange(3, 7);
            int placed = 0;
            int attempts = 0;

            while (placed < clusterSize && attempts < clusterSize * 4)
            {
                attempts++;
                int ox = centerX + _decorRng.RandiRange(-2, 2);
                int oz = centerZ + _decorRng.RandiRange(-2, 2);
                if (ox < 0 || ox >= Chunk.SIZE || oz < 0 || oz >= Chunk.SIZE) continue;

                int wx = chunkPos.X * Chunk.SIZE + ox;
                int wz = chunkPos.Z * Chunk.SIZE + oz;
                int sY = GetSurfaceHeight(wx, wz);
                int lY = sY - (chunkPos.Y * Chunk.HEIGHT);
                if (lY < 0 || lY >= Chunk.HEIGHT - 1) continue;
                if (sY < WaterLevel) continue;

                BlockState surfaceBlock = chunk.GetBlock(ox, lY, oz);
                if (surfaceBlock.BlockId != "grass_block") continue;

                BlockState above = chunk.GetBlock(ox, lY + 1, oz);
                if (!above.IsAir()) continue;

                chunk.SetBlockInternal(ox, lY + 1, oz, new BlockState { BlockId = decorId, BitMask = 0xFF });
                placed++;
            }
        }

        // Natural forage plants grow in their own small, same-species
        // patches. Both prefer ordinary grassy land and avoid beaches/deserts.
        SpawnForagePlantPatches(chunk, chunkPos, "beefalo_grass", 0.32f, 4, 8);
        SpawnForagePlantPatches(chunk, chunkPos, "alfalfa", 0.24f, 3, 7);

        // On top of the patches above, also scatter occasional lone
        // flowers anywhere on grass, each rolling its own type - this
        // brings back the old "random flower here and there" feel
        // alongside the new same-type clusters.
        for (int x = 0; x < Chunk.SIZE; x++)
        {
            for (int z = 0; z < Chunk.SIZE; z++)
            {
                if (_decorRng.Randf() > 0.012f) continue;

                int worldX = chunkPos.X * Chunk.SIZE + x;
                int worldZ = chunkPos.Z * Chunk.SIZE + z;

                int surfaceY = GetSurfaceHeight(worldX, worldZ);
                int localSurfaceY = surfaceY - (chunkPos.Y * Chunk.HEIGHT);
                if (localSurfaceY < 0 || localSurfaceY >= Chunk.HEIGHT - 1) continue;
                if (surfaceY < WaterLevel) continue;

                BlockState surfaceBlock = chunk.GetBlock(x, localSurfaceY, z);
                if (surfaceBlock.BlockId != "grass_block") continue;

                BlockState above = chunk.GetBlock(x, localSurfaceY + 1, z);
                if (!above.IsAir()) continue;

                float typeRoll = _decorRng.Randf();
                string decorId = typeRoll < 0.34f ? "rose"
                    : typeRoll < 0.67f ? "clover"
                    : "dandelion";

                chunk.SetBlockInternal(x, localSurfaceY + 1, z,
                    new BlockState { BlockId = decorId, BitMask = 0xFF });
            }
        }
    }

    private void SpawnFlintOnSand(Chunk chunk, Vector3I chunkPos)
    {
        if (WorldType == WorldGenType.Flat || WorldType == WorldGenType.OneBlock)
            return;

        // Use a separate deterministic stream so adding flint does not alter
        // existing flower and forage patch locations.
        _flintRng.Seed = unchecked((ulong)(
            chunkPos.X * 91815541 ^ chunkPos.Z * 68359313 ^ chunkPos.Y * 19283717));

        // Half the common lone-flower roll. Prefilter before sampling surface
        // noise so most columns cost only one inexpensive random check.
        for (int x = 0; x < Chunk.SIZE; x++)
        for (int z = 0; z < Chunk.SIZE; z++)
        {
            if (_flintRng.Randf() > 0.006f)
                continue;

            int worldX = chunkPos.X * Chunk.SIZE + x;
            int worldZ = chunkPos.Z * Chunk.SIZE + z;
            int surfaceY = GetSurfaceHeight(worldX, worldZ);
            int localY = surfaceY - chunkPos.Y * Chunk.HEIGHT;
            int displayLocalY = localY + 1;
            if (displayLocalY < 0 || displayLocalY >= Chunk.HEIGHT || surfaceY <= WaterLevel)
                continue;

            float temp = GetWrappedNoise2D(_biomeTemp, worldX, worldZ);
            float humidity = GetWrappedNoise2D(_biomeHumid, worldX, worldZ);
            Biome biome = GetBiome(temp, humidity, surfaceY, worldX, worldZ);
            if (biome != Biome.Beach && biome != Biome.Desert)
                continue;

            BlockState surfaceBlock = localY >= 0 && localY < Chunk.HEIGHT
                ? chunk.GetBlock(x, localY, z)
                : GetBlockAtWorld(new Vector3I(worldX, surfaceY, worldZ));
            string surfaceId = surfaceBlock.BlockId;
            if (surfaceId != "sand" && surfaceId != "wet_sand1" && surfaceId != "wet_sand2")
                continue;
            if (!chunk.GetBlock(x, displayLocalY, z).IsAir())
                continue;

            chunk.SetBlockInternal(x, displayLocalY, z, new BlockState
            {
                BlockId = "item_display",
                BitMask = 0xFF,
                Rotation = 0,
                Features = new[] { "display:item:flint" }
            });
        }
    }

    private void SpawnForagePlantPatches(
        Chunk chunk,
        Vector3I chunkPos,
        string plantId,
        float patchChance,
        int minClusterSize,
        int maxClusterSize)
    {
        // A few independent attempts keep the plants naturally scattered
        // across chunks without carpeting every grassland.
        const int patchAttempts = 2;

        for (int p = 0; p < patchAttempts; p++)
        {
            if (_decorRng.Randf() > patchChance) continue;

            int centerX = _decorRng.RandiRange(2, Chunk.SIZE - 3);
            int centerZ = _decorRng.RandiRange(2, Chunk.SIZE - 3);
            int centerWorldX = chunkPos.X * Chunk.SIZE + centerX;
            int centerWorldZ = chunkPos.Z * Chunk.SIZE + centerZ;
            int centerSurfaceY = GetSurfaceHeight(centerWorldX, centerWorldZ);
            int centerLocalY = centerSurfaceY - chunkPos.Y * Chunk.HEIGHT;

            if (centerLocalY < 0 || centerLocalY >= Chunk.HEIGHT - 1) continue;
            if (centerSurfaceY <= WaterLevel) continue;

            float centerTemp = GetWrappedNoise2D(_biomeTemp, centerWorldX, centerWorldZ);
            float centerHumidity = GetWrappedNoise2D(_biomeHumid, centerWorldX, centerWorldZ);
            Biome centerBiome = GetBiome(centerTemp, centerHumidity, centerSurfaceY, centerWorldX, centerWorldZ);
            if (centerBiome == Biome.Desert || centerBiome == Biome.Beach) continue;

            if (chunk.GetBlock(centerX, centerLocalY, centerZ).BlockId != "grass_block")
                continue;

            int clusterSize = _decorRng.RandiRange(minClusterSize, maxClusterSize);
            int placed = 0;
            int attempts = 0;

            while (placed < clusterSize && attempts < clusterSize * 5)
            {
                attempts++;
                int x = centerX + _decorRng.RandiRange(-3, 3);
                int z = centerZ + _decorRng.RandiRange(-3, 3);
                if (x < 0 || x >= Chunk.SIZE || z < 0 || z >= Chunk.SIZE) continue;

                int worldX = chunkPos.X * Chunk.SIZE + x;
                int worldZ = chunkPos.Z * Chunk.SIZE + z;
                int surfaceY = GetSurfaceHeight(worldX, worldZ);
                int localY = surfaceY - chunkPos.Y * Chunk.HEIGHT;
                if (localY < 0 || localY >= Chunk.HEIGHT - 1) continue;
                if (surfaceY <= WaterLevel) continue;

                float temp = GetWrappedNoise2D(_biomeTemp, worldX, worldZ);
                float humidity = GetWrappedNoise2D(_biomeHumid, worldX, worldZ);
                Biome biome = GetBiome(temp, humidity, surfaceY, worldX, worldZ);
                if (biome == Biome.Desert || biome == Biome.Beach) continue;

                if (chunk.GetBlock(x, localY, z).BlockId != "grass_block") continue;
                if (!chunk.GetBlock(x, localY + 1, z).IsAir()) continue;

                chunk.SetBlockInternal(x, localY + 1, z,
                    new BlockState { BlockId = plantId, BitMask = 0xFF });
                placed++;
            }
        }
    }

    private readonly RandomNumberGenerator _bambooRng = new RandomNumberGenerator();

    private void GenerateDesertBamboo(Chunk chunk, Vector3I chunkPos)
    {
        _bambooRng.Seed = (ulong)(chunkPos.X * 92837111 ^ chunkPos.Z * 689287499 ^ chunkPos.Y * 283923481);

        for (int x = 2; x < Chunk.SIZE - 2; x++)
        {
            for (int z = 2; z < Chunk.SIZE - 2; z++)
            {
                if (_bambooRng.Randf() > 0.012f)
                    continue;

                int worldX = chunkPos.X * Chunk.SIZE + x;
                int worldZ = chunkPos.Z * Chunk.SIZE + z;
                int surfaceY = GetSurfaceHeight(worldX, worldZ);
                if (surfaceY <= WaterLevel ||
                    GetBaseBiome(worldX, worldZ) != Biome.Desert)
                    continue;

                int localSurfaceY = surfaceY - chunkPos.Y * Chunk.HEIGHT;
                if (localSurfaceY < 1 || localSurfaceY >= Chunk.HEIGHT - 5)
                    continue;
                if (chunk.GetBlock(x, localSurfaceY, z).BlockId != "sand")
                    continue;

                int stalkHeight = _bambooRng.RandiRange(2, 4);
                bool clear = true;
                for (int height = 1; height <= stalkHeight + 1; height++)
                {
                    if (!chunk.GetBlock(x, localSurfaceY + height, z).IsAir())
                    {
                        clear = false;
                        break;
                    }
                }
                if (!clear)
                    continue;

                for (int height = 1; height <= stalkHeight; height++)
                {
                    chunk.SetBlockInternal(
                        x, localSurfaceY + height, z,
                        new BlockState { BlockId = "bamboo_stick", BitMask = 0xFF });
                }

                chunk.SetBlockInternal(
                    x, localSurfaceY + stalkHeight + 1, z,
                    new BlockState { BlockId = "bamboo_shoot", BitMask = 0xFF });
            }
        }
    }

    private void GenerateTerrainSlabs(Chunk chunk, Vector3I chunkPos)
    {
        if (WorldType == WorldGenType.Flat || WorldType == WorldGenType.OneBlock)
            return;

        int chunkBaseX = chunkPos.X * Chunk.SIZE;
        int chunkBaseY = chunkPos.Y * Chunk.HEIGHT;
        int chunkBaseZ = chunkPos.Z * Chunk.SIZE;
        int chunkMaxY = chunkBaseY + Chunk.HEIGHT - 1;

        // Fast vertical rejection: only surface-adjacent chunks can contain
        // the half-height transition blocks.
        int minSurface = int.MaxValue;
        int maxSurface = int.MinValue;
        int[] sample = { 0, Chunk.SIZE / 2, Chunk.SIZE + 1 };
        foreach (int sx in sample)
        foreach (int sz in sample)
        {
            int height = GetSurfaceHeight(chunkBaseX + sx - 1, chunkBaseZ + sz - 1);
            minSurface = Mathf.Min(minSurface, height);
            maxSurface = Mathf.Max(maxSurface, height);
        }
        if (chunkMaxY < minSurface + 1 || chunkBaseY > maxSurface + 1)
            return;

        // Cache a one-column border so each neighboring surface height is
        // sampled once instead of repeatedly for every candidate tile.
        int[,] heights = new int[Chunk.SIZE + 2, Chunk.SIZE + 2];
        for (int x = -1; x <= Chunk.SIZE; x++)
        for (int z = -1; z <= Chunk.SIZE; z++)
            heights[x + 1, z + 1] = GetSurfaceHeight(chunkBaseX + x, chunkBaseZ + z);

        for (int x = 0; x < Chunk.SIZE; x++)
        for (int z = 0; z < Chunk.SIZE; z++)
        {
            int surfaceY = heights[x + 1, z + 1];
            int localY = surfaceY - chunkBaseY;
            int slabLocalY = localY + 1;
            if (slabLocalY < 0 || slabLocalY >= Chunk.HEIGHT ||
                surfaceY <= WaterLevel || surfaceY > WaterLevel + 42)
                continue;

            BlockState surfaceBlock = localY >= 0 && localY < Chunk.HEIGHT
                ? chunk.GetBlock(x, localY, z)
                : GetBlockAtWorld(new Vector3I(chunkBaseX + x, surfaceY, chunkBaseZ + z));
            if (surfaceBlock.BlockId != "grass_block" ||
                !surfaceBlock.IsFullBlock() ||
                !chunk.GetBlock(x, slabLocalY, z).IsAir())
                continue;

            int worldX = chunkBaseX + x;
            int worldZ = chunkBaseZ + z;
            float temp = GetWrappedNoise2D(_biomeTemp, worldX, worldZ);
            float humidity = GetWrappedNoise2D(_biomeHumid, worldX, worldZ);
            Biome biome = GetBiome(temp, humidity, surfaceY, worldX, worldZ);
            if (biome == Biome.Desert || biome == Biome.Beach)
                continue;

            // SlabGen-style terrain blending: only add a half-step on a
            // middle-height column that has a cardinal neighbor one block
            // lower AND another cardinal neighbor one block higher. This
            // places the half block between both levels rather than sprinkling
            // slabs beside every isolated height change.
            int westHeight = heights[x, z + 1];
            int eastHeight = heights[x + 2, z + 1];
            int northHeight = heights[x + 1, z];
            int southHeight = heights[x + 1, z + 2];

            bool hasOneBlockLower =
                westHeight == surfaceY - 1 ||
                eastHeight == surfaceY - 1 ||
                northHeight == surfaceY - 1 ||
                southHeight == surfaceY - 1;
            bool hasOneBlockHigher =
                westHeight == surfaceY + 1 ||
                eastHeight == surfaceY + 1 ||
                northHeight == surfaceY + 1 ||
                southHeight == surfaceY + 1;

            if (hasOneBlockLower && hasOneBlockHigher)
            {
                // Keep the original grass_block ID so the exact same grass
                // fringe UV correction used by player-chiseled lower slabs
                // is applied to naturally generated terrain.
                chunk.SetBlockInternal(x, slabLocalY, z, new BlockState
                {
                    BlockId = "grass_block",
                    BitMask = 0x0F
                });
            }
        }
    }

    private static bool IsGeneratedTreeFoliage(string blockId)
    {
        return blockId is "oak_leaves" or "birch_leaves" or "pine_leaves" or "leaves";
    }

    private void SetGeneratedTreeBlock(
        Chunk chunk,
        Vector3I chunkPos,
        Vector3I worldPosition,
        string blockId,
        byte mask)
    {
        int localX = worldPosition.X - chunkPos.X * Chunk.SIZE;
        int localY = worldPosition.Y - chunkPos.Y * Chunk.HEIGHT;
        int localZ = worldPosition.Z - chunkPos.Z * Chunk.SIZE;
        if (localX < 0 || localX >= Chunk.SIZE ||
            localY < 0 || localY >= Chunk.HEIGHT ||
            localZ < 0 || localZ >= Chunk.SIZE)
            return;

        BlockState existing = chunk.GetBlock(localX, localY, localZ);
        if (!existing.IsAir() && !IsGeneratedTreeFoliage(existing.BlockId))
            return;

        chunk.SetBlockInternal(localX, localY, localZ, new BlockState
        {
            BlockId = blockId,
            BitMask = mask
        });
    }

    private void AddGeneratedLeafPuff(
        Chunk chunk,
        Vector3I chunkPos,
        Vector3I center,
        string leavesId,
        byte leafMask,
        int radius)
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
                SetGeneratedTreeBlock(
                    chunk, chunkPos,
                    center + new Vector3I(x, layer - 1, z),
                    leavesId, leafMask);
            }
        }
    }

    private void AddGeneratedBranch(
        Chunk chunk,
        Vector3I chunkPos,
        Vector3I basePosition,
        Vector3I offset,
        int branchY,
        string logId)
    {
        int steps = Mathf.Max(Mathf.Abs(offset.X), Mathf.Abs(offset.Z));
        if (steps <= 0)
            return;
        for (int i = 1; i <= steps; i++)
        {
            int x = Mathf.RoundToInt(offset.X * (float)i / steps);
            int z = Mathf.RoundToInt(offset.Z * (float)i / steps);
            SetGeneratedTreeBlock(
                chunk, chunkPos,
                basePosition + new Vector3I(x, branchY, z),
                logId, 0xFF);
        }
    }

    private void GenerateTrees(Chunk chunk, Vector3I chunkPos)
    {
        // Trees may cross horizontal and vertical chunk boundaries. Every
        // chunk independently reconstructs the same tree from a per-column
        // seed, then writes only the pieces belonging to itself.
        int chunkMinX = chunkPos.X * Chunk.SIZE;
        int chunkMinZ = chunkPos.Z * Chunk.SIZE;
        int chunkMinY = chunkPos.Y * Chunk.HEIGHT;
        int chunkMaxY = chunkMinY + Chunk.HEIGHT - 1;

        // Most vertical chunks are nowhere near the terrain surface. A quick
        // 3x3 surface sample avoids re-scanning tree candidates in deep caves
        // and high empty sky chunks while still allowing cross-chunk crowns.
        int minSurface = int.MaxValue;
        int maxSurface = int.MinValue;
        for (int sx = -6; sx <= Chunk.SIZE + 6; sx += 14)
        for (int sz = -6; sz <= Chunk.SIZE + 6; sz += 14)
        {
            int sampled = GetSurfaceHeight(chunkMinX + sx, chunkMinZ + sz);
            minSurface = Mathf.Min(minSurface, sampled);
            maxSurface = Mathf.Max(maxSurface, sampled);
        }
        if (chunkMinY > maxSurface + 24 || chunkMaxY < minSurface + 1)
            return;

        for (int worldX = chunkMinX - 6; worldX < chunkMinX + Chunk.SIZE + 6; worldX++)
        {
            for (int worldZ = chunkMinZ - 6; worldZ < chunkMinZ + Chunk.SIZE + 6; worldZ++)
            {
                // Stable per-column random stream: pre-filter with the
                // maximum biome chance before doing expensive surface-noise work.
                ulong seed = unchecked((ulong)(
                    (long)Seed * 6364136223846793005L ^
                    (long)worldX * 1442695040888963407L ^
                    (long)worldZ * 22695477L));
                var rng = new RandomNumberGenerator { Seed = seed };
                float treeRoll = rng.Randf();
                if (treeRoll > 0.025f)
                    continue;

                int surfaceY = GetSurfaceHeight(worldX, worldZ);
                if (surfaceY <= WaterLevel)
                    continue;

                float temp = GetWrappedNoise2D(_biomeTemp, worldX, worldZ);
                float humidity = GetWrappedNoise2D(_biomeHumid, worldX, worldZ);
                Biome biome = GetBiome(temp, humidity, surfaceY, worldX, worldZ);
                if (biome == Biome.Desert || biome == Biome.Beach)
                    continue;

                float treeChance = biome == Biome.Jungle ? 0.025f
                    : biome == Biome.Forest ? 0.015f : 0.008f;
                if (treeRoll > treeChance)
                    continue;

                float speciesRoll = rng.Randf();
                bool isPine = temp < -0.28f ||
                    (biome == Biome.Forest && speciesRoll < 0.25f);
                bool isBirch = !isPine &&
                    biome == Biome.Forest && speciesRoll < 0.62f;

                string logId = isPine ? "pine_small_log"
                    : isBirch ? "birch_small_log" : "oak_log";
                string leavesId = isPine ? "pine_leaves"
                    : isBirch ? "birch_leaves" : "oak_leaves";
                byte leafMask = (isPine || isBirch) ? (byte)0x0F : (byte)0xFF;

                int trunkHeight = isPine ? rng.RandiRange(9, 13)
                    : isBirch ? rng.RandiRange(8, 12)
                    : rng.RandiRange(6, 9);
                int treeTop = isPine ? surfaceY + trunkHeight + 6
                    : isBirch ? surfaceY + trunkHeight + 2
                    : surfaceY + trunkHeight + 4;
                if (treeTop < chunkMinY || surfaceY + 1 > chunkMaxY)
                    continue;

                Vector3I basePosition = new(worldX, surfaceY + 1, worldZ);

                // Trunk: the first leaves are never below the fifth full
                // trunk block for any of the three mature natural variants.
                for (int y = 0; y < trunkHeight; y++)
                    SetGeneratedTreeBlock(
                        chunk, chunkPos,
                        basePosition + Vector3I.Up * y,
                        logId, 0xFF);

                if (isPine)
                {
                    int[] radii = { 3, 3, 2, 2, 2, 1, 1, 0 };
                    int firstLayerY = trunkHeight - 3;
                    for (int layer = 0; layer < radii.Length; layer++)
                    {
                        int radius = radii[layer];
                        int y = firstLayerY + layer;
                        for (int ox = -radius; ox <= radius; ox++)
                        for (int oz = -radius; oz <= radius; oz++)
                        {
                            if (radius > 1 && Mathf.Abs(ox) == radius && Mathf.Abs(oz) == radius)
                                continue;
                            Vector3I position = basePosition + new Vector3I(ox, y, oz);
                            if (ox == 0 && oz == 0)
                                SetGeneratedTreeBlock(chunk, chunkPos, position, logId, 0xFF);
                            else
                                SetGeneratedTreeBlock(chunk, chunkPos, position, leavesId, leafMask);
                        }
                    }
                    SetGeneratedTreeBlock(
                        chunk, chunkPos,
                        basePosition + Vector3I.Up * (firstLayerY + radii.Length),
                        leavesId, leafMask);
                }
                else if (isBirch)
                {
                    // Korean-inspired birch: tall pale trunk, layered umbrella
                    // crown, and graceful outward/downward branch fans.
                    int branchY = trunkHeight - 2;
                    Vector2I[] directions =
                    {
                        new(1, 0), new(-1, 0), new(0, 1), new(0, -1),
                        new(1, 1), new(-1, 1), new(1, -1), new(-1, -1)
                    };
                    for (int i = directions.Length - 1; i > 0; i--)
                    {
                        int swapIndex = rng.RandiRange(0, i);
                        (directions[i], directions[swapIndex]) = (directions[swapIndex], directions[i]);
                    }
                    int branchCount = rng.RandiRange(5, 8);
                    for (int i = 0; i < branchCount; i++)
                    {
                        Vector2I direction = directions[i];
                        int length = rng.RandiRange(2, 3);
                        Vector3I offset = new(direction.X * length, 0, direction.Y * length);
                        AddGeneratedBranch(chunk, chunkPos, basePosition, offset, branchY, logId);
                        Vector3I tip = basePosition + new Vector3I(offset.X, branchY, offset.Z);
                        AddGeneratedLeafPuff(chunk, chunkPos, tip, leavesId, leafMask, rng.RandiRange(1, 2));
                    }

                    AddGeneratedLeafPuff(
                        chunk, chunkPos,
                        basePosition + Vector3I.Up * (trunkHeight - 1),
                        leavesId, leafMask, 2);
                    AddGeneratedLeafPuff(
                        chunk, chunkPos,
                        basePosition + Vector3I.Up * trunkHeight,
                        leavesId, leafMask, 2);
                }
                else
                {
                    // Big oak: one crown split into 3-7 rounded leaf "poofs".
                    // A top puff plus several branch-end puffs gives the
                    // broad, fluffy silhouette of a mature large oak.
                    int puffCount = rng.RandiRange(3, 7);
                    SetGeneratedTreeBlock(
                        chunk, chunkPos,
                        basePosition + Vector3I.Up * trunkHeight,
                        logId, 0xFF);
                    AddGeneratedLeafPuff(
                        chunk, chunkPos,
                        basePosition + Vector3I.Up * (trunkHeight + 1),
                        leavesId, leafMask, rng.RandiRange(2, 3));

                    int branchY = trunkHeight - 2;
                    for (int puff = 1; puff < puffCount; puff++)
                    {
                        float angle = rng.Randf() * Mathf.Tau;
                        int branchLength = rng.RandiRange(2, 3);
                        int offsetX = Mathf.RoundToInt(Mathf.Cos(angle) * branchLength);
                        int offsetZ = Mathf.RoundToInt(Mathf.Sin(angle) * branchLength);
                        int puffY = trunkHeight + rng.RandiRange(0, 2);
                        Vector3I offset = new(offsetX, 0, offsetZ);
                        AddGeneratedBranch(chunk, chunkPos, basePosition, offset, branchY, logId);
                        for (int branchStepY = branchY; branchStepY <= puffY; branchStepY++)
                            SetGeneratedTreeBlock(
                                chunk, chunkPos,
                                basePosition + new Vector3I(offsetX, branchStepY, offsetZ),
                                logId, 0xFF);
                        AddGeneratedLeafPuff(
                            chunk, chunkPos,
                            basePosition + new Vector3I(offsetX, puffY, offsetZ),
                            leavesId, leafMask, rng.RandiRange(2, 3));
                    }
                }
            }
        }
    }

    public IEnumerable<Chunk> GetLoadedChunks() => _chunks.Values;

    public bool IsWorldPositionLoaded(Vector3I worldPos)
    {
        return _chunks.ContainsKey(WorldToChunk(worldPos));
    }

    public Vector3 GetLiquidFlowVectorAtWorld(Vector3I worldPos)
    {
        return _liquidManager?.GetFlowVector(NormalizeWorldBlockPosition(worldPos)) ?? Vector3.Zero;
    }

    public void NotifyLiquidChanged(Vector3I worldPos)
    {
        if (_liquidManager == null) return;

        _liquidManager.Enqueue(NormalizeWorldBlockPosition(worldPos));
        _liquidManager.Enqueue(NormalizeWorldBlockPosition(worldPos + new Vector3I(1, 0, 0)));
        _liquidManager.Enqueue(NormalizeWorldBlockPosition(worldPos + new Vector3I(-1, 0, 0)));
        _liquidManager.Enqueue(NormalizeWorldBlockPosition(worldPos + new Vector3I(0, 1, 0)));
        _liquidManager.Enqueue(NormalizeWorldBlockPosition(worldPos + new Vector3I(0, -1, 0)));
        _liquidManager.Enqueue(NormalizeWorldBlockPosition(worldPos + new Vector3I(0, 0, 1)));
        _liquidManager.Enqueue(NormalizeWorldBlockPosition(worldPos + new Vector3I(0, 0, -1)));
    }

    public bool IsChunkWithinSimulationDistance(Vector3I chunkPosition)
    {
        if (_player == null || !GodotObject.IsInstanceValid(_player))
            return false;

        Vector3I playerChunk = WorldToChunk(_player.GlobalPosition);
        int dx = WorldType == WorldGenType.ChunkTest9x9
            ? chunkPosition.X - playerChunk.X
            : WrappedChunkDelta(chunkPosition.X, playerChunk.X);
        int dz = WorldType == WorldGenType.ChunkTest9x9
            ? chunkPosition.Z - playerChunk.Z
            : WrappedChunkDelta(chunkPosition.Z, playerChunk.Z);
        int dy = Mathf.Abs(chunkPosition.Y - playerChunk.Y);

        return dx * dx + dz * dz <=
                   SimulationHorizontalRadius * SimulationHorizontalRadius &&
               dy <= SimulationVerticalRadius;
    }

    private Vector3I NormalizeWorldBlockPosition(Vector3I worldPos)
    {
        if (WorldType == WorldGenType.ChunkTest9x9)
            return worldPos;
        return new Vector3I(
            WrapWorldBlockCoordinate(worldPos.X),
            worldPos.Y,
            WrapWorldBlockCoordinate(worldPos.Z));
    }

    public BlockState GetBlockAtWorld(Vector3I worldPos)
    {
        worldPos = NormalizeWorldBlockPosition(worldPos);
        Vector3I chunkPos = WorldToChunk(worldPos);
        if (!_chunks.TryGetValue(chunkPos, out Chunk chunk))
            return BlockState.Air;

        int localX = worldPos.X - chunkPos.X * Chunk.SIZE;
        int localY = worldPos.Y - chunkPos.Y * Chunk.HEIGHT;
        int localZ = worldPos.Z - chunkPos.Z * Chunk.SIZE;

        return chunk.GetBlock(localX, localY, localZ);
    }



    public void ExplodeAtWorld(Vector3I center, float radius = 3f, float playerDamage = 0f)
    {
        int extent = Mathf.CeilToInt(radius);
        float radiusSquared = radius * radius;
        Player dropOwner = GetTree().GetFirstNodeInGroup("player") as Player;
        for (int x = center.X - extent; x <= center.X + extent; x++)
        for (int y = center.Y - extent; y <= center.Y + extent; y++)
        for (int z = center.Z - extent; z <= center.Z + extent; z++)
        {
            int dx = x - center.X;
            int dy = y - center.Y;
            int dz = z - center.Z;
            float distanceSquared = dx * dx + dy * dy + dz * dz;
            if (distanceSquared > radiusSquared)
                continue;

            Vector3I worldPos = new Vector3I(x, y, z);
            BlockState block = GetBlockAtWorld(worldPos);
            if (block.IsAir() || block.BlockId == "bedrock")
                continue;

            // Explosions drop the same item(s) the block would yield when
            // mined, before the terrain cell is cleared.
            if (dropOwner != null && GodotObject.IsInstanceValid(dropOwner))
            {
                Vector3 dropPosition = new Vector3(
                    worldPos.X + 0.5f,
                    worldPos.Y + 0.5f,
                    worldPos.Z + 0.5f);
                dropOwner.SpawnExplosionBlockDrop(block, dropPosition);
            }

            SetBlockAtWorld(worldPos, BlockState.Air);
        }

        if (playerDamage > 0f)
        {
            foreach (Node node in GetTree().GetNodesInGroup("player"))
            {
                if (node is not Player player || !GodotObject.IsInstanceValid(player))
                    continue;

                Vector3 explosionCenter = new Vector3(
                    center.X + 0.5f,
                    center.Y + 0.5f,
                    center.Z + 0.5f);
                float distance = player.GlobalPosition.DistanceTo(explosionCenter);
                if (distance >= radius)
                    continue;

                float damageScale = 1f - Mathf.Clamp(distance / radius, 0f, 1f);
                player.TakeDamage(playerDamage * damageScale, null, "Explosion");
            }
        }

        GD.Print($"[Explosion] At {center}, radius {radius}, player damage {playerDamage}.");
    }

    public void SetBlockAtWorld(Vector3I worldPos, BlockState state)
    {
        worldPos = NormalizeWorldBlockPosition(worldPos);
        Vector3I chunkPos = WorldToChunk(worldPos);
        if (!_chunks.TryGetValue(chunkPos, out Chunk chunk))
        {
            if (state.IsAir() || !_knownEmptyChunks.Remove(chunkPos))
                return;

            // A player may build into a coordinate-only empty chunk.
            // Materialize it only when a real block is placed there.
            chunk = CreateEmptyChunkForEdit(chunkPos);
        }

        int localX = worldPos.X - chunkPos.X * Chunk.SIZE;
        int localY = worldPos.Y - chunkPos.Y * Chunk.HEIGHT;
        int localZ = worldPos.Z - chunkPos.Z * Chunk.SIZE;

        BlockState previous = chunk.GetBlock(localX, localY, localZ);

        // If the selected checkpoint pile is actually broken or replaced
        // by a non-kindling block, release its saved respawn reference.
        if (CampfireUtils.IsKindling(previous) &&
            !CampfireUtils.IsKindling(state) &&
            TryLoadCampfireRespawn(out Vector3I savedCampfire) &&
            savedCampfire == worldPos)
        {
            ClearCampfireRespawn();
        }

        chunk.SetBlock(localX, localY, localZ, state);
        TrackFireAndCampfireState(worldPos, previous, state);
    }

    private void TrackFireAndCampfireState(Vector3I worldPos, BlockState previous, BlockState next)
    {
        worldPos = NormalizeWorldBlockPosition(worldPos);
        if (next.BlockId == "fire")
        {
            _activeFirePositions.Add(worldPos);
            if (previous.BlockId != "fire" || !_fireAges.ContainsKey(worldPos))
                _fireAges[worldPos] = 0;
        }
        else
        {
            _activeFirePositions.Remove(worldPos);
            _fireAges.Remove(worldPos);
        }

        if (CampfireUtils.IsLit(next))
            _activeCampfirePositions.Add(worldPos);
        else
            _activeCampfirePositions.Remove(worldPos);
    }

    private void ProcessFireAndCampfireTicks(float delta)
    {
        _fireTickAccumulator += delta;
        while (_fireTickAccumulator >= FireSpreadTickSeconds)
        {
            _fireTickAccumulator -= FireSpreadTickSeconds;
            ProcessNormalFireSpreadTick();
        }

        _campfireCookAccumulator += delta;
        while (_campfireCookAccumulator >= CampfireCookTickSeconds)
        {
            _campfireCookAccumulator -= CampfireCookTickSeconds;
            ProcessCampfireCookingTick(CampfireCookTickSeconds);
        }
    }

    private static bool TryGetFeatureValue(BlockState state, string prefix, out string value)
    {
        if (state.Features != null)
        {
            foreach (string feature in state.Features)
            {
                if (feature != null && feature.StartsWith(prefix, StringComparison.Ordinal))
                {
                    value = feature.Substring(prefix.Length);
                    return true;
                }
            }
        }

        value = "";
        return false;
    }

    private static void SetFeatureValue(ref BlockState state, string prefix, string value)
    {
        var features = new List<string>();
        if (state.Features != null)
        {
            foreach (string feature in state.Features)
                if (feature == null || !feature.StartsWith(prefix, StringComparison.Ordinal))
                    features.Add(feature);
        }
        features.Add(prefix + value);
        state.Features = features.ToArray();
    }

    private static void RemoveFeatureByPrefix(ref BlockState state, string prefix)
    {
        if (state.Features == null)
            return;
        var features = new List<string>();
        foreach (string feature in state.Features)
            if (feature == null || !feature.StartsWith(prefix, StringComparison.Ordinal))
                features.Add(feature);
        state.Features = features.ToArray();
    }

    private static bool IsFireFlammable(BlockState state)
    {
        if (state.IsAir() || state.BlockId == "fire" || state.BlockId == "bedrock")
            return false;
        if (CampfireUtils.IsLit(state))
            return false;
        return BlockRegistry.Instance?.GetBlock(state.BlockId)?.IsFlammable == true;
    }

    private Vector3I FindFireCellBesideFlammableBlock(Vector3I target)
    {
        Vector3I[] candidates =
        {
            target + Vector3I.Up,
            target + new Vector3I(-1, 0, 0),
            target + new Vector3I(1, 0, 0),
            target + new Vector3I(0, 0, -1),
            target + new Vector3I(0, 0, 1)
        };

        foreach (Vector3I candidate in candidates)
            if (GetBlockAtWorld(candidate).IsAir())
                return candidate;

        return new Vector3I(int.MinValue, int.MinValue, int.MinValue);
    }

    private static bool TryParseFireTarget(string value, out Vector3I target)
    {
        target = Vector3I.Zero;
        string[] parts = value.Split(',');
        if (parts.Length != 3 ||
            !int.TryParse(parts[0], out int x) ||
            !int.TryParse(parts[1], out int y) ||
            !int.TryParse(parts[2], out int z))
            return false;

        target = new Vector3I(x, y, z);
        return true;
    }

    private void ProcessNormalFireSpreadTick()
    {
        if (_activeFirePositions.Count == 0)
            return;

        var fires = new List<Vector3I>(_activeFirePositions);
        foreach (Vector3I firePos in fires)
        {
            BlockState fire = GetBlockAtWorld(firePos);
            if (fire.BlockId != "fire")
            {
                _activeFirePositions.Remove(firePos);
                _fireAges.Remove(firePos);
                continue;
            }

            int age = _fireAges.TryGetValue(firePos, out int previousAge)
                ? previousAge + 1
                : 1;
            _fireAges[firePos] = age;

            bool changedFireFeatures = false;
            if (age >= 2 && TryGetFeatureValue(fire, "fire:burn=", out string burnValue) &&
                TryParseFireTarget(burnValue, out Vector3I burnTarget))
            {
                BlockState targetBlock = GetBlockAtWorld(burnTarget);
                if (IsFireFlammable(targetBlock))
                    SetBlockAtWorld(burnTarget, BlockState.Air);
                RemoveFeatureByPrefix(ref fire, "fire:burn=");
                changedFireFeatures = true;
            }

            var nearbyFuelTargets = new List<Vector3I>();
            for (int dx = -1; dx <= 1; dx++)
            for (int dy = -1; dy <= 3; dy++)
            for (int dz = -1; dz <= 1; dz++)
            {
                if (dx == 0 && dy == 0 && dz == 0)
                    continue;

                Vector3I targetPos = firePos + new Vector3I(dx, dy, dz);
                if (IsFireFlammable(GetBlockAtWorld(targetPos)))
                    nearbyFuelTargets.Add(targetPos);
            }

            bool hasNearbyFuel = nearbyFuelTargets.Count > 0;
            // Limit each flame to at most one new ignition per update. With
            // 2.25-second updates and a 60% chance, dense wood spreads steadily
            // without racing through a forest as quickly as vanilla fire.
            if (hasNearbyFuel && GD.Randf() < 0.60f)
            {
                int pick = Mathf.Clamp((int)(GD.Randf() * nearbyFuelTargets.Count),
                    0, nearbyFuelTargets.Count - 1);
                Vector3I targetPos = nearbyFuelTargets[pick];
                Vector3I newFirePos = FindFireCellBesideFlammableBlock(targetPos);
                if (newFirePos.X != int.MinValue && newFirePos != firePos &&
                    GetBlockAtWorld(newFirePos).IsAir())
                {
                    var newFire = new BlockState("fire");
                    newFire.AddFeature($"fire:burn={targetPos.X},{targetPos.Y},{targetPos.Z}");
                    SetBlockAtWorld(newFirePos, newFire);
                }
            }

            // Every ordinary flame has a short lifetime, even when surrounded
            // by fuel. This lets it spread and burn nearby blocks, then fade
            // away instead of leaving a permanent fire-shaped copy of a tree.
            // Flames over empty ground can disappear sooner.
            if (age >= 5 ||
                (!hasNearbyFuel && age >= 2 && GD.Randf() < 0.5f))
            {
                SetBlockAtWorld(firePos, BlockState.Air);
                continue;
            }

            if (changedFireFeatures)
                SetBlockAtWorld(firePos, fire);
        }
    }

    private static int GetOakPileLogCount(BlockState pile)
    {
        return CampfireUtils.GetLogCount(pile);
    }

    private static void GetCampfireSlotCenter(int slot, out float centerX, out float centerZ)
    {
        centerX = (slot % 2) == 0 ? 0.1875f : 0.8125f;
        centerZ = (slot / 2) == 0 ? 0.1875f : 0.8125f;
    }

    public static int GetCampfireSlotTopPixels(int slot, int pileCount)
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

    private void ProcessCampfireCookingTick(float elapsedSeconds)
    {
        if (_activeCampfirePositions.Count == 0 || RecipeManager.Instance == null)
            return;

        var campfires = new List<Vector3I>(_activeCampfirePositions);
        foreach (Vector3I campfirePos in campfires)
        {
            BlockState pile = GetBlockAtWorld(campfirePos);
            if (!CampfireUtils.IsLit(pile))
            {
                _activeCampfirePositions.Remove(campfirePos);
                continue;
            }

            bool changed = false;
            var completed = new List<(int Slot, string ResultId)>();
            for (int slot = 0; slot < 4; slot++)
            {
                string slotPrefix = $"campfire:slot{slot}=";
                if (!TryGetFeatureValue(pile, slotPrefix, out string inputId))
                    continue;

                if (RecipeManager.Instance == null ||
                    !RecipeManager.Instance.TryGetCampfireCookingRecipe(
                        inputId, out string resultId, out float cookTimeSeconds))
                    continue;

                string timePrefix = $"campfire:time{slot}=";
                float elapsed = 0f;
                if (TryGetFeatureValue(pile, timePrefix, out string timeText))
                    float.TryParse(timeText, NumberStyles.Float, CultureInfo.InvariantCulture, out elapsed);

                elapsed += elapsedSeconds;
                if (elapsed >= cookTimeSeconds)
                {
                    RemoveFeatureByPrefix(ref pile, slotPrefix);
                    RemoveFeatureByPrefix(ref pile, timePrefix);
                    completed.Add((slot, resultId));
                }
                else
                {
                    SetFeatureValue(ref pile, timePrefix,
                        elapsed.ToString("0.###", CultureInfo.InvariantCulture));
                }
                changed = true;
            }

            if (changed)
                SetBlockAtWorld(campfirePos, pile);

            foreach (var cooked in completed)
            {
                int pileCount = GetOakPileLogCount(pile);
                GetCampfireSlotCenter(cooked.Slot, out float x, out float z);
                int topPixels = GetCampfireSlotTopPixels(cooked.Slot, pileCount);
                Vector3 dropPosition = new(
                    campfirePos.X + x,
                    campfirePos.Y + topPixels / 16f + 0.16f,
                    campfirePos.Z + z);
                if (_player is Player player && GodotObject.IsInstanceValid(player))
                    player.SpawnCampfireCookedDrop(cooked.ResultId, dropPosition, cooked.Slot);
            }
        }
    }

    // Used for organic/natural block changes (e.g. grass spreading across
    // a chunk boundary) that should NOT be persisted as a save
    // modification - consistent with how grass spreading within a single
    // chunk already behaves (natural growth regenerates on its own rather
    // than bloating save files with every spread event). If no chunk is
    // currently loaded at the target world position (e.g. right at the
    // edge of the loaded world), this silently does nothing.
    public void SetBlockAtWorldNaturalGrowth(Vector3I worldPos, BlockState state)
    {
        worldPos = NormalizeWorldBlockPosition(worldPos);
        Vector3I chunkPos = WorldToChunk(worldPos);
        if (!_chunks.TryGetValue(chunkPos, out Chunk chunk))
            return;

        int localX = worldPos.X - chunkPos.X * Chunk.SIZE;
        int localY = worldPos.Y - chunkPos.Y * Chunk.HEIGHT;
        int localZ = worldPos.Z - chunkPos.Z * Chunk.SIZE;

        chunk.SetBlockNaturalGrowth(localX, localY, localZ, state);
    }
}