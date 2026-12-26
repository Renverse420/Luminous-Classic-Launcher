using WheelWizard.Native;

namespace WheelWizard.Test.Features.Native;

public class SourcePatchTests
{
    // Made by git from the texts below. The dot is a line with nothing but the space in front of it
    public static readonly string Patch = """
        What this is for, in words.

        diff --git a/lib/new/empty.hpp b/lib/new/empty.hpp
        new file mode 100644
        index 0000000000000000000000000000000000000000..e69de29bb2d1d6434b8b29ae775ad8c2e48c5391
        diff --git a/lib/new/made.cpp b/lib/new/made.cpp
        new file mode 100644
        index 0000000000000000000000000000000000000000..7ffda2456ca3bcb3d558dadfa22fb4a591fbc552
        --- /dev/null
        +++ b/lib/new/made.cpp
        @@ -0,0 +1,2 @@
        +// new é
        +int made();
        diff --git a/src/end.cpp b/src/end.cpp
        index 66a52ee7a1d803dc57859c3e95ac9dcdc87c0164..0bfc124e7004685394b308b9f6c70ed4f750d546 100644
        --- a/src/end.cpp
        +++ b/src/end.cpp
        @@ -1,2 +1,2 @@
         first
        -second
        +second
        \ No newline at end of file
        diff --git a/src/game.cpp b/src/game.cpp
        index a44e1b3cf5ea0044f2eefaecdefbec69805a4456..a45d6846ec42c4c2a106b9a6b9da07b6a2350acf 100644
        --- a/src/game.cpp
        +++ b/src/game.cpp
        @@ -1,6 +1,7 @@
         one
         two
        -three
        +THREE
        +three and a half
         four
         five
         six
        @@ -9,4 +10,3 @@ eight
         nine
         ten
        ·
        -twelve
        diff --git a/src/no_end.cpp b/src/no_end.cpp
        index 5d5784f73e222aed4db33fdb16e103c9002c7494..c80aaded6a1a261dea48e1e19b1be5a1a875b167 100644
        --- a/src/no_end.cpp
        +++ b/src/no_end.cpp
        @@ -1,3 +1,3 @@
         int last() {
        -    return 1;
        +    return 2;
         }
        \ No newline at end of file

        """.ReplaceLineEndings("\n").Replace('·', ' ');

    /// <summary>The files the patch was made for, and what it makes of them.</summary>
    public static readonly IReadOnlyDictionary<string, (string Before, string After)> Files = new Dictionary<string, (string, string)>
    {
        ["lib/new/empty.hpp"] = ("", ""),
        ["lib/new/made.cpp"] = ("", "// new é\nint made();\n"),
        ["src/end.cpp"] = ("first\nsecond\n", "first\nsecond"),
        ["src/game.cpp"] = (
            "one\ntwo\nthree\nfour\nfive\nsix\nseven\neight\nnine\nten\n\ntwelve\n",
            "one\ntwo\nTHREE\nthree and a half\nfour\nfive\nsix\nseven\neight\nnine\nten\n\n"
        ),
        ["src/no_end.cpp"] = ("int last() {\n    return 1;\n}", "int last() {\n    return 2;\n}"),
    };

    [Fact]
    public void Patch_MakesWhatGitMeant()
    {
        var files = SourcePatch.Read(Patch);

        Assert.Equal(Files.Keys, files.Select(file => file.Path));
        Assert.Equal(["lib/new/empty.hpp", "lib/new/made.cpp"], files.Where(file => file.IsNew).Select(file => file.Path));
        Assert.All(files, file => Assert.Equal(Files[file.Path].After, file.Apply(Files[file.Path].Before)));
    }

    [Theory]
    [InlineData("", "e69de29bb2d1d6434b8b29ae775ad8c2e48c5391")]
    [InlineData("hello\n", "ce013625030ba8dba906f756967f9e9ca394464a")]
    public void Ids_AreGits(string text, string id) => Assert.Equal(id, SourcePatch.IdOf(text));

    [Theory]
    [InlineData("src/game.cpp", "one\ntwo\nthree\nfour\nfive\nsix\nseven\neight\nnine\nten\n\nTWELVE\n")] // at a line it changes
    [InlineData("src/game.cpp", "one\ntwo\nthree\nfour\nfive\nsix\nSEVEN\neight\nnine\nten\n\ntwelve\n")] // where it changes nothing
    [InlineData("src/game.cpp", "one\ntwo\nthree\nfour\nfive\nsix\nseven\neight\nnine\nten\n\ntwelve")]
    [InlineData("src/game.cpp", "")]
    public void AnotherFile_IsNotTaken(string path, string source)
    {
        var file = SourcePatch.Read(Patch).Single(file => file.Path == path);
        Assert.Throws<InvalidDataException>(() => file.Apply(source));
        Assert.Throws<InvalidDataException>(() => file.Apply(Files[path].After)); // changed already
    }

    [Theory]
    [InlineData("+THREE\n", "+DREI\n")] // what comes out isn't what was meant
    [InlineData("-three\n", "-drei\n")]
    [InlineData("@@ -1,6 +1,7 @@", "@@ -2,6 +2,7 @@")]
    [InlineData("@@ -9,4 +10,3 @@", "@@ -5,4 +6,3 @@")]
    public void DamagedChange_IsNotMade(string text, string damaged)
    {
        var file = SourcePatch.Read(Patch.Replace(text, damaged)).Single(file => file.Path == "src/game.cpp");
        Assert.Throws<InvalidDataException>(() => file.Apply(Files["src/game.cpp"].Before));
    }

    [Theory]
    [InlineData(" two\n", "")] // a line is missing
    [InlineData(" two\n", "two\n")]
    [InlineData("@@ -1,6 +1,7 @@\n", "")]
    [InlineData("new file mode 100644\n", "")]
    [InlineData("index a44e1b3cf5ea0044f2eefaecdefbec69805a4456..", "index a44e1b3..")] // ids cut short, as git does by itself
    [InlineData("new file mode 100644\n", "new file mode 100755\n")]
    [InlineData("--- a/src/game.cpp\n+++ b/src/game.cpp\n", "--- a/src/game.cpp\n+++ /dev/null\n")]
    [InlineData("--- a/src/game.cpp\n+++ b/src/game.cpp\n", "GIT binary patch\n")]
    [InlineData("b/src/game.cpp\nindex", "b/src/play.cpp\nindex")] // another name
    [InlineData("src/game.cpp", "../game.cpp")]
    [InlineData("src/game.cpp", "src/../../game.cpp")]
    [InlineData("a/src/game.cpp b/src/game.cpp", "a//game.cpp b//game.cpp")]
    [InlineData("src/game.cpp", "C:/game.cpp")]
    [InlineData("src/game.cpp", "src/END.cpp")] // on Windows the same file twice
    public void WhatIsNotUnderstood_IsRefused(string text, string changed)
    {
        Assert.Contains(text, Patch);
        Assert.Throws<InvalidDataException>(() => SourcePatch.Read(Patch.Replace(text, changed)));
    }

    [Fact]
    public void NoPatch_IsRefused() => Assert.Throws<InvalidDataException>(() => SourcePatch.Read("Nothing.\n"));
}
