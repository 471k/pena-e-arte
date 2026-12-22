using FluentAssertions;
using FluentValidation.TestHelper;
using NSubstitute;
using Pena_e_Arte.Application.Messaging;
using Pena_e_Arte.Application.Messaging.Commands;
using Pena_e_Arte.Application.Messaging.Queries;
using Pena_e_Arte.Application.Messaging.Validators;
using Pena_e_Arte.Contracts.Requests;
using Pena_e_Arte.Domain.Interfaces;

namespace Pena_e_Arte.UnitTests.Messaging;

/// <summary>What a search result shows, and what may be asked. Which messages match is decided by MySQL:
/// MessageSearchAndStatesIntegrationTests.</summary>
public class MessageSearchTests
{
    [Fact]
    public void AShortMessage_IsShownWhole() =>
        MessageSnippet.Around("See you on Tuesday", "tuesday").Should().Be("See you on Tuesday");

    [Theory]
    [InlineData(0)]
    [InlineData(400)]
    [InlineData(1900)]
    public void ALongMessage_IsCutAroundTheMatch_AtMost160Characters(int before)
    {
        string body = string.Concat(Enumerable.Repeat("word ", before / 5)) + "Mr Koçi " + string.Concat(Enumerable.Repeat("after ", 60));

        string snippet = MessageSnippet.Around(body, "koci");

        snippet.Length.Should().BeLessThanOrEqualTo(160);
        snippet.Should().Contain("Koçi");
        snippet.StartsWith('…').Should().Be(before > 0);
        snippet.Should().EndWith("…");
        if (before > 0) snippet.Should().StartWith("…word", "it starts at a word");
    }

    [Fact]
    public void TheEndOfALongMessage_HasNoDotsAfterIt()
    {
        string snippet = MessageSnippet.Around(new string('a', 400) + " the end", "the end");

        snippet.Should().StartWith("…").And.EndWith("the end");
        snippet.Length.Should().BeLessThanOrEqualTo(160);
    }

    [Fact]
    public void AnEmojiIsNeverCutInHalf()
    {
        for (int shift = 0; shift < 4; shift++)
        {
            string body = new string('x', 90 + shift) + string.Concat(Enumerable.Repeat("😀", 200));
            string snippet = MessageSnippet.Around(body, "x");
            snippet.Should().Be(string.Concat(snippet.EnumerateRunes()), $"shift {shift}");
            snippet.Should().NotContain("\uFFFD");
        }
    }

    [Theory]
    [InlineData("Një ËNDËRR", "enderr", 4)]
    [InlineData("😀 Koçi", "KOCI", 3)]
    [InlineData("nothing here", "koci", -1)]
    public void TheMatchIsFound_WithoutCaseOrAccents(string text, string term, int at) =>
        MessageSnippet.IndexOf(text, term).Should().Be(at);

    [Theory]
    [InlineData("", false)]
    [InlineData(" a ", false)]
    [InlineData("ab", true)]
    [InlineData("  ab  ", true)]
    public void ASearchNeedsTwoCharacters(string q, bool valid) =>
        new SearchMessagesValidator().TestValidate(new SearchMessagesQuery(new SearchMessagesRequest(q))).IsValid.Should().Be(valid);

    [Fact]
    public void ASearchIsAtMostAHundredCharacters_AndNeverNull()
    {
        SearchMessagesValidator validator = new();
        validator.TestValidate(new SearchMessagesQuery(new SearchMessagesRequest(new string('a', 100)))).IsValid.Should().BeTrue();
        validator.TestValidate(new SearchMessagesQuery(new SearchMessagesRequest(new string('a', 101)))).IsValid.Should().BeFalse();
        validator.TestValidate(new SearchMessagesQuery(new SearchMessagesRequest(null!))).IsValid.Should().BeFalse();
    }

    [Fact]
    public void AnEmptyId_IsRefusedEverywhere()
    {
        ICurrentTenant tenant = Substitute.For<ICurrentTenant>();
        tenant.IsSet.Returns(true);
        new MarkConversationUnreadValidator().TestValidate(new MarkConversationUnreadCommand(Guid.Empty)).IsValid.Should().BeFalse();
        new CloseConversationValidator().TestValidate(new CloseConversationCommand(Guid.Empty)).IsValid.Should().BeFalse();
        new ReopenConversationValidator().TestValidate(new ReopenConversationCommand(Guid.Empty)).IsValid.Should().BeFalse();
        SendChatMessageValidator send = new(tenant);
        send.TestValidate(new SendChatMessageCommand(Guid.NewGuid(), new SendChatMessageRequest("Hi", ClientMessageId: Guid.Empty))).IsValid.Should().BeFalse();
        send.TestValidate(new SendChatMessageCommand(Guid.NewGuid(), new SendChatMessageRequest("Hi", ClientMessageId: Guid.NewGuid()))).IsValid.Should().BeTrue();
        send.TestValidate(new SendChatMessageCommand(Guid.NewGuid(), new SendChatMessageRequest("Hi"))).IsValid.Should().BeTrue();
    }
}
