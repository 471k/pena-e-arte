using Pena_e_Arte.Domain.Exceptions;

namespace Pena_e_Arte.Application.SupportAssistant;

public enum SupportState
{
    /// <summary>Switched off, or without a key: its routes don't exist.</summary>
    Off,

    /// <summary>The month's ceiling is reached: fixed replies and people still answer, the model isn't called.</summary>
    Paused,
    On,
}

/// <summary>Whether the assistant may answer: the switch, the key and the month's ceiling (P18) together.</summary>
public sealed class SupportAvailability(ISupportSettings settings, ISupportFigures figures, TimeProvider clock)
{
    public async Task<SupportState> StateAsync(bool isGuest, CancellationToken ct)
    {
        if (!IsSwitchedOn(isGuest)) return SupportState.Off;
        decimal cost = await figures.MonthCostAsync(DateOnly.FromDateTime(clock.GetUtcNow().UtcDateTime), ct);
        return cost >= settings.CostCeilingUsd ? SupportState.Paused : SupportState.On;
    }

    /// <summary>404 while it is off, before anything else is looked at.</summary>
    public void RequireSwitchedOn(bool isGuest)
    {
        if (!IsSwitchedOn(isGuest)) throw new NotFoundException("SupportAssistant", "off");
    }

    private bool IsSwitchedOn(bool isGuest) => settings.Enabled && settings.HasApiKey && (!isGuest || settings.GuestEnabled);
}
