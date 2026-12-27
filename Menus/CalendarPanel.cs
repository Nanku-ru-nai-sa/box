using Godot;

public partial class CalendarPanel : Control
{
    // Keep the same top-right position and footprint as the old calendar.
    private const int CalendarWidth = 260;
    private const int CalendarHeight = 145;
    private const int Margin = 14;

    private bool _isOpen = false;

    private BitmapFontLabel _yearLabel;
    private BitmapFontLabel _seasonLabel;
    private BitmapFontLabel _dayLabel;
    private BitmapFontLabel _moonLabel;

    private VBoxContainer _textStack;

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

        MouseFilter = Control.MouseFilterEnum.Ignore;

        // Plain text only: no panel, background, border, or padding.
        // Match the bitmap-font color and scale of the gamemode feedback text.
        _textStack = new VBoxContainer();
        _textStack.AddThemeConstantOverride("separation", 2);
        _textStack.MouseFilter = Control.MouseFilterEnum.Ignore;
        _textStack.SetAnchorsAndOffsetsPreset(Control.LayoutPreset.FullRect);
        AddChild(_textStack);

        _yearLabel = CreateTextLine();
        _seasonLabel = CreateTextLine();
        _dayLabel = CreateTextLine();
        _moonLabel = CreateTextLine();

        _textStack.AddChild(_yearLabel);
        _textStack.AddChild(_seasonLabel);
        _textStack.AddChild(_dayLabel);
        _textStack.AddChild(_moonLabel);

        _isOpen = false;
        Visible = false;
        ClearDisplay();
    }

    private BitmapFontLabel CreateTextLine()
    {
        var label = new BitmapFontLabel
        {
            HorizontalAlignment = HorizontalAlignment.Right,
            VerticalAlignment = VerticalAlignment.Top,
            FontColor = SettingsManager.Instance?.CalendarTextColor ?? Colors.Black,
            PixelScale = 2,
            SizeFlagsHorizontal = Control.SizeFlags.ExpandFill,
            MouseFilter = Control.MouseFilterEnum.Ignore
        };

        return label;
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

        Color textColor = SettingsManager.Instance?.CalendarTextColor ?? Colors.Black;
        _yearLabel.FontColor = textColor;
        _seasonLabel.FontColor = textColor;
        _dayLabel.FontColor = textColor;
        _moonLabel.FontColor = textColor;

        _yearLabel.Text = $"Year {_seasonManager.CurrentYear}";
        _seasonLabel.Text = _seasonManager.GetSeasonName();
        _dayLabel.Text =
            $"Day {_seasonManager.CurrentDay}/{_seasonManager.DaysPerSeason}";
        _moonLabel.Text =
            $"{_seasonManager.GetMoonPhaseName()}";
    }

    private void ClearDisplay()
    {
        if (_yearLabel != null)
            _yearLabel.Text = "";

        if (_seasonLabel != null)
            _seasonLabel.Text = "";

        if (_dayLabel != null)
            _dayLabel.Text = "";

        if (_moonLabel != null)
            _moonLabel.Text = "";
    }
}
