using Godot;
using System;
using System.Collections.Generic;
using System.Globalization;

// RecipeManager — autoload singleton (add to Project > Autoloads as "RecipeManager")
// Handles recipe definitions, grid matching, and learned recipe persistence.
// Recipes are loaded from individual JSON files in res://Recipes/ — one file per recipe.

public partial class RecipeManager : Node
{
    public static RecipeManager Instance { get; private set; }

    // ── Recipe definition ─────────────────────────────────────────────────────

    public class Recipe
    {
        public string   Id          { get; set; } // unique id e.g. "planks_from_log"
        public string   ResultId    { get; set; } // output item id
        public int      ResultCount { get; set; } = 1;
        public bool     Shaped      { get; set; } = true;

        // For shaped recipes: Pattern[row, col] = item id, or "" for empty.
        public string[,] Pattern    { get; set; }

        // For shapeless recipes: just a list of ingredients
        public List<string> Ingredients { get; set; } = new();
    }

    public class CampfireCookingRecipe
    {
        public string InputId { get; set; } = "";
        public string ResultId { get; set; } = "";
        public float CookTimeSeconds { get; set; } = 8f;
    }

    private List<Recipe>      _allRecipes     = new();
    private HashSet<string>   _learnedIds     = new(); // recipe ids the player has crafted
    private const string      SavePath        = "user://saves/world1/learned_recipes.json";
    private const string      RecipeFolder    = "res://Core/Recipes";
    private const string CampfireCookingFolder = "res://Core/Recipes/Cooking";
    private readonly Dictionary<string, CampfireCookingRecipe> _campfireCookingRecipes = new();

    public event Action OnLearnedChanged;

    public override void _Ready()
    {
        Instance = this;
        RegisterAllRecipes();
        RegisterCampfireCookingRecipes();
        LoadLearned();
        LearnBasicFlintToolRecipes();
        // Wait until all autoloads have completed _Ready(); BlockRegistry
        // creates each material's slab/step BlockResource in that phase.
        CallDeferred(nameof(RegisterMaterialShapeRecipes));
    }

    private void RegisterMaterialShapeRecipes()
    {
        BlockRegistry registry = BlockRegistry.Instance;
        if (registry == null)
        {
            GD.PrintErr("RecipeManager: BlockRegistry unavailable; material slab/step recipes could not be registered.");
            return;
        }

        int added = 0;
        var sourceBlocks = new List<BlockResource>(registry.GetAllBlocks());
        foreach (BlockResource source in sourceBlocks)
        {
            if (source == null || !source.IsSolid || source.IsLiquid ||
                source.IsCustomShape || source.IsCross || source.IsFire ||
                source.IsFence || source.IsFlatGround || source.IsThinItem)
                continue;

            string baseId = source.BlockId ?? "";
            if (string.IsNullOrWhiteSpace(baseId) ||
                baseId is "air" or "item_display" or "grass_slab" or "slab" or "stairs" or "steps" ||
                baseId.StartsWith("farmland_", StringComparison.Ordinal) ||
                baseId.StartsWith("crop_", StringComparison.Ordinal) ||
                baseId.EndsWith("_slab", StringComparison.Ordinal) ||
                baseId.EndsWith("_steps", StringComparison.Ordinal))
                continue;

            string slabId = baseId + "_slab";
            string stepsId = baseId + "_steps";
            if (!registry.BlockExists(slabId) || !registry.BlockExists(stepsId))
                continue;

            var slabRecipe = new Recipe
            {
                Id = slabId,
                ResultId = slabId,
                ResultCount = 6,
                Shaped = true,
                Pattern = new string[,] { { baseId, baseId, baseId } }
            };
            var stepsRecipe = new Recipe
            {
                Id = stepsId,
                ResultId = stepsId,
                ResultCount = 4,
                Shaped = true,
                Pattern = new string[,]
                {
                    { baseId, "", "" },
                    { baseId, baseId, "" },
                    { baseId, baseId, baseId }
                }
            };

            if (!_allRecipes.Exists(recipe => recipe.Id == slabRecipe.Id))
            {
                _allRecipes.Add(slabRecipe);
                added++;
            }
            if (!_allRecipes.Exists(recipe => recipe.Id == stepsRecipe.Id))
            {
                _allRecipes.Add(stepsRecipe);
                added++;
            }
        }

        bool learnedChanged = false;
        foreach (Recipe recipe in _allRecipes)
        {
            if (recipe.Id.EndsWith("_slab", StringComparison.Ordinal) ||
                recipe.Id.EndsWith("_steps", StringComparison.Ordinal))
                learnedChanged |= _learnedIds.Add(recipe.Id);
        }

        if (learnedChanged)
        {
            SaveLearned();
            OnLearnedChanged?.Invoke();
        }

        GD.Print($"RecipeManager: registered {added} material-specific slab/step recipes.");
    }

    private void RegisterCampfireCookingRecipes()
    {
        _campfireCookingRecipes.Clear();
        using var dir = DirAccess.Open(CampfireCookingFolder);
        if (dir == null)
        {
            GD.PrintErr($"RecipeManager: campfire cooking folder not found — {CampfireCookingFolder}");
            return;
        }

        dir.ListDirBegin();
        string fileName = dir.GetNext();
        while (fileName != "")
        {
            if (!dir.CurrentIsDir() && fileName.EndsWith(".json"))
            {
                string path = $"{CampfireCookingFolder}/{fileName}";
                try
                {
                    using var file = FileAccess.Open(path, FileAccess.ModeFlags.Read);
                    if (file != null)
                    {
                        var data = Json.ParseString(file.GetAsText()).AsGodotDictionary();
                        string inputId = data.ContainsKey("input") ? (string)data["input"] : "";
                        string resultId = data.ContainsKey("result") ? (string)data["result"] : "";
                        string timeText = data.ContainsKey("cook_time_seconds")
                            ? data["cook_time_seconds"].ToString()
                            : "";
                        if (!string.IsNullOrEmpty(inputId) && !string.IsNullOrEmpty(resultId) &&
                            float.TryParse(timeText, NumberStyles.Float, CultureInfo.InvariantCulture, out float cookTime) &&
                            cookTime > 0f)
                        {
                            _campfireCookingRecipes[inputId] = new CampfireCookingRecipe
                            {
                                InputId = inputId,
                                ResultId = resultId,
                                CookTimeSeconds = cookTime
                            };
                        }
                        else
                        {
                            GD.PrintErr($"RecipeManager: invalid campfire cooking recipe: {path}");
                        }
                    }
                }
                catch (Exception e)
                {
                    GD.PrintErr($"RecipeManager: failed to load campfire cooking recipe {path}: {e.Message}");
                }
            }
            fileName = dir.GetNext();
        }
        dir.ListDirEnd();
        GD.Print($"RecipeManager: loaded {_campfireCookingRecipes.Count} campfire cooking recipes");
    }

    public bool TryGetCampfireCookingRecipe(string inputId, out string resultId, out float cookTimeSeconds)
    {
        if (_campfireCookingRecipes.TryGetValue(inputId ?? "", out CampfireCookingRecipe recipe))
        {
            resultId = recipe.ResultId;
            cookTimeSeconds = recipe.CookTimeSeconds;
            return true;
        }

        resultId = "";
        cookTimeSeconds = 0f;
        return false;
    }

    // Basic flint tools are starter recipes, so show them in the Crafter's
    // learned-recipe view immediately instead of requiring a first craft
    // through the grid before they appear there.
    private void LearnBasicFlintToolRecipes()
    {
        string[] starterRecipes =
        {
            "flint_pickaxe",
            "flint_axe",
            "flint_shovel",
            "flint_sword",
            "flint_scythe",
            "flint_hammer",
            "gravel_to_flint",
            "sharp_stick",
            "sharp_stick_birch",
            "sharp_stick_pine",
            "sharp_bamboo",
            "bone_club",
            "oak_ladder",
            "birch_ladder",
            "pine_ladder",
            "oak_fence",
            "birch_fence",
            "pine_fence",
            "planks_steps",
            "planks_slab"
        };

        bool changed = false;

        foreach (string recipeId in starterRecipes)
        {
            bool recipeExists = _allRecipes.Exists(recipe => recipe.Id == recipeId);
            if (recipeExists)
                changed |= _learnedIds.Add(recipeId);
            else
                GD.PrintErr($"RecipeManager: starter flint recipe not found: {recipeId}");
        }

        if (changed)
            SaveLearned();
    }

    // ── Recipe registry — loads every .json file in RecipeFolder ────────────────

    private void RegisterAllRecipes()
    {
        _allRecipes.Clear();

        using var dir = DirAccess.Open(RecipeFolder);
        if (dir == null)
        {
            GD.PrintErr($"RecipeManager: folder not found — {RecipeFolder}. Create it and add recipe .json files.");
            return;
        }

        dir.ListDirBegin();
        string fileName = dir.GetNext();
        while (fileName != "")
        {
            if (!dir.CurrentIsDir() && fileName.EndsWith(".json"))
                LoadRecipeFile($"{RecipeFolder}/{fileName}");
            fileName = dir.GetNext();
        }
        dir.ListDirEnd();

        GD.Print($"RecipeManager: loaded {_allRecipes.Count} recipes from {RecipeFolder}");
    }

    private void LoadRecipeFile(string path)
    {
        if (!FileAccess.FileExists(path)) return;
        using var file = FileAccess.Open(path, FileAccess.ModeFlags.Read);
        string text = file.GetAsText();

        Godot.Collections.Dictionary data;
        try
        {
            data = Json.ParseString(text).AsGodotDictionary();
        }
        catch (Exception e)
        {
            GD.PrintErr($"RecipeManager: bad JSON in {path} — {e.Message}");
            return;
        }

        try
        {
            var recipe = ParseRecipe(data, path);
            if (recipe != null) _allRecipes.Add(recipe);
        }
        catch (Exception e)
        {
            GD.PrintErr($"RecipeManager: failed to parse {path} — {e.Message}");
        }
    }

    private Recipe ParseRecipe(Godot.Collections.Dictionary data, string path)
    {
        if (!data.ContainsKey("id") || !data.ContainsKey("result"))
        {
            GD.PrintErr($"RecipeManager: '{path}' is missing 'id' or 'result'.");
            return null;
        }

        var recipe = new Recipe
        {
            Id          = (string)data["id"],
            ResultId    = (string)data["result"],
            ResultCount = data.ContainsKey("count")  ? (int)data["count"]  : 1,
            Shaped      = data.ContainsKey("shaped") ? (bool)data["shaped"] : true
        };

        if (recipe.Shaped)
        {
            if (!data.ContainsKey("pattern"))
            {
                GD.PrintErr($"RecipeManager: shaped recipe '{recipe.Id}' is missing 'pattern' ({path}).");
                return null;
            }

            var patternArr = data["pattern"].AsGodotArray();
            int rows = patternArr.Count;
            int cols = ((string)patternArr[0]).Length;

            // "key" maps single characters used in the pattern to item ids.
            // Space (or "_") always means empty, no key entry needed for it.
            var keyMap = new Dictionary<char, string>();
            if (data.ContainsKey("key"))
            {
                var keyDict = data["key"].AsGodotDictionary();
                foreach (var k in keyDict.Keys)
                    keyMap[((string)k)[0]] = (string)keyDict[k];
            }

            var pattern = new string[rows, cols];
            for (int r = 0; r < rows; r++)
            {
                string rowStr = (string)patternArr[r];
                for (int c = 0; c < cols; c++)
                {
                    char ch = c < rowStr.Length ? rowStr[c] : ' ';
                    if (ch == ' ' || ch == '_')
                        pattern[r, c] = " ";
                    else if (keyMap.TryGetValue(ch, out string itemId))
                        pattern[r, c] = itemId;
                    else
                    {
                        GD.PrintErr($"RecipeManager: recipe '{recipe.Id}' uses key '{ch}' with no entry in \"key\" ({path}).");
                        pattern[r, c] = " ";
                    }
                }
            }
            recipe.Pattern = pattern;
        }
        else
        {
            if (!data.ContainsKey("ingredients"))
            {
                GD.PrintErr($"RecipeManager: shapeless recipe '{recipe.Id}' is missing 'ingredients' ({path}).");
                return null;
            }
            recipe.Ingredients = new List<string>();
            foreach (var i in data["ingredients"].AsGodotArray())
                recipe.Ingredients.Add((string)i);
        }

        return recipe;
    }

    // ── Matching ──────────────────────────────────────────────────────────────

    // Wood-family recipe ingredients intentionally accept every matching
    // species ID, so adding a new tree does not require duplicating generic
    // recipes such as the Crafter recipe.
    private static bool IngredientMatches(string ingredient, string itemId)
    {
        ingredient = (ingredient ?? "").Trim().ToLowerInvariant();
        itemId = (itemId ?? "").Trim().ToLowerInvariant();

        if (ingredient.Length == 0)
            return itemId.Length == 0;

        if (ingredient == "wood_log")
            return itemId == "log" || itemId.EndsWith("_log", StringComparison.Ordinal);

        if (ingredient == "wood_planks")
            return itemId == "planks" || itemId.EndsWith("_planks", StringComparison.Ordinal);

        if (ingredient == "any_bamboo")
            return itemId is "bamboo" or "small_bamboo" or "big_bamboo";

        if (ingredient == "wood_stick")
            return itemId is "stick" or "oak_stick" or "birch_stick" or "pine_stick";

        return string.Equals(ingredient, itemId, StringComparison.Ordinal);
    }

    public static bool MatchesIngredient(string ingredient, string itemId) => IngredientMatches(ingredient, itemId);

    public static string GetIngredientDisplayName(string ingredient)
    {
        return ingredient switch
        {
            "wood_log" => "Any Wood Log",
            "wood_planks" => "Any Wood Planks",
            "any_bamboo" => "Any Bamboo",
            "wood_stick" => "Any Wooden Stick",
            _ => ingredient.Replace('_', ' ')
        };
    }

    public Recipe FindMatch(string[,] grid, int gridSize)
    {
        if (grid == null || gridSize <= 0 ||
            grid.GetLength(0) < gridSize || grid.GetLength(1) < gridSize)
            return null;

        foreach (var recipe in _allRecipes)
        {
            if (recipe == null)
                continue;

            if (recipe.Shaped)
            {
                if (recipe.Pattern != null && MatchShaped(recipe, grid, gridSize))
                    return recipe;
            }
            else if (recipe.Ingredients != null && MatchShapeless(recipe, grid, gridSize))
            {
                return recipe;
            }
        }
        return null;
    }

    private bool MatchShaped(Recipe recipe, string[,] grid, int gridSize)
    {
        if (recipe?.Pattern == null)
            return false;

        int patRows = recipe.Pattern.GetLength(0);
        int patCols = recipe.Pattern.GetLength(1);
        if (patRows <= 0 || patCols <= 0)
            return false;

        if (patRows > gridSize || patCols > gridSize) return false;

        for (int rowOff = 0; rowOff <= gridSize - patRows; rowOff++)
        {
            for (int colOff = 0; colOff <= gridSize - patCols; colOff++)
            {
                // Shaped recipes can be mirrored left-to-right, so diagonal
                // and directional recipes work in either orientation.
                if (ShapedMatchAt(recipe, grid, gridSize, rowOff, colOff, false) ||
                    ShapedMatchAt(recipe, grid, gridSize, rowOff, colOff, true))
                    return true;
            }
        }
        return false;
    }

    private bool ShapedMatchAt(Recipe recipe, string[,] grid, int gridSize, int rowOff, int colOff, bool mirrored)
    {
        int patRows = recipe.Pattern.GetLength(0);
        int patCols = recipe.Pattern.GetLength(1);

        for (int r = 0; r < gridSize; r++)
        {
            for (int c = 0; c < gridSize; c++)
            {
                string gridItem = grid[r, c] ?? "";
                string patItem  = "";

                int pr = r - rowOff;
                int pc = mirrored ? patCols - 1 - (c - colOff) : c - colOff;
                if (pr >= 0 && pr < patRows && pc >= 0 && pc < patCols)
                    patItem = recipe.Pattern[pr, pc] ?? " ";
                if (patItem == " ") patItem = "";

                if (!IngredientMatches(patItem, gridItem)) return false;
            }
        }
        return true;
    }

    private bool MatchShapeless(Recipe recipe, string[,] grid, int gridSize)
    {
        var gridItems = new List<string>();
        for (int r = 0; r < gridSize; r++)
            for (int c = 0; c < gridSize; c++)
                if (!string.IsNullOrEmpty(grid[r, c]))
                    gridItems.Add(grid[r, c]);

        if (gridItems.Count != recipe.Ingredients.Count) return false;

        var remaining = new List<string>(recipe.Ingredients);
        foreach (var item in gridItems)
        {
            int matchIndex = remaining.FindIndex(ingredient => IngredientMatches(ingredient, item));
            if (matchIndex < 0) return false;
            remaining.RemoveAt(matchIndex);
        }
        return remaining.Count == 0;
    }

    // ── Learned recipes ───────────────────────────────────────────────────────

    public bool IsLearned(string recipeId) => _learnedIds.Contains(recipeId);

    public void LearnRecipe(string recipeId)
    {
        if (_learnedIds.Add(recipeId))
        {
            SaveLearned();
            OnLearnedChanged?.Invoke();
            GD.Print($"Learned recipe: {recipeId}");
        }
    }

    public IEnumerable<Recipe> GetLearnedRecipes()
    {
        foreach (var r in _allRecipes)
            if (_learnedIds.Contains(r.Id))
                yield return r;
    }

    public List<Recipe> GetAllRecipes() => _allRecipes;

    private void SaveLearned()
    {
        var dir = DirAccess.Open("user://");
        if (!dir.DirExists("saves/world1"))
            dir.MakeDirRecursive("saves/world1");

        var arr = new Godot.Collections.Array();
        foreach (var id in _learnedIds) arr.Add(id);

        using var file = FileAccess.Open(SavePath, FileAccess.ModeFlags.Write);
        file.StoreString(Json.Stringify(arr));
    }

    private void LoadLearned()
    {
        if (!FileAccess.FileExists(SavePath))
            return;

        try
        {
            using var file = FileAccess.Open(SavePath, FileAccess.ModeFlags.Read);
            if (file == null)
                return;

            Variant parsed = Json.ParseString(file.GetAsText());
            if (parsed.VariantType != Variant.Type.Array)
            {
                GD.PrintErr("RecipeManager: learned recipe save is invalid; starting with an empty learned list.");
                return;
            }

            foreach (Variant id in parsed.AsGodotArray())
            {
                string recipeId = id.AsString();
                if (!string.IsNullOrWhiteSpace(recipeId))
                    _learnedIds.Add(recipeId);
            }
        }
        catch (Exception e)
        {
            GD.PrintErr($"RecipeManager: could not load learned recipes: {e.Message}");
        }
    }

    public List<string> GetIngredientDisplay(Recipe recipe)
    {
        var result = new List<string>();
        if (recipe.Shaped)
        {
            var seen = new Dictionary<string, int>();
            for (int r = 0; r < recipe.Pattern.GetLength(0); r++)
                for (int c = 0; c < recipe.Pattern.GetLength(1); c++)
                {
                    string item = recipe.Pattern[r, c];
                    if (!string.IsNullOrEmpty(item) && item != " ")
                        seen[item] = seen.TryGetValue(item, out int n) ? n + 1 : 1;
                }
            foreach (var kvp in seen)
                result.Add(kvp.Value > 1 ? $"{GetIngredientDisplayName(kvp.Key)} x{kvp.Value}" : GetIngredientDisplayName(kvp.Key));
        }
        else
        {
            var seen = new Dictionary<string, int>();
            foreach (var item in recipe.Ingredients)
                seen[item] = seen.TryGetValue(item, out int n) ? n + 1 : 1;
            foreach (var kvp in seen)
                result.Add(kvp.Value > 1 ? $"{GetIngredientDisplayName(kvp.Key)} x{kvp.Value}" : GetIngredientDisplayName(kvp.Key));
        }
        return result;
    }
}