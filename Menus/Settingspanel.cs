using Godot;
using System;
using System.Collections.Generic;

// SettingsPanel — the ONE place that builds the Settings + Keybinds UI.
// Both MainMenu and PauseMenu instantiate this instead of building their own
// copy, so there is only one place to fix if a slider range, a label, or a
// wiring bug ever needs fixing again.
//
// Usage:
//   var panel = new SettingsPanel(() => { panel.Visible = false; ShowSomethingElse(); }, "Close");
//   someContainer.AddChild(panel);
//   panel.Visible = false;

public partial class SettingsPanel : Panel
{
    private readonly Action _onClose;
    private readonly string _closeBitmapFontLabel;

    private Control _settingsTab;
    private Control _keybindsTab;
    private BitmapFontButton _settingsTabBtn;
    private BitmapFontButton _keybindsTabBtn;

    private string _listeningAction = null;
    private bool _listeningSecondary;
    private sealed class KeybindButtonPair
    {
        public BitmapFontButton Primary;
        public BitmapFontButton Secondary;
    }
    private readonly Dictionary<string, KeybindButtonPair> _keybindButtons = new();
    private BitmapFontLabel _listenHint;

    public SettingsPanel(Action onClose, string closeBitmapFontLabel = "Close")
    {
        _onClose = onClose;
        _closeBitmapFontLabel = closeBitmapFontLabel;
    }

    public override void _Ready()
    {
        // Keep working while the game tree is paused (this panel is used from
        // the pause menu, which pauses the tree behind it).
        ProcessMode = ProcessModeEnum.Always;

        AnchorLeft = 0.5f;
        AnchorRight = 0.5f;
        AnchorTop = 0.5f;
        AnchorBottom = 0.5f;

        OffsetLeft = -280f;
        OffsetRight = 280f;
        OffsetTop = -260f;
        OffsetBottom = 260f;

        var style = new StyleBoxFlat();
        style.BgColor = new Color(0.1f, 0.1f, 0.1f, 0.97f);
        style.BorderColor = new Color(0.4f, 0.4f, 0.4f);

        style.BorderWidthTop = 2;
        style.BorderWidthBottom = 2;
        style.BorderWidthLeft = 2;
        style.BorderWidthRight = 2;

        AddThemeStyleboxOverride("panel", style);

        var outer = new VBoxContainer();
        outer.AnchorRight = 1f;
        outer.AnchorBottom = 1f;

        outer.OffsetLeft = 24f;
        outer.OffsetRight = -24f;
        outer.OffsetTop = 20f;
        outer.OffsetBottom = -20f;

        outer.AddThemeConstantOverride("separation", 14);
        AddChild(outer);

        var title = new BitmapFontLabel();
        title.Text = "Settings";
        title.HorizontalAlignment = HorizontalAlignment.Center;
        title.AddThemeFontSizeOverride("font_size", 14);
        outer.AddChild(title);

        // ================================================================
        // TAB ROW
        // ================================================================

        var tabRow = new HBoxContainer();
        tabRow.Alignment = BoxContainer.AlignmentMode.Center;
        tabRow.AddThemeConstantOverride("separation", 8);

        _settingsTabBtn = new BitmapFontButton();
        _settingsTabBtn.Text = "Settings";
        _settingsTabBtn.CustomMinimumSize = new Vector2(130f, 34f);
        _settingsTabBtn.PixelScale = 2;
        _settingsTabBtn.ToggleMode = true;
        _settingsTabBtn.ButtonPressed = true;

        _keybindsTabBtn = new BitmapFontButton();
        _keybindsTabBtn.Text = "Keybinds";
        _keybindsTabBtn.CustomMinimumSize = new Vector2(130f, 34f);
        _keybindsTabBtn.PixelScale = 2;
        _keybindsTabBtn.ToggleMode = true;

        tabRow.AddChild(_settingsTabBtn);
        tabRow.AddChild(_keybindsTabBtn);

        outer.AddChild(tabRow);

        _settingsTab = BuildSettingsTab();
        _keybindsTab = BuildKeybindsTab();

        outer.AddChild(_settingsTab);
        outer.AddChild(_keybindsTab);

        _keybindsTab.Visible = false;

        _settingsTabBtn.Pressed += () => ShowTab(true);
        _keybindsTabBtn.Pressed += () => ShowTab(false);

        // ================================================================
        // CLOSE
        // ================================================================

        var closeBtn = MakeButton(_closeBitmapFontLabel);

        closeBtn.Pressed += () =>
        {
            CancelListening();
            _onClose?.Invoke();
        };

        outer.AddChild(closeBtn);
    }

    private void ShowTab(bool settings)
    {
        _settingsTab.Visible = settings;
        _keybindsTab.Visible = !settings;

        _settingsTabBtn.ButtonPressed = settings;
        _keybindsTabBtn.ButtonPressed = !settings;

        CancelListening();
    }

    // ================================================================
    // SETTINGS TAB
    // ================================================================

    private Control BuildSettingsTab()
    {
        var vbox = new VBoxContainer();
        vbox.AddThemeConstantOverride("separation", 16);

        var sm = SettingsManager.Instance;

        if (sm == null)
        {
            GD.PrintErr("SettingsPanel: SettingsManager.Instance is null.");
            return vbox;
        }

        // ------------------------------------------------------------
        // Mouse Sensitivity
        // ------------------------------------------------------------

        var (sensSlider, sensValue) =
            AddSlider(
                vbox,
                "Mouse Sensitivity",
                sm.MouseSensitivity,
                0f,
                100f,
                1f);

        // ------------------------------------------------------------
        // Field of View
        // ------------------------------------------------------------

        var (fovSlider, fovValue) =
            AddSlider(
                vbox,
                "Field of View",
                sm.Fov,
                50f,
                120f,
                1f);

        // ------------------------------------------------------------
        // Chunk Distance
        // ------------------------------------------------------------

        var (chunkDistanceSlider, chunkDistanceValue) =
            AddSlider(
                vbox,
                "Chunk Distance",
                sm.RenderDistance,
                4f,
                20f,
                1f);

        // ------------------------------------------------------------
        // Classic Alpha/Beta Distance Fog
        // ------------------------------------------------------------

        var fogRow = new HBoxContainer();
        fogRow.AddThemeConstantOverride("separation", 12);
        var fogLabel = new BitmapFontLabel
        {
            PixelScale = 2,
            Text = "Classic Fog",
            CustomMinimumSize = new Vector2(180f, 0f),
            SizeFlagsHorizontal = Control.SizeFlags.ExpandFill
        };
        var fogToggle = new CheckButton();
        UiAtlasTextures.ApplySwitch(fogToggle);
        fogToggle.ButtonPressed = sm.FogEnabled;
        fogToggle.TooltipText = "Fade distant terrain like early Alpha/Beta worlds.";
        fogRow.AddChild(fogLabel);
        fogRow.AddChild(new Control { SizeFlagsHorizontal = Control.SizeFlags.ExpandFill });
        fogRow.AddChild(fogToggle);
        vbox.AddChild(fogRow);

        var (fogDistanceSlider, fogDistanceValue) =
            AddSlider(vbox, "Fog Distance (Chunks)", sm.FogDistance, 2f, 20f, 1f);

        // ------------------------------------------------------------
        // Master Volume
        // ------------------------------------------------------------

        var (volSlider, volValue) =
            AddSlider(
                vbox,
                "Master Volume",
                sm.MasterVolume,
                0f,
                1f,
                0.01f);

        // ------------------------------------------------------------
        // Fullscreen
        // ------------------------------------------------------------

        var fsRow = new HBoxContainer();
        fsRow.AddThemeConstantOverride("separation", 12);

        var fsBitmapFontLabel = new BitmapFontLabel();
        fsBitmapFontLabel.PixelScale = 2;
        fsBitmapFontLabel.Text = "Fullscreen";
        fsBitmapFontLabel.CustomMinimumSize = new Vector2(180f, 0f);

        var fsToggle = new CheckButton();
        UiAtlasTextures.ApplySwitch(fsToggle);
        fsToggle.ButtonPressed = sm.Fullscreen;

        fsBitmapFontLabel.SizeFlagsHorizontal = Control.SizeFlags.ExpandFill;
        fsRow.AddChild(fsBitmapFontLabel);
        fsRow.AddChild(new Control { SizeFlagsHorizontal = Control.SizeFlags.ExpandFill });
        fsRow.AddChild(fsToggle);

        vbox.AddChild(fsRow);

        // ------------------------------------------------------------
        // Bitmap Font Accessibility
        // ------------------------------------------------------------

        var fontRow = new HBoxContainer();
        fontRow.AddThemeConstantOverride("separation", 12);

        var fontLabel = new BitmapFontLabel();
        fontLabel.PixelScale = 2;
        fontLabel.Text = "Box Pixel Font";
        fontLabel.CustomMinimumSize = new Vector2(180f, 0f);

        var fontToggle = new CheckButton();
        UiAtlasTextures.ApplySwitch(fontToggle);
        fontToggle.ButtonPressed = sm.UseBitmapFont;
        fontToggle.TooltipText = "Turn off to use the standard, more readable font.";

        fontLabel.SizeFlagsHorizontal = Control.SizeFlags.ExpandFill;
        fontRow.AddChild(fontLabel);
        fontRow.AddChild(new Control { SizeFlagsHorizontal = Control.SizeFlags.ExpandFill });
        fontRow.AddChild(fontToggle);
        vbox.AddChild(fontRow);

        // ------------------------------------------------------------
        // Capital Letters
        // ------------------------------------------------------------

        var capitalsRow = new HBoxContainer();
        capitalsRow.AddThemeConstantOverride("separation", 12);

        var capitalsLabel = new BitmapFontLabel();
        capitalsLabel.PixelScale = 2;
        capitalsLabel.Text = "Use Capital Letters";
        capitalsLabel.CustomMinimumSize = new Vector2(180f, 0f);

        var capitalsToggle = new CheckButton();
        UiAtlasTextures.ApplySwitch(capitalsToggle);
        capitalsToggle.ButtonPressed = sm.UseCapitalLetters;
        capitalsToggle.TooltipText = "Display UI text in capital letters.";

        capitalsLabel.SizeFlagsHorizontal = Control.SizeFlags.ExpandFill;
        capitalsRow.AddChild(capitalsLabel);
        capitalsRow.AddChild(new Control { SizeFlagsHorizontal = Control.SizeFlags.ExpandFill });
        capitalsRow.AddChild(capitalsToggle);
        vbox.AddChild(capitalsRow);

        // ------------------------------------------------------------
        // Colorized Item Text
        // ------------------------------------------------------------

        var colorTextRow = new HBoxContainer();
        colorTextRow.AddThemeConstantOverride("separation", 12);

        var colorTextLabel = new BitmapFontLabel();
        colorTextLabel.PixelScale = 2;
        colorTextLabel.Text = "Color Item Text";
        colorTextLabel.CustomMinimumSize = new Vector2(180f, 0f);

        var colorTextToggle = new CheckButton();
        UiAtlasTextures.ApplySwitch(colorTextToggle);
        colorTextToggle.ButtonPressed = sm.UseColorText;
        colorTextToggle.TooltipText = "Use each hovered item's color for its tooltip and tool information.";

        colorTextLabel.SizeFlagsHorizontal = Control.SizeFlags.ExpandFill;
        colorTextRow.AddChild(colorTextLabel);
        colorTextRow.AddChild(new Control { SizeFlagsHorizontal = Control.SizeFlags.ExpandFill });
        colorTextRow.AddChild(colorTextToggle);
        vbox.AddChild(colorTextRow);

        var textColorsTitle = new BitmapFontLabel();
        textColorsTitle.PixelScale = 2;
        textColorsTitle.Text = "Text Colors";
        vbox.AddChild(textColorsTitle);

        AddColorPickerRow(vbox, "Chat / Feedback", sm.ChatFeedbackTextColor,
            color => SettingsManager.Instance?.SetChatFeedbackTextColor(color));
        AddColorPickerRow(vbox, "Hover Text", sm.HoverTextColor,
            color => SettingsManager.Instance?.SetHoverTextColor(color));
        AddColorPickerRow(vbox, "Calendar", sm.CalendarTextColor,
            color => SettingsManager.Instance?.SetCalendarTextColor(color));

        // Show Player Stats
        // ------------------------------------------------------------

        var statsRow = new HBoxContainer();
        statsRow.AddThemeConstantOverride("separation", 12);

        var statsBitmapFontLabel = new BitmapFontLabel();
        statsBitmapFontLabel.PixelScale = 2;
        statsBitmapFontLabel.Text = "Show Player Stats";
        statsBitmapFontLabel.CustomMinimumSize = new Vector2(180f, 0f);

        var statsToggle = new CheckButton();
        UiAtlasTextures.ApplySwitch(statsToggle);
        statsToggle.ButtonPressed = sm.ShowPlayerStats;

        statsBitmapFontLabel.SizeFlagsHorizontal = Control.SizeFlags.ExpandFill;
        statsRow.AddChild(statsBitmapFontLabel);
        statsRow.AddChild(new Control { SizeFlagsHorizontal = Control.SizeFlags.ExpandFill });
        statsRow.AddChild(statsToggle);

        vbox.AddChild(statsRow);

        // ============================================================
        // SIGNALS
        // ============================================================

        fontToggle.Toggled += v =>
        {
            SettingsManager.Instance?.SetUseBitmapFont(v);
        };

        capitalsToggle.Toggled += v =>
        {
            SettingsManager.Instance?.SetUseCapitalLetters(v);
        };

        sensSlider.ValueChanged += v =>
        {
            SettingsManager.Instance?.SetMouseSensitivity((float)v);
            sensValue.Text = ((int)v).ToString();
        };

        fovSlider.ValueChanged += v =>
        {
            SettingsManager.Instance?.SetFov((float)v);
            fovValue.Text = ((int)v).ToString();
        };

        chunkDistanceSlider.ValueChanged += v =>
        {
            SettingsManager.Instance?.SetRenderDistance((int)v);
            chunkDistanceValue.Text = ((int)v).ToString();
        };

        fogToggle.Toggled += value =>
        {
            SettingsManager.Instance?.SetFogEnabled(value);
        };

        fogDistanceSlider.ValueChanged += value =>
        {
            SettingsManager.Instance?.SetFogDistance((int)value);
            fogDistanceValue.Text = ((int)value).ToString();
        };

        volSlider.ValueChanged += v =>
        {
            SettingsManager.Instance?.SetMasterVolume((float)v);
            volValue.Text = ((int)(v * 100)).ToString() + "%";
        };

        fsToggle.Toggled += v =>
        {
            SettingsManager.Instance?.SetFullscreen(v);
        };

        statsToggle.Toggled += v =>
        {
            SettingsManager.Instance?.SetShowPlayerStats(v);
        };

        colorTextToggle.Toggled += v =>
        {
            SettingsManager.Instance?.SetUseColorText(v);
        };

        var scroll = new ScrollContainer();
        scroll.SizeFlagsVertical = Control.SizeFlags.ExpandFill;
        scroll.SizeFlagsHorizontal = Control.SizeFlags.ExpandFill;
        scroll.CustomMinimumSize = new Vector2(0f, 300f);
        vbox.SizeFlagsHorizontal = Control.SizeFlags.ExpandFill;
        scroll.AddChild(vbox);
        return scroll;
    }

    private void AddColorPickerRow(VBoxContainer parent, string labelText, Color current, Action<Color> onChanged)
    {
        var row = new HBoxContainer();
        row.AddThemeConstantOverride("separation", 12);

        var label = new BitmapFontLabel();
        label.PixelScale = 2;
        label.Text = labelText;
        label.CustomMinimumSize = new Vector2(180f, 0f);
        label.SizeFlagsHorizontal = Control.SizeFlags.ExpandFill;

        var picker = new ColorPickerButton
        {
            Color = current,
            CustomMinimumSize = new Vector2(52f, 30f),
            SizeFlagsHorizontal = Control.SizeFlags.ShrinkEnd
        };
        picker.ColorChanged += color => onChanged?.Invoke(color);

        row.AddChild(label);
        row.AddChild(new Control { SizeFlagsHorizontal = Control.SizeFlags.ExpandFill });
        row.AddChild(picker);
        parent.AddChild(row);
    }

    // ================================================================
    // SLIDER
    // ================================================================

    private (HSlider, BitmapFontLabel) AddSlider(
        VBoxContainer parent,
        string labelText,
        float current,
        float min,
        float max,
        float step)
    {
        var row = new HBoxContainer();
        row.AddThemeConstantOverride("separation", 10);

        var lbl = new BitmapFontLabel();
        lbl.PixelScale = 2;
        lbl.Text = labelText;
        lbl.CustomMinimumSize = new Vector2(180f, 0f);

        var slider = new HSlider();
        slider.MinValue = min;
        slider.MaxValue = max;
        slider.Step = step;
        slider.Value = current;

        slider.CustomMinimumSize = new Vector2(140f, 24f);
        slider.SizeFlagsHorizontal = Control.SizeFlags.ExpandFill;

        string FormatVal(float v) =>
            labelText == "Field of View"
                ? ((int)v).ToString()
                : labelText == "Master Volume"
                    ? ((int)(v * 100)).ToString() + "%"
                    : ((int)v).ToString();

        var valLbl = new BitmapFontLabel();
        valLbl.PixelScale = 2;
        valLbl.Text = FormatVal(current);
        valLbl.CustomMinimumSize = new Vector2(48f, 0f);
        valLbl.HorizontalAlignment = HorizontalAlignment.Right;

        var valEdit = new LineEdit();
        valEdit.CustomMinimumSize = new Vector2(48f, 0f);
        valEdit.Alignment = HorizontalAlignment.Right;
        valEdit.Visible = false;

        valLbl.GuiInput += (InputEvent ev) =>
        {
            if (ev is InputEventMouseButton mb &&
                mb.Pressed &&
                mb.ButtonIndex == MouseButton.Left)
            {
                valEdit.Text = slider.Value.ToString("F0");
                valLbl.Visible = false;
                valEdit.Visible = true;

                valEdit.GrabFocus();
                valEdit.SelectAll();
            }
        };

        valLbl.MouseFilter = Control.MouseFilterEnum.Stop;

        void CommitEdit()
        {
            if (float.TryParse(valEdit.Text, out float typed))
            {
                typed = Mathf.Clamp(typed, min, max);
                slider.Value = typed;
                valLbl.Text = FormatVal(typed);
            }

            valEdit.Visible = false;
            valLbl.Visible = true;
        }

        valEdit.TextSubmitted += _ => CommitEdit();
        valEdit.FocusExited += CommitEdit;

        row.AddChild(lbl);
        row.AddChild(slider);
        row.AddChild(valLbl);
        row.AddChild(valEdit);

        parent.AddChild(row);

        return (slider, valLbl);
    }

    // ================================================================
    // KEYBINDS TAB
    // ================================================================

    private Control BuildKeybindsTab()
    {
        var vbox = new VBoxContainer();
        vbox.AddThemeConstantOverride("separation", 8);

        _listenHint = new BitmapFontLabel();
        _listenHint.PixelScale = 2;
        _listenHint.Text = "";
        _listenHint.HorizontalAlignment = HorizontalAlignment.Center;
        _listenHint.AddThemeColorOverride(
            "font_color",
            new Color(1f, 0.8f, 0.3f));
        vbox.AddChild(_listenHint);

        var scroll = new ScrollContainer();
        scroll.CustomMinimumSize = new Vector2(0f, 260f);
        scroll.SizeFlagsVertical = Control.SizeFlags.ExpandFill;

        var list = new VBoxContainer();
        list.AddThemeConstantOverride("separation", 6);
        list.SizeFlagsHorizontal = Control.SizeFlags.ExpandFill;
        scroll.AddChild(list);
        vbox.AddChild(scroll);

        // Two editable columns: both keys activate the same game action.
        var header = new HBoxContainer();
        header.AddThemeConstantOverride("separation", 8);
        header.AddChild(new BitmapFontLabel
        {
            Text = "Action",
            PixelScale = 2,
            CustomMinimumSize = new Vector2(150f, 0f)
        });
        header.AddChild(new BitmapFontLabel
        {
            Text = "Primary",
            PixelScale = 2,
            HorizontalAlignment = HorizontalAlignment.Center,
            CustomMinimumSize = new Vector2(98f, 0f)
        });
        header.AddChild(new BitmapFontLabel
        {
            Text = "Bonus",
            PixelScale = 2,
            HorizontalAlignment = HorizontalAlignment.Center,
            CustomMinimumSize = new Vector2(98f, 0f)
        });
        header.AddChild(new Control { CustomMinimumSize = new Vector2(64f, 0f) });
        list.AddChild(header);

        foreach (var (action, label) in KeybindsManager.Rebindable)
        {
            var row = new HBoxContainer();
            row.AddThemeConstantOverride("separation", 8);

            var actionLabel = new BitmapFontLabel();
            actionLabel.PixelScale = 2;
            actionLabel.Text = label;
            actionLabel.CustomMinimumSize = new Vector2(150f, 0f);
            row.AddChild(actionLabel);

            var primaryButton = new BitmapFontButton();
            primaryButton.PixelScale = 2;
            primaryButton.CustomMinimumSize = new Vector2(98f, 0f);
            primaryButton.Text =
                KeybindsManager.Instance?.GetKeyLabel(action) ?? "—";
            primaryButton.Pressed += () =>
                BeginListening(action, false, primaryButton);
            row.AddChild(primaryButton);

            var secondaryButton = new BitmapFontButton();
            secondaryButton.PixelScale = 2;
            secondaryButton.CustomMinimumSize = new Vector2(98f, 0f);
            secondaryButton.Text =
                KeybindsManager.Instance?.GetSecondaryKeyLabel(action) ?? "—";
            secondaryButton.Pressed += () =>
                BeginListening(action, true, secondaryButton);
            row.AddChild(secondaryButton);

            _keybindButtons[action] = new KeybindButtonPair
            {
                Primary = primaryButton,
                Secondary = secondaryButton
            };

            var resetButton = new BitmapFontButton();
            resetButton.PixelScale = 2;
            resetButton.Text = "Reset";
            resetButton.CustomMinimumSize = new Vector2(64f, 0f);
            resetButton.Pressed += () =>
            {
                KeybindsManager.Instance?.ResetToDefault(action);
                RefreshKeyButtons();
            };
            row.AddChild(resetButton);

            list.AddChild(row);
        }

        var resetAllButton = MakeButton("Reset All to Default");
        resetAllButton.Pressed += () =>
        {
            KeybindsManager.Instance?.ResetAllToDefault();
            RefreshKeyButtons();
        };
        vbox.AddChild(resetAllButton);

        return vbox;
    }

    // ================================================================
    // KEY LISTENING
    // ================================================================

    private void BeginListening(
        string action,
        bool secondary,
        BitmapFontButton button)
    {
        CancelListening();

        _listeningAction = action;
        _listeningSecondary = secondary;

        button.Text = "Press a key...";
        _listenHint.Text = secondary
            ? "Press a key for the bonus binding — Esc to cancel."
            : "Press a key for the primary binding — Esc to cancel.";
    }

    private void CancelListening()
    {
        if (_listeningAction == null)
            return;

        _listeningAction = null;
        _listeningSecondary = false;
        _listenHint.Text = "";

        RefreshKeyButtons();
    }

    // Returns true only when Escape cancelled an active key rebind.
    // Otherwise PauseMenu uses Escape to return to its main pause screen.
    public bool HandleEscape()
    {
        if (_listeningAction == null)
            return false;

        CancelListening();
        return true;
    }

    private void RefreshKeyButtons()
    {
        foreach (var kvp in _keybindButtons)
        {
            kvp.Value.Primary.Text =
                KeybindsManager.Instance?.GetKeyLabel(kvp.Key) ?? "—";
            kvp.Value.Secondary.Text =
                KeybindsManager.Instance?.GetSecondaryKeyLabel(kvp.Key) ?? "—";
        }
    }

    // Catches the "next key press" while a rebind button is waiting for one.
    // Consumes the event so it never reaches gameplay or menu shortcuts.
    public override void _Input(InputEvent @event)
    {
        if (_listeningAction == null || !Visible)
            return;

        if (@event is InputEventKey key &&
            key.Pressed &&
            !key.Echo)
        {
            GetViewport().SetInputAsHandled();

            if (key.Keycode == Key.Escape)
            {
                CancelListening();
                return;
            }

            var action = _listeningAction;
            bool secondary = _listeningSecondary;

            _listeningAction = null;
            _listeningSecondary = false;
            _listenHint.Text = "";

            Key boundKey =
                key.PhysicalKeycode != Key.None
                    ? key.PhysicalKeycode
                    : key.Keycode;

            KeybindsManager.Instance?.Rebind(action, boundKey, secondary);

            RefreshKeyButtons();
        }
    }

    // ================================================================
    // BUTTON
    // ================================================================

    private Button MakeButton(string text)
    {
        var btn = new BitmapFontButton();
        btn.PixelScale = 2;

        btn.Text = text;
        btn.CustomMinimumSize = new Vector2(240f, 44f);

        btn.AddThemeFontSizeOverride("font_size", 16);

        return btn;
    }
}
