using System.Text;
using System.Text.RegularExpressions;
using WheelWizard.Native;

namespace WheelWizard.Test.Features.Native;

public sealed class RendererPatchTests : IDisposable
{
    internal const string LibraryList = "Dependencies/native_prebuilt/native_prebuilt.cmake";

    // Parts of WiiCompiled v0.9.12's list. The script that writes it mixes the line ends
    internal const string Libraries =
        "set(MKW_NP_COMPILE_OPTIONS \"\")\r\nset(MKW_NP_LINK_LIBRARIES\r\n    \"@PKG@/lib/libaurora_gx.a\"\n    \"@PKG@/lib/libaurora_pad.a\"\n"
        + "    \"mkw_np::png_shared\"\n    \"@PKG@/lib/libaurora_core.a\"\n    \"@PKG@/lib/libxxhash.a\")\r\nadd_library(mkw_np::SDL3-shared SHARED IMPORTED GLOBAL)\r\n";

    private static readonly DateTime LongAgo = new(2020, 1, 1, 0, 0, 0, DateTimeKind.Utc);

    private readonly string _workspace = Directory.CreateTempSubdirectory("lcl-renderer-").FullName;

    public RendererPatchTests()
    {
        // As the setup ships them, with Windows' line ends
        foreach (var (path, (before, _)) in SourcePatchTests.Files.Where(file => file.Value.Before.Length > 0))
            Put(path, before.Replace("\n", "\r\n"));
        Put("src/other.cpp", "not in the patch\r\n");
        Put(LibraryList, Libraries);
    }

    public void Dispose() => Directory.Delete(_workspace, recursive: true);

    [Theory]
    [InlineData("\n")]
    [InlineData("\r\n")]
    public void Changes_ComeIntoTheWorkspace_AndLeaveNothingBehind(string lineEnd)
    {
        foreach (var (path, (before, _)) in SourcePatchTests.Files.Where(file => file.Value.Before.Length > 0))
            Put(path, before.Replace("\n", lineEnd));
        var shipped = All();
        for (var i = 0; i < 2; i++)
        {
            RendererPatch.Set(_workspace, SourcePatchTests.Patch);
            Assert.All(SourcePatchTests.Files, file => Assert.Equal(file.Value.After, Get(file.Key)));
            Assert.Equal(RendererPatch.WithOwnAurora(Libraries.Replace("\r\n", "\n")), Get(LibraryList));
            Assert.Equal("not in the patch\r\n", Get("src/other.cpp"));

            RendererPatch.Set(_workspace, null);
            Assert.Equal(shipped, All());
        }
    }

    /// <summary>A Mac: its setup has aurora only as source code, and nothing to say about ready-made libraries.</summary>
    [Fact]
    public void WhereAuroraIsCompiledAnyway_OnlyTheSourceIsChanged()
    {
        File.Delete(PathOf(LibraryList));
        var shipped = All();
        for (var i = 0; i < 2; i++)
        {
            RendererPatch.Set(_workspace, SourcePatchTests.Patch, isReadyMade: false);
            Assert.All(SourcePatchTests.Files, file => Assert.Equal(file.Value.After, Get(file.Key)));
            Assert.False(File.Exists(PathOf(LibraryList)));

            RendererPatch.Set(_workspace, null, isReadyMade: false);
            Assert.Equal(shipped, All());
        }
    }

    [Fact]
    public void WithoutChanges_NothingIsTouched()
    {
        var shipped = All();
        RendererPatch.Set(_workspace, wanted: false, isReadyMade: true);
        Assert.Equal(shipped, All());
        Assert.All(
            Directory.GetFiles(_workspace, "*", SearchOption.AllDirectories),
            file => Assert.Equal(LongAgo, File.GetLastWriteTimeUtc(file))
        );
    }

    [Fact]
    public void OnlyWhatChanges_IsCompiledAgain()
    {
        RendererPatch.Set(_workspace, SourcePatchTests.Patch);
        foreach (var path in SourcePatchTests.Files.Keys.Append(LibraryList))
            File.SetLastWriteTimeUtc(PathOf(path), LongAgo);
        RendererPatch.Set(_workspace, SourcePatchTests.Patch);
        Assert.All(SourcePatchTests.Files.Keys.Append(LibraryList), path => Assert.Equal(LongAgo, File.GetLastWriteTimeUtc(PathOf(path))));

        // Back to what it was, but not with the old time: Ninja would keep what was compiled from the changed files
        RendererPatch.Set(_workspace, null);
        Assert.Equal(LongAgo, File.GetLastWriteTimeUtc(PathOf("src/other.cpp")));
        Assert.All(["src/end.cpp", "src/game.cpp", LibraryList], path => Assert.True(File.GetLastWriteTimeUtc(PathOf(path)) > LongAgo));
    }

    [Theory]
    [InlineData("src/game.cpp", "another line\r\n")]
    [InlineData("src/game.cpp", null)]
    [InlineData("lib/new/made.cpp", "WiiCompiled's own\r\n")]
    [InlineData(LibraryList, "set(MKW_NP_LINK_LIBRARIES\n    \"@PKG@/lib/libaurora_gx.a\")\n")]
    [InlineData(LibraryList, null)]
    public void AnotherWiiCompiled_StopsTheBuild_AndStaysAsItIs(string path, string? content)
    {
        if (content is null)
            File.Delete(PathOf(path));
        else
            Put(path, content);
        var before = All();
        var error = Assert.Throws<InvalidDataException>(() => RendererPatch.Set(_workspace, SourcePatchTests.Patch));
        Assert.Equal(before, All());
        // Also when it is WiiCompiled as it was, and only damaged: nobody has to stay like this
        Assert.Contains("delete the native versions in Settings > Packs and build again", error.Message);
    }

    [Fact]
    public void ChangedFilesWithoutTheirOriginals_AreNotChangedTwice()
    {
        RendererPatch.Set(_workspace, SourcePatchTests.Patch);
        File.Delete(PathOf(RendererPatch.ListName));
        foreach (var kept in Directory.GetFiles(_workspace, "*.original", SearchOption.AllDirectories))
            File.Delete(kept);
        var before = All();
        Assert.Throws<InvalidDataException>(() => RendererPatch.Set(_workspace, SourcePatchTests.Patch));
        Assert.Equal(before, All());
    }

    [Fact]
    public void AnotherLaunchersChanges_ArePutBack_WhereThisOneHasNone()
    {
        var shipped = All();
        RendererPatch.Set(_workspace, SourcePatchTests.Patch);

        // This one leaves game.cpp and made.cpp alone
        var sections = SourcePatchTests.Patch.Split("diff --git ");
        RendererPatch.Set(
            _workspace,
            string.Join("diff --git ", sections.Where(section => !section.Contains("game.cpp") && !section.Contains("made.cpp")))
        );

        Assert.Equal(shipped["src/game.cpp"], All()["src/game.cpp"]);
        Assert.Equal(
            ["Dependencies/native_prebuilt/native_prebuilt.cmake", "lib/new/empty.hpp", "src/end.cpp", "src/no_end.cpp"],
            File.ReadAllLines(PathOf(RendererPatch.ListName)).Select(line => line.Split(' ')[1]).Order(StringComparer.Ordinal)
        );
        Assert.False(File.Exists(PathOf("lib/new/made.cpp")));
        Assert.False(File.Exists(PathOf("src/game.cpp.original")));
        Assert.Equal(SourcePatchTests.Files["src/end.cpp"].After, Get("src/end.cpp"));

        RendererPatch.Set(_workspace, null);
        Assert.Equal(shipped, All());
    }

    /// <summary>The launcher ends, or the power goes off, before the first change, in the middle of a file, and before the last one.</summary>
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void WhateverWasInterrupted_IsPutRight(bool goesOn)
    {
        var shipped = All();
        RendererPatch.Set(_workspace, SourcePatchTests.Patch);
        var withChanges = All();
        string[] changed = ["src/end.cpp", "src/game.cpp", "src/no_end.cpp", LibraryList];
        foreach (var stop in Enumerable.Range(0, 4))
        {
            // Only the list is there
            foreach (var path in changed)
            {
                File.WriteAllText(PathOf(path), shipped[path], Encoding.Latin1);
                File.Delete(PathOf(path) + ".original");
            }
            File.Delete(PathOf("lib/new/made.cpp"));
            File.Delete(PathOf("lib/new/empty.hpp"));
            if (stop == 1)
                File.WriteAllText(PathOf("src/game.cpp.original"), "one\r\ntw"); // while the file was kept
            if (stop == 2)
            {
                File.WriteAllText(PathOf("src/game.cpp.original"), shipped["src/game.cpp"], Encoding.Latin1);
                File.WriteAllText(PathOf("src/game.cpp"), "one\ntwo\nTHR"); // while it was changed
            }
            if (stop == 3)
                Put("lib/new/made.cpp", "// n");

            RendererPatch.Set(_workspace, goesOn ? SourcePatchTests.Patch : null);
            Assert.Equal(goesOn ? withChanges : shipped, All());
            RendererPatch.Set(_workspace, SourcePatchTests.Patch);
            Assert.Equal(withChanges, All());
        }
    }

    /// <summary>Stopped by a file that can't be written: a folder has its name.</summary>
    [Theory]
    [InlineData("lib/new/made.cpp")]
    [InlineData("src/game.cpp.original")]
    [InlineData(LibraryList + ".original")]
    public void WhateverIsChangedByThen_IsPutBack(string path)
    {
        var shipped = All();
        Directory.CreateDirectory(PathOf(path));
        Assert.ThrowsAny<Exception>(() => RendererPatch.Set(_workspace, SourcePatchTests.Patch));
        Directory.Delete(PathOf(path));
        Assert.True(File.Exists(PathOf("lib/new/empty.hpp")));

        RendererPatch.Set(_workspace, null);
        Assert.Equal(shipped, All());
    }

    [Fact]
    public void Aurora_ComesFromTheGamesOwnBuild_AndOnlyFromThere()
    {
        var changed = RendererPatch.WithOwnAurora(Libraries.Replace("\r\n", "\n"));
        Assert.DoesNotContain("libaurora_gx.a", changed);
        Assert.DoesNotContain("libaurora_core.a", changed);
        // At their old places: the libraries that they need come behind them
        Assert.Contains("    \"lcl_aurora_gx\"\n    \"@PKG@/lib/libaurora_pad.a\"\n", changed);
        Assert.Contains("    \"mkw_np::png_shared\"\n    \"lcl_aurora_core\"\n    \"@PKG@/lib/libxxhash.a\")\n", changed);
        Assert.EndsWith("\nadd_subdirectory(\"${MKW_NP_AURORA_DIR}/lib\" \"${CMAKE_BINARY_DIR}/lcl_aurora\" EXCLUDE_FROM_ALL)\n", changed);
        Assert.Throws<InvalidDataException>(() => RendererPatch.WithOwnAurora(changed));
    }

    [Fact]
    public void AnotherPatch_IsAnotherBuild()
    {
        Assert.Matches("^[0-9a-f]{64}$", RendererPatch.Fingerprint);
        Assert.Equal(RendererPatch.FingerprintOf(RendererPatch.ReadPatch()), RendererPatch.Fingerprint);

        var fingerprint = RendererPatch.FingerprintOf(SourcePatchTests.Patch);
        Assert.NotEqual(fingerprint, RendererPatch.Fingerprint);
        Assert.NotEqual(fingerprint, RendererPatch.FingerprintOf(SourcePatchTests.Patch.Replace("..0bfc124e", "..1bfc124e")));
        // Nobody waits for a build because of the words above the changes
        Assert.Equal(fingerprint, RendererPatch.FingerprintOf(SourcePatchTests.Patch.Replace("in words", "in other words")));
    }

    // ---------------------------------------------------------------- the patch the launcher ships

    [Fact]
    public void ShippedPatch_IsWhole()
    {
        var files = SourcePatch.Read(RendererPatch.ReadPatch());
        Assert.All(files, file => Assert.True(file.Path.StartsWith("runtime/") || file.Path.StartsWith("aurora-main/"), file.Path));
        // Those it changes are only on a player's computer; the new ones have to come out as git had them
        Assert.All(files.Where(file => file.IsNew), file => file.Apply(""));
        // It makes both libraries that RendererPatch puts in place of the ready-made ones
        const string aurora = "aurora-main/lib/";
        var libraries = files.Single(file => file.Path == aurora + "CMakeLists.txt").Apply("");
        Assert.All(["lcl_aurora_gx", "lcl_aurora_core"], name => Assert.Matches($@"(?m)^\w+\({name}\b", libraries));
        // They name every file that is compiled: one that is missing there stops each build at its very end. The stubs are for other systems
        Assert.All(
            files.Where(file =>
                file.IsNew && file.Path.StartsWith(aurora) && file.Path.EndsWith(".cpp") && !file.Path.EndsWith("_stub.cpp")
            ),
            file => Assert.Matches($@"(?m)^\s+{Regex.Escape(file.Path[aurora.Length..])}\)?$", libraries)
        );
    }

    [Fact]
    public void ShippedPatch_SaysWhatItIsFor_AndWhoseItIs()
    {
        var patch = RendererPatch.ReadPatch();
        var about = patch[..patch.IndexOf("diff --git ", StringComparison.Ordinal)];
        // Another WiiCompiled needs another patch: until then every native version would be WiiCompiled's own
        Assert.Contains($"WiiCompiled {NativeToolkitRelease.Tag.TrimStart('v')}", about);
        // WiiCompiled's license, and that NVIDIA's part isn't in it
        Assert.All(["GPL-3.0", "NVIDIA's license"], license => Assert.Contains(license, about));
        // Aurora's asks for its own words, wherever its lines go
        Assert.All(
            ["The MIT License", "Copyright (c) 2022 Luke Street", "Permission is hereby granted", "THE SOFTWARE IS PROVIDED \"AS IS\""],
            words => Assert.Contains(words, about)
        );
    }

    [Theory]
    [InlineData("runtime/src/discord_presence.cpp")] // DiscordThread
    [InlineData("runtime/src/recomp_mod_loader.cpp")] // PackWrites
    [InlineData("runtime/src/hle/net/network_socket.cpp")] // LoginCodePort
    [InlineData("runtime/src/product/retro_rewind_product.cpp")] // the window's title
    [InlineData("runtime/include/guest_abi/guest_versions.inc")] // KoreanDisc
    [InlineData("runtime/include/guest_abi/guest_region.h")]
    [InlineData(LibraryList)] // RendererPatch itself
    public void ShippedPatch_LeavesTheOthersFilesAlone(string path)
    {
        // Each of them starts from the file as WiiCompiled ships it, so the second one would undo what the first one did
        Assert.DoesNotContain(
            SourcePatch.Read(RendererPatch.ReadPatch()),
            file => file.Path.Equals(path, StringComparison.OrdinalIgnoreCase)
        );
    }

    [Fact]
    public void ShippedPatch_HasNothingOfNvidias_AndNothingPrivate()
    {
        var patch = RendererPatch.ReadPatch();
        // NVIDIA's license doesn't let its SDK's source code become a part of a program under the GPL
        Assert.DoesNotMatch(new Regex(@"copyright[^\n]*nvidia|nvidia[^\n]*all rights reserved", RegexOptions.IgnoreCase), patch);
        Assert.DoesNotMatch(
            new Regex(@"^\+\s*#\s*include[^\n]*(nvsdk|nvngx|sl\.h|sl_)", RegexOptions.IgnoreCase | RegexOptions.Multiline),
            patch
        );
        // Where it was made
        Assert.DoesNotMatch(new Regex(@"[a-z]:[\\/]+users[\\/]|/home/|/users/", RegexOptions.IgnoreCase), patch);
        // What was only there to measure it
        Assert.DoesNotMatch(new Regex(@"/\*DEV\*/|dev_dump|frame_log|DLSS_(DEV|DUMP)"), patch);
    }

    private string PathOf(string path) => Path.Combine([_workspace, .. path.Split('/')]);

    private void Put(string path, string content)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(PathOf(path))!);
        File.WriteAllText(PathOf(path), content, Encoding.Latin1);
        File.SetLastWriteTimeUtc(PathOf(path), LongAgo);
    }

    private string Get(string path) => File.ReadAllText(PathOf(path), Encoding.Latin1);

    /// <summary>Every file of the workspace, byte for byte.</summary>
    private SortedDictionary<string, string> All() =>
        new(
            Directory
                .GetFiles(_workspace, "*", SearchOption.AllDirectories)
                .Select(file => Path.GetRelativePath(_workspace, file).Replace('\\', '/'))
                .ToDictionary(path => path, Get),
            StringComparer.Ordinal
        );
}
