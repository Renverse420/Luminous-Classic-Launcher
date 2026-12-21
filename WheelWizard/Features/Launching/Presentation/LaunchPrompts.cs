using WheelWizard.Launching;
using WheelWizard.Shared.MessageTranslations;

namespace WheelWizard.Launching.Presentation;

public sealed class LaunchPrompts : ILaunchPrompts
{
    public Task ShowLaunchWarningAsync(OperationError error) => MessageTranslationHelper.AwaitMessageAsync(error);
}
