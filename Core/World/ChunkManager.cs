using Godot;
using System;
using System.Collections.Generic;
using System.Diagnostics;

public enum WorldGenType { Normal, Flat, SkyIslands, OneBlock, ChunkTest }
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
    [Export] public float CaveThreshold = 0.16f; // tunnel width - higher = fatter tunnels, lower = thinner. Keep this modest for a beta-accurate look; big values start looking like open caverns instead of worm tunnels.

    // ---- ORE SETTINGS ----
    // Ores are no longer their own block type. Each one is a Feature tag
    // ("ore:coal", "ore:iron", etc.) that gets stamped onto whatever solid
    // block generation already picked for that spot (stone, rock, dirt,
    // gravel, or now any geology-layer block...). BlockRegistry/Chunk.cs
    // render the ore as a transparent overlay texture on top of the host
    // block's normal texture, and breaking the block drops BOTH the host
    // block and the ore item.
    //
    // Ore placement works like actual Minecraft: each chunk rolls a small
    // number of "vein attempts" per ore. Each attempt picks a random spot
    // in that ore's Y range and grows a connected blob of roughly VeinSize
    // blocks outward from it via a short random walk - so ore always shows
    // up as a compact pocket, never as scattered single blocks, and it's
    // bounded/predictable by construction (no noise curve to miscalibrate).
    //
    // Ores is a plain list now (see OreVeinDef.cs) instead of one block of
    // four [Export] fields per ore - add/remove/reorder ores straight in
    // the Inspector, no code changes needed. List order = claim priority
    // when two ores' Y ranges overlap (first in the list wins that spot),
    // so rarer ores are listed first by default, same as before.
    [ExportGroup("Ore Generation")]
    [Export] public Godot.Collections.Array<OreVeinDef> Ores = new Godot.Collections.Array<OreVeinDef>
    {
        new OreVeinDef { OreId = "mithril", StartY = 10,  Depth = 5,   VeinSize = 4,  VeinsPerChunk = 0.06f }, // rarest/deepest - lives right down near bedrock, rarer than diamond
        new OreVeinDef { OreId = "diamond", StartY = 16,  Depth = 11,  VeinSize = 6,  VeinsPerChunk = 0.25f },
        new OreVeinDef { OreId = "gold",    StartY = 32,  Depth = 27,  VeinSize = 7,  VeinsPerChunk = 0.8f },
        new OreVeinDef { OreId = "copper",  StartY = 110, Depth = 90,  VeinSize = 8,  VeinsPerChunk = 2.5f }, // paired with Tin for early bronze-age crafting
        new OreVeinDef { OreId = "tin",     StartY = 110, Depth = 90,  VeinSize = 8,  VeinsPerChunk = 2.5f },
        new OreVeinDef { OreId = "iron",    StartY = 64,  Depth = 59,  VeinSize = 9,  VeinsPerChunk = 3f },
        new OreVeinDef { OreId = "coal",    StartY = 128, Depth = 123, VeinSize = 16, VeinsPerChunk = 5f },
    };

    // Obsidian stays a normal standalone block (not an overlay ore) - keeps
    // its original noise-threshold placement, untouched by the rework above.
    [Export] public int ObsidianMinY = 5;  // kept just above the bedrock layer (Y0-3), which is handled separately and never rolls for ore - that's why it wasn't showing up before
    [Export] public int ObsidianMaxY = 20;
    [Export] public float ObsidianRarity = 0.42f;

    [Export] public float RockPatchRarity = 0.52f; // "rock" (cobblestone-style) patches - higher = rarer/smaller patches
    [Export] public float DirtPatchRarity = 0.60f; // rare underground dirt patches - higher = rarer/smaller patches
    [Export] public float ClayPatchRarity = 0.58f; // underground clay patches (separate from beach clay) - higher = rarer/smaller patches
    private FastNoiseLite _clayPatchNoise = new FastNoiseLite();

    // ---- ORE HINT ROCKS ----
    // Small non-block pebbles that can spawn on the grass surface, hinting
    // that a matching vein exists somewhere underneath. Only "natural" ores
    // get a hint rock (coal/iron/tin/copper + flint for gravel) - gold,
    // diamond, and mithril stay hidden, no surface tell.
    [ExportGroup("Ore Hint Rocks")]
    [Export] public float RockSpawnChance = 0.01f; // rolled per grass column, per matching vein found below it
    [Export] public int RockProbeDepth = 24;        // how far below the surface to check for a vein before giving up on that column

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
    private readonly Queue<Chunk> _chunkMeshRebuildQueue = new();
    private readonly HashSet<Chunk> _chunkMeshRebuildSet = new();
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
    private const int MaxOceanDepthBelowSeaLevel = 20; // how far below sea level natural water basins are allowed to go; anything carved out deeper than this (i.e. caves) stays dry instead of flooding

    private FastNoiseLite _lowNoise = new FastNoiseLite();
    private FastNoiseLite _highNoise = new FastNoiseLite();
    private FastNoiseLite _selectorNoise = new FastNoiseLite();
    private FastNoiseLite _depthNoise = new FastNoiseLite(); // beta-style per-column heightmap ("Depth" noise) - decides how much this column's general ground level rises/dips from WaterLevel
    private FastNoiseLite _mountainAreaNoise = new FastNoiseLite(); // large, slow-moving regions that decide Alpha Mountains (normal) vs Beta Mountains (amplified) areas

    private FastNoiseLite _biomeTemp = new FastNoiseLite();
    private FastNoiseLite _biomeHumid = new FastNoiseLite();

    private FastNoiseLite _oreNoise = new FastNoiseLite();
    private FastNoiseLite _outcropNoise = new FastNoiseLite();
    private FastNoiseLite _cliffNoise = new FastNoiseLite();
    private FastNoiseLite _overhangNoise = new FastNoiseLite();
    private FastNoiseLite _skyIslandNoise = new FastNoiseLite();
    private FastNoiseLite _skyIslandSelector = new FastNoiseLite();

    private FastNoiseLite _caveNoiseA = new FastNoiseLite();
    private FastNoiseLite _caveNoiseB = new FastNoiseLite();
    private FastNoiseLite _caveRadiusNoise = new FastNoiseLite(); // makes tunnel width drift wider/narrower along their length, like a worm's radius changing as it burrows

    private FastNoiseLite _obsidianNoise = new FastNoiseLite();
    private FastNoiseLite _rockPatchNoise = new FastNoiseLite();
    private FastNoiseLite _dirtPatchNoise = new FastNoiseLite();
    private RandomNumberGenerator _oreVeinRng = new RandomNumberGenerator(); // deterministic per-chunk RNG that rolls and places ore veins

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
        new GeologyLayerDef { LayerName = "Deepstone",     BlockOptions = new string[] { "deep_stone" } },
        new GeologyLayerDef { LayerName = "Denser Stone", BlockOptions = new string[] { "denser_stone" } },
        new GeologyLayerDef { LayerName = "Stone",       BlockOptions = new string[] { "stone" } },
        new GeologyLayerDef { LayerName = "Soft Stone",  BlockOptions = new string[] { "soft_stone" } },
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
        // Pull this world's settings from its save data before noise gets configured below.
        // Falls back to the [Export] defaults above if there's no active world (e.g. running
        // this scene directly instead of going through the main menu).
        var activeWorld = SaveManager.Instance?.LoadWorldMeta(SaveManager.Instance.ActiveWorldId);
        if (activeWorld != null)
        {
            Seed = unchecked((int)activeWorld.Seed);
            WorldType = ParseWorldType(activeWorld.Type);
            WorldTheme = ParseWorldTheme(activeWorld.Theme);
            GD.Print($"Loaded world '{activeWorld.DisplayName}' — seed {Seed}, type {WorldType}, theme {WorldTheme}");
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
        _biomeHumid.Frequency = 0.006f; // was 0.004f

        // NOTE: despite the name, _oreNoise is used for bedrock roughness
        // below, not ore veins - left as-is, unrelated to the ore rework.
        _oreNoise.NoiseType = FastNoiseLite.NoiseTypeEnum.Perlin;
        _oreNoise.Seed = 55555;
        _oreNoise.Frequency = 0.1f;

        _outcropNoise.NoiseType = FastNoiseLite.NoiseTypeEnum.Perlin;
        _outcropNoise.Seed = 54321;
        _outcropNoise.Frequency = 0.05f;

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

        // Ore veins are placed with plain RNG (GenerateOreVeins), not
        // noise, so they're bounded/predictable by construction - see the
        // Ore Generation export group for the tunable knobs.

        _obsidianNoise.NoiseType = FastNoiseLite.NoiseTypeEnum.Perlin;
        _obsidianNoise.Frequency = 0.12f;
        _obsidianNoise.Seed = Seed + 24;

        _rockPatchNoise.NoiseType = FastNoiseLite.NoiseTypeEnum.Perlin;
        _rockPatchNoise.Frequency = 0.08f;
        _rockPatchNoise.Seed = Seed + 25;

        _dirtPatchNoise.NoiseType = FastNoiseLite.NoiseTypeEnum.Perlin;
        _dirtPatchNoise.Frequency = 0.055f;
        _dirtPatchNoise.Seed = Seed + 26;

        _clayPatchNoise.NoiseType = FastNoiseLite.NoiseTypeEnum.Perlin;
        _clayPatchNoise.Frequency = 0.055f;
        _clayPatchNoise.Seed = Seed + 30;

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
        if (_player == null)
        {
            var found = GetTree().Root.FindChild("player", true, false);
            _player = found as Node3D;
        }

        if (_player != null)
        {
            // Restore the saved position BEFORE queuing the initial chunks.
            // Otherwise the loader builds a full spawn bubble at the default
            // origin, then has to throw that queue away and start again at
            // the saved location after the loading screen restores the player.
            Vector3? savedPosition = LoadPlayerPosition();
            _player.GlobalPosition = WorldType == WorldGenType.ChunkTest
                ? new Vector3(8, 120, 8)
                : savedPosition ?? new Vector3(8, 120, 8);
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
    var resource = BlockRegistry.Instance.GetBlock(block.BlockId);
    return resource == null || !resource.IsLiquid;
    
};
        SetProcess(true);
    }

    private WorldGenType ParseWorldType(string type) => type switch
    {
        "Flat" => WorldGenType.Flat,
        "Sky Islands" => WorldGenType.SkyIslands,
        "One Block" => WorldGenType.OneBlock,
        "Chunk Test" => WorldGenType.ChunkTest,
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

        if (_player == null)
        {
            var found = GetTree().Root.FindChild("player", true, false);
            _player = found as Node3D;
            if (_player == null) return;
        }

        // Keep the chunk window centered on the player. New chunks are
        // prioritized by distance, so the player can keep moving while the
        // outer world streams in behind them.
        Vector3I currentPlayerChunk = WorldToChunk(_player.GlobalPosition);
        if (currentPlayerChunk != _lastPlayerChunk)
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
            }
        }

        GD.Print("Inventory loaded (including saved tool durability).");
    }

    public void SavePlayerUiState(CraftingPanel craftingPanel, EquipmentPanel equipmentPanel)
    {
        DirAccess.MakeDirRecursiveAbsolute(PlayerSaveDirectory);
        var data = new Godot.Collections.Dictionary();
        data["crafting"] = craftingPanel?.GetSaveData() ?? new Godot.Collections.Dictionary();
        data["gear"] = equipmentPanel?.GetGearSaveData() ?? new Godot.Collections.Array();

        string path = PlayerSaveDirectory + "inventory_ui.json";
        using var file = FileAccess.Open(path, FileAccess.ModeFlags.Write);
        if (file == null)
        {
            GD.PrintErr("Could not save crafting/equipment contents: " + path);
            return;
        }
        file.StoreString(Json.Stringify(data));
        GD.Print("Crafting grid and equipped gear saved.");
    }

    public void LoadPlayerUiState(CraftingPanel craftingPanel, EquipmentPanel equipmentPanel)
    {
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

        GD.Print("Crafting grid and equipped gear loaded.");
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

    public void LoadChunkModifications(Chunk chunk, Vector3I chunkPos)
    {
        string fileName = $"{SaveDirectory}chunk_{chunkPos.X}_{chunkPos.Y}_{chunkPos.Z}.json";
        if (!FileAccess.FileExists(fileName)) return;

        using var file = FileAccess.Open(fileName, FileAccess.ModeFlags.Read);
        string json = file.GetAsText();

        var parsed = Json.ParseString(json).AsGodotDictionary();
        var mods = new Dictionary<Vector3I, BlockState>();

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

        chunk.ApplyModifications(mods);
    }

    public Chunk GetChunk(Vector3I chunkPos)
    {
        _chunks.TryGetValue(chunkPos, out Chunk chunk);
        return chunk;
    }

    public Vector3I WorldToChunk(Vector3 worldPos)
    {
        return new Vector3I(
            Mathf.FloorToInt(worldPos.X / Chunk.SIZE),
            Mathf.FloorToInt(worldPos.Y / Chunk.HEIGHT),
            Mathf.FloorToInt(worldPos.Z / Chunk.SIZE)
        );
    }

    private void UpdateChunks()
    {
        Vector3I playerChunk = _player != null
            ? WorldToChunk(_player.GlobalPosition)
            : Vector3I.Zero;

        _lastPlayerChunk = playerChunk;

        // Keep the requested vertical window inside the finite world even
        // if a saved player position is temporarily below bedrock or above
        // the build-height cap.
        int centerChunkY = Mathf.Clamp(playerChunk.Y, 0, 17);
        Vector3I loadCenterChunk = new Vector3I(
            playerChunk.X,
            centerChunkY,
            playerChunk.Z
        );

        // Cancel an unfinished chunk if the player has moved well beyond
        // it. Stale generation must never delay chunks around the new area.
        if (_activeChunkGeneration != null)
        {
            Vector3I activePos = _activeChunkGeneration.Position;
            if (Mathf.Abs(activePos.X - playerChunk.X) > RenderDistance + 1 ||
                Mathf.Abs(activePos.Z - playerChunk.Z) > RenderDistance + 1 ||
                (WorldType != WorldGenType.ChunkTest && Mathf.Abs(activePos.Y - playerChunk.Y) > VerticalRenderDistance + 1))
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

        int minY = WorldType == WorldGenType.ChunkTest ? 0 : Mathf.Max(0, centerChunkY - VerticalRenderDistance);
        int maxY = WorldType == WorldGenType.ChunkTest ? 17 : Mathf.Min(17, centerChunkY + VerticalRenderDistance);
        int minOffsetX = WorldType == WorldGenType.ChunkTest ? -playerChunk.X : -RenderDistance;
        int maxOffsetX = WorldType == WorldGenType.ChunkTest ? -playerChunk.X : RenderDistance;
        int minOffsetZ = WorldType == WorldGenType.ChunkTest ? -playerChunk.Z : -RenderDistance;
        int maxOffsetZ = WorldType == WorldGenType.ChunkTest ? -playerChunk.Z : RenderDistance;

        for (int x = minOffsetX; x <= maxOffsetX; x++)
        {
            for (int z = minOffsetZ; z <= maxOffsetZ; z++)
            {
                int targetChunkX = playerChunk.X + x;
                int targetChunkZ = playerChunk.Z + z;

                // Flat worlds are finite: exactly 100 x 100 chunks, centered
                // on world origin (chunk coordinates -50 through +49).
                // Other world types continue streaming without this boundary.
                if (WorldType == WorldGenType.Flat &&
                    (targetChunkX < -50 || targetChunkX > 49 ||
                     targetChunkZ < -50 || targetChunkZ > 49))
                    continue;
                int horizontalDistanceSquared = x * x + z * z;
                float horizontalRadius = Mathf.Max(1, RenderDistance);
                float verticalRadius = Mathf.Max(1, VerticalRenderDistance);

                for (int y = minY; y <= maxY; y++)
                {
                    int dy = y - centerChunkY;

                    float normalizedDistance =
                        horizontalDistanceSquared / (horizontalRadius * horizontalRadius) +
                        (dy * dy) / (verticalRadius * verticalRadius);

                    if (WorldType != WorldGenType.ChunkTest && normalizedDistance > 1f)
                        continue;

                    Vector3I chunkPos = new Vector3I(
                        playerChunk.X + x,
                        y,
                        playerChunk.Z + z
                    );

                    bool isInitialCore = WorldType == WorldGenType.ChunkTest ||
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

        if (WorldType != WorldGenType.ChunkTest)
        _knownEmptyChunks.RemoveWhere(pos =>
            Mathf.Abs(pos.X - playerChunk.X) > RenderDistance + 2 ||
            Mathf.Abs(pos.Z - playerChunk.Z) > RenderDistance + 2 ||
            Mathf.Abs(pos.Y - playerChunk.Y) > VerticalRenderDistance + 2);

        _chunksToLoad.Sort((a, b) =>
        {
            Vector3I da = a - loadCenterChunk;
            Vector3I db = b - loadCenterChunk;

            bool aIsCore = WorldType == WorldGenType.ChunkTest ||
                (Mathf.Abs(da.X) <= InitialLoadHorizontalRadius &&
                 Mathf.Abs(da.Z) <= InitialLoadHorizontalRadius &&
                 Mathf.Abs(da.Y) <= InitialLoadVerticalRadius);
            bool bIsCore = WorldType == WorldGenType.ChunkTest ||
                (Mathf.Abs(db.X) <= InitialLoadHorizontalRadius &&
                 Mathf.Abs(db.Z) <= InitialLoadHorizontalRadius &&
                 Mathf.Abs(db.Y) <= InitialLoadVerticalRadius);

            if (aIsCore != bIsCore)
                return aIsCore ? -1 : 1;

            float distA = da.X * da.X + da.Z * da.Z + da.Y * da.Y * 1.5f;
            float distB = db.X * db.X + db.Z * db.Z + db.Y * db.Y * 1.5f;
            return distA.CompareTo(distB);
        });

        var toUnload = new List<Vector3I>();
        float unloadHorizontalRadius = RenderDistance + 1f;
        float unloadVerticalRadius = VerticalRenderDistance + 1f;

        foreach (var pos in _chunks.Keys)
        {
            if (WorldType == WorldGenType.ChunkTest)
                break;

            int dx = pos.X - playerChunk.X;
            int dz = pos.Z - playerChunk.Z;
            int dy = pos.Y - centerChunkY;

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
    }

    public void QueueChunkMeshRebuild(Chunk chunk)
    {
        if (chunk == null ||
            !GodotObject.IsInstanceValid(chunk) ||
            !chunk.HasPendingMeshRebuild)
            return;

        if (_chunkMeshRebuildSet.Add(chunk))
            _chunkMeshRebuildQueue.Enqueue(chunk);
    }

    private void ProcessChunkMeshRebuildQueue()
    {
        // At most one queued neighbor/edit mesh is rebuilt per frame. A
        // single chunk upload can still take work, but a boundary arrival
        // can no longer trigger six full mesh builds on the same frame.
        int queuedAtStart = _chunkMeshRebuildQueue.Count;
        for (int i = 0; i < queuedAtStart; i++)
        {
            Chunk chunk = _chunkMeshRebuildQueue.Dequeue();
            _chunkMeshRebuildSet.Remove(chunk);

            if (chunk == null || !GodotObject.IsInstanceValid(chunk) ||
                !chunk.HasPendingMeshRebuild)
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
            if (_chunks.TryGetValue(chunkPos + offset, out Chunk neighbor) &&
                neighbor != null && GodotObject.IsInstanceValid(neighbor))
            {
                neighbor.RequestRebuild();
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
    }

    private void RequestChunkMeshRebuild(Vector3I chunkPos)
    {
        if (_chunks.TryGetValue(chunkPos, out Chunk neighbor) &&
            neighbor != null && GodotObject.IsInstanceValid(neighbor))
        {
            neighbor.RequestRebuild();
        }
    }

    private bool IsChunkGuaranteedEmpty(Vector3I chunkPos)
    {
        // Normal terrain has a hard stop line at Y=208, and water ends far
        // below it, so chunk Y=13 and above are always air.
        if (WorldType == WorldGenType.ChunkTest)
            return chunkPos.X != 0 || chunkPos.Z != 0 || chunkPos.Y >= 13;

        if (WorldType == WorldGenType.Normal)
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
        string savedChunkPath = $"{SaveDirectory}chunk_{chunkPos.X}_{chunkPos.Y}_{chunkPos.Z}.json";

        // Saved edits take precedence over the empty-world shortcut.
        if (guaranteedEmpty && !FileAccess.FileExists(savedChunkPath))
        {
            _knownEmptyChunks.Add(chunkPos);
            return;
        }

        _knownEmptyChunks.Remove(chunkPos);

        var chunk = new Chunk();
        chunk.SetChunkManager(this);
        AddChild(chunk);
        chunk.Initialize(chunkPos);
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

    private enum Biome { Plains, Forest, Desert, Beach }

    private Biome GetBiome(float temp, float humid, int surfaceY)
    {
        if (surfaceY < WaterLevel && surfaceY >= WaterLevel - 16) return Biome.Beach;

        if (WorldTheme == WorldGenTheme.OnlyForest) return Biome.Forest;
        if (WorldTheme == WorldGenTheme.OnlyDesert) return Biome.Desert;

        if (temp > 0.4f && humid < -0.1f) return Biome.Desert;
        if (humid > 0.1f) return Biome.Forest;
        return Biome.Plains;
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
        float radiusMod = 0.65f + 0.7f * Mathf.Clamp((_caveRadiusNoise.GetNoise3D(worldX, worldY, worldZ) + 1f) * 0.5f, 0f, 1f);

        // Winding tunnels: carved where two noise fields both land near
        // zero at the same spot - this intersection is what gives the
        // snaking, branching worm-tunnel shape.
        float caveA = _caveNoiseA.GetNoise3D(worldX, worldY * 1.6f, worldZ);
        float caveB = _caveNoiseB.GetNoise3D(worldX, worldY * 1.6f, worldZ);
        float caveValue = Mathf.Abs(caveA) + Mathf.Abs(caveB);

        return caveValue < CaveThreshold * bottomFade * radiusMod;
    }

    private bool IsNaturalSpringSpot(int worldX, int worldY, int worldZ)
    {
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

        float shape = _skyIslandNoise.GetNoise3D(worldX, worldY * 0.5f, worldZ);
        // Slow vertical banding so islands cluster into rough layers instead
        // of forming one continuous mess top to bottom.
        float bandNoise = _skyIslandSelector.GetNoise3D(worldX, worldY * 0.15f, worldZ);

        float density = (shape * 50f) - Mathf.Abs(bandNoise) * 80f + 10f;

        float overhang = _overhangNoise.GetNoise3D(worldX, worldY * 1.3f, worldZ);
        float surfaceCloseness = Mathf.Clamp(1f - Mathf.Abs(density) / 40f, 0f, 1f);
        density += overhang * 20f * surfaceCloseness;

        if (IsCave(worldX, worldY, worldZ, density))
            density = -1f;

        return density;
    }

    private NormalColumnNoise GetNormalColumnNoise(int worldX, int worldZ)
    {
        Vector2I key = new Vector2I(worldX, worldZ);

        if (_normalColumnNoiseCache.TryGetValue(key, out NormalColumnNoise cached))
            return cached;

        NormalColumnNoise values = new NormalColumnNoise
        {
            DepthSample = _depthNoise.GetNoise2D(worldX, worldZ),
            MountainAreaSample = _mountainAreaNoise.GetNoise2D(worldX, worldZ),
            BiomeTemp = _biomeTemp.GetNoise2D(worldX, worldZ),
            BiomeHumidity = _biomeHumid.GetNoise2D(worldX, worldZ)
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
        const float heightCenterSwing = 46f; // how many blocks the height center can rise/dip from the LAND baseline (below) - pushed up from beta's real ~12-below/4-above blocks for a bigger, "amplified" range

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
        float mountainGateStart = flatBaseline + 1f;
        float mountainGateEnd = flatBaseline + 14f;
        float mountainT = Mathf.Clamp((heightCenter - mountainGateStart) / (mountainGateEnd - mountainGateStart), 0f, 1f);
        mountainT = mountainT * mountainT * (3f - 2f * mountainT); // smoothstep
        // Plains areas still get a SMALL amount of shape variance (15%)
        // for gentle, natural-looking undulation - not perfectly
        // billiard-table flat - just nowhere near full mountain force.
        float mountainFactor = Mathf.Lerp(0.45f, 1f, mountainT);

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
        const float betaMountainsBonus = 32f; // ~2 chunks, per request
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
        float lower = _lowNoise.GetNoise3D(worldX, worldY * 0.5f, worldZ);
        float upper = _highNoise.GetNoise3D(worldX, worldY * 0.5f, worldZ);
        float main = Mathf.Clamp(_selectorNoise.GetNoise3D(worldX, worldY, worldZ) * 0.5f + 0.5f, 0f, 1f);
        float shape = Mathf.Lerp(lower, upper, main);

        // Dropped from 95f -> 75f. This noise is sampled per-block (much
        // higher frequency than the landBias/heightCenter noise above), so
        // at 95f it was punching enough small local dips through the
        // raised land baseline to still poke water/ponds through what
        // should have been solid, flat land. 75f keeps mountains/cliffs
        // punchy (still gets real amplification from the taper/cliff logic
        // below) while leaving the raised baseline actually dry in
        // typical/flat areas instead of getting undercut by local noise.
        const float shapeAmplitude = 75f;

        float distanceAboveCenter = worldY - heightCenter;
        if (distanceAboveCenter < 0f)
            distanceAboveCenter *= 4f; // flatten below the height center - calm oceans/lowlands, steep peaks above

        const float heightStretch = 0.42f; // how fast density falls off away from the height center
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
        float cliff = _cliffNoise.GetNoise3D(worldX, worldY * 0.3f, worldZ);
        if (Mathf.Abs(cliff) > 0.68f)
            density += cliff * shapeAmplitude * 0.30f * mountainFactor;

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
        float overhang = _overhangNoise.GetNoise3D(worldX, worldY, worldZ);
        float surfaceCloseness = Mathf.Clamp(1f - Mathf.Abs(density) / 70f, 0f, 1f);
        float overhangFactor = Mathf.Lerp(0.5f, 1f, mountainT);
        density += overhang * 32f * surfaceCloseness * overhangFactor;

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
        if (cacheable && (WorldType == WorldGenType.Normal || WorldType == WorldGenType.ChunkTest))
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

        int searchTop = (WorldType == WorldGenType.Normal || WorldType == WorldGenType.ChunkTest) ? 208 : 288;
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

    // ------------------------------------------------------------
    // FIRST: Check the actual loaded world.
    //
    // This includes player-built and player-destroyed blocks,
    // unlike GetSurfaceHeight(), which only looks at generated
    // terrain density.
    // ------------------------------------------------------------

    Vector3I chunkPos = WorldToChunk(
        new Vector3I(spawnX, 0, spawnZ)
    );

    if (_chunks.TryGetValue(chunkPos, out Chunk chunk))
    {
        int localX = spawnX - chunkPos.X * Chunk.SIZE;
        int localZ = spawnZ - chunkPos.Z * Chunk.SIZE;

        // Search from the top of the world downward.
        for (int worldY = 287; worldY >= 0; worldY--)
        {
            Vector3I worldPos = new Vector3I(
                spawnX,
                worldY,
                spawnZ
            );

            BlockState block = GetBlockAtWorld(worldPos);

            if (block.IsAir())
                continue;

            // Water isn't a valid place to spawn.
            if (block.BlockId == "water")
                continue;

            // Found the actual highest solid block.
            return new Vector3(
                spawnX + 0.5f,
                worldY + 2.0f,
                spawnZ + 0.5f
            );
        }
    }

    // ------------------------------------------------------------
    // FALLBACK:
    //
    // If the chunk isn't loaded yet, use the generated terrain
    // height so we still have a valid world spawn.
    // ------------------------------------------------------------

    int generatedSurfaceY =
        GetSurfaceHeight(spawnX, spawnZ);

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
        var key = new Vector2I(worldX, worldZ);
        if (_topsoilDepthCache.TryGetValue(key, out int cached))
            return cached;

        float n = (_topsoilNoise.GetNoise2D(worldX, worldZ) + 1f) * 0.5f; // remap -1..1 to 0..1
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

                NormalColumnNoise columnNoise = (WorldType == WorldGenType.Normal || WorldType == WorldGenType.ChunkTest)
                    ? GetNormalColumnNoise(worldX, worldZ)
                    : default;

                float temp = (WorldType == WorldGenType.Normal || WorldType == WorldGenType.ChunkTest)
                    ? columnNoise.BiomeTemp
                    : _biomeTemp.GetNoise2D(worldX, worldZ);
                float humid = (WorldType == WorldGenType.Normal || WorldType == WorldGenType.ChunkTest)
                    ? columnNoise.BiomeHumidity
                    : _biomeHumid.GetNoise2D(worldX, worldZ);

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
                        // Flat worlds skip this special low-Y bedrock/stone
                        // zone entirely (even though worldY<bedrockHeight
                        // is still true down here) so their single grass
                        // layer - now sitting right at Y=1, directly above
                        // the Y=0 bedrock - gets normal surface
                        // classification (grass) instead of being caught
                        // by this zone and turned into stone/bedrock.
                        float bedrockNoise = _oreNoise.GetNoise3D(worldX, worldY, worldZ);
                        if (!isSolid)
                        {
                            block = BlockState.Air;
                        }
                        else
                        {
                            block = bedrockNoise > 0f
                                ? new BlockState { BlockId = "bedrock", BitMask = 0xFF }
                                : new BlockState { BlockId = "stone", BitMask = 0xFF };
                        }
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
                            (WorldType == WorldGenType.Normal || WorldType == WorldGenType.ChunkTest) &&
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
                                : GetBiome(temp, humid, worldY);

                            if (depthToAir <= 1)
                            {
                                switch (biome)
                                {
                                    case Biome.Desert:
                                        block = new BlockState { BlockId = "sand", BitMask = 0xFF };
                                        break;
                                    case Biome.Beach:
                                        float clayNoise = _outcropNoise.GetNoise2D(worldX * 3f, worldZ * 3f);
                                        block = clayNoise > 0.6f
                                            ? new BlockState { BlockId = "clay", BitMask = 0xFF }
                                            : new BlockState { BlockId = "sand", BitMask = 0xFF };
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

                    chunk.SetBlockInternal(x, y, z, block);
                    yield return true;
                }
            }
        }

        // Feature passes are separated too, so they cannot all pile onto
        // the final voxel-generation frame.
        if (WorldType != WorldGenType.Flat)
        {
            GenerateOreVeins(chunk, chunkPos);
            yield return true;
        }

        GenerateTrees(chunk, chunkPos);
        yield return true;

        // Flowers and melons are skipped on Flat and One Block worlds.
        if (WorldType != WorldGenType.Flat && WorldType != WorldGenType.OneBlock)
        {
            SpawnMelons(chunk, chunkPos);
            yield return true;

            SpawnDecorations(chunk, chunkPos);
            yield return true;

            SpawnOreHintRocks(chunk, chunkPos);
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

    // Deep underground block choice: gravel/rock/dirt patches, plain stone
    // as the fallback, obsidian as its own separate standalone block. Ore
    // is NOT decided here anymore - GenerateOreVeins stamps ore Features
    // onto these blocks afterward, once the whole chunk is filled in.
    private BlockState GetUndergroundBlock(int worldX, int worldY, int worldZ)
    {
        if (worldY >= ObsidianMinY && worldY <= ObsidianMaxY &&
            _obsidianNoise.GetNoise3D(worldX, worldY, worldZ) > ObsidianRarity)
            return new BlockState { BlockId = "obsidian", BitMask = 0xFF };

        float gravelVal = _outcropNoise.GetNoise3D(worldX, worldY * 2f, worldZ);
        if (gravelVal > 0.45f)
            return new BlockState { BlockId = "gravel", BitMask = 0xFF };

        // Small, uncommon "rock" patches (your cobblestone-style block).
        float rockVal = _rockPatchNoise.GetNoise3D(worldX, worldY * 2f, worldZ + 9000f);
        if (rockVal > RockPatchRarity)
            return new BlockState { BlockId = "rock", BitMask = 0xFF };

        // Rare underground dirt patches, separate from the surface topsoil
        // layer - most cave walls should still read as stone, this is just
        // an occasional pocket to stumble across.
        float dirtVal = _dirtPatchNoise.GetNoise3D(worldX + 4000f, worldY * 2f, worldZ);
        if (dirtVal > DirtPatchRarity)
            return new BlockState { BlockId = "dirt", BitMask = 0xFF };

        // Underground clay patches - previously clay only showed up at
        // beaches. Same style as the gravel/rock/dirt patches above.
        float clayVal = _clayPatchNoise.GetNoise3D(worldX + 7000f, worldY * 2f, worldZ - 4000f);
        if (clayVal > ClayPatchRarity)
            return new BlockState { BlockId = "clay", BitMask = 0xFF };

        return new BlockState { BlockId = GetGeologyLayerBlockId(worldX, worldY, worldZ), BitMask = 0xFF };
    }

    // Picks which "crust" band worldY falls into (see the Geology Layers
    // export group above), then - if that band lists 2-3 BlockOptions -
    // which of those options wins at this exact spot, using big blobby
    // patches rather than per-block randomness.
    private string GetGeologyLayerBlockId(int worldX, int worldY, int worldZ)
    {
        if (Layers == null || Layers.Count == 0) return "stone";

        // Divide the playable underground (Y4 through the waterline) into
        // four equal-depth bands. Layers are ordered bottom-to-top, so
        // deepstone sits above bedrock and soft stone sits just below soil.
        const int bedrockTop = 4;
        int bandDepth = Mathf.Max(1, Mathf.CeilToInt((WaterLevel - bedrockTop) / (float)Layers.Count));
        int layerIndex = Mathf.Clamp((worldY - bedrockTop) / bandDepth, 0, Layers.Count - 1);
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
        float n = _geologyPatchNoise.GetNoise3D(
            (worldX + offset) * layer.PatchScale,
            worldY * layer.PatchScale,
            (worldZ - offset) * layer.PatchScale);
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

    // Rolls and places every ore's veins for this chunk, rarest first (so a
    // rare vein isn't silently skipped just because a common one already
    // claimed that spot). Called once per chunk, after the chunk's blocks
    // are already filled in.
    private void GenerateOreVeins(Chunk chunk, Vector3I chunkPos)
    {
        _oreVeinRng.Seed = (ulong)(chunkPos.X * 92821 ^ chunkPos.Z * 68917 ^ chunkPos.Y * 50331653 ^ 0x0FE571);

        // Loops over whatever's in the Ores list now - add/remove/reorder
        // ores in the Inspector, nothing here needs to change. List order
        // = claim priority (see OreVeinDef.cs).
        foreach (var ore in Ores)
        {
            if (ore == null || string.IsNullOrEmpty(ore.OreId)) continue;
            TryPlaceVeinsForOre(chunk, chunkPos, ore.OreId, ore.StartY, ore.Depth, ore.VeinSize, ore.VeinsPerChunk);
        }
    }

    // Works out how many vein attempts this ore gets in this chunk (0 if
    // the chunk's Y slice doesn't even overlap the ore's Y range), then
    // fires off that many attempts at random spots within the overlap.
    private void TryPlaceVeinsForOre(Chunk chunk, Vector3I chunkPos, string oreId, int startY, int depth, int veinSize, float veinsPerChunk)
    {
        int oreYMin = startY - depth;
        int oreYMax = startY;
        int chunkYMin = chunkPos.Y * Chunk.HEIGHT;
        int chunkYMax = chunkYMin + Chunk.HEIGHT - 1;

        int overlapMin = Mathf.Max(oreYMin, chunkYMin);
        int overlapMax = Mathf.Min(oreYMax, chunkYMax);
        if (overlapMin > overlapMax) return; // this chunk doesn't reach this ore's Y range at all

        // veinsPerChunk can be fractional (e.g. 0.25 = roughly one vein
        // attempt every 4 chunks) - the whole part always fires, the
        // fractional part is a weighted coin flip.
        int wholeAttempts = (int)veinsPerChunk;
        float fraction = veinsPerChunk - wholeAttempts;
        int attempts = wholeAttempts + (_oreVeinRng.Randf() < fraction ? 1 : 0);

        for (int i = 0; i < attempts; i++)
        {
            int worldX = chunkPos.X * Chunk.SIZE + _oreVeinRng.RandiRange(0, Chunk.SIZE - 1);
            int worldZ = chunkPos.Z * Chunk.SIZE + _oreVeinRng.RandiRange(0, Chunk.SIZE - 1);
            int worldY = _oreVeinRng.RandiRange(overlapMin, overlapMax);
            PlaceOreVein(chunk, chunkPos, oreId, new Vector3I(worldX, worldY, worldZ), veinSize);
        }
    }

    // Grows one vein: a short random walk of veinSize steps starting at
    // origin, stamping an "ore:<id>" Feature onto any eligible host block
    // (stone/rock/dirt/gravel, and not already carrying an ore) it lands
    // on. Steps that wander outside this chunk are simply skipped - a vein
    // centered near a chunk edge just doesn't fully continue into the
    // neighboring chunk, same as it works in actual Minecraft.
    private void PlaceOreVein(Chunk chunk, Vector3I chunkPos, string oreId, Vector3I origin, int veinSize)
    {
        Vector3I pos = origin;
        for (int i = 0; i < veinSize; i++)
        {
            int lx = pos.X - chunkPos.X * Chunk.SIZE;
            int ly = pos.Y - chunkPos.Y * Chunk.HEIGHT;
            int lz = pos.Z - chunkPos.Z * Chunk.SIZE;

            if (lx >= 0 && lx < Chunk.SIZE && ly >= 0 && ly < Chunk.HEIGHT && lz >= 0 && lz < Chunk.SIZE)
            {
                BlockState existing = chunk.GetBlock(lx, ly, lz);
                // Was an explicit allow-list of "stone"/"rock"/"dirt"/
                // "gravel" - now that Geology Layers can put arbitrary
                // BlockIds underground (sand/clay/silt/whatever you add),
                // an allow-list would need updating every time you add a
                // new layer block. Deny-list instead: anything solid that
                // isn't bedrock/obsidian/water/grass can host ore. Grass
                // is excluded on purpose - ore popping out of the grass
                // block right at the surface looked wrong; dirt just
                // below it is still fair game.
                bool eligibleHost = !existing.IsAir() && existing.BlockId is not ("bedrock" or "obsidian" or "water" or "grass_block");
                bool alreadyOre = existing.Features != null && existing.Features.Length > 0;
                if (eligibleHost && !alreadyOre)
                {
                    existing.AddFeature("ore:" + oreId);
                    chunk.SetBlockInternal(lx, ly, lz, existing);
                }
            }

            // Random walk step, biased to stay compact/connected rather
            // than wandering off in a straight line.
            pos += new Vector3I(_oreVeinRng.RandiRange(-1, 1), _oreVeinRng.RandiRange(-1, 1), _oreVeinRng.RandiRange(-1, 1));
        }
    }

    private void SpawnMelons(Chunk chunk, Vector3I chunkPos)
    {
        _melonRng.Seed = (ulong)(chunkPos.X * 23456789 ^ chunkPos.Z * 98765432 ^ chunkPos.Y * 11111111);

        // Occasionally spawn a small cluster of melons together, in
        // addition to the usual lone scattered melons below.
        if (_melonRng.Randf() < 0.10f)
        {
            int centerX = _melonRng.RandiRange(2, Chunk.SIZE - 3);
            int centerZ = _melonRng.RandiRange(2, Chunk.SIZE - 3);
            int patchSize = _melonRng.RandiRange(2, 4);
            int placed = 0;
            int attempts = 0;

            while (placed < patchSize && attempts < patchSize * 5)
            {
                attempts++;
                int ox = centerX + _melonRng.RandiRange(-2, 2);
                int oz = centerZ + _melonRng.RandiRange(-2, 2);
                if (ox < 1 || ox >= Chunk.SIZE - 1 || oz < 1 || oz >= Chunk.SIZE - 1) continue;
                if (TrySpawnMelonAt(chunk, chunkPos, ox, oz))
                    placed++;
            }
        }

        for (int x = 1; x < Chunk.SIZE - 1; x++)
        {
            for (int z = 1; z < Chunk.SIZE - 1; z++)
            {
                if (_melonRng.Randf() > 0.004f) continue;
                TrySpawnMelonAt(chunk, chunkPos, x, z);
            }
        }
    }

    private bool TrySpawnMelonAt(Chunk chunk, Vector3I chunkPos, int x, int z)
    {
        int worldX = chunkPos.X * Chunk.SIZE + x;
        int worldZ = chunkPos.Z * Chunk.SIZE + z;

        int surfaceY = GetSurfaceHeight(worldX, worldZ);
        int localSurfaceY = surfaceY - (chunkPos.Y * Chunk.HEIGHT);
        if (localSurfaceY < 0 || localSurfaceY >= Chunk.HEIGHT) return false;

        BlockState surfaceBlock = chunk.GetBlock(x, localSurfaceY, z);
        if (surfaceBlock.BlockId != "grass_block" && surfaceBlock.BlockId != "dirt") return false;

        float worldSurfaceY = chunkPos.Y * Chunk.HEIGHT + localSurfaceY + 1.5f;

        var melon = new Melon();
        GetParent().CallDeferred("add_child", melon);
        melon.SetDeferred("global_position", new Vector3(worldX + 0.5f, worldSurfaceY, worldZ + 0.5f));
        return true;
    }

    private RandomNumberGenerator _treeRng = new RandomNumberGenerator();
    private RandomNumberGenerator _melonRng = new RandomNumberGenerator();
    private RandomNumberGenerator _decorRng = new RandomNumberGenerator();

    private void SpawnDecorations(Chunk chunk, Vector3I chunkPos)
    {
        _decorRng.Seed = (ulong)(chunkPos.X * 11111111 ^ chunkPos.Z * 77777777 ^ chunkPos.Y * 33333333);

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

    private RandomNumberGenerator _rockHintRng = new RandomNumberGenerator();

    // Scatters small hint pebbles ("Rocks") on the grass surface, tied to
    // whatever's actually underneath that column - flint over a gravel
    // pocket, a coal/iron/tin/copper bit over that ore's vein. Gold,
    // diamond, and mithril deliberately don't get a hint rock - those stay
    // a surprise. These are placed as ordinary flat-ground blocks
    // (BlockRegistry.IsFlatGround), the same mechanism clover/flowers use,
    // so they're also player-placeable through the normal block-placement
    // path for free.
    private void SpawnOreHintRocks(Chunk chunk, Vector3I chunkPos)
    {
        _rockHintRng.Seed = (ulong)(chunkPos.X * 27182818 ^ chunkPos.Z * 16180339 ^ chunkPos.Y * 14142135);

        for (int x = 0; x < Chunk.SIZE; x++)
        {
            for (int z = 0; z < Chunk.SIZE; z++)
            {
                if (_rockHintRng.Randf() > RockSpawnChance) continue;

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

                // Probe straight down looking for the first thing worth
                // hinting at - whichever hits first (closest to the
                // surface) wins, so the rock reflects the nearest vein.
                // Checks the actual placed blocks (GenerateOreVeins already
                // ran for this chunk by the time this executes), not noise.
                string hintRockId = null;
                for (int depth = 1; depth <= RockProbeDepth; depth++)
                {
                    int probeY = surfaceY - depth;
                    if (probeY < 1) break;
                    int localProbeY = probeY - (chunkPos.Y * Chunk.HEIGHT);
                    if (localProbeY < 0) break; // wandered below this chunk - can't see that far down from here

                    BlockState probeBlock = chunk.GetBlock(x, localProbeY, z);

                    if (probeBlock.BlockId == "gravel")
                    {
                        hintRockId = "rock_flint";
                        break;
                    }

                    if (probeBlock.Features != null)
                    {
                        foreach (var feature in probeBlock.Features)
                        {
                            if (feature is "ore:coal" or "ore:iron" or "ore:tin" or "ore:copper")
                            {
                                hintRockId = "rock_" + feature.Substring(4);
                                break;
                            }
                        }
                    }
                    if (hintRockId != null) break;
                }

                if (hintRockId == null) continue;

                chunk.SetBlockInternal(x, localSurfaceY + 1, z,
                    new BlockState { BlockId = hintRockId, BitMask = 0xFF });
            }
        }
    }

    private void GenerateTrees(Chunk chunk, Vector3I chunkPos)
    {
        _treeRng.Seed = (ulong)(chunkPos.X * 73856093 ^ chunkPos.Z * 19349663 ^ chunkPos.Y * 83492791);

        for (int x = 2; x < Chunk.SIZE - 2; x++)
        {
            for (int z = 2; z < Chunk.SIZE - 2; z++)
            {
                if (_treeRng.Randf() > 0.02f) continue;

                int worldX = chunkPos.X * Chunk.SIZE + x;
                int worldZ = chunkPos.Z * Chunk.SIZE + z;

                int surfaceY = GetSurfaceHeight(worldX, worldZ);

                float temp = _biomeTemp.GetNoise2D(worldX, worldZ);
                float humid = _biomeHumid.GetNoise2D(worldX, worldZ);
                Biome biome = GetBiome(temp, humid, surfaceY);

                if (biome == Biome.Desert || biome == Biome.Beach) continue;
                if (surfaceY <= WaterLevel) continue;

                int localSurfaceY = surfaceY - (chunkPos.Y * Chunk.HEIGHT);
                if (localSurfaceY < 1 || localSurfaceY >= Chunk.HEIGHT - 8) continue;

                BlockState surface = chunk.GetBlock(x, localSurfaceY, z);
                if (surface.BlockId != "grass_block") continue;

                int trunkHeight = 4 + _treeRng.RandiRange(0, 2);

                for (int ty = 1; ty <= trunkHeight; ty++)
                {
                    int y = localSurfaceY + ty;
                    if (y >= Chunk.HEIGHT) break;
                    chunk.SetBlockInternal(x, y, z, new BlockState { BlockId = "log", BitMask = 0xFF });
                }

                int canopyBaseY = localSurfaceY + trunkHeight - 1;
                int[] layerRadius = { 2, 2, 1, 1 };

                for (int layer = 0; layer < layerRadius.Length; layer++)
                {
                    int radius = layerRadius[layer];
                    int ly = canopyBaseY + layer;
                    if (ly < 0 || ly >= Chunk.HEIGHT) continue;

                    for (int lx = -radius; lx <= radius; lx++)
                    {
                        for (int lz = -radius; lz <= radius; lz++)
                        {
                            int bx = x + lx;
                            int bz = z + lz;
                            if (bx < 0 || bx >= Chunk.SIZE || bz < 0 || bz >= Chunk.SIZE) continue;
                            if (Mathf.Abs(lx) == radius && Mathf.Abs(lz) == radius && radius > 1) continue;

                            if (lx == 0 && lz == 0)
                                chunk.SetBlockInternal(bx, ly, bz, new BlockState { BlockId = "log", BitMask = 0xFF });
                            else
                                chunk.SetBlockInternal(bx, ly, bz, new BlockState { BlockId = "leaves", BitMask = 0xFF });
                        }
                    }
                }

                int trunkTopY = localSurfaceY + trunkHeight + 2;
                if (trunkTopY < Chunk.HEIGHT)
                    chunk.SetBlockInternal(x, trunkTopY, z, new BlockState { BlockId = "leaves", BitMask = 0xFF });

                int topY = canopyBaseY + layerRadius.Length;
                if (topY < Chunk.HEIGHT)
                    chunk.SetBlockInternal(x, topY, z, new BlockState { BlockId = "leaves", BitMask = 0xFF });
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
        return _liquidManager?.GetFlowVector(worldPos) ?? Vector3.Zero;
    }

    public void NotifyLiquidChanged(Vector3I worldPos)
    {
        if (_liquidManager == null) return;

        _liquidManager.Enqueue(worldPos);
        _liquidManager.Enqueue(worldPos + new Vector3I(1, 0, 0));
        _liquidManager.Enqueue(worldPos + new Vector3I(-1, 0, 0));
        _liquidManager.Enqueue(worldPos + new Vector3I(0, 1, 0));
        _liquidManager.Enqueue(worldPos + new Vector3I(0, -1, 0));
        _liquidManager.Enqueue(worldPos + new Vector3I(0, 0, 1));
        _liquidManager.Enqueue(worldPos + new Vector3I(0, 0, -1));
    }

    public bool IsChunkWithinSimulationDistance(Vector3I chunkPosition)
    {
        if (_player == null || !GodotObject.IsInstanceValid(_player))
            return false;

        Vector3I playerChunk = WorldToChunk(_player.GlobalPosition);
        int dx = chunkPosition.X - playerChunk.X;
        int dz = chunkPosition.Z - playerChunk.Z;
        int dy = Mathf.Abs(chunkPosition.Y - playerChunk.Y);

        return dx * dx + dz * dz <=
                   SimulationHorizontalRadius * SimulationHorizontalRadius &&
               dy <= SimulationVerticalRadius;
    }

    public BlockState GetBlockAtWorld(Vector3I worldPos)
    {
        Vector3I chunkPos = WorldToChunk(worldPos);
        if (!_chunks.TryGetValue(chunkPos, out Chunk chunk))
            return BlockState.Air;

        int localX = worldPos.X - chunkPos.X * Chunk.SIZE;
        int localY = worldPos.Y - chunkPos.Y * Chunk.HEIGHT;
        int localZ = worldPos.Z - chunkPos.Z * Chunk.SIZE;

        return chunk.GetBlock(localX, localY, localZ);
    }



    public void SetBlockAtWorld(Vector3I worldPos, BlockState state)
    {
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

        chunk.SetBlock(localX, localY, localZ, state);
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
        Vector3I chunkPos = WorldToChunk(worldPos);
        if (!_chunks.TryGetValue(chunkPos, out Chunk chunk))
            return;

        int localX = worldPos.X - chunkPos.X * Chunk.SIZE;
        int localY = worldPos.Y - chunkPos.Y * Chunk.HEIGHT;
        int localZ = worldPos.Z - chunkPos.Z * Chunk.SIZE;

        chunk.SetBlockNaturalGrowth(localX, localY, localZ, state);
    }
}