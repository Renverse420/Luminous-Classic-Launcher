// MiiTest kill [rounds] [folder]: a launcher of its own begins an exchange of the Miis and is ended at a random moment. Then the player goes on in one of the two lists, and the next exchange
// has to have everything: nothing lost, nothing undone, nothing twice. The folder can be on another drive. Also the state in which Windows leaves a swap that was cut in two.
using System.Buffers.Binary;
using System.Diagnostics;
using System.Text;
using Microsoft.Extensions.DependencyInjection;
using WheelWizard;
using WheelWizard.Native;
using WheelWizard.Settings;
using WheelWizard.WiiManagement.MiiManagement;
using WheelWizard.WiiManagement.MiiManagement.Domain.Mii;

internal static class Kill
{
    private static readonly string List = Path.Combine("shared2", "menu", "FaceLib", "RFL_DB.dat");
    private const int CrcAt = 0x1F1DE;

    // Dolphin under a name that no running program has: this one's own would count as a running Dolphin
    private static readonly string Program = Path.Combine(
        AppContext.BaseDirectory,
        "MiiTest" + (OperatingSystem.IsWindows() ? ".exe" : "")
    );
    private static readonly string StandIn = Path.Combine(
        AppContext.BaseDirectory,
        "Stand-in" + (OperatingSystem.IsWindows() ? ".exe" : "")
    );

    private static ServiceProvider Launcher(string data, string user)
    {
        var services = new ServiceCollection();
        services.AddWheelWizardServices(new FixedLocation(data));
        var provider = services.BuildServiceProvider();
        var settings = provider.GetRequiredService<ISettingsManager>();
        settings.LoadSettings();
        if (!settings.Set(settings.DOLPHIN_LOCATION, StandIn) || !settings.Set(settings.USER_FOLDER_PATH, user))
            throw new InvalidOperationException("The launcher doesn't take the made-up Dolphin");
        return provider;
    }

    public static int Exchange(string data, string user)
    {
        using var launcher = Launcher(data, user);
        var both = launcher.GetRequiredService<INativeMiis>();
        Console.WriteLine("go");
        Console.Out.Flush();
        both.Exchange();
        Console.WriteLine("done");
        return 0;
    }

    private static byte[] Mii(string name, int number, bool isNative = false)
    {
        var mii = new byte[74];
        Encoding.BigEndianUnicode.GetBytes(name).CopyTo(mii, 2);
        BinaryPrimitives.WriteUInt32BigEndian(mii.AsSpan(0x18), 0x80000000 | (uint)number);
        BinaryPrimitives.WriteUInt32BigEndian(mii.AsSpan(0x1C), isNative ? 0xC8123456 : 0x24010203);
        return mii;
    }

    private static void Save(string path, byte[] list)
    {
        var crc = 0;
        for (var i = 0; i < CrcAt; i++)
        {
            crc ^= list[i] << 8;
            for (var bit = 0; bit < 8; bit++)
                crc = (crc & 0x8000) != 0 ? (crc << 1 ^ 0x1021) & 0xFFFF : crc << 1;
        }
        BinaryPrimitives.WriteUInt16BigEndian(list.AsSpan(CrcAt), (ushort)crc);
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        File.WriteAllBytes(path, list);
    }

    private static string NameAt(byte[] list, int i) => Encoding.BigEndianUnicode.GetString(list, 4 + 74 * i + 2, 20).TrimEnd('\0');

    private static string[] Names(string path)
    {
        var list = File.ReadAllBytes(path);
        return [.. Enumerable.Range(0, 100).Where(i => list[4 + 74 * i + 0x18] != 0).Select(i => NameAt(list, i))];
    }

    /// <summary>The first of these names that is there becomes the other; none: a new Mii.</summary>
    private static void Change(string path, string[] from, string? to, int number)
    {
        var list = File.ReadAllBytes(path);
        var place = Enumerable.Range(0, 100).FirstOrDefault(i => from.Contains(NameAt(list, i)), -1);
        if (place < 0 && from.Length > 0)
            return;
        if (place < 0)
            place = Enumerable.Range(0, 100).First(i => list[4 + 74 * i + 0x18] == 0);
        (to is null ? new byte[74] : Mii(to, number, number == 7)).CopyTo(list, 4 + 74 * place);
        Save(path, list);
    }

    /// <summary>Windows swaps files in two steps. Ended between them, the new list is there under another name only, and My Miis has to find it.</summary>
    public static int Swap(string where)
    {
        File.Copy(Program, StandIn, true);
        var bad = 0;
        foreach (var state in new[] { "everything closed", "Dolphin open", "no PC version", "no PC version, Dolphin open" })
        {
            var work = Path.Combine(where, "lcl swap " + Guid.NewGuid().ToString("N")[..8]);
            var (data, user) = (Path.Combine(work, "data"), Path.Combine(work, "user"));
            var (dolphin, native) = (Path.Combine(user, "Wii", List), Path.Combine(data, "Native", "NAND", List));
            var list = new byte[779_968];
            foreach (var (name, i) in new[] { "Ann", "Bea", "Cleo" }.Select((name, i) => (name, i)))
                Mii(name, i + 1).CopyTo(list, 4 + 74 * i);
            Save(dolphin, list);
            using (var first = Launcher(data, user))
            {
                if (!state.StartsWith("no PC"))
                    first.GetRequiredService<INativeMiis>().Exchange();
                var miis = first.GetRequiredService<IMiiRepositoryService>();
                var blocks = miis.LoadAllBlocks();
                blocks[3] = Mii("Nina", 4);
                if (miis.SaveAllBlocks(blocks).IsFailure)
                    throw new InvalidOperationException("My Miis can't save");
            }
            File.Move(dolphin, dolphin + ".tmp");
            if (!File.Exists(dolphin + ".bak"))
                throw new InvalidOperationException("no .bak");

            using var open = state.EndsWith("open")
                ? Process.Start(new ProcessStartInfo(StandIn, "wait") { UseShellExecute = false, CreateNoWindow = true })
                : null;
            string[] seen;
            using (var launcher = Launcher(data, user))
                seen =
                [
                    .. launcher
                        .GetRequiredService<IMiiRepositoryService>()
                        .LoadAllBlocks()
                        .Where(mii => mii[0x18] != 0)
                        .Select(mii => Encoding.BigEndianUnicode.GetString(mii, 2, 20).TrimEnd('\0')),
                ];
            open?.Kill();
            open?.WaitForExit();
            string[] afterwards;
            using (var launcher = Launcher(data, user))
            {
                launcher.GetRequiredService<INativeMiis>().Exchange();
                afterwards = Names(dolphin);
            }
            var isFine =
                seen.Contains("Nina")
                && seen.Length == 4
                && afterwards.SequenceEqual(["Ann", "Bea", "Cleo", "Nina"])
                && Names(native).SequenceEqual(afterwards);
            Console.WriteLine(
                $"{(isFine ? "ok   " : "WRONG")}  {state}: My Miis [{string.Join(' ', seen)}], then Dolphin [{string.Join(' ', afterwards)}], PC version [{string.Join(' ', Names(native))}]"
            );
            bad += isFine ? 0 : 1;
            Directory.Delete(work, true);
        }
        return bad == 0 ? 0 : 1;
    }

    public static int Run(int rounds, string where)
    {
        var random = new Random(20261231);
        File.Copy(Program, StandIn, true);
        var (bad, middle) = (0, 0);
        var longest = 60.0;
        var stages = new SortedDictionary<string, int>();
        for (var round = 0; round < rounds; round++)
        {
            var work = Path.Combine(where, "lcl kill " + Guid.NewGuid().ToString("N")[..8]);
            var (data, user) = (Path.Combine(work, "data"), Path.Combine(work, "user"));
            var (dolphin, native) = (Path.Combine(user, "Wii", List), Path.Combine(data, "Native", "NAND", List));
            var list = new byte[779_968];
            foreach (var (name, i) in new[] { "Ann", "Bea", "Cleo", "Dora" }.Select((name, i) => (name, i)))
                Mii(name, i + 1).CopyTo(list, 4 + 74 * i);
            Save(dolphin, list);
            using (var first = Launcher(data, user))
                first.GetRequiredService<INativeMiis>().Exchange();
            Change(native, ["Ann"], "Anna", 1);
            Change(native, [], "Mira", 7);
            Change(dolphin, ["Bea"], "Beatrice", 2);
            Change(dolphin, ["Cleo"], null, 3);
            Change(dolphin, [], "Ed", 5);

            var start = new ProcessStartInfo(Program)
            {
                UseShellExecute = false,
                RedirectStandardOutput = true,
                CreateNoWindow = true,
            };
            foreach (var argument in new[] { "exchange", data, user })
                start.ArgumentList.Add(argument);
            var given = native.Replace(".dat", ".given");
            var before = new[] { given, dolphin, dolphin.Replace(".dat", ".known"), native }.ToDictionary(
                file => file,
                File.GetLastWriteTimeUtc
            );
            using var other = Process.Start(start)!;
            other.StandardOutput.ReadLine();
            while (!other.HasExited && !File.Exists(given + ".tmp") && File.GetLastWriteTimeUtc(given) == before[given]) { } // it begins to write
            var clock = Stopwatch.StartNew();
            var end = random.NextDouble() * longest;
            while (clock.Elapsed.TotalMilliseconds < end && !other.HasExited)
                Thread.SpinWait(50);
            if (!other.HasExited)
                other.Kill();
            other.WaitForExit();
            var stage = string.Concat(
                before.Select(file =>
                    File.Exists(file.Key) && File.GetLastWriteTimeUtc(file.Key) == file.Value ? ""
                    : Path.GetExtension(file.Key) == ".dat"
                        ? file.Key == dolphin ? " Dolphin's list"
                            : " the native list"
                    : " " + Path.GetExtension(file.Key)
                )
            );
            if (Directory.GetFiles(work, "*.tmp", SearchOption.AllDirectories) is [var half, ..])
                stage += $" ({Path.GetFileName(half)} there)";
            stages[stage] = stages.GetValueOrDefault(stage) + 1;
            var isWhole = other.StandardOutput.ReadToEnd().Contains("done");
            if (!isWhole)
            {
                middle++;
                longest *= 1.02;
            }
            else
                longest = Math.Max(1, longest * 0.9 + 0.1 * end); // more of them in the middle

            // the player goes on in one of the two
            var next = random.Next(3);
            var state =
                $"D [{(File.Exists(dolphin) ? string.Join(' ', Names(dolphin)) : "-")}] N [{(File.Exists(native) ? string.Join(' ', Names(native)) : "-")}]";
            string[] expected = ["Anna", "Beatrice", "Dora", "Ed", "Mira"];
            if (next == 1 && File.Exists(native))
            {
                Change(native, ["Dora"], "Dorothy", 4);
                Change(native, ["Mira"], "Mia", 7);
                expected = ["Anna", "Beatrice", "Dorothy", "Ed", "Mia"];
            }
            else if (next == 2 && File.Exists(dolphin))
            {
                Change(dolphin, ["Beatrice"], "Bee", 2);
                Change(dolphin, ["Ed"], "Eddie", 5);
                expected = ["Anna", "Bee", "Dora", "Eddie", "Mira"];
            }
            using (var launcher = Launcher(data, user))
                launcher.GetRequiredService<INativeMiis>().Exchange();
            var (d, n) = (Names(dolphin), Names(native));
            var times = Directory
                .GetFiles(work, "RFL_DB*", SearchOption.AllDirectories)
                .ToDictionary(file => file, File.GetLastWriteTimeUtc);
            using (var launcher = Launcher(data, user))
                launcher.GetRequiredService<INativeMiis>().Exchange();
            var isQuiet = Directory
                .GetFiles(work, "RFL_DB*", SearchOption.AllDirectories)
                .All(file => times.TryGetValue(file, out var time) && time == File.GetLastWriteTimeUtc(file));
            if (!d.Order().SequenceEqual(expected) || !n.SequenceEqual(d) || !isQuiet)
            {
                bad++;
                Console.WriteLine(
                    $"WRONG round {round}, ended after {end:0.0} ms ({(isWhole ? "it was through" : "in the middle")}), then {next}: {state} -> D [{string.Join(' ', d)}] N [{string.Join(' ', n)}], quiet {isQuiet}"
                );
            }
            Directory.Delete(work, true);
        }
        foreach (var (stage, count) in stages)
            Console.WriteLine($"{count, 5} times written when it ended:{(stage.Length == 0 ? " nothing" : stage)}");
        Console.WriteLine($"{rounds} rounds, {middle} ended in the middle, {bad} wrong");
        return bad == 0 && middle > 0 ? 0 : 1;
    }
}
