using Godot;
using System;
using System.Collections.Generic;
using System.Text.Json;

// Central place the CreativeMenu (and anything else that wants "every item
// in the game") pulls its list from. There is no hand-maintained item
// registry — every .png dropped into Assets/Textures/Items/ is treated as
// an item and shows up automatically. This means testing a brand-new item
// is just "add the texture" with nothing else to wire up.
//
// Categories are optional and separate from the item list itself: an item
// with no category tag still shows up (under "All" and "Misc"), it's just
// not sorted into a named tab yet. This lets you build/test items today and
// go back and categorize them later without anything ever being hidden.
public static class ItemCatalog
{
    private const string ItemsFolder    = "res://Assets/Textures/Items/";
    private const string CategoriesFile = "res://Core/Items/categories.json";

    public const string AllCategory     = "All";
    public const string DefaultCategory = "Misc";

    private static List<string> _allItemIds;
    private static Dictionary<string, string> _categories;

    // These images are the artwork used by the placeable vending-machine
    // blocks registered in BlockRegistry. They are not additional items:
    // e.g. speed_cola is the machine artwork alias, while
    // speed_cola_machine is the actual placeable block item and
    // perk_speed_cola is the separate perk bottle.
    private static readonly HashSet<string> VendingMachineArtworkIds =
        new(StringComparer.OrdinalIgnoreCase)
        {
            "juggernog",
            "quick_revive",
            "speed_cola",
            "double_tap",
            "staminup",
            "phd_flopper",
            "deadshot_daiquiri",
            "mule_kick",
            "electric_cherry",
            "tombstone",
            "vulture_aid",
            "widows_wine",
            "der_wunderfizz",
            "pap"
        };

    // Every item id currently known (filename minus ".png"), including
// items inside subfolders such as Items/ore/.
public static List<string> GetAllItemIds()
{
    if (_allItemIds != null) return _allItemIds;

    _allItemIds = new List<string>();

    ScanItemFolder(ItemsFolder);


    // Core farming items remain available in Creative even before their PNGs exist.
    foreach (string id in new[] { "scythe", "wheat_seed", "corn_seed", "tomato_seed", "wheat", "corn", "tomato", "pilot_helmet", "copper" })
        if (!_allItemIds.Exists(existing => string.Equals(existing, id, StringComparison.OrdinalIgnoreCase)))
            _allItemIds.Add(id);

    _allItemIds.Sort(StringComparer.OrdinalIgnoreCase);

    return _allItemIds;
}

// Stack-count artwork is stored beside the base item art as
// <itemId>2.png, <itemId>3.png, etc. These are visual variants,
// not separate items in Creative.
private static bool IsNumberedTextureVariant(string folderPath, string id)
{
    int baseLength = id.Length;
    if (baseLength > 0 && id[baseLength - 1] == '+')
        baseLength--;

    while (baseLength > 0 && char.IsDigit(id[baseLength - 1]))
        baseLength--;

    if (baseLength == id.Length || baseLength == 0)
        return false;

    string baseId = id.Substring(0, baseLength);
    return ResourceLoader.Exists($"{folderPath}{baseId}.png");
}

// Recursively scans Items/ and all of its subfolders.
private static void ScanItemFolder(string folderPath)
{
    using var dir = DirAccess.Open(folderPath);

    if (dir == null)
    {
        GD.PrintErr($"ItemCatalog: couldn't open {folderPath}");
        return;
    }

    dir.ListDirBegin();

    string fileName = dir.GetNext();

    while (fileName != "")
    {
        string fullPath =
            folderPath +
            fileName;

        if (dir.CurrentIsDir())
        {
            // Skip hidden/system folders.
            if (!fileName.StartsWith("."))
            {
                ScanItemFolder(
                    fullPath + "/"
                );
            }
        }
        else if (
            fileName.EndsWith(
                ".png",
                StringComparison.OrdinalIgnoreCase
            )
        )
        {
            string id =
                fileName.Substring(
                    0,
                    fileName.Length - 4
                );

            // Files in the wall-chalk folder each get a unique Creative inventory
            // ID. Prefix plain names so chalk_axe does not collide with a real axe;
            // filenames already starting with chalk_ keep their original ID.
            if (folderPath.EndsWith("/tool/chalk/", StringComparison.OrdinalIgnoreCase) &&
                !id.StartsWith("chalk_", StringComparison.OrdinalIgnoreCase))
            {
                // Keep both shovel designs: shovel.png and chalk_shovel.png
                // otherwise resolve to the same inventory ID.
                bool hasPrefixedArtwork = DirAccess.DirExistsAbsolute(folderPath) &&
                    ResourceLoader.Exists(folderPath + "chalk_" + id + ".png");
                id = "chalk_" + id + (hasPrefixedArtwork ? "_alt" : "");
            }

            // Tool part sprites are composition layers, not inventory items.
            // The actual crafting materials (flint, copper, copper_rod, wood sticks)
            // have their own item textures elsewhere in Items/.
            bool isToolPartTexture =
                id.StartsWith("head_", StringComparison.OrdinalIgnoreCase) ||
                id.StartsWith("handle_", StringComparison.OrdinalIgnoreCase) ||
                id.StartsWith("guard_", StringComparison.OrdinalIgnoreCase);

            // Vending machine sprites are also the placeable blocks' artwork.
            // Only treat those names as aliases inside Items/vending; preserve
            // perk_* bottle items and unrelated icons in that same folder.
            bool isVendingMachineArtwork =
                folderPath.EndsWith("/vending/", StringComparison.OrdinalIgnoreCase) &&
                VendingMachineArtworkIds.Contains(id);

            // Numeric artwork variants belong to the matching base item.
            bool isStackTextureVariant = IsNumberedTextureVariant(folderPath, id);

            // The old chalk/hoe.png texture is retained only as a UI fallback;
            // do not expose a duplicate "hoe" item in Creative.
            if (!isToolPartTexture &&
                !isVendingMachineArtwork &&
                !isStackTextureVariant &&
                !string.Equals(id, "hoe", StringComparison.OrdinalIgnoreCase) &&
                !string.Equals(id, "small_bamboo", StringComparison.OrdinalIgnoreCase) &&
                !string.Equals(id, "Copper_ore", StringComparison.OrdinalIgnoreCase))
                _allItemIds.Add(id);
        }

        fileName = dir.GetNext();
    }

    dir.ListDirEnd();
}
    // Optional res://Core/Items/categories.json — a flat
    // { "itemId": "CategoryName", ... } map. If the file is missing
    // entirely this just returns an empty map and every item falls back
    // to DefaultCategory — nothing errors out.
    public static Dictionary<string, string> GetCategories()
    {
        if (_categories != null) return _categories;
        _categories = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);

        if (!FileAccess.FileExists(CategoriesFile)) return _categories;

        using var f = FileAccess.Open(CategoriesFile, FileAccess.ModeFlags.Read);
        string text = f.GetAsText();
        try
        {
            var parsed = JsonSerializer.Deserialize<Dictionary<string, string>>(text);
            if (parsed != null)
                _categories = new Dictionary<string, string>(parsed, StringComparer.OrdinalIgnoreCase);
        }
        catch (Exception e)
        {
            GD.PrintErr($"ItemCatalog: failed to parse {CategoriesFile}: {e.Message}");
        }
        return _categories;
    }

    public static string GetCategory(string itemId)
    {
        var cats = GetCategories();
        return cats.TryGetValue(itemId, out var cat) ? cat : DefaultCategory;
    }

    // Distinct category names currently in use, sorted, for building tabs.
    // "Misc" is included automatically whenever at least one known item
    // has no tag, even if categories.json exists and covers everything else.
    public static List<string> GetAllCategoryNames()
    {
        var cats = GetCategories();
        var set  = new SortedSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var v in cats.Values) set.Add(v);

        foreach (var id in GetAllItemIds())
        {
            if (!cats.ContainsKey(id)) { set.Add(DefaultCategory); break; }
        }
        return new List<string>(set);
    }

    // Clears the cached item/category lists so the next GetAllItemIds() /
    // GetCategories() call re-scans disk. Not called automatically anywhere
    // yet — handy to hook up to a debug key later if you want to add items
    // or edit categories.json without restarting the game.
    public static void Refresh()
    {
        _allItemIds  = null;
        _categories  = null;
    }
}