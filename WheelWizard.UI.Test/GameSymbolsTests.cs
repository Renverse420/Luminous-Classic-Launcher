using System.Buffers.Binary;
using System.Text;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Headless.XUnit;
using Avalonia.Interactivity;
using Avalonia.Platform;
using Avalonia.Threading;
using SkiaSharp;
using WheelWizard.CustomCharacters;
using WheelWizard.Views.Components;
using WheelWizard.Views.Dialogs;
using WheelWizard.Views.Shell;

namespace WheelWizard.UI.Test;

public class GameSymbolsTests
{
    private static readonly Uri Fonts = new("avares://WheelWizard/Resources/Fonts/");

    /// <summary>The digits and signs of the game's timer: 0 to 9 : , / - +</summary>
    private const string Timer = "\u2460\u2461\u2462\u2463\u2464\u2465\u2466\u2467\u2468\u2469\u246a\u246b\u246c\u246d\u246e";

    /// <summary>
    /// The launcher's text font comes first, so a number that it has itself never reaches the symbols' font. That is how the game's R button
    /// was a "G" with a hat from 1.1.0 to 1.13.0. Only the timer's characters have to be in the text fonts: right after a Japanese, Chinese
    /// or Korean letter, the system's font for that letter is asked before the symbols' font, and it has circled digits at their numbers.
    /// </summary>
    [AvaloniaFact]
    public void EverySymbol_IsInTheSymbolsFont_AndOnlyTheTimersAreInTheTextFonts()
    {
        var symbols = Font.Read(new(Fonts, "Symbols/CTMKF-Regular.ttf"));
        var texts = AssetLoader.GetAssets(new(Fonts, "Inter"), null).Where(asset => asset.AbsolutePath.EndsWith(".ttf")).ToList();
        Assert.Equal(4, texts.Count);

        foreach (var symbol in new CustomCharactersService().GetCustomCharacters())
            Assert.True(symbols.Characters.Contains(symbol), $"{(int)symbol:X4} is not in the symbols' font");
        Assert.Equal(symbols.Characters.Order(), Font.Read(new(Fonts, "Symbols/CTMKF-Bold.ttf")).Characters.Order());

        foreach (var text in texts.Select(Font.Read))
        {
            Assert.Equal(Timer, string.Concat(text.Characters.Intersect(symbols.Characters).Order()));
            Assert.All("Aa09 .,;:!?-_()äéñßžЖ", letter => Assert.Contains(letter, text.Characters));
        }
    }

    /// <summary>The timer's characters are in both fonts. Which one a digit comes from must not show, and no line may get wider.</summary>
    [AvaloniaTheory]
    [InlineData("Inter-Regular.ttf")]
    [InlineData("Inter-Medium.ttf")]
    [InlineData("Inter-SemiBold.ttf")]
    [InlineData("Inter-Bold.ttf")]
    public void TimerCharacters_LookTheSameInTheTextFonts(string file)
    {
        var symbols = DrawTimer("Symbols/CTMKF-Regular.ttf");
        var texts = DrawTimer("Inter/" + file);

        foreach (var (index, text) in texts.Index())
        {
            var differences = symbols.Select(symbol => symbol.Shape.Zip(text.Shape).Count(pixel => pixel.First != pixel.Second)).ToList();
            var size = symbols[index].Shape.Count(pixel => pixel);

            Assert.Equal(index, differences.IndexOf(differences.Min())); // the most alike of all 15 is the one with the same number
            Assert.True(differences[index] < size * 0.2, $"number {index}: {differences[index]} pixels differ, of {size}");
            Assert.InRange(text.Width, symbols[index].Width - 0.1, symbols[index].Width);
        }
    }

    private static List<(double Width, bool[] Shape)> DrawTimer(string file)
    {
        using var stream = AssetLoader.Open(new(Fonts, file));
        using var typeface = SKTypeface.FromStream(stream);
        using var font = new SKFont(typeface, 100) { Hinting = SKFontHinting.None, LinearMetrics = true };
        using var paint = new SKPaint { Color = SKColors.White };
        return Timer
            .Select(character =>
            {
                using var bitmap = new SKBitmap(100, 140);
                using var canvas = new SKCanvas(bitmap);
                canvas.Clear(SKColors.Black);
                canvas.DrawText(character.ToString(), 10, 100, font, paint);
                canvas.Flush();
                return ((double)font.MeasureText(character.ToString()), bitmap.Pixels.Select(pixel => pixel.Green > 127).ToArray());
            })
            .ToList();
    }

    /// <summary>The colors are a table in the font (COLR), and each system draws fonts in its own way: does this one know the table?</summary>
    [AvaloniaTheory]
    [InlineData('\uf03c', 0x18, 0xd6, 0x5c)] // the green A button
    [InlineData('\uf069', 0x2f, 0x7b, 0xf6)] // the blue balloon behind the red one
    [InlineData('\uf06c', 0xcc, 0x74, 0x29)] // the bronze trophy
    [InlineData('\uf11d', 0xe5, 0x25, 0x9c)] // player 2's light at a GameCube port, pink
    [InlineData('\ue000', 0xff, 0xff, 0xff)] // one without colors: the text's own, white here
    public void Symbols_AreDrawnInTheGamesColors(char symbol, byte red, byte green, byte blue)
    {
        using var stream = AssetLoader.Open(new(Fonts, "Symbols/CTMKF-Regular.ttf"));
        using var typeface = SKTypeface.FromStream(stream);
        using var font = new SKFont(typeface, 100);
        using var paint = new SKPaint { Color = SKColors.White };
        using var bitmap = new SKBitmap(256, 160);
        using var canvas = new SKCanvas(bitmap);
        canvas.Clear(SKColors.Black);
        canvas.DrawText(symbol.ToString(), 10, 100, font, paint);
        canvas.Flush();

        var near = bitmap.Pixels.Count(pixel =>
            Math.Abs(pixel.Red - red) < 12 && Math.Abs(pixel.Green - green) < 12 && Math.Abs(pixel.Blue - blue) < 12
        );
        Assert.True(near > 200, $"only {near} pixels in the symbol's color");
    }

    /// <summary>
    /// Old launchers wrote "re" and "???" with numbers that no disc has. The game shows a "?" in a box and "???" for those, and so does the
    /// launcher: whoever has such a "re" in a name sees that something is wrong with it.
    /// </summary>
    [AvaloniaTheory]
    [InlineData("CTMKF-Regular.ttf")]
    [InlineData("CTMKF-Bold.ttf")]
    public void NumbersNoDiscHas_LookLikeInTheGame(string file)
    {
        using var stream = AssetLoader.Open(new(Fonts, "Symbols/" + file));
        using var typeface = SKTypeface.FromStream(stream);

        Assert.Equal(typeface.GetGlyph(0xe06b), typeface.GetGlyph(0xe067));
        Assert.Equal(typeface.GetGlyph(0xf100), typeface.GetGlyph(0xf107));
        var symbols = new CustomCharactersService().GetCustomCharacters();
        Assert.Equal(symbols.Count, symbols.Select(symbol => typeface.GetGlyph(symbol)).Distinct().Count());
    }

    [AvaloniaFact]
    public void RenameWindow_ShowsEverySymbol_AndWritesTheOnePressed()
    {
        using var owner = new SymbolsWindow();
        owner.Show();
        var characters = new CustomCharactersService().GetCustomCharacters();
        var modal = new TextInputWindow().SetCustomCharacters(characters, initiallyOpen: true).SetInitialText("Mii");
        modal.Show();
        owner.UpdateLayout();
        Dispatcher.UIThread.RunJobs();

        var buttons = modal.FindControl<UniformGrid>("CustomChars")!.Children.OfType<ActionButton>().ToList();
        Assert.Equal(characters.Select(character => character.ToString()), buttons.Select(button => button.Text));
        foreach (var symbol in new[] { '\ue069', '\uf100', '\uf12f' })
            buttons[characters.IndexOf(symbol)].RaiseEvent(new RoutedEventArgs(Button.ClickEvent));

        Assert.Equal("Mii\ue069\uf100\uf12f", modal.FindControl<InputField>("InputField")!.Text);
    }

    private sealed class SymbolsWindow : BaseWindow, IDisposable
    {
        private readonly Grid _body = new();
        protected override Control InteractionContent => _body;

        public SymbolsWindow()
        {
            Width = 1120;
            Height = 700;
            Content = _body;
        }

        public void Dispose() => Close();
    }

    /// <summary>What a font file says about itself: its tables, and the characters it has.</summary>
    private sealed record Font(HashSet<string> Tables, HashSet<char> Characters)
    {
        public static Font Read(Uri asset)
        {
            using var stream = AssetLoader.Open(asset);
            using var memory = new MemoryStream();
            stream.CopyTo(memory);
            var data = memory.ToArray();
            int U16(int at) => BinaryPrimitives.ReadUInt16BigEndian(data.AsSpan(at));
            int U32(int at) => (int)BinaryPrimitives.ReadUInt32BigEndian(data.AsSpan(at));

            var tables = Enumerable
                .Range(0, U16(4))
                .Select(i => 12 + 16 * i)
                .ToDictionary(at => Encoding.ASCII.GetString(data, at, 4), at => U32(at + 8));
            var characters = new HashSet<char>();
            var map = tables["cmap"];
            foreach (var part in Enumerable.Range(0, U16(map + 2)).Select(i => map + U32(map + 8 + 8 * i)).Where(part => U16(part) == 4))
            {
                var length = U16(part + 6); // twice the number of ranges
                for (var i = 0; i < length; i += 2)
                {
                    var (last, first) = (U16(part + 14 + i), U16(part + 16 + length + i));
                    var (delta, offset) = (U16(part + 16 + 2 * length + i), part + 16 + 3 * length + i);
                    for (var code = first; code <= last && code != 0xffff; code++)
                    {
                        var glyph =
                            U16(offset) == 0 ? code + delta
                            : U16(offset + U16(offset) + 2 * (code - first)) is var one and not 0 ? one + delta
                            : 0;
                        if ((glyph & 0xffff) != 0)
                            characters.Add((char)code);
                    }
                }
            }
            return new(tables.Keys.ToHashSet(), characters);
        }
    }
}
