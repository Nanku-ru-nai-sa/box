// UPDATED FILE - replaces your existing ItemRegistry.cs
// Added: RegisterRuntime(), so crafted tools can be added to the registry
// after the game has already started (your original _items dictionary
// was private with no way to add to it after _Ready).
//
// FIXED: _Ready() previously did nothing but call LoadPersistedRecipes() -
// _items started completely empty and stayed that way for every plain
// material (dirt, stone, sand, etc.), which is why they were showing up
// as "Item not found" and had no tooltip. RegisterBaseItems() below
// rebuilds that base set automatically instead of needing every material
// hand-listed:
//   1. Every block in BlockRegistry gets a matching item (so ANY block,
//      including brand new ones, is always at least name+tooltip-ready,
//      even before a dedicated item icon exists for it).
//   2. Anything else with an icon in Assets/Textures/Items/ but no
//      matching block (typed wood sticks, ores, food, crafting materials, etc.) gets
//      registered too, just not placeable.

using Godot;
using System;
using System.Collections.Generic;

[GlobalClass]
public partial class ItemRegistry : Node
{
    public static ItemRegistry Instance { get; private set; }
    private Dictionary<string, ItemResource> _items = new();

    public override void _Ready()
    {
        Instance = this;

        // BlockRegistry is also an autoload but isn't guaranteed to have
        // run its own _Ready() yet at this exact point - autoload _Ready()
        // order (ItemRegistry is actually listed BEFORE BlockRegistry in
        // project.godot) isn't something to rely on. CallDeferred pushes
        // this to right after every autoload's _Ready() has finished, so
        // BlockRegistry.Instance is safely populated by the time
        // RegisterBaseItems reads from it.
        CallDeferred(nameof(RegisterBaseItems));
    }

    private void RegisterBaseItems()
    {
        if (BlockRegistry.Instance != null)
        {
            foreach (var block in BlockRegistry.Instance.GetAllBlocks())
            {
                // Internal world states are not inventory items.
                if (block.BlockId == "item_display" || block.BlockId == "grass_slab" ||
                    block.BlockId.StartsWith("farmland_") ||
                    block.BlockId.StartsWith("crop_")) continue;
                if (_items.ContainsKey(block.BlockId)) continue;
                var item = new ItemResource();
                item.ItemId       = block.BlockId;
                item.DisplayName  = block.DisplayName;
                item.Icon         = block.TextureSide;
                item.IsStackable  = true;
                item.MaxStackSize = 100;
                item.PlacesBlockId = block.BlockId;
                item.FuelBurnSeconds = block.IsFlammable ? 10f : 0f;
                if (block.BlockId == "log") item.FuelBurnSeconds = 20f;
                if (block.BlockId == "planks") item.FuelBurnSeconds = 10f;
                if (block.BlockId == "twig") item.FuelBurnSeconds = 3f;
                _items[block.BlockId] = item;
            }
        }
        else
        {
            GD.PrintErr("ItemRegistry: BlockRegistry.Instance was still null on deferred init - block items were not registered.");
        }

        foreach (string gun in new[] { "pistol", "smg" })
        {
            var item = new ItemResource { ItemId = gun, DisplayName = gun == "pistol" ? "Pistol" : "SMG", IsStackable = false, MaxStackSize = 1 };
            // Keep model transform and firearm stats per item so future weapons
            // can use the same data-driven ammunition/reload system.
            bool isPistol = gun == "pistol";
            item.HeldModelPosition = isPistol
                ? new Vector3(0.0401f, 0.1719f, 0f)
                : new Vector3(0f, 0.0428f, 0.1755f);
            item.HeldModelRotationDegrees = isPistol
                ? new Vector3(-85.7661f, 32.8162f, -32.8162f)
                : new Vector3(-88.9284f, 88.9737f, -88.9486f);
            item.AmmoTypeId = "light_ammo";
            item.MagazineSize = isPistol ? 16 : 40;
            item.FireDamage = isPistol ? 2f : 1f;
            item.FireIntervalSeconds = isPistol ? 0.24f : 0.10f;
            item.ReloadDurationSeconds = isPistol ? 0.95f : 1.25f;
            item.RecoilKickBack = isPistol ? 0.026f : 0.026f;
            item.RecoilPitchDegrees = isPistol ? 1.2f : 0.9f;
            item.RecoilRollDegrees = isPistol ? 0.325f : 0.22f;
            string path = $"res://Assets/Models/Custom/guns/{gun}.png";
            if (ResourceLoader.Exists(path)) item.Icon = ResourceLoader.Load<Texture2D>(path);
            _items[gun] = item;
        }

        // Death crosses carry a unique saved custom name, so they must
        // occupy their own inventory slot rather than stacking together.
        if (_items.TryGetValue("death_cross", out ItemResource deathCrossItem))
        {
            deathCrossItem.IsStackable = false;
            deathCrossItem.MaxStackSize = 1;
            deathCrossItem.Description = "A marker recording a character's name, cause of death, and coordinates.";
            deathCrossItem.HeldModelPosition = new Vector3(-0.0625f, 0.25f, -0.1875f);
            deathCrossItem.HeldModelRotationDegrees = new Vector3(-18.0127f, -92.8219f, 78.5161f);
            deathCrossItem.HeldModelScale = new Vector3(0.38f, 0.554f, 0.6107f);
        }

        // The door has a dedicated inventory artwork separate from its
        // world-block texture. Keep the world mesh texture untouched and
        // use this artwork for the placeable door item icon.
        const string oakDoorItemIconPath =
            "res://Assets/Textures/Items/block item/oak_door.png";
        if (_items.TryGetValue("oak_door", out ItemResource oakDoorItem) &&
            ResourceLoader.Exists(oakDoorItemIconPath))
        {
            oakDoorItem.Icon = ResourceLoader.Load<Texture2D>(oakDoorItemIconPath);
        }

        // Show only fire's first 16x16 animation frame in inventory icons;
        // the world renderer animates the full vertical strip.
        if (_items.TryGetValue("fire", out ItemResource fireItem))
        {
            Texture2D fireAtlas = ResourceLoader.Load<Texture2D>(
                "res://Assets/Textures/Element/fire.png");
            if (fireAtlas != null)
            {
                var fireIcon = new AtlasTexture
                {
                    Atlas = fireAtlas,
                    Region = new Rect2(0, 0, 16, 16)
                };
                fireItem.Icon = fireIcon;
            }
        }

        // Give the oak-specific small log stages the matching crafting icons.
        foreach (var stage in new[]
        {
            ("oak_twig", "twig.png", "Oak Twig"),
            ("oak_tiny_log", "tiny_log.png", "Oak Tiny Log"),
            ("oak_small_log", "small_log.png", "Oak Small Log")
        })
        {
            if (!_items.TryGetValue(stage.Item1, out ItemResource stageItem))
                continue;

            stageItem.DisplayName = stage.Item3;
            string stageIconPath = $"res://Assets/Textures/Items/stick/{stage.Item2}";
            if (ResourceLoader.Exists(stageIconPath))
                stageItem.Icon = ResourceLoader.Load<Texture2D>(stageIconPath);
        }

        foreach (string id in ItemCatalog.GetAllItemIds())
        {
            if (_items.ContainsKey(id)) continue;
            var item = new ItemResource();
            item.ItemId        = id;
            item.DisplayName   = PrettifyId(id);
            string stickIconPath = $"res://Assets/Textures/Items/stick/{id}.png";
            string rootIconPath = $"res://Assets/Textures/Items/{id}.png";
            string seedIconPath = $"res://Assets/Textures/Items/seeds/{id}.png";
            if (ResourceLoader.Exists(stickIconPath))
                item.Icon = ResourceLoader.Load<Texture2D>(stickIconPath);
            else if (ResourceLoader.Exists(rootIconPath))
                item.Icon = ResourceLoader.Load<Texture2D>(rootIconPath);
            else if (ResourceLoader.Exists(seedIconPath))
                item.Icon = ResourceLoader.Load<Texture2D>(seedIconPath);
            else
            {
                string nestedIconPath = FindItemTexturePath("res://Assets/Textures/Items", id);
                if (string.IsNullOrEmpty(nestedIconPath) &&
                    id.StartsWith("chalk_", StringComparison.OrdinalIgnoreCase))
                {
                    const string chalkFolder = "res://Assets/Textures/Items/tool/chalk";
                    nestedIconPath = FindItemTexturePath(chalkFolder, id);
                    if (string.IsNullOrEmpty(nestedIconPath))
                    {
                        string chalkSourceId = id.Substring("chalk_".Length);
                        if (chalkSourceId.EndsWith("_alt", StringComparison.OrdinalIgnoreCase))
                            chalkSourceId = chalkSourceId.Substring(0, chalkSourceId.Length - 4);
                        nestedIconPath = FindItemTexturePath(chalkFolder, chalkSourceId);
                    }
                }

                if (!string.IsNullOrEmpty(nestedIconPath))
                    item.Icon = ResourceLoader.Load<Texture2D>(nestedIconPath);
            }
            item.IsStackable   = true;
            item.MaxStackSize  = 100;
            item.PlacesBlockId = ""; // no matching block - not placeable, just a held/crafting item
            if (id == "oak_stick" || id == "birch_stick" || id == "pine_stick")
                item.FuelBurnSeconds = 5f;
            _items[id] = item;
        }


        RegisterFarmingItem("scythe", "Scythe", false, "Tool for preparing soil.");
        // Legacy save compatibility: old hoe items now behave and display as scythes.
        RegisterFarmingItem("hoe", "Scythe", false, "Legacy item now treated as a scythe.");
        RegisterFarmingItem("wheat_seed", "Wheat Seeds", true, "Plant on tilled soil.");
        RegisterFarmingItem("corn_seed", "Corn Seeds", true, "Plant on tilled soil.");
        RegisterFarmingItem("tomato_seed", "Tomato Seeds", true, "Plant on tilled soil.");
        RegisterFarmingItem("wheat", "Wheat", true, "Harvested wheat.");
        RegisterFarmingItem("corn", "Corn", true, "Harvested corn.");
        RegisterFarmingItem("tomato", "Tomato", true, "Harvested tomatoes.");

        GD.Print($"ItemRegistry loaded {_items.Count} items.");

        // Rebuild any Tool Bench crafted tools from their persisted recipes
        // BEFORE anything (e.g. loading a save) tries to look one up by id.
        // Fixes: crafted tools showing no icon/stats after restarting the game.
        ToolCrafting.LoadPersistedRecipes();
        RegisterBasicFlintTools();
        RegisterEarlyWeapons();
        RegisterPilotHelmet();
        RegisterChiselItem();
        RegisterCoalOreCreativeItems();
        RegisterCopperOreItem();
        RegisterCopperOreCreativeItems();
        RegisterWand();
        RegisterEarthStaff();
        RegisterLightSpeedShoes();
        RegisterFireStarterItems();
        RegisterNoveltyItems();
    }

    private void RegisterNoveltyItems()
    {
        var eightBall = new ItemResource
        {
            ItemId = "magic_8_ball",
            DisplayName = "Magic 8 Ball",
            Description = "Ask a question and shake for an answer.",
            IsStackable = false,
            MaxStackSize = 1
        };
        string eightBallIcon = FindItemTexturePath("res://Assets/Textures/Items", "magic_8_ball");
        if (string.IsNullOrEmpty(eightBallIcon))
            eightBallIcon = FindItemTexturePath("res://Assets/Textures/Items", "magic8ball");
        eightBall.Icon = !string.IsNullOrEmpty(eightBallIcon)
            ? ResourceLoader.Load<Texture2D>(eightBallIcon)
            : null;
        eightBall.Icon ??= CreateNoveltyFallbackIcon("magic_8_ball");
        _items[eightBall.ItemId] = eightBall;

        var boomerang = new ItemResource
        {
            ItemId = "boomerang",
            DisplayName = "Boomerang",
            Description = "A spinning throwing weapon that flies out and returns to its owner.",
            IsStackable = false,
            MaxStackSize = 1
        };
        string boomerangIcon = FindItemTexturePath("res://Assets/Textures/Items", "boomerang");
        boomerang.Icon = !string.IsNullOrEmpty(boomerangIcon)
            ? ResourceLoader.Load<Texture2D>(boomerangIcon)
            : null;
        boomerang.Icon ??= CreateNoveltyFallbackIcon("boomerang");
        _items[boomerang.ItemId] = boomerang;
    }

    private static Texture2D CreateNoveltyFallbackIcon(string itemId)
    {
        Image image = Image.CreateEmpty(16, 16, false, Image.Format.Rgba8);
        image.Fill(Colors.Transparent);

        if (itemId == "magic_8_ball")
        {
            Color black = new(0.025f, 0.025f, 0.03f);
            Color shine = new(0.18f, 0.2f, 0.24f);
            Color window = new(0.12f, 0.32f, 0.55f);
            for (int y = 1; y < 15; y++)
            for (int x = 1; x < 15; x++)
            {
                int dx = x - 8;
                int dy = y - 8;
                if (dx * dx + dy * dy <= 49)
                    image.SetPixel(x, y, black);
            }
            for (int y = 3; y < 6; y++)
            for (int x = 4; x < 7; x++)
                image.SetPixel(x, y, shine);
            for (int y = 5; y < 12; y++)
            for (int x = 4; x < 12; x++)
            {
                int dx = x - 8;
                int dy = y - 8;
                if (dx * dx + dy * dy <= 13)
                    image.SetPixel(x, y, window);
            }
            string[] eight =
            {
                "01110", "10001", "10001", "01110",
                "10001", "10001", "01110"
            };
            for (int y = 0; y < eight.Length; y++)
            for (int x = 0; x < eight[y].Length; x++)
                if (eight[y][x] == '1')
                    image.SetPixel(x + 5, y + 5, Colors.White);
        }
        else if (itemId == "boomerang")
        {
            Color wood = new(0.48f, 0.27f, 0.12f);
            Color highlight = new(0.78f, 0.53f, 0.25f);
            for (int x = 2; x <= 13; x++)
            {
                float t = (x - 2) / 11f;
                int centerY = 3 + Mathf.RoundToInt(Mathf.Sin(t * Mathf.Pi) * 9f);
                for (int dy = -1; dy <= 1; dy++)
                {
                    int y = centerY + dy;
                    if (y >= 0 && y < 16)
                        image.SetPixel(x, y, dy == -1 ? highlight : wood);
                }
            }
            image.SetPixel(7, 11, highlight);
            image.SetPixel(8, 11, highlight);
        }

        return ImageTexture.CreateFromImage(image);
    }

    // Make the basic flint-and-oak-stick versions available to the normal
    // crafting grid as well as the Tool Bench. Their ids match the dynamic
    // ids used by ToolCrafting, so crafted items remain fully compatible.
    private void RegisterBasicFlintTools()
    {
        foreach (ToolFamily family in new[]
        {
            ToolFamily.Pickaxe, ToolFamily.Axe, ToolFamily.Shovel,
            ToolFamily.Sword, ToolFamily.Scythe, ToolFamily.Hammer
        })
        {
            var materials = new Dictionary<PartSlot, string>
            {
                [PartSlot.HeadA] = "flint",
                [PartSlot.Handle] = "oak_stick"
            };
            ToolCrafting.CraftTool(family, null, materials);
        }
    }


    private void RegisterEarlyWeapons()
    {
        RegisterEarlyWeapon(
            "sharp_stick", "Sharp Stick", "Dagger", 32, "", 0f,
            "A simple pointed wooden weapon.");
        RegisterEarlyWeapon(
            "sharp_bamboo", "Sharp Bamboo", "Dagger", 64, "looter", 0.25f,
            "A light bamboo blade. Occasionally increases mob drops.");
        RegisterEarlyWeapon(
            "bone_club", "Bone Club", "Club", 100, "unbreaking", 0.25f,
            "A sturdy club. Has a chance to avoid durability loss.");
    }

    private void RegisterEarlyWeapon(
        string id,
        string displayName,
        string toolType,
        int durability,
        string traitId,
        float traitMagnitude,
        string description)
    {
        if (!_items.TryGetValue(id, out ItemResource item))
            item = new ItemResource();

        item.ItemId = id;
        item.DisplayName = displayName;
        item.Description = description;
        item.IsEquippable = true;
        item.EquipSlot = "hand";
        item.IsStackable = false;
        item.MaxStackSize = 1;
        item.ToolType = toolType;
        item.AttackDamage = 1f;
        item.HasDurability = true;
        item.MaxDurability = durability;
        item.ToolTraitId = traitId;
        item.ToolTraitMagnitude = traitMagnitude;

        string iconPath = FindItemTexturePath("res://Assets/Textures/Items", id);
        if (!string.IsNullOrEmpty(iconPath))
            item.Icon = ResourceLoader.Load<Texture2D>(iconPath);

        _items[id] = item;
    }

    private void RegisterPilotHelmet()
    {
        var helmet = new ItemResource();
        helmet.ItemId = "pilot_helmet";
        helmet.DisplayName = "Pilot Helmet";
        helmet.Description = "Pilot movement gear. Enables wall running, wall jumps, mantling, double jumps and sprint slides while equipped.";
        helmet.IsEquippable = true;
        helmet.EquipSlot = "Helmet";
        helmet.IsStackable = false;
        helmet.MaxStackSize = 1;
        helmet.GrantsWallClimb = true;
        helmet.GrantsDoubleJump = true;
        string helmetIconPath = FindItemTexturePath("res://Assets/Textures/Items", helmet.ItemId);
        if (!string.IsNullOrEmpty(helmetIconPath))
            helmet.Icon = ResourceLoader.Load<Texture2D>(helmetIconPath);
        _items[helmet.ItemId] = helmet;
    }

    private void RegisterCoalOreCreativeItems()
    {
        const string coalIconPath = "res://Assets/Textures/Overlay/coal_ore.png";
        Texture2D coalIcon = ResourceLoader.Exists(coalIconPath)
            ? ResourceLoader.Load<Texture2D>(coalIconPath)
            : null;

        for (int level = 1; level <= 4; level++)
        {
            string id = $"coal_ore_{level}";
            int pieces = level;
            var item = new ItemResource();
            item.ItemId = id;
            item.DisplayName = $"Coal Ore ({pieces} Piece{(pieces == 1 ? "" : "s")})";
            item.Description = $"Test block showing {pieces} visible 8x8 coal texture piece{(pieces == 1 ? "" : "s")}. Break it to receive {pieces} coal.";
            item.Icon = coalIcon;
            item.IsStackable = true;
            item.MaxStackSize = 100;
            item.PlacesBlockId = "stone";
            _items[id] = item;
        }
    }

    private void RegisterCopperOreItem()
    {
        if (!_items.TryGetValue("copper", out ItemResource copper))
            copper = new ItemResource();

        copper.ItemId = "copper";
        copper.DisplayName = "Copper";
        copper.Description = "Copper ore collected from copper deposits.";
        copper.IsStackable = true;
        copper.MaxStackSize = 100;
        copper.PlacesBlockId = "";

        const string iconPath = "res://Assets/Textures/Items/Copper_ore.png";
        if (ResourceLoader.Exists(iconPath))
            copper.Icon = ResourceLoader.Load<Texture2D>(iconPath);

        _items[copper.ItemId] = copper;
    }

    // Matching the coal test entries, these let us spawn copper-bearing
    // stone samples with one through four visible ore quadrants in Creative.
    private void RegisterCopperOreCreativeItems()
    {
        const string copperIconPath = "res://Assets/Textures/Overlay/copper_ore.png";
        Texture2D copperIcon = ResourceLoader.Exists(copperIconPath)
            ? ResourceLoader.Load<Texture2D>(copperIconPath)
            : null;

        for (int level = 1; level <= 4; level++)
        {
            string id = $"copper_ore_{level}";
            int pieces = level;
            var item = new ItemResource();
            item.ItemId = id;
            item.DisplayName = $"Copper Ore ({pieces} Piece{(pieces == 1 ? "" : "s")})";
            item.Description = $"Test block showing {pieces} visible 8x8 copper texture piece{(pieces == 1 ? "" : "s")}. Break it to receive {pieces} copper.";
            item.Icon = copperIcon;
            item.IsStackable = true;
            item.MaxStackSize = 100;
            item.PlacesBlockId = "stone";
            _items[id] = item;
        }
    }


    private void RegisterFireStarterItems()
    {
        RegisterFireStarter("fire_plough", "Fire Plough", 3,
            "A simple tool for starting fires.");
        RegisterFireStarter("flint_charge", "Flint Charge", 32,
            "A reusable flint fire starter.");
    }

    private void RegisterFireStarter(string id, string displayName, int durability, string description)
    {
        var item = new ItemResource();
        item.ItemId = id;
        item.DisplayName = displayName;
        item.Description = description;
        item.IsStackable = false;
        item.MaxStackSize = 1;
        item.HasDurability = true;
        item.MaxDurability = durability;
        item.CanIgnite = true;

        string iconPath = $"res://Assets/Textures/Items/tool/fire/{id}.png";
        if (ResourceLoader.Exists(iconPath))
            item.Icon = ResourceLoader.Load<Texture2D>(iconPath);

        _items[id] = item;
    }

    private void RegisterWand()
    {
        if (!_items.TryGetValue("wand", out ItemResource wand))
            return;

        wand.DisplayName = "Wand";
        wand.Description =
            "Right-click a solid block face to extend connected matching blocks by one layer.";
        wand.ToolType = "Wand";
    }

    private void RegisterEarthStaff()
    {
        if (!_items.TryGetValue("earth_staff", out ItemResource staff))
            staff = new ItemResource();

        staff.ItemId = "earth_staff";
        staff.DisplayName = "Earth Staff";
        staff.Description =
            "Right-click a solid block face to extend connected matching blocks by one layer. Uses 1 durability per successful use.";
        staff.ToolType = "Wand";
        staff.IsStackable = false;
        staff.MaxStackSize = 1;
        staff.HasDurability = true;
        staff.MaxDurability = 200;
        staff.PlacesBlockId = "";

        const string iconPath = "res://Assets/Textures/Items/tool/wand/earth_staff.png";
        if (ResourceLoader.Exists(iconPath))
            staff.Icon = ResourceLoader.Load<Texture2D>(iconPath);

        _items[staff.ItemId] = staff;
    }

    private void RegisterLightSpeedShoes()
    {
        var shoes = new ItemResource();
        shoes.ItemId = "light_speed_shoes";
        shoes.DisplayName = "Light Speed Shoes";
        shoes.Description =
            "Restores the faster movement speeds used before the standard movement adjustment.";
        shoes.IsEquippable = true;
        shoes.EquipSlot = "Boots";
        shoes.IsStackable = false;
        shoes.MaxStackSize = 1;

        // Base movement is now Minecraft-like. These bonuses restore the
        // exact previous Box movement values while the shoes are equipped.
        shoes.BonusMovementSpeed = 0.683f; // 4.317 -> 5.0
        shoes.BonusSprintSpeed = 2.388f;  // 5.612 -> 8.0
        shoes.BonusCrouchSpeed = 1.205f;  // 1.295 -> 2.5

        const string iconPath = "res://Assets/Textures/Items/drop/boot.png";
        if (ResourceLoader.Exists(iconPath))
            shoes.Icon = ResourceLoader.Load<Texture2D>(iconPath);

        _items[shoes.ItemId] = shoes;
    }

    private void RegisterChiselItem()
    {
        var chisel = new ItemResource();
        chisel.ItemId = "chisel";
        chisel.DisplayName = "Chisel";
        chisel.Description = "Removes one small section from a chiselable block.";
        chisel.IsStackable = false;
        chisel.MaxStackSize = 1;
        chisel.IsChisel = true;
        chisel.ToolType = "Chisel";

        const string iconPath = "res://Assets/Textures/Items/chisel.png";
        if (ResourceLoader.Exists(iconPath))
            chisel.Icon = ResourceLoader.Load<Texture2D>(iconPath);

        _items[chisel.ItemId] = chisel;
    }

    private void RegisterFarmingItem(string id, string name, bool stackable, string description)
    {
        var item = new ItemResource();
        item.ItemId = id;
        item.DisplayName = name;
        item.Description = description;
        item.IsStackable = stackable;
        item.MaxStackSize = stackable ? 64 : 1;
        if (id == "scythe" || id == "hoe") item.ToolType = "Scythe";

        string iconId = id switch
        {
            "wheat_seed" => "wheat_seeds",
            "corn_seed" => "corn_seeds",
            "tomato_seed" => "tomato_seeds",
            _ => id
        };
        string iconPath = FindItemTexturePath("res://Assets/Textures/Items", iconId);
        if (!string.IsNullOrEmpty(iconPath))
            item.Icon = ResourceLoader.Load<Texture2D>(iconPath);

        _items[id] = item;
    }

    private static string FindItemTexturePath(string folderPath, string itemId)
    {
        if (string.IsNullOrWhiteSpace(folderPath) || string.IsNullOrWhiteSpace(itemId))
            return "";

        using var dir = DirAccess.Open(folderPath);
        if (dir == null)
            return "";

        foreach (string fileName in dir.GetFiles())
        {
            if (!fileName.EndsWith(".png", StringComparison.OrdinalIgnoreCase))
                continue;

            string baseName = fileName.Substring(0, fileName.Length - 4);
            if (string.Equals(baseName, itemId, StringComparison.OrdinalIgnoreCase))
            {
                string path = $"{folderPath}/{fileName}";
                if (ResourceLoader.Exists(path))
                    return path;
            }
        }

        foreach (string child in dir.GetDirectories())
        {
            string nested = FindItemTexturePath($"{folderPath}/{child}", itemId);
            if (!string.IsNullOrEmpty(nested))
                return nested;
        }

        return "";
    }

    // "tool_bench" -> "Tool Bench", "diamond_ore" -> "Diamond Ore". Only
    // used for items with no matching BlockResource (those use the
    // block's own DisplayName instead, which can be hand-tuned).
    private static string PrettifyId(string id)
    {
        string[] words = id.Split('_', StringSplitOptions.RemoveEmptyEntries);
        for (int i = 0; i < words.Length; i++)
            words[i] = words[i].Length > 0 ? char.ToUpper(words[i][0]) + words[i].Substring(1) : words[i];
        return string.Join(" ", words);
    }

    private static string ResolveLegacyItemId(string itemId)
    {
        return itemId?.ToLowerInvariant() switch
        {
            // Older saves and UI hooks used the generic ladder/tool names.
            // The registry now stores species-specific ladders and
            // material-specific tools.
            "ladder" => "oak_ladder",
            "pickaxe" => "tool_pickaxe_flint_oak_stick",
            "shovel" => "tool_shovel_flint_oak_stick",
            _ => itemId
        };
    }

    private void EnsureLegacyBasicToolRegistered(string itemId)
    {
        if (itemId != "pickaxe" && itemId != "shovel")
            return;

        string resolved = ResolveLegacyItemId(itemId);
        if (_items.ContainsKey(resolved))
            return;

        ToolFamily family = itemId == "pickaxe" ? ToolFamily.Pickaxe : ToolFamily.Shovel;
        var materials = new Dictionary<PartSlot, string>
        {
            [PartSlot.HeadA] = "flint",
            [PartSlot.Handle] = "oak_stick"
        };
        ToolCrafting.CraftTool(family, null, materials);
    }

    public ItemResource GetItem(string itemId)
    {
        if (string.IsNullOrEmpty(itemId))
            return null;

        string resolvedItemId = ResolveLegacyItemId(itemId);
        if (_items.TryGetValue(resolvedItemId, out ItemResource item))
            return item;

        // Some older callers still ask for generic pickaxe/shovel IDs.
        // Register their default Flint/Oak variants on demand if startup
        // has not yet rebuilt the basic tool catalog.
        EnsureLegacyBasicToolRegistered(itemId);
        if (!string.Equals(resolvedItemId, itemId, StringComparison.Ordinal) &&
            _items.TryGetValue(resolvedItemId, out item))
            return item;

        // Silk drops encode the complete BlockState in their item ID so
        // they can survive inventory saves without a separate slot payload.
        if (SilkBlockItem.TryDecode(itemId, out BlockState savedBlock))
        {
            BlockResource block = BlockRegistry.Instance?.GetBlock(savedBlock.BlockId);
            var silkItem = new ItemResource
            {
                ItemId = itemId,
                DisplayName = $"{block?.DisplayName ?? savedBlock.BlockId} (Silk)",
                Description = "A block preserved with its current shape and features.",
                Icon = block?.TextureSide ?? block?.TextureTop,
                PlacesBlockId = savedBlock.BlockId,
                IsStackable = false,
                MaxStackSize = 1
            };
            _items[itemId] = silkItem;
            return silkItem;
        }

        GD.PrintErr($"ItemRegistry: Item not found: {itemId}");
        return null;
    }

    public bool ItemExists(string itemId)
    {
        if (string.IsNullOrEmpty(itemId))
            return false;
        return _items.ContainsKey(ResolveLegacyItemId(itemId));
    }

    public IEnumerable<ItemResource> GetAllItems()
    {
        return _items.Values;
    }

    // NEW: registers an item created at runtime (e.g. a freshly-crafted
    // tool from ToolCrafting.CraftTool). Safe to call multiple times with
    // the same ItemId - it will only register the first time.
    public void RegisterRuntime(ItemResource item)
    {
        if (item == null || string.IsNullOrEmpty(item.ItemId))
        {
            GD.PrintErr("ItemRegistry: Tried to register a null item or one with no ItemId.");
            return;
        }

        if (!_items.ContainsKey(item.ItemId))
        {
            _items[item.ItemId] = item;
            GD.Print($"ItemRegistry: Runtime-registered {item.ItemId}");
        }
    }

    // Restore the exact ItemResource snapshot saved into a wall-buy chalk feature.
    public void RegisterOrReplaceRuntime(ItemResource item)
    {
        if (item == null || string.IsNullOrEmpty(item.ItemId))
        {
            GD.PrintErr("ItemRegistry: Tried to replace a null item or one with no ItemId.");
            return;
        }

        _items[item.ItemId] = item;
    }
}