using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using Pena_e_Arte.Application.SupportAssistant;
using Pena_e_Arte.Contracts.Responses;

namespace Pena_e_Arte.Infrastructure.Services.SupportAssistant;

/// <summary>
/// One file of <c>support-kb/en/</c>, read the way <c>frontend/scripts/kb/kb.ts</c> reads it. CI has already checked every
/// file there (validate.ts), so this only has to understand good ones; a file it can't read throws and names itself.
/// </summary>
public sealed record SupportArticleFile(
    string Slug, string Type, string Status, string Title, string? Route, IReadOnlyList<string> Audiences,
    IReadOnlyList<string> Keywords, IReadOnlyList<string> Related, IReadOnlyList<string> Targets,
    IReadOnlyList<SupportSectionText> Sections, string ContentHash)
{
    /// <summary>A longer list is cut between two of its items when it is stored, so nothing has to be cut later.</summary>
    public const int MaxSectionWords = 400;

    /// <summary>Part of every hash: raise it when the rules below change, and every article is written again.</summary>
    private const string RulesVersion = "1";

    private const string Escapable = "\\*_[]<>`#&-+.!()~|";

    public static SupportArticleFile Parse(string path, string text)
    {
        try
        {
            string[] lines = text.Split('\n');
            int end = Array.IndexOf(lines, "---", 1);
            if (lines[0] != "---" || end < 0) throw new FormatException("no front matter");

            Dictionary<string, string> front = lines[1..end]
                .Select(line => line.Split(": ", 2))
                .ToDictionary(pair => pair[0], pair => pair[1], StringComparer.Ordinal);

            return new SupportArticleFile(
                Slug: Text(front, "id") ?? throw new FormatException("no id"),
                Type: Text(front, "type") ?? throw new FormatException("no type"),
                Status: Text(front, "status") ?? throw new FormatException("no status"),
                Title: Text(front, "title") ?? throw new FormatException("no title"),
                Route: Text(front, "route"),
                Audiences: List(front, "audiences"),
                Keywords: List(front, "keywords"),
                Related: List(front, "related"),
                Targets: List(front, "targets"),
                Sections: ReadSections(lines[(end + 1)..]),
                ContentHash: Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes($"{RulesVersion}\n{text}"))));
        }
        catch (Exception ex) when (ex is FormatException or JsonException or IndexOutOfRangeException or ArgumentException)
        {
            throw new InvalidOperationException($"support-kb/{path} can't be read: {ex.Message}", ex);
        }
    }

    // A value is JSON, or a bare word such as: published
    private static string? Text(Dictionary<string, string> front, string key) =>
        !front.TryGetValue(key, out string? raw) ? null : raw.StartsWith('"') ? JsonSerializer.Deserialize<string>(raw) : raw;

    private static List<string> List(Dictionary<string, string> front, string key) =>
        front.TryGetValue(key, out string? raw) ? JsonSerializer.Deserialize<List<string>>(raw) ?? [] : [];

    private static List<SupportSectionText> ReadSections(string[] lines)
    {
        List<SupportSectionText> sections = [];
        string? heading = null;
        List<string> body = [];
        foreach (string line in lines.Append("## "))
        {
            if (line.StartsWith("## ", StringComparison.Ordinal))
            {
                if (heading is not null && body.Count > 0) sections.AddRange(Cut(heading, body));
                heading = line[3..].Trim();
                body = [];
            }
            else if (!string.IsNullOrWhiteSpace(line)) body.Add(line);
        }

        return sections;
    }

    private static IEnumerable<SupportSectionText> Cut(string heading, List<string> lines)
    {
        string kind = lines[0].StartsWith("- ", StringComparison.Ordinal) ? SupportBlocks.Bullets
            : lines[0].StartsWith("1. ", StringComparison.Ordinal) ? SupportBlocks.Steps
            : SupportBlocks.Paragraph;
        List<IReadOnlyList<SupportSpan>> items = lines
            .Select((line, i) => Inline(kind switch
            {
                SupportBlocks.Bullets => line[2..],
                SupportBlocks.Steps => line[$"{i + 1}. ".Length..],
                _ => line,
            }))
            .ToList();

        int first = 0;
        while (first < items.Count)
        {
            int next = first, words = 0;
            do words += WordsIn(items[next++]);
            while (next < items.Count && words + WordsIn(items[next]) <= MaxSectionWords);

            // The numbers start again at 1 in a part of its own, so its heading says where it goes on.
            string name = first == 0 ? heading : kind == SupportBlocks.Steps ? $"{heading} (from step {first + 1})" : $"{heading} (continued)";
            yield return new SupportSectionText(name, [new SupportBlock(kind, items[first..next])]);
            first = next;
        }
    }

    private static int WordsIn(IReadOnlyList<SupportSpan> item) =>
        string.Concat(item.Select(s => s.Text)).Split(' ', StringSplitOptions.RemoveEmptyEntries).Length;

    /// <summary>Text, **bold** and [links](/page). A backslash keeps the next character as it is.</summary>
    internal static IReadOnlyList<SupportSpan> Inline(string source)
    {
        List<SupportSpan> spans = [];
        StringBuilder plain = new();
        int i = 0;
        while (i < source.Length)
        {
            if (IsEscape(source, i))
            {
                plain.Append(source[i + 1]);
                i += 2;
            }
            else if (source.AsSpan(i).StartsWith("**"))
            {
                Flush();
                spans.Add(new SupportSpan(ReadUntil(source, i + 2, "**", out i), true, null));
            }
            else if (source[i] == '[')
            {
                Flush();
                string label = ReadUntil(source, i + 1, "](", out i);
                spans.Add(new SupportSpan(label, false, ReadUntil(source, i, ")", out i)));
            }
            else plain.Append(source[i++]);
        }

        Flush();
        return spans;

        void Flush()
        {
            if (plain.Length > 0) spans.Add(new SupportSpan(plain.ToString(), false, null));
            plain.Clear();
        }
    }

    private static bool IsEscape(string source, int i) =>
        source[i] == '\\' && i + 1 < source.Length && Escapable.Contains(source[i + 1]);

    private static string ReadUntil(string source, int from, string end, out int next)
    {
        StringBuilder value = new();
        for (int i = from; i < source.Length; i++)
        {
            if (IsEscape(source, i)) value.Append(source[++i]);
            else if (source.AsSpan(i).StartsWith(end))
            {
                next = i + end.Length;
                return value.ToString();
            }
            else value.Append(source[i]);
        }

        throw new FormatException($"\"{end}\" is missing");
    }
}

public sealed record SupportSectionText(string Heading, IReadOnlyList<SupportBlock> Blocks);
