using System.IO.Abstractions;
using Microsoft.Extensions.DependencyInjection;
using Testably.Abstractions.Testing;
using WheelWizard.ApplicationData;
using WheelWizard.CustomDistributions;
using WheelWizard.Dolphin.Paths;
using WheelWizard.Shared.Downloads;
using WheelWizard.Shared.Platform;

namespace WheelWizard.Test.Shared.Services;

public sealed class ServiceRegistrationTests
{
    // #todo: add architecture checks for feature-to-view dependencies and service lookups outside composition code.
    [Fact]
    public void BootstrapLocation_IsTheSameInstanceUsedByFeaturePaths_AfterRelocation()
    {
        var location = Substitute.For<IApplicationDataLocation>();
        var directory = Path.Combine(Path.GetTempPath(), "bootstrap-data");
        location.DirectoryPath.Returns(_ => directory);
        var services = new ServiceCollection();
        services.AddWheelWizardServices(location);
        using var provider = services.BuildServiceProvider(new ServiceProviderOptions { ValidateOnBuild = true, ValidateScopes = true });
        var packs = provider.GetRequiredService<ICustomDistributionPaths>();

        Assert.Same(location, provider.GetRequiredService<IApplicationDataLocation>());
        Assert.Equal(Path.Combine(directory, "Packs"), packs.PacksFolderPath);
        directory = Path.Combine(Path.GetTempPath(), "relocated-data");
        Assert.Equal(Path.Combine(directory, "Packs"), packs.PacksFolderPath);
    }

    [Fact]
    public void DefaultLocationComposition_UsesRegisteredFilesystemAndEnvironment()
    {
        var fs = new MockFileSystem(options => options.SimulatingOperatingSystem(SimulationMode.Linux));
        var environment = Substitute.For<IRuntimeEnvironment>();
        environment.IsLinux.Returns(true);
        environment.GetFolderPath(Environment.SpecialFolder.ApplicationData).Returns("/settings");
        fs.Directory.CreateDirectory("/settings");
        var services = new ServiceCollection();
        services.AddWheelWizardServices();
        services.AddSingleton<IFileSystem>(fs);
        services.AddSingleton(environment);
        using var provider = services.BuildServiceProvider(new ServiceProviderOptions { ValidateOnBuild = true, ValidateScopes = true });

        Assert.Equal("/settings/LuminousClassicLauncher", provider.GetRequiredService<IApplicationDataLocation>().DirectoryPath);
    }

    [Fact]
    public void ApplicationRegistrations_ValidateAllConstructorDependencies()
    {
        var services = new ServiceCollection();
        services.AddWheelWizardServices();

        using var provider = services.BuildServiceProvider(new ServiceProviderOptions { ValidateOnBuild = true, ValidateScopes = true });

        Assert.IsType<DownloadService>(provider.GetRequiredService<IDownloadService>());
        Assert.IsType<DolphinPathResolver>(provider.GetRequiredService<IDolphinPathResolver>());
    }
}
