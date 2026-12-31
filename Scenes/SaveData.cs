using System;
using System.Collections.Generic;
using System.Linq;
using Godot;

public class CharacterMeta
{
    public string Id { get; set; }
    public string DisplayName { get; set; }

    // Character identity chosen at creation. Older saves safely default to Human/Saber.
    public string Race { get; set; } = "Human";
    public string Class { get; set; } = "Saber";
    // Texture variant index: maps to race-specific files such as human_0.png.
    public int Skin { get; set; } = 0;
    // Character-name accent, selected from the six CMY/RGB primary/secondary hues.
    public string NameColor { get; set; } = "Blue";
    // Character-specific completion milestones used by the character selector.
    public List<string> CompletedProgressionMilestones { get; set; } = new();
    public int ProgressionPercent => Mathf.Clamp(CompletedProgressionMilestones?.Distinct(StringComparer.OrdinalIgnoreCase).Count(id => string.Equals(id, "Got Wood", StringComparison.OrdinalIgnoreCase) || string.Equals(id, "Craftie", StringComparison.OrdinalIgnoreCase)) ?? 0, 0, 2) * 50;

    public DateTime CreatedAt { get; set; }
    public DateTime LastPlayed { get; set; }

    public string LockedGameMode { get; set; } = "Survival";
    public string LockedDifficulty { get; set; } = "Normal";
    public string LockedCheatCodes { get; set; } = "Off";
    public string LockedKeepInventory { get; set; } = "Off";

    public Dictionary<string, float[]> WorldPositions { get; set; } = new();
    // Home coordinates are character-specific and keyed by world ID.
    public Dictionary<string, float[]> WorldHomes { get; set; } = new();
}

public class WorldMeta
{
    public string Id { get; set; }
    public string DisplayName { get; set; }
    public long Seed { get; set; }
    public DateTime CreatedAt { get; set; }
    public DateTime LastPlayed { get; set; }

    public string LockedGameMode { get; set; } = "Survival";
    public string LockedDifficulty { get; set; } = "Normal";

    public string Theme { get; set; } = "Normal";
    public string StartBonus { get; set; } = "None";
    public string Type { get; set; } = "Normal";

    // Horizontal wrapping world circumference, measured in chunks.
    // Older worlds without this field retain the original 64-chunk size.
    public int SizeChunks { get; set; } = 64;

    // ============================================================
    // SEASON
    // ============================================================

    public string Season { get; set; } = "Spring";

    public bool SeasonLocked { get; set; } = false;

    public bool SpringEnabled { get; set; } = true;
    public bool SummerEnabled { get; set; } = true;
    public bool AutumnEnabled { get; set; } = true;
    public bool WinterEnabled { get; set; } = true;

    // Current day within the season.
    public int SeasonDay { get; set; } = 1;

    // Current year.
    public int Year { get; set; } = 1;

    // ============================================================
    // DAY / NIGHT
    // ============================================================

    // 0.0   = Sunrise
    // 0.25  = Noon
    // 0.5   = Sunset
    // 0.75  = Midnight
    // 1.0   = Next Sunrise

    public float TimeOfDay { get; set; } = 0.0f;

    // Keep the pause setting with this world, not with the current game session.
    public bool TimePaused { get; set; } = false;
}

/// <summary>
/// The six hues formed by the CMY primaries and their RGB secondaries.
/// This palette is used for a character's displayed name only.
/// </summary>
public static class CharacterNamePalette
{
    private static readonly string[] Names =
    {
        "Cyan", "Magenta", "Yellow", "Red", "Green", "Blue"
    };

    private static readonly Color[] Values =
    {
        new Color(0.00f, 0.82f, 0.88f),
        new Color(0.98f, 0.20f, 0.66f),
        new Color(1.00f, 0.83f, 0.12f),
        new Color(0.94f, 0.18f, 0.15f),
        new Color(0.16f, 0.78f, 0.34f),
        new Color(0.10f, 0.38f, 1.00f)
    };

    public static int Count => Names.Length;

    public static string GetName(int index)
    {
        int safeIndex = index % Names.Length;
        if (safeIndex < 0)
            safeIndex += Names.Length;
        return Names[safeIndex];
    }

    public static Color GetColor(int index)
    {
        int safeIndex = index % Values.Length;
        if (safeIndex < 0)
            safeIndex += Values.Length;
        return Values[safeIndex];
    }

    public static Color GetColor(string name)
    {
        int index = Array.FindIndex(
            Names,
            candidate => candidate.Equals(name ?? "", StringComparison.OrdinalIgnoreCase));

        return index >= 0 ? Values[index] : Values[5];
    }

    public static int GetIndex(string name)
    {
        int index = Array.FindIndex(
            Names,
            candidate => candidate.Equals(name ?? "", StringComparison.OrdinalIgnoreCase));

        return index >= 0 ? index : 5;
    }

    public static bool TryGetName(string name, out string normalizedName)
    {
        int index = Array.FindIndex(
            Names,
            candidate => candidate.Equals(name ?? "", StringComparison.OrdinalIgnoreCase));

        normalizedName = index >= 0 ? Names[index] : "";
        return index >= 0;
    }
}
