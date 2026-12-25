using Avalonia.Controls;
using Avalonia.Interactivity;
using WheelWizard.Views.Components;
using WheelWizard.Views.Dialogs.Base;

namespace WheelWizard.Mods.Views;

/// <summary>Which of a mod's folders are used, when several of them bring the same files.</summary>
public partial class ModVersionsWindow : ModalContent
{
    private readonly TaskCompletionSource<InstalledMod?> _answer = new();
    private readonly InstalledMod _mod;
    private readonly List<(InstalledModPart Part, ToggleCheckBox Toggle)> _parts = [];
    private bool _isChanging;

    public ModVersionsWindow(InstalledMod mod)
        : base(mod.Name)
    {
        _mod = mod;
        InitializeComponent();
        IsDismissible = true;
        TitleText.Text = t("mods.versions_title", new { mod = mod.Name });
        foreach (var part in mod.Parts)
        {
            var toggle = new ToggleCheckBox { IsChecked = part.Chosen, Content = $"{part.Name}  ·  {t("mods.files", part.Files.Count)}" };
            toggle.IsCheckedChanged += (_, _) => OnChanged(part, toggle.IsChecked == true);
            _parts.Add((part, toggle));
            PartList.Children.Add(toggle);
        }
    }

    /// <returns>The mod with the player's choice, or <see langword="null"/> when they cancelled.</returns>
    public Task<InstalledMod?> AskAsync()
    {
        Show();
        return _answer.Task;
    }

    private void OnChanged(InstalledModPart changed, bool isOn)
    {
        if (_isChanging)
            return;
        _isChanging = true;
        // Two folders with the same file can't both be used: the one just chosen stays.
        if (isOn)
            foreach (var (part, toggle) in _parts.Where(entry => entry.Part != changed && entry.Toggle.IsChecked == true))
                if (part.Files.Intersect(changed.Files, StringComparer.OrdinalIgnoreCase).Any())
                    toggle.IsChecked = false;
        _isChanging = false;
        UseButton.IsEnabled = _parts.Any(entry => entry.Toggle.IsChecked == true);
    }

    private void Use_OnClick(object? sender, RoutedEventArgs e)
    {
        _answer.TrySetResult(
            _mod with
            {
                Parts = [.. _parts.Select(entry => entry.Part with { Chosen = entry.Toggle.IsChecked == true })],
            }
        );
        Close();
    }

    private void Cancel_OnClick(object? sender, RoutedEventArgs e) => Close();

    protected override void BeforeClose() => _answer.TrySetResult(null);
}
