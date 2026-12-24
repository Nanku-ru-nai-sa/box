using Godot;
using System;

public partial class Player : CharacterBody3D
{
    private BitmapFontLabel _debrisPrompt;
    private bool TryGetDebris(out Vector3I pos, out int cost)
    {
        cost = 0;
        if (!TryGetCommandTarget(out pos) || ChunkManager.Instance == null) return false;
        var state = ChunkManager.Instance.GetBlockAtWorld(pos);
        if (!state.HasFeature("debris")) return false;
        foreach (string f in state.Features)
            if (f.StartsWith("debris_cost:") && int.TryParse(f.Substring(12), out int n)) cost = Math.Max(0,n);
        return true;
    }
    private void UpdateDebrisPrompt()
    {
        if (_debrisPrompt == null)
        {
            if (_barricadePromptLayer == null) return;
            _debrisPrompt = new BitmapFontLabel { HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center, MouseFilter = Control.MouseFilterEnum.Ignore };
            _barricadePromptLayer.AddChild(_debrisPrompt);
            _debrisPrompt.SetAnchorsPreset(Control.LayoutPreset.CenterBottom);
            _debrisPrompt.Position = new Vector2(-250,-195);
            _debrisPrompt.Size = new Vector2(500,34);
        }
        bool show = !_inventoryOpen && !_chatOpen && !_creativeMenuOpen && TryGetDebris(out _, out int cost);
        _debrisPrompt.Visible = show;
        if (show && TryGetDebris(out _, out int amount)) _debrisPrompt.Text = $"Press E to clear debris costs: {amount}";
    }
    private bool TryClearDebris()
    {
        if (!TryGetDebris(out var pos, out int cost)) return false;
        var cm = ChunkManager.Instance;
        var queue = new System.Collections.Generic.Queue<Vector3I>();
        var seen = new System.Collections.Generic.HashSet<Vector3I>();
        var cells = new System.Collections.Generic.List<Vector3I>();
        Vector3I[] dirs = { Vector3I.Up, Vector3I.Down, Vector3I.Left, Vector3I.Right, Vector3I.Forward, Vector3I.Back };
        queue.Enqueue(pos); seen.Add(pos);
        while (queue.Count > 0)
        {
            var p = queue.Dequeue();
            if (!cm.GetBlockAtWorld(p).HasFeature("debris")) continue;
            cells.Add(p);
            if (cells.Count > 32768) { ShowFeedback("Debris group too large."); return true; }
            foreach (var d in dirs) { var n = p + d; if (seen.Add(n)) queue.Enqueue(n); }
        }
        if (_survivalProgression == null || !_survivalProgression.TrySpendExperience(cost))
        { ShowFeedback("Not enough XP."); return true; }
        foreach (var p in cells) cm.SetBlockAtWorld(p, BlockState.Air);
        ShowFeedback($"Debris cleared (-{cost} XP).");
        return true;
    }
    private bool TryFireGameGun()
    {
        var slot = _inventory?.Slots[MainInvSize + _selectedSlot];
        if (slot == null || slot.IsEmpty || (slot.ItemId != "pistol" && slot.ItemId != "smg")) return false;
        if (_rayCast != null && _rayCast.IsColliding() && _rayCast.GetCollider() is Mob mob && mob.Health > 0)
            mob.TakeDamage(slot.ItemId == "pistol" ? 6f : 3f, GlobalPosition, this);
        return true;
    }
}
