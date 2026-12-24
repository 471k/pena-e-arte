using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Pena_e_Arte.Application.SupportAssistant;

namespace Pena_e_Arte.Infrastructure.Services.SupportAssistant;

public static class SupportAssistantRegistration
{
    /// <summary>The assistant. Registered everywhere; whether it answers is a setting (<see cref="VirtualSupportOptions"/>).</summary>
    public static IServiceCollection AddSupportAssistant(this IServiceCollection services, IConfiguration configuration)
    {
        services.Configure<VirtualSupportOptions>(configuration.GetSection(VirtualSupportOptions.Section));
        services.AddSingleton<ISupportSettings, SupportSettings>();
        services.AddSingleton<ISupportContent, EmbeddedSupportKb>();
        services.AddSingleton<SupportRules>();
        services.AddScoped<SupportRetrieval>();
        services.AddScoped<SupportAvailability>();
        services.AddScoped<SupportScreenshots>();
        services.AddScoped<SupportArticleSync>();
        services.AddScoped<ISupportArticleSearch, SupportArticleSearch>();
        services.AddScoped<ISupportQuota, SupportQuota>();
        services.AddScoped<ISupportFigures, SupportFigures>();
        services.AddScoped<ISupportModelClient, ClaudeSupportModelClient>();
        // The client sets its own limit for each try. No framework loggers: they can write headers, and one is the key.
        services.AddHttpClient(ClaudeSupportModelClient.HttpClientName, client => client.Timeout = Timeout.InfiniteTimeSpan)
            .RemoveAllLoggers();
        return services;
    }

    /// <summary>At startup, in every environment: brings the articles up to date and says once if the assistant is switched on
    /// without a key. Never stops the API: without it, Help still works from the frontend.</summary>
    public static async Task StartSupportAssistantAsync(this IServiceProvider services, CancellationToken ct = default)
    {
        await using AsyncServiceScope scope = services.CreateAsyncScope();
        ILogger logger = scope.ServiceProvider.GetRequiredService<ILoggerFactory>().CreateLogger("SupportAssistant");
        try
        {
            await scope.ServiceProvider.GetRequiredService<SupportArticleSync>().RunAsync(ct);
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            logger.LogError(ex, "The Help articles could not be written; the assistant answers from the ones it has");
        }

        ISupportSettings settings = scope.ServiceProvider.GetRequiredService<ISupportSettings>();
        if (settings.Enabled && !settings.HasApiKey)
            logger.LogWarning("VirtualSupport:Enabled is true, but there is no VirtualSupport:ApiKey: the assistant stays off");
    }
}
