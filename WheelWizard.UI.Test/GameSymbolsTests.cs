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

    /// <summary>
    /// The launcher's text font comes first, so a number that it has itself never reaches the symbols' font. That is how the game's R button
    /// was a "G" with a hat from 1.1.0 to 1.13.0.
    /// </summary>
    [AvaloniaFact]
    public void EverySymbol_IsInTheSymbolsFont_AndInNoneOfTheTextFonts()
    {
        var symbols = Font.Read(new(Fonts, "Symbols/CTMKF-Regular.ttf"));
        var texts = AssetLoader.GetAssets(new(Fonts, "Inter"), null).Where(asset => asset.AbsolutePath.EndsWith(".ttf")).ToList();
        Assert.Equal(4, texts.Count);

        foreach (var symbol in new CustomCharactersService().GetCustomCharacters())
            Assert.True(symbols.Characters.Contains(symbol), $"{(int)symbol:X4} is not in the symbols' font");
        Assert.Equal(symbols.Characters.Order(), Font.Read(new(Fonts, "Symbols/CTMKF-Bold.ttf")).Characters.Order());

        foreach (var text in texts.Select(Font.Read))
        {
            Assert.Empty(text.Characters.Intersect(symbols.Characters));
            Assert.All("Aa09 .,;:!?-_()äéñßžЖ", letter => Assert.Contains(letter, text.Characters));
        }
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
