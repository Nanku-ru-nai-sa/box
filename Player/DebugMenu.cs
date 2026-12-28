using Godot;
using System;
using System.Collections.Generic;

public partial class DebugMenu : CanvasLayer
{
    private Panel _panel;
    private Panel _buttonPanel;
    private VBoxContainer _content;
    private VBoxContainer _buttonContent;
    private VBoxContainer _debugLines;
    private readonly List<BitmapFontLabel> _lineLabels = new();
    private BitmapFontButton _pauseTimeButton;
    private BitmapFontButton _seasonLockButton;
    private BitmapFontButton _chunkBordersButton;
    private BitmapFontButton _advanceDayButton;
    private BitmapFontButton _advanceHourButton;
    private BitmapFontButton _closeDebugMenuButton;
    private BitmapFontButton _copyDebugInfoButton;
    private string _lastDebugText = "";
    private Input.MouseModeEnum _previousMouseMode = Input.MouseModeEnum.Captured;

    private bool _visible;
    private bool _f6Held;
    private bool _f7Held;
    private bool _f9Held;
    private bool _f10Held;

    public override void _Ready()
    {
        Layer = 100;
        ProcessMode = ProcessModeEnum.Always;
        BuildMenu();
        _visible = false;
        _panel.Visible = false;
        _buttonPanel.Visible = false;
    }

    private static bool IsDebugActionPressed(string action, Key fallback)
    {
        if (KeybindsManager.Instance != null)
            return Input.IsActionPressed(action);
        return Input.IsKeyPressed(fallback);
    }

    private static string DebugKeyLabel(string action, Key fallback)
    {
        return KeybindsManager.Instance?.GetCombinedKeyLabel(action) ??
               OS.GetKeycodeString(fallback);
    }

    public override void _Process(double delta)
    {
        DayNightCycle dayNight = GetDayNightCycle();
        bool inWorld = dayNight != null &&
                       GodotObject.IsInstanceValid(dayNight) &&
                       dayNight.IsInsideTree();

        if (!inWorld)
        {
            if (_visible)
                SetMenuVisible(false);

            _f6Held = _f7Held = _f9Held = _f10Held = false;
            return;
        }

        if (IsDebugActionPressed("open_debug_menu", Key.F6))
        {
            if (!_f6Held)
            {
                _f6Held = true;
                SetMenuVisible(!_visible);
            }
        }
        else _f6Held = false;

        if (!_visible)
        {
            _f7Held = _f9Held = _f10Held = false;
            return;
        }

        if (IsDebugActionPressed("debug_advance_day", Key.F7))
        {
            if (!_f7Held) { _f7Held = true; AdvanceDay(); }
        }
        else _f7Held = false;

        if (IsDebugActionPressed("debug_toggle_season_lock", Key.F9))
        {
            if (!_f9Held) { _f9Held = true; ToggleSeasonLock(); }
        }
        else _f9Held = false;

        if (IsDebugActionPressed("debug_advance_hour", Key.F10))
        {
            if (!_f10Held) { _f10Held = true; AdvanceHour(); }
        }
        else _f10Held = false;

        UpdateDisplay();
    }

    private void BuildMenu()
    {
        _panel = new Panel
        {
            Position = new Vector2(12f, 12f),
            ProcessMode = ProcessModeEnum.Always,
            MouseFilter = Control.MouseFilterEnum.Stop,
            ClipContents = true
        };

        Vector2 viewportSize = GetViewport().GetVisibleRect().Size;
        _panel.Size = new Vector2(
            Mathf.Min(390f, Mathf.Max(300f, viewportSize.X - 24f)),
            Mathf.Max(320f, viewportSize.Y - 24f)
        );
        AddChild(_panel);

        // Anchor the controls panel to the viewport's right edge instead
        // of calculating an absolute X position. This keeps the entire panel
        // visible at different window sizes and display scaling settings.
        float controlsWidth = Mathf.Min(390f, Mathf.Max(220f, viewportSize.X - 24f));
        _buttonPanel = new Panel
        {
            AnchorLeft = 1f,
            AnchorRight = 1f,
            AnchorTop = 0f,
            AnchorBottom = 0f,
            OffsetLeft = -12f - controlsWidth,
            OffsetRight = -12f,
            OffsetTop = 12f,
            OffsetBottom = viewportSize.Y - 12f,
            ProcessMode = ProcessModeEnum.Always,
            MouseFilter = Control.MouseFilterEnum.Stop,
            ClipContents = true
        };
        AddChild(_buttonPanel);

        var style = new StyleBoxFlat();
        style.BgColor = new Color(0.035f, 0.035f, 0.045f, 0.96f);
        style.SetBorderWidthAll(2);
        style.BorderColor = new Color(0.48f, 0.48f, 0.48f, 0.95f);
        style.SetCornerRadiusAll(5);
        _panel.AddThemeStyleboxOverride("panel", style);
        _buttonPanel.AddThemeStyleboxOverride("panel", (StyleBoxFlat)style.Duplicate());

        var buttonScroll = new ScrollContainer
        {
            AnchorRight = 1f,
            AnchorBottom = 1f,
            OffsetLeft = 10f,
            OffsetTop = 10f,
            OffsetRight = -10f,
            OffsetBottom = -10f,
            HorizontalScrollMode = ScrollContainer.ScrollMode.Disabled,
            VerticalScrollMode = ScrollContainer.ScrollMode.Auto
        };
        _buttonPanel.AddChild(buttonScroll);
        _buttonContent = new VBoxContainer();
        _buttonContent.SizeFlagsHorizontal = Control.SizeFlags.ExpandFill;
        _buttonContent.AddThemeConstantOverride("separation", 7);
        buttonScroll.AddChild(_buttonContent);

        var buttonHeading = new BitmapFontLabel
        {
            Text = "DEBUG CONTROLS",
            PixelScale = 4,
            FontColor = Colors.White,
            CustomMinimumSize = new Vector2(0f, 24f),
            HorizontalAlignment = HorizontalAlignment.Center
        };
        _buttonContent.AddChild(buttonHeading);

        var scroll = new ScrollContainer
        {
            Position = new Vector2(10f, 10f),
            Size = _panel.Size - new Vector2(20f, 20f),
            HorizontalScrollMode = ScrollContainer.ScrollMode.Disabled,
            VerticalScrollMode = ScrollContainer.ScrollMode.Auto
        };
        _panel.AddChild(scroll);

        _content = new VBoxContainer();
        _content.SizeFlagsHorizontal = Control.SizeFlags.ExpandFill;
        _content.AddThemeConstantOverride("separation", 7);
        scroll.AddChild(_content);

        var heading = new BitmapFontLabel
        {
            Text = "BOX DEBUG",
            PixelScale = 4,
            FontColor = Colors.White,
            CustomMinimumSize = new Vector2(0f, 24f),
            HorizontalAlignment = HorizontalAlignment.Center
        };
        _content.AddChild(heading);

        _debugLines = new VBoxContainer();
        _debugLines.AddThemeConstantOverride("separation", 3);
        _content.AddChild(_debugLines);

        _copyDebugInfoButton = CreateTestButton("COPY DEBUG INFO", CopyDebugInfo);
        _pauseTimeButton = CreateTestButton("Pause Time", OnPauseTimePressed);
        _advanceDayButton = CreateTestButton(
            $"Advance One Day  [{DebugKeyLabel("debug_advance_day", Key.F7)}]",
            AdvanceDay);
        _advanceHourButton = CreateTestButton(
            $"Advance One Hour  [{DebugKeyLabel("debug_advance_hour", Key.F10)}]",
            AdvanceHour);
        CreateTestButton("High Sun (Midday)", JumpToHighSun);
        CreateTestButton("High Moon (Midnight)", JumpToHighMoon);
        _seasonLockButton = CreateTestButton(
            $"Toggle Season Lock  [{DebugKeyLabel("debug_toggle_season_lock", Key.F9)}]",
            ToggleSeasonLock);
        _chunkBordersButton = CreateTestButton("Chunk Borders: OFF", ToggleChunkBorders);
        CreateTestButton("Clear Weather", OnClearWeatherPressed);
        CreateTestButton("KILL ALL MOBS", KillAllMobs);
        _closeDebugMenuButton = CreateTestButton(
            $"Close Debug Menu  [{DebugKeyLabel("open_debug_menu", Key.F6)}]",
            () => SetMenuVisible(false));
    }

    private void CopyDebugInfo()
    {
        // Refresh before copying so the snapshot includes the block and
        // interaction targets currently under the crosshair.
        UpdateDisplay();

        string snapshot =
            $"BOX DEBUG SNAPSHOT\nCaptured: {DateTime.Now:yyyy-MM-dd HH:mm:ss zzz}\n\n{_lastDebugText}";
        DisplayServer.ClipboardSet(snapshot);

        if (_copyDebugInfoButton != null)
            _copyDebugInfoButton.Text = "COPIED TO CLIPBOARD";
    }

    private BitmapFontButton CreateTestButton(string text, Action pressed)
    {
        var button = new BitmapFontButton
        {
            Text = text,
            PixelScale = 2,
            CustomMinimumSize = new Vector2(0f, 34f),
            SizeFlagsHorizontal = Control.SizeFlags.ExpandFill,
            MouseFilter = Control.MouseFilterEnum.Stop
        };
        button.Pressed += pressed;
        _buttonContent.AddChild(button);
        return button;
    }

    private void SetDebugLines(params string[] lines)
    {
        // Keep the original, unwrapped text for the clipboard; UI wrapping is
        // only a visual layout choice and must not discard diagnostic details.
        _lastDebugText = string.Join("\n", lines ?? Array.Empty<string>());
        // BitmapFontLabel draws a single line only; newline characters are
        // not line breaks in its atlas renderer. Expand and wrap every line
        // before creating labels so block details and long asset paths remain
        // visible inside the narrow debug panel.
        var displayLines = new List<string>();
        int maxCharacters = Mathf.Max(12,
            Mathf.FloorToInt((_panel.Size.X - 42f) / 12f));

        foreach (string sourceLine in lines)
        {
            string normalized = (sourceLine ?? string.Empty).Replace("\r", string.Empty);
            foreach (string rawLine in normalized.Split('\n'))
            {
                if (rawLine.Length == 0)
                {
                    displayLines.Add(string.Empty);
                    continue;
                }

                string remaining = rawLine.Trim();
                while (remaining.Length > maxCharacters)
                {
                    int breakAt = remaining.LastIndexOf(' ', maxCharacters - 1);
                    if (breakAt <= 0)
                        breakAt = maxCharacters;

                    displayLines.Add(remaining.Substring(0, breakAt).TrimEnd());
                    remaining = remaining.Substring(breakAt).TrimStart();
                }

                displayLines.Add(remaining);
            }
        }

        // Reuse existing labels while the menu is open. Rebuilding every
        // frame caused queued nodes to pile up and made the panel slower.
        if (_lineLabels.Count != displayLines.Count)
        {
            foreach (BitmapFontLabel oldLabel in _lineLabels)
            {
                _debugLines.RemoveChild(oldLabel);
                oldLabel.QueueFree();
            }
            _lineLabels.Clear();

            foreach (string unused in displayLines)
            {
                var label = new BitmapFontLabel
                {
                    PixelScale = 2,
                    FontColor = new Color(0.84f, 0.84f, 0.84f),
                    HorizontalAlignment = HorizontalAlignment.Left,
                    VerticalAlignment = VerticalAlignment.Center,
                    CustomMinimumSize = new Vector2(0f, 13f),
                    SizeFlagsHorizontal = Control.SizeFlags.ExpandFill
                };
                _debugLines.AddChild(label);
                _lineLabels.Add(label);
            }
        }

        for (int i = 0; i < displayLines.Count; i++)
        {
            if (_lineLabels[i].Text != displayLines[i])
                _lineLabels[i].Text = displayLines[i];

            _lineLabels[i].CustomMinimumSize = new Vector2(0f, 13f);
        }
    }

    private void SetMenuVisible(bool visible)
    {
        _visible = visible;
        _panel.Visible = visible;
        _buttonPanel.Visible = visible;

        if (visible)
        {
            _previousMouseMode = Input.MouseMode;
            Input.MouseMode = Input.MouseModeEnum.Visible;
            UpdateDisplay();
        }
        else
        {
            Input.MouseMode = _previousMouseMode;
        }
    }

    private void ToggleChunkBorders()
    {
        Player player = GetTree().GetFirstNodeInGroup("player") as Player;
        if (player == null) return;
        player.SetChunkBordersFromDebugMenu(!player.AreChunkBordersVisible);
        UpdateDisplay();
    }

    private void KillAllMobs()
    {
        var mobs = GetTree().GetNodesInGroup("mobs");
        int killed = 0;
        foreach (Node node in mobs)
        {
            if (node is Mob mob && GodotObject.IsInstanceValid(mob))
            {
                mob.QueueFree();
                killed++;
            }
        }

        UpdateDisplay();
        SetDebugLines($"KILLED {killed} MOBS");
    }

    private void OnClearWeatherPressed()
    {
        WeatherManager weather = WeatherManager.Instance;
        if (weather == null || !GodotObject.IsInstanceValid(weather))
            return;

        weather.DebugClear();
        UpdateDisplay();
    }

    private void OnPauseTimePressed()
    {
        DayNightCycle dayNight = GetDayNightCycle();
        if (dayNight == null || !GodotObject.IsInstanceValid(dayNight)) return;
        dayNight.ToggleTimePause();
        UpdateDisplay();
    }

    private void UpdateDisplay()
    {
        DayNightCycle dayNight = GetDayNightCycle();
        if (dayNight == null || !GodotObject.IsInstanceValid(dayNight) || !dayNight.IsInsideTree())
        {
            _visible = false;
            if (GodotObject.IsInstanceValid(_panel)) _panel.Visible = false;
            if (GodotObject.IsInstanceValid(_buttonPanel)) _buttonPanel.Visible = false;
            return;
        }

        SeasonManager seasons = GetSeasonManager();
        if (seasons == null)
        {
            SetDebugLines("SEASON MANAGER NOT FOUND");
            return;
        }

        ChunkManager chunks = ChunkManager.Instance;
        int mobs = GetTree().GetNodesInGroup("mobs").Count;
        Player player = GetTree().GetFirstNodeInGroup("player") as Player;

        float processMilliseconds =
            (float)(Performance.GetMonitor(Performance.Monitor.TimeProcess) * 1000.0);
        float physicsMilliseconds =
            (float)(Performance.GetMonitor(Performance.Monitor.TimePhysicsProcess) * 1000.0);
        int renderObjects =
            (int)Performance.GetMonitor(Performance.Monitor.RenderTotalObjectsInFrame);
        int drawCalls =
            (int)Performance.GetMonitor(Performance.Monitor.RenderTotalDrawCallsInFrame);

        SetDebugLines(
            "PERFORMANCE",
            $"FPS: {Engine.GetFramesPerSecond()}",
            $"Process: {processMilliseconds:0.00} ms",
            $"Physics: {physicsMilliseconds:0.00} ms",
            $"Render: {renderObjects} objects / {drawCalls} draws",
            $"Chunks: {(chunks != null ? chunks.LoadedChunkCount : 0)}",
            $"Queue: {(chunks != null ? chunks.PendingChunkCount : 0)}",
            $"Mobs: {mobs} | physics LOD: {Mob.CrowdPhysicsRate} Hz",
            " ",
            "PLAYER",
            player != null
                ? $"XYZ: {player.GlobalPosition.X:0.00}, {player.GlobalPosition.Y:0.00}, {player.GlobalPosition.Z:0.00}"
                : "XYZ: unavailable",
            $"Looking at: {(player != null ? player.GetDebugLookAtBlockDescription() : "unavailable")}",
            $"Last chunk: {(chunks != null ? chunks.LastChunkLoadMilliseconds : 0f):0.0} ms",
            $"Average: {(chunks != null ? chunks.AverageChunkLoadMilliseconds : 0f):0.0} ms",
            " ",
            "WORLD TIME",
            $"Time: {dayNight.GetTimeString()}",
            $"Period: {dayNight.GetTimeOfDayName()}",
            $"Progress: {dayNight.GetTimeOfDay() * 100f:0}%",
            $"Paused: {(dayNight.IsTimePaused ? "YES" : "NO")}",
            " ",
            "CALENDAR",
            $"Year: {seasons.CurrentYear}",
            $"Season: {seasons.GetSeasonName()}",
            $"Day: {seasons.CurrentDay}/{seasons.DaysPerSeason}",
            $"Moon: {seasons.GetMoonPhaseName()}",
            $"Moon progress: {seasons.GetMoonProgress() * 100f:0}%",
            " ",
            "SEASON SETTINGS",
            $"Spring: {(seasons.SpringEnabled ? "ON" : "OFF")}",
            $"Summer: {(seasons.SummerEnabled ? "ON" : "OFF")}",
            $"Autumn: {(seasons.AutumnEnabled ? "ON" : "OFF")}",
            $"Winter: {(seasons.WinterEnabled ? "ON" : "OFF")}",
            $"Season lock: {(seasons.SeasonLocked ? "ON" : "OFF")}",
            " ",
            $"KEYS: {DebugKeyLabel("open_debug_menu", Key.F6)} menu | {DebugKeyLabel("debug_advance_day", Key.F7)} day",
            $"{DebugKeyLabel("debug_toggle_season_lock", Key.F9)} season lock | {DebugKeyLabel("debug_advance_hour", Key.F10)} hour"
        );

        if (_pauseTimeButton != null)
            _pauseTimeButton.Text = dayNight.IsTimePaused ? "Resume Time" : "Pause Time";

        if (_seasonLockButton != null)
            _seasonLockButton.Text = seasons.SeasonLocked
                ? $"Unlock Season  [{DebugKeyLabel("debug_toggle_season_lock", Key.F9)}]"
                : $"Lock Season  [{DebugKeyLabel("debug_toggle_season_lock", Key.F9)}]";

        if (_advanceDayButton != null)
            _advanceDayButton.Text =
                $"Advance One Day  [{DebugKeyLabel("debug_advance_day", Key.F7)}]";
        if (_advanceHourButton != null)
            _advanceHourButton.Text =
                $"Advance One Hour  [{DebugKeyLabel("debug_advance_hour", Key.F10)}]";
        if (_closeDebugMenuButton != null)
            _closeDebugMenuButton.Text =
                $"Close Debug Menu  [{DebugKeyLabel("open_debug_menu", Key.F6)}]";

        if (_chunkBordersButton != null)
            _chunkBordersButton.Text = player != null && player.AreChunkBordersVisible
                ? "Chunk Borders: ON"
                : "Chunk Borders: OFF";
    }

    private void AdvanceDay()
    {
        SeasonManager seasons = GetSeasonManager();
        if (seasons == null) return;
        seasons.AdvanceDay();
        UpdateDisplay();
    }

    private void AdvanceHour()
    {
        DayNightCycle dayNight = GetDayNightCycle();
        if (dayNight == null) return;
        dayNight.AdvanceDebugHour();
        UpdateDisplay();
    }

    private void JumpToHighSun()
    {
        DayNightCycle dayNight = GetDayNightCycle();
        if (dayNight == null) return;
        dayNight.SetDebugTime(12f);
        UpdateDisplay();
    }

    private void JumpToHighMoon()
    {
        DayNightCycle dayNight = GetDayNightCycle();
        if (dayNight == null) return;
        dayNight.SetDebugTime(24f);
        UpdateDisplay();
    }

    private void ToggleSeasonLock()
    {
        SeasonManager seasons = GetSeasonManager();
        if (seasons == null) return;
        seasons.ToggleSeasonLock();
        UpdateDisplay();
    }

    private SeasonManager GetSeasonManager()
    {
        return IsInsideTree() ? GetNodeOrNull<SeasonManager>("/root/SeasonManager") : null;
    }

    private DayNightCycle GetDayNightCycle()
    {
        if (!IsInsideTree()) return null;
        return GetTree().GetFirstNodeInGroup("day_night_cycle") as DayNightCycle;
    }
}
