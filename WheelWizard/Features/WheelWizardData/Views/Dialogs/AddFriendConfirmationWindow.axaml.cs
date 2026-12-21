using Avalonia.Interactivity;
using WheelWizard.Models;
using WheelWizard.Views.Dialogs.Base;
using WheelWizard.WiiManagement.MiiManagement.Domain.Mii;

namespace WheelWizard.WheelWizardData.Views.Dialogs;

public partial class AddFriendConfirmationWindow : ModalContent
{
    private TaskCompletionSource<bool> _tcs = new();

    public AddFriendConfirmationWindow()
        : base("Add Friend")
    {
        InitializeComponent();
        IsDismissible = true;
    }

    public AddFriendConfirmationWindow(string name, string friendCode, int vr, Mii friendMii)
        : this()
    {
        FriendName = string.IsNullOrWhiteSpace(name) ? "Unknown player" : name;
        FriendCode = friendCode;
        FriendVr = vr;
        FriendMii = friendMii;

        DataContext = this;
    }

    public string FriendName { get; private set; } = "Unknown player";
    public string FriendCode { get; private set; } = string.Empty;
    public int FriendVr { get; private set; }
    public Mii? FriendMii { get; private set; }

    public Task<bool> AwaitAnswer()
    {
        _tcs = new();
        Show();
        return _tcs.Task;
    }

    private void AddFriend_OnClick(object? sender, RoutedEventArgs e)
    {
        _tcs.TrySetResult(true);
        Close();
    }

    private void Cancel_OnClick(object? sender, RoutedEventArgs e)
    {
        _tcs.TrySetResult(false);
        Close();
    }

    protected override void BeforeClose()
    {
        _tcs.TrySetResult(false);
    }
}
