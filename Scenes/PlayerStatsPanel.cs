using Godot;
using System;

public partial class PlayerStatsPanel : Control
{
    private PlayerWorldStats _stats;
    private Action _onBack;
    private VBoxContainer _rows;

    public void Init(PlayerWorldStats stats, Action onBack)
    {
        _stats = stats;
        _onBack = onBack;
        ProcessMode = ProcessModeEnum.Always;
    }

    public override void _Ready()
    {
        AnchorRight = 1; AnchorBottom = 1;
        AddChild(new ColorRect { Color = new Color(0,0,0,0.72f), AnchorRight = 1, AnchorBottom = 1, MouseFilter = MouseFilterEnum.Stop });
        var panel = new Panel { AnchorLeft = 0.2f, AnchorRight = 0.8f, AnchorTop = 0.12f, AnchorBottom = 0.88f };
        var style = new StyleBoxFlat { BgColor = new Color(0.075f,0.085f,0.09f,0.98f), BorderColor = new Color(0.42f,0.46f,0.43f), BorderWidthTop = 2, BorderWidthBottom = 2, BorderWidthLeft = 2, BorderWidthRight = 2 };
        panel.AddThemeStyleboxOverride("panel", style);
        AddChild(panel);
        var title = new BitmapFontLabel { Text = "PLAYER STATS", Position = new Vector2(24,18), CustomMinimumSize = new Vector2(400,32) };
        title.AddThemeFontSizeOverride("font_size", 18);
        title.AddThemeColorOverride("font_color", new Color(0.92f,0.88f,0.68f));
        panel.AddChild(title);
        var back = new BitmapFontButton { Text = "Back", PixelScale = 2, CustomMinimumSize = new Vector2(104,34), AnchorLeft = 1, AnchorRight = 1, OffsetLeft = -128, OffsetRight = -24, OffsetTop = 18, OffsetBottom = 52 };
        back.AddThemeFontSizeOverride("font_size", 10);
        back.Pressed += () => _onBack?.Invoke();
        panel.AddChild(back);
        _rows = new VBoxContainer { Position = new Vector2(48,82), Size = new Vector2(560,360) };
        _rows.AddThemeConstantOverride("separation", 16);
        panel.AddChild(_rows);
        if (_stats != null) _stats.StatsChanged += Refresh;
        Refresh();
    }

    public override void _ExitTree()
    {
        if (_stats != null) _stats.StatsChanged -= Refresh;
    }

    private void Refresh()
    {
        if (_rows == null || _stats == null) return;
        foreach (Node child in _rows.GetChildren()) child.QueueFree();
        AddRow("Blocks walked", $"{_stats.BlocksWalked:0.0}");
        AddRow("Times crouched", _stats.TimesCrouched.ToString("N0"));
        AddRow("Time crouched", FormatTime(_stats.CrouchSeconds));
        AddRow("Blocks broken", _stats.BlocksBroken.ToString("N0"));
        AddRow("Blocks placed", _stats.BlocksPlaced.ToString("N0"));
        AddRow("Time played", FormatTime(_stats.TimePlayedSeconds));
    }

    private void AddRow(string label, string value)
    {
        var row = new HBoxContainer();
        var left = new BitmapFontLabel { Text = label, CustomMinimumSize = new Vector2(300,28) };
        left.AddThemeFontSizeOverride("font_size", 12);
        var right = new BitmapFontLabel { Text = value, CustomMinimumSize = new Vector2(180,28), HorizontalAlignment = HorizontalAlignment.Right };
        right.AddThemeFontSizeOverride("font_size", 12);
        right.AddThemeColorOverride("font_color", new Color(0.92f,0.88f,0.68f));
        row.AddChild(left); row.AddChild(right); _rows.AddChild(row);
    }

    private string FormatTime(double seconds)
    {
        var span = TimeSpan.FromSeconds(Math.Max(0,seconds));
        return span.TotalHours >= 1 ? $"{(int)span.TotalHours:00}:{span.Minutes:00}:{span.Seconds:00}" : $"{span.Minutes:00}:{span.Seconds:00}";
    }
}
