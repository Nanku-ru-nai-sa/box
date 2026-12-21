using Godot;
using System.Collections.Generic;

public partial class Player : CharacterBody3D
{
    private CanvasLayer _levelUpChoiceLayer;
    private Panel _levelUpChoicePanel;
    private BitmapFontLabel _levelUpTitle;
    private BitmapFontLabel _manaChoiceText;
    private BitmapFontLabel _healthChoiceText;
    private BitmapFontLabel _staminaChoiceText;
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

        // The choice strip is attached visually below the inventory panel.
        // It does not dim the world or interrupt normal inventory interaction.
        _levelUpChoicePanel = new Panel
        {
            Name = "LevelUpChoicePanel",
            MouseFilter = Control.MouseFilterEnum.Stop,
            Visible = false
        };
        _levelUpChoicePanel.AnchorLeft = 0.5f;
        _levelUpChoicePanel.AnchorRight = 0.5f;
        _levelUpChoicePanel.AnchorTop = 0.5f;
        _levelUpChoicePanel.AnchorBottom = 0.5f;
        _levelUpChoicePanel.OffsetLeft = -318.5f;
        _levelUpChoicePanel.OffsetRight = 318.5f;
        _levelUpChoicePanel.OffsetTop = 213.5f;
        _levelUpChoicePanel.OffsetBottom = 313.5f;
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
            Text = "LEVEL UP - CHOOSE ONE STAT PIP",
            PixelScale = 2,
            FontColor = new Color(0.8f, 1f, 0.55f),
            HorizontalAlignment = HorizontalAlignment.Center,
            VerticalAlignment = VerticalAlignment.Center,
            MouseFilter = Control.MouseFilterEnum.Ignore
        };
        _levelUpTitle.Position = new Vector2(12f, 5f);
        _levelUpTitle.Size = new Vector2(613f, 23f);
        _levelUpChoicePanel.AddChild(_levelUpTitle);

        var buttons = new HBoxContainer
        {
            Position = new Vector2(12f, 32f),
            Size = new Vector2(613f, 58f)
        };
        buttons.AddThemeConstantOverride("separation", 9);
        _levelUpChoicePanel.AddChild(buttons);

        Button manaButton = CreateLevelChoiceButton(
            "MANA 3 PIPS", PlayerStats.StatType.Mana);
        Button healthButton = CreateLevelChoiceButton(
            "HP 3 PIPS", PlayerStats.StatType.Health);
        Button staminaButton = CreateLevelChoiceButton(
            "SP 3 PIPS", PlayerStats.StatType.Stamina);

        _manaChoiceText = manaButton.GetChild<BitmapFontLabel>(0);
        _healthChoiceText = healthButton.GetChild<BitmapFontLabel>(0);
        _staminaChoiceText = staminaButton.GetChild<BitmapFontLabel>(0);
        buttons.AddChild(manaButton);
        buttons.AddChild(healthButton);
        buttons.AddChild(staminaButton);

        UpdateLevelChoiceLabels();
        _levelUpChoiceLayer.Visible = true;
        RefreshLevelUpChoiceVisibility();
    }

    private Button CreateLevelChoiceButton(string label, PlayerStats.StatType stat)
    {
        var button = new Button
        {
            CustomMinimumSize = new Vector2(194f, 54f),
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

    private void UpdateLevelChoiceLabels()
    {
        int manaPips = 3 + (_survivalProgression?.ManaPips ?? 0);
        int healthPips = 3 + (_survivalProgression?.HealthPips ?? 0);
        int staminaPips = 3 + (_survivalProgression?.StaminaPips ?? 0);

        if (_manaChoiceText != null)
            _manaChoiceText.Text = $"MANA {manaPips} PIPS";
        if (_healthChoiceText != null)
            _healthChoiceText.Text = $"HP {healthPips} PIPS";
        if (_staminaChoiceText != null)
            _staminaChoiceText.Text = $"SP {staminaPips} PIPS";
    }

    private void OnProgressionLevelReached(int newLevel)
    {
        if (_stats != null && _stats.Level < newLevel)
            _stats.LevelUp();

        _levelUpChoiceQueue.Enqueue(newLevel);
        ShowFeedback($"LEVEL UP! LEVEL {newLevel} - Open inventory to choose a stat pip.");
        ShowNextLevelChoice();
    }

    private void OnProgressionAllocationsReset()
    {
        _levelUpChoiceQueue.Clear();
        _levelUpChoiceVisible = false;
        if (_levelUpChoicePanel != null)
            _levelUpChoicePanel.Visible = false;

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

    private void RefreshLevelUpChoiceVisibility()
    {
        if (_levelUpChoicePanel == null)
            return;

        bool show = _inventoryOpen && !_skillTreeMode &&
                    _levelUpChoiceQueue.Count > 0;
        _levelUpChoicePanel.Visible = show;
        _levelUpChoiceVisible = show;
        if (show)
            UpdateLevelChoiceLabels();
    }

    private void ShowNextLevelChoice()
    {
        if (_levelUpChoicePanel == null)
            return;

        if (_levelUpChoiceQueue.Count > 0 && _levelUpTitle != null)
            _levelUpTitle.Text = $"LEVEL {_levelUpChoiceQueue.Peek()} - CHOOSE ONE STAT PIP";

        UpdateLevelChoiceLabels();
        RefreshLevelUpChoiceVisibility();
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
