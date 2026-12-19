using Godot;
using System;
using System.Linq;
using System.Text.Json;

public partial class SurvivalProgression : Node
{
    private Inventory _inventory;

    public bool GotWoodUnlocked { get; private set; }
    public bool CraftieUnlocked { get; private set; }

    public const int ExperiencePerBar = 100;
    public int TotalExperience { get; private set; }
    public int ExperienceProgress => TotalExperience % ExperiencePerBar;

    public event Action ProgressChanged;

    private sealed class ProgressionSave
    {
        public ProgressionSave() { }

        public bool GotWoodUnlocked { get; set; }
        public bool CraftieUnlocked { get; set; }
        public int TotalExperience { get; set; }
    }

    public void Init(Inventory inventory)
    {
        _inventory = inventory;
        LoadProgress();
        if (_inventory != null)
            _inventory.OnInventoryChanged += CheckInventory;
        CheckInventory();
    }

    public void ResetProgress()
    {
        GotWoodUnlocked = false;
        CraftieUnlocked = false;
        TotalExperience = 0;
        SaveProgress();
        ProgressChanged?.Invoke();
        GD.Print("[Progression] Progress reset.");
    }

    public void AddExperience(int amount)
    {
        if (amount <= 0)
            return;

        TotalExperience = Mathf.Max(0, TotalExperience + amount);
        SaveProgress();
        ProgressChanged?.Invoke();
        GD.Print($"[Progression] +{amount} XP. Total={TotalExperience}, bar={ExperienceProgress}/{ExperiencePerBar}.");
    }

    public void CheckInventory()
    {
        if (GotWoodUnlocked || _inventory?.Slots == null)
            return;

        foreach (InventorySlot slot in _inventory.Slots)
        {
            if (slot == null || slot.IsEmpty || slot.Count <= 0)
                continue;

            if (IsWoodItem(slot.ItemId))
            {
                UnlockGotWood();
                return;
            }
        }
    }

    public void NotifyCrafted(string itemId)
    {
        if (!GotWoodUnlocked || CraftieUnlocked || string.IsNullOrWhiteSpace(itemId))
            return;

        string id = itemId.Trim().ToLowerInvariant();
        ItemResource item = ItemRegistry.Instance?.GetItem(itemId);
        bool isCrafter = id == "crafter" ||
                         string.Equals(item?.PlacesBlockId, "crafter", StringComparison.OrdinalIgnoreCase);

        if (isCrafter)
        {
            CraftieUnlocked = true;
            SaveProgress();
            ProgressChanged?.Invoke();
            GD.Print("[Progression] Unlocked: Craftie");
        }
    }

    private bool IsWoodItem(string itemId)
    {
        if (string.IsNullOrWhiteSpace(itemId))
            return false;

        string id = itemId.ToLowerInvariant();
        if (id.Contains("log") || id.Contains("wood"))
            return true;

        ItemResource item = ItemRegistry.Instance?.GetItem(itemId);
        if (!string.IsNullOrWhiteSpace(item?.DisplayName) &&
            (item.DisplayName.Contains("wood", StringComparison.OrdinalIgnoreCase) ||
             item.DisplayName.Contains("log", StringComparison.OrdinalIgnoreCase)))
            return true;

        if (!string.IsNullOrWhiteSpace(item?.PlacesBlockId) &&
            (item.PlacesBlockId.Contains("wood", StringComparison.OrdinalIgnoreCase) ||
             item.PlacesBlockId.Contains("log", StringComparison.OrdinalIgnoreCase)))
            return true;

        return item?.Tags != null && item.Tags.Any(tag =>
            !string.IsNullOrWhiteSpace(tag) &&
            (tag.Equals("wood", StringComparison.OrdinalIgnoreCase) ||
             tag.Equals("log", StringComparison.OrdinalIgnoreCase) ||
             tag.Equals("wooden", StringComparison.OrdinalIgnoreCase)));
    }

    private string GetSavePath()
    {
        string worldId = SaveManager.Instance?.ActiveWorldId ?? "";
        if (string.IsNullOrWhiteSpace(worldId))
            return "";
        return $"{SaveManager.WorldsRoot}{worldId}/progression.json";
    }

    private void LoadProgress()
    {
        string path = GetSavePath();
        if (string.IsNullOrEmpty(path) || !FileAccess.FileExists(path))
            return;

        try
        {
            using var file = FileAccess.Open(path, FileAccess.ModeFlags.Read);
            if (file == null)
                return;

            ProgressionSave data = JsonSerializer.Deserialize<ProgressionSave>(file.GetAsText());
            if (data == null)
                return;

            GotWoodUnlocked = data.GotWoodUnlocked;
            CraftieUnlocked = data.CraftieUnlocked;
            TotalExperience = Mathf.Max(0, data.TotalExperience);
        }
        catch (Exception e)
        {
            GD.PrintErr($"[Progression] Could not load progression: {e.Message}");
        }
    }

    public void SaveProgress()
    {
        string path = GetSavePath();
        if (string.IsNullOrEmpty(path))
            return;

        try
        {
            string directory = $"{SaveManager.WorldsRoot}{SaveManager.Instance.ActiveWorldId}/";
            DirAccess.MakeDirRecursiveAbsolute(directory);
            using var file = FileAccess.Open(path, FileAccess.ModeFlags.Write);
            if (file == null)
                return;

            file.StoreString(JsonSerializer.Serialize(new ProgressionSave
            {
                GotWoodUnlocked = GotWoodUnlocked,
                CraftieUnlocked = CraftieUnlocked,
                TotalExperience = TotalExperience
            }));
        }
        catch (Exception e)
        {
            GD.PrintErr($"[Progression] Could not save progression: {e.Message}");
        }
    }

    private void UnlockGotWood()
    {
        if (GotWoodUnlocked)
            return;

        GotWoodUnlocked = true;
        SaveProgress();
        ProgressChanged?.Invoke();
        GD.Print("[Progression] Unlocked: Got Wood");
    }
}
