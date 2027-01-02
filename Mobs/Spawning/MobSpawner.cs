using Godot;
using System;
using System.Collections.Generic;
using System.IO;

public partial class MobSpawner : Node3D
{
    // ---------------------------------------------------------
    // SETTINGS
    // ---------------------------------------------------------

    [ExportGroup("Mob Scene")]

    [Export]
    public PackedScene MobScene { get; set; }


    [ExportGroup("Spawning")]

    [Export]
    public float SpawnInterval = 10f;

    [Export]
    public int MaxSpawnAttemptsPerTick = 5;

    // A world-wide cap prevents multiple species/spawners from collectively
    // creating an unbounded population. Per-species JSON limits still apply.
    [Export]
    public int MaxTotalWorldMobs = 256;

    [Export]
    public bool SpawnAutomatically = true;


    // ---------------------------------------------------------
    // INTERNAL STATE
    // ---------------------------------------------------------

    private readonly RandomNumberGenerator _rng =
        new RandomNumberGenerator();

    private float _spawnTimer;

    private string[] DefinitionPaths =
        Array.Empty<string>();

    // Definitions are loaded once at startup. During daytime, only this
    // passive-only list is eligible, so hostile JSON files are not loaded
    // or checked repeatedly by the spawn loop.
    private string[] DaytimeDefinitionPaths =
        Array.Empty<string>();

    // Only definitions with spawning.enabled participate in the automatic pool.
    // Disabled definitions remain available to explicit spawn commands.
    private string[] SpawnableDefinitionPaths =
        Array.Empty<string>();

    private readonly Dictionary<string, MobDefinition> _definitionCache =
        new Dictionary<string, MobDefinition>();
    private readonly HashSet<string> _spawnPositionWarningLogged =
        new HashSet<string>(StringComparer.OrdinalIgnoreCase);


    // ---------------------------------------------------------
    // READY
    // ---------------------------------------------------------

    public override void _Ready()
    {
        AddToGroup("mob_spawner");

        _rng.Randomize();

        _spawnTimer =
            SpawnInterval;

        // -----------------------------------------------------
        // FIND ALL MOB JSON DEFINITIONS AUTOMATICALLY
        // -----------------------------------------------------

        DefinitionPaths =
            FindAllMobDefinitions();

        BuildDefinitionCache();

        GD.Print(
            $"[MobSpawner] Found " +
            $"{DefinitionPaths.Length} mob definitions."
        );

        foreach (string definitionPath in DefinitionPaths)
        {
            GD.Print(
                $"[MobSpawner] Definition: " +
                $"{definitionPath}"
            );
        }

        if (MobScene == null)
        {
            GD.PrintErr(
                "[MobSpawner] MobScene has not been assigned."
            );
        }

        // -----------------------------------------------------
        // RESTORE SAVED MOBS ONLY AFTER WORLD IS READY
        // -----------------------------------------------------

        var chunkManager =
            GetTree().Root.FindChild(
                "ChunkManager",
                true,
                false
            ) as ChunkManager;

        if (chunkManager != null)
        {
            chunkManager.WorldReady +=
                LoadSavedMobs;

            // Handle the case where the world
            // was already ready.
            if (chunkManager.IsInitialLoadComplete)
            {
                CallDeferred(
                    nameof(LoadSavedMobs)
                );
            }
        }
        else
        {
            GD.PrintErr(
                "[MobSpawner] ChunkManager not found. " +
                "Saved mobs cannot be restored."
            );
        }
    }


    // ---------------------------------------------------------
    // PROCESS
    // ---------------------------------------------------------

    public override void _Process(double delta)
    {
        if (!SpawnAutomatically)
            return;

        if (MobScene == null)
            return;

        if (DefinitionPaths == null ||
            DefinitionPaths.Length == 0)
        {
            return;
        }

        _spawnTimer -=
            (float)delta;

        if (_spawnTimer > 0f)
            return;

        _spawnTimer =
            SpawnInterval;

        TrySpawnMobs();
    }


    // ---------------------------------------------------------
    // AUTOMATIC SPAWN
    // ---------------------------------------------------------

    private void TrySpawnMobs()
    {
        int totalMobCap = Mathf.Max(1, MaxTotalWorldMobs);
        int totalMobCount = GetTree().GetNodesInGroup("mobs").Count;

        if (totalMobCount >= totalMobCap)
            return;

        int attempts = 0;

        while (
            attempts <
            MaxSpawnAttemptsPerTick)
        {
            attempts++;

            string definitionPath =
                ChooseRandomDefinition();

            if (string.IsNullOrEmpty(
                definitionPath))
            {
                return;
            }

            if (!_definitionCache.TryGetValue(
                    definitionPath,
                    out MobDefinition definition) ||
                definition == null)
                continue;

            if (definition.spawning == null ||
                !definition.spawning.enabled)
            {
                continue;
            }

            if (!IsCurrentSeasonAllowed(
                definition.spawning))
            {
                continue;
            }

            // -------------------------------------------------
            // POPULATION LIMIT
            // -------------------------------------------------

            int currentCount =
                CountMobsForDefinition(
                    definition.id
                );

            if (currentCount >=
                definition.spawning.maxWorldCount)
            {
                continue;
            }


            // -------------------------------------------------
            // GROUP SIZE
            // -------------------------------------------------

            int groupSize =
                _rng.RandiRange(
                    definition.spawning.minGroupSize,
                    definition.spawning.maxGroupSize
                );

            int availableSlots =
                Mathf.Min(
                    definition.spawning.maxWorldCount - currentCount,
                    totalMobCap - totalMobCount
                );

            groupSize =
                Mathf.Min(
                    groupSize,
                    availableSlots
                );

            if (groupSize <= 0)
                continue;


            // Validate a spawn coordinate before committing to the chosen species.
            Vector3 firstSpawnPosition = FindSpawnPosition(definition);
            if (firstSpawnPosition == Vector3.Inf)
            {
                string originalId = definition.id;
                if (!TryFindFallbackSpawnPosition(
                        definitionPath, totalMobCount, totalMobCap,
                        out string replacementPath, out MobDefinition replacementDefinition,
                        out firstSpawnPosition))
                {
                    if (_spawnPositionWarningLogged.Add(originalId))
                        GD.Print($"[MobSpawner] No suitable natural surface currently available for {definition.displayName}; suppressing repeats.");
                    continue;
                }

                definitionPath = replacementPath;
                definition = replacementDefinition;
                currentCount = CountMobsForDefinition(definition.id);
                availableSlots = Mathf.Min(
                    Mathf.Max(0, definition.spawning.maxWorldCount - currentCount),
                    totalMobCap - totalMobCount);
                int fallbackGroupSize = _rng.RandiRange(
                    definition.spawning.minGroupSize, definition.spawning.maxGroupSize);
                groupSize = Mathf.Min(fallbackGroupSize,
                    Mathf.Min(availableSlots, Mathf.Max(1, definition.spawning.maxGroupSize)));
                if (groupSize <= 0)
                    continue;
            }

            // The first coordinate is already validated. Continue the group
            // only while additional matching ground samples are available.
            for (int i = 0; i < groupSize; i++)
            {
                Vector3 spawnPosition = i == 0
                    ? firstSpawnPosition
                    : FindSpawnPosition(definition);
                if (spawnPosition == Vector3.Inf)
                    break;

                SpawnMob(definitionPath, spawnPosition);
                totalMobCount++;
            }

            // Spawn one group per timer tick for now.
            return;
        }
    }


    // ---------------------------------------------------------
    // CHOOSE DEFINITION
    // ---------------------------------------------------------

    private void BuildDefinitionCache()
    {
        var daytime = new List<string>();
        var spawnable = new List<string>();

        foreach (string path in DefinitionPaths)
        {
            MobDefinition definition = MobDefinitionLoader.Load(path);
            if (definition == null)
                continue;

            _definitionCache[path] = definition;

            bool hostile =
                definition.behavior != null &&
                string.Equals(
                    definition.behavior.type,
                    "hostile",
                    StringComparison.OrdinalIgnoreCase
                );

            if (definition.spawning != null && definition.spawning.enabled)
            {
                spawnable.Add(path);

                if (!hostile)
                    daytime.Add(path);
            }
        }

        SpawnableDefinitionPaths = spawnable.ToArray();
        DaytimeDefinitionPaths = daytime.ToArray();

        GD.Print(
            $"[MobSpawner] Cached {_definitionCache.Count} mob definitions; " +
            $"{SpawnableDefinitionPaths.Length} are enabled for natural spawning, " +
            $"{DaytimeDefinitionPaths.Length} are eligible during daytime."
        );
    }

    private string ChooseRandomDefinition()
    {
        bool isNight = IsDarkForHostileSpawn();
        string[] eligiblePaths = isNight
            ? SpawnableDefinitionPaths
            : DaytimeDefinitionPaths;

        if (eligiblePaths == null || eligiblePaths.Length == 0)
            return null;

        int index = _rng.RandiRange(0, eligiblePaths.Length - 1);
        return eligiblePaths[index];
    }


    // ---------------------------------------------------------
    // COMMAND SPAWN
    // ---------------------------------------------------------

    /// <summary>
    /// Spawns a specific mob at a specific position.
    ///
    /// mobId:
    ///     pig
    ///     beefalo
    ///     zombie
    ///     etc.
    ///
    /// gender:
    ///     empty = use JSON gender chances
    ///     male / m
    ///     female / f
    /// </summary>

    public bool TrySpawnMob(
        string mobId,
        string gender,
        Vector3 spawnPosition,
        bool? shinyOverride = null,
        bool? bigOverride = null)
    {
        if (string.IsNullOrWhiteSpace(
            mobId))
        {
            return false;
        }

        if (MobScene == null)
        {
            GD.PrintErr(
                "[MobSpawner] Cannot command-spawn " +
                "because MobScene is null."
            );

            return false;
        }

        string definitionPath =
            FindMobDefinition(
                mobId
            );

        if (string.IsNullOrEmpty(
            definitionPath))
        {
            GD.Print(
                $"[MobSpawner] Could not find mob definition: " +
                $"{mobId}"
            );

            return false;
        }

        MobGender? forcedGender = null;

        if (!string.IsNullOrWhiteSpace(
            gender))
        {
            if (
                gender.Equals(
                    "male",
                    StringComparison.OrdinalIgnoreCase
                ) ||
                gender.Equals(
                    "m",
                    StringComparison.OrdinalIgnoreCase
                )
            )
            {
                forcedGender =
                    MobGender.Male;
            }
            else if (
                gender.Equals(
                    "female",
                    StringComparison.OrdinalIgnoreCase
                ) ||
                gender.Equals(
                    "f",
                    StringComparison.OrdinalIgnoreCase
                )
            )
            {
                forcedGender =
                    MobGender.Female;
            }
            else
            {
                return false;
            }
        }

        Mob mob =
            MobScene.Instantiate<Mob>();

        if (mob == null)
        {
            GD.PrintErr(
                "[MobSpawner] MobScene did not contain a Mob."
            );

            return false;
        }

        // -----------------------------------------------------
        // SET THESE BEFORE ADDCHILD
        // -----------------------------------------------------
        //
        // AddChild triggers Mob._Ready().
        //

        mob.DefinitionPath =
            definitionPath;

        if (forcedGender.HasValue)
        {
            mob.ForcedGender =
                forcedGender.Value;
        }

        mob.SavedShinyOverride = shinyOverride;
        mob.SavedBigOverride = bigOverride;

        AddChild(mob);

        mob.GlobalPosition =
            spawnPosition;

        mob.Rotation =
            new Vector3(
                0f,
                _rng.RandfRange(
                    0f,
                    Mathf.Tau
                ),
                0f
            );

        GD.Print(
            $"[MobSpawner] Command spawned " +
            $"{mobId} at {spawnPosition}"
        );

        return true;
    }


    // ---------------------------------------------------------
    // FIND ALL MOB DEFINITIONS
    // ---------------------------------------------------------
    //
    // Automatically searches:
    //
    // res://Mobs/Definitions/
    //
    // and every folder underneath it.
    //
    // Any .json file found here becomes available
    // to the automatic spawning system.
    //
    // The JSON's spawning.enabled setting still determines
    // whether that mob can actually spawn.
    //
    // ---------------------------------------------------------

    private string[] FindAllMobDefinitions()
    {
        const string root =
            "res://Mobs/Definitions";

        var results =
            new List<string>();

        FindAllMobDefinitionsRecursive(
            root,
            results
        );

        return results.ToArray();
    }


    private void FindAllMobDefinitionsRecursive(
        string directoryPath,
        List<string> results)
    {
        DirAccess dir =
            DirAccess.Open(
                directoryPath
            );

        if (dir == null)
        {
            GD.PrintErr(
                $"[MobSpawner] Could not open mob definition folder: " +
                $"{directoryPath}"
            );

            return;
        }

        dir.ListDirBegin();

        while (true)
        {
            string entry =
                dir.GetNext();

            if (string.IsNullOrEmpty(
                entry))
            {
                break;
            }

            if (entry == "." ||
                entry == "..")
            {
                continue;
            }

            string fullPath =
                directoryPath +
                "/" +
                entry;

            if (dir.CurrentIsDir())
            {
                FindAllMobDefinitionsRecursive(
                    fullPath,
                    results
                );

                continue;
            }

            if (!entry.EndsWith(
                ".json",
                StringComparison.OrdinalIgnoreCase))
            {
                continue;
            }

            results.Add(
                fullPath
            );
        }

        dir.ListDirEnd();
    }


    // ---------------------------------------------------------
    // FIND ONE MOB DEFINITION
    // ---------------------------------------------------------
    //
    // Used by /spawn.
    //
    // Searches every folder underneath:
    //
    // res://Mobs/Definitions/
    //
    // ---------------------------------------------------------

    private string FindMobDefinition(
        string mobId)
    {
        const string root =
            "res://Mobs/Definitions";

        return FindMobDefinitionRecursive(
            root,
            mobId
        );
    }


    private string FindMobDefinitionRecursive(
        string directoryPath,
        string mobId)
    {
        DirAccess dir =
            DirAccess.Open(
                directoryPath
            );

        if (dir == null)
            return null;

        dir.ListDirBegin();

        while (true)
        {
            string fileName =
                dir.GetNext();

            if (string.IsNullOrEmpty(
                fileName))
            {
                break;
            }

            if (fileName == "." ||
                fileName == "..")
            {
                continue;
            }

            string fullPath =
                directoryPath +
                "/" +
                fileName;

            if (dir.CurrentIsDir())
            {
                string found =
                    FindMobDefinitionRecursive(
                        fullPath,
                        mobId
                    );

                if (!string.IsNullOrEmpty(
                    found))
                {
                    dir.ListDirEnd();

                    return found;
                }
            }
            else if (
                fileName.EndsWith(
                    ".json",
                    StringComparison.OrdinalIgnoreCase))
            {
                string fileId =
                    Path.GetFileNameWithoutExtension(
                        fileName
                    );

                if (fileId.Equals(
                    mobId,
                    StringComparison.OrdinalIgnoreCase))
                {
                    dir.ListDirEnd();

                    return fullPath;
                }
            }
        }

        dir.ListDirEnd();

        return null;
    }


    // ---------------------------------------------------------
    // NORMAL SPAWN MOB
    // ---------------------------------------------------------

    private void SpawnMob(
        string definitionPath,
        Vector3 spawnPosition,
        float rotationY = 0f,
        bool? isShiny = null,
        bool? isBig = null,
        long? undeadDamageSeed = null)
    {
        if (MobScene == null)
            return;

        Mob mob =
            MobScene.Instantiate<Mob>();

        if (mob == null)
        {
            GD.PrintErr(
                "[MobSpawner] MobScene did not contain a Mob."
            );

            return;
        }

        mob.DefinitionPath =
            definitionPath;

        mob.SavedShinyOverride = isShiny;
        mob.SavedBigOverride = isBig;
        mob.SavedUndeadDamageSeedOverride = undeadDamageSeed;

        AddChild(mob);

        mob.GlobalPosition =
            spawnPosition;

        mob.Rotation =
            new Vector3(
                0f,
                rotationY,
                0f
            );

        GD.Print(
            $"[MobSpawner] Spawned mob from " +
            $"{definitionPath} " +
            $"at {spawnPosition} " +
            $"facing Y={rotationY}"
        );
    }


    // ---------------------------------------------------------
    // LOAD SAVED MOBS
    // ---------------------------------------------------------

    private void LoadSavedMobs()
    {
        var chunkManager =
            GetTree().Root.FindChild(
                "ChunkManager",
                true,
                false
            ) as ChunkManager;

        if (chunkManager != null)
        {
            chunkManager.WorldReady -=
                LoadSavedMobs;
        }

        if (SaveManager.Instance == null)
        {
            GD.PrintErr(
                "[MobSpawner] SaveManager is not available."
            );

            return;
        }

        if (MobScene == null)
        {
            GD.PrintErr(
                "[MobSpawner] Cannot restore mobs " +
                "because MobScene is null."
            );

            return;
        }

        List<SavedMobData> savedMobs =
            SaveManager.Instance.LoadWorldMobs();

        if (savedMobs == null ||
            savedMobs.Count == 0)
        {
            GD.Print(
                "[MobSpawner] No saved mobs to restore."
            );

            return;
        }

        foreach (
            SavedMobData saved in savedMobs)
        {
            if (saved == null)
                continue;

            if (string.IsNullOrEmpty(
                saved.DefinitionPath))
            {
                continue;
            }

            if (saved.Position == null ||
                saved.Position.Length != 3)
            {
                continue;
            }

            Vector3 position =
                new Vector3(
                    saved.Position[0],
                    saved.Position[1],
                    saved.Position[2]
                );

            SpawnMob(
                saved.DefinitionPath,
                position,
                saved.RotationY,
                saved.IsShiny,
                saved.IsBig,
                saved.UndeadDamageSeed
            );
        }

        GD.Print(
            $"[MobSpawner] Restored " +
            $"{savedMobs.Count} saved mobs."
        );
    }


    // ---------------------------------------------------------
    // COUNT MOBS
    // ---------------------------------------------------------

    private int CountMobsForDefinition(
        string definitionId)
    {
        if (string.IsNullOrEmpty(
            definitionId))
        {
            return 0;
        }

        int count = 0;

        foreach (
            Node child in
            GetTree().GetNodesInGroup("mobs"))
        {
            if (child is not Mob mob)
                continue;

            if (mob.Definition == null)
                continue;

            if (mob.Definition.id ==
                definitionId)
            {
                count++;
            }
        }

        return count;
    }


    // ---------------------------------------------------------
    // SEASON CHECK
    // ---------------------------------------------------------

    private bool IsCurrentSeasonAllowed(
        MobSpawnSettings spawning)
    {
        if (spawning == null)
            return false;

        // No seasons listed = allowed all year.
        if (spawning.seasons == null ||
            spawning.seasons.Length == 0)
        {
            return true;
        }

        SeasonManager seasonManager =
            GetTree().Root.FindChild(
                "SeasonManager",
                true,
                false
            ) as SeasonManager;

        if (seasonManager == null)
        {
            GD.PrintErr(
                "[MobSpawner] SeasonManager not found. " +
                "Seasonal spawning is blocked."
            );

            return false;
        }

        string currentSeason =
            seasonManager.GetSeasonName();

        foreach (
            string allowedSeason in
            spawning.seasons)
        {
            if (string.IsNullOrWhiteSpace(
                allowedSeason))
            {
                continue;
            }

            if (string.Equals(
                allowedSeason.Trim(),
                currentSeason,
                StringComparison.OrdinalIgnoreCase))
            {
                return true;
            }
        }

        return false;
    }


    // ---------------------------------------------------------
    // FIND SPAWN POSITION
    // ---------------------------------------------------------

    private Vector3 FindSpawnPosition(
        MobDefinition definition)
    {
        if (definition == null || definition.spawning == null)
            return Vector3.Inf;

        // The MobSpawner node is commonly at the world origin. In amplified
        // worlds that can put its old ray start below the terrain (e.g. terrain
        // around Y=100), so use the actual player as the spawn reference.
        Node3D player = GetTree().GetFirstNodeInGroup("player") as Node3D;
        Vector3 center = player != null && IsInstanceValid(player)
            ? player.GlobalPosition
            : GlobalPosition;

        float minDistance = Mathf.Max(1f, definition.spawning.minSpawnDistance);
        float maxDistance = Mathf.Max(minDistance, definition.spawning.maxSpawnDistance);

        // Each definition gets several ground probes. A single unlucky sample
        // should not cancel an entire spawn tick in hilly terrain.
        for (int attempt = 0; attempt < 16; attempt++)
        {
            float angle = _rng.RandfRange(0f, Mathf.Tau);
            Vector3 direction = new Vector3(Mathf.Cos(angle), 0f, Mathf.Sin(angle));
            float distance = _rng.RandfRange(minDistance, maxDistance);
            Vector3 position = center + direction * distance;

            Vector3 rayStart = new Vector3(position.X, center.Y + 256f, position.Z);
            Vector3 rayEnd = new Vector3(position.X, center.Y - 256f, position.Z);

            var query = PhysicsRayQueryParameters3D.Create(rayStart, rayEnd);
            query.CollideWithAreas = false;
            query.CollideWithBodies = true;

            var result = GetWorld3D().DirectSpaceState.IntersectRay(query);
            if (result.Count == 0 || !result.ContainsKey("position"))
                continue;

            Vector3 groundPosition = (Vector3)result["position"];
            Vector3I groundBlockPosition = new Vector3I(
                Mathf.FloorToInt(groundPosition.X),
                Mathf.FloorToInt(groundPosition.Y - 0.05f),
                Mathf.FloorToInt(groundPosition.Z));

            ChunkManager world = ChunkManager.Instance;
            if (world == null)
                continue;

            BlockState groundState = world.GetBlockAtWorld(groundBlockPosition);
            if (groundState.IsAir())
                continue;

            BlockRegistry registry = BlockRegistry.Instance;
            BlockResource groundResource = registry != null
                ? registry.GetBlock(groundState.BlockId)
                : null;

            if (groundResource == null || !groundResource.IsSolid || groundResource.IsLiquid)
                continue;

            // Every naturally spawned mob must use the correct biome surface:
            // ordinary mobs (including hostiles) spawn on grass outside deserts;
            // giraffes are the one exception and spawn on desert sand only.
            bool isGiraffe = string.Equals(
                definition.id, "giraffe", StringComparison.OrdinalIgnoreCase);
            bool isDesert = world.IsDesertBiomeAtWorld(
                groundBlockPosition.X, groundBlockPosition.Z);

            if (isGiraffe)
            {
                if (!isDesert || groundState.BlockId != "sand")
                    continue;
            }
            else
            {
                if (isDesert || groundState.BlockId != "grass_block")
                    continue;
            }

            groundPosition.Y += 0.15f;
            return groundPosition;
        }

        return Vector3.Inf;
    }

    private bool TryFindFallbackSpawnPosition(
        string excludedDefinitionPath,
        int totalMobCount,
        int totalMobCap,
        out string fallbackPath,
        out MobDefinition fallbackDefinition,
        out Vector3 spawnPosition)
    {
        fallbackPath = null;
        fallbackDefinition = null;
        spawnPosition = Vector3.Inf;
        if (DaytimeDefinitionPaths == null || DaytimeDefinitionPaths.Length == 0 ||
            totalMobCount >= totalMobCap)
            return false;

        int start = _rng.RandiRange(0, DaytimeDefinitionPaths.Length - 1);
        for (int offset = 0; offset < DaytimeDefinitionPaths.Length; offset++)
        {
            string candidatePath = DaytimeDefinitionPaths[
                (start + offset) % DaytimeDefinitionPaths.Length];
            if (string.Equals(candidatePath, excludedDefinitionPath, StringComparison.OrdinalIgnoreCase) ||
                !_definitionCache.TryGetValue(candidatePath, out MobDefinition candidate) ||
                candidate?.spawning == null || !candidate.spawning.enabled ||
                !IsCurrentSeasonAllowed(candidate.spawning))
                continue;

            if (CountMobsForDefinition(candidate.id) >= candidate.spawning.maxWorldCount)
                continue;

            Vector3 candidatePosition = FindSpawnPosition(candidate);
            if (candidatePosition == Vector3.Inf)
                continue;

            fallbackPath = candidatePath;
            fallbackDefinition = candidate;
            spawnPosition = candidatePosition;
            return true;
        }
        return false;
    }

    private bool IsDarkForHostileSpawn()
    {
        DayNightCycle cycle =
            GetTree().GetFirstNodeInGroup("day_night_cycle") as DayNightCycle;

        if (cycle == null)
            return false;

        float hour = Mathf.PosMod(cycle.GetGameHour(), 24f);
        return hour >= 18f || hour < 6f;
    }
}