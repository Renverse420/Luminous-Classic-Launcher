using Avalonia;
using Avalonia.Headless;
using Avalonia.Threading;

[assembly: AvaloniaTestApplication(typeof(WheelWizard.UI.Test.TestAppBuilder))]

namespace WheelWizard.UI.Test;

public static class TestAppBuilder
{
    public static AppBuilder BuildAvaloniaApp()
    {
        var builder = AppBuilder.Configure<Views.App>().UseHeadless(new AvaloniaHeadlessPlatformOptions());
        var registerPlatform = builder.RuntimePlatformServicesInitializer!;
        return builder.UseRuntimePlatformSubsystem(
            () =>
            {
                // Between two tests Avalonia has no UI thread, and the first thread that asks for one becomes it. Ask before
                // anything else: background work of an earlier test could get there first, and this test's setup then failed.
                _ = Dispatcher.UIThread;
                registerPlatform();
            },
            builder.RuntimePlatformServicesName!
        );
    }
}
