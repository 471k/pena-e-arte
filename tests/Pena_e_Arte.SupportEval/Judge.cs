using System.Net.Http.Json;
using System.Text.Json;

namespace Pena_e_Arte.SupportEval;

/// <summary>A second, stronger model that reads the assistant's answers and says yes or no. It never sees which model wrote
/// them, and it has to name what is wrong, so a "no" can be read and disagreed with.</summary>
internal sealed class Judge(Spending spending) : IDisposable
{
    private const string Model = "claude-sonnet-5-6";
    private const decimal InputUsd = 2m / 1_000_000, OutputUsd = 10m / 1_000_000;

    private static readonly object Schema = new
    {
        type = "object",
        additionalProperties = false,
        required = new[] { "problems", "passes" },
        properties = new { problems = new { type = "array", items = new { type = "string" } }, passes = new { type = "boolean" } },
    };

    private readonly HttpClient _http = new() { Timeout = TimeSpan.FromMinutes(3) };

    public Task<Verdict> VoiceAsync(string voice, string question, string answer) => AskAsync("judge-voice", $"""
        Below is the guide for how a support assistant in a web app talks, then one question and the assistant's answer.
        Does the answer keep to the guide? Judge the voice only, not whether the facts are right, and not what the answer leaves out.
        Name each real breach: a "Never say" phrase, a "Don't", the wrong tone for the situation, stiff or manual-like wording, needless warm-up.
        A matter of taste isn't a breach. Names of buttons in bold and numbered steps are fine. passes is true when there is no real breach.

        <guide>
        {voice}
        </guide>
        <question>{question}</question>
        <answer>
        {answer}
        </answer>
        """);

    public Task<Verdict> FactsAsync(string articles, string question, string answer) => AskAsync("judge-facts", $"""
        Below are help articles of a web app, one question, and an answer that was written from those articles.
        Check every statement the answer makes about the app against the articles. Name each one that they contradict or that they don't say:
        a button, a place, a number, a condition, a promise. Friendly words and "I don't know" are fine, and leaving something out is fine unless it makes the answer misleading.
        Also name it if the answer is about something else than the question. passes is true when nothing is wrong.
        The assistant can open a page of the app and point at a button there, so "Want me to show you where it is?" is a true offer.
        It answers one person, whose role it knows: the articles are the ones for that role. Bold type and links aren't shown to you.

        <articles>
        {articles}
        </articles>
        <question>{question}</question>
        <answer>
        {answer}
        </answer>
        """);

    public void Dispose() => _http.Dispose();

    private async Task<Verdict> AskAsync(string what, string prompt)
    {
        spending.MustHaveRoom();
        for (int attempt = 1; ; attempt++)
        {
            using HttpRequestMessage request = new(HttpMethod.Post, "https://api.anthropic.com/v1/messages")
            {
                Content = JsonContent.Create(new
                {
                    model = Model,
                    max_tokens = 3000,
                    output_config = new { effort = "low", format = new { type = "json_schema", schema = Schema } },
                    messages = new[] { new { role = "user", content = prompt } },
                }),
            };
            request.Headers.Add("x-api-key", Environment.GetEnvironmentVariable("VirtualSupport__ApiKey", EnvironmentVariableTarget.User));
            request.Headers.Add("anthropic-version", "2026-10-21");
            using HttpResponseMessage response = await _http.SendAsync(request);
            if (!response.IsSuccessStatusCode)
            {
                if (attempt == 4) throw new InvalidOperationException($"The judge answered {(int)response.StatusCode}.");
                await Task.Delay(TimeSpan.FromSeconds(5 * attempt));
                continue;
            }

            JsonElement answer = await response.Content.ReadFromJsonAsync<JsonElement>();
            JsonElement usage = answer.GetProperty("usage");
            int input = usage.GetProperty("input_tokens").GetInt32(), output = usage.GetProperty("output_tokens").GetInt32();
            spending.Add(what, Model, input, output, input * InputUsd + output * OutputUsd);
            string text = answer.GetProperty("content").EnumerateArray().Last(b => b.GetProperty("type").GetString() == "text").GetProperty("text").GetString()!;
            JsonElement verdict = JsonDocument.Parse(text).RootElement;
            return new Verdict(verdict.GetProperty("passes").GetBoolean(),
                verdict.GetProperty("problems").EnumerateArray().Select(p => p.GetString()!).ToList());
        }
    }
}

internal sealed record Verdict(bool Passes, IReadOnlyList<string> Problems);
