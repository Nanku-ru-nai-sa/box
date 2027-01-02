using Godot;
using System;
using System.Collections.Generic;

public partial class BlockRegistry : Node
{
    public static BlockRegistry Instance { get; private set; }
    private Dictionary<string, BlockResource> _blocks = new();
    private readonly Dictionary<string, int> _cropStageCounts = new();

    // Structure textures are shared by the door and the destructible barricade.
    private Texture2D _oakDoorTexture;
    private readonly Texture2D[] _barricadeTextures = new Texture2D[6];

    public Texture2D OakDoorTexture => _oakDoorTexture;

    public Texture2D GetBarricadeTexture(int variant)
    {
        if (_barricadeTextures.Length == 0)
            return null;

        return _barricadeTextures[Mathf.Clamp(variant, 0, _barricadeTextures.Length - 1)];
    }

    public override void _Ready()
    {
        Instance = this;
        RegisterBlocks();
        RegisterMaterialShapeVariants();
        GD.Print($"BlockRegistry loaded {_blocks.Count} blocks.");
    }

    private void RegisterBlocks()
    {
        // Load all textures
        var dirtTex = ResourceLoader.Load<Texture2D>("res://Assets/Textures/Blocks/dirt.png");
        var torchTex = ResourceLoader.Load<Texture2D>("res://Assets/Textures/Blocks/torch.png");
        var fireTex = ResourceLoader.Load<Texture2D>("res://Assets/Textures/Element/fire.png");
        if (torchTex == null)
        {
            GD.PrintErr(
                "[BlockRegistry] Torch texture was not loaded. Expected: " +
                "res://Assets/Textures/Blocks/torch.png. Check exact spelling, " +
                "capitalization, and that Godot has imported the PNG."
            );
        }
        else
        {
            GD.Print(
                $"[BlockRegistry] Torch texture loaded: {torchTex.GetWidth()}x{torchTex.GetHeight()}."
            );
        }
        var farmlandTex = ResourceLoader.Load<Texture2D>("res://Assets/Textures/Blocks/soil.png") ?? dirtTex;
        var stoneTex = ResourceLoader.Load<Texture2D>("res://Assets/Textures/Blocks/stone.png");
        var rockTex = ResourceLoader.Load<Texture2D>("res://Assets/Textures/Blocks/rock.png");
        var grassTopTex = ResourceLoader.Load<Texture2D>("res://Assets/Textures/Blocks/grass.png");
        var grassSideTex = ResourceLoader.Load<Texture2D>("res://Assets/Textures/Blocks/grass_side.png");
        var sandTex = ResourceLoader.Load<Texture2D>("res://Assets/Textures/Blocks/sand.png");
        var sandstoneTex = ResourceLoader.Load<Texture2D>("res://Assets/Textures/Blocks/sandstone.png");
        var smoothSandstoneTex = ResourceLoader.Load<Texture2D>("res://Assets/Textures/Blocks/smooth_sandstone.png");
        var wet_sand1Tex = ResourceLoader.Load<Texture2D>("res://Assets/Textures/Blocks/wet_sand1.png");
        var wet_sand2Tex = ResourceLoader.Load<Texture2D>("res://Assets/Textures/Blocks/wet_sand2.png");
        // Wood textures are now species-specific. The old generic variables
        // below intentionally alias Oak so legacy block IDs and the small
        // tree-growth stages continue to render correctly.
        var oakLogTopTex = ResourceLoader.Load<Texture2D>("res://Assets/Textures/Blocks/oak_log_top.png");
        var oakLogSideTex = ResourceLoader.Load<Texture2D>("res://Assets/Textures/Blocks/oak_log.png");
        var oakLeavesTex = ResourceLoader.Load<Texture2D>("res://Assets/Textures/Blocks/oak_leaves.png");
        var oakPlanksTex = ResourceLoader.Load<Texture2D>("res://Assets/Textures/Blocks/oak_planks.png");

        var birchLogTopTex = ResourceLoader.Load<Texture2D>("res://Assets/Textures/Blocks/birch_log_top.png");
        var birchLogSideTex = ResourceLoader.Load<Texture2D>("res://Assets/Textures/Blocks/birch_log.png");
        var birchLeavesTex = ResourceLoader.Load<Texture2D>("res://Assets/Textures/Blocks/birch_leaves.png");
        var birchPlanksTex = ResourceLoader.Load<Texture2D>("res://Assets/Textures/Blocks/birch_planks.png");

        var pineLogTopTex = ResourceLoader.Load<Texture2D>("res://Assets/Textures/Blocks/pine_log_top.png");
        var pineLogSideTex = ResourceLoader.Load<Texture2D>("res://Assets/Textures/Blocks/pine_log.png");
        var pineLeavesTex = ResourceLoader.Load<Texture2D>("res://Assets/Textures/Blocks/pine_leaves.png");
        var pinePlanksTex = ResourceLoader.Load<Texture2D>("res://Assets/Textures/Blocks/pine_planks.png");

        var bricksTex = ResourceLoader.Load<Texture2D>("res://Assets/Textures/Blocks/bricks.png");
        var stoneBricksTex = ResourceLoader.Load<Texture2D>("res://Assets/Textures/Blocks/stone_bricks.png");

        _oakDoorTexture = ResourceLoader.Load<Texture2D>("res://Assets/Textures/Blocks/oak_door.png");
        _barricadeTextures[0] = ResourceLoader.Load<Texture2D>("res://Assets/Textures/Blocks/barricade.png");
        for (int variant = 1; variant < _barricadeTextures.Length; variant++)
        {
            _barricadeTextures[variant] = ResourceLoader.Load<Texture2D>(
                $"res://Assets/Textures/Blocks/barricade-{variant}.png");
        }

        // Legacy texture aliases.
        var logTopTex = oakLogTopTex;
        var logSideTex = oakLogSideTex;
        var planksTex = oakPlanksTex;
        var crafterTex = ResourceLoader.Load<Texture2D>("res://Assets/Textures/Blocks/crafter.png");
        var toolBenchTex = ResourceLoader.Load<Texture2D>("res://Assets/Textures/Blocks/tool_bench.png");
        var crateTex = ResourceLoader.Load<Texture2D>("res://Assets/Textures/Blocks/crate.png");
        var barrelTex = ResourceLoader.Load<Texture2D>("res://Assets/Textures/Blocks/barrel.png");
        var mysteryBoxTex = ResourceLoader.Load<Texture2D>("res://Assets/Models/Custom/mystery.png");
        var kilnFrontTex = ResourceLoader.Load<Texture2D>("res://Assets/Textures/Blocks/kiln.png");
        var kilnLitTex = ResourceLoader.Load<Texture2D>("res://Assets/Textures/Blocks/kiln_lit.png");
        var kilnSideTex = ResourceLoader.Load<Texture2D>("res://Assets/Textures/Blocks/kiln_side.png");
        var kilnSideLeftTex = ResourceLoader.Load<Texture2D>("res://Assets/Textures/Blocks/kiln_side_left.png");
        var kilnSideRightTex = ResourceLoader.Load<Texture2D>("res://Assets/Textures/Blocks/kiln_side_right.png");
        var kilnTopTex = ResourceLoader.Load<Texture2D>("res://Assets/Textures/Blocks/kiln_top.png");
        var kilnBottomTex = ResourceLoader.Load<Texture2D>("res://Assets/Textures/Blocks/kiln_bottom.png");
        var rootTex = ResourceLoader.Load<Texture2D>("res://Assets/Textures/Blocks/root.png");
        var leavesTex = oakLeavesTex;
        var waterTex = ResourceLoader.Load<Texture2D>("res://Assets/Textures/Blocks/water.png");
        var gravelTex = ResourceLoader.Load<Texture2D>("res://Assets/Textures/Blocks/gravel.png");
        var clayTex = ResourceLoader.Load<Texture2D>("res://Assets/Textures/Blocks/clay.png");
        var bedrockTex = ResourceLoader.Load<Texture2D>("res://Assets/Textures/Blocks/bedrock.png");
        var obsidianTex = ResourceLoader.Load<Texture2D>("res://Assets/Textures/Blocks/obsidian.png");
        var snowTex = ResourceLoader.Load<Texture2D>("res://Assets/Textures/Blocks/snow.png");
        var melonTopTex = ResourceLoader.Load<Texture2D>("res://Assets/Textures/Blocks/melon_top.png");
        var melonSideTex = ResourceLoader.Load<Texture2D>("res://Assets/Textures/Blocks/melon_side.png");
        var bombTex = ResourceLoader.Load<Texture2D>("res://Assets/Textures/Blocks/bomb.png");

        var bambooShootTex = ResourceLoader.Load<Texture2D>("res://Assets/Textures/Plants/bamboo_shoot.png");
        var bambooTex = ResourceLoader.Load<Texture2D>("res://Assets/Textures/Blocks/bamboo.png");
        var bambooTopTex = ResourceLoader.Load<Texture2D>("res://Assets/Textures/Blocks/bamboo_top.png");
        var bambooBlockSideTex = ResourceLoader.Load<Texture2D>("res://Assets/Textures/Blocks/bamboo_block.png");
        var bambooBlockTopTex = ResourceLoader.Load<Texture2D>("res://Assets/Textures/Blocks/bamboo_block_top.png");
        var dragonTailsTex = ResourceLoader.Load<Texture2D>("res://Assets/Textures/Blocks/dragon_tails.png");
        // Some published asset sets use oak_sapling.png and no longer
        // include the legacy generic sapling.png. Check paths before loading
        // so a missing optional fallback does not emit a Godot resource error.
        static Texture2D LoadOptionalTexture(string path)
        {
            return ResourceLoader.Exists(path)
                ? ResourceLoader.Load<Texture2D>(path)
                : null;
        }

        var saplingTex = LoadOptionalTexture("res://Assets/Textures/Plants/oak_sapling.png")
            ?? LoadOptionalTexture("res://Assets/Textures/Plants/sapling.png");
        var birchSaplingTex = LoadOptionalTexture("res://Assets/Textures/Plants/birch_sapling.png");
        var pineSaplingTex = LoadOptionalTexture("res://Assets/Textures/Plants/pine_sapling.png");
        var roseTex = ResourceLoader.Load<Texture2D>("res://Assets/Textures/Plants/rose.png");
        var cloverTex = ResourceLoader.Load<Texture2D>("res://Assets/Textures/Plants/clover.png");
        var dandelionTex = ResourceLoader.Load<Texture2D>("res://Assets/Textures/Plants/dandelion.png");
        var alfalfaTex = ResourceLoader.Load<Texture2D>("res://Assets/Textures/Plants/alfalfa.png");
        var beefaloGrassTex = ResourceLoader.Load<Texture2D>("res://Assets/Textures/Plants/beefalo_grass.png");

        // Geology Layer rocks
        var basaltTex      = ResourceLoader.Load<Texture2D>("res://Assets/Textures/Blocks/basalt.png");
        var graniteTex     = ResourceLoader.Load<Texture2D>("res://Assets/Textures/Blocks/granite.png");
        var magmaTex       = ResourceLoader.Load<Texture2D>("res://Assets/Textures/Blocks/magma.png");
        var gabbroTex      = ResourceLoader.Load<Texture2D>("res://Assets/Textures/Blocks/gabbro.png");
        var subBedrockTex  = ResourceLoader.Load<Texture2D>("res://Assets/Textures/Blocks/sub_bedrock.png");
        var dioriteTex     = ResourceLoader.Load<Texture2D>("res://Assets/Textures/Blocks/diorite.png");
        var deepStoneTex   = ResourceLoader.Load<Texture2D>("res://Assets/Textures/Blocks/deep_stone.png");
        var deepRockTex    = ResourceLoader.Load<Texture2D>("res://Assets/Textures/Blocks/deep_rock.png");
        var denserStoneTex = ResourceLoader.Load<Texture2D>("res://Assets/Textures/Blocks/denser_stone.png");
        var denserRockTex  = ResourceLoader.Load<Texture2D>("res://Assets/Textures/Blocks/denser_rock.png");
        var slateTex       = ResourceLoader.Load<Texture2D>("res://Assets/Textures/Blocks/slate.png");
        var slate2Tex      = ResourceLoader.Load<Texture2D>("res://Assets/Textures/Blocks/slate2.png");
        var limestoneTex   = ResourceLoader.Load<Texture2D>("res://Assets/Textures/Blocks/limestone.png");
        var shaleTex       = ResourceLoader.Load<Texture2D>("res://Assets/Textures/Blocks/shale.png");
        var siltTex        = ResourceLoader.Load<Texture2D>("res://Assets/Textures/Blocks/silt.png");
        var mudstoneTex    = ResourceLoader.Load<Texture2D>("res://Assets/Textures/Blocks/mudstone.png");
        var softStoneTex   = ResourceLoader.Load<Texture2D>("res://Assets/Textures/Blocks/soft_stone.png");
        var softRockTex    = ResourceLoader.Load<Texture2D>("res://Assets/Textures/Blocks/soft_rock.png");
        var chalkTex       = ResourceLoader.Load<Texture2D>("res://Assets/Textures/Blocks/chalk.png");

        var air = new BlockResource();
        air.BlockId = "air"; air.DisplayName = "Air";
        air.IsSolid = false; air.CanChisel = false; air.IsTransparent = true;
        Register(air);

        var dirt = new BlockResource();
        dirt.BlockId = "dirt"; dirt.DisplayName = "Dirt";
        dirt.IsSolid = true; dirt.CanChisel = true; dirt.GrassCanGrow = true; dirt.Hardness = 0.5f;
        dirt.TextureTop = dirtTex; dirt.TextureSide = dirtTex; dirt.TextureBottom = dirtTex;
        Register(dirt);

        // Grass Block
        var grassBlock = new BlockResource();
        grassBlock.BlockId = "grass_block"; grassBlock.DisplayName = "Grass";
        grassBlock.IsSolid = true; grassBlock.CanChisel = true; grassBlock.GrassCanGrow = false; grassBlock.Hardness = 0.5f;
        grassBlock.TextureTop = grassTopTex; grassBlock.TextureSide = grassSideTex; grassBlock.TextureBottom = dirtTex;
        Register(grassBlock);

        // Natural terrain transition piece. The lower four occupancy bits
        // make a real half-height grass slab with the same grass/dirt faces.
        var grassSlab = new BlockResource();
        grassSlab.BlockId = "grass_slab";
        grassSlab.DisplayName = "Grass Slab";
        grassSlab.IsSolid = true;
        grassSlab.CanChisel = true;
        grassSlab.Hardness = 0.5f;
        grassSlab.TextureTop = grassTopTex;
        grassSlab.TextureSide = grassSideTex;
        grassSlab.TextureBottom = dirtTex;
        grassSlab.Drops = new[] { "grass_block" };
        Register(grassSlab);

        var stone = new BlockResource();
        stone.BlockId = "stone"; stone.DisplayName = "Stone";
        stone.IsSolid = true; stone.CanChisel = true; stone.Hardness = 1.5f;
        stone.TextureTop = stoneTex; stone.TextureSide = stoneTex; stone.TextureBottom = stoneTex;
        Register(stone);

        var rock = new BlockResource();
        rock.BlockId = "rock"; rock.DisplayName = "Rock";
        rock.IsSolid = true; rock.CanChisel = true; rock.Hardness = 1.5f;
        rock.TextureTop = rockTex; rock.TextureSide = rockTex; rock.TextureBottom = rockTex;
        Register(rock);

        var sand = new BlockResource();
        sand.BlockId = "sand"; sand.DisplayName = "Sand";
        sand.IsSolid = true; sand.CanChisel = true; sand.Hardness = 0.5f;
        sand.TextureTop = sandTex; sand.TextureSide = sandTex; sand.TextureBottom = sandTex;
        Register(sand);

        // A persistent, ray-targetable display plane for items placed with
        // Shift+P. Its actual icon is resolved from the item's own texture.
        var itemDisplay = new BlockResource();
        itemDisplay.BlockId = "item_display";
        itemDisplay.DisplayName = "Placed Item";
        itemDisplay.IsSolid = false;
        itemDisplay.IsTransparent = true;
        itemDisplay.CanChisel = false;
        itemDisplay.Hardness = 0.2f;
        itemDisplay.TextureTop = sandTex;
        itemDisplay.TextureSide = sandTex;
        itemDisplay.TextureBottom = sandTex;
        Register(itemDisplay);

        // New utility blocks. Temporary visuals reuse the closest existing
        // textures until dedicated path/dust artwork is added.
        var pathBlock = new BlockResource();
        pathBlock.BlockId = "path"; pathBlock.DisplayName = "Path";
        pathBlock.IsSolid = true; pathBlock.CanChisel = true; pathBlock.Hardness = 0.5f;
        pathBlock.IsCustomShape = true;
        pathBlock.CustomShapeSize = new Vector3(1f, 15f / 16f, 1f);
        pathBlock.TextureTop = dirtTex; pathBlock.TextureSide = dirtTex; pathBlock.TextureBottom = dirtTex;
        Register(pathBlock);

        var dustBlock = new BlockResource();
        dustBlock.BlockId = "dust"; dustBlock.DisplayName = "Dust";
        dustBlock.IsSolid = true; dustBlock.CanChisel = true; dustBlock.Hardness = 0.25f;
        dustBlock.TextureTop = sandTex; dustBlock.TextureSide = sandTex; dustBlock.TextureBottom = sandTex;
        Register(dustBlock);

        var sandstone = new BlockResource();
        sandstone.BlockId = "sandstone"; sandstone.DisplayName = "Sandstone";
        sandstone.IsSolid = true; sandstone.CanChisel = true; sandstone.Hardness = 1.5f;
        sandstone.TextureTop = sandstoneTex; sandstone.TextureSide = sandstoneTex; sandstone.TextureBottom = sandstoneTex;
        Register(sandstone);

        var smoothSandstone = new BlockResource();
        smoothSandstone.BlockId = "smooth_sandstone"; smoothSandstone.DisplayName = "Smooth Sandstone";
        smoothSandstone.IsSolid = true; smoothSandstone.CanChisel = true; smoothSandstone.Hardness = 1.5f;
        smoothSandstone.TextureTop = smoothSandstoneTex; smoothSandstone.TextureSide = smoothSandstoneTex; smoothSandstone.TextureBottom = smoothSandstoneTex;
        Register(smoothSandstone);

        var wet_sand1 = new BlockResource();
        wet_sand1.BlockId = "wet_sand1"; wet_sand1.DisplayName = "Wet Sand";
        wet_sand1.IsSolid = true; wet_sand1.CanChisel = true; wet_sand1.Hardness = 0.5f;
        wet_sand1.TextureTop = wet_sand1Tex; wet_sand1.TextureSide = wet_sand1Tex; wet_sand1.TextureBottom = wet_sand1Tex;
        Register(wet_sand1);

        var wet_sand2 = new BlockResource();
        wet_sand2.BlockId = "wet_sand2"; wet_sand2.DisplayName = "Wet Sand";
        wet_sand2.IsSolid = true; wet_sand2.CanChisel = true; wet_sand2.Hardness = 0.5f;
        wet_sand2.TextureTop = wet_sand2Tex; wet_sand2.TextureSide = wet_sand2Tex; wet_sand2.TextureBottom = wet_sand2Tex;
        Register(wet_sand2);

        var gravel = new BlockResource();
        gravel.BlockId = "gravel"; gravel.DisplayName = "Gravel";
        gravel.IsSolid = true; gravel.CanChisel = true; gravel.Hardness = 0.6f;
        gravel.TextureTop = gravelTex; gravel.TextureSide = gravelTex; gravel.TextureBottom = gravelTex;
        Register(gravel);

        var clay = new BlockResource();
        clay.BlockId = "clay"; clay.DisplayName = "Clay";
        clay.IsSolid = true; clay.CanChisel = true; clay.Hardness = 0.6f;
        clay.TextureTop = clayTex; clay.TextureSide = clayTex; clay.TextureBottom = clayTex;
        Register(clay);

        // ============================================================
        // SPECIES-SPECIFIC WOOD SETS
        // ============================================================

        void RegisterWoodSet(
            string species,
            string displayName,
            Texture2D logSide,
            Texture2D logTop,
            Texture2D leaves,
            Texture2D planks)
        {
            var speciesLog = new BlockResource();
            speciesLog.BlockId = species + "_log";
            speciesLog.DisplayName = displayName + " Log";
            speciesLog.IsSolid = true;
            speciesLog.CanChisel = true;
            speciesLog.Hardness = 1.0f;
            speciesLog.IsFlammable = true;
            speciesLog.TextureTop = logTop;
            speciesLog.TextureSide = logSide;
            speciesLog.TextureBottom = logTop;
            // Placement aligns the end-grain axis with the face the player targets.
            speciesLog.IsAxisOrientedLog = true;
            speciesLog.Drops = new[] { species + "_log" };
            Register(speciesLog);

            var speciesLeaves = new BlockResource();
            speciesLeaves.BlockId = species + "_leaves";
            speciesLeaves.DisplayName = displayName + " Leaves";
            speciesLeaves.IsSolid = true;
            speciesLeaves.CanChisel = true;
            speciesLeaves.Hardness = 0.2f;
            speciesLeaves.IsFlammable = true;
            speciesLeaves.IsTransparent = false;
            speciesLeaves.TextureTop = leaves;
            speciesLeaves.TextureSide = leaves;
            speciesLeaves.TextureBottom = leaves;
            // Birch/pine tree foliage is shaped per block with the chisel BitMask (0x0F), not a custom mesh.
            speciesLeaves.Drops = new[] { species + "_leaves" };
            Register(speciesLeaves);

            var speciesPlanks = new BlockResource();
            speciesPlanks.BlockId = species + "_planks";
            speciesPlanks.DisplayName = displayName + " Planks";
            speciesPlanks.IsSolid = true;
            speciesPlanks.CanChisel = true;
            speciesPlanks.Hardness = 1.0f;
            speciesPlanks.IsFlammable = true;
            speciesPlanks.TextureTop = planks;
            speciesPlanks.TextureSide = planks;
            speciesPlanks.TextureBottom = planks;
            speciesPlanks.Drops = new[] { species + "_planks" };
            Register(speciesPlanks);
        }

        RegisterWoodSet("oak", "Oak", oakLogSideTex, oakLogTopTex, oakLeavesTex, oakPlanksTex);
        RegisterWoodSet("birch", "Birch", birchLogSideTex, birchLogTopTex, birchLeavesTex, birchPlanksTex);
        RegisterWoodSet("pine", "Pine", pineLogSideTex, pineLogTopTex, pineLeavesTex, pinePlanksTex);

        void RegisterTreeStageSet(string species, Texture2D side, Texture2D top)
        {
            void RegisterStage(string stage, float widthPixels)
            {
                var block = new BlockResource();
                block.BlockId = species + "_" + stage;
                block.DisplayName = species.Substring(0, 1).ToUpper() + species.Substring(1) + " " + stage.Replace("_", " ");
                block.IsSolid = true;
                block.CanChisel = false;
                block.IsFlammable = true;
                block.Hardness = 0.75f;
                block.IsCustomShape = true;
                block.IsAxisOrientedLog = true;
                block.CustomShapeSize = new Vector3(widthPixels / 16f, 1f, widthPixels / 16f);
                block.TextureTop = top;
                block.TextureSide = side;
                block.TextureBottom = top;
                block.Drops = new[] { species + "_log" };
                Register(block);
            }

            RegisterStage("twig", 2f);
            RegisterStage("tiny_log", 4f);
            RegisterStage("small_log", 8f);
        }

        RegisterTreeStageSet("oak", oakLogSideTex, oakLogTopTex);
        RegisterTreeStageSet("birch", birchLogSideTex, birchLogTopTex);
        RegisterTreeStageSet("pine", pineLogSideTex, pineLogTopTex);

        // Keep the old generic IDs registered as Oak aliases so existing
        // world saves, recipes, and placed blocks remain readable.
        var log = new BlockResource();
        log.BlockId = "log"; log.DisplayName = "Oak Log";
        log.IsSolid = true; log.CanChisel = true; log.Hardness = 1.0f; log.IsFlammable = true;
        log.TextureTop = oakLogTopTex; log.TextureSide = oakLogSideTex; log.TextureBottom = oakLogTopTex;
        log.IsAxisOrientedLog = true;
        log.Drops = new[] { "oak_log" };
        Register(log);

        // Species-specific kindling piles share the same crossed-log geometry,
        // while retaining their own bark and end-grain textures.
        RegisterKindlingPile("oak", "Oak Kindling", oakLogSideTex, oakLogTopTex, "oak_log");
        RegisterKindlingPile("pine", "Pine Kindling", pineLogSideTex, pineLogTopTex, "pine_log");
        RegisterKindlingPile("birch", "Birch Kindling", birchLogSideTex, birchLogTopTex, "birch_log");

        // ============================================================
        // SMALL LOG MATERIALS
        // These are real placeable/breakable blocks using the same
        // textures as the normal Log for now.
        // ============================================================

        // Twig - 2x16x2 pixels
        var twig = new BlockResource();
        twig.BlockId = "twig";
        twig.DisplayName = "Twig";
        twig.IsSolid = true;
        twig.CanChisel = false;
        twig.IsTransparent = false;
        twig.Hardness = 0.5f;
        twig.IsFlammable = true;
        twig.IsCustomShape = true;
        twig.IsAxisOrientedLog = true;
        twig.CustomShapeSize = new Vector3(2f / 16f, 1f, 2f / 16f);
        twig.TextureTop = logTopTex;
        twig.TextureSide = logSideTex;
        twig.TextureBottom = logTopTex;

        Register(twig);

        // Torch: matches the new Blockbench model's 2x12x2 geometry
        // and its exact 16x16 texture UV rectangles.
        var torch = new BlockResource();
        torch.BlockId = "torch";
        torch.DisplayName = "Torch";
        torch.IsSolid = false;
        torch.CanChisel = false;
        torch.IsTransparent = true;
        torch.CanHaveFeatures = false;
        torch.GrassCanGrow = false;
        torch.Hardness = 0.2f;
        torch.IsFlammable = true;
        torch.IsCustomShape = true;
        torch.CustomShapeSize = new Vector3(2f / 16f, 12f / 16f, 2f / 16f);
        torch.CustomShapeUseFullSideTexture = false;
        torch.CustomShapeUseExplicitUVs = true;
        // Blockbench torch.json: side [6,4] to [8,16],
        // top [6,4] to [8,6], bottom [6,14] to [8,16].
        torch.CustomShapeSideUV = new Vector4(7f / 16f, 4f / 16f, 9f / 16f, 1f);
        torch.CustomShapeTopUV = new Vector4(7f / 16f, 4f / 16f, 9f / 16f, 6f / 16f);
        torch.CustomShapeBottomUV = new Vector4(7f / 16f, 14f / 16f, 9f / 16f, 1f);
        torch.TextureTop = torchTex;
        torch.TextureSide = torchTex;
        torch.TextureBottom = torchTex;
        torch.LightLevel = 14;
        torch.Drops = new[] { "torch" };
        Register(torch);

        // Fire: animated transparent flame planes, both around the block
        // perimeter and crossed through the center. Frame timing/count live
        // beside the PNG in fire.png.mcmeta.
        var fire = new BlockResource();
        fire.BlockId = "fire";
        fire.DisplayName = "Fire";
        fire.IsSolid = false;
        fire.CanChisel = false;
        fire.IsTransparent = true;
        fire.IsFire = true;
        fire.CanHaveFeatures = false;
        fire.GrassCanGrow = false;
        fire.Hardness = 0.0f;
        fire.LightLevel = 14;
        fire.CrossHeight = 1.0f;
        fire.TextureTop = fireTex;
        fire.TextureSide = fireTex;
        fire.TextureBottom = fireTex;
        fire.Drops = new[] { "fire" };
        Register(fire);

        // Tiny Log - 4x16x4 pixels
        var tinyLog = new BlockResource();
        tinyLog.BlockId = "tiny_log";
        tinyLog.DisplayName = "Tiny Log";
        tinyLog.IsSolid = true;
        tinyLog.CanChisel = false;
        tinyLog.IsTransparent = false;
        tinyLog.Hardness = 0.75f;
        tinyLog.IsFlammable = true;
        tinyLog.IsCustomShape = true;
        tinyLog.IsAxisOrientedLog = true;
        tinyLog.CustomShapeSize = new Vector3(4f / 16f, 1f, 4f / 16f);
        tinyLog.TextureTop = logTopTex;
        tinyLog.TextureSide = logSideTex;
        tinyLog.TextureBottom = logTopTex;

        Register(tinyLog);

        // Small Log - 6x16x6 pixels
        var smallLog = new BlockResource();
        smallLog.BlockId = "small_log";
        smallLog.DisplayName = "Small Log";
        smallLog.IsSolid = true;
        smallLog.CanChisel = false;
        smallLog.IsTransparent = false;
        smallLog.Hardness = 1.0f;
        smallLog.IsFlammable = true;
        smallLog.IsCustomShape = true;
        smallLog.IsAxisOrientedLog = true;
        smallLog.CustomShapeSize = new Vector3(8f / 16f, 1f, 8f / 16f);
        smallLog.TextureTop = logTopTex;
        smallLog.TextureSide = logSideTex;
        smallLog.TextureBottom = logTopTex;

        Register(smallLog);

        // Legacy planks ID remains an Oak alias for existing saves/recipes.
        var planks = new BlockResource();
        planks.BlockId = "planks"; planks.DisplayName = "Oak Planks";
        planks.IsSolid = true; planks.CanChisel = true; planks.Hardness = 1.0f; planks.IsFlammable = true;
        planks.TextureTop = oakPlanksTex; planks.TextureSide = oakPlanksTex; planks.TextureBottom = oakPlanksTex;
        planks.Drops = new[] { "oak_planks" };
        Register(planks);

        var bricks = new BlockResource();
        bricks.BlockId = "bricks"; bricks.DisplayName = "Bricks";
        bricks.IsSolid = true; bricks.CanChisel = true; bricks.Hardness = 1.5f;
        bricks.TextureTop = bricksTex; bricks.TextureSide = bricksTex; bricks.TextureBottom = bricksTex;
        bricks.Drops = new[] { "bricks" };
        Register(bricks);

        var stoneBricks = new BlockResource();
        stoneBricks.BlockId = "stone_bricks"; stoneBricks.DisplayName = "Stone Bricks";
        stoneBricks.IsSolid = true; stoneBricks.CanChisel = true; stoneBricks.Hardness = 2.0f;
        stoneBricks.TextureTop = stoneBricksTex; stoneBricks.TextureSide = stoneBricksTex; stoneBricks.TextureBottom = stoneBricksTex;
        stoneBricks.Drops = new[] { "stone_bricks" };
        Register(stoneBricks);

        // Oak door: a thin, two-block-tall structure. ItemRegistry automatically
        // creates a placeable inventory item for every registered block.
        var oakDoor = new BlockResource();
        oakDoor.BlockId = "oak_door"; oakDoor.DisplayName = "Oak Door";
        oakDoor.IsSolid = true; oakDoor.CanChisel = false; oakDoor.Hardness = 1.0f;
        oakDoor.IsCustomShape = true;
        oakDoor.CustomShapeSize = new Vector3(1f, 1f, 3f / 16f);
        oakDoor.CustomShapeUseFullSideTexture = true;
        oakDoor.TextureTop = _oakDoorTexture;
        oakDoor.TextureSide = _oakDoorTexture;
        oakDoor.TextureBottom = _oakDoorTexture;
        oakDoor.Drops = new[] { "oak_door" };
        Register(oakDoor);

        // Barricade: the same two-block-tall, 3-pixel-thick panel footprint as
        // the oak door. Its plank count selects barricade.png through -5.png.
        var barricade = new BlockResource();
        barricade.BlockId = "barricade"; barricade.DisplayName = "Barricade";
        barricade.IsSolid = true; barricade.CanChisel = false; barricade.Hardness = 1.0f;
        barricade.IsCustomShape = true;
        barricade.CustomShapeSize = new Vector3(1f, 1f, 3f / 16f);
        barricade.CustomShapeUseFullSideTexture = true;
        barricade.TextureTop = _barricadeTextures[0];
        barricade.TextureSide = _barricadeTextures[0];
        barricade.TextureBottom = _barricadeTextures[0];
        barricade.IsFlammable = true;
        barricade.Drops = new[] { "barricade" };
        Register(barricade);

        var crafter = new BlockResource();
        crafter.BlockId = "crafter"; crafter.DisplayName = "Crafter";
        crafter.IsSolid = true; crafter.CanChisel = false; crafter.Hardness = 1.0f;
        crafter.TextureTop = crafterTex; crafter.TextureSide = crafterTex; crafter.TextureBottom = crafterTex;
        Register(crafter);

        var toolBench = new BlockResource();
        toolBench.BlockId = "tool_bench"; toolBench.DisplayName = "Tool Bench";
        toolBench.IsSolid = true; toolBench.CanChisel = false; toolBench.Hardness = 1.0f;
        toolBench.TextureTop = toolBenchTex; toolBench.TextureSide = toolBenchTex; toolBench.TextureBottom = toolBenchTex;
        Register(toolBench);

        var kiln = new BlockResource();
        kiln.BlockId = "kiln"; kiln.DisplayName = "Kiln";
        kiln.IsSolid = true; kiln.CanChisel = false; kiln.Hardness = 1.5f;
        kiln.CanHaveFeatures = true; kiln.GrassCanGrow = false;
        kiln.CanRotate = true;
        kiln.TextureFront = kilnFrontTex;
        kiln.TextureFrontLit = kilnLitTex;
        kiln.TextureSide = kilnSideTex;
        kiln.TextureSideLeft = kilnSideLeftTex;
        kiln.TextureSideRight = kilnSideRightTex;
        kiln.TextureTop = kilnTopTex;
        kiln.TextureBottom = kilnBottomTex;
        kiln.Drops = new[] { "kiln" };
        Register(kiln);

        var crate = new BlockResource();
crate.BlockId = "crate";
crate.DisplayName = "Crate";
crate.IsSolid = true;
crate.CanChisel = false;
crate.Hardness = 1.5f;
crate.CanHaveFeatures = false;
crate.GrassCanGrow = false;
crate.TextureTop = crateTex;
crate.TextureSide = crateTex;
crate.TextureBottom = crateTex;
crate.Drops = new[] { "crate" };
Register(crate);

var barrel = new BlockResource();
barrel.BlockId = "barrel";
barrel.DisplayName = "Barrel";
barrel.IsSolid = true;
barrel.CanChisel = false;
barrel.Hardness = 1.5f;
barrel.CanHaveFeatures = false;
barrel.GrassCanGrow = false;
barrel.TextureTop = barrelTex;
barrel.TextureSide = barrelTex;
barrel.TextureBottom = barrelTex;
barrel.Drops = new[] { "barrel" };
Register(barrel);

        var mysteryBox = new BlockResource();
        mysteryBox.BlockId = "mysterybox";
        mysteryBox.DisplayName = "Mystery Box";
        mysteryBox.IsSolid = true;
        mysteryBox.CanChisel = false;
        mysteryBox.CanRotate = true;
        mysteryBox.CanHaveFeatures = false;
        mysteryBox.GrassCanGrow = false;
        mysteryBox.Hardness = 1.5f;
        mysteryBox.IsCustomShape = true;
        mysteryBox.CustomShapeSize = new Vector3(1f, 9f / 16f, 12f / 16f);
        mysteryBox.CustomModelPath = "res://Assets/Models/Custom/mystery.json";
        mysteryBox.TextureTop = mysteryBoxTex;
        mysteryBox.TextureSide = mysteryBoxTex;
        mysteryBox.TextureBottom = mysteryBoxTex;
        mysteryBox.Drops = new[] { "mysterybox" };
        Register(mysteryBox);

        var root = new BlockResource();
root.BlockId = "root";
root.DisplayName = "Roots";
root.IsSolid = true;
root.CanChisel = true;
root.Hardness = 1.0f;
root.TextureTop = rootTex;
root.TextureSide = rootTex;
root.TextureBottom = rootTex;
root.Drops = new[] { "root" };
Register(root);

        // Legacy leaves ID remains an Oak alias for older world saves.
        var leaves = new BlockResource();
        leaves.BlockId = "leaves"; leaves.DisplayName = "Oak Leaves";
        leaves.IsSolid = true; leaves.CanChisel = true; leaves.Hardness = 0.2f; leaves.IsTransparent = false;
        leaves.IsFlammable = true;
        leaves.TextureTop = oakLeavesTex; leaves.TextureSide = oakLeavesTex; leaves.TextureBottom = oakLeavesTex;
        leaves.Drops = new[] { "oak_leaves" };
        Register(leaves);

        var water = new BlockResource();
        water.BlockId = "water"; water.DisplayName = "Water";
        water.IsSolid = false; water.CanChisel = false; water.IsTransparent = true;
        water.LiquidId = "water";
        water.TextureTop = waterTex; water.TextureSide = waterTex; water.TextureBottom = waterTex;
        Register(water);

        // Spring blocks are permanent water sources. The same liquid
        // simulation handles their flow; only the source cell is special.
        var waterSpring = new BlockResource();
        waterSpring.BlockId = "water_spring";
        waterSpring.DisplayName = "Water Spring";
        waterSpring.IsSolid = false;
        waterSpring.CanChisel = false;
        waterSpring.IsTransparent = true;
        waterSpring.LiquidId = "water";
        waterSpring.IsLiquidSource = true;
        waterSpring.TextureTop = waterTex;
        waterSpring.TextureSide = waterTex;
        waterSpring.TextureBottom = waterTex;
        Register(waterSpring);

        var bedrock = new BlockResource();
        bedrock.BlockId = "bedrock"; bedrock.DisplayName = "Bedrock";
        bedrock.IsSolid = true; bedrock.CanChisel = false; bedrock.Hardness = float.MaxValue;
        bedrock.TextureTop = bedrockTex; bedrock.TextureSide = bedrockTex; bedrock.TextureBottom = bedrockTex;
        Register(bedrock);

        var obsidian = new BlockResource();
        obsidian.BlockId = "obsidian"; obsidian.DisplayName = "Obsidian";
        obsidian.IsSolid = true; obsidian.CanChisel = true; obsidian.Hardness = 50f;
        obsidian.TextureTop = obsidianTex; obsidian.TextureSide = obsidianTex; obsidian.TextureBottom = obsidianTex;
        Register(obsidian);

        var snow = new BlockResource();
        snow.BlockId = "snow"; snow.DisplayName = "Snow";
        snow.IsSolid = true; snow.CanChisel = true; snow.Hardness = 0.2f;
        snow.TextureTop = snowTex; snow.TextureSide = snowTex; snow.TextureBottom = snowTex;
        Register(snow);

        var melon = new BlockResource();
        melon.BlockId = "melon"; melon.DisplayName = "Melon";
        melon.IsSolid = false; melon.CanChisel = false; melon.Hardness = 0f;
        melon.TextureTop = melonTopTex; melon.TextureSide = melonSideTex; melon.TextureBottom = melonSideTex;
        Register(melon);

        // ============================================================
        // SAPLING
        // ============================================================

        var sapling = new BlockResource();
        sapling.BlockId = "sapling";
        sapling.DisplayName = "Sapling";
        sapling.IsSolid = false;
        sapling.CanChisel = false;
        sapling.IsTransparent = true;
        sapling.IsCross = true;
        sapling.Hardness = 0f;
        sapling.TextureTop = saplingTex;
        sapling.TextureSide = saplingTex;
        sapling.TextureBottom = saplingTex;
        sapling.Drops = new[] { "acorn" };
        Register(sapling);

        var birchSapling = new BlockResource();
        birchSapling.BlockId = "birch_sapling";
        birchSapling.DisplayName = "Birch Sapling";
        birchSapling.IsSolid = false;
        birchSapling.CanChisel = false;
        birchSapling.IsTransparent = true;
        birchSapling.IsCross = true;
        birchSapling.Hardness = 0f;
        birchSapling.GrassCanGrow = false;
        birchSapling.TextureTop = birchSaplingTex;
        birchSapling.TextureSide = birchSaplingTex;
        birchSapling.TextureBottom = birchSaplingTex;
        birchSapling.Drops = new[] { "birch_seed" };
        Register(birchSapling);

        var pineSapling = new BlockResource();
        pineSapling.BlockId = "pine_sapling";
        pineSapling.DisplayName = "Pine Sapling";
        pineSapling.IsSolid = false;
        pineSapling.CanChisel = false;
        pineSapling.IsTransparent = true;
        pineSapling.IsCross = true;
        pineSapling.Hardness = 0f;
        pineSapling.GrassCanGrow = false;
        pineSapling.TextureTop = pineSaplingTex;
        pineSapling.TextureSide = pineSaplingTex;
        pineSapling.TextureBottom = pineSaplingTex;
        pineSapling.Drops = new[] { "pine_sapling" };
        Register(pineSapling);

        var rose = new BlockResource();
        rose.BlockId = "rose"; rose.DisplayName = "Rose";
        rose.IsSolid = false; rose.CanChisel = false; rose.IsTransparent = true; rose.IsCross = true; rose.Hardness = 0f;
        rose.TextureTop = roseTex; rose.TextureSide = roseTex; rose.TextureBottom = roseTex;
        Register(rose);

        var dandelion = new BlockResource();
        dandelion.BlockId = "dandelion"; dandelion.DisplayName = "Dandelion";
        dandelion.IsSolid = false; dandelion.CanChisel = false; dandelion.IsTransparent = true; dandelion.IsCross = true; dandelion.Hardness = 0f;
        dandelion.TextureTop = dandelionTex; dandelion.TextureSide = dandelionTex; dandelion.TextureBottom = dandelionTex;
        Register(dandelion);

        var clover = new BlockResource();
        clover.BlockId = "clover"; clover.DisplayName = "Clover";
        clover.IsSolid = false; clover.CanChisel = false; clover.IsTransparent = true; clover.IsFlatGround = true; clover.Hardness = 0f;
        clover.TextureTop = cloverTex; clover.TextureSide = cloverTex; clover.TextureBottom = cloverTex;
        Register(clover);

        // New forage plants. These are cross-shaped, non-solid plants and
        // automatically become placeable inventory items through ItemRegistry.
        var alfalfa = new BlockResource();
        alfalfa.BlockId = "alfalfa"; alfalfa.DisplayName = "Alfalfa";
        alfalfa.IsSolid = false; alfalfa.CanChisel = false; alfalfa.IsTransparent = true;
        alfalfa.IsCross = true; alfalfa.Hardness = 0f;
        alfalfa.TextureTop = alfalfaTex; alfalfa.TextureSide = alfalfaTex; alfalfa.TextureBottom = alfalfaTex;
        Register(alfalfa);

        var beefaloGrass = new BlockResource();
        beefaloGrass.BlockId = "beefalo_grass"; beefaloGrass.DisplayName = "Beefalo Grass";
        beefaloGrass.IsSolid = false; beefaloGrass.CanChisel = false; beefaloGrass.IsTransparent = true;
        beefaloGrass.IsCross = true; beefaloGrass.CrossHeight = 2f; beefaloGrass.Hardness = 0f;
        beefaloGrass.TextureTop = beefaloGrassTex; beefaloGrass.TextureSide = beefaloGrassTex; beefaloGrass.TextureBottom = beefaloGrassTex;
        Register(beefaloGrass);

        // ---- Geology Layer rocks ----

        var silt = new BlockResource();
        silt.BlockId = "silt"; silt.DisplayName = "Silt";
        silt.IsSolid = true; silt.CanChisel = true; silt.Hardness = 0.5f;
        silt.TextureTop = siltTex; silt.TextureSide = siltTex; silt.TextureBottom = siltTex;
        Register(silt);

        var softStone = new BlockResource();
        softStone.BlockId = "soft_stone"; softStone.DisplayName = "Soft Stone";
        softStone.IsSolid = true; softStone.CanChisel = true; softStone.Hardness = 0.8f;
        softStone.TextureTop = softStoneTex; softStone.TextureSide = softStoneTex; softStone.TextureBottom = softStoneTex;
        Register(softStone);

        var softRock = new BlockResource();
        softRock.BlockId = "soft_rock"; softRock.DisplayName = "Soft Rock";
        softRock.IsSolid = true; softRock.CanChisel = true; softRock.Hardness = 0.8f;
        softRock.TextureTop = softRockTex; softRock.TextureSide = softRockTex; softRock.TextureBottom = softRockTex;
        Register(softRock);

        var chalk = new BlockResource();
        chalk.BlockId = "chalk"; chalk.DisplayName = "Chalk";
        chalk.IsSolid = true; chalk.CanChisel = true; chalk.Hardness = 0.7f;
        chalk.TextureTop = chalkTex; chalk.TextureSide = chalkTex; chalk.TextureBottom = chalkTex;
        Register(chalk);

        var mudstone = new BlockResource();
        mudstone.BlockId = "mudstone"; mudstone.DisplayName = "Mudstone";
        mudstone.IsSolid = true; mudstone.CanChisel = true; mudstone.Hardness = 0.9f;
        mudstone.TextureTop = mudstoneTex; mudstone.TextureSide = mudstoneTex; mudstone.TextureBottom = mudstoneTex;
        Register(mudstone);

        var shale = new BlockResource();
        shale.BlockId = "shale"; shale.DisplayName = "Shale";
        shale.IsSolid = true; shale.CanChisel = true; shale.Hardness = 1.1f;
        shale.TextureTop = shaleTex; shale.TextureSide = shaleTex; shale.TextureBottom = shaleTex;
        Register(shale);

        var limestone = new BlockResource();
        limestone.BlockId = "limestone"; limestone.DisplayName = "Limestone";
        limestone.IsSolid = true; limestone.CanChisel = true; limestone.Hardness = 1.3f;
        limestone.TextureTop = limestoneTex; limestone.TextureSide = limestoneTex; limestone.TextureBottom = limestoneTex;
        Register(limestone);

        var slate = new BlockResource();
        slate.BlockId = "slate"; slate.DisplayName = "Slate";
        slate.IsSolid = true; slate.CanChisel = true; slate.Hardness = 1.6f;
        slate.TextureTop = slateTex; slate.TextureSide = slateTex; slate.TextureBottom = slateTex;
        Register(slate);

        var slate2 = new BlockResource();
        slate2.BlockId = "slate2"; slate2.DisplayName = "Slate (Alt)";
        slate2.IsSolid = true; slate2.CanChisel = true; slate2.Hardness = 1.6f;
        slate2.TextureTop = slate2Tex; slate2.TextureSide = slate2Tex; slate2.TextureBottom = slate2Tex;
        Register(slate2);

        var denserStone = new BlockResource();
        denserStone.BlockId = "denser_stone"; denserStone.DisplayName = "Denser Stone";
        denserStone.IsSolid = true; denserStone.CanChisel = true; denserStone.Hardness = 1.7f;
        denserStone.TextureTop = denserStoneTex; denserStone.TextureSide = denserStoneTex; denserStone.TextureBottom = denserStoneTex;
        Register(denserStone);

        var denserRock = new BlockResource();
        denserRock.BlockId = "denser_rock"; denserRock.DisplayName = "Denser Rock";
        denserRock.IsSolid = true; denserRock.CanChisel = true; denserRock.Hardness = 1.7f;
        denserRock.TextureTop = denserRockTex; denserRock.TextureSide = denserRockTex; denserRock.TextureBottom = denserRockTex;
        Register(denserRock);

        var diorite = new BlockResource();
        diorite.BlockId = "diorite"; diorite.DisplayName = "Diorite";
        diorite.IsSolid = true; diorite.CanChisel = true; diorite.Hardness = 1.9f;
        diorite.TextureTop = dioriteTex; diorite.TextureSide = dioriteTex; diorite.TextureBottom = dioriteTex;
        Register(diorite);

        var granite = new BlockResource();
        granite.BlockId = "granite"; granite.DisplayName = "Granite";
        granite.IsSolid = true; granite.CanChisel = true; granite.Hardness = 2.0f;
        granite.TextureTop = graniteTex; granite.TextureSide = graniteTex; granite.TextureBottom = graniteTex;
        Register(granite);

        var deepStone = new BlockResource();
        deepStone.BlockId = "deep_stone"; deepStone.DisplayName = "Deep Stone";
        deepStone.IsSolid = true; deepStone.CanChisel = true; deepStone.Hardness = 2.1f;
        deepStone.TextureTop = deepStoneTex; deepStone.TextureSide = deepStoneTex; deepStone.TextureBottom = deepStoneTex;
        Register(deepStone);

        var deepRock = new BlockResource();
        deepRock.BlockId = "deep_rock"; deepRock.DisplayName = "Deep Rock";
        deepRock.IsSolid = true; deepRock.CanChisel = true; deepRock.Hardness = 2.1f;
        deepRock.TextureTop = deepRockTex; deepRock.TextureSide = deepRockTex; deepRock.TextureBottom = deepRockTex;
        Register(deepRock);

        var gabbro = new BlockResource();
        gabbro.BlockId = "gabbro"; gabbro.DisplayName = "Gabbro";
        gabbro.IsSolid = true; gabbro.CanChisel = true; gabbro.Hardness = 2.1f;
        gabbro.TextureTop = gabbroTex; gabbro.TextureSide = gabbroTex; gabbro.TextureBottom = gabbroTex;
        Register(gabbro);

        var basalt = new BlockResource();
        basalt.BlockId = "basalt"; basalt.DisplayName = "Basalt";
        basalt.IsSolid = true; basalt.CanChisel = true; basalt.Hardness = 1.8f;
        basalt.TextureTop = basaltTex; basalt.TextureSide = basaltTex; basalt.TextureBottom = basaltTex;
        Register(basalt);

        var subBedrock = new BlockResource();
        subBedrock.BlockId = "sub_bedrock"; subBedrock.DisplayName = "Sub-Bedrock";
        subBedrock.IsSolid = true; subBedrock.CanChisel = true; subBedrock.Hardness = 2.3f;
        subBedrock.TextureTop = subBedrockTex; subBedrock.TextureSide = subBedrockTex; subBedrock.TextureBottom = subBedrockTex;
        Register(subBedrock);

        var magma = new BlockResource();
        magma.BlockId = "magma"; magma.DisplayName = "Magma Rock";
        magma.IsSolid = true; magma.CanChisel = true; magma.Hardness = 2.5f;
        magma.TextureTop = magmaTex; magma.TextureSide = magmaTex; magma.TextureBottom = magmaTex;
        Register(magma);

        var bomb = new BlockResource();
        bomb.BlockId = "bomb";
        bomb.DisplayName = "Bomb";
        bomb.IsSolid = true;
        bomb.CanChisel = false;
        bomb.IsTransparent = false;
        bomb.CanRotate = false;
        bomb.Hardness = 1.0f;
        bomb.TextureTop = bombTex;
        bomb.TextureSide = bombTex;
        bomb.TextureBottom = bombTex;
        Register(bomb);


        // Species-specific ladders share the pixel-cut ladder geometry but
        // use their own 16px textures and matching item/block IDs.
        void RegisterWoodLadder(string id, string displayName, string textureName)
        {
            Texture2D texture = ResourceLoader.Load<Texture2D>(
                $"res://Assets/Textures/Blocks/{textureName}.png");
            var ladder = new BlockResource();
            ladder.BlockId = id;
            ladder.DisplayName = displayName;
            ladder.IsSolid = false;
            ladder.IsTransparent = true;
            ladder.CanChisel = false;
            ladder.CanRotate = true;
            ladder.Hardness = 0.6f;
            ladder.IsCustomShape = true;
            ladder.CustomShapeSize = new Vector3(1f, 1f, 1f / 16f);
            ladder.CustomModelPath = "res://Assets/Models/Custom/ladder.json";
            ladder.TextureTop = texture;
            ladder.TextureSide = texture;
            ladder.TextureBottom = texture;
            ladder.Drops = new[] { id };
            Register(ladder);
        }

        RegisterWoodLadder("oak_ladder", "Oak Ladder", "oak_ladder");
        RegisterWoodLadder("birch_ladder", "Birch Ladder", "birch_ladder");
        RegisterWoodLadder("pine_ladder", "Pine Ladder", "pine_ladder");
        
        // Wood fences reuse each species' plank texture and connect to any
        // neighboring wood fence, including diagonal neighbors.
        void RegisterWoodFence(string id, string displayName, Texture2D plankTexture)
        {
            var fence = new BlockResource();
            fence.BlockId = id;
            fence.DisplayName = displayName;
            fence.IsSolid = true;
            fence.IsTransparent = false;
            fence.CanChisel = false;
            // Fences are solid for collision but not full cubes for face culling.
            fence.IsCustomShape = true;
            fence.IsFence = true;
            fence.IsFlammable = true;
            fence.Hardness = 1.0f;
            fence.TextureTop = plankTexture;
            fence.TextureSide = plankTexture;
            fence.TextureBottom = plankTexture;
            fence.Drops = new[] { id };
            Register(fence);
        }

        RegisterWoodFence("oak_fence", "Oak Fence", oakPlanksTex);
        RegisterWoodFence("birch_fence", "Birch Fence", birchPlanksTex);
        RegisterWoodFence("pine_fence", "Pine Fence", pinePlanksTex);

        var stoneFence = new BlockResource();
        stoneFence.BlockId = "stone_fence";
        stoneFence.DisplayName = "Stone Fence";
        stoneFence.IsSolid = true;
        stoneFence.IsTransparent = false;
        stoneFence.CanChisel = false;
        stoneFence.IsCustomShape = true;
        stoneFence.IsFence = true;
        stoneFence.Hardness = 1.5f;
        stoneFence.TextureTop = stoneTex;
        stoneFence.TextureSide = stoneTex;
        stoneFence.TextureBottom = stoneTex;
        stoneFence.Drops = new[] { "stone_fence" };
        Register(stoneFence);

        // Cave webs use crossed, cutout planes so the source 16x16 PNG is
        // never stretched across a cube face.
        Texture2D webTexture = ResourceLoader.Load<Texture2D>(
            "res://Assets/Textures/Blocks/web.png");
        var web = new BlockResource();
        web.BlockId = "web";
        web.DisplayName = "Web";
        web.IsSolid = false;
        web.IsTransparent = true;
        web.IsCross = true;
        web.CanChisel = false;
        web.Hardness = 0.3f;
        web.TextureTop = webTexture;
        web.TextureSide = webTexture;
        web.TextureBottom = webTexture;
        web.Drops = new[] { "web" };
        Register(web);

        // Death marker: 2px-wide post with 4px above the crossbar and
        // 8px below it; the 10px crossbar extends 4px to either side.
        var deathCross = new BlockResource();
        deathCross.BlockId = "death_cross";
        deathCross.DisplayName = "Cross";
        deathCross.IsSolid = false;
        deathCross.IsTransparent = true;
        deathCross.CanChisel = false;
        deathCross.Hardness = 1.5f;
        deathCross.IsCustomShape = true;
        deathCross.CustomShapeSize = new Vector3(10f / 16f, 14f / 16f, 2f / 16f);
        deathCross.CustomModelPath = "res://Assets/Models/Custom/death_cross.json";
        deathCross.TextureTop = stoneTex;
        deathCross.TextureSide = stoneTex;
        deathCross.TextureBottom = stoneTex;
        deathCross.Drops = new[] { "death_cross" };
        Register(deathCross);

        // Chiseled half-block family. Their 2x2x2 occupancy is stored in
        // BlockState.BitMask, so these shapes remain saveable and editable
        // with the ordinary chisel tool.
        void RegisterChiseledShape(string id, string name, Texture2D texture)
        {
            var shape = new BlockResource();
            shape.BlockId = id;
            shape.DisplayName = name;
            shape.IsSolid = true;
            shape.CanChisel = true;
            shape.Hardness = 1.0f;
            shape.TextureTop = texture;
            shape.TextureSide = texture;
            shape.TextureBottom = texture;
            shape.Drops = new[] { id };
            Register(shape);
        }

        RegisterChiseledShape("stairs", "Wooden Steps", planksTex);
        RegisterChiseledShape("slab", "Wooden Slab", planksTex);

        // Perk machines use their existing 14x32x14 Blockbench models and
        // matching artwork from Assets/Textures/Items/vending. Registering
        // each as a block automatically gives it a placeable inventory item.
        void RegisterPerkMachine(string id, string displayName, string textureName, string modelName)
        {
            string texturePath = "res://Assets/Textures/Items/vending/" + textureName + ".png";
            Texture2D machineTexture = ResourceLoader.Exists(texturePath)
                ? ResourceLoader.Load<Texture2D>(texturePath)
                : null;
            string modelPath = "res://Assets/Models/Custom/bound/" + modelName + ".json";
            if (!ResourceLoader.Exists(modelPath))
                GD.PrintErr($"[BlockRegistry] Perk machine model missing: {modelPath}");

            var machine = new BlockResource();
            machine.BlockId = id;
            machine.DisplayName = displayName;
            machine.IsSolid = true;
            machine.CanChisel = false;
            machine.CanRotate = true;
            machine.Hardness = 2.0f;
            machine.IsCustomShape = true;
            machine.CustomShapeSize = new Vector3(14f / 16f, 2f, 14f / 16f);
            // Use the same dynamic warm point light and range as a torch.
            machine.LightLevel = 14;
            machine.CustomModelPath = modelPath;
            machine.TextureTop = machineTexture;
            machine.TextureSide = machineTexture;
            machine.TextureBottom = machineTexture;
            machine.Drops = new[] { id };
            Register(machine);
        }

        RegisterPerkMachine("juggernog", "Juggernog Machine", "juggernog", "juggernog");
        RegisterPerkMachine("quick_revive_machine", "Quick Revive Machine", "quick_revive", "revive");
        RegisterPerkMachine("speed_cola_machine", "Speed Cola Machine", "speed_cola", "speed");
        RegisterPerkMachine("double_tap_machine", "Double Tap Machine", "double_tap", "doubletap");
        RegisterPerkMachine("staminup_machine", "Stamin-Up Machine", "staminup", "staminup");
        RegisterPerkMachine("phd_flopper_machine", "PHD Flopper Machine", "phd_flopper", "phd");
        RegisterPerkMachine("deadshot_machine", "Deadshot Daiquiri Machine", "deadshot_daiquiri", "deadshot");
        RegisterPerkMachine("mule_kick_machine", "Mule Kick Machine", "mule_kick", "mule");
        RegisterPerkMachine("electric_cherry_machine", "Electric Cherry Machine", "electric_cherry", "cherry");
        RegisterPerkMachine("tombstone_machine", "Tombstone Machine", "tombstone", "tomb");
        RegisterPerkMachine("vulture_aid_machine", "Vulture Aid Machine", "vulture_aid", "vulture");
        RegisterPerkMachine("widows_wine_machine", "Widow's Wine Machine", "widows_wine", "widows");
        RegisterPerkMachine("der_wunderfizz_machine", "Der Wunderfizz Machine", "der_wunderfizz", "fizz");
        RegisterPerkMachine("pack_a_punch_machine", "Pack-a-Punch Machine", "pap", "pap");

        var bambooShoot = new BlockResource();
        bambooShoot.BlockId = "bamboo_shoot";
        bambooShoot.DisplayName = "Bamboo Shoot";
        bambooShoot.IsSolid = false;
        bambooShoot.CanChisel = false;
        bambooShoot.IsTransparent = true;
        bambooShoot.IsCross = true;
        bambooShoot.Hardness = 0f;
        bambooShoot.TextureTop = bambooShootTex;
        bambooShoot.TextureSide = bambooShootTex;
        bambooShoot.TextureBottom = bambooShootTex;
        Register(bambooShoot);

        // Bamboo uses only the three matching item/block IDs:
        // bamboo_stick = 2x16x2, bamboo = 4x16x4, big_bamboo = 8x16x8.
        var bambooStick = new BlockResource();
        bambooStick.BlockId = "bamboo_stick";
        bambooStick.DisplayName = "Bamboo Stick";
        bambooStick.IsSolid = true;
        bambooStick.CanChisel = false;
        bambooStick.IsFlammable = true;
        bambooStick.IsCustomShape = true;
        bambooStick.IsAxisOrientedLog = true;
        bambooStick.CustomShapeSize = new Vector3(2f / 16f, 1f, 2f / 16f);
        bambooStick.TextureTop = bambooTopTex;
        bambooStick.TextureSide = bambooTex;
        bambooStick.TextureBottom = bambooTopTex;
        bambooStick.Drops = new[] { "bamboo_stick" };
        Register(bambooStick);

        var bamboo = new BlockResource();
        bamboo.BlockId = "bamboo";
        bamboo.DisplayName = "Bamboo";
        bamboo.IsSolid = true;
        bamboo.CanChisel = false;
        bamboo.IsFlammable = true;
        bamboo.IsCustomShape = true;
        bamboo.IsAxisOrientedLog = true;
        bamboo.CustomShapeSize = new Vector3(4f / 16f, 1f, 4f / 16f);
        bamboo.TextureTop = bambooTopTex;
        bamboo.TextureSide = bambooTex;
        bamboo.TextureBottom = bambooTopTex;
        bamboo.Drops = new[] { "bamboo" };
        Register(bamboo);

        var bigBamboo = new BlockResource();
        bigBamboo.BlockId = "big_bamboo";
        bigBamboo.DisplayName = "Big Bamboo";
        bigBamboo.IsSolid = true;
        bigBamboo.CanChisel = false;
        bigBamboo.IsFlammable = true;
        bigBamboo.IsCustomShape = true;
        bigBamboo.IsAxisOrientedLog = true;
        bigBamboo.CustomShapeSize = new Vector3(8f / 16f, 1f, 8f / 16f);
        bigBamboo.TextureTop = bambooTopTex;
        bigBamboo.TextureSide = bambooTex;
        bigBamboo.TextureBottom = bambooTopTex;
        bigBamboo.Drops = new[] { "big_bamboo" };
        Register(bigBamboo);

        // Full-size decorative bamboo building blocks.
        var bambooBlock = new BlockResource();
        bambooBlock.BlockId = "bamboo_block";
        bambooBlock.DisplayName = "Bamboo Block";
        bambooBlock.IsSolid = true;
        bambooBlock.CanChisel = true;
        bambooBlock.IsFlammable = true;
        bambooBlock.Hardness = 1.0f;
        bambooBlock.TextureTop = bambooBlockTopTex;
        bambooBlock.TextureSide = bambooBlockSideTex;
        bambooBlock.TextureBottom = bambooBlockTopTex;
        bambooBlock.Drops = new[] { "bamboo_block" };
        Register(bambooBlock);

        var carvedBambooBlock = new BlockResource();
        carvedBambooBlock.BlockId = "carved_bamboo_block";
        carvedBambooBlock.DisplayName = "Carved Bamboo Block";
        carvedBambooBlock.IsSolid = true;
        carvedBambooBlock.CanChisel = true;
        carvedBambooBlock.IsFlammable = true;
        carvedBambooBlock.Hardness = 1.0f;
        carvedBambooBlock.TextureTop = bambooBlockTopTex;
        carvedBambooBlock.TextureSide = dragonTailsTex;
        carvedBambooBlock.TextureBottom = bambooBlockTopTex;
        carvedBambooBlock.Drops = new[] { "carved_bamboo_block" };
        Register(carvedBambooBlock);


        // ============================================================
        // FARMING BLOCKS + CROP GROWTH STAGES
        // Temporary visuals use existing 16x16 sapling/dirt textures
        // until the final crop PNGs are added.
        // ============================================================

        string[] farmableSoils =
        {
            "dirt", "grass_block", "silt", "clay"
        };

        foreach (string soilId in farmableSoils)
        {
            var farmland = new BlockResource();
            farmland.BlockId = "farmland_" + soilId;
            farmland.DisplayName = "Tilled Soil";
            farmland.IsSolid = true;
            farmland.CanChisel = true;
            farmland.Hardness = 0.5f;
            farmland.TextureTop = farmlandTex;
            farmland.TextureSide = dirtTex;
            farmland.TextureBottom = dirtTex;
            farmland.Drops = new[] { soilId };
            Register(farmland);
        }

        // Generic tilled soil used by the farming system.
        var soil = new BlockResource();
        soil.BlockId = "soil";
        soil.DisplayName = "Soil";
        soil.IsSolid = true;
        soil.CanChisel = true;
        soil.Hardness = 0.5f;
        soil.IsCustomShape = true;
        soil.CustomShapeSize = new Vector3(1f, 15f / 16f, 1f);
        soil.TextureTop = farmlandTex;
        soil.TextureSide = dirtTex;
        soil.TextureBottom = dirtTex;
        soil.Drops = new[] { "dirt" };
        Register(soil);

        RegisterCropStages("wheat", "Wheat");
        RegisterCropStages("corn", "Corn");
        RegisterCropStages("tomato", "Tomato");

        GD.Print("Blocks registered.");
    }


    private void RegisterCropStages(string cropId, string displayName)
    {
        int registeredStages = 0;

        // Numbered PNGs define the crop's stages: wheat1.png ... wheatN.png.
        // Stop at the first missing number so each crop can have its own stage count.
        for (int textureNumber = 1; ; textureNumber++)
        {
            string texturePath = $"res://Assets/Textures/Plants/Crops/{cropId}{textureNumber}.png";
            if (!FileAccess.FileExists(texturePath))
                break;

            Texture2D texture = ResourceLoader.Load<Texture2D>(texturePath);
            if (texture == null)
            {
                GD.PrintErr($"[BlockRegistry] Could not load crop texture: {texturePath}");
                break;
            }

            int stage = textureNumber - 1;
            var crop = new BlockResource();
            crop.BlockId = $"crop_{cropId}_{stage}";
            crop.DisplayName = displayName;
            crop.IsSolid = false;
            crop.CanChisel = false;
            crop.IsTransparent = true;
            crop.IsCross = true;
            crop.CrossHeight = Mathf.Max(1f, texture.GetHeight() / 16f);
            crop.Hardness = 0f;
            crop.TextureTop = texture;
            crop.TextureSide = texture;
            crop.TextureBottom = texture;
            crop.Drops = new[] { cropId + "_seed" };
            Register(crop);
            registeredStages++;
        }

        _cropStageCounts[cropId] = registeredStages;
        if (registeredStages == 0)
            GD.PrintErr($"[BlockRegistry] No crop textures found for {cropId}.");
        else
            GD.Print($"[BlockRegistry] {cropId}: registered {registeredStages} crop stages.");
    }

    public int GetCropStageCount(string cropId)
    {
        return _cropStageCounts.TryGetValue(cropId, out int count) ? count : 0;
    }

    private void RegisterKindlingPile(
        string species,
        string displayName,
        Texture2D sideTexture,
        Texture2D topTexture,
        string dropItemId)
    {
        var pile = new BlockResource();
        pile.BlockId = species + "_log_pile";
        pile.DisplayName = displayName;
        pile.IsSolid = true;
        pile.CanChisel = false;
        pile.Hardness = 1.0f;
        pile.IsFlammable = true;
        pile.CanRotate = true;
        pile.IsCustomShape = true;
        pile.CustomShapeSize = Vector3.One;
        pile.CustomModelPath = "res://Assets/Models/Custom/oakpile.json";
        pile.TextureTop = topTexture;
        pile.TextureSide = sideTexture;
        pile.TextureBottom = topTexture;
        pile.Drops = new[] { dropItemId };
        Register(pile);
    }

    // Create material-preserving slab and step variants from every ordinary
    // full solid block. The variants retain the source block's six face
    // textures and physical properties; their 2x2x2 BlockState mask provides
    // the actual half-block or step geometry.
    private void RegisterMaterialShapeVariants()
    {
        var sourceBlocks = new List<BlockResource>(_blocks.Values);
        foreach (BlockResource source in sourceBlocks)
        {
            if (source == null || !source.IsSolid || source.IsLiquid ||
                source.IsCustomShape || source.IsCross || source.IsFire ||
                source.IsFence || source.IsFlatGround || source.IsThinItem)
                continue;

            string id = source.BlockId ?? "";
            if (string.IsNullOrWhiteSpace(id) ||
                id is "air" or "item_display" or "grass_slab" or "slab" or "stairs" or "steps" ||
                id.StartsWith("farmland_", StringComparison.Ordinal) ||
                id.StartsWith("crop_", StringComparison.Ordinal) ||
                id.EndsWith("_slab", StringComparison.Ordinal) ||
                id.EndsWith("_steps", StringComparison.Ordinal))
                continue;

            RegisterMaterialShapeVariant(source, "_slab", "Slab");
            RegisterMaterialShapeVariant(source, "_steps", "Steps");
        }
    }

    private void RegisterMaterialShapeVariant(BlockResource source, string suffix, string shapeName)
    {
        string id = source.BlockId + suffix;
        if (_blocks.ContainsKey(id))
            return;

        var shape = new BlockResource
        {
            BlockId = id,
            DisplayName = source.DisplayName + " " + shapeName,
            TextureTop = source.TextureTop,
            TextureSide = source.TextureSide,
            TextureBottom = source.TextureBottom,
            TextureFront = source.TextureFront,
            TextureFrontLit = source.TextureFrontLit,
            TextureSideLeft = source.TextureSideLeft,
            TextureSideRight = source.TextureSideRight,
            CanChisel = true,
            IsSolid = source.IsSolid,
            IsTransparent = source.IsTransparent,
            CanRotate = source.CanRotate,
            IsAxisOrientedLog = source.IsAxisOrientedLog,
            CanHaveFeatures = source.CanHaveFeatures,
            GrassCanGrow = source.GrassCanGrow,
            SoundBreak = source.SoundBreak,
            SoundPlace = source.SoundPlace,
            SoundFootstep = source.SoundFootstep,
            Drops = new[] { id },
            Hardness = source.Hardness,
            Slipperiness = source.Slipperiness,
            LightLevel = source.LightLevel,
            IsFlammable = source.IsFlammable
        };
        Register(shape);
    }

    private void Register(BlockResource block)
    {
        _blocks[block.BlockId] = block;
        GD.Print($"  Registered: {block.BlockId}");
    }

    public BlockResource GetBlock(string blockId)
    {
        // Default BlockState values (for example, an unloaded neighbor) can
        // have a null BlockId. Dictionary<TKey, TValue> rejects null keys.
        if (string.IsNullOrWhiteSpace(blockId))
            return null;

        if (_blocks.TryGetValue(blockId, out BlockResource block))
            return block;

        GD.PrintErr($"BlockRegistry: Block not found: {blockId}");
        return null;
    }

    public bool BlockExists(string blockId)
    {
        return _blocks.ContainsKey(blockId);
    }

    public IEnumerable<BlockResource> GetAllBlocks()
    {
        return _blocks.Values;
    }
}