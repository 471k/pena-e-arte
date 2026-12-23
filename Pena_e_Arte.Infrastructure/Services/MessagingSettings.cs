using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Options;
using Pena_e_Arte.Application.Messaging;

namespace Pena_e_Arte.Infrastructure.Services;

/// <summary>Config section <c>Messaging</c>. <c>PhotosEnabled</c>: false unless set (not a secret).</summary>
public class MessagingOptions
{
    public const string Section = "Messaging";

    public bool PhotosEnabled { get; init; }
}

/// <summary>Reads <see cref="MessagingOptions"/>.</summary>
public sealed class MessagingSettings(IOptions<MessagingOptions> options) : IMessagingSettings
{
    public bool PhotosEnabled => options.Value.PhotosEnabled;
}

public static class MessagingRegistration
{
    /// <summary>Registers the options and <see cref="IMessagingSettings"/> (everything off unless configured).</summary>
    public static IServiceCollection AddMessagingSettings(this IServiceCollection services, IConfiguration configuration)
    {
        services.Configure<MessagingOptions>(configuration.GetSection(MessagingOptions.Section));
        services.AddSingleton<IMessagingSettings, MessagingSettings>();
        return services;
    }
}
