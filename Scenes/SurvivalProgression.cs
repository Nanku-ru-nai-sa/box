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
    public int PendingStatChoices => ExperienceProgress >= ExperienceToNextLevel ? 1 : 0;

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
        HealthPips = ManaPips = StaminaPips = 0;
        AllocationsReset?.Invoke();
        SaveProgress();
        ProgressChanged?.Invoke();
        GD.Print("[Progression] Progress reset.");
    }

    public bool TrySpendExperience(int amount)
    {
        if (amount < 0 || amount > ExperienceProgress) return false;
        TotalExperience -= amount;
        SaveProgress();
        ProgressChanged?.Invoke();
        return true;
    }

    public void AddExperience(int amount)
    {
        if (amount <= 0)
            return;

        long newTotal = (long)TotalExperience + amount;
        TotalExperience = (int)Math.Min((long)int.MaxValue, newTotal);

        SaveProgress();
        ProgressChanged?.Invoke();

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
        string characterId = SaveManager.Instance?.ActiveCharacterId ?? "";
        if (string.IsNullOrWhiteSpace(characterId))
            return "";
        return $"{SaveManager.CharactersRoot}{characterId}/progression.json";
    }

    private string GetLegacyWorldSavePath()
    {
        string worldId = SaveManager.Instance?.ActiveWorldId ?? "";
        if (string.IsNullOrWhiteSpace(worldId))
            return "";
        return $"{SaveManager.WorldsRoot}{worldId}/progression.json";
    }

    private string GetLegacyMigrationMarkerPath()
    {
        string worldId = SaveManager.Instance?.ActiveWorldId ?? "";
        if (string.IsNullOrWhiteSpace(worldId))
            return "";
        return $"{SaveManager.WorldsRoot}{worldId}/progression_migrated_to_character.txt";
    }

    private void LoadProgress()
    {
        string characterPath = GetSavePath();
        if (string.IsNullOrEmpty(characterPath))
            return;

        bool migrateLegacyWorldProgress = false;
        string path = characterPath;

        // Existing worlds used one shared progression.json. Import it once
        // into the first active character only, then leave the old file as a
        // backup. The marker prevents later characters from inheriting the
        // same world-wide XP/levels.
        if (!FileAccess.FileExists(characterPath))
        {
            string legacyPath = GetLegacyWorldSavePath();
            string markerPath = GetLegacyMigrationMarkerPath();
            if (!string.IsNullOrEmpty(legacyPath) &&
                !string.IsNullOrEmpty(markerPath) &&
                !FileAccess.FileExists(markerPath) &&
                FileAccess.FileExists(legacyPath))
            {
                path = legacyPath;
                migrateLegacyWorldProgress = true;
            }
            else
            {
                return;
            }
        }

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
            Level = Math.Max(1, Math.Min(data.Level, GetLevelForExperience(TotalExperience)));
            HealthPips = Mathf.Max(0, data.HealthPips);
            ManaPips = Mathf.Max(0, data.ManaPips);
            StaminaPips = Mathf.Max(0, data.StaminaPips);

            if (migrateLegacyWorldProgress)
            {
                SaveProgress();
                string markerPath = GetLegacyMigrationMarkerPath();
                if (!string.IsNullOrEmpty(markerPath) && FileAccess.FileExists(characterPath))
                {
                    using var marker = FileAccess.Open(markerPath, FileAccess.ModeFlags.Write);
                    marker?.StoreString(SaveManager.Instance?.ActiveCharacterId ?? "");
                    GD.Print("[Progression] Migrated legacy world progression to the active character.");
                }
            }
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
            string directory = $"{SaveManager.CharactersRoot}{SaveManager.Instance.ActiveCharacterId}/";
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

        AllocationsReset?.Invoke();
        SaveProgress();
        ProgressChanged?.Invoke();
    }

    public void ClearLevel() => SetLevel(1);

    // Death removes one random extra pip, choosing among stat types that
    // currently have an allocation above the three starting pips.
    public bool RemoveRandomAllocatedPip(out PlayerStats.StatType stat)
    {
        int eligible = (HealthPips > 0 ? 1 : 0) +
                       (ManaPips > 0 ? 1 : 0) +
                       (StaminaPips > 0 ? 1 : 0);
        if (eligible <= 0)
        {
            stat = PlayerStats.StatType.Health;
            return false;
        }

        var rng = new RandomNumberGenerator();
        rng.Randomize();
        int choice = rng.RandiRange(0, eligible - 1);

        if (HealthPips > 0 && choice-- == 0)
        {
            stat = PlayerStats.StatType.Health;
            HealthPips--;
        }
        else if (ManaPips > 0 && choice-- == 0)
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

        Level++;
        SaveProgress();
        ProgressChanged?.Invoke();
        LevelReached?.Invoke(Level);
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
