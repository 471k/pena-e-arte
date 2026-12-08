namespace Pena_e_Arte.UnitTests.Notifications;

/// <summary>
/// The GSM 03.38 default alphabet (3GPP TS 23.038, section 6.2.1), the only encoding in which one SMS
/// segment holds 160 characters. A text with a single character outside it is sent as UCS-2 instead:
/// 70 characters in one segment, 67 a segment after that.
/// <para>Written with escapes so the table can't be changed by an editor's encoding. The escape character
/// (0x1B) is not a character of its own: it opens the extension table, whose characters therefore take two
/// of the 160 places each.</para>
/// </summary>
internal static class Gsm7
{
    /// <summary>The most 7-bit places one unsplit SMS holds.</summary>
    public const int SingleSegmentSeptets = 160;

    // 0x00-0x0F: @ £ $ ¥ è é ù ì ò Ç LF Ø ø CR Å å
    private const string Row0 = "@\u00A3$\u00A5\u00E8\u00E9\u00F9\u00EC\u00F2\u00C7\n\u00D8\u00F8\r\u00C5\u00E5";
    // 0x10-0x1F without 0x1B (escape): Δ _ Φ Γ Λ Ω Π Ψ Σ Θ Ξ Æ æ ß É
    private const string Row1 = "\u0394_\u03A6\u0393\u039B\u03A9\u03A0\u03A8\u03A3\u0398\u039E\u00C6\u00E6\u00DF\u00C9";
    // 0x20-0x3F: space ! " # ¤ % & ' ( ) * + , - . / 0-9 : ; < = > ?  (0x24 is ¤; the dollar sign is 0x02)
    private const string Row2 = " !\"#\u00A4%&'()*+,-./0123456789:;<=>?";
    // 0x40-0x5F: ¡ A-Z Ä Ö Ñ Ü §
    private const string Row4 = "\u00A1ABCDEFGHIJKLMNOPQRSTUVWXYZ\u00C4\u00D6\u00D1\u00DC\u00A7";
    // 0x60-0x7F: ¿ a-z ä ö ñ ü à
    private const string Row6 = "\u00BFabcdefghijklmnopqrstuvwxyz\u00E4\u00F6\u00F1\u00FC\u00E0";

    // Extension table (escape + code): form feed ^ { } \ [ ~ ] | €
    private const string ExtensionCharacters = "\f^{}\\[~]|\u20AC";

    public static readonly IReadOnlySet<char> Basic = new HashSet<char>(Row0 + Row1 + Row2 + Row4 + Row6);
    public static readonly IReadOnlySet<char> Extension = new HashSet<char>(ExtensionCharacters);

    /// <summary>The characters of <paramref name="text"/> that force the whole message into UCS-2, in the
    /// order they appear, each once. Empty when the text is GSM-7.</summary>
    public static IReadOnlyList<char> CharactersOutside(string text) =>
        [.. text.Where(c => !Basic.Contains(c) && !Extension.Contains(c)).Distinct()];

    /// <summary>The 7-bit places the text takes: one per basic character, two per extension character.
    /// Only meaningful when <see cref="CharactersOutside"/> is empty.</summary>
    public static int Septets(string text) => text.Sum(c => Extension.Contains(c) ? 2 : 1);

    /// <summary>"U+2014" for an em dash: a failure message that can be read in any console.</summary>
    public static string Describe(IEnumerable<char> characters) =>
        string.Join(", ", characters.Select(c => $"U+{(int)c:X4}"));
}
