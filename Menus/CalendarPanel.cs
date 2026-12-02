using Godot;

public partial class CalendarPanel : Control
{
    // Keep the same top-right position and footprint as the old calendar.
    private const int CalendarWidth = 260;
    private const int CalendarHeight = 145;
    private const int Margin = 14;

    private bool _isOpen = false;
    private BitmapFontLabel _calendarText;

    private SeasonManager _seasonManager;
    private DayNightCycle _dayNightCycle;

    public override void _Ready()
    {
        CustomMinimumSize = new Vector2(CalendarWidth, CalendarHeight);

        AnchorLeft = 1.0f;
        AnchorRight = 1.0f;
        AnchorTop = 0.0f;
        AnchorBottom = 0.0f;

        OffsetLeft = -CalendarWidth - Margin;
        OffsetRight = -Margin;
        OffsetTop = Margin;
        OffsetBottom = Margin + CalendarHeight;

        MouseFilter = MouseFilterEnum.Ignore;

        // One plain bitmap-font text label, matching the style used by
        // the small on-screen gamemode/command feedback messages.
        _calendarText = new BitmapFontLabel
        {
            Text = "",
            HorizontalAlignment = HorizontalAlignment.Left,
            VerticalAlignment = VerticalAlignment.Top,
            FontColor = new Color(1f, 1f, 0.6f),
            MouseFilter = MouseFilterEnum.Ignore
        };
        _calendarText.AddThemeFontSizeOverride("font_size", 10);
        _calendarText.SetAnchorsAndOffsetsPreset(LayoutPreset.FullRect);
        AddChild(_calendarText);

        _isOpen = false;
        Visible = false;
        ClearDisplay();
    }

    public override void _Process(double delta)
    {
        if (!IsWorldActive())
        {
            if (_isOpen || Visible)
            {
                _isOpen = false;
                Visible = false;
            }

            return;
        }

        if (Input.IsActionJustPressed("toggle_calendar"))
            Toggle();

        if (_isOpen)
            UpdateDisplay();
    }

    private bool IsWorldActive()
    {
        if (!IsInstanceValid(_seasonManager))
        {
            _seasonManager = GetNodeOrNull<SeasonManager>(
                "/root/SeasonManager"
            );
        }

        if (!IsInstanceValid(_dayNightCycle))
        {
            _dayNightCycle = null;

            Node found = GetTree().GetFirstNodeInGroup("day_night_cycle");
            if (found is DayNightCycle cycle &&
                IsInstanceValid(cycle) &&
                cycle.IsInsideTree())
            {
                _dayNightCycle = cycle;
            }
        }

        bool hasSeasonManager =
            IsInstanceValid(_seasonManager) &&
            _seasonManager.IsInsideTree();

        bool hasDayNight =
            IsInstanceValid(_dayNightCycle) &&
            _dayNightCycle.IsInsideTree();

        return hasSeasonManager && hasDayNight;
    }

    public void Toggle()
    {
        if (!IsWorldActive())
        {
            _isOpen = false;
            Visible = false;
            return;
        }

        _isOpen = !_isOpen;
        Visible = _isOpen;

        GD.Print(
            $"[CalendarPanel] Calendar {(_isOpen ? "ON" : "OFF")}"
        );

        if (_isOpen)
            UpdateDisplay();
    }

    public void SetOpen(bool open)
    {
        if (open && !IsWorldActive())
        {
            _isOpen = false;
            Visible = false;
            return;
        }

        _isOpen = open;
        Visible = _isOpen;

        if (_isOpen)
            UpdateDisplay();
    }

    public bool IsOpen()
    {
        return _isOpen;
    }

    private void UpdateDisplay()
    {
        if (!IsWorldActive())
        {
            _isOpen = false;
            Visible = false;
            ClearDisplay();
            return;
        }

        if (!IsInstanceValid(_seasonManager))
        {
            ClearDisplay();
            return;
        }

        _calendarText.Text =
            $"Year {_seasonManager.CurrentYear}\n" +
            $"{_seasonManager.GetSeasonName()}\n" +
            $"Day {_seasonManager.CurrentDay}/{_seasonManager.DaysPerSeason}\n" +
            $"Moon: {_seasonManager.GetMoonPhaseName()}";
    }

    private void ClearDisplay()
    {
        if (_calendarText != null)
            _calendarText.Text = "";
    }
}