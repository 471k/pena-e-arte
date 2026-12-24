namespace Pena_e_Arte.Application.SupportAssistant;

/// <summary>Config section <c>VirtualSupport</c>. Everything is off unless it is switched on.</summary>
public interface ISupportSettings
{
    bool Enabled { get; }

    /// <summary>Whether visitors have support in the window: a request to a person, and the assistant too while
    /// <see cref="Enabled"/> is on.</summary>
    bool GuestEnabled { get; }
    bool ScreenshotsEnabled { get; }

    /// <summary>Whether there is a key for the provider. The key itself stays in Infrastructure.</summary>
    bool HasApiKey { get; }
    string Model { get; }

    int StudioMonthlyLimit { get; }
    int ClientMonthlyLimit { get; }
    int AllClientsMonthlyLimit { get; }
    int GuestSessionDailyLimit { get; }
    int GuestIpDailyLimit { get; }
    int AllGuestsDailyLimit { get; }

    decimal CostAlertUsd { get; }
    decimal CostCeilingUsd { get; }

    /// <summary>How much of the question a section must speak about to be handed to the model, from 0 to 1
    /// (<see cref="SupportFit.Share"/>).</summary>
    double MinRelevance { get; }

    /// <summary>What a call cost, at the current model's prices.</summary>
    decimal CostOf(SupportTokens tokens);
}

/// <summary>The token counts the provider reports for one call.</summary>
public sealed record SupportTokens(int Input, int Output, int CacheRead, int CacheWrite)
{
    public static readonly SupportTokens None = new(0, 0, 0, 0);
}
