using Godot;
using System;

public static class CampfireUtils
{
    public const string LogCountPrefix = "kindling:count=";
    public const string LitFeature = "kindling:lit";
    private const string LegacyLogCountPrefix = "oakpile:count=";
    private const string LegacyLitFeature = "oakpile:lit";

    public static bool IsKindlingBlockId(string blockId)
    {
        return blockId == "oak_log_pile" ||
               blockId == "pine_log_pile" ||
               blockId == "birch_log_pile";
    }

    public static bool IsKindling(BlockState state)
        => IsKindlingBlockId(state.BlockId);

    public static bool IsLit(BlockState state)
    {
        return IsKindling(state) &&
               (state.HasFeature(LitFeature) || state.HasFeature(LegacyLitFeature));
    }

    public static int GetLogCount(BlockState state)
    {
        if (TryGetCount(state, LogCountPrefix, out int count) ||
            TryGetCount(state, LegacyLogCountPrefix, out count))
            return Mathf.Clamp(count, 0, 8);

        // Older piles without an explicit count were full.
        return 8;
    }

    private static bool TryGetCount(BlockState state, string prefix, out int count)
    {
        if (state.Features != null)
        {
            foreach (string feature in state.Features)
            {
                if (feature != null &&
                    feature.StartsWith(prefix, StringComparison.Ordinal) &&
                    int.TryParse(feature.Substring(prefix.Length), out count))
                    return true;
            }
        }

        count = 0;
        return false;
    }

    public static void SetLogCount(ref BlockState state, int count)
    {
        state.RemoveFeature(LogCountPrefix + "0");
        state.RemoveFeature(LegacyLogCountPrefix + "0");

        if (state.Features != null)
        {
            var keep = new System.Collections.Generic.List<string>();
            foreach (string feature in state.Features)
            {
                if (feature == null ||
                    (!feature.StartsWith(LogCountPrefix, StringComparison.Ordinal) &&
                     !feature.StartsWith(LegacyLogCountPrefix, StringComparison.Ordinal)))
                    keep.Add(feature);
            }
            state.Features = keep.ToArray();
        }

        state.AddFeature(LogCountPrefix + Mathf.Clamp(count, 0, 8));
    }

    public static void SetLit(ref BlockState state, bool lit)
    {
        state.RemoveFeature(LitFeature);
        state.RemoveFeature(LegacyLitFeature);
        if (lit)
            state.AddFeature(LitFeature);
    }

    public static string GetSpecies(string blockId)
    {
        if (blockId == "pine_log_pile") return "pine";
        if (blockId == "birch_log_pile") return "birch";
        return "oak";
    }

    public static string GetTinyLogItemId(string blockId)
        => GetSpecies(blockId) + "_tiny_log";

    public static bool IsLogItemForKindling(string itemId, string blockId)
    {
        if (string.IsNullOrEmpty(itemId))
            return false;

        string species = GetSpecies(blockId);
        if (species == "oak" &&
            (itemId == "log" ||
             itemId == "small_log" ||
             itemId == "tiny_log" ||
             itemId == "twig"))
            return true;

        return itemId == species + "_log" ||
               itemId == species + "_small_log" ||
               itemId == species + "_tiny_log" ||
               itemId == species + "_twig";
    }

    public static int GetHealingPerTick(string itemId)
    {
        if (string.IsNullOrEmpty(itemId))
            return 0;

        if (itemId is "oak_log" or "pine_log" or "birch_log" or "log")
            return 4;
        if (itemId is "oak_small_log" or "pine_small_log" or "birch_small_log" or "small_log")
            return 3;
        if (itemId is "oak_tiny_log" or "pine_tiny_log" or "birch_tiny_log" or "tiny_log")
            return 2;
        if (itemId is "oak_twig" or "pine_twig" or "birch_twig" or "twig")
            return 1;

        return 0;
    }

    public static int GetTopPixels(int count)
    {
        count = Mathf.Clamp(count, 0, 8);
        return count <= 0 ? 0 : ((count + 1) / 2) * 4;
    }
}