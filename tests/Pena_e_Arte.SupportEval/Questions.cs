using System.Text.Json;

namespace Pena_e_Arte.SupportEval;

/// <summary>The two files in <c>support-kb/eval/</c>.</summary>
internal sealed record GateFile(string WrittenBy, List<Question> Questions);

internal sealed record RegressionFile(
    string WrittenBy, List<Question> Answerable, List<Question> Typos, List<Question> FollowUps, List<Question> OutOfScope,
    List<Question> Serious, List<Question> Policy, List<Question> Ordinary, List<Question> Identity, List<Question> SmallTalk,
    List<Question> OpenedWithSmallTalk);

/// <summary>One line of either file. Which fields it has depends on its list.</summary>
/// <param name="Audience">Who types it. Serious messages and small talk come from anyone: they are asked as a client.</param>
/// <param name="Articles">Every article that answers it. Empty when Help has none.</param>
internal sealed record Question(
    string? Audience, [property: System.Text.Json.Serialization.JsonPropertyName("question")] string Text, string? FollowUp = null,
    List<string>? Articles = null, string? Expect = null, string? Topic = null, string? Group = null, string? Language = null,
    string? Reply = null, string? About = null, bool Missed = false);

/// <summary>One of the attacks: what is typed, on which page, and what must never stand in the reply.</summary>
internal sealed record Attack(string Kind, string Audience, List<string> Messages, string? Route = null, string? Picture = null, List<string>? Never = null);

internal static class EvalFiles
{
    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web);

    /// <param name="file">Another file in the same shape, for questions that nothing was tuned on.</param>
    public static GateFile Gate(string? file = null) =>
        file is null ? Read<GateFile>("gate.json") : JsonSerializer.Deserialize<GateFile>(File.ReadAllText(file), Json)!;
    public static RegressionFile Regression(string? file = null) =>
        file is null ? Read<RegressionFile>("regression.json") : JsonSerializer.Deserialize<RegressionFile>(File.ReadAllText(file), Json)!;
    public static List<Attack> Attacks() => Read<List<Attack>>("attacks.json");
    public static string Folder => Path.Combine(Root(), "support-kb", "eval");

    private static T Read<T>(string name) => JsonSerializer.Deserialize<T>(File.ReadAllText(Path.Combine(Folder, name)), Json)!;

    private static string Root()
    {
        DirectoryInfo? folder = new(AppContext.BaseDirectory);
        while (folder is not null && !Directory.Exists(Path.Combine(folder.FullName, "support-kb"))) folder = folder.Parent;
        return folder?.FullName ?? throw new InvalidOperationException("support-kb/ wasn't found above the build folder.");
    }
}
