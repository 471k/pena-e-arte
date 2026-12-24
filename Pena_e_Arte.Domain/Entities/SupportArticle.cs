namespace Pena_e_Arte.Domain.Entities;

/// <summary>
/// One Help article or question as the assistant searches it: a copy of <c>support-kb/en/&lt;slug&gt;.md</c>, written at
/// startup (SupportArticleSync) and never by hand. Product text, the same for every studio, so there is no StudioId and
/// no tenant filter; who may read it is <see cref="Audiences"/>.
/// </summary>
public class SupportArticle
{
    public const string Published = "published";
    public const string Archived = "archived";

    public Guid Id { get; init; } = Guid.NewGuid();
    public string Slug { get; init; } = string.Empty;

    /// <summary>"article" or "faq".</summary>
    public string Type { get; set; } = string.Empty;

    /// <summary>"published", "draft", or "archived" once its file is gone. Only published ones are ever searched.</summary>
    public string Status { get; set; } = string.Empty;
    public string? Route { get; set; }
    public string Title { get; set; } = string.Empty;
    public List<string> Keywords { get; set; } = [];
    public List<string> Related { get; set; } = [];

    /// <summary>Names of <c>data-support-target</c> attributes this article can point at.</summary>
    public List<string> Targets { get; set; } = [];

    /// <summary>SHA-256 of the file and of the rules that split it: unchanged means nothing to write.</summary>
    public string ContentHash { get; set; } = string.Empty;
    public DateTime UpdatedAt { get; set; }

    public List<SupportArticleAudience> Audiences { get; set; } = [];
    public List<SupportArticleSection> Sections { get; set; } = [];
}

public class SupportArticleAudience
{
    public Guid ArticleId { get; init; }
    public string Audience { get; init; } = string.Empty;
}

/// <summary>A part of an article small enough to hand to the model whole. Title and keywords are repeated here because a
/// full-text index covers the columns of one table.</summary>
public class SupportArticleSection
{
    public Guid Id { get; init; } = Guid.NewGuid();
    public Guid ArticleId { get; init; }
    public int Order { get; init; }
    public string Heading { get; init; } = string.Empty;
    public string Title { get; init; } = string.Empty;
    public string Keywords { get; init; } = string.Empty;

    /// <summary>The text as a person reads it.</summary>
    public string BodyText { get; init; } = string.Empty;

    /// <summary>The same text with its bold words and links (the shape of <c>SupportBlock</c>).</summary>
    public string BlocksJson { get; init; } = "[]";
    public SupportArticle Article { get; init; } = null!;
}
