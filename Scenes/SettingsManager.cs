using Godot;
using System;

// SettingsManager — autoload singleton (add to Project > Autoloads as "SettingsManager")
// Persists settings to user://settings.json and provides a central place to read/write them.
// All other code reads from SettingsManager.Instance rather than storing settings locally.

public partial class SettingsManager : Node
{
    public static SettingsManager Instance { get; private set; }

    // ── Settings values ──────────────────────────────────────────────────────

    // Stored as 0-100 slider value; converted to actual multiplier in PlayerCamera
    public float MouseSensitivity { get; private set; } = 50f;

    public float Fov { get; private set; } = 75f;

    // Horizontal view distance, measured in 16-block chunks.
    public int RenderDistance { get; private set; } = 12;
    public bool FogEnabled { get; private set; } = false;
    public int FogDistance { get; private set; } = 8;

    public float MasterVolume { get; private set; } = 1.0f; // 0.0 - 1.0

    public bool Fullscreen { get; private set; } = false;

    // Player HUD
    // When true, HP / Mana / Stamina remain visible instead of fading when full.
    public bool ShowPlayerStats { get; private set; } = true;
    public bool UseBitmapFont { get; private set; } = true;
    public bool UseCapitalLetters { get; private set; } = true;
    public bool UseColorText { get; private set; } = true;

    public Color ChatFeedbackTextColor { get; private set; } = Colors.Black;
    public Color HoverTextColor { get; private set; } = Colors.Black;
    public Color CalendarTextColor { get; private set; } = Colors.Black;

    // Accessibility: allow players to use the standard readable UI font.


    // Admin — unlocked by typing /admin <password> in chat
    public bool IsAdmin { get; private set; } = false;

    private const string AdminPassword = "box";

    private const string SavePath = "user://settings.json";

    // Fired whenever any setting changes so UI can update itself
    public event Action OnSettingsChanged;

    public override void _Ready()
    {
        Instance = this;

        Load();
        ApplyAll();
    }

    // ── Setters ──────────────────────────────────────────────────────────────

    public void SetMouseSensitivity(float value)
    {
        MouseSensitivity = Mathf.Clamp(value, 0f, 100f);

        Save();
        OnSettingsChanged?.Invoke();
    }

    public void SetRenderDistance(int value)
    {
        RenderDistance = Mathf.Clamp(value, 4, 20);
        ApplyRenderDistance();
        ApplyFog();
        Save();
        OnSettingsChanged?.Invoke();
    }

    public void SetFogEnabled(bool value)
    {
        FogEnabled = value;
        ApplyFog();
        Save();
        OnSettingsChanged?.Invoke();
    }

    public void SetFogDistance(int value)
    {
        FogDistance = Mathf.Clamp(value, 2, 20);
        ApplyFog();
        Save();
        OnSettingsChanged?.Invoke();
    }

    public void SetFov(float value)
    {
        Fov = Mathf.Clamp(value, 50f, 120f);

        ApplyFov();

        Save();
        OnSettingsChanged?.Invoke();
    }

    public void SetMasterVolume(float value)
    {
        MasterVolume = Mathf.Clamp(value, 0f, 1f);

        ApplyVolume();

        Save();
        OnSettingsChanged?.Invoke();
    }

    public void SetFullscreen(bool value)
    {
        Fullscreen = value;

        ApplyFullscreen();

        Save();
        OnSettingsChanged?.Invoke();
    }

    public void SetShowPlayerStats(bool value)
    {
        ShowPlayerStats = value;

        Save();
        OnSettingsChanged?.Invoke();
    }

    public void SetUseBitmapFont(bool value)
    {
        UseBitmapFont = value;
        Save();
        OnSettingsChanged?.Invoke();
    }

    public void SetUseCapitalLetters(bool value)
    {
        UseCapitalLetters = value;
        Save();
        OnSettingsChanged?.Invoke();
    }

    public void SetUseColorText(bool value)
    {
        UseColorText = value;
        Save();
        OnSettingsChanged?.Invoke();
    }

    public void SetChatFeedbackTextColor(Color value)
    {
        ChatFeedbackTextColor = value;
        Save();
        OnSettingsChanged?.Invoke();
    }

    public void SetHoverTextColor(Color value)
    {
        HoverTextColor = value;
        Save();
        OnSettingsChanged?.Invoke();
    }

    public void SetCalendarTextColor(Color value)
    {
        CalendarTextColor = value;
        Save();
        OnSettingsChanged?.Invoke();
    }

    public bool TryUnlockAdmin(string password)
    {
        if (password == AdminPassword)
        {
            IsAdmin = true;
            GD.Print("Admin unlocked.");
            return true;
        }

        GD.Print("Wrong admin password.");
        return false;
    }

    public void RevokeAdmin()
    {
        IsAdmin = false;
    }

    // ── Apply to engine ──────────────────────────────────────────────────────

    private void ApplyAll()
    {
        ApplyFov();
        ApplyRenderDistance();
        ApplyFog();
        ApplyVolume();
        ApplyFullscreen();
    }

    private void ApplyRenderDistance()
    {
        // If a world is already running, update its chunk window immediately.
        ChunkManager.Instance?.SetRenderDistance(RenderDistance);
    }

    private void ApplyFog()
    {
        DayNightCycle.Instance?.ApplyFogSettings(FogEnabled, FogDistance);
    }

    private void ApplyFov()
    {
        // Find PlayerCamera and call RefreshFov so it updates immediately
        var playerCam = GetTree().Root.FindChild("PlayerCamera", true, false) as PlayerCamera;
        playerCam?.RefreshFov();
    }

    private void ApplyVolume()
    {
        // Convert linear 0-1 to dB for Godot's audio bus
        float db = MasterVolume > 0f
            ? 20f * Mathf.Log(MasterVolume) / Mathf.Log(10f)
            : -80f;

        AudioServer.SetBusVolumeDb(
            AudioServer.GetBusIndex("Master"),
            db);
    }

    private void ApplyFullscreen()
    {
        DisplayServer.WindowSetMode(
            Fullscreen
                ? DisplayServer.WindowMode.Fullscreen
                : DisplayServer.WindowMode.Windowed);
    }

    // ── Save / Load ──────────────────────────────────────────────────────────

    public void Save()
    {
        var data = new Godot.Collections.Dictionary
        {
            ["mouse_sensitivity"] = MouseSensitivity,
            ["fov"]               = Fov,
            ["render_distance"]   = RenderDistance,
            ["fog_enabled"]       = FogEnabled,
            ["fog_distance"]      = FogDistance,
            ["master_volume"]     = MasterVolume,
            ["fullscreen"]        = Fullscreen,
            ["show_player_stats"] = ShowPlayerStats,
            ["use_bitmap_font"] = UseBitmapFont,
            ["use_capital_letters"] = UseCapitalLetters,
            ["use_color_text"] = UseColorText,
            ["chat_feedback_text_color"] = ChatFeedbackTextColor.ToHtml(),
            ["hover_text_color"] = HoverTextColor.ToHtml(),
            ["calendar_text_color"] = CalendarTextColor.ToHtml()
        };

        using var file = FileAccess.Open(
            SavePath,
            FileAccess.ModeFlags.Write);

        if (file == null)
        {
            GD.PrintErr("SettingsManager: could not write settings");
            return;
        }

        file.StoreString(Json.Stringify(data));

        GD.Print("Settings saved.");
    }

    public void Load()
    {
        if (!FileAccess.FileExists(SavePath))
            return;

        using var file = FileAccess.Open(
            SavePath,
            FileAccess.ModeFlags.Read);

        if (file == null)
            return;

        var parsed = Json.ParseString(file.GetAsText()).AsGodotDictionary();

        if (parsed == null)
            return;

        if (parsed.ContainsKey("mouse_sensitivity"))
            MouseSensitivity = (float)parsed["mouse_sensitivity"];

        if (parsed.ContainsKey("fov"))
            Fov = (float)parsed["fov"];

        // Older settings files default to the new 12-chunk view distance.
        if (parsed.ContainsKey("render_distance"))
            RenderDistance = Mathf.Clamp((int)parsed["render_distance"], 4, 20);

        if (parsed.ContainsKey("fog_enabled"))
            FogEnabled = (bool)parsed["fog_enabled"];
        if (parsed.ContainsKey("fog_distance"))
            FogDistance = Mathf.Clamp((int)parsed["fog_distance"], 2, 20);

        if (parsed.ContainsKey("master_volume"))
            MasterVolume = (float)parsed["master_volume"];

        if (parsed.ContainsKey("fullscreen"))
            Fullscreen = (bool)parsed["fullscreen"];

        // Older settings files won't have this entry.
        // In that case the default remains true.
        if (parsed.ContainsKey("show_player_stats"))
            ShowPlayerStats = (bool)parsed["show_player_stats"];

        if (parsed.ContainsKey("use_bitmap_font"))
            UseBitmapFont = (bool)parsed["use_bitmap_font"];

        // Older settings files default to capital letters being enabled.
        if (parsed.ContainsKey("use_capital_letters"))
            UseCapitalLetters = (bool)parsed["use_capital_letters"];

        // Older settings files default to colorized item text being enabled.
        if (parsed.ContainsKey("use_color_text"))
            UseColorText = (bool)parsed["use_color_text"];

        if (parsed.ContainsKey("chat_feedback_text_color"))
            ChatFeedbackTextColor = Color.FromHtml(parsed["chat_feedback_text_color"].AsString());
        if (parsed.ContainsKey("hover_text_color"))
            HoverTextColor = Color.FromHtml(parsed["hover_text_color"].AsString());
        if (parsed.ContainsKey("calendar_text_color"))
            CalendarTextColor = Color.FromHtml(parsed["calendar_text_color"].AsString());

        GD.Print("Settings loaded.");
    }
}