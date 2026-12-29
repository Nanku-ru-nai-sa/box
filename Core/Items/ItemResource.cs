// UPDATED FILE - replaces ItemResource.cs
// Added two fields for the tool tooltip: MiningPower and CooldownSeconds.
// Everything else is unchanged from your original.

using Godot;
using System;
using System.Collections.Generic;
using System.Globalization;

[GlobalClass]
public partial class ItemResource : Resource
{
    [Export] public string ItemId { get; set; } = "";
    [Export] public string DisplayName { get; set; } = "";
    [Export] public string Description { get; set; } = "";
    [Export] public int GridWidth { get; set; } = 1;
    [Export] public int GridHeight { get; set; } = 1;
    [Export] public bool CanRotate { get; set; } = true;
    [Export] public bool IsStackable { get; set; } = true;
    [Export] public int MaxStackSize { get; set; } = 100;
    // Zero means this item cannot be used as kiln fuel.
    [Export] public float FuelBurnSeconds { get; set; } = 0f;
    [Export] public string[] Tags { get; set; } = new string[0];
    [Export] public Vector3 HeldModelRotationDegrees { get; set; } = Vector3.Zero;
    [Export] public Vector3 HeldModelPosition { get; set; } = Vector3.Zero;
    [Export] public Vector3 HeldModelScale { get; set; } = Vector3.One;
    [Export] public Texture2D Icon { get; set; }
    [Export] public bool IsEquippable { get; set; } = false;
    [Export] public string EquipSlot { get; set; } = "";
    [Export] public string PlacesBlockId { get; set; } = "";
    [Export] public float BonusHealth { get; set; } = 0f;
    [Export] public float BonusStamina { get; set; } = 0f;
    [Export] public float BonusMana { get; set; } = 0f;
    [Export] public float BonusMovementSpeed { get; set; } = 0f;
    [Export] public float BonusSprintSpeed { get; set; } = 0f;
    [Export] public float BonusCrouchSpeed { get; set; } = 0f;
    [Export] public bool GrantsDoubleJump { get; set; } = false;
    [Export] public bool GrantsWallClimb { get; set; } = false;
    [Export] public bool GrantsSwimming { get; set; } = false;
    [Export] public bool GrantsGliding { get; set; } = false;
    [Export] public bool GrantsGrapple { get; set; } = false;
    [Export] public float AttackDamage { get; set; } = 0f;
    [Export] public float AttackSpeed { get; set; } = 0f;
    [Export] public float AttackRange { get; set; } = 0f;
    // General firearm data; a zero magazine size means this is not a gun.
    [Export] public string AmmoTypeId { get; set; } = "";
    [Export] public int MagazineSize { get; set; } = 0;
    [Export] public float FireDamage { get; set; } = 0f;
    [Export] public float FireIntervalSeconds { get; set; } = 0.2f;
    [Export] public float ReloadDurationSeconds { get; set; } = 1.2f;
    [Export] public float RecoilKickBack { get; set; } = 0.025f;
    [Export] public float RecoilPitchDegrees { get; set; } = 1f;
    [Export] public float RecoilRollDegrees { get; set; } = 0.25f;
    [Export] public float BlockAmount { get; set; } = 0f;
    [Export] public bool IsChisel { get; set; } = false;
    [Export] public string ToolType { get; set; } = "";
    [Export] public float ToolSpeed { get; set; } = 1f;
    [Export] public int ToolTier { get; set; } = 0;
    // NEW - tooltip stats. "Pixels": how many blocks/voxels this tool mines
    // per use, 1-8. CooldownSeconds: time between swings/uses.
    [Export] public int MiningPower { get; set; } = 1;
    [Export] public float CooldownSeconds { get; set; } = 1f;
    // Material ability carried by a crafted tool (looting, sharp, unbreaking, silk, speed).
    [Export] public string ToolTraitId { get; set; } = "";
    [Export] public float ToolTraitMagnitude { get; set; } = 0f;
    // Crafted tools can inherit separate abilities from their head, handle, and guard.
    // Entries use the stable format "traitId=magnitude"; legacy single-trait fields remain supported.
    [Export] public string[] ToolTraits { get; set; } = Array.Empty<string>();

    public float GetToolTraitMagnitude(string traitId)
    {
        if (string.IsNullOrWhiteSpace(traitId)) return 0f;
        float total = 0f;
        bool found = false;
        if (ToolTraits != null)
        {
            foreach (string entry in ToolTraits)
            {
                if (string.IsNullOrWhiteSpace(entry)) continue;
                int separator = entry.IndexOf('=');
                if (separator <= 0 || !TraitIdsMatch(entry.Substring(0, separator), traitId)) continue;
                if (float.TryParse(entry.Substring(separator + 1), NumberStyles.Float, CultureInfo.InvariantCulture, out float value))
                {
                    total += Mathf.Max(0f, value);
                    found = true;
                }
            }
        }
        if (found) return total;
        return TraitIdsMatch(ToolTraitId, traitId) ? Mathf.Max(0f, ToolTraitMagnitude) : 0f;
    }

    public string[] GetToolTraitIds()
    {
        var ids = new List<string>();
        if (ToolTraits != null)
        {
            foreach (string entry in ToolTraits)
            {
                if (string.IsNullOrWhiteSpace(entry)) continue;
                int separator = entry.IndexOf('=');
                string id = separator > 0 ? entry.Substring(0, separator) : entry;
                if (!string.IsNullOrWhiteSpace(id) && !ids.Exists(existing => TraitIdsMatch(existing, id)))
                    ids.Add(id);
            }
        }
        if (ids.Count == 0 && !string.IsNullOrWhiteSpace(ToolTraitId))
            ids.Add(ToolTraitId);
        return ids.ToArray();
    }

    private static bool TraitIdsMatch(string a, string b)
    {
        if (string.Equals(a, b, StringComparison.OrdinalIgnoreCase)) return true;
        // Keep saves and older item definitions using "looting" compatible with the current "looter" name.
        return (string.Equals(a, "looter", StringComparison.OrdinalIgnoreCase) || string.Equals(a, "looting", StringComparison.OrdinalIgnoreCase)) &&
               (string.Equals(b, "looter", StringComparison.OrdinalIgnoreCase) || string.Equals(b, "looting", StringComparison.OrdinalIgnoreCase));
    }
    [Export] public bool HasDurability { get; set; } = false;
    [Export] public bool CanIgnite { get; set; } = false;
    [Export] public int MaxDurability { get; set; } = 0;
    [Export] public bool IsConsumable { get; set; } = false;
    [Export] public float HealHealth { get; set; } = 0f;
    [Export] public float RestoreStamina { get; set; } = 0f;
    [Export] public float RestoreMana { get; set; } = 0f;
    [Export] public string SoundPickup { get; set; } = "";
    [Export] public string SoundDrop { get; set; } = "";
    [Export] public string SoundUse { get; set; } = "";
    [Export] public string SoundEquip { get; set; } = "";
}