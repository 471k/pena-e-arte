using System.Text.RegularExpressions;
using Pena_e_Arte.Contracts.Requests;
using Pena_e_Arte.Domain.Entities;
using Pena_e_Arte.Domain.Exceptions;
using Pena_e_Arte.Domain.Interfaces;

namespace Pena_e_Arte.Application.Messaging;

/// <summary>What both photo routes (upload address, send) share, so they can't disagree.</summary>
public static partial class MessagePhotoRules
{
    public const int MaxPhotos = 6;
    public const string TooManyMessage = "You can send up to 6 photos at a time.";
    public const string UnavailableMessage = "Photos in messages aren't available yet.";

    /// <summary>The folder under the studio's own. Not in StorageFolders' public list, so its files are private.</summary>
    public const string Folder = "messages";

    public static readonly IReadOnlyDictionary<string, string> ExtensionsByContentType = new Dictionary<string, string>
    {
        ["image/jpeg"] = "jpg",
        ["image/png"] = "png",
        ["image/webp"] = "webp",
    };

    public static string NewKey(Conversation conversation, string contentType) =>
        $"{Prefix(conversation)}{Guid.NewGuid():N}.{ExtensionsByContentType[contentType]}";

    public static void EnsureAvailable(IMessagingSettings settings)
    {
        if (!settings.PhotosEnabled) throw new BusinessRuleViolationException(UnavailableMessage);
    }

    /// <summary>Only a file that this conversation's own upload address could have made: reading a message signs what the
    /// row names, so any other key would hand out a link to somebody else's file.</summary>
    public static bool IsFromThisConversation(IR2Service r2, Conversation conversation, ChatMessagePhotoRequest photo)
    {
        string prefix = Prefix(conversation);
        return r2.TryParse(photo.Url)?.Key is { } key
            && key.StartsWith(prefix, StringComparison.Ordinal) && FileName().IsMatch(key[prefix.Length..]);
    }

    private static string Prefix(Conversation conversation) => $"{conversation.StudioId}/{Folder}/{conversation.Id}/";

    [GeneratedRegex(@"\A[0-9a-f]{32}\.(jpg|png|webp)\z")]
    private static partial Regex FileName();
}
