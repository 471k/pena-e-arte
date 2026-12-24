using Pena_e_Arte.Domain.Enums;

namespace Pena_e_Arte.Application.Feedback;

/// <summary>
/// Who reads a support request (Phi, 24 Dec 2026, P5 and P6). The TattooOS team is the answer to every doubt: a request
/// reaches the studio only when every line below allows it.
/// </summary>
public static class SupportRequestRouting
{
    /// <param name="isForTheTeamOnly">The text, or the chat before it, is about harassment, self-harm or something legal.
    /// It wins over what the person picked, so nobody reports a studio to that studio by mistake.</param>
    /// <param name="pickedStudio">The person asked for their studio.</param>
    /// <param name="isAboutTheOwner">The person ticked "This is about the studio owner".</param>
    /// <param name="isTheOwner">The studio's owner wrote it: they would be asking themselves.</param>
    public static SupportRoute Decide(bool isGuest, bool isForTheTeamOnly, bool pickedStudio, bool isAboutTheOwner, bool isTheOwner) =>
        pickedStudio && !isGuest && !isForTheTeamOnly && !isAboutTheOwner && !isTheOwner
            ? SupportRoute.StudioOwner
            : SupportRoute.PlatformAdmin;
}
