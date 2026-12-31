using Godot;
using System;

public partial class Player
{
    private CanvasLayer _magicEightBallHintLayer;
    private BitmapFontLabel _magicEightBallHintLabel;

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
        ShowMagicEightBallHint(MagicEightBallResponses[index]);
        return true;
    }

    private void ShowMagicEightBallHint(string message)
    {
        if (_magicEightBallHintLayer == null)
        {
            _magicEightBallHintLayer = new CanvasLayer { Name = "MagicEightBallHelperText", Layer = 49 };
            GetTree().Root.AddChild(_magicEightBallHintLayer);
            _magicEightBallHintLabel = new BitmapFontLabel
            {
                Name = "MagicEightBallResponse",
                Text = "",
                PixelScale = 2,
                HorizontalAlignment = HorizontalAlignment.Center,
                VerticalAlignment = VerticalAlignment.Center,
                MouseFilter = Control.MouseFilterEnum.Ignore,
                AnchorLeft = 0.5f,
                AnchorRight = 0.5f,
                AnchorTop = 1f,
                AnchorBottom = 1f,
                OffsetLeft = -360f,
                OffsetRight = 360f,
                OffsetTop = -142f,
                OffsetBottom = -112f
            };
            _magicEightBallHintLayer.AddChild(_magicEightBallHintLabel);
        }

        _magicEightBallHintLabel.Text = message;
        _magicEightBallHintLabel.FontColor =
            SettingsManager.Instance?.HoverTextColor ?? Colors.Black;
        _magicEightBallHintLayer.Visible = true;
        Tween tween = CreateTween();
        tween.TweenInterval(3.5f);
        tween.TweenCallback(Callable.From(() =>
        {
            if (_magicEightBallHintLayer != null && GodotObject.IsInstanceValid(_magicEightBallHintLayer))
                _magicEightBallHintLayer.Visible = false;
        }));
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
        return true;
    }
}
