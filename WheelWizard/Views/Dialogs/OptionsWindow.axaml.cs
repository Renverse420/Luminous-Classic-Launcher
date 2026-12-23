using Avalonia;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Threading;
using WheelWizard.Views.Components;
using WheelWizard.Views.Dialogs.Base;

namespace WheelWizard.Views.Dialogs;

public partial class OptionsWindow : ModalContent
{
    private const double OptionWidth = 226;
    private const double OptionMargin = 6;

    // What the button's icon and padding leave
    private const double LabelWidth = OptionWidth - 60;

    public string? Result { get; private set; } = null;
    private TaskCompletionSource<string?>? _tcs;

    public OptionsWindow()
        : base("Choose an option")
    {
        InitializeComponent();
        IsDismissible = true;
    }

    public OptionsWindow SetWindowTitle(string title)
    {
        ModalTitle = title;
        return this;
    }

    public OptionsWindow AddOption(Geometry icon, string title, Action onClick, bool enabled = true)
    {
        var button = new ActionButton()
        {
            Tone = ActionButtonTone.Secondary,
            Width = OptionWidth,
            MinHeight = 58,
            Padding = new Thickness(16, 10),
            CornerRadius = new CornerRadius(12),
            HorizontalContentAlignment = HorizontalAlignment.Left,
            Margin = new Thickness(OptionMargin),
            IconData = icon,
            Content = new TextBlock
            {
                Text = title,
                TextWrapping = TextWrapping.Wrap,
                MaxWidth = LabelWidth,
            },
            IsEnabled = enabled,
        };
        button.Click += (_, _) =>
        {
            onClick.Invoke();
            Result = title;
            _tcs?.TrySetResult(title);
            Close();
        };

        OptionList.Children.Add(button);

        OptimizeColumns();
        return this;
    }

    public OptionsWindow AddOption(string iconName, string title, Action onClick, bool enabled = true)
    {
        return AddOption((Geometry)Application.Current!.FindResource(iconName)!, title, onClick, enabled);
    }

    private void OptimizeColumns()
    {
        var childCount = OptionList.Children.Count;
        // Keep the existing preferred arrangement while allowing narrower hosts to wrap.
        var columns =
            childCount <= 4 ? childCount
            : childCount is 5 or 6 or 9 ? 3
            : 4;
        OptionList.MaxWidth = Math.Max(1, columns) * (OptionWidth + 2 * OptionMargin);
    }

    protected override void BeforeClose()
    {
        // If you want to return something different, then to the TrySetResult before you close it
        _tcs?.TrySetResult(null);
    }

    public async Task<string?> AwaitAnswer()
    {
        if (!Dispatcher.UIThread.CheckAccess())
        {
            return await Dispatcher.UIThread.InvokeAsync(() => AwaitAnswer());
        }
        _tcs = new();
        Show(); // Or ShowDialog(parentWindow) if you need it to be modal
        return await _tcs.Task;
    }
}
