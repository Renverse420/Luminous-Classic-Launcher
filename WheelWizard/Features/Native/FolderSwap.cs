namespace WheelWizard.Native;

/// <summary>Puts a finished folder in the place of another one, all of it or nothing.</summary>
public static class FolderSwap
{
    private const int Tries = 5;
    private static readonly TimeSpan Pause = TimeSpan.FromMilliseconds(300);

    /// <summary>
    /// Everything in <paramref name="fresh"/> takes the place of everything in <paramref name="target"/>, except what is called <paramref name="keep"/>
    /// there. Both are on the same drive, so files are only moved. When one of them can't be (a virus scanner looks at a new program first), it is tried
    /// again for a moment; if that doesn't help, everything is where it was, and the reason is thrown.
    /// </summary>
    public static async Task ReplaceAsync(string target, string fresh, string keep)
    {
        for (var attempt = 1; ; attempt++)
        {
            try
            {
                Replace(target, fresh, keep);
                return;
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException && attempt < Tries)
            {
                await Task.Delay(Pause);
            }
        }
    }

    private static void Replace(string target, string fresh, string keep)
    {
        var old = target + ".old";
        if (Directory.Exists(old))
            Directory.Delete(old, recursive: true);
        Directory.CreateDirectory(old);
        Directory.CreateDirectory(target);
        var moved = new Stack<(string From, string To)>();
        void Move(string from, string folder)
        {
            var to = Path.Combine(folder, Path.GetFileName(from));
            Rename(from, to);
            moved.Push((from, to));
        }
        try
        {
            foreach (var path in Directory.GetFileSystemEntries(target).Where(path => Path.GetFileName(path) != keep))
                Move(path, old);
            foreach (var path in Directory.GetFileSystemEntries(fresh))
                Move(path, target);
        }
        catch
        {
            while (moved.TryPop(out var step))
                Rename(step.To, step.From);
            throw;
        }
        TryDelete(old); // what is still open goes with the next one
    }

    private static void Rename(string from, string to)
    {
        if (File.Exists(from))
            File.Move(from, to);
        else
            Directory.Move(from, to);
    }

    public static void TryDelete(string folder)
    {
        try
        {
            if (Directory.Exists(folder))
                Directory.Delete(folder, recursive: true);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { }
    }
}
