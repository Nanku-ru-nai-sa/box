using Godot;
using System;
using System.Collections.Generic;

// Attach to the root node of res://Scenes/MainMenu.tscn
// Everything is built in code.

public partial class MainMenu : Control
{
    private const string GameScene = "res://Scenes/Test.tscn";
    // This dedicated map scene will be added when the first custom map is packaged.
    private const string ZombiesMapScenePath = "res://Scenes/Zombies/Map01.tscn";

    // Adventures
    private const string AdventuresTexturePath = "res://Assets/Textures/Adventures/";

    private static readonly string[] AdventureNames =
    {
        "Zombies",
        "Cookie Pizza",
        "Box Factory",
        "Blocks Kart"
    };

    private static readonly string[] AdventureImageNames =
    {
        "Zombies.png",
        "Cookie_Pizza.png",
        "Box_Factory.png",
        "Blocks_Kart.png"
    };

    // World creation options
    private static readonly string[] ThemeOptions      = { "Normal", "Only Forest", "Only Desert" };
    private static readonly string[] WorldSizeOptions  = { "8 -", "16 - Cozy", "32 - Small", "64 - Default", "128 - Large", "256 -" };
    private static readonly string[] StartBonusOptions = { "None" };
    private static readonly string[] TypeOptions       = { "Normal", "Flat", "Sky Islands", "One Block", "Chunk Test 9x9" };
    private static readonly string[] SeasonOptions     = { "Spring", "Summer", "Autumn", "Winter" };

    // Character creation options
    private static readonly string[] DifficultyOptions = { "Peaceful", "Easy", "Normal", "Hard" };
    private static readonly string[] RaceOptions = { "???", "Cat", "Bunny", "Bear" };
    private static readonly string[] ClassOptions = { "Saber", "Ranger", "Weaver" };

    private VBoxContainer _buttonCol;
    private Control _settingsPanel;
    private VBoxContainer _characterPanel;
    private VBoxContainer _worldSelectPanel;
    private Control _characterSelectPanel;
    private CharacterSelectWheelPanel _characterWheelPanel;
    private VBoxContainer _newWorldOptionsPanel;
    private VBoxContainer _newCharacterOptionsPanel;
    private Control _adventuresPanel;
    private Control _zombiesPanel;
    private Button _zombiesStartButton;
    private BitmapFontLabel _zombiesMapStatusLabel;

    private VBoxContainer _worldListContainer;
    private VBoxContainer _characterListContainer;

    private BitmapFontLabel _activeCharacterName;
    private BitmapFontLabel _activeCharacterDetails;
    private SubViewportContainer _activeCharacterPreviewContainer;
    private SubViewport _activeCharacterPreviewViewport;
    private Camera3D _activeCharacterPreviewCamera;
    private Node3D _activeCharacterPreviewPivot;
    private Node3D _activeCharacterHeadPivot;
    private bool _activeCharacterLookInitialized;
    private Node3D _activeCharacterRightShoulderPivot;
    private Node3D _activeCharacterRightElbowPivot;
    private float _activeCharacterWaveTimer;
    private const float ActiveCharacterWaveDuration = 1.5f;

    private ColorRect _worldLoadingOverlay;
    private bool _worldLoadStarted;

    private LineEdit _worldNameEdit;
    private LineEdit _worldSeedEdit;

    private CycleSelector _themeSelector      = new CycleSelector();
    private CycleSelector _worldSizeSelector  = new CycleSelector();
    private CycleSelector _startBonusSelector = new CycleSelector();
    private CycleSelector _typeSelector       = new CycleSelector();
    private CycleSelector _seasonSelector     = new CycleSelector();

    private LineEdit _characterNameEdit;
    private CycleSelector _charDifficultySelector = new CycleSelector();
    private CycleSelector _raceSelector = new CycleSelector();
    private CycleSelector _classSelector = new CycleSelector();
    private CycleSelector _skinSelector = new CycleSelector();
    private static readonly int[] NameColorWheelOrder = { 3, 2, 4, 0, 5, 1 };
    private readonly List<Button> _newCharacterNameColorSwatches = new();
    private BitmapFontLabel _newCharacterNameColorLabel;
    private string _newCharacterNameColor = "Blue";

    public override void _Ready()
    {
        Input.MouseMode = Input.MouseModeEnum.Visible;

        AnchorRight  = 1f;
        AnchorBottom = 1f;

        BuildUI();
    }

    private void BuildUI()
    {
        var bg = new ColorRect();
        bg.Color = new Color(0.05f, 0.05f, 0.05f, 1f);
        bg.AnchorRight = 1f;
        bg.AnchorBottom = 1f;
        AddChild(bg);

        var title = new BitmapFontLabel();
        title.Text = "BOX";
        title.HorizontalAlignment = HorizontalAlignment.Center;
        title.AnchorLeft = 0.5f;
        title.AnchorRight = 0.5f;
        title.AnchorTop = 0.15f;
        title.OffsetLeft = -200f;
        title.OffsetRight = 200f;
        title.AddThemeFontSizeOverride("font_size", 64);
        title.AddThemeColorOverride("font_color", new Color(1f, 1f, 1f));
        AddChild(title);

        // Left button column
        _buttonCol = new VBoxContainer();
        _buttonCol.AnchorLeft = 0.5f;
        _buttonCol.AnchorRight = 0.5f;
        _buttonCol.AnchorTop = 0.4f;
        _buttonCol.AnchorBottom = 0.85f;
        _buttonCol.OffsetLeft = -120f;
        _buttonCol.OffsetRight = 120f;
        _buttonCol.AddThemeConstantOverride("separation", 14);
        AddChild(_buttonCol);

        var worldsBtn = MakeButton("Worlds");
        var adventuresBtn = MakeButton("Adventures");
        var settingsBtn = MakeButton("Settings");
        var quitBtn = MakeButton("Quit");

        _buttonCol.AddChild(worldsBtn);
        _buttonCol.AddChild(adventuresBtn);
        _buttonCol.AddChild(settingsBtn);
        _buttonCol.AddChild(quitBtn);

        worldsBtn.Pressed += OnPlayPressed;
        adventuresBtn.Pressed += OnAdventuresPressed;

        settingsBtn.Pressed += () =>
        {
            _settingsPanel.Visible = true;
            SetMainScreenVisible(false);
        };

        quitBtn.Pressed += () => GetTree().Quit();

        // Right-side character panel
        _characterPanel = BuildCharacterPanel();
        AddChild(_characterPanel);
        // Build the preview only after its parent is inside the scene tree.
        BuildActiveCharacterPreview();

        // Settings
        _settingsPanel = new SettingsPanel(() =>
        {
            _settingsPanel.Visible = false;
            SetMainScreenVisible(true);
        });

        AddChild(_settingsPanel);
        _settingsPanel.Visible = false;

        // World select
        _worldSelectPanel = BuildWorldSelectPanel();
        AddChild(_worldSelectPanel);
        _worldSelectPanel.Visible = false;

        // New World options
        _newWorldOptionsPanel = BuildNewWorldOptionsPanel();
        AddChild(_newWorldOptionsPanel);
        _newWorldOptionsPanel.Visible = false;

        // Character select
        _characterSelectPanel = BuildCharacterSelectPanel();
        AddChild(_characterSelectPanel);
        _characterSelectPanel.Visible = false;

        // New Character options
        _newCharacterOptionsPanel = BuildNewCharacterOptionsPanel();
        AddChild(_newCharacterOptionsPanel);
        _newCharacterOptionsPanel.Visible = false;

        // Adventures
        _adventuresPanel = BuildAdventuresPanel();
        AddChild(_adventuresPanel);
        _adventuresPanel.Visible = false;

        // Zombies map selection
        _zombiesPanel = BuildZombiesPanel();
        AddChild(_zombiesPanel);
        _zombiesPanel.Visible = false;

        RefreshCharacterPanel();
    }

    private void SetMainScreenVisible(bool visible)
    {
        _buttonCol.Visible = visible;

        // Keep the live miniature character preview present while browsing
        // Worlds, Adventures, and Settings. Only the main button column hides.
        _characterPanel.Visible = true;
    }

    private void OnPlayPressed()
    {
        RefreshWorldList();
        _worldSelectPanel.Visible = true;
        SetMainScreenVisible(false);
    }

    // ── Adventures ──────────────────────────────────────────────────────────

    private void OnAdventuresPressed()
    {
        _adventuresPanel.Visible = true;
        SetMainScreenVisible(false);
    }

    private Control BuildAdventuresPanel()
    {
        var root = new VBoxContainer();

        root.AnchorLeft = 0.5f;
        root.AnchorRight = 0.5f;
        root.AnchorTop = 0.5f;
        root.AnchorBottom = 0.5f;

        root.OffsetLeft = -430f;
        root.OffsetRight = 430f;
        root.OffsetTop = -330f;
        root.OffsetBottom = 330f;

        root.AddThemeConstantOverride("separation", 18);

        // Title
        var title = new BitmapFontLabel();
        title.Text = "ADVENTURES";
        title.HorizontalAlignment = HorizontalAlignment.Center;
        title.AddThemeFontSizeOverride("font_size", 32);

        root.AddChild(title);

        // ---------------------------------------------------------
        // Adventure card grid
        // ---------------------------------------------------------

        var grid = new GridContainer();

        grid.Columns = 2;

        grid.AddThemeConstantOverride("h_separation", 20);
        grid.AddThemeConstantOverride("v_separation", 20);

        // Center the entire 2x2 grid
        grid.SizeFlagsHorizontal = Control.SizeFlags.ShrinkCenter;

        for (int i = 0; i < AdventureNames.Length; i++)
        {
            var card = BuildAdventureCard(
                AdventureNames[i],
                AdventureImageNames[i],
                i
            );

            grid.AddChild(card);
        }

        root.AddChild(grid);

        // ---------------------------------------------------------
        // Back button
        // ---------------------------------------------------------

        var bottomRow = new HBoxContainer();
        bottomRow.AddThemeConstantOverride("separation", 8);
        bottomRow.Alignment = BoxContainer.AlignmentMode.Center;

        var backBtn = MakeButton("Back");

        backBtn.Pressed += () =>
        {
            _adventuresPanel.Visible = false;
            SetMainScreenVisible(true);
        };

        bottomRow.AddChild(backBtn);
        root.AddChild(bottomRow);

        return root;
    }

    private Button BuildAdventureCard(
        string gameName,
        string imageName,
        int adventureIndex)
    {
        var card = new BitmapFontButton();

        // Square card
        card.CustomMinimumSize = new Vector2(300f, 300f);
        card.ClipText = false;

        // ---------------------------------------------------------
        // Main card content
        // ---------------------------------------------------------

        var content = new VBoxContainer();

        content.MouseFilter = Control.MouseFilterEnum.Ignore;
        content.SetAnchorsAndOffsetsPreset(Control.LayoutPreset.FullRect);

        content.AddThemeConstantOverride("separation", 4);

        // ---------------------------------------------------------
        // Screenshot with real padding
        // ---------------------------------------------------------

        var imageMargin = new MarginContainer();

        imageMargin.AddThemeConstantOverride("margin_left", 12);
        imageMargin.AddThemeConstantOverride("margin_right", 12);
        imageMargin.AddThemeConstantOverride("margin_top", 12);
        imageMargin.AddThemeConstantOverride("margin_bottom", 4);

        imageMargin.CustomMinimumSize = new Vector2(0f, 175f);
        imageMargin.SizeFlagsHorizontal = Control.SizeFlags.ExpandFill;
        imageMargin.MouseFilter = Control.MouseFilterEnum.Ignore;

        var image = new TextureRect();

        image.ExpandMode = TextureRect.ExpandModeEnum.IgnoreSize;
        image.StretchMode = TextureRect.StretchModeEnum.KeepAspectCentered;
        image.SizeFlagsHorizontal = Control.SizeFlags.ExpandFill;
        image.SizeFlagsVertical = Control.SizeFlags.ExpandFill;
        image.MouseFilter = Control.MouseFilterEnum.Ignore;

        string imagePath = AdventuresTexturePath + imageName;

        if (ResourceLoader.Exists(imagePath))
        {
            var texture = GD.Load<Texture2D>(imagePath);

            if (texture != null)
            {
                image.Texture = texture;
            }
            else
            {
                SetAdventurePlaceholder(image, "No Preview");
            }
        }
        else
        {
            SetAdventurePlaceholder(image, "No Preview");
        }

        imageMargin.AddChild(image);
        content.AddChild(imageMargin);

        // ---------------------------------------------------------
        // Game name
        // ---------------------------------------------------------

        var nameLabel = new BitmapFontLabel();

        nameLabel.Text = gameName;
        nameLabel.HorizontalAlignment = HorizontalAlignment.Center;
        nameLabel.VerticalAlignment = VerticalAlignment.Center;

        nameLabel.AddThemeFontSizeOverride("font_size", 20);
        nameLabel.CustomMinimumSize = new Vector2(0f, 40f);

        nameLabel.MouseFilter = Control.MouseFilterEnum.Ignore;

        content.AddChild(nameLabel);

        card.AddChild(content);

        // Zombies is currently the only actual adventure.
        // The other three are placeholders for now.

        if (adventureIndex == 0)
        {
            card.Pressed += OnZombiesPressed;
        }
        else
        {
            card.Pressed += () =>
            {
                GD.Print(
                    $"[Adventures] {gameName} selected - not implemented yet."
                );
            };
        }

        return card;
    }

    private void SetAdventurePlaceholder(TextureRect image, string text)
    {
        var placeholder = new ColorRect();

        placeholder.Color = new Color(
            0.12f,
            0.12f,
            0.12f,
            1f
        );

        placeholder.SetAnchorsAndOffsetsPreset(
            Control.LayoutPreset.FullRect
        );

        placeholder.MouseFilter = Control.MouseFilterEnum.Ignore;

        image.AddChild(placeholder);

        var label = new BitmapFontLabel();

        label.Text = text;
        label.HorizontalAlignment = HorizontalAlignment.Center;
        label.VerticalAlignment = VerticalAlignment.Center;

        label.SetAnchorsAndOffsetsPreset(
            Control.LayoutPreset.FullRect
        );

        label.AddThemeColorOverride(
            "font_color",
            new Color(0.5f, 0.5f, 0.5f)
        );

        label.MouseFilter = Control.MouseFilterEnum.Ignore;

        placeholder.AddChild(label);
    }

    private void OnZombiesPressed()
    {
        _adventuresPanel.Visible = false;
        _zombiesPanel.Visible = true;
        SetMainScreenVisible(false);
        _zombiesPanel.MoveToFront();
    }

    // ── Zombies ──────────────────────────────────────────────────────────────

    private Control BuildZombiesPanel()
    {
        var root = new VBoxContainer
        {
            Name = "ZombiesMenuPanel"
        };

        root.AnchorLeft = 0.5f;
        root.AnchorRight = 0.5f;
        root.AnchorTop = 0.5f;
        root.AnchorBottom = 0.5f;
        root.OffsetLeft = -510f;
        root.OffsetRight = 510f;
        root.OffsetTop = -330f;
        root.OffsetBottom = 330f;
        root.AddThemeConstantOverride("separation", 16);

        var header = new VBoxContainer();
        header.AddThemeConstantOverride("separation", 3);

        var title = new BitmapFontLabel
        {
            Text = "ZOMBIES",
            HorizontalAlignment = HorizontalAlignment.Center
        };
        title.AddThemeFontSizeOverride("font_size", 42);
        title.AddThemeColorOverride("font_color", new Color(0.88f, 0.84f, 0.73f));
        header.AddChild(title);

        var subtitle = new BitmapFontLabel
        {
            Text = "ROUND-BASED SURVIVAL",
            HorizontalAlignment = HorizontalAlignment.Center
        };
        subtitle.AddThemeFontSizeOverride("font_size", 13);
        subtitle.AddThemeColorOverride("font_color", new Color(0.64f, 0.58f, 0.47f));
        header.AddChild(subtitle);
        root.AddChild(header);

        var divider = new ColorRect
        {
            Color = new Color(0.43f, 0.31f, 0.21f, 1f),
            CustomMinimumSize = new Vector2(0f, 2f),
            MouseFilter = Control.MouseFilterEnum.Ignore
        };
        root.AddChild(divider);

        var selectLabel = new BitmapFontLabel
        {
            Text = "SELECT A MAP",
            HorizontalAlignment = HorizontalAlignment.Left
        };
        selectLabel.AddThemeFontSizeOverride("font_size", 18);
        selectLabel.AddThemeColorOverride("font_color", new Color(0.82f, 0.78f, 0.68f));
        root.AddChild(selectLabel);

        var contentRow = new HBoxContainer();
        contentRow.SizeFlagsVertical = Control.SizeFlags.ExpandFill;
        contentRow.AddThemeConstantOverride("separation", 22);

        // One selectable map card for the first custom Zombies map.
        var mapCard = new BitmapFontButton
        {
            Text = "",
            ClipText = false,
            CustomMinimumSize = new Vector2(560f, 390f),
            SizeFlagsVertical = Control.SizeFlags.ExpandFill
        };
        mapCard.AddThemeStyleboxOverride(
            "normal",
            new StyleBoxFlat
            {
                BgColor = new Color(0.075f, 0.075f, 0.075f, 1f),
                BorderColor = new Color(0.48f, 0.34f, 0.21f, 1f),
                BorderWidthLeft = 2,
                BorderWidthTop = 2,
                BorderWidthRight = 2,
                BorderWidthBottom = 2
            });
        mapCard.AddThemeStyleboxOverride(
            "hover",
            new StyleBoxFlat
            {
                BgColor = new Color(0.11f, 0.095f, 0.075f, 1f),
                BorderColor = new Color(0.78f, 0.58f, 0.29f, 1f),
                BorderWidthLeft = 2,
                BorderWidthTop = 2,
                BorderWidthRight = 2,
                BorderWidthBottom = 2
            });

        var cardContent = new VBoxContainer
        {
            MouseFilter = Control.MouseFilterEnum.Ignore
        };
        cardContent.SetAnchorsAndOffsetsPreset(Control.LayoutPreset.FullRect);
        cardContent.AddThemeConstantOverride("separation", 6);

        var imageMargin = new MarginContainer
        {
            CustomMinimumSize = new Vector2(0f, 285f),
            SizeFlagsHorizontal = Control.SizeFlags.ExpandFill,
            MouseFilter = Control.MouseFilterEnum.Ignore
        };
        imageMargin.AddThemeConstantOverride("margin_left", 12);
        imageMargin.AddThemeConstantOverride("margin_right", 12);
        imageMargin.AddThemeConstantOverride("margin_top", 12);
        imageMargin.AddThemeConstantOverride("margin_bottom", 4);

        var mapImage = new TextureRect
        {
            ExpandMode = TextureRect.ExpandModeEnum.IgnoreSize,
            StretchMode = TextureRect.StretchModeEnum.KeepAspectCentered,
            SizeFlagsHorizontal = Control.SizeFlags.ExpandFill,
            SizeFlagsVertical = Control.SizeFlags.ExpandFill,
            MouseFilter = Control.MouseFilterEnum.Ignore
        };

        string previewPath = AdventuresTexturePath + "Zombies.png";
        if (ResourceLoader.Exists(previewPath))
            mapImage.Texture = GD.Load<Texture2D>(previewPath);
        if (mapImage.Texture == null)
            SetAdventurePlaceholder(mapImage, "MAP PREVIEW\nCOMING SOON");

        imageMargin.AddChild(mapImage);
        cardContent.AddChild(imageMargin);

        var mapName = new BitmapFontLabel
        {
            Text = "MAP 01  //  CUSTOM",
            HorizontalAlignment = HorizontalAlignment.Center,
            MouseFilter = Control.MouseFilterEnum.Ignore
        };
        mapName.AddThemeFontSizeOverride("font_size", 22);
        mapName.AddThemeColorOverride("font_color", new Color(0.9f, 0.84f, 0.69f));
        cardContent.AddChild(mapName);

        var selectedLabel = new BitmapFontLabel
        {
            Text = "SELECTED",
            HorizontalAlignment = HorizontalAlignment.Center,
            MouseFilter = Control.MouseFilterEnum.Ignore
        };
        selectedLabel.AddThemeFontSizeOverride("font_size", 13);
        selectedLabel.AddThemeColorOverride("font_color", new Color(0.72f, 0.56f, 0.29f));
        cardContent.AddChild(selectedLabel);

        mapCard.AddChild(cardContent);
        contentRow.AddChild(mapCard);

        // Map information and the solo launch action.
        var detailsPanel = new PanelContainer
        {
            CustomMinimumSize = new Vector2(360f, 0f),
            SizeFlagsVertical = Control.SizeFlags.ExpandFill
        };
        detailsPanel.AddThemeStyleboxOverride(
            "panel",
            new StyleBoxFlat
            {
                BgColor = new Color(0.055f, 0.055f, 0.055f, 1f),
                BorderColor = new Color(0.25f, 0.22f, 0.18f, 1f),
                BorderWidthLeft = 1,
                BorderWidthTop = 1,
                BorderWidthRight = 1,
                BorderWidthBottom = 1
            });

        var detailsMargin = new MarginContainer();
        detailsMargin.AddThemeConstantOverride("margin_left", 18);
        detailsMargin.AddThemeConstantOverride("margin_right", 18);
        detailsMargin.AddThemeConstantOverride("margin_top", 18);
        detailsMargin.AddThemeConstantOverride("margin_bottom", 18);

        var details = new VBoxContainer();
        details.AddThemeConstantOverride("separation", 14);

        var detailsHeading = new BitmapFontLabel
        {
            Text = "MAP DETAILS",
            HorizontalAlignment = HorizontalAlignment.Left
        };
        detailsHeading.AddThemeFontSizeOverride("font_size", 18);
        detailsHeading.AddThemeColorOverride("font_color", new Color(0.82f, 0.78f, 0.68f));
        details.AddChild(detailsHeading);

        var customMapLabel = new BitmapFontLabel
        {
            Text = "CUSTOM MAP",
            HorizontalAlignment = HorizontalAlignment.Left
        };
        customMapLabel.AddThemeFontSizeOverride("font_size", 25);
        customMapLabel.AddThemeColorOverride("font_color", new Color(0.9f, 0.84f, 0.69f));
        details.AddChild(customMapLabel);

        _zombiesMapStatusLabel = new BitmapFontLabel
        {
            Text = ResourceLoader.Exists(ZombiesMapScenePath)
                ? "MAP READY"
                : "BUILD IN PROGRESS",
            HorizontalAlignment = HorizontalAlignment.Left
        };
        _zombiesMapStatusLabel.AddThemeFontSizeOverride("font_size", 15);
        _zombiesMapStatusLabel.AddThemeColorOverride(
            "font_color",
            ResourceLoader.Exists(ZombiesMapScenePath)
                ? new Color(0.48f, 0.78f, 0.42f)
                : new Color(0.82f, 0.58f, 0.27f));
        details.AddChild(_zombiesMapStatusLabel);

        var description = new VBoxContainer();
        description.AddThemeConstantOverride("separation", 4);
        foreach (string descriptionLine in new[]
        {
            "SURVIVE THE WAVES",
            "EARN POINTS",
            "UNLOCK NEW AREAS"
        })
        {
            var descriptionLabel = new BitmapFontLabel
            {
                Text = descriptionLine,
                HorizontalAlignment = HorizontalAlignment.Left
            };
            descriptionLabel.AddThemeFontSizeOverride("font_size", 14);
            descriptionLabel.AddThemeColorOverride(
                "font_color",
                new Color(0.68f, 0.68f, 0.66f));
            description.AddChild(descriptionLabel);
        }
        details.AddChild(description);

        var modeLabel = new BitmapFontLabel
        {
            Text = "GAME MODE",
            HorizontalAlignment = HorizontalAlignment.Left
        };
        modeLabel.AddThemeFontSizeOverride("font_size", 13);
        modeLabel.AddThemeColorOverride("font_color", new Color(0.58f, 0.55f, 0.49f));
        details.AddChild(modeLabel);

        var soloLabel = new BitmapFontLabel
        {
            Text = "SOLO",
            HorizontalAlignment = HorizontalAlignment.Left
        };
        soloLabel.AddThemeFontSizeOverride("font_size", 21);
        soloLabel.AddThemeColorOverride("font_color", new Color(0.9f, 0.84f, 0.69f));
        details.AddChild(soloLabel);

        var actionSpacer = new Control
        {
            SizeFlagsVertical = Control.SizeFlags.ExpandFill,
            MouseFilter = Control.MouseFilterEnum.Ignore
        };
        details.AddChild(actionSpacer);

        _zombiesStartButton = MakeButton("START SOLO");
        _zombiesStartButton.SizeFlagsHorizontal = Control.SizeFlags.ExpandFill;
        _zombiesStartButton.Disabled = !ResourceLoader.Exists(ZombiesMapScenePath);
        _zombiesStartButton.Pressed += StartZombiesMap;
        details.AddChild(_zombiesStartButton);

        if (!ResourceLoader.Exists(ZombiesMapScenePath))
        {
            var pendingLabel = new BitmapFontLabel
            {
                Text = "MAP SCENE NOT ADDED YET",
                HorizontalAlignment = HorizontalAlignment.Center
            };
            pendingLabel.AddThemeFontSizeOverride("font_size", 11);
            pendingLabel.AddThemeColorOverride("font_color", new Color(0.55f, 0.53f, 0.49f));
            details.AddChild(pendingLabel);
        }

        detailsMargin.AddChild(details);
        detailsPanel.AddChild(detailsMargin);
        contentRow.AddChild(detailsPanel);
        root.AddChild(contentRow);

        var bottomRow = new HBoxContainer
        {
            Alignment = BoxContainer.AlignmentMode.Center
        };
        var backButton = MakeButton("BACK");
        backButton.Pressed += () =>
        {
            _zombiesPanel.Visible = false;
            _adventuresPanel.Visible = true;
            SetMainScreenVisible(false);
            _adventuresPanel.MoveToFront();
        };
        bottomRow.AddChild(backButton);
        root.AddChild(bottomRow);

        return root;
    }

    private void StartZombiesMap()
    {
        if (!ResourceLoader.Exists(ZombiesMapScenePath))
            return;

        Error result = GetTree().ChangeSceneToFile(ZombiesMapScenePath);
        if (result != Error.Ok)
            GD.PrintErr($"[MainMenu] Could not open Zombies map scene: {result}");
    }

    // ── Character panel (right side) ────────────────────────────────────────

    private VBoxContainer BuildCharacterPanel()
{
    var vbox = new VBoxContainer();

    // Narrower character panel
    vbox.AnchorLeft   = 0.84f;
    vbox.AnchorRight  = 0.96f;
    vbox.AnchorTop    = 0.35f;
    vbox.AnchorBottom = 0.75f;

    vbox.AddThemeConstantOverride("separation", 10);

    // Live 3D preview using the exact same player model as the inventory.
    _activeCharacterPreviewContainer = new SubViewportContainer();
    _activeCharacterPreviewContainer.CustomMinimumSize = new Vector2(140f, 220f);
    _activeCharacterPreviewContainer.SizeFlagsHorizontal = Control.SizeFlags.ExpandFill;
    _activeCharacterPreviewContainer.Stretch = true;
    _activeCharacterPreviewContainer.MouseFilter = Control.MouseFilterEnum.Stop;
    _activeCharacterPreviewContainer.GuiInput += OnActiveCharacterPreviewGuiInput;
    vbox.AddChild(_activeCharacterPreviewContainer);

        _activeCharacterName = new BitmapFontLabel();

        _activeCharacterName.HorizontalAlignment =
            HorizontalAlignment.Center;

        _activeCharacterName.AddThemeFontSizeOverride(
            "font_size",
            18
        );

        vbox.AddChild(_activeCharacterName);

        _activeCharacterDetails = new BitmapFontLabel
        {
            HorizontalAlignment = HorizontalAlignment.Center,
            VerticalAlignment = VerticalAlignment.Center
        };
        _activeCharacterDetails.AddThemeFontSizeOverride("font_size", 9);
        _activeCharacterDetails.AddThemeColorOverride("font_color", new Color(0.68f, 0.76f, 0.86f));
        vbox.AddChild(_activeCharacterDetails);

        // Leave a small pixel-art spacer between the character details and
        // the Switch button so the control does not crowd the name.
        vbox.AddChild(new Control
        {
            CustomMinimumSize = new Vector2(0f, 6f),
            MouseFilter = Control.MouseFilterEnum.Ignore
        });

        var switchBtn = MakeButton("Switch");

        switchBtn.Pressed += () =>
        {
            RefreshCharacterList();

            // Character wheel is exclusive: close Worlds before displaying it.
            _worldSelectPanel.Visible = false;
            _newWorldOptionsPanel.Visible = false;
            _adventuresPanel.Visible = false;
            if (_zombiesPanel != null)
                _zombiesPanel.Visible = false;
            _characterSelectPanel.Visible = true;
            SetMainScreenVisible(false);
            _characterSelectPanel.MoveToFront();
        };

        vbox.AddChild(switchBtn);

        return vbox;
    }

    private void BuildActiveCharacterPreview()
    {
        if (_activeCharacterPreviewContainer == null)
            return;

        var viewport = new SubViewport();
        _activeCharacterPreviewViewport = viewport;
        viewport.Size = new Vector2I(280, 440);
        viewport.TransparentBg = true;
        viewport.RenderTargetUpdateMode = SubViewport.UpdateMode.Always;
        viewport.World3D = new World3D();

        var environment = new Godot.Environment();
        environment.BackgroundMode = Godot.Environment.BGMode.Canvas;
        environment.AmbientLightSource = Godot.Environment.AmbientSource.Color;
        environment.AmbientLightColor = Colors.White;
        environment.AmbientLightEnergy = 0.85f;

        var worldEnvironment = new WorldEnvironment();
        worldEnvironment.Environment = environment;
        viewport.AddChild(worldEnvironment);
        _activeCharacterPreviewContainer.AddChild(viewport);

        _activeCharacterPreviewPivot = new Node3D
        {
            Name = "MenuCharacterPreviewPivot"
        };
        viewport.AddChild(_activeCharacterPreviewPivot);
        RebuildActiveCharacterPreviewModel();

        var camera = new Camera3D();
        _activeCharacterPreviewCamera = camera;
        // Keep the character at its normal preview scale; UI layering must
        // handle overlap rather than zooming the model out to fit.
        camera.Fov = 34f;
        camera.Position = new Vector3(0f, 0.12f, -4.75f);
        viewport.AddChild(camera);
        camera.LookAt(Vector3.Zero, Vector3.Up);
        camera.Current = true;

        var light = new DirectionalLight3D();
        light.RotationDegrees = new Vector3(-25f, -25f, 0f);
        light.LightEnergy = 1.5f;
        viewport.AddChild(light);
    }

    private void RebuildActiveCharacterPreviewModel()
    {
        if (_activeCharacterPreviewPivot == null ||
            !GodotObject.IsInstanceValid(_activeCharacterPreviewPivot))
            return;

        foreach (Node child in _activeCharacterPreviewPivot.GetChildren())
        {
            _activeCharacterPreviewPivot.RemoveChild(child);
            child.QueueFree();
        }

        _activeCharacterHeadPivot = null;
        _activeCharacterRightShoulderPivot = null;
        _activeCharacterRightElbowPivot = null;
        _activeCharacterLookInitialized = false;
        _activeCharacterWaveTimer = 0f;

        CharacterMeta activeCharacter = null;
        if (SaveManager.Instance != null &&
            !string.IsNullOrWhiteSpace(SaveManager.Instance.ActiveCharacterId))
        {
            activeCharacter = SaveManager.Instance.LoadCharacterMeta(
                SaveManager.Instance.ActiveCharacterId);
        }

        PackedScene playerScene =
            PlayerModelAppearance.LoadModelForRace(activeCharacter?.Race);
        if (playerScene == null)
        {
            GD.PrintErr("[MainMenu] Could not load player character preview.");
            return;
        }

        Node3D model = playerScene.Instantiate<Node3D>();
        PlayerModelAppearance.ApplySkin(
            model, activeCharacter?.Race ?? "Human", activeCharacter?.Skin ?? 0);
        PlayerModelAppearance.ApplyMatte(model);
        model.Position = new Vector3(0f, -0.9f, 0f);
        _activeCharacterPreviewPivot.AddChild(model);

        Node3D playerParts = model.FindChild("player", true, false) as Node3D;
        Node3D bones = model.FindChild("bones", true, false) as Node3D;
        if (bones != null)
            bones.Visible = false;

        if (playerParts != null)
        {
            BuildActiveCharacterRightArmPivots(playerParts);
            Node3D headNode = playerParts.FindChild("head", true, false) as Node3D;
            if (headNode != null)
            {
                Node3D[] faceParts =
                {
                    headNode,
                    playerParts.FindChild("left eye", true, false) as Node3D,
                    playerParts.FindChild("left pupil", true, false) as Node3D,
                    playerParts.FindChild("right eye", true, false) as Node3D,
                    playerParts.FindChild("right pupil", true, false) as Node3D
                };

                Vector3 pivotInHead = Vector3.Zero;
                if (headNode is MeshInstance3D headMesh && headMesh.Mesh != null)
                {
                    Aabb bounds = headMesh.GetAabb();
                    pivotInHead = new Vector3(
                        bounds.GetCenter().X,
                        bounds.Position.Y,
                        bounds.GetCenter().Z
                    );
                }

                Vector3 pivotInModel = model.ToLocal(headNode.ToGlobal(pivotInHead));
                _activeCharacterHeadPivot = new Node3D
                {
                    Name = "MenuPreviewHeadPivot"
                };
                model.AddChild(_activeCharacterHeadPivot);
                _activeCharacterHeadPivot.Position = pivotInModel;
                PlayerModelAppearance.AttachRaceEarsToHeadPivot(
                    playerParts, headNode, _activeCharacterHeadPivot);

                foreach (Node3D facePart in faceParts)
                {
                    if (facePart != null && GodotObject.IsInstanceValid(facePart))
                    {
                        // Imported GLTF nodes carry an owner from the source scene.
                        // Clear it before moving the node under our runtime pivot.
                        facePart.Owner = null;
                        facePart.Reparent(_activeCharacterHeadPivot, true);
                    }
                }
            }
        }
    }

    private void BuildActiveCharacterRightArmPivots(Node3D playerParts)
    {
        Node3D rightBicep = (playerParts.FindChild("right bicep", true, false) ??
                             playerParts.FindChild("right arm", true, false)) as Node3D;
        Node3D rightHand = playerParts.FindChild("right hand", true, false) as Node3D;
        if (rightBicep == null || rightHand == null)
            return;

        _activeCharacterRightShoulderPivot = CreateActiveCharacterLimbPivot(
            playerParts, null, "MenuPreviewRightShoulderPivot",
            new Vector3(0.25f, 1.5f, 0f), rightBicep);
        _activeCharacterRightElbowPivot = CreateActiveCharacterLimbPivot(
            playerParts, _activeCharacterRightShoulderPivot, "MenuPreviewRightElbowPivot",
            new Vector3(0.34375f, 1.125f, 0f), rightHand);
    }

    private Node3D CreateActiveCharacterLimbPivot(
        Node3D playerParts,
        Node3D parentPivot,
        string pivotName,
        Vector3 jointPosition,
        Node3D mesh)
    {
        Node3D pivot = new Node3D { Name = pivotName };
        Node3D pivotParent = parentPivot ?? playerParts;
        pivotParent.AddChild(pivot);
        Vector3 jointWorldPosition = playerParts.ToGlobal(jointPosition);
        pivot.Position = pivotParent.ToLocal(jointWorldPosition);
        mesh.Owner = null;
        mesh.Reparent(pivot, true);
        return pivot;
    }

    private void OnActiveCharacterPreviewGuiInput(InputEvent @event)
    {
        if (@event is InputEventMouseButton mouseButton &&
            mouseButton.ButtonIndex == MouseButton.Left &&
            mouseButton.Pressed)
        {
            _activeCharacterWaveTimer = ActiveCharacterWaveDuration;
            AcceptEvent();
        }
    }

    private void UpdateActiveCharacterWave(float delta)
    {
        if (_activeCharacterRightShoulderPivot == null ||
            _activeCharacterRightElbowPivot == null)
            return;

        if (_activeCharacterWaveTimer > 0f)
            _activeCharacterWaveTimer = Mathf.Max(0f, _activeCharacterWaveTimer - delta);

        float progress = 1f - _activeCharacterWaveTimer / ActiveCharacterWaveDuration;
        float envelope = _activeCharacterWaveTimer > 0f
            ? Mathf.Sin(progress * Mathf.Pi)
            : 0f;
        float wave = Mathf.Sin((float)Time.GetTicksMsec() * 0.018f);

        Vector3 shoulderTarget = new Vector3(
            0.18f * envelope,
            0f,
            1.72f * envelope);
        Vector3 elbowTarget = new Vector3(
            0.72f * envelope,
            0f,
            wave * 0.72f * envelope);

        float weight = 1f - Mathf.Exp(-delta * 14f);
        _activeCharacterRightShoulderPivot.Rotation = new Vector3(
            Mathf.LerpAngle(_activeCharacterRightShoulderPivot.Rotation.X, shoulderTarget.X, weight),
            Mathf.LerpAngle(_activeCharacterRightShoulderPivot.Rotation.Y, shoulderTarget.Y, weight),
            Mathf.LerpAngle(_activeCharacterRightShoulderPivot.Rotation.Z, shoulderTarget.Z, weight));
        _activeCharacterRightElbowPivot.Rotation = new Vector3(
            Mathf.LerpAngle(_activeCharacterRightElbowPivot.Rotation.X, elbowTarget.X, weight),
            Mathf.LerpAngle(_activeCharacterRightElbowPivot.Rotation.Y, elbowTarget.Y, weight),
            Mathf.LerpAngle(_activeCharacterRightElbowPivot.Rotation.Z, elbowTarget.Z, weight));
    }

    public override void _Process(double delta)
    {
        if (_activeCharacterPreviewPivot == null ||
            _activeCharacterPreviewContainer == null ||
            !_characterPanel.Visible ||
            _activeCharacterPreviewCamera == null ||
            _activeCharacterPreviewViewport == null)
            return;

        // Use the same viewport-ray targeting and gentle follow as the
        // inventory character preview. The player looks toward the real
        // mouse position even when the cursor is outside the preview.
        Rect2 previewRect = _activeCharacterPreviewContainer.GetGlobalRect();
        if (previewRect.Size.X <= 0f || previewRect.Size.Y <= 0f)
            return;

        Vector2 mouse = GetViewport().GetMousePosition();
        Vector2 previewMouse = new Vector2(
            (mouse.X - previewRect.Position.X) / previewRect.Size.X *
                _activeCharacterPreviewViewport.Size.X,
            (mouse.Y - previewRect.Position.Y) / previewRect.Size.Y *
                _activeCharacterPreviewViewport.Size.Y
        );

        Vector3 headWorld = _activeCharacterHeadPivot != null &&
            IsInstanceValid(_activeCharacterHeadPivot)
                ? _activeCharacterHeadPivot.GlobalPosition
                : _activeCharacterPreviewPivot.GlobalPosition +
                    new Vector3(0f, 1.35f, 0f);

        Vector3 cameraBack = _activeCharacterPreviewCamera.GlobalBasis.Z.Normalized();
        Vector3 lookPlanePoint = headWorld + cameraBack * 2.0f;
        Vector3 rayOrigin = _activeCharacterPreviewCamera.ProjectRayOrigin(previewMouse);
        Vector3 rayDirection = _activeCharacterPreviewCamera.ProjectRayNormal(previewMouse);
        float denominator = rayDirection.Dot(cameraBack);

        if (Mathf.Abs(denominator) < 0.0001f)
            return;

        float rayDistance = (lookPlanePoint - rayOrigin).Dot(cameraBack) / denominator;
        Vector3 mouseTarget = rayOrigin + rayDirection * rayDistance;
        Vector3 lookDirection = mouseTarget - headWorld;

        float horizontalDistance = new Vector2(
            lookDirection.X,
            lookDirection.Z
        ).Length();

        float totalYaw = -Mathf.Atan2(lookDirection.X, -lookDirection.Z);
        float totalPitch = Mathf.Atan2(lookDirection.Y, horizontalDistance);

        totalYaw = Mathf.Clamp(totalYaw, -1.05f, 1.05f);
        totalPitch = Mathf.Clamp(totalPitch, -0.7f, 0.7f);

        float bodyYaw = totalYaw * 0.25f;
        float headYaw = totalYaw - bodyYaw;
        float weight = _activeCharacterLookInitialized
            ? 1f - Mathf.Exp(-(float)delta * 6.5f)
            : 1f;

        Vector3 bodyRotation = _activeCharacterPreviewPivot.Rotation;
        bodyRotation.Y = _activeCharacterLookInitialized
            ? Mathf.LerpAngle(bodyRotation.Y, bodyYaw, weight)
            : bodyYaw;
        _activeCharacterPreviewPivot.Rotation = bodyRotation;

        if (_activeCharacterHeadPivot != null &&
            IsInstanceValid(_activeCharacterHeadPivot))
        {
            Vector3 headRotation = _activeCharacterHeadPivot.Rotation;
            headRotation.X = _activeCharacterLookInitialized
                ? Mathf.LerpAngle(headRotation.X, totalPitch, weight)
                : totalPitch;
            headRotation.Y = _activeCharacterLookInitialized
                ? Mathf.LerpAngle(headRotation.Y, headYaw, weight)
                : headYaw;
            _activeCharacterHeadPivot.Rotation = headRotation;
        }

        _activeCharacterLookInitialized = true;
        UpdateActiveCharacterWave((float)delta);
    }

    private void RefreshCharacterPanel()
    {
        var characters = SaveManager.Instance.ListCharacters();

        if (string.IsNullOrEmpty(
                SaveManager.Instance.ActiveCharacterId)
            && characters.Count > 0)
        {
            SaveManager.Instance.SetActiveCharacter(
                characters[0].Id
            );
        }

        if (string.IsNullOrEmpty(
                SaveManager.Instance.ActiveCharacterId))
        {
            _activeCharacterName.Text = "No Character";
            _activeCharacterName.FontColor = Colors.White;
            if (_activeCharacterDetails != null)
                _activeCharacterDetails.Text = "";

            RebuildActiveCharacterPreviewModel();
            return;
        }

        var meta = SaveManager.Instance.LoadCharacterMeta(
            SaveManager.Instance.ActiveCharacterId
        );

        if (meta == null)
        {
            _activeCharacterName.Text = "No Character";
            _activeCharacterName.FontColor = Colors.White;
            if (_activeCharacterDetails != null)
                _activeCharacterDetails.Text = "";
            RebuildActiveCharacterPreviewModel();
            return;
        }

        _activeCharacterName.Text = meta.DisplayName;
        _activeCharacterName.FontColor = CharacterNamePalette.GetColor(meta.NameColor);
        if (_activeCharacterDetails != null)
        {
            string race = string.IsNullOrWhiteSpace(meta.Race) ? "Human" : meta.Race;
            string characterClass = string.IsNullOrWhiteSpace(meta.Class) ? "Saber" : meta.Class;
            if (characterClass.Equals("Archer", StringComparison.OrdinalIgnoreCase))
                characterClass = "Ranger";
            string raceDisplay = race.Equals("Human", StringComparison.OrdinalIgnoreCase) ? "???" : race;
            _activeCharacterDetails.Text =
                $"{raceDisplay.ToUpper()}  /  {characterClass.ToUpper()}";
        }

        RebuildActiveCharacterPreviewModel();
    }

    // ── World select ─────────────────────────────────────────────────────────

    private VBoxContainer BuildWorldSelectPanel()
    {
        var vbox = new VBoxContainer();

        vbox.AnchorLeft = 0.5f;
        vbox.AnchorRight = 0.5f;
        vbox.AnchorTop = 0.5f;
        vbox.AnchorBottom = 0.5f;

        vbox.OffsetLeft = -260f;
        vbox.OffsetRight = 260f;
        vbox.OffsetTop = -220f;
        vbox.OffsetBottom = 220f;

        vbox.AddThemeConstantOverride("separation", 12);

        var title = new BitmapFontLabel();

        title.Text = "Select World";
        title.HorizontalAlignment = HorizontalAlignment.Center;
        title.AddThemeFontSizeOverride("font_size", 20);

        vbox.AddChild(title);

        _worldListContainer = new VBoxContainer();
        _worldListContainer.AddThemeConstantOverride(
            "separation",
            8
        );

        vbox.AddChild(_worldListContainer);

        var bottomRow = new HBoxContainer();

        bottomRow.AddThemeConstantOverride(
            "separation",
            8
        );

        var backBtn = MakeButton("Back");

        backBtn.Pressed += () =>
        {
            _worldSelectPanel.Visible = false;
            SetMainScreenVisible(true);
        };

        var spacer = new Control();
        spacer.SizeFlagsHorizontal =
            Control.SizeFlags.ExpandFill;

        var newWorldBtn = MakeButton("New World");

        newWorldBtn.Pressed += OnNewWorldPressed;

        bottomRow.AddChild(backBtn);
        bottomRow.AddChild(spacer);
        bottomRow.AddChild(newWorldBtn);

        vbox.AddChild(bottomRow);

        return vbox;
    }


    private async void BeginWorldLoading()
    {
        if (_worldLoadStarted)
            return;

        _worldLoadStarted = true;
        ShowWorldLoadingOverlay();

        // Let the loading UI render before the scene resource starts loading.
        await ToSignal(GetTree(), SceneTree.SignalName.ProcessFrame);

        Error requestResult = ResourceLoader.LoadThreadedRequest(GameScene);
        if (requestResult != Error.Ok)
        {
            GD.PrintErr($"[MainMenu] Threaded world load request failed: {requestResult}");
            GetTree().ChangeSceneToFile(GameScene);
            return;
        }

        ResourceLoader.ThreadLoadStatus status;
        do
        {
            await ToSignal(GetTree(), SceneTree.SignalName.ProcessFrame);
            status = ResourceLoader.LoadThreadedGetStatus(GameScene);
        }
        while (status == ResourceLoader.ThreadLoadStatus.InProgress);

        if (status != ResourceLoader.ThreadLoadStatus.Loaded)
        {
            GD.PrintErr($"[MainMenu] World scene failed to load: {status}");
            _worldLoadStarted = false;
            if (_worldLoadingOverlay != null)
                _worldLoadingOverlay.QueueFree();
            return;
        }

        PackedScene packedWorld = ResourceLoader.LoadThreadedGet(GameScene) as PackedScene;
        if (packedWorld == null)
        {
            GD.PrintErr("[MainMenu] Loaded world scene was not a PackedScene.");
            _worldLoadStarted = false;
            if (_worldLoadingOverlay != null)
                _worldLoadingOverlay.QueueFree();
            return;
        }

        GetTree().ChangeSceneToPacked(packedWorld);
    }

    private void ShowWorldLoadingOverlay()
    {
        _worldLoadingOverlay = new ColorRect();
        _worldLoadingOverlay.Color = new Color(0.05f, 0.05f, 0.07f, 1f);
        _worldLoadingOverlay.SetAnchorsAndOffsetsPreset(Control.LayoutPreset.FullRect);
        _worldLoadingOverlay.MouseFilter = Control.MouseFilterEnum.Stop;
        _worldLoadingOverlay.ZIndex = 4096;
        _worldLoadingOverlay.ZAsRelative = false;
        AddChild(_worldLoadingOverlay);

        var content = new VBoxContainer();
        content.AnchorLeft = 0.2f;
        content.AnchorRight = 0.8f;
        content.AnchorTop = 0.38f;
        content.AnchorBottom = 0.62f;
        content.AddThemeConstantOverride("separation", 18);
        _worldLoadingOverlay.AddChild(content);

        var title = new BitmapFontLabel
        {
            Text = "BOX",
            PixelScale = 11,
            TextAlignment = HorizontalAlignment.Center,
            FontColor = Colors.White,
            SizeFlagsHorizontal = Control.SizeFlags.ExpandFill
        };
        content.AddChild(title);

        var status = new BitmapFontLabel
        {
            Text = "Loading world...",
            PixelScale = 3,
            TextAlignment = HorizontalAlignment.Center,
            FontColor = new Color(0.8f, 0.8f, 0.8f),
            SizeFlagsHorizontal = Control.SizeFlags.ExpandFill
        };
        content.AddChild(status);

        // The actual chunk-loading scene owns the single progress bar.
        // This overlay only covers the threaded scene load.

    }

    // Keeps the real LineEdit for keyboard input, but draws its visible
    // text and placeholder with the same bitmap font used by the menus.
    private LineEdit CreateBitmapFontInput(string placeholder)
    {
        var edit = new LineEdit();
        edit.PlaceholderText = placeholder;
        edit.CustomMinimumSize = new Vector2(0f, 32f);
        edit.AddThemeColorOverride("font_color", new Color(0f, 0f, 0f, 0f));
        edit.AddThemeColorOverride("font_placeholder_color", new Color(0f, 0f, 0f, 0f));
        edit.AddThemeColorOverride("font_selected_color", new Color(0f, 0f, 0f, 0f));
        edit.AddThemeColorOverride("caret_color", new Color(1f, 1f, 1f, 0f));

        var display = new BitmapFontLabel
        {
            PixelScale = 3,
            HorizontalAlignment = HorizontalAlignment.Left,
            VerticalAlignment = VerticalAlignment.Center,
            FontColor = new Color(0.9f, 0.9f, 0.9f),
            MouseFilter = Control.MouseFilterEnum.Ignore
        };
        display.SetAnchorsAndOffsetsPreset(Control.LayoutPreset.FullRect);
        display.OffsetLeft = 8f;
        display.OffsetRight = -8f;
        edit.AddChild(display);

        void RefreshDisplay(string value)
        {
            bool empty = string.IsNullOrEmpty(value);
            display.Text = empty ? placeholder : value;
            display.FontColor = empty
                ? new Color(0.48f, 0.48f, 0.48f)
                : new Color(0.92f, 0.92f, 0.92f);
        }

        edit.TextChanged += RefreshDisplay;
        RefreshDisplay(edit.Text);
        return edit;
    }

    private void SetBitmapFontInputText(LineEdit edit, string value)
    {
        if (edit == null) return;
        edit.Text = value ?? "";

        var display = edit.GetChildCount() > 0 ? edit.GetChild(0) as BitmapFontLabel : null;
        if (display == null) return;

        bool empty = string.IsNullOrEmpty(edit.Text);
        display.Text = empty ? edit.PlaceholderText : edit.Text;
        display.FontColor = empty
            ? new Color(0.48f, 0.48f, 0.48f)
            : new Color(0.92f, 0.92f, 0.92f);
    }

    private void RefreshWorldList()
    {
        foreach (Node child in _worldListContainer.GetChildren())
            child.QueueFree();

        foreach (WorldMeta world in SaveManager.Instance.ListWorlds())
        {
            var row = new HBoxContainer();

            row.AddThemeConstantOverride(
                "separation",
                8
            );

            // Keep the original wide world-selection button. The world
            // name is rendered inside it, aligned to the left.
            var selectBtn = new BitmapFontButton();
            selectBtn.Text = world.DisplayName;
            selectBtn.CustomMinimumSize = new Vector2(280f, 44f);
            selectBtn.SizeFlagsHorizontal = Control.SizeFlags.ExpandFill;
            selectBtn.CaptionAlignment = HorizontalAlignment.Left;
            selectBtn.AddThemeFontSizeOverride("font_size", 16);

            selectBtn.Pressed += () =>
            {
                SaveManager.Instance.SetActiveWorld(
                    world.Id
                );

                BeginWorldLoading();
            };

            var deleteBtn = new BitmapFontButton();

            deleteBtn.Text = "X";
            deleteBtn.CustomMinimumSize =
                new Vector2(44f, 44f);

            deleteBtn.AddThemeFontSizeOverride(
                "font_size",
                16
            );

            deleteBtn.Pressed += () =>
            {
                ConfirmDelete(
                    world.DisplayName,
                    () =>
                    {
                        SaveManager.Instance.DeleteWorld(
                            world.Id
                        );

                        RefreshWorldList();
                    }
                );
            };

            row.AddChild(selectBtn);
            row.AddChild(deleteBtn);

            _worldListContainer.AddChild(row);
        }
    }

    // ── New World options screen ────────────────────────────────────────────

    private VBoxContainer BuildNewWorldOptionsPanel()
    {
        var vbox = new VBoxContainer();

        vbox.AnchorLeft = 0.5f;
        vbox.AnchorRight = 0.5f;
        vbox.AnchorTop = 0.5f;
        vbox.AnchorBottom = 0.5f;

        vbox.OffsetLeft = -260f;
        vbox.OffsetRight = 260f;
        vbox.OffsetTop = -270f;
        vbox.OffsetBottom = 270f;

        vbox.AddThemeConstantOverride(
            "separation",
            14
        );

        var title = new BitmapFontLabel();

        title.Text = "New World";
        title.HorizontalAlignment =
            HorizontalAlignment.Center;

        title.AddThemeFontSizeOverride(
            "font_size",
            20
        );

        vbox.AddChild(title);

        var nameLbl = new BitmapFontLabel();

        nameLbl.Text = "World Name";

        vbox.AddChild(nameLbl);

        _worldNameEdit = CreateBitmapFontInput("My World");
        vbox.AddChild(_worldNameEdit);

        var seedLbl = new BitmapFontLabel();

        seedLbl.Text = "Seed";

        vbox.AddChild(seedLbl);

        _worldSeedEdit = CreateBitmapFontInput("Leave blank for random");
        vbox.AddChild(_worldSeedEdit);

        var grid = new GridContainer();

        grid.Columns = 2;

        grid.AddThemeConstantOverride(
            "h_separation",
            24
        );

        grid.AddThemeConstantOverride(
            "v_separation",
            14
        );

        grid.AddChild(
            _themeSelector.Build(
                "Biome Theme",
                ThemeOptions
            )
        );

        grid.AddChild(
            _startBonusSelector.Build(
                "Start Bonus",
                StartBonusOptions
            )
        );

        grid.AddChild(
            _worldSizeSelector.Build(
                "Size",
                WorldSizeOptions
            )
        );

        grid.AddChild(
            _typeSelector.Build(
                "Type",
                TypeOptions
            )
        );

        grid.AddChild(
            _seasonSelector.Build(
                "Season",
                SeasonOptions,
                showLockToggle: true
            )
        );

        vbox.AddChild(grid);

        var bottomRow = new HBoxContainer();

        bottomRow.AddThemeConstantOverride(
            "separation",
            8
        );

        var backBtn = MakeButton("Back");

        backBtn.Pressed += () =>
        {
            _newWorldOptionsPanel.Visible = false;
            _worldSelectPanel.Visible = true;
        };

        var spacer = new Control();

        spacer.SizeFlagsHorizontal =
            Control.SizeFlags.ExpandFill;

        var createBtn = MakeButton("Create");

        createBtn.Pressed += OnCreateWorldConfirmed;

        bottomRow.AddChild(backBtn);
        bottomRow.AddChild(spacer);
        bottomRow.AddChild(createBtn);

        vbox.AddChild(bottomRow);

        return vbox;
    }

    private void OnNewWorldPressed()
    {
        SetBitmapFontInputText(_worldNameEdit, "");
        SetBitmapFontInputText(_worldSeedEdit, "");

        _themeSelector.Reset();
        _worldSizeSelector.SetOptions(WorldSizeOptions, "64 - Default");
        _startBonusSelector.Reset();
        _typeSelector.Reset();
        _seasonSelector.Reset();

        _worldSelectPanel.Visible = false;
        _newWorldOptionsPanel.Visible = true;
    }

    private void OnCreateWorldConfirmed()
    {
        string worldName =
            string.IsNullOrWhiteSpace(
                _worldNameEdit.Text
            )
                ? "New World"
                : _worldNameEdit.Text;

        long seed;

        if (!long.TryParse(
                _worldSeedEdit.Text,
                out seed))
        {
            seed = new Random().NextInt64();
        }

        var world = SaveManager.Instance.CreateWorld(
            worldName,
            seed,
            _themeSelector.CurrentValue,
            _startBonusSelector.CurrentValue,
            _typeSelector.CurrentValue,
            _seasonSelector.CurrentValue,
            _seasonSelector.IsLocked,
            _worldSizeSelector.CurrentValue switch
            {
                "8 -" => 8,
                "16 - Cozy" => 16,
                "32 - Small" => 32,
                "128 - Large" => 128,
                "256 -" => 256,
                _ => 64
            }
        );

        SaveManager.Instance.SetActiveWorld(
            world.Id
        );

        BeginWorldLoading();
    }

    // ── New Character options screen ────────────────────────────────────────

    private VBoxContainer BuildNewCharacterOptionsPanel()
    {
        var vbox = new VBoxContainer();

        vbox.AnchorLeft = 0.5f;
        vbox.AnchorRight = 0.5f;
        vbox.AnchorTop = 0.5f;
        vbox.AnchorBottom = 0.5f;

        vbox.OffsetLeft = -260f;
        vbox.OffsetRight = 260f;
        vbox.OffsetTop = -260f;
        vbox.OffsetBottom = 260f;

        vbox.AddThemeConstantOverride(
            "separation",
            14
        );

        var title = new BitmapFontLabel();

        title.Text = "New Character";

        title.HorizontalAlignment =
            HorizontalAlignment.Center;

        title.AddThemeFontSizeOverride(
            "font_size",
            20
        );

        vbox.AddChild(title);

        var nameLbl = new BitmapFontLabel();

        nameLbl.Text = "Character Name";

        vbox.AddChild(nameLbl);

        _characterNameEdit = CreateBitmapFontInput("My Character");
        vbox.AddChild(_characterNameEdit);

        // Character creation options
        var grid = new GridContainer();

        grid.Columns = 2;

        grid.AddThemeConstantOverride(
            "h_separation",
            24
        );

        grid.AddThemeConstantOverride(
            "v_separation",
            14
        );

        grid.AddChild(
            _raceSelector.Build(
                "Race",
                RaceOptions
            )
        );
        _raceSelector.ValueChanged += _ => RefreshSkinOptionsForSelectedRace();

        grid.AddChild(
            _skinSelector.Build(
                "Skin",
                GetSkinOptionsForRace("Human")
            )
        );

        grid.AddChild(
            _classSelector.Build(
                "Class",
                ClassOptions
            )
        );

        grid.AddChild(
            _charDifficultySelector.Build(
                "Difficulty",
                DifficultyOptions
            )
        );

        vbox.AddChild(grid);
        vbox.AddChild(BuildNewCharacterNameColorPicker());

        var identityNote = new BitmapFontLabel
        {
            Text = "RACE SHAPES YOUR LOOK  |  CLASS PROVIDES PERKS, NOT RESTRICTIONS",
            HorizontalAlignment = HorizontalAlignment.Center,
            VerticalAlignment = VerticalAlignment.Center
        };
        identityNote.AddThemeFontSizeOverride("font_size", 9);
        identityNote.AddThemeColorOverride("font_color", new Color(0.68f, 0.72f, 0.78f));
        vbox.AddChild(identityNote);

        // Bottom buttons
        var bottomRow = new HBoxContainer();

        bottomRow.AddThemeConstantOverride(
            "separation",
            8
        );

        var backBtn = MakeButton("Back");

        backBtn.Pressed += () =>
        {
            _newCharacterOptionsPanel.Visible = false;
            _characterSelectPanel.Visible = true;
        };

        var spacer = new Control();

        spacer.SizeFlagsHorizontal =
            Control.SizeFlags.ExpandFill;

        var createBtn = MakeButton("Create");

        createBtn.Pressed +=
            OnCreateCharacterConfirmed;

        bottomRow.AddChild(backBtn);
        bottomRow.AddChild(spacer);
        bottomRow.AddChild(createBtn);

        vbox.AddChild(bottomRow);

        return vbox;
    }

    private Control BuildNewCharacterNameColorPicker()
    {
        var picker = new Control
        {
            CustomMinimumSize = new Vector2(220f, 142f),
            SizeFlagsHorizontal = Control.SizeFlags.ShrinkCenter,
            MouseFilter = Control.MouseFilterEnum.Stop
        };

        var title = new BitmapFontLabel
        {
            Text = "NAME COLOR",
            AnchorLeft = 0f,
            AnchorRight = 1f,
            AnchorTop = 0f,
            AnchorBottom = 0f,
            OffsetTop = 0f,
            OffsetBottom = 18f,
            HorizontalAlignment = HorizontalAlignment.Center,
            VerticalAlignment = VerticalAlignment.Center,
            MouseFilter = Control.MouseFilterEnum.Ignore
        };
        title.AddThemeFontSizeOverride("font_size", 11);
        title.AddThemeColorOverride("font_color", new Color(0.88f, 0.92f, 0.98f));
        picker.AddChild(title);

        var wheel = new Control
        {
            AnchorLeft = 0.5f,
            AnchorRight = 0.5f,
            AnchorTop = 0f,
            AnchorBottom = 0f,
            OffsetLeft = -64f,
            OffsetRight = 64f,
            OffsetTop = 14f,
            OffsetBottom = 118f,
            MouseFilter = Control.MouseFilterEnum.Ignore
        };
        picker.AddChild(wheel);

        const float center = 52f;
        const float radius = 39f;
        for (int wheelPosition = 0; wheelPosition < NameColorWheelOrder.Length; wheelPosition++)
        {
            int colorIndex = NameColorWheelOrder[wheelPosition];
            float angle = -Mathf.Pi * 0.5f + Mathf.Tau * wheelPosition / NameColorWheelOrder.Length;
            Vector2 offset = new Vector2(Mathf.Cos(angle) * radius, Mathf.Sin(angle) * radius);

            var swatch = new Button
            {
                Position = new Vector2(center + offset.X - 12f, center + offset.Y - 12f),
                Size = new Vector2(24f, 24f),
                CustomMinimumSize = new Vector2(24f, 24f),
                TooltipText = CharacterNamePalette.GetName(colorIndex),
                FocusMode = Control.FocusModeEnum.None
            };
            bool selected = CharacterNamePalette.GetName(colorIndex) == _newCharacterNameColor;
            swatch.AddThemeStyleboxOverride("normal", MakeNameColorSwatchStyle(
                CharacterNamePalette.GetColor(colorIndex),
                selected ? Colors.White : new Color(0.02f, 0.04f, 0.08f),
                selected ? 4 : 2));
            swatch.AddThemeStyleboxOverride("hover", MakeNameColorSwatchStyle(
                CharacterNamePalette.GetColor(colorIndex).Lightened(0.16f), Colors.White, 3));
            swatch.AddThemeStyleboxOverride("pressed", MakeNameColorSwatchStyle(
                CharacterNamePalette.GetColor(colorIndex).Darkened(0.12f), Colors.White, 3));
            swatch.Pressed += () => SetNewCharacterNameColor(CharacterNamePalette.GetName(colorIndex));
            wheel.AddChild(swatch);
            _newCharacterNameColorSwatches.Add(swatch);
        }

        _newCharacterNameColorLabel = new BitmapFontLabel
        {
            AnchorLeft = 0f,
            AnchorRight = 1f,
            AnchorTop = 1f,
            AnchorBottom = 1f,
            OffsetTop = -22f,
            OffsetBottom = -2f,
            HorizontalAlignment = HorizontalAlignment.Center,
            VerticalAlignment = VerticalAlignment.Center,
            MouseFilter = Control.MouseFilterEnum.Ignore
        };
        _newCharacterNameColorLabel.AddThemeFontSizeOverride("font_size", 10);
        picker.AddChild(_newCharacterNameColorLabel);
        SetNewCharacterNameColor(_newCharacterNameColor);

        return picker;
    }

    private void SetNewCharacterNameColor(string colorName)
    {
        if (!CharacterNamePalette.TryGetName(colorName, out string normalizedColor))
            normalizedColor = "Blue";

        _newCharacterNameColor = normalizedColor;
        Color selectedColor = CharacterNamePalette.GetColor(normalizedColor);

        if (_newCharacterNameColorLabel != null)
        {
            _newCharacterNameColorLabel.Text = normalizedColor.ToUpperInvariant();
            _newCharacterNameColorLabel.FontColor = selectedColor;
        }

        for (int i = 0; i < _newCharacterNameColorSwatches.Count; i++)
        {
            int colorIndex = NameColorWheelOrder[i];
            bool selected = CharacterNamePalette.GetName(colorIndex) == normalizedColor;
            _newCharacterNameColorSwatches[i].AddThemeStyleboxOverride("normal",
                MakeNameColorSwatchStyle(
                    CharacterNamePalette.GetColor(colorIndex),
                    selected ? Colors.White : new Color(0.02f, 0.04f, 0.08f),
                    selected ? 4 : 2));
        }
    }

    private static StyleBoxFlat MakeNameColorSwatchStyle(Color fill, Color border, int borderWidth)
    {
        return new StyleBoxFlat
        {
            BgColor = fill,
            BorderColor = border,
            BorderWidthTop = borderWidth,
            BorderWidthBottom = borderWidth,
            BorderWidthLeft = borderWidth,
            BorderWidthRight = borderWidth,
            CornerRadiusTopLeft = 16,
            CornerRadiusTopRight = 16,
            CornerRadiusBottomLeft = 16,
            CornerRadiusBottomRight = 16,
            ContentMarginLeft = 0f,
            ContentMarginRight = 0f,
            ContentMarginTop = 0f,
            ContentMarginBottom = 0f
        };
    }

    private void OnNewCharacterPressed()
    {
        SetBitmapFontInputText(_characterNameEdit, "");

        _charDifficultySelector.Reset();
        _raceSelector.Reset();
        _classSelector.Reset();
        RefreshSkinOptionsForSelectedRace();
        SetNewCharacterNameColor("Blue");

        _characterSelectPanel.Visible = false;
        _newCharacterOptionsPanel.Visible = true;
    }

    private string[] GetSkinOptionsForRace(string race)
    {
        int[] skins = PlayerModelAppearance.GetAvailableSkinsForRace(race);
        if (skins == null || skins.Length == 0)
            return new[] { "0" };

        var options = new string[skins.Length];
        for (int i = 0; i < skins.Length; i++)
            options[i] = skins[i].ToString();

        return options;
    }

    private void RefreshSkinOptionsForSelectedRace()
    {
        if (_skinSelector == null)
            return;

        string race = _raceSelector.CurrentValue == "???"
            ? "Human"
            : _raceSelector.CurrentValue;

        _skinSelector.SetOptions(GetSkinOptionsForRace(race), "0");
    }

    private void OnCreateCharacterConfirmed()
    {
        string charName =
            string.IsNullOrWhiteSpace(
                _characterNameEdit.Text
            )
                ? "New Character"
                : _characterNameEdit.Text;

        string selectedRace = _raceSelector.CurrentValue == "???"
            ? "Human"
            : _raceSelector.CurrentValue;
        int.TryParse(_skinSelector.CurrentValue, out int selectedSkin);

        // These legacy character-level toggles are no longer creator options.
        // Their saved fields remain for compatibility with existing characters.
        var character =
            SaveManager.Instance.CreateCharacter(
                charName,
                "Off",
                "Off",
                "Survival",
                _charDifficultySelector.CurrentValue,
                selectedRace,
                _classSelector.CurrentValue,
                selectedSkin,
                _newCharacterNameColor
            );

        SaveManager.Instance.SetActiveCharacter(
            character.Id
        );

        _newCharacterOptionsPanel.Visible = false;

        SetMainScreenVisible(true);

        RefreshCharacterPanel();
    }

    // ── Small reusable "< Value >" cycling control ──────────────────────────

    private class CycleSelector
    {
        private string[] _options;
        private int _index;
        private BitmapFontLabel _valueLabel;
        private Button _lockBtn;

        public string CurrentValue =>
            _options != null && _options.Length > 0
                ? _options[Mathf.Clamp(_index, 0, _options.Length - 1)]
                : "0";

        public bool IsLocked { get; private set; } = false;
        public event Action<string> ValueChanged;

        public void SetOptions(string[] options, string preferredValue = null)
        {
            _options = options != null && options.Length > 0
                ? options
                : new[] { "0" };

            _index = Array.IndexOf(_options, preferredValue ?? "");
            if (_index < 0)
                _index = 0;

            if (_valueLabel != null)
                _valueLabel.Text = CurrentValue;
        }

        public void Reset()
        {
            _index = 0;
            IsLocked = false;

            if (_valueLabel != null)
                _valueLabel.Text = CurrentValue;

            if (_lockBtn != null)
                _lockBtn.Text = "🔓";
        }

        public VBoxContainer Build(
            string title,
            string[] options,
            bool showLockToggle = false)
        {
            _options = options;
            _index = 0;

            var vbox = new VBoxContainer();

            vbox.AddThemeConstantOverride(
                "separation",
                4
            );

            var titleLbl = new BitmapFontLabel();

            titleLbl.Text = title;

            titleLbl.HorizontalAlignment =
                HorizontalAlignment.Center;

            titleLbl.AddThemeFontSizeOverride(
                "font_size",
                14
            );

            vbox.AddChild(titleLbl);

            var row = new HBoxContainer();

            row.AddThemeConstantOverride(
                "separation",
                6
            );

            row.Alignment =
                BoxContainer.AlignmentMode.Center;

            var leftBtn = new BitmapFontButton();

            leftBtn.Text = "<";
            leftBtn.CustomMinimumSize =
                new Vector2(32f, 32f);

            leftBtn.Pressed += () =>
            {
                _index =
                    (_index - 1 + _options.Length)
                    % _options.Length;

                _valueLabel.Text =
                    CurrentValue;
                ValueChanged?.Invoke(CurrentValue);
            };

            _valueLabel = new BitmapFontLabel();

            _valueLabel.Text =
                CurrentValue;

            _valueLabel.HorizontalAlignment =
                HorizontalAlignment.Center;

            _valueLabel.CustomMinimumSize =
                new Vector2(110f, 0f);

            var rightBtn = new BitmapFontButton();

            rightBtn.Text = ">";
            rightBtn.CustomMinimumSize =
                new Vector2(32f, 32f);

            rightBtn.Pressed += () =>
            {
                _index =
                    (_index + 1)
                    % _options.Length;

                _valueLabel.Text =
                    CurrentValue;
                ValueChanged?.Invoke(CurrentValue);
            };

            row.AddChild(leftBtn);
            row.AddChild(_valueLabel);
            row.AddChild(rightBtn);

            if (showLockToggle)
            {
                _lockBtn = new BitmapFontButton();

                _lockBtn.Text = "🔓";
                _lockBtn.TooltipText =
                    "Lock to a single season";

                _lockBtn.CustomMinimumSize =
                    new Vector2(32f, 32f);

                _lockBtn.Pressed += () =>
                {
                    IsLocked = !IsLocked;

                    _lockBtn.Text =
                        IsLocked
                            ? "🔒"
                            : "🔓";
                };

                row.AddChild(_lockBtn);
            }

            vbox.AddChild(row);

            return vbox;
        }
    }

    // ── Character select ─────────────────────────────────────────────────────

    private Control BuildCharacterSelectPanel()
    {
        _characterWheelPanel = new CharacterSelectWheelPanel();
        _characterWheelPanel.BackRequested += () =>
        {
            _characterSelectPanel.Visible = false;
            SetMainScreenVisible(true);
            RefreshCharacterPanel();
        };

        _characterWheelPanel.NewCharacterRequested += () =>
        {
            OnNewCharacterPressed();
        };

        _characterWheelPanel.CharacterPicked += character =>
        {
            if (character == null)
                return;

            SaveManager.Instance.SetActiveCharacter(character.Id);
            _characterSelectPanel.Visible = false;
            SetMainScreenVisible(true);
            RefreshCharacterPanel();
        };

        _characterWheelPanel.DeleteRequested += character =>
        {
            if (character == null)
                return;

            ConfirmDelete(character.DisplayName, () =>
            {
                SaveManager.Instance.DeleteCharacter(character.Id);
                RefreshCharacterList();
                RefreshCharacterPanel();
            });
        };

        return _characterWheelPanel;
    }

    private void RefreshCharacterList()
    {
        if (_characterWheelPanel == null)
            return;

        _characterWheelPanel.SetCharacters(
            SaveManager.Instance.ListCharacters(),
            SaveManager.Instance.ActiveCharacterId
        );
    }

    // ── Delete confirmation ──────────────────────────────────────────────────

    private void ConfirmDelete(
        string itemName,
        Action onConfirmed)
    {
        // Use the same pixel-font controls as the rest of the menus.
        // Godot's built-in ConfirmationDialog uses native labels/buttons,
        // which bypass the player's Bitmap Font setting.
        var overlay = new Control
        {
            Name = "BitmapFontDeleteConfirmation",
            MouseFilter = Control.MouseFilterEnum.Stop
        };
        overlay.SetAnchorsAndOffsetsPreset(Control.LayoutPreset.FullRect);
        AddChild(overlay);

        var dim = new ColorRect
        {
            Color = new Color(0f, 0f, 0f, 0.72f),
            MouseFilter = Control.MouseFilterEnum.Stop
        };
        dim.SetAnchorsAndOffsetsPreset(Control.LayoutPreset.FullRect);
        overlay.AddChild(dim);

        var center = new CenterContainer
        {
            MouseFilter = Control.MouseFilterEnum.Stop
        };
        center.SetAnchorsAndOffsetsPreset(Control.LayoutPreset.FullRect);
        overlay.AddChild(center);

        var panel = new PanelContainer
        {
            CustomMinimumSize = new Vector2(480f, 176f),
            MouseFilter = Control.MouseFilterEnum.Stop
        };
        var panelStyle = new StyleBoxFlat
        {
            BgColor = new Color(0.16f, 0.16f, 0.16f, 1f),
            BorderColor = new Color(0.48f, 0.48f, 0.48f, 1f),
            ContentMarginLeft = 18f,
            ContentMarginRight = 18f,
            ContentMarginTop = 16f,
            ContentMarginBottom = 16f
        };
        panelStyle.SetBorderWidthAll(3);
        panelStyle.SetCornerRadiusAll(2);
        panel.AddThemeStyleboxOverride("panel", panelStyle);
        center.AddChild(panel);

        var layout = new VBoxContainer
        {
            Alignment = BoxContainer.AlignmentMode.Center
        };
        layout.AddThemeConstantOverride("separation", 14);
        panel.AddChild(layout);

        var prompt = new BitmapFontLabel
        {
            Text = $"DELETE '{itemName}'?",
            PixelScale = 3,
            FontColor = Colors.White,
            HorizontalAlignment = HorizontalAlignment.Center,
            VerticalAlignment = VerticalAlignment.Center,
            CustomMinimumSize = new Vector2(440f, 28f),
            SizeFlagsHorizontal = Control.SizeFlags.ExpandFill
        };
        layout.AddChild(prompt);

        var warning = new BitmapFontLabel
        {
            Text = "THIS CANNOT BE UNDONE.",
            PixelScale = 2,
            FontColor = new Color(1f, 0.78f, 0.58f),
            HorizontalAlignment = HorizontalAlignment.Center,
            VerticalAlignment = VerticalAlignment.Center,
            CustomMinimumSize = new Vector2(440f, 18f),
            SizeFlagsHorizontal = Control.SizeFlags.ExpandFill
        };
        layout.AddChild(warning);

        var buttons = new HBoxContainer
        {
            Alignment = BoxContainer.AlignmentMode.Center
        };
        buttons.AddThemeConstantOverride("separation", 18);
        layout.AddChild(buttons);

        var cancelButton = new BitmapFontButton
        {
            Text = "CANCEL",
            PixelScale = 3,
            CustomMinimumSize = new Vector2(150f, 42f)
        };
        cancelButton.Pressed += () => overlay.QueueFree();
        buttons.AddChild(cancelButton);

        var deleteButton = new BitmapFontButton
        {
            Text = "DELETE",
            PixelScale = 3,
            CaptionColor = new Color(1f, 0.72f, 0.62f),
            CustomMinimumSize = new Vector2(150f, 42f)
        };
        deleteButton.Pressed += () =>
        {
            onConfirmed();
            overlay.QueueFree();
        };
        buttons.AddChild(deleteButton);
    }

    // ── Settings ─────────────────────────────────────────────────────────────
    // Settings + Keybinds UI now lives in the shared SettingsPanel class
    // (Scenes/SettingsPanel.cs)

    private Button MakeButton(string text)
    {
        var btn = new BitmapFontButton();

        btn.Text = text;

        btn.CustomMinimumSize =
            new Vector2(240f, 44f);

        btn.AddThemeFontSizeOverride(
            "font_size",
            16
        );

        return btn;
    }
}