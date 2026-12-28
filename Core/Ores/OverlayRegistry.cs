using Godot;
using System;
using System.Collections.Generic;
using System.Linq;

public partial class OverlayRegistry : Node
{
    public static OverlayRegistry Instance { get; private set; }

    private Dictionary<string, OverlayResource> _overlays = new();

    public override void _Ready()
    {
        Instance = this;

        RegisterOverlays();

        GD.Print($"OverlayRegistry loaded {_overlays.Count} overlays.");
    }

    private void RegisterOverlays()
    {
        // ============================================================
        // ORES
        // ============================================================

        var coalTex =
            ResourceLoader.Load<Texture2D>(
                "res://Assets/Textures/Overlay/coal_ore.png");

        var ironTex =
            ResourceLoader.Load<Texture2D>(
                "res://Assets/Textures/Overlay/iron_ore.png");

        var goldTex =
            ResourceLoader.Load<Texture2D>(
                "res://Assets/Textures/Overlay/gold_ore.png");

        var diamondTex =
            ResourceLoader.Load<Texture2D>(
                "res://Assets/Textures/Overlay/diamond_ore.png");

        var tinTex =
            ResourceLoader.Load<Texture2D>(
                "res://Assets/Textures/Overlay/tin_ore.png");

        var copperTex =
            ResourceLoader.Load<Texture2D>(
                "res://Assets/Textures/Overlay/copper_ore.png");

        var mithrilTex =
            ResourceLoader.Load<Texture2D>(
                "res://Assets/Textures/Overlay/mithril_ore.png");


        // Legacy saves using "ore:coal" keep the full texture. New coal
        // blocks use one of 15 quadrant masks, where each visible 8x8
        // quadrant represents one piece of coal.
        Register(new OverlayResource
        {
            OverlayId = "ore:coal",
            DisplayName = "Coal",
            OverlayTexture = coalTex,
            ItemId = "coal",
            DropCount = 4
        });
        RegisterOreMaskOverlays(coalTex, "coal", "Coal", "coal");

        Register(new OverlayResource
        {
            OverlayId = "ore:iron",
            DisplayName = "Iron",
            OverlayTexture = ironTex,
            ItemId = "iron"
        });

        Register(new OverlayResource
        {
            OverlayId = "ore:tin",
            DisplayName = "Tin",
            OverlayTexture = tinTex,
            ItemId = "tin"
        });

        Register(new OverlayResource
        {
            OverlayId = "ore:copper",
            DisplayName = "Copper",
            OverlayTexture = copperTex,
            ItemId = "copper"
        });
        RegisterOreMaskOverlays(copperTex, "copper", "Copper", "copper");

        Register(new OverlayResource
        {
            OverlayId = "ore:gold",
            DisplayName = "Gold",
            OverlayTexture = goldTex,
            ItemId = "gold"
        });

        Register(new OverlayResource
        {
            OverlayId = "ore:diamond",
            DisplayName = "Diamond",
            OverlayTexture = diamondTex,
            ItemId = "diamond"
        });

        Register(new OverlayResource
        {
            OverlayId = "ore:mithril",
            DisplayName = "Mithril",
            OverlayTexture = mithrilTex,
            ItemId = "mithril"
        });


        // ============================================================
        // TREE ROOTS
        // ============================================================

        var root1Tex =
            ResourceLoader.Load<Texture2D>(
                "res://Assets/Textures/Overlay/root1.png");

        var root2Tex =
            ResourceLoader.Load<Texture2D>(
                "res://Assets/Textures/Overlay/root2.png");

        var root3Tex =
            ResourceLoader.Load<Texture2D>(
                "res://Assets/Textures/Overlay/root3.png");


        Register(new OverlayResource
        {
            OverlayId = "root:root1",
            DisplayName = "Roots",
            OverlayTexture = root1Tex,
            ItemId = "root",
            DropCount = 1
        });

        Register(new OverlayResource
        {
            OverlayId = "root:root2",
            DisplayName = "Roots",
            OverlayTexture = root2Tex,
            ItemId = "root",
            DropCount = 2
        });

        Register(new OverlayResource
        {
            OverlayId = "root:root3",
            DisplayName = "Roots",
            OverlayTexture = root3Tex,
            ItemId = "root",
            DropCount = 3
        });

        foreach (string species in new[] { "oak", "birch", "pine" })
        {
            Register(new OverlayResource
            {
                OverlayId = "root:" + species + ":root1",
                DisplayName = species + " Roots",
                OverlayTexture = root1Tex,
                ItemId = "root",
                DropCount = 1
            });
            Register(new OverlayResource
            {
                OverlayId = "root:" + species + ":root2",
                DisplayName = species + " Roots",
                OverlayTexture = root2Tex,
                ItemId = "root",
                DropCount = 2
            });
            Register(new OverlayResource
            {
                OverlayId = "root:" + species + ":root3",
                DisplayName = species + " Roots",
                OverlayTexture = root3Tex,
                ItemId = "root",
                DropCount = 3
            });
            Register(new OverlayResource
            {
                // Terminal root marker reuses the root3 artwork and drop.
                OverlayId = "root:" + species + ":root4",
                DisplayName = species + " Roots",
                OverlayTexture = root3Tex,
                ItemId = "root",
                DropCount = 3
            });
        }

        RegisterWallChalkOverlays();

        GD.Print("Overlays registered.");
    }

    public static string GetCoalMaskFeature(int mask)
    {
        return GetOreMaskFeature("coal", mask);
    }

    public static string GetCopperMaskFeature(int mask)
    {
        return GetOreMaskFeature("copper", mask);
    }

    private static string GetOreMaskFeature(string oreId, int mask)
    {
        return $"ore:{oreId}:mask:{Mathf.Clamp(mask, 1, 15)}";
    }

    public static int GetCoalMaskForLevel(int level)
    {
        return level switch
        {
            1 => 0b0001,
            2 => 0b1001,
            3 => 0b0111,
            _ => 0b1111
        };
    }

    public static int GetCopperMaskForLevel(int level)
    {
        return GetCoalMaskForLevel(level);
    }

    private void RegisterOreMaskOverlays(
        Texture2D sourceTexture,
        string oreId,
        string displayName,
        string itemId)
    {
        if (sourceTexture == null)
        {
            GD.PrintErr($"OverlayRegistry: {oreId}_ore.png could not be loaded; split overlays are unavailable.");
            return;
        }

        Image sourceImage = sourceTexture.GetImage();
        if (sourceImage == null || sourceImage.IsEmpty() ||
            sourceImage.GetWidth() != 16 || sourceImage.GetHeight() != 16)
        {
            GD.PrintErr($"OverlayRegistry: {oreId}_ore.png must be exactly 16x16 for split overlays.");
            return;
        }

        for (int mask = 1; mask <= 15; mask++)
        {
            Image variantImage = Image.CreateEmpty(
                sourceImage.GetWidth(),
                sourceImage.GetHeight(),
                false,
                Image.Format.Rgba8);

            for (int py = 0; py < sourceImage.GetHeight(); py++)
            {
                for (int px = 0; px < sourceImage.GetWidth(); px++)
                {
                    int quadrant = (py < 8 ? 0 : 2) + (px < 8 ? 0 : 1);
                    bool visible = (mask & (1 << quadrant)) != 0;
                    Color pixel = visible
                        ? sourceImage.GetPixel(px, py)
                        : new Color(0, 0, 0, 0);
                    variantImage.SetPixel(px, py, pixel);
                }
            }

            int pieceCount = CountMaskPieces(mask);
            Register(new OverlayResource
            {
                OverlayId = GetOreMaskFeature(oreId, mask),
                DisplayName = pieceCount == 1 ? displayName : $"{displayName} x{pieceCount}",
                OverlayTexture = ImageTexture.CreateFromImage(variantImage),
                ItemId = itemId,
                DropCount = pieceCount
            });
        }
    }

    private static int CountMaskPieces(int mask)
    {
        int count = 0;
        for (int bit = 0; bit < 4; bit++)
            if ((mask & (1 << bit)) != 0)
                count++;
        return count;
    }

    private void RegisterWallChalkOverlays()
    {
        const string folder = "res://Assets/Textures/Items/tool/chalk/";
        using var directory = DirAccess.Open(folder);
        if (directory == null)
        {
            GD.PrintErr($"OverlayRegistry: could not open wall-chalk folder: {folder}");
            return;
        }

        foreach (string fileName in directory.GetFiles())
        {
            if (!fileName.EndsWith(".png", StringComparison.OrdinalIgnoreCase))
                continue;

            string fileId = fileName.Substring(0, fileName.Length - 4);
            bool isAlreadyPrefixed = fileId.StartsWith("chalk_", StringComparison.OrdinalIgnoreCase);
            bool hasPrefixedArtwork = !isAlreadyPrefixed &&
                ResourceLoader.Exists(folder + "chalk_" + fileId + ".png");
            string itemId = isAlreadyPrefixed
                ? fileId
                : "chalk_" + fileId + (hasPrefixedArtwork ? "_alt" : "");
            string texturePath = folder + fileName;
            Texture2D texture = ResourceLoader.Load<Texture2D>(texturePath);
            if (texture == null)
            {
                GD.PrintErr($"OverlayRegistry: missing wall-chalk texture: {texturePath}");
                continue;
            }

            string rawName = itemId.Substring("chalk_".Length);
            bool isAlternateArtwork = rawName.EndsWith("_alt", StringComparison.OrdinalIgnoreCase);
            if (isAlternateArtwork)
                rawName = rawName.Substring(0, rawName.Length - 4);
            string displaySuffix = string.Join(" ", rawName.Split('_')
                .Where(part => !string.IsNullOrWhiteSpace(part))
                .Select(part => char.ToUpperInvariant(part[0]) + part.Substring(1)));
            string displayName = string.IsNullOrWhiteSpace(displaySuffix)
                ? "Wall Chalk"
                : "Chalk " + displaySuffix + (isAlternateArtwork ? " (Alt)" : "");

            Register(new OverlayResource
            {
                OverlayId = "wallchalk:" + itemId,
                DisplayName = displayName,
                OverlayTexture = texture,
                ItemId = itemId,
                DropCount = 1
            });
        }
    }

    public bool TryGetWallChalkOverlayForItem(
        string itemId,
        out OverlayResource overlay)
    {
        overlay = null;
        if (string.IsNullOrWhiteSpace(itemId))
            return false;

        return _overlays.TryGetValue("wallchalk:" + itemId, out overlay);
    }

    private void Register(OverlayResource overlay)
    {
        _overlays[overlay.OverlayId] = overlay;

        GD.Print($"  Registered overlay: {overlay.OverlayId}");
    }

    public OverlayResource GetOverlay(string overlayId)
    {
        if (_overlays.TryGetValue(overlayId, out OverlayResource overlay))
            return overlay;

        GD.PrintErr(
            $"OverlayRegistry: Overlay not found: {overlayId}");

        return null;
    }

    public bool OverlayExists(string overlayId)
    {
        return _overlays.ContainsKey(overlayId);
    }

    public IEnumerable<OverlayResource> GetAllOverlays()
    {
        return _overlays.Values;
    }

    public OverlayResource GetOverlayFromBlockState(BlockState block)
    {
        if (block.Features == null)
            return null;

        // Wall chalk is the intentional visible marking and should render
        // above earlier ore/root overlay metadata on the same block.
        foreach (string feature in block.Features)
        {
            if (feature != null &&
                feature.StartsWith("wallchalk:", StringComparison.OrdinalIgnoreCase) &&
                _overlays.TryGetValue(feature, out OverlayResource wallChalk))
                return wallChalk;
        }

        foreach (var feature in block.Features)
        {
            // Features can describe visual states (such as bamboo:leaves),
            // not just overlays. Only registered overlays should be looked up.
            if (_overlays.TryGetValue(feature, out OverlayResource overlay))
                return overlay;
        }

        return null;
    }
}