using FluentAssertions;
using FluentValidation.TestHelper;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging.Abstractions;
using NSubstitute;
using Pena_e_Arte.Application.Clients.Commands;
using Pena_e_Arte.Application.Clients.Queries;
using Pena_e_Arte.Application.SupportAssistant;
using Pena_e_Arte.Application.SupportAssistant.Commands;
using Pena_e_Arte.Application.SupportAssistant.Validators;
using Pena_e_Arte.Contracts.Responses;
using Pena_e_Arte.Domain.Constants;
using Pena_e_Arte.Domain.Entities;
using Pena_e_Arte.Domain.Exceptions;
using Pena_e_Arte.Domain.Interfaces;
using Pena_e_Arte.Tests.Shared;
using Pena_e_Arte.UnitTests.Helpers;
using static Pena_e_Arte.UnitTests.SupportAssistant.SupportAssistantTestData;

namespace Pena_e_Arte.UnitTests.SupportAssistant;

/// <summary>Who has which chat: starting one, voting on an answer, and what happens to chats in privacy requests.</summary>
public class SupportChatTests
{
    private static readonly DateTimeOffset Now = new(2026, 12, 24, 10, 0, 0, TimeSpan.Zero);
    private readonly FakeDbContext _db = FakeDbContext.Create();
    private readonly FiguresInMemory _figures = new();
    private readonly Guid _me = Guid.NewGuid();
    private readonly Guid _studio = Guid.NewGuid();
    private readonly SupportAvailability _available;

    public SupportChatTests() => _available = new SupportAvailability(Settings(), _figures, new FixedTimeProvider(Now));

    private Task<SupportConversationResponse> StartAsync(SupportGuest? guest = null, params string[] roles) =>
        new StartSupportConversationHandler(
                _db, User(_me, roles.Length == 0 ? ["owner"] : roles), Tenant(_studio), _available, Kb, _figures, new FixedTimeProvider(Now))
            .Handle(new StartSupportConversationCommand(guest), default);

    private Task RateAsync(Guid message, bool helpful, SupportGuest? guest = null, Guid? user = null) =>
        new RateSupportMessageHandler(_db, User(user ?? _me, "owner"), Tenant(_studio), _available, _figures, new FixedTimeProvider(Now))
            .Handle(new RateSupportMessageCommand(message, helpful, guest), default);

    private async Task<SupportMessage> AnswerInAsync(Guid chat, string sender = SupportMessage.FromAssistant)
    {
        SupportMessage message = new()
        {
            ConversationId = chat,
            Number = 2,
            Sender = sender,
            Text = "An answer",
            CreatedAt = Now.UtcDateTime,
            ExpiresAt = Now.UtcDateTime.AddDays(7),
        };
        _db.SupportMessages.Add(message);
        await _db.SaveChangesAsync();
        return message;
    }

    [Fact]
    public async Task ASignedInPerson_GetsAChatOfTheirOwn_ForSevenDays()
    {
        SupportConversationResponse response = await StartAsync();

        response.SessionToken.Should().BeNull();
        response.Greeting.Should().Be(Kb.Replies["greeting"]).And.NotContain("{");
        SupportConversation chat = await _db.SupportConversations.SingleAsync();
        (chat.UserId, chat.StudioId, chat.GuestSessionHash, chat.Audiences).Should().Be((_me, _studio, null, "owner"));
        chat.ExpiresAt.Should().Be(Now.UtcDateTime.AddDays(7));
        _figures.Total.Conversations.Should().Be(1);
    }

    [Fact]
    public async Task AVisitor_GetsAToken_AndOnlyItsHashIsStored()
    {
        SupportConversationResponse first = await StartAsync(new SupportGuest(null, "203.0.113.7"));
        SupportConversationResponse second = await StartAsync(new SupportGuest(first.SessionToken, "203.0.113.7"));

        first.SessionToken.Should().HaveLength(64);
        second.SessionToken.Should().Be(first.SessionToken, "the day's limit belongs to it");
        List<SupportConversation> chats = await _db.SupportConversations.ToListAsync();
        chats.Should().HaveCount(2).And.OnlyContain(c =>
            c.UserId == null && c.StudioId == null && c.Audiences == "guest" && c.GuestSessionHash == SupportCaller.HashOf(first.SessionToken!));
        chats[0].GuestSessionHash.Should().NotBe(first.SessionToken);
    }

    [Fact]
    public async Task ATokenThatNeverCameFromHere_IsReplaced() =>
        (await StartAsync(new SupportGuest("chosen-by-me", null))).SessionToken.Should().NotBe("chosen-by-me").And.HaveLength(64);

    [Fact]
    public async Task AVote_CanChange_AndCountsOnce()
    {
        SupportMessage answer = await AnswerInAsync((await StartAsync()).Id);

        await RateAsync(answer.Id, true);
        await RateAsync(answer.Id, true);
        await RateAsync(answer.Id, false);

        (await _db.SupportMessages.SingleAsync()).Helpful.Should().BeFalse();
        (_figures.Total.Helpful, _figures.Total.NotHelpful).Should().Be((0, 1));
    }

    [Fact]
    public async Task NobodyVotesInSomeoneElsesChat_OrOnTheirOwnWords()
    {
        Guid chat = (await StartAsync()).Id;
        SupportMessage answer = await AnswerInAsync(chat);
        SupportMessage own = await AnswerInAsync(chat, SupportMessage.FromPerson);

        await FluentActions.Awaiting(() => RateAsync(answer.Id, true, user: Guid.NewGuid())).Should().ThrowAsync<NotFoundException>();
        await FluentActions.Awaiting(() => RateAsync(answer.Id, true, new SupportGuest("x", null))).Should().ThrowAsync<NotFoundException>();
        await FluentActions.Awaiting(() => RateAsync(own.Id, true)).Should().ThrowAsync<NotFoundException>();
    }

    [Theory]
    [InlineData("owner", new[] { "owner" })]
    [InlineData("client,artist", new[] { "client", "artist" })]
    [InlineData("admin", new[] { "guest", "client", "artist", "owner", "admin" })]
    [InlineData("guest,client,something", new[] { "client" })]
    public void WhatSomeoneMayRead_ComesFromTheirToken(string roles, string[] audiences) =>
        SupportCaller.SignedIn(User(_me, roles.Split(',')), Tenant(_studio)).Audiences.Should().BeEquivalentTo(audiences);

    [Theory]
    [InlineData(null, null)]
    [InlineData("/", "/")]
    [InlineData("/clients/:id", "/clients/:id")]
    [InlineData("/s/some-studio-2", "/s/:id")]
    [InlineData("/pay/AbCdEf?x=1#y", "/pay/:id")]
    [InlineData("/clients/8d6f0c1e-1111-4222-8333-444455556666/notes", "/clients/:id/notes")]
    [InlineData("/a/someone@example.com", "/a/:id")]
    public void ThePage_IsKeptAsAPattern(string? route, string? expected) => SupportPagePattern.Clean(route).Should().Be(expected);

    [Fact]
    public void AMessage_HasLimits()
    {
        SendSupportMessageValidator validator = new();
        SendSupportMessageCommand good = new(Guid.NewGuid(), new string('a', 2000), "/x", null);
        validator.TestValidate(good).ShouldNotHaveAnyValidationErrors();
        validator.TestValidate(good with { Route = null }).ShouldNotHaveAnyValidationErrors();
        validator.TestValidate(good with { Text = " " }).ShouldHaveValidationErrorFor(x => x.Text);
        validator.TestValidate(good with { Text = new string('a', 2001) }).ShouldHaveValidationErrorFor(x => x.Text);
        validator.TestValidate(good with { Route = "x" }).ShouldHaveValidationErrorFor(x => x.Route);
        validator.TestValidate(good with { Route = "/" + new string('a', 200) }).ShouldHaveValidationErrorFor(x => x.Route);
        validator.TestValidate(good with { Guest = new SupportGuest(new string('a', 101), null) }).IsValid.Should().BeFalse();
        new StartSupportConversationValidator().TestValidate(new StartSupportConversationCommand(new SupportGuest(null, null))).ShouldNotHaveAnyValidationErrors();
        new RateSupportMessageValidator().TestValidate(new RateSupportMessageCommand(Guid.Empty, true, null)).ShouldHaveValidationErrorFor(x => x.MessageId);
    }

    [Fact]
    public async Task DeleteMyAccount_DeletesTheChatsAtOnce_AndNobodyElses()
    {
        Client client = new() { StudioId = _studio, UserId = _me, FirstName = "Ana", LastName = "Test", Email = "ana@example.com" };
        _db.Clients.Add(client);
        await _db.SaveChangesAsync();
        await AnswerInAsync((await StartAsync(roles: "client")).Id);
        SupportConversation theirs = SupportConversation.ForUser(Guid.NewGuid(), _studio, ["client"], Now.UtcDateTime);
        _db.SupportConversations.Add(theirs);
        await _db.SaveChangesAsync();

        await new RequestDataErasureHandler(_db, Substitute.For<IIdentityService>(), FakeStorage.Create(), NullLogger<RequestDataErasureHandler>.Instance)
            .Handle(new RequestDataErasureCommand(client.Id), default);

        (await _db.SupportConversations.SingleAsync()).Id.Should().Be(theirs.Id);
        (await _db.SupportMessages.CountAsync()).Should().Be(0);
    }

    [Fact]
    public async Task ExportMyData_HasTheChatsThatStillExist()
    {
        Client client = new() { StudioId = _studio, UserId = _me, FirstName = "Ana", LastName = "Test", Email = "ana@example.com" };
        _db.Clients.Add(client);
        SupportConversation chat = SupportConversation.ForUser(_me, _studio, ["client"], Now.UtcDateTime);
        _db.SupportConversations.AddRange(chat, SupportConversation.ForUser(Guid.NewGuid(), _studio, ["client"], Now.UtcDateTime));
        await AnswerInAsync(chat.Id);
        _db.SupportMessages.Add(new SupportMessage
        {
            ConversationId = chat.Id,
            Number = 1,
            Sender = SupportMessage.FromPerson,
            Text = "A question",
            CreatedAt = Now.UtcDateTime,
        });
        await _db.SaveChangesAsync();

        ClientDataExportResponse export = await new ExportMyDataHandler(_db, User(_me, "client"), FakeStorage.Create(), Substitute.For<IIdentityService>(), TwoStepOff.Create())
            .Handle(new ExportMyDataQuery(), default);

        ClientDataExportAssistantChat exported = export.AssistantChats.Should().ContainSingle().Subject;
        exported.Messages.Select(m => (m.From, m.Text)).Should().Equal(("you", "A question"), ("assistant", "An answer"));
    }
}
