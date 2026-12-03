using Godot;

// LoadingScreen
// Add a Node to your Test scene, attach this script.
// It creates its own CanvasLayer internally so it always renders on top.

public partial class LoadingScreen : Node
{
    private const int   ExtraFrames  = 20;
    private const float FadeDuration = 0.6f;

    private CanvasLayer _layer;
    private ColorRect   _bg;
    private BitmapFontLabel _titleLabel;
    private BitmapFontLabel _statusLabel;
    private ProgressBar     _progressBar;
    private BitmapFontLabel _progressLabel;

    private bool  _worldReadyReceived = false;
    private int   _extraFrameCount    = 0;
    private bool  _fading             = false;
    private float _fadeAlpha          = 1f;
    private int   _expectedChunks     = 0;

    public override void _Ready()
    {
        ProcessMode = ProcessModeEnum.Always;

        // Build CanvasLayer internally so it's guaranteed on top
        _layer            = new CanvasLayer();
        _layer.Layer      = 100;
        _layer.ProcessMode = ProcessModeEnum.Always;
        AddChild(_layer);

        BuildUI();
        GD.Print("LoadingScreen: UI built.");

        FreezePlayer(true);

        var cm = FindChunkManager();
        if (cm != null)
        {
            GD.Print($"LoadingScreen: Found ChunkManager. IsInitialLoadComplete={cm.IsInitialLoadComplete}");
            int rd  = cm.RenderDistance;
            int vrd = cm.VerticalRenderDistance;
            _expectedChunks = cm.InitialLoadTargetCount > 0
                ? cm.InitialLoadTargetCount
                : (rd * 2 + 1) * (rd * 2 + 1) * (vrd * 2 + 1);
            GD.Print($"LoadingScreen: Waiting for {_expectedChunks} nearby spawn chunks; distant chunks will stream in after entry.");

            cm.WorldReady += OnWorldReady;

            if (cm.IsInitialLoadComplete)
                OnWorldReady();
        }
        else
        {
            GD.PrintErr("LoadingScreen: ChunkManager NOT found! Skipping loading screen.");
            FreezePlayer(false);
            QueueFree();
        }
    }

    private void BuildUI()
    {
        _bg = new ColorRect();
        _bg.Color = new Color(0.05f, 0.05f, 0.07f, 1f);
        _bg.SetAnchorsAndOffsetsPreset(Control.LayoutPreset.FullRect);
        _layer.AddChild(_bg);

        // Match the main-menu loading overlay exactly: same centered
        // content bounds, spacing, title, status line, and progress bar.
        var content = new VBoxContainer();
        content.AnchorLeft = 0.2f;
        content.AnchorRight = 0.8f;
        content.AnchorTop = 0.38f;
        content.AnchorBottom = 0.62f;
        content.AddThemeConstantOverride("separation", 18);
        _layer.AddChild(content);

        _titleLabel = new BitmapFontLabel
        {
            Text = "BOX",
            PixelScale = 11,
            TextAlignment = HorizontalAlignment.Center,
            FontColor = Colors.White,
            SizeFlagsHorizontal = Control.SizeFlags.ExpandFill
        };
        content.AddChild(_titleLabel);

        _statusLabel = new BitmapFontLabel
        {
            Text = "Loading world...",
            PixelScale = 3,
            TextAlignment = HorizontalAlignment.Center,
            FontColor = new Color(0.8f, 0.8f, 0.8f),
            SizeFlagsHorizontal = Control.SizeFlags.ExpandFill
        };
        content.AddChild(_statusLabel);

        _progressBar = new ProgressBar
        {
            MinValue = 0,
            MaxValue = 100,
            Value = 0,
            ShowPercentage = false,
            CustomMinimumSize = new Vector2(0f, 18f),
            SizeFlagsHorizontal = Control.SizeFlags.ExpandFill
        };
        content.AddChild(_progressBar);

        // Reuse the single status row for chunk progress so the loading
        // screen has the same three-row layout as the menu overlay.
        _progressLabel = _statusLabel;
    }

    public override void _Process(double delta)
    {
        if (!_worldReadyReceived)
        {
            var cm = FindChunkManager();
            if (cm != null)
            {
                if (cm.InitialLoadTargetCount > 0)
                    _expectedChunks = cm.InitialLoadTargetCount;

                if (_expectedChunks <= 0)
                    return;

                int loaded = cm.InitialLoadTargetCount > 0
                    ? cm.InitialLoadedChunkCount
                    : CountLoadedChunks(cm);
                float pct  = Mathf.Clamp((float)loaded / _expectedChunks * 100f, 0f, 99f);
                _progressBar.Value   = pct;
                _progressLabel.Text  = $"Chunks: {loaded} / {_expectedChunks}";
            }
            return;
        }

        // Wait extra frames so meshes finish
        if (_extraFrameCount < ExtraFrames)
        {
            _extraFrameCount++;
            _progressBar.Value  = 100f;
            _progressLabel.Text = "Ready!";
            return;
        }

        if (!_fading)
        {
            _fading    = true;
            _fadeAlpha = 1f;
            FreezePlayer(false);
        }

        // Fade out all UI children
        _fadeAlpha -= (float)delta / FadeDuration;
        _fadeAlpha  = Mathf.Max(_fadeAlpha, 0f);

        foreach (Node child in _layer.GetChildren())
            if (child is CanvasItem ci)
                ci.Modulate = new Color(1f, 1f, 1f, _fadeAlpha);

        if (_fadeAlpha <= 0f)
            QueueFree();
    }

    private void OnWorldReady()
{
    GD.Print("LoadingScreen: WorldReady received.");
    _worldReadyReceived = true;
    _statusLabel.Text = "Almost there...";

    // Restore saved GameMode
    if (GameModeManager.Instance != null)
    {
        GameModeManager.Instance.LoadFromWorld();
    }

    RestorePlayerPosition();
}

    private void RestorePlayerPosition()
{
    var cm = FindChunkManager();
    if (cm == null) return;

    var player = FindPlayer();
    if (player == null) return;

    // =========================================================
    // POSITION
    // =========================================================

    var savedPos = cm.LoadPlayerPosition();

    if (savedPos.HasValue)
    {
        player.GlobalPosition = savedPos.Value;

        GD.Print(
            $"LoadingScreen: Player position restored to {savedPos.Value}"
        );
    }
    else
    {
        Vector3 spawnPosition = cm.GetWorldSpawnPosition();
        player.GlobalPosition = spawnPosition;

        GD.Print(
            $"LoadingScreen: No saved position. Spawned at world surface {spawnPosition}."
        );
    }

    // =========================================================
    // LOOK DIRECTION
    // =========================================================

    var savedLook = cm.LoadPlayerLook();

    if (savedLook.HasValue)
    {
        float yaw = savedLook.Value.X;
        float pitch = savedLook.Value.Y;

        // Player body = left/right
        player.Rotation = new Vector3(
            player.Rotation.X,
            yaw,
            player.Rotation.Z
        );

        // Camera = up/down
        if (player is Player playerScript)
        {
            var camera = playerScript.GetPlayerCamera();

            if (camera != null)
                camera.SetPitch(pitch);
        }

        GD.Print(
            $"LoadingScreen: Player look restored. " +
            $"Yaw={yaw}, Pitch={pitch}"
        );
    }
    else
    {
        GD.Print(
            "LoadingScreen: No saved look direction, using default."
        );
    }

    // The saved position is authoritative. Rebuild/re-prioritize the chunk
    // queue immediately around it so re-entering a world cannot leave the
    // initial terrain bubble centered on an earlier/default position.
    cm.RefreshChunksAroundPlayer();
}
    private void FreezePlayer(bool freeze)
    {
        var player = FindPlayer();
        if (player == null)
        {
            GD.Print($"LoadingScreen: FreezePlayer({freeze}) — player not found yet.");
            return;
        }

        player.ProcessMode = freeze ? ProcessModeEnum.Disabled : ProcessModeEnum.Inherit;

        if (!freeze && player is CharacterBody3D cb)
            cb.Velocity = Vector3.Zero;

        GD.Print($"LoadingScreen: Player {(freeze ? "frozen" : "unfrozen")}.");
    }

    private ChunkManager FindChunkManager()
        => GetTree().Root.FindChild("ChunkManager", true, false) as ChunkManager;

    private Node3D FindPlayer()
    {
        var found = GetTree().Root.FindChild("player", true, false)
                 ?? GetTree().Root.FindChild("Player", true, false);
        return found as Node3D;
    }

    private int CountLoadedChunks(ChunkManager cm)
    {
        int count = 0;
        foreach (var _ in cm.GetLoadedChunkPositions()) count++;
        return count;
    }
}