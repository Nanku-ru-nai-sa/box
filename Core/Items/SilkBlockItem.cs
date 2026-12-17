using Godot;
using System;
using System.Text;
using System.Text.Json;

public static class SilkBlockItem
{
    private const string Prefix = "silk_block:";

    private sealed class Snapshot
    {
        public string BlockId { get; set; } = "";
        // Silk preserves block identity/shape, not orientation, chisel mask,
        // features, or liquid simulation state.
    }

    public static string CreateItemId(BlockState state)
    {
        if (string.IsNullOrWhiteSpace(state.BlockId) || state.IsAir())
            return "";

        var snapshot = new Snapshot
        {
            BlockId = state.BlockId,
        };

        string json = JsonSerializer.Serialize(snapshot);
        return Prefix + Convert.ToBase64String(Encoding.UTF8.GetBytes(json));
    }

    public static bool TryDecode(string itemId, out BlockState state)
    {
        state = BlockState.Air;
        if (string.IsNullOrEmpty(itemId) ||
            !itemId.StartsWith(Prefix, StringComparison.Ordinal))
            return false;

        try
        {
            string encoded = itemId.Substring(Prefix.Length);
            string json = Encoding.UTF8.GetString(Convert.FromBase64String(encoded));
            Snapshot snapshot = JsonSerializer.Deserialize<Snapshot>(json);
            if (snapshot == null || string.IsNullOrWhiteSpace(snapshot.BlockId) ||
                snapshot.BlockId == "air")
                return false;

            state = new BlockState
            {
                BlockId = snapshot.BlockId,
                BitMask = 0xFF,
                Rotation = 0,
                Features = Array.Empty<string>(),
                LiquidLevel = 0,
                LiquidFalling = false,
                LiquidSource = false
            };
            return !state.IsAir();
        }
        catch (Exception e)
        {
            GD.PrintErr($"SilkBlockItem: could not decode saved block state: {e.Message}");
            state = BlockState.Air;
            return false;
        }
    }
}
