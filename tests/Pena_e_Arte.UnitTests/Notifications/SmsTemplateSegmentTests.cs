using System.Globalization;
using System.Reflection;
using FluentAssertions;
using Pena_e_Arte.Application.Notifications;
using Pena_e_Arte.Domain.Enums;
using Pena_e_Arte.Domain.Money;

namespace Pena_e_Arte.UnitTests.Notifications;

/// <summary>
/// SMS2 (8 Dec 2026): every text message the app writes itself must fit one SMS segment, because the SMS
/// provider bills each segment. One segment means GSM-7 characters only and at most 160 of them. Until this
/// change the 48 h / 24 h reminder carried an em dash and the aftercare text an en dash: one such character
/// makes the whole message Unicode (70 characters a segment), so the reminder went out as two segments and
/// the aftercare text as three.
/// <para>Each case renders the real template (<see cref="SmsTemplates"/>) with a 17-character studio name,
/// a 5-letter client name, the longest date the formats can produce and the amount shapes
/// <see cref="MoneyText"/> writes. A failure names the template.</para>
/// <para><b>Not covered, on purpose:</b> the owner's or artist's own text in a manual reminder. It is
/// theirs, in any language and of any length; only the app's own wrapping of it (the default text used when
/// they write none, and the opt-out notice) is a template and is covered here.</para>
/// </summary>
public class SmsTemplateSegmentTests
{
    private const string StudioName = "Ink & Iron Studio";
    private const string ClientFirstName = "Maria";

    // Wednesday and September are the longest English day and month names, so this is the longest text
    // each date format can produce: "Wednesday, 30 September 2026 at 14:30".
    private static readonly DateTime LocalDate = new(2026, 9, 30, 14, 30, 0, DateTimeKind.Unspecified);

    // The three shapes MoneyText writes: a euro studio, an Albanian euro studio (the lek in brackets,
    // spec D7) and a lek studio.
    private static readonly (string Label, string Amount)[] Amounts =
    [
        ("EUR", MoneyText.FormatWithReference(100m, "EUR", null, null, approximate: false)),
        ("EUR with the lek reference", MoneyText.FormatWithReference(100m, "EUR", 9074m, "ALL", approximate: false)),
        ("ALL", MoneyText.FormatWithReference(10000m, "ALL", null, null, approximate: false)),
    ];

    /// <summary>Production files that call <c>.SendSmsAsync(</c>, each with the template it must build its
    /// text through. A new sender fails <see cref="ProductionSmsSenders_AreAllKnownToThisGuard"/> until it
    /// is added here and its template has a case in <see cref="Templates"/>.</summary>
    private static readonly Dictionary<string, string> SendersAndTheirTemplates = new(StringComparer.Ordinal)
    {
        ["Pena_e_Arte.Infrastructure/Jobs/AppointmentReminderJob.cs"] = nameof(SmsTemplates.AppointmentReminder),
        ["Pena_e_Arte.Application/Appointments/Commands/SendAftercareNotificationCommand.cs"] = nameof(SmsTemplates.Aftercare),
        ["Pena_e_Arte.Application/Appointments/Commands/SendAppointmentCancellationCommand.cs"] = nameof(SmsTemplates.AppointmentCancelled),
        ["Pena_e_Arte.Application/Appointments/Commands/SendAppointmentConfirmationCommand.cs"] = nameof(SmsTemplates.AppointmentConfirmed),
        ["Pena_e_Arte.Application/Appointments/Commands/SendAppointmentCreatedNotificationCommand.cs"] = nameof(SmsTemplates.AppointmentCreated),
        ["Pena_e_Arte.Application/Payments/Commands/SendDepositCapturedNotificationCommand.cs"] = nameof(SmsTemplates.DepositCaptured),
        ["Pena_e_Arte.Application/Payments/Commands/SendPaymentRefundedNotificationCommand.cs"] = nameof(SmsTemplates.PaymentRefunded),
        // The sender's own text is excluded (see the class comment); the default text and the opt-out
        // notice the job wraps around it are templates.
        ["Pena_e_Arte.Infrastructure/Jobs/ManualReminderJob.cs"] = nameof(SmsTemplates.ManualReminderDefaultText),
    };

    private static readonly string[] ProductionProjects =
    [
        "Pena_e_Arte.API", "Pena_e_Arte.Application", "Pena_e_Arte.Contracts", "Pena_e_Arte.Domain", "Pena_e_Arte.Infrastructure",
    ];

    /// <summary>Template name (it starts with the <see cref="SmsTemplates"/> method) and the rendered text.</summary>
    public static TheoryData<string, string> Templates()
    {
        // AppointmentConfirmed formats its date with the current culture (as it did inline). Pinned here so
        // the case reads the same on every machine; production runs with the invariant culture.
        CultureInfo previous = CultureInfo.CurrentCulture;
        CultureInfo.CurrentCulture = CultureInfo.InvariantCulture;
        try
        {
            TheoryData<string, string> rows = new()
            {
                { "AppointmentReminder (48 hours)", SmsTemplates.AppointmentReminder("48 hours", LocalDate) },
                { "AppointmentReminder (24 hours)", SmsTemplates.AppointmentReminder("24 hours", LocalDate) },
                { "Aftercare", SmsTemplates.Aftercare(ClientFirstName, StudioName) },
                { "AppointmentConfirmed", SmsTemplates.AppointmentConfirmed(ClientFirstName, StudioName, LocalDate) },
                { "AppointmentCreated", SmsTemplates.AppointmentCreated(ClientFirstName, StudioName, LocalDate) },
                {
                    "ManualReminderDefaultText (linked appointment) + WithOptOutNotice",
                    SmsTemplates.WithOptOutNotice(SmsTemplates.ManualReminderDefaultText(ClientFirstName, StudioName, LocalDate))
                },
                {
                    "ManualReminderDefaultText (no appointment) + WithOptOutNotice",
                    SmsTemplates.WithOptOutNotice(SmsTemplates.ManualReminderDefaultText(ClientFirstName, StudioName, null))
                },
            };

            rows.Add(
                "AppointmentCancelled (no reason recorded)",
                SmsTemplates.AppointmentCancelled(null, ClientFirstName, StudioName, LocalDate));
            foreach (CancellationReason reason in Enum.GetValues<CancellationReason>())
            {
                rows.Add(
                    $"AppointmentCancelled ({reason})",
                    SmsTemplates.AppointmentCancelled(reason, ClientFirstName, StudioName, LocalDate));
            }

            foreach ((string label, string amount) in Amounts)
            {
                rows.Add(
                    $"DepositCaptured (request not yet confirmed, {label})",
                    SmsTemplates.DepositCaptured(awaitingConfirmation: true, ClientFirstName, amount, LocalDate));
                rows.Add(
                    $"DepositCaptured (confirmed appointment, {label})",
                    SmsTemplates.DepositCaptured(awaitingConfirmation: false, ClientFirstName, amount, LocalDate));
                rows.Add($"PaymentRefunded ({label})", SmsTemplates.PaymentRefunded(ClientFirstName, amount));
            }

            return rows;
        }
        finally
        {
            CultureInfo.CurrentCulture = previous;
        }
    }

    [Theory]
    [MemberData(nameof(Templates))]
    public void SmsTemplate_RenderedWithTheGuardInputs_UsesGsm7CharactersOnly(string template, string body)
    {
        IReadOnlyList<char> outside = Gsm7.CharactersOutside(body);

        outside.Should().BeEmpty(
            $"SMS template \"{template}\" must be GSM-7 only, but it contains {Gsm7.Describe(outside)}. " +
            $"One such character sends the whole message as Unicode, 70 characters a segment. Text: \"{body}\"");
    }

    [Theory]
    [MemberData(nameof(Templates))]
    public void SmsTemplate_RenderedWithTheGuardInputs_FitsOneSegment(string template, string body)
    {
        int septets = Gsm7.Septets(body);

        septets.Should().BeLessThanOrEqualTo(
            Gsm7.SingleSegmentSeptets,
            $"SMS template \"{template}\" must fit one segment with a 17-character studio name and a 5-letter " +
            $"client name, but it takes {septets} of {Gsm7.SingleSegmentSeptets} places. Text: \"{body}\"");
    }

    [Fact]
    public void GuardInputs_AreTheAgreedLengths()
    {
        StudioName.Should().HaveLength(17);
        StudioName.Should().MatchRegex("^[\\x20-\\x7E]+$", "the studio name of the guard is plain ASCII");
        ClientFirstName.Should().HaveLength(5);
        LocalDate.ToString("dddd, dd MMMM yyyy 'at' HH:mm", CultureInfo.InvariantCulture)
            .Should().Be("Wednesday, 30 September 2026 at 14:30");
        Amounts.Select(a => a.Amount).Should().Equal("100.00 EUR", "100.00 EUR (9,074 ALL)", "10,000.00 ALL");
    }

    [Fact]
    public void SmsTemplates_EveryPublicTemplate_HasACaseInThisGuard()
    {
        string[] templateMethods = [.. typeof(SmsTemplates)
            .GetMethods(BindingFlags.Public | BindingFlags.Static | BindingFlags.DeclaredOnly)
            .Select(m => m.Name)
            .Distinct()];
        string[] caseNames = [.. Templates().Select(row => (string)row[0])];

        templateMethods.Should().NotBeEmpty();
        templateMethods.Should().AllSatisfy(method =>
            caseNames.Should().Contain(
                name => name.Contains(method, StringComparison.Ordinal),
                $"SmsTemplates.{method} is a text the app sends and needs a case in {nameof(Templates)}"));
    }

    [Fact]
    public void ProductionSmsSenders_AreAllKnownToThisGuard()
    {
        string repoRoot = FindRepoRoot();

        List<string> senders = [];
        foreach (string project in ProductionProjects)
        {
            foreach (string path in Directory.EnumerateFiles(Path.Combine(repoRoot, project), "*.cs", SearchOption.AllDirectories))
            {
                string relative = Path.GetRelativePath(repoRoot, path).Replace('\\', '/');
                if (relative.Contains("/bin/") || relative.Contains("/obj/")) continue;
                if (File.ReadAllText(path).Contains(".SendSmsAsync(", StringComparison.Ordinal)) senders.Add(relative);
            }
        }

        senders.Should().BeEquivalentTo(
            SendersAndTheirTemplates.Keys,
            "every file that sends an SMS must be listed in this guard with its template. A new sender: put its " +
            "text in SmsTemplates, add a case to Templates and list the file here");
    }

    [Fact]
    public void ProductionSmsSenders_BuildTheirTextThroughSmsTemplates()
    {
        string repoRoot = FindRepoRoot();

        foreach ((string file, string template) in SendersAndTheirTemplates)
        {
            string source = File.ReadAllText(Path.Combine(repoRoot, file));

            source.Should().Contain(
                $"SmsTemplates.{template}(",
                $"{file} must build its SMS through SmsTemplates.{template}, so the guard renders the text that is sent");
        }
    }

    [Theory]
    [InlineData("Reminder: Your tattoo session is in 48 hours \u2014 Wed 30 Sep at 14:30. Reply STOP to opt out.", "U+2014")]
    [InlineData("Keep it covered 2\u20134h, wash gently.", "U+2013")]
    [InlineData("Don\u2019t forget your ID.", "U+2019")]
    [InlineData("Faleminderit, Zo\u00EB dhe \u00E7do klient.", "U+00EB, U+00E7")]
    public void CharactersOutside_TextThatIsNotGsm7_NamesTheCharacters(string text, string expected)
    {
        Gsm7.Describe(Gsm7.CharactersOutside(text)).Should().Be(expected);
    }

    [Fact]
    public void CharactersOutside_EveryGsm7Character_IsAccepted()
    {
        // 127 basic characters (the 128 codes without the escape code) and the 10 of the extension table.
        Gsm7.Basic.Should().HaveCount(127);
        Gsm7.Extension.Should().HaveCount(10);
        Gsm7.Basic.Should().NotIntersectWith(Gsm7.Extension);

        string everything = string.Concat(Gsm7.Basic) + string.Concat(Gsm7.Extension);

        Gsm7.CharactersOutside(everything).Should().BeEmpty();
        // Characters people expect to be there and are not: the backtick, and the dollar sign's neighbour
        // in ASCII is the currency sign here.
        Gsm7.CharactersOutside("`").Should().Equal('`');
        Gsm7.CharactersOutside("@$_!\"#%&'()*+,-./:;<=>?\n\r").Should().BeEmpty();
    }

    [Fact]
    public void Septets_ExtensionCharacters_CountTwice()
    {
        Gsm7.Septets("Deposit 50 EUR").Should().Be(14);
        Gsm7.Septets("Deposit 50 \u20AC").Should().Be(13, "the euro sign is an escape plus a code: 11 + 2");
        Gsm7.Septets("[a]").Should().Be(5);
        Gsm7.Septets(new string('a', 160)).Should().Be(Gsm7.SingleSegmentSeptets);
        Gsm7.Septets(new string('a', 159) + "{").Should().Be(161);
    }

    private static string FindRepoRoot()
    {
        DirectoryInfo? dir = new(AppContext.BaseDirectory);
        while (dir is not null && !Directory.Exists(Path.Combine(dir.FullName, "Pena_e_Arte.Application")))
            dir = dir.Parent;
        return dir?.FullName ?? throw new InvalidOperationException("Repo root not found.");
    }
}
