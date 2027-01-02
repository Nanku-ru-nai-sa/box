using Godot;
using System;

public partial class Player : CharacterBody3D
{
// =========================================================================
// DEATH / RESPAWN
// =========================================================================

private Control _deathPanel;
private CanvasLayer _deathLayer;

private Vector3 _deathPosition;
private bool _deathHandled = false;
private bool _deathScreenOpen = false;
private BitmapFontLabel _deathCauseLabel;
private BitmapFontLabel _deathLocationLabel;
private BitmapFontLabel _deathPenaltyLabel;
private float _deathSettleTimer;
private float _deathWaitTimer;

// -------------------------------------------------------------------------
// INITIALIZE
// -------------------------------------------------------------------------

private void InitializeDeathSystem()
{
if (_stats == null)
return;

_stats.PlayerDied += OnPlayerDied;

BuildDeathPanel();

}

// -------------------------------------------------------------------------
// DEATH
// -------------------------------------------------------------------------

private void OnPlayerDied()
{
if (_deathHandled)
return;

_isRestingByCampfire = false;
_campfireRestHoldPending = false;
_campfireRestHoldCompleted = false;
_campfireRestPoseBlend = 0f;
if (_campfirePromptLabel != null)
    _campfirePromptLabel.Visible = false;

_deathHandled = true;
HandlePerkDeath();
ApplyDeathPipPenalty();

// Remember exactly where the player died.
_deathPosition = GlobalPosition;
SpawnDeathCross();
DisablePlayerCollisionForDeath();
CreatePlayerDeathRagdoll();

// Stop movement immediately.
Velocity = Vector3.Zero;

// Close anything that should not remain open during death.
CloseDeathRelatedMenus();

// Stop normal mouse/gameplay control.
Input.MouseMode = Input.MouseModeEnum.Visible;

_deathSettleTimer = 0f;
_deathWaitTimer = 0f;

GD.Print(
    $"Player died at {_deathPosition}"
);

}


// -------------------------------------------------------------------------
// DEATH CROSS
// -------------------------------------------------------------------------

private void SpawnDeathCross()
{
    ChunkManager chunks = ChunkManager.Instance;
    if (chunks == null || BlockRegistry.Instance?.BlockExists("death_cross") != true)
        return;

    CharacterMeta character = SaveManager.Instance?.LoadCharacterMeta(
        SaveManager.Instance.ActiveCharacterId);
    string characterName = string.IsNullOrWhiteSpace(character?.DisplayName)
        ? "Unknown"
        : character.DisplayName;
    string cause = string.IsNullOrWhiteSpace(_lastDamageCause)
        ? "Unknown cause"
        : _lastDamageCause;
    string coordinates = $"X:{_deathPosition.X:F1} Y:{_deathPosition.Y:F1} Z:{_deathPosition.Z:F1}";

    Vector3I position = new Vector3I(
        Mathf.FloorToInt(_deathPosition.X),
        Mathf.FloorToInt(_deathPosition.Y),
        Mathf.FloorToInt(_deathPosition.Z));

    // Avoid replacing the terrain or another placed block if the player died
    // while embedded in a solid cell. The next cell above is the fallback.
    if (!chunks.GetBlockAtWorld(position).IsAir())
        position += Vector3I.Up;
    if (!chunks.GetBlockAtWorld(position).IsAir())
    {
        GD.PrintErr("[DeathCross] No clear block cell at the death location.");
        return;
    }

    chunks.SetBlockAtWorld(position, new BlockState
    {
        BlockId = "death_cross",
        BitMask = 0xFF,
        Features = new[]
        {
            "death:name:" + characterName,
            "death:cause:" + cause,
            "death:coordinates:" + coordinates
        }
    });
}

// -------------------------------------------------------------------------
// CLOSE MENUS
// -------------------------------------------------------------------------

private void CloseDeathRelatedMenus()
{
// Inventory
if (_inventoryOpen)
{
_inventoryOpen = false;

    if (_inventoryScreen != null)
        _inventoryScreen.Visible = false;

    if (_inventoryLayer != null)
        _inventoryLayer.Visible = false;
}

// Crafting
if (_craftingLayer != null)
    _craftingLayer.Visible = false;

// Equipment
if (_equipmentLayer != null)
    _equipmentLayer.Visible = false;

// Creative
if (_creativeMenuOpen)
{
    _creativeMenuOpen = false;

    if (_creativeMenuLayer != null)
        _creativeMenuLayer.Visible = false;
}

// Calendar
if (_calendarLayer != null)
    _calendarLayer.Visible = false;

// Tool bench / station UI
if (_toolBenchPanel != null)
    _toolBenchPanel.Visible = false;

if (_stationTabBar != null)
    _stationTabBar.Visible = false;

// Clear held inventory item.
if (_heldSlot != null)
    _heldSlot.Clear();

EndDrag();

UpdateCursorVisual();

}

// -------------------------------------------------------------------------
// DEATH PANEL
// -------------------------------------------------------------------------

private void BuildDeathPanel()
{
if (_deathLayer != null)
return;

_deathLayer = new CanvasLayer();
_deathLayer.Name = "DeathLayer";
_deathLayer.Layer = 100;

AddChild(_deathLayer);

_deathPanel = new Control();
_deathPanel.Name = "DeathPanel";

_deathPanel.SetAnchorsAndOffsetsPreset(
    Control.LayoutPreset.FullRect
);

_deathPanel.MouseFilter =
    Control.MouseFilterEnum.Stop;

_deathLayer.AddChild(_deathPanel);

// Dark full-screen background.
var background = new ColorRect();

background.SetAnchorsAndOffsetsPreset(
    Control.LayoutPreset.FullRect
);

background.Color =
    new Color(0f, 0f, 0f, 0.78f);

background.MouseFilter =
    Control.MouseFilterEnum.Stop;

_deathPanel.AddChild(background);

// Center container.
var center = new VBoxContainer();

center.SetAnchorsPreset(
    Control.LayoutPreset.Center
);

center.Position =
    new Vector2(-185f, -145f);

center.Size =
    new Vector2(370f, 290f);

center.Alignment =
    BoxContainer.AlignmentMode.Center;

center.AddThemeConstantOverride(
    "separation",
    18
);

_deathPanel.AddChild(center);

// Death title.
var title = new BitmapFontLabel();

title.Text = "YOU DIED";

title.HorizontalAlignment =
    HorizontalAlignment.Center;

title.AddThemeFontSizeOverride(
    "font_size",
    42
);

center.AddChild(title);

// The cause is placed immediately above the coordinate readout.
_deathCauseLabel = new BitmapFontLabel();
_deathCauseLabel.Name = "DeathCause";
_deathCauseLabel.Text = "Cause of Death: Unknown";
_deathCauseLabel.HorizontalAlignment = HorizontalAlignment.Center;
_deathCauseLabel.AddThemeFontSizeOverride("font_size", 17);
center.AddChild(_deathCauseLabel);

_deathPenaltyLabel = new BitmapFontLabel();
_deathPenaltyLabel.Name = "DeathPenalty";
_deathPenaltyLabel.Text = "No extra stat pips to lose.";
_deathPenaltyLabel.HorizontalAlignment = HorizontalAlignment.Center;
_deathPenaltyLabel.AddThemeFontSizeOverride("font_size", 12);
_deathPenaltyLabel.AddThemeColorOverride("font_color", new Color(0.82f, 0.86f, 0.72f));
center.AddChild(_deathPenaltyLabel);

// Death location.
_deathLocationLabel = new BitmapFontLabel();

_deathLocationLabel.Name = "DeathLocation";
_deathLocationLabel.Text = "Death Location";

_deathLocationLabel.HorizontalAlignment =
    HorizontalAlignment.Center;

_deathLocationLabel.AddThemeFontSizeOverride(
    "font_size",
    16
);

center.AddChild(_deathLocationLabel);

// Respawn button.
var respawnButton = new BitmapFontButton();

respawnButton.Text = "Respawn";

respawnButton.CustomMinimumSize =
    new Vector2(260f, 50f);

respawnButton.Pressed += RespawnPlayer;

center.AddChild(respawnButton);

// Main menu button.
var menuButton = new BitmapFontButton();

menuButton.Text = "Return to Main Menu";

menuButton.CustomMinimumSize =
    new Vector2(260f, 50f);

menuButton.Pressed += ReturnToMainMenu;

center.AddChild(menuButton);

_deathPanel.Visible = false;
_deathLayer.Visible = false;

}

// Wait for the death body to finish tumbling before revealing the
// respawn controls. The maximum wait prevents a body caught in motion from
// hiding the menu forever.
private void UpdateDeathRagdollPresentation(float delta)
{
    if (_deathScreenOpen)
        return;

    _deathWaitTimer += delta;
    bool settled = _playerDeathRagdoll == null ||
        !GodotObject.IsInstanceValid(_playerDeathRagdoll) ||
        _playerDeathRagdoll.IsSettled;

    _deathSettleTimer = settled ? _deathSettleTimer + delta : 0f;
    if (_deathSettleTimer >= 0.8f || _deathWaitTimer >= 8f)
        ShowDeathPanel();
}

// -------------------------------------------------------------------------
// SHOW
// -------------------------------------------------------------------------

private void ShowDeathPanel()
{
if (_deathPanel == null)
BuildDeathPanel();

if (_deathCauseLabel != null)
{
    _deathCauseLabel.Text = _lastDamageCause.StartsWith("Death by ", StringComparison.OrdinalIgnoreCase)
        ? _lastDamageCause
        : $"Cause of Death: {_lastDamageCause}";
}

if (_deathPenaltyLabel != null)
    _deathPenaltyLabel.Text = _lastDeathPipPenalty;

if (_deathLocationLabel != null)
{
    _deathLocationLabel.Text =
        $"Death Location\n" +
        $"X: {_deathPosition.X:F1}   " +
        $"Y: {_deathPosition.Y:F1}   " +
        $"Z: {_deathPosition.Z:F1}";
}

_deathPanel.Visible = true;
_deathLayer.Visible = true;

_deathScreenOpen = true;

Input.MouseMode =
    Input.MouseModeEnum.Visible;

}

// -------------------------------------------------------------------------
// RESPAWN
// -------------------------------------------------------------------------

private void RespawnPlayer()
{
if (!_deathScreenOpen)
return;

// Reset stats.
if (_stats != null)
{
    _stats.ResetAfterDeath();
}
RestoreTombstoneAfterDeath();
_isDowned = false;
_downedTimer = 0f;

// Start with the original world spawn, then use the saved lit campfire
// checkpoint only while the exact pile is still burning.
Vector3 spawnPosition = GetRespawnPosition();
ChunkManager chunkManager = ChunkManager.Instance;
if (chunkManager != null)
{
    if (chunkManager.TryLoadCampfireRespawn(out Vector3I campfirePosition))
    {
        BlockState campfire = chunkManager.GetBlockAtWorld(campfirePosition);
        if (CampfireUtils.IsKindling(campfire))
        {
            // The saved position stays remembered. The fire's lit state
            // determines whether it is currently usable as a checkpoint.
            if (CampfireUtils.IsLit(campfire))
            {
                int remainingLogs = Mathf.Max(0, CampfireUtils.GetLogCount(campfire) - 1);
                if (remainingLogs <= 0)
                {
                    // The final fuel log is consumed by this respawn. Remove
                    // the empty kindling block instead of rebuilding the pile.
                    chunkManager.SetBlockAtWorld(campfirePosition, BlockState.Air);
                    if (!chunkManager.SaveCampfireBlockState(campfirePosition))
                        GD.PrintErr("[Campfire] Empty campfire removal could not be persisted after respawn.");

                    spawnPosition = new Vector3(
                        campfirePosition.X + 0.5f,
                        campfirePosition.Y + 0.9f,
                        campfirePosition.Z + 0.5f);
                }
                else
                {
                    CampfireUtils.SetLogCount(ref campfire, remainingLogs);
                    CampfireUtils.SetLit(ref campfire, false);
                    chunkManager.SetBlockAtWorld(campfirePosition, campfire);
                    if (!chunkManager.SaveCampfireBlockState(campfirePosition))
                        GD.PrintErr("[Campfire] Fuel use could not be persisted after respawn.");

                    float pileTop = CampfireUtils.GetTopPixels(remainingLogs) / 16f;
                    spawnPosition = new Vector3(
                        campfirePosition.X + 0.5f,
                        campfirePosition.Y + pileTop + 0.9f,
                        campfirePosition.Z + 0.5f);
                }
            }
            // If the fire is unlit, keep the checkpoint coordinates but use
            // the normal world spawn this time. Relighting this pile makes
            // the existing checkpoint usable again without resting anew.
        }
        else
        {
            // The saved pile was broken or replaced, so discard its checkpoint.
            chunkManager.ClearCampfireRespawn();
        }
    }
}

_isRestingByCampfire = false;
_campfireRestHoldPending = false;
_campfireRestHoldCompleted = false;
_campfireRestPoseBlend = 0f;
RestorePlayerDeathModel();
RestorePlayerCollisionAfterDeath();
GlobalPosition = spawnPosition;

// A death caused by fire should not carry the burning visual or burn timer
// through the respawn.
if (string.Equals(_lastDamageCause, "Fire", StringComparison.OrdinalIgnoreCase))
{
    _burningTimer = 0f;
    _fireDamageTimer = 0f;
    if (_burningEffect != null && IsInstanceValid(_burningEffect))
        _burningEffect.SetBurning(false);
}

// Reset movement.
Velocity = Vector3.Zero;

_isSprinting = false;
_isCrouching = false;
_hasDoubleJumped = false;
_isGliding = false;
_isPlacing = false;
_isBreaking = false;
_isDropping = false;
_isFlying = false;

ResetBreak();

// Hide death screen.
_deathScreenOpen = false;
_deathHandled = false;

_deathPanel.Visible = false;
_deathLayer.Visible = false;

// Return control to the player.
Input.MouseMode =
    Input.MouseModeEnum.Captured;

GD.Print(
    $"Player respawned at {spawnPosition}"
);

}

// -------------------------------------------------------------------------
// RESPAWN LOCATION
// -------------------------------------------------------------------------

private Vector3 GetRespawnPosition()
{
    var chunkManager =
        GetTree().Root.FindChild(
            "ChunkManager",
            true,
            false
        ) as ChunkManager;

    if (chunkManager != null)
    {
        return chunkManager.GetWorldSpawnPosition();
    }

    // Safety fallback if ChunkManager cannot be found.
    return new Vector3(
        0.5f,
        2.5f,
        0.5f
    );
}

// -------------------------------------------------------------------------
// MAIN MENU
// -------------------------------------------------------------------------

private void ReturnToMainMenu()
{
if (GetTree().Paused)
GetTree().Paused = false;

// Save player inventory.
var cm =
    GetTree().Root.FindChild(
        "ChunkManager",
        true,
        false
    ) as ChunkManager;

if (cm != null)
{
    cm.SaveInventory(_inventory);

    cm.SavePlayerPosition(
        GlobalPosition,
        Rotation.Y,
        _playerCamera?.GetPitch() ?? 0f
    );
}

// Save the active world.
if (SaveManager.Instance != null)
{
    SaveManager.Instance.SaveCurrentWorld();
}

GD.Print(
    "[PlayerDeath] Game saved. Returning to Main Menu."
);

GetTree().ChangeSceneToFile(
    "res://Scenes/MainMenu.tscn"
);

}
}
