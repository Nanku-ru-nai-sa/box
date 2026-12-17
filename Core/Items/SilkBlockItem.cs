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
        public byte BitMask { get; set; } = 0xFF;
        public byte Rotation { get; set; }
        public string[] Features { get; set; } = Array.Empty<string>();
        public byte LiquidLevel { get; set; }
        public bool LiquidFalling { get; set; }
        public bool LiquidSource { get; set; }
    }

    public static string CreateItemId(BlockState state)
    {
        if (string.IsNullOrWhiteSpace(state.BlockId) || state.IsAir())
            return "";

        var snapshot = new Snapshot
        {
            BlockId = state.BlockId,
            BitMask = state.BitMask,
            Rotation = state.Rotation,
            Features = state.Features == null
                ? Array.Empty<string>()
                : (string[])state.Features.Clone(),
            LiquidLevel = state.LiquidLevel,
            LiquidFalling = state.LiquidFalling,
            LiquidSource = state.LiquidSource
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
                BitMask = snapshot.BitMask,
                Rotation = snapshot.Rotation,
                Features = snapshot.Features ?? Array.Empty<string>(),
                LiquidLevel = snapshot.LiquidLevel,
                LiquidFalling = snapshot.LiquidFalling,
                LiquidSource = snapshot.LiquidSource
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
