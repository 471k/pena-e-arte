using System.Text.RegularExpressions;
using FluentAssertions;
using Pena_e_Arte.Application.BookingDrafts.Commands;
using Pena_e_Arte.Infrastructure.Services.MailKit;

namespace Pena_e_Arte.UnitTests.Architecture;

/// <summary>
/// An email and an error message name the booking form's question about health details. The person looks for that
/// question on the form, so all three have to say the same words. The label is read from the form itself.
/// </summary>
public class BookingFormWordsTests
{
    [Fact]
    public void TheServerNamesTheSafetyQuestion_AsTheFormDoes()
    {
        string form = File.ReadAllText(Path.Combine(
            FindRepoRoot(), "frontend", "src", "features", "appointments", "components", "TattooIntakeFields.tsx"));
        Match label = Regex.Match(form, "<FieldLabel htmlFor=\"safetyNotes\">(?<words>[^<]+?) \\(optional\\)</FieldLabel>");
        label.Success.Should().BeTrue("the form's safety question has moved, and this test has to follow it");
        string words = label.Groups["words"].Value;

        string email = new EmailRenderer().RenderGuestBookingEmailCollision("Sample Studio", "https://example.com/book/resume");

        email.Should().Contain($"\"{words}\"");
        SaveMyBookingDraftHandler.ExcludedFieldMessage.Should().Contain($"\"{words}\"");
    }

    private static string FindRepoRoot()
    {
        DirectoryInfo? dir = new(AppContext.BaseDirectory);
        while (dir is not null && !Directory.Exists(Path.Combine(dir.FullName, "Pena_e_Arte.Application")))
            dir = dir.Parent;
        return dir?.FullName ?? throw new InvalidOperationException("Repo root not found.");
    }
}
