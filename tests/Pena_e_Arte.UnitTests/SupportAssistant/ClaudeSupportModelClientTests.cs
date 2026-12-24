using System.Net;
using System.Text.Json;
using FluentAssertions;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using NSubstitute;
using Pena_e_Arte.Application.SupportAssistant;
using Pena_e_Arte.Infrastructure.Services.SupportAssistant;
using Pena_e_Arte.UnitTests.Helpers;

namespace Pena_e_Arte.UnitTests.SupportAssistant;

/// <summary>Step 10, with a stubbed provider: what is asked, what is retried, what counts as arrived.</summary>
public class ClaudeSupportModelClientTests
{
    private const string Key = "sk-test-never-logged";
    private readonly ListLogger<ClaudeSupportModelClient> _log = new();
    private readonly StubProvider _provider = new();
    private readonly HurriedClock _clock = new();

    private Task<SupportModelReply> AskAsync(string model = "claude-haiku-5-5", SupportPicture? picture = null) =>
        Client(model).AskAsync("the rules", "a private question", picture);

    private ClaudeSupportModelClient Client(string model)
    {
        IHttpClientFactory http = Substitute.For<IHttpClientFactory>();
        http.CreateClient(ClaudeSupportModelClient.HttpClientName)
            .Returns(_ => new HttpClient(_provider, disposeHandler: false) { Timeout = Timeout.InfiniteTimeSpan });
        return new ClaudeSupportModelClient(http, Options.Create(new VirtualSupportOptions { ApiKey = Key, Model = model }), _clock, _log);
    }

    [Fact]
    public async Task APicture_StandsBeforeTheWords_AndNeverInTheLog()
    {
        _provider.Answers(HttpStatusCode.OK, Good());

        await AskAsync(picture: new SupportPicture("image/webp", [1, 2, 3]));

        JsonElement content = JsonDocument.Parse(_provider.Requests[0].Body).RootElement.GetProperty("messages")[0].GetProperty("content");
        content.GetArrayLength().Should().Be(2);
        content[0].GetRawText().Should().Be("{\"type\":\"image\",\"source\":{\"type\":\"base64\",\"media_type\":\"image/webp\",\"data\":\"AQID\"}}");
        content[1].GetRawText().Should().Be("{\"type\":\"text\",\"text\":\"a private question\"}");
        _log.Entries.Should().NotContain(e => e.Message.Contains("AQID"));
    }

    [Theory]
    [InlineData("claude-haiku-5-5", true)]
    [InlineData("claude-sonnet-5-6", true)]
    [InlineData("something-else", false)]
    public void OnlyAModelWeKnow_GetsPictures(string model, bool takes) => Client(model).TakesPictures.Should().Be(takes);

    private static string Good(string stop = "end_turn") => $$$"""
        {"content":[{"type":"thinking","thinking":""},{"type":"text","text":"{\"outcome\":\"answered\"}"}],"stop_reason":"{{{stop}}}",
         "usage":{"input_tokens":12,"output_tokens":34,"cache_read_input_tokens":56,"cache_creation_input_tokens":78}}
        """;

    [Fact]
    public async Task AGoodAnswer_ArrivesWithItsTokens_AfterOneRequest()
    {
        _provider.Answers(HttpStatusCode.OK, Good());

        (await AskAsync()).Should().Be(new SupportModelReply(true, "{\"outcome\":\"answered\"}", new SupportTokens(12, 34, 56, 78)));

        StubProvider.Seen request = _provider.Requests.Should().ContainSingle().Subject;
        request.Address.Should().Be("https://api.anthropic.com/v1/messages");
        request.Key.Should().Be(Key);
        JsonElement body = JsonDocument.Parse(request.Body).RootElement;
        body.GetProperty("model").GetString().Should().Be("claude-haiku-5-5");
        body.GetProperty("max_tokens").GetInt32().Should().Be(600);
        body.GetProperty("thinking").GetProperty("type").GetString().Should().Be("disabled");
        body.GetProperty("system")[0].GetProperty("cache_control").GetProperty("type").GetString().Should().Be("ephemeral");
        body.GetProperty("output_config").GetProperty("effort").GetString().Should().Be("low");
        body.GetProperty("output_config").GetProperty("format").GetProperty("schema").GetProperty("additionalProperties").GetBoolean().Should().BeFalse();
        body.GetProperty("messages").GetArrayLength().Should().Be(1);
    }

    [Fact]
    public async Task AModelThatAlwaysThinks_IsntAskedNotTo_AndGetsRoomForIt()
    {
        _provider.Answers(HttpStatusCode.OK, Good());

        await AskAsync("claude-sonnet-5-6");

        JsonElement body = JsonDocument.Parse(_provider.Requests[0].Body).RootElement;
        body.TryGetProperty("thinking", out _).Should().BeFalse("Sonnet 5.6 refuses \"disabled\"");
        body.GetProperty("max_tokens").GetInt32().Should().BeGreaterThan(600);
    }

    [Theory]
    [InlineData("max_tokens")]
    [InlineData("refusal")]
    [InlineData("schema_enforcement_failed")]
    public async Task AnAnswerThatStoppedEarly_IsPaidForButHasNoText(string stop)
    {
        _provider.Answers(HttpStatusCode.OK, Good(stop));

        (await AskAsync()).Should().Be(new SupportModelReply(true, null, new SupportTokens(12, 34, 56, 78)));
        _provider.Requests.Should().ContainSingle();
    }

    [Theory]
    [InlineData(HttpStatusCode.TooManyRequests)]
    [InlineData(HttpStatusCode.InternalServerError)]
    [InlineData((HttpStatusCode)529)]
    public async Task ABusyProvider_IsAskedOnceMore(HttpStatusCode busy)
    {
        _provider.Answers(busy, "{}");
        _provider.Answers(HttpStatusCode.OK, Good());
        (await AskAsync()).Arrived.Should().BeTrue();
        _provider.Requests.Should().HaveCount(2);
    }

    [Fact]
    public async Task AProviderThatStaysBusy_IsAskedTwiceAndNoMore()
    {
        for (int i = 0; i < 5; i++) _provider.Answers(HttpStatusCode.ServiceUnavailable, "{}");
        (await AskAsync()).Should().Be(SupportModelReply.Failed);
        _provider.Requests.Should().HaveCount(2);
    }

    [Theory]
    [InlineData(HttpStatusCode.BadRequest)]
    [InlineData(HttpStatusCode.Unauthorized)]
    public async Task ARequestTheProviderRefuses_IsntRepeated(HttpStatusCode refused)
    {
        _provider.Answers(refused, """{"error":{"message":"a private question"}}""");
        (await AskAsync()).Should().Be(SupportModelReply.Failed);
        _provider.Requests.Should().ContainSingle();
    }

    [Theory]
    [InlineData("not json")]
    [InlineData("{\"content\":")]
    public async Task ABrokenAnswer_IsAFailedCall(string body)
    {
        _provider.Answers(HttpStatusCode.OK, body);
        (await AskAsync()).Should().Be(SupportModelReply.Failed);
    }

    [Fact]
    public async Task AnAnswerWithoutItsParts_IsAFailedCall()
    {
        _provider.Answers(HttpStatusCode.OK, "{}");
        (await AskAsync()).Should().Be(SupportModelReply.Failed);
    }

    [Fact]
    public async Task AProviderThatNeverAnswers_IsLeftAfterTheLimit()
    {
        _provider.NeverAnswers = true;
        _clock.HurriesTheLimitToo = true;
        (await AskAsync()).Should().Be(SupportModelReply.Failed);
    }

    [Fact]
    public async Task NothingPrivateIsLogged()
    {
        _provider.Answers(HttpStatusCode.TooManyRequests, "a private question");
        _provider.Answers(HttpStatusCode.OK, "a private question");

        await AskAsync();

        _log.Entries.Should().HaveCount(2).And.OnlyContain(e => e.Level == LogLevel.Warning);
        _log.Entries.Should().NotContain(e => e.Message.Contains("private") || e.Message.Contains(Key) || e.Message.Contains("rules"));
    }

    private sealed class StubProvider : HttpMessageHandler
    {
        public sealed record Seen(string Address, string? Key, string Body);

        private readonly Queue<(HttpStatusCode Status, string Body)> _answers = new();

        public List<Seen> Requests { get; } = [];
        public bool NeverAnswers { get; set; }

        public void Answers(HttpStatusCode status, string body) => _answers.Enqueue((status, body));

        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken ct)
        {
            Requests.Add(new Seen(request.RequestUri!.ToString(), request.Headers.GetValues("x-api-key").Single(), await request.Content!.ReadAsStringAsync(ct)));
            if (NeverAnswers) await Task.Delay(Timeout.Infinite, ct);
            (HttpStatusCode status, string body) = _answers.Dequeue();
            return new HttpResponseMessage(status) { Content = new StringContent(body, System.Text.Encoding.UTF8, "application/json") };
        }
    }

    /// <summary>A hundred times faster than a real clock, so no test waits before the retry. The ten seconds for an answer stay
    /// ten, or a busy computer would miss a tenth of one; only the test about them hurries them.</summary>
    private sealed class HurriedClock : TimeProvider
    {
        public bool HurriesTheLimitToo { get; set; }

        public override ITimer CreateTimer(TimerCallback callback, object? state, TimeSpan dueTime, TimeSpan period) =>
            base.CreateTimer(callback, state, dueTime == ClaudeSupportModelClient.Timeout && !HurriesTheLimitToo ? dueTime : Hurried(dueTime), period);

        private static TimeSpan Hurried(TimeSpan time) => time == Timeout.InfiniteTimeSpan ? time : time / 100;
    }
}
