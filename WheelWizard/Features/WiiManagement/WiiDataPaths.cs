using System.IO.Abstractions;

namespace WheelWizard.WiiManagement;

public static class WiiDataPaths
{
    public static string GetMiiDbFilePath(this IPath path, string nandFolder) =>
        path.Combine(nandFolder, "shared2", "menu", "FaceLib", "RFL_DB.dat");

    /// <summary>Both packs keep the extended VR/BR here (CTGP Classic since v5 Beta 27).</summary>
    public static string GetPackRatingFilePath(this IPath path, string nandFolder) =>
        path.Combine(nandFolder, "shared2", "Pulsar", "LumRedux", "LUMRating.pul");
}
