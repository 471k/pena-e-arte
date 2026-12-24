using System.Security.Claims;
using FluentAssertions;
using Microsoft.AspNetCore.SignalR;
using NSubstitute;
using Pena_e_Arte.Application.Feedback;
using Pena_e_Arte.Domain.Entities;
using Pena_e_Arte.Domain.Enums;
using Pena_e_Arte.Infrastructure.Hubs;
using Pena_e_Arte.UnitTests.Helpers;

namespace Pena_e_Arte.UnitTests.Feedback;

/// <summary>SUPPORT-ASSISTANT 17.1: who reads a support request, and who may open it.</summary>
public class SupportRequestAccessTests
{
    private static readonly Guid Me = Guid.NewGuid();
    private static readonly Guid Here = Guid.NewGuid();
    private static readonly Guid Elsewhere = Guid.NewGuid();

    [Theory]
    // isGuest, teamOnly, pickedStudio, aboutOwner, isOwner
    [InlineData(false, false, true, false, false, SupportRoute.StudioOwner)]
    [InlineData(true, false, true, false, false, SupportRoute.PlatformAdmin)]   // 1: a visitor
    [InlineData(false, true, true, false, false, SupportRoute.PlatformAdmin)]   // 2: harassment, self-harm, legal
    [InlineData(false, false, false, false, false, SupportRoute.PlatformAdmin)] // 3: picked the team
    [InlineData(false, false, true, true, false, SupportRoute.PlatformAdmin)]   // 4: about the owner
    [InlineData(false, false, true, false, true, SupportRoute.PlatformAdmin)]   // 5: is the owner
    public void OnlyOneCase_GoesToTheStudio(bool isGuest, bool teamOnly, bool pickedStudio, bool aboutOwner, bool isOwner, SupportRoute expected) =>
        SupportRequestRouting.Decide(isGuest, teamOnly, pickedStudio, aboutOwner, isOwner).Should().Be(expected);

    public static TheoryData<string, bool, Guid, Guid?, SupportRoute, bool> Access => new()
    {
        // role, sent it, studio they are in, studio of the request, reader → may open
        { "client", true, Here, Here, SupportRoute.PlatformAdmin, true },
        { "client", true, Here, Here, SupportRoute.StudioOwner, true },
        { "client", true, Here, Elsewhere, SupportRoute.PlatformAdmin, false },
        { "client", true, Here, null, SupportRoute.PlatformAdmin, true },
        { "client", true, Guid.Empty, null, SupportRoute.PlatformAdmin, true },
        { "client", true, Guid.Empty, Here, SupportRoute.StudioOwner, true },
        { "client", false, Here, Here, SupportRoute.StudioOwner, false },
        { "client", false, Guid.Empty, null, SupportRoute.PlatformAdmin, false },
        { "artist", false, Here, Here, SupportRoute.StudioOwner, false },
        { "owner", false, Here, Here, SupportRoute.StudioOwner, true },
        { "Owner", false, Here, Here, SupportRoute.StudioOwner, true },
        { "owner", false, Here, Here, SupportRoute.PlatformAdmin, false },
        { "owner", false, Here, Elsewhere, SupportRoute.StudioOwner, false },
        { "owner", false, Guid.Empty, null, SupportRoute.PlatformAdmin, false },
        { "admin", false, Guid.Empty, Here, SupportRoute.StudioOwner, true },
        { "admin", false, Guid.Empty, null, SupportRoute.PlatformAdmin, true },
    };

    [Theory]
    [MemberData(nameof(Access))]
    public async Task ARequest_OpensForItsSenderItsReaderAndTheAdmin_InTheHubToo(
        string role, bool sentIt, Guid studioId, Guid? requestStudioId, SupportRoute reader, bool expected)
    {
        FeedbackReport report = Request(sentIt ? Me : Guid.NewGuid(), requestStudioId, reader);
        report.IsAccessibleBy(Me, studioId, role).Should().Be(expected);

        FakeDbContext db = FakeDbContext.Create();
        db.FeedbackReports.Add(report);
        await db.SaveChangesAsync();
        IGroupManager groups = Substitute.For<IGroupManager>();
        using SupportHub hub = new(db) { Context = ContextOf(role, studioId), Groups = groups };
        await hub.JoinTicket(report.Id.ToString());
        await groups.Received(expected ? 1 : 0).AddToGroupAsync("connection", $"ticket:{report.Id}", Arg.Any<CancellationToken>());
    }

    [Fact]
    public void AVisitorsRequest_OpensForTheAdminOnly()
    {
        FeedbackReport report = FeedbackReport.CreateFromGuest("visitor@example.test", "How do I sign up my studio?", null);

        report.IsAccessibleBy(Guid.Empty, Guid.Empty, "client").Should().BeFalse("an empty user id is nobody");
        report.IsAccessibleBy(Me, Guid.Empty, "owner").Should().BeFalse();
        report.IsAccessibleBy(Me, Guid.Empty, "admin").Should().BeTrue();
    }

    [Theory]
    [InlineData("I can't sign in\nIt says my password is wrong.", "I can't sign in")]
    [InlineData("  \n I can't sign in  ", "I can't sign in")]
    public void TheTitle_IsTheFirstLine(string text, string title) => TitleOf(text).Should().Be(title);

    [Fact]
    public void ALongFirstLine_IsCut_AndNeverInTheMiddleOfAnEmoji()
    {
        TitleOf(new string('a', 150)).Should().Be(new string('a', 150));
        TitleOf(new string('a', 151)).Should().Be(new string('a', 149) + "…");
        string cut = TitleOf(new string('a', 148) + "😀😀");
        cut.Should().Be(new string('a', 148) + "…");
        cut.Length.Should().BeLessThanOrEqualTo(FeedbackReport.MaxTitleLength);
    }

    [Fact]
    public void Reading_NeverGoesBack()
    {
        FeedbackReport report = Request(Me, Here, SupportRoute.PlatformAdmin);
        DateTime later = new(2026, 12, 24, 12, 0, 0, DateTimeKind.Utc);
        report.MarkReadByRequester(later);
        report.MarkReadByRequester(later.AddMinutes(-5));
        report.RequesterReadAt.Should().Be(later);
    }

    private static string TitleOf(string text) =>
        FeedbackReport.CreateFromAssistant(Me, "client", null, null, text, SupportCategory.Other, SupportRoute.PlatformAdmin, false, null).Title;

    private static FeedbackReport Request(Guid sender, Guid? studioId, SupportRoute reader) =>
        FeedbackReport.CreateFromAssistant(
            sender, "client", studioId, "Ink Soul", "Can you help me with this?", SupportCategory.Studio, reader, false, null);

    private static HubCallerContext ContextOf(string role, Guid studioId)
    {
        List<Claim> claims = [new(ClaimTypes.NameIdentifier, Me.ToString()), new(ClaimTypes.Role, role)];
        if (studioId != Guid.Empty) claims.Add(new Claim("tenant_id", studioId.ToString()));
        HubCallerContext context = Substitute.For<HubCallerContext>();
        context.User.Returns(new ClaimsPrincipal(new ClaimsIdentity(claims, "test")));
        context.ConnectionId.Returns("connection");
        return context;
    }
}
