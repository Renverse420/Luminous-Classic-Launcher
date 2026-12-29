namespace WheelWizard.Native;

/// <summary>
/// Puts a finished folder in the place of another one, all of it or nothing. Both are on the same drive, so files are only moved.
/// <para>
/// One file says that a folder is complete: the marker. It is the first one that leaves and the last one that arrives, so a folder is never taken for
/// complete while it is made of two halves. The files that were there wait beside the folder until the new ones are all in it. If the launcher is closed
/// in between, or another program holds a file for too long, <see cref="Recover"/> brings them back.
/// </para>
/// </summary>
public static class FolderSwap
{
    private const int Tries = 12;
    private const string OldMark = ".old-";

    /// <summary>
    /// Everything in <paramref name="fresh"/> takes the place of everything in <paramref name="target"/>, except what is called <paramref name="keep"/>
    /// there. When a file can't be moved (a virus scanner looks at a new program first), everything goes back and it is tried again, for about ten
    /// seconds. If that doesn't help, the reason is thrown.
    /// </summary>
    /// <param name="pause">Between the first two tries; it gets up to four times as long. For tests.</param>
    public static async Task ReplaceAsync(string target, string fresh, string keep, string marker, TimeSpan? pause = null)
    {
        Task WaitAfter(int attempt) => Task.Delay((pause ?? TimeSpan.FromMilliseconds(250)) * Math.Min(attempt, 4));

        var swap = new Swap(target, fresh, keep, marker);
        // Two halves of the old one would wait in two places otherwise
        for (var attempt = 1; !Recover(target, marker); attempt++)
        {
            if (attempt == Tries)
                throw new IOException($"Another program has files of {target} open.");
            await WaitAfter(attempt);
        }
        for (var attempt = 1; ; attempt++)
        {
            try
            {
                swap.Run();
                break;
            }
            catch (Exception ex) when (IsHeld(ex) && attempt < Tries)
            {
                await WaitAfter(attempt);
            }
        }
        for (var attempt = 1; !RemoveOld(target, marker) && attempt < Tries; attempt++) // what is still held then goes with the next swap
            await WaitAfter(attempt);
    }

    /// <summary>
    /// After a swap that was interrupted: the files that were there before go back. Does nothing for a folder that is complete, or that never was.
    /// False when a file is held: the rest then waits for the next call.
    /// </summary>
    public static bool Recover(string target, string marker)
    {
        try
        {
            if (File.Exists(Path.Combine(target, marker)))
                return true;
            var old = OldFolders(target).FirstOrDefault(folder => File.Exists(Path.Combine(folder, marker)));
            if (old is null)
                return true;
            Directory.CreateDirectory(target);
            foreach (var path in Entries(old, marker, markerIsFirst: false))
            {
                var place = Path.Combine(target, Path.GetFileName(path));
                // A new one that had arrived already
                if (Directory.Exists(place))
                    Directory.Delete(place, recursive: true);
                else
                    File.Delete(place);
                Rename(path, place);
            }
            TryDelete(old);
            return true;
        }
        catch (Exception ex) when (IsHeld(ex))
        {
            return false;
        }
    }

    private sealed class Swap(string target, string fresh, string keep, string marker)
    {
        private readonly string _old = $"{target}{OldMark}{DateTime.UtcNow:yyyyMMddHHmmssfff}";
        private readonly Stack<(string From, string To)> _moved = new();

        // Once, and before anything else: what is missing later was taken away by a virus scanner, and without it there is no new game
        private readonly List<string> _new = Entries(fresh, marker, markerIsFirst: false);
        private readonly List<string> _newFiles =
        [
            .. Directory
                .GetFiles(fresh, "*", SearchOption.AllDirectories)
                .Where(file => !GoesAlong(file))
                .Select(file => Path.GetRelativePath(fresh, file)),
        ];

        public void Run()
        {
            Undo(); // what an earlier try couldn't put back
            try
            {
                Directory.CreateDirectory(target);
                Directory.CreateDirectory(_old);
                foreach (var path in Entries(target, marker, markerIsFirst: true).Where(path => Path.GetFileName(path) != keep))
                    Move(path, _old);
                foreach (var path in _new)
                {
                    if (
                        Path.GetFileName(path) == marker
                        && _newFiles.Find(file => file != marker && !File.Exists(Path.Combine(target, file))) is { } gone
                    )
                        throw new FileNotFoundException(IsGone(gone), gone);
                    Move(path, target);
                }
            }
            catch
            {
                try
                {
                    Undo();
                    Directory.Delete(_old); // empty again
                }
                catch (Exception ex) when (IsHeld(ex)) { } // the next try goes on with it, and after the last one Recover
                throw;
            }
        }

        private void Move(string from, string folder)
        {
            var to = Path.Combine(folder, Path.GetFileName(from));
            Rename(from, to);
            _moved.Push((from, to));
        }

        private void Undo()
        {
            while (_moved.TryPeek(out var step))
            {
                if (File.Exists(step.To) || Directory.Exists(step.To)) // else a virus scanner took it away
                    Rename(step.To, step.From);
                _moved.Pop();
            }
        }
    }

    private static List<string> Entries(string folder, string marker, bool markerIsFirst) =>
        [
            .. Directory
                .GetFileSystemEntries(folder)
                .Where(path => !GoesAlong(path))
                .OrderBy(path => (Path.GetFileName(path) == marker) != markerIsFirst),
        ];

    /// <summary>
    /// What a drive has no place for (a Finder tag on exFAT, for example), macOS keeps in a second file beside the first, "._name", and moves that one
    /// along by itself: it is gone when its own turn comes.
    /// </summary>
    private static bool GoesAlong(string path) =>
        OperatingSystem.IsMacOS() && Path.GetFileName(path).StartsWith("._", StringComparison.Ordinal);

    /// <summary>The newest first.</summary>
    private static IEnumerable<string> OldFolders(string target)
    {
        var parent = Path.GetDirectoryName(target)!;
        return Directory.Exists(parent)
            ? Directory.GetDirectories(parent, Path.GetFileName(target) + OldMark + "*").OrderDescending(StringComparer.Ordinal)
            : [];
    }

    /// <summary>False when something of them is still there.</summary>
    private static bool RemoveOld(string target, string marker)
    {
        try
        {
            foreach (var old in OldFolders(target))
            {
                File.Delete(Path.Combine(old, marker)); // from here on nobody takes it for one that has to come back
                NativeBuildService.DeleteDirectory(old);
            }
            return true;
        }
        catch (Exception ex) when (IsHeld(ex))
        {
            return false;
        }
    }

    private static bool IsHeld(Exception ex) => ex is IOException or UnauthorizedAccessException;

    public static string IsGone(string file) => $"{Path.GetFileName(file)} is gone. A virus scanner may have taken it away.";

    private static void Rename(string from, string to)
    {
        if (File.Exists(from))
            File.Move(from, to);
        else if (Directory.Exists(from))
            Directory.Move(from, to);
        else
            throw new FileNotFoundException(IsGone(from), from);
    }

    public static void TryDelete(string folder)
    {
        try
        {
            NativeBuildService.DeleteDirectory(folder);
        }
        catch (Exception ex) when (IsHeld(ex)) { }
    }
}
