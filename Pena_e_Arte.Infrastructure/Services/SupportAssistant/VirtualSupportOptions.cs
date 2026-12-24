using Microsoft.Extensions.Options;
using Pena_e_Arte.Application.SupportAssistant;

namespace Pena_e_Arte.Infrastructure.Services.SupportAssistant;

/// <summary>Config section <c>VirtualSupport</c>. Off unless switched on; the key comes from the environment only.</summary>
public class VirtualSupportOptions
{
    public const string Section = "VirtualSupport";

    public bool Enabled { get; init; }
    public bool GuestEnabled { get; init; }
    public bool ScreenshotsEnabled { get; init; }
    public string Model { get; init; } = "claude-haiku-5-5";
    public string? ApiKey { get; init; }

    // Phi, 24 Dec 2026 (P17, D5).
    public int StudioMonthlyLimit { get; init; } = 300;
    public int ClientMonthlyLimit { get; init; } = 30;
    public int AllClientsMonthlyLimit { get; init; } = 20_000;
    public int GuestSessionDailyLimit { get; init; } = 10;
    public int GuestIpDailyLimit { get; init; } = 30;
    public int AllGuestsDailyLimit { get; init; } = 500;

    // P18: one email at the first, a pause until the month ends at the second.
    public decimal CostAlertUsd { get; init; } = 15m;
    public decimal CostCeilingUsd { get; init; } = 30m;

    /// <summary>Measured on 24 Dec 2026 with 191 questions: 0.1 keeps every right article that 0 finds and stops the
    /// first questions about other subjects; 0.2 already loses two right ones. Run 18 measures again.</summary>
    public double MinRelevance { get; init; } = 0.1;

    /// <summary>US dollars for a million tokens, read on Anthropic's pricing page on 24 Dec 2026. Haiku's are for prompts up
    /// to 100,000 tokens; ours stay far under that.</summary>
    public Dictionary<string, SupportModelPrice> Prices { get; init; } = new(StringComparer.OrdinalIgnoreCase)
    {
        ["claude-haiku-5-5"] = new() { Input = 0.10m, Output = 0.50m, CacheRead = 0.01m, CacheWrite = 0.125m },
        ["claude-sonnet-5-6"] = new() { Input = 2.00m, Output = 10.00m, CacheRead = 0.10m, CacheWrite = 2.50m },
    };
}

public class SupportModelPrice
{
    public decimal Input { get; init; }
    public decimal Output { get; init; }
    public decimal CacheRead { get; init; }
    public decimal CacheWrite { get; init; }
}

/// <summary>Reads <see cref="VirtualSupportOptions"/>.</summary>
public sealed class SupportSettings(IOptions<VirtualSupportOptions> options) : ISupportSettings
{
    private VirtualSupportOptions Values => options.Value;

    public bool Enabled => Values.Enabled;
    public bool GuestEnabled => Values.GuestEnabled;
    public bool ScreenshotsEnabled => Values.ScreenshotsEnabled;
    public bool HasApiKey => !string.IsNullOrWhiteSpace(Values.ApiKey);
    public string Model => Values.Model;
    public int StudioMonthlyLimit => Values.StudioMonthlyLimit;
    public int ClientMonthlyLimit => Values.ClientMonthlyLimit;
    public int AllClientsMonthlyLimit => Values.AllClientsMonthlyLimit;
    public int GuestSessionDailyLimit => Values.GuestSessionDailyLimit;
    public int GuestIpDailyLimit => Values.GuestIpDailyLimit;
    public int AllGuestsDailyLimit => Values.AllGuestsDailyLimit;
    public decimal CostAlertUsd => Values.CostAlertUsd;
    public decimal CostCeilingUsd => Values.CostCeilingUsd;
    public double MinRelevance => Values.MinRelevance;

    public decimal CostOf(SupportTokens tokens)
    {
        // A model without a price here counts as the dearest one: a missing line must not switch the ceiling off.
        SupportModelPrice price = Values.Prices.GetValueOrDefault(Model) ?? Values.Prices.Values.MaxBy(p => p.Output)!;
        return (tokens.Input * price.Input + tokens.Output * price.Output
                + tokens.CacheRead * price.CacheRead + tokens.CacheWrite * price.CacheWrite) / 1_000_000m;
    }
}
