using Godot;
using System;

public partial class Player
{
    private static readonly string[] MagicEightBallResponses =
    {
        "It is certain.",
        "It is decidedly so.",
        "Without a doubt.",
        "Yes, definitely.",
        "You may rely on it.",
        "As I see it, yes.",
        "Most likely.",
        "Outlook good.",
        "Yes.",
        "Signs point to yes.",
        "Reply hazy, try again.",
        "Ask again later.",
        "Better not tell you now.",
        "Cannot predict now.",
        "Concentrate and ask again.",
        "Don't count on it.",
        "My reply is no.",
        "My sources say no.",
        "Outlook not so good.",
        "Very doubtful."
    };

    private bool TryUseMagicEightBall()
    {
        if (_inventory?.Slots == null)
            return false;

        InventorySlot slot = _inventory.Slots[MainInvSize + _selectedSlot];
        if (slot == null || slot.IsEmpty || slot.ItemId != "magic_8_ball")
            return false;

        int index = (int)(GD.Randi() % (uint)MagicEightBallResponses.Length);
        ShowFeedback("Magic 8 Ball: " + MagicEightBallResponses[index]);
        return true;
    }

    private bool TryThrowBoomerang()
    {
        if (_inventory?.Slots == null || IsMounted)
            return false;

        InventorySlot slot = _inventory.Slots[MainInvSize + _selectedSlot];
        if (slot == null || slot.IsEmpty || slot.ItemId != "boomerang")
            return false;

        Camera3D camera = _playerCamera?.GetCamera();
        Vector3 forward = camera != null
            ? -camera.GlobalTransform.Basis.Z
            : -GlobalTransform.Basis.Z;
        Vector3 start = (camera?.GlobalPosition ?? GlobalPosition + Vector3.Up * 1.4f) +
                        forward * 0.65f;

        slot.Count--;
        if (slot.Count <= 0)
            slot.Clear();
        FireChanged();

        var projectile = new BoomerangProjectile();
        projectile.Configure(this, start, forward, ItemRegistry.Instance?.GetItem("boomerang")?.Icon);
        Node parent = GetTree().CurrentScene ?? GetTree().Root;
        parent.AddChild(projectile);
        projectile.GlobalPosition = start;
        return true;
    }
}
