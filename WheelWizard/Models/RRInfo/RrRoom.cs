using WheelWizard.WiiManagement.MiiManagement.Domain.Mii;

namespace WheelWizard.Models.RRInfo;

public class RrRoom
{
    public required string Id { get; set; }
    public required DateTime Created { get; set; }
    public required string Type { get; set; }
    public required bool Suspend { get; set; }
    public string? Rk { get; set; } // RK does not exists in private rooms
    public required List<RrPlayer> Players { get; set; }

    public int PlayerCount => Players.Count;

    public string TimeOnline => tTime(DateTime.UtcNow - Created);
    public bool IsPublic => Type != "private";

    /// <summary>Luminous Redux or CTGP Classic, from the room's code (vs_666 to vs_669); null for any other room.</summary>
    public CustomDistributions.PackDefinition? Pack => RrRooms.PackModes.PackOf(Rk);

    public bool IsLuminousOrClassic => Pack is not null;

    public string GameModeAbbrev =>
        Pack is { } pack ? (pack.Id == CustomDistributions.PackId.Classic ? "CTGP-C" : "Lumi")
        : IsPublic ? "Other"
        : "Lock";

    public string GameMode => Rk is null && !IsPublic ? t("game_mode.private_room") : RrRooms.PackModes.Describe(Rk);

    public int AverageVr
    {
        get
        {
            var vrs = Players.Select(p => p.Vr).Where(v => v.HasValue).Select(v => v!.Value).ToList();
            return vrs.Count == 0 ? 0 : (int)vrs.Average();
        }
    }

    public RrPlayer? HostPlayer => Players.FirstOrDefault(p => p.IsOpenHost);

    public Mii? HostMii => HostPlayer?.FirstMii;
}
