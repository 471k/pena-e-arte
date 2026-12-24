using System.Text.Json;
using Pena_e_Arte.Contracts.Responses;

namespace Pena_e_Arte.Application.SupportAssistant;

/// <summary>Text with bold words and links, as a list of blocks. Articles are stored this way, answers arrive this way,
/// and the browser turns it into elements itself: there is no HTML and no Markdown anywhere between.</summary>
public static class SupportBlocks
{
    public const string Paragraph = "paragraph";
    public const string Bullets = "bullets";
    public const string Steps = "steps";

    public static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web);

    public static IReadOnlyList<SupportBlock> FromText(string text) => [new SupportBlock(Paragraph, [[new SupportSpan(text, false, null)]])];

    public static string Write(IReadOnlyList<SupportBlock> blocks) => JsonSerializer.Serialize(blocks, Json);

    public static IReadOnlyList<SupportBlock> Read(string json) =>
        JsonSerializer.Deserialize<List<SupportBlock>>(json, Json) ?? [];

    /// <summary>The text as a person reads it, one line for each paragraph or list item.</summary>
    /// <param name="withAddresses">Writes an https address after the words that link to it, for the model.</param>
    public static string ToText(IReadOnlyList<SupportBlock> blocks, bool withAddresses = false) =>
        string.Join('\n', blocks.SelectMany(block => block.Items.Select((item, i) => Marker(block.Kind, i) + Line(item, withAddresses))));

    private static string Marker(string kind, int index) => kind switch
    {
        Steps => $"{index + 1}. ",
        Bullets => "- ",
        _ => string.Empty,
    };

    private static string Line(IReadOnlyList<SupportSpan> spans, bool withAddresses) =>
        string.Concat(spans.Select(s => withAddresses && IsHttps(s.Link) ? $"{s.Text} ({s.Link})" : s.Text));

    public static bool IsHttps(string? link) => link is not null && link.StartsWith("https://", StringComparison.Ordinal);
}
