using Godot;

public partial class Player : CharacterBody3D
{
    private CanvasLayer _barricadePromptLayer;
    private BitmapFontLabel _barricadePromptLabel;
    private ProgressBar _barricadeProgressBar;
    private bool _barricadeHoldPending;
    private float _barricadeHoldTimer;
    private Vector3I _barricadeHoldPosition;

    private const float BarricadeRepairHoldSeconds = 0.85f;
    private const float BarricadeInteractionRange = 3.5f;
    private const int BarricadeRepairExperience = 10;

    private void BuildBarricadePromptUi()
    {
        if (_barricadePromptLayer != null)
            return;

        _barricadePromptLayer = new CanvasLayer
        {
            Name = "BarricadePromptLayer",
            Layer = 46
        };
        AddChild(_barricadePromptLayer);

        _barricadePromptLabel = new BitmapFontLabel
        {
            Name = "BarricadePrompt",
            Text = "Hold E to Repair Barricade  (+10 XP)",
            HorizontalAlignment = HorizontalAlignment.Center,
            VerticalAlignment = VerticalAlignment.Center,
            MouseFilter = Control.MouseFilterEnum.Ignore,
            Visible = false
        };
        _barricadePromptLabel.SetAnchorsPreset(Control.LayoutPreset.CenterBottom);
        _barricadePromptLabel.Position = new Vector2(-230f, -158f);
        _barricadePromptLabel.Size = new Vector2(460f, 34f);
        _barricadePromptLabel.AddThemeFontSizeOverride("font_size", 18);
        _barricadePromptLayer.AddChild(_barricadePromptLabel);

        _barricadeProgressBar = new ProgressBar
        {
            Name = "BarricadeRepairProgress",
            MinValue = 0,
            MaxValue = 1,
            Value = 0,
            ShowPercentage = false,
            MouseFilter = Control.MouseFilterEnum.Ignore,
            Visible = false
        };
        _barricadeProgressBar.SetAnchorsPreset(Control.LayoutPreset.CenterBottom);
        _barricadeProgressBar.Position = new Vector2(-75f, -123f);
        _barricadeProgressBar.Size = new Vector2(150f, 6f);
        _barricadeProgressBar.AddThemeStyleboxOverride(
            "background",
            new StyleBoxFlat { BgColor = new Color(0.08f, 0.08f, 0.08f, 0.95f) });
        _barricadeProgressBar.AddThemeStyleboxOverride(
            "fill",
            new StyleBoxFlat { BgColor = new Color(0.58f, 0.78f, 0.34f, 1f) });
        _barricadePromptLayer.AddChild(_barricadeProgressBar);
    }

    private bool TryGetAimedBarricade(
        out Vector3I bottomPosition,
        out BlockState lower,
        out BlockState upper)
    {
        bottomPosition = Vector3I.Zero;
        lower = BlockState.Air;
        upper = BlockState.Air;

        if (_rayCast == null || !_rayCast.IsColliding())
            return false;

        Node collider = _rayCast.GetCollider() as Node;
        if (collider == null || !collider.HasMeta("chunk"))
            return false;

        Chunk chunk = collider.GetMeta("chunk").AsGodotObject() as Chunk;
        ChunkManager cm = chunk?.GetParent() as ChunkManager;
        if (chunk == null || cm == null)
            return false;

        Vector3 hit = _rayCast.GetCollisionPoint() -
            _rayCast.GetCollisionNormal() * 0.001f;
        Vector3I hitPosition = new(
            Mathf.FloorToInt(hit.X),
            Mathf.FloorToInt(hit.Y),
            Mathf.FloorToInt(hit.Z));

        BlockState hitBlock = cm.GetBlockAtWorld(hitPosition);
        if (!BarricadeUtils.IsBarricade(hitBlock))
            return false;

        bottomPosition = BarricadeUtils.GetBottomPosition(hitPosition, hitBlock);
        lower = cm.GetBlockAtWorld(bottomPosition);
        upper = cm.GetBlockAtWorld(bottomPosition + Vector3I.Up);

        if (!BarricadeUtils.IsBarricade(lower) ||
            !BarricadeUtils.IsBarricade(upper))
            return false;

        Vector3 center = new(
            bottomPosition.X + 0.5f,
            bottomPosition.Y + 1f,
            bottomPosition.Z + 0.5f);
        return GlobalPosition.DistanceTo(center) <= BarricadeInteractionRange;
    }

    private bool TryBeginBarricadeRepairHold()
    {
        if (_barricadeHoldPending ||
            _inventoryOpen ||
            _containerOpen ||
            _creativeMenuOpen ||
            _chatOpen ||
            _pauseMenu?.IsOpen == true ||
            _stats?.IsDead == true ||
            GameModeManager.Instance?.IsStory == true)
            return false;

        if (!TryGetAimedBarricade(
                out Vector3I position,
                out BlockState lower,
                out _))
            return false;

        if (BarricadeUtils.GetPlankCount(lower) >= BarricadeUtils.MaxPlanks)
            return false;

        _barricadeHoldPending = true;
        _barricadeHoldTimer = 0f;
        _barricadeHoldPosition = position;

        if (_barricadeProgressBar != null)
        {
            _barricadeProgressBar.Value = 0;
            _barricadeProgressBar.Visible = true;
        }

        return true;
    }

    private void UpdateBarricadeInteraction(float delta)
    {
        bool hasBarricade = TryGetAimedBarricade(
            out Vector3I aimedPosition,
            out BlockState lower,
            out _);

        bool canRepair = hasBarricade &&
            BarricadeUtils.GetPlankCount(lower) < BarricadeUtils.MaxPlanks &&
            !_inventoryOpen && !_containerOpen && !_creativeMenuOpen &&
            !_chatOpen && _pauseMenu?.IsOpen != true &&
            _stats?.IsDead != true;

        if (_barricadePromptLabel != null)
            _barricadePromptLabel.Visible = canRepair && !_barricadeHoldPending;

        if (!_barricadeHoldPending)
            return;

        if (!canRepair ||
            aimedPosition != _barricadeHoldPosition ||
            !Input.IsKeyPressed(Key.E))
        {
            CancelBarricadeRepairHold();
            return;
        }

        Vector2 movement = Input.GetVector(
            "move_left", "move_right", "move_forward", "move_back");
        if (movement.LengthSquared() > 0.001f ||
            Input.IsActionPressed("jump") ||
            Velocity.LengthSquared() > 0.15f)
        {
            CancelBarricadeRepairHold();
            return;
        }

        _barricadeHoldTimer += delta;
        if (_barricadeProgressBar != null)
            _barricadeProgressBar.Value =
                Mathf.Clamp(_barricadeHoldTimer / BarricadeRepairHoldSeconds, 0f, 1f);

        if (_barricadeHoldTimer >= BarricadeRepairHoldSeconds)
            CompleteBarricadeRepair();
    }

    private void CancelBarricadeRepairHold()
    {
        _barricadeHoldPending = false;
        _barricadeHoldTimer = 0f;
        if (_barricadeProgressBar != null)
        {
            _barricadeProgressBar.Value = 0;
            _barricadeProgressBar.Visible = false;
        }
    }

    private void CompleteBarricadeRepair()
    {
        ChunkManager cm = ChunkManager.Instance;
        if (cm == null)
        {
            CancelBarricadeRepairHold();
            return;
        }

        BlockState lower = cm.GetBlockAtWorld(_barricadeHoldPosition);
        BlockState upper = cm.GetBlockAtWorld(_barricadeHoldPosition + Vector3I.Up);
        int currentPlanks = BarricadeUtils.GetPlankCount(lower);

        if (!BarricadeUtils.IsBarricade(lower) ||
            !BarricadeUtils.IsBarricade(upper) ||
            currentPlanks >= BarricadeUtils.MaxPlanks)
        {
            CancelBarricadeRepairHold();
            return;
        }

        int repairedPlanks = currentPlanks + 1;
        lower = BarricadeUtils.SetPlankCount(lower, repairedPlanks);
        upper = BarricadeUtils.SetPlankCount(upper, repairedPlanks);
        cm.SetBlockAtWorld(_barricadeHoldPosition, lower);
        cm.SetBlockAtWorld(_barricadeHoldPosition + Vector3I.Up, upper);

        // Survival uses XP during this test pass. The Zombies mode points
        // reward can be connected here when that mode is introduced.
        if (GameModeManager.Instance == null ||
            GameModeManager.Instance.IsSurvival)
        {
            _survivalProgression?.AddExperience(BarricadeRepairExperience);
            RefreshExperienceBar();
            ShowFeedback("Barricade repaired  +10 XP");
        }
        else
        {
            ShowFeedback("Barricade repaired");
        }

        _barricadeHoldPending = false;
        _barricadeHoldTimer = 0f;
        if (_barricadeProgressBar != null)
        {
            _barricadeProgressBar.Value = 1;
            _barricadeProgressBar.Visible = false;
        }
    }
}
