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

    // STAFF-BOOKING: a client who books for themselves gets the email they always got, to the last character.
    [Fact]
    public void ClientConfirmation_WithoutADepositSentence_IsTheEmailItWas()
    {
        string before = $"""
            <!DOCTYPE html>
            <html>
            <body style="font-family:sans-serif;color:#222;max-width:600px;margin:auto">
              <h2 style="color:#1a1a1a">Your appointment is confirmed!</h2>
              <p>Hi Ana,</p>
              <p>Your tattoo appointment has been confirmed:</p>
              <p style="font-size:1.1em;font-weight:bold">Sunday, 20 December 2026 at 14:00</p>
              <p>Duration: 120 minutes</p>
              <p>We look forward to seeing you!</p>
              <hr/>
              <p style="font-size:0.85em;color:#666">TattooOS &mdash; Your Tattoo Studio</p>
              {string.Empty}
            </body>
            </html>

            """;

        string html = new EmailRenderer().RenderAppointmentConfirmation("Ana", When, 120, showBranding: false);

        html.ReplaceLineEndings("\n").Should().Be(before.ReplaceLineEndings("\n"));
    }

    [Fact]
    public void ClientConfirmation_WithADepositSentence_HasItUnderTheTime_Encoded()
    {
        string html = new EmailRenderer().RenderAppointmentConfirmation("Ana", When, 120, showBranding: false, "A deposit of 50.00 EUR <b>is</b> due.");

        html.ReplaceLineEndings("\n").Should().Contain(
            "  <p>Duration: 120 minutes</p>\n  <p>A deposit of 50.00 EUR &lt;b&gt;is&lt;/b&gt; due.</p>\n  <p>We look forward");
    }

    [Fact]
    public void StaffBookingEmailToTheArtist_SaysWhoAndWhen_CarriesTheNote_AndAsksForNothing()
    {
        string html = new EmailRenderer().RenderStaffBookingForArtist("João", "Ana <Silva>", When, 120, Note);

        html.Should().Contain("BOOKING-NOTE-9c2e").And.Contain("Ana &lt;Silva&gt;").And.Contain("Sunday, 20 December 2026 at 14:00")
            .And.Contain("The appointment is confirmed.")
            .And.NotContain("request").And.NotContain("decline").And.NotContain("{{");
        new EmailRenderer().RenderStaffBookingForArtist("João", "Ana", When, 120, null).Should().NotContain("Notes:");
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
