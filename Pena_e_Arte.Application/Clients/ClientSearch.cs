using Pena_e_Arte.Domain.Entities;

namespace Pena_e_Arte.Application.Clients;

/// <summary>
/// What "a client matches this text" means, in one place: the client list (GET /clients?search=) and the staff
/// quick search (GET /search?q=) both use it. The quick search's "See all N clients" row opens the client list
/// with the same text, so the two must find the same people, or N would be wrong on arrival.
///
/// A client matches by full name ("first last"), by email, or by phone number once the text holds at least
/// <see cref="MinPhoneDigits"/> digits. Case does not matter; spaces and dashes in a phone number do not matter.
/// </summary>
public static class ClientSearch
{
    /// <summary>A phone number is matched only from this many digits on: one or two digits match almost any.</summary>
    public const int MinPhoneDigits = 3;

    public static IQueryable<Client> WhereMatches(this IQueryable<Client> clients, string text)
    {
        string search = text.Trim().ToLower();
        string digits = new(search.Where(char.IsAsciiDigit).ToArray());
        bool byPhone = digits.Length >= MinPhoneDigits;

        return clients.Where(c =>
            (c.FirstName + " " + c.LastName).ToLower().Contains(search) ||
            c.Email.ToLower().Contains(search) ||
            (byPhone && c.Phone != null && c.Phone.Replace(" ", "").Replace("-", "").Contains(digits)));
    }
}
