using System.IO.Abstractions;
using Microsoft.Extensions.Logging;
using WheelWizard.Settings;
using WheelWizard.Shared.Downloads;
using WheelWizard.TrackUpdates;

namespace WheelWizard.CustomDistributions;

public interface ICustomDistributionSingletonService
{
    List<IDistribution> GetAllDistributions();

    /// <summary>The distribution of the given pack.</summary>
    PackDistribution Get(PackDefinition pack);

    /// <summary>The pack the toggle on Home has selected.</summary>
    PackDistribution Active { get; }
}

public class CustomDistributionSingletonService : ICustomDistributionSingletonService
{
    private readonly ICustomDistributionPaths _paths;
    private readonly Dictionary<PackId, PackDistribution> _packs;

    public CustomDistributionSingletonService(
        IFileSystem fileSystem,
        ILoggerFactory loggers,
        ISettingsManager settings,
        IDownloadService downloads,
        ICustomDistributionPaths paths,
        IPackReleaseService releases,
        ITrackUpdateService tracks
    )
    {
        _paths = paths;
        _packs = Packs.All.ToDictionary(
            pack => pack.Id,
            pack => new PackDistribution(
                pack,
                fileSystem,
                loggers.CreateLogger<PackDistribution>(),
                settings,
                downloads,
                paths,
                releases,
                tracks
            )
        );
    }

    public List<IDistribution> GetAllDistributions() => Packs.All.Select(pack => (IDistribution)_packs[pack.Id]).ToList();

    public PackDistribution Get(PackDefinition pack) => _packs[pack.Id];

    public PackDistribution Active => _packs[_paths.ActivePack.Id];
}
