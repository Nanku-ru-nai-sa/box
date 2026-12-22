using System;
using System.Collections.Generic;

public class CharacterMeta
{
    public string Id { get; set; }
    public string DisplayName { get; set; }

    // Character identity chosen at creation. Older saves safely default to Human/Saber.
    public string Race { get; set; } = "Human";
    public string Class { get; set; } = "Saber";
    // Texture variant index: maps to race-specific files such as human_0.png.
    public int Skin { get; set; } = 0;

    public DateTime CreatedAt { get; set; }
    public DateTime LastPlayed { get; set; }

    public string LockedGameMode { get; set; } = "Survival";
    public string LockedDifficulty { get; set; } = "Normal";
    public string LockedCheatCodes { get; set; } = "Off";
    public string LockedKeepInventory { get; set; } = "Off";

    public Dictionary<string, float[]> WorldPositions { get; set; } = new();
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