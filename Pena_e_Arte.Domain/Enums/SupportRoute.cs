namespace Pena_e_Arte.Domain.Enums;

/// <summary>Who reads and answers a support request. <see cref="PlatformAdmin"/> is the database default: the TattooOS team
/// reads every request written before there was a choice.</summary>
public enum SupportRoute
{
    PlatformAdmin,
    StudioOwner,
}
