namespace Pena_e_Arte.Domain.Services;

/// <summary>
/// Shortened contact details for places that only need to tell two people apart, such as the staff quick search
/// (PB4): enough to recognise the right client, not enough to copy from a screen someone else can see.
/// </summary>
public static class ContactMask
{
    private const string Dots = "\u2022\u2022\u2022";

    /// <summary>The last four digits of a phone number, or null when it has fewer than four digits.</summary>
    public static string? PhoneLast4(string? phone)
    {
        if (string.IsNullOrWhiteSpace(phone)) return null;
        string digits = new(phone.Where(char.IsAsciiDigit).ToArray());
        return digits.Length < 4 ? null : digits[^4..];
    }

    /// <summary>
    /// The first character, three dots and the domain: "a•••@example.com". Without an "@" (not an address at all)
    /// only the dots are returned, so nothing of an unexpected value is shown.
    /// </summary>
    public static string Email(string? email)
    {
        if (string.IsNullOrWhiteSpace(email)) return string.Empty;
        string trimmed = email.Trim();
        int at = trimmed.LastIndexOf('@');
        if (at <= 0 || at == trimmed.Length - 1) return Dots;
        return $"{trimmed[0]}{Dots}{trimmed[at..]}";
    }
}
