namespace Pena_e_Arte.Domain.Services;

/// <summary>Whether two texts are one email address.</summary>
public static class EmailAddress
{
    /// <summary>
    /// The same letters, whatever their case. MySQL's <c>=</c> on an email column says yes to more than that: its
    /// collation also ignores accents, so "ana@exàmple.com" finds the row of "ana@example.com", which is somebody else's
    /// address. Use the column to find a row, and this before treating it as that person's.
    /// </summary>
    public static bool Same(string? first, string? second) =>
        first is not null && string.Equals(first, second, StringComparison.OrdinalIgnoreCase);
}
