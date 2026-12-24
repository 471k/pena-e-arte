namespace Pena_e_Arte.Domain.Constants;

/// <summary>Who a Help article is for: the four roles plus the signed-out visitor. The same five names stand in the
/// articles' front matter (<c>support-kb/en/*.md</c>) and in <c>frontend/scripts/kb/kb.ts</c>.</summary>
public static class SupportAudiences
{
    public const string Guest = "guest";
    public const string Client = "client";
    public const string Artist = "artist";
    public const string Owner = "owner";
    public const string Admin = "admin";

    public static readonly IReadOnlyList<string> All = [Guest, Client, Artist, Owner, Admin];
}
