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
    public int Level { get; private set; } = 1;
    // Level 1 -> 2 costs 100 XP, level 2 -> 3 costs 200, then 300, and so on.
    public int ExperienceToNextLevel => Mathf.Max(ExperiencePerBar, Level * ExperiencePerBar);
    public int ExperienceProgress => Mathf.Max(0, TotalExperience - ExperienceForLevel(Level));
    public int HealthPips { get; private set; }
    public int ManaPips { get; private set; }
    public int StaminaPips { get; private set; }
    public int PendingStatChoices { get; private set; }

    public event Action ProgressChanged;
    public event Action<int> LevelReached;
    public event Action AllocationsReset;

    private sealed class ProgressionSave
    {
        public ProgressionSave() { }

        public bool GotWoodUnlocked { get; set; }
        public bool CraftieUnlocked { get; set; }
        public int TotalExperience { get; set; }
        public int Level { get; set; } = 1;
        public int HealthPips { get; set; }
        public int ManaPips { get; set; }
        public int StaminaPips { get; set; }
        public int PendingStatChoices { get; set; }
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
        Level = 1;
        HealthPips = ManaPips = StaminaPips = PendingStatChoices = 0;
        AllocationsReset?.Invoke();
        SaveProgress();
        ProgressChanged?.Invoke();
        GD.Print("[Progression] Progress reset.");
    }

    public bool TrySpendExperience(int amount)
    {
        if (amount < 0 || amount > TotalExperience) return false;
        TotalExperience -= amount;
        Level = GetLevelForExperience(TotalExperience);
        SaveProgress();
        ProgressChanged?.Invoke();
        return true;
    }

    public void AddExperience(int amount)
    {
        if (amount <= 0)
            return;

        int previousLevel = Level;
        long newTotal = (long)TotalExperience + amount;
        TotalExperience = (int)Math.Min((long)int.MaxValue, newTotal);
        Level = GetLevelForExperience(TotalExperience);

        int levelsGained = Mathf.Max(0, Level - previousLevel);
        PendingStatChoices += levelsGained;

        SaveProgress();
        ProgressChanged?.Invoke();

        for (int reached = previousLevel + 1; reached <= Level; reached++)
            LevelReached?.Invoke(reached);

        GD.Print($"[Progression] +{amount} XP. Total={TotalExperience}, Level={Level}, bar={ExperienceProgress}/{ExperienceToNextLevel}.");
    }

    public void CheckInventory()
    {
        if (_inventory?.Slots == null)
            return;

        foreach (InventorySlot slot in _inventory.Slots)
        {
            if (slot == null || slot.IsEmpty || slot.Count <= 0)
                continue;

            if (IsWoodItem(slot.ItemId))
            {
                RecordCharacterMilestone("Got Wood");
                UnlockGotWood();
                return;
            }
        }
    }

    public void NotifyCrafted(string itemId)
    {
        if (!GotWoodUnlocked || string.IsNullOrWhiteSpace(itemId))
            return;

        string id = itemId.Trim().ToLowerInvariant();
        ItemResource item = ItemRegistry.Instance?.GetItem(itemId);
        bool isCrafter = id == "crafter" ||
                         string.Equals(item?.PlacesBlockId, "crafter", StringComparison.OrdinalIgnoreCase);

        if (isCrafter)
        {
            RecordCharacterMilestone("Craftie");
            if (!CraftieUnlocked)
            {
                CraftieUnlocked = true;
                SaveProgress();
                ProgressChanged?.Invoke();
                GD.Print("[Progression] Unlocked: Craftie");
            }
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
            // Total XP is authoritative and remains compatible with older saves.
            Level = GetLevelForExperience(TotalExperience);
            HealthPips = Mathf.Max(0, data.HealthPips);
            ManaPips = Mathf.Max(0, data.ManaPips);
            StaminaPips = Mathf.Max(0, data.StaminaPips);
            PendingStatChoices = Mathf.Max(0, data.PendingStatChoices);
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
                TotalExperience = TotalExperience,
                Level = Level,
                HealthPips = HealthPips,
                ManaPips = ManaPips,
                StaminaPips = StaminaPips,
                PendingStatChoices = PendingStatChoices
            }));
        }
        catch (Exception e)
        {
            GD.PrintErr($"[Progression] Could not save progression: {e.Message}");
        }
    }

    private static int ExperienceForLevel(int level)
    {
        long nextLevel = Math.Max(1, level);
        long priorLevels = nextLevel - 1;
        long total = (long)ExperiencePerBar * priorLevels * nextLevel / 2;
        return (int)Math.Min((long)int.MaxValue, total);
    }

    private static int GetLevelForExperience(int experience)
    {
        int level = 1;
        while (level < 10000 && experience >= ExperienceForLevel(level + 1))
            level++;
        return level;
    }

    public void SetLevel(int level)
    {
        int targetLevel = Mathf.Clamp(level, 1, 10000);
        Level = targetLevel;
        TotalExperience = ExperienceForLevel(targetLevel);

        HealthPips = ManaPips = StaminaPips = 0;
        PendingStatChoices = Mathf.Max(0, targetLevel - 1);

        AllocationsReset?.Invoke();
        SaveProgress();
        ProgressChanged?.Invoke();
    }

    public void ClearLevel() => SetLevel(1);

    // Death removes one pip from the stat with the largest allocation count.
    // Allocations never fall below the original three pips per stat.
    public bool RemoveHighestAllocatedPip(out PlayerStats.StatType stat)
    {
        int highest = Math.Max(HealthPips, Math.Max(ManaPips, StaminaPips));
        if (highest <= 0)
        {
            stat = PlayerStats.StatType.Health;
            return false;
        }

        // Stable tie order: HP, then MP, then SP.
        if (HealthPips == highest)
        {
            stat = PlayerStats.StatType.Health;
            HealthPips--;
        }
        else if (ManaPips == highest)
        {
            stat = PlayerStats.StatType.Mana;
            ManaPips--;
        }
        else
        {
            stat = PlayerStats.StatType.Stamina;
            StaminaPips--;
        }

        SaveProgress();
        ProgressChanged?.Invoke();
        return true;
    }

    public bool CompleteStatChoice(PlayerStats.StatType stat)
    {
        if (PendingStatChoices <= 0)
            return false;

        switch (stat)
        {
            case PlayerStats.StatType.Health: HealthPips++; break;
            case PlayerStats.StatType.Mana: ManaPips++; break;
            case PlayerStats.StatType.Stamina: StaminaPips++; break;
            default: return false;
        }

        PendingStatChoices--;
        SaveProgress();
        ProgressChanged?.Invoke();
        return true;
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

    private void RecordCharacterMilestone(string milestone)
    {
        string characterId = SaveManager.Instance?.ActiveCharacterId ?? "";
        if (string.IsNullOrWhiteSpace(characterId))
            return;

        CharacterMeta character = SaveManager.Instance.LoadCharacterMeta(characterId);
        if (character == null)
            return;

        character.CompletedProgressionMilestones ??= new System.Collections.Generic.List<string>();
        if (character.CompletedProgressionMilestones.Contains(milestone, StringComparer.OrdinalIgnoreCase))
            return;

        character.CompletedProgressionMilestones.Add(milestone);
        SaveManager.Instance.SaveCharacterMeta(character);
    }
}
