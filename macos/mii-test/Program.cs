// The Miis of Dolphin and of the native version (Features/Native/NativeMiis.cs) for real: the launcher's own services, files on this computer's disk, programs that run. Everything is
// made up here: a folder that stands for Dolphin's, three Miis, and stand-ins named like Dolphin and the games (copies of this program that only wait). No window, no Dolphin, no game,
// nothing outside a temporary folder and the folder this was built into. Ends with "ALL FINE" or with the number of wrong lines (exit code 1). Works on Windows, too.
using System.Buffers.Binary;
using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Text;
using Microsoft.Extensions.DependencyInjection;
using WheelWizard;
using WheelWizard.ApplicationData;
using WheelWizard.Native;
using WheelWizard.Settings;
using WheelWizard.Shared.IO;
using WheelWizard.WiiManagement.MiiManagement;
using WheelWizard.WiiManagement.MiiManagement.Domain.Mii;

if (args is ["wait"])
{
    Console.WriteLine("waiting");
    Thread.Sleep(Timeout.Infinite);
}

if (args is ["exchange", _, _])
    return Kill.Exchange(args[1], args[2]);
if (args is ["swap"])
    return Kill.Swap(Path.GetTempPath());
if (args is ["kill", ..])
    return Kill.Run(args.Length > 1 ? int.Parse(args[1]) : 100, args.Length > 2 ? args[2] : Path.GetTempPath());

const int CrcAt = 0x1F1DE;
var bad = 0;
void Check(string what, bool isRight, string details = "")
{
    Console.WriteLine($"{(isRight ? "ok   " : "WRONG")} {what}{(details.Length > 0 ? $" ({details})" : "")}");
    if (!isRight)
        bad++;
}

Console.WriteLine($"{RuntimeInformation.OSDescription}, {RuntimeInformation.ProcessArchitecture}, .NET {Environment.Version}");
var end = OperatingSystem.IsWindows() ? ".exe" : "";
var here = AppContext.BaseDirectory;
var names = new[] { "Dolphin", "dolphin-emu", "Dolphin Beta", "LuminousRedux", "CTGPClassic" };
var running = names.Where(name => Process.GetProcessesByName(name).Length > 0).ToArray();
if (running.Length > 0)
{
    Console.WriteLine($"Close these first, they would spoil the test: {string.Join(", ", running)}");
    return 2;
}
var work = Directory.CreateTempSubdirectory("lcl miis ").FullName; // with a space, as "Application Support" has one
try
{
    foreach (var name in names)
        File.Copy(Path.Combine(here, "MiiTest" + end), Path.Combine(here, name + end), true);
    var user = Path.Combine(work, "Dolphin's folder");
    var data = Path.Combine(work, "the launcher's");
    var list = Path.Combine("shared2", "menu", "FaceLib", "RFL_DB.dat");
    var dolphin = Path.Combine(user, "Wii", list);
    var native = Path.Combine(data, "Native", "NAND", list);
    var given = Path.ChangeExtension(native, ".given");
    Directory.CreateDirectory(Path.GetDirectoryName(dolphin)!);

    var services = new ServiceCollection();
    services.AddWheelWizardServices(new FixedLocation(data));
    using var provider = services.BuildServiceProvider();
    var settings = provider.GetRequiredService<ISettingsManager>();
    settings.LoadSettings();
    Check("the launcher takes the stand-in as Dolphin", settings.Set(settings.DOLPHIN_LOCATION, Path.Combine(here, "Dolphin Beta" + end)));
    Check("and the made-up folder", settings.Set(settings.USER_FOLDER_PATH, user));
    var miis = provider.GetRequiredService<IMiiDbService>();
    var both = provider.GetRequiredService<INativeMiis>();
    string Names() => string.Join(" ", miis.GetAllMiis().Select(mii => mii.Name));
    byte[] Read(string path) => File.Exists(path) ? File.ReadAllBytes(path) : [];
    bool Same(byte[] a, byte[] b) => a.Length > 0 && a.AsSpan().SequenceEqual(b);

    // Three Miis, made by the launcher
    Check("a list for Dolphin", provider.GetRequiredService<IMiiRepositoryService>().ForceCreateDatabase().IsSuccess);
    foreach (var name in new[] { "Ann", "Bea", "Mira" })
    {
        var mii = MiiFactory.CreateDefaultMale();
        mii.Name = new(name);
        var added = miis.AddToDatabase(mii, "02:11:22:33:44:55");
        Check($"{name} is in it", added.IsSuccess, added.IsSuccess ? "" : added.Error.Message);
    }
    var three = Read(dolphin);
    var two = With(three, d => Place(d, 2).Clear());
    foreach (var file in Directory.GetFiles(Path.GetDirectoryName(dolphin)!))
        File.Delete(file);
    File.WriteAllBytes(dolphin, two);

    Console.WriteLine("-- the native version starts");
    both.Exchange();
    Check("it gets Dolphin's Miis", Same(two, Read(native)));
    Check("Dolphin's list is as it was, without a copy", Same(two, Read(dolphin)) && !File.Exists(dolphin + ".bak"));
    Check("the file that the packs look for is there", File.Exists(given));

    Console.WriteLine("-- Ann becomes Anna and Mira is made in the native version, while something is open");
    var changed = With(three, d => Rename(Place(d, 0), "Anna"));
    File.WriteAllBytes(native, changed);
    foreach (var name in names)
    {
        using var program = Start(Path.Combine(here, name + end));
        var isDolphin = name.StartsWith("dolphin", StringComparison.OrdinalIgnoreCase);
        var seen = Process.GetProcessesByName(name).Length;
        var answer = both.BringBack();
        Check(
            $"{name}: nothing is written{(isDolphin ? ", and the launcher knows that it has to wait" : "")}",
            seen == 1 && answer == !isDolphin && Same(two, Read(dolphin)) && Same(changed, Read(native)),
            $"{seen} found, answer {answer}"
        );
        program.Kill();
        program.WaitForExit();
    }

    Console.WriteLine("-- closed");
    Check("the launcher's own list has them", Names() == "Anna Bea Mira", Names());
    Check("both lists are the same", Same(changed, Read(dolphin)) && Same(changed, Read(native)));
    Check("Dolphin's list from before is kept beside it", Same(two, Read(dolphin + ".bak")));

    Console.WriteLine("-- Dolphin's folder is on a drive that is away");
    var again = With(changed, d => Rename(Place(d, 1), "Beatrice"));
    File.WriteAllBytes(native, again);
    Directory.Move(user, user + " away");
    both.Exchange();
    Check("the native version keeps its Miis", Same(again, Read(native)) && !Directory.Exists(user));
    Directory.Move(user + " away", user);
    both.Exchange();
    Check("and they are in both when it is back", Same(again, Read(dolphin)) && Same(again, Read(native)));

    Console.WriteLine("-- Beatrice is erased in the launcher");
    var beatrice = miis.GetAllMiis().Single(mii => mii.Name.ToString() == "Beatrice");
    Check("erased", miis.Remove(beatrice.MiiId).IsSuccess && Names() == "Anna Mira", Names());
    both.Exchange();
    Check("gone in the native version, too", Same(Read(dolphin), Read(native)) && Names() == "Anna Mira", Names());

    Console.WriteLine("-- two different Miis with the same number");
    var twins = With(
        Read(dolphin),
        d =>
        {
            Place(d, 0).CopyTo(Place(d, 5));
            Rename(Place(d, 5), "Twin");
        }
    );
    File.WriteAllBytes(dolphin, twins);
    both.Exchange();
    both.Exchange();
    Check("both stay, in both lists", Same(twins, Read(dolphin)) && Same(twins, Read(native)), Names());
    var newTwin = With(twins, d => Rename(Place(d, 5), "Twinny"));
    File.WriteAllBytes(native, newTwin);
    both.Exchange();
    Check("one is changed: only that one is another", Same(newTwin, Read(dolphin)) && Same(newTwin, Read(native)), Names());

    Console.WriteLine("-- Dolphin's list is gone");
    File.Delete(dolphin);
    Check("reading the Miis brings it back", Names() == "Anna Mira Twinny" && Same(newTwin, Read(dolphin)), Names());

    Console.WriteLine("-- Dolphin's folder is deleted, and set up again in the same place while it is open");
    var lists = Path.GetDirectoryName(dolphin)!;
    var backup = Directory.GetFiles(lists).ToDictionary(file => file, File.ReadAllBytes);
    var withZoe = With(
        newTwin,
        d =>
        {
            Place(d, 0).CopyTo(Place(d, 7));
            Rename(Place(d, 7), "Zoe");
            Place(d, 7)[0x1B]++;
        }
    );
    File.WriteAllBytes(native, withZoe);
    both.Exchange();
    const string all = "Anna Zoe Mira Twinny"; // a new one takes the first free place of Dolphin's list
    Check("Zoe is in both", Names() == all && Same(Read(dolphin), Read(native)), Names());
    Directory.Delete(Path.Combine(user, "Wii"), true);
    using (var program = Start(Path.Combine(here, "Dolphin Beta" + end)))
    {
        Check("the setup makes an empty list", provider.GetRequiredService<IMiiRepositoryService>().ForceCreateDatabase().IsSuccess);
        program.Kill();
        program.WaitForExit();
    }
    Check("nobody was erased", Names() == all, Names());
    both.Exchange();
    Check("both lists are the same", Same(Read(dolphin), Read(native)) && Names() == all, Names());

    Console.WriteLine("-- a backup of that folder from before Zoe");
    Directory.Delete(lists, true);
    Directory.CreateDirectory(lists);
    foreach (var (file, bytes) in backup)
        File.WriteAllBytes(file, bytes);
    both.Exchange();
    Check("Zoe is still there, in both lists", Names() == all && Same(Read(dolphin), Read(native)), Names());
    miis.Remove(miis.GetAllMiis().Single(mii => mii.Name.ToString() == "Zoe").MiiId);
    both.Exchange();
    Check("and gone once she is erased", Names() == "Anna Mira Twinny" && Same(Read(dolphin), Read(native)), Names());

    Console.WriteLine("-- five Miis made at once, two more after a new start of the launcher");
    var numbers = new List<uint>();
    foreach (var name in new[] { "A", "B", "C", "D", "E", "F", "G" })
    {
        var mii = MiiFactory.CreateDefaultMale();
        mii.Name = new(name);
        var maker = name[0] < 'F' ? miis : new MiiDbService(provider.GetRequiredService<IMiiRepositoryService>(), TimeProvider.System);
        Check($"{name} is in it", maker.AddToDatabase(mii, "02:11:22:33:44:55").IsSuccess);
        numbers.Add(mii.MiiId);
    }
    Check("every number once", numbers.Distinct().Count() == 7);
    both.Exchange();

    Console.WriteLine("-- a list that can't be written");
    if (!OperatingSystem.IsWindows())
    {
        var before = Read(dolphin);
        var later = With(Read(native), d => Rename(Place(d, 0), "Annika"));
        File.WriteAllBytes(native, later);
        var folder = Path.GetDirectoryName(dolphin)!;
        File.SetUnixFileMode(folder, UnixFileMode.UserRead | UnixFileMode.UserExecute);
        both.Exchange();
        Check("nothing is lost", Same(before, Read(dolphin)) && Same(later, Read(native)));
        File.SetUnixFileMode(folder, UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute);
        both.Exchange();
        Check("and it is there at the next start", Same(later, Read(dolphin)) && Same(later, Read(native)));
    }
    else
        Console.WriteLine("       (only on a Mac or Linux)");
    foreach (var file in Directory.GetFiles(work, "*", SearchOption.AllDirectories).Where(file => file.EndsWith(".tmp")))
        Check("no half-written file stays: " + file, false);
}
finally
{
    foreach (var name in names)
        File.Delete(Path.Combine(here, name + end));
    try
    {
        Directory.Delete(work, true);
    }
    catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
    {
        Console.WriteLine($"       left behind: {work} ({ex.Message})");
    }
}
Console.WriteLine(bad == 0 ? "ALL FINE" : $"{bad} WRONG");
return bad == 0 ? 0 : 1;

static Span<byte> Place(byte[] list, int place) => list.AsSpan(4 + 74 * place, 74);

static void Rename(Span<byte> mii, string name)
{
    mii.Slice(2, 20).Clear();
    Encoding.BigEndianUnicode.GetBytes(name).CopyTo(mii[2..]);
}

static byte[] With(byte[] list, Action<byte[]> change)
{
    var copy = (byte[])list.Clone();
    change(copy);
    var crc = 0;
    for (var i = 0; i < CrcAt; i++)
    {
        crc ^= copy[i] << 8;
        for (var bit = 0; bit < 8; bit++)
            crc = (crc & 0x8000) != 0 ? (crc << 1 ^ 0x1021) & 0xFFFF : crc << 1;
    }
    BinaryPrimitives.WriteUInt16BigEndian(copy.AsSpan(CrcAt), (ushort)crc);
    return copy;
}

static Process Start(string program)
{
    var process = Process.Start(
        new ProcessStartInfo(program, "wait")
        {
            UseShellExecute = false,
            RedirectStandardOutput = true,
            CreateNoWindow = true,
        }
    )!;
    process.StandardOutput.ReadLine(); // it runs
    return process;
}

internal sealed class FixedLocation(string path) : IApplicationDataLocation
{
    public string DirectoryPath => path;
    public string DefaultDirectoryPath => path;
    public bool IsCustom => false;
    public string? PortableFolderPath => null;

    public bool TryUseExisting(string requestedPath, out string errorMessage, bool isPortable = false) => throw new NotSupportedException();

    public bool TryMove(
        string requestedPath,
        out string errorMessage,
        out DirectoryMoveContentsResult moveResult,
        IProgress<double>? progress = null
    ) => throw new NotSupportedException();

    public bool TryReset(out string errorMessage) => throw new NotSupportedException();

    public bool TryRevertMove(string previousPath, string newPath, out string errorMessage) => throw new NotSupportedException();

    public bool TryCleanupPartialMove(string destinationPath, out string errorMessage) => throw new NotSupportedException();

    public bool TryValidateTarget(
        string requestedPath,
        out string normalizedTarget,
        out string currentPath,
        out string errorMessage,
        out bool requiresMove
    ) => throw new NotSupportedException();
}
