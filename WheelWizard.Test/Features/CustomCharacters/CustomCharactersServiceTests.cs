using WheelWizard.CustomCharacters;

namespace WheelWizard.Test.Features.CustomCharacters;

public class CustomCharactersServiceTests
{
    private readonly CustomCharactersService _service = new();

    // Which special characters the fonts of all four discs have: 132, of which two are blank (F060 and F102)
    private static readonly (int First, int Last)[] InTheGame =
    [
        (0x2460, 0x246e),
        (0xe000, 0xe01c),
        (0xe028, 0xe028),
        (0xe068, 0xe06b),
        (0xf000, 0xf000),
        (0xf030, 0xf031),
        (0xf034, 0xf035),
        (0xf038, 0xf039),
        (0xf03c, 0xf03d),
        (0xf041, 0xf041),
        (0xf043, 0xf044),
        (0xf047, 0xf047),
        (0xf050, 0xf050),
        (0xf058, 0xf058),
        (0xf05e, 0xf05f),
        (0xf061, 0xf06d),
        (0xf074, 0xf07c),
        (0xf100, 0xf100),
        (0xf103, 0xf103),
        (0xf108, 0xf12f),
    ];

    [Fact]
    public void GetCustomCharacters_HasEverySymbolOfTheGameOnce_AndNoneItDoesNotHave()
    {
        var expected = InTheGame
            .SelectMany(range => Enumerable.Range(range.First, range.Last - range.First + 1))
            .Select(code => (char)code);

        var characters = _service.GetCustomCharacters();

        Assert.Equal(130, characters.Count);
        Assert.Equal(expected.Order(), characters.Order());
    }

    [Fact]
    public void NormalizeToAscii_LeavesNoneOfTheSymbols()
    {
        // The last two are what the list had instead of "re" and "???" before: names made then have them
        foreach (var character in _service.GetCustomCharacters().Append('\ue067').Append('\uf107'))
        {
            var text = _service.NormalizeToAscii($"a{character}b");

            Assert.True(text.Length > 2, $"{(int)character:X4} became nothing");
            Assert.DoesNotContain(text, one => one is >= '\ue000' and <= '\uf8ff' or >= '\u2460' and <= '\u246e');
        }
    }

    [Theory]
    [InlineData("\ue069", "re")]
    [InlineData("\uf000", "[?]")]
    [InlineData("\uf100", "[⁇]")]
    [InlineData("\uf03c", "(A)")]
    [InlineData("\uf030", "(2)")]
    [InlineData("\uf12f", "●●●○")]
    public void NormalizeToAscii_WritesASymbolWithPlainOnes(string symbol, string expected) =>
        Assert.Equal(expected, _service.NormalizeToAscii(symbol));
}
