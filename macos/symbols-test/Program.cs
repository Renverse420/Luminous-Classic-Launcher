// How does this system draw the game's symbols? Off screen, no window opens:  dotnet run --project macos/symbols-test -- <folder>
// symbols.png: the window that renames a Mii, with all 130 of them. weights.png: a name of symbols in the four weights and three sizes the launcher uses.
// Then every symbol by itself: how many colors it has, and whether its picture is empty or the box of a missing character. Exit code 1: something is wrong.
using Avalonia;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Media;
using Avalonia.Media.Imaging;
using Avalonia.Platform;
using Avalonia.Threading;
using WheelWizard.CustomCharacters;
using WheelWizard.Views;
using WheelWizard.Views.Dialogs;
using WheelWizard.Views.Shell;

var output = Directory.CreateDirectory(args.Length > 0 ? args[0] : "symbols-test").FullName;
var bad = 0;
await HeadlessUnitTestSession.StartNew(typeof(Entry)).Dispatch(Draw, CancellationToken.None);
Console.WriteLine(bad == 0 ? "RESULT: all symbols drawn" : $"RESULT: {bad} symbols are wrong");
return bad == 0 ? 0 : 1;

void Draw()
{
    var symbols = new CustomCharactersService().GetCustomCharacters();
    var window = new Page { Width = 620, Height = 680, Background = new SolidColorBrush(Color.Parse("#10131c")) };
    window.Show();
    var rename = new TextInputWindow().SetMainText("Enter new name").SetNote("Changing name from: Mira").SetCustomCharacters(symbols, true).SetInitialText("\uf067Mira\uf069\uf03c\uf11d");
    rename.Show();
    Save(window, "symbols");
    rename.Close();
    Settle();

    var font = (FontFamily)Application.Current!.FindResource("DefaultFont")!;
    var lines = new StackPanel { Margin = new(20), Spacing = 10 };
    foreach (var size in new[] { 14, 20, 32 })
        foreach (var weight in new[] { FontWeight.Normal, FontWeight.Medium, FontWeight.SemiBold, FontWeight.Bold })
            lines.Children.Add(new TextBlock { Text = $"{size} {weight} \ue000\ue017\u2462\uf067\uf069\uf03c\uf06a\uf06c\uf078\uf000\uf100\uf110\uf11d", FontFamily = font, FontSize = size, FontWeight = weight, Foreground = Brushes.White });
    window.Body.Children.Add(lines);
    Save(window, "weights");
    window.Body.Children.Clear();

    // Each one large and alone, and beside it what a character looks like that no font has
    var one = new TextBlock { FontFamily = font, FontSize = 96, Foreground = Brushes.White, Margin = new(20) };
    window.Body.Children.Add(one);
    var missing = Pixels("\uf8f1");
    foreach (var symbol in symbols)
    {
        var pixels = Pixels(symbol.ToString());
        var ink = pixels.Count(pixel => pixel != pixels[0]);
        var colored = pixels.Count(pixel => Math.Max(Math.Max(pixel.R, pixel.G), pixel.B) - Math.Min(Math.Min(pixel.R, pixel.G), pixel.B) > 60);
        var isColored = "\uf03c\uf03d\uf058\uf061\uf062\uf063\uf065\uf066\uf067\uf068\uf069\uf06a\uf06c\uf06d\uf074\uf075\uf076\uf077\uf078\uf079\uf07a\uf07b\uf07c\uf100".Contains(symbol) || symbol is >= '\uf108' and <= '\uf12b';
        var wrong = ink < 150 ? "EMPTY" : pixels.SequenceEqual(missing) ? "THE BOX OF A MISSING CHARACTER" : isColored != colored > 100 ? $"{colored} colored pixels, expected {(isColored ? "many" : "none")}" : null;
        if (wrong is null || symbol is '\uf06b' or '\uf064' or >= '\uf12c')
            continue; // silver and white ones have hardly any color
        bad++;
        Console.WriteLine($"{(int)symbol:X4}: {wrong}");
    }

    List<Color> Pixels(string text)
    {
        one.Text = text;
        Settle();
        using var frame = window.CaptureRenderedFrame()!;
        using var copy = new WriteableBitmap(frame.PixelSize, frame.Dpi, PixelFormat.Bgra8888, AlphaFormat.Premul);
        using var data = copy.Lock();
        frame.CopyPixels(new PixelRect(frame.PixelSize), data.Address, data.RowBytes * data.Size.Height, data.RowBytes);
        var bytes = new byte[data.RowBytes * data.Size.Height];
        System.Runtime.InteropServices.Marshal.Copy(data.Address, bytes, 0, bytes.Length);
        var result = new List<Color>();
        for (var y = 10; y < 160; y++)
            for (var x = 10; x < 240; x++)
                result.Add(Color.FromRgb(bytes[y * data.RowBytes + x * 4 + 2], bytes[y * data.RowBytes + x * 4 + 1], bytes[y * data.RowBytes + x * 4]));
        return result;
    }
}

void Save(Window window, string name)
{
    Settle();
    Settle();
    using var frame = window.CaptureRenderedFrame()!;
    frame.Save(Path.Combine(output, name + ".png"));
    Console.WriteLine($"{Path.Combine(output, name + ".png")}: {frame.PixelSize}");
}

static void Settle()
{
    for (var i = 0; i < 3; i++)
    {
        Dispatcher.UIThread.RunJobs(DispatcherPriority.SystemIdle);
        Thread.Sleep(10);
    }
}

public static class Entry
{
    public static AppBuilder BuildAvaloniaApp() => AppBuilder.Configure<App>().UseSkia().WithLauncherFonts().UseHeadless(new AvaloniaHeadlessPlatformOptions { UseHeadlessDrawing = false });
}

public sealed class Page : BaseWindow
{
    public Grid Body { get; } = new();
    protected override Control InteractionContent => Body;

    public Page() => Content = Body;
}
