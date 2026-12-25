using System.Text.RegularExpressions;
using WheelWizard.Native;

namespace WheelWizard.Test.Features.Native;

public sealed class KoreanDiscTests : IDisposable
{
    private readonly string _workspace = Directory.CreateTempSubdirectory("lcl-korea").FullName;

    // Parts of WiiCompiled v0.9.12's runtime/include/guest_abi files
    private const string Table = """
        // PAL maps to itself.

        MKW_REGION_RANGE(NtscU, 80000000, 8000802F, +0x0)
        MKW_REGION_RANGE(NtscU, 809C496C, 809C496F, -0x4820)

        MKW_REGION_RANGE(NtscJ, 80000000, 80008023, +0x0)
        MKW_REGION_RANGE(NtscJ, 800080E8, 8000ADBF, -0xA4)
        """;

    private const string Header = """
        inline constexpr Facts kFacts[kCount] = {
            {"RMCE01", 'E', 0x524D4345u, 0u, 0x80394E00u, "USA", "RVL-001(USA)", "LU", "NTSC", "US"},
            {"RMCJ01", 'J', 0x524D434Au, 0u, 0x80398B00u, "JPN", "RVL-001(JPN)", "LJ", "NTSC", "JP"},
        };
        """;

    public void Dispose() => Directory.Delete(_workspace, true);

    [Fact]
    public void TheProject_IsTheKoreanDiscs()
    {
        var yaml = KoreanDisc.Resource("recomp.yml");
        Assert.True(KoreanDisc.IsKorean(yaml));
        Assert.Equal("K", NativeProject.Region(yaml));
        Assert.Equal("3098a1e9259b4915e32a4ccb5a1f124823f2a0914db29cd2476e10bdb01a77da", NativeProject.DolSha256(yaml));
        Assert.Equal(0x804FE300u, NativeProject.StaticRAddress(yaml));
        Assert.Equal(0x800ED760u, NativeProject.LoginHook(yaml));
        Assert.Equal("0x800060A4", NativeProject.EntryPoint(yaml));
        Assert.DoesNotContain("RMCJ", yaml);
    }

    [Fact]
    public void TheTranslator_GetsAReleaseItKnows()
    {
        var yaml = KoreanDisc.ForTranslator(NativeProject.WithPackProfiles(KoreanDisc.Resource("recomp.yml"), [], true));
        Assert.Contains("game_id: RMCJ01", yaml);
        Assert.Contains("requires_game_id: RMCJ01", yaml);
        Assert.Contains("region: K", yaml);
        Assert.DoesNotContain("RMCK01", yaml);
        Assert.Equal("game_id: RMCP01", KoreanDisc.ForTranslator("game_id: RMCP01"));
    }

    [Fact]
    public void TheMapAndTheTable_AreWellFormed()
    {
        var addresses = KoreanDisc.Resource("MAP.txt").Split('\n').Where(line => line.Length > 0 && line[0] != '#').ToList();
        Assert.True(addresses.Count > 29000);
        Assert.All(addresses, line => Assert.Matches("^[0-9a-f]{8} \\S", line));
        var starts = addresses.Select(line => Convert.ToUInt32(line[..8], 16)).ToList();
        Assert.Equal(starts.Distinct().Order(), starts);

        // As the translator reads them: sorted, no overlap
        var last = 0L;
        foreach (var line in KoreanDisc.Resource("guest_versions.inc").Split('\n', StringSplitOptions.RemoveEmptyEntries))
        {
            var range = Regex.Match(line, @"^MKW_REGION_RANGE\(NtscK, ([0-9A-F]{8}), ([0-9A-F]{8}), [+-]0x[0-9A-F]+\)$");
            Assert.True(range.Success, line);
            var (first, end) = (Convert.ToInt64(range.Groups[1].Value, 16), Convert.ToInt64(range.Groups[2].Value, 16));
            Assert.True(first > last && end >= first, line);
            last = end;
        }
    }

    [Theory]
    [InlineData("\n")]
    [InlineData("\r\n")]
    public void TheRuntime_IsKoreanForAKoreanDiscOnly(string newLine)
    {
        var folder = Directory.CreateDirectory(Path.Combine(_workspace, "runtime", "include", "guest_abi")).FullName;
        var (table, header) = (Path.Combine(folder, "guest_versions.inc"), Path.Combine(folder, "guest_region.h"));
        var (shippedTable, shippedHeader) = (Table.ReplaceLineEndings(newLine), Header.ReplaceLineEndings(newLine));
        File.WriteAllText(table, shippedTable);
        File.WriteAllText(header, shippedHeader);

        KoreanDisc.SetRuntime(_workspace, false);
        Assert.Equal(2, Directory.GetFiles(folder).Length);

        for (var i = 0; i < 2; i++)
        {
            KoreanDisc.SetRuntime(_workspace, true);
            Assert.Contains("(NtscU, 809C496C", File.ReadAllText(table));
            Assert.DoesNotContain("8000ADBF, -0xA4", File.ReadAllText(table));
            Assert.Contains("(NtscJ, 809BD6E0, 809C4C93, -0x119C0)", File.ReadAllText(table));
            Assert.Contains("\"RMCK01\", 'K'", File.ReadAllText(header));
            Assert.Contains("\"RMCE01\", 'E'", File.ReadAllText(header));
            Assert.DoesNotContain("RMCJ01", File.ReadAllText(header));

            // Nothing is written when nothing changes: a new time would compile everything again
            File.SetLastWriteTimeUtc(table, new(2020, 1, 1, 0, 0, 0, DateTimeKind.Utc));
            KoreanDisc.SetRuntime(_workspace, true);
            Assert.Equal(2020, File.GetLastWriteTimeUtc(table).Year);

            KoreanDisc.SetRuntime(_workspace, false);
            Assert.Equal(shippedTable, File.ReadAllText(table));
            Assert.Equal(shippedHeader, File.ReadAllText(header));
        }
    }

    [Fact]
    public void AnotherRuntime_IsRefused()
    {
        Assert.Throws<InvalidDataException>(() => KoreanDisc.WithKoreanTable("nothing", ""));
        Assert.Throws<InvalidDataException>(() => KoreanDisc.WithKoreanFacts("nothing"));
    }

    [Fact]
    public void TheProject_IsAddedNextToTheOthers()
    {
        KoreanDisc.AddProject(_workspace);
        var folder = Path.Combine(_workspace, "projects", KoreanDisc.ProjectName);
        File.WriteAllText(Path.Combine(folder, "recomp.yml"), "with the packs");
        KoreanDisc.AddProject(_workspace);
        Assert.Equal("with the packs", File.ReadAllText(Path.Combine(folder, "recomp.yml")));
        Assert.Equal(KoreanDisc.Resource("recomp.yml"), File.ReadAllText(Path.Combine(folder, "recomp.yml.original")));
        Assert.Equal(KoreanDisc.Resource("MAP.txt"), File.ReadAllText(Path.Combine(folder, "MAP.txt")));
    }
}
