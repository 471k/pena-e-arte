using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using Pena_e_Arte.Application.SupportAssistant;

namespace Pena_e_Arte.Infrastructure.Services.SupportAssistant;

/// <summary>
/// One question to the Claude API over plain HTTP (no package, D2). Low effort, a short answer in a fixed JSON shape, the
/// instructions kept in the provider's cache. One retry when the provider is busy; ten seconds for each try. What was asked
/// and answered never reaches a log, and neither does the key: this client has no framework loggers.
/// </summary>
public sealed class ClaudeSupportModelClient(
    IHttpClientFactory http, IOptions<VirtualSupportOptions> options, TimeProvider clock, ILogger<ClaudeSupportModelClient> logger)
    : ISupportModelClient
{
    public const string HttpClientName = "ClaudeSupport";
    public const int MaxAnswerTokens = 600;

    /// <summary>For a model that always thinks first: its thoughts count as output, and 600 would cut the answer off.</summary>
    public const int MaxTokensWithThinking = 2000;

    public static readonly Uri Endpoint = new("https://api.anthropic.com/v1/messages");
    public static readonly TimeSpan Timeout = TimeSpan.FromSeconds(10);
    private const string ApiVersion = "2026-10-21";

    private static readonly TimeSpan RetryAfter = TimeSpan.FromMilliseconds(500);
    private static readonly TimeSpan LongestRetryAfter = TimeSpan.FromSeconds(2);
    private static readonly JsonElement Schema = JsonDocument.Parse(SupportPrompt.AnswerSchema).RootElement.Clone();

    /// <summary>Every Claude model does; anything else is asked with words only until someone has checked it.</summary>
    public bool TakesPictures => options.Value.Model.StartsWith("claude-", StringComparison.Ordinal);

    public async Task<SupportModelReply> AskAsync(string system, string user, SupportPicture? picture = null)
    {
        string model = options.Value.Model;
        // Haiku can answer without thinking first; Sonnet 5.6 refuses that setting, so it is left out there.
        bool canSkipThinking = model.StartsWith("claude-haiku", StringComparison.Ordinal);
        Dictionary<string, object> body = new()
        {
            ["model"] = model,
            ["max_tokens"] = canSkipThinking ? MaxAnswerTokens : MaxTokensWithThinking,
            ["system"] = new[] { new { type = "text", text = system, cache_control = new { type = "ephemeral" } } },
            ["output_config"] = new { effort = "low", format = new { type = "json_schema", schema = Schema } },
            ["messages"] = new[] { new { role = "user", content = Content(user, picture) } },
        };
        if (canSkipThinking) body["thinking"] = new { type = "disabled" };

        (SupportModelReply? reply, TimeSpan? retryIn) = await TryAsync(body);
        if (reply is not null) return reply;
        if (retryIn is TimeSpan wait)
        {
            await Task.Delay(wait, clock);
            (reply, _) = await TryAsync(body);
        }

        return reply ?? SupportModelReply.Failed;
    }

    /// <summary>The picture stands before the words, as the provider advises.</summary>
    private static object Content(string user, SupportPicture? picture) => picture is null
        ? user
        : new object[]
        {
            new { type = "image", source = new { type = "base64", media_type = picture.MediaType, data = Convert.ToBase64String(picture.Bytes) } },
            new { type = "text", text = user },
        };

    /// <returns>The reply, or how long to wait before the one retry, or neither when a retry can't help.</returns>
    private async Task<(SupportModelReply? Reply, TimeSpan? RetryIn)> TryAsync(Dictionary<string, object> body)
    {
        using CancellationTokenSource limit = new(Timeout, clock);
        try
        {
            using HttpRequestMessage request = new(HttpMethod.Post, Endpoint) { Content = JsonContent.Create(body) };
            request.Headers.Add("x-api-key", options.Value.ApiKey);
            request.Headers.Add("anthropic-version", ApiVersion);

            using HttpResponseMessage response = await http.CreateClient(HttpClientName).SendAsync(request, limit.Token);
            if (response.IsSuccessStatusCode)
                return (Read(await response.Content.ReadFromJsonAsync<JsonElement>(limit.Token)), null);

            bool canRetry = response.StatusCode == HttpStatusCode.TooManyRequests || (int)response.StatusCode >= 500;
            logger.LogWarning("The assistant's provider answered {StatusCode} (request {ProviderRequestId}); retry {CanRetry}",
                (int)response.StatusCode, RequestId(response), canRetry);
            return (null, canRetry ? WaitFor(response) : null);
        }
        catch (Exception ex) when (ex is OperationCanceledException or HttpRequestException or IOException
            or JsonException or KeyNotFoundException or InvalidOperationException) // the last three: not the answer we know
        {
            // The kind of error only: a JSON error's own text can quote what it failed on.
            logger.LogWarning("The assistant's provider could not be asked: {ErrorType}", ex.GetType().Name);
            return (null, null);
        }
    }

    private static SupportModelReply Read(JsonElement answer)
    {
        JsonElement usage = answer.GetProperty("usage");
        SupportTokens tokens = new(
            Count(usage, "input_tokens"), Count(usage, "output_tokens"),
            Count(usage, "cache_read_input_tokens"), Count(usage, "cache_creation_input_tokens"));

        // Anything but a normal end is cut off, declined or not in the agreed shape. It arrived, so it is paid for.
        string? text = answer.GetProperty("stop_reason").GetString() == "end_turn"
            ? answer.GetProperty("content").EnumerateArray()
                .Where(block => block.GetProperty("type").GetString() == "text")
                .Select(block => block.GetProperty("text").GetString())
                .LastOrDefault()
            : null;
        return new SupportModelReply(true, text, tokens);
    }

    private static int Count(JsonElement usage, string name) =>
        usage.TryGetProperty(name, out JsonElement value) && value.ValueKind == JsonValueKind.Number ? value.GetInt32() : 0;

    private static TimeSpan WaitFor(HttpResponseMessage response) =>
        response.Headers.RetryAfter?.Delta is TimeSpan asked && asked > TimeSpan.Zero
            ? asked < LongestRetryAfter ? asked : LongestRetryAfter
            : RetryAfter;

    private static string RequestId(HttpResponseMessage response) =>
        response.Headers.TryGetValues("request-id", out IEnumerable<string>? values) ? values.First() : "none";
}
