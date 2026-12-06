using Godot;
using System;
using System.Text.Json;

public partial class PlayerWorldStats : Node
{
    public double BlocksWalked { get; private set; }
    public double CrouchSeconds { get; private set; }
    public long TimesCrouched { get; private set; }
    private bool _wasCrouching;
    public long BlocksBroken { get; private set; }
    public long BlocksPlaced { get; private set; }
    public double TimePlayedSeconds { get; private set; }
    public event Action StatsChanged;
    private double _saveTimer;
    private double _notifyTimer;
    private string _savePath = "";

    private sealed class StatsSave
    {
        public double BlocksWalked { get; set; }
        public double CrouchSeconds { get; set; }
        public long TimesCrouched { get; set; }
        public long BlocksBroken { get; set; }
        public long BlocksPlaced { get; set; }
        public double TimePlayedSeconds { get; set; }
    }

    public void Init()
    {
        string worldId = SaveManager.Instance?.ActiveWorldId ?? "";
        string characterId = SaveManager.Instance?.ActiveCharacterId ?? "";
        if (string.IsNullOrWhiteSpace(worldId) || string.IsNullOrWhiteSpace(characterId))
        {
            GD.PrintErr("[PlayerStats] Active world or character missing; stats are session-only.");
            return;
        }
        string folder = $"{SaveManager.WorldsRoot}{worldId}/players/{characterId}/";
        _savePath = folder + "stats.json";
        DirAccess.MakeDirRecursiveAbsolute(folder);
        Load();
    }

    public void RecordMovement(double distance, bool crouching, double delta)
    {
        if (distance > 0.0001) BlocksWalked += distance;
        if (crouching) CrouchSeconds += delta;
        if (crouching && !_wasCrouching) TimesCrouched++;
        _wasCrouching = crouching;
        StatsChanged?.Invoke();
    }

    public override void _Process(double delta)
    {
        TimePlayedSeconds += delta;
        _saveTimer += delta;
        _notifyTimer += delta;
        if (_saveTimer >= 10.0) { _saveTimer = 0; Save(); }
        if (_notifyTimer >= 1.0) { _notifyTimer = 0; StatsChanged?.Invoke(); }
    }

    public void RecordBlockBroken(long amount = 1)
    {
        if (amount <= 0) return;
        BlocksBroken += amount; StatsChanged?.Invoke();
    }

    public void RecordBlockPlaced(long amount = 1)
    {
        if (amount <= 0) return;
        BlocksPlaced += amount; StatsChanged?.Invoke();
    }

    public void Save()
    {
        if (string.IsNullOrEmpty(_savePath)) return;
        try
        {
            var data = new StatsSave
            {
                BlocksWalked = BlocksWalked, CrouchSeconds = CrouchSeconds, TimesCrouched = TimesCrouched,
                BlocksBroken = BlocksBroken, BlocksPlaced = BlocksPlaced,
                TimePlayedSeconds = TimePlayedSeconds
            };
            using var file = FileAccess.Open(_savePath, FileAccess.ModeFlags.Write);
            file?.StoreString(JsonSerializer.Serialize(data));
        }
        catch (Exception e) { GD.PrintErr($"[PlayerStats] Save failed: {e.Message}"); }
    }

    private void Load()
    {
        if (!FileAccess.FileExists(_savePath)) return;
        try
        {
            using var file = FileAccess.Open(_savePath, FileAccess.ModeFlags.Read);
            if (file == null) return;
            var data = JsonSerializer.Deserialize<StatsSave>(file.GetAsText());
            if (data == null) return;
            BlocksWalked = data.BlocksWalked; CrouchSeconds = data.CrouchSeconds; TimesCrouched = data.TimesCrouched;
            BlocksBroken = data.BlocksBroken; BlocksPlaced = data.BlocksPlaced;
            TimePlayedSeconds = data.TimePlayedSeconds;
        }
        catch (Exception e) { GD.PrintErr($"[PlayerStats] Load failed: {e.Message}"); }
    }

    public override void _ExitTree() => Save();
}
