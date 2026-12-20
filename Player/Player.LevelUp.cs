using Godot;
using System.Collections.Generic;

public partial class Player : CharacterBody3D
{
    private CanvasLayer _levelUpChoiceLayer;
    private Panel _levelUpChoicePanel;
    private BitmapFontLabel _levelUpTitle;
    private readonly Queue<int> _levelUpChoiceQueue = new();
    private bool _levelUpChoiceVisible;
    private string _lastDeathPipPenalty = "No extra stat pips to lose.";

    private void BuildLevelUpChoiceUi()
    {
        if (_levelUpChoiceLayer != null)
            return;

        _levelUpChoiceLayer = new CanvasLayer
        {
            Name = "LevelUpChoiceLayer",
            Layer = 80
        };
        GetTree().Root.AddChild(_levelUpChoiceLayer);

        var dim = new ColorRect
        {
            Color = new Color(0f, 0f, 0f, 0.48f),
            MouseFilter = Control.MouseFilterEnum.Stop
        };
        dim.SetAnchorsAndOffsetsPreset(Control.LayoutPreset.FullRect);
        _levelUpChoiceLayer.AddChild(dim);

        _levelUpChoicePanel = new Panel
        {
            Name = "LevelUpChoicePanel",
            MouseFilter = Control.MouseFilterEnum.Stop
        };
        _levelUpChoicePanel.AnchorLeft = 0.5f;
        _levelUpChoicePanel.AnchorRight = 0.5f;
        _levelUpChoicePanel.AnchorTop = 0.5f;
        _levelUpChoicePanel.AnchorBottom = 0.5f;
        _levelUpChoicePanel.OffsetLeft = -205f;
        _levelUpChoicePanel.OffsetRight = 205f;
        _levelUpChoicePanel.OffsetTop = -86f;
        _levelUpChoicePanel.OffsetBottom = 86f;
        _levelUpChoicePanel.AddThemeStyleboxOverride("panel", new StyleBoxFlat
        {
            BgColor = new Color(0.08f, 0.09f, 0.11f, 0.98f),
            BorderColor = new Color(0.58f, 0.68f, 0.42f),
            BorderWidthLeft = 2,
            BorderWidthRight = 2,
            BorderWidthTop = 2,
            BorderWidthBottom = 2
        });
        _levelUpChoiceLayer.AddChild(_levelUpChoicePanel);

        _levelUpTitle = new BitmapFontLabel
        {
            Text = "LEVEL UP!",
            PixelScale = 5,
            FontColor = new Color(0.8f, 1f, 0.55f),
            HorizontalAlignment = HorizontalAlignment.Center
        };
        _levelUpTitle.Position = new Vector2(12f, 12f);
        _levelUpTitle.Size = new Vector2(386f, 26f);
        _levelUpChoicePanel.AddChild(_levelUpTitle);

        var prompt = new BitmapFontLabel
        {
            Text = "Choose one stat pip to improve",
            PixelScale = 2,
            FontColor = new Color(0.88f, 0.88f, 0.88f),
            HorizontalAlignment = HorizontalAlignment.Center
        };
        prompt.Position = new Vector2(12f, 43f);
        prompt.Size = new Vector2(386f, 16f);
        _levelUpChoicePanel.AddChild(prompt);

        var buttons = new HBoxContainer
        {
            Position = new Vector2(12f, 78f),
            Size = new Vector2(386f, 66f)
        };
        buttons.AddThemeConstantOverride("separation", 9);
        _levelUpChoicePanel.AddChild(buttons);

        buttons.AddChild(CreateLevelChoiceButton("HP  +1 PIP", PlayerStats.StatType.Health));
        buttons.AddChild(CreateLevelChoiceButton("MP  +1 PIP", PlayerStats.StatType.Mana));
        buttons.AddChild(CreateLevelChoiceButton("SP  +1 PIP", PlayerStats.StatType.Stamina));

        _levelUpChoiceLayer.Visible = false;
    }

    private Button CreateLevelChoiceButton(string label, PlayerStats.StatType stat)
    {
        var button = new Button
        {
            CustomMinimumSize = new Vector2(122f, 64f),
            SizeFlagsHorizontal = Control.SizeFlags.ExpandFill,
            Text = "",
            MouseFilter = Control.MouseFilterEnum.Stop
        };
        button.AddThemeStyleboxOverride("normal", new StyleBoxFlat
        {
            BgColor = new Color(0.16f, 0.19f, 0.14f),
            BorderColor = new Color(0.48f, 0.58f, 0.34f),
            BorderWidthLeft = 1,
            BorderWidthRight = 1,
            BorderWidthTop = 1,
            BorderWidthBottom = 1
        });
        button.AddThemeStyleboxOverride("hover", new StyleBoxFlat
        {
            BgColor = new Color(0.23f, 0.29f, 0.17f),
            BorderColor = new Color(0.75f, 0.9f, 0.48f),
            BorderWidthLeft = 1,
            BorderWidthRight = 1,
            BorderWidthTop = 1,
            BorderWidthBottom = 1
        });

        var text = new BitmapFontLabel
        {
            Text = label,
            PixelScale = 2,
            FontColor = Colors.White,
            HorizontalAlignment = HorizontalAlignment.Center,
            VerticalAlignment = VerticalAlignment.Center,
            MouseFilter = Control.MouseFilterEnum.Ignore
        };
        text.SetAnchorsAndOffsetsPreset(Control.LayoutPreset.FullRect);
        button.AddChild(text);
        button.Pressed += () => ChooseLevelStat(stat);
        return button;
    }

    private void OnProgressionLevelReached(int newLevel)
    {
        if (_stats != null && _stats.Level < newLevel)
            _stats.LevelUp();

        _levelUpChoiceQueue.Enqueue(newLevel);
        ShowNextLevelChoice();
    }

    private void OnProgressionAllocationsReset()
    {
        _levelUpChoiceQueue.Clear();
        _levelUpChoiceVisible = false;
        if (_levelUpChoiceLayer != null)
            _levelUpChoiceLayer.Visible = false;

        _stats?.RestoreProgression(
            _survivalProgression?.Level ?? 1,
            _survivalProgression?.HealthPips ?? 0,
            _survivalProgression?.ManaPips ?? 0,
            _survivalProgression?.StaminaPips ?? 0,
            _survivalProgression?.PendingStatChoices ?? 0);

        RestorePendingLevelChoices();
    }

    private void RestorePendingLevelChoices()
    {
        if (_survivalProgression == null || _levelUpChoiceLayer == null)
            return;

        int count = _survivalProgression.PendingStatChoices;
        int firstLevel = Mathf.Max(2, _survivalProgression.Level - count + 1);
        for (int i = 0; i < count; i++)
            _levelUpChoiceQueue.Enqueue(firstLevel + i);

        ShowNextLevelChoice();
    }

    private void ShowNextLevelChoice()
    {
        if (_levelUpChoiceLayer == null ||
            _levelUpChoiceQueue.Count == 0 ||
            _levelUpChoiceVisible)
            return;

        _levelUpChoiceVisible = true;
        _levelUpTitle.Text = $"LEVEL {_levelUpChoiceQueue.Peek()}!";
        _levelUpChoiceLayer.Visible = true;
        Input.MouseMode = Input.MouseModeEnum.Visible;
    }

    private void ChooseLevelStat(PlayerStats.StatType stat)
    {
        if (_stats == null || _survivalProgression == null ||
            _survivalProgression.PendingStatChoices <= 0 ||
            _stats.SkillPoints <= 0)
            return;

        if (!_stats.AllocatePoint(stat))
            return;

        if (!_survivalProgression.CompleteStatChoice(stat))
        {
            _stats.RemoveAllocatedPip(stat);
            return;
        }

        if (_levelUpChoiceQueue.Count > 0)
            _levelUpChoiceQueue.Dequeue();

        _levelUpChoiceVisible = false;
        _levelUpChoiceLayer.Visible = false;

        if (_levelUpChoiceQueue.Count == 0 &&
            !_inventoryOpen && !_containerOpen && !_creativeMenuOpen &&
            !_chatOpen && _pauseMenu?.IsOpen != true)
        {
            Input.MouseMode = Input.MouseModeEnum.Captured;
        }

        ShowNextLevelChoice();
    }

    private void ApplyDeathPipPenalty()
    {
        _lastDeathPipPenalty = "No extra stat pips to lose.";

        if (_survivalProgression == null || _stats == null)
            return;

        if (!_survivalProgression.RemoveHighestAllocatedPip(out PlayerStats.StatType lostStat))
            return;

        _stats.RemoveAllocatedPip(lostStat);
        _lastDeathPipPenalty = lostStat switch
        {
            PlayerStats.StatType.Health => "Death penalty: lost 1 HP pip.",
            PlayerStats.StatType.Mana => "Death penalty: lost 1 MP pip.",
            _ => "Death penalty: lost 1 SP pip."
        };
    }
}
