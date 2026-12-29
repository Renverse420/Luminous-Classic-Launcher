using System.IO.Abstractions;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Markup.Xaml.MarkupExtensions;
using Avalonia.Media;
using Avalonia.Platform.Storage;
using WheelWizard.CustomDistributions;
using WheelWizard.Native;
using WheelWizard.Native.Presentation;
using WheelWizard.Settings;
using WheelWizard.Shared.Desktop.Storage;
using WheelWizard.Shared.MessageTranslations;
using WheelWizard.TrackUpdates;
using WheelWizard.Views.Components;
using WheelWizard.Views.Dialogs;
using WheelWizard.Views.Shell;
using WheelWizard.Views.Shell.Controls;

namespace WheelWizard.Settings.Views;

/// <summary>Both packs' settings: which beta is installed, the save folder, the pack's folders and copying it to an SD card.</summary>
public partial class OtherSettings : UserControl
{
    private readonly IFileSystem _fileSystem;
    private readonly bool _settingsAreDisabled;

    private IFilePickerService FilePicker { get; }
    private ICustomDistributionPaths Paths { get; }
    private ICustomDistributionSingletonService Distributions { get; }
    private IDistributionOperationPresentation Operations { get; }
    private ISdCardInstaller SdCard { get; }
    private ITrackUpdateService Tracks { get; }
    private ISettingsManager SettingsService { get; }
    private INativeBuildService Native { get; }
    private INativePresentation NativeUi { get; }

    public OtherSettings(
        IFileSystem fileSystem,
        IFilePickerService filePicker,
        ICustomDistributionPaths paths,
        ICustomDistributionSingletonService distributions,
        IDistributionOperationPresentation operations,
        ISdCardInstaller sdCard,
        ITrackUpdateService tracks,
        ISettingsManager settingsService,
        INativeBuildService native,
        INativePresentation nativeUi
    )
    {
        Native = native;
        NativeUi = nativeUi;
        _fileSystem = fileSystem;
        FilePicker = filePicker;
        Paths = paths;
        Distributions = distributions;
        Operations = operations;
        SdCard = sdCard;
        Tracks = tracks;
        SettingsService = settingsService;
        InitializeComponent();
        _settingsAreDisabled = !SettingsService.DolphinPathsSetupCorrectly();
        DisabledWarningText.IsVisible = _settingsAreDisabled;

        LaunchOnStartup.IsEnabled = !_settingsAreDisabled;
        LaunchOnStartup.IsChecked = SettingsService.Get<bool>(SettingsService.LAUNCH_ON_STARTUP);
        LaunchOnStartup.IsCheckedChanged += (_, _) =>
            SettingsEditing.Set(SettingsService, SettingsService.LAUNCH_ON_STARTUP, LaunchOnStartup.IsChecked == true);

        BuildPackSections();
    }

    private void BuildPackSections()
    {
        PackSections.Children.Clear();
        if (Native.CanUseDlss || Native.UsesDlss)
            PackSections.Children.Add(BuildDlssSection());
        foreach (var pack in Packs.All)
            PackSections.Children.Add(BuildPackSection(pack));
    }

    // One switch for both packs. It is also there without the card, so that a portable launcher's can be switched off on any computer
    private Control BuildDlssSection()
    {
        var dlss = new ToggleCheckBox
        {
            Name = "DlssSwitch",
            Variant = ToggleVariant.Switch,
            IsChecked = Native.UsesDlss,
            IsEnabled = !_settingsAreDisabled,
            HorizontalAlignment = HorizontalAlignment.Right,
            VerticalAlignment = VerticalAlignment.Center,
        };
        dlss.IsCheckedChanged += async (_, _) =>
        {
            await NativeUi.SwitchDlssAsync(dlss.IsChecked == true);
            BuildPackSections(); // with the switch as it is now: after a "Cancel" nothing has changed
        };
        return new StackPanel
        {
            Margin = new(0, 10, 0, 0),
            Children =
            {
                new FormFieldLabel { Text = NativePlay.Name, Margin = new(2, 0, 0, 8) },
                Row("NVIDIA DLSS", DescribeDlss(), dlss, "SettingsRowSingle"),
            },
        };
    }

    private string DescribeDlss()
    {
        if (!Native.CanUseDlss)
            return "No NVIDIA RTX card was found, so the native version plays without DLSS now.";
        var isWaiting = Native.UsesDlss && !NativePlay.IsChosenForAny(SettingsService, Native);
        return "Your NVIDIA RTX card makes the picture sharper and smoother, in the native version of both packs. "
            + (
                isWaiting
                    ? $"Play starts Dolphin now, which has no DLSS: pick {NativePlay.Name} at \"Play with\" below."
                    : "In the game's settings (F10) you pick its quality or Off, its model and frame generation."
            );
    }

    private Control BuildPackSection(PackDefinition pack)
    {
        var distribution = Distributions.Get(pack);
        var installed = distribution.InstalledVersion;
        var section = new StackPanel { Margin = new(0, 18, 0, 0) };
        section.Children.Add(PackHeading(pack));
        var rows = new StackPanel { Spacing = 3, Margin = new(0, 0, 0, 8) };
        section.Children.Add(rows);

        // Installed beta, Install / Reinstall
        var installButton = installed is null
            ? Button(t("action.install"), "Download", ActionButtonTone.Brand)
            : Button(t("option.reinstall"), "Refresh", ActionButtonTone.Secondary);
        installButton.IsEnabled = !_settingsAreDisabled;
        installButton.Click += async (_, _) =>
            await RunAsync(distribution, installed is null ? DistributionAction.Install : DistributionAction.Reinstall);
        rows.Children.Add(
            Row(
                "Installed beta",
                installed is null ? "Not installed" : $"{distribution.InstalledName} · in {Paths.GetRootFolderPath(pack)}",
                installButton,
                "SettingsRowTop"
            )
        );

        // The XML's save choices
        var xml = Paths.ReadXml(pack);
        var choices = xml?.Choices ?? FallbackChoices;
        var saveDropdown = new Dropdown { HorizontalAlignment = HorizontalAlignment.Right, VerticalAlignment = VerticalAlignment.Center };
        foreach (var choice in choices)
            saveDropdown.Items.Add(DescribeChoice(choice));
        var current = Paths.GetSaveChoice(pack);
        saveDropdown.SelectedIndex = Math.Clamp(choices.ToList().FindIndex(choice => choice.Number == current), 0, choices.Count - 1);
        saveDropdown.SelectionChanged += (_, _) =>
        {
            if (saveDropdown.SelectedIndex < 0)
                return;
            var setting = pack.Id == PackId.Classic ? SettingsService.CLASSIC_SAVE_CHOICE : SettingsService.LUMINOUS_SAVE_CHOICE;
            SettingsEditing.Set(SettingsService, setting, choices[saveDropdown.SelectedIndex].Number);
            if (TopLevel.GetTopLevel(this) is Layout layout)
                layout.UpdateSidebarProfile();
        };
        rows.Children.Add(
            Row("Save", "Which save file the game uses: the choices of the pack's Riivolution XML.", saveDropdown, "SettingsRowMiddle")
        );

        // Folders
        var folderButtons = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 6 };
        var openPack = Button(t("action.open"), "Folder", ActionButtonTone.Secondary);
        openPack.IsEnabled = _fileSystem.Directory.Exists(Paths.GetRootFolderPath(pack));
        openPack.Click += (_, _) => FilePicker.OpenFolder(Paths.GetRootFolderPath(pack));
        var openMyStuff = Button("My Stuff", "Folder", ActionButtonTone.Secondary);
        openMyStuff.IsEnabled = installed is not null;
        openMyStuff.Click += (_, _) =>
        {
            _fileSystem.Directory.CreateDirectory(Paths.GetMyStuffFolderPath(pack));
            FilePicker.OpenFolder(Paths.GetMyStuffFolderPath(pack));
        };
        folderButtons.Children.Add(openPack);
        folderButtons.Children.Add(openMyStuff);
        rows.Children.Add(
            Row(
                "Pack folder",
                "Your own files for the game's My Stuff setting (From Pack) go in My Stuff.",
                folderButtons,
                "SettingsRowMiddle"
            )
        );

        // SD card
        var sdButton = Button("Copy to SD card", "FileImport", ActionButtonTone.Brand);
        sdButton.IsEnabled = installed is not null;
        sdButton.Click += async (_, _) => await CopyToSdCardAsync(pack);
        rows.Children.Add(
            Row(
                "Wii / Wii U",
                "Puts the pack and its Wii launcher on an SD card. Saves and My Stuff on the card stay as they are.",
                sdButton,
                "SettingsRowMiddle"
            )
        );

        if (Native.IsSupported)
            AddNativeRows(rows, pack, installed is not null);

        // Remove
        var removeButton = Button(t("action.delete"), "Trash", ActionButtonTone.Danger);
        removeButton.IsEnabled = installed is not null;
        removeButton.Click += async (_, _) =>
        {
            var sure = await new YesNoWindow()
                .SetMainText($"Remove {pack.Title}?")
                .SetExtraText("Its files go; your saves and My Stuff stay in the pack's folder.")
                .SetButtonText(t("action.delete"), t("action.cancel"))
                .AwaitAnswer();
            if (sure)
                await RunAsync(distribution, DistributionAction.Remove);
        };
        rows.Children.Add(
            Row("Remove", $"Takes the pack's files away from this {NativePlay.Computer}.", removeButton, "SettingsRowBottom")
        );
        return section;
    }

    // Play with Dolphin or the native build, and that build's state
    private void AddNativeRows(StackPanel rows, PackDefinition pack, bool installed)
    {
        var setting = NativePlay.SettingOf(SettingsService, pack);
        var playWith = new Dropdown { HorizontalAlignment = HorizontalAlignment.Right, VerticalAlignment = VerticalAlignment.Center };
        playWith.Items.Add("Dolphin");
        playWith.Items.Add($"{NativePlay.Name} (WiiCompiled)");
        playWith.SelectedIndex = SettingsService.Get(setting) == NativePlay.Native ? 1 : 0;
        playWith.IsEnabled = !_settingsAreDisabled;
        playWith.SelectionChanged += async (_, _) =>
        {
            // Native stays chosen only with a finished build (built now when needed); else back to Dolphin
            if (playWith.SelectedIndex == 1)
                await NativeUi.ChooseNativeAsync(pack);
            else
                NativeUi.ChooseDolphin(pack);
            BuildPackSections();
        };
        rows.Children.Add(
            Row(
                "Play with",
                $"Dolphin, or the pack built into a program for this {NativePlay.Computer} with WiiCompiled (experimental). Both play online with everybody else.",
                playWith,
                "SettingsRowMiddle"
            )
        );

        var status = Native.GetStatus(pack);
        var buttons = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 6 };
        var build = Button(status.State == NativeBuildState.NotBuilt ? "Build" : "Rebuild", "Download", ActionButtonTone.Secondary);
        build.IsEnabled = installed && !_settingsAreDisabled;
        build.Click += async (_, _) =>
        {
            if (await NativeUi.BuildAsync(pack))
                await NativeUi.OfferNativeAsync(pack);
            BuildPackSections();
        };
        var delete = Button(t("action.delete"), "Trash", ActionButtonTone.Secondary);
        delete.IsEnabled = _fileSystem.Directory.Exists(Native.FolderPath);
        delete.Click += async (_, _) => await DeleteNativeAsync();
        buttons.Children.Add(build);
        buttons.Children.Add(delete);
        rows.Children.Add(
            Row(
                "Native version",
                $"{status.Text} Saves are the same as in Dolphin. Delete takes away both packs' native builds, {WhatElseIsDeleted}.",
                buttons,
                "SettingsRowMiddle"
            )
        );
        if (Native.GetFrameRate(pack) is { } rate)
            rows.Children.Add(BuildFrameRateRow(pack, rate));
    }

    // The game's own setting (F10 > Graphics), so what is picked there stands here
    private Control BuildFrameRateRow(PackDefinition pack, uint rate)
    {
        List<(uint Rate, string Name)> choices = [(NativeFrameRate.OfTheGame, "Off (60 FPS)"), (NativeFrameRate.OfTheScreen, "My monitor")];
        if (choices.All(choice => choice.Rate != rate))
            choices.Add((rate, $"{rate} FPS"));
        var dropdown = new Dropdown
        {
            Name = $"FrameRate{pack.Id}",
            HorizontalAlignment = HorizontalAlignment.Right,
            VerticalAlignment = VerticalAlignment.Center,
            IsEnabled = !_settingsAreDisabled,
        };
        foreach (var (_, name) in choices)
            dropdown.Items.Add(name);
        dropdown.SelectedIndex = choices.FindIndex(choice => choice.Rate == rate);
        dropdown.SelectionChanged += (_, _) =>
        {
            if (dropdown.SelectedIndex < 0 || choices[dropdown.SelectedIndex].Rate == rate)
                return;
            var result = Native.SetFrameRate(pack, choices[dropdown.SelectedIndex].Rate);
            if (result.IsSuccess)
            {
                rate = choices[dropdown.SelectedIndex].Rate;
                return;
            }
            dropdown.SelectedIndex = choices.FindIndex(choice => choice.Rate == rate);
            MessageTranslationHelper.ShowMessage(result.Error);
        };
        return Row(
            "Enhanced Frame Interpolation",
            "The native version can draw as many pictures as your monitor shows, so everything moves more smoothly. The game itself keeps its speed. "
                + "A change here counts from the game's next start; in the game, F10 > Graphics has more choices.",
            dropdown,
            "SettingsRowMiddle"
        );
    }

    private string WhatElseIsDeleted =>
        Native.HasDlssFiles ? "WiiCompiled, NVIDIA's DLSS files and the extracted disc" : "WiiCompiled and the extracted disc";

    private async Task DeleteNativeAsync()
    {
        var sure = await new YesNoWindow()
            .SetMainText("Delete the native versions?")
            .SetExtraText(
                $"Both packs' native builds, {WhatElseIsDeleted} go (from {Native.FolderPath}). Saves stay in the packs' folders, and the native version's settings and VR in its NAND."
            )
            .SetButtonText(t("action.delete"), t("action.cancel"))
            .AwaitAnswer();
        if (!sure)
            return;
        var result = await Native.RemoveAllAsync();
        if (result.IsFailure)
            MessageTranslationHelper.ShowMessage(result.Error);
        BuildPackSections();
    }

    private static readonly IReadOnlyList<PackSaveChoice> FallbackChoices =
    [
        new(1, "On", "/riivolution/save/RetroWFC_NoVR/{$__gameid}{$__region}"),
        new(2, "On+OptSave", "/riivolution/save/optpack/{$__gameid}{$__region}"),
        new(3, "On+CTGPCSave", "/riivolution/save/ctgprc{$__region}"),
        new(4, "On+LumSave", "/riivolution/save/luminous{$__region}"),
    ];

    private static string DescribeChoice(PackSaveChoice choice)
    {
        var folder = choice.SaveExternal?.Replace("{$__gameid}{$__region}", string.Empty).Replace("{$__region}", string.Empty).TrimEnd('/');
        var name = folder?[(folder.LastIndexOf('/') + 1)..];
        return string.IsNullOrEmpty(name) ? choice.Name : $"{choice.Name} ({name})";
    }

    private async Task RunAsync(IDistribution distribution, DistributionAction action)
    {
        var result = await Operations.RunAsync(distribution, action);
        if (result.IsFailure)
            MessageTranslationHelper.ShowMessage(result.Error);
        BuildPackSections();
    }

    private async Task CopyToSdCardAsync(PackDefinition pack)
    {
        // Which card
        string? cardRoot = null;
        const string other = "Another folder…";
        var options = new OptionsWindow().SetWindowTitle($"Copy {pack.Title} to");
        foreach (var drive in SdCard.FindDrives())
        {
            var label = $"{drive.Name}\n{drive.FormatName}, {drive.FreeBytes / 1e9:0.#} GB free";
            var driveRoot = drive.RootPath;
            options.AddOption("FileImport", label, () => cardRoot = driveRoot);
        }
        options.AddOption("Folder", other, () => { });
        var picked = await options.AwaitAnswer();
        if (picked is null)
            return;
        if (picked == other)
        {
            var folders = await FilePicker.SelectFolderAsync("Select the SD card (its top folder)");
            cardRoot = folders.FirstOrDefault()?.TryGetLocalPath();
        }
        if (string.IsNullOrWhiteSpace(cardRoot))
            return;

        var wads = await new YesNoWindow()
            .SetMainText("Copy the Wii Menu channel too?")
            .SetExtraText(
                "The wad folder holds the launcher's channel for the Wii Menu (install it with a WAD manager or from the launcher's settings)."
            )
            .SetButtonText("With channel", "Without")
            .AwaitAnswer();

        var root = cardRoot;
        var current = await Tracks.BringUpToDateAsync(pack, Operations); // the card gets the newest tracks
        if (current.IsFailure)
        {
            MessageTranslationHelper.ShowMessage(current.Error);
            return;
        }

        var plan = await Task.Run(() => SdCard.Plan(pack, root, wads));
        if (plan.IsFailure)
        {
            MessageTranslationHelper.ShowMessage(plan.Error);
            return;
        }

        var card = SdCard.FindDrives().FirstOrDefault(d => root.StartsWith(d.RootPath, StringComparison.OrdinalIgnoreCase));
        var notFat = card is { IsFat32: false } ? $"\n\nThis card is {card.FormatName}: a Wii only reads FAT32 cards." : string.Empty;
        var go = await new YesNoWindow()
            .SetMainText($"Copy {plan.Value.Files.Count} files ({plan.Value.BytesToCopy / 1e6:0.#} MB) to {root}?")
            .SetExtraText($"{plan.Value.Unchanged} files on the card are already the same.{notFat}")
            .SetButtonText("Copy", t("action.cancel"))
            .AwaitAnswer();
        if (!go)
            return;

        var window = new ProgressWindow($"Copying {pack.Title} to the SD card");
        OperationResult<SdCopyResult> result;
        using var cancellation = new CancellationTokenSource();
        try
        {
            window.Show();
            var progress = new Progress<DistributionProgress>(value =>
            {
                if (value.Message != null)
                    window.SetExtraText(value.Message);
                if (value.Percent != null)
                    window.UpdateProgress(value.Percent.Value);
                if (value.CanCancel != null)
                    window.SetCancellationTokenSource(value.CanCancel.Value ? cancellation : null);
            });
            result = await SdCard.CopyAsync(plan.Value, new(progress, cancellation.Token));
        }
        finally
        {
            window.Close();
        }

        if (result.IsFailure)
        {
            MessageTranslationHelper.ShowMessage(result.Error);
            return;
        }

        await new MessageBoxWindow()
            .SetMessageType(MessageBoxWindow.MessageType.Message)
            .SetTitleText($"{pack.Title} is on the SD card")
            .SetInfoText(
                $"{result.Value.Copied} files copied, {result.Value.Unchanged} already there. Eject the card safely before taking it out."
            )
            .ShowDialog();
    }

    private static StackPanel PackHeading(PackDefinition pack) =>
        new()
        {
            Orientation = Orientation.Horizontal,
            Spacing = 12,
            Margin = new(2, 0, 0, 10),
            Children =
            {
                new Border
                {
                    Width = 54,
                    Height = 36,
                    CornerRadius = new(8),
                    ClipToBounds = true,
                    Child = new PackPicture
                    {
                        Kind = PackPictureKind.Tile,
                        Pack = pack.Id,
                        Stretch = Stretch.UniformToFill,
                    },
                },
                new TextBlock
                {
                    Text = pack.Title,
                    FontSize = 17,
                    FontWeight = FontWeight.SemiBold,
                    VerticalAlignment = VerticalAlignment.Center,
                    [!TextBlock.ForegroundProperty] = new DynamicResourceExtension("TitleTextColor"),
                },
            },
        };

    private static ActionButton Button(string text, string icon, ActionButtonTone tone)
    {
        var button = new ActionButton
        {
            Text = text,
            Tone = tone,
            Size = ButtonSize.Compact,
            HorizontalAlignment = HorizontalAlignment.Right,
            VerticalAlignment = VerticalAlignment.Center,
        };
        if (Avalonia.Application.Current?.FindResource(icon) is Geometry geometry)
            button.IconData = geometry;
        return button;
    }

    private static Border Row(string title, string helper, Control right, string position)
    {
        var text = new StackPanel
        {
            Margin = new(0, 0, 16, 0),
            Spacing = 3,
            HorizontalAlignment = HorizontalAlignment.Left,
            VerticalAlignment = VerticalAlignment.Center,
        };
        text.Children.Add(new FormFieldLabel { Text = title });
        text.Children.Add(
            new SelectableTextBlock
            {
                Classes = { "TinyText" },
                Text = helper,
                TextWrapping = TextWrapping.Wrap,
            }
        );
        Grid.SetColumn(right, 1);
        var grid = new Grid { ColumnDefinitions = new("*,Auto"), MinHeight = 40 };
        grid.Children.Add(text);
        grid.Children.Add(right);
        return new Border { Classes = { "SettingsBlockStyle", "SettingsRowStyle", position }, Child = grid };
    }
}
