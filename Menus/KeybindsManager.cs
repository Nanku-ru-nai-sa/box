using Godot;
using System;
using System.Collections.Generic;

public partial class KeybindsManager : Node
{
    public static KeybindsManager Instance { get; private set; }

    // Primary and secondary keys both trigger the same InputMap action.
    public static readonly (string Action, string Label)[] Rebindable =
    {
        ("move_forward", "Move Forward"),
        ("move_back", "Move Back"),
        ("move_left", "Move Left"),
        ("move_right", "Move Right"),

        ("jump", "Jump"),
        ("sprint", "Sprint"),
        ("crouch", "Crouch"),
        ("toggle_sneak", "Toggle Sneak"),
        ("slide", "Slide"),

        ("interact", "Interact / Use"),
        ("toggle_inventory", "Inventory"),
        ("drop_item", "Drop Item"),
        ("open_chat", "Chat"),
        ("toggle_creative_menu", "Creative Menu"),
        ("cycle_gamemode", "Cycle Gamemode"),
        ("pause_menu", "Pause Menu"),

        ("toggle_hud", "Toggle HUD"),
        ("toggle_calendar", "Calendar"),
        ("toggle_fog", "Classic Fog"),
        ("toggle_camera_mode", "Camera Mode"),
        ("take_screenshot", "Screenshot"),
        ("quick_save", "Quick Save"),

        ("open_debug_menu", "Debug Menu"),
        ("debug_advance_day", "Debug: Advance Day"),
        ("debug_toggle_season_lock", "Debug: Season Lock"),
        ("debug_advance_hour", "Debug: Advance Hour"),
        ("toggle_model_tuner", "Held Model Tuner"),

        ("hotbar_1", "Hotbar Slot 1"),
        ("hotbar_2", "Hotbar Slot 2"),
        ("hotbar_3", "Hotbar Slot 3"),
        ("hotbar_4", "Hotbar Slot 4"),
        ("hotbar_5", "Hotbar Slot 5"),
        ("hotbar_6", "Hotbar Slot 6"),
        ("hotbar_7", "Hotbar Slot 7"),
        ("hotbar_8", "Hotbar Slot 8"),
        ("hotbar_9", "Hotbar Slot 9"),
        ("hotbar_10", "Hotbar Slot 10"),
        ("hotbar_11", "Hotbar Slot 11"),
        ("hotbar_12", "Hotbar Slot 12")
    };

    private readonly Dictionary<string, Key> _defaults = new()
    {
        ["move_forward"] = Key.W,
        ["move_back"] = Key.S,
        ["move_left"] = Key.A,
        ["move_right"] = Key.D,

        ["jump"] = Key.Space,
        ["sprint"] = Key.Z,
        ["crouch"] = Key.Shift,
        ["toggle_sneak"] = Key.None,
        ["slide"] = Key.C,

        ["interact"] = Key.E,
        ["toggle_inventory"] = Key.Tab,
        ["drop_item"] = Key.Q,
        ["open_chat"] = Key.T,
        ["toggle_creative_menu"] = Key.V,
        ["cycle_gamemode"] = Key.F4,
        ["pause_menu"] = Key.Escape,

        ["toggle_hud"] = Key.F1,
        ["toggle_calendar"] = Key.O,
        ["toggle_fog"] = Key.G,
        ["toggle_camera_mode"] = Key.F3,
        ["take_screenshot"] = Key.F2,
        ["quick_save"] = Key.F5,

        ["open_debug_menu"] = Key.F6,
        ["debug_advance_day"] = Key.F7,
        ["debug_toggle_season_lock"] = Key.F9,
        ["debug_advance_hour"] = Key.F10,
        ["toggle_model_tuner"] = Key.J,

        ["hotbar_1"] = Key.Key1,
        ["hotbar_2"] = Key.Key2,
        ["hotbar_3"] = Key.Key3,
        ["hotbar_4"] = Key.Key4,
        ["hotbar_5"] = Key.Key5,
        ["hotbar_6"] = Key.Key6,
        ["hotbar_7"] = Key.Key7,
        ["hotbar_8"] = Key.Key8,
        ["hotbar_9"] = Key.Key9,
        ["hotbar_10"] = Key.Key0,
        ["hotbar_11"] = Key.Minus,
        ["hotbar_12"] = Key.Equal
    };

    private readonly Dictionary<string, Key> _secondaryDefaults = new()
    {
        // E remains the contextual interaction key and also opens Inventory
        // when no nearby interaction takes priority, alongside the primary Tab.
        ["toggle_inventory"] = Key.E
    };

    private readonly Dictionary<string, Key> _current = new();
    private readonly Dictionary<string, Key> _secondary = new();

    private const string SavePath = "user://keybinds.json";

    public event Action OnKeybindsChanged;

    public override void _Ready()
    {
        Instance = this;

        foreach (var (action, _) in Rebindable)
        {
            if (!InputMap.HasAction(action))
            {
                InputMap.AddAction(action);
                continue;
            }

            // Preserve project.godot defaults for existing actions. Secondary
            // bindings are independently saved and do not overwrite these.
            var events = InputMap.ActionGetEvents(action);
            foreach (InputEvent inputEvent in events)
            {
                if (inputEvent is not InputEventKey existing)
                    continue;

                Key key = existing.PhysicalKeycode != Key.None
                    ? existing.PhysicalKeycode
                    : existing.Keycode;
                if (key != Key.None)
                {
                    _defaults[action] = key;
                    break;
                }
            }
        }

        LoadAndApply();
        GD.Print("[KeybindsManager] Primary and secondary keybinds loaded.");
    }

    public Key GetKey(string action) =>
        _current.TryGetValue(action, out Key key) ? key : Key.None;

    public Key GetSecondaryKey(string action) =>
        _secondary.TryGetValue(action, out Key key) ? key : Key.None;

    public string GetKeyLabel(string action) => FormatKeyLabel(GetKey(action));
    public string GetSecondaryKeyLabel(string action) => FormatKeyLabel(GetSecondaryKey(action));

    public string GetCombinedKeyLabel(string action)
    {
        string primary = GetKeyLabel(action);
        string secondary = GetSecondaryKeyLabel(action);

        if (primary == "—")
            return secondary;
        if (secondary == "—")
            return primary;

        return primary + " / " + secondary;
    }

    public static string FormatKeyLabel(Key key) =>
        key == Key.None ? "—" : OS.GetKeycodeString(key);

    public bool IsBoundKey(string action, InputEventKey keyEvent)
    {
        if (keyEvent == null)
            return false;

        return IsBoundKey(action, keyEvent.Keycode) ||
               IsBoundKey(action, keyEvent.PhysicalKeycode);
    }

    public bool IsBoundKey(string action, Key key)
    {
        if (key == Key.None)
            return false;

        return GetKey(action) == key || GetSecondaryKey(action) == key;
    }

    public int GetHotbarSlotForKey(InputEventKey keyEvent)
    {
        if (keyEvent == null)
            return -1;

        for (int slot = 0; slot < 12; slot++)
        {
            string action = "hotbar_" + (slot + 1);
            if (IsBoundKey(action, keyEvent))
                return slot;
        }

        return -1;
    }

    public void Rebind(string action, Key key, bool secondary = false)
    {
        if (!_defaults.ContainsKey(action))
            return;

        Key primary = GetKey(action);
        Key bonus = GetSecondaryKey(action);

        if (secondary)
        {
            // One action should not contain the same key twice.
            if (key != Key.None && key == primary)
                key = Key.None;
            bonus = key;
        }
        else
        {
            if (key != Key.None && key == bonus)
                bonus = Key.None;
            primary = key;
        }

        // Keep the familiar no-duplicate-key behavior across actions, except
        // for E's intentional contextual sharing between Interact and the
        // Inventory bonus binding. A key can be bound in either column.
        if (key != Key.None)
        {
            foreach (string otherAction in new List<string>(_current.Keys))
            {
                if (otherAction == action ||
                    CanShareDefaultInteractionKey(action, otherAction, key))
                    continue;

                Key otherPrimary = GetKey(otherAction);
                Key otherSecondary = GetSecondaryKey(otherAction);
                bool changed = false;

                if (otherPrimary == key)
                {
                    otherPrimary = Key.None;
                    changed = true;
                }
                if (otherSecondary == key)
                {
                    otherSecondary = Key.None;
                    changed = true;
                }

                if (changed)
                    SetAction(otherAction, otherPrimary, otherSecondary);
            }
        }

        SetAction(action, primary, bonus);
        Save();
        OnKeybindsChanged?.Invoke();
    }

    private static bool CanShareDefaultInteractionKey(
        string actionA,
        string actionB,
        Key key)
    {
        return key == Key.E &&
            ((actionA == "interact" && actionB == "toggle_inventory") ||
             (actionA == "toggle_inventory" && actionB == "interact"));
    }

    public void ResetToDefault(string action)
    {
        if (!_defaults.TryGetValue(action, out Key primary))
            return;

        Key secondary = _secondaryDefaults.TryGetValue(action, out Key bonus)
            ? bonus
            : Key.None;

        ApplyRebindWithoutSaving(action, primary, secondary);
        Save();
        OnKeybindsChanged?.Invoke();
    }

    private void ApplyRebindWithoutSaving(
        string action,
        Key primary,
        Key secondary)
    {
        foreach (string otherAction in new List<string>(_current.Keys))
        {
            if (otherAction == action)
                continue;

            Key otherPrimary = GetKey(otherAction);
            Key otherSecondary = GetSecondaryKey(otherAction);
            bool changed = false;

            foreach (Key key in new[] { primary, secondary })
            {
                if (key == Key.None ||
                    CanShareDefaultInteractionKey(action, otherAction, key))
                    continue;

                if (otherPrimary == key)
                {
                    otherPrimary = Key.None;
                    changed = true;
                }
                if (otherSecondary == key)
                {
                    otherSecondary = Key.None;
                    changed = true;
                }
            }

            if (changed)
                SetAction(otherAction, otherPrimary, otherSecondary);
        }

        SetAction(action, primary, secondary);
    }

    public void ResetAllToDefault()
    {
        foreach (var (action, _) in Rebindable)
        {
            if (!_defaults.TryGetValue(action, out Key primary))
                continue;

            Key secondary = _secondaryDefaults.TryGetValue(action, out Key bonus)
                ? bonus
                : Key.None;
            SetAction(action, primary, secondary);
        }

        Save();
        OnKeybindsChanged?.Invoke();
    }

    private void SetAction(string action, Key primary, Key secondary)
    {
        _current[action] = primary;
        _secondary[action] = secondary;

        if (!InputMap.HasAction(action))
            InputMap.AddAction(action);

        InputMap.ActionEraseEvents(action);
        AddKeyEvent(action, primary);
        if (secondary != primary)
            AddKeyEvent(action, secondary);
    }

    private static void AddKeyEvent(string action, Key key)
    {
        if (key == Key.None)
            return;

        // Godot distinguishes left/right modifier keys by InputEventKey.Location.
        // A single Shift binding should continue to accept both sides, matching
        // the two separate Shift events that the project originally defined.
        if (key == Key.Shift || key == Key.Ctrl ||
            key == Key.Alt || key == Key.Meta)
        {
            AddKeyEvent(action, key, KeyLocation.Left);
            AddKeyEvent(action, key, KeyLocation.Right);
            return;
        }

        InputMap.ActionAddEvent(action, new InputEventKey
        {
            Keycode = key,
            PhysicalKeycode = key
        });
    }

    private static void AddKeyEvent(
        string action,
        Key key,
        KeyLocation location)
    {
        InputMap.ActionAddEvent(action, new InputEventKey
        {
            Keycode = key,
            PhysicalKeycode = key,
            Location = location
        });
    }

    private void Save()
    {
        var data = new Godot.Collections.Dictionary();

        foreach (var (action, _) in Rebindable)
        {
            var savedKeys = new Godot.Collections.Array
            {
                (int)GetKey(action),
                (int)GetSecondaryKey(action)
            };
            data[action] = savedKeys;
        }

        using var file = FileAccess.Open(SavePath, FileAccess.ModeFlags.Write);
        if (file == null)
        {
            GD.PrintErr("[KeybindsManager] Could not save keybinds.");
            return;
        }

        file.StoreString(Json.Stringify(data));
    }

    private void LoadAndApply()
    {
        Godot.Collections.Dictionary parsed = null;
        if (FileAccess.FileExists(SavePath))
        {
            using var file = FileAccess.Open(SavePath, FileAccess.ModeFlags.Read);
            if (file != null)
            {
                Variant value = Json.ParseString(file.GetAsText());
                if (value.VariantType == Variant.Type.Dictionary)
                    parsed = value.AsGodotDictionary();
            }
        }

        foreach (var (action, _) in Rebindable)
        {
            if (!_defaults.TryGetValue(action, out Key defaultPrimary))
                continue;

            Key primary = defaultPrimary;
            Key secondary = _secondaryDefaults.TryGetValue(action, out Key defaultSecondary)
                ? defaultSecondary
                : Key.None;

            // Older saves stored a single integer per action. Keep that key as
            // the primary and apply the new secondary default where one exists.
            if (parsed != null && parsed.ContainsKey(action))
            {
                Variant saved = parsed[action];
                if (saved.VariantType == Variant.Type.Array)
                {
                    Godot.Collections.Array pair = saved.AsGodotArray();
                    if (pair.Count > 0)
                        primary = (Key)(int)pair[0];
                    if (pair.Count > 1)
                        secondary = (Key)(int)pair[1];
                }
                else if (saved.VariantType == Variant.Type.Int)
                {
                    primary = (Key)(int)saved;
                }
            }

            if (primary != Key.None && primary == secondary)
                secondary = Key.None;

            SetAction(action, primary, secondary);
        }
    }
}
