using System.Text.Json;
using Microsoft.Extensions.Options;
using NSubstitute;
using Pena_e_Arte.Application.SupportAssistant;
using Pena_e_Arte.Contracts.Responses;
using Pena_e_Arte.Domain.Interfaces;
using Pena_e_Arte.Infrastructure.Services.SupportAssistant;

namespace Pena_e_Arte.UnitTests.SupportAssistant;

/// <summary>The real <c>support-kb/</c> of this build, and small things the assistant's tests share.</summary>
internal static class SupportAssistantTestData
{
    public static readonly EmbeddedSupportKb Kb = new();
    public static readonly SupportRules Rules = new(Kb);

    public static SupportSettings Settings(bool enabled = true, bool guests = true, string? key = "test-key", string model = "claude-haiku-5-5") =>
        new(Options.Create(new VirtualSupportOptions { Enabled = enabled, GuestEnabled = guests, ApiKey = key, Model = model }));

    public static ICurrentUser User(Guid id, params string[] roles)
    {
        ICurrentUser user = Substitute.For<ICurrentUser>();
        user.UserId.Returns(id);
        user.Role.Returns(roles[0]);
        user.Roles.Returns(roles);
        return user;
    }

    public static ICurrentTenant Tenant(Guid studioId)
    {
        ICurrentTenant tenant = Substitute.For<ICurrentTenant>();
        tenant.StudioId.Returns(studioId);
        return tenant;
    }

    public static SupportSection Section(
        string title = "Reschedule an appointment", string? route = "/appointments", string text = "Open the appointment and tap Reschedule.",
        string? link = null, params string[] targets) =>
        new(Guid.NewGuid(), Guid.NewGuid(), title.ToLowerInvariant().Replace(' ', '-'), title, "Steps",
            [new SupportBlock(SupportBlocks.Steps, [[new SupportSpan(text, false, link)]])], route, targets, 5);

    /// <summary>What the model would send, in its own JSON shape.</summary>
    public static string Answer(
        string text = "Open the appointment and tap Reschedule.", string outcome = "answered", string[]? cited = null, string kind = "paragraph",
        string? link = null, string? route = null, string? target = null) =>
        JsonSerializer.Serialize(new
        {
            citedSectionIds = cited ?? ["S1"],
            outcome,
            blocks = new[] { new { kind, items = new[] { new[] { new { text, bold = false, link } } } } },
            suggestedRoute = route,
            suggestedTarget = target,
        });
}
