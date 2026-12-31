using FluentAssertions;
using Pena_e_Arte.Infrastructure.Services.MailKit;

namespace Pena_e_Arte.UnitTests.Appointments;

/// <summary>
/// The booking note ("Notes: Anything else for the studio?") goes to the people who need it: the studio's and the
/// artist's emails. The client's own confirmation doesn't repeat it (5 Dec 2026, option B): a client may type health
/// details there instead of in "Anything your artist should know?", and an echo back to their inbox spreads them further.
/// The confirmation renderer takes no note at all, so it can't come back by accident; these tests pin the templates.
/// </summary>
public class BookingNoteInEmailsTests
{
    private const string Note = "BOOKING-NOTE-9c2e allergic to latex";
    private static readonly DateTime When = new(2026, 12, 20, 14, 0, 0);

    [Fact]
    public void ClientConfirmation_HasNoNotesLine()
    {
        string html = new EmailRenderer().RenderAppointmentConfirmation("Ana", When, 120, showBranding: false);

        html.Should().NotContain("Notes:").And.NotContain("{{notes}}").And.NotContain("show_notes");
    }

    [Fact]
    public void StudioNewBookingEmail_StillCarriesTheNote()
    {
        string html = new EmailRenderer().RenderAppointmentCreatedStudio("Ana Silva", When, 120, Note);

        html.Should().Contain("BOOKING-NOTE-9c2e");
    }

    [Fact]
    public void ArtistAssignedEmail_StillCarriesTheNote()
    {
        string html = new EmailRenderer().RenderAppointmentAssignedToArtist("João", "Ana Silva", When, 120, Note);

        html.Should().Contain("BOOKING-NOTE-9c2e");
    }
}
