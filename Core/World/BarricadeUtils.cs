using Godot;
using System;
using System.Collections.Generic;

public static class BarricadeUtils
{
    public const int MaxPlanks = 5;
    private const string PlankFeaturePrefix = "barricade:planks:";

    public static bool IsBarricade(BlockState state) =>
        state.BlockId == "barricade";

    public static bool IsUpperHalf(BlockState state) =>
        state.HasFeature("barricade:upper");

    public static int GetPlankCount(BlockState state)
    {
        if (!IsBarricade(state) || state.Features == null)
            return MaxPlanks;

        foreach (string feature in state.Features)
        {
            if (feature != null &&
                feature.StartsWith(PlankFeaturePrefix, StringComparison.Ordinal) &&
                int.TryParse(feature.Substring(PlankFeaturePrefix.Length), out int count))
            {
                return Mathf.Clamp(count, 0, MaxPlanks);
            }
        }

        return MaxPlanks;
    }

    public static int GetTextureVariant(BlockState state) =>
        MaxPlanks - GetPlankCount(state);

    public static string GetFacing(BlockState state)
    {
        foreach (string facing in new[] { "north", "east", "south", "west" })
        {
            if (state.HasFeature($"barricade:facing:{facing}"))
                return facing;
        }

        return (state.Rotation & 1) == 0 ? "north" : "east";
    }

    public static BlockState SetPlankCount(BlockState state, int plankCount)
    {
        if (!IsBarricade(state))
            return state;

        plankCount = Mathf.Clamp(plankCount, 0, MaxPlanks);
        var features = new List<string>();
        if (state.Features != null)
        {
            foreach (string feature in state.Features)
            {
                if (feature == null ||
                    !feature.StartsWith(PlankFeaturePrefix, StringComparison.Ordinal))
                    features.Add(feature);
            }
        }

        features.Add(PlankFeaturePrefix + plankCount);
        state.Features = features.ToArray();
        return state;
    }

    public static BlockState CreatePartState(
        byte rotation,
        string facing,
        int plankCount,
        bool upper)
    {
        var features = new List<string>
        {
            $"barricade:facing:{facing}",
            PlankFeaturePrefix + Mathf.Clamp(plankCount, 0, MaxPlanks)
        };
        if (upper)
            features.Add("barricade:upper");

        return new BlockState
        {
            BlockId = "barricade",
            BitMask = 0xFF,
            Rotation = rotation,
            Features = features.ToArray()
        };
    }

    public static Vector3I GetBottomPosition(Vector3I position, BlockState state) =>
        IsUpperHalf(state) ? position + Vector3I.Down : position;
}
