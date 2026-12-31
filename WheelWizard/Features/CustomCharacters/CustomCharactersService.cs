namespace WheelWizard.CustomCharacters;

public interface ICustomCharactersService
{
    /// <summary>
    /// Gets the custom characters.
    /// </summary>
    List<char> GetCustomCharacters();

    /// <summary>
    /// To clear the given string from all the custom characters, and map them to their ascii closest representation.
    /// </summary>
    string NormalizeToAscii(string str);
}

public class CustomCharactersService : ICustomCharactersService
{
    /// <summary>
    /// The 130 symbols that the fonts of all four discs have, ten in a row, in about the order of the packs' own keyboard. Two more numbers
    /// (F060 and F102) are blank there. "re" and "???" stood at E067 and F107 before: no disc has those, and the game shows a "?" in a box
    /// and "???" for them.
    /// </summary>
    private static readonly string[] Rows =
    [
        "\u2460\u2461\u2462\u2463\u2464\u2465\u2466\u2467\u2468\u2469", // the timer's digits
        "\u246a\u246b\u246c\u246d\u246e\ue010\ue011\ue06b\uf000\uf100", // its signs : , / - +, then !, three kinds of ? and ???
        "\ue000\ue001\ue002\ue003\ue004\ue005\ue006\ue014\ue028\ue012", // A B X Y L R +, a plus in a box, a cross, a letter
        "\ue008\ue00b\ue00a\ue009\ue00c\ue00d\ue00e\ue00f\ue007\ue013", // faces, the weather, a clock, a phone
        "\ue017\ue016\ue015\ue018\ue01a\ue01b\ue01c\ue019\ue068\ue069", // the suits of cards, arrows, er, re
        "\uf030\uf031\uf034\uf035\uf038\uf039\uf03c\uf03d\uf041\uf043", // the controllers' buttons, large and small
        "\uf044\uf047\uf050\uf058\uf05e\uf05f\uf061\uf062\uf063\uf06d", // more of them, one to three stars, a crown
        "\uf064\uf065\uf066\uf067\uf074\uf075\uf076\uf077\uf068\uf069", // silver and golden wheels, a coin, balloons
        "\uf06a\uf06b\uf06c\uf078\uf079\uf07a\uf07b\uf07c\ue06a\uf103", // trophies, the ranks A to E, e, no light
        "\uf108\uf10c\uf110\uf114\uf118\uf11c\uf120\uf124\uf128\uf12c", // player 1: on a Wii Remote and at a GameCube port; orange, blue, pink, green, white
        "\uf109\uf10d\uf111\uf115\uf119\uf11d\uf121\uf125\uf129\uf12d", // player 2
        "\uf10a\uf10e\uf112\uf116\uf11a\uf11e\uf122\uf126\uf12a\uf12e", // player 3
        "\uf10b\uf10f\uf113\uf117\uf11b\uf11f\uf123\uf127\uf12b\uf12f", // player 4
    ];

    public List<char> GetCustomCharacters() => Rows.SelectMany(row => row).ToList();

    public string NormalizeToAscii(string str)
    {
        var charRanges = new List<(char, char, string[])>
        {
            ((char)0x2460, (char)0x246e, SArr("0123456789:,/-+")),
            (
                (char)0xe000,
                (char)0xe01c,
                [
                    "(A)",
                    "(B)",
                    "(X)",
                    "(Y)",
                    "[L]",
                    "[R]",
                    "⁜",
                    "◷",
                    ":)",
                    ">:(",
                    "<:o",
                    ":|",
                    "⁕",
                    "@",
                    "◜|◝",
                    "{}",
                    "[!]",
                    "[?]",
                    "[v]",
                    "[x]",
                    "[+]",
                    "\u2660",
                    "\u2666",
                    "\u2665",
                    "\u2663",
                    "▶",
                    "◀",
                    "▲",
                    "▼",
                ]
            ),
            ((char)0xf061, (char)0xf06d, SArr("⁎⁑⁂⨁⨁⨁⨁⨀⩉ŲŲŲ₩")),
            ((char)0xf074, (char)0xf07c, SArr("⨁⨁⨁⨁ABCDE")),
            (
                (char)0xf107,
                (char)0xf12f,
                [
                    "[⁇]",
                    "▢▣▣▣",
                    "▣▢▣▣",
                    "▣▣▢▣",
                    "▣▣▣▢",
                    "○●●●",
                    "●○●●",
                    "●●○●",
                    "●●●○",
                    "▢▣▣▣",
                    "▣▢▣▣",
                    "▣▣▢▣",
                    "▣▣▣▢",
                    "○●●●",
                    "●○●●",
                    "●●○●",
                    "●●●○",
                    "▢▣▣▣",
                    "▣▢▣▣",
                    "▣▣▢▣",
                    "▣▣▣▢",
                    "○●●●",
                    "●○●●",
                    "●●○●",
                    "●●●○",
                    "▢▣▣▣",
                    "▣▢▣▣",
                    "▣▣▢▣",
                    "▣▣▣▢",
                    "○●●●",
                    "●○●●",
                    "●●○●",
                    "●●●○",
                    "▢▣▣▣",
                    "▣▢▣▣",
                    "▣▣▢▣",
                    "▣▣▣▢",
                    "○●●●",
                    "●○●●",
                    "●●○●",
                    "●●●○",
                    "▢▣▣▣",
                    "▣▢▣▣",
                    "▣▣▢▣",
                    "▣▣▣▢",
                    "○●●●",
                    "●○●●",
                    "●●○●",
                    "●●●○",
                ]
            ),
        };

        foreach (var (start, end, replacements) in charRanges)
        {
            for (var i = start; i <= end; i++)
            {
                var replacementIndex = i - start;
                if (replacements.Length < replacementIndex)
                    continue; // If its here we did not account for 1 of the replacements
                str = str.Replace($"{i}", replacements[replacementIndex]);
            }
        }

        (char, string)[] individualReplacements =
        [
            ((char)0xe028, "✕"),
            ((char)0xe068, "er"),
            ((char)0xe067, "re"),
            ((char)0xe06a, "e"),
            ((char)0xe06b, "[?]"),
            ((char)0xf030, "(2)"),
            ((char)0xf031, "(2)"),
            ((char)0xf034, "(A)"),
            ((char)0xf035, "(A)"),
            ((char)0xf038, "(a)"),
            ((char)0xf039, "(a)"),
            ((char)0xf041, "[B]"),
            ((char)0xf043, "(1)"),
            ((char)0xf044, "(+)"),
            ((char)0xf047, "(+)"),
            ((char)0xf050, "(b)"),
            ((char)0xf058, "(B)"),
            ((char)0xf05e, "(S)"),
            ((char)0xf05f, "(s)"),
            ((char)0xf103, "▣▣▣▣"),
            ((char)0xe069, "re"),
            ((char)0xf000, "[?]"),
            ((char)0xf100, "[⁇]"),
            ((char)0xf03c, "(A)"),
            ((char)0xf03d, "(A)"),
            // Blank in the game
            ((char)0xf102, " "),
            ((char)0xf060, " "),
        ];

        foreach (var (c, replacement) in individualReplacements)
        {
            str = str.Replace($"{c}", replacement);
        }

        return str;
    }

    private static string[] SArr(string input) => input.ToCharArray().Select(c => $"{c}").ToArray();
}
